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
    // 两个开关相互独立；默认 false，沿用既有选择器及名称匹配规则。
    // xml.UseXPathSelectors = true;
    // xml.StrictNamespaceMatching = true;
}));
```

只加载显式指定程序集的相邻 XML 和 `XmlPaths` 文件，不扫描进程全部程序集。显式路径优先于程序集相邻文件；同优先级按注册顺序取第一个同名 member。应用局部注释优先于继承来源。缺失 XML 默认报错；可设置 `IgnoreMissingFiles=true` 跳过缺文件，但不会忽略 inheritdoc 的缺失目标或格式错误。

默认解析成员级 `<inheritdoc/>` 和 `<inheritdoc cref="..."/>`，也解析 `summary`、`param`、`returns`、`remarks`、`value`、`example`、`typeparam` 的直接子节点中的空继承标记。本地节中的前后文字与内联标记会保留，继承标记替换为来源对应节的内容；支持指定 `cref`。同时存在成员级继承时，先处理本地节的嵌套继承，再按本地优先原则合并成员。不带选择器或使用相对选择器的嵌套继承要求来源对应节唯一，否则报错。

成员级和支持的节内继承可使用 `path` 或 `select` 选择内容，同一标记不能同时使用两者。默认语法是有限子集，不调用通用 XPath 引擎：

```xml
<inheritdoc path="summary | param[@name='value'] | response[@code='200']" />
<summary>本地文字。<inheritdoc path="/remarks/node()" /></summary>
```

- 成员级选择来源成员的顶层元素，支持名称或 `*`、可选的 `/` 前缀、一个属性字面量相等条件和 `|` 并集；属性条件按来源 XML 的名称和值匹配，例如参数改名时使用来源参数名。选中内容仍遵循参数映射和本地说明优先规则。
- 节内的 `para[@id='note'] | c` 选择对应来源节的直接子元素，保留来源顺序并去重；`node()` 复制对应来源节的全部内容，来源节与目标节的名称及命名空间须相同。`/remarks/node()` 和 `/param[@name='value']/node()` 则显式选择一个来源顶层节的全部内容；显式来源节匹配多项时报告歧义。
- 成员级或节内元素选择未匹配时不复制内容；显式来源节未匹配时删除继承标记。选择名称和 `*` 仅匹配无命名空间元素，属性条件仅匹配无命名空间的普通属性，不将命名空间声明当作属性；名称使用 ASCII 字母、数字、下划线、句点或连字符，首字符为字母或下划线；比较区分大小写。选择器参与的本地覆盖也按元素的完整名称区分命名空间。
- 单个选择器最多 1024 个 UTF-16 代码单元、16 个并集分支；`node()` 与根路径节内容选择不能与其他分支组合。其他语法（例如 `//`、函数、多个谓词或命名空间前缀）报告文件和成员位置。选中的片段沿用下面的复制预算，选择前仍解析来源及检测成员间循环；读取整个节内容时，来源节的包装元素和属性也计入预算。

### 可选的 XPath 和严格命名空间

启用 `UseXPathSelectors` 后，`path` 和 `select` 使用 .NET XPath 1.0 节点集表达式，支持轴、函数、位置、嵌套谓词和并集；也可在其他注释节和更深的内容节点中放置空继承标记。每次查询只看已完成继承的单个来源成员，不能跳转到旁边的成员。建议仅对可信的编译文档开启：表达式和复制量有限制，但不限制 XPath 引擎自身的求值时间。

```xml
<inheritdoc path="summary | response[starts-with(@code,'4')]" />
<remarks><para><inheritdoc select="(/summary/para)[last()]/node()" /></para></remarks>
<inheritdoc xmlns:api="urn:api" select="api:example[@locale='zh']" />
```

- 成员级从来源成员根开始。节内相对路径从对应的来源顶层节开始，参数按位置、响应按状态码匹配。绝对路径中的 `/` 指向隔离的成员根，例如 `/summary`。缺少唯一对应节时，外层并集的每一条分支都必须从根开始，允许括号分组和谓词内部的相对查询。混合绝对和相对分支需要唯一对应节，与分支顺序无关。并集按文档顺序返回，重复节点只取一次。无匹配节点时移除标记。
- 成员级结果必须是可合并的元素，沿用本地覆盖和参数映射；节内还允许文本、注释及处理指令。标量、属性、命名空间节点和成员根不是合法复制结果。选择器仍限制为 1024 个 UTF-16 代码单元、16 个并集分支，循环和复制预算与默认模式共用。
- 前缀由继承标记及其祖先的命名空间声明解析，XPath 中无前缀的名称只匹配空命名空间。单独开启 `StrictNamespaceMatching` 后，文档结构、继承指令和参数引用等标准元素仅识别空命名空间；同名的扩展元素不会覆盖标准节。建议先为带命名空间的扩展改用显式前缀，并确认编译器的 `doc/members/member` 未套用默认命名空间，再启用严格模式。两个开关都在注册时取快照。

