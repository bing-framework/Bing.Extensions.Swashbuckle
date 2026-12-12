using Bing.Swashbuckle;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class DocumentBuildTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancel")]
    public async Task Preparation_is_awaited_and_async_only_scope_is_disposed_once(string outcome)
    {
        var state = new State();
        using var cancel = new CancellationTokenSource();
        await using var services = Services(state, async (context, token) =>
        {
            Assert.Equal(cancel.Token, token);
            await Task.Yield();
            context.Add("title", "prepared");
            state.Context = context;
            if (outcome == "failure") throw new InvalidOperationException("prepare failed");
            if (outcome == "cancel") cancel.Cancel();
        });
        if (outcome == "success")
        {
            var document = await services.BuildSwaggerAsync("v1", cancellationToken: cancel.Token);
            Assert.Equal("prepared", document.Info.Title);
            Assert.Throws<InvalidOperationException>(() => state.Context.Add("late", "write"));
            Assert.Equal(1, state.Calls);
        }
        else if (outcome == "failure")
            await Assert.ThrowsAsync<InvalidOperationException>(() => services.BuildSwaggerAsync("v1", cancellationToken: cancel.Token));
        else
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.BuildSwaggerAsync("v1", cancellationToken: cancel.Token));
        Assert.Equal(outcome == "success" ? 1 : 0, state.Calls);
        Assert.Equal(1, state.Disposals);
        Assert.True(state.DisposalCompleted);
        Assert.Null(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
    }

    [Fact]
    public async Task Precancelled_build_does_not_create_preparation_or_call_provider()
    {
        var state = new State();
        await using var services = Services(state, (_, _) => Task.CompletedTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.BuildSwaggerAsync("v1", cancellationToken: new CancellationToken(true)));
        Assert.Equal(0, state.Calls);
        Assert.Equal(0, state.Disposals);
    }

    [Fact]
    public async Task Concurrent_builds_and_applications_have_independent_snapshots()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var state = new State();
        await using var services = Services(state, async (context, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2) entered.TrySetResult(true);
            await entered.Task;
            context.Add("title", context.DocumentName);
        });
        var documents = await Task.WhenAll(services.BuildSwaggerAsync("first"), services.BuildSwaggerAsync("second"));
        Assert.Equal(new[] { "first", "second" }, documents.Select(document => document.Info.Title));
        Assert.Null(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
        await using var other = Services(new State(), (context, _) => { context.Add("title", "other"); return Task.CompletedTask; });
        Assert.NotSame(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>(), other.GetRequiredService<SwaggerDocumentSnapshotAccessor>());
        Assert.Equal("other", (await other.BuildSwaggerAsync("first")).Info.Title);
    }

    [Fact]
    public async Task Nested_build_restores_outer_frame_and_returned_document_is_isolated()
    {
        var state = new State();
        var collection = Collection(state, (context, _) => { context.Add("title", context.DocumentName); return Task.CompletedTask; });
        collection.AddScoped<IAsyncSwaggerProvider, NestedProvider>();
        await using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var document = await services.BuildSwaggerAsync("outer");
        Assert.Equal("outer", document.Info.Title);
        Assert.NotSame(state.SharedDocument, document);
        document.Info.Title = "modified";
        Assert.Equal("outer", state.SharedDocument.Info.Title);
        Assert.Null(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
    }

    [Fact]
    public async Task Warm_cache_is_bypassed_for_prepared_builds_and_regular_cache_is_not_polluted()
    {
        var count = new GenerationCounter();
        var value = 0;
        var collection = Collection(new State(), (context, _) =>
        { context.Add("title", "prepared-" + Interlocked.Increment(ref value)); return Task.CompletedTask; });
        collection.AddLogging();
        collection.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment());
        collection.AddSingleton<IApiDescriptionGroupCollectionProvider>(new MutableDescriptions());
        collection.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "original", Version = "v1" });
            options.DocumentFilter<CountingFilter>(count);
            options.DocumentFilter<SnapshotFilter>();
        });
        collection.AddSwaggerCaching();
        await using var services = collection.BuildServiceProvider();
        // 内部作用域与入口不同，仍通过应用 singleton 访问器取得当前 frame。
        var accessor = services.GetRequiredService<SwaggerDocumentSnapshotAccessor>();
        var ordinary = services.GetRequiredService<ISwaggerProvider>();
        Assert.Equal("original", ordinary.GetSwagger("v1").Info.Title);
        var first = await services.BuildSwaggerAsync("v1");
        var second = await services.BuildSwaggerAsync("v1");
        Assert.Equal("prepared-1", first.Info.Title);
        Assert.Equal("prepared-2", second.Info.Title);
        Assert.Equal(3, count.Calls);
        Assert.Equal("original", ordinary.GetSwagger("v1").Info.Title);
        Assert.Equal(3, count.Calls);
        Assert.Null(accessor.Current);
        Assert.Equal(2, value);
    }

    [Fact]
    public async Task Export_runs_preparations_and_cancellation_keeps_previous_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bing-async-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "openapi-v1.json");
        File.WriteAllText(path, "previous");
        using var cancel = new CancellationTokenSource();
        var state = new State();
        await using var services = Services(state, (context, _) => { context.Add("title", "from export"); return Task.CompletedTask; });
        try
        {
            await services.ExportSwaggerAsync(options =>
            {
                options.OutputDirectory = directory; options.DocumentNames.Add("v1"); options.Formats = SwaggerExportFormat.Json;
            });
            Assert.Contains("from export", File.ReadAllText(path));
            var previous = File.ReadAllText(path);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.ExportSwaggerAsync(options =>
            {
                options.OutputDirectory = directory; options.DocumentNames.Add("v1");
                options.TransformDocument = (_, _) => cancel.Cancel();
            }, cancel.Token));
            Assert.Equal(previous, File.ReadAllText(path));
            Assert.Equal(2, state.Disposals);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Failed_provider_clears_frame_and_cancellation_after_provider_rejects_result()
    {
        using var cancel = new CancellationTokenSource();
        var state = new State { AfterGeneration = () => cancel.Cancel() };
        await using var services = Services(state, (context, _) => { context.Add("title", "value"); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.BuildSwaggerAsync("v1", cancellationToken: cancel.Token));
        Assert.Null(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
        state.AfterGeneration = () => throw new InvalidOperationException("provider failed");
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.BuildSwaggerAsync("v1"));
        Assert.Null(services.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current);
        Assert.Equal(2, state.Disposals);
    }

    private static ServiceProvider Services(State state, Func<SwaggerDocumentBuildContext, CancellationToken, Task> prepare) =>
        Collection(state, prepare).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    private static ServiceCollection Collection(State state, Func<SwaggerDocumentBuildContext, CancellationToken, Task> prepare)
    {
        var services = new ServiceCollection();
        services.AddSingleton(state);
        services.AddSingleton(prepare);
        services.AddSwaggerDocumentPreparation<Preparation>();
        services.AddScoped<IAsyncSwaggerProvider, Provider>();
        return services;
    }

    private sealed class State
    {
        public int Calls;
        public int Disposals;
        public bool DisposalCompleted;
        public Action AfterGeneration;
        public SwaggerDocumentBuildContext Context;
        public OpenApiDocument SharedDocument;
    }

    private sealed class Preparation(State state, Func<SwaggerDocumentBuildContext, CancellationToken, Task> prepare)
        : ISwaggerDocumentPreparation, IAsyncDisposable
    {
        public Task PrepareAsync(SwaggerDocumentBuildContext context, CancellationToken cancellationToken) => prepare(context, cancellationToken);
        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref state.Disposals);
            await Task.Yield();
            state.DisposalCompleted = true;
        }
    }

    private sealed class Provider(State state, SwaggerDocumentSnapshotAccessor accessor) : IAsyncSwaggerProvider
    {
        public async Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        {
            await Task.Yield();
            Interlocked.Increment(ref state.Calls);
            var snapshot = accessor.Current;
            Assert.Equal(documentName, snapshot.DocumentName);
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)snapshot.Values).Add("illegal", "value"));
            state.AfterGeneration?.Invoke();
            return new OpenApiDocument { Info = new OpenApiInfo { Title = snapshot.Values["title"], Version = documentName }, Paths = new OpenApiPaths() };
        }
    }

    private sealed class NestedProvider(IServiceProvider services, SwaggerDocumentSnapshotAccessor accessor, State state) : IAsyncSwaggerProvider
    {
        public async Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        {
            var snapshot = accessor.Current;
            if (documentName == "outer")
            {
                Assert.Equal("inner", (await services.BuildSwaggerAsync("inner")).Info.Title);
                Assert.Same(snapshot, accessor.Current);
            }
            state.SharedDocument = new OpenApiDocument { Info = new OpenApiInfo { Title = snapshot.Values["title"], Version = "v1" }, Paths = new OpenApiPaths() };
            return state.SharedDocument;
        }
    }

    public sealed class SnapshotFilter(IServiceScopeFactory scopes) : IDocumentFilter
    {
        public void Apply(OpenApiDocument document, DocumentFilterContext context)
        {
            using var scope = scopes.CreateScope();
            var snapshot = scope.ServiceProvider.GetRequiredService<SwaggerDocumentSnapshotAccessor>().Current;
            if (snapshot != null) document.Info.Title = snapshot.Values["title"];
        }
    }
}
