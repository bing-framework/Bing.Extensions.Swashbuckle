# 第九阶段整体功能收尾验收

2026-12-27，Windows，.NET SDK 10.0.400，`feat/update-version`，HEAD `35da841` 加本地改动。

**本地验收完成 5/5，发布条件尚未满足。** [功能设计](feature-expansion-proposal.md)的 13 个功能域都有实现。本次在下列范围内未发现需要继续修复的产品缺口。发现并修正两处测试问题，补充一项升级说明。未改变运行时代码、依赖、包版本或历史基线。

## 验收 TODO

- [x] 09.1 对照 F01–F13，记录实现、验证方式和适用边界。
- [x] 09.2 从五个包的 net10.0 XML 文档抽查 21 个公开入口，对照配置、示例、接入与升级说明。
- [x] 09.3 完成 Release 构建、全解决方案测试、补充浏览器与旧框架测试，以及文档、SDK、MSBuild 和双实例回归。
- [x] 09.4 重新打包，校验内容与符号，使用隔离的包源和独立消费项目验证接入。
- [x] 09.5 复核失败用例，区分本地通过、待决策和待环境验证事项。

## 功能对照

| 设计项 | 本次核对内容 | 证据和边界 |
| --- | --- | --- |
| F01 安全元数据 | 授权策略、作用域、匿名覆盖、手工声明和 Swagger 2 输出 | 核心授权测试及 HTTP 与导出对照。宿主负责执行授权 |
| F02 示例 | 请求与响应、多个命名示例、Provider 和操作覆盖 | Examples 测试、Swagger UI 和 Knife4j 调试。Swagger 2 保留单示例 |
| F03 枚举 | 名称、描述、别名、精确值及导出 | EnumMetadata 测试与生成的 C# 枚举消费者。业务线路上的数值格式仍由接口所有者决定 |
| F04 Minimal API | MVC 混用、分组、版本、弃用、上传与响应模型 | MinimalApi 测试、MVC 样例和浏览器真实上传。Minimal API 以 net6.0 和 net10.0 为范围 |
| F05 授权持久化 | 多方案授权、文档切换、退出、Session 与 Local | [Swagger UI 浏览器流程](../tests/browser/flow.cjs)两种模式均通过，插件限定 Swagger UI |
| F06 XML 与注解 | 跨程序集继承、可空泛型、接口分派、XPath 与命名空间 | 核心 Xml 系列测试及离线导出。元数据不可读时仍保守处理 |
| F07 验证规则 | FluentValidation 11 与 12、规则投影、请求隔离、DI 与缓存 | 适配器测试及独立包消费者，FV12 仅验 net10.0 |
| F08 文档导出 | JSON、YAML、Markdown、HTML、PDF 与 DOCX | 六份离线页面通过浏览器检查，打印测试覆盖真实 PDF 和 OOXML 结构，本次未重做原生 Word 视觉评审 |
| F09 契约检查 | lint、正反差异样本、线上与离线一致性 | 两种格式各六份通过 lint。未提供已批准基线，不作历史兼容结论 |
| F10 客户端 | C#、TypeScript、3.1、继承与多态、上传、错误、失败定位和 MSBuild | 编译、Kestrel 回环与仓库外接入。支持范围见 [SDK 指南](sdk-generation.md) |
| F11 替代 UI | Scalar 四目标、Knife4j net10.0、PathBase、登录、调试、退出及 CSP | 真实 Chromium，含 Knife4j 3.1 模型与命名示例。具体限制见 [Scalar](scalar.md) 和 [Knife4j](knife4j.md) |
| F12 共享会话 | 宿主策略、共享票据和跨实例退出 | 本地 Redis 单机与两个 Kestrel 进程。A 登录后 B 文档返回 200，B 退出后两端均返回 401 |
| F13 微服务聚合 | 服务目录、发现、文档合并、命名空间与租户隔离 | net10.0 聚合测试及独立消费端。目标 Consul、Ocelot 部署另验 |

## 测试与交付证据

本地日志和结果存放在 `artifacts/phase09/`，不随源码分发。`acceptance.json` 汇总 TRX、包目标框架、抽查入口、操作数和 SDK HTTP 计数。初始与最终源码清单仅下述两个测试文件不同。最终 `scope-final.sha256` 覆盖 695 个源码、样例、测试与构建文件，清单自身 SHA-256 为 `F8A651BD9F4CE34D759150F4E2E4DC4D920E6C4CFB08EBAE0F743247EEC65E18`，不含说明文档。

