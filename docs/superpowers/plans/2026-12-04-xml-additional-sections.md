# XML 继承补充注释节实施计划

**Goal：** 扩展 F06 的常见直接嵌套继承，使文档描述和泛型参数说明能复用来源内容。

**Solution：** 在现有 `summary`、`param`、`returns` 基础上支持 `remarks`、`value`、`example` 和 `typeparam` 的直接空继承标记。前三者要求来源存在且只有一个同名节。`typeparam` 的来源和目标都是可反射方法时按方法自身的泛型参数位置匹配；都是类型且存在继承关系时依据实际类型实参映射，处理参数重排和部分闭合；无继承关系的显式引用按声明位置匹配，仅有 XML 时按名字匹配。已闭合或无法映射的参数引用、多条继承绑定及多个来源参数指向同一目标而无法区分时报告位置，不能静默猜测。复制内容中的 `typeparamref` 按同一映射单次改名；方法所属类型的泛型参数不推测映射。与原功能一样保留本地前后内容，缺失/歧义/循环或不支持语法报告位置，成员级与嵌套继承继续共享复制预算，预算在复制前计入改名后的长度。`path`/`select`、更深层嵌套及其他节不包含在本次范围。

## TODO

- [x] 确认现有上游 Swagger 消费语义和泛型反射边界；添加先失败的定向用例，覆盖各节、反射改名、仅 XML 匹配、重名歧义、位置诊断和预算。
- [x] 实现扩展及复制片段的 `typeparamref` 映射，保持源 XML 和本地片段不变。
- [x] 运行目标测试、net6/net10 XML 回归和真实 Swagger 描述集成，构建核心五目标；针对变更进行独立复核。
- [x] 更新功能索引、接入说明和本轮证据，保留历史候选身份。

## Change Impact Analysis

ChangedFiles：XML 继承解析器、核心 XML 测试和使用文档。ChangedProjects：核心库及其测试项目。ChangedPublicContracts：此前拒绝的四类直接嵌套继承现可解析；复制片段中可确定的 `typeparamref` 随泛型参数改名。ChangedRuntimePaths：显式启用 XML 聚合和继承解析的文档生成。ChangedProviders：XML 解析器；ChangedTFMs、ChangedBuildPackaging、ChangedBenchmarkHarness：无。ChangedDocsOnly：否。AffectedDependents：使用泛型 XML 注释或上述节继承的宿主。RiskLevel：MEDIUM；先运行局部红绿回归，再运行两目标 XML 测试、实际 Swagger 集成和五目标构建；不重复未受影响的 SDK、浏览器和性能测试。
