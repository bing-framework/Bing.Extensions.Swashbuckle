#if NET6_0_OR_GREATER
using System;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Builder;

namespace Bing.Swashbuckle;

/// <summary>Minimal API 的 Swagger 分组扩展。</summary>
public static class SwaggerEndpointExtensions
{
    /// <summary>给端点或端点组添加与 Controller 相同的分组元数据。</summary>
    public static TBuilder WithSwaggerApiGroup<TBuilder>(this TBuilder builder, object group) where TBuilder : IEndpointConventionBuilder
    {
        if (builder == null) throw new ArgumentNullException(nameof(builder));
        var name = Convert.ToString(group, System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Swagger API group is required.", nameof(group));
        builder.Add(endpoint => endpoint.Metadata.Add(new SwaggerApiGroupAttribute(name)));
        return builder;
    }
}
#endif
