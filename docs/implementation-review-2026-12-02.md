# 整体实现与功能设计对照审查

> 本文保留修复前审查证据。后续 R01–R04 修复、F11–F13 实施和优化闭环见 [当前功能矩阵](feature-status.md)。

审查日期：2026-12-02（Asia/Shanghai）。候选：HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加当时未提交的工作区，包含未跟踪的 FluentValidation 扩展。审查子任务使用 `gpt-6.1-sol / max`，未使用 luna_worker。

本次只审查、运行验证、保存复现附件及报告；没有修复生产代码、暂存、提交、发布或改版本。历史状态报告中的 CLOSED/OPEN_ACTIONABLE=0 仅代表当时的审查范围；本报告记录本次新证据，不改写历史结果。

**结论**

F01–F10 都已有实际实现；其中 F02 和 F07 发现需要修复的边界缺陷，不能按“全部完成且无遗漏”结项。F11–F13 尚未实现，原设计将其列为可选后续模块，不能视为已承诺批次的漏做。另有 F07 SDK 实际请求验收口径不一致、契约基线未批准和外部验证未闭环。

本次确认 **4 个 OPEN_ACTIONABLE 生产代码问题**，全部有独立最小复现。它们影响文档正确性或生成可用性；没有复现鉴权绕过、任意代码执行或凭据泄露。核心包及适配包 NuGet 审计均为 High/Critical=0；这项结果仅覆盖报告中的依赖图。

**对照依据**

- [功能扩展总方案](feature-expansion-proposal.md)：F01–F13 候选与验收。
- [基础修复计划](repair-plan.md)、[第一批计划](batch-a-plan.md)、[第二批计划](batch-b-plan.md)、[SDK 计划](sdk-plan.md)：已实施范围。
- [FluentValidation 方案](fluentvalidation-proposal.md)、[FluentValidation 实施计划](fluentvalidation-plan.md)：F07 独立包、静态映射、隔离、DI 和集成验收。
- 对照当前源码、测试、示例、脚本和 workflow；各 status 文件作为历史证据，未将旧 PASS 直接当成当前候选全面通过。

**逐功能 TODO 总表**

| 编号 | 功能 | 当前判断 | 剩余事项 |
| --- | --- | --- | --- |
| 基础 | 独立登录、路由保护、应用隔离、缓存、旧框架兼容 | 核心能力已实现，现代回归与五目标构建通过 | 旧运行时与外部 CI 见下文 |
| F01 | 安全方案、宿主方案、Policy/scopes、AND/OR | 已实现，本轮未发现新缺陷 | fallback/复杂策略继续由显式选择器表达，不代替宿主授权 |
| F02 | 请求/响应单示例与多示例 | 已实现主要能力，存在缺陷 | R03 根路径遗漏；R04 多模型 Provider 请求选择失败 |
| F03 | 枚举名称、描述、别名和精确数值 | 已实现，本轮回归通过 | SDK 对 UInt64 的支持边界另列，不能由文档精度推导 SDK 等价支持 |
| F04 | net6/net10 Minimal API | 已实现，混合 MVC、分组、授权、上传等有回归 | 不向旧框架承诺不存在的端点 API |
| F05 | 多方案 Token 存储与文档隔离 | 已实现，Node 33/33 通过 | 生产身份平台及跨浏览器验证不能由本机测试替代 |
| F06 | XML 聚合与成员级 inheritdoc | 已实现，纳入主库回归 | 嵌套/path/select 不在支持范围 |
| F07 | FluentValidation 文档同步 | 独立包与主要映射已实现，存在缺陷 | R01 浮点舍入；R02 未选验证器被构造；SDK 验收口径待明确 |
| F08 | JSON/YAML/Markdown/静态 HTML 导出 | 已实现，纳入主库回归 | 只读 HTML、非事务性 IO、Provider/HTTP 差异为已说明边界 |
| F09 | OpenAPI lint 与破坏性变更检测 | 工具、固定样本和 CI 配置已实现，固定样本 7/7 | 真实契约尚无批准基线；远程 workflow 未在本轮执行 |
| F10 | C#/TypeScript SDK 工具链 | 已有生成、编译、真实消费者及历史 HTTP 证据 | 本轮未重跑完整 SDK 链；F07 专属消费者只有编译/反射检查 |
| F11 | Scalar / Knife4j 可选 UI | 未实现，DEFERRED | 需单独选择 UI、支持框架和授权/资源路由验收范围 |
| F12 | 宿主 SSO/Policy、共享会话参考实现 | 部分基础已存在，完整模块未实现，DEFERRED | 已有 ITicketStore 扩展和部署说明；缺专门的宿主授权模式、参考实现及双实例退出验证 |
| F13 | 微服务文档聚合 | 未实现，DEFERRED | 独立适配项目、白名单拉取、冲突处理、下游故障与缓存策略 |

