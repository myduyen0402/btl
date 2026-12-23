using System.Data;
using Dapper;
using JobPortal.Application;
using JobPortal.Domain;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperPublicJobRepository(string connectionString) : IPublicJobRepository
{
    private const string VisibleJobs = """
        FROM dbo.Jobs AS j
        INNER JOIN dbo.Companies AS c ON c.CompanyId = j.CompanyId
        WHERE j.Status = 'Approved' AND j.IsDeleted = 0 AND j.Deadline >= @Today
          AND c.ApprovalStatus = 'Active' AND c.IsDeleted = 0
          AND (@Keyword IS NULL OR j.Title LIKE @Keyword ESCAPE '~'
               OR c.Name LIKE @Keyword ESCAPE '~' OR j.Description LIKE @Keyword ESCAPE '~')
          AND (@Location IS NULL OR j.Location LIKE @Location ESCAPE '~')
          AND (@CategoryId IS NULL OR j.CategoryId = @CategoryId)
          AND (@Level IS NULL OR j.Level = @Level)
          AND (@JobType IS NULL OR j.JobType = @JobType)
          AND (@MinSalary IS NULL OR j.SalaryMax >= @MinSalary)
          AND (@SkillMinimum = 0 OR (
            SELECT COUNT(*)
            FROM dbo.JobSkills AS js
            INNER JOIN dbo.Skills AS s ON s.SkillId = js.SkillId AND s.IsActive = 1
            WHERE js.JobId = j.JobId AND js.SkillId IN @SkillIds
          ) >= @SkillMinimum)
        """;

    public async Task<JobPage> SearchAsync(JobSearch filter, DateOnly today, CancellationToken cancellationToken)
    {
        // Only fixed, server-owned expressions may be substituted into ORDER BY.
        var order = filter.Sort switch
        {
            JobSort.Salary => "j.SalaryMax DESC, j.CreatedAt DESC, j.JobId DESC",
            JobSort.Deadline => "j.Deadline ASC, j.CreatedAt DESC, j.JobId DESC",
            _ => "j.CreatedAt DESC, j.JobId DESC"
        };
        var sql = $"SELECT COUNT(*) {VisibleJobs};\n" + $"""
            SELECT j.JobId, j.Title, c.Name AS CompanyName, j.Location, j.JobType,
                   j.Level, j.SalaryMin, j.SalaryMax, j.Deadline
            {VisibleJobs}
            ORDER BY {order}
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;
        var args = new DynamicParameters();
        args.Add("Today", today.ToDateTime(TimeOnly.MinValue), DbType.Date);
        args.Add("Keyword", Like(filter.Keyword), DbType.String, size: 402);
        args.Add("Location", Like(filter.Location), DbType.String, size: 202);
        args.Add("CategoryId", filter.CategoryId, DbType.Int32);
        args.Add("Level", filter.Level, DbType.AnsiString, size: 30);
        args.Add("JobType", filter.JobType, DbType.AnsiString, size: 30);
        args.Add("SkillIds", filter.SkillIds.ToArray());
        args.Add("SkillMinimum", filter.SkillIds.Count == 0 ? 0 :
            filter.SkillMatch == SkillMatch.All ? filter.SkillIds.Count : 1);
        args.Add("MinSalary", filter.MinSalary, DbType.Int32);
        args.Add("Offset", ((long)filter.Page - 1) * filter.PageSize, DbType.Int64);
        args.Add("PageSize", filter.PageSize, DbType.Int32);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        using var results = await connection.QueryMultipleAsync(new CommandDefinition(
            sql, args, commandTimeout: 10, cancellationToken: cancellationToken));
        var count = await results.ReadSingleAsync<int>();
        var jobs = (await results.ReadAsync<PublicJob>()).AsList();
        return new JobPage(filter.Page, filter.PageSize, count, jobs);
    }

    private static string? Like(string? text) => text is null ? null : "%" + text
        .Replace("~", "~~").Replace("%", "~%").Replace("_", "~_").Replace("[", "~[") + "%";
}
