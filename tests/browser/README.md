# 浏览器回归

在仓库根目录执行：

```sh
dotnet build samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj -c Release
npm ci --prefix tests/browser
npm exec --prefix tests/browser -- playwright install chromium
npm test --prefix tests/browser
```

需要 Node 20+、.NET 10 SDK 和 Chromium。Linux CI 用 `playwright install --with-deps chromium` 安装系统依赖。使用已安装的 Edge 时设置环境变量 `BROWSER_CHANNEL=msedge`，无需下载 Chromium。

运行器为 Session、Local 两个模式分别启动随机端口的示例进程，并在结束或失败时停止进程。结果、截图和服务器日志保存在 `artifacts/browser`。测试使用示例账号，不连接生产环境。

覆盖错误凭据页面恢复、登录、翻译脚本、Bearer/Header、API Key/Query、异步请求拦截器与完成回调、Try it out、刷新恢复、清除授权、空文件上传、移动视口、POST 退出与旧 Cookie 重放拒绝。唯一允许的 console error 是专门错误登录步骤中登录 URL 的预期 401；其他 error/warning 和 pageerror 均使测试失败。

同时遍历示例的全部文档入口，验证 Minimal v1/v2、受约束路由的示例和命名上传响应，并实际执行 Minimal 上传。`oauth-storage.cjs` 加载示例交付的真实 Swagger UI 与存储脚本，仅用 Playwright 模拟文档及 token 服务；通过 OAuth2 client credentials 动作、刷新、切换文档、单方案退出和 Try it out 验证授权恢复，不需要外部 OAuth 服务。

## 离线交付页面回归

先运行 `./eng/export-documents.ps1 -OutputDirectory artifacts/openapi`，再运行：

```powershell
$env:BROWSER_CHANNEL = 'msedge' # 本机使用 Edge；CI 使用已安装的 Chromium
node tests/browser/offline.cjs artifacts/openapi artifacts/offline-browser
```

以断网 context 打开全部六份独立 HTML，验证接口目录、完整模型展开、有效页面标题和正文、零网络资源请求、零控制台错误，以及 1365x900 / 390x844 布局。此脚本无需启动 HTTP 服务。

## 新模块与优化项回归

先构建 `samples/Bing.Samples.FluentValidation` 的 Release/net10.0（或 net6.0），执行该示例的 `--export-openapi` 到 `artifacts/fluentvalidation/openapi`，再在 `eng/scalar` 执行 `npm ci --ignore-scripts` 恢复固定版本资产。运行：

```powershell
$env:TEST_FRAMEWORK = 'net10.0' # 也支持 net6.0；两个脚本默认 net10.0
$env:FOLLOWUP_OUTPUT = 'artifacts/followup-browser-net10'
$env:FOLLOWUP_OFFLINE = 'artifacts/fluentvalidation/openapi/openapi-v1.html'
node tests/browser/followup.cjs
```

脚本启动随机端口的 FV 示例，验证 Scalar 页面/本地 JS、独立登录、原生 Token 的业务请求 401→200→401、退出后资源保护；验证注册表回调在没有 `unsafe-eval` 的 CSP 下工作，以及断网 HTML 搜索、长模型名称和 390px 布局。结果和截图写入 `FOLLOWUP_OUTPUT`，默认 `artifacts/fluentvalidation/followup-browser`。真实 IdP、Redis 集群和 Scalar 业务 Token 插件迁移不在该脚本范围内。

## O07 CSP 两种模式回归

构建上述 FV 示例并恢复固定 Scalar 资产后，分别执行：

```powershell
$env:CSP_MODE = 'nonce'
$env:CSP_OUTPUT = 'artifacts/csp/browser-nonce'
node tests/browser/csp.cjs
$env:CSP_MODE = 'hash'
$env:CSP_OUTPUT = 'artifacts/csp/browser-hash'
node tests/browser/csp.cjs
```

覆盖登录、Swagger 注册回调/Token 恢复/实际请求/退出、真实 OAuth 弹窗回调、Scalar 请求体编辑和原生 Token 的 401→200→401、PathBase 与旧 MVC 资源别名保护。正常流程必须没有 CSP violation；额外注入的无授权脚本、样式和跨域连接必须被拦截。结果与截图写入 `CSP_OUTPUT`；每个运行目录应独立保存。Scalar 样式使用宿主明确提供的页级例外，严格范围与兼容矩阵见 [CSP 接入说明](../../docs/content-security-policy.md)。CI 已接入同一脚本。

## 精确 number SDK 的浏览器 HTTP

准备已有 NSwag 14.7.1、TypeScript 5.9.3，以及本目录 lockfile 对应的 Playwright 1.62.1 和 Chromium 后运行：

```powershell
python eng/sdk/number-wire/verify.py --browser --artifacts artifacts/sdk-extension-20261204/local-browser
```

输出目录必须为空。该命令生成真实 SDK，编译 Node 和 ES2022 浏览器消费者，启动 net6/net10 数字服务并分别运行 Chromium。`number-wire.cjs` 只提供测试 HTML 和三份本地编译模块，所有 API/统计请求都到实际 Kestrel 服务；外部请求被拦截并使测试失败。结果保存浏览器版本、TFM、脚本 hash、实际 HTTP 状态、原始 number 请求/响应及检查名。覆盖大整数/decimal、数组/字典、方向字段、可选 body、路径参数与静态优先、400错误、拒绝前网络计数、响应输出预算和原生 Fetch 取消。此脚本验证 SDK，不代表 Safari/Firefox 或业务生产部署已验收。
