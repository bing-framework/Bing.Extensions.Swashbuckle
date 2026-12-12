# XML 继承选择器实现与验证记录

更新：2026-12-04（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加未提交工作区中的 XML 修改；整体功能与剩余事项见 [当前功能 TODO](feature-status.md)。[多重接口绑定记录](xml-multiple-bindings-status-2026-12-04.md) 保留其当时的源码与测试身份，其中尚不支持 `path`/`select` 的表述已由本记录取代。

## 已完成 TODO

- [x] **F06-SELECTOR-01：** 成员级 `path`/`select` 支持有限的顶层元素名称、`*`、属性字面量相等条件和并集，按来源顺序去重；本地节优先，参数及泛型参数沿用已有映射。
- [x] 支持在七种已有的节内继承位置选择对应来源节的直接子元素、`node()`，以及 `/remarks/node()` 等唯一顶层来源节内容。无匹配、多个匹配和不支持语法有明确行为；用法及限制见 [接入说明](document-delivery.md)。
- [x] 支持按来源泛型参数名选择单个 `typeparam` 节，不让未选中的节造成歧义；同时选择多个映射到同一目标的节时仍诊断。
- [x] 修复选择器参与的来源节和本地覆盖命名空间匹配，并排除 `xmlns` 声明作为属性谓词的匹配对象。没有选择器时保留原来的兼容行为。
- [x] 保留成员级循环检测和共享复制预算；选择器长度限制为 1024 个 UTF-16 代码单元，最多 16 个并集分支；未启用继承时保留原始 XML。
- [x] 通过实际 Swagger 生成、两目标 XML 回归和五目标核心构建；同步 [接入说明](document-delivery.md)、[功能清单](feature-status.md) 与 [实施计划](superpowers/plans/2026-12-04-xml-selectors.md)。

## 验证证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 初始选择器场景 | 旧实现 30 项中 29 项失败，关闭继承的 1 项通过；实现后 30/30 通过 | RED（`artifacts/xml-selectors-20261204/red/selectors-red.trx`）、GREEN（`artifacts/xml-selectors-20261204/green/selectors-green.trx`） |
| 复核问题回归 | 初始复现 18 项中 17 项失败；修正命名空间测试装配后，本地覆盖另有 6 项失败、1 项通过；修复后定向 55/55 通过；后补的两项多选歧义边界已包含于两目标完整回归 | 首轮 RED（`artifacts/xml-selectors-20261204/red/review-fixes-red.trx`）、本地覆盖 RED（`artifacts/xml-selectors-20261204/red/review-namespace-local-red.trx`）、GREEN（`artifacts/xml-selectors-20261204/green/selectors-after-review.trx`） |
| net6 XML 测试 | 209/209，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-selectors-20261204/final-v3/xml-net6.trx`） |
| net10 XML 测试 | 209/209，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-selectors-20261204/final-v3/xml-net10.trx`） |
| 核心五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 均成功；6 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-selectors-20261204/final-v3/build.log`） |
| 独立复核 | 初版发现 3 项并修复；修复后在 .NET 6/10 独立探针各 57/57，`OPEN_ACTIONABLE=0` | 复核记录（`artifacts/xml-selectors-20261204/final-v3/review.md`） |
| 候选身份 | 记录选定源码、测试、文档、日志及构建输出的 SHA-256；工作区含其他既有未提交改动 | 候选清单（`artifacts/xml-selectors-20261204/final-v4/candidate-manifest.json`） |

本轮影响启用 XML 聚合和继承解析的文档生成路径，没有增加公开 API、依赖或目标框架。仅 net6/net10 执行本轮测试，其他三个目标只完成构建；没有重跑全解决方案、远程 CI、生产部署或无关性能测试。`final-v4` 仅补充兼容边界文档，复用未改变的源码、测试、构建输出及 `final-v3` 证据；`final-v3` 清单中的文档哈希保留其当时的历史值。历史清单指向的公共构建输出路径可能已被后续构建更新。

## 尚未完成与边界 TODO

- [ ] **F06-OWNER-MULTI-EXT / DEFERRED：** 目标是接口且出现多重构造绑定时，可先支持公开实例接口的 `new` 重声明：保留构造后的来源成员，按来源定义身份及完整签名筛选唯一文档对应项，属性要求全部访问器一致，无法确认则拒绝。接口 `new` 是独立 slot，不应标为运行时 override；显式默认实现、重新抽象化和菱形分派还需要元数据证据及兼容测试。
- [ ] **F06-EXT / DEFERRED：** 完整 XPath、命名空间选择器、其他节内继承和更深层嵌套尚未实现。扩展前需确定上下文、顺序、命名空间、成员循环、资源上限和兼容样例，不能将当前有限子集称作完整 XPath 实现。
- [ ] **F06-NS-LEGACY / DEFERRED：** 无选择器的旧路径仍按本地名称匹配节，不同命名空间的同名节可能影响来源匹配或本地覆盖。可引入显式启用的严格命名空间匹配模式，保留现有默认行为并提供迁移说明；增加冲突、参数映射和旧行为兼容测试后，再评估未来默认值。
- [ ] **A01、D04-ADOPT / BLOCKED_APPROVAL：** 真实业务 API 基线和新字符串 wire 协议的采用仍需业务方决策。
- [ ] **E01、E03、D03-PROD / BLOCKED_EXTERNAL：** 远程 CI、真实 IdP/共享缓存部署和真实业务文档的生产性能仍需相应环境验证。
- **VERIFIED_BOUNDARY：** 来源成员在筛选前完整解析，未选择的继承关系不能绕过循环检测；完整节内容复制会将临时包装节及其属性计入预算。选择器不限制输入 XML 的原始大小。

`IMPLEMENTATION_STATUS=PASS_SCOPED`；`TEST_STATUS=PASS_SCOPED`；`REVIEW_STATUS=PASS_SCOPED`；`OPEN_ACTIONABLE=0`。本轮不代表整仓远程发布或生产验收完成。
