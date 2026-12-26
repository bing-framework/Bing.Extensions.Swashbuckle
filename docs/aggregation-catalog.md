# 可信宿主发布聚合配置

`Bing.Extensions.Swashbuckle.Aggregation` 的 net10 可选入口允许宿主在运行期间替换上游白名单、凭据和网关合并规则。固定注册 `AddSwaggerDocumentAggregation` 仍保持原行为；可更新注册与固定注册互斥，选择一种即可。

## 注册与发布

```csharp
using Bing.Swashbuckle.Aggregation;

builder.Services.AddReloadableSwaggerDocumentAggregation(options =>
{
    options.Timeout = TimeSpan.FromSeconds(10);
    options.Services.Add("orders", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://orders.internal/openapi-v1.json")
    });
}, merge =>
{
    merge.GatewayServer = new Uri("https://api.example.com/gateway");
    merge.Services.Add("orders", new SwaggerMergeRoute
    {
        Namespace = "orders", StripPrefix = "/api", PathPrefix = "/orders"
    });
});

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
// DocumentReaders 必须是宿主已经注册的认证/授权策略。
app.MapSwaggerDocumentAggregation("DocumentReaders");
app.MapSwaggerDocumentMerge("DocumentReaders");

// 由宿主发现回调调用；不要映射成允许浏览器提交 URI/请求头的端点。
var catalog = app.Services.GetRequiredService<SwaggerAggregationCatalog>();
var observed = catalog.Current;
var published = catalog.Update(options =>
{
    options.Services.Add("orders", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://orders.internal/openapi-v2.json")
    });
    options.Services["orders"].Headers["Authorization"] =
        builder.Configuration["SwaggerUpstreams:Orders:Authorization"]
        ?? throw new InvalidOperationException("Missing upstream credential.");
}, merge =>
{
    merge.GatewayServer = new Uri("https://api.example.com/gateway-v2");
    merge.Services.Add("orders", new SwaggerMergeRoute
    {
        Namespace = "orders", StripPrefix = "/api", PathPrefix = "/orders"
    });
}, expectedRevision: observed.Revision);

app.Run();
```

更新是完整配置替换。每次回调从默认 options 开始，需要保留的服务、超时、缓存时间、凭据及合并规则都应再次提供。未传 `configureMerge` 表示禁用合并；发布空服务集合可以撤销全部入口：

```csharp
catalog.Update(_ => { }, expectedRevision: catalog.Current.Revision);
```

配置目录本身不轮询，也不在 `Update` 中发起网络请求。宿主可自行构造快照，也可使用下面的显式适配器。无需引用 Consul 或 Ocelot SDK，不允许浏览器提交服务地址、凭据或路由配置。

## Consul 发现与 Ocelot 路由

### 与 F13 设计建议的差异

设计建议优先评估 MMLib.SwaggerForOcelot。这里的交付目标是把已有路由转换为独立聚合包的路径规则，让静态目录和 Consul 目录共用文档合并、命名冲突检查及缓存。宿主无需运行 Ocelot，因此没有引入 MMLib 中间件，也没有实现其配置或运行时行为的完整兼容。

导入前由宿主筛选可表示的路由。现有服务与本批规则合计上限为 32。转换器只检查下文列出的字段，未识别的网关选项不会自动转换或保证被拒绝。若路径依赖其他网关逻辑，应保留独立文档入口。自动化证据见 [OcelotRouteTests](../tests/Bing.Extensions.Swashbuckle.Aggregation.Tests/OcelotRouteTests.cs) 和 [CatalogEndpointTests](../tests/Bing.Extensions.Swashbuckle.Aggregation.Tests/CatalogEndpointTests.cs)。实际网关仍需对照转发地址和文档路径验收。

### 宿主接入

沿用上面的可更新注册。宿主在启动或配置变更时调用一次 `UpdateFromConsulAsync`，可以省略合并回调，或只在原有合并配置中使用 `AddOcelotRoutes`。下面的 `consul` 应由宿主长期复用，禁止自动重定向和 Cookie，不与文档请求共享认证信息。

