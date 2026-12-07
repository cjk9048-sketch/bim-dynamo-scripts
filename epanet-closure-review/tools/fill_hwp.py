r"""초안 사본(hwp\draft.hwp)을 채워 새 파일로 저장. 인자: 출력 경로, 쪽 그림 폴더.
순서: Ⅲ 2)② → 2)① → 3) 종합(문서 끝) → Ⅲ 1)④~① → Ⅱ 표 6 → Ⅱ 검토조건 → 그림 2개 → 띄어쓰기."""
import sys, json, os
from hwpkit import Hwp

from workdir import SC
DEST, PAGES = sys.argv[1], sys.argv[2]
C = json.load(open(SC + r'\out\content.json', encoding='utf-8'))
H1 = '1) 1단계, 2단계 복선화 관로의 1열씩'
H2 = '2) 1단계, 2단계 복선화 관로 동시'
MM2 = 2 * 283.465  # 문단 여백 단위(눈금 1mm)
BLACK = (0, 0, 0)
FACE = '맑은 고딕'

w = Hwp()
h = w.h
h.Open(SC + r'\hwp\draft.hwp', 'HWP', 'forceopen:true')


def get_para():
    ps = w.p.HParaShape
    w.a.GetDefault('ParagraphShape', ps.HSet)
    return dict(left=ps.LeftMargin, ind=ps.Indentation, ls=ps.LineSpacing, align=ps.AlignType,
                prev=ps.PrevSpacing, nxt=ps.NextSpacing)


def ev(x):
    """문단 여백 값은 짝수로(이 문서에서 홀수 값은 다른 단위로 읽혀 크게 밀림 - 실측)."""
    return int(round(x / 2.0)) * 2


def set_para(left=None, ind=None, ls=None, align=None, prev=None, nxt=None, keep=None):
    ps = w.p.HParaShape
    w.a.GetDefault('ParagraphShape', ps.HSet)
    if keep is not None:
        ps.KeepWithNext = keep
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
    w.a.Execute('ParagraphShape', ps.HSet)


def cell_text(t):
    for i, s in enumerate(t.split('\n')):
        if i:
            w.para()
        if s:
            w.text(s)


# 초안 표 6 서식(실측): 머리줄 배경 (242,242,242), 바깥 좌우 줄 없음, 안쪽 실선(종류 1 · 굵기 1),
# 머리줄 아래 · 본문 첫 줄 위 이중선(종류 8 · 굵기 9), 본문 배경 없음, 칸 줄간격 130%
THIN, NONE, DOUBLE = (1, 1), (0, 1), (8, 9)
HDR_FILL = 15921906  # 0xF2F2F2


def cell_style(left, right, top, bottom, fill):
    w.run('TableCellBlock')
    ps = w.p.HCellBorderFill
    w.a.GetDefault('CellBorderFill', ps.HSet)
    for side, (t, wd) in (('Left', left), ('Right', right), ('Top', top), ('Bottom', bottom)):
        setattr(ps, 'BorderType' + side, t)
        setattr(ps, 'BorderWidth' + side, wd)
        for nm in ('BorderColor' + side, 'BorderCorlor' + side):
            try:
                setattr(ps, nm, 0)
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
    assert w.table(nr, nc, spec['widths'], 6.5)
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
    # 칸마다 테두리 · 배경(합치기 전에, 합쳐질 영역 기준으로)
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
    for r, c, rs, cs in spec['merges']:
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


# 기준 문단 여백(초안 「•」 문단)
assert w.find('현재 수리검토 상', from_top=True)
w.run('Cancel')
BASE = get_para()
L1 = BASE['left']                      # 「•」 · ① · 1) 문단 왼쪽
L2 = L1 + 4 * MM2                      # 「-」 문단
HANG2 = 2.8 * MM2                      # 「- 」 내어쓰기
HANG3 = 3.6 * MM2                      # 「※ 」 내어쓰기
print('기준 문단', BASE)

# 표 종류 확인(글자처럼 취급)
c = h.HeadCtrl
tb = []
while c:
    if c.CtrlID == 'tbl':
        try:
            tb.append(c.Properties.Item('TreatAsChar'))
        except Exception as e:
            tb.append(str(e))
    c = c.Next
print('초안 표 글자처럼 취급:', tb)


def body_line(text, level, pt=None, bold=False, keep=0):
    if level == 1:
        set_para(left=L1, ind=0, ls=180, align=0, prev=0, nxt=0, keep=keep)
        w.char(pt=pt or 12, bold=bold, color=BLACK, face=FACE)
    elif level == 2:
        set_para(left=L2 + HANG2, ind=-HANG2, ls=160, align=0, prev=0, nxt=0)
        w.char(pt=pt or 11, bold=bold, color=BLACK, face=FACE)
    else:  # 표 밑 주석(「※ 」 내어쓰기)
        set_para(left=HANG3, ind=-HANG3, ls=150, align=0, prev=0, nxt=0)
        w.char(pt=pt or 10, bold=bold, color=BLACK, face=FACE)
    w.text(text)


