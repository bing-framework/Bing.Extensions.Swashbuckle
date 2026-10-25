# OAuth 授权存储安全修复

日期：2026-10-25。当前任务仅修复上次安全复查确认的 S01、S02；历史复现保留在 `artifacts/security-review/`。保留工作区已有修改，不提交、不发布、不改包版本。

## 计划与影响分析

1. 补充 Node 回归：OAuth 原始凭据过滤、旧记录清理、退出后迟到请求/弹窗、重新授权、其他方案隔离及异步宿主插件。
2. 修复授权存储插件：白名单持久化；清理当前 UI 托管方案的现有 v3 OAuth 记录；按方案使退出前的 OAuth 请求失效。
3. 扩展实际 Swagger UI 浏览器回归，验证 Session/Local、旧记录升级、迟到 token HTTP 响应、刷新及 Try it out；更新接入说明。
4. 执行一次范围内 Review，只有存在可执行问题才进入下一轮修复，最多三轮。

受影响生产代码仅 `authorization-storage.js`，为嵌入资源；不修改 C# 公共接口、目标框架、依赖图、文档生成或缓存算法。先运行 Node 定向测试，再构建 .NET 10 示例并执行现有 Session/Local 浏览器流程。C# 全量测试、SDK、依赖审计和缓存性能探针的范围未变，不重复执行。

## 当前问题与验收

| 编号 | 状态 | 验收 |
| --- | --- | --- |
| S01 | CLOSED | 两种存储只保存白名单字段；清理当前 UI 托管方案的旧 v3 OAuth 记录（包含其他文档）；已有 Token/flow 恢复；Bearer/API Key 保持正常 |
| S02 | CLOSED | 退出前的 token/popup 结果失效；新授权成功；其他方案和文档记录保留；异步宿主插件及存储恢复完成后仍检查退出状态 |

## 验证证据

Candidate：基础提交 `ca4014eef9170b41c96f50a095b4afc85c7a56af` 上的当前未提交工作区，仅本轮列出的 JS、测试和文档有新增改动。环境：Windows、Node 22.22.0、.NET SDK 10.0.400、Edge；构建示例为 Release/net10.0。

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 初始安全回归 | 20 通过、9 失败，新增用例复现 S01/S02 | `artifacts/oauth-security-fixes/node-before.txt` |
| 第一轮修复 | 29/29 通过；Session/Local 浏览器通过 | `node-after.txt`、`browser-round1.txt` |
| 第二轮时序回归 | 异步存储恢复后退出场景修复前 29/30，修复后 30/30 | `node-review-before.txt`、`node-final.txt` |
| 最终示例构建 | 通过，0 错误、2 警告 | `build-final.txt` |
| 最终真实 Swagger UI | Session/Local 均通过，各 4 次 OAuth token 请求，控制台错误 0 | `browser-final.txt`、`browser/result-Session.json`、`browser/result-Local.json` |
| 静态与独立复核 | JS 语法检查、git diff --check 通过；第二轮独立复核无可执行问题 | 本轮工具记录 |

上表缩写路径均位于 `artifacts/oauth-security-fixes/`。最终浏览器截图为 `browser/swagger-oauth-Session.png`、`browser/swagger-oauth-Local.png`；没有把旧失败截图混入当前证据。

浏览器使用示例交付的真实 Swagger UI 和嵌入脚本，本地模拟 OAuth 服务。覆盖新存储脱敏、注入旧 v3 密钥后的刷新清理、Token/flow 恢复、Try it out 的 Bearer 头、文档隔离、单方案退出、迟到 HTTP 响应和重新授权。迟到响应等待授权动作完成计数，不以固定延时判断成功。Node 另外覆盖 popup 回调、其他 OAuth 方案的进行中请求、异步插件返回值/异常、异步存储恢复及 Session 不访问 localStorage。

CI 已有 Node 与浏览器任务，会包含此次新增用例；本轮未运行远程 GitHub Actions。

## 最终状态与轮次

第一轮修复 S01/S02，9 个新增安全用例和浏览器均通过。主复核用新测试确认异步存储恢复可以晚于退出完成，仍属于 S02；第二轮仅修复此路径，并重新执行受影响的 Node、示例构建和浏览器验证。独立复核后 `OPEN_ACTIONABLE = 0`，停止自动修复。

Task：OAuth storage security；Round：2/3；Implementation：2/2。

Local Gates：4/4（定向测试、构建、浏览器、复核/文档）；外部发布验证待 CI。

Changed Scope：`authorization-storage.js`、`tests/javascript/authorization-storage.test.cjs`、`tests/browser/oauth-storage.cjs`、README、升级说明和本状态清单。

Validation Run：L0 语法/差异检查及示例构建通过；L1/L2 授权存储测试 30/30；L3 实际 Swagger UI 两模式通过；L4/L5 不适用。

Reused Evidence：未受本次变更影响的 C# 逻辑、五目标兼容性、SDK、依赖审计与缓存性能保留原历史证据；不将其标记为本轮新运行。

- Completed：S01/S02 修复、10 个新增 Node 回归、真实 Swagger UI 两模式验证、升级清理说明、独立复核。
- Open Actionable：无。
- Blocked Approval：无。
- Blocked External：GitHub Actions 未执行；不以重复本地测试替代远程 CI。
- Not Applicable：无 C# 契约、依赖图或缓存热路径变更，不重跑全量矩阵、打包和性能探针。
- Accepted Limitations：Token 持久化仍遵循用户选择的 Session/Local 模式；仅清理当前 UI 路径的托管方案和所选存储。原始凭据不再持久化，自定义 Token 响应字段不恢复。
- Verified Boundaries：Session 不访问 localStorage；退出按方案隔离，其他文档记录保留。
- Deferred：真实外部身份平台、生产环境专项测试和其他功能扩展。

No-Progress Check：CHANGED；Next Action：STOP。Goal Status：STOPPED_BLOCKED（本地代码修复完成，远程 CI 尚未运行）。没有提交、推送、发布或修改发布版本号。
