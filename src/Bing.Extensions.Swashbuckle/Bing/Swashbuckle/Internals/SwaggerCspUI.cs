using System;
using System.Collections.Generic;
using System.IO;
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
        // 提取当前依赖自身的 OAuth 脚本，保持与实际 Swagger UI 包一致，不维护分叉副本。
        using var stream = typeof(SwaggerUIOptions).Assembly.GetManifestResourceStream(
            "Swashbuckle.AspNetCore.SwaggerUI.node_modules.swagger_ui_dist.oauth2-redirect.html");
        using var reader = new StreamReader(stream ?? throw new InvalidOperationException("Swagger OAuth2 redirect resource is unavailable."));
        var oauthTemplate = reader.ReadToEnd();
        var oauthScript = Regex.Match(oauthTemplate, "<script>(.*?)</script>", RegexOptions.Singleline);
        if (!oauthScript.Success || Regex.Matches(oauthTemplate, "<script").Count != 1)
            throw new InvalidOperationException("The Swagger OAuth2 redirect template requires a CSP compatibility review.");
        oauthTemplate = oauthTemplate.Substring(0, oauthScript.Index)
            + "<script src=\"resources/csp-oauth2.js\"%(CspNonceAttribute)></script>"
            + oauthTemplate.Substring(oauthScript.Index + oauthScript.Length);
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
                await http.Response.WriteAsync(oauthScript.Groups[1].Value);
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

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value ?? "");
}
