using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SharpYaml;
using SharpYaml.Events;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>结构预算检查后，将 OpenAPI 使用的 YAML 子集投影到 JSON 树。数字直接保留原始 token。</summary>
internal static partial class OpenApiYaml
{
    internal static JsonObject Read(string text, long maxBytes, CancellationToken token)
    {
        using var reader = new StringReader(text);
        var parser = Parser.CreateParser(reader);
        var anchors = new Dictionary<string, (JsonNode? Node, long Bytes)>(StringComparer.Ordinal);
        while (parser.MoveNext() && parser.Current is StreamStart or DocumentStart) { }
        return ReadNode() as JsonObject ?? throw new JsonException();

        void Charge(long size)
        {
            if ((maxBytes -= size) < 0) throw new JsonException("YAML expansion exceeds the byte budget.");
        }

        JsonNode? ReadNode()
        {
            token.ThrowIfCancellationRequested();
            if (parser.Current is AnchorAlias alias)
            {
                if (!anchors.TryGetValue(alias.Value, out var saved)) throw new JsonException();
                Charge(saved.Bytes);
                return saved.Node?.DeepClone();
            }

            var start = parser.Current as NodeEvent ?? throw new JsonException();
            if (!string.IsNullOrEmpty(start.Tag)) throw new JsonException();
            var before = maxBytes;
            JsonNode? value;
            switch (start)
            {
                case MappingStart:
                    var map = new JsonObject();
                    while (parser.MoveNext() && parser.Current is not MappingEnd)
                    {
                        if (parser.Current is not Scalar key || !string.IsNullOrEmpty(key.Tag) || !string.IsNullOrEmpty(key.Anchor) ||
                            key is { Style: ScalarStyle.Plain, Value: "<<" } || !parser.MoveNext())
                            throw new JsonException();
                        Charge(Encoding.UTF8.GetByteCount(key.Value));
                        if (!map.TryAdd(key.Value, ReadNode())) throw new JsonException("Duplicate YAML property.");
                    }
                    value = map;
                    break;
                case SequenceStart:
                    var array = new JsonArray();
                    while (parser.MoveNext() && parser.Current is not SequenceEnd) array.Add(ReadNode());
                    value = array;
                    break;
                case Scalar scalar:
                    Charge(Encoding.UTF8.GetByteCount(scalar.Value));
                    value = ScalarValue(scalar);
                    break;
                default: throw new JsonException();
            }
            if (!string.IsNullOrEmpty(start.Anchor)) anchors.Add(start.Anchor, (value, before - maxBytes));
            return value;
        }
    }

    private static JsonNode? ScalarValue(Scalar scalar)
    {
        var text = scalar.Value;
        if (scalar.Style != ScalarStyle.Plain) return text;
        return text switch
        {
            "" or "~" or "null" or "Null" or "NULL" => null,
            "true" or "True" or "TRUE" => true,
            "false" or "False" or "FALSE" => false,
            _ when JsonNumber().IsMatch(text) => JsonNode.Parse(text),
            _ when OtherNumber().IsMatch(text) => throw new JsonException("Use JSON number syntax or quote the scalar."),
            _ => text
        };
    }

    [GeneratedRegex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.NonBacktracking)]
    private static partial Regex JsonNumber();

    [GeneratedRegex(@"\A[-+]?(?:\.(?:inf|Inf|INF|nan|NaN|NAN)|0x[0-9a-fA-F]+|0o[0-7]+|(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)\z", RegexOptions.NonBacktracking)]
    private static partial Regex OtherNumber();
}
