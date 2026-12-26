using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bing.Swashbuckle.Attributes;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Operations;

/// <summary>
/// 添加文件参数 操作过滤器。支持<see cref="SwaggerUploadAttribute"/>特性
/// </summary>
public class FileParameterOperationFilter : IOperationFilter
{
    /// <summary>
    /// 重写操作处理
    /// </summary>
    /// <param name="operation">当前操作</param>
    /// <param name="context">操作过滤器上下文</param>
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (!context.ApiDescription.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
            !context.ApiDescription.HttpMethod.Equals("PUT", StringComparison.OrdinalIgnoreCase) &&
            !context.ApiDescription.HttpMethod.Equals("PATCH", StringComparison.OrdinalIgnoreCase))
            return;
        UploadByAttribute(operation, context);
    }

    /// <summary>
    /// 通过特性进行上传
    /// </summary>
    /// <param name="operation">当前操作</param>
    /// <param name="context">操作过滤器上下文</param>
    private void UploadByAttribute(OpenApiOperation operation, OperationFilterContext context)
    {
        var swaggerUpload = context.GetControllerAndActionAttributes<SwaggerUploadAttribute>().FirstOrDefault();
        if (swaggerUpload == null)
            return;
        var requestBody = operation.RequestBody ?? new OpenApiRequestBody();
        if (swaggerUpload.ClearOtherParameters)
            operation.Parameters = operation.Parameters.Where(parameter => parameter.In == ParameterLocation.Path).ToList();
        requestBody.Content ??= new Dictionary<string, OpenApiMediaType>();
        if (!requestBody.Content.TryGetValue("multipart/form-data", out var uploadFileMediaType))
            requestBody.Content["multipart/form-data"] = uploadFileMediaType = new OpenApiMediaType();
        if (uploadFileMediaType.Schema == null)
            uploadFileMediaType.Schema = new OpenApiSchema();
        var schema = uploadFileMediaType.Schema;
        if (schema.Reference?.Id != null && context.SchemaRepository.Schemas.TryGetValue(schema.Reference.Id, out var referencedSchema))
        {
            // 端点 Accepts<T> 通常引用共享 DTO；只在当前表单中添加文件字段。
            schema = new OpenApiSchema(referencedSchema) { Reference = null };
            uploadFileMediaType.Schema = schema;
        }
        schema.Type = "object";

        var properties = new Dictionary<string, OpenApiSchema>(StringComparer.Ordinal);
        if (schema.Properties != null)
        {
            foreach (var property in schema.Properties)
                properties[property.Key] = property.Value;
        }
        properties[swaggerUpload.FieldName] = new OpenApiSchema()
        {
            Description = swaggerUpload.Description,
            Type = "string",
            Format = "binary"
        };
        schema.Properties = properties;

        var requiredFields = new HashSet<string>(schema.Required ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        requiredFields.Remove(swaggerUpload.FieldName);
        if (swaggerUpload.Required)
            requiredFields.Add(swaggerUpload.FieldName);
        schema.Required = requiredFields;
        operation.RequestBody = requestBody;
    }
}
