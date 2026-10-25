using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Internals;

internal static class EnumMetadataProjection
{
    public static void Apply(
        OpenApiSchema schema,
        Type enumType,
        ISerializerDataContractResolver resolver,
        SwaggerEnumMetadataOptions options)
    {
        enumType = Nullable.GetUnderlyingType(enumType) ?? enumType;
        if (schema?.Enum == null || schema.Enum.Count == 0 || !enumType.IsEnum)
        {
            return;
        }

        var contract = resolver.GetDataContractForType(enumType);
        // 独立 AddSwaggerGen 使用上游生成器；仅修复与其原始投影完全匹配的浮点舍入结果。
        if (schema.Enum.Any(value => value is OpenApiFloat || value is OpenApiDouble))
        {
            var serialized = enumType.GetEnumValues().Cast<object>().Select(contract.JsonConverter).Distinct().ToArray();
            var upstream = serialized.Select(OpenApiAnyFactory.CreateFromJson).Select(Serialize).ToArray();
            if (schema.Enum.Select(Serialize).SequenceEqual(upstream))
                schema.Enum = serialized.Select(LosslessOpenApiJson.CreateAny).ToList();
        }
        var entries = GetEntries(enumType, contract);
        var entriesByValue = entries
            .GroupBy(entry => entry.SerializedValue, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var names = new OpenApiArray();
        var descriptions = new OpenApiArray();
        foreach (var value in schema.Enum)
        {
            var serializedValue = Serialize(value);
            if (!entriesByValue.TryGetValue(serializedValue, out var entry))
            {
                throw new InvalidOperationException(
                    $"Could not map OpenAPI enum value '{serializedValue}' to a declared member of '{enumType.FullName}'.");
            }

            names.Add(new OpenApiString(entry.Name));
            descriptions.Add(new OpenApiString(entry.Description));
        }

        schema.Extensions[options.EnumNamesExtensionName] = names;
        schema.Extensions[options.EnumDescriptionsExtensionName] = descriptions;
    }

    private static IReadOnlyList<EnumMetadataEntry> GetEntries(Type enumType, DataContract contract)
    {
        var fields = enumType.GetFields(BindingFlags.Public | BindingFlags.Static)
            .OrderBy(field => field.MetadataToken);
        var entries = new List<EnumMetadataEntry>();
        foreach (var field in fields)
        {
            var json = contract.JsonConverter(field.GetValue(null));
            var value = LosslessOpenApiJson.CreateAny(json);
            entries.Add(new EnumMetadataEntry(Serialize(value), field.Name, Reflection.GetDescription(field)));
        }

        return entries;
    }

    private static string Serialize(IOpenApiAny value)
    {
        using var textWriter = new StringWriter(CultureInfo.InvariantCulture);
        var writer = new OpenApiJsonWriter(textWriter);
        ((Microsoft.OpenApi.Interfaces.IOpenApiExtension)value).Write(writer, OpenApiSpecVersion.OpenApi3_0);
        writer.Flush();
        return textWriter.ToString();
    }

    private sealed class EnumMetadataEntry
    {
        public EnumMetadataEntry(string serializedValue, string name, string description)
        {
            SerializedValue = serializedValue;
            Name = name;
            Description = description;
        }

        public string SerializedValue { get; }
        public string Name { get; }
        public string Description { get; }
    }
}
