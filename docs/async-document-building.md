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

## 保留边界

不在同步过滤器中阻塞等待 Task。Provider 接口没有 CancellationToken，准备器接收令牌，协调器在生成前后和发布时检查；正在执行的同步过滤器不能被强行中断。导出文件仍遵循原有“全部生成后写入”的目录策略，不承诺多文件事务。

FV 的 Validator 本身仍需满足同步过滤器生命周期；本入口不会自动把任意 async-only Validator 转成静态规则。可将异步读取的配置冻结后由可同步释放的描述 Validator 消费；组合测试覆盖 Examples 与 FV 同时读取同一准备快照及请求规则更新。普通在线文档若依赖这种准备数据，应使用后台发布端点，并由宿主保护该端点。

测试：核心 `DocumentBuildTests` / `DocumentPublicationTests`，FV `LifecycleAndExportTests.Async_preparation_snapshot_reaches_examples_and_validation_in_their_own_scopes`；证据写入 `artifacts/followup-20261203`。
