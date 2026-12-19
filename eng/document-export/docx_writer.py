"""Small dependency-free OOXML writer for the offline reading tree."""

import re
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile

from reading import BLOCKS, Node, column_weights, descendants, row_cells, table_rows, text_content


W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
PKG = "http://schemas.openxmlformats.org/package/2006/relationships"
CT = "http://schemas.openxmlformats.org/package/2006/content-types"
XML = "http://www.w3.org/XML/1998/namespace"
ET.register_namespace("w", W)
ET.register_namespace("r", R)
PAPER_TWIPS = {"A4": (11906, 16838), "Letter": (12240, 15840),
               "Legal": (12240, 20160), "A3": (16838, 23811)}


def el(parent, tag, attrs=None, text=None):
    node = ET.SubElement(parent, f"{{{W}}}{tag}", {f"{{{W}}}{k}": str(v) for k, v in (attrs or {}).items()})
    node.text = text
    return node


def xml_bytes(root):
    return ET.tostring(root, encoding="utf-8", xml_declaration=True)


class Writer:
    def __init__(self, font_name, paper, landscape):
        self.font_name = font_name
        self.page_size = PAPER_TWIPS[paper][::-1] if landscape else PAPER_TWIPS[paper]
        self.width = self.page_size[0] - 1440 * 2
        self.pending = []
        self.title_used = False

    def bookmarks(self, paragraph, anchors):
        for anchor in anchors:
            identifier = int(anchor[1:])
            el(paragraph, "bookmarkStart", {"id": identifier, "name": anchor})
            el(paragraph, "bookmarkEnd", {"id": identifier})

    def run(self, parent, text, formatting=None, preserve=False):
        formatting = formatting or {}
        if not preserve:
            text = re.sub(r"[ \t\r\n\f]+", " ", text)
        if not text:
            return
        run = el(parent, "r")
        if formatting:
            props = el(run, "rPr")
            if formatting.get("link"):
                el(props, "rStyle", {"val": "Hyperlink"})
            elif formatting.get("code"):
                el(props, "rStyle", {"val": "CodeChar"})
            for key, tag in (("bold", "b"), ("italic", "i"), ("strike", "strike")):
                if formatting.get(key):
                    el(props, tag)
            if formatting.get("underline"):
                el(props, "u", {"val": "single"})
        for part in re.split(r"(\n|\t)", text.replace("\r\n", "\n").replace("\r", "\n")):
            if part == "\n":
                el(run, "br")
            elif part == "\t":
                el(run, "tab")
            elif part:
                node = el(run, "t", text=part)
                node.set(f"{{{XML}}}space", "preserve")

    def inline(self, parent, values, formatting=None, preserve=False):
        for value in values:
            if isinstance(value, str):
                self.run(parent, value, formatting, preserve)
                continue
            if "id" in value.attrs:
                self.bookmarks(parent, [value.attrs["id"]])
            if value.tag == "br":
                el(el(parent, "r"), "br")
                continue
            updated = dict(formatting or {})
            if value.tag in {"strong", "b", "th"}:
                updated["bold"] = True
            if value.tag in {"em", "i"}:
                updated["italic"] = True
            if value.tag == "u":
                updated["underline"] = True
            if value.tag == "s":
                updated["strike"] = True
            if value.tag == "code":
                updated["code"] = True
            destination = parent
            if value.tag == "a" and "anchor" in value.attrs:
                destination = el(parent, "hyperlink", {"anchor": value.attrs["anchor"], "history": 1})
                updated["link"] = True
            self.inline(destination, value.children, updated, preserve)

    def paragraph(self, parent, values=(), style="Normal", numbering=None, bold=False, preserve=False):
        paragraph = el(parent, "p")
        props = el(paragraph, "pPr")
        el(props, "pStyle", {"val": style})
        if numbering:
            num_props = el(props, "numPr")
            el(num_props, "ilvl", {"val": min(numbering[1], 8)})
            el(num_props, "numId", {"val": numbering[0]})
        # OOXML turns wordWrap off to allow character-level line breaks.
        el(props, "wordWrap", {"val": 0})
        self.bookmarks(paragraph, self.pending)
        self.pending.clear()
        self.inline(paragraph, values, {"bold": True} if bold else {}, preserve)
        return paragraph

    def nodes(self, parent, values, bold=False, depth=0, width=None):
        buffer = []

        def flush():
            if buffer and "".join(text_content(value) for value in buffer).strip():
                self.paragraph(parent, buffer, bold=bold)
            buffer.clear()

        for value in values:
            if isinstance(value, str) or value.tag not in BLOCKS:
                buffer.append(value)
                continue
            flush()
            if "id" in value.attrs:
                self.pending.append(value.attrs["id"])
            tag = value.tag
            if tag in {"main", "header", "article", "section", "footer", "nav", "div", "details"}:
                self.nodes(parent, value.children, bold, depth, width)
            elif tag == "table":
                if self.pending:
                    self.paragraph(parent)
                self.table(parent, value, width or self.width)
            elif tag in {"ul", "ol"}:
                for item in value.children:
                    if not isinstance(item, Node) or item.tag != "li":
                        continue
                    if "id" in item.attrs:
                        self.pending.append(item.attrs["id"])
                    inline = []
                    for child in item.children:
                        if isinstance(child, Node) and child.tag in {"ul", "ol"}:
                            if inline:
                                self.paragraph(parent, inline, numbering=(2 if tag == "ol" else 1, depth), bold=bold)
                                inline = []
                            self.nodes(parent, [child], bold, depth + 1, width)
                        else:
                            inline.append(child)
                    if inline:
                        self.paragraph(parent, inline, numbering=(2 if tag == "ol" else 1, depth), bold=bold)
            elif tag == "pre":
                self.paragraph(parent, [text_content(value)], "Code", preserve=True)
            elif tag.startswith("h") and len(tag) == 2 and tag[1].isdigit():
                if tag == "h1" and not self.title_used:
                    style = "Title"
                    self.title_used = True
                else:
                    style = "Heading" + str(max(1, min(5, int(tag[1]) - 1)))
                self.paragraph(parent, value.children, style, bold=bold)
            elif tag == "summary":
                self.paragraph(parent, value.children, "Heading3", bold=True)
            else:
                self.paragraph(parent, value.children, "Quote" if tag == "blockquote" else "Normal", bold=bold)
        flush()

    def table(self, parent, node, width):
        rows = list(table_rows(node))
        count = max((sum(cell.attrs.get("colspan", 1) for cell in row_cells(row)) for row in rows), default=0)
        if not count:
            return
        last_data_row = max((index for index, row in enumerate(rows)
                             if any(cell.tag == "td" for cell in row_cells(row))), default=-1)
        weights = column_weights(count)
        columns = [round(width * weight / sum(weights)) for weight in weights]
        columns[-1] += width - sum(columns)
        table = el(parent, "tbl")
        props = el(table, "tblPr")
        el(props, "tblW", {"w": width, "type": "dxa"})
        borders = el(props, "tblBorders")
        for border in ("top", "left", "bottom", "right", "insideH", "insideV"):
            el(borders, border, {"val": "single", "sz": 4, "color": "D9D9D9"})
        el(props, "tblLayout", {"type": "fixed"})
        margins = el(props, "tblCellMar")
        for side in ("top", "left", "bottom", "right"):
            el(margins, side, {"w": 85, "type": "dxa"})
        grid = el(table, "tblGrid")
        for col_width in columns:
            el(grid, "gridCol", {"w": col_width})
        for row_index, row in enumerate(rows):
            if "id" in row.attrs:
                self.pending.append(row.attrs["id"])
            cells = row_cells(row)
            is_header = bool(cells) and all(cell.tag == "th" for cell in cells)
            has_code = any(descendants(row, "pre"))
            tr = el(table, "tr")
            row_props = el(tr, "trPr")
            # Code examples can exceed one page; ordinary field rows stay together.
            if is_header or not has_code:
                el(row_props, "cantSplit")
            if is_header:
                el(row_props, "tblHeader")
            column = 0
            for cell in cells:
                span = cell.attrs.get("colspan", 1)
                cell_width = sum(columns[column:column + span])
                column += span
                tc = el(tr, "tc")
                cell_props = el(tc, "tcPr")
                el(cell_props, "tcW", {"w": cell_width, "type": "dxa"})
                if span > 1:
                    el(cell_props, "gridSpan", {"val": span})
                if is_header:
                    el(cell_props, "shd", {"fill": "EAF0F6", "val": "clear"})
                el(cell_props, "vAlign", {"val": "top" if has_code else "center"})
                if "id" in cell.attrs:
                    self.pending.append(cell.attrs["id"])
                self.nodes(tc, cell.children, is_header, width=max(100, cell_width - 170))
                if len(tc) == 1 or tc[-1].tag != f"{{{W}}}p":
                    self.paragraph(tc)
                if is_header and row_index < last_data_row:
                    for paragraph_props in tc.findall(f"{{{W}}}p/{{{W}}}pPr"):
                        paragraph_props.insert(1, ET.Element(f"{{{W}}}keepNext"))
        self.paragraph(parent, style="TableAfter")

    def styles(self):
        root = ET.Element(f"{{{W}}}styles")
        defaults = el(root, "docDefaults")
        run_props = el(el(defaults, "rPrDefault"), "rPr")
        el(run_props, "rFonts", {"ascii": self.font_name, "hAnsi": self.font_name, "eastAsia": self.font_name, "cs": self.font_name})
        el(run_props, "color", {"val": "111111"})
        el(run_props, "sz", {"val": 21})
        el(run_props, "lang", {"val": "en-US", "eastAsia": "zh-CN"})
        paragraph_props = el(el(defaults, "pPrDefault"), "pPr")
        el(paragraph_props, "widowControl")
        el(paragraph_props, "spacing", {"after": 100, "line": 300, "lineRule": "auto"})
        definitions = [("Normal", 21, False, 0, 100), ("Title", 44, True, 0, 240),
                       ("Heading1", 30, True, 300, 140), ("Heading2", 24, True, 220, 100),
                       ("Heading3", 21, True, 180, 80), ("Heading4", 21, True, 160, 80),
                       ("Heading5", 21, True, 160, 80), ("Code", 17, False, 80, 120),
                       ("Quote", 21, False, 80, 120), ("TableAfter", 2, False, 0, 60)]
        for name, size, bold, before, after in definitions:
            style = el(root, "style", {"type": "paragraph", "styleId": name})
            if name == "Normal":
                style.set(f"{{{W}}}default", "1")
            el(style, "name", {"val": "heading " + name[-1] if name.startswith("Heading") else name})
            if name != "Normal":
                el(style, "basedOn", {"val": "Normal"})
            el(style, "next", {"val": "Normal"})
            el(style, "qFormat")
            props = el(style, "pPr")
            if name.startswith("Heading") or name == "Title":
                el(props, "keepNext")
            if name == "Code":
                el(props, "shd", {"val": "clear", "fill": "F4F6F8"})
            el(props, "spacing", {"before": before, "after": after, "line": 280 if name == "Code" else 300, "lineRule": "auto"})
            if name == "Quote":
                el(props, "ind", {"left": 280})
            if name.startswith("Heading"):
                el(props, "outlineLvl", {"val": int(name[-1]) - 1})
            rprops = el(style, "rPr")
            if name == "Code":
                el(rprops, "rFonts", {"ascii": "Consolas", "hAnsi": "Consolas", "eastAsia": self.font_name})
            if bold:
                el(rprops, "b")
            el(rprops, "color", {"val": "000000" if bold else "111111"})
            el(rprops, "sz", {"val": size})
        for name in ("Hyperlink", "CodeChar"):
            style = el(root, "style", {"type": "character", "styleId": name})
            el(style, "name", {"val": name})
            props = el(style, "rPr")
            if name == "Hyperlink":
                el(props, "color", {"val": "174E86"})
                el(props, "u", {"val": "single"})
            else:
                el(props, "rFonts", {"ascii": "Consolas", "hAnsi": "Consolas", "eastAsia": self.font_name})
        return root

    def numbering(self):
        root = ET.Element(f"{{{W}}}numbering")
        for identifier, kind in ((1, "bullet"), (2, "decimal")):
            abstract = el(root, "abstractNum", {"abstractNumId": identifier})
            el(abstract, "multiLevelType", {"val": "multilevel"})
            for level in range(9):
                item = el(abstract, "lvl", {"ilvl": level})
                el(item, "start", {"val": 1})
                el(item, "numFmt", {"val": kind})
                el(item, "lvlText", {"val": "•" if kind == "bullet" else f"%{level + 1}."})
                el(item, "lvlJc", {"val": "left"})
                props = el(item, "pPr")
                el(props, "ind", {"left": 360 * (level + 1), "hanging": 240})
        for identifier in (1, 2):
            el(el(root, "num", {"numId": identifier}), "abstractNumId", {"val": identifier})
        return root

    def document(self, root):
        document = ET.Element(f"{{{W}}}document")
        body = el(document, "body")
        self.nodes(body, root.children)
        if self.pending:
            self.paragraph(body)
        section = el(body, "sectPr")
        footer = el(section, "footerReference", {"type": "default"})
        footer.set(f"{{{R}}}id", "rIdFooter")
        attrs = {"w": self.page_size[0], "h": self.page_size[1]}
        if self.page_size[0] > self.page_size[1]:
            attrs["orient"] = "landscape"
        el(section, "pgSz", attrs)
        el(section, "pgMar", {"top": 1134, "right": 1440, "bottom": 1134, "left": 1440, "header": 360, "footer": 540, "gutter": 0})
        return document


