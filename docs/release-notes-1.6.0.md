# Bing.Extensions.Swashbuckle 1.6.0 发布说明

**已确定版本号，尚未发布到 NuGet.org。** 本版为现有 MVC 项目保留四个目标框架，核心包新增 .NET 8、9、10 支持，另提供六个可选包。已有 Swagger UI 项目可以只升级核心包。完整差异见[版本变更记录](../CHANGELOG.md)。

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

发布前请使用本地验收包源。核心包引用如下。已有引用时修改版本即可。使用集中包管理的项目在 `Directory.Packages.props` 更新对应版本。

```xml
<ItemGroup>
  <PackageReference Include="Bing.Extensions.Swashbuckle" Version="1.6.0" />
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
5. **从 1.5.4 升级**　内置 jQuery 从 3.3.1 更新至 3.7.1，旧文件名仍返回新版内容。使用代理缓存或自托管脚本的项目请按[升级清单](upgrade-guide.md#从-154-升级的检查清单)确认实际版本。

## 发布前验收

请从同一提交生成七个主包、五个符号包及 SHA-256 清单。按[干净环境复现步骤](clean-checkout.md)核对各框架的测试、消费项目和 API 兼容性，再按[维护者打包指南](upgrade-guide.md#维护者打包)执行离线复核及安装演练。核对远程 CI 时使用稳定版提交，保留 [RC 结果](release-notes-1.6.0-rc.1.md)作为历史记录。

.NET 公开 API 以 NuGet.org 上的 1.5.4 为对照。历史 OpenAPI 契约基线仍未批准，契约兼容性结果为 `NOT_RUN_NO_BASELINE`。发布后需从 NuGet.org 独立还原并验证七个包。
