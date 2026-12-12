using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SdkPrecision.Generated;

if (args.Length != 2) throw new ArgumentException("Usage: SdkPrecision.CSharp <base-url> <report-path>");
var cases = new List<string>();
var capture = new WireCapture();
using var http = new HttpClient(capture) { BaseAddress = new Uri(args[0]), Timeout = TimeSpan.FromSeconds(10) };
var client = new ExactClient(http);
var signedValues = new[]
{
    "9007199254740990", "9007199254740991", "9007199254740992", "9007199254740993",
    "-9007199254740990", "-9007199254740991", "-9007199254740992", "-9007199254740993",
    "-9223372036854775808", "9223372036854775807"
};
string? failure = null;
try
{
    Check(typeof(ExactPayload).GetProperty(nameof(ExactPayload.Signed))!.PropertyType == typeof(string), "Signed SDK field is not string");
    Check(typeof(ExactPayload).GetProperty(nameof(ExactPayload.Kind))!.PropertyType == typeof(string), "Enum SDK field is not string");
    Check(typeof(PrecisionError).GetProperty(nameof(PrecisionError.Code))!.PropertyType == typeof(string), "Error SDK field is not string");
    cases.Add("generated-string-field-types");
    foreach (var (signed, index) in signedValues.Select((value, index) => (value, index)))
    {
        var payload = Payload(signed, index % 2 == 0 ? null : signed);
        var result = await client.EchoAsync(payload);
        CheckPayload(result, payload);
        CheckWire(capture.Exchanges[^1], payload);
        cases.Add("roundtrip:" + signed);
    }
    var errorPayload = Payload("-9223372036854775808", "9223372036854775807");
    errorPayload.ForceError = true;
    try { await client.EchoAsync(errorPayload); throw new Exception("Expected typed 400"); }
    catch (ApiException<PrecisionError> error)
    {
        Check(error.StatusCode == 400 && error.Result.Code == "9223372036854775807", "Typed error code lost precision");
        Check(error.Result.Detail?.Amount == errorPayload.Amount && error.Result.Detail.Signed == errorPayload.Signed
            && error.Result.Detail.Unsigned == errorPayload.Unsigned && error.Result.Detail.Kind == errorPayload.Kind
            && error.Result.Detail.NullableSigned == errorPayload.NullableSigned, "Typed error detail lost precision");
        Check(error.Result.Detail!.SignedValues!.SequenceEqual(errorPayload.SignedValues), "Error array changed");
        Check(error.Result.Detail.AmountsByKey!["fraction"] == errorPayload.AmountsByKey["fraction"], "Error dictionary changed");
        using var wire = JsonDocument.Parse(capture.Exchanges[^1].Response);
        Check(wire.RootElement.GetProperty("code").ValueKind == JsonValueKind.String, "Error wire code is numeric");
        CheckElement(wire.RootElement.GetProperty("detail"), errorPayload);
        cases.Add("typed-error-400-exact-code-and-detail");
    }

    var validJson = JsonSerializer.Serialize(Payload("9223372036854775807", null), new JsonSerializerOptions(JsonSerializerDefaults.Web));
    var invalid = new List<(string Field, string Token, string Name)>
    {
        ("signed", "9223372036854775807", "number-token-signed"),
        ("unsigned", "18446744073709551615", "number-token-unsigned"),
        ("amount", "12345678901234567890123456.78", "number-token-decimal"),
        ("kind", "9223372036854775807", "number-token-enum"),
        ("nullableSigned", "1", "number-token-nullable"),
        ("signedValues", "[9007199254740993]", "number-token-array"),
        ("amountsByKey", "{\"fraction\":12345678901234567890123456.78}", "number-token-dictionary")
    };
    foreach (var value in new[] { "9223372036854775808", "-9223372036854775809", "+1", "01", "-0", "1.0", "1e3", "1\n", " 1" })
        invalid.Add(("signed", JsonSerializer.Serialize(value), "invalid-signed:" + value.Replace("\n", "\\n")));
    foreach (var value in new[] { "18446744073709551616", "-1", "01" })
        invalid.Add(("unsigned", JsonSerializer.Serialize(value), "invalid-unsigned:" + value));
    foreach (var value in new[] { "79228162514264337593543950336", "0.00000000000000000000000000001", "7.92281625142643375935439503351", "1e3", ".5", "1.", "+1", "01.5" })
        invalid.Add(("amount", JsonSerializer.Serialize(value), "invalid-decimal:" + value));
    foreach (var value in new[] { "1", "9223372036854775807\n", "00" })
        invalid.Add(("kind", JsonSerializer.Serialize(value), "outside-enum:" + value.Replace("\n", "\\n")));
    foreach (var item in invalid)
    {
        using var original = JsonDocument.Parse(validJson);
        var fields = original.RootElement.EnumerateObject().Select(property =>
            JsonSerializer.Serialize(property.Name) + ":" + (property.Name == item.Field ? item.Token : property.Value.GetRawText()));
        using var response = await http.PostAsync("v2/exact/echo", new StringContent("{" + string.Join(",", fields) + "}", Encoding.UTF8, "application/json"));
        Check(response.StatusCode == HttpStatusCode.BadRequest, "API accepted " + item.Name);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Check(body.RootElement.GetProperty("code").GetString() == "9223372036854775807", "400 numeric code changed");
        cases.Add(item.Name);
    }
}
catch (Exception error)
{
    failure = error.ToString();
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(new
{
    status = failure is null ? "PASS" : "FAIL", runtime = RuntimeInformation.FrameworkDescription,
    passed = cases.Count, cases, failure, exchanges = capture.Exchanges
}, new JsonSerializerOptions { WriteIndented = true }));
if (failure is null) Console.WriteLine("SDK_PRECISION_CSHARP_PASS " + cases.Count);

