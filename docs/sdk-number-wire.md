# 保留 JSON number 协议的精确 SDK

`eng/sdk/number-wire/` 是显式接入的客户端适配工具。服务仍发布原 OpenAPI，HTTP 中选定的 `int64`、`uint64`、`decimal` 仍是 JSON number token。工具给 NSwag 一份内部 string DTO 生成视图，再按原 schema 在客户端 transport 中双向转换。业务接口无需先采用字符串协议；已有 [字符串协议方案](sdk-numeric-strings.md) 保持独立。

```text
应用 string DTO
  → NSwag 生成客户端序列化
  → schema-aware adapter 验证并写 number token
  → 内层 wire 捕获 / HTTP
  → 原生 long / ulong / decimal 服务

HTTP number token
  → 内层 wire 捕获
  → adapter 读取原始 token、验证并写 string token
  → 生成客户端的普通 JSON 反序列化
  → 应用 string DTO
```

## 生成与分发

使用原始 OpenAPI 3.0.x JSON 文档和独立映射文件。映射必须逐个指定 `components.schemas` 下的数字叶，包括属性、数组 `items` 或字典 `additionalProperties`；共享 `$ref` 的所有使用位置都会受影响，不能按属性名猜测。

```json
{
  "version": 1,
  "selections": [
    { "pointer": "/components/schemas/Order/properties/id", "kind": "int64" },
    { "pointer": "/components/schemas/Order/properties/revision", "kind": "uint64" },
    { "pointer": "/components/schemas/Order/properties/amount", "kind": "decimal" }
  ]
}
```

`kind` 对应原 schema 的 `integer/int64`、`integer/uint64`、`number/decimal`。选定叶必须有对应的 `type` 和 `format`。工具保留原始数值约束、nullable、enum、示例与默认值的精确元数据；只有内部生成视图中的叶和相应示例改为字符串。

```powershell
python eng/sdk/number-wire/project.py `
  --input original.openapi.json --mapping numeric.mapping.json `
  --output generated/internal-dto.openapi.json `
  --plan generated/number-plan.json --report generated/projection.json
```

`projection.json` 记录原文档、映射、内部视图与 plan 的 SHA-256，以及受影响引用和示例。源文件不变；输入、映射、视图、plan、报告必须是不同文件。CLI 拒绝源文件覆盖、已有硬链接别名和符号链接输出，在验证完输入和路径身份后对每个输出原子替换。三个输出并非跨文件事务；发布前必须核对报告中的三个 hash，将生成代码、plan 和两份源身份作为同一个受信任的 SDK bundle 分发。不要混用不同版本的 DTO 和 plan，也不要把客户端提供的 plan 当作可信配置。

固定配置是 [client.nswag.json](../eng/sdk/number-wire/client.nswag.json)。仓库的 fixture 配方使用现有 NSwag.ConsoleCore **14.7.1**，不安装或升级依赖：

```powershell
pwsh -NoProfile -File eng/sdk/number-wire/generate.ps1 `
  -ArtifactDirectory artifacts/continuation-20261203/sdk-number/manual-generation
```

这条仓库命令的输入固定为 `tests/SdkNumber.Fixture/`；业务集成应先执行上述 `project.py`，再把配置的 `documentGenerator.fromDocument.url` 指向自己的内部视图，并显式指定生成代码输出。内部视图仅供生成，不替换服务的 Swagger 文档，也不作为新版本 wire 契约发布。

## C# 接入

把 [NumberWire.cs](../eng/sdk/number-wire/csharp/NumberWire.cs) 与生成代码一同编译。实现使用框架自带的 System.Text.Json 和 BigInteger，在 net6/net10 实测，无附加运行库包。

```csharp
using SdkNumber.Generated;
using SdkNumber.Wire;

var plan = NumberPlan.Load(await File.ReadAllTextAsync("number-plan.json"));
using var http = new HttpClient(
    new NumberWireHandler(plan, new HttpClientHandler()))
{
    BaseAddress = new Uri("https://api.example.test/"),
    Timeout = TimeSpan.FromSeconds(30)
};
var client = new NumberClient(http);
// 生成 DTO 的 selected 字段是 string；输入原始精确文本。
var result = await client.EchoAsync(payload, cancellationToken);
```

