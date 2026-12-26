# NSwag 14.7.1 模板覆盖

文件来自 [NSwag v14.7.1](https://github.com/RicoSuter/NSwag/tree/v14.7.1/src)，适用同目录 MIT 许可证。

- `csharp/Client.Class.liquid` 对两个 form 参数循环使用 `parameter.IsRequired == false and parameter.Schema.IsRequired != true`，响应头字典按 HTTP 语义忽略键的大小写。
- `csharp/Client.Class.ReadObjectResponse.liquid` 使用项目固定的 System.Text.Json 配置。错误响应保留原文供 `ApiException` 使用，成功响应沿用 `ReadResponseAsString` 设置。
- `typescript/Client.RequestBody.liquid` 对 multipart 参数使用同一条件，并在 JSON 序列化前调用操作对应的多态请求检查函数。
- `typescript/Client.ProcessResponse.liquid` 和 `Client.ProcessResponse.Status.liquid` 处理 Fetch 的显式状态码与 `default`。成功、纯文本和未声明模型的分支沿用 NSwag。JSON 错误在抛出前调用对应的多态读取函数，解析失败时保留 `cause`。通用配置启用 `wrapDtoExceptions`，迁移说明见 [HTTP 错误响应](../../../docs/sdk-generation.md#http-错误响应)。

OpenAPI 3.1 的标量联合和常量另用本项目的 `csharp/JsonValue.cs.txt` 与 `csharp/JsonInteger.cs.txt`。生成脚本按文档准备 `File.Footer.liquid` 与 `Class.Property.Annotations.liquid`，保留现有 multipart 模板。前者写入值包装类型和 System.Text.Json 转换器，后者只针对可选包装属性省略未设置的值。TypeScript 通过已有 extensionCode 写入对应类型别名。参见[支持范围和复现方法](../../../docs/sdk-generation.md#openapi-31-支持范围)。

对于 [oneOf 与 allOf 多态响应](../../../docs/sdk-generation.md#oneof-与-allof-多态响应)，`csharp/JsonDiscriminator.cs.txt` 将基类的 System.Text.Json 转换器写入 `File.Footer.liquid`。TypeScript 的 `extensionCode` 根据响应 Schema 生成子类、判别联合及数组和对象的读取函数。生成器在 TypeScript 专用输入中用 `x-bing-sdk-reader` 标记读取函数，`Client.ProcessResponse.ReadBodyEnd.liquid` 仅在成功响应解析后调用它。两端共用同一份显式映射。重放配置时保留对应的模板目录。

[多态 JSON 请求](../../../docs/sdk-generation.md#多态请求序列化)复用同一映射。`csharp/JsonDiscriminatorWrite.liquid` 生成 `Class.Body.liquid`，用 NSwag 的属性名写入默认标签，并通过 `IJsonOnSerializing` 检查标签与实际子类是否一致。TypeScript 专用输入在操作上用 `x-bing-sdk-check` 标记检查函数。它与响应读取函数沿用相同的 Schema 路径，只读取请求对象。

上游模板使用 nullable 决定是否允许省略表单字段，会拒绝 OpenAPI 中“可选、但值不允许 null”的文件和文本参数。`OperationModelBase.GetActualParameters` 从 OpenAPI 3 属性构造 multipart 参数时还未复制 required，因而需同时检查 schema 属性的 IsRequired。Swagger 2 则由参数 IsRequired 决定。可选字段缺省时不发送，必填字段缺省时抛出异常。模板负责运行时校验。带必填属性的简单 multipart 表单由上层 ConvertTo-SdkInput.ps1 同步修正方法签名。不修改已导出的 API 契约或生成后的代码。升级 NSwag 时应重新核对覆盖模板，并运行 SDK 回归测试。
