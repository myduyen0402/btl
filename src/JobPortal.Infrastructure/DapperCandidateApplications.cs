using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;
using System.Data;

namespace JobPortal.Infrastructure;

public sealed class DapperCandidateApplications(string connectionString,Func<string,long,string,bool> resumeExists)
    : ICandidateApplications
{
    private static ApplicationSubmission Failure(int status,string code,string message)=>new(status,Code:code,Error:message);
    private const string JobOpen="""
        j.Status='Approved' AND j.IsDeleted=0
        AND j.Deadline>=CONVERT(date,DATEADD(hour,7,SYSUTCDATETIME()))
        AND c.IsDeleted=0 AND c.ApprovalStatus='Active'
        """;
    private sealed record Applicant(int ApplicantId,string Email);
    private sealed record ResumeFile(string StoredName,long SizeBytes,string ContentType);

    public async Task<ApplicationSubmission> SubmitAsync(int userId,CandidateApplicationInput input,CancellationToken ct)
    {
        if(input.JobId<=0||input.ResumeId<=0||input.CoverLetter?.Length>10000)
            return Failure(400,"invalid_input","Thông tin ứng tuyển không hợp lệ.");
        var cover=string.IsNullOrWhiteSpace(input.CoverLetter)?null:input.CoverLetter.Trim();
        await using var db=new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.ReadCommitted);
        CommandDefinition Cmd(string sql,object? args)=>new(sql,args,tx,commandTimeout:10,cancellationToken:ct);

        try
        {
            // The close/delete/lock-company workflow locks Company then Job. Follow that order.
            // The initial owner lookup is only a hint; the locked job is rechecked.
            var company=await db.QuerySingleOrDefaultAsync<int?>(Cmd(
                "SELECT CompanyId FROM dbo.Jobs WHERE JobId=@job;",new{job=input.JobId}));
            if(company is null)return Failure(404,"job_not_found","Không tìm thấy tin tuyển dụng.");
            var activeCompany=await db.QuerySingleOrDefaultAsync<int?>(Cmd("""
                SELECT CompanyId FROM dbo.Companies WITH (UPDLOCK,HOLDLOCK)
                WHERE CompanyId=@company AND IsDeleted=0 AND ApprovalStatus='Active';
                """,new{company}));
            if(activeCompany is null)return Failure(409,"job_unavailable","Tin không còn nhận ứng tuyển.");
            var availableJob=await db.QuerySingleOrDefaultAsync<int?>(Cmd("""
                SELECT JobId FROM dbo.Jobs WITH (UPDLOCK,HOLDLOCK)
                WHERE JobId=@job AND CompanyId=@company AND Status='Approved' AND IsDeleted=0
                    AND Deadline>=CONVERT(date,DATEADD(hour,7,SYSUTCDATETIME()));
                """,new{job=input.JobId,company}));
            if(availableJob is null)return Failure(409,"job_unavailable","Tin không còn nhận ứng tuyển.");

            // Coordinate with CV/profile writes, which lock the same applicant first.
            var applicant=await db.QuerySingleOrDefaultAsync<Applicant>(Cmd("""
                SELECT a.ApplicantId,u.Email FROM dbo.Applicants a WITH(UPDLOCK,HOLDLOCK)
                JOIN dbo.Users u WITH(HOLDLOCK) ON u.UserId=a.UserId
                WHERE a.UserId=@userId AND a.IsDeleted=0 AND u.IsDeleted=0
                    AND u.Role='Candidate' AND u.Status='Active';
                """,new{userId}));
            if(applicant is null)return Failure(404,"profile_not_found","Không tìm thấy hồ sơ ứng viên.");

            var duplicate=await db.ExecuteScalarAsync<int>(Cmd("""
                SELECT COUNT(*) FROM dbo.Applications WITH(UPDLOCK,HOLDLOCK)
                WHERE JobId=@job AND ApplicantId=@applicant;
                """,new{job=input.JobId,applicant=applicant.ApplicantId}));
            if(duplicate>0)return Failure(409,"application_duplicate","Bạn đã ứng tuyển tin này.");

            // Own and active resume only. Foreign, missing and deleted IDs give the same result.
            var resume=await db.QuerySingleOrDefaultAsync<ResumeFile>(Cmd("""
                SELECT StoredName,SizeBytes,ContentType FROM dbo.Resumes WITH(UPDLOCK,HOLDLOCK)
                WHERE ApplicantId=@applicant AND ResumeId=@resume AND IsDeleted=0;
                """,new{applicant=applicant.ApplicantId,resume=input.ResumeId}));
            if(resume is null)return Failure(404,"resume_not_found","Không tìm thấy CV khả dụng.");
            bool present;
            try { present=resumeExists(resume.StoredName,resume.SizeBytes,resume.ContentType); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { present=false; }
            if(!present)return Failure(409,"resume_unavailable","Tệp CV không còn khả dụng. Hãy tải lại CV.");

            // Date is checked again at the irreversible insert (Vietnam business date).
            // Existing transaction row locks prevent job/company closure and resume deletion
            // from racing the recheck. The database uniqueness constraint is the final duplicate guard.
            var receipt=await db.QuerySingleOrDefaultAsync<ApplicationReceipt>(Cmd($"""
                INSERT dbo.Applications(JobId,ApplicantId,ResumeId,CoverLetter,Status)
                OUTPUT inserted.ApplicationId,inserted.JobId,inserted.ResumeId,inserted.Status,inserted.AppliedAt
                SELECT j.JobId,@applicant,@resume,@cover,'Applied'
                FROM dbo.Jobs j JOIN dbo.Companies c ON c.CompanyId=j.CompanyId
                WHERE j.JobId=@job AND j.CompanyId=@company AND {JobOpen};
                """,new{job=input.JobId,company,applicant=applicant.ApplicantId,resume=input.ResumeId,cover}));
            if(receipt is null)return Failure(409,"job_unavailable","Tin không còn nhận ứng tuyển.");
            receipt=receipt with{AppliedAt=DateTime.SpecifyKind(receipt.AppliedAt,DateTimeKind.Utc)};

            // Persist related records atomically. No cover letter, personal profile, file path
            // or email in audit records; no external mail inside the SQL transaction.
            await db.ExecuteAsync(Cmd("""
                INSERT dbo.ApplicationStatusHistory(ApplicationId,FromStatus,ToStatus,ChangedBy)
                    VALUES(@id,NULL,'Applied',@userId);
                INSERT dbo.Notifications(UserId,Type,Content)
                    VALUES(@userId,'ApplicationSubmitted',@candidateMessage);
                INSERT dbo.Notifications(UserId,Type,Content)
                    SELECT UserId,'ApplicationReceived',@recruiterMessage
                    FROM dbo.Users WHERE CompanyId=@company AND Role='Recruiter'
                        AND IsDeleted=0 AND Status='Active';
                INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId)
                    VALUES(@userId,'SubmitApplication','Application',CONVERT(varchar(20),@id));
                """,new{id=receipt.ApplicationId,userId,company,
                    candidateMessage=$"Đã nộp đơn #{receipt.ApplicationId} cho tin #{receipt.JobId}.",
                    recruiterMessage=$"Có đơn ứng tuyển mới #{receipt.ApplicationId} cho tin #{receipt.JobId}."}));
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            return new(201,receipt,Confirmation:new WorkflowMail(applicant.Email,
                "Job Portal: Xác nhận ứng tuyển",
                $"Đã nộp đơn #{receipt.ApplicationId} cho tin #{receipt.JobId}."));
        }
        catch(SqlException e) when(e.Number is 2601 or 2627)
        { return Failure(409,"application_duplicate","Bạn đã ứng tuyển tin này."); }
        catch(SqlException e) when(e.Number==1205)
        { return Failure(409,"submission_conflict","Có thay đổi đồng thời. Hãy kiểm tra đơn của bạn rồi thử lại."); }
    }

    public async Task<PageResult<CandidateApplicationItem>> ListAsync(int userId,PageRequest page,CancellationToken ct)
    {
        if(!page.IsValid)throw new ArgumentException("Invalid page.");
        await using var db=new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        const string source="""
            FROM dbo.Applications ap JOIN dbo.Applicants a ON a.ApplicantId=ap.ApplicantId
            JOIN dbo.Jobs j ON j.JobId=ap.JobId JOIN dbo.Companies c ON c.CompanyId=j.CompanyId
            WHERE a.UserId=@userId AND a.IsDeleted=0
            """;
        using var rows=await db.QueryMultipleAsync(new CommandDefinition($"SELECT COUNT_BIG(*) {source};\n"+$"""
            SELECT ap.ApplicationId,ap.JobId,ap.ResumeId,j.Title AS JobTitle,c.Name AS CompanyName,ap.Status,ap.AppliedAt
            {source}
            ORDER BY ap.AppliedAt DESC,ap.ApplicationId DESC OFFSET @Offset ROWS FETCH NEXT @Limit ROWS ONLY;
            """,new{userId,page.Offset,Limit=page.PageSize},commandTimeout:10,cancellationToken:ct));
        var count=await rows.ReadSingleAsync<long>();
        var items=(await rows.ReadAsync<CandidateApplicationItem>()).Select(x=>x with
            {AppliedAt=DateTime.SpecifyKind(x.AppliedAt,DateTimeKind.Utc)}).ToArray();
        return new(page.Page,page.PageSize,count,items);
    }
}
