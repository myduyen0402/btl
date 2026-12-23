using System.Text.Json;
using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperCompanyCrud(string connectionString) : ICompanyCrud
{
    private const string Fields = "CompanyId, Name, TaxCode, ApprovalStatus, IsDeleted";
    private const string Where = """
        FROM dbo.Companies
        WHERE IsDeleted=0 AND (@Status IS NULL OR ApprovalStatus=@Status)
            AND (@Like IS NULL OR Name LIKE @Like ESCAPE '~' OR TaxCode LIKE @Like ESCAPE '~')
        """;

    public async Task<PageResult<Company>> ListAsync(CompanySearch search, CancellationToken ct)
    {
        var order = search.Order switch
        {
            "name" => "Name ASC, CompanyId ASC",
            "name-desc" => "Name DESC, CompanyId DESC",
            "newest" => "CreatedAt DESC, CompanyId DESC",
            _ => throw new ArgumentException("Invalid order.", nameof(search))
        };
        if (!search.Page.IsValid) throw new ArgumentException("Invalid page.");
        var term = search.Keyword?.Trim();
        var like = string.IsNullOrEmpty(term) ? null : "%" + term.Replace("~", "~~")
            .Replace("%", "~%").Replace("_", "~_").Replace("[", "~[") + "%";
        var sql = $"SELECT COUNT_BIG(*) {Where}; SELECT {Fields} {Where} ORDER BY {order} OFFSET @Offset ROWS FETCH NEXT @Limit ROWS ONLY;";
        await using var db = new SqlConnection(connectionString);
        using var result = await db.QueryMultipleAsync(new CommandDefinition(sql,
            new { search.Status, Like = like, Offset = search.Page.Offset, Limit = search.Page.PageSize }, cancellationToken: ct));
        return new(search.Page.Page, search.Page.PageSize, await result.ReadSingleAsync<long>(),
            (await result.ReadAsync<Company>()).AsList());
    }

    public async Task<Company?> GetAsync(int id, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.QuerySingleOrDefaultAsync<Company>(new CommandDefinition(
            $"SELECT {Fields} FROM dbo.Companies WHERE CompanyId=@Id AND IsDeleted=0;",
            new { Id=id }, cancellationToken: ct));
    }

    public async Task<Company?> WriteAsync(int? id, CompanyWrite values, int actor, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        try
        {
            var old = id is null ? null : await ReadBefore(db, tx, id.Value, ct);
            if (id is not null && old is null) return null;
            var output = "OUTPUT inserted.CompanyId, inserted.Name, inserted.TaxCode, inserted.ApprovalStatus, inserted.IsDeleted";
            var sql = id is null
                ? $"INSERT dbo.Companies(Name, TaxCode, ApprovalStatus) {output} VALUES (@Name,@TaxCode,'Pending');"
                : $"UPDATE dbo.Companies SET Name=@Name,TaxCode=@TaxCode,UpdatedAt=SYSUTCDATETIME() {output} WHERE CompanyId=@Id AND IsDeleted=0;";
            var next = await db.QuerySingleAsync<Company>(new CommandDefinition(sql,
                new { Id=id, values.Name, values.TaxCode }, tx, cancellationToken: ct));
            await WriteAudit(db, tx, actor, id is null ? "Create" : "Update", next.CompanyId, old, next, ct);
            await tx.CommitAsync(ct);
            return next;
        }
        catch(SqlException e) when (e.Number is 2601 or 2627) { throw new DuplicateCompanyException(); }
    }

    public async Task<bool> RemoveAsync(int id, int actor, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        var old = await ReadBefore(db, tx, id, ct);
        if (old is null) return false;
        await db.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.Companies SET IsDeleted=1,UpdatedAt=SYSUTCDATETIME() WHERE CompanyId=@Id;",
            new { Id=id }, tx, cancellationToken: ct));
        await WriteAudit(db, tx, actor, "SoftDelete", id, old, old with { IsDeleted=true }, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static Task<Company?> ReadBefore(SqlConnection db, SqlTransaction tx, int id, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<Company>(new CommandDefinition(
            $"SELECT {Fields} FROM dbo.Companies WITH (UPDLOCK,ROWLOCK) WHERE CompanyId=@Id AND IsDeleted=0;",
            new { Id=id }, tx, cancellationToken: ct));

    private static Task WriteAudit(SqlConnection db, SqlTransaction tx, int actor, string action, int id,
        Company? before, Company after, CancellationToken ct)
        => SqlAudit.WriteAsync(db, tx, actor, action, "Company", id, before, after, ct);
}

internal static class SqlAudit
{
    public static Task WriteAsync<T>(SqlConnection db, SqlTransaction tx, int actor, string action,
        string objectType, int objectId, T? before, T after, CancellationToken ct) where T : class =>
        db.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId,OldValue,NewValue)
            VALUES (@Actor,@Action,@ObjectType,@ObjectId,@OldValue,@NewValue);
            """, new { Actor=actor, Action=action, ObjectType=objectType,
                ObjectId=objectId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                OldValue=before is null ? null : JsonSerializer.Serialize(before), NewValue=JsonSerializer.Serialize(after) },
            tx, cancellationToken: ct));
}

