# 功能设计对照复审与 TODO（2026-12-02）

> 这是修复前的复审记录。R06、R07 和 V01 的后续处理见 [优化验收记录](optimization-closure-2026-12-02.md)。

本次结论：F01–F13 均已有对应实现，主要功能链路已落地，但不能认定全部闭环。新增确认 **2 项缺陷（P1、P2 各一项）和 1 项本地可补的验收缺口**。其中聚合解析可导致进程栈溢出，属于发布前必须处理的安全问题。真实契约基线、远程 CI、生产 SSO/共享缓存验收仍未完成。

审查对象为 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加当时未提交的工作区，不是已发布版本。对照 [功能扩展设计](feature-expansion-proposal.md)、[FV 设计](fluentvalidation-proposal.md)、[后续实施计划](superpowers/plans/2026-12-02-followup-closure.md) 与 [当前功能索引](feature-status.md)。子任务使用 `gpt-6.1-sol / max`，未使用 luna_worker。

本轮进行了源码、测试覆盖与交付脚本复核，以及隔离的定向验证；只新增审查材料和修正状态文档，未修复生产代码、未修改正式测试、未提交或发布。

## 1. 新增缺陷和验收遗漏

### R06：聚合解析的深度限制不能防止初始解析栈溢出

- [ ] **P1 / OPEN_ACTIONABLE / 安全缺陷。** 修复聚合输入在进入递归对象构建前缺少有效深度限制的问题。
- 定位：[SwaggerDocumentAggregator.cs](../src/Bing.Extensions.Swashbuckle.Aggregation/SwaggerDocumentAggregator.cs#L107)，`OpenApiStringReader.Read` 调用及其 `MaxDepth=64` / `MaxNodeCount=100_000` 配置。
- 触发前提：宿主明确配置的白名单下游返回异常深嵌套的 JSON/YAML 文档，且有获准访问的调用方触发拉取。不是浏览器可以任意指定上游 URL，也不是已证实的身份认证绕过。
- 本地证据：使用内存 HTTP handler 调用真实 `SwaggerDocumentAggregator.GetDocumentAsync`，在独立子进程内输入约 32 KB 的深嵌套文档，进程输出 `Stack overflow.`，堆栈停留在 SharpYaml 的 `YamlSequenceNode` / `YamlNode.ParseNode` 递归对象构建中，未返回预期的 `InvalidDocument`。输入远小于默认 4 MiB 响应上限。探针没有访问外部网络或实际业务服务。
- 原因和影响：Readers 设置的预算不足以保护前面的 YAML DOM 构建；进程已经退出时，异常转换和解析前后取消检查无法补救。部署在同一进程内的聚合宿主可能整体不可用。
- 现有测试遗漏：[DocumentBoundaryTests.cs](../tests/Bing.Extensions.Swashbuckle.Aggregation.Tests/DocumentBoundaryTests.cs#L90) 仅以 80 层输入验证正常拒绝，没有覆盖递归解析导致的进程退出。历史 58/58 通过不能证明此边界安全。
- 修复方向：在递归 DOM 构建前执行有界流式结构检查，覆盖 JSON 和 YAML；或选用有有效前置资源限制的解析路径。不能仅降低响应字节上限、再包一层 `catch` 或增大线程栈。
- 验收要求：危险深度、深层对象/数组、YAML 结构及别名预算的负向用例应在子进程中运行，断言受控拒绝、进程正常存活，并覆盖合法边界。YAML 别名放大在本轮未确认，属于修复时应覆盖的边界，不记为第二个已证实漏洞。
- 证据：隔离探针（`artifacts/reaudit-20261202/security-probe/Program.cs`）、标准输出（`artifacts/reaudit-20261202/security-probe/depth-16384.stdout.txt`）、错误堆栈（`artifacts/reaudit-20261202/security-probe/depth-16384.stderr.txt`）。

### R07：SDK 数值预检依赖 JSON 写法，存在漏报

- [ ] **P2 / OPEN_ACTIONABLE / 工具正确性缺陷。** 按数值语义统一检查整数、小数和指数形式的安全整数范围。
- 定位：[check-numeric-boundaries.py](../eng/sdk/check-numeric-boundaries.py#L17)。`int` 分支检查安全整数和 Int64 范围；`Decimal` 分支只检查转换为 binary64 时是否舍入。
- 已复现：相同的数值 `10000000000000000`，整数写法产生 `JAVASCRIPT_UNSAFE_INTEGER` 且 `--fail-on-risk` 退出码为 2；`10000000000000000.0` 和 `1e16` 均报告 `PASS`，退出码为 0。
- 影响：仅变更 JSON 数字文本形式即可改变风险门禁结果。这里并不是声称该值本身无法被 binary64 精确表示；它超出了工具承诺检查的安全整数范围，而该分类不应依赖词法写法。Int64 越界标记也仅覆盖 `int` 分支。
- 修复方向：对有限且数学上为整数的 `Decimal` 同样执行范围检查，保留精确值和 JSON Pointer；舍入风险可以作为另一项诊断，避免混淆“该值可表示”与“属于安全整数范围”。
- 验收要求：正负边界、整数/小数/指数等价表示、Int64 边界、小数舍入与 CLI 退出码；继续保证公开契约不被改写。
- 证据：三种文本形式的实际 CLI 结果（`artifacts/reaudit-20261202/numeric-probe-result.json`）、验证脚本（`artifacts/reaudit-20261202/verify_evidence_and_numeric.py`）。现有 2 个 Python 用例没有覆盖等价文本形式。

### V01：Scalar 调试成功路径缺少浏览器验收

- [ ] **P2 / OPEN_ACTIONABLE / 验收缺口。** 补充 Scalar 原生业务授权后的成功请求验证。
- 定位：[followup.cjs](../tests/browser/followup.cjs#L58)。目前真实浏览器打开调试面板并发送请求，只断言没有业务凭据时返回 401。
- 已证明的范围：独立文档登录不会授予业务权限，页面/文档/本地资产能加载，退出能撤销文档访问。
- 尚未证明的范围：在 Scalar 原生授权 UI 输入有效业务凭据后，请求头正确发送、返回预期成功状态与响应体。自定义前缀和 PathBase 的页面地址由 TestServer 覆盖，但不能替代浏览器真实业务请求覆盖。
- 本项不是已确认的认证功能故障。建议最小验收为有效 Bearer → 成功响应、撤销凭据 → 401，再覆盖带 PathBase 的请求地址；保留现有文档 Cookie 与业务 Token 分离断言。

## 2. 对照功能设计的逐项 TODO

勾选表示本条明确描述的范围有实现和证据；未勾选项表示仍需处理。基础实现与未完成验收分别列出，不用一个百分比掩盖边界。

- [x] **基础能力：** 独立文档登录、POST 防伪、会话撤销、路由保护、应用隔离、同步/异步缓存与五目标构建。核心包已有 .NET 3.1/5/6/10 实际消费者运行证据，netstandard 是库目标。
- [x] **F01 安全元数据：** 安全方案映射、Policy/scopes 分离、显式 AND/OR、匿名覆盖、手工声明保留、401/403 保留。复杂宿主策略/fallback policy 仍需显式选择器；文档声明不实施业务授权。
- [x] **F02 示例：** 请求/响应单示例和多示例、状态码/媒体类型选择、DI Provider、操作覆盖、缓存往返，以及根路径和 Minimal API 参数名修复。Swagger 2 使用已说明的单示例降级。
- [x] **F03 枚举元数据：** 名称/描述扩展、别名约定、数字/字符串、负值、UInt64、参数/Schema、缓存/导出。不能把文档数值保真等同于所有 SDK 数值类型都兼容。
- [x] **F04 Minimal API：** net6/net10、与 MVC 混用、分组版本、名称/标签、授权、上传和 net10 TypedResults；已有真实 HTTP 对照。旧目标不提供框架本身没有的端点 API。
- [x] **F05 多方案 Token：** Bearer/API Key/OAuth2、Session/Local、按文档隔离、刷新恢复、单方案撤销及回调保留。此插件属于 Swagger UI。
- [x] **F06 XML 注释：** 多来源聚合、成员级 inheritdoc、基类/接口/闭合泛型、显式注释优先、循环/缺失诊断。XML 读取禁止 DTD 并关闭外部解析；完整 path/select/Sandcastle 语义不在范围内。
- [x] **F07 FluentValidation：** 独立 FV11/12 适配、常用静态规则、RuleSet/子规则显式选择、请求 Schema 隔离、DI 生命周期、诊断、缓存/导出及真实 SDK HTTP。条件/业务谓词不执行，默认不推导字段存在性。
- [x] **F08 导出：** JSON/YAML/Markdown/静态 HTML、批量文档、模型/参数/响应/示例阅读、本地搜索、离线和移动布局。HTML 只读；Provider 导出不执行 HTTP PreSerializeFilters，目录输出不承诺事务性。
- [x] **F09 契约工具：** 固定 lint/差异工具、正反样本、CI 作业和报告已实现。
- [ ] **F09 真实兼容性验收：** A01 尚无已批准业务基线，实际兼容状态仍为 `NOT_RUN_NO_BASELINE`。
- [x] **F10 SDK：** C#/TypeScript 生成、命名冲突诊断、multipart 模板、编译和真实 HTTP 已实现。完整契约保留，受限 fixture 的 UInt64 排除已显式记录。
- [ ] **F10/O04 数值风险预检完整性：** 修复 R07 后才能恢复“预检已闭环”的结论。
- [x] **F11 Scalar 基础适配：** 独立 net10 包、本地固定资产、根路径/自定义前缀/PathBase、页面与资产保护、登录退出已实现；R05 控制字符路径问题已修复。
- [ ] **F11 Scalar 成功调试验收：** V01 待补；Knife4j、旧框架适配及 Token 插件迁移属于后续产品范围。
- [x] **F12 企业授权：** 显式宿主 Scheme/Policy、UI Challenge、文档 401、策略 403、共享受保护票据、跨实例退出和绝对过期已有本地实现与测试。
- [ ] **F12 真实部署验收：** E03 尚未连接目标 IdP、代理和共享 Redis/Data Protection 环境。
- [x] **F13 聚合基础实现：** 独立 net10 包、多文档入口、固定白名单、宿主策略、禁止自动重定向/转发用户凭据、解压后容量限制、失败处理和服务级缓存。
- [ ] **F13 解析安全闭环：** R06 待修。现有深度/节点设置不能记为已验证的全流程防护；真正 JSON 合并及服务发现仍未实施。

## 3. 此前缺陷与优化的复核状态

- [x] **R01 / CLOSED：** FV 浮点边界 roundtrip 校验及 `NUMERIC_PRECISION` 诊断；不把不可表达值舍入后当成原约束。
- [x] **R02 / CLOSED：** 只解析明确选定的 Validator，拒绝为猜测类型而执行未知接口工厂或构造所有验证器。
- [x] **R03 / CLOSED：** 根路径规范化并投影示例，MVC/Minimal 集成覆盖。
- [x] **R04 / CLOSED：** 多模型 Provider 先按显式参数确定模型，兼容 net6 ApiExplorer 参数名。
- [x] **R05 / CLOSED：** Scalar 文档路径拒绝控制字符/空白，既有修复及 11/11 测试证据仍有效。
- [x] **O01 / CLOSED：** 当前功能索引与历史设计分开；本次新增发现同步写回索引。
- [x] **O02 / CLOSED（测量）：** 代表性缓存探针和启用策略已有数据；不代表恢复路径性能问题已全部消除。
- [x] **O03 / CLOSED：** 离线参数/响应/模型/示例可读性、本地搜索和移动布局。
- [ ] **O04 / OPEN_ACTIONABLE：** 数值报告与门禁已实现，但 R07 表明扫描覆盖不完整。
- [x] **O05 / CLOSED（有限范围）：** 预注册回调无需 unsafe-eval，拒绝遗留字符串配置；完整无 inline CSP 未实现。
- [x] **O06 / CLOSED（约束说明）：** Provider 同步释放约束已明确；没有提供异步专用文档构建依赖支持。
- [x] **A02 / CLOSED：** FV 的 C# net6/net10 与 TypeScript 生成客户端真实创建、更新、错误验证和上传。
- [x] **E02 / CLOSED：** .NET 5 核心/FV11 包消费者已有隔离运行时证据。

## 4. 尚未完成的外部事项

- [ ] **A01 / BLOCKED_APPROVAL：** 业务负责人批准真实 API 契约基线。六份示例候选及 `approved:false` 已就绪，不能代替业务批准；未创建/覆盖 `contracts/baseline`。
- [ ] **E01 / BLOCKED_EXTERNAL：** 当前工作区提交后执行远程 GitHub Actions。已有 workflow，不等于本候选已在远程通过；本轮没有执行推送。
- [ ] **E03 / BLOCKED_EXTERNAL：** 在目标 IdP、反向代理、Cookie 域/路径、Redis 与共享 Data Protection 密钥环境验证跨实例登录/退出/绝对过期及删除一致性。

这些事项不能通过重复本地测试关闭，也不因它们未完成就自动进入代码修复循环。

## 5. 待优化和明确未实施的功能

以下均为 **DEFERRED**，按实际产品需要安排，不与 R06/R07/V01 混为当前缺陷：

- [ ] **D01：替代 UI 扩展。** Knife4j、Scalar 旧框架，以及跨 UI Token 使用策略；现有 Swagger UI 插件不能直接复用到 Scalar。
- [ ] **D02：聚合高级能力。** JSON 合并、Schema/operationId 冲突处理、servers/refs 重写、动态服务发现、Ocelot 和 OpenAPI 3.1。首期独立入口符合原设计的分阶段安排。
- [ ] **D03：缓存恢复性能。** 简单文档的序列化快照恢复可能更慢、分配更多；先用目标应用测量再决定对象图复制或其他机制，保持请求间隔离。
- [ ] **D04：大整数 SDK 策略。** 为 UInt64/decimal 明确字符串契约或定制类型/序列化器，并做往返验证；修复数值预检不等于修复 NSwag/TypeScript 类型限制。
- [ ] **D05：Word/PDF 导出。** 原设计已排除首批；当前实际交付只有 JSON/YAML/Markdown/HTML。不能将历史 export.js 当作已实现的 Word/PDF 服务。
- [ ] **D06：用户/租户动态文档。** 需要单独设计身份隔离、缓存键和动态凭据；当前静态文档/服务级共享缓存不承诺这种能力。
- [ ] **O07：完整 CSP。** 将 inline 初始化移到外部脚本，或提供可验证的 nonce/hash 接入；当前仅完成无需 unsafe-eval 的模式。
- [ ] **O08：长期保存可重复的可选包消费检查。** Scalar/Aggregation 本地 nupkg 消费者证据已存在，但当前 optional-modules workflow 只有测试、打包、审计；可把独立包消费者固化到 eng/tests 和 CI，持续检查包资产与运行依赖。
- [ ] **O09：离线阅读深度。** 按需增加 `$ref` 参数/响应展开、模型属性检索与跳转。当前本地搜索主要匹配接口文章，不是完整 Schema 搜索引擎。
- [ ] **O10：异步构建依赖。** 只有确有异步 Provider/Validator 文档依赖需求时，再设计与上游异步生成管线一致的接口；当前同步释放限制是已说明的边界。

## 6. 验证证据与适用范围

开始复核时，以 SHA256 比较 上一候选清单（`artifacts/followup-closure/candidate-manifest.json`） 中全部 544 个源文件及其记录的测试、包、报告，共 584 个文件：无缺失、无哈希变化。结果见 身份检查（`artifacts/reaudit-20261202/evidence-identity.json`）。据 GOAL_RULES 复用未变范围证据，标记为 **REUSED_UNCHANGED_SCOPE**，没有为了本次审查重跑全量构建、测试或性能矩阵。

| 证据 | 复用结果 | 本次不能从中推导的结论 |
| --- | --- | --- |
| 核心 net6/net10 | 148/148、150/150 | 不覆盖所有未来宿主配置 |
| FV11 net6/net10、FV12 net10 | 62/62、63/63、63/63 | 不代表动态/业务规则可静态投影 |
| Scalar | 11/11 | 不含 V01 的浏览器成功业务请求 |
| Aggregation | 58/58 | 不含 R06 的进程存活边界；本次新证据已确认问题 |
| JavaScript / 固定契约用例 | 37/37、7/7 | 不代表真实业务基线已批准 |
| Python 数值预检 | 2/2 | 不含 R07 的等价文本表示 |
| 独立缓存探针 | 4/4 | 非生产容量/性能批准 |
| 五目标构建、打包、包消费者、SDK HTTP、浏览器 | 详见当前索引和候选清单，原记录有效 | 不代替远程 CI 与目标生产部署 |
| 同日 NuGet/npm 审计记录 | 原记录 High/Critical=0 / Scalar 已知漏洞=0 | 本轮没有重新获取漏洞库，也不覆盖应用逻辑漏洞 |

本轮新增证据：R06 隔离子进程的栈溢出输出、R07 三种等价数值的真实 CLI 结果、V01 浏览器脚本覆盖检查。审查后的文档修改不改变生产/测试逻辑；旧候选清单保留历史状态，不将其 `openActionable:0` 当作当前结论。

## 7. 本轮状态与建议顺序

- Round：1，独立复审；未进入 Fix 循环。
- `OPEN_ACTIONABLE=3`：R06、R07 两项缺陷，以及 V01 一项验收缺口。
- `IMPLEMENTATION_STATUS=NEEDS_FIX`：主要功能已实现，聚合解析与数值工具需修正。
- `TEST_STATUS=GAPS_CONFIRMED`：既有测试证据复用有效，新定向检查暴露遗漏。
- `RELEASE_STATUS=BLOCKED`：R06 为当前安全阻塞项，同时 A01/E01/E03 外部门禁仍待完成。
- 建议顺序：R06 解析防护 → R07 数值语义 → V01 Scalar 正向验收 → 外部门禁；DEFERRED 项按业务优先级另排。
- No Progress Guard：本轮已有可定位的新问题和证据，审查交付后停止；不会因为外部状态非 PASS 自动扩展修复范围。
