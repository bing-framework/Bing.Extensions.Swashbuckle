# XML 嵌套继承实现与验证记录

更新：2026-12-04（Asia/Shanghai）。本记录针对当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加当时未提交的工作区；完整功能索引见 [当前 TODO](feature-status.md)。[离线组合模型和 SDK 记录](readable-composition-sdk-dot-status-2026-12-04.md) 对应本项 XML 改动之前的候选，其中将嵌套继承整体列为后续事项的结论已由本记录更新。

## 已完成

- [x] **XML-NESTED-01：** 在 `summary`、`param`、`returns` 的直接子节点支持空 `<inheritdoc/>` 及指定 `cref`，将来源对应节的内容插入原位置，保留本地前后文字。嵌套继承先处理，成员级继承仍由本地节优先。
- [x] 反射能够识别双方方法参数时按声明位置匹配，并将复制内容中的 `paramref` 映射为目标名称；不修改原来源和本地内容。仅有 XML 时按名称匹配，不推测参数改名。缺失、歧义、循环和不支持的语法给出成员、文件和位置诊断。
- [x] **XML-BUDGET-02：** 成员级与嵌套继承共享复制预算，限制展开深度、节点和字符量，复制前计算参数及泛型参数重命名后的长度。先通过失败用例重现重复引用放大和改名后预算遗漏，再修复并验证。
- [x] net6/net10 的 XML 测试各 52 项通过，包含实际 `ISwaggerProvider.GetSwagger` 集成；核心库五目标 Release 构建通过。独立复核结论为 `OPEN_ACTIONABLE 0`，范围和源码身份见 复核记录（`artifacts/xml-nested-inheritdoc-20261204/review.md`）。

## 验证证据与影响范围

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| net6 XML 测试 | 52/52，0 跳过 | TRX（`artifacts/xml-nested-inheritdoc-20261204/final-v2-net6/xml-net6-final.trx`） |
| net10 XML 测试 | 52/52，0 跳过 | TRX（`artifacts/xml-nested-inheritdoc-20261204/final-v2-net10/xml-net10-final.trx`） |
| 展开预算失败回归 | 三项限制在修复前失败；修复后定向限制测试 7/7 | 修复前 TRX（`artifacts/xml-nested-inheritdoc-20261204/limits-red/limits-red.trx`）、修复后 TRX（`artifacts/xml-nested-inheritdoc-20261204/limits-all-green/limits-all-green.trx`） |
| 参数引用改名预算 | 两项修复前失败，修复后包含在上述定向测试及两目标 XML 回归中 | 修复前 TRX（`artifacts/xml-nested-inheritdoc-20261204/remap-red/remap-red.trx`） |
| 核心五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 成功；存在既有 `DataContract.EnumValues` 弃用警告 | 构建结果（`artifacts/xml-nested-inheritdoc-20261204/build-result.json`） |
| 独立复核 | 语义、共享预算和重命名检查通过；活动链 128 成功、129 受控拒绝的内存探针 | 复核记录（`artifacts/xml-nested-inheritdoc-20261204/review.md`） |

本项改变 XML 聚合开启继承解析时的文档生成路径，也会影响既有成员级继承；无公开 API、依赖、目标框架或打包图变更。测试覆盖当前 net6/net10 运行时，其他三个目标只完成构建；未声称远程 CI、全解决方案或生产环境已验收。前一阶段的导出和 SDK 证据按相关源码未变范围复用，其二进制与清单仍是历史候选，不代表当前构建；当前范围及哈希见 候选清单（`artifacts/xml-nested-inheritdoc-20261204/candidate-manifest.json`）。

## 剩余边界与方案

- [ ] **F06-EXT / DEFERRED：** `path`/`select`、其他注释节和更深层嵌套仍不支持，会定位并拒绝。后续先定义受限选择语法、节内循环及来源歧义规则，再在共享预算和位置诊断下增加 Sandcastle 兼容样本；当前支持的直接嵌套场景不依赖该扩展。
- **ACCEPTED_LIMITATION：** 固定限制为一次聚合最多 128 层活动成员链、累计 100000 个复制节点和属性以及 4000000 个 UTF-16 代码单元；来源节包装元素也计入。极大的既有成员级继承可能报错，当前不可配置，可拆分输入或关闭继承解析。预算不限制原始 XML 文件本身的大小。使用细节见 [接入说明](document-delivery.md)。
- **BLOCKED_APPROVAL：** 真实业务 API 契约基线及字符串协议采用仍需业务方决定。
- **BLOCKED_EXTERNAL：** 远程 CI、实际 IdP/共享缓存部署和真实生产文档性能需要对应外部环境；本地测试不替代这些证据。

`IMPLEMENTATION_STATUS=PASS`；`TEST_STATUS=PASS_SCOPED`；`RESOURCE_EVIDENCE_STATUS=PASS_SCOPED`；`OPEN_ACTIONABLE=0`。未重新测量无关性能，沿用未变范围的历史数据；整体发布仍受上述外部与业务决策阻塞。
