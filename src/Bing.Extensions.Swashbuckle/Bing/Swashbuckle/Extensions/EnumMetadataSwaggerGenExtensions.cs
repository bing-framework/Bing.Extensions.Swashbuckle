using System;
using Bing.Swashbuckle.Filters.Parameters;
using Bing.Swashbuckle.Filters.Schemas;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle;

/// <summary>枚举机器可读元数据扩展。</summary>
public static class EnumMetadataSwaggerGenExtensions
{
    /// <summary>为枚举 Schema 和参数添加名称、描述扩展字段。</summary>
    public static void ShowEnumMetadata(
        this SwaggerGenOptions options,
        Action<SwaggerEnumMetadataOptions> configure = null)
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }

        var metadataOptions = new SwaggerEnumMetadataOptions();
        configure?.Invoke(metadataOptions);
        metadataOptions = metadataOptions.CloneAndValidate();

        options.SchemaFilterDescriptors.RemoveAll(descriptor => descriptor.Type == typeof(EnumMetadataSchemaFilter));
        options.ParameterFilterDescriptors.RemoveAll(descriptor => descriptor.Type == typeof(EnumMetadataParameterFilter));
        options.SchemaFilter<EnumMetadataSchemaFilter>(metadataOptions);
        options.ParameterFilter<EnumMetadataParameterFilter>(metadataOptions);
    }
}
