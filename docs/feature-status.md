# 当前功能状态与 TODO

更新：2026-12-12（Asia/Shanghai）。本索引对应截至 `8d5cdd6` 的代码与验证工具。对照 [功能设计](feature-expansion-proposal.md)、[F07 方案](fluentvalidation-proposal.md) 和 [修复前审查](implementation-review-2026-12-02.md)。

此前已修复 R01–R07，完成 V01、O07–O09。12 月 3 日按以下顺序实施 **O10 → D05 → D03 → D04 → D02 → D06**：异步准备/发布、PDF/Word、可选对象图缓存恢复、独立字符串数值 SDK、显式网关合并、可信租户与权限隔离。见 [阶段验收记录](followup-status-2026-12-03.md) 和 [实施计划](superpowers/plans/2026-12-03-followup-features.md)。O07 CSP 的固定矩阵与 Scalar 样式例外仍见 [原记录](csp-status-2026-12-02.md)。真实契约基线批准、远程 CI 与生产环境接入仍须单独验收。

勾选表示该项在注明的范围内已有实现和验证记录。各阶段报告中的 HEAD、未提交工作区、测试数字和待办均指报告日期的候选，不代表当前提交已重跑全部检查或已发布。`artifacts/`、`TestResults/` 是本地证据目录，未随 Git 分发。

12 月 3 日的 [兼容、配置发布与 number SDK](continuation-status-2026-12-03.md) 的 Scalar net6、可信宿主动态配置、原 number 协议精确 SDK 及独立复核保持 4/4。[SDK 路径参数与浏览器扩展](sdk-extension-status-2026-12-04.md) 的 787 项证据保留历史身份。随后完成离线组合模型展示和 SDK 带点路径，见 [阶段记录](readable-composition-sdk-dot-status-2026-12-04.md)。

12 月 12 日的 [XML 扩展与完整验证](xml-extensions-status-2026-12-12.md) 接续 [直接可空实参替换](xml-nullable-substitution-status-2026-12-05.md)。此前 [显式接口属性与索引器记录](xml-explicit-indexer-status-2026-12-05.md)、[可空签名记录](xml-nullability-status-2026-12-05.md)、[接口多重绑定及索引器记录](xml-interface-bindings-status-2026-12-05.md)、[选择器记录](xml-selectors-status-2026-12-04.md)、[多重绑定记录](xml-multiple-bindings-status-2026-12-04.md)、[所属类型记录](xml-owner-generics-status-2026-12-04.md)、[补充节记录](xml-additional-sections-status-2026-12-04.md) 和 [原 XML 记录](xml-nested-inheritdoc-status-2026-12-04.md) 保留历史候选身份。

## 逐功能 TODO

