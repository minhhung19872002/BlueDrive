"""Does an editor keep everything in an Office file?

  python roundtrip.py make <dir>                    writes sample.docx, sample.xlsx, sample.pptx
  python roundtrip.py compare <before> <after>      lists what is lost, added or changed; exit code 1 when anything is

Compares content and formatting as a reader sees them, not bytes: an editor may write the same document another way (runs split or
merged, styles moved into the text). Needs python-docx, openpyxl, python-pptx, Pillow. Sample files only, never people's files.
"""
import datetime
import difflib
import hashlib
import io
import os
import sys
import zipfile

from lxml import etree

W = '{http://schemas.openxmlformats.org/wordprocessingml/2006/main}'
VIET = 'Tiếng Việt có dấu: Đặng Thuỳ Trâm, “ngoặc kép” – 100 % ﹙ﬁ﹚ 😀'


def digest(data):
    return hashlib.sha256(data).hexdigest()[:12]


def picture():
    from PIL import Image, ImageDraw
    image = Image.new('RGB', (240, 120), (11, 83, 148))
    ImageDraw.Draw(image).ellipse((80, 20, 160, 100), fill=(255, 200, 0))
    out = io.BytesIO()
    image.save(out, 'PNG')
    return io.BytesIO(out.getvalue())


# ---------- samples ----------

def make_docx(path):
    from docx import Document
    from docx.enum.section import WD_ORIENT, WD_SECTION
    from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_COLOR_INDEX
    from docx.oxml import OxmlElement, parse_xml
    from docx.oxml.ns import qn
    from docx.shared import Cm, Pt, RGBColor
    d = Document()
    d.core_properties.title, d.core_properties.author = 'Round trip sample', 'BlueDrive'
    d.add_heading('Quarterly report', 0)
    d.add_heading('Heading one', 1)
    d.add_heading('Heading two', 2)
    p = d.add_paragraph('Plain, ')
    for text, name in (('bold, ', 'bold'), ('italic, ', 'italic'), ('underlined, ', 'underline')):
        setattr(p.add_run(text), name, True)
    for text, name in (('struck, ', 'strike'), ('sup', 'superscript'), ('sub', 'subscript')):
        setattr(p.add_run(text).font, name, True)
    r = p.add_run('red 16 pt Georgia, ')
    r.font.color.rgb, r.font.size, r.font.name = RGBColor(0xC0, 0, 0), Pt(16), 'Georgia'
    p.add_run('highlighted').font.highlight_color = WD_COLOR_INDEX.YELLOW
    d.add_paragraph(VIET)
    for a in (WD_ALIGN_PARAGRAPH.CENTER, WD_ALIGN_PARAGRAPH.RIGHT, WD_ALIGN_PARAGRAPH.JUSTIFY):
        p = d.add_paragraph('Aligned text that is long enough to wrap onto a second line of the page, so that justification shows. ' * 2)
        p.alignment = a
        p.paragraph_format.space_after, p.paragraph_format.line_spacing, p.paragraph_format.left_indent = Pt(12), 1.5, Cm(1)
    for s in ('List Bullet', 'List Bullet 2', 'List Number', 'List Number'):
        d.add_paragraph('Item of ' + s, s)
    p = d.add_paragraph('Tab\tstops\tand a link: ')
    p.paragraph_format.tab_stops.add_tab_stop(Cm(4))
    link = OxmlElement('w:hyperlink')
    link.set(qn('r:id'), d.part.relate_to('https://example.com/a?b=1&c=2', 'http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink', True))
    run = OxmlElement('w:r')
    text = OxmlElement('w:t')
    text.text = 'example link'
    run.append(text)
    link.append(run)
    p._p.append(link)
    t = d.add_table(4, 3, 'Light Grid Accent 1')
    for i, row in enumerate(t.rows):
        for j, cell in enumerate(row.cells):
            cell.text = f'R{i + 1}C{j + 1}'
    t.cell(0, 0).merge(t.cell(0, 1)).text = 'Merged across'
    t.cell(2, 2).merge(t.cell(3, 2)).text = 'Merged down'
    t.cell(1, 1)._tc.get_or_add_tcPr().append(parse_xml(f'<w:shd xmlns:w="{W[1:-1]}" w:val="clear" w:color="auto" w:fill="FFE699"/>'))
    d.add_picture(picture(), Cm(6))
    d.add_comment(d.paragraphs[4].runs[0], 'A comment: ý kiến', 'Ana', 'A')
    p = d.add_paragraph('Tracked: ')
    when = 'w:author="Ana" w:date="2026-12-24T08:00:00Z"'
    p._p.append(parse_xml(f'<w:ins xmlns:w="{W[1:-1]}" w:id="901" {when}><w:r><w:t>inserted</w:t></w:r></w:ins>'))
    p._p.append(parse_xml(f'<w:del xmlns:w="{W[1:-1]}" w:id="902" {when}><w:r><w:delText>deleted</w:delText></w:r></w:del>'))
    p = d.add_paragraph('Page field: ')
    p._p.append(parse_xml(f'<w:fldSimple xmlns:w="{W[1:-1]}" w:instr=" NUMPAGES "><w:r><w:t>2</w:t></w:r></w:fldSimple>'))
    p = d.add_paragraph('Equation: ')
    p._p.append(parse_xml('<m:oMath xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math"><m:sSup><m:e><m:r><m:t>x</m:t></m:r></m:e>'
                          '<m:sup><m:r><m:t>2</m:t></m:r></m:sup></m:sSup></m:oMath>'))
    s = d.sections[0]
    s.header.paragraphs[0].text, s.footer.paragraphs[0].text = 'Header text', 'Footer text'
    s.left_margin = Cm(3)
    s = d.add_section(WD_SECTION.NEW_PAGE)
    s.orientation, s.page_width, s.page_height = WD_ORIENT.LANDSCAPE, s.page_height, s.page_width
    d.add_paragraph('A landscape page.')
    d.save(path)


