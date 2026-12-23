using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperPasswordResetStore(string connectionString) : IPasswordResetStore
{
    public async Task<bool> CreateAsync(Account account, string tokenHash, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        var found = await db.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT PasswordHash FROM dbo.Users WITH (UPDLOCK, ROWLOCK)
            WHERE UserId=@UserId AND IsDeleted=0 AND Status='Active';
            """, new { account.UserId }, tx, cancellationToken: ct));
        if (found != account.PasswordHash) return false;
        await db.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.PasswordResetTokens SET UsedAt=SYSUTCDATETIME()
            WHERE UserId=@UserId AND UsedAt IS NULL;
            INSERT dbo.PasswordResetTokens(UserId,TokenHash,ExpiresAt)
            VALUES (@UserId,@Hash,DATEADD(MINUTE,30,SYSUTCDATETIME()));
            """, new { account.UserId, Hash=tokenHash }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> UseAsync(string tokenHash, string passwordHash, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        var hash = new DbString { Value=tokenHash, IsAnsi=true, Length=64 };
        var id = await db.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT UserId FROM dbo.PasswordResetTokens
            WHERE TokenHash COLLATE Latin1_General_100_BIN2=@Hash AND UsedAt IS NULL AND ExpiresAt>SYSUTCDATETIME();
            """, new { Hash=hash }, cancellationToken: ct));
        if (id is null) return false;
        await using var tx = db.BeginTransaction();
        var user = await db.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT UserId FROM dbo.Users WITH (UPDLOCK, ROWLOCK)
            WHERE UserId=@Id AND IsDeleted=0 AND Status='Active';
            """, new { Id=id }, tx, cancellationToken: ct));
        if (user is null) return false;
        var used = await db.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.PasswordResetTokens SET UsedAt=SYSUTCDATETIME()
            WHERE UserId=@Id AND TokenHash COLLATE Latin1_General_100_BIN2=@Hash
              AND UsedAt IS NULL AND ExpiresAt>SYSUTCDATETIME();
            """, new { Id=id, Hash=hash }, tx, cancellationToken: ct));
        if (used != 1) return false;
        await db.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.Users SET PasswordHash=@Password,FailedLoginCount=0,LockedUntil=NULL,UpdatedAt=SYSUTCDATETIME()
            WHERE UserId=@Id;
            UPDATE dbo.PasswordResetTokens SET UsedAt=SYSUTCDATETIME()
            WHERE UserId=@Id AND UsedAt IS NULL;
            UPDATE dbo.RefreshTokens SET RevokedAt=SYSUTCDATETIME()
            WHERE UserId=@Id AND RevokedAt IS NULL;
            """, new { Id=id, Password=passwordHash }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }
}

