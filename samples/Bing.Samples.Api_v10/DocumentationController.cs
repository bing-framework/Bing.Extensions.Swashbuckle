using Asp.Versioning;
using Bing.Samples.Contracts;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Mvc;

/// <summary>跨程序集 XML 与接口注释演示。</summary>
[ApiController]
[ApiVersion("1.0")]
[ApiVersion("2.0")]
[SwaggerApiGroup(SampleGroup.Demo)]
[Route("api/v{version:apiVersion}/documentation")]
public class DocumentationController : ControllerBase, IDocumentationOperations
{
    /// <inheritdoc />
    [HttpPost(Name = "DocumentationDescribe")]
    public DocumentationResponse Describe(DocumentationRequest request) => new() { Message = request.Name };
}
