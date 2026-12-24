using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;

namespace JobPortal.Infrastructure;

public sealed class DapperResumeStore(string connectionString) : IResumeStore
{
    private const string Fields = "ResumeId,DisplayName,OriginalName,StoredName,ContentType,SizeBytes,IsDefault,UploadedAt";
    private const string OwnedFields = "r.ResumeId,r.DisplayName,r.OriginalName,r.StoredName,r.ContentType,r.SizeBytes,r.IsDefault,r.UploadedAt";
    private static CommandDefinition Cmd(string sql,object? args,CancellationToken ct,SqlTransaction? tx=null)
        => new(sql,args,tx,commandTimeout:10,cancellationToken:ct);

    // Serialize all CV mutations for the same applicant: concurrent uploads cannot exceed the cap or create multiple defaults.
    private static Task<int?> LockApplicant(SqlConnection db,SqlTransaction tx,int userId,CancellationToken ct)
        => db.QuerySingleOrDefaultAsync<int?>(Cmd("""
            SELECT a.ApplicantId FROM dbo.Applicants a WITH (UPDLOCK,HOLDLOCK)
            JOIN dbo.Users u ON u.UserId=a.UserId
            WHERE a.UserId=@userId AND a.IsDeleted=0 AND u.IsDeleted=0 AND u.Role='Candidate' AND u.Status='Active';
            """,new{userId},ct,tx));

    private static Task<ResumeRow?> ReadOwned(SqlConnection db,SqlTransaction tx,int applicant,int id,CancellationToken ct)
        => db.QuerySingleOrDefaultAsync<ResumeRow>(Cmd($"""
            SELECT {Fields} FROM dbo.Resumes WITH(UPDLOCK,HOLDLOCK)
            WHERE ApplicantId=@applicant AND ResumeId=@id AND IsDeleted=0;
            """,new{applicant,id},ct,tx));

    // Preserve an existing default, but repair zero/multiple-default legacy rows on a user's mutation.
    // If the current default is deleted, choose most recently uploaded active CV (ResumeId breaks ties).
    private static async Task NormalizeDefault(SqlConnection db,SqlTransaction tx,int applicant,int? preferred,CancellationToken ct)
    {
        var choice=preferred??await db.QuerySingleOrDefaultAsync<int?>(Cmd("""
            SELECT TOP(1) ResumeId FROM dbo.Resumes WITH(UPDLOCK,HOLDLOCK)
            WHERE ApplicantId=@applicant AND IsDeleted=0
            ORDER BY IsDefault DESC,UploadedAt DESC,ResumeId DESC;
            """,new{applicant},ct,tx));
        await db.ExecuteAsync(Cmd("""
            UPDATE dbo.Resumes
            SET IsDefault=CASE WHEN IsDeleted=0 AND ResumeId=@choice THEN 1 ELSE 0 END
            WHERE ApplicantId=@applicant AND IsDefault<>CASE WHEN IsDeleted=0 AND ResumeId=@choice THEN 1 ELSE 0 END;
            """,new{applicant,choice},ct,tx));
    }

    private static Task Audit(SqlConnection db,SqlTransaction tx,int userId,int id,string action,CancellationToken ct)
        =>db.ExecuteAsync(Cmd("""
            INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId)
            VALUES(@userId,@action,'Resume',CONVERT(varchar(20),@id));
            """,new{userId,id,action},ct,tx)); // Deliberately no CV text, display name, physical name, file path or contents.

