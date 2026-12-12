# SDK 路径参数与浏览器扩展状态

日期：2026-12-04（Asia/Shanghai）。用户继续授权实现后续功能，本轮从已列后续项中推进 SDK 路径参数和 Chromium 消费；[计划](superpowers/plans/2026-12-04-sdk-extension.md)。前一候选的 [4/4 闭环](continuation-status-2026-12-03.md) 保留历史身份。

## 本轮 TODO

| TODO | 编号 | 交付范围 | 状态 |
| --- | --- | --- | --- |
| [x] | SDK-PATH-03 | 单段路径模板、参数声明、静态优先、歧义拒绝、两语言真实 HTTP | CLOSED |
| [x] | SDK-BROWSER-04 | ES2022 生成客户端、原生 Fetch/Streams、固定 Chromium、两服务目标与 CI 配置 | CLOSED |
| [x] | REVIEW-03 | 独立审查、当前文档、静态检查和候选身份 | CLOSED |

## 方案与支持边界

- 路径模板为 `/items/{id}`，值限定非空 `[A-Za-z0-9_~-]+`；普通 ID、GUID 和 slug 可用。固定路径优先，方法不匹配时拒绝；歧义模板生成时拒绝。
- path 参数必须 inline、required=true，声明名对应模板；operation 参数按 name/in 覆盖路径级声明。精确数字仅投影 body，其他位置继续拒绝。
- 浏览器直接加载生成 Client.js、同一 adapter 和消费者 ES2022 模块。harness 只提供测试静态文件，API 与 stats 使用实际 Kestrel HTTP，记录原始数字 wire 与 string DTO；外部请求阻止并判失败。
- TypeScript 数字不经过普通 JSON.parse 舍入；C# 原 token 路径保持。body/数字资源预算与已修复 NS01–NS06 继续回归。
- 固定工具版本，无依赖升级、包/API baseline 变化、暂存、提交、推送或发布；子代理 gpt-6.1-sol / max。

## 证据与范围复用

本轮证据目录 `artifacts/sdk-extension-20261204`；`before.json` 固定前一候选的 640 个源文件身份。当前完整候选执行 verification.json（`artifacts/sdk-extension-20261204/final/verification.json`） 为 PASS，合计 **787 项检查**，实际命令、退出码、源码、编译产物与日志 SHA 均记录在该文件；两个 fixture 进程已退出。

| 验证范围 | 结果 | 证据（相对本轮目录） |
| --- | ---: | --- |
| Python 投影与输入保护 | 37/37 | `final/tool-tests.log` |
| C# net6 / net10 codec 与 transport | 116 + 116 | `final/csharp-codec-net6.0.json`、`final/csharp-codec-net10.0.json` |
| TypeScript codec 与 transport | 116 | `final/typescript-codec.json` |
| C# 实际 HTTP，net6 / net10 | 82 + 82 | `final/csharp-http-net6.0.json`、`final/csharp-http-net10.0.json` |
| Node TypeScript 实际 HTTP，net6 / net10 | 83 + 83 | `final/typescript-http-net6.0.json`、`final/typescript-http-net10.0.json` |
| Chromium 实际 HTTP，net6 / net10 | 36 + 36 | `final/browser-net6.0.json`、`final/browser-net10.0.json` |

浏览器固定 Playwright 1.62.1 / Chromium 151.0.7922.34；两目标均无页面异常、无外部请求，API 从未被 route.fulfill 替换。生成代码、两 runtime、fixture 与消费者均完成当前构建；浏览器模块为 ES2022。

独立审查（`artifacts/sdk-extension-20261204/review.md`） 结论为 PASS_SCOPED，OPEN_ACTIONABLE 为 0。审查逐项核对模板/静态路由、旧 plan 兼容、两语言真实消费者、浏览器原生 Fetch 链、18 份 SDK 源 hash、21 份产物 hash 和 17 条成功命令的日志 hash；每个浏览器目标记录 24 条 API 响应。UTF-8、本地 Markdown 链接、workflow YAML 和 `git diff --check` 通过；最终身份及未变范围复用见 候选清单（`artifacts/sdk-extension-20261204/candidate-manifest.json`）。

诊断证据独立保留：`path-targeted` 包含新增工具测试的 RED/GREEN、旧运行库拒绝合法模板的 RED 和真实生成签名；首轮浏览器编译发现 nullable detail 类型差异，已修正显式断言/转换。`browser-smoke` 保留该失败，`browser-smoke-r2` 是旧 SDK 的 26 项浏览器诊断。`browser-compile` 首次选到不存在的编译器路径，使用仓库已装 TypeScript 后通过；正式 verify 自动选取并校验现有固定版本。这些诊断不冒充当前完整候选结果。

Change Impact：独立 SDK 的投影器、两 runtime、fixture、生成消费者、浏览器 harness 和 CI；未变 NuGet、核心/Scalar/聚合/缓存/打印代码。先 L1 工具与 codec，再 L2 SDK 全组及 L3 两语言/浏览器真实 HTTP。未变范围以 SHA 与上轮 manifest 比对复用，不重跑全 solution 或性能矩阵。

## 剩余事项分类

**Blocked Approval**

- [ ] A01：真实业务 API 契约基线批准。
- [ ] D04-ADOPT：独立字符串 wire 方案的业务采用；number-wire 工具不依赖该决策。

**Blocked External**

- [ ] E01：远程 CI；workflow 准备不等于已运行。
- [ ] E03：真实 IdP/Redis/代理/Cookie/Data Protection 环境。
- [ ] D03-PROD：真实生产性能、内存和容量评估与阈值批准。

**Accepted Limitations**：固定 Chromium 不代表全部浏览器；编码/Unicode/带点参数暂不支持。URL/Request/HttpClient 已规范化输入无法恢复原始写法，adapter 不是授权边界。既有保守 schema 子集、非 body 精确参数限制、C# OptionalAsync(null) 无法表示无 body、未声明错误响应预算边界仍按 [接入说明](sdk-number-wire.md)。

**Verified Boundaries**：精确 Int64/UInt64/decimal 范围及 1 MiB body、深度64、100000token、数值长度/指数预算维持；不作生产吞吐声明。

**Deferred**：更多 UI、旧 Scalar 框架、跨 UI Token、Ocelot/Consul、OAS3.1/合并转换、更多 SDK schema/编码路径及 Firefox/Safari 矩阵；不影响当前显式范围。

**Not Applicable**：无历史同构浏览器能力，不造性能 before；本轮不执行发布。

## 收口状态

Implementation **3/3**；External Acceptance **0/5**；Round 1。Completed：SDK-PATH-03、SDK-BROWSER-04、REVIEW-03。Open Actionable：0。No-Progress CHANGED；Next Action **STOP**；Goal **STOPPED_BLOCKED**；Implementation / Tests **PASS_SCOPED**；Release **BLOCKED_EXTERNAL_AND_APPROVAL**。

本轮 L0 为受影响 C#/TS/ES2022 构建与静态检查，L1 为投影/codec/路由精准回归，L2 为完整 SDK 组，L3 为两服务目标的 C#/Node/Chromium HTTP 消费。L4/L5 未运行，理由是核心、包、Scalar、聚合、缓存与打印范围未改，既有证据按源码身份复用；不批准生产性能/资源阈值。没有版本、依赖、业务 baseline、暂存或 Git 发布操作。
