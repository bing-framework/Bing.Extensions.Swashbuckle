# 文档页面的 Content Security Policy（O07）

`SwaggerExOptions.ContentSecurityPolicy` 显式启用受控 CSP 页面。默认值为 `null`，原首页和回调配置保持兼容。启用后使用本库的严格首页，替代 `EnableCustomIndex` / 自定义 `IndexStream`；Swagger UI 配置、外部资源路径、注册回调、Token 存储和翻译仍可使用。

## 接入与两种模式

```csharp
builder.Services.AddSwaggerEx(options =>
{
    options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
    {
        Mode = SwaggerContentSecurityPolicyMode.Nonce
    };
    options.UseSwaggerUIAction = ui =>
    {
        ui.UseInternalResources();
        ui.InjectJavascript("./callbacks.js");
        ui.UseRegisteredCallbacks(onComplete: "ready");
    };
});
```

`callbacks.js` 是由宿主提供并受相同文档授权保护的固定脚本，例如：

```javascript
window.BingSwaggerCallbackRegistry = {
    ready: function () { console.log('Swagger UI ready'); }
};
```

- `Nonce`：默认使用加密随机数生成 32 字节 nonce，每次 HTML 响应独立生成。响应头、受控 style/script 标签和 Scalar nonce meta 使用同一值。可以提供 `NonceFactory = http => ...` 接入宿主已有的请求级 nonce；宿主负责确保至少 128 位随机性及跨响应不复用。字符串格式校验不能证明随机性。
- `Hash`：不调用 nonce 工厂，对可信模板内联内容进行 SHA-256 授权。HTML 换行按浏览器规则归一为 LF。本库初始化、OAuth2 回调和 Scalar 初始化已外置，运行时配置放在 HTML 编码的数据载体中；当前受控内联脚本清单为空。
- 两种模式均包含 Swagger UI 固定 SVG 标志样式的精确 hash，因为第三方 SVG style 没有 nonce 接口。Nonce 模式也提供固定内容 hash；这不会放行任意内联代码。

默认策略包含 `default-src 'none'`，script/style/font/connect 仅允许同源及所需 nonce/hash，图片另允许 `data:`，禁止内联事件属性、style 属性、object、base URI 和 iframe 嵌入，表单只允许同源。默认策略不包含 `unsafe-inline` 或 `unsafe-eval`。

启用 CSP 后，字符串形式的 interceptor、onComplete、plugin 不会执行；须改用注册表。`HeadContent` 是宿主可信配置，原样保留但不自动添加 nonce、计算 hash 或放宽策略；推荐 `InjectJavascript` / `InjectStylesheet` 引用同源外部文件。不要把请求参数或文档文本拼入 `HeadContent`。自定义 CDN/bundle/preset 需宿主加入可信源并重新验证，不能沿用本库版本矩阵的结论。

## 宿主策略与 Scalar

宿主可通过 `PolicyFactory` 完整选择策略。上下文包含 `HttpContext`、`Page`、`Nonce`、`ScriptHashes`、`StyleHashes`、可拼接的 `ScriptSources` / `StyleSources` 和 `DefaultPolicy`。哈希数组的值形如 `sha256-...`，不含单引号；Sources 已带单引号。

Scalar 1.86.1 的主题和 CodeMirror 会动态创建没有 nonce 的 style；公开配置没有覆盖这些路径的 nonce 入口，且样式内容随编辑器挂载而变化，不能用有限静态 hash 清单完整覆盖。本库不会自动放宽 Scalar 策略。若部署要求禁止所有内联样式，请使用本轮验证的 Swagger UI；如选择 Scalar，必须显式接受该页面的样式例外：

```csharp
options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
{
    Mode = SwaggerContentSecurityPolicyMode.Nonce, // 也可使用 Hash
    PolicyFactory = context => context.Page == SwaggerContentSecurityPolicyPage.Scalar
        ? context.DefaultPolicy.Replace("style-src-attr 'none'",
            "style-src-elem 'self' 'unsafe-inline'; style-src-attr 'unsafe-inline'")
        : context.DefaultPolicy
};
```

