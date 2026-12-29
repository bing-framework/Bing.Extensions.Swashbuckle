using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
#if NET10_0_OR_GREATER
using Asp.Versioning;
using Microsoft.AspNetCore.Http.HttpResults;
#endif

namespace Bing.Extensions.Swashbuckle.Tests;

public class MinimalApiTests
{
    [Fact]
    public async Task Explicit_fallback_and_stacked_policies_match_HTTP_and_anonymous_overrides()
    {
        await using var app = await Start(fallback: true);
        var client = app.GetTestClient();
        using var doc = JsonDocument.Parse(await client.GetStringAsync("/swagger/Mixed/swagger.json"));
        var paths = doc.RootElement.GetProperty("paths");
        var routes = new[] { "/mixed/fallback", "/mixed/controller/editor" };
        foreach (var route in routes)
        {
            var operation = paths.GetProperty(route).GetProperty("get");
            Assert.Empty(operation.GetProperty("security")[0].GetProperty("Bearer").EnumerateArray());
            Assert.True(operation.GetProperty("responses").TryGetProperty("401", out _));
            Assert.True(operation.GetProperty("responses").TryGetProperty("403", out _));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(route)).StatusCode);
        }
        const string publicRoute = "/mixed/controller/public";
        Assert.Empty(paths.GetProperty(publicRoute).GetProperty("get").GetProperty("security")[0].EnumerateObject());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(publicRoute)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "demo");
        foreach (var route in routes)
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(route)).StatusCode);
        // 只有编辑角色时，回退策略通过，但控制器的读取策略仍应生效。
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "edit-only");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/fallback")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/mixed/controller/editor")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "editor");
        foreach (var route in routes)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task Swagger2_output_uses_single_example_without_mutating_cached_multiple_examples()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSwaggerExamples(options => options.AddDefaultProvider<MinimalValue, MinimalValueExamples>());
        builder.Services.AddSwaggerEx(options =>
        {
            options.EnableCached = true;
            options.AddSwaggerGenAction = swagger =>
            {
                swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "Single example", Version = "v1" });
                swagger.EnableExamples();
            };
#if NET8_0_OR_GREATER
            options.UseSwaggerAction = swagger => swagger.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi2_0;
#else
            options.UseSwaggerAction = swagger => swagger.SerializeAsV2 = true;
#endif
        });
        await using var app = builder.Build();
        app.UseSwaggerEx();
        app.MapPost("/examples", (MinimalValue value) => Results.Ok(value)).Accepts<MinimalValue>("application/json").Produces<MinimalValue>();
        await app.StartAsync();
        var json = await app.GetTestClient().GetStringAsync("/swagger/v1/swagger.json");
        using var document = JsonDocument.Parse(json);
        Assert.Equal("2.0", document.RootElement.GetProperty("swagger").GetString());
        Assert.Contains("canonical", document.RootElement.GetProperty("paths").GetProperty("/examples")
            .GetProperty("post").GetProperty("parameters")[0].GetRawText());
        Assert.Contains("canonical", json);
        Assert.DoesNotContain("other-example", json);
        var cached = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        Assert.Equal(2, cached.Paths["/examples"].Operations[OperationType.Post].RequestBody.Content["application/json"].Examples.Count);
        Assert.Equal(2, cached.Paths["/examples"].Operations[OperationType.Post].Responses["200"].Content["application/json"].Examples.Count);
    }
    [Fact]
    public async Task Mixed_endpoints_have_groups_security_and_real_HTTP_behavior()
    {
        await using var app = await Start();
        var client = app.GetTestClient();
        using var doc = JsonDocument.Parse(await client.GetStringAsync("/swagger/Mixed/swagger.json"));
        var paths = doc.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/mixed/controller", out _));
        var operation = paths.GetProperty("/mixed/minimal").GetProperty("get");
        Assert.Equal("MinimalValue", operation.GetProperty("operationId").GetString());
        Assert.Equal(0, operation.GetProperty("security")[0].GetProperty("Bearer").GetArrayLength());
        Assert.Empty(paths.GetProperty("/mixed/public").GetProperty("get").GetProperty("security")[0].EnumerateObject());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/mixed/minimal")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "demo");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/minimal")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/key?api_key=demo-key")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/mixed/key")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/public")).StatusCode);
        var form = new MultipartFormDataContent { { new StringContent("note"), "note" } };
        var uploaded = await client.PostAsync("/mixed/upload", form);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        using var empty = JsonDocument.Parse(await uploaded.Content.ReadAsStringAsync());
        Assert.Equal("note", empty.RootElement.GetProperty("note").GetString());
        Assert.Equal(0, empty.RootElement.GetProperty("size").GetInt64());
        using var data = new MultipartFormDataContent
        {
            { new StringContent("binary"), "note" },
            { new ByteArrayContent(new byte[] { 0, 255, 42 }), "file", "sample.bin" }
        };
        using var result = await client.PostAsync("/mixed/upload", data);
        result.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
        Assert.Equal("binary", body.RootElement.GetProperty("note").GetString());
        Assert.Equal(3, body.RootElement.GetProperty("size").GetInt64());
        Assert.Single(paths.EnumerateObject(), p => p.Name == "/mixed/upload");
        var uploadSchema = paths.GetProperty("/mixed/upload").GetProperty("post").GetProperty("requestBody")
            .GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.Equal("binary", uploadSchema.GetProperty("properties").GetProperty("file").GetProperty("format").GetString());
        if (uploadSchema.TryGetProperty("required", out var required))
            Assert.DoesNotContain(required.EnumerateArray(), field => field.GetString() == "file");
    }