ExactPayload Payload(string signed, string? nullable) => new()
{
    Signed = signed, Unsigned = "18446744073709551615", Amount = "12345678901234567890123456.78",
    Kind = signed.StartsWith('-') ? "-9223372036854775808" : "9223372036854775807",
    NullableSigned = nullable, SignedValues = signedValues,
    AmountsByKey = new Dictionary<string, string>
    {
        ["fraction"] = "-12345678901234567890123456.78", ["max"] = "79228162514264337593543950335",
        ["min"] = "-79228162514264337593543950335", ["tiny"] = "0.0000000000000000000000000001"
    }
};

static void CheckPayload(ExactPayload result, ExactPayload expected)
{
    Check(result.Signed == expected.Signed && result.Unsigned == expected.Unsigned && result.Amount == expected.Amount
        && result.Kind == expected.Kind && result.NullableSigned == expected.NullableSigned, "Scalar string changed");
    Check(result.SignedValues.SequenceEqual(expected.SignedValues), "String array changed");
    Check(result.AmountsByKey.Count == expected.AmountsByKey.Count && expected.AmountsByKey.All(pair => result.AmountsByKey[pair.Key] == pair.Value), "String dictionary changed");
}

static void CheckWire(WireExchange exchange, ExactPayload expected)
{
    Check(exchange.Status == 200, "Roundtrip HTTP status changed");
    using var request = JsonDocument.Parse(exchange.Request);
    using var response = JsonDocument.Parse(exchange.Response);
    CheckElement(request.RootElement, expected);
    CheckElement(response.RootElement, expected);
}

static void CheckElement(JsonElement wire, ExactPayload expected)
{
    foreach (var pair in new Dictionary<string, string>
    {
        ["signed"] = expected.Signed, ["unsigned"] = expected.Unsigned, ["amount"] = expected.Amount, ["kind"] = expected.Kind
    })
        Check(wire.GetProperty(pair.Key).ValueKind == JsonValueKind.String && wire.GetProperty(pair.Key).GetString() == pair.Value, "Wire string changed: " + pair.Key);
    if (expected.NullableSigned is not null)
        Check(wire.GetProperty("nullableSigned").GetString() == expected.NullableSigned, "Nullable wire string changed");
    else
        Check(!wire.TryGetProperty("nullableSigned", out var nullable) || nullable.ValueKind == JsonValueKind.Null, "Nullable null changed");
    Check(wire.GetProperty("signedValues").EnumerateArray().All(value => value.ValueKind == JsonValueKind.String), "Array contains a number token");
    Check(wire.GetProperty("signedValues").EnumerateArray().Select(value => value.GetString()).SequenceEqual(expected.SignedValues), "Wire array changed");
    foreach (var pair in expected.AmountsByKey)
        Check(wire.GetProperty("amountsByKey").GetProperty(pair.Key).ValueKind == JsonValueKind.String
            && wire.GetProperty("amountsByKey").GetProperty(pair.Key).GetString() == pair.Value, "Wire dictionary changed");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class WireCapture : DelegatingHandler
{
    public List<WireExchange> Exchanges { get; } = new();
    public WireCapture() : base(new HttpClientHandler()) { }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var response = await base.SendAsync(request, cancellationToken);
        Exchanges.Add(new WireExchange(body, await response.Content.ReadAsStringAsync(cancellationToken), (int)response.StatusCode));
        return response;
    }
}

sealed record WireExchange(string Request, string Response, int Status);
