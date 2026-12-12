using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Bing.Generated.v1;

var create = typeof(DemoDto__Fv_CreateDemo_request_application_json_root).GetProperty("Name")!
    .GetCustomAttribute<StringLengthAttribute>()!;
var update = typeof(DemoDto__Fv_UpdateDemo_request_application_json_root).GetProperty("Name")!
    .GetCustomAttribute<StringLengthAttribute>()!;
if (create.MinimumLength != 2 || create.MaximumLength != 40 || update.MinimumLength != 4)
    throw new Exception("Generated request constraints differ from selected RuleSets.");
if (typeof(DemoDto).GetProperty("Name")!.GetCustomAttribute<StringLengthAttribute>() != null)
    throw new Exception("Generated response type was polluted by request constraints.");
Console.WriteLine("FV_SDK_PASS: generated C# compiles and retains isolated request constraints.");

if (args.Length > 0)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), BaseAddress = new Uri(args[0]) };
    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "demo-token");
    var client = new ApiClient(http);
    var created = await client.CreateDemoAsync(new() { Name = "SDK Create", Quantity = 2, Price = 12.5, State = DemoState.Draft });
    if (created.Name != "SDK Create" || created.Quantity != 2) throw new Exception("Create round trip failed.");
    var updated = await client.UpdateDemoAsync(new() { Name = "SDK Update", Quantity = 0, Price = 0, State = DemoState.Draft });
    if (updated.Name != "SDK Update") throw new Exception("Update RuleSet round trip failed.");
    try
    {
        await client.CreateDemoAsync(new() { Name = "x", Quantity = 0, Price = 0, State = DemoState.Draft });
        throw new Exception("Invalid input unexpectedly succeeded.");
    }
    catch (ApiException exception) when (exception.StatusCode == 400) { }
    using var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("sdk-upload"));
    var uploaded = await client.UploadDemoAsync(new FileParameter(content, "sdk.txt", "text/plain"), "SDK note");
    if (uploaded.FileName != "sdk.txt" || uploaded.Length != 10 || uploaded.Note != "SDK note")
        throw new Exception("Multipart round trip failed.");
    Console.WriteLine("FV_SDK_HTTP_PASS: Create, Update RuleSet, invalid 400 and multipart upload.");
}