#if NET10_0_OR_GREATER
    [Fact]
    public async Task Sunset_policy_is_scoped_to_the_selected_version_and_visible_in_reading_exports()
    {
        await using var app = await Start(true);
        var client = app.GetTestClient();
        using var first = JsonDocument.Parse(await client.GetStringAsync("/swagger/Mixedv1/swagger.json"));
        var operation = first.RootElement.GetProperty("paths").GetProperty("/mixed/v1/value").GetProperty("get");
        Assert.Equal("2030-01-01T00:00:00Z", operation.GetProperty("x-sunset").GetString());
        var links = operation.GetProperty("x-version-links");
        Assert.Equal("sunset", links[0].GetProperty("rel").GetString());
        Assert.Equal("https://example.test/migrate", links[0].GetProperty("href").GetString());
        Assert.Equal("v2", operation.GetProperty("x-successor-version").GetString());
        var second = await client.GetStringAsync("/swagger/Mixedv2/swagger.json");
        Assert.DoesNotContain("x-sunset", second);
        Assert.DoesNotContain("x-version-links", second);
        Assert.DoesNotContain("x-successor-version", second);

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await app.Services.ExportSwaggerAsync(options =>
            {
                options.OutputDirectory = directory.FullName;
                options.DocumentNames.Add("Mixedv1");
                options.Preset = SwaggerExportPreset.Reading;
            });
            var prefix = Path.Combine(directory.FullName, "openapi-Mixedv1.");
            using var offline = JsonDocument.Parse(await File.ReadAllTextAsync(prefix + "json"));
            var exported = offline.RootElement.GetProperty("paths").GetProperty("/mixed/v1/value").GetProperty("get");
            Assert.True(JsonElement.DeepEquals(links, exported.GetProperty("x-version-links")));
            Assert.Equal("2030-01-01T00:00:00Z", exported.GetProperty("x-sunset").GetString());
            foreach (var format in new[] { "html", "md" })
            {
                var text = await File.ReadAllTextAsync(prefix + format);
                Assert.Contains("已弃用", text);
                Assert.Contains("退役时间", text);
                Assert.Contains("2030", text);
                Assert.Contains("替代版本", text);
                Assert.Contains("v2", text);
                Assert.Contains("https://example.test/migrate", text);
                Assert.DoesNotContain("<guide>", text);
            }
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task Versioned_typed_results_stay_in_their_version_document()
    {
        await using var app = await Start(true);
        var client = app.GetTestClient();
        using var first = JsonDocument.Parse(await client.GetStringAsync("/swagger/Mixedv1/swagger.json"));
        using var second = JsonDocument.Parse(await client.GetStringAsync("/swagger/Mixedv2/swagger.json"));
        Assert.True(first.RootElement.GetProperty("paths").TryGetProperty("/mixed/v1/value", out var v1));
        Assert.False(first.RootElement.GetProperty("paths").TryGetProperty("/mixed/v2/value", out _));
        Assert.True(second.RootElement.GetProperty("paths").TryGetProperty("/mixed/v2/value", out _));
        Assert.False(second.RootElement.GetProperty("paths").TryGetProperty("/mixed/v1/value", out _));
        Assert.True(v1.GetProperty("get").GetProperty("deprecated").GetBoolean());
        Assert.False(second.RootElement.GetProperty("paths").GetProperty("/mixed/v2/value").GetProperty("get")
            .TryGetProperty("deprecated", out var deprecated) && deprecated.GetBoolean());
        Assert.True(v1.GetProperty("get").GetProperty("responses").TryGetProperty("404", out _));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/v1/value")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/v2/value")).StatusCode);
    }
