using System.Data;
using Dapper;
using JobPortal.Model;
using Microsoft.Data.SqlClient;

namespace JobPortal.DAL;

public sealed class DapperApplicationExports(string connectionString):IApplicationExports
{
    private const string ScopeSql = """
        SELECT j.CompanyId FROM dbo.Jobs j WITH(HOLDLOCK)
        JOIN dbo.Users u WITH(HOLDLOCK) ON u.UserId=@actor
        WHERE j.JobId=@jobId AND j.IsDeleted=0 AND u.IsDeleted=0 AND u.Status='Active'
          AND (u.LockedUntil IS NULL OR u.LockedUntil<=SYSUTCDATETIME())
          AND u.Role=@role AND (u.Role='Admin' OR (u.Role='Recruiter' AND u.CompanyId=j.CompanyId))
          AND (@companyId IS NULL OR j.CompanyId=@companyId);
        """;
    private const string Ownership = """
        FROM dbo.ApplicationExports e
        JOIN dbo.Jobs j ON j.JobId=e.JobId AND j.CompanyId=e.ScopeCompanyId
        JOIN dbo.Users u ON u.UserId=e.UserId
        WHERE e.UserId=@actor AND e.Role=@role AND u.Role=e.Role AND u.Status='Active'
          AND u.IsDeleted=0 AND (u.LockedUntil IS NULL OR u.LockedUntil<=SYSUTCDATETIME())
          AND j.IsDeleted=0 AND (u.Role='Admin' OR (u.Role='Recruiter' AND u.CompanyId=j.CompanyId))
        """;
    private const string StatusFields = """
        e.ExportId,e.JobId,CASE WHEN e.Status='Ready' AND e.ExpiresAt<=SYSUTCDATETIME()
            THEN 'Expired' ELSE e.Status END AS Status,e.RequestedAt,e.CompletedAt,e.[RowCount]
        """;
    private static CommandDefinition Cmd(string sql,object? args,CancellationToken ct,SqlTransaction? tx=null)
        => new(sql,args,tx,commandTimeout:60,cancellationToken:ct);
    private static async Task<int?> ScopeAsync(SqlConnection db,SqlTransaction tx,int actor,string role,int jobId,int? companyId,CancellationToken ct)
        => await db.QuerySingleOrDefaultAsync<int?>(Cmd(ScopeSql,new{actor,role,jobId,companyId},ct,tx));
    private static ApplicationExportStatus Utc(ApplicationExportStatus x) =>
        x with{RequestedAt=DateTime.SpecifyKind(x.RequestedAt,DateTimeKind.Utc),
            CompletedAt=x.CompletedAt is {} t?DateTime.SpecifyKind(t,DateTimeKind.Utc):null};
    private static Task AuditAsync(SqlConnection db,SqlTransaction tx,int actor,string action,int jobId,Guid? exportId,int? count,CancellationToken ct)
        => db.ExecuteAsync(Cmd("""
            INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId,NewValue)
            VALUES(@actor,@action,@kind,@id,@metadata);
            """,new{actor,action,kind=exportId is null?"Job":"ApplicationExport",
            id=exportId?.ToString("D")??jobId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            metadata=System.Text.Json.JsonSerializer.Serialize(new{jobId,exportId,rowCount=count})},ct,tx));

