"""Build a safe, text-only reading tree from the generated offline HTML.

The source document is never opened by a browser. In particular, JSON examples
remain strings: neither their numbers nor their decimal spelling are parsed.
"""

from dataclasses import dataclass, field
from html import escape
from html.parser import HTMLParser
import re
from urllib.parse import unquote


MAX_DEPTH = 256
MAX_NODES = 250_000
ALLOWED = set("main header article section footer nav div span h1 h2 h3 h4 h5 h6 p "
              "strong b em i u s code pre details summary ul ol li table thead tbody "
              "tfoot tr th td br dl dt dd blockquote a".split())
DROP = set("script style noscript template iframe frame frameset object embed applet "
           "svg math canvas img picture audio video source track link meta base "
           "form input button select option textarea label".split())
VOID = set("area base br col embed hr img input link meta param source track wbr".split())
BLOCKS = ALLOWED - set("span strong b em i u s code a br".split())
SEARCH_IDS = {"search", "schema-search", "search-count", "schema-count"}
XML_INVALID = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f\ufffe\uffff]")


@dataclass
class Node:
    tag: str
    attrs: dict = field(default_factory=dict)
    children: list = field(default_factory=list)


def text_content(value):
    if isinstance(value, str):
        return value
    if value.tag == "br":
        return "\n"
    return "".join(text_content(child) for child in value.children)


def descendants(node, tag=None):
    for child in node.children:
        if isinstance(child, Node):
            if tag is None or child.tag == tag:
                yield child
            yield from descendants(child, tag)


class ReadingParser(HTMLParser):
    def __init__(self, preset):
        super().__init__(convert_charrefs=True)
        self.reading = preset == "reading"
        self.root = Node("main")
        self.frames = []
        self.in_body = False
        self.saw_html = self.saw_body = self.closed_html = self.closed_body = False
        self.in_title = False
        self.title_parts = []
        self.count = 0

    def handle_starttag(self, tag, attributes):
        if tag == "html":
            if self.saw_html:
                raise ValueError("HTML must contain one html element")
            self.saw_html = True
            return
        if tag == "body":
            if not self.saw_html or self.saw_body:
                raise ValueError("HTML must contain one body inside html")
            self.saw_body = self.in_body = True
            self.frames = [("body", self.root, False)]
            return
        if not self.in_body:
            if tag == "title":
                self.in_title = True
            return
        if len(self.frames) >= MAX_DEPTH:
            raise ValueError(f"HTML nesting exceeds {MAX_DEPTH}")
        attrs = dict(attributes)
        parent_tag, parent, suppressed = self.frames[-1]
        suppressed = suppressed or tag in DROP or attrs.get("id", "") in SEARCH_IDS
        if self.reading and ("data-export-raw" in attrs or attrs.get("id") == "complete-document"):
            suppressed = True
        destination = parent
        if tag in ALLOWED and not suppressed:
            self.count += 1
            if self.count > MAX_NODES:
                raise ValueError(f"HTML contains more than {MAX_NODES} reading elements")
            safe = {}
            if attrs.get("id"):
                safe["source_id"] = attrs["id"]
            if tag == "a" and attrs.get("href", "").startswith("#"):
                safe["source_href"] = attrs["href"][1:]
            if tag in {"td", "th"}:
                for name in ("colspan", "rowspan"):
                    if name in attrs:
                        value = attrs[name] or ""
                        if not value.isascii() or not value.isdigit() or not 1 <= int(value) <= 50:
                            raise ValueError(f"Invalid table {name}")
                        if name == "rowspan" and int(value) != 1:
                            raise ValueError("Row-spanning cells are not supported by offline document export")
                        if name == "colspan" and int(value) > 1:
                            safe[name] = int(value)
            destination = Node(tag, safe)
            parent.children.append(destination)
        if tag not in VOID:
            self.frames.append((tag, destination, suppressed))

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        if tag not in VOID:
            self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag == "title" and not self.in_body:
            self.in_title = False
            return
        if tag == "body":
            if not self.in_body or len(self.frames) != 1:
                raise ValueError("HTML body has unclosed elements")
            self.in_body = False
            self.closed_body = True
            return
        if tag == "html":
            if not self.closed_body:
                raise ValueError("HTML must close body before html")
            self.closed_html = True
            return
        if not self.in_body:
            return
        if tag in VOID:
            return
        if len(self.frames) <= 1 or self.frames[-1][0] != tag:
            raise ValueError(f"HTML contains mismatched closing tag: {tag}")
        self.frames.pop()

    def handle_data(self, data):
        if self.in_title and not self.in_body:
            self.title_parts.append(data)
        if self.in_body and not self.frames[-1][2]:
            self.frames[-1][1].children.append(data)


