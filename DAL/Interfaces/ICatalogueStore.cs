using JobPortal.Model;

namespace JobPortal.DAL;

public interface ICatalogueStore
{
    Task<VacanciesCatalogue> ActiveAsync(CancellationToken ct);
    Task<IReadOnlyList<CatalogueItem>> ListAsync(string kind, CancellationToken ct);
    Task<WorkflowResult<CatalogueItem>> ChangeAsync(string kind, int actor, int? id, string? name,
        bool retire, CancellationToken ct);
    Task<WorkflowResult<SkillImportResult>> ImportSkillsAsync(int actor, IReadOnlyList<SkillImportInput> rows,
        bool preview, CancellationToken ct);
}
