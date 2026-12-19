# 文档缓存的可选对象图恢复

默认缓存仍在每次读取时从 JSON 恢复独立文档。现在可显式选择对象图候选：首次生成仍序列化为同样的 OpenAPI JSON，再解析一次保存私有模板，后续通过带引用映射的深复制返回副本。

```csharp
services.AddSwaggerCaching(options =>
{
    options.RestorationMode = SwaggerCacheRestorationMode.ObjectGraph;
    options.Capacity = 64;
    options.EntryLifetime = TimeSpan.FromMinutes(10);
});
```

容量和时长是示例配置，需要由宿主根据文档大小选择。缓存键、同键并发合并、失败淘汰、ApiExplorer 版本切换、TTL、容量淘汰及 Clear/Invalidate 保持相同语义。异步准备构建仍旁路这两种缓存模式。

复制器处理已知 OpenAPI 模型、字典、列表、集合、Any、二进制值、callback/link 的运行时表达式；引用映射保留共享子图和循环引用，HostDocument 指向新文档。未知扩展、未知注解、非常规 comparer 或工作区对象不猜测复制语义，回退到既有 JSON 恢复，不把可变对象共享给调用者。JSON 仍是规范快照；扩展原本就依赖序列化行为，自定义 CLR 类型身份不作为缓存保证。

与现有路径相同，UInt64 精确 Any 和 schema decimal 边界保留；这不是对任意 OpenAPI Reader 数值语义的扩展，也不修复生成 SDK 的 number 精度问题。

## 同语义测量

2026-12-03，Windows、.NET 10.0.11、Release。同一固定 ApiExplorer 数据、同一输入 JSON，每种路径预热三次；以下为指定迭代次数的总量，不是单次延迟或生产阈值。过滤器成本是确定性纯 CPU 工作。所有比较先验证两种恢复的序列化结果一致。

| 接口 / 迭代 / 过滤器工作量 | 直接生成 ms | JSON 恢复 ms | 对象图 ms | JSON 分配 bytes | 对象图分配 bytes |
| --- | ---: | ---: | ---: | ---: | ---: |
| 50 / 40 / 0 | 12.12 | 13.23 | 4.41 | 27,427,304 | 11,991,080 |
| 500 / 20 / 0 | 43.25 | 85.34 | 67.94 | 132,604,208 | 57,716,976 |
| 2000 / 10 / 0 | 315.87 | 581.77 | 342.05 | 276,951,088 | 118,594,456 |
| 500 / 20 / 50,000,000 | 840.89 | 89.36 | 59.65 | 132,610,544 | 57,716,856 |

证据为 `artifacts/followup-20261203/performance/cache-graph-probe-net10.trx`，测试 `CachePerformanceProbe.Compare_json_and_graph_restoration_on_identical_documents`。这是独立的候选策略比较，不把它写成旧版本到新版本的生产性能提升。旧探针结果仍保留原身份。

对象图模式减少这些样本的恢复分配，但增加每个缓存项的常驻模型，并有首次解析/复制及类型访问计划初始化成本；这里没有测量峰值或常驻内存，也没有目标业务真实文档。简单文档仍可能直接生成更快。默认策略不自动替换，正式性能/容量阈值和真实应用选择由维护者决定。

## 可选运行指标（net6 / net10）

在现有 `AddSwaggerCaching` 配置中设置 `o.EnableMetrics = true`，用 `MeterListener` 或宿主的指标收集器订阅 `Bing.Swashbuckle.Cache`。默认关闭，不添加文档名、主机、路径或租户标签。

| 指标 | 含义 |
| --- | --- |
| `swagger.cache.requests` | 按 `result` 计数：`hit` 为直接命中，`miss` 为新建生成任务，`wait` 为共享在途任务。直接命中率按 hit / 三者之和计算。 |
| `swagger.cache.build.duration` / `swagger.cache.restore.duration` | 生成和恢复耗时直方图，单位毫秒。包含主动刷新和发布到普通缓存前的恢复检查。 |
| `swagger.cache.graph.fallbacks` | 选择对象图后转用 JSON 恢复的次数。 |
| `swagger.cache.entries` / `swagger.cache.json.bytes` | 当前保留的完成条目数及快照 UTF-8 总字节数，包含尚未被清理的过期条目；不等于 CLR 堆、对象图或进程常驻内存。 |

