# 修复执行状态

Task: swashbuckle-repair-20261025\
Candidate: `ca4014eef9170b41c96f50a095b4afc85c7a56af` + 当前未提交工作区\
Round: 第二轮补修完成；本次 Review → Fix → Review 共 2 轮（上限 3）\
Implementation: 原五阶段及本次六组补修已完成\
Goal Status: 本地工作完成；外部验收待执行

| 状态 | 结果 |
| --- | --- |
| IMPLEMENTATION_STATUS | PASS |
| TEST_STATUS | PASS：已执行的本地测试全部通过 |
| PERFORMANCE_EVIDENCE_STATUS | PASS：缓存热路径调整后重跑一次固定探针，不设性能提升门槛 |
| RESOURCE_EVIDENCE_STATUS | NOT_APPLICABLE：未要求大规模容量矩阵 |
| EXTERNAL_GATE_STATUS | BLOCKED_EXTERNAL：GitHub Actions 未运行；本机无 .NET 5 运行时 |
| RELEASE_STATUS | BLOCKED：外部兼容性矩阵尚缺证据；未发布 |
| OPEN_ACTIONABLE | 0 |
| Next Action | 停止本地自动修复；后续以实际 CI/.NET 5 执行结果验收 |

## 当前问题清单

| Finding | 分类 | 修复与证据 |
| --- | --- | --- |
| AUTH：根 UI 前缀的 index.js 未保护 | CLOSED | 根 index.js 与自定义 SwaggerDocumentUrlsPath 均受保护，HTTP 回归通过 |
| ROUTE：忽略 inline constraints 误拦截业务路径 | CLOSED | 授权匹配执行实际约束；仅匹配 GET 文档请求，.txt/业务 POST 放行 |
| URL：只接受 YAML 的模板仍生成 JSON UI 地址 | CLOSED | 优先选择允许的 json/yaml/yml，固定 YAML 模板也通过；无法推导时提示显式 SwaggerEndpoint |
| UPLOAD：可选 file 删除不同大小写 File 的必填声明 | CLOSED | 字段名按 Ordinal 匹配，保留其他字段及 Required |
| MERGE：路径合并丢失参数、servers、元数据 | CLOSED | 各路径参数/servers 保留到对应操作；不改变源对象；元数据冲突明确诊断；不同外部参数引用保留，相同扩展值可合并 |
| CONFIG：生成器提前解析后 UseSwaggerEx 配置静默失效 | CLOSED | 检测过晚的生成配置修改并提示移至 AddSwaggerEx；UI 回调可用；缓存开关过晚修改明确拒绝 |
| LOGIN：缺少失败限流、审计和可重试错误页 | CLOSED | 来源限流/容量限制、到期与成功复位；日志不含密码/凭据；401/429 保留表单与编码用户名，密码清空 |
| CACHE：缺少容量、过期和清理接口 | CLOSED | 256 已完成快照/30 分钟默认值可配置，LRU、旧 Explorer 版本清理、Invalidate/Clear；并发/失败/请求隔离保持 |
| QA：浏览器验证未进仓库和 CI | CLOSED | tests/browser 的脚本、固定依赖和 lockfile；CI 独立 Chromium 作业；本地 Session/Local 完整流程通过 |
| CONSUMER：旧框架验证没有真实版本分组和 HTTP | CLOSED | Kestrel 版本分组、文档隔离、防伪登录/退出、静态资源、multipart、旧 Cookie 重放；本机三个运行时通过 |
| LEGACY-UI：3.1/5 选择的上游 UI 资产构造函数不兼容 | CLOSED | 仅 3.1/5 使用 LegacySwaggerUI 静态文件适配，复用 7.3.2 模板/资源/配置；3.1 真实 HTTP 已通过，5 的执行归入独立环境项 |
| DEPS：旧依赖漏洞、jQuery、.NET 10 | CLOSED | 原安全覆盖保留；核心库与新示例重新审计 High/Critical=0；npm ci 审计 0 vulnerabilities |
| CI-RUN：外部完整工作流 | BLOCKED_EXTERNAL | 定义及 YAML 检查通过，未推送或触发 GitHub Actions |
| NET5-RUN：旧消费者执行 | BLOCKED_EXTERNAL | 五目标已编译，本机缺 .NET 5 运行时；CI 独立安装并执行 |
| 默认单实例会话/限流 | ACCEPTED_LIMITATION | 会话可替换 ITicketStore 并共享 Data Protection；限流按实例/IP，多实例统一策略由宿主网关负责 |
| 缓存恢复成本与动态文档 | ACCEPTED_LIMITATION | 默认关闭；快照恢复有成本，不适用于每用户/租户动态文档；容量限制已完成快照，宿主控制并发生成请求 |
| Swashbuckle 10 / OpenAPI 2.x 迁移 | DEFERRED | 批准计划明确排除，保持 Swashbuckle 7.3.2 与 OpenAPI 1.x |

