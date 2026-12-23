namespace JobPortal.Domain;

public sealed record PublicJob(int JobId, string Title, string CompanyName, string? Location,
    string JobType, string Level, int? SalaryMin, int? SalaryMax, DateTime Deadline);
