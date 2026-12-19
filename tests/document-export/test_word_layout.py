"""Word pagination regressions checked against the generated OOXML package."""

from pathlib import Path
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "eng/document-export"))
from docx_writer import write_docx
from reading import parse_reading

W = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
VAL = f'{{{W["w"]}}}val'


class WordLayoutTests(unittest.TestCase):
    def render(self, body):
        source = '<html><head><title>Word 排版</title></head><body><main>' + body + '</main></body></html>'
        root, title = parse_reading(source)
        with tempfile.TemporaryDirectory(prefix="bing-word-layout-") as temporary:
            output = Path(temporary) / "reading.docx"
            write_docx(output, root, title)
            with ZipFile(output) as archive:
                return ET.fromstring(archive.read("word/document.xml"))

    def test_long_unspaced_types_and_json_wrap_without_changing_exact_text(self):
        token = "Bing.Models." + "VeryLongNestedGenericModel" * 60
        example = '{"id":18446744073709551615,"amount":0.1234567890123456789012345678,"type":"' + token + '"}'
        document = self.render('<h1>中文接口</h1><h2>GET /api/' + token + '</h2>'
                               '<table><tr><th>类型</th><th>示例</th></tr><tr><td><code>' + token +
                               '</code></td><td><pre>' + example + '</pre></td></tr></table>')
        paragraphs = [paragraph for paragraph in document.findall(".//w:p", W)
                      if token in "".join(paragraph.itertext())]

        self.assertEqual(["GET /api/" + token, token, example],
                         ["".join(paragraph.itertext()) for paragraph in paragraphs])
        for paragraph in paragraphs:
            # In WordprocessingML, off permits character-level wrapping.
            self.assertEqual("0", paragraph.find("w:pPr/w:wordWrap", W).get(VAL))
            self.assertEqual([], paragraph.findall(".//w:br", W))

    def test_tall_code_example_row_can_split_but_regular_rows_and_header_stay_together(self):
        lines = ['{"id":18446744073709551615,',
                 '"amount":0.1234567890123456789012345678,']
        lines += [f'"字段{i}":"中文响应说明",' for i in range(120)]
        lines += ['"done":true}']
        document = self.render('<h1>中文长表</h1><h2>响应</h2><table>'
                               '<thead><tr><th>名称</th><th>内容</th></tr></thead><tbody>'
                               '<tr><td>短字段</td><td>普通说明</td></tr>'
                               '<tr><td>响应示例</td><td><details><summary>application/json</summary><pre>' +
                               '\n'.join(lines) + '</pre></details></td></tr>'
                               '<tr><td>后续字段</td><td>仍然可见</td></tr></tbody></table>')
        rows = document.findall(".//w:tbl/w:tr", W)

        self.assertEqual(4, len(rows))
        self.assertIsNone(rows[2].find("w:trPr/w:cantSplit", W),
                          "A preformatted example may exceed a full page and must remain pageable")
        self.assertIsNotNone(rows[0].find("w:trPr/w:tblHeader", W))
        for row in (rows[0], rows[1], rows[3]):
            self.assertIsNotNone(row.find("w:trPr/w:cantSplit", W))
        code = rows[2].findall("w:tc", W)[1].findall("w:p", W)[1]
        self.assertEqual(lines, [text.text for text in code.findall(".//w:t", W)])
        self.assertEqual(len(lines) - 1, len(code.findall(".//w:br", W)))

    def test_code_example_row_aligns_all_cells_to_the_top(self):
        example = '\n'.join(f'"字段{i}":"中文响应说明",' for i in range(120))
        document = self.render('<table><tr><th>状态</th><th>说明</th><th>响应示例</th></tr>'
                               '<tr><td>204</td><td>无内容</td><td>无响应体</td></tr>'
                               '<tr><td>200</td><td>成功</td><td><pre>' + example +
                               '</pre></td></tr></table>')
        rows = document.findall(".//w:tbl/w:tr", W)

        self.assertEqual(["top", "top", "top"],
                         [cell.find("w:tcPr/w:vAlign", W).get(VAL)
                          for cell in rows[2].findall("w:tc", W)])
        for row in rows[:2]:
            self.assertEqual(["center", "center", "center"],
                             [cell.find("w:tcPr/w:vAlign", W).get(VAL)
                              for cell in row.findall("w:tc", W)])
        self.assertEqual(["200", "成功"],
                         ["".join(cell.itertext()) for cell in rows[2].findall("w:tc", W)[:2]])

    def test_only_headers_with_following_data_keep_the_next_row(self):
        document = self.render('<table><tr><th colspan="2">响应字段</th></tr>'
                               '<tr><th><p>名称</p><p>属性名</p></th><th>说明</th></tr>'
                               '<tr><td>id</td><td>标识</td></tr>'
                               '<tr><td>amount</td><td>金额</td></tr></table>'
                               '<table><tr><th>空模型</th></tr></table><p>后续内容</p>')
        tables = document.findall(".//w:tbl", W)
        self.assertEqual(2, len(tables))
        for table, expected_rows in zip(tables, ([True, True, False, False], [False])):
            rows = table.findall("w:tr", W)
            self.assertEqual(len(expected_rows), len(rows))
            for row, keep_next in zip(rows, expected_rows):
                paragraphs = row.findall("w:tc/w:p", W)
                self.assertTrue(paragraphs)
                for paragraph in paragraphs:
                    marker = paragraph.find("w:pPr/w:keepNext", W)
                    if keep_next:
                        self.assertIsNotNone(marker, "A populated table header must stay with its data")
                    else:
                        self.assertIsNone(marker, "Data rows and an empty table must remain independent")


if __name__ == "__main__":
    unittest.main()
