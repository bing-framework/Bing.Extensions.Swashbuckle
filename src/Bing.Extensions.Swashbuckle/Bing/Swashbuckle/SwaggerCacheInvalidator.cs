#if NET6_0_OR_GREATER
using System;
using System.Threading;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internals;

namespace Bing.Swashbuckle;

/// <summary>普通文档的精确失效目标。版本由宿主按目标递增，与 ApiExplorer 的本地版本无关。</summary>
public sealed record SwaggerCacheInvalidation(string DocumentName, long Version, string Host = null, string BasePath = null);

/// <summary>接收或主动发布普通文档缓存失效通知；消息传输由宿主提供。</summary>
public sealed class SwaggerCacheInvalidator
{
    private readonly SwaggerDocumentCache _cache;

    internal SwaggerCacheInvalidator(SwaggerDocumentCache cache) => _cache = cache;

    /// <summary>接收通知，不转发。重复或更旧的版本返回 false。</summary>
    public bool Apply(SwaggerCacheInvalidation message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(message.DocumentName))
            throw new ArgumentException("A document name is required.", nameof(message));
        return _cache.ApplyInvalidation(message);
    }

    /// <summary>先在本地应用，再通过宿主发送；发送失败时可重发同一消息。</summary>
    public Task PublishAsync(SwaggerCacheInvalidation message, Func<SwaggerCacheInvalidation, CancellationToken, Task> publish,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();
        Apply(message);
        return publish(message, cancellationToken);
    }
}
#endif
