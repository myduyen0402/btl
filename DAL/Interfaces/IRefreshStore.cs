using JobPortal.Model;

namespace JobPortal.DAL;

public interface IRefreshStore
{
    Task<bool> CreateAsync(Account account, string hash, DateTime expiresAt, CancellationToken ct);
    Task<RefreshGrant?> RotateAsync(string previousHash, string replacementHash, CancellationToken ct);
    Task RevokeAsync(string hash, CancellationToken ct);
}
