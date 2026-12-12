using System.Linq;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Bing.Swashbuckle.Internals;

/// <summary>只授权库内固定模板；必须在替换任何宿主/用户数据之前调用。</summary>
internal static class SwaggerCspPage
{
    internal static string Prepare(HttpContext http, SwaggerContentSecurityPolicyOptions options,
        SwaggerContentSecurityPolicyPage page, string trustedTemplate)
    {
        if (options == null) return trustedTemplate;
        var styles = Regex.Matches(trustedTemplate, "<style>(.*?)</style>", RegexOptions.Singleline)
            .Cast<Match>().Select(match => match.Groups[1].Value);
        // Swashbuckle 7.3.2 自带 Swagger UI 的 SVG 标志创建固定 style，无法传入 nonce。
        // 只授权已审计的准确文本；CDN/自定义 bundle 改变样式时须重新验证，不宽泛放行。
        if (page == SwaggerContentSecurityPolicyPage.SwaggerUi)
            styles = styles.Concat(new[] { ".logo_small_svg__cls-2{fill:#fff}.logo_small_svg__cls-3{fill:#85ea2d}" });
        var context = options.Apply(http, page, inlineStyles: styles);
        var attribute = context.Nonce == null ? "" : " nonce=\"" + HtmlEncoder.Default.Encode(context.Nonce) + "\"";
        return trustedTemplate.Replace("<style>", "<style" + attribute + ">")
            .Replace("%(CspNonceAttribute)", attribute);
    }
}