`NumberWireHandler` 应专供这份生成客户端使用。如果增加日志或 wire 捕获，顺序必须是 `HttpClient → NumberWireHandler → capture → HttpClientHandler`，这样捕获的是实际 number wire。精确字段不经 `double`，先用 `JsonDocument.GetRawText()` 取得原 token，再用 BigInteger 系数/指数校验，最后用 `WriteRawValue()` 写数字。

可选请求体和 JSON `null` 不同。plan 保留 `requestBody.required`；未提供或为 false 时，adapter 允许真正无 body 的请求并继续适配响应。显式 JSON `null` 仍须满足 schema 的 nullable 约束。固定 NSwag 14.7.1 的 C# 生成方法把可选参数 `null` 序列化为 JSON `null`，无法通过该参数表达省略 body；对非 nullable schema，adapter 会在发送前拒绝。这是生成器的现有限制，无配置开关将二者合并。需要省略 body 时，可以使用同一受保护的 HttpClient；例如仓库 fixture 的可选操作：

```csharp
using System.Text.Json;

// http 是上文已安装 NumberWireHandler 的专用客户端。
using var response = await http.PostAsync("v1/number/optional", null, cancellationToken);
response.EnsureSuccessStatusCode();
// 响应已由 handler 适配，选定字段此时是精确 string token。
using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
var exactValue = document.RootElement.GetProperty("responseOnly").GetString();
```

提供合法请求体时仍可调用生成的 `OptionalAsync(payload)`。上述替代路径及该生成方法均有 net6/net10 真实 HTTP 证据；必填请求体缺失在底层 HTTP 前拒绝。

## TypeScript 接入

把 [numberWire.ts](../eng/sdk/number-wire/typescript/numberWire.ts) 与生成代码一同编译，目标为 ES2022；需要 BigInt、Fetch、Web Streams、TextEncoder/TextDecoder、AbortController。TypeScript 固定为 **5.9.3**。Node 和 Chromium 的实际 HTTP 支持矩阵及证据见 [本轮扩展记录](sdk-extension-status-2026-12-04.md)；其他浏览器未纳入当前验收。

```typescript
import { NumberClient } from "./generated/Client";
import { createNumberFetch, NumberPlan } from "./numberWire";

const plan: NumberPlan = trustedNumberPlan;
const adapted = createNumberFetch(plan, fetch);
const abort = new AbortController();
const client = new NumberClient("https://api.example.test", {
  fetch: (url, init) => adapted(url, { ...init, signal: abort.signal })
});
const result = await client.echo(payload);
// abort.abort() 同时取消底层请求及 adapter 的响应读取。
```

选定值使用生成 DTO 的 string 字段，例如 `"9007199254740993"`、`"18446744073709551615"` 和 `"0.1"`。不要先计算为 JavaScript number 再转字符串；已经丢失的精度不能恢复。transport 拒绝 selected 叶的普通 number token。Fetch 工厂接收生成客户端提供的显式 JSON string `init.body`；不接受以 Request/Blob/FormData/流隐藏的受影响请求体。

词法器在普通 `JSON.parse` 之前扫描原始响应；只对完整 string token 调用 `JSON.parse` 解码转义。数值运算仅使用 BigInt 系数和有界整数指数。选定数字转成字符串后，才交给生成客户端的 `JSON.parse`。未选定的普通数字、字符串和 Unicode/转义字典键保留自身语义；该方案不扩大未选定 number 的精度保证。

固定配置的 TypeScript 生成方法可用 `client.optional()` 省略 fixture 的可选 body；`client.optional(payload)` 则发送显式 JSON。两条路径都适配响应。必填 body 缺失或向非 nullable body 传 JSON `null` 均拒绝。

## 范围与失败行为

操作由 **method + 完整应用内 path** 选择，并按真实 HTTP status 选择响应 schema；`default` 仅在确实声明时使用。plan 显式记录未受影响操作的空 schema。未知 method/path 在发送前抛出 `NumberWireException` / `NumberWireError`，所以错误的运行时 base path 无法绕过适配器。生成器拒绝转义/歧义路径和带 path 前缀/变量的 `servers`；网关前缀须包含在 OpenAPI 的 `paths` 中，运行时 base URL 只包含 origin。

