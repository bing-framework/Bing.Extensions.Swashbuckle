using Bing.Generated.native;
using System.Text.Json;
using Dispatch = Bing.Generated.Dispatch31;
using Notices = Bing.Generated.Notices31;
using Values = Bing.Generated.Values31;

// 独立回环宿主只验证客户端的传输语义，原生示例的认证策略由契约测试覆盖。
if (args[0] == "--serve-sdk")
{
    var app = WebApplication.CreateBuilder(args[1..]).Build();
    ErrorResponses.Map(app);
    app.MapPost("/sdk/values", (JsonElement body) => Results.Json(body));
    app.MapPost("/sdk/notices/{channel}", (string channel, JsonElement body) =>
        body.GetProperty("Kind").GetString() == channel ? Results.Json(body) : Results.BadRequest());
    foreach (var route in new[] { "/api/notices", "/api/notices/batch", "/api/notices/page" })
        app.MapPost(route, (JsonElement body) => Results.Json(body));
    var mail = new { Id = 41, Subject = "欢迎", Kind = "email" };
    var text = new { Kind = "sms", Id = 42, Number = "0042" };
    var json = new JsonSerializerOptions();
    app.MapGet("/api/notices/{kind}", (string kind) =>
    {
        object response = kind switch
        {
            "email" => mail,
            "sms" => text,
            "missing" => new { Id = 43, Subject = "缺少类型" },
            _ => new { Id = 44, Kind = kind }
        };
        return Results.Json(response, json);
    });
    object[] Batch(string kind) => kind switch
    {
        "empty" => [],
        "unknown" => [mail, new { Id = 43, Kind = "push" }],
        _ => [mail, text]
    };
    app.MapGet("/api/notices/batch/{kind}", (string kind) => Results.Json(Batch(kind), json));
    app.MapGet("/api/notices/page/{kind}", (string kind) => Results.Json(new
    {
        Items = Batch(kind), TotalCount = 27,
        Summary = new
        {
            Kind = "feed", Latest = text, History = (object[]?)null,
            Previous = new { Kind = "archive", Latest = kind == "missing" ? (object)new { Id = 43 } : mail, History = Batch("ok") }
        }
    }, json));
    app.MapGet("/api/orders/{id:int}", (int id) =>
    {
        object payment = id == 42 ? new { kind = "card", lastFour = "1234" } : new { kind = "cash", currency = "CNY" };
        return new { items = new[] { new { id, payment } } };
    });
    app.MapPost("/api/files", async (IFormFile file) =>
    {
        using var reader = new StreamReader(file.OpenReadStream());
        return await reader.ReadToEndAsync() == "abc" ? Results.Ok(file.Length) : Results.BadRequest();
    }).DisableAntiforgery();
    await app.RunAsync();
    return;
}

using var http = new HttpClient { BaseAddress = new Uri(args[0]) };
if (args.Length > 1 && args[1] == "--errors")
{
    await ErrorResponses.Verify(http);
    return;
}
var client = new ApiClient(http);
if (typeof(IApiClient).GetMethod(nameof(IApiClient.UploadFileAsync))!.GetParameters()[0].IsOptional)
    throw new Exception("Required upload must not have a default value.");
if ((await client.GetOrderAsync(42)).Items.Single().Payment is not PaymentCard { LastFour: "1234" })
    throw new Exception("Card discriminator lost.");
if ((await client.GetOrderAsync(43)).Items.Single().Payment is not PaymentCash { Currency: "CNY" })
    throw new Exception("Cash discriminator lost.");
await client.UploadFileAsync(new FileParameter(new MemoryStream("abc"u8.ToArray()), "order.txt"));

// 两种 allOf 写法均需保留基类字段、子类字段和 JSON 值的原始类型。
var notices = new Notices.ApiClient(http);
Notices.Notice email = await notices.EchoEmailAsync(new Notices.EmailNotice { Id = 21, Kind = "email", Subject = "欢迎" });
Notices.Notice sms = await notices.EchoSmsAsync(new Notices.SmsNotice
{
    Id = 22, Kind = "sms", Number = "10001", Receipt = new Notices.SdkReceipt(JsonSerializer.SerializeToElement("0042"))
});
if (email is not Notices.EmailNotice { Id: 21, Kind: "email", Subject: "欢迎" } ||
    sms is not Notices.SmsNotice { Id: 22, Kind: "sms", Number: "10001" } message || message.Receipt.Value.GetString() != "0042")
    throw new Exception("Inherited notice fields changed during the HTTP round trip.");

// 同一操作返回不同子类。只允许映射中的标签，类名不能代替标签。
var dispatch = new Dispatch.ApiClient(http);
if (await dispatch.GetNoticeAsync("email") is not Dispatch.EmailNotice { Kind: "email", Id: 41, Subject: "欢迎" } ||
    await dispatch.GetNoticeAsync("sms") is not Dispatch.SmsNotice { Kind: "sms", Id: 42, Number: "0042" })
    throw new Exception("The oneOf response did not select the mapped notice.");
foreach (var kind in new[] { "missing", "unknown", "EmailNotice" })
{
    try { await dispatch.GetNoticeAsync(kind); }
    catch (Dispatch.ApiException e) when (e.InnerException is JsonException) { continue; }
    throw new Exception($"Invalid discriminator accepted: {kind}");
}

