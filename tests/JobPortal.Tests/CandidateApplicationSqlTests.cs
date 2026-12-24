using Dapper;
using JobPortal.Application;
using JobPortal.Infrastructure;
using Microsoft.Data.SqlClient;

namespace JobPortal.Tests;

public sealed class CandidateApplicationSqlTests
{
    [IsolatedSqlFact]
    public async Task ConcurrentSubmitCommitsOnceAndChecksScopeAvailabilityAndHistory()
    {
        var cs=Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var config=new SqlConnectionStringBuilder(cs);
        Assert.StartsWith("JobPortalDb_DotTest_",config.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"localhost\SQLEXPRESS",config.DataSource,StringComparer.OrdinalIgnoreCase);
        await using var db=new SqlConnection(cs);await db.OpenAsync();
        Assert.Equal(config.InitialCatalog,await db.ExecuteScalarAsync<string>("SELECT DB_NAME();"));
        Assert.Equal("SQLEXPRESS",await db.ExecuteScalarAsync<string>(
            "SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));"));
        var marker="Submit73_"+Guid.NewGuid().ToString("N");
        var email1=marker+".a@example.test";var email2=marker+".b@example.test";
        var email3=marker+".r@example.test";var tax="73"+Guid.NewGuid().ToString("N")[..8];
        var dir=Path.Combine(Path.GetTempPath(),marker);
        var key=Guid.NewGuid().ToString("N")+".pdf";var missingKey=Guid.NewGuid().ToString("N")+".pdf";
        var bytes="%PDF-1.4\nSynthetic test document only.\n%%EOF\n"u8.ToArray();
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir,key),bytes);
        var repo=new DapperCandidateApplications(cs,(name,size,kind)=>
            name==key&&kind=="application/pdf"&&size==bytes.Length&&
            new FileInfo(Path.Combine(dir,key)) is {Exists:true} f&&f.Length==size);
        int company=0,category=0,user1=0,user2=0,rec=0,a=0,b=0,r1=0,r2=0,job=0,closed=0;
        try
        {
            company=await db.ExecuteScalarAsync<int>("INSERT dbo.Companies(Name,TaxCode,ApprovalStatus) OUTPUT inserted.CompanyId VALUES(@marker,@tax,'Active');",new{marker,tax});
            category=await db.ExecuteScalarAsync<int>("INSERT dbo.Categories(Name) OUTPUT inserted.CategoryId VALUES(@marker);",new{marker});
            async Task<int> User(string email,string role,int? owner)=>await db.ExecuteScalarAsync<int>("""
                INSERT dbo.Users(FullName,Email,PasswordHash,Role,CompanyId) OUTPUT inserted.UserId
                VALUES('Fictional SQL test',@email,'not-a-login-hash',@role,@owner);
                """,new{email,role,owner});
            user1=await User(email1,"Candidate",null);user2=await User(email2,"Candidate",null);rec=await User(email3,"Recruiter",company);
            async Task<int> Applicant(int user)=>await db.ExecuteScalarAsync<int>(
                "INSERT dbo.Applicants(UserId) OUTPUT inserted.ApplicantId VALUES(@user);",new{user});
            a=await Applicant(user1);b=await Applicant(user2);
            async Task<int> Resume(int applicant,string stored)=>await db.ExecuteScalarAsync<int>("""
                INSERT dbo.Resumes(ApplicantId,DisplayName,OriginalName,StoredName,ContentType,SizeBytes)
                OUTPUT inserted.ResumeId VALUES(@applicant,'Synthetic CV','Synthetic.pdf',@stored,'application/pdf',@size);
                """,new{applicant,stored,size=bytes.Length});
            r1=await Resume(a,key);r2=await Resume(b,missingKey);
            async Task<int> Job(string status)=>await db.ExecuteScalarAsync<int>("""
                INSERT dbo.Jobs(CompanyId,CategoryId,CreatedBy,Title,Description,Deadline,Status)
                OUTPUT inserted.JobId VALUES(@company,@category,@rec,@marker,'Fictional',
                    CONVERT(date,DATEADD(day,5,DATEADD(hour,7,SYSUTCDATETIME()))),@status);
                """,new{company,category,rec,marker,status});
            job=await Job("Approved");closed=await Job("Closed");

            Assert.Equal(404,(await repo.SubmitAsync(user2,new(job,r1,null),default)).Status);
            Assert.Equal("resume_unavailable",(await repo.SubmitAsync(user2,new(job,r2,null),default)).Code);
            Assert.Equal("job_unavailable",(await repo.SubmitAsync(user1,new(closed,r1,null),default)).Code);
            var input=new CandidateApplicationInput(job,r1,"Fictional private letter");
            // Exercise two independent SQL connections, not a fake in-memory duplicate result.
            var outcomes=await Task.WhenAll(repo.SubmitAsync(user1,input,default),repo.SubmitAsync(user1,input,default));
            var winner=Assert.Single(outcomes,x=>x.Status==201);
            Assert.Equal("application_duplicate",Assert.Single(outcomes,x=>x.Status==409).Code);
            var id=winner.Value!.ApplicationId;
            Assert.Equal(1,await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM dbo.Applications WHERE JobId=@job AND ApplicantId=@a AND ResumeId=@r1 AND Status='Applied';",new{job,a,r1}));
            Assert.Equal(1,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.ApplicationStatusHistory WHERE ApplicationId=@id
                    AND FromStatus IS NULL AND ToStatus='Applied' AND ChangedBy=@user1;
                """,new{id,user1}));
            Assert.Equal(2,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.Notifications WHERE
                (UserId=@user1 AND Type='ApplicationSubmitted') OR (UserId=@rec AND Type='ApplicationReceived');
                """,new{user1,rec}));
            Assert.Equal(1,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId=@user1 AND Action='SubmitApplication'
                    AND ObjectId=CONVERT(varchar(20),@id) AND OldValue IS NULL AND NewValue IS NULL;
                """,new{user1,id}));
            Assert.Single((await repo.ListAsync(user1,new(1,20),default)).Items);
            Assert.Empty((await repo.ListAsync(user2,new(1,20),default)).Items);
            Assert.Equal(email1,winner.Confirmation!.Address);
        }
        finally
        {
            await db.ExecuteAsync("""
                DELETE dbo.Notifications WHERE UserId IN (@user1,@user2,@rec);
                DELETE dbo.AuditLogs WHERE UserId IN (@user1,@user2,@rec);
                DELETE h FROM dbo.ApplicationStatusHistory h JOIN dbo.Applications ap ON h.ApplicationId=ap.ApplicationId
                    WHERE ap.ApplicantId IN (@a,@b) AND ap.JobId IN (@job,@closed);
                DELETE dbo.Applications WHERE ApplicantId IN (@a,@b) AND JobId IN (@job,@closed);
                DELETE dbo.Resumes WHERE ResumeId IN (@r1,@r2) AND ApplicantId IN (@a,@b);
                DELETE dbo.Applicants WHERE ApplicantId IN (@a,@b) AND UserId IN (@user1,@user2);
                DELETE dbo.Jobs WHERE JobId IN (@job,@closed) AND CompanyId=@company;
                DELETE dbo.Users WHERE UserId IN (@user1,@user2,@rec) AND Email IN (@email1,@email2,@email3);
                DELETE dbo.Categories WHERE CategoryId=@category AND Name=@marker;
                DELETE dbo.Companies WHERE CompanyId=@company AND TaxCode=@tax;
                """,new{user1,user2,rec,a,b,r1,r2,job,closed,company,category,email1,email2,email3,marker,tax});
            File.Delete(Path.Combine(dir,key));Directory.Delete(dir);
        }
    }
}
