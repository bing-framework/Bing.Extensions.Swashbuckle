using System;
using Bing.Swashbuckle.Internals;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Filters.Schemas;

internal sealed class EnumMetadataSchemaFilter : ISchemaFilter
{
    private readonly SwaggerEnumMetadataOptions _options;
    private readonly ISerializerDataContractResolver _resolver;

    public EnumMetadataSchemaFilter(
        SwaggerEnumMetadataOptions options,
        ISerializerDataContractResolver resolver)
    {
        _options = options;
        _resolver = resolver;
    }

    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var type = Nullable.GetUnderlyingType(context.Type) ?? context.Type;
        if (type.IsEnum)
        {
            EnumMetadataProjection.Apply(schema, type, _resolver, _options);
        }
    }
}
