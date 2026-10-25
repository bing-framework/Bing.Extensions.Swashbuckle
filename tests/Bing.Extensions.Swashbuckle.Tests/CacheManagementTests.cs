using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CacheManagementTests
{
    private const string Snapshot = "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"test\",\"version\":\"v1\"},\"paths\":{}}";

    [Fact]
    public async Task Hits_do_not_extend_absolute_lifetime()
    {
        var now = DateTimeOffset.UtcNow;
        var cache = new SwaggerDocumentCache(new() { EntryLifetime = TimeSpan.FromMinutes(5) }, () => now);
        var count = 0;
        Task<string> Generate() { count++; return Task.FromResult(Snapshot); }
        await cache.GetAsync("v1", null, null, 0, Generate);
        now += TimeSpan.FromMinutes(4);
        await cache.GetAsync("v1", null, null, 0, Generate);
        Assert.Equal(1, count);
        now += TimeSpan.FromMinutes(1);
        await cache.GetAsync("v1", null, null, 0, Generate);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task Capacity_evicts_least_recently_used_completed_snapshot()
    {
        var cache = new SwaggerDocumentCache(new() { Capacity = 2 }, () => DateTimeOffset.UtcNow);
        var count = 0;
        Task<string> Generate() { count++; return Task.FromResult(Snapshot); }
        foreach (var name in new[] { "a", "b", "a", "c", "a" }) await cache.GetAsync(name, null, null, 0, Generate);
        Assert.Equal(3, count);
        Assert.Equal(2, cache.Count);
        await cache.GetAsync("b", null, null, 0, Generate);
        Assert.Equal(4, count);
    }

    [Fact]
    public async Task New_explorer_version_removes_all_obsolete_keys()
    {
        var cache = new SwaggerDocumentCache();
        await cache.GetAsync("v1", "one", "/a", 1, () => Task.FromResult(Snapshot));
        await cache.GetAsync("v2", "two", "/b", 1, () => Task.FromResult(Snapshot));
        await cache.GetAsync("v1", "one", "/a", 2, () => Task.FromResult(Snapshot));
        Assert.Equal(1, cache.Count);
        await cache.GetAsync("old-request", null, null, 1, () => Task.FromResult(Snapshot));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task Clear_during_generation_does_not_repopulate_invalidated_entry()
    {
        var cache = new SwaggerDocumentCache();
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldRequest = cache.GetAsync("v1", null, null, 0, () => release.Task);
        cache.Clear();
        await cache.GetAsync("v1", null, null, 0, () => Task.FromResult(Snapshot));
        release.SetResult(Snapshot.Replace("test", "obsolete"));
        Assert.Equal("obsolete", (await oldRequest).Info.Title);
        Assert.Equal("test", (await cache.GetAsync("v1", null, null, 0, () => throw new Exception("must hit new entry"))).Info.Title);
    }

    [Fact]
    public async Task Capacity_does_not_split_inflight_requests_for_the_same_key()
    {
        var cache = new SwaggerDocumentCache(new() { Capacity = 1 }, () => DateTimeOffset.UtcNow);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        Task<string> Generate() { count++; return release.Task; }
        var a = cache.GetAsync("a", null, null, 0, Generate);
        var b = cache.GetAsync("b", null, null, 0, Generate);
        var aAgain = cache.GetAsync("a", null, null, 0, Generate);
        release.SetResult(Snapshot);
        var documents = await Task.WhenAll(a, b, aAgain);
        Assert.Equal(2, count);
        Assert.Equal(1, cache.Count);
        Assert.NotSame(documents[0], documents[2]);
    }

    [Fact]
    public void Public_control_invalidates_a_document_across_hosts_without_clearing_other_documents()
    {
        var counter = new GenerationCounter();
        using var services = CacheTests.CreateServices(counter);
        var generator = services.GetRequiredService<ISwaggerProvider>();
        var control = services.GetRequiredService<ISwaggerDocumentCache>();
        generator.GetSwagger("v1", "a"); generator.GetSwagger("v1", "b"); generator.GetSwagger("v2", "b");
        control.Invalidate("v1");
        generator.GetSwagger("v1", "a"); generator.GetSwagger("v1", "b"); generator.GetSwagger("v2", "b");
        Assert.Equal(5, counter.Calls);
        control.Clear();
        generator.GetSwagger("v2", "b");
        Assert.Equal(6, counter.Calls);
    }
}
