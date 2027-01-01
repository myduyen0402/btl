using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using JobPortal.Model;
using JobPortal.BLL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JobPortal.Api;

public sealed class RegisterRequest
{
    [Required, StringLength(100)] public string FullName { get; init; } = "";
    [Required, EmailAddress, RegularExpression(@"[!-~]+"), StringLength(100)] public string Email { get; init; } = "";
    [Required, StringLength(72, MinimumLength = 12)] public string Password { get; init; } = "";
    public string? Role { get; init; }
    [StringLength(150)] public string? CompanyName { get; init; }
    [RegularExpression(@"[0-9]{10}(-[0-9]{3})?")] public string? TaxCode { get; init; }
}

public sealed class RefreshRequest
{
    [Required, RegularExpression(@"[A-Za-z0-9_-]{43}")] public string RefreshToken { get; init; } = "";
}

public sealed class LoginRequest
{
    [Required, EmailAddress, RegularExpression(@"[!-~]+"), StringLength(100)] public string Email { get; init; } = "";
    [Required, StringLength(128)] public string Password { get; init; } = "";
}

[ApiController]
[Route("api/auth")]
[Authorize]
public sealed class AuthController(Accounts accounts, RefreshSessions sessions, AccountRegistrationService registration) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<AccountView>(201)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var result=await registration.RegisterAsync(request.FullName,request.Email,request.Password,request.Role,
            request.CompanyName,request.TaxCode,ct);
        return result.Status>=400?Problem(statusCode:result.Status,title:result.Error):
            Created(Url.Action(nameof(Me))??"/api/auth/me",AccountView.From(result.Value!));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<AccessToken>(200)]
    [ProducesResponseType<ProblemDetails>(401)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var account = await accounts.LoginAsync(request.Email, request.Password, ct);
        var issued = account is null ? null : await sessions.SignInAsync(account, ct);
        if (issued is null) return Problem(statusCode: 401, title: "Invalid credentials or unavailable account.");
        return TokenResponse(issued);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType<AccessToken>(200)]
    [ProducesResponseType<ProblemDetails>(401)]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken ct)
    {
        var token = await sessions.RefreshAsync(request.RefreshToken, ct);
        return token is null ? Problem(statusCode: 401, title: "Invalid or expired refresh token.") : TokenResponse(token);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await sessions.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }

    private IActionResult TokenResponse(AccessToken issued)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        return Ok(issued);
    }

    [HttpGet("me")]
    public async Task<ActionResult<AccountView>> Me(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub), out var id)
            || await accounts.FindByIdAsync(id, ct) is not { } account || !accounts.CanAuthenticate(account))
            return Unauthorized();
        return Ok(AccountView.From(account));
    }

    // Read-only checks for the three action policies, until their business routes are implemented.
    [HttpGet("permissions/approve-jobs")]
    [Authorize(Policy = AccountRoles.ApproveJobs)]
    public IActionResult CanApproveJobs() => NoContent();

    [HttpGet("permissions/manage-company-jobs")]
    [Authorize(Policy = AccountRoles.ManageCompanyJobs)]
    public IActionResult CanManageCompanyJobs() => NoContent();

    [HttpGet("permissions/submit-applications")]
    [Authorize(Policy = AccountRoles.SubmitApplications)]
    public IActionResult CanSubmitApplications() => NoContent();
}
