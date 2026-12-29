# Bing.Extensions.Swashbuckle.Scalar

可选的 Scalar 文档入口，提供 netcoreapp3.1、net5.0、net6.0、net8.0、net9.0 和 net10.0 程序集。NuGet 按项目目标框架选择匹配的适配器和核心包。保留原 Swagger UI，并复用 Bing 核心包的文档授权、PathBase 和路由配置。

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

多文档应用可改用 `app.UseSwaggerExWithScalarGroups("/deployment/assets/scalar-standalone.js");`，沿用 Swagger UI 的本地分组名称和顺序，自动加入 PathBase。两个入口只调用一个。

资产由宿主固定版本并部署为本地文件，启动时读取，不从 CDN 下载。本仓库验收版本为 `@scalar/api-reference` 1.86.1 的 `dist/browser/standalone.js`。不持久化 Scalar API 凭据，并关闭外部字体、遥测、AI/MCP 与开发工具入口。

文档 Cookie 和业务 API Token 独立；本包不移植 Swagger UI 的 Token 插件。宿主授权模式不提供独立 SSO 退出。完整接入和限制见仓库 `docs/scalar.md`。
