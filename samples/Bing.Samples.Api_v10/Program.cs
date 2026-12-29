using Asp.Versioning;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Authentication;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
var exportDirectory = builder.Configuration["export-openapi"];
var swagger2 = builder.Configuration.GetValue<bool>("export-swagger2");
if (!string.IsNullOrWhiteSpace(exportDirectory))
    builder.Services.AddSingleton<Microsoft.AspNetCore.Hosting.Server.IServer, OfflineExportServer>();
builder.Services.AddControllers();
builder.Services.AddAuthentication("DemoBearer")
    .AddScheme<AuthenticationSchemeOptions, DemoAuthenticationHandler>("DemoBearer", _ => { })
    .AddScheme<AuthenticationSchemeOptions, DemoAuthenticationHandler>("DemoQueryKey", _ => { });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("DemoRead", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("DemoBoth", policy => policy.AddAuthenticationSchemes("DemoBearer", "DemoQueryKey")
        .RequireAssertion(context => context.User.Identities.Any(identity => identity.AuthenticationType == "DemoBearer") &&
                                     context.User.Identities.Any(identity => identity.AuthenticationType == "DemoQueryKey")));
});
builder.Services.AddSwaggerExamples(options => options
    .AddDefaultProvider<DemoRequest, DemoRequestExamples>()
    .AddDefaultProvider<DemoItem, DemoItemExamples>());
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new Asp.Versioning.ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    // 示例退役策略仅应用于 1.0，实际日期和迁移地址由宿主提供。
    options.Policies.Sunset(1, 0).Effective(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
        .Link("https://api.example.test/migrate/v2").Title("Migrate to v2");
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});
builder.Services.AddSwaggerEx(options =>
{
    options.ProjectName = ".NET 10 Swagger 示例";
    options.RoutePrefix = "docs";
    options.UseSwaggerAction = swagger => swagger.OpenApiVersion = swagger2
        ? Microsoft.OpenApi.OpenApiSpecVersion.OpenApi2_0
        : Microsoft.OpenApi.OpenApiSpecVersion.OpenApi3_0;
    options.EnableCustomIndex = true;
    options.EnableApiVersion = true;
    options.ApiVersionSuccessors["1.0"] = "v2";
    options.EnableCached = true;
    options.ApiGroupType = typeof(SampleGroup);
    // 示例凭据仅用于本地演示；部署时从密钥配置提供，不要沿用演示密码。
    options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser(
        builder.Configuration["Swagger:User"] ?? "swagger",
        builder.Configuration["Swagger:Password"] ?? "swagger-demo"));
    options.AddSwaggerGenAction = swagger =>
    {
        swagger.IncludeXmlCommentsFromAssemblies(xml =>
        {
            xml.Assemblies.Add(typeof(Program).Assembly);
            xml.Assemblies.Add(typeof(Bing.Samples.Contracts.DocumentationRequest).Assembly);
        });
        // Controller 端点以稳定路由名称生成 operationId；Minimal API 使用 WithName。
        swagger.CustomOperationIds(description => description.ActionDescriptor.AttributeRouteInfo?.Name
            ?? description.ActionDescriptor.EndpointMetadata.OfType<Microsoft.AspNetCore.Routing.IEndpointNameMetadata>().LastOrDefault()?.EndpointName);
        swagger.ShowEnumDescription();
        swagger.ShowEnumMetadata();
        swagger.EnableExamples();
        swagger.ShowFileParameter();
        swagger.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
        swagger.AddSecurityDefinition("QueryKey", new OpenApiSecurityScheme
        { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Query, Name = "api_key" });
        swagger.ShowAuthorizeInfo(security =>
        {
            security.DefaultSecurityScheme = "Bearer";
            security.AuthenticationSchemeMappings["DemoBearer"] = "Bearer";
            security.AuthenticationSchemeMappings["DemoQueryKey"] = "QueryKey";
            security.RequirementsSelector = (_, metadata) => metadata.Any(item => item.Policy == "DemoBoth")
                ? new[] { new OpenApiSecurityRequirement
                {
                    [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = Array.Empty<string>(),
                    [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "QueryKey" } }] = Array.Empty<string>()
                } } : null;
        });
    };
    options.UseSwaggerUIAction = ui =>
    {
        ui.UseInternalResources();
        ui.UseTranslate();
        ui.UseTokenStorage(settings =>
        {
            settings.SecurityDefinitions.Add("Bearer");
            settings.SecurityDefinitions.Add("QueryKey");
            settings.CacheType = Enum.TryParse<WebCacheType>(builder.Configuration["Swagger:TokenStorage"], out var storage) ? storage : WebCacheType.Session;
        });
        ui.UseRequestInterceptor("async function(request) { request.headers['X-Swagger-Demo'] = 'custom-interceptor'; return request; }");
        ui.ConfigObject.AdditionalItems["onComplete"] = "async function() { window.swaggerDemoReady = true; return 'ready'; }";
    };
});
if (string.IsNullOrWhiteSpace(exportDirectory) && builder.Configuration["Swagger:Redis"] is { Length: > 0 } redis)
    builder.Services.AddRedisDocumentation(redis, builder.Configuration.GetRequiredSection("Swagger"));
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseSwaggerEx();
app.MapControllers();
app.MapMinimalDemo();
app.MapGet("/", () => Results.Redirect("/docs/index.html"));
if (!string.IsNullOrWhiteSpace(exportDirectory))
{
    // 启动路由和 ApiExplorer 生命周期，OfflineExportServer 不创建任何网络监听。
    await app.StartAsync();
    try
    {
        var files = await app.Services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = exportDirectory;
            options.Preset = builder.Configuration.GetValue<SwaggerExportPreset>("export-preset");
            options.SerializeAsV2 = swagger2;
            options.TransformDocument = (_, document) => document.Servers = new List<OpenApiServer>
                { new() { Url = "https://api.example.test" } };
        });
        foreach (var file in files) Console.WriteLine(file);
    }
    finally { await app.StopAsync(); await app.DisposeAsync(); }
    return;
}
app.Run();

public partial class Program { }
