# XML 补充注释节实现与验证记录

更新：2026-12-04（Asia/Shanghai）。本记录针对当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加未提交工作区中本次 XML 修改；整体功能及未完成项见 [当前 TODO](feature-status.md)，此前 [XML 记录](xml-nested-inheritdoc-status-2026-12-04.md) 的证据保持原候选身份。

## 已完成 TODO

- [x] **XML-NESTED-02：** `remarks`、`value`、`example`、`typeparam` 的直接子节点支持空 `<inheritdoc/>` 和显式 `cref`，保留本地前后内容。来源节缺失或重复、存在不支持的语法等情况带成员和位置诊断。
- [x] 可反射的泛型方法自身参数按声明位置匹配；存在真实继承关系的泛型类型按实际类型实参映射，支持参数改名、重排和部分闭合。无继承关系的显式类型引用按声明位置匹配，仅有 XML 时按名称匹配。复制内容中的可识别 `typeparamref` 随映射改名。
- [x] 实际继承绑定产生无法唯一识别的映射、泛型名称遮蔽，或引用已绑定为具体类型及复合类型的参数时，按可识别范围定位并拒绝；对应的来源 `typeparam` 根节若绑定为具体或复合类型则不复制。成员级和嵌套复制仍共享资源预算，并在复制前计入映射后的字符长度。
- [x] 用实际 Swashbuckle 生成验证方法 `remarks` 进入操作描述、属性 `example` 进入 schema 示例；其他节及 `typeparamref` 的结果以合并后的 XML 为准，不承诺上游生成器均会消费。
- [x] 按影响范围运行两目标 XML 测试、核心五目标构建和独立复核；已更新 [接入说明](document-delivery.md)、[功能清单](feature-status.md) 和 [实施计划](superpowers/plans/2026-12-04-xml-additional-sections.md)。

## 验证证据

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 原功能缺失及泛型映射 | 新增场景先在原实现失败；修复后纳入最终回归 | 节继承 RED（`artifacts/xml-additional-sections-20261204/red/additional-red.trx`）、继承映射 RED（`artifacts/xml-additional-sections-20261204/red/inheritance-red.trx`）、名称遮蔽 RED（`artifacts/xml-additional-sections-20261204/red/shadow-red.trx`）、遮蔽修复后（`artifacts/xml-additional-sections-20261204/green/shadow-green.trx`） |
| net6 XML 测试 | 95/95，0 跳过，包含实际 Swagger 生成与边界 | TRX（`artifacts/xml-additional-sections-20261204/final/xml-net6.0-final.trx`） |
| net10 XML 测试 | 95/95，0 跳过，包含实际 Swagger 生成与边界 | TRX（`artifacts/xml-additional-sections-20261204/final/xml-net10.0-final.trx`） |
| 核心五目标 Release 构建 | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 均成功；6 条既有 `DataContract.EnumValues` 弃用警告 | 构建日志（`artifacts/xml-additional-sections-20261204/final/build.log`） |
| 独立复核 | 本范围 `OPEN_ACTIONABLE=0`，包括构造类型映射、歧义、遮蔽、预算、诊断和禁用行为 | 复核记录（`artifacts/xml-additional-sections-20261204/final/review.md`） |
| 候选身份 | 记录本次源码、测试、文档、日志和构建输出的 SHA-256；工作区含其他既有未提交改动 | 候选清单（`artifacts/xml-additional-sections-20261204/final/candidate-manifest.json`） |

改动影响显式启用 XML 聚合及继承解析的文档生成路径，也涉及已有成员级复制；没有增加公开 API、依赖或目标框架。仅 net6/net10 执行了本次测试，另三个目标只完成构建。本轮未重新运行全解决方案、浏览器、远程 CI、生产部署或无关性能测试，也不以历史证据冒充当前构建。

## 尚未完成与边界 TODO

- [ ] **F06-OWNER / DEFERRED，当前为 ACCEPTED_LIMITATION：** 方法和属性引用所属类型的泛型参数时，复制内容保留原名；所属类型参数改名、重排或闭合后，引用可能不正确。当前应在目标成员手写正确的说明。后续方案：分别建立方法自身和所属类型的泛型作用域，结合实际继承实参映射，检测同名遮蔽和多重绑定；无法唯一对应时定位报错，并复用现有预算。
- [ ] **F06-EXT / DEFERRED：** `path`、`select`、其他注释节和更深层嵌套尚不支持，会定位并拒绝。后续先定义受限选择语法、节内循环与歧义规则，再加入共享预算、位置诊断及 Sandcastle 兼容样本。
- [ ] **A01、D04-ADOPT / BLOCKED_APPROVAL：** 真实业务 API 契约基线与新的字符串 wire 协议采用仍需业务方决策。
- [ ] **E01、E03、D03-PROD / BLOCKED_EXTERNAL：** 远程 CI、目标 IdP/共享缓存部署及真实业务文档的生产性能仍需对应环境验证。
- **已验证边界：** 关闭继承解析时不展开；所测 `path`/`select` 和深层嵌套不受支持；已识别的来源歧义、名称遮蔽及无法映射的泛型引用受控拒绝。
- **ACCEPTED_LIMITATION：** 复制预算固定为最多 128 层活动成员链、累计 100000 个复制节点和属性、4000000 个 UTF-16 代码单元；不限制输入 XML 原始大小。细节见 [接入说明](document-delivery.md)。
- **NOT_APPLICABLE：** 本次没有可据此批准生产容量的目标系统基准；未新增性能结论。其他产品扩展见 [当前 TODO](feature-status.md)。

`IMPLEMENTATION_STATUS=PASS_SCOPED`；`TEST_STATUS=PASS_SCOPED`；`REVIEW_STATUS=PASS_SCOPED`；`OPEN_ACTIONABLE=0`；本范围实施计划 4/4，停止本轮自动复核修复循环。整体发布仍受上述外部验证与业务批准约束。
