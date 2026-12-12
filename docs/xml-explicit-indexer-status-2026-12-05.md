# XML 显式接口索引器：实现记录

更新：2026-12-05（Asia/Shanghai）。本轮基于当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 和现有未提交工作区，推进 [功能 TODO](feature-status.md) 中已列出方案的 F06-EXPLICIT-INDEXER。

## 本轮范围与影响分析

- **OPEN_ACTIONABLE：** 显式接口索引器及普通属性的反射属性名称未转换为编译器 XML 成员标识，导致隐式继承无法找到目标，显式引用也无法正确映射泛型及索引参数。验收要求是针对编译器实际生成的标识找到正确成员，保留重载和旧别名的无歧义约束，并通过正反回归。
- **ChangedFiles / ChangedProjects：** 核心 XML 继承解析器、对应测试和功能文档；核心库、测试项目及仅供测试的外部别名合约项目。
- **ChangedPublicContracts / ChangedProviders：** 无计划变更。运行路径仅限启用 `inheritdoc` 解析的文档构建。
- **ChangedTFMs / ChangedBuildPackaging / ChangedBenchmarkHarness：** 代码须兼容既有全部目标框架；不计划改动目标框架、打包、依赖版本或性能测试工具。
- **ChangedDocsOnly / AffectedDependents / RiskLevel：** 否；影响使用该解析器生成文档的调用方；MEDIUM。
- **Validation plan：** 首先运行能证明缺口的 L1 回归；随后运行两测试目标的 XML 相关回归及核心库五目标构建。按实际变更和证据决定是否需要扩大验证；未受影响模块的历史证据保持原候选身份。

## Completed / 验收 TODO

- [x] 采集 C# 编译器生成的显式属性与索引器 XML 标识，与反射名称对照。限定名中的 `.` 使用 `#`，泛型的尖括号使用大括号，限定名前的 `global::` 或已验证外部别名被去除；索引参数列表按独立的 XML 类型签名规则编码。
- [x] 实现上述编译器标识匹配，覆盖显式接口属性和索引器、已验证的重载、多个接口绑定、泛型及嵌套接口。
- [x] 保留无歧义的普通显式属性旧反射标识和无参数索引器旧别名；歧义时受控报错。隐式继承同时存在两种标识时优先完整标识。完整标识与其他成员的旧别名重合时优先真实成员，重复注册同一程序集不会制造虚假歧义。
- [x] 回归成员级和节内、显式和隐式继承；验证索引参数名、所属类型参数名重映射，以及显式索引器本身作为 `cref` 来源。
- [x] 完成受影响测试项目、核心库多目标构建及接入说明。源码和证据身份记录于 候选清单（`artifacts/xml-explicit-indexer-20261205/final-v4/candidate-manifest.json`）。

## 验证证据

| 验证 | 结果 | 证据 |
| --- | --- | --- |
| 修复前：显式成员、限定名与别名冲突 | 索引器及普通属性两组各 4 项失败；`global::`、外部别名、真实成员标识碰撞和重复程序集分别有红灯 | 索引器（`artifacts/xml-explicit-indexer-20261205/red/explicit-indexer-red.trx`）、属性（`artifacts/xml-explicit-indexer-20261205/red-property-v2/explicit-property-red.trx`）、global（`artifacts/xml-explicit-indexer-20261205/global-red/global-red.trx`）、别名及碰撞（`artifacts/xml-explicit-indexer-20261205/aliases-red-v2/aliases-red.trx`）、属性碰撞（`artifacts/xml-explicit-indexer-20261205/property-collision-red/property-collision-red.trx`）、重复程序集（`artifacts/xml-explicit-indexer-20261205/duplicates-red/duplicates-red.trx`） |
| 显式成员定向矩阵，net6 / net10 | 两个目标各 62 项通过；包括限定名、复合类型、不同接口绑定、重载、别名冲突和参数映射 | net6（`artifacts/xml-explicit-indexer-20261205/final-v4/explicit-matrix-net6.trx`）、net10（`artifacts/xml-explicit-indexer-20261205/final-v4/explicit-matrix-net10.trx`） |
| 独立编译器标识及文档构建矩阵，net6 / net10 | 两个目标各 50 个编译器成员及 30 个 Builder 场景通过，其中 2 个为预期歧义诊断；正常和重复程序集注册分别执行 | net6 基础验证（`artifacts/explicit-indexer-survey-20261205/candidate-verification-net6-v4.json`）、net10 基础验证（`artifacts/explicit-indexer-survey-20261205/candidate-verification-net10-v4.json`）、net6 扩展验证（`artifacts/explicit-indexer-survey-20261205/qualifier-verification-net6-v4.json`）、net10 扩展验证（`artifacts/explicit-indexer-survey-20261205/qualifier-verification-net10-v4.json`）、独立复核（`artifacts/explicit-indexer-survey-20261205/review-v4.md`）、证据清单（`artifacts/explicit-indexer-survey-20261205/evidence-manifest-v4.json`） |
| `XmlCommentsTests` 测试类，net6 / net10 | 两个目标各 352 项通过；其他 XML 测试计入下方项目完整套件 | net6（`artifacts/xml-explicit-indexer-20261205/final-v4/xml-net6.trx`）、net10（`artifacts/xml-explicit-indexer-20261205/final-v4/xml-net10.trx`） |
| 受影响测试项目完整套件，net6 / net10 | 分别 556 / 558 项通过 | net6（`artifacts/xml-explicit-indexer-20261205/final-v4/all-net6.trx`）、net10（`artifacts/xml-explicit-indexer-20261205/final-v4/all-net10.trx`） |
| 核心库 Release 五目标重建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 通过；有 10 个原有 `DataContract.EnumValues` 弃用警告 | 日志（`artifacts/xml-explicit-indexer-20261205/final-v4/core-build.log`） |
| 旧目标名称运行探针 | SDK 3.1.426 编译生成的普通及 `global::` 显式属性、索引器共 4 个 XML 标识，在 netstandard2.0 / netcoreapp3.1 的 3.1.32 运行时与 net5.0 的 5.0.17 运行时都与当前实现匹配 | 探针（`artifacts/xml-explicit-indexer-20261205/final-v4/runtime-probe/Probe.cs`）、netstandard2.0（`artifacts/xml-explicit-indexer-20261205/final-v4/runtime-probe/netstandard2.0-3.1.32.log`）、netcoreapp3.1（`artifacts/xml-explicit-indexer-20261205/final-v4/runtime-probe/netcoreapp3.1-3.1.32.log`）、net5.0（`artifacts/xml-explicit-indexer-20261205/final-v4/runtime-probe/net5.0-5.0.17.log`） |

