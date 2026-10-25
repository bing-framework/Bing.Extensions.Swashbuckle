# 第一批复查修复

Task：batch-a-followup-20261025。范围为复查确认的 4 项问题；保留原工作区修改，不提交、推送、发布或修改版本号。

## 计划与验收

| ID | 问题 | 验收条件 | 当前状态 |
| --- | --- | --- | --- |
| R1 | Minimalv1 因匿名上传响应 Schema 名称非法而返回 500 | 上传响应使用命名 DTO；实际示例全部文档 HTTP 200，Minimal v1/v2 路由和上传响应正确 | CLOSED |
| R2 | 路由约束导致多示例匹配失败 | 规范化路径与生成器一致；约束、可选及复合路由保留请求/响应示例 | CLOSED |
| R3 | OAuth2 没有持久化且恢复失败 | Session/Local 保存与恢复 OAuth2；文档隔离、单方案退出、原异步回调保持；真实 Swagger UI 动作及请求验证 | CLOSED |
| R4 | 无 CLR 类型响应触发空引用 | 未知类型跳过默认 Provider；响应声明保留，显式 Provider 仍可推导模型 | CLOSED |

顺序：补针对性回归 → 最小修复 → 定向验证 → 受影响回归和五目标构建 → 复核与记录。R2/R4 委派 luna_worker；主代理负责 R1/R3 和整合。

## 影响分析

- ChangedFiles/Projects：核心库 Examples/SwaggerExamplesDocumentFilter.cs、Resources/authorization-storage.js；net10 示例上传 DTO；xUnit、Node、浏览器测试及状态文档。
- ChangedPublicContracts/TFMs/Dependencies/BuildPackaging：无。
- ChangedRuntimePaths/Providers：文档示例与响应模型匹配、Swagger UI OAuth2 授权存储、示例 TypedResults 响应。
- AffectedDependents：五目标库消费者；net6/net10 文档生成；Session/Local UI。
- ChangedBenchmarkHarness/CacheAlgorithm：无，复用之前固定探针和未变依赖图的审计证据。
- RiskLevel：MEDIUM；原缺陷证据在 artifacts/review-batch-a 和上轮 OAuth2 临时探针。

## 执行状态

Round：1（补回归、修复、复核）。Implementation：4/4。当前 OPEN_ACTIONABLE：0。本轮本地门禁 5/5；继承的两项外部门禁仍待执行。Goal Status：STOPPED_BLOCKED。

| 验证 | 结果与证据 |
| --- | --- |
| L0 五目标构建与样例 | Release 五目标 build 成功；net10 样例成功；git diff --check 无差异错误（现有 CRLF 提示保留） |
| L1 多示例定向 | 新增 7 个用例，net6/net10 ExamplesTests 各 22/22；初始受约束路径和空响应类型均已先确认红测 |
| L1 Node 授权 | 20/20；含新增 OAuth2 两种存储、刷新/切换、迟到请求/弹窗、Swagger 2 flow 变化及异步插件返回值与异常 |
| L2 .NET 回归 | net6 109/109、net10 111/111；artifacts/batch-a-followup/followup-net6.trx、followup-net10.trx |
| L3 浏览器/HTTP | Session、Local 均 BROWSER_PASS；每种模式 6 个示例文档入口 HTTP 200，Minimal 上传成功，OAuth2 刷新恢复后 Try it out 发出 Bearer oauth-1；artifacts/batch-a-followup/browser/result-Session.json、result-Local.json |

Browser plugin not available；使用仓库 Playwright 1.62.1 与 Edge。最终地址为 http://127.0.0.1:50766（Session）、http://127.0.0.1:50822（Local）；视口 1365×900、390×844。主页面身份/非空/翻译/登录退出、OAuth 页面非空/原拦截器/刷新恢复/切换/单方案退出均通过；0 非预期控制台或页面错误。唯一预期错误为错误凭据登录的 401。OAuth2 通过真实 Swagger UI client credentials 动作请求本地模拟 token 服务；没有调用外部身份平台。

L4/L5：未执行。公共 API、依赖和缓存算法不变，沿用之前 SDK 冒烟、依赖审计及固定性能探针的未受影响范围证据；没有重复打包或把旧包标成已包含本轮补丁。五目标构建验证新实现的编译兼容性。现有 GitHub Actions 已调用更新的 Node 和浏览器入口，无需修改 CI。

复核：模板解析沿用 Swashbuckle 的 segment/part 语义，未知响应不会删除已有声明；OAuth2 恢复保留选中 flow，普通 Bearer/API Key 的 v3 签名兼容不变。Minimal 上传 JSON 字段仍为 fileName/note。首次浏览器全入口回归捕获原 500；修复 DTO 后通过。OAuth 测试夹具缺少 UTF-8 声明造成的脚本加载错误已修正，最终两个模式通过。没有新 OPEN_ACTIONABLE。

Completed：R1–R4、对应回归、升级说明及最终验证。
Open Actionable：无。
Blocked Approval：无。
Blocked External：GitHub Actions 未执行、缺少 .NET 5 runtime；保持独立，不重复本地测试替代。
Not Applicable：无 ABI/依赖变更，不重做完整 SDK 生成和性能矩阵。
Accepted Limitations：外部 OAuth 服务的交互登录未列为本轮验收；本地真实 UI 动作与模拟 token 响应覆盖持久化。
Verified Boundaries：无。
Deferred：其他批次功能。
No-Progress Check：CHANGED。
Next Action：STOP。IMPLEMENTATION_STATUS：PASS。TEST_STATUS：PASS。PERFORMANCE_EVIDENCE_STATUS：REUSED_UNCHANGED_SCOPE。RESOURCE_EVIDENCE_STATUS：NOT_APPLICABLE。EXTERNAL_GATE_STATUS：BLOCKED_EXTERNAL。RELEASE_STATUS：外部门禁待验证。
