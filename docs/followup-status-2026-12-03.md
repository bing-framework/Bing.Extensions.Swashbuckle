# 后续整体功能闭环记录

日期：2026-12-03，Asia/Shanghai。用户确认按 O10 → D05 → D03 → D04 → D02 → D06 推进，UI 沿用现有 Scalar。此记录对应 [实施计划](superpowers/plans/2026-12-03-followup-features.md)，全项目历史功能索引见 [feature-status.md](feature-status.md)。候选基于当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 与已有未提交工作区，不代表已发布包。子代理使用 `gpt-6.1-sol / max`，未使用 luna_worker。

## 本轮 TODO

| TODO | 编号 | 已实现与验证范围 | 状态 |
| --- | --- | --- | --- |
| [x] | ASYNC-01 / O10 | 独立异步准备器、不可变字符串快照、独立异步 scope、并发/嵌套隔离、取消/释放、缓存旁路及导出复用 | CLOSED |
| [x] | ASYNC-02 / O10 | 有界文档版本存储、完整构建后原子发布、旧值保留、并发刷新顺序、Clear 防止旧构建回填、过期与首次未就绪 | CLOSED |
| [x] | EXPORT-01 / D05 | 安全阅读树、固定 Chromium PDF、真实 OOXML DOCX、目录/表格/页码/示例、中文与大数、单文件原子替换 | CLOSED |
| [x] | CACHE-01 / D03 | 显式对象图恢复，已知模型隔离复制、未知类型回退 JSON；四组同输入正确性与耗时/分配测量 | CLOSED |
| [x] | SDK-01 / D04 | 显式数值字符串新契约投影、约束/示例迁移、源文件保护、真实生成与 C#/TS HTTP 精度矩阵 | CLOSED |
| [x] | AGG-01 / D02 | 固定来源、组件命名空间、显式网关/路由、引用/安全/操作/标签映射、冲突拒绝、有界全量成功后返回 | CLOSED |
| [x] | TENANT-01 / D06 | 可信租户解析、五维隔离键、授权先于缓存、异步源生命周期、容量/字节/并发预算、过期/撤销/降权 | CLOSED |
| [x] | REVIEW-01 | 独立审查、四项真实问题修复、证据身份清单和最终静态检查 | CLOSED |

接入文档：[异步构建](async-document-building.md)、[PDF/Word](print-export.md)、[缓存恢复](cache-restoration.md)、[精确 SDK](sdk-numeric-strings.md)、[聚合合并](aggregation-merge.md)、[租户文档](tenant-documents.md)。核心和可选包版本仍为 `1.5.4`，没有依赖升级或业务基线替换。

## 验证证据

新证据统一位于 `artifacts/followup-20261203`。下列路径均相对此目录；诊断失败记录保留，不能作为最终 PASS 引用。

| 验收组 | 结果 | 最终证据 |
| --- | --- | --- |
| 核心非性能 | net6 **202/202**，net10 **204/204** | `core/core-followup-net6.0.trx`、`core/core-followup-net10.0.trx` |
| FV 生命周期/集成 | FV11 net6 **63/63**、net10 **64/64**；FV12 net10 **64/64** | `fv/fv11-followup-net6.0.trx`、`fv/fv11-followup-net10.0.trx`、`fv/fv12-followup-net10.trx` |
| 缓存恢复 | 正确性 **8/8**；同输入探针 **4/4** | `core/cache-graph-diagnostic-net10.trx`、`performance/cache-graph-probe-net10.trx` |
| 聚合/租户 | 最终完整项目 **98/98** | `aggregation/aggregation-review-final.trx`；覆盖独立复核后的最新运行时与全部新增测试，替代先前 90 项阶段验收 |
| PDF/DOCX | CLI **8/8**，原生 Word 与固定 Chromium，共 **52 页**视觉检查 | `print-export/tests-final.log`、`print-export/manifest.json`、`print-export/visual/visual-verification.json` |
| 精确 SDK | 工具 **27/27**、C#/TS 各对 net6/net10 **42** 场景，共 **168/168** | `sdk-precision/tool-tests.log`、`sdk-precision/verification.json` 与四份 `*-http-*.json` |
| 打包/独立消费 | 核心五 TFM、三个 nupkg；**8** 项消费检查（含 **6** 项 HTTP）、**3** 个程序集身份一致 | 最新 `package-consumer-final/20261203T043111520Z-5b4a3907/result.json`、`consumer-result.json`、`provenance.json`；核心五 TFM 构建记录保留于首轮 `package-consumer/20261203T040837637Z-69069ab7/pack-Swashbuckle.log` |
| 独立复核与静态检查 | **PASS_SCOPED**，无剩余可行动问题 | `review.md`、`static-checks.json`、`candidate-manifest.json` |

