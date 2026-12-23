using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperRecruitingWorkflow(string connectionString) : IRecruitingWorkflow
{
    private const string Profile = "CompanyId,Name,TaxCode,Industry,Size,Address,Website,Description,LogoPath,ApprovalStatus,RejectReason";
    private const string VacancyFields = "JobId,CompanyId,CategoryId,CreatedBy,Title,Description,Requirements,Benefits,Level,JobType,Location,Quantity,SalaryMin,SalaryMax,Deadline,Status,RejectReason,IsDeleted";
    private const string JobWhere = """
        FROM dbo.Jobs WHERE IsDeleted=0 AND (@Company IS NULL OR CompanyId=@Company)
        AND (@Status IS NULL OR Status=@Status) AND (@Pattern IS NULL OR Title LIKE @Pattern ESCAPE '~')
        """;
    private static CommandDefinition Cmd(string sql,object? args,CancellationToken ct,SqlTransaction? tx=null)
        => new(sql,args,tx,cancellationToken:ct);
    private static WorkflowResult<T> Fail<T>(int status,string title) => new(status,default,title);

    public async Task<CompanyProfile?> CompanyAsync(int id,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        return await db.QuerySingleOrDefaultAsync<CompanyProfile>(Cmd($"SELECT {Profile} FROM dbo.Companies WHERE CompanyId=@id AND IsDeleted=0;",new{id},ct));
    }

    private static Task<CompanyProfile?> LockCompany(SqlConnection db,SqlTransaction tx,int id,CancellationToken ct)
        => db.QuerySingleOrDefaultAsync<CompanyProfile>(Cmd($"SELECT {Profile} FROM dbo.Companies WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@id AND IsDeleted=0;",new{id},ct,tx));

    private static Task<bool> OwnCompany(SqlConnection db,SqlTransaction tx,int actor,int company,CancellationToken ct)
        => db.ExecuteScalarAsync<bool>(Cmd("""
            SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND CompanyId=@company
                AND Role='Recruiter' AND Status='Active' AND IsDeleted=0) THEN 1 ELSE 0 END AS bit);
            """,new{actor,company},ct,tx));

    public async Task<WorkflowResult<CompanyProfile>> EditCompanyAsync(int company,int actor,CompanyProfileEdit edit,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        var before=await LockCompany(db,tx,company,ct);
        if(before is null||!await OwnCompany(db,tx,actor,company,ct))return Fail<CompanyProfile>(404,"Không tìm thấy công ty.");
        if(before.ApprovalStatus=="Locked")return Fail<CompanyProfile>(403,"Công ty đang khóa, chỉ được xem.");
        var next=before.ApprovalStatus=="Active"&&(before.Name!=edit.Name||before.TaxCode!=edit.TaxCode)?"Pending":before.ApprovalStatus;
        try
        {
            await db.ExecuteAsync(Cmd("""
                UPDATE dbo.Companies SET Name=@Name,TaxCode=@TaxCode,Industry=@Industry,Size=@Size,Address=@Address,
                Website=@Website,Description=@Description,ApprovalStatus=@next,UpdatedAt=SYSUTCDATETIME()
                WHERE CompanyId=@company;
                """,new{company,edit.Name,edit.TaxCode,edit.Industry,edit.Size,edit.Address,edit.Website,edit.Description,next},ct,tx));
            var after=(await LockCompany(db,tx,company,ct))!;
            await SqlAudit.WriteAsync(db,tx,actor,"UpdateCompanyProfile","Company",company,before,after,ct);
            if(next!=before.ApprovalStatus)
                await Notify(db,tx,"Role='Admin'",new{},"CompanyPending",$"Công ty {after.Name} cập nhật thông tin và chờ duyệt.",null,ct);
            await tx.CommitAsync(ct); return new(200,after);
        }
        catch(SqlException e) when(e.Number is 2601 or 2627) {return Fail<CompanyProfile>(409,"Mã số thuế đã được sử dụng.");}
    }

    public async Task<WorkflowResult<CompanyProfile>> CompanyActionAsync(int company,int actor,string action,string? reason,CancellationToken ct)
    {
        if((action is "reject" or "lock")&&string.IsNullOrWhiteSpace(reason))return Fail<CompanyProfile>(400,"Vui lòng nhập lý do.");
        await using var db=new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        var before=await LockCompany(db,tx,company,ct);
        if(before is null||action=="resubmit"&&!await OwnCompany(db,tx,actor,company,ct))return Fail<CompanyProfile>(404,"Không tìm thấy công ty.");
        var (from,to,eventType)=action switch
        {
            "approve"=>("Pending","Active","ApproveCompany"),
            "reject"=>("Pending","Rejected","RejectCompany"),
            "lock"=>("Active","Locked","LockCompany"),
            "resubmit"=>("Rejected","Pending","SubmitCompany"),
            _=>throw new ArgumentOutOfRangeException(nameof(action))
        };
        if(before.ApprovalStatus!=from)return Fail<CompanyProfile>(409,"Công ty không ở trạng thái phù hợp hoặc đã được xử lý.");
        await db.ExecuteAsync(Cmd("""
            UPDATE dbo.Companies SET ApprovalStatus=@to,RejectReason=@reason,UpdatedAt=SYSUTCDATETIME() WHERE CompanyId=@company;
            """,new{to,reason,company},ct,tx));
        var after=(await LockCompany(db,tx,company,ct))!;
        await SqlAudit.WriteAsync(db,tx,actor,eventType,"Company",company,before,after,ct);
        if(action=="lock")
        {
            var approved=await db.QueryAsync<Vacancy>(Cmd($"SELECT {VacancyFields} FROM dbo.Jobs WITH (UPDLOCK,HOLDLOCK) WHERE CompanyId=@company AND IsDeleted=0 AND Status='Approved';",new{company},ct,tx));
            await db.ExecuteAsync(Cmd("""
                UPDATE dbo.Jobs SET Status='Closed', UpdatedAt=SYSUTCDATETIME()
                WHERE CompanyId=@company AND IsDeleted=0 AND Status='Approved';
                """,new{company},ct,tx));
            foreach(var job in approved)
                await SqlAudit.WriteAsync(db,tx,actor,"CloseJobByCompanyLock","Job",job.JobId,job,job with{Status="Closed"},ct);
        }
        var message=$"Công ty {after.Name}: {CompanyLabel(to)}."+ (reason is null?"":$" Lý do: {reason}");
        IReadOnlyList<WorkflowMail> notices = action=="resubmit"
            ? await Notify(db,tx,"Role='Admin'",new{},"CompanyPending",message,null,ct)
            : await Notify(db,tx,"Role='Recruiter' AND CompanyId=@company",new{company},eventType,message,"Job Portal: Kết quả duyệt công ty",ct);
        await tx.CommitAsync(ct); return new(200,after,Mail:notices);
    }

    private static string CompanyLabel(string status)=>status switch
    { "Active"=>"đã được phê duyệt","Rejected"=>"bị từ chối","Locked"=>"đã bị khóa",_=>"đang chờ duyệt" };

    public async Task<VacanciesCatalogue> CatalogueAsync(CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        using var rows=await db.QueryMultipleAsync(Cmd("""
            SELECT CategoryId AS Id,Name FROM dbo.Categories WHERE IsActive=1 ORDER BY Name,CategoryId;
            SELECT SkillId AS Id,Name FROM dbo.Skills WHERE IsActive=1 ORDER BY Name,SkillId;
            """,null,ct));
        return new((await rows.ReadAsync<VacanciesChoice>()).AsList(),(await rows.ReadAsync<VacanciesChoice>()).AsList());
    }

    public async Task<PageResult<Vacancy>> JobsAsync(int? company,VacancyFilter filter,CancellationToken ct)
    {
        if(!filter.Page.IsValid)throw new ArgumentException("Invalid page.");
        var order=filter.Sort switch
        {
            "title"=>"Title ASC,JobId ASC", "deadline"=>"Deadline ASC,JobId ASC",
            "newest"=>"CreatedAt DESC,JobId DESC",_=>throw new ArgumentException("Invalid sort.")
        };
        var escaped=filter.Keyword?.Trim().Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[");
        var args=new{Company=company,filter.Status,Pattern=string.IsNullOrEmpty(escaped)?null:"%"+escaped+"%",
            Offset=filter.Page.Offset,Limit=filter.Page.PageSize};
        await using var db=new SqlConnection(connectionString);
        long count;
        List<Vacancy> items;
        using(var rows=await db.QueryMultipleAsync(Cmd(
            $"SELECT COUNT_BIG(*) {JobWhere}; SELECT {VacancyFields} {JobWhere} ORDER BY {order} OFFSET @Offset ROWS FETCH NEXT @Limit ROWS ONLY;",args,ct)))
        { count=await rows.ReadSingleAsync<long>();items=(await rows.ReadAsync<Vacancy>()).AsList(); }
        if(items.Count!=0)
        {
            const string sql="""
                SELECT js.JobId,s.SkillId,s.Name,s.IsActive,js.IsRequired FROM dbo.JobSkills js
                JOIN dbo.Skills s ON s.SkillId=js.SkillId WHERE js.JobId IN @Ids ORDER BY s.Name,s.SkillId;
                """;
            var lookup=(await db.QueryAsync<LinkedSkill>(Cmd(sql,new{Ids=items.Select(x=>x.JobId).ToArray()},ct))).ToLookup(x=>x.JobId);
            items=items.Select(x=>x with{Skills=lookup[x.JobId].Select(y=>new JobSkill(y.SkillId,y.Name,y.IsActive,y.IsRequired)).ToArray()}).ToList();
        }
        return new(filter.Page.Page,filter.Page.PageSize,count,items);
    }

    private sealed record LinkedSkill(int JobId,int SkillId,string Name,bool IsActive,bool IsRequired);

    public async Task<Vacancy?> JobAsync(int? company,int job,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        return await ReadJob(db,null,company,job,ct);
    }

    private static async Task<Vacancy?> ReadJob(SqlConnection db,SqlTransaction? tx,int? company,int job,CancellationToken ct)
    {
        var hints=tx is null?"":" WITH (UPDLOCK,HOLDLOCK)";
        var value=await db.QuerySingleOrDefaultAsync<Vacancy>(Cmd($"""
            SELECT {VacancyFields} FROM dbo.Jobs{hints}
            WHERE JobId=@job AND IsDeleted=0 AND (@company IS NULL OR CompanyId=@company);
            """,new{job,company},ct,tx));
        if(value is null)return null;
        const string skillsSql="""
            SELECT s.SkillId,s.Name,s.IsActive,js.IsRequired FROM dbo.JobSkills js
            JOIN dbo.Skills s ON s.SkillId=js.SkillId WHERE js.JobId=@job ORDER BY s.Name,s.SkillId;
            """;
        return value with{Skills=(await db.QueryAsync<JobSkill>(Cmd(skillsSql,new{job},ct,tx))).AsList()};
    }

    private static async Task<bool> ValidCatalogue(SqlConnection db,SqlTransaction tx,VacancyEdit edit,Vacancy? before,CancellationToken ct)
    {
        var cat=await db.ExecuteScalarAsync<int>(Cmd("""
            SELECT COUNT(*) FROM dbo.Categories WITH (HOLDLOCK) WHERE CategoryId=@CategoryId AND IsActive=1;
            """,new{edit.CategoryId},ct,tx));
        if(cat==0&&before?.CategoryId!=edit.CategoryId)return false;
        var newSkillIds=edit.Skills.Where(s=>before?.Skills.Any(x=>x.SkillId==s.SkillId)!=true).Select(s=>s.SkillId).ToArray();
        if(newSkillIds.Length==0)return true;
        return await db.ExecuteScalarAsync<int>(Cmd("""
            SELECT COUNT(*) FROM dbo.Skills WITH (HOLDLOCK) WHERE SkillId IN @newSkillIds AND IsActive=1;
            """,new{newSkillIds},ct,tx))==newSkillIds.Length;
    }

    public async Task<WorkflowResult<Vacancy>> SaveJobAsync(int company,int actor,int? job,VacancyEdit edit,DateOnly today,CancellationToken ct)
    {
        if(edit.Deadline<today || edit.SalaryMin>edit.SalaryMax || edit.Skills.Count>20 ||
            edit.Skills.Select(s=>s.SkillId).Distinct().Count()!=edit.Skills.Count)return Fail<Vacancy>(400,"Thông tin tin tuyển dụng không hợp lệ.");
        await using var db=new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        var profile=await LockCompany(db,tx,company,ct);
        if(profile is null||!await OwnCompany(db,tx,actor,company,ct))return Fail<Vacancy>(404,"Không tìm thấy công ty.");
        var before=job is int id?await ReadJob(db,tx,company,id,ct):null;
        if(job is not null&&before is null)return Fail<Vacancy>(404,"Không tìm thấy tin.");
        if(profile.ApprovalStatus!="Active")return Fail<Vacancy>(403,"Công ty chưa hoạt động.");
        if(before?.Status is "Pending" or "Closed" or "Expired")return Fail<Vacancy>(409,"Không thể sửa tin ở trạng thái hiện tại.");
        if(!await ValidCatalogue(db,tx,edit,before,ct))return Fail<Vacancy>(400,"Ngành nghề hoặc kỹ năng mới không tồn tại hay đã ngưng dùng.");
        var status=before?.Status=="Approved"?"Pending":before?.Status??"Draft";
        var args=new {job,company,actor,edit.CategoryId,edit.Title,edit.Description,edit.Requirements,edit.Benefits,edit.Level,
            edit.JobType,edit.Location,edit.Quantity,edit.SalaryMin,edit.SalaryMax,Deadline=edit.Deadline.ToDateTime(TimeOnly.MinValue),status};
        if(job is null)
            job=await db.ExecuteScalarAsync<int>(Cmd("""
                INSERT dbo.Jobs(CompanyId,CategoryId,CreatedBy,Title,Description,Requirements,Benefits,Level,JobType,Location,
                    Quantity,SalaryMin,SalaryMax,Deadline,Status)
                OUTPUT inserted.JobId VALUES(@company,@CategoryId,@actor,@Title,@Description,@Requirements,@Benefits,@Level,
                    @JobType,@Location,@Quantity,@SalaryMin,@SalaryMax,@Deadline,@status);
                """,args,ct,tx));
        else
            await db.ExecuteAsync(Cmd("""
                UPDATE dbo.Jobs SET CategoryId=@CategoryId,Title=@Title,Description=@Description,Requirements=@Requirements,
                    Benefits=@Benefits,Level=@Level,JobType=@JobType,Location=@Location,Quantity=@Quantity,SalaryMin=@SalaryMin,
                    SalaryMax=@SalaryMax,Deadline=@Deadline,Status=@status,UpdatedAt=SYSUTCDATETIME()
                WHERE JobId=@job;
                """,args,ct,tx));
        await db.ExecuteAsync(Cmd("DELETE dbo.JobSkills WHERE JobId=@job;",new{job},ct,tx));
        foreach(var skill in edit.Skills)
            await db.ExecuteAsync(Cmd("INSERT dbo.JobSkills(JobId,SkillId,IsRequired) VALUES(@job,@SkillId,@IsRequired);",
                new{job,skill.SkillId,skill.IsRequired},ct,tx));
        var after=(await ReadJob(db,tx,company,job.Value,ct))!;
        await SqlAudit.WriteAsync(db,tx,actor,before is null?"CreateJob":status!=before.Status?"ResubmitEditedJob":"UpdateJob","Job",job.Value,before,after,ct);
        if(before?.Status=="Approved")
            await Notify(db,tx,"Role='Admin'",new{},"JobPending",$"Tin {after.Title} đã chỉnh sửa và chờ duyệt lại.",null,ct);
        await tx.CommitAsync(ct); return new(before is null?201:200,after);
    }

    public async Task<WorkflowResult<Vacancy>> JobActionAsync(int? company,int actor,int job,string action,string? reason,DateOnly today,CancellationToken ct)
    {
        if(action=="reject"&&string.IsNullOrWhiteSpace(reason))return Fail<Vacancy>(400,"Vui lòng nhập lý do từ chối.");
        await using var db=new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        var owner=company??await db.QuerySingleOrDefaultAsync<int?>(Cmd("SELECT CompanyId FROM dbo.Jobs WHERE JobId=@job AND IsDeleted=0;",new{job},ct,tx));
        if(owner is null)return Fail<Vacancy>(404,"Không tìm thấy tin.");
        var profile=await LockCompany(db,tx,owner.Value,ct);
        if(profile is null||company is int cid&&!await OwnCompany(db,tx,actor,cid,ct))return Fail<Vacancy>(404,"Không tìm thấy tin.");
        var before=await ReadJob(db,tx,owner.Value,job,ct);
        if(before is null)return Fail<Vacancy>(404,"Không tìm thấy tin.");
        if(action=="delete")
        {
            if(profile.ApprovalStatus!="Active")return Fail<Vacancy>(403,"Công ty chưa hoạt động.");
            var hasApplications=await db.ExecuteScalarAsync<int>(Cmd("""
                SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.Applications WITH (UPDLOCK,HOLDLOCK) WHERE JobId=@job) THEN 1 ELSE 0 END;
                """,new{job},ct,tx));
            if(hasApplications!=0)return Fail<Vacancy>(409,"Tin đã có đơn ứng tuyển. Hãy đóng tin thay vì xóa.");
            await db.ExecuteAsync(Cmd("UPDATE dbo.Jobs SET IsDeleted=1,UpdatedAt=SYSUTCDATETIME() WHERE JobId=@job;",new{job},ct,tx));
            await SqlAudit.WriteAsync(db,tx,actor,"SoftDeleteJob","Job",job,before,before with{IsDeleted=true},ct);
            await tx.CommitAsync(ct); return new(204);
        }
        if(action=="submit"&&profile.ApprovalStatus!="Active")return Fail<Vacancy>(403,"Công ty chưa hoạt động.");
        if(action=="approve"&&profile.ApprovalStatus!="Active")return Fail<Vacancy>(409,"Công ty chưa hoạt động.");
        var (next,eventType)=action switch
        {
            "submit" when before.Status is "Draft" or "Rejected"=>("Pending","SubmitJob"),
            "approve" when before.Status=="Pending"=>("Approved","ApproveJob"),
            "reject" when before.Status=="Pending"=>("Rejected","RejectJob"),
            "close" when before.Status=="Approved"=>("Closed","CloseJob"),
            _=>("", "")
        };
        if(next=="")return Fail<Vacancy>(409,"Tin không ở trạng thái phù hợp hoặc đã được xử lý.");
        if((action is "submit" or "approve")&&DateOnly.FromDateTime(before.Deadline)<today)
            return Fail<Vacancy>(409,"Hạn nộp hồ sơ đã qua.");
        if(action=="submit"&&(string.IsNullOrWhiteSpace(before.Title)||string.IsNullOrWhiteSpace(before.Description)))
            return Fail<Vacancy>(400,"Cần tiêu đề và mô tả trước khi gửi duyệt.");
        await db.ExecuteAsync(Cmd("""
            UPDATE dbo.Jobs SET Status=@next,RejectReason=@reason,UpdatedAt=SYSUTCDATETIME() WHERE JobId=@job;
            """,new{next,reason,job},ct,tx));
        var after=before with{Status=next,RejectReason=reason};
        await SqlAudit.WriteAsync(db,tx,actor,eventType,"Job",job,before,after,ct);
        IReadOnlyList<WorkflowMail> notices=[];
        if(action=="submit")
            await Notify(db,tx,"Role='Admin'",new{},"JobPending",$"Tin {after.Title} chờ duyệt.",null,ct);
        if(action is "approve" or "reject")
        {
            var message=$"Tin {after.Title}: "+(action=="approve"?"đã được phê duyệt.":$"bị từ chối. Lý do: {reason}");
            notices=await Notify(db,tx,"Role='Recruiter' AND CompanyId=@owner AND UserId=@created",
                new{owner,created=before.CreatedBy},action=="approve"?"JobApproved":"JobRejected",message,"Job Portal: Kết quả duyệt tin",ct);
        }
        await tx.CommitAsync(ct);return new(200,after,Mail:notices);
    }

    private static async Task<IReadOnlyList<WorkflowMail>> Notify(SqlConnection db,SqlTransaction tx,string audience,
        object parameters,string type,string body,string? subject,CancellationToken ct)
    {
        // The audience clauses above are internal literals; all identifiers and text are parameters.
        var payload=new DynamicParameters(parameters);payload.Add("kind",type);payload.Add("body",body.Length>500?body[..500]:body);
        var recipients=await db.QueryAsync<string>(Cmd($"""
            DECLARE @Recipients TABLE (UserId int PRIMARY KEY, Email varchar(100));
            INSERT @Recipients SELECT UserId,Email FROM dbo.Users WHERE IsDeleted=0 AND Status='Active' AND {audience};
            INSERT dbo.Notifications(UserId,Type,Content) SELECT UserId,@kind,@body FROM @Recipients;
            SELECT Email FROM @Recipients;
            """,payload,ct,tx));
        return subject is null?[]:recipients.Select(x=>new WorkflowMail(x,subject,body)).ToArray();
    }
}
