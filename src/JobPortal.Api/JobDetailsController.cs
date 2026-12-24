using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using JobPortal.Application;

namespace JobPortal.Api;

[ApiController]
[Route("api/jobs")]
public sealed class JobDetailsController(IPublicJobDetails details, TimeProvider clock) : ControllerBase
{
    [HttpGet("{id:int:min(1)}")]
    [ProducesResponseType<PublicJobDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var isAdmin = User.IsInRole(AccountRoles.Admin);
        int? company = User.IsInRole(AccountRoles.Recruiter) &&
            int.TryParse(User.FindFirstValue(JwtAccess.CompanyClaim), out var companyId)
            ? companyId : null;
        int? candidate = User.IsInRole(AccountRoles.Candidate) &&
            int.TryParse(User.FindFirstValue("sub"), out var candidateId)
            ? candidateId : null;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        return await details.FindAsync(id,today,new(isAdmin,company,candidate),ct) is { } job
            ? Ok(job) : NotFound();
    }
}
