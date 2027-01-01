using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using JobPortal.Model;

namespace JobPortal.DAL;

public interface IDemoMail
{
    bool Enabled { get; }
    Task ResetLinkAsync(string email, string token, CancellationToken ct);
    Task WelcomeAsync(string email, CancellationToken ct);
}

public sealed class MailHogMail(IConfiguration config, bool development) : IDemoMail
{
    private string? Host => config["MailHog:Host"];
    private Uri? BaseUri
    {
        get
        {
            if (!Uri.TryCreate(config["MailHog:ResetBaseUrl"], UriKind.Absolute, out var uri)) return null;
            return uri.IsLoopback && (uri.Scheme is "http" or "https") ? uri : null;
        }
    }
    public bool Enabled => development && Host is "localhost" or "127.0.0.1" or "mailhog" &&
        BaseUri is not null;

    public Task ResetLinkAsync(string email, string token, CancellationToken ct) =>
        SendAsync(email, "Job Portal: Password reset",
            $"Open {new Uri(BaseUri!, "/api/auth/reset-form")}#{token} within 30 minutes. Ignore if not requested.", ct);

    public Task WelcomeAsync(string email, CancellationToken ct)
        => SendAsync(email, "Job Portal: Welcome", "Your demo Job Portal account is ready.", ct);

    public Task SendWorkflowAsync(WorkflowMail notice, CancellationToken ct) =>
        SendAsync(notice.Address, notice.Subject, notice.Message, ct);

    private async Task SendAsync(string email, string subject, string body, CancellationToken ct)
    {
        if (!Enabled) return;
        using var client = new SmtpClient(Host!, config.GetValue("MailHog:Port", 1025));
        using var mail = new MailMessage("no-reply@jobportal.test", email, subject, body);
        await client.SendMailAsync(mail, ct);
    }
}
