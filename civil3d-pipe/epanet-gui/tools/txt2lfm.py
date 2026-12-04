"""글 형식 DFM(dfm2txt 결과) -> Lazarus LFM 변환 규칙.

사용: python txt2lfm.py <입력.txtdfm> <출력.lfm>

- LCL에 없는 VCL 속성은 지운다(Explicit*, OldCreateOrder, TextHeight,
  Ctl3D, WindowMenu ...).
- PixelsPerInch -> DesignTimePPI.
- TLinkLabel -> TLabel (OnLinkClick -> OnClick, <a> 태그 제거, 파란 밑줄).
- 이름 없는 TPage(TNotebook 쪽) -> PageN 이름 붙임.
- TeeChart(TChart · 계열)는 TAChart(TeeLaz) 속성으로 옮긴다
  (제목 · 범례 · 축 제목/글꼴/격자 · 바깥 여백 · 계열 색 · 점 모양 ...).
"""
import re
import sys

# 어느 클래스든 지울 속성
DROP_ANY = {
    'ExplicitLeft', 'ExplicitTop', 'ExplicitWidth', 'ExplicitHeight',
    'OldCreateOrder', 'TextHeight', 'IsControl', 'BevelKind',
    'DrawingStyle', 'Modified', 'SelLength', 'SelStart',
    'EditorEnabled', 'Ctl3D', 'ParentCtl3D', 'WindowMenu',
}
# 클래스별로 지울 속성
DROP_CLASS = {
    'TListBox': {'TabWidth'},
    'TPage': {'Caption'},   # LCL TPage has no Caption; pages are picked by PageIndex
}

# VCL: a TGroupBox child's Left/Top are measured from the box's top-left
# corner. LCL (win32): from the inside of the frame, below the caption.
# Measured on Windows 11 with the forms' font (Segoe UI, Height -12):
GROUPBOX_OFFSET = (2, 18)

# 클래스별로 더할 속성 (LCL 기본값이 VCL 모양과 다른 것)
EXTRA_PROPS = {
    # VCL grids draw the focused cell with a black dotted rectangle
    # VCL row heights exclude the grid line, LCL's include it: VCL's default
    # DefaultRowHeight 24 + 1 grid line = 25 (a DefaultRowHeight in the form
    # file comes later and is raised by 1 below)
    'TStringGrid': ['FocusColor = clBlack', 'DefaultRowHeight = 25'],
    'TDrawGrid': ['FocusColor = clBlack', 'DefaultRowHeight = 25'],
    # VCL file dialogs start with no title (Windows shows its own, e.g.
    # "다른 이름으로 저장"); LCL fills in English ones ("Save file as").
    # A Title in the form file comes later and still wins.
    'TSaveDialog': ["Title = ''"],
    'TOpenDialog': ["Title = ''"],
    'TOpenTxtFileDialog': ["Title = ''"],
}

SERIES_CLASSES = {'TLineSeries', 'TFastLineSeries', 'TPointSeries',
                  'TBarSeries', 'TAreaSeries'}

OBJ_RE = re.compile(r'^(\s*)(object|inherited|inline)\s+(?:(\w+)\s*:\s*)?(\w+)(.*)$')
PROP_RE = re.compile(r'^(\s*)([\w.]+)\s*=\s*(.*)$')


def value_end(lines, i, value):
    """여러 줄 값이면 끝 줄 번호를 돌려준다."""
    j = i
    v = value.strip()
    if v == '(' or (v.startswith('(') and not v.endswith(')')):
        while not lines[j].rstrip().endswith(')'):
            j += 1
    elif v == '{' or (v.startswith('{') and not v.endswith('}')):
        while not lines[j].rstrip().endswith('}'):
            j += 1
    elif v == '<' or (v.startswith('<') and not v.endswith('>')):
        while not lines[j].rstrip().endswith('>'):
            j += 1
    elif v.endswith('+'):
        while lines[j].rstrip().endswith('+'):
            j += 1
    return j


