using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CacheInvalidationTests
{
    [Fact]
    public void Notifications_only_evict_the_exact_key_and_ignore_replays()
    {
        var count = new GenerationCounter();
        using var app = CacheTests.CreateServices(count);
        var provider = app.GetRequiredService<ISwaggerProvider>();
        var invalidator = app.GetRequiredService<SwaggerCacheInvalidator>();
        void ReadAll()
        {
            provider.GetSwagger("v1", "api", "/a");
            provider.GetSwagger("v1", "api", "/b");
            provider.GetSwagger("v1", "other", "/a");
            provider.GetSwagger("v2", "api", "/a");
            provider.GetSwagger("v1");
        }

        ReadAll();
        var change = new SwaggerCacheInvalidation("v1", 7, "api", "/a");
        Assert.True(invalidator.Apply(change));
        ReadAll();
        Assert.Equal(6, count.Calls);
        Assert.False(invalidator.Apply(change));
        Assert.False(invalidator.Apply(change with { Version = 6 }));
        ReadAll();
        Assert.Equal(6, count.Calls);
        Assert.True(invalidator.Apply(new SwaggerCacheInvalidation("v1", 1)));
        Assert.True(invalidator.Apply(change with { Version = 8 }));
        ReadAll();
        Assert.Equal(8, count.Calls);
    }

    [Fact]
    public async Task Invalidated_inflight_requests_can_finish_but_neither_they_nor_refreshes_can_repopulate()
    {
        const string json = """{"openapi":"3.0.1","info":{"title":"old","version":"v1"},"paths":{}}""";
        using var app = CacheTests.CreateServices(new GenerationCounter());
        var cache = app.GetRequiredService<SwaggerDocumentCache>();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = cache.GetAsync("v1", null, null, 42, () => pending.Task);
        var refresh = cache.RefreshAsync("v1", null, null, 42, () => pending.Task, default);
        var other = cache.RefreshAsync("v1", "other", null, 42, () => pending.Task, default);
        app.GetRequiredService<SwaggerCacheInvalidator>().Apply(new SwaggerCacheInvalidation("v1", 2));
        pending.SetResult(json);
        Assert.Equal("old", (await read).Info.Title);
        Assert.False(await refresh);
        Assert.True(await other);
        var current = await cache.GetAsync("v1", null, null, 42, () => Task.FromResult(json.Replace("old", "new")));
        Assert.Equal("new", current.Info.Title);
    }

    [Fact]
    public async Task Two_hosts_exchange_serialized_messages_and_can_retry_after_a_failed_send()
    {
        var a = new GenerationCounter();
        var b = new GenerationCounter();
        using var first = CacheTests.CreateServices(a);
        using var second = CacheTests.CreateServices(b);
        var sender = first.GetRequiredService<SwaggerCacheInvalidator>();
        var receiver = second.GetRequiredService<SwaggerCacheInvalidator>();
        var change = new SwaggerCacheInvalidation("v1", 3, "server", "/api");
        void ReadBoth()
        {
            first.GetRequiredService<ISwaggerProvider>().GetSwagger("v1", "server", "/api");
            second.GetRequiredService<ISwaggerProvider>().GetSwagger("v1", "server", "/api");
        }
        ReadBoth();
        await Assert.ThrowsAsync<IOException>(() => sender.PublishAsync(change, (_, _) => throw new IOException()));
        ReadBoth();
        Assert.Equal((2, 1), (a.Calls, b.Calls));

        using var cancel = new CancellationTokenSource();
        await sender.PublishAsync(change, (message, token) =>
        {
            Assert.Equal(cancel.Token, token);
            var copy = JsonSerializer.Deserialize<SwaggerCacheInvalidation>(JsonSerializer.Serialize(message));
            Assert.False(sender.Apply(copy));
            Assert.True(receiver.Apply(copy));
            return Task.CompletedTask;
        }, cancel.Token);
        ReadBoth();
        Assert.Equal((2, 2), (a.Calls, b.Calls));

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.PublishAsync(change with { Version = 4 }, (_, _) => throw new InvalidOperationException(), cancel.Token));
        ReadBoth();
        Assert.Equal((2, 2), (a.Calls, b.Calls));
    }

    [Fact]
    public void Invalid_targets_do_not_consume_the_bounded_version_window()
    {
        using var app = CacheTests.CreateServices(new GenerationCounter(),
            customize: services => services.Configure<SwaggerCachingOptions>(o => o.Capacity = 2));
        var invalidator = app.GetRequiredService<SwaggerCacheInvalidator>();
        var first = new SwaggerCacheInvalidation("v1", 12);
        Assert.True(invalidator.Apply(first));
        Assert.True(invalidator.Apply(new SwaggerCacheInvalidation("v2", 5)));
        Assert.Throws<ArgumentException>(() => invalidator.Apply(new SwaggerCacheInvalidation("", 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => invalidator.Apply(new SwaggerCacheInvalidation("v3", 0)));
        Assert.False(invalidator.Apply(first));
        Assert.True(invalidator.Apply(new SwaggerCacheInvalidation("v1", 1, "other")));
        Assert.True(invalidator.Apply(first));
    }
}
