using System.Net.Http.Json;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>按宿主优先级排列的文档白名单。Consul 只能选择地址和端口，不能提供路径或凭据。</summary>
public sealed class SwaggerConsulService
{
    /// <summary>Consul 注册名，可以不同于聚合目录的服务 ID。</summary>
    public string ServiceName { get; }
    /// <summary>首个匹配健康实例的完整 URI 生效。</summary>
    public IReadOnlyList<Uri> DocumentUris { get; }

    public SwaggerConsulService(string serviceName, params Uri[] documentUris)
    {
        AggregationConfiguration.ValidateServiceId(serviceName);
        if (documentUris is not { Length: > 0 })
            throw new ArgumentException("Provide at least one allowed document URI.", nameof(documentUris));
        ServiceName = serviceName;
        DocumentUris = Array.AsReadOnly(documentUris.Select(uri => AggregationConfiguration.ValidateDocumentUri(serviceName, uri)).ToArray());
    }
}

/// <summary>宿主主动触发的 Consul Health API 发现，不接收浏览器提供的地址。</summary>
public static class SwaggerConsulDiscovery
{
    /// <summary>
    /// 查询全部服务后按查询前的目录版本一次发布。未匹配、查询失败或版本冲突都保留现有配置。
    /// 宿主提供专用的 Consul 客户端（禁用重定向和 Cookie），并在 configure 中设置文档请求头及预算。
    /// </summary>
    public static async Task<SwaggerAggregationCatalogSnapshot> UpdateFromConsulAsync(this SwaggerAggregationCatalog catalog,
        HttpClient consul, IReadOnlyDictionary<string, SwaggerConsulService> services,
        Action<SwaggerAggregationOptions>? configure = null, Action<SwaggerMergeOptions>? configureMerge = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(consul);
        ArgumentNullException.ThrowIfNull(services);
        if (consul.BaseAddress is not { Scheme: "http" or "https", UserInfo: "", Query: "", Fragment: "" } address ||
            !address.AbsolutePath.EndsWith('/'))
            throw new ArgumentException("Consul requires an HTTP(S) base address ending in a slash.", nameof(consul));
        if (services.Count is < 1 or > 32)
            throw new ArgumentException("Discovery requires between 1 and 32 services.", nameof(services));
        var revision = catalog.Current.Revision;
        var rules = services.ToArray();
        foreach (var (id, _) in rules) AggregationConfiguration.ValidateServiceId(id);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(consul.Timeout);
        var selected = new Dictionary<string, Uri>(StringComparer.Ordinal);
        foreach (var (id, rule) in rules)
            selected.Add(id, await DiscoverAsync(consul, rule, deadline.Token).ConfigureAwait(false));

        deadline.Token.ThrowIfCancellationRequested();
        return catalog.Publish(options =>
        {
            foreach (var (id, uri) in selected)
                options.Services.Add(id, new SwaggerAggregationService { DocumentUri = uri });
            configure?.Invoke(options);
        }, configureMerge, revision, deadline.Token);
    }

    private static async Task<Uri> DiscoverAsync(HttpClient client, SwaggerConsulService rule, CancellationToken token)
    {
        using var response = await client.GetAsync($"v1/health/service/{rule.ServiceName}?passing=true",
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Headers.TryGetValues("X-Consul-Results-Filtered-By-ACLs", out var values)
            && values.Contains("true", StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Consul returned an ACL-filtered service list.");

#if NET9_0_OR_GREATER
        await response.Content.LoadIntoBufferAsync(1024 * 1024, token).ConfigureAwait(false);
        var entries = await response.Content.ReadFromJsonAsync<Entry[]>(token).ConfigureAwait(false);
#else
        // .NET 8 的 LoadIntoBufferAsync 不支持取消，复用文档读取的流量上限和取消逻辑。
        var bytes = await SwaggerDocumentAggregator.ReadBoundedAsync(response.Content, 1024 * 1024, token).ConfigureAwait(false)
            ?? throw new HttpRequestException("Consul response exceeds 1 MiB.");
        using var buffered = new ByteArrayContent(bytes);
        buffered.Headers.ContentType = response.Content.Headers.ContentType;
        var entries = await buffered.ReadFromJsonAsync<Entry[]>(token).ConfigureAwait(false);
#endif
        var healthy = new HashSet<(string Host, int Port)>();
        foreach (var entry in entries ?? [])
        {
            if (entry?.Service is not { } service || service.Service != rule.ServiceName ||
                entry.Checks?.Any(check => check?.Status != "passing") == true) continue;
            var host = string.IsNullOrEmpty(service.Address) ? entry.Node?.Address : service.Address;
            if (!string.IsNullOrEmpty(host)) healthy.Add((host.ToLowerInvariant(), service.Port));
        }

        return rule.DocumentUris.FirstOrDefault(uri => healthy.Contains((uri.IdnHost.ToLowerInvariant(), uri.Port)))
            ?? throw new InvalidOperationException($"No allowed healthy instance for '{rule.ServiceName}'.");
    }

    private sealed record Entry(Registration? Service, Node? Node, Check[]? Checks);
    private sealed record Registration(string Service, string? Address, int Port);
    private sealed record Node(string? Address);
    private sealed record Check(string Status);
}
