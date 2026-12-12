# 优化闭环与验证记录

日期：2026-12-02；候选为 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加当时未提交的工作区。本轮保留此前所有修改，不代表代码已经提交或发布。

对应 [当前 TODO](feature-status.md)、[实施计划](superpowers/plans/2026-12-02-optimization-closure.md)、[其余优化方案](optimization-solutions-2026-12-02.md)。原复审报告保留发现问题时的结论。

## 本轮交付 TODO

- [x] **R06：** 聚合在 OpenAPI Reader 之前检查结构预算，避免初始递归 DOM 构建先于限额检查。深度、节点和别名展开共同受限；有限合法别名和原文档字节仍保留，异常对外表现为固定 InvalidDocument。
- [x] **R07 / O04：** 整数、小数和科学计数法的等价值获得相同整数范围诊断；binary64 舍入单独报告，非有限数受控拒绝，源字节/哈希不变。
- [x] **V01：** 真实 Scalar 原生授权输入完成 401→200→401；验证实际业务请求及响应、PathBase、文档会话独立性和退出后的保护。
- [x] **O08：** 正式本地 nupkg 消费者、独立恢复缓存、来源映射和程序集身份检查，接入 CI；候选哈希错误在启动 HTTP 前失败。
- [x] **O09：** 本地参数/请求体/响应引用解析，模型属性表、独立搜索和可展开跳转；编码、循环、缺失引用及断网窄屏行为有验证。
- [x] **后续方案：** D01–D06、O07、O10 共八组方案已给出实现路径、兼容边界、取舍、验收和推荐任务；功能代码仍为 DEFERRED。

## 影响范围与验证选择

| 影响维度 | 本轮变化 |
| --- | --- |
| ChangedFiles | Aggregation 解析 helper/调用点；数值预检及测试；核心离线渲染器及 Export 测试；样例 PathBase、浏览器脚本；新包消费者、进程探针、CI 与文档 |
| ChangedProjects / TFMs | 核心五目标（渲染器保持 API 兼容）、Aggregation net10、样例 net6/net10；新探针/包消费者 net10 |
| ChangedPublicContracts / Providers | 无公开 API、wire 契约、Provider 接口或版本变更；未改真实基线 |
| ChangedRuntimePaths | 远程文档前置解析、离线 HTML/Markdown 渲染；样例增加可选 PathBase |
| ChangedBuildPackaging | 新增 consumer/probe 工程与 CI 门禁；生产 PackageReference/TFM 及版本不变 |
| ChangedBenchmarkHarness | 无；缓存热点未修改，原性能证据按范围复用 |
| AffectedDependents | 离线导出使用者、聚合调用者、样例和可选包消费者 |
| RiskLevel | R06 HIGH；O09/V01 MEDIUM；R07/O08 验证工具 MEDIUM |

先运行 L1，再扩大到受影响项目 L2，以及文件格式、进程边界、实际包和浏览器 L3。未因文档更新或远程 CI 未运行重跑全量 Solution/性能矩阵。每项具体 TRX、日志、候选源码和程序集哈希由 本轮清单（`artifacts/optimization-20261202/candidate-manifest.json`） 固定。

## 验证结果

| 门禁 | 结果与证据 |
| --- | --- |
| G1 静态检查 | PowerShell/XML/CI YAML、Node 语法、Git diff 与本轮文档链接/编码检查；结果写入 `static-check.json`。保留已有 CRLF 规范化提示。 |
| G2 核心 | L1 Export net6/net10 各 28/28；引用及复核边界用例均先 RED。L2 非性能 net6 150/150、net10 152/152 为本轮复核补修前结果，非 Export 范围复用；补修只改变私有 Pointer 路径，不重跑缓存探针。 |
| G3 聚合 | L1 18/18，L2 69/69；5 个独立进程探针全部 PASS。深度 16384 JSON/YAML、循环和超预算别名均正常退出并返回受控拒绝；合法文档成功。 |
| G4 数值工具 | 13/13；RED 有 26 个预期断言失败，GREEN 无失败。11 次 CLI 调用覆盖风险门禁、非法数值、UTF-8 BOM 与源字节/SHA256 不变。 |
| G5 包消费 | core 五目标及 Scalar/Aggregation 打包，版本仍为 1.5.4。默认打包/SkipPack 模式及身份负例成立。复核补修后的核心包在 `sealed-feed`；`package-consumer-sealed` 独立恢复后 5/5 HTTP、3/3 实际程序集匹配。旧包及中间包保留原身份。 |
| G6 样例/浏览器 | 样例 net6/net10 构建、实际四格式导出；正式 `browser-sealed/result.json` PASS。业务状态 401/200/401；错误、外部资源和离线网络请求均为 0。 |
| G7 独立复核 | gpt-6.1-sol / max 完成三次审查记录；O09-R01/R02 均 CLOSED，OPEN_ACTIONABLE=0，最终代码/包/浏览器身份一致；结论见 `independent-review.md`。 |