def make_xlsx(path):
    from openpyxl import Workbook
    from openpyxl.chart import BarChart, Reference
    from openpyxl.comments import Comment
    from openpyxl.drawing.image import Image
    from openpyxl.formatting.rule import CellIsRule, ColorScaleRule
    from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
    from openpyxl.workbook.defined_name import DefinedName
    from openpyxl.worksheet.datavalidation import DataValidation
    from openpyxl.worksheet.table import Table, TableStyleInfo
    b = Workbook()
    s = b.active
    s.title = 'Doanh thu'
    s.append(['Tháng', 'Số lượng', 'Đơn giá', 'Thành tiền', 'Tỉ lệ', 'Ngày'])
    for i in range(1, 7):
        s.append([f'Tháng {i}', i * 10, 12345.678 * i, f'=B{i + 1}*C{i + 1}', f'=D{i + 1}/SUM($D$2:$D$7)', datetime.date(2026, i, 15)])
        s[f'C{i + 1}'].number_format, s[f'D{i + 1}'].number_format = '#,##0.00', '#,##0 "₫"'
        s[f'E{i + 1}'].number_format, s[f'F{i + 1}'].number_format = '0.0%', 'dd/mm/yyyy'
    s['A9'], s['B9'] = 'Tổng', '=SUM(B2:B7)'
    s['A10'], s['B10'] = 'Điều kiện', '=IF(B9>100,"Đạt",VLOOKUP("Tháng 1",A2:B7,2,FALSE))'
    s['A11'], s['B11'], s['A12'], s['B12'], s['A13'] = 'Lỗi', '=1/0', 'Đúng/sai', True, VIET
    s['A14'] = "'00123"
    s['A15'], s['A15'].number_format = '00123', '@'
    line = Side(style='medium', color='FF0B5394')
    for c in s[1]:
        c.font, c.fill = Font(name='Calibri', bold=True, color='FFFFFFFF', size=12), PatternFill('solid', fgColor='FF0B5394')
        c.alignment, c.border = Alignment(horizontal='center', vertical='center', wrap_text=True), Border(line, line, line, line)
    s.merge_cells('A17:C18')
    s['A17'] = 'Ô gộp'
    s.column_dimensions['A'].width, s.column_dimensions['D'].width, s.row_dimensions[1].height = 24, 18, 30
    s.column_dimensions['H'].hidden = True
    s.freeze_panes = 'B2'
    s.conditional_formatting.add('B2:B7', CellIsRule(operator='greaterThan', formula=['30'], fill=PatternFill('solid', bgColor='FFC6EFCE')))
    s.conditional_formatting.add('C2:C7', ColorScaleRule(start_type='min', start_color='FFFFFF', end_type='max', end_color='F8696B'))
    rule = DataValidation('list', formula1='"Có,Không"', allow_blank=True)
    s.add_data_validation(rule)
    rule.add('G2:G7')
    s['A9'].comment = Comment('Ghi chú ô', 'Ana')
    s['A19'], s['A19'].hyperlink = 'Liên kết', 'https://example.com/'
    b.defined_names['TongSoLuong'] = DefinedName('TongSoLuong', attr_text="'Doanh thu'!$B$9")
    chart = BarChart()
    chart.title = 'Số lượng'
    chart.add_data(Reference(s, min_col=2, min_row=1, max_row=7), titles_from_data=True)
    chart.set_categories(Reference(s, min_col=1, min_row=2, max_row=7))
    s.add_chart(chart, 'I2')
    s.add_image(Image(picture()), 'I20')
    s.print_title_rows, s.page_setup.orientation = '1:1', 'landscape'
    t = b.create_sheet('Bảng')
    for row in (['Mã', 'Tên'], ['001', 'Một'], ['002', 'Hai']):
        t.append(row)
    t.add_table(Table(displayName='Bang1', ref='A1:B3', tableStyleInfo=TableStyleInfo('TableStyleMedium2', showRowStripes=True)))
    t.sheet_properties.tabColor = 'FF9900'
    b.create_sheet('Ẩn').sheet_state = 'hidden'
    b.save(path)


