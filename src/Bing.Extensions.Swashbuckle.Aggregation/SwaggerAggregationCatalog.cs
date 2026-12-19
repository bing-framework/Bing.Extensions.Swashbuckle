namespace Bing.Swashbuckle.Aggregation;

/// <summary>宿主可查看的不可变配置身份；不包含上游 URI、请求头或凭据。</summary>
public sealed class SwaggerAggregationCatalogSnapshot
{
    internal SwaggerAggregationCatalogSnapshot(long revision, IEnumerable<string> services, bool mergeEnabled)
    {
        Revision = revision;
        ServiceIds = Array.AsReadOnly(services.OrderBy(id => id, StringComparer.Ordinal).ToArray());
        MergeEnabled = mergeEnabled;
    }
    public long Revision { get; }
    public IReadOnlyList<string> ServiceIds { get; }
    public bool MergeEnabled { get; }
}

/// <summary>候选校验期间已有其他更新发布；调用方应重新读取当前版本并重新评估发现结果。</summary>
public sealed class SwaggerAggregationConfigurationConflictException : InvalidOperationException
{
    internal SwaggerAggregationConfigurationConflictException(long expected, long actual)
        : base($"Swagger aggregation configuration changed from revision {expected} to {actual}.")
    { ExpectedRevision = expected; ActualRevision = actual; }
    public long ExpectedRevision { get; }
    public long ActualRevision { get; }
}

/// <summary>
/// 可信宿主发布的聚合配置目录。白名单、凭据、缓存及合并映射按版本隔离，更新不触发网络访问。
/// 单次请求绑定一个版本；旧版本在更新后尚未完成的请求失败，不返回撤销后的缓存或部分合并结果。
/// </summary>
public sealed class SwaggerAggregationCatalog : ISwaggerDocumentAggregator, ISwaggerDocumentMerger, IDisposable
{
    // 限制同时保留的在途快照；满额时直接拒绝，不为每个排队请求保留一个旧配置。
    private const int MaximumConcurrentRequests = 16;
    private readonly SemaphoreSlim _admission = new(MaximumConcurrentRequests, MaximumConcurrentRequests);
    private readonly object _gate = new();
    private readonly HttpClient _client;
    private readonly TimeProvider? _clock;
    private Snapshot _current;
    private bool _disposed;

    internal SwaggerAggregationCatalog(AggregationConfiguration configuration, MergeConfiguration? merge, HttpClient client, TimeProvider? clock = null)
    {
        ValidateServiceCount(configuration);
        _client = client;
        _clock = clock;
        _current = CreateSnapshot(1, configuration, merge);
    }

    /// <summary>当前已发布配置的身份；列表是只读副本。</summary>
    public SwaggerAggregationCatalogSnapshot Current { get { lock (_gate) { ThrowIfDisposed(); return _current.Info; } } }

    /// <summary>
    /// 完整校验后原子发布。省略 configureMerge 将禁用合并；空白名单可撤销所有服务。
    /// expectedRevision 可防止旧发现结果覆盖新版本；未指定时也会拒绝校验期间发生的并发更新。
    /// </summary>
    public SwaggerAggregationCatalogSnapshot Update(Action<SwaggerAggregationOptions> configure,
        Action<SwaggerMergeOptions>? configureMerge = null, long? expectedRevision = null)
        => Publish(configure, configureMerge, expectedRevision, CancellationToken.None);

