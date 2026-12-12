# F07 执行状态

> 本文是 2026-10-27 的历史验收快照。后续变更见 [精度与依赖注入修复记录](fluentvalidation-fixes-2026-12-02.md) 和 [接入说明](fluentvalidation.md)。

日期：2026-10-27。计划：`fluentvalidation-plan.md`。

## 当前状态

- Implementation: COMPLETE（P0–P4 本地交付完成）；Release verification: PARTIAL（外部 CI / 缺失运行时 / 第三方工具限制单列）。
- 原有未跟踪文件：feature-expansion-proposal.md、fluentvalidation-proposal.md、github-extension-research.md、repair-status.md、tests/browser/README.md；保留原内容。
- OPEN_ACTIONABLE：0。
- BLOCKED_EXTERNAL：远程 GitHub Actions 尚未执行；本地缺少 .NET 5 运行时，该消费者仅编译通过，CI 设有单独运行作业。
- ACCEPTED_LIMITATION：静态请求投影、同步释放依赖、跳过动态/条件/不可表达规则，宿主自行运行校验。

## 变更影响分析（实施前）

ChangedFiles/Projects: 新增可选适配包、测试、示例和 eng/CI/docs；必要的核心内部集成点。
ChangedPublicContracts: AddSwaggerFluentValidation、模型/操作选择、诊断。
ChangedRuntimePaths: OpenAPI 请求约束投影；不改变真实请求验证流程。集成阶段确认并修复 net6 UI Token 配置序列化及自定义首页的二次 JSON 解析。
ChangedProviders: 保留 SwaggerGenerator/缓存 Provider；添加文档过滤器。
ChangedTFMs: 核心不变，新适配五目标，测试 net6/net10。
ChangedBuildPackaging: 新适配 NuGet 包和版本消费者。
ChangedBenchmarkHarness: 无。
ChangedDocsOnly: 否。
AffectedDependents: opt-in 宿主、示例、包消费者、SDK 文档输入。
RiskLevel: HIGH（DI、请求/响应隔离和第三方跨主版本 API）。

## 验证证据

基准 HEAD：38b8e542890ef3535aee1f52b47cd707427071db。既有功能证据保留于历史状态文件。

- P0：net10/FV12 公开元数据/作用域测试通过；后续 28 个共享回归验证 FV11 编译的适配器在 FV12 消费者实际运行。无需 FV12 薄包。
- P1：net6 元数据及 HTTP/隔离/注册/缓存 8 项通过（p1-net6.trx）。
- P2：net6 规则读取/组合/绑定 20 项通过（p2-net6.trx），包括 MinimumLength 的 Max=-1 不写入负上限、NotEmpty 非空修正。
- P3：net6 生命周期/缓存失败重试与并发/导出/精确数值/显式正则 6 项通过（p3-net6.trx）。
- 五目标适配器 build 通过；只有核心原有 EnumValues obsolete 警告。
- 核心 net6 完整非性能回归 136/136（core-net6.trx）。
- 证据目录：artifacts/fluentvalidation；修改后仅重跑受影响的范围，保留早期失败及修复前证据以追踪问题。

### 交付候选验证

| 检查 | 结果 / 证据 |
| --- | --- |
| 适配器 FV11/net6 | 37/37，delivery-fv11_net6.0_*.trx |
| 适配器 FV11/net10 | 38/38，delivery-fv11_net10.0_*.trx |
| 适配器 FV12/net10 | 38/38，delivery-fv12.trx；仍引用 FV11 编译基线 |
| 核心 net6/net10 | 139/139、141/141，delivery-core_*.trx；模板最终修改后两框架各 2 项真实 UI 配置/转义回归及下述浏览器复核通过 |
| Node | 33/33；node-tests.log，覆盖原数组/编码字符串、多方案、回调和恶意畸形配置 |
| 打包 | 五目标 DLL/XML、README/LICENSE/icon、FV 版本上下界和核心无 FV 依赖检查通过 |
| 真实包消费者 | netstandard2.0/net5 编译；netcoreapp3.1/net6/net10 FV11 和 net10 FV12 实际运行通过；consumer-*.log |
| 依赖审计 | adapter/sample High/Critical=0；audit-adapter.json、audit-sample.json |
| 导出 | net6/net10 JSON/YAML/Markdown/HTML；单元测试覆盖 Swagger2、默认值、扩展、多示例和 UInt64 精度 |
| SDK | 完整生成成功；受支持枚举范围的单独 fixture C# net6/net10、TypeScript 编译通过 |
| 浏览器 F07 | net6/FV11、net10/FV12 均 PASS；browser/net6.0/result.json、browser/net10.0/result.json |
| 受影响现有 UI | Session/Local 两轮 PASS；existing-browser.log，包含异步拦截器、API Key、OAuth 刷新/退出、切换文档和旧 Cookie 拒绝 |
| CI/差异检查 | 新增 7 个独立 job，YAML 解析通过；git diff --check 通过；未触发远程执行 |

