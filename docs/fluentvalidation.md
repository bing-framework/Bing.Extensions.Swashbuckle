# FluentValidation 接入

`Bing.Extensions.Swashbuckle.FluentValidation` 是可选适配包。它只把宿主显式选择的静态 FluentValidation 规则投影到 OpenAPI 请求 Schema，不会替接口执行校验，也不会自动启用 MVC 验证管线。Controller 和 Minimal API 都应在真实请求中显式调用 `ValidateAsync`，并声明实际返回的 `ValidationProblemDetails`。

## 最小接入

先添加可选包：

```powershell
dotnet add package Bing.Extensions.Swashbuckle.FluentValidation
```

```csharp
builder.Services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderValidator>();

builder.Services.AddSwaggerEx(options =>
{
    options.AddSwaggerGenAction = swagger => swagger.ShowEnumMetadata();
});

builder.Services.AddSwaggerFluentValidation(options =>
{
    options.AddModel<CreateOrderRequest, CreateOrderValidator>();
    options.SelectOperation = context => context.OperationId switch
    {
        "UpdateOrder" => SwaggerValidationSelection.For<UpdateOrderValidator>("Update"),
        "CreateOrder" => SwaggerValidationSelection.For<CreateOrderValidator>(),
        _ => null
    };
});
```

也可只使用 `AddSwaggerGen`；验证器由宿主 DI 注册。操作选择基于稳定的 `operationId`、ApiDescription 和绑定参数，不根据 URL 字符串模糊匹配。对选中的验证器及规则集，默认规则选择和真实的 `ValidateAsync` 调用必须一致。`For<TValidator>()` 选择默认未命名规则；具名规则集只选该规则集，需显式调用 `.WithDefaultRules()` 才会同时包含默认规则。

同一请求类型有多个规则集时，可以在 `SelectOperation` 中分别选择。需要把多个同类型验证器的约束取交集时，可用 `.And<OtherValidator>()` 明确组合。映射到任一请求根都必须通过 `AddModel<TModel,TValidator>()` 或操作回调显式完成。

## 支持范围

| FluentValidation 规则 | OpenAPI 投影 | 边界 |
| --- | --- | --- |
| 可空属性上的 `NotNull` | `nullable: false` | 默认不推导字段必须出现在 JSON 对象中 |
| 字符串 `NotEmpty` | 非空约束与 `minLength` 子集 | FluentValidation 也拒绝空白字符；OpenAPI `minLength` 不能表达这一点，文档会带固定说明 |
| 集合 `NotEmpty` | `nullable: false`、`minItems: 1` | 数值 `NotEmpty` 不会错误转换成 `minimum: 1` |
| `Length`、`MinimumLength`、`MaximumLength` | 字符串长度上下界 | 动态长度回调不会投影 |
| 常量数值比较、`InclusiveBetween`、`ExclusiveBetween` | `minimum`、`maximum` 及排他边界 | 跨字段或动态委托不投影 |
| `RuleForEach` 元素规则 | 对应 `items` Schema | `Where`、`WhereAsync` 过滤会跳过并报告诊断 |
| `EmailAddress` | 可选 `format: email` 注解 | 默认关闭；该注解不等价于服务端验证器 |
| `Matches` | 默认不生成 `pattern`，报告 `REGEX_METADATA` | FV 的公开 Regex 元数据不包含 `RegexOptions`，因此不能自动判断 .NET 与 OpenAPI 正则语义相同 |

正则只有在宿主确认运行时选项及 ECMAScript 行为可移植、且配置表达式与所选验证器完全一致时才可投影：

```csharp
options.UsePortablePatternFor<Address, AddressValidator>(x => x.PostalCode, "^[A-Z0-9]{5,10}$");
```

该入口只接受适配器记录的简单 ASCII 正则子集。它不是对所有静态 `Matches` 的自动支持。配置与实际 `Matches` 表达式不一致时仍会报告 `REGEX_METADATA`。

`When`、`Unless`、异步条件、组件条件、`DependentRules`、业务谓词、动态比较、无法映射的成员及不明确的子验证器都会被跳过并报告诊断。文档生成不会执行 `Validate`、`ValidateAsync`、条件委托或业务代码。

## 子对象、集合与 RuleSet

已注册在 DI 中的子验证器不代表父验证器实际调用了它。若父验证器使用静态 `SetValidator` 或 `RuleForEach(...).SetValidator(...)`，需同时声明对应关系：

```csharp
options.AddChild<OrderRequest, OrderValidator, Address, AddressValidator>(x => x.Address!);
options.AddCollectionChild<OrderRequest, OrderValidator, LineItem, LineItemValidator>(x => x.Items!);
```

同模型的 `Include` 组合可显式声明：

```csharp
options.Include<OrderRequest, OrderValidator, SharedOrderValidator>();
```

