using Microsoft.Extensions.Hosting;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Scalar;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class ScalarTests : IDisposable
{
    private readonly string _script = Path.GetTempFileName();
    public ScalarTests() => File.WriteAllText(_script, "window.Scalar={createApiReference:function(){}};");
    public void Dispose() => File.Delete(_script);

    [Theory]
    [InlineData("docs", "")]
    [InlineData("", "/tenant")]
    public async Task Scalar_uses_local_asset_and_pathbase_and_keeps_original_ui(string prefix, string pathBase)
    {
        using var server = Start(prefix, pathBase, false);
        using var client = server.GetTestClient();
        var route = pathBase + (prefix.Length > 0 ? "/" + prefix : "") + "/resources/scalar";
        var redirect = await client.GetAsync(route);
        Assert.Equal(route + "/", redirect.Headers.Location?.OriginalString);
        using var page = await client.GetAsync(route + "/");
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("src=\"scalar.js\"", html);
        Assert.Contains("href=\"scalar-mobile.css\"", html);
        using var style = await client.GetAsync(route + "/scalar-mobile.css");
        Assert.Equal("text/css", style.Content.Headers.ContentType?.MediaType);
        Assert.Contains(".scalar-client--open", await style.Content.ReadAsStringAsync());
        Assert.Contains("<script>Scalar.createApiReference('#app',", html);
        Assert.DoesNotContain("scalar-init.js", html);
        Assert.DoesNotContain("data-scalar-config", html);
        Assert.DoesNotContain("授权说明", html);
        Assert.DoesNotContain("csp-nonce", html);
        Assert.False(page.Headers.Contains("Content-Security-Policy"));
        Assert.Contains(pathBase + "/openapi/v1.json", html);
        Assert.Contains("persistAuth", html);
        Assert.DoesNotContain("cdn.", html);
        Assert.Equal(File.ReadAllText(_script), await client.GetStringAsync(route + "/scalar.js"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(pathBase + (prefix.Length > 0 ? "/" + prefix : "") + "/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(pathBase + "/openapi/v1.json")).StatusCode);
    }

    [Theory]
    [InlineData("docs", "", null)]
    [InlineData("", "/tenant", null)]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Hash)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Scalar_page_and_assets_are_inside_existing_login_boundary(string prefix, string pathBase,
        SwaggerContentSecurityPolicyMode? mode)
    {
        using var server = Start(prefix, pathBase, true,
            csp: mode.HasValue ? new SwaggerContentSecurityPolicyOptions { Mode = mode.Value } : null);
        using var client = server.GetTestClient();
        var ui = pathBase + (prefix.Length > 0 ? "/" + prefix : "");
        var suffixes = mode.HasValue
            ? new[] { "/resources/scalar/", "/resources/scalar/scalar.js", "/resources/scalar/scalar-init.js" }
            : new[] { "/resources/scalar/", "/resources/scalar/scalar.js" };
        suffixes = suffixes.Append("/resources/scalar/authorization-help.css").Append("/resources/scalar/scalar-mobile.css").ToArray();
        foreach (var suffix in suffixes)
        {
            using var response = await client.GetAsync(ui + suffix);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(ui + "/login.html", response.Headers.Location?.OriginalString);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(pathBase + "/openapi/v1.json")).StatusCode);

        var authCookie = await LoginAsync(client, ui);
        foreach (var suffix in suffixes)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ui + suffix);
            request.Headers.Add("Cookie", authCookie);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            if (suffix.EndsWith("/"))
            {
                var page = await response.Content.ReadAsStringAsync();
                Assert.Contains("授权说明", page);
                Assert.Contains("Test Request", page);
                Assert.DoesNotContain("调试", page);
                Assert.Contains("authorization-help.css", page);
            }
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        }
    }

    [Theory]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Hash)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Csp_pages_use_external_initialization_and_keep_configuration_in_encoded_data(
        string prefix, string pathBase, SwaggerContentSecurityPolicyMode mode)
    {
        using var server = Start(prefix, pathBase, false, csp: new SwaggerContentSecurityPolicyOptions { Mode = mode });
        using var client = server.GetTestClient();
        var route = pathBase + (prefix.Length > 0 ? "/" + prefix : "") + "/resources/scalar/";
        using var page = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", Assert.Single(page.Headers.GetValues("X-Content-Type-Options")));
        var policy = Assert.Single(page.Headers.GetValues("Content-Security-Policy"));
        Assert.DoesNotContain("'unsafe-inline'", policy);
        var html = await page.Content.ReadAsStringAsync();
        var scripts = Regex.Matches(html, "<script\\b([^>]*)>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        Assert.Equal(2, scripts.Count);
        Assert.Equal("scalar.js", ReadAttribute(scripts[0].Groups[1].Value, "src"));
        Assert.Equal("scalar-init.js", ReadAttribute(scripts[1].Groups[1].Value, "src"));
        Assert.All(scripts.Cast<Match>(), script => Assert.True(string.IsNullOrWhiteSpace(script.Groups[2].Value)));
        Assert.DoesNotContain("Scalar.createApiReference", html);
        Assert.DoesNotContain("cdn.", html);
        using var configuration = JsonDocument.Parse(ReadAttribute(html, "data-scalar-config"));
        Assert.Equal(pathBase + "/openapi/v1.json", configuration.RootElement.GetProperty("url").GetString());
        Assert.False(configuration.RootElement.GetProperty("persistAuth").GetBoolean());
        Assert.False(configuration.RootElement.GetProperty("withDefaultFonts").GetBoolean());
        Assert.False(configuration.RootElement.GetProperty("telemetry").GetBoolean());
        Assert.True(configuration.RootElement.GetProperty("agent").GetProperty("disabled").GetBoolean());
        Assert.True(configuration.RootElement.GetProperty("mcp").GetProperty("disabled").GetBoolean());
        if (mode == SwaggerContentSecurityPolicyMode.Hash)
        {
            Assert.DoesNotContain("csp-nonce", html);
            Assert.DoesNotContain("nonce=", html);
            Assert.DoesNotContain("'nonce-", policy);
        }
        foreach (var asset in new[] { "scalar.js", "scalar-init.js" })
        {
            using var response = await client.GetAsync(route + asset);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.False(response.Headers.Contains("Content-Security-Policy"));
            Assert.False(string.IsNullOrWhiteSpace(await response.Content.ReadAsStringAsync()));
        }
    }

    [Fact]
    public async Task Scalar_nonce_matches_policy_and_meta_and_changes_for_each_html_response()
    {
        var contexts = new List<SwaggerContentSecurityPolicyContext>();
        using var server = Start("docs", "/tenant", false, csp: new SwaggerContentSecurityPolicyOptions
        {
            PolicyFactory = context =>
            {
                contexts.Add(context);
                return context.DefaultPolicy;
            }
        });
        using var client = server.GetTestClient();
        string previousNonce = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await client.GetAsync("/tenant/docs/resources/scalar/");
            var html = await response.Content.ReadAsStringAsync();
            var meta = Regex.Match(html, "<meta\\b[^>]*property=\"csp-nonce\"[^>]*>").Value;
            var nonce = ReadAttribute(meta, "content");
            Assert.NotEqual(previousNonce, nonce);
            previousNonce = nonce;
            Assert.Equal(contexts[attempt].Nonce, nonce);
            Assert.Equal(SwaggerContentSecurityPolicyPage.Scalar, contexts[attempt].Page);
            Assert.Empty(contexts[attempt].ScriptHashes);
            Assert.Empty(contexts[attempt].StyleHashes);
            var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("'nonce-" + nonce + "'", policy);
            var scripts = Regex.Matches(html, "<script\\b[^>]*>").Cast<Match>().ToArray();
            Assert.Equal(2, scripts.Length);
            Assert.All(scripts, script => Assert.Equal(nonce, ReadAttribute(script.Value, "nonce")));
            Assert.True(html.IndexOf(meta, StringComparison.Ordinal) < html.IndexOf("src=\"scalar.js\"", StringComparison.Ordinal));
        }
        Assert.Equal(2, contexts.Count);
    }

    [Theory]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Scalar_csp_configuration_and_title_cannot_create_executable_markup(SwaggerContentSecurityPolicyMode mode)
    {
        const string document = "/openapi/<script>alert('config')</script>&\".json";
        const string projectName = "</title><script>alert('title')</script><img src=x onerror=alert(1)>";
        using var server = Start("docs", "", false, document,
            new SwaggerContentSecurityPolicyOptions { Mode = mode }, projectName);
        using var client = server.GetTestClient();
        var html = await client.GetStringAsync("/docs/resources/scalar/");
        using var configuration = JsonDocument.Parse(ReadAttribute(html, "data-scalar-config"));
        Assert.Equal(document, configuration.RootElement.GetProperty("url").GetString());
        var title = Regex.Match(html, "<title>(.*?)</title>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Equal(projectName, WebUtility.HtmlDecode(title));
        Assert.DoesNotContain("<script>alert(", html);
        Assert.DoesNotContain("<img", html);
        Assert.Equal(2, Regex.Matches(html, "<script\\b", RegexOptions.IgnoreCase).Count);
    }

    [Fact]
    public async Task Scalar_host_policy_factory_can_explicitly_allow_its_dynamic_styles()
    {
        const string hostPolicy = "default-src 'none'; script-src 'self'; style-src-elem 'self' 'unsafe-inline'; style-src-attr 'unsafe-inline'";
        SwaggerContentSecurityPolicyPage? selectedPage = null;
        using var server = Start("docs", "", false, csp: new SwaggerContentSecurityPolicyOptions
        {
            Mode = SwaggerContentSecurityPolicyMode.Hash,
            PolicyFactory = context =>
            {
                selectedPage = context.Page;
                return hostPolicy;
            }
        });
        using var client = server.GetTestClient();
        using var response = await client.GetAsync("/docs/resources/scalar/");
        Assert.Equal(SwaggerContentSecurityPolicyPage.Scalar, selectedPage);
        Assert.Equal(hostPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("docs", "", SwaggerContentSecurityPolicyMode.Hash)]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Scalar_initializer_only_allows_get(string prefix, string pathBase, SwaggerContentSecurityPolicyMode mode)
    {
        using var server = Start(prefix, pathBase, false, csp: new SwaggerContentSecurityPolicyOptions { Mode = mode });
        using var client = server.GetTestClient();
        var route = pathBase + (prefix.Length > 0 ? "/" + prefix : "") + "/resources/scalar/scalar-init.js";
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Head })
        {
            using var request = new HttpRequestMessage(method, route);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Contains("GET", response.Content.Headers.Allow);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        }
    }

    [Theory]
    [InlineData("https://example.com/openapi.json")]
    [InlineData("//example.com/openapi.json")]
    [InlineData("/../openapi.json")]
    [InlineData("/%2e%2e/openapi.json")]
    [InlineData("/\t/attacker.invalid/openapi.json")]
    [InlineData("/\r/attacker.invalid/openapi.json")]
    [InlineData("/\n/attacker.invalid/openapi.json")]
    public void External_or_traversal_document_urls_are_rejected(string path)
        => Assert.Throws<ArgumentException>(() => Start("docs", "", false, path));

    private static string ReadAttribute(string html, string name)
    {
        var match = Regex.Match(html, "\\b" + Regex.Escape(name) + "=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        Assert.True(match.Success, "Expected HTML attribute: " + name);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<string> LoginAsync(HttpClient client, string ui)
    {
        using var challenge = await client.GetAsync(ui + "/login.html");
        var html = await challenge.Content.ReadAsStringAsync();
        var input = Regex.Match(html, "<input(?=[^>]*name=\"__RequestVerificationToken\")(?=[^>]*type=\"hidden\")[^>]*>", RegexOptions.IgnoreCase).Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, ui + "/login.html")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = ReadAttribute(input, "value"),
                ["userName"] = "test",
                ["password"] = "test"
            })
        };
        request.Headers.Add("Cookie", string.Join("; ", challenge.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])
            .Single(value => value.StartsWith("SWAGGER_AUTH_COOKIE=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("docs", "/tenant")]
    [InlineData("", "")]
    public async Task Groups_preserve_local_names_order_and_path_base(string prefix, string pathBase)
    {
        using var host = Start(prefix, pathBase, false, groups: true,
            csp: new SwaggerContentSecurityPolicyOptions { Mode = SwaggerContentSecurityPolicyMode.Hash });
        using var client = host.GetTestClient();
        var html = await client.GetStringAsync(pathBase + (prefix == "" ? "" : "/" + prefix) + "/resources/scalar/");
        using var config = JsonDocument.Parse(ReadAttribute(html, "data-scalar-config"));
        Assert.False(config.RootElement.TryGetProperty("url", out _));
        var sources = config.RootElement.GetProperty("sources").EnumerateArray().ToArray();
        Assert.Equal(new[] { "Orders", "Inventory" }, sources.Select(x => x.GetProperty("title").GetString()));
        Assert.Equal(new[] { pathBase + "/openapi/v1.json", pathBase + "/openapi/v2.json" },
            sources.Select(x => x.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task Unified_registration_only_links_the_enabled_scalar_adapter()
    {
        using var host = Start("", "/tenant", false, groups: true, unified: true);
        using var client = host.GetTestClient();
        var page = await client.GetStringAsync("/tenant/index.html");
        Assert.Contains("data-scalar", page);
        Assert.DoesNotContain("data-knife4j", page);
        var html = await client.GetStringAsync("/tenant/resources/scalar/?group=missing");
        Assert.Contains("ui-navigation.js", html);
        Assert.Contains("/tenant/openapi/v1.json", html);
        Assert.DoesNotContain("knife4j/index.html", html);
        Assert.DoesNotContain("missing", html);
    }

    [Fact]
    public async Task Empty_endpoint_list_does_not_invent_a_document()
    {
        using var host = Start("docs", "", false, unified: true);
        using var client = host.GetTestClient();
        var html = await client.GetStringAsync("/docs/resources/scalar/");
        Assert.Contains("\"sources\":[]", html);
    }

    private IHost Start(string prefix, string pathBase, bool protect, string document = "/openapi/v1.json",
        SwaggerContentSecurityPolicyOptions csp = null, string projectName = "My Api", bool groups = false, bool unified = false)
        => new HostBuilder().ConfigureWebHost(web => web.UseTestServer().ConfigureServices(services =>
        {
            services.AddControllers();
            services.AddSwaggerEx(options =>
            {
                options.RoutePrefix = prefix;
                options.ProjectName = projectName;
                if (groups) options.UseSwaggerUIAction = ui =>
                {
                    ui.SwaggerEndpoint("../openapi/v1.json", "Orders");
                    ui.SwaggerEndpoint("https://example.org/external", "External");
                    ui.SwaggerEndpoint("/query?x", "Query");
                    ui.SwaggerEndpoint("/openapi/v2.json", "Inventory");
                };
                options.ContentSecurityPolicy = csp;
                options.UseSwaggerAction = swagger => swagger.RouteTemplate = "openapi/{documentName}.json";
                if (protect) options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("test", "test"));
            });
        }).Configure(app =>
        {
            if (pathBase.Length > 0) app.UsePathBase(pathBase);
            if (unified) app.UseSwaggerEx(options => options.UseScalar(_script));
            else if (groups) app.UseSwaggerExWithScalarGroups(_script);
            else app.UseSwaggerExWithScalar(_script, document);
        })).Start();
}
