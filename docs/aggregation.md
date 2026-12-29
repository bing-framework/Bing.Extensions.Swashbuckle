# F13 多服务文档入口

> 2026-12-02 后续修复：**R06 / CLOSED**。已在递归 DOM 构建前增加事件流结构预算；Aggregation 69/69 与 5 个独立进程探针通过。原 58/58 和 [复审缺陷记录](implementation-reaudit-2026-12-02.md) 保留为历史证据，当前结果见 [闭环报告](optimization-closure-2026-12-02.md)。

本可选包支持 net8.0、net9.0 和 net10.0，提供多个独立文档入口。该入口保留原文档的 paths、servers、schema、operationId 和引用。[显式网关合并](aggregation-merge.md) 与 [租户文档隔离](tenant-documents.md) 使用独立注册和入口；不依赖 Ocelot，不改变核心包依赖。

需要同时保留自动生成的本地文档与聚合入口时，使用 [AddAggregatedDocument 和默认分组](ui-assets.md#常用配置及聚合) 统一接入 Swagger UI、Knife4j 和 Scalar。

## 已批准的实现边界

`AddSwaggerDocumentAggregation` 接收宿主固定配置的服务 ID、绝对 HTTP(S) URI 和请求头。`ISwaggerDocumentAggregator.GetDocumentAsync(serviceId, cancellationToken)` 只接受白名单 ID；没有任意 URL 参数，不转发浏览器的 query、Authorization、Cookie 或其他请求头。远程凭据只来自宿主配置。

内建 HTTP 客户端禁止重定向和 Cookie 容器。每次获取有总超时、调用方取消和响应体限制。所有文档先通过事件流检查：容器深度 64、展开节点 100000，拒绝循环、未定义、重复 anchor 与多文档；有限的合法 YAML 别名可保留。远程文档中的外部引用仍保留原样，本服务不拉取或重写它们；复杂引用的 UI 行为由宿主验证。

Swagger 2.0、OpenAPI 3.0 JSON/YAML 沿用 Readers 1.6.30。OpenAPI 3.1.x 接受 UTF-8 JSON 和[受支持的 YAML](aggregation-merge.md#yaml-输入)，独立入口检查重复属性、版本、`info`、路径或组件或 webhook、操作和响应结构，以及默认方言下的 Schema 形态、类型与数值边界。自定义方言按声明原样保留，不下载或执行方言。检查范围限于聚合所需结构，完整规范校验由上游负责。读取结果的 `SpecificationVersion` 为 `3.1`，响应体保留原始补丁版本及数值文本。

每个服务拥有独立缓存和并发门；缓存只保存成功且通过验证的文档。缓存过期后上游故障直接失败，不将过期文档伪装为当前成功。调用方可取消排队和网络读取；前置事件扫描每步检查取消，后续已受结构预算约束的同步 Reader 在前后检查取消；总超时不承诺对同步语义解析强制抢占。

`MapSwaggerDocumentAggregation` 必须指定非空授权策略，读取远程文档前先执行宿主授权。错误返回固定错误码，不反射上游响应体、URI 或凭据。此包不注册后台任务，空白名单或只注册服务均不产生外部请求。

## 实施计划

> 当前任务由主代理授权在原工作区执行，文件按新包及测试目录隔离；不创建提交，不改版本、solution 或核心代码。

- [x] 创建 `src/Bing.Extensions.Swashbuckle.Aggregation`：配置快照、结果及失败类型、`ISwaggerDocumentAggregator`、获取实现和注册/端点扩展。
- [x] 在 `tests/Bing.Extensions.Swashbuckle.Aggregation.Tests` 用真实获取实现和 fake `HttpMessageHandler` 覆盖白名单 URI、宿主凭据、重定向、超时/取消、状态码、非法规范、容量、独立缓存、过期失败及并发。
- [x] 获取行为先红 22/22，再绿 22/22；注册和端点先红 26/26，随后实现。首轮绿中一个测试将自身堆栈方法名误判为凭据，已改用唯一凭据字面量检查。
- [x] 用 TestServer 验证端点 401/403、显式策略、固定错误结果、不转发调用方 header/query；用真实本机 Kestrel 验证内建传输的 302、Cookie 和解压容量边界。
- [x] 补齐 Swagger UI / Scalar 多入口配方及公开 API、依赖和打包边界说明。

## 接入

宿主引用本包。Swagger UI 或 Scalar 由宿主自行选择和提供，本包不会自动安装 UI，也不会注册后台拉取任务。下面复用宿主已有的认证方案与登录流程；策略名必须显式传给文档端点。

```csharp
using Bing.Swashbuckle.Aggregation;

var builder = WebApplication.CreateBuilder(args);

// 此处复用应用已有的 AddAuthentication 配置及登录流程。
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SwaggerDocuments", policy =>
        policy.RequireAuthenticatedUser().RequireClaim("swagger", "read"));
});
builder.Services.AddSwaggerDocumentAggregation(options =>
{
    options.Timeout = TimeSpan.FromSeconds(10);
    options.MaxResponseBytes = 4 * 1024 * 1024;
    options.CacheDuration = TimeSpan.FromMinutes(1);
    options.Services.Add("orders", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://orders.internal/swagger/v1/swagger.json")
    });
    options.Services["orders"].Headers["Authorization"] =
        builder.Configuration["SwaggerUpstreams:Orders:Authorization"]
        ?? throw new InvalidOperationException("Missing upstream document credential.");
    options.Services.Add("inventory", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://inventory.internal/openapi.yaml")
    });
});

var app = builder.Build();
// 若有 UsePathBase，应放在路由、认证和以下文档入口之前。
app.UseAuthentication();
app.UseAuthorization();
app.MapSwaggerDocumentAggregation("SwaggerDocuments");
app.Run();
```

服务 ID 区分大小写，只允许 1–64 个 ASCII 字母、数字、`-` 和 `_`。URI 必须为绝对 HTTP(S)，不允许 user-info 或 fragment；URI 自带的 query 是固定宿主配置的一部分。调用请求的 query 永不拼接到上游 URI。无效 ID、URI、请求头或预算在注册时失败；注册后保存配置快照，更改原 options 不会改变访问目标。重复注册会失败，多个文档应放在同一次配置中。

可用 `app.MapSwaggerDocumentAggregation("SwaggerDocuments", "/internal/documents/{serviceId}")` 自定义入口。路由必须包含唯一、必填、无默认值或约束的 `{serviceId}`，不允许 catch-all；服务接口同样只接受 ID。服务解析本身不执行网络请求，首次获取白名单 ID 时才拉取。

### Swagger UI 多入口

宿主已有 Swashbuckle Swagger UI 时，在 `app.Run()` 之前配置以下入口。相对 URL 以 `/swagger/index.html` 为基准，也适用于应用具有 `/gateway` 等 PathBase 的部署。若改变 `RoutePrefix` 或文档路由，应同步调整相对 URL。

```csharp
app.UseSwaggerUI(ui =>
{
    ui.RoutePrefix = "swagger";
    ui.SwaggerEndpoint("aggregation/orders", "Orders");
    ui.SwaggerEndpoint("aggregation/inventory", "Inventory");
});
```

这会显示两个独立选择项，各项分别请求本机受保护的入口。聚合端点不会接受 UI 中提供的任意上游 URL。文档端点策略保护的是入口读取；UI 页面本身的访问控制继续由宿主配置。使用 Cookie 登录时，沿用宿主同源认证 Cookie；使用 Bearer 等方案时，宿主需配置文档加载请求的本机认证。此处的调用方凭据只用于本机授权，不会变为上游凭据。

### Scalar 多入口

宿主固定并本地提供已验证版本的 Scalar `standalone.js`，可在宿主自己的受保护页面使用 `sources`。以下页面部署于 `/swagger/aggregation/ui/`，保留末尾 `/`；`../orders` 和 `../inventory` 会分别指向同一 PathBase 下的聚合端点。

```html
<div id="app"></div>
<script src="./standalone.js"></script>
<script>
Scalar.createApiReference('#app', {
  sources: [
    { title: 'Orders', url: '../orders', default: true },
    { title: 'Inventory', url: '../inventory' }
  ],
  persistAuth: false,
  withDefaultFonts: false
});
</script>
```

`sources` 是 Scalar 的多文档配置；示例已于 2026-12-02 对照 [Scalar 官方 configuration](https://github.com/scalar/scalar/blob/main/documentation/configuration.md) 中 Multiple Documents 及 default 配置核对，宿主仍应为固定脚本版本验证。本仓库 `UseSwaggerExWithScalar` 适配器仍接收一个 `documentPath`，例如 `/swagger/aggregation/orders`；上面的多入口页面由宿主提供，不会把单入口适配器描述为多入口 API。此包不拉取 CDN 脚本，文档源和脚本路径也不从浏览器 query 生成。

## 运行契约与边界

| 项目 | 行为 |
| --- | --- |
| 默认预算 | 每次获取总超时 10 秒，响应体 4 MiB，成功缓存 1 分钟；TTL 为零关闭缓存 |
| 超时范围 | 包含同服务排队、HTTP 发送和响应体读取；调用方取消抛出 `OperationCanceledException` |
| 解析 | Swagger 2.0、OpenAPI 3.0 JSON/YAML 使用 Readers 1.6.30；OpenAPI 3.1.x JSON/YAML 使用结构检查；均要求 UTF-8 |
| 解析资源 | 前置事件流限制容器深度 64、展开节点 100,000，循环/未知/重复别名及多文档受控拒绝；事件阶段检查取消，后续同步 Reader 不可中途抢占 |
| 响应容量 | 先检查 Content-Length，再在流读取时检查实际字节；内建解压后的内容仍受限制，恰好等于上限可接受 |
| 缓存 | 每个服务独立缓存和并发门，同服务成功并发只拉取一次；成功结束后开始计时 |
| 故障 | 不缓存失败；过期缓存不作为故障时成功回退，后续调用可重试 |
| 凭据 | 只用宿主静态配置；禁止 HTTP 自动重定向与 Cookie 容器，不转发调用方 header/query |
| 独立性 | 缓存属于本包单例实例，不使用核心包的热缓存、分布式 store 或缓存键 |

每个服务的成功缓存供通过端点策略的调用方共享。该模式要求上游文档和凭据为服务级配置，不提供按登录用户区分的上游文档或临时令牌。固定注册的凭据轮换与白名单变更通过重建宿主服务配置生效。需要运行期间更新时，改用 [可信宿主配置目录](aggregation-catalog.md)：它按版本替换白名单、凭据与合并规则，复用相同获取接口和受保护端点。

上游 URI 的 DNS、TLS 信任和系统 HTTP 代理来自宿主运行环境；允许的网络目标由宿主部署配置决定。本文中的白名单约束是“不接受调用方目标 URL”，不额外禁止宿主明确配置的私网或本机服务。

独立上游入口原样返回文档，不改写 `servers`、`paths`、`operationId`、schema 或相对 `$ref`。外部引用在解析时不会发起网络请求，UI 解析相对引用或执行 Try it out 的行为由原文档及宿主 UI 决定。合并使用 [独立入口](aggregation-merge.md)；宿主发现结果可由 [配置目录](aggregation-catalog.md) 发布，支持显式 Consul 健康查询和 Ocelot 固定前缀映射。非 UTF-8 内容和完整网关运行时不在支持范围。

### HTTP 失败结果

端点返回 `application/problem+json`，固定标题 `Swagger document unavailable.`，扩展字段 `code` 为下表错误类别。不会反射上游响应体、上游 URI、请求头或内部异常。服务接口保留结构化失败与 `InnerException` 供宿主诊断，宿主自定义端点不应直接序列化异常。

| code | HTTP 状态 |
| --- | --- |
| UnknownService | 404 |
| Timeout | 504 |
| ResponseTooLarge | 413 |
| UpstreamStatus、Transport、InvalidDocument | 502 |
| ConfigurationChanged、MergeDisabled、Busy（可更新配置） | 503 |

上游 3xx、4xx、5xx 都归为 `UpstreamStatus`，不自动跳转或伪造成功文档。调用方中止请求保留取消语义，不转换成 504。成功和受控失败均设置 `Cache-Control: no-store`、`X-Content-Type-Options: nosniff`；服务内部缓存独立于浏览器缓存。未通过宿主策略时由宿主认证/授权处理 401、403 或其配置的登录行为，获取服务不会执行。

## 验证记录（2026-12-02）

新增行为的历史实现不存在，before/after 性能对比为 `NOT_APPLICABLE`。测试使用真实获取实现；fake handler 只替换 HTTP 边界。端点使用 TestServer，内建传输三项使用随机本机端口的 Kestrel，不访问外部服务。

定向边界集合 `DocumentBoundaryTests|HttpTransportTests|RegistrationTests`：21/21 通过。正式完整测试：58/58 通过，零失败、零跳过。Release build：零警告、零错误。Release pack：成功生成 nupkg 与 snupkg；已检查包包含 README、LICENSE、icon、net10.0 DLL/XML，Readers 依赖为 1.6.30，无核心包依赖。TRX 与本地包位于测试项目 `TestResults/f13-20261202/`。

```powershell
dotnet test tests/Bing.Extensions.Swashbuckle.Aggregation.Tests/Bing.Extensions.Swashbuckle.Aggregation.Tests.csproj -c Release
dotnet build src/Bing.Extensions.Swashbuckle.Aggregation/Bing.Extensions.Swashbuckle.Aggregation.csproj -c Release
dotnet pack src/Bing.Extensions.Swashbuckle.Aggregation/Bing.Extensions.Swashbuckle.Aggregation.csproj -c Release --no-build --no-restore
```

三个目标均依赖 `Microsoft.AspNetCore.App` 与 `Microsoft.OpenApi.Readers` 1.6.30，不引用核心包。各目标使用相同的 JSON 重复键规则、结构预算和 Consul 响应上限（1 MiB）。

上述为原实现轮记录。本轮新增 11 个结构预算测试，完整 Aggregation 69/69 通过。`eng/verify-aggregation-boundaries.ps1` 在最多 30 秒的独立子进程中分别验证合法文档、深度 16384 的 JSON/YAML、循环别名和超预算别名；5/5 通过，异常输入返回 InvalidDocument，进程退出码为 0，未发生超时。证据位于 `artifacts/optimization-20261202/aggregation` 与 `parser-probe`。

新包经隔离缓存的实际 nupkg 消费者验证成功文档拉取及未知服务拒绝；CI 同时执行消费者与解析进程边界门禁。运行 `pwsh -File eng/verify-optional-package-consumer.ps1` 可独立打包验证；运行 `pwsh -File eng/verify-aggregation-boundaries.ps1` 可验证进程存活边界。两个脚本都可用 -Framework 选择 net8.0、net9.0 或 net10.0，默认 net10.0。包 consumer 使用 allow policy 和脚本 fixture，真实授权及 Scalar 浏览器由其他测试覆盖。

R06 本地实现状态为 CLOSED。服务级静态凭据、不改写引用以及有界同步语义解析不能中途抢占仍是明确边界。真实部署的 DNS/TLS、宿主登录和远程 CI 必须单独验收。
