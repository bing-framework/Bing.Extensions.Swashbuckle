using System.Text.Json;
using Bing.Generated.Errors31;

internal static class ErrorResponses
{
    private const string Missing = """{ "title": "找不到记录", "status": 410, "traceId": "abc" }""";
    private const string Validation = """{"title":"Invalid","errors":{"page":["min","max"]}}""";
    private const string Unknown = """{"kind":"future","detail":"retry"}""";
    private const string Proxy = """{"title":"proxy"}""";

    public static void Map(WebApplication app)
    {
        app.MapGet("/sdk/errors/{kind}", (string kind, HttpResponse response) =>
        {
            response.Headers["X-Trace-Id"] = "trace-" + kind;
            return kind switch
            {
                "ok" => Results.NoContent(),
                "validation" => Problem(400, Validation),
                "missing" => Problem(404, Missing),
                "limit" => Problem(409, """{"remaining":7,"kind":"limit"}"""),
                "version" => Problem(409, """{"kind":"version","expected":"v2"}"""),
                "unknown" => Problem(409, Unknown),
                "empty" => Problem(404, ""),
                "malformed" => Problem(404, "{"),
                "proxy" => Results.Text(Proxy, "text/plain", statusCode: 404),
                _ => Results.Text("temporarily unavailable", "text/plain", statusCode: 503)
            };
        });
    }

    private static IResult Problem(int status, string body) =>
        Results.Text(body, "application/problem+json", statusCode: status);

    public static async Task Verify(HttpClient http)
    {
        var client = new ApiClient(http);
        await client.CheckDeliveryAsync("ok");
        async Task<ApiException> Error(string kind, int status, string raw)
        {
            try { await client.CheckDeliveryAsync(kind); }
            catch (ApiException error)
            {
                if (error.StatusCode != status || error.Response != raw || error.Headers["x-trace-id"].Single() != "trace-" + kind)
                    throw new Exception($"Lost HTTP error metadata for {kind}", error);
                return error;
            }
            throw new Exception($"Expected HTTP {status} for {kind}");
        }

        if (await Error("missing", 404, Missing) is not ApiException<ProblemDetails> { Result: { Title: "找不到记录", Status: 410 } })
            throw new Exception("ProblemDetails lost the status reported in the body.");
        if (await Error("validation", 400, Validation) is not ApiException<ValidationProblemDetails> validation ||
            validation.Result.Title != "Invalid" || !validation.Result.Errors["page"].SequenceEqual(["min", "max"]))
            throw new Exception("Validation errors changed.");
        if (await Error("limit", 409, """{"remaining":7,"kind":"limit"}""") is not
            ApiException<DeliveryProblem> { Result: QuotaProblem { Remaining: 7 } } ||
            await Error("version", 409, """{"kind":"version","expected":"v2"}""") is not
            ApiException<DeliveryProblem> { Result: VersionProblem { Expected: "v2" } })
            throw new Exception("Problem discriminator lost.");
        foreach (var error in new[] { await Error("empty", 404, ""), await Error("proxy", 404, Proxy),
                     await Error("offline", 503, "temporarily unavailable") })
            if (error.GetType() != typeof(ApiException) || error.InnerException != null)
                throw new Exception("Expected an untyped HTTP error.", error);
        if ((await Error("unknown", 409, Unknown)).InnerException is not JsonException ||
            (await Error("malformed", 404, "{")).InnerException is not JsonException)
            throw new Exception("Expected the JSON failure to be retained.");
    }
}
