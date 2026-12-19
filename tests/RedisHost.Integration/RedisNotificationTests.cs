using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.OpenApi.Models;
using StackExchange.Redis;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

public class RedisNotificationTests
{
    private static string Endpoint => Environment.GetEnvironmentVariable("SWAGGER_TEST_REDIS")
        ?? throw new InvalidOperationException("Set SWAGGER_TEST_REDIS to an isolated test database.");

    [Fact]
    public async Task Each_host_observes_the_same_change_without_evicting_other_hosts_or_applications()
    {
        var app = "e03-" + Guid.NewGuid().ToString("N");
        using var connection = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var db = connection.GetDatabase();
        var key = app + ":documents";
        var keys = Directory.CreateTempSubdirectory("swagger-keys-");
        try
        {
            await using var first = await StartHost(app, keys);
            await using var second = await StartHost(app, keys);
            await using var other = await StartHost(app + "-other", keys);
            var beforeA = Title(first);
            var beforeB = Title(second);
            var unrelated = Title(first, "other");
            var isolated = Title(other);
            Assert.Equal(beforeA, Title(first));
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(new SwaggerCacheInvalidation("v1", 1, "api", "/docs")));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline && (Title(first) == beforeA || Title(second) == beforeB))
                await Task.Delay(50);
            Assert.NotEqual(beforeA, Title(first));
            Assert.NotEqual(beforeB, Title(second));
            Assert.Equal(unrelated, Title(first, "other"));
            Assert.Equal(isolated, Title(other));
            Assert.Equal(1, await db.StreamLengthAsync(key));
        }
        finally
        {
            keys.Delete(true);
            await db.KeyDeleteAsync(key);
        }
    }

    [Fact]
    public async Task Reconnect_reads_only_the_retained_backlog_and_preserves_the_tenant_partition()
    {
        var key = "e03:" + Guid.NewGuid().ToString("N");
        using var writer = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        using var first = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var reader = first.GetDatabase();
        var changes = new List<SwaggerTenantCacheInvalidation>();
        var message = new SwaggerTenantCacheInvalidation("a", 10, "v1", new SwaggerTenantContext("a", "reader", "1", "2"));
        using var stream = new RedisInvalidationStream<SwaggerTenantCacheInvalidation>(() => reader, key,
            change => { changes.Add(change); return true; }, () => Assert.Fail("History is intact"), NullLogger.Instance);
        var db = writer.GetDatabase();
        try
        {
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(message));
            await stream.ReadPendingAsync();
            await first.CloseAsync();
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(message with { Version = 11 }));
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(message with { Version = 12 }));
            using var restored = await ConnectionMultiplexer.ConnectAsync(Endpoint);
            reader = restored.GetDatabase();
            await stream.ReadPendingAsync();
            await stream.ReadPendingAsync();
            Assert.Equal([message, message with { Version = 11 }, message with { Version = 12 }], changes);
        }
        finally { await db.KeyDeleteAsync(key); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Lost_cursor_clears_stale_snapshots_once_then_resumes_delivery(bool deleteStream)
    {
        var key = "e03:" + Guid.NewGuid().ToString("N");
        using var connection = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var db = connection.GetDatabase();
        var seen = new List<long>();
        var clears = 0;
        using var stream = new RedisInvalidationStream<SwaggerCacheInvalidation>(() => db, key,
            change => { seen.Add(change.Version); return true; }, () => clears++, NullLogger.Instance);
        try
        {
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(new SwaggerCacheInvalidation("v1", 1)));
            await stream.ReadPendingAsync();
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(new SwaggerCacheInvalidation("v1", 2)));
            if (deleteStream) await db.KeyDeleteAsync(key);
            else
            {
                await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(new SwaggerCacheInvalidation("v1", 3)));
                await db.StreamTrimAsync(key, 1);
            }
            await stream.ReadPendingAsync();
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(new SwaggerCacheInvalidation("v1", 4)));
            await stream.ReadPendingAsync();
            Assert.Equal(1, clears);
            Assert.Equal(deleteStream ? new long[] { 1, 4 } : [1, 3, 4], seen);
        }
        finally { await db.KeyDeleteAsync(key); }
    }

    [Fact]
    public async Task A_bad_record_does_not_block_later_changes_or_repeat_on_the_next_poll()
    {
        var key = "e03:" + Guid.NewGuid().ToString("N");
        using var connection = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var db = connection.GetDatabase();
        var changes = new List<SwaggerCacheInvalidation>();
        using var stream = new RedisInvalidationStream<SwaggerCacheInvalidation>(() => db, key,
            change => { changes.Add(change); return true; }, () => { }, NullLogger.Instance);
        try
        {
            var message = new SwaggerCacheInvalidation("v2", 38, "api", "/v");
            await db.StreamAddAsync(key, "json", "not-json");
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(message));
            await stream.ReadPendingAsync();
            await stream.ReadPendingAsync();
            Assert.Equal(message, Assert.Single(changes));
        }
        finally { await db.KeyDeleteAsync(key); }
    }

    [Fact]
    public async Task Transient_read_error_does_not_stop_the_hosted_subscriber()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var db = connection.GetDatabase();
        var key = "e03:" + Guid.NewGuid().ToString("N");
        var received = new TaskCompletionSource<SwaggerCacheInvalidation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var offline = true;
        IDatabase Connect()
        {
            if (!offline) return db;
            offline = false;
            throw new RedisConnectionException(ConnectionFailureType.SocketFailure, "reader disconnected");
        }
        using var stream = new RedisInvalidationStream<SwaggerCacheInvalidation>(Connect, key,
            received.TrySetResult, () => { }, NullLogger.Instance);
        try
        {
            var message = new SwaggerCacheInvalidation("v1", 1);
            await db.StreamAddAsync(key, "json", JsonSerializer.Serialize(message));
            await stream.StartAsync(default);
            await Task.WhenAny(stream.ExecuteTask!, received.Task).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(stream.ExecuteTask!.IsFaulted, stream.ExecuteTask.Exception?.Message);
            Assert.Equal(message, await received.Task);
        }
        finally
        {
            await stream.StopAsync(default);
            await db.KeyDeleteAsync(key);
        }
    }

    [Fact]
    public async Task Publish_bounds_history_and_keeps_the_newest_event()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(Endpoint);
        var db = connection.GetDatabase();
        var key = "e03:" + Guid.NewGuid().ToString("N");
        var received = new List<long>();
        using var stream = new RedisInvalidationStream<SwaggerCacheInvalidation>(() => db, key,
            message => { received.Add(message.Version); return true; }, () => { }, NullLogger.Instance);
        try
        {
            await Task.WhenAll(Enumerable.Range(1, 512).Select(version =>
                stream.SendAsync(new SwaggerCacheInvalidation("v1", version), default)));
            await stream.SendAsync(new SwaggerCacheInvalidation("v1", 513), default);
            Assert.Equal(512, await db.StreamLengthAsync(key));
            await stream.ReadPendingAsync();
            Assert.Equal(Enumerable.Range(2, 512).Select(i => (long)i), received);
        }
        finally { await db.KeyDeleteAsync(key); }
    }

    private static string Title(IHost host, string server = "api") =>
        host.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1", server, "/docs").Info.Title;

    private static async Task<WebApplication> StartHost(string name, DirectoryInfo keys)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "initial", Version = "v1" });
            options.DocumentFilter<GenerationTitle>();
        });
        builder.Services.AddSwaggerCaching();
        builder.Configuration["ApplicationName"] = name;
        builder.Configuration["SharedKeys"] = keys.FullName;
        builder.Services.AddRedisDocumentation(Endpoint, builder.Configuration);
        var host = builder.Build();
        host.Urls.Add("http://127.0.0.1:0");
        await host.StartAsync();
        return host;
    }

    public sealed class GenerationTitle : IDocumentFilter
    {
        public void Apply(OpenApiDocument document, DocumentFilterContext context) =>
            document.Info.Title = Guid.NewGuid().ToString("N");
    }
}
