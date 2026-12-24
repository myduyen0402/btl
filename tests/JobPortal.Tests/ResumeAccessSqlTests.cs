using Dapper;
using JobPortal.Application;
using JobPortal.Infrastructure;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography;

namespace JobPortal.Tests;

public sealed class ResumeAccessSqlTests
{
    [IsolatedSqlFact]
    public async Task LinkedSoftDeletedResumeRemainsExactAndEveryAuthorizedReadAudits()
    {
        var cs=Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var cfg=new SqlConnectionStringBuilder(cs);
        Assert.StartsWith("JobPortalDb_DotTest_",cfg.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"localhost\SQLEXPRESS",cfg.DataSource,StringComparer.OrdinalIgnoreCase);
        await using var db=new SqlConnection(cs);await db.OpenAsync();
        Assert.Equal(cfg.InitialCatalog,await db.ExecuteScalarAsync<string>("SELECT DB_NAME();"));
        Assert.Equal("SQLEXPRESS",await db.ExecuteScalarAsync<string>("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));"));
        var marker="Access82_"+Guid.NewGuid().ToString("N");
        var suffix=RandomNumberGenerator.GetInt32(10000000,100000000).ToString();
        var tax1="96"+suffix;var tax2="97"+suffix;
        var key=Guid.NewGuid().ToString("N")+".pdf";var otherKey=Guid.NewGuid().ToString("N")+".pdf";
        var bytes="%PDF-1.4\nFictional original CV\n%%EOF\n"u8.ToArray();
        var different="%PDF-1.4\nDifferent fictional default\n%%EOF\n"u8.ToArray();
        var dir=Path.Combine(Path.GetTempPath(),"jobportal82-"+marker);Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir,key),bytes);await File.WriteAllBytesAsync(Path.Combine(dir,otherKey),different);
        int company=0,foreignCompany=0,category=0,owner=0,outsider=0,recruiter=0,foreign=0,admin=0,applicant=0,resume=0,defaultResume=0,job=0,application=0;
        var opens=new List<string>();
        var access=new DapperResumeAccess(cs,(k,size,type)=>
        {
            opens.Add(k);
            if(k!=key&&k!=otherKey)return null;
            var p=Path.Combine(dir,k);
            return type=="application/pdf"&&File.Exists(p)&&new FileInfo(p).Length==size?File.OpenRead(p):null;
        });
        async Task<int> Company(string tax)=>await db.ExecuteScalarAsync<int>(
            "INSERT dbo.Companies(Name,TaxCode,ApprovalStatus) OUTPUT inserted.CompanyId VALUES(@marker,@tax,'Active');",new{marker,tax});
        async Task<int> User(string label,string role,int? companyId)=>await db.ExecuteScalarAsync<int>("""
            INSERT dbo.Users(FullName,Email,PasswordHash,Role,CompanyId)
            OUTPUT inserted.UserId VALUES('Synthetic access test',@email,'not-a-login-hash',@role,@companyId);
            """,new{email=marker+"."+label+"@example.test",role,companyId});
        async Task<int> Resume(string stored,long size,bool isDefault)=>await db.ExecuteScalarAsync<int>("""
            INSERT dbo.Resumes(ApplicantId,DisplayName,OriginalName,StoredName,ContentType,SizeBytes,IsDefault)
            OUTPUT inserted.ResumeId VALUES(@applicant,'Synthetic CV','CV mẫu.pdf',@stored,'application/pdf',@size,@isDefault);
            """,new{applicant,stored,size,isDefault});
        async Task CheckFile(int actor,ResumeAccessKind kind,int id,byte[] expected)
        {
            var result=await access.OpenAsync(actor,kind,id,default);
            Assert.NotNull(result);await using var content=result.Content;
            using var output=new MemoryStream();await content.CopyToAsync(output);
            Assert.Equal(expected,output.ToArray());Assert.Equal("application/pdf",result.ContentType);
            Assert.Equal("CV mẫu.pdf",result.DownloadName);
        }
        try
        {
            company=await Company(tax1);foreignCompany=await Company(tax2);
            category=await db.ExecuteScalarAsync<int>("INSERT dbo.Categories(Name) OUTPUT inserted.CategoryId VALUES(@marker);",new{marker});
            owner=await User("owner","Candidate",null);outsider=await User("outside","Candidate",null);
            recruiter=await User("recruiter","Recruiter",company);foreign=await User("foreign","Recruiter",foreignCompany);
            admin=await User("admin","Admin",null);
            applicant=await db.ExecuteScalarAsync<int>("INSERT dbo.Applicants(UserId) OUTPUT inserted.ApplicantId VALUES(@owner);",new{owner});
            resume=await Resume(key,bytes.Length,true);defaultResume=await Resume(otherKey,different.Length,false);
            job=await db.ExecuteScalarAsync<int>("""
                INSERT dbo.Jobs(CompanyId,CategoryId,CreatedBy,Title,Description,Deadline,Status)
                OUTPUT inserted.JobId VALUES(@company,@category,@recruiter,@marker,'Fictional',CONVERT(date,DATEADD(day,5,SYSUTCDATETIME())),'Closed');
                """,new{company,category,recruiter,marker});
            application=await db.ExecuteScalarAsync<int>("""
                INSERT dbo.Applications(JobId,ApplicantId,ResumeId) OUTPUT inserted.ApplicationId VALUES(@job,@applicant,@resume);
                """,new{job,applicant,resume});
            await CheckFile(owner,ResumeAccessKind.Candidate,resume,bytes);
            var store=new DapperResumeStore(cs);
            Assert.Equal(ResumeChangeStatus.Saved,(await store.SetDefaultAsync(owner,defaultResume,default)).Status);
            Assert.Equal(ResumeChangeStatus.Saved,(await store.SoftDeleteAsync(owner,resume,default)).Status);
            var before=opens.Count;
            Assert.Null(await access.OpenAsync(owner,ResumeAccessKind.Candidate,resume,default));
            Assert.Null(await access.OpenAsync(outsider,ResumeAccessKind.Candidate,defaultResume,default));
            Assert.Null(await access.OpenAsync(foreign,ResumeAccessKind.RecruiterApplication,application,default));
            Assert.Null(await access.OpenAsync(recruiter,ResumeAccessKind.Admin,defaultResume,default));
            Assert.Null(await access.OpenAsync(owner,ResumeAccessKind.RecruiterApplication,application,default));
            Assert.Equal(before,opens.Count); // never attempts to open a denied resource
            await CheckFile(owner,ResumeAccessKind.Candidate,defaultResume,different);
            await CheckFile(recruiter,ResumeAccessKind.RecruiterApplication,application,bytes);
            await CheckFile(recruiter,ResumeAccessKind.RecruiterApplication,application,bytes);
            await CheckFile(admin,ResumeAccessKind.Admin,resume,bytes);
            Assert.Equal(2,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId=@recruiter AND Action='DownloadResume'
                  AND ObjectType='Resume' AND ObjectId=CONVERT(varchar(20),@resume) AND OldValue IS NULL AND NewValue IS NULL;
                """,new{recruiter,resume}));
            Assert.Equal(1,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId=@admin AND Action='DownloadResume' AND ObjectId=CONVERT(varchar(20),@resume);
                """,new{admin,resume}));
            Assert.Equal(0,await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId IN (@outsider,@foreign) AND Action='DownloadResume';",new{outsider,foreign}));
            // Only delete the single test file, leaving metadata and the other CV intact.
            File.Delete(Path.Combine(dir,key));
            Assert.Null(await access.OpenAsync(recruiter,ResumeAccessKind.RecruiterApplication,application,default));
            Assert.Equal(1,await db.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId=@recruiter AND Action='ResumeFileUnavailable' AND ObjectId=CONVERT(varchar(20),@resume)
                  AND OldValue IS NULL AND NewValue IS NULL;
                """,new{recruiter,resume}));
            await CheckFile(owner,ResumeAccessKind.Candidate,defaultResume,different);
        }
        finally
        {
            await db.ExecuteAsync("""
                DELETE dbo.AuditLogs WHERE UserId IN (@owner,@outsider,@recruiter,@foreign,@admin);
                DELETE dbo.Applications WHERE ApplicationId=@application AND ApplicantId=@applicant AND JobId=@job;
                DELETE dbo.Resumes WHERE ResumeId IN (@resume,@defaultResume) AND ApplicantId=@applicant;
                DELETE dbo.Applicants WHERE ApplicantId=@applicant AND UserId=@owner;
                DELETE dbo.Jobs WHERE JobId=@job AND CompanyId=@company;
                DELETE dbo.Users WHERE UserId IN (@owner,@outsider,@recruiter,@foreign,@admin) AND Email LIKE @pattern;
                DELETE dbo.Categories WHERE CategoryId=@category AND Name=@marker;
                DELETE dbo.Companies WHERE (CompanyId=@company AND TaxCode=@tax1) OR (CompanyId=@foreignCompany AND TaxCode=@tax2);
                """,new{owner,outsider,recruiter,foreign,admin,application,applicant,job,resume,defaultResume,category,company,foreignCompany,tax1,tax2,marker,pattern=marker+".%@example.test"});
            File.Delete(Path.Combine(dir,key));File.Delete(Path.Combine(dir,otherKey));Directory.Delete(dir);
        }
    }
}

