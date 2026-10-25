# 第一批执行状态

日期：2026-10-25。Task：batch-a-20261025。基础提交：`ca4014eef9170b41c96f50a095b4afc85c7a56af`，交付为当前未提交工作区；此前修改均保留。

复查更新：后续发现的 4 项问题均已修复，最新证据见 [batch-a-followup-fixes.md](batch-a-followup-fixes.md)。当前回归为 net6 109/109、net10 111/111、Node 20/20；浏览器已扩展至全部 6 个示例文档入口及 OAuth2 存储。下文原始阶段计数与包标识作为历史记录保留，旧包不包含本轮补丁。

- Implementation：**5/5，PASS**。
- Local Release Gates：**8/8，PASS**；包含外部环境的完整清单为 **8/10**。
- OPEN_ACTIONABLE：**0**。Next Action：**STOP**。
- Goal Status：**STOPPED_BLOCKED**（本地开发完成，外部 CI 与 .NET 5 运行环境待验证）。
- 未提交、推送、发布 NuGet 或修改项目发布版本号；本地包仍为 1.5.4。

## 影响分析与范围

ChangedProjects：核心库、net6/net10 xUnit、JavaScript、浏览器、示例、包消费者、枚举 SDK 消费者和 CI。
ChangedPublicContracts：SwaggerSecurityOptions、SwaggerEnumMetadataOptions、ISwaggerExamplesProvider<T>、SwaggerExample<T>、请求/响应特性、SwaggerTokenStorageOptions、WithSwaggerApiGroup。
ChangedRuntimePaths：授权文档生成、枚举投影、示例 DI 作用域、Token 文档切换、缓存恢复、Endpoint ApiExplorer。
ChangedTFMs：保留五个目标。ChangedBuildPackaging：XML 文档输出按目标隔离，新增固定 NSwag 冒烟与 net6 示例构建。
ChangedBenchmarkHarness：无。RiskLevel：HIGH；已先模块 L1，再阶段 L2/L3 和最终构建/打包。

## 功能验收

| 项目 | 状态 | 实现与证据 |
| --- | --- | --- |
| F01 授权文档 | CLOSED | 默认/宿主方案映射、Policy scopes、AND/OR、匿名覆盖、手工声明和 401/403 保留、定位诊断；SecurityMetadataTests 8 项，混合应用真实授权 HTTP |
| F03 枚举元数据 | CLOSED | 所有整数类型、负值、别名首声明、Flags、nullable/字符串契约、可改扩展名、独立 AddSwaggerGen；EnumMetadataTests 15 项，UInt64 最终 JSON/YAML/Swagger 2/缓存精度 |
| F02 多示例 | CLOSED | 请求/响应、201 状态和 XML 媒体、手工/操作/类型优先级、一次生成一次作用域及释放、冲突/无效 Provider 诊断、宿主 JSON 设置；ExamplesTests 15 项 |
| F05 多方案 Token | CLOSED | v3 键按 UI/文档/方案隔离、显式共享、单方案退出、签名变化拒绝、旧记录不恢复、异步完成竞态；Node 14 项及两模式浏览器 |
| F04 Minimal API | CLOSED | 幂等 Explorer 注册、分组、混合 Controller、真实授权和上传；net10 版本路由、TypedResults 联合响应；两个可运行示例 |
| 缓存整合 | CLOSED | 大整数、示例、扩展往返；Swagger 2 降级不污染缓存的 V3 多示例；沿用同步/异步、并发、失败重试及应用隔离回归 |

公共入口及升级行为见 README、upgrade-guide.md。Swagger 2 请求示例同时落在独立 Schema 上；引用用 allOf 保留，以兼容旧写入器，同时避免修改共享定义。未明确媒体类型的 Provider 跳过不兼容媒体，显式配置不匹配仍报错。

## 最终验证证据

原始输出位于本地忽略目录 `artifacts/`；前次修复的 `repair-status.md` 不变。下表只指向本批有效结果，不使用失败记录作为最终证据。

