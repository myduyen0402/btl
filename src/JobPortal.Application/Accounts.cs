namespace JobPortal.Application;

public static class AccountRoles
{
    public const string Admin = "Admin", Recruiter = "Recruiter", Candidate = "Candidate";
    public const string ApproveJobs = "ApproveJobs", ManageCompanyJobs = "ManageCompanyJobs", SubmitApplications = "SubmitApplications";
}

public sealed record Account(int UserId, string FullName, string Email, string PasswordHash, string Role,
    string Status, int? CompanyId, DateTime? LockedUntil);
public sealed record AccountView(int UserId, string FullName, string Email, string Role, int? CompanyId)
{
    public static AccountView From(Account a) => new(a.UserId, a.FullName, a.Email, a.Role, a.CompanyId);
}

public interface IAccountStore
{
    Task<Account?> FindByEmailAsync(string email, CancellationToken ct);
    Task<Account?> FindByIdAsync(int id, CancellationToken ct);
    Task<Account?> CreateCandidateAsync(string name, string email, string passwordHash, CancellationToken ct);
    Task<Account?> CreateRecruiterAsync(string name, string email, string passwordHash,
        string companyName, string taxCode, CancellationToken ct);
    Task<bool> IsCompanyActiveAsync(int companyId, CancellationToken ct);
    Task RecordFailureAsync(Account account, CancellationToken ct);
    Task<bool> RecordSuccessAsync(Account account, string passwordHash, CancellationToken ct);
}

public interface IAccountPasswords
{
    string Hash(string password);
    bool Verify(string? hash, string password, out bool needsRehash);
}

public sealed class Accounts(IAccountStore store, IAccountPasswords passwords, TimeProvider clock)
{
    public Task<Account?> RegisterAsync(string name, string email, string password, CancellationToken ct)
        => store.CreateCandidateAsync(name.Trim(), NormalizeEmail(email), passwords.Hash(password), ct);

    public Task<Account?> RegisterRecruiterAsync(string name, string email, string password, string companyName,
        string taxCode, CancellationToken ct)
        => store.CreateRecruiterAsync(name.Trim(), NormalizeEmail(email), passwords.Hash(password), companyName.Trim(), taxCode, ct);

    public async Task<Account?> LoginAsync(string email, string password, CancellationToken ct)
    {
        var account = await store.FindByEmailAsync(NormalizeEmail(email), ct);
        var valid = passwords.Verify(account?.PasswordHash, password, out var rehash);
        if (account is null || !CanAuthenticate(account))
            return null;
        if (!valid)
        {
            await store.RecordFailureAsync(account, ct);
            return null;
        }
        var newHash = rehash ? passwords.Hash(password) : account.PasswordHash;
        return await store.RecordSuccessAsync(account, newHash, ct)
            ? account with { PasswordHash = newHash } : null;
    }

    public bool CanAuthenticate(Account account) => account.Status == "Active"
        && (account.LockedUntil is null || account.LockedUntil <= clock.GetUtcNow().UtcDateTime)
        && (account.Role is AccountRoles.Admin or AccountRoles.Candidate
            || (account.Role == AccountRoles.Recruiter && account.CompanyId is > 0));
    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}





