using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
app.MapGet("/health", () => Results.Ok(new { status = "ready" }));
app.MapPost("/v2/exact/echo", async (HttpContext context) =>
{
    try
    {
        var payload = await JsonSerializer.DeserializeAsync<ExactPayload>(context.Request.Body, options, context.RequestAborted);
        if (payload is null || !Valid(payload))
            return Error("Every exact numeric field must be a valid, in-range string token.");
        if (payload.ForceError)
            return Results.Json(new PrecisionError { Code = "9223372036854775807", Message = "requested-error", Detail = payload }, statusCode: 400);
        return Results.Json(payload);
    }
    catch (JsonException)
    {
        return Error("Expected JSON string tokens; JSON number tokens are rejected.");
    }
});
await app.RunAsync();

static IResult Error(string message) => Results.Json(new PrecisionError
{
    Code = "9223372036854775807", Message = message, Detail = null
}, statusCode: 400);

static bool Valid(ExactPayload payload)
{
    return Signed(payload.Signed) && Unsigned(payload.Unsigned) && Amount(payload.Amount)
        && payload.Kind is "-9223372036854775808" or "0" or "9223372036854775807"
        && (payload.NullableSigned is null || Signed(payload.NullableSigned))
        && payload.SignedValues is not null && payload.SignedValues.All(Signed)
        && payload.AmountsByKey is not null && payload.AmountsByKey.Values.All(Amount);
}

static bool Signed(string? value) => value is not null
    && Regex.IsMatch(value, @"\A(0|-?[1-9][0-9]*)\z", RegexOptions.CultureInvariant)
    && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

static bool Unsigned(string? value) => value is not null
    && Regex.IsMatch(value, @"\A(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant)
    && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

static bool Amount(string? value)
{
    if (value is null || !Regex.IsMatch(value, @"\A-?(0|[1-9][0-9]*)(\.[0-9]+)?\z", RegexOptions.CultureInvariant))
        return false;
    // Decimal.TryParse rounds excessive scale, so verify the unscaled integer before parsing.
    var unsigned = value.TrimStart('-');
    var point = unsigned.IndexOf('.');
    var scale = point < 0 ? 0 : unsigned.Length - point - 1;
    var digits = unsigned.Replace(".", "").TrimStart('0');
    if (digits.Length == 0) scale = 0;
    while (scale > 0 && digits.EndsWith('0')) { digits = digits[..^1]; scale--; }
    if (scale > 28 || digits.Length > 29 ||
        (digits.Length == 29 && string.CompareOrdinal(digits, "79228162514264337593543950335") > 0))
        return false;
    return decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out _);
}

public sealed class ExactPayload
{
    public string? Signed { get; set; }
    public string? Unsigned { get; set; }
    public string? Amount { get; set; }
    public string? Kind { get; set; }
    public string? NullableSigned { get; set; }
    public List<string>? SignedValues { get; set; }
    public Dictionary<string, string>? AmountsByKey { get; set; }
    public bool ForceError { get; set; }
}

public sealed class PrecisionError
{
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public ExactPayload? Detail { get; set; }
}
