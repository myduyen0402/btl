using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using JobPortal.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Xunit;

namespace JobPortal.Tests;

public sealed class IsolatedSqlFactAttribute : FactAttribute
{
    public IsolatedSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")))
            Skip = "No isolated JobPortalDb_DotTest_* SQL database configured.";
    }
}

public sealed class AccountSqlTests
{
    [IsolatedSqlFact]
    public async Task AuthUsesRealSqlForRegistrationRolesAndLockout()
    {
        var configured = Environment.GetEnvironmentVariable("JOBPORTAL_TEST_SQL")!;
        var target = new SqlConnectionStringBuilder(configured);
        Assert.StartsWith("JobPortalDb_DotTest_", target.InitialCatalog, StringComparison.OrdinalIgnoreCase);

        var id = Guid.NewGuid().ToString("N");
        var admin = $"jwt.{id}.admin@example.test";
        var recruiter = $"jwt.{id}.recruiter@example.test";
        var candidate = $"jwt.{id}.candidate@example.test";
        var pending = $"jwt.{id}.pending@example.test";
        var duplicateCompany = $"jwt.{id}.duplicate@example.test";
        var taxCode = "99" + RandomNumberGenerator.GetInt32(0, 100000000).ToString("D8");
        var password = "A4" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var badPassword = "A4" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var hash = new AccountPasswords().Hash(password);

        await using var db = new SqlConnection(configured);
        await db.OpenAsync();
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:JobPortal", configured);
        });
        using var client = host.CreateClient();

        try
        {
            await using (var insert = db.CreateCommand())
            {
                insert.CommandText = """
                    IF NOT EXISTS (SELECT 1 FROM dbo.Companies WHERE ApprovalStatus = 'Active' AND IsDeleted = 0)
                        THROW 50000, 'An active sample company is required in the isolated test DB.', 1;
                    INSERT dbo.Users(FullName, Email, PasswordHash, Role, CompanyId)
                    VALUES ('Auth fixture admin', @Admin, @Hash, 'Admin', NULL),
                           ('Auth fixture recruiter', @Recruiter, @Hash, 'Recruiter',
                            (SELECT TOP (1) CompanyId FROM dbo.Companies WHERE ApprovalStatus = 'Active' AND IsDeleted = 0 ORDER BY CompanyId));
                    """;
                insert.Parameters.AddWithValue("@Admin", admin);
                insert.Parameters.AddWithValue("@Recruiter", recruiter);
                insert.Parameters.AddWithValue("@Hash", hash);
                Assert.Equal(2, await insert.ExecuteNonQueryAsync());
            }

            using var registered = await client.PostAsJsonAsync("/api/auth/register",
                new { fullName = "Auth fixture candidate", email = candidate, password });
            Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
            using var duplicate = await client.PostAsJsonAsync("/api/auth/register",
                new { fullName = "Auth duplicate", email = candidate.ToUpperInvariant(), password });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

            await using (var profileCheck = db.CreateCommand())
            {
                profileCheck.CommandText = "SELECT COUNT(*) FROM dbo.Applicants a JOIN dbo.Users u ON a.UserId=u.UserId WHERE u.Email=@Email;";
                profileCheck.Parameters.AddWithValue("@Email", candidate);
                Assert.Equal(1, (int)(await profileCheck.ExecuteScalarAsync())!);
            }

            using var added = await client.PostAsJsonAsync("/api/auth/register",
                new { fullName = "Pending Recruiter", email = pending, password, role = "Recruiter", companyName = "Fictional auth test company", taxCode });
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            using var notJoined = await client.PostAsJsonAsync("/api/auth/register",
                new { fullName = "Second Recruiter", email = duplicateCompany, password, role = "Recruiter", companyName = "Duplicate company", taxCode });
            Assert.Equal(HttpStatusCode.Conflict, notJoined.StatusCode);
            using var pendingLogin = await client.PostAsJsonAsync("/api/auth/login", new { email = pending, password });
            Assert.Equal(HttpStatusCode.OK, pendingLogin.StatusCode);
            var pendingToken = (await pendingLogin.Content.ReadFromJsonAsync<AccessToken>())!;
            using (var pendingAction = new HttpRequestMessage(HttpMethod.Get, "/api/auth/permissions/manage-company-jobs"))
            {
                pendingAction.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pendingToken.Token);
                using var refused = await client.SendAsync(pendingAction);
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            }
            await using (var pendingCheck = db.CreateCommand())
            {
                pendingCheck.CommandText = """
                    SELECT COUNT(*) FROM dbo.Companies c JOIN dbo.Users u ON c.CompanyId=u.CompanyId
                    WHERE c.ApprovalStatus='Pending' AND c.TaxCode=@Tax AND u.Role='Recruiter' AND u.Email=@Pending;
                    """;
                pendingCheck.Parameters.AddWithValue("@Tax", taxCode);
                pendingCheck.Parameters.AddWithValue("@Pending", pending);
                Assert.Equal(1, (int)(await pendingCheck.ExecuteScalarAsync())!);
            }

            foreach (var (email, route) in new[] { (admin, "approve-jobs"), (recruiter, "manage-company-jobs"), (candidate, "submit-applications") })
            {
                using var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                var token = (await login.Content.ReadFromJsonAsync<AccessToken>())!;
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/permissions/" + route);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
                using var access = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.NoContent, access.StatusCode);
            }

            async Task<AccessToken> NewSession()
            {
                using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = candidate, password });
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                return (await login.Content.ReadFromJsonAsync<AccessToken>())!;
            }
            var first = await NewSession();
            Assert.Equal(43, first.RefreshToken!.Length);
            using var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { first.RefreshToken });
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            var rotated = (await refresh.Content.ReadFromJsonAsync<AccessToken>())!;
            Assert.NotEqual(first.RefreshToken, rotated.RefreshToken);
            Assert.Equal(first.RefreshExpiresAt, rotated.RefreshExpiresAt);
            using var replay = await client.PostAsJsonAsync("/api/auth/refresh", new { first.RefreshToken });
            Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
            using var invalidated = await client.PostAsJsonAsync("/api/auth/refresh", new { rotated.RefreshToken });
            Assert.Equal(HttpStatusCode.Unauthorized, invalidated.StatusCode);
            var fresh = await NewSession();
            using var logout = await client.PostAsJsonAsync("/api/auth/logout", new { fresh.RefreshToken });
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            using var afterLogout = await client.PostAsJsonAsync("/api/auth/refresh", new { fresh.RefreshToken });
            Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);

            for (var i = 0; i < 5; i++)
            {
                using var invalid = await client.PostAsJsonAsync("/api/auth/login", new { email = candidate, password = badPassword });
                Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
            }
            using var locked = await client.PostAsJsonAsync("/api/auth/login", new { email = candidate, password });
            Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
            await using var lockCheck = db.CreateCommand();
            lockCheck.CommandText = """
                SELECT COUNT(*) FROM dbo.Users WHERE Email = @Candidate AND FailedLoginCount = 5
                    AND LockedUntil > SYSUTCDATETIME();
                """;
            lockCheck.Parameters.AddWithValue("@Candidate", candidate);
            Assert.Equal(1, (int)(await lockCheck.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var cleanup = db.CreateCommand();
            cleanup.CommandText = "DELETE dbo.Applicants WHERE UserId IN (SELECT UserId FROM dbo.Users WHERE Email IN (@Admin, @Recruiter, @Candidate, @Pending)); DELETE dbo.RefreshTokens WHERE UserId IN (SELECT UserId FROM dbo.Users WHERE Email IN (@Admin, @Recruiter, @Candidate, @Pending)); DELETE dbo.Users WHERE Email IN (@Admin, @Recruiter, @Candidate, @Pending); DELETE dbo.Companies WHERE CompanyId=@NewCompany AND TaxCode=@Tax AND Name='Fictional auth test company';";
            cleanup.CommandText = "DECLARE @NewCompany int=(SELECT CompanyId FROM dbo.Users WHERE Email=@Pending); " + cleanup.CommandText;
            cleanup.Parameters.AddWithValue("@Pending", pending);
            cleanup.Parameters.AddWithValue("@Tax", taxCode);
            cleanup.Parameters.AddWithValue("@Admin", admin);
            cleanup.Parameters.AddWithValue("@Recruiter", recruiter);
            cleanup.Parameters.AddWithValue("@Candidate", candidate);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}











