using System.Net;
using System.Net.Http.Json;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace JobPortal.Tests;

public sealed class JobDetailContractTests
{
    [Fact]
    public async Task AnonymousDetailHasPublicFieldsAndNoClientControlledIdentity()
    {
        var fake = new RecordingDetails();
        using var host = Host(fake);
        using var client = host.CreateClient();
        using var response = await client.GetAsync("/api/jobs/12?isAdmin=true&companyId=42&candidateUserId=8");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Equal(new JobDetailViewer(false,null,null),fake.Viewer);
        Assert.Equal(12,fake.Id);
        Assert.Contains("no-store",response.Headers.CacheControl!.ToString());
        var detail = await response.Content.ReadFromJsonAsync<PublicJobDetail>();
        Assert.Equal("Fictional role",detail!.Title);
        Assert.Equal("C#",Assert.Single(detail.Skills).Name);
        Assert.False(detail.AlreadyApplied);
    }

    [Fact]
    public async Task UnavailableDetailsReturn404()
    {
        var fake = new RecordingDetails();
        using var host = Host(fake);
        using var client = host.CreateClient();
        using var response = await client.GetAsync("/api/jobs/99");
        Assert.Equal(HttpStatusCode.NotFound,response.StatusCode);
        using var invalid = await client.GetAsync("/api/jobs/0");
        Assert.Equal(HttpStatusCode.NotFound,invalid.StatusCode);
        Assert.Equal(99,fake.Id);
    }

    private static WebApplicationFactory<Program> Host(RecordingDetails fake) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => {
            host.UseEnvironment("Development");
            host.ConfigureServices(services => {
                services.RemoveAll<IPublicJobDetails>();
                services.AddSingleton<IPublicJobDetails>(fake);
            });
        });

    private sealed class RecordingDetails : IPublicJobDetails
    {
        public int Id { get; private set; }
        public JobDetailViewer? Viewer { get; private set; }
        public Task<PublicJobDetail?> FindAsync(int id,DateOnly today,JobDetailViewer viewer,CancellationToken ct)
        {
            Id=id; Viewer=viewer;
            return Task.FromResult<PublicJobDetail?>(id==12 ? new PublicJobDetail {
                JobId=id, Title="Fictional role", CompanyName="Example Co",
                Skills=[new PublicJobSkill { SkillId=4,Name="C#",IsRequired=true }]
            } : null);
        }
    }
}