### 来源与签名匹配

无 cref 时需要注册对应程序集以取得反射成员信息，先查基类，再查接口，普通接口按名称 Ordinal 排序；可以用 cref 明确选择接口。双方方法或索引器的参数名称可从反射取得时，参数按声明位置匹配，并将复制内容中的 `paramref` 同步改成目标参数名；本地内容不改写。仅有 XML 时按参数名匹配，不推测参数改名，无法确定映射的 `paramref` 保留来源名称。不同响应状态码分别保留，本地相同状态码说明优先。

泛型方法自身的 `typeparam` 节及引用按方法泛型参数位置映射。泛型类型存在继承关系时按反射所得的实际类型实参映射，支持参数重排和部分闭合；成员级继承会跳过已绑定具体类型或复合类型（例如 `List<T>`、`T[]`）的来源 `typeparam`，但引用这类无法映射为目标参数的 `typeparamref` 会报错。类型级多个继承绑定、名称遮蔽或多个来源说明指向同一目标参数而无法区分时也会报错，成员级合并时本地目标说明优先。两个无继承关系的显式类型引用按声明位置匹配；只有 XML 时按名称匹配，不根据 XML 顺序推测。

方法、属性及显式引用的字段中的 `typeparamref` 也会匹配所属类型参数；基类和接口按实际实参处理重排及部分闭合。来源方法自身参数与所属类型同名时，按方法参数处理；所属类型参数映射后若被目标方法参数遮蔽，则报错，避免指向不同参数。无继承关系的显式成员引用仅匹配双方同名的所属类型参数，不按位置猜测改名。仅一方或双方无法反射、以及无法识别的引用保留原名；请自行检查这类 XML 是否适用于目标成员。

同一泛型接口存在多个不同构造绑定时，类的方法或属性若能通过接口映射、来源定义身份和目标实现唯一确定一个绑定，则使用该绑定；属性的全部访问器都必须匹配。目标为接口时，公开虚实例方法或属性的 `new` 重声明可依据来源成员定义身份与构造后的签名确定唯一文档映射，属性同样要求全部访问器匹配。签名检查包含参数与返回类型、修饰符、方法泛型约束及 `unmanaged` 标记；`new` 声明是独立接口槽，文档匹配不代表运行时实现或重写关系。隐式继承存在多个已注册且匹配的来源 XML 时报告歧义，需要用 `cref` 选择。无法确认唯一绑定时，复制的所属类型参数引用会报告歧义；已有本地说明优先于未复制的来源内容。

索引器支持带参数列表的编译器 XML 成员标识，包括重载、多维数组、嵌套泛型和显式接口限定名；普通显式接口属性也支持编译器生成的限定名，包括已验证的 `global::` 和 `extern alias` 声明。仅在声明类型没有同名索引器重载且旧标识无歧义时兼容旧的无参数标识；普通显式属性的旧反射名称同样仅在无歧义时可用。旧别名与其他真实成员的编译器标识重合时，真实成员优先；存在歧义的旧别名应改用完整编译器标识。同一来源同时注册完整标识及旧别名时，隐式查找优先使用完整标识；重复注册同一程序集不会制造虚假歧义。此支持用于 `inheritdoc` 成员匹配，不改变非公开属性在 Swagger 中的展示规则。字段或类型级多重绑定不能通过上述成员签名消歧，必要时请在目标位置手写说明。字段只支持显式 `cref`，不支持隐式字段继承。

接口 `new` 多重绑定会把来源声明、接口实参和目标签名分别还原为可空节点树。按类型参数身份替换具体引用、数组和嵌套泛型，例如将 `T` 绑定到 `List<string?[]>` 后，`T?` 对应 `List<string?[]>?`，不会使数组本身也变为可空。未注解的 `T` 保留实参的可空性；任一已知节点冲突、带注解的替换混合未知引用标记、约束元数据无法核对时，不证明等价。实参可参与签名比较不代表可以把复合类型改写成单个 `typeparamref`。

