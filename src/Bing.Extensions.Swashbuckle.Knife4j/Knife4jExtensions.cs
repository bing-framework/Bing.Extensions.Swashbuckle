using System.IO.Compression;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Bing.Swashbuckle.Knife4j;

/// <summary>在 Swagger UI 旁提供本地 Knife4j 文档。</summary>
public static class Knife4jExtensions
{
    /// <summary>用于宿主 PolicyFactory 的 Knife4j OpenAPI 3 UI 4.5.0 策略，其他页面保留默认策略。</summary>
    public static string CreateKnife4jPolicy(SwaggerContentSecurityPolicyContext context)
    {
        if (context.Page != SwaggerContentSecurityPolicyPage.Knife4j) return context.DefaultPolicy;

        // 固定版本的组件和编辑器会插入样式表及布局属性。两类摘要分开限定，不从请求或运行时 DOM 生成。
        const string sheets =
            "'sha256-F7mkvbJTwqc33GcL7mev+qfhVmJ9akZNlMnRdJTmvjI=' " +
            "'sha256-Dn0vMZLidJplZ4cSlBMg/F5aa7Vol9dBMHzBF4fGEtk=' " +
            "'sha256-sA0hymKbXmMTpnYi15KmDw4u6uRdLXqHyoYIaORFtjU=' " +
            "'sha256-YA64qlAc7heL2CwxnFePvmmH25HYkgRNoaUbFvJreYU=' " +
            "'sha256-dsE97wyWMDiGj066s4rJU0RCHIG6ejdfD8Y0MpdFFRo=' " +
            "'sha256-U8ce47/ssm/5oB8QrOPQ7wBLOhXZsKDYG41qb80aqhE=' " +
            "'sha256-JNo0YQ+MN3bGIjZGN5xfKrUihDj/V4oQQe+uAmbMCEw=' " +
            "'sha256-47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU='";
        const string attributes =
            "'sha256-8p/TFRUxZTMeygAc8cx6CvK/u4XmGgcHqkhJaVOv9+w=' " +
            "'sha256-hR0mpY0iKbVY22yKXlgie1XjIdFBa2fScRKTrlAtguk=' " +
            "'sha256-leQFPfpq528Qok4xMn0IeV4Mhd30i2rZGVIHltzpXO4=' " +
            "'sha256-ykrWml54IDwpjo7y6YMNruC7KKYDeAars7eeLTTibdo=' " +
            "'sha256-30XiThU1lBU5KeuI2BmGzZSRSOHRtL5U35yDbjXucyo=' " +
            "'sha256-BPKqFHNmk0PyJ6qGrW7eCuKkXO7JFbWUFIoBBjI6I7U=' " +
            "'sha256-Hboa9qTPZaV553yF/qkZN0oGIcRwYPAc/rZjqge2eZs=' " +
            "'sha256-mO14ihAGqJ74VhnGnyoXkxwPmJJajlEWuNUFeKzA16M=' " +
            "'sha256-o6dFEgdz9hx4To5ynLqSzYxgtyIx554cgacKx8DtKN0=' " +
            "'sha256-PQHlQctkr8YkJxFpv1qTOgOUMsyqoywS1LQdgGTi6X8=' " +
            "'sha256-RP8P1W7X4jJHFckJSyTe73IGxaZoW+sfHZ19U3bRh80=' " +
            // 4.5.0 编辑器展示多行对象响应时使用的两种布局。
            "'sha256-6hPRPlPGTqJGzMsVHNfmLdhzV1xT+szFK0OU2HYVgok=' " +
            "'sha256-RPHBa4qBCu+SmKWcg3lVEyltWp8rp016vlDbgK2KDbg=' " +
            // 4.5.0 调试页编辑嵌套 JSON 请求体时的布局属性。
            "'sha256-cTDEUx08egHA+MlVFmll3W5ycU6RQ3lXxDBGNRl5FR4=' " +
            "'sha256-hxOPuZHgcmZDQOmT89auzgQWfLoF6X2R5+99TO3ER5k=' " +
            "'sha256-jVIx6ZQRjJvPuGzFypvtFq+s9P+Ylj3c++GPMUM2pzY=' " +
            "'sha256-NDGl12Nn80emZiqVcsvulexs57QvX0rfEqyaOOWTrEA=' " +
            "'sha256-CaEk578k+Xmsh0qF+A0p+5wqr206vrZenUNkuoNW90w=' " +
            // 深色系统偏好下复现的 4.5.0 调试页布局属性。
            "'sha256-2dgqFcMjhKqHoYDvSA/vV5We+S0o4nvpWXR5p8aZkYQ=' " +
            "'sha256-qoPM0+i/X11zk8lpIYxaCjxLSZWBCMBBJvJ8zde6Ml8=' " +
            "'sha256-SwPGanxIpSof3snLnnIz0TGh1MQ83fOLC9uuckofiz4='";
        return context.DefaultPolicy
            .Replace("style-src 'self'", "style-src 'self' " + sheets)
            .Replace("style-src-attr 'none'", "style-src-attr 'unsafe-hashes' " + attributes)
            .Replace("font-src 'self'", "font-src 'self' data:; worker-src blob:");
    }

