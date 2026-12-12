# F06 XML 扩展验证记录

2026-12-12（Asia/Shanghai）。Task: F06-XML-EXTENSIONS，Round: 1。Implementation: **6/6 (100%)**，Release Gates: **0/5 (0%)**。这里的分母是本轮六项交付，不是整个项目或发布批准。见 [功能索引](feature-status.md)、[接入与迁移](document-delivery.md) 和 候选清单（`artifacts/xml-extensions-20261212/candidate-manifest.json`）。

## Completed

- [x] 复合实参：按编译器标记先序还原节点树，递归替换具体引用、数组和嵌套泛型。声明的 `T?` 只提升实参根节点的可空性；内层标记必须分别相符。验证相同、根冲突、元素冲突和深层冲突。
- [x] 约束和流分析：方法约束按位置及替换后类型检查；输入、输出、条件和成员集合独立比较。参数条件引用按序号比较，支持改名。编译器泛型方法 ID 优先，歧义旧别名不参与推断。
- [x] 特殊部署：四个真实编译器、文件与内存加载、单文件和保留模型的裁剪，见 [兼容矩阵](xml-deployment-matrix.md)。既验证正例，也断言拒绝原因和目标成员。
- [x] 接口分派：用 `MethodImpl` 识别实例方法、属性和索引器的显式默认实现、重新抽象化；最具体的有文档祖先优先，互不可比的已记录分支要求 `cref`。运行时调用与文档继承分别验证。
- [x] 选择器：可选 `UseXPathSelectors` 提供 XPath 1.0 节点集查询和深层继承，支持分组、混合路径和前缀。隔离来源成员并复用循环、节点、字符预算。
- [x] 命名空间：可选 `StrictNamespaceMatching` 区分标准与扩展标签，不把扩展指令当成继承操作。两个选项相互独立，默认均为 `false`。

## Changed Scope 与影响

风险 HIGH：共享核心 XML 文档构建、反射成员索引、签名消歧和两个公开可选设置，影响下游使用方。保留现有包依赖、目标框架及版本；没有批准或刷新公共 API 基线。新增的部署探针独立链接 XML 生产源码，不能替代正式包的消费验收。候选为 `38b8e542890ef3535aee1f52b47cd707427071db` 加当时的工作区；清单包含对应 XML 源码与测试、五个核心 Release 二进制、两个测试二进制及明确的最终 TRX/日志哈希。

## Validation Run

| 等级 | 范围 | 最终结果 |
| --- | --- | --- |
| L0 | 变更空白、接入文档和证据链接、候选哈希、探针脚本语法 | 通过 |
| L1 | 定向回归（`artifacts/xml-extensions-20261212/focused-final.trx`） | net10 325/325；为全套子集，不重复累计 |
| L2 | 核心完整测试，包含在 L4；五目标重建（`artifacts/xml-extensions-20261212/core-final.log`） | net6 727/727、net10 729/729；netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0 构建通过，既有 10 条 CS0618 |
| L3 | 独立部署探针（`artifacts/xml-deployment-20261212/default-interface-final-v1/summary.md`） | 23/23 单元、470/470 检查；候选一致性（`artifacts/xml-deployment-20261212/default-interface-final-v1/evidence-verification.json`） |
| L4 | 解决方案（`artifacts/xml-extensions-20261212/solution-01.log`） | 8 份 TRX，1814/1814，0 跳过；核心 1456、Aggregation 113、Scalar 54、FluentValidation 11/12 合计 191 |
| L5 | 正式性能、并发与容量阈值 | 不适用；不从功能测试推导性能结论 |

主要命令（从仓库根执行；复跑时应使用新结果目录和 RunName）：

```powershell
dotnet build src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj -c Release --no-restore -t:Rebuild
dotnet test Bing.Extensions.Swashbuckle.sln --no-restore --logger trx --results-directory artifacts/xml-extensions-20261212/solution-01
./eng/verify-xml-deployment.ps1 -RunName default-interface-final-v1
```

Reused Evidence：本轮核心、依赖项目和部署矩阵均有当前候选证据。早期失败用例、首轮 447 项部署检查、旧目标比较器探针和历史报告只用于追溯，不计入本轮通过数。最后只调整文档和证据索引，不重跑无关套件。

## TODO 与边界

- **Open Actionable:** 无。
- **Blocked Approval:** A01、D04-ADOPT，保留原批准流程。
- **Blocked External:** E01、E03、D03-PROD，仍需外部环境或目标系统证据。
- **Not Applicable:** 本轮不变更安装包版本、依赖或性能基线；不执行 L5。
- **Accepted Limitations:** 复合类型参与签名比较，但不能伪装为单个目标类型参数引用。只比较已声明的流分析契约；不执行方法体。XPath 只接受可合并的节点集，不承诺任意表达式的求值时间上限。
- **Verified Boundaries:** 13 个可读场景和 10 个元数据不可读场景均符合预期。仅对依赖缺失证据的路径保守拒绝；无需映射的显式纯文本引用仍可用。裁剪结果只适用于已保留反射模型的配置，发布分析警告见部署矩阵。
- **Deferred:** 未验证任意裁剪策略、NativeAOT、其他语言编译器及静态接口分派，不作为本轮兼容承诺。

No-Progress Check: CHANGED。Next Action: STOP。Goal Status: COMPLETED（本轮实现）。Release Status: BLOCKED_EXTERNAL_AND_APPROVAL。
