# F07：FluentValidation 文档同步解决方案

> 这是 2026-10-26 的历史提案。当时方案待确认，尚未实施代码。后续决策见 [实施计划](fluentvalidation-plan.md) 和 [验收记录](fluentvalidation-status.md)，实际用法见 [接入说明](fluentvalidation.md)。

设计基于 Swashbuckle 7.3.2、Microsoft.OpenApi / Readers 1.6.30 和五目标框架。

## 1. 推荐方案

新增可选包 `Bing.Extensions.Swashbuckle.FluentValidation`，读取宿主显式选定的 FluentValidation 验证器，将能够静态表达的请求约束投影到 OpenAPI。主包继续保留 `netstandard2.0`、`netcoreapp3.1`、`net5.0`、`net6.0`、`net10.0`，不强依赖 FluentValidation，不升级 Swashbuckle 或 OpenAPI 对象模型。

适配包采用有限规则映射，复用现有 Swagger 生成、缓存、导出和契约检查能力。支持 Controller 与 Minimal API；生成文档时不调用 `Validate` / `ValidateAsync`，不执行条件、业务谓词或真实请求。业务接口仍由宿主调用验证器执行运行时校验。

首发重点是：常用静态规则、请求约束隔离、可定位诊断、示例和回归。完整 FluentValidation 表达式解释器、自动运行时校验框架、F11 UI 和 F12 企业认证不纳入本次。

## 2. 上游兼容性核查

以下为已发布包的声明信息，不代表已在本项目执行消费者测试。

| 候选 | 已核实的依赖要求 | 对当前项目的结论 |
| --- | --- | --- |
| MicroElements 5.7.0 | netstandard2.0；SwaggerGen `>=6.3.0 && <7.0.0` | 不满足当前 7.3.2 |
| MicroElements 6.0.0 | netstandard2.0；SwaggerGen `>=6.3.0 && <7.0.0` | 同样不满足 |
| MicroElements 6.1.1 | net8/net9；SwaggerGen `>=8.1.1` | 会改变生成器依赖，不覆盖旧目标 |
| MicroElements 7.2.2 | net8/net9 要求 SwaggerGen `>=8.1.1`；net10 要求 `>=10.2.1` | 不适用于本次保持 7.3.2 的约定 |