    /// <summary>安装 Swagger 管线并使用宿主提供的 Knife4j OpenAPI 3 UI 资源包。</summary>
    public static IApplicationBuilder UseSwaggerExWithKnife4j(this IApplicationBuilder app, string jarFile,
        string documentPath = "/swagger/v1/swagger.json")
    {
        if (string.IsNullOrWhiteSpace(documentPath) || !documentPath.StartsWith('/') ||
            documentPath.StartsWith("//", StringComparison.Ordinal) || documentPath.IndexOfAny(['\\', '?', '#', '%']) >= 0 ||
            documentPath.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ||
            documentPath.Split('/').Any(segment => segment is "." or ".."))
            throw new ArgumentException("Expected an application-local document path without PathBase.", nameof(documentPath));
        return UseKnife4j(app, jarFile, documentPath);
    }

    /// <summary>安装 Swagger 管线，让 Knife4j 使用 Swagger UI 最终配置的本地文档分组。</summary>
    public static IApplicationBuilder UseSwaggerExWithKnife4jGroups(this IApplicationBuilder app, string jarFile)
        => UseKnife4j(app, jarFile, null);

    private static IApplicationBuilder UseKnife4j(IApplicationBuilder app, string jarFile, string? documentPath)
    {
        var (page, assets) = LoadBundle(jarFile);
        var options = app.ApplicationServices.GetRequiredService<SwaggerExOptions>();
        var configure = options.UseSwaggerUIAction;
        SwaggerUIOptions uiOptions = null!;
        options.UseSwaggerUIAction = ui =>
        {
            configure?.Invoke(ui);
            // 核心稍后补齐自动生成的端点，读取最终配置才能保留分组顺序。
            uiOptions = ui;
        };
        // 先运行核心管线，使整个资源目录沿用文档登录和宿主授权。
        app.UseSwaggerEx();
        return app.Use(async (context, next) =>
        {
            var request = context.Request;
            var prefix = uiOptions.RoutePrefix.Length == 0 ? "" : "/" + uiOptions.RoutePrefix;
            var route = prefix + "/resources/knife4j";
            if (!request.Path.StartsWithSegments(route, out var remaining))
            {
                await next();
                return;
            }

            var response = context.Response;
            response.Headers.CacheControl = "no-store";
            response.Headers.XContentTypeOptions = "nosniff";
            if (!HttpMethods.IsGet(request.Method))
            {
                response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                response.Headers.Allow = "GET";
                return;
            }
            var settings = context.RequestServices.GetRequiredService<SwaggerExOptions>();
            switch (remaining.Value)
            {
                case "":
                case "/":
                case "/doc.html":
                    // 4.5.0 会把 doc.html 的父目录追加到业务接口地址。
                    response.Redirect(request.PathBase + route + "/index.html");
                    break;
                case "/v3/api-docs/swagger-config":
                    var contextPath = request.PathBase.ToString();
                    var documents = documentPath == null
                        ? LocalDocuments(uiOptions, prefix)
                        : new[] { (Name: settings.ProjectName, Path: documentPath) };
                    var urls = documents.Select(doc => new { name = doc.Name, url = contextPath + doc.Path, contextPath });
                    await response.WriteAsJsonAsync(new { urls });
                    break;
                case "/index.html":
                    response.ContentType = "text/html; charset=utf-8";
                    await response.WriteAsync(Render(context, settings, page, prefix), context.RequestAborted);
                    break;
                case "/authorization-help.css":
                    response.ContentType = "text/css; charset=utf-8";
                    await response.Body.WriteAsync(AuthorizationHelp.Css, context.RequestAborted);
                    break;
                default:
                    if (!assets.TryGetValue(remaining.Value!, out var asset))
                    {
                        response.StatusCode = StatusCodes.Status404NotFound;
                        return;
                    }
                    response.ContentType = asset.Type;
                    await response.Body.WriteAsync(asset.Bytes, context.RequestAborted);
                    break;
            }
        });
    }

