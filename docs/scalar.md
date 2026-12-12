# 可选 Scalar 文档界面

`Bing.Extensions.Swashbuckle.Scalar` 为独立 net6.0 / net10.0 模块，两个目标共用实现，复用核心的文档、授权和路径配置。Swagger UI 保留原入口。核心五目标及已有依赖不变。

## 接入

```csharp
using Bing.Swashbuckle.Scalar;

// services.AddSwaggerEx(...) 与原配置相同；PathBase、宿主认证须先接入。
app.UseSwaggerExWithScalar("assets/scalar-standalone.js", "/swagger/v1/swagger.json");
// 此方法已经调用 UseSwaggerEx，应用只调用这个入口一次。
```

当 Swagger UI 前缀为 `docs`，Scalar 位于 `/docs/resources/scalar/`；根前缀位于 `/resources/scalar/`。PathBase 自动加入页面链接和文档地址。第二参数为应用内绝对路径，不含 PathBase；不接受外部 URL、查询、片段或路径跳转。

第三方脚本必须由宿主提供本地固定版本文件。启动时读取文件，不在请求期间读取磁盘或访问 CDN。仓库验证版本锁定在 `eng/scalar/package.json` / lockfile 的 `@scalar/api-reference` 1.86.1：

```powershell
Push-Location eng/scalar
npm ci --ignore-scripts
Pop-Location
dotnet run --project samples/Bing.Samples.FluentValidation -c Release -f net10.0 -- --scalar-script "$pwd/eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js"
```

发布时将该 standalone 文件及适用的第三方许可随宿主部署；本适配 NuGet 不内置第三方 JS。CI 锁定依赖并执行 npm audit。部署方自行选其他版本时应重新验证，不等同于自动支持所有版本。

## 行为边界

- 启用核心独立文档授权或宿主授权时，页面、JS 资源纳入该授权边界；未登录不可访问。未配置授权时保持公开文档行为。独立模式提供原文档退出链接，退出后资源和文档立即受限。
- 宿主授权模式不调用宿主 SignOut，也不显示独立退出链接。
- 关闭凭据持久化、默认远程字体、遥测、AI/MCP 入口和部署工具栏；不配置远程请求代理。
- 现有 Swagger UI Token 插件仅作用于 Swagger UI。Scalar 使用自己的临时授权状态，不跨 UI 自动共享业务 Token。
- 文档登录仅授予文档访问。业务调试请求仍需要业务凭据。
- 默认页面保留内联初始化脚本；设置 `ContentSecurityPolicy` 后改用外部脚本与安全配置载体。Scalar 1.86.1 的动态样式仍要求宿主显式配置页级例外，见 [CSP 接入与兼容矩阵](content-security-policy.md)。

TestServer 在 net6/net10 覆盖根路径、PathBase、最终前缀、文档地址、资源保护及非法地址。浏览器回归使用真实固定版本资源验证登录、页面加载、调试请求、退出和无外部资源请求。Knife4j、net5/netcoreapp3.1 适配和跨 UI Token 仍属于后续独立选项。

2026-12-02 后续验收：V01 已关闭。`tests/browser/followup.cjs` 默认挂载 `/gateway`，通过真实 Scalar 原生 Token 输入框验证业务接口 401→200→401；成功请求的 Bearer 头、样例正文和响应正文均有断言，清空 Token 后文档 Cookie 仍有效，文档退出后 JSON/JS 重新受限。固定版本在 Token 为空时可能发出仅有 `Bearer` 的空凭据头，服务端仍正确返回 401；测试不误把它当作有效 Token。

正式证据为 `artifacts/optimization-20261202/browser-sealed/result.json` 与 `scalar-api.json`。页面错误、外部资源请求均为 0；未通过页面脚本直接注入业务头绕过 UI。`--path-base /gateway` 可用于样例部署验证；CI 调用该浏览器脚本并保存 `artifacts/fluentvalidation/followup-browser`。

O08 的独立 nupkg consumer 验证本地包及脚本字节传输，使用 fixture 而非完整第三方 UI；真实浏览器行为以本节证据为准。Knife4j、其他旧框架和跨 UI Token 的后续方案见 [优化方案](optimization-solutions-2026-12-02.md)。

## net6 兼容验证（2026-12-03）

Scalar 两目标单元测试各 27 项通过。net6 的真实浏览器验证登录、PathBase、原生 Token 的 401→200→401、退出撤销及零外部资源请求，并分别验证 nonce/hash CSP；net10 的同一 followup 及 nonce/hash CSP 也已复测。证据位于 `artifacts/continuation-20261203/scalar`、`browser-net6`、`browser-net10`，以及 `csp-net6-nonce`、`csp-net6-hash`、`csp-net10-nonce` 和 `csp-net10-hash`。这些结果验证固定 Scalar 1.86.1，并不扩大第三方脚本版本范围。

```powershell
dotnet test tests/Bing.Extensions.Swashbuckle.Scalar.Tests -c Release
dotnet build samples/Bing.Samples.FluentValidation -c Release -f net6.0
$env:TEST_FRAMEWORK = 'net6.0' # followup.cjs / csp.cjs 默认 net10.0
node tests/browser/followup.cjs
$env:CSP_MODE = 'nonce' # hash 模式另执行一次，使用独立输出目录
node tests/browser/csp.cjs
pwsh -File eng/verify-optional-package-consumer.ps1 -Framework net6.0
```

浏览器所需离线 HTML 与环境变量见 [浏览器说明](../tests/browser/README.md)。包消费者分别验证 net6 的核心/Scalar 和 net10 的核心/Scalar/Aggregation，使用隔离还原目录并核对实际加载程序集与候选包 SHA-256。
