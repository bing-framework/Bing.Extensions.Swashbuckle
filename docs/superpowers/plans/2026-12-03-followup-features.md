# 后续整体功能实施计划

日期：2026-12-03（Asia/Shanghai）。用户授权按 O10 → D05 → D03 → D04 → D02 → D06 顺序推进，UI 沿用现有 Scalar。基线为 HEAD `38b8e542890ef3535aee1f52b47cd707427071db` 加本轮开始前已有工作区；不得清理或覆盖既有改动。

遵循用户 GOAL_RULES：仅 OPEN_ACTIONABLE 进入修复；最多六轮，同一候选实验最多诊断和确认各一次。新证据写入 `artifacts/followup-20261203`，历史证据不覆盖。不提交、不推送、不升级版本或依赖、不更新契约基线、不自行批准性能阈值。用户指定子代理 `gpt-6.1-sol / max`，禁用 luna_worker。采用共享工作区的明确文件所有权，不另行重置工作树。

## 任务账本

| TODO | ID | 交付与验收 | 状态 |
| --- | --- | --- | --- |
| [x] | ASYNC-01 / O10 | 应用独立异步准备协议、不可变字符串快照、独立异步 scope、取消和释放、并发/嵌套隔离、普通缓存旁路；导出复用入口 | CLOSED |
| [x] | ASYNC-02 / O10 | 可选版本快照发布/读取协议，原子发布、失败保留完整旧值、首次未就绪和过期明确；宿主负责调度 | CLOSED |
| [x] | EXPORT-01 / D05 | 独立离线 HTML→PDF/DOCX CLI，固定浏览器、纯文本阅读模型、打印样式、模型/示例展开、页码和目录链接；保真及原子单文件输出 | CLOSED |
| [x] | CACHE-01 / D03 | 保持现有缓存隔离和键语义，实施可选恢复候选并与现有路径同语义测量；默认不在未批准收益时更改 | CLOSED |
| [x] | SDK-01 / D04 | 独立显式数值协议/精确客户端方案，覆盖极值、nullable/数组/字典及实际 HTTP 往返；现有业务契约不自动改写 | CLOSED |
| [x] | AGG-01 / D02 | 固定白名单下的显式命名空间与路由映射、引用/安全要求重写、冲突失败、完整构建后发布；动态发现/OAS3.1 单列边界 | CLOSED |
| [x] | TENANT-01 / D06 | 可信宿主身份协议、按租户/权限/配置版本的有界隔离快照、授权先于缓存、撤销与失败隔离，真实 HTTP 双租户验证 | CLOSED |
| [x] | REVIEW-01 | 受影响目标构建/测试/消费验证、独立审查、修复真实问题、更新索引及候选证据清单 | CLOSED |

## 设计决定

- 异步准备执行后仅冻结已物化的字符串元数据；实例级 AsyncLocal 访问器将快照传入同步过滤器的内部 scope。不能将 scoped 服务、validator、委托或可变对象保存在快照。新入口尊重宿主 Provider，但本库缓存发现构建 frame 时旁路，避免准备数据复用普通缓存键。
- 打印独立于 NuGet，复用已生成离线 HTML 的语义文本，不再以 JavaScript number 解析原始数值。PDF 与 DOCX 均使用同一阅读内容；禁止网络/执行来源脚本。DOCX 必须为真实 OOXML。每个输出使用同目录临时文件成功后原子替换，失败/取消保留旧文件。
- 缓存候选必须处理对象隔离、精确数字和未知扩展，未知类型明确回退，不能共享可变文档。无可靠收益时保留当前默认路径并记录测量。
- SDK 采用可选新契约或精确解析示例，不自动修改现有 schema/枚举、错误响应或业务字段。
- 聚合合并仅在显式服务器与路由映射下启用；所有上游成功且引用/冲突校验通过才生成结果。动态发现和 OpenAPI 3.1 不通过静默升级依赖实现。
- 租户上下文从宿主已认证身份解析；客户端不能直接指定缓存分区。静态服务级聚合保持独立，动态凭据不写入共享配置。

## 影响分析与证据选择

O10 涉及核心公共入口、DI、缓存 Provider、导出和过滤器数据流，风险 MEDIUM。先精准构建/生命周期/并发/缓存测试，再核心 net6/net10 完整测试和 FV 组合；核心五 TFM 构建确认旧 DI 兼容。D05 为独立 CLI/文件格式，风险 MEDIUM，运行解析/精度/失败输出测试及实际 PDF/DOCX 渲染检查。后续模块在开始实施时追加自身影响分析。

不重复运行未变 CSP/解析资源容量/SDK 性能证据；跨模块变更使相关证据失效时才扩大测试。最终记录源码、工具、程序集和证据哈希，明确本地与外部 CI 区别。

## 外部与产品边界

