using JobPortal.Model;

namespace JobPortal.DAL;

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
