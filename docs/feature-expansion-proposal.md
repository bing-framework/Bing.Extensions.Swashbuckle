# 功能扩展与后续修正方案（历史提案）

> 本文保留 2026-10-25 的设计和当时待确认的范围。下文“未实施”及行号均以当时源码为准；现有能力见 [当前功能矩阵](feature-status.md)。

日期：2026-10-25。基于当前未提交工作区进行静态复核，并调研 GitHub 上游仓库。

本轮交付方案资料；本文列出的修正和扩展均未实施。建议先完成第一批：授权文档正确性、枚举机器元数据、请求/响应多示例、多安全方案 Token 存储、Minimal API 接入。其他功能按实际需求选择，避免核心包同时承担 UI、校验框架、SDK 和网关职责。

## 1. 基线与范围

保持现有五目标：`netstandard2.0`、`netcoreapp3.1`、`net5.0`、`net6.0`、`net10.0`。核心库继续使用 Swashbuckle 7.3.2、Microsoft.OpenApi / Readers 1.6.30；不将本轮扩展与 Swashbuckle 10、Microsoft.OpenApi 2.x 对象模型迁移绑定。这里的对象模型版本与 OpenAPI 文档规范版本是两个概念。

保留 `AddSwaggerEx`、`UseSwaggerEx`、现有特性和配置回调。新能力默认显式开启；仅适用于现代 ASP.NET Core 的功能使用条件目标或独立适配包。

前次修复的历史执行证据见 [修复状态](./repair-status.md)，本次不重跑未受影响的测试。历史报告中的 `OPEN_ACTIONABLE = 0` 对应当时的审查范围；本次发现的文档语义问题单独列在下文，不覆盖历史记录。

原计划仍待外部验收的事项是 GitHub Actions 实际执行和 .NET 5 消费者运行。它们属于环境/验证缺口，不能通过增加功能或重复现代框架测试替代。

## 2. 当前复核结论

### 2.1 应优先修正的文档语义

这些问题影响生成的安全声明与 Swagger UI 行为；本次没有证据表明它们能绕过宿主真实授权。

| 编号 | 触发条件与当前结果 | 建议处理 | 状态 |
| --- | --- | --- | --- |
| R01 | 宿主只定义 `Bearer`，使用无参数 `ShowAuthorizeInfo()`，操作带 `[Authorize]`：过滤器仍引用默认名称 `oauth2`，可能产生未定义的安全方案引用 | 增加可配置的方案映射；单一方案可明确推导，多方案要求明确映射；未定义引用给出诊断 | 静态代码确认；待授权实施及回归 |
| R02 | 使用 `[Authorize(Policy = "CanReadOrders")]`：过滤器直接把 Policy 名写入 scopes。即使手动把方案名改为 Bearer，仍可能产生非空 scopes | ASP.NET Core Policy 与 OAuth scopes 分开建模；Bearer/API Key 的 scopes 必须为空；OAuth2/OIDC 仅写入明确映射的 scopes | 静态代码确认；待授权实施及回归 |

