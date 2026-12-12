# 显式网关文档合并

本能力属于可选 `Bing.Extensions.Swashbuckle.Aggregation` net10 包。独立文档入口仍支持 Swagger 2 / OpenAPI 3.0 JSON、YAML；**合并入口只接受 OpenAPI 3.0.x JSON**，避免在格式转换中改变精确数字或引用语义。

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

冲突按失败处理，不覆盖既有路径：相同路径或仅模板参数名不同的路径、重复 operationId、缺失引用、未声明安全方案、未定义 link operationId、重复 JSON 属性均拒绝。顶层路径 `$ref` 和带兄弟属性的 Reference Object 要求上游先显式规范化；OAuth/OIDC 地址必须预先写成绝对 HTTP(S) 地址，避免网关 server 改写其相对含义。路径/操作的调用 server 由网关映射替代；callback 表达式仍代表回调地址，不套用普通网关路径前缀。

每次调用只有全部源成功并完成重写、预算和规范校验才返回完整结果。没有部分响应，也没有合并层隐式旧值回退。独立上游缓存的更新不是跨服务数据库事务；需要协调文档内容版本时由宿主发布固定版本文档 URI。运行期间的白名单、凭据、路由映射可以通过 [可信宿主配置目录](aggregation-catalog.md) 一起切换，单次合并绑定同一配置版本。原文档的任意扩展引用、Ocelot 专用发现适配、OpenAPI 3.1 和 YAML/Swagger2 转换不属于此合并协议。

测试与当前证据见 [本轮闭环记录](followup-status-2026-12-03.md)。