主动刷新不计入用户请求数。详见[启动预热、手动刷新和调度](async-document-building.md)。

## 跨实例失效通知

`AddSwaggerCaching` 在 net6/net10 注册单例 `SwaggerCacheInvalidator`。不调用它时，原有 `ISwaggerDocumentCache.Clear/Invalidate` 仍只影响本机。通知不触发自动刷新，不涉及异步发布存储、远程服务聚合或[租户文档](tenant-documents.md#跨实例失效通知)。

宿主在数据变更提交后，给每个精确目标分配递增的正整数版本，通过已有的消息通道**广播给所有实例**。以下 `send` 是宿主提供的 `Func<SwaggerCacheInvalidation, CancellationToken, Task>`，接收端将反序列化后的同类型消息传给 `Apply`：

```csharp
var cache = app.Services.GetRequiredService<SwaggerCacheInvalidator>();
var change = new SwaggerCacheInvalidation("v1", version, "api.example.com", "/orders");
await cache.PublishAsync(change, send, cancellationToken);

// 在每个实例的订阅回调中，只接收，不再转发。
bool OnReceived(SwaggerCacheInvalidation received) => cache.Apply(received);
```

- 按文档名、Host、BasePath 精确匹配，区分大小写，`null` 只匹配 `null`，不是通配符。通知版本与本机 ApiExplorer 版本无关。原有请求可完成，但不能再将旧结果写回；同键的在途刷新也会失去发布资格。
- `Apply` 接受新版本返回 `true`，即使当时没有快照；同一目标的重复和乱序旧版本返回 `false`。版本按目标分别记录，不要求不同目标共用顺序。宿主应让多个写入方使用同一版本来源。
- `PublishAsync` 先检查取消，在本地应用后再调用发送委托。远端发送失败会向调用方报错，不恢复已经失效的快照。重试可使用原消息：即使本机已处理，仍会调用发送委托。接收端用 `Apply`，避免消息回送循环。
- 普通缓存、租户缓存分别按 `Capacity`、`MaximumEntries` 限制记忆的目标数量，按首次进入顺序淘汰。版本记录不随本地清缓存删除；实例重启或目标离开窗口后，重放可能额外触发失效，不会写入旧数据。

库不启动消息客户端，也不保存消息。应用隔离、可信来源、每个实例的订阅、失败重试和断线补偿由宿主负责。通知只表示需要丢弃快照，不是数据同步或可靠投递协议。

## Redis Streams 示例

按[双实例配置](enterprise-authorization.md#redis-双实例示例)启用 .NET 10 宿主，服务注册见 [RedisDocumentation.cs](../samples/Bing.Samples.Api_v10/RedisDocumentation.cs)。在可信变更处理程序中，提交成功后用目标对应的业务版本发布：

```csharp
var cache = services.GetRequiredService<SwaggerCacheInvalidator>();
var stream = services.GetRequiredService<RedisInvalidationStream<SwaggerCacheInvalidation>>();
await cache.PublishAsync(new SwaggerCacheInvalidation(documentName, version, host, basePath),
    stream.SendAsync, cancellationToken);
```

示例没有暴露管理端点，也不自动拦截本地清理。写入失败由调用方重试同一消息。只允许可信的生产者写入流，版本不能用各进程独立的计数器。

- 每个进程独立轮询 `<应用名>:documents`，间隔一秒，不使用共享消费组。消息为 `json` 字段中的 `SwaggerCacheInvalidation`。接收调用 `Apply`，不会回送。
- [读取器](../samples/Bing.Samples.Api_v10/RedisInvalidationStream.cs)保留最近 512 条通知，连接暂时中断后从上次处理位置补读。历史被裁剪、流被删除或首次读取时历史已满，无法确认没有缺口，则清空该实例的对应缓存，再处理可用记录。格式无效的记录记警告并跳过。连接中断期间缓存可能仍有旧值，不能用通知替代实时授权。
- 示例自动注册普通文档流。租户宿主可单独注册 `RedisInvalidationStream<SwaggerTenantCacheInvalidation>`，使用不同的流键、`SwaggerTenantCacheInvalidator.Apply` 和 `SwaggerTenantDocumentStore.Clear`，不要把两类消息混写。游标仅保留在内存，适合进程重启后本地快照也为空的场合。
