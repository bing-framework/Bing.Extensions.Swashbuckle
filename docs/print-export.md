# 离线 HTML 导出 PDF 与 DOCX

`eng/document-export/export.py` 将已经生成的自包含离线 HTML 转换为可打印 PDF 或真正的 OOXML DOCX。工具独立于 NuGet 和 Web 宿主，不修改 Swagger 文档、API 数值协议或核心离线渲染器。

输入来自现有导出流程。例如在仓库根目录执行：

```powershell
pwsh -File eng/export-documents.ps1 -OutputDirectory artifacts/openapi
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html -o artifacts/print/openapi-Demov1.docx
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html -o artifacts/print/openapi-Demov1.pdf
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html --preset reading -o artifacts/print/reading.pdf
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html --preset reading -o artifacts/print/reading.docx
```

输出扩展名决定格式，支持 `.pdf` 与 `.docx`，输出目录不存在时自动创建。成功时标准输出为一行 JSON，包含格式、路径、字节数、标题、预设、纸张和引擎信息。

`--preset full`（默认）保留输入 HTML 的全部阅读内容；`--preset reading` 省略 `data-export-raw` 标记的操作、模型原文和附录入口，以及 `id="complete-document"` 的附录。普通示例和自定义代码块不会按标签名或文字猜测删除。旧 HTML 缺少标记时，请先按[离线导出](document-delivery.md#离线导出)重新生成完整版。阅读版输入不能用 `full` 还原已省略的内容。

## 运行环境

DOCX 仅依赖 Python 标准库，不需要 Word、LibreOffice、`python-docx` 或第三方 Python 包。PDF 还需要 Node.js、仓库已有的 Playwright **1.62.1** 及该版本配套的 Chromium。已验证环境为 Python 3.12.1、Node.js 22.22.0；工具代码支持 Python 3.10 及以上。

PDF 默认从 `tests/browser/node_modules/playwright` 加载浏览器模块，并检查版本必须恰好为 `1.62.1`。模块或浏览器缺失时直接失败，工具不会联网安装、自动切换版本或调用系统浏览器。首次准备依赖应由操作者显式执行，已有依赖可直接复用：

```powershell
npm ci --prefix tests/browser
node tests/browser/node_modules/playwright/cli.js install chromium
```

以上准备命令可能访问网络，正常导出过程不访问网络。也可以传入已有的固定模块目录和 Node 可执行文件：

```powershell
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html `
  -o artifacts/print/api.pdf `
  --playwright-module H:/tools/pinned-playwright/node_modules/playwright `
  --node C:/tools/node/node.exe
```

## 内容与排版

两种格式共用 Python `HTMLParser` 构建的阅读树，保留标题、接口目录、请求参数、响应、模型表、代码原文和文档内部链接。来源 `details` 中的模型、示例及完整定义默认全部展开；搜索输入、标签和计数不进入文档。PDF 使用打印样式，DOCX 使用标题、代码和超链接样式、固定表格宽度、可换行文字及重复表头。长类型、路径与代码允许换行，默认纸张为 A4，页边距为左右 25.4 mm、上下 20 mm。

两种格式都允许含代码块的表格正文行跨页，普通字段行尽量整行排版，续页重复表头。DOCX 允许在无空格的长类型名或路径中间换行，不在原文里插入分隔字符。实际页数取决于阅读器、字体和纸张。

目录沿用源 HTML 的接口和模型入口，转换为 PDF 内部目标或 DOCX 书签链接。模型名称中的 `/`、`%` 与中文通过源 HTML 的片段编码规则解析后映射为安全书签。外部链接保留显示文字，导出结果中不保留可访问外部资源的目标。

示例数值始终保留为 HTML 语义文本。`18446744073709551615`、`79228162514264337593543950335` 与 `0.1234567890123456789012345678` 等原文不经过 JavaScript `JSON.parse`，不会转换为浮点数。此工具保留输入 HTML 已有的精度，无法恢复在生成输入前已经丢失的数字。

PDF 直接生成实际页码。DOCX 页脚包含 `PAGE` 和 `NUMPAGES` 字段，并设置打开时更新字段；Word 或兼容阅读器负责计算最终分页及字段显示。DOCX 是包含正文、样式、编号、字体表、页脚和关系部件的 ZIP 包，不使用 `altChunk` 或 HTML 伪装。

纸张、方向与字体可显式配置：

```powershell
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html `
  -o artifacts/print/api-landscape.pdf --paper A4 --landscape `
  --font-name "Noto Sans SC" --font-file C:/Windows/Fonts/NotoSansSC-VF.ttf

python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html `
  -o artifacts/print/api-letter.docx --paper Letter --font-name "Microsoft YaHei"
```

`--paper` 支持 `A4`、`Letter`、`Legal`、`A3`。默认字体为 `Microsoft YaHei`，PDF 另有 Noto CJK 系列与 sans-serif 回退。应在阅读环境安装覆盖文档字符的字体。`--font-file` 仅用于 PDF，支持 TTF、OTF、TTC、WOFF、WOFF2，将明确指定的本地字体嵌入为 data 字体；DOCX 使用 `--font-name`，不嵌入字体，对 DOCX 传入 `--font-file` 会明确报错。

## 安全与失败行为

浏览器不会打开来源文件。工具先丢弃来源脚本、样式、事件属性、表单、图片、嵌入对象和其他主动内容，仅用白名单阅读节点重建 HTML。PDF 浏览器上下文禁用 JavaScript 与 Service Worker，设置离线模式及全拒绝请求路由，重建页面另有禁止脚本、网络、frame 和文件资产的 CSP。来源 CSS 的 `url()`、`@import`、`file:`、外部字体与图片都不会被加载；只有明确指定的 `--font-file` 会由 CLI 读取并内嵌。DOCX 不包含外部关系或可执行部件。

输入必须是本地 UTF-8 `.html` 或 `.htm` 完整文档，包含闭合的 `html`、`body` 和阅读节点。该解析器针对现有离线渲染器的显式闭合结构，不是任意网页的 HTML5 布局复制工具。非法 UTF-8、未闭合或不匹配标签、重复 ID、XML 不支持的控制字符及跨行合并单元格会失败；图片、来源网页样式和交互控件不属于导出范围。跨列合并支持 1～50 列，跨行合并仅允许 `rowspan="1"`。

输入上限为 64 MiB，显式字体上限为 32 MiB，阅读节点上限为 250,000，嵌套深度上限为 256。只支持显式本地路径，拒绝 URL 和 UNC 路径。输出不能覆盖输入，包括指向同一文件的硬链接；输出符号链接与目录也会拒绝。

每个输出独立创建在目标目录中的专属 `.tmp` 文件，只有格式生成完成、数据刷新并通过取消检查后才执行一次 `os.replace`。失败、超时或替换前取消均保留已有目标文件；清理仅删除此次创建的临时文件。该原子性以目标文件系统对同目录替换的保证为前提。取消标记文件及其他临时文件不受清理影响。

可按 Ctrl+C 取消，或传入由调用方维护的标记文件；开始前已存在标记会立即取消，执行期间检测到标记也会取消。默认总期限为 120 秒，可设为大于 0 且不超过 3600 秒：

```powershell
python eng/document-export/export.py artifacts/openapi/openapi-Demov1.html `
  -o artifacts/print/api.pdf --timeout 60 --cancel-file artifacts/print/cancel.marker
```

退出码：`0` 成功，`1` 输入、IO、格式或浏览器错误，`2` 参数用法错误，`124` 总期限耗尽，`130` 取消。取消和超时在解析、生成及原子替换前检查，浏览器等待阶段持续检查。已经成功完成的原子替换是提交边界。

## 验证

在仓库根目录执行：

```powershell
python -m unittest discover -s tests/document-export -v
node --check eng/document-export/print-pdf.cjs
node tests/browser/export-presets.cjs artifacts/openapi/openapi-Demov1.html artifacts/reading/openapi-Demov1.html
```

回归覆盖文本精度、中文与长路径、目录和模型链接、真实 OOXML 部件及页码、真实多页 PDF、跨页表头设置、恶意脚本和外链零 HTTP 请求、无引擎失败、非法 HTML、输入别名拒绝、取消与旧输出保留。真实 PDF 测试需要已准备的固定 Playwright 与 Chromium；模块不存在时该项跳过，其余测试继续运行。

浏览器预设测试的输入按[批量导出示例](document-delivery.md#构建后批量导出示例)生成。额外安装了 `pdfplumber` 和可显示中文的字体时，PDF 文字回归会检查长字段、120 行响应示例、65 个模型字段、精确数字、首页利用和续页表头。`pdfplumber` 仅用于测试，缺失时跳过这项文本提取检查。

结构和文字检查不能代替最终视觉检查。使用 Word 或已准备的 LibreOffice 打开 DOCX，使用 PDF 阅读器打开 PDF，检查中文字体、重复表头、长代码、跨页表格和目录跳转。本机缺少 Office/LibreOffice/Poppler 时，应明确保留视觉验证边界，不能将 ZIP/XML 或 PDF 头检查描述为已通过最终视觉门禁。