- **约束：** 方法泛型参数按位置比较，检查约束标记、`class` / `class?`、`notnull`、`unmanaged` 及替换后的各约束类型与嵌套注解。泛型方法使用含泛型参数个数的编译器 XML 标识，旧别名仅在唯一且不占用真实标识时可用。
- **输入和输出：** 对应参数、返回值和访问器的声明契约须一致。`AllowNull` / `DisallowNull` 属于输入，`MaybeNull` / `NotNull` 属于输出；属性分别关联 setter 的值参数和 getter 的返回值。不会把缺失的特性推断为等价保证。
- **条件：** `NotNullWhen`、`MaybeNullWhen`、`DoesNotReturnIf` 比较条件值；`NotNullIfNotNull` 引用的参数必须按名称唯一定位后对应同一序号。`DoesNotReturn` 按存在性比较，`MemberNotNull` 和 `MemberNotNullWhen` 比较成员名集合及条件。只比较声明，不执行特性或分析方法体。这些检查只作用于多重绑定消歧，不是普通继承的全局契约校验。

显式默认接口实现及重新抽象化按 `MethodImpl` 实际槽位处理，适用于实例方法、属性和索引器。对同一槽优先选取有文档的最具体祖先；中间实现缺少文档时可回退到根声明，互不包含的分支都有文档时必须用 `cref` 指定。普通 `new` 不会冒充该槽的实现。读取元数据时校验模块 MVID；文件不可读或证据不完整时不按同名猜测。可改用不依赖泛型映射的显式 `cref` 或本地说明。各编译器、内存加载、单文件与裁剪的实际结果见 [兼容矩阵](xml-deployment-matrix.md)。

成员级和嵌套继承共用固定资源限制：一次聚合最多跟踪 128 层成员继承链，并最多复制 100000 个 XML 节点及属性、4000000 个 UTF-16 代码单元的名称和内容；参数重命名后的长度也在复制前计入。限制按本次继承复制量累计，包含来源节的包装元素，超限会报告成员、文件和位置。它们同样适用于之前已支持的成员级继承，极大的既有文档可能因此报错；当前不可配置，可拆分输入或关闭继承解析。此限制不约束原始 XML 文件大小，XML 输入仍应来自可信来源。

支持类/接口、方法、属性的常用继承场景；只在显式 inheritdoc 处继承。它不是 Sandcastle 的完整替代品：未启用 `UseXPathSelectors` 时，上述七种之外的注释节内继承、非直接子节点中的 inheritdoc 和受限语法以外的 `path`/`select` 表达式仍不支持，这些用法会报告文件和成员位置。循环按成员继承关系检测，因此即使不同节各自不构成循环，只要成员之间形成循环也会报错；找不到的目标同样报错。相关目标 XML 必须一起注册。需要完全沿用原 XML 行为时设置 `ResolveInheritdoc=false`，或继续使用原生 `IncludeXmlComments`。

聚合结果交给 Swashbuckle 原有 XML 过滤器，不改变它对 `$ref`、响应说明、参数说明的语义。方法 `remarks` 可进入操作描述，属性 `example` 可进入属性 schema 示例；已验证泛型属性 schema 描述可展示映射后的 `typeparamref`，其他位置能否展示由原生过滤器决定，`value` 和 `typeparam` 仅保证聚合 XML 的处理。不需要 `AddSwaggerEx`。隐式继承依赖反射元数据；单文件部署、裁剪部署应显式提供 XML 并保留相关反射元数据。多重绑定的可空消歧还需要可读取的程序集文件，单独指定 `cref` 不保证能够完成所需的泛型参数映射。

## XML、Annotations 与多态响应

运行 `dotnet run --project samples/Bing.Samples.ApiGroup`，查看 `/swagger/Demo/swagger.json`，然后请求 `/api/notices/email`、`/api/notices/sms` 和 `/api/notices/unknown`。前两次返回不同的 200 响应，最后一次返回 404。示例使用 .NET 10、Newtonsoft 的原始属性名和 Swashbuckle.AspNetCore.Annotations 7.3.2。

[Startup](../samples/Bing.Samples.ApiGroup/Startup.cs) 在公共配置的 `IncludeXmlComments` 之后追加生成器配置，保留原有分组和过滤器。以下是该示例的注册顺序。

