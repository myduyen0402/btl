using Dapper;
using JobPortal.Model;
using Microsoft.Data.SqlClient;

namespace JobPortal.DAL;

public sealed class DapperRecruiterApplications(string connectionString):IRecruiterApplications
{
    // Always re-check current account/company in SQL; never trust company ID from JWT or query.
    // Does not restrict to Jobs.CreatedBy. No write-oriented locks for a paginated read.
    private const string OwnedJob="""
        dbo.Jobs j
        JOIN dbo.Users r ON r.UserId=@actor AND r.CompanyId=j.CompanyId
        WHERE j.JobId=@jobId AND j.IsDeleted=0 AND r.Role='Recruiter'
            AND r.Status='Active' AND r.IsDeleted=0
        """;
    private const string ScopedApplication="""
        dbo.Applications ap
        JOIN dbo.Jobs j ON j.JobId=ap.JobId
        JOIN dbo.Users r ON r.UserId=@actor AND r.CompanyId=j.CompanyId
        JOIN dbo.Applicants a ON a.ApplicantId=ap.ApplicantId
        JOIN dbo.Users u ON u.UserId=a.UserId AND u.Role='Candidate'
        WHERE j.JobId=@jobId AND j.IsDeleted=0 AND r.Role='Recruiter'
            AND r.Status='Active' AND r.IsDeleted=0
        """;
    private sealed record SkillRow(int ApplicationId,string Name);
    private sealed record DetailHeader(int ApplicationId,int JobId,string JobTitle,string Status,
        byte[] RowVersion,DateTime AppliedAt,string? CoverLetter,string Email,string? ResumeName,string? ResumeContentType);

    public async Task<PageResult<RecruiterApplicationRow>?> ListAsync(int actor,int jobId,RecruiterApplicationFilter filter,CancellationToken ct)
    {
        if(actor<=0||jobId<=0||!filter.IsValid)throw new ArgumentException("Invalid recruiter list request.");
        await using var db=new SqlConnection(connectionString);
        var args=new DynamicParameters(new{actor,jobId,filter.Status,filter.SkillId});
        args.Add("pattern",filter.NamePattern,System.Data.DbType.String,size:202);
        args.Add("offset",filter.Page.Offset);args.Add("limit",filter.Page.PageSize);
        // Capture matching IDs once, so count and page cannot disagree due to a write between queries.
        // EXISTS prevents one application appearing more than once for a candidate with several skills.
        var sql=$"""
            DECLARE @Matched TABLE (ApplicationId int PRIMARY KEY,ApplicantId int NOT NULL,
                FullName nvarchar(100) NOT NULL,Status varchar(20) NOT NULL,AppliedAt datetime2(3) NOT NULL);
            DECLARE @Owned bit=CASE WHEN EXISTS(SELECT 1 FROM {OwnedJob}) THEN 1 ELSE 0 END;
            INSERT @Matched
            SELECT ap.ApplicationId,a.ApplicantId,u.FullName,ap.Status,ap.AppliedAt FROM {ScopedApplication}
              AND (@Status IS NULL OR ap.Status=@Status)
              AND (@pattern IS NULL OR u.FullName LIKE @pattern ESCAPE '~')
              AND (@SkillId IS NULL OR EXISTS(SELECT 1 FROM dbo.ApplicantSkills s
                   WHERE s.ApplicantId=a.ApplicantId AND s.SkillId=@SkillId));
            SELECT @Owned;
            SELECT COUNT_BIG(*) FROM @Matched;
            DECLARE @Page TABLE (ApplicationId int PRIMARY KEY,ApplicantId int NOT NULL,
                FullName nvarchar(100) NOT NULL,Status varchar(20) NOT NULL,AppliedAt datetime2(3) NOT NULL);
            INSERT @Page SELECT ApplicationId,ApplicantId,FullName,Status,AppliedAt FROM @Matched
                ORDER BY AppliedAt DESC,ApplicationId DESC OFFSET @offset ROWS FETCH NEXT @limit ROWS ONLY;
            SELECT ApplicationId,FullName,Status,AppliedAt FROM @Page ORDER BY AppliedAt DESC,ApplicationId DESC;
            SELECT p.ApplicationId,s.Name FROM @Page p JOIN dbo.ApplicantSkills l ON l.ApplicantId=p.ApplicantId
                JOIN dbo.Skills s ON s.SkillId=l.SkillId ORDER BY s.Name,s.SkillId;
            """;
        using var rows=await db.QueryMultipleAsync(new CommandDefinition(sql,args,commandTimeout:20,cancellationToken:ct));
        if(!await rows.ReadSingleAsync<bool>())return null;
        var total=await rows.ReadSingleAsync<long>();
        var page=(await rows.ReadAsync<RecruiterApplicationRow>()).AsList();
        var skills=(await rows.ReadAsync<SkillRow>()).ToLookup(x=>x.ApplicationId);
        var result=page.Select(x=>x with{AppliedAt=Utc(x.AppliedAt),Skills=skills[x.ApplicationId].Select(s=>s.Name).ToArray()}).ToArray();
        return new(filter.Page.Page,filter.Page.PageSize,total,result);
    }

