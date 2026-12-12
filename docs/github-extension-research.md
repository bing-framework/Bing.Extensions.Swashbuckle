# GitHub 扩展功能调研

调研日期：2026-10-25。用途：为 [功能扩展方案](./feature-expansion-proposal.md) 选择实现方式，不作为第三方包已集成或已通过兼容性测试的声明。

来源以项目官方 GitHub README、源码/项目文件和 OpenAPI 规范为主。除明确标注 `v7.3.2` 外，链接通常指向调研时的默认分支；分支内容与最新 NuGet 稳定包不一定相同。实施前需要锁定版本/提交并执行兼容性和依赖审计，不仅比较版本号大小。

## 1. 项目与借鉴方向

| 项目 | 上游已提供的能力 | 本项目可以如何支持 | 判断 |
| --- | --- | --- | --- |
| [Swashbuckle.AspNetCore v7.3.2](https://github.com/domaindrivendev/Swashbuckle.AspNetCore/blob/v7.3.2/README.md) | XML、过滤器、OAuth2 配置、多态、CLI 文档导出等 | 通过现有配置回调接入，优先补示例和验证 | 多项已有基础，避免重复实现 |
| [Swashbuckle.AspNetCore.Filters](https://github.com/mattfrear/Swashbuckle.AspNetCore.Filters) | 请求/响应示例、多示例、授权摘要、请求/响应头扩展 | 借鉴或适配示例 Provider，已有头部/摘要功能不重复引入 | 对应 F02；先选兼容版本 |
| [MicroElements.Swashbuckle.FluentValidation](https://github.com/micro-elements/MicroElements.Swashbuckle.FluentValidation) | 将部分 FluentValidation 规则转为 Schema，支持扩展规则 | 独立适配或示例，保持基础包无强依赖 | 对应 F07；7.3.2 组合待验证 |
| [Unchase.Swashbuckle.AspNetCore.Extensions](https://github.com/unchase/Unchase.Swashbuckle.AspNetCore.Extensions) | 枚举名称/描述扩展、XML 辅助、标签整理等 | 优先增加枚举机器元数据；标签计数、排序已有部分能力 | 对应 F03/F06；不必整包引入 |
| [Scalar](https://github.com/scalar/scalar) | API Reference UI，官方提供 ASP.NET Core / Swashbuckle 接入 | 可选 UI 消费现有文档，先做 net10.0 适配 | 对应 F11；不必替换生成器 |
| [IGeekFan.AspNetCore.Knife4jUI](https://github.com/luoyunchong/IGeekFan.AspNetCore.Knife4jUI) | Knife4j UI 的 ASP.NET Core 包装，可配合 Swashbuckle/NSwag | 作为另一项 UI 原型，先核实包装层实际功能 | 对应 F11；依赖和旧目标需重审 |
| [NSwag](https://github.com/RicoSuter/NSwag) | OpenAPI 工具链，C#/TypeScript 客户端生成 | 用独立工具读取本项目导出的文档生成 SDK | 对应 F10；不增加运行时生成器依赖 |
| [Spectral](https://github.com/stoplightio/spectral) | JSON/YAML 规则检查，OpenAPI 规则集与自定义规则 | 在 CI 检查生成的文档质量 | 对应 F09；工具链接入 |
| [oasdiff](https://github.com/oasdiff/oasdiff) | OpenAPI 差异、变更日志与破坏性变更检测 | 对比已批准的文档基线，生成 CI 报告 | 对应 F09；基线和阻断策略需约定 |
| [MMLib.SwaggerForOcelot](https://github.com/Burgyn/MMLib.SwaggerForOcelot) | Ocelot 网关的下游 Swagger 聚合与路由处理 | 有 Ocelot 场景时做独立集成 | 对应 F13；不放进核心包 |

## 2. 会影响选择的兼容性证据

### Swashbuckle 原生扩展点：先用已有能力

锁定版本的 README 已描述 XML、过滤器、继承/多态、OAuth2、JavaScript 拦截器和 CLI。项目现有 `AddSwaggerGenAction`、`UseSwaggerUIAction`、`UseSwaggerAction` 提供接入点，因此这些功能多数属于接入资料和一致性验证，而非全新生成器功能。[v7.3.2 README](https://github.com/domaindrivendev/Swashbuckle.AspNetCore/blob/v7.3.2/README.md)

CLI 导出需另验证当前 .NET 10 启动程序集和工具版本组合；不能仅凭 README 就认定已在本项目通过。也要区分 Provider 生成结果与 HTTP 中 `PreSerializeFilters` 之后的结果。

### Filters：示例机制值得支持，最新版不能直接套用

上游提供 `IExamplesProvider<T>` 与 `IMultipleExamplesProvider<T>` 等机制，多示例适用于 OpenAPI 3，不能按同样语义输出为 Swagger 2。[README](https://github.com/mattfrear/Swashbuckle.AspNetCore.Filters/blob/master/README.md)

调研时 master 的项目文件引用 `Swashbuckle.AspNetCore.SwaggerGen 10.0.0`，与当前核心库 7.3.2 不同。推荐先查一个兼容标签并做最小消费者验证，再决定适配或实现轻量 Provider；不能为引入示例而隐式升级整条生成器依赖链。[项目文件](https://github.com/mattfrear/Swashbuckle.AspNetCore.Filters/blob/master/src/Swashbuckle.AspNetCore.Filters/Swashbuckle.AspNetCore.Filters.csproj)

### MicroElements：校验规则同步很有价值，但需版本验证

上游将必填、长度、模式、数值范围等可表达的规则映射到 Schema，并允许扩展。它能减少重复声明，但不意味着任意业务校验都能等价变成 OpenAPI。[官方仓库与兼容性表](https://github.com/micro-elements/MicroElements.Swashbuckle.FluentValidation)

调研时表中扩展包 `[7.0.0, 8.0.0)` 对应 Swashbuckle `[8.0.0, 11.0.0)`；未据此找到对本项目 7.3.2 的明确支持结论。不能把扩展包的“7.x”误认为支持 Swashbuckle 7.x，也不能据这张表直接断言所有历史版本都不可用。

建议验证固定版本、现代目标、嵌套对象/集合与条件规则，再形成可选适配包；暂不承诺五目标全部可用。

### Unchase：借鉴机器元数据，避免功能重叠

上游支持 `x-enumNames`、`x-enumDescriptions`，并允许调整为不同客户端工具识别的扩展名称；还提供 XML 和标签相关处理。[README](https://github.com/unchase/Unchase.Swashbuckle.AspNetCore.Extensions/blob/master/README.md)

调研时 master 项目目标为 `netstandard2.0`，版本字段为 2.7.2，引用 SwaggerGen 6.9.0。这个较低版本引用既不证明与 7.3.2 冲突，也不证明完全兼容，需要实际验证。当前项目已有枚举说明、标签计数/排序等功能，推荐优先实现缺少的扩展字段，避免重复过滤器叠加。[项目文件](https://github.com/unchase/Unchase.Swashbuckle.AspNetCore.Extensions/blob/master/src/Unchase.Swashbuckle.AspNetCore.Extensions/Unchase.Swashbuckle.AspNetCore.Extensions.csproj)

### Scalar：保留文档生成器，增加可选界面

官方 ASP.NET Core 文档提供 Swashbuckle 生成文档，再由 Scalar 展示的接入方式；这为沿用当前生成器提供了可行方向。安全方案仍须在文档中定义，UI 配置不能替代 API 的真实授权。[官方集成文档](https://github.com/scalar/scalar/blob/main/documentation/integrations/aspnetcore/integration.md)

尚未在本项目验证具体 Scalar 包版本、旧框架、文档 Cookie 保护和多文档授权存储。建议先验证 net10.0；只采用文档与调试部分，其他在线服务能力不自动纳入。

### Knife4j：区分上游产品和 .NET 包装

Knife4j 上游有官方 .NET 使用介绍，但实际 ASP.NET Core 包来自 IGeekFan 包装项目。上游介绍标明该接入使用 OpenAPI 3；不能把 Java 版全部能力视为 .NET 包的交付承诺。[Knife4j .NET 说明](https://github.com/xiaoymin/knife4j/blob/dev/knife4j-doc/docs/action/dotnetcore-knife4j-how.md)、[包装项目](https://github.com/luoyunchong/IGeekFan.AspNetCore.Knife4jUI)

调研时包装项目目标包括 `netstandard2.0`、`netcoreapp3.1`、`net6.0`、`net7.0`，版本字段为 0.0.15；其项目文件仍有较早的 ASP.NET Core / System.Text.Json 依赖。这里只能得出“需要新的依赖审计和 net10.0 兼容性验证”，并未对它执行漏洞审计，不能直接断言存在某项漏洞。[项目文件](https://github.com/luoyunchong/IGeekFan.AspNetCore.Knife4jUI/blob/master/src/IGeekFan.AspNetCore.Knife4jUI/IGeekFan.AspNetCore.Knife4jUI.csproj)

### NSwag、Spectral、oasdiff：适合放在工程工具链

NSwag 可读取 OpenAPI 并生成客户端；建议从 C# 与 TypeScript 各选一个消费者验证，而不是替换当前服务端 SwaggerGen。[NSwag](https://github.com/RicoSuter/NSwag)

Spectral 提供 OpenAPI 规则和自定义规则机制，适合检查结构与团队规范；它不能保证接口实际运行符合文档。[规则说明](https://github.com/stoplightio/spectral/blob/develop/docs/reference/openapi-rules.md)、[自定义规则](https://github.com/stoplightio/spectral/blob/develop/docs/guides/4-custom-rulesets.md)

oasdiff 可比较规范并检测破坏性变更，适合基线检查；对业务是否真正破坏兼容的判断仍需团队策略。推荐固定 CLI 版本，在 CI 本地保存报告，人工确认基线变更。[仓库](https://github.com/oasdiff/oasdiff)、[破坏性变更说明](https://github.com/oasdiff/oasdiff/blob/main/docs/BREAKING-CHANGES.md)

三者都是独立工具链选择；不会因采用它们就自动改变核心库五目标或服务器运行时依赖。

### MMLib.SwaggerForOcelot：按网关场景选择

项目面向 Ocelot 聚合下游文档，并处理上下游地址等问题。适合已有 Ocelot 的宿主；多文档下拉选择、真正合并一份规范、按网关路由重写是不同需求，需要分别定义。[官方仓库](https://github.com/Burgyn/MMLib.SwaggerForOcelot)

建议作为独立示例或适配项目，只有实际存在微服务聚合需求时再做。不要让普通单体 API 消费者承担 Ocelot 依赖。

## 3. 选型结论

| 处理方式 | 推荐内容 |
| --- | --- |
| 本项目已有基础，补配方和测试 | XML、Annotations、多态、OAuth2 配置、原生 UI 选项 |
| 值得补充到核心扩展能力 | 安全文档映射、多示例、枚举机器元数据、Minimal API 接入、多方案授权存储 |
| 优先做可选适配 | FluentValidation、替代 UI、宿主 SSO、共享会话参考实现 |
| 优先作为构建/CI 工具 | 文档导出、Spectral、oasdiff、NSwag 客户端生成 |
| 有明确场景再评估 | Ocelot 聚合、按用户/租户动态文档、Word/PDF 渲染 |

实施前对被选中的项目锁定具体版本，确认目标框架、传递依赖、许可证/NOTICE 和实际行为；这是引入该组件的验收，不要求为未选中的所有项目建立兼容性矩阵。本轮未安装、复制或集成这些第三方组件。
