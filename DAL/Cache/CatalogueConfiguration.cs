using JobPortal.Model;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JobPortal.DAL;

public static class CatalogueConfiguration
{
    public static void Register(IServiceCollection services, IConfiguration configuration, string sql)
    {
        services.AddScoped<ICatalogueStore>(_ => new DapperCatalogueStore(sql));
        var redis = configuration.GetConnectionString("Redis");
        var key = CatalogueCache.Key(sql, configuration["Catalogue:CacheScope"]);
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                var config = ConfigurationOptions.Parse(redis);
                config.AbortOnConnectFail = false;
                config.ConnectTimeout = 1000;
                config.ConnectRetry = 1;
                config.AsyncTimeout = 1000;
                config.SyncTimeout = 1000;
                options.ConfigurationOptions = config;
            });
        }
        // With no Redis configured this deliberately remains SQL-only.
        services.AddSingleton(sp => new CatalogueCache(
            sp.GetService<IDistributedCache>(), sp.GetRequiredService<ILogger<CatalogueCache>>(), key));
    }
}
