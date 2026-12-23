using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Xunit;

namespace JobPortal.Tests;

public sealed class CompanySqlTests
{
    [IsolatedSqlFact]
    public async Task AdminCompanyCrudFiltersAndAuditsSoftDelete()
    {
        var target=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!);
        Assert.StartsWith("JobPortalDb_DotTest_", target.InitialCatalog, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("localhost", target.DataSource, StringComparison.OrdinalIgnoreCase);
        var marker=Guid.NewGuid().ToString("N");
        var email=$"crud.{marker}@example.test";
        var tax="98"+RandomNumberGenerator.GetInt32(0,100000000).ToString("D8");
        var password="A4"+Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        await using var db=new SqlConnection(target.ConnectionString);
        await db.OpenAsync();
        using var host=new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:JobPortal",target.ConnectionString);
        });
        using var client=host.CreateClient();
        var id=0;
        var admin=0;
        try
        {
            await using (var seed=db.CreateCommand())
            {
                seed.CommandText="""
                    INSERT dbo.Users(FullName,Email,PasswordHash,Role)
                    OUTPUT inserted.UserId VALUES ('CRUD fixture admin',@Email,@Hash,'Admin');
                    """;
                seed.Parameters.AddWithValue("@Email",email);
                seed.Parameters.AddWithValue("@Hash",new AccountPasswords().Hash(password));
                admin=(int)(await seed.ExecuteScalarAsync())!;
            }

            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/health/live")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/health/ready")).StatusCode);
            const string path="/api/admin/companies";
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(path)).StatusCode);
            using var login=await client.PostAsJsonAsync("/api/auth/login",new {email,password});
            Assert.Equal(HttpStatusCode.OK,login.StatusCode);
            var token=(await login.Content.ReadFromJsonAsync<AccessToken>())!;
            client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token.Token);
            using var created=await client.PostAsJsonAsync(path,new {name=$"Fixture {marker}",taxCode=tax});
            Assert.Equal(HttpStatusCode.Created,created.StatusCode);
            var company=(await created.Content.ReadFromJsonAsync<Company>())!;
            id=company.CompanyId;
            Assert.EndsWith($"/{id}",created.Headers.Location!.ToString());
            using var dup=await client.PostAsJsonAsync(path,new {name=$"Duplicate {marker}",taxCode=tax});
            Assert.Equal(HttpStatusCode.Conflict,dup.StatusCode);
            var page=(await client.GetFromJsonAsync<PageResult<Company>>($"{path}?keyword={marker}&status=Pending&sort=name&pageSize=1"))!;
            Assert.Equal(1,page.TotalItems);
            Assert.Equal(id,Assert.Single(page.Items).CompanyId);
            var excluded=(await client.GetFromJsonAsync<PageResult<Company>>($"{path}?keyword={marker}&status=Active"))!;
            Assert.Empty(excluded.Items);
            using var changed=await client.PutAsJsonAsync($"{path}/{id}",new {name=$"Updated {marker}",taxCode=tax});
            Assert.Equal(HttpStatusCode.OK,changed.StatusCode);
            Assert.Equal($"Updated {marker}",(await client.GetFromJsonAsync<Company>($"{path}/{id}"))!.Name);
            Assert.Equal(HttpStatusCode.NoContent,(await client.DeleteAsync($"{path}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"{path}/{id}")).StatusCode);
            await using var evidence=db.CreateCommand();
            evidence.CommandText="""
                SELECT COUNT(DISTINCT Action) FROM dbo.AuditLogs
                WHERE UserId=@Admin AND ObjectType='Company' AND ObjectId=CONVERT(varchar(20),@Id)
                AND Action IN ('Create','Update','SoftDelete') AND NewValue IS NOT NULL
                AND EXISTS(SELECT 1 FROM dbo.Companies WHERE CompanyId=@Id AND IsDeleted=1);
                """;
            evidence.Parameters.AddWithValue("@Admin",admin);
            evidence.Parameters.AddWithValue("@Id",id);
            Assert.Equal(3,(int)(await evidence.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var cleanup=db.CreateCommand();
            cleanup.CommandText="""
                IF EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@Admin AND Email=@Email)
                BEGIN
                    DELETE dbo.AuditLogs WHERE UserId=@Admin;
                    DELETE dbo.RefreshTokens WHERE UserId=@Admin;
                    DELETE dbo.Users WHERE UserId=@Admin;
                    DELETE dbo.Companies WHERE CompanyId=@Id AND TaxCode=@Tax;
                END;
                """;
            cleanup.Parameters.AddWithValue("@Admin",admin);
            cleanup.Parameters.AddWithValue("@Email",email);
            cleanup.Parameters.AddWithValue("@Tax",tax);
            cleanup.Parameters.AddWithValue("@Id",id);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}

