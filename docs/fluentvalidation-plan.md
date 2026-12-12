# F07 FluentValidation 集成实施计划

日期：2026-10-27。此计划记录当时确认的 [集成方案](fluentvalidation-proposal.md) 和验收要求。阶段执行结果见 [历史验收记录](fluentvalidation-status.md)。

## 目标与约定

新增独立可选包 `Bing.Extensions.Swashbuckle.FluentValidation`，将显式选择的静态验证规则投影到 OpenAPI 请求；交付代码、回归测试、Controller/Minimal API 示例、包消费者验证、CI 和文档。真实请求仍由宿主校验，不增加自动验证中间件。

保留核心五目标、Swashbuckle 7.3.2、OpenAPI/Readers 1.6.30，不向核心引入 FluentValidation。不覆盖已有修改/历史证据，不提交、推送、发布或修改发布版本号。

## 接口与版本

- `AddSwaggerFluentValidation(Action<SwaggerFluentValidationOptions>)` 支持 AddSwaggerEx 和独立 AddSwaggerGen，基础设施幂等。
- `AddModel<TModel,TValidator>()` 显式注册模型映射；操作回调根据 ApiDescription、operationId、请求根类型选择验证器和 RuleSet 或跳过，优先于模型默认。
- `InferRequiredFor<TModel>()` 及字段级重载默认关闭；提供显式组合、子属性/集合元素映射和结构化诊断升级。
- 验证器由宿主 DI 注册，重复相同映射幂等、冲突报错，不自动合并多个验证器、不扫描全部程序集、不创建根容器。
- FV 11.12.0 编译基线覆盖五目标；先验证该程序集在 net10/FV 12.2.0 的装载和行为，再允许 net10 的 FV 11/12 依赖范围。若不能用公开 API 兼容，新增 net10 专用 FluentValidation12 薄适配包，共享投影源码；不忽略依赖告警。

## 规则与边界

- 支持 NotNull、字符串/集合 NotEmpty、字符串长度、常量数值范围/排他边界、静态 RuleForEach、显式组合及 RuleSet。
- 正则仅接受可确认等价的 ASCII 字面量/字符类/锚点/量词；email 格式可选且默认关闭。
- 默认仅未命名 RuleSet。具名 RuleSet 显式声明是否包括默认规则；required 推导需宿主确认缺省绑定语义，不自动设整个请求体必填。
- 不执行 Validate/ValidateAsync、业务谓词、条件、动态工厂；条件/依赖/跨字段/动态规则和同步/异步集合筛选跳过并诊断。数值 NotEmpty 不转 minimum=1，空白限制不冒充 minLength 等价语义。
- 子验证器来源不明确则要求显式映射，不凭类型推断实例。文件内容/大小/MIME 规则不伪装成标准字段。
- 仅复制受影响的请求 Schema 分支，稳定命名并检测冲突；保留响应/其他操作、递归引用、UInt64、枚举、示例及扩展。
- JSON 使用宿主序列化契约；Query/Route/Form 使用实际绑定元数据。操作绑定不依赖 URL 转换和注册顺序，不模糊匹配。
- 保留已有约束，兼容范围取交集，矛盾阻止生成，多个正则保留组合不覆盖。
- 每次文档生成独立 scope 并复用选中的验证器；首发依赖必须可同步释放。缓存快照前投影，缓存命中不提取，导出同一路径，不新增静态缓存。

## 阶段

| 阶段 | 实施与退出条件 |
| --- | --- |
| P0 | FV 11/12 消费者、公开元数据、作用域/注册顺序/副本小验证；确定兼容路径 |
| P1 | 可选包、接口、诊断、标量、命名和 required；两种入口定向回归通过 |
| P2 | RuleSet、组合、集合、副本、参数/表单；隔离及动态规则回归通过 |
| P3 | net6/FV11、net10/FV12 示例和 net10/FV11 消费者；HTTP/缓存/导出/SDK 一致 |
| P4 | 五目标构建、打包、审计、CI、README/升级说明；本地可执行问题清零 |

先定向回归再实现。主代理负责依赖、DI、操作绑定、请求隔离和集成；独立规则读取/测试及文档任务委派 luna_worker，明确所有权。示例显式 ValidateAsync 并声明真实 ValidationProblemDetails，覆盖 Create/Update、可选父对象、集合、请求/响应复用。

## 验收

覆盖 null/空白/边界/负数小数、RuleSet/条件/筛选/组合循环、JSON 改名/忽略/转换器和绑定名称、MVC/Minimal multipart、共享 DTO 隔离/递归/冲突、scope/并发/构造异常及业务谓词零执行、URL/filter 顺序、缓存/失败重试/导出/JSON/YAML/Swagger2、UInt64/枚举扩展/示例和五目标消费者。

依次执行定向测试、受影响集成、完整构建与打包；浏览器验证新增 Try it out、校验失败、授权和上传，使用现有固定 SDK 工具生成编译。CI 按 FV 主版本报告，审计无新增 High/Critical。缺运行时和外部 CI 单列，不重复本地测试替代。缓存未改则复用性能证据。

遵循 GOAL_RULES：自动 Review→Fix→Review 最多三轮，仅 OPEN_ACTIONABLE > 0 继续。完成条件为功能/示例/测试/文档交付且本地可执行问题清零；升级说明包含 required、RuleSet、SDK 请求变体名称和 scope 限制。
