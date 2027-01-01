using JobPortal.Model;

namespace JobPortal.DAL;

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
