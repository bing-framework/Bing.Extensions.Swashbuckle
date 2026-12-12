# XML inheritdoc 编译与部署矩阵

本矩阵验证 XML 构建期间对可空泛型绑定和默认接口显式实现槽位的判定。编译器、XML 文件可用性和加载后的程序集元数据可读性需要分别确认：提供显式 XML 路径只解决 XML 来源问题，不能补回无法读取的 `InterfaceImpl` 可空注解或 `MethodImpl` 槽位声明。无法证明来源绑定或实现槽位时，解析器继续保守拒绝。

可复用探针位于 [XmlDeploymentProbe](../tests/XmlDeploymentProbe/XmlDeploymentProbe.csproj)，入口脚本为 [verify-xml-deployment.ps1](../eng/verify-xml-deployment.ps1)。探针通过通配符链接生产 `XmlComments` 目录中的全部 C# 文件，调用真实 `XmlCommentsDocumentBuilder.CreateXPathDocument`，不构建生产项目，也不写入生产项目的共享 `obj` 或 `output`。这属于源文件级组件部署验证，尚不代表完整 NuGet 包、API Explorer 或 HTTP Swagger 文档的部署验收。

## 固定输入与判定

[Fixtures.cs](../tests/XmlDeploymentProbe/Fixtures.cs) 保持 C# 8.0 语法。脚本直接调用各 SDK 的真实 `csc.dll`，以相同 .NET 6.0.36 参考程序集、`/nullable:enable`、`/langversion:8.0` 和确定性编译设置生成 DLL 与 XML。泛型用例只取真实编译 XML 中对应的源、目标两个成员；显式用例仅将同一 `<inheritdoc/>` 加上真实源成员 `cref`。泛型方法 ID 包含编译器生成的双反引号和方法元数，不使用 Swashbuckle 的旧名称作为输入。

输入包含同一源接口的两组实参绑定：`ISource<TLeft?, int>` 与 `ISource<TRight, string>`。正例覆盖返回值、参数、属性及泛型方法，检查 `<typeparamref>`、`<paramref>` 和 `<param>` 的目标名称。反例覆盖目标注解不一致、源返回值 `[MaybeNull]` 与目标 `[NotNull]` 的不同流分析契约，以及 `#nullable disable` 未知注解。每种输入分别验证隐式和显式 `cref`。

拒绝判定同时检查异常类型、具体原因、目标 compiler ID 和当前 XML 路径：隐式路径必须说明没有找到可证明的继承接口成员；显式路径必须说明 `TElement` 来源绑定存在歧义。任意异常、成员丢失或 XML 文件缺失均不能算作受限拒绝通过。探针还先校验两个构造接口、声明成员、真实 `[MaybeNull]` 特性和参数名称仍存在；文件模式另校验 PE 的 MVID 与已加载模块一致。

默认接口样本为 `IDefaultExplicit<TElement>` 显式实现根接口的 `Transform(rootValue)`，C# 8 方法体接收改名后的 `explicitValue`；子接口同时继承一个具有同名方法的 `IDefaultDecoy<TElement>`。输入同时保留根槽位、同名干扰槽位和目标的真实编译 XML。可读时必须继承根槽位摘要，将 `<param>`、`<paramref>` 都改为 `explicitValue`，并排除干扰槽位内容；内存/捆绑元数据不可读时必须准确拒绝，不能按同名方法猜测。该样本不含 `typeparamref`，与可空泛型替换边界独立。探针还检查真实私有、虚拟、非抽象接口方法体和两个继承接口均保留。

更新后每个可读单元有 20 项检查，每个无文件位置单元有 21 项检查。额外对照验证显式 `cref` 的纯文本摘要能够展开，并验证内存/捆绑程序集未提供显式 XML 路径时返回准确的路径要求诊断。纯文本对照不涉及泛型引用替换或默认接口隐式槽位推导，不能据此推断完整兼容性。

## 预期兼容范围

