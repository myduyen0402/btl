using JobPortal.Model;
using JobPortal.DAL;

namespace JobPortal.BLL;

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
