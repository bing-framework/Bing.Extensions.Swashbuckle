# XML 接口可空实参替换：实现记录

更新：2026-12-05（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 和未提交工作区，推进 [功能 TODO](feature-status.md) 中的 F06-NULLABLE-EXT 的一个受限范围；历史 [基础可空比较记录](xml-nullability-status-2026-12-05.md) 保留当时结论。

## 影响范围与方案

- 接口 `new` 成员需要从多个构造绑定中选择文档来源时，如果来源声明使用 `TElement`、实际接口绑定是 `TLeft?`、目标声明是 `TLeft?`，此前因为绑定实参含可空标记而无法确认唯一来源。简单移除拒绝会把目标为非空 `TLeft` 的情况也误判为匹配。
- 方案是在现有 CLR 签名和唯一绑定检查之后，读取目标接口的 `InterfaceImpl` 注解，并将其与来源声明的参数、返回值等节点分别组合。此阶段仅支持来源和目标均有 `class` / `class?` 约束的直接类型参数绑定；一个绑定中的多个参数按类型参数身份分别处理。注解未知时不推断成确定可空或非空。
- **影响分析：** 核心 XML 继承的内部比较器、对应测试和说明；影响启用 `inheritdoc` 且需要接口多重绑定消歧的文档构建，风险 MEDIUM。没有更改公开 API、目标框架、依赖或包版本；复用既有程序集元数据读取路径。
- **验证计划：** L1 先用真实 C# 正反例复现，再检查同一绑定内未知注解、流分析特性和泛型方法；L2 运行两个目标的完整核心测试项目；L3 重建五个目标并对旧目标运行有限探针。其他模块不因本次内部 XML 改动自动重跑。

## 已完成 TODO

- [x] 支持受限直接可空实参替换，比较非泛型方法的返回值和参数、数组及嵌套泛型中的节点；属性与索引器要求所有访问器均匹配。显式和隐式来源均覆盖。
- [x] 检查同一接口绑定中的多个可空类型参数，并验证 `typeparamref`、`paramref` 与参数节的名称映射。
- [x] 保持不等价可空签名的拒绝，修复复核发现的“同一绑定混合可空与未知实参”误选；未知声明节点和混合未知绑定不会被当作确定的非空节点。
- [x] 对新替换路径中尚未建模的方法泛型和流分析特性保守拒绝，包含来源与目标的返回值、参数及属性级特性；不改变其他路径原有的流分析支持范围。
- [x] 独立复核后修复特殊属性元数据的误选：按属性与访问器的实际关联检查属性级特性，不依赖访问器的 `SpecialName` 标志。显式 `cref` 仍可复制无需泛型参数映射的普通说明，无法证明所需映射时拒绝。
- [x] 更新接入说明、功能状态和可复核的源码与证据身份。

## 验证证据

| 验证 | 结果 | 证据 |
| --- | --- | --- |
| 原始缺口 | 32 项中 14 项等价签名因无法选择来源而失败，18 项不等价或未证明场景保持拒绝 | 初始 TRX（`artifacts/xml-nullable-substitution-20261205/red-net10.trx`） |
| 混合未知注解反例 | 收紧前显式和隐式引用各 1 项误接受；收紧后均通过 | 反例 TRX（`artifacts/xml-nullable-substitution-20261205/oblivious-red.trx`）、最终 net10（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net10.trx`） |
| 特殊属性元数据反例 | 可加载程序集保留属性关联、移除访问器 `SpecialName`，并将流分析特性放在来源或目标属性上；修复前 4 项误接受，修复后全部通过 | 修复前 TRX（`artifacts/xml-nullable-substitution-20261205/property-metadata-final-red.trx`）、最终 net10（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net10.trx`） |
| 新增定向用例 | net6/net10 各 56 项通过，涵盖正反签名、多个参数、参数重命名、未知注解和受控拒绝 | net6 全套（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net6.trx`）、net10 全套（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net10.trx`） |
| 受影响项目完整套件 | net6：612/612；net10：614/614；均无跳过 | net6（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net6.trx`）、net10（`artifacts/xml-nullable-substitution-20261205/final-v2/all-net10.trx`） |
| 核心库 Release 五目标重建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 均通过；10 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-nullable-substitution-20261205/final-v2/core-rebuild.log`） |
| 旧目标运行探针 | C# 8 编译的直接、数组和嵌套泛型各一组相同/不同注解，在三个旧目标各 6/6；仅调用内部比较器，不涵盖特殊属性元数据 | 探针（`artifacts/xml-nullable-substitution-20261205/final-v2/runtime-probe/Probe.cs`）、netstandard2.0（`artifacts/xml-nullable-substitution-20261205/final-v2/runtime-probe/netstandard2.0-3.1.32.log`）、netcoreapp3.1（`artifacts/xml-nullable-substitution-20261205/final-v2/runtime-probe/netcoreapp3.1-3.1.32.log`）、net5.0（`artifacts/xml-nullable-substitution-20261205/final-v2/runtime-probe/net5.0-5.0.17.log`） |

旧目标探针不等同于完整文档构建、包消费或生产部署；未执行全解决方案测试、远程 CI 或生产性能测量，不声称性能提升。其他模块的历史结果仅在未变相关范围内参考，历史二进制不代表当前候选。上述源码与测试证据的身份记录在 本轮清单（`artifacts/xml-nullable-substitution-20261205/final-v2/candidate-manifest.json`）；清单只覆盖所列文件，并非整个未提交工作区。

## 未完成 TODO 与建议方案

- [ ] **复合与具体可空实参：** 建立可空节点树，递归替换数组、具体引用类型、嵌套泛型及值类型；针对声明与实参冲突使用真实编译器样本校验，再决定拒绝条件。
- [ ] **方法泛型约束：** 把相同的所属类型实参替换应用到泛型方法的约束节点，分别验证 `class?`、`notnull`、嵌套约束和多个绑定；在能证明约束等价前继续拒绝新路径。
- [ ] **流分析契约：** 区分输入、输出和条件特性，明确各项差异是否应阻止继承，覆盖方法和属性两侧，再扩展比较。当前仅新替换路径对已识别流分析特性保守拒绝；普通继承等其他路径仍需调用方自行核对。
- [ ] **未知注解与加载兼容：** 为不同编译器、内存加载、单文件、裁剪和不可读取元数据建立固定矩阵；研究无需文件的可靠读取方式及多路径接口注解组合，无法证明时继续拒绝。完整包消费及 `System.Reflection.Metadata` 传递依赖策略仍需单独验证。
- [ ] **其他 XML 扩展：** 默认接口分派、完整选择器及严格命名空间匹配按 [功能 TODO](feature-status.md) 中的各自方案单独推进。

真实 API 基线批准、真实协议采用、远程 CI、实际 IdP/共享缓存及生产性能验收仍是独立外部门禁，不用本地测试结果代替。此范围的结果为 `IMPLEMENTATION_STATUS=PASS_SCOPED`、`TEST_STATUS=PASS_SCOPED`；发布门禁仍为 0/5，`RELEASE_STATUS=BLOCKED_EXTERNAL_AND_APPROVAL`。
