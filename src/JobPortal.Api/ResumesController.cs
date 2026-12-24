using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JobPortal.Api;

public sealed record ResumeRenameInput([Required,StringLength(100)] string DisplayName);

[ApiController]
[Authorize(Policy=AccountRoles.SubmitApplications)]
[Route("api/candidate/resumes")]
public sealed class ResumesController(IResumeStore resumes,PrivatePdfStore disk) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue("sub")!,System.Globalization.CultureInfo.InvariantCulture);
    private ResumeInfo Info(ResumeRow row)=>new(row.ResumeId,row.DisplayName,row.OriginalName,row.SizeBytes,
        row.ContentType,row.IsDefault,DateTime.SpecifyKind(row.UploadedAt,DateTimeKind.Utc),
        disk.Exists(row.StoredName,row.SizeBytes,row.ContentType));
    private static string? Display(string? value)
    {
        var text=value?.Trim();
        return !string.IsNullOrWhiteSpace(text)&&text.Length<=100&&!text.Any(char.IsControl)?text:null;
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        return Ok((await resumes.ListOwnedAsync(UserId,ct)).Select(Info).ToArray());
    }

    [HttpPost]
    [EnableRateLimiting("cv-upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(PrivatePdfStore.RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit=PrivatePdfStore.RequestLimit,ValueCountLimit=4,ValueLengthLimit=400)]
    [ProducesResponseType<ResumeInfo>(201)]
    public async Task<IActionResult> Upload(IFormFile? file,[FromForm] string? displayName,CancellationToken ct)
    {
        if(file is null||file.Length==0)return Problem(statusCode:400,title:"Choose a PDF or DOCX CV.");
        if(file.Length>PrivatePdfStore.Limit)return Problem(statusCode:413,title:"CV must be at most 5 MiB.");
        var proposed=Path.GetFileName(file.FileName.Replace('\\','/'));
        var extension=Path.GetExtension(proposed).ToLowerInvariant();
        if(extension is not (".pdf" or ".docx"))return Problem(statusCode:415,title:"Only PDF and DOCX CVs are accepted.");
        var stem=new string(proposed[..^extension.Length].Where(c=>char.IsLetterOrDigit(c)||c is ' ' or '_' or '-').Take(96).ToArray()).Trim();
        if(stem.Length==0)stem="CV";
        var display=displayName is null?stem:Display(displayName);
        if(display is null)return Problem(statusCode:400,title:"Display name must be 1–100 text characters.");
        var contentType=extension==".pdf"?PrivatePdfStore.PdfContentType:PrivatePdfStore.DocxContentType;
        await using var data=file.OpenReadStream();
        var key=await disk.SaveAsync(data,file.Length,extension,ct);
        if(key is null)return Problem(statusCode:415,title:"Invalid or unsupported CV content.");
        // Remove only when the repository definitively rejects the new row. If a commit result is uncertain,
        // retaining the randomly named private file is safer than destroying a potentially committed CV.
        var result=await resumes.AddAsync(UserId,new(display,stem+extension,key,file.Length,contentType),ct);
        if(result.Status!=ResumeWriteStatus.Saved)
        {
            disk.Delete(key);
            return result.Status==ResumeWriteStatus.NoProfile
                ?Problem(statusCode:409,title:"Candidate profile must exist.")
                :Problem(statusCode:409,title:"At most five active CVs are allowed.");
        }
        var row=result.Resume!;
        Response.Headers.CacheControl="no-store";
        return CreatedAtAction(nameof(Download),new { id=row.ResumeId },Info(row));
    }

    [HttpPut("{id:int:min(1)}")]
    public async Task<IActionResult> Rename(int id,ResumeRenameInput input,CancellationToken ct)
    {
        var display=Display(input.DisplayName);
        if(display is null)return Problem(statusCode:400,title:"Display name must be 1–100 text characters.");
        return Changed(await resumes.RenameAsync(UserId,id,display,ct));
    }

    [HttpPost("{id:int:min(1)}/default")]
    public async Task<IActionResult> Default(int id,CancellationToken ct)
    {
        var row=await resumes.FindOwnedAsync(UserId,id,ct);
        if(row is null)return NotFound();
        if(!disk.Exists(row.StoredName,row.SizeBytes,row.ContentType))
            return Problem(statusCode:409,title:"CV file is unavailable.");
        return Changed(await resumes.SetDefaultAsync(UserId,id,ct));
    }

    private IActionResult Changed(ResumeChange result)
    {
        Response.Headers.CacheControl="no-store";
        return result.Status==ResumeChangeStatus.NotFound?NotFound():Ok(Info(result.Resume!));
    }

    [HttpDelete("{id:int:min(1)}")]
    public async Task<IActionResult> Delete(int id,CancellationToken ct)
        =>(await resumes.SoftDeleteAsync(UserId,id,ct)).Status==ResumeChangeStatus.NotFound?NotFound():NoContent();

    [HttpGet("{id:int:min(1)}")]
    public async Task<IActionResult> Download(int id,CancellationToken ct)
    {
        var row=await resumes.FindOwnedAsync(UserId,id,ct);
        if(row is null || disk.OpenVerified(row.StoredName,row.SizeBytes,row.ContentType) is not { } stream)return NotFound();
        Response.Headers.CacheControl="no-store";
        Response.Headers.XContentTypeOptions="nosniff";
        return File(stream,row.ContentType,row.OriginalName);
    }
}

