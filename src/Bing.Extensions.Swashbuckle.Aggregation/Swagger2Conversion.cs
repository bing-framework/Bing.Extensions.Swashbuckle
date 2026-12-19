using System.Text.Json;
using System.Text.Json.Nodes;
using static Bing.Swashbuckle.Aggregation.OpenApiStructure;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>在合并专用的副本中迁移 Swagger 2.0 的标准对象，保留数值、示例及扩展原值。</summary>
internal sealed class Swagger2Conversion(string serviceId, int maxBytes, CancellationToken token)
{
    private long _remaining = maxBytes;

    // Readers 1.x 不识别合法的操作级 schemes。只移除校验副本中的该字段，独立文档保留原字节。
    internal static string ReaderInput(JsonObject root, string original)
    {
        if (root["swagger"]?.GetValue<string>() != "2.0" || root["paths"] is not JsonObject paths) return original;
        var changed = false;
        foreach (var (path, item) in paths)
        {
            if (!path.StartsWith('/') || item is not JsonObject operations) continue;
            foreach (var (method, value) in operations)
            {
                if (!Methods.Contains(method) || value is not JsonObject op || !op.Remove("schemes", out var schemes)) continue;
                if (schemes is not JsonArray list || list.Any(s => s?.GetValue<string>() is not ("http" or "https" or "ws" or "wss")))
                    throw new JsonException();
                changed = true;
            }
        }
        return changed ? root.ToJsonString() : original;
    }

