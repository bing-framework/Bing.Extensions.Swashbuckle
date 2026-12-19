#if NET6_0_OR_GREATER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Bing.Swashbuckle;

/// <summary>配置固定的刷新任务；缓存与异步准备后的发布快照分开存储。</summary>
public sealed class SwaggerDocumentRefreshOptions
{
    internal sealed record Job(string Name, string Document, string Host, string BasePath, TimeSpan? Lifetime);
    internal readonly List<Job> Jobs = new();

    /// <summary>启动阶段等待首轮刷新；失败可通过状态查询，不阻止其他任务。</summary>
    public bool RunOnStartup { get; set; } = true;
    /// <summary>上一轮结束到下一轮开始的间隔；null 表示不定时刷新。</summary>
    public TimeSpan? Interval { get; set; }
    /// <summary>每轮失败后额外重试次数，默认不重试，最多十次。</summary>
    public int RetryCount { get; set; }
    /// <summary>重试之间的固定间隔，默认五秒。</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>预热普通 Swagger 缓存的精确键，不运行异步准备器。任务名默认等于文档名。</summary>
    public void AddCache(string documentName, string host = null, string basePath = null, string jobName = null)
        => Add(documentName, host, basePath, jobName, null);

    /// <summary>异步构建并发布到宿主注册的单例 SwaggerDocumentPublicationStore。每份文档仅允许一个发布任务。</summary>
    public void AddPublication(string documentName, TimeSpan lifetime, string host = null, string basePath = null, string jobName = null)
    {
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromDays(3650))
            throw new ArgumentOutOfRangeException(nameof(lifetime));
        Add(documentName, host, basePath, jobName, lifetime);
    }

    private void Add(string document, string host, string basePath, string name, TimeSpan? lifetime)
    {
        name ??= document;
        if (string.IsNullOrWhiteSpace(document) || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Document and job names are required.");
        if (Jobs.Exists(job => job.Name == name || job.Document == document &&
            job.Lifetime.HasValue == lifetime.HasValue && (lifetime.HasValue || job.Host == host && job.BasePath == basePath)))
            throw new ArgumentException("Duplicate Swagger refresh job name or target.");
        Jobs.Add(new Job(name, document, host, basePath, lifetime));
    }

    internal void Validate()
    {
        if (Jobs.Count == 0) throw new InvalidOperationException("Configure at least one Swagger refresh job.");
        if (RetryCount < 0 || RetryCount > 10) throw new ArgumentOutOfRangeException(nameof(RetryCount));
        if (RetryDelay.TotalMilliseconds < 1 || RetryDelay.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(RetryDelay));
        if (Interval.HasValue && (Interval.Value.TotalMilliseconds < 1 || Interval.Value.TotalMilliseconds > int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(Interval));
    }
}

/// <summary>可选文档预热与后台刷新，不改变原有 Swagger 请求和发布入口。</summary>
public static class SwaggerDocumentRefreshExtensions
{
    /// <summary>注册固定任务、管理器和单个宿主后台服务。缓存任务需 AddSwaggerCaching，发布任务需单例发布存储。</summary>
    public static IServiceCollection AddSwaggerDocumentRefresh(this IServiceCollection services,
        Action<SwaggerDocumentRefreshOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddSwaggerDocumentBuilding();
        services.Configure(configure);
        services.TryAddSingleton<SwaggerDocumentRefreshManager>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SwaggerRefreshWorker>());
        return services;
    }
}
#endif
