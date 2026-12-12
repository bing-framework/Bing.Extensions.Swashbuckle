# 后续兼容、动态聚合与 number SDK 实施计划

> 历史计划：以下任务、执行约束与验收结论仅适用于文件名所示日期的工作。

> **For agentic workers:** 使用明确文件所有权的子任务委派与独立复核；遵循 GOAL_RULES，仅 OPEN_ACTIONABLE 触发修复。

**Goal:** 在已交付能力上补充 Scalar net6、可更新的聚合配置快照和原 number 协议的精确 SDK。

**Architecture:** Scalar 复用同一实现和固定资产；动态聚合通过可信宿主发布不可变配置，单次请求绑定一个版本；精确 SDK 在普通 JSON 数值转换前读取原始 token，并以数字 token 写回。新能力显式接入。

**Tech Stack:** 既有 .NET 6 / 10、Microsoft.OpenApi.Readers 1.6.30、Scalar 1.86.1、NSwag 14.7.1、TypeScript 5.9.3、Playwright 1.62.1。

**Spec:** [原优化方案 D01 / D02 / D04](../../optimization-solutions-2026-12-02.md) 与本次“继续实现后续的整体功能”指令。

## 全局约束

- 保留已有工作区；基于 HEAD `38b8e542890ef3535aee1f52b47cd707427071db`，进入本轮前的 616 个源码文件保存在 `artifacts/continuation-20261203/before/`，清单为 `before.json`。
- 不暂存、提交、推送、发布、改变版本、升级依赖或替换业务契约基线。子代理使用 `gpt-6.1-sol / max`，禁用 luna_worker。
- 无关的核心、FV、打印和缓存性能证据按相关文件 SHA 复用；只重跑受到本轮变更影响的检查。
- 未连接的 IdP/Redis/生产负载/远程 CI 与业务基线批准仍是外部门禁；不将其作为新的代码缺陷。
- 固定本轮实施条目 4 项；新增具体审查发现另编号，不因发布状态反复测试。自动审查修复最多 6 轮。

## Task 1：UI-COMPAT-01 / Scalar net6

**Files:** Scalar csproj、Scalar.Tests csproj、FV sample csproj/Program、浏览器 harness、独立包 consumer 与其脚本、CI、`docs/scalar.md`。

**Interfaces:** 原 `UseSwaggerExWithScalar` 在 net6/net10 共用；不新增凭据共享或 CDN。

- [x] 增加 net6 包目标和对应 TestHost 6.0.36；保留 net10。
- [x] 两目标样例均接入同一个本地 Scalar 脚本入口，浏览器脚本支持显式 TFM 参数且拒绝未知值。
- [x] 对两目标运行 Scalar 完整测试；net6 实际浏览器验证登录、401→200→401、PathBase、退出、外部请求为零和 nonce/hash CSP。
- [x] 独立 nupkg consumer 验证 net6 实际 HTTP 与包/程序集身份；net10 原有可选模块检查保留。
- [x] 更新支持矩阵、CI 和可重放命令；其他旧框架、Knife4j 和跨 UI Token 不推断支持。

## Task 2：AGG-DISCOVERY-03 / 可信宿主配置发布

**Files:** 新 `SwaggerAggregationCatalog.cs`、`SwaggerAggregationCatalogExtensions.cs`、Aggregation 的注册/失败分类/端点、`CatalogTests.cs`、可选包 consumer、`docs/aggregation-catalog.md`。

**Interfaces:** `AddReloadableSwaggerDocumentAggregation(Action<SwaggerAggregationOptions>, Action<SwaggerMergeOptions>?)`；`SwaggerAggregationCatalog.Update(...)` 原子替换聚合及可选合并规则；只暴露版本和服务 ID，不暴露凭据；兼容既有 `ISwaggerDocumentAggregator` / `ISwaggerDocumentMerger` 端点。

- [x] 候选完整验证后才发布；最多 32 个白名单服务，复用 URI/header/merge 规则校验。无效更新保留现有版本、缓存与路由。
- [x] 使用一次请求一个快照；合并的每个上游、网关路由和凭据来自同一版本，更新后不复用旧缓存。
- [x] 有界在途版本与并发访问，退休版本取消/拒绝返回旧结果；等访问结束再释放对应快照资源，共用客户端在目录关闭时释放，关闭服务可发布空白名单。
- [x] 并发更新有明确顺序/冲突语义；取消、超时、禁用合并、Dispose、配置变更的错误分类和 HTTP 503 不泄露 URI/凭据。
- [x] 定向覆盖 warm cache、失败更新、源/凭据/路由一起切换、阻塞中的旧请求、配置竞争、资源释放；完整 Aggregation 测试及真实 HTTP/包消费。
- [x] 写宿主发现回调的接入配方；不从客户端 URL/headers 获取发现结果，不内置 Ocelot/Consul 依赖，不支持 OAS3.1 转换。

