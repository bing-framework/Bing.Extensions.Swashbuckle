# 版本变更记录

## 1.6.1（候选，尚未发布）

- Swagger UI 在 CSP 模式下加载预设脚本失败时重试一次，持续失败时显示提示。
- 修复默认及自定义 Swagger UI 首页的手机缩放，改善登录页的键盘焦点与对比度。
- Scalar 在窄屏分行显示调试地址。Knife4j 调整折叠导航、搜索框和首页标签，提示横向浏览宽表格。
- 独立 NuGet 消费测试加入移动端视觉回归。详见[发布说明](docs/release-notes-1.6.1.md)。

## 1.6.0（已打标签，未发布 NuGet）

对照版本为 Git 标签 `v1.5.4`（`5885940`）。[发布说明](docs/release-notes-1.6.0.md)列出安装方式、升级决策和验收范围。

- 核心包嵌入的 jQuery 从 3.3.1 升至 3.7.1，已超出 [CVE-2019-11358](https://github.com/advisories/GHSA-6c3j-c64m-qhgq) 的受影响版本范围。旧文件名继续返回新版脚本。使用代理缓存或自托管脚本的项目请按[升级清单](docs/upgrade-guide.md#从-154-升级的检查清单)核对实际响应。
- .NET 8、9、10 可选用 FluentValidation 11 或 12。默认验证器查找会跳过带键注册。
- Knife4j、Scalar 与 Aggregation 新增 net8.0、net9.0 程序集。三个 UI 可共用本地文档及聚合分组，沿用现有授权和 CSP 配置。
- `DotNetCore.SourceLink.Environment` 仅供库自身构建使用，消费项目不再自动引入该包及其构建设置。
- `UseCdn()` 在运行时选择默认前端版本，显式版本保持优先。旧调用方需重新编译一次。
- 核心包新增 .NET 8、9 专用资产，Swagger UI 在 .NET 8/9 和 .NET 10 上分别使用 5.33.3 和 5.34.1。支持新版独立 OAuth 回调脚本。多目标项目请核对[依赖矩阵](docs/upgrade-guide.md#swagger-ui-组件版本)。

### 升级时需要处理

| 适用场景 | 行为变化 | 迁移动作 |
| --- | --- | --- |
| 直接引用 Swashbuckle 或 OpenAPI | Swashbuckle.AspNetCore 从 6.4.0 升至 7.3.2 或 8.1.4，.NET 8/9/10 宿主可显式选用 9.0.6。Readers 使用 1.6.30 | 核对显式版本约束，重新编译自定义过滤器，比较生成文档 |
| 独立文档登录 | 旧 Cookie 与账号的 `Token` 属性不再作为登录凭据。登录和退出 POST 校验防伪令牌，GET 退出只显示确认页 | 通知用户重新登录，更新自动化登录、退出流程 |
| Swagger UI 保存业务凭据 | v3 存储按文档隔离，不恢复旧键。OAuth 仅保留允许的授权字段 | 重新输入 API Token。确需跨文档共享时显式设置 `ShareBetweenDocuments` |
| 多认证方案 | `ShowAuthorizeInfo()` 仅在唯一方案时自动选取。歧义或缺失的映射可能使文档生成失败 | 显式配置默认方案、方案映射或选择器，用 `MapPolicyScopes` 声明作用域 |
| 在中间件阶段修改生成配置 | 已解析生成器后再修改相关配置可能抛出异常 | 将生成选项及 `EnableCached` 移至 `AddSwaggerEx`，UI 和管道选项留在 `UseSwaggerEx` |

### 新增

- Swagger UI、Knife4j 和 Scalar 支持统一注册、切换时保留分组、默认文档和本地聚合入口。Scalar 可配置主题、搜索及调试按钮。
- 新增[两个可选 UI 资源包](docs/ui-assets.md)，保留原有路径注册方式。候选清单覆盖七个主包和五个符号包，支持 `-VerifyOnly` 离线复核。

- 核心新增 net10.0，保留四个既有目标。支持 MVC 与 Minimal API 混合分组、版本路由和上传。可按操作版本标记弃用、后继版本，并在 net10.0 读取退役日期和迁移链接。详见 [API 生命周期](docs/document-delivery.md#api-生命周期与迁移)。
- 扩展请求与响应示例、枚举机器元数据、跨程序集 XML 注释及继承解析。支持按需启用 [FluentValidation 规则投影](docs/fluentvalidation.md)。
- 新增 [Scalar](docs/scalar.md)、[Knife4j](docs/knife4j.md)、[宿主授权与共享会话](docs/enterprise-authorization.md)及 [CSP 配置](docs/content-security-policy.md)。
- 新增独立[聚合包](docs/aggregation.md)，支持可信服务目录、命名空间合并和租户文档隔离。
- 支持异步文档准备、快照发布、缓存失效与刷新。提供 JSON、YAML、Markdown、离线 HTML 导出，以及独立的 [PDF 和 DOCX 工具](docs/print-export.md)。
- 仓库提供 [MSBuild 集成](docs/msbuild.md)、契约检查、[C# 与 TypeScript SDK 生成](docs/sdk-generation.md)及[原生 OpenAPI 3.1 示例](docs/native-openapi31.md)。支持约定范围内的继承、多态请求、数组、分页、嵌套响应和错误模型。

### 修正

- 修正 Swagger 2 在线认证声明、上传路径参数、PATCH 文件字段和不同版本间的弃用标记。补齐在线输出与离线导出的对照测试。
- 改进大整数枚举在文档生成、缓存恢复及导出时的精度。客户端的数值表示仍需按目标语言核对。
- 修正 PowerShell 切换工作目录后导出与 SDK 生成使用错误目录的问题。相对路径按调用脚本时的 PowerShell 目录解析。

### 候选期间的工具链迁移

已使用早期候选脚本生成 TypeScript 客户端的项目，重新生成后要捕获 `ApiException`，从 `error.result` 读取业务对象。这项变化仅影响重新生成的客户端。详见[升级指南](docs/upgrade-guide.md#重新生成客户端后的错误处理)。

## 1.5.4

本次升级对照起点。该标签包含核心包的 netstandard2.0、netcoreapp3.1、net5.0、net6.0 四个目标。历史源码标签不代表已批准的业务 OpenAPI 契约。
