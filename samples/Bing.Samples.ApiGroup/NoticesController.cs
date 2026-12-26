using Bing.Samples.Common;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Annotations;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Samples.ApiGroup;

/// <summary>演示 XML、注解与多态响应。</summary>
[ApiController]
[SwaggerApiGroup(ApiGroupSample.Demo)]
[Route("api/notices")]
public class NoticesController : ControllerBase
{
    /// <summary>读取通知</summary>
    /// <remarks>返回指定渠道的通知。</remarks>
    /// <param name="kind">渠道，取 email 或 sms。</param>
    /// <returns>对应渠道的通知，渠道未知时返回 404。</returns>
    [HttpGet("{kind}")]
    [SwaggerOperation(Summary = "按类型读取通知", OperationId = "GetNotice")]
    [SwaggerResponse(200, "通知详情", typeof(Notice))]
    [SwaggerResponse(404, "未知渠道")]
    public ActionResult<Notice> Get(string kind) => kind switch
    {
        "email" => new EmailNotice(),
        "sms" => new SmsNotice(),
        _ => NotFound()
    };
}

/// <summary>两个渠道共用的响应字段。</summary>
public abstract class Notice
{
    /// <summary>通知的标识。</summary>
    [SwaggerSchema("通知编号")]
    public int Id => 1;

    /// <summary>与文档判别映射一致的渠道名。</summary>
    public abstract string Kind { get; }
}

/// <summary>邮件通知。</summary>
public sealed class EmailNotice : Notice
{
    /// <inheritdoc/>
    public override string Kind => "email";
    /// <summary>邮件主题。</summary>
    public string Subject => "欢迎";
}

/// <summary>短信通知。</summary>
public sealed class SmsNotice : Notice
{
    /// <inheritdoc/>
    public override string Kind => "sms";
    /// <summary>示例接收号码。</summary>
    public string Number => "10001";
}

/// <summary>允许 allOf 两侧共享字段，并使每条通知只匹配一个渠道。</summary>
internal sealed class NoticeSchemaFilter : ISchemaFilter
{
    /// <inheritdoc/>
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        // oneOf 外层只有引用，字段约束应用于具体组件。
        if (!typeof(Notice).IsAssignableFrom(context.Type) ||
            !schema.Properties.TryGetValue(nameof(Notice.Kind), out var kind)) return;
        schema.AdditionalPropertiesAllowed = true;
        kind.Nullable = false;
        if (context.Type == typeof(EmailNotice)) kind.Enum.Add(new OpenApiString("email"));
        if (context.Type == typeof(SmsNotice)) kind.Enum.Add(new OpenApiString("sms"));
    }
}