## Task 3：SDK-NUMBER-02 / 保留 number wire

**Files:** 独立 `eng/sdk/number-wire/`、`tests/SdkNumber.*`、`docs/sdk-number-wire.md`；既有字符串协议目录保持独立。

**Interfaces:** 显式选定的 int64、uint64、decimal schema；生成阶段保留原 OpenAPI 数字与精确元数据；C#/TS 生成客户端通过无损数字读写路径收发 HTTP。

- [x] 明确受支持的 schema 和 transport 范围；不支持的结构 fail-fast，源文档不改写。
- [x] TypeScript 在 JSON.parse 之前扫描 token，用生成的字符串 DTO 保存选定数字，按 schema 进行精确数值校验；写入 JSON 数字时验证词法与范围，拒绝注入/普通 number 的隐式精度损失。
- [x] C# 使用精确原生类型/原始 token 验证，避免 UInt64.MaxValue 进入 Int64/double；实际生成并编译客户端。
- [x] net6/net10 真 HTTP 双向校验 ±(2^53−1) 及相邻值、Int64 两端、UInt64.MaxValue、decimal 精度、枚举、nullable、数组、字典、示例和错误响应。
- [x] 工具负例覆盖无效 JSON/数值/受影响不支持结构与源文件保护；新方案不依赖业务采用字符串协议。

## Task 4：REVIEW-02 / 集成与闭环

- [x] 任务级审查和独立最终复核；NS05 方向 required、NS06 可选请求体完成一次相关修复复核，Open Actionable 0。
- [x] 验证受影响项目、真实消费者和浏览器；显式记录复用的历史证据范围。
- [x] 更新当前 TODO、实施记录、候选源码/包/证据哈希；静态编码/链接与 `git diff --check`。

## Change Impact Analysis（实施前）

| 字段 | 范围 |
| --- | --- |
| ChangedFiles / Projects | Scalar 目标、Aggregation catalog、SDK number 工具和消费测试 |
| ChangedPublicContracts | 新 catalog API；Scalar 增加 net6 目标；可选 SDK 生成协议 |
| ChangedRuntimePaths / Providers | catalog 的快照与网络生命周期；客户端精确数值 JSON 收发 |
| ChangedTFMs | Scalar 增加 net6；Aggregation 保持 net10；SDK 测试 net6/net10 |
| ChangedBuildPackaging | Scalar 多目标包、consumer/CI 增加相应矩阵 |
| ChangedBenchmarkHarness | 无；本轮不重测缓存性能 |
| ChangedDocsOnly | 否 |
| AffectedDependents | Scalar 样例/浏览器/包 consumer；聚合端点/consumer；新 SDK fixture |
| RiskLevel | HIGH（并发配置撤销及精确数值边界）；先 L1，完成后受影响 L2/L3 |

## 状态账本

- Completed：本轮 Task 1–4 全部 CLOSED；上轮 8/8 保持历史 CLOSED，不因本轮新增任务重新打开。
- Open Actionable：无；独立审查 NS05/NS06 已修复并以 544 项 SDK 当前证据关闭。
- Blocked Approval：A01、D04-ADOPT。
- Blocked External：E01、E03、D03-PROD。
- Not Applicable：新增 catalog 无历史等价 API，不造 before/after。
- Accepted Limitations：宿主发现与身份负责信任边界；精确 SDK 支持范围显式选择；C# 生成方法的可选 null 不等于省略 body，需同一适配 HttpClient 替代路径。
- Verified Boundaries：目录 32 服务/16 在途/入口无等待；SDK 输入输出预算和数值范围见当前记录。
- Deferred：Knife4j、Scalar net5/netcoreapp3.1、跨 UI Token、Ocelot 专用适配、OpenAPI3.1/YAML 合并转换。
- 当前：Implementation 4/4；External Acceptance 0/5；Next Action STOP；Goal Status STOPPED_BLOCKED。当前状态和证据见 [闭环记录](../../continuation-status-2026-12-03.md)。
