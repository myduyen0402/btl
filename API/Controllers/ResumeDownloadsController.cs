using System.Globalization;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

[ApiController]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ResumeDownloadsController(ResumeService access):ControllerBase
{
    private int Actor=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpGet("api/recruiter/applications/{id:int:min(1)}/resume")]
    public Task<IActionResult> ForApplication(int id,CancellationToken ct)
        =>Download(ResumeAccessKind.RecruiterApplication,id,ct);

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpGet("api/admin/resumes/{id:int:min(1)}/download")]
    public Task<IActionResult> Admin(int id,CancellationToken ct)
        =>Download(ResumeAccessKind.Admin,id,ct);

    private async Task<IActionResult> Download(ResumeAccessKind kind,int id,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        Response.Headers.XContentTypeOptions="nosniff";
        var file=await access.OpenAsync(Actor,kind,id,ct);
        return file is null?NotFound():File(file.Content,file.ContentType,file.DownloadName);
    }
}
