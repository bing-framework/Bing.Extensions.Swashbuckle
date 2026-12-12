# 优化项的实现与边界

日期：2026-12-02。当前矩阵见 [功能状态](feature-status.md)，历史审查保留原结论。

## 缓存启用依据（O02）

`CachePerformanceProbe` 使用真实 SwaggerGenerator 和隔离快照还原路径，覆盖 50/500/2000 个接口，另加入明确可重现的 CPU 过滤器成本。探针预热 3 次，记录总耗时和当前线程分配量，不用机器相关的固定阈值判定通过。它是合成工作负载，不是生产性能承诺，也不是旧 API 的虚构基线。

本次 net10.0/.NET 10.0.11 独立测量如下，原始证据 `artifacts/followup-closure/tests/cache-probe-isolated.trx`。测量期间未并行启动本任务的构建或浏览器作业：

| 接口数 | 次数 | 过滤器工作量 | 直接生成总 ms | 缓存还原总 ms | 直接生成分配 bytes | 还原分配 bytes |
| --- | --- | --- | --- | --- | --- | --- |
| 50 | 40 | 0 | 16.91 | 21.62 | 16094368 | 29931096 |
| 500 | 20 | 0 | 26.91 | 83.73 | 79694496 | 131607456 |
| 2000 | 10 | 0 | 367.62 | 1060.78 | 160341584 | 293345832 |
| 500 | 20 | 50000000 | 845.39 | 91.93 | 79852928 | 131649280 |

对简单文档，序列化快照还原可能更慢、分配更多；昂贵过滤器的重复执行成本足够高时缓存才有优势。建议保留默认显式开启方式，在目标应用上比较实际文档和过滤器，不因接口数量单独判断。隔离副本避免跨请求修改泄漏的语义不变；本次没有以共享可变对象换取速度。测量会受本机负载影响，最终候选的独立探针结果记录在当前状态文件。

## 离线阅读（O03）

HTML 增加有效参数表（操作级覆盖路径级）、请求体、响应表、模型链接/索引、可展开示例和本地搜索。Markdown 同步提供参数/响应表及模型索引。完整 JSON 始终保留。HTML 的文档文本编码后输出，不把示例作为 HTML 执行；只运行固定的本地搜索脚本，不请求网络。

回归覆盖不可信 HTML、参数覆盖、模型链接与 Markdown 表格转义；浏览器以断网模式验证搜索、清空恢复、390px 布局及长模型名称换行。当前阅读层不展开所有外部引用，也不提供离线 Try it out。

## SDK 数值支持（O04）

> 2026-12-02 后续修复：R07 已关闭。整数及有限整数 Decimal 统一检查范围；`10000000000000000`、`10000000000000000.0`、`1e16` 均报告安全整数风险。13 项测试及 CLI 原字节/哈希校验通过；非有限数受控拒绝，小数舍入独立报告。见 [闭环报告](optimization-closure-2026-12-02.md)。

| 类型/范围 | 公开 JSON/YAML | 当前 C# SDK | 当前 TypeScript SDK |
| --- | --- | --- | --- |
| 安全整数 ±(2^53−1) 内 | 保留原值 | 生成类型范围内可用 | number 可精确表示整数 |
| 超过 JS 安全整数、但在 Int64 内 | 保留原值 | long 可精确表示；须检查生成类型 | number 不能保证精确 |
| UInt64.MaxValue 枚举 | 精确保留 18446744073709551615 | NSwag 14.7.1 生成 long 枚举无法编译 | number 精度不足 |
| decimal 小数 | 保留原始十进制文本 | 当前生成器可能选 double，应审查 | number 为二进制浮点，可能舍入 |

新增 `eng/sdk/check-numeric-boundaries.py` 输出 JSON Pointer、精确文本、风险及源 SHA256；`--fail-on-risk` 可作为项目门禁。它扫描文档中的数字，包括示例，因此属于保守预检，不承诺完整的类型推导。 输出路径必须与输入文件不同：同一路径、指向输入的硬链接和符号链接输出会被拒绝。报告先写入临时文件，再原子替换目标。

```powershell
python eng/sdk/check-numeric-boundaries.py artifacts/fluentvalidation/openapi/openapi-v1.json artifacts/fluentvalidation/sdk-numeric-report.json --fail-on-risk
```

