#if NET10_0_OR_GREATER
using System.Text.Json;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Aggregation;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Knife4j;
using Bing.Swashbuckle.Scalar;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;

internal static class BrowserHost
{
    private static async Task<WebApplication> StartUpstream()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapGet("/spec", () => Results.Text("""
            {"openapi":"3.0.3","info":{"title":"Billing API","version":"1"},"paths":{"/invoices":{"get":{"tags":["Billing"],"summary":"List invoices","responses":{"200":{"description":"OK"}}}}}}
            """, "application/json"));
        await app.StartAsync();
        return app;
    }

    public static async Task RunAsync(string ui)
    {
        var catalog = ui == "combined-assets";
        await using var upstream = catalog ? await StartUpstream() : null;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers();
        if (upstream != null)
        {
            // 测试宿主将聚合入口放在文档授权目录内。此处只模拟已批准的宿主策略。
            builder.Services.AddAuthorization(o => o.AddPolicy("Catalog", policy => policy.RequireAssertion(_ => true)));
            builder.Services.AddSwaggerDocumentAggregation(o => o.Services.Add("billing", new SwaggerAggregationService
            {
                DocumentUri = new Uri(upstream.Urls.Single() + "/spec")
            }));
        }
        builder.Services.AddSwaggerEx(options =>
        {
            options.RoutePrefix = ui == "combined-nonce" ? "" : "docs";
            options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("test", "test"));
            options.UseSwaggerAction = swagger =>
            {
                swagger.RouteTemplate = "openapi/{documentName}.json";
                swagger.PreSerializeFilters.Add((doc, _) =>
                {
                    if (doc.Info.Version == "1")
                        doc.Paths["/api/orders"].Operations[OperationType.Get].Security = doc.SecurityRequirements;
                });
                swagger.CustomDocumentSerializer = new Inventory31Serializer("/tenant");
            };
            options.UseSwaggerUIAction = settings =>
            {
                settings.SwaggerEndpoint(ui == "combined-nonce" ? "openapi/v1.json" : "../openapi/v1.json", "Order API");
                settings.SwaggerEndpoint("/openapi/v2.json", "Inventory API");
            };
            options.AddSwaggerGenAction = gen =>
            {
                gen.SwaggerDoc("v1", new OpenApiInfo { Title = "Order API", Version = "1" });
                gen.SwaggerDoc("v2", new OpenApiInfo { Title = "Inventory API", Version = "2" });
                gen.AddSecurityDefinition("Authorization", new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
                });
                gen.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecurityScheme { Reference = new OpenApiReference
                        { Type = ReferenceType.SecurityScheme, Id = "Authorization" } }] = Array.Empty<string>()
                });
            };
        });
        await using var app = builder.Build();
        app.UsePathBase("/tenant");
        if (catalog)
        {
            app.UseAuthorization();
            app.UseSwaggerEx(options =>
            {
                options.ProjectName = "Demo Portal";
                options.AddAggregatedDocument("Billing API", "/docs/resources/catalog/billing");
                options.DefaultDocumentName = "Billing API";
                options.UseKnife4j();
                options.UseScalar(configure: scalar =>
                {
                    scalar.Theme = "purple";
                    scalar.HideSearch = true;
                    scalar.HideTestRequestButton = true;
                });
            });
            app.MapSwaggerDocumentAggregation("Catalog", "/docs/resources/catalog/{serviceId}");
        }
        else if (ui.StartsWith("combined", StringComparison.Ordinal))
            app.UseSwaggerEx(options =>
            {
                if (ui != "combined")
                    options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
                    {
                        Mode = ui == "combined-hash" ? SwaggerContentSecurityPolicyMode.Hash : SwaggerContentSecurityPolicyMode.Nonce,
                        PolicyFactory = context => context.Page == SwaggerContentSecurityPolicyPage.Scalar
                            ? context.DefaultPolicy.Replace("style-src-attr 'none'",
                                "style-src-elem 'self' 'unsafe-inline'; style-src-attr 'unsafe-inline'")
                            : Knife4jExtensions.CreateKnife4jPolicy(context)
                    };
                options.UseScalar(Environment.GetEnvironmentVariable("BING_SCALAR_SCRIPT")!);
                options.UseKnife4j(Environment.GetEnvironmentVariable("BING_KNIFE4J_JAR")!);
            });
        else if (ui == "knife4j")
            app.UseSwaggerExWithKnife4jGroups(Environment.GetEnvironmentVariable("BING_KNIFE4J_JAR")!);
        else
            app.UseSwaggerExWithScalarGroups(Environment.GetEnvironmentVariable("BING_SCALAR_SCRIPT")!);
        app.MapControllers();
        await app.StartAsync();
        Console.WriteLine("UI_HOST=" + app.Urls.Single());
        await app.WaitForShutdownAsync();
    }
}

[ApiController, Route("api/orders"), ApiExplorerSettings(GroupName = "v1")]
public sealed class OrdersController : ControllerBase
{
    [HttpGet, EndpointSummary("List orders")]
    public IActionResult Get() => Request.Headers.Authorization == "Bearer ui-test" ? Ok(new[] { "order-1" }) : Unauthorized();
}

[ApiController, Route("api/inventory"), ApiExplorerSettings(GroupName = "v2")]
public sealed class InventoryController : ControllerBase
{
    [HttpPost]
    public JsonElement Post([FromBody] JsonElement body) => body;
}
#endif