Blocked Approval: none。Verified Boundaries: none。只有可执行问题才触发 Fix；环境缺失不触发重复测试或下一轮修复。

## 阶段影响分析

| 阶段 | 影响范围 | 验证 |
| --- | --- | --- |
| 授权与登录 | 独立 Cookie、会话存储、认证方案隔离、登录资源、路由、POST 防伪 | HTTP/会话/宿主认证回归及浏览器 |
| 依赖与 .NET 10 | SDK、五目标、ApiExplorer 适配、jQuery、安全覆盖 | 五目标构建、真实审计、包消费者 |
| 文档与前端 | 枚举、上传、URL、参数/响应头、返回类型、授权存储插件 | 过滤器 15 项/框架，Node 9 项，浏览器两模式 |
| 缓存与配置 | DI 生命周期、同步/异步 Provider、OpenAPI 3 快照、生成顺序 | 同键并发、失败重试、请求/应用隔离、Swagger 2/扩展字段 |
| 本轮补修 | 路由约束、配置诊断、登录限流/日志、缓存管理、旧 UI 适配 | 风险 HIGH；先定向回归，再现代全回归、五目标打包/消费者和浏览器 |

新增公共契约：SwaggerAuthorizationOptions 的限流配置、SwaggerCachingOptions、AddSwaggerCaching 配置重载、ISwaggerDocumentCache。已有主要入口与发布版本保持不变。缓存热路径变化触发一次固定性能探针；未运行无关大规模资源矩阵。

## 最终验收矩阵

以下路径均相对于仓库根目录；artifacts 被 Git 忽略。

| 范围 | 本地结果 | 证据 |
| --- | --- | --- |
| 核心库五目标 Release 构建/打包 | PASS，0 errors | netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 |
| .NET 6 xUnit/HTTP | 60/60 PASS | artifacts/tests/round2/net6.trx |
| .NET 10 xUnit/HTTP | 61/61 PASS | artifacts/tests/round2/net10.trx |
| JavaScript | 9/9 PASS | node --test tests/javascript/authorization-storage.test.cjs |
| 浏览器 Session / Local | 两模式 PASS | artifacts/browser/result-Session.json、result-Local.json |
| 核心库依赖审计 | High/Critical=0 | artifacts/audit-library-round2.json |
| .NET 10 示例依赖审计 | High/Critical=0 | artifacts/audit-sample-round2.json |
| 浏览器依赖 | npm ci 成功，0 vulnerabilities | tests/browser/package-lock.json |
| NuGet 包内容 | 五目标 DLL/XML + README PASS | artifacts/packages/Bing.Extensions.Swashbuckle.1.5.4.nupkg；eng/verify-package.py |
| 实际包消费者编译 | 五目标 PASS | artifacts/tests/round2/consumer-build.log |
| 实际包 HTTP 消费者 | 3.1.32 / 6.0.36 / 10.0.11 PASS | artifacts/tests/round2/consumer-netcoreapp3.1.log、consumer-net6.0.log、consumer-net10.0.log |
| netstandard2.0 消费者 | 编译 PASS，独立运行不适用 | 库目标 |
| net5.0 消费者 | 编译 PASS；执行 BLOCKED_EXTERNAL | dotnet --list-runtimes 无 5.0；CI 单列 |
| GitHub Actions | 定义/YAML 结构检查 PASS；执行 BLOCKED_EXTERNAL | .github/workflows/verify.yml |

