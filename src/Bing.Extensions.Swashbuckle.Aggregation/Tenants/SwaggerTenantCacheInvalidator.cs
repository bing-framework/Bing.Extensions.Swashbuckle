namespace Bing.Swashbuckle.Aggregation;

/// <summary>不指定文档时撤销整个租户；指定文档时可进一步限定完整权限分区。版本由宿主按目标递增。</summary>
public sealed record SwaggerTenantCacheInvalidation(string TenantId, long Version, string? DocumentName = null,
    SwaggerTenantContext? Partition = null);

/// <summary>接收或主动发布租户文档缓存失效通知；消息传输由宿主提供。</summary>
public sealed class SwaggerTenantCacheInvalidator
{
    private readonly SwaggerTenantDocumentStore _store;

    internal SwaggerTenantCacheInvalidator(SwaggerTenantDocumentStore store) => _store = store;

    /// <summary>接收通知，不转发。重复或更旧的版本返回 false。</summary>
    public bool Apply(SwaggerTenantCacheInvalidation message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(message.TenantId);
        if (message.Partition != null && (message.Partition.TenantId != message.TenantId || message.DocumentName == null))
            throw new ArgumentException("A partition requires its own tenant and a document name.", nameof(message));
        return _store.ApplyInvalidation(message);
    }

    /// <summary>先在本地应用，再通过宿主发送；发送失败时可重发同一消息。</summary>
    public Task PublishAsync(SwaggerTenantCacheInvalidation message, Func<SwaggerTenantCacheInvalidation, CancellationToken, Task> publish,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();
        Apply(message);
        return publish(message, cancellationToken);
    }
}
