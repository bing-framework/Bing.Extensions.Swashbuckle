using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class SwaggerOutputContractTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Swagger2_http_maps_bearer_and_preserves_OpenApi3(bool cache)
    {
        var original = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "Bearer" };
        await using var app = await Start(original, cache: cache);
        using var doc = JsonDocument.Parse(await app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json"));
        var scheme = doc.RootElement.GetProperty("securityDefinitions").GetProperty("auth");
        Assert.Equal("apiKey", scheme.GetProperty("type").GetString());
        Assert.Equal("header", scheme.GetProperty("in").GetString());
        Assert.Equal("Authorization", scheme.GetProperty("name").GetString());
        Assert.Contains("Bearer <token>", scheme.GetProperty("description").GetString());
        Assert.Empty(doc.RootElement.GetProperty("paths").GetProperty("/profile").GetProperty("get")
            .GetProperty("security")[0].GetProperty("auth").EnumerateArray());
        Assert.Equal(SecuritySchemeType.Http, original.Type);
        var source = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal(SecuritySchemeType.Http, source.Components.SecuritySchemes["auth"].Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Swagger2_http_reports_unrepresentable_schemes(bool oidc)
    {
        await using var app = await Start(oidc
            ? new OpenApiSecurityScheme { Type = SecuritySchemeType.OpenIdConnect, OpenIdConnectUrl = new Uri("https://example.test/metadata") }
            : new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Cookie, Name = "session" });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json"));
        Assert.Contains("auth", error.Message);
        Assert.Contains("v1", error.Message);
        Assert.Contains("PreSerializeFilters", error.Message);
    }

    [Fact]
    public async Task Swagger2_allows_host_to_select_a_compatible_scheme_before_conversion()
    {
        await using var app = await Start(new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie, Name = "session" }, options =>
            options.PreSerializeFilters.Add((doc, _) => doc.Components.SecuritySchemes["auth"] =
                new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "basic" }));
        using var doc = JsonDocument.Parse(await app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json"));
        Assert.Equal("basic", doc.RootElement.GetProperty("securityDefinitions").GetProperty("auth").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("POST", true)]
    [InlineData("PUT", true)]
    [InlineData("PATCH", false)]
    public async Task Multipart_keeps_route_parameters_and_emits_file(string method, bool clear)
    {
        var builder = Builder();
        builder.Services.AddSwaggerEx(o => o.AddSwaggerGenAction = swagger =>
        {
            swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "Upload", Version = "v1" });
            swagger.ShowFileParameter();
        });
        await using var app = builder.Build();
        app.UseSwaggerEx();
        const string route = "/items/{id}/upload";
        app.MapMethods(route, new[] { method }, (int id, HttpRequest request) => Results.Ok(id))
            .Accepts<UploadForm>("multipart/form-data")
            .WithMetadata(new SwaggerUploadAttribute { ClearOtherParameters = clear });
        await app.StartAsync();
        using var doc = JsonDocument.Parse(await app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json"));
        var operation = doc.RootElement.GetProperty("paths").GetProperty(route).GetProperty(method.ToLowerInvariant());
        var parameter = Assert.Single(operation.GetProperty("parameters").EnumerateArray());
        Assert.Equal("id", parameter.GetProperty("name").GetString());
        Assert.Equal("path", parameter.GetProperty("in").GetString());
        Assert.True(parameter.GetProperty("required").GetBoolean());
        var schema = operation.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Equal("binary", schema.GetProperty("properties").GetProperty("file").GetProperty("format").GetString());
        Assert.Contains(schema.GetProperty("required").EnumerateArray(), field => field.GetString() == "file");
    }

    private static WebApplicationBuilder Builder()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        return builder;
    }

    private static async Task<WebApplication> Start(OpenApiSecurityScheme scheme, Action<SwaggerOptions> configure = null, bool cache = true)
    {
        var builder = Builder();
        builder.Services.AddSwaggerEx(options =>
        {
            options.EnableCached = cache;
            options.AddSwaggerGenAction = swagger =>
            {
                swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "Security", Version = "v1" });
                swagger.AddSecurityDefinition("auth", scheme);
                swagger.ShowAuthorizeInfo();
            };
            options.UseSwaggerAction = swagger =>
            {
#if NET8_0_OR_GREATER
                swagger.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi2_0;
#else
                swagger.SerializeAsV2 = true;
#endif
                configure?.Invoke(swagger);
            };
        });
        var app = builder.Build();
        app.UseSwaggerEx();
        app.MapGet("/profile", () => Results.Ok()).RequireAuthorization();
        await app.StartAsync();
        return app;
    }

    private record UploadForm(string Note);
}
