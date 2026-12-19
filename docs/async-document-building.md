# 异步文档准备和完整快照发布

`BuildSwaggerAsync` 在独立 DI 作用域内执行异步准备器，再进入宿主 Swagger Provider，最后等待作用域释放并返回独立文档。`ExportSwaggerAsync` 自动执行已注册准备器。普通 `ISwaggerProvider` / Swagger HTTP 中间件仍采用原有同步过滤器契约，不会自动运行准备器。

## 接入准备器

```csharp
services.AddSwaggerEx();
services.AddSwaggerDocumentPreparation<ExamplePreparation>();

public sealed class ExamplePreparation : ISwaggerDocumentPreparation
{
    private readonly IExampleRepository _repository;
    public ExamplePreparation(IExampleRepository repository) => _repository = repository;

    public async Task PrepareAsync(SwaggerDocumentBuildContext context, CancellationToken token)
    {
        var example = await _repository.LoadAsync(context.DocumentName, token);
        context.Add("order-example", JsonSerializer.Serialize(example));
    }
}
```

`IExampleRepository` 是宿主自己的异步数据源。准备器按注册顺序执行，注册为 scoped，同一准备器类型不重复注册。其依赖可以仅实现 `IAsyncDisposable`，异步释放会被等待；旧 DI 不支持异步释放时保持其原有同步释放能力。

同步 Examples Provider、文档过滤器或静态规则描述器注入 `SwaggerDocumentSnapshotAccessor`，读取 `Current.Values["order-example"]` 并反序列化到自己的对象。访问器是每个应用独立的 singleton，其实例级 AsyncLocal 能跨越 Examples/FV 内部新建的 scope。不同并发构建隔离；嵌套构建结束后恢复外层；构建结束后清空当前 frame。

快照只保存字符串，禁止把服务实例、Validator、懒枚举或捕获 scoped 依赖的委托放进快照。键重复时失败；冻结后无法继续写入。需要多个字段时使用独立键或序列化结构。准备用的可变对象不能直接共享给过滤器。

```csharp
var document = await services.BuildSwaggerAsync("v1", cancellationToken: token);
await services.ExportSwaggerAsync(options =>
{
    options.DocumentNames.Add("v1");
    options.OutputDirectory = "artifacts/openapi";
}, token);
```

新构建入口每次重新生成。本库缓存检测到准备快照会直接调用底层生成器，不读取或污染普通缓存。没有准备器的既有导出仍使用正常缓存路径。自定义 Provider 被保留；如果它自行实现缓存，必须自行按准备数据隔离或在快照存在时旁路。本库不能识别任意宿主缓存键。

## 后台发布和在线读取

宿主可将下面的存储注册为 singleton，并显式选择容量。此例数值只是接入示例，不代表批准的生产容量：

```csharp
var publications = new SwaggerDocumentPublicationStore(
    capacity: 16, maximumDocumentBytes: 8 * 1024 * 1024);
services.AddSingleton(publications);

// 在宿主自己的后台任务中，根服务容器会建立独立作用域。
bool published = await rootServices.PublishSwaggerAsync(
    publications, "v1", TimeSpan.FromMinutes(10), cancellationToken: stoppingToken);

// HTTP 端点先完成身份认证和授权，再读取。
if (!publications.TryGet("v1", out var snapshot))
{
    // 宿主选择返回 503（尚未就绪/已过期），并在健康检查中反映状态。
}
else
{
    // application/json；snapshot.Json 已是完整不可变文档。
    // 需要修改 OpenApiDocument 时使用 snapshot.ReadDocument() 获取独立副本。
}
```

行为明确如下：

- 首次成功发布前没有可读值；默认不返回过期文档。宿主显式调用 `TryGet(name, allowExpired: true, out snapshot)` 才能读取过期值，并应利用 `PublishedAt` / `ExpiresAt` 在健康检查和响应策略中反映陈旧状态。
- 构建、异步释放、序列化、大小检查或取消失败均不覆盖旧值；发布是单次锁内替换，读者只能取得完整版本。
- 每次刷新有单调递增序号；已经完成的新版本不能被较旧的并发构建覆盖，即使新版本因容量已被淘汰。
- 容量按文档数限制，单份按 UTF-8 JSON 字节限制，容量满时淘汰最早发布的文档。活跃刷新元数据只保留至对应调用结束；宿主仍需限制后台任务并发量。
- `Clear()` 撤销已发布内容，也使此前启动的刷新不能重新发布。方法返回 `false` 表示已有新版本或刷新期间发生清空，不表示构建异常。
- 存储按文档名分区，Host/BasePath 必须在该文档的后台任务中保持固定；不同部署路径需不同文档名或独立存储。此存储不直接用于用户/租户专属内容。

