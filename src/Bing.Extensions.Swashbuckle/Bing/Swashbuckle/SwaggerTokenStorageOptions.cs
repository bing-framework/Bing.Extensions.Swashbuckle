using System.Collections.Generic;

namespace Bing.Swashbuckle;

/// <summary>Swagger UI 授权状态持久化；仅管理显式指定的方案。</summary>
public sealed class SwaggerTokenStorageOptions
{
    /// <summary>对应 AddSecurityDefinition 的名称集合。</summary>
    public IList<string> SecurityDefinitions { get; } = new List<string>();
    /// <summary>存储方式，默认仅当前浏览器会话。</summary>
    public WebCacheType CacheType { get; set; } = WebCacheType.Session;
    /// <summary>显式允许同一 UI 中的文档共享兼容方案的凭据；默认按文档隔离。</summary>
    public bool ShareBetweenDocuments { get; set; }
}
