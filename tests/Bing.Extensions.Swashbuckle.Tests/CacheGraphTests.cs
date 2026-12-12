using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Expressions;
using Microsoft.OpenApi.Interfaces;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class CacheGraphTests
{
    [Fact]
    public void Graph_copy_preserves_cycles_shared_nodes_references_and_mutation_isolation()
    {
        var document = RichDocument();
        var item = document.Components.Schemas["Item"];
        item.Properties["recursive"] = item;
        item.Reference = new OpenApiReference { Type = ReferenceType.Schema, Id = "Item", HostDocument = document };
        document.Components.Schemas["Shared"] = item;
        Assert.True(OpenApiGraphCloner.TryClone(document, out var clone));
        var copied = clone.Components.Schemas["Item"];
        Assert.Same(copied, clone.Components.Schemas["Shared"]);
        Assert.Same(copied, copied.Properties["recursive"]);
        Assert.Same(clone, copied.Reference.HostDocument);
        copied.Properties.Clear();
        copied.Required.Clear();
        ((OpenApiObject)copied.Extensions["x-data"]).Clear();
        Assert.NotEmpty(item.Properties);
        Assert.NotEmpty(item.Required);
        Assert.NotEmpty((OpenApiObject)item.Extensions["x-data"]);
    }

    [Fact]
    public void Graph_copy_preserves_callback_link_expression_security_and_binary_values()
    {
        var document = RichDocument();
        var callback = new OpenApiCallback();
        callback.PathItems[RuntimeExpression.Build("{$request.body#/callback}")] = new OpenApiPathItem();
        document.Components.Callbacks["callback"] = callback;
        document.Components.Links["link"] = new OpenApiLink
        {
            OperationId = "getItem",
            Parameters = { ["id"] = new RuntimeExpressionAnyWrapper { Expression = RuntimeExpression.Build("$response.body#/id") } }
        };
        var bytes = new byte[] { 1, 2, 3 };
        document.Extensions["x-bytes"] = new OpenApiByte(bytes);
        document.Extensions["x-binary"] = new OpenApiBinary(bytes);
        Assert.True(OpenApiGraphCloner.TryClone(document, out var clone));
        Assert.Equal(CachingSwaggerProvider.Serialize(document), CachingSwaggerProvider.Serialize(clone));
        Assert.Same(clone.Components.SecuritySchemes["bearer"], clone.SecurityRequirements.Single().Keys.Single());
        ((OpenApiByte)clone.Extensions["x-bytes"]).Value[0] = 99;
        Assert.Equal(1, bytes[0]);
        Assert.Equal(99, ((OpenApiBinary)clone.Extensions["x-binary"]).Value[0]);
    }

    [Fact]
    public void Unknown_mutable_extensions_and_annotations_are_rejected_for_fallback()
    {
        var document = RichDocument();
        document.Extensions["x-custom"] = new UnknownExtension();
        Assert.False(OpenApiGraphCloner.TryClone(document, out _));
        document.Extensions.Remove("x-custom");
        document.Annotations = new Dictionary<string, object> { ["custom"] = new MutableAnnotation() };
        Assert.False(OpenApiGraphCloner.TryClone(document, out _));
    }

    [Theory]
    [InlineData(SwaggerCacheRestorationMode.Json)]
    [InlineData(SwaggerCacheRestorationMode.ObjectGraph)]
    public async Task Cache_modes_preserve_serialized_contract_and_exact_numbers(SwaggerCacheRestorationMode mode)
    {
        var source = RichDocument();
        source.Extensions["x-custom"] = new UnknownExtension();
        var json = CachingSwaggerProvider.Serialize(source);
        var cache = new SwaggerDocumentCache(new SwaggerCachingOptions { RestorationMode = mode }, () => DateTimeOffset.UtcNow);
        var calls = 0;
        Task<string> Generate() { Interlocked.Increment(ref calls); return Task.FromResult(json); }
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => cache.GetAsync("v1", null, null, 0, Generate))));
        Assert.Equal(1, calls);
        var expected = CachingSwaggerProvider.Serialize(LosslessOpenApiJson.ReadDocument(json));
        Assert.All(results, value => Assert.Equal(expected, CachingSwaggerProvider.Serialize(value)));
        results[0].Info.Title = "changed";
        results[0].Components.Schemas["Item"].Properties.Clear();
        Assert.NotEmpty(results[1].Components.Schemas["Item"].Properties);
        Assert.Equal(expected, CachingSwaggerProvider.Serialize(await cache.GetAsync("v1", null, null, 0, Generate)));
        Assert.Contains("18446744073709551615", expected);
        Assert.Contains("0.1234567890123456789012345678", expected);
    }

    [Theory]
    [InlineData(SwaggerCacheRestorationMode.Json)]
    [InlineData(SwaggerCacheRestorationMode.ObjectGraph)]
    public async Task Cache_modes_keep_failure_eviction_capacity_expiry_and_clear_semantics(SwaggerCacheRestorationMode mode)
    {
        var now = DateTimeOffset.UtcNow;
        var cache = new SwaggerDocumentCache(new SwaggerCachingOptions { RestorationMode = mode, Capacity = 1, EntryLifetime = TimeSpan.FromMinutes(1) }, () => now);
        var calls = 0;
        Task<string> Generate() { calls++; return Task.FromResult(CachingSwaggerProvider.Serialize(RichDocument())); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("v1", null, null, 0, () => throw new InvalidOperationException("failure")));
        await cache.GetAsync("v1", null, null, 0, Generate);
        await cache.GetAsync("v1", null, null, 0, Generate);
        Assert.Equal(1, calls);
        now = now.AddMinutes(2);
        await cache.GetAsync("v1", null, null, 0, Generate);
        Assert.Equal(2, calls);
        await cache.GetAsync("v2", null, null, 0, Generate);
        Assert.Equal(1, cache.Count);
        await cache.GetAsync("v1", null, null, 0, Generate);
        Assert.Equal(4, calls);
        cache.Clear();
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Invalid_strategy_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SwaggerDocumentCache(
            new SwaggerCachingOptions { RestorationMode = (SwaggerCacheRestorationMode)99 }, () => DateTimeOffset.UtcNow));
    }

    internal static OpenApiDocument RichDocument()
    {
        var schema = new OpenApiSchema
        {
            Type = "object", Required = new HashSet<string> { "id" },
            Properties = { ["id"] = new OpenApiSchema { Type = "integer", Format = "int64" },
                ["amount"] = new OpenApiSchema { Type = "number", Minimum = 0.1234567890123456789012345678m } },
            Extensions = { ["x-data"] = new OpenApiObject { ["maximum"] = LosslessOpenApiJson.CreateAny("18446744073709551615"),
                ["array"] = new OpenApiArray { new OpenApiString("value"), new OpenApiNull() } } }
        };
        var security = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "bearer" } };
        return new OpenApiDocument
        {
            Info = new OpenApiInfo { Title = "graph", Version = "v1" },
            Paths = new OpenApiPaths { Extensions = { ["x-path"] = new OpenApiString("preserved") } },
            Components = new OpenApiComponents { Schemas = { ["Item"] = schema }, SecuritySchemes = { ["bearer"] = security } },
            SecurityRequirements = new List<OpenApiSecurityRequirement> { new() { [security] = new List<string> { "read" } } }
        };
    }

    private sealed class UnknownExtension : IOpenApiExtension
    {
        public void Write(IOpenApiWriter writer, OpenApiSpecVersion specVersion) => writer.WriteValue("custom");
    }
    private sealed class MutableAnnotation { public string Text = "mutable"; }
}