来源：[5.7.0](https://www.nuget.org/packages/MicroElements.Swashbuckle.FluentValidation/5.7.0)、[6.0.0](https://www.nuget.org/packages/MicroElements.Swashbuckle.FluentValidation/6.0.0)、[6.1.1](https://www.nuget.org/packages/MicroElements.Swashbuckle.FluentValidation/6.1.1)、[7.2.2](https://www.nuget.org/packages/MicroElements.Swashbuckle.FluentValidation/7.2.2)。本结论针对这些已核实版本，不声称穷尽全部历史版本。

因此，本方案选择独立适配包。MicroElements 可作为规则和测试场景的参考；不通过忽略依赖范围警告安装不匹配版本，也不复制其完整实现。

### FluentValidation 版本策略

| 消费者 | 拟验证版本 | 验证要求 |
| --- | --- | --- |
| netstandard2.0、netcoreapp3.1、net5.0、net6.0 | 11.12.0 | 五目标编译；可用旧运行时消费者；net6 完整回归 |
| net10.0，沿用 FV 11 的宿主 | 11.12.0 | 文档生成及真实 HTTP 校验 |
| net10.0，使用 FV 12 的宿主 | 12.2.0 | 独立消费者，验证公开元数据 API 和实际装载兼容性 |

FV 11.12.0 提供 netstandard2.0 资产；FV 12 的最低运行平台为 .NET 8，不能用于旧目标。[FV 11 包信息](https://www.nuget.org/packages/FluentValidation/11.12.0)、[FV 12 升级说明](https://docs.fluentvalidation.net/en/latest/upgrading-to-12.html)、[FV 12.2.0 包信息](https://www.nuget.org/packages/FluentValidation/12.2.0)。

推荐先以 FV 11.12.0 的公开 API 交集编译，在兼容性阶段验证同一适配程序集能否由 net10/FV 12.2.0 消费。只有实际消费者通过后，才为相应 TFM 声明允许 FV 12 的依赖范围；恢复成功不能替代运行验证。

若跨主版本 API/程序集兼容性未通过：保留 FV 11 适配包，再为 net10 提供薄的 FV 12 适配入口，复用内部规则投影代码。此分支只解决已复现的主版本差异，不扩大为新的通用插件框架。不得静默要求现有 net10/FV 11 宿主升级，也不得把未通过的 FV 12 组合标记为支持。

## 3. 规则支持与语义

首发只处理确定的、被选中的静态规则。字段不存在、来源不明确或规则不能准确转换时，记录诊断；不猜测字段或执行验证器来反推结果。

| FluentValidation 规则 | 拟输出 | 语义边界 |
| --- | --- | --- |
| `NotNull` | 可空引用/可空值的 `nullable=false` | 非可空值类型的 `NotNull` 不推导额外约束；字段存在性见下文 |
| 字符串 `NotEmpty` | `nullable=false`、`minLength>=1` | 空白字符串语义另外说明，不自动生成可能不等价的正则 |
| 集合 `NotEmpty` | `nullable=false`、`minItems>=1` | 不用于数值；`int.NotEmpty()` 不能被误译为 `minimum=1` |
| `Length`、`MinimumLength`、`MaximumLength`、`ExactLength` | `minLength` / `maxLength` | 只处理字符串；长度规则本身不推出非空或必填 |
| 与常量比较、`InclusiveBetween`、`ExclusiveBetween` | `minimum` / `maximum`、排他边界 | 区分整数/小数，保留负数和精度；不执行跨字段比较委托 |
| 静态 `Matches` | 已验证的公共正则子集写入 `pattern` | .NET 与 OpenAPI 正则语义存在差异；不支持的选项、动态表达式和语法跳过并诊断 |
| `EmailAddress` | 可选的 `format=email` 注解 | 显式开启；不承诺与所有客户端格式校验器等价 |
| `RuleForEach` 的静态元素规则 | 写入 `items` 的对应约束 | 不误写到集合自身；不执行 `Where` 等筛选委托 |

规则含义参照 [FluentValidation 内置验证器](https://docs.fluentvalidation.net/en/latest/built-in-validators.html)。上述映射及默认策略为本项目的设计选择。

### required 的明确约定

OpenAPI `required` 表示请求必须包含字段；FluentValidation `NotNull` 检查绑定后的属性值。默认值、属性初始化器和模型绑定可能使两者不等价。

推荐默认只保留 ApiExplorer、DataAnnotations 和手工声明已有的 required；FV 补充非空和数值/长度等约束。提供按模型或字段开启的 required 推导：宿主确认“缺少字段会绑定为空”后，才把无条件 `NotNull` / `NotEmpty` 推导为 required。示例同时展示默认模式与显式推导模式。

验证器不会自动把整个请求体设为必填。path 参数的 required 保持 OpenAPI 自身规则；嵌套 query 参数只有祖先链也满足必填条件时才允许推导为必填。

### 条件、RuleSet 与组合规则

- `When`、`Unless`、`WhenAsync` 以及含条件的规则组件：不写入无条件 Schema 约束，不执行条件。必须区分条件作用于整条规则还是单个组件。[条件规则语义](https://docs.fluentvalidation.net/en/latest/conditions.html)
- 默认只选未命名 RuleSet，和 FV 默认执行方式一致；具名 RuleSet 必须由宿主为文档操作明确选择，并说明是否同时包含默认规则。文档选择不改变接口实际调用的 RuleSet。[RuleSet 语义](https://docs.fluentvalidation.net/en/latest/rulesets.html)
- `Include`、`SetValidator`、`ChildRules`：仅在公开元数据能确定来源时自动展开；否则使用显式组合/子验证器映射。动态工厂不执行，不读取私有字段。只有注册在 DI 中、却没有接入父验证链的子验证器，不会自动作用于嵌套属性。[集合与子验证器](https://docs.fluentvalidation.net/en/latest/collections.html)
- 父属性可选时，子属性规则保留在子对象 Schema；不反向把父属性设为必填。递归模型按对象图处理；验证器组合循环报出路径。
- `Must` / `MustAsync`、`Custom`、数据库唯一性、跨字段比较、动态数值/正则和依赖规则，不作通用自动转换；提供诊断，允许宿主已有过滤器显式补充文档。[异步规则说明](https://docs.fluentvalidation.net/en/latest/async.html)
- 文件大小、文件内容检测、业务 MIME 限制不伪装成 `maxLength` 等标准字段；首发保留既有上传定义，可由宿主写明说明，独立文件规则适配后续考虑。

## 4. 接入与实现结构

### 4.1 拟定入口

下列 API 名称为待实施草案，用于说明调用方式；当前包尚无这些方法。

```csharp
builder.Services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderValidator>();

builder.Services.AddSwaggerEx(options =>
{
    // 保留当前分组、版本、枚举、多示例等配置。
});

builder.Services.AddSwaggerFluentValidation(options =>
{
    // 显式声明该请求模型使用的验证器；仅注册 IValidator<T> 不代表运行时会执行它。
    options.AddModel<CreateOrderRequest, CreateOrderValidator>();

    // 默认 false。只有确认缺省绑定语义后，才对该模型开启字段必填推导。
    options.InferRequiredFor<CreateOrderRequest>();
});
```

同时支持只注册 `AddSwaggerGen` 的宿主。适配入口幂等，不创建第二个根 ServiceProvider，不更换宿主的 SchemaGenerator，不扫描所有已加载程序集。验证器仍按宿主正常 DI 方式注册；注册入口不会自动启用 MVC 自动验证或 Minimal API 过滤器。

拟增加 `SwaggerFluentValidationOptions`、模型映射、操作选择和诊断类型。操作选择支持固定 operationId/API 元数据，表达同一 DTO 在 Create/Update 等操作上的不同验证器或 RuleSet；匹配不到或匹配歧义时给出接口定位信息。同一模型多个验证器不默认全部相交，要求明确选择或声明组合关系。

### 4.2 文档处理管线

推荐使用独立文档过滤器，分为三个内部步骤：

1. 通过 ApiExplorer 找到已配置的请求根模型及其实际绑定位置，解析对应验证器的公开规则元数据。
2. 形成与 OpenAPI 对象无关的静态约束结果，携带模型、成员、操作、RuleSet 和规则来源。
3. 将结果投影到请求 Schema、参数或表单字段，并完成冲突检查。

JSON 字段名沿用宿主 `ISerializerDataContractResolver`，遵守命名策略、`JsonPropertyName`、忽略成员和已配置转换器。Query/form 使用 ApiExplorer 的绑定名称和属性路径，不把 JSON 命名规则套给所有参数；不能唯一对应到 CLR 成员时不按字符串相似度猜测。

Schema 的响应复用是必须解决的边界：同一 CLR DTO 用于请求和响应、不同操作或不同 RuleSet 时，为受影响的请求分支生成稳定的独立 Schema 副本。保持响应和其他操作原定义；只为实际需要的分支生成副本，Schema 名稳定且冲突可诊断。`$ref`、递归模型、枚举元数据、多示例和扩展字段均需保留。

复制过程不得经普通 JSON 解析破坏已有 UInt64 精度。采用对象图复制并保留无损 OpenAPI 数值/扩展对象；只修改本次约束字段。新增请求 Schema 导致的 SDK 类型名称变化必须记录在升级说明和固定生成测试中。

过滤器应在请求/上传/示例信息形成后执行。运行时注册顺序、URL 转换和已有 `DocumentFilter` 的交互先做最小验证；不依赖“必须先访问一次 Swagger UI”初始化。

### 4.3 DI、缓存和导出

每次文档生成的规则提取使用独立 DI scope；同一 scope 内复用同一已选验证器，结束后释放。不从根容器直接解析 scoped 验证器，不关闭 `ValidateScopes`，不在静态缓存中保存验证器或其依赖。

首发同步元数据过滤器要求验证器的文档构建依赖可同步释放；纯 `IAsyncDisposable` 依赖给出定位诊断，不采用阻塞等待掩盖限制。异步业务校验仍可由宿主在真实请求中调用，因为文档管线根本不会执行验证。若需要异步专用文档构建依赖，另行验证上游异步过滤器管线后扩展。

解析规则会构造验证器，因此构造函数也必须适合文档生成；依赖当前用户、租户、时间或远程数据的规则不纳入静态缓存承诺。DI 解析失败和验证器构造异常默认报告错误，不悄悄输出缺失约束的成功文档。

静态规则在缓存写入前应用，命中缓存不重新解析；沿用当前文档隔离、失败重试和手动清理入口。配置在应用启动后固定。离线 `ExportSwaggerAsync` 经过同一生成路径，结果与在线文档一致；不为 F07 引入新的进程级缓存。

### 4.4 与现有约束的合并

- 保留已有 required、枚举、描述、示例、default、readOnly/writeOnly 和扩展信息；FV 不删除已声明的限制。
- 可同时成立的长度/数值范围取交集：更大的下界、更小的上界，正确保留排他边界。
- 交集为空时，错误列出操作、字段和冲突来源，避免发布不可满足的 Schema。
- 不同正则不拼接成一个猜测表达式。能以兼容的 `allOf` 表达时保留多条约束；否则要求显式解决，不能静默覆盖。
- 条件、动态或未支持的规则默认生成去重的日志诊断；可配置把指定诊断升级为生成错误。诊断不序列化到对外 OpenAPI，不输出请求值、Token 或业务敏感内容。

## 5. 示例交付

提供 net6/FV 11 与 net10/FV 12 两组样例，并保留 net10/FV 11 消费者验证。net10/FV 12 的交付以前述兼容性门禁通过为前提。

示例模型包含：名称长度、数量范围、价格排他下界、可选邮箱、必需地址、订单项集合；附 Create/Update RuleSet 对比。同一 DTO 复用为响应的用例展示请求约束隔离。

Controller 与 Minimal API 均显式调用 `ValidateAsync`，验证失败返回声明的 `ValidationProblemDetails`。示例不采用旧 MVC 自动验证作为跨框架统一入口；官方说明该管线不支持异步验证，也不适用于 Minimal API。[ASP.NET Core 接入说明](https://docs.fluentvalidation.net/en/latest/aspnet.html)

F07 不替宿主自动增加 400/422 响应，不覆盖已有错误响应格式。示例声明其实际返回值，并用 HTTP 测试确认“合法请求通过、非法请求被拒绝、文档约束符合已声明的投影范围”。

## 6. 实施阶段与验收

| 阶段 | 工作 | 完成标准 |
| --- | --- | --- |
| P0 兼容性小验证 | 固定版本、FV 11/12 公开元数据和程序集装载、注册顺序、Schema 复制及作用域 | 小型消费者实际生成文档；选定支持矩阵；无强制改变核心依赖、无依赖范围告警掩盖 |
| P1 基础映射 | 独立适配项目、配置入口、标量规则、命名解析、required 策略、冲突和诊断 | 针对性 xUnit 通过；独立 AddSwaggerGen 与 AddSwaggerEx 均可用 |
| P2 组合与隔离 | 已声明的子验证器/集合、RuleSet、请求 Schema 副本、参数和 multipart | 不污染响应/其他操作；未连接的子验证器和条件规则不会增加错误约束 |
| P3 集成 | 两框架样例、HTTP 校验、缓存/导出/多示例/SDK | 实际行为与文档对照通过；UInt64/扩展/示例往返不变 |
| P4 交付 | 包消费者、依赖审计、CI、README/升级说明、最终范围内复核 | 所有已承诺支持组合有证据；外部 CI 和缺运行时单列 |

必须覆盖的回归场景：

| 范围 | 用例 |
| --- | --- |
| 基础规则 | null、空字符串、空白字符串、长度两端、负数、小数、排他边界；数值 NotEmpty 不误译 |
| 字段与绑定 | camelCase/显式 JSON 名、忽略字段、只读字段、自定义转换器、默认初始化值、Query 改名与嵌套路径 |
| 条件与选择 | When/Unless/WhenAsync、单组件条件、具名/默认 RuleSet、同类型多验证器歧义、依赖规则、未知规则诊断 |
| 嵌套与集合 | 父可选/子必填、RuleForEach 元素约束、显式子映射、未接入子验证器、递归模型和组合循环 |
| 隔离与合并 | 同 DTO 请求/响应复用、不同操作的 RuleSet、DataAnnotations 与 FV 交集、矛盾范围、手工 Schema 和多个 pattern |
| DI 与安全 | scoped 释放、并发生成不共享实例、构造异常定位；文档生成期间业务谓词/异步规则/条件调用次数为零 |
| 框架与协议 | net6/net10 MVC/Minimal 混合；multipart 可选文件及普通字段；JSON/YAML、Swagger 2 兼容输出 |
| 既有能力 | 缓存命中/失败重试/独立文档、离线导出、大整数、枚举扩展、多示例；生成客户端编译与真实请求 |
| 包与依赖 | 适配包五目标编译及包消费者；不安装适配包时主包依赖不包含 FV；审计无新增 High/Critical |

验证顺序为定向测试 → 受影响集成 → 五目标构建/打包与现代框架完整回归。浏览器只覆盖新增验证示例及已有授权/上传交互。缓存算法未修改时复用性能证据；仅当实现改变生成/恢复热路径且有性能问题时做固定小型探针。

计划在现有 GitHub Actions 中增加独立适配验证任务，按 FV 主版本区分结果；如缺失 .NET 5 运行时或未执行远程 CI，分别记录。保持 GOAL_RULES 的最多三轮 Review → Fix → Review，只修复明确可执行问题。

## 7. 确认本方案时采用的默认选择

1. 独立可选适配包，核心五目标和现有生成器版本保持不变。
2. FV 11 为编译基线，net10/FV 12 为首阶段必须核验的消费组合；不能通过时采用明确的版本适配分支。
3. 只投影显式选择的请求验证规则；响应和未选操作保留原定义。
4. 默认不从 NotNull/NotEmpty 推导字段存在性；提供显式开启的 required 推导。
5. 默认跳过条件/动态/不可表达规则并报告诊断；冲突与配置错误阻止生成。
6. 宿主负责真实校验与错误响应；本次不引入自动校验中间件。

本轮交付到此为止：方案文档及已核实的上游依赖信息。实现前再保存 F07 执行状态与实际兼容性证据；不自动提交、推送、发布或修改已有项目版本号。
