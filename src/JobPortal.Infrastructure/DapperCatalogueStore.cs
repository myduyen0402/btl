using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperCatalogueStore(string connectionString) : ICatalogueStore
{
    // These are fixed internal SQL identifiers; request input never enters SQL text.
    private static (string Table, string Id, string ObjectType) Kind(string kind) => kind switch
    {
        "skills" => ("dbo.Skills", "SkillId", "Skill"),
        "categories" => ("dbo.Categories", "CategoryId", "Category"),
        _ => throw new ArgumentException("Unknown catalogue kind.")
    };
    private static CommandDefinition Cmd(string sql, object? args, CancellationToken ct, SqlTransaction? tx = null)
        => new(sql, args, tx, cancellationToken: ct);
    private static WorkflowResult<T> Fail<T>(int status, string error) => new(status, default, error);
    private static Task<bool> IsAdmin(SqlConnection db, SqlTransaction tx, int actor, CancellationToken ct)
        => db.ExecuteScalarAsync<bool>(Cmd("""
            SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND Role='Admin'
                AND Status='Active' AND IsDeleted=0) THEN 1 ELSE 0 END AS bit);
            """, new { actor }, ct, tx));

    public Task<VacanciesCatalogue> ActiveAsync(CancellationToken ct)
        => new DapperRecruitingWorkflow(connectionString).CatalogueAsync(ct);

    public async Task<IReadOnlyList<CatalogueItem>> ListAsync(string kind, CancellationToken ct)
    {
        var (table, id, _) = Kind(kind);
        await using var db = new SqlConnection(connectionString);
        return (await db.QueryAsync<CatalogueItem>(Cmd($"SELECT {id} AS Id,Name,IsActive FROM {table} ORDER BY Name,{id};",
            null, ct))).AsList();
    }

    public async Task<WorkflowResult<CatalogueItem>> ChangeAsync(string kind, int actor, int? id, string? name,
        bool retire, CancellationToken ct)
    {
        var (table, idColumn, objectType) = Kind(kind);
        name = name?.Trim();
        if ((!retire && (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Any(char.IsControl))) ||
            (retire && id is null)) return Fail<CatalogueItem>(400, "Tên danh mục không hợp lệ.");
        await using var db = new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction(System.Data.IsolationLevel.Serializable);
        if (!await IsAdmin(db, tx, actor, ct)) return Fail<CatalogueItem>(403, "Quyền quản trị không hợp lệ.");
        try
        {
            var before = id is null ? null : await db.QuerySingleOrDefaultAsync<CatalogueItem>(Cmd(
                $"SELECT {idColumn} AS Id,Name,IsActive FROM {table} WITH (UPDLOCK,HOLDLOCK) WHERE {idColumn}=@id;",
                new { id }, ct, tx));
            if (id is not null && before is null) return Fail<CatalogueItem>(404, "Không tìm thấy danh mục.");
            if (retire && before is { IsActive: false }) return Fail<CatalogueItem>(409, "Mục này đã ngưng dùng.");
            if (!retire && await db.ExecuteScalarAsync<bool>(Cmd($"""
                SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM {table} WITH (UPDLOCK,HOLDLOCK)
                    WHERE Name=@name AND (@id IS NULL OR {idColumn}<>@id)) THEN 1 ELSE 0 END AS bit);
                """, new { name, id }, ct, tx)))
                return Fail<CatalogueItem>(409, "Tên danh mục đã tồn tại.");

            CatalogueItem after;
            if (id is null)
                after = await db.QuerySingleAsync<CatalogueItem>(Cmd($"""
                    INSERT {table}(Name) OUTPUT inserted.{idColumn} AS Id,inserted.Name,inserted.IsActive VALUES(@name);
                    """, new { name }, ct, tx));
            else
            {
                // Retirement only changes the active flag. Renaming an inactive item never reactivates it.
                after = await db.QuerySingleAsync<CatalogueItem>(Cmd(retire
                    ? $"UPDATE {table} SET IsActive=0 OUTPUT inserted.{idColumn} AS Id,inserted.Name,inserted.IsActive WHERE {idColumn}=@id;"
                    : $"UPDATE {table} SET Name=@name OUTPUT inserted.{idColumn} AS Id,inserted.Name,inserted.IsActive WHERE {idColumn}=@id;",
                    new { id, name }, ct, tx));
            }
            await SqlAudit.WriteAsync(db, tx, actor, retire ? $"Retire{objectType}" : before is null ? $"Create{objectType}" :
                $"Update{objectType}", objectType, after.Id, before, after, ct);
            // Do not report client cancellation as failed after SQL commit is submitted.
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            return new(before is null ? 201 : 200, after);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        { return Fail<CatalogueItem>(409, "Tên danh mục đã tồn tại."); }
        catch (SqlException e) when (e.Number == 1205)
        { return Fail<CatalogueItem>(409, "Danh mục đang thay đổi, vui lòng thử lại."); }
    }

    public async Task<WorkflowResult<SkillImportResult>> ImportSkillsAsync(int actor,
        IReadOnlyList<SkillImportInput> rows, bool preview, CancellationToken ct)
    {
        if (rows.Count is < 1 or > 500) return Fail<SkillImportResult>(400, "Cần 1–500 dòng dữ liệu.");
        await using var db = new SqlConnection(connectionString); await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction(preview ? System.Data.IsolationLevel.ReadCommitted : System.Data.IsolationLevel.Serializable);
        if (!await IsAdmin(db, tx, actor, ct)) return Fail<SkillImportResult>(403, "Quyền quản trị không hợp lệ.");
        try
        {
            // Use SQL's actual database collation for both duplicate checks; don't strip accents or punctuation.
            await db.ExecuteAsync(Cmd("CREATE TABLE #Seen(Name NVARCHAR(100) COLLATE DATABASE_DEFAULT PRIMARY KEY);",
                null, ct, tx));
            var result = new List<SkillImportRow>();
            foreach (var row in rows)
            {
                var name = row.Name?.Trim();
                var error = row.Error ?? (string.IsNullOrWhiteSpace(name) ? "Thiếu tên kỹ năng." :
                    name.Length > 100 || name.Any(char.IsControl) ? "Tên kỹ năng không hợp lệ (tối đa 100 ký tự)." : null);
                if (error is not null)
                {
                    result.Add(new(row.Row, name, "invalid", error)); continue;
                }
                if (await db.ExecuteScalarAsync<bool>(Cmd("""
                    SELECT CAST(CASE WHEN EXISTS(SELECT 1 FROM #Seen WHERE Name=@name) THEN 1 ELSE 0 END AS bit);
                    """, new { name }, ct, tx)))
                {
                    result.Add(new(row.Row, name, "duplicate_file", "Tên bị lặp trong file.")); continue;
                }
                await db.ExecuteAsync(Cmd("INSERT #Seen(Name) VALUES(@name);", new { name }, ct, tx));
                var existing = await db.QuerySingleOrDefaultAsync<CatalogueItem>(Cmd(preview
                    ? "SELECT SkillId AS Id,Name,IsActive FROM dbo.Skills WHERE Name=@name;"
                    : "SELECT SkillId AS Id,Name,IsActive FROM dbo.Skills WITH (UPDLOCK,HOLDLOCK) WHERE Name=@name;",
                    new { name }, ct, tx));
                if (existing is not null)
                {
                    result.Add(new(row.Row, name, "duplicate_existing", existing.IsActive ?
                        "Kỹ năng đã tồn tại." : "Kỹ năng đã ngưng dùng; không tự kích hoạt lại.")); continue;
                }
                if (preview) { result.Add(new(row.Row, name, "ready", "Có thể nhập.")); continue; }
                var inserted = await db.QuerySingleAsync<CatalogueItem>(Cmd("""
                    INSERT dbo.Skills(Name) OUTPUT inserted.SkillId AS Id,inserted.Name,inserted.IsActive VALUES(@name);
                    """, new { name }, ct, tx));
                await SqlAudit.WriteAsync<CatalogueItem>(db, tx, actor, "ImportSkill", "Skill", inserted.Id, null, inserted, ct);
                result.Add(new(row.Row, name, "created", "Đã nhập."));
            }
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            return new(200, new(preview, result));
        }
        catch (SqlException e) when (e.Number is 2601 or 2627 or 1205) 
        { return Fail<SkillImportResult>(409, "Danh mục vừa thay đổi. Hãy kiểm tra lại và nhập lại file."); }
    }
}