包消费者使用独立 artifacts/consumer-packages-round2 和 source mapping，固定读取本地产物。实际 HTTP 验证覆盖默认模板、/docs 登录、防伪拒绝、成功登录、stock index.js/bundle/css/oauth2 资源、v1/v2 文档分组隔离、可选文件与必填 note、POST 退出、旧 Cookie 返回 401。

仍有既有 EnumValues 过时警告、旧目标 EOL 和测试夹具兼容 API 的过时警告；没有通过忽略 NuGet 漏洞警告满足审计。

## 浏览器 QA

Browser plugin not available；按 frontend-testing-debugging 技能使用 Playwright 1.62.1 + Microsoft Edge headless。现有临时脚本已迁入 tests/browser，运行器自动选端口、启动与停止样例；CI 使用 Chromium。

- Session/Local 各一次：错误凭据 401 表单可重试、用户名保留/密码清空；登录成功；Bearer/Header + API Key/Query；Try it out 回显；异步 requestInterceptor/onComplete；刷新恢复；清除授权存储；可选空上传；POST 退出及旧 Cookie 重放 401。
- 视口 1365×900、390×844；截图查看确认错误提示与上传界面；翻译脚本在 /docs 下正常显示。
- 每个流程只允许错误登录 URL 的预期 401 console error；其余 errors/warnings=0，pageerror=0。
- 截图和结果：artifacts/browser/swagger-login-error-Session.png、swagger-try-it-out-Session.png、swagger-mobile-Local.png 等；进程结束后样例已停止。
- 本机 Edge 通过不能替代外部 Chromium/其他浏览器结果。

## 性能探针

环境 Windows / .NET 10.0.11；真实 SwaggerGenerator、50 路径、预热 3 次、正式 40 次。本轮缓存热路径修改后重新执行一次：artifacts/tests/round2/cache-probe.trx。

| 路径 | 40 次累计耗时 | 线程累计分配 |
| --- | ---: | ---: |
| 直接生成 | 18.65 ms | 16,091,520 bytes |
| 缓存快照恢复 | 52.89 ms | 29,836,696 bytes |

小文档样本恢复较慢，缓存用于避免重复生成/过滤器开销并保持请求隔离，不承诺加速。GC.GetAllocatedBytesForCurrentThread 为线程累计分配，不是 RSS/峰值；不据此启动额外容量矩阵。

## 调整、审查与停止条件

- Readers 计划 1.6.22 改为 1.6.30：真实审计报告 High 风险 GHSA-7pxr-59rr-hqj2，修复后配套 OpenAPI 仍为 1.x。
- Review 1：核对补修代码和实际消费者，发现外部参数引用比较遗漏资源路径、同值扩展的比较、根 UI 文档发现路由，以及旧 UI 构造函数兼容问题；已实施定向修复并保留回归。
- Review 2：核对上述修复、登录限流并发/到期、缓存清理与并发、配置诊断、浏览器/消费者/CI、公开说明；本地 OPEN_ACTIONABLE=0，停止自动循环。No-Progress Check: CHANGED。
- 最后代码回归之后仅更新文档与打包 README，复用现代测试、Node、浏览器和性能证据；消费者读取的是相同库程序集。环境项单独记录，不以重复本地测试替代。
- 未暂存、提交、推送或发布 NuGet；项目发布版本保持 1.5.4。
