using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using JobPortal.Model;

namespace JobPortal.BLL;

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

}
