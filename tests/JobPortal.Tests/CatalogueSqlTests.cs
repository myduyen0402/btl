using ClosedXML.Excel;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace JobPortal.Tests;

public sealed class CatalogueSqlTests
{
    [IsolatedSqlFact]
    public async Task ImportPreviewAndCommitRetireAndKeepExistingJobSkill()
    {
        var configured = Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var target = new SqlConnectionStringBuilder(configured);
        Assert.StartsWith("JobPortalDb_DotTest_",target.InitialCatalog,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"localhost\SQLEXPRESS",target.DataSource,StringComparer.OrdinalIgnoreCase);
        await using var db=new SqlConnection(configured);await db.OpenAsync();
        async Task<object?> Command(string sql, params (string Name,object Value)[] args)
        {
            await using var cmd=db.CreateCommand();cmd.CommandText=sql;
            foreach(var (name,value) in args)cmd.Parameters.AddWithValue(name,value);
            return await cmd.ExecuteScalarAsync();
        }
        async Task<int> Count(string sql,params (string Name,object Value)[] args)=>Convert.ToInt32(await Command(sql,args));
        Assert.Equal(target.InitialCatalog,await Command("SELECT DB_NAME();"));
        Assert.Equal("SQLEXPRESS",await Command("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));"));
        var marker="Cat62"+Guid.NewGuid().ToString("N");
        var name=marker+" C#";
        var second=marker+" Kỹ năng";
        var categoryName=marker+" ngành";
        var mail=marker+"@example.test";var recMail=marker+"r@example.test";
        var pass="Valid4"+Convert.ToBase64String(RandomNumberGenerator.GetBytes(21));
        var hash=new AccountPasswords().Hash(pass);
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
        {
            b.UseEnvironment("Development");b.UseSetting("ConnectionStrings:JobPortal",configured);
            b.UseSetting("ConnectionStrings:Redis","");
            b.UseSetting("MailHog:Host","");
            b.ConfigureServices(s=>
            {
                s.RemoveAll<IDistributedCache>();
                s.AddSingleton<IDistributedCache>(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
            });
        });
        var actual=host.Services.GetRequiredService<IConfiguration>().GetConnectionString("JobPortal");
        Assert.Equal(target.ConnectionString,new SqlConnectionStringBuilder(actual).ConnectionString);
        await using(var identity=new SqlConnection(actual))
        {
            await identity.OpenAsync();
            await using var cmd=identity.CreateCommand();
            cmd.CommandText="SELECT DB_NAME();";Assert.Equal(target.InitialCatalog,await cmd.ExecuteScalarAsync());
            cmd.CommandText="SELECT CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'));";Assert.Equal("SQLEXPRESS",await cmd.ExecuteScalarAsync());
        }
        using var anon=host.CreateClient();using var admin=host.CreateClient();using var recruiter=host.CreateClient();
        async Task Login(HttpClient client,string email)
        {
            using var r=await client.PostAsJsonAsync("/api/auth/login",new{email,password=pass});
            Assert.Equal(HttpStatusCode.OK,r.StatusCode);
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",
                (await r.Content.ReadFromJsonAsync<AccessToken>())!.Token);
        }
        async Task<CatalogueItem> Item(Task<HttpResponseMessage> request,HttpStatusCode expected)
        {
            using var r=await request;Assert.True(r.StatusCode==expected,await r.Content.ReadAsStringAsync());
            return (await r.Content.ReadFromJsonAsync<CatalogueItem>())!;
        }
        async Task<VacanciesCatalogue> Picker()=> (await anon.GetFromJsonAsync<VacanciesCatalogue>("/api/jobs/catalogue"))!;
        async Task<SkillImportResult> Import(bool preview)
        {
            using var workbook=new XLWorkbook();var sheet=workbook.AddWorksheet("Skills");
            sheet.Cell(1,1).Value="Name";sheet.Cell(2,1).Value=name;sheet.Cell(3,1).Value=name.ToLowerInvariant();
            // Blank row 4; formula row 5, punctuation/accent row 6.
            sheet.Cell(5,1).FormulaA1="1+1";sheet.Cell(6,1).Value=second;
            sheet.Cell(7,1).Value=new string('a',101);
            using var data=new MemoryStream();workbook.SaveAs(data);
            using var form=new MultipartFormDataContent();
            form.Add(new ByteArrayContent(data.ToArray()),"file","skills.xlsx");
            using var response=await admin.PostAsync($"/api/admin/catalogue/skills/import?preview={preview.ToString().ToLowerInvariant()}",form);
            Assert.True(response.StatusCode==HttpStatusCode.OK,await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<SkillImportResult>())!;
        }
        var adminId=0;var recruiterId=0;var company=0;var job=0;var skill=0;var category=0;
        try
        {
            var tax="98"+RandomNumberGenerator.GetInt32(10000000,100000000).ToString();
            company=await Count("INSERT dbo.Companies(Name,TaxCode,ApprovalStatus) OUTPUT inserted.CompanyId VALUES(@marker,@tax,'Active');",
                ("@marker",marker),("@tax",tax));
            adminId=await Count("INSERT dbo.Users(FullName,Email,PasswordHash,Role) OUTPUT inserted.UserId VALUES(@marker,@mail,@hash,'Admin');",
                ("@marker",marker),("@mail",mail),("@hash",hash));
            recruiterId=await Count("INSERT dbo.Users(FullName,Email,PasswordHash,Role,CompanyId) OUTPUT inserted.UserId VALUES(@marker,@mail,@hash,'Recruiter',@company);",
                ("@marker",marker),("@mail",recMail),("@hash",hash),("@company",company));
            await Login(admin,mail);await Login(recruiter,recMail);
            Assert.DoesNotContain((await Picker()).Skills,x=>x.Name==name); // warm cache
            Assert.Equal(HttpStatusCode.Forbidden,(await recruiter.GetAsync("/api/admin/catalogue/skills")).StatusCode);
            var preview=await Import(true);
            Assert.True(preview.Preview);
            Assert.Equal(new[]{"ready","duplicate_file","invalid","invalid","ready","invalid"},preview.Rows.Select(x=>x.Status));
            Assert.Equal(0,await Count("SELECT COUNT(*) FROM dbo.Skills WHERE Name=@name;",("@name",name)));
            Assert.DoesNotContain((await Picker()).Skills,x=>x.Name==name);
            var imported=await Import(false);
            Assert.False(imported.Preview);
            Assert.Equal(new[]{"created","duplicate_file","invalid","invalid","created","invalid"},imported.Rows.Select(x=>x.Status));
            var choices=await Picker();skill=Assert.Single(choices.Skills,x=>x.Name==name).Id;
            Assert.Contains(choices.Skills,x=>x.Name==second);
            Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/admin/catalogue/skills",new{name=name.ToLowerInvariant()})).StatusCode);
            Assert.Equal(2,await Count("SELECT COUNT(*) FROM dbo.AuditLogs WHERE UserId=@actor AND Action='ImportSkill';",("@actor",adminId)));
            category=(await Item(admin.PostAsJsonAsync("/api/admin/catalogue/categories",new{name=categoryName}),HttpStatusCode.Created)).Id;
            Assert.Contains((await Picker()).Categories,x=>x.Id==category);
            var before=await Item(admin.PutAsJsonAsync($"/api/admin/catalogue/categories/{category}",new{name=categoryName+" đổi"}),HttpStatusCode.OK);
            Assert.Contains((await Picker()).Categories,x=>x.Id==category&&x.Name==before.Name);
            var input=new VacancyInput(category,marker,"Fictional description",null,null,"Junior","FullTime",null,1,null,null,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)),[new(skill,true)]);
            using(var made=await recruiter.PostAsJsonAsync("/api/recruiter/jobs",input))
            {
                Assert.True(made.StatusCode==HttpStatusCode.Created,await made.Content.ReadAsStringAsync());
                job=(await made.Content.ReadFromJsonAsync<Vacancy>())!.JobId;
            }
            var retired=await Item(admin.PostAsync($"/api/admin/catalogue/skills/{skill}/retire",null),HttpStatusCode.OK);
            Assert.False(retired.IsActive);
            Assert.DoesNotContain((await Picker()).Skills,x=>x.Id==skill);
            var manager=(await admin.GetFromJsonAsync<CatalogueItem[]>("/api/admin/catalogue/skills"))!;
            Assert.Contains(manager,x=>x.Id==skill&&!x.IsActive);
            var old=(await recruiter.GetFromJsonAsync<Vacancy>($"/api/recruiter/jobs/{job}"))!;
            Assert.False(Assert.Single(old.Skills).IsActive);Assert.True(Assert.Single(old.Skills).IsRequired);
            using(var edit=await recruiter.PutAsJsonAsync($"/api/recruiter/jobs/{job}",input with{Title=marker+" revised"}))
                Assert.True(edit.StatusCode==HttpStatusCode.OK,await edit.Content.ReadAsStringAsync());
            Assert.Equal(1,await Count("SELECT COUNT(*) FROM dbo.JobSkills WHERE JobId=@job AND SkillId=@skill AND IsRequired=1;",
                ("@job",job),("@skill",skill)));
            Assert.Equal(HttpStatusCode.BadRequest,(await recruiter.PostAsJsonAsync("/api/recruiter/jobs",input with{Title=marker+" new"})).StatusCode);
            Assert.Equal("duplicate_existing",(await Import(false)).Rows[0].Status);
            Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/admin/catalogue/skills",new{name})).StatusCode);
            Assert.False((await Item(admin.PutAsJsonAsync($"/api/admin/catalogue/skills/{skill}",new{name=name+" rename"}),HttpStatusCode.OK)).IsActive);
            await Item(admin.PostAsync($"/api/admin/catalogue/categories/{category}/retire",null),HttpStatusCode.OK);
            Assert.DoesNotContain((await Picker()).Categories,x=>x.Id==category);
        }
        finally
        {
            // Cleanup exact fixture marker and actor IDs, never other records or live DB.
            await Command("""
                DELETE a FROM dbo.AuditLogs a WHERE a.UserId IN (@admin,@recruit);
                DELETE js FROM dbo.JobSkills js JOIN dbo.Jobs j ON j.JobId=js.JobId WHERE j.CompanyId=@company AND j.Title LIKE @prefix;
                DELETE dbo.Jobs WHERE CompanyId=@company AND Title LIKE @prefix;
                DELETE dbo.Skills WHERE Name LIKE @prefix;
                DELETE dbo.Categories WHERE Name LIKE @prefix;
                DELETE dbo.RefreshTokens WHERE UserId IN (@admin,@recruit);
                DELETE dbo.Users WHERE UserId IN (@admin,@recruit) AND Email LIKE @prefix;
                DELETE dbo.Companies WHERE CompanyId=@company AND Name=@marker;
                """,("@admin",adminId),("@recruit",recruiterId),("@company",company),("@prefix",marker+"%"),("@marker",marker));
        }
    }
}

