using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>可选的宿主发现配置入口，与固定聚合注册互斥。</summary>
public static class SwaggerAggregationCatalogExtensions
{
    /// <summary>
    /// 注册可更新白名单与可选合并规则。宿主发现回调通过 SwaggerAggregationCatalog.Update 发布，
    /// 现有 MapSwaggerDocumentAggregation / MapSwaggerDocumentMerge 继续负责每次 HTTP 的策略授权。
    /// </summary>
    public static IServiceCollection AddReloadableSwaggerDocumentAggregation(this IServiceCollection services,
        Action<SwaggerAggregationOptions> configure, Action<SwaggerMergeOptions>? configureMerge = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(d => d.ServiceType == typeof(AggregationConfiguration) || d.ServiceType == typeof(SwaggerAggregationCatalog)))
            throw new InvalidOperationException("Register fixed or reloadable Swagger aggregation once per application.");
        var options = new SwaggerAggregationOptions(); configure(options);
        var configuration = new AggregationConfiguration(options);
        if (configuration.Services.Count > 32) throw new ArgumentException("Reloadable aggregation supports at most 32 services per snapshot.");
        MergeConfiguration? merge = null;
        if (configureMerge != null)
        {
            var rules = new SwaggerMergeOptions(); configureMerge(rules);
            merge = new MergeConfiguration(rules, configuration);
        }
        services.AddSingleton(provider => new SwaggerAggregationCatalog(configuration, merge,
            new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            }) { Timeout = Timeout.InfiniteTimeSpan }, provider.GetService<TimeProvider>()));
        services.AddSingleton<ISwaggerDocumentAggregator>(provider => provider.GetRequiredService<SwaggerAggregationCatalog>());
        services.AddSingleton<ISwaggerDocumentMerger>(provider => provider.GetRequiredService<SwaggerAggregationCatalog>());
        return services;
    }
}
