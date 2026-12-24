using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JobPortal.Tests;

public sealed class CvManagementSqlTests
{
    [IsolatedSqlFact]
    public async Task OwnCvManagementEnforcesCapDefaultAndRetainsExistingApplicationReference()
    {
        var configured=Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var target=new SqlConnectionStringBuilder(configured);
        Assert.StartsWith("JobPortalDb_DotTest_",target.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"localhost\SQLEXPRESS",target.DataSource,StringComparer.OrdinalIgnoreCase);
        await using var db=new SqlConnection(configured);await db.OpenAsync();
        async Task<object?> Sql(string statement,params(string Name,object Value)[] args)
        {
            await using var cmd=db.CreateCommand();cmd.CommandText=statement;
            foreach(var (name,value) in args)cmd.Parameters.AddWithValue(name,value);
            return await cmd.ExecuteScalarAsync();
        }
        async Task<int> Number(string statement,params(string Name,object Value)[] args)=>Convert.ToInt32(await Sql(statement,args));
        Assert.Equal(target.InitialCatalog,await Sql("SELECT DB_NAME();"));
        var instance=await Sql("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));");
        if(target.DataSource.EndsWith(@"\SQLEXPRESS",StringComparison.OrdinalIgnoreCase))
            Assert.Equal("SQLEXPRESS",instance);
        var marker=Guid.NewGuid().ToString("N");
        var ownerEmail=$"cv72.{marker}.owner@example.test";var otherEmail=$"cv72.{marker}.other@example.test";
        var path=Path.Combine(Path.GetTempPath(),"jobportal-test-cv72-"+marker);
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");b.UseSetting("ConnectionStrings:JobPortal",configured);
            b.UseSetting("ResumeStorage:Path",path);b.UseSetting("ConnectionStrings:Redis","");
        });
        var actual=host.Services.GetRequiredService<IConfiguration>().GetConnectionString("JobPortal");
        Assert.Equal(target.ConnectionString,new SqlConnectionStringBuilder(actual).ConnectionString);
        await using(var check=new SqlConnection(actual))
        {
            await check.OpenAsync();await using var cmd=check.CreateCommand();
            cmd.CommandText="SELECT DB_NAME();";Assert.Equal(target.InitialCatalog,await cmd.ExecuteScalarAsync());
            cmd.CommandText="SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));";Assert.Equal(instance,await cmd.ExecuteScalarAsync());
        }
        using var owner=host.CreateClient();using var other=host.CreateClient();
        const string route="/api/candidate/resumes";
        const string pass="Test-only-cv72-31!";
        async Task Register(HttpClient client,string email)
        {
            using var r=await client.PostAsJsonAsync("/api/auth/register",new{fullName="Fictional CV test",email,password=pass});
            Assert.True(r.StatusCode==HttpStatusCode.Created,await r.Content.ReadAsStringAsync());
            using var login=await client.PostAsJsonAsync("/api/auth/login",new{email,password=pass});
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",
                (await login.Content.ReadFromJsonAsync<AccessToken>())!.Token);
        }
        var docx=ResumeManagementTests.Docx();
        async Task<HttpResponseMessage> Upload(HttpClient client,string title)
        {
            using var form=new MultipartFormDataContent();var data=new ByteArrayContent(docx);
            data.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
            form.Add(data,"file","Fictional CV.docx");form.Add(new StringContent(title),"displayName");
            return await client.PostAsync(route,form);
        }
        async Task<ResumeInfo> Create(string name)
        {
            using var r=await Upload(owner,name);Assert.True(r.StatusCode==HttpStatusCode.Created,await r.Content.ReadAsStringAsync());
            return (await r.Content.ReadFromJsonAsync<ResumeInfo>())!;
        }
        async Task<ResumeInfo[]> List(HttpClient client)=>(await client.GetFromJsonAsync<ResumeInfo[]>(route))!;
        var applicant=0;var application=0;
        try
        {
            await Register(owner,ownerEmail);await Register(other,otherEmail);
            applicant=await Number("SELECT a.ApplicantId FROM dbo.Applicants a JOIN dbo.Users u ON u.UserId=a.UserId WHERE u.Email=@mail;",("@mail",ownerEmail));
            Assert.True(applicant>0);
            var first=await Create("First CV");Assert.True(first.IsDefault);Assert.True(first.HasFile);
            var second=await Create("Second CV");Assert.False(second.IsDefault);
            await Create("Third CV");await Create("Fourth CV");
            var concurrent=await Task.WhenAll(Upload(owner,"Race A"),Upload(owner,"Race B"));
            Assert.Equal(new[]{HttpStatusCode.Created,HttpStatusCode.Conflict},concurrent.Select(x=>x.StatusCode).Order());
            foreach(var r in concurrent)r.Dispose();
            var list=await List(owner);Assert.Equal(5,list.Length);Assert.Single(list,x=>x.IsDefault);
            Assert.All(list,x=>Assert.True(x.HasFile));Assert.Equal(5,Directory.GetFiles(path).Length);
            Assert.Empty(await List(other));
            var url=route+"/"+second.ResumeId;
            Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.PutAsJsonAsync(url,new{displayName="Unauthorized CV"})).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsync(url+"/default",null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await other.DeleteAsync(url)).StatusCode);
            using(var renamed=await owner.PutAsJsonAsync(url,new{displayName="Updated CV"}))
            {
                Assert.Equal(HttpStatusCode.OK,renamed.StatusCode);
                Assert.Equal("Updated CV",(await renamed.Content.ReadFromJsonAsync<ResumeInfo>())!.DisplayName);
            }
            Assert.Equal(HttpStatusCode.OK,(await owner.PostAsync(url+"/default",null)).StatusCode);
            Assert.Equal(second.ResumeId,Assert.Single(await List(owner),x=>x.IsDefault).ResumeId);
            var job=await Number("SELECT TOP(1) JobId FROM dbo.Jobs WHERE IsDeleted=0 ORDER BY JobId;");
            Assert.True(job>0,"Isolated seeded database needs one fictional job.");
            application=await Number("""
                INSERT dbo.Applications(JobId,ApplicantId,ResumeId) OUTPUT inserted.ApplicationId
                VALUES(@job,@applicant,@resume);
                """,("@job",job),("@applicant",applicant),("@resume",second.ResumeId));
            var stored=(string?)await Sql("SELECT StoredName FROM dbo.Resumes WHERE ResumeId=@resume AND ApplicantId=@applicant;",
                ("@resume",second.ResumeId),("@applicant",applicant));
            Assert.Matches("^[a-f0-9]{32}[.]docx$",stored!);
            var file=Path.Combine(path,stored!);Assert.True(File.Exists(file));
            Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await owner.DeleteAsync(url)).StatusCode);
            list=await List(owner);Assert.Equal(4,list.Length);Assert.DoesNotContain(list,x=>x.ResumeId==second.ResumeId);
            Assert.Single(list,x=>x.IsDefault);
            Assert.Equal(1,await Number("""
                SELECT COUNT(*) FROM dbo.Applications ap JOIN dbo.Resumes r ON r.ResumeId=ap.ResumeId
                WHERE ap.ApplicationId=@application AND r.ResumeId=@resume AND r.IsDeleted=1 AND r.IsDefault=0;
                """,("@application",application),("@resume",second.ResumeId)));
            Assert.Equal(docx,await File.ReadAllBytesAsync(file)); // bytes retained, not reconstructed
            Assert.True((await Create("Replacement CV")).HasFile);
            Assert.Equal(5,(await List(owner)).Length);Assert.Equal(6,Directory.GetFiles(path).Length);
            Assert.Equal(0,await Number("""
                SELECT COUNT(*) FROM dbo.AuditLogs al JOIN dbo.Users u ON u.UserId=al.UserId
                WHERE u.Email=@mail AND al.ObjectType='Resume' AND (al.OldValue IS NOT NULL OR al.NewValue IS NOT NULL);
                """,("@mail",ownerEmail)));
            Assert.True(await Number("""
                SELECT COUNT(*) FROM dbo.AuditLogs al JOIN dbo.Users u ON u.UserId=al.UserId
                WHERE u.Email=@mail AND al.ObjectType='Resume' AND al.Action='SoftDeleteResume';
                """,("@mail",ownerEmail))==1);
        }
        finally
        {
            await Sql("""
                DECLARE @ids TABLE(UserId int PRIMARY KEY);
                INSERT @ids SELECT UserId FROM dbo.Users WHERE Email IN(@owner,@other);
                DELETE FROM dbo.Applications WHERE ApplicationId=@application
                    AND ApplicantId IN(SELECT ApplicantId FROM dbo.Applicants WHERE UserId IN(SELECT UserId FROM @ids));
                DELETE r FROM dbo.Resumes r JOIN dbo.Applicants a ON r.ApplicantId=a.ApplicantId WHERE a.UserId IN(SELECT UserId FROM @ids);
                DELETE dbo.Applicants WHERE UserId IN(SELECT UserId FROM @ids);
                DELETE dbo.RefreshTokens WHERE UserId IN(SELECT UserId FROM @ids);
                DELETE dbo.AuditLogs WHERE UserId IN(SELECT UserId FROM @ids);
                DELETE dbo.Users WHERE UserId IN(SELECT UserId FROM @ids);
                """,("@owner",ownerEmail),("@other",otherEmail),("@application",application));
            if(Directory.Exists(path))
            {
                foreach(var f in Directory.GetFiles(path))
                {
                    Assert.StartsWith(path+Path.DirectorySeparatorChar,Path.GetFullPath(f),StringComparison.OrdinalIgnoreCase);
                    File.Delete(f);
                }
                Directory.Delete(path);
            }
        }
    }
}
