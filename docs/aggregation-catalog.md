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

配置目录不轮询任何发现服务，也不在发布时发起网络请求。宿主可以在已有 Consul、配置中心或网关路由回调中构造候选快照，再调用 `Update`；发现服务认证、服务 ID 到 URI 的映射及凭据来源由宿主负责。不增加 Ocelot/Consul 依赖，不接受请求方提供的 URL、query、Cookie 或 Authorization 作为上游配置。

## 一致性和失败语义

- 初始版本为 1。候选白名单、URI、请求头、预算与可选合并规则全部通过校验后，版本递增并原子发布；无效候选不改变现有配置、缓存或版本。
- `Current` 和发布结果只提供 `Revision`、只读 `ServiceIds`、`MergeEnabled`，不暴露 URI 或凭据。原 options 后续变更不会修改已发布快照。
- `expectedRevision` 支持比较后交换。即使省略该参数，候选校验期间发生其他更新也会抛出 `SwaggerAggregationConfigurationConflictException`。宿主应重新读取当前版本、重新评估发现结果，再决定是否发布；不要盲目重放过期结果。
- 每次获取或合并绑定一个版本。合并的上游 URI、凭据、缓存、组件命名空间和路由规则不会跨配置版本混用。新版本有独立空缓存，即使服务 ID 不变也不会复用旧凭据获取的文档。
- 发布将旧版本标记退休并发送取消。尚未完成的旧请求返回 `ConfigurationChanged`，不会回填新缓存或返回部分合并。已在发布前完成的结果无法撤回；响应完成与配置发布按内部锁的先后顺序判定。
- 调用方取消保留 `OperationCanceledException`。内部超时为 `Timeout`；可更新入口的超时覆盖整次合并，包括多个上游。旧快照在最后一个读取者退出后释放，整个目录共用一个 HTTP 客户端，目录关闭时释放一次。

内建客户端禁止重定向和 Cookie 容器，沿用 [上游解析与传输限制](aggregation.md)。合并仍只接受 [OpenAPI 3.0 JSON](aggregation-merge.md)。同一配置版本不代表上游文档内容是分布式事务；需要内容一致性时应配置不可变版本文档 URI。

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
