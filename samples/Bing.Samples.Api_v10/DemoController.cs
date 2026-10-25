using Asp.Versioning;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

public enum SampleGroup
{
    [SwaggerApiGroupInfo(Title = "演示", Description = "版本、授权状态与上传演示")]
    Demo,
    [SwaggerApiGroupInfo(Title = "Minimal API", Description = "端点分组、TypedResults 和版本路由")]
    Minimal
}

[ApiController]
[ApiVersion("1.0")]
[ApiVersion("2.0")]
[SwaggerApiGroup(SampleGroup.Demo)]
[Route("api/v{version:apiVersion}/demo")]
public class DemoController : ControllerBase
{
    // 本地演示同时要求两个凭据，文档的 AND 声明与运行时策略一致。
    [HttpGet("echo", Name = "DemoEcho")]
    [Authorize(Policy = "DemoBoth")]
    public DemoEchoResponse Echo([FromQuery] string? api_key) => new(
        RouteData.Values["version"]?.ToString(), Request.Headers.Authorization.ToString(),
        api_key, Request.Headers["X-Swagger-Demo"].ToString());

    [HttpPost("upload", Name = "DemoUpload")]
    [SwaggerUpload(Required = false)]
    public DemoUploadResponse Upload(IFormFile? file, [FromForm] string? note) =>
        new(file?.FileName, file?.Length ?? 0, note);

    [HttpPost("items", Name = "DemoCreateItem")]
    [Authorize(Policy = "DemoRead")]
    [SwaggerRequestExample(typeof(DemoRequestExamples))]
    [SwaggerResponseExample(200, typeof(DemoItemExamples))]
    public DemoItem Create(DemoRequest request) => new(1, request.Name, request.State);
}

public sealed record DemoEchoResponse(string? Version, string Authorization, string? ApiKey, string CustomHeader);
public sealed record DemoUploadResponse(string? FileName, long Length, string? Note);
