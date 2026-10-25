using System;

namespace Bing.Swashbuckle;

/// <summary>配置枚举 Schema 扩展字段名称。</summary>
public sealed class SwaggerEnumMetadataOptions
{
    /// <summary>枚举名称扩展字段，默认值为 x-enumNames。</summary>
    public string EnumNamesExtensionName { get; set; } = "x-enumNames";

    /// <summary>枚举描述扩展字段，默认值为 x-enumDescriptions。</summary>
    public string EnumDescriptionsExtensionName { get; set; } = "x-enumDescriptions";

    internal SwaggerEnumMetadataOptions CloneAndValidate()
    {
        ValidateExtensionName(EnumNamesExtensionName, nameof(EnumNamesExtensionName));
        ValidateExtensionName(EnumDescriptionsExtensionName, nameof(EnumDescriptionsExtensionName));
        if (string.Equals(EnumNamesExtensionName, EnumDescriptionsExtensionName, StringComparison.Ordinal))
        {
            throw new ArgumentException("Enum name and description extension names must be different.");
        }

        return new SwaggerEnumMetadataOptions
        {
            EnumNamesExtensionName = EnumNamesExtensionName,
            EnumDescriptionsExtensionName = EnumDescriptionsExtensionName
        };
    }

    private static void ValidateExtensionName(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("x-", StringComparison.Ordinal))
        {
            throw new ArgumentException("OpenAPI extension names must be non-empty and start with 'x-'.", parameterName);
        }
    }
}
