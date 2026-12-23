using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperResumeStore(string connectionString) : IResumeStore
{
    public async Task<ResumeWrite> AddAsync(int userId, NewResume resume, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction();
        var id = await db.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT ApplicantId FROM dbo.Applicants WITH(UPDLOCK,ROWLOCK)
            WHERE UserId=@UserId AND IsDeleted=0;
            """, new { UserId=userId }, tx, cancellationToken: ct));
        if (id is null) return new(ResumeWriteStatus.NoProfile);
        var count = await db.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM dbo.Resumes WHERE ApplicantId=@Id AND IsDeleted=0;",
            new { Id=id }, tx, cancellationToken:ct));
        if (count >= 5) return new(ResumeWriteStatus.LimitReached);
        var row = await db.QuerySingleAsync<ResumeRow>(new CommandDefinition("""
            INSERT dbo.Resumes(ApplicantId,DisplayName,OriginalName,StoredName,ContentType,SizeBytes,IsDefault)
            OUTPUT inserted.ResumeId,inserted.DisplayName,inserted.OriginalName,inserted.StoredName,inserted.ContentType,inserted.SizeBytes
            VALUES (@Id,@DisplayName,@OriginalName,@StoredName,'application/pdf',@SizeBytes,@Default);
            """, new { Id=id,resume.DisplayName,resume.OriginalName,resume.StoredName,resume.SizeBytes,Default=count==0 },
            tx,cancellationToken:ct));
        await tx.CommitAsync(ct);
        return new(ResumeWriteStatus.Saved,row);
    }

    public async Task<ResumeRow?> FindOwnedAsync(int userId,int id,CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.QuerySingleOrDefaultAsync<ResumeRow>(new CommandDefinition("""
            SELECT r.ResumeId,r.DisplayName,r.OriginalName,r.StoredName,r.ContentType,r.SizeBytes
            FROM dbo.Resumes r JOIN dbo.Applicants a ON a.ApplicantId=r.ApplicantId
            WHERE a.UserId=@UserId AND a.IsDeleted=0 AND r.IsDeleted=0 AND r.ResumeId=@Id;
            """,new { UserId=userId,Id=id },cancellationToken:ct));
    }
}