现在支持 `/v1/number/items/{id}` 这类整段路径参数，单个值限定为非空 `[A-Za-z0-9._~-]+`，适合数字 ID、GUID 与包含普通英文句点的 slug，例如 `release.v1` 或 `a..b`；单独的 `.` 和 `..` 不接受。不支持内嵌 `{id}.json` 模板、百分号编码、Unicode 或跨段路径值；不支持结构在生成阶段拒绝，不合法运行值在内层 HTTP 前拒绝。参数须 inline、`in: path`、`required: true` 并与模板名对应；operation 的同 name/in 声明覆盖 path item 声明。精确数字投影仍只适用于 body，选定数字的 path/query/header/cookie 参数仍会拒绝。

固定路径优先：若 `/items/static` 已声明，访问该地址时只选该路径的 operation；没有声明对应方法会拒绝，不回退到 `/items/{id}`。生成器拒绝同方法可能同时匹配的两个模板，也拒绝同层级仅参数名称不同的模板。允许句点后，原先不重叠的部分带点路径模板可能变为歧义并被拒绝。路径比较区分大小写，查询字符串不参与选操作。生成代码、plan 和 C#/TypeScript runtime 必须一起更新；旧 runtime 不支持带点参数。

```typescript
// 仓库 fixture 的生成方法：id 仍是普通路径参数，body 精确字段保持 string。
const result = await client.item({ requestOnly: "9223372036854775807" }, "order-42.v1");
// 请求 URL：/v1/number/items/order-42.v1；HTTP body 的 requestOnly 是 number。
```

adapter 检查可观察到的原始路径和规范化路径。调用者若先构造 URL/Request 或由 HttpClient 解析相对 URI，平台可能已经消除原始 dot segment；丢失的输入写法不能恢复。不要将路由适配器当成 URL 授权边界；使用生成方法构造受支持参数，服务端继续负责真实路由与授权。

支持 object `properties`、array `items`、schema 型 `additionalProperties`、本地 `$ref`、selected 叶的 nullable、enum、minimum/maximum、exclusiveMinimum/exclusiveMaximum、multipleOf。保持引用语义，也覆盖同一引用被多个字段、成功响应及错误 detail 使用的情形。它不是完整的 OpenAPI 业务验证器；范围外的普通字符串格式与其他未选定业务约束仍由服务验证。

受影响对象按传输方向处理 `readOnly` / `writeOnly`，包括经本地 `$ref` 声明的注解和对象中的未选定字段：请求剔除 readOnly 字段，响应剔除 writeOnly 字段，分别只检查该方向的 required。生成 DTO 的双向共用模型将这些方向专用字段标为可选，避免普通反序列化器先拒绝合法省略；原 plan 保留完整约束，adapter 仍检查真正必填的字段。即使生成 DTO 写出另一方向字段的 `null` 占位，也会按方向剔除。非布尔注解或同时 readOnly/writeOnly 在生成时拒绝。

生成阶段对外部引用、composition（allOf/oneOf/anyOf/not）、`$ref` siblings、受影响的 query/header/path/cookie/响应 header、form/multipart/流式 media、回调、缺失 schema/media、非内联 request/response/parameter fail-fast。受影响 body 必须只有 `application/json`。v1 对整份文档采用保守子集：即使未受影响 schema 中存在 composition 或外部引用也拒绝；无 body 仅允许显式 204/304 响应。

运行时受影响 body 必须是 UTF-8 `application/json`；不声明 charset 或声明 `utf-8` 均可，其他 charset 拒绝。无效 JSON、重复键（含转义后重名）、尾随数据、非法转义、错误 token 类型、越界整数、非整数值、decimal 不精确可表示值、enum/约束违例均拒绝。请求失败发生在内层 transport 前；响应失败发生在生成 DTO 反序列化前。

