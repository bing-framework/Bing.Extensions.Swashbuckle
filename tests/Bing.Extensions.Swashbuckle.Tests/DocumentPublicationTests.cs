using Bing.Swashbuckle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class DocumentPublicationTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task First_publication_is_atomic_and_failure_keeps_prior_version()
    {
        var store = new SwaggerDocumentPublicationStore(2, 10000);
        var provider = new Provider();
        await using var services = Services(provider);
        Assert.False(store.TryGet("v1", out _));
        Assert.True(await services.PublishSwaggerAsync(store, "v1", Lifetime));
        Assert.True(store.TryGet("v1", out var first));
        first.ReadDocument().Info.Title = "modified";
        Assert.Equal("original", first.ReadDocument().Info.Title);
        Assert.True(first.ExpiresAt > first.PublishedAt);
        provider.Generate = (_, _) => throw new InvalidOperationException("refresh failed");
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.PublishSwaggerAsync(store, "v1", Lifetime));
        Assert.True(store.TryGet("v1", out var after));
        Assert.Same(first, after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Older_refresh_cannot_replace_newer_result_even_after_eviction(bool evict)
    {
        var store = new SwaggerDocumentPublicationStore(1, 10000);
        var entered = NewSignal(); var release = NewSignal();
        var provider = new Provider { Generate = async (name, host) =>
        {
            if (host == "old") { entered.SetResult(true); await release.Task; }
            return Document(host ?? name);
        } };
        await using var services = Services(provider);
        var pending = services.PublishSwaggerAsync(store, "v1", Lifetime, host: "old");
        await entered.Task;
        Assert.True(await services.PublishSwaggerAsync(store, "v1", Lifetime, host: "new"));
        if (evict) Assert.True(await services.PublishSwaggerAsync(store, "v2", Lifetime));
        release.SetResult(true);
        Assert.False(await pending);
        Assert.Equal(1, store.Count);
        Assert.Equal(!evict, store.TryGet("v1", out var latest));
        if (!evict) Assert.Equal("new", latest.ReadDocument().Info.Title);
    }

    [Fact]
    public async Task Clear_revokes_completed_and_inflight_publications()
    {
        var store = new SwaggerDocumentPublicationStore(2, 10000);
        var provider = new Provider();
        await using var services = Services(provider);
        await services.PublishSwaggerAsync(store, "v1", Lifetime);
        var entered = NewSignal(); var release = NewSignal();
        provider.Generate = async (_, _) => { entered.SetResult(true); await release.Task; return Document("pending"); };
        var pending = services.PublishSwaggerAsync(store, "v1", Lifetime);
        await entered.Task;
        store.Clear();
        release.SetResult(true);
        Assert.False(await pending);
        Assert.False(store.TryGet("v1", true, out _));
        provider.Generate = (_, _) => Task.FromResult(Document("after clear"));
        Assert.True(await services.PublishSwaggerAsync(store, "v1", Lifetime));
    }

    [Fact]
    public async Task Cancelled_or_oversized_refresh_does_not_overwrite_success()
    {
        var store = new SwaggerDocumentPublicationStore(2, 1000);
        var provider = new Provider();
        await using var services = Services(provider);
        await services.PublishSwaggerAsync(store, "v1", Lifetime);
        store.TryGet("v1", out var before);
        using var cancel = new CancellationTokenSource();
        provider.Generate = (_, _) => { cancel.Cancel(); return Task.FromResult(Document("cancelled")); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.PublishSwaggerAsync(store, "v1", Lifetime, cancellationToken: cancel.Token));
        provider.Generate = (_, _) => Task.FromResult(Document(new string('字', 1000)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.PublishSwaggerAsync(store, "v1", Lifetime));
        store.TryGet("v1", out var after);
        Assert.Same(before, after);
    }

    [Fact]
    public async Task Expired_snapshot_requires_explicit_opt_in_and_lifetime_does_not_slide()
    {
        var store = new SwaggerDocumentPublicationStore(2, 10000);
        await using var services = Services(new Provider());
        await services.PublishSwaggerAsync(store, "v1", TimeSpan.FromTicks(1));
        Assert.False(store.TryGet("v1", out _));
        Assert.True(store.TryGet("v1", true, out var old));
        Assert.True(old.ExpiresAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Async_disposal_failure_prevents_publication()
    {
        var store = new SwaggerDocumentPublicationStore(2, 10000);
        var services = new ServiceCollection();
        services.AddScoped<IAsyncSwaggerProvider, DisposalFailure>();
        await using var root = services.BuildServiceProvider();
        await Assert.ThrowsAsync<InvalidOperationException>(() => root.PublishSwaggerAsync(store, "v1", Lifetime));
        Assert.False(store.TryGet("v1", out _));
    }

    private static ServiceProvider Services(Provider provider)
    {
        var services = new ServiceCollection();
        services.AddSwaggerDocumentBuilding();
        services.AddSingleton<IAsyncSwaggerProvider>(provider);
        return services.BuildServiceProvider();
    }

    private static TaskCompletionSource<bool> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static OpenApiDocument Document(string title) => new() { Info = new OpenApiInfo { Title = title, Version = "v1" }, Paths = new OpenApiPaths() };
    private sealed class Provider : IAsyncSwaggerProvider
    {
        public Func<string, string, Task<OpenApiDocument>> Generate = (_, _) => Task.FromResult(Document("original"));
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null) => Generate(documentName, host);
    }
    private sealed class DisposalFailure : IAsyncSwaggerProvider, IAsyncDisposable
    {
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null) => Task.FromResult(Document("unpublished"));
        public async ValueTask DisposeAsync() { await Task.Yield(); throw new InvalidOperationException("dispose failed"); }
    }
}