def parse_reading(source, preset="full"):
    if XML_INVALID.search(source):
        raise ValueError("HTML contains characters that cannot be represented in OOXML")
    parser = ReadingParser(preset)
    parser.feed(source)
    parser.close()
    if not (parser.saw_html and parser.saw_body and parser.closed_html and parser.closed_body):
        raise ValueError("Expected a complete offline HTML document with html and body elements")
    if not text_content(parser.root).strip():
        raise ValueError("HTML has no readable text")
    # Entity decoding can introduce XML control characters, too.
    if XML_INVALID.search(text_content(parser.root)):
        raise ValueError("HTML text contains characters that cannot be represented in OOXML")
    anchors = {}
    for node in descendants(parser.root):
        source_id = node.attrs.pop("source_id", None)
        if source_id:
            if source_id in anchors:
                raise ValueError(f"Duplicate HTML id: {source_id[:80]}")
            anchor = f"b{len(anchors) + 1:07d}"
            anchors[source_id] = anchor
            node.attrs["id"] = anchor
        if node.tag == "nav" and not any(child.tag.startswith("h") and len(child.tag) == 2
                                         for child in node.children if isinstance(child, Node)):
            node.children.insert(0, Node("h2", children=["目录"]))
    for node in descendants(parser.root):
        fragment = node.attrs.pop("source_href", None)
        if fragment is not None:
            target = anchors.get(unquote(fragment, errors="strict"))
            if target:
                node.attrs["anchor"] = target
    headings = list(descendants(parser.root, "h1"))
    title = "".join(parser.title_parts).strip() or (text_content(headings[0]).strip() if headings else "API 文档")
    if XML_INVALID.search(title):
        raise ValueError("Invalid document title")
    return parser.root, title


def column_weights(count):
    return {3: [12, 30, 58], 4: [24, 10, 30, 36], 5: [20, 12, 9, 25, 34]}.get(count, [1] * count)


def table_rows(node):
    for child in node.children:
        if isinstance(child, Node):
            if child.tag == "tr":
                yield child
            elif child.tag in {"thead", "tbody", "tfoot"}:
                yield from table_rows(child)


def row_cells(row):
    return [child for child in row.children if isinstance(child, Node) and child.tag in {"td", "th"}]


def safe_html(root, title, font_name, font_data=None):
    def render(value):
        if isinstance(value, str):
            return escape(value)
        tag = {"details": "section", "summary": "h4"}.get(value.tag, value.tag)
        attrs = []
        if "id" in value.attrs:
            attrs.append(f'id="{value.attrs["id"]}"')
        if value.tag == "details":
            attrs.append('class="expanded-detail"')
        if "anchor" in value.attrs:
            attrs.append(f'href="#{value.attrs["anchor"]}"')
        if "colspan" in value.attrs:
            attrs.append(f'colspan="{value.attrs["colspan"]}"')
        opening = "<" + tag + (" " + " ".join(attrs) if attrs else "") + ">"
        if tag == "br":
            return opening
        columns = ""
        if tag == "table":
            rows = list(table_rows(value))
            count = max((sum(c.attrs.get("colspan", 1) for c in row_cells(r)) for r in rows), default=0)
            if count:
                weights = column_weights(count)
                columns = "<colgroup>" + "".join(f'<col style="width:{weight / sum(weights) * 100:.3f}%">' for weight in weights) + "</colgroup>"
        return opening + columns + "".join(render(child) for child in value.children) + f"</{tag}>"

    # A quoted CSS string prevents font names from becoming CSS or HTML source.
    font_css = '"' + "".join(f"\\{ord(char):x} " for char in font_name) + '"'
    embed = f'@font-face{{font-family:DocumentExportFont;src:url("{font_data}")}}' if font_data else ""
    family = ("DocumentExportFont," if font_data else "") + font_css + ',"Noto Sans CJK SC","Noto Sans SC",sans-serif'
    css = """
*{box-sizing:border-box}html{color:#111;background:white}body{margin:0;font:10pt/1.5 FONT}
main,header,article,section,footer,nav,div{min-width:0}h1,h2,h3,h4,h5,h6{color:#000;line-height:1.3;break-after:avoid;overflow-wrap:anywhere}
h1{font-size:22pt;margin:0 0 10pt}h2{font-size:15pt;margin:20pt 0 8pt}h3{font-size:11.5pt;margin:13pt 0 6pt}h4,h5,h6{font-size:10pt;margin:11pt 0 5pt}
p{margin:5pt 0 8pt;white-space:pre-line;overflow-wrap:anywhere}nav{margin:15pt 0}nav ul{padding-left:18pt}li{margin:3pt 0;overflow-wrap:anywhere}
a{color:#174e86;text-decoration:underline;overflow-wrap:anywhere}table{border-collapse:collapse;table-layout:fixed;width:100%;margin:7pt 0 12pt;font-size:9pt}
th,td{border:0.6pt solid #d9d9d9;text-align:left;vertical-align:top;padding:5pt;overflow-wrap:anywhere;word-break:break-word}th{background:#eaf0f6;color:#000;font-weight:bold}
thead{display:table-header-group}tfoot{display:table-footer-group}tr{break-inside:avoid}tbody tr:has(pre){break-inside:auto}table p{margin:2pt 0 4pt}pre{white-space:pre-wrap;overflow-wrap:anywhere;word-break:break-word;font:8pt/1.45 "Consolas","Noto Sans Mono CJK SC",FONT;background:#f4f6f8;padding:8pt;margin:6pt 0 10pt;break-inside:auto}
code{font-family:"Consolas",FONT;overflow-wrap:anywhere}.expanded-detail{margin:9pt 0}footer{font-size:8pt;margin-top:15pt;color:#555}blockquote{margin-left:14pt}input,button,label,form{display:none!important}
@media print{body{print-color-adjust:exact;-webkit-print-color-adjust:exact}header,article,section{break-inside:auto}a{color:#174e86}}
""".replace("FONT", family)
    csp = "default-src 'none'; script-src 'none'; style-src 'unsafe-inline'; font-src data:; img-src 'none'; connect-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'"
    return '<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="' + escape(csp, quote=True) + '"><title>' + escape(title) + '</title><style>' + embed + css + '</style></head><body>' + render(root) + '</body></html>'
