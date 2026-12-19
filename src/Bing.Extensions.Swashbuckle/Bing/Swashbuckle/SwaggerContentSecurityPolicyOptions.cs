using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Bing.Swashbuckle;

/// <summary>受控内联内容的 CSP 授权方式。</summary>
public enum SwaggerContentSecurityPolicyMode
{
    /// <summary>每次 HTML 响应使用独立的随机 nonce。</summary>
    Nonce,
    /// <summary>对本响应的固定内联内容计算 SHA-256。</summary>
    Hash
}

/// <summary>生成策略的文档页面类型。</summary>
public enum SwaggerContentSecurityPolicyPage
{
    /// <summary>Swagger UI。</summary>
    SwaggerUi,
    /// <summary>文档登录。</summary>
    Login,
    /// <summary>文档退出确认。</summary>
    Logout,
    /// <summary>OAuth2 回调。</summary>
    OAuth2Redirect,
    /// <summary>Scalar API Reference。</summary>
    Scalar,
    /// <summary>Knife4j API 文档。</summary>
    Knife4j
}

/// <summary>单次 HTML 响应的 CSP 上下文；哈希值不包含 CSP 的单引号。</summary>
public sealed class SwaggerContentSecurityPolicyContext
{
    internal SwaggerContentSecurityPolicyContext(HttpContext httpContext, SwaggerContentSecurityPolicyPage page,
        string nonce, IEnumerable<string> scripts, IEnumerable<string> styles)
    {
        HttpContext = httpContext;
        Page = page;
        Nonce = nonce;
        ScriptHashes = Array.AsReadOnly((scripts ?? Array.Empty<string>()).Select(Hash).Distinct().ToArray());
        StyleHashes = Array.AsReadOnly((styles ?? Array.Empty<string>()).Select(Hash).Distinct().ToArray());
    }

    /// <summary>当前请求，可用于宿主选择可信外部源。</summary>
    public HttpContext HttpContext { get; }
    /// <summary>当前文档页面类型。</summary>
    public SwaggerContentSecurityPolicyPage Page { get; }
    /// <summary>本次响应的 nonce；Hash 模式为 null。</summary>
    public string Nonce { get; }
    /// <summary>本次响应受控内联脚本的 SHA-256 源表达式。</summary>
    public IReadOnlyList<string> ScriptHashes { get; }
    /// <summary>本次响应受控内联样式的 SHA-256 源表达式。</summary>
    public IReadOnlyList<string> StyleHashes { get; }
    /// <summary>可直接拼入 script-src 的 nonce 及已知内容 hash 源表达式。</summary>
    public string ScriptSources => Sources(ScriptHashes);
    /// <summary>可直接拼入 style-src 的 nonce 及已知内容 hash 源表达式。</summary>
    public string StyleSources => Sources(StyleHashes);

    /// <summary>默认同源策略；Scalar 的第三方动态样式例外须由宿主显式提供。</summary>
    public string DefaultPolicy => "default-src 'none'; script-src 'self' " + ScriptSources
        + "; script-src-attr 'none'; style-src 'self' " + StyleSources
        + "; style-src-attr 'none'; img-src 'self' data:; font-src 'self'; connect-src 'self';"
        + " object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    private string Sources(IEnumerable<string> hashes) => string.Join(" ",
        (Nonce == null ? Array.Empty<string>() : new[] { "'nonce-" + Nonce + "'" })
        .Concat(hashes.Select(value => "'" + value + "'")));

    private static string Hash(string content)
    {
        // HTML 解析会把 CRLF/CR 归一为 LF；哈希必须匹配浏览器实际看到的文本。
        using var sha = SHA256.Create();
        return "sha256-" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(
            (content ?? throw new ArgumentNullException(nameof(content))).Replace("\r\n", "\n").Replace("\r", "\n"))));
    }
}

/// <summary>显式启用受控 CSP 页面。默认采用随机 nonce 及仅允许同源的策略。</summary>
public sealed class SwaggerContentSecurityPolicyOptions
{
    /// <summary>受控内联内容授权方式，默认为 Nonce。</summary>
    public SwaggerContentSecurityPolicyMode Mode { get; set; } = SwaggerContentSecurityPolicyMode.Nonce;
    /// <summary>宿主策略工厂；为空时使用上下文 DefaultPolicy。不得从用户输入拼接允许源。</summary>
    public Func<SwaggerContentSecurityPolicyContext, string> PolicyFactory { get; set; }
    /// <summary>可选的宿主 nonce 工厂，必须为每次响应返回至少 128 位随机 Base64 值。</summary>
    public Func<HttpContext, string> NonceFactory { get; set; }

    /// <summary>
    /// 为一个受控 HTML 响应生成策略并设置 no-store。仅将可信模板的内联内容传入此方法，
    /// 不得把用户数据或任意 DOM 内容作为待授权代码。已有宿主 CSP 作为额外限制保留。
    /// </summary>
    public SwaggerContentSecurityPolicyContext Apply(HttpContext httpContext, SwaggerContentSecurityPolicyPage page,
        IEnumerable<string> inlineScripts = null, IEnumerable<string> inlineStyles = null)
    {
        if (httpContext == null) throw new ArgumentNullException(nameof(httpContext));
        if (Mode != SwaggerContentSecurityPolicyMode.Nonce && Mode != SwaggerContentSecurityPolicyMode.Hash)
            throw new InvalidOperationException("Unsupported Swagger CSP mode.");
        string nonce = null;
        if (Mode == SwaggerContentSecurityPolicyMode.Nonce)
        {
            if (NonceFactory != null) nonce = NonceFactory(httpContext);
            else
            {
                var bytes = new byte[32];
                using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
                nonce = Convert.ToBase64String(bytes);
            }
            if (nonce == null || nonce.Length < 22 || nonce.Length > 256
                || !Regex.IsMatch(nonce, "\\A[A-Za-z0-9+/_-]+={0,2}\\z"))
                throw new InvalidOperationException("Swagger CSP nonce must be a Base64 value with at least 128 bits of randomness.");
        }
        var context = new SwaggerContentSecurityPolicyContext(httpContext, page, nonce, inlineScripts, inlineStyles);
        var policy = PolicyFactory == null ? context.DefaultPolicy : PolicyFactory(context);
        if (string.IsNullOrWhiteSpace(policy) || policy.Any(character => char.IsControl(character) || character > 126))
            throw new InvalidOperationException("Swagger CSP policy must be a non-empty ASCII header without control characters.");
        httpContext.Response.Headers.Append("Content-Security-Policy", policy);
        httpContext.Response.Headers["Cache-Control"] = "no-store";
        httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return context;
    }
}
