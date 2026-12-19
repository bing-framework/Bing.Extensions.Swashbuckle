using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var requests = 0;
app.MapGet("/health", () => Results.Ok(new { status = "ready" }));
app.MapGet("/stats", () => Results.Json(new { requests = Volatile.Read(ref requests) }));
app.MapPost("/v1/number/items/{id}", async (HttpContext context, string id) =>
{
    Interlocked.Increment(ref requests);
    using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
    if (body.RootElement.TryGetProperty("responseOnly", out _) || body.RootElement.GetProperty("requestOnly").GetInt64() != long.MaxValue)
        return Results.BadRequest();
    context.Response.Headers["X-Number-Wire"] = "native-number";
    context.Response.Headers["X-Path-Id"] = Uri.EscapeDataString(id);
    context.Response.Headers["X-Path-Route"] = "template";
    return Results.Json(new { responseOnly = ulong.MaxValue });
});
app.MapGet("/v1/number/items/{id}", (HttpContext context, string id) =>
{
    Interlocked.Increment(ref requests);
    context.Response.Headers["X-Number-Wire"] = "native-number";
    context.Response.Headers["X-Path-Id"] = Uri.EscapeDataString(id);
    context.Response.Headers["X-Path-Route"] = "template";
    return Results.Json(new { responseOnly = ulong.MaxValue });
});
app.MapPost("/v1/number/items/static", (HttpContext context) =>
{
    Interlocked.Increment(ref requests);
    context.Response.Headers["X-Number-Wire"] = "native-number";
    context.Response.Headers["X-Path-Id"] = "static";
    context.Response.Headers["X-Path-Route"] = "static";
    return Results.Json(new { responseOnly = ulong.MaxValue });
});
app.MapPost("/v1/number/items/static.v1", (HttpContext context) =>
{
    Interlocked.Increment(ref requests);
    context.Response.Headers["X-Number-Wire"] = "native-number";
    context.Response.Headers["X-Path-Id"] = "static.v1";
    context.Response.Headers["X-Path-Route"] = "static";
    return Results.Json(new { responseOnly = ulong.MaxValue });
});
foreach (var route in new[] { "/v1/number/directional", "/v1/number/optional" })
    app.MapPost(route, async (HttpContext context) =>
    {
        Interlocked.Increment(ref requests);
        if (context.Request.ContentLength is > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            if (body.RootElement.TryGetProperty("responseOnly", out _) || body.RootElement.GetProperty("requestOnly").GetInt64() != long.MaxValue)
                return Results.BadRequest();
        }
        else if (context.Request.Path == "/v1/number/directional") return Results.BadRequest();
        context.Response.Headers["X-Number-Wire"] = "native-number";
        return Results.Json(new { responseOnly = ulong.MaxValue });
    });
app.MapPost("/v1/number/echo", async (HttpContext context) =>
{
    Interlocked.Increment(ref requests);
    // These are native long/ulong/decimal DTOs. There is no string-wire conversion on the server.
    var payload = await JsonSerializer.DeserializeAsync<ExactPayload>(context.Request.Body, options, context.RequestAborted);
    if (payload is null) return Results.BadRequest();
    context.Response.Headers["X-Number-Wire"] = "native-number";
    if (payload.ResponseMode == "delay") await Task.Delay(5000, context.RequestAborted);
    if (payload.ResponseMode == "unknown")
    {
        context.Response.StatusCode = 503;
        return Results.Text("{\"signed\":9223372036854775807,\"message\":\"raw-unknown-error\"}", "application/json");
    }
    if (payload.ForceError)
        return Results.Json(new PrecisionError { Code = long.MaxValue, Message = "requested-error", Detail = payload }, statusCode: 400);
    var json = JsonSerializer.Serialize(payload, options);
    string Field(string name, string token)
    {
        using var document = JsonDocument.Parse(json);
        return "{" + string.Join(",", document.RootElement.EnumerateObject().Select(property =>
            JsonSerializer.Serialize(property.Name) + ":" + (property.Name == name ? token : property.Value.GetRawText()))) + "}";
    }
    json = payload.ResponseMode switch
    {
        "equivalent" => Field("signed", payload.Signed + ".0e0"),
        "string-token" => Field("signed", "\"9223372036854775807\""),
        "fraction-int" => Field("signed", "1.5"),
        "range" => Field("signed", "9223372036854775808"),
        "scale" => Field("amount", "1e-29"),
        "coefficient" => Field("amount", "7.92281625142643375935439503351"),
        "enum" => Field("kind", "1"),
        "constraint" => Field("constrainedAmount", "0.15"),
        "null" => Field("signed", "null"),
        "duplicate" => "{\"signed\":1," + json[1..],
        "trailing" => json + " false",
        "escape" => Field("label", "\"\\q\""),
        "exponent" => Field("signed", "1e999999999999999999999999"),
        "malformed" => "{",
        _ => json
    };
    return Results.Text(json, "application/json");
});
await app.RunAsync();

public sealed class ExactPayload
{
    public long Signed { get; set; }
    public ulong Unsigned { get; set; }
    public decimal Amount { get; set; }
    public long Kind { get; set; }
    public long? NullableSigned { get; set; }
    public List<long> SignedValues { get; set; } = new();
    public Dictionary<string, decimal> AmountsByKey { get; set; } = new();
    public decimal ConstrainedAmount { get; set; } = 0.2m;
    public SharedNumeric Shared { get; set; } = new();
    public SharedNumeric OtherShared { get; set; } = new();
    public LedgerChange? Adjustment { get; set; }
    public string Label { get; set; } = "";
    public double Ratio { get; set; } = 1.25;
    public string? ResponseMode { get; set; }
    public bool ForceError { get; set; }
}
public sealed class LedgerChange
{
    public string Kind { get; set; } = "";
    public decimal Delta { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ulong? Revision { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Fee { get; set; }
}
public sealed class SharedNumeric
{
    public long Signed { get; set; }
    public string Label { get; set; } = "";
}
public sealed class PrecisionError
{
    public long Code { get; set; }
    public string Message { get; set; } = "";
    public ExactPayload? Detail { get; set; }
}
