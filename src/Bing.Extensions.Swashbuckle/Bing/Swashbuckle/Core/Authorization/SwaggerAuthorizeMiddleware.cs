using System;
using System.Linq;
using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Bing.Swashbuckle.Internals;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>按实际文档路由及 UI 路径保护 Swagger，不替换宿主用户或默认认证方案。</summary>
internal sealed class SwaggerAuthorizeMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SwaggerExOptions _options;
    private readonly SwaggerDocumentRoute _documents;
    private readonly string _prefix;
    private readonly string _login;
    private readonly string _logout;
    private readonly ILogger<SwaggerAuthorizeMiddleware> _logger;
    private readonly SwaggerLoginLimiter _limiter;
    private const string Scheme = SwaggerAuthorizationOptions.AuthenticationScheme;

    public SwaggerAuthorizeMiddleware(RequestDelegate next, SwaggerExOptions options, IInlineConstraintResolver constraintResolver, ILogger<SwaggerAuthorizeMiddleware> logger, SwaggerLoginLimiter limiter)
    {
        _next = next;
        _options = options;
        if (options.Authorization.UseHostAuthorization && string.IsNullOrWhiteSpace(options.Authorization.HostAuthenticationScheme))
            throw new InvalidOperationException("Host Swagger authorization requires an explicit HostAuthenticationScheme.");
        _logger = logger;
        _limiter = limiter;
        _prefix = options.SwaggerUiOptions.RoutePrefix.Length == 0 ? "" : "/" + options.SwaggerUiOptions.RoutePrefix;
        _login = _prefix + "/login.html";
        _logout = _prefix + "/logout";
        _documents = new SwaggerDocumentRoute(options.SwaggerOptions.RouteTemplate, constraintResolver);
    }

    public async Task Invoke(HttpContext context, IAntiforgery antiforgery)
    {
        var path = context.Request.Path;
        var document = HttpMethods.IsGet(context.Request.Method) && _documents.Matches(context);
        if (!document && !IsUiPath(path)) { await _next(context); return; }
        if (_options.Authorization.UseHostAuthorization)
        {
            await AuthorizeHostAsync(context, document);
            return;
        }
        if (path.Equals(new PathString(_login)))
        {
            await LoginAsync(context, antiforgery);
            return;
        }
        var authentication = await context.AuthenticateAsync(Scheme);
        if (!authentication.Succeeded)
        {
            if (document) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else context.Response.Redirect(context.Request.PathBase + _login);
            return;
        }
        if (path.Equals(new PathString(_logout)))
        {
            if (HttpMethods.IsGet(context.Request.Method))
            {
                _options.ContentSecurityPolicy?.Apply(context, SwaggerContentSecurityPolicyPage.Logout);
                await WritePageAsync(context, "<!doctype html><html lang=\"zh-CN\"><meta charset=\"utf-8\"><title>退出 Swagger</title><form method=\"post\">" + AntiforgeryInput(context, antiforgery) + "<button type=\"submit\">确认退出</button></form></html>");
            }
            else if (HttpMethods.IsPost(context.Request.Method))
            {
                if (!await ValidateAsync(context, antiforgery)) return;
                await context.SignOutAsync(Scheme);
                _logger.LogInformation(new EventId(1003, "SwaggerLogout"), "Swagger session revoked for {UserName}", authentication.Principal.Identity?.Name);
                context.Response.Redirect(context.Request.PathBase + _login);
            }
            else context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }
        await _next(context);
    }

    private async Task AuthorizeHostAsync(HttpContext context, bool document)
    {
        var settings = _options.Authorization;
        // 不执行宿主 SignOut，避免文档的旧退出链接扩大退出范围。
        if (context.Request.Path.Equals(new PathString(_logout)))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }
        var authentication = await context.AuthenticateAsync(settings.HostAuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal?.Identities.Any(identity => identity.IsAuthenticated) != true)
        {
            if (document) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else await context.ChallengeAsync(settings.HostAuthenticationScheme);
            return;
        }
        if (!string.IsNullOrWhiteSpace(settings.HostPolicy))
        {
            var authorization = context.RequestServices.GetRequiredService<IAuthorizationService>();
            var result = await authorization.AuthorizeAsync(authentication.Principal, context, settings.HostPolicy);
            if (!result.Succeeded)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        if (context.Request.Path.Equals(new PathString(_login)))
        {
            context.Response.Redirect(context.Request.PathBase + _prefix + "/index.html");
            return;
        }
        await _next(context);
    }

    private bool IsUiPath(PathString path)
    {
        // MVC 保留固定资源别名；严格模式下也必须经过同一登录/宿主策略，不能被自定义前缀绕过。
        if (_options.ContentSecurityPolicy != null && path.StartsWithSegments(new PathString("/swagger/resources"))) return true;
        if (_prefix.Length != 0) return path.StartsWithSegments(new PathString(_prefix));
        var urlsPath = new PathString("/" + _options.SwaggerUiOptions.SwaggerDocumentUrlsPath);
        if (path.Equals(urlsPath) || path.Equals(urlsPath.Add(new PathString("/")))) return true;
        if (path.Equals(new PathString("/oauth2-redirect.js"))) return SwaggerCspUI.HasExternalOAuthScript;
        var value = path.Value ?? "";
        return value == "" || value == "/" || new[] { "/index.html", "/index.js", "/index.css", "/login.html", "/logout", "/oauth2-redirect.html", "/swagger-ui.css", "/swagger-ui-bundle.js", "/swagger-ui-standalone-preset.js", "/favicon-16x16.png", "/favicon-32x32.png" }.Contains(value, StringComparer.OrdinalIgnoreCase)
            || path.StartsWithSegments(new PathString("/resources"));
    }

    private async Task LoginAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (HttpMethods.IsGet(context.Request.Method))
        {
            await WriteLoginAsync(context, antiforgery);
            return;
        }
        if (!HttpMethods.IsPost(context.Request.Method)) { context.Response.StatusCode = 405; return; }
        if (!await ValidateAsync(context, antiforgery)) return;
        var form = await context.Request.ReadFormAsync();
        var source = context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown";
        SwaggerAuthorizationUser user = null;
        var result = _limiter.Evaluate(source, () =>
        {
            user = _options.SwaggerAuthorizations.FirstOrDefault(x => x.UserName == form["userName"] && x.Password == form["password"]);
            return user != null;
        }, out var retryAfter);
        if (result == SwaggerLoginResult.Throttled)
        {
            context.Response.StatusCode = 429;
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            context.Response.Headers["Retry-After"] = seconds.ToString(CultureInfo.InvariantCulture);
            _logger.LogWarning(new EventId(1002, "SwaggerLoginThrottled"), "Swagger login throttled for {RemoteAddress}", source);
            await WriteLoginAsync(context, antiforgery, "尝试次数过多，请稍后重试。", form["userName"]);
            return;
        }
        if (result == SwaggerLoginResult.InvalidCredentials)
        {
            context.Response.StatusCode = 401;
            _logger.LogWarning(new EventId(1001, "SwaggerLoginFailed"), "Swagger login rejected for {RemoteAddress}", source);
            await WriteLoginAsync(context, antiforgery, "用户名或密码错误，请重新输入。", form["userName"]);
            return;
        }
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, user.UserName) }, Scheme);
        await context.SignInAsync(Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties
        {
            IsPersistent = true,
            AllowRefresh = false,
            ExpiresUtc = DateTimeOffset.UtcNow.Add(_options.Authorization.ExpireTimeSpan)
        });
        _logger.LogInformation(new EventId(1000, "SwaggerLoginSucceeded"), "Swagger login succeeded for {UserName} from {RemoteAddress}", user.UserName, source);
        context.Response.Redirect(context.Request.PathBase + _prefix + "/index.html");
    }

    private async Task WriteLoginAsync(HttpContext context, IAntiforgery antiforgery, string message = "", string userName = "")
    {
        var page = await Common.LoadContentAsync("login.html");
        page = SwaggerCspPage.Prepare(context, _options.ContentSecurityPolicy, SwaggerContentSecurityPolicyPage.Login, page);
        // 先替换模板标记，再插入用户数据，避免用户名被当成模板执行。
        page = page.Replace("%(AntiforgeryInput)", AntiforgeryInput(context, antiforgery))
            .Replace("%(LoginMessage)", HtmlEncoder.Default.Encode(message));
        await WritePageAsync(context, page.Replace("%(UserName)", HtmlEncoder.Default.Encode(userName ?? "")));
    }

    private static string AntiforgeryInput(HttpContext context, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        return "<input type=\"hidden\" name=\"" + HtmlEncoder.Default.Encode(tokens.FormFieldName) + "\" value=\"" + HtmlEncoder.Default.Encode(tokens.RequestToken) + "\">";
    }

    private async Task<bool> ValidateAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!context.Request.HasFormContentType) { context.Response.StatusCode = 400; return false; }
        try { await antiforgery.ValidateRequestAsync(context); return true; }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = 400;
            _logger.LogWarning(new EventId(1004, "SwaggerAntiforgeryRejected"), "Swagger form antiforgery validation failed");
            return false;
        }
    }

    private static Task WritePageAsync(HttpContext context, string html)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsync(html);
    }
}
