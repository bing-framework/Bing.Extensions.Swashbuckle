using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace Bing.Swashbuckle;

/// <summary>Swagger 页面扩展。</summary>
public static partial class SwaggerExtensions
{
    /// <summary>同步写入嵌入页面。禁止同步响应 I/O 的宿主应使用异步方法。</summary>
    public static void WriteSwaggerPage(this HttpResponse response, string page)
    {
        using var stream = OpenPage(page);
        if (stream == null) { response.StatusCode = 404; return; }
        response.ContentType = "text/html; charset=utf-8";
        stream.CopyTo(response.Body);
    }

    /// <summary>异步写入嵌入页面。登录请求应通过授权中间件获取带防伪令牌的页面。</summary>
    public static async Task WriteSwaggerPageAsync(this HttpResponse response, string page)
    {
        using var stream = OpenPage(page);
        if (stream == null) { response.StatusCode = 404; return; }
        response.ContentType = "text/html; charset=utf-8";
        await stream.CopyToAsync(response.Body);
    }

    private static Stream OpenPage(string page) => typeof(SwaggerExOptions).GetTypeInfo().Assembly
        .GetManifestResourceStream($"Bing.Swashbuckle.Resources.{page}.html");
}
