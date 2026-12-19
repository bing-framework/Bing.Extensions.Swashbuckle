# SDK 数值风险增量审查

`eng/sdk/check-numeric-boundaries.py` 只读源 JSON，逐个报告 JavaScript 非安全整数和 binary64 十进制舍入风险。它使用 Python 标准库，以 `int`/`Decimal` 保留待审查数值。可选的字段审查和旧报告比较只增加报告信息，不修改 OpenAPI、数值、SDK 或 wire 契约。

## 默认报告和严格门禁

Python 3.10+，从仓库根目录运行：

```powershell
python eng/sdk/check-numeric-boundaries.py openapi.json artifacts/sdk-numeric/current.json
python eng/sdk/check-numeric-boundaries.py openapi.json artifacts/sdk-numeric/strict.json --fail-on-risk
```

未启用新选项时，报告仍只有 `sourceSha256`、`status`、`findings` 三个顶层字段。`sourceSha256` 是源文件原始字节的 SHA-256，包含 BOM 和换行；`status` 只描述当前真实风险：无风险为 `PASS`，有任意风险为 `REVIEW_REQUIRED`。默认仅报告，退出 `0`；`--fail-on-risk` 在存在任意当前风险时退出 `2`，包括已审查或明确忽略的风险。

每个 finding 保留 `pointer`、字符串 `value`、`risk`；非安全整数还含 `exceedsCSharpInt64`。两类风险独立报告，同一数值可能同时产生两条 finding：

| risk | 含义 |
| --- | --- |
| `JAVASCRIPT_UNSAFE_INTEGER` | 整数数值超出 ±(2^53−1)，包括以小数或指数形式书写的整数 |
| `BINARY64_DECIMAL_ROUNDING` | 十进制值转为 binary64 后不精确，包含下溢和上溢 |

## 对具体字段记录审查

`--reviews reviews.json` 接受版本 `1` 的清单。以下只是合成字段的延期示例，未批准任何真实文档或基线：

```json
{
  "version": 1,
  "entries": [
    {
      "pointer": "/total",
      "risk": "BINARY64_DECIMAL_ROUNDING",
      "value": "0.1",
      "status": "DEFERRED",
      "reason": "合成示例：待 SDK-42 明确消费端精度要求"
    }
  ]
}
```

```powershell
python eng/sdk/check-numeric-boundaries.py openapi.json artifacts/sdk-numeric/reviewed.json --reviews reviews.json
```

清单中的 `pointer`、`risk`、`value`、`status`、`reason` 必须是字符串。`pointer` 是完整 JSON Pointer：根为 `""`，`~` 转义为 `~0`，`/` 转义为 `~1`，数组使用下标；没有通配符或按 schema 自动继承。每个 `(pointer, risk, value)` 只能有一条记录，三种显式状态都必须有非空白理由。

| review.status | 含义 | NEW/CHANGED 时阻断增量门禁 |
| --- | --- | --- |
| `UNREVIEWED` | 没有匹配的清单记录，由工具自动标记 | 是 |
| `REVIEWED` | 所有者已完成该精确字段值的处理审查，理由应指向证据或决定 | 否 |
| `IGNORED` | 所有者明确接受该精确字段值的风险，理由应说明适用范围 | 否 |
| `DEFERRED` | 已记录但尚未处理，理由应指向后续任务 | 是 |

启用审查或比较后，每条当前 finding 增加 `review` 对象，匹配时包含清单的 `status` 和 `reason`。全部真实 findings 仍保留，顶层 `status` 仍按真实风险决定。未匹配的清单记录完整列在 `unmatchedReviews`，便于发现旧值、删除字段或拼错位置；它们不会批准当前 finding。

从报告复制 `value`，按字符串精确匹配，不按数值等价扩展批准范围。例如报告中的 `10000000000000000`、`10000000000000000.0`、`1E+16` 是三个不同的审查值。`1e16` 的报告值是 `Decimal` 的字符串形式 `1E+16`，不保证逐字符复现源 JSON token。字段值、pointer 或风险类别变化后，原记录都不能自动用于新 finding。同一值产生两类风险时，需要分别记录决定。

## 与保存的报告比较

