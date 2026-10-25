using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Bing.Extensions.Swashbuckle.Tests;

public class LoginProtectionTests
{
    [Fact]
    public void Concurrent_failures_are_bounded_and_lockout_expires_without_waiting()
    {
        var now = DateTimeOffset.UtcNow;
        var options = new SwaggerAuthorizationOptions { LoginFailureLimit = 3 };
        var limiter = new SwaggerLoginLimiter(options, () => now);
        var validations = 0;
        Parallel.For(0, 20, iteration => limiter.Evaluate("client", () => { Interlocked.Increment(ref validations); return false; }, out _));
        Assert.Equal(3, validations);
        Assert.Equal(SwaggerLoginResult.Success, limiter.Evaluate("different-client", () => true, out _));
        Assert.Equal(SwaggerLoginResult.Throttled, limiter.Evaluate("client", () => true, out var retry));
        Assert.Equal(options.LoginLockoutDuration, retry);
        now += options.LoginLockoutDuration;
        Assert.Equal(SwaggerLoginResult.Success, limiter.Evaluate("client", () => true, out _));
    }

    [Fact]
    public void Successful_login_resets_failures_and_client_capacity_recovers_after_expiration()
    {
        var now = DateTimeOffset.UtcNow;
        var options = new SwaggerAuthorizationOptions { MaxTrackedLoginClients = 1, LoginFailureLimit = 2 };
        var limiter = new SwaggerLoginLimiter(options, () => now);
        Assert.Equal(SwaggerLoginResult.InvalidCredentials, limiter.Evaluate("a", () => false, out _));
        Assert.Equal(SwaggerLoginResult.Throttled, limiter.Evaluate("b", () => false, out _));
        Assert.Equal(SwaggerLoginResult.Success, limiter.Evaluate("a", () => true, out _));
        Assert.Equal(SwaggerLoginResult.InvalidCredentials, limiter.Evaluate("b", () => false, out _));
        now += options.LoginFailureWindow;
        Assert.Equal(SwaggerLoginResult.InvalidCredentials, limiter.Evaluate("a", () => false, out _));
    }

    [Fact]
    public async Task Failed_login_renders_retry_form_and_throttling_emits_safe_audit_events()
    {
        var logs = new CaptureLogs();
        await using var app = TestApplication.Start(configureOptions: options => options.Authorization.LoginFailureLimit = 1, loggerProvider: logs);
        var challenge = await Challenge(app.Client);
        var user = "\"><script>alert(1)</script>";
        const string password = "do-not-log-this-password";
        using var rejected = await Login(app.Client, challenge, user, password);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        var html = await rejected.Content.ReadAsStringAsync();
        Assert.Contains("用户名或密码错误", WebUtility.HtmlDecode(html));
        Assert.Contains("<form method=\"post\">", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain(password, html);
        Assert.Contains("name=\"password\"", html);
        using var throttled = await Login(app.Client, challenge, TestApplication.UserName, TestApplication.Password);
        Assert.Equal(429, (int)throttled.StatusCode);
        Assert.NotNull(throttled.Headers.RetryAfter);
        Assert.Contains(logs.Events, item => item.Id == 1001);
        Assert.Contains(logs.Events, item => item.Id == 1002);
        Assert.DoesNotContain(logs.Events, item => item.Message.Contains(password) || item.Message.Contains(user) || item.Message.Contains(challenge.Token));
    }

    [Fact]
    public async Task Successful_login_and_post_logout_emit_audit_events()
    {
        var logs = new CaptureLogs();
        await using var app = TestApplication.Start(loggerProvider: logs);
        var challenge = await Challenge(app.Client);
        using var loggedIn = await Login(app.Client, challenge, TestApplication.UserName, TestApplication.Password);
        var authCookie = loggedIn.Headers.GetValues("Set-Cookie").First(value => value.StartsWith("SWAGGER_AUTH_COOKIE=")).Split(';')[0];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/swagger/logout")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = challenge.Token }) };
        request.Headers.Add("Cookie", challenge.Cookie + "; " + authCookie);
        using var loggedOut = await app.Client.SendAsync(request);
        Assert.Equal(302, (int)loggedOut.StatusCode);
        Assert.Contains(logs.Events, item => item.Id == 1000);
        Assert.Contains(logs.Events, item => item.Id == 1003);
        Assert.DoesNotContain(logs.Events, item => item.Message.Contains(TestApplication.Password) || item.Message.Contains(authCookie));
    }

    private static async Task<(string Token, string Cookie)> Challenge(HttpClient client)
    {
        using var response = await client.GetAsync("/swagger/login.html");
        var html = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return (WebUtility.HtmlDecode(token), string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0])));
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, (string Token, string Cookie) challenge, string user, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/swagger/login.html")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = challenge.Token, ["userName"] = user, ["password"] = password }) };
        request.Headers.Add("Cookie", challenge.Cookie);
        return client.SendAsync(request);
    }

    private sealed class CaptureLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(int Id, string Message)> Events { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable BeginScope<TState>(TState state) => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception exception, Func<TState, Exception, string> formatter) => Events.Enqueue((id.Id, formatter(state, exception)));
        public void Dispose() { }
    }
}