    internal SwaggerAggregationCatalogSnapshot Publish(Action<SwaggerAggregationOptions> configure,
        Action<SwaggerMergeOptions>? configureMerge, long? expectedRevision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configure);
        long expected;
        lock (_gate)
        {
            ThrowIfDisposed();
            expected = expectedRevision ?? _current.Info.Revision;
            CheckRevision(expected);
        }
        // 不在发布锁里运行宿主回调；失败、取消或并发冲突均不污染现有版本。
        var options = new SwaggerAggregationOptions();
        configure(options);
        var configuration = new AggregationConfiguration(options);
        ValidateServiceCount(configuration);
        MergeConfiguration? merge = null;
        if (configureMerge != null)
        {
            var rules = new SwaggerMergeOptions();
            configureMerge(rules);
            merge = new MergeConfiguration(rules, configuration);
        }
        Snapshot previous;
        SwaggerAggregationCatalogSnapshot result;
        lock (_gate)
        {
            ThrowIfDisposed();
            CheckRevision(expected);
            cancellationToken.ThrowIfCancellationRequested();
            var next = CreateSnapshot(checked(expected + 1), configuration, merge);
            previous = _current;
            previous.Retired = true;
            _current = next;
            result = next.Info;
        }
        CompleteRetirement(previous);
        return result;
    }

    public Task<SwaggerAggregatedDocument> GetDocumentAsync(string serviceId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(serviceId, (snapshot, token) => snapshot.Aggregator.GetDocumentAsync(serviceId, token), cancellationToken);

    public Task<SwaggerAggregatedDocument> MergeAsync(CancellationToken cancellationToken = default) =>
        ExecuteAsync(string.Empty, (snapshot, token) => snapshot.Merger?.MergeAsync(token)
            ?? throw new SwaggerDocumentAggregationException(string.Empty, SwaggerAggregationFailure.MergeDisabled), cancellationToken);

    private async Task<SwaggerAggregatedDocument> ExecuteAsync(string serviceId,
        Func<Snapshot, CancellationToken, Task<SwaggerAggregatedDocument>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) ThrowIfDisposed();
        if (!await _admission.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.Busy);
        Snapshot? snapshot = null;
        try
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                snapshot = _current;
                snapshot.Readers++;
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.Retirement.Token);
            deadline.CancelAfter(snapshot.Timeout);
            try
            {
                var document = await operation(snapshot, deadline.Token).ConfigureAwait(false);
                lock (_gate)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (snapshot.Retired) throw Changed(serviceId);
                    deadline.Token.ThrowIfCancellationRequested();
                    return document;
                }
            }
            catch (Exception error) when (error is OperationCanceledException or SwaggerDocumentAggregationException or SwaggerDocumentMergeException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_gate) { if (snapshot.Retired) throw Changed(serviceId); }
                if (error is OperationCanceledException)
                    throw new SwaggerDocumentAggregationException(serviceId, SwaggerAggregationFailure.Timeout, innerException: error);
                throw;
            }
        }
        finally
        {
            if (snapshot != null)
            {
                lock (_gate)
                {
                    snapshot.Readers--;
                    DisposeRetiredSnapshot(snapshot);
                }
            }
            _admission.Release();
        }
    }

    private Snapshot CreateSnapshot(long revision, AggregationConfiguration configuration, MergeConfiguration? merge)
    {
        var aggregator = new SwaggerDocumentAggregator(configuration, _client, _clock, ownsClient: false);
        return new Snapshot(new SwaggerAggregationCatalogSnapshot(revision, configuration.Services.Keys, merge != null),
            configuration.Timeout, aggregator, merge == null ? null : new SwaggerDocumentMerger(aggregator, merge));
    }

    private static void ValidateServiceCount(AggregationConfiguration configuration)
    {
        if (configuration.Services.Count > 32) throw new ArgumentException("Reloadable aggregation supports at most 32 services per snapshot.");
    }

    private void CheckRevision(long expected)
    {
        if (expected != _current.Info.Revision) throw new SwaggerAggregationConfigurationConflictException(expected, _current.Info.Revision);
    }

    private void CompleteRetirement(Snapshot snapshot)
    {
        try { snapshot.Retirement.Cancel(); }
        // 取消回调异常不能把已成功发布的配置伪装成未发布；旧请求仍由 Retired 检查拒绝。
        catch (AggregateException) { }
        finally
        {
            lock (_gate) { snapshot.RetirementCompleted = true; DisposeRetiredSnapshot(snapshot); }
        }
    }

    private static void DisposeRetiredSnapshot(Snapshot snapshot)
    {
        if (snapshot.RetirementCompleted && snapshot.Readers == 0 && !snapshot.ResourcesDisposed)
        {
            snapshot.ResourcesDisposed = true;
            snapshot.Retirement.Dispose();
            snapshot.Aggregator.Dispose();
        }
    }

    private static SwaggerDocumentAggregationException Changed(string serviceId) => new(serviceId, SwaggerAggregationFailure.ConfigurationChanged);
    private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(SwaggerAggregationCatalog)); }

    public void Dispose()
    {
        Snapshot previous;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            previous = _current;
            previous.Retired = true;
        }
        CompleteRetirement(previous);
        _client.Dispose();
        // 运行中的 finally 仍需释放名额；SemaphoreSlim 没有使用 AvailableWaitHandle，无需提前 Dispose。
    }

    private sealed class Snapshot(SwaggerAggregationCatalogSnapshot info, TimeSpan timeout,
        SwaggerDocumentAggregator aggregator, SwaggerDocumentMerger? merger)
    {
        internal SwaggerAggregationCatalogSnapshot Info { get; } = info;
        internal TimeSpan Timeout { get; } = timeout;
        internal SwaggerDocumentAggregator Aggregator { get; } = aggregator;
        internal SwaggerDocumentMerger? Merger { get; } = merger;
        internal CancellationTokenSource Retirement { get; } = new();
        internal int Readers;
        internal bool Retired;
        internal bool RetirementCompleted;
        internal bool ResourcesDisposed;
    }
}
