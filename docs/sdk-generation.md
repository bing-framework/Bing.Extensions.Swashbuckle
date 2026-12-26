# C# / TypeScript SDK 生成与调用

需要在项目构建时自动导出、检查并生成客户端时，参见 [MSBuild 接入指南](msbuild.md)。

F10 提供仓库级工具配置与消费者示例。从导出的 OpenAPI 生成 HTTP 客户端、DTO、枚举；不向核心 NuGet 包加入 NSwag 或 TypeScript 依赖。Swashbuckle 7.3.2 和 OpenAPI/Readers 1.6.30 保持不变。

## 一键验证

需要 PowerShell 7、.NET 10 SDK、.NET 6 运行时及 Node 22/npm。从仓库根目录运行：

```powershell
./eng/verify-sdk.ps1
```

脚本构建并离线导出 .NET 10 示例，生成两种客户端，再编译 C# net6/net10 和 TypeScript。随后临时启动本地 Kestrel，通过生成的方法进行真实 HTTP 调用，完成后停止服务。首次运行从 NuGet/npm 安装工具，需要网络。

工具固定为 NSwag.ConsoleCore **14.7.1**、TypeScript **5.9.3**、`@types/node` **22.19.7**；npm 使用 lockfile，执行 high 级依赖审计。NSwag 与原枚举冒烟测试共用 `artifacts/tools/nswag`。GitHub Actions 的 `client-sdk` job 运行同一入口。

当前示例的四个非空文档共 14 个操作，生成四个 C# 文件和四个 TypeScript 模块。两个空文档在清单中记录为 `SKIPPED_EMPTY`。

| 位置 | 内容 |
| --- | --- |
| `artifacts/sdk/openapi` | 六个分组版本的原始导出文档 |
| `artifacts/sdk/csharp` | 每个文档独立 `Bing.Generated.<文档标识>` 命名空间 |
| `artifacts/sdk/typescript` | 每个文档独立模块，导出 `ApiClient` 及 DTO |
| `artifacts/sdk/configuration` | 展开绝对路径后的 NSwag 配置，便于复现 |
| `artifacts/sdk/manifest.json` | 生成成功/失败状态、文档、操作数、代码路径 |
| `artifacts/sdk/http` | 服务日志及三个消费者的调用结果 |
| `artifacts/sdk/generation-tests` | 生成器错误输入与 multipart 回归证据 |

## 对自己的文档生成客户端

输入目录放 JSON 格式的 OpenAPI 3.0.x、3.1.x 或 Swagger 2.0。3.1 支持范围见下表。YAML 先通过导出功能同时输出 JSON。文档文件名为 `openapi-<文档名>.json`，也可直接使用 `<文档名>.json`。

```powershell
./eng/generate-clients.ps1 -InputDirectory artifacts/my-openapi -OutputDirectory artifacts/my-sdk
# 只生成指定文档；不同子集使用不同输出目录更便于保留：
./eng/generate-clients.ps1 -InputDirectory artifacts/my-openapi -OutputDirectory artifacts/my-sdk-v1 -DocumentNames Demov1,Minimalv1
```

每个操作必须有稳定且在文档内唯一的 `operationId`。脚本提前拒绝空/重复 ID（忽略大小写）、文档标识碰撞和不存在的文档选择，错误包含文档或路由。Controller 使用具名路由，Minimal API 使用 `WithName`；示例 `Program.cs` 演示 `CustomOperationIds` 注册。

输出目录下的 `csharp`、`typescript`、`configuration` 由生成器独占，不要放手写代码。每次成功生成会替换这三个目录，清除删除、变空或未选中文档的旧代码。输入校验或 NSwag 生成失败时，已有代码保留，`manifest.json` 标记 `FAIL`；调用方必须检查进程退出码和清单状态。三个目录的替换不提供文件系统事务，也不支持多个进程同时写入同一输出目录。

修改 `eng/sdk/client.nswag.json` 调整代码生成配置，并通过自己的编译和消费者测试验证。不要直接修改 `artifacts` 中的代码。不同文档有同名模型时保留独立模块/命名空间，不自动合并它们。

