using System;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Parameters;

internal sealed class EnumMetadataParameterFilter : IParameterFilter
{
    private readonly SwaggerEnumMetadataOptions _options;
    private readonly ISerializerDataContractResolver _resolver;

    public EnumMetadataParameterFilter(
        SwaggerEnumMetadataOptions options,
        ISerializerDataContractResolver resolver)
    {
        _options = options;
        _resolver = resolver;
    }

    public void Apply(OpenApiParameter parameter, ParameterFilterContext context)
    {
        var type = context.PropertyInfo?.PropertyType ?? context.ParameterInfo?.ParameterType;
        type = type == null ? null : Nullable.GetUnderlyingType(type) ?? type;
        if (type?.IsEnum == true && parameter.Schema?.Reference == null)
        {
            EnumMetadataProjection.Apply(parameter.Schema, type, _resolver, _options);
        }
    }
}
