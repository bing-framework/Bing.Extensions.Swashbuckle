using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bing.Swashbuckle;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bing.Swashbuckle.Scalar;

/// <summary>可选 Scalar 入口；静态资源由宿主提供固定版本文件，运行时不访问 CDN。</summary>
public static class ScalarReferenceExtensions
{
    /// <summary>
    /// 安装原 Swagger 管线并在其 resources/scalar/ 子路径提供 Scalar；替代 UseSwaggerEx 调用。
    /// documentPath 为应用内绝对路径（不含 PathBase），scriptFile 为 Scalar standalone.js 的本地路径。
    /// 文档登录及资源保护沿用核心选项，Swagger UI 仍在原入口。
    /// </summary>
    public static IApplicationBuilder UseSwaggerExWithScalar(this IApplicationBuilder app, string scriptFile,
        string documentPath = "/swagger/v1/swagger.json")
    {
        if (app == null) throw new ArgumentNullException(nameof(app));
        if (string.IsNullOrWhiteSpace(documentPath) || !documentPath.StartsWith("/", StringComparison.Ordinal)
            || documentPath.StartsWith("//", StringComparison.Ordinal) || documentPath.Contains('\\')
            || documentPath.Any(character => char.IsControl(character) || char.IsWhiteSpace(character))
            || documentPath.Contains('?') || documentPath.Contains('#')
            || Array.Exists(documentPath.Split('/'), part => part == "." || part == ".." || part.Contains('%')))
            throw new ArgumentException("Scalar documentPath must be an application-local absolute path without query or traversal.", nameof(documentPath));
        return UseScalar(app, scriptFile, documentPath);
    }

    /// <summary>按 Swagger UI 最终配置的名称和顺序展示本地文档分组。</summary>
    public static IApplicationBuilder UseSwaggerExWithScalarGroups(this IApplicationBuilder app, string scriptFile)
        => UseScalar(app, scriptFile, null);

    /// <summary>在同一条 Swagger 管线中启用 Scalar 分组页面和导航。</summary>
    public static void UseScalar(this SwaggerExOptions options, string scriptFile = null,
        Action<ScalarUIOptions> configure = null)
    {
        var ui = new ScalarUIOptions();
        configure?.Invoke(ui);
        scriptFile ??= Path.Combine(AppContext.BaseDirectory, "BingUI", "Scalar", "standalone.js");
        options.ScalarUI = app => MountScalar(app, scriptFile, null, ui);
    }

    private static IApplicationBuilder UseScalar(IApplicationBuilder app, string scriptFile, string documentPath)
    {
        if (app == null) throw new ArgumentNullException(nameof(app));
        app.UseSwaggerEx();
        return MountScalar(app, scriptFile, documentPath);
    }

