using Dapper;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class SqlReadiness(string connectionString)
{
    public async Task CheckAsync(CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        var tables = await db.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
            WHERE s.name='dbo' AND t.name IN ('Users','Jobs','Companies','RefreshTokens','PasswordResetTokens');
            """, commandTimeout: 3, cancellationToken: ct));
        if (tables != 5) throw new InvalidOperationException("Job Portal schema is not ready.");
    }
}

