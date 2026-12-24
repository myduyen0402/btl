using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;
using System.Data;

namespace JobPortal.Infrastructure;

public sealed class DapperPublicJobDetails(string connectionString) : IPublicJobDetails
{
    // Evaluate visibility and project only public fields in a single SQL statement.
    // The management role can see its own non-public job, never another company's.
    private const string Sql = """
        SELECT j.JobId,j.Title,j.CompanyId,c.Name AS CompanyName,
               c.Industry AS CompanyIndustry,c.Address AS CompanyAddress,c.Website AS CompanyWebsite,
               c.Description AS CompanyDescription,j.CategoryId,cat.Name AS CategoryName,
               j.Description,j.Requirements,j.Benefits,j.Level,j.JobType,j.Location,j.Quantity,
               j.SalaryMin,j.SalaryMax,j.Deadline,j.Status,
               CAST(CASE WHEN @Candidate IS NOT NULL AND EXISTS (
                 SELECT 1 FROM dbo.Applications a JOIN dbo.Applicants p ON p.ApplicantId=a.ApplicantId
                 WHERE a.JobId=j.JobId AND p.UserId=@Candidate AND p.IsDeleted=0
               ) THEN 1 ELSE 0 END AS bit) AS AlreadyApplied,
               s.SkillId,s.Name,js.IsRequired
          FROM dbo.Jobs j
          JOIN dbo.Companies c ON c.CompanyId=j.CompanyId
          JOIN dbo.Categories cat ON cat.CategoryId=j.CategoryId
          LEFT JOIN dbo.JobSkills js ON js.JobId=j.JobId
          LEFT JOIN dbo.Skills s ON s.SkillId=js.SkillId
         WHERE j.JobId=@JobId AND j.IsDeleted=0 AND c.IsDeleted=0
           AND ((j.Status='Approved' AND j.Deadline>=@Today AND c.ApprovalStatus='Active')
                OR @Admin=1 OR j.CompanyId=@Company)
         ORDER BY s.Name,s.SkillId;
        """;

    public async Task<PublicJobDetail?> FindAsync(int jobId, DateOnly today, JobDetailViewer viewer, CancellationToken ct)
    {
        var args = new DynamicParameters();
        args.Add("JobId", jobId, DbType.Int32);
        args.Add("Today", today.ToDateTime(TimeOnly.MinValue), DbType.Date);
        args.Add("Admin", viewer.IsAdmin, DbType.Boolean);
        args.Add("Company", viewer.CompanyId, DbType.Int32);
        args.Add("Candidate", viewer.CandidateUserId, DbType.Int32);
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        PublicJobDetail? detail = null;
        List<PublicJobSkill> skills = [];
        // QueryAsync buffers the map calls; all rows belong to the one visible job.
        await db.QueryAsync<PublicJobDetail,PublicJobSkill,PublicJobDetail>(
            new CommandDefinition(Sql,args,commandTimeout:10,cancellationToken:ct),
            (row,skill) => {
                detail ??= row;
                if (skill is not null && skill.SkillId > 0) skills.Add(skill);
                return detail;
            }, splitOn: "SkillId");
        if (detail is not null) detail.Skills = skills;
        return detail;
    }
}