包消费者只从本次隔离 feed 获取候选包，比对 nupkg、还原缓存、输出和运行时加载 DLL 的 SHA-256。它实际调用异步构建/发布、对象图缓存、合并端点和租户存储，不仅检查类型是否存在。SDK fixture 与 C# 消费者两目标构建为 0 警告、0 错误，TypeScript 5.9.3 编译通过；核心测试保留既有 obsolete 警告。

独立复核后的最终 feed 位于 `review-packages/`：聚合包从修复后源码重新打包，核心与 Scalar 使用此前已验证且 SHA 完全相同的包。最终消费者重新使用隔离 NuGet 缓存进行还原、编译和真实调用。没有为了这三处聚合/租户修复重复无关的核心、FV、打印、SDK 或性能测试。

PDF 的原生输出为 9 页和 12 页；DOCX 用本机 Microsoft Word 只读打开、更新内存中的字段并导出 PDF，分别为 18 页和 13 页，不回写 DOCX。四份联系表覆盖全部 52 页，重点页另检查中文字体、重复表头、长代码和模型表；文本提取核对 130 行数据与 UInt64/decimal 精确字面值。此证据适用于本机 Word 与固定 Chromium，未推断其他 Office/LibreOffice 的排版结果。

四组缓存探针记录在 [缓存说明](cache-restoration.md)。对象图在这些输入下减少恢复分配，但会多保留一份私有模型，尚无真实业务常驻内存/峰值证据；默认仍为 JSON。既有 CSP/Scalar 浏览器矩阵、聚合解析深度资源探针和旧目标包消费者按未变范围复用，保留原候选身份，不将旧包哈希当作新包的发布验收。

## 复核发现

- [x] **FR01 / CLOSED：SDK 符号链接目标与报告路径身份不一致。** 输出和报告的最终路径现在拒绝 symlink；真实符号链接负例通过，旧目标和链接保持原状。报告与文档是两次独立原子替换，文档明确只有 SHA 与实际输出匹配才可采用；输出发布失败保留旧文档的负例通过。
- [x] **FR02 / CLOSED：租户发布锁等待后的超时分类遗漏。** 在真实持锁窗口内复现内部期限耗尽却抛原始取消异常。发布锁移入原异常分类/释放边界后，内部超时为 `Timeout`，调用方取消保持原语义；13 项相关测试通过，独立复核确认关闭。证据：`aggregation/publication-timeout-red.trx`、`publication-timeout-green.trx`。
- [x] **FR03 / CLOSED：含百分号路径的引用重写失真。** 先执行 JSON Pointer 转义，再做 URI fragment percent encoding。本地/跨服务的有效 `operationRef` 原来均解析到不存在目标，修复后定位同一操作对象；13 项合并测试通过，独立复核确认关闭。证据：`aggregation/merge-operation-fragment-red.trx`、`merge-fragment-green.trx`。更早的 `merge-fragment-red.trx` 是既有 Reader 拒绝 paths Response ref 的无效夹具诊断，不作为此修复的 RED 证据。
- [x] **FR04 / CLOSED：隐式判别器包含无关模型并二次方膨胀。** 已改为实际 oneOf/anyOf 命名分支与相关 allOf 派生索引，显式映射优先、循环遍历去重，生成时累计字节与项数预算。100 个小模型的语义和预算用例均先 RED，修复后 MergeTests 15/15；独立复核确认关闭，最终全项目 98/98。证据：`aggregation/discriminator-growth-red.trx`、`discriminator-growth-green.trx`。

