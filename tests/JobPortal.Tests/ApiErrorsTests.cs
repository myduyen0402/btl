using System.Net;
using System.Text.Json;
using JobPortal.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace JobPortal.Tests;

public sealed class ApiErrorsTests
{
    [Fact]
    public async Task UnhandledErrorReturnsSafeProblemDetails()
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IPublicJobRepository>();
                s.AddSingleton<IPublicJobRepository, BrokenRepository>();
            });
        });
        using var client = host.CreateClient();
        using var response = await client.GetAsync("/api/jobs");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Internal test marker", raw);
        Assert.DoesNotContain("stackTrace", raw, StringComparison.OrdinalIgnoreCase);
        using var problem = JsonDocument.Parse(raw);
        Assert.Equal(500, problem.RootElement.GetProperty("status").GetInt32());
    }

    private sealed class BrokenRepository : IPublicJobRepository
    {
        public Task<JobPage> SearchAsync(JobSearch filter, DateOnly today, CancellationToken ct)
            => throw new InvalidOperationException("Internal test marker");
    }
}