| 验证 | 本地结果 | 日志 |
| --- | --- | --- |
| Release 解决方案 | 构建 0 错误，12 条警告涉及旧目标框架和默认 API 版本配置。首轮 2,038 通过、5 跳过、0 失败 | `solution.log` |
| 分项目首轮通过数 | 核心 net6/10 各 785、788，聚合 203，FV11 各 63、64，FV12 64，Scalar 各 27，Knife4j 17 | `trx/` |
| UI 补测 | 按程序集路径和方法名核对，5 个跳过项启用本地资源后展开为 13 个参数化用例，全部通过。另有 Scalar 3.1 和 5.0 各 30 项通过 | `browser-trx/`、`legacy-trx/` |
| 示例与会话 | MVC 7，JavaScript 39，Swagger UI 两种存储模式，Redis 集成 7 及双实例浏览器流程均通过 | `mvc.log`、`js.log`、`browser-green.log`、`redis.log` |
| 导出与契约 | 导出与 HTTP 对照 16，契约与差异样本 20，打印 14，离线浏览器 6 份均通过。OpenAPI 3 与 Swagger 2 各含 14 个操作，两个 NoGroup 空组只验证空文档行为 | `export.log`、`contracts.log`、`print.log` |
| 客户端与构建 | SDK 24，MSBuild 9，原生契约、离线与 HTTP 分别 3、2、7。示例客户端 HTTP 在 C# net6/10 各 14，TypeScript 18，合计 46。生成枚举名称和值一致 | `sdk.log`、`native.log`、`enum.log` |
| 包与消费 | 打包测试 8 项，5 个主包和 5 个符号包。核对 ID、版本、README、许可、图标、16 组 DLL/XML/PDB 及十个文件哈希 | `packtests-green.log`、`pack.log`、`packages.sha256` |

独立消费使用 `feed/` 中的 `1.6.0-rc.1` 本地验证包。首次重定向中间目录使旧 obj 文件进入编译，改用仅含项目与源文件的新副本后通过。核心与适配器缓存包哈希与本地包一致。两个项目均编译 netstandard2.0，分别在 .NET Core 3.1、.NET 5、6、10 上运行，另验 FV12 net10.0，共 9 次运行。可选模块在 net6.0、net10.0 分别通过 5、13 项检查，其中 HTTP 4、10 项。详见 `isolated.log` 和 `optional.log`。本地包不替代正式发布清单。

## 发现与修正

1. [SDK 冷启动测试](../tests/packaging/test_sdk_bootstrap.py)的临时目录漏掉转换脚本，运行在到达工具安装步骤前失败。补齐脚本后恢复原有断言，8 项打包测试全部通过。
2. [Swagger UI 流程](../tests/browser/flow.cjs)只匹配普通路径样式，无法定位已弃用的 v1 上传接口。改用路由定位，另行断言弃用样式，再执行上传。Session 和 Local 均通过。
3. [升级指南](upgrade-guide.md#重新生成客户端后的错误处理)补充 TypeScript 的破坏性变化。重新生成后应捕获 `ApiException` 并检查 `error.result`，不能继续直接捕获业务 DTO。

## 剩余事项

按[功能状态](feature-status.md#尚未完成--外部-todo)的五项发布跟踪口径，当前工作区尚未关闭下列五项。历史提交的 CI 结果仅供追溯。

- [ ] **E01** 先核对候选文件。工作区包含未跟踪的 MSBuild targets、SDK 脚本与模板、运行时代码、样例和测试。仅提交已跟踪文件会导致干净检出缺件。候选确定后运行远程 CI，检查 `client-sdk-results` 和 `native-openapi-results`。
- [ ] **A01** 保持基线未批准。两份 lint 汇总的历史比较均为 `NOT_RUN_NO_BASELINE`。待业务方提供已批准契约后再比较。
- [ ] **E03** 在目标 IdP、反向代理、共享密钥与 Redis 集群上验证登录、过期、退出和故障切换。
- [ ] **D03-PROD** 使用真实业务文档与目标负载评估延迟、内存和容量。本轮没有执行生产性能测试。
- [ ] **D04-ADOPT** 由业务方决定哪些字段或版本使用字符串数值协议。保持当前接口格式。

其他按需验证项为真实 Consul 与 Ocelot 转发、Safari 真机。未执行新一轮依赖审计、历史二进制 API 差异比较、打标签或发布。
