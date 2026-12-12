# XML 接口多重绑定与索引器：实现记录

更新：2026-12-05（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 与未提交工作区；整体功能及历史候选见 [功能 TODO](feature-status.md)。本轮是在此前已经列出并获准继续的接口 `new` 文档映射方案上实施，不把历史候选的验证自动算作本轮结果。

## 已完成 TODO

- [x] **F06-OWNER-MULTI-EXT：** 目标为公开虚实例接口的 `new` 方法或属性时，按来源定义身份、构造后的类型及方法签名寻找唯一文档绑定；属性要求全部访问器相符。泛型方法与所属类型使用各自作用域，并按实际构造参数比较方法约束，区分 `unmanaged` 与 `struct`。
- [x] 隐式继承先以构造签名筛选，并对重复来源 ID 去重；多个不同且已注册的匹配文档要求显式 `cref`。不唯一、成员不匹配或无法判断时保守诊断；`new` 是独立声明槽，此映射不代表接口运行时分派或重写。
- [x] 实际编译器索引器 XML ID 包含参数列表。新增普通索引器 ID 索引，覆盖重载、泛型参数、嵌套泛型、多维数组和仅 setter；参数及 `paramref` 按位置映射。旧无参数别名仅在没有同名索引器重载时兼容，来源和目标冲突时显式报歧义；同一来源的新旧 ID 同时存在时，隐式继承优先完整 ID。
- [x] 补充隐式/显式 `cref`、左/右绑定、参数与返回类型、泛型方法作用域及约束、方法/属性、成员级/节内、索引器和失败诊断测试；同时覆盖闭合泛型属性的实际 Swagger schema 生成。
- [x] 按影响范围完成 net6/net10 XML 测试和五目标 Release 构建；不改变公开 API、包依赖或目标框架。

## 验证与证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 接口多重绑定初始红灯 | 22 项中 19 项因缺少新能力失败，3 项保守拒绝通过 | TRX（`artifacts/xml-interface-bindings-20261205/red/interface-red.trx`） |
| 独立复核发现的问题 | 原候选发现隐式候选误选、索引器参数名未映射、`unmanaged` 与 `struct` 混淆、编译器索引器 ID 遗漏；已补相应测试并修复 | 原始复核（`artifacts/xml-interface-bindings-20261205/initial-review-probes/ReadOnlyReview.md`）、首批复现（`artifacts/xml-interface-bindings-20261205/red-review/review-red.trx`）、编译器 ID 复现（`artifacts/xml-interface-bindings-20261205/red-compiler-indexers/compiler-indexer-red.trx`）、重载与复杂类型复现（`artifacts/xml-interface-bindings-20261205/red-indexer-shapes/shapes-red.trx`） |
| 最终复核别名反例 | 两个反例修复前均失败；修复后纳入定向和两目标回归 | RED（`artifacts/xml-interface-bindings-20261205/red-final-review/alias-red.trx`） |
| 定向测试 | 65/65，0 跳过 | TRX（`artifacts/xml-interface-bindings-20261205/green-final-review/alias-green.trx`） |
| net6 XML 测试 | 274/274，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-interface-bindings-20261205/final-v2/xml-net6.trx`） |
| net10 XML 测试 | 274/274，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-interface-bindings-20261205/final-v2/xml-net10.trx`） |
| 五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 成功；6 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-interface-bindings-20261205/final-v2/build.log`） |
| 最终独立复核 | 受影响范围 `OPEN_ACTIONABLE=0`；原四项和两项别名问题已关闭。两种运行时各核对 25 种真实编译器索引器 ID，并通过绑定与拒绝边界探针；145 项为两运行时 72+72 项和 1 项跨运行时输出一致性断言 | 独立复核（`artifacts/xml-interface-bindings-20261205/final-v2/review.md`）、探针清单（`artifacts/xml-interface-bindings-20261205/final-v2/independent-review/manifest.json`） |
| 候选身份 | 保留本轮源码、测试、各目标库和测试程序集快照，并记录哈希；未包含工作区其他既有修改 | 候选清单（`artifacts/xml-interface-bindings-20261205/final-v2/candidate-manifest.json`） |

仅 net6/net10 执行了本轮测试，另外三个目标只完成构建；未重跑全解决方案、远程 CI、部署验收或无关性能测试。独立探针使用 SDK 10 编译一次，在两个运行时执行；诊断包装使用最小依赖桩，真实 Builder 的位置诊断由仓库测试覆盖。函数指针、Reflection.Emit 的特殊成员、跨程序集同 XML ID 冲突及其他编译器版本未在该探针矩阵验证。历史记录保留其当时的候选身份；其清单引用的公共输出目录可能被后续构建更新。原始独立探针从临时目录复制至本轮 artifacts，其中探针清单与编译参数仍记录原临时路径。

## 待办与方案

- [ ] **F06-INTERFACE-DISPATCH / DEFERRED：** 显式默认接口实现、重新抽象化和复杂菱形分派不属于公开 `new` 文档匹配。建议先建立 `MethodImpl` 元数据与不同目标运行时的分派样本，定义冲突和未知结果，再选择元数据读取方案实现可证明的映射。
- [ ] **F06-NULLABLE / DEFERRED：** 当前不比较可空引用注解与 `notnull` 约束；这些语义可能不同而 CLR 签名相同。建议解析各级 `NullableAttribute` 和 `NullableContextAttribute`，覆盖不同编译器与可空上下文，明确未知元数据时的保守行为。
- [ ] **F06-EXPLICIT-INDEXER / DEFERRED：** 显式接口索引器的接口限定名、泛型类型和 `#` 需要专门编码，当前普通索引器规则未支持。建议用编译器实际 XML 构建名称与泛型嵌套测试矩阵，先明确兼容旧无参数别名的消歧行为，再增加支持。
- [ ] **F06-NS-LEGACY / DEFERRED：** 旧的无选择器路径仍按本地名称匹配，建议新增显式启用的严格命名空间模式，并在保留默认行为的同时提供迁移测试。
- [ ] **F06-EXT / DEFERRED：** 完整 XPath、更深层节内继承及其他语法需先定义上下文、命名空间、循环和资源预算，再建立兼容样本。
- [ ] 真实业务基线、协议采用、远程 CI、目标基础设施及生产性能仍按 [功能 TODO](feature-status.md) 分类，不以本轮本地测试替代。

