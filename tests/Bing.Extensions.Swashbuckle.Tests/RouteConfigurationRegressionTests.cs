using Microsoft.Extensions.Hosting;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class RouteConfigurationRegressionTests
{
    [Theory]
    [InlineData("", "catalog/billing", "Billing", true)]
    [InlineData("tenant/docs", "../../catalog/billing", "Unknown", false)]
    public async Task Aggregation_preserves_automatic_documents_and_honors_default_group(
        string prefix, string expectedPath, string preferred, bool billingFirst)
    {
        using var host = Start(prefix, false, configure: options =>
        {
            options.AddAggregatedDocument("Billing", "/catalog/billing");
            options.DefaultDocumentName = preferred;
        });
        using var client = host.GetTestClient();
        var js = await client.GetStringAsync((prefix.Length == 0 ? "" : "/" + prefix) + "/index.js");
        Assert.Contains(expectedPath, js);
        Assert.Contains("v1/swagger.json", js);
        Assert.Equal(billingFirst, js.IndexOf(expectedPath, StringComparison.Ordinal) <
            js.IndexOf("v1/swagger.json", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://upstream.example/spec")]
    [InlineData("//upstream.example/spec")]
    [InlineData("/catalog/billing?lang=en")]
    public void Aggregate_entry_requires_a_local_document_path(string path)
        => Assert.Throws<ArgumentException>(() => new SwaggerExOptions().AddAggregatedDocument("Billing", path));

    [Fact]
    public async Task Root_index_script_is_protected()
    {
        using var server = Start("", true);
        using var response = await server.GetTestClient().GetAsync("/index.js");
        Assert.Equal(302, (int)response.StatusCode);
        Assert.Equal("/login.html", response.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Root_document_discovery_route_is_protected_with_a_custom_name()
    {
        using var server = Start("", true, configure: options => options.UseSwaggerUIAction = ui =>
        {
            ui.ExposeSwaggerDocumentUrlsRoute = true;
            ui.SwaggerDocumentUrlsPath = "definitions";
        });
        foreach (var path in new[] { "/definitions", "/definitions/" })
        {
            using var response = await server.GetTestClient().GetAsync(path);
            Assert.Equal(302, (int)response.StatusCode);
            Assert.Equal("/login.html", response.Headers.Location.OriginalString);
        }
    }

    [Fact]
    public async Task Document_constraints_and_http_method_leave_business_routes_available()
    {
        using var server = Start("docs", true, "openapi/{documentName}.{extension:regex(^(json|ya?ml)$)}");
        using var client = server.GetTestClient();
        Assert.Equal("business", await client.GetStringAsync("/openapi/v1.txt"));
        using var post = await client.PostAsync("/openapi/v1.json", new StringContent(""));
        Assert.Equal("business", await post.Content.ReadAsStringAsync());
        foreach (var extension in new[] { "json", "yaml", "yml" })
            Assert.Equal(401, (int)(await client.GetAsync("/openapi/v1." + extension)).StatusCode);
    }

    [Theory]
    [InlineData("openapi/{documentName}/spec.{extension:regex(^yaml$)}", "openapi/v1/spec.yaml")]
    [InlineData("openapi/{documentName}/spec.yaml", "openapi/v1/spec.yaml")]
    [InlineData("openapi/{documentName}/spec.{extension:regex(^(json|ya?ml)$)}", "openapi/v1/spec.json")]
    public async Task UI_endpoint_uses_a_format_accepted_by_the_document_route(string template, string url)
    {
        using var server = Start("docs", false, template);
        using var client = server.GetTestClient();
        Assert.Contains(url, await client.GetStringAsync("/docs/index.js"));
        Assert.NotEqual("business", await client.GetStringAsync("/" + url));
    }

    [Fact]
    public void Late_generation_configuration_is_rejected_with_registration_guidance()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Start("docs", false, early: true,
            configure: options => options.AddSwaggerGenAction = swagger =>
                swagger.SwaggerDoc("v2", new() { Title = "late", Version = "v2" })));
        Assert.Contains("AddSwaggerEx", error.Message);
        Assert.Contains("already been resolved", error.Message);
    }

    [Fact]
    public async Task Early_generation_still_allows_UI_pipeline_configuration()
    {
        using var server = Start("docs", false, early: true, configure: options => options.RoutePrefix = "reference");
        Assert.Contains("SwaggerUIBundle", await server.GetTestClient().GetStringAsync("/reference/index.js"));
    }

    [Fact]
    public void Enabling_cache_after_service_registration_is_not_silently_ignored()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Start("docs", false,
            configure: options => options.EnableCached = true));
        Assert.Contains("Configure EnableCached in AddSwaggerEx", error.Message);
    }

    private static IHost Start(string prefix, bool auth, string template = null, bool early = false,
        Action<SwaggerExOptions> configure = null) => new HostBuilder().ConfigureWebHost(web => web.UseTestServer().ConfigureServices(services =>
        {
            services.AddControllers();
            services.AddSwaggerEx(options =>
            {
                options.RoutePrefix = prefix;
                if (auth) options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("user", "password"));
                if (template != null) options.UseSwaggerAction = swagger => swagger.RouteTemplate = template;
                options.AddSwaggerGenAction = swagger => swagger.SwaggerDoc("v1", new() { Title = "initial", Version = "v1" });
            });
        }).Configure(app =>
        {
            if (early) app.ApplicationServices.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            app.UseSwaggerEx(configure);
            app.Run(context => context.Response.WriteAsync("business"));
        })).Start();
}
