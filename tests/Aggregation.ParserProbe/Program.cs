using Bing.Swashbuckle.Aggregation;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var mode = args.Single();
const string valid = "{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"probe\",\"version\":\"1\"},\"paths\":{}}";
var source = mode switch
{
    "valid" => valid,
    "deep-json" => valid[..^1] + ",\"x-deep\":" + new string('[', 16_384) + "0" + new string(']', 16_384) + "}",
    "deep-yaml" => "openapi: 3.0.1\ninfo: {title: probe, version: '1'}\npaths: {}\nx-deep: " + new string('[', 16_384) + "0" + new string(']', 16_384),
    "recursive-alias" => "openapi: 3.0.1\ninfo: {title: probe, version: '1'}\npaths: {}\nx-deep: &a [*a]",
    "expanded-alias" => ExpandedAliases(),
    _ => throw new ArgumentException("Unknown probe mode.")
};
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
await using var app = builder.Build();
app.MapGet("/spec", () => Results.Text(source));
await app.StartAsync();
try
{
    var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    var services = new ServiceCollection();
    services.AddSwaggerDocumentAggregation(options => options.Services.Add("probe",
        new SwaggerAggregationService { DocumentUri = new Uri(address + "/spec") }));
    using var provider = services.BuildServiceProvider();
    try
    {
        var document = await provider.GetRequiredService<ISwaggerDocumentAggregator>().GetDocumentAsync("probe");
        if (mode != "valid" || System.Text.Encoding.UTF8.GetString(document.GetContent()) != valid)
            throw new InvalidOperationException("Unexpected acceptance or changed document.");
    }
    catch (SwaggerDocumentAggregationException error) when (mode != "valid" && error.Failure == SwaggerAggregationFailure.InvalidDocument) { }
    Console.WriteLine("PARSER_PROBE_PASS " + mode);
}
finally { await app.StopAsync(); }

static string ExpandedAliases()
{
    var text = "openapi: 3.0.1\ninfo: {title: probe, version: '1'}\npaths: {}\na: &a [0,0,0,0,0,0,0,0,0,0]\n";
    foreach (var pair in new[] { ("b", "a"), ("c", "b"), ("d", "c"), ("e", "d"), ("f", "e") })
        text += pair.Item1 + ": &" + pair.Item1 + " [" + string.Join(',', Enumerable.Repeat("*" + pair.Item2, 10)) + "]\n";
    return text;
}
