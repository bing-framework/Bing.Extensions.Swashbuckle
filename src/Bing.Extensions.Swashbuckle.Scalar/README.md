# Bing.Extensions.Swashbuckle.Scalar

可选的 Scalar 文档入口，支持 netcoreapp3.1、net5.0、net6.0 和 net10.0。保留原 Swagger UI，并复用 Bing 核心包的文档授权、PathBase 和路由配置。

```csharp
using Bing.Swashbuckle;
using Bing.Swashbuckle.Scalar;

builder.Services.AddControllers();
builder.Services.AddSwaggerEx(options => options.RoutePrefix = "docs");
var app = builder.Build();
app.UseSwaggerExWithScalar("/deployment/assets/scalar-standalone.js");
app.MapControllers();
app.Run();
```

`UseSwaggerExWithScalar` 替代原 `UseSwaggerEx` 调用。入口为 `/docs/resources/scalar/`，默认文档地址 `/swagger/v1/swagger.json`；`documentPath` 参数可指定不含 PathBase 的应用内文档路径。

资产由宿主固定版本并部署为本地文件，启动时读取，不从 CDN 下载。本仓库验收版本为 `@scalar/api-reference` 1.86.1 的 `dist/browser/standalone.js`。不持久化 Scalar API 凭据，并关闭外部字体、遥测、AI/MCP 与开发工具入口。

文档 Cookie 和业务 API Token 独立；本包不移植 Swagger UI 的 Token 插件。宿主授权模式不提供独立 SSO 退出。支持 .NET 6 / .NET 10，完整接入和限制见仓库 `docs/scalar.md`。
