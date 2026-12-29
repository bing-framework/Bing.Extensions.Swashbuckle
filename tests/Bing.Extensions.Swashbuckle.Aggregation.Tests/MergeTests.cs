using System.Text;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class MergeTests
{
    private const string Document = """
    {"openapi":"3.0.3","info":{"title":"Test","version":"1"},"servers":[{"url":"https://private.invalid"}],
     "security":[{"Bearer":[]}],"tags":[{"name":"Items"}],
     "paths":{"/api/items":{"servers":[{"url":"https://private.invalid/override"}],"get":{"operationId":"Read","tags":["Items"],
       "responses":{"200":{"description":"OK","content":{"application/json":{"schema":{"$ref":"#/components/schemas/Item"},
          "example":{"$ref":"business-data","count":18446744073709551615,"amount":0.1234567890123456789012345678}}},
          "links":{"self":{"operationRef":"#/paths/~1api~1items/get"}}}}}}},
     "components":{"schemas":{"Item":{"type":"object","properties":{"id":{"type":"integer","format":"int64","maximum":18446744073709551615},
       "next":{"$ref":"#/components/schemas/Item"},"value":{"type":"number","example":0.1234567890123456789012345678}}}},
       "securitySchemes":{"Bearer":{"type":"http","scheme":"bearer"}}}}
    """;

    [Fact]
    public async Task Merges_namespaces_routes_security_links_and_exact_numbers_without_touching_examples_or_sources()
    {
        var (merger, source) = Create();
        var document = await merger.MergeAsync();
        var text = Encoding.UTF8.GetString(document.GetContent());
        var root = JsonNode.Parse(text)!;
        Assert.Equal("https://gateway.invalid/base", root["servers"]![0]!["url"]!.GetValue<string>());
        Assert.Equal(2, root["paths"]!.AsObject().Count);
        var operation = root["paths"]!["/a/items"]!["get"]!;
        Assert.Equal("a.Read", operation["operationId"]!.GetValue<string>());
        Assert.NotNull(operation["security"]![0]!["a.Bearer"]);
        Assert.Null(root["paths"]!["/a/items"]!["servers"]);
        Assert.Equal("#/components/schemas/a.Item", operation["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>());
        Assert.Equal("business-data", operation["responses"]!["200"]!["content"]!["application/json"]!["example"]!["$ref"]!.GetValue<string>());
        Assert.Equal("#/paths/~1a~1items/get", operation["responses"]!["200"]!["links"]!["self"]!["operationRef"]!.GetValue<string>());
        Assert.Contains("18446744073709551615", text); Assert.Contains("0.1234567890123456789012345678", text);
        Assert.Equal(Document, source.Documents["a"]);
        var bytes = document.GetContent(); bytes[0] = 0;
        Assert.Equal((byte)'{', document.GetContent()[0]);
    }

    [Fact]
    public async Task Rewrites_cross_service_references_and_explicit_discriminators()
    {
        var (merger, source) = Create();
        var a = JsonNode.Parse(Document)!;
        a["components"]!["schemas"]!["Item"]!["properties"]!["next"]!["$ref"] = "https://b.invalid/swagger.json#/components/schemas/Item";
        a["components"]!["schemas"]!["Item"]!["discriminator"] = new JsonObject
            { ["propertyName"] = "kind", ["mapping"] = new JsonObject { ["item"] = "Item" } };
        a["components"]!["schemas"]!["Item"]!["properties"]!["kind"] = new JsonObject { ["type"] = "string" };
        a["components"]!["schemas"]!["Item"]!["required"] = new JsonArray("kind");
        source.Documents["a"] = a.ToJsonString();
        SwaggerDocumentAggregator.Validate("a", Encoding.UTF8.GetBytes(source.Documents["a"]), default);
        var root = JsonNode.Parse((await merger.MergeAsync()).GetContent())!;
        Assert.Equal("#/components/schemas/b.Item", root["components"]!["schemas"]!["a.Item"]!["properties"]!["next"]!["$ref"]!.GetValue<string>());
        Assert.Equal("#/components/schemas/a.Item", root["components"]!["schemas"]!["a.Item"]!["discriminator"]!["mapping"]!["item"]!.GetValue<string>());
    }

    [Fact]
    public async Task Implicit_discriminator_mapping_contains_only_actual_branches_and_related_descendants()
    {
        var (merger, source) = Create();
        var root = JsonNode.Parse(Document)!;
        var schemas = root["components"]!["schemas"]!.AsObject();
        schemas["Pet"] = DiscriminatorSchema();
        schemas["Cat"] = JsonNode.Parse("""{"allOf":[{"$ref":"#/components/schemas/Pet"}],"type":"object"}""");
        schemas["Kitten"] = JsonNode.Parse("""{"allOf":[{"$ref":"#/components/schemas/Cat"}],"type":"object"}""");
        schemas["Unrelated"] = new JsonObject { ["type"] = "string" };
        for (var i = 0; i < 100; i++)
        {
            var choice = DiscriminatorSchema();
            choice["oneOf"] = new JsonArray(new JsonObject { ["$ref"] = "#/components/schemas/Cat" });
            schemas["Choice" + i] = choice;
        }
        source.Documents["a"] = root.ToJsonString();
        SwaggerDocumentAggregator.Validate("a", Encoding.UTF8.GetBytes(source.Documents["a"]), default);
        var merged = JsonNode.Parse((await merger.MergeAsync()).GetContent())!;
        var output = merged["components"]!["schemas"]!;
        var pet = output["a.Pet"]!["discriminator"]!["mapping"]!.AsObject();
        Assert.Equal(new[] { "Cat", "Kitten" }, pet.Select(item => item.Key).OrderBy(name => name).ToArray());
        Assert.Equal("#/components/schemas/a.Cat", pet["Cat"]!.GetValue<string>());
        for (var i = 0; i < 100; i++)
        {
            var mapping = output["a.Choice" + i]!["discriminator"]!["mapping"]!.AsObject();
            Assert.Single(mapping);
            Assert.Equal("#/components/schemas/a.Cat", mapping["Cat"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Derived_discriminator_growth_is_rejected_during_mapping_before_full_output_serialization()
    {
        var (_, source) = Create();
        var root = JsonNode.Parse(Document)!;
        var schemas = root["components"]!["schemas"]!.AsObject();
        for (var i = 0; i < 100; i++)
        {
            var schema = DiscriminatorSchema();
            if (i != 0) schema["allOf"] = new JsonArray(new JsonObject { ["$ref"] = "#/components/schemas/Derived" + (i - 1) });
            schemas["Derived" + i] = schema;
        }
        var text = root.ToJsonString();
        SwaggerDocumentAggregator.Validate("a", Encoding.UTF8.GetBytes(text), default);
        var (merger, boundedSource) = Create(o => o.MaxDocumentBytes = (Encoding.UTF8.GetByteCount(text) + Encoding.UTF8.GetByteCount(source.Documents["b"])) * 2);
        boundedSource.Documents["a"] = text;
        var error = await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => merger.MergeAsync());
        Assert.Contains("Discriminator mapping budget", error.Reason);
    }

    private static JsonObject DiscriminatorSchema() => JsonNode.Parse("""
        {"type":"object","properties":{"kind":{"type":"string"}},"required":["kind"],"discriminator":{"propertyName":"kind"}}
        """)!.AsObject();

    [Fact]
    public async Task Schema_property_names_starting_with_x_are_not_extensions_and_missing_link_targets_fail()
    {
        var (merger, source) = Create();
        var root = JsonNode.Parse(Document)!;
        root["components"]!["schemas"]!["Item"]!["properties"]!["x-next"] = new JsonObject { ["$ref"] = "#/components/schemas/Item" };
        source.Documents["a"] = root.ToJsonString();
        var merged = JsonNode.Parse((await merger.MergeAsync()).GetContent())!;
        Assert.Equal("#/components/schemas/a.Item", merged["components"]!["schemas"]!["a.Item"]!["properties"]!["x-next"]!["$ref"]!.GetValue<string>());
        root["paths"]!["/api/items"]!["get"]!["responses"]!["200"]!["links"]!["missing"] = new JsonObject { ["operationId"] = "Absent" };
        source.Documents["a"] = root.ToJsonString();
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => merger.MergeAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Percent_encoded_path_references_resolve_after_local_and_cross_service_rewriting(bool crossService)
    {
        var (merger, source) = Create();
        const string sourcePath = "/api/file%20name";
        foreach (var id in new[] { "a", "b" })
        {
            var root = JsonNode.Parse(Document)!;
            var paths = root["paths"]!.AsObject();
            var path = paths["/api/items"]!;
            paths.Remove("/api/items"); paths[sourcePath] = path;
            var target = crossService && id == "a" ? "https://b.invalid/swagger.json" : "";
            var pointer = target + "#/paths/~1api~1file%2520name/get";
            var responses = path["get"]!["responses"]!.AsObject();
            responses["200"]!["links"]!["self"]!["operationRef"] = pointer;
            source.Documents[id] = root.ToJsonString();
            SwaggerDocumentAggregator.Validate(id, Encoding.UTF8.GetBytes(source.Documents[id]), default);
        }

        var merged = JsonNode.Parse((await merger.MergeAsync()).GetContent())!;
        var operation = merged["paths"]!["/a/file%20name"]!["get"]!;
        var targetOperation = merged["paths"]![crossService ? "/b/file%20name" : "/a/file%20name"]!["get"]!;
        var linkReference = operation["responses"]!["200"]!["links"]!["self"]!["operationRef"]!.GetValue<string>();
        Assert.Same(targetOperation, ResolveFragment(merged, linkReference));
        Assert.Contains("%2520", linkReference);

        static JsonNode? ResolveFragment(JsonNode document, string reference)
        {
            Assert.StartsWith("#/", reference);
            JsonNode? node = document;
            foreach (var segment in Uri.UnescapeDataString(reference[2..]).Split('/'))
                node = node?[segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)];
            return node;
        }
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("missing")]
    [InlineData("sibling")]
    [InlineData("duplicate")]
    [InlineData("escapedDuplicate")]
    [InlineData("pathref")]
    [InlineData("oas31")]
    public async Task Refuses_unsupported_or_ambiguous_input_atomically(string fault)
    {
        var (merger, source) = Create();
        var before = (await merger.MergeAsync()).GetContent();
        source.Documents["b"] = fault switch
        {
            "reference" => Document.Replace("#/components/schemas/Item", "https://attacker.invalid/doc#/components/schemas/Item"),
            "missing" => Document.Replace("#/components/schemas/Item", "#/components/schemas/Absent"),
            "sibling" => Document.Replace("\"$ref\":\"#/components/schemas/Item\"", "\"$ref\":\"#/components/schemas/Item\",\"description\":\"ignored?\""),
            "duplicate" => Document.Replace("\"version\":\"1\"", "\"version\":\"1\",\"version\":\"2\""),
            "escapedDuplicate" => Document[..^1] + ""","x-sample":[{"code":1,"\u0063ode":2}]}""",
            "pathref" => Document.Replace("\"/api/items\":{", "\"/api/items\":{\"$ref\":\"#/paths/~1api~1items\","),
            _ => Document.Replace("3.0.3", "3.1.0")
        };
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => merger.MergeAsync());
        Assert.Equal((byte)'{', before[0]);
    }

    [Fact]
    public async Task Detects_route_conflicts_budget_and_cancellation()
    {
        var (merger, _) = Create(options => options.Services["b"].PathPrefix = "/a");
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => merger.MergeAsync());
        (merger, _) = Create(options => options.MaxDocumentBytes = 100);
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => merger.MergeAsync());
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => merger.MergeAsync(cts.Token));
    }

    [Fact]
    public void Snapshots_configuration_and_rejects_unregistered_services_or_ambiguous_namespaces()
    {
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddSwaggerDocumentMerge(_ => { }));
        Assert.Throws<ArgumentException>(() => Create(o => o.Services.Add("unregistered", new SwaggerMergeRoute { Namespace = "c" })));
        Assert.Throws<ArgumentException>(() => Create(o => o.Services["b"].Namespace = "a"));
        Assert.Throws<ArgumentException>(() => Create(o => o.Services["b"].StripPrefix = "/api/"));
    }

    private static (ISwaggerDocumentMerger, FakeAggregator) Create(Action<SwaggerMergeOptions>? change = null)
    {
        var aggregation = new SwaggerAggregationOptions();
        aggregation.Services.Add("a", new SwaggerAggregationService { DocumentUri = new Uri("https://a.invalid/swagger.json") });
        aggregation.Services.Add("b", new SwaggerAggregationService { DocumentUri = new Uri("https://b.invalid/swagger.json") });
        var options = new SwaggerMergeOptions { GatewayServer = new Uri("https://gateway.invalid/base") };
        foreach (var id in new[] { "a", "b" }) options.Services.Add(id, new SwaggerMergeRoute { Namespace = id, PathPrefix = "/" + id, StripPrefix = "/api" });
        change?.Invoke(options);
        var source = new FakeAggregator();
        return (new SwaggerDocumentMerger(source, new MergeConfiguration(options, new AggregationConfiguration(aggregation))), source);
    }

    private sealed class FakeAggregator : ISwaggerDocumentAggregator
    {
        internal Dictionary<string, string> Documents { get; } = new() { ["a"] = Document, ["b"] = Document };
        public Task<SwaggerAggregatedDocument> GetDocumentAsync(string serviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SwaggerAggregatedDocument(Encoding.UTF8.GetBytes(Documents[serviceId]), "application/json", "3.0"));
    }
}