## 启动预热与周期刷新（net6 / net10）

默认不创建后台任务。下面同时展示两条独立路径，实际应用可只选其一。普通缓存依赖 `AddSwaggerCaching`；异步发布依赖单例 `SwaggerDocumentPublicationStore`，并不要求启用普通缓存。

```csharp
// 在现有 AddSwaggerGen 注册之后
services.AddSwaggerCaching(o => o.EnableMetrics = true);
services.AddSingleton(new SwaggerDocumentPublicationStore(8, 4 * 1024 * 1024));
services.AddSwaggerDocumentRefresh(o =>
{
    o.RunOnStartup = true;
    o.Interval = TimeSpan.FromMinutes(10);
    o.RetryCount = 2;
    o.RetryDelay = TimeSpan.FromSeconds(5);
    o.AddCache("v1", host: "api.example.com", basePath: "/api", jobName: "v1-cache");
    o.AddPublication("v1", TimeSpan.FromMinutes(30), jobName: "v1-published");
});

// 在宿主已有的管理入口通过 DI 取得 manager (SwaggerDocumentRefreshManager)
var published = await manager.RefreshAsync("v1-cache", cancellationToken);
var status = manager.GetStatus("v1-cache");
```

- 普通任务只预热文档名、Host、BasePath 和当前 ApiExplorer 版本完全匹配的缓存键。调用方使用默认的 null 时，任务也应省略对应参数。普通任务直接调用 SwaggerGenerator，不执行异步准备器，不能从正在执行的准备上下文填充普通缓存。成功恢复后才替换快照；失败保留之前仍有效的条目，不延长旧 TTL。失效、清空或缓存已切换至更新版本时，旧刷新不重新写入。
- 发布任务调用现有 `PublishSwaggerAsync`，遵守作用域释放、容量、过期和版本规则。任务名默认等于文档名，必须唯一。普通缓存允许同名文档的不同 Host/BasePath 任务；发布存储按文档名分区，同一文档只允许一个发布任务。宿主自行提供读取端点和访问控制。
- 默认等待首轮预热，`Interval = null` 时不重复执行。设置 `RunOnStartup = false` 可跳过启动预热。调度按注册顺序逐个刷新，整轮完成后再等待间隔。单项失败不阻塞其余任务；额外重试默认 0 次，最多 10 次，等待可取消。周期和重试间隔支持 1 到 2147483647 毫秒。底层 Provider 不支持强制中断，启动等待可能受其耗时影响。
- 手动刷新只接受已注册的任务名。已有同任务运行、发布被替代或失败耗尽重试均返回 false，调用方取消会传播取消。状态记录最近轮次、尝试次数、起止时间、最近成功时间及最近失败时间和异常类型，不记录异常原文。成功重试后仍可查看上次失败。所有状态仅在当前应用进程内有效。

## 保留边界

不在同步过滤器中阻塞等待 Task。Provider 接口没有 CancellationToken，准备器接收令牌，协调器在生成前后和发布时检查；正在执行的同步过滤器不能被强行中断。导出文件仍遵循原有“全部生成后写入”的目录策略，不承诺多文件事务。

FV 的 Validator 本身仍需满足同步过滤器生命周期；本入口不会自动把任意 async-only Validator 转成静态规则。可将异步读取的配置冻结后由可同步释放的描述 Validator 消费；组合测试覆盖 Examples 与 FV 同时读取同一准备快照及请求规则更新。普通在线文档若依赖这种准备数据，应使用后台发布端点，并由宿主保护该端点。

测试：核心 `DocumentBuildTests` / `DocumentPublicationTests`，FV `LifecycleAndExportTests.Async_preparation_snapshot_reaches_examples_and_validation_in_their_own_scopes`；证据写入 `artifacts/followup-20261203`。
