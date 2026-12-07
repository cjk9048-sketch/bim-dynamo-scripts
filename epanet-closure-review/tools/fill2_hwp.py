r"""간략 보고서형으로 초안 사본(hwp\draft.hwp) 채우기. 인자: 출력 경로, 쪽 그림 폴더.
순서(아래부터): Ⅲ 2)② → 2)① → 1)④ → ③②① → Ⅱ 표 6 → Ⅱ 검토조건 → 맨 위 요약 박스 → 그림 → 띄어쓰기."""
import sys, json, re
from hwpkit import Hwp

from workdir import SC
DEST, PAGES = sys.argv[1], sys.argv[2]
CJ = sys.argv[3] if len(sys.argv) > 3 else 'content2.json'   # content3.json = 보강판
C = json.load(open(SC + '\\out\\' + CJ, encoding='utf-8'))
H1 = '1) 1단계, 2단계 복선화 관로의 1열씩'
H2 = '2) 1단계, 2단계 복선화 관로 동시'
MM2 = 2 * 283.465
BLACK, RED, NAVY = (0, 0, 0), (192, 0, 0), (31, 56, 100)
FACE = '맑은 고딕'
THIN, NONE, DOUBLE = (1, 1), (0, 1), (8, 9)   # 초안 표 6 실측
HDR_FILL = 15921906                            # (242,242,242)

w = Hwp()
h = w.h
h.Open(SC + r'\hwp\draft.hwp', 'HWP', 'forceopen:true')


def ev(x):
    return int(round(x / 2.0)) * 2   # 문단 여백은 짝수(실측)


def set_para(left=None, ind=None, ls=None, align=None, prev=None, nxt=None, keep=None):
    ps = w.p.HParaShape
    w.a.GetDefault('ParagraphShape', ps.HSet)
    if left is not None:
        ps.LeftMargin = ev(left)
    if ind is not None:
        ps.Indentation = ev(ind)
    if ls is not None:
        ps.LineSpacingType = 0
        ps.LineSpacing = int(ls)
    if align is not None:
        ps.AlignType = align
    if prev is not None:
        ps.PrevSpacing = int(prev)
    if nxt is not None:
        ps.NextSpacing = int(nxt)
    if keep is not None:
        ps.KeepWithNext = keep
    w.a.Execute('ParagraphShape', ps.HSet)


def rich(s, pt):
    """** 굵게, ^^ 빨간 굵게."""
    bold = red = False
    for tok in re.split(r'(\*\*|\^\^)', s):
        if tok == '**':
            bold = not bold
        elif tok == '^^':
            red = not red
        elif tok:
            w.char(pt=pt, bold=bold or red, color=RED if red else BLACK, face=FACE)
            w.text(tok)
    w.char(pt=pt, bold=False, color=BLACK, face=FACE)


def cell_text(t):
    for i, s in enumerate(t.split('\n')):
        if i:
            w.para()
        if s:
            w.text(s)


def cell_style(left, right, top, bottom, fill, color=0):
    w.run('TableCellBlock')
    ps = w.p.HCellBorderFill
    w.a.GetDefault('CellBorderFill', ps.HSet)
    for side, (t, wd) in (('Left', left), ('Right', right), ('Top', top), ('Bottom', bottom)):
        setattr(ps, 'BorderType' + side, t)
        setattr(ps, 'BorderWidth' + side, wd)
        for nm in ('BorderColor' + side, 'BorderCorlor' + side):
            try:
                setattr(ps, nm, color)
            except Exception:
                pass
    if fill:
        ps.FillAttr.type = 1
        ps.FillAttr.WinBrushFaceColor = fill
        ps.FillAttr.WinBrushHatchColor = 0
        ps.FillAttr.WinBrushFaceStyle = h.HatchStyle('None')
        ps.FillAttr.WindowsBrush = 1
    else:
        ps.FillAttr.type = 0
    w.a.Execute('CellBorderFill', ps.HSet)
    w.run('Cancel')