#endif

    private static async Task<WebApplication> Start(bool versions = false, bool fallback = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(MinimalApiTests).Assembly.FullName });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        { manager.FeatureProviders.Clear(); manager.FeatureProviders.Add(new MixedControllerProvider()); });
        builder.Services.AddAuthentication("TestBearer")
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("TestBearer", _ => { })
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("TestKey", _ => { });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("CanRead", policy => policy.RequireRole("reader"));
            var editor = new AuthorizationPolicyBuilder().RequireRole("editor").Build();
            options.AddPolicy("CanEdit", editor);
            if (fallback) options.FallbackPolicy = editor;
        });
#if NET10_0_OR_GREATER
        if (versions) builder.Services.AddApiVersioning(options =>
        {
            var policy = new SunsetPolicy(new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.FromHours(8)),
                new LinkHeaderValue(new Uri("https://example.test/migrate"), "sunset") { Title = "<guide>" });
            options.Policies.Sunset(1, 0).Per(policy);
        }).AddMvc().AddApiExplorer(options =>
        { options.GroupNameFormat = "'v'VVV"; options.SubstituteApiVersionInUrl = true; });
#endif
        builder.Services.AddSwaggerEx(options =>
        {
            options.ApiGroupType = typeof(MinimalGroups);
            options.EnableApiVersion = versions;
            options.ApiVersionSuccessors["1.0"] = "v2";
            options.AddSwaggerGenAction = swagger =>
            {
                swagger.ShowFileParameter();
                swagger.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" });
                swagger.AddSecurityDefinition("QueryKey", new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Query, Name = "api_key" });
                swagger.ShowAuthorizeInfo(settings =>
                {
                    settings.DefaultSecurityScheme = "Bearer";
                    settings.AuthenticationSchemeMappings["TestBearer"] = "Bearer";
                    settings.AuthenticationSchemeMappings["TestKey"] = "QueryKey";
                    if (fallback)
                        settings.RequirementsSelector = (_, metadata) => metadata.Count == 0
                            ? new[] { new OpenApiSecurityRequirement
                            {
                                [new OpenApiSecurityScheme { Reference = new OpenApiReference
                                    { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>()
                            } }
                            : null;
                });
            };
        });
        var app = builder.Build();
        app.UseAuthentication();
        // 测试宿主公开文档入口，仅业务端点使用回退策略。
        app.UseSwaggerEx();
        app.UseAuthorization();
        app.MapControllers();
        if (!versions)
        {
            if (fallback)
                app.MapGet("/mixed/fallback", () => Results.Ok()).WithSwaggerApiGroup(MinimalGroups.Mixed);
            app.MapGet("/mixed/minimal", () => new MinimalValue("minimal")).WithName("MinimalValue").WithTags("Mixed")
                .WithSwaggerApiGroup(MinimalGroups.Mixed).RequireAuthorization("CanRead");
            app.MapGet("/mixed/key", () => Results.Ok()).WithSwaggerApiGroup(MinimalGroups.Mixed)
                .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = "TestKey" });
            app.MapGet("/mixed/public", () => Results.Ok()).WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
#if NET10_0_OR_GREATER
#nullable enable annotations
            app.MapPost("/mixed/upload", (IFormFile? file, [FromForm] string? note) => Results.Ok(new { note, size = file?.Length ?? 0 }))
                .DisableAntiforgery().WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
#nullable restore annotations
#else
            // .NET 6 不使用新框架的表单参数推断；明确声明媒体类型与字段。
            app.MapPost("/mixed/upload", async (HttpRequest request) =>
            {
                var form = await request.ReadFormAsync();
                return Results.Ok(new { note = form["note"].ToString(), size = form.Files.GetFile("file")?.Length ?? 0 });
            })
                .Accepts<MinimalUpload>("multipart/form-data").WithMetadata(new SwaggerUploadAttribute { Required = false })
                .WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
#endif
        }
