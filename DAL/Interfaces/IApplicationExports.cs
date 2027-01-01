using JobPortal.Model;

namespace JobPortal.DAL;

public interface IApplicationExports
{
    Task<ApplicationExportRows?> ReadRowsAsync(int actor,string role,int jobId,int? scopeCompanyId,int limit,CancellationToken ct);
    Task<bool> RecordImmediateAsync(int actor,string role,int jobId,int scopeCompanyId,int count,CancellationToken ct);
    Task<ApplicationExportStatus?> EnqueueAsync(int actor,string role,int jobId,int scopeCompanyId,CancellationToken ct);
    Task<IReadOnlyList<ApplicationExportStatus>> ListAsync(int actor,string role,CancellationToken ct);
    Task<ApplicationExportStatus?> StatusAsync(int actor,string role,Guid exportId,CancellationToken ct);
    Task<ApplicationExportDownload?> DownloadAsync(int actor,string role,Guid exportId,CancellationToken ct);
    Task<ApplicationExportClaim?> ClaimAsync(CancellationToken ct);
    Task<bool> CompleteAsync(ApplicationExportClaim claim,int rowCount,byte[] content,CancellationToken ct);
    Task FailAsync(ApplicationExportClaim claim,bool denied,CancellationToken ct);
}
