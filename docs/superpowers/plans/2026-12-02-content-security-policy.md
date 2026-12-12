# O07 内容安全策略实施计划

用户已授权先推进 O07。保持当前工作区已有变更；不提交、不修改版本、依赖或 API baseline。子代理使用 gpt-6.1-sol / max，禁用 luna_worker。

## 方案与验收

- [x] CSP-01：新增显式启用的 CSP 选项、Nonce / Hash 模式、宿主 PolicyFactory。默认不改变旧页面行为。Nonce 每个 HTML 响应生成，页面/响应头一致，no-store；已有宿主策略保留为独立限制。
- [x] CSP-02：严格 Swagger 首页使用外部初始化脚本、安全 JSON 数据载体、注册回调，不执行字符串函数。覆盖登录、退出、OAuth2 回调、PathBase、根路由及自定义 UI 前缀。
- [x] CSP-03：Scalar 初始化外置、配置安全编码、nonce meta 与响应一致。Scalar 1.86.1 的动态 style 不支持完整 nonce；仅在宿主显式增加页级 style-src-elem/attr 例外后验收，不自动放宽默认策略。
- [x] CSP-04：验证单元/集成测试、五目标编译、真实 Chromium/Edge 下 nonce 与 hash 两种模式的登录、Swagger、回调、Token、Scalar 请求与退出；收集 CSP 事件，验证注入脚本、样式和跨域连接确实被拦截。
- [x] CSP-05：文档写明接入方式、实际 hash 清单/生成路径、缓存要求、支持矩阵与第三方边界；独立代码复核并封存本轮证据。

## Change Impact Analysis

ChangedFiles: Core CSP 选项与页面渲染、登录模板、严格首页资源；Scalar 页面；样例；对应测试与说明。
ChangedProjects: Bing.Extensions.Swashbuckle、Scalar、FluentValidation 样例及 Core/Scalar 测试。
ChangedPublicContracts: 新增可选 CSP 配置及页面上下文，旧 API 不删除、不改默认行为。
ChangedRuntimePaths: 文档 HTML、登录/退出、OAuth2 回调和初始化静态资源；文档生成/导出/聚合算法不变。
ChangedProviders: 无。
ChangedTFMs: 无；Core 五目标必须编译，运行测试 net6/net10；Scalar net10。
ChangedBuildPackaging: 新增嵌入资源；不改依赖和版本。
ChangedBenchmarkHarness: 无。
ChangedDocsOnly: 否。
AffectedDependents: Scalar、既有 SwaggerEx 消费者、FluentValidation 示例。
RiskLevel: HIGH（浏览器安全策略、登录边界、旧框架兼容）。

## 执行与证据

L0 编译与 diff 检查 → L1 CSP 精准测试 → L2 Core/Scalar 项目测试 → L3 真实浏览器及依赖项目编译。仅在实际回归风险要求时扩大；不重跑无关性能/容量矩阵。旧 artifacts 保持不变，新证据写 artifacts/csp-20261202。

流程适配：本任务在已有共享工作区继续，主代理负责紧密相关的 Core/集成，子代理负责独立 Scalar 适配与复核；不采用技能中的自动提交、worktree 删除和按提交生成审查包步骤。复核以明确文件列表、当前源哈希和测试结果为依据。

状态：Round 3，CLOSED 5/5，OPEN_ACTIONABLE 0。无新增审批阻塞。Scalar 第三方完整 style nonce 能力为已审计边界；宿主配置例外不得描述为全禁 inline。外部 CI/发布不属于本次本地完成声明。最终证据、状态分类与停止条件见 [收口记录](../../csp-status-2026-12-02.md)。

补修影响分析：Round 2 仅改变严格模式旧 MVC 资源别名的授权识别；公共契约/Provider/TFM/包图不变，涉及 Core 授权中间件及新用例，RiskLevel=MEDIUM。先执行四组合 RED，再执行 net6/net10 的 CSP/Authorization/Route 定向回归及浏览器登录/退出别名检查。Round 3 仅调整浏览器测试的攻击事件归因；生产代码不变，RiskLevel=LOW，只运行相关浏览器组合。未重复无关缓存/聚合/SDK 性能检查。