def make_pptx(path):
    from pptx import Presentation
    from pptx.chart.data import CategoryChartData
    from pptx.dml.color import RGBColor
    from pptx.enum.chart import XL_CHART_TYPE
    from pptx.enum.shapes import MSO_CONNECTOR, MSO_SHAPE
    from pptx.oxml import parse_xml
    from pptx.util import Cm, Pt
    d = Presentation()
    s = d.slides.add_slide(d.slide_layouts[0])
    s.shapes.title.text, s.placeholders[1].text = 'Kế hoạch 2027', VIET
    s.notes_slide.notes_text_frame.text = 'Ghi chú của người trình bày'
    s = d.slides.add_slide(d.slide_layouts[1])
    s.shapes.title.text = 'Bullets'
    f = s.placeholders[1].text_frame
    f.text = 'First'
    for level, text in ((1, 'Second level'), (2, 'Third level')):
        p = f.add_paragraph()
        p.text, p.level = text, level
    r = f.add_paragraph().add_run()
    r.text, r.font.bold, r.font.size, r.font.color.rgb = 'Bold red 28', True, Pt(28), RGBColor(0xC0, 0, 0)
    r.hyperlink.address = 'https://example.com/'
    s = d.slides.add_slide(d.slide_layouts[5])
    s.shapes.title.text = 'Shapes'
    box = s.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, Cm(2), Cm(5), Cm(6), Cm(3))
    box.text, box.rotation = 'Rotated', 15
    box.fill.solid()
    box.fill.fore_color.rgb = RGBColor(0xFF, 0xC0, 0)
    s.shapes.add_connector(MSO_CONNECTOR.STRAIGHT, Cm(8), Cm(6), Cm(12), Cm(9))
    s.shapes.add_picture(picture(), Cm(13), Cm(5), Cm(6))
    a, b = (s.shapes.add_shape(MSO_SHAPE.OVAL, Cm(x), Cm(12), Cm(2), Cm(2)) for x in (2, 5))
    s.shapes.add_group_shape([a, b])
    t = s.shapes.add_table(2, 3, Cm(10), Cm(12), Cm(12), Cm(3)).table
    for i in range(2):
        for j in range(3):
            t.cell(i, j).text = f'R{i + 1}C{j + 1}'
    t.cell(0, 0).merge(t.cell(0, 1))
    s = d.slides.add_slide(d.slide_layouts[6])
    data = CategoryChartData()
    data.categories = ['Q1', 'Q2', 'Q3']
    data.add_series('Kế hoạch', (1.5, 2.5, 3.5))
    data.add_series('Thực tế', (1.2, 2.8, 3.1))
    chart = s.shapes.add_chart(XL_CHART_TYPE.COLUMN_CLUSTERED, Cm(2), Cm(2), Cm(18), Cm(12), data).chart
    # python-pptx writes negative axis ids, which the schema does not allow.
    for e in chart._chartSpace.iter('{*}axId', '{*}crossAx'):
        e.set('val', e.get('val').lstrip('-'))
    s.background.fill.solid()
    s.background.fill.fore_color.rgb = RGBColor(0xEA, 0xF2, 0xFA)
    s.element.append(parse_xml('<p:transition xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" spd="slow"><p:fade/></p:transition>'))
    s = d.slides.add_slide(d.slide_layouts[6])
    s.element.set('show', '0')
    d.save(path)


