# 修复与兼容性升级计划

基线：`ca4014eef9170b41c96f50a095b4afc85c7a56af`。用户已批准实现；保留 netstandard2.0、netcoreapp3.1、net5.0、net6.0，新增 net10.0。

## 阶段与验收

1. **授权与登录**：独立命名 Cookie Authentication，不改变宿主默认认证。应用内会话默认绝对有效期 8 小时、不续期，退出/重启失效，提供独立 ITicketStore 扩展。Cookie HttpOnly、SameSite=Lax、SecurePolicy=SameAsRequest。实际 UI/JSON/YAML 路由、空前缀、PathBase 均保护；UI 跳转、文档 401，相似业务路径放行。修复资源加载和登录跳转；异步页面输出；登录/退出 POST 防伪，GET 退出仅确认；资源参数 400/缺失 404。
2. **依赖与 .NET 10**：按 TFM 修复 Http 2.1.22、Newtonsoft.Json 13.0.3、Encodings.Web 4.7.2、Cryptography.Xml 4.7.1、Regex 4.3.1；jQuery 3.7.1（旧地址映射新版）；Swashbuckle 统一 7.3.2；net10 使用 Asp.Versioning.Mvc.ApiExplorer 10.2.1；SDK 10；新增示例；漏洞审计。
3. **文档与前端**：所有整数枚举含 ulong；并发枚举缓存；可选上传；路径合并/冲突诊断；参数去重/响应头冲突诊断；Task/ValueTask/ActionResult 解包；Session/Local 授权存储，不覆盖请求拦截器和 Authorization，不恢复历史 Session 的 localStorage 凭据。
4. **缓存与隔离**：去除进程全局可变配置，DI 应用级上下文；SwaggerGen/UI 独立初始化；独立扩展可只配 AddSwaggerGen。同步/异步缓存共用，键含文档、host、basePath、ApiExplorer版本；并发首次仅生成一次，失败可重试；OpenAPI 3 快照按次恢复独立文档（Readers 1.6.22）；扩展与 Swagger 2 输出验证；固定小规模性能探针。
5. **测试、CI、文档**：xUnit+HTTP（net6/net10），旧目标包消费者；Node 原生测试与浏览器检查；GitHub Actions 构建/测试/审计/打包/消费者；README 接入、认证、存储扩展、代理、分组版本、缓存、迁移说明。

## 公共契约

新增 SwaggerAuthorizationOptions、ISwaggerAuthorizationSessionStore : ITicketStore、WriteSwaggerPageAsync；保留旧接口与 Token 属性但旧 Token 不再鉴权。旧 Cookie 必须重新登录。退出改为 POST，Session 不持久化到 localStorage。不迁移 Swashbuckle 10/OpenAPI 2 对象模型。

## 执行规则

阶段内先影响分析、L0/L1，阶段结束扩大 L2/L3，最终五目标构建、测试、pack 与消费者。复用未变更证据。遵循 GOAL_RULES：只有 OPEN_ACTIONABLE 可触发修复，Review/Fix 最多三轮，外部 CI 单独记录。独立子任务由 luna_worker 完成，主代理集成与验证。不提交、推送、发布或更改项目发布版本。

授权需要应用隔离，因此阶段 4 的 DI 基础部分提前到阶段 1；缓存本身仍按原顺序处理。

### 有证据的版本调整

引入 Readers 后 NuGet 审计报告 GHSA-7pxr-59rr-hqj2（High，Readers < 1.6.30）。改用 Readers 1.6.30 及其配套 OpenAPI 1.x；不迁移 2.x 对象模型，不抑制审计。来源：https://github.com/advisories/GHSA-7pxr-59rr-hqj2 。

## 第二轮补修（用户授权继续修复）

1. 路由：保护空前缀 index.js；使用实际 inline constraints 判断文档请求；UI 自动选择模板允许的 json/yaml/yml。
2. 文档：上传字段名称按大小写敏感处理；合并路径时保留操作的参数/servers 语义，对无法安全合并的元数据冲突给出诊断。
3. 配置：生成器初始化后禁止静默修改生成配置，明确提示移至 AddSwaggerEx；UI 回调保持可用。
4. 登录：可配置的按来源失败限流（默认 5 次/5 分钟、锁定 5 分钟）、有限容量的实例内状态；结构化 ILogger 审计成功/失败/限流/退出事件；错误页保留表单和已编码的用户名，不回显密码。
5. 缓存：可配置绝对过期与保留条目上限，淘汰旧 ApiExplorer 版本，公开清理接口；保持同键并发生成合并、失败重试、文档独立恢复。
6. 交付：浏览器脚本与 CI 纳入仓库，旧包消费者验证真实版本/分组、登录/退出 HTTP；更新 README、升级指南及当前状态。

影响分析：ChangedFiles/Projects 为核心库路由/配置/认证/缓存、回归测试、包消费者、浏览器测试与 CI/文档；新增公开缓存选项/清理接口和登录限流配置；保留五目标与包版本。缓存热路径变化需要重跑一次固定小探针；其他无关性能证据复用。风险 HIGH；先 L1，再现代全回归、五目标构建/打包/消费者与浏览器。外部 CI 不触发，缺失运行时单独记录。

实施中的实际消费者揭示额外兼容缺陷：Swashbuckle 7.3.2 的 netstandard UI 资产使用已从 3.1/5 运行时删除的 StaticFileMiddleware 构造函数。因此仅这两个目标增加 LegacySwaggerUI 适配，保留上游模板、资源和公开配置，改用目标框架静态文件注册；依赖版本仍为 7.3.2。以真实 Kestrel 的 UI 资源和文档请求验收，避免只编译却无法启动。

本轮已完成，验收证据与两项外部环境缺口见 [修复执行状态](repair-status.md)。