- A01：业务 API 契约基线由业务所有者批准，BLOCKED_APPROVAL。
- E01/E03：远程 CI、真实 IdP/Redis/代理环境，BLOCKED_EXTERNAL。
- D01：本轮使用现有 net10 Scalar 矩阵；额外 UI、旧框架扩展和跨 UI Token 复用仍为 DEFERRED。
- D02 的 Ocelot 发现适配、OpenAPI 3.1 依赖/模型升级需单独支持范围和兼容评审，不作为静态合并完成的隐含承诺。

## 执行记录

- 调研：Examples/FV 内部独立同步 scope 已确认；异步准备态不能依赖外层 scoped 实例共享。旧导出已支持 IAsyncSwaggerProvider 和 DisposeAsync，本轮复用其既有能力。
- D03 影响分析：仅核心缓存恢复分支、内部克隆器和显式选项；默认 JSON 未变。8 项对象/并发/数值/TTL 回归及四组同输入探针；保留额外常驻模型的内存取舍，不批准生产性能阈值。
- D02/D06 影响分析：新增 net10 聚合包可选 API、显式端点、隔离存储及 DI；核心/Scalar 不增加依赖。风险 HIGH（授权与引用）；选择整个聚合测试项目、双租户 Kestrel HTTP 与独立 nupkg 消费者。原解析资源防护未变，深嵌套独立进程证据复用。
- O10/D03 核心非性能：net6 202/202，net10 204/204；FV11 net6 63/63、net10 64/64，FV12 net10 64/64。本轮 package gate 构建核心五 TFM 并验证 8 个消费检查、3 个包与加载程序集身份。
- D05：8/8 CLI 测试，固定 Chromium PDF、原生 Word 只读打开 DOCX 并导出 PDF；共 52 页联系表和重点页检查，通过中文/130 行模型表/UInt64/decimal 文字提取验证。Linux/LibreOffice 与其他 Office 版本未在本轮验证。
- D04：27/27 投影工具回归，真实 NSwag 14.7.1 C#/TypeScript 生成编译；net6/net10 各运行两种客户端，每组 42 场景，共 168/168。主代理发现的符号链接目标与报告身份不一致已修复，真实链接拒绝和发布失败保留旧输出均通过。
- D06 追加并发入场/排队取消与总字节 LRU 淘汰用例，租户定向 11/11；之前全项目 90/90 对应生产源码未变，不为新增测试重复执行无关全套。
- REVIEW-01：独立复核核心生命周期、缓存及聚合/租户安全路径。FR02–FR04 均补回归后修复并经同一独立审查者确认关闭；未发现其他可执行问题。最终源码与证据身份见 `artifacts/followup-20261203/candidate-manifest.json`。
- FR02 影响分析：ChangedFiles=TenantDocumentStore 与发布锁回归；ChangedProjects=Aggregation/Tests；PublicContracts/Providers/TFMs/Packaging/Harness=不变；RuntimePaths=发布等待后的取消分类；AffectedDependents=租户 HTTP 504；RiskLevel=MEDIUM。先证明内部期限与调用方取消差异，再跑租户定向；更换受影响包并验证消费者，复用未变核心/FV/打印/SDK/性能证据。
- FR02：新增用例修复前内部超时失败、调用方取消通过；发布锁纳入原异常分类边界后，租户相关 13/13 通过。FR03 影响分析：仅聚合引用生成的 URI fragment 编码与 MergeTests；公共 API/TFM/依赖不变，RiskLevel=MEDIUM。增加含字面量百分号路径的本地/跨服务 operationRef 和 $ref 定位测试；先定向，两个运行时修复收口再做受影响聚合项目/包消费检查。
- FR03：本地/跨服务 operationRef 在有效源上均先 RED（解析到 null），补 URI fragment 编码后 MergeTests 13/13。Response $ref 指向 paths 的初始夹具被既有 Reader 拒绝，作为无效夹具诊断保留，没有扩大 Reader 能力。
- FR04 影响分析：仅 Merge 的隐式 discriminator 投影与生成预算；命名 oneOf/anyOf 分支及 allOf 继承索引取代全服务 schema 扩张；ChangedPublicContracts/TFMs/Dependencies=不变，RiskLevel=HIGH（模型语义/内存预算）。使用 100 个小模型的受控语义及增补预算回归，不运行大容量矩阵；通过后聚合完整项目和独立包消费者收口。
- FR04：实际分支/派生闭包与生成时共享预算已实现，15/15 MergeTests 通过；独立复核确认关闭。最终聚合全项目 98/98；仅重打受影响聚合包，复用字节相同的核心/Scalar 包，新隔离消费者 8 项检查、6 项 HTTP、3 个程序集身份全部 PASS。最终本地任务 8/8，OPEN_ACTIONABLE=0；外部验收与产品边界保持独立，不启动新修复轮。
