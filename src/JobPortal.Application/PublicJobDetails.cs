namespace JobPortal.Application;

public sealed class PublicJobDetail
{
    public int JobId { get; set; }
    public string Title { get; set; } = "";
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = "";
    public string? CompanyIndustry { get; set; }
    public string? CompanyAddress { get; set; }
    public string? CompanyWebsite { get; set; }
    public string? CompanyDescription { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Requirements { get; set; }
    public string? Benefits { get; set; }
    public string Level { get; set; } = "";
    public string JobType { get; set; } = "";
    public string? Location { get; set; }
    public int Quantity { get; set; }
    public int? SalaryMin { get; set; }
    public int? SalaryMax { get; set; }
    public DateTime Deadline { get; set; }
    public string Status { get; set; } = "";
    public bool AlreadyApplied { get; set; }
    public IReadOnlyList<PublicJobSkill> Skills { get; set; } = [];
}
public sealed class PublicJobSkill
{
    public int SkillId { get; set; }
    public string Name { get; set; } = "";
    public bool IsRequired { get; set; }
}

// Identity comes from a validated access token, never query string or request body.
public sealed record JobDetailViewer(bool IsAdmin, int? CompanyId, int? CandidateUserId);
public interface IPublicJobDetails
{
    Task<PublicJobDetail?> FindAsync(int jobId, DateOnly today, JobDetailViewer viewer, CancellationToken ct);
}
