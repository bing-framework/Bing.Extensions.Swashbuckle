using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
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

public class CatalogEndpointTests
{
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