测试覆盖实际文档构建路径，但不表示非公开属性会自动展示在 Swagger 页面。旧目标的探针只调用名称生成方法，并非完整文档构建或端到端测试；未执行完整解决方案、完整包消费、远程 CI 或生产性能验证。没有更改公开 API、目标框架或包版本；与本轮源码无关的导出、SDK、CSP 等历史证据沿用各自的历史候选身份。

早期 `final-v1` 为中间候选，其源码、构建产物和探针路径后来发生变化，旧目标探针日志已被覆盖，不可作为最终候选证据；参见 失效范围说明（`artifacts/xml-explicit-indexer-20261205/final-v1/STALE.md`）。最终候选使用上表及 v4 清单。

## 待处理状态

- **Open Actionable：** 本轮范围当前无已知可执行问题，`OPEN_ACTIONABLE=0`。
- **Blocked Approval：** 真实 API 契约基线与字符串 wire 协议采用需业务方决定；不以示例基线代替批准。
- **Blocked External：** 远程 CI、真实 IdP/共享缓存部署和业务负载的生产性能需目标环境；本地结果不能代替。
- **Not Applicable：** 本轮未声明性能提升，不建立不等价的性能前后对比。
- **Accepted Limitation：** 兼容范围以 C# 编译器样本为准；不保证其他语言、手写特殊 CLR 元数据或未经验证的编译器版本完全一致。遇到有歧义的旧索引器标识会报错，可改用完整编译器标识。
- **Verified Boundary：** 同声明类型的重载旧无参数别名会受控拒绝，完整标识用于消歧；完整编译器标识与不同成员的旧别名重合时完整标识优先。同一程序集重复注册不构成歧义，这些边界均已由回归验证。
- **Deferred：** `F06-NULLABLE-EXT`（实参和流分析语义及元数据不可读取场景）、`F06-INTERFACE-DISPATCH`（默认接口实现与复杂分派）、`F06-NS-LEGACY` 和 `F06-EXT`（命名空间及更广继承语法）仍需分别定义和验证兼容规则，建议方案见 [功能 TODO](feature-status.md)。这些扩展不纳入本轮声明，外部发布门禁依然有效。
- **Next Action：** 本轮 `IMPLEMENTATION_STATUS=PASS_SCOPED`、`TEST_STATUS=PASS_SCOPED`；外部门禁保持 0/5、`RELEASE_STATUS=BLOCKED_EXTERNAL_AND_APPROVAL`。独立复核没有新的 OPEN_ACTIONABLE，本轮自动 Review/Fix 循环停止；后续扩展按上述方案单独推进。

本轮任务 `F06-EXPLICIT-INDEXER` 实现进度为 1/1，发布门禁为 0/5，`GOAL_STATUS=STOPPED_BLOCKED`。L0 已执行五目标构建及差异检查；L1 为两个目标各 62 项定向回归；L2 为两个目标的完整测试项目；L3 为独立编译器和文档构建矩阵及旧目标名称探针。未运行 L4 全解决方案测试或 L5 性能矩阵；导出、SDK、CSP 等仅按未变范围复用历史证据。修复前后源码及结果发生变化，No-Progress Check 为 `CHANGED`。
