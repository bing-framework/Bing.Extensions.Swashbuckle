# 注释聚合、离线导出和契约检查

本批能力默认显式开启，兼容现有五个目标框架。核心 NuGet 依赖和版本号不变。完整示例见 `samples/Bing.Samples.Api_v10`，跨程序集契约在 `samples/Bing.Samples.Contracts`。

## XML 注释聚合

在应用和 DTO 程序集的项目文件中启用 `<GenerateDocumentationFile>true</GenerateDocumentationFile>`，确保 XML 随程序集部署，然后在 `AddSwaggerGen` 或 `AddSwaggerEx` 的 `AddSwaggerGenAction` 中注册：

```csharp
services.AddSwaggerGen(options => options.IncludeXmlCommentsFromAssemblies(xml =>
{
    xml.Assemblies.Add(typeof(Program).Assembly);
    xml.Assemblies.Add(typeof(MyDto).Assembly);
    // xml.XmlPaths.Add("/path/to/additional-comments.xml");
    xml.IncludeControllerComments = true;
}));
```

只加载显式指定程序集的相邻 XML 和 `XmlPaths` 文件，不扫描进程全部程序集。显式路径优先于程序集相邻文件；同优先级按注册顺序取第一个同名 member。应用局部注释优先于继承来源。缺失 XML 默认报错；可设置 `IgnoreMissingFiles=true` 跳过缺文件，但不会忽略 inheritdoc 的缺失目标或格式错误。

默认解析成员级 `<inheritdoc/>` 和 `<inheritdoc cref="..."/>`。无 cref 时需要注册对应程序集以取得反射成员信息，先查基类，再按接口名称 Ordinal 顺序查找；可以用 cref 明确选择接口。实现方法参数改名时按反射声明位置匹配；仅有 XML 时按参数名合并。不同响应状态码分别保留，本地相同状态码说明优先。

支持类/接口、方法、属性的常用继承场景；只在显式 inheritdoc 处继承。它不是 Sandcastle 的完整替代品：不支持嵌套 inheritdoc、`path`/`select` XPath 或任意选择语法，这些用法会报告文件和成员位置。循环和找不到的目标同样报错；相关目标 XML 必须一起注册。需要完全沿用原 XML 行为时设置 `ResolveInheritdoc=false`，或继续使用原生 `IncludeXmlComments`。

聚合结果交给 Swashbuckle 原有 XML 过滤器，不改变它对 `$ref`、响应说明、参数说明的语义。不需要 `AddSwaggerEx`。隐式继承依赖反射元数据；单文件部署、裁剪部署应显式提供 XML，并保留相关反射元数据或使用 cref。

## 离线导出

应用完成路由映射、ApiExplorer 初始化后调用：

```csharp
await app.Services.ExportSwaggerAsync(export =>
{
    export.OutputDirectory = "artifacts/openapi";
    // 留空则读取 SwaggerGeneratorOptions 中注册的所有文档名。
    export.DocumentNames.Add("v1");
    export.Formats = SwaggerExportFormat.All;
    export.TransformDocument = (_, document) => document.Servers = new List<OpenApiServer>
    {
        new() { Url = "https://api.example.com" }
    };
});
```

也可选 `Json | Yaml`、`Markdown` 或 `Html`。返回值是生成文件的绝对路径列表。文件名使用 `openapi-` 前缀和转义后的文档名，按文档名 Ordinal 排序；拒绝大小写冲突的名称以便跨平台交付。

默认导出 OpenAPI 3；`SerializeAsV2=true` 导出 Swagger 2，多示例沿用 Single 规则：优先 `default`，否则按名称 Ordinal 取首项，并通过日志记录省略。UInt64 大整数在 JSON/YAML 中仍为精确数字，枚举扩展及示例都保留。

Swagger 2 没有原生 HTTP Bearer 类型：导出器将它映射成名为 `Authorization` 的 header API Key，并记录说明和日志；客户端需填写完整 `Bearer <token>`。HTTP Basic、Header/Query API Key 与单一 OAuth flow 可直接输出。Cookie API Key、OIDC、其他 HTTP 方案或多个 OAuth flows 无法直接表示，会明确报出文档与方案名称；请用 `TransformDocument` 显式选择兼容方案/单个 flow，或保留 OpenAPI 3。

导出优先使用 `IAsyncSwaggerProvider`，否则使用同步 Provider；在独立 DI scope 中解析服务，并在修改前克隆文档。Host/BasePath 可显式传入。**Provider 导出不执行 HTTP `PreSerializeFilters`，也不使用浏览器登录态。** 需将交付专用 Server、URL 或脱敏操作放入 `TransformDocument`。该回调只改本次副本。输出文件包含业务文档本身配置的示例，请选用适合交付的数据。

