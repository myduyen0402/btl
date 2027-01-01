using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace JobPortal.Api;

public sealed record ForgotInput([Required, EmailAddress, StringLength(100)] string Email);
public sealed record ResetInput(
    [Required, RegularExpression(@"[A-Za-z0-9_-]{43}")] string Token,
    [Required, StringLength(72, MinimumLength = 12)] string Password);

[ApiController]
[AllowAnonymous]
[Route("api/auth")]
public sealed class PasswordResetController(PasswordResetService service) : ControllerBase
{
    [HttpPost("forgot-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Forgot(ForgotInput input, CancellationToken ct)
    {
        if(!await service.ForgotAsync(input.Email,ct))return Problem(statusCode:503,title:"Demo mail is not configured.");
        return Accepted(new { message = "If the account can receive a reset link, check the demo mailbox." });
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Reset(ResetInput input, CancellationToken ct)
    {
        if (!NewPassword.Valid(input.Password)) return Problem(statusCode: 400, title: "Invalid password length or format.");
        return await service.ResetAsync(input.Token,input.Password,ct)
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

}