NSwag 14.7.1 将 UInt64 最大枚举生成为 long，完整 C# 结果 CS0266；分类为 ACCEPTED_LIMITATION（第三方工具），保留完整文档/生成结果，未把公开数值转字符串或舍入。`eng/verify-fluentvalidation-sdk.ps1` 只在单独编译 fixture 排除超范围枚举项，不能据此声称完整 UInt64 SDK 支持。

包消费者验证使用最终本地 nupkg 和独立 NuGet 缓存，并重新解析 FV 11/12；核心包与适配包五目标均有 DLL/XML，适配包旧目标依赖范围 `[11.12.0,12.0.0)`，net10 为 `[11.12.0,13.0.0)`。发布版本号仍为 1.5.4，未提交、推送或发布。

### 浏览器验收

流程：`/docs/index.html` → 登录 → Bearer 授权 → Controller/Minimal Create 成功及空白输入 400 → Update 仅使用具名规则 → 上传/超长 note 拒绝 → 刷新授权恢复 → 退出。

使用仓库固定版本 Playwright Chromium（当前会话未提供 Browser 技能插件），回环地址由脚本随机分配；视口 1365×900 与 390×844。页面标题、非空操作列表、示例选择、翻译、真实 HTTP 结果和控制台均通过检查。预期的校验失败有 2 个 400 控制台记录，其他错误/警告为零；未进行其他浏览器兼容性承诺。

截图位于 `artifacts/fluentvalidation/browser/{net6.0,net10.0}/`：`demo-validation.png`、`minimal-validation.png`、`demo-upload.png`、`minimal-upload.png`、`mobile.png`。早期 failure 文件保留用于追踪，最终结论以 result.json 为准。

## 实施中确认的接口细化

FV11/FV12 的公开 IRegularExpressionValidator 仅提供 Expression，不提供 RegexOptions。不能从相同表达式推断 IgnoreCase 等行为。因此 Matches 默认 REGEX_METADATA 诊断；新增 UsePortablePatternFor<TModel,TValidator>，由宿主显式确认可移植语义，仅对匹配的静态、无条件规则写入 pattern。动态/条件规则仍不执行。这是公开元数据边界所需的显式适配，不使用私有反射。

IChildValidatorAdaptor 只暴露 ValidatorType：接口/抽象类型以及与显式映射不匹配的具体类型拒绝遍历；同一具体类型的固定实例与工厂无法区分。显式关系是宿主对静态规则一致性的保证，适配器不调用 factory/GetValidator。公开元数据探针与回归确认两主版本行为一致。

缓存算法及存储路径未改变，复用历史 `batch-a-status.md` 中固定规模性能证据；没有新增性能探针或大型资源矩阵。

## 循环记录

1. Review 1（静态规则与隔离）：修复动态子类型判定、单侧长度 -1、NotEmpty nullable、allOf 交集冲突；对应定向回归通过。
2. Review 2（真实集成）：修复 net10 结构化 FormFile 元数据、示例重复文件字段/缺失响应声明、netstandard 消费者日志依赖及 net6 UI 配置形状；补齐 HTTP/SDK/包消费者证据。
3. Review 3（最终受影响验证）：修复自定义首页 Config/OAuth/Interceptor 二次 JSON 解析；引号、反斜杠和脚本结束标记安全回归、F07 双框架浏览器与现有 Session/Local/OAuth 流程均通过。没有新可执行问题。

Completed: 五目标适配包、113 项 F07 回归、示例、导出、SDK 有界编译验证、包消费者、CI 与文档。
Open Actionable: 0。
Blocked Approval: 0。
Blocked External: GitHub Actions 未执行；net5 本地运行时缺失（编译已通过）。
Not Applicable: 自动验证中间件、发布操作、本轮性能重测。
Accepted Limitations: 静态投影/同步释放；正则及同类型工厂的公开元数据边界；NSwag UInt64 枚举编译限制及 JS number 精度。
Verified Boundaries: 业务条件/谓词/工厂调用为零；请求变体不污染响应；核心无 FV 依赖；无新增 High/Critical。
Deferred: 0（本批范围内）。

Task: F07；Round: 3/3；No-Progress Check: CLOSED；Next Action: 无自动修复；Implementation Status: COMPLETE。