#if NET10_0_OR_GREATER
        else
        {
            var set = app.NewApiVersionSet().HasDeprecatedApiVersion(new Asp.Versioning.ApiVersion(1, 0)).HasApiVersion(new Asp.Versioning.ApiVersion(2, 0)).Build();
            app.MapGet("/mixed/v{version:apiVersion}/value", Results<Ok<MinimalValue>, NotFound> () => TypedResults.Ok(new MinimalValue("v1")))
                .WithApiVersionSet(set).MapToApiVersion(new Asp.Versioning.ApiVersion(1, 0)).WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
            app.MapGet("/mixed/v{version:apiVersion}/value", () => TypedResults.Ok(new MinimalValue("v2")))
                .WithApiVersionSet(set).MapToApiVersion(new Asp.Versioning.ApiVersion(2, 0)).WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
        }
#endif
        await app.StartAsync();
        return app;
    }
    private enum MinimalGroups { Mixed }
    public record MinimalValue(string Name);
    public sealed class MinimalValueExamples : ISwaggerExamplesProvider<MinimalValue>
    {
        public IEnumerable<SwaggerExample<MinimalValue>> GetExamples()
        {
            yield return new("default", new("canonical"));
            yield return new("another", new("other-example"));
        }
    }
    public class MinimalUpload { public string Note { get; set; } }
    private sealed class MixedControllerProvider : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature) => feature.Controllers.Add(typeof(MinimalMixedController).GetTypeInfo());
    }
    private sealed class HeaderAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
#if NET8_0_OR_GREATER
        public HeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }
#else
        public HeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ISystemClock clock) : base(options, logger, encoder, clock) { }
#endif
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var token = Request.Headers.Authorization.ToString();
            var bearer = Scheme.Name == "TestBearer";
            if (bearer ? token is not ("Bearer demo" or "Bearer editor" or "Bearer edit-only") : Request.Query["api_key"] != "demo-key")
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(Scheme.Name);
            identity.AddClaim(new Claim(ClaimTypes.Name, "demo"));
            if (bearer && token != "Bearer edit-only") identity.AddClaim(new Claim(ClaimTypes.Role, "reader"));
            if (bearer && token != "Bearer demo") identity.AddClaim(new Claim(ClaimTypes.Role, "editor"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}

[ApiController]
[Route("mixed/controller")]
[Authorize("CanRead")]
[SwaggerApiGroup("Mixed")]
#if NET10_0_OR_GREATER
[Asp.Versioning.ApiVersion("1.0")]
#endif
internal class MinimalMixedController : ControllerBase
{
    [HttpGet]
    public object Get() => new { name = "controller" };

    [HttpGet("editor")]
    [Authorize("CanEdit")]
    public IActionResult Edit() => Ok();

    [HttpGet("public")]
    [AllowAnonymous]
    public IActionResult Public() => Ok();
}