def parse_object(lines, i):
    """lines[i] 가 object 줄일 때 (props, children, next_i) 를 돌려준다.
    props: [(name, [value lines...])], children: [(name, cls, props, kids)]"""
    props = []
    children = []
    i += 1
    while True:
        line = lines[i]
        if line.strip() == 'end':
            return props, children, i + 1
        m = OBJ_RE.match(line)
        if m:
            _, _, name, cls, _ = m.groups()
            p, k, i = parse_object(lines, i)
            children.append((name, cls, p, k))
            continue
        p = PROP_RE.match(line)
        if p:
            _, prop, value = p.groups()
            j = value_end(lines, i, value)
            vals = [value.strip()] + [l.strip() for l in lines[i + 1:j + 1]]
            props.append((prop, vals))
            i = j + 1
            continue
        i += 1


def pv(props, name, default=None):
    for k, v in props:
        if k == name:
            return v[0] if len(v) == 1 else v
    return default


def convert_chart(indent, name, props, children):
    """TeeChart TChart 블록 -> TAChart(TeeLaz) 블록 줄 목록."""
    pad = indent + '  '
    out = ['%sobject %s: TChart' % (indent, name)]
    W = int(pv(props, 'Width', '400'))
    H = int(pv(props, 'Height', '250'))
    for key in ('Left', 'Top', 'Width', 'Height', 'Align', 'Color',
                'Visible', 'OnMouseDown'):
        v = pv(props, key)
        if v is not None:
            out.append('%s%s = %s' % (pad, key, v))

    # 축
    axes = []
    for axname, align in (('LeftAxis', None), ('BottomAxis', 'calBottom')):
        a = ['%s  item' % pad]
        ip = pad + '    '
        if align:
            a.append('%sAlignment = %s' % (ip, align))
        # TeeChart draws the axis line (default width 2)
        a.append('%sAxisPen.Visible = True' % ip)
        if pv(props, axname + '.Axis.Visible') == 'False':
            a.append('%sAxisPen.Visible = False' % ip)
        a.append('%sAxisPen.Width = %s' % (ip, pv(props, axname + '.Axis.Width', '2')))
        if pv(props, axname + '.Grid.Visible') == 'False':
            a.append('%sGrid.Visible = False' % ip)
        else:
            a.append('%sGrid.Color = clSilver' % ip)
            a.append('%sGrid.Style = psSolid' % ip)
        fh = pv(props, axname + '.LabelsFormat.Font.Height')
        if fh:
            a.append('%sMarks.LabelFont.Height = %s' % (ip, fh))
        a.append('%sMinors = <>' % ip)
        cap = pv(props, axname + '.Title.Caption')
        if cap:
            a.append('%sTitle.Caption = %s' % (ip, cap))
        tfh = pv(props, axname + '.Title.Font.Height')
        if tfh:
            a.append('%sTitle.LabelFont.Height = %s' % (ip, tfh))
        if not align:
            a.append('%sTitle.LabelFont.Orientation = 900' % ip)
        a.append('%sTitle.Visible = True' % ip)
        a.append('%s  end' % pad)
        axes.append(a)
    out.append('%sMargins.Left = 1' % pad)
    out.append('%sMargins.Right = 1' % pad)
    out.append('%sMargins.Top = 1' % pad)
    out.append('%sMargins.Bottom = 1' % pad)
    out.append('%sAxisList = <' % pad)
    for a in axes:
        out.extend(a)
    out[-1] = out[-1] + '>'

    # 배경 벽(그림 영역) 색
    if pv(props, 'BackWall.Brush.Style') == 'bsClear':
        # a clear back wall: no wall colour and no frame around the plot
        out.append('%sBackColor = %s' % (pad, pv(props, 'Color', 'clBtnFace')))
        out.append('%sFrame.Visible = False' % pad)
    else:
        out.append('%sBackColor = %s' % (pad, pv(props, 'BackWall.Color', 'clWhite')))

    # 아래 글(Foot)
    fa = pv(props, 'Foot.Alignment')
    if fa:
        out.append('%sFoot.Alignment = %s' % (pad, fa))

    # 범례: TeeChart 는 기본으로 보임
    if pv(props, 'Legend.Visible') != 'False':
        out.append('%sLegend.Visible = True' % pad)
    la = pv(props, 'Legend.Alignment')
    out.append('%sLegend.Alignment = %s' % (pad, {
        'laLeft': 'laTopLeft', 'laTop': 'laTopCenter',
        'laBottom': 'laBottomCenter'}.get(la, 'laTopRight')))
    sw = pv(props, 'Legend.Symbol.Width') or pv(props, 'Legend.ColorWidth')
    if sw:
        out.append('%sLegend.SymbolWidth = %s' % (pad, sw))
    lf = pv(props, 'Legend.Font.Height')
    if lf:
        out.append('%sLegend.Font.Height = %s' % (pad, lf))

    # 바깥 여백: TeeChart 는 % 단위
    for side, key, base in (('Left', 'MarginLeft', W), ('Right', 'MarginRight', W),
                            ('Top', 'MarginTop', H), ('Bottom', 'MarginBottom', H)):
        v = pv(props, key)
        pct = int(v) if v is not None else 3
        out.append('%sMarginsExternal.%s = %d' % (pad, side, max(1, round(pct * base / 100))))

    # 제목: TeeChart 는 기본으로 보임
    tfh = pv(props, 'Title.Font.Height')
    if tfh:
        out.append('%sTitle.Font.Height = %s' % (pad, tfh))
    tfs = pv(props, 'Title.Font.Style')
    if tfs:
        out.append('%sTitle.Font.Style = %s' % (pad, tfs))
    txt = None
    for k, v in props:
        if k == 'Title.Text.Strings':
            txt = v
    if txt:
        out.append('%sTitle.Text.Strings = (' % pad)
        for t in txt[1:]:
            out.append('%s  %s' % (pad, t))
    out.append('%sTitle.Visible = %s' % (
        pad, 'False' if pv(props, 'Title.Visible') == 'False' else 'True'))

    # 눈금 숫자 형식 (TeeChart AxisValuesFormat)
    for axname in ('LeftAxis', 'BottomAxis'):
        f = pv(props, axname + '.AxisValuesFormat')
        if f:
            out.append('%s%sValuesFormat = %s' % (pad, axname, f))
        ang = pv(props, axname + '.LabelsAngle')
        if ang:
            out.append('%s%sLabelsAngle = %s' % (pad, axname, ang))

    # 확대 · 끌기
    if pv(props, 'Zoom.Allow') == 'False':
        out.append('%sAllowZoom = False' % pad)
    ap = pv(props, 'AllowPanning')
    if ap:
        out.append('%sAllowPanning = %s' % (pad, ap))

    # 계열
    for sname, scls, sprops, _ in children:
        out.extend(convert_series(pad, sname, scls, sprops))
    out.append('%send' % indent)
    return out


