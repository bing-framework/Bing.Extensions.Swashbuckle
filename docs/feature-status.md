# 当前功能状态与 TODO

### 第十阶段 · 发布验收

以下记录按提交区分候选验收与正式发布。后续章节保留各阶段执行时的状态。

- [x] 10.1 清点已跟踪和未跟踪的交付文件，按相对路径、状态和 SHA-256 建立本地清单。新增文件必须一并进入未来候选提交。
- [x] 10.2 [干净源码复现](clean-checkout.md)于 2026-12-27 在 Windows 仓库外副本通过。修正 PowerShell 切换目录后导出和 SDK 相对路径偏移。空缓存还原、Release 构建、解决方案 2,051 项（含浏览器，零跳过）、打包 9 项、SDK 24 项及 HTTP 46 项、MSBuild 9 项、原生 OpenAPI 12 项均通过。

- [x] 10.3 完成 [1.5.4 至 1.6.0 的变更记录](../CHANGELOG.md)、[1.6.0 兼容矩阵与发布说明](release-notes-1.6.0.md)及[升级、验收和回滚清单](upgrade-guide.md#从-154-升级的检查清单)。10.2 的源码包未包含本轮文档更新。
- [x] 10.4 候选提交 `27a9332` 的四项远程 CI 均通过，见[主构建与打包](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/52491997399)、[可选模块](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/52491997623)、[FluentValidation](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/52491997465) 和 [SDK](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/52491997494)。
- [x] 10.5 生成正式候选包及校验清单。UI-15～18 更新后覆盖 7 个主包和 5 个符号包，独立缓存消费验证通过。远程结果单独按 10.4 跟踪。
- [x] 10.6 已复核候选包与 [Dependabot #5](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/security/dependabot/5) 的关系。默认分支 `master` 在 `5885940` 使用 jQuery 3.3.1，位于 [CVE-2019-11358](https://github.com/advisories/GHSA-6c3j-c64m-qhgq) 的受影响范围。候选 `27a9332` 七个框架的核心程序集均嵌入 3.7.1。旧文件名仅为兼容别名，六个可运行框架的消费测试均验证了返回版本。候选包不受此条告警影响。
- [x] 1.6.0 已采用无预发布后缀的版本号，安装示例和七个包的版本保持一致。[RC 说明](release-notes-1.6.0-rc.1.md)保留用于历史核对。
- [x] `master` 快进至 `59377be` 后，Dependabot #5 已标记为修复。`v1.6.0` 标签指向同一提交，[标签可选模块测试](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/52527760488)在 .NET 5 的 Nonce 场景失败。
- [ ] [1.6.1 修复候选](release-notes-1.6.1.md)须按新提交验收。合并、打标签与 NuGet 发布仍需单独授权。历史契约基线保持未批准。

### 第九阶段 TODO

- [x] 09.1–09.5 [整体功能收尾验收](phase-09-acceptance.md)已完成。2026-12-27 本地复核 F01–F13、公开入口、示例、多框架回归和五包独立消费。修正两处测试问题，补充 [TypeScript 错误处理迁移](upgrade-guide.md#重新生成客户端后的错误处理)。
- [ ] 部署验收和业务决策见[剩余事项](phase-09-acceptance.md#剩余事项)。下文各阶段的数字对应各自的验收时间。

### 第八阶段 TODO

- [x] 08.1 [OpenAPI 3.1 SDK 的 allOf 单继承](sdk-generation.md#allof-单继承)。公共字段、两种子类字段写法、多级继承与自引用通过验证。C# net6.0 和 net10.0 编译通过，C# net10.0 与 TypeScript 均通过通知模型 HTTP 回环。
- [x] 08.2 [按判别字段反序列化 oneOf 响应](sdk-generation.md#oneof-与-allof-多态响应)。C# 和 TypeScript 客户端根据 `Kind` 创建 `EmailNotice` 或 `SmsNotice`，拒绝缺失或未知的标签。已通过 ApiGroup 实际接口与 [3.1 通知样本](../tests/sdk/openapi-Dispatch31.json) 的 HTTP 验证。
- [x] 08.3 [多态数组、分页和嵌套对象](sdk-generation.md#多态数组分页和嵌套对象)。两种客户端均通过混合列表、递归嵌套属性、空数组、可空字段和无效标签的 HTTP 测试。已补齐 [MSBuild 接入文件清单](msbuild.md#工具和失败行为)，在仓库外生成并编译两种客户端。
- [x] 08.4 [多态请求序列化](sdk-generation.md#多态请求序列化)。C# 和 TypeScript 子类按映射填写标签，发送前检查冲突。通过单条、数组、嵌套分页和共享请求体测试。生成器 20 项、原生契约与离线交付 5 项、HTTP 5 项、MSBuild 9 项通过。两份 NSwag 配置均可独立重放。
- [x] 08.5 [统一 SDK 错误响应](sdk-generation.md#http-错误响应)。C# 与 TypeScript 使用 `ApiException` 保留 HTTP 状态、头和正文，支持业务错误、验证错误、多态子类与解析失败原因。TypeScript 业务错误改从 `error.result` 读取。生成器 21 项、原生契约与离线交付 5 项、HTTP 7 项、MSBuild 9 项及示例客户端 46 项通过。错误样本的两份 NSwag 配置均可独立重放。
- [x] 08.6 [生成失败定位](sdk-generation.md#定位生成失败)已覆盖命令行与 MSBuild。清单记录失败阶段、原因和可定位的文档、操作、Schema。内联响应仅调换 `required` 顺序时通过等价性检查，缺失字段或示例变化仍会报差异。已配置 [原生 OpenAPI 验证产物](native-openapi31.md)独立归档，本地检查通过，远程上传待 CI 验证。

### 第七阶段 TODO

- [x] 第七阶段 [通用 SDK 的 OpenAPI 3.1 支持](sdk-generation.md#openapi-31-支持范围) 已完成 6/6 项。生成器 12 项、MSBuild 8 项、原生契约与离线交付及 SDK HTTP 9 项通过。原有 C# net6.0、net10.0 和 TypeScript 消费端回归通过。历史基线仍未批准，未执行历史兼容性比较。

- [x] 07.1 保留 JSON 正文的标量联合及可空分支，区分整数、字符串和显式 null。
- [x] 07.2 将布尔 Schema `true` 映射为任意 JSON。值位置的 `false` 在生成前报错，保留 `additionalProperties: false`。
- [x] 07.3 生成标量常量和单值枚举，检查判别字段与映射是否一致。
- [x] 07.4 在调用 NSwag 前检查全部选中文档。错误包含文档和位置，失败时保留上次生成的客户端。
- [x] 07.5 通过 [Kestrel 双语言回归](../tests/sdk/native-http.test.cjs) 验证 JSON 值、Card/Cash 分支和必填文件上传。
- [x] 07.6 在现有命令行和 [MSBuild](msbuild.md) 入口开放已验证的 3.1 子集。原生 3.0.4 和 3.1.1 等价样本生成相同客户端，值类型样本的两份 NSwag 配置均可单独复现。

### 第六阶段 TODO

- [x] 第六阶段 [已有 JSON 的离线交付](document-delivery.md#从已有-json-生成离线文档) 通过本地验收。五目标编译通过，核心 785 + 788 项、聚合 203 项、MSBuild 7 项、原生双版本与生成客户端 8 项、打印导出 14 项通过。6 份示例通过断网浏览器验证。历史基线保持未批准。

- [x] 06.1 提供 `SwaggerJsonExport.Render`，同一次解析生成 HTML 和 Markdown。
- [x] 06.2 直接处理 OpenAPI 3.1 JSON，保留原有宿主和旧版 Reader 的兼容边界。
- [x] 06.3 通过 API 和命令行交付单文件或目录，输入解析失败时保留上次输出。
- [x] 06.4 接入 [MSBuild](msbuild.md#从已有-json-构建离线文档)，默认关闭，独立选择 Full 或 Reading。
- [x] 06.5 显示可空类型、布尔 Schema、示例、判别映射和内联表单必填字段。
- [x] 06.6 保留示例数值精度，完整版附录保留原文和扩展字段。
- [x] 06.7 用原生 3.0.4 和 3.1.1 宿主输出验证两种预设和两种格式。
- [x] 06.8 [评估通用 SDK 适配范围](native-openapi31.md#通用-sdk-的-31-适配评估)。原始 NSwag 探测发现多类型联合丢失分支、布尔 Schema 读取失败。第七阶段已按验证范围开放。

### 先前阶段

- [x] 第五阶段 [SDK 必填上传与多态分支](sdk-generation.md#必填上传与多态分支) 已通过本地验证。生成器与 MSBuild 12 项、原生契约与生成客户端 HTTP 6 项通过。原有 net6、net10、TypeScript 消费端通过，修正示例迁移标题导致的 HTTP 500。通用生成器仍不接受 OpenAPI 3.1。

- [x] 第四阶段 [原生 OpenAPI 3.1 验证矩阵](native-openapi31.md) 已完成本地验证。原生 3.0.4 与 3.1.1 均通过 Spectral。3.1 聚合与直接离线渲染通过，核心旧读取器和通用 SDK 仍不接受 3.1。核心和聚合测试共 1748 项通过。

- [x] 第三阶段 [API 生命周期与迁移](document-delivery.md#api-生命周期与迁移) 本地验收通过。五目标编译通过，核心测试 769 + 772 项、契约与导出测试 16 项、MSBuild 集成测试 5 项通过。OpenAPI 3 和 Swagger 2 各 6 份文档通过 Spectral。原生退役策略限当前 .NET 10 目标，历史兼容性仍未比较。

- [x] 第二阶段 [MSBuild 接入](msbuild.md) 本地验收通过。5 项构建集成测试覆盖默认关闭、导出、已有输入、双语言编译和失败传播。示例 6 份文档检查通过，4 份生成客户端，2 份空分组跳过。历史基线未批准，远程 CI 待运行。

更新：2026-12-26（Asia/Shanghai）。本索引包含基于 `54f3b64` 工作区的 OPT-01 至 OPT-12、OPT-28、E03-LOCAL、SDK-EXT、D02-EXT、SDK-EXT-31、D02-EXT-31、D02-EXT-FORMAT、D01-EXT-01 至 D01-EXT-09 和 D01-CSP。对照 [功能设计](feature-expansion-proposal.md)、[F07 方案](fluentvalidation-proposal.md) 和 [修复前审查](implementation-review-2026-12-02.md)。

此前已修复 R01–R07，完成 V01、O07–O09。12 月 3 日按以下顺序实施 **O10 → D05 → D03 → D04 → D02 → D06**：异步准备/发布、PDF/Word、可选对象图缓存恢复、独立字符串数值 SDK、显式网关合并、可信租户与权限隔离。见 [阶段验收记录](followup-status-2026-12-03.md) 和 [实施计划](superpowers/plans/2026-12-03-followup-features.md)。O07 CSP 的固定矩阵与 Scalar 样式例外仍见 [原记录](csp-status-2026-12-02.md)。远程 CI 按提交核对，契约审批和生产接入单列。

勾选表示该项在注明的范围内已有实现和验证记录。各阶段报告中的 HEAD、未提交工作区、测试数字和待办均指报告日期的候选，不代表当前提交已重跑全部检查或已发布。`artifacts/`、`TestResults/` 是本地证据目录，未随 Git 分发。

12 月 3 日的 [兼容、配置发布与 number SDK](continuation-status-2026-12-03.md) 的 Scalar net6、可信宿主动态配置、原 number 协议精确 SDK 及独立复核保持 4/4。[SDK 路径参数与浏览器扩展](sdk-extension-status-2026-12-04.md) 的 787 项证据保留历史身份。随后完成离线组合模型展示和 SDK 带点路径，见 [阶段记录](readable-composition-sdk-dot-status-2026-12-04.md)。

12 月 12 日的 [XML 扩展与完整验证](xml-extensions-status-2026-12-12.md) 接续 [直接可空实参替换](xml-nullable-substitution-status-2026-12-05.md)。此前 [显式接口属性与索引器记录](xml-explicit-indexer-status-2026-12-05.md)、[可空签名记录](xml-nullability-status-2026-12-05.md)、[接口多重绑定及索引器记录](xml-interface-bindings-status-2026-12-05.md)、[选择器记录](xml-selectors-status-2026-12-04.md)、[多重绑定记录](xml-multiple-bindings-status-2026-12-04.md)、[所属类型记录](xml-owner-generics-status-2026-12-04.md)、[补充节记录](xml-additional-sections-status-2026-12-04.md) 和 [原 XML 记录](xml-nested-inheritdoc-status-2026-12-04.md) 保留历史候选身份。

## 2026-12-26 第一阶段可靠性检查

- [x] [在线与离线对照](document-delivery.md#同一候选的在线与离线检查)覆盖 OpenAPI 3、Swagger 2 各 6 份。12 份在线文档通过 Spectral。
- [x] MVC 历史示例的 45 份在线文档通过 Spectral。首次检查的 104 条诊断已消除，保留原规则。修正了操作命名、请求头默认值、示例响应头类型和 Swagger 2 文件集合描述。
- [x] verify.yml 的 contracts 和 mvc-samples 作业已接入检查与报告。工作流 YAML 解析通过。本地核心项目 1536/1536、MVC 7/7、契约及导出 35/35。日志在本地 artifacts/phase1-*.log。
- [ ] 正式历史基线保持未批准。候选 CI 结果见 10.4。

## 2026-12-26 交叉复核

F01–F13 均有实现，既有验收未覆盖全部组合。后续复核修正了 Swagger 2 在线认证声明、上传路径参数、PATCH 文件字段、按版本标记弃用、ApiGroup 操作名。详见[复现、验证和同类库对照](design-cross-check-2026-12-26.md)。本地核心测试 1536/1536、MVC 7/7，正式基线保持未批准。

## 2026-12-26 功能设计收尾验收

本轮范围为 `35da841` 加本地工作区变更。逐项对照[功能设计第 4、5 节](feature-expansion-proposal.md)，下表的勾选只表示相应交付物和检查已完成。正式契约基线保持未批准。

| TODO | 设计项 | 验收结果 |
| --- | --- | --- |
| [x] 01 | F06 注解 | [ApiGroup 示例](document-delivery.md#xmlannotations-与多态响应)覆盖 XML 摘要与 remarks、操作、响应及属性注解，重复读取文档并核对导出。 |
| [x] 02 | F06 多态 | 两种实际响应分别匹配一个分支，未知渠道为 404。验证 allOf 共享字段、Kind 必填非空和显式映射。 |
| [x] 03 | F01 回退策略 | 测试宿主在无授权元数据时用 RequirementsSelector 显式声明 Bearer。未登录、权限不足和授权通过分别得到 401、403 和 200。 |
| [x] 04 | F01 OIDC | 两个策略的显式 scopes 去重，未映射策略不产生 scope，手工声明优先。仅检验文档映射。 |
| [x] 05 | F01 策略叠加 | 仅有编辑角色可通过回退策略，但无法通过同时要求读取的控制器操作。匿名操作可访问。手工 AND/OR 和自定义 401、403 保留。 |
| [x] 06 | F04 上传和版本 | 两个框架都验证无文件、三字节文件与文本、可选 binary 字段。net10 另验 v1、v2 双向隔离。 |
| [x] 07 | F13 网关 | [记录 Ocelot 转换与 MMLib 的区别](aggregation-catalog.md#与-f13-设计建议的差异)，复验可转换路由、拒绝整批及目录端点。 |
| [x] 08 | E01 | 核对下列四条工作流及主工作流 20 个作业，含 mvc-samples。 |
| [x] 09 | 状态口径 | 分开记录实现、验证范围和发布条件，历史数字仍绑定原候选。 |

**本地验证**　核心定向测试 net6 94/94、net10 95/95，覆盖安全、示例、枚举、Minimal API 和导出。聚合 19/19，MVC 示例 7/7，契约工具 8/8。另用临时宿主执行 Demo JSON 导出，用 Ajv 对照两个 HTTP 响应，并拒绝缺失、null 和未知 Kind。这里只检查组合结构，未验证 int32 格式范围。日志与临时检查位于本地 `artifacts/design-*`。可持续回归见 [MVC](../tests/samples/mvc.test.cjs)、[授权](../tests/Bing.Extensions.Swashbuckle.Tests/SecurityMetadataTests.cs) 和 [混合宿主](../tests/Bing.Extensions.Swashbuckle.Tests/MinimalApiTests.cs)。

**接入边界**　AddSwaggerEx 在 net6/net10 注册 AddEndpointsApiExplorer。[net6 示例](../samples/Bing.Samples.MinimalApi_v6/Program.cs) 显式声明 Accepts/Produces 并读取表单，版本路由和 TypedResults 联合响应见 [net10 示例](../samples/Bing.Samples.Api_v10/MinimalDemoEndpoints.cs)。无授权元数据并不代表所有宿主都启用了回退策略，只有采用该策略时才应配置相应选择器。授权由宿主执行。

**远程验证**　E01 在 `35da841` 为 CLOSED。[构建与回归](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/50493113222)、[FluentValidation](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/50493113075)、[数值 SDK](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/50493113210)、[可选模块](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/actions/runs/50493113093) 均成功。F05、F07、F10–F12 等未改动模块沿用该提交及下文历史证据。本地新增改动没有远程结果。

**发布条件**　以下五项门禁按候选区分。已推送提交完成 E01 一项，本地工作区尚无对应 CI。A01、D04-ADOPT 等待业务决定，E03、D03-PROD 等待目标环境。F09 工具用例通过，真实差异比较仍为 `NOT_RUN_NO_BASELINE`。未批准版本、打标签或发布。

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
| [x] | F11 | 独立 [Scalar 六目标](scalar.md) 与 [Knife4j .NET 8/9/10](knife4j.md)，本地资源、最终前缀、PathBase、登录、调试与退出 | Scalar 六个目标均覆盖关闭 CSP、Nonce、Hash 的浏览器测试。Knife4j 4.5.0 覆盖三种 CSP 配置及 OpenAPI 3.1 模型、调试和命名请求示例，具体组合见接入说明 |
| [x] | F12 | 显式宿主 Scheme/Policy、UI Challenge/文档 401/策略 403、共享票据存储参考实现 | 两实例退出/绝对过期已验证；真实 IdP/Redis 环境单独验收，见 [授权说明](enterprise-authorization.md) |
| [x] | F13 | 独立 .NET 8/9/10 聚合包、固定白名单或可信宿主配置发布；可选 OpenAPI3 JSON 命名空间合并与独立租户入口 | 见 [合并](aggregation-merge.md)、[租户](tenant-documents.md)、[配置目录](aggregation-catalog.md)，支持 Consul 健康查询和 Ocelot 固定前缀映射 |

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

- [x] **OPT-01** [XPath 并集](document-delivery.md)中任一相对分支都要求唯一对应节，不受表达式顺序影响。
- [x] **OPT-02** 离线 HTML 中的接口目录可恢复被搜索隐藏的目标；目标可见时保留接口筛选，模型筛选独立。
- [x] **OPT-03** [精确数值 SDK](sdk-number-wire.md)保留无关组合模型，不推断隐藏的方向约束。参与转换的对象见 OPT-08。
- [x] **OPT-04** [租户失效](tenant-documents.md)只撤销该租户在途与排队任务；全局清空仍针对所有租户。
- [x] **OPT-05** [缓存指标](cache-restoration.md)支持请求分类、构建和恢复耗时、回退次数、条目与 JSON 字节数。
- [x] **OPT-06** 普通缓存支持精确键的启动预热、指定刷新和原子替换，不使用准备器快照。
- [x] **OPT-07** [刷新管理](async-document-building.md)提供周期调度、手动触发、状态快照、失败记录、有限重试和取消。OPT-05 至 OPT-07 为 net6/net10 可选能力，不改变既有默认行为。

- [x] **OPT-08** [组合模型](sdk-number-wire.md#组合对象)支持对象 allOf、字段和必填一致的 oneOf/anyOf、字符串判别字段及内联数字映射。保留原始字段指针，冲突不给出猜测性 DTO。
- [x] **OPT-09** [路径匹配](sdk-number-wire.md#范围与失败行为)支持 Unicode 和单次 UTF-8 百分号编码。按解码后的段判重、选择固定路径和检查模板交叉。
- [x] **OPT-10** [数值风险审查](sdk-numeric-review.md)按字段、类别、数值和理由记录处理，增量模式只阻断新增或变化的未处理风险。既有 15 条未自动批准。
- [x] **OPT-11** [离线导出](document-delivery.md#离线导出)默认完整版，阅读版省略原始操作、模型定义与完整附录，保留媒体示例和模型链接。net6/net10 两版 JSON/YAML 哈希分别相同，桌面和 390px 触屏回归通过。
- [x] **OPT-12** [打印导出](print-export.md)支持两种预设及长示例行跨页。固定 Chromium 与本机 Word 16.0 实际渲染，120 条示例、65 个中文字段、长类型名、精确数字和续页表头已核对。证据：`artifacts/optimizations-11-12-20261212/`。
- [x] **OPT-28** [普通缓存精确失效](cache-restoration.md#跨实例失效通知)与[租户、文档、权限分区失效](tenant-documents.md#跨实例失效通知)。宿主负责广播，实例独立处理版本、重复与乱序；两实例序列化传递、在途撤销、发送失败重试及 net6/net10 本地包消费通过。真实消息通道验收归 E03。证据：`artifacts/optimization-28-20261212/`。

- [x] **O01 / CLOSED：单一当前索引。** 本文件统一功能、缺陷、验证和剩余事项；README、设计提案和审查记录链接至此，不覆盖历史证据。
- [x] **O02 / CLOSED（测量与使用策略）：代表性缓存探针。** 50/500/2000 接口及昂贵过滤器四组测量已完成。简单文档的快照恢复耗时/分配可能更高；昂贵过滤器组直接生成 845.39ms、恢复 91.93ms（20 次总量）。不改变隔离副本语义，也不声称已消除恢复分配。详见 [完整数据及条件](followup-optimizations.md#缓存启用依据o02)。
- [x] **O03 / CLOSED：离线可读性。** 有效参数表、请求体/响应、模型索引与链接、示例展开、HTML 本地搜索；Markdown 表格转义；断网浏览器和 390px 长模型名布局通过。
- [x] **O04 / CLOSED（R07）：SDK 数值诊断完整性。** 等价整数/小数/指数形式均按数值语义报告；保留 JSON Pointer、源 SHA256 和可选门禁。第三方 UInt64/number 类型及序列化限制仍独立存在。
- [x] **O05 / CLOSED（无需 unsafe-eval 模式）：预注册 UI 回调。** 可通过注册表引用函数/插件，避免字符串求值；拒绝遗留字符串配置。4 个 Node 用例与真实 CSP 浏览器回归通过。现已与 O07 的 nonce/hash 模式集成。
- [x] **O06 / CLOSED（生命周期说明）：同步 Provider 约束。** 接口 XML 和使用文档明确 scoped 依赖需可同步释放；示例生成使用确定性数据。未增加无法接入同步 Swagger 管线的伪异步支持。
- [x] **O07 / CLOSED（固定兼容矩阵）：CSP 接入。** 显式 Nonce / Hash、每响应随机 nonce、可信样式 hash、外部初始化、安全配置载体、宿主策略和 no-store；覆盖登录/退出、Swagger、OAuth 弹窗与 Scalar。独立复核发现的旧 MVC 资源别名授权遗漏已修复。正常流程及三类拦截负例在固定 Chromium 两模式通过；Scalar style 例外和额外 Edge 诊断见 [详细记录](csp-status-2026-12-02.md)。
- [x] **O08 / CLOSED：可选包消费检查固化。** 正式 consumer 只引用本地 nupkg，隔离缓存/source mapping，比对包、缓存和实际加载 DLL；当前 net6 为 4 项检查（3 HTTP、2 程序集），net10 为 12 项（9 HTTP、4 程序集，含 Knife4j 嵌入资源）。历史哈希篡改负例保留；CI 已接入，远端运行归 E01。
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
- [x] **SDK-DOT-05 / CLOSED：单段参数支持英文句点。** 拒绝整个值为 `.`/`..` 的可观察点段；见 [历史记录](readable-composition-sdk-dot-status-2026-12-04.md)。Unicode 和编码路径范围见 OPT-09。
- [x] **SDK-BROWSER-04 / CLOSED（固定 Chromium）：浏览器精确 SDK。** 同一生成客户端与 adapter 编译 ES2022 模块，以原生 Fetch 调用 net6/net10；36+36 项实际 HTTP 检查、精度/取消/发送前拒绝/响应预算通过，页面异常和外部请求均为零。workflow 已接入，远程执行仍归 E01；见 [本轮记录](sdk-extension-status-2026-12-04.md)。
- [x] **AGG-DISCOVERY-03 / CLOSED（可信宿主）：动态配置目录。** 完整配置原子替换、版本冲突、旧版本取消和缓存隔离；32 服务、16 在途上限；聚合全套 113 项及独立 nupkg HTTP 消费通过，见 [配置目录](aggregation-catalog.md)。
- [x] **D02 / CLOSED（固定 JSON 合并）：显式命名空间与网关映射。** 重写标准引用、组件、安全要求、tags、operationId、links 和 discriminator；保留数值和业务示例，冲突/未知引用拒绝，全部成功后返回。见 [合并说明](aggregation-merge.md)。
- [x] **D06 / CLOSED（宿主协议）：租户与权限隔离。** 可信解析器、独立异步源 scope、五维缓存键、条目/字节/并发预算、TTL/撤销/失败隔离；真实 Kestrel 双租户、不同 schema、降权与暖缓存授权回归。见 [租户说明](tenant-documents.md)。
- [x] **A02 / CLOSED：FV SDK 真实请求验收。** C# net6、C# net10、TypeScript 三个生成客户端实际调用创建、更新、失败验证和文件上传。HTTP 使用业务 Bearer；反射检查继续验证请求/响应隔离。
- [x] **E02 / CLOSED：.NET 5 运行证据。** 官方 5.0.17 runtime 隔离安装在任务 artifacts；核心包和 FV11 适配包消费者实际运行通过，无机器全局运行时修改。

- [x] **E03-LOCAL / E01-JOB** [Redis 双进程登录与退出](enterprise-authorization.md#redis-双实例示例)、[Redis Streams 失效通知和断线补读](cache-restoration.md#redis-streams-示例)及独立 `redis-host` 工作流作业。Redis 7.4.7 单机集成 7/7；Chromium 跨进程退出前后 Cookie 回放为 200/401；未配置 Redis 的 Session、Local 通过；解决方案 1879/1879。证据：`artifacts/e03-redis-20261212/`。

- [x] **SDK-EXT / CLOSED（OpenAPI 3.0.x，三引擎）** [精确数值 SDK](sdk-number-wire.md#组合对象)支持按必填字符串标签选择不同的 `oneOf` / `anyOf` 字段及约束，同构文档保留 v1。C# 和 TypeScript 覆盖正常响应与声明的 400，Chromium、Firefox、WebKit 已分别调用 net6/net10。远程作业归 E01。

- [x] **D02-EXT / CLOSED（发现与前缀适配）** [Consul 与 Ocelot](aggregation-catalog.md#consul-发现与-ocelot-路由) 通过显式宿主调用发布。仅允许预先配置的完整 URI，按宿主优先级选择健康实例；版本冲突、刷新失败及取消均不替换现有配置。网关导入仅限单一同名尾占位符的固定前缀规则。

- [x] **SDK-EXT-31 / CLOSED（number-wire 的 OpenAPI 3.1 子集）** [精确 SDK 输入](sdk-number-wire.md#openapi-31)支持可空类型数组、显式 null 分支、数字与判别标签常量、精确开区间和本地引用注解。保留原始指针和文档哈希，不改变服务端 number 协议。两套输入均完成双目标和三引擎回归。

- [x] **D02-EXT-31 / CLOSED（OpenAPI 3.1 JSON）** [独立读取](aggregation.md)保留原始字节，[同系列合并](aggregation-merge.md#openapi-31)保留可空类型、布尔 Schema、精确数字和引用同级约束。跨服务引用按白名单重写；3.0 与 3.1 混用时整次拒绝。

- [x] **D02-EXT-FORMAT-01 / CLOSED** [YAML 输入](aggregation-merge.md#yaml-输入)覆盖 3.0、3.1，保留精确数字、字符串及有界别名，兼容块式与流式映射。
- [x] **D02-EXT-FORMAT-02 / CLOSED** [Swagger 2.0 转换](aggregation-merge.md#swagger-20-转换)支持常用 JSON/YAML 文档与 3.0 合并，迁移参数、内联请求体、响应、头、引用和安全方案。独立入口继续保留原文。

## 尚未完成 / 外部 TODO

- [ ] **A01 / BLOCKED_APPROVAL：真实 API 契约基线批准。** 当前示例生成的六份 JSON/YAML 及阅读文件位于 `artifacts/followup-closure/openapi`，lint 六份通过；候选哈希和 `approved:false` 记录于 `baseline-candidate.json`。这只是可评审的示例候选，不能代替业务 API 所有者的基线确认。未创建或覆盖 `contracts/baseline`。
- [ ] **E01 / BLOCKED_EXTERNAL（本地增量）** 本次未提交改动尚无远程运行记录。已推送的 `35da841` 见上方四条工作流。
- [ ] **E03 / BLOCKED_EXTERNAL（部署验收）：真实 SSO 和共享缓存环境。** 需在目标 IdP、反向代理、Cookie 域/路径、共享 Data Protection 密钥与 Redis 集群上验证接入、过期、故障切换和删除一致性。本地真实 Redis 单机与双进程证据不替代此项。

## 保留的功能边界和后续选择

- [x] **D01-EXT-01** 完成 [Knife4j net10 接入](knife4j.md)。官方 4.5.0 本地资源和导航复用文档管线，真实浏览器覆盖登录、接口详情、调试地址、窄屏布局和退出。桌面与移动端已按 Knife4j 官方布局和项目规范通过视觉验收。
- [x] **D01-CSP** Knife4j 4.5.0 提供显式策略工厂。关闭 CSP、Nonce、Hash 三组真实 Chromium 流程均通过，未记录强制策略违规。测试范围和配置见 [接入说明](knife4j.md)。
- [x] **D01-EXT-02** Scalar 1.86.1 在 netcoreapp3.1、net5、net6 和 net10 各通过 30 项测试。每个目标均覆盖 Off、Nonce、Hash 下的移动端搜索、接口调试和退出。CSP 使用宿主明确启用的 Scalar 样式例外。
- [x] **D01-EXT-03** [Scalar](scalar.md) 和 [Knife4j](knife4j.md) 在内置登录导航提供静态授权说明。文档登录与业务授权分开，凭据由各 UI 自行管理，不自动同步。说明窗口使用原生 HTML 对话框与按钮命令，已验证 Chromium。
- [x] **D01-EXT-04** Knife4j 可按 Swagger UI 的本地分组切换文档。覆盖根路径、嵌套前缀、PathBase、手动端点、切换后调试及两份文档退出后的访问状态。
- [x] **D01-EXT-05** Knife4j 4.5.0 修正响应表中可空和联合类型的连写。3.0 与 3.0/3.1 混合分组分别通过 Off、Nonce、Hash 三组 Chromium 流程。共 21 项测试通过。样本和边界见 [Knife4j 说明](knife4j.md)。
- [x] **D01-EXT-06** [Knife4j](knife4j.md) 3.1 请求表统一显示联合类型，验证组合模型、二维数组和 POST 编辑后的请求与响应。Off、Nonce、Hash 均通过，共 23 项。
- [x] **D01-EXT-07** [Scalar](scalar.md) 验证移动端窄屏长请求头、80 条响应滚动及桌面深色调试。四个目标框架各 30 项通过，包含三种 CSP 配置。
- [x] **D01-EXT-08** Knife4j 文档与调试初值采用 application/json 显式 example。已验证二维数组、组合分支、切换标签保留修改及实际 POST。未提供示例时保留原生行为。
- [x] **D01-EXT-09** 修正 Knife4j 响应媒体类型和 Scalar 移动端请求头遮挡。已验证浅色和深色系统偏好下的三种 CSP 配置。Knife4j 沿用官方布局，未新增主题。
- [ ] **D02-DEPLOY / DEFERRED** 在目标环境验证真实 Consul 集群和 Ocelot 转发。现有测试使用本地 HTTP 服务和网关配置。
- [ ] **D03-PROD / BLOCKED_EXTERNAL：真实业务文档的生产性能评估。** 对象图候选已可用，但本轮合成探针不能批准目标系统的常驻内存、延迟或容量阈值。
- [ ] **D04-ADOPT / BLOCKED_APPROVAL：真实接口采用新的字符串 wire 协议。** 需业务所有者选择字段/版本并同步服务端实现；独立 number-wire 客户端已交付，不依赖字符串协议采用决策。
- [ ] **SDK-SAFARI / DEFERRED：Safari 真机。** 需要单独的 macOS/iOS 环境，不能用 Playwright WebKit 的结果替代。普通多类型联合和自定义 JSON Schema 方言不纳入本次 SDK 的兼容范围。
- **ACCEPTED_LIMITATION：** FV 是静态请求投影，不运行业务验证/谓词/条件工厂；宿主负责实际校验。Examples/FV 同步过滤器要求可同步释放的依赖。
- **ACCEPTED_LIMITATION** 聚合可读取 UTF-8 JSON/YAML。3.1 与其他系列分开合并。自定义方言、动态引用、webhooks 和 pathItems 仅独立读取。Swagger 2.0 的 formData、共享 body 及需要推断媒体类型的映射需上游处理。详见[格式矩阵](aggregation-merge.md)。
- **ACCEPTED_LIMITATION：** 离线 HTML 只读；Provider 导出不运行 HTTP PreSerializeFilters，目录输出不承诺事务性。Swagger2 保持现有支持范围；XML 限定语法及不可配置的展开预算见 [接入说明](document-delivery.md)。

以上 DEFERRED 项没有被记为本轮 OPEN_ACTIONABLE，不因外部门禁未完成而自动追加修复循环。

## 2026-12-19 旧示例迁移

Release 全量重建后运行 `node --test tests/samples/mvc.test.cjs`，五个示例的真实 HTTP 测试通过。逐个获取 UI 列出的文档，检查 Swagger 2.0、OpenAPI 3、分组与版本的代表性路径。未使用的分组组合允许为空。

解决方案 29 个项目的 NuGet 直接和传递依赖复查没有报告已知漏洞。重建 0 错误、138 条警告，包含旧目标框架、过时 API、XML 注释及可空性警告。日志位于 `artifacts/sample-migration/`。

### P1 示例启动与契约回归

- [x] .NET 5 分组示例复用 ApiGroup 控制器，修正 XML 文件名、宿主注册、端点路由及跨域配置。Demo、Test、NoGroup 分组均通过文档与接口检查。
- [x] .NET 6 查询允许省略隐藏的 Password。修改前后 v0.9、v1.0、v2.0、v3.0、v4.0 的 Swagger 路径及模型逐份对比一致。
- [x] 对 ASP0000、MVC1005、CS8618、CS8625、CS8632 启用严格构建，首次出现 30 个错误，修复后 Release 重建 0 错误、97 条其他警告。Minimal API 定向测试通过 5/5。
- [x] 扩展 `node --test tests/samples/mvc.test.cjs`，本地 7/7 通过。需先构建 Release，并安装 .NET 5、6、10 的 ASP.NET Core 运行时。独立安装的 .NET 5 可用 `DOTNET5_HOST` 指向其 dotnet 可执行文件。
- [x] GitHub Actions 的 `mvc-samples` 作业已在 `35da841` 通过。本地日志见 `artifacts/sample-migration/p1-*.log`。

### P2、P3 测试宿主与示例文档

- [x] 测试宿主迁移至通用宿主，现代框架使用无 ISystemClock 的认证构造函数。保留 .NET 6 旧签名。
- [x] 补齐 58 条 CS1591 对应的示例说明，验证 .NET 6、10 的 Swagger 文档包含 GET /api/values 中文摘要。
- [x] Release 重建警告从 97 降到 22。核心 1496 项、Scalar 常规 54 项、Chromium 6 项、MVC HTTP 7 项通过。日志在 `artifacts/sample-migration/`。
- [ ] 保留旧枚举契约的 10 条 CS0618、默认版本行为的 2 条 AV0016 和旧框架的 10 条 NETSDK1138。未禁用诊断。远程结果见 E01。

### 2026-12-19 枚举、默认版本与消费端复验

- [x] F03 自定义转换器输出的等价 JSON 字符串按解码值去重，保留大小写与首次出现顺序。旧解析器可指定枚举子集及顺序，继续支持 EnumValues。
- [x] 两个多版本示例的订单接口在省略版本时返回 v1，显式 v2 返回不同数据，未知版本返回 400。移除 MultipleVersion 的默认版本配置后无版本请求返回 400，已恢复配置。
- [x] 核心 net6.0、net10.0 分别通过 749、751 项，MVC 示例通过 7 项。独立本地包 1.5.4-local.20261219202801 通过五目标编译及 .NET Core 3.1、.NET 5、6、10 运行验证。日志位于 `artifacts/sample-migration/`。
- [ ] 对照 F01–F13 既有验收记录，保留真实契约批准、远程 CI、SSO、网关部署、生产性能与字符串协议采用等外部门禁。此次未重新执行所有模块。

### 2026-12-19 发布前检查

- [x] 按功能设计核对交付链编号。F08 为构建期导出与离线阅读，F09 为规范检查与破坏性变更检测，F10 为 C# / TypeScript SDK 生成。真实契约基线仍待批准。
- [x] 可选模块本地 NuGet 消费端通过 net6.0 的 5 项及 net10.0 的 13 项检查，其中共 14 项真实 HTTP 检查。FluentValidation 11.12.0 五目标构建、四个运行时及 12.2.0 的 net10.0 运行均通过。
- [x] 核心及 FluentValidation 包内容验证通过。README 的 32 处相对链接和 3 处项目路径均存在，未重跑所有命令。
- [x] 空项目审计结果现按失败处理。3 项回归测试通过，解决方案审计包含 29 个项目，未报告高危或严重漏洞。本轮证据在 `artifacts/delivery-check/`。

### 2026-12-19 本地候选 1.6.0-rc.1

- [x] 五个包统一版本并生成符号包。README 与 CI 按版本选包，避免验证旧文件。升级和打包步骤见[升级指南](upgrade-guide.md)。
- [x] Release 重建 0 错误、32 条警告。排除性能探针后解决方案通过 1964 项，默认跳过 5 组浏览器用例。单独启用 Chromium 后 Scalar 6 项和 Knife4j 全套 24 项通过，后者含重复的常规测试。
- [x] 打包测试 4 项通过。核心和 FluentValidation 各通过四个运行时，Scalar 与组合安装通过 18 项检查。记录在 `artifacts/rc-check/`。
- [ ] 尚未批准正式版本、推送 Git 标签或发布 NuGet 包。远程 CI、真实环境及契约审批沿用下文状态。

### 2026-12-19 发布脚本复核

- [x] 发布前校验五个安装包及对应符号包，发布阶段不再重新打包。候选清单与本次复核前十个文件的 SHA-256 一致。打包相关测试 6/6，契约工具测试 7/7，上传仅使用模拟命令。
- [ ] 12 月 19 日记录中的分支差异已由后续推送解决，CI 见 E01。仓库缺少已批准的 `contracts/baseline`，尚未完成真实契约比较。

- [x] 后续复核发现同版本旧符号包可能掩盖打包缺失。现先在独立目录核对十个文件，再更新候选目录。打包测试 7/7。重新打包后十个归档的哈希已更新，上一条哈希对比仅适用于当时的候选。与先前消费端留存的五个安装包比对，lib 内容一致，核心和聚合包的 README 有变化。

## 2026-12-19 本地交付复验

本轮在 `54f3b64` 的工作区执行，复用下节的核心库和 UI 验证。仅归档结果，没有发布包。

- [x] F07　FluentValidation 11 在 net6、net10 各通过 63、64 项，12 在 net10 通过 64 项。适配包五目标内容检查通过。11 的 netstandard2.0 消费者只编译，3.1、5、6、10 均运行通过。12 的 net10 消费者运行通过。
- [x] F10　SDK 生成回归 5 项通过。普通和 FluentValidation 的 C#、TypeScript 客户端均完成 HTTP 验证。重新导出的 FV 文档与输入文件 SHA-256 相同。FV 生成器的 UInt64 边界仍按支持范围单列。数值协议的 OpenAPI 3.0 和 3.1 均通过 Chromium、Firefox、WebKit 验证。
- [x] F12　隔离 Redis 下，A 登录后 B 可读取文档，B 退出后两端重放均为 401。Redis 通知与恢复测试通过 7 项。
- [x] F13　聚合测试通过 202 项，未接入真实 Consul 或 Ocelot。
- [x] Release 解决方案及所含示例构建通过，0 错误，145 条警告。首次缺少还原资产，并行还原遇到 NuGet 初始化错误，使用 `dotnet build Bing.Extensions.Swashbuckle.sln -c Release -m:1` 成功。
- [x] Api、ApiGroup、MultipleVersion、MultipleVersionWithGroup、NoApiGroup 从 .NET Core 2.2 迁至 .NET 10。保留 Newtonsoft 和已有文档格式，跨域请求不再允许任意来源携带凭据。移除未使用的 PlatformAbstractions，消除旧示例的传递依赖告警。

本地日志及 TRX 在 `artifacts/delivery-1219/`，数值协议结果在 `artifacts/sdk-extension-20261204/delivery1219/{3.0,3.1}/verification.json`。远程 CI、真实部署、业务基线和 Safari 真机仍按外部 TODO 跟踪。

## 2026-12-19 交付核对

- [x] F01–F06 核心过滤器、Minimal API、XML 与授权状态。核心测试 net6 通过 755 项，net10 通过 757 项。授权与契约相关 Node 测试合计 48 项。
- [x] F08、F09 文档导出与契约检测。Python 导出测试通过 14 项，契约样本计入上述 Node 测试。
- [x] F02、F11 Knife4j 优先显示显式示例，缺失时取首个内联命名示例。24 项通过，含 Hash 下的命名示例浏览器测试。
- [x] F11 同一批候选包在 net6、net10 上验证 Scalar 页面、脚本和移动样式的真实 HTTP 响应，消费者分别通过 5 项和 13 项检查。
- F07、F10 和 F12、F13 沿用上文已有验证记录。本轮没有重新执行全部 SDK、验证适配器和部署测试。证据目录为 `artifacts/closure-1219/`。

## 本次定向验证

D02-EXT-FORMAT 于 2026-12-15 完成验证。新增 22 项格式测试和 2 项 Kestrel 浏览器用例。Release 解决方案 8 份 TRX 共 1959/1959（含聚合 202/202），无失败、无跳过。四组 Chromium 覆盖 3.0 JSON、3.1 JSON、3.1 YAML、Swagger 2.0 JSON。net10 独立包消费者 11/11，通过服务发现切换到 Swagger 2.0 YAML 后验证引用与大整数。证据见 `artifacts/d02-format-20261215/summary.md`。

D02-EXT-31：聚合项目较前次净增 30 项，Release 解决方案 8 份 TRX 共 1935/1935（含聚合 178/178），无失败或跳过。Kestrel + Chromium 分别验证 3.0 和 3.1 的独立与合并入口，状态码 200/200、401/403，无页面错误或外部请求。独立 net10 本地包消费者 11/11，含 9 次 HTTP 检查；实际聚合程序集与测试候选哈希一致。红绿记录见 `artifacts/d02-ext31-20261213/summary.md`。

SDK-EXT-31：OpenAPI 3.0 和 3.1 两套矩阵分别通过 1479 项检查（各含相同的工具测试 89 项，新增 19 项），另有字符串协议工具 27 项通过。两版 fixture 的 C# 与 TypeScript 生成文件分别具有相同 SHA-256；12 份真实 HTTP 浏览器报告均无页面错误或外部请求。证据见 `artifacts/sdk-extension-20261204/sdk-ext31-20261213/summary.md`。未修改服务端、NuGet 及目标框架，不重跑无关的全解决方案。

D02-EXT：新增 26 项（Consul 13、Ocelot 12、Kestrel 及可选 Chromium 1）。Release 解决方案 8 份 TRX 共 1905/1905，聚合项目 148/148，无跳过。浏览器验证独立和合并入口 200/200、匿名及无权 401/403，无外部请求及页面异常。独立 net10 本地包消费者 11/11，含 9 次 HTTP 校验。使用 Consul Health API 的本地 HTTP 测试服务及 Ocelot JSON 配置，不代表实际集群或网关运行时的验收。证据见 `artifacts/d02-discovery-20261212/summary.md`。

SDK-EXT：本地 number-wire 矩阵 1439 项通过（投影器 70、C# codec 153 × 2、Node codec 199、两目标 HTTP 各 C# 96、Node 114、三引擎各 74）。另有字符串协议 27 项通过。六份浏览器报告均无页面错误或外部请求，均捕获了 400 中的精确小数。证据见 `artifacts/sdk-extension-20261204/sdk-ext-20261212/matrix-03/verification.json` 和 `artifacts/sdk-ext-20261212/summary.md`。本次未改变服务端协议、核心包或目标框架，未重跑无关的整套解决方案。

OPT-08 至 OPT-10 工作区：number-wire 最终矩阵 1074 项通过（投影器 61、C# codec 146 × 2、Node codec 183、两目标 HTTP 各 C# 91、Node 109、Chromium 69）。另有字符串协议 27 项、数值审查 24 项通过。用上批 net6 与 net10 导出对比，15 条均为 UNCHANGED 且 UNREVIEWED，增量门禁 PASS 不等于风险获批。证据见 `artifacts/sdk-extension-20261204/opt-08-10-20261212-03/verification.json` 和 `artifacts/optimizations-08-10-20261212/summary.md`。本批只改 SDK 工具、样例、测试和文档，没有重跑整套 .NET 解决方案。

OPT-01 至 OPT-07 工作区：核心五目标 Release 重建通过；解决方案 8 份 TRX 共 1858/1858（核心 net6 747、net10 749，聚合 117，Scalar 54，FV 191），无跳过。SDK Python 测试 number-wire 51/51、字符串协议 27/27。两个框架各自生成离线 HTML 并运行 `tests/browser/followup.cjs`，Chromium 目录与搜索回归均通过。证据目录 `artifacts/optimizations-01-07-20261212`。该阶段未重跑完整 SDK HTTP 矩阵、特殊部署矩阵或生产性能评估。

`8d5cdd6`：执行 `python -m unittest discover -s eng/sdk -p test_numeric_boundaries.py`，17/17 通过。针对 FluentValidation 导出的 `openapi-v1.json`，预检报告列出 15 条数值风险（`REVIEW_REQUIRED`），原文档与报告中的 SHA256 一致。该状态提示检查数值表示，不会自动改写契约。工作流 YAML 和 PowerShell 脚本已通过本地语法检查，后续远程结果见 E01。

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
- EXTERNAL_GATE_STATUS：按 A01、D04-ADOPT、E01、E03、D03-PROD 计，`35da841` 为 1/5，本地增量为 0/5；RELEASE_STATUS：BLOCKED_EXTERNAL_AND_APPROVAL。
- 剩余兼容选择与产品边界按上述 DEFERRED / ACCEPTED_LIMITATION 分类，不自动扩大修复循环。
