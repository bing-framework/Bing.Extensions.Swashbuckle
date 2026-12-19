using System.Diagnostics.Metrics;
using System.Text;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CacheRefreshTests
{
    private const string Json = "{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"温度\",\"version\":\"v1\"},\"paths\":{}}";

    [Fact]
    public async Task Hosted_warmup_and_named_refresh_use_exact_keys_and_retry()
    {
        var count = new GenerationCounter { FailNext = true };
        using var services = CacheTests.CreateServices(count, customize: s => s.AddSwaggerDocumentRefresh(o =>
        {
            o.AddCache("v1", "test", "/api");
            o.RetryCount = 1;
            o.RetryDelay = TimeSpan.FromMilliseconds(1);
        }));
        var hosted = services.GetServices<IHostedService>().Single();
        await hosted.StartAsync(default);
        var manager = services.GetRequiredService<SwaggerDocumentRefreshManager>();
        var status = manager.GetStatus("v1");
        Assert.Equal(SwaggerRefreshOutcome.Succeeded, status.Outcome);
        Assert.Equal(2, status.Attempts);
        Assert.NotNull(status.LastSucceededAt);
        Assert.Equal(nameof(InvalidOperationException), status.LastFailureType);
        var provider = services.GetRequiredService<ISwaggerProvider>();
        provider.GetSwagger("v1", "test", "/api");
        Assert.Equal(2, count.Calls);
        provider.GetSwagger("v1");
        Assert.Equal(3, count.Calls);
        Assert.True(await manager.RefreshAsync("v1"));
        Assert.Equal(4, count.Calls);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => manager.RefreshAsync("missing"));
        await hosted.StopAsync(default);
    }

    [Fact]
    public async Task Failed_cache_refresh_preserves_existing_snapshot_and_suppresses_stale_completions()
    {
        using var cache = new SwaggerDocumentCache();
        Task<bool> Refresh(Func<Task<string>> generate) => cache.RefreshAsync("v1", null, null, 1, generate, default);
        Assert.True(await Refresh(() => Task.FromResult(Json)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Refresh(() => throw new InvalidOperationException()));
        Task<OpenApiDocument> Read() => cache.GetAsync("v1", null, null, 1, () => throw new InvalidOperationException());
        Assert.Equal("温度", (await Read()).Info.Title);
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Refresh(() => pending.Task);
        Assert.True(await Refresh(() => Task.FromResult(Json.Replace("温度", "newer"))));
        pending.SetResult(Json);
        Assert.False(await first);
        Assert.Equal("newer", (await Read()).Info.Title);
    }

    [Fact]
    public void Refresh_configuration_rejects_duplicates_excessive_retries_and_missing_dependencies()
    {
        var options = new SwaggerDocumentRefreshOptions();
        options.AddCache("v1");
        Assert.Throws<ArgumentException>(() => options.AddCache("v1", jobName: "other"));
        Assert.Throws<ArgumentException>(() => options.AddPublication("v1", TimeSpan.FromMinutes(1)));
        options.AddPublication("v1", TimeSpan.FromMinutes(1), jobName: "published");
        Assert.Throws<ArgumentException>(() => options.AddPublication("v1", TimeSpan.FromMinutes(2), jobName: "duplicate"));
        options.RetryCount = 11;
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        options.RetryCount = 0;
        options.Interval = TimeSpan.Zero;
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
        using var root = new ServiceCollection().AddSwaggerDocumentRefresh(o => o.AddCache("v1")).BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => root.GetRequiredService<SwaggerDocumentRefreshManager>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Retry_is_bounded_and_cancellation_interrupts_backoff(bool cancel)
    {
        var provider = new PendingProvider();
        provider.Next.SetException(new InvalidOperationException());
        var services = new ServiceCollection();
        services.AddSingleton(new SwaggerDocumentPublicationStore(2, 51200));
        services.AddSingleton<IAsyncSwaggerProvider>(provider);
        services.AddSwaggerDocumentRefresh(o =>
        {
            o.AddPublication("v1", TimeSpan.FromMinutes(1));
            o.RetryCount = 2;
            o.RetryDelay = cancel ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(1);
        });
        using var root = services.BuildServiceProvider();
        var manager = root.GetRequiredService<SwaggerDocumentRefreshManager>();
        using var cts = new CancellationTokenSource();
        var refresh = manager.RefreshAsync("v1", cts.Token);
        if (cancel)
        {
            await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        else Assert.False(await refresh);
        var status = manager.GetStatus("v1");
        Assert.Equal(cancel ? 1 : 3, status.Attempts);
        Assert.Equal(cancel ? SwaggerRefreshOutcome.Canceled : SwaggerRefreshOutcome.Failed, status.Outcome);
    }

    [Fact]
    public async Task Publication_rejects_overlap_and_keeps_last_success_on_failure_and_cancellation()
    {
        var provider = new PendingProvider();
        var services = new ServiceCollection();
        var store = new SwaggerDocumentPublicationStore(2, 51200);
        services.AddSingleton(store);
        services.AddSingleton<IAsyncSwaggerProvider>(provider);
        services.AddSwaggerDocumentRefresh(o => { o.RunOnStartup = false; o.AddPublication("v1", TimeSpan.FromMinutes(1)); });
        using var root = services.BuildServiceProvider();
        var manager = root.GetRequiredService<SwaggerDocumentRefreshManager>();
        var first = manager.RefreshAsync("v1");
        Assert.Equal(SwaggerRefreshOutcome.Running, manager.GetStatus("v1").Outcome);
        Assert.False(await manager.RefreshAsync("v1"));
        provider.Next.SetResult(PendingProvider.Document());
        Assert.True(await first);
        Assert.True(store.TryGet("v1", out var current));
        provider.Next = new();
        provider.Next.SetException(new InvalidOperationException("private"));
        Assert.False(await manager.RefreshAsync("v1"));
        Assert.Equal(SwaggerRefreshOutcome.Failed, manager.GetStatus("v1").Outcome);
        Assert.Equal(nameof(InvalidOperationException), manager.GetStatus("v1").LastFailureType);
        provider.Next = new();
        using var cancel = new CancellationTokenSource();
        var pending = manager.RefreshAsync("v1", cancel.Token);
        cancel.Cancel();
        provider.Next.SetResult(PendingProvider.Document());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(SwaggerRefreshOutcome.Canceled, manager.GetStatus("v1").Outcome);
        Assert.True(store.TryGet("v1", out var retained));
        Assert.Same(current, retained);
    }

    [Fact]
    public async Task Periodic_refresh_starts_without_startup_build_and_stops_with_host()
    {
        var provider = new PendingProvider();
        var services = new ServiceCollection();
        services.AddSingleton(new SwaggerDocumentPublicationStore(2, 51200));
        services.AddSingleton<IAsyncSwaggerProvider>(provider);
        services.AddSwaggerDocumentRefresh(o =>
        {
            o.RunOnStartup = false;
            o.Interval = TimeSpan.FromMilliseconds(25);
            o.AddPublication("v1", TimeSpan.FromMinutes(1));
        });
        using var root = services.BuildServiceProvider();
        var hosted = root.GetServices<IHostedService>().Single();
        await hosted.StartAsync(default);
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stop = hosted.StopAsync(default);
        provider.Next.SetResult(PendingProvider.Document());
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(root.GetRequiredService<SwaggerDocumentPublicationStore>().TryGet("v1", out _));
        Assert.Equal(SwaggerRefreshOutcome.Canceled, root.GetRequiredService<SwaggerDocumentRefreshManager>().GetStatus("v1").Outcome);
    }

    private sealed class PendingProvider : IAsyncSwaggerProvider
    {
        public TaskCompletionSource<OpenApiDocument> Next = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static OpenApiDocument Document() => new() { Info = new OpenApiInfo { Title = "test", Version = "v1" }, Paths = new OpenApiPaths() };
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        {
            Started.TrySetResult(true);
            return Next.Task;
        }
    }

    [Fact]
    public async Task Metrics_are_opt_in_and_distinguish_coalesced_requests_from_warm_hits()
    {
        var events = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var gauges = new Dictionary<string, long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        {
            if (instrument.Meter.Name == "Bing.Swashbuckle.Cache")
                owner.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument is ObservableGauge<long>)
                gauges[instrument.Name] = value;
            else
                events.Enqueue(instrument.Name + ":" + tags.ToArray().Single().Value);
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            Assert.True(value >= 0);
            Assert.Empty(tags.ToArray());
            events.Enqueue(instrument.Name);
        });
        listener.Start();
        var disabled = new SwaggerDocumentCache();
        await disabled.GetAsync("v1", null, null, 1, () => Task.FromResult(Json));
        Assert.Empty(events);

        using var cache = new SwaggerDocumentCache(new SwaggerCachingOptions { EnableMetrics = true }, () => DateTimeOffset.UtcNow);
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<OpenApiDocument> Read() => cache.GetAsync("v1", "host", "/base", 1, () => pending.Task);
        var first = Read();
        var waiting = Read();
        pending.SetResult(Json);
        await Task.WhenAll(first, waiting);
        await Read();
        listener.RecordObservableInstruments();
        Assert.Equal(1, gauges["swagger.cache.entries"]);
        Assert.Equal(Encoding.UTF8.GetByteCount(Json), gauges["swagger.cache.json.bytes"]);
        Assert.Single(events, e => e == "swagger.cache.requests:miss");
        Assert.Single(events, e => e == "swagger.cache.requests:wait");
        Assert.Single(events, e => e == "swagger.cache.requests:hit");
        Assert.Single(events, e => e == "swagger.cache.build.duration");
        Assert.Equal(3, events.Count(e => e == "swagger.cache.restore.duration"));
        cache.Invalidate("v1");
        listener.RecordObservableInstruments();
        Assert.Equal(0, gauges["swagger.cache.entries"]);
        Assert.Equal(0, gauges["swagger.cache.json.bytes"]);
    }

    [Theory]
    [InlineData("invalidate")]
    [InlineData("clear")]
    [InlineData("version")]
    [InlineData("cancel")]
    [InlineData("success")]
    public async Task Refresh_replaces_only_valid_current_entries_and_preserves_prior_snapshot_until_complete(string action)
    {
        var cache = new SwaggerDocumentCache();
        Task<OpenApiDocument> Read(int version = 1) => cache.GetAsync("v1", null, null, version, () => Task.FromResult(Json));
        await Read();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var refresh = cache.RefreshAsync("v1", null, null, 1, () => pending.Task, cancel.Token);
        Assert.Equal("温度", (await Read()).Info.Title);
        if (action == "invalidate") cache.Invalidate("v1");
        if (action == "clear") cache.Clear();
        if (action == "version") await Read(2);
        if (action == "cancel") cancel.Cancel();
        pending.SetResult(Json.Replace("温度", "fresh"));
        if (action == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        else Assert.Equal(action == "success", await refresh);
        Assert.Equal(action == "success" ? "fresh" : "温度", (await Read(action == "version" ? 2 : 1)).Info.Title);
    }
}
