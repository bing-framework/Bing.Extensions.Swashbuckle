using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SdkNumber.Wire;

/// <summary>A generated schema plan. Distribute the plan with its matching generated DTOs.</summary>
public sealed class NumberPlan
{
    public int Version { get; set; }
    public string Contract { get; set; } = "";
    public string SourceSha256 { get; set; } = "";
    public string MappingSha256 { get; set; } = "";
    public string ViewSha256 { get; set; } = "";
    public Dictionary<string, NumberSchema> Schemas { get; set; } = new(StringComparer.Ordinal);
    public List<NumberOperation> Operations { get; set; } = new();
    public NumberBudgets Budgets { get; set; } = new();
    public static NumberPlan Load(string json)
    {
        var plan = JsonSerializer.Deserialize<NumberPlan>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new NumberWireException("Missing number wire plan");
        plan.Validate();
        return plan;
    }
    internal void Validate()
    {
        if (Version is not (1 or 2) || Contract != "original-number-wire-client-adapter") throw new NumberWireException("Unsupported number wire plan");
        if (Budgets.MaxBodyBytes is < 1 or > 1048576 || Budgets.MaxDepth is < 1 or > 64 || Budgets.MaxTokens is < 1 or > 100000
            || Budgets.MaxNumberChars is < 1 or > 256 || Budgets.MaxExponent is < 1 or > 256)
            throw new NumberWireException("Plan budgets must be positive and cannot exceed the version 1 runtime ceilings");
    }
}

public sealed class NumberDiscriminator
{
    public string PropertyName { get; set; } = "";
    public Dictionary<string, NumberSchema> Mapping { get; set; } = new(StringComparer.Ordinal);
}

public sealed class NumberSchema
{
    public NumberDiscriminator? Discriminator { get; set; }
    public string? Kind { get; set; }
    public bool Nullable { get; set; }
    public string? Ref { get; set; }
    public string? Type { get; set; }
    public Dictionary<string, string> Properties { get; set; } = new(StringComparer.Ordinal);
    public List<string> Required { get; set; } = new();
    public List<string>? RequiredRequest { get; set; }
    public List<string>? RequiredResponse { get; set; }
    public List<string> OmitRequest { get; set; } = new();
    public List<string> OmitResponse { get; set; } = new();
    public string? Items { get; set; }
    public string? AdditionalProperties { get; set; }
    public string? Minimum { get; set; }
    public string? Maximum { get; set; }
    public bool ExclusiveMinimum { get; set; }
    public bool ExclusiveMaximum { get; set; }
    public string? MultipleOf { get; set; }
    public List<string?>? Enum { get; set; }
}

public sealed class NumberOperation
{
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public List<string>? PathParameters { get; set; }
    public string? RequestSchema { get; set; }
    public bool RequestRequired { get; set; } = true;
    public Dictionary<string, string?> Responses { get; set; } = new(StringComparer.Ordinal);
}

public sealed class NumberBudgets
{
    public int MaxBodyBytes { get; set; } = 1048576;
    public int MaxDepth { get; set; } = 64;
    public int MaxTokens { get; set; } = 100000;
    public int MaxNumberChars { get; set; } = 256;
    public int MaxExponent { get; set; } = 256;
}

public sealed class NumberWireException : Exception
{
    public NumberWireException(string message) : base(message) { }
    public NumberWireException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Rewrites only planned leaves; all exact arithmetic uses BigInteger coefficient/exponent.</summary>
public static class NumberCodec
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Numeric = new(@"\A(-?)(0|[1-9][0-9]*)(?:\.([0-9]+))?(?:[eE]([+-]?[0-9]+))?\z", RegexOptions.CultureInvariant);
    private static readonly BigInteger DecimalMax = BigInteger.Parse("79228162514264337593543950335", CultureInfo.InvariantCulture);

