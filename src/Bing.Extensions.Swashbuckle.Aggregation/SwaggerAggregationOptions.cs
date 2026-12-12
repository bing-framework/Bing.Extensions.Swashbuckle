namespace Bing.Swashbuckle.Aggregation;

/// <summary>宿主配置的固定服务白名单和获取预算；注册后创建快照。</summary>
public sealed class SwaggerAggregationOptions
{
    /// <summary>服务 ID 到固定远程文档的映射；空集合不触发外部请求。</summary>
    public IDictionary<string, SwaggerAggregationService> Services { get; } = new Dictionary<string, SwaggerAggregationService>(StringComparer.Ordinal);

    /// <summary>每次获取的总超时，包含等待同服务的并发请求；默认 10 秒。</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>解压后响应体的字节上限；默认 4 MiB。</summary>
    public int MaxResponseBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>成功文档的缓存时长；零表示禁用缓存；默认一分钟。</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>只来自宿主配置的文档 URI 和凭据，不接受客户端覆盖。</summary>
public sealed class SwaggerAggregationService
{
    /// <summary>固定的绝对 HTTP(S) URI；禁止 user-info 和 fragment。</summary>
    public Uri? DocumentUri { get; set; }

    /// <summary>发送给该服务的固定请求头，可用于宿主凭据；不会转发客户端请求头。</summary>
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
