using Bing.Swashbuckle.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>应用独立的有界快照缓存。端点必须先完成认证、策略及可信租户解析，才能调用本服务。</summary>
public sealed class SwaggerTenantDocumentStore
{
    private readonly TenantConfiguration _configuration;
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _builds;
    private readonly object _gate = new();
    private readonly Dictionary<Key, Entry> _entries = new();
    private readonly Dictionary<Key, BuildGroup> _active = new();
    private readonly InvalidationWindow<(string Tenant, string? Document, SwaggerTenantContext? Partition)> _invalidations = new();
    private long _bytes, _access;

    internal SwaggerTenantDocumentStore(TenantConfiguration configuration, IServiceScopeFactory scopes, TimeProvider? clock = null)
    { _configuration = configuration; _scopes = scopes; _clock = clock ?? TimeProvider.System; _builds = new SemaphoreSlim(configuration.MaximumConcurrentBuilds); }

    public int Count { get { lock (_gate) return _entries.Count; } }
    public long CachedBytes { get { lock (_gate) return _bytes; } }

    /// <summary>移除该租户所有权限与版本快照，并使该租户正在运行或排队的构建不能发布或返回。
    /// 宿主还必须在策略/解析器中拒绝已撤销身份，防止后续请求重新构建。</summary>
    public void InvalidateTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        lock (_gate) RemoveDocuments(tenantId, null);
    }

    internal bool ApplyInvalidation(SwaggerTenantCacheInvalidation message)
    {
        if (message.DocumentName != null && !_configuration.Names.Contains(message.DocumentName))
            throw new ArgumentException("Unknown tenant document.", nameof(message));
        var target = (message.TenantId, message.DocumentName, message.Partition);
        lock (_gate)
        {
            if (!_invalidations.TryAdvance(target, message.Version, _configuration.MaximumEntries)) return false;
            if (message.Partition == null) RemoveDocuments(message.TenantId, message.DocumentName);
            else
            {
                var key = new Key(message.Partition, message.DocumentName!);
                _active.Remove(key);
                Remove(key);
            }
            return true;
        }
    }

    private void RemoveDocuments(string tenantId, string? documentName)
    {
        bool Matches(Key key) => key.Tenant.TenantId == tenantId && (documentName == null || key.DocumentName == documentName);
        foreach (var key in _active.Keys.Where(Matches).ToArray()) _active.Remove(key);
        foreach (var key in _entries.Keys.Where(Matches).ToArray()) Remove(key);
    }

    public void Clear()
    {
        lock (_gate) { _active.Clear(); _entries.Clear(); _bytes = 0; }
    }

    /// <summary>缓存键包含租户、权限集合、权限版本、配置版本和文档名。
    /// 失败与取消不会写入缓存，也不返回过期结果。并发冷请求允许独立构建。</summary>
    public async Task<SwaggerAggregatedDocument> GetDocumentAsync(SwaggerTenantContext tenant, string documentName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant); cancellationToken.ThrowIfCancellationRequested();
        if (documentName == null || !_configuration.Names.Contains(documentName)) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.UnknownDocument);
        var key = new Key(tenant, documentName);
        BuildGroup group;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (_clock.GetElapsedTime(entry.Timestamp) < _configuration.Lifetime)
                { entry.LastAccess = ++_access; return entry.Document; }
                Remove(key);
            }
            // 在进入并发队列前登记。失效时移除整组，后续请求会得到新的对象身份。
            if (!_active.TryGetValue(key, out group!))
                _active.Add(key, group = new BuildGroup());
            group.Count++;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_configuration.BuildTimeout);
        SwaggerAggregatedDocument document;
        int length;
        var acquired = false;
        try
        {
            await _builds.WaitAsync(deadline.Token).ConfigureAwait(false);
            acquired = true;
            lock (_gate) EnsureCurrent(key, group);
            await using (var scope = _scopes.CreateAsyncScope())
            {
                var source = scope.ServiceProvider.GetRequiredService<ISwaggerTenantDocumentSource>();
                var content = await source.BuildAsync(tenant, documentName, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                if (content == null) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.InvalidDocument);
                length = content.Length;
                if (length > _configuration.MaximumDocumentBytes) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.TooLarge);
                // 不保留源的可变 byte[]，避免释放或后续源调用污染快照。
                document = SwaggerDocumentAggregator.Validate(documentName, (byte[])content.Clone(), deadline.Token, _configuration.MaximumDocumentBytes);
            }
            deadline.Token.ThrowIfCancellationRequested();

            // 发布等待也属于构建期限；在同一异常边界区分宿主取消与内部超时。
            lock (_gate)
            {
                deadline.Token.ThrowIfCancellationRequested();
                EnsureCurrent(key, group);
                // 同键已有更新的并发构建结果时复用它，迟到结果不能覆盖。
                if (_entries.TryGetValue(key, out var completed) && _clock.GetElapsedTime(completed.Timestamp) < _configuration.Lifetime)
                { completed.LastAccess = ++_access; return completed.Document; }
                if (_entries.ContainsKey(key)) Remove(key);
                foreach (var expired in _entries.Where(pair => _clock.GetElapsedTime(pair.Value.Timestamp) >= _configuration.Lifetime).Select(pair => pair.Key).ToArray()) Remove(expired);
                while (_entries.Count >= _configuration.MaximumEntries || _bytes + length > _configuration.MaximumTotalBytes)
                    Remove(_entries.MinBy(pair => pair.Value.LastAccess).Key);
                _entries.Add(key, new Entry(document, length, _clock.GetTimestamp(), ++_access));
                _bytes += length;
                return document;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException error) { throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.Timeout, error); }
        catch (SwaggerTenantDocumentException) { throw; }
        catch (SwaggerDocumentAggregationException error) { throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.InvalidDocument, error); }
        catch (Exception error) when (error is not OutOfMemoryException) { throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.SourceFailed, error); }
        finally
        {
            lock (_gate)
            {
                if (--group.Count == 0 && _active.GetValueOrDefault(key) == group)
                    _active.Remove(key);
            }
            if (acquired) _builds.Release();
        }
    }

    private void EnsureCurrent(Key key, BuildGroup group)
    {
        if (_active.GetValueOrDefault(key) != group)
            throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.RevokedDuringBuild);
    }

    private sealed class BuildGroup { internal int Count; }

    private void Remove(Key key) { if (_entries.Remove(key, out var entry)) _bytes -= entry.Length; }
    private sealed record Key(SwaggerTenantContext Tenant, string DocumentName);
    private sealed class Entry(SwaggerAggregatedDocument document, int length, long timestamp, long access)
    {
        internal SwaggerAggregatedDocument Document { get; } = document;
        internal int Length { get; } = length;
        internal long Timestamp { get; } = timestamp;
        internal long LastAccess = access;
    }
}
