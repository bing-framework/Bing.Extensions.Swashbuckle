"""Important document-format, precision, offline and atomic-output regressions."""

from contextlib import redirect_stderr
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "eng/document-export"))
from reading import descendants, parse_reading, safe_html, text_content

CLI = ROOT / "eng/document-export/export.py"
PLAYWRIGHT = ROOT / "tests/browser/node_modules/playwright"
W = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
UINT64 = "18446744073709551615"
DECIMAL = "0.1234567890123456789012345678"
MAX_DECIMAL = "79228162514264337593543950335"


def fixture_html(origin="http://127.0.0.1:9", rows=3):
    fields = "".join(f'<tr><td>字段{i}</td><td>否</td><td>Dictionary&lt;string, List&lt;命名空间.非常长的模型类型{i}&gt;&gt;</td><td>中文说明与跨页表格内容 {i}</td></tr>' for i in range(rows))
    return f'''<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>中文 API 导出验证</title>
<base href="{origin}/"><link rel="stylesheet" href="{origin}/style.css"><meta http-equiv="refresh" content="0;url={origin}/refresh">
<style>@import url("{origin}/import.css");@font-face{{font-family:Evil;src:url(file:///C:/Windows/win.ini)}}body{{background:url({origin}/background.png)}}</style></head>
<body onload="fetch('{origin}/onload')"><main><header><h1>中文 API 导出验证</h1><p>版本 1.0 · 参数与模型参考</p>
<nav><ul><li><a href="#operation-0">GET /示例/很长路径/{'segment/' * 12}</a></li></ul><a href="#schemas">模型索引</a></nav>
<label for="search">搜索接口、参数和响应</label><input id="search" type="search"><p id="search-count">应删除的搜索状态</p></header>
<article id="operation-0"><h2>GET /示例/{'very-long-path/' * 10}</h2><h3>读取精确数字</h3><p hidden onclick="alert(1)">必须保留的正文 &amp; &lt;转义&gt;</p>
<h3>参数</h3><table><thead><tr><th>名称</th><th>位置</th><th>必填</th><th>类型 / 模型</th><th>说明</th></tr></thead><tbody>
<tr><td>id</td><td>query</td><td>是</td><td>uint64</td><td>{UINT64}</td></tr></tbody></table>
<p><a href="#schema-X%252FY">跳转到模型 X/Y</a> · <a href="{origin}/external">外部链接文字</a></p>
<details><summary>请求、响应与示例定义</summary><pre>{{"id": {UINT64}, "amount": {DECIMAL}, "max": {MAX_DECIMAL}, "literal": "&lt;script&gt;data&lt;/script&gt;"}}</pre></details>
<table><thead><tr><th>状态</th><th>说明</th><th>媒体类型 / 模型 / 示例</th></tr></thead><tbody><tr><td>200</td><td>成功</td><td><p>application/json</p><details><summary>示例</summary><pre>{UINT64}</pre></details></td></tr></tbody></table>
</article><section id="schemas"><h2>模型索引</h2><label for="schema-search">搜索模型和属性</label><input id="schema-search"><p id="schema-count">应删除的模型状态</p>
<details id="schema-X%2FY" data-schema><summary>命名空间.模型 X/Y</summary><table><thead><tr><th>属性</th><th>必填</th><th>类型 / 模型</th><th>说明</th></tr></thead><tbody>{fields}</tbody></table>
<pre>{{"type":"object","maximum":{UINT64},"example":{DECIMAL}}}</pre></details></section>
<footer>由 Bing.Extensions.Swashbuckle 生成</footer>
<script>fetch('{origin}/script');document.write('MALICIOUS_SCRIPT_MARKER');location='{origin}/location';</script>
<iframe src="{origin}/frame"></iframe><img src="{origin}/image" onerror="fetch('{origin}/error')"><object data="file:///C:/Windows/win.ini"></object>
<svg><script>fetch('{origin}/svg')</script><text>DROP_SVG_MARKER</text></svg></main></body></html>'''


