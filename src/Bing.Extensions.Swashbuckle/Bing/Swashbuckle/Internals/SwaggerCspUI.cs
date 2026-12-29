using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle.Internals;

/// <summary>严格模式使用固定页面和外部初始化文件，不经过旧模板的字符串函数求值。</summary>
internal static class SwaggerCspUI
{
    private const string OAuthResource = "Swashbuckle.AspNetCore.SwaggerUI.node_modules.swagger_ui_dist.oauth2-redirect.";
    internal static bool HasExternalOAuthScript { get; } =
        typeof(SwaggerUIOptions).Assembly.GetManifestResourceInfo(OAuthResource + "js") != null;

    internal static void Use(IApplicationBuilder app, SwaggerExOptions settings, SwaggerUIOptions ui)
    {
        var prefix = ui.RoutePrefix.Length == 0 ? "" : "/" + ui.RoutePrefix;
        var serializer = ui.JsonSerializerOptions ?? new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
#if NETCOREAPP3_1 || NETSTANDARD2_0
            IgnoreNullValues = true,
#else
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
#endif
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
        };
        var oauthScript = ReadOAuthScript();
        const string oauthTemplate = "<!doctype html><html lang=\"en-US\"><body>"
            + "<script src=\"resources/csp-oauth2.js\"%(CspNonceAttribute)></script></body></html>";
        app.Use(async (http, next) =>
        {
            var path = http.Request.Path;
            var index = path.Equals(new PathString(prefix + "/index.html"));
            var redirect = path.Equals(new PathString(prefix)) || path.Equals(new PathString(prefix + "/"));
            var oauth = path.Equals(new PathString(prefix + "/oauth2-redirect.html"));
            var oauthJs = path.Equals(new PathString(prefix + "/resources/csp-oauth2.js"));
            var legacyJs = path.Equals(new PathString(prefix + "/index.js"));
            if (!index && !redirect && !oauth && !oauthJs && !legacyJs) { await next(); return; }
            if (!HttpMethods.IsGet(http.Request.Method)) { http.Response.StatusCode = 405; return; }
            http.Response.Headers["Cache-Control"] = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (legacyJs) { http.Response.StatusCode = 404; return; }
            if (redirect) { http.Response.Redirect(http.Request.PathBase + prefix + "/index.html"); return; }
            if (oauthJs)
            {
                http.Response.ContentType = "application/javascript; charset=utf-8";
                await http.Response.WriteAsync(oauthScript);
                return;
            }
            string html;
            if (oauth)
                html = SwaggerCspPage.Prepare(http, settings.ContentSecurityPolicy, SwaggerContentSecurityPolicyPage.OAuth2Redirect, oauthTemplate);
            else
            {
                html = SwaggerCspPage.Prepare(http, settings.ContentSecurityPolicy, SwaggerContentSecurityPolicyPage.SwaggerUi,
                    await Common.LoadContentAsync("csp-index.html"));
                var data = "{\"config\":" + JsonSerializer.Serialize(ui.ConfigObject, serializer)
                    + ",\"oauth\":" + JsonSerializer.Serialize(ui.OAuthConfigObject, serializer)
                    // 字段名必须固定，不能受宿主 JSON 命名策略影响回调安全检查。
                    + ",\"interceptors\":" + JsonSerializer.Serialize(new Dictionary<string, string>
                    {
                        ["RequestInterceptorFunction"] = ui.Interceptors.RequestInterceptorFunction,
                        ["ResponseInterceptorFunction"] = ui.Interceptors.ResponseInterceptorFunction
                    }) + "}";
                var values = new Dictionary<string, string>
                {
                    ["DocumentTitle"] = Encode(ui.DocumentTitle), ["StylesPath"] = Encode(ui.StylesPath),
                    ["ScriptBundlePath"] = Encode(ui.ScriptBundlePath), ["ScriptPresetsPath"] = Encode(ui.ScriptPresetsPath),
                    ["ConfigData"] = Encode(data), ["HeadContent"] = ui.HeadContent ?? ""
                };
                // 一次替换，宿主字符串中的 %(...) 不会被当成下一轮模板标记。
                html = Regex.Replace(html, @"%\((DocumentTitle|StylesPath|ScriptBundlePath|ScriptPresetsPath|ConfigData|HeadContent)\)",
                    match => values[match.Groups[1].Value]);
            }
            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.WriteAsync(html);
        });
    }

    private static string ReadOAuthScript()
    {
        var assembly = typeof(SwaggerUIOptions).Assembly;
        // 新版将回调拆成独立 JS 并压缩嵌入，旧版仍内联在 HTML 中。
        using var script = assembly.GetManifestResourceStream(OAuthResource + "js");
        if (script != null)
        {
            var compressed = script.ReadByte() == 0x1f && script.ReadByte() == 0x8b;
            script.Position = 0;
            using var js = new StreamReader(compressed ? new GZipStream(script, CompressionMode.Decompress) : script);
            return js.ReadToEnd();
        }
        using var reader = new StreamReader(assembly.GetManifestResourceStream(OAuthResource + "html")
            ?? throw new InvalidOperationException("Swagger OAuth2 redirect resource is unavailable."));
        var html = reader.ReadToEnd();
        var match = Regex.Match(html, "<script>(.*?)</script>", RegexOptions.Singleline);
        if (!match.Success || Regex.Matches(html, "<script").Count != 1)
            throw new InvalidOperationException("The Swagger OAuth2 redirect template requires a CSP compatibility review.");
        return match.Groups[1].Value;
    }

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value ?? "");
}
