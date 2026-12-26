# F10 SDK 生成执行状态

日期：2026-10-25。对应 [sdk-plan.md](sdk-plan.md)。基线提交 `ca4014eef9170b41c96f50a095b4afc85c7a56af`，沿用并保留前两批未提交工作区；未提交、推送、发布或更改项目版本。

## 完成情况

Implementation **3/3**；本地 Gate **4/4**；`OPEN_ACTIONABLE = 0`。两轮限定范围 Review 已结束，不因外部 CI 待运行继续扩展功能。

| 单元 | 交付 |
| --- | --- |
| 生成 | NSwag 14.7.1 配置、批量 PowerShell 入口、文档独立模块、操作 ID/命名冲突诊断、关键词转义、空文档跳过、失败清单和成功后旧代码清理 |
| 消费者 | net6/net10 C# 程序、锁定 TypeScript 5.9.3 的 Node 22 程序；全部请求通过生成的 ApiClient 发出 |
| 交付链 | 一键导出/生成/编译/调用脚本、GitHub Actions `client-sdk`、SDK 使用指南、README 与升级说明 |

示例新增 `SdkDemoController` 和分页/nullable/错误 DTO；Echo/Upload 使用具名响应 DTO，原有 JSON 字段保持一致。生成四份 C#、四份 TypeScript 客户端，共覆盖 14 个操作，两个空文档明确跳过。

## 本机证据

环境：Windows，.NET 10.0.11、.NET 6.0.36，Node 22.22.0，NSwag 14.7.1。C# 消费者不引用项目源码或核心 NuGet，只编译生成的客户端代码。

| 验证 | 结果 | 证据 |
| --- | --- | --- |
| 一键 `./eng/verify-sdk.ps1` | PASS | `artifacts/sdk-verification.log`；包含生成、npm ci/audit、编译、生成器回归及 HTTP |
| 生成器最终定向测试 | **5/5** | `tests/sdk/generation.test.cjs`；`artifacts/sdk/generation-tests` 中 fixture/生成日志。第 5 项数量包括末次新增 C# 关键字编译场景；此前一键日志为当时 4 项 |
| C# net6 真实调用 | **13/13** | `artifacts/sdk/http/csharp-net6.0.json` |
| C# net10 真实调用 | **13/13** | `artifacts/sdk/http/csharp-net10.0.json` |
| TypeScript 真实调用 | **17/17** | `artifacts/sdk/http/typescript.json` |
| 最终生成与 C# 双目标编译 | PASS，0 错误 | `artifacts/sdk-generation-final.log`；命名空间转义后重新生成/编译；net6 有预期框架过期提示 |
| 示例六文档规范检查 | PASS | `artifacts/sdk/contracts/summary.json`；未提供批准基线，compatibility 为 `NOT_RUN_NO_BASELINE` |
| 四格式导出/跨程序集 XML | **2/2** | `tests/contract/export.test.cjs`，输入 `artifacts/sdk/openapi` |
| npm 工具依赖审计 | **0 vulnerabilities** | `artifacts/sdk-verification.log` |
| CI YAML 语法与 job 存在 | PASS | Python `yaml.safe_load` |
| Swagger UI 回归 | Session / Local 均 PASS | `artifacts/sdk-browser.log`、`artifacts/sdk/browser/result-*.json` |

HTTP 验证覆盖：负数枚举/DTO 请求、分页与 nullable、结构化 404、C# 验证错误 400、未授权 401、双凭据缺一时 403、Bearer/Query Key/额外 Header、文件与 note、仅文件、仅 note、版本化 Controller/Minimal API 的调用。

UI 流程：登录 → 授权 → Try it out/多示例/上传 → 切换文档 → 刷新恢复 → 单方案退出 → POST 文档退出。Browser plugin not available，使用已有 Playwright/Edge；1365×900 与 390×844，页面/非空内容正常、无错误覆盖层，除预期错误登录 401 外没有控制台错误。截图在 `artifacts/sdk/browser/swagger-try-it-out-Session.png`、`swagger-mobile-Session.png`；未修改页面布局。

## 审查与处理记录

实施定向测试发现 NSwag 的可选 multipart 字段会被拒绝；检查固定版本源代码后，在 SDK 工具内覆盖模板，按参数/schema 属性的 required 校验。原 OpenAPI 文档和核心库不变。Fetch 运行时测试覆盖省略可选字段及必填字段缺失；双语言真实上传已通过。

第一轮独立 Review：

- **FIXED**：文档名为 C# 关键字时命名空间不可编译。改用标识符转义，增加 `class` 文档生成后的实际编译回归。
- **NOT_ACTIONABLE / 明确约定**：只选择部分文档也会整体替换生成目录。指南明确说明，独立输出目录可保留不同子集。
- **NOT_ACTIONABLE / 实现边界**：生成失败前保留旧代码，但最终目录替换不是文件系统事务。已说明 IO 替换错误和同目录并发写入不保证原子性，没有宣称全流程事务。

第二轮：上述修复与指南复核通过，无新增可执行问题；复用已通过测试，未启动第三轮。

## 复用证据及剩余边界

核心库源码、依赖图、目标框架、缓存路径和 NuGet 打包未受本批影响，复用 [第二批状态](batch-b-status.md) 的五目标构建、net6 **136/136**、net10 **138/138**、包消费者、审计及包检查。本批没有重复运行核心全套或缓存性能探针。

- **BLOCKED_EXTERNAL**：GitHub Actions 尚未执行；本地 YAML 解析不代替实际 CI。历史 .NET 5 运行时验证缺口继续保留，不属于本批 SDK net6/net10 消费者结果。
- **DOCUMENTED_LIMITATION** 记录当时的必填 multipart 参数签名与 TypeScript 数值精度限制。此后通用 SDK 已在 08.5 统一封装结构化错误，原来直接捕获 DTO 的代码请参考 [HTTP 错误响应](sdk-generation.md#http-错误响应)。
- **DEFERRED**：FluentValidation、替代 UI、企业 SSO/共享会话示例、网关聚合、其它 SDK 语言和 SDK 自动发包。不会在本批继续实施。

命令与使用方法见 [SDK 生成指南](sdk-generation.md)。
