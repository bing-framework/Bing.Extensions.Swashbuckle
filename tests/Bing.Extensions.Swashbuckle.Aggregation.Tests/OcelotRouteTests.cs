using System.Text.Json;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class OcelotRouteTests
{
    [Fact]
    public void Camel_case_gateway_configuration_uses_web_defaults()
    {
        using var config = JsonDocument.Parse("""
            {"routes":[{"serviceName":"orders","upstreamPathTemplate":"/shop/{rest}","downstreamPathTemplate":"/api/{rest}"}]}
            """);
        var options = new SwaggerMergeOptions();
        options.AddOcelotRoutes(config.RootElement);
        Assert.Equal("/shop", options.Services["orders"].PathPrefix);
    }

    [Fact]
    public void Routes_use_explicit_keys_and_map_downstream_paths_to_upstream_prefixes()
    {
        using var config = JsonDocument.Parse("""
            {"Routes":[
              {"ServiceName":"orders","UpstreamPathTemplate":"/shop/{everything}","DownstreamPathTemplate":"/api/{everything}","UpstreamHttpMethod":[]},
              {"SwaggerKey":"stock","ServiceName":"inventory-api","UpstreamPathTemplate":"/{rest}","DownstreamPathTemplate":"/inventory/{rest}"}
            ]}
            """);
        var options = new SwaggerMergeOptions();
        options.AddOcelotRoutes(config.RootElement);
        var orders = options.Services["orders"];
        Assert.Equal("orders", orders.Namespace);
        Assert.Equal("/shop", orders.PathPrefix);
        Assert.Equal("/api", orders.StripPrefix);
        Assert.Equal("", options.Services["stock"].PathPrefix);
        Assert.Equal("/inventory", options.Services["stock"].StripPrefix);
    }

    [Theory]
    [InlineData("UpstreamPathTemplate", "\"/shop/{id}/details\"")]
    [InlineData("UpstreamPathTemplate", "\"/shop/{other}\"")]
    [InlineData("DownstreamPathTemplate", "\"/api/orders\"")]
    [InlineData("DownstreamPathTemplate", "\"/api/../{rest}\"")]
    [InlineData("UpstreamHttpMethod", "[\"Get\"]")]
    [InlineData("DownstreamHttpMethod", "\"POST\"")]
    [InlineData("UpstreamHost", "\"orders.example.com\"")]
    [InlineData("UpstreamHeaderTemplates", "{\"X-Client\":\"a\"}")]
    [InlineData("ChangeDownstreamPathTemplate", "{\"rest\":\"Claims[sub] > value\"}")]
    [InlineData("ServiceName", "\"orders\"")]
    [InlineData("ServiceName", "null")]
    public void Unrepresentable_or_duplicate_routes_leave_options_unchanged(string field, string value)
    {
        var config = JsonNode.Parse("""
            {"Routes":[
              {"ServiceName":"orders","UpstreamPathTemplate":"/shop/{rest}","DownstreamPathTemplate":"/api/{rest}"},
              {"ServiceName":"inventory","UpstreamPathTemplate":"/stock/{rest}","DownstreamPathTemplate":"/api/{rest}"}
            ]}
            """)!;
        config["Routes"]![1]![field] = JsonNode.Parse(value);
        var options = new SwaggerMergeOptions();
        Assert.Throws<ArgumentException>(() => options.AddOcelotRoutes(JsonSerializer.SerializeToElement(config)));
        Assert.Empty(options.Services);
    }
}