    internal void Convert(JsonObject root)
    {
        if (root["swagger"]?.GetValue<string>() != "2.0") throw Invalid("Expected Swagger 2.0.");
        root.Remove("swagger");
        root["openapi"] = "3.0.3";
        var components = new JsonObject();
        root["components"] = components;
        var produces = root["produces"];
        var consumes = root["consumes"];
        var sharedMedia = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var key in new[] { "definitions", "parameters", "responses", "securityDefinitions" })
        {
            if (!root.Remove(key, out var entries)) continue;
            var category = Category(key);
            components[category] = entries;
            if (category == "responses") continue;
            foreach (var (_, entry) in Object(entries)) Visit(entry, Categories[category], produces);
        }
        foreach (var (path, value) in Object(root["paths"]))
        {
            if (path.StartsWith("x-", StringComparison.Ordinal)) continue;
            var item = Object(value);
            if (item["parameters"] is JsonArray shared)
                foreach (var parameter in shared) Parameter(Object(parameter));
            foreach (var (method, child) in item)
            {
                if (!Methods.Contains(method)) continue;
                token.ThrowIfCancellationRequested();
                var op = Object(child);
                op.Remove("schemes");
                op.Remove("consumes", out var input);
                op.Remove("produces", out var output);
                if (op["parameters"] is JsonArray parameters)
                {
                    foreach (var parameter in parameters.ToArray())
                    {
                        var param = Object(parameter);
                        if (param["in"]?.GetValue<string>() != "body") { Parameter(param); continue; }
                        if (op.ContainsKey("requestBody")) throw Invalid("Only one body parameter is supported.");
                        parameters.Remove(param);
                        param.Remove("in");
                        param.Remove("name");
                        SetContent(param, input ?? consumes);
                        op["requestBody"] = param;
                    }
                    if (parameters.Count == 0) op.Remove("parameters");
                }
                foreach (var (status, response) in Object(op["responses"]))
                {
                    if (status.StartsWith("x-", StringComparison.Ordinal)) continue;
                    var obj = Object(response);
                    const string prefix = "#/responses/";
                    if (obj["$ref"]?.GetValue<string>() is { } reference && reference.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        var name = Uri.UnescapeDataString(reference[prefix.Length..]);
                        if (sharedMedia.TryGetValue(name, out var previous) && !JsonNode.DeepEquals(previous, output ?? produces))
                            throw Invalid("Inline shared responses used with different media types.");
                        sharedMedia[name] = output ?? produces;
                    }
                    Visit(obj, Kind.Response, output ?? produces);
                }
            }
        }
        // 共享响应的实际媒体类型由引用它的操作确定。
        if (components["responses"] is JsonObject responses)
            foreach (var (name, response) in responses)
                Visit(response, Kind.Response, sharedMedia.GetValueOrDefault(name, produces));
    }

    internal static string Category(string name) => name switch
    {
        "definitions" => "schemas", "securityDefinitions" => "securitySchemes", _ => name
    };

    private void Visit(JsonNode? value, Kind kind, JsonNode? produces)
    {
        token.ThrowIfCancellationRequested();
        var node = Object(value);
        if (node.ContainsKey("$ref")) return;
        switch (kind)
        {
            case Kind.Parameter: Parameter(node); return;
            case Kind.Response:
                if (node["headers"] is JsonObject headers)
                    foreach (var (_, header) in headers) Parameter(Object(header));
                if (node.ContainsKey("schema") || node.ContainsKey("examples")) SetContent(node, produces);
                return;
            case Kind.Schema:
                if (node.Remove("discriminator", out var name))
                    node["discriminator"] = new JsonObject { ["propertyName"] = name };
                if (node["type"]?.GetValue<string>() == "file")
                {
                    node["type"] = "string";
                    node["format"] = "binary";
                }
                VisitChildren(node, kind, false, (child, childKind) => Visit(child, childKind, null));
                return;
            case Kind.SecurityScheme:
                if (node["type"]?.GetValue<string>() == "basic")
                {
                    node["type"] = "http";
                    node["scheme"] = "basic";
                }
                else if (node.Remove("flow", out var flow))
                {
                    var key = flow?.GetValue<string>() switch
                    {
                        "accessCode" => "authorizationCode", "application" => "clientCredentials",
                        "implicit" => "implicit", "password" => "password",
                        _ => throw Invalid("Unknown OAuth flow.")
                    };
                    var settings = new JsonObject();
                    foreach (var field in new[] { "authorizationUrl", "tokenUrl", "scopes" })
                        if (node.Remove(field, out var setting)) settings[field] = setting;
                    node["flows"] = new JsonObject { [key] = settings };
                }
                return;
        }
    }

    private void Parameter(JsonObject parameter)
    {
        if (parameter.ContainsKey("$ref")) return;
        var location = parameter["in"]?.GetValue<string>();
        if (location is "formData" or "body")
            throw Invalid("Inline body parameters and convert form data before merge.");
        var schema = new JsonObject();
        foreach (var (key, value) in parameter.ToArray())
        {
            if (key is "name" or "in" or "description" or "required" or "allowEmptyValue" or "collectionFormat" ||
                key.StartsWith("x-", StringComparison.Ordinal)) continue;
            parameter.Remove(key);
            schema[key] = value;
        }
        parameter["schema"] = schema;
        if (schema["type"]?.GetValue<string>() != "array") return;
        parameter.Remove("collectionFormat", out var format);
        var separator = format?.GetValue<string>() ?? "csv";
        if (location == "query")
        {
            parameter["style"] = separator switch
            {
                "csv" or "multi" => "form", "ssv" => "spaceDelimited", "pipes" => "pipeDelimited",
                _ => throw Invalid("Unsupported query array separator.")
            };
            parameter["explode"] = separator == "multi";
        }
        else if (separator != "csv") throw Invalid("Only CSV arrays are supported outside query parameters.");
    }

    private void SetContent(JsonObject node, JsonNode? types)
    {
        if (types is not JsonArray { Count: > 0 } media)
            throw Invalid("Declare consumes/produces explicitly for body and response schemas.");
        node.Remove("schema", out var schema);
        node.Remove("examples", out var examples);
        if (schema != null) Visit(schema, Kind.Schema, null);
        var content = new JsonObject();
        // 多个媒体类型共享同一源 schema，复制前按实际展开量计费。
        if (schema != null && media.Count > 1 &&
            (_remaining -= (long)JsonSerializer.SerializeToUtf8Bytes(schema).Length * (media.Count - 1)) < 0)
            throw Invalid("Media expansion exceeds the merge byte budget.");
        foreach (var type in media)
        {
            var name = type?.GetValue<string>() ?? throw new JsonException();
            var entry = new JsonObject();
            if (schema != null) entry["schema"] = content.Count == 0 ? schema : schema.DeepClone();
            if (examples is JsonObject map && map.Remove(name, out var example)) entry["example"] = example;
            if (!content.TryAdd(name, entry)) throw Invalid("Duplicate media type.");
        }
        if (examples is JsonObject { Count: > 0 }) throw Invalid("Response example has no matching media type.");
        node["content"] = content;
    }

    private static JsonObject Object(JsonNode? value) => value as JsonObject ?? throw new JsonException();
    private SwaggerDocumentMergeException Invalid(string reason) => new(serviceId, reason);
}
