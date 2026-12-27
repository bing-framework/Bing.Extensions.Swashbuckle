using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bing.Swashbuckle;
#if NET10_0_OR_GREATER
using Bing.Swashbuckle.Aggregation;
using Bing.Swashbuckle.Knife4j;
#endif
using Bing.Swashbuckle.Scalar;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.OpenApi.Models;

#if NET10_0_OR_GREATER
if (args is ["--ui", var ui])
{
    await BrowserHost.RunAsync(ui);
    return 0;
}
#endif

var reportPath = Argument("--report");
var manifestPath = Argument("--candidate-manifest");
var checks = new List<object>();
var assemblies = new List<object>();
var passed = false;
string? failure = null;
string? consumerAddress = null;
string? upstreamAddress = null;
var upstreamHits = 0;

try
{
    using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
    var candidates = manifest.RootElement.GetProperty("packages");
    foreach (var assembly in new[]
    {
        typeof(SwaggerExOptions).Assembly,
        typeof(ScalarReferenceExtensions).Assembly,
#if NET10_0_OR_GREATER
        typeof(SwaggerAggregationOptions).Assembly,
        typeof(Knife4jExtensions).Assembly
#endif
    })
    {
        var name = assembly.GetName().Name!;
        if (name is "Bing.Extensions.Swashbuckle.Scalar" or "Bing.Extensions.Swashbuckle.Knife4j")
        {
            foreach (var file in new[] { "authorization-help.html", "authorization-help.css" })
            {
                using var stream = assembly.GetManifestResourceStream("Bing.Swashbuckle." + file);
                Require(stream is { Length: > 0 }, $"{name} missing {file}.");
            }
        }
        var candidate = candidates.EnumerateArray().Single(package => package.GetProperty("id").GetString() == name);
        var expectedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, name + ".dll"));
        Require(Path.GetFullPath(assembly.Location) == expectedPath, $"{name} was loaded outside the consumer output.");
        var hash = Hash(await File.ReadAllBytesAsync(assembly.Location));
        Require(hash == candidate.GetProperty("assemblySha256").GetString(), $"Loaded {name} differs from the candidate nupkg.");
        assemblies.Add(new { name, path = assembly.Location, sha256 = hash, matchedCandidate = true });
    }
#if NET10_0_OR_GREATER
    foreach (var file in new[] { "knife4j-host.js", "knife4j-host.css" })
    {
        using var resource = typeof(Knife4jExtensions).Assembly.GetManifestResourceStream("Knife4j." + file);
        Require(resource is { Length: > 0 }, $"Knife4j is missing {file}.");
    }
    checks.Add(new { name = "knife4j-host-assets", passed = true, transport = "embedded-resource" });
#endif

    var upstreamBuilder = LoopbackBuilder();
    await using var upstream = upstreamBuilder.Build();
#if NET10_0_OR_GREATER
    var upstreamBytes = Encoding.UTF8.GetBytes("""
        {"openapi":"3.1.0","info":{"title":"optional-package-upstream","version":"v1"},
         "paths":{"/api/ping":{"get":{"responses":{"200":{"description":"ok"}}}}},
         "components":{"schemas":{"Ping":{"type":["string","null"]}}}}
        """);
    upstream.MapGet("/v1/health/service/registered", (HttpContext context) =>
        Results.Json(new[] { new { Service = new { Service = "registered", Address = "127.0.0.1", Port = context.Connection.LocalPort } } }));
    upstream.MapGet("/legacy.yaml", () =>
    {
        Interlocked.Increment(ref upstreamHits);
        return Results.Text("""
            swagger: '2.0'
            info: {title: legacy, version: '1'}
            produces: [application/json]
            paths:
              /api/ping:
                get:
                  responses:
                    '200': {description: ok, schema: {$ref: '#/definitions/Ping'}}
            definitions:
              Ping: {type: integer, maximum: 18446744073709551615}
            """, "application/yaml");
    });
#else
    var upstreamBytes = Encoding.UTF8.GetBytes("{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"optional-package-upstream\",\"version\":\"v1\"},\"paths\":{\"/api/ping\":{\"get\":{\"responses\":{\"200\":{\"description\":\"ok\"}}}}}}");
