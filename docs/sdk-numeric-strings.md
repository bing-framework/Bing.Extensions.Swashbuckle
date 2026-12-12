# 精确数值字符串契约候选

`eng/sdk/exact-numbers/project.py` 是显式启用的新 wire 契约投影工具。它读取 OpenAPI 3.0 JSON 和逐项 JSON Pointer 清单，把选中的 `int64`、`uint64`、`decimal` schema 投影到独立文件，供现有 NSwag 14.7.1 生成 C# 和 TypeScript 客户端。未选择的字段保持原语义；工具不注册过滤器、不改变现有生成入口，也不覆盖原文档。

**这是一份需要业务所有者评审的新协议候选。业务接口必须同步收发 JSON 字符串并实施相应校验，才可以采用生成的 SDK。仅替换 Swagger、仍由接口发送 JSON number，会造成协议不一致。** 现有 number 协议上的 lossless 解析客户端是独立后续方案，本工具不实现该方案。

## 运行

Python 3.10+，仅标准库。示例从仓库根目录执行：

```powershell
python eng/sdk/exact-numbers/project.py `
  --input tests/SdkPrecision.Fixture/numeric.openapi.json `
  --mapping tests/SdkPrecision.Fixture/mapping.json `
  --output artifacts/followup-20261203/sdk-precision/strings.openapi.json `
  --report artifacts/followup-20261203/sdk-precision/projection.json
```

映射仅接受以下结构，没有通配符或自动发现：

```json
{
  "version": 1,
  "selections": [
    { "pointer": "/components/schemas/Payment/properties/id", "kind": "int64" },
    { "pointer": "/components/schemas/Payment/properties/totals/items", "kind": "decimal" },
    { "pointer": "/components/schemas/Payment/properties/byKey/additionalProperties", "kind": "decimal" }
  ]
}
```

每项必须指向 `components.schemas` 下的命名数值类型，或经 `properties`、`items`、`additionalProperties` 到达的数值叶节点。`kind` 必须与原 `type`/`format` 匹配：`integer/int64`、`integer/uint64`、`number/decimal`。共享 `$ref` 会使它的全部使用处采用新类型；报告列出受影响 schema 和引用位置。需要局部使用时，应先为新版本显式复制并命名独立 schema，再选择其叶节点。

## 投影规则

| 源数值 | 输出类型与格式 | 数值范围 |
| --- | --- | --- |
| `integer/int64` | `string/int64-string` | −9223372036854775808～9223372036854775807 |
| `integer/uint64` | `string/uint64-string` | 0～18446744073709551615 |
| `number/decimal` | `string/decimal-string` | System.Decimal：96 位系数、最多 28 位小数 |

输出 pattern 限制为普通十进制文本：没有指数、加号、空白或多余前导零；整数不允许 `-0`。Decimal 允许小数点和负的小数，例如 `-0.25`；工具写出的 decimal 文本会移除多余小数末尾零并把数值零统一为 `0`。数值以 Python `int`/`Decimal` 解析和写出，整个过程没有二进制浮点中间值。

普通 pattern 只限制文本形状，**不代表执行数值范围、decimal 可表示性或 `multipleOf` 校验**。源 `minimum`、`maximum`、`exclusiveMinimum`、`exclusiveMaximum`、`multipleOf` 从 string schema 的标准关键字中移走，作为字符串/布尔元数据保存在 `x-exact-numbers.numericConstraints`；范围另存于该扩展的 `range`。服务端必须实现这些数值语义。工具对待转换的 enum、default 和 example 先验证源数值约束，再输出字符串；不能精确表示的 decimal 会失败。

数值 enum 的允许值转换为规范字符串集合，以经过转义的封闭 pattern 表达，并完整保存在 `x-exact-numbers.enum`。例如两个端点的 pattern 只允许其精确文本，不会允许相近值、前后缀或换行。`$(?![\s\S])` 补足不同正则引擎中 `$` 可以位于末尾换行之前的行为。这个明确的等价字符串约束让 NSwag 将字段生成为 `string`，无需修改 SDK 模板。Nullable enum 必须显式包含 `null`；工具拒绝可能改变允许值集合的模糊组合。