这两个样式 directive 覆盖 Scalar 页的 fallback，script 策略保持严格。不要在允许 `unsafe-inline` 的同一个有效 style directive 中再加入 nonce/hash 并期望该例外生效。Scalar 的主样式支持 nonce meta，但这不足以覆盖全部动态样式。本轮没有改写第三方 bundle、扫描任意 DOM 或全局补丁来自动授予 nonce。

业务 API 的外部 `servers`、OAuth token 端点、远程字体/图片、其他资源源必须由宿主根据实际部署显式加入相应指令。内置 OAuth 回调已使用当前 Swashbuckle 包的原始回调逻辑并外置脚本；本地弹窗验证不等价于真实 IdP 验收。此选项管理文档 HTML 的策略，不替代宿主 OIDC 中间件或业务页面的策略。

## Knife4j 4.5.0

[Knife4j 接入说明](knife4j.md) 提供独立的可选策略工厂。它保留脚本和网络访问限制，仅在 Knife4j 页面允许内嵌字体、编辑器使用的 Blob Worker 和固定 SHA-256 摘要匹配的样式。`'unsafe-hashes'` 只用于 `style-src-attr`，样式表和属性各用一份清单。两种模式均不需要 `'unsafe-inline'` 或 `'unsafe-eval'`。

验收使用本地固定 JAR 和 Chromium，分别记录真实响应头及强制执行的 CSP 违规。样式清单不会从请求或浏览器报告自动扩充。更换版本后应先在测试环境核对来源和样式内容。

## 缓存、路径和现有响应头

登录、退出确认、严格首页、OAuth 回调和 Scalar HTML 设为 `Cache-Control: no-store`。不要让位于文档中间件之前的 OutputCache、CDN 或代理缓存这些 HTML；nonce 不能随旧页面重复发送。Hash 模式也保留 no-store，避免已认证 HTML 被共享缓存。

本库追加独立 `Content-Security-Policy` 响应头，不覆盖宿主已有策略；浏览器会同时执行所有策略。因此，宿主已有策略若禁止所需脚本/样式，追加例外不会抵消它。应把宿主的兼容策略放入 `PolicyFactory`，或使各策略都允许相同必要内容。仅添加 Report-Only 头不等价于开启本功能。

最终 UI RoutePrefix（包括空前缀）、PathBase、登录边界和自定义文档路径保留。新初始化文件和 OAuth 回调资源在原文档授权之后提供；严格模式同时保护旧 MVC `/swagger/resources` 别名，退出后重新受限。根前缀不会给普通业务端点添加本功能的 CSP。严格模式旧 `/index.js` 返回 404，避免继续加载旧初始化入口；受控 HTML/OAuth 资源只接受 GET。

## 固定资产兼容矩阵

| 页面 / 固定资产 | script-src | style-src | 实际验证 |
| --- | --- | --- | --- |
| 登录 / 退出确认 | 无内联脚本 | 固定 CSS nonce/hash，无 style 属性 | Nonce、Hash；桌面/390px 登录截图 |
| Swagger UI 5.20.1（.NET 6）、5.33.3（.NET 8/9）、5.34.1（.NET 10） | 同源外部脚本，无 unsafe-eval/unsafe-inline | 模板与 SVG 固定 hash，无 unsafe-inline | 两模式；授权、业务请求、Token 刷新恢复、恶意文档、OAuth 弹窗、退出 |
| Scalar 1.86.1 本地 standalone | 同源外部脚本，无 unsafe-eval/unsafe-inline | 宿主显式配置 elem/attr inline 例外 | 两模式；CodeMirror、原生 Token、请求 401→200→401、退出资源保护 |
| 其他 UI/CDN/第三方版本 | 宿主定制 | 需要重新清点动态样式 | 未宣称兼容 |