审查轮次：主代理审查 SDK/打印并关闭 FR01；新上下文独立审查者检查运行时模块，主代理分别修复 FR02、FR03、FR04，原审查者逐项复核。审查者未修改工作区，也未重跑无关测试。当前 Critical/Important/Minor 待修项均为 0。这是规定范围内的代码与测试结论，不宣称所有部署组合不存在漏洞。

## 剩余 TODO 与边界

**Blocked Approval**

- [ ] **A01：** 真实业务 API 契约基线批准。现有示例候选未覆盖业务所有者的批准；不写入 `contracts/baseline`。
- [ ] **D04-ADOPT：** 真实业务采用字符串数值协议。需明确字段和接口版本、服务端同步收发字符串并执行数值语义校验，再运行相应业务 HTTP 测试。

**Blocked External**

- [ ] **E01：** 当前候选的远程 CI。流程已准备，本地执行不能替代 GitHub Actions 运行。
- [ ] **E03：** 真实 IdP、反向代理、Redis、Cookie 与共享 Data Protection 密钥环境验收，包括跨实例撤销传播。
- [ ] **D03-PROD：** 真实业务文档的延迟、常驻内存与容量评估；生产阈值尚未批准。

**Deferred**

- [ ] **D01：** Knife4j、Scalar 旧框架、跨 UI Token 插件复用；本轮按用户选择沿用现有 Scalar。
- [ ] **D02-EXT：** Ocelot/动态发现、OpenAPI 3.1 与合并时 YAML/版本转换，需单独支持范围与依赖兼容评审。
- [ ] **D04-NUMBER：** 现有 number wire 协议上的无损解析 SDK；当前交付是独立新字符串协议候选。

**Accepted Limitations**

- Examples/FV 的 Swagger 同步过滤器仍须使用可同步释放的依赖；异步 IO 放在独立准备阶段。宿主负责调度发布、源数据版本以及跨进程一致性。
- 合并只接收固定白名单的 OpenAPI 3.0 JSON；不加载额外引用，顶层 path refs、Reference siblings 和不明确的安全地址映射应先规范化；扩展和业务示例不猜测其引用语义。
- 租户缓存是进程内实例。权限/配置版本和可信身份由宿主解析；分布式部署应广播失效或使用相应版本。源服务配合取消，不能强行终止不响应取消的宿主代码。
- 精确 SDK 普通 pattern 约束文本形状，不执行数值范围、scale、multipleOf；宿主必须校验。受影响组合 schema 和外部示例 fail-fast。
- PDF/Word 是离线阅读导出；每个输出原子发布，不承诺多文件事务或任意网页布局复制。

**Verified Boundaries**

- 暖缓存请求仍先验证登录/策略/可信租户，退出、降权、权限和配置版本切换不复用旧分区。
- 失效期间的租户构建不能回填；未知文档、超预算、无效源、超时、取消和释放失败不发布半成品。
- SDK 新接口拒绝数字 token、越界、无效文本、过高精度与枚举外字符串；保留原始精确请求/响应证据。
- 打印阻断来源脚本和外链，取消/失败保留已有目标；PDF 实际网络请求为零。

**Not Applicable**：新入口没有历史等价实现，不伪造 before/after；本轮没有执行正式发布或替换业务协议。

## 本轮收口状态

- Implementation：**8/8**。
- Local Gate Groups：**7/7**（核心/FV、缓存、聚合/租户、打印、SDK、包消费、独立审查与最终静态检查）。
- External Acceptance：**0/5**（A01、D04-ADOPT、E01、E03、D03-PROD）；与本地实现进度分开计数。
- OPEN_ACTIONABLE：**0**；No-Progress Check：CHANGED（四项真实发现已关闭）。
- Next Action：STOP；本轮本地实现闭环，不因外部状态自动新增 Fix 循环。
- Task Status：STOPPED_BLOCKED（本地实现完成，剩余外部验收）；RELEASE_STATUS：BLOCKED_EXTERNAL_AND_APPROVAL。
