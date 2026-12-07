import sys
from hwpkit import Hwp
from workdir import SC
w = Hwp()
h = w.h
h.Open(SC + r'\hwp\test_fill.hwp', 'HWP', 'forceopen:true')
for a in ['• 수리해석 조건', '- 해석모델', '- 공 급 원', '현재 수리검토 상', '2단계 1열(s2s-2055, D2,400mm) 차단 시', '- 2단계 2열(s2s-2056) 유량', '• 1열 단수(']:
    ok = w.find(a, from_top=True)
    w.run('Cancel')
    ps = w.p.HParaShape
    w.a.GetDefault('ParagraphShape', ps.HSet)
    items = {}
    for k in ['LeftMargin', 'RightMargin', 'Indentation', 'AlignType', 'LineSpacing', 'TabDef', 'HeadingType', 'Level', 'Condense',
              'SnapToGrid', 'FontLineHeight', 'BreakLatinWord', 'BreakNonLatinWord', 'WidowOrphan', 'KeepWithNext']:
        try:
            v = getattr(ps, k)
            items[k] = v if isinstance(v, (int, float, str)) else type(v).__name__
        except Exception as e:
            items[k] = '-'
    print(a, ok, items)
h.Clear(1)
h.Quit()
