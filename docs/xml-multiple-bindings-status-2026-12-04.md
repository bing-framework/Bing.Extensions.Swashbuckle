# XML 多重接口绑定消歧实现与验证记录

更新：2026-12-04（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加未提交工作区中的 XML 修改；整体进度见 [当前功能 TODO](feature-status.md)。此前 [所属类型记录](xml-owner-generics-status-2026-12-04.md) 和 [补充节记录](xml-additional-sections-status-2026-12-04.md) 保留当时的测试和候选身份，其中多重绑定仍全部拒绝的描述已由本记录取代。

## 已完成 TODO

- [x] **XML-NESTED-02：** 支持 `remarks`、`value`、`example`、`typeparam` 直接子节点的继承标记，保留局部内容并映射可识别的泛型引用；实际 Swagger 方法描述和属性示例已验证。
- [x] **F06-OWNER：** 方法、属性和显式引用字段按独立的所属类型与方法作用域解析泛型引用，基类和接口按实际构造实参处理改名、重排、多层继承及部分闭合；不可表示的引用和名称遮蔽受控拒绝。
- [x] **F06-OWNER-MULTI：** 同一泛型接口存在多个构造绑定时，类的方法或属性可结合来源成员定义身份、接口映射和目标实现选出唯一绑定；属性要求全部来源访问器匹配同一目标属性。不唯一、来源成员不对应或无法可靠比较时仍拒绝，显式 `cref` 和隐式继承都遵循此约束。
- [x] 复核发现抽象类尚未实现接口时，反射接口映射可能含空目标方法；已将空引用异常改为带位置的受控诊断，并验证本地覆盖及隐式查找边界。
- [x] 完成多绑定定向红绿测试、实际 Swagger 属性生成、两目标 XML 回归、五目标核心构建和独立复核；同步 [接入说明](document-delivery.md)、[功能清单](feature-status.md) 和 [实施计划](superpowers/plans/2026-12-04-xml-multiple-interface-bindings.md)。

## 验证证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 多重绑定新增场景 | 旧实现 20 项中 18 项按预期失败；修复后连同抽象类边界定向 28/28 通过 | 首轮 RED（`artifacts/xml-multiple-bindings-20261204/red/multi-red.trx`）、定向 GREEN（`artifacts/xml-multiple-bindings-20261204/green/multi-after-abstract-fix.trx`） |
| 抽象类空目标 | 修复前 3/3 复现异常；修复后包含在上述 28 项和两目标回归中 | RED（`artifacts/xml-multiple-bindings-20261204/red/abstract-red.trx`） |
| net6 XML 测试 | 153/153，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-multiple-bindings-20261204/final-v2/xml-net6.0-final.trx`） |
| net10 XML 测试 | 153/153，0 跳过，包含实际 Swagger 生成 | TRX（`artifacts/xml-multiple-bindings-20261204/final-v2/xml-net10.0-final.trx`） |
| 核心五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 均成功；6 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-multiple-bindings-20261204/final-v2/build.log`） |
| 独立复核 | 本范围 `OPEN_ACTIONABLE=0`；抽象类空目标问题已关闭 | 复核记录（`artifacts/xml-multiple-bindings-20261204/final-v2/review.md`） |
| 候选身份 | 记录本轮选定源码、测试、文档、日志及构建输出的 SHA-256；工作区含其他既有未提交改动 | 候选清单（`artifacts/xml-multiple-bindings-20261204/final-v2/candidate-manifest.json`） |

本轮影响启用 XML 聚合和继承解析的文档生成路径，没有增加公开 API、依赖或目标框架。仅 net6/net10 执行本轮测试，其他三个目标只完成构建；没有重跑全解决方案、远程 CI、生产部署或无关性能测试。历史候选清单保留当时身份，其指向的公共构建输出路径可能已被后续构建更新。

## 尚未完成与边界 TODO

- [ ] **F06-OWNER-MULTI-EXT / DEFERRED：** 目标本身是接口时暂不能使用类的接口映射消歧。后续可保留实际构造的继承成员，以完整参数和泛型实参身份筛选；需要先明确接口成员遮蔽及默认实现语义，并补兼容测试，不能唯一确认时仍拒绝。
- [ ] **F06-EXT / DEFERRED：** `path`、`select`、其他注释节和更深层嵌套尚未支持。后续先定义受限选择语法、节内循环与歧义规则，再实现共享预算、位置诊断和 Sandcastle 兼容样本。
- [ ] **A01、D04-ADOPT / BLOCKED_APPROVAL：** 真实业务 API 契约基线和新的字符串 wire 协议采用仍需业务方决策。
- [ ] **E01、E03、D03-PROD / BLOCKED_EXTERNAL：** 远程 CI、目标 IdP/共享缓存部署和真实业务文档的生产性能仍需相应环境验证。
- **VERIFIED_BOUNDARY：** 只有复制的所属类型参数引用需要映射时才需要对多重绑定消歧；多个绑定共用实现或目标不可确认时保守拒绝。接口自身、字段和类型级多重绑定不能利用本轮成员匹配。抽象类无接口目标时，显式继承的相关引用给出歧义诊断，隐式查找报告找不到目标；本地已覆盖的内容不受未复制来源影响。
- **ACCEPTED_LIMITATION：** 无法同时取得两端反射成员或引用名未知时保留原名，不构成 XML 语义完整性校验，使用者需核对这些引用。已识别但无法表示成唯一目标泛型参数的闭合或复合绑定仍受控拒绝。继承复制的固定深度、节点和字符预算不限制输入 XML 原始大小；细节见 [接入说明](document-delivery.md)。

`IMPLEMENTATION_STATUS=PASS_SCOPED`；`TEST_STATUS=PASS_SCOPED`；`REVIEW_STATUS=PASS_SCOPED`；`OPEN_ACTIONABLE=0`。本范围实施计划 4/4；整体发布仍受外部验证与业务批准约束。
