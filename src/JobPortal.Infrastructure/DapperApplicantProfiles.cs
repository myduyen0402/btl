using Dapper;
using JobPortal.Application;
using Microsoft.Data.SqlClient;
using System.Data;

namespace JobPortal.Infrastructure;

public sealed class DapperApplicantProfiles(string connectionString) : IApplicantProfiles
{
    // Restrict by authenticated user ID or application owned by the recruiter's company.
    // Project only the profile fields; never email, password hashes, CV paths or other accounts.
    private const string Select = """
        SELECT a.ApplicantId,u.FullName,a.Phone,a.BirthDate,a.Location,a.Summary,
               a.DesiredPosition,a.DesiredSalary,a.Experience,a.Education,
               s.SkillId,s.Name,s.IsActive,l.Level,l.YearsExperience
          FROM dbo.Applicants a JOIN dbo.Users u ON u.UserId=a.UserId
          LEFT JOIN dbo.ApplicantSkills l ON l.ApplicantId=a.ApplicantId
          LEFT JOIN dbo.Skills s ON s.SkillId=l.SkillId
         WHERE a.IsDeleted=0 AND u.IsDeleted=0 AND u.Role='Candidate'
           AND ((@owner IS NOT NULL AND a.UserId=@owner) OR
                (@company IS NOT NULL AND a.ApplicantId=@applicant AND EXISTS(
                  SELECT 1 FROM dbo.Applications ap JOIN dbo.Jobs j ON j.JobId=ap.JobId
                   WHERE ap.ApplicantId=a.ApplicantId AND j.CompanyId=@company)))
         ORDER BY s.Name,s.SkillId;
        """;
    private static async Task<ApplicantProfile?> Read(SqlConnection db,SqlTransaction? tx,int? owner,int? company,int? applicant,CancellationToken ct)
    {
        var args=new DynamicParameters();args.Add("owner",owner,DbType.Int32);args.Add("company",company,DbType.Int32);
        args.Add("applicant",applicant,DbType.Int32);
        ApplicantProfile? result=null;List<ProfileSkill> skills=[];
        await db.QueryAsync<ApplicantProfile,ProfileSkill,ApplicantProfile>(
            new CommandDefinition(Select,args,tx,commandTimeout:10,cancellationToken:ct),
            (p,s)=>{result??=p;if(s is not null&&s.SkillId>0)skills.Add(s);return result;},splitOn:"SkillId");
        if(result is not null)result.Skills=skills;
        return result;
    }
    public async Task<ApplicantProfile?> OwnAsync(int userId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        return await Read(db,null,userId,null,null,ct);
    }
    public async Task<ApplicantProfile?> RecruiterViewAsync(int companyId,int applicantId,CancellationToken ct)
    {
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        return await Read(db,null,null,companyId,applicantId,ct);
    }
    public async Task<WorkflowResult<ApplicantProfile>> SaveAsync(int userId,ApplicantProfileEdit input,DateOnly today,CancellationToken ct)
    {
        var normalized=ProfileRules.Normalize(input,today);
        if(normalized.Value is not {} value)return new(400,null,normalized.Error);
        await using var db=new SqlConnection(connectionString);await db.OpenAsync(ct);
        await using var tx=db.BeginTransaction(IsolationLevel.Serializable);
        CommandDefinition Cmd(string sql,object? args)=>new(sql,args,tx,commandTimeout:10,cancellationToken:ct);
        var applicant=await db.QuerySingleOrDefaultAsync<int?>(Cmd("""
            SELECT a.ApplicantId FROM dbo.Applicants a WITH (UPDLOCK,HOLDLOCK)
            JOIN dbo.Users u ON u.UserId=a.UserId
            WHERE a.UserId=@userId AND a.IsDeleted=0 AND u.IsDeleted=0
                AND u.Role='Candidate' AND u.Status='Active';
            """,new{userId}));
        if(applicant is null)return new(404,null,"Không tìm thấy hồ sơ ứng viên.");
        // Validate against current SQL, not the cached picker. Existing retired links may stay but new ones cannot be added.
        var ids=value.Skills.Select(s=>s.SkillId).ToArray();
        if(ids.Length>0)
        {
            var found=await db.ExecuteScalarAsync<int>(Cmd("""
                SELECT COUNT(*) FROM dbo.Skills s WITH (HOLDLOCK)
                WHERE s.SkillId IN @ids
                    AND (s.IsActive=1 OR EXISTS(SELECT 1 FROM dbo.ApplicantSkills l
                        WHERE l.ApplicantId=@applicant AND l.SkillId=s.SkillId));
                """,new{ids,applicant}));
            if(found!=ids.Length)return new(400,null,"Kỹ năng không tồn tại hoặc đã ngừng dùng.");
        }
        await db.ExecuteAsync(Cmd("""
            UPDATE dbo.Users SET FullName=@FullName,UpdatedAt=SYSUTCDATETIME() WHERE UserId=@userId;
            UPDATE dbo.Applicants SET Phone=@Phone,BirthDate=@BirthDate,Location=@Location,Summary=@Summary,
                DesiredPosition=@DesiredPosition,DesiredSalary=@DesiredSalary,Experience=@Experience,
                Education=@Education,UpdatedAt=SYSUTCDATETIME() WHERE ApplicantId=@applicant;
            """,new{userId,applicant,value.FullName,value.Phone,BirthDate=value.BirthDate?.ToDateTime(TimeOnly.MinValue),
                value.Location,value.Summary,value.DesiredPosition,value.DesiredSalary,value.Experience,value.Education}));
        await db.ExecuteAsync(Cmd("DELETE dbo.ApplicantSkills WHERE ApplicantId=@applicant;",new{applicant}));
        foreach(var s in value.Skills)
            await db.ExecuteAsync(Cmd("""
                INSERT dbo.ApplicantSkills(ApplicantId,SkillId,Level,YearsExperience) VALUES(@applicant,@SkillId,@Level,@YearsExperience);
                """,new{applicant,s.SkillId,s.Level,s.YearsExperience}));
        // No PII in audit values or logs. Record only actor, action and object ID.
        await db.ExecuteAsync(Cmd("""
            INSERT dbo.AuditLogs(UserId,Action,ObjectType,ObjectId)
            VALUES(@userId,'UpdateApplicantProfile','Applicant',CONVERT(varchar(20),@applicant));
            """,new{userId,applicant}));
        var after=await Read(db,tx,userId,null,null,ct);
        ct.ThrowIfCancellationRequested();
        await tx.CommitAsync(CancellationToken.None);
        return new(200,after);
    }
}
