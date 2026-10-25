# NSwag 14.7.1 模板覆盖

文件来自 [NSwag v14.7.1](https://github.com/RicoSuter/NSwag/tree/v14.7.1/src)，适用同目录 MIT 许可证。

- `csharp/Client.Class.liquid`：仅把两个 form 参数循环的 `IsNullable` 条件替换为 `parameter.IsRequired == false and parameter.Schema.IsRequired != true`。
- `typescript/Client.RequestBody.liquid`：仅把 multipart 参数循环改为同一条件。

上游模板使用 nullable 决定是否允许省略表单字段，会拒绝 OpenAPI 中“可选、但值不允许 null”的文件和文本参数。`OperationModelBase.GetActualParameters` 从 OpenAPI 3 属性构造 multipart 参数时还未复制 required，因而需同时检查 schema 属性的 IsRequired；Swagger 2 则由参数 IsRequired 决定。可选字段缺省时不发送，必填字段缺省时抛出异常。上游生成的方法签名仍可能把必填表单字段标为可选，此覆盖负责运行时校验。不修改已导出的 API 契约或生成后的代码。升级 NSwag 时必须重新核对这两个覆盖模板，并运行 SDK 回归测试。