**已完成 TODO（CLOSED，限定为列出的能力）**

- [x] 独立命名 Cookie Scheme，不接管宿主默认认证；内存票据、绝对过期和退出撤销。
- [x] 登录/退出 POST 防伪，失败限流及结构化日志；登录页输出编码、不回显密码。
- [x] UI/JSON/YAML、自定义路由、根前缀和 PathBase 的保护与路由回归。
- [x] 应用级 DI 配置；同步/异步文档缓存、同键生成合并、失败重试、独立恢复副本、容量/过期/清理接口。
- [x] 五个目标框架的核心库与 FluentValidation 适配器均成功构建。
- [x] F01：方案映射、唯一方案推导、显式 scopes、匿名覆盖、手工声明保留及 401/403 保留。
- [x] F02：JSON/非 JSON 示例、响应状态码/媒体类型、类型默认/操作覆盖、Provider DI 作用域、单/多示例和 Swagger2 降级。
- [x] F03：实际序列化值对应的 enumNames/enumDescriptions、负数/别名/字符串/UInt64、缓存和导出保真。
- [x] F04：Endpoint ApiExplorer、WithSwaggerApiGroup、MVC/Minimal 混合、net10 TypedResults/版本路由、上传和真实 HTTP 回归。
- [x] F05：Bearer/API Key/OAuth2、多方案选择、Session/Local、文档隔离、单方案退出、异步回调及迟到 OAuth 结果失效。
- [x] F05：OAuth 持久化字段白名单、历史 v3 记录清理，Session 不访问 localStorage；本轮 33 个 Node 用例通过。
- [x] F06：显式程序集/XML 聚合、cref/基类/接口/闭合泛型继承、本地注释优先、循环/缺目标诊断。
- [x] F07：独立可选包，核心不依赖 FV；FV11 编译基线及 net10/FV12 消费测试。
- [x] F07：显式模型/操作选择、RuleSet、NotNull/NotEmpty/长度/范围、集合和显式子验证器映射、诊断及冲突检测。
- [x] F07：JSON/Query/Route/Form 绑定、请求专属 Schema、副本隔离、递归引用及响应不受污染。
- [x] F07：生成作用域、所选验证器复用、缓存命中不再读取规则、失败可重试；已声明纯异步释放依赖的限制。
- [x] F07：示例项目、包消费者、导出、SDK 有界编译脚本、浏览器脚本、七个 CI job 和升级说明。
- [x] F08：批量四格式导出、文档名文件安全、同步/异步 Provider、异步作用域释放、转换回调和无网络资源 HTML。
- [x] F09：锁定工具、lint、差异报告、固定正反样本；缺基线时明确 NOT_RUN_NO_BASELINE。
- [x] F10：批量客户端生成、文档独立模块、operationId/命名冲突诊断、可选 multipart 模板、C#/TS 消费者和 CI 配置。

以上勾选表示这些子能力存在并具有对应代码/测试；不表示 F02/F07 下面的边界缺陷已关闭。

**尚未完成：可执行缺陷（OPEN_ACTIONABLE）**

优先级是修复顺序，不是 CVSS 等级。R01 优先处理；R02–R04 随后处理。每项都需要回归用例，不能用现有全套测试通过来关闭。

