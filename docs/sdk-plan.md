# F10 SDK 生成与消费者验证计划

日期：2026-10-25。承接第二批 F06/F08/F09 后用户“继续实现功能”的授权，本轮实现文档交付链中的 F10。基线提交 `ca4014eef9170b41c96f50a095b4afc85c7a56af`，保留当前未提交工作区和前两批记录。

## 交付与顺序

1. **生成工具**：沿用固定 NSwag.ConsoleCore 14.7.1，从已导出的 OpenAPI 生成真正的 C# / TypeScript HTTP 客户端和 DTO。提供配置文件与批量生成脚本；不同文档有独立命名空间/模块，不混合类型。检查 operationId 缺失/重复、文档命名冲突；空文档明确跳过。输出只进 artifacts，不手改生成代码、不发布 SDK 包。
2. **真实消费者**：C# 生成代码在 net6/net10 编译并调用 .NET 10 本地示例；TypeScript 使用锁定编译器、Fetch 模板，在 Node 22 编译与调用。覆盖枚举、nullable、分页、声明的错误响应、Bearer + Query API Key、multipart 文件与非文件表单字段、版本化 Controller/Minimal API。示例只增加需要的明确 DTO/端点，并保持既有响应 JSON 兼容。
3. **交付链**：脚本负责导出、生成、编译、启动并清理本地服务、记录结果。CI 新增 SDK job，保存文档/生成代码/测试结果。文档说明运行框架、生成客户端目标框架、授权注入、base URL、错误处理、生成文件再生以及工具支持边界。

## 约束与支持边界

- 五目标核心库和当前核心依赖不变；NSwag 仅为独立构建工具，继续保留原枚举冒烟测试。
- 本批不实施 F07、F11–F13、SDK 发布服务、自动包版本管理、任意语言 SDK、完整 OAuth 登录或刷新流程。
- TypeScript 默认 number 不能无损表示所有 64 位整数；大整数 OpenAPI 原始精度与 SDK 数值能力分开说明，不用类型断言掩盖舍入。
- 不提交、推送、发布、修改项目发布版本或覆盖批准的契约基线。

## 影响分析与验收

ChangedFiles：eng SDK 配置/脚本、两套 SDK 消费者、新示例 DTO/端点、CI、文档。
ChangedProjects：net10 示例、独立 C# SDK 消费者和 TypeScript 工具项目。
ChangedPublicContracts：核心库无变更；示例增加有类型的分页/错误响应，现有 Echo/Upload 响应保持 JSON 结构。
ChangedRuntimePaths：生成后的客户端 HTTP 请求及新增示例端点。
ChangedProviders：无。
ChangedTFMs：核心五目标不变；C# 客户端验证 net6/net10。
ChangedBuildPackaging：独立 SDK 工具与生成产物，不修改 NuGet 核心打包。
ChangedBenchmarkHarness：无。
RiskLevel：MEDIUM。

先运行生成/编译和定向消费者，再执行真实 HTTP 集成与导出契约 lint；涉及示例现有响应的浏览器流程在最终阶段验证。复用核心库 136/138 xUnit、五目标构建/包消费者和缓存探针等未受影响证据。外部 CI 单独记录。Review → Fix → Review 最多三轮，只在 OPEN_ACTIONABLE > 0 时继续。

## 初始清单

Implementation：0/3（生成、消费者、交付链）。本地 Gate：0/4（生成检查、双语言编译、HTTP 集成、示例契约与回归）。
OPEN_ACTIONABLE：上述三项。
BLOCKED_EXTERNAL：GitHub Actions。
NOT_APPLICABLE：SDK 历史性能基线。
DEFERRED：范围外功能。

## 执行结果

2026-10-25：三项交付完成，本地 Gate 4/4；生成器定向测试 5/5，C# net6/net10 各 13 项、TypeScript 17 项真实调用通过。两轮 Review 后 OPEN_ACTIONABLE = 0，外部 CI 单独等待。具体证据和边界见 [sdk-status.md](sdk-status.md)。初始清单保留用于对照，不覆盖此前批次记录。
