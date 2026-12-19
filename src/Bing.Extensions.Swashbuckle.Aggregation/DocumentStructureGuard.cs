using SharpYaml;
using SharpYaml.Events;

namespace Bing.Swashbuckle.Aggregation;

/// <summary>在递归 DOM 构建之前限制结构及别名展开成本，JSON 同样经过 YAML 事件读取器。</summary>
internal static class DocumentStructureGuard
{
    internal const int MaximumDepth = 64;
    internal const int MaximumNodes = 100_000;

    internal static string? Validate(string text, CancellationToken cancellationToken)
    {
        using var reader = new StringReader(text);
        var parser = Parser.CreateParser(reader);
        var frames = new Stack<Frame>();
        var anchors = new Dictionary<string, Shape>(StringComparer.Ordinal);
        var declaredAnchors = new HashSet<string>(StringComparer.Ordinal);
        var documents = 0;
        var nodes = 0;
        string? rootKey = null, openApi = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!parser.MoveNext()) break;
            // 根映射的键和值各占一个起始事件；只用顶层版本分流，避免把流式 YAML 当作严格 JSON。
            if (frames.Count == 1 && parser.Current is NodeEvent or AnchorAlias)
            {
                var scalarValue = (parser.Current as Scalar)?.Value;
                if (rootKey == null) rootKey = scalarValue ?? "";
                else
                {
                    if (rootKey == "openapi") openApi = scalarValue;
                    rootKey = null;
                }
            }
            switch (parser.Current)
            {
                case DocumentStart:
                    if (++documents > 1) throw Invalid();
                    break;
                case MappingStart or SequenceStart:
                    var start = (NodeEvent)parser.Current;
                    Declare(start.Anchor);
                    Count(1);
                    if (frames.Count >= MaximumDepth) throw Invalid();
                    frames.Push(new Frame(start.Anchor));
                    break;
                case MappingEnd or SequenceEnd:
                    if (frames.Count == 0) throw Invalid();
                    var frame = frames.Pop();
                    Complete(frame.Anchor, new Shape(frame.Nodes, frame.Height));
                    break;
                case Scalar scalar:
                    Declare(scalar.Anchor);
                    Count(1);
                    Complete(scalar.Anchor, new Shape(1, 0));
                    break;
                case AnchorAlias alias:
                    // 只引用已完成的结构，避免循环、前向引用或无界展开。
                    if (!anchors.TryGetValue(alias.Value, out var shape) || frames.Count + shape.Height > MaximumDepth)
                        throw Invalid();
                    Count(shape.Nodes);
                    Complete(null, shape);
                    break;
            }
        }
        if (documents != 1 || frames.Count != 0) throw Invalid();
        return openApi;

        void Declare(string? anchor)
        {
            if (!string.IsNullOrEmpty(anchor) && !declaredAnchors.Add(anchor)) throw Invalid();
        }

        void Count(int count)
        {
            if (count > MaximumNodes - nodes) throw Invalid();
            nodes += count;
        }

        void Complete(string? anchor, Shape shape)
        {
            if (!string.IsNullOrEmpty(anchor)) anchors.Add(anchor, shape);
            if (frames.TryPeek(out var parent))
            {
                parent.Nodes += shape.Nodes;
                parent.Height = Math.Max(parent.Height, 1 + shape.Height);
            }
        }
    }

    private static InvalidDataException Invalid() => new("Document structure exceeds supported parsing limits.");

    private readonly record struct Shape(int Nodes, int Height);

    private sealed class Frame(string? anchor)
    {
        internal string? Anchor { get; } = anchor;
        internal int Nodes { get; set; } = 1;
        internal int Height { get; set; } = 1;
    }
}
