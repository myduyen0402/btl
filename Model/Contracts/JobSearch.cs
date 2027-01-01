namespace JobPortal.Model;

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
