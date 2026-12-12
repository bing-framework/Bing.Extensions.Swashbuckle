# 优化与复审问题闭环 Implementation Plan

> 历史计划：以下任务、执行约束与验收结论仅适用于文件名所示日期的工作。

> **For agentic workers:** Use superpowers:subagent-driven-development to implement independent tasks. Follow GOAL_RULES for scoped evidence reuse and stop conditions. Do not commit or stage changes.

**Goal:** 闭环 R06/R07/V01，实施 O08 包消费 CI 与 O09 本地离线阅读增强，并为其余未实施功能交付具体方案。

**Architecture:** 聚合在现有 Reader 之前增加流式预算检查，不升级依赖；数值工具统一按数值语义分类；浏览器验证使用真实 Scalar UI。新优化保持显式边界，公开契约和已批准基线不变。

**Tech Stack:** .NET 10/6，现有 SharpYaml 2.1.1 / Readers 1.6.30，Python 3，Playwright，PowerShell。

**Spec:** [复审与 TODO](../../implementation-reaudit-2026-12-02.md)。

## Global Constraints

- 工作在用户持续授权的当前未提交工作区，保留已有改动；不创建空白 worktree 丢失候选。
- 子任务固定 gpt-6.1-sol/max，禁用 luna_worker。主代理负责架构、集成及最终验证。
- 不改变版本号、依赖版本、已批准契约基线，不 commit/push/publish。
- 本轮实施 R06、R07、V01、O08、O09 的明确范围；其余新能力按用户要求先列方案。
- 每次验证先做影响分析；未变范围复用已有证据，不重跑无关性能矩阵。

## Task 1: R06 前置解析预算

Files: `src/Bing.Extensions.Swashbuckle.Aggregation/DocumentStructureGuard.cs`、`SwaggerDocumentAggregator.cs`；`tests/Bing.Extensions.Swashbuckle.Aggregation.Tests/DocumentStructureGuardTests.cs`；`tests/Aggregation.ParserProbe/*` 和 `eng/verify-aggregation-boundaries.ps1`。

Interface: `DocumentStructureGuard.Validate(string text, CancellationToken cancellationToken)`。读取 `Parser.CreateParser(new StringReader(text))` 的事件；集合开始/结束维护显式栈，拒绝深度超过 64、展开节点超过 100000、多个文档、未完成或递归别名。已完成 anchor 记录展开大小/高度，有限别名可保留。每个事件检查取消；Reader 继续做语义验证。

- [x] 根因及失败证据：复用原候选未变的独立进程栈溢出证据，不再次让旧实现崩溃。
- [x] 添加前置检查和合法/超限/引用边界测试。
- [x] 小集合回归，然后完整 Aggregation 项目回归。
- [x] 深嵌套和别名边界在独立进程中确认受控拒绝，超时后只终止该子进程。

## Task 2: R07 数值语义

Files: `eng/sdk/check-numeric-boundaries.py`、`test_numeric_boundaries.py`。委派范围仅两文件。

有限的整数 Decimal 与 int 使用相同安全整数和 Int64 范围判断；binary64 舍入另行诊断。保留 JSON Pointer、精确值、源哈希与失败退出码；非法非有限值明确拒绝。

- [x] 等价整数/小数/指数、正负范围、CLI 退出码测试先失败。
- [x] 实现最小修复并运行 Python 局部集，保存 red/green 记录。

## Task 3: V01 Scalar 成功调试

Files: `tests/browser/followup.cjs`、`samples/Bing.Samples.FluentValidation/Program.cs`（可选 PathBase 配置）。

- [x] 浏览器中通过原生授权控件输入 demo-token，使用样例合法请求，断言 2xx 和内容、Authorization 头。
- [x] 清除凭据后同一调用返回 401；文档 Cookie 与业务 Token 保持分离。
- [x] 以 PathBase 运行样例，验证文档、资源、API 路径；保留 CSP 回调/离线/退出检查。
- [x] 输出到本轮 artifacts，保留旧浏览器证据。

