# FluentValidation R01 / R02 修复记录

日期：2026-12-02。保留现有工作区实现，不修改版本号、暂存区或提交历史。

## R01：浮点范围的 decimal 投影

状态：`CLOSED`。

根因是 `Convert.ToDecimal(double/float)` 会缩短有效位。`0.10000000000000002d` 被投影成 `0.1m`；合法的独占范围 `(1d, 1.0000000000000004d)` 被压缩成空区间；极小数还可能静默变成零。

现在先读取 `R` 往返格式，再解析为 decimal，并将 decimal 文本解析回原浮点类型验证数值相等。能够往返的边界保留其精度；超出 decimal 范围、下溢、无法保持往返精度、NaN 和无穷值均跳过整条比较或范围规则，发出 `NUMERIC_PRECISION`。该诊断包含操作、验证器和成员，可通过 `Errors.Add("NUMERIC_PRECISION")` 升级为文档生成异常。整数及 decimal 边界沿用精确转换。

限制：OpenAPI.NET 的范围字段使用 decimal，无法表达所有 IEEE 754 值。这里保证发布的十进制值能还原相同的 float/double，不宣称输出浮点二进制值的完整有理数展开；无法往返的规则需要宿主保留运行时验证。

## R02：只解析被选择的验证器

状态：`CLOSED`。不可辨识的接口注册属于明确拒绝的边界。

根因是 `GetServices(IValidator<T>)` 会在筛选目标类型之前构造同模型的全部注册。未选验证器的构造副作用、缺失依赖或异常会使文档失败。

现在优先通过选中验证器的具体服务类型解析，由容器保持该注册原有的 Singleton / Scoped / Transient 生命周期及释放归属。适配器不使用 `ActivatorUtilities` 重建验证器。未注册具体类型时，只有最后一个非 keyed 的 `IValidator<T>` 描述符明确声明选中实现类型，或持有该类型的已知实例，才解析一次该接口。较早的接口注册、不透明接口工厂、缺少注册元数据等情况会在构造前抛出 `VALIDATOR_REGISTRATION`，提示注册具体类型；不执行工厂来猜测返回类型，不枚举其余验证器。

多验证器或接口工厂场景应为文档选择注册具体服务类型，例如：

```csharp
services.AddScoped<CreateOrderValidator>();
services.AddScoped<UpdateOrderValidator>();
services.AddSwaggerFluentValidation(options =>
    options.AddModel<OrderRequest, CreateOrderValidator>());
```

宿主仍按自身需求注册运行时 `IValidator<OrderRequest>`。具体类型与接口是两个独立的 DI 注册；如果需要共享实例，宿主负责明确配置其关系。

注册表在容器首次生成文档时按该应用的服务集合创建快照，验证器可以在 `AddSwaggerFluentValidation` 前后注册；顺序不会造成额外验证器构造。接口多注册的顺序决定是否能安全解析最后一项，较早选中项应增加具体类型注册。按正常 DI 约定，构建容器之后不再修改该服务集合；自定义容器无法提供对应注册元数据时使用具体类型注册。keyed-only 或 open-generic-only 注册同样使用具体类型的非 keyed 注册作为文档入口。

## 正式验证

新增测试共享给 FV11 和 FV12 两个项目。首轮仅运行两个新增测试类，原代码 22 项中 18 失败、4 通过；修复后该定向集合 22/22 通过。随后补充单精度下溢、decimal 精度损失及诊断升级覆盖，新增测试总计 25 项。

| 测试格 | 结果 | TRX |
| --- | --- | --- |
| FluentValidation 11 / net6.0 | 62 通过，0 失败，0 跳过 | `tests/Bing.Extensions.Swashbuckle.FluentValidation.Tests/TestResults/fixes-20261202/FV11-net6.trx` |
| FluentValidation 11 / net10.0 | 63 通过，0 失败，0 跳过 | `tests/Bing.Extensions.Swashbuckle.FluentValidation.Tests/TestResults/fixes-20261202/FV11-net10.trx` |
| FluentValidation 12 / net10.0 | 63 通过，0 失败，0 跳过 | `tests/Bing.Extensions.Swashbuckle.FluentValidation12.Tests/TestResults/fixes-20261202/FV12-net10.trx` |

适配器 Release 编译通过全部五个目标：netstandard2.0、netcoreapp3.1、net5.0、net6.0、net10.0。编译仅出现核心库既有的 `DataContract.EnumValues` 过时警告（6 项），无错误。net5.0 本机未安装运行时，本轮不追加其运行测试。公开 API、目标框架及包依赖未变；未运行无关核心全套、性能测试、外部 CI 或真实 NuGet 发布验证。

最终状态：`IMPLEMENTATION_STATUS=PASS`，`TEST_STATUS=PASS`，本范围 `OPEN_ACTIONABLE=0`。外部 CI / 发布证据仍由整体集成阶段记录，不触发本范围继续修复。