| 加载或发布方式 | XML 来源 | 模块元数据预期 | 直接可空泛型绑定 | 受限反例 | 默认接口显式实现 |
| --- | --- | --- | --- | --- | --- |
| `LoadFromAssemblyPath`，.NET 6 / .NET 10 | 显式 compiler XML | 可读且 MVID 一致 | 等价正例通过 | 准确诊断拒绝 | 继承根槽位并重命名参数 |
| `AssemblyLoadContext.LoadFromStream`，.NET 6 / .NET 10 | 显式 compiler XML | 没有模块文件 | 保守拒绝泛型引用替换 | 准确诊断拒绝 | 拒绝槽位推导，不按同名猜测 |
| .NET 10 `SelfContained=true` | 发布目录的外部 XML | 可读且 MVID 一致 | 等价正例通过 | 准确诊断拒绝 | 继承根槽位并重命名参数 |
| .NET 10 `PublishSingleFile=true` | 发布目录的外部 XML | 托管程序集被捆绑，没有模块文件 | 保守拒绝泛型引用替换 | 准确诊断拒绝 | 拒绝槽位推导，不按同名猜测 |
| 单文件 + `IncludeAllContentForSelfExtract=true` | 发布目录的外部 XML | 提取后的模块文件 | 等价正例通过 | 准确诊断拒绝 | 继承根槽位并重命名参数 |
| .NET 10 `PublishTrimmed=true`、`TrimMode=full`，显式保留探针程序集 | 发布目录的外部 XML | 裁剪后 PE 可读且 MVID 一致 | 等价正例通过 | 准确诊断拒绝 | 继承根槽位并重命名参数 |
| 上述裁剪设置 + 默认单文件捆绑 | 发布目录的外部 XML | 没有模块文件 | 保守拒绝泛型引用替换 | 准确诊断拒绝 | 拒绝槽位推导，不按同名猜测 |

本地可用的固定编译器为 SDK 3.1.426 / Roslyn 3.7.0、SDK 6.0.428 / Roslyn 4.3.1、SDK 8.0.424 / Roslyn 4.11.0 和 SDK 10.0.400 / Roslyn 5.9.0。四个编译器分别在 .NET 6 与 .NET 10 宿主执行文件、内存加载，共 16 个交叉单元；另加两个宿主自身文件加载和五个 .NET 10 `win-x64` 发布单元，更新后默认共 23 个单元、470 项检查。完整 compiler 版本、哈希、运行时、模块位置与 MVID 以每次证据清单为准。

## 重复执行

在仓库根目录使用 PowerShell 7 执行：

```powershell
./eng/verify-xml-deployment.ps1 -RunName final-candidate-01
```

该命令要求上述固定 SDK、.NET 6.0.36 参考包、.NET 6 / .NET 10 运行时以及 `win-x64` 10.0.11 自包含/裁剪发布依赖。参数可显式调整本机已安装版本，但调整后属于不同环境的证据，不能合并为原固定矩阵通过。缩小到单一宿主的开发诊断命令为：

```powershell
./eng/verify-xml-deployment.ps1 -RunName diagnostic-net10-01 `
    -CompilerSdkVersion 10.0.400 -Frameworks net10.0 -SkipPublish