整数的数值等价写法如 `"1.0e3"` 可规范为 `1000`。decimal 限制为 System.Decimal 的 96 位系数和最多 28 位 scale，去尾零后校验，因此 `0.1000` 可规范为 `0.1`，`1e-29` 拒绝。规范化保证值精确，不保证保留空白、指数写法、尾零或 `-0` 原字节。不要用原字节签名覆盖 adapter 之前的 JSON；需要签名时，签名步骤应位于 wire 层。

受影响 body 在读取前检查 Content-Length，并在流读取中再次计数；预算同时限制输入和改写后的输出。默认且不可提高的运行时上限是：

| 预算 | 上限 |
| --- | ---: |
| 每个 body（UTF-8 字节） | 1 MiB |
| JSON / schema 引用深度 | 64 |
| 值与属性名 token 总数 | 100,000 |
| 单个原始数值 token 或 SDK 数字文本 | 256 字符 |
| 显式十进制指数绝对值 | 256 |

生成器另限制输入文档为 4 MiB、深度 64、数值 256 位/指数绝对值 256。幂运算前检查预算，不会先按任意大指数分配。transport 缓冲一个有界 body，因而不适用于 NDJSON、SSE、下载流或无限响应。plan 可以降低预算，无法超过 v1 运行时上限。

替换 body 后移除失效的 Content-Length/Content-Encoding，保留 status 和业务 headers；C# 的新 HttpContent 会按新字节长度重新计算 Content-Length。宿主/底层 HTTP 必须先完成必要的内容解压；adapter 不解压 gzip 字节。取消传递到底层 HTTP 和读取循环。响应拒绝/取消时，C# 释放响应和内容，TypeScript 取消 reader 并释放 lock；成功替换时同样释放旧内容。

未声明且没有 `default` 的错误响应维持 raw text，由生成客户端抛出普通 API exception；这类错误不声称有类型化的精确字段，应从原始文本诊断，不能自行 `JSON.parse` 后当成已适配 DTO。该分支以及显式未受影响操作不经过 adapter 的 JSON 校验/body 预算，大小限制由底层 HTTP 配置负责。声明的 400/default 则按对应 schema 校验并转换。

## 复放与证据

```powershell
# L0/L1：工具、真实生成/编译、codec/transport
python eng/sdk/number-wire/verify.py --stage codec `
  --artifacts artifacts/sdk-extension-20261204/local-codec

# L2/L3：再跑 C# / TypeScript × net6 / net10 真实 HTTP
python eng/sdk/number-wire/verify.py `
  --artifacts artifacts/sdk-extension-20261204/local-http

# L3：同时运行固定 Chromium 的真实 ES2022 模块 / Fetch 消费者
python eng/sdk/number-wire/verify.py --browser `
  --artifacts artifacts/sdk-extension-20261204/local-browser
```

verify 要求新的空证据目录，保留诊断失败日志，记录实际命令/退出码/工具/源和二进制 hash，最终核对候选源码与原 OpenAPI/映射未变。工具路径固定为已有 `artifacts/tools/nswag` 14.7.1；TS 编译器从 `eng/contract/node_modules` 或 `tests/SdkConsumer.TypeScript/node_modules` 读取，并核验 5.9.3，不自动安装依赖。

真实 fixture 使用原生 long/ulong/decimal DTO。矩阵覆盖 ±(2^53−1) 及相邻值、Int64 两端、UInt64.MaxValue、decimal 0.1/高精度/正负 Max/1e-28、数值等价形式、enum、nullable、数组、字典、共享引用和声明 400 code/detail；内层捕获检查 number token 及精确值，外层比较 string 文本。还覆盖方向专用必填字段、可选 body 的省略与提供、必填 body 缺失。非法 SDK 输入核对服务器请求增量为零；错误响应须在 DTO 前失败。工具测试覆盖示例、映射、源文件保护和受影响不支持结构。

路径与浏览器扩展结果见 [此前记录](sdk-extension-status-2026-12-04.md)，带点路径及最新矩阵见 [本轮记录](readable-composition-sdk-dot-status-2026-12-04.md)。最初静态路径版本的 [SDK 执行报告](../artifacts/continuation-20261203/sdk-report.md) 保留历史身份。远程 CI 和业务方选择哪些 schema 精确化属于外部接入/批准门禁，不由本地 fixture 代替。