#endif
    upstream.MapGet("/openapi.json", () =>
    {
        Interlocked.Increment(ref upstreamHits);
        return Results.Bytes(upstreamBytes, "application/json");
    });
    await upstream.StartAsync();
    upstreamAddress = Address(upstream);

    var builder = LoopbackBuilder();
    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerEx(options => options.AddSwaggerGenAction = generator =>
        generator.SwaggerDoc("v1", new OpenApiInfo { Title = "optional-package-core", Version = "v1" }));
    builder.Services.AddSwaggerCaching(options => options.RestorationMode = SwaggerCacheRestorationMode.ObjectGraph);
    builder.Services.AddSwaggerDocumentPreparation<ConsumerPreparation>();
#if NET10_0_OR_GREATER
    builder.Services.AddReloadableSwaggerDocumentAggregation(options =>
    {
        options.Services.Add("registered", new SwaggerAggregationService { DocumentUri = new Uri(upstreamAddress + "/openapi.json") });
        options.Timeout = TimeSpan.FromSeconds(5);
        options.CacheDuration = TimeSpan.Zero;
    }, options =>
    {
        options.GatewayServer = new Uri("https://gateway.example.com/");
        options.Services.Add("registered", new SwaggerMergeRoute { Namespace = "registered", PathPrefix = "/registered" });
    });
    builder.Services.AddScoped<ISwaggerTenantDocumentSource, ConsumerTenantSource>();
    builder.Services.AddSwaggerTenantDocuments(options => options.DocumentNames.Add("v1"));
#endif
    // A local allow policy exercises endpoint wiring without a real identity provider.
    builder.Services.AddAuthorization(options => options.AddPolicy("PackageConsumer", policy => policy.RequireAssertion(_ => true)));
    await using var app = builder.Build();
    app.UseAuthorization();
    var scriptPath = Path.Combine(AppContext.BaseDirectory, "scalar-fixture.js");
    app.UseSwaggerExWithScalar(scriptPath);
    app.MapGet("/package-ping", () => Results.Ok(new { marker = "optional-package-core" }));
#if NET10_0_OR_GREATER
    app.MapSwaggerDocumentAggregation("PackageConsumer");
    app.MapSwaggerDocumentMerge("PackageConsumer");
