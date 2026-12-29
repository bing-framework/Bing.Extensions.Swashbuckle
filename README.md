# Bing.Extensions.Swashbuckle

[1.6.0-rc.1 候选发布说明](docs/release-notes-1.6.0-rc.1.md) · [版本变更记录](CHANGELOG.md) · [从 1.5.4 升级](docs/upgrade-guide.md#从-154-升级的检查清单)

[OpenAPI 3.1 兼容性矩阵](docs/native-openapi31.md) · 查看独立 .NET 10 示例、聚合、离线渲染及 SDK 的支持边界。

[MSBuild 接入指南](docs/msbuild.md) · 在构建时按需导出 OpenAPI、检查契约并生成 C# 和 TypeScript 客户端。

[![GitHub license](https://img.shields.io/badge/license-MIT-blue.svg)](https://mit-license.org/)
[![NuGet](https://buildstats.info/nuget/Bing.Extensions.Swashbuckle?includePreReleases=true)](https://www.nuget.org/packages/Bing.Extensions.Swashbuckle)

Bing.Extensions.Swashbuckle 为 Swashbuckle.AspNetCore 提供 API 分组、文档登录、枚举描述、上传参数、通用参数、响应头、URL 格式和文档缓存等扩展。

[功能状态矩阵](docs/feature-status.md) 汇总已实现的功能、验证范围和待验收事项。可选安装 [UI 静态资源包与聚合分组](docs/ui-assets.md)。多界面接入见 [Swagger UI、Knife4j 与 Scalar 共用管线及切换分组](docs/knife4j.md#三套-ui-共用管线)。新增可选能力见 [Scalar UI](docs/scalar.md)、[Knife4j UI](docs/knife4j.md)、[宿主授权与共享会话](docs/enterprise-authorization.md)、[微服务文档入口](docs/aggregation.md)。历史审查文件保留当时结论，不作为最新状态。

后续功能已提供独立接入说明：[异步构建与快照发布](docs/async-document-building.md)、[PDF / Word 导出](docs/print-export.md)、[可选缓存恢复](docs/cache-restoration.md)、[SDK 精确数值字符串协议](docs/sdk-numeric-strings.md)、[网关文档合并](docs/aggregation-merge.md)、[租户与权限隔离](docs/tenant-documents.md)。它们均需显式启用，当前默认协议和缓存策略不变。

继续扩展的能力见 [Scalar 多目标接入](docs/scalar.md)、[可信宿主动态聚合配置](docs/aggregation-catalog.md) 和 [保留 number 协议的精确 SDK](docs/sdk-number-wire.md)。

文档页面支持显式启用的 [CSP Nonce / Hash 模式](docs/content-security-policy.md)，覆盖登录、Swagger UI、OAuth 回调、Scalar 和 Knife4j。第三方动态样式及固定版本验收范围见各模块说明。

## 支持范围与依赖

核心功能只需安装一个包。.NET 8、9、10 可按需安装对应目标的 Knife4j、Scalar 和 Aggregation，在同一应用共用文档分组和访问控制。NuGet 按消费项目的 `TargetFramework` 选择依赖。同一个 .NET 10 SDK 构建 `net6.0` 和 `net10.0` 时，两个目标分别还原各自的版本。

| 目标框架 | API Versioning ApiExplorer |
| --- | --- |
| `netstandard2.0` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 4.1.0 |
| `netcoreapp3.1` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 4.2.0 |
| `net5.0`、`net6.0`、`net8.0`、`net9.0` | `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` 5.0.0 |
| `net10.0` | `Asp.Versioning.Mvc.ApiExplorer` 10.2.1 |

.NET 8、9、10 默认使用 Swashbuckle 8.1.4，也可由宿主显式引用 9.0.6。SwaggerUI 子包在 .NET 8、9 上使用 10.3.1，在 .NET 10 上使用 11.0.1。其余列出的目标使用 Swashbuckle 7.3.2。详见[依赖矩阵和多目标项目示例](docs/upgrade-guide.md#swagger-ui-组件版本)。

核心包继续使用 Microsoft.OpenApi.Readers/OpenAPI 1.6.30。Readers 低于 1.6.30 存在 YAML 别名展开导致拒绝服务的 High 风险，修复版本为 1.6.30，详见 [GHSA-7pxr-59rr-hqj2](https://github.com/advisories/GHSA-7pxr-59rr-hqj2)；这次修复没有迁移到 Swashbuckle 10 或 OpenAPI 2 对象模型。

## 快速接入

以下是非版本化 API 的最小 .NET 10 配置。使用 API 版本或分组时，见下一节和可运行的 [net10 示例](samples/Bing.Samples.Api_v10/Program.cs)。

```csharp
using Bing.Swashbuckle;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddSwaggerEx(options =>
{
    options.RoutePrefix = "docs";
    options.AddSwaggerGenAction = swagger =>
        swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "My API", Version = "v1" });
});

var app = builder.Build();
app.UseSwaggerEx();
app.MapControllers();
app.Run();
```

浏览器界面位于 `/docs/index.html`，文档位于 `/swagger/v1/swagger.json`。`AddSwaggerEx` 注册 Swagger 服务；`UseSwaggerEx` 将文档和 UI 接入请求管道。

生成配置（分组、版本、枚举格式、响应包装与 `AddSwaggerGenAction`）建议全部放在 `AddSwaggerEx`。若宿主提前解析了 `ISwaggerProvider` 或生成器选项，再在 `UseSwaggerEx` 修改这些配置会得到明确启动异常，避免配置被静默忽略；UI 前缀和中间件回调仍可在 `UseSwaggerEx` 设置。`EnableCached` 必须在服务注册阶段设置。

## API 版本与分组

在 .NET 10 中，`Asp.Versioning.Mvc.ApiExplorer` 使用 `Asp.Versioning` 命名空间：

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

开启版本支持后，生成器按当前版本的 ApiExplorer 元数据设置操作的 `deprecated`。例如同一个方法同时服务已弃用的 0.9 和正常的 1.0 时，仅 0.9 文档新增弃用标记。已有的弃用标记仍然保留。

对于上表中除 `net10.0` 以外的目标，保留 `Microsoft.AspNetCore.Mvc.Versioning.ApiExplorer` API，依次使用上表中的包版本；典型 `Startup` 注册方式为 `AddApiVersioning(...)` 和 `AddVersionedApiExplorer(...)`。不要混用旧包的命名空间与 .NET 10 的 `Asp.Versioning` API。

多 API 分组可通过 `SwaggerApiGroupAttribute` 标记控制器，并将分组枚举类型指定给 `SwaggerExOptions.ApiGroupType`。同时启用版本和分组时，版本由 ApiExplorer 提供，分组枚举控制 UI 分类。控制器与 `SwaggerApiGroupInfoAttribute` 的完整用法见 [net10 示例](samples/Bing.Samples.Api_v10)。

UI 前缀由 `RoutePrefix` 控制，文档实际路由由 `UseSwaggerAction` 中的 `SwaggerOptions.RouteTemplate` 控制。默认文档路径为 `swagger/{documentName}/swagger.{extension:regex(^(json|ya?ml)$)}`；需要自定义 JSON/YAML 路由时，请设置模板本身：

```csharp
using Bing.Swashbuckle;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSwaggerEx(options =>
{
    options.RoutePrefix = "docs";
    options.AddSwaggerGenAction = swagger =>
        swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "My API", Version = "v1" });
    options.UseSwaggerAction = swagger =>
        swagger.RouteTemplate = "openapi/{documentName}.{extension:regex(^(json|ya?ml)$)}";
});
```

将 `RoutePrefix` 设为空字符串会把 UI 挂在根路径。`UseInternalResources()` 和 `UseTranslate()` 使用当前 UI 前缀下的相对 `resources` 路径；例如 `docs` 前缀对应 `/docs/resources/...`。自定义路由、空前缀或 `PathBase` 部署详见[升级与部署指南](docs/upgrade-guide.md)。

授权判断会执行模板中的路由约束，类似 `/openapi/v1.txt` 的业务路径不会因形状相同而被拦截。自动 UI 地址优先选择约束允许的 JSON，再选择 YAML/YML；模板包含其他无法推导的必填参数时，请通过 `SwaggerEndpoint` 显式配置地址。

## Swagger 文档登录

在 `SwaggerAuthorizations` 中加入至少一组用户后，`UseSwaggerEx` 会启用仅供 Swagger UI 和 OpenAPI 文档使用的命名 Cookie 认证方案 `Bing.Swashbuckle`。未登录时 UI 跳转到登录页；JSON/YAML 文档返回 401。它不会替业务 API 添加授权，也不会改变宿主的默认认证方案。业务端点仍须由宿主配置自己的认证与授权策略；OpenAPI 的 Bearer/API Key 定义只描述 API 认证方式。

启用文档登录时，可用下面的 `Program.cs` 配置替换快速接入示例。必须提供 Swagger 用户名和密码，否则文档登录不会启用：

```csharp
using System;
using Bing.Swashbuckle;
using Bing.Swashbuckle.Core.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
var swaggerUser = builder.Configuration["Swagger:User"];
var swaggerPassword = builder.Configuration["Swagger:Password"];

builder.Services.AddSwaggerEx(options =>
{
    options.RoutePrefix = "docs";
    options.EnableCustomIndex = true;
    options.AddSwaggerGenAction = swagger =>
        swagger.SwaggerDoc("v1", new OpenApiInfo { Title = "My API", Version = "v1" });
    if (!string.IsNullOrWhiteSpace(swaggerUser) && !string.IsNullOrWhiteSpace(swaggerPassword))
        options.SwaggerAuthorizations.Add(new SwaggerAuthorizationUser(swaggerUser, swaggerPassword));

    options.Authorization.CookieName = "SWAGGER_AUTH_COOKIE";
    options.Authorization.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Authorization.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

var app = builder.Build();
app.UseSwaggerEx();
app.MapControllers();
app.Run();
```

默认 Cookie 为 HttpOnly、SameSite=Lax，使用 8 小时绝对有效期且不滑动续期。登录页 GET 会下发防伪 Cookie 和 `__RequestVerificationToken` 隐藏字段；登录 POST 必须一并提交。GET logout 只显示确认表单；带有效防伪令牌的 POST 才会撤销服务端会话。旧 Cookie 和 `SwaggerAuthorizationUser.Token` 不再作为登录凭据，升级后需重新登录。

错误凭据返回 401 并显示可重试的登录表单，保留经过 HTML 编码的用户名，清空密码。默认同一来源 IP 在 5 分钟内失败 5 次后锁定 5 分钟，后续请求返回 429 和 `Retry-After`。通过 `options.Authorization` 的 `LoginFailureLimit`、`LoginFailureWindow`、`LoginLockoutDuration` 调整；`LoginFailureLimit=0` 表示限流由宿主负责。默认最多记录 1024 个来源（`MaxTrackedLoginClients`），容量用满时新来源暂时返回 429。来源取处理过转发头的 `RemoteIpAddress`，多实例限流应由网关统一实施。

登录成功、失败、限流、退出及防伪拒绝通过 `ILogger` 输出事件 1000～1004。成功/退出记录已认证用户名，失败仅记录来源；这些事件不记录密码、Cookie 或防伪令牌。

默认会话存储在当前应用进程内，进程重启后旧 Cookie 失效。多实例部署请替换 `ISwaggerAuthorizationSessionStore : ITicketStore`；存储必须遵守票据的绝对到期时间，并在退出时删除票据。共享部署还必须共享 Data Protection key ring，并使用相同的保护配置。注册顺序与代理配置见[升级与部署指南](docs/upgrade-guide.md)。

## Swagger UI API Token 存储

若需在刷新后保留 Swagger UI 中填写的 API Token，在已有的 `AddSwaggerEx(options => { ... })` 回调中添加以下配置，并确认名称与 OpenAPI security definition 一致：

```csharp
options.EnableCustomIndex = true;
options.UseSwaggerUIAction = ui => ui.UseTokenStorage("Bearer", WebCacheType.Session);
```

`Session` 仅使用 `sessionStorage`，`Local` 仅使用 `localStorage`。这是浏览器端的 API 授权状态，不是 Swagger 文档登录 Cookie。新版不会加载旧版留在 `localStorage` 中的授权状态，需在 UI 重新授权；宿主已有的 `requestInterceptor`、插件或异步 `onComplete` 回调会保留。是否使用 `Local` 应根据 Token 生命周期和浏览器共用方式决定。

多个方案可统一配置；新旧入口默认都按 UI 路径、规范化文档地址和方案名称隔离：

```csharp
options.UseSwaggerUIAction = ui => ui.UseTokenStorage(storage =>
{
    storage.SecurityDefinitions.Add("Bearer");
    storage.SecurityDefinitions.Add("QueryKey");
    storage.CacheType = WebCacheType.Session;
    // storage.ShareBetweenDocuments = true; // 仅在这些文档确实共用凭据时启用
});
```

切换文档会清除插件管理的当前授权，再恢复目标文档记录；原文档记录保留。单独 Logout 只删除该方案记录。方案类型、名称位置等定义变化时旧凭据不会恢复。v3 存储键不读取旧版无文档归属的记录，升级后需要重新输入 API Token。插件不改写认证请求头，Header、Query、Cookie 由 Swagger UI 安全方案决定。

OAuth 持久化只保存恢复所需的方案、选中 flow、scopes、clientId 及标准 Token 响应字段，不保存 clientSecret、密码、授权码或 PKCE verifier。加载新版插件时，会清理当前 UI 路径和托管方案已有 v3 OAuth 记录中的原始凭据（包含其他文档），兼容的 Token 仍可恢复；Session 模式不访问 localStorage。单独退出方案会使该方案此前发起的 OAuth 请求和授权弹窗结果失效，之后主动发起的新授权仍可使用。详见[升级说明](docs/upgrade-guide.md#oauth-存储安全修复)。

## 授权文档映射

`ShowAuthorizeInfo()` 为 `[Authorize]` 和 Minimal API 授权元数据生成 OpenAPI security。无参数入口仅在文档有唯一安全方案时自动选择；多个方案需要显式默认值、宿主方案映射或操作回调：

```csharp
swagger.ShowAuthorizeInfo(security =>
{
    security.DefaultSecurityScheme = "Bearer";
    security.AuthenticationSchemeMappings["AppJwt"] = "Bearer";
    security.AuthenticationSchemeMappings["AppApiKey"] = "QueryKey";
    security.MapPolicyScopes("ReadOrders", "OAuth", "orders.read");
});
```

上例引用的方案须先用 `AddSecurityDefinition` 定义。Policy 名称不自动成为 OAuth scope；Bearer/API Key scopes 始终为空。`RequirementsSelector` 返回多个 `OpenApiSecurityRequirement` 表示 OR，同一个 requirement 的多个方案表示 AND；返回 null 使用默认推导。完整 AND 示例见 [net10 Program.cs](samples/Bing.Samples.Api_v10/Program.cs)。动态策略、fallback policy 和自定义授权要求由该回调显式表达，生成器不执行宿主授权逻辑。

有效的手工操作级声明优先，`AllowAnonymous` 输出匿名声明以覆盖全局要求；保留手工 401/403。缺失或歧义方案在生成时给出包含接口路径与方案名称的错误。此功能只描述授权，实际访问控制仍由宿主中间件执行。

## 枚举元数据与多示例

`swagger.ShowEnumMetadata()` 独立生成 `x-enumNames` / `x-enumDescriptions`，不要求启用 `ShowEnumDescription()`，也可直接用于 `AddSwaggerGen`。通过 `EnumNamesExtensionName` 和 `EnumDescriptionsExtensionName` 改名。元数据与实际 `schema.Enum` 同序；别名合并后采用第一个声明字段，Flags 仅列出 Schema 中实际存在的值。字符串枚举沿用宿主序列化转换器，不自行解释 `EnumMember`。`ulong.MaxValue` 在 JSON/YAML 和缓存恢复中保持精确数字。

轻量多示例功能使用本库的 Provider，不依赖第三方 Filters 包：

```csharp
using Bing.Swashbuckle.Examples;
using Bing.Swashbuckle.Attributes;

builder.Services.AddSwaggerExamples(examples => examples
    .AddDefaultProvider<CreateOrder, CreateOrderExamples>());
// 放在 AddSwaggerGen 或 AddSwaggerEx 的 AddSwaggerGenAction 中
swagger.EnableExamples();

public record CreateOrder(string Name);
public sealed class CreateOrderExamples : ISwaggerExamplesProvider<CreateOrder>
{
    public IEnumerable<SwaggerExample<CreateOrder>> GetExamples()
    {
        yield return new("default", new("普通订单"), "默认示例");
        yield return new("special", new("特殊订单"), "特殊示例");
    }
}
```

类型默认 Provider 可被操作特性 `[SwaggerRequestExample(typeof(...))]`、`[SwaggerResponseExample(200, typeof(...), ContentType = "application/json")]` 覆盖；操作专用 Provider 通过 `AddProvider<T,TProvider>()` 注册。手工 `example`/`examples` 保留。每次文档生成建立一个 DI 作用域，Provider 可注入 scoped 服务；Provider 只生成样例数据，不应执行真实业务请求。

JSON 示例使用宿主序列化设置；其他媒体使用 `SwaggerExample<T>.Content("原始内容")` 并指定对应媒体类型。默认 Multiple 输出命名示例；`EnableExamples(examples => examples.Mode = SwaggerExamplesMode.Single)` 只输出 `default`，没有该名称则按 Ordinal 取第一项，并记录省略说明。Swagger 2 宿主应配置 Single；`UseSwaggerEx` 的 `SerializeAsV2` 输出还会自动降级多示例。两种互斥字段不会同时生成。

## Minimal API

net6/net10 的 `AddSwaggerEx` 幂等注册 Endpoint ApiExplorer。对端点或 .NET 10 路由组调用 `.WithSwaggerApiGroup(MyGroup.Orders)` 可与 Controller 共用分组。MVC 全局响应包装不应用于 Minimal API；其文档以真实结果元数据为准。

- [.NET 6 示例](samples/Bing.Samples.MinimalApi_v6/Program.cs)：基础 Minimal API、显式 Produces/Accepts、Bearer、请求/响应示例、手动读取可选 multipart 文件；保留旧 Versioning 依赖。
- [.NET 10 示例](samples/Bing.Samples.Api_v10/MinimalDemoEndpoints.cs)：Asp.Versioning 版本路由、TypedResults/联合结果、路由组、授权和文件上传。示例上传使用显式 Bearer 验证并说明 DisableAntiforgery 的适用条件；使用 Cookie 验证的业务端点应配置防伪服务与中间件。

运行：`dotnet run --project samples/Bing.Samples.MinimalApi_v6` 或 `dotnet run --project samples/Bing.Samples.Api_v10`。示例业务 Bearer 为 `demo-bearer`，QueryKey 为 `demo-query-key`，仅用于本地演示。

## FluentValidation 可选适配

.NET 8、9、10 宿主可使用 FluentValidation 11.12.0 或 12.2.0。其余受支持目标使用 11.12.0。集中版本管理项目可参考 [多目标消费示例](tests/CentralPackageConsumer/Directory.Packages.props)。

需要把显式选择的 FluentValidation 静态规则投影到请求 Schema 时，可安装可选包：`dotnet add package Bing.Extensions.Swashbuckle.FluentValidation`。它不替代运行时验证，也不会自动执行 validator。接入、支持规则、子验证器映射和限制见 [FluentValidation 指南](docs/fluentvalidation.md)，可运行示例位于 [Bing.Samples.FluentValidation](samples/Bing.Samples.FluentValidation/)（net6/FV11 与 net10/FV12）。

## 文档缓存

通过 `options.EnableCached = true` 启用同步和异步共用的文档缓存；直接使用 Swashbuckle 时，需在 `AddSwaggerGen` 之后调用 `AddSwaggerCaching()`。缓存按 DI 容器隔离，键包含文档名、Host、BasePath 和 ApiExplorer 版本；每次命中都会将快照还原为独立的 OpenAPI 文档。`PreSerializeFilters` 可用于应用请求级修改，修改不会污染后续请求。

默认保留最多 256 个已完成快照，生成后绝对有效期 30 分钟，超容量时淘汰最久未访问项；ApiExplorer 版本更新会移除旧版本。正在生成的不同键不计入此容量，避免并发同键请求被拆分。可在服务注册阶段调整，并通过 DI 管理失效：

```csharp
builder.Services.AddSwaggerCaching(options =>
{
    options.Capacity = 128;
    options.EntryLifetime = TimeSpan.FromMinutes(15);
});

// 用于宿主已有的配置更新/维护流程，不需要额外开放 HTTP 管理端点。
var cache = app.Services.GetRequiredService<ISwaggerDocumentCache>();
cache.Invalidate("v1"); // 移除该文档的全部 Host/BasePath 变体
cache.Clear();          // 移除当前应用的全部快照
```

清理前已经开始的请求可以完成，但不会把被清理的结果重新写入缓存。缓存到期在后续访问时检查；失败结果不保留。

不要将此缓存用于依用户、租户或每次请求动态生成的文档。缓存的序列化和还原也有成本；小型文档不保证更快，请用实际文档和流量测量后再启用。

## 其他功能

- `ShowEnumDescription()`：显示枚举值及 `[Description]` 描述。
- `ShowFileParameter()` 根据 `[SwaggerUpload]` 为 POST、PUT、PATCH 生成 multipart 文件字段，支持选填并保留其他表单字段。`ClearOtherParameters = true` 会保留路径占位符对应的参数。
- `AddCommonParameter(...)`、`EnableRequestHeader()`、`EnableResponseHeader()`：添加通用参数和请求/响应头。
- `ShowUrlMode(...)`：调整路径大小写；不同 HTTP 方法合并时，将各自路径级参数和服务器保留到对应操作。相同方法、路径说明或扩展字段冲突会明确报错；含路径 `$ref` 的合并也明确拒绝，避免丢失定义。
- `EnableDefaultValue()`、`OrderByController()`、`ShowActionCount()`：默认值及 UI 排序/计数。
- `GlobalResponseWrapperAction`：统一处理控制器响应类型，可识别常见异步和 `ActionResult<T>` 包装。

## XML 注释与离线文档交付

已有 OpenAPI 3.0、3.1 或 Swagger 2.0 JSON 时，可直接调用 `SwaggerJsonExport.Render` 或 `SwaggerJsonExport.Export` 生成 HTML 和 Markdown，无需启动 API。也可用 .NET 10 SDK 执行下列命令，输入可以是单文件或目录。详见[从已有 JSON 生成离线文档](docs/document-delivery.md#从已有-json-生成离线文档)。

```powershell
dotnet run --project eng/openapi-offline -c Release -- tests/contract/native31.fixture.json artifacts/reading Reading
```

新增 `IncludeXmlCommentsFromAssemblies`：显式聚合应用和 DTO 程序集 XML，支持成员级 `inheritdoc` 的 cref、基类、接口及闭合泛型映射。本地注释优先；循环、缺目标及不支持的选择语法提供定位错误。可独立用于 `AddSwaggerGen`。

新增 `IServiceProvider.ExportSwaggerAsync`：批量导出 JSON、YAML、Markdown 与独立只读 HTML。默认 OpenAPI 3，也支持 Swagger 2 单示例降级；保留大整数、枚举元数据和示例。导出使用 Swagger Provider，不运行 HTTP `PreSerializeFilters`；可用 `TransformDocument` 明确设置交付用 Server。

```powershell
./eng/export-documents.ps1 -OutputDirectory artifacts/openapi
./eng/contract/install-tools.ps1
node eng/contract/check.cjs --current artifacts/openapi --output artifacts/contracts
# 提供维护者批准的基线后执行破坏性变更比较：
node eng/contract/check.cjs --baseline contracts/baseline --current artifacts/openapi --output artifacts/contracts
```

固定版本的 Spectral/oasdiff 在本机生成规范检查和破坏性变更报告，不修改基线。没有基线时报告 `NOT_RUN_NO_BASELINE`。示例按六个分组版本生成 24 个交付文件，HTML 断网可读。

完整 API、继承优先级、离线宿主、CI 配置与限制见[文档交付指南](docs/document-delivery.md)，本批进度见[第二批状态](docs/batch-b-status.md)。

## C# / TypeScript 客户端生成

通用生成器支持 OpenAPI 3.0、Swagger 2.0 和[已验证的 OpenAPI 3.1 子集](docs/sdk-generation.md#openapi-31-支持范围)。3.1 的标量联合、布尔 Schema 和常量会先做兼容性检查。遇到无法表达的结构时，查看输出目录的 `manifest.json` 定位字段。

从已导出的 OpenAPI 批量生成独立的 HTTP 客户端、DTO 和枚举，使用固定 NSwag 14.7.1；不增加核心 NuGet 依赖：

```powershell
./eng/verify-sdk.ps1 # 导出、生成、net6/net10 + TypeScript 编译、真实 HTTP 验证
./eng/generate-clients.ps1 -InputDirectory artifacts/openapi -OutputDirectory artifacts/my-sdk
```

需要 PowerShell 7、.NET 10 SDK、.NET 6 运行时及 Node 22。结果写入 `artifacts/sdk`；生成器会替换输出目录中的 `csharp`、`typescript` 和 `configuration` 子目录，不要在其中放手写代码。包括 Bearer/Query API Key、分页、nullable、结构化错误、可选上传和版本路由的接入说明见 [SDK 生成指南](docs/sdk-generation.md)，执行证据见 [F10 状态](docs/sdk-status.md)。

## 本地验证

从仓库根目录执行；这些命令对应当前工作流中的构建、回归测试、Node 测试、NuGet 审计、打包和包消费者检查：

```powershell
dotnet build src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj -c Release
# 完整测试需安装 .NET 6、8、9、10 的 ASP.NET Core 运行时。
dotnet test tests/Bing.Extensions.Swashbuckle.Tests/Bing.Extensions.Swashbuckle.Tests.csproj -c Release --filter 'Category!=PerformanceProbe'
node --test tests/javascript/authorization-storage.test.cjs
./eng/verify-enum-sdk.ps1 # 固定 NSwag.ConsoleCore 14.7.1，生成 C# 枚举并编译运行

dotnet restore src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj -p:NuGetAuditMode=all
python eng/verify-audit.py src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj artifacts/audit-library.json
dotnet restore samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj -p:NuGetAuditMode=all
python eng/verify-audit.py samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj artifacts/audit-sample.json

dotnet build samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj -c Release
npm ci --prefix tests/browser
npm exec --prefix tests/browser -- playwright install chromium
npm test --prefix tests/browser
dotnet pack src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj -c Release -o artifacts/packages
```

在 PowerShell 中校验打包内容，并使用本地包构建和运行消费者：

```powershell
$version = dotnet msbuild src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj -getProperty:PackageVersion -nologo
python eng/verify-package.py "artifacts/packages/Bing.Extensions.Swashbuckle.$version.nupkg"
dotnet restore tests/PackageConsumer/PackageConsumer.csproj --configfile tests/PackageConsumer/NuGet.Config --packages artifacts/consumer-packages -p:TestPackageVersion=$version
dotnet build tests/PackageConsumer/PackageConsumer.csproj -c Release -f net10.0 --no-restore -p:TestPackageVersion=$version
dotnet run --project tests/PackageConsumer/PackageConsumer.csproj -c Release -f net10.0 --no-build --no-restore -p:TestPackageVersion=$version
```

更多升级要点见[升级与部署指南](docs/upgrade-guide.md)。

浏览器脚本会启动并停止本地 .NET 10 示例，分别运行 Session 和 Local 模式，截图、结果 JSON 和服务日志写入 `artifacts/browser`。可设置 `BROWSER_CHANNEL=msedge` 使用已安装的 Edge；CI 默认运行 Chromium。包消费者使用真实 Kestrel 请求验证分组版本、登录/退出、静态资源和 multipart；重复打包相同版本进行本地验证时，改用新的 `--packages` 目录，避免复用上一次产物。

## 验证记录

本批功能进度、验收矩阵与未执行环境见[第一批执行状态](docs/batch-a-status.md)；此前证据保留在[修复执行状态](docs/repair-status.md)。

本机 Edge/Playwright 回归覆盖 1365x900 和 390x844：错误凭据表单恢复、登录、Bearer 与 QueryKey 授权、Try it out 请求回显、宿主异步拦截器、刷新恢复、切换文档隔离、单方案退出、多示例选择并发送、空文件上传、POST 退出及旧 Cookie 重放拒绝；除预期错误登录的 401 外，浏览器控制台无错误/警告。可重复脚本位于 `tests/browser`，已接入 CI；实际 CI 结果仍以工作流记录为准。

net10.0 Runtime 10.0.11 的本批固定规模探针使用 50 条路径、40 次迭代：直接生成报告 17.69 ms / 16,091,952 字节线程累计分配，快照恢复报告 58.57 ms / 30,229,088 字节线程累计分配。分配量由 `GC.GetAllocatedBytesForCurrentThread()` 前后相减得到，40 次迭代累计；不是 RSS 或峰值。此结果仅描述该次本机样本；缓存默认关闭，小型文档不保证更快。

## 作者与贡献

作者：简玄冰。欢迎通过 GitHub [Issue](https://github.com/bing-framework/Bing.Extensions.Swashbuckle/issues) 或 Pull Request 报告问题和改进建议。

## License

MIT
