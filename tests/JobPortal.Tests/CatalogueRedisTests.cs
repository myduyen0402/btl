using JobPortal.Api;
using JobPortal.Application;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace JobPortal.Tests;

public sealed class IsolatedRedisFactAttribute : FactAttribute
{
    public IsolatedRedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("JOBPORTAL_TEST_REDIS")))
            Skip = "No explicitly isolated loopback Redis test endpoint configured.";
    }
}

public sealed class CatalogueRedisTests
{
    [IsolatedRedisFact]
    public async Task RealRedisStoresVersionedKeyThenEvictsAfterCommittedUpdate()
    {
        var endpoint = Environment.GetEnvironmentVariable("JOBPORTAL_TEST_REDIS")!;
        // Explicit local test port only; never accept arbitrary production connection strings.
        Assert.Matches(@"^(localhost|127\.0\.0\.1):[0-9]{4,5}$",endpoint);
        var config=ConfigurationOptions.Parse(endpoint);
        config.AbortOnConnectFail=true;config.ConnectTimeout=2000;config.AsyncTimeout=2000;
        var key="jobportal:test:catalogue:"+Guid.NewGuid().ToString("N");
        var unrelated=key+":unrelated";
        using var connection=await ConnectionMultiplexer.ConnectAsync(config);
        var db=connection.GetDatabase();
        using var redis = new RedisCache(Options.Create(new RedisCacheOptions{ConfigurationOptions=config}));
        var cache=new CatalogueCache(redis,NullLogger<CatalogueCache>.Instance,key);
        var catalogue=new VacanciesCatalogue([new(1,"IT")],[new(1,"C#")]);
        var calls=0;
        Task<VacanciesCatalogue> Load(CancellationToken _){calls++;return Task.FromResult(catalogue);}
        try
        {
            Assert.False(await db.KeyExistsAsync(key));
            await db.StringSetAsync(unrelated,"unchanged",TimeSpan.FromMinutes(2));
            Assert.Single((await cache.ReadAsync(Load,default)).Skills);
            Assert.True(await db.KeyExistsAsync(key));
            var ttl=await db.KeyTimeToLiveAsync(key);
            Assert.NotNull(ttl);Assert.InRange(ttl.Value.TotalSeconds,1,120);
            Assert.Single((await cache.ReadAsync(Load,default)).Skills);
            Assert.Equal(1,calls);
            var saved = await cache.MutateAsync(() =>
            {
                catalogue = new([new(1,"IT")],[new(1,"C#"),new(2,"CI/CD")]);
                return Task.FromResult(new WorkflowResult<CatalogueItem>(201,new(2,"CI/CD",true)));
            },r=>r.Status==201,default);
            Assert.Equal(201,saved.Status);
            Assert.False(await db.KeyExistsAsync(key));
            Assert.Equal("unchanged",(string?)await db.StringGetAsync(unrelated));
            Assert.Equal(2,(await cache.ReadAsync(Load,default)).Skills.Count);
            Assert.Equal(2,calls);
        }
        finally
        {
            await db.KeyDeleteAsync(key);await db.KeyDeleteAsync(unrelated);
        }
    }
}
