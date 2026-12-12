using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>直接重写 JSON 结构以保留数值 token；不经过 double 或 OpenAPI 模型序列化。</summary>
internal sealed class SwaggerDocumentMerger(ISwaggerDocumentAggregator aggregator, MergeConfiguration configuration) : ISwaggerDocumentMerger
{
    private static readonly HashSet<string> Methods = new(["get", "put", "post", "delete", "options", "head", "patch", "trace"], StringComparer.Ordinal);
    private static readonly Dictionary<string, Kind> Categories = new(StringComparer.Ordinal)
    {
        ["schemas"] = Kind.Schema, ["responses"] = Kind.Response, ["parameters"] = Kind.Parameter,
        ["examples"] = Kind.Example, ["requestBodies"] = Kind.RequestBody, ["headers"] = Kind.Header,
        ["securitySchemes"] = Kind.SecurityScheme, ["links"] = Kind.Link, ["callbacks"] = Kind.Callback
    };
    private enum Kind { Schema, Path, Operation, Parameter, Header, Response, RequestBody, Media, Example, Link, Callback, SecurityScheme, Encoding }

    public async Task<SwaggerAggregatedDocument> MergeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sources = new Dictionary<string, Source>(StringComparer.Ordinal);
        long bytes = 0;
        // 有限服务集合按序获取，避免无界扇出；失败时没有任何可见的部分结果。
        foreach (var rule in configuration.Services.Values)
        {
            var document = await aggregator.GetDocumentAsync(rule.ServiceId, cancellationToken).ConfigureAwait(false);
            var content = document.GetContent();
            bytes += content.Length;
            if (bytes > configuration.MaxDocumentBytes) Fail(rule, "Combined source byte budget exceeded.");
            if (document.SpecificationVersion != "3.0" || !document.ContentType.StartsWith("application/json", StringComparison.Ordinal))
                Fail(rule, "Merge requires OpenAPI 3.0 JSON; YAML and Swagger 2.0 remain available through the independent endpoint.");
            try
            {
                var text = System.Text.Encoding.UTF8.GetString(content).TrimStart('\uFEFF');
                DocumentStructureGuard.Validate(text, cancellationToken);
                using var parsed = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
                CheckUniqueProperties(parsed.RootElement, rule, cancellationToken);
                var root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException();
                if (root["openapi"]?.GetValue<string>() is not { } version || !version.StartsWith("3.0.", StringComparison.Ordinal))
                    Fail(rule, "Only OpenAPI 3.0.x is supported by merge.");
                sources.Add(rule.ServiceId, new Source(rule, root));
            }
            catch (JsonException) { Fail(rule, "Invalid JSON source."); }
        }

        var paths = new JsonObject(); var components = new JsonObject(); var tags = new JsonArray(); var metadata = new JsonObject();
        var result = new JsonObject
        {
            ["openapi"] = "3.0.3", ["info"] = new JsonObject { ["title"] = configuration.Title, ["version"] = configuration.Version },
            ["servers"] = new JsonArray(new JsonObject { ["url"] = configuration.GatewayServer }),
            ["paths"] = paths, ["components"] = components, ["tags"] = tags, ["x-merged-sources"] = metadata
        };
        var operations = new HashSet<string>(StringComparer.Ordinal);
        var linkTargets = new HashSet<string>(StringComparer.Ordinal);
        var pathShapes = new HashSet<string>(StringComparer.Ordinal);
        var mappings = new MappingState(configuration.MaxDocumentBytes);
        foreach (var source in sources.Values)
            new Rewriter(source, sources, operations, linkTargets, configuration.GatewayServer, mappings, cancellationToken).IndexInheritance();
        foreach (var source in sources.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = source.Root;
            var rewriter = new Rewriter(source, sources, operations, linkTargets, configuration.GatewayServer, mappings, cancellationToken);
            metadata.Add(source.Rule.ServiceId, root["info"]?.DeepClone());
            if (root["tags"] is JsonArray sourceTags)
                foreach (var tag in sourceTags)
                {
                    var copy = Object(tag, source.Rule).DeepClone().AsObject();
                    copy["name"] = source.Rule.Namespace + "." + RequiredString(copy, "name", source.Rule);
                    tags.Add(copy);
                }
            if (root["components"] is JsonObject sourceComponents)
                foreach (var (category, values) in sourceComponents)
                {
                    if (category.StartsWith("x-", StringComparison.Ordinal)) continue;
                    if (!Categories.TryGetValue(category, out var kind)) Fail(source.Rule, "Unsupported component category.");
                    if (components[category] is not JsonObject destination)
                    { destination = new JsonObject(); components.Add(category, destination); }
                    foreach (var (name, value) in Object(values, source.Rule))
                    {
                        var copy = Object(value, source.Rule).DeepClone().AsObject();
                        rewriter.Walk(copy, kind, kind == Kind.Schema ? name : null);
                        destination.Add(source.Rule.Namespace + "." + name, copy);
                    }
                }
            foreach (var (path, value) in Object(root["paths"], source.Rule))
            {
                if (path.StartsWith("x-", StringComparison.Ordinal)) continue;
                var mapped = source.Rule.MapPath(path);
                var shape = System.Text.RegularExpressions.Regex.Replace(mapped, "\\{[^{}]*\\}", "{}");
                if (paths.ContainsKey(mapped) || !pathShapes.Add(shape)) Fail(source.Rule, "Conflicting gateway paths.");
                var copy = Object(value, source.Rule).DeepClone().AsObject();
                // 路径引用可能继承另一服务的根安全要求；要求显式内联，避免降级为匿名。
                if (copy.ContainsKey("$ref")) Fail(source.Rule, "Top-level path references must be inlined before route mapping.");
                copy.Remove("servers");
                foreach (var (method, operation) in copy.ToArray())
                    if (Methods.Contains(method))
                    {
                        var op = Object(operation, source.Rule);
                        op.Remove("servers");
                        if (!op.ContainsKey("security") && root["security"] != null) op["security"] = root["security"]!.DeepClone();
                    }
                rewriter.Walk(copy, Kind.Path);
                paths.Add(mapped, copy);
            }
        }
        if (linkTargets.Any(target => !operations.Contains(target))) throw new SwaggerDocumentMergeException("", "Link targets an undefined operationId.");
        cancellationToken.ThrowIfCancellationRequested();
        var output = JsonSerializer.SerializeToUtf8Bytes(result);
        if (output.Length > configuration.MaxDocumentBytes) throw new SwaggerDocumentMergeException("", "Merged document byte budget exceeded.");
        // 最终规范校验只用于验收，不重新序列化；精确数值保持原始 token。
        var verified = SwaggerDocumentAggregator.Validate("merged", output, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return verified;
    }

