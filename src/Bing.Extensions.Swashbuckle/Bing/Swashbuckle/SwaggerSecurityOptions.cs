using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>配置文档安全声明，不修改宿主运行时授权。</summary>
public sealed class SwaggerSecurityOptions
{
    /// <summary>默认文档方案；未设置时仅自动选择唯一方案。</summary>
    public string DefaultSecurityScheme { get; set; }
    /// <summary>补充尚未声明的 401/403 响应。</summary>
    public bool IncludeUnauthorizedAndForbiddenResponses { get; set; } = true;
    /// <summary>宿主认证方案名到 OpenAPI 方案名的映射。</summary>
    public IDictionary<string, string> AuthenticationSchemeMappings { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>Policy → 文档方案 → scopes；未配置的 Policy 不产生 scopes。</summary>
    public IDictionary<string, IDictionary<string, string[]>> PolicyScopes { get; } = new Dictionary<string, IDictionary<string, string[]>>(StringComparer.Ordinal);
    /// <summary>列表项之间为 OR，同一项中的方案为 AND；返回 null 使用默认映射。</summary>
    public Func<OperationFilterContext, IReadOnlyList<IAuthorizeData>, IEnumerable<OpenApiSecurityRequirement>> RequirementsSelector { get; set; }
    /// <summary>显式配置 Policy 在指定 OAuth/OIDC 方案下的 scopes。</summary>
    public void MapPolicyScopes(string policy, string securityScheme, params string[] scopes)
    {
        if (string.IsNullOrWhiteSpace(policy) || string.IsNullOrWhiteSpace(securityScheme)) throw new ArgumentException("Policy and security scheme must be specified.");
        if (!PolicyScopes.TryGetValue(policy, out var mappings)) PolicyScopes.Add(policy, mappings = new Dictionary<string, string[]>(StringComparer.Ordinal));
        mappings[securityScheme] = scopes ?? Array.Empty<string>();
    }
}
