# 第二批功能执行状态

日期：2026-10-25。计划：[batch-b-plan.md](batch-b-plan.md)。接入说明：[document-delivery.md](document-delivery.md)。前次修复与第一批证据保留原文件，本记录只描述第二批。

## 当前结论

| 项目 | 状态 |
| --- | --- |
| Implementation | **3/3，PASS**：F06、F08、F09 |
| Tests | PASS：net6 **136/136**，net10 **138/138** |
| 本地门禁 | **4/4**：定向、完整回归与构建、交付链集成、打包消费 |
| Release Gates | **4/5**，外部 CI 和 .NET 5 运行证据待外部环境 |
| OPEN_ACTIONABLE | **0** |
| Goal | **STOPPED_BLOCKED**（实现完成，外部门禁不触发继续修复） |

五个 TFM、核心包版本 1.5.4、Swashbuckle 7.3.2、OpenAPI/Readers 1.6.30 保持不变。没有提交、推送或发布。

## 实现与审阅

| 编号 | 交付 | 状态 |
| --- | --- | --- |
| F06 | `IncludeXmlCommentsFromAssemblies`，应用/契约程序集 XML 聚合，cref、基类、接口、闭合泛型 inheritdoc；本地优先及错误定位 | CLOSED |
| F08 | `ExportSwaggerAsync`，多分组版本 JSON/YAML/Markdown/独立 HTML；同步/异步 Provider、作用域释放、精度、示例及副本隔离；示例无网络监听导出模式 | CLOSED |
| F09 | 锁定 Spectral 6.17.0 / oasdiff 1.34.1，规则、正反样本、比较脚本、报告、CI job；不自动建立批准基线 | CLOSED |
| B-R1 | XML 不同响应码被合并丢失、无反射信息时参数顺序猜测不正确；按 code/name 修复并回归 | CLOSED |
| B-R2 | Swagger 2 无法直接表达 HTTP Bearer；导出映射 Authorization header API Key，Basic 大小写统一；不兼容方案明确拒绝 | CLOSED |
| B-R3 | 异步专用 scoped Provider 被同步释放；ExportScope 等待 DisposeAsync，旧 DI 仍同步释放 | CLOSED |

审阅两轮：第一轮识别并修复上述边界；第二轮只复核修复与相关契约，未发现新的可执行问题。停止自动 Review/Fix，不扩大到其他批次。

## 最终验证证据

基线提交：`ca4014eef9170b41c96f50a095b4afc85c7a56af`，交付为未提交工作区。最终包和证据标识见 `artifacts/batch-b/candidate.json`，包副本位于 `artifacts/batch-b/packages/`。

| 检查 | 结果 / 证据 |
| --- | --- |
| L0 核心五目标 Release 构建 | PASS，0 error；现有旧目标/兼容性 warning 保留 |
| L1 XML 回归 | 12/12，含继承、参数改名、响应码、循环/缺失、不支持语法、泛型 |
| L1 Export 回归 | 15/15，含精确 UInt64、四格式、Swagger 2 安全/示例转换、同步/异步与异步释放、路径、生成失败、取消 |
| L2 net6 完整回归（排除 PerformanceProbe） | 136/136：`artifacts/batch-b/tests/batch-b-final-net6.trx` |
| L2 net10 完整回归（排除 PerformanceProbe） | 138/138：`artifacts/batch-b/tests/batch-b-final-net10.trx` |
| 契约固定样本 | 7/7：仅文档修改通过；接口删除、必填增加、枚举收窄、无效安全/operationId、整份文档删除和工具错误均按预期处理 |
| 示例真实导出 | 六个分组版本各四格式；OpenAPI 3 与 Swagger 2 各 24 个文件，位于 `artifacts/batch-b/openapi/`、`artifacts/batch-b/swagger2/` |
| 编译后的跨程序集 XML 集成 | 2/2，导出中含接口 summary/remarks/response、外部 DTO 和属性说明 |
| OpenAPI 3 / Swagger 2 lint | 六份/六份全部 PASS，见 `contract-lint/summary.json`、`contract-swagger2/summary.json`；无业务批准基线时明确 `NOT_RUN_NO_BASELINE` |
| 离线浏览器 | Browser 插件未提供，复用现有 Edge/Playwright；file URL，offline=true，1365x900 / 390x844；六页非空、标题正确、目录和完整定义展开有效、无横向溢出、无控制台错误/警告、无网络资源请求；`offline-browser/result.json` 与截图 |
| 包内容 | 五目标程序集、XML、资源检查 PASS；本批新增 API 已包含 |
| 包消费者 | 五目标构建 PASS；3.1.32 / 6.0.36 / 10.0.11 运行 PASS，含新 XML/Export 接口与既有 HTTP 流程；`consumer-*.log` |
| 工具依赖 | npm 锁文件审计 0 漏洞；oasdiff 官方归档校验和与版本检查通过 |
| 示例依赖审计 | 新增 Contracts 项目后的示例依赖图 High/Critical=0，`artifacts/batch-b/audit-sample.json` |
| CI 静态检查 | workflow YAML 解析 PASS；实际 GitHub Actions 未运行 |
| 差异格式 | `git diff --check` PASS，保留工作区原有 CRLF 提示 |

中间的 130/132 次完整测试是新增 Swagger 2/异步释放回归之前的结果，最终以 **136/138** 的 `batch-b-final-*` 为准。最初 Swagger 2 lint 发现的问题已修复，当前 `contract-swagger2` 报告来自修复后的最终输出。

## 证据复用与边界

- **Completed**：F06/F08/F09、回归、示例、工具链、CI 配置与文档。
- **Open Actionable**：无。
- **Blocked Approval**：无需要暂停本批实现的审批。真实 API 的契约基线由维护者另行批准，工具不会代为生成。
- **Blocked External**：实际 GitHub Actions；本机缺 .NET 5 运行时，其消费者已完成编译。
- **Not Applicable**：新模块没有历史等价性能 before；没有修改缓存性能热点，不跑新 benchmark。
- **Accepted Limitations**：XML 不支持嵌套/path/select，缺目标严格报错；静态 HTML 只读；Provider 导出不运行 HTTP PreSerializeFilters；取消与 IO 不保证整个输出目录事务性；Swagger 2 对不支持的安全方案报错；契约检测不替代业务语义审查。
- **Verified Boundaries**：HTML 已实际在断网模式下运行，零网络资源依赖；旧 DI/.NET 3.1 消费者已运行。
- **Deferred**：F07、F10–F13、Word/PDF、动态身份文档、OpenAPI 3.1/对象模型迁移。

`REUSED_UNCHANGED_SCOPE`：第一批 Node Token 20 项测试、原认证/UI 专项浏览器行为、固定规模缓存性能探针、未变更的核心依赖审计。现代完整 xUnit 和包消费者 HTTP 流程本次已执行；这些结果不代替外部 CI。

No-Progress Check：CHANGED → CLOSED。Next Action：**STOP**。
