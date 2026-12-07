"""초안 첫 문단 개체 위치 · 그림 틀 칸 높이 재기."""
import sys
from hwpkit import Hwp
sys.stdout.reconfigure(encoding='utf-8')
from workdir import SC
w = Hwp()
h = w.h
h.Open(SC + r'\hwp\draft.hwp', 'HWP', 'forceopen:true')
c = h.HeadCtrl
i = 0
while c:
    try:
        ap = c.GetAnchorPos(0)
        pos = (ap.Item('List'), ap.Item('Para'), ap.Item('Pos'))
    except Exception as e:
        pos = str(e)
    extra = ''
    if c.CtrlID == 'tbl':
        try:
            pr = c.Properties
            extra = 'TreatAsChar=%s Height=%s' % (pr.Item('TreatAsChar'), pr.Item('Height'))
        except Exception as e:
            extra = str(e)
    print(i, c.CtrlID, pos, extra)
    i += 1
    c = c.Next
# 첫 문단 글자 훑기
h.SetPos(0, 0, 0)
w.run('MoveParaEnd')
print('첫 문단 끝', h.GetPos())
# 그림 틀 칸 높이(수리해석 검토 구간 위 칸)
for cap in ('수리해석 검토 구간', '검토관로 모식도'):
    assert w.find(cap, from_top=True)
    w.run('Cancel')
    w.run('TableUpperCell')
    w.run('TableCellBlock')
    ps = w.p.HShapeObject
    w.a.GetDefault('TablePropertyDialog', ps.HSet)
    try:
        print(cap, '칸 높이', ps.HSet.Item('Cell').Item('Height'), '높이고정?', ps.HSet.Item('Cell').Item('Protected'))
    except Exception as e:
        print(cap, '칸 속성 읽기 실패', e)
    w.run('Cancel')
h.Clear(1)
h.Quit()