#endif
    await app.StartAsync();
    consumerAddress = Address(app);

    using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
    using var client = new HttpClient(handler) { BaseAddress = new Uri(consumerAddress), Timeout = TimeSpan.FromSeconds(10) };

    using (var response = await client.GetAsync("/swagger/resources/scalar/"))
    {
        var html = await response.Content.ReadAsStringAsync();
        Require(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/html", "Scalar HTML was not served.");
        Require(html.Contains("Scalar.createApiReference", StringComparison.Ordinal)
            && html.Contains("src=\"scalar.js\"", StringComparison.Ordinal)
            && html.Contains("href=\"scalar-mobile.css\"", StringComparison.Ordinal)
            && html.Contains("/swagger/v1/swagger.json", StringComparison.Ordinal), "Scalar HTML does not reference its local script and core document.");
        Require(!html.Contains("https://", StringComparison.OrdinalIgnoreCase) && !html.Contains("http://", StringComparison.OrdinalIgnoreCase), "Scalar HTML references a remote resource.");
        Record("scalar-html", response, Encoding.UTF8.GetBytes(html));
    }
    using (var response = await client.GetAsync("/swagger/resources/scalar/scalar-mobile.css"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/css",
            "Scalar mobile stylesheet was not served.");
        Require(Encoding.UTF8.GetString(bytes).Contains(".scalar-client--open", StringComparison.Ordinal),
            "Scalar mobile stylesheet is missing its client styles.");
        Record("scalar-mobile-css", response, bytes);
    }
    using (var response = await client.GetAsync("/swagger/resources/scalar/scalar.js"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var expectedScript = await File.ReadAllBytesAsync(scriptPath);
        Require(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "text/javascript", "Scalar script was not served.");
        Require(bytes.AsSpan().SequenceEqual(expectedScript), "Scalar script transport changed the local fixture.");
        Record("scalar-script", response, bytes);
    }
    using (var response = await client.GetAsync("/swagger/v1/swagger.json"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK, "Core Swagger document was not served.");
        using var document = JsonDocument.Parse(bytes);
        Require(document.RootElement.GetProperty("info").GetProperty("title").GetString() == "optional-package-core"
            && document.RootElement.GetProperty("paths").TryGetProperty("/package-ping", out _), "Core Swagger document does not describe this consumer.");
        var invalidator = app.Services.GetRequiredService<SwaggerCacheInvalidator>();
        var change = new SwaggerCacheInvalidation("v1", 1);
        await invalidator.PublishAsync(change, (message, _) =>
        {
            Require(!invalidator.Apply(message), "A published cache invalidation was applied twice.");
            return Task.CompletedTask;
        });
        Record("core-swagger", response, bytes);
    }
#if NET10_0_OR_GREATER
    using (var response = await client.GetAsync("/swagger/aggregation/registered"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "application/json", "Registered aggregation did not succeed.");
        Require(bytes.AsSpan().SequenceEqual(upstreamBytes) && Volatile.Read(ref upstreamHits) == 1, "Registered aggregation did not fetch the configured loopback document exactly once.");
        Record("aggregation-registered", response, bytes);
    }
    using (var response = await client.GetAsync("/swagger/aggregation/unregistered"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.NotFound, "Unregistered service was not rejected with 404.");
        using var problem = JsonDocument.Parse(bytes);
        Require(problem.RootElement.GetProperty("code").GetString() == "UnknownService" && Volatile.Read(ref upstreamHits) == 1,
            "Unregistered aggregation did not reject before upstream access.");
        Record("aggregation-unregistered", response, bytes);
    }

    using (var response = await client.GetAsync("/swagger/merged.json"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK && Volatile.Read(ref upstreamHits) == 2, "Merged package endpoint did not fetch its configured source.");
        using var document = JsonDocument.Parse(bytes);
        Require(document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString() == "https://gateway.example.com/", "Merge server mapping was not applied.");
        Require(document.RootElement.GetProperty("openapi").GetString()!.StartsWith("3.1.", StringComparison.Ordinal)
            && document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("registered.Ping").GetProperty("type")[1].GetString() == "null",
            "The merged OpenAPI 3.1 schema lost its namespace or null type.");
        Record("aggregation-merged", response, bytes);
    }
    var catalog = app.Services.GetRequiredService<SwaggerAggregationCatalog>();
    using var registry = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { BaseAddress = new Uri(upstreamAddress) };
    using var routes = JsonDocument.Parse("""
        {"Routes":[{"ServiceName":"registered","UpstreamPathTemplate":"/next/{rest}","DownstreamPathTemplate":"/api/{rest}"}]}
        """);
    var revision = await catalog.UpdateFromConsulAsync(registry, new Dictionary<string, SwaggerConsulService>
    {
        ["registered"] = new("registered", new Uri(upstreamAddress + "/legacy.yaml"))
    }, configureMerge: options =>
    {
        options.GatewayServer = new Uri("https://next-gateway.example.com/");
        options.AddOcelotRoutes(routes.RootElement);
    });
    Require(revision.Revision == 2 && revision.MergeEnabled, "Catalog did not atomically publish its new configuration.");
    using (var response = await client.GetAsync("/swagger/merged.json"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.OK && Volatile.Read(ref upstreamHits) == 3, "New catalog did not use a fresh source cache.");
        using var document = JsonDocument.Parse(bytes);
        Require(document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString() == "https://next-gateway.example.com/", "New catalog routes did not replace the old mapping.");
        var ping = document.RootElement.GetProperty("paths").GetProperty("/next/ping").GetProperty("get");
        Require(document.RootElement.GetProperty("openapi").GetString() == "3.0.3"
            && ping.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString() == "#/components/schemas/registered.Ping"
            && document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("registered.Ping")
                .GetProperty("maximum").GetRawText() == "18446744073709551615", "Discovery lost the Swagger 2.0 YAML schema or number.");
        Record("catalog-updated-merge", response, bytes);
    }
    catalog.Update(_ => { }, expectedRevision: 2);
    using (var response = await client.GetAsync("/swagger/aggregation/registered"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Require(response.StatusCode == HttpStatusCode.NotFound && Volatile.Read(ref upstreamHits) == 3, "Cleared catalog returned its old cached document.");
        Record("catalog-revoked-service", response, bytes);
    }
    using (var response = await client.GetAsync("/swagger/merged.json"))
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var document = JsonDocument.Parse(bytes);
        Require(response.StatusCode == HttpStatusCode.ServiceUnavailable && document.RootElement.GetProperty("code").GetString() == "MergeDisabled"
            && Volatile.Read(ref upstreamHits) == 3, "Cleared catalog did not disable merge without a fetch.");
        Record("catalog-disabled-merge", response, bytes);
    }
#endif
    var built = await app.Services.BuildSwaggerAsync("v1");
    Require(built.Paths.ContainsKey("/package-ping") && ConsumerPreparation.Disposed == 1, "Async construction did not release its prepared scope.");
    var publication = new SwaggerDocumentPublicationStore(2, 4 * 1024 * 1024);
    Require(await app.Services.PublishSwaggerAsync(publication, "v1", TimeSpan.FromMinutes(1)) && publication.TryGet("v1", out var published)
        && published.ReadDocument().Info.Title == "optional-package-core" && ConsumerPreparation.Disposed == 2, "Async snapshot publication failed.");
    checks.Add(new { name = "async-build-publication", passed = true, transport = "public-package-api" });
#if NET10_0_OR_GREATER
    var tenantStore = app.Services.GetRequiredService<SwaggerTenantDocumentStore>();
    var partition = new SwaggerTenantContext("tenant-a", "read", "1", "1");
    var tenantDocument = await tenantStore.GetDocumentAsync(partition, "v1");
    Require(Encoding.UTF8.GetString(tenantDocument.GetContent()).Contains("tenant-a", StringComparison.Ordinal) && tenantStore.Count == 1,
        "Tenant package source and isolated store failed.");
    var tenantInvalidator = app.Services.GetRequiredService<SwaggerTenantCacheInvalidator>();
    Require(tenantInvalidator.Apply(new("tenant-a", 1, "v1", partition)) && tenantStore.Count == 0,
        "Tenant package notification did not clear the selected partition.");
    await tenantStore.GetDocumentAsync(partition, "v1");
    tenantStore.InvalidateTenant("tenant-a"); Require(tenantStore.Count == 0, "Tenant package invalidation failed.");
    checks.Add(new { name = "tenant-store", passed = true, transport = "public-package-api" });
#endif

    await app.StopAsync();
    await upstream.StopAsync();
    passed = true;
    Console.WriteLine($"OPTIONAL_PACKAGE_CONSUMER_PASS checks={checks.Count} assemblies={assemblies.Count} transport=loopback packageReferencesOnly=true");
}
catch (Exception exception)
{
    failure = exception.ToString();
    Console.Error.WriteLine(failure);
}
finally
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
    await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new
    {
        passed,
        framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        consumerAddress,
        upstreamAddress,
        upstreamHits,
        assemblies,
        checks,
        failure,
        limitations = new[] { "The local JavaScript fixture verifies transport; real Scalar browser behavior is covered separately.", "The allow policy does not verify a production identity provider." }
    }, new JsonSerializerOptions { WriteIndented = true }));
}
return passed ? 0 : 1;

