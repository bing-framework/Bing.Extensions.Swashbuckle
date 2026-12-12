# XML 注释嵌套继承实施计划

**Goal：** 为 XML 聚合补充常见节中的直接 `<inheritdoc/>`，保留本地文字和现有成员级继承语义。

**Architecture：** 在 `summary`、`param`、`returns` 直接子节点中解析无内容的 inheritdoc，复用现有目标查找、参数位置映射和循环检测，将来源对应节的子节点克隆到占位符处。本地内容保持原顺序。先设计明确的缺失、歧义、参数引用和混合成员级继承处理，避免静默丢失注释。`path`/`select`、其他节及更深层嵌套继续拒绝。

**Constraints：** 不改变公开 API、依赖、版本、已有业务基线与历史证据；优先先 RED 后实现，保持现有工作区。独立子任务使用 gpt-6.1-sol / max。

## TODO

- [x] 明确来源节和重命名参数引用的匹配与诊断，并先补覆盖常见节、混合继承、缺失、歧义、循环和现有拒绝行为的失败用例。
- [x] 实现有界、可诊断的嵌套继承，保持成员级优先级和无 cref 的目标选择规则；为成员级和嵌套继承增加共享资源预算，并计入参数重命名后的字符。
- [x] 在 net6/net10 运行 XML 注释相关回归和实际 Swagger 集成，构建五目标；独立复核安全及兼容范围。
- [x] 更新接入说明、当前 TODO 和验证证据；既有候选记录保留历史身份。

## Change Impact Analysis

ChangedFiles/Projects：XML 注释聚合解析器和对应核心测试、使用说明。ChangedPublicContracts：此前明确报错的部分直接嵌套 inheritdoc 变为可解析；其他不支持语法继续报错。成员级继承也新增固定预算，超限的既有文档将报错。ChangedRuntimePaths：显式开启 XML 注释聚合且开启继承解析时的文档生成。ChangedProviders/TFMs/Packaging：不变。AffectedDependents：使用该注册入口并启用继承解析的宿主。RiskLevel：MEDIUM，针对反射/XML 参数匹配、循环和缺失场景运行定向及相关集成回归，旧版运行时以构建能力为边界，不声称远程 CI。
