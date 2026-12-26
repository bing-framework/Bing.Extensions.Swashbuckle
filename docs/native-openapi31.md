# 原生 OpenAPI 3.1 兼容性验证与离线交付

## 结论

保留当前五目标核心及 Swashbuckle 7.3.2、Microsoft.OpenApi.Readers 1.6.30。需要原生 3.1 时使用独立 net10.0 宿主，跨组件传递 JSON。不要把 3.1 文档改写版本号后交给旧读取器或通用 SDK 生成器。

[验证宿主](../samples/Bing.Samples.OpenApi31/Program.cs)使用 Microsoft.AspNetCore.OpenApi 10.0.16 与 Microsoft.OpenApi 2.13.0，从同一组路由生成两种文档。它没有引用核心项目。授权方案、操作级安全要求、生命周期和示例由示例转换器配置，不能据此推断现有过滤器会自动迁移。参见 [ASP.NET Core 官方文档](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/aspnetcore-openapi?view=aspnetcore-10.0)。

## 本地结果

| 检查项 | 原生 3.0.4 | 原生 3.1.1 |
| --- | --- | --- |
| 必填与可空 | id 必填，note 可省略，string + nullable | id 必填，note 可省略，type 为 null 与 string 数组 |
| 示例 | example 为 42 | examples 为 [42] |
| 泛型及继承 | PageOfOrder 引用 Order，Payment 有两个 anyOf 分支 | 同左，聚合后 card 映射正确指向 orders.PaymentCard |
| 授权和生命周期 | Bearer、deprecated、三个生命周期扩展 | 同左，聚合后保留退役时间并重写授权引用 |
| 上传 | 保留 IFormFile 引用及 binary 格式 | 保留 IFormFile 引用及 binary 格式 |
| 规范检查 | Spectral 通过 | Spectral 通过 |
| 通用 SDK | 原生样本生成的 C# 和 TypeScript 与 3.1 对应文件相同 | 已验证子集可生成，双语言通过 Card/Cash 分支、必填上传和 JSON 值回环 |
| 核心快照读取 | 现有 3.0 路线 | 旧 Reader 抛出 OpenApiUnsupportedSpecVersionException |
| JSON 离线交付 | Full 与 Reading 均显示 string / null、属性示例和分支链接 | Full 与 Reading 均显示 null / string、属性示例、分支链接和迁移信息 |

[HTTP 测试](../tests/contract/native31.test.cjs)还检查未认证请求返回 401，真实 multipart 请求上传 3 字节并收到 3。未验证授权成功后的 SDK 调用。专项数值 SDK 的 3.1 支持范围不变。

### 第六阶段的 JSON 交付入口

使用 [SwaggerJsonExport、命令行](document-delivery.md#从已有-json-生成离线文档) 或 [MSBuild](msbuild.md#从已有-json-构建离线文档) 处理原生 JSON。宿主的 `ExportSwaggerAsync` 仍经过旧快照读取器。[双版本交付测试](../tests/contract/offline-delivery.test.cjs) 读取实时宿主生成的文件，验证源文件不变、两种预设的模型链接、原文附录和示例。运行下方脚本后可在 `artifacts/native-openapi/offline/{3.0,3.1}/{Full,Reading}/` 查看结果。

渲染器对 [3.0 的 nullable](https://spec.openapis.org/oas/v3.0.4.html#schema-object) 只在同一 Schema 有显式类型时追加 null。对 [3.1 的类型声明](https://spec.openapis.org/oas/v3.1.1.html#data-types) 按原顺序展示类型数组，忽略遗留的 `nullable`。布尔 Schema 直接显示 true 或 false。离线页面只展示声明，不执行 JSON Schema 校验。

### 不能仅以编译作为 SDK 验收

第五阶段已将文件字段适配从示例移动到 SDK 生成器。原生 3.0 保留 IFormFile 引用。新的 C# 与 TypeScript 消费端分别通过 Kestrel 回环宿主验证 card、cash 和真实 multipart 上传。这个独立宿主验证传输语义，原生示例的 Bearer 鉴权仍单独检查。详见 [SDK 适配说明](sdk-generation.md#必填上传与多态分支)。

### 通用 SDK 的 3.1 适配评估

第七阶段已开放[通用 SDK 的 3.1 子集](sdk-generation.md#openapi-31-支持范围)。正式生成入口在运行 NSwag 前检查 Schema，不再统一拒绝 3.1。下表保留第六阶段的原始探测结果，用于说明为什么需要这层适配。探测使用 NSwag 14.7.1、NJsonSchema 11.6.1 和第五阶段的上传及多态投影。

| 输入 | C# | TypeScript |
| --- | --- | --- |
| 原生 3.1.1 示例 | 与 3.0.4 生成文件逐字节相同，Note 为 string? | 与 3.0.4 生成文件逐字节相同，note 为可选的 string 或 null |
| 在 Order.properties 增加 `"unionValue":{"type":["integer","string","null"]}` | int?，丢失字符串分支 | number 或 null，丢失字符串分支 |
| 增加 `"constValue":{"type":"string","const":"approved"}` | 普通 string? | 普通 string，未约束为字面量 |
| 增加 `"neverValue":false` | 读取布尔 Schema 失败 | 同左 |

第七阶段用[独立值类型样本](../tests/sdk/openapi-Values31.json)验证补充语义。C# 和 TypeScript 分别发送并接收整数 42、字符串 "0042" 和 null，检查布尔常量、字符串常量、单值枚举、任意 JSON 及数组元素。C# 同时验证省略与显式 null 的差别，以及科学计数法、30 位整数和非整数拒绝。TypeScript 使用严格模式验证字面量和联合分支。布尔 Schema false 在生成前拒绝，旧客户端保留。这些测试结果只覆盖已验证范围。

## 复现

在仓库根目录使用 .NET 10 SDK、.NET 6 运行时、PowerShell 7、Node 22 和 npm。首次运行需要还原 NuGet 包和 NSwag 工具。

```powershell
npm ci --prefix eng/contract --ignore-scripts --no-fund
npm ci --prefix tests/SdkConsumer.TypeScript --ignore-scripts --no-fund
./eng/verify-native-openapi.ps1
dotnet test tests/Bing.Extensions.Swashbuckle.Tests -c Release --filter FullyQualifiedName~Native31
dotnet test tests/Bing.Extensions.Swashbuckle.Aggregation.Tests -c Release --filter FullyQualifiedName~Native31
```

产物位于 `artifacts/native-openapi`。脚本比较 `sdk-3.0` 与 `sdk-3.1` 的原生样本，再使用 `sdk-3.1` 与 `sdk-values` 编译和运行消费端。[3.1 测试样本](../tests/contract/native31.fixture.json)与实时生成结果逐项比较，并供离线和聚合测试复用。它不是历史兼容性基线，也不会被脚本自动改写。正式基线仍未批准。

GitHub Actions 的 `client-sdk` 任务将该目录独立归档为 `native-openapi-results`，包含双版本文档、规范检查报告、离线交付文件和生成客户端。验证中途失败时，上传步骤仍会尝试保留已生成的文件。通用 SDK 产物继续使用 `client-sdk-results`。
