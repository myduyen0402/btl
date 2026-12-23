namespace JobPortal.Application;

public interface IPasswordResetStore
{
    Task<bool> CreateAsync(Account account, string tokenHash, CancellationToken ct);
    Task<bool> UseAsync(string tokenHash, string passwordHash, CancellationToken ct);
}

