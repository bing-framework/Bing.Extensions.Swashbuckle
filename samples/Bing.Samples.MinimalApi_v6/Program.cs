using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Bing.Swashbuckle.Examples;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddAuthentication("DemoBearer")
    .AddScheme<AuthenticationSchemeOptions, DemoAuthenticationHandler>("DemoBearer", _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSwaggerExamples(examples => examples
    .AddDefaultProvider<DemoRequest, DemoRequestExamples>()
    .AddDefaultProvider<DemoItem, DemoItemExamples>());
builder.Services.AddSwaggerEx(options =>
{
    options.ProjectName = ".NET 6 Minimal API 示例";
    options.ApiGroupType = typeof(DemoGroup);
    options.EnableCustomIndex = true;
    options.AddSwaggerGenAction = swagger =>
    {
        swagger.ShowEnumMetadata();
        swagger.EnableExamples();
        swagger.ShowFileParameter();
        swagger.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        { Type = SecuritySchemeType.Http, Scheme = "bearer" });
        swagger.ShowAuthorizeInfo();
    };
    options.UseSwaggerUIAction = ui => ui.UseTokenStorage("Bearer");
});
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseSwaggerEx();
app.MapControllers();
// .NET 6 使用显式 Produces/Accepts；完整版本路由和 TypedResults 见 .NET 10 示例。
app.MapPost("/minimal/items", (DemoRequest request) => Results.Ok(new DemoItem(1, request.Name, request.State)))
    .WithName("CreateMinimalItem").WithTags("Minimal API")
    .WithSwaggerApiGroup(DemoGroup.Mixed).RequireAuthorization()
    .Accepts<DemoRequest>("application/json").Produces<DemoItem>()
    .WithMetadata(new SwaggerRequestExampleAttribute(typeof(DemoRequestExamples)),
        new SwaggerResponseExampleAttribute(200, typeof(DemoItemExamples)));
// .NET 6 读取 multipart 表单，避免使用该框架尚不支持的隐式 IFormFile 参数绑定。
app.MapPost("/minimal/upload", async (HttpRequest request) =>
    {
        var form = await request.ReadFormAsync();
        return Results.Ok(new { length = form.Files.GetFile("file")?.Length ?? 0, note = form["note"].ToString() });
    })
    .WithName("UploadOptionalFile").WithTags("Minimal API")
    .WithSwaggerApiGroup(DemoGroup.Mixed).RequireAuthorization()
    .Accepts<UploadForm>("multipart/form-data").Produces<object>()
    .WithMetadata(new SwaggerUploadAttribute { FieldName = "file", Required = false });
app.MapGet("/", () => Results.Redirect("/swagger/index.html"));
app.Run();

public enum DemoGroup { Mixed }
public sealed class UploadForm { public IFormFile? File { get; set; } public string? Note { get; set; } }

[ApiController, Route("controller/items"), SwaggerApiGroup(DemoGroup.Mixed)]
public sealed class ItemsController : ControllerBase
{
    [HttpGet]
    public DemoItem Get() => new(1, "Controller 与 Minimal API 共用分组", DemoState.Ready);
}
