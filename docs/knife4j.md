# Knife4j 文档入口

独立包 `Bing.Extensions.Swashbuckle.Knife4j` 面向 net8.0、net9.0 和 net10.0。支持 Knife4j OpenAPI 3 UI 4.5.0 在同一应用中展示单份或多份 OpenAPI 文档。Swagger UI 保留原入口。

也可安装[可选静态资源包](ui-assets.md)，省去手动部署文件和传入路径的步骤。下文保留自行准备资源的接入方式。

## 接入

1. 引用与核心包同版本的 Knife4j 包。将 [官方 UI 4.5.0 JAR](https://repo.maven.apache.org/maven2/com/github/xiaoymin/knife4j-openapi3-ui/4.5.0/knife4j-openapi3-ui-4.5.0.jar) 随应用部署到内容根目录下的 `ui` 子目录。核对 SHA-256 为 `5D50EC693A1FFD5CC3CDC8B924D9A937512FB91854B35C2EDC97436F4DEBDD47`。NuGet 包仅包含适配代码与导航资源。
2. 继续使用现有 `AddSwaggerEx` 配置。在原来调用 `UseSwaggerEx()` 的位置调用以下扩展一次。

```csharp
using Bing.Swashbuckle.Knife4j;

app.UseSwaggerExWithKnife4j(
    Path.Combine(app.Environment.ContentRootPath, "ui", "knife4j-openapi3-ui-4.5.0.jar"),
    "/swagger/v1/swagger.json");
```

启动时从本地压缩包读入页面与资源，无需 Java 或运行时下载。第二个参数是应用内的文档路径。使用自定义 RouteTemplate 时传入对应地址，省略 PathBase。宿主在扩展之前配置 `UsePathBase`。

| 场景 | 地址示例 |
| --- | --- |
| 默认前缀 | `/swagger/resources/knife4j/` |
| 空前缀 | `/resources/knife4j/` |
| PathBase 为 `/tenant`，最终前缀为 `docs` | `/tenant/docs/resources/knife4j/` |
| 同一应用下的调试请求 | `GET /tenant/api/orders` |

目录入口与 `doc.html` 均转到 `index.html`。Knife4j 4.5.0 会把 `doc.html` 的父目录拼入调试地址，因此这里通过相对配置入口 `v3/api-docs/swagger-config` 的 `contextPath` 指定应用基路径。请勿在 OpenAPI 的操作路径中重复写入同一前缀。

## 三套 UI 共用管线

在 .NET 8、9 或 10 项目中引用同版本的核心、Knife4j 和 Scalar 包，准备上文的 JAR 和 [Scalar 本地脚本](scalar.md)。继续用 AddSwaggerEx 配置文档和授权。在 PathBase 和宿主认证之后只调用一次 UseSwaggerEx。

```csharp
using Bing.Swashbuckle;
using Bing.Swashbuckle.Knife4j;
using Bing.Swashbuckle.Scalar;

var ui = Path.Combine(app.Environment.ContentRootPath, "ui");
app.UseSwaggerEx(options =>
{
    options.UseKnife4j(Path.Combine(ui, "knife4j-openapi3-ui-4.5.0.jar"));
    options.UseScalar(Path.Combine(ui, "standalone.js"));
});
```

Swagger UI 自动保留。删掉任一注册行即可只显示已启用的界面。原有 UseSwaggerExWith... 入口可继续单独使用，请勿和上面的调用重复挂载。

| 界面 | 默认入口 |
| --- | --- |
| Swagger UI | `/swagger/index.html` |
| Knife4j | `/swagger/resources/knife4j/` |
| Scalar | `/swagger/resources/scalar/` |

点击界面链接时，当前文档名通过 group 查询参数传递。请给本地分组设置唯一的显示名称。目的页面仅在自己的分组中匹配，找不到对应名称时保留默认选择。切换不会复制业务凭据、编辑器内容或调试记录。授权会话沿用核心配置。

分组切换依赖当前验证版本的原生选择器。自定义 Swagger UI 布局需保留顶部文档选择框。采用 CSP 时请按页面分别配置 [Knife4j 和 Scalar 的策略](content-security-policy.md)，包含两种策略的示例见 [独立消费宿主](../tests/OptionalModules.PackageConsumer/BrowserHost.cs)。

## 运行示例

在仓库根目录执行以下命令，将路径替换为已核对摘要的本地 JAR。

```powershell
$env:BING_KNIFE4J_JAR = (Resolve-Path ./ui/knife4j-openapi3-ui-4.5.0.jar).Path
dotnet run --project samples/Bing.Samples.Knife4j -c Release -- --urls http://127.0.0.1:5078
```

访问 http://127.0.0.1:5078/ 即可切换 orders 和 inventory 两个分组。[示例代码](../samples/Bing.Samples.Knife4j/Program.cs) 仅提供本地公开的演示数据。

## 独立包浏览器验证

保留上面的 JAR 环境变量，安装锁定的前端资源和 Chromium 后执行以下命令。

```powershell
npm ci --prefix eng/scalar --ignore-scripts
npm ci --prefix tests/browser
Push-Location tests/browser
npx playwright install chromium
Pop-Location
$env:BING_SCALAR_SCRIPT = (Resolve-Path eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js).Path
foreach ($tfm in 'net8.0','net9.0','net10.0') {
    ./eng/verify-optional-package-consumer.ps1 -Framework $tfm -BrowserUI
}
```

每次运行使用独立消费程序、本地 NuGet 源和空缓存，核对所选框架的程序集。省略 -Framework 时默认使用 net10.0。日志 browser-ui.log 记录两个独立入口和三套 UI 共存的结果。共存场景验证关闭 CSP、Hash 和 Nonce 下的双向切换、手动改组和退出后的访问限制。Knife4j 在调试页的请求头中勾选 Authorization 并填写 Bearer 测试值，清空后取消勾选，依次验证 401、200、401。测试使用操作级 security 声明，不覆盖全局 Authorize 的凭据持久化。两套页面退出后均检查文档重新返回 401。

## 多文档切换

已有多个 Swagger 文档的应用可以改用下面的入口。单文档入口和分组入口只选一个。

```csharp
app.UseSwaggerExWithKnife4jGroups(
    Path.Combine(app.Environment.ContentRootPath, "ui", "knife4j-openapi3-ui-4.5.0.jar"));
```

Knife4j 左上角的选择器沿用 Swagger UI 最终的文档名称和顺序。默认使用核心根据 `SwaggerDoc` 生成的地址。手动配置 `SwaggerEndpoint` 时，相对地址以 Swagger UI 目录为基准，根路径地址从应用根目录起算。两种写法都省略 `PathBase`。例如在 `/tenant/docs/` 下，`../openapi/v1.json` 和 `/openapi/v1.json` 都指向 `/tenant/openapi/v1.json`。

请至少配置一个本地文档。分组列表会跳过外部 URL、带查询参数或片段的地址。切换分组不会改变应用的调试基路径。

## OpenAPI 3.1 请求与响应

同一分组列表可以同时指向 OpenAPI 3.0 和 3.1 文档。回归样本使用 3.0.4 的订单文档和 3.1.0 的库存文档。宿主需自行提供 3.1 文档，启用 Knife4j 不会改变核心生成器的输出版本。

Knife4j 4.5.0 会将响应模型中的类型数组连写。适配脚本读取表格组件保留的类型数组，在详情页的类型和 schema 列加入分隔符。例如 `["string", "null"]` 显示为 `string | null`，`["integer", "string"]` 显示为 `integer | string`。原始 JSON 和调试响应保持不变。

请求参数表使用相同的分隔符。脚本只在表格保留了类型数组、且单元格文本仍与原始数组匹配时替换显示。该修正依赖 4.5.0 的表格组件，升级后需复测。

库存样本的 POST 接口使用 `InventoryWrite`。测试会读取文档中的供应商示例并发送，再在 Chromium 的调试编辑器中输入仓库分支，核对实际请求和响应中的 `null`、字符串 `"12"` 和二维数组。样本接口只回显 JSON，不执行 Schema 校验。

文档页和调试编辑器优先使用 `requestBody.content["application/json"].example`。浏览器测试验证供应商示例包含非空二维数组，编辑为仓库分支后切换标签仍保留输入。缺少 `example` 时，按顺序使用 `examples` 中首个带内联 `value` 的示例，跳过外部地址和引用。没有可用值时保留 Knife4j 的自动生成结果。

**已知限制**　4.5.0 会将部分 `oneOf` 和 `anyOf` 属性显示为 `string`，还可能将二维数组生成为单层示例。样本通过字段说明标出分支和维度。调试这类接口时，请先对照原始文档检查请求体，再发送。

## 验证范围

视觉验收沿用 Knife4j 4.5.0 官方布局和项目 UI 接入规范。桌面端保留原生导航和接口详情布局。窄屏下检查菜单能否展开与收起、接口地址和调试按钮是否完整可读，以及用户能否滚动到表格末尾。

页面、配置、导航和官方资源都使用现有文档管线。内置登录启用时，导航提供“授权说明”和退出确认入口。文档登录只授予文档访问权限。调用受保护的业务 API 时，在当前界面按接口要求配置凭据。说明窗口不读取或同步 Token。跨服务地址和其他 Knife4j 版本尚未验收。

## 启用固定版本的 CSP

在 `AddSwaggerEx` 的选项回调中显式选择策略。以下配置适用于上文固定的官方 JAR，也可以将模式改为 `Hash`。

```csharp
options.ContentSecurityPolicy = new SwaggerContentSecurityPolicyOptions
{
    Mode = SwaggerContentSecurityPolicyMode.Nonce,
    PolicyFactory = Knife4jExtensions.CreateKnife4jPolicy
};
```

策略只调整 Knife4j 页面，其他页面返回核心默认策略。已有自定义工厂的应用应在自己的工厂内按 `context.Page` 分流，保留已有页面规则。只选择模式而不设置工厂时，核心默认策略会阻止部分第三方资源。

响应数据类型按逗号分隔显示。浏览器测试默认使用浅色系统偏好，设置 `BING_KNIFE4J_COLOR_SCHEME=dark` 可复测深色偏好。4.5.0 样本保持原有配色，未切换独立皮肤。Chromium 已验证关闭 CSP、Nonce、Hash 三种配置的登录、详情、调试、菜单和退出流程。样式摘要对应 4.5.0 的组件与编辑器，其他主题、不同响应内容和浏览器可能产生不同的布局样式。升级前请用实际接口重跑浏览器测试，详见 [策略说明](content-security-policy.md)。

## 本地回归

```powershell
Push-Location tests/browser
npm ci
npx playwright install chromium
Pop-Location
$env:BING_KNIFE4J_JAR = (Resolve-Path ui/knife4j-openapi3-ui-4.5.0.jar).Path
$env:BING_KNIFE4J_BROWSER = (Resolve-Path tests/browser/knife4j.cjs).Path
$env:BING_KNIFE4J_EVIDENCE = (New-Item -ItemType Directory -Force artifacts/knife4j).FullName
dotnet test tests/Bing.Extensions.Swashbuckle.Knife4j.Tests -c Release
```

未指定 JAR 时，测试框架会标记浏览器用例为跳过。可选模块 CI 固定下载并校验 JAR，运行真实登录、接口详情、调试发送、桌面与窄屏检查以及退出流程。