    public async Task<ResumeWrite> AddAsync(int userId, NewResume resume, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx = db.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var applicant=await LockApplicant(db,tx,userId,ct);
        if(applicant is null)return new(ResumeWriteStatus.NoProfile);
        var count=await db.ExecuteScalarAsync<int>(Cmd("""
            SELECT COUNT(*) FROM dbo.Resumes WITH(UPDLOCK,HOLDLOCK) WHERE ApplicantId=@applicant AND IsDeleted=0;
            """,new{applicant},ct,tx));
        if(count>=5)return new(ResumeWriteStatus.LimitReached);
        var id=await db.ExecuteScalarAsync<int>(Cmd("""
            INSERT dbo.Resumes(ApplicantId,DisplayName,OriginalName,StoredName,ContentType,SizeBytes,IsDefault)
            OUTPUT inserted.ResumeId VALUES(@applicant,@DisplayName,@OriginalName,@StoredName,@ContentType,@SizeBytes,0);
            """,new{applicant,resume.DisplayName,resume.OriginalName,resume.StoredName,resume.ContentType,resume.SizeBytes},ct,tx));
        await NormalizeDefault(db,tx,applicant.Value,null,ct);
        var row=await ReadOwned(db,tx,applicant.Value,id,ct);
        await Audit(db,tx,userId,id,"UploadResume",ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(CancellationToken.None);
        return new(ResumeWriteStatus.Saved,row);
    }

    public async Task<ResumeRow?> FindOwnedAsync(int userId,int id,CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        return await db.QuerySingleOrDefaultAsync<ResumeRow>(Cmd($"""
            SELECT {OwnedFields} FROM dbo.Resumes r JOIN dbo.Applicants a ON a.ApplicantId=r.ApplicantId
            WHERE a.UserId=@userId AND a.IsDeleted=0 AND r.IsDeleted=0 AND r.ResumeId=@id;
            """,new{userId,id},ct));
    }

    public async Task<IReadOnlyList<ResumeRow>> ListOwnedAsync(int userId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);
        return (await db.QueryAsync<ResumeRow>(Cmd($"""
            SELECT {OwnedFields} FROM dbo.Resumes r JOIN dbo.Applicants a ON a.ApplicantId=r.ApplicantId
            WHERE a.UserId=@userId AND a.IsDeleted=0 AND r.IsDeleted=0
            ORDER BY r.IsDefault DESC,r.UploadedAt DESC,r.ResumeId DESC;
            """,new{userId},ct))).AsList();
    }

    public Task<ResumeChange> RenameAsync(int userId,int id,string displayName,CancellationToken ct)
        => Change(userId,id,"rename",displayName,ct);

    public Task<ResumeChange> SetDefaultAsync(int userId,int id,CancellationToken ct)
        => Change(userId,id,"default",null,ct);

    public Task<ResumeChange> SoftDeleteAsync(int userId,int id,CancellationToken ct)
        => Change(userId,id,"delete",null,ct);

    private async Task<ResumeChange> Change(int userId,int id,string action,string? displayName,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var applicant=await LockApplicant(db,tx,userId,ct);
        if(applicant is null || await ReadOwned(db,tx,applicant.Value,id,ct) is null)
            return new(ResumeChangeStatus.NotFound);
        switch(action)
        {
            case "rename":
                await db.ExecuteAsync(Cmd("UPDATE dbo.Resumes SET DisplayName=@displayName WHERE ResumeId=@id AND ApplicantId=@applicant;",
                    new{id,applicant,displayName},ct,tx));
                break;
            case "delete":
                // Retain metadata and physical bytes for already-linked applications. Never remove the physical file here.
                await db.ExecuteAsync(Cmd("UPDATE dbo.Resumes SET IsDeleted=1,IsDefault=0 WHERE ResumeId=@id AND ApplicantId=@applicant;",
                    new{id,applicant},ct,tx));
                break;
            case "default": break;
            default: throw new InvalidOperationException("Unknown CV action.");
        }
        await NormalizeDefault(db,tx,applicant.Value,action=="default"?id:null,ct);
        await Audit(db,tx,userId,id,action switch
        {
            "rename"=>"RenameResume","default"=>"SetDefaultResume",_=>"SoftDeleteResume"
        },ct);
        var result=action=="delete"?null:await ReadOwned(db,tx,applicant.Value,id,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(CancellationToken.None);
        return new(ResumeChangeStatus.Saved,result);
    }
}