| 状态 | 编号 | 已完成范围 | 边界 / 对应材料 |
| --- | --- | --- | --- |
| [x] | 基础 | 独立文档登录、POST 防伪/退出撤销、应用隔离、路由保护、同步/异步缓存和五目标包 | netstandard 为库目标；3.1/5/6/10 的历史消费者证据保留；12 月 3 日完成核心五目标构建与最新 net10 包消费 |
| [x] | F01 | 安全方案映射、Policy/scopes、AND/OR、匿名覆盖与手工声明保留 | 文档描述不代替宿主真实授权；复杂策略使用显式选择器 |
| [x] | F02 | 请求/响应单示例和多示例、DI Provider、操作覆盖、非 JSON 媒体类型 | 本轮修复根路径、多模型显式参数选择；Minimal API 实际 ApiExplorer 集成已覆盖 |
| [x] | F03 | 枚举名称、描述、别名和精确数值扩展，缓存/导出保真 | UInt64 与 SDK 精度是不同能力，见 O04 |
| [x] | F04 | net6/net10 Minimal API、MVC 混合、分组、版本路由、上传、TypedResults | 不向旧框架承诺未提供的端点 API |
| [x] | F05 | Bearer/API Key/OAuth2，多方案 Token 管理、Session/Local、文档隔离和单方案退出 | Swagger UI 插件；没有宣称可直接用于 Scalar |
| [x] | F06 | 多 XML 聚合、泛型和可空签名、默认接口分派、继承诊断、选择器与命名空间 | 可选 XPath 1.0 节点集和严格匹配，沿用展开预算；见 [接入说明](document-delivery.md) |
| [x] | F07 | 独立 FV11/12 适配、规则选择/投影、请求副本隔离、DI/缓存、示例/导出/SDK 工具链 | 本轮修复数值精度和未选验证器构造；生成 SDK 已实际调用 API |
| [x] | F08 | JSON/YAML/Markdown/静态 HTML 导出；独立 CLI 增加真正 PDF / DOCX，异步准备与释放 | HTML 只读；PDF 固定 Chromium，DOCX 已用原生 Word 验证；见 [打印说明](print-export.md) |
| [x] | F09 | 固定 lint/差异工具、正反样本、CI 门禁与报告 | 工具完成；真实兼容结论仍为 `NOT_RUN_NO_BASELINE`，见 A01 |
| [x] | F10 | C#/TypeScript 客户端生成、命名冲突诊断、multipart 模板、编译和实际 HTTP 消费者；等价数值写法预检 | R07 已关闭；保留完整契约，第三方生成类型限制仍按 D04 单独处理 |
| [x] | F11 | 独立 net6/net10 Scalar、本地固定资产、PathBase/自定义路由、页面/资产授权、登录/退出及成功业务调试 | 两目标已验证 401→200→401 及 nonce/hash CSP；Knife4j 和其他旧框架仍为后续选择，见 [接入说明](scalar.md) |
| [x] | F12 | 显式宿主 Scheme/Policy、UI Challenge/文档 401/策略 403、共享票据存储参考实现 | 两实例退出/绝对过期已验证；真实 IdP/Redis 环境单独验收，见 [授权说明](enterprise-authorization.md) |
| [x] | F13 | 独立 net10 聚合包、固定白名单或可信宿主配置发布；可选 OpenAPI3 JSON 命名空间合并与独立租户入口 | R06 防护不变；见 [合并](aggregation-merge.md)、[租户](tenant-documents.md)、[配置目录](aggregation-catalog.md)，Ocelot/OAS3.1 仍单列 |

## 缺陷闭环 TODO

- [x] **R01 / CLOSED：FV 浮点边界被舍入。** 使用 roundtrip 表示并验证可回转。无法保持数值时发出 `NUMERIC_PRECISION` 并跳过完整规则，不输出已失真的范围；可由宿主提升为错误。覆盖相邻 double、下溢、无穷值和不可表达边界。
- [x] **R02 / CLOSED：未选 Validator 构造函数被执行。** 具体类型注册优先；接口回退仅选择可辨识且与目标一致的最终注册。不可安全选择时先诊断失败，不枚举构造全部验证器。保留容器生命周期。
- [x] **R03 / CLOSED：根路径示例未投影。** 空 RelativePath 规范化为 `/`，空白/未知路径仍保守跳过；MVC 和 Minimal 根端点均有集成回归。
- [x] **R04 / CLOSED：多模型 Provider 显式参数选择失败。** 先解析指定参数，再决定 Provider 模型。针对 .NET 6 Minimal ApiExplorer 的类型名参数补充方法参数名匹配，保留多体参数歧义诊断。
- [x] **R05 / CLOSED：Scalar 本地 URL 校验遗漏控制字符。** TAB/CR/LF 会被浏览器归一化，从而把 `/\t/host/...` 转为外部 URL。入口现在拒绝控制字符/空白。新增三例修复前均失败，修复后 Scalar 全套 11/11；独立复核已确认关闭。
- [x] **R06 / CLOSED：聚合解析前置防护。** 事件流在递归 DOM 前限制深度 64、展开节点 100000，拒绝循环/无效别名与多文档；合法有限别名保留。Aggregation 69/69、5 个独立子进程探针通过；深度 16384 的 JSON/YAML 返回 InvalidDocument，进程正常退出。
- [x] **R07 / CLOSED：数值预检语义一致。** int 和有限整数 Decimal 统一检查安全整数和 Int64 范围，独立报告 binary64 舍入，拒绝非有限数。原 13 项测试之外，新增输入同路径、硬链接、符号链接和写入失败保护，17 项均通过。见 [预检工具](../eng/sdk/check-numeric-boundaries.py) 和 [回归测试](../eng/sdk/test_numeric_boundaries.py)。
- [x] **V01 / CLOSED：Scalar 成功调试。** 原生授权字段验证 401→200→401、实际 Bearer 头及请求/响应正文一致；/gateway PathBase 下页面、脚本、文档与业务请求均正确。清除业务 Token 不撤销文档 Cookie，文档退出后资源重新受限。