def layout_html():
    fields = "".join(
        f"<tr><td>字段{i:03d}</td><td>否</td><td>List&lt;订单明细&gt;</td><td>跨页中文说明</td></tr>"
        for i in range(65))
    example = "\n".join(f'  "item{i:03d}": {i},' for i in range(120))
    return f"""<html><body><h1>订单接口</h1><nav><a href="#details">订单字段</a></nav>
        <p>长类型：{"LongType" * 24}</p>
        <table><thead><tr><th>状态</th><th>说明</th><th>响应示例</th></tr></thead>
        <tbody><tr><td>200</td><td>成功</td><td><pre>{{
{example}
  "id": {UINT64},
  "amount": {DECIMAL}
}}</pre></td></tr></tbody></table>
        <section id="details"><h2>订单字段</h2><table>
        <thead><tr><th>属性</th><th>必填</th><th>类型</th><th>说明</th></tr></thead>
        <tbody>{fields}</tbody></table></section>
        <section id="complete-document">RAW-APPENDIX</section></body></html>"""


class ExportTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="bing-document-export-test-")
        self.work = Path(self.temporary.name)
        self.input = self.work / "source.html"
        self.input.write_text(fixture_html(), encoding="utf-8")

    def tearDown(self):
        self.temporary.cleanup()

    def run_cli(self, output, *arguments, expected=0):
        result = subprocess.run([sys.executable, str(CLI), str(self.input), "-o", str(output), *arguments],
                                capture_output=True, text=True, encoding="utf-8", timeout=45)
        self.assertEqual(expected, result.returncode, result.stdout + result.stderr)
        self.assertEqual([], list(self.work.glob("*.document-export-*.tmp")))
        return result

    def test_reading_model_keeps_exact_text_links_and_all_details(self):
        root, title = parse_reading(self.input.read_text(encoding="utf-8"))
        text = text_content(root)
        self.assertEqual("中文 API 导出验证", title)
        for value in (UINT64, DECIMAL, MAX_DECIMAL, "<script>data</script>", "必须保留的正文 & <转义>"):
            self.assertIn(value, text)
        for value in ("MALICIOUS_SCRIPT_MARKER", "DROP_SVG_MARKER", "应删除的搜索状态", "搜索接口、参数和响应"):
            self.assertNotIn(value, text)
        self.assertEqual(3, len(list(descendants(root, "details"))))
        targets = {node.attrs["id"] for node in descendants(root) if "id" in node.attrs}
        links = [node.attrs["anchor"] for node in descendants(root, "a") if "anchor" in node.attrs]
        self.assertEqual(3, len(links))
        self.assertTrue(set(links) <= targets)
        html = safe_html(root, title, 'Microsoft YaHei";</style><script>evil</script>')
        self.assertNotIn("<script", html)
        self.assertNotIn("<details", html)
        self.assertNotIn("http://", html)
        self.assertNotIn("file://", html)
        self.assertIn("display:table-header-group", html)
        self.assertIn("overflow-wrap:anywhere", html)
        self.assertIn("18446744073709551615", html)

    def test_reading_preset_omits_only_raw_sections_and_their_navigation(self):
        self.input.write_text(f"""<html><body><nav><a href="#item">目录条目</a>
            <span data-export-raw><a href="#complete-document">附录链接</a></span></nav>
            <article id="item"><h2>接口说明</h2><details><summary>示例</summary><pre>{UINT64}</pre></details>
            <details data-export-raw><summary>原始请求</summary><pre>operation-json</pre></details></article>
            <details><summary>模型属性</summary><div data-export-raw><pre>schema-json</pre></div></details>
            <pre>自定义代码块</pre><section id="complete-document">完整文档</section></body></html>""", encoding="utf-8")
        for preset in ("full", "reading"):
            with self.subTest(preset=preset):
                output = self.work / f"{preset}.docx"
                self.run_cli(output, "--preset", preset)
                with ZipFile(output) as archive:
                    doc = ET.fromstring(archive.read("word/document.xml"))
                text = "".join(doc.itertext())
                for value in (UINT64, "目录条目", "接口说明", "模型属性", "自定义代码块"):
                    self.assertIn(value, text)
                for value in ("原始请求", "operation-json", "schema-json", "完整文档", "附录链接"):
                    self.assertEqual(preset == "full", value in text, value)
                self.assertEqual(2 if preset == "full" else 1, len(doc.findall(".//w:hyperlink", W)))

    @unittest.skipUnless(PLAYWRIGHT.is_dir() and importlib.util.find_spec("pdfplumber"),
                         "Requires the pinned browser and optional PDF text extraction")
    def test_reading_pdf_repeats_table_headers_and_preserves_long_examples(self):
        import pdfplumber

        self.input.write_text(layout_html(), encoding="utf-8")
        output = self.work / "orders.pdf"
        self.run_cli(output, "--preset", "reading")
        with pdfplumber.open(output) as document:
            pages = ["".join(page.extract_text().split()) for page in document.pages]
            self.assertTrue(document.pages[0].annots)
        text = "".join(pages)
        self.assertNotIn("RAW-APPENDIX", text)
        self.assertIn("item000", pages[0], "A multi-page example should start in the space left on page one")
        for value in ("LongType" * 24, UINT64, DECIMAL):
            self.assertIn(value, text)
        for i in range(120):
            self.assertEqual(1, text.count(f"item{i:03d}"))
        for i in range(65):
            self.assertEqual(1, text.count(f"字段{i:03d}"))
        for marker, header in (("item", "响应示例"), ("跨页中文说明", "属性必填类型说明")):
            continued = [page for page in pages if marker in page]
            self.assertGreater(len(continued), 1)
            for page in continued:
                self.assertIn(header, page)

    def test_docx_is_ooxml_with_bookmarks_tables_styles_and_page_fields(self):
        output = self.work / "document.docx"
        report = json.loads(self.run_cli(output).stdout)
        self.assertEqual("python-stdlib-ooxml", report["engine"])
        with ZipFile(output) as archive:
            self.assertIsNone(archive.testzip())
            names = set(archive.namelist())
            self.assertIn("[Content_Types].xml", names)
            self.assertIn("word/document.xml", names)
            for name in names:
                if name.endswith((".xml", ".rels")):
                    ET.fromstring(archive.read(name))
            document = ET.fromstring(archive.read("word/document.xml"))
            text = "".join(document.itertext())
            for value in (UINT64, DECIMAL, MAX_DECIMAL, "目录", "中文 API 导出验证", "请求、响应与示例定义"):
                self.assertIn(value, text)
            self.assertNotIn("MALICIOUS_SCRIPT_MARKER", text)
            bookmarks = {node.attrib[f'{{{W["w"]}}}name'] for node in document.findall(".//w:bookmarkStart", W)}
            links = document.findall(".//w:hyperlink", W)
            self.assertEqual(3, len(links))
            self.assertTrue({node.attrib[f'{{{W["w"]}}}anchor'] for node in links} <= bookmarks)
            self.assertEqual(3, len(document.findall(".//w:tbl", W)))
            self.assertEqual(3, len(document.findall(".//w:tblHeader", W)))
            self.assertTrue(document.findall(".//w:wordWrap", W))
            self.assertIn(b"Code", archive.read("word/styles.xml"))
            self.assertIn(b"Microsoft YaHei", archive.read("word/fontTable.xml"))
            footer = archive.read("word/footer1.xml")
            self.assertIn(b'"PAGE"', footer)
            self.assertIn(b'"NUMPAGES"', footer)
            for name in names:
                data = archive.read(name)
                self.assertNotIn(b"altChunk", data)
                self.assertNotIn(b'TargetMode="External"', data)

    def test_invalid_input_and_missing_pdf_engine_preserve_old_output(self):
        output = self.work / "document.pdf"
        output.write_bytes(b"old-output")
        self.run_cli(output, "--playwright-module", str(self.work / "missing-module"), expected=1)
        self.assertEqual(b"old-output", output.read_bytes())
        self.input.write_text("<html><body><p>unclosed", encoding="utf-8")
        self.run_cli(output, expected=1)
        self.assertEqual(b"old-output", output.read_bytes())

    def test_precancellation_and_timeout_preserve_output_and_marker(self):
        output = self.work / "document.docx"
        output.write_bytes(b"old-docx")
        marker = self.work / "cancel.marker"
        marker.write_text("cancel", encoding="utf-8")
        self.run_cli(output, "--cancel-file", str(marker), expected=130)
        self.assertTrue(marker.is_file())
        self.assertEqual(b"old-docx", output.read_bytes())
        self.run_cli(output, "--timeout", "0.000001", expected=124)
        self.assertEqual(b"old-docx", output.read_bytes())

    def test_partial_writer_failure_only_removes_its_own_temporary(self):
        spec = importlib.util.spec_from_file_location("document_export_cli", CLI)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        output = self.work / "document.docx"
        output.write_bytes(b"old-docx")
        unrelated = self.work / ".other.document-export-unrelated.tmp"
        unrelated.write_bytes(b"belongs-to-another-process")

        def fail_after_partial_write(path, *args):
            path.write_bytes(b"partial-zip")
            raise OSError("injected writer failure")

        with patch.object(module, "write_docx", side_effect=fail_after_partial_write), redirect_stderr(io.StringIO()):
            result = module.main([str(self.input), "-o", str(output)])
        self.assertEqual(1, result)
        self.assertEqual(b"old-docx", output.read_bytes())
        self.assertEqual(b"belongs-to-another-process", unrelated.read_bytes())
        self.assertEqual([unrelated], list(self.work.glob("*.document-export-*.tmp")))

    @unittest.skipUnless(PLAYWRIGHT.is_dir(), "Pinned browser dependency has not been provisioned")
    def test_inflight_pdf_cancellation_preserves_old_output(self):
        self.input.write_text(fixture_html(rows=1800), encoding="utf-8")
        output = self.work / "cancelled.pdf"
        output.write_bytes(b"old-pdf")
        marker = self.work / "cancel.marker"
        process = subprocess.Popen([sys.executable, str(CLI), str(self.input), "-o", str(output),
                                    "--cancel-file", str(marker)], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        try:
            deadline = time.monotonic() + 10
            while not list(self.work.glob("*.document-export-*.tmp")) and process.poll() is None and time.monotonic() < deadline:
                time.sleep(0.01)
            self.assertTrue(list(self.work.glob("*.document-export-*.tmp")), "Exporter did not enter generation")
            marker.write_text("cancel", encoding="utf-8")
            stdout, stderr = process.communicate(timeout=20)
            self.assertEqual(130, process.returncode, (stdout + stderr).decode("utf-8", errors="replace"))
            self.assertEqual(b"old-pdf", output.read_bytes())
            self.assertTrue(marker.is_file())
            self.assertEqual([], list(self.work.glob("*.document-export-*.tmp")))
        finally:
            if process.poll() is None:
                process.kill()
                process.communicate()
    def test_input_alias_rejected_and_unsupported_features_fail_explicitly(self):
        output = self.work / "alias.docx"
        try:
            os.link(self.input, output)
        except OSError:
            self.skipTest("Hard links are unavailable")
        original = self.input.read_bytes()
        self.run_cli(output, expected=1)
        self.assertEqual(original, self.input.read_bytes())
        for source in ("plain text", "<html><body><p>x</div></body></html>",
                       '<html><body><p id="x">one</p><p id="x">two</p></body></html>',
                       '<html><body><table><tr><td rowspan="2">x</td></tr></table></body></html>'):
            with self.subTest(source=source):
                with self.assertRaises(ValueError):
                    parse_reading(source)

    @unittest.skipUnless(PLAYWRIGHT.is_dir(), "Pinned browser dependency has not been provisioned")
    def test_real_pdf_is_multipage_and_untrusted_html_makes_no_network_requests(self):
        requests = []

        class Handler(BaseHTTPRequestHandler):
            def do_GET(self):
                requests.append(self.path)
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b"unexpected network request")

            def log_message(self, *args):
                pass

        server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            self.input.write_text(fixture_html(f"http://127.0.0.1:{server.server_port}", rows=130), encoding="utf-8")
            output = self.work / "document.pdf"
            report = json.loads(self.run_cli(output, "--timeout", "30").stdout)
            self.assertEqual("playwright/1.62.1", report["engine"])
            self.assertEqual(0, report["blockedRequests"])
            data = output.read_bytes()
            self.assertTrue(data.startswith(b"%PDF-"))
            self.assertGreater(data.count(b"/Type /Page\n"), 1)
            self.assertIn(b"/Dest", data)
            self.assertIn(b"/Annots", data)
            self.assertEqual([], requests)
        finally:
            server.shutdown()
            server.server_close()
            thread.join(timeout=2)


if __name__ == "__main__":
    unittest.main()