    private static IEnumerable<(string Name, string Path)> LocalDocuments(SwaggerUIOptions ui, string prefix)
    {
        // 相对地址按 Swagger UI 入口解析，PathBase 由当前请求统一添加。
        var root = new Uri("https://localhost" + prefix + "/");
        foreach (var endpoint in ui.ConfigObject.Urls)
        {
            var url = endpoint.Url;
            if (string.IsNullOrWhiteSpace(url) || url.StartsWith("//", StringComparison.Ordinal) ||
                url.IndexOfAny(['\\', '?', '#']) >= 0 || !Uri.TryCreate(url, UriKind.Relative, out var relative))
                continue;
            yield return (endpoint.Name, new Uri(root, relative).AbsolutePath);
        }
    }

    private static string Render(HttpContext context, SwaggerExOptions options, string page, string prefix)
    {
        var encoder = HtmlEncoder.Default;
        var ui = encoder.Encode(context.Request.PathBase + prefix);
        var logout = options.SwaggerAuthorizations?.Any() == true && !options.Authorization.UseHostAuthorization
            ? $" data-logout=\"{ui}/logout\"" : "";
        var host = "<link rel=\"stylesheet\" href=\"knife4j-host.css\">" +
            $"<script defer src=\"knife4j-host.js\" data-swagger-ui=\"{ui}/index.html\"{logout}></script>";
        if (logout.Length > 0)
            host += AuthorizationHelp.Stylesheet + "<template id=\"authorization-help\">" + AuthorizationHelp.Render("调试") + "</template>";
        var html = page.Replace("<html lang=en>", "<html lang=zh-CN>")
            .Replace("<title></title>", $"<title>{encoder.Encode(options.ProjectName)}</title>")
            .Replace("</head>", host + "</head>");
        var policy = options.ContentSecurityPolicy?.Apply(context, SwaggerContentSecurityPolicyPage.Knife4j);
        return policy?.Nonce is { } nonce
            ? html.Replace("<script ", $"<script nonce=\"{encoder.Encode(nonce)}\" ")
            : html;
    }

    private record Asset(string Type, byte[] Bytes);

    private static (string Page, Dictionary<string, Asset> Assets) LoadBundle(string jarFile)
    {
        const string root = "META-INF/resources/";
        using var archive = ZipFile.OpenRead(jarFile);
        var entry = archive.GetEntry(root + "doc.html") ?? throw new InvalidDataException("Knife4j doc.html is missing.");
        using var reader = new StreamReader(entry.Open());
        var page = reader.ReadToEnd();
        var assets = new Dictionary<string, Asset>(StringComparer.Ordinal);
        var types = new FileExtensionContentTypeProvider();
        void Add(string path, Stream stream)
        {
            using (stream)
            using (var buffer = new MemoryStream())
            {
                if (!types.TryGetContentType(path, out var type)) return;
                stream.CopyTo(buffer);
                assets.Add("/" + path, new Asset(type, buffer.ToArray()));
            }
        }

        foreach (var file in archive.Entries)
        {
            if (!file.FullName.StartsWith(root, StringComparison.Ordinal)) continue;
            var path = file.FullName[root.Length..];
            if ((path.StartsWith("webjars/", StringComparison.Ordinal) || path.StartsWith("img/icons/", StringComparison.Ordinal))
                && Path.GetExtension(path) is ".js" or ".css" or ".png" or ".svg" or ".gif" or ".eot" or ".ttf" or ".woff" or ".woff2")
                Add(path, file.Open());
        }
        var assembly = typeof(Knife4jExtensions).Assembly;
        foreach (var name in new[] { "knife4j-host.js", "knife4j-host.css" })
            Add(name, assembly.GetManifestResourceStream("Knife4j." + name)!);
        return (page, assets);
    }
}
