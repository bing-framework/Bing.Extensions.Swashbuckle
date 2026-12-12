using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>可选远程文档服务和必须指定宿主授权策略的 HTTP 入口。</summary>
public static class SwaggerAggregationExtensions
{
    /// <summary>注册固定服务白名单；本调用和服务解析均不会发起网络请求。</summary>
    public static IServiceCollection AddSwaggerDocumentAggregation(this IServiceCollection services, Action<SwaggerAggregationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(descriptor => descriptor.ServiceType == typeof(AggregationConfiguration) || descriptor.ServiceType == typeof(SwaggerAggregationCatalog)))
            throw new InvalidOperationException("Register Swagger document aggregation once per application.");
        var options = new SwaggerAggregationOptions();
        configure(options);
        var configuration = new AggregationConfiguration(options);
        services.AddSingleton(configuration);
        services.AddSingleton<ISwaggerDocumentAggregator>(provider => new SwaggerDocumentAggregator(configuration,
            new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            }) { Timeout = Timeout.InfiniteTimeSpan }, provider.GetService<TimeProvider>()));
        return services;
    }

    /// <summary>映射独立文档入口；必须提供非空宿主授权策略。</summary>
    public static RouteHandlerBuilder MapSwaggerDocumentAggregation(this IEndpointRouteBuilder endpoints, string authorizationPolicy,
        string pattern = "/swagger/aggregation/{serviceId}")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationPolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        RoutePattern route;
        try { route = RoutePatternFactory.Parse(pattern); }
        catch (RoutePatternException error) { throw new ArgumentException("Aggregation route pattern is invalid.", nameof(pattern), error); }
        if (route.Parameters.Count != 1 || route.Parameters[0].Name != "serviceId" || route.Parameters[0].IsCatchAll ||
            route.Parameters[0].IsOptional || route.Parameters[0].Default != null || route.Parameters[0].ParameterPolicies.Count != 0)
            throw new ArgumentException("Aggregation route must contain exactly one plain {serviceId} parameter.", nameof(pattern));

        return endpoints.MapGet(pattern, async (string serviceId, HttpContext context, ISwaggerDocumentAggregator aggregator) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            try
            {
                var document = await aggregator.GetDocumentAsync(serviceId, context.RequestAborted).ConfigureAwait(false);
                return Results.Bytes(document.GetContent(), document.ContentType);
            }
            catch (SwaggerDocumentAggregationException error)
            {
                var status = error.Failure switch
                {
                    SwaggerAggregationFailure.UnknownService => StatusCodes.Status404NotFound,
                    SwaggerAggregationFailure.Timeout => StatusCodes.Status504GatewayTimeout,
                    SwaggerAggregationFailure.ResponseTooLarge => StatusCodes.Status413PayloadTooLarge,
                    SwaggerAggregationFailure.ConfigurationChanged or SwaggerAggregationFailure.MergeDisabled or SwaggerAggregationFailure.Busy => StatusCodes.Status503ServiceUnavailable,
                    _ => StatusCodes.Status502BadGateway
                };
                return Results.Problem(statusCode: status, title: "Swagger document unavailable.",
                    extensions: new Dictionary<string, object?> { ["code"] = error.Failure.ToString() });
            }
        }).RequireAuthorization(authorizationPolicy).ExcludeFromDescription();
    }
}
