# 第一批功能实施计划

日期：2026-10-25。状态：本地开发交付完成；外部验证单列，详见 batch-a-status.md。

## 目标与约定

按 F01 授权文档 → F03 枚举元数据 → F02 多示例 → F05 多方案 Token → F04 Minimal API 实施，交付代码、测试、示例和升级说明。

- 多示例采用项目内轻量 Provider，不引入 Filters 包。
- 保留五目标及 Swashbuckle 7.3.2、OpenAPI/Readers 1.6.30。
- net6 保留旧 Versioning，支持基础 Minimal API；版本路由及 TypedResults 在 net10 验收。
- Token 新旧入口默认按文档隔离，旧无文档归属记录不恢复，升级后重新授权。
- 不包含 UI 替换、FluentValidation、导出、完整 SDK 工具链、网关聚合。
- 保留已有工作区变更；不提交、推送、发布或修改发布版本。

## 实施契约

### F01

增加 ShowAuthorizeInfo(Action<SwaggerSecurityOptions>)，保留无参入口和过滤器构造函数。配置默认方案、宿主方案映射、Policy scopes、操作级 AND/OR 选择器。唯一方案才自动选择；缺失或歧义明确诊断。Bearer/API Key scopes 为空，不把 Policy 名直接当 scopes。保留有效手工声明和 401/403；匿名覆盖全局安全声明。读取 MVC 及端点 IAuthorizeData/IAllowAnonymous，不执行业务授权逻辑。

### F03

增加 ShowEnumMetadata(Action<SwaggerEnumMetadataOptions>)，独立于描述过滤器并支持 AddSwaggerGen。默认 x-enumNames/x-enumDescriptions，可改名称。按实际序列化枚举值和顺序对齐；别名选声明顺序第一个字段。Flags 仅描述已有值，字符串转换器以宿主契约为准。修复 ulong.MaxValue 数值舍入，JSON/YAML 和缓存往返保持精确数字，不暴露内部恢复标记。

### F02

增加 ISwaggerExamplesProvider<T>、SwaggerExample<T>、请求/响应特性、DI 注册及 EnableExamples。响应支持状态码/媒体类型，类型默认与操作覆盖；保留手工示例。一次文档生成建立 DI 作用域。JSON 使用宿主契约，非 JSON 可提供显式内容。重复名称/注册和无效 Provider 明确报错。支持 Single/Multiple；Swagger 2 使用 Single，优先 default 否则 Ordinal 首项，说明降级，不同时写互斥字段。

### F05

增加 UseTokenStorage(Action<SwaggerTokenStorageOptions>)，保留单方案重载。配置方案集合、Session/Local、文档隔离/显式共享。键包含 UI 路径、文档地址、方案。切换文档清当前受管授权，加载后恢复新记录，不删旧文档存储。退出仅删指定方案。类型/位置改变不恢复。使用新键，不读旧记录；Session 不访问 localStorage。保留宿主插件及异步回调，不直接写请求认证头。

### F04

net6/net10 AddSwaggerEx 幂等注册 Endpoint ApiExplorer；增加 WithSwaggerApiGroup。混合 MVC/Minimal API，示例包含名称、标签、授权、示例、上传。net6 使用显式响应元数据，net10 包含 TypedResults、联合结果和版本路由。MVC 返回包装不套到 Minimal API，上传按框架能力处理，net10 明确防伪要求。

## 分工与验证

主代理：授权、DI、Token、缓存精度、Minimal API、整合和最终验证。luna_worker：独立枚举、多示例模块及测试，分段执行且不覆盖其他人的修改。

先定向回归，再运行 net6/net10 完整测试、五目标构建、包消费者及浏览器。枚举用固定 NSwag.ConsoleCore 14.7.1 做 C# 生成编译冒烟；大整数直接验证文档。缓存恢复路径变更后只执行一次既有固定规模探针。最终打包、资源检查和依赖审计；外部 CI/.NET 5 缺失单列。

## 停止条件

五项实现、示例、回归与迁移说明齐备，本地可执行问题归零。按 GOAL_RULES 分类问题，Review → Fix → Review 最多三轮，仅 OPEN_ACTIONABLE > 0 继续；不以环境缺失扩大功能范围。