R01/R02 细节见 [FV 修复证据](fluentvalidation-fixes-2026-12-02.md)。R03/R04 用例在 `ExamplesTests.cs` 与 `ExamplesRootIntegrationTests.cs`；R05 在 `ScalarTests.cs`。R05 的控制地址只用于本地参数校验，不曾发起到该域的请求。

## 优化和验收补充 TODO

- [x] **O01 / CLOSED：单一当前索引。** 本文件统一功能、缺陷、验证和剩余事项；README、设计提案和审查记录链接至此，不覆盖历史证据。
- [x] **O02 / CLOSED（测量与使用策略）：代表性缓存探针。** 50/500/2000 接口及昂贵过滤器四组测量已完成。简单文档的快照恢复耗时/分配可能更高；昂贵过滤器组直接生成 845.39ms、恢复 91.93ms（20 次总量）。不改变隔离副本语义，也不声称已消除恢复分配。详见 [完整数据及条件](followup-optimizations.md#缓存启用依据o02)。
- [x] **O03 / CLOSED：离线可读性。** 有效参数表、请求体/响应、模型索引与链接、示例展开、HTML 本地搜索；Markdown 表格转义；断网浏览器和 390px 长模型名布局通过。
- [x] **O04 / CLOSED（R07）：SDK 数值诊断完整性。** 等价整数/小数/指数形式均按数值语义报告；保留 JSON Pointer、源 SHA256 和可选门禁。第三方 UInt64/number 类型及序列化限制仍独立存在。
- [x] **O05 / CLOSED（无需 unsafe-eval 模式）：预注册 UI 回调。** 可通过注册表引用函数/插件，避免字符串求值；拒绝遗留字符串配置。4 个 Node 用例与真实 CSP 浏览器回归通过。现已与 O07 的 nonce/hash 模式集成。
- [x] **O06 / CLOSED（生命周期说明）：同步 Provider 约束。** 接口 XML 和使用文档明确 scoped 依赖需可同步释放；示例生成使用确定性数据。未增加无法接入同步 Swagger 管线的伪异步支持。
- [x] **O07 / CLOSED（固定兼容矩阵）：CSP 接入。** 显式 Nonce / Hash、每响应随机 nonce、可信样式 hash、外部初始化、安全配置载体、宿主策略和 no-store；覆盖登录/退出、Swagger、OAuth 弹窗与 Scalar。独立复核发现的旧 MVC 资源别名授权遗漏已修复。正常流程及三类拦截负例在固定 Chromium 两模式通过；Scalar style 例外和额外 Edge 诊断见 [详细记录](csp-status-2026-12-02.md)。
- [x] **O08 / CLOSED：可选包消费检查固化。** 正式 consumer 只引用本地 nupkg，隔离缓存/source mapping，比对包、缓存和实际加载 DLL；当前 net6 为 4 项检查（3 HTTP、2 程序集），net10 为 11 项（9 HTTP、3 程序集）。历史哈希篡改负例保留；CI 已接入，远端运行归 E01。
- [x] **O09 / CLOSED：离线引用与模型检索。** HTML/Markdown 本地参数/请求体/响应引用解析；循环/缺失/外部引用保留文本；模型属性表、独立搜索和正确编码的模型链接，断网浏览器验证通过。
- [x] **DOC-COMPOSITION-01 / CLOSED（只读展示）：组合模型可读性。** HTML/Markdown 展示 allOf/oneOf/anyOf 分支、本地模型链接及直接属性；必填只反映所在分支，设置展开上限并保留原始定义。断网 Chromium 与 Word/PDF 生成范围见 [本轮记录](readable-composition-sdk-dot-status-2026-12-04.md)。
- [x] **XML-NESTED-01 / CLOSED（限定节）：XML 注释中的嵌套继承。** 支持 `summary`、`param`、`returns` 直接子节点的空继承标记，保留本地文字并按位置映射可反射参数；无法匹配、歧义和循环给出诊断。实际 Swagger 集成与两目标 XML 回归已验证，见 [XML 记录](xml-nested-inheritdoc-status-2026-12-04.md)。
- [x] **XML-NESTED-02 / CLOSED（补充节）：** 新增 `remarks`、`value`、`example`、`typeparam` 直接嵌套继承和当前声明中可识别的泛型引用映射；真实类型继承按实际实参处理重排与部分闭合，已识别但无法对应的引用及歧义受控拒绝。方法描述和属性示例均已通过 Swagger 真实生成验证，详见 [补充节记录](xml-additional-sections-status-2026-12-04.md)。
- [x] **F06-OWNER / CLOSED（可反射成员）：** 方法、属性及显式字段引用可根据所属类型实际继承实参映射 `typeparamref`，方法作用域与所属类型作用域分开；闭合或复合绑定、目标遮蔽和无法消歧的多重绑定受控拒绝。无关联成员只按同名匹配，只有单边反射或未识别引用仍保留原文。见 [所属类型记录](xml-owner-generics-status-2026-12-04.md)。
- [x] **F06-OWNER-MULTI / CLOSED（类方法和属性）：** 同一泛型接口有多个构造绑定时，按接口映射、来源定义身份和目标实现确认唯一绑定；属性的全部访问器必须匹配，共用实现或不可确认的情况仍拒绝。抽象类尚无实现时受控诊断，本地覆盖不会被无关来源中断。见 [多重绑定记录](xml-multiple-bindings-status-2026-12-04.md)。
- [x] **F06-OWNER-MULTI-EXT / CLOSED（公开接口 new 文档映射）：** 按来源定义身份、构造签名及方法约束选取唯一绑定；索引器支持编译器参数标识和参数名映射，多份匹配的隐式来源要求显式 `cref`。该匹配不代表运行时分派；历史范围见 [接口记录](xml-interface-bindings-status-2026-12-05.md)，可空比较的最新范围见下项。
- [x] **F06-NULLABLE-BASE / CLOSED（接口 new 多重绑定消歧）：** 比较方法参数、返回值、索引器访问器、方法泛型约束和嵌套可空注解；不能可靠还原的替换或元数据受控拒绝。适用范围与旧目标运行探针见 [本轮记录](xml-nullability-status-2026-12-05.md)。
- [x] **F06-NULLABLE-SUBSTITUTION / CLOSED（直接引用类型参数）：** 多重接口绑定中的 `TLeft?` 实参与声明上的引用类型参数注解可组合比较，覆盖非泛型方法、数组、嵌套泛型、属性和索引器；多个参数按身份分别匹配。该阶段的边界和证据见 [历史记录](xml-nullable-substitution-status-2026-12-05.md)。
- [x] **F06-EXPLICIT-INDEXER / CLOSED（C# 编译器属性标识）：** `inheritdoc` 可以匹配显式接口索引器和普通显式接口属性的编译器标识，支持已验证的重载、泛型限定名、嵌套类型、`global::`、`extern alias` 及参数映射；旧别名受无歧义约束，真实成员的编译器标识优先。具体样本及限制见 [本轮记录](xml-explicit-indexer-status-2026-12-05.md)。
- [x] **F06-SELECTOR-01 / CLOSED（受限选择器）：** 成员级筛选顶层节，支持属性相等条件和并集；节内可筛选直接子元素或读取明确来源节的内容。选择后继续进行参数映射、本地覆盖、循环检测和预算检查；仍是默认模式。见 [历史记录](xml-selectors-status-2026-12-04.md)。
- [x] **F06-NULLABLE-EXT / CLOSED：** 具体引用、数组与嵌套泛型按可空节点树替换；方法约束、输入、输出和条件流契约分别比较。编译器方法标识优先于无歧义的旧别名。见 [扩展记录](xml-extensions-status-2026-12-12.md)。
- [x] **F06-DEPLOYMENT / VERIFIED_BOUNDARY：** 四代 Roslyn、文件与流加载、自包含、单文件与裁剪合计 23 个单元、470 项检查通过。无法取得必要元数据时保守拒绝，见 [部署矩阵](xml-deployment-matrix.md)。
- [x] **F06-INTERFACE-DISPATCH / CLOSED：** 实例方法、属性和索引器按 `MethodImpl` 识别显式默认实现和重新抽象化；最具体的已记录来源优先，菱形歧义要求 `cref`。
- [x] **F06-EXT / CLOSED：** `UseXPathSelectors` 可选 XPath 1.0 节点集、其他节和更深层的继承；隔离来源成员，保持顺序、覆盖、映射、循环检查和预算。
- [x] **F06-NS-LEGACY / CLOSED：** `StrictNamespaceMatching` 按展开名匹配，区分标准和扩展元素；两个新开关默认均关闭。迁移步骤见 [接入说明](document-delivery.md)。
- [x] **XML-BUDGET-02 / CLOSED：继承展开资源防护。** 成员级和嵌套复制共用深度、节点和字符预算，复制前计入参数重命名后的长度，防止重复继承指数级放大。限制也作用于已有成员级继承，兼容边界见 [接入说明](document-delivery.md)。
- [x] **O10 / CLOSED：独立异步准备与发布。** scoped 准备器、不可变字符串快照、应用独立访问器、嵌套/并发/取消/异步释放；普通缓存旁路，导出复用。发布存储有容量、版本顺序、失败保留旧值、过期与首次未就绪语义。见 [异步构建](async-document-building.md)。
- [x] **D05 / CLOSED（固定阅读器）：PDF / Word。** 共享安全阅读树、固定离线 Chromium PDF、真实 OOXML DOCX；目录、表格、模型、示例、中文与大数保真。8 项 CLI 回归及 Word/PDF 52 页视觉检查通过；单文件原子替换。见 [打印导出](print-export.md)。
- [x] **D03 / CLOSED（显式候选）：对象图缓存恢复。** 已知模型安全复制、循环/共享关系保留、未知节点回退 JSON，8 项正确性测试及四组测量。默认仍为 JSON；额外常驻模型与生产收益须宿主评估。见 [缓存说明](cache-restoration.md)。
- [x] **D04 / CLOSED（独立新协议）：精确 SDK 字符串契约。** 明确 JSON Pointer 投影、精确元数据/示例、原输入保护、固定生成器，C#/TS 在 net6/net10 共 168 个真实 HTTP 场景通过。现有 number 协议不自动变更；真实业务采用仍需批准。见 [SDK 方案](sdk-numeric-strings.md)。
- [x] **SDK-NUMBER-02 / CLOSED（原 number 协议）：精确客户端适配。** 显式 schema 映射、内部 string DTO、原始数值 token 双向转换；原服务 OpenAPI 和 HTTP number 不变。读写方向约束与可选 body 已交付，上阶段工具、编解码和真实 HTTP 544 项证据保留。最新支持范围和 C# 生成方法的 body 省略限制见 [接入说明](sdk-number-wire.md)。
- [x] **SDK-PATH-03 / CLOSED：路径参数扩展。** 整段模板、声明覆盖规则、静态路径优先、歧义与非法值拒绝；工具、两语言 runtime 及 net6/net10 真实 HTTP 验证通过。原阶段记录见 [SDK 扩展记录](sdk-extension-status-2026-12-04.md)，最新值范围见下项。
- [x] **SDK-DOT-05 / CLOSED：单段参数支持英文句点。** 投影器和 C#/TypeScript 路由器统一接受非空 `[A-Za-z0-9._~-]+`，拒绝整个值为 `.`/`..` 的可观察点段；重叠模板检查与静态路径优先同步验证。Unicode/编码路径仍不支持，值域扩大可能使原模板变为歧义；见 [本轮记录](readable-composition-sdk-dot-status-2026-12-04.md)。
- [x] **SDK-BROWSER-04 / CLOSED（固定 Chromium）：浏览器精确 SDK。** 同一生成客户端与 adapter 编译 ES2022 模块，以原生 Fetch 调用 net6/net10；36+36 项实际 HTTP 检查、精度/取消/发送前拒绝/响应预算通过，页面异常和外部请求均为零。workflow 已接入，远程执行仍归 E01；见 [本轮记录](sdk-extension-status-2026-12-04.md)。
- [x] **AGG-DISCOVERY-03 / CLOSED（可信宿主）：动态配置目录。** 完整配置原子替换、版本冲突、旧版本取消和缓存隔离；32 服务、16 在途上限；聚合全套 113 项及独立 nupkg HTTP 消费通过，见 [配置目录](aggregation-catalog.md)。
- [x] **D02 / CLOSED（固定 JSON 合并）：显式命名空间与网关映射。** 重写标准引用、组件、安全要求、tags、operationId、links 和 discriminator；保留数值和业务示例，冲突/未知引用拒绝，全部成功后返回。见 [合并说明](aggregation-merge.md)。
- [x] **D06 / CLOSED（宿主协议）：租户与权限隔离。** 可信解析器、独立异步源 scope、五维缓存键、条目/字节/并发预算、TTL/撤销/失败隔离；真实 Kestrel 双租户、不同 schema、降权与暖缓存授权回归。见 [租户说明](tenant-documents.md)。
- [x] **A02 / CLOSED：FV SDK 真实请求验收。** C# net6、C# net10、TypeScript 三个生成客户端实际调用创建、更新、失败验证和文件上传。HTTP 使用业务 Bearer；反射检查继续验证请求/响应隔离。
- [x] **E02 / CLOSED：.NET 5 运行证据。** 官方 5.0.17 runtime 隔离安装在任务 artifacts；核心包和 FV11 适配包消费者实际运行通过，无机器全局运行时修改。

## 尚未完成 / 外部 TODO

- [ ] **A01 / BLOCKED_APPROVAL：真实 API 契约基线批准。** 当前示例生成的六份 JSON/YAML 及阅读文件位于 `artifacts/followup-closure/openapi`，lint 六份通过；候选哈希和 `approved:false` 记录于 `baseline-candidate.json`。这只是可评审的示例候选，不能代替业务 API 所有者的基线确认。未创建或覆盖 `contracts/baseline`。
- [ ] **E01 / BLOCKED_EXTERNAL：当前工作区的远程 CI。** 已接入 FV SDK HTTP/浏览器/数值预检与 Scalar/Aggregation 测试、打包、审计作业；尚未推送和执行 GitHub Actions，不将本地 PASS 当作远程证据。
- [ ] **E03 / BLOCKED_EXTERNAL（部署验收）：真实 SSO 和共享缓存环境。** 需在目标 IdP、反向代理、Cookie 域/路径、共享 Data Protection 密钥与 Redis 集群上验证接入和删除一致性。本地测试只证明宿主模式和存储契约，不证明未连接的生产设施。

## 保留的功能边界和后续选择

- [ ] **D01-EXT / DEFERRED：Knife4j、Scalar net5/netcoreapp3.1 及 Token 插件复用。** net6/net10 已完成；原生 API 授权与文档 Cookie 分离，现有 Swagger UI 插件不自动迁移。建议先定义各 UI 的鉴权适配层和可支持的依赖版本，再逐目标验证登录、登出、Token 注入及路径前缀，避免隐式改变 Cookie 安全边界。
- [ ] **D02-EXT / DEFERRED：Ocelot/Consul 专用发现适配、OpenAPI 3.1 和合并时格式转换。** OpenAPI3.0 JSON 合并及宿主配置发布协议已交付；模型升级与转换需要单独兼容范围，不静默升级依赖。建议为发现源增加显式启用的适配器并复用地址校验；先列出 3.1 与格式转换的语义支持表，无法无损表示时明确报错，再补跨服务引用和格式回归。
- [ ] **D03-PROD / BLOCKED_EXTERNAL：真实业务文档的生产性能评估。** 对象图候选已可用，但本轮合成探针不能批准目标系统的常驻内存、延迟或容量阈值。
- [ ] **D04-ADOPT / BLOCKED_APPROVAL：真实接口采用新的字符串 wire 协议。** 需业务所有者选择字段/版本并同步服务端实现；独立 number-wire 客户端已交付，不依赖字符串协议采用决策。
- [ ] **SDK-EXT / DEFERRED：更广的 SDK schema、编码路径和浏览器矩阵。** 普通整段路径参数与固定 Chromium 已完成；composition/OAS3.1、Unicode/编码参数及 Firefox/Safari 需要单独扩展契约与测试矩阵。建议先定义 schema 组合、路径编码和不支持情形的生成契约，再分别增加 C#/TypeScript HTTP 及真实浏览器兼容测试，避免静默生成不完整客户端。
- **ACCEPTED_LIMITATION：** FV 是静态请求投影，不运行业务验证/谓词/条件工厂；宿主负责实际校验。Examples/FV 同步过滤器要求可同步释放的依赖。
- **ACCEPTED_LIMITATION：** 独立聚合支持 UTF-8 Swagger2/OpenAPI3.0 JSON/YAML；前置结构预算与有界同步解析保持。合并仅限 OpenAPI3.0 JSON，跨服务引用只重写本次白名单已有文档，不额外加载引用。扩展内引用、顶层 path refs、Reference siblings 和安全地址相对映射需上游显式规范化。
- **ACCEPTED_LIMITATION：** 离线 HTML 只读；Provider 导出不运行 HTTP PreSerializeFilters，目录输出不承诺事务性。Swagger2 保持现有支持范围；XML 限定语法及不可配置的展开预算见 [接入说明](document-delivery.md)。

以上 DEFERRED 项没有被记为本轮 OPEN_ACTIONABLE，不因外部门禁未完成而自动追加修复循环。

## 本次定向验证

`8d5cdd6`：执行 `python -m unittest discover -s eng/sdk -p test_numeric_boundaries.py`，17/17 通过。针对 FluentValidation 导出的 `openapi-v1.json`，预检报告列出 15 条数值风险（`REVIEW_REQUIRED`），原文档与报告中的 SHA256 一致。该状态提示检查数值表示，不会自动改写契约。工作流 YAML 和 PowerShell 脚本已通过本地语法检查，远程执行仍待 E01。

## 历史候选验证证据

12 月 12 日 XML 候选的核心 net6/net10 完整套件通过 727 / 729 项；解决方案 8 份 TRX 共 1814 项通过，未跳过。核心库五目标 Release 重建通过。真实编译器和部署矩阵另有 23 个单元、470 项检查，见 [XML 阶段记录](xml-extensions-status-2026-12-12.md) 和 [兼容边界](xml-deployment-matrix.md)。

离线导出测试在之前候选的 net6/net10 各通过 33 项，断网 Chromium、DOCX 阅读树和 PDF 文件生成也已验证。SDK 完整矩阵（`artifacts/sdk-dotted-path-20261204/final/verification.json`） 合计 905 项通过：工具 39、C# codec 两目标各 133、TypeScript codec 134、两目标 C# HTTP 各 91、TypeScript HTTP 各 92、Chromium HTTP 各 50。这些数字来自对应阶段的记录，本次未重跑该矩阵。PDF 当时只检查生成及文件封套，未声称检查文字或视觉呈现，详见 [阶段记录](readable-composition-sdk-dot-status-2026-12-04.md)。

上一阶段 独立审查（`artifacts/sdk-extension-20261204/review.md`） 和 候选清单（`artifacts/sdk-extension-20261204/candidate-manifest.json`） 只对应当时源码；其后的离线渲染器和 SDK 路由器变更见上方阶段记录。

前一候选证据位于 `artifacts/continuation-20261203`，逐项范围见 [续建记录](continuation-status-2026-12-03.md)。Scalar 单元 27+27、两目标实际浏览器与 nonce/hash 四组 CSP、聚合 113 项、隔离包消费者 4+11 项按当时未变源码范围复用；number SDK 原 544 项由后续矩阵替代。前一候选独立复核（`artifacts/continuation-20261203/independent-review.md`） 与 候选清单（`artifacts/continuation-20261203/candidate-manifest.json`） 保留历史身份。

上轮源码与证据身份保留于 历史 candidate-manifest.json（`artifacts/followup-20261203/candidate-manifest.json`），核心/FV/缓存/打印/字符串 SDK 按未变相关范围复用，详见 `reused-scopes.json`。后续 Scalar/CSP 验证另有浏览器记录；原 O07 的 历史清单（`artifacts/csp-20261202/candidate-manifest.json`） 只保留当时结论。

### 上一阶段证据（R06/R07/V01/O08/O09）

以下保留上一阶段结果，目录为 `artifacts/optimization-20261202`，哈希清单为 历史 candidate-manifest.json（`artifacts/optimization-20261202/candidate-manifest.json`）。旧 candidate-manifest（`artifacts/followup-closure/candidate-manifest.json`） 与 复审清单（`artifacts/reaudit-20261202/review-manifest.json`） 同样保留历史候选；这些不是 O07 新包的身份。

| 本轮检查 | 结果 | 证据（相对本轮目录） |
| --- | --- | --- |
| 核心非性能 net6 / net10 | 本轮复核补修前 150/150、152/152；非 Export 范围复用 | `core/core-final_net6.0_20261202172532.trx`、`core/core-final_net10.0_20261202172531.trx` |
| Export 定向 net6 / net10 | 各 28/28；新增用例先 RED | `core/pointer-final-net6.trx`、`core/pointer-final-net10.trx` |
| Aggregation | 定向 18/18，全项目 69/69 | `aggregation/targeted.trx`、`aggregation/full.trx` |
| 解析独立子进程 | 5/5，异常输入受控拒绝 | `parser-probe/result.json` 和各模式 stdout/stderr |
| 数值预检 | 13/13，含 CLI 行为 | `numeric/result.json`、`numeric/green-unittest.log` |
| 核心五目标及可选包 | 三包打包 PASS，版本未改；补修后核心重新打包 | `sealed-feed/`，最终身份固定在清单 |
| 独立 nupkg 消费者 | 最终候选 5/5 HTTP、3/3 程序集身份；此前篡改负例拒绝 | `package-consumer-sealed/`、`package-consumer/summary.json` |
| 样例两目标构建 | net6/net10 PASS；既有 NETSDK1138 提示保留 | `sample-sealed-build.log` |
| Scalar / CSP 回调 / 离线浏览器 | 401→200→401、PathBase、模型搜索跳转、390px；页面错误和外部请求均为 0 | `browser-sealed/result.json`、`scalar-api.json`、截图 |
| 真实 FV 文档导出 | JSON/YAML/Markdown/HTML | `openapi-sealed/`、`export-sealed.log` |

证据复用按相关源范围判定：FV11 的 62/63、FV12 的 63 项投影/DI 回归，Scalar 11 项参数与路由测试，既有 JS 37 项及契约工具 7 项、缓存探针 4 项的相关逻辑与测试未改。旧 SDK HTTP、旧框架消费者和同日依赖审计保留原候选身份及历史边界；本轮不把它们冒充新包的完整远程发布验收。离线渲染器已变，由本轮核心 Export、真实样例导出与浏览器证据替代；未变缓存性能不重复测量。

## 当前闭环状态

- 上轮 O10、D05、D03、D04、D02、D06 的 8/8 记录保持历史完成，见 [上轮记录](followup-status-2026-12-03.md)。
- 前一阶段 UI-COMPAT-01、AGG-DISCOVERY-03、SDK-NUMBER-02、REVIEW-02 保持 4/4；CT01、NS01–NS06 不重新打开。
- 上一阶段 SDK-PATH-03、SDK-BROWSER-04、REVIEW-03 的 3/3 记录保留历史身份。DOC-COMPOSITION-01、SDK-DOT-05 和 XML-NESTED-01、XML-NESTED-02、XML-BUDGET-02、F06-OWNER、F06-OWNER-MULTI、F06-OWNER-MULTI-EXT、F06-SELECTOR-01、F06-NULLABLE-BASE、F06-NULLABLE-SUBSTITUTION、F06-EXPLICIT-INDEXER 及 12 月 12 日的 XML 扩展 6/6 已按上述范围实现和验证；剩余外部门禁和批准不触发自动修复。
- TEST_STATUS：PASS_SCOPED；本地结果不代替远程 CI 或部署验收。PERFORMANCE_EVIDENCE 沿用已验证范围，不批准生产阈值。
- EXTERNAL_GATE_STATUS：A01、D04-ADOPT、E01、E03、D03-PROD 共 0/5；RELEASE_STATUS：BLOCKED_EXTERNAL_AND_APPROVAL。
- 剩余兼容选择与产品边界按上述 DEFERRED / ACCEPTED_LIMITATION 分类，不自动扩大修复循环。