### 定位生成失败

命令行和 MSBuild 使用同一份 `manifest.json`。失败时，`error` 保留可直接显示的说明，`failure` 提供构建脚本可以读取的字段。例如，某个响应字段使用了不允许任何值的 Schema，清单中会包含以下信息。

```json
{
  "status": "FAIL",
  "failure": {
    "stage": "preflight",
    "document": "openapi-Orders.json",
    "method": "GET",
    "path": "/orders/{id}",
    "operationId": "GetOrder",
    "location": "#/paths/~1orders~1{id}/get/responses/200/content/application~1json/schema/properties/amount",
    "reason": "false schema permits no value."
  }
}
```

`stage` 区分输入选择（`selection`）、预检查（`preflight`）、工具准备（`tool`）、代码生成（`generation`）和本地目录替换（`publish`）。`location` 使用 JSON Pointer 的字段转义，斜杠写成 `~1`，波浪号写成 `~0`。共享组件无法确定唯一调用操作时只标注组件位置。NSwag 进程失败时，`reason` 记录异常摘要或退出码，完整堆栈留在构建日志中。成功重试后清单不再包含 `failure`。

## OpenAPI 3.1 支持范围

第七阶段提供了 [3.1 兼容性预检查](../eng/sdk/ConvertTo-Sdk31Input.ps1)。使用现有生成命令，无需改写版本号或额外开关。用仓库里的[样本](../tests/sdk/openapi-Values31.json)即可生成两个客户端。

```powershell
./eng/generate-clients.ps1 -InputDirectory tests/sdk -DocumentNames Values31 -OutputDirectory artifacts/values-sdk
```

| JSON Schema | C# | TypeScript |
| --- | --- | --- |
| `type: ["null", "string"]` | 可空字符串 | string 或 null |
| `type: ["integer", "string", "null"]` | 包装类型保留原始 JsonElement，读取时检查类型 | number、string 或 null 的联合 |
| `type: ["boolean", "string"]` 作为数组元素 | 每个元素独立检查 | 布尔或字符串数组元素 |
| 布尔 Schema `true` | 接受任意 JSON，包括 null | unknown |
| `const` 或单值 `enum` | 反序列化与构造时检查常量 | 对应字面量类型 |
| `additionalProperties: false` | 保留对象的附加属性设置 | 不额外生成任意键索引 |
| 命名对象的 `allOf` 单继承 | 派生类继承基类的公共属性 | 派生接口通过 `extends` 保留公共字段 |
| 带显式映射的对象分支 | 继承和判别转换器 | 按判别字段缩窄 |
| `oneOf` 响应中的 `allOf` 子类 | 返回基类，实际对象为映射的子类 | 返回判别联合，可用 `instanceof` 判断子类 |
| 带显式映射的多态 JSON 请求 | 子类自动填写标签，序列化时检查一致性 | 新建子类自动填写标签，普通对象显式提供标签 |