- [ ] **R01 / P1：FluentValidation 的 double 边界被舍入，可能生成错误约束或阻止整份文档生成。**
  - 位置：[RuleReader.cs:372](../src/Bing.Extensions.Swashbuckle.FluentValidation/Internal/RuleReader.cs#L372)，`Convert.ToDecimal(value, ...)`。
  - 复现：`LessThan(0.10000000000000002d)` 的排他上界变成 `0.1`；运行时允许的 `0.1` 被生成约束排除。
  - 更严重的同根因场景：`GreaterThan(1d).LessThan(1.0000000000000004d)` 允许运行时值 `1.0000000000000002`，投影却因上下界塌缩抛出 `SCHEMA_CONFLICT`。
  - 影响：F07 规则语义、文档服务/导出可用性及客户端约束；不能视为第三方 SDK 的 UInt64 限制。
  - 验收：常量 double/float 的边界转换不静默改变合法输入集合；无法可靠表达时明确诊断并按约定处理；补充相邻浮点数、负数、极小值、单/双侧范围，并在 FV11/FV12 验证。
  - 证据：独立探针输出（`artifacts/implementation-review-20261202/fluentvalidation-probe/probe-output.txt`）、源码/依赖哈希（`artifacts/implementation-review-20261202/fluentvalidation-probe/candidate-manifest.json`）。

- [ ] **R02 / P2：只选中一个验证器，仍会构造同模型其他未选验证器。**
  - 位置：[SwaggerFluentValidationDocumentFilter.cs:153](../src/Bing.Extensions.Swashbuckle.FluentValidation/SwaggerFluentValidationDocumentFilter.cs#L153)，`GetServices(contract).ToArray()` 后才按类型筛选。
  - 触发：宿主通过多个 `IValidator<T>` 注册验证器，所选验证器没有单独的具体类型注册。
  - 复现：显式选择 `DoubleValidator`，另外注册的 `UnselectedThrowingValidator` 构造次数仍为 1，其异常使所选操作报 `VALIDATOR_RESOLUTION`。
  - 影响：未选验证器的构造依赖、副作用和故障侵入文档生成；不符合“显式选择、仅解析选中验证器”的预期隔离。
  - 临时规避：为所选验证器注册具体类型，使现有直接解析分支先命中。
  - 验收：多验证器接口注册时不实例化未选类型；无可唯一定位的注册应在不调用其他工厂的前提下明确诊断；补充未选构造计数、构造异常和作用域释放回归。
  - 证据：同一 F07 探针输出（`artifacts/implementation-review-20261202/fluentvalidation-probe/probe-output.txt`）。

- [ ] **R03 / P2：根路径接口的请求/响应示例被静默跳过。**
  - 位置：[SwaggerExamplesDocumentFilter.cs:466](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Examples/SwaggerExamplesDocumentFilter.cs#L466)，把空 `RelativePath` 直接跳过。
  - 复现：Controller `[HttpPost("/")]` 的实际 ApiExplorer `RelativePath` 是空字符串；注册 `SwaggerRequestExample` 后，`Paths["/"].Post` 存在，但示例数量为 0。
  - 影响：根路径操作没有进入示例处理列表；请求、响应和类型默认示例均受该分支影响。
  - 验收：将合法根路径规范化为 `/`，区分无效描述；使用真实 MVC ApiExplorer 补充根路径请求/响应/默认示例测试，并核对 Minimal API 根路径。
  - 证据：实际 Provider 探针（`artifacts/implementation-review-20261202/probes/Program.cs`）、输出（`artifacts/implementation-review-20261202/probes/results.txt`）。

- [ ] **R04 / P2：多模型示例 Provider 即使指定 ParameterName 也无法用于请求示例。**
  - 位置：[SwaggerExamplesDocumentFilter.cs:100](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Examples/SwaggerExamplesDocumentFilter.cs#L100)。
  - 触发：同一 Provider 实现并注册 `ISwaggerExamplesProvider<A>` 和 `<B>`，请求特性明确 `ParameterName="body"`，该参数类型为 A。
  - 根因：代码在查找指定参数之前，无 expected model 调用 `GetProviderModelType`，直接触发多模型歧义异常。
  - 复现：整份 Swagger 生成失败，仍提示“specify a matching request parameter”，尽管已经指定。
  - 验收：先按参数名/实际 CLR 类型消除歧义，再校验 Provider；无消歧信息才报错。覆盖双模型 Provider 的请求/响应及真正歧义场景。
  - 证据：同一 Provider 探针输出（`artifacts/implementation-review-20261202/probes/results.txt`）。

**验收口径待明确（BLOCKED_APPROVAL）**

- [ ] **A01：批准真实 API 契约基线。** 当前差异检查器已实现，也能识别固定破坏性样本；没有批准基线时只能报告 lint 通过和 `NOT_RUN_NO_BASELINE`，不能宣布真实版本兼容。本轮不自行建立或覆盖批准基线。
- [ ] **A02：统一 F07 SDK 验收范围。** 原 [方案](fluentvalidation-proposal.md) 的验收表包含“生成客户端编译与真实请求”，后续 [实施计划](fluentvalidation-plan.md) 收窄到固定工具生成编译。当前 [C# 消费者](../tests/FluentValidation.SdkConsumer/Program.cs) 仅反射 StringLength 并检查请求/响应隔离；[TypeScript 配置](../tests/SdkConsumer.TypeScript/tsconfig.fluentvalidation.json) 只有 `tsc noEmit`。已有浏览器/HTTP 测试不能证明 F07 生成客户端调用正确。若保留原验收，需要让生成 C#/TS 客户端实际请求 Create/Update/失败校验/上传；若接受收窄，应明确记录。此项不是第 5 个已确认生产代码缺陷。

**外部验证待完成（BLOCKED_EXTERNAL）**

- [ ] **E01：当前候选的远程 GitHub Actions 执行证据。** workflow 文件存在；本轮未触发远程 CI，不能把本地构建/测试或 YAML 检查写成远程通过。
- [ ] **E02：.NET 5 实际包消费者运行。** 本机没有 .NET 5 runtime；本轮五目标编译通过不替代运行验收。历史报告同样将它单列。

**可选功能与优化 TODO（DEFERRED，未在本次审查中实施）**

这些项分别属于原设计后续模块或新增建议；不作为本轮自动修复任务，也不阻塞既定支持范围内的发布，除非后续被选入交付范围。

- [ ] **D01 / F11：可选 Scalar/Knife4j UI。** 单独实现并验证登录、退出、PathBase、自定义路由、静态资源、文档地址及 Token 行为；现有 Swagger UI 插件不能直接视为已适配。
- [ ] **D02 / F12：企业授权及共享会话参考实现。** 在现有 ITicketStore 扩展基础上增加宿主 Scheme/Policy 模式、分布式参考实现与双实例退出/过期测试。
- [ ] **D03 / F13：网关文档聚合。** 需独立需求和项目；覆盖服务白名单、远程超时、凭据来源、Schema/operationId 冲突和故障降级。
- [ ] **O01：统一当前功能索引和验收矩阵。** 总提案仍写“均未实施”，多个历史 status 又各自称完成且引用不同候选。保留历史文件，在 README 链接单一当前矩阵，并标出新发现的 R01–R04；避免把旧计数/旧包用于当前结论。
- [ ] **O02：优化缓存前先建立代表性用例。** 既有报告的小文档探针中快照恢复耗时/分配高于直接生成。按真实文档大小和过滤器成本测量，再评估恢复开销、缓存启用建议和并发控制；本轮未改热路径，不重复 Benchmark。
- [ ] **O03：改善离线 HTML/Markdown 阅读体验。** 当前已满足只读交付，但主要展示原始 JSON。可增加参数/响应表、Schema 链接、搜索和示例展开，保持无网络依赖与文本编码。
- [ ] **O04：加强 SDK 的数值支持策略。** UInt64 超范围枚举与 TypeScript number 保持明确限制；如要增强，单独评估生成模板/类型映射，并验证实际序列化往返，不能为了编译成功更改公开契约或舍入数值。
- [ ] **O05：改善严格 CSP 下的 UI 配置方式。** 自定义首页仍通过 `Function`/`eval` 解析宿主回调/插件字符串；可探索预注册函数或外置脚本入口，并增加 CSP 浏览器验收。这是部署兼容性/加固建议，本轮没有证据证明输入可被攻击者控制。
- [ ] **O06：完善 Examples Provider 生命周期支持说明。** 当前示例过滤器同步释放 scope；可像 F07 一样明确要求依赖可同步释放并增加定位诊断，或另行评估异步过滤器管线。

**已接受的边界（ACCEPTED_LIMITATION）**

- F07 不执行 Validate/ValidateAsync、业务谓词、条件或动态工厂；运行时验证由宿主负责。动态规则跳过并诊断，不是假装支持。
- F07 required 推导默认关闭；具名 RuleSet 默认不包含未命名规则。必须与宿主实际绑定/验证选择一致。
- F07 正则需要显式可移植映射；同类型子验证器实例/工厂的差异受公开元数据限制。同步文档管线要求依赖可同步释放。
- Swagger2 多示例会单示例降级；无法表达的安全方案需要显式转换或拒绝。
- XML inheritdoc 支持成员级约定，不提供完整 Sandcastle/path/select 引擎。
- 离线 HTML 只读；Provider 导出不执行 HTTP PreSerializeFilters；取消/写文件不保证整个目录事务性。
- NSwag 的完整 UInt64 枚举编译与 TypeScript number 精度有限；F07 SDK 通过的是受支持范围 fixture，完整文档另保留。
- 文档登录 Cookie 和业务 API Token 独立；实例内会话/限流不自动成为分布式服务。部署共享状态由宿主负责。
- 已完成快照容量不限制正在生成的所有不同键；动态按用户/租户文档不在当前缓存设计范围。

**已验证边界（VERIFIED_BOUNDARY）与不适用项（NOT_APPLICABLE）**

- [x] 本轮既有回归验证了请求副本隔离、未执行动态业务规则、Session/Local 存储边界、退出后迟到 OAuth 结果处理等覆盖内行为；R01–R04 不在原有回归覆盖中。
- [x] 复现已经证明浮点边界塌缩和未选验证器构造；这两项归为 OPEN_ACTIONABLE，不能因预期是保守投影而归入接受的限制。
- netstandard2.0 独立启动不适用，它是库目标；应通过消费者验证。
- 本轮没有产品代码变更，不建立新性能基线，不跑大型资源矩阵，不发布包，不自动进入修复循环。

**本次实际验证**

测试前影响分析：产品 ChangedFiles/Projects/PublicContracts/RuntimePaths/TFMs/BuildPackaging 均为无；审查覆盖核心库、适配器与现有消费者工具。以现有非性能回归、两包五目标构建、Node/契约样本和四个定向缺陷探针验证。探针/报告为唯一新增文件范围，RiskLevel=LOW。

本轮候选与证据清单（`artifacts/implementation-review-20261202/candidate-manifest.json`） 固定记录 HEAD、问题源码哈希、五份 TRX 的准确路径和计数、构建命令及探针位置。下表测试结果均对应该清单，不通过跨轮目录通配选择证据。

| 验证 | 当前候选结果 | 证据 |
| --- | --- | --- |
| 核心 net6 非性能测试 | 138/138 | 候选证据清单中的 core/net6.0 TRX |
| 核心 net10 非性能测试 | 140/140 | 同目录 net10.0 TRX |
| FV11 / net6 | 37/37 | `fluentvalidation11` 的 net6.0 TRX |
| FV11 / net10 | 38/38 | `fluentvalidation11` 的 net10.0 TRX |
| FV12 / net10 | 38/38 | `fluentvalidation12` 的 net10.0 TRX |
| 授权存储 Node 测试 | 33/33 | `node --test tests/javascript/authorization-storage.test.cjs` 本次工具输出 |
| 契约检查固定样本 | 7/7 | `node --test tests/contract/contract.test.cjs` 本次工具输出 |
| 两包五目标 Release build | 通过，0 errors | `dotnet build src/Bing.Extensions.Swashbuckle.FluentValidation/Bing.Extensions.Swashbuckle.FluentValidation.csproj -c Release --no-restore`（包含核心项目引用） |
| 核心包 NuGet 审计 | High/Critical=0 | audit-core.json（`artifacts/implementation-review-20261202/audit-core.json`） |
| 适配包 NuGet 审计 | High/Critical=0 | audit-fluentvalidation.json（`artifacts/implementation-review-20261202/audit-fluentvalidation.json`） |
| R01/R02 独立复现 | 确认问题存在 | FV 探针源码、输出、候选哈希 |
| R03/R04 实际 Provider 复现 | 确认问题存在 | Examples 探针源码及 results.txt |
| 差异格式 | `git diff --check` 通过 | 保留既有 CRLF 提示，无产品代码编辑 |

既有测试合计 **431/431**；这不包括为了确认缺陷而编写的诊断探针，也不表示全部设计验收通过。测试编译存在既有 API obsolete/nullable 提示。本轮未重跑浏览器、完整 SDK HTTP、打包/包消费者和缓存性能；其历史材料只用于了解交付范围，不作为本轮当前候选 fresh PASS。未新审计 npm/浏览器依赖。

**当前状态**

- Task：implementation-review-20261202；Round：1（只审查，不进入 Review→Fix 循环）。
- Implementation：F01–F10 已落地，F02/F07 有新缺陷；不计算未经冻结条目定义的完成百分比。
- IMPLEMENTATION_STATUS：NEEDS_FIX；OPEN_ACTIONABLE：4。
- TEST_STATUS：既有回归 PASS；新增探针确认遗漏，待补正式回归并修复。
- PERFORMANCE/RESOURCE_EVIDENCE_STATUS：本轮未测，未受变更影响的历史材料保留。
- EXTERNAL_GATE_STATUS：当前 CI 与 net5 runtime 证据待完成；真实基线待批准。
- RELEASE_STATUS：本次不做发布批准；不能标记全部门禁 PASS。
- Completed：上述已完成能力及本轮审查/验证/证据报告。
- Open Actionable：R01–R04。
- Blocked Approval：A01–A02；Blocked External：E01–E02。
- Not Applicable / Accepted Limitations / Verified Boundaries / Deferred：按前述分组记录。
- No-Progress Check：CHANGED（得到新的可复现证据）。
- Next Action：审查交付结束；后续修复按 R01 → R02 → R03/R04，先定向回归，再扩大受影响测试。
