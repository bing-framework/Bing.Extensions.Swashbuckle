using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using static Bing.Extensions.Swashbuckle.Aggregation.Tests.TestDocuments;

namespace Bing.Extensions.Swashbuckle.Aggregation.Tests;

public class EndpointTests
{
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("forbidden", HttpStatusCode.Forbidden)]
    public async Task Explicit_host_policy_rejects_requests_before_fetching_a_document(string? identity, HttpStatusCode expected)
    {
        var handler = new RecordingHandler(() => Response());
        await using var app = await Start(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/aggregation/orders");
        if (identity != null) request.Headers.Add("X-Test-Identity", identity);

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Authorized_endpoint_uses_only_host_credentials_and_fixed_uri_despite_client_headers_and_query()
    {
        var handler = new RecordingHandler(() => Response());
        await using var app = await Start(handler, options => options.Services["orders"].Headers["Authorization"] = "Bearer host-secret");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/aggregation/orders?url=https://attacker.invalid&version=client");
        request.Headers.Add("X-Test-Identity", "allowed");
        request.Headers.Add("Authorization", "Bearer client-secret");
        request.Headers.Add("Cookie", "client=private");
        request.Headers.Add("X-Arbitrary", "client-value");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(OpenApi, await response.Content.ReadAsStringAsync());
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        var upstream = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://orders.internal/swagger.json?version=host"), upstream.Uri);
        Assert.Equal("Bearer host-secret", upstream.Headers["Authorization"]);
        Assert.DoesNotContain("Cookie", upstream.Headers.Keys);
        Assert.DoesNotContain("X-Arbitrary", upstream.Headers.Keys);
        Assert.DoesNotContain("X-Test-Identity", upstream.Headers.Keys);
    }

    [Theory]
    [InlineData("missing", 404, "UnknownService")]
    [InlineData("redirect", 502, "UpstreamStatus")]
    [InlineData("error", 502, "UpstreamStatus")]
    [InlineData("invalid", 502, "InvalidDocument")]
    [InlineData("large", 413, "ResponseTooLarge")]
    [InlineData("timeout", 504, "Timeout")]
    public async Task Endpoint_returns_explicit_failure_without_exposing_upstream_details(string scenario, int status, string code)
    {
        var handler = new RecordingHandler(async (_, token) =>
        {
            if (scenario == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return scenario switch
            {
                "redirect" => Response("private-body", HttpStatusCode.Redirect),
                "error" => Response("private-body", HttpStatusCode.InternalServerError),
                "invalid" => Response("private-body"),
                "large" => Response(new string('x', 65)),
                _ => Response()
            };
        });
        await using var app = await Start(handler, options =>
        {
            options.MaxResponseBytes = 64;
            if (scenario == "timeout") options.Timeout = TimeSpan.FromMilliseconds(100);
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/aggregation/" + (scenario == "missing" ? "missing" : "orders"));
        request.Headers.Add("X-Test-Identity", "allowed");

        var response = await app.GetTestClient().SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(status, (int)response.StatusCode);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("private-body", body);
        Assert.DoesNotContain("orders.internal", body);
        if (scenario == "missing") Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Endpoint_mapping_requires_an_explicit_nonempty_policy(string policy)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();

        Assert.Throws<ArgumentException>(() => app.MapSwaggerDocumentAggregation(policy));
    }

    [Theory]
    [InlineData("/swagger/aggregation")]
    [InlineData("/swagger/{other}")]
    [InlineData("/swagger/{*serviceId}")]
    [InlineData("/swagger/{serviceId?}")]
    public async Task Endpoint_pattern_requires_exactly_one_plain_service_id_parameter(string pattern)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();

        Assert.Throws<ArgumentException>(() => app.MapSwaggerDocumentAggregation("documents", pattern));
    }

    [Fact]
    public async Task Merged_endpoint_requires_policy_even_after_a_successful_cached_fetch()
    {
        var handler = new RecordingHandler(() => Response());
        await using var app = await Start(handler, merge: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/swagger/merged.json?url=https://attacker.invalid");
        request.Headers.Add("X-Test-Identity", "allowed");
        using var success = await app.GetTestClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Contains("Gateway API", await success.Content.ReadAsStringAsync());
        Assert.Equal("no-store", success.Headers.CacheControl!.ToString());
        using var anonymous = await app.GetTestClient().GetAsync("/swagger/merged.json");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Single(handler.Requests);
    }

    private static async Task<WebApplication> Start(RecordingHandler handler, Action<SwaggerAggregationOptions>? configure = null, bool merge = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("test", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("documents", policy => policy.RequireClaim("documents", "read")));
        builder.Services.AddSwaggerDocumentAggregation(options =>
        {
            options.Services.Add("orders", new SwaggerAggregationService { DocumentUri = new Uri("https://orders.internal/swagger.json?version=host") });
            configure?.Invoke(options);
        });
        builder.Services.AddSingleton<ISwaggerDocumentAggregator>(_ => Create(handler, configure));
        if (merge) builder.Services.AddSwaggerDocumentMerge(options =>
        {
            options.GatewayServer = new Uri("https://gateway.invalid");
            options.Services.Add("orders", new SwaggerMergeRoute { Namespace = "orders", PathPrefix = "/orders" });
        });
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapSwaggerDocumentAggregation("documents");
        if (merge) app.MapSwaggerDocumentMerge("documents");
        await app.StartAsync();
        return app;
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = Request.Headers["X-Test-Identity"].ToString();
            if (identity.Length == 0) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = identity == "allowed" ? new[] { new Claim("documents", "read") } : Array.Empty<Claim>();
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
}
