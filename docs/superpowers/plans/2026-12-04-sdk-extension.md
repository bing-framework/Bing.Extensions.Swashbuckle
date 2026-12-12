# SDK 路径参数与浏览器消费实施计划

> 历史计划：以下任务、执行约束与验收结论仅适用于文件名所示日期的工作。

> **For agentic workers:** 按文件所有权委派与独立复核，使用 executing-plans 的分步验证方式；当前用户已要求直接实现，保留共享工作区，不创建缺失既有未提交功能的 worktree。

**Goal:** 扩展已交付 number-wire SDK，使普通路径参数接口可用，并提供 Chromium 真实 HTTP 消费证据。

**Architecture:** 将完整路径分为静态段和 whole-segment 参数，静态路径优先，拒绝模板歧义；按匹配操作选择原数字 schema。浏览器加载真实 NSwag 生成客户端和同一 TS adapter，使用原生 Fetch 调用 net6/net10 fixture。浏览器静态测试文件由 harness 显式提供，API 请求必须经过真实网络。

**Tech Stack:** 既有 Python、.NET 6/10、NSwag 14.7.1、TypeScript 5.9.3、Node22、Playwright1.62.1 与固定 Chromium。

**Spec:** [当前功能索引](../../feature-status.md)、[number SDK 接入与后续边界](../../sdk-number-wire.md) 及用户本次“继续实现后续的整体功能”。这是新增实施范围，不重新打开上轮已关闭缺陷。

## 全局约束

- 不改版本、依赖、业务 API baseline；不 stage/commit/push/release。既有工作保留。
- 代理仅使用 gpt-6.1-sol / max；禁用 luna_worker。主代理负责架构、集成和最终证据。
- 前一候选见 artifacts/continuation-20261203/candidate-manifest.json；本轮保存 before.json，证据写入 artifacts/sdk-extension-20261204 的新目录。
- 外部 CI/业务批准/真实部署和生产评估仍独立，0/5 不触发自动修复。
- 仅 OPEN_ACTIONABLE 允许修复，最多六轮；无关 Scalar/聚合/核心/缓存/打印证据按源码身份复用。

## Task 1：SDK-PATH-03

**Files:** project.py、NumberWire.cs、numberWire.ts、SdkNumber.Tools/CSharp/TypeScript 测试、Fixture Program.cs 与 numeric.openapi.json。

**Interfaces:** plan operations 保留 path 模板；两 runtime 识别 whole-segment `{name}`，静态 path 优先。参数值只接受 `[A-Za-z0-9_~-]+` 非空段；不支持点段、百分号编码、Unicode、分隔符或内嵌模板。inline path 参数 required=true，声明名称必须匹配模板；operation 参数按 name/in 覆盖 path item，选定精确数字参数继续拒绝。

- [x] 工具先补合法模板/覆盖与无效参数、重复声明、模板歧义负例；运行 Python unittest。
- [x] 生成阶段逐段验证模板，对可能同时匹配的模板拒绝；两 runtime 同步完整 path/method 匹配，未知请求拒绝。
- [x] 新 fixture POST `/v1/number/items/{id}` 复用 DirectionalPayload；生成消费者以普通 ID 和 slug 调用，检查 wire 数字与 UInt64 响应。
- [x] 验证静态路径优先、错误 method、不安全参数不进入 inner transport；生成/编译和两语言×两目标 HTTP。

示例：`client.item({ requestOnly: "9223372036854775807" }, "order-42")` 的目标为 `/v1/number/items/order-42`，返回 `responseOnly` 为精确 string。生成器具体 operationId 与测试保持一致。

## Task 2：SDK-BROWSER-04

**Files:** 新 tests/SdkNumber.Browser/Program.ts、tests/browser/number-wire.cjs；修改 eng/sdk/number-wire/verify.py、generate.ps1、number-wire-sdk.yml。

**Interfaces:** `verify.py --browser --artifacts artifacts/sdk-extension-20261204/final` 在现有 all 矩阵后增加两目标浏览器验证；仅使用现有工具，不自动安装依赖。harness 接收 base URL、TFM 与证据目录，产出 result.json、浏览器版本、源码/编译脚本身份和真实 wire 交换。

- [x] 将生成 Client.ts、同一 adapter 与浏览器 Program.ts 编译为 ES2022 modules，浏览器直接 import；只拦截测试静态资源，所有 API 走原生 Fetch。
- [x] 检查 Int64 边界/2^53 相邻、UInt64Max、decimal 精度、数组/字典/Unicode文本、400精确错误、方向字段、可选body、路径参数、非法输入发送前拒绝、非法响应 DTO 前拒绝及 AbortController。
- [x] harness 限制 loopback、固定资源白名单、超时和 browser.close；任何外部请求主动拒绝并使检查失败；失败证据保留。
- [x] CI 固定 npm lock 恢复 Playwright并安装对应Chromium，再执行 --browser。远程执行状态仍归 E01。

## Task 3：REVIEW-03

**Files:** docs/sdk-number-wire.md、docs/feature-status.md、新 sdk-extension-status-2026-12-04.md 与 artifacts 中的 review/manifest。

- [x] 主代理核对实现与验收，独立 reviewer 检查本轮真实源码、路由和浏览器测试真实性；有明确缺陷才修复。
- [x] 保存受影响 SDK 当前完整证据；检查 UTF-8、本地文档链接、YAML、git diff --check 及实际 source/artifact/log SHA。
- [x] 更新 TODO、当前支持边界和复放命令，旧记录保留历史身份；未变范围按 hash 复用。

## Change Impact Analysis

ChangedFiles/Projects：独立 SDK 工具、runtime、fixture、消费者、浏览器harness与CI。ChangedPublicContracts：SDK 支持 whole-segment 路径模板；既有服务数字 wire 不变。ChangedRuntimePaths：客户端选操作逻辑；Browser原生Fetch。ChangedProviders：无。ChangedTFMs：无，验证net6/net10。ChangedBuildPackaging：ES2022浏览器测试编译及CI步骤；无NuGet变化。ChangedBenchmarkHarness：无。ChangedDocsOnly：否。AffectedDependents：两种生成客户端及专属验证工具。RiskLevel：MEDIUM，先L1工具/codec，再L2 SDK全组与L3 Node/浏览器HTTP；不跑无关L4/L5。

## 状态与停止

Completed：上轮4/4保持历史关闭；本轮SDK-PATH-03、SDK-BROWSER-04、REVIEW-03已完成，787项检查及独立复核通过。Open Actionable：0。Blocked Approval：A01、D04-ADOPT；Blocked External：E01、E03、D03-PROD。Not Applicable：无历史同构浏览器矩阵，不造性能before。Accepted Limitations：保守路径字符集、现有schema子集和C#可选null限制。Verified Boundaries：已有数字/body预算维持。Deferred：更多UI/发现provider/OAS3.1/更广schema与编码路径。Implementation 3/3；External Acceptance 0/5；Next Action STOP；Goal STOPPED_BLOCKED，余项按上述分类保留。
