# 显式网关文档合并

可选 `Bing.Extensions.Swashbuckle.Aggregation` net10 包可将 UTF-8 JSON 和 YAML 合并为网关 JSON。独立入口仍返回原文。现有配置即可使用。

| 上游输入（UTF-8） | 独立入口 | 合并入口 |
| --- | --- | --- |
| OpenAPI 3.1.x JSON / YAML | 按原字节返回 | 同系列输出 `3.1.1`，限制见下文 |
| OpenAPI 3.0.x JSON / YAML | 按原字节返回 | 可与受支持的 Swagger 2.0 一起输出 `3.0.3` |
| Swagger 2.0 JSON / YAML | 按原字节返回 | 转换受支持的对象后输出 `3.0.3` |
| 混合 3.1 和 3.0 或 2.0 | 各源可分别读取 | 整次拒绝，不返回部分结果 |

## YAML 输入

支持块式和流式映射、序列、带引号或块式字符串、布尔值、空值、JSON 数字及有界的锚点和别名。数字通过原始 token 保留大整数、尾零及指数。别名复制前检查展开的标量字节，仍执行深度、节点和最终输出预算。独立读取 3.1 YAML 和合并 YAML 使用同一转换规则。

请将字符串形式的版本、前导零编码和类型名 `'null'` 加引号，例如 `version: '1'`、`example: '0012'`、`type: [integer, 'null']`。参照 [YAML 1.2 标量解析规则](https://yaml.org/spec/1.2.2/#1032-tag-resolution)，本包限制输入为能确定 JSON 类型的子集。重复键、自定义标签、复杂键、未加引号的合并键 `<<`、非有限数及十六进制等非 JSON 数字写法会被拒绝。需要保留为字符串时请加引号。

## Swagger 2.0 转换

依据 [Swagger 2.0 对象定义](https://spec.openapis.org/oas/v2.0.html)，合并器迁移 `definitions`、共享参数、响应和安全方案。按引用目标文档的版本重写本地及跨服务指针。保留示例中的业务数据，网关地址由 `GatewayServer` 决定。

- 普通参数和响应头的类型约束移入 `schema`。查询数组支持 Reader 可读取的 CSV、multi、ssv 和 pipes。其他位置的数组仅支持 CSV。
- 操作内联的单个 `body` 参数转为 `requestBody`。请求体和带模型的响应须声明有效的 `consumes`、`produces`，操作声明优先于根声明。响应示例需有对应媒体类型。
- 本地共享响应可以从引用它的操作取得媒体类型。若多个操作声明不同，请拆分或内联响应。跨服务共享响应需在目标文档中明确媒体类型。
- 支持 Basic、API Key、OAuth 2.0 流程和命名空间改写。原有网关路由规则同时替换操作级 `schemes`。
- 遇到 `formData`、共享或路径级 body、未声明的媒体类型或冲突的本地共享响应映射，整次合并失败。可保留独立入口，或在上游先转换这些对象。

## OpenAPI 3.1

默认方言下，保留布尔 Schema、可空类型数组、`const`、数字开区间和 Schema 中 `$ref` 的同级约束。合并会遍历 `$defs`、`prefixItems`、`contains`、`if/then/else`、`dependentSchemas`、`patternProperties`、`propertyNames`、`unevaluatedItems`、`unevaluatedProperties` 和 `contentSchema` 等标准 Schema 位置。不会改写 `examples`、`const` 等业务值中的同名字段。仅含组件的 3.1 文档可以作为被引用的来源。

普通 [Reference Object](https://spec.openapis.org/oas/v3.1.1.html#reference-object) 可保留 `summary` 和 `description`；存在其他同级字段时拒绝合并。含 `webhooks`、`components.pathItems`、非默认[方言](https://spec.openapis.org/oas/v3.1.1.html#specifying-schema-dialects)、`$id`、`$anchor`、`$dynamicAnchor` 或 `$dynamicRef` 的源请使用独立入口。合并不推测如何迁移这些资源的基址、名称或回调路由，遇到时整次拒绝。

## 注册与映射

```csharp
services.AddSwaggerDocumentAggregation(options =>
{
    options.Services.Add("orders", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://orders.internal/swagger/v1/swagger.json")
    });
    options.Services.Add("billing", new SwaggerAggregationService
    {
        DocumentUri = new Uri("https://billing.internal/swagger/v1/swagger.json")
    });
});
services.AddSwaggerDocumentMerge(options =>
{
    options.Title = "网关 API";
    options.Version = "1.0";
    options.GatewayServer = new Uri("https://api.example.com/gateway");
    options.Services.Add("orders", new SwaggerMergeRoute
    {
        Namespace = "orders", StripPrefix = "/api", PathPrefix = "/orders"
    });
    options.Services.Add("billing", new SwaggerMergeRoute
    {
        Namespace = "billing", StripPrefix = "/api", PathPrefix = "/billing"
    });
});

app.UseAuthentication();
app.UseAuthorization();
app.MapSwaggerDocumentMerge("DocumentReaders");
```

`DocumentReaders` 是宿主已注册的授权策略。端点为 `/swagger/merged.json`，返回 `Cache-Control: no-store`。URI、凭据、映射全部在注册时冻结，请求不能替换。配置有 1–32 个固定服务限制和默认 8 MiB 输入合计/最终输出预算，复用已有每上游超时、结构预算、固定凭据及成功缓存。

示例中 `/api/items` 变为 `/orders/items`；最终请求地址是 `https://api.example.com/gateway/orders/items`。组件 `Item`、操作 `GetItem`、标签 `Items` 和安全方案 `Bearer` 分别变为 `orders.Item`、`orders.GetItem`、`orders.Items`、`orders.Bearer`。每服务根级安全要求写到继承它的操作中，显式 `security: []` 保持匿名。宿主仍负责真实网关转发与业务授权。

引用会按标准对象位置处理：schema、参数、请求体、响应、headers、examples 引用、links、callbacks 和 discriminator mapping。跨服务引用仅能指向本次白名单中明确的文档 URI，不额外拉取引用。JSON Pointer 转义后还会进行 URI fragment 编码，保留路径中的字面量百分号。业务 `example/default/enum` 及 `x-*` 扩展内容不当成引用处理。大整数和 decimal 通过 JSON token 复制，最终语义校验不再序列化模型。

隐式 discriminator 只为实际 `oneOf`/`anyOf` 命名分支及当前命名 schema 的 `allOf` 相关派生模型补显式 mapping，保留原始载荷名；不会把服务内其他模型加入映射。显式映射优先，同名但指向不同模型的隐式目标会拒绝并要求明确映射。内联模型不猜测名称，非命名引用目标需要显式 mapping。派生索引遍历使用已访问集合避免循环；每次增补即检查全次合并的新增映射字节预算和 50,000 项上限，超限在完整输出序列化前失败，最终文档仍受原有字节与结构预算限制。

冲突按失败处理，不覆盖既有路径：相同路径或仅模板参数名不同的路径、重复 operationId、缺失引用、未声明安全方案、未定义 link operationId、重复 JSON 属性均拒绝。顶层路径 `$ref` 和 3.0 中带同级字段的引用要求上游先显式规范化；OAuth/OIDC 地址必须预先写成绝对 HTTP(S) 地址，避免网关 server 改写其相对含义。路径/操作的调用 server 由网关映射替代；callback 表达式仍代表回调地址，不套用普通网关路径前缀。

每次调用只有全部源成功并完成重写、预算和[对应版本检查](aggregation.md)才返回完整结果。没有部分响应，也没有合并层隐式旧值回退。独立上游缓存的更新不是跨服务数据库事务；需要协调文档内容版本时由宿主发布固定版本文档 URI。运行期间的白名单、凭据、路由映射可以通过 [可信宿主配置目录](aggregation-catalog.md) 一起切换，单次合并绑定同一配置版本。可从 Ocelot 导入固定前缀映射；原文档的任意扩展引用、复杂网关选路和上述范围以外的格式转换不属于此合并协议。

测试与当前证据见 [功能状态](feature-status.md#本次定向验证)。
