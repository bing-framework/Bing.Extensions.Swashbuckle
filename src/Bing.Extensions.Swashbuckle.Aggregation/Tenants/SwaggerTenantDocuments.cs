using Microsoft.AspNetCore.Http;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>仅由宿主从已验证身份生成的缓存分区，不接受客户端参数直接构造。</summary>
public sealed record SwaggerTenantContext
{
    public SwaggerTenantContext(string tenantId, string accessPartition, string authorizationVersion, string configurationVersion)
    {
        TenantId = Validate(tenantId); AccessPartition = Validate(accessPartition);
        AuthorizationVersion = Validate(authorizationVersion); ConfigurationVersion = Validate(configurationVersion);
    }
    public string TenantId { get; }
    /// <summary>等价可见权限集合的稳定标识；不同角色/用户权限不能共用该值。</summary>
    public string AccessPartition { get; }
    public string AuthorizationVersion { get; }
    public string ConfigurationVersion { get; }
    private static string Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256 || value.Any(char.IsControl))
            throw new ArgumentException("Tenant partition values must be non-empty, at most 256 characters, without controls.");
        return value;
    }
}

public interface ISwaggerTenantContextResolver
{
    /// <summary>在端点认证/授权后执行。无有效租户或已撤销访问时返回 null；不得信任原始请求头/查询租户。</summary>
    ValueTask<SwaggerTenantContext?> ResolveAsync(HttpContext context, CancellationToken cancellationToken);
}

public interface ISwaggerTenantDocumentSource
{
    /// <summary>在独立异步 DI scope 内生成该权限分区的完整文档；源必须实现字段/路径权限过滤。</summary>
    Task<byte[]> BuildAsync(SwaggerTenantContext tenant, string documentName, CancellationToken cancellationToken);
}

public sealed class SwaggerTenantDocumentOptions
{
    /// <summary>固定文档名白名单，不从请求接受 URL。</summary>
    public ISet<string> DocumentNames { get; } = new HashSet<string>(StringComparer.Ordinal);
    public int MaximumEntries { get; set; } = 128;
    public long MaximumTotalBytes { get; set; } = 32 * 1024 * 1024;
    public int MaximumDocumentBytes { get; set; } = 4 * 1024 * 1024;
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan BuildTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public int MaximumConcurrentBuilds { get; set; } = 4;
}

public enum SwaggerTenantDocumentFailure { UnknownDocument, TooLarge, InvalidDocument, RevokedDuringBuild, Timeout, SourceFailed }

public sealed class SwaggerTenantDocumentException : Exception
{
    internal SwaggerTenantDocumentException(SwaggerTenantDocumentFailure failure, Exception? inner = null)
        : base($"Tenant document unavailable: {failure}.", inner) { Failure = failure; }
    public SwaggerTenantDocumentFailure Failure { get; }
}

internal sealed class TenantConfiguration
{
    internal HashSet<string> Names { get; }
    internal int MaximumEntries { get; }
    internal long MaximumTotalBytes { get; }
    internal int MaximumDocumentBytes { get; }
    internal TimeSpan Lifetime { get; }
    internal TimeSpan BuildTimeout { get; }
    internal int MaximumConcurrentBuilds { get; }
    internal TenantConfiguration(SwaggerTenantDocumentOptions options)
    {
        if (options.DocumentNames.Count == 0 || options.DocumentNames.Any(name => string.IsNullOrEmpty(name) || name.Length > 64 ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))))
            throw new ArgumentException("Specify fixed document names using 1-64 ASCII letters, digits, dots, underscores or hyphens.");
        if (options.MaximumEntries <= 0 || options.MaximumConcurrentBuilds <= 0 || options.MaximumDocumentBytes <= 0 || options.MaximumTotalBytes < options.MaximumDocumentBytes ||
            options.Lifetime <= TimeSpan.Zero || options.Lifetime > TimeSpan.FromDays(365) ||
            options.BuildTimeout <= TimeSpan.Zero || options.BuildTimeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentException("Tenant document cache requires positive, finite capacity, lifetime and timeout budgets.");
        Names = new HashSet<string>(options.DocumentNames, StringComparer.Ordinal);
        MaximumEntries = options.MaximumEntries; MaximumTotalBytes = options.MaximumTotalBytes;
        MaximumDocumentBytes = options.MaximumDocumentBytes; Lifetime = options.Lifetime; BuildTimeout = options.BuildTimeout;
        MaximumConcurrentBuilds = options.MaximumConcurrentBuilds;
    }
}
