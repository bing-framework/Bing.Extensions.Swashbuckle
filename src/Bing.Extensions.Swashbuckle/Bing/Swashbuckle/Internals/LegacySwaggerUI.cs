#if NETCOREAPP3_1 || NET5_0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle.Internals;

/// <summary>
/// 为 3.1/5 使用当前框架的静态文件中间件，避开 Swashbuckle 7.3.2 的 netstandard 资产中
/// 已被运行时移除的 IHostingEnvironment 构造函数；仍使用原包的模板、资源和公开 UI 配置。
/// </summary>
internal static class LegacySwaggerUI
{
    internal static void Use(IApplicationBuilder app, SwaggerUIOptions options)
    {
        var prefix = options.RoutePrefix.Length == 0 ? "" : "/" + options.RoutePrefix;
        var assembly = typeof(SwaggerUIOptions).Assembly;
        var serializer = options.JsonSerializerOptions ?? new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
#if NET5_0
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
#else
            IgnoreNullValues = true,
#endif
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
        };
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (!HttpMethods.IsGet(context.Request.Method)) { await next(); return; }
            if (path.Equals(new PathString(prefix)) || path.Equals(new PathString(prefix + "/")))
            {
                var redirect = (path.Value ?? "").EndsWith("/", StringComparison.Ordinal) || prefix.Length == 0
                    ? "index.html" : options.RoutePrefix.Split('/').Last() + "/index.html";
                context.Response.Redirect(redirect, permanent: true);
                return;
            }
            var script = path.Equals(new PathString(prefix + "/index.js"));
            if (script || path.Equals(new PathString(prefix + "/index.html")))
            {
                using var stream = script
                    ? assembly.GetManifestResourceStream("Swashbuckle.AspNetCore.SwaggerUI.index.js")
                    : options.IndexStream();
                using var reader = new StreamReader(stream ?? throw new InvalidOperationException("Swagger UI template is unavailable."));
                var content = await reader.ReadToEndAsync();
                var arguments = new Dictionary<string, string>
                {
                    ["DocumentTitle"] = options.DocumentTitle,
                    ["HeadContent"] = options.HeadContent,
                    ["StylesPath"] = options.StylesPath,
                    ["ScriptBundlePath"] = options.ScriptBundlePath,
                    ["ScriptPresetsPath"] = options.ScriptPresetsPath,
                    ["ConfigObject"] = JsonSerializer.Serialize(options.ConfigObject, serializer),
                    ["OAuthConfigObject"] = JsonSerializer.Serialize(options.OAuthConfigObject, serializer),
                    ["Interceptors"] = JsonSerializer.Serialize(options.Interceptors, serializer)
                };
                foreach (var argument in arguments) content = content.Replace("%(" + argument.Key + ")", argument.Value);
                context.Response.ContentType = script ? "application/javascript; charset=utf-8" : "text/html; charset=utf-8";
                await context.Response.WriteAsync(content);
                return;
            }
            var urlsPath = new PathString(prefix + "/" + options.SwaggerDocumentUrlsPath);
            if (options.ExposeSwaggerDocumentUrlsRoute && (path.Equals(urlsPath) || path.Equals(urlsPath.Add(new PathString("/")))))
            {
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(options.ConfigObject.Urls, serializer));
                return;
            }
            await next();
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = prefix,
            FileProvider = new EmbeddedFileProvider(assembly, "Swashbuckle.AspNetCore.SwaggerUI.node_modules.swagger_ui_dist")
        });
    }
}
#endif
