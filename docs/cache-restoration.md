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