    public static string Rewrite(string source, NumberPlan plan, string schemaPointer, bool request)
    {
        plan.Validate();
        try
        {
            var bytes = Utf8.GetBytes(source);
            if (bytes.Length > plan.Budgets.MaxBodyBytes) throw new NumberWireException("JSON body exceeds the byte budget");
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = plan.Budgets.MaxDepth, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            var count = 0;
            ValidateJson(document.RootElement, plan.Budgets, ref count, 0);
            using var output = new MemoryStream();
            using (var writer = new Utf8JsonWriter(output))
                Write(writer, document.RootElement, plan, schemaPointer, request, 0, "$");
            if (output.Length > plan.Budgets.MaxBodyBytes) throw new NumberWireException("Rewritten JSON body exceeds the byte budget");
            return Utf8.GetString(output.ToArray());
        }
        catch (JsonException error) { throw new NumberWireException("Invalid JSON body", error); }
        catch (EncoderFallbackException error) { throw new NumberWireException("Invalid Unicode JSON body", error); }
    }

    private static void ValidateJson(JsonElement value, NumberBudgets budgets, ref int count, int depth)
    {
        if (depth > budgets.MaxDepth || ++count > budgets.MaxTokens) throw new NumberWireException("JSON depth/token budget exceeded");
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var member in value.EnumerateObject())
                {
                    if (++count > budgets.MaxTokens) throw new NumberWireException("JSON token budget exceeded");
                    if (!keys.Add(member.Name)) throw new NumberWireException("Duplicate JSON key: " + member.Name);
                    ValidateJson(member.Value, budgets, ref count, depth + 1);
                }
                break;
            case JsonValueKind.Array:
                foreach (var entry in value.EnumerateArray()) ValidateJson(entry, budgets, ref count, depth + 1);
                break;
            case JsonValueKind.Number:
                Exact.Parse(value.GetRawText(), budgets);
                break;
        }
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value, NumberPlan plan, string? pointer, bool request, int depth, string at)
    {
        if (depth > plan.Budgets.MaxDepth) throw new NumberWireException("Schema/reference depth budget exceeded");
        if (pointer is null || !plan.Schemas.TryGetValue(pointer, out var schema))
        {
            // Raw numbers are never read through double/decimal, including unselected values.
            writer.WriteRawValue(value.GetRawText());
            return;
        }
        if (schema.Ref is not null) { Write(writer, value, plan, schema.Ref, request, depth + 1, at); return; }
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (!schema.Nullable || (schema.Enum is not null && !schema.Enum.Contains(null))) throw new NumberWireException("Non-nullable or enum null at " + at);
            writer.WriteNullValue(); return;
        }
        if (schema.Kind is not null)
        {
            if (value.ValueKind != (request ? JsonValueKind.String : JsonValueKind.Number))
                throw new NumberWireException("Selected " + (request ? "request leaf requires a string" : "response leaf requires a number") + " token at " + at);
            var text = Validate(request ? value.GetString()! : value.GetRawText(), schema, plan.Budgets, at);
            if (request) writer.WriteRawValue(text); else writer.WriteStringValue(text);
            return;
        }
        if (schema.Type == "object")
        {
            if (value.ValueKind != JsonValueKind.Object) throw new NumberWireException("Expected object at " + at);
            var union = schema;
            if (union.Discriminator is { } dispatch)
            {
                if (!value.TryGetProperty(dispatch.PropertyName, out var tag) || tag.ValueKind != JsonValueKind.String
                    || !dispatch.Mapping.TryGetValue(tag.GetString()!, out schema))
                    throw new NumberWireException("Missing or unknown discriminator at " + at + "/" + dispatch.PropertyName);
            }
            var required = (request ? schema.RequiredRequest : schema.RequiredResponse) ?? schema.Required;
            var omitted = request ? schema.OmitRequest : schema.OmitResponse;
            foreach (var key in required)
                if (!value.TryGetProperty(key, out _)) throw new NumberWireException("Missing required property at " + at + "/" + key);
            writer.WriteStartObject();
            foreach (var member in value.EnumerateObject())
            {
                if (omitted.Contains(member.Name)) continue;
                if (union.Discriminator != null && union.Properties.ContainsKey(member.Name) && !schema.Properties.ContainsKey(member.Name))
                {
                    // The shared generated DTO can serialize unused optional properties as null.
                    if (request && member.Value.ValueKind == JsonValueKind.Null) continue;
                    throw new NumberWireException("Inactive branch property at " + at + "/" + member.Name);
                }
                writer.WritePropertyName(member.Name);
                Write(writer, member.Value, plan, schema.Properties.TryGetValue(member.Name, out var target) ? target : schema.AdditionalProperties, request, depth + 1, at + "/" + member.Name);
            }
            writer.WriteEndObject(); return;
        }
        if (schema.Type == "array")
        {
            if (value.ValueKind != JsonValueKind.Array) throw new NumberWireException("Expected array at " + at);
            writer.WriteStartArray();
            var index = 0;
            foreach (var entry in value.EnumerateArray()) Write(writer, entry, plan, schema.Items, request, depth + 1, at + "/" + index++);
            writer.WriteEndArray(); return;
        }
        throw new NumberWireException("Unsupported plan schema at " + pointer);
    }

    private static string Validate(string text, NumberSchema schema, NumberBudgets budget, string at)
    {
        var value = Exact.Parse(text, budget);
        string maximum, minimum;
        switch (schema.Kind)
        {
            case "int64": maximum = "9223372036854775807"; minimum = "-9223372036854775808"; break;
            case "uint64": maximum = "18446744073709551615"; minimum = "0"; break;
            case "decimal": maximum = "79228162514264337593543950335"; minimum = "-" + maximum; break;
            default: throw new NumberWireException("Unknown numeric kind");
        }
        Exact Bound(string token) => Exact.Parse(token, budget);
        if (value.Compare(Bound(minimum)) < 0 || value.Compare(Bound(maximum)) > 0) throw new NumberWireException("Out-of-range " + schema.Kind + " at " + at);
        if (schema.Kind != "decimal" && value.Exponent < 0) throw new NumberWireException("Expected integral value at " + at);
        if (schema.Kind == "decimal" && (value.Exponent < -28 || BigInteger.Abs(value.Coefficient) * Pow10(Math.Max(0, value.Exponent)) > DecimalMax))
            throw new NumberWireException("Value is not exactly representable by System.Decimal at " + at);
        if (schema.Minimum is not null)
        {
            var relation = value.Compare(Bound(schema.Minimum));
            if (relation < 0 || (relation == 0 && schema.ExclusiveMinimum)) throw new NumberWireException("minimum violated at " + at);
        }
        if (schema.Maximum is not null)
        {
            var relation = value.Compare(Bound(schema.Maximum));
            if (relation > 0 || (relation == 0 && schema.ExclusiveMaximum)) throw new NumberWireException("maximum violated at " + at);
        }
        if (schema.MultipleOf is not null)
        {
            var divisor = Bound(schema.MultipleOf);
            var exponent = Math.Min(value.Exponent, divisor.Exponent);
            if (divisor.Coefficient <= 0 || value.Coefficient * Pow10(value.Exponent - exponent) %
                (divisor.Coefficient * Pow10(divisor.Exponent - exponent)) != 0) throw new NumberWireException("multipleOf violated at " + at);
        }
        if (schema.Enum is not null && !schema.Enum.Any(item => item is not null && value.Compare(Bound(item)) == 0)) throw new NumberWireException("enum violated at " + at);
        return value.Canonical();
    }

    private static BigInteger Pow10(int exponent)
    {
        if (exponent is < 0 or > 1024) throw new NumberWireException("Arithmetic exponent exceeds the budget");
        return BigInteger.Pow(10, exponent);
    }

    private readonly struct Exact
    {
        public readonly BigInteger Coefficient;
        public readonly int Exponent;
        private Exact(BigInteger coefficient, int exponent) { Coefficient = coefficient; Exponent = exponent; }
        public static Exact Parse(string text, NumberBudgets budget)
        {
            if (text.Length > budget.MaxNumberChars) throw new NumberWireException("Number token exceeds the character budget");
            var match = Numeric.Match(text);
            if (!match.Success) throw new NumberWireException("Expected JSON numeric text without whitespace: " + text[..Math.Min(80, text.Length)]);
            var exponentValue = BigInteger.Parse(match.Groups[4].Success ? match.Groups[4].Value : "0", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (exponentValue < -budget.MaxExponent || exponentValue > budget.MaxExponent) throw new NumberWireException("Numeric exponent exceeds the budget");
            var exponent = (int)exponentValue - match.Groups[3].Value.Length;
            var coefficient = BigInteger.Parse(match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (coefficient == 0) return new Exact(BigInteger.Zero, 0);
            while (coefficient % 10 == 0) { coefficient /= 10; exponent++; }
            return new Exact(coefficient, exponent);
        }
        public int Compare(Exact other)
        {
            var exponent = Math.Min(Exponent, other.Exponent);
            return (Coefficient * Pow10(Exponent - exponent)).CompareTo(other.Coefficient * Pow10(other.Exponent - exponent));
        }
        public string Canonical()
        {
            if (Coefficient == 0) return "0";
            var sign = Coefficient < 0 ? "-" : "";
            var digits = BigInteger.Abs(Coefficient).ToString(CultureInfo.InvariantCulture);
            if (Exponent >= 0) return sign + digits + new string('0', Exponent);
            var point = digits.Length + Exponent;
            return sign + (point > 0 ? digits[..point] + "." + digits[point..] : "0." + new string('0', -point) + digits);
        }
    }
}

internal sealed class NumberRoutes
{
    private static readonly Regex Parameter = new(@"\A\{([A-Za-z0-9_~-]+)\}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Value = new(@"\A(?:[A-Za-z0-9._~-]|[^\x00-\x9f\s\ufeff])+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Literal = new(@"\A(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|[^\x00-\x9f\s\ufeff])*\z", RegexOptions.CultureInvariant);
    private static readonly Regex AbsoluteUrl = new(@"\Ahttps?://[^/?#]+(?<path>/[^?#]*)?(?:\?[^#]*)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private readonly List<Route> _routes = new();
    private sealed record Route(NumberOperation Operation, string?[] Segments, bool Template);

    public NumberRoutes(NumberPlan plan)
    {
        var identities = new HashSet<(string, string)>();
        foreach (var operation in plan.Operations)
        {
            if (operation.Method is not ("GET" or "PUT" or "POST" or "DELETE" or "OPTIONS" or "HEAD" or "PATCH" or "TRACE"))
                throw new NumberWireException("Unsupported operation method in number wire plan");
            var (segments, names) = Parse(operation.Path, true);
            if ((names.Count == 0 && operation.PathParameters is { Count: > 0 }) ||
                (names.Count > 0 && (operation.PathParameters is null || !names.SequenceEqual(operation.PathParameters, StringComparer.Ordinal))))
                throw new NumberWireException("Plan pathParameters must match distinct whole-segment template parameters");
            if (names.Count == 0 && !identities.Add((operation.Method, string.Join("/", segments))))
                throw new NumberWireException("Duplicate operation method/path identity");
            var route = new Route(operation, segments, names.Count > 0);
            foreach (var other in _routes.Where(entry => entry.Template && route.Template))
            {
                if (other.Segments.SequenceEqual(segments, StringComparer.Ordinal) &&
                    !other.Operation.PathParameters!.SequenceEqual(names, StringComparer.Ordinal))
                    throw new NumberWireException("Identical template hierarchies cannot use different parameter names");
                if (other.Operation.Method == operation.Method && Overlap(other.Segments, segments))
                    throw new NumberWireException("Overlapping operation path templates");
            }
            _routes.Add(route);
        }
    }

    public NumberOperation Match(HttpRequestMessage request)
    {
        var uri = request.RequestUri;
        if (uri is null || !uri.IsAbsoluteUri) throw new NumberWireException("An absolute application URL is required");
        var match = AbsoluteUrl.Match(uri.OriginalString);
        if (!match.Success) throw new NumberWireException("An unambiguous HTTP application URL without fragments is required");
        var path = match.Groups["path"].Success ? match.Groups["path"].Value : "/";
        var (segments, _) = Parse(path, false);
        if (path != uri.AbsolutePath && !segments.SequenceEqual(Parse(uri.AbsolutePath, false).Segments, StringComparer.Ordinal))
            throw new NumberWireException("Application paths must not change during URI normalization");
        var concrete = _routes.Where(entry => !entry.Template && entry.Segments.SequenceEqual(segments, StringComparer.Ordinal)).ToArray();
        // A concrete path claims the path for every method, including undeclared methods.
        var candidates = concrete.Length > 0 ? concrete : _routes.Where(entry => entry.Template && Matches(entry.Segments, segments));
        return candidates.FirstOrDefault(entry => entry.Operation.Method == request.Method.Method)?.Operation
            ?? throw new NumberWireException("Request method/full application path is not declared in the number wire plan");
    }

    private static (string?[] Segments, List<string> Names) Parse(string path, bool template)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.Contains("//", StringComparison.Ordinal))
            throw new NumberWireException("Unambiguous absolute application paths are required");
        var segments = path[1..].Split('/').Cast<string?>().ToArray();
        var names = new List<string>();
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index]!;
            if (segment.Contains('{') || segment.Contains('}'))
            {
                var match = Parameter.Match(segment);
                if (!template || !match.Success || names.Contains(match.Groups[1].Value, StringComparer.Ordinal))
                    throw new NumberWireException("Use distinct whole-segment path template parameters");
                names.Add(match.Groups[1].Value); segments[index] = null;
            }
            else
            {
                // Split before decoding. Invalid escapes and double encodings leave a forbidden '%'.
                var literal = Uri.UnescapeDataString(segment);
                if (literal is "." or ".." || !Literal.IsMatch(literal))
                    throw new NumberWireException("Invalid application path segment");
                segments[index] = literal;
            }
        }
        return (segments, names);
    }

    private static bool Matches(string?[] template, string?[] path) => template.Length == path.Length && template.Zip(path).All(pair =>
        pair.First is null ? Value.IsMatch(pair.Second!) : pair.First == pair.Second);

    private static bool Overlap(string?[] left, string?[] right) => left.Length == right.Length && left.Zip(right).All(pair =>
        pair.First is null ? pair.Second is null || Value.IsMatch(pair.Second) : pair.Second is null ? Value.IsMatch(pair.First) : pair.First == pair.Second);
}

