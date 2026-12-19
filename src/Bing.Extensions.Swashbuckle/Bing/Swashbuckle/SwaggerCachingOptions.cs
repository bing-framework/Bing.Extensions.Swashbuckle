using System;

namespace Bing.Swashbuckle;

/// <summary>文档快照恢复策略；对象图模式为显式选择的性能候选，默认继续使用 JSON 恢复。</summary>
public enum SwaggerCacheRestorationMode
{
    /// <summary>每次从精确 JSON 快照恢复独立文档。</summary>
    Json = 0,
    /// <summary>首次解析后保存私有模型，每次深复制；遇到未知节点回退 JSON，不共享可变实例。</summary>
    ObjectGraph = 1
}

/// <summary>应用内文档快照的保留策略。</summary>
public class SwaggerCachingOptions
{
    /// <summary>最多保留的已完成快照数，默认 256；正在生成的请求不被容量淘汰。</summary>
    public int Capacity { get; set; } = 256;

    /// <summary>快照生成成功后的绝对有效期，默认三十分钟，访问不续期。</summary>
    public TimeSpan EntryLifetime { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>恢复策略。对象图候选需要按宿主文档测量时间和常驻内存后显式启用。</summary>
    public SwaggerCacheRestorationMode RestorationMode { get; set; } = SwaggerCacheRestorationMode.Json;

#if NET6_0_OR_GREATER
    /// <summary>启用 Bing.Swashbuckle.Cache 指标。默认关闭，不记录文档名、主机或租户。</summary>
    public bool EnableMetrics { get; set; }
#endif
}
