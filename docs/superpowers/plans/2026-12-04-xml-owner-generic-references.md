# XML 成员所属类型的泛型引用映射计划

**目标：** 避免方法、属性或字段从泛型所属类型继承注释时，复制的 `typeparamref` 静默保留不正确的源参数名。

**方案：** 保留类型和泛型方法现有的参数节映射，另为成员所属类型建立泛型参数映射。真实基类或接口按反射得到的实际类型实参处理重排和部分闭合；无继承关系的显式成员引用只按同名参数匹配，不猜测位置。`typeparamref` 的源名称先匹配方法自身泛型参数，再匹配所属类型参数；如果所属类型引用映射后被目标方法参数遮蔽，或者所属类型参数本身无法唯一映射，则附带位置拒绝。复制和预算预检使用相同映射，不能修改来源或本地片段。只有 XML 而无反射成员信息时继续保留原名。

## TODO

- [x] 先添加失败测试，覆盖成员级和节内继承、方法和属性、实际基类和接口重排、局部闭合、同名遮蔽、歧义及目标位置诊断。
- [x] 实现分离的成员所属类型作用域，并保证复制及预算预检使用相同映射。
- [x] 运行 net6/net10 XML 回归、实际 Swagger 集成和核心五目标构建，进行独立复核。
- [x] 更新接入说明、当前功能状态和本轮证据，保留上一候选的历史身份。

## Change Impact Analysis

ChangedFiles：XML 继承解析器、XML 回归测试与使用文档。ChangedProjects：核心库及测试项目。ChangedPublicContracts：可反射成员所属类型的 `typeparamref` 从保留原名改为按实际继承关系映射；无法唯一映射的引用从原样保留改为诊断。ChangedRuntimePaths：启用 XML 聚合和继承解析的文档生成。ChangedProviders：XML 解析器；ChangedTFMs、ChangedBuildPackaging、ChangedBenchmarkHarness：无。AffectedDependents：使用泛型所属类型成员注释继承的宿主。RiskLevel：MEDIUM；执行新场景红绿验证、两目标 XML 回归、真实 Swagger 测试和五目标构建；不重复无关 SDK、浏览器或性能测试。
