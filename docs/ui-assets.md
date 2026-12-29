# 可选 UI 资源包

使用 PackageReference 时，在启动项目中同时引用适配包和对应的资源包。只使用一种界面时只需安装对应的一行。所有 Bing 包使用相同版本。

| 适配包 | 可选资源包 | 官方资源 |
| --- | --- | --- |
| Bing.Extensions.Swashbuckle.Knife4j | Bing.Extensions.Swashbuckle.Knife4j.Assets | Knife4j 4.5.0 |
| Bing.Extensions.Swashbuckle.Scalar | Bing.Extensions.Swashbuckle.Scalar.Assets | Scalar 1.86.1 |

资源包通过 MSBuild 将文件复制到构建和发布目录的 BingUI 子目录。部署时保留该目录及其中的许可文件。应用启动后从 AppContext.BaseDirectory 读取资源，无需访问 CDN、安装 Java 或 Node.js。使用自己的资源时可以省略对应资源包，在 UseKnife4j 或 UseScalar 中传入本地文件路径。

## 最小接入

```csharp
using Bing.Swashbuckle;
using Bing.Swashbuckle.Knife4j;
using Bing.Swashbuckle.Scalar;

// 继续沿用现有的 AddSwaggerEx 和文档授权配置。
app.UseSwaggerEx(options =>
{
    options.UseKnife4j();
    options.UseScalar();
});
```

.NET 8、9、10 均可同时启用三个界面。保留原 Swagger UI 入口，默认另外两个入口是 /swagger/resources/knife4j/ 和 /swagger/resources/scalar/。

## 常用配置及聚合

下例替换上面的注册。假定宿主已使用 AddSwaggerDocumentAggregation 注册 billing 服务、配置授权策略 SwaggerDocuments，并映射 /swagger/aggregation/{serviceId}。也可指定 MapSwaggerDocumentMerge 映射的本地合并文档路径。

```csharp
app.UseSwaggerEx(options =>
{
    options.ProjectName = "接口文档";
    options.AddAggregatedDocument("账单", "/swagger/aggregation/billing");
    options.DefaultDocumentName = "账单";
    options.UseKnife4j();
    options.UseScalar(configure: scalar =>
    {
        scalar.Theme = "purple";
        scalar.HideSearch = false;
        scalar.HideTestRequestButton = true;
    });
});
```

聚合路径从应用根目录计算，省略 PathBase。三个 UI 复用追加后的文档列表，默认分组移到首位，其他文档保留相对顺序。切换界面时优先保留手动选择。请使用唯一分组名。新增分组不会自动创建 HTTP 路由或授予访问权限。聚合端点仍由宿主策略单独授权。隐藏按钮只改变页面显示。

## 从源码构建资源包

仓库根目录下准备官方文件。示例使用 PowerShell。

```powershell
npm ci --prefix eng/scalar --ignore-scripts
$env:BING_SCALAR_SCRIPT = (Resolve-Path eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js).Path
$env:BING_KNIFE4J_JAR = Join-Path $env:TEMP 'knife4j-openapi3-ui-4.5.0.jar'
Invoke-WebRequest 'https://repo.maven.apache.org/maven2/com/github/xiaoymin/knife4j-openapi3-ui/4.5.0/knife4j-openapi3-ui-4.5.0.jar' -OutFile $env:BING_KNIFE4J_JAR
dotnet pack src/Bing.Extensions.Swashbuckle.Knife4j.Assets -c Release -o artifacts/ui-feed
dotnet pack src/Bing.Extensions.Swashbuckle.Scalar.Assets -c Release -o artifacts/ui-feed
```

两个项目打包前校验官方文件的 SHA-256。使用 [Knife4j Apache-2.0](https://github.com/xiaoymin/knife4j/blob/v4.5.0/LICENSE) 和 [Scalar MIT](https://github.com/scalar/scalar/blob/main/LICENSE) 许可，保留 JAR 内部第三方声明及 Scalar 的 THIRD_PARTY_NOTICES。资源包与适配包独立安装。生成完整候选清单时，先按上面的步骤准备两个环境变量，再按[升级指南](upgrade-guide.md)打包和校验。
