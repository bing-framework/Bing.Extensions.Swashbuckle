using System;
using System.Collections.Generic;
using Microsoft.OpenApi.Models;

namespace Bing.Swashbuckle;

/// <summary>离线交付的文件格式，可组合选择。</summary>
[Flags]
public enum SwaggerExportFormat
{
    /// <summary>机器可读 JSON。</summary>
    Json = 1,
    /// <summary>机器可读 YAML。</summary>
    Yaml = 2,
    /// <summary>只读 Markdown。</summary>
    Markdown = 4,
    /// <summary>无外部资源的只读 HTML。</summary>
    Html = 8,
    /// <summary>全部格式。</summary>
    All = Json | Yaml | Markdown | Html
}

/// <summary>HTML 和 Markdown 的内容预设，不影响 JSON 和 YAML。</summary>
public enum SwaggerExportPreset
{
    /// <summary>保留原始操作、模型定义和完整文档附录。</summary>
    Full,
    /// <summary>保留可读的接口、示例与模型，省略原始定义和附录。</summary>
    Reading
}

/// <summary>主动导出配置；不运行 HTTP 中间件或 HTTP PreSerializeFilters。</summary>
public sealed class SwaggerExportOptions
{
    /// <summary>输出目录。生成成功后覆盖本次同名文件，不删除目录中的其他文件。</summary>
    public string OutputDirectory { get; set; }

    /// <summary>需要导出的文档名；为空时使用 SwaggerGeneratorOptions 注册的全部文档。</summary>
    public IList<string> DocumentNames { get; } = new List<string>();

    /// <summary>输出格式，默认全部。</summary>
    public SwaggerExportFormat Formats { get; set; } = SwaggerExportFormat.All;

    /// <summary>HTML 和 Markdown 的内容预设，默认导出完整版。</summary>
    public SwaggerExportPreset Preset { get; set; } = SwaggerExportPreset.Full;

    /// <summary>输出 Swagger 2；默认输出 OpenAPI 3。多示例采用既有 Single 降级规则。</summary>
    public bool SerializeAsV2 { get; set; }

    /// <summary>传给 Swagger Provider 的 Host；为空时遵循 Provider 默认行为。</summary>
    public string Host { get; set; }

    /// <summary>传给 Swagger Provider 的 BasePath。</summary>
    public string BasePath { get; set; }

    /// <summary>序列化前修改独立文档，例如明确设置离线交付的 Server；不影响 Provider 返回的共享实例。</summary>
    public Action<string, OpenApiDocument> TransformDocument { get; set; }
}