```csharp
using var consul = new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect = false, UseCookies = false
})
{
    BaseAddress = new Uri("https://consul.internal/"),
    Timeout = TimeSpan.FromSeconds(5)
};
consul.DefaultRequestHeaders.Add("X-Consul-Token",
    builder.Configuration["Consul:Token"] ?? throw new InvalidOperationException("Missing Consul token."));
using var routes = System.Text.Json.JsonDocument.Parse("""
    {"Routes":[{"ServiceName":"orders-api","SwaggerKey":"orders",
      "UpstreamPathTemplate":"/shop/{rest}","DownstreamPathTemplate":"/api/{rest}"}]}
    """);
var rules = new Dictionary<string, SwaggerConsulService>
{
    ["orders"] = new("orders-api",
        new Uri("https://orders-a.internal:8443/openapi.json"),
        new Uri("https://orders-b.internal:8443/openapi.json"))
};
await catalog.UpdateFromConsulAsync(consul, rules, options =>
{
    options.Services["orders"].Headers["Authorization"] =
        builder.Configuration["SwaggerUpstreams:Orders:Authorization"]
        ?? throw new InvalidOperationException("Missing document credential.");
}, merge =>
{
    merge.GatewayServer = new Uri("https://gateway.example.com/");
    merge.AddOcelotRoutes(routes.RootElement);
}, cancellationToken: app.Lifetime.ApplicationStopping);
```

