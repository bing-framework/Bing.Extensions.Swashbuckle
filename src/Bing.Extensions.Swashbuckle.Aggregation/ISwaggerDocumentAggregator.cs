namespace Bing.Swashbuckle.Aggregation;

/// <summary>按服务白名单获取已验证的独立文档，不合并或重写文档。</summary>
public interface ISwaggerDocumentAggregator
{
    /// <summary>获取白名单服务的文档；调用方取消保留 OperationCanceledException。</summary>
    Task<SwaggerAggregatedDocument> GetDocumentAsync(string serviceId, CancellationToken cancellationToken = default);
}

/// <summary>通过规范验证的文档结果；内容以副本返回，避免污染缓存。</summary>
public sealed class SwaggerAggregatedDocument
{
    private readonly byte[] _content;

    internal SwaggerAggregatedDocument(byte[] content, string contentType, string specificationVersion)
    {
        _content = content;
        ContentType = contentType;
        SpecificationVersion = specificationVersion;
    }

    /// <summary>根据实际 JSON / YAML 格式确定的媒体类型。</summary>
    public string ContentType { get; }

    /// <summary>已验证的规范版本：2.0 或 3.0。</summary>
    public string SpecificationVersion { get; }

    /// <summary>返回完整文档内容的独立副本。</summary>
    public byte[] GetContent() => (byte[])_content.Clone();
}

/// <summary>文档聚合的可识别失败原因。</summary>
public enum SwaggerAggregationFailure
{
    UnknownService,
    UpstreamStatus,
    Transport,
    Timeout,
    ResponseTooLarge,
    InvalidDocument,
    /// <summary>请求尚未完成时，宿主撤销或替换了它使用的配置快照。</summary>
    ConfigurationChanged,
    /// <summary>当前配置未启用合并。</summary>
    MergeDisabled,
    /// <summary>可更新聚合的并发请求名额已满；不创建无界等待队列。</summary>
    Busy
}

/// <summary>提供服务 ID、错误类别和可选状态码；内部异常供宿主诊断，HTTP 端点只返回固定错误码。</summary>
public sealed class SwaggerDocumentAggregationException : Exception
{
    internal SwaggerDocumentAggregationException(string serviceId, SwaggerAggregationFailure failure, int? upstreamStatusCode = null, Exception? innerException = null)
        : base($"Swagger aggregation failed for service '{serviceId}': {failure}.", innerException)
    {
        ServiceId = serviceId;
        Failure = failure;
        UpstreamStatusCode = upstreamStatusCode;
    }

    public string ServiceId { get; }
    public SwaggerAggregationFailure Failure { get; }
    public int? UpstreamStatusCode { get; }
}
