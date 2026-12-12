using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class CatalogTests
{
    [Fact]
    public async Task Update_atomically_switches_credentials_uri_routes_and_cache_and_freezes_mutable_options()
    {
        var handler = new RecordingHandler(() => Response("""{"openapi":"3.0.3","info":{"title":"Orders","version":"1"},"paths":{"/items":{"get":{"responses":{"200":{"description":"ok"}}}}}}"""));
        using var catalog = Create(handler, "old", merge: true);
        var old = await catalog.MergeAsync();
        Assert.Contains("https://old.gateway/", Text(old));
        await catalog.GetDocumentAsync("orders");
        Assert.Single(handler.Requests);
        SwaggerAggregationOptions? captured = null;
        var info = catalog.Update(options => { Configure(options, "new"); captured = options; }, options => Merge(options, "new"), 1);
        captured!.Services["orders"].DocumentUri = new Uri("https://attacker.invalid/");
        captured.Services["orders"].Headers["Authorization"] = "Bearer mutated";
        captured.Services.Clear();
        Assert.Equal(2, info.Revision);
        Assert.Equal(new[] { "orders" }, info.ServiceIds);
        Assert.True(info.MergeEnabled);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)info.ServiceIds)[0] = "mutated");
        var changed = await catalog.MergeAsync();
        Assert.Contains("https://new.gateway/", Text(changed));
        var paths = JsonNode.Parse(Text(changed))!["paths"]!.AsObject();
        Assert.NotNull(paths["/new/items"]);
        Assert.False(paths.ContainsKey("/old/items"));
        var requests = handler.Requests.ToArray();
        Assert.Equal(2, requests.Length);
        Assert.Equal("old.internal", requests[0].Uri.Host);
        Assert.Equal("Bearer old", requests[0].Headers["Authorization"]);
        Assert.Equal("new.internal", requests[1].Uri.Host);
        Assert.Equal("Bearer new", requests[1].Headers["Authorization"]);
        await catalog.GetDocumentAsync("orders");
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Invalid_candidate_preserves_current_version_cache_and_merge_rules()
    {
        var handler = new RecordingHandler(() => Response());
        using var catalog = Create(handler, "old", merge: true);
        await catalog.GetDocumentAsync("orders");
        Assert.Throws<ArgumentException>(() => catalog.Update(options => Configure(options, "new"), options =>
        { Merge(options, "new"); options.Services["missing"] = new SwaggerMergeRoute { Namespace = "missing" }; }));
        Assert.Throws<ArgumentException>(() => catalog.Update(options =>
        { Configure(options, "new"); options.Services["orders"].Headers["Authorization"] = "secret\r\nInjected: secret"; }));
        Assert.Equal(1, catalog.Current.Revision);
        Assert.Contains("https://old.gateway/", Text(await catalog.MergeAsync()));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Concurrent_discovery_cannot_publish_a_stale_candidate_or_overwrite_a_newer_version()
    {
        var handler = new RecordingHandler(() => Response());
        using var catalog = Create(handler);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var stale = Task.Run(() => Assert.Throws<SwaggerAggregationConfigurationConflictException>(() => catalog.Update(options =>
        { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(5))); Configure(options, "stale"); })));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        try { catalog.Update(options => Configure(options, "winner")); }
        finally { release.Set(); }
        var conflict = await stale;
        Assert.Equal(1, conflict.ExpectedRevision); Assert.Equal(2, conflict.ActualRevision);
        Assert.Throws<SwaggerAggregationConfigurationConflictException>(() => catalog.Update(_ => throw new Exception("must not execute"), expectedRevision: 1));
        await catalog.GetDocumentAsync("orders");
        Assert.Equal("winner.internal", Assert.Single(handler.Requests).Uri.Host);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Old_inflight_fetch_or_merge_is_cancelled_and_cannot_return_a_revoked_result(bool merge)
    {
        var entered = Signal();
        var cancelled = Signal();
        var handler = new RecordingHandler(async (request, token) =>
        {
            if (request.RequestUri!.Host == "old.internal")
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            }
            return Response();
        });
        using var catalog = Create(handler, "old", merge: true);
        var pending = merge ? catalog.MergeAsync() : catalog.GetDocumentAsync("orders");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        catalog.Update(options => Configure(options, "new"), options => Merge(options, "new"));
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SwaggerAggregationFailure.ConfigurationChanged, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => pending)).Failure);
        Assert.Contains("https://new.gateway/", Text(await catalog.MergeAsync()));
        Assert.Equal(new[] { "old.internal", "new.internal" }, handler.Requests.Select(request => request.Uri.Host));
    }

    [Fact]
    public async Task Merge_pins_every_source_to_one_version_and_does_not_continue_with_new_routes_after_switch()
    {
        var entered = Signal(); var release = Signal();
        var handler = new RecordingHandler(async (request, _) =>
        {
            if (request.RequestUri!.Host == "old-b.internal") { entered.TrySetResult(); await release.Task; }
            return Response();
        });
        using var catalog = Create(handler, "old", merge: true, twoServices: true);
        var pending = catalog.MergeAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        catalog.Update(options => Configure(options, "new", twoServices: true), options => Merge(options, "new", twoServices: true));
        release.SetResult();
        Assert.Equal(SwaggerAggregationFailure.ConfigurationChanged, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => pending)).Failure);
        var current = await catalog.MergeAsync();
        Assert.Contains("new.gateway", Text(current));
        Assert.Equal(new[] { "old.internal", "old-b.internal", "new.internal", "new-b.internal" }, handler.Requests.Select(request => request.Uri.Host));
    }

    [Fact]
    public async Task Clearing_the_catalog_revokes_warm_documents_and_disables_merge_without_a_network_request()
    {
        var handler = new RecordingHandler(() => Response());
        using var catalog = Create(handler, merge: true);
        await catalog.GetDocumentAsync("orders");
        var current = catalog.Update(_ => { });
        Assert.Empty(current.ServiceIds); Assert.False(current.MergeEnabled);
        Assert.Equal(SwaggerAggregationFailure.UnknownService, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => catalog.GetDocumentAsync("orders"))).Failure);
        Assert.Equal(SwaggerAggregationFailure.MergeDisabled, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => catalog.MergeAsync())).Failure);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Admission_is_bounded_and_returns_busy_instead_of_retaining_unlimited_old_snapshots()
    {
        var release = Signal();
        var handler = new RecordingHandler(async (_, _) => { await release.Task; return Response(); });
        using var catalog = Create(handler);
        var pending = new List<Task<SwaggerAggregatedDocument>>();
        for (var i = 0; i < 16; i++)
        {
            pending.Add(catalog.GetDocumentAsync("orders"));
            catalog.Update(options => Configure(options, "version" + i));
        }
        try
        {
            Assert.Equal(SwaggerAggregationFailure.Busy, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => catalog.GetDocumentAsync("orders"))).Failure);
            Assert.Equal(16, handler.Requests.Count);
        }
        finally { release.SetResult(); }
        foreach (var task in pending)
            Assert.Equal(SwaggerAggregationFailure.ConfigurationChanged, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => task)).Failure);
        await catalog.GetDocumentAsync("orders");
        Assert.Equal(17, handler.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Caller_cancellation_and_internal_timeout_remain_distinct(bool caller)
    {
        var entered = Signal();
        var handler = new RecordingHandler(async (_, token) => { entered.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); return Response(); });
        using var catalog = Create(handler, timeout: caller ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(100));
        using var cancellation = new CancellationTokenSource();
        var pending = catalog.GetDocumentAsync("orders", cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (caller)
        {
            cancellation.Cancel();
            catalog.Update(_ => { });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }
        else Assert.Equal(SwaggerAggregationFailure.Timeout, (await Assert.ThrowsAsync<SwaggerDocumentAggregationException>(() => pending)).Failure);
    }

    [Fact]
    public async Task Shared_transport_survives_updates_and_is_disposed_once_with_catalog()
    {
        var handler = new DisposableHandler();
        var catalog = Create(handler);
        await catalog.GetDocumentAsync("orders");
        for (var i = 0; i < 40; i++) catalog.Update(options => Configure(options, "next"));
        Assert.Equal(0, handler.DisposeCount);
        await catalog.GetDocumentAsync("orders");
        catalog.Dispose(); catalog.Dispose();
        Assert.Equal(1, handler.DisposeCount);
        Assert.Throws<ObjectDisposedException>(() => catalog.Current);
        Assert.Throws<ObjectDisposedException>(() => catalog.Update(_ => { }));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => catalog.GetDocumentAsync("orders"));
    }

    [Fact]
    public void Registration_is_mutually_exclusive_and_rejects_oversized_catalog_before_partial_registration()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() => services.AddReloadableSwaggerDocumentAggregation(options =>
        { for (var i = 0; i < 33; i++) options.Services.Add("s" + i, new SwaggerAggregationService { DocumentUri = new Uri("https://service.internal/spec") }); }));
        Assert.Empty(services);
        services.AddReloadableSwaggerDocumentAggregation(_ => { });
        Assert.Throws<InvalidOperationException>(() => services.AddSwaggerDocumentAggregation(_ => { }));
        Assert.Throws<InvalidOperationException>(() => services.AddReloadableSwaggerDocumentAggregation(_ => { }));
        Assert.Throws<InvalidOperationException>(() => services.AddSwaggerDocumentMerge(_ => { }));
        using var provider = services.BuildServiceProvider();
        Assert.Same(provider.GetRequiredService<SwaggerAggregationCatalog>(), provider.GetRequiredService<ISwaggerDocumentAggregator>());
        Assert.Same(provider.GetRequiredService<SwaggerAggregationCatalog>(), provider.GetRequiredService<ISwaggerDocumentMerger>());
        var fixedServices = new ServiceCollection(); fixedServices.AddSwaggerDocumentAggregation(_ => { });
        Assert.Throws<InvalidOperationException>(() => fixedServices.AddReloadableSwaggerDocumentAggregation(_ => { }));
    }

    private static SwaggerAggregationCatalog Create(HttpMessageHandler handler, string version = "old", bool merge = false, bool twoServices = false, TimeSpan? timeout = null)
    {
        var options = new SwaggerAggregationOptions(); Configure(options, version, twoServices);
        if (timeout.HasValue) options.Timeout = timeout.Value;
        var configuration = new AggregationConfiguration(options);
        var rules = new SwaggerMergeOptions();
        if (merge) Merge(rules, version, twoServices);
        return new SwaggerAggregationCatalog(configuration, merge ? new MergeConfiguration(rules, configuration) : null,
            new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan });
    }

    internal static void Configure(SwaggerAggregationOptions options, string version, bool twoServices = false)
    {
        var service = new SwaggerAggregationService { DocumentUri = new Uri($"https://{version}.internal/openapi.json") };
        service.Headers["Authorization"] = "Bearer " + version;
        options.Services.Add("orders", service);
        if (twoServices) options.Services.Add("inventory", new SwaggerAggregationService { DocumentUri = new Uri($"https://{version}-b.internal/openapi.json") });
    }
    internal static void Merge(SwaggerMergeOptions options, string version, bool twoServices = false)
    {
        options.GatewayServer = new Uri($"https://{version}.gateway/");
        options.Services.Add("orders", new SwaggerMergeRoute { Namespace = version, PathPrefix = "/" + version });
        if (twoServices) options.Services.Add("inventory", new SwaggerMergeRoute { Namespace = version + "b", PathPrefix = "/" + version + "b" });
    }
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static string Text(SwaggerAggregatedDocument document) => Encoding.UTF8.GetString(document.GetContent());
    private sealed class DisposableHandler : HttpMessageHandler
    {
        internal int DisposeCount;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(Response());
        protected override void Dispose(bool disposing) { if (disposing) Interlocked.Increment(ref DisposeCount); base.Dispose(disposing); }
    }
}
