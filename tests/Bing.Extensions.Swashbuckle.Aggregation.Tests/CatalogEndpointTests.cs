using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class CatalogEndpointTests(Xunit.Abstractions.ITestOutputHelper testOutput)
{
    [Theory]
    [InlineData("3.0")]
    [InlineData("3.1")]
    [InlineData("yaml31")]
    [InlineData("swagger2")]
    public async Task Consul_refresh_switches_warm_documents_and_ocelot_paths_over_real_http(string family)
    {
        var hits = new ConcurrentQueue<(string Path, string Token, string Authorization)>();
        await using var upstream = Builder().Build();
        upstream.Use(async (context, next) =>
        {
            hits.Enqueue((context.Request.Path, context.Request.Headers["X-Consul-Token"].ToString(),
                context.Request.Headers.Authorization.ToString()));
            await next();
        });
        upstream.MapGet("/v1/health/service/orders-api", (HttpContext context) =>
            Results.Json(new[] { new { Service = new { Service = "orders-api", Address = "127.0.0.1", Port = context.Connection.LocalPort } } }));
        upstream.MapGet("/{version}", (string version) => (version, family) switch
        {
            ("new", "3.1") => Results.Text(OpenApi31Tests.Document, "application/json"),
            ("new", "yaml31") => Results.Text(FormatMergeTests.Yaml31, "application/yaml"),
            ("new", "swagger2") => Results.Text(FormatMergeTests.Legacy, "application/json"),
            _ => Results.Json(new
            {
                openapi = "3.0.3", info = new { title = "orders-" + version, version = "1" },
                paths = new Dictionary<string, object> { ["/api/items"] = new { get = new
                    { responses = new Dictionary<string, object> { ["200"] = new { description = "ok" } } } } }
            })
        });
        await upstream.StartAsync();
        var source = new Uri(upstream.Urls.Single());
        using var consul = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = source };
        consul.DefaultRequestHeaders.Add("X-Consul-Token", "registry-only");
        var builder = Builder();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, IdentityHandler>("test", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("docs", policy => policy.RequireClaim("docs", "read")));
        builder.Services.AddReloadableSwaggerDocumentAggregation(options =>
            options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri(source, "/old") }));
        await using var app = builder.Build();
        app.UsePathBase("/gateway");
        app.UseAuthentication(); app.UseAuthorization();
        app.MapGet("/probe", () => Results.Content("<!doctype html><title>Discovery</title>", "text/html"));
        app.MapSwaggerDocumentAggregation("docs"); app.MapSwaggerDocumentMerge("docs");
        await app.StartAsync();
        var catalog = app.Services.GetRequiredService<SwaggerAggregationCatalog>();
        await catalog.GetDocumentAsync("orders");
        using var routes = JsonDocument.Parse("""
            {"Routes":[{"ServiceName":"orders","UpstreamPathTemplate":"/shop/{rest}","DownstreamPathTemplate":"/api/{rest}"}]}
            """);
        await catalog.UpdateFromConsulAsync(consul, new Dictionary<string, SwaggerConsulService>
        {
            ["orders"] = new("orders-api", new Uri(source, "/new"))
        }, options => options.Services["orders"].Headers["Authorization"] = "Bearer docs-only", merge =>
        {
            merge.GatewayServer = new Uri("https://gateway.example.com/");
            merge.AddOcelotRoutes(routes.RootElement);
        });

        var gateway = app.Urls.Single() + "/gateway";
        if (Environment.GetEnvironmentVariable("BING_AGGREGATION_BROWSER") is { Length: > 0 } script)
        {
            using var probe = Process.Start(new ProcessStartInfo("node")
            {
                ArgumentList = { script, gateway, family }, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            })!;
            var output = probe.StandardOutput.ReadToEndAsync();
            var error = probe.StandardError.ReadToEndAsync();
            await probe.WaitForExitAsync();
            Assert.True(probe.ExitCode == 0, await error);
            var report = await output;
            Assert.Contains("DISCOVERY_BROWSER_PASS", report);
            if (family == "3.1") Assert.Contains("openapi=3.1", report);
            if (family is "yaml31" or "swagger2") Assert.Contains("format=" + family, report);
            testOutput.WriteLine(report);
        }
        using var client = new HttpClient { BaseAddress = new Uri(gateway + "/swagger/") };
        client.DefaultRequestHeaders.Add("X-Test-Identity", "read");
        using var document = await client.GetAsync("aggregation/orders");
        if (family == "yaml31")
        {
            Assert.Equal("application/yaml", document.Content.Headers.ContentType?.MediaType);
            Assert.Equal(FormatMergeTests.Yaml31, await document.Content.ReadAsStringAsync());
        }
        else
        {
            var original = await Read(document);
            Assert.Equal("orders-new", original["info"]!["title"]!.GetValue<string>());
            if (family == "swagger2") Assert.Equal("2.0", original["swagger"]!.GetValue<string>());
            else Assert.StartsWith(family + ".", original["openapi"]!.GetValue<string>());
        }
        using var merged = await client.GetAsync("merged.json");
        var result = await Read(merged);
        Assert.NotNull(result["paths"]!["/shop/items"]);
        Assert.StartsWith(family is "3.1" or "yaml31" ? "3.1." : "3.0.", result["openapi"]!.GetValue<string>());
        Assert.Equal(new[] { ("/old", "", ""), ("/v1/health/service/orders-api", "registry-only", ""),
            ("/new", "", "Bearer docs-only") }, hits.ToArray());
    }

    [Fact]
    public async Task Real_http_catalog_requires_policy_before_warm_cache_and_only_uses_host_config_after_updates()
    {
        var hits = new ConcurrentQueue<(string Path, string Authorization, string Cookie)>();
        await using var upstream = Builder().Build();
        upstream.MapGet("/{version}", (HttpContext context, string version) =>
        {
            hits.Enqueue((context.Request.Path, context.Request.Headers.Authorization.ToString(), context.Request.Headers.Cookie.ToString()));
            context.Response.Headers.SetCookie = "upstream=private; Path=/";
            return Results.Json(new { openapi = "3.0.3", info = new { title = version, version = "1" }, paths = new { } });
        });
        await upstream.StartAsync();
        var source = upstream.Urls.Single();
        var builder = Builder();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, IdentityHandler>("test", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("docs", policy => policy.RequireAuthenticatedUser().RequireClaim("docs", "read")));
        builder.Services.AddReloadableSwaggerDocumentAggregation(options => Configure(options, "old"), Merge);
        await using var app = builder.Build();
        app.UsePathBase("/gateway");
        app.UseAuthentication(); app.UseAuthorization();
        app.MapSwaggerDocumentAggregation("docs"); app.MapSwaggerDocumentMerge("docs");
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        { BaseAddress = new Uri(app.Urls.Single() + "/gateway"), Timeout = TimeSpan.FromSeconds(5) };

        using var before = await Get("aggregation/orders?url=https://attacker.invalid&version=client", "read");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal("old", (await Read(before))["info"]!["title"]!.GetValue<string>());
        Assert.True(before.Headers.CacheControl!.NoStore);
        using var warm = await Get("aggregation/orders", "read"); Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        using var anonymous = await Get("aggregation/orders", null); Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var forbidden = await Get("merged.json", "denied"); Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Single(hits);

        var catalog = app.Services.GetRequiredService<SwaggerAggregationCatalog>();
        catalog.Update(options => Configure(options, "new"), Merge);
        using var changed = await Get("merged.json", "read");
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var merged = await Read(changed);
        Assert.Equal("new", merged["x-merged-sources"]!["orders"]!["title"]!.GetValue<string>());
        Assert.Equal(new[] { ("/old", "Bearer old", ""), ("/new", "Bearer new", "") }, hits.ToArray());

        catalog.Update(_ => { });
        using var revoked = await Get("aggregation/orders", "read"); Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        using var disabled = await Get("merged.json", "read"); Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
        var failure = await disabled.Content.ReadAsStringAsync();
        Assert.Contains("MergeDisabled", failure); Assert.DoesNotContain(source, failure); Assert.DoesNotContain("Bearer", failure);
        Assert.Equal(2, hits.Count);

        void Configure(SwaggerAggregationOptions options, string version)
        {
            var remote = new SwaggerAggregationService { DocumentUri = new Uri(source + "/" + version) };
            remote.Headers["Authorization"] = "Bearer " + version;
            options.Services.Add("orders", remote);
        }
        static void Merge(SwaggerMergeOptions options)
        {
            options.GatewayServer = new Uri("https://gateway.invalid/");
            options.Services.Add("orders", new SwaggerMergeRoute { Namespace = "orders" });
        }
        async Task<HttpResponseMessage> Get(string suffix, string? identity)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/gateway/swagger/" + suffix);
            if (identity != null) request.Headers.Add("X-Test-Identity", identity);
            request.Headers.Authorization = new("Bearer", "client-must-not-forward");
            request.Headers.Add("Cookie", "browser=private");
            return await client.SendAsync(request);
        }
    }

    [Theory]
    [InlineData(SwaggerAggregationFailure.ConfigurationChanged)]
    [InlineData(SwaggerAggregationFailure.Busy)]
    public async Task Transient_catalog_failures_are_503_on_both_endpoints(SwaggerAggregationFailure failure)
    {
        var builder = Builder();
        builder.Services.AddAuthorization(options => options.AddPolicy("docs", policy => policy.RequireAssertion(_ => true)));
        var unavailable = new Unavailable(failure);
        builder.Services.AddSingleton<ISwaggerDocumentAggregator>(unavailable);
        builder.Services.AddSingleton<ISwaggerDocumentMerger>(unavailable);
        await using var app = builder.Build(); app.UseAuthorization();
        app.MapSwaggerDocumentAggregation("docs"); app.MapSwaggerDocumentMerge("docs"); await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        foreach (var route in new[] { "/swagger/aggregation/orders", "/swagger/merged.json" })
        {
            using var response = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(failure.ToString(), (await Read(response))["code"]!.GetValue<string>());
            Assert.True(response.Headers.CacheControl!.NoStore);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        }
    }

    private static async Task<JsonNode> Read(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    private static WebApplicationBuilder Builder()
    {
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders(); return builder;
    }
    private sealed class IdentityHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = Request.Headers["X-Test-Identity"].ToString();
            if (identity.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = identity == "read" ? new[] { new Claim("docs", "read") } : Array.Empty<Claim>();
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
    private sealed class Unavailable(SwaggerAggregationFailure failure) : ISwaggerDocumentAggregator, ISwaggerDocumentMerger
    {
        public Task<SwaggerAggregatedDocument> GetDocumentAsync(string serviceId, CancellationToken token = default) => throw new SwaggerDocumentAggregationException(serviceId, failure);
        public Task<SwaggerAggregatedDocument> MergeAsync(CancellationToken token = default) => throw new SwaggerDocumentAggregationException("", failure);
    }
}
