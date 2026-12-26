# MSBuild 构建集成

在 API 项目构建成功后导出文档，按需检查契约、生成 C# 和 TypeScript 客户端。默认关闭，设计时构建和多目标外层构建跳过。集成文件随仓库提供，核心 NuGet 包没有自动导入项或新增工具依赖。

## 运行示例

在仓库根目录使用 PowerShell 7、.NET 10 SDK、Node 22 和 npm 执行。仅导出时可省略 npm 安装和最后两个开关。

```powershell
npm ci --prefix eng/contract --ignore-scripts --no-fund
dotnet build samples/Bing.Samples.Api_v10 -c Release `
  -p:BingOpenApiOnBuild=true `
  -p:BingOpenApiCheck=true `
  -p:BingOpenApiGenerateClients=true
```

查看示例项目的 `obj/Release/net10.0/bing-openapi/`。其中 `openapi/` 是导出文件，`reports/summary.json` 是检查结果，`sdk/manifest.json` 列出生成和跳过的分组。客户端在 `sdk/csharp/` 和 `sdk/typescript/`。生成发生在编译之后，消费项目应在生成完成后再编译。

SDK 生成失败时，可在 `sdk/manifest.json` 的 [failure 字段](sdk-generation.md#定位生成失败)查看失败阶段、原因以及可定位的文档、操作和 Schema。契约检查失败会提前停止构建，此时查看 `reports/summary.json`。

## 接入其他项目

将本仓库固定在工程的 `tools/bing` 目录（例如使用固定提交的子模块），也可以只保留所需的 eng 文件并保持相对结构。在目标 csproj 的 `</Project>` 前添加以下内容，按项目位置调整路径。

```xml
<Import Project="../../tools/bing/eng/Bing.OpenApi.targets" />
```

- **API 项目**需要实现 `dotnet <宿主.dll> --export-openapi <目录>`。参考 [Program.cs](../samples/Bing.Samples.Api_v10/Program.cs) 和 [离线导出](document-delivery.md)，使用现有服务配置调用 `ExportSwaggerAsync`，写出 `openapi-*.json` 后退出。Minimal API 参考示例的 OfflineExportServer。目标直接调用编译产物，不再递归 build。未处理参数的 Web 宿主可能持续监听，请先确认导出分支能退出。
- **已有文档的项目**设置 `BingOpenApiInputDirectory`，无需启动宿主。可在 Import 前加入以下配置，再用 `dotnet build -p:BingOpenApiOnBuild=true` 执行。目录中只放需要处理的 JSON 文档。生成器接受 OpenAPI 3.0、[已验证的 3.1 子集](sdk-generation.md#openapi-31-支持范围) 和 Swagger 2.0。

```xml
<PropertyGroup>
  <BingOpenApiInputDirectory>../contracts/current</BingOpenApiInputDirectory>
  <BingOpenApiOutputDirectory>obj/clients/$(Configuration)/$(TargetFramework)</BingOpenApiOutputDirectory>
  <BingOpenApiCheck>true</BingOpenApiCheck>
  <BingOpenApiGenerateClients>true</BingOpenApiGenerateClients>
</PropertyGroup>
```

路径相对 csproj 或使用绝对路径。输出默认为 `$(IntermediateOutputPath)bing-openapi`，请使用独占目录，多个项目或目标框架不要共用。宿主导出前清除该目录下 openapi 子目录内上轮的 openapi-* JSON、YAML、Markdown 和 HTML。外部输入目录不执行清理。生成器成功时替换 sdk 下的 csharp、typescript、configuration。失败时先前的报告或客户端可能仍存在，流水线只应使用本次成功构建的产物。

## 从已有 JSON 构建离线文档

在已经导入目标的项目中使用以下配置。只生成 HTML 和 Markdown 时只需 .NET 10 SDK，不要求项目提供导出入口。

```xml
<PropertyGroup>
  <BingOpenApiOnBuild>true</BingOpenApiOnBuild>
  <BingOpenApiInputDirectory>../contracts/current</BingOpenApiInputDirectory>
  <BingOpenApiRenderOffline>true</BingOpenApiRenderOffline>
  <BingOpenApiOfflinePreset>Reading</BingOpenApiOfflinePreset>
</PropertyGroup>
```

输入支持 OpenAPI 3.0、3.1 与 Swagger 2.0。默认预设为 `Full`。输出在 `$(BingOpenApiOutputDirectory)/offline/`，沿用 JSON 的文件主名。目录中所有 JSON 都能成功渲染后才开始写文件。只覆盖同名文件，分组移除时应使用新的交付目录或按本次输出清单收集。参见[文件交付规则](document-delivery.md#从已有-json-生成离线文档)。

不设 `BingOpenApiInputDirectory` 时使用宿主导出的 JSON。三项可选步骤依次为契约检查、离线渲染和 SDK 生成，任一步失败都会阻止后续步骤。3.1 文档可独立开启客户端生成，预检查失败时请查看 `sdk/manifest.json`。只复制部分工具文件时，需保留 `eng/openapi-offline/` 和 `src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/Export/` 中的 `SwaggerJsonExport.cs`、`SwaggerOfflineRenderer.cs`，保持相对路径不变。

## 工具和失败行为

- `BingOpenApiCheck=true` 使用 eng/contract 中锁定的 Spectral 6.17.0。在工具仓库运行上面的 npm ci。未指定基线时报告为 `NOT_RUN_NO_BASELINE`，只验证当前文档。
- 仅在已有批准基线时指定 `BingOpenApiBaseline` 目录。此属性自动启用检查，使用工具仓库的 `eng/contract/install-tools.ps1` 预装 oasdiff 1.34.1。缺失基线会中止构建。目标不会创建或批准基线。
- `BingOpenApiGenerateClients=true` 调用 [generate-clients.ps1](../eng/generate-clients.ps1)。单独复制构建工具时，保留 `eng/Bing.OpenApi.targets`、`eng/generate-clients.ps1` 和 `eng/sdk/` 下的 `ConvertTo-SdkInput.ps1`、`ConvertTo-Sdk31Input.ps1`、`ConvertTo-SdkInheritedResponses.ps1`、`templates/` 与 `client.nswag.json`。三个脚本会在生成器启动时一起加载。首次运行会在工具仓库 artifacts/tools 安装 NSwag.ConsoleCore 14.7.1。需要工具目录写权限和可用的 NuGet 源。详见 [SDK 生成指南](sdk-generation.md)。
- 宿主导出失败、没有新 JSON、检查或生成命令失败都会使构建失败。检查失败时不会启动生成器。

## 回归验证

在完成上面的工具准备后运行以下命令。测试会在 artifacts 中创建独立项目，实际编译两种客户端。

```powershell
npm ci --prefix tests/SdkConsumer.TypeScript --ignore-scripts --no-fund
node --test tests/msbuild/build.test.cjs
```