证据：[便捷入口](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Extensions/SwaggerGenExtensions.cs#L157)、[默认方案和 Policy 选择器](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Filters/Operations/SecurityRequirementsOperationFilter.cs#L25)、[安全声明写入](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Filters/Operations/SecurityRequirementsOperationFilter.cs#L94)。过滤器构造函数已经允许直接指定方案，欠缺的是便捷入口配置和正确的 scopes 语义，不能描述为完全无法配置。

判断依据：OpenAPI 3.0 要求安全引用对应已定义的方案；OAuth2/OIDC 使用 scopes，其他类型的列表为空。[OpenAPI 3.0.3 Security Requirement Object](https://spec.openapis.org/oas/v3.0.3.html#security-requirement-object)

### 2.2 能力缺口与已有能力

| 范围 | 当前能力 | 实际欠缺 |
| --- | --- | --- |
| 文档登录与会话 | 独立 Cookie、POST 防伪登录/退出、内存会话、共享存储扩展点 | 宿主 SSO/Policy 接入配方和共享存储参考实现；不是重新实现 Cookie 登录 |
| Token 持久化 | Session/Local 隔离，使用 Swagger UI 授权状态；保留回调 | 一次只配置一个安全方案；重复调用覆盖前一个配置，缺少多方案及文档隔离策略 |
| 枚举 | 所有整数底层类型的描述文本、并发安全 | 缺少可供 SDK 工具读取的名称、描述等扩展元数据 |
| 示例 | 可通过原生 SwaggerGen 过滤器设置 OpenAPI 示例 | 缺少统一的单/多示例 Provider、注册入口、优先级与示例项目 |
| Minimal API | 已有部分 EndpointMetadata 读取，可利用宿主 ApiExplorer | 缺少完整接入约定、端点示例和回归；现有响应包装模型提供器主要处理 MVC |
| 校验规则 | 已处理 DataAnnotations、默认值、必填等 | 没有 FluentValidation 规则适配，不能把它等同于完全没有校验文档 |
| 多态与 XML | 生成器已有 oneOf/allOf 处理；配置回调可使用上游 XML 等功能 | 主要欠缺使用配方、跨程序集 XML / inheritdoc 规则及兼容性验证 |
| 导出 | 可在线提供 JSON/YAML；仓库有历史导出脚本 | 历史脚本默认不注入，调用的导出接口未实现，不能算现有 Word/PDF 导出功能 |
| 缓存 | 应用隔离、同步/异步、并发合并、独立快照、容量/过期/清理 | 动态按用户/租户生成文档仍需单独设计；不建议顺便扩大缓存键或默认开启缓存 |

定位：[Token 配置](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Extensions/SwaggerUIExtensions.cs#L65)、[历史导出请求](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Resources/export.js#L118)、[空导出控制器](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Controllers/SwaggerController.cs)、[EndpointMetadata 支持](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Extensions/OperationFilterContextExtensions.cs#L34)、[MVC 返回模型提供器](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Internals/ProduceResponseTypeModelProvider.cs)、[现有多态处理](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/SwaggerGen/FixSchemaGenerator.cs#L58)。

## 3. 候选功能总表

优先级：P1 为推荐首批，P2 为有明确用途时接入，P3 为场景驱动的后续模块。成本为相对工作量：S 局部扩展，M 跨实现/示例/测试，L 涉及新适配层或完整交付链，XL 涉及跨服务协议；不代表交付日期。

| 编号 | 功能 | 优先级 / 成本 | 推荐落点 | 主要收益 |
| --- | --- | --- | --- | --- |
| F01 | 安全方案、Policy 与 scopes 的正确映射 | P1 / M | 核心过滤器 | 消除 R01/R02，正确显示授权要求 |
| F02 | 请求/响应单示例与多示例 | P1 / M | 核心轻量接口或兼容适配 | 给前端可直接调试的正常/异常请求样本 |
| F03 | 枚举名称、描述等机器元数据 | P1 / S–M | 核心 Schema/Parameter 扩展 | 改善 C#/TypeScript SDK 枚举生成 |
| F04 | Minimal API 正式接入与回归 | P1 / M | net6.0 / net10.0 接入层与示例 | 同时服务 Controller 和 Minimal API 项目 |
| F05 | 多安全方案 Token 持久化 | P1 / M | 现有 Swagger UI 插件 | 同时保存 Bearer、API Key 等明确选中的方案 |
| F06 | XML 文档聚合与 inheritdoc 配方 | P2 / M | 注册辅助与文档 | 减少 DTO、接口和基类注释缺失 |
| F07 | FluentValidation 文档同步 | P2 / L | 可选适配包/示例 | 减少校验规则和文档重复维护 |
| F08 | 构建期导出与离线阅读文档 | P2 / M–L | CLI/工程脚本；渲染器可选 | 交付 JSON/YAML、Markdown 或静态 HTML |
| F09 | OpenAPI 规范检查与破坏性变更检测 | P2 / M | CI 工具链 | 在合并前发现契约退化 |
| F10 | C#/TypeScript SDK 生成配方 | P2 / M | 独立工具配置与消费者样例 | 从同一文档生成可编译客户端 |
| F11 | 可选 Scalar / Knife4j UI | P2 / L | 独立 UI 适配；先验证 net10.0 | 提供不同的阅读、搜索与调试体验 |
| F12 | 宿主 SSO/Policy 文档授权及共享会话示例 | P2 / L | 可选认证模式与参考适配 | 企业统一登录、多实例部署 |
| F13 | 微服务文档聚合 | P3 / XL | 独立网关适配项目 | 多服务统一入口和文档管理 |

调研依据与包版本限制见 [GitHub 扩展调研](./github-extension-research.md)。表中推荐不代表第三方最新版已经通过当前依赖组合验证。

## 4. 第一批的具体设计与验收

### F01：安全元数据正确性

保留无参数 `ShowAuthorizeInfo()`，新增配置重载，描述“文档安全方案名称”和“Policy 到 scopes 的显式映射”。真实的宿主认证方案名与 OpenAPI 方案名允许不同，不将两者直接等同。

建议规则：已存在有效的操作级声明优先；无映射且只有一个可用文档方案时才自动选择；多个候选时要求配置，不猜测为全部 AND 或全部 OR。未定义方案在生成阶段报告操作与方案名称。历史 `oauth2` 默认行为的迁移说明应随变更提供；可用显式映射保留原有有效配置。

Bearer/API Key 输出空 scopes；OAuth2/OIDC 只输出配置的 scopes。检查操作级声明覆盖全局声明、`AllowAnonymous`、控制器与操作叠加、Minimal API `IAuthorizeData`、fallback policy 等情况。无法从宿主策略可靠推导的要求使用配置表达；文档过滤器不改变运行时授权。

验收：仅 Bearer、仅 API Key、OAuth scopes、多方案 AND/OR、匿名覆盖、已有手工声明、无对应方案均有回归；401/403 不覆盖用户已有响应定义。使用规范检查器校验生成结果，并实际执行一次 Bearer 与 API Key 请求。

### F02：单示例与多示例

面向请求体和响应体提供示例注册；响应可按状态码、媒体类型区分，每个示例有稳定名称、摘要和内容。先验证现有第三方版本能否与 7.3.2 共存；如果不能，再用当前 OpenAPI 1.x 模型实现小范围 Provider，不把第三方所有功能复制进核心。

约定显式操作配置优先于类型级默认值；保留用户手动指定的 `example` / `examples`，默认不覆盖。两种字段的互斥与冲突要有明确诊断；序列化应遵循宿主的命名、枚举和空值约定。Provider 只产生确定性的示例数据，不在生成文档时调用真实业务接口。

验收：请求与不同响应状态、多个媒体类型、多示例选择、显式值优先、缓存往返均正确。OpenAPI 3 输出完整多示例；Swagger 2 无法等价表达的多示例要采用明确的单示例降级规则并记录诊断，不能宣称完全等价。

### F03：枚举机器元数据

显式开启 `x-enumNames` / `x-enumDescriptions`，可配置生成器需要的别名（如 `x-enum-varnames`）。这些是工具约定的扩展字段，不是 OpenAPI 通用枚举标准。保留现有描述格式，不修改线上 JSON 的枚举值。

元数据必须跟随实际输出的枚举值顺序；处理数字/字符串序列化、负值、`ulong` 大值、别名、可空枚举与 Flags。别名无法一一对应时给出约定，不能直接拼接 CLR 声明顺序。只有相应序列化器实际支持时才使用 `EnumMember` 的值。

验收：Schema 和参数场景一致；缓存与 Swagger 2 输出扩展字段保持；用一个选定的 SDK 工具验证生成枚举可编译且值匹配。不能承诺一个扩展字段被所有客户端生成器识别。

### F04：Minimal API 支持

在 net6.0 / net10.0 给出正式接入入口或配方，明确宿主注册 `AddEndpointsApiExplorer`；复用已有 EndpointMetadata 和分组能力。覆盖混合 Controller/Minimal API 应用、端点版本、名称、标签、上传与授权。

net6.0 使用该框架已有的结果元数据；net10.0 额外覆盖 TypedResults / 联合结果。不要把 MVC 的全局返回值包装规则直接套到 Minimal API，文档必须与实际 HTTP 响应一致。旧目标不提供其框架不存在的 API。

验收：版本分组中无遗漏或重复端点，匿名/授权行为与 F01 一致，文件字段和状态码正确；通过真实 HTTP 对照文档，不仅测试 Schema 对象。

### F05：多方案授权持久化

保留当前单方案 `UseTokenStorage` 签名，增加配置多个方案的重载，并明确一个 UI 实例的存储模式。只持久化用户选中的方案；为多文档切换提供明确的共享/隔离配置，不默认让同名方案跨不同文档复用凭据。

继续由 Swagger UI 生成 Header/Query/Cookie 授权；插件仅保存和恢复授权状态。Cookie 仍受浏览器与 Swagger UI 本身的能力约束，不能把任意设置 `Cookie` 请求头作为验收承诺。

验收：Bearer 与 Query API Key 同时保存、刷新恢复、只撤销其中一个、切换文档、Session/Local 隔离均正确；异步请求拦截器和完成回调不受影响。继续拒绝恢复历史 Session 误写到 localStorage 的记录。

## 5. 后续可选模块

### F06–F07：注释与验证规则

F06 先完善上游 `IncludeXmlComments`、多程序集 XML、Annotations、多态的配方与样例，再评估是否需要 inheritdoc 解析器。继承注释需要明确显式注释优先级、引用循环和成员缺失行为。

F07 优先采用 MicroElements 适配；目前查到的兼容性表未明确覆盖本项目 7.3.2，必须先锁定版本做最小验证。适配器只转换能准确表达为 Schema 的规则；异步业务校验和条件规则不能直接变为无条件 `required`。文件大小等没有直接对应标准字段的限制使用明确描述/扩展，不伪造成 OpenAPI 原生校验。基础包不强依赖 FluentValidation。

### F08–F10：文档交付链

F08 分两步：先构建导出 JSON/YAML，再增加 Markdown 或静态 HTML 渲染。利用版本匹配的 Swashbuckle CLI 或受控测试宿主导出，先验证 .NET 10 启动兼容性。明确文档名、版本、Host/BasePath，以及 CLI Provider 输出和 HTTP `PreSerializeFilters` 输出的差异。离线文件不包含登录凭据或授权存储；静态 HTML 如承诺离线使用，其必要资源必须随文件交付。

历史 `export.js` 不直接重新启用，先决定替换入口和输出格式。Word/PDF 涉及模板、分页、渲染依赖和许可，暂不放入首批。

F09 使用 Spectral 检查安全引用、operationId、响应定义等；使用 oasdiff 对比已批准的契约基线。先将现有问题分类，再启用阻断规则；禁止自动更新基线来掩盖破坏性变更。工具在 CI 本地运行并保存报告，无需向外部服务上传私有文档。

F10 使用 NSwag 作为独立构建工具读取导出的 OpenAPI，生成 C#/TypeScript 客户端。先约定稳定的 operationId，再验证枚举、nullable、文件上传、分页/错误响应与授权。工具运行框架和生成客户端的目标框架分别配置，不替换当前服务端生成器。

验收：可复现导出；删除接口、变更必填或枚举值的固定样本能被检测；生成 SDK 编译并调用示例服务成功。Markdown/HTML 另做阅读效果检查。

### F11：替代 UI

建议首先验证 Scalar 与当前 OpenAPI 文档的组合，作为可选 UI；Swagger UI 继续可用。Scalar 官方有 Swashbuckle 集成配方，但本项目五目标、认证中间件和自定义路由仍需验证，不能据此宣称可直接替换。

Knife4j 的 .NET 包是独立包装项目，不能把 Java 生态的全部能力都视为已经移植。若主要需求是中文阅读与离线导出，先与当前 Swagger UI 翻译及 F08 比较，再决定是否承担第二套 UI 的维护成本。

新 UI 需单独覆盖登录、退出、自定义前缀、PathBase、根路径、静态资源和文档地址；现有 Swagger UI 专用的 Token 插件不能直接搬过去。首个适配目标建议 net10.0，通过后再决定是否支持旧目标；本期只评估文档与调试功能。

### F12：统一登录与共享会话

把“进入文档的权限”与“Try it out 调用业务 API 的凭据”分开。新增可选宿主 Scheme/Policy 授权模式，可对接已有 OIDC/SSO；不改宿主默认方案，保持原独立账号登录方式可用。

共享会话已有 `ISwaggerAuthorizationSessionStore` 扩展点，优先交付 Redis/分布式缓存参考实现和部署配方，不强制核心包引用 Redis。共享会话与 Data Protection 密钥、Cookie 配置和绝对过期必须一致。

验收：同一会话跨两个实例访问、跨实例退出即时失效、过期拒绝、宿主登录/退出互不误伤。宿主 SSO 退出是否同时退出文档属于显式配置，不能悄悄扩大退出范围。

### F13：微服务文档聚合

先提供多个文档入口，再评估真正合并 OpenAPI 文档。Ocelot 场景优先适配 MMLib.SwaggerForOcelot；非 Ocelot 场景另立聚合项目。合并涉及路径/Server 重写、Schema/operationId 冲突、下游版本和缓存，不能简单拼接 JSON。

远程文档拉取需要明确服务白名单、超时和鉴权凭据来源，并测试下游不可用时的结果。只有确有网关/多服务部署需求才启动，不向基础包引入 Ocelot。

## 6. 实施批次与依赖

| 批次 | 内容与顺序 | 完成后的可交付物 |
| --- | --- | --- |
| A（推荐） | F01 → F03 → F02 → F05 → F04 | 核心文档正确性与扩展能力、示例、定向回归、升级说明 |
| B（按需求） | F08 导出 → F09 契约检查 → F10 SDK；F06 可独立进行 | 可下载文档、契约差异报告、可编译 SDK 样例 |
| C（独立选择） | F07 校验适配、F11 UI、F12 企业授权 | 各自独立、版本锁定的适配和集成测试 |
| D（有场景再做） | F13 聚合、Word/PDF、按用户/租户动态文档 | 单独需求与设计评审 |

F02/F07/F11 先进行小范围兼容性验证；验证失败只调整对应适配方案，不自动升级核心依赖主版本。已有上游功能如多态、XML、OAuth2 配置主要补配方，不重复造生成器。

## 7. 变更影响与验证策略

| 变更 | 首先验证 | 阶段结束扩展验证 |
| --- | --- | --- |
| F01–F03 | 安全声明/示例/枚举定向回归，OpenAPI 3 与 Swagger 2 输出 | net6.0、net10.0 文档回归；五目标构建和消费者兼容性 |
| F04 | Minimal API 与 MVC 混合应用的真实 HTTP、分组版本、上传 | net6.0 / net10.0 集成；其余目标编译检查 |
| F05 | Node 授权状态测试、浏览器多方案与文档切换 | 登录/退出、Session/Local、翻译、Try it out 现有流程 |
| 新适配依赖 | 固定版本的编译、运行和依赖审计 | 对应目标包消费者；不把未覆盖目标宣称为支持 |
| F08–F10 | 导出一致性、固定契约差异样本、生成客户端编译/调用 | CI 中保存可复现证据；外部 CI 未运行单列 |

每个功能先完成影响分析和定向测试，再运行受影响的公共回归。复用此前未受影响的证据；文档方案本身只做文件、引用和差异检查。缓存性能只有在生成/恢复热路径有实际变化时才做固定规模探针，不为新功能清单运行大规模资源矩阵。

实施时继续遵循 GOAL_RULES：只有可执行问题触发 Fix，Review → Fix → Review 最多三轮；缺运行时、外部 CI 未执行或第三方版本尚未验证单独记录。方案批准后再新增或修改代码，不自动提交、推送、发布或变更发布版本。

## 8. 本次确认建议

推荐批准批次 A，保留五目标及当前核心依赖主线。批次 B、C、D 暂不自动纳入。

确认时可直接指定“按推荐批次 A 实施”，或列出功能编号。若当前主要诉求是离线交付、客户端生成或替换 UI，可以调整 F08/F10/F11 的优先级，再据选定范围制定实际任务清单。
