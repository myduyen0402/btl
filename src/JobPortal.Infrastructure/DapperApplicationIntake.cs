using Dapper;
using JobPortal.Application;
using JobPortal.Domain;
using Microsoft.Data.SqlClient;
using System.Data;

namespace JobPortal.Infrastructure;

public sealed class DapperApplicationIntake(string connectionString):IApplicationIntake
{
    private sealed record ScopedRow(int ApplicationId,int JobId,string JobTitle,string CompanyName,
        string Status,byte[] RowVersion,DateTime AppliedAt,int CandidateUserId,int CompanyId);
    private const string Scope = """
        FROM dbo.Applications ap WITH (UPDLOCK,HOLDLOCK)
        JOIN dbo.Applicants a ON a.ApplicantId=ap.ApplicantId
        JOIN dbo.Jobs j ON j.JobId=ap.JobId
        JOIN dbo.Companies c ON c.CompanyId=j.CompanyId
        JOIN dbo.Users u ON u.UserId=@actor AND u.IsDeleted=0 AND u.Status='Active'
        WHERE ap.ApplicationId=@id AND
          ((@recruiter=0 AND u.Role='Candidate' AND a.UserId=@actor AND a.IsDeleted=0)
           OR (@recruiter=1 AND u.Role='Recruiter' AND u.CompanyId=j.CompanyId))
        """;
    private static async Task<ScopedRow?> ScopeAsync(SqlConnection db,SqlTransaction tx,int actor,bool recruiter,int id,CancellationToken ct)=>
        await db.QuerySingleOrDefaultAsync<ScopedRow>(new CommandDefinition("""
            SELECT ap.ApplicationId,ap.JobId,j.Title JobTitle,c.Name CompanyName,ap.Status,ap.RowVer RowVersion,
                   ap.AppliedAt,a.UserId CandidateUserId,j.CompanyId
            """+" "+Scope,new{actor,recruiter,id},tx,commandTimeout:10,cancellationToken:ct));
    private static async Task<IntakeDetail> ReadAsync(SqlConnection db,SqlTransaction tx,ScopedRow row,CancellationToken ct)
    {
        var history=(await db.QueryAsync<IntakeHistory>(new CommandDefinition("""
            SELECT HistoryId,FromStatus,ToStatus,Reason,ChangedAt
            FROM dbo.ApplicationStatusHistory WHERE ApplicationId=@id ORDER BY ChangedAt,HistoryId;
            """,new{id=row.ApplicationId},tx,commandTimeout:10,cancellationToken:ct)))
            .Select(x=>x with{ChangedAt=DateTime.SpecifyKind(x.ChangedAt,DateTimeKind.Utc)}).ToArray();
        return new(row.ApplicationId,row.JobId,row.JobTitle,row.CompanyName,row.Status,row.RowVersion,
            DateTime.SpecifyKind(row.AppliedAt,DateTimeKind.Utc),history);
    }
    public async Task<IntakeDetail?> DetailAsync(int actor,bool recruiter,int id,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.ReadCommitted);
        var row=await ScopeAsync(db,tx,actor,recruiter,id,ct);
        if(row is null)return null;
        var value=await ReadAsync(db,tx,row,ct);
        await tx.CommitAsync(ct);return value;
    }
    public async Task<IntakeResult> ChangeAsync(int actor,bool recruiter,int id,ApplicationEvent action,IntakeChange edit,CancellationToken ct)
    {
        if(IntakeRules.Validate(recruiter,action,edit) is {} error)return new(400,Code:"invalid_transition_input",Error:error);
        var reason=string.IsNullOrWhiteSpace(edit.Reason)?null:edit.Reason.Trim();
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.ReadCommitted);
        CommandDefinition Cmd(string sql,object? args)=>new(sql,args,tx,commandTimeout:10,cancellationToken:ct);
        try
        {
            var row=await ScopeAsync(db,tx,actor,recruiter,id,ct);
            if(row is null)return new(404,Code:"application_not_found",Error:"Không tìm thấy đơn ứng tuyển.");
            if(!row.RowVersion.AsSpan().SequenceEqual(edit.RowVersion))
                return new(409,Code:"stale_application",Error:"Đơn đã thay đổi. Hãy tải lại.");
            var next=IntakeTransitions.Next(row.Status,action);
            if(next is null)return new(409,Code:"invalid_transition",Error:"Không thể chuyển trạng thái đơn từ bước hiện tại.");
            if(row.Status=="Offer")
            {
                // Candidate withdrawal means declining the live offer; recruiter rejection means recalling it.
                var offerState=recruiter?"Withdrawn":"Declined";
                var count=await db.ExecuteAsync(Cmd("""
                    UPDATE dbo.Offers SET Status=@offerState,RespondedAt=SYSUTCDATETIME()
                    WHERE ApplicationId=@id AND Status='Sent';
                    """,new{id,offerState}));
                if(count!=1)return new(409,Code:"offer_conflict",Error:"Offer đã thay đổi hoặc không còn hiệu lực.");
            }
            // OUTPUT verifies the actual conditional write; stale requests never add history or notification.
            var version=await db.QuerySingleOrDefaultAsync<byte[]>(Cmd("""
                UPDATE dbo.Applications SET Status=@next OUTPUT inserted.RowVer
                WHERE ApplicationId=@id AND RowVer=@version AND Status=@old;
                """,new{id,next,version=edit.RowVersion,old=row.Status}));
            if(version is null)return new(409,Code:"stale_application",Error:"Đơn đã thay đổi. Hãy tải lại.");
            if(next is "Rejected" or "Withdrawn")
                await db.ExecuteAsync(Cmd("""
                    UPDATE dbo.Interviews SET Status='Cancelled'
                    WHERE ApplicationId=@id AND Status IN ('Scheduled','Confirmed','RescheduleRequested');
                    """,new{id}));
            await db.ExecuteAsync(Cmd("""
                INSERT dbo.ApplicationStatusHistory(ApplicationId,FromStatus,ToStatus,Reason,ChangedBy)
                    VALUES(@id,@old,@next,@reason,@actor);
                INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId,OldValue,NewValue)
                    VALUES(@actor,'ChangeApplicationStatus','Application',CONVERT(varchar(20),@id),@old,@next);
                IF @recruiter=1
                    INSERT dbo.Notifications(UserId,Type,Content)
                        VALUES(@candidate,'ApplicationStatusChanged',@message);
                ELSE
                    INSERT dbo.Notifications(UserId,Type,Content)
                        SELECT UserId,'ApplicationWithdrawn',@message FROM dbo.Users
                        WHERE CompanyId=@company AND Role='Recruiter' AND IsDeleted=0 AND Status='Active';
                """,new{id,old=row.Status,next,reason,actor,recruiter,candidate=row.CandidateUserId,
                company=row.CompanyId,message=$"Đơn #{id}: {row.Status} → {next}."}));
            var value=await ReadAsync(db,tx,row with{Status=next,RowVersion=version},ct);
            ct.ThrowIfCancellationRequested();await tx.CommitAsync(CancellationToken.None);
            return new(200,value);
        }
        catch(SqlException ex) when(ex.Number==1205)
        {return new(409,Code:"stale_application",Error:"Có cập nhật đồng thời. Hãy tải lại.");}
    }
}
