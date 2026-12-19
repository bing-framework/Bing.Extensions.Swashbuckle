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
            options.UseSwaggerAction = swagger => swagger.SerializeAsV2 = true;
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
        Assert.Contains("note", await uploaded.Content.ReadAsStringAsync());
        var uploadSchema = paths.GetProperty("/mixed/upload").GetProperty("post").GetProperty("requestBody")
            .GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        Assert.True(uploadSchema.GetProperty("properties").TryGetProperty("file", out _));
    }

#if NET10_0_OR_GREATER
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
        Assert.True(v1.GetProperty("get").GetProperty("responses").TryGetProperty("404", out _));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/v1/value")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/mixed/v2/value")).StatusCode);
    }
#endif

    private static async Task<WebApplication> Start(bool versions = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(MinimalApiTests).Assembly.FullName });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().ConfigureApplicationPartManager(manager =>
        { manager.FeatureProviders.Clear(); manager.FeatureProviders.Add(new MixedControllerProvider()); });
        builder.Services.AddAuthentication("TestBearer")
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("TestBearer", _ => { })
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthenticationHandler>("TestKey", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("CanRead", policy => policy.RequireAuthenticatedUser()));
#if NET10_0_OR_GREATER
        if (versions) builder.Services.AddApiVersioning().AddMvc().AddApiExplorer(options =>
        { options.GroupNameFormat = "'v'VVV"; options.SubstituteApiVersionInUrl = true; });
#endif
        builder.Services.AddSwaggerEx(options =>
        {
            options.ApiGroupType = typeof(MinimalGroups);
            options.EnableApiVersion = versions;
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
                });
            };
        });
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseSwaggerEx();
        app.MapControllers();
        if (!versions)
        {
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
            app.MapPost("/mixed/upload", async (HttpRequest request) => { var form = await request.ReadFormAsync(); return Results.Ok(new { note = form["note"].ToString() }); })
                .Accepts<MinimalUpload>("multipart/form-data").WithMetadata(new SwaggerUploadAttribute { Required = false })
                .WithSwaggerApiGroup(MinimalGroups.Mixed).AllowAnonymous();
#endif
        }
#if NET10_0_OR_GREATER
        else
        {
            var set = app.NewApiVersionSet().HasApiVersion(new Asp.Versioning.ApiVersion(1, 0)).HasApiVersion(new Asp.Versioning.ApiVersion(2, 0)).Build();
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
            var valid = Scheme.Name == "TestBearer" ? Request.Headers.Authorization == "Bearer demo" : Request.Query["api_key"] == "demo-key";
            return Task.FromResult(valid ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "demo") }, Scheme.Name)), Scheme.Name)) : AuthenticateResult.NoResult());
        }
    }
}

[ApiController]
[Route("mixed/controller")]
[SwaggerApiGroup("Mixed")]
#if NET10_0_OR_GREATER
[Asp.Versioning.ApiVersion("1.0")]
#endif
internal class MinimalMixedController : ControllerBase
{
    [HttpGet]
    [Authorize]
    public object Get() => new { name = "controller" };
}