/// <summary>Install outside wire capture: HttpClient -> NumberWireHandler -> capture -> transport.</summary>
public sealed class NumberWireHandler : DelegatingHandler
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly NumberPlan _plan;
    private readonly NumberRoutes _routes;
    public NumberWireHandler(NumberPlan plan, HttpMessageHandler innerHandler) : base(innerHandler) { plan.Validate(); _plan = plan; _routes = new NumberRoutes(plan); }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operation = _routes.Match(request);
        if (operation.RequestSchema is not null)
        {
            if (request.Content is null)
            {
                if (operation.RequestRequired) throw new NumberWireException("Affected request requires a JSON body");
            }
            else await Replace(request.Content, operation.RequestSchema, true, content => request.Content = content, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var pointer = operation.Responses.TryGetValue(((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), out var declared)
            ? declared : operation.Responses.GetValueOrDefault("default");
        if (pointer is null) return response;
        try
        {
            await Replace(response.Content, pointer, false, content => response.Content = content, cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch { response.Dispose(); throw; }
    }

    private async Task Replace(HttpContent source, string pointer, bool request, Action<HttpContent> assign, CancellationToken cancellationToken)
    {
        if (!string.Equals(source.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)) throw new NumberWireException("Affected body must use application/json");
        if (source.Headers.ContentLength > _plan.Budgets.MaxBodyBytes) throw new NumberWireException("JSON body exceeds the byte budget");
        var charset = source.Headers.ContentType?.CharSet?.Trim('"');
        if (!string.IsNullOrEmpty(charset) && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) throw new NumberWireException("Affected body must use UTF-8");
        var stream = await source.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        for (;;)
        {
            var count = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            if (buffer.Length + count > _plan.Budgets.MaxBodyBytes) throw new NumberWireException("JSON body exceeds the byte budget");
            buffer.Write(chunk, 0, count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        string text;
        try { text = Utf8.GetString(buffer.ToArray()); }
        catch (DecoderFallbackException error) { throw new NumberWireException("Invalid UTF-8 JSON body", error); }
        var result = NumberCodec.Rewrite(text, _plan, pointer, request);
        cancellationToken.ThrowIfCancellationRequested();
        var replacement = new ByteArrayContent(Utf8.GetBytes(result));
        foreach (var header in source.Headers)
            if (!header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) && !header.Key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase))
                replacement.Headers.TryAddWithoutValidation(header.Key, header.Value);
        assign(replacement);
        source.Dispose();
    }
}
