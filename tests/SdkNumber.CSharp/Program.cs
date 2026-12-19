using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SdkNumber.Generated;
using SdkNumber.Wire;

if (args.Length != 4) throw new ArgumentException("Usage: SdkNumber.CSharp <base-url|--codec> <report> <plan> <vectors>");
var cases = new List<string>();
var planText = await File.ReadAllTextAsync(args[2]);
var plan = NumberPlan.Load(planText);
using var vectors = JsonDocument.Parse(await File.ReadAllTextAsync(args[3]));
var capture = new WireCapture();
string? failure = null;
try
{
    if (args[0] == "--codec") await CodecAsync();
    else await HttpAsync();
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
    mode = args[0] == "--codec" ? "codec" : "http", passed = cases.Count, cases, failure, exchanges = capture.Exchanges
}, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("SDK_NUMBER_CSHARP_" + (failure is null ? "PASS " : "FAIL ") + cases.Count);

string Pointer(string kind) => "/components/schemas/ExactPayload/properties/" + (kind == "int64" ? "signed" : kind == "uint64" ? "unsigned" : "amount");
void Reject(Action action, string name)
{
    var rejected = false;
    try { action(); } catch (NumberWireException) { rejected = true; }
    Check(rejected, "Expected NumberWireException: " + name); cases.Add(name);
}
async Task RejectAsync(Func<Task> action, string name)
{
    var rejected = false;
    try { await action(); } catch (NumberWireException) { rejected = true; }
    Check(rejected, "Expected NumberWireException: " + name); cases.Add(name);
}
async Task CodecAsync()
{
    const string change = "/components/schemas/LedgerChange";
    const string charge = "{\"delta\":\"12345678901234567890.12345678\",\"fee\":\"0.1\",\"kind\":\"charge\"}";
    const string wire = "{\"delta\":12345678901234567890.12345678,\"fee\":0.1,\"kind\":\"charge\"}";
    Check(NumberCodec.Rewrite(charge, plan, change, true) == wire, "Select decimal with discriminator last");
    Check(NumberCodec.Rewrite(wire, plan, change, false) == charge, "Retain exact decimal response");
    cases.Add("tagged-decimal-roundtrip");
    Reject(() => NumberCodec.Rewrite("{\"kind\":\"counter\",\"delta\":\"0.1\",\"revision\":\"1\"}", plan, change, true), "tagged-integer-rejects-fraction");
    Reject(() => NumberCodec.Rewrite("{\"kind\":\"counter\",\"delta\":1}", plan, change, false), "tagged-branch-required");
    Reject(() => NumberCodec.Rewrite("{\"kind\":\"charge\",\"delta\":1,\"fee\":1,\"revision\":7}", plan, change, false), "tagged-inactive-field");
    foreach (var raw in new[] { "{}", "{\"kind\":1}", "{\"kind\":\"unknown\"}" })
        Reject(() => NumberCodec.Rewrite(raw, plan, change, true), "tagged-invalid-discriminator:" + raw);
    const string directional = "/components/schemas/DirectionalPayload";
    Check(NumberCodec.Rewrite("{\"requestOnly\":\"9223372036854775807\",\"responseOnly\":null}", plan, directional, true)
        == "{\"requestOnly\":9223372036854775807}", "Request must omit readOnly, including DTO null placeholders");
    cases.Add("directional-readonly-request-omission");
    Check(NumberCodec.Rewrite("{\"responseOnly\":18446744073709551615,\"requestOnly\":null}", plan, directional, false)
        == "{\"responseOnly\":\"18446744073709551615\"}", "Response must omit writeOnly");
    cases.Add("directional-writeonly-response-omission");
    Reject(() => NumberCodec.Rewrite("{\"responseOnly\":18446744073709551614}", plan, directional, false),
        "response-const-rejects-adjacent-uint64");
    Reject(() => NumberCodec.Rewrite("{}", plan, directional, true), "directional-request-required");
    Reject(() => NumberCodec.Rewrite("{}", plan, directional, false), "directional-response-required");
    foreach (var vector in vectors.RootElement.GetProperty("equivalents").EnumerateArray())
    {
        var text = vector.GetProperty("text").GetString()!;
        var expected = vector.GetProperty("expected").GetString()!;
        var pointer = Pointer(vector.GetProperty("kind").GetString()!);
        Check(NumberCodec.Rewrite(JsonSerializer.Serialize(text), plan, pointer, true) == expected, "Request equivalence: " + text);
        Check(JsonSerializer.Deserialize<string>(NumberCodec.Rewrite(text, plan, pointer, false)) == expected, "Response equivalence: " + text);
        cases.Add("bidirectional-equivalence:" + text);
    }
    foreach (var vector in vectors.RootElement.GetProperty("invalidNumbers").EnumerateArray())
    {
        var text = vector.GetProperty("text").GetString()!;
        var pointer = Pointer(vector.GetProperty("kind").GetString()!);
        Reject(() => NumberCodec.Rewrite(JsonSerializer.Serialize(text), plan, pointer, true), "invalid-sdk-numeric-text:" + text.Replace("\n", "\\n"));
    }
    foreach (var raw in new[] { "{\"x\":1,\"\\u0078\":2}", "{\"x\":\"\\q\"}", "{} false", "01", "NaN", "[1,]", "{\"x\":1,}", "\"unterminated", "1e9999999999999999999999" })
        Reject(() => NumberCodec.Rewrite(raw, plan, "/ordinary", false), "invalid-json:" + raw);
    Reject(() => NumberCodec.Rewrite("[" + new string('1', 257) + "]", plan, "/ordinary", false), "number-token-character-budget");
    Reject(() => NumberCodec.Rewrite(new string('[', 66) + "0" + new string(']', 66), plan, "/ordinary", false), "json-depth-budget");
    Reject(() => NumberCodec.Rewrite("\"" + new string('x', 1048576) + "\"", plan, "/ordinary", false), "json-input-byte-budget");
    var small = NumberPlan.Load(planText); small.Budgets.MaxTokens = 4;
    Reject(() => NumberCodec.Rewrite("[0,0,0,0]", small, "/ordinary", false), "json-token-budget");
    small = NumberPlan.Load(planText); small.Budgets.MaxBodyBytes = 64;
    small.Schemas["/expansion"] = new NumberSchema { Type = "array", Items = Pointer("decimal") };
    Reject(() => NumberCodec.Rewrite("[1e-28,1e-28,1e-28]", small, "/expansion", false), "json-output-byte-budget");
    small = NumberPlan.Load(planText); small.Budgets.MaxExponent = 257;
    Reject(() => NumberCodec.Rewrite("0", small, "/ordinary", false), "plan-cannot-raise-runtime-ceiling");
    Reject(() => NumberCodec.Rewrite("1", plan, Pointer("int64"), true), "selected-request-rejects-number-token");
    Reject(() => NumberCodec.Rewrite("\"1\"", plan, Pointer("int64"), false), "selected-response-rejects-string-token");
    Check(NumberCodec.Rewrite("null", plan, "/components/schemas/ExactPayload/properties/nullableSigned", true) == "null", "Nullable leaf");
    cases.Add("nullable-leaf");
    var ordinary = "{\"signed\":9007199254740993,\"other\":1.234567890123456789e200,\"label\":\"9007199254740993\\n中文😀\"}";
    Check(NumberCodec.Rewrite(ordinary, plan, "/ordinary", false) == ordinary, "Unselected token semantics"); cases.Add("unselected-raw-number-and-unicode");
    var escaped = NumberCodec.Rewrite("{\"\\u0073igned\":9223372036854775807}", plan, "/components/schemas/SharedNumeric", false);
    using (var decoded = JsonDocument.Parse(escaped)) Check(decoded.RootElement.GetProperty("signed").GetString() == "9223372036854775807", "Escaped property name");
    cases.Add("escaped-property-name");
    var dictionary = NumberCodec.Rewrite("{\"精确金额😀\":1e-28,\"a\\\"b\\\\c\":0.1}", plan, "/components/schemas/ExactPayload/properties/amountsByKey", false);
    using (var decoded = JsonDocument.Parse(dictionary)) Check(decoded.RootElement.GetProperty("精确金额😀").GetString() == "0.0000000000000000000000000001" && decoded.RootElement.GetProperty("a\"b\\c").GetString() == "0.1", "Unicode dictionary");
    cases.Add("unicode-and-escaped-dictionary-keys");
    var enumPlan = NumberPlan.Load(planText);
    enumPlan.Schemas["/enum"] = new NumberSchema { Kind = "int64", Nullable = true, Enum = new() { "0", null } };
    Check(NumberCodec.Rewrite("null", enumPlan, "/enum", false) == "null", "Nullable enum null"); cases.Add("nullable-enum-explicit-null");
    Reject(() => NumberCodec.Rewrite("1", enumPlan, "/enum", false), "nullable-enum-rejects-outside-set");
    enumPlan.Schemas["/enum"].Enum = new() { "0" };
    Reject(() => NumberCodec.Rewrite("null", enumPlan, "/enum", false), "nullable-enum-requires-null-member");
    await TransportAsync();
    await PathTransportAsync();
}
async Task PathTransportAsync()
{
    const string directional = "/components/schemas/DirectionalPayload";
    object Route(string path, string method = "POST", string[]? pathParameters = null) => new
    {
        method, path, pathParameters, requestSchema = method == "POST" ? directional : null, requestRequired = true,
        responses = new Dictionary<string, string> { ["200"] = directional }
    };
    NumberPlan WithRoutes(params object[] operations) => NumberPlan.Load(JsonSerializer.Serialize(new
    {
        version = 1, contract = "original-number-wire-client-adapter", schemas = plan.Schemas, budgets = plan.Budgets, operations
    }));
    var template = Route("/dispatch/{id}", pathParameters: new[] { "id" });
    var staticRoute = new { method = "POST", path = "/dispatch/static", requestSchema = (string?)null, responses = new Dictionary<string, string> { ["200"] = directional } };
    var dottedStaticRoute = new { method = "POST", path = "/dispatch/static.v1", requestSchema = (string?)null, responses = new Dictionary<string, string> { ["200"] = directional } };
    // Put the template first so a list-order implementation cannot satisfy static priority.
    var routed = WithRoutes(template, Route("/dispatch/{id}", "GET", new[] { "id" }), staticRoute, dottedStaticRoute,
        Route("/literal/a.b", "GET"), staticRoute with { path = "/dispatch/订单" }, Route("/literal/caf%C3%A9", "GET"),
        Route("/literal/{id}", "GET", new[] { "id" }), Route("/literal/", "GET"));
    var inner = new FakeHandler(async (request, token) =>
    {
        if (request.Content is not null) Check(await request.Content.ReadAsStringAsync(token) == "{\"requestOnly\":9223372036854775807}", "Template request numeric wire");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"responseOnly\":18446744073709551615}", Encoding.UTF8, "application/json") };
    });
    using var http = new HttpClient(new NumberWireHandler(routed, inner));
    StringContent Body() => new("{\"requestOnly\":\"9223372036854775807\"}", Encoding.UTF8, "application/json");
    foreach (var id in new[] { "42", "slug_Ab-~9", "release.v1", "a..b", ".leading", "trailing.", "...", "%61", "a%2Eb", "中文", "café", "%F0%9F%8C%8D" })
    {
        using var response = await http.PostAsync("http://number.test/dispatch/" + id + "?ordinary=query", Body());
        Check(await response.Content.ReadAsStringAsync() == "{\"responseOnly\":\"18446744073709551615\"}", "Template response numeric adaptation");
        cases.Add("path-template-safe-segment:" + id);
    }
    using (var response = await http.PostAsync("http://number.test/dispatch/static", null))
        Check(await response.Content.ReadAsStringAsync() == "{\"responseOnly\":\"18446744073709551615\"}", "Static route selected before template");
    cases.Add("path-static-priority-before-template");
    using (var response = await http.PostAsync("http://number.test/dispatch/static.v1", null))
        Check(await response.Content.ReadAsStringAsync() == "{\"responseOnly\":\"18446744073709551615\"}", "Dotted static route selected before template");
    cases.Add("path-dotted-static-priority-before-template");
    using (var response = await http.PostAsync("http://number.test/dispatch/%e8%ae%a2%e5%8d%95", null))
        Check(await response.Content.ReadAsStringAsync() == "{\"responseOnly\":\"18446744073709551615\"}", "Unicode static priority");
    using (var response = await http.GetAsync("http://number.test/literal/café")) { }
    using (var response = await http.GetAsync("http://number.test/literal/")) { }
    cases.Add("path-trailing-slash-and-template-coexist");
    cases.Add("path-static-equivalent-utf8-spellings");
    using (var response = await http.GetAsync("http://number.test/dispatch/read")) { }
    using (var response = await http.GetAsync("http://number.test/literal/a.b")) { }
    cases.Add("path-method-dispatch-and-legacy-static-plan");
    // Upstream URI normalization can erase dot segments before the adapter sees them.
    var normalized = new Uri(new Uri("http://number.test/dispatch/ignored/../release.v1").AbsoluteUri);
    Check(normalized.OriginalString == "http://number.test/dispatch/release.v1", "Characterize pre-normalized observable URI");
    using (var response = await http.GetAsync(normalized)) { }
    cases.Add("path-pre-normalized-uri-observable-dotted-value");
    var before = inner.Requests;
    foreach (var suffix in new[] { "", ".", "..", "%", "%GG", "%2F", "%5C", "%2e%2e", "a%252Eb", "%C0%AF", "%C2%A0", "%00", "%7Bid%7D", "bad value", "a/b", "a\\b", "a/../good", "a/./good", "good#fragment", "go\nod", "go\tod" })
        await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test/dispatch/" + suffix, Body()); }, "path-unsafe-or-missing-segment:" + suffix.Replace("\n", "_").Replace("\t", "_"));
    await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test/prefix/dispatch/id", Body()); }, "path-template-full-path-required");
    await RejectAsync(async () => { using var response = await http.DeleteAsync("http://number.test/dispatch/id"); }, "path-template-method-required");
    await RejectAsync(async () => { using var response = await http.DeleteAsync("http://number.test/dispatch/release.v1"); }, "path-dotted-template-method-required");
    await RejectAsync(async () => { using var response = await http.GetAsync("http://number.test/dispatch/static"); }, "path-static-method-miss-must-not-fall-through");
    await RejectAsync(async () => { using var response = await http.GetAsync("http://number.test/dispatch/static.v1"); }, "path-dotted-static-method-miss-must-not-fall-through");
    await RejectAsync(async () => { using var response = await http.GetAsync("http://number.test/dispatch/%73tatic"); }, "path-encoded-static-method-miss");
    Check(inner.Requests == before, "Rejected path reached transport"); cases.Add("path-invalid-input-request-count-zero");
    foreach (var pair in new[]
    {
        new[] { Route("/dispatch/订单"), Route("/dispatch/%E8%AE%A2%E5%8D%95") },
        new[] { Route("/dispatch/{id}", pathParameters: new[] { "id" }), Route("/dispatch/{slug}", pathParameters: new[] { "slug" }) },
        new[] { Route("/{entity}/me", pathParameters: new[] { "entity" }), Route("/books/{id}", pathParameters: new[] { "id" }) },
        new[] { Route("/dispatch/{id}", pathParameters: new[] { "id" }), Route("/dispatch/{slug}", "GET", new[] { "slug" }) }
    })
        Reject(() => { using var handler = new NumberWireHandler(WithRoutes(pair), new FakeHandler((_, _) => throw new InvalidOperationException())); }, "path-plan-rejects-overlapping-or-renamed-template");
    foreach (var literal in new[] { "ending.a", "a..b", ".leading", "trailing.", "..." })
        Reject(() => { using var handler = new NumberWireHandler(WithRoutes(Route("/{entity}/" + literal, pathParameters: new[] { "entity" }), Route("/fixed/{id}", pathParameters: new[] { "id" })), new FakeHandler((_, _) => throw new InvalidOperationException())); }, "path-plan-rejects-dotted-template-overlap:" + literal);
    foreach (var invalid in new[]
    {
        Route("/dispatch/{id}"), Route("/dispatch/{id}", pathParameters: new[] { "other" }), Route("/dispatch/{id}", pathParameters: new[] { "id", "id" }),
        Route("/dispatch/prefix-{id}", pathParameters: new[] { "id" }), Route("/dispatch/{id}/{id}", pathParameters: new[] { "id" }), Route("/dispatch/%25"),
        Route("/dispatch/static", pathParameters: new[] { "id" }), Route("/dispatch/{id}", pathParameters: Array.Empty<string>())
    })
        Reject(() => { using var handler = new NumberWireHandler(WithRoutes(invalid), new FakeHandler((_, _) => throw new InvalidOperationException())); }, "path-plan-rejects-invalid-template-metadata-or-literal");
    using (var handler = new NumberWireHandler(WithRoutes(Route("/{entity}/me", "GET", new[] { "entity" }), Route("/books/{id}", pathParameters: new[] { "id" })), new FakeHandler((_, _) => throw new InvalidOperationException()))) { }
    using (var handler = new NumberWireHandler(WithRoutes(Route("/café/{id}", "GET", new[] { "id" }), Route("/caf%C3%A9/{id}", pathParameters: new[] { "id" })), new FakeHandler((_, _) => throw new InvalidOperationException()))) { }
    using (var handler = new NumberWireHandler(WithRoutes(Route("/{entity}/ending;a", pathParameters: new[] { "entity" }), Route("/books/{id}", pathParameters: new[] { "id" })), new FakeHandler((_, _) => throw new InvalidOperationException()))) { }
    using (var handler = new NumberWireHandler(WithRoutes(Route("/{entity}/ending.a", "GET", new[] { "entity" }), Route("/books/{id}", pathParameters: new[] { "id" })), new FakeHandler((_, _) => throw new InvalidOperationException()))) { }
    cases.Add("path-plan-allows-method-and-segment-disjoint-templates");
}
async Task TransportAsync()
{
    var sdk = JsonSerializer.Serialize(Payload("9007199254740993", null), WebJson);
    var wire = NumberCodec.Rewrite(sdk, plan, "/components/schemas/ExactPayload", true);
    var original = new TrackedContent(sdk); original.Headers.ContentType = new("application/json");
    original.Headers.ContentEncoding.Add("gzip"); original.Headers.ContentLength = 999999;
    var responseContent = new TrackedContent(wire); responseContent.Headers.ContentType = new("application/json");
    responseContent.Headers.ContentEncoding.Add("gzip"); responseContent.Headers.Add("X-Business", "preserved");
    var inner = new FakeHandler(async (request, token) =>
    {
        Check(original.Disposed, "Original request content not released");
        Check(!request.Content!.Headers.ContentEncoding.Any(), "Stale request encoding");
        Check(request.Content.Headers.ContentLength == Encoding.UTF8.GetByteCount(await request.Content.ReadAsStringAsync(token)), "Stale request length");
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = responseContent };
        response.Headers.Add("X-Business", "preserved"); return response;
    });
    using (var http = new HttpClient(new NumberWireHandler(plan, inner)))
    using (var response = await http.PostAsync("http://number.test/v1/number/echo", original))
    {
        Check(responseContent.Disposed, "Original response content not released");
        Check(response.StatusCode == HttpStatusCode.OK && response.Headers.GetValues("X-Business").Single() == "preserved", "Response status/business header");
        Check(!response.Content.Headers.ContentEncoding.Any() && response.Content.Headers.GetValues("X-Business").Single() == "preserved", "Response content headers");
        CheckPayload(JsonSerializer.Deserialize<ExactPayload>(await response.Content.ReadAsStringAsync(), WebJson)!, Payload("9007199254740993", null));
    }
    cases.Add("transport-headers-status-and-disposal");
    foreach (var type in new[] { "text/plain", "application/json; charset=latin1" })
    {
        var fake = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(wire, Encoding.UTF8, "application/json") }));
        using var http = new HttpClient(new NumberWireHandler(plan, fake));
        using var content = new StringContent(sdk); content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type);
        await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test/v1/number/echo", content); }, "request-media:" + type);
        Check(fake.Requests == 0, "Invalid request reached transport");
        var badResponse = new TrackedContent(wire); badResponse.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type);
        fake = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = badResponse }));
        using var responseHttp = new HttpClient(new NumberWireHandler(plan, fake));
        await RejectAsync(async () => { using var response = await responseHttp.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json")); }, "response-media:" + type);
        Check(badResponse.Disposed, "Invalid response not disposed");
    }
    var invalidUtf8 = new ByteArrayContent(new byte[] { 0xff }); invalidUtf8.Headers.ContentType = new("application/json");
    using (var http = new HttpClient(new NumberWireHandler(plan, new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = invalidUtf8 })))))
        await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json")); }, "response-invalid-utf8");
    var oversized = new UnknownLengthStream(new byte[1048577]);
    var oversizedContent = new StreamContent(oversized); oversizedContent.Headers.ContentType = new("application/json");
    using (var http = new HttpClient(new NumberWireHandler(plan, new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = oversizedContent })))))
        await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json")); }, "response-stream-without-length-byte-budget");
    Check(oversized.Disposed, "Oversized response stream not disposed");
    var waiting = new WaitingStream();
    var waitingContent = new StreamContent(waiting); waitingContent.Headers.ContentType = new("application/json");
    using (var http = new HttpClient(new NumberWireHandler(plan, new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = waitingContent })))))
    using (var cts = new CancellationTokenSource(10))
    {
        var caught = false;
        try { using var response = await http.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json"), cts.Token); }
        catch (OperationCanceledException) { caught = true; }
        Check(caught && waiting.Disposed, "Cancellation during response read must release content");
    }
    cases.Add("cancellation-during-body-read-releases-content");
    var unmatched = new FakeHandler(async (request, token) =>
    {
        Check(await request.Content!.ReadAsStringAsync(token) == "1", "Unmatched operation rewritten");
        return new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("raw") };
    });
    using (var http = new HttpClient(new NumberWireHandler(plan, unmatched)))
    {
        foreach (var path in new[] { "/v1/number/echo-more", "/prefix/v1/number/echo" })
            await RejectAsync(async () => { using var response = await http.PostAsync("http://number.test" + path, new StringContent("1")); }, "unplanned-full-path:" + path);
        await RejectAsync(async () => { using var get = new HttpRequestMessage(HttpMethod.Get, "http://number.test/v1/number/echo") { Content = new StringContent("1") }; using var result = await http.SendAsync(get); }, "unplanned-method");
        Check(unmatched.Requests == 0, "Unplanned method/path reached transport");
    }
    cases.Add("dispatch-requires-full-path-and-method");
    var unselected = NumberPlan.Load(planText);
    unselected.Operations.Add(new NumberOperation { Method = "POST", Path = "/unselected", Responses = new() { ["502"] = null } });
    using (var http = new HttpClient(new NumberWireHandler(unselected, unmatched)))
    using (var response = await http.PostAsync("http://number.test/unselected", new StringContent("1")))
        Check(await response.Content.ReadAsStringAsync() == "raw", "Explicit unselected operation changed");
    cases.Add("explicitly-planned-unselected-operation");
    var defaultPlan = NumberPlan.Load(planText); defaultPlan.Operations.Single(item => item.Path == "/v1/number/echo").Responses["default"] = "/components/schemas/PrecisionError";
    using (var http = new HttpClient(new NumberWireHandler(defaultPlan, new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent("{\"code\":9223372036854775807,\"message\":\"default\",\"detail\":null}", Encoding.UTF8, "application/json") })))))
    using (var response = await http.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json")))
    { using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); Check(body.RootElement.GetProperty("code").GetString() == "9223372036854775807", "Default status mapping"); }
    cases.Add("declared-default-response-schema");
    var canceled = new FakeHandler((_, _) => throw new InvalidOperationException("Canceled request reached transport"));
    using (var http = new HttpClient(new NumberWireHandler(plan, canceled)))
    using (var cts = new CancellationTokenSource())
    {
        cts.Cancel(); var caught = false;
        try { using var response = await http.PostAsync("http://number.test/v1/number/echo", new StringContent(sdk, Encoding.UTF8, "application/json"), cts.Token); }
        catch (OperationCanceledException) { caught = true; }
        Check(caught && canceled.Requests == 0, "Pre-cancellation propagation");
    }
    cases.Add("cancellation-before-send");
}
async Task HttpAsync()
{
    using var http = new HttpClient(new NumberWireHandler(plan, capture)) { BaseAddress = new Uri(args[0]), Timeout = TimeSpan.FromSeconds(10) };
    var client = new NumberClient(http);
    foreach (var id in new[] { "42", "slug_Ab-~9", "release.v1", "a..b", ".leading", "trailing.", "...", "订单-42.é" })
    {
        var item = await client.ItemAsync(new DirectionalPayload { RequestOnly = "9223372036854775807" }, id);
        var exchange = capture.Exchanges[^1];
        Check(item.ResponseOnly == "18446744073709551615" && item.RequestOnly is null, "Template generated DTO roundtrip");
        var encodedId = Uri.EscapeDataString(id);
        Check(exchange.Path == "/v1/number/items/" + encodedId && exchange.PathId == encodedId && exchange.PathRoute == "template", "Template route/header identity");
        Check(exchange.Request == "{\"requestOnly\":9223372036854775807}" && exchange.Response == "{\"responseOnly\":18446744073709551615}", "Template native numeric wire");
        cases.Add("http-template-generated-client:" + id);
    }
    Check((await client.ReadItemAsync("42")).ResponseOnly == "18446744073709551615" && capture.Exchanges[^1].PathRoute == "template", "Template GET method");
    cases.Add("http-template-get-generated-client");
    Check((await client.ReadItemAsync("release.v1")).ResponseOnly == "18446744073709551615" && capture.Exchanges[^1].PathId == "release.v1", "Dotted template GET method");
    cases.Add("http-dotted-template-get-generated-client");
    Check((await client.StaticItemAsync()).ResponseOnly == "18446744073709551615" && capture.Exchanges[^1].PathRoute == "static" && capture.Exchanges[^1].PathId == "static", "Static route priority");
    Check(capture.Exchanges[^1].Request == "", "Static route must not require the template request body");
    cases.Add("http-static-priority-generated-client");
    Check((await client.DottedStaticItemAsync()).ResponseOnly == "18446744073709551615" && capture.Exchanges[^1].PathRoute == "static" && capture.Exchanges[^1].PathId == "static.v1", "Dotted static route priority");
    Check(capture.Exchanges[^1].Request == "", "Dotted static route must not require the template request body");
    cases.Add("http-dotted-static-priority-generated-client");
    using var pathRawHttp = new HttpClient { BaseAddress = new Uri(args[0]) };
    var pathBefore = capture.Requests;
    var pathServerBefore = await RequestsAsync(pathRawHttp);
    foreach (var id in new[] { "", ".", "..", "a/b", "a%2Fb", "a%2Eb", "a%252Eb", "bad value", "a/../42" })
        await RejectAsync(async () => { await client.ItemAsync(new DirectionalPayload { RequestOnly = "9223372036854775807" }, id); }, "http-template-invalid-id-before-send:" + id);
    await RejectAsync(async () => { await client.ReadItemAsync("static"); }, "http-static-method-miss-does-not-use-template");
    await RejectAsync(async () => { await client.ReadItemAsync("static.v1"); }, "http-dotted-static-method-miss-does-not-use-template");
    Check(capture.Requests == pathBefore && await RequestsAsync(pathRawHttp) == pathServerBefore, "Invalid template variable reached server");
    cases.Add("http-template-invalid-id-server-request-count-zero");
    var directional = await client.DirectionalAsync(new DirectionalPayload { RequestOnly = "9223372036854775807" });
    Check(directional.ResponseOnly == "18446744073709551615" && directional.RequestOnly is null, "Directional generated DTO roundtrip");
    Check(capture.Exchanges[^1].Request == "{\"requestOnly\":9223372036854775807}", "ReadOnly placeholder leaked onto wire");
    cases.Add("http-directional-required-generated-client");
    using (var optionalResponse = await http.PostAsync("v1/number/optional", null))
    using (var optional = JsonDocument.Parse(await optionalResponse.Content.ReadAsStringAsync()))
        Check(optional.RootElement.GetProperty("responseOnly").GetString() == "18446744073709551615", "Absent body must still adapt response");
    cases.Add("http-optional-absent-body-adapted-response");
    Check((await client.OptionalAsync(new DirectionalPayload { RequestOnly = "9223372036854775807" })).ResponseOnly == "18446744073709551615", "Present optional body still adapted");
    cases.Add("http-optional-present-body-generated-client");
    var beforeRequired = capture.Requests;
    await RejectAsync(async () => { using var response = await http.PostAsync("v1/number/directional", null); }, "http-required-body-omission-rejected");
    Check(capture.Requests == beforeRequired, "Missing required body reached server");
    Check(typeof(ExactPayload).GetProperty(nameof(ExactPayload.Signed))!.PropertyType == typeof(string)
        && typeof(ExactPayload).GetProperty(nameof(ExactPayload.Unsigned))!.PropertyType == typeof(string)
        && typeof(ExactPayload).GetProperty(nameof(ExactPayload.Kind))!.PropertyType == typeof(string)
        && typeof(PrecisionError).GetProperty(nameof(PrecisionError.Code))!.PropertyType == typeof(string), "Generated exact DTO field types");
    cases.Add("generated-string-field-types");
    foreach (var change in new[]
    {
        new LedgerChange { Kind = "counter", Delta = "9223372036854775807", Revision = "18446744073709551615", Note = "explicit" },
        new LedgerChange { Kind = "charge", Delta = "12345678901234567890.12345678", Fee = "0.1" }
    })
    {
        var body = Payload("1", null);
        body.Adjustment = change;
        var result = (await client.EchoAsync(body)).Adjustment;
        Check(result?.Kind == change.Kind && result!.Delta == change.Delta && result.Revision == change.Revision
            && result.Fee == change.Fee && result.Note == change.Note, "Tagged DTO did not roundtrip: " + change.Kind);
        foreach (var raw in new[] { capture.Exchanges[^1].Request, capture.Exchanges[^1].Response })
        {
            using var token = JsonDocument.Parse(raw!);
            var obj = token.RootElement.GetProperty("adjustment");
            Check(change.Kind == "counter" ? obj.GetProperty("note").GetString() == "explicit"
                : !obj.TryGetProperty("note", out _), "Branch-only field was lost or leaked");
            Check(obj.GetProperty("delta").GetRawText() == change.Delta, "Tagged delta number token");
            Check(obj.GetProperty(change.Kind == "charge" ? "fee" : "revision").GetRawText() == (change.Fee ?? change.Revision),
                "Branch-only number token");
        }
        cases.Add("http-tagged-" + change.Kind);
    }
    using (var view = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, "internal-dto.openapi.json"))))
    {
        var exampleJson = view.RootElement.GetProperty("paths").GetProperty("/v1/number/echo").GetProperty("post").GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("examples").GetProperty("limits").GetProperty("value").GetRawText();
        var example = JsonSerializer.Deserialize<ExactPayload>(exampleJson, WebJson)!;
        // Supply native server defaults for optional fields omitted by the authored example.
        example.Shared = new() { Signed = "0", Label = "" }; example.OtherShared = new() { Signed = "0", Label = "" };
        example.Label = ""; example.Ratio = 1.25; example.ConstrainedAmount = "0.2";
        CheckPayload(await client.EchoAsync(example), example); CheckWire(capture.Exchanges[^1], example);
    }
    cases.Add("http-projected-openapi-example-with-optional-defaults");
    foreach (var (signed, index) in SignedValues.Select((value, index) => (value, index)))
    {
        var body = Payload(signed, index % 2 == 0 ? null : signed);
        var result = await client.EchoAsync(body); CheckPayload(result, body); CheckWire(capture.Exchanges[^1], body); cases.Add("http-roundtrip:" + signed);
    }
    foreach (var amount in new[] { "0.1", "12345678901234567890123456.78", "79228162514264337593543950335", "-79228162514264337593543950335", "0.0000000000000000000000000001" })
    {
        var body = Payload("0", null); body.Amount = amount; body.Unsigned = "0"; body.Kind = "0";
        CheckPayload(await client.EchoAsync(body), body); CheckWire(capture.Exchanges[^1], body); cases.Add("http-decimal:" + amount);
    }
    var equivalent = Payload("9.007199254740993e15", "-0"); equivalent.Amount = "100.00e-2"; equivalent.Unsigned = "18446744073709551615.0"; equivalent.ResponseMode = "equivalent";
    var canonical = Payload("9007199254740993", "0"); canonical.Amount = "1"; canonical.ResponseMode = "equivalent";
    CheckPayload(await client.EchoAsync(equivalent), canonical); CheckWire(capture.Exchanges[^1], canonical); cases.Add("http-integral-fraction-exponent-equivalence");
    var errorPayload = Payload("-9223372036854775808", "9223372036854775807"); errorPayload.ForceError = true;
    errorPayload.Adjustment = new LedgerChange { Kind = "charge", Delta = "12345678901234567890.12345678", Fee = "0.1" };
    var typed = false;
    try { await client.EchoAsync(errorPayload); }
    catch (ApiException<PrecisionError> error)
    {
        Check(error.StatusCode == 400 && error.Result.Code == "9223372036854775807" && error.Result.Detail is not null, "Typed 400 precision");
        Check(error.Result.Message == "requested-error", "Typed 400 discriminator value");
        CheckElement(JsonSerializer.SerializeToElement(error.Result.Detail, WebJson), errorPayload, false);
        Check(error.Result.Detail?.Adjustment?.Delta == errorPayload.Adjustment.Delta, "Typed 400 lost tagged decimal");
        using var wire = JsonDocument.Parse(capture.Exchanges[^1].Response);
        Check(wire.RootElement.GetProperty("code").ValueKind == JsonValueKind.Number && wire.RootElement.GetProperty("code").GetRawText() == "9223372036854775807", "400 wire code must be exact number");
        CheckElement(wire.RootElement.GetProperty("detail"), errorPayload, true); typed = true;
        Check(wire.RootElement.GetProperty("detail").GetProperty("adjustment").GetProperty("delta").GetRawText()
            == errorPayload.Adjustment.Delta, "Typed 400 wire must preserve tagged decimal");
        cases.Add("http-declared-400-tagged-decimal");
    }
    Check(typed, "Typed 400 not thrown"); cases.Add("http-declared-400-code-and-detail");
    var valid = JsonSerializer.Serialize(Payload("9223372036854775807", null), WebJson);
    var requestCount = capture.Requests;
    using var rawHttp = new HttpClient { BaseAddress = new Uri(args[0]) };
    var serverBefore = await RequestsAsync(rawHttp);
    var badTag = Payload("1", null);
    badTag.Adjustment = new LedgerChange { Kind = "unknown", Delta = "1" };
    await RejectAsync(async () => { await client.EchoAsync(badTag); }, "http-unknown-discriminator-before-send");
    badTag.Adjustment = new LedgerChange { Kind = "charge", Delta = "1", Fee = "1", Note = "counter-default" };
    await RejectAsync(async () => { await client.EchoAsync(badTag); }, "http-inactive-default-before-send");
    using (var wrongHttp = new HttpClient(new NumberWireHandler(plan, new FakeHandler((_, _) => throw new InvalidOperationException("Wrong base path reached HTTP")))) { BaseAddress = new Uri(args[0] + "gateway/") })
        await RejectAsync(async () => { await new NumberClient(wrongHttp).EchoAsync(Payload("0", null)); }, "http-generated-client-wrong-basepath-before-send");
    foreach (var item in vectors.RootElement.GetProperty("requestRejections").EnumerateArray())
    {
        var field = item.GetProperty("field").GetString()!;
        using var body = JsonDocument.Parse(valid);
        var json = "{" + string.Join(",", body.RootElement.EnumerateObject().Select(property => JsonSerializer.Serialize(property.Name) + ":" + (property.Name == field ? item.GetProperty("token").GetString() : property.Value.GetRawText()))) + "}";
        await RejectAsync(async () => { using var response = await http.PostAsync("v1/number/echo", new StringContent(json, Encoding.UTF8, "application/json")); }, "http-reject-before-send:" + item.GetProperty("name").GetString());
        Check(capture.Requests == requestCount, "Invalid SDK input reached inner transport");
    }
    var invalidGenerated = Payload("1\n", null);
    await RejectAsync(async () => { await client.EchoAsync(invalidGenerated); }, "http-generated-client-invalid-text-before-send");
    Check(capture.Requests == requestCount && await RequestsAsync(rawHttp) == serverBefore, "Invalid SDK input reached server"); cases.Add("http-invalid-sdk-input-server-request-count-zero");
    foreach (var mode in vectors.RootElement.GetProperty("responseRejections").EnumerateArray())
    {
        var body = Payload("9223372036854775807", null); body.ResponseMode = mode.GetString();
        await RejectAsync(async () => { await client.EchoAsync(body); }, "http-reject-response-before-dto:" + mode.GetString());
    }
    var unknown = Payload("9223372036854775807", null); unknown.ResponseMode = "unknown";
    var unknownCaught = false;
    try { await client.EchoAsync(unknown); }
    catch (ApiException error) { Check(error.StatusCode == 503 && error.Response?.Contains("\"signed\":9223372036854775807") == true, "Unknown status raw boundary"); unknownCaught = true; }
    Check(unknownCaught, "Unknown error missing"); cases.Add("http-unknown-error-keeps-raw-number-text");
    using (var cts = new CancellationTokenSource(100))
    {
        var delayed = Payload("0", null); delayed.ResponseMode = "delay"; var canceled = false;
        try { await client.EchoAsync(delayed, cts.Token); } catch (OperationCanceledException) { canceled = true; }
        Check(canceled, "HTTP cancellation not propagated");
    }
    cases.Add("http-cancellation");
}
void CheckWire(WireExchange exchange, ExactPayload expected)
{
    Check(exchange.Status == 200 && exchange.NumberWireHeader == "native-number", "Wire status/business header");
    using var request = JsonDocument.Parse(exchange.Request); using var response = JsonDocument.Parse(exchange.Response);
    CheckElement(request.RootElement, expected, true); CheckElement(response.RootElement, expected, true);
}
void CheckPayload(ExactPayload actual, ExactPayload expected) => CheckElement(JsonSerializer.SerializeToElement(actual, WebJson), expected, false);
void CheckElement(JsonElement value, ExactPayload expected, bool wire)
{
    void Leaf(JsonElement leaf, string expectedText, string kind)
    {
        Check(leaf.ValueKind == (wire ? JsonValueKind.Number : JsonValueKind.String), "Exact leaf token changed");
        var text = wire ? JsonSerializer.Deserialize<string>(NumberCodec.Rewrite(leaf.GetRawText(), plan, Pointer(kind), false)) : leaf.GetString();
        Check(text == expectedText, "Exact leaf changed: expected " + expectedText + ", got " + text);
    }
    foreach (var (name, text, kind) in new[] { ("signed", expected.Signed, "int64"), ("unsigned", expected.Unsigned, "uint64"), ("amount", expected.Amount, "decimal"), ("kind", expected.Kind, "int64"), ("constrainedAmount", expected.ConstrainedAmount!, "decimal") }) Leaf(value.GetProperty(name), text, kind);
    if (expected.NullableSigned is null) Check(!value.TryGetProperty("nullableSigned", out var entry) || entry.ValueKind == JsonValueKind.Null, "Nullable null changed");
    else Leaf(value.GetProperty("nullableSigned"), expected.NullableSigned, "int64");
    var items = value.GetProperty("signedValues").EnumerateArray().ToArray(); Check(items.Length == expected.SignedValues.Count, "Array length");
    foreach (var (item, index) in items.Select((item, index) => (item, index))) Leaf(item, expected.SignedValues.ElementAt(index), "int64");
    var dictionary = value.GetProperty("amountsByKey"); Check(dictionary.EnumerateObject().Count() == expected.AmountsByKey.Count, "Dictionary count");
    foreach (var pair in expected.AmountsByKey) Leaf(dictionary.GetProperty(pair.Key), pair.Value, "decimal");
    Leaf(value.GetProperty("shared").GetProperty("signed"), expected.Shared!.Signed, "int64");
    Leaf(value.GetProperty("otherShared").GetProperty("signed"), expected.OtherShared!.Signed, "int64");
    Check(value.GetProperty("label").GetString() == expected.Label && value.GetProperty("ratio").GetDouble() == expected.Ratio, "Ordinary fields changed");
}
static async Task<int> RequestsAsync(HttpClient http)
{
    using var response = await http.GetAsync("stats"); using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return json.RootElement.GetProperty("requests").GetInt32();
}
static ExactPayload Payload(string signed, string? nullable) => new()
{
    Signed = signed, Unsigned = "18446744073709551615", Amount = "12345678901234567890123456.78", Kind = signed.StartsWith('-') ? "-9223372036854775808" : "9223372036854775807",
    NullableSigned = nullable, SignedValues = SignedValues, ConstrainedAmount = "0.2", ForceError = false,
    AmountsByKey = new Dictionary<string, string> { ["fraction"] = "-12345678901234567890123456.78", ["max"] = "79228162514264337593543950335", ["min"] = "-79228162514264337593543950335", ["tiny"] = "0.0000000000000000000000000001", ["精确金额😀"] = "0.1", ["a\"b\\c"] = "1" },
    Shared = new() { Signed = "9223372036854775807", Label = "shared" }, OtherShared = new() { Signed = "-9223372036854775808", Label = "other" }, Label = "ordinary 9007199254740993\n中文😀", Ratio = 1.25
};
static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

