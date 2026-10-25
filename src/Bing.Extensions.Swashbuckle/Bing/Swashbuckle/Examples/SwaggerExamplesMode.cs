namespace Bing.Swashbuckle.Examples;

/// <summary>控制示例写入 OpenAPI 文档的方式。</summary>
public enum SwaggerExamplesMode
{
    /// <summary>写入多个具名示例，适用于 OpenAPI 3。</summary>
    Multiple,
    /// <summary>写入单个示例，适用于 Swagger 2。</summary>
    Single
}
