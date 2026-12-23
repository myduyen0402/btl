using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using JobPortal.Api;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace JobPortal.Tests;

public sealed class AccountTests
{
    private static readonly string Password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
    private static readonly string OtherPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
    private static readonly string[] Routes = ["approve-jobs", "manage-company-jobs", "submit-applications"];

    [Fact]
    public async Task PublicRegistrationNeverAssignsPrivilegedRoleAndDuplicateIsRejected()
    {
        using var host = Host(out var store);
        using var client = host.CreateClient();
        var form = new { fullName = "Test Candidate", email = "HELLO@example.test", password = Password };
        using var forbidden = await client.PostAsJsonAsync("/api/auth/register", new { form.fullName, form.email, form.password, role = "Admin" });
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
        using var registered = await client.PostAsJsonAsync("/api/auth/register", form);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        Assert.Equal("Candidate", (await registered.Content.ReadFromJsonAsync<AccountView>())!.Role);
        Assert.Null(store.Users.Single().Value.CompanyId);
        Assert.NotEqual(Password, store.Users.Single().Value.PasswordHash);
        using var duplicate = await client.PostAsJsonAsync("/api/auth/register", new { form.fullName, email = "hello@example.test", form.password });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var weak = await client.PostAsJsonAsync("/api/auth/register", new { form.fullName, email = "another@example.test", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
    }

    [Theory]
    [InlineData("Admin", 0, null)]
    [InlineData("Recruiter", 1, 42)]
    [InlineData("Candidate", 2, null)]
    public async Task RolePermitsOnlyItsOwnAction(string role, int expected, int? companyId)
    {
        using var host = Host(out var store);
        store.Seed(role, companyId);
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        var token = await SignIn(client);
        Assert.Equal(role, token.Account.Role);
        Assert.Equal(900, token.ExpiresIn);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var me = await client.GetFromJsonAsync<AccountView>("/api/auth/me");
        Assert.Equal((role, companyId), (me!.Role, me.CompanyId));
        for (var i = 0; i < Routes.Length; i++)
            Assert.Equal(i == expected ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden,
                (await client.GetAsync("/api/auth/permissions/" + Routes[i])).StatusCode);
    }

    [Fact]
    public async Task LockedAccountAndUnknownEmailShareGenericLoginError()
    {
        using var host = Host(out var store);
        store.Seed("Candidate");
        using var client = host.CreateClient();
        using var unknown = await client.PostAsJsonAsync("/api/auth/login", new { email = "notfound@example.test", password = OtherPassword });
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsJsonAsync("/api/auth/login", new { email = "demo@example.test", password = OtherPassword });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }
        using var locked = await client.PostAsJsonAsync("/api/auth/login", new { email = "demo@example.test", password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString(),
            (await locked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task TokenFailsAfterCompanyChangesAndMalformedTokenIsRejected()
    {
        using var host = Host(out var store);
        store.Seed("Recruiter", 42);
        using var client = host.CreateClient();
        var token = await SignIn(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        store.Users[1] = store.Users[1] with { CompanyId = 43 };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task SwaggerAdvertisesBearerOnlyOnProtectedRoutes()
    {
        using var host = Host(out _);
        using var client = host.CreateClient();
        var spec = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        Assert.Equal("bearer", spec.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer").GetProperty("scheme").GetString());
        var paths = spec.GetProperty("paths");
        Assert.False(paths.GetProperty("/api/auth/login").GetProperty("post").TryGetProperty("security", out _));
        Assert.True(paths.GetProperty("/api/auth/me").GetProperty("get").GetProperty("security")[0].TryGetProperty("Bearer", out _));
    }

    private static async Task<AccessToken> SignIn(HttpClient client)
    {
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = "demo@example.test", password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(login.Headers.CacheControl?.NoStore);
        return (await login.Content.ReadFromJsonAsync<AccessToken>())!;
    }

    private static WebApplicationFactory<Program> Host(out MemoryStore store)
    {
        var repo = new MemoryStore();
        store = repo;
        return new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.ConfigureServices(services =>
            {
                services.RemoveAll<IAccountStore>();
                services.AddSingleton<IAccountStore>(repo);
                services.RemoveAll<IRefreshStore>();
                services.AddSingleton<IRefreshStore, FakeRefreshStore>();
            });
        });
    }

    private sealed class FakeRefreshStore : IRefreshStore
    {
        public Task<bool> CreateAsync(Account account, string hash, DateTime expiresAt, CancellationToken ct) => Task.FromResult(true);
        public Task<RefreshGrant?> RotateAsync(string previousHash, string replacementHash, CancellationToken ct) => Task.FromResult<RefreshGrant?>(null);
        public Task RevokeAsync(string hash, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class MemoryStore : IAccountStore
    {
        public Dictionary<int, Account> Users { get; } = new();
        private int failures;
        public void Seed(string role, int? companyId = null) => Users[1] =
            new(1, "Demo", "demo@example.test", new AccountPasswords().Hash(Password), role, "Active", companyId, null);
        public Task<Account?> FindByEmailAsync(string email, CancellationToken ct)
            => Task.FromResult(Users.Values.FirstOrDefault(x => x.Email == email));
        public Task<Account?> FindByIdAsync(int id, CancellationToken ct) => Task.FromResult(Users.GetValueOrDefault(id));
        public Task<Account?> CreateCandidateAsync(string name, string email, string passwordHash, CancellationToken ct)
        {
            if (Users.Values.Any(x => x.Email == email)) return Task.FromResult<Account?>(null);
            var account = new Account(Users.Count + 1, name, email, passwordHash, "Candidate", "Active", null, null);
            Users.Add(account.UserId, account);
            return Task.FromResult<Account?>(account);
        }

        public Task<Account?> CreateRecruiterAsync(string name, string email, string passwordHash,
            string companyName, string taxCode, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> IsCompanyActiveAsync(int companyId, CancellationToken ct) => Task.FromResult(true);

        public Task RecordFailureAsync(Account account, CancellationToken ct)
        {
            if (++failures == 5) Users[account.UserId] = account with { LockedUntil = DateTime.UtcNow.AddMinutes(15) };
            return Task.CompletedTask;
        }

        public Task<bool> RecordSuccessAsync(Account account, string passwordHash, CancellationToken ct)
        {
            failures = 0;
            Users[account.UserId] = account with { PasswordHash = passwordHash };
            return Task.FromResult(true);
        }
    }
}





