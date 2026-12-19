using System.Text.Json;
using System.Text.Json.Nodes;
using static Bing.Swashbuckle.Aggregation.OpenApiStructure;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>对 3.1 文档做聚合所需的结构检查，不加载引用或执行自定义方言。</summary>
internal static class OpenApi31Document
{
    internal const string DefaultDialect = "https://spec.openapis.org/oas/3.1/dialect/base";

    internal static void Validate(JsonObject root, CancellationToken token)
    {
        if (!IsVersion(root["openapi"]?.GetValue<string>(), "3.1") || root.ContainsKey("swagger") ||
            root["info"] is not JsonObject info ||
            !HasString(info, "title") || !HasString(info, "version") ||
            !(root.ContainsKey("paths") || root.ContainsKey("components") || root.ContainsKey("webhooks")))
            throw new JsonException();

        var dialect = Dialect(root, "jsonSchemaDialect", DefaultDialect);
        ValidateSecurity(root);
        if (root.TryGetPropertyValue("components", out var components))
            foreach (var (category, values) in Object(components))
            {
                if (category.StartsWith("x-", StringComparison.Ordinal)) continue;
                if (!Categories.TryGetValue(category, out var kind))
                {
                    if (category != "pathItems") throw new JsonException();
                    kind = Kind.Path;
                }
                foreach (var (_, value) in Object(values)) Visit(value, kind);
            }
        foreach (var key in new[] { "paths", "webhooks" })
            if (root.TryGetPropertyValue(key, out var paths))
                foreach (var (name, path) in Object(paths))
                {
                    if (key == "paths" && name.StartsWith("x-", StringComparison.Ordinal)) continue;
                    if (key == "paths" && !name.StartsWith('/')) throw new JsonException();
                    Visit(path, Kind.Path);
                }

        void Visit(JsonNode? value, Kind kind)
        {
            token.ThrowIfCancellationRequested();
            if (IsBooleanSchema(value, kind)) return;
            var node = Object(value);
            // 不按默认方言解释其他草案的关键字，例如 Draft-07 的元组 items。
            if (kind == Kind.Schema && Dialect(node, "$schema", dialect) != DefaultDialect) return;
            if (node.ContainsKey("$ref"))
            {
                if (!HasString(node, "$ref") || kind is Kind.Operation or Kind.Media or Kind.Encoding) throw new JsonException();
                if (kind is not (Kind.Schema or Kind.Path)) return;
            }
            switch (kind)
            {
                case Kind.Schema: ValidateSchema(node); break;
                case Kind.Operation:
                    ValidateSecurity(node);
                    if (node.TryGetPropertyValue("tags", out var tags) && !IsStringArray(tags)) throw new JsonException();
                    break;
                case Kind.Response when !HasString(node, "description"):
                case Kind.RequestBody when node["content"] is not JsonObject:
                case Kind.Parameter when !HasString(node, "name") || !HasString(node, "in"):
                case Kind.SecurityScheme when !HasString(node, "type"):
                    throw new JsonException();
            }
            VisitChildren(node, kind, true, Visit);
        }
    }

    private static string Dialect(JsonObject node, string key, string fallback)
    {
        if (!node.TryGetPropertyValue(key, out var value)) return fallback;
        var text = value?.GetValue<string>();
        return Uri.TryCreate(text, UriKind.Absolute, out _) ? text : throw new JsonException();
    }

    private static JsonObject Object(JsonNode? value) => value as JsonObject ?? throw new JsonException();
    private static bool HasString(JsonObject node, string key) => node[key]?.GetValueKind() == JsonValueKind.String;
    private static bool IsStringArray(JsonNode? value) =>
        value is JsonArray array && array.All(item => item?.GetValueKind() == JsonValueKind.String);

    private static void ValidateSecurity(JsonObject node)
    {
        if (!node.TryGetPropertyValue("security", out var security)) return;
        foreach (var requirement in security as JsonArray ?? throw new JsonException())
            foreach (var (_, scopes) in Object(requirement))
                if (!IsStringArray(scopes)) throw new JsonException();
    }

    private static void ValidateSchema(JsonObject node)
    {
        static string TypeName(JsonNode? value)
        {
            var name = value?.GetValue<string>();
            return name is "null" or "boolean" or "object" or "array" or "number" or "string" or "integer"
                ? name : throw new JsonException();
        }
        if (node.TryGetPropertyValue("type", out var type))
        {
            if (type is JsonArray types)
            {
                if (types.Count == 0 || types.Select(TypeName).Distinct(StringComparer.Ordinal).Count() != types.Count)
                    throw new JsonException();
            }
            else TypeName(type);
        }
        foreach (var (name, value) in node)
            if (name is "minimum" or "maximum" or "exclusiveMinimum" or "exclusiveMaximum" or "multipleOf" &&
                value?.GetValueKind() != JsonValueKind.Number)
                throw new JsonException();
    }
}
