using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Xunit;

namespace JobPortal.Tests;

public sealed class RecruitingWorkflowSqlTests
{
    [IsolatedSqlFact]
    public async Task RecruiterOwnershipAndAdminDecisionsWorkAcrossCompanyJobsAndPublicSearch()
    {
        var target=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!);
        Assert.StartsWith("JobPortalDb_DotTest_",target.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.True(target.DataSource.Equals("localhost",StringComparison.OrdinalIgnoreCase)||
            target.DataSource.StartsWith(@"localhost\",StringComparison.OrdinalIgnoreCase));
        var marker=Guid.NewGuid().ToString("N");
        var suffix=RandomNumberGenerator.GetInt32(10000000,100000000).ToString();
        var tax="96"+suffix;var tax2="97"+suffix;
        var email=$"recruit.{marker}@example.test";var external=$"external.{marker}@example.test";
        var adminEmail=$"admin.{marker}@example.test";
        var pass="Valid4"+Convert.ToBase64String(RandomNumberGenerator.GetBytes(21));
        var hash=new AccountPasswords().Hash(pass);
        await using var sql=new SqlConnection(target.ConnectionString);await sql.OpenAsync();
        async Task<int> Execute(string script,params (string Name,object Value)[] args)
        {
            await using var command=sql.CreateCommand();
            command.CommandText=script;
            foreach(var p in args)command.Parameters.AddWithValue(p.Name,p.Value);
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }
        using var fixtureHost=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:JobPortal",target.ConnectionString);
            b.UseSetting("MailHog:Host","");
        });
        var effective=fixtureHost.Services.GetRequiredService<IConfiguration>().GetConnectionString("JobPortal");
        Assert.NotNull(effective);
        Assert.Equal(target.ConnectionString,new SqlConnectionStringBuilder(effective).ConnectionString);
        await using(var actual=new SqlConnection(effective))
        {
            await actual.OpenAsync();
            await using var identity=actual.CreateCommand();
            identity.CommandText="SELECT DB_NAME(),CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));";
            await using var identityReader=await identity.ExecuteReaderAsync();
            Assert.True(await identityReader.ReadAsync());
            Assert.Equal(target.InitialCatalog,identityReader.GetString(0));
            Assert.Equal("SQLEXPRESS",identityReader.GetString(1),ignoreCase:true);
        }
        using var anon=fixtureHost.CreateClient();
        using var owner=fixtureHost.CreateClient();
        using var other=fixtureHost.CreateClient();
        using var admin=fixtureHost.CreateClient();
        using var adminOtherTab=fixtureHost.CreateClient();
        static async Task Login(HttpClient client,string address,string password)
        {
            using var response=await client.PostAsJsonAsync("/api/auth/login",new{email=address,password});
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            var token=await response.Content.ReadFromJsonAsync<AccessToken>();
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token!.Token);
        }
        static async Task Expect(Task<HttpResponseMessage> response,HttpStatusCode code)
        {
            using var r=await response;
            Assert.True(r.StatusCode==code,$"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri?.AbsolutePath}: expected {code} got {r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        }
        var company=0;var company2=0;var application=0;
        try
        {
            company=await Execute("INSERT dbo.Companies(Name,TaxCode,ApprovalStatus) OUTPUT inserted.CompanyId VALUES (@name,@tax,'Pending');",("@name","Owner "+marker),("@tax",tax));
            company2=await Execute("INSERT dbo.Companies(Name,TaxCode,ApprovalStatus) OUTPUT inserted.CompanyId VALUES (@name,@tax,'Active');",("@name","Other "+marker),("@tax",tax2));
            var adminId=await Execute("""
                INSERT dbo.Users(FullName,Email,PasswordHash,Role,CompanyId) VALUES
                    ('Owner fixture',@email,@hash,'Recruiter',@company),
                    ('External fixture',@external,@hash,'Recruiter',@company2);
                INSERT dbo.Users(FullName,Email,PasswordHash,Role) OUTPUT inserted.UserId VALUES ('Admin fixture',@adminEmail,@hash,'Admin');
                """,("@email",email),("@external",external),("@adminEmail",adminEmail),("@hash",hash),("@company",company),("@company2",company2));
            await Login(owner,email,pass);await Login(other,external,pass);await Login(admin,adminEmail,pass);
            adminOtherTab.DefaultRequestHeaders.Authorization=admin.DefaultRequestHeaders.Authorization;
            const string mine="/api/recruiter/company";
            var decision=$"/api/admin/companies/{company}";
            const string jobs="/api/recruiter/jobs";
            await Expect(anon.GetAsync(mine),HttpStatusCode.Unauthorized);
            await Expect(other.PostAsync(decision+"/approve",null),HttpStatusCode.Forbidden);
            Assert.Equal(company,(await owner.GetFromJsonAsync<CompanyProfile>(mine))!.CompanyId);
            Assert.Equal(company2,(await other.GetFromJsonAsync<CompanyProfile>(mine))!.CompanyId);
            await Expect(other.GetAsync(decision+"/profile"),HttpStatusCode.Forbidden);
            var cats=(await owner.GetFromJsonAsync<VacanciesCatalogue>("/api/recruiting/catalogue"))!;
            var cat=cats.Categories.First().Id;var skill=cats.Skills.First().Id;
            VacancyInput Form(string label,int id,bool required=true)=>new(cat,$"{label} {marker}","Fictional description",
                "Fictional requirements","Fictional benefits","Junior","FullTime","Hưng Yên",2,1000,2000,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(13)),[new(id,required)]);
            await Expect(owner.PostAsJsonAsync(jobs,Form("Blocked",skill)),HttpStatusCode.Forbidden);
            await Expect(admin.PostAsJsonAsync(decision+"/reject",new{reason=" "}),HttpStatusCode.BadRequest);
            await Expect(admin.PostAsJsonAsync(decision+"/reject",new{reason="Bổ sung hồ sơ"}),HttpStatusCode.OK);
            Assert.Equal("Bổ sung hồ sơ",(await owner.GetFromJsonAsync<CompanyProfile>(mine))!.RejectReason);
            await Expect(owner.PutAsJsonAsync(mine,new{name="Company "+marker,taxCode=tax,industry="IT",website="https://example.test"}),HttpStatusCode.OK);
            await Expect(owner.PostAsync(mine+"/resubmit",null),HttpStatusCode.OK);
            var companyRace=await Task.WhenAll(admin.PostAsync(decision+"/approve",null),adminOtherTab.PostAsync(decision+"/approve",null));
            Assert.Equal(new[]{HttpStatusCode.OK,HttpStatusCode.Conflict},companyRace.Select(r=>r.StatusCode).Order());
            foreach(var r in companyRace)r.Dispose();
            Assert.Equal(1,await Execute("SELECT COUNT(*) FROM dbo.AuditLogs WHERE ObjectType='Company' AND ObjectId=CONVERT(varchar(20),@id) AND Action='ApproveCompany' AND UserId=@actor;",("@id",company),("@actor",adminId)));
            await Expect(owner.PutAsJsonAsync(mine,new{name="Company "+marker,taxCode=tax2}),HttpStatusCode.Conflict);
            await Expect(owner.PostAsJsonAsync(jobs,Form("Invalid",int.MaxValue)),HttpStatusCode.BadRequest);
            await Expect(owner.PostAsJsonAsync(jobs,Form("Bad salary",skill) with{SalaryMax=1}),HttpStatusCode.BadRequest);
            await Expect(owner.PostAsJsonAsync(jobs,Form("Bad date",skill) with{Deadline=DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2))}),HttpStatusCode.BadRequest);
            async Task<Vacancy> Create(string label)
            {
                using var made=await owner.PostAsJsonAsync(jobs,Form(label,skill));
                Assert.True(made.StatusCode==HttpStatusCode.Created,await made.Content.ReadAsStringAsync());
                return (await made.Content.ReadFromJsonAsync<Vacancy>())!;
            }
            var created=await Create("Alpha");string own=$"{jobs}/{created.JobId}";string review=$"/api/admin/jobs/{created.JobId}";
            Assert.Equal("Draft",created.Status);Assert.True(Assert.Single(created.Skills).IsRequired);
            var publicDetail=$"/api/jobs/{created.JobId}";
            await Expect(anon.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(other.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(owner.GetAsync(publicDetail),HttpStatusCode.OK);
            await Expect(admin.GetAsync(publicDetail),HttpStatusCode.OK);
            await Expect(other.GetAsync(own),HttpStatusCode.NotFound);
            await Expect(other.PutAsJsonAsync(own,Form("Other",skill)),HttpStatusCode.NotFound);
            await Expect(other.PostAsync(own+"/submit",null),HttpStatusCode.NotFound);
            await Expect(owner.PutAsJsonAsync(own,Form("Edited",skill,false)),HttpStatusCode.OK);
            Assert.False(Assert.Single((await owner.GetFromJsonAsync<Vacancy>(own))!.Skills).IsRequired);
            await Expect(owner.PostAsync(own+"/submit",null),HttpStatusCode.OK);
            await Expect(admin.PostAsJsonAsync(review+"/reject",new{reason=" "}),HttpStatusCode.BadRequest);
            await Expect(admin.PostAsJsonAsync(review+"/reject",new{reason="Thiếu thông tin"}),HttpStatusCode.OK);
            Assert.Equal("Thiếu thông tin",(await owner.GetFromJsonAsync<Vacancy>(own))!.RejectReason);
            await Expect(owner.PostAsync(own+"/submit",null),HttpStatusCode.OK);
            var queue=(await admin.GetFromJsonAsync<PageResult<Vacancy>>($"/api/admin/jobs?keyword={marker}&status=Pending"))!;
            Assert.Equal(created.JobId,Assert.Single(queue.Items).JobId);
            var jobRace=await Task.WhenAll(admin.PostAsync(review+"/approve",null),adminOtherTab.PostAsync(review+"/approve",null));
            Assert.Equal(new[]{HttpStatusCode.OK,HttpStatusCode.Conflict},jobRace.Select(r=>r.StatusCode).Order());
            foreach(var r in jobRace)r.Dispose();
            Assert.Equal(1,await Execute("SELECT COUNT(*) FROM dbo.AuditLogs WHERE ObjectType='Job' AND ObjectId=CONVERT(varchar(20),@id) AND Action='ApproveJob' AND UserId=@actor;",("@id",created.JobId),("@actor",adminId)));
            var visible=(await anon.GetFromJsonAsync<JobPage>($"/api/jobs?keyword={marker}"))!;
            Assert.Equal(1,visible.TotalItems);
            var detail=(await anon.GetFromJsonAsync<PublicJobDetail>(publicDetail))!;
            Assert.Equal(created.JobId,detail.JobId);
            Assert.Equal("Fictional description",detail.Description);
            Assert.Equal("Fictional requirements",detail.Requirements);
            Assert.Equal("Fictional benefits",detail.Benefits);
            Assert.False(detail.AlreadyApplied);
            Assert.Equal(skill,Assert.Single(detail.Skills).SkillId);
            var revision=Form("Revised",skill) with{Deadline=DateOnly.FromDateTime(created.Deadline)};
            await Expect(owner.PutAsJsonAsync(own,revision),HttpStatusCode.OK);
            Assert.Equal(1,await Execute("SELECT COUNT(*) FROM dbo.Jobs WHERE JobId=@id AND Status='Pending' AND Title=@title;",
                ("@id",created.JobId),("@title",revision.Title)));
            Assert.Equal(1,await Execute("SELECT COUNT(*) FROM dbo.AuditLogs WHERE ObjectType='Job' AND ObjectId=CONVERT(varchar(20),@id) AND Action='ResubmitEditedJob';",
                ("@id",created.JobId)));
            Assert.Empty((await anon.GetFromJsonAsync<JobPage>($"/api/jobs?keyword={marker}"))!.Items);
            await Expect(anon.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(other.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(owner.GetAsync(publicDetail),HttpStatusCode.OK);
            await Expect(admin.PostAsync(review+"/approve",null),HttpStatusCode.OK);
            Assert.Equal("Approved",(await owner.GetFromJsonAsync<Vacancy>(own))!.Status);
            Assert.Equal(1,(await anon.GetFromJsonAsync<JobPage>($"/api/jobs?keyword={Uri.EscapeDataString(revision.Title)}"))!.TotalItems);
            application=await Execute("""
                INSERT dbo.Applications(JobId,ApplicantId,ResumeId,Status) OUTPUT inserted.ApplicationId
                SELECT TOP(1) @job,r.ApplicantId,r.ResumeId,'Interview' FROM dbo.Resumes r ORDER BY r.ResumeId;
                """,("@job",created.JobId));
            Assert.True(application>0);
            var appliedUser=await Execute("SELECT p.UserId FROM dbo.Applications a JOIN dbo.Applicants p ON p.ApplicantId=a.ApplicantId WHERE a.ApplicationId=@id;",("@id",application));
            var detailRepo=new JobPortal.Infrastructure.DapperPublicJobDetails(effective);
            var vnToday=DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
            Assert.True((await detailRepo.FindAsync(created.JobId,vnToday,new(false,null,appliedUser),CancellationToken.None))!.AlreadyApplied);
            Assert.False((await detailRepo.FindAsync(created.JobId,vnToday,new(false,null,0),CancellationToken.None))!.AlreadyApplied);
            await Execute("""
                INSERT dbo.ApplicationStatusHistory(ApplicationId,FromStatus,ToStatus,Reason,ChangedBy)
                    VALUES (@application,'Screening','Interview','Fixture history',@actor);
                SELECT 1;
                """,("@application",application),("@actor",adminId));
            await Expect(owner.DeleteAsync(own),HttpStatusCode.Conflict);
            await Expect(owner.PostAsync(own+"/close",null),HttpStatusCode.OK);
            Assert.Equal("Closed",(await owner.GetFromJsonAsync<Vacancy>(own))!.Status);
            await Expect(anon.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(other.GetAsync(publicDetail),HttpStatusCode.NotFound);
            await Expect(owner.GetAsync(publicDetail),HttpStatusCode.OK);
            await Expect(admin.GetAsync(publicDetail),HttpStatusCode.OK);
            Assert.Empty((await anon.GetFromJsonAsync<JobPage>($"/api/jobs?keyword={marker}"))!.Items);
            Assert.Equal(1,await Execute("""
                SELECT COUNT(*) FROM dbo.Applications a JOIN dbo.ApplicationStatusHistory h ON h.ApplicationId=a.ApplicationId
                WHERE a.ApplicationId=@application AND a.JobId=@job AND a.Status='Interview'
                    AND h.FromStatus='Screening' AND h.ToStatus='Interview' AND h.Reason='Fixture history' AND h.ChangedBy=@actor;
                """,("@application",application),("@job",created.JobId),("@actor",adminId)));
            var locked=await Create("Cascade");
            var draft=await Create("Keep Draft");
            await Expect(owner.PostAsync($"{jobs}/{locked.JobId}/submit",null),HttpStatusCode.OK);
            await Expect(admin.PostAsync($"/api/admin/jobs/{locked.JobId}/approve",null),HttpStatusCode.OK);
            var expired=await Create("Expired witness");
            await Expect(owner.PostAsync($"{jobs}/{expired.JobId}/submit",null),HttpStatusCode.OK);
            await Expect(admin.PostAsync($"/api/admin/jobs/{expired.JobId}/approve",null),HttpStatusCode.OK);
            await Execute("UPDATE dbo.Jobs SET Deadline=@past WHERE JobId=@id; SELECT 1;",("@past",vnToday.AddDays(-1).ToDateTime(TimeOnly.MinValue)),("@id",expired.JobId));
            await Expect(anon.GetAsync($"/api/jobs/{expired.JobId}"),HttpStatusCode.NotFound);
            await Expect(other.GetAsync($"/api/jobs/{expired.JobId}"),HttpStatusCode.NotFound);
            await Expect(admin.GetAsync($"/api/jobs/{expired.JobId}"),HttpStatusCode.OK);
            await Expect(owner.PutAsJsonAsync(mine,new{name="Changed "+marker,taxCode=tax}),HttpStatusCode.OK);
            Assert.Equal("Pending",(await owner.GetFromJsonAsync<CompanyProfile>(mine))!.ApprovalStatus);
            Assert.Equal("Approved",(await owner.GetFromJsonAsync<Vacancy>($"{jobs}/{locked.JobId}"))!.Status);
            Assert.Empty((await anon.GetFromJsonAsync<JobPage>($"/api/jobs?keyword={marker}"))!.Items);
            await Expect(admin.PostAsync(decision+"/approve",null),HttpStatusCode.OK);
            var remove=await Create("Remove draft");
            await Expect(owner.DeleteAsync($"{jobs}/{remove.JobId}"),HttpStatusCode.NoContent);
            await Expect(owner.GetAsync($"{jobs}/{remove.JobId}"),HttpStatusCode.NotFound);
            await Expect(admin.PostAsJsonAsync(decision+"/lock",new{reason="Kiểm tra khóa"}),HttpStatusCode.OK);
            Assert.Equal("Closed",(await owner.GetFromJsonAsync<Vacancy>($"{jobs}/{locked.JobId}"))!.Status);
            Assert.Equal("Draft",(await owner.GetFromJsonAsync<Vacancy>($"{jobs}/{draft.JobId}"))!.Status);
            await Expect(owner.PutAsJsonAsync(mine,new{name="Blocked "+marker,taxCode=tax}),HttpStatusCode.Forbidden);
            Assert.True(await Execute("SELECT COUNT(*) FROM dbo.Notifications n JOIN dbo.Users u ON u.UserId=n.UserId WHERE u.Email=@email AND n.Type IN ('JobApproved','JobRejected');",("@email",email))>=3);
        }
        finally
        {
            await Execute("""
                DELETE dbo.Notifications WHERE CHARINDEX(@marker,Content)>0 OR UserId IN (SELECT UserId FROM dbo.Users WHERE Email IN (@email,@external,@adminEmail));
                DELETE dbo.AuditLogs WHERE UserId IN (SELECT UserId FROM dbo.Users WHERE Email IN (@email,@external,@adminEmail));
                DELETE dbo.ApplicationStatusHistory WHERE ApplicationId=@application;
                DELETE dbo.Applications WHERE ApplicationId=@application;
                DELETE dbo.JobSkills WHERE JobId IN (SELECT JobId FROM dbo.Jobs WHERE CompanyId IN (@company,@company2));
                DELETE dbo.Jobs WHERE CompanyId IN (@company,@company2);
                DELETE dbo.RefreshTokens WHERE UserId IN (SELECT UserId FROM dbo.Users WHERE Email IN (@email,@external,@adminEmail));
                DELETE dbo.Users WHERE Email IN (@email,@external,@adminEmail);
                DELETE dbo.Companies WHERE CompanyId IN (@company,@company2) AND TaxCode IN (@tax,@tax2);
                SELECT 1;
                """,("@marker",marker),("@email",email),("@external",external),("@adminEmail",adminEmail),
                ("@company",company),("@company2",company2),("@tax",tax),("@tax2",tax2),("@application",application));
        }
    }
}