# ---------- what a reader sees, as lines ----------

def read_docx(path):
    from docx import Document
    from docx.table import Table
    from docx.text.paragraph import Paragraph
    from docx.text.run import Run
    d = Document(path)
    numbering = d.part.numbering_part.element if any(r.reltype.endswith('/numbering') for r in d.part.rels.values()) else None

    def styled(style, get):
        while style is not None:
            if (v := get(style)) is not None:
                return v
            style = style.base_style
        return None

    def font(run, para):
        def one(get):
            for source in (run, run.style, para.style):
                v = get(source) if source is run else styled(source, get)
                if v is not None:
                    return v
            return None
        size = one(lambda x: x.font.size)
        color = one(lambda x: x.font.color.rgb if x.font.color is not None and x.font.color.type is not None else None)
        flags = [n for n in ('bold', 'italic', 'underline', 'strike', 'superscript', 'subscript') if one(lambda x, n=n: getattr(x.font, n))]
        return ' '.join(flags + [f'{size.pt:g}pt' if size else '', str(color or ''), one(lambda x: x.font.name) or '', str(run.font.highlight_color or '')]).split()

    def kind(para):
        source = para._p.pPr.numPr if para._p.pPr is not None else None
        if source is None:
            source = styled(para.style, lambda s: s.element.pPr.numPr if s.element.pPr is not None else None)
        if source is None or source.numId is None or numbering is None:
            return ''
        level = source.ilvl.val if source.ilvl is not None else 0
        for num in numbering.findall(W + 'num'):
            if num.get(W + 'numId') == str(source.numId.val):
                abstract = num.find(W + 'abstractNumId').get(W + 'val')
                for a in numbering.findall(W + 'abstractNum'):
                    if a.get(W + 'abstractNumId') == abstract:
                        for lvl in a.findall(W + 'lvl'):
                            if lvl.get(W + 'ilvl') == str(level):
                                return f'list {lvl.find(W + "numFmt").get(W + "val")} level {level}'
        return ''

    def paragraph(para, at):
        f = para.paragraph_format
        get = lambda n: getattr(f, n) if getattr(f, n) is not None else styled(para.style, lambda s: getattr(s.paragraph_format, n))
        length = lambda n: f'{n}={get(n).pt:.0f}pt' if get(n) else ''
        spacing = get('line_spacing')
        yield f'{at} [{para.style.name if para.style is not None else "no style"}] {get("alignment") or "LEFT"} {kind(para)} {length("space_after")} {length("left_indent")} ' \
              f'line={spacing if spacing is None or isinstance(spacing, float) else spacing.pt} tabs={[round(t.position.pt) for t in f.tab_stops]}'
        pieces = []
        for r in para._p.iter(W + 'r'):
            run, tags, up = Run(r, para), [], r.getparent()
            while up is not None and up is not para._p:
                tag = etree.QName(up).localname
                if tag == 'hyperlink':
                    rid = up.get('{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id')
                    tags.append('link ' + (para.part.rels[rid].target_ref if rid else '#' + (up.get(W + 'anchor') or '')))
                elif tag in ('ins', 'del'):
                    tags.append(f'{tag} by {up.get(W + "author")}')
                up = up.getparent()
            text = run.text + ''.join(t.text or '' for t in r.iter(W + 'delText'))
            look = ' '.join(tags + font(run, para))
            if text and pieces and pieces[-1][0] == look:
                pieces[-1][1] += text
            elif text:
                pieces.append([look, text])
        yield from (f'{at}   {text!r} <{look}>' for look, text in pieces)
        for fld in list(para._p.iter(W + 'fldSimple')) + list(para._p.iter(W + 'instrText')):
            yield f'{at}   field {(fld.get(W + "instr") or fld.text or "").strip()}'
        for m in para._p.iter('{http://schemas.openxmlformats.org/officeDocument/2006/math}oMath'):
            yield f'{at}   equation {"".join(m.itertext())}'
        for blip in para._p.iter('{http://schemas.openxmlformats.org/drawingml/2006/main}blip'):
            ext = next(para._p.iter('{http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing}extent'))
            rid = blip.get('{http://schemas.openxmlformats.org/officeDocument/2006/relationships}embed')
            yield f'{at}   picture {digest(para.part.related_parts[rid].blob)} {int(ext.get("cx")) // 12700}x{int(ext.get("cy")) // 12700}pt'

    def blocks(parent, at):
        for n, child in enumerate(parent.iter_inner_content()):
            if isinstance(child, Paragraph):
                yield from paragraph(child, f'{at}{n}')
            elif isinstance(child, Table):
                yield f'{at}{n} table [{child.style.name if child.style else ""}] {len(child.rows)}x{len(child.columns)}'
                for i, tr in enumerate(child._tbl.tr_lst):
                    for j, tc in enumerate(tr.tc_lst):
                        shade = tc.find(f'{W}tcPr/{W}shd')
                        text = '|'.join(''.join(t.text or '' for t in p.iter(W + 't')) for p in tc.p_lst)
                        yield f'{at}{n} cell {i},{j} span={tc.grid_span} down={tc.vMerge} fill={shade.get(W + "fill") if shade is not None else ""} {text!r}'

    yield f'title {d.core_properties.title!r} author {d.core_properties.author!r}'
    yield from blocks(d, 'body ')
    for i, s in enumerate(d.sections):
        yield f'section {i} {s.start_type} {s.orientation} {s.page_width.pt:.0f}x{s.page_height.pt:.0f} margins ' + ' '.join(
            f'{getattr(s, m).pt:.0f}' for m in ('left_margin', 'right_margin', 'top_margin', 'bottom_margin'))
        yield from blocks(s.header, f'header {i} ')
        yield from blocks(s.footer, f'footer {i} ')
    for c in d.comments:
        yield f'comment {c.author}: {c.text!r}'