var batch = await dispatch.GetNoticesAsync("mixed");
if (batch.ToArray() is not [Dispatch.EmailNotice { Subject: "欢迎" }, Dispatch.SmsNotice { Number: "0042" }] ||
    (await dispatch.GetNoticesAsync("empty")).Count != 0)
    throw new Exception("Notification array lost its concrete types or empty result.");
var page = await dispatch.GetNoticePageAsync("mixed");
if (page.TotalCount != 27 || page.Items.ToArray() is not [Dispatch.EmailNotice, Dispatch.SmsNotice] ||
    page.Summary is not { Kind: "feed", Latest: Dispatch.SmsNotice, History: null, Previous.Latest: Dispatch.EmailNotice } ||
    page.Summary.Previous.History?.Last() is not Dispatch.SmsNotice)
    throw new Exception("Nested notification or pagination metadata changed.");
foreach (Func<Task> request in new Func<Task>[] {
    () => dispatch.GetNoticesAsync("unknown"), () => dispatch.GetNoticePageAsync("unknown"), () => dispatch.GetNoticePageAsync("missing") })
{
    try { await request(); }
    catch (Dispatch.ApiException e) when (e.InnerException is JsonException) { continue; }
    throw new Exception("Invalid nested discriminator accepted.");
}

// 由子类确定请求标签。回环宿主原样返回 JSON，验证发送的字段与实际接收的子类。
var outboundMail = new Dispatch.EmailNotice { Id = 51, Subject = "提醒" };
var outboundSms = new Dispatch.SmsNotice { Id = 52, Number = "0052" };
if (await dispatch.EchoNoticeAsync(outboundMail) is not Dispatch.EmailNotice { Id: 51, Kind: "email", Subject: "提醒" } ||
    (await dispatch.EchoNoticesAsync([outboundMail, outboundSms])).ToArray() is not
        [Dispatch.EmailNotice { Kind: "email" }, Dispatch.SmsNotice { Kind: "sms", Number: "0052" }] ||
    (await dispatch.EchoNoticesAsync([])).Count != 0)
    throw new Exception("Polymorphic requests did not preserve the mapped tags and subtype fields.");
page.Summary.Previous.Latest = outboundSms;
var echoedPage = await dispatch.EchoNoticePageAsync(page);
if (echoedPage.Summary is not { Kind: "feed", History: null, Previous.Latest: Dispatch.SmsNotice { Id: 52, Number: "0052" } })
    throw new Exception("Nested request lost its concrete type or ordinary metadata.");

var conflict = new Dispatch.EmailNotice { Id = 53, Kind = "sms", Subject = "错配" };
page.Summary.Previous.Latest = conflict;
foreach (Func<Task> request in new Func<Task>[] {
    () => dispatch.EchoNoticeAsync(conflict), () => dispatch.EchoNoticesAsync([outboundSms, conflict]),
    () => dispatch.EchoNoticePageAsync(page), () => dispatch.EchoNoticeAsync(new Dispatch.Notice { Kind = "email" }) })
{
    try { await request(); }
    catch (JsonException) { continue; }
    throw new Exception("An ambiguous notification reached the HTTP server.");
}

// 同一个 JSON 值通过生成的请求和响应模型，数字字符串不能被转成整数。
var values = new Values.ApiClient(http);
const string sample = """
    {"value":42,"state":"approved","code":"A","extra":{"any":[1,null]},"enabled":true,"steps":[true,"step"]}
    """;
foreach (var raw in new[] { "42", "\"0042\"", "null", "4.2e1", "123456789012345678901234567890" })
{
    var request = JsonSerializer.Deserialize<Values.SampleValue>(sample.Replace("42", raw))!;
    var result = await values.EchoValueAsync(request);
    if (result.Value.Value.GetRawText() != raw || result.State.Value.GetString() != "approved" ||
        result.Code.Value.GetString() != "A" || !result.Enabled.Value.GetBoolean() ||
        result.Extra.Value.GetProperty("any")[1].ValueKind != JsonValueKind.Null ||
        !result.Steps.First().Value.GetBoolean() || result.Steps.Last().Value.GetString() != "step")
        throw new Exception($"3.1 value changed during HTTP round trip: {raw}");
}
var omitted = JsonSerializer.SerializeToElement(JsonSerializer.Deserialize<Values.SampleValue>(sample));
if (omitted.TryGetProperty("reference", out _) || omitted.TryGetProperty("locked", out _))
    throw new Exception("Absent optional fields must not be sent as null.");
var explicitNull = JsonSerializer.Deserialize<Values.SampleValue>(sample.Replace("\"value\":", "\"reference\":null,\"value\":"));
if (JsonSerializer.SerializeToElement(explicitNull).GetProperty("reference").ValueKind != JsonValueKind.Null)
    throw new Exception("Explicit null was omitted.");
foreach (var invalid in new[] { sample.Replace("42", "true"), sample.Replace("42", "1.5"),
    sample.Replace("42", "1e-60"), sample.Replace("42", "42.000000000000000000000000000001"),
    sample.Replace("approved", "wrong"), sample.Replace("\"A\"", "\"B\""),
    sample.Replace("\"value\":", "\"locked\":null,\"value\":"),
    sample.Replace("true", "false"), sample.Replace("\"step\"", "7") })
{
    try { JsonSerializer.Deserialize<Values.SampleValue>(invalid); }
    catch (JsonException) { continue; }
    throw new Exception($"Unexpected value accepted: {invalid}");
}