```csharp
o.AddSwaggerGenAction += swagger =>
{
    swagger.EnableAnnotations();
    swagger.UseOneOfForPolymorphism();
    swagger.UseAllOfForInheritance();
    swagger.SelectSubTypesUsing(t => t == typeof(Notice)
        ? new[] { typeof(EmailNotice), typeof(SmsNotice) } : Type.EmptyTypes);
    swagger.SelectDiscriminatorNameUsing(t => t == typeof(Notice) ? nameof(Notice.Kind) : null);
    swagger.SelectDiscriminatorValueUsing(t => t == typeof(EmailNotice) ? "email"
        : t == typeof(SmsNotice) ? "sms" : null);
    swagger.SchemaFilter<NoticeSchemaFilter>();
};
```

- [控制器与模型](../samples/Bing.Samples.ApiGroup/NoticesController.cs) 中，`SwaggerOperation` 覆盖 XML 摘要并固定操作名，未指定的描述沿用 XML remarks。`SwaggerResponse` 声明状态码和响应类型，`SwaggerSchema` 覆盖 Id 的说明。该优先级取决于过滤器注册顺序。
- 200 响应用 `oneOf` 选择渠道，子类用 `allOf` 引用基类。每个子模式都检查整个对象，示例过滤器允许另一侧的字段，并为每个子类限定唯一的 Kind 值。运行时由模型返回对应字符串，生成器不会配置 JSON 反序列化。改用驼峰命名时需同步更改判别字段和过滤器的属性名。
- 示例开启缓存。用 `ExportSwaggerAsync` 选择 Demo 并导出 OpenAPI 3 JSON，可核对 `GetNotice`、两个分支和映射。Swagger 2 无法等价表达 `oneOf` 和这组判别映射。此配方仅示范响应，不承诺多态请求绑定。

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

内容预设与文件格式独立。默认 `SwaggerExportPreset.Full` 包含每个操作和模型的原始定义及完整文档附录。设置 `export.Preset = SwaggerExportPreset.Reading;` 后，HTML 和 Markdown 只输出阅读内容，保留参数、请求体、响应、媒体示例和模型链接。Swagger 2 的响应示例沿用单示例降级规则。全局配置、安全方案和未展开的模型细节请查看完整版或 JSON/YAML。

两种预设生成的 JSON/YAML 相同。阅读版不做脱敏，示例仍可能包含业务数据。两版文件名一致，需同时保留时请分目录导出。

默认导出 OpenAPI 3；`SerializeAsV2=true` 导出 Swagger 2，多示例沿用 Single 规则：优先 `default`，否则按名称 Ordinal 取首项，并通过日志记录省略。UInt64 大整数在 JSON/YAML 中仍为精确数字，枚举扩展及示例都保留。

Swagger 2 没有原生 HTTP Bearer 类型。`UseSwaggerEx` 在线输出与离线导出都会把它映射成名为 `Authorization` 的 header API Key，并记录说明和日志。客户端需填写完整 `Bearer <token>`。HTTP Basic、Header/Query API Key 与单一 OAuth flow 可直接输出。

**升级注意**　Cookie API Key、OIDC、其他 HTTP 方案或多个 OAuth flows 无法直接表示。在线 Swagger 2 现在也会停止生成并报告文档路径及方案名称。建议使用 OpenAPI 3。若宿主确有等价的兼容方案，在线可通过 `UseSwaggerAction` 的 `PreSerializeFilters` 先选择，离线使用 `TransformDocument`。请同步维护操作和全局引用。此转换不改变宿主的身份验证行为。

导出优先使用 `IAsyncSwaggerProvider`，否则使用同步 Provider；在独立 DI scope 中解析服务，并在修改前克隆文档。Host/BasePath 可显式传入。**Provider 导出不执行 HTTP `PreSerializeFilters`，也不使用浏览器登录态。** 需将交付专用 Server、URL 或脱敏操作放入 `TransformDocument`。该回调只改本次副本。输出文件包含业务文档本身配置的示例，请选用适合交付的数据。

所有文档生成与格式转换成功后才写文件，生成失败不覆盖旧产物。写入成功会覆盖本次同名文件，不删除目录其他内容；需要避免旧分组残留时请使用新的输出目录。取消和 IO 故障可能留下已写文件，整个目录不是事务提交；取消无法中断不支持 CancellationToken 的 Provider 内部生成。

### 从已有 JSON 生成离线文档

已有 OpenAPI 3.0.x、3.1.x 或 Swagger 2.0 JSON 时，直接使用 `Bing.Swashbuckle.SwaggerJsonExport`。它和宿主导出共用 HTML 与 Markdown 渲染器，直接解析 JSON，不加载 Swagger Provider 或旧版 OpenAPI Reader。无需创建应用服务，也不会改写源契约或访问外部引用。

