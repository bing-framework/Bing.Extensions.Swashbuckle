# 功能设计交叉复核

范围为 `35da841` 加本地工作区。以[历史提案](feature-expansion-proposal.md)和[当前矩阵](feature-status.md)为入口，重点核对同一接口在 HTTP、缓存、离线文件和不同版本中的输出。以下结论包括实际复现的情况，以及未纳入原设计的建议，二者分开统计。

## 已复现并修正

| 项目 | 修正前的现象 | 验收条件与结果 |
| --- | --- | --- |
| F01、F08 · Swagger 2 | 在线 Bearer、OIDC 输出空方案，Cookie 产生不合法的 in 值，三者都未通过 Spectral。离线已有独立转换。 | 两个入口共用[转换逻辑](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Internals/Swagger2Security.cs)。Bearer 保留 Authorization 请求头语义，开启和关闭缓存都不改宿主方案。不可表示的方案允许宿主先调整，否则报错。 |
| F04 · 上传路径 | POST、PUT 开启 ClearOtherParameters 后，路径仍含 {id}，操作却没有 id 参数。 | [过滤器](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Filters/Operations/FileParameterOperationFilter.cs)保留必填路径参数，继续清理其他操作参数。 |
| F04 · PATCH 上传 | 声明 SwaggerUpload 后，PATCH 的表单仍只有普通 DTO 字段。结构校验可以通过，但请求描述缺失文件。 | PATCH 也生成 binary 字段和 required。该特性描述文档，实际绑定由宿主负责。 |
| F04 · 版本生命周期 | MultipleVersion 的同一订单方法在 v0.9 和 v1.0 都没有弃用标记。 | [版本过滤器](../src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Filters/Operations/ApiVersionDeprecationOperationFilter.cs)仅在启用版本功能时注册，按当前 ApiDescription 读取弃用状态，保留已有标记。覆盖分组、未分组、MVC 和 Minimal API。 |
| F09、F10 · 示例命名 | Demo 离线文档有 5 个操作未通过 operation-operationId。 | ApiGroup 三个共享控制器的 15 个操作都有显式路由名，net5 和 net10 均验证每份文档的操作名非空且唯一。未给所有用户引入全局命名规则。 |

## 自动化证据

- [在线输出用例](../tests/Bing.Extensions.Swashbuckle.Tests/SwaggerOutputContractTests.cs)在每个框架上最初有 6 个失败，另一个宿主覆盖用例原本就通过。新增无缓存用例后又复现了方案对象被改写的情况。最终每个框架通过 8 项。
- [Minimal API](../tests/Bing.Extensions.Swashbuckle.Tests/MinimalApiTests.cs) 与 [MVC 示例](../tests/samples/mvc.test.cjs)先复现弃用信息缺失，两个 ApiGroup 宿主也先复现缺少操作名，再完成修正。
- 核心五目标 Release 构建成功，有 10 条既有 CS0618。解决方案 Release 构建成功，当次增量构建有 12 条警告。核心项目 net6 767/767，net10 769/769。最后一轮仅修改共享示例名称，两个受影响示例重新构建，MVC 全部 7 项通过。
- 用临时 TestServer 和现有 `eng/contract/check.cjs` 检查在线 JSON。修正后 Bearer、普通 POST、清理参数的 POST、PATCH 四份通过，OIDC 和 Cookie 在 Swagger 2 生成阶段明确拒绝。另对 ApiGroup 的五份离线 JSON 做 lint，三份含操作，Order、Person 两份为空，均通过。空文档不计作操作覆盖。
- 本地日志在 `artifacts/versions-final-core.log`、`artifacts/sample-id-green.log`、`artifacts/design-review-1226-verified-lint/` 和 `artifacts/verified-ids-lint/`。临时宿主不作为交付依赖。未运行未受影响的整套浏览器、容量或部署矩阵。

## 同类库与后续 TODO

后续更新：[第一阶段](feature-status.md#2026-12-26-第一阶段可靠性检查)已完成下表首项及历史 MVC 文档检查。表中现状保留复核时的记录。

| 优先级 | 可借鉴的做法 | 本项目现状与下一步验收 |
| --- | --- | --- |
| P1 | [Swashbuckle 7.3.2 在线中间件](https://github.com/domaindrivendev/Swashbuckle.AspNetCore/blob/v7.3.2/src/Swashbuckle.AspNetCore.Swagger/SwaggerMiddleware.cs)在序列化前执行宿主过滤器。[Spectral](https://github.com/stoplightio/spectral/blob/develop/docs/reference/openapi-rules.md)可检查操作参数和文档结构。 | CI 的契约步骤检查离线文件。建议在同一个样例中采集在线与离线 JSON，按路径、方法检查 operationId、弃用、必填参数、文件字段、响应和认证引用。允许明确配置的服务器地址差异。无需等待历史基线。 |
| P1 | [NSwag.MSBuild](https://github.com/RicoSuter/NSwag/wiki/NSwag.MSBuild)允许通过构建目标调用固定配置。 | 仓库已有脚本和 SDK 消费测试。先为其他应用补一个显式启用的 MSBuild 示例，指定输入文件、输出目录、工具版本，验证普通 build 不触发，显式生成后客户端可编译。 |
| P2 | [ASP.NET API Versioning 的弃用语义](https://github.com/dotnet/aspnetcore/issues/43493)区分操作弃用和版本退役。 | 本轮补了 deprecated。若宿主已有 Sunset 策略，可再按版本展示日期与迁移链接，不由版本号推测日期。 |
| P2 | [Swashbuckle 上游](https://github.com/domaindrivendev/Swashbuckle.AspNetCore)和 [ASP.NET Core OpenAPI](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/aspnetcore-openapi?view=aspnetcore-10.0)支持生成 OpenAPI 3.1。 | 本项目部分 SDK、UI 和聚合能力可消费 3.1，核心仍依赖 Swashbuckle 7.3.2。先用独立 net10 样例比较可空、多态、示例、授权和导出，再决定是否单独适配。不要直接切换五目标依赖。 |
| 有部署需求再做 | [MMLib.SwaggerForOcelot](https://github.com/Burgyn/MMLib.SwaggerForOcelot)还处理聚合路由和上游文档改写。 | 优先在真实网关验证现有前缀映射，记录不能表示的路由，再决定适配范围。复用[现有契约](aggregation-catalog.md)。 |
| 保持现状 | [Swashbuckle.AspNetCore.Filters](https://github.com/mattfrear/Swashbuckle.AspNetCore.Filters)提供命名多示例，Swagger 2 不支持完整的多示例语义。 | 现有 Provider 和单示例降级已满足原设计，不建议再叠加一套 Provider。 |

规范依据包括 [Swagger 2 安全方案](https://spec.openapis.org/oas/v2.0.html#security-scheme-object)、[OpenAPI 3 操作](https://spec.openapis.org/oas/v3.0.3.html#operation-object)和[路径参数](https://spec.openapis.org/oas/v3.0.3.html#parameter-object)。operationId 的必填要求来自本项目 SDK 规则，规范要求已提供的标识唯一。

## 外部条件

基线保持未批准，正式兼容比较为 `NOT_RUN_NO_BASELINE`。本地增量没有远程 CI 结果。真实 IdP、Redis 集群、网关部署、生产性能和 Safari 真机继续单列，沿用[功能状态](feature-status.md)中的发布条件。