def convert_series(indent, name, cls, props):
    pad = indent + '  '
    out = ['%sobject %s: %s' % (indent, name, cls)]
    col = pv(props, 'SeriesColor')
    if cls == 'TBarSeries':
        if col:
            out.append('%sBarBrush.Color = %s' % (pad, col))
    elif cls == 'TAreaSeries':
        # TeeChart: SeriesColor fills the area, outlined (and divided at
        # each point) with black lines
        if col:
            out.append('%sAreaBrush.Color = %s' % (pad, col))
        out.append('%sAreaContourPen.Color = clBlack' % pad)
        out.append('%sAreaLinesPen.Color = clBlack' % pad)
        if pv(props, 'Stairs') == 'True':
            out.append('%sConnectType = ctStepXY' % pad)
    else:
        if col:
            out.append('%sSeriesColor = %s' % (pad, col))
        lp = pv(props, 'LinePen.Color')
        if lp:
            out.append('%sLinePen.Color = %s' % (pad, lp))
        pb = pv(props, 'Pointer.Brush.Color')
        if pb:
            out.append('%sPointer.Brush.Color = %s' % (pad, pb))
        ps = pv(props, 'Pointer.Style')
        if ps:
            out.append('%sPointer.Style = %s' % (pad, ps))
        if cls == 'TPointSeries':
            out.append('%sLineType = ltNone' % pad)
            out.append('%sShowPoints = True' % pad)
    t = pv(props, 'Title')
    if t:
        out.append('%sTitle = %s' % (pad, t))
    out.append('%send' % indent)
    return out


