using Microsoft.Extensions.Hosting;
using System.Collections.Concurrent;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace Bing.Extensions.Swashbuckle.Tests;

internal sealed class TestApplication : IAsyncDisposable
{
    public const string HostAuthenticationScheme = "HostDefault";
    public const string UserName = "swagger-user";
    public const string Password = "swagger-password";

    private readonly IHost _server;

    private TestApplication(IHost server, TestSwaggerAuthorizationSessionStore sessionStore)
    {
        _server = server;
        SessionStore = sessionStore;
        Client = server.GetTestClient();
    }

    public HttpClient Client { get; }

    public TestSwaggerAuthorizationSessionStore SessionStore { get; }

    public IServiceProvider Services => _server.Services;

    public static TestApplication Start(
        string routePrefix = "swagger",
        string pathBase = null,
        string documentRouteTemplate = null,
        IDataProtectionProvider dataProtectionProvider = null,
        TestSwaggerAuthorizationSessionStore sessionStore = null,
        bool useDefaultSessionStore = false,
        Action<SwaggerExOptions> configureOptions = null, ILoggerProvider loggerProvider = null,
        Action<IServiceCollection> configureServices = null, ISwaggerAuthorizationSessionStore externalSessionStore = null)
    {
        if (!useDefaultSessionStore)
            sessionStore ??= new TestSwaggerAuthorizationSessionStore();

        var builder = new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(TestApplication).Assembly);
                if (loggerProvider != null) services.AddLogging(logging => logging.AddProvider(loggerProvider));
                services.AddAuthentication(HostAuthenticationScheme)
                    .AddCookie(HostAuthenticationScheme, options => options.LoginPath = "/host-login");
                services.AddAuthorization();
                if (sessionStore != null)
                    services.AddSingleton<ISwaggerAuthorizationSessionStore>(sessionStore);
                if (externalSessionStore != null)
                    services.AddSingleton(externalSessionStore);
                if (dataProtectionProvider != null)
                    services.AddSingleton(dataProtectionProvider);

                services.AddSwaggerEx(options =>
                {
                    options.RoutePrefix = routePrefix;
                    options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser(UserName, Password));
                    if (documentRouteTemplate != null)
                        options.UseSwaggerAction = swagger => swagger.RouteTemplate = documentRouteTemplate;
                    configureOptions?.Invoke(options);
                });
                configureServices?.Invoke(services);
            })
            .Configure(app =>
            {
                if (!string.IsNullOrWhiteSpace(pathBase))
                    app.UsePathBase(pathBase);

                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseSwaggerEx();
                app.UseEndpoints(endpoints => endpoints.MapControllers());
            }));

        return new TestApplication(builder.Start(), sessionStore);
    }

    public ValueTask DisposeAsync()
    {
        Client.Dispose();
        _server.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed class TestSwaggerAuthorizationSessionStore : ISwaggerAuthorizationSessionStore
{
    private readonly ConcurrentDictionary<string, AuthenticationTicket> _tickets = new();
    private int _removeCalls;

    public int Count => _tickets.Count;

    public int RemoveCalls => Volatile.Read(ref _removeCalls);

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.NewGuid().ToString("N");
        await RenewAsync(key, ticket);
        return key;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        _tickets[key] = ticket;
        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket> RetrieveAsync(string key)
    {
        if (!_tickets.TryGetValue(key, out var ticket))
            return Task.FromResult<AuthenticationTicket>(null);

        if (ticket.Properties.ExpiresUtc <= DateTimeOffset.UtcNow)
        {
            _tickets.TryRemove(key, out _);
            return Task.FromResult<AuthenticationTicket>(null);
        }

        return Task.FromResult(ticket);
    }

    public Task RemoveAsync(string key)
    {
        Interlocked.Increment(ref _removeCalls);
        _tickets.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public void ExpireAll()
    {
        foreach (var ticket in _tickets.Values)
            ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
    }
}

[ApiController]
[Route("api")]
public sealed class AuthorizationTestController : ControllerBase
{
    [HttpGet("probe")]
    public IActionResult Probe() => Ok("api-ok");

    [HttpGet("host-auth")]
    [Authorize]
    public IActionResult HostAuthentication() => Ok("host-auth-ok");
}

[ApiController]
[Route("swagger-business")]
public sealed class SimilarSwaggerRouteController : ControllerBase
{
    [HttpGet]
    public IActionResult Probe() => Ok("business-route-ok");
}
