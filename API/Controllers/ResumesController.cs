using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JobPortal.Api;

public sealed record ResumeRenameInput([Required,StringLength(100)] string DisplayName);

[ApiController]
[Authorize(Policy=AccountRoles.SubmitApplications)]
[Route("api/candidate/resumes")]
public sealed class ResumesController(ResumeService resumes) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue("sub")!,System.Globalization.CultureInfo.InvariantCulture);
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        return Ok(await resumes.ListAsync(UserId,ct));
    }

    [HttpPost]
    [EnableRateLimiting("cv-upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ResumeService.RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit=ResumeService.RequestLimit,ValueCountLimit=4,ValueLengthLimit=400)]
    [ProducesResponseType<ResumeInfo>(201)]
    public async Task<IActionResult> Upload(IFormFile? file,[FromForm] string? displayName,CancellationToken ct)
    {
        await using var data=file?.OpenReadStream();
        var result=await resumes.UploadAsync(UserId,data,file?.Length??0,file?.FileName,displayName,ct);
        if(result.Status>=400)return Problem(statusCode:result.Status,title:result.Error);
        Response.Headers.CacheControl="no-store";
        return CreatedAtAction(nameof(Download),new { id=result.Value!.ResumeId },result.Value);
    }

    [HttpPut("{id:int:min(1)}")]
    public async Task<IActionResult> Rename(int id,ResumeRenameInput input,CancellationToken ct)
    {
        var result=await resumes.RenameAsync(UserId,id,input.DisplayName,ct);
        if(result.Status==400)return Problem(statusCode:400,title:result.Error);
        return Changed(result);
    }

    [HttpPost("{id:int:min(1)}/default")]
    public async Task<IActionResult> Default(int id,CancellationToken ct)
    {
        var result=await resumes.DefaultAsync(UserId,id,ct);
        if(result.Status==404)return NotFound();
        if(result.Status>=400)return Problem(statusCode:result.Status,title:result.Error);
        return Changed(result);
    }

    private IActionResult Changed(WorkflowResult<ResumeInfo> result)
    {
        Response.Headers.CacheControl="no-store";
        return result.Status==404?NotFound():Ok(result.Value);
    }

    [HttpDelete("{id:int:min(1)}")]
    public async Task<IActionResult> Delete(int id,CancellationToken ct)
        =>await resumes.DeleteAsync(UserId,id,ct)?NoContent():NotFound();

    [HttpGet("{id:int:min(1)}")]
    public async Task<IActionResult> Download(int id,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store";
        Response.Headers.XContentTypeOptions="nosniff";
        var file=await resumes.OpenAsync(UserId,ResumeAccessKind.Candidate,id,ct);
        return file is null?NotFound():File(file.Content,file.ContentType,file.DownloadName);
    }
}