def table_para():
    set_para(left=0, ind=0, ls=100, align=3, prev=0, nxt=0)


def fill_case(head, num, k):
    assert w.find(head, from_top=True), head
    assert w.find(num), (head, num)
    w.run('Cancel')
    w.run('MoveParaEnd')
    w.char(pt=12, bold=True, color=BLACK, face=FACE)
    w.text(' ' + C['titles'][k])
    for b in C['bullets'][k]:
        w.para()
        body_line('- ' + b, 2)
    w.para()
    table_para()
    make_table(C['tables'][k], pt=10)


# Ⅲ 2) 동시 사고 ②, ①
fill_case(H2, '②', C['cases2'][1])
fill_case(H2, '①', C['cases2'][0])

# 3) 검토결과 종합(문서 끝)
w.run('MoveDocEnd')
w.para()
body_line('', 1)
w.para()
body_line('3) 검토결과 종합', 1, bold=True, keep=1)
w.para()
table_para()
make_table(C['summary_table'], pt=9)
w.para()
body_line(C['summary_note'], 3, pt=9)
w.para()
body_line('', 1)
for s in C['summary_lines']:
    w.para()
    if s.startswith('※'):
        body_line(s, 1, pt=10)
    else:
        body_line(s, 1)

# Ⅲ 1) 1열씩 단수 ④~①
for k in reversed(C['cases1']):
    fill_case(H1, C['no'][k], k)
    if k == C['cases1'][-1]:
        # ④ 표 뒤 ~ 「2)」 사이 빈 문단 지우기(빈 쪽 방지)
        n_del = 0
        while True:
            w.run('MoveRight')
            a = h.GetPos()
            w.run('MoveParaEnd')
            b = h.GetPos()
            if a[1] == b[1] and b[2] == 0:
                w.run('MoveLeft')
                w.run('Delete')
                n_del += 1
            else:
                break
        print('④ 뒤 빈 문단 지움:', n_del)

# Ⅱ 표 6(현재 유입점 현황)
assert w.find('구 분', from_top=True)
w.run('Cancel')
t6 = {(0, 0): h.GetPos()[0]}
for i, t in enumerate(C['t6_head']):
    w.run('TableRightCell')
    w.char(bold=True)
    cell_text(t)
for r in range(5):
    w.run('TableRightCell')
    t6[(r + 1, 0)] = h.GetPos()[0]
    if r in (2, 4):
        cell_text(C['t6_stage'][r])
    w.run('TableRightCell')  # 유입점 이름(초안 그대로)
    for j, v in enumerate(C['t6_rows'][r]):
        w.run('TableRightCell')
        if j in (0, 4):
            w.char(pt=10)
        cell_text(v)
for a in [(3, 0), (1, 0)]:  # 아래부터 합쳐야 칸 번호가 안 밀림(실측)
    assert h.SetPos(t6[a], 0, 0)
    w.run('TableCellBlock', 'TableCellBlockExtend', 'TableLowerCell', 'TableMergeCell', 'Cancel')
assert h.SetPos(t6[(0, 0)], 0, 0)
w.run('MoveParentList')
w.run('MoveParaEnd')
for s in C['t6_notes']:
    w.para()
    body_line(s, 3)

# Ⅱ 검토조건(「• 현재 수리검토 상」 앞에 넣기)
assert w.find('현재 수리검토 상', from_top=True)
w.run('Cancel')
w.run('MoveParaBegin')
for s in C['cond_lines']:
    if s.startswith('•'):
        body_line(s, 1, keep=1 if s == '• 검토 경우' else 0)
    else:
        body_line(s, 2)
    w.para()
w.para()
w.run('MoveLeft')
table_para()
make_table(C['cond_table'], pt=10)
w.run('MoveRight')
w.para()
set_para(left=BASE['left'], ind=BASE['ind'], ls=BASE['ls'], align=BASE['align'], prev=BASE['prev'], nxt=BASE['nxt'])


# 그림 2개
def put_fig(caption, path, wmm, hmm):
    assert w.find(caption, from_top=True), caption
    w.run('Cancel')
    w.run('TableUpperCell')
    w.run('MoveListEnd')
    print(caption, '그림 칸 끝 위치', h.GetPos())
    w.run('MoveListBegin')
    set_para(left=0, ind=0, ls=100, align=3, prev=0, nxt=0)
    w.picture(path, 1, wmm, hmm)


put_fig('수리해석 검토 구간', SC + r'\out\fig_map.png', 160, 160 * 17.5 / 16.5)
put_fig('검토관로 모식도', SC + r'\out\fig_schem.png', 163, 163 * 7.4 / 17.0)

# 띄어쓰기 바로잡기
if w.find('차단 할 경우', from_top=True):
    w.run('Delete')
    w.text('차단할 경우')

print('쪽 수', h.PageCount, '임시값' if C['placeholder'] else '실제값')
h.SaveAs(DEST, 'HWP', '')
w.page_images(PAGES)
h.Clear(1)
h.Quit()
