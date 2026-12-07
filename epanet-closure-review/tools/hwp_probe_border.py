"""초안 표 6(유입점 현황)의 칸 테두리 · 배경 읽기."""
import sys
from hwpkit import Hwp
from workdir import SC
w = Hwp()
h = w.h
h.Open(SC + r'\hwp\draft.hwp', 'HWP', 'forceopen:true')
KEYS = []
for side in ('Left', 'Right', 'Top', 'Bottom', 'Horz', 'Vert'):
    KEYS += [f'BorderType{side}', f'BorderWidth{side}', f'BorderColor{side}']


def read_cell():
    w.run('TableCellBlock')
    ps = w.p.HCellBorderFill
    w.a.GetDefault('CellBorderFill', ps.HSet)
    out = {}
    for k in KEYS:
        try:
            out[k] = getattr(ps, k)
        except Exception:
            out[k] = '?'
    try:
        fa = ps.FillAttr
        out['fill_type'] = fa.type
        out['face'] = fa.WinBrushFaceColor
        out['hatch'] = fa.WinBrushHatchColor
        out['style'] = fa.WinBrushFaceStyle
    except Exception as e:
        out['fill'] = str(e)
    w.run('Cancel')
    return out


def short(d):
    s = []
    for side in ('Left', 'Right', 'Top', 'Bottom'):
        s.append(f"{side[0]}={d[f'BorderType{side}']}/{d[f'BorderWidth{side}']}/{d[f'BorderColor{side}']}")
    return ' '.join(s) + f" 채움={d.get('fill_type')} 색={d.get('face')}"


assert w.find('구 분', from_top=True)
w.run('Cancel')
for r in range(6):
    for c in range(7):
        d = read_cell()
        print(f'({r},{c})', short(d))
        w.run('TableRightCell')
# 표 전체 속성(바깥 테두리 등)
w.run('MoveParentList')
c = h.HeadCtrl
n = 0
while c:
    if c.CtrlID == 'tbl':
        n += 1
        if n == 6:
            pr = c.Properties
            for k in ('BorderFill', 'CellSpacing', 'OutsideMarginLeft', 'TreatAsChar', 'Width'):
                try:
                    print('표 속성', k, pr.Item(k))
                except Exception as e:
                    print('표 속성', k, '-', e)
    c = c.Next
h.Clear(1)
h.Quit()
