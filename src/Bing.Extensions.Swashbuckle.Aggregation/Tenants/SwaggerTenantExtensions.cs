using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Aggregation;

public static class SwaggerTenantExtensions
{
    /// <summary>宿主另行注册 scoped 解析器和文档源；不复用静态服务聚合缓存。</summary>
    public static IServiceCollection AddSwaggerTenantDocuments(this IServiceCollection services, Action<SwaggerTenantDocumentOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services); ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(d => d.ServiceType == typeof(TenantConfiguration))) throw new InvalidOperationException("Register tenant documents once.");
        var options = new SwaggerTenantDocumentOptions(); configure(options);
        var configuration = new TenantConfiguration(options);
        services.AddSingleton(configuration);
        services.AddSingleton(provider => new SwaggerTenantDocumentStore(configuration, provider.GetRequiredService<IServiceScopeFactory>(), provider.GetService<TimeProvider>()));
        services.AddSingleton(provider => new SwaggerTenantCacheInvalidator(provider.GetRequiredService<SwaggerTenantDocumentStore>()));
        return services;
    }

    /// <summary>固定策略授权后解析租户，再访问隔离快照；禁止共享代理缓存和 304 绕过授权。</summary>
    public static RouteHandlerBuilder MapSwaggerTenantDocuments(this IEndpointRouteBuilder endpoints, string authorizationPolicy,
        string pattern = "/swagger/tenant/{documentName}")
    {
        ArgumentNullException.ThrowIfNull(endpoints); ArgumentException.ThrowIfNullOrWhiteSpace(authorizationPolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var route = RoutePatternFactory.Parse(pattern);
        if (route.Parameters.Count != 1 || route.Parameters[0].Name != "documentName" || route.Parameters[0].IsCatchAll ||
            route.Parameters[0].IsOptional || route.Parameters[0].Default != null || route.Parameters[0].ParameterPolicies.Count != 0)
            throw new ArgumentException("Tenant route requires exactly one plain {documentName} parameter.", nameof(pattern));
        return endpoints.MapGet(pattern, async (string documentName, HttpContext context, ISwaggerTenantContextResolver resolver, SwaggerTenantDocumentStore store) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.Vary = "Authorization, Cookie";
            // 即使宿主策略本身没有 RequireAuthenticatedUser，也不能读取匿名租户文档。
            if (!context.User.Identities.Any(identity => identity.IsAuthenticated)) return Results.Unauthorized();
            var tenant = await resolver.ResolveAsync(context, context.RequestAborted).ConfigureAwait(false);
            if (tenant == null) return Results.Forbid();
            try
            {
                var document = await store.GetDocumentAsync(tenant, documentName, context.RequestAborted).ConfigureAwait(false);
                return Results.Bytes(document.GetContent(), document.ContentType);
            }
            catch (SwaggerTenantDocumentException error)
            {
                var status = error.Failure switch
                {
                    SwaggerTenantDocumentFailure.UnknownDocument => 404,
                    SwaggerTenantDocumentFailure.TooLarge => 413,
                    SwaggerTenantDocumentFailure.RevokedDuringBuild => 403,
                    SwaggerTenantDocumentFailure.Timeout => 504,
                    _ => 503
                };
                return Results.Problem(statusCode: status, title: "Tenant document unavailable.",
                    extensions: new Dictionary<string, object?> { ["code"] = error.Failure.ToString() });
            }
        }).RequireAuthorization(authorizationPolicy).ExcludeFromDescription();
    }
}
