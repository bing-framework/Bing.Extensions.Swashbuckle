using System.Globalization;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class LosslessOpenApiTests
{
    [Fact]
    public async Task Unsigned_values_survive_cache_enum_examples_extensions_and_independent_documents()
    {
        const string value = "18446744073709551615";
        var document = new OpenApiDocument
        {
            Info = new OpenApiInfo { Title = "Unsigned", Version = "v1" }, Paths = new OpenApiPaths(),
            Components = new OpenApiComponents { Schemas = new Dictionary<string, OpenApiSchema>
            {
                ["Value"] = new() { Type = "integer", Maximum = ulong.MaxValue, Enum = new List<IOpenApiAny> { LosslessOpenApiJson.CreateAny(value) },
                    Example = LosslessOpenApiJson.CreateAny("{\"最大\":" + value + ",\"literal\":\"" + value + "\"}") }
            } }
        };
        document.Extensions["x-large"] = LosslessOpenApiJson.CreateAny(value);
        document.Paths["/values"] = new OpenApiPathItem { Operations = new Dictionary<OperationType, OpenApiOperation>
        {
            [OperationType.Get] = new() { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse
            {
                Description = "Values", Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new()
                { Examples = new Dictionary<string, OpenApiExample> { ["maximum"] = new() { Value = LosslessOpenApiJson.CreateAny(value) } } } }
            } } }
        } };
        var cache = new SwaggerDocumentCache();
        var snapshot = CachingSwaggerProvider.Serialize(document);
        Assert.Contains(value, snapshot);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var restored = await cache.GetAsync("v1", null, null, 1, () => Task.FromResult(snapshot));
            Assert.Equal(ulong.MaxValue, Assert.IsType<OpenApiUnsignedLong>(restored.Components.Schemas["Value"].Enum.Single()).Value);
            Assert.Equal(ulong.MaxValue, Assert.IsType<OpenApiUnsignedLong>(restored.Extensions["x-large"]).Value);
            Assert.Equal((decimal)ulong.MaxValue, restored.Components.Schemas["Value"].Maximum);
            Assert.Equal(ulong.MaxValue, Assert.IsType<OpenApiUnsignedLong>(restored.Paths["/values"].Operations[OperationType.Get]
                .Responses["200"].Content["application/json"].Examples["maximum"].Value).Value);
            var example = Assert.IsType<OpenApiObject>(restored.Components.Schemas["Value"].Example);
            Assert.Equal(value, Assert.IsType<OpenApiString>(example["literal"]).Value);
            Assert.Equal(ulong.MaxValue, Assert.IsType<OpenApiUnsignedLong>(example["最大"]).Value);
            using var json = new StringWriter(CultureInfo.InvariantCulture);
            restored.SerializeAsV2(new OpenApiJsonWriter(json));
            Assert.Contains(value, json.ToString());
            using var yaml = new StringWriter(CultureInfo.InvariantCulture);
            restored.SerializeAsV3(new OpenApiYamlWriter(yaml));
            Assert.Contains("- " + value, yaml.ToString());
            Assert.DoesNotContain("bing-uint64-", CachingSwaggerProvider.Serialize(restored));
            restored.Components.Schemas["Value"].Enum.Clear();
        }
    }
}
