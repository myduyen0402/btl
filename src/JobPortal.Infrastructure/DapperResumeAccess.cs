using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;
using System.Data;

namespace JobPortal.Infrastructure;

public sealed class DapperResumeAccess(string connectionString,Func<string,long,string,Stream?> openVerified):IResumeAccess
{
    private sealed record FileRow(int ResumeId,string OriginalName,string StoredName,string ContentType,long SizeBytes);
    private const string Fields="r.ResumeId,r.OriginalName,r.StoredName,r.ContentType,r.SizeBytes";
    // Do not substitute the applicant's default resume or accept a separate resume ID for recruiters.
    // A linked soft-deleted CV remains available to the authorized recruiter; the bytes were retained at deletion.
    private static string Query(ResumeAccessKind kind)=>kind switch
    {
        ResumeAccessKind.Candidate=>$"""
            SELECT {Fields}
            FROM dbo.Resumes r WITH(HOLDLOCK)
            JOIN dbo.Applicants a WITH(HOLDLOCK) ON a.ApplicantId=r.ApplicantId
            JOIN dbo.Users u WITH(HOLDLOCK) ON u.UserId=a.UserId
            WHERE u.UserId=@actor AND u.Role='Candidate' AND u.Status='Active' AND u.IsDeleted=0
              AND a.IsDeleted=0 AND r.IsDeleted=0 AND r.ResumeId=@id;
            """,
        ResumeAccessKind.RecruiterApplication=>$"""
            SELECT {Fields}
            FROM dbo.Applications ap WITH(HOLDLOCK)
            JOIN dbo.Jobs j WITH(HOLDLOCK) ON j.JobId=ap.JobId
            JOIN dbo.Users u WITH(HOLDLOCK) ON u.CompanyId=j.CompanyId AND u.UserId=@actor
            JOIN dbo.Resumes r WITH(HOLDLOCK) ON r.ResumeId=ap.ResumeId AND r.ApplicantId=ap.ApplicantId
            WHERE ap.ApplicationId=@id AND u.Role='Recruiter' AND u.Status='Active' AND u.IsDeleted=0;
            """,
        ResumeAccessKind.Admin=>$"""
            SELECT {Fields}
            FROM dbo.Resumes r WITH(HOLDLOCK)
            JOIN dbo.Users u WITH(HOLDLOCK) ON u.UserId=@actor
            WHERE r.ResumeId=@id AND u.Role='Admin' AND u.Status='Active' AND u.IsDeleted=0;
            """,
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public async Task<ResumeDownload?> OpenAsync(int actor,ResumeAccessKind kind,int id,CancellationToken ct)
    {
        if(actor<=0||id<=0)return null;
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.ReadCommitted);
        CommandDefinition Cmd(string sql,object? args)=>new(sql,args,tx,commandTimeout:10,cancellationToken:ct);
        var row=await db.QuerySingleOrDefaultAsync<FileRow>(Cmd(Query(kind),new{actor,id}));
        // Foreign and unknown objects cannot be distinguished; no storage lookup or success audit.
        if(row is null)return null;
        Stream? content=null;
        try
        {
            try{content=openVerified(row.StoredName,row.SizeBytes,row.ContentType);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){content=null;}
            var action=content is null?"ResumeFileUnavailable":"DownloadResume";
            // Persist actor, resume ID, outcome, and SQL's UTC timestamp only.
            // Never put a name, stored key, path, bytes or contents into audit or response.
            await db.ExecuteAsync(Cmd("""
                INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId)
                    VALUES(@actor,@action,'Resume',CONVERT(varchar(20),@resume));
                """,new{actor,action,resume=row.ResumeId}));
            ct.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            if(content is null)return null;
            var result=new ResumeDownload(content,row.ContentType,DownloadName(row));
            content=null;return result;
        }
        finally
        {
            // Never stream if audit/authorization failed. Release opened file on any failure.
            if(content is not null)await content.DisposeAsync();
        }
    }
    private static string DownloadName(FileRow row)
    {
        var extension=row.ContentType=="application/pdf"?".pdf":".docx";
        var original=Path.GetFileName(row.OriginalName.Replace('\\','/'));
        var stem=Path.GetFileNameWithoutExtension(original);
        var safe=new string(stem.Where(c=>char.IsLetterOrDigit(c)||c is ' ' or '_' or '-').Take(96).ToArray()).Trim();
        return (safe.Length==0?$"CV-{row.ResumeId}":safe)+extension;
    }
}
