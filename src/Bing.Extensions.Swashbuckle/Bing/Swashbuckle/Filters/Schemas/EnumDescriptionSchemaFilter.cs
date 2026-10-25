using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Schemas;

/// <summary>
/// 枚举描述 过滤器。支持Body参数内容
/// </summary>
internal class EnumDescriptionSchemaFilter : EnumHandleBase, ISchemaFilter
{
    public EnumDescriptionSchemaFilter(SwaggerExOptions options = null) : base(options) { }

    /// <summary>
    /// 重写操作处理
    /// </summary>
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
        if (!type.IsEnum)
            return;
        schema.Description = FormatDescription(schema.Description, type);
    }
}