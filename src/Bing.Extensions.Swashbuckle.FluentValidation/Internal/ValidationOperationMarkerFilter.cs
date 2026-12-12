using System;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Interfaces;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.FluentValidation.Internal;

// 文档过滤器移除的临时对象标记；跟随 OpenApiOperation 副本，避免依赖路由大小写或 operationId 唯一性。
internal sealed class ValidationOperationMarker : IOpenApiExtension
{
    internal const string Key = "x-bing-internal-validation-operation";
    internal ValidationOperationMarker(ApiDescription api) => Api = api;
    internal ApiDescription Api { get; }
    public void Write(IOpenApiWriter writer, OpenApiSpecVersion specVersion)
        => throw new InvalidOperationException("FluentValidation operation markers must be removed by the document filter before serialization.");
}

internal sealed class ValidationOperationMarkerFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Extensions.ContainsKey(ValidationOperationMarker.Key))
            throw new InvalidOperationException("Reserved FluentValidation operation marker already exists.");
        operation.Extensions.Add(ValidationOperationMarker.Key, new ValidationOperationMarker(context.ApiDescription));
    }
}