```csharp
using Bing.Swashbuckle;

var json = File.ReadAllText("contracts/current/orders.json");
var (html, markdown) = SwaggerJsonExport.Render("订单", json, SwaggerExportPreset.Reading);
var files = SwaggerJsonExport.Export("contracts/current", "artifacts/offline");
```

命令行使用 .NET 10 SDK，无需安装 Node 或 NSwag。最后一个参数可省略，默认 `Full`。

```powershell
dotnet run --project eng/openapi-offline -c Release -- contracts/current/orders.json artifacts/orders Reading
dotnet run --project eng/openapi-offline -c Release -- contracts/current artifacts/offline Full
```

- 输入单个文件或目录顶层的全部 `.json` 文件。以 `orders.json` 为例，输出 `orders.html` 和 `orders.md`，返回生成文件的绝对路径。不同预设请使用不同目录。
- 目录中全部文件先在内存中渲染。空目录、文件名大小写冲突或文档解析失败时，不覆盖上次输出。落盘时只替换同名文件，不清理其他文件，写入中途发生 I/O 错误时不提供回滚。发布目录应只收集本次结果。
- 检查版本、`info.title`、`info.version` 和可渲染的结构。通常需要 `paths`，3.1 还支持只含 `components.schemas` 的模型目录。仅含 Webhook 的文档、YAML 输入和外部引用展开不在此入口范围内。完整规范检查使用 [Spectral](#本地契约门禁)。
- `Reading` 展示模型和属性示例、请求与响应媒体及其内联 Schema 示例、联合类型、判别字段与显式映射、生命周期信息。内联对象单独列出属性和必填状态，包括 multipart 上传字段。示例保留原始数值文本。阅读版不会脱敏。需要自定义扩展、原始定义和完整 JSON 时使用 `Full`，HTML 附录对原文做字符转义。

构建时可启用 [MSBuild 离线渲染](msbuild.md#从已有-json-构建离线文档)。原生双版本复现步骤见 [OpenAPI 兼容性矩阵](native-openapi31.md)。

### 构建后批量导出示例

```powershell
./eng/export-documents.ps1 -OutputDirectory artifacts/openapi
./eng/export-documents.ps1 -OutputDirectory artifacts/reading -Preset Reading
./eng/export-documents.ps1 -OutputDirectory artifacts/swagger2 -Swagger2
```

脚本构建 .NET 10 示例，导出 Demo、Minimal、NoGroup 的 v1/v2，共六份文档、每份四种格式。示例应用的 `--export-openapi <directory>` 模式使用不监听网络的 `OfflineExportServer`：正常启动宿主以初始化 Minimal API 元数据，然后导出并停止。导出库本身不会启动宿主，也不会为其他应用猜测启动方式。宿主启动的后台服务仍按该宿主自身配置运行。

Api_v10 和 FluentValidation 示例均接受 `--export-preset Reading`，省略时为 `Full`。HTML 是独立只读页面，直接打开文件即可使用；不加载外部 CDN 或网络资源，不保存登录会话和 Token。本地内联脚本用于搜索和模型链接，不支持 Try it out。Markdown 提供对应的阅读内容，JSON/YAML 用于工具链。Word/PDF 通过独立工具从 HTML 阅读树生成，见 [打印导出](print-export.md)。

HTML 和 Markdown 会标出 `allOf`、`oneOf`、`anyOf` 的类型、分支及可解析分支的直接属性。本地组件引用提供模型链接；Markdown 模型锚点需阅读器保留内联 HTML。缺失、外部或循环引用保留原文，不发起网络请求。必填标记只反映属性所在分支，不推断合并后的约束。每个模型最多展开 128 个分支及 256 个分支属性，类型摘要亦有深度和节点上限；超过时显示截断提示，完整定义仍可在原始 JSON 中查看。此阅读能力不是 JSON Schema 校验器，也不改变导出的 JSON/YAML。

## 本地契约门禁

### 同一候选的在线与离线检查

先用 Node 22、PowerShell 7 和 .NET 10 构建并导出同一示例。以下命令在仓库根目录执行，使用默认的示例登录配置。

```powershell
./eng/contract/install-tools.ps1
./eng/export-documents.ps1 -OutputDirectory artifacts/openapi
./eng/export-documents.ps1 -OutputDirectory artifacts/swagger2 -Swagger2
node --test tests/contract/parity.test.cjs tests/contract/http-export.test.cjs
node eng/contract/node_modules/@stoplight/spectral-cli/dist/index.js lint 'artifacts/contract-online/*/*.json' --ruleset eng/contract/.spectral.yaml --format json --output artifacts/online-lint.json --fail-severity error
```

[HTTP 测试](../tests/contract/http-export.test.cjs)分别启动 OpenAPI 3 和 Swagger 2 示例，经过登录表单访问 6 个分组版本，原始响应保存在 `artifacts/contract-online`。NoGroup 的两个版本预期为空。示例开关 `--export-swagger2 true` 同时适用于 HTTP 和导出。可用 `CONTRACT_ROOT` 指向包含 openapi、swagger2 两个子目录的其他测试目录。

[对照规则](../eng/contract/parity.cjs)忽略根级 servers、host、basePath、schemes 和操作响应说明，统一组件和请求体模型中 required 列表的顺序。其他字段按 JSON 结构对照，包括路径、方法、弃用标记、参数、文件、响应码和认证定义。其余数组仍按顺序比较。宿主刻意改写契约时应审查差异。此检查不读取历史版本，不产生兼容性结论。

### 历史 MVC 宿主

安装 .NET 5、6、10 运行环境，完成上面的工具安装后执行以下命令。

```powershell
dotnet build Bing.Extensions.Swashbuckle.sln -c Release -m:1
$env:MVC_CONTRACT_OUTPUT = 'artifacts/mvc-contracts'
node --test tests/samples/mvc.test.cjs
node eng/contract/node_modules/@stoplight/spectral-cli/dist/index.js lint 'artifacts/mvc-contracts/*.json' --ruleset eng/contract/.spectral.yaml --format json --output artifacts/mvc-lint.json --fail-severity error
```

7 个示例共 45 份文档，27 份有接口，18 份为预留分组。测试对照分组清单及其预期内容状态，新增、删除或改变空分组时需同步检查测试。显式路由名优先，历史示例未命名的操作使用 HTTP 方法与路由生成标识，可能改变旧示例 SDK 的方法名。Swagger 2 的批量上传展示单个文件控件，多文件客户端应重复提交同名 collection 字段。服务端仍接收文件集合。

### 历史版本比较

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

## API 生命周期与迁移

启用版本管理后，操作沿用 ApiExplorer 的弃用状态。声明退役策略、配置替代版本和标记弃用相互独立。示例见 [.NET 10 宿主](../samples/Bing.Samples.Api_v10/Program.cs) 与 [Minimal API 版本集](../samples/Bing.Samples.Api_v10/MinimalDemoEndpoints.cs)。

在已有的 AddApiVersioning 配置中添加以下策略。启用 ReportApiVersions 时，迁移标题会进入 HTTP Link 响应头，请使用 ASCII 标题以兼容 Kestrel 默认设置。示例日期和地址只用于演示，实际项目应使用自己的公告。

```csharp
options.Policies.Sunset(1, 0)
    .Effective(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero))
    .Link("https://api.example.test/migrate/v2").Title("Migrate to v2");
```

在 AddSwaggerEx 中按 ApiExplorer 版本号配置替代版本。键使用版本对象的 ToString() 结果，与文档名和分组前缀无关。

```csharp
options.EnableApiVersion = true;
options.ApiVersionSuccessors["1.0"] = "v2";
```

MVC 可通过版本特性声明弃用，Minimal API 使用 HasDeprecatedApiVersion。上述全局策略作用于匹配的 1.0 操作，示例仅在 Minimal API 版本集中显式弃用 1.0。没有指定策略时不推测日期，也不会自动禁用路由。

| OpenAPI 3 / Swagger 2 操作字段 | 数据来源及含义 |
| --- | --- |
| `deprecated` | 版本弃用状态，保留操作已有的弃用标记 |
| `x-sunset` | Asp.Versioning 退役时间，转换为 UTC，例如 2030-01-01T00:00:00Z |
| `x-successor-version` | 宿主显式指定的替代版本 |
| `x-version-links` | 策略链接数组，每项包含 rel、href 和可选 title |

后三项为本库约定的扩展字段。当前 .NET 10 目标支持读取原生 SunsetPolicy，旧目标沿用其版本组件提供的弃用状态并支持替代版本映射。HTML 和 Markdown 的 Full、Reading 两种预设均展示操作生命周期，绝对 HTTP(S) 地址可点击，其他地址以文本显示。在线 JSON 可供 UI 消费，第三方 UI 是否展示扩展字段取决于自身实现。
