using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>读取和合并共用的规范对象位置。示例、默认值、常量和扩展中的业务对象不参与遍历。</summary>
internal static class OpenApiStructure
{
    internal static readonly HashSet<string> Methods = new(["get", "put", "post", "delete", "options", "head", "patch", "trace"], StringComparer.Ordinal);
    internal static readonly Dictionary<string, Kind> Categories = new(StringComparer.Ordinal)
    {
        ["schemas"] = Kind.Schema, ["responses"] = Kind.Response, ["parameters"] = Kind.Parameter,
        ["examples"] = Kind.Example, ["requestBodies"] = Kind.RequestBody, ["headers"] = Kind.Header,
        ["securitySchemes"] = Kind.SecurityScheme, ["links"] = Kind.Link, ["callbacks"] = Kind.Callback
    };
    internal enum Kind { Schema, Path, Operation, Parameter, Header, Response, RequestBody, Media, Example, Link, Callback, SecurityScheme, Encoding }

    internal static JsonObject ParseJson(string text)
    {
#if NET10_0_OR_GREATER
        return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions
        {
            AllowDuplicateProperties = false, MaxDepth = DocumentStructureGuard.MaximumDepth
        }) as JsonObject ?? throw new JsonException();
#else
        // 旧版运行时没有内置重复键检查。比较解码后的属性名，避免重写原始数值。
        var root = JsonSerializer.Deserialize<JsonElement>(text, JsonOptions);
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        CheckNames(root);
        return JsonObject.Create(root)!;
#endif
    }

#if !NET10_0_OR_GREATER
    private static readonly JsonSerializerOptions JsonOptions = new() { MaxDepth = DocumentStructureGuard.MaximumDepth };

    private static void CheckNames(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException();
                CheckNames(property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray()) CheckNames(item);
        }
    }
#endif

    internal static bool IsVersion(string? version, string family) =>
        version != null && version.StartsWith(family + ".", StringComparison.Ordinal) && version.Length > family.Length + 1 &&
        !version.AsSpan(family.Length + 1).ContainsAnyExceptInRange('0', '9');

    internal static bool IsBooleanSchema(JsonNode? value, Kind kind) =>
        kind == Kind.Schema && value is JsonValue scalar && scalar.TryGetValue<bool>(out _);

    internal static void VisitChildren(JsonObject node, Kind kind, bool is31, Action<JsonNode?, Kind> visit)
    {
        void Child(string key, Kind childKind)
        {
            if (node.TryGetPropertyValue(key, out var child)) visit(child, childKind);
        }
        void Map(string key, Kind childKind, bool extensions = false)
        {
            if (!node.TryGetPropertyValue(key, out var map)) return;
            foreach (var (name, child) in map as JsonObject ?? throw new JsonException())
                if (!extensions || !name.StartsWith("x-", StringComparison.Ordinal)) visit(child, childKind);
        }
        void Array(string key, Kind childKind)
        {
            if (!node.TryGetPropertyValue(key, out var array)) return;
            foreach (var child in array as JsonArray ?? throw new JsonException()) visit(child, childKind);
        }
        switch (kind)
        {
            case Kind.Schema:
                Map("properties", Kind.Schema); Child("items", Kind.Schema);
                if (is31 || node["additionalProperties"] is JsonObject) Child("additionalProperties", Kind.Schema);
                Array("allOf", Kind.Schema); Array("anyOf", Kind.Schema); Array("oneOf", Kind.Schema); Child("not", Kind.Schema);
                if (!is31) break;
                Map("$defs", Kind.Schema); Map("patternProperties", Kind.Schema); Map("dependentSchemas", Kind.Schema);
                Array("prefixItems", Kind.Schema); Child("contains", Kind.Schema); Child("propertyNames", Kind.Schema);
                Child("if", Kind.Schema); Child("then", Kind.Schema); Child("else", Kind.Schema);
                Child("unevaluatedItems", Kind.Schema); Child("unevaluatedProperties", Kind.Schema); Child("contentSchema", Kind.Schema);
                break;
            case Kind.Path:
                Array("parameters", Kind.Parameter);
                foreach (var (name, value) in node) if (Methods.Contains(name)) visit(value, Kind.Operation);
                break;
            case Kind.Operation:
                Array("parameters", Kind.Parameter); Child("requestBody", Kind.RequestBody);
                Map("responses", Kind.Response, true); Map("callbacks", Kind.Callback);
                break;
            case Kind.Parameter: case Kind.Header:
                Child("schema", Kind.Schema); Map("content", Kind.Media); Map("examples", Kind.Example); break;
            case Kind.RequestBody: Map("content", Kind.Media); break;
            case Kind.Response: Map("content", Kind.Media); Map("headers", Kind.Header); Map("links", Kind.Link); break;
            case Kind.Media: Child("schema", Kind.Schema); Map("examples", Kind.Example); Map("encoding", Kind.Encoding); break;
            case Kind.Encoding: Map("headers", Kind.Header); break;
            case Kind.Callback:
                foreach (var (name, value) in node) if (!name.StartsWith("x-", StringComparison.Ordinal)) visit(value, Kind.Path);
                break;
        }
    }
}
