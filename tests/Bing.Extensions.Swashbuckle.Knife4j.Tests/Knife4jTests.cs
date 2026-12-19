using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Knife4j;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using Xunit.Abstractions;

public sealed class Knife4jTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _jar = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private const string Config = "v3/api-docs/swagger-config";

    public Knife4jTests(ITestOutputHelper output)
    {
        _output = output;
        using var zip = ZipFile.Open(_jar, ZipArchiveMode.Create);
        void Entry(string path, string value)
        {
            using var writer = new StreamWriter(zip.CreateEntry("META-INF/resources/" + path).Open());
            writer.Write(value);
        }
        Entry("doc.html", "<html><head><title></title></head><body><div id=app></div><script src=webjars/js/app.js></script></body></html>");
        Entry("webjars/js/app.js", "window.knife4j=true;");
        Entry("webjars/css/app.css", "body{}");
        Entry("private.txt", "not a public resource");
    }

    public void Dispose() => File.Delete(_jar);

    [Theory]
    [InlineData("manual", "/tenant")]
    [InlineData("", "")]
    public async Task Local_page_serves_assets_and_resolves_final_document_path(string prefix, string pathBase)
    {
        using var server = Start(prefix, pathBase);
        using var client = server.GetTestClient();
        var ui = pathBase + (prefix.Length == 0 ? "" : "/" + prefix);
        var route = ui + "/resources/knife4j/";
        foreach (var entry in new[] { route, route.TrimEnd('/'), route + "doc.html" })
            Assert.Equal(route + "index.html", (await client.GetAsync(entry)).Headers.Location?.OriginalString);
        var html = await client.GetStringAsync(route + "index.html");
        Assert.Contains("knife4j-host.js", html);
        Assert.Contains("knife4j-host.css", html);
        Assert.Contains(ui + "/index.html", html);
        Assert.DoesNotContain("/logout", html);
        Assert.DoesNotContain("authorization-help", html);
        using var config = JsonDocument.Parse(await client.GetStringAsync(route + Config));
        Assert.Equal(pathBase + "/openapi/v1.json", config.RootElement.GetProperty("urls")[0].GetProperty("url").GetString());
        Assert.Equal(pathBase, config.RootElement.GetProperty("urls")[0].GetProperty("contextPath").GetString());
        Assert.Equal("window.knife4j=true;", await client.GetStringAsync(route + "webjars/js/app.js"));
        foreach (var file in new[] { "knife4j-host.js", "knife4j-host.css", "webjars/css/app.css" })
        {
            using var response = await client.GetAsync(route + file);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route + "private.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync(route + Config, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ui + "/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(pathBase + "/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task Login_applies_to_page_configuration_and_both_sets_of_assets()
    {
        using var server = Start("docs", "/tenant", true);
        using var client = server.GetTestClient();
        foreach (var file in new[] { "doc.html", "index.html", Config, "knife4j-host.js", "authorization-help.css", "webjars/js/app.js", "webjars/css/app.css" })
        {
            using var response = await client.GetAsync("/tenant/docs/resources/knife4j/" + file);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/tenant/docs/login.html", response.Headers.Location?.OriginalString);
        }
    }

    [Theory]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Applies_the_host_policy_without_inline_initialization(SwaggerContentSecurityPolicyMode mode)
    {
        using var server = Start("docs", "", policy: new SwaggerContentSecurityPolicyOptions { Mode = mode });
        using var client = server.GetTestClient();
        using var page = await client.GetAsync("/docs/resources/knife4j/index.html");
        var policy = Assert.Single(page.Headers.GetValues("Content-Security-Policy"));
        Assert.DoesNotContain("'unsafe-inline'", policy);
        var html = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script>", html);
        Assert.Equal(mode == SwaggerContentSecurityPolicyMode.Nonce, html.Contains(" nonce=\""));
    }

    [Theory]
    [InlineData("https://example.com/openapi.json")]
    [InlineData("//example.com/doc")]
    [InlineData("/../doc")]
    public void Rejects_non_local_document_paths(string path) =>
        Assert.Throws<ArgumentException>(() => Start("docs", "", document: path));

    [Fact]
    public void Missing_ui_entry_fails_at_startup()
    {
        using (var zip = ZipFile.Open(_jar, ZipArchiveMode.Update))
            zip.GetEntry("META-INF/resources/doc.html").Delete();
        Assert.Throws<InvalidDataException>(() => Start("docs", ""));
    }

    [Theory]
    [InlineData("", "", false)]
    [InlineData("docs/reference", "/tenant", false)]
    [InlineData("docs", "/tenant", true)]
    public async Task Groups_follow_final_swagger_endpoints(string prefix, string pathBase, bool custom)
    {
        using var host = Start(prefix, pathBase, groups: true, custom: custom);
        using var client = host.GetTestClient();
        var route = pathBase + (prefix == "" ? "" : "/" + prefix) + "/resources/knife4j/";
        using var json = JsonDocument.Parse(await client.GetStringAsync(route + Config));
        var urls = json.RootElement.GetProperty("urls").EnumerateArray().ToArray();
        Assert.Equal(custom ? new[] { "Order API", "Inventory API" } : new[] { "v1", "v2" },
            urls.Select(item => item.GetProperty("name").GetString()));
        Assert.Equal(new[] { "v1", "v2" }
            .Select(id => pathBase + "/openapi/" + id + ".json"), urls.Select(item => item.GetProperty("url").GetString()));
        foreach (var item in urls)
        {
            Assert.Equal(pathBase, item.GetProperty("contextPath").GetString());
            using var doc = JsonDocument.Parse(await client.GetStringAsync(item.GetProperty("url").GetString()));
            var paths = doc.RootElement.GetProperty("paths");
            Assert.Single(paths.EnumerateObject());
            Assert.True(paths.TryGetProperty(item.GetProperty("url").GetString().EndsWith("v1.json") ? "/api/orders" : "/api/inventory", out _));
        }
    }

    [Fact]
    public async Task Mixed_groups_keep_30_orders_and_31_inventory_types()
    {
        using var host = Start("docs", "/tenant", groups: true, custom: true, openApi31: true);
        using var client = host.GetTestClient();
        using var config = JsonDocument.Parse(await client.GetStringAsync("/tenant/docs/resources/knife4j/" + Config));
        var urls = config.RootElement.GetProperty("urls");
        using var orders = JsonDocument.Parse(await client.GetStringAsync(urls[0].GetProperty("url").GetString()));
        using var inventory = JsonDocument.Parse(await client.GetStringAsync(urls[1].GetProperty("url").GetString()));
        Assert.StartsWith("3.0.", orders.RootElement.GetProperty("openapi").GetString());
        Assert.Equal("3.1.0", inventory.RootElement.GetProperty("openapi").GetString());
        var fields = inventory.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("InventoryItem").GetProperty("properties");
        Assert.Equal(new[] { "string", "null" }, fields.GetProperty("label").GetProperty("type").Deserialize<string[]>());
        Assert.Equal(new[] { "integer", "string" }, fields.GetProperty("quantity").GetProperty("type").Deserialize<string[]>());
    }

    [Fact]
    public async Task OpenApi31_post_preserves_composition_and_nested_references()
    {
        using var host = Start("docs", "/tenant", groups: true, custom: true, openApi31: true);
        using var client = host.GetTestClient();
        using var inventory = JsonDocument.Parse(await client.GetStringAsync("/tenant/openapi/v2.json"));
        var root = inventory.RootElement;
        var path = root.GetProperty("paths").GetProperty("/api/inventory");
        Assert.True(path.TryGetProperty("post", out var post), "Missing inventory POST operation.");
        var body = post.GetProperty("requestBody").GetProperty("content").GetProperty("application/json");
        Assert.Equal("#/components/schemas/InventoryWrite", body.GetProperty("schema").GetProperty("$ref").GetString());
        var schemas = root.GetProperty("components").GetProperty("schemas");
        var fields = schemas.GetProperty("InventoryWrite").GetProperty("properties");
        Assert.Equal(new[] { "#/components/schemas/Warehouse", "#/components/schemas/Supplier" },
            fields.GetProperty("source").GetProperty("oneOf").EnumerateArray().Select(x => x.GetProperty("$ref").GetString()));
        Assert.Equal(new[] { "string", "null" },
            fields.GetProperty("note").GetProperty("anyOf").EnumerateArray().Select(x => x.GetProperty("type").GetString()));
        var rows = fields.GetProperty("batches");
        Assert.Equal("array", rows.GetProperty("type").GetString());
        Assert.Equal("array", rows.GetProperty("items").GetProperty("type").GetString());
        Assert.Equal("#/components/schemas/InventoryItem", rows.GetProperty("items").GetProperty("items").GetProperty("$ref").GetString());
    }

    [Fact]
    public async Task Inventory_post_round_trips_the_documented_supplier_example()
    {
        using var host = Start("docs", "/tenant", groups: true, custom: true, openApi31: true);
        using var client = host.GetTestClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/tenant/openapi/v2.json"));
        var example = document.RootElement.GetProperty("paths").GetProperty("/api/inventory").GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("example");
        using var response = await client.PostAsJsonAsync("/tenant/api/inventory", example);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonElement.DeepEquals(example, await response.Content.ReadFromJsonAsync<JsonElement>()));
    }

    private IHost Start(string prefix, string pathBase, bool protect = false,
        SwaggerContentSecurityPolicyOptions policy = null, string document = "/openapi/v1.json",
        bool groups = false, bool custom = false, bool openApi31 = false) =>
        new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services => Configure(services, prefix, protect, policy, custom, openApi31))
            .Configure(app =>
            {
                if (pathBase.Length > 0) app.UsePathBase(pathBase);
                if (groups) app.UseSwaggerExWithKnife4jGroups(_jar);
                else app.UseSwaggerExWithKnife4j(_jar, document);
                app.UseRouting();
                app.UseEndpoints(routes => routes.MapControllers());
            })).Start();

    private static void Configure(IServiceCollection services, string prefix, bool protect, SwaggerContentSecurityPolicyOptions policy,
        bool custom = false, bool openApi31 = false)
    {
        services.AddControllers().AddApplicationPart(typeof(OrdersController).Assembly);
        services.AddSwaggerEx(options =>
        {
            options.ProjectName = "Order API";
            options.RoutePrefix = "original";
            options.UseSwaggerUIAction = ui =>
            {
                ui.RoutePrefix = prefix;
                if (!custom) return;
                ui.SwaggerEndpoint("../openapi/v1.json", "Order API");
                ui.SwaggerEndpoint("/openapi/v2.json", "Inventory API");
                ui.SwaggerEndpoint("https://example.org/external.json", "External");
            };
            options.UseSwaggerAction = swagger =>
            {
                swagger.RouteTemplate = "openapi/{documentName}.json";
                if (openApi31) swagger.CustomDocumentSerializer = new Inventory31Serializer();
            };
            options.ContentSecurityPolicy = policy;
            options.AddSwaggerGenAction = gen =>
            {
                gen.SwaggerDoc("v1", new OpenApiInfo { Title = "Order API", Version = "1" });
                gen.SwaggerDoc("v2", new OpenApiInfo { Title = "Inventory API", Version = "2" });
            };
            if (protect) options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("test", "test"));
        });
    }

    [Theory]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Knife4j_policy_is_limited_to_its_own_page(SwaggerContentSecurityPolicyMode mode)
    {
        using var server = Start("docs", "", policy: new SwaggerContentSecurityPolicyOptions
        {
            Mode = mode, PolicyFactory = Knife4jExtensions.CreateKnife4jPolicy
        });
        using var client = server.GetTestClient();
        using var page = await client.GetAsync("/docs/resources/knife4j/index.html");
        var policy = Assert.Single(page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("style-src-attr 'unsafe-hashes' 'sha256-", policy);
        Assert.Contains("worker-src blob:", policy);
        Assert.Contains("font-src 'self' data:", policy);
        Assert.DoesNotContain("'unsafe-inline'", policy);
        Assert.DoesNotContain("'unsafe-eval'", policy);
        using var swagger = await client.GetAsync("/docs/index.html");
        var original = Assert.Single(swagger.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("style-src-attr 'none'", original);
        Assert.DoesNotContain("blob:", original);
        Assert.DoesNotContain("font-src 'self' data:", original);
    }

    private sealed class Knife4jBrowserTheoryAttribute : TheoryAttribute
    {
        public Knife4jBrowserTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BING_KNIFE4J_JAR")))
                Skip = "Set BING_KNIFE4J_JAR to run the official UI in Chromium.";
        }
    }

    [Knife4jBrowserTheory]
    [InlineData(null)]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public async Task Real_bundle_loads_the_document_and_returns_to_login_after_logout(SwaggerContentSecurityPolicyMode? mode)
        => await RunBrowser(mode, false);

    [Knife4jBrowserTheory]
    [InlineData(null)]
    [InlineData(SwaggerContentSecurityPolicyMode.Nonce)]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public Task OpenApi31_model_and_debug_request(SwaggerContentSecurityPolicyMode? mode)
        => RunBrowser(mode, true);

    [Knife4jBrowserTheory]
    [InlineData(SwaggerContentSecurityPolicyMode.Hash)]
    public Task OpenApi31_named_request_examples(SwaggerContentSecurityPolicyMode mode)
        => RunBrowser(mode, true, namedExamples: true);

    private async Task RunBrowser(SwaggerContentSecurityPolicyMode? mode, bool openApi31, bool namedExamples = false)
    {
        var scenario = mode?.ToString() ?? "Off";
        var jar = Environment.GetEnvironmentVariable("BING_KNIFE4J_JAR");
        var script = Environment.GetEnvironmentVariable("BING_KNIFE4J_BROWSER");
        var evidence = Environment.GetEnvironmentVariable("BING_KNIFE4J_EVIDENCE");
        if (openApi31) evidence = Path.Combine(evidence, namedExamples ? "named" : "oas31");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        Configure(builder.Services, "docs", true,
            mode.HasValue ? new SwaggerContentSecurityPolicyOptions
            {
                Mode = mode.Value, PolicyFactory = Knife4jExtensions.CreateKnife4jPolicy
            } : null, custom: true, openApi31: openApi31);
        await using var app = builder.Build();
        app.UsePathBase("/tenant");
        app.UseSwaggerExWithKnife4jGroups(jar);
        app.MapControllers();
        await app.StartAsync();
        using var process = Process.Start(new ProcessStartInfo("node")
        {
            ArgumentList = { script, app.Urls.Single() + "/tenant/docs", Path.Combine(evidence, scenario), scenario, "groups", openApi31 ? "oas31" : "oas30", namedExamples ? "named" : "single" },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        _output.WriteLine(await stdout);
        Assert.True(process.ExitCode == 0, await stderr);
        Assert.Contains("KNIFE4J_BROWSER_PASS", await stdout);
    }
}

[ApiController]
[ApiExplorerSettings(GroupName = "v1")]
[Route("api/orders")]
public sealed class OrdersController : ControllerBase
{
    [HttpGet]
    [EndpointSummary("List orders")]
    public string[] Get() => ["order-1"];
}

[ApiController]
[ApiExplorerSettings(GroupName = "v2")]
[Route("api/inventory")]
public sealed class InventoryController : ControllerBase
{
    [HttpGet]
    [EndpointSummary("List inventory")]
    public InventoryItem Get() => new("item-1", null, 7);

    [HttpPost]
    [EndpointSummary("Save inventory")]
    public JsonElement Post([FromBody] JsonElement body) => body;
}

#nullable enable
public record InventoryItem(string Sku, string? Label, int Quantity);

// 仅替换测试宿主中的库存样本，订单仍走 Swashbuckle 的 3.0 序列化。
internal sealed class Inventory31Serializer : ISwaggerDocumentSerializer
{
    public void SerializeDocument(OpenApiDocument document, IOpenApiWriter writer, Microsoft.OpenApi.OpenApiSpecVersion version)
    {
        if (document.Info.Version != "2")
        {
            document.SerializeAsV3(writer);
            return;
        }
        writer.WriteRaw("""
            {
              "openapi": "3.1.0",
              "info": { "title": "Inventory API", "version": "2" },
              "paths": {
                "/api/inventory": {
                  "get": {
                    "tags": ["Inventory"], "summary": "List inventory", "operationId": "listInventory",
                    "responses": {
                      "200": {
                        "description": "OK",
                        "content": { "application/json": { "schema": { "$ref": "#/components/schemas/InventoryItem" } } }
                      }
                    }
                  },
                  "post": {
                    "tags": ["Inventory"], "summary": "Save inventory", "operationId": "saveInventory",
                    "requestBody": {
                      "required": true,
                      "content": {
                        "application/json": {
                          "schema": { "$ref": "#/components/schemas/InventoryWrite" },
                          "example": {
                            "sku": "draft", "label": null, "quantity": 1,
                            "source": { "supplierId": "S1" }, "note": "draft",
                            "batches": [[{ "sku": "sample-row", "label": null, "quantity": 3 }]]
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "Saved inventory",
                        "content": { "application/json": { "schema": { "$ref": "#/components/schemas/InventoryWrite" } } }
                      }
                    }
                  }
                }
              },
              "components": {
                "schemas": {
                  "Warehouse": {
                    "type": "object", "required": ["warehouseId"],
                    "properties": { "warehouseId": { "type": "string" } }
                  },
                  "Supplier": {
                    "type": "object", "required": ["supplierId"],
                    "properties": { "supplierId": { "type": "string" } }
                  },
                  "InventoryWrite": {
                    "type": "object",
                    "properties": {
                      "sku": { "type": "string" },
                      "label": { "type": ["string", "null"] },
                      "quantity": { "type": ["integer", "string"] },
                      "source": { "description": "oneOf · Warehouse | Supplier", "oneOf": [
                        { "$ref": "#/components/schemas/Warehouse" }, { "$ref": "#/components/schemas/Supplier" }
                      ] },
                      "note": { "description": "anyOf · string | null", "anyOf": [{ "type": "string" }, { "type": "null" }] },
                      "batches": { "description": "InventoryItem[][]", "type": "array", "items": {
                        "type": "array", "items": { "$ref": "#/components/schemas/InventoryItem" }
                      } }
                    }
                  },
                  "InventoryItem": {
                    "type": "object",
                    "properties": {
                      "sku": { "type": "string" },
                      "label": { "type": ["string", "null"] },
                      "quantity": { "type": ["integer", "string"] }
                    }
                  }
                }
              }
            }
            """);
    }
}
