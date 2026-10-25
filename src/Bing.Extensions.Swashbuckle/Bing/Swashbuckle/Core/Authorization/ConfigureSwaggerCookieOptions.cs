using System;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Bing.Swashbuckle.Core.Authorization;

internal sealed class ConfigureSwaggerCookieOptions : IConfigureNamedOptions<CookieAuthenticationOptions>
{
    private readonly SwaggerExOptions _options;
    private readonly ISwaggerAuthorizationSessionStore _store;

    public ConfigureSwaggerCookieOptions(SwaggerExOptions options, ISwaggerAuthorizationSessionStore store)
    { _options = options; _store = store; }

    public void Configure(CookieAuthenticationOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string name, CookieAuthenticationOptions options)
    {
        if (name != SwaggerAuthorizationOptions.AuthenticationScheme) return;
        var authorization = _options.Authorization;
        if (authorization.ExpireTimeSpan <= TimeSpan.Zero || string.IsNullOrWhiteSpace(authorization.CookieName))
            throw new InvalidOperationException("Swagger authorization requires a positive lifetime and a cookie name.");
        options.Cookie.Name = authorization.CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = authorization.SecurePolicy;
        options.ExpireTimeSpan = authorization.ExpireTimeSpan;
        options.SlidingExpiration = false;
        options.SessionStore = _store;
    }
}
