using JobPortal.DAL;
using JobPortal.Model;
using Microsoft.Extensions.Logging;

namespace JobPortal.BLL;

public sealed class CandidateApplicationsService(ICandidateApplications applications,MailHogMail mail,
    ILogger<CandidateApplicationsService> logger)
{
    public async Task<ApplicationSubmission> SubmitAsync(int actor,CandidateApplicationInput input,CancellationToken ct)
    {
        var result=await applications.SubmitAsync(actor,input,ct);
        if(result.Status<400&&mail.Enabled&&result.Confirmation is {} notice)
        {
            try { using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await mail.SendWorkflowAsync(notice,timeout.Token); }
            catch(Exception ex) when(ex is System.Net.Mail.SmtpException or OperationCanceledException or InvalidOperationException or FormatException)
            { logger.LogWarning("SMTP demo did not deliver application confirmation; in-app notification retained."); }
        }
        return result;
    }
    public Task<PageResult<CandidateApplicationItem>> ListAsync(int actor,PageRequest page,CancellationToken ct)
        =>applications.ListAsync(actor,page,ct);
}