当一方缺失反射成员或 XML 引用无法识别时，现有行为可能保留原引用而非推测映射；请核对相关输入。泛型参数闭合为具体或复合类型后不能表示为目标 `typeparamref` 的情况仍受控拒绝。XML 输入本身应来自可信来源，已有展开预算不限制原始文件大小。

## 本轮状态与影响范围

- **Completed：** 本轮约定的接口文档映射、来源选择、索引器支持及测试/说明 4/4 完成。`IMPLEMENTATION_STATUS=PASS_SCOPED`，`TEST_STATUS=PASS_SCOPED`，独立复核 `OPEN_ACTIONABLE=0`。
- **Open Actionable：** 当前约定范围内无待修复项；不因外部门禁或下列延期事项自动追加修复循环。
- **Blocked Approval：** A01 真实 API 基线、D04-ADOPT 真实接口字符串协议采用仍需业务方决定。
- **Blocked External：** E01 远程 CI、E03 目标 IdP/共享缓存、D03-PROD 生产工作负载验证仍需外部环境；整体发布门禁沿用 0/5，`RELEASE_STATUS=BLOCKED_EXTERNAL_AND_APPROVAL`。
- **Not Applicable：** 接口 `new` 文档映射原本没有等价实现，不能构造历史性能对比。**Accepted Limitation / Verified Boundary：** 未提供的反射信息、无法表示的具体或复合泛型引用、固定展开预算及不属于本次范围的接口分派按前文说明处理。
- **Deferred：** F06-INTERFACE-DISPATCH、F06-NULLABLE、F06-EXPLICIT-INDEXER、F06-NS-LEGACY、F06-EXT 的方案和边界见上；本轮未完成这些扩展。
- **Change Impact：** 修改核心库的 XML 注释继承解析器、对应测试及接入说明；运行时影响限于启用该解析的文档聚合路径，无公开 API、Provider、目标框架、构建包装或依赖变更，风险为 MEDIUM。L0 为差异格式、构建及文档链接检查；L1 为定向 65 项及两目标各 274 项 XML 测试类；L3 包含其中的 Swagger 生成。未运行完整测试项目、全解决方案或性能矩阵，也不宣称性能收益或生产阈值。
- **Reused Evidence：** 未受本轮影响的离线导出、SDK、CSP 与其他模块证据仍按其历史候选身份保留，不能视为本轮重新执行。
- **No-Progress Check：** CHANGED，复核发现的缺陷有对应源码和回归变化。**Next Action：** STOP；`GOAL_STATUS=STOPPED_BLOCKED`，外部及业务决策事项仍开放。
