using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FileService.Web.Configuration;

public sealed class RedisHealthCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        await cache.GetAsync("fileservice:health", cancellationToken).WaitAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
