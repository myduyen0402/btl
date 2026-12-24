using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record ApplicantProfileInput(
    [Required,StringLength(100)] string FullName,
    [StringLength(20)] string? Phone,
    DateOnly? BirthDate,
    [StringLength(100)] string? Location,
    [StringLength(10000)] string? Summary,
    [StringLength(100)] string? DesiredPosition,
    [Range(0,int.MaxValue)] int? DesiredSalary,
    [StringLength(10000)] string? Experience,
    [StringLength(10000)] string? Education,
    [Required,MaxLength(50)] ProfileSkillEdit[] Skills);

[ApiController]
[Authorize]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ApplicantProfilesController(IApplicantProfiles profiles,TimeProvider clock) : ControllerBase
{
    private int UserId=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);

    [Authorize(Roles=AccountRoles.Candidate),HttpGet("api/candidate/profile")]
    public async Task<IActionResult> Own(CancellationToken ct)=>
        await profiles.OwnAsync(UserId,ct) is {} value?Ok(value):NotFound();

    [Authorize(Roles=AccountRoles.Candidate),HttpPut("api/candidate/profile")]
    public async Task<IActionResult> Save(ApplicantProfileInput input,CancellationToken ct)
    {
        var today=DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        var value=new ApplicantProfileEdit(input.FullName,input.Phone,input.BirthDate,input.Location,input.Summary,
            input.DesiredPosition,input.DesiredSalary,input.Experience,input.Education,input.Skills);
        var normalized=ProfileRules.Normalize(value,today);
        if(normalized.Value is null)return Problem(statusCode:400,title:normalized.Error);
        var result=await profiles.SaveAsync(UserId,normalized.Value,today,ct);
        return result.Status>=400?Problem(statusCode:result.Status,title:result.Error):StatusCode(result.Status,result.Value);
    }

    [Authorize(Roles=AccountRoles.Recruiter),HttpGet("api/recruiter/applicants/{id:int:min(1)}")]
    public async Task<IActionResult> Recruiter(int id,CancellationToken ct)
    {
        if(!int.TryParse(User.FindFirstValue(JwtAccess.CompanyClaim),out var companyId))return Forbid();
        // A missing foreign profile and an inaccessible one are indistinguishable.
        return await profiles.RecruiterViewAsync(companyId,id,ct) is {} value?Ok(value):NotFound();
    }
}
