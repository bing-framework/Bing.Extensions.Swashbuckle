# Knife4j 文档入口

独立包 `Bing.Extensions.Swashbuckle.Knife4j` 面向 net10.0。支持 Knife4j OpenAPI 3 UI 4.5.0 在同一应用中展示单份或多份 OpenAPI 3.0 JSON。Swagger UI 保留原入口。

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