适配器只读取 FluentValidation 的公开元数据，不调用 `GetValidator`、validator factory、`Validate` 或 `ValidateAsync`。如果 `IChildValidatorAdaptor.ValidatorType` 是接口或抽象类型，适配器无法确认实际子验证器，显式关系也会以 `UNSAFE_COMPOSITION` 拒绝遍历。

公开元数据无法区分 `SetValidator(new ChildValidator())` 与 `SetValidator(_ => new ChildValidator())`：两者都只显示具体的 `ChildValidator` 类型。因而显式 `AddChild`、`AddCollectionChild` 或 `Include` 是宿主对所选 RuleSet 下静态、无条件关系的保证，不是适配器执行 factory 后作出的证明。不要为会按输入选择不同规则的 factory 声明静态映射；若使用返回同一具体类型的 factory，宿主仍须确保其实际规则与映射一致。条件连接、`ChildRules` 和 `Where` 筛选也不能通过显式映射绕过限制。可选父对象和集合保持可选，子规则不会反向要求父对象存在。

### Required

默认不会把 FluentValidation 的 `NotNull` / `NotEmpty` 推导成 OpenAPI 对象的 `required` 字段。属性初始化器、默认值及模型绑定可能让“缺失字段”和“绑定后为 null”含义不同。宿主确认缺省字段确实会绑定为 null 后，才可显式启用：

```csharp
options.InferRequiredFor<CreateOrderRequest>(x => x.CustomerId);
// 或对该模型所有符合条件的属性开启：
options.InferRequiredFor<CreateOrderRequest>();
```

`required` 表示请求必须包含字段，`nullable: false` 表示该字段不能为 null；两者不是同一件事。

## 诊断

诊断通过 `OnDiagnostic` 回调接收并在文档生成日志中记录，不会写进对外 OpenAPI，也不包含请求值。可将指定代码升级为生成错误：

```csharp
options.OnDiagnostic = diagnostic => logger.LogWarning("Swagger validation projection: {Diagnostic}", diagnostic);
options.Errors.Add("REGEX_METADATA");
```

常见代码包括：

| 代码 | 含义 |
| --- | --- |
| `CONDITIONAL_RULE` | 规则或组件含条件 |
| `DEPENDENT_RULE` | 存在依赖规则，依赖规则本身不推导 |
| `COLLECTION_FILTER` | 集合规则含同步或异步筛选 |
| `CHILD_MAPPING_REQUIRED` | 子验证器或 `Include` 关系需显式声明 |
| `REGEX_METADATA` | `Matches` 缺少明确的可移植模式声明 |
| `UNSUPPORTED_RULE` | 规则不属于静态支持子集 |
| `UNMAPPED_MEMBER`、`UNMAPPED_BINDING` | CLR 成员无法唯一映射到序列化成员或绑定参数 |
| `SERIALIZATION_SHAPE` | 序列化类型与约束类型不兼容 |
| `UNSAFE_COMPOSITION` | 显式子关系在选定规则集下无法确认安全 |
| `SCOPE_DISPOSAL` | 文档构建依赖不能同步释放 |

具体诊断集合随选中的规则和绑定方式变化。启用 `Errors` 前应先在当前文档生成路径观察诊断，并确认所选 API 没有不可投影的规则。

## 生命周期与限制

每次文档生成使用单独的 DI scope，并在该 scope 中复用已选验证器；Schema 投影发生在 OpenAPI 缓存写入前，离线导出走同一生成路径。适配器要求验证器构造及其依赖适用于同步文档生成和同步释放。不要在验证器构造时读取当前用户、租户、请求值、时钟、远程数据或数据库状态来生成静态文档约束。

适配器不运行 MVC 自动验证，不增加 HTTP 过滤器，也不自动决定 400 或 422。请求处理代码应按文档选择相同验证器和 RuleSet，并明确将失败映射为实际的 `ValidationProblemDetails`。框架支持异步业务校验；这里仅限制文档生成期间读取同步公开元数据。

文件大小、内容嗅探、MIME 检查等业务规则不会伪装成通用字符串或集合约束。文件字段应通过现有 `SwaggerUpload` 上传定义表达，运行时校验仍由宿主实现。

.NET 10 原生 `IFormFile` 绑定已生成文件 Schema 时，不要再为同一字段叠加 `SwaggerUpload`；否则 `allOf` 和顶层属性可能重复声明字段，影响客户端生成。自定义 JSON 转换器改变对象形状时，宿主需像普通 Swashbuckle 接入一样提供对应的 `MapType`/Schema 配置；无法对应的 CLR 属性会报告诊断。

## 示例项目

仓库的 [FluentValidation 示例](../samples/Bing.Samples.FluentValidation/) 同时目标为 net6 和 net10。它覆盖 Controller 与 Minimal API、Create 默认规则、Update 具名 RuleSet、共享请求/响应 DTO、可选子对象和集合、`ulong.MaxValue` 枚举、多示例以及含可选文件和 note 的 multipart 表单。

