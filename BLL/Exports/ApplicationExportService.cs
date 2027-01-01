using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed record ExportRequestResult(int Status,byte[]? Content=null,ApplicationExportStatus? Scheduled=null,string? Error=null);

public sealed class ApplicationExportService(IApplicationExports exports)
{
    public async Task<ExportRequestResult> ExportAsync(int actor,string role,int jobId,CancellationToken ct)
    {
        var snapshot=await exports.ReadRowsAsync(actor,role,jobId,null,ApplicationExportWorkbook.ImmediateLimit+1,ct);
        if(snapshot is null)return new(404);
        if(snapshot.Rows.Count>ApplicationExportWorkbook.ImmediateLimit)
        {
            var scheduled=await exports.EnqueueAsync(actor,role,jobId,snapshot.CompanyId,ct);
            return scheduled is null?new(404):new(202,Scheduled:scheduled);
        }
        byte[] bytes;
        try{bytes=ApplicationExportWorkbook.Write(snapshot.Rows);}
        catch(InvalidDataException){return new(422,Error:"Dữ liệu vượt giới hạn của tệp Excel.");}
        return await exports.RecordImmediateAsync(actor,role,jobId,snapshot.CompanyId,snapshot.Rows.Count,ct)
            ?new(200,Content:bytes):new(404);
    }
    public Task<IReadOnlyList<ApplicationExportStatus>> ListAsync(int actor,string role,CancellationToken ct)
        =>exports.ListAsync(actor,role,ct);
    public Task<ApplicationExportStatus?> StatusAsync(int actor,string role,Guid exportId,CancellationToken ct)
        =>exports.StatusAsync(actor,role,exportId,ct);
    public Task<ApplicationExportDownload?> DownloadAsync(int actor,string role,Guid exportId,CancellationToken ct)
        =>exports.DownloadAsync(actor,role,exportId,ct);
}
