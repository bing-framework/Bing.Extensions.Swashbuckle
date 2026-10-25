using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>用于 SDK 契约和真实客户端调用的分页、可空值与错误响应。</summary>
[ApiController]
[ApiVersion("1.0")]
[SwaggerApiGroup(SampleGroup.Demo)]
[Route("api/v{version:apiVersion}/sdk")]
[Authorize(Policy = "DemoRead")]
public sealed class SdkDemoController : ControllerBase
{
    /// <summary>返回固定分页数据；可空字段使用实际 null。</summary>
    [HttpGet("items", Name = "SdkListItems")]
    [ProducesResponseType(typeof(SdkItemPage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public SdkItemPage List([FromQuery, Range(1, 100)] int page = 1, [FromQuery, Range(1, 20)] int pageSize = 2)
        => new() { Page = page, PageSize = pageSize, Total = 1, NextPage = null,
            Items = new[] { new SdkItem { Id = 1, Name = "SDK 商品", State = DemoState.Disabled, Note = null } } };

    /// <summary>返回声明的成功或结构化错误响应。</summary>
    [HttpGet("items/{id:int}", Name = "SdkGetItem")]
    [ProducesResponseType(typeof(SdkItem), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(SdkError), StatusCodes.Status404NotFound)]
    public ActionResult<SdkItem> Get(int id) => id == 1
        ? new SdkItem { Id = id, Name = "SDK 商品", State = DemoState.Ready, Note = null }
        : NotFound(new SdkError { Code = "item_not_found", Message = "商品不存在", Trace = null });
}

/// <summary>含可空属性与数值枚举的业务 DTO。</summary>
public sealed class SdkItem
{
    public int Id { get; set; }
    [Required] public string Name { get; set; } = "";
    public DemoState State { get; set; }
    public string? Note { get; set; }
}

/// <summary>固定数据的分页容器。</summary>
public sealed class SdkItemPage
{
    [Required] public IReadOnlyList<SdkItem> Items { get; set; } = Array.Empty<SdkItem>();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
    public int? NextPage { get; set; }
}

/// <summary>供生成客户端解码的错误响应。</summary>
public sealed class SdkError
{
    [Required] public string Code { get; set; } = "";
    [Required] public string Message { get; set; } = "";
    public string? Trace { get; set; }
}