    private static IApplicationBuilder MountScalar(IApplicationBuilder app, string scriptFile, string documentPath, ScalarUIOptions ui = null)
    {
        var script = File.ReadAllBytes(Path.GetFullPath(scriptFile ?? throw new ArgumentNullException(nameof(scriptFile))));
        if (script.Length == 0) throw new ArgumentException("Scalar script is empty.", nameof(scriptFile));
        var initializationScript = LoadResource("scalar-init.js");
        var mobileStyle = LoadResource("scalar-mobile.css");
        // 认证中间件始终先于 Scalar 执行，避免依赖宿主记住安全的中间件顺序。
        var options = app.ApplicationServices.GetRequiredService<SwaggerExOptions>();
        app.Use(async (context, next) =>
        {
            var uiOptions = options.SwaggerUiOptions;
            var prefix = uiOptions.RoutePrefix;
            var route = (prefix.Length == 0 ? "" : "/" + prefix) + "/resources/scalar";
            var path = context.Request.Path.Value;
            var isInitializer = options.ContentSecurityPolicy != null && path == route + "/scalar-init.js";
            var isHelpStyle = path == route + "/authorization-help.css";
            var isMobileStyle = path == route + "/scalar-mobile.css";
            if (path != route && path != route + "/" && path != route + "/scalar.js" && !isInitializer && !isHelpStyle && !isMobileStyle) { await next(); return; }
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (!HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.StatusCode = 405;
                context.Response.Headers["Allow"] = "GET";
                return;
            }
            if (path == route) { context.Response.Redirect(context.Request.PathBase + route + "/"); return; }
            if (isHelpStyle || isMobileStyle)
            {
                context.Response.ContentType = "text/css; charset=utf-8";
                await context.Response.Body.WriteAsync(isMobileStyle ? mobileStyle : AuthorizationHelp.Css, context.RequestAborted);
                return;
            }
            if (path == route + "/scalar.js" || isInitializer)
            {
                context.Response.ContentType = "text/javascript; charset=utf-8";
                await context.Response.Body.WriteAsync(isInitializer ? initializationScript : script, context.RequestAborted);
                return;
            }
            var settingsData = new Dictionary<string, object>
            {
                ["persistAuth"] = false, ["withDefaultFonts"] = false, ["telemetry"] = false,
                ["showDeveloperTools"] = "never", ["showToolbar"] = "never", ["hideClientButton"] = true,
                ["agent"] = new { disabled = true }, ["mcp"] = new { disabled = true }
            };
            if (ui?.Theme != null) settingsData["theme"] = ui.Theme;
            if (ui?.HideSearch == true) settingsData["hideSearch"] = true;
            if (ui?.HideTestRequestButton == true) settingsData["hideTestRequestButton"] = true;
            if (documentPath == null)
            {
                var group = options.ScalarUI == null ? null : context.Request.Query["group"].ToString();
                settingsData["sources"] = LocalDocuments.Resolve(uiOptions, prefix.Length == 0 ? "" : "/" + prefix)
                    .Select(doc => new { title = doc.Name, url = context.Request.PathBase + doc.Path,
                        @default = doc.Name == group });
            }
            else
                settingsData["url"] = context.Request.PathBase + documentPath;
            var config = JsonSerializer.Serialize(settingsData);
            var swaggerLink = HtmlEncoder.Default.Encode(context.Request.PathBase + (prefix.Length == 0 ? "" : "/" + prefix) + "/index.html");
            var logout = options.SwaggerAuthorizations?.Any() == true && !options.Authorization.UseHostAuthorization
                ? " · <a href=\"" + HtmlEncoder.Default.Encode(context.Request.PathBase + (prefix.Length == 0 ? "" : "/" + prefix) + "/logout") + "\">退出文档</a>" : "";
            var csp = options.ContentSecurityPolicy?.Apply(context, SwaggerContentSecurityPolicyPage.Scalar);
            var nonce = csp?.Nonce == null ? "" : HtmlEncoder.Default.Encode(csp.Nonce);
            var nonceMeta = nonce.Length == 0 ? "" : "<meta property=\"csp-nonce\" content=\"" + nonce + "\">";
            var nonceAttribute = nonce.Length == 0 ? "" : " nonce=\"" + nonce + "\"";
            // 配置属于数据，不作为可执行脚本授权；属性编码阻止 JSON 逃逸到 HTML。
            var application = csp == null ? "<div id=\"app\"></div>"
                : "<div id=\"app\" data-scalar-config=\"" + HtmlEncoder.Default.Encode(config) + "\"></div>";
            var scripts = "<script src=\"scalar.js\"" + nonceAttribute + "></script>"
                + (csp == null ? "<script>Scalar.createApiReference('#app'," + config + ");</script>"
                    : "<script src=\"scalar-init.js\"" + nonceAttribute + "></script>");
            if (options.ScalarUI != null)
                scripts += "<script src='../../resources?name=ui-navigation.js' data-page='scalar'" + nonceAttribute + "></script>";
            var knifeLink = options.Knife4jUI == null ? "" : " · <a href='../knife4j/index.html'>Knife4j</a>";
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" + nonceMeta + "<title>" +
                HtmlEncoder.Default.Encode(options.ProjectName) + "</title>" + (logout.Length > 0 ? AuthorizationHelp.Stylesheet : "") +
                "<link rel=\"stylesheet\" href=\"scalar-mobile.css\"></head><body><nav><a href=\"" + swaggerLink + "\">Swagger UI</a>" + knifeLink +
                (logout.Length > 0 ? AuthorizationHelp.Render("Test Request") : "") + logout +
                "</nav>" + application + scripts + "</body></html>", context.RequestAborted);
        });
        return app;
    }

    private static byte[] LoadResource(string name)
    {
        using var stream = typeof(ScalarReferenceExtensions).Assembly.GetManifestResourceStream("Bing.Swashbuckle.Scalar.Resources." + name)
            ?? throw new InvalidOperationException($"The embedded Scalar resource {name} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