def bevel_borders(lines):
    """VCL: BevelKind (bkFlat ...) with BorderStyle = bsNone draws a thin
    border. LCL has no BevelKind, so such controls get BorderStyle = bsSingle.
    Returns a copy of lines with those BorderStyle lines changed."""
    lines = list(lines)
    stack = []   # [has_bevel, borderstyle_line_index]
    for i, line in enumerate(lines):
        if OBJ_RE.match(line):
            stack.append([False, None])
            continue
        if line.strip() == 'end':
            if stack:
                bev, bs = stack.pop()
                if bev and bs is not None:
                    lines[bs] = lines[bs].replace('bsNone', 'bsSingle')
            continue
        p = PROP_RE.match(line)
        if p and stack:
            prop, value = p.group(2), p.group(3).strip()
            if prop == 'BevelKind' and value != 'bkNone':
                stack[-1][0] = True
            elif prop == 'BorderStyle' and value == 'bsNone':
                stack[-1][1] = i
    return lines


def convert(lines):
    lines = bevel_borders(lines)
    out = []
    stack = []          # 클래스 이름
    page_count = {}     # 깊이 -> TPage 번호
    i = 0
    n = len(lines)
    while i < n:
        line = lines[i]
        m = OBJ_RE.match(line)
        if m:
            indent, kw, name, cls, rest = m.groups()
            depth = len(stack)
            if cls == 'TChart':
                props, children, i = parse_object(lines, i)
                out.extend(convert_chart(indent, name, props, children))
                continue
            if cls == 'TPage' and not name:
                k = page_count.get(depth, 0) + 1
                page_count[depth] = k
                name = 'Page%d' % k
            if cls == 'TLinkLabel':
                cls = 'TLabel'
                stack.append('TLinkLabel')
            else:
                stack.append(cls)
            page_count.pop(depth + 1, None)
            if name:
                out.append('%s%s %s: %s%s' % (indent, kw, name, cls, rest))
            else:
                out.append('%s%s %s%s' % (indent, kw, cls, rest))
            for extra in EXTRA_PROPS.get(stack[-1], []):
                out.append(indent + '  ' + extra)
            if stack[-1] == 'TLinkLabel':
                pad = indent + '  '
                out.append(pad + 'Cursor = crHandPoint')
                out.append(pad + 'Font.Color = clBlue')
                out.append(pad + 'Font.Style = [fsUnderline]')
                out.append(pad + 'ParentFont = False')
            i += 1
            continue
        if line.strip() == 'end':
            if stack:
                stack.pop()
            out.append(line)
            i += 1
            continue
        p = PROP_RE.match(line)
        if p:
            indent, prop, value = p.groups()
            cls = stack[-1] if stack else ''
            j = value_end(lines, i, value)
            block = lines[i:j + 1]
            base = prop.split('.')[0]
            drop = False
            if prop in DROP_ANY or base in DROP_ANY:
                drop = True
            elif prop in DROP_CLASS.get(cls, ()):
                drop = True
            elif cls == 'TLinkLabel':
                if prop == 'OnLinkClick':
                    block = ['%sOnClick = %s' % (indent, value)]
                elif prop == 'Caption':
                    block = [re.sub(r'</?a[^>]*>', '', l) for l in block]
                elif prop in ('TabStop', 'TabOrder'):
                    drop = True
            if prop == 'DefaultRowHeight' and cls in ('TStringGrid', 'TDrawGrid'):
                block = ['%s%s = %d' % (indent, prop, int(value) + 1)]
            if prop == 'PixelsPerInch':
                block = ['%sDesignTimePPI = %s' % (indent, value)]
            if (prop in ('Left', 'Top') and len(stack) >= 2
                    and stack[-2] == 'TGroupBox'):
                d = GROUPBOX_OFFSET[0 if prop == 'Left' else 1]
                block = ['%s%s = %d' % (indent, prop, int(value) - d)]
            if not drop:
                out.extend(block)
            i = j + 1
            continue
        out.append(line)
        i += 1
    return out


def main():
    src, dst = sys.argv[1], sys.argv[2]
    with open(src, 'r', encoding='latin-1') as f:
        lines = f.read().splitlines()
    out = convert(lines)
    with open(dst, 'w', encoding='latin-1', newline='\r\n') as f:
        f.write('\n'.join(out) + '\n')


if __name__ == '__main__':
    main()
