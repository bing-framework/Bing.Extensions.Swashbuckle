using Microsoft.Extensions.Hosting;
using System.Globalization;
using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CacheTests
{
    [Fact]
    public async Task Sync_and_async_providers_share_one_generation_and_return_independent_documents()
    {
        var count = new GenerationCounter();
        using var services = CreateServices(count);
        var sync = services.GetRequiredService<ISwaggerProvider>();
        var asyncProvider = services.GetRequiredService<IAsyncSwaggerProvider>();
        var first = sync.GetSwagger("v1", "host-a", "/base");
        first.Info.Title = "modified";
        first.Extensions["x-app"] = new OpenApiString("polluted");
        var second = await asyncProvider.GetSwaggerAsync("v1", "host-a", "/base");
        Assert.Equal(1, count.Calls);
        Assert.NotSame(first, second);
        Assert.Equal("original", second.Info.Title);
        Assert.Equal("original-extension", ((OpenApiString)second.Extensions["x-app"]).Value);
    }

    [Fact]
    public async Task Concurrent_first_requests_generate_once()
    {
        var count = new GenerationCounter();
        using var services = CreateServices(count);
        var tasks = Enumerable.Range(0, 24).Select(_ => Task.Run(() => services.GetRequiredService<IAsyncSwaggerProvider>().GetSwaggerAsync("v1"))).ToArray();
        var documents = await Task.WhenAll(tasks);
        Assert.Equal(1, count.Calls);
        Assert.Equal(documents.Length, documents.Distinct().Count());
    }

    [Fact]
    public async Task Failure_is_evicted_and_next_request_can_retry()
    {
        var count = new GenerationCounter { FailNext = true };
        using var services = CreateServices(count);
        var provider = services.GetRequiredService<IAsyncSwaggerProvider>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetSwaggerAsync("v1"));
        Assert.NotNull(await provider.GetSwaggerAsync("v1"));
        Assert.Equal(2, count.Calls);
    }

    [Fact]
    public void Document_host_base_path_and_ApiExplorer_version_are_separate_keys()
    {
        var count = new GenerationCounter();
        var descriptions = new MutableDescriptions();
        using var services = CreateServices(count, descriptions);
        var provider = services.GetRequiredService<ISwaggerProvider>();
        provider.GetSwagger("v1", "one", "/a");
        provider.GetSwagger("v1", "two", "/a");
        provider.GetSwagger("v1", "two", "/b");
        provider.GetSwagger("v2", "two", "/b");
        descriptions.Version++;
        provider.GetSwagger("v2", "two", "/b");
        provider.GetSwagger("v2", "two", "/b");
        Assert.Equal(5, count.Calls);
    }

    [Fact]
    public void Applications_have_independent_cache_and_Swagger2_matches_uncached_output()
    {
        var one = new GenerationCounter();
        var two = new GenerationCounter();
        using var first = CreateServices(one);
        using var second = CreateServices(two);
        var cached = first.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var other = second.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal(1, one.Calls);
        Assert.Equal(1, two.Calls);
        Assert.NotSame(cached, other);
        var direct = first.GetRequiredService<SwaggerGenerator>().GetSwagger("v1");
        Assert.Equal(SerializeV2(direct), SerializeV2(cached));
    }

    [Fact]
    public async Task Snapshot_preserves_references_nested_extensions_and_Swagger2_schemas()
    {
        var original = new OpenApiDocument
        {
            Info = new OpenApiInfo { Title = "rich", Version = "v1" },
            Components = new OpenApiComponents(), Paths = new OpenApiPaths()
        };
        original.Components.Schemas["Item"] = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema> { ["id"] = new() { Type = "integer", Format = "int64" } },
            Required = new HashSet<string> { "id" },
            Extensions = { ["x-metadata"] = new OpenApiObject { ["visible"] = new OpenApiBoolean(true) } }
        };
        original.Paths["/items"] = new OpenApiPathItem
        {
            Operations = { [OperationType.Get] = new OpenApiOperation
            {
                Responses = new OpenApiResponses { ["200"] = new OpenApiResponse
                {
                    Description = "success", Content = new Dictionary<string, OpenApiMediaType>
                    { ["application/json"] = new() { Schema = new OpenApiSchema { Reference = new() { Type = ReferenceType.Schema, Id = "Item" } } } }
                } },
                Extensions = { ["x-author"] = new OpenApiString("sample") }
            } }
        };
        var cache = new SwaggerDocumentCache();
        var restored = await cache.GetAsync("v1", null, null, 0, () => Task.FromResult(CachingSwaggerProvider.Serialize(original)));
        Assert.Equal(SerializeV2(original), SerializeV2(restored));
        restored.Components.Schemas["Item"].Properties.Clear();
        Assert.Single(original.Components.Schemas["Item"].Properties);
    }

    [Fact]
    public async Task Http_middleware_uses_async_cache_and_PreSerializeFilters_do_not_leak()
    {
        var count = new GenerationCounter();
        using var server = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(AuthorizationTestController).Assembly);
            services.AddSwaggerGen(options => options.DocumentFilter<CountingFilter>(count));
            services.AddSwaggerCaching();
        }).Configure(app => app.UseSwagger(options => options.PreSerializeFilters.Add((document, request) =>
        {
            if (request.Headers.TryGetValue("X-Title", out var title)) document.Info.Title = title;
        })))).Start();
        using var client = server.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/v1/swagger.json");
        request.Headers.Add("X-Title", "first-request");
        using var first = await client.SendAsync(request);
        Assert.Equal("first-request", JsonDocument.Parse(await first.Content.ReadAsStringAsync()).RootElement.GetProperty("info").GetProperty("title").GetString());
        var second = await client.GetStringAsync("/swagger/v1/swagger.json");
        Assert.Equal("original", JsonDocument.Parse(second).RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.Equal(1, count.Calls);
    }

    internal static ServiceProvider CreateServices(GenerationCounter count, MutableDescriptions descriptions = null,
        Action<SwaggerGenOptions> configure = null, Action<IServiceCollection> customize = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment());
        services.AddSingleton<IApiDescriptionGroupCollectionProvider>(descriptions ?? new MutableDescriptions());
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo { Title = "original", Version = "v1" });
            options.SwaggerDoc("v2", new OpenApiInfo { Title = "original", Version = "v2" });
            options.DocumentFilter<CountingFilter>(count);
            configure?.Invoke(options);
        });
        services.AddSwaggerCaching();
        customize?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static string SerializeV2(OpenApiDocument document)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        document.SerializeAsV2(new OpenApiJsonWriter(text));
        return text.ToString();
    }
}

public sealed class GenerationCounter
{
    public int Calls;
    public bool FailNext;
}

public sealed class CountingFilter : IDocumentFilter
{
    private readonly GenerationCounter _counter;
    public CountingFilter(GenerationCounter counter) => _counter = counter;
    public void Apply(OpenApiDocument document, DocumentFilterContext context)
    {
        Interlocked.Increment(ref _counter.Calls);
        if (_counter.FailNext) { _counter.FailNext = false; throw new InvalidOperationException("generation-failed"); }
        document.Info.Title = "original";
        document.Extensions["x-app"] = new OpenApiString("original-extension");
    }
}

public sealed class MutableDescriptions : IApiDescriptionGroupCollectionProvider
{
    public int Version;
    public IReadOnlyList<ApiDescriptionGroup> Groups = Array.Empty<ApiDescriptionGroup>();
    public ApiDescriptionGroupCollection ApiDescriptionGroups => new(Groups, Version);
}

internal sealed class TestWebHostEnvironment : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = typeof(CacheTests).Assembly.FullName;
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public string WebRootPath { get; set; } = AppContext.BaseDirectory;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
}
