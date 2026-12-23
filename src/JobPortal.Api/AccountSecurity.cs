using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using JobPortal.Application;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace JobPortal.Api;

public sealed record AccessToken(string Token, string TokenType, int ExpiresIn, AccountView Account, string? RefreshToken = null, DateTime? RefreshExpiresAt = null);

public sealed class AccountPasswords : IAccountPasswords
{
    private const string ManagedPrefix = "b1:";
    private readonly PasswordHasher<object> legacy = new();
    private readonly object marker = new();
    private readonly string dummy;

    public AccountPasswords() => dummy = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    public string Hash(string password)
    {
        if (!CanHash(password)) throw new ArgumentException("Invalid password encoding or length.", nameof(password));
        return ManagedPrefix + BCrypt.Net.BCrypt.HashPassword(password, workFactor: 11);
    }

    public bool Verify(string? hash, string password, out bool needsRehash)
    {
        needsRehash = false;
        if (hash?.StartsWith("AQAAAA", StringComparison.Ordinal) == true)
        {
            PasswordVerificationResult result;
            try { result = legacy.VerifyHashedPassword(marker, hash, password); }
            catch (FormatException) { return false; }
            needsRehash = result != PasswordVerificationResult.Failed && CanHash(password);
            return result != PasswordVerificationResult.Failed;
        }

        // Unprefixed seed hashes are shared fixtures and intentionally not usable.
        var supported = hash?.StartsWith(ManagedPrefix, StringComparison.Ordinal) == true && CanHash(password);
        var encoded = (supported ? hash! : dummy)[ManagedPrefix.Length..];
        try { return BCrypt.Net.BCrypt.Verify(CanHash(password) ? password : "unsupported-length", encoded) && supported; }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }

    private static bool CanHash(string password) =>
        !password.Contains('\0') && System.Text.Encoding.UTF8.GetByteCount(password) <= 72;
}

public sealed class JwtAccess(SymmetricSecurityKey key, TimeProvider clock)
{
    public const string Issuer = "JobPortal", Audience = "JobPortal.Api", RoleClaim = "role", CompanyClaim = "company_id";
    public const int LifetimeMinutes = 15;

    public string PasswordVersion(string hash) => Convert.ToHexString(
        HMACSHA256.HashData(key.Key, System.Text.Encoding.UTF8.GetBytes("JobPortal/pv:" + hash)));

    public AccessToken Issue(Account account)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, account.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(RoleClaim, account.Role),
            new("pv", PasswordVersion(account.PasswordHash)),
        ];
        if (account.CompanyId is int id)
            claims.Add(new(CompanyClaim, id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var token = new JwtSecurityToken(Issuer, Audience, claims, now, now.AddMinutes(LifetimeMinutes),
            new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new(new JwtSecurityTokenHandler().WriteToken(token), "Bearer", LifetimeMinutes * 60, AccountView.From(account));
    }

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
                        || await services.GetRequiredService<IAccountStore>().FindByIdAsync(id, context.HttpContext.RequestAborted) is not { } user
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
                return await http.RequestServices.GetRequiredService<IAccountStore>()
                    .IsCompanyActiveAsync(companyId, http.RequestAborted);
            }))
            .AddPolicy(AccountRoles.SubmitApplications, p => p.RequireRole(AccountRoles.Candidate));
    }
}

public sealed class BearerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any()
            || !metadata.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any()) return;
        operation.Security = [new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
        }];
    }
}





