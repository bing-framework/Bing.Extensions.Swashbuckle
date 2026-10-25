# 第二批功能实施计划：注释与文档交付

日期：2026-10-25。承接能力检查后用户“继续实现功能”的授权，采用上一轮推荐顺序 F06 → F08 → F09。保留当前工作区及第一批历史证据；基线提交为 `ca4014eef9170b41c96f50a095b4afc85c7a56af`。

## 范围与交付

1. **F06 XML 注释聚合**：新增显式注册辅助，按调用方提供的程序集加载相邻 XML 或显式路径，合并后交给 Swashbuckle 原有 XML 过滤器。支持成员级 `inheritdoc` 的明确 cref、基类及接口解析；本地注释优先；循环、缺失目标和不支持的选择语法给出定位诊断。默认不扫描进程所有程序集，不改变未开启该功能的宿主。
2. **F08 离线交付**：增加基于 DI Swagger Provider 的导出入口，可批量选择文档，输出 OpenAPI 3 / Swagger 2 JSON、YAML，以及不依赖网络的只读 Markdown/HTML。保留大整数、扩展和多示例；Swagger 2 使用既有单示例降级。示例应用增加命令行导出模式和工程脚本，构建后无需启动 HTTP 监听即可交付全部分组版本。明确 Provider 导出不运行 HTTP PreSerializeFilters，可显式提供导出修改回调。
3. **F09 契约质量检查**：固定版本的本地 Spectral 与 oasdiff，规范规则、破坏性变更报告、固定正反样本回归、GitHub Actions 文档产物。基线由使用者明确提供；不自动把当前输出保存为批准基线。没有基线时明确仅完成 lint，不宣称完成兼容性比较。
4. **接入与证据**：README、升级指南、本批状态；定向回归、五目标构建、net6/net10 全套测试、包消费者、导出与离线浏览验证。CI 实际执行与缺失旧运行时独立记录。

## 边界

- 保留五目标、Swashbuckle 7.3.2、OpenAPI/Readers 1.6.30；不修改发布版本号，不提交、推送或发布。
- F07、F10–F13、Word/PDF、动态身份文档、OpenAPI 3.1 迁移不纳入本批。
- 离线页面用于阅读，不携带登录会话、Token 存储或 Try it out；API 示例内容由宿主负责选择可交付数据。
- XML 注释不是任意 MSBuild/Sandcastle 文档引擎；支持范围和诊断在接入文档中说明。

## 影响分析与验证

ChangedFiles：新 XML/Export 模块、测试、net10 示例、eng 工具、CI、文档。
ChangedProjects：核心库、回归测试、示例和包消费者。
ChangedPublicContracts：新增可选注释与导出入口；原入口不变。
ChangedRuntimePaths：显式开启的 XML 预处理、主动导出；现有认证/Token/缓存算法不变。
ChangedProviders：复用现有 Swagger Provider；不新增生成器。
ChangedTFMs：新增 API 在现有五目标编译。
ChangedBuildPackaging：核心 NuGet 依赖不变；契约检查工具独立固定版本。
ChangedBenchmarkHarness：无；性能证据复用。
RiskLevel：MEDIUM。

先定向测试，再在公共 API 收口后执行完整 net6/net10、五目标编译及包消费验证。离线 HTML 单独做浏览器验证；原登录/Token 浏览器证据复用。Review → Fix → Review 最多三轮，仅 OPEN_ACTIONABLE > 0 时继续。

## 初始状态

Implementation：0/3。OPEN_ACTIONABLE：F06、F08、F09。
Release Gates：0/5（定向回归、完整测试与构建、导出/契约/离线集成、打包消费、外部 CI）。
BLOCKED_EXTERNAL：GitHub Actions 执行、.NET 5 运行时。
NOT_APPLICABLE：新功能的历史性能对比。
DEFERRED：上述范围外功能。