    public async Task<ApplicationExportRows?> ReadRowsAsync(int actor,string role,int jobId,int? scopeCompanyId,int limit,CancellationToken ct)
    {
        if(limit<1)throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.ReadCommitted);
        var company=await ScopeAsync(db,tx,actor,role,jobId,scopeCompanyId,ct);
        if(company is null)return null;
        // Choose one row per application before skill aggregation. TOP(5001) governs the
        // synchronous threshold; this exact materialized set is rendered if <=5000.
        var rows=(await db.QueryAsync<ExportApplicant>(Cmd("""
            ;WITH Selected AS (
                SELECT TOP (@limit) ap.ApplicationId,ap.ApplicantId,ap.AppliedAt,ap.Status
                FROM dbo.Applications ap WHERE ap.JobId=@jobId
                ORDER BY ap.AppliedAt DESC,ap.ApplicationId DESC
            )
            SELECT ap.ApplicationId,u.FullName,u.Email,a.Phone,skills.Names AS Skills,ap.AppliedAt,ap.Status
            FROM Selected ap
            JOIN dbo.Applicants a ON a.ApplicantId=ap.ApplicantId
            JOIN dbo.Users u ON u.UserId=a.UserId
            OUTER APPLY (
                SELECT STRING_AGG(CONVERT(nvarchar(max),s.Name),N', ') WITHIN GROUP (ORDER BY s.Name,s.SkillId) AS Names
                FROM dbo.ApplicantSkills aks JOIN dbo.Skills s ON s.SkillId=aks.SkillId WHERE aks.ApplicantId=a.ApplicantId
            ) skills
            ORDER BY ap.AppliedAt DESC,ap.ApplicationId DESC;
            """,new{jobId,limit},ct,tx))).AsList();
        await tx.CommitAsync(ct);return new(company.Value,rows);
    }

    public async Task<bool> RecordImmediateAsync(int actor,string role,int jobId,int scopeCompanyId,int count,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        if(await ScopeAsync(db,tx,actor,role,jobId,scopeCompanyId,ct) is null)return false;
        await AuditAsync(db,tx,actor,"ExportApplications",jobId,null,count,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(CancellationToken.None);return true;
    }
    public async Task<ApplicationExportStatus?> EnqueueAsync(int actor,string role,int jobId,int scopeCompanyId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        if(await ScopeAsync(db,tx,actor,role,jobId,scopeCompanyId,ct) is null)return null;
        var id=Guid.NewGuid();
        var entry=await db.QuerySingleAsync<ApplicationExportStatus>(Cmd("""
            INSERT dbo.ApplicationExports(ExportId,JobId,ScopeCompanyId,UserId,Role,Status)
            OUTPUT inserted.ExportId,inserted.JobId,inserted.Status,inserted.RequestedAt,inserted.CompletedAt,inserted.[RowCount]
            VALUES(@id,@jobId,@scopeCompanyId,@actor,@role,'Queued');
            """,new{id,jobId,scopeCompanyId,actor,role},ct,tx));
        await AuditAsync(db,tx,actor,"QueueApplicationExport",jobId,id,null,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(CancellationToken.None);return Utc(entry);
    }
    public async Task<IReadOnlyList<ApplicationExportStatus>> ListAsync(int actor,string role,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        var items=await db.QueryAsync<ApplicationExportStatus>(Cmd(
            $"SELECT TOP (100) {StatusFields} {Ownership} ORDER BY e.RequestedAt DESC,e.ExportId DESC;",new{actor,role},ct));
        return items.Select(Utc).ToArray();
    }
    public async Task<ApplicationExportStatus?> StatusAsync(int actor,string role,Guid exportId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        var item=await db.QuerySingleOrDefaultAsync<ApplicationExportStatus>(Cmd(
            $"SELECT {StatusFields} {Ownership} AND e.ExportId=@exportId;",new{actor,role,exportId},ct));
        return item is null?null:Utc(item);
    }
    public async Task<ApplicationExportDownload?> DownloadAsync(int actor,string role,Guid exportId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        // HOLDLOCK only for authorization/byte read and associated audit, not workbook rendering.
        var locked=Ownership.Replace("dbo.ApplicationExports e","dbo.ApplicationExports e WITH(HOLDLOCK)")
            .Replace("dbo.Jobs j","dbo.Jobs j WITH(HOLDLOCK)").Replace("dbo.Users u","dbo.Users u WITH(HOLDLOCK)");
        var result=await db.QuerySingleOrDefaultAsync<ApplicationExportDownload>(Cmd($"""
            SELECT e.JobId, CASE WHEN e.Status='Ready' AND e.ExpiresAt<=SYSUTCDATETIME() THEN 'Expired'
                ELSE e.Status END AS Status,
                CASE WHEN e.Status='Ready' AND e.ExpiresAt>SYSUTCDATETIME() THEN e.Content END AS Content
            {locked} AND e.ExportId=@exportId;
            """,new{actor,role,exportId},ct,tx));
        if(result is null)return null;
        if(result.Status=="Ready"&&result.Content is {Length:>0})
        {
            await AuditAsync(db,tx,actor,"DownloadApplicationExport",result.JobId,exportId,null,ct);
            ct.ThrowIfCancellationRequested();await tx.CommitAsync(CancellationToken.None);
            return result;
        }
        return result with {Content=null};
    }
    public async Task<ApplicationExportClaim?> ClaimAsync(CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        var token=Guid.NewGuid();
        return await db.QuerySingleOrDefaultAsync<ApplicationExportClaim>(Cmd("""
            SET NOCOUNT ON;
            UPDATE dbo.ApplicationExports SET Status='Expired',Content=NULL
                WHERE Status='Ready' AND ExpiresAt<=SYSUTCDATETIME();
            UPDATE dbo.ApplicationExports SET Status='Failed',CompletedAt=SYSUTCDATETIME(),ClaimToken=NULL,LeaseUntil=NULL
                WHERE Status='Processing' AND LeaseUntil<=SYSUTCDATETIME() AND Attempts>=3;
            ;WITH NextItem AS (
                SELECT TOP(1) * FROM dbo.ApplicationExports WITH(UPDLOCK,READPAST,READCOMMITTEDLOCK)
                WHERE Attempts<3 AND (Status='Queued' OR (Status='Processing' AND LeaseUntil<=SYSUTCDATETIME()))
                ORDER BY RequestedAt,ExportId
            )
            UPDATE NextItem SET Status='Processing',ClaimToken=@token,LeaseUntil=DATEADD(minute,2,SYSUTCDATETIME()),
                Attempts=Attempts+1
            OUTPUT inserted.ExportId,inserted.JobId,inserted.UserId,inserted.Role,inserted.ScopeCompanyId,inserted.ClaimToken;
            """,new{token},ct));
    }
    public async Task<bool> CompleteAsync(ApplicationExportClaim claim,int rowCount,byte[] content,CancellationToken ct)
    {
        if(content.Length==0||rowCount<0)throw new ArgumentException("Invalid completed workbook.");
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction();
        var allowed=await ScopeAsync(db,tx,claim.UserId,claim.Role,claim.JobId,claim.ScopeCompanyId,ct) is not null;
        if(!allowed)
        {
            await db.ExecuteAsync(Cmd("""
                UPDATE dbo.ApplicationExports SET Status='Denied',CompletedAt=SYSUTCDATETIME(),ClaimToken=NULL,LeaseUntil=NULL
                WHERE ExportId=@ExportId AND ClaimToken=@ClaimToken AND Status='Processing';
                """,claim,ct,tx));
            await tx.CommitAsync(ct);return false;
        }
        var updated=await db.ExecuteAsync(Cmd("""
            UPDATE dbo.ApplicationExports SET Status='Ready',Content=@content,[RowCount]=@rowCount,
                CompletedAt=SYSUTCDATETIME(),ExpiresAt=DATEADD(day,7,SYSUTCDATETIME()),ClaimToken=NULL,LeaseUntil=NULL
            WHERE ExportId=@ExportId AND ClaimToken=@ClaimToken AND Status='Processing';
            """,new{claim.ExportId,claim.ClaimToken,content,rowCount},ct,tx));
        if(updated!=1)return false;
        // The bytes, Ready state, exactly-one notice and completion receipt are one transaction.
        await db.ExecuteAsync(Cmd("""
            INSERT dbo.Notifications(UserId,Type,Content)
            VALUES(@UserId,'ApplicationExportReady',@message);
            """,new{claim.UserId,message=$"Tệp Excel ứng viên tin #{claim.JobId} đã sẵn sàng ({rowCount} dòng), mã {claim.ExportId:D}. Có thể tải trong 7 ngày."},ct,tx));
        await AuditAsync(db,tx,claim.UserId,"ApplicationExportReady",claim.JobId,claim.ExportId,rowCount,ct);
        ct.ThrowIfCancellationRequested();await tx.CommitAsync(CancellationToken.None);return true;
    }
    public async Task FailAsync(ApplicationExportClaim claim,bool denied,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        await db.ExecuteAsync(Cmd("""
            UPDATE dbo.ApplicationExports
            SET Status=CASE WHEN @denied=1 THEN 'Denied' WHEN Attempts>=3 THEN 'Failed' ELSE 'Queued' END,
                CompletedAt=CASE WHEN @denied=1 OR Attempts>=3 THEN SYSUTCDATETIME() ELSE NULL END,
                ClaimToken=NULL,LeaseUntil=NULL
            WHERE ExportId=@ExportId AND ClaimToken=@ClaimToken AND Status='Processing';
            """,new{claim.ExportId,claim.ClaimToken,denied},ct));
    }
}
