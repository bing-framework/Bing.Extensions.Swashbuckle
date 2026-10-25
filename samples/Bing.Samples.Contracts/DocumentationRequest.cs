namespace Bing.Samples.Contracts;

/// <summary>来自独立契约程序集的文档请求。</summary>
public class DocumentationRequest
{
    /// <summary>要展示的名称；该属性说明来自 Contracts.xml。</summary>
    public string Name { get; set; } = "";
}

/// <summary>文档演示的实际 HTTP 响应。</summary>
public class DocumentationResponse
{
    /// <summary>返回的说明文本。</summary>
    public string Message { get; set; } = "";
}

/// <summary>可在实现类上使用 inheritdoc 的接口契约。</summary>
public interface IDocumentationOperations
{
    /// <summary>使用跨程序集接口注释生成操作说明。</summary>
    /// <remarks>实现类只声明 inheritdoc；DTO 的说明也由单独的 XML 文件提供。</remarks>
    /// <param name="request">需要展示的请求内容。</param>
    /// <returns>实际响应，不进行 MVC 全局包装。</returns>
    /// <response code="200">成功返回文档说明。</response>
    DocumentationResponse Describe(DocumentationRequest request);
}
