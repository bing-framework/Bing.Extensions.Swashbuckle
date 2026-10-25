using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Internals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public sealed class ExportTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "swagger-export-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task All_registered_documents_export_in_stable_order_with_lossless_values_and_offline_content()
    {
        var source = Document();
        using var services = Services(new Provider(source));
        var files = await services.ExportSwaggerAsync(options => options.OutputDirectory = _directory);
        Assert.Equal(8, files.Count);
        Assert.EndsWith("openapi-v1.json", files[0]);
        var json = File.ReadAllText(files[0]);
        Assert.Contains("18446744073709551615", json);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(ulong.MaxValue, parsed.RootElement.GetProperty("x-limit").GetUInt64());
        var yaml = File.ReadAllText(Path.Combine(_directory, "openapi-v1.yaml"));
        Assert.Contains("18446744073709551615", yaml);
        new OpenApiStringReader().Read(yaml, out var diagnostics);
        Assert.Empty(diagnostics.Errors);
        var html = File.ReadAllText(Path.Combine(_directory, "openapi-v1.html"));
        Assert.Contains("charset=\"utf-8\"", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<link", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("POST /items", html);
        Assert.Contains("18446744073709551615", html);
        Assert.Contains("## POST /items", File.ReadAllText(Path.Combine(_directory, "openapi-v1.md")));
    }

    [Fact]
    public async Task Swagger2_uses_single_examples_and_transform_does_not_mutate_provider_document()
    {
        var source = Document();
        using var services = Services(new Provider(source));
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("v2");
            options.SerializeAsV2 = true;
            options.Formats = SwaggerExportFormat.Json;
            options.TransformDocument = (_, document) => document.Info.Title = "offline";
        });
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(_directory, "openapi-v2.json")));
        Assert.Equal("2.0", json.RootElement.GetProperty("swagger").GetString());
        Assert.Equal("offline", json.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.Equal("preferred", json.RootElement.GetProperty("paths").GetProperty("/items").GetProperty("post")
            .GetProperty("responses").GetProperty("200").GetProperty("examples").GetProperty("application/json").GetString());
        Assert.Equal("<script>alert(1)</script>", source.Info.Title);
        Assert.Equal(2, source.Paths["/items"].Operations[OperationType.Post].Responses["200"].Content["application/json"].Examples.Count);
    }

    [Fact]
    public async Task Sync_only_provider_receives_host_and_base_path_and_safe_filenames()
    {
        var provider = new Provider(Document());
        using var services = Services(provider);
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("../custom/version");
            options.Formats = SwaggerExportFormat.Json;
            options.Host = "api.example.test";
            options.BasePath = "/prefix";
        });
        Assert.Equal(("../custom/version", "api.example.test", "/prefix"), provider.LastRequest);
        Assert.Single(Directory.GetFiles(_directory));
        Assert.Contains("%2F", Path.GetFileName(Directory.GetFiles(_directory)[0]));
    }

    [Theory]
    [InlineData("bearer", "basic")]
    [InlineData("Bearer", "Basic")]
    public async Task Swagger2_maps_Bearer_to_its_wire_header_and_preserves_basic_and_references(string bearer, string basic)
    {
        var source = Document();
        source.Components = new OpenApiComponents { SecuritySchemes =
        {
            ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = bearer },
            ["Basic"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = basic }
        } };
        source.SecurityRequirements.Add(new OpenApiSecurityRequirement
        { [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>() });
        using var services = Services(new Provider(source));
        var files = await services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.SerializeAsV2 = true; options.Formats = SwaggerExportFormat.Json; });
        using var json = JsonDocument.Parse(File.ReadAllText(files[0]));
        var security = json.RootElement.GetProperty("securityDefinitions");
        Assert.Equal("apiKey", security.GetProperty("Bearer").GetProperty("type").GetString());
        Assert.Equal("Authorization", security.GetProperty("Bearer").GetProperty("name").GetString());
        Assert.Equal("header", security.GetProperty("Bearer").GetProperty("in").GetString());
        Assert.Equal("basic", security.GetProperty("Basic").GetProperty("type").GetString());
        Assert.True(json.RootElement.GetProperty("security")[0].TryGetProperty("Bearer", out _));
        Assert.Equal(SecuritySchemeType.Http, source.Components.SecuritySchemes["Bearer"].Type);
    }

    [Theory]
    [InlineData("cookie")]
    [InlineData("oidc")]
    [InlineData("multi-oauth")]
    public async Task Swagger2_rejects_unrepresentable_security_with_actionable_diagnostic(string kind)
    {
        var source = Document();
        var scheme = kind switch
        {
            "cookie" => new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Cookie, Name = "session" },
            "oidc" => new OpenApiSecurityScheme { Type = SecuritySchemeType.OpenIdConnect, OpenIdConnectUrl = new Uri("https://example.test/.well-known/openid-configuration") },
            _ => new OpenApiSecurityScheme { Type = SecuritySchemeType.OAuth2, Flows = new OpenApiOAuthFlows
            {
                Implicit = new OpenApiOAuthFlow { AuthorizationUrl = new Uri("https://example.test/auth") },
                Password = new OpenApiOAuthFlow { TokenUrl = new Uri("https://example.test/token") }
            } }
        };
        source.Components = new OpenApiComponents { SecuritySchemes = { ["Unsupported"] = scheme } };
        using var services = Services(new Provider(source));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.SerializeAsV2 = true; }));
        Assert.Contains("Unsupported", error.Message);
        Assert.Contains("v1", error.Message);
        Assert.Contains("TransformDocument", error.Message);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task Async_provider_is_preferred_and_scoped_dependencies_are_disposed()
    {
        var provider = new AsyncProvider();
        var collection = new ServiceCollection();
        collection.AddScoped<IAsyncSwaggerProvider>(_ => provider);
        using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = _directory;
            options.DocumentNames.Add("custom");
        });
        Assert.Equal(1, provider.Calls);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task Export_waits_for_async_only_scoped_disposal_exactly_once()
    {
        var provider = new AsyncOnlyDisposableProvider();
        var collection = new ServiceCollection();
        collection.AddScoped<IAsyncSwaggerProvider>(_ => provider);
        using var services = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.DocumentNames.Add("custom"); });
        Assert.Equal(1, provider.Disposals);
        Assert.True(provider.Completed);
    }

    [Fact]
    public async Task Generation_failure_does_not_write_partial_outputs_or_replace_existing_files()
    {
        Directory.CreateDirectory(_directory);
        var prior = Path.Combine(_directory, "openapi-v1.json");
        File.WriteAllText(prior, "previous");
        using var services = Services(new Provider(Document()) { FailOn = "v2" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.ExportSwaggerAsync(options => options.OutputDirectory = _directory));
        Assert.Equal("previous", File.ReadAllText(prior));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Cancellation_is_honored_before_generation()
    {
        var provider = new Provider(Document());
        using var services = Services(provider);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.ExportSwaggerAsync(
            options => options.OutputDirectory = _directory, new CancellationToken(true)));
        Assert.Null(provider.LastRequest);
        Assert.False(Directory.Exists(_directory));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public async Task Invalid_formats_are_rejected_before_generation(int formats)
    {
        using var services = Services(new Provider(Document()));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.Formats = (SwaggerExportFormat)formats; }));
    }

    [Fact]
    public async Task Document_names_that_collide_on_portable_filesystems_are_rejected()
    {
        using var services = Services(new Provider(Document()));
        await Assert.ThrowsAsync<ArgumentException>(() => services.ExportSwaggerAsync(options =>
        { options.OutputDirectory = _directory; options.DocumentNames.Add("A"); options.DocumentNames.Add("a"); }));
    }

    private static ServiceProvider Services(Provider provider)
    {
        var services = new ServiceCollection();
        services.Configure<SwaggerGeneratorOptions>(options =>
        { options.SwaggerDocs["v2"] = new OpenApiInfo(); options.SwaggerDocs["v1"] = new OpenApiInfo(); });
        services.AddSingleton<ISwaggerProvider>(provider);
        return services.BuildServiceProvider();
    }

    private static OpenApiDocument Document() => new()
    {
        Info = new OpenApiInfo { Title = "<script>alert(1)</script>", Version = "v1", Description = "离线说明" },
        Extensions = { ["x-limit"] = LosslessOpenApiJson.CreateAny("18446744073709551615") },
        Paths = new OpenApiPaths
        {
            ["/items"] = new OpenApiPathItem { Operations =
            {
                [OperationType.Post] = new OpenApiOperation
                {
                    Summary = "创建条目", OperationId = "CreateItem", Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse { Description = "成功", Content =
                        {
                            ["application/json"] = new OpenApiMediaType { Examples =
                            {
                                ["another"] = new OpenApiExample { Value = new OpenApiString("other") },
                                ["default"] = new OpenApiExample { Value = new OpenApiString("preferred") }
                            } }
                        } }
                    }
                }
            } }
        }
    };

    private sealed class Provider(OpenApiDocument document) : ISwaggerProvider
    {
        public string FailOn { get; set; }
        public (string, string, string)? LastRequest { get; private set; }
        public OpenApiDocument GetSwagger(string documentName, string host = null, string basePath = null)
        {
            LastRequest = (documentName, host, basePath);
            if (documentName == FailOn) throw new InvalidOperationException("generation failed");
            return document;
        }
    }

    private sealed class AsyncProvider : IAsyncSwaggerProvider, IDisposable
    {
        public int Calls { get; private set; }
        public bool Disposed { get; private set; }
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        { Calls++; return Task.FromResult(Document()); }
        public void Dispose() => Disposed = true;
    }

    private sealed class AsyncOnlyDisposableProvider : IAsyncSwaggerProvider, IAsyncDisposable
    {
        public int Disposals { get; private set; }
        public bool Completed { get; private set; }
        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null) => Task.FromResult(Document());
        public async ValueTask DisposeAsync()
        {
            Disposals++;
            await Task.Yield();
            Completed = true;
        }
    }

    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
