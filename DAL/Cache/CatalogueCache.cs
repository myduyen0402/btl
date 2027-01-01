using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JobPortal.Model;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JobPortal.DAL;

public sealed class CatalogueCache
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(2);
    private readonly IDistributedCache? cache;
    private readonly ILogger<CatalogueCache> logger;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string key;
    private DateTimeOffset bypassUntil;

    public CatalogueCache(IDistributedCache? cache, ILogger<CatalogueCache> logger, string key)
    {
        this.cache = cache; this.logger = logger; this.key = key;
    }

    public async Task<VacanciesCatalogue> ReadAsync(Func<CancellationToken, Task<VacanciesCatalogue>> load, CancellationToken ct)
    {
        if (cache is null) return await load(ct);
        await gate.WaitAsync(ct);
        try
        {
            if (DateTimeOffset.UtcNow < bypassUntil) return await load(ct);
            try
            {
                var data = await cache.GetStringAsync(key, ct);
                if (data is not null && JsonSerializer.Deserialize<VacanciesCatalogue>(data, JsonOptions) is { } value &&
                    value.Categories is not null && value.Skills is not null)
                {
                    logger.LogInformation("Catalogue cache hit.");
                    return value;
                }
                logger.LogInformation("Catalogue cache miss.");
            }
            catch (Exception ex) when (CacheFailure(ex, ct))
            {
                logger.LogWarning("Catalogue cache read unavailable ({ErrorType}); using SQL.", ex.GetType().Name);
                return await load(ct);
            }
            var fresh = await load(ct);
            try
            {
                await cache.SetStringAsync(key, JsonSerializer.Serialize(fresh, JsonOptions),
                    new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Ttl }, ct);
            }
            catch (Exception ex) when (CacheFailure(ex, ct))
            { logger.LogWarning("Catalogue cache fill unavailable ({ErrorType}); returning SQL.", ex.GetType().Name); }
            return fresh;
        }
        finally { gate.Release(); }
    }

    public async Task<WorkflowResult<T>> MutateAsync<T>(Func<Task<WorkflowResult<T>>> mutate,
        Func<WorkflowResult<T>, bool> changed, CancellationToken ct)
    {
        if (cache is null) return await mutate();
        await gate.WaitAsync(ct);
        try
        {
            var result = await mutate();
            if (!changed(result)) return result;
            // SQL commit already happened. A cache failure must not turn a committed write into a failed response.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await cache.RemoveAsync(key, timeout.Token);
                bypassUntil = default;
                logger.LogInformation("Catalogue cache invalidated after commit.");
            }
            catch (Exception ex) when (CacheFailure(ex, CancellationToken.None))
            {
                bypassUntil = DateTimeOffset.UtcNow + Ttl;
                logger.LogWarning("Catalogue cache invalidation unavailable ({ErrorType}); bypassing local cache until TTL expires.", ex.GetType().Name);
            }
            return result;
        }
        finally { gate.Release(); }
    }

    private static bool CacheFailure(Exception ex, CancellationToken ct)
        => !ct.IsCancellationRequested && ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    public static string Key(string sql, string? scope)
    {
        var connection = new SqlConnectionStringBuilder(sql);
        var db = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{connection.DataSource.ToUpperInvariant()}|{connection.InitialCatalog.ToUpperInvariant()}|{scope ?? "default"}")))[..24];
        return $"jobportal:catalogue:v1:{db}";
    }
}
