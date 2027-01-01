namespace JobPortal.Model;

public sealed record CatalogueItem(int Id, string Name, bool IsActive);
public sealed record SkillImportInput(int Row, string? Name, string? Error);
public sealed record SkillImportRow(int Row, string? Name, string Status, string Message);
public sealed record SkillImportResult(bool Preview, IReadOnlyList<SkillImportRow> Rows);