```powershell
python eng/sdk/check-numeric-boundaries.py openapi.json artifacts/sdk-numeric/current.json `
  --previous-report artifacts/sdk-numeric/previous.json `
  --reviews reviews.json
```

旧报告可以是未启用任何新选项时产生的默认报告。工具要求其中有合法 `sourceSha256` 和 `findings` 数组；每条旧 finding 的 `(pointer, risk)` 必须唯一。旧报告的审查、变化或门禁信息不继承到当前报告，当前审查只来源于本次 `--reviews` 清单。

比较按 `(pointer, risk)` 定位，再精确比较报告的字符串 `value`：

| change | 报告位置与含义 |
| --- | --- |
| `NEW` | 当前 `findings`：旧报告没有该 pointer/risk |
| `CHANGED` | 当前 `findings`：同一 pointer/risk 的 value 变化，另含 `previousValue` |
| `UNCHANGED` | 当前 `findings`：pointer/risk/value 均相同 |
| `REMOVED` | `comparison.removedFindings`：当前已没有旧 pointer/risk |

`comparison.previousSourceSha256` 标明比较使用的旧报告源身份；消失项只保留旧数值风险信息，不混入旧审查或变化状态。风险类别变化会表现为一条 NEW 和一条 REMOVED。数组重排按实际 JSON Pointer 下标比较，不猜测字段的业务身份。

## 只阻断新增或变化的未处理风险

```powershell
python eng/sdk/check-numeric-boundaries.py openapi.json artifacts/sdk-numeric/current.json `
  --previous-report artifacts/sdk-numeric/previous.json `
  --reviews reviews.json `
  --fail-on-new-risk
```

`--fail-on-new-risk` 必须显式提供 `--previous-report`。它只统计当前 NEW/CHANGED 且为 UNREVIEWED/DEFERRED 的 finding：计数大于零时退出 `2`，否则退出 `0`。报告增加 `incrementalGate`，包含 `status: "PASS" | "BLOCKED"` 和 `unhandledRiskCount`。不提供清单时，全部当前 findings 标为 UNREVIEWED。

UNCHANGED 和 REMOVED 不阻断增量门禁；已有风险仍可使顶层报告保持 `REVIEW_REQUIRED`，所以 `incrementalGate.status: "PASS"` 只表示此次增量通过。比较文件是固定历史输入，不是批准清单。采用哪份真实历史报告、以及哪些真实风险可接受，由所有者决定；工具不会生成或更新批准基线。同时提供 `--fail-on-risk` 时，只要仍有当前风险，严格门禁仍退出 `2`。

最小演示可以使用独立文件：旧文档为 `{"total":0.1}`，候选文档为 `{"total":0.2}`。先对旧文档产生普通报告，再把候选文档与该报告比较：`/total` 被标为 CHANGED，`previousValue` 为 `"0.1"`。上面的延期清单只匹配旧值，因此候选 finding 是 UNREVIEWED、旧记录出现在 `unmatchedReviews`、增量门禁为 BLOCKED。即使把清单 value 改成 `"0.2"`，DEFERRED 仍会阻断；只有所有者明确给出该精确值的 REVIEWED/IGNORED 决定及理由后，增量门禁才可通过。

## 退出码与文件边界

| 情形 | 退出码 | 报告 |
| --- | --- | --- |
| 正常报告，未触发所选门禁 | `0` | 写出完整报告 |
| `--fail-on-risk` 遇到任意当前风险 | `2` | 写出完整风险报告 |
| 增量门禁遇到 NEW/CHANGED 未处理风险 | `2` | 写出完整报告，增量状态为 BLOCKED |
| 参数、JSON、清单结构、旧报告或文件操作错误 | `2` | 标准错误给出原因，验证失败不发布新报告 |

源文档、reviews 和 previous-report 都是只读输入。输出不能是其中任何一个文件的同路径、硬链接或符号链接；输出最终路径也不能是符号链接。验证完成后通过同目录临时文件和原子替换发布报告，发布失败保留原报告并清理临时文件。该工具只做 JSON 数值静态审查，不替代业务协议批准、服务端实现或真实 SDK HTTP 精度验证。

局部回归测试：

```powershell
python -B -m unittest discover -s eng/sdk -p test_numeric_boundaries.py -v
```
