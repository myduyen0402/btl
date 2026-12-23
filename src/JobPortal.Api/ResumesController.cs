using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

[ApiController]
[Authorize(Policy=AccountRoles.SubmitApplications)]
[Route("api/candidate/resumes")]
public sealed class ResumesController(IResumeStore resumes,PrivatePdfStore disk) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue("sub")!,System.Globalization.CultureInfo.InvariantCulture);

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(PrivatePdfStore.RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit=PrivatePdfStore.RequestLimit,ValueCountLimit=4,ValueLengthLimit=400)]
    [ProducesResponseType<ResumeInfo>(201)]
    public async Task<IActionResult> Upload(IFormFile? file,CancellationToken ct)
    {
        if(file is null || file.Length==0) return Problem(statusCode:400,title:"Choose a PDF CV.");
        if(file.Length>PrivatePdfStore.Limit) return Problem(statusCode:413,title:"CV must be at most 5 MiB.");
        var proposed=Path.GetFileName(file.FileName.Replace('\\','/'));
        if (!proposed.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)) return Problem(statusCode:415,title:"Only PDF CVs are accepted.");
        var stem=new string(proposed[..^4].Where(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-').Take(96).ToArray()).Trim();
        if(stem.Length==0) stem="CV";
        await using var data=file.OpenReadStream();
        var key=await disk.SaveAsync(data,file.Length,ct);
        if(key is null) return Problem(statusCode:415,title:"Invalid PDF file.");
        var keep=false;
        try
        {
            var result=await resumes.AddAsync(UserId,new(stem,stem+".pdf",key,file.Length),ct);
            if(result.Status==ResumeWriteStatus.NoProfile) return Problem(statusCode:409,title:"Candidate profile must exist.");
            if(result.Status==ResumeWriteStatus.LimitReached) return Problem(statusCode:409,title:"At most five CVs are allowed.");
            var row=result.Resume!;
            keep=true;
            return CreatedAtAction(nameof(Download),new { id=row.ResumeId },new ResumeInfo(row.ResumeId,row.DisplayName,row.OriginalName,row.SizeBytes));
        }
        finally { if(!keep) disk.Delete(key); }
    }

    [HttpGet("{id:int:min(1)}")]
    public async Task<IActionResult> Download(int id,CancellationToken ct)
    {
        var row=await resumes.FindOwnedAsync(UserId,id,ct);
        if(row is null || disk.Open(row.StoredName) is not { } stream) return NotFound();
        Response.Headers.CacheControl="no-store";
        Response.Headers.XContentTypeOptions="nosniff";
        return File(stream,"application/pdf",row.OriginalName);
    }
}


