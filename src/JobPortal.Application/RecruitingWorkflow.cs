namespace JobPortal.Application;

public sealed record CompanyProfile(int CompanyId, string Name, string TaxCode, string? Industry, string? Size,
    string? Address, string? Website, string? Description, string? LogoPath, string ApprovalStatus, string? RejectReason);
public sealed record CompanyProfileEdit(string Name, string TaxCode, string? Industry, string? Size,
    string? Address, string? Website, string? Description);
public sealed record JobSkillEdit(int SkillId, bool IsRequired);
public sealed record JobSkill(int SkillId, string Name, bool IsActive, bool IsRequired);
public sealed record VacanciesChoice(int Id, string Name);
public sealed record VacanciesCatalogue(IReadOnlyList<VacanciesChoice> Categories, IReadOnlyList<VacanciesChoice> Skills);
public sealed record VacancyEdit(int CategoryId, string Title, string Description, string? Requirements, string? Benefits,
    string Level, string JobType, string? Location, int Quantity, int? SalaryMin, int? SalaryMax, DateOnly Deadline,
    IReadOnlyList<JobSkillEdit> Skills);
public sealed record Vacancy(int JobId, int CompanyId, int CategoryId, int CreatedBy, string Title, string Description,
    string? Requirements, string? Benefits, string Level, string JobType, string? Location, int Quantity,
    int? SalaryMin, int? SalaryMax, DateTime Deadline, string Status, string? RejectReason, bool IsDeleted)
{
    public IReadOnlyList<JobSkill> Skills { get; init; } = [];
}
public sealed record WorkflowMail(string Address, string Subject, string Message);
public sealed record WorkflowResult<T>(int Status, T? Value = default, string? Error = null,
    IReadOnlyList<WorkflowMail>? Mail = null);
public sealed record VacancyFilter(PageRequest Page, string? Status, string? Keyword, string Sort);

public interface IRecruitingWorkflow
{
    Task<CompanyProfile?> CompanyAsync(int id, CancellationToken ct);
    Task<WorkflowResult<CompanyProfile>> EditCompanyAsync(int company, int actor, CompanyProfileEdit edit, CancellationToken ct);
    Task<WorkflowResult<CompanyProfile>> CompanyActionAsync(int company, int actor, string action, string? reason, CancellationToken ct);
    Task<VacanciesCatalogue> CatalogueAsync(CancellationToken ct);
    Task<PageResult<Vacancy>> JobsAsync(int? company, VacancyFilter filter, CancellationToken ct);
    Task<Vacancy?> JobAsync(int? company, int job, CancellationToken ct);
    Task<WorkflowResult<Vacancy>> SaveJobAsync(int company, int actor, int? job, VacancyEdit edit, DateOnly today, CancellationToken ct);
    Task<WorkflowResult<Vacancy>> JobActionAsync(int? company, int actor, int job, string action, string? reason, DateOnly today, CancellationToken ct);
}
