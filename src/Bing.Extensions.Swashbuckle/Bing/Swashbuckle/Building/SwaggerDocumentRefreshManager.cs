#if NET6_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>单次刷新轮次的状态。Superseded 表示在生成期间被撤销或被其他版本取代。</summary>
public enum SwaggerRefreshOutcome { Pending, Running, Succeeded, Failed, Superseded, Canceled }

/// <summary>每个任务只保留最近状态与最近一次失败类型，不保存异常正文或文档内容。</summary>
public sealed record SwaggerRefreshStatus(string JobName, SwaggerRefreshOutcome Outcome, int Attempts,
    DateTimeOffset? LastStartedAt, DateTimeOffset? LastCompletedAt, DateTimeOffset? LastSucceededAt,
    DateTimeOffset? LastFailedAt, string LastFailureType);

/// <summary>仅刷新预先注册的目标。不同任务可独立触发，同一任务不重入。</summary>
public sealed class SwaggerDocumentRefreshManager
{
    private sealed class State
    {
        public State(SwaggerDocumentRefreshOptions.Job job)
        {
            Job = job;
            Status = new SwaggerRefreshStatus(job.Name, SwaggerRefreshOutcome.Pending, 0, null, null, null, null, null);
        }
        public readonly SwaggerDocumentRefreshOptions.Job Job;
        public volatile SwaggerRefreshStatus Status;
    }

    private readonly IServiceProvider _services;
    private readonly Dictionary<string, State> _jobs;
    private readonly int _retryCount;
    private readonly TimeSpan _retryDelay;
    private readonly SwaggerDocumentCache _cache;
    private readonly SwaggerDocumentPublicationStore _store;

    internal bool RunOnStartup { get; }
    internal TimeSpan? Interval { get; }

    /// <summary>由宿主依赖注入创建；未配置所需缓存或发布存储时在启动阶段报错。</summary>
    public SwaggerDocumentRefreshManager(IServiceProvider services, IOptions<SwaggerDocumentRefreshOptions> options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        var configuration = options.Value;
        configuration.Validate();
        _services = services;
        _jobs = configuration.Jobs.ToDictionary(job => job.Name, job => new State(job), StringComparer.Ordinal);
        RunOnStartup = configuration.RunOnStartup;
        Interval = configuration.Interval;
        _retryCount = configuration.RetryCount;
        _retryDelay = configuration.RetryDelay;
        if (configuration.Jobs.Any(job => job.Lifetime.HasValue))
            _store = services.GetRequiredService<SwaggerDocumentPublicationStore>();
        if (configuration.Jobs.Any(job => !job.Lifetime.HasValue))
            _cache = services.GetRequiredService<SwaggerDocumentCache>();
    }

    /// <summary>读取指定任务的一致状态快照；未知任务抛出 KeyNotFoundException。</summary>
    public SwaggerRefreshStatus GetStatus(string jobName) => _jobs[jobName].Status;

    /// <summary>尝试立即刷新。已有同任务运行、发布失效或重试耗尽返回 false；调用方取消则传播取消。</summary>
    public async Task<bool> RefreshAsync(string jobName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = _jobs[jobName];
        lock (state)
        {
            if (state.Status.Outcome == SwaggerRefreshOutcome.Running) return false;
            state.Status = state.Status with
            {
                Outcome = SwaggerRefreshOutcome.Running, Attempts = 0, LastStartedAt = DateTimeOffset.UtcNow
            };
        }

        var outcome = SwaggerRefreshOutcome.Failed;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                state.Status = state.Status with { Attempts = attempt };
                try
                {
                    var job = state.Job;
                    var published = job.Lifetime.HasValue
                        ? await _services.PublishSwaggerAsync(_store, job.Document, job.Lifetime.Value,
                            job.Host, job.BasePath, cancellationToken).ConfigureAwait(false)
                        : await RefreshCacheAsync(job, cancellationToken).ConfigureAwait(false);
                    outcome = published ? SwaggerRefreshOutcome.Succeeded : SwaggerRefreshOutcome.Superseded;
                    return published;
                }
                catch (Exception error) when (error is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
                {
                    state.Status = state.Status with { LastFailedAt = DateTimeOffset.UtcNow, LastFailureType = error.GetType().Name };
                    if (attempt > _retryCount) return false;
                    await Task.Delay(_retryDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = SwaggerRefreshOutcome.Canceled;
            throw;
        }
        finally
        {
            var now = DateTimeOffset.UtcNow;
            state.Status = state.Status with
            {
                Outcome = outcome, LastCompletedAt = now,
                LastSucceededAt = outcome == SwaggerRefreshOutcome.Succeeded ? now : state.Status.LastSucceededAt
            };
        }
    }

    private Task<bool> RefreshCacheAsync(SwaggerDocumentRefreshOptions.Job job, CancellationToken token)
    {
        if (_services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current != null)
            throw new InvalidOperationException("Cannot populate the shared Swagger cache from a prepared build.");
        var version = _services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Version;
        return _cache.RefreshAsync(job.Document, job.Host, job.BasePath, version, async () =>
        {
            // 生成和释放全部成功后，才把结果交给普通缓存；这里不运行异步准备器。
            await using var scope = _services.CreateAsyncScope();
            var generator = scope.ServiceProvider.GetRequiredService<SwaggerGenerator>();
            var document = await generator.GetSwaggerAsync(job.Document, job.Host, job.BasePath).ConfigureAwait(false);
            return CachingSwaggerProvider.Serialize(document);
        }, token);
    }

    internal async Task RefreshAllAsync(CancellationToken token)
    {
        foreach (var name in _jobs.Keys)
            await RefreshAsync(name, token).ConfigureAwait(false);
    }
}

internal sealed class SwaggerRefreshWorker : BackgroundService
{
    private readonly SwaggerDocumentRefreshManager _manager;
    public SwaggerRefreshWorker(SwaggerDocumentRefreshManager manager) => _manager = manager;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_manager.RunOnStartup)
            await _manager.RefreshAllAsync(cancellationToken).ConfigureAwait(false);
        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_manager.Interval.HasValue) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(_manager.Interval.Value, stoppingToken).ConfigureAwait(false);
            await _manager.RefreshAllAsync(stoppingToken).ConfigureAwait(false);
        }
    }
}
#endif
