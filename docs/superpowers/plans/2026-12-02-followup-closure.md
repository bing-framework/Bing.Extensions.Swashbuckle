# 后续功能与优化闭环 Implementation Plan

> 历史计划：以下任务、执行约束与验收结论仅适用于文件名所示日期的工作。

> **For agentic workers:** Use superpowers:executing-plans to implement this plan task-by-task. 本次用户已授权实施，保留工作区现有修改；不提交、不发布、不更新已批准基线。

**Goal:** 修复审查 R01–R04，补足本地验收，落地后续模块与可验证优化，并逐项记录证据和外部门禁。

**Architecture:** 核心继续使用现有五目标和 OpenAPI 1.x，兼容已有默认行为。现代 UI 与聚合使用独立可选模块；授权新增显式宿主模式，共享会话使用 IDistributedCache 参考实现。聚合先支持白名单多文档入口，不擅自合并契约。

**Tech Stack:** C#、ASP.NET Core、Swashbuckle 7.3.2、Microsoft.OpenApi 1.6.30、现有 FV11/12、NSwag、Node。

**Spec:** `docs/feature-expansion-proposal.md`、`docs/implementation-review-2026-12-02.md`。

## Global Constraints

- 保持核心 netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0；不升级已有依赖或版本号。
- 子任务使用 gpt-6.1-sol / max，禁用 luna_worker。
- 各变更先 L1，跨 DI/HTTP/SDK 边界再 L3，阶段收口再全项目回归。
- 真实 API baseline 需维护者批准；远程 CI 不以本地结果代替。
- 仅 OPEN_ACTIONABLE 进入修复，最多 6 轮，同候选同假设最多诊断和确认两次。

## 执行步骤

- [x] R01/R02：修改 `src/Bing.Extensions.Swashbuckle.FluentValidation` 的数值转换和验证器解析；正式回归覆盖相邻 double、不可表达边界、未选构造函数不执行。FV11 net6/net10 与 FV12 net10 验证。
- [x] R03/R04/O06：修改 `Examples/SwaggerExamplesDocumentFilter.cs`；空路径规范化 `/`，参数名先解析再确定 Provider 模型；明确同步释放约束。`ExamplesTests` 和实际 ApiExplorer/Provider 集成回归。
- [x] A02：扩展 `eng/verify-fluentvalidation-sdk.ps1` 及专属 C#/TS 消费者，生成客户端实际调用示例的创建/更新/失败验证/上传；不篡改完整文档。
- [x] O03：扩展 `Export/SwaggerOfflineRenderer.cs`，HTML/Markdown 提供参数/响应表、Schema 索引、示例和本地搜索；编码所有不可信文本，保持无外部资源；扩展 ExportTests。
- [x] O05：为 UI 增加预注册回调选项，避免严格模式动态字符串求值；默认保持兼容，脚本测试覆盖合法注册和缺失诊断。
- [x] F12：在 Core/Authorization 增加显式宿主 Scheme/Policy 模式与分布式票据存储参考；验证授权成功/拒绝、原登录不受影响、双实例退出和绝对过期。
- [x] F11：独立 net10 Scalar 适配验证；配置固定/宿主提供的资产，复用文档授权，覆盖 PathBase、根路径、资源与文档地址。Knife4j 单独评估，不声称现有 Token 插件兼容。
- [x] F13：独立聚合模块支持配置白名单文档入口、受控 HttpClient、超时、文档校验、明确失败和缓存；不做隐式 JSON 合并。覆盖未配置服务、重定向、下游故障、路径/凭据边界。
- [x] O02/O04：建立代表性缓存探针并给出启用建议；完善 SDK 数值支持矩阵和精度校验，保持公开契约原值。
- [x] E02：尝试隔离安装 .NET 5 运行时并运行现有消费者；失败保留具体环境原因。E01 准备当前候选 CI，未授权发布/推送时保留外部门禁。
- [x] O01：新增单一当前功能矩阵，README 链接；逐项标注 CLOSED / OPEN_ACTIONABLE / BLOCKED / ACCEPTED_LIMITATION，不改写历史审查。
- [x] 最终：检查实际差异、受影响项目回归、五目标构建、必要包消费者与依赖审计，保存候选哈希和准确证据路径。

## 当前影响分析

ChangedFiles/Projects: 核心 Examples、Export、UI、Authorization；FV 适配；新增可选模块；SDK 消费者及脚本。
ChangedPublicContracts: 新增显式可选 API，保留默认行为。
ChangedRuntimePaths/Providers: 文档生成、授权、离线渲染、远程文档读取。
ChangedTFMs: 核心不变，新增模块限 net10。
ChangedBuildPackaging: 可选项目新增，依赖版本以兼容性验证为准，不升级核心。
ChangedBenchmarkHarness: 代表性缓存探针。
AffectedDependents: 示例、测试、包/SDK 消费者。
RiskLevel: HIGH；按模块隔离和分阶段验证。

## 执行结果

本地实施与验证完成，R01–R04 及独立复核新增的 R05 已关闭。范围、准确证据、外部 TODO 和已接受限制统一见 ../../feature-status.md。A01 基线批准、E01 远程 CI、E03 生产部署验收没有以本地 PASS 替代；未提交、发布、改变版本或覆盖批准基线。
