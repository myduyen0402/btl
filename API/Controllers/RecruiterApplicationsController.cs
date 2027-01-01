using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

[ApiController]
[Authorize(Roles=AccountRoles.Recruiter)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
[Route("api/recruiter/jobs/{jobId:int:min(1)}/applications")]
public sealed class RecruiterApplicationsController(RecruiterApplicationsService service):ControllerBase
{
    private int Actor=>int.Parse(User.FindFirstValue("sub")!,CultureInfo.InvariantCulture);
    [HttpGet]
    public async Task<IActionResult> List(int jobId,CancellationToken ct,
        [FromQuery,Range(1,100000)]int page=1,[FromQuery,Range(1,100)]int pageSize=12,
        [FromQuery]string? status=null,[FromQuery,Range(1,int.MaxValue)]int? skillId=null,
        [FromQuery,StringLength(100)]string? name=null)
    {
        var filter=new RecruiterApplicationFilter(new(page,pageSize),status=="All"?null:status,skillId,name);
        if(!filter.IsValid)return Problem(statusCode:400,title:"Bộ lọc ứng viên không hợp lệ.");
        var result=await service.ListAsync(Actor,jobId,filter,ct);
        return result is null?NotFound():Ok(result);
    }
    [HttpGet("{applicationId:int:min(1)}")]
    public async Task<IActionResult> Detail(int jobId,int applicationId,CancellationToken ct)=>
        await service.DetailAsync(Actor,jobId,applicationId,ct) is {} result?Ok(result):NotFound();
}