def make_table(spec, pt=10):
    rows = spec['rows']
    nr, nc = len(rows), len(rows[0])
    hd = spec['header']
    assert w.table(nr, nc, spec['widths'], 6.0, vmargin_mm=0.8)
    ids = {}
    for r in range(nr):
        for c in range(nc):
            ids[(r, c)] = h.GetPos()[0]
            cell_text(rows[r][c])
            if not (r == nr - 1 and c == nc - 1):
                w.run('TableRightCell')

    def goto(r, c):
        assert h.SetPos(ids[(r, c)], 0, 0), (r, c)

    goto(0, 0)
    w.run('TableCellBlock', 'TableCellBlockExtend', 'TableColEnd')
    for _ in range(nr - 1):
        w.run('TableLowerCell')
    w.char(pt=pt, bold=False, color=BLACK, face=FACE)
    set_para(left=0, ind=0, ls=130, align=3, prev=0, nxt=0)
    try:
        w.run('TableVAlignCenter')
    except Exception:
        pass
    w.run('Cancel')
    goto(0, 0)
    w.run('TableCellBlock', 'TableCellBlockExtend', 'TableColEnd')
    for _ in range(hd - 1):
        w.run('TableLowerCell')
    w.char(bold=True)
    w.run('Cancel')
    region = {}
    for r0, c0, rs, cs in spec['merges']:
        for r in range(r0, r0 + rs):
            for c in range(c0, c0 + cs):
                region[(r, c)] = (r0, c0, r0 + rs - 1, c0 + cs - 1)
    for r in range(nr):
        for c in range(nc):
            r0, c0, r1, c1 = region.get((r, c), (r, c, r, c))
            goto(r, c)
            cell_style(NONE if c0 == 0 else THIN, NONE if c1 == nc - 1 else THIN,
                       DOUBLE if r0 == hd else THIN, DOUBLE if r1 == hd - 1 else THIN,
                       HDR_FILL if r0 < hd else 0)
    for r, c in spec.get('hl', []):
        goto(r, c)
        w.run('TableCellBlock')
        w.char(bold=True, color=RED)
        w.run('Cancel')
    for r, c, rs, cs in spec['merges']:   # 아래 · 오른쪽부터(칸 번호 밀림 방지)
        goto(r, c)
        w.run('TableCellBlock', 'TableCellBlockExtend')
        for _ in range(rs - 1):
            w.run('TableLowerCell')
        for _ in range(cs - 1):
            w.run('TableRightCell')
        w.run('TableMergeCell')
        w.run('Cancel')
    goto(0, 0)
    w.run('MoveParentList')
    w.run('MoveParaEnd')


assert w.find('현재 수리검토 상', from_top=True)
w.run('Cancel')
ps0 = w.p.HParaShape
w.a.GetDefault('ParagraphShape', ps0.HSet)
BASE = dict(left=ps0.LeftMargin, ind=ps0.Indentation, ls=ps0.LineSpacing, align=ps0.AlignType,
            prev=ps0.PrevSpacing, nxt=ps0.NextSpacing)
L1 = BASE['left']
HANG1 = 4.6 * MM2     # 「① 」 내어쓰기
HANG3 = 3.6 * MM2     # 「※ 」 내어쓰기


def line(s, kind, pt=None, keep=0):
    if kind == 'bullet':
        set_para(left=L1, ind=0, ls=170, align=0, prev=0, nxt=0, keep=keep)
        rich(s, pt or 12)
    elif kind == 'note':
        set_para(left=HANG3, ind=-HANG3, ls=140, align=0, prev=0, nxt=0, keep=keep)
        rich(s, pt or 9.5)


def table_para():
    set_para(left=0, ind=0, ls=100, align=3, prev=0, nxt=0, keep=0)


def del_empty_after():
    """현재 문단 뒤 빈 문단들 지우기. 끝나면 현재 문단 끝에 머묾."""
    n = 0
    while True:
        if not h.Run('MoveRight'):
            break
        a = h.GetPos()
        w.run('MoveParaEnd')
        b = h.GetPos()
        if a[1] == b[1] and b[2] == 0:
            w.run('MoveLeft')
            w.run('Delete')
            n += 1
        else:
            w.run('MoveParaBegin')
            w.run('MoveLeft')
            break
    return n


def num_line(head, num, k):
    assert w.find(head, from_top=True), head
    assert w.find(num), (head, num)
    w.run('Cancel')
    w.run('MoveParaEnd')
    set_para(left=L1 + HANG1, ind=-HANG1, ls=170, align=0, prev=0, nxt=0)
    rich(C['one'][k], 12)


def block_after(spec, res):
    w.para()
    table_para()
    make_table(spec, pt=10)
    w.para()
    line(C['note'], 'note')
    w.para()
    line(res, 'bullet')


# (보강판) Ⅲ 3) 검토결과 종합 — 문서 끝, 새 쪽
if 'sum_table' in C:
    w.run('MoveDocEnd')
    w.para()
    h.Run('BreakPage')
    line(C['sum_head'], 'bullet', keep=1)
    w.para()
    line(C['sum_t1'], 'bullet', keep=1)
    w.para()
    table_para()
    make_table(C['sum_table'], pt=9)
    w.para()
    line(C['sum_note'], 'note')
    w.para()
    line('', 'bullet')
    w.para()
    line(C['sum_t2'], 'bullet', keep=1)
    w.para()
    table_para()
    make_table(C['vel_table'], pt=9)
    w.para()
    line(C['vel_note'], 'note')
    w.para()
    line('', 'bullet')
    for s in C['sum_lines']:
        w.para()
        line(s, 'note' if s.startswith('※') else 'bullet')
    print('3) 뒤 빈 문단 지움', del_empty_after())

# Ⅲ 2) 동시 사고
num_line(H2, '②', C['cases2'][1])
block_after(C['table2'], C['res2'])
num_line(H2, '①', C['cases2'][0])
print('2)① 뒤 빈 문단', del_empty_after())

