# Bing.Extensions.Swashbuckle 1.6.0-rc.1 发布说明

**候选预览，尚未发布。** 本版为现有 MVC 项目保留四个目标框架，核心包新增 .NET 8、9、10 支持，另提供六个可选包。已有 Swagger UI 项目可以只升级核心包。完整差异见[版本变更记录](../CHANGELOG.md)。

## 选择安装内容

七个包使用相同版本。两个纯资源包不含程序集，按适配包选用，下表列出五个代码包直接提供的目标资产，横线表示没有该目标资产。

| NuGet 包 | netstandard2.0 | netcoreapp3.1 | net5.0 | net6.0 | net8.0 / net9.0 | net10.0 |
| --- | --- | --- | --- | --- | --- | --- |
| Bing.Extensions.Swashbuckle | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| Bing.Extensions.Swashbuckle.FluentValidation | ✓ | ✓ | ✓ | ✓ | net8.0 | ✓ |
| Bing.Extensions.Swashbuckle.Scalar | — | ✓ | ✓ | ✓ | ✓ | ✓ |
| Bing.Extensions.Swashbuckle.Knife4j | — | — | — | — | ✓ | ✓ |
| Bing.Extensions.Swashbuckle.Aggregation | — | — | — | — | ✓ | ✓ |

.NET 9 复用 FluentValidation 适配器的 net8.0 程序集。Knife4j、Scalar 和 Aggregation 在 .NET 8、9、10 上均提供匹配的程序集。

可选的 `Bing.Extensions.Swashbuckle.Knife4j.Assets` 和 `Bing.Extensions.Swashbuckle.Scalar.Assets` 随构建和发布复制本地文件。参见[安装及聚合分组示例](ui-assets.md)。三个 UI 可在 .NET 8、9、10 上同时启用。

在已配置候选包源的项目中，核心包引用如下。已有引用时修改版本即可。使用集中包管理的项目在 `Directory.Packages.props` 更新对应版本。

```xml
<ItemGroup>
  <PackageReference Include="Bing.Extensions.Swashbuckle" Version="1.6.0-rc.1" />
</ItemGroup>
```

- **验证规则**　FluentValidation 适配器在旧目标接受 `[11.12.0,12.0.0)`，.NET 8、9、10 接受 `[11.12.0,13.0.0)`。宿主仍需执行实际验证。
- **替代 UI**　[Scalar](scalar.md) 和 [Knife4j](knife4j.md) 需要按指南部署本地资源。Swagger UI 的 Token 插件仅用于 Swagger UI。
- **微服务**　[Aggregation](aggregation.md) 提供独立文档入口。按需选择服务目录、合并或租户隔离。
- **构建工具**　[MSBuild](msbuild.md) 和 [SDK 生成器](sdk-generation.md) 随仓库交付。安装核心包不会自动执行导出、检查契约或生成客户端。

## 升级前先确认

1. **继续使用原目标框架**　保留旧 API Versioning 注册方式。核对[各框架的 Swashbuckle 版本](upgrade-guide.md#swagger-ui-组件版本)。.NET 8、9 不再回退到核心包的 .NET 6 资产。保留框架资产不延长旧运行时的官方支持期。
2. **迁往 net10.0**　切换到 `Asp.Versioning.Mvc.ApiExplorer` 10.2.1，按[注册示例](upgrade-guide.md#目标框架与-api-versioning)调整命名空间与调用链。
3. **需要原生 3.1**　使用[独立 .NET 10 宿主](native-openapi31.md)输出 JSON。核心仍使用 OpenAPI 1.x 对象模型。生成 SDK 前核对受支持的 Schema 子集。
4. **已启用文档登录或 Token 存储**　为重新登录和重新授权安排切换窗口。多实例部署先确认共享密钥、票据存储和退出行为。

## 验证与发布状态

本轮在 Windows 上完成多框架 Release 回归。解决方案 4,452 项、Scalar 旧运行时补测 68 项全部通过，零跳过。核心包公开 API 已与 NuGet.org 的 1.5.4 正式包比较。详见[复现步骤](clean-checkout.md)。

本地使用独立缓存验证七个主包和五个符号包。.NET 6 消费项目通过 5 项检查，.NET 8、9、10 各通过 13 项检查及 6 个浏览器场景。正式验收须核对对应提交的 CI 和候选包清单。历史契约基线保持未批准，兼容性结果为 `NOT_RUN_NO_BASELINE`。升级前请按[迁移清单](upgrade-guide.md#从-154-升级的检查清单)核对业务接口。
