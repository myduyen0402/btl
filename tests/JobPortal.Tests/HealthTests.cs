using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace JobPortal.Tests;

public sealed class HealthTests
{
    [Fact]
    public async Task LiveIsIndependentOfDatabaseAndReadyReturns503()
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:JobPortal", "Server=127.0.0.1,1;Database=NotUsed;Integrated Security=True;Connect Timeout=1;");
        });
        using var client = host.CreateClient();
        var correlation=Guid.NewGuid().ToString("D");
        client.DefaultRequestHeaders.Add("X-Correlation-ID", correlation);
        using var live=await client.GetAsync("/health/live");
        using var ready=await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK,live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,ready.StatusCode);
        Assert.Equal(correlation, live.Headers.GetValues("X-Correlation-ID").Single());
    }

}

