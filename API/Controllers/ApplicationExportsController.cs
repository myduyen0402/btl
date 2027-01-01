using System.Globalization;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

[ApiController]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ApplicationExportsController(ApplicationExportService exports):ControllerBase
{
    private int Actor=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);
    private void PrivateHeaders(){Response.Headers.CacheControl="no-store";Response.Headers.XContentTypeOptions="nosniff";}
    private static string Filename(int jobId)=>$"ung-vien-tin-{jobId}.xlsx";

    [Authorize(Roles=AccountRoles.Recruiter),HttpPost("api/recruiter/jobs/{jobId:int:min(1)}/applications/export")]
    public Task<IActionResult> RecruiterExport(int jobId,CancellationToken ct)=>Export(jobId,AccountRoles.Recruiter,ct);
    [Authorize(Roles=AccountRoles.Admin),HttpPost("api/admin/jobs/{jobId:int:min(1)}/applications/export")]
    public Task<IActionResult> AdminExport(int jobId,CancellationToken ct)=>Export(jobId,AccountRoles.Admin,ct);

    [Authorize(Roles=AccountRoles.Recruiter),HttpGet("api/recruiter/applications/exports")]
    public Task<IActionResult> RecruiterList(CancellationToken ct)=>List(AccountRoles.Recruiter,ct);
    [Authorize(Roles=AccountRoles.Admin),HttpGet("api/admin/applications/exports")]
    public Task<IActionResult> AdminList(CancellationToken ct)=>List(AccountRoles.Admin,ct);

    [Authorize(Roles=AccountRoles.Recruiter),HttpGet("api/recruiter/applications/exports/{exportId:guid}")]
    public Task<IActionResult> RecruiterStatus(Guid exportId,CancellationToken ct)=>StatusFor(AccountRoles.Recruiter,exportId,ct);
    [Authorize(Roles=AccountRoles.Admin),HttpGet("api/admin/applications/exports/{exportId:guid}")]
    public Task<IActionResult> AdminStatus(Guid exportId,CancellationToken ct)=>StatusFor(AccountRoles.Admin,exportId,ct);

    [Authorize(Roles=AccountRoles.Recruiter),HttpGet("api/recruiter/applications/exports/{exportId:guid}/download")]
    public Task<IActionResult> RecruiterDownload(Guid exportId,CancellationToken ct)=>Download(AccountRoles.Recruiter,exportId,ct);
    [Authorize(Roles=AccountRoles.Admin),HttpGet("api/admin/applications/exports/{exportId:guid}/download")]
    public Task<IActionResult> AdminDownload(Guid exportId,CancellationToken ct)=>Download(AccountRoles.Admin,exportId,ct);

    private async Task<IActionResult> Export(int jobId,string role,CancellationToken ct)
    {
        PrivateHeaders();
        var result=await exports.ExportAsync(Actor,role,jobId,ct);
        if(result.Status==404)return NotFound();
        if(result.Status==202)
        {
            Response.Headers.Location=$"/api/{role.ToLowerInvariant()}/applications/exports/{result.Scheduled!.ExportId:D}";
            return StatusCode(202,result.Scheduled);
        }
        if(result.Status==422)return Problem(statusCode:422,title:result.Error);
        return File(result.Content!,ApplicationExportWorkbook.ContentType,Filename(jobId));
    }
    private async Task<IActionResult> List(string role,CancellationToken ct)
    {PrivateHeaders();return Ok(await exports.ListAsync(Actor,role,ct));}
    private async Task<IActionResult> StatusFor(string role,Guid exportId,CancellationToken ct)
    {PrivateHeaders();var value=await exports.StatusAsync(Actor,role,exportId,ct);return value is null?NotFound():Ok(value);}
    private async Task<IActionResult> Download(string role,Guid exportId,CancellationToken ct)
    {
        PrivateHeaders();
        var result=await exports.DownloadAsync(Actor,role,exportId,ct);
        if(result is null)return NotFound();
        if(result.Status=="Expired")return Problem(statusCode:410,title:"Tệp đã hết thời hạn tải.");
        return result.Status=="Ready"&&result.Content is {Length:>0}
            ?File(result.Content,ApplicationExportWorkbook.ContentType,Filename(result.JobId))
            :Problem(statusCode:409,title:"Tệp chưa sẵn sàng hoặc không còn khả dụng.");
    }
}