partial class Program
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] SignedValues = { "9007199254740990", "9007199254740991", "9007199254740992", "9007199254740993", "-9007199254740990", "-9007199254740991", "-9007199254740992", "-9007199254740993", "-9223372036854775808", "9223372036854775807" };
}
sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;
    public int Requests { get; private set; }
    public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) { _send = send; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) { Requests++; return _send(request, token); }
}
sealed class TrackedContent : ByteArrayContent
{
    public bool Disposed { get; private set; }
    public TrackedContent(string text) : base(Encoding.UTF8.GetBytes(text)) { }
    protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
}
sealed class UnknownLengthStream : MemoryStream
{
    public bool Disposed { get; private set; }
    public UnknownLengthStream(byte[] bytes) : base(bytes) { }
    public override bool CanSeek => false;
    protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
}
sealed class WaitingStream : Stream
{
    public bool Disposed { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) { await Task.Delay(Timeout.Infinite, token); return 0; }
    protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
}
sealed class WireCapture : DelegatingHandler
{
    public List<WireExchange> Exchanges { get; } = new();
    public int Requests { get; private set; }
    public WireCapture() : base(new HttpClientHandler()) { }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var response = await base.SendAsync(request, cancellationToken);
        string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.Single() : null;
        Exchanges.Add(new(body, await response.Content.ReadAsStringAsync(cancellationToken), (int)response.StatusCode,
            Header("X-Number-Wire"), request.RequestUri!.AbsolutePath, Header("X-Path-Id"), Header("X-Path-Route")));
        return response;
    }
}
sealed record WireExchange(string Request, string Response, int Status, string? NumberWireHeader, string Path, string? PathId, string? PathRoute);
