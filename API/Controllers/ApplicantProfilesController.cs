using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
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
public sealed class ApplicantProfilesController(ApplicantProfilesService profiles) : ControllerBase
{
    private int UserId=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);

    [Authorize(Roles=AccountRoles.Candidate),HttpGet("api/candidate/profile")]
    public async Task<IActionResult> Own(CancellationToken ct)=>
        await profiles.OwnAsync(UserId,ct) is {} value?Ok(value):NotFound();

    [Authorize(Roles=AccountRoles.Candidate),HttpPut("api/candidate/profile")]
    public async Task<IActionResult> Save(ApplicantProfileInput input,CancellationToken ct)
    {
        var value=new ApplicantProfileEdit(input.FullName,input.Phone,input.BirthDate,input.Location,input.Summary,
            input.DesiredPosition,input.DesiredSalary,input.Experience,input.Education,input.Skills);
        var result=await profiles.SaveAsync(UserId,value,ct);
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
