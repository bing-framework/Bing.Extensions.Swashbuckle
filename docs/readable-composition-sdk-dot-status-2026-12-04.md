# 离线组合模型与 SDK 带点路径记录

更新：2026-12-04（Asia/Shanghai）。本记录对应当时尚未提交的工作区；历史报告和证据保持原候选身份。总表见 [当前功能状态](feature-status.md)，实施范围和影响分析见 [计划](superpowers/plans/2026-12-04-readable-composition-and-sdk-path.md)。

## 已完成 TODO

- [x] **DOC-COMPOSITION-01：** HTML/Markdown 在接口类型和模型中显示 `allOf`、`oneOf`、`anyOf`，在模型索引中显示每个分支和可解析的直接属性。本地模型引用可跳转；缺失、外部或循环引用保留原始文本，不发起网络访问。每个模型展开分支及属性有限额，完整 JSON 仍保留。
- [x] 属性的必填标记只取所在分支，未尝试合并 allOf、判定 oneOf 唯一性或推断 anyOf 约束。JSON/YAML 协议不变。阅读方式和上限见 [离线导出说明](document-delivery.md#离线导出)。
- [x] **REVIEW-COMPOSITION-01：** 独立复核发现组合类型在深度超限时未扣减节点预算，可能遍历全部深层分支；已调整预算与截断顺序，并补充 12 层数组加 300 分支的回归。修复前输出 300 个省略号，修复后只输出一个截断标记。
- [x] **SDK-DOT-05：** 投影器与 C#/TypeScript number-wire 路由器同步允许单段参数含普通英文句点；整段 `.`、`..`、百分号编码、Unicode 和跨段值仍拒绝。更新模板重叠检查并验证固定路径优先。见 [SDK 接入](sdk-number-wire.md#范围与失败行为)。
- [x] 真实生成客户端在 net6/net10 上运行 C#/TypeScript HTTP；固定 Chromium 使用实际 Fetch 调用两种目标。离线 HTML 在断网 Chromium 中验证搜索、模型链接、390px 布局与零外部请求。
- [x] DOCX 生成后检查 OOXML 正文和无外部关系，PDF 生成并检查 PDF 文件封套；本轮没有在 Word 中重开，也没有做 PDF 文字提取或视觉检查。

## 本轮验证

| 范围 | 结果和证据 |
| --- | --- |
| 导出回归 | 修复后 net6/net10 的 `ExportTests` 各 33/33。见 net6（`artifacts/readable-composition-final-20261204/tests/export-net6.0.trx`）、net10（`artifacts/readable-composition-final-20261204/tests/export-net10.0.trx`）、初始组合用例红灯（`artifacts/readable-composition-20261204/red/composition-red.trx`） 和 深度预算红灯（`artifacts/readable-composition-20261204/review-red/review-red.trx`）。 |
| 核心构建 | Release、五目标框架构建通过；保留既有 `DataContract.EnumValues` 过时警告。 |
| HTML 浏览器 | 修复后 Chromium 151 离线状态下模型搜索/跳转通过，无页面异常、外部网络请求或横向溢出；见 结果（`artifacts/readable-composition-final-20261204/browser-result.json`）。 |
| 打印消费者 | 修复后 HTML 阅读树、DOCX 内组合分支/大数和无外部关系检查通过，PDF 生成及文件封套通过；见 结果（`artifacts/readable-composition-final-20261204/print-result.json`）。这些检查不代表本轮 PDF 文字或视觉验收。 |
| SDK 工具与消费者 | 工具 39、C# codec net6/net10 各 133、TypeScript codec 134、C# HTTP 两目标各 91、TypeScript HTTP 两目标各 92、Chromium HTTP 两目标各 50，共 905 项通过；完整命令、日志和哈希见 矩阵（`artifacts/sdk-dotted-path-20261204/final/verification.json`）。 |
| SDK 红灯与证据保护 | 投影器和两语言运行时均有实现前预期失败；已存在证据目录和越界输出拒绝覆盖，见 红灯（`artifacts/sdk-dotted-path-20261204/red/verification.json`） 与 目录保护（`artifacts/sdk-dotted-path-20261204/guards-confirmed/verification.json`）。 |
| 独立复核 | 初次发现 1 项 P2 并修复，复核确认 CLOSED，当前 OPEN_ACTIONABLE 0；见 限定范围报告（`artifacts/readable-composition-final-20261204/review.md`）。 |

SDK 的值域扩大属于兼容性变化：部分同时包含变量和带点字面量的同方法模板，现在会因可匹配相同路径而被拒绝。适配器只能验证它观察到的路径；如果 URL、Request 或 HttpClient 已在上游规范化点段，原始写法无法恢复。生成代码、plan 与两语言 runtime 需要一起更新。

## 尚未完成与后续方案

- [ ] **A01 / BLOCKED_APPROVAL：** 真实 API 的契约基线需由业务所有者审核批准；现有样例候选和 lint 不能代替业务基线。
- [ ] **E01 / BLOCKED_EXTERNAL：** 远程 CI 尚未针对当前工作区运行；需通过正常提交及 CI 流程取得实际结果。本地测试不代替远程验收。
- [ ] **E03 / BLOCKED_EXTERNAL：** 真实 IdP、代理和共享缓存的环境验收需在目标部署中执行。
- [ ] **D03-PROD / BLOCKED_EXTERNAL：** 对业务真实文档测量缓存延迟、容量和内存，再由宿主确定是否启用及阈值。
- [ ] **D04-ADOPT / BLOCKED_APPROVAL：** 新字符串 wire 协议需业务方选择字段与版本并协调服务端；number-wire 适配器不要求先采用该协议。
- [ ] **DOC-COMPOSITION-EXT / DEFERRED：** 当前分支是只读结构展示；若需要合并后的模型或准确验证组合关系，应先定义符合目标 OpenAPI/JSON Schema 版本的约束合成、分支选择、冲突和递归语义，并以标准样例及真实客户端覆盖，不能把直接属性拼接当作推断结果。Markdown 链接需阅读器支持文档中的内联 HTML 锚点。
- [ ] **SDK-EXT / DEFERRED：** 要支持组合 schema，需先确定分支判定、方向注解和精确数字跨分支的适配规则；Unicode/编码路径需定义规范化和授权边界并同步三种实现；Firefox/Safari 需独立固定运行环境及消费矩阵。
- [ ] **F06-EXT / DEFERRED：** 如需嵌套 `inheritdoc`，可按 XML 节点上下文选择继承来源，保留本地优先和循环诊断，并为参数、返回值及闭合泛型增加用例；XPath `path`/`select` 仍需另定语义。
- [ ] **D01-EXT / D02-EXT / DEFERRED：** 旧框架 Scalar、Knife4j、Ocelot/Consul 适配以及 OpenAPI 3.1/合并格式转换尚未实施；需先确定目标版本、部署模型和依赖兼容矩阵，再分别实现和验证。

本地结果为限定范围的实现和验证，不证明远程 CI、生产性能或外部系统接入。未发布版本、覆盖业务基线或修改历史证据。
