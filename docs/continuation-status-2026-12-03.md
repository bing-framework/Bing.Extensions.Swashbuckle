# 后续兼容、配置发布与 number SDK 状态

日期：2026-12-03，Asia/Shanghai。承接用户“继续实现后续的整体功能”，本轮按 [实施计划](superpowers/plans/2026-12-03-continuation.md) 推进。候选基于当时的 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加保留的未提交工作区。上轮 8/8 的 [历史闭环记录](followup-status-2026-12-03.md) 不改写；本页记录新增范围。

## 本轮 TODO

| TODO | 编号 | 本轮范围 | 状态 |
| --- | --- | --- | --- |
| [x] | UI-COMPAT-01 | Scalar net6/net10 共用实现；两目标单元、浏览器、CSP、隔离包消费与 CI | CLOSED |
| [x] | AGG-DISCOVERY-03 | 可信宿主发布完整白名单/凭据/路由快照，版本冲突、撤销、缓存隔离与有界并发 | CLOSED |
| [x] | SDK-NUMBER-02 | 保留原 number wire 的 C#/TS SDK，精确 JSON token、生成器、边界与真实 HTTP | CLOSED |
| [x] | REVIEW-02 | 独立审查、当前索引、静态检查和候选身份清单 | CLOSED |

接入：[Scalar](scalar.md)、[聚合配置目录](aggregation-catalog.md)、[number SDK](sdk-number-wire.md)。版本与依赖版本不变；未暂存、提交、推送、发布或替换业务 API 基线。所有子代理使用 `gpt-6.1-sol / max`，未使用 luna_worker。

## 已获得的验证证据

路径相对 `artifacts/continuation-20261203`；首轮诊断文件保留但不作为最终 PASS。

| 验证组 | 结果 | 证据 |
| --- | --- | --- |
| Scalar 单元 | net6 **27/27**；net10 **27/27** | `scalar/*_net6.0.trx`、`scalar/*_net10.0.trx`，最终清单逐文件固定 |
| 真实 Scalar 调试 | 两目标通过；原生 Token 401→200→401、登录/退出、PathBase、零外部资源请求 | `browser-net6/result.json`、`browser-net10/result.json` |
| CSP 浏览器 | 两目标 × nonce/hash，共 **4/4** | `csp-net6-nonce/result.json`、`csp-net6-hash/result.json`、`csp-net10-nonce/result.json`、`csp-net10-hash/result.json` |
| 聚合 | Catalog 定向 **15/15**，完整项目 **113/113** | `aggregation/catalog-http.trx`、`aggregation/aggregation-final.trx` |
| 精确 number SDK | 工具 **28**；codec C# **82×2**、TS **82**；HTTP C# **67×2**、TS **68×2**，共 **544** 项 | `sdk-number/review-final/verification.json`、`sdk-report.md` |
| 最终 nupkg 消费 | net6 **4** 项（**3** HTTP、**2** 程序集）；net10 **11** 项（**9** HTTP、**3** 程序集） | `package-final-net6/20261203T062320543Z-e6c1c4ba/`、`package-final-net10/20261203T062320538Z-d594c0d0/` |

包消费从隔离 feed / NuGet 缓存还原，比对候选 nupkg、缓存、输出及运行时加载 DLL 身份。Scalar 增加 net6 包目标后，包 README 同步更新；两可选包的最终重打包位于 `final-packages/`，随后重新执行两目标消费者。核心包复用上轮完全相同的包，未把新文档索引当成核心运行时变化。

独立审查（`artifacts/continuation-20261203/independent-review.md`） 结论为 PASS_SCOPED，当前 OPEN_ACTIONABLE = 0；已逐一核对 SDK 15 个源码、16 个产物、14 条命令与日志 hash。最终源码、程序集、包和各组证据绑定在 当前候选清单（`artifacts/continuation-20261203/candidate-manifest.json`）。静态检查包含变更文本编码/本地链接、三份 workflow YAML、git diff --check、复用源码和共享构建输入身份。

核心非性能 net6 202/net10 204、FV11 63/64 与 FV12 64、缓存 8 项及 4 组探针、打印 8 项及 52 页视觉证据、字符串 SDK 27 项及 168 HTTP 场景按未变源码范围复用。比对记录为 `reused-scopes.json`，原证据与候选身份见上轮 manifest；本轮未重新运行生产性能矩阵。Scalar 样例和浏览器 harness 已变，使用上述新证据。

## 发现与修复

- [x] **CT01 / CLOSED：取消观察测试竞争。** 原测试的取消回调可能在异步继续执行时被先行 Dispose；改为等待上游实际抛出取消异常。`aggregation-continuation.trx` 为 112 通过 / 1 失败的诊断记录，`catalog-cancel-observation.trx` 定向 2 项及 `aggregation-final.trx` 113 项均通过。生产取消实现未因该测试竞争改变。
- [x] **NS01 / CLOSED：TypeScript 数值文本末尾换行。** 改为检查词法匹配确实消费全部文本；C#/TS 共享尾随换行负例与真实请求前拒绝检查通过。
- [x] **NS02 / CLOSED：SDK 输出预算。** C#/TS 同时限制输入和改写后的 UTF-8 字节数；输出膨胀负例通过。
- [x] **NS03 / CLOSED：运行时路径错配不得绕过精确适配。** plan 显式记录所有操作；未知 method/path 在发送前受控拒绝，生成阶段拒绝动态或歧义路径。真实生成客户端的错误 base path 与错误方法负例通过，不把原 number 交给普通 JSON.parse。

