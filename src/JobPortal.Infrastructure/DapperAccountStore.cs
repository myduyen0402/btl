using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperAccountStore(string connectionString) : IAccountStore
{
    private const string Fields = "UserId, FullName, Email, PasswordHash, Role, Status, CompanyId, LockedUntil";

    public Task<Account?> FindByEmailAsync(string email, CancellationToken ct)
        => ReadAsync($"SELECT {Fields} FROM dbo.Users WHERE Email = @Email AND IsDeleted = 0;",
            new { Email = new DbString { Value = email, IsAnsi = true, Length = 100 } }, ct);

    public Task<Account?> FindByIdAsync(int id, CancellationToken ct)
        => ReadAsync($"SELECT {Fields} FROM dbo.Users WHERE UserId = @Id AND IsDeleted = 0;", new { Id = id }, ct);

    private async Task<Account?> ReadAsync(string sql, object args, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.QuerySingleOrDefaultAsync<Account>(new CommandDefinition(sql, args, cancellationToken: ct));
    }


    public Task<Account?> CreateCandidateAsync(string name, string email, string passwordHash, CancellationToken ct)
        => RegisterAsync(name, email, passwordHash, null, null, ct);

    public Task<Account?> CreateRecruiterAsync(string name, string email, string passwordHash,
        string companyName, string taxCode, CancellationToken ct)
        => RegisterAsync(name, email, passwordHash, companyName, taxCode, ct);

    public async Task<bool> IsCompanyActiveAsync(int companyId, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.Companies WHERE CompanyId=@CompanyId AND IsDeleted=0 AND ApprovalStatus='Active';
            """, new { CompanyId = companyId }, cancellationToken: ct)) == 1;
    }

    private async Task<Account?> RegisterAsync(string name, string email, string passwordHash,
        string? companyName, string? taxCode, CancellationToken ct)
    {
        const string sql = """
            INSERT dbo.Users (FullName, Email, PasswordHash, Role, Status, CompanyId)
            OUTPUT inserted.UserId, inserted.FullName, inserted.Email, inserted.PasswordHash,
                   inserted.Role, inserted.Status, inserted.CompanyId, inserted.LockedUntil
            VALUES (@Name, @Email, @PasswordHash, @Role, 'Active', @CompanyId);
            """;
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        try
        {
            int? companyId = null;
            if (companyName is not null)
                companyId = await db.QuerySingleAsync<int>(new CommandDefinition("""
                    INSERT dbo.Companies(Name,TaxCode,ApprovalStatus)
                    OUTPUT inserted.CompanyId VALUES (@CompanyName,@TaxCode,'Pending');
                    """, new { CompanyName = companyName, TaxCode = taxCode }, tx, cancellationToken: ct));
            var account = await db.QuerySingleAsync<Account>(new CommandDefinition(sql, new
            {
                Name = name, Email = email, PasswordHash = passwordHash,
                Role = companyId is null ? AccountRoles.Candidate : AccountRoles.Recruiter, CompanyId = companyId
            }, tx, cancellationToken: ct));
            if (companyId is null)
                await db.ExecuteAsync(new CommandDefinition("INSERT dbo.Applicants(UserId) VALUES (@UserId);",
                    new { account.UserId }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return account;
        }
        catch (SqlException e) when (e.Number is 2601 or 2627) { return null; }
    }

    private const string Eligible = """
        WHERE UserId = @UserId AND IsDeleted = 0 AND Status = 'Active'
          AND PasswordHash COLLATE Latin1_General_100_BIN2 = @ExpectedHash
          AND (LockedUntil IS NULL OR LockedUntil <= SYSUTCDATETIME())
        """;

    public async Task RecordFailureAsync(Account account, CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Users SET
                FailedLoginCount = CASE WHEN LockedUntil IS NOT NULL THEN 1 ELSE FailedLoginCount + 1 END,
                LockedUntil = CASE WHEN LockedUntil IS NULL AND FailedLoginCount >= 4
                                   THEN DATEADD(MINUTE, 15, SYSUTCDATETIME()) ELSE NULL END,
                UpdatedAt = SYSUTCDATETIME()
            """ + Eligible + ";";
        await ExecuteAsync(sql, new { account.UserId, ExpectedHash = account.PasswordHash }, ct);
    }

    public async Task<bool> RecordSuccessAsync(Account account, string passwordHash, CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Users SET FailedLoginCount = 0, LockedUntil = NULL,
                PasswordHash = @PasswordHash, UpdatedAt = SYSUTCDATETIME()
            """ + Eligible + " AND Role = @Role AND (CompanyId = @CompanyId OR (CompanyId IS NULL AND @CompanyId IS NULL));";
        return await ExecuteAsync(sql, new { account.UserId, ExpectedHash = account.PasswordHash, PasswordHash = passwordHash,
            account.Role, account.CompanyId }, ct) == 1;
    }

    private async Task<int> ExecuteAsync(string sql, object args, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }
}


