using JobPortal.Model;
using JobPortal.DAL;

namespace JobPortal.BLL;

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

    public Task<Account?> FindByIdAsync(int id,CancellationToken ct)=>store.FindByIdAsync(id,ct);
    public Task<bool> IsCompanyActiveAsync(int companyId,CancellationToken ct)=>store.IsCompanyActiveAsync(companyId,ct);

    public bool CanAuthenticate(Account account) => account.Status == "Active"
        && (account.LockedUntil is null || account.LockedUntil <= clock.GetUtcNow().UtcDateTime)
        && (account.Role is AccountRoles.Admin or AccountRoles.Candidate
            || (account.Role == AccountRoles.Recruiter && account.CompanyId is > 0));
    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
