# XML 多重接口绑定的可空签名：实现记录

更新：2026-12-05（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 与未提交工作区；完整功能索引见 [功能 TODO](feature-status.md)。这里处理的是此前已列出的 F06-NULLABLE 方案，不把其他 XML 扩展或产品验收标为完成。

## 已完成 TODO

- [x] **F06-NULLABLE-BASE：** 对公开接口 `new` 成员的多重绑定消歧，除了已有 CLR 签名检查，还比较参数、返回值及属性访问器的可空引用注解；方法泛型参数和约束中的 `notnull`、`class?` 及嵌套注解也参与检查。签名不一致时不选择该来源。
- [x] 按原始声明解码 `NullableAttribute` / `NullableContextAttribute`，避免将已构造类型的形状直接套用到原始注解数组。通过程序集元数据读取接口实参与泛型约束上的注解；显式可空实参替换或无法取得可靠元数据时保守拒绝。C# 样本中由中间接口继承的普通和可空实参均有测试。
- [x] 缺少特性依赖或元数据文件不可用时，比较器对相关反射异常返回无法确认；相关来源在需要唯一绑定时不被选中。补充相同、不同、未知和异常边界的自动化测试与接入说明。
- [x] 保留既有 API、目标框架和包版本声明。实现新增对 `System.Reflection.Metadata` 的直接运行时使用：旧 netstandard2.0 构建目前通过现有依赖链传递取得 1.4.2，.NET Core 运行时提供对应程序集。未修改包引用声明，但这个传递依赖仍是需要关注的兼容边界；本轮没有执行新包消费测试。

