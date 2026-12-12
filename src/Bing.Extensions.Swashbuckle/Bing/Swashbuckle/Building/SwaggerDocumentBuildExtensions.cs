using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;

namespace Bing.Swashbuckle;

/// <summary>异步准备、独立生成与发布入口。同步 Swagger 管线不运行异步准备器。</summary>
public static class SwaggerDocumentBuildExtensions
{
    /// <summary>注册应用独立的快照访问器；AddSwaggerEx 和 AddSwaggerCaching 也会注册。</summary>
    public static IServiceCollection AddSwaggerDocumentBuilding(this IServiceCollection services)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        services.TryAddSingleton<SwaggerDocumentSnapshotAccessor>();
        return services;
    }

    /// <summary>注册 scoped 异步准备器；按注册顺序执行，同一类型不重复注册。</summary>
    public static IServiceCollection AddSwaggerDocumentPreparation<TPreparation>(this IServiceCollection services)
        where TPreparation : class, ISwaggerDocumentPreparation
    {
        services.AddSwaggerDocumentBuilding();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISwaggerDocumentPreparation, TPreparation>());
        return services;
    }

    /// <summary>
    /// 在独立异步作用域中准备并生成独立文档，等待作用域释放后返回。
    /// 优先使用宿主 IAsyncSwaggerProvider；本库普通缓存在此入口旁路。宿主自定义缓存须自行遵守快照隔离协议。
    /// Provider 不接收取消令牌，取消在其执行前后检查，不会抢占同步过滤器。
    /// </summary>
    public static async Task<OpenApiDocument> BuildSwaggerAsync(this IServiceProvider services, string documentName,
        string host = null, string basePath = null, CancellationToken cancellationToken = default)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (string.IsNullOrWhiteSpace(documentName)) throw new ArgumentException("A document name is required.", nameof(documentName));
        cancellationToken.ThrowIfCancellationRequested();
        await using var scope = new SwaggerAsyncScope(services.CreateScope());
        return await BuildInScopeAsync(scope.ServiceProvider, documentName, host, basePath, true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 异步构建并发布完整版本；失败、取消或作用域释放失败保留原值。
    /// 返回 false 表示已有更新的成功版本或存储在本次刷新期间被清空。
    /// </summary>
    public static async Task<bool> PublishSwaggerAsync(this IServiceProvider services, SwaggerDocumentPublicationStore store,
        string documentName, TimeSpan lifetime, string host = null, string basePath = null, CancellationToken cancellationToken = default)
    {
        if (store == null) throw new ArgumentNullException(nameof(store));
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (string.IsNullOrWhiteSpace(documentName)) throw new ArgumentException("A document name is required.", nameof(documentName));
        if (lifetime <= TimeSpan.Zero || lifetime > TimeSpan.FromDays(3650)) throw new ArgumentOutOfRangeException(nameof(lifetime));
        cancellationToken.ThrowIfCancellationRequested();
        var revision = store.ReserveRevision(documentName);
        try
        {
            var document = await services.BuildSwaggerAsync(documentName, host, basePath, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var json = CachingSwaggerProvider.Serialize(document);
            return store.Publish(documentName, json, revision, lifetime, cancellationToken);
        }
        finally { store.CompleteRefresh(documentName); }
    }

    internal static async Task<OpenApiDocument> BuildInScopeAsync(IServiceProvider scoped, string documentName,
        string host, string basePath, bool fresh, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var preparations = scoped.GetServices<ISwaggerDocumentPreparation>().ToArray();
        var accessor = scoped.GetService<SwaggerDocumentSnapshotAccessor>();
        if (preparations.Length > 0 && accessor == null)
            throw new InvalidOperationException("Register AddSwaggerDocumentBuilding before using document preparations.");
        var context = new SwaggerDocumentBuildContext(documentName, host, basePath);
        foreach (var preparation in preparations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await preparation.PrepareAsync(context, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = context.Freeze();
        // Push 必须发生在等待准备完成后的调用流；不能在准备器内部设置 AsyncLocal 并期待它回流。
        using (fresh || preparations.Length > 0 ? accessor?.Push(snapshot) : null)
        {
            var asyncProvider = scoped.GetService<IAsyncSwaggerProvider>();
            var generated = asyncProvider != null
                ? await asyncProvider.GetSwaggerAsync(documentName, host, basePath).ConfigureAwait(false)
                : scoped.GetRequiredService<ISwaggerProvider>().GetSwagger(documentName, host, basePath);
            cancellationToken.ThrowIfCancellationRequested();
            // 自定义 Provider 也可能返回共享实例，不能把该实例交给导出转换或发布消费者。
            var document = LosslessOpenApiJson.ReadDocument(CachingSwaggerProvider.Serialize(generated));
            cancellationToken.ThrowIfCancellationRequested();
            return document;
        }
    }
}