def read_xlsx(path):
    from openpyxl import load_workbook
    b = load_workbook(path)
    color = lambda c: '' if c is None else c.rgb[-6:] if c.type == 'rgb' else f'{c.type}{c.theme if c.type == "theme" else c.indexed}'
    for name, value in b.defined_names.items():
        yield f'name {name} = {value.attr_text}'
    for s in b:
        at = f'{s.title}!'
        yield f'{at} state={s.sheet_state} freeze={s.freeze_panes} tab={color(s.sheet_properties.tabColor)} {s.page_setup.orientation} titles={s.print_title_rows}'
        yield f'{at} merged {sorted(str(r) for r in s.merged_cells.ranges)}'
        for k, c in sorted(s.column_dimensions.items()):
            if c.customWidth or c.hidden:
                yield f'{at} column {k} width={c.width:.0f} hidden={bool(c.hidden)}'
        for k, r in sorted(s.row_dimensions.items()):
            if r.height and r.customHeight:
                yield f'{at} row {k} height={r.height:.0f}'
        for row in s.iter_rows():
            for c in row:
                if c.value is None and not c.has_style:
                    continue
                f, a = c.font, c.alignment
                sides = [f'{n}:{x.style}:{color(x.color)}' for n in ('left', 'right', 'top', 'bottom') if (x := getattr(c.border, n)) is not None and x.style]
                yield f'{at}{c.coordinate} {c.value!r} {c.data_type} format={c.number_format.replace(chr(92) + ' ', ' ')} font={f.name},{f.sz:g},{"b" if f.b else ""}{"i" if f.i else ""}' \
                      f'{f.u or ""},{color(f.color)} fill={c.fill.fill_type or ""},{color(c.fill.fgColor) if c.fill.fill_type else ""} ' \
                      f'align={a.horizontal},{a.vertical},{bool(a.wrap_text)} {" ".join(sides)}'
                if c.comment:
                    yield f'{at}{c.coordinate} comment {c.comment.author}: {c.comment.text!r}'
                if c.hyperlink:
                    yield f'{at}{c.coordinate} link {c.hyperlink.target or c.hyperlink.location}'
        for area, rules in s.conditional_formatting._cf_rules.items():
            for r in rules:
                yield f'{at} conditional {area.sqref} {r.type} {r.operator} {r.formula}'
        for v in s.data_validations.dataValidation:
            yield f'{at} validation {v.sqref} {v.type} {v.formula1}'
        for t in s.tables.values():
            yield f'{at} table {t.displayName} {t.ref} {t.tableStyleInfo.name if t.tableStyleInfo else ""}'
        for c in s._charts:
            yield f'{at} chart {type(c).__name__} at {c.anchor._from.col},{c.anchor._from.row} series=' + str(
                [(x.val.numRef.f if x.val else '', x.cat and (x.cat.strRef or x.cat.numRef).f) for x in c.series])
        for i in s._images:
            yield f'{at} picture {digest(i._data())} at {i.anchor._from.col},{i.anchor._from.row}'