def relationships(items):
    root = ET.Element(f"{{{PKG}}}Relationships")
    for identifier, kind, target in items:
        ET.SubElement(root, f"{{{PKG}}}Relationship", {"Id": identifier, "Type": kind, "Target": target})
    return root


def write_docx(path, root, title, font_name="Microsoft YaHei", paper="A4", landscape=False):
    writer = Writer(font_name, paper, landscape)
    document = writer.document(root)
    footer = ET.Element(f"{{{W}}}ftr")
    paragraph = el(footer, "p")
    el(el(paragraph, "pPr"), "jc", {"val": "center"})
    writer.run(paragraph, "Page ")
    for instruction, suffix in (("PAGE", " / "), ("NUMPAGES", "")):
        field = el(paragraph, "fldSimple", {"instr": instruction})
        writer.run(field, "1")
        writer.run(paragraph, suffix)
    settings = ET.Element(f"{{{W}}}settings")
    el(settings, "updateFields", {"val": "true"})
    fonts = ET.Element(f"{{{W}}}fonts")
    for name in dict.fromkeys((font_name, "Consolas")):
        el(fonts, "font", {"name": name})
    content_types = ET.Element(f"{{{CT}}}Types")
    for extension, kind in (("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml")):
        ET.SubElement(content_types, f"{{{CT}}}Default", {"Extension": extension, "ContentType": kind})
    overrides = {"document": "document.main", "styles": "styles", "numbering": "numbering", "settings": "settings", "fontTable": "fontTable", "footer1": "footer"}
    for filename, kind in overrides.items():
        ET.SubElement(content_types, f"{{{CT}}}Override", {"PartName": f"/word/{filename}.xml", "ContentType": f"application/vnd.openxmlformats-officedocument.wordprocessingml.{kind}+xml"})
    for part, kind in (("core", "application/vnd.openxmlformats-package.core-properties+xml"), ("app", "application/vnd.openxmlformats-officedocument.extended-properties+xml")):
        ET.SubElement(content_types, f"{{{CT}}}Override", {"PartName": f"/docProps/{part}.xml", "ContentType": kind})
    core_ns = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties"
    dc_ns = "http://purl.org/dc/elements/1.1/"
    core = ET.Element(f"{{{core_ns}}}coreProperties")
    ET.SubElement(core, f"{{{dc_ns}}}title").text = title
    app_ns = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"
    app = ET.Element(f"{{{app_ns}}}Properties")
    ET.SubElement(app, f"{{{app_ns}}}Application").text = "Bing offline document export"
    rel_base = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/"
    package_rels = relationships([("rIdDocument", rel_base + "officeDocument", "word/document.xml"),
                                  ("rIdCore", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml"),
                                  ("rIdApp", rel_base + "extended-properties", "docProps/app.xml")])
    doc_rels = relationships([(f"rId{kind.title()}", rel_base + kind, f"{kind}.xml") for kind in ("styles", "numbering", "settings", "fontTable")] + [("rIdFooter", rel_base + "footer", "footer1.xml")])
    parts = {"[Content_Types].xml": content_types, "_rels/.rels": package_rels,
             "word/document.xml": document, "word/styles.xml": writer.styles(),
             "word/numbering.xml": writer.numbering(), "word/settings.xml": settings,
             "word/fontTable.xml": fonts, "word/footer1.xml": footer,
             "word/_rels/document.xml.rels": doc_rels, "docProps/core.xml": core, "docProps/app.xml": app}
    with ZipFile(path, "w", compression=ZIP_DEFLATED) as archive:
        for name, part in parts.items():
            archive.writestr(name, xml_bytes(part))