所有文档生成与格式转换成功后才写文件，生成失败不覆盖旧产物。写入成功会覆盖本次同名文件，不删除目录其他内容；需要避免旧分组残留时请使用新的输出目录。取消和 IO 故障可能留下已写文件，整个目录不是事务提交；取消无法中断不支持 CancellationToken 的 Provider 内部生成。

### 构建后批量导出示例

```powershell
./eng/export-documents.ps1 -OutputDirectory artifacts/openapi
./eng/export-documents.ps1 -OutputDirectory artifacts/swagger2 -Swagger2
```

脚本构建 .NET 10 示例，导出 Demo、Minimal、NoGroup 的 v1/v2，共六份文档、每份四种格式。示例应用的 `--export-openapi <directory>` 模式使用不监听网络的 `OfflineExportServer`：正常启动宿主以初始化 Minimal API 元数据，然后导出并停止。导出库本身不会启动宿主，也不会为其他应用猜测启动方式。宿主启动的后台服务仍按该宿主自身配置运行。

HTML 是独立只读页面，直接打开文件即可使用，无 CDN、脚本、登录会话和 Token 存储。提供接口目录、请求/响应及示例定义、完整模型和安全声明；不支持 Try it out。Markdown 保留相同数据，JSON/YAML 用于工具链。Word/PDF 不在本批范围。

## 本地契约门禁

工具独立于 NuGet 包：固定 [Spectral CLI 6.17.0](https://github.com/stoplightio/spectral/releases/tag/v6.17.0) 和 [oasdiff 1.34.1](https://github.com/oasdiff/oasdiff/releases/tag/v1.34.1)。需要 Node 22、PowerShell 7；安装时联网获取 npm 锁定依赖和官方二进制，并验证发布归档校验和。规范检查在本机执行，不上传文档到 SaaS。输入建议使用自包含导出文档；外部 `$ref` 按工具自己的解析规则处理。

```powershell
./eng/contract/install-tools.ps1
node eng/contract/check.cjs --current artifacts/openapi --output artifacts/contracts

# 基线必须是维护者已经批准并单独保存的文档，而非当前输出的副本。
node eng/contract/check.cjs --baseline contracts/baseline --current artifacts/openapi --output artifacts/contracts
node --test tests/contract/contract.test.cjs
```

单文件模式接受 JSON/YAML；目录模式选择顶层 `.json`，按同文件名逐份比较，避免重复检查伴生 YAML。新增文档也执行 lint；删除整个基线文档视为破坏性变更。报告目录必须与输入目录分开。

阻断规则涵盖 OpenAPI Schema、示例有效性、未定义安全方案、缺失/重复 operationId、参数重复、路径参数及成功响应等。联系信息、许可证、标签顺序等风格规则未作为本批阻断条件。oasdiff 使用 `breaking --fail-on ERR`，其 WARN/INFO 仍保存在报告但不阻断；规则语义详见[官方破坏性变更文档](https://github.com/oasdiff/oasdiff/blob/main/docs/BREAKING-CHANGES.md)。这不是业务语义兼容性的证明。

结果写入 `summary.json`、`lint-N.json`、`breaking-N.json`。退出码 0 为本次选定门禁通过，1 为检测失败，2 为工具或输入错误。没有基线时 `compatibility=NOT_RUN_NO_BASELINE`，仅表示 lint 完成；工具错误记录 `TOOL_ERROR`/`NOT_COMPLETED`，不复用旧成功结论。检查工具不会修改或创建批准基线。

工作流 `contracts` job 会构建、导出、运行固定正反样本与 lint；只有仓库提供 `contracts/baseline` 时才比较示例真实契约。首次采用本工具链没有批准基线，CI 会明确标记跳过兼容性比较。业务应用应保存自己批准的基线并为其配置相同命令。固定样本只验证检查工具确实能发现破坏性变化，不充当业务 API 基线。

## 验证与边界

核心测试覆盖 XML 聚合、继承、诊断，导出格式/精度/副本隔离/失败/取消与同步异步 Provider。固定契约样本覆盖文档兼容修改、接口删除、必填字段增加、枚举收窄、无效授权声明、整份文档删除和工具失败。

浏览器脚本：`node tests/browser/offline.cjs artifacts/openapi <证据目录>`，断网状态下打开全部 HTML，验证目录、完整文档展开、桌面和手机布局及零网络资源请求。JSON/YAML 的数字精度直接检查输出；不能以 JavaScript 检查器对大整数的解释代替精度验证。

原认证/Token/缓存算法未修改，未受影响的第一批证据复用。外部 GitHub Actions 执行、.NET 5 运行时检查单独记录，不通过重复本地现代框架测试替代。