Schema 的 default/example、对象属性、数组元素、字典值、JSON 请求/响应和参数/头部持有的内联 example/命名 examples 会沿显式 schema 图转换。递归引用受影响状态能传播；实际 example 必须是有限 JSON。空值只有在目标 schema 显式 `nullable: true` 时才能通过。报告列出每项变更、转换的示例位置、源/映射/输出 SHA-256。

以下输入会在发布输出前失败，并给出位置与处理方向：重复 JSON 键、NaN/Infinity、不存在/重复/非数值选择、不匹配的 kind、已投影叶节点、错误格式或越界的数值示例、受影响的组合 schema（`allOf`/`oneOf`/`anyOf`/`not`）、`$ref` 同级关键字、不支持的验证关键字、需要转换的外部/引用示例。应先把这些情况整理成可审查的独立字符串契约；工具不会推测组合或外部数据的含义。扩展 `x-*` 是不解释的元数据。本工具并非完整 OpenAPI 验证器，原文档本身仍须通过项目原有契约检查。

源文件、映射、输出和报告必须是不同路径；输出/报告的最终路径不得是符号链接，防止报告身份和实际替换对象不一致。输出和报告均通过同目录临时文件及原子替换发布，验证失败不产生半份文档。两个输出文件不是跨文件事务：报告先发布、文档后发布。文档发布失败时旧输出保留，但报告可能已经更新；只有报告中的输出 SHA-256 与实际输出文件匹配，才能把该报告当作可用证据、采用新文档。工具退出码成功为 `0`，输入或文件错误为 `2`。

## 独立 HTTP 证据

```powershell
# 只投影和生成，复用已安装的 NSwag 14.7.1
pwsh -NoProfile -File eng/sdk/exact-numbers/generate.ps1

# 单元规则、实际生成、C#/TS编译、net6/net10真实HTTP矩阵
python eng/sdk/exact-numbers/verify.py
```

验证脚本复用 `artifacts/tools/nswag` 和现有 TypeScript 编译器（`eng/contract/node_modules/typescript` 或 `tests/SdkConsumer.TypeScript/node_modules/typescript`），不安装依赖或改变包版本。所有新证据写入 `artifacts/followup-20261203/sdk-precision`。可通过 `--artifacts` 指定同一 followup 目录下的新目录。

`tests/SdkPrecision.Fixture` 是独立 net6/net10 HTTP 服务。它的 DTO 字段本身就是 `string`，针对新 `/v2/exact/echo` 协议验证整数/decimal/enum，再原样返回；并不将原业务 API 转换成字符串。`numeric.openapi.json` 是该实验的合成源数值契约，投影后的文档才描述运行中的新字符串接口。

`tests/SdkPrecision.CSharp` 和 `tests/SdkPrecision.TypeScript` 直接编译实际生成的客户端；C# 请求和 TypeScript 类型断言确保精确字段、enum、nullable、数组元素、字典值及错误码为 string。TypeScript 消费者源码中的生成导入标记由验证脚本替换到独立证据目录后编译，不改生成器模板。正向数据从构造开始就是字符串，生成客户端的普通 JSON 解析只会看到字符串 token，不会先把精确值解析成 JavaScript number。

HTTP 矩阵覆盖 ±(2^53−1)、相邻安全值和越过安全范围的两个相邻整数、Int64 两端、UInt64.MaxValue、28 位 decimal、decimal 两端和最小刻度，以及 nullable、数组、字典。400 声明响应的精确码和完整 detail 通过生成 SDK 验证；API 独立拒绝数值 token（含大整数、decimal、enum、nullable、数组/字典元素）、错误格式、超范围、过高 decimal 精度和枚举外字符串。原始请求/响应保存在每个消费者报告，源数值文档的前后 SHA-256 必须一致。

本地证据只证明这个独立候选及其测试宿主；采用某个真实业务接口的新版本仍需要同步服务端实现、业务契约批准和相应业务 HTTP 测试。
