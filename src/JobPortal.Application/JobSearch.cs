using JobPortal.Domain;

namespace JobPortal.Application;

public enum JobSort { Newest, Salary, Deadline }
public enum SkillMatch { Any, All }

public sealed record JobSearch(string? Keyword, string? Location, IReadOnlyList<int> SkillIds,
    int? CategoryId, string? Level, string? JobType, int? MinSalary, SkillMatch SkillMatch,
    JobSort Sort, int Page, int PageSize);

public sealed record JobPage(int Page, int PageSize, int TotalItems, IReadOnlyList<PublicJob> Items)
{
    // Keep the name returned by the first iteration for existing callers.
    public int Total => TotalItems;
    public int TotalPages => (int)((TotalItems + (long)PageSize - 1) / PageSize);
}

public interface IPublicJobRepository
{
    Task<JobPage> SearchAsync(JobSearch filter, DateOnly today, CancellationToken cancellationToken);
}

public sealed class SearchJobs(IPublicJobRepository repository, TimeProvider clock)
{
    private static readonly TimeZoneInfo VietNam =
        TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");

    public Task<JobPage> ExecuteAsync(JobSearch filter, CancellationToken cancellationToken)
    {
        var localTime = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), VietNam);
        return repository.SearchAsync(filter with
        {
            Keyword = Clean(filter.Keyword),
            Location = Clean(filter.Location),
            SkillIds = filter.SkillIds.Distinct().ToArray()
        }, DateOnly.FromDateTime(localTime.Date), cancellationToken);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
