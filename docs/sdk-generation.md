# C# / TypeScript SDK 生成与调用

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

输入目录放 JSON 格式的 OpenAPI 3.0.x 或 Swagger 2.0。YAML 先通过导出功能同时输出 JSON。文档文件名为 `openapi-<文档名>.json`，也可直接使用 `<文档名>.json`。

```powershell
./eng/generate-clients.ps1 -InputDirectory artifacts/my-openapi -OutputDirectory artifacts/my-sdk
# 只生成指定文档；不同子集使用不同输出目录更便于保留：
./eng/generate-clients.ps1 -InputDirectory artifacts/my-openapi -OutputDirectory artifacts/my-sdk-v1 -DocumentNames Demov1,Minimalv1
```

每个操作必须有稳定且在文档内唯一的 `operationId`。脚本提前拒绝空/重复 ID（忽略大小写）、文档标识碰撞和不存在的文档选择，错误包含文档或路由。Controller 使用具名路由，Minimal API 使用 `WithName`；示例 `Program.cs` 演示 `CustomOperationIds` 注册。

输出目录下的 `csharp`、`typescript`、`configuration` 由生成器独占，不要放手写代码。每次成功生成会替换这三个目录，清除删除、变空或未选中文档的旧代码。输入校验或 NSwag 生成失败时，已有代码保留，`manifest.json` 标记 `FAIL`；调用方必须检查进程退出码和清单状态。三个目录的替换不提供文件系统事务，也不支持多个进程同时写入同一输出目录。

修改 `eng/sdk/client.nswag.json` 调整代码生成配置，并通过自己的编译和消费者测试验证。不要直接修改 `artifacts` 中的代码。不同文档有同名模型时保留独立模块/命名空间，不自动合并它们。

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

固定 NSwag 模板会在响应具有已声明 DTO 时直接抛出该 DTO，例如 `sdkGetItem` 的 404 会抛出 `SdkError` 对象；无响应 DTO 时抛出带 `status` 的 `ApiException`。不要假设所有异常都是 Error 或都带状态码。需要统一错误封装时，在应用客户端边界按自己的接口契约处理，测试例子见 `tests/SdkConsumer.TypeScript/Program.ts`。[NSwag TypeScript 生成器](https://github.com/RicoSuter/NSwag/wiki/TypeScriptClientGenerator)

## 授权、表单与数值边界

- SDK 使用业务 API 凭据，不需要 Swagger 文档登录 Cookie。示例中 Bearer 和 Query API Key 的 AND 要求会真实验证；缺少全部凭据返回 401，已有一个有效身份但不满足双方案策略返回 403。
- 安全定义本身不会自动获得或刷新 Token。Header 可通过 HttpClient/Fetch 注入；示例 Query Key 同时为显式操作参数。未暴露为参数的 Query Key、Cookie 或 OAuth 流程需要宿主自己的传输适配；不把所有方案转换为 Bearer。
- `eng/sdk/templates` 保留 MIT 许可的 NSwag 14.7.1 模板覆盖。上游 multipart 校验混用了 nullable/required，且从 OpenAPI 3 属性构造参数时漏传 required；覆盖同时检查参数及 schema 属性的 required，允许省略可选字段、拒绝缺少必填字段。**上游 multipart 方法签名仍可能将必填项标成可选，本配方在运行时拒绝缺失**。不修改原始 OpenAPI 的 required/nullable。
- TypeScript `number` 不能精确表示超出 `Number.MAX_SAFE_INTEGER` 的整数。核心文档的大整数精度保证不等于 TypeScript 客户端能无损接收所有 int64/uint64。业务若需要这些值，应设计字符串契约或采用额外、经过验证的精确数值适配，本批不隐式改写数值类型。
- 本批验证的范围为示例中的 DTO、枚举、nullable、分页、错误响应、multipart、Controller/Minimal API 版本路由和两种业务认证。任意自定义转换器、多态模型、流式协议、其他 SDK 语言及 SDK 自动发包需要独立验收。

本批计划和验证证据见 [sdk-plan.md](sdk-plan.md)、[sdk-status.md](sdk-status.md)。
