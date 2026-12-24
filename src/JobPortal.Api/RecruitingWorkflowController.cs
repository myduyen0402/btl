using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Api;

public sealed record ProfileInput(
    [Required, StringLength(150)] string Name,
    [Required, RegularExpression(@"[0-9]{10}(-[0-9]{3})?")] string TaxCode,
    [StringLength(100)] string? Industry,
    [StringLength(30)] string? Size,
    [StringLength(255)] string? Address,
    [StringLength(200)] string? Website,
    [StringLength(10000)] string? Description);
public sealed record WorkflowReason([StringLength(255)] string? Reason);
public sealed record VacancyInput(
    [Range(1,int.MaxValue)] int CategoryId,
    [Required,StringLength(200)] string Title,
    [Required,StringLength(30000)] string Description,
    [StringLength(30000)] string? Requirements,
    [StringLength(30000)] string? Benefits,
    [Required,RegularExpression("^(Intern|Fresher|Junior|Middle|Senior|Manager)$")] string Level,
    [Required,RegularExpression("^(FullTime|PartTime|Internship|Remote)$")] string JobType,
    [StringLength(100)] string? Location,
    [Range(1,int.MaxValue)] int Quantity,
    [Range(0,int.MaxValue)] int? SalaryMin,
    [Range(0,int.MaxValue)] int? SalaryMax,
    DateOnly Deadline,
    [MaxLength(20)] JobSkillEdit[]? Skills);