| 本地门禁 | 结果 | 原始证据/命令 |
| --- | --- | --- |
| 五目标构建与示例 | PASS | Release build/pack 覆盖 netstandard2.0、3.1、5、6、10；Api_v10 与 MinimalApi_v6 构建成功 |
| xUnit 完整回归 | PASS | net6 **102/102**、net10 **104/104**；`artifacts/batch-a/batch-a-final-net6.trx`、`batch-a-final-net10.trx` |
| Node | PASS | **14/14**，`node --test tests/javascript/*.test.cjs`；源代码范围不变，复用已通过结果 |
| 浏览器 | PASS | Edge/Playwright 1.62.1，Session/Local；`artifacts/browser/result-Session.json`、`result-Local.json` |
| 枚举 SDK 冒烟 | PASS | NSwag.ConsoleCore **14.7.1** 生成并编译执行 C#；`eng/verify-enum-sdk.ps1`，`artifacts/enum-sdk/openapi.json`、`Models.cs`，输出 ENUM_SDK_PASS |
| 固定缓存探针 | PASS | 50 路径 × 40 次，单次执行；`artifacts/batch-a/batch-a-probe.trx` |
| 打包与消费者 | PASS | 五 TFM DLL/XML、README；真实包五目标编译；3.1.32、6.0.36、10.0.11 HTTP 运行；`artifacts/batch-a/consumer-*.log` |
| 依赖审计 | PASS | 库、net6/net10 新示例 High/Critical=0；`artifacts/batch-a/audit-library.json`、`audit-sample6.json`、`audit-sample10.json` |

包的最终标识和验证来源写入 `artifacts/batch-a/package-manifest.json`。最后仅 README 更新后重新打包，程序集与已验证消费者所用代码相同。SDK、浏览器与缓存探针的相关源代码未再改变，按范围复用证据；没有为文档或 Swagger 2 单示例补丁重复无关探针。

性能样本：.NET 10.0.11，直接生成 17.69 ms / 16,091,952 字节，快照恢复 58.57 ms / 30,229,088 字节。字节为 40 次迭代的线程累计分配，不是 RSS/峰值。该小样本缓存恢复更慢，缓存仍默认关闭；未更改阈值、未运行大规模资源矩阵。

## 浏览器 QA

Browser plugin not available；按 frontend-testing-debugging 技能使用仓库 Playwright 和本机 Edge。地址由脚本分配 localhost 端口，完整地址记录在结果 JSON；视口为 1365×900、390×844。

| 检查 | 结果 |
| --- | --- |
| 页面身份与内容 | 标题为 .NET 10 Swagger 示例，接口可见，无空白页 |
| 运行时错误 | 无覆盖层，控制台 0 非预期错误/警告；错误登录的 401 单独计数 |
| 登录与退出 | 错误表单可重试、正确登录进入 UI、POST 退出、旧 Cookie 重放返回 401 |
| 授权与切换 | Bearer + QueryKey 正确发送；刷新恢复；切到 v2 清空、切回 v1 恢复；只退出一个方案保留另一个 |
| 示例与请求 | 选择 disabled，实际 POST 返回 name=停用商品、state=-1；异步请求拦截器 Header 保留 |
| 资源与布局 | 翻译和上传字段正常；桌面/移动截图已检查 |

截图：`artifacts/browser/swagger-examples-Session.png`、`swagger-mobile-Session.png`，Local 模式有对应文件。

## Review → Fix → Review

1. 第一轮整合：修复默认 JSON Provider 遇到 MVC text/plain 时中断文档；修复过滤器读取缺失 ActionDescriptor；修复并行多目标写同一 XML 文件导致 pack 冲突。定向与扩大验证通过。
2. 第二轮复核：最终 Swagger 2 文档的请求 body 丢失示例，修复独立 Schema 单示例及引用保留；补最终 JSON 断言，net6/net10 完整回归通过。
3. 第三轮确认：核对功能契约、包消费者与范围内证据，OPEN_ACTIONABLE=0；不再进入修复。

子代理完成枚举与多示例模块/测试，主代理整合共享注册、精度恢复、认证、Token、端点生命周期、示例和最终验证；F01/F05 独立只读复核未发现新的可执行缺陷。

Completed：五项实现、回归、示例、升级说明、CI 配置、8 项本地门禁。
Open Actionable：无。
Blocked Approval：无。
Blocked External：GitHub Actions 未推送/执行；本机没有 .NET 5 runtime，消费者编译已过。
Not Applicable：新 API 不伪造历史同构 baseline；无大规模资源门禁。
Accepted Limitations：net6 基础 Minimal API 使用显式响应/表单元数据；Swagger 2 仅单示例。浏览器实测为 Bearer/API Key，未把 OAuth2/OIDC 外部登录链路列为已验证能力。
Verified Boundaries：无新增容量边界。
Deferred：替代 UI、FluentValidation、离线导出、完整 SDK 工具链、网关聚合等其他批次。
No-Progress Check：CHANGED，已达到停止条件。
Next Action：STOP。IMPLEMENTATION_STATUS：PASS。TEST_STATUS：PASS。PERFORMANCE_EVIDENCE_STATUS：PASS。RESOURCE_EVIDENCE_STATUS：NOT_APPLICABLE。EXTERNAL_GATE_STATUS：BLOCKED_EXTERNAL。RELEASE_STATUS：本地交付 PASS，外部门禁待验证。
