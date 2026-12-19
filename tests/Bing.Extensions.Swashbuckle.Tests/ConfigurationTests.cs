using Microsoft.Extensions.Hosting;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Bing.Swashbuckle;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class ConfigurationTests
{
    [Fact]
    public void Token_configuration_keeps_legacy_entry_point_and_defaults_to_document_isolation()
    {
        var legacy = new SwaggerUIOptions();
        legacy.UseTokenStorage("Bearer");
        Assert.False((bool)legacy.ConfigObject.AdditionalItems["token_storage_share_documents"]);
        Assert.Equal(new[] { "Bearer" }, JsonSerializer.Deserialize<string[]>(Assert.IsType<string>(legacy.ConfigObject.AdditionalItems["token_storage_security_definitions"])));
        var multiple = new SwaggerUIOptions();
        multiple.UseTokenStorage(options =>
        {
            options.SecurityDefinitions.Add("Bearer"); options.SecurityDefinitions.Add("QueryKey");
            options.CacheType = WebCacheType.Local;
        });
        Assert.False((bool)multiple.ConfigObject.AdditionalItems["token_storage_share_documents"]);
        Assert.Equal(new[] { "Bearer", "QueryKey" }, JsonSerializer.Deserialize<string[]>(Assert.IsType<string>(multiple.ConfigObject.AdditionalItems["token_storage_security_definitions"])));
        Assert.Equal("Local", multiple.ConfigObject.AdditionalItems["token_storage_cache_type"]);
        Assert.False(multiple.ConfigObject.PersistAuthorization);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Token_storage_configuration_is_serialized_by_the_real_UI(bool multipleSchemes)
    {
        const string serializationProbe = "double \"quote\", backslash \\, apostrophe ' and </script>";
        await using var app = TestApplication.Start(configureOptions: options =>
        {
            options.EnableCustomIndex = true;
            options.UseSwaggerUIAction = ui =>
            {
                if (multipleSchemes)
                {
                    ui.UseTokenStorage(storage =>
                    {
                        storage.SecurityDefinitions.Add("Bearer");
                        storage.SecurityDefinitions.Add("QueryKey");
                    });
                }
                else
                {
                    ui.UseTokenStorage("Bearer");
                }

                ui.ConfigObject.AdditionalItems["serialization_probe"] = serializationProbe;
                ui.OAuthConfigObject.ClientId = serializationProbe;
                ui.Interceptors.RequestInterceptorFunction =
                    "function (request) { request.headers['x-probe'] = " + JsonSerializer.Serialize(serializationProbe) + "; return request; }";
            };
        });

        var challenge = await GetChallenge(app.Client);
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/swagger/login.html")
        {
            Content = new FormUrlEncodedContent(new[]
            {
                new System.Collections.Generic.KeyValuePair<string, string>("__RequestVerificationToken", challenge.Token),
                new System.Collections.Generic.KeyValuePair<string, string>("userName", TestApplication.UserName),
                new System.Collections.Generic.KeyValuePair<string, string>("password", TestApplication.Password)
            })
        };
        loginRequest.Headers.Add("Cookie", challenge.Cookie);
        using var loginResponse = await app.Client.SendAsync(loginRequest);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        var authCookie = loginResponse.Headers.GetValues("Set-Cookie")
            .First(value => value.StartsWith("SWAGGER_AUTH_COOKIE="))
            .Split(';')[0];

        using var uiRequest = new HttpRequestMessage(HttpMethod.Get, "/swagger/index.html");
        uiRequest.Headers.Add("Cookie", challenge.Cookie + "; " + authCookie);
        using var uiResponse = await app.Client.SendAsync(uiRequest);
        Assert.Equal(HttpStatusCode.OK, uiResponse.StatusCode);
        var html = await uiResponse.Content.ReadAsStringAsync();
        var config = Regex.Match(html, @"var configObject = (?<json>\{.*\});");
        Assert.True(config.Success, "The rendered UI must contain its serialized configuration.");
        Assert.False(config.Groups["json"].Value.Contains("</script>", System.StringComparison.OrdinalIgnoreCase));
        using var document = JsonDocument.Parse(config.Groups["json"].Value);
        var definitions = document.RootElement.GetProperty("token_storage_security_definitions").GetString();
        Assert.NotNull(definitions);
        Assert.Equal(multipleSchemes ? new[] { "Bearer", "QueryKey" } : new[] { "Bearer" },
            JsonSerializer.Deserialize<string[]>(definitions));
        Assert.Equal(serializationProbe, document.RootElement.GetProperty("serialization_probe").GetString());

        var oauthConfig = Regex.Match(html, @"var oauthConfigObject = (?<json>\{.*\});");
        Assert.True(oauthConfig.Success, "The rendered UI must contain its serialized OAuth configuration.");
        Assert.False(oauthConfig.Groups["json"].Value.Contains("</script>", System.StringComparison.OrdinalIgnoreCase));
        using var oauthDocument = JsonDocument.Parse(oauthConfig.Groups["json"].Value);
        Assert.Equal(serializationProbe, oauthDocument.RootElement.GetProperty("clientId").GetString());

        var interceptors = Regex.Match(html, @"var interceptors = (?<json>\{.*\});");
        Assert.True(interceptors.Success, "The rendered UI must contain its serialized interceptor configuration.");
        Assert.False(interceptors.Groups["json"].Value.Contains("</script>", System.StringComparison.OrdinalIgnoreCase));
        using var interceptorDocument = JsonDocument.Parse(interceptors.Groups["json"].Value);
        Assert.Contains(interceptorDocument.RootElement.EnumerateObject(), property =>
            property.Value.GetString() == "function (request) { request.headers['x-probe'] = " + JsonSerializer.Serialize(serializationProbe) + "; return request; }");
    }

    private static async Task<(string Token, string Cookie)> GetChallenge(HttpClient client)
    {
        using var response = await client.GetAsync("/swagger/login.html");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return (WebUtility.HtmlDecode(token), string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0])));
    }

    [Fact]
    public async Task Generator_can_resolve_before_UI_and_two_apps_keep_independent_options()
    {
        using var one = Start("first", "docs-a", "first-prefix");
        using var two = Start("second", "docs-b", "second-prefix");
        using var clientOne = one.GetTestClient();
        using var clientTwo = two.GetTestClient();
        var htmlOne = await clientOne.GetStringAsync("/docs-a/index.html");
        var htmlTwo = await clientTwo.GetStringAsync("/docs-b/index.html");
        Assert.Contains("first", htmlOne);
        Assert.DoesNotContain("second", htmlOne);
        Assert.Contains("second", htmlTwo);
        var firstOptions = one.Services.GetRequiredService<SwaggerExOptions>();
        var secondOptions = two.Services.GetRequiredService<SwaggerExOptions>();
        Assert.NotSame(firstOptions, secondOptions);
        Assert.Equal("first-prefix", firstOptions.EnumPrefix);
        Assert.Equal("second-prefix", secondOptions.EnumPrefix);
        Assert.Equal("first", one.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1").Info.Title);
        Assert.Equal("second", two.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1").Info.Title);
    }

    [Fact]
    public async Task Named_Swagger_scheme_does_not_become_the_host_default()
    {
        var services = new ServiceCollection();
        services.AddSwaggerEx();
        using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Null(await schemes.GetDefaultAuthenticateSchemeAsync());
        Assert.Null(await schemes.GetDefaultChallengeSchemeAsync());
    }

#if NET10_0_OR_GREATER
    [Fact]
    public async Task Implicit_host_default_is_preserved_after_adding_the_Swagger_scheme()
    {
        var services = new ServiceCollection();
        services.AddAuthentication().AddCookie("ImplicitHost");
        services.AddSwaggerEx();
        using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Equal("ImplicitHost", (await schemes.GetDefaultAuthenticateSchemeAsync()).Name);
        Assert.Equal("ImplicitHost", (await schemes.GetDefaultChallengeSchemeAsync()).Name);
    }
#endif

    [Fact]
    public void Enum_extensions_work_with_standalone_AddSwaggerGen()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSwaggerGen(options => options.ShowEnumDescription());
        using var provider = services.BuildServiceProvider();
        var repository = new SchemaRepository();
        provider.GetRequiredService<ISchemaGenerator>().GenerateSchema(typeof(TestEnum), repository);
        Assert.Contains("1", repository.Schemas[nameof(TestEnum)].Description);
    }

    private static IHost Start(string name, string prefix, string enumPrefix) => new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
        .ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(AuthorizationTestController).Assembly);
            services.AddSwaggerEx(options =>
            {
                options.ProjectName = name;
                options.EnumPrefix = enumPrefix;
                options.RoutePrefix = prefix;
                options.AddSwaggerGenAction = generator => generator.SwaggerDoc("v1", new() { Title = name, Version = "v1" });
            });
        }).Configure(app =>
        {
            // 在 UI 初始化前生成文档，回归旧版依赖全局 UI 配置的问题。
            app.ApplicationServices.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
            app.UseSwaggerEx();
        })).Start();

    public enum TestEnum { One = 1 }
}
