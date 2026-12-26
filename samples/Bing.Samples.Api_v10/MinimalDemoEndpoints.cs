using Asp.Versioning;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

public static class MinimalDemoEndpoints
{
    public static void MapMinimalDemo(this WebApplication app)
    {
        var versions = app.NewApiVersionSet().HasDeprecatedApiVersion(new Asp.Versioning.ApiVersion(1, 0))
            .HasApiVersion(new Asp.Versioning.ApiVersion(2, 0)).Build();
        var group = app.MapGroup("api/v{version:apiVersion}/minimal").WithApiVersionSet(versions)
            .WithSwaggerApiGroup(SampleGroup.Minimal).WithTags("Minimal API");
        group.MapGet("items/{id:int}", Results<Ok<DemoItem>, NotFound> (int id) => id > 0
                ? TypedResults.Ok(new DemoItem(id, "v1 商品", DemoState.Ready)) : TypedResults.NotFound())
            .MapToApiVersion(new Asp.Versioning.ApiVersion(1, 0)).WithName("GetMinimalItemV1").RequireAuthorization("DemoRead");
        group.MapGet("items/{id:int}", (int id) => TypedResults.Ok(new DemoItem(id, "v2 商品", DemoState.Ready)))
            .MapToApiVersion(new Asp.Versioning.ApiVersion(2, 0)).WithName("GetMinimalItemV2").RequireAuthorization("DemoRead");
        group.MapPost("items", (DemoRequest request) => TypedResults.Ok(new DemoItem(1, request.Name, request.State)))
            .MapToApiVersion(new Asp.Versioning.ApiVersion(1, 0)).WithName("CreateMinimalItem")
            .WithMetadata(new SwaggerRequestExampleAttribute(typeof(DemoRequestExamples)), new SwaggerResponseExampleAttribute(200, typeof(DemoItemExamples)))
            .RequireAuthorization("DemoRead");
        // 该业务端点只使用显式 Bearer 凭据，不使用浏览器自动发送的登录 Cookie。
        group.MapPost("upload", (IFormFile? file, [FromForm] string? note) => TypedResults.Ok(new MinimalUploadResponse(file?.FileName, note)))
            .MapToApiVersion(new Asp.Versioning.ApiVersion(1, 0)).WithName("UploadMinimalFile")
            .RequireAuthorization("DemoRead").DisableAntiforgery();
    }
}

/// <summary>上传响应使用稳定的 Schema 名称，以支持文档校验与缓存往返。</summary>
public sealed record MinimalUploadResponse(string? FileName, string? Note);
