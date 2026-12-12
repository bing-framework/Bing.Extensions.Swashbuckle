# O07 CSP 实施与验收记录

日期：2026-12-02，Asia/Shanghai。范围为用户选定的 O07，基于 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加现有工作区。接入方式见 [CSP 文档](content-security-policy.md)，逐项任务见 [实施计划](superpowers/plans/2026-12-02-content-security-policy.md)。主代理负责集成，Scalar 独立实现与审查使用 `gpt-6.1-sol / max`；未使用 luna_worker。

## 已完成 TODO

- [x] **CSP-01 / CLOSED：策略选项。** 显式启用 Nonce / Hash、宿主 PolicyFactory / NonceFactory、可信内容 SHA-256、每响应随机 nonce、响应头与 HTML 一致、no-store、保留已有 CSP。拒绝非法 nonce 和响应头控制字符。
- [x] **CSP-02 / CLOSED：核心页面。** Swagger 严格首页、登录、退出确认、OAuth 回调覆盖。初始化和回调脚本外置，配置 HTML 编码且只替换一次，禁止字符串函数回退；注册回调、业务 Token 及刷新恢复可用。根/自定义前缀与 PathBase 已覆盖。
- [x] **CSP-03 / CLOSED：Scalar。** 外置初始化、配置编码、nonce meta/脚本一致、同一登录边界。真实请求体编辑和 Token 401→200→401 通过；样式只在宿主显式选择例外时放行。
- [x] **CSP-04 / CLOSED：验证。** 五目标编译、Core/Scalar 测试、JavaScript 测试、包嵌入资源及实际样例 DLL 身份；Chromium/Edge × Nonce/Hash 四组浏览器通过。正常流程零违规，主动三类攻击分别拒绝，恶意文档独立验证。
- [x] **CSP-05 / CLOSED：交付说明与复核。** 已给接入示例、实际 hash、固定资产/浏览器矩阵、缓存和第三方限制。CI 接入两模式，同一候选的源文件、程序集、包与最终证据固定在 [candidate-manifest.json](../artifacts/csp-20261202/candidate-manifest.json)。

## 审查问题闭环

| 编号 | 状态 | 问题、修复与验收 |
| --- | --- | --- |
| CSP-RESOURCE-ALIAS | CLOSED | 自定义前缀下，固定 MVC `/swagger/resources` 别名可匿名返回新初始化文件。严格模式将别名纳入同一授权边界；真实 ApplicationPart 下根/自定义前缀 × 独立/宿主认证四组合修复前均失败，修复后通过，浏览器还覆盖退出后的拒绝。仅涉及固定脚本，不含用户配置或 Token。 |
| CSP-PROBE-ATTRIBUTION | CLOSED | 恶意文档与正常流程混在一起，Edge 净化恶意事件属性时的 CSP 拒绝被误判为功能回归。单变量对照定位后，恶意文档使用独立导航和 URL 归因；只允许预期的 inline script 拒绝，正常流程仍零违规。主动三个 probe 的断言均限定 policy 阶段，不能借文档阶段的事件通过。 |

独立复核还检查了配置/标题编码、单次模板替换、nonce/hash 生命周期、已存在 CSP 的保留、字符串回调拒绝、固定样式 hash、嵌入资源和 CI 接线。原始审查结论摘要及当前源码身份封存在本轮 artifacts；未发现剩余本地可执行项。

## 验证与证据

