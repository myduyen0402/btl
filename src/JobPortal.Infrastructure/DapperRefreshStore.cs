using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperRefreshStore(string connectionString) : IRefreshStore
{
    private const string ReadUser = """
        SELECT UserId, FullName, Email, PasswordHash, Role, Status, CompanyId, LockedUntil
        FROM dbo.Users WITH (UPDLOCK, ROWLOCK)
        WHERE UserId = @Id AND IsDeleted = 0 AND Status = 'Active'
          AND (LockedUntil IS NULL OR LockedUntil <= SYSUTCDATETIME());
        """;
    private const string Insert = """
        INSERT dbo.RefreshTokens(UserId, TokenHash, ExpiresAt)
        OUTPUT inserted.RefreshTokenId VALUES (@UserId,@Hash,@ExpiresAt);
        """;
    private const string FindToken = """
        SELECT RefreshTokenId, UserId, ExpiresAt, RevokedAt, ReplacedById
        FROM dbo.RefreshTokens
        WHERE TokenHash COLLATE Latin1_General_100_BIN2 = @Hash;
        """;
    private const string RevokeFamily = """
        ;WITH Descendants AS (
            SELECT RefreshTokenId, ReplacedById FROM dbo.RefreshTokens WHERE RefreshTokenId=@Root
            UNION ALL
            SELECT t.RefreshTokenId, t.ReplacedById FROM dbo.RefreshTokens t
            JOIN Descendants d ON t.RefreshTokenId=d.ReplacedById
        )
        UPDATE t SET RevokedAt=SYSUTCDATETIME()
        FROM dbo.RefreshTokens t JOIN Descendants d ON t.RefreshTokenId=d.RefreshTokenId
        WHERE t.RevokedAt IS NULL OPTION(MAXRECURSION 0);
        """;

    public async Task<bool> CreateAsync(Account account, string hash, DateTime expiresAt, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        var current = await ReadAccount(db, tx, account.UserId, ct);
        if (current is null || current.PasswordHash != account.PasswordHash || current.Role != account.Role
            || current.CompanyId != account.CompanyId) return false;
        await db.QuerySingleAsync<int>(new CommandDefinition(Insert,
            new { account.UserId, Hash = hash, ExpiresAt = expiresAt }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<RefreshGrant?> RotateAsync(string previousHash, string replacementHash, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        var snapshot = await FindAsync(db, null, previousHash, ct);
        if (snapshot is null) return null;
        await using var tx = db.BeginTransaction();
        var account = await ReadAccount(db, tx, snapshot.UserId, ct);
        if (account is null) return null;
        var status = await FindAsync(db, tx, previousHash, ct);
        if (status is null) return null;
        if (status.RevokedAt is not null)
        {
            await RevokeAsync(db, tx, status.RefreshTokenId, ct);
            await tx.CommitAsync(ct);
            return null;
        }

        var active = await db.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.RefreshTokens WHERE RefreshTokenId=@Id AND ExpiresAt>SYSUTCDATETIME();",
            new { Id = status.RefreshTokenId }, tx, cancellationToken: ct));
        if (active == 0) return null;
        var replacement = await db.QuerySingleAsync<int>(new CommandDefinition(Insert,
            new { status.UserId, Hash = replacementHash, status.ExpiresAt }, tx, cancellationToken: ct));
        await db.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.RefreshTokens SET RevokedAt=SYSUTCDATETIME(), ReplacedById=@New
            WHERE RefreshTokenId=@Old;
            """, new { New = replacement, Old = status.RefreshTokenId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return new(account, DateTime.SpecifyKind(status.ExpiresAt, DateTimeKind.Utc));
    }

    public async Task RevokeAsync(string hash, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        var token = await FindAsync(db, null, hash, ct);
        if (token is null) return;
        await using var tx = db.BeginTransaction();
        // Same user-row lock ordering as rotation, including accounts now disabled.
        await db.QuerySingleOrDefaultAsync<int>(new CommandDefinition(
            "SELECT UserId FROM dbo.Users WITH (UPDLOCK, ROWLOCK) WHERE UserId=@UserId;",
            new { token.UserId }, tx, cancellationToken: ct));
        await RevokeAsync(db, tx, token.RefreshTokenId, ct);
        await tx.CommitAsync(ct);
    }

    private static Task<Account?> ReadAccount(SqlConnection db, SqlTransaction tx, int id, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<Account>(new CommandDefinition(ReadUser, new { Id = id }, tx, cancellationToken: ct));

    private static Task<TokenRow?> FindAsync(SqlConnection db, SqlTransaction? tx, string hash, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<TokenRow>(new CommandDefinition(FindToken,
            new { Hash = new DbString { Value = hash, IsAnsi = true, Length = 64 } }, tx, cancellationToken: ct));

    private static Task RevokeAsync(SqlConnection db, SqlTransaction tx, int root, CancellationToken ct) =>
        db.ExecuteAsync(new CommandDefinition(RevokeFamily, new { Root = root }, tx, cancellationToken: ct));

    private sealed record TokenRow(int RefreshTokenId, int UserId, DateTime ExpiresAt, DateTime? RevokedAt, int? ReplacedById);
}

