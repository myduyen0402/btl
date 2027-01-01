using JobPortal.DAL;
using JobPortal.Model;
using Microsoft.Extensions.Logging;

namespace JobPortal.BLL;

public sealed class RecruitingWorkflowService(IRecruitingWorkflow store,TimeProvider clock,MailHogMail mail,
    ILogger<RecruitingWorkflowService> logger)
{
    private DateOnly Today=>DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
    public Task<CompanyProfile?> CompanyAsync(int company,CancellationToken ct)=>store.CompanyAsync(company,ct);
    public Task<WorkflowResult<CompanyProfile>> EditCompanyAsync(int company,int actor,CompanyProfileEdit edit,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(edit.Name))return Task.FromResult(new WorkflowResult<CompanyProfile>(400,Error:"Tên công ty không được để trống."));
        if(edit.Website is { Length:>0 } url&&(!Uri.TryCreate(url.Trim(),UriKind.Absolute,out var uri)
            ||uri.Scheme is not ("http" or "https")||string.IsNullOrWhiteSpace(uri.Host)))
            return Task.FromResult(new WorkflowResult<CompanyProfile>(400,Error:"Website phải là URL HTTP hoặc HTTPS."));
        return NotifyAsync(store.EditCompanyAsync(company,actor,edit with {Name=edit.Name.Trim(),
            Industry=edit.Industry?.Trim(),Size=edit.Size?.Trim(),Address=edit.Address?.Trim(),
            Website=edit.Website?.Trim(),Description=edit.Description?.Trim()},ct));
    }
    public Task<WorkflowResult<CompanyProfile>> CompanyActionAsync(int company,int actor,string action,string? reason,CancellationToken ct)
        =>NotifyAsync(store.CompanyActionAsync(company,actor,action,reason?.Trim(),ct));
    public Task<PageResult<Vacancy>> JobsAsync(int? company,VacancyFilter filter,CancellationToken ct)=>store.JobsAsync(company,filter,ct);
    public Task<Vacancy?> JobAsync(int? company,int job,CancellationToken ct)=>store.JobAsync(company,job,ct);
    public Task<WorkflowResult<Vacancy>> SaveJobAsync(int company,int actor,int? job,VacancyEdit edit,CancellationToken ct)
    {
        var today=Today;
        if(string.IsNullOrWhiteSpace(edit.Title)||string.IsNullOrWhiteSpace(edit.Description)||
            edit.SalaryMin>edit.SalaryMax||edit.Deadline<today||
            edit.Skills.Any(x=>x is null||x.SkillId<=0)||edit.Skills.Select(x=>x.SkillId).Distinct().Count()!=edit.Skills.Count)
            return Task.FromResult(new WorkflowResult<Vacancy>(400,Error:"Kiểm tra tiêu đề, mô tả, mức lương, hạn nộp và danh sách kỹ năng."));
        return NotifyAsync(store.SaveJobAsync(company,actor,job,edit with{Title=edit.Title.Trim(),
            Description=edit.Description.Trim(),Requirements=edit.Requirements?.Trim(),Benefits=edit.Benefits?.Trim(),
            Location=edit.Location?.Trim()},today,ct));
    }
    public Task<WorkflowResult<Vacancy>> JobActionAsync(int? company,int actor,int job,string action,string? reason,CancellationToken ct)
        =>NotifyAsync(store.JobActionAsync(company,actor,job,action,reason?.Trim(),Today,ct));
    private async Task<WorkflowResult<T>> NotifyAsync<T>(Task<WorkflowResult<T>> operation)
    {
        var result=await operation;
        if(result.Status>=400||result.Mail is null)return result;
        foreach(var notice in result.Mail)
        {
            try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));await mail.SendWorkflowAsync(notice,timeout.Token);}
            catch(Exception ex) when(ex is System.Net.Mail.SmtpException or OperationCanceledException or InvalidOperationException)
            {logger.LogWarning("SMTP demo did not deliver a workflow message; the in-app notification was kept.");}
        }
        return result;
    }
}
