using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

[CollectionDefinition(nameof(SwaggerAuthorizationCollection), DisableParallelization = true)]
public sealed class SwaggerAuthorizationCollection { }

[Collection(nameof(SwaggerAuthorizationCollection))]
public sealed class AuthorizationTests
{
    [Theory]
    [InlineData("swagger", "")]
    [InlineData("", "/tenant")]
    public async Task Host_scheme_and_policy_protect_docs_without_signing_out_host(string prefix, string pathBase)
    {
        await using var app = TestApplication.Start(routePrefix: prefix, pathBase: pathBase,
            configureOptions: options =>
            {
                options.SwaggerAuthorizations.Clear();
                options.Authorization.UseHostAuthorization = true;
                options.Authorization.HostAuthenticationScheme = TestApplication.HostAuthenticationScheme;
                options.Authorization.HostPolicy = "DocsReader";
            }, configureServices: services => services.AddAuthorization(options =>
                options.AddPolicy("DocsReader", policy => policy.RequireClaim("docs", "read"))));
        var ui = pathBase + (prefix.Length == 0 ? "" : "/" + prefix) + "/index.html";
        Assert.Equal(HttpStatusCode.Redirect, (await app.Client.GetAsync(ui)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync(pathBase + "/swagger/v1/swagger.json")).StatusCode);
        var cookieOptions = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(TestApplication.HostAuthenticationScheme);
        foreach (var allowed in new[] { false, true })
        {
            var identity = new ClaimsIdentity(new[] { new Claim("docs", allowed ? "read" : "none") }, TestApplication.HostAuthenticationScheme);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
                new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, TestApplication.HostAuthenticationScheme);
            app.Client.DefaultRequestHeaders.Remove("Cookie");
            app.Client.DefaultRequestHeaders.Add("Cookie", cookieOptions.Cookie.Name + "=" + cookieOptions.TicketDataFormat.Protect(ticket));
            Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await app.Client.GetAsync(ui)).StatusCode);
            Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await app.Client.GetAsync(pathBase + "/swagger/v1/swagger.json")).StatusCode);
        }
        var logout = pathBase + (prefix.Length == 0 ? "" : "/" + prefix) + "/logout";
        var response = await app.Client.PostAsync(logout, new StringContent(""));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync(pathBase + "/api/host-auth")).StatusCode);
    }

    [Fact]
    public async Task Distributed_store_shares_cookie_and_revocation_across_instances()
    {
        using var cacheServices = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();
        var cache = cacheServices.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>();
        var protection = new EphemeralDataProtectionProvider();
        var firstStore = new DistributedSwaggerAuthorizationSessionStore(cache, protection, "shared-app");
        var secondStore = new DistributedSwaggerAuthorizationSessionStore(cache, protection, "shared-app");
        await using var first = TestApplication.Start(dataProtectionProvider: protection, externalSessionStore: firstStore);
        await using var second = TestApplication.Start(dataProtectionProvider: protection, externalSessionStore: secondStore);
        var cookie = await LoginAsync(first);
        second.Client.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK, (await second.Client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
        // 退出在第二实例执行，原实例持有的同一 Cookie 随即失效。
        var challenge = await GetAntiforgeryChallengeAsync(second, "/swagger/logout");
        using var logout = await PostFormAsync(second.Client, "/swagger/logout", challenge.Token,
            cookie + "; " + challenge.CookieHeader, "", "");
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        first.Client.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.Client.GetAsync("/swagger/v1/swagger.json")).StatusCode);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity("test")),
            new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(1) }, "test");
        var key = await firstStore.StoreAsync(ticket);
        Assert.NotNull(await secondStore.RetrieveAsync(key));
        Assert.Null(await new DistributedSwaggerAuthorizationSessionStore(cache, protection, "other-app").RetrieveAsync(key));
        await secondStore.RemoveAsync(key);
        await firstStore.RenewAsync(key, ticket);
        Assert.Null(await firstStore.RetrieveAsync(key));
        ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        await Assert.ThrowsAsync<ArgumentException>(() => firstStore.StoreAsync(ticket));
        // 即使后端错误保留了过期数据，票据本身的绝对期限仍必须生效。
        var protector = protection.CreateProtector("Bing.Swashbuckle.DistributedTicket.v1", "shared-app");
        await cache.SetAsync("shared-app:" + key, protector.Protect(TicketSerializer.Default.Serialize(ticket)), new());
        Assert.Null(await firstStore.RetrieveAsync(key));
        Assert.Null(await cache.GetAsync("shared-app:" + key));
        await cache.SetAsync("shared-app:" + key, new byte[] { 1, 2, 3 }, new());
        Assert.Null(await firstStore.RetrieveAsync(key));
    }

    [Theory]
    [InlineData("swagger", "/swagger/index.html", "/swagger/login.html")]
    [InlineData("reference", "/reference/index.html", "/reference/login.html")]
    [InlineData("", "/index.html", "/login.html")]
    public async Task Unauthenticated_ui_redirects_and_default_document_returns_unauthorized(
        string routePrefix,
        string uiPath,
        string loginPath)
    {
        await using var app = TestApplication.Start(routePrefix);

        using var uiResponse = await app.Client.GetAsync(uiPath);
        Assert.Equal(HttpStatusCode.Redirect, uiResponse.StatusCode);
        Assert.Equal(loginPath, uiResponse.Headers.Location?.OriginalString);

        using var documentResponse = await app.Client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.Unauthorized, documentResponse.StatusCode);

        using var yamlResponse = await app.Client.GetAsync("/swagger/v1/swagger.yaml");
        Assert.Equal(HttpStatusCode.Unauthorized, yamlResponse.StatusCode);
    }

    [Fact]
    public async Task Empty_prefix_protects_root_and_ui_assets_but_leaves_similar_business_routes_open()
    {
        await using var app = TestApplication.Start(routePrefix: "");

        foreach (var path in new[] { "/", "/index.html", "/swagger-ui.css", "/swagger-ui-bundle.js" })
        {
            using var response = await app.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/login.html", response.Headers.Location?.OriginalString);
        }

        using var apiResponse = await app.Client.GetAsync("/api/probe");
        Assert.Equal(HttpStatusCode.OK, apiResponse.StatusCode);

        using var similarRouteResponse = await app.Client.GetAsync("/swagger-business");
        Assert.Equal(HttpStatusCode.OK, similarRouteResponse.StatusCode);
    }

    [Fact]
    public async Task Custom_document_route_template_is_protected()
    {
        await using var app = TestApplication.Start(documentRouteTemplate: "openapi/{documentName}.json");

        using var response = await app.Client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Path_base_is_preserved_in_login_redirects_and_document_route_is_protected()
    {
        await using var app = TestApplication.Start(routePrefix: "reference", pathBase: "/tenant");

        using var uiResponse = await app.Client.GetAsync("/tenant/reference/index.html");
        Assert.Equal(HttpStatusCode.Redirect, uiResponse.StatusCode);
        Assert.Equal("/tenant/reference/login.html", uiResponse.Headers.Location?.OriginalString);

        using var documentResponse = await app.Client.GetAsync("/tenant/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.Unauthorized, documentResponse.StatusCode);
    }

    [Fact]
    public async Task Login_page_contains_antiforgery_field_and_post_requires_its_cookie()
    {
        await using var app = TestApplication.Start();
        var challenge = await GetAntiforgeryChallengeAsync(app, "/swagger/login.html");

        using var missingCookieResponse = await PostFormAsync(
            app.Client,
            "/swagger/login.html",
            challenge.Token,
            cookieHeader: null,
            TestApplication.UserName,
            TestApplication.Password);

        Assert.Equal(HttpStatusCode.BadRequest, missingCookieResponse.StatusCode);
        Assert.Equal(0, app.SessionStore.Count);
    }

    [Fact]
    public async Task Invalid_credentials_return_unauthorized_and_valid_credentials_redirect_to_index()
    {
        await using var app = TestApplication.Start();
        var challenge = await GetAntiforgeryChallengeAsync(app, "/swagger/login.html");

        using var invalidResponse = await PostFormAsync(
            app.Client,
            "/swagger/login.html",
            challenge.Token,
            challenge.CookieHeader,
            TestApplication.UserName,
            "wrong-password");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResponse.StatusCode);
        Assert.Equal(0, app.SessionStore.Count);

        using var validResponse = await PostFormAsync(
            app.Client,
            "/swagger/login.html",
            challenge.Token,
            challenge.CookieHeader,
            TestApplication.UserName,
            TestApplication.Password);
        Assert.Equal(HttpStatusCode.Redirect, validResponse.StatusCode);
        Assert.Equal("/swagger/index.html", validResponse.Headers.Location?.OriginalString);

        var authCookie = GetCookiePair(validResponse, "SWAGGER_AUTH_COOKIE");
        Assert.NotNull(authCookie);
        Assert.Equal(1, app.SessionStore.Count);

        using var uiResponse = await GetWithCookiesAsync(app.Client, "/swagger/index.html", authCookie);
        Assert.Equal(HttpStatusCode.OK, uiResponse.StatusCode);
    }

    [Fact]
    public async Task Legacy_token_cookie_is_rejected_and_host_default_authentication_is_unchanged()
    {
        await using var app = TestApplication.Start();
        var legacyToken = new SwaggerAuthorizationUser(TestApplication.UserName, TestApplication.Password).Token;

        using var swaggerResponse = await GetWithCookiesAsync(
            app.Client,
            "/swagger/index.html",
            $"SWAGGER_AUTH_COOKIE={legacyToken}");
        Assert.Equal(HttpStatusCode.Redirect, swaggerResponse.StatusCode);
        Assert.Equal("/swagger/login.html", swaggerResponse.Headers.Location?.OriginalString);

        var authenticationOptions = app.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        Assert.Equal(TestApplication.HostAuthenticationScheme, authenticationOptions.DefaultScheme);
        Assert.Equal(TestApplication.HostAuthenticationScheme,
            authenticationOptions.DefaultAuthenticateScheme ?? authenticationOptions.DefaultScheme);
        Assert.Equal(TestApplication.HostAuthenticationScheme,
            authenticationOptions.DefaultChallengeScheme ?? authenticationOptions.DefaultScheme);

        using var hostAuthResponse = await app.Client.GetAsync("/api/host-auth");
#if NET10_0_OR_GREATER
        // .NET 10 的宿主 Cookie 认证对 API 端点默认返回 401。
        Assert.Equal(HttpStatusCode.Unauthorized, hostAuthResponse.StatusCode);
#else
        Assert.Equal(HttpStatusCode.Redirect, hostAuthResponse.StatusCode);
        Assert.Equal("/host-login", hostAuthResponse.Headers.Location?.AbsolutePath);
#endif
    }

    [Fact]
    public async Task Get_logout_does_not_revoke_session_but_antiforgery_post_logout_revokes_old_cookie()
    {
        await using var app = TestApplication.Start();
        var challenge = await GetAntiforgeryChallengeAsync(app, "/swagger/login.html");
        using var loginResponse = await PostFormAsync(
            app.Client,
            "/swagger/login.html",
            challenge.Token,
            challenge.CookieHeader,
            TestApplication.UserName,
            TestApplication.Password);
        var authCookie = GetCookiePair(loginResponse, "SWAGGER_AUTH_COOKIE");
        Assert.NotNull(authCookie);

        using (var getLogoutResponse = await GetWithCookiesAsync(app.Client, "/swagger/logout", authCookie))
        {
            Assert.NotEqual(HttpStatusCode.BadRequest, getLogoutResponse.StatusCode);
            Assert.Equal(0, app.SessionStore.RemoveCalls);
        }

        using (var stillAuthorizedResponse = await GetWithCookiesAsync(app.Client, "/swagger/index.html", authCookie))
            Assert.Equal(HttpStatusCode.OK, stillAuthorizedResponse.StatusCode);

        var logoutCookies = JoinCookieHeaders(challenge.CookieHeader, authCookie);
        using var postLogoutResponse = await PostFormAsync(
            app.Client,
            "/swagger/logout",
            challenge.Token,
            logoutCookies,
            userName: null,
            password: null);
        Assert.True((int)postLogoutResponse.StatusCode is >= 200 and < 400);
        Assert.True(app.SessionStore.RemoveCalls > 0);

        using var replayResponse = await GetWithCookiesAsync(app.Client, "/swagger/index.html", authCookie);
        Assert.Equal(HttpStatusCode.Redirect, replayResponse.StatusCode);
        Assert.Equal("/swagger/login.html", replayResponse.Headers.Location?.OriginalString);

        using var documentReplayResponse = await GetWithCookiesAsync(app.Client, "/swagger/v1/swagger.json", authCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, documentReplayResponse.StatusCode);
    }

    [Fact]
    public async Task Expired_session_is_rejected_without_waiting()
    {
        await using var app = TestApplication.Start();
        var authCookie = await LoginAsync(app);
        app.SessionStore.ExpireAll();

        using var uiResponse = await GetWithCookiesAsync(app.Client, "/swagger/index.html", authCookie);
        Assert.Equal(HttpStatusCode.Redirect, uiResponse.StatusCode);

        using var documentResponse = await GetWithCookiesAsync(app.Client, "/swagger/v1/swagger.json", authCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, documentResponse.StatusCode);
    }

    [Fact]
    public async Task Cookie_from_previous_host_is_rejected_when_session_store_is_empty_after_restart()
    {
        var dataProtectionProvider = new EphemeralDataProtectionProvider();
        string authCookie;
        await using (var firstApp = TestApplication.Start(dataProtectionProvider: dataProtectionProvider))
            authCookie = await LoginAsync(firstApp);

        await using var restartedApp = TestApplication.Start(dataProtectionProvider: dataProtectionProvider);
        using var response = await GetWithCookiesAsync(restartedApp.Client, "/swagger/index.html", authCookie);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/swagger/login.html", response.Headers.Location?.OriginalString);
        Assert.Equal(0, restartedApp.SessionStore.Count);
    }

    [Fact]
    public async Task Logout_without_valid_antiforgery_does_not_revoke_the_session()
    {
        await using var app = TestApplication.Start();
        var cookie = await LoginAsync(app);
        using var response = await PostFormAsync(app.Client, "/swagger/logout", "invalid", cookie, null, null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, app.SessionStore.Count);
        using var stillLoggedIn = await GetWithCookiesAsync(app.Client, "/swagger/index.html", cookie);
        Assert.Equal(HttpStatusCode.OK, stillLoggedIn.StatusCode);
    }

    [Fact]
    public async Task Cookie_defaults_are_scoped_to_the_named_swagger_scheme()
    {
        await using var app = TestApplication.Start();
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(SwaggerAuthorizationOptions.AuthenticationScheme);

        Assert.Equal("SWAGGER_AUTH_COOKIE", options.Cookie.Name);
        Assert.Equal(TimeSpan.FromHours(8), options.ExpireTimeSpan);
        Assert.Equal(CookieSecurePolicy.SameAsRequest, options.Cookie.SecurePolicy);
        Assert.False(options.SlidingExpiration);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.Cookie.SameSite);
        Assert.Equal(app.SessionStore, options.SessionStore);
    }

    [Fact]
    public async Task Custom_prefix_resources_validate_names_and_serve_language_scripts()
    {
        await using var app = TestApplication.Start(routePrefix: "reference");
        var authCookie = await LoginAsync(app, "reference");

        using var missingResourceName = await GetWithCookiesAsync(app.Client, "/reference/resources", authCookie);
        Assert.Equal(HttpStatusCode.BadRequest, missingResourceName.StatusCode);

        using var unknownResource = await GetWithCookiesAsync(app.Client, "/reference/resources?name=missing.css", authCookie);
        Assert.Equal(HttpStatusCode.NotFound, unknownResource.StatusCode);

        using var missingLanguageName = await GetWithCookiesAsync(app.Client, "/reference/resources/getLanguage", authCookie);
        Assert.Equal(HttpStatusCode.BadRequest, missingLanguageName.StatusCode);

        using var unknownLanguage = await GetWithCookiesAsync(app.Client, "/reference/resources/getLanguage?name=missing", authCookie);
        Assert.Equal(HttpStatusCode.NotFound, unknownLanguage.StatusCode);

        using var languageScript = await GetWithCookiesAsync(
            app.Client,
            "/reference/resources/getLanguage?name=zh-cn",
            authCookie);
        Assert.Equal(HttpStatusCode.OK, languageScript.StatusCode);
        Assert.Equal("application/javascript", languageScript.Content.Headers.ContentType?.MediaType);
        Assert.False(string.IsNullOrWhiteSpace(await languageScript.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Default_memory_store_keeps_absolute_expiration_and_independent_ticket_copies()
    {
        await using var app = TestApplication.Start(useDefaultSessionStore: true);
        var store = Assert.IsType<MemorySwaggerAuthorizationSessionStore>(
            app.Services.GetRequiredService<ISwaggerAuthorizationSessionStore>());
        var expiration = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds());
        var properties = new AuthenticationProperties { ExpiresUtc = expiration };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Name, "original-user") },
            "test"));
        var ticket = new AuthenticationTicket(principal, properties, "test");

        var key = await store.StoreAsync(ticket);
        ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        ticket.Principal.Identities.First().AddClaim(new Claim(ClaimTypes.Role, "mutated"));

        var storedTicket = await store.RetrieveAsync(key);
        Assert.NotNull(storedTicket);
        Assert.Equal(expiration, storedTicket.Properties.ExpiresUtc);
        Assert.DoesNotContain(storedTicket.Principal.Claims, claim => claim.Type == ClaimTypes.Role);

        storedTicket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        var secondRead = await store.RetrieveAsync(key);
        Assert.NotNull(secondRead);
        Assert.Equal(expiration, secondRead.Properties.ExpiresUtc);

        var expiredTicket = new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity("test")),
            new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1) },
            "test");
        var expiredKey = await store.StoreAsync(expiredTicket);
        Assert.Null(await store.RetrieveAsync(expiredKey));
    }

    private static async Task<string> LoginAsync(TestApplication app, string routePrefix = "swagger")
    {
        var loginPath = routePrefix.Length == 0 ? "/login.html" : $"/{routePrefix}/login.html";
        var challenge = await GetAntiforgeryChallengeAsync(app, loginPath);
        using var response = await PostFormAsync(
            app.Client,
            loginPath,
            challenge.Token,
            challenge.CookieHeader,
            TestApplication.UserName,
            TestApplication.Password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return GetCookiePair(response, "SWAGGER_AUTH_COOKIE");
    }

    private static async Task<AntiforgeryChallenge> GetAntiforgeryChallengeAsync(TestApplication app, string path)
    {
        using var response = await app.Client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(html));

        var tokenMatch = Regex.Match(
            html,
            "<input(?=[^>]*name=[\"']__RequestVerificationToken[\"'])(?=[^>]*type=[\"']hidden[\"'])[^>]*value=[\"']([^\"']+)",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        Assert.True(tokenMatch.Success, "The login page must include a hidden antiforgery token field.");

        var cookies = GetCookiePairs(response);
        Assert.NotEmpty(cookies);
        return new AntiforgeryChallenge(tokenMatch.Groups[1].Value, string.Join("; ", cookies));
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client,
        string path,
        string token,
        string cookieHeader,
        string userName,
        string password)
    {
        var values = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        };
        if (userName != null)
            values["userName"] = userName;
        if (password != null)
            values["password"] = password;

        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent(values)
        };
        if (cookieHeader != null)
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetWithCookiesAsync(HttpClient client, string path, string cookieHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        return await client.SendAsync(request);
    }

    private static string GetCookiePair(HttpResponseMessage response, string cookieName) =>
        GetCookiePairs(response).FirstOrDefault(cookie => cookie.StartsWith(cookieName + "=", StringComparison.Ordinal));

    private static string[] GetCookiePairs(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(value => value.Split(';', 2)[0]).ToArray()
            : Array.Empty<string>();

    private static string JoinCookieHeaders(params string[] headers) =>
        string.Join("; ", headers.Where(header => !string.IsNullOrWhiteSpace(header)));

    private sealed record AntiforgeryChallenge(string Token, string CookieHeader);
}