[ApiController]
[Authorize]
public sealed class RecruitingWorkflowController(IRecruitingWorkflow service, TimeProvider clock, MailHogMail mail,
    ILogger<RecruitingWorkflowController> logger) : ControllerBase
{
    private int Actor => int.Parse(User.FindFirstValue("sub")!, CultureInfo.InvariantCulture);
    private int CompanyId => int.Parse(User.FindFirstValue(JwtAccess.CompanyClaim)!, CultureInfo.InvariantCulture);
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

    private async Task<IActionResult> Apply<T>(WorkflowResult<T> result)
    {
        if (result.Status >= 400) return Problem(statusCode:result.Status, title:result.Error);
        if (result.Mail is not null)
        {
            foreach (var notice in result.Mail)
            {
                try { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)); await mail.SendWorkflowAsync(notice,timeout.Token); }
                catch(Exception ex) when (ex is System.Net.Mail.SmtpException or OperationCanceledException or InvalidOperationException)
                { logger.LogWarning("SMTP demo did not deliver a workflow message; the in-app notification was kept."); }
            }
        }
        return result.Status == 204 ? NoContent() : StatusCode(result.Status, result.Value);
    }

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpGet("api/recruiter/company")]
    public async Task<IActionResult> MyCompany(CancellationToken ct) =>
        await service.CompanyAsync(CompanyId,ct) is { } company ? Ok(company) : NotFound();

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPut("api/recruiter/company")]
    public async Task<IActionResult> EditCompany(ProfileInput input, CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(input.Name)) return Problem(statusCode:400,title:"Tên công ty không được để trống.");
        if(input.Website is { Length:>0 } url && (!Uri.TryCreate(url.Trim(),UriKind.Absolute,out var uri)
            || uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host)))
            return Problem(statusCode:400,title:"Website phải là URL HTTP hoặc HTTPS.");
        return await Apply(await service.EditCompanyAsync(CompanyId,Actor,new(input.Name.Trim(),input.TaxCode,
            input.Industry?.Trim(),input.Size?.Trim(),input.Address?.Trim(),input.Website?.Trim(),input.Description?.Trim()),ct));
    }

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPost("api/recruiter/company/resubmit")]
    public async Task<IActionResult> ResubmitCompany(CancellationToken ct) =>
        await Apply(await service.CompanyActionAsync(CompanyId,Actor,"resubmit",null,ct));

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpGet("api/admin/companies/{id:int:min(1)}/profile")]
    public async Task<IActionResult> CompanyProfile(int id, CancellationToken ct) =>
        await service.CompanyAsync(id,ct) is { } company ? Ok(company) : NotFound();

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpPost("api/admin/companies/{id:int:min(1)}/approve")]
    public async Task<IActionResult> ApproveCompany(int id,CancellationToken ct) =>
        await Apply(await service.CompanyActionAsync(id,Actor,"approve",null,ct));

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpPost("api/admin/companies/{id:int:min(1)}/reject")]
    public async Task<IActionResult> RejectCompany(int id,WorkflowReason input,CancellationToken ct) =>
        await Apply(await service.CompanyActionAsync(id,Actor,"reject",input.Reason?.Trim(),ct));

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpPost("api/admin/companies/{id:int:min(1)}/lock")]
    public async Task<IActionResult> LockCompany(int id,WorkflowReason input,CancellationToken ct) =>
        await Apply(await service.CompanyActionAsync(id,Actor,"lock",input.Reason?.Trim(),ct));

    [Authorize(Roles=AccountRoles.Recruiter + "," + AccountRoles.Admin)]
    [HttpGet("api/recruiting/catalogue")]
    public async Task<IActionResult> Catalogue([FromServices] CatalogueCache cache, [FromServices] ICatalogueStore store, CancellationToken ct) => Ok(await cache.ReadAsync(store.ActiveAsync,ct));

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpGet("api/recruiter/jobs")]
    public Task<IActionResult> OwnJobs(CancellationToken ct, [FromQuery,Range(1,100000)] int page=1,
        [FromQuery,Range(1,100)] int pageSize=20,[FromQuery] string? status=null,[FromQuery,StringLength(200)] string? keyword=null,
        [FromQuery] string sort="newest") => List(CompanyId,page,pageSize,status,keyword,sort,ct);

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpGet("api/admin/jobs")]
    public Task<IActionResult> AdminJobs(CancellationToken ct, [FromQuery,Range(1,100000)] int page=1,
        [FromQuery,Range(1,100)] int pageSize=20,[FromQuery] string? status="Pending",[FromQuery,StringLength(200)] string? keyword=null,
        [FromQuery] string sort="newest") => List(null,page,pageSize,status,keyword,sort,ct);

    private async Task<IActionResult> List(int? company,int page,int size,string? status,string? keyword,string sort,CancellationToken ct)
    {
        if(status is not (null or "All" or "Draft" or "Pending" or "Approved" or "Rejected" or "Closed" or "Expired")
            || sort is not ("newest" or "deadline" or "title"))
            return Problem(statusCode:400,title:"Trạng thái hoặc kiểu sắp xếp không hợp lệ.");
        return Ok(await service.JobsAsync(company,new(new(page,size), status=="All"?null:status,keyword,sort),ct));
    }

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpGet("api/recruiter/jobs/{id:int:min(1)}")]
    public async Task<IActionResult> OwnJob(int id,CancellationToken ct) =>
        await service.JobAsync(CompanyId,id,ct) is { } job ? Ok(job):NotFound();

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpGet("api/admin/jobs/{id:int:min(1)}")]
    public async Task<IActionResult> AdminJob(int id,CancellationToken ct) =>
        await service.JobAsync(null,id,ct) is { } job ? Ok(job):NotFound();

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPost("api/recruiter/jobs")]
    public Task<IActionResult> CreateJob(VacancyInput input,CancellationToken ct) => Save(null,input,ct);

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPut("api/recruiter/jobs/{id:int:min(1)}")]
    public Task<IActionResult> EditJob(int id,VacancyInput input,CancellationToken ct) => Save(id,input,ct);

    private async Task<IActionResult> Save(int? id,VacancyInput input,CancellationToken ct)
    {
        var skills=input.Skills??[];
        if(string.IsNullOrWhiteSpace(input.Title)||string.IsNullOrWhiteSpace(input.Description)||
            input.SalaryMin>input.SalaryMax || input.Deadline<Today ||
            skills.Any(x=>x is null || x.SkillId<=0) || skills.Select(x=>x.SkillId).Distinct().Count()!=skills.Length)
            return Problem(statusCode:400,title:"Kiểm tra tiêu đề, mô tả, mức lương, hạn nộp và danh sách kỹ năng.");
        return await Apply(await service.SaveJobAsync(CompanyId,Actor,id,new(input.CategoryId,input.Title.Trim(),
            input.Description.Trim(),input.Requirements?.Trim(),input.Benefits?.Trim(),input.Level,input.JobType,
            input.Location?.Trim(),input.Quantity,input.SalaryMin,input.SalaryMax,input.Deadline,skills),Today,ct));
    }

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpDelete("api/recruiter/jobs/{id:int:min(1)}")]
    public Task<IActionResult> DeleteJob(int id,CancellationToken ct) => Act(CompanyId,id,"delete",null,ct);

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPost("api/recruiter/jobs/{id:int:min(1)}/submit")]
    public Task<IActionResult> SubmitJob(int id,CancellationToken ct) => Act(CompanyId,id,"submit",null,ct);

    [Authorize(Roles=AccountRoles.Recruiter)]
    [HttpPost("api/recruiter/jobs/{id:int:min(1)}/close")]
    public Task<IActionResult> CloseJob(int id,CancellationToken ct) => Act(CompanyId,id,"close",null,ct);

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpPost("api/admin/jobs/{id:int:min(1)}/approve")]
    public Task<IActionResult> ApproveJob(int id,CancellationToken ct) => Act(null,id,"approve",null,ct);

    [Authorize(Roles=AccountRoles.Admin)]
    [HttpPost("api/admin/jobs/{id:int:min(1)}/reject")]
    public Task<IActionResult> RejectJob(int id,WorkflowReason input,CancellationToken ct) => Act(null,id,"reject",input.Reason?.Trim(),ct);

    private async Task<IActionResult> Act(int? company,int id,string action,string? reason,CancellationToken ct) =>
        await Apply(await service.JobActionAsync(company,Actor,id,action,reason,Today,ct));
}