- **发现范围**：每次 1 至 32 个规则，服务 ID 与注册名使用 1 至 64 个 ASCII 字母、数字、下划线或连字符。专用客户端基址以斜线结尾；依次查询 [Consul Health API](https://developer.hashicorp.com/consul/api-docs/health) 的 `v1/health/service/{name}?passing=true`。客户端超时覆盖整批查询，每份响应最多 1 MiB。
- **选择实例**：以宿主 URI 列表顺序为准，按注册名、`Service.Address`（空时使用 `Node.Address`）和端口匹配，忽略未通过检查的实例。不解析 DNS 别名，不从注册数据拼接 URI。例中两个地址都健康时始终选择 A；若 Consul 返回 IP，白名单也须使用匹配的 IP。只在文档请求中使用宿主配置的文档凭据。
- **失败与撤销**：无健康匹配、ACL 过滤、超限或传输错误不发布部分服务；原目录和暖缓存保留。发现开始后版本已变化则拒绝迟到的结果。无实例不等于撤销；需立即撤销时主动调用 `Update` 发布新白名单。每次成功发布都会建立新缓存，建议由宿主在变更时触发。
- **路由范围**：只导入宿主挑选的 [Ocelot Routes](https://ocelot.readthedocs.io/en/latest/features/routing.html) 对象数组。每个服务只允许一条规则，使用 `SwaggerKey`（未指定时用 `ServiceName`）作为目录 ID 和命名空间。两个模板都必须以同名的单一占位符结尾，例中下游 `/api/items` 改写为网关 `/shop/items`。非空方法限制、方法改写、上游主机或请求头条件、`ChangeDownstreamPathTemplate` 及重复服务会导致整批拒绝。该适配器不执行网关转发、鉴权或负载均衡，也不读取下游地址配置。

复放含 Chromium 的真实 HTTP 契约测试（Consul 由本机 Kestrel 模拟，未启动实际网关）：

```powershell
npm ci --prefix tests/browser
node tests/browser/node_modules/playwright/cli.js install chromium
$env:BING_AGGREGATION_BROWSER = (Resolve-Path tests/browser/aggregation-discovery.cjs).Path
dotnet test tests/Bing.Extensions.Swashbuckle.Aggregation.Tests -c Release --filter 'FullyQualifiedName~Consul|FullyQualifiedName~Ocelot'
```

## 一致性和失败语义

- 初始版本为 1。候选白名单、URI、请求头、预算与可选合并规则全部通过校验后，版本递增并原子发布；无效候选不改变现有配置、缓存或版本。
- `Current` 和发布结果只提供 `Revision`、只读 `ServiceIds`、`MergeEnabled`，不暴露 URI 或凭据。原 options 后续变更不会修改已发布快照。
- `expectedRevision` 支持比较后交换。即使省略该参数，候选校验期间发生其他更新也会抛出 `SwaggerAggregationConfigurationConflictException`。宿主应重新读取当前版本、重新评估发现结果，再决定是否发布；不要盲目重放过期结果。
- 每次获取或合并绑定一个版本。合并的上游 URI、凭据、缓存、组件命名空间和路由规则不会跨配置版本混用。新版本有独立空缓存，即使服务 ID 不变也不会复用旧凭据获取的文档。
- 发布将旧版本标记退休并发送取消。尚未完成的旧请求返回 `ConfigurationChanged`，不会回填新缓存或返回部分合并。已在发布前完成的结果无法撤回；响应完成与配置发布按内部锁的先后顺序判定。
- 调用方取消保留 `OperationCanceledException`。内部超时为 `Timeout`；可更新入口的超时覆盖整次合并，包括多个上游。旧快照在最后一个读取者退出后释放，整个目录共用一个 HTTP 客户端，目录关闭时释放一次。

内建客户端禁止重定向和 Cookie 容器，沿用 [上游解析与传输限制](aggregation.md)。[合并入口](aggregation-merge.md)可同时使用 JSON 和 YAML。Swagger 2.0 转成 3.0 后可与 3.0 合并，3.1 需单独合并。同一配置版本不代表上游文档内容是分布式事务；需要内容一致性时应配置不可变版本文档 URI。

## 资源和 HTTP 边界

| 边界 | 行为 |
| --- | --- |
| 每版本服务数 | 最多 32，超限在发布前失败 |
| 同时读取数 | 整个目录最多 16 个，独立获取与合并共用名额 |
| 目录入口等待队列 | 0；第 17 个请求立即得到 `Busy`。已入场请求仍可能等待同服务缓存锁，计入 16 个名额及整次超时 |
| 在途版本 | 最多 16 个正在读取的旧版本加 1 个当前版本；空闲旧版本立即清理 |
| 失败更新 | 保留旧配置和缓存；如需撤销应显式发布有效空白名单 |
| 取消 | 内建 HTTP 传播取消；受结构预算约束的同步解析不可强制抢占 |
| 认证 | 每个 HTTP 请求先执行端点授权，暖缓存也不绕过策略 |

16/32 是实现的受控上限，不是已批准的生产吞吐或容量结论。这里约束活跃读取者及其版本引用，不承诺特定 GC 时刻的常驻内存。主机应根据实际文档大小、上游延迟及更新频率做部署验收。自定义宿主代码若不配合取消，不能保证立即结束；名额和旧快照仍被计入上述界限。

`MapSwaggerDocumentAggregation` / `MapSwaggerDocumentMerge` 对 `ConfigurationChanged`、`Busy`、`MergeDisabled` 返回 HTTP 503；`Timeout` 返回 504，撤销后的未知服务返回 404。端点只输出固定错误码，设置 `no-store` 与 `nosniff`，不序列化 URI、凭据、上游响应或内部异常。合并规则未启用时，已映射的合并端点返回 `MergeDisabled`，不发起上游访问。

## 验证

Catalog 定向测试 15 项、Aggregation 全项目 113 项通过。覆盖无效更新保留缓存、凭据/URI/路由一起切换、并发发布冲突、旧获取与多源合并取消、16 名额无队列、清空与 Dispose；真实 Kestrel 覆盖 PathBase、401/403、暖缓存授权、调用方 headers/query 不转发、上游 Cookie 不重放和固定 503 错误。独立 nupkg consumer 还验证公开 API 更新、撤销和禁用合并。

名额测试请求 17 次，实际同时挂起 16 个不同版本的测试 handler，第 17 次拒绝，目录入口最大排队数为 0；释放后全部旧请求拒绝返回，下一次当前版本请求可成功。它验证入场与退休边界，不是 16 路真实网络吞吐测试。

证据位于 `artifacts/continuation-20261203/aggregation` 与 `package-net10`。`aggregation-continuation.trx` 是取消观察测试竞争导致的首轮诊断失败，最终证据为 `aggregation-final.trx`；修正测试为等待上游实际收到取消异常后，定向与完整项目均通过。

```powershell
dotnet test tests/Bing.Extensions.Swashbuckle.Aggregation.Tests -c Release
pwsh -File eng/verify-optional-package-consumer.ps1 -Framework net10.0
```
