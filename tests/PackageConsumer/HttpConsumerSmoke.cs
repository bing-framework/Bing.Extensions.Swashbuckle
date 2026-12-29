#if !NETSTANDARD2_0
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

internal static class HttpConsumerSmoke
{
    private const string UserName = "consumer-user";
    private const string Password = "consumer-password";
    private const string CookieName = "SWAGGER_AUTH_COOKIE";

    public static async Task VerifyAsync()
    {
        var host = CreateHost();
        try
        {
            await host.StartAsync();
            var addresses = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses;
            var baseAddress = new Uri(addresses.Single(x => x.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)));
            await VerifyHttpBehaviorAsync(baseAddress, GetDocumentPath(host, 1), GetDocumentPath(host, 2));
        }
        finally
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    private static IHost CreateHost()
    {
        return Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webHost => webHost
                .UseUrls("http://127.0.0.1:0")
                .ConfigureServices(services =>
                {
                    services.AddControllers().AddApplicationPart(typeof(ConsumerV1Controller).Assembly);
                    ConfigureApiVersioning(services);
                    services.AddSwaggerEx(options =>
                    {
                        options.ProjectName = "package-consumer-http";
                        options.RoutePrefix = "docs";
                        options.EnableApiVersion = true;
                        options.ApiGroupType = typeof(ConsumerApiGroup);
                        options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser(UserName, Password));
                        options.Authorization.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                    });
                })
                .Configure(app =>
                {
                    app.UseDeveloperExceptionPage();
                    app.UseRouting();
                    app.UseSwaggerEx();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                }))
            .Build();
    }

    private static void ConfigureApiVersioning(IServiceCollection services)
    {
#if NET10_0_OR_GREATER
        services.AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new Asp.Versioning.ApiVersion(1, 0);
            options.ApiVersionReader = new Asp.Versioning.UrlSegmentApiVersionReader();
            options.AssumeDefaultVersionWhenUnspecified = false;
            options.ReportApiVersions = true;
        }).AddMvc().AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });
#else
        services.AddApiVersioning(options =>
        {
            options.DefaultApiVersion = new Microsoft.AspNetCore.Mvc.ApiVersion(1, 0);
            options.ApiVersionReader = new Microsoft.AspNetCore.Mvc.Versioning.UrlSegmentApiVersionReader();
            options.AssumeDefaultVersionWhenUnspecified = false;
            options.ReportApiVersions = true;
        });
        services.AddVersionedApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVVV";
            options.SubstituteApiVersionInUrl = true;
        });
