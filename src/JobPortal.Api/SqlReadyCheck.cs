using JobPortal.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace JobPortal.Api;

public sealed class SqlReadyCheck(SqlReadiness probe) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        try
        {
            await probe.CheckAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("SQL Server is unavailable or not initialized.");
        }
    }
}