在 [OpenAPI 3.1](https://spec.openapis.org/oas/v3.1.1.html#schema-object) 中，布尔 Schema `false` 不允许任何实例，不能将它解释为普通布尔字段。生成器在调用 NSwag 前拒绝此类值位置，`{"const":false}` 则表示只允许布尔值 false。常量与单值枚举的对应关系见 [JSON Schema 2020-12](https://json-schema.org/draft/2020-12/json-schema-validation#section-6.1.3)。

### 使用生成的值类型

下例使用 Values31 客户端收到的 `SampleValue`。C# 可以用 `JsonSerializer.SerializeToElement` 构造联合值，读取时按 `ValueKind` 区分实际分支。

```csharp
using System.Text.Json;
using Bing.Generated.Values31;

static async Task<string> EchoAsync(ApiClient client, SampleValue request)
{
    request.Value = new SdkValue(JsonSerializer.SerializeToElement("0042"));
    var response = await client.EchoValueAsync(request);
    return response.Value.Value.GetRawText();
}
```

```typescript
const result = await client.echoValue({
  value: "0042", state: "approved", code: "A", enabled: true,
  extra: { trace: [1, null] }, steps: [true, "done"]
});
if (typeof result.value === "string") console.log(result.value);
```

C# 可选包装属性未设置时不发送，显式的 JSON null 通过值对象保留。包装类型通过 `Value` 属性提供原始 JSON。如果模型本身名为 `Value`，则使用 `Element`，避免 C# 成员与类型同名。构造和读取联合值时检查整数的小数位和指数，保留原始数字文本。

TypeScript 的约束在编译时生效，Fetch 不对任意服务端 JSON 做完整校验。JavaScript `number` 仍有精度限制，精确大数请沿用专项数值 SDK。

### allOf 单继承

[通知样本](../tests/sdk/openapi-Notices31.json)有两个具体的请求和响应模型。`EmailNotice` 把 `Subject` 放在与 `allOf` 同级的 `properties` 中，`SmsNotice` 把 `Number` 和 `Receipt` 放在 `allOf` 内的对象中。两者都继承 `Notice` 的 `Id` 和 `Kind`。生成后可把两种通知直接赋给 C# 或 TypeScript 的 `Notice` 变量。

```powershell
./eng/generate-clients.ps1 -InputDirectory tests/sdk -DocumentNames Notices31 -OutputDirectory artifacts/notices-sdk
```

每层使用一个指向本地 `components/schemas` 的基类引用，可再包含一个内联对象。允许多级单继承和普通字段自引用。多个基类、循环继承、普通字段重复声明或 `additionalProperties: false` 阻止另一层添加字段时，生成器会在调用 NSwag 前报告冲突。

### oneOf 与 allOf 多态响应

[通知接口](../tests/sdk/openapi-Dispatch31.json)的同一个操作可以返回邮件或短信。OpenAPI 3.0 和 3.1 均使用现有生成命令。

```powershell
./eng/generate-clients.ps1 -InputDirectory tests/sdk -DocumentNames Dispatch31 -OutputDirectory artifacts/dispatch-sdk
```

成功响应的 `oneOf` 可以直接写在响应中，也可以引用具名模型。各分支通过 `allOf` 引用同一个本地基类。基类声明字符串判别字段，基类或 `oneOf` 上的 `discriminator.mapping` 将每个标签对应到一个分支。子类可用匹配的 `const` 或单值 `enum` 收窄标签。映射缺失或冲突时，生成器会报告出错位置并保留上次生成的客户端。

C# 的返回类型是 `Notice`。System.Text.Json 根据响应中的 `Kind` 创建具体实例，保留基类和子类字段。

```csharp
var notice = await client.GetNoticeAsync("email");
if (notice is EmailNotice email)
    Console.WriteLine(email.Subject);
```

TypeScript 的返回类型是 `Promise<EmailNotice | SmsNotice>`。可按 `Kind` 缩窄类型，也可使用 `instanceof SmsNotice`。

```typescript
const notice = await client.getNotice("sms");
if (notice.Kind === "sms") console.log(notice.Number);
```

两种客户端只认映射中的 `email` 和 `sms`，不根据请求参数、分支顺序或类名猜测。成功响应缺少 `Kind` 或标签未知时，C# 客户端抛出包含 `JsonException` 的 `ApiException`，TypeScript 抛出 `TypeError`。非成功状态的处理见 [HTTP 错误响应](#http-错误响应)。

### 多态数组、分页和嵌套对象

同一份 [Dispatch31 样本](../tests/sdk/openapi-Dispatch31.json) 还提供通知列表和分页查询。数组元素与对象属性可以直接声明 `oneOf`，也可以引用具名联合或带显式映射的基类。仅提供列表的服务无需额外定义单条查询。分页对象按普通 DTO 处理，字段名无需固定为 `Items`。

```csharp
var page = await client.GetNoticePageAsync("mixed");
foreach (var item in page.Items)
    if (item is EmailNotice email)
        Console.WriteLine(email.Subject);
if (page.Summary.Latest is SmsNotice sms)
    Console.WriteLine(sms.Number);
```

```typescript
const batch = await client.getNotices("mixed");
const page = await client.getNoticePage("mixed");
if (batch[0] instanceof EmailNotice) console.log(batch[0].Subject);
const latest = page.Summary.Latest;
if (latest.Kind === "sms") console.log(latest.Number);
```

生成器只转换契约声明的多态位置。普通对象上的同名 `Kind`、分页总数、空数组、可空的历史列表和缺省属性保持原有语义。任一通知对象缺少标签或使用未知标签，整个请求会按单条响应的规则报错。运行 `./eng/verify-native-openapi.ps1` 可验证两种客户端的 HTTP 行为。

### 多态请求序列化

[Dispatch31 样本](../tests/sdk/openapi-Dispatch31.json)提供单条、批量和分页回显操作。客户端按 `discriminator.mapping` 为新建的子类填写标签，保留基类和子类字段。以下两个调用都会发出带有 `"Kind":"email"` 和 `"Kind":"sms"` 的数组。

```csharp
var mail = new EmailNotice { Id = 51, Subject = "提醒" };
var sms = new SmsNotice { Id = 52, Number = "0052" };
var result = await client.EchoNoticesAsync(new Notice[] { mail, sms });
```

```typescript
const mail = Object.assign(new EmailNotice(), { Id: 51, Subject: "提醒" });
const sms: SmsNotice = { Id: 52, Kind: "sms", Number: "0052" };
const result = await client.echoNotices([mail, sms]);
```

- C# 使用 System.Text.Json。直接发送基类实例、子类标签与映射冲突或 `AdditionalProperties` 重复提供标签时，序列化会抛出 `JsonException`。
- TypeScript 在调用 Fetch 前检查标签，遇到缺失、未知或与实例类型冲突的标签时抛出 `TypeError`。普通对象需要显式提供标签，客户端不会根据 `Subject`、`Number` 等业务字段猜测类型，也不会改写传入的对象。
- JSON 请求体可引用 `components/requestBodies`，也可以内联声明 `oneOf`。数组、对象属性和子类中的嵌套通知沿契约声明的位置检查。基类判别字段若声明字符串枚举，必须允许映射里的所有标签。

这些规则适用于带显式字符串映射和共同 `allOf` 基类的 SDK 模型。服务端如需接收多态参数，仍需按自身框架配置绑定。

### 生成边界

- 多类型联合覆盖 JSON 正文中的 string、integer、number、boolean 和 null。常量覆盖字符串、布尔、null 与 JavaScript 安全整数。对象或数组参与的多类型联合、带 format 的多类型联合、复合常量、浮点常量和超出安全整数范围的常量会中止生成。
- 自定义值类型不用于路径、查询、Header 或非 JSON 媒体参数。外部 Schema 引用、无显式判别映射的 oneOf/anyOf、单继承以外的 allOf、prefixItems、部分高级 JSON Schema 关键字和 Webhook 不在本阶段支持范围。预检查关注代码生成语义，规范检查仍由 Spectral 负责。
- 预检查失败时，清单包含输入文件和出错位置。例如 `openapi-Values31.json #/components/schemas/SampleValue/properties/value`。所有选中文档预检查通过后才调用 NSwag，生成失败时保留上一轮客户端。
- C# 包装类型和 TypeScript 别名来自同一份内存映射。生成后只需引用对应的 `.cs` 和 `.ts` 文件。手动重放 NSwag 时保留 configuration 下的两份配置、`*.unions.ts` 和生成的 `*.csharp/`、`*.typescript/` 模板目录，路径以本次生成目录为准。

## C# 调用

将需要的 `.cs` 文件编译到自己的项目。本批在 net6/net10 验证，使用 `System.Text.Json`，无需在消费者中引用 NSwag 或核心扩展库。

```csharp
using System.Net.Http.Headers;
using Bing.Generated.Demov1;

using var http = new HttpClient { BaseAddress = new Uri("https://your-api.example/") };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
var client = new ApiClient(http);
var page = await client.SdkListItemsAsync(page: 1, pageSize: 10);
var echo = await client.DemoEchoAsync(api_key: queryKey);

try { await client.SdkGetItemAsync(-1); }
catch (ApiException<SdkError> error) when (error.StatusCode == 404)
{
    Console.WriteLine(error.Result.Code);
}
```

`BaseAddress` 应以 `/` 结束，包括部署 PathBase，例如 `https://host.example/tenant/`。客户端不释放宿主传入的 HttpClient；应用可以使用 `IHttpClientFactory`、DelegatingHandler 或生成的 partial 扩展点管理动态 Token、超时和重试。本批没有替业务实现凭据刷新或重试策略。[NSwag C# 客户端设置](https://github.com/RicoSuter/NSwag/wiki/CSharpClientGenerator)

multipart 使用生成的 `FileParameter`，流由调用方按正常生命周期管理。可选文件/文本字段可以省略；消费者覆盖只传文件、只传 note 及同时传入的场景。

## TypeScript 调用

使用 Fetch 模板，DTO 为 interface，日期映射 string。浏览器可以使用默认 `window.fetch`；Node 22 必须传入 Fetch 对象：

```typescript
import { ApiClient } from "./generated/Demov1";

const client = new ApiClient("https://your-api.example", {
  fetch: async (url, init) => {
    const headers = new Headers(init?.headers);
    headers.set("Authorization", `Bearer ${token}`);
    return globalThis.fetch(url, { ...init, headers });
  }
});
const page = await client.sdkListItems(1, 10);
const echo = await client.demoEcho(queryKey);
await client.demoUpload({ data: new Blob(["content"]), fileName: "sample.txt" }, "note");
await client.demoUpload(undefined, "note only");
```

base URL 不带结尾 `/`；若部署在 PathBase 下，传 `https://host.example/tenant`。示例 Fetch 包装保留原有 headers/body 等选项，multipart 不手写 `Content-Type`，由 Fetch 生成边界。

## HTTP 错误响应

通用 SDK 在收到 HTTP 错误时抛出生成模块中的 `ApiException`。**升级 TypeScript 客户端时需要调整 catch 分支**。以前直接捕获的 `SdkError` 等 DTO 现在位于 `error.result`。断网、取消和请求发送前的参数检查仍沿用各自的异常。

| 读取内容 | C# | TypeScript Fetch |
| --- | --- | --- |
| 实际 HTTP 状态 | `error.StatusCode` | `error.status` |
| 响应头 | `error.Headers`，键忽略大小写 | `error.headers`，按 Fetch 的小写键访问 |
| 解码后的原始正文 | `error.Response` | `error.response` |
| 已声明的错误模型 | `ApiException<T>.Result` | `error.result`，使用前检查字段或子类 |
| JSON 或判别字段解析失败 | `error.InnerException` | `error.cause` |

例如，以下代码处理示例 API 的 404。其他异常继续交给调用方。

```typescript
import { ApiException } from "./generated/Demov1";

try {
  await client.sdkGetItem(-1);
} catch (error) {
  if (!(error instanceof ApiException) || error.status !== 404) throw error;
  const problem: unknown = error.result;
  if (!problem || typeof problem !== "object" || !("code" in problem) ||
      typeof problem.code !== "string") throw error;
  console.log(problem.code);
}
```

- 按 OpenAPI 的状态码或 `default` 声明读取 JSON 错误。支持 `application/problem+json` 等 `+json` 媒体类型。缺少 Content-Type 时沿用契约。业务判断使用 HTTP 状态码，`ProblemDetails.status` 保留服务端写入的值。验证错误可从 C# 的 `Result.Errors["page"]` 或 TypeScript 的 `result.errors.page` 读取。
- [错误样本](../tests/sdk/openapi-Errors31.json)的 409 使用显式判别映射。C# 捕获 `ApiException<DeliveryProblem>` 后可用 `error.Result is QuotaProblem`，TypeScript 用 `error.result instanceof QuotaProblem`。遇到未知标签或损坏的 JSON 时，异常仍保留原文和解析失败原因。
- 对空 JSON 正文、实际返回非 JSON 的代理错误，或没有匹配声明的错误，只读取 HTTP 信息和原文。明确声明的 `text/plain` 字符串仍按文本返回。C# 默认继续按流读取成功响应，仅错误响应需要保留完整正文。正文可能包含个人信息，记录日志前请按业务要求脱敏。

运行 `./eng/verify-native-openapi.ps1` 验证 [C#](../tests/NativeSdkConsumer/ErrorResponses.cs) 和 [TypeScript](../tests/SdkConsumer.TypeScript/errors31.ts) 对同一组 Kestrel 响应的处理。示例 API 的业务错误和验证错误另由 `./eng/verify-sdk.ps1` 覆盖。

## 授权、表单与数值边界

- SDK 使用业务 API 凭据，不需要 Swagger 文档登录 Cookie。示例中 Bearer 和 Query API Key 的 AND 要求会真实验证；缺少全部凭据返回 401，已有一个有效身份但不满足双方案策略返回 403。
- 安全定义本身不会自动获得或刷新 Token。Header 可通过 HttpClient/Fetch 注入；示例 Query Key 同时为显式操作参数。未暴露为参数的 Query Key、Cookie 或 OAuth 流程需要宿主自己的传输适配；不把所有方案转换为 Bearer。
- `eng/sdk/templates` 保留 MIT 许可的 NSwag 14.7.1 模板覆盖。上游 multipart 校验混用了 nullable/required，且从 OpenAPI 3 属性构造参数时漏传 required；覆盖同时检查参数及 schema 属性的 required，允许省略可选字段、拒绝缺少必填字段。对下述支持的表单，生成器还会同步修正方法签名。不修改原始 OpenAPI 的 required/nullable。
- TypeScript `number` 不能精确表示超出 `Number.MAX_SAFE_INTEGER` 的整数。核心文档的大整数精度保证不等于 TypeScript 客户端能无损接收所有 int64/uint64。业务若需要这些值，应设计字符串契约或采用额外、经过验证的精确数值适配，本批不隐式改写数值类型。
- 本批验证的范围为示例中的 DTO、枚举、nullable、分页、错误响应、multipart、Controller/Minimal API 版本路由和两种业务认证。任意自定义转换器、未覆盖的多态模型、流式协议、其他 SDK 语言及 SDK 自动发包需要独立验收。

本批计划和验证证据见 [sdk-plan.md](sdk-plan.md)、[sdk-status.md](sdk-status.md)。

## 必填上传与多态分支

[输入适配脚本](../eng/sdk/ConvertTo-SdkInput.ps1)只调整 NSwag 使用的内存副本。公开的 OpenAPI 和生成后的源码均保留原样。普通文档仍走原有生成路径。

- OpenAPI 3.0 和 3.1 的 multipart 表单包含必填属性时，按 required 构造 NSwag 的 formData 参数。支持本地模型引用、二进制文件及字符串、整数、数值、布尔字段。混合表单中的可选备注可省略。复杂嵌套字段不在该适配范围，生成失败时请检查 manifest.json 中的操作名和字段名。
- 具名 anyOf 或 oneOf 基类带 discriminator 时，使用显式 mapping 将判别值逐一对应到本地对象分支。独立对象分支要求基类没有其他公共字段。若分支已经通过 allOf 继承公共字段，见 [oneOf 与 allOf 多态响应](#oneof-与-allof-多态响应)。两种写法均使用简单的 PascalCase 模型名。
- 独立对象分支使用 NSwag 判别转换器和 TypeScript 字面量联合。继承分支在两种客户端中都按映射检查响应和 [JSON 请求](#多态请求序列化) 的标签。TypeScript 不对其他业务字段做完整的运行时校验。
- 运行 `./eng/verify-native-openapi.ps1` 验证独立消费端，首次准备见 [兼容性验证](native-openapi31.md)。脚本对比同一原生样本的 3.0 与 3.1 客户端，并用 3.1 产物向 Kestrel 发出请求，验证 card、cash、文件上传、联合值往返及通知子类识别。