工具不改写公开契约。本仓库保留完整 SDK 输出，另用明确标注的受支持范围 fixture 排除 UInt64 最大枚举成员，以验证其他 API 的生成、编译和 HTTP 行为。生产大整数方案应在 API 契约中明确选择字符串，或配置兼容的生成类型/序列化器并验证端到端；不能静默截断、钳制或宣称 bigint 能直接替换 JSON number。

## 预注册回调（O05）

```javascript
// 由宿主本地脚本设置，在 Swagger 初始化之前加载。
window.BingSwaggerCallbackRegistry = {
  trace: async function (request) { return request; },
  ready: function () { /* 页面就绪 */ }
};
```

```csharp
ui.InjectJavascript("./callbacks.js");
ui.UseRegisteredCallbacks(requestInterceptor: "trace", onComplete: "ready");
```

需要使用本库自定义首页（`EnableCustomIndex=true`）。注册表只接受自身拥有的函数属性；缺失函数及遗留字符串回调/插件明确失败。函数身份与 Promise 保留。配置先序列化为 JSON 字符串，兼容上游 source-generated UI 序列化器。

VM 禁止字符串代码生成与真实浏览器无 `unsafe-eval` 两条路径均有验证。首页仍有内联初始化代码，完整 CSP 需要宿主提供 hash/nonce 或管理自定义首页；示例的 `unsafe-inline` 仅用于演示“不需要 unsafe-eval”，不宣称已消除所有 inline。

## 示例 Provider 生命周期（O06）

`ISwaggerExamplesProvider<T>` 随每次生成创建的 DI scope 解析并同步释放，同一次生成按 Provider/模型缓存调用结果。它是同步 Swagger 过滤器，Provider 及其 scoped 依赖必须支持同步释放，不能只实现 `IAsyncDisposable`。不要在示例构造阶段访问真实业务系统；使用预先准备的确定性数据。此约束已写入接口 XML 文档。

## 可重复的可选包消费门禁（O08）

`pwsh -File eng/verify-optional-package-consumer.ps1` 动态读取现有 PackageVersion，打包 core/Scalar/Aggregation 后，在独立目录创建 feed/cache/obj/bin。三个 Bing 包只从本轮本地源恢复，并核对 nupkg、NuGet 缓存、输出与实际加载 DLL 的 SHA256；consumer 不包含 ProjectReference。

五个真实 loopback HTTP 检查覆盖 Scalar HTML、本地脚本原字节、当前应用 Swagger 文档、已注册聚合成功和未知 ID 的 404/无额外上游请求。第三方包可从 nuget.org 恢复；脚本 fixture 只验证传输，Scalar 原生调试另由浏览器验收。

已有包可用 `-SkipPack -PackageDirectory <目录> -PackageVersion <版本>` 检查；不改源版本，始终使用新缓存。CI 上传报告、日志和 nupkg，不上传巨大缓存。远程 CI 是否执行归 E01，不能从本地 PASS 推导。

## 离线引用和模型搜索（O09）

HTML/Markdown 可解析当前文档的本地参数、requestBody、response 引用，解析后按位置和名称应用操作级参数覆盖。支持 JSON Pointer 的 `~0`/`~1`、URI 编码及规范数组下标，最多 64 次跳转；非法下标（包括尾部 NUL）、循环、缺失及外部引用保留原始文本，不联网。不会合并 allOf/oneOf 或展开完整外部引用图。

HTML 模型区增加属性/必填/类型/说明表和独立搜索，搜索匹配模型及属性文本；接口计数保持独立。模型链接只指向实际存在的本地模型，点击后清除模型筛选并打开目标；特殊模型名的 DOM id 与片段编码保持一致。递归模型通过链接保留，不无限展开。

net6/net10 Export 各 28 项通过；真实 FV 文档的断网浏览器验证搜索、清空、跳转展开和 390px 布局。样例模型可能没有 OpenAPI required 列表，因此表中“否”只反映规范声明，不替代实际业务验证。

## 尚未实施功能的方案

CSP、缓存重构、大整数 SDK、异步依赖、替代 UI、高级聚合、PDF/Word 与租户文档的逐项方案、兼容边界及验收标准见 [优化方案](optimization-solutions-2026-12-02.md)。方案已交付，功能代码仍单独列为 DEFERRED。
