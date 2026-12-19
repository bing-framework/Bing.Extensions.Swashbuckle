# 按租户与权限隔离文档

本能力在可选 `Bing.Extensions.Swashbuckle.Aggregation` net10 包中独立启用，不依赖静态远程聚合缓存。宿主必须提供可信身份解析与实际内容过滤；缓存不推断租户，不替代授权。

```csharp
services.AddScoped<ISwaggerTenantContextResolver, HostTenantResolver>();
services.AddScoped<ISwaggerTenantDocumentSource, HostTenantDocumentSource>();
services.AddSwaggerTenantDocuments(options =>
{
    options.DocumentNames.Add("v1");
    options.MaximumEntries = 128;
    options.MaximumDocumentBytes = 4 * 1024 * 1024;
    options.MaximumTotalBytes = 32 * 1024 * 1024;
    options.MaximumConcurrentBuilds = 4;
    options.Lifetime = TimeSpan.FromMinutes(1);
    options.BuildTimeout = TimeSpan.FromSeconds(30);
});

app.UseAuthentication();
app.UseAuthorization();
app.MapSwaggerTenantDocuments("DocumentReaders");
```

`HostTenantResolver` 实现 `ValueTask<SwaggerTenantContext?> ResolveAsync(HttpContext, CancellationToken)`。它只从宿主验证过的 Cookie/JWT/IdP 身份和服务器权限状态生成 `new SwaggerTenantContext(tenantId, accessPartition, authorizationVersion, configurationVersion)`；无有效租户或权限撤销时返回 null。原始 `X-Tenant`、query、URL 中的租户值不能作为可信来源。`AccessPartition` 标识等价可见权限集合，不能仅用租户 ID 或全局权限版本代替：reader/admin、不同用户的字段权限必须分区；可使用宿主计算的稳定权限摘要。

`HostTenantDocumentSource` 实现 `Task<byte[]> BuildAsync(SwaggerTenantContext, string documentName, CancellationToken)`，返回已经完成该租户/权限过滤的 UTF-8 文档，格式沿用[独立文档读取规则](aggregation.md)：Swagger 2.0、OpenAPI 3.0 或 3.1 的 JSON/YAML。每次缓存未命中在独立 DI scope 内调用，支持异步释放；源、临时凭据和 scoped 服务都不会进入缓存。可以在源内接入 [异步构建](async-document-building.md)，但租户状态必须显式传入准备服务，不能假设请求 scope 与构建 scope 共用实例。禁止将用户专属上游文档直接放进固定服务的 `ISwaggerDocumentAggregator` 共享缓存。

端点默认 `/swagger/tenant/{documentName}`，只接受配置白名单中的文档名。处理顺序是宿主认证与策略授权、再次确认已认证身份、可信租户解析、隔离缓存读取。即使已有暖缓存，匿名为 401、策略拒绝为 403，仍会重新解析可信上下文；客户端 ETag 不跳过流程。响应为 no-store，不生成 304，也不允许共享代理缓存文档。

缓存键为全部五项：租户、权限集合、权限版本、配置版本、文档名。内容校验成功且异步 scope 完全释放之后才发布，返回字节副本。过期不返回旧文档；失败、取消、错误格式、容量超限与释放失败均不发布。条目数/总字节按 LRU 有界，过期条目在写入时清理，并限制同时构建数量。超时包含等待构建槽位、源执行/释放和等待发布锁，内部期限耗尽统一为 `Timeout`（HTTP 504），调用方取消仍保持取消语义。取消为合作式，宿主源也必须观察 CancellationToken。相同冷键可并发构建，首先成功发布的完整快照供同版本请求使用；不会因去重保留请求服务或令牌。

权限变化时宿主更新授权版本/权限摘要，并调用：

```csharp
store.InvalidateTenant(tenantId);
// 全量配置切换或应用管理员操作：store.Clear();
```

`InvalidateTenant("a")` 删除 A 的所有权限和版本快照，阻止失效前该租户已排队或正在运行的构建返回或发布，不影响 B。构建组按完整文档键登记，仅在有未完成请求时保留。失效后的新请求使用新组。`Clear()` 仍撤销所有租户的快照和在途构建。这两个方法只作用于本实例。

宿主必须同步更新策略/解析器，使已撤销身份不能重新构建；缓存失效本身不是账号撤销。已经完成读取并发往客户端的响应无法追回。多实例部署还需把失效通知广播给各实例，并在每次解析时查询一致的权限版本。

## 跨实例失效通知

`AddSwaggerTenantDocuments` 注册单例 `SwaggerTenantCacheInvalidator`。宿主在可信的变更处理程序中选择失效范围。下面三种消息按需选一种，版本由宿主为该目标分配：

| 消息 | 范围 |
| --- | --- |
| `new SwaggerTenantCacheInvalidation("a", version)` | 租户 a 的全部文档和权限版本 |
| `new SwaggerTenantCacheInvalidation("a", version, "v1")` | 租户 a 的 v1，跨权限分区和配置版本 |
| `new SwaggerTenantCacheInvalidation("a", version, "v1", partition)` | 只影响完整分区与 v1 组成的精确键 |

```csharp
var cache = app.Services.GetRequiredService<SwaggerTenantCacheInvalidator>();
var change = new SwaggerTenantCacheInvalidation("a", version, "v1", partition);
await cache.PublishAsync(change, send, cancellationToken);

// 各实例收到消息时：
bool OnReceived(SwaggerTenantCacheInvalidation received) => cache.Apply(received);
```

`partition` 是原快照的 `SwaggerTenantContext`，须与消息的租户一致，且必须同时提供白名单中的文档名。若无法定位旧权限版本，按租户或租户文档失效。每种范围分别判断版本；撤销只阻止匹配的在途和排队任务发布或返回，不会主动中断已经执行的文档源。发送委托、去重窗口和重试约定见[普通缓存通知](cache-restoration.md#跨实例失效通知)。宿主应将两种消息分开传递。

本地验证使用 Kestrel loopback 上真实 HTTP 和测试认证替身，覆盖双租户、reader/admin、权限/配置版本、伪造 tenant 参数、匿名/拒绝、暖缓存撤销及异步释放。另用两个独立 DI 容器和序列化消息验证跨实例失效。测试头仅存在于测试代码，不是生产认证方案。真实 IdP、Redis/消息广播和代理环境仍属 E03 部署验收。
