# XML 继承选择语法的受限扩展计划

**目标：** 为 `path` 和旧版 `select` 提供可预测、可审计的常见选择能力，并保留已有继承的参数映射、局部覆盖和资源预算。

**语法方案：** 成员级选择顶层节，例如 `summary | param[@name='value'] | response[@code="200"]`，可使用 `/` 前缀及 `*`。节内可选择对应来源节的直接子元素（例如 `para[@id='note'] | c`）或 `node()`，也可用 `/remarks/node()` 选择唯一来源节的内容。选择器使用有限长度和有限分支；属性仅支持字面量相等比较；不执行通用 XPath。节点按来源顺序输出、重复分支不重复复制；路径未匹配时不复制内容，节内隐式上下文必须能确定唯一来源节。只支持无命名空间的选择名称，无法表达的语法报包含成员和位置的诊断；同一继承节点不能同时指定 `path` 与 `select`。

**影响分析：** ChangedFiles 为 XML 继承解析器、XML 测试和使用文档；ChangedProjects 为核心库与其测试项目；ChangedPublicContracts 为以前拒绝的限定选择表达式现在参与聚合；ChangedRuntimePaths 为启用 XML 继承的文档聚合；ChangedProviders 为 XML 解析器；ChangedTFMs、ChangedBuildPackaging、ChangedBenchmarkHarness 均无；ChangedDocsOnly 为否；AffectedDependents 为使用选择器和 XML 注释聚合的宿主；RiskLevel 为 MEDIUM。先运行新增场景和拒绝边界，再运行 net6/net10 XML 回归、真实 Swagger 生成与核心五目标构建；不因本范围变更重复无关 SDK、缓存或性能测试。

## TODO

- [x] 增加成员级、节内、参数改名、局部覆盖、联合去重和真实 Swagger 生成的失败用例。
- [x] 增加不支持语法、命名空间、空结果、歧义、循环、预算和关闭继承的边界用例。
- [x] 实现有限语法解析及节点筛选，复用现有解析、复制预算和诊断。
- [x] 运行定向红绿测试、两目标 XML 回归及五目标核心构建，完成独立复核。
- [x] 更新功能状态、使用说明及本轮验证证据，保留历史候选身份。
