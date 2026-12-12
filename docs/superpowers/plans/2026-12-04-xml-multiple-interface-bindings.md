# XML 多重接口绑定的成员级消歧计划

**目标：** 当同一泛型接口存在多个不同构造绑定，但某个方法或属性只实现其中一个绑定时，使继承的 `typeparamref` 使用可证明的目标类型参数。

**方案：** 保留来源 XML 成员和目标反射成员，通过目标类型的接口映射、来源成员定义身份及目标方法或属性访问器确定匹配的构造接口。仅当恰好一个绑定能可靠对应具体成员时使用该绑定；零个或多个匹配、不可用接口映射、字段/接口自身及仍无法表达为目标参数的具体或复合类型保持保守拒绝。显式 `cref` 和隐式继承遵循相同判定，复制与资源预算继续共享既有实现。

## TODO

- [x] 添加多绑定的显式/隐式成员、方法/属性和局部继承失败用例，覆盖不唯一、无法映射及不同来源成员的保守拒绝。
- [x] 基于真实接口映射和定义身份筛选唯一绑定，不按方法名或泛型参数位置猜测。
- [x] 运行两目标 XML 回归、实际 Swagger 属性集成、核心五目标构建及独立复核。
- [x] 更新接入说明、当前功能状态和本轮证据，保留已有候选身份。

## Change Impact Analysis

ChangedFiles：XML 继承解析器、XML 测试和功能文档。ChangedProjects：核心库及测试项目。ChangedPublicContracts：原先保守拒绝的多重接口绑定，在成员唯一对应某个绑定时可解析；无法证明唯一的情况仍拒绝。ChangedRuntimePaths：启用 XML 继承的文档聚合。ChangedProviders：XML 解析器；ChangedTFMs、ChangedBuildPackaging、ChangedBenchmarkHarness：无。AffectedDependents：继承泛型接口成员注释的宿主。RiskLevel：MEDIUM；先运行新增用例红绿验证，再运行 net6/net10 XML 回归、真实 Swagger 集成与五目标构建，不重复无关 SDK、浏览器或性能测试。
