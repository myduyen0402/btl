using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record ApplicationInput([Range(1,int.MaxValue)]int JobId,
    [Range(1,int.MaxValue)]int ResumeId,[StringLength(10000)]string? CoverLetter=null);

[ApiController]
[Authorize(Policy=AccountRoles.SubmitApplications)]
[Route("api/candidate/applications")]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class CandidateApplicationsController(ICandidateApplications applications,MailHogMail mail,
    ILogger<CandidateApplicationsController> logger):ControllerBase
{
    private int Actor=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);

    [HttpPost]
    [ProducesResponseType<ApplicationReceipt>(201)]
    public async Task<IActionResult> Submit(ApplicationInput input,CancellationToken ct)
    {
        var result=await applications.SubmitAsync(Actor,new(input.JobId,input.ResumeId,input.CoverLetter),ct);
        if(result.Status>=400)
        {
            var problem=new ProblemDetails { Status=result.Status,Title=result.Error };
            problem.Extensions["code"]=result.Code;
            return new ObjectResult(problem){StatusCode=result.Status,ContentTypes={"application/problem+json"}};
        }
        if(mail.Enabled&&result.Confirmation is {} notice)
        {
            try { using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await mail.SendWorkflowAsync(notice,timeout.Token); }
            catch(Exception ex) when(ex is System.Net.Mail.SmtpException or OperationCanceledException or InvalidOperationException or FormatException)
            { logger.LogWarning("SMTP demo did not deliver application confirmation; in-app notification retained."); }
        }
        return StatusCode(result.Status,result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> Mine([FromQuery]int page=1,[FromQuery]int pageSize=20,CancellationToken ct=default)
    {
        var query=new PageRequest(page,pageSize);
        if(!query.IsValid)return Problem(statusCode:400,title:"Trang không hợp lệ.");
        return Ok(await applications.ListAsync(Actor,query,ct));
    }
}