样例保留 SDK 的 NETSDK1138 提示；核心打包保留原有 obsolete 警告。新包 consumer 构建为零警告、零错误，不能因此将整个仓库描述为无警告。

浏览器诊断曾因两个测试假设失败：Scalar 空字段发送无 Token 的 `Bearer`；首次调用后欢迎面板中的 Send request 按钮消失。最终断言检查没有业务令牌，并使用持续存在的工具栏发送控件。`browser-final`、`browser-accepted` 和 `browser-request-state` 是诊断输出，最终以 **browser-sealed** 为准；未通过增大 timeout 掩盖问题。

独立复核发现两个 O09 的 P2 问题：编码分隔符 `%2F` 可能生成不存在的模型锚点，以及本地 JSON Pointer 不支持数组。补修统一 URI 解码与 Pointer 分段，并只为实际模型建链接；数组下标严格限制为规范 ASCII 十进制下标。复核还确认 .NET 数值解析可接受尾部 NUL，新增 `1%00` 双元素数组用例先 RED 后修复。相关 10 个边界用例随 Export 集在两目标通过；嵌套、无效引用保留原文本。

数值静态校验首次 PowerShell 引号命令无效、包 workflow 验证脚本首次断言自身有误，也已在各自证据目录明确标记并修正。它们不是生产代码测试失败，不计入最终 PASS。

## 证据复用与身份

旧候选中的 544 个源文件在复审开始时已全部确认；本轮与旧清单比较，既有文件变更限定在当前实现/测试/CI及四份状态文档，新增文件逐一加入本轮清单。

- FV 投影/DI、旧安全/Token 插件及缓存热点没有变化：复用相关测试与性能证据。
- 核心离线渲染已变化：用本轮 Export、样例导出及浏览器验收替代其旧证据。
- 包身份已变化：本轮 nupkg、缓存、输出与实际加载程序集全部核对；旧 .NET 3.1/5 消费者仅保留旧候选历史结论，本轮核心五目标打包成功不等于这些运行时已重新运行。
- 新增进程探针复用修复前独立崩溃证据作为根因，不再让旧实现重复崩溃。新的成功/拒绝结果有独立子进程、固定输入、30 秒预算和可审查日志。
- 同日依赖审计保留原报告身份；本轮没有升级依赖，也未声称重新查询漏洞数据库。

## 当前分类与停止条件

| 分类 | TODO / 结论 |
| --- | --- |
| Completed | 本轮 5/5 实施项与八组后续方案 |
| Open Actionable | 0；独立复核发现的两项 O09 问题均 CLOSED |
| Blocked Approval | A01：真实业务 API 基线批准，候选不能代替业务负责人确认 |
| Blocked External | E01：当前候选的远程 CI；E03：真实 IdP/代理/Redis/Data Protection 部署 |
| Not Applicable | 本轮无等价 before 的新功能，不伪造性能比较；未修改缓存热点，不新建性能阈值 |
| Accepted Limitations | 有界同步 Reader 不可强制抢占；聚合为固定服务级文档；离线不联网/不 Try it out；SDK 类型限制和同步过滤器生命周期保持明确 |
| Verified Boundaries | 解析超限受控拒绝；未知服务不访问上游；错误包身份在 HTTP 前拒绝 |
| Deferred | D01–D06、O07、O10 的功能实施，按用户要求先交付具体方案 |

最终状态：IMPLEMENTATION_STATUS=PASS_WITH_DOCUMENTED_SCOPE，TEST_STATUS=PASS_SCOPED；本地门禁 7/7。计入 A01/E01/E03 后，总门禁 7/10，RELEASE_STATUS=BLOCKED_EXTERNAL_AND_APPROVAL。OPEN_ACTIONABLE=0，GOAL_STATUS=STOPPED_BLOCKED；不因外部门禁或 DEFERRED 方案自动进入下一轮 Fix。没有 stage/commit/push/publish，没有版本修改或基线覆盖。