    public async Task<RecruiterApplicationDetail?> DetailAsync(int actor,int jobId,int applicationId,CancellationToken ct)
    {
        if(actor<=0||jobId<=0||applicationId<=0)return null;
        await using var db=new SqlConnection(connectionString);
        // Both IDs are required. Only scoped application, no stored names/paths or applicant's current default resume.
        // All returned recordsets join the authorized application captured by this batch.
        var sql=$"""
            DECLARE @Allowed TABLE (ApplicationId int PRIMARY KEY,ApplicantId int NOT NULL,JobId int NOT NULL,
                JobTitle nvarchar(200) NOT NULL,Status varchar(20) NOT NULL,RowVersion binary(8) NOT NULL,
                AppliedAt datetime2(3) NOT NULL,CoverLetter nvarchar(max) NULL,Email varchar(100) NOT NULL,
                ResumeId int NOT NULL);
            INSERT @Allowed
            SELECT ap.ApplicationId,a.ApplicantId,j.JobId,j.Title,ap.Status,ap.RowVer,ap.AppliedAt,
                ap.CoverLetter,u.Email,ap.ResumeId FROM {ScopedApplication}
                AND ap.ApplicationId=@applicationId;
            SELECT x.ApplicationId,x.JobId,x.JobTitle,x.Status,x.RowVersion,x.AppliedAt,x.CoverLetter,x.Email,
                r.OriginalName AS ResumeName,r.ContentType AS ResumeContentType
                FROM @Allowed x LEFT JOIN dbo.Resumes r ON r.ResumeId=x.ResumeId AND r.ApplicantId=x.ApplicantId;
            SELECT a.ApplicantId,u.FullName,a.Phone,a.BirthDate,a.Location,a.Summary,a.DesiredPosition,
                a.DesiredSalary,a.Experience,a.Education
                FROM @Allowed x JOIN dbo.Applicants a ON a.ApplicantId=x.ApplicantId
                JOIN dbo.Users u ON u.UserId=a.UserId;
            SELECT s.SkillId,s.Name,s.IsActive,l.Level,l.YearsExperience FROM @Allowed x
                JOIN dbo.ApplicantSkills l ON l.ApplicantId=x.ApplicantId JOIN dbo.Skills s ON s.SkillId=l.SkillId
                ORDER BY s.Name,s.SkillId;
            SELECT h.HistoryId,h.FromStatus,h.ToStatus,h.Reason,h.ChangedAt FROM @Allowed x
                JOIN dbo.ApplicationStatusHistory h ON h.ApplicationId=x.ApplicationId
                ORDER BY h.ChangedAt,h.HistoryId;
            """;
        using var rows=await db.QueryMultipleAsync(new CommandDefinition(sql,new{actor,jobId,applicationId},commandTimeout:20,cancellationToken:ct));
        var h=await rows.ReadSingleOrDefaultAsync<DetailHeader>();
        if(h is null)return null;
        var profile=await rows.ReadSingleAsync<ApplicantProfile>();
        profile.Skills=(await rows.ReadAsync<ProfileSkill>()).AsList();
        var history=(await rows.ReadAsync<IntakeHistory>()).Select(x=>x with{ChangedAt=Utc(x.ChangedAt)}).ToArray();
        return new(h.ApplicationId,h.JobId,h.JobTitle,h.Status,h.RowVersion,Utc(h.AppliedAt),
            h.CoverLetter,h.Email,h.ResumeName,h.ResumeContentType,profile,history);
    }
    private static DateTime Utc(DateTime value)=>DateTime.SpecifyKind(value,DateTimeKind.Utc);
}