## 验证与证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 初始反例 | 27 项中 17 项因不同或缺失注解未被拒绝而失败；10 项相同注解通过 | TRX（`artifacts/xml-nullability-20261205/red/nullable-red.trx`） |
| 中间接口样本 | 普通、可空实参各覆盖隐式/显式引用，4/4；样本编译器为目标接口生成了扁平接口元数据 | TRX（`artifacts/xml-nullability-20261205/transitive-red/transitive-red.trx`） |
| 缺失特性依赖 | 模拟反射异常的自动化用例先失败后通过；独立复核另用真实缺失依赖程序集在 net6/net10 验证 | RED（`artifacts/xml-nullability-20261205/attribute-red/attribute-red.trx`）、定向 GREEN（`artifacts/xml-nullability-20261205/green-review/nullable-green.trx`）、独立复核（`artifacts/xml-nullability-20261205/final-v1/metadata-survey/review-v2/REVIEW.md`） |
| net6 XML 与边界测试 | 308/308，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-nullability-20261205/final-v1/xml-net6.trx`） |
| net10 XML 与边界测试 | 308/308，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-nullability-20261205/final-v1/xml-net10.trx`） |
| 五目标 Release 重建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 通过；10 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-nullability-20261205/final-v1/build.log`） |
| 旧目标运行探针 | 实际核心库 netstandard2.0 和 netcoreapp3.1 在 .NET 3.1.32、net5.0 在 .NET 5.0.17 上分别通过相同/不同注解探针；只调用内部比较器，不等于完整应用或包消费 | 源码和驱动（`artifacts/xml-nullability-20261205/runtime-probe/`）、netstandard（`artifacts/xml-nullability-20261205/runtime-probe/netstandard2.0-3.1.32.log`）、netcoreapp3.1（`artifacts/xml-nullability-20261205/runtime-probe/netcoreapp3.1-3.1.32.log`）、net5（`artifacts/xml-nullability-20261205/runtime-probe/net5.0-5.0.17.log`） |
| 编译器元数据调查 | 五个 SDK 编译相同 C# 8 样本，并在五个运行时反射，25 份归一化输出一致；仅证明所列样本，不推广至全部编译器和语法 | 调查（`artifacts/xml-nullability-20261205/final-v1/metadata-survey/SURVEY.md`）、输出哈希（`artifacts/xml-nullability-20261205/final-v1/metadata-survey/matrix-normalized-hashes.csv`） |
| 候选身份 | 源码、测试、文档与构建/测试产物记录 SHA-256，历史输出不当作当前候选 | 候选清单（`artifacts/xml-nullability-20261205/final-v1/candidate-manifest.json`） |

最终测试仅覆盖 net6/net10 的 XML 测试类及新增边界类；另外三个目标的运行探针只有上述六次简单判断。未执行完整解决方案、全量包消费、远程 CI、部署验收或性能基准。使用程序集元数据会带来文件读取和缓存，尚无生产负载测量，也不声称性能收益。

## 未完成与建议方案

- [ ] **F06-NULLABLE-EXT / DEFERRED：** 可空实参与具体或复合实参替换后的完整注解推导尚未支持，不能可靠判断时会保守拒绝。建议先将声明的可空节点与实际绑定分开建模，对每次类型参数替换组合注解，覆盖嵌套泛型、数组、值类型与多条绑定，并以真实编译器诊断和引用结果验证冲突语义。
- [ ] **F06-NULLABLE-LOAD / DEFERRED：** 内存加载、单文件、裁剪及程序集文件不可读取或 MVID 不一致时，部分需要消歧的继承会拒绝；特殊 CLR 元数据若未把中间接口展开为目标的接口行，也会保守拒绝。建议先验证各目标框架可用的内存元数据读取手段；对间接接口逐条检查注解、组合替换并处理菱形多路径，无法证明时继续拒绝。当前仅普通 C# 扁平接口行已纳入功能范围。
- [ ] **F06-NULLABLE-FLOW / DEFERRED：** `[MaybeNull]`、`[AllowNull]`、条件流分析特性以及普通继承或无需泛型映射的显式 `cref` 尚未纳入此次比较。建议先区分输入、输出和条件流契约，明确哪些差异应阻止文档继承，再补正反样本；现阶段请手写目标说明或自行核对。
- [ ] **F06-NULLABLE-COMPAT / DEFERRED：** 未验证其他语言/编译器、所有 .NET Standard 宿主、裁剪和完整 nupkg 传递依赖消费。建议增加固定版本矩阵及隔离包源消费者，确认 `System.Reflection.Metadata` 的声明/传递策略后再扩大承诺。
- [ ] **F06-EXPLICIT-INDEXER / DEFERRED：** 显式接口索引器尚未按编译器规则编码接口限定名、泛型和 `#`。建议先采集真实编译器 XML ID 矩阵，明确重载及旧别名消歧，再实现编码与集成测试。
- [ ] **F06-INTERFACE-DISPATCH / DEFERRED：** 显式默认接口实现、重新抽象化和复杂菱形分派仍需以 `MethodImpl` 与目标运行时建立独立样本，不能把当前 `new` 文档匹配当作运行时分派。
- [ ] **F06-NS-LEGACY、F06-EXT / DEFERRED：** 严格命名空间模式、完整 XPath 和更深节内继承仍需分别定义兼容与资源预算，方案见 [功能 TODO](feature-status.md)。
- [ ] 真实 API 契约批准、真实协议采用、远程 CI、目标基础设施和生产性能验收仍按 [功能 TODO](feature-status.md) 的外部门禁处理。

## 状态和影响范围

- **Completed：** 本轮约定的基础可空比较、保守回退、定向测试和接入说明。`IMPLEMENTATION_STATUS=PASS_SCOPED`，`TEST_STATUS=PASS_SCOPED`。
- **Review：** 独立复核 `OPEN_ACTIONABLE=0`；真实缺失特性依赖问题已关闭。其他编译器、动态/无文件元数据及流分析的边界见上，不把有限探针提升为完整兼容结论。
- **Change Impact：** 核心 XML 继承解析器及元数据比较、XML 测试和说明；影响启用 inheritdoc 且涉及接口多重绑定消歧的文档生成路径，风险 MEDIUM。无公开 API、目标框架和既有包版本声明变更；新增使用已有传递的元数据组件，范围与未验证项如上。
- **Reused Evidence：** 与本轮源码无关的导出、SDK、CSP 等历史证据沿用各自候选身份；不声称重新运行。
- **Blocked / Deferred：** 外部门禁保持 0/5、`RELEASE_STATUS=BLOCKED_EXTERNAL_AND_APPROVAL`；扩展能力按上述方案保留，不因外部或延期状态自动重复修复。
- **No-Progress Check / Next Action：** CHANGED；`OPEN_ACTIONABLE=0`，按约定停止自动复核修复循环，剩余任务保留为 DEFERRED 或外部门禁。
