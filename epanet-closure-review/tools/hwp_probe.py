import sys
from hwpkit import Hwp
from workdir import SC
w = Hwp()
h = w.h
h.Open(SC + r'\hwp\draft.hwp', 'HWP', 'forceopen:true')
U = 1 / 283.465  # HWPUNIT → mm


def probe(anchor):
    ok = w.find(anchor, from_top=True)
    w.run('Cancel')
    cs = w.p.HCharShape
    w.a.GetDefault('CharShape', cs.HSet)
    ps = w.p.HParaShape
    w.a.GetDefault('ParagraphShape', ps.HSet)
    print(f"[{anchor}] 찾음={ok} 글꼴={cs.FaceNameHangul}/{cs.FaceNameLatin} 크기={cs.Height/100:.1f}pt 굵게={cs.Bold} 색={cs.TextColor} | "
          f"왼쪽={ps.LeftMargin*U:.1f}mm 들여={ps.Indentation*U:.1f}mm 줄간격={ps.LineSpacing}({ps.LineSpacingType}) 앞={ps.PrevSpacing/100:.1f}pt 뒤={ps.NextSpacing/100:.1f}pt 정렬={ps.AlignType}")

for a in ['팔당취수장에서', '1단계, 2단계 복선화 관로의 1열씩 차단', '현재 수리검토 상', '일산정수장 유입', '구 분', '1) 1단계', '①', '2) 1단계', '수리해석 검토 구간']:
    probe(a)
# 쪽 · 구역 설정
ps = w.p.HSecDef
w.a.GetDefault('PageSetup', ps.HSet)
pd = ps.PageDef
print('용지', pd.PaperWidth * U, pd.PaperHeight * U, '여백 좌우', pd.LeftMargin * U, pd.RightMargin * U, '위아래', pd.TopMargin * U, pd.BottomMargin * U)
h.Clear(1)
h.Quit()