2026-12-29 的 Edge 浏览器检查覆盖 .NET 6、8、9、10 的 Nonce 和 Hash 模式。.NET 8、9 使用隔离的示例宿主，引用本地核心包并复用现有浏览器断言。仓库常规 CSP 工作流仍运行 .NET 6、10 示例。新版回调脚本由 SwaggerUI 包单独提供，旧版从 HTML 提取。两者在严格模式下均通过同源 `resources/csp-oauth2.js` 加载。

核心包提供[七个编译目标](upgrade-guide.md#swagger-ui-组件版本)，行为测试覆盖 .NET 6、8、9、10。2026-12-03 的 Scalar 回归使用固定 Chromium 验证了 .NET 6、10 两个宿主，历史证据位于 `artifacts/continuation-20261203/csp-net6-nonce`、`csp-net6-hash`、`csp-net10-nonce`、`csp-net10-hash`。其他旧框架编译成功不等于 O07 的旧运行时浏览器实测。

原 O07 记录的实际浏览器为 Playwright 1.62.1 固定 Chromium 151.0.7922.34，以及本机 Edge 158.0.4370.45；当时两者均通过 Nonce / Hash。Edge 在解析恶意文档的 `onerror` 期间会额外记录 CSP 拒绝，即使净化后 DOM 已删除该属性。因此测试把正常流程、恶意文档和主动策略负例分别记录；正常流程仍要求零违规，不把攻击被拒绝算作兼容失败。12 月 3 日的两目标新矩阵只使用上述固定 Chromium，没有把旧 Edge 证据描述为新目标实测。

当前内联样式实际 hash（构建变化后以 `PolicyFactory` 的 `StyleHashes` 和响应头为准）：

| 内容 | SHA-256 源表达式 |
| --- | --- |
| 登录页固定 CSS | `sha256-6kG9ShiNUDijQbtygOOa2uYOyeA6UaQPg4M0qAsgSwI=` |
| 严格首页固定 CSS | `sha256-H78uJdgkHBRMmoVd9AX1Y71Yv1XThiLs+G+cStTN+Y8=` |
| Swagger UI SVG 标志样式 | `sha256-RL3ie0nH+Lzz2YNqQN83mnU0J1ot4QL7b99vMdIX99w=` |

Scalar standalone 固定 SHA-256 Base64：`fGBP8VMdgRHdsqiIa/mA+B3t2attSFuD0sTQGY2c6c4=`。这是第三方文件身份，不是可以替代动态样式授权的 hash。Core/Scalar DLL 与最终测试文件身份见 `artifacts/csp-20261202/candidate-manifest.json`。

## 重现

```powershell
dotnet build samples/Bing.Samples.FluentValidation -c Release -f net10.0
node tests/browser/csp.cjs
$env:CSP_MODE = 'hash'
node tests/browser/csp.cjs
```

需已有 `tests/browser` 的固定 Playwright 依赖/Chromium，以及 `eng/scalar` 的锁定资产。脚本启动本地样例并自动退出；默认使用 `/gateway` PathBase。默认证据输出到 `artifacts/csp-20261202/browser-nonce` 和 `browser-hash`，重复验证须通过 `CSP_OUTPUT` 指定新目录，保留历史结果。

测试收集每次导航的 `securitypolicyviolation`。正常流程要求零违规；主动添加无 nonce 内联脚本、未授权 style 和禁止的外部 fetch 必须分别产生 `script-src-elem` / `style-src-elem` / `connect-src` 拒绝，且代码不执行。恶意 OpenAPI 描述在单独导航中注入；两个 UI 均须不执行脚本、不保留 onerror 属性，该阶段只接受已预期的 inline script 拒绝。详细结果见 [O07 收口记录](csp-status-2026-12-02.md)。
