using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record IntakeInput([Required]byte[] RowVersion,[StringLength(255)]string? Reason=null);
public sealed record IntakeStatusInput([Required]string Status,[Required]byte[] RowVersion,[StringLength(255)]string? Reason=null);

[ApiController]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ApplicationIntakeController(ApplicationIntakeService intake):ControllerBase
{
    private int Actor=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);
    private IActionResult Result(IntakeResult result)
    {
        if(result.Status<400)return StatusCode(result.Status,result.Value);
        var problem=new ProblemDetails{Status=result.Status,Title=result.Error};
        problem.Extensions["code"]=result.Code;
        return new ObjectResult(problem){StatusCode=result.Status,ContentTypes={"application/problem+json"}};
    }
    [Authorize(Roles=AccountRoles.Candidate),HttpGet("api/candidate/applications/{id:int:min(1)}")]
    public async Task<IActionResult> Candidate(int id,CancellationToken ct)=>
        await intake.DetailAsync(Actor,false,id,ct) is {} value?Ok(value):NotFound();
    [Authorize(Roles=AccountRoles.Recruiter),HttpGet("api/recruiter/applications/{id:int:min(1)}")]
    public async Task<IActionResult> Recruiter(int id,CancellationToken ct)=>
        await intake.DetailAsync(Actor,true,id,ct) is {} value?Ok(value):NotFound();
    [Authorize(Roles=AccountRoles.Candidate),HttpPost("api/candidate/applications/{id:int:min(1)}/withdraw")]
    public async Task<IActionResult> Withdraw(int id,IntakeInput input,CancellationToken ct)=>
        Result(await intake.ChangeAsync(Actor,false,id,ApplicationEvent.Withdraw,new(input.RowVersion,input.Reason),ct));
    [Authorize(Roles=AccountRoles.Recruiter),HttpPut("api/recruiter/applications/{id:int:min(1)}/status")]
    public async Task<IActionResult> Change(int id,IntakeStatusInput input,CancellationToken ct)
    {
        var result=await intake.ChangeRecruiterStatusAsync(Actor,id,input.Status,new(input.RowVersion,input.Reason),ct);
        return result is null?NotFound():Result(result);
    }
}