    private sealed record Source(MergeRoute Rule, JsonObject Root);
    private static void Fail(MergeRoute route, string message) => throw new SwaggerDocumentMergeException(route.ServiceId, message);
    private static JsonObject Object(JsonNode? value, MergeRoute rule) => value as JsonObject ?? throw new SwaggerDocumentMergeException(rule.ServiceId, "Expected an object.");
    private static string RequiredString(JsonObject node, string name, MergeRoute rule) =>
        node[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text) ? text :
        throw new SwaggerDocumentMergeException(rule.ServiceId, "Expected a non-empty string.");

    private static void CheckUniqueProperties(JsonElement element, MergeRoute rule, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (element.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!seen.Add(property.Name)) Fail(rule, "Duplicate JSON property.");
                CheckUniqueProperties(property.Value, rule, token);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var value in element.EnumerateArray()) CheckUniqueProperties(value, rule, token);
    }

    private sealed record NamedSchema(string Name, string Reference);

    private sealed class MappingState(long maximumBytes)
    {
        internal Dictionary<string, List<NamedSchema>> Derived { get; } = new(StringComparer.Ordinal);
        private long _bytes;
        private int _entries;
        internal void Reserve(MergeRoute route, NamedSchema target)
        {
            // 增补本身有总预算，不能等整个 JSON 树展开后才检查输出长度。
            _bytes += System.Text.Encoding.UTF8.GetByteCount(target.Name) + System.Text.Encoding.UTF8.GetByteCount(target.Reference) + 6L;
            if (++_entries > 50_000 || _bytes > maximumBytes) Fail(route, "Discriminator mapping budget exceeded during rewrite.");
        }
    }

    private sealed class Rewriter(Source source, IReadOnlyDictionary<string, Source> sources, HashSet<string> operations, HashSet<string> linkTargets, string server, MappingState mappings, CancellationToken token)
    {
        internal void IndexInheritance()
        {
            if (source.Root["components"]?["schemas"] is not JsonObject schemas) return;
            foreach (var (name, schema) in schemas)
            {
                token.ThrowIfCancellationRequested();
                if (schema is not JsonObject obj || obj["allOf"] is not JsonArray parents) continue;
                var child = new NamedSchema(name, ComponentReference(source.Rule.Namespace + "." + name));
                foreach (var parent in parents)
                    if (parent is JsonObject branch && branch["$ref"] is JsonValue value && value.TryGetValue<string>(out var reference))
                    {
                        var mapped = Reference(reference, out var parentName);
                        if (parentName == null) continue;
                        if (!mappings.Derived.TryGetValue(mapped, out var children)) mappings.Derived.Add(mapped, children = []);
                        children.Add(child);
                    }
            }
        }

        internal void Walk(JsonObject node, Kind kind, string? schemaName = null)
        {
            token.ThrowIfCancellationRequested();
            if (node.ContainsKey("$ref"))
            {
                if (node.Count != 1) Fail(source.Rule, "Reference siblings must be normalized explicitly before merge.");
                node["$ref"] = Reference(RequiredString(node, "$ref", source.Rule));
                return;
            }
            void Child(string key, Kind childKind) { if (node[key] != null) Walk(Object(node[key], source.Rule), childKind); }
            void Map(string key, Kind childKind, bool extensions = false)
            {
                if (node[key] is not { } value) return;
                foreach (var (name, child) in Object(value, source.Rule))
                    if (!extensions || !name.StartsWith("x-", StringComparison.Ordinal)) Walk(Object(child, source.Rule), childKind);
            }
            void Array(string key, Kind childKind)
            {
                if (node[key] == null) return;
                if (node[key] is not JsonArray values) Fail(source.Rule, "Expected an array.");
                foreach (var child in node[key]!.AsArray()) Walk(Object(child, source.Rule), childKind);
            }
            switch (kind)
            {
                case Kind.Schema:
                    CompleteDiscriminator(node, schemaName);
                    Map("properties", Kind.Schema); Child("items", Kind.Schema);
                    if (node["additionalProperties"] is JsonObject) Child("additionalProperties", Kind.Schema);
                    Array("allOf", Kind.Schema); Array("anyOf", Kind.Schema); Array("oneOf", Kind.Schema); Child("not", Kind.Schema);
                    // example/default/enum/extensions are business data and intentionally opaque.
                    break;
                case Kind.Path:
                    Array("parameters", Kind.Parameter);
                    foreach (var (name, value) in node.ToArray()) if (Methods.Contains(name)) Walk(Object(value, source.Rule), Kind.Operation);
                    break;
                case Kind.Operation:
                    if (!node.ContainsKey("security") && source.Root["security"] != null) node["security"] = source.Root["security"]!.DeepClone();
                    if (node.ContainsKey("operationId"))
                    {
                        var id = source.Rule.Namespace + "." + RequiredString(node, "operationId", source.Rule);
                        if (!operations.Add(id)) Fail(source.Rule, "Duplicate operationId.");
                        node["operationId"] = id;
                    }
                    if (node["tags"] is JsonArray tags)
                        for (var i = 0; i < tags.Count; i++) tags[i] = source.Rule.Namespace + "." + tags[i]!.GetValue<string>();
                    if (node["security"] is JsonArray security)
                        foreach (var requirement in security)
                        {
                            var obj = Object(requirement, source.Rule);
                            foreach (var (name, scopes) in obj.ToArray())
                            {
                                if (source.Root["components"]?["securitySchemes"]?[name] == null) Fail(source.Rule, "Undefined security scheme.");
                                obj.Remove(name); obj.Add(source.Rule.Namespace + "." + name, scopes);
                            }
                        }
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
                    foreach (var (name, value) in node) if (!name.StartsWith("x-", StringComparison.Ordinal)) Walk(Object(value, source.Rule), Kind.Path);
                    break;
                case Kind.Link:
                    if (node.ContainsKey("operationRef")) node["operationRef"] = Reference(RequiredString(node, "operationRef", source.Rule));
                    if (node.ContainsKey("operationId"))
                    {
                        var target = source.Rule.Namespace + "." + RequiredString(node, "operationId", source.Rule);
                        node["operationId"] = target; linkTargets.Add(target);
                    }
                    if (node.ContainsKey("server")) node["server"] = new JsonObject { ["url"] = server };
                    break;
                case Kind.SecurityScheme:
                    void AbsoluteUrl(JsonObject obj, string key)
                    {
                        if (obj[key] == null) return;
                        if (!Uri.TryCreate(RequiredString(obj, key, source.Rule), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0)
                            Fail(source.Rule, "Security URLs must be explicit absolute HTTP(S) URLs before merge.");
                    }
                    AbsoluteUrl(node, "openIdConnectUrl");
                    if (node["flows"] is JsonObject flows)
                        foreach (var (name, value) in flows)
                            if (!name.StartsWith("x-", StringComparison.Ordinal))
                            {
                                var flow = Object(value, source.Rule);
                                AbsoluteUrl(flow, "authorizationUrl"); AbsoluteUrl(flow, "tokenUrl"); AbsoluteUrl(flow, "refreshUrl");
                            }
                    break;
                case Kind.Example: break;
            }
        }

        private void CompleteDiscriminator(JsonObject node, string? schemaName)
        {
            if (node["discriminator"] is not JsonObject discriminator) return;
            if (discriminator["mapping"] == null) discriminator["mapping"] = new JsonObject();
            var mapping = Object(discriminator["mapping"], source.Rule);
            var explicitNames = mapping.Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var (key, value) in mapping.ToArray())
            {
                var target = value?.GetValue<string>() ?? throw new SwaggerDocumentMergeException(source.Rule.ServiceId, "Invalid discriminator mapping.");
                mapping[key] = Reference(target.Contains('#') || target.Contains('/') || target.Contains(':') ? target : ComponentReference(target));
            }
            void Add(NamedSchema target)
            {
                if (explicitNames.Contains(target.Name)) return;
                if (mapping.TryGetPropertyValue(target.Name, out var existing))
                {
                    if (existing?.GetValue<string>() != target.Reference) Fail(source.Rule, "Ambiguous implicit discriminator name; provide explicit mappings.");
                    return;
                }
                mappings.Reserve(source.Rule, target);
                mapping.Add(target.Name, target.Reference);
            }
            // 仅命名分支有隐式 payload 名；内联 schema 不推测名称。
            foreach (var keyword in new[] { "oneOf", "anyOf" })
                if (node[keyword] is JsonArray branches)
                    foreach (var branch in branches)
                        if (branch is JsonObject obj && obj["$ref"] is JsonValue value && value.TryGetValue<string>(out var reference))
                        {
                            token.ThrowIfCancellationRequested();
                            var mapped = Reference(reference, out var name);
                            if (name != null) Add(new NamedSchema(name, mapped));
                            else if (!mapping.Any(pair => pair.Value?.GetValue<string>() == mapped))
                                Fail(source.Rule, "Unnamed discriminator targets require explicit mappings.");
                        }
            if (schemaName == null) return;
            var origin = ComponentReference(source.Rule.Namespace + "." + schemaName);
            var visited = new HashSet<string>(StringComparer.Ordinal) { origin };
            var pending = new Queue<string>(); pending.Enqueue(origin);
            while (pending.TryDequeue(out var parent))
            {
                token.ThrowIfCancellationRequested();
                if (!mappings.Derived.TryGetValue(parent, out var children)) continue;
                foreach (var child in children)
                    if (visited.Add(child.Reference)) { Add(child); pending.Enqueue(child.Reference); }
            }
        }

        private static string ComponentReference(string name) => "#/components/schemas/" + Uri.EscapeDataString(Escape(name));
        private string Reference(string reference) => Reference(reference, out _);
        private string Reference(string reference, out string? schemaName)
        {
            schemaName = null;
            var hash = reference.IndexOf('#');
            if (hash < 0) Fail(source.Rule, "References require an explicit JSON Pointer fragment.");
            var target = source;
            if (hash > 0)
            {
                if (!Uri.TryCreate(source.Rule.DocumentUri, reference[..hash], out var uri)) Fail(source.Rule, "Invalid reference URI.");
                target = sources.Values.SingleOrDefault(item => item.Rule.DocumentUri == uri) ??
                    throw new SwaggerDocumentMergeException(source.Rule.ServiceId, "External reference is outside the merged whitelist.");
            }
            var pointer = Uri.UnescapeDataString(reference[(hash + 1)..]);
            if (!pointer.StartsWith('/')) Fail(source.Rule, "Reference must target components or paths.");
            var segments = pointer[1..].Split('/').Select(Unescape).ToArray();
            JsonNode? current = target.Root;
            foreach (var segment in segments)
            {
                current = current switch
                {
                    JsonObject obj when obj.TryGetPropertyValue(segment, out var child) => child,
                    JsonArray array when int.TryParse(segment, out var index) && index >= 0 && index < array.Count => array[index],
                    _ => throw new SwaggerDocumentMergeException(source.Rule.ServiceId, "Unresolved JSON Pointer.")
                };
            }
            if (segments.Length >= 3 && segments[0] == "components" && Categories.ContainsKey(segments[1]))
            {
                if (segments.Length == 3 && segments[1] == "schemas") schemaName = segments[2];
                segments[2] = target.Rule.Namespace + "." + segments[2];
            }
            else if (segments.Length >= 2 && segments[0] == "paths") segments[1] = target.Rule.MapPath(segments[1]);
            else Fail(source.Rule, "Only component and path references can be mapped.");
            // JSON Pointer 转义和 URI fragment 编码是两层协议；原样 % 必须再次编码。
            return "#/" + string.Join("/", segments.Select(segment => Uri.EscapeDataString(Escape(segment))));
        }

        private string Unescape(string text)
        {
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '~' && (++i == text.Length || text[i] is not ('0' or '1'))) Fail(source.Rule, "Invalid JSON Pointer escape.");
            return text.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
        }
        private static string Escape(string text) => text.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }
}
