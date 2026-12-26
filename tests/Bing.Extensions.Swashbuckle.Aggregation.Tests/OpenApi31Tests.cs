using System.Text;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class OpenApi31Tests
{
    [Fact]
    public async Task Native31_merge_preserves_polymorphism_security_and_lifecycle()
    {
        var source = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "native31.fixture.json"));
        var result = JsonNode.Parse((await Merge(source, Billing)).GetContent())!;
        var schemas = result["components"]!["schemas"]!;
        Assert.Equal("#/components/schemas/orders.PaymentCard",
            schemas["orders.Payment"]!["discriminator"]!["mapping"]!["card"]!.GetValue<string>());
        var properties = schemas["orders.Order"]!["properties"]!;
        Assert.Equal("[\"null\",\"string\"]", properties["note"]!["type"]!.ToJsonString());
        Assert.Equal(42, properties["id"]!["examples"]![0]!.GetValue<int>());
        var get = result["paths"]!["/orders/orders/{id}"]!["get"]!;
        Assert.Empty(get["security"]![0]!["orders.Bearer"]!.AsArray());
        Assert.Equal("2030-01-01T00:00:00Z", get["x-sunset"]!.GetValue<string>());
    }

    internal const string Document = """
        {"openapi":"3.1.0","info":{"title":"orders-new","version":"1"},"security":[{"Bearer":[]}],
         "paths":{"/api/items":{"get":{"responses":{"200":{"description":"ok","content":{"application/json":{
           "schema":{"$ref":"#/components/schemas/Item","description":"item payload"}}}}}}}},
         "components":{"schemas":{"Item":{"type":"object","properties":{
           "id":{"type":["integer","null"],"maximum":18446744073709551615},
           "kind":{"const":"order"}}}},"securitySchemes":{"Bearer":{"type":"http","scheme":"bearer"}}}}
        """;

    private const string Billing = """
        {"openapi":"3.1.1","info":{"title":"billing","version":"1"},
         "components":{"schemas":{"Amount":{"type":"number","exclusiveMinimum":0.1234567890123456789012345678},"Never":false}}}
        """;

    [Fact]
    public async Task Merges_patch_versions_rewriting_only_schema_positions_and_preserving_wire_values()
    {
        var root = JsonNode.Parse(Document)!;
        root["components"]!["schemas"]!["Line"] = JsonNode.Parse("""
            {"$ref":"#/components/schemas/Item","$defs":{"amount":{"$ref":"https://billing.internal/spec#/components/schemas/Amount"}},
             "if":{"properties":{"price":{"$ref":"#/components/schemas/Line/$defs/amount"}}},
             "then":{"dependentSchemas":{"price":{"$ref":"#/components/schemas/Item"}}},
             "else":{"patternProperties":{"^price":{"$ref":"#/components/schemas/Item"}}},
             "prefixItems":[{"$ref":"#/components/schemas/Item"},true],"items":false,
             "unevaluatedProperties":{"$ref":"#/components/schemas/Item"},
             "examples":[{"$ref":"data"}],"const":{"$ref":"data"},"x-note":{"$ref":"data"}}
            """);
        var document = await Merge(root.ToJsonString(), Billing);
        Assert.Equal("3.1", document.SpecificationVersion);
        var result = JsonNode.Parse(document.GetContent())!;
        Assert.StartsWith("3.1.", result["openapi"]!.GetValue<string>());
        var schemas = result["components"]!["schemas"]!;
        var line = schemas["orders.Line"]!;
        const string item = "#/components/schemas/orders.Item";
        Assert.Equal(item, line["$ref"]!.GetValue<string>());
        Assert.Equal("#/components/schemas/billing.Amount", line["$defs"]!["amount"]!["$ref"]!.GetValue<string>());
        Assert.Equal("#/components/schemas/orders.Line/%24defs/amount", line["if"]!["properties"]!["price"]!["$ref"]!.GetValue<string>());
        Assert.Equal(item, line["then"]!["dependentSchemas"]!["price"]!["$ref"]!.GetValue<string>());
        Assert.Equal(item, line["else"]!["patternProperties"]!["^price"]!["$ref"]!.GetValue<string>());
        Assert.Equal(item, line["prefixItems"]![0]!["$ref"]!.GetValue<string>());
        Assert.True(line["prefixItems"]![1]!.GetValue<bool>());
        Assert.False(line["items"]!.GetValue<bool>());
        Assert.False(schemas["billing.Never"]!.GetValue<bool>());
        Assert.Equal(item, line["unevaluatedProperties"]!["$ref"]!.GetValue<string>());
        Assert.Equal("data", line["examples"]![0]!["$ref"]!.GetValue<string>());
        Assert.Equal("data", line["const"]!["$ref"]!.GetValue<string>());
        Assert.Equal("data", line["x-note"]!["$ref"]!.GetValue<string>());
        Assert.Equal("0.1234567890123456789012345678", schemas["billing.Amount"]!["exclusiveMinimum"]!.ToJsonString());
        var properties = schemas["orders.Item"]!["properties"]!;
        Assert.Equal("18446744073709551615", properties["id"]!["maximum"]!.ToJsonString());
        Assert.Equal("""["integer","null"]""", properties["id"]!["type"]!.ToJsonString());
        Assert.Equal("order", properties["kind"]!["const"]!.GetValue<string>());
        var get = result["paths"]!["/orders/items"]!["get"]!;
        Assert.Empty(get["security"]![0]!["orders.Bearer"]!.AsArray());
        var payload = get["responses"]!["200"]!["content"]!["application/json"]!["schema"]!;
        Assert.Equal(item, payload["$ref"]!.GetValue<string>());
        Assert.Equal("item payload", payload["description"]!.GetValue<string>());
    }

    [Fact]
    public async Task Reference_object_preserves_summary_and_description_and_operation_can_opt_out_of_root_security()
    {
        var root = JsonNode.Parse(Document)!;
        var get = root["paths"]!["/api/items"]!["get"]!;
        get["security"] = new JsonArray();
        root["components"]!["responses"] = new JsonObject { ["Ok"] = get["responses"]!["200"]!.DeepClone() };
        get["responses"]!["200"] = JsonNode.Parse("""{"$ref":"#/components/responses/Ok","summary":"done","description":"override"}""");
        var result = JsonNode.Parse((await Merge(root.ToJsonString(), Billing)).GetContent())!;
        var operation = result["paths"]!["/orders/items"]!["get"]!;
        Assert.Empty(operation["security"]!.AsArray());
        var response = operation["responses"]!["200"]!;
        Assert.Equal("#/components/responses/orders.Ok", response["$ref"]!.GetValue<string>());
        Assert.Equal("done", response["summary"]!.GetValue<string>());
        Assert.Equal("override", response["description"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rejects_mixed_families_in_either_order(bool first31)
    {
        var error = await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() =>
            first31 ? Merge(Document, OpenApi) : Merge(OpenApi, Document));
        Assert.Contains("3.0", error.Reason);
        Assert.Contains("3.1", error.Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Non_default_schema_dialects_are_opaque_for_independent_read_only(bool documentLevel)
    {
        const string dialect = "http://json-schema.org/draft-07/schema#";
        var root = JsonNode.Parse("""
            {"info":{"version":"1","title":"legacy"},"components":{"schemas":{
              "Tuple":{"type":"array","items":[{"type":"string"}]}}},"openapi":"3.1.0"}
            """)!;
        if (documentLevel) root["jsonSchemaDialect"] = dialect;
        else root["components"]!["schemas"]!["Tuple"]!["$schema"] = dialect;
        var bytes = Encoding.UTF8.GetBytes(root.ToJsonString());
        var document = SwaggerDocumentAggregator.Validate("orders", bytes, default);
        Assert.Equal(bytes, document.GetContent());
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(root.ToJsonString(), Billing));
    }

    [Theory]
    [InlineData("jsonSchemaDialect", "\"https://example.org/dialect\"")]
    [InlineData("webhooks", """{"created":{"post":{"responses":{"200":{"description":"ok"}}}}}""")]
    [InlineData("pathItems", """{"Reusable":{}}""")]
    [InlineData("$id", "\"https://example.org/schema\"")]
    [InlineData("$dynamicRef", "\"#meta\"")]
    [InlineData("$anchor", "\"item\"")]
    [InlineData("$schema", "\"https://example.org/dialect\"")]
    public async Task Preserves_independent_documents_but_refuses_unsupported_semantics_on_merge(string key, string json)
    {
        var root = JsonNode.Parse(Document)!;
        var parent = key switch
        {
            "webhooks" or "jsonSchemaDialect" => root,
            "pathItems" => root["components"]!,
            _ => root["components"]!["schemas"]!["Item"]!
        };
        parent[key] = JsonNode.Parse(json);
        var source = root.ToJsonString();
        var bytes = Encoding.UTF8.GetBytes(source);
        Assert.Equal(bytes, SwaggerDocumentAggregator.Validate("orders", bytes, default).GetContent());
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(source, Billing));
    }

    [Theory]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"paths":{"/p":{"get":{"tags":[null]}}}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"paths":{},"jsonSchemaDialect":12}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"components":{"schemas":{"T":{"$schema":{}}}}}""")]
    [InlineData("""{"openapi":"3.1.x","info":{"title":"T","version":"1"},"paths":{}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{},"paths":{}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"paths":[],"paths":{}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"paths":{"/p":{"get":{"responses":{"200":{}}}}}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"components":{"schemas":{"T":{"type":["null","null"]}}}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"components":{"schemas":{"T":{"properties":{"id":{"type":"int"}}}}}}""")]
    [InlineData("""{"openapi":"3.1.0","info":{"title":"T","version":"1"},"components":{"schemas":{"T":{"exclusiveMinimum":true}}}}""")]
    [InlineData("openapi: 3.1.0\ninfo:\n  title: T\n  version: '1'\npaths: []")]
    public void Rejects_invalid_or_unsupported_input(string source)
    {
        var error = Assert.Throws<SwaggerDocumentAggregationException>(() =>
            SwaggerDocumentAggregator.Validate("orders", Encoding.UTF8.GetBytes(source), default));
        Assert.Equal(SwaggerAggregationFailure.InvalidDocument, error.Failure);
    }

    [Theory]
    [InlineData("https://other.internal/spec#/components/schemas/Amount")]
    [InlineData("https://billing.internal/spec#/components/schemas/Missing")]
    public async Task Rejects_unmappable_nested_references_without_fetching_them(string reference)
    {
        var root = JsonNode.Parse(Document)!;
        root["components"]!["schemas"]!["Item"]!["contains"] = new JsonObject { ["$ref"] = reference };
        var handler = new RecordingHandler((request, _) => Task.FromResult(Response(
            request.RequestUri!.Host == "orders.internal" ? root.ToJsonString() : Billing)));
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(handler));
        Assert.Equal(new[] { "orders.internal", "billing.internal" }, handler.Requests.Select(request => request.Uri.Host));
    }

    private static Task<SwaggerAggregatedDocument> Merge(string orders, string billing) =>
        Merge(new RecordingHandler((request, _) =>
            Task.FromResult(Response(request.RequestUri!.Host == "orders.internal" ? orders : billing))));

    private static async Task<SwaggerAggregatedDocument> Merge(RecordingHandler handler)
    {
        var options = new SwaggerAggregationOptions();
        var merge = new SwaggerMergeOptions { GatewayServer = new Uri("https://gateway.invalid/") };
        foreach (var id in new[] { "orders", "billing" })
        {
            options.Services.Add(id, new SwaggerAggregationService { DocumentUri = new Uri($"https://{id}.internal/spec") });
            merge.Services.Add(id, new SwaggerMergeRoute { Namespace = id, StripPrefix = "/api", PathPrefix = "/" + id });
        }
        using var aggregator = new SwaggerDocumentAggregator(options, new HttpClient(handler));
        return await new SwaggerDocumentMerger(aggregator, new MergeConfiguration(merge, new AggregationConfiguration(options))).MergeAsync();
    }
}
