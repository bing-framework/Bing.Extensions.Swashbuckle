# 离线组合模型与 SDK 带点路径实施计划

**Goal：** 在现有协议和依赖范围内，增强离线文档对组合模型的可读性，并允许 number-wire SDK 使用带普通句点的单段路径参数。

**Architecture：** 离线阅读器只展示各组合分支及其直接属性，不推断 allOf 合并或 oneOf/anyOf 必填语义；引用仅查找本地文档，保留原始定义并限制分支展开。SDK 在投影器、C# 和 TypeScript 路由器中一致接受非空 `[A-Za-z0-9._~-]+`，单独拒绝 `.` 和 `..`；重叠模板与静态路径优先规则同步验证。

**Constraints：** 不改版本、依赖、线上协议和业务基线，不暂存或发布；保留既有未提交工作和历史证据。独立子任务使用 gpt-6.1-sol / max。

## TODO

- [x] 阅读器先补 HTML / Markdown 的组合分支、直接属性、必填、链接、转义、未解析引用和展开上限失败用例。
- [x] 实现请求/响应及模型中的 allOf/oneOf/anyOf 类型展示；模型索引按分支显示直接属性，保留原始 JSON。
- [x] 在 net6/net10 跑定向与完整 Export 测试，验证断网 Chromium 中的搜索、锚点及移动布局；验证现有打印阅读树保留新增内容。
- [x] SDK 测试先行：带点值、点段/编码拒绝、模板歧义、静态路径优先、真实生成客户端 HTTP，以及 Chromium 消费。
- [x] 独立复核发现深度上限短路节点预算；补红灯、修复并重跑相关导出/浏览器/打印验证。
- [x] 更新接入说明和当前 TODO；旧候选记录保持历史身份。

## Change Impact Analysis

ChangedFiles/Projects：核心离线 Renderer 和 Export 测试；独立 number-wire 投影器、两语言路由器和 SDK 消费者测试。ChangedPublicContracts：离线 HTML/Markdown 阅读内容和模型锚点增加；SDK 路径参数字符集扩大，原 HTTP 数值协议不变。ChangedRuntimePaths：离线导出、PDF/Word 共用的 HTML 阅读树、SDK 操作匹配。ChangedProviders：无。ChangedTFMs：无；验证核心 net6/net10 及现有 SDK 两目标。ChangedBuildPackaging：无版本或依赖变化。ChangedBenchmarkHarness：无。AffectedDependents：离线文档读者和显式接入 SDK 的消费者。RiskLevel：MEDIUM；先定向失败/成功测试，再运行受影响 Export 与 SDK 完整矩阵、浏览器和打印消费者，不以其证明远程 CI 或生产性能。

## 已知边界

组合分支是直接结构的只读展示，不是完整 JSON Schema 校验器；循环、缺失和外部引用不触发网络加载。SDK 不支持 Unicode 或百分号编码的参数；URL/Request/HttpClient 在适配器之前已经规范化的值无法恢复。外部业务批准、远程 CI、实际 SSO 和生产性能验收沿用现有状态。