# Ⅲ 1) 1열씩 단수
num_line(H1, '④', C['cases1'][3])
print('1)④ 뒤 빈 문단(표 넣기 전)', del_empty_after())
block_after(C['table1'], C['res1'])
print('1) 끝 ~ 2) 사이 빈 문단', del_empty_after())
for k in reversed(C['cases1'][:3]):
    num_line(H1, C['no'][k], k)
    print(f'1){C["no"][k]} 뒤 빈 문단', del_empty_after())

# Ⅱ 표 6
assert w.find('구 분', from_top=True)
w.run('Cancel')
t6 = {(0, 0): h.GetPos()[0]}
for t in C['t6_head']:
    w.run('TableRightCell')
    w.char(bold=True)
    cell_text(t)
for r in range(5):
    w.run('TableRightCell')
    t6[(r + 1, 0)] = h.GetPos()[0]
    if r in (2, 4):
        cell_text(C['t6_stage'][r])
    w.run('TableRightCell')
    for j, v in enumerate(C['t6_rows'][r]):
        w.run('TableRightCell')
        if j in (0, 4):
            w.char(pt=10)
        cell_text(v)
for a in [(3, 0), (1, 0)]:
    assert h.SetPos(t6[a], 0, 0)
    w.run('TableCellBlock', 'TableCellBlockExtend', 'TableLowerCell', 'TableMergeCell', 'Cancel')
assert h.SetPos(t6[(0, 0)], 0, 0)
w.run('MoveParentList')
w.run('MoveParaEnd')
w.para()
line(C['t6_note'], 'note')

# Ⅱ 검토조건(「• 현재 수리검토 상」 앞)
assert w.find('현재 수리검토 상', from_top=True)
w.run('Cancel')
w.run('MoveParaBegin')
for s in C['cond']:
    line(s, 'bullet', keep=0)
    w.para()
set_para(left=BASE['left'], ind=BASE['ind'], ls=BASE['ls'], align=BASE['align'], prev=BASE['prev'], nxt=BASE['nxt'], keep=0)

# 맨 위 요약 박스: 첫 문단 안 제목 표(24) · Ⅰ 제목 표(32) 사이(글자처럼 취급)
assert w.find('검 토 배 경', from_top=True)
w.run('Cancel')
w.run('MoveParentList')
p_one = h.GetPos()
print('Ⅰ 제목 표 자리', p_one)
assert p_one[0] == 0 and p_one[1] == 0, p_one
h.SetPos(0, 0, 32)
assert w.table(1, 1, [169], 20, margin_mm=3.0, vmargin_mm=2.0)
set_para(left=0, ind=0, ls=160, align=0, prev=0, nxt=0)
for i, s in enumerate(C['box']):
    if i:
        w.para()
    rich(s, 12)
cell_style((1, 6), (1, 6), (1, 6), (1, 6), 0, color=h.RGBColor(*NAVY))
w.run('MoveParentList')


def put_fig(caption, path, wmm, hmm, cell_h=None):
    assert w.find(caption, from_top=True), caption
    w.run('Cancel')
    w.run('TableUpperCell')
    w.run('MoveListBegin')
    set_para(left=0, ind=0, ls=100, align=3, prev=0, nxt=0)
    w.picture(path, 1, wmm, hmm)
    if cell_h:
        w.run('TableCellBlock')
        ps = w.p.HShapeObject
        w.a.GetDefault('TablePropertyDialog', ps.HSet)
        ps.HSet.SetItem('ShapeType', 3)
        ps.HSet.SetItem('ShapeCellSize', 1)
        ps.ShapeTableCell.Height = w.mm(cell_h)
        print(caption, '칸 높이 바꿈', w.a.Execute('TablePropertyDialog', ps.HSet))
        w.run('Cancel')


MAP_W = 140
put_fig('수리해석 검토 구간', SC + r'\out\fig_map.png', MAP_W, MAP_W * 17.5 / 16.5, cell_h=MAP_W * 17.5 / 16.5 + 6)
put_fig('검토관로 모식도', SC + r'\out\fig_schem.png', 163, 163 * 7.4 / 17.0)
if w.find('차단 할 경우', from_top=True):
    w.run('Delete')
    w.text('차단할 경우')

if 'sum_table' in C:   # 장마다 쪽 번호를 1로 되돌리는 «새 번호로 시작»(nwno) 중 첫 번째만 남김 → 1~끝 이어짐
    _c, _nw = h.HeadCtrl, []
    while _c:
        if _c.CtrlID == 'nwno':
            _nw.append(_c)
        _c = _c.Next
    for _c in _nw[1:]:
        h.DeleteCtrl(_c)
    print('새 번호 개체 지움', len(_nw[1:]), '/', len(_nw))
if 'sum_table' in C:   # 문서 맨 끝 빈 문단(빈 쪽 원인) 지우기
    for _ in range(3):
        w.run('MoveDocEnd')
        a = h.GetPos()
        w.run('MoveParaBegin')
        if h.GetPos() != a or not h.Run('DeleteBack'):
            break
        print('끝 빈 문단 지움', a)
print('쪽 수', h.PageCount)
w.run('MoveDocBegin')
h.SaveAs(DEST, 'HWP', '')
w.page_images(PAGES)
h.Clear(1)
h.Quit()
