using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using JobPortal.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace JobPortal.Api;

public static class NewPassword
{
    public static bool Valid(string password) => password.Length >= 12 && !password.Contains('\0')
        && Encoding.UTF8.GetByteCount(password) <= 72 && password.Any(char.IsLetter) && password.Any(char.IsDigit);
}
public interface IDemoMail
{
    bool Enabled { get; }
    Task ResetLinkAsync(string email, string token, CancellationToken ct);
    Task WelcomeAsync(string email, CancellationToken ct);
}

public sealed class MailHogMail(IConfiguration config, IWebHostEnvironment env) : IDemoMail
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
    public bool Enabled => env.IsDevelopment() && Host is "localhost" or "127.0.0.1" or "mailhog" &&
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

public sealed record ForgotInput([Required, EmailAddress, StringLength(100)] string Email);
public sealed record ResetInput(
    [Required, RegularExpression(@"[A-Za-z0-9_-]{43}")] string Token,
    [Required, StringLength(72, MinimumLength = 12)] string Password);

[ApiController]
[AllowAnonymous]
[Route("api/auth")]
public sealed class PasswordResetController(IAccountStore accounts, IAccountPasswords passwords,
    IPasswordResetStore resets, IDemoMail mail) : ControllerBase
{
    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Forgot(ForgotInput input, CancellationToken ct)
    {
        if (!mail.Enabled) return Problem(statusCode: 503, title: "Demo mail is not configured.");
        var account = await accounts.FindByEmailAsync(input.Email.Trim().ToLowerInvariant(), ct);
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        if (account is not null && (account.PasswordHash.StartsWith("b1:", StringComparison.Ordinal)
            || account.PasswordHash.StartsWith("AQAAAA", StringComparison.Ordinal))
            && await resets.CreateAsync(account, Digest(token), ct))
        {
            try { await mail.ResetLinkAsync(account.Email, token, ct); }
            catch (SmtpException) { /* Same outward result so mail failure doesn't reveal the account. */ }
        }
        return Accepted(new { message = "If the account can receive a reset link, check the demo mailbox." });
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Reset(ResetInput input, CancellationToken ct)
    {
        if (!NewPassword.Valid(input.Password)) return Problem(statusCode: 400, title: "Invalid password length or format.");
        return await resets.UseAsync(Digest(input.Token), passwords.Hash(input.Password), ct)
            ? NoContent()
            : Problem(statusCode: 400, title: "Invalid, used or expired reset token.");
    }

    [HttpGet("reset-form")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Form()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Content("""
            <!doctype html><html lang="vi"><meta charset="utf-8"><title>Job Portal - Reset</title>
            <h1>Đặt lại mật khẩu</h1><form id="f"><label>Mật khẩu mới
            <input type="password" autocomplete="new-password" required minlength="12" maxlength="72" id="p"></label>
            <button>Lưu mật khẩu</button></form><p id="status" role="status"></p>
            <script>
            const token = location.hash.slice(1);
            history.replaceState(null, '', location.pathname);
            document.querySelector('form').onsubmit = async e => {
              e.preventDefault();
              const input = document.querySelector('#p'), status = document.querySelector('#status');
              try {
                const response = await fetch('/api/auth/reset-password', {
                  method:'POST', headers:{'Content-Type':'application/json'}, body:JSON.stringify({token,password:input.value})
                });
                status.textContent = response.ok ? 'Đã đổi mật khẩu. Hãy đăng nhập lại.' : 'Không đổi được. Kiểm tra mật khẩu hoặc xin liên kết mới.';
                if (response.ok) input.value = '';
              } catch { status.textContent = 'Không kết nối được API.'; }
            };
            </script></html>
            """, "text/html; charset=utf-8");
    }

    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
}


