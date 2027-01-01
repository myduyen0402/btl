using System.Security.Cryptography;
using System.Text;
using JobPortal.Model;
using JobPortal.DAL;
using Microsoft.AspNetCore.WebUtilities;

namespace JobPortal.BLL;

public sealed class RefreshSessions(IRefreshStore store, JwtAccess jwt, TimeProvider clock)
{
    public async Task<AccessToken?> SignInAsync(Account account, CancellationToken ct)
    {
        var (token, hash) = CreateSecret();
        var expiry = DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().AddDays(7).ToUnixTimeSeconds()).UtcDateTime;
        return await store.CreateAsync(account, hash, expiry, ct)
            ? jwt.Issue(account) with { RefreshToken = token, RefreshExpiresAt = expiry }
            : null;
    }

    public async Task<AccessToken?> RefreshAsync(string previous, CancellationToken ct)
    {
        var (token, hash) = CreateSecret();
        var grant = await store.RotateAsync(Digest(previous), hash, ct);
        return grant is null ? null : jwt.Issue(grant.Account) with { RefreshToken = token, RefreshExpiresAt = grant.ExpiresAt };
    }

    public Task LogoutAsync(string token, CancellationToken ct) => store.RevokeAsync(Digest(token), ct);

    private static (string Token, string Hash) CreateSecret()
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (token, Digest(token));
    }

    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
}
