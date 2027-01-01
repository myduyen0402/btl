using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using JobPortal.BLL;
using JobPortal.Model;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using static JobPortal.BLL.JwtAccess;

namespace JobPortal.Api;

public static class JwtConfiguration
{
    public static void Configure(WebApplicationBuilder builder)
    {
        var configured = builder.Configuration["Jwt:SigningKey"];
        byte[] bytes;
        if (string.IsNullOrWhiteSpace(configured) && builder.Environment.IsDevelopment())
            bytes = RandomNumberGenerator.GetBytes(32); // Local tokens expire on restart. No secret in source.
        else
        {
            bytes = Convert.FromBase64String(configured ?? throw new InvalidOperationException("Set Jwt__SigningKey."));
            if (bytes.Length < 32) throw new InvalidOperationException("Jwt__SigningKey must contain at least 32 random bytes.");
        }
        var key = new SymmetricSecurityKey(bytes);
        builder.Services.AddSingleton(key);
        builder.Services.AddSingleton<JwtAccess>();
        builder.Services.AddSingleton<IAccountPasswords, AccountPasswords>();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = Issuer,
                ValidateAudience = true, ValidAudience = Audience,
                ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero,
                ValidateIssuerSigningKey = true, IssuerSigningKey = key, RequireSignedTokens = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                NameClaimType = JwtRegisteredClaimNames.Sub, RoleClaimType = RoleClaim
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var principal = context.Principal!;
                    var services = context.HttpContext.RequestServices;
                    if (!int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id)
                        || await services.GetRequiredService<Accounts>().FindByIdAsync(id, context.HttpContext.RequestAborted) is not { } user
                        || !services.GetRequiredService<Accounts>().CanAuthenticate(user)
                        || principal.FindFirstValue("pv") != services.GetRequiredService<JwtAccess>().PasswordVersion(user.PasswordHash)
                        || principal.FindFirstValue(RoleClaim) != user.Role
                        || principal.FindFirstValue(CompanyClaim) != user.CompanyId?.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        context.Fail("Account is no longer authorized.");
                }
            };
        });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AccountRoles.ApproveJobs, p => p.RequireRole(AccountRoles.Admin))
            .AddPolicy(AccountRoles.ManageCompanyJobs, p => p.RequireRole(AccountRoles.Recruiter).RequireAssertion(async context =>
            {
                if (context.Resource is not HttpContext http ||
                    !int.TryParse(context.User.FindFirstValue(CompanyClaim), out var companyId)) return false;
                return await http.RequestServices.GetRequiredService<Accounts>()
                    .IsCompanyActiveAsync(companyId, http.RequestAborted);
            }))
            .AddPolicy(AccountRoles.SubmitApplications, p => p.RequireRole(AccountRoles.Candidate));
    }
}
