using JobPortal.DAL;
using JobPortal.Model;

namespace JobPortal.BLL;

public sealed class ResumeService(IResumeStore resumes,PrivatePdfStore disk,IResumeAccess access)
{
    public const int RequestLimit=PrivatePdfStore.RequestLimit;
    private ResumeInfo Info(ResumeRow row)=>new(row.ResumeId,row.DisplayName,row.OriginalName,row.SizeBytes,
        row.ContentType,row.IsDefault,DateTime.SpecifyKind(row.UploadedAt,DateTimeKind.Utc),
        disk.Exists(row.StoredName,row.SizeBytes,row.ContentType));
    private static string? Display(string? value)
    {
        var text=value?.Trim();
        return !string.IsNullOrWhiteSpace(text)&&text.Length<=100&&!text.Any(char.IsControl)?text:null;
    }
    public async Task<ResumeInfo[]> ListAsync(int userId,CancellationToken ct)
        =>(await resumes.ListOwnedAsync(userId,ct)).Select(Info).ToArray();
    public async Task<WorkflowResult<ResumeInfo>> UploadAsync(int userId,Stream? data,long length,string? fileName,string? displayName,CancellationToken ct)
    {
        if(data is null||length==0)return new(400,Error:"Choose a PDF or DOCX CV.");
        if(length>PrivatePdfStore.Limit)return new(413,Error:"CV must be at most 5 MiB.");
        var proposed=Path.GetFileName((fileName??"").Replace('\\','/'));
        var extension=Path.GetExtension(proposed).ToLowerInvariant();
        if(extension is not (".pdf" or ".docx"))return new(415,Error:"Only PDF and DOCX CVs are accepted.");
        var stem=new string(proposed[..^extension.Length].Where(c=>char.IsLetterOrDigit(c)||c is ' ' or '_' or '-').Take(96).ToArray()).Trim();
        if(stem.Length==0)stem="CV";
        var display=displayName is null?stem:Display(displayName);
        if(display is null)return new(400,Error:"Display name must be 1–100 text characters.");
        var contentType=extension==".pdf"?PrivatePdfStore.PdfContentType:PrivatePdfStore.DocxContentType;
        var key=await disk.SaveAsync(data,length,extension,ct);
        if(key is null)return new(415,Error:"Invalid or unsupported CV content.");
        // Never delete a potentially committed file after an uncertain SQL outcome.
        var result=await resumes.AddAsync(userId,new(display,stem+extension,key,length,contentType),ct);
        if(result.Status!=ResumeWriteStatus.Saved)
        {
            disk.Delete(key);
            return result.Status==ResumeWriteStatus.NoProfile?new(409,Error:"Candidate profile must exist."):
                new(409,Error:"At most five active CVs are allowed.");
        }
        return new(201,Info(result.Resume!));
    }
    public async Task<WorkflowResult<ResumeInfo>> RenameAsync(int userId,int id,string displayName,CancellationToken ct)
    {
        var display=Display(displayName);
        if(display is null)return new(400,Error:"Display name must be 1–100 text characters.");
        return Changed(await resumes.RenameAsync(userId,id,display,ct));
    }
    public async Task<WorkflowResult<ResumeInfo>> DefaultAsync(int userId,int id,CancellationToken ct)
    {
        var row=await resumes.FindOwnedAsync(userId,id,ct);
        if(row is null)return new(404);
        if(!disk.Exists(row.StoredName,row.SizeBytes,row.ContentType))return new(409,Error:"CV file is unavailable.");
        return Changed(await resumes.SetDefaultAsync(userId,id,ct));
    }
    private WorkflowResult<ResumeInfo> Changed(ResumeChange result)=>result.Status==ResumeChangeStatus.NotFound
        ?new(404):new(200,Info(result.Resume!));
    public async Task<bool> DeleteAsync(int userId,int id,CancellationToken ct)
        =>(await resumes.SoftDeleteAsync(userId,id,ct)).Status!=ResumeChangeStatus.NotFound;
    public Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct)
        =>access.OpenAsync(actor,kind,id,ct);
}
