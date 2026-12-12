# XML 成员所属类型泛型引用实现与验证记录

更新：2026-12-04（Asia/Shanghai）。本记录对应当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加未提交工作区中本轮 XML 修改；整体进度见 [当前功能 TODO](feature-status.md)。此前 [补充节记录](xml-additional-sections-status-2026-12-04.md) 的测试和候选清单保留当时身份，其中 F06-OWNER 的未完成描述已由本记录取代。

## 已完成 TODO

- [x] **XML-NESTED-02：** 支持 `remarks`、`value`、`example`、`typeparam` 直接子节点的继承标记；保留局部内容，映射可识别的声明泛型引用，并验证实际 Swagger 方法描述和属性示例生成。
- [x] **F06-OWNER：** 方法、属性及显式引用字段继承注释时，分别解析方法自身和所属类型的泛型作用域；按实际基类或接口构造实参处理改名、重排、多层继承和部分闭合。无继承关系的显式成员引用仅按同名匹配，不按位置猜测。
- [x] 对复制内容中已识别但不能表示为唯一目标参数的闭合或复合绑定、不同接口绑定及目标方法名称遮蔽给出位置诊断；局部内容已覆盖时不额外复制。无反射信息或未识别引用保留原文。
- [x] 成员级与节内继承共享既有资源预算，复制前计入目标参数名称的实际长度。测试覆盖预算、局部覆盖、XML-only、单边反射、显式字段、接口与真实 Swagger 属性生成。
- [x] 完成两目标 XML 回归、五目标核心构建及独立复核，更新 [接入说明](document-delivery.md)、[功能清单](feature-status.md) 和 [实施计划](superpowers/plans/2026-12-04-xml-owner-generic-references.md)。

## 验证证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 新增成员所属类型场景 | 原实现 18 项中 16 项失败；复核补充的无关联类型匹配用例在修复前失败；定向扩展 26/26 通过 | 首轮 RED（`artifacts/xml-owner-generics-20261204/red/owner-red.trx`）、无关联类型 RED（`artifacts/xml-owner-generics-20261204/red/owner-unrelated-red.trx`）、定向 GREEN（`artifacts/xml-owner-generics-20261204/green/owner-expanded.trx`） |
| net6 XML 测试 | 125/125，0 跳过，含实际 Swagger 生成与边界 | TRX（`artifacts/xml-owner-generics-20261204/final-v2/xml-net6.0-final.trx`） |
| net10 XML 测试 | 125/125，0 跳过，含实际 Swagger 生成与边界 | TRX（`artifacts/xml-owner-generics-20261204/final-v2/xml-net10.0-final.trx`） |
| 核心五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 均成功；6 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-owner-generics-20261204/final/build.log`） |
| 独立复核 | 本范围 `OPEN_ACTIONABLE=0`；覆盖作用域、实际绑定、局部覆盖、共享预算，以及 6 个内存探针 | 复核记录（`artifacts/xml-owner-generics-20261204/final-v2/review.md`） |
| 候选身份 | 记录本轮源码、测试、文档、日志及构建输出的 SHA-256；工作区含其他既有未提交改动 | 候选清单（`artifacts/xml-owner-generics-20261204/final-v2/candidate-manifest.json`） |

本轮影响启用 XML 聚合和继承解析的文档生成路径，也涉及既有成员级复制；没有增加公开 API、依赖或目标框架。最终四个补充边界测试仅修改测试代码，生产代码与五目标构建时一致。仅 net6/net10 执行本轮测试，其他三个目标只完成构建；没有重跑全解决方案、远程 CI、生产部署或无关性能测试。

## 尚未完成与边界 TODO

- [ ] **F06-OWNER-MULTI / DEFERRED：** 同一泛型接口存在多个不同构造绑定时，当前即使具体成员有可能唯一也会拒绝。后续保留实际构造成员，结合接口映射与成员定义身份确认唯一绑定；无法确认仍拒绝，并补充显式实现、签名差异和歧义测试。
- [ ] **F06-EXT / DEFERRED：** `path`、`select`、其他注释节和更深层嵌套尚未支持。后续先定义受限选择语法、节内循环与歧义规则，再实现共享预算、位置诊断及 Sandcastle 兼容样本。
- [ ] **A01、D04-ADOPT / BLOCKED_APPROVAL：** 真实业务 API 契约基线和新的字符串 wire 协议采用仍需业务方决策。
- [ ] **E01、E03、D03-PROD / BLOCKED_EXTERNAL：** 远程 CI、目标 IdP/共享缓存部署及真实业务文档的生产性能仍需对应环境验证。
- **VERIFIED_BOUNDARY：** 字段仅支持显式 `cref`，不支持隐式查找；实际继承之外的成员按同名参数匹配。已识别的遮蔽、无法表达的绑定及多重绑定受控拒绝。
- **ACCEPTED_LIMITATION：** 无法同时取得两端反射成员或引用名未知时保留原名，不构成 XML 语义完整性校验，使用者需核对这些引用。继承复制的固定深度、节点和字符预算不限制输入 XML 原始大小；细节见 [接入说明](document-delivery.md)。
- **NOT_APPLICABLE：** 本次未新增目标系统生产容量或性能结论。其他功能扩展见 [当前功能 TODO](feature-status.md)。

`IMPLEMENTATION_STATUS=PASS_SCOPED`；`TEST_STATUS=PASS_SCOPED`；`REVIEW_STATUS=PASS_SCOPED`；`OPEN_ACTIONABLE=0`。本范围实施计划 4/4；整体发布仍受外部验证与业务批准约束。
