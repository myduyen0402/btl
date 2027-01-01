namespace JobPortal.Model;

public sealed record ExportApplicant(int ApplicationId,string FullName,string Email,string? Phone,string? Skills,DateTime AppliedAt,string Status);
public sealed record ApplicationExportRows(int CompanyId,IReadOnlyList<ExportApplicant> Rows);
public sealed record ApplicationExportStatus(Guid ExportId,int JobId,string Status,DateTime RequestedAt,DateTime? CompletedAt,int? RowCount);
public sealed record ApplicationExportClaim(Guid ExportId,int JobId,int UserId,string Role,int ScopeCompanyId,Guid ClaimToken);
public sealed record ApplicationExportDownload(int JobId,string Status,byte[]? Content);