## Task 4: O08 包消费者与 CI

Files: `tests/OptionalModules.PackageConsumer/*`、`eng/verify-optional-package-consumer.ps1`、`.github/workflows/optional-modules.yml`。

- [x] 固化仅引用本地 Scalar/Aggregation nupkg 的消费者；真实 HTTP 验证 UI、核心文档、聚合成功和失败。
- [x] 使用隔离 NuGet 缓存和 source mapping，核对消费程序集来自本轮包。
- [x] CI 打包核心与可选模块，接入消费者及 R06 进程边界检查，保存报告。

## Task 5: O09 本地离线引用与模型检索

Files: `SwaggerOfflineRenderer.cs`、`tests/Bing.Extensions.Swashbuckle.Tests/ExportTests.cs`、`tests/browser/followup.cjs`。

- [x] 参数/响应/requestBody 的本地 JSON Pointer 引用解析，支持转义与循环/缺失保护；外部引用只展示不拉取。
- [x] 模型目录支持独立属性搜索，保持接口搜索计数兼容，链接指向实际存在的模型。
- [x] 先新增失败渲染用例，再实现；net6/net10 定向 Export 回归，浏览器断网检查交互。

## Task 6: 其余功能方案与状态

- [x] 交付 `docs/optimization-solutions-2026-12-02.md`：每项包含方案、兼容边界、验收和推荐顺序。
- [x] 原审查保留历史，当前 feature-status 和模块文档更新真实状态。
- [x] 按变更范围完成构建、打包、消费者；封存源码/报告哈希，独立复核后关闭有充分证据的 Finding。

## Impact / Ledger

Ruling: 当前用户要求对未实施能力先列方案；本轮执行已清楚定义的缺陷及 O08/O09，涉及支持平台/契约/身份的新能力只交付方案，不假称已实现。

| 任务 | 交互文件 | 处理 |
| --- | --- | --- |
| R06 / O08 | Aggregation 构建和 CI | 主代理集成；构建串行，避免共享 output 竞争 |
| V01 / O09 | followup.cjs | 同一主代理统一浏览器脚本；worker 不写该文件 |
| R07 / 其余 | 无共享源文件 | 可并行修改和运行 Python 局部测试 |
| 全部 / 状态文档 | feature-status 等 | 仅主代理更新，旧报告不回写成当时已通过 |

初始 OPEN_ACTIONABLE：R06、R07、V01；O08/O09 为新功能交付。外部 A01/E01/E03 与本轮本地实现分开。每项有本地验收，不以远程 CI 未运行触发 Fix 循环。


## 执行记录（本轮）

- Task 1：前置预算 + 11 个新测试；定向 18/18、全模块 69/69、独立进程 5/5 PASS。
- Task 2：委派 gpt-6.1-sol/max；RED→GREEN 13/13，CLI 及源字节保真 PASS。
- Task 3/5：离线引用新用例先 RED；复核补修前核心非性能150/152，最终 Export net6/net10 各28/28；样例两TFM构建、正式browser-sealed PASS。
- Task 4：委派同一模型；三包默认打包、SkipPack、身份负对照 PASS；CI 接入但远程未跑。
- Task 6：八组方案已交付，状态/模块文档已同步；独立复核与最终候选封存完成。
- 实现阶段选择持续存在的 Scalar 发送控件，保留诊断失败记录；没有增大超时、重跑旧崩溃或无关性能矩阵。
- Review Round 1：发现 O09-R01 编码分隔符假链接和 O09-R02 数组指针未展开；9 个新增用例先 RED，再定向修复。
- Review Round 2：R01 关闭；R02 发现同一验收内的尾部 NUL token，增加双元素数组回归先 RED，再加 ASCII 数字校验。
- Review Round 3：两项均 CLOSED；最终核心包、消费者、测试与样例 DLL 身份一致。OPEN_ACTIONABLE=0；本地门禁7/7，含外部事项总门禁7/10，按规则停止。