- [x] **NS04 / CLOSED：UTF-8 charset 一致性。** C#/TS 均只接受未声明 charset 或 UTF-8 的受影响 JSON body，拒绝其他声明；codec/transport 回归通过。
- [x] **NS05 / CLOSED：方向专用字段被双向要求。** request/response 各自检查 required，分别剔除 readOnly/writeOnly 字段；本地引用注解、生成 DTO 的 null 占位及内部视图 optional 同步处理。两语言、两服务目标的真实消费者通过。
- [x] **NS06 / CLOSED：可选请求体被误判必填。** plan 保留 requestBody.required；真正缺失的可选 body 不改写请求，响应仍精确适配。必填缺失在发送前拒绝；JSON null 不视为缺失，保留 nullable 校验。C# 生成方法的省略限制另列下方。

SDK 当前完整证据为 `sdk-number/review-final/verification.json`（544 项）。早先 `final/`（509）、`final-example/`（513）属于修复前源码，明确被当前证据替代。`diagnostic-r1/` 的负例构造器错误、`ns05-ns06-codec/` 扩充 fixture 后按操作下标取值的测试错误均已修正，历史记录未覆盖。数量为跨运行时的检查次数，不是 544 个不同业务场景。

## 剩余事项分类

**Blocked Approval**

- [ ] A01：真实业务 API 契约基线批准，不能用示例候选替代。
- [ ] D04-ADOPT：若业务采用独立字符串 wire 方案，需要字段、接口版本和服务端实现决策；number-wire 方案不以该决策为前提。

**Blocked External**

- [ ] E01：当前候选远程 CI；新增流程只代表已准备，不代表 GitHub Actions 已执行。
- [ ] E03：目标 IdP、Redis、反向代理、Cookie 与共享 Data Protection 密钥环境验收。
- [ ] D03-PROD：真实业务延迟、常驻内存与容量评估及阈值批准。

**Deferred**

- [ ] D01-EXT：Knife4j、Scalar net5/netcoreapp3.1、跨 UI Token 复用。net6 已单独完成；其余范围需要独立适配设计。
- [ ] D02-EXT：Ocelot/Consul 专用发现适配、OpenAPI 3.1、合并时 YAML/Swagger2 转换。当前已提供宿主发现结果发布协议，未增加第三方发现依赖。

**Accepted Limitations**

- number SDK 的选定 DTO 字段为 string；服务端 OpenAPI 与 HTTP 仍为 number。仅保证显式映射字段，保守支持静态路径和 JSON schema 子集；TypeScript HTTP 证据来自 Node，未声明浏览器验证。未声明的错误响应和未受影响操作不经过适配器 body 预算，见接入文档。
- 固定 NSwag C# 的可选 body 参数 null 会生成 JSON null；非 nullable schema 将在发送前拒绝，不能用参数 null 表达无 body。没有改变该语义的开关；替代为同一 HttpClient+NumberWireHandler 发送真正无 body 请求，具体配方和 net6/net10 HTTP 证据已提供。TS 生成客户端的省略和提供均已验证。
- Scalar 仅验证固定 1.86.1 资产，沿用已说明的页级样式 CSP 例外；凭据不跨 UI 自动共享。
- Catalog 由可信宿主更新；每次是完整配置替换，省略合并回调即禁用合并。更新失败保留现状，撤销需发布有效空白名单。上游内容的一致性由版本文档 URI 保证，不是分布式事务。
- Catalog 取消可传播到内建 HTTP；同步解析和不配合取消的宿主代码不能强制抢占。并发上限不等于生产吞吐证明。

**Verified Boundaries**

- Catalog 每版本最多 32 服务；目录最多 16 在途请求，入口等待队列为零，第 17 个受控拒绝；最多 16 个正在读取的旧版本加当前版本。同服务缓存锁等待仍计入入场名额与超时。
- SDK 已验证 1 MiB 输入/输出预算、深度 64、100000 token、数值文本 256 字符及指数绝对值 256；精确限制 Int64/UInt64 和 .NET decimal 范围，非法 selected 输入在底层 HTTP 前拒绝。
- 暖缓存也先授权；凭据、URI、路由与缓存按版本切换，已退休请求不能回填或返回撤销后的结果；无效候选不污染当前配置。

**Not Applicable**：新增入口没有历史同构实现，不伪造 before/after；未执行正式发布。

## 收口状态

- Task：continuation-20261203 / REVIEW-02；Round：2（独立初审后一次相关修复复核）。Implementation：4/4；Open Actionable：0。
- External Acceptance：0/5；与本地实现进度分开。
- Validation：L0 编码、链接、YAML、构建和身份；L1/L2 Scalar、聚合及 SDK 受影响测试；L3 真实浏览器、HTTP 与独立包消费；L4/L5 不重跑无关全 solution/性能矩阵。未变核心/FV/打印/缓存/字符串 SDK 范围按 SHA 复用。
- No-Progress Check：CHANGED（NS05/NS06 闭环）；Next Action：STOP。
- Implementation / Test Status：PASS_SCOPED；Performance Evidence：REUSED_UNCHANGED_SCOPE；Resource Evidence：VERIFIED_BOUNDARY；Release Status：BLOCKED_EXTERNAL_AND_APPROVAL；Goal Status：STOPPED_BLOCKED。
