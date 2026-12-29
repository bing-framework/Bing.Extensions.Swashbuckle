# 升级与部署指南

## 1.6.1 升级准备

参见 [1.6.1 发布说明](release-notes-1.6.1.md)。使用本地候选包时统一升级各模块，清除代理缓存的旧页面和脚本。正式发布前请使用本地包源验证。

从 1.5.4 升级时，先更新核心包，再按需安装同版本的 FluentValidation、Scalar、Knife4j 或 Aggregation。已有 Swagger UI 和显式文件路径可继续使用。改用无参 UseKnife4j 或 UseScalar 时，在启动项目加装同版本的对应 .Assets 包，保留发布目录中的 BingUI 文件夹。参见[1.6.0 兼容矩阵](release-notes-1.6.0.md#选择安装内容)和[版本变更记录](../CHANGELOG.md)。

## 从 1.5.4 升级的检查清单

### 升级前

- [ ] 确认 Swagger UI 使用的 jQuery 来源。NuGet.org 上的 1.5.4 核心包在四个框架中均嵌入 jQuery 3.3.1，属于 [CVE-2019-11358](https://github.com/advisories/GHSA-6c3j-c64m-qhgq) 的受影响版本。另行托管的脚本需单独更新。
- [ ] 保留旧部署产物、依赖锁定文件、配置和正在使用的生成客户端。导出各分组和版本的现网文档，记录业务方确认的对照版本。
- [ ] 检查直接引用的 Swashbuckle、OpenAPI 和 Versioning 包。先在原目标框架重新编译自定义过滤器，再决定是否迁移到 net10.0。
- [ ] 盘点依赖旧 Cookie、GET 退出、共享 Token 或隐式安全方案的集成。确认切换时用户可重新登录和授权。

### 升级后

- [ ] 在浏览器网络面板检查 Swagger UI 加载的脚本。内置资源 `jquery-3.7.1.min.js` 和兼容别名 `jquery-3.3.1.min.js` 都应返回以 `/*! jQuery v3.7.1` 开头的相同内容。若仍返回旧版，请核对部署的核心程序集，并刷新代理或 CDN 中对应资源的缓存。
- [ ] 启动应用，逐组读取文档。核对路径、HTTP 方法、`operationId`、枚举值、上传字段、授权和响应模型。检查 v1 的弃用标记未出现在仍受支持的 v2 操作上。
- [ ] 分别验证匿名访问、登录、授权不足和退出。使用独立账号时，确认退出后旧 Cookie 访问文档返回 401。宿主模式通过宿主的退出流程验证。
- [ ] 如果生成客户端，在独立目录重新生成并编译，验证上传、多态响应及非成功响应。MSBuild 接入项目按[接入清单](msbuild.md)同步脚本与模板。
- [ ] 只有已有批准基线时才进行正式历史比较。未批准时保留 `NOT_RUN_NO_BASELINE`，可先执行 lint 和 HTTP/导出一致性检查。不要把新导出自动批准为基线。

### SourceLink 与符号包

五个代码包只在自身构建时引用 `DotNetCore.SourceLink.Environment`。升级后，应用不再通过 Bing 包获得该工具或自动开启符号打包。需要发布自身符号包的项目请显式配置 `IncludeSymbols` 和 `SymbolPackageFormat`。Bing 库仍分别生成对应的 `.snupkg`。

### 需要回滚时

若关键路由、授权行为或客户端解析不符合预期，恢复上一版应用、配置及配套客户端。使用新可选包或新构建目标的项目需同时撤回相关引用和导入。重新验证文档登录与业务授权，不依赖不同版本间复用 Cookie 或 Token。

## 维护者打包

请在干净的 Git 工作区生成候选包。打包、离线复核和发布时都会核对主包与符号包内的 ID、版本和 Git 提交，提交必须与当前 HEAD 一致。脚本按项目声明逐个检查各框架的 DLL、XML 和 PDB，同时核对资源包内的资源、许可文件及构建脚本。文件缺失或为空时会停止，即使清单哈希匹配。复核历史产物时请先使用对应提交的独立工作区。先按[资源包指南](ui-assets.md#从源码构建资源包)准备 BING_KNIFE4J_JAR 和 BING_SCALAR_SCRIPT。在仓库根目录使用 PowerShell 7 运行 `Publish.bat`，默认将七个主包和五个符号包写入 `artifacts/packages`，并生成 `candidate-<版本>.json` 记录十二个文件的 SHA-256。运行 `./eng/pack-candidate.ps1 -VerifyOnly` 可离线复核，不上传。验收后保留整套文件。再次打包会更新同版本清单，需重新确认产物。

打包、复核、归档和发布都会检查实际交付的 NuGet 依赖组。FluentValidation、Scalar 和 Knife4j 必须为各目标框架声明与适配包同版的核心依赖。核心包的 Swashbuckle、Swagger UI 和 OpenAPI Readers 版本按[验收矩阵](../eng/swashbuckle-versions.json)检查。矩阵中 `ui` 为 `null` 表示由 Swashbuckle 间接引入同版 UI。升级依赖时，先核对[项目版本配置](../asset/props/swashbuckle.props)，再更新验收矩阵。即使 SHA-256 清单匹配，依赖组错配仍会中止操作。

同一候选版本在本地重新打包后，已有 NuGet 缓存可能仍包含旧程序集。验证时使用独立目录，例如 `dotnet restore --packages <新的空目录>`，并在后续构建中使用 `--no-restore`。下方的消费验证脚本会自动隔离缓存。

验收后运行 `./eng/pack-candidate.ps1 -Archive`，在 `artifacts/packages` 下生成 `Bing.Extensions.Swashbuckle.<版本>-<提交前七位>.zip` 和同名的 `.zip.sha256` 文件。归档只读取已复核的十二个包及清单，不重新构建或上传。对同一批文件重复归档时，文件时间戳变化不会影响 ZIP 校验值。可选模块 CI 也会把归档和校验文件附在 `optional-modules-evidence` 中。

正式发布前需确认版本及验收结果。显式传入 `-Publish` 时，脚本直接校验现有文件，任一文件缺失或内容变化都会终止发布。校验通过后，确认版本并输入 API 密钥才会向 nuget.org 依次推送七个包。

### 验证发布后的安装结果

保留发布提交的工作区及 `artifacts/packages` 中的原始包和清单。以下命令需要 PowerShell 7、Python 3.9+ 和仓库指定的 .NET SDK，在仓库根目录运行。两条命令都只验证，不上传。

| 时机 | 命令 | 通过标记 |
|---|---|---|
| 发布前演练 | `python eng/verify-published-packages.py --rehearse` | `REHEARSAL_PASS` |
| 七个包均可从 NuGet.org 安装后 | `python eng/verify-published-packages.py` | `PUBLISHED_PASS` |

演练从本地候选目录还原 Bing 包，其他依赖仍从 NuGet.org 下载。正式验证仅使用 NuGet.org，使用独立缓存锁定当前版本，核对包来源和内容，并用 `dotnet nuget verify --all` 验证签名。仓库签名文件不参与包内业务文件的逐字节比较。若某个包尚未可用，验证会停止，不使用旧版本或本地候选代替。

两个模式都在 .NET 10 下构建并运行可选模块和 FluentValidation 消费项目，逐项目核对还原后的 Swashbuckle、Swagger、SwaggerGen、Swagger UI、OpenAPI 和 Readers 版本，并检查 UI 资源及许可文件是否复制到构建输出。每次运行会打印独立的 `artifacts/consumption-*` 目录。成功后查看 `result.json` 中的版本、提交、来源、包哈希、`dependencies` 和状态，HTTP 检查明细见 `consumer-result.json`。CI 只运行发布前演练。

## 重新生成客户端后的错误处理

使用本仓库的通用 SDK 工具重新生成 TypeScript 客户端后，直接捕获 `SdkError` 等业务对象的代码需要迁移。先用生成模块的 `error instanceof ApiException` 判断异常，再按 `error.status` 分支，检查 `error.result` 的字段或子类后读取业务数据。解析失败时可查看 `error.response` 和 `error.cause`。网络异常和取消仍按原有方式处理。

C# 通过 `ApiException<T>.Result` 读取已经解析的错误模型，原始响应正文和解析异常分别保留在 `Response` 和 `InnerException`。迁移示例见 [HTTP 错误响应](sdk-generation.md#http-错误响应)。

## XML、离线导出与契约检查

- XML 注释聚合、离线导出和契约门禁均为显式启用，不改变已有认证、Token 存储与缓存行为。
- `IncludeXmlCommentsFromAssemblies` 默认要求相关 XML 存在，并严格诊断 inheritdoc 缺目标与循环；程序集须启用 XML 文档生成并随应用交付。原 `IncludeXmlComments` 仍可使用。
- `ExportSwaggerAsync` 默认生成四种格式，Swagger 2 会降级为单示例；HTTP `PreSerializeFilters` 不参与导出，交付用 URL 等修改放入 `TransformDocument`。
- 契约门禁要求稳定且唯一的 `operationId`；示例 Controller 已设置路由名称。维护者需要自己批准契约基线，工具不会自动更新基线。

完整用法与限制见[文档交付指南](document-delivery.md)。

## 授权映射、示例与 Minimal API

- `ShowAuthorizeInfo()` 推导更严格：无参数入口只在唯一方案时自动选择。多个方案配置 `DefaultSecurityScheme`、`AuthenticationSchemeMappings` 或 `RequirementsSelector`；未定义或歧义方案会报出具体接口。Policy 与 OAuth scopes 分离，通过 `MapPolicyScopes` 明确映射。`AllowAnonymous` 覆盖全局 security，已有操作声明和 401/403 保留。
- `ShowEnumMetadata()` 可独立启用，按序列化契约生成机器可读名称/描述。别名只保留声明顺序第一项；字符串转换器行为沿用宿主。UInt64 大整数以无损数字写入和恢复；不向文档暴露内部标记。
- `AddSwaggerExamples` 注册 DTO 默认或操作专用 Provider，`EnableExamples` 启用生成。请求/响应特性分别为 `SwaggerRequestExample` / `SwaggerResponseExample`。每次生成建立一个作用域；缓存命中不会重新执行 Provider。所有 Provider 放入一次注册回调中。
- Swagger 2 使用 `SwaggerExamplesMode.Single`，优先 `default`，否则按名称 Ordinal 排序取第一项。`UseSwaggerEx` 会在 Swagger 2 输出前降级命名示例；直接使用 `UseSwagger` 时应显式选择 Single。省略的示例有日志说明。
- Token v3 键不读取旧记录。**升级后需重新输入 API Token**，新旧配置入口默认按文档隔离。同名方案不会跨文档自动共享；只有显式 `ShareBetweenDocuments = true` 才共用 UI 路径下的记录。Session 模式完全不访问 localStorage。
- .NET 6 基础 Minimal API 使用显式结果元数据、手动表单读取，保留旧 Versioning 包；完整版本路由与 TypedResults 验收范围为 .NET 10。`WithSwaggerApiGroup` 同时支持 Controller/Minimal API 混合文档，MVC 包装不会改写 Minimal API 结果。

本次复查修复：多示例匹配支持路由约束、可选参数和复合路径；未提供 CLR 类型的响应保留声明并跳过默认 Provider，显式 Provider 仍可提供示例。OAuth2 使用专用授权动作保存和恢复 token 与选中 flow，切换文档后迟到的 token 响应不会写入新文档。Minimal API 示例的上传返回命名 DTO；使用 `TypedResults` 暴露响应模型时，请采用合法且稳定的 Schema 名称，匿名类型默认名称可能无法通过 OpenAPI 读取器校验。

完整配置及可运行示例见 [README](../README.md#授权文档映射)，本批独立证据见 [batch-a-status.md](batch-a-status.md)。此前修复证据保留在原状态清单中。

## OAuth 存储安全修复

OAuth 授权状态改为按白名单持久化：保留方案/选中 flow、scopes、clientId 和标准 Token 字段（`access_token`、`token_type`、`expires_in`、`expires_at`、`scope`、`refresh_token`、`id_token`）。不会保存换取 Token 的 clientSecret、用户名/密码、授权码、PKCE verifier 或自定义 Token 响应字段；页面内授权请求仍可使用用户本次输入的凭据。

保持现有 v3 存储键。加载插件时清理所选存储中当前 UI 路径、已配置方案的 OAuth 记录，包括未选中的文档；删除原始凭据后，兼容的已有 Token 和选中 flow 可继续恢复。其他 UI 路径与非托管方案不受本插件管理；Session 模式不会访问或清理 localStorage。v1/v2 等无文档归属的旧记录仍不恢复。

Logout 会按方案作废退出前已发起的 OAuth token 请求及授权弹窗结果；迟到结果不能重新授权或重建存储记录。其他方案的请求继续工作，退出后主动发起的新授权可以正常完成。此行为针对 Swagger UI 的业务 API 授权，与 Swagger 文档登录 Cookie 的服务端会话撤销分开。

修复范围与本地验证见 [oauth-security-fixes.md](oauth-security-fixes.md)。

## 目标框架与 API Versioning

| 目标框架 | API Versioning ApiExplorer 包和 API |
| --- | --- |
| `netstandard2.0` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 4.1.0 |
| `netcoreapp3.1` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 4.2.0 |
| `net5.0`、`net6.0`、`net8.0`、`net9.0` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 5.0.0 |
| `net10.0` | `Asp.Versioning.Mvc.ApiExplorer` 10.2.1，命名空间为 `Asp.Versioning` |

新增加的 .NET 8 和 9 资产沿用原先消费 .NET 6 资产时的版本注册方式，避免改变项目的命名空间和分组配置。除 .NET 10 外，上表目标均使用以下注册方式。

```csharp
services.AddApiVersioning(options =>
{
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
});
services.AddVersionedApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

services.AddSwaggerEx(options => options.EnableApiVersion = true);
```

在 `net10.0` 中使用 `Asp.Versioning.Mvc.ApiExplorer` 的 builder API：

```csharp
using Asp.Versioning;

builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new Asp.Versioning.ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

builder.Services.AddSwaggerEx(options => options.EnableApiVersion = true);
```

不要在同一个目标框架中混用两套 API。`net10.0` 的完整分组、版本、安全方案和登录配置见 [Bing.Samples.Api_v10](../samples/Bing.Samples.Api_v10/Program.cs)。

### Swagger UI 组件版本

同一个核心包为七个目标框架提供独立的程序集、XML 注释和 NuGet 依赖组。以下为没有其他直接引用时的默认还原结果。选择依据是项目的目标框架，构建机安装的 SDK 版本不会把旧目标切换到新版依赖。

| 目标框架 | Swashbuckle.AspNetCore / SwaggerGen | Swashbuckle.AspNetCore.SwaggerUI | 本地 Swagger UI | UseCdn() 默认版本 |
| --- | --- | --- | --- | --- |
| netstandard2.0、netcoreapp3.1、net5.0、net6.0 | 7.3.2 | 7.3.2 | 5.20.1 | 5.22.0 |
| net8.0、net9.0 | 8.1.4 | 10.3.1 | 5.33.3 | 5.33.3 |
| net10.0 | 8.1.4 | 11.0.1 | 5.34.1 | 5.34.1 |

多数项目只需引用 `Bing.Extensions.Swashbuckle`。若宿主已有直接引用或集中版本管理，移除低于表中版本的覆盖，或按目标分别调整。生成器和 SwaggerUI 子包独立选版。不要把 SwaggerUI 的 10.x 或 11.x 版本号套到元包上，核心仍使用 Microsoft.OpenApi 1.x。

.NET 8、9、10 也验证了宿主显式选择 Swashbuckle 9.0.6 的用法。下面的多目标项目只为 .NET 9 选择该版本，.NET 6 和 .NET 10 沿用各自的默认值。

```xml
<PropertyGroup>
  <TargetFrameworks>net6.0;net9.0;net10.0</TargetFrameworks>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Bing.Extensions.Swashbuckle" Version="1.6.1" />
  <PackageReference Include="Swashbuckle.AspNetCore" Version="9.0.6"
                    Condition="'$(TargetFramework)' == 'net9.0'" />
</ItemGroup>
```

选用 9.0.6 时，宿主若调用了 `SwaggerOptions.SerializeAsV2 = true`，请改用 `SwaggerOptions.OpenApiVersion = Microsoft.OpenApi.OpenApiSpecVersion.OpenApi2_0`。自定义类型解析器改用 `DataContract.ForPrimitive` 的 `jsonConverter` 参数。保留旧接口的项目可以使用默认的 8.1.4。上述差异只影响上游接口，本库离线导出的 `SerializeAsV2` 选项不变。

使用集中包管理时，参照[可运行的 Directory.Packages.props](../tests/CentralPackageConsumer/Directory.Packages.props)，在项目中仅声明包名。示例为 .NET 8、10 选择 8.1.4，为 .NET 9 选择 9.0.6。若还原报 `NU1605`，请同时核对项目的直接引用、`VersionOverride` 和集中版本配置。移除不需要的旧引用，或按表分别更新生成器和 UI 子包。无需在宿主中安装两份生成器。

.NET 8、9、10 的默认本地 OAuth 回调还会请求同目录的 `oauth2-redirect.js`，反向代理应同时转发 HTML 和脚本。严格 CSP 模式仍使用 `resources/csp-oauth2.js`。

升级后请重新编译一次调用 `UseCdn()` 的项目，以移除旧编译器写入的固定版本。此后省略版本时，运行时加载的扩展程序集决定默认值。显式传入的 `version` 始终优先。旧框架保留原有 CDN 5.22.0，本地资源受上游依赖限制为 5.20.1。需要逐字节复用本地资源时，请使用本地模式。

Swashbuckle 7.3.2 的 netstandard Swagger UI 资产调用旧 `IHostingEnvironment` 静态中间件构造函数，无法直接在 3.1/5 运行。本库的 `UseSwaggerEx` 在这两个目标下使用 `LegacySwaggerUI` 适配，继续使用 7.3.2 的嵌入模板、脚本和公开 UI 配置，通过当前框架注册静态文件中间件；现代目标仍使用原 UI 中间件。单独绕过 `UseSwaggerEx` 调用上游 `UseSwaggerUI` 不受此适配保护。

请将文档生成配置和缓存开关放在 `AddSwaggerEx`。保留 `UseSwaggerEx` 回调，但如果生成器已提前解析，修改分组、版本、枚举、响应包装或 `AddSwaggerGenAction` 会抛出明确异常；修改 `EnableCached` 必须回到服务注册阶段。UI 与请求管道配置仍可使用 `UseSwaggerEx`。

## 文档登录行为

默认使用独立账号模式。`SwaggerAuthorizations` 至少配置一个账号时启用文档登录，使用命名方案 `Bing.Swashbuckle`。未登录的 Swagger UI 跳转到登录页，OpenAPI JSON/YAML 路由返回 401。宿主默认认证方案与业务 API 授权保持独立。

若已有 SSO，可设置 `Authorization.UseHostAuthorization = true` 并指定 `HostAuthenticationScheme`，按需设置 `HostPolicy`。此时 UI 发起宿主 Challenge，文档未认证返回 401，策略不满足返回 403。退出由宿主处理，独立文档退出入口返回 405。详见[宿主授权与共享会话](enterprise-authorization.md)。

以下登录表单、限流和 Cookie 行为仅适用于独立账号模式。

登录页 GET 会建立防伪 Cookie 并输出 `__RequestVerificationToken` 隐藏字段。登录 POST 必须携带这个字段和浏览器收到的防伪 Cookie；缺失或无效时返回 400。错误账号密码返回 401。GET `/logout` 只显示包含防伪字段的确认表单；只有携带有效防伪令牌的 POST 才会登出并删除服务端会话。

401 页面保留用户名并清空密码，用户可以直接重试。默认按来源 IP 计算 5 分钟内的 5 次失败，随后锁定 5 分钟（429 + `Retry-After`）；成功登录清除此来源的失败计数。`Authorization.LoginFailureLimit`、`LoginFailureWindow`、`LoginLockoutDuration` 可调整，限制设为 0 可交由宿主处理。`MaxTrackedLoginClients` 默认 1024，达到容量时新来源暂时返回 429；这些状态仅在单个实例内生效。共享出口用户会共用计数，多实例或特殊网络场景应在网关配置适当策略。

认证日志事件为成功 1000、失败 1001、限流 1002、退出 1003、防伪拒绝 1004；不输出密码和凭据。反向代理需要按下文配置信任来源，限流读取 `RemoteIpAddress`，不会直接信任任意 `X-Forwarded-For`。

默认文档 Cookie 名为 `SWAGGER_AUTH_COOKIE`，HttpOnly、SameSite=Lax，`SecurePolicy=SameAsRequest`，绝对有效期为 8 小时且不滑动续期。未登录时无法通过 UI 或文档请求获得 Swagger 文档会话。旧版 Cookie 及 `SwaggerAuthorizationUser.Token` 不再作为文档登录凭据；部署新版后用户需要重新登录。Token 属性为兼容保留，不应再用于授权。

示例项目含本地演示账号默认值 `swagger` / `swagger-demo`，仅供本机启动示例。实际部署时请从环境变量、User Secrets 或密钥管理服务读取账号密码，不要复制示例默认值。

## 会话存储与多实例部署

默认 `MemorySwaggerAuthorizationSessionStore` 只在当前应用进程内保存票据；进程重启后旧 Cookie 对应的服务端会话不存在，因此用户需要重新登录。

多实例或需要跨重启保留会话的部署可自行实现公开接口 `ISwaggerAuthorizationSessionStore`，该接口继承 ASP.NET Core `ITicketStore`。在调用 `AddSwaggerEx` 前注册实现，避免默认的 `TryAddSingleton` 再次注册：

```csharp
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.Extensions.DependencyInjection;

static void AddSwaggerServices(
    IServiceCollection services,
    ISwaggerAuthorizationSessionStore sharedStore,
    string userName,
    string password)
{
    services.AddSingleton<ISwaggerAuthorizationSessionStore>(sharedStore);
    services.AddSwaggerEx(options =>
        options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser(userName, password)));
}
```

宿主提供的共享存储必须实现 `ITicketStore` 的 `StoreAsync`、`RetrieveAsync`、`RenewAsync` 和 `RemoveAsync`。它应按票据 `AuthenticationProperties.ExpiresUtc` 设置绝对过期，禁止滑动延长原始到期时间，并在 `RemoveAsync` 后立即拒绝已退出的票据。

所有实例还需共享 ASP.NET Core Data Protection key ring 和相同的 ApplicationName/保护配置，并使用相同的 Cookie 名称、认证方案和会话存储。只共享 Cookie 加密密钥而不共享票据存储，或只共享票据而不共享 key ring，都不足以让 Cookie 在其他实例上工作。

## 路由、PathBase 与反向代理

`RoutePrefix` 是 UI 路径，默认为 `swagger`。文档路由独立配置，默认匹配以下路径。

```text
swagger/{documentName}/swagger.{extension:regex(^(json|ya?ml)$)}
```

这个模板匹配 JSON、YAML 和 YML 文件。自定义文档路由要改 `SwaggerOptions.RouteTemplate`，认证中间件会按实际模板保护文档路由：

```csharp
builder.Services.AddSwaggerEx(options =>
{
    options.RoutePrefix = "docs";
    options.UseSwaggerAction = swagger =>
        swagger.RouteTemplate = "openapi/{documentName}.{extension:regex(^(json|ya?ml)$)}";
});
```

该例 UI 为 `/docs/index.html`，`v1` 文档为 `/openapi/v1.json`、`/openapi/v1.yaml` 或 `/openapi/v1.yml`。设置 `RoutePrefix = ""` 会把 UI 挂在 `/`，根路径、首页和 UI 资源仍受文档登录保护；确认它不会与宿主首页路由冲突。`UseInternalResources()` 和 `UseTranslate()` 会使用当前 UI 前缀下的相对 `resources` URL；自定义前缀时不需要把脚本路径写死为 `/swagger/resources`。

根前缀的 `index.js` 和配置的 `SwaggerDocumentUrlsPath` 同样受保护。文档授权执行模板约束，只匹配实际 GET 文档请求，类似 `.txt` 或业务 POST 不会被文档规则误拦截。只接受 YAML 的模板会生成 YAML UI 地址；模板还包含无法自动推导的必填参数时，通过 `SwaggerEndpoint` 手动指定地址。

若应用挂载于 `/tenant`，宿主或代理必须正确设置 `Request.PathBase`，Swagger UI 资源与登录跳转才能带上该前缀。反向代理终止 TLS 时，需在 `UseSwaggerEx` 之前执行 `UseForwardedHeaders`，让 `SameAsRequest` 能读取原始 HTTPS 协议。只信任已配置的代理或网段：

```csharp
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

var forwardedHeaders = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeaders.KnownProxies.Add(IPAddress.Parse("10.0.0.10"));

app.UseForwardedHeaders(forwardedHeaders);
app.UsePathBase("/tenant"); // 仅当应用收到的 Request.Path 仍含此前缀时使用
app.UseSwaggerEx();
```

不要为了方便清空 `KnownProxies`/`KnownNetworks` 并接受任意来源的 forwarded headers。若代理已剥除前缀，需用与代理映射一致的宿主配置设置 `PathBase`，不能假设 `UseForwardedHeaders` 会自动处理 `X-Forwarded-Prefix`。

## API Token 存储

Swagger 登录 Cookie 只控制是否能读取 UI 和 OpenAPI 文档；`UseTokenStorage` 保存的是 Swagger UI 中为业务 API 输入的 Bearer/API Key 状态，两者分开管理。

`UseTokenStorage("Bearer", WebCacheType.Session)` 只读写 `sessionStorage`，每个标签页使用自己的会话存储；`WebCacheType.Local` 只读写 `localStorage`，会跨浏览器重启保留。该功能需启用自定义首页，且名称必须与 `AddSecurityDefinition` 的名称一致。新版不会恢复旧版本的 localStorage 授权数据；用户需要在 UI 重新授权。现有 `requestInterceptor`、Swagger UI 插件和异步 `onComplete` 回调会保留。宿主仍负责业务 API Token 的签发、验证与撤销。

## 文档缓存

用 `SwaggerExOptions.EnableCached = true` 启用缓存。若宿主直接使用 Swashbuckle 注册，需在 `AddSwaggerGen` 后调用 `AddSwaggerCaching()`。同步和异步生成器共享同一缓存，缓存状态限定于各自 DI 容器；键包括文档名、Host、BasePath 和 ApiExplorer 版本。生成结果保存为 OpenAPI 3 JSON 快照，命中时反序列化为独立文档对象，因此 `PreSerializeFilters` 的请求级修改不会泄漏到其他请求。

`AddSwaggerCaching(options => ...)` 可配置 `Capacity`（默认 256 个已完成快照）和 `EntryLifetime`（生成后默认绝对 30 分钟）。超出容量淘汰最久未访问项，ApiExplorer 新版本移除旧版本；正在生成的不同键不受此容量淘汰，仍由宿主控制请求并发。失效由访问触发，未设置后台清扫定时器。

从 DI 取得 `ISwaggerDocumentCache`，调用 `Invalidate(documentName)` 清除该文档全部变体，或 `Clear()` 清除当前应用缓存。已经开始的请求可以完成，但不会重新填回已删除的条目；失败结果不缓存。配置示例见 [README 文档缓存](../README.md#文档缓存)。

不要使用该缓存提供按当前用户、租户或请求数据变化的文档。它有 JSON 序列化和还原成本，小型文档不保证比直接生成更快，请在有代表性的文档和流量下测量。

## 依赖版本与验证

F07 以独立可选包 `Bing.Extensions.Swashbuckle.FluentValidation` 交付。核心包不依赖 FluentValidation。适配包使用 FV 11.12.0 编译，旧目标限制 FV 11，.NET 8、9、10 已验证 FV 11.12.0 和 12.2.0。如果出现 `NU1608`，请检查实际目标框架、适配器版本和宿主固定的 FV 主版本。安装后需显式映射模型或操作，宿主继续负责 `ValidateAsync` 与真实错误响应。

默认不推导 `required`，具名 RuleSet 默认不包含未命名规则；文档选择必须与运行时一致。投影会生成操作专属请求 Schema，SDK 请求类型名可能变化。文档生成依赖必须支持同步释放。正则和子验证器均受公开元数据限制，需使用明确的静态映射；配置、诊断和 NSwag 的 UInt64 枚举限制见 [FluentValidation 接入指南](fluentvalidation.md)。

同时修复 net6 Swagger UI 对多方案 Token 配置数组的序列化兼容性，插件会解析编码后的方案列表并继续兼容原数组格式，存储键和授权状态行为不变。

SDK 工具以仓库脚本交付。.NET 10 示例的 Echo/Upload 改用具名响应 DTO，保持 JSON 字段，并新增分页、可空和错误响应端点。客户端凭据由调用应用提供。工具版本、可选表单模板、TypeScript 错误与大整数边界见 [SDK 生成指南](sdk-generation.md)。

核心依赖从 1.5.4 的 Swashbuckle.AspNetCore 6.4.0 升级至[各目标对应的版本](#swagger-ui-组件版本)，保留 OpenAPI 1.x 对象模型。Microsoft.OpenApi.Readers 使用 1.6.30，相关依赖修复见 [GHSA-7pxr-59rr-hqj2](https://github.com/advisories/GHSA-7pxr-59rr-hqj2)。

构建、.NET 6/8/9/10 测试、Node 授权存储测试、NuGet audit、pack 和 package consumer 命令见 [README 本地验证](../README.md#本地验证)。CI 配置见 `.github/workflows/verify.yml`，结果以实际运行记录为准。

可重复浏览器回归位于 `tests/browser`，使用固定 Playwright 版本和 npm lockfile，CI 在独立 Chromium 作业运行。它在 1365x900 和 390x844 视口覆盖错误登录恢复、授权、Try it out、异步拦截器、刷新恢复、清除存储、空文件上传、退出及旧 Cookie 重放拒绝。本机 Edge 两种存储模式已通过，除预期错误登录的 401 外无控制台错误/警告；外部 CI 待实际运行。

本批固定规模性能探针及原始证据位置见 [batch-a-status.md](batch-a-status.md)。50 条路径、40 次迭代的快照恢复仍比直接生成更慢，缓存默认关闭；该结果不构成性能承诺。此前探针数据保留在 repair-status.md。