示例中的 `AddSwaggerEx`、Bearer 映射、Session Token 存储、命名示例和规则映射可直接参考 [Program.cs](../samples/Bing.Samples.FluentValidation/Program.cs)。

```powershell
dotnet run --project samples/Bing.Samples.FluentValidation/Bing.Samples.FluentValidation.csproj -f net10.0
```

打开 `/docs`，Swagger UI 登录使用 `swagger` / `swagger-demo`，业务 Bearer 授权使用 `demo-token`。两组凭据仅供本地演示，不能用于生产。net6 Minimal API 上传通过 `HttpRequest.ReadFormAsync` 读取；net10 使用 `[FromForm]`，并显式调用 `DisableAntiforgery()`，因为示例请求使用 Bearer 凭据。

离线导出命令会初始化同一套 ApiExplorer 和 Swagger 生成管线，但不会绑定监听端口：

```powershell
dotnet run --project samples/Bing.Samples.FluentValidation/Bing.Samples.FluentValidation.csproj -f net10.0 -- --export-openapi artifacts/openapi/fluentvalidation
```

输出相对路径以示例进程的工作目录为基准；仓库脚本使用绝对输出路径，避免 `dotnet run` 切换目录造成歧义。

## 版本与升级

| 目标框架 | 示例 FluentValidation 版本 | 说明 |
| --- | --- | --- |
| netstandard2.0、netcoreapp3.1、net5.0、net6.0 | 11.12.0 | 适配器旧目标使用 FluentValidation 11 API 兼容范围 |
| net8.0、net9.0、net10.0 | 11.12.0 或 12.2.0 | net9.0 复用 net8.0 适配程序集，宿主可直接引用 FV 12 |

适配器在 .NET 8 及以上识别带键的服务注册。查找默认验证器时会跳过带键注册，避免覆盖普通注册。

安装适配包后，显式注册 `IValidator<T>` 并调用 `AddSwaggerFluentValidation`；仅安装包或仅注册验证器不会自动把规则写入文档。已有 MVC 自动验证、Minimal API 验证、缓存与导出配置仍由宿主负责。把默认规则集用于 Create、具名规则集用于 Update 时，运行时 `ValidateAsync` 与 `SelectOperation` 必须保持一致。默认 Required 推导关闭；旧文档中若依赖自动推导字段必填，应先核对其 JSON 缺失字段绑定行为，再逐字段启用 `InferRequiredFor`。

`Matches` 规则现在默认产生 `REGEX_METADATA` 诊断，不再凭静态表达式推断等价性。宿主需审查 `RegexOptions` 和目标客户端语义后，才使用 `UsePortablePatternFor` 声明可移植模式。对规则支持范围以外的校验，应通过宿主现有 Schema/Operation filter 补充文档。

适配器可能为请求约束创建操作专属 Schema 副本。同一 DTO 同时作为请求和响应时，生成客户端可能出现新的请求 Schema 类型名；重新生成并检查 SDK diff。JavaScript/TypeScript `number` 无法精确表达所有 `ulong` 数值，尤其 `ulong.MaxValue`；需要无损传输时应为客户端使用字符串/BigInt 定制类型和序列化，不能假设标准生成器的 `number` 保留所有位。

本批确认 NSwag 14.7.1 会把含 `ulong.MaxValue` 的数值枚举生成为 C# `long`，完整生成结果编译报 CS0266。这是工具限制，不能据此修改公开文档的精确数值。`eng/verify-fluentvalidation-sdk.ps1` 保留完整生成结果于 `sdk-full`，另建仅排除该超范围枚举成员的 `sdk-fixture`，验证其余请求约束、独立 DTO 的 C# net6/net10 与 TypeScript 编译；该冒烟测试不代表完整 UInt64 客户端支持。

## 本地验证

```powershell
dotnet test tests/Bing.Extensions.Swashbuckle.FluentValidation.Tests -c Release
dotnet test tests/Bing.Extensions.Swashbuckle.FluentValidation12.Tests -c Release
dotnet build samples/Bing.Samples.FluentValidation -c Release
node tests/browser/fluentvalidation.cjs net6.0
node tests/browser/fluentvalidation.cjs net10.0
dotnet samples/Bing.Samples.FluentValidation/bin/Release/net10.0/Bing.Samples.FluentValidation.dll --export-openapi "$pwd/artifacts/fluentvalidation/openapi"
./eng/verify-fluentvalidation-sdk.ps1
```

浏览器依赖沿用 `tests/browser` 的 npm lockfile（首次执行 `npm ci`、`npx playwright install chromium`）。打包后使用 `eng/verify-fluentvalidation-consumer.ps1` 指定 `-Framework` 和 `-FluentValidationVersion` 验证真实包引用。六目标构建、FV 主版本测试和旧运行时消费者由独立 [CI workflow](../.github/workflows/fluentvalidation.yml) 报告；本地证据及尚未执行的外部门禁见 [执行状态](fluentvalidation-status.md)。
