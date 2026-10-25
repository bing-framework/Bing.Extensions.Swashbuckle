using System;

namespace Bing.Swashbuckle;

/// <summary>应用内文档快照的保留策略。</summary>
public class SwaggerCachingOptions
{
    /// <summary>最多保留的已完成快照数，默认 256；正在生成的请求不被容量淘汰。</summary>
    public int Capacity { get; set; } = 256;

    /// <summary>快照生成成功后的绝对有效期，默认三十分钟，访问不续期。</summary>
    public TimeSpan EntryLifetime { get; set; } = TimeSpan.FromMinutes(30);
}
