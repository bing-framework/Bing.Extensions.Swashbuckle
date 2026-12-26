using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle.Internals;

/// <summary>在在线和离线文档序列化前统一转换 Swagger 2 能表达的认证方案。</summary>
internal static class Swagger2Security
{
    /// <summary>仅修改当前输出副本，无法等价表达的方案由宿主显式选择。</summary>
    internal static void Apply(OpenApiDocument document, string documentName, ILogger logger)
    {
        if (document.Components?.SecuritySchemes == null) return;
        // 未开启缓存时，生成器可能直接引用宿主注册的方案。只在输出副本上改写 HTTP 方案。
        var schemes = new Dictionary<string, OpenApiSecurityScheme>(document.Components.SecuritySchemes);
        foreach (var entry in document.Components.SecuritySchemes)
        {
            var scheme = entry.Value;
            if (scheme.Type == SecuritySchemeType.Http)
                schemes[entry.Key] = scheme = new OpenApiSecurityScheme(scheme);
            if (scheme.Type == SecuritySchemeType.Http && string.Equals(scheme.Scheme, "bearer", StringComparison.OrdinalIgnoreCase))
            {
                // Swagger 2 没有 HTTP Bearer 类型。保持实际 Header 语义，完整前缀由调用者提供。
                scheme.Type = SecuritySchemeType.ApiKey;
                scheme.In = ParameterLocation.Header;
                scheme.Name = "Authorization";
                scheme.Description = (scheme.Description == null ? "" : scheme.Description + "\n") + "Enter the complete Authorization header value: Bearer <token>.";
                scheme.Scheme = null;
                scheme.BearerFormat = null;
                logger.LogWarning("Swagger 2 maps Bearer scheme {Scheme} in {Document} to an Authorization header API key; include the Bearer prefix.", entry.Key, documentName);
                continue;
            }
            var supported = scheme.Type == SecuritySchemeType.ApiKey && (scheme.In == ParameterLocation.Header || scheme.In == ParameterLocation.Query)
                || scheme.Type == SecuritySchemeType.Http && string.Equals(scheme.Scheme, "basic", StringComparison.OrdinalIgnoreCase);
            if (scheme.Type == SecuritySchemeType.Http && supported) scheme.Scheme = "basic";
            if (scheme.Type == SecuritySchemeType.OAuth2 && scheme.Flows != null)
                supported = new[] { scheme.Flows.Implicit, scheme.Flows.Password, scheme.Flows.ClientCredentials, scheme.Flows.AuthorizationCode }.Count(flow => flow != null) == 1;
            if (!supported)
                throw new InvalidOperationException($"Swagger 2 cannot represent security scheme '{entry.Key}' in document '{documentName}'. Select a compatible scheme/flow in PreSerializeFilters (HTTP) or TransformDocument (export), or use OpenAPI 3.");
        }
        document.Components.SecuritySchemes = schemes;
    }
}
