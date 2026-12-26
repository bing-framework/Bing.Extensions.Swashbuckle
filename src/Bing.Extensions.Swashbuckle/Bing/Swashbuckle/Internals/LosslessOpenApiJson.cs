using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bing.Swashbuckle.Internals;

/// <summary>弥补 OpenAPI 1.x Any/Reader 对 UInt64 大整数转换成浮点数的精度损失。</summary>
internal static class LosslessOpenApiJson
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> ModelProperties = new();

    public static IOpenApiAny CreateAny(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CreateAny(document.RootElement);
    }

    private static IOpenApiAny CreateAny(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetUInt64(out var unsigned) && unsigned > long.MaxValue)
            return new OpenApiUnsignedLong(unsigned);
        if (element.ValueKind == JsonValueKind.Array)
        {
            var array = new OpenApiArray();
            foreach (var child in element.EnumerateArray()) array.Add(CreateAny(child));
            return array;
        }
        if (element.ValueKind == JsonValueKind.Object)
        {
            var value = new OpenApiObject();
            foreach (var child in element.EnumerateObject()) value[child.Name] = CreateAny(child.Value);
            return value;
        }
        return OpenApiAnyFactory.CreateFromJson(element.GetRawText());
    }

    public static OpenApiDocument ReadDocument(string snapshot)
    {
        var document = new OpenApiStringReader().Read(snapshot, out var diagnostic);
        if (diagnostic.Errors.Count != 0)
            throw new InvalidOperationException("Unable to restore the cached OpenAPI document: " + string.Join("; ", diagnostic.Errors));
        // 普通文档不遍历模型；只有 Reader 无法精确表示的 UInt64 才需要从原始 JSON 恢复 Any。
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(snapshot));
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetUInt64(out var number) || number <= long.MaxValue) continue;
            using var json = JsonDocument.Parse(snapshot);
            RestoreValues(document, json.RootElement);
            break;
        }
        // Reader 会把 UTC 零点缩成日期。只还原操作上的退役时间，避免重建其他示例和模型。
        if (snapshot.IndexOf("\"x-sunset\"", StringComparison.Ordinal) >= 0)
        {
            using var json = JsonDocument.Parse(snapshot);
            if (json.RootElement.TryGetProperty("paths", out var paths))
                foreach (var path in document.Paths)
                {
                    if (!paths.TryGetProperty(path.Key, out var item)) continue;
                    foreach (var operation in path.Value.Operations)
                        if (item.TryGetProperty(operation.Key.ToString().ToLowerInvariant(), out var source) &&
                            source.TryGetProperty("x-sunset", out var date) && date.ValueKind == JsonValueKind.String)
                            operation.Value.Extensions["x-sunset"] = new OpenApiString(date.GetString());
                }
        }
        return document;
    }

    private static object RestoreValues(object value, JsonElement json)
    {
        if (value is IOpenApiAny) return CreateAny(json);
        if (value == null || value is string || value.GetType().IsValueType) return value;
        if (value is IDictionary dictionary && json.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in dictionary.Keys.Cast<object>().ToArray())
                if (json.TryGetProperty(Convert.ToString(key, CultureInfo.InvariantCulture), out var child))
                {
                    var current = dictionary[key];
                    var restored = RestoreValues(current, child);
                    if (!ReferenceEquals(current, restored)) dictionary[key] = restored;
                }
        }
        else if (value is IList list && json.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var child in json.EnumerateArray())
            {
                if (index >= list.Count) break;
                var restored = RestoreValues(list[index], child);
                if (!ReferenceEquals(list[index], restored)) list[index] = restored;
                index++;
            }
        }
        else if (value.GetType().Namespace == "Microsoft.OpenApi.Models" && json.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in ModelProperties.GetOrAdd(value.GetType(), type => type.GetProperties()
                .Where(x => x.CanRead && x.GetIndexParameters().Length == 0 && x.Name != "Reference" && x.Name != "HostDocument").ToArray()))
            {
                var current = property.GetValue(value);
                // 扩展字段和路径 HTTP 操作在 JSON 中展开，不使用 CLR 属性名称。
                if (property.Name == "Extensions") { RestoreValues(current, json); continue; }
                if (value is OpenApiPathItem && property.Name == "Operations")
                {
                    foreach (var operation in ((OpenApiPathItem)value).Operations)
                        if (json.TryGetProperty(operation.Key.ToString().ToLowerInvariant(), out var operationJson)) RestoreValues(operation.Value, operationJson);
                    continue;
                }
                var name = char.ToLowerInvariant(property.Name[0]) + property.Name.Substring(1);
                if (!json.TryGetProperty(name, out var child)) continue;
                var restored = RestoreValues(current, child);
                if (!ReferenceEquals(current, restored) && property.CanWrite) property.SetValue(value, restored);
            }
        }
        return value;
    }

}

/// <summary>保留 UInt64 的数字表示；写入器同时支持 JSON 与 YAML。</summary>
internal sealed class OpenApiUnsignedLong : IOpenApiPrimitive
{
    public OpenApiUnsignedLong(ulong value) => Value = value;
    public ulong Value { get; }
    public AnyType AnyType => AnyType.Primitive;
    public PrimitiveType PrimitiveType => PrimitiveType.Long;
    public void Write(IOpenApiWriter writer, OpenApiSpecVersion specVersion) => writer.WriteRaw(Value.ToString(CultureInfo.InvariantCulture));
}
