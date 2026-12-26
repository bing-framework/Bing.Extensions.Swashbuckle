using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Demo = Bing.Generated.Demov1;
using DemoV2 = Bing.Generated.Demov2;
using Minimal = Bing.Generated.Minimalv1;
using MinimalV2 = Bing.Generated.Minimalv2;

if (args.Length < 1) throw new ArgumentException("Usage: SdkConsumer.CSharp <base-url> [report-path]");
var results = new List<object>();
using var authorizedHttp = CreateHttp(true);
using var anonymousHttp = CreateHttp(false);
var demo = new Demo.ApiClient(authorizedHttp);
var anonymous = new Demo.ApiClient(anonymousHttp);
var minimal = new Minimal.ApiClient(authorizedHttp);
try
{
    await Run("sunset-response-headers", async () =>
    {
        using var response = await authorizedHttp.GetAsync("/api/v1/minimal/items/1");
        response.EnsureSuccessStatusCode();
        Check(response.Headers.Contains("Sunset"), "Missing v1 Sunset header");
        Check(response.Headers.GetValues("Link").Any(link => link.Contains("https://api.example.test/migrate/v2")),
            "Missing v1 migration link");
    });
    await Run("enum-and-request-roundtrip", async () =>
    {
        Check((int)Demo.DemoState.Disabled == -1 && (int)Demo.DemoState.Ready == 1, "Enum values changed");
        var item = await demo.DemoCreateItemAsync(new Demo.DemoRequest { Name = "C# 商品", State = Demo.DemoState.Disabled });
        Check(item.Name == "C# 商品" && item.State == Demo.DemoState.Disabled && item.Id == 1, "DTO roundtrip failed");
    });
    await Run("pagination-and-nullable", async () =>
    {
        var page = await demo.SdkListItemsAsync(2, 3);
        Check(page.Page == 2 && page.PageSize == 3 && page.Total == 1 && page.NextPage is null, "Pagination values changed");
        Check(page.Items.Single().Note is null && page.Items.Single().State == Demo.DemoState.Disabled, "Item nullable/enum changed");
        Check((await demo.SdkGetItemAsync(1)).Note is null, "Nullable note was lost");
    });
    await Run("typed-error-404", async () =>
    {
        try { await demo.SdkGetItemAsync(-1); throw new Exception("Expected 404"); }
        catch (Demo.ApiException<Demo.SdkError> error)
        {
            Check(error.StatusCode == 404 && error.Result.Code == "item_not_found" && error.Result.Trace is null, "Typed error changed");
            using var body = JsonDocument.Parse(error.Response!);
            Check(body.RootElement.GetProperty("code").GetString() == error.Result.Code, "Raw error body changed");
            Check(error.Headers["Content-Type"].Single().Contains("json"), "Missing error content type");
        }
    });
    await Run("validation-error-400", async () =>
    {
        try { await demo.SdkListItemsAsync(0, 3); throw new Exception("Expected 400"); }
        catch (Demo.ApiException<Demo.ValidationProblemDetails> error)
        {
            Check(error.StatusCode == 400 && error.Result.Errors?["page"].Count > 0, "Missing validation errors");
            using var body = JsonDocument.Parse(error.Response!);
            Check(body.RootElement.GetProperty("errors").GetProperty("page")[0].GetString() == error.Result.Errors!["page"].First(),
                "Validation response text changed");
        }
    });
    await Run("unauthorized-401", () => ExpectStatus(() => anonymous.SdkListItemsAsync(), 401));
    await Run("bearer-query-key-header", async () =>
    {
        var echo = await demo.DemoEchoAsync("demo-query-key");
        Check(echo.Version == "1" && echo.Authorization == "Bearer demo-bearer" && echo.ApiKey == "demo-query-key" && echo.CustomHeader == "csharp-sdk-consumer", "Auth or custom header changed");
    });
    await Run("missing-query-key", () => ExpectStatus(() => demo.DemoEchoAsync(), 403));
    await Run("missing-bearer", () => ExpectStatus(() => anonymous.DemoEchoAsync("demo-query-key"), 403));
    await Run("multipart-file-and-note", async () =>
    {
        var bytes = Encoding.UTF8.GetBytes("C# 上传");
        using var data = new MemoryStream(bytes);
        var response = await demo.DemoUploadAsync(new Demo.FileParameter(data, "sdk.txt", "text/plain"), "备注");
        Check(response.FileName == "sdk.txt" && response.Length == bytes.Length && response.Note == "备注", "Multipart data changed");
    });
    await Run("multipart-optional-fields", async () =>
    {
        var response = await demo.DemoUploadAsync(note: "无文件");
        Check(response.FileName is null && response.Length == 0 && response.Note == "无文件", "Optional file changed");
        using var data = new MemoryStream(new byte[] { 1, 2 });
        var fileOnly = await demo.DemoUploadAsync(new Demo.FileParameter(data, "file-only.txt"));
        Check(fileOnly.Note is null && fileOnly.Length == 2, "Optional note changed");
    });
    await Run("minimal-v1-and-v2", async () =>
    {
        Check((await minimal.GetMinimalItemV1Async(1)).Name == "v1 商品", "Wrong Minimal v1 route");
        Check((await new MinimalV2.ApiClient(authorizedHttp).GetMinimalItemV2Async(1)).Name == "v2 商品", "Wrong Minimal v2 route");
        var created = await minimal.CreateMinimalItemAsync(new Minimal.DemoRequest { Name = "Minimal 商品", State = Minimal.DemoState.Disabled });
        Check(created.Name == "Minimal 商品" && created.State == Minimal.DemoState.Disabled, "Minimal request changed");
    });
    await Run("minimal-multipart", async () =>
    {
        using var data = new MemoryStream(new byte[] { 1, 2, 3 });
        var response = await minimal.UploadMinimalFileAsync(new Minimal.FileParameter(data, "minimal.txt"), "minimal note");
        Check(response.FileName == "minimal.txt" && response.Note == "minimal note", "Minimal upload changed");
        var optional = await minimal.UploadMinimalFileAsync(note: "note only");
        Check(optional.FileName is null && optional.Note == "note only", "Minimal optional upload changed");
    });
    await Run("controller-v2", async () =>
    {
        var response = await new DemoV2.ApiClient(authorizedHttp).DemoEchoAsync("demo-query-key");
        Check(response.Version == "2", "Wrong Controller v2 route");
    });
    await Report("PASS", null);
    Console.WriteLine("SDK_CSHARP_PASS " + RuntimeInformation.FrameworkDescription);
}
catch (Exception error)
{
    await Report("FAIL", error.ToString());
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}

HttpClient CreateHttp(bool bearer)
{
    var http = new HttpClient { BaseAddress = new Uri(args[0].TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(15) };
    if (bearer) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "demo-bearer");
    http.DefaultRequestHeaders.Add("X-Swagger-Demo", "csharp-sdk-consumer");
    return http;
}
static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
static async Task ExpectStatus(Func<Task> action, int status)
{
    try { await action(); throw new Exception($"Expected HTTP {status}"); }
    catch (Demo.ApiException error) { Check(error.StatusCode == status, $"Expected {status}, received {error.StatusCode}"); }
}
async Task Run(string name, Func<Task> action)
{
    try { await action(); results.Add(new { name, passed = true }); }
    catch { results.Add(new { name, passed = false }); throw; }
}
async Task Report(string status, string? error)
{
    if (args.Length < 2) return;
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(new { status, runtime = RuntimeInformation.FrameworkDescription, results, error }, new JsonSerializerOptions { WriteIndented = true }));
}
