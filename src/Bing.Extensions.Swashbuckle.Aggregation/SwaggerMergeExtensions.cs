using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Aggregation;

public static class SwaggerMergeExtensions
{
    /// <summary>在固定白名单注册后启用合并。注册时冻结规则，不从请求读取 URI 或映射。</summary>
    public static IServiceCollection AddSwaggerDocumentMerge(this IServiceCollection services, Action<SwaggerMergeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(d => d.ServiceType == typeof(MergeConfiguration))) throw new InvalidOperationException("Register merge once.");
        var aggregation = services.LastOrDefault(d => d.ServiceType == typeof(AggregationConfiguration))?.ImplementationInstance as AggregationConfiguration ??
            throw new InvalidOperationException("Register fixed Swagger document aggregation before merge.");
        var options = new SwaggerMergeOptions(); configure(options);
        services.AddSingleton(new MergeConfiguration(options, aggregation));
        services.AddSingleton<ISwaggerDocumentMerger, SwaggerDocumentMerger>();
        return services;
    }

    /// <summary>授权后合并固定服务，不返回部分结果；本入口不使用客户端条件缓存。</summary>
    public static RouteHandlerBuilder MapSwaggerDocumentMerge(this IEndpointRouteBuilder endpoints, string authorizationPolicy,
        string pattern = "/swagger/merged.json")
    {
        ArgumentNullException.ThrowIfNull(endpoints); ArgumentException.ThrowIfNullOrWhiteSpace(authorizationPolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        if (RoutePatternFactory.Parse(pattern).Parameters.Count != 0) throw new ArgumentException("Merge route must be literal.", nameof(pattern));
        return endpoints.MapGet(pattern, async (HttpContext context, ISwaggerDocumentMerger merger) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            try
            {
                var document = await merger.MergeAsync(context.RequestAborted).ConfigureAwait(false);
                return Results.Bytes(document.GetContent(), document.ContentType);
            }
            catch (SwaggerDocumentMergeException)
            { return Results.Problem(statusCode: 502, title: "Swagger merge unavailable.", extensions: new Dictionary<string, object?> { ["code"] = "MergeInvalid" }); }
            catch (SwaggerDocumentAggregationException error)
            {
                var status = error.Failure switch
                {
                    SwaggerAggregationFailure.Timeout => 504,
                    SwaggerAggregationFailure.ConfigurationChanged or SwaggerAggregationFailure.MergeDisabled or SwaggerAggregationFailure.Busy => 503,
                    _ => 502
                };
                return Results.Problem(statusCode: status, title: "Swagger merge unavailable.", extensions: new Dictionary<string, object?> { ["code"] = error.Failure.ToString() });
            }
        }).RequireAuthorization(authorizationPolicy).ExcludeFromDescription();
    }
}
