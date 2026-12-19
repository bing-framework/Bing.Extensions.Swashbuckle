namespace Bing.Swashbuckle.Aggregation;

/// <summary>显式启用的 JSON/YAML 合并规则。Swagger 2.0 转为 3.0，3.1 单独合并。</summary>
public sealed class SwaggerMergeOptions
{
    public string Title { get; set; } = "Gateway API";
    public string Version { get; set; } = "1.0";
    /// <summary>合并后唯一的调用服务器，必须由宿主明确设置。</summary>
    public Uri? GatewayServer { get; set; }
    /// <summary>键必须属于聚合服务白名单。最多 32 个服务。</summary>
    public IDictionary<string, SwaggerMergeRoute> Services { get; } = new Dictionary<string, SwaggerMergeRoute>(StringComparer.Ordinal);
    public int MaxDocumentBytes { get; set; } = 8 * 1024 * 1024;
}

public sealed class SwaggerMergeRoute
{
    /// <summary>组件、操作和标签的唯一 ASCII 命名空间（字母、数字、下划线、连字符）。</summary>
    public string Namespace { get; set; } = string.Empty;
    /// <summary>添加到所有上游路径的网关前缀；空字符串表示根路径。</summary>
    public string PathPrefix { get; set; } = string.Empty;
    /// <summary>必须从每条上游路径移除的固定前缀；按路径段匹配。</summary>
    public string StripPrefix { get; set; } = string.Empty;
}

public interface ISwaggerDocumentMerger
{
    /// <summary>所有文档获取和校验成功后才返回完整结果，不发布部分文档。</summary>
    Task<SwaggerAggregatedDocument> MergeAsync(CancellationToken cancellationToken = default);
}

/// <summary>合并失败的位置与原因，不含上游凭据或原始文档。</summary>
public sealed class SwaggerDocumentMergeException : Exception
{
    internal SwaggerDocumentMergeException(string serviceId, string reason) : base($"Swagger merge failed for '{serviceId}': {reason}")
    { ServiceId = serviceId; Reason = reason; }
    public string ServiceId { get; }
    public string Reason { get; }
}

internal sealed class MergeConfiguration
{
    internal string Title { get; }
    internal string Version { get; }
    internal string GatewayServer { get; }
    internal int MaxDocumentBytes { get; }
    internal IReadOnlyDictionary<string, MergeRoute> Services { get; }

    internal MergeConfiguration(SwaggerMergeOptions options, AggregationConfiguration aggregation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Version);
        var server = options.GatewayServer;
        if (server == null || !server.IsAbsoluteUri || server.Scheme is not ("http" or "https") ||
            server.UserInfo.Length != 0 || server.Query.Length != 0 || server.Fragment.Length != 0)
            throw new ArgumentException("Merge requires an explicit HTTP(S) gateway server without credentials, query or fragment.");
        if (options.MaxDocumentBytes <= 0 || options.Services.Count is < 1 or > 32)
            throw new ArgumentException("Merge requires a positive byte budget and between 1 and 32 fixed services.");
        var routes = new Dictionary<string, MergeRoute>(StringComparer.Ordinal);
        var namespaces = new HashSet<string>(StringComparer.Ordinal);
        var uris = new HashSet<Uri>();
        foreach (var (id, rule) in options.Services)
        {
            if (!aggregation.Services.TryGetValue(id, out var remote))
                throw new ArgumentException("Every merged service must be in the aggregation whitelist.");
            if (rule == null || string.IsNullOrEmpty(rule.Namespace) || rule.Namespace.Length > 64 ||
                rule.Namespace.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) || !namespaces.Add(rule.Namespace))
                throw new ArgumentException("Merge namespaces must be unique ASCII identifiers of 1-64 characters.");
            if (!uris.Add(remote.Uri)) throw new ArgumentException("Merged source URIs must be unique for unambiguous cross-service references.");
            ValidatePrefix(rule.PathPrefix);
            ValidatePrefix(rule.StripPrefix);
            routes.Add(id, new MergeRoute(id, rule.Namespace, rule.PathPrefix, rule.StripPrefix, remote.Uri));
        }
        Title = options.Title; Version = options.Version; GatewayServer = server.AbsoluteUri;
        MaxDocumentBytes = options.MaxDocumentBytes; Services = routes;
    }

    internal static void ValidatePrefix(string value)
    {
        if (value == null || (value.Length != 0 && (!value.StartsWith('/') || value.EndsWith('/') ||
            value.Contains("//", StringComparison.Ordinal) || value.Split('/').Any(p => p is "." or "..") ||
            value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '?' or '#' or '{' or '}' or '\\' or '%'))))
            throw new ArgumentException("Route prefixes must be empty or literal absolute path segments without a trailing slash.");
    }
}

internal sealed record MergeRoute(string ServiceId, string Namespace, string Prefix, string StripPrefix, Uri DocumentUri)
{
    internal string MapPath(string path)
    {
        if (!path.StartsWith('/') || (StripPrefix.Length != 0 && path != StripPrefix && !path.StartsWith(StripPrefix + "/", StringComparison.Ordinal)))
            throw new SwaggerDocumentMergeException(ServiceId, "Path does not match its explicit mapping.");
        var suffix = path[StripPrefix.Length..];
        return Prefix + (suffix.Length == 0 ? "/" : suffix);
    }
}
