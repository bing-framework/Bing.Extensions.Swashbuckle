# 可选 Scalar 文档界面

`Bing.Extensions.Swashbuckle.Scalar` 支持 netcoreapp3.1、net5.0、net6.0、net8.0、net9.0 和 net10.0。NuGet 按项目目标框架选择匹配的适配器和核心程序集。各目标复用核心的文档、授权和路径配置，保留原 Swagger UI 入口。

也可安装[可选静态资源包](ui-assets.md)，省去手动部署文件和传入路径的步骤。下文保留自行准备资源的接入方式。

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

如需从 Swagger UI 切换到 Scalar 并保留当前分组，可用 `app.UseSwaggerEx(options => options.UseScalar(scriptFile));`。同时启用 Knife4j 的用法见 [三套 UI 共用管线](knife4j.md#三套-ui-共用管线)。

## 多文档切换

已有多个 SwaggerDoc 的应用可以用以下调用替换单文档入口。

```csharp
app.UseSwaggerExWithScalarGroups("assets/scalar-standalone.js");
```

Scalar 使用 Swagger UI 最终的本地文档名称和顺序。手动配置 SwaggerEndpoint 时，相对地址按 Swagger UI 目录解析，根路径按应用根目录解析。地址不用写 PathBase。与 Knife4j 一样，分组会跳过外部地址、查询串和片段，请至少配置一个本地文档。

在 /tenant 下部署时，文档本身也要通过 servers 指明业务接口基路径。分组入口只处理文档地址，调试请求仍遵循 OpenAPI 文档中的服务器配置。

## 行为边界

- 启用核心独立文档授权或宿主授权时，页面、JS 资源纳入该授权边界；未登录不可访问。未配置授权时保持公开文档行为。独立模式提供原文档退出链接，退出后资源和文档立即受限。
- 宿主授权模式不调用宿主 SignOut，也不显示独立退出链接。
- 关闭凭据持久化、默认远程字体、遥测、AI/MCP 入口和部署工具栏；不配置远程请求代理。
- 现有 Swagger UI Token 插件仅作用于 Swagger UI。Scalar 使用自己的临时授权状态，不跨 UI 自动共享业务 Token。
- 内置文档登录启用时，导航提供“授权说明”。文档登录只授予文档访问权限，使用 Test Request 调用受保护的业务接口时仍需业务凭据。说明窗口不读取或同步 Token。
- 默认页面保留内联初始化脚本；设置 `ContentSecurityPolicy` 后改用外部脚本与安全配置载体。Scalar 1.86.1 的动态样式仍要求宿主显式配置页级例外，见 [CSP 接入与兼容矩阵](content-security-policy.md)。

六个目标均覆盖根路径、PathBase、最终前缀、文档地址、资源保护及非法地址。Chromium 使用 Scalar 1.86.1 在每个目标上分别验证关闭 CSP、Nonce 和 Hash 三种配置。每组都覆盖登录、授权说明、桌面搜索入口、390 像素宽度下的搜索与结果跳转、调试、退出及外部请求检查。

宽度不超过 480 像素时，内嵌资源 `scalar-mobile.css` 允许只读请求头换行并为信息按钮留出空间。移动端使用 390 × 844 视口，检查请求路径和 `accept` 值的末尾可见且文字不遮挡按钮，发送请求并检查全部 80 条记录，滚到 `order-80` 核对可见性。桌面端使用 1440 × 900 视口，将浏览器系统颜色偏好设为深色后重新加载并调试。对应截图为 `mobile.png`、`mobile-response-end.png` 和 `desktop.png`。

启用 CSP 的两组测试使用[文档中的 Scalar 页面样式例外](content-security-policy.md)，保留外部初始化脚本。该例外需要宿主显式配置。结果保存在各运行时目录的 `result.json`、`Nonce/result.json` 和 `Hash/result.json`。

默认测试 net6、net8、net9 和 net10。安装对应 ASP.NET Core 运行时后，使用 `-p:ScalarLegacyTests=true` 测试 netcoreapp3.1 和 net5，避免日常开发依赖旧运行时。旧目标使用支持它们的 xUnit 适配器。以下命令假定已按上文安装 Scalar，在 `tests/browser` 执行过 `npm ci` 和 `npx playwright install chromium`。

```powershell
$env:BING_SCALAR_BROWSER = (Resolve-Path tests/browser/scalar-compat.cjs).Path
$env:BING_SCALAR_SCRIPT = (Resolve-Path eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js).Path
$env:BING_SCALAR_EVIDENCE = (New-Item -ItemType Directory -Force artifacts/scalar-compat).FullName
dotnet test tests/Bing.Extensions.Swashbuckle.Scalar.Tests -c Release -p:ScalarLegacyTests=true
dotnet test tests/Bing.Extensions.Swashbuckle.Scalar.Tests -c Release
```

未设置 `BING_SCALAR_BROWSER` 时，浏览器用例会标为跳过。可选模块 CI 检查六组按实际运行时版本分目录保存的浏览器结果。

2026-12-02 后续验收：V01 已关闭。`tests/browser/followup.cjs` 默认挂载 `/gateway`，通过真实 Scalar 原生 Token 输入框验证业务接口 401→200→401；成功请求的 Bearer 头、样例正文和响应正文均有断言，清空 Token 后文档 Cookie 仍有效，文档退出后 JSON/JS 重新受限。固定版本在 Token 为空时可能发出仅有 `Bearer` 的空凭据头，服务端仍正确返回 401；测试不误把它当作有效 Token。

正式证据为 `artifacts/optimization-20261202/browser-sealed/result.json` 与 `scalar-api.json`。页面错误、外部资源请求均为 0；未通过页面脚本直接注入业务头绕过 UI。`--path-base /gateway` 可用于样例部署验证；CI 调用该浏览器脚本并保存 `artifacts/fluentvalidation/followup-browser`。

独立消费测试默认用 fixture 验证脚本传输。加上 [浏览器验证开关](knife4j.md#独立包浏览器验证) 可使用真实 Scalar，验证从订单切换到 3.1 库存文档、可空类型和二维数组展示，以及发送和回读复杂 JSON 示例。其他旧框架和跨 UI Token 的后续方案见 [优化方案](optimization-solutions-2026-12-02.md)。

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