def read_pptx(path):
    from pptx import Presentation
    from pptx.util import Length
    d = Presentation(path)
    rgb = lambda f: str(f.fore_color.rgb) if f.type == 1 and f.fore_color.type == 1 else str(f.type)
    pt = lambda v: '-' if v is None else f'{Length(v).pt:.0f}'

    def text(frame, at):
        for i, p in enumerate(frame.paragraphs):
            pieces = []
            for r in p.runs:
                f = r.font
                look = f'{"b" if f.bold else ""}{"i" if f.italic else ""}{"u" if f.underline else ""} {f.size.pt if f.size else ""} ' \
                       f'{f.color.rgb if f.color and f.color.type == 1 else ""} {r.hyperlink.address or ""}'
                if pieces and pieces[-1][0] == look:
                    pieces[-1][1] += r.text
                else:
                    pieces.append([look, r.text])
            yield from (f'{at} p{i} level={p.level} align={p.alignment} {t!r} <{" ".join(k.split())}>' for k, t in pieces)

    def shape(s, at):
        at = f'{at} {s.name!r}'
        yield f'{at} {s.shape_type} {"placeholder " + str(s.placeholder_format.type) if s.is_placeholder else ""} ' \
              f'{pt(s.left)},{pt(s.top)} {pt(s.width)}x{pt(s.height)} rotation={getattr(s, "rotation", 0):g}' + (f' fill={rgb(s.fill)}' if hasattr(s, 'fill') else '')
        if s.shape_type == 6:
            for x in s.shapes:
                yield from shape(x, at)
        elif s.shape_type == 13:
            yield f'{at} picture {digest(s.image.blob)}'
        elif s.has_chart:
            c = s.chart
            yield f'{at} chart {c.chart_type} {[str(x) for x in c.plots[0].categories]} {[(x.name, tuple(x.values)) for x in c.plots[0].series]}'
        elif s.has_table:
            for i, row in enumerate(s.table.rows):
                for j, c in enumerate(row.cells):
                    yield f'{at} cell {i},{j} span={c.span_width if c.is_merge_origin else 1}x{c.span_height if c.is_merge_origin else 1} {c.text!r}'
        elif s.has_text_frame:
            yield from text(s.text_frame, at)

    yield f'size {pt(d.slide_width)}x{pt(d.slide_height)}'
    for n, s in enumerate(d.slides, 1):
        transition = next((etree.QName(c).localname for t in s.element.iter('{*}transition') for c in t), '')
        yield f'slide {n} layout={s.slide_layout.name!r} hidden={s.element.get("show") == "0"} background={"own" if s._element.cSld.bg is not None else "layout"} transition={transition}'
        for x in s.shapes:
            yield from shape(x, f'slide {n}')
        if s.has_notes_slide:
            yield f'slide {n} notes {s.notes_slide.notes_text_frame.text!r}'


READERS = {'.docx': read_docx, '.xlsx': read_xlsx, '.pptx': read_pptx}


def compare(before, after):
    kind = os.path.splitext(before)[1].lower()
    with zipfile.ZipFile(after) as z:
        if (bad := z.testzip()) is not None:
            return [f'broken part: {bad}']
    a, b = (list(READERS[kind](p)) for p in (before, after))
    return [x for x in difflib.unified_diff(a, b, lineterm='', n=0) if x[:1] in '+-' and x[:3] not in ('+++', '---')]


def main(args):
    if len(args) == 2 and args[0] == 'make':
        os.makedirs(args[1], exist_ok=True)
        for kind, build in (('docx', make_docx), ('xlsx', make_xlsx), ('pptx', make_pptx)):
            build(os.path.join(args[1], 'sample.' + kind))
        return 0
    if len(args) == 3 and args[0] == 'compare':
        differences = compare(args[1], args[2])
        print('\n'.join(differences) or 'nothing lost')
        return 1 if differences else 0
    print(__doc__)
    return 2


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    sys.exit(main(sys.argv[1:]))
