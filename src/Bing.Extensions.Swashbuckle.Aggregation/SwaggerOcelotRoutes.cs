using System.Text.Json;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>只导入可以用固定前缀替换表示的 Ocelot 路由；不从网关配置读取文档地址或凭据。</summary>
public static class SwaggerOcelotRoutes
{
    private static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web);

    /// <summary>从根对象的 Routes 数组批量导入。以 SwaggerKey（未指定时为 ServiceName）作为服务 ID 和命名空间。</summary>
    public static void AddOcelotRoutes(this SwaggerMergeOptions options, JsonElement configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        var routes = configuration.Deserialize<Configuration>(WebOptions)?.Routes;
        if (routes is not { Length: > 0 } || routes.Length + options.Services.Count > 32)
            throw new ArgumentException("Expected Ocelot Routes within the 32 service limit.", nameof(configuration));

        var additions = new Dictionary<string, SwaggerMergeRoute>(StringComparer.Ordinal);
        foreach (var route in routes)
        {
            if (route == null || route.UpstreamHttpMethod is { Length: > 0 } || !string.IsNullOrEmpty(route.DownstreamHttpMethod) ||
                !string.IsNullOrEmpty(route.UpstreamHost) || route.UpstreamHeaderTemplates is { Count: > 0 } ||
                route.ChangeDownstreamPathTemplate is { Count: > 0 })
                throw new ArgumentException("Conditional routes and request transformations cannot be represented by a prefix mapping.");
            var id = route.SwaggerKey ?? route.ServiceName ?? "";
            AggregationConfiguration.ValidateServiceId(id);
            var (prefix, upstream) = Split(route.UpstreamPathTemplate);
            var (strip, downstream) = Split(route.DownstreamPathTemplate);
            if (upstream != downstream)
                throw new ArgumentException("Ocelot path templates must share their final placeholder.");
            if (options.Services.ContainsKey(id) || !additions.TryAdd(id,
                new SwaggerMergeRoute { Namespace = id, PathPrefix = prefix, StripPrefix = strip }))
                throw new ArgumentException("Only one Ocelot route per service is supported.");
        }
        foreach (var (id, rule) in additions) options.Services.Add(id, rule);
    }

    private static (string Prefix, string Placeholder) Split(string? template)
    {
        var offset = template?.LastIndexOf("/{", StringComparison.Ordinal) ?? -1;
        if (template == null || offset < 0 || !template.EndsWith('}') || offset + 3 >= template.Length)
            throw new ArgumentException("Expected a literal prefix and a final Ocelot catch-all placeholder.");
        var placeholder = template[(offset + 2)..^1];
        if (placeholder.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Invalid Ocelot catch-all placeholder.");
        var prefix = template[..offset];
        MergeConfiguration.ValidatePrefix(prefix);
        return (prefix, placeholder);
    }

    private sealed record Configuration(Route[]? Routes);
    private sealed record Route(string? ServiceName, string? SwaggerKey, string? UpstreamPathTemplate,
        string? DownstreamPathTemplate, string[]? UpstreamHttpMethod, string? DownstreamHttpMethod,
        string? UpstreamHost, Dictionary<string, JsonElement>? UpstreamHeaderTemplates,
        Dictionary<string, JsonElement>? ChangeDownstreamPathTemplate);
}