```

每次必须使用新的 `RunName`。脚本将全部输出隔离到 `artifacts/xml-deployment-20261212/<RunName>/`，拒绝复用已有目录；`manifest.json` 保存源码范围前后哈希、编译器与二进制身份、逐命令参数、退出码、耗时、逐单元结果及日志路径。运行期间源码范围变化会使 `candidateConsistent=false`，该次结果不能作为一个最终候选的通过证据。缺 SDK、构建/发布失败、运行失败或超时均导致脚本非零退出，不会把缺失发布环境记为兼容通过。

## 本地证据与边界

2026-12-12 在 Windows 10.0.19045 x64、.NET 6.0.36 / .NET 10.0.11 本机实际执行更新后的完整矩阵，结果为 **23/23 个单元、470/470 项检查通过**，脚本退出码 0，`candidateConsistent=true`，见 [default-interface-final-v1 清单](../artifacts/xml-deployment-20261212/default-interface-final-v1/manifest.json) 和 [完整命令与逐单元结果表](../artifacts/xml-deployment-20261212/default-interface-final-v1/summary.md)。新增默认接口单元在 13 个元数据可读组合中正确继承根槽位、重命名参数并排除同名干扰，在 10 个内存/捆绑组合中准确保守拒绝。

运行后另行复核全部 14 个相关源码、7 个运行二进制及 8 个 DLL/XML 编译样本哈希，全部与清单一致；每个默认接口用例的实际诊断和结果文件哈希见 [evidence-verification.json](../artifacts/xml-deployment-20261212/default-interface-final-v1/evidence-verification.json)。该证据绑定到明确的源码和二进制范围，不是整个未提交工作区的发布认证；相关代码、探针或运行环境变化后，最终候选应使用新 `RunName` 复测。

| 本地执行组 | 单元 / 检查 | 证据 |
| --- | --- | --- |
| 四个编译器 × .NET 6 / .NET 10 文件加载 | 8/8，160/160 | [清单中的逐单元路径](../artifacts/xml-deployment-20261212/default-interface-final-v1/manifest.json) |
| 四个编译器 × .NET 6 / .NET 10 内存加载 | 8/8，168/168 | [内存加载示例结果](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/net10.0-10.0.400-memory/result.json) |
| .NET 6 / .NET 10 宿主自身文件加载 | 2/2，40/40 | [net6](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/net6.0-self/result.json)、[net10](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/net10.0-self/result.json) |
| 五种真实发布和运行 | 5/5，102/102 | [自包含](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/self-contained/result.json)、[单文件](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/single-file/result.json)、[提取单文件](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/single-file-extracted/result.json)、[裁剪](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/trimmed-rooted/result.json)、[裁剪单文件](../artifacts/xml-deployment-20261212/default-interface-final-v1/cells/trimmed-single-file-rooted/result.json) |

初始开发诊断 [diagnostic-net10-v1](../artifacts/xml-deployment-20261212/diagnostic-net10-v1/manifest.json) 不是通过证据：它发现旧 helper 与真实泛型方法 compiler ID 不一致，并用于修正探针的 ID 输入和拒绝诊断断言。生产代码统一修正真实 ID 后，扩展默认接口样本之前的 [deploy-matrix-v1](../artifacts/xml-deployment-20261212/deploy-matrix-v1/manifest.json) 曾通过 447 项检查，历史结果保持原样，不作为新增样本的证据。新增样本的四编译器准备记录见 [default-interface-prep-v1](../artifacts/xml-deployment-20261212/default-interface-prep-v1/manifest.json)；当前完整结果以 `default-interface-final-v1` 为准。

裁剪探针使用 `TrimmerRootAssembly` 显式保留探针程序集，包括反射模型和链接的 XML 组件。它验证这一已声明配置，不证明未保留控制器/模型时仍可运行，也不声明 NativeAOT 支持。实际发布保留了单文件 `IL3000` / `IL3002` 及裁剪 `IL2026` / `IL2070` / `IL2072` / `IL2075` 等警告，详见 [单文件发布日志](../artifacts/xml-deployment-20261212/default-interface-final-v1/publish/single-file/publish.log) 和 [裁剪发布日志](../artifacts/xml-deployment-20261212/default-interface-final-v1/publish/trimmed-rooted/publish.log)，本轮未抑制这些警告。默认单文件和内存加载的元数据不可读属于本次已验证的兼容边界，当前策略不推断缺失的注解或默认接口实现槽位；需要这些能力时可选择普通文件部署，或单文件完整提取并提供独立 XML 文件。

本探针不覆盖自定义编译器、F#/VB、动态生成程序集、所有旧运行时、损坏/加密 PE、权限拒绝、任意 linker 描述文件、完整包的传递依赖、NativeAOT 或真实生产部署。默认接口部署单元限定为根接口显式默认实现及同名干扰，不代表全部菱形继承和重新抽象化组合的部署验收。已编译的纯文本 XML 可以显式 `cref` 展开；需要类型参数映射或默认接口隐式槽位推导时仍须保留匹配的可读元数据。其余语义以核心单元测试及当前功能说明为准。
