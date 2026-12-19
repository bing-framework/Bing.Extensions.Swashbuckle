using System.Text;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class FormatMergeTests
{
    internal const string Yaml31 = """
        openapi: 3.1.0
        info: {title: orders-new, version: '1'}
        security: [{Bearer: []}]
        paths:
          /api/items:
            get:
              responses:
                '200':
                  description: ok
                  content:
                    application/json:
                      schema: {$ref: '#/components/schemas/Item', description: item payload}
        components:
          securitySchemes:
            Bearer: {type: http, scheme: bearer}
          schemas:
            Item:
              type: object
              properties:
                id: {type: [integer, 'null'], maximum: 18446744073709551615}
                code: {type: string, example: '0012'}
                kind: {const: order}
                amount: &price {type: number, exclusiveMinimum: 0.1234567890123456789012345678}
                price: *price
              examples:
                - {flag: true, empty: null, text: 'false', amount: 1.2300e+20, $ref: payload}
        """;

    internal const string Legacy = """
        {"swagger":"2.0","info":{"title":"orders-new","version":"1"},
         "produces":["application/json"],"consumes":["application/json"],
         "securityDefinitions":{"Bearer":{"type":"apiKey","name":"Authorization","in":"header"}},"security":[{"Bearer":[]}],
         "paths":{"/api/items":{"get":{"parameters":[{"$ref":"#/parameters/Filter"}],
           "responses":{"200":{"description":"ok","schema":{"$ref":"#/definitions/Item"},
             "headers":{"X-Count":{"type":"integer"}},"examples":{"application/json":{"$ref":"business","id":18446744073709551615}}}}},
           "post":{"security":[],"parameters":[{"in":"body","name":"data","required":true,"schema":{"$ref":"#/definitions/Item"}}],
             "responses":{"201":{"$ref":"#/responses/Created"}}}}},
         "parameters":{"Filter":{"name":"ids","in":"query","type":"array","items":{"type":"integer"},"collectionFormat":"multi"}},
         "responses":{"Created":{"description":"created","schema":{"$ref":"#/definitions/Item"}}},
         "definitions":{"Item":{"type":"object","properties":{"id":{"type":"integer","maximum":18446744073709551615},
           "next":{"$ref":"#/definitions/Item"},"price":{"type":"number","minimum":0.1234567890123456789012345678}}}}}
        """;

    [Fact]
    public async Task Yaml_preserves_bytes_and_merges_with_json_using_exact_scalars_and_aliases()
    {
        var document = SwaggerDocumentAggregator.Validate("orders", Encoding.UTF8.GetBytes(Yaml31), default);
        Assert.StartsWith("application/yaml", document.ContentType);
        Assert.Equal(Yaml31, Encoding.UTF8.GetString(document.GetContent()));
        var root = await Merge(Yaml31, OpenApi31Tests.Document);
        var item = root["components"]!["schemas"]!["orders.Item"]!;
        var properties = item["properties"]!;
        Assert.Equal("18446744073709551615", properties["id"]!["maximum"]!.ToJsonString());
        Assert.Equal("0012", properties["code"]!["example"]!.GetValue<string>());
        Assert.Equal("0.1234567890123456789012345678", properties["price"]!["exclusiveMinimum"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(properties["price"], properties["amount"]));
        var data = item["examples"]![0]!;
        Assert.True(data["flag"]!.GetValue<bool>());
        Assert.True(data.AsObject().ContainsKey("empty"));
        Assert.Null(data["empty"]);
        Assert.Equal("false", data["text"]!.GetValue<string>());
        Assert.Equal("1.2300e+20", data["amount"]!.ToJsonString());
        Assert.Equal("payload", data["$ref"]!.GetValue<string>());
        Assert.NotNull(root["paths"]!["/billing/items"]);
    }

    [Theory]
    [InlineData(Yaml)]
    [InlineData("{openapi: 3.0.3, info: {title: Orders, version: '1'}, paths: {}}")]
    public async Task Yaml_30_block_and_flow_mix_with_30_json(string source)
    {
        var original = SwaggerDocumentAggregator.Validate("orders", Encoding.UTF8.GetBytes(source), default);
        Assert.StartsWith("application/yaml", original.ContentType);
        var root = await Merge(source, OpenApi);
        Assert.Equal("3.0.3", root["openapi"]!.GetValue<string>());
        Assert.Equal("Orders", root["x-merged-sources"]!["orders"]!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task Yaml_rewrites_alias_and_cross_service_refs_but_keeps_quoted_text()
    {
        var yaml = """
            openapi: 3.1.1
            info: {title: 'true', version: "123"}
            components:
              schemas:
                A: &remote {$ref: 'https://billing.internal/spec#/components/schemas/Item'}
                B: *remote
                Data:
                  example: |-
                    true
                    0123
            """;
        var root = await Merge(yaml, OpenApi31Tests.Document);
        var schemas = root["components"]!["schemas"]!;
        foreach (var name in new[] { "orders.A", "orders.B" })
            Assert.Equal("#/components/schemas/billing.Item", schemas[name]!["$ref"]!.GetValue<string>());
        Assert.Equal("true\n0123", schemas["orders.Data"]!["example"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("x: {a: 1, 'a': 2}")]
    [InlineData("x: .nan")]
    [InlineData("x: 0x1A")]
    [InlineData("x: !custom value")]
    [InlineData("x: {<<: {a: 1}}")]
    [InlineData("x: &a [*a]")]
    [InlineData("x: *missing")]
    public void Yaml_rejects_ambiguous_or_unsupported_forms(string example)
    {
        var source = Yaml31 + "\n" + example;
        Assert.Throws<SwaggerDocumentAggregationException>(() =>
            SwaggerDocumentAggregator.Validate("orders", Encoding.UTF8.GetBytes(source), default));
    }

    [Fact]
    public async Task Yaml_expanded_aliases_observe_merge_budget_even_for_discarded_extensions()
    {
        var yaml = Yaml31 + "\nx-note: &note " + new string('x', 256) + "\nx-copies: [" + string.Join(',', Enumerable.Repeat("*note", 30)) + "]";
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(yaml, OpenApi31Tests.Document, 4096));
    }

    [Fact]
    public async Task Swagger2_maps_parameters_body_headers_responses_security_and_precise_examples()
    {
        var root = await Merge(Legacy, OpenApi);
        Assert.Equal("3.0.3", root["openapi"]!.GetValue<string>());
        var path = root["paths"]!["/orders/items"]!;
        var get = path["get"]!;
        var post = path["post"]!;
        var components = root["components"]!;
        var filter = components["parameters"]!["orders.Filter"]!;
        Assert.Equal("#/components/parameters/orders.Filter", get["parameters"]![0]!["$ref"]!.GetValue<string>());
        Assert.True(filter["explode"]!.GetValue<bool>());
        Assert.Equal("integer", filter["schema"]!["items"]!["type"]!.GetValue<string>());
        Assert.Equal("apiKey", components["securitySchemes"]!["orders.Bearer"]!["type"]!.GetValue<string>());
        Assert.NotNull(get["security"]![0]!["orders.Bearer"]);
        Assert.Empty(post["security"]!.AsArray());
        Assert.True(post["requestBody"]!["required"]!.GetValue<bool>());
        Assert.Equal("#/components/schemas/orders.Item", post["requestBody"]!["content"]!["application/json"]!["schema"]!["$ref"]!.GetValue<string>());
        Assert.Equal("#/components/responses/orders.Created", post["responses"]!["201"]!["$ref"]!.GetValue<string>());
        var response = get["responses"]!["200"]!;
        Assert.Equal("integer", response["headers"]!["X-Count"]!["schema"]!["type"]!.GetValue<string>());
        var media = response["content"]!["application/json"]!;
        Assert.Equal("#/components/schemas/orders.Item", media["schema"]!["$ref"]!.GetValue<string>());
        Assert.Equal("business", media["example"]!["$ref"]!.GetValue<string>());
        Assert.Equal("18446744073709551615", media["example"]!["id"]!.ToJsonString());
        var properties = components["schemas"]!["orders.Item"]!["properties"]!;
        Assert.Equal("#/components/schemas/orders.Item", properties["next"]!["$ref"]!.GetValue<string>());
        Assert.Equal("0.1234567890123456789012345678", properties["price"]!["minimum"]!.ToJsonString());
    }

    [Fact]
    public async Task Swagger2_yaml_and_json_support_cross_service_definitions_and_basic_auth()
    {
        const string yaml = """
            swagger: '2.0'
            info: {title: Service, version: '1'}
            paths: {}
            securityDefinitions: {Basic: {type: basic}}
            definitions:
              Remote: {$ref: 'https://billing.internal/spec#/definitions/Item'}
            """;
        var root = await Merge(yaml, Legacy);
        var components = root["components"]!;
        Assert.Equal("#/components/schemas/billing.Item", components["schemas"]!["orders.Remote"]!["$ref"]!.GetValue<string>());
        Assert.Equal("basic", components["securitySchemes"]!["orders.Basic"]!["scheme"]!.GetValue<string>());
    }

    [Fact]
    public async Task Swagger2_honors_operation_media_overrides_and_converts_oauth_flows_and_discriminator()
    {
        var source = JsonNode.Parse(Legacy)!;
        var path = source["paths"]!["/api/items"]!;
        path["post"]!["consumes"] = new JsonArray("application/xml", "application/json");
        source["securityDefinitions"]!["OAuth"] = JsonNode.Parse("""
            {"type":"oauth2","flow":"accessCode","authorizationUrl":"https://login.example/authorize",
             "tokenUrl":"https://login.example/token","scopes":{"read":"Read orders"}}
            """);
        source["definitions"]!["Base"] = JsonNode.Parse("""
            {"type":"object","discriminator":"kind","required":["kind"],"properties":{"kind":{"type":"string"}}}
            """);
        var root = await Merge(source.ToJsonString(), OpenApi);
        var content = root["paths"]!["/orders/items"]!["post"]!["requestBody"]!["content"]!;
        Assert.Equal(2, content.AsObject().Count);
        Assert.Equal("#/components/schemas/orders.Item", content["application/xml"]!["schema"]!["$ref"]!.GetValue<string>());
        var components = root["components"]!;
        Assert.Equal("kind", components["schemas"]!["orders.Base"]!["discriminator"]!["propertyName"]!.GetValue<string>());
        var flow = components["securitySchemes"]!["orders.OAuth"]!["flows"]!["authorizationCode"]!;
        Assert.Equal("Read orders", flow["scopes"]!["read"]!.GetValue<string>());
    }

    [Fact]
    public async Task Swagger2_operation_schemes_are_replaced_by_the_gateway()
    {
        var source = JsonNode.Parse(Legacy)!;
        source["paths"]!["/api/items"]!["get"]!["schemes"] = new JsonArray("https");
        var result = await Merge(source.ToJsonString(), OpenApi);
        Assert.False(result["paths"]!["/orders/items"]!["get"]!.AsObject().ContainsKey("schemes"));
        Assert.Equal("https://gateway.invalid/", result["servers"]![0]!["url"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("https", true)]
    [InlineData("unknown", false)]
    public void Swagger2_yaml_operation_schemes_are_checked_without_rewriting_the_source(string protocol, bool supported)
    {
        var text = $$"""
            swagger: '2.0'
            info: {title: Service, version: '1'}
            paths:
              /api/items:
                get:
                  schemes: [{{protocol}}]
                  responses:
                    '204': {description: ok}
            """;
        var bytes = Encoding.UTF8.GetBytes(text);
        if (supported) Assert.Equal(bytes, SwaggerDocumentAggregator.Validate("orders", bytes, default).GetContent());
        else Assert.Throws<SwaggerDocumentAggregationException>(() => SwaggerDocumentAggregator.Validate("orders", bytes, default));
    }

    [Fact]
    public async Task Swagger2_shared_response_uses_the_operations_explicit_media_type()
    {
        var root = JsonNode.Parse(Legacy)!.AsObject();
        root.Remove("produces");
        var path = root["paths"]!["/api/items"]!;
        path["get"]!["produces"] = new JsonArray("application/json");
        path["post"]!["produces"] = new JsonArray("application/xml");
        var merged = await Merge(root.ToJsonString(), OpenApi);
        var content = merged["components"]!["responses"]!["orders.Created"]!["content"]!;
        Assert.Equal("#/components/schemas/orders.Item", content["application/xml"]!["schema"]!["$ref"]!.GetValue<string>());
        Assert.Single(content.AsObject());

        path["get"]!["responses"]!["200"] = JsonNode.Parse("""{"$ref":"#/responses/Created"}""");
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(root.ToJsonString(), OpenApi));
    }

    [Fact]
    public async Task Swagger2_rejects_form_data_without_a_lossless_mapping()
    {
        var root = JsonNode.Parse(Legacy)!;
        root["paths"]!["/api/items"]!["post"]!["parameters"] = JsonNode.Parse("""
            [{"name":"upload","in":"formData","type":"file"}]
            """);
        root["consumes"] = new JsonArray("multipart/form-data");
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(root.ToJsonString(), OpenApi));
    }

    [Fact]
    public void Swagger2_reader_refuses_unsupported_tsv()
    {
        var source = Legacy.Replace("multi", "tsv", StringComparison.Ordinal);
        Assert.Throws<SwaggerDocumentAggregationException>(() =>
            SwaggerDocumentAggregator.Validate("orders", Encoding.UTF8.GetBytes(source), default));
    }

    [Fact]
    public async Task Swagger2_refuses_missing_media_types()
    {
        var source = Legacy.Replace("\"produces\":[\"application/json\"],", "", StringComparison.Ordinal);
        await Assert.ThrowsAsync<SwaggerDocumentMergeException>(() => Merge(source, OpenApi));
    }

    private static async Task<JsonNode> Merge(string orders, string billing, int budget = 8 * 1024 * 1024)
    {
        var options = new SwaggerAggregationOptions();
        var merge = new SwaggerMergeOptions { GatewayServer = new Uri("https://gateway.invalid/"), MaxDocumentBytes = budget };
        foreach (var id in new[] { "orders", "billing" })
        {
            options.Services.Add(id, new SwaggerAggregationService { DocumentUri = new Uri($"https://{id}.internal/spec") });
            merge.Services.Add(id, new SwaggerMergeRoute { Namespace = id, StripPrefix = "/api", PathPrefix = "/" + id });
        }
        var handler = new RecordingHandler((request, _) =>
            Task.FromResult(Response(request.RequestUri!.Host == "orders.internal" ? orders : billing)));
        using var aggregator = new SwaggerDocumentAggregator(options, new HttpClient(handler));
        var result = await new SwaggerDocumentMerger(aggregator, new MergeConfiguration(merge, new AggregationConfiguration(options))).MergeAsync();
        return JsonNode.Parse(result.GetContent())!;
    }
}