所有路径相对 `artifacts/csp-20261202`。

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| Core 全项目 net6 / net10 | 别名补修前 178/178、180/180；非授权范围复用 | `core-tests.log`。两 TFM 当时使用同名 TRX，net6 TRX 被覆盖，因此 net6 全项目计数以该日志为证，不能把残留 TRX 当作两份结果。 |
| 最终 CSP / Authorization / Route 定向 | net6 46/46、net10 46/46，覆盖别名补修 | `tests/csp-auth-final-net6.trx`、`tests/csp-auth-final-net10.trx` |
| Scalar | 27/27 | `tests/csp-scalar-l2.trx`；Scalar 生产/测试范围在此后未改。Core 固定样式 hash 与别名增补由 Core 定向和最终跨项目浏览器覆盖。 |
| JavaScript | 39/39 | `javascript-tests.log`；生产 JS 和该测试组此后未改 |
| 五目标 Core / net10 Scalar 打包 | PASS，新资源存在，样例实际 DLL 与 nupkg 一致 | `core-pack-final.log`、`scalar-pack-final.log`、`package-assets-final.json`、`packages/` |
| FV 样例 net6/net10 | PASS，0 错误；已有 net6 EOL/过时 API 提示保留 | `sample-build-final.log` |
| Chromium 151.0.7922.34 | Nonce / Hash 均 PASS | `final-chromium-nonce/result.json`、`final-chromium-hash/result.json` 及截图 |
| Edge 158.0.4370.45 | Nonce / Hash 均 PASS | `final-msedge-nonce/result.json`、`final-msedge-hash/result.json` 及截图 |
| 静态检查与独立审查 | PASS | Node 语法、工作区 diff check、最终源哈希及审查摘要 |

四组真实浏览器都验证：登录、Swagger 注册回调、实际业务 POST、Token 刷新恢复、真实 OAuth 弹窗、Swagger 退出确认、Scalar CodeMirror 编辑、业务授权 401→200→401、文档 Cookie 独立性、Scalar 退出、匿名/退出后资源别名拒绝和 390px 页面。记录 `script-src-elem`、`style-src-elem`、`connect-src` 三类主动拒绝；恶意文档单独断言脚本不执行且最终 DOM 不保留 onerror。所有正常事件、pageerror 和意外外部资源请求为 0。

## 历史诊断与证据复用

初次 nonce 单测失败来自 HTML 实体解码断言，已修正；初次浏览器发现固定 Swagger SVG style 未被授权，已加入精确 hash。随后的页面文本定位失败属于测试定位器，已改用实际操作路径。`browser-*-final` 是显式 Edge 下、攻击尚未分阶段时的失败诊断，不是最终验收；`browser-edge-clean-control` 只用于单变量定位，不计入完整攻击验收。之前所有浏览器结果均保留，**仅 `final-{chromium,msedge}-{nonce,hash}` 为当前完整浏览器证据**。

未改变的文档生成、FV 投影、聚合、SDK 和缓存逻辑沿用上一阶段相关范围证据，不把旧包消费者或旧 API 基线当作 O07 新包身份。Core 新包仅声明本轮表中实际完成的包内容/样例身份和编译检查；远程发布与真实环境仍单独验收。新特性没有等价性能 before，本轮没有性能改动或新阈值，未重跑无关 Benchmark。

## 剩余项与停止状态

- **Completed：** CSP-01 至 CSP-05，5/5；审查中的两个 finding 已关闭。
- **Open Actionable：** 0。
- **Blocked Approval：** 本次 O07 无新增项；仓库原 A01 真实 API 基线批准仍独立存在。
- **Blocked External：** O07 远程 GitHub Actions 未执行；CI 已备好。本地 OAuth 弹窗不等于真实 IdP/Redis/反向代理部署验收，原 E03 保留。
- **Not Applicable：** 新特性同语义性能 before；本轮不声明性能提升。
- **Accepted Limitations：** Scalar 1.86.1 的主题/CodeMirror 动态 style 没有完整 nonce 入口。默认策略不放宽，严格默认下不能承诺 Scalar 全部样式正常；宿主显式页级例外后提供完整调试，要求全面禁止 inline style 时使用本轮 Swagger UI。外部源、宿主 HeadContent 和不同第三方版本必须按实际部署重新验证。
- **Verified Boundaries：** 两个固定浏览器/资产组合下，正常交互与三类策略拒绝已验证；不是任意第三方版本或容量认证。
- **Deferred：** D01–D06、O10 留在后续方案中，不进入本轮修复。

Round 3：Implementation **5/5**；本地 Gate **6/6**（Core、Scalar、JS、构建/包、浏览器、审查/文档），加远程 CI 为 **6/7**。No-Progress Check：CHANGED，最后变化为有效的测试归因修复。IMPLEMENTATION_STATUS=PASS_WITH_DOCUMENTED_SCOPE，TEST_STATUS=PASS_SCOPED，RELEASE_STATUS=BLOCKED_EXTERNAL（整体仓库另有 A01/E03）。Next Action=STOP，不因外部门禁未运行继续自动修改。
