using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

public static class RedisDocumentation
{
    public static void AddRedisDocumentation(this IServiceCollection services, string redis, IConfiguration configuration)
    {
        var appName = configuration["ApplicationName"];
        var keys = configuration["SharedKeys"];
        ArgumentException.ThrowIfNullOrWhiteSpace(appName);
        ArgumentException.ThrowIfNullOrWhiteSpace(keys);

        services.AddDataProtection().SetApplicationName(appName)
            .PersistKeysToFileSystem(new DirectoryInfo(keys));
        services.AddStackExchangeRedisCache(options => options.Configuration = redis);
        services.AddSingleton<ISwaggerAuthorizationSessionStore>(sp =>
            new DistributedSwaggerAuthorizationSessionStore(sp.GetRequiredService<IDistributedCache>(),
                sp.GetRequiredService<IDataProtectionProvider>(), appName + ":tickets"));

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis));
        services.AddSingleton(sp =>
        {
            var connection = sp.GetRequiredService<IConnectionMultiplexer>();
            return new RedisInvalidationStream<SwaggerCacheInvalidation>(() => connection.GetDatabase(),
                appName + ":documents", sp.GetRequiredService<SwaggerCacheInvalidator>().Apply,
                sp.GetRequiredService<ISwaggerDocumentCache>().Clear,
                sp.GetRequiredService<ILogger<RedisInvalidationStream<SwaggerCacheInvalidation>>>());
        });
        services.AddHostedService(sp => sp.GetRequiredService<RedisInvalidationStream<SwaggerCacheInvalidation>>());
    }
}
