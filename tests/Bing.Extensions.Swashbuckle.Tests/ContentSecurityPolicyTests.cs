using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bing.Swashbuckle;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class ContentSecurityPolicyTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("docs/api", false)]
    [InlineData("", true)]
    [InlineData("docs/api", true)]
    public async Task Strict_mode_protects_legacy_MVC_resource_alias_with_custom_prefix(string prefix, bool hostAuthorization)
    {
        const string alias = "/tenant/swagger/resources/?name=csp-initializer.js";
        await using var app = TestApplication.Start(routePrefix: prefix, pathBase: "/tenant", configureOptions: o =>
        {
            o.ContentSecurityPolicy = new();
            o.Authorization.UseHostAuthorization = hostAuthorization;
            o.Authorization.HostAuthenticationScheme = TestApplication.HostAuthenticationScheme;
        }, configureServices: services => services.AddControllers()
            .AddApplicationPart(typeof(Bing.Swashbuckle.Controllers.ResourcesController).Assembly));
        Assert.Equal(HttpStatusCode.Redirect, (await app.Client.GetAsync(alias)).StatusCode);
        // 证明旧 MVC 别名实际存在，避免由未发现控制器产生的 404 掩盖授权缺口。
        await using var publicApp = TestApplication.Start(routePrefix: prefix, pathBase: "/tenant", configureOptions: o =>
        {
            o.ContentSecurityPolicy = new();
            o.SwaggerAuthorizations.Clear();
        }, configureServices: services => services.AddControllers()
            .AddApplicationPart(typeof(Bing.Swashbuckle.Controllers.ResourcesController).Assembly));
        Assert.Equal(HttpStatusCode.OK, (await publicApp.Client.GetAsync(alias)).StatusCode);
    }

    [Theory]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Login_styles_match_the_response_policy(SwaggerContentSecurityPolicyMode mode)
    {
        await using var app = TestApplication.Start(configureOptions: options =>
            options.ContentSecurityPolicy = new() { Mode = mode });
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.Client.GetAsync("/swagger/login.html")));
        var nonces = new HashSet<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl.NoStore);
            var html = await response.Content.ReadAsStringAsync();
            var policy = Policy(response);
            Assert.DoesNotContain("unsafe-inline", policy);
            Assert.DoesNotContain("unsafe-eval", policy);
            Assert.DoesNotContain(" style=", html);
            var style = Regex.Match(html, "<style(?: nonce=\"([^\"]+)\")?>(.*?)</style>", RegexOptions.Singleline);
            Assert.True(style.Success);
            if (mode == SwaggerContentSecurityPolicyMode.Nonce)
            {
                var nonce = WebUtility.HtmlDecode(style.Groups[1].Value);
                Assert.True(nonces.Add(nonce));
                Assert.Contains("'nonce-" + nonce + "'", policy);
            }
            else
            {
                Assert.False(style.Groups[1].Success);
                Assert.Contains("'" + Hash(style.Groups[2].Value) + "'", policy);
            }
        }
    }

    [Theory]
    [InlineData("", "/tenant", SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData("docs/api", "", SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Strict_index_encodes_data_once_and_uses_external_initialization(string prefix, string pathBase, SwaggerContentSecurityPolicyMode mode)
    {
        const string attack = "</div></title><script>window.pwned=true</script>\" %(HeadContent) & ☃";
        await using var app = TestApplication.Start(routePrefix: "ignored", pathBase: pathBase, configureOptions: options =>
        {
            options.SwaggerAuthorizations.Clear();
            options.ContentSecurityPolicy = new() { Mode = mode };
            options.UseSwaggerUIAction = ui =>
            {
                ui.RoutePrefix = prefix;
                ui.DocumentTitle = attack;
                ui.JsonSerializerOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
                ui.ConfigObject.AdditionalItems["probe"] = attack;
                ui.OAuthConfigObject.ClientId = attack;
            };
        });
        var route = pathBase + (prefix.Length == 0 ? "" : "/" + prefix);
        var response = await app.Client.GetAsync(route + "/index.html");
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.Headers.CacheControl.NoStore);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain(attack, html);
        var carrier = Regex.Match(html, "<div id=\"bing-swagger-config\" hidden>(.*?)</div>", RegexOptions.Singleline);
        using var data = JsonDocument.Parse(WebUtility.HtmlDecode(carrier.Groups[1].Value));
        Assert.Equal(attack, data.RootElement.GetProperty("config").GetProperty("probe").GetString());
        Assert.Equal(attack, data.RootElement.GetProperty("oauth").GetProperty("clientId").GetString());
        Assert.Contains("resources?name=csp-initializer.js", html);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync(route + "/resources?name=csp-initializer.js")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync(route + "/index.js")).StatusCode);
        Assert.Equal(route + "/index.html", (await app.Client.GetAsync(route + "/")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await app.Client.PostAsync(route + "/index.html", new StringContent(""))).StatusCode);
        var business = await app.Client.GetAsync(pathBase + "/api/probe");
        Assert.False(business.Headers.Contains("Content-Security-Policy"));
        if (mode == SwaggerContentSecurityPolicyMode.Hash)
        {
            var style = Regex.Match(html, "<style>(.*?)</style>", RegexOptions.Singleline).Groups[1].Value;
            Assert.Contains(Hash(style), Policy(response));
        }
    }

    [Fact]
    public async Task OAuth_callback_script_is_external_and_protected_by_the_same_login_boundary()
    {
        await using var protectedApp = TestApplication.Start(configureOptions: o => o.ContentSecurityPolicy = new());
        foreach (var suffix in new[] { "/oauth2-redirect.html", "/resources/csp-oauth2.js", "/resources?name=csp-initializer.js" })
            Assert.Equal(HttpStatusCode.Redirect, (await protectedApp.Client.GetAsync("/swagger" + suffix)).StatusCode);
        await using var app = TestApplication.Start(pathBase: "/tenant", configureOptions: o =>
        {
            o.SwaggerAuthorizations.Clear(); o.ContentSecurityPolicy = new();
        });
        var response = await app.Client.GetAsync("/tenant/swagger/oauth2-redirect.html");
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("src=\"resources/csp-oauth2.js\"", html);
        var nonce = WebUtility.HtmlDecode(Regex.Match(html, "nonce=\"([^\"]+)\"").Groups[1].Value);
        Assert.Contains("'nonce-" + nonce + "'", Policy(response));
        Assert.Contains("swaggerUIRedirectOauth2", await app.Client.GetStringAsync("/tenant/swagger/resources/csp-oauth2.js"));
    }

    [Fact]
    public async Task Default_mode_does_not_add_a_policy_or_replace_the_legacy_custom_index()
    {
        await using var app = TestApplication.Start(configureOptions: o => { o.SwaggerAuthorizations.Clear(); o.EnableCustomIndex = true; });
        var response = await app.Client.GetAsync("/swagger/index.html");
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
        Assert.Contains("var configObject =", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Host_policy_and_nonce_are_preserved_without_overwriting_existing_restrictions()
    {
        var http = new DefaultHttpContext();
        http.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'";
        var options = new SwaggerContentSecurityPolicyOptions
        {
            NonceFactory = _ => Convert.ToBase64String(new byte[32]),
            PolicyFactory = context => context.DefaultPolicy + "; report-uri /csp-report"
        };
        var result = options.Apply(http, SwaggerContentSecurityPolicyPage.Logout);
        Assert.Equal(2, http.Response.Headers["Content-Security-Policy"].Count);
        Assert.Contains(result.Nonce, http.Response.Headers["Content-Security-Policy"][1]);
        Assert.EndsWith("; report-uri /csp-report", http.Response.Headers["Content-Security-Policy"][1]);
        Assert.Equal(SwaggerContentSecurityPolicyPage.Logout, result.Page);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaa\" onclick=\"alert(1)")]
    public void Invalid_host_nonces_fail_before_writing_headers(string nonce)
    {
        var http = new DefaultHttpContext();
        Assert.Throws<InvalidOperationException>(() => new SwaggerContentSecurityPolicyOptions { NonceFactory = _ => nonce }
            .Apply(http, SwaggerContentSecurityPolicyPage.Login));
        Assert.False(http.Response.Headers.ContainsKey("Content-Security-Policy"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("script-src 'self'\r\nX-Injected: yes")]
    public void Invalid_policy_factory_output_fails_closed(string policy)
        => Assert.Throws<InvalidOperationException>(() => new SwaggerContentSecurityPolicyOptions { PolicyFactory = _ => policy }
            .Apply(new DefaultHttpContext(), SwaggerContentSecurityPolicyPage.SwaggerUi));

    [Fact]
    public void Hashes_use_browser_newline_normalization_and_hash_mode_never_calls_nonce_factory()
    {
        var options = new SwaggerContentSecurityPolicyOptions
        {
            Mode = SwaggerContentSecurityPolicyMode.Hash,
            NonceFactory = _ => throw new Exception("Must not execute")
        };
        var result = options.Apply(new DefaultHttpContext(), SwaggerContentSecurityPolicyPage.Login,
            new[] { "a\r\nb\rc" }, new[] { "body {\r\n color: red; }" });
        Assert.Null(result.Nonce);
        Assert.Equal(Hash("a\nb\nc"), Assert.Single(result.ScriptHashes));
        Assert.Equal(Hash("body {\n color: red; }"), Assert.Single(result.StyleHashes));
    }

    private static string Policy(HttpResponseMessage response) => string.Join(",", response.Headers.GetValues("Content-Security-Policy"));
    private static string Hash(string text) => "sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Replace("\r", "\n"))));
}
