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
    private long _bytes, _generation, _access;

    internal SwaggerTenantDocumentStore(TenantConfiguration configuration, IServiceScopeFactory scopes, TimeProvider? clock = null)
    { _configuration = configuration; _scopes = scopes; _clock = clock ?? TimeProvider.System; _builds = new SemaphoreSlim(configuration.MaximumConcurrentBuilds); }

    public int Count { get { lock (_gate) return _entries.Count; } }
    public long CachedBytes { get { lock (_gate) return _bytes; } }

    /// <summary>移除该租户所有权限与版本快照，并使当前进行中的构建不能发布或返回。
    /// 宿主还必须在策略/解析器中拒绝已撤销身份，防止后续请求重新构建。</summary>
    public void InvalidateTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        lock (_gate)
        {
            _generation++;
            foreach (var key in _entries.Keys.Where(key => key.Tenant.TenantId == tenantId).ToArray()) Remove(key);
        }
    }

    public void Clear()
    {
        lock (_gate) { _generation++; _entries.Clear(); _bytes = 0; }
    }

    /// <summary>缓存键包含租户、权限集合、权限版本、配置版本和文档名。
    /// 失败与取消不会写入缓存，也不返回过期结果。并发冷请求允许独立构建。</summary>
    public async Task<SwaggerAggregatedDocument> GetDocumentAsync(SwaggerTenantContext tenant, string documentName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant); cancellationToken.ThrowIfCancellationRequested();
        if (documentName == null || !_configuration.Names.Contains(documentName)) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.UnknownDocument);
        var key = new Key(tenant, documentName);
        long generation;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (_clock.GetElapsedTime(entry.Timestamp) < _configuration.Lifetime)
                { entry.LastAccess = ++_access; return entry.Document; }
                Remove(key);
            }
            generation = _generation;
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
            await using (var scope = _scopes.CreateAsyncScope())
            {
                var source = scope.ServiceProvider.GetRequiredService<ISwaggerTenantDocumentSource>();
                var content = await source.BuildAsync(tenant, documentName, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                if (content == null) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.InvalidDocument);
                length = content.Length;
                if (length > _configuration.MaximumDocumentBytes) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.TooLarge);
                // 不保留源的可变 byte[]，避免释放或后续源调用污染快照。
                document = SwaggerDocumentAggregator.Validate(documentName, (byte[])content.Clone(), deadline.Token);
            }
            deadline.Token.ThrowIfCancellationRequested();

            // 发布等待也属于构建期限；在同一异常边界区分宿主取消与内部超时。
            lock (_gate)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (generation != _generation) throw new SwaggerTenantDocumentException(SwaggerTenantDocumentFailure.RevokedDuringBuild);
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
        finally { if (acquired) _builds.Release(); }
    }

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
