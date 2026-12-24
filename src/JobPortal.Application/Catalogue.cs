namespace JobPortal.Application;

public sealed record CatalogueItem(int Id, string Name, bool IsActive);
public sealed record SkillImportInput(int Row, string? Name, string? Error);
public sealed record SkillImportRow(int Row, string? Name, string Status, string Message);
public sealed record SkillImportResult(bool Preview, IReadOnlyList<SkillImportRow> Rows);

public interface ICatalogueStore
{
    Task<VacanciesCatalogue> ActiveAsync(CancellationToken ct);
    Task<IReadOnlyList<CatalogueItem>> ListAsync(string kind, CancellationToken ct);
    Task<WorkflowResult<CatalogueItem>> ChangeAsync(string kind, int actor, int? id, string? name,
        bool retire, CancellationToken ct);
    Task<WorkflowResult<SkillImportResult>> ImportSkillsAsync(int actor, IReadOnlyList<SkillImportInput> rows,
        bool preview, CancellationToken ct);
}