#endif
    }

    private static string GetDocumentPath(IHost host, int majorVersion)
    {
#if NET10_0_OR_GREATER
        var versions = host.Services.GetRequiredService<Asp.Versioning.ApiExplorer.IApiVersionDescriptionProvider>().ApiVersionDescriptions;
#else
        var versions = host.Services.GetRequiredService<Microsoft.AspNetCore.Mvc.ApiExplorer.IApiVersionDescriptionProvider>().ApiVersionDescriptions;
#endif
        var version = versions.Single(x => x.ApiVersion.MajorVersion == majorVersion);
        return "swagger/Demo" + version.GroupName + "/swagger.json";
    }

    private static async Task VerifyHttpBehaviorAsync(Uri baseAddress, string v1DocumentPath, string v2DocumentPath)
    {
        var cookieContainer = new CookieContainer();
        using var handler = new HttpClientHandler { CookieContainer = cookieContainer, AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { BaseAddress = baseAddress };

        using (var unauthenticated = await client.GetAsync(v1DocumentPath))
            Require(unauthenticated.StatusCode == HttpStatusCode.Unauthorized, "Swagger JSON was not protected before login.");

        string antiforgeryToken;
        using (var loginPage = await client.GetAsync("docs/login.html"))
        {
            Require(loginPage.StatusCode == HttpStatusCode.OK, "Custom-prefix login page was not served.");
            var html = await loginPage.Content.ReadAsStringAsync();
            var tokenMatch = Regex.Match(html, "name=\\\"__RequestVerificationToken\\\" value=\\\"([^\\\"]+)\\\"");
            Require(tokenMatch.Success, "Login page did not contain an antiforgery token.");
            antiforgeryToken = WebUtility.HtmlDecode(tokenMatch.Groups[1].Value);
        }

        using (var rejectedPost = await client.PostAsync("docs/login.html", Form()))
            Require(rejectedPost.StatusCode == HttpStatusCode.BadRequest, "Login accepted a POST without an antiforgery token.");

        using (var login = await client.PostAsync("docs/login.html", Form(antiforgeryToken, UserName, Password)))
        {
            Require(login.StatusCode == HttpStatusCode.Redirect, "Valid login did not redirect to the custom UI prefix.");
            Require(login.Headers.Location?.OriginalString == "/docs/index.html", "Valid login redirected to an unexpected UI location.");
        }

        using (var ui = await client.GetAsync("docs/index.html"))
            Require(ui.StatusCode == HttpStatusCode.OK, "Authenticated Swagger UI was not served.");

        foreach (var path in new[] { "docs/index.js", "docs/swagger-ui-bundle.js", "docs/swagger-ui.css", "docs/oauth2-redirect.html" })
            await VerifyUiResourceAsync(client, path);
#if NET8_0_OR_GREATER
        await VerifyUiResourceAsync(client, "docs/oauth2-redirect.js");
#endif

        using var v1Document = await ReadDocumentAsync(client, v1DocumentPath);
        using var v2Document = await ReadDocumentAsync(client, v2DocumentPath);
        Require(v1Document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/v1-only", out _), "v1 document omitted its controller path.");
        Require(!v1Document.RootElement.GetProperty("paths").TryGetProperty("/api/v2/v2-only", out _), "v1 document included the v2 controller path.");
        Require(v2Document.RootElement.GetProperty("paths").TryGetProperty("/api/v2/v2-only", out _), "v2 document omitted its controller path.");
        Require(!v2Document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/v1-only", out _), "v2 document included the v1 controller path.");
        VerifyOptionalUpload(v1Document.RootElement);

        using (var upload = new MultipartFormDataContent())
        {
            upload.Add(new StringContent("metadata"), "note");
            using var uploadResponse = await client.PostAsync("api/v1/v1-only/upload", upload);
            Require(uploadResponse.StatusCode == HttpStatusCode.NoContent, "The multipart endpoint rejected an omitted optional file.");
        }

        var authCookie = cookieContainer.GetCookies(baseAddress).Cast<Cookie>().SingleOrDefault(x => x.Name == CookieName);
        Require(authCookie != null, "Successful login did not issue the named session cookie.");
        var oldCookieHeader = authCookie.Name + "=" + authCookie.Value;

        using (var logout = await client.PostAsync("docs/logout", Form(antiforgeryToken)))
        {
            Require(logout.StatusCode == HttpStatusCode.Redirect, "POST logout did not redirect to the login page.");
            Require(logout.Headers.Location?.OriginalString == "/docs/login.html", "POST logout redirected to an unexpected location.");
        }

        using var replayHandler = new HttpClientHandler { AllowAutoRedirect = false };
        using var replayClient = new HttpClient(replayHandler) { BaseAddress = baseAddress };
        using var replayRequest = new HttpRequestMessage(HttpMethod.Get, v1DocumentPath);
        replayRequest.Headers.Add("Cookie", oldCookieHeader);
        using var replay = await replayClient.SendAsync(replayRequest);
        Require(replay.StatusCode == HttpStatusCode.Unauthorized, "The pre-logout session cookie remained valid.");
    }

    private static FormUrlEncodedContent Form(string token = null, string userName = null, string password = null)
    {
        var values = new Dictionary<string, string>();
        if (token != null) values["__RequestVerificationToken"] = token;
        if (userName != null) values["userName"] = userName;
        if (password != null) values["password"] = password;
        return new FormUrlEncodedContent(values);
    }

    private static async Task<JsonDocument> ReadDocumentAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var content = await response.Content.ReadAsStringAsync();
        Require(response.StatusCode == HttpStatusCode.OK, "Authenticated Swagger document request failed for " + path + ": " + (int)response.StatusCode + " " + content);
        return JsonDocument.Parse(content);
    }

    private static async Task VerifyUiResourceAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        var content = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK && content.Length > 0, "Authenticated Swagger UI resource was missing or empty: " + path);
        if (path == "docs/swagger-ui-bundle.js")
        {
#if NET10_0
            const string expected = "5.34.1";
#elif NET8_0_OR_GREATER
            const string expected = "5.33.3";
#else
            const string expected = "5.20.1";
#endif
            Require(System.Text.Encoding.UTF8.GetString(content).Contains($"PACKAGE_VERSION:\"{expected}\""),
                $"Expected Swagger UI {expected} in the installed package.");
#if NET8_0_OR_GREATER
            const string cdn = expected;
#else
            const string cdn = "5.22.0";
#endif
            var ui = new Swashbuckle.AspNetCore.SwaggerUI.SwaggerUIOptions();
            ui.UseCdn();
            Require(ui.ScriptBundlePath == $"https://unpkg.com/swagger-ui-dist@{cdn}/swagger-ui-bundle.js",
                "Unexpected default Swagger UI CDN version.");
        }
    }

    private static void VerifyOptionalUpload(JsonElement document)
    {
        var operation = document.GetProperty("paths").GetProperty("/api/v1/v1-only/upload").GetProperty("post");
        var schema = operation.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        var properties = schema.GetProperty("properties");
        Require(properties.TryGetProperty("file", out var file) && file.GetProperty("format").GetString() == "binary", "Multipart document omitted the binary file field.");
        Require(properties.TryGetProperty("note", out _), "Multipart document omitted the additional form field.");
        var required = schema.TryGetProperty("required", out var requiredElement)
            ? requiredElement.EnumerateArray().Select(x => x.GetString()).ToArray()
            : Array.Empty<string>();
        Require(!required.Contains("file"), "Optional upload was marked required in the OpenAPI document.");
        Require(required.Contains("note"), "The required non-file form field was not preserved.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public enum ConsumerApiGroup
{
    None = 0,
    [SwaggerApiGroupInfo(Title = "Consumer API", Description = "Package consumer versioned group")]
    Demo = 1
}

[ApiController]
#if NET10_0_OR_GREATER
[Asp.Versioning.ApiVersion("1.0")]
#else
[Microsoft.AspNetCore.Mvc.ApiVersion("1.0")]
#endif
[SwaggerApiGroup(ConsumerApiGroup.Demo)]
[Route("api/v{version:apiVersion}/v1-only")]
public sealed class ConsumerV1Controller : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok("v1");

    [HttpPost("upload")]
    [SwaggerUpload(Required = false)]
    public IActionResult Upload([FromForm, Required] string note, IFormFile file) => NoContent();
}

[ApiController]
#if NET10_0_OR_GREATER
[Asp.Versioning.ApiVersion("2.0")]
#else
[Microsoft.AspNetCore.Mvc.ApiVersion("2.0")]
#endif
[SwaggerApiGroup(ConsumerApiGroup.Demo)]
[Route("api/v{version:apiVersion}/v2-only")]
public sealed class ConsumerV2Controller : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok("v2");
}
#endif
