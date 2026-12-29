using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class TenantTests
{
    [Fact]
    public async Task Real_http_two_tenants_permissions_and_versions_are_isolated_and_auth_precedes_cache()
    {
        var state = new State();
        await using var app = await Start(state);
        using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        async Task<HttpResponseMessage> Get(string? identity, string suffix = "")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/tenant/v1" + suffix);
            if (identity != null) request.Headers.Add("X-Test-Identity", identity);
            request.Headers.Add("X-Tenant", "b"); request.Headers.Add("If-None-Match", "*");
            return await client.SendAsync(request);
        }
        using var anonymous = await Get(null);
        using var forbidden = await Get("forbidden");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(0, state.Resolutions); Assert.Equal(0, state.Builds);
        var responses = await Task.WhenAll(Get("a-reader", "?tenant=b&accessPartition=admin"), Get("b-reader"), Get("a-admin"));
        var texts = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Contains("a:reader:1:1", texts[0]); Assert.DoesNotContain("b:reader", texts[0]);
        Assert.Contains("b:reader:1:1", texts[1]); Assert.Contains("a:admin:1:1", texts[2]);
        var aSchema = JsonNode.Parse(texts[0])!["components"]!["schemas"]!["Item"]!["properties"]!.AsObject();
        var bSchema = JsonNode.Parse(texts[1])!["components"]!["schemas"]!["Item"]!["properties"]!.AsObject();
        Assert.True(aSchema.ContainsKey("aOnly")); Assert.False(aSchema.ContainsKey("bOnly")); Assert.False(aSchema.ContainsKey("adminOnly"));
        Assert.True(bSchema.ContainsKey("bOnly")); Assert.False(bSchema.ContainsKey("aOnly"));
        Assert.Contains("adminOnly", texts[2]);
        foreach (var response in responses) { Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.Equal("no-store", response.Headers.CacheControl!.ToString()); response.Dispose(); }
        var store = app.Services.GetRequiredService<SwaggerTenantDocumentStore>();
        Assert.Equal(3, store.Count); Assert.Equal(3, state.Disposed);
        using var cached = await Get("a-reader"); Assert.Equal(3, state.Builds);
        state.AuthorizationVersion = "2";
        using var updated = await Get("a-reader"); Assert.Contains("a:reader:2:1", await updated.Content.ReadAsStringAsync());
        state.ConfigurationVersion = "2";
        using var configured = await Get("a-reader"); Assert.Contains("a:reader:2:2", await configured.Content.ReadAsStringAsync());
        state.Downgraded = true;
        using var downgraded = await Get("a-admin"); Assert.DoesNotContain("adminOnly", await downgraded.Content.ReadAsStringAsync());
        state.Revoked = true; store.InvalidateTenant("a");
        using var revoked = await Get("a-reader"); Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Equal(1, store.Count);
        using var anonymousAfterWarm = await Get(null); Assert.Equal(HttpStatusCode.Unauthorized, anonymousAfterWarm.StatusCode);
        Assert.Equal(5, state.Builds);
    }

    [Fact]
    public async Task Concurrent_build_budget_includes_queued_cancellation_without_creating_a_scope()
    {
        var state = new State { Wait = true };
        await using var provider = Provider(state, configure: o => o.MaximumConcurrentBuilds = 1);
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        var first = store.GetDocumentAsync(Tenant("a"), "v1");
        await state.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource();
        var second = store.GetDocumentAsync(Tenant("b"), "v1", cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(1, state.Builds);
        state.Release.TrySetResult(); await first;
        Assert.Equal(1, state.Disposed); Assert.Equal(1, store.Count);
    }

    [Fact]
    public async Task Total_bytes_evict_across_partitions_before_entry_count_limit()
    {
        var state = new State();
        await using var provider = Provider(state, configure: o => { o.MaximumEntries = 20; o.MaximumTotalBytes = 2048; });
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        for (var i = 0; i < 12; i++) await store.GetDocumentAsync(Tenant("tenant" + i), "v1");
        Assert.InRange(store.Count, 1, 11); Assert.InRange(store.CachedBytes, 1, 2048);
    }

    [Fact]
    public async Task Capacity_expiry_mutation_and_failures_do_not_cross_tenant_boundaries()
    {
        var state = new State(); var clock = new ManualClock();
        await using var provider = Provider(state, clock, o => o.MaximumEntries = 2);
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        var a = Tenant("a"); var b = Tenant("b"); var c = Tenant("c");
        var first = await store.GetDocumentAsync(a, "v1");
        var copy = first.GetContent(); copy[0] = 0;
        state.LastContent![0] = 0;
        Assert.Equal((byte)'{', (await store.GetDocumentAsync(a, "v1")).GetContent()[0]);
        await store.GetDocumentAsync(b, "v1"); await store.GetDocumentAsync(c, "v1");
        Assert.Equal(2, store.Count);
        Assert.InRange(store.CachedBytes, 1, 4096);
        clock.Advance(TimeSpan.FromMinutes(2)); state.Fail = true;
        var failure = await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => store.GetDocumentAsync(b, "v1"));
        Assert.Equal(SwaggerTenantDocumentFailure.SourceFailed, failure.Failure);
        state.Fail = false;
        await store.GetDocumentAsync(a, "v1");
        Assert.Equal(1, store.Count); Assert.Equal(state.Builds, state.Disposed);
        store.Clear(); Assert.Equal(0, store.CachedBytes);
    }

    [Fact]
    public async Task Revocation_during_build_prevents_return_and_publish_even_after_scope_disposal()
    {
        var state = new State { Wait = true };
        await using var provider = Provider(state);
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        var pending = store.GetDocumentAsync(Tenant("a"), "v1");
        await state.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        store.InvalidateTenant("a"); state.Release.TrySetResult();
        var error = await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => pending);
        Assert.Equal(SwaggerTenantDocumentFailure.RevokedDuringBuild, error.Failure);
        Assert.Equal(0, store.Count); Assert.Equal(1, state.Disposed);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task Tenant_invalidation_only_revokes_matching_running_and_queued_builds(int parallelism, bool clear)
    {
        var state = new State { Wait = true };
        await using var provider = Provider(state, configure: o => o.MaximumConcurrentBuilds = parallelism);
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        var first = store.GetDocumentAsync(Tenant("a"), "v1");
        await state.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var other = store.GetDocumentAsync(Tenant("b"), "v1");
        var second = store.GetDocumentAsync(new SwaggerTenantContext("a", "admin", "2", "2"), "v1");
        if (clear) store.Clear();
        else store.InvalidateTenant("a");
        var fresh = store.GetDocumentAsync(Tenant("a"), "v1");
        state.Release.TrySetResult();

        foreach (var pending in clear ? new[] { first, second, other } : new[] { first, second })
            Assert.Equal(SwaggerTenantDocumentFailure.RevokedDuringBuild,
                (await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => pending)).Failure);
        if (!clear)
            Assert.Same(await other, await store.GetDocumentAsync(Tenant("b"), "v1"));
        Assert.Same(await fresh, await store.GetDocumentAsync(Tenant("a"), "v1"));
        Assert.Equal(clear ? 1 : 2, store.Count);
        Assert.Equal(state.Builds, state.Disposed);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("timeout")]
    [InlineData("invalid")]
    [InlineData("oversize")]
    [InlineData("dispose")]
    public async Task Rejected_builds_release_scope_without_publishing(string fault)
    {
        var state = new State { Wait = fault is "cancel" or "timeout", Invalid = fault == "invalid", Oversize = fault == "oversize", DisposeFail = fault == "dispose" };
        await using var provider = Provider(state, configure: options =>
        {
            if (fault == "timeout") options.BuildTimeout = TimeSpan.FromMilliseconds(100);
        });
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        using var cts = new CancellationTokenSource();
        var pending = store.GetDocumentAsync(Tenant("a"), "v1", cts.Token);
        if (fault == "cancel") { await state.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cts.Cancel(); }
        if (fault == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        else
        {
            var error = await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => pending);
            Assert.Equal(fault switch { "timeout" => SwaggerTenantDocumentFailure.Timeout, "oversize" => SwaggerTenantDocumentFailure.TooLarge,
                "dispose" => SwaggerTenantDocumentFailure.SourceFailed, _ => SwaggerTenantDocumentFailure.InvalidDocument }, error.Failure);
        }
        Assert.Equal(0, store.Count); Assert.Equal(1, state.Disposed);
    }

    [Fact]
    public async Task Unknown_document_and_precancel_never_resolve_source()
    {
        var state = new State(); await using var provider = Provider(state);
        var store = provider.GetRequiredService<SwaggerTenantDocumentStore>();
        var error = await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => store.GetDocumentAsync(Tenant("a"), "https://attacker.invalid"));
        Assert.Equal(SwaggerTenantDocumentFailure.UnknownDocument, error.Failure);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetDocumentAsync(Tenant("a"), "v1", cts.Token));
        Assert.Equal(0, state.Builds); Assert.Equal(0, state.Disposed);
    }

    [Fact]
    public async Task Notification_targets_one_partition_then_one_document_then_the_tenant()
    {
        await using var app = Provider(new State(), configure: o => o.DocumentNames.Add("v2"));
        var store = app.GetRequiredService<SwaggerTenantDocumentStore>();
        var notifications = app.GetRequiredService<SwaggerTenantCacheInvalidator>();
        var reader = Tenant("a");
        var admin = new SwaggerTenantContext("a", "admin", "1", "1");
        var changed = new SwaggerTenantContext("a", "reader", "2", "1");
        var config = new SwaggerTenantContext("a", "reader", "1", "2");
        var a = await store.GetDocumentAsync(reader, "v1");
        var a2 = await store.GetDocumentAsync(reader, "v2");
        var privileged = await store.GetDocumentAsync(admin, "v1");
        var newer = await store.GetDocumentAsync(changed, "v1");
        var otherConfig = await store.GetDocumentAsync(config, "v1");
        var b = await store.GetDocumentAsync(Tenant("b"), "v1");
        var before = store.CachedBytes;
        var exact = new SwaggerTenantCacheInvalidation("a", 7, "v1", reader);
        Assert.True(notifications.Apply(exact));
        Assert.Equal(before - a.GetContent().Length, store.CachedBytes);
        var fresh = await store.GetDocumentAsync(reader, "v1");
        Assert.NotSame(a, fresh);
        Assert.False(notifications.Apply(exact));
        Assert.False(notifications.Apply(exact with { Version = 6 }));
        Assert.Same(fresh, await store.GetDocumentAsync(reader, "v1"));
        Assert.Same(privileged, await store.GetDocumentAsync(admin, "v1"));
        Assert.Same(newer, await store.GetDocumentAsync(changed, "v1"));
        Assert.Same(otherConfig, await store.GetDocumentAsync(config, "v1"));
        Assert.True(notifications.Apply(new SwaggerTenantCacheInvalidation("a", 1, "v1")));
        Assert.Equal(2, store.Count);
        Assert.Same(a2, await store.GetDocumentAsync(reader, "v2"));
        Assert.True(notifications.Apply(new SwaggerTenantCacheInvalidation("a", 1)));
        Assert.Equal(1, store.Count);
        Assert.Same(b, await store.GetDocumentAsync(Tenant("b"), "v1"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Notification_revokes_matching_queued_and_active_builds_only(int parallelism)
    {
        var state = new State { Wait = true };
        await using var app = Provider(state, configure: o =>
        {
            o.MaximumConcurrentBuilds = parallelism;
            o.DocumentNames.Add("v2");
        });
        var store = app.GetRequiredService<SwaggerTenantDocumentStore>();
        var partition = Tenant("a");
        var admin = new SwaggerTenantContext("a", "admin", "1", "1");
        var active = store.GetDocumentAsync(partition, "v1");
        await state.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var other = store.GetDocumentAsync(admin, "v1");
        var v2 = store.GetDocumentAsync(partition, "v2");
        var queued = store.GetDocumentAsync(partition, "v1");
        app.GetRequiredService<SwaggerTenantCacheInvalidator>().Apply(new("a", 5, "v1", partition));
        var fresh = store.GetDocumentAsync(partition, "v1");
        state.Release.TrySetResult();
        foreach (var stale in new[] { active, queued })
            Assert.Equal(SwaggerTenantDocumentFailure.RevokedDuringBuild,
                (await Assert.ThrowsAsync<SwaggerTenantDocumentException>(() => stale)).Failure);
        Assert.Same(await other, await store.GetDocumentAsync(admin, "v1"));
        Assert.Same(await v2, await store.GetDocumentAsync(partition, "v2"));
        Assert.Same(await fresh, await store.GetDocumentAsync(partition, "v1"));
        Assert.Equal(4, state.Builds);
        Assert.Equal(state.Builds, state.Disposed);
    }

    [Fact]
    public async Task Notification_is_broadcast_once_and_received_without_echoing_or_crossing_tenants()
    {
        await using var a = Provider(new State());
        await using var b = Provider(new State());
        var sender = a.GetRequiredService<SwaggerTenantCacheInvalidator>();
        var receiver = b.GetRequiredService<SwaggerTenantCacheInvalidator>();
        var local = a.GetRequiredService<SwaggerTenantDocumentStore>();
        var remote = b.GetRequiredService<SwaggerTenantDocumentStore>();
        await local.GetDocumentAsync(Tenant("a"), "v1");
        await remote.GetDocumentAsync(Tenant("a"), "v1");
        var untouched = await remote.GetDocumentAsync(Tenant("b"), "v1");
        var messages = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        await sender.PublishAsync(new("a", 4, "v1", Tenant("a")), (message, token) =>
            messages.Writer.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(message), token).AsTask());
        Assert.Equal(0, local.Count);
        Assert.Equal(2, remote.Count);
        Assert.True(messages.Reader.TryRead(out var data));
        var received = JsonSerializer.Deserialize<SwaggerTenantCacheInvalidation>(data)!;
        Assert.True(receiver.Apply(received));
        Assert.False(receiver.Apply(received));
        Assert.False(sender.Apply(received));
        Assert.Equal(1, remote.Count);
        Assert.Same(untouched, await remote.GetDocumentAsync(Tenant("b"), "v1"));
        Assert.False(messages.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Notification_rejects_inconsistent_scope_before_invalidating_or_sending()
    {
        await using var app = Provider(new State());
        var store = app.GetRequiredService<SwaggerTenantDocumentStore>();
        var notifications = app.GetRequiredService<SwaggerTenantCacheInvalidator>();
        var cached = await store.GetDocumentAsync(Tenant("a"), "v1");
        Assert.Throws<ArgumentException>(() => notifications.Apply(new("a", 1, "v1", Tenant("b"))));
        Assert.Throws<ArgumentException>(() => notifications.Apply(new("a", 1, null, Tenant("a"))));
        Assert.Throws<ArgumentException>(() => notifications.Apply(new("a", 1, "unknown")));
        Assert.Throws<ArgumentOutOfRangeException>(() => notifications.Apply(new("a", 0)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            notifications.PublishAsync(new("", 1), (_, _) => throw new InvalidOperationException()));
        Assert.Same(cached, await store.GetDocumentAsync(Tenant("a"), "v1"));
    }

    private static SwaggerTenantContext Tenant(string id) => new(id, "reader", "1", "1");
    private static ServiceProvider Provider(State state, TimeProvider? clock = null, Action<SwaggerTenantDocumentOptions>? configure = null)
    {
        var services = new ServiceCollection(); services.AddSingleton(state);
        if (clock != null) services.AddSingleton(clock);
        services.AddScoped<ISwaggerTenantDocumentSource, Source>();
        services.AddSwaggerTenantDocuments(o => { o.DocumentNames.Add("v1"); o.MaximumDocumentBytes = 2048; o.MaximumTotalBytes = 4096; configure?.Invoke(o); });
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static async Task<WebApplication> Start(State state)
    {
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Services.AddSingleton(state);
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, Authentication>("test", _ => { });
        builder.Services.AddAuthorization(o => o.AddPolicy("documents", policy => policy.RequireAuthenticatedUser().RequireClaim("documents", "read")));
        builder.Services.AddScoped<ISwaggerTenantContextResolver, Resolver>(); builder.Services.AddScoped<ISwaggerTenantDocumentSource, Source>();
        builder.Services.AddSwaggerTenantDocuments(o => o.DocumentNames.Add("v1"));
        var app = builder.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapSwaggerTenantDocuments("documents");
        await app.StartAsync(); return app;
    }

    private sealed class State
    {
        internal int Builds, Disposed, Resolutions;
        internal bool Revoked, Downgraded, Fail, Wait, Invalid, Oversize, DisposeFail;
        internal string AuthorizationVersion = "1", ConfigurationVersion = "1";
        internal byte[]? LastContent;
        internal TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class Source(State state) : ISwaggerTenantDocumentSource, IAsyncDisposable
    {
        public async Task<byte[]> BuildAsync(SwaggerTenantContext tenant, string documentName, CancellationToken token)
        {
            Interlocked.Increment(ref state.Builds); state.Entered.TrySetResult();
            if (state.Wait) await state.Release.Task.WaitAsync(token);
            if (state.Fail) throw new InvalidOperationException("private source detail");
            var title = $"{tenant.TenantId}:{tenant.AccessPartition}:{tenant.AuthorizationVersion}:{tenant.ConfigurationVersion}";
            var document = JsonNode.Parse(TestDocuments.OpenApi.Replace("Orders", title))!;
            document["paths"]!["/items"] = JsonNode.Parse("""{"get":{"responses":{"200":{"description":"OK","content":{"application/json":{"schema":{"$ref":"#/components/schemas/Item"}}}}}}}""");
            var properties = new JsonObject { [tenant.TenantId + "Only"] = new JsonObject { ["type"] = "string" } };
            if (tenant.AccessPartition == "admin") properties["adminOnly"] = new JsonObject { ["type"] = "string" };
            document["components"] = new JsonObject { ["schemas"] = new JsonObject { ["Item"] = new JsonObject { ["type"] = "object", ["properties"] = properties } } };
            var bytes = Encoding.UTF8.GetBytes(state.Invalid ? "invalid" : state.Oversize ? new string('x', 4096) : document.ToJsonString());
            state.LastContent = bytes; return bytes;
        }
        public async ValueTask DisposeAsync() { await Task.Yield(); Interlocked.Increment(ref state.Disposed); if (state.DisposeFail) throw new InvalidOperationException("private disposal detail"); }
    }
    private sealed class Resolver(State state) : ISwaggerTenantContextResolver
    {
        public ValueTask<SwaggerTenantContext?> ResolveAsync(HttpContext context, CancellationToken token)
        {
            Interlocked.Increment(ref state.Resolutions);
            if (state.Revoked) return ValueTask.FromResult<SwaggerTenantContext?>(null);
            return ValueTask.FromResult<SwaggerTenantContext?>(new SwaggerTenantContext(context.User.FindFirst("tenant")!.Value, state.Downgraded ? "reader" : context.User.FindFirst("partition")!.Value,
                state.AuthorizationVersion, state.ConfigurationVersion));
        }
    }
    // 测试认证替身只用于本机 HTTP 测试；生产宿主必须验证 Cookie/JWT/IdP 身份。
    private sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var value = Request.Headers["X-Test-Identity"].ToString();
            if (value.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim>();
            if (value != "forbidden")
            {
                var pair = value.Split('-'); claims.Add(new Claim("tenant", pair[0])); claims.Add(new Claim("partition", pair[1])); claims.Add(new Claim("documents", "read"));
            }
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
