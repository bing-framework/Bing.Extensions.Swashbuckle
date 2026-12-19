using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Bing.Swashbuckle.Examples;
using Bing.Swashbuckle.FluentValidation;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerUI;

var builder = WebApplication.CreateBuilder(args);
var exportDirectory = builder.Configuration["export-openapi"];
if (!string.IsNullOrWhiteSpace(exportDirectory))
    builder.Services.AddSingleton<Microsoft.AspNetCore.Hosting.Server.IServer, OfflineExportServer>();

builder.Services.AddControllers();
builder.Services.AddAuthentication("DemoBearer")
    .AddScheme<AuthenticationSchemeOptions, DemoBearerHandler>("DemoBearer", _ => { });
builder.Services.AddAuthorization();

builder.Services.AddScoped<AddressValidator>();
builder.Services.AddScoped<DemoItemValidator>();
builder.Services.AddScoped<IValidator<DemoDto>, DemoDtoValidator>();
builder.Services.AddScoped<IValidator<UploadRequest>, UploadRequestValidator>();
builder.Services.AddSwaggerExamples(options => options
    .AddDefaultProvider<DemoDto, DemoDtoExamples>());

builder.Services.AddSwaggerEx(options =>
{
    options.ProjectName = "FluentValidation Swagger 示例";
    options.RoutePrefix = "docs";
    options.EnableCustomIndex = true;
    options.EnableCached = true;
    if (builder.Configuration["csp"] is "nonce" or "hash")
        options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
        {
            Mode = builder.Configuration["csp"] == "hash" ? SwaggerContentSecurityPolicyMode.Hash : SwaggerContentSecurityPolicyMode.Nonce,
            PolicyFactory = context => context.Page == SwaggerContentSecurityPolicyPage.Scalar
                // Scalar 1.86.1 的主题/CodeMirror 不支持完整 style nonce；例外只限 Scalar 页。
                ? context.DefaultPolicy.Replace("style-src-attr 'none'", "style-src-elem 'self' 'unsafe-inline'; style-src-attr 'unsafe-inline'")
                : context.DefaultPolicy
        };
    options.ApiVersions.Add(new ApiVersion { Version = "v1", Description = "FluentValidation 示例 API" });
    // 仅用于本地演示 Swagger UI 登录，不作为生产凭据配置。
    options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser("swagger", "swagger-demo"));
    options.AddSwaggerGenAction = swagger =>
    {
        swagger.CustomOperationIds(description => description.ActionDescriptor.AttributeRouteInfo?.Name
            ?? description.ActionDescriptor.EndpointMetadata.OfType<IEndpointNameMetadata>().LastOrDefault()?.EndpointName);
        swagger.ShowEnumMetadata();
        swagger.EnableExamples(examples => examples.Mode = SwaggerExamplesMode.Multiple);
        swagger.ShowFileParameter();
        swagger.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "本地示例令牌：demo-token"
        });
        swagger.ShowAuthorizeInfo(security =>
        {
            security.DefaultSecurityScheme = "Bearer";
            security.AuthenticationSchemeMappings["DemoBearer"] = "Bearer";
        });
    };
    options.UseSwaggerUIAction = ui =>
    {
        ui.UseInternalResources();
        ui.UseTranslate();
        if (builder.Configuration["registered-callbacks"] == "true")
        {
            ui.InjectJavascript("./registered-callback-demo.js");
            ui.UseRegisteredCallbacks(onComplete: "ready");
        }
        ui.UseTokenStorage(settings =>
        {
            settings.SecurityDefinitions.Add("Bearer");
            settings.CacheType = WebCacheType.Session;
        });
    };
});

builder.Services.AddSwaggerFluentValidation(options =>
{
    options.AddModel<DemoDto, DemoDtoValidator>();
    options.AddModel<UploadRequest, UploadRequestValidator>();
    options.AddChild<DemoDto, DemoDtoValidator, AddressDto, AddressValidator>(model => model.Address!);
    options.AddCollectionChild<DemoDto, DemoDtoValidator, DemoItemDto, DemoItemValidator>(model => model.Items!);
    options.UsePortablePatternFor<AddressDto, AddressValidator>(model => model.PostalCode, "^[A-Z0-9]{5,10}$");
    options.SelectOperation = context => context.OperationId switch
    {
        "UpdateDemo" or "UpdateMinimalDemo" => SwaggerValidationSelection.For<DemoDtoValidator>("Update"),
        "CreateDemo" or "CreateMinimalDemo" => SwaggerValidationSelection.For<DemoDtoValidator>(),
        _ => null
    };
});

var app = builder.Build();
var pathBase = builder.Configuration["path-base"];
if (!string.IsNullOrWhiteSpace(pathBase))
{
    app.UsePathBase(pathBase);
    app.UseRouting();
}
if (builder.Configuration["registered-callbacks"] == "true")
{
    if (builder.Configuration["csp"] is not ("nonce" or "hash"))
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Content-Security-Policy"] = "script-src 'self' 'unsafe-inline'; object-src 'none'";
            await next();
        });
    app.MapGet("/docs/registered-callback-demo.js", () => Results.Text(
        "window.BingSwaggerCallbackRegistry = { ready: function(){ window.registeredCallbackReady = true; } };", "text/javascript")).ExcludeFromDescription();
}
app.UseAuthentication();
app.UseAuthorization();
var scalarScript = builder.Configuration["scalar-script"];
if (!string.IsNullOrWhiteSpace(scalarScript))
    Bing.Swashbuckle.Scalar.ScalarReferenceExtensions.UseSwaggerExWithScalar(app, scalarScript);
else app.UseSwaggerEx();
app.MapControllers();
app.MapFluentValidationMinimalApi();
app.MapGet("/", (HttpContext context) => Results.Redirect(context.Request.PathBase + "/docs/index.html")).ExcludeFromDescription();

if (!string.IsNullOrWhiteSpace(exportDirectory))
{
    // OfflineExportServer initializes the normal endpoint and ApiExplorer pipeline without binding a network port.
    await app.StartAsync();
    try
    {
        var files = await app.Services.ExportSwaggerAsync(options =>
        {
            options.OutputDirectory = exportDirectory;
            options.Preset = builder.Configuration.GetValue<SwaggerExportPreset>("export-preset");
        });
        foreach (var file in files) Console.WriteLine(file);
    }
    finally
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }
    return;
}

app.Run();

public partial class Program { }