string Argument(string name)
{
    var index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        throw new ArgumentException($"Required argument: {name} <path>");
    return args[index + 1];
}

static WebApplicationBuilder LoopbackBuilder()
{
    var builder = WebApplication.CreateBuilder(Array.Empty<string>());
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.ClearProviders();
    return builder;
}

static string Address(WebApplication app)
{
    var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    Require(new Uri(address).IsLoopback, "Host is not bound to loopback.");
    return address;
}

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
void Record(string name, HttpResponseMessage response, byte[] bytes) => checks.Add(new
{
    name,
    passed = true,
    path = response.RequestMessage!.RequestUri!.AbsolutePath,
    statusCode = (int)response.StatusCode,
    contentType = response.Content.Headers.ContentType?.ToString(),
    length = bytes.Length,
    sha256 = Hash(bytes)
});

internal sealed class ConsumerPreparation : ISwaggerDocumentPreparation, IAsyncDisposable
{
    internal static int Disposed;
    public async Task PrepareAsync(SwaggerDocumentBuildContext context, CancellationToken token)
    { await Task.Yield(); token.ThrowIfCancellationRequested(); context.Add("consumer", "prepared"); }
    public async ValueTask DisposeAsync() { await Task.Yield(); Interlocked.Increment(ref Disposed); }
}

#if NET10_0_OR_GREATER
internal sealed class ConsumerTenantSource : ISwaggerTenantDocumentSource
{
    public Task<byte[]> BuildAsync(SwaggerTenantContext tenant, string documentName, CancellationToken token) =>
        Task.FromResult(JsonSerializer.SerializeToUtf8Bytes(new { openapi = "3.0.3", info = new { title = tenant.TenantId, version = "1" }, paths = new { } }));
}
#endif
