"""검토관로 모식도 (팔당1(취) 저수지 4개소 → 복선 4열 → 합류 → 계통별 유입점)."""
import json
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, Rectangle
plt.rcParams['font.family'] = 'Malgun Gothic'
plt.rcParams['axes.unicode_minus'] = False
from workdir import SC
R = json.load(open(SC + r'\out\results.json', encoding='utf-8'))
q = {l['id']: l['vals']['base']['q'] for l in R['lines']}
from inpnet import parse
_links = parse(SC + '/run/base.inp')[1]
PATHS = json.load(open(SC + r'\out\paths.json', encoding='utf-8'))
LEN = {ids[0]: sum(float(_links[i]['length']) for i in ids) / 1000 for ids in PATHS.values()}  # 경로 관로 길이 합(km)

fig = plt.figure(figsize=(17.0 / 2.54, 7.4 / 2.54), dpi=300)
ax = fig.add_axes([0, 0, 1, 1])
ax.set_xlim(0, 170); ax.set_ylim(0, 74); ax.axis('off')
K = '#1F1F1F'; RED = '#E00000'; BLU = '#1F5FBF'


def box(x, y, w, h, txt, fc='white', ec=K, fs=6.2, bold=False, color='k'):
    ax.add_patch(FancyBboxPatch((x, y), w, h, boxstyle='round,pad=0.3,rounding_size=1.2', fc=fc, ec=ec, lw=0.8))
    ax.text(x + w / 2, y + h / 2, txt, ha='center', va='center', fontsize=fs, fontweight='bold' if bold else 'normal', color=color)


def line(xs, ys, c=K, lw=1.6, ls='-'):
    ax.plot(xs, ys, color=c, lw=lw, ls=ls, solid_capstyle='butt')


def label(x, y, t, fs=5.4, c=K, ha='center', va='center', bold=False):
    ax.text(x, y, t, fontsize=fs, color=c, ha=ha, va=va, fontweight='bold' if bold else 'normal')

# 팔당1(취)
box(2, 25, 21, 24, '팔당취수장\n\n1-a-001 · 1-a-002\n(1단계)\n2-a-001 · 2-a-002\n(2단계)', fc='#DDEBF7', fs=5.6, bold=False)
label(12.5, 21.5, f"공급 {q['s1s-2913']:,.0f}㎥/일", fs=5.2)
# 공통관
line([23, 38], [37, 37], c=K, lw=2.6)
label(30.5, 40, 'D3500 공통관\n(s1s-2913)', fs=5.0)
ax.plot(38, 37, 'o', color=K, ms=3.5)
label(33.5, 32.5, '분기점\ns1s-3439', fs=4.8)
# 1단계 머리, 2단계 머리
line([38, 38, 46], [37, 55, 55], lw=1.8)
line([38, 38, 46], [37, 19, 19], lw=1.8)
label(42, 58, '연결관 D2200\n(s1s-2740)', fs=4.8)
label(42, 15.5, '연결관 D3000\n(s2s-3691)', fs=4.8)
# 복선 4열 (검토 구간)
ax.add_patch(Rectangle((50, 6), 44, 62, fill=False, ec=RED, lw=0.9, ls='--'))
label(72, 70.8, '검토 구간 (분기점 ~ 합류점)', fs=5.6, c=RED, bold=True)
PUR = '#7030A0'


def cross(x, y, c='k'):
    ax.plot([x - 1.4, x + 1.4], [y - 1.6, y + 1.6], color=c, lw=1.3)
    ax.plot([x - 1.4, x + 1.4], [y + 1.6, y - 1.6], color=c, lw=1.3)


for (y, lab, lid, d, ln, no) in [(61, '1단계 1열', 's1s-2062', 'D2200', LEN['s1s-2062'], '③'), (49, '1단계 2열', 's1s-2875', 'D2200', LEN['s1s-2875'], '④'),
                                  (25, '2단계 1열', 's2s-2055', 'D2400', LEN['s2s-2055'], '①'), (13, '2단계 2열', 's2s-2056', 'D2400', LEN['s2s-2056'], '②')]:
    hub = 55 if y > 37 else 19
    line([46, 50, 50], [hub, hub, y], lw=1.4)
    line([50, 94], [y, y], c=RED, lw=2.4)
    line([94, 94, 98], [y, hub, hub], lw=1.4)
    cross(57, y)
    label(57, y - 3.4, no, fs=5.2, bold=True)
    label(76, y + 2.6, f'{lab}  {lid}  {d}, L=약 {ln:.2f}km', fs=5.0)
    label(76, y - 2.4, f'현재 {q[lid]:,.0f}㎥/일', fs=4.7, c='#404040')
ax.plot(46, 55, 'o', color=K, ms=2.6); ax.plot(46, 19, 'o', color=K, ms=2.6)
label(46, 51.5, 's1s-2562', fs=4.4); label(46, 22.5, 's2s-2550', fs=4.4)
# 단계별 합류 → 합류점
line([98, 103, 103], [55, 55, 37], lw=1.8)
line([98, 103, 103], [19, 19, 37], lw=1.8)
label(99, 58, 's1s-2271\nD3000', fs=4.4)
label(99, 15.5, 's2s-2269\nD3000', fs=4.4)
ax.plot(103, 37, 'o', color=K, ms=3.5)
label(108, 33.5, '합류점\ns2s-2273', fs=4.8)
line([103, 116], [37, 37], lw=2.6)
label(110, 40, 'D3500', fs=4.8)
# 하류 계통
line([116, 116, 124], [37, 58, 58], c=BLU, lw=1.6)
line([116, 116, 124], [37, 16, 16], c=BLU, lw=1.6)
label(114.5, 50, '1단계\n인천계통\n· 한강하류1차', fs=4.6, c=BLU, ha='right')
label(114.5, 24, '2단계\n수원계통', fs=4.6, c=BLU, ha='right')
up = [('일산정수장 유입', 70), ('고양정수장 유입', 63), ('파주정수장 유입*', 56), ('고촌 · 부평정수장', 49)]
dn = [('광암정수장', 30), ('과천가압장 유입', 23), ('반월정 2단계 유입', 16), ('(과천가압장 하류)', 9)]
for t, y in up:
    line([124, 128], [58, y], c=BLU, lw=0.8)
    box(128, y - 2.6, 38, 5.2, t, fc='#FFF2CC', fs=5.2)
for t, y in dn[:3]:
    line([124, 128], [16, y], c=BLU, lw=0.8)
    box(128, y - 2.6, 38, 5.2, t, fc='#FFF2CC', fs=5.2)
label(168, 3.5, '* 파주정수장은 일산가압장에서 자양(취) 원수와 혼합(팔당 원수 32%)', fs=4.4, c='#404040', ha='right')
# 동시 사고 차단 위치(연결관)
cross(38, 47, PUR); label(35.8, 47, '동시\n사고 ②', fs=4.5, c=PUR, ha='right', bold=True)
cross(38, 27, PUR); label(35.8, 27, '동시\n사고 ①', fs=4.5, c=PUR, ha='right', bold=True)
cross(6, 6.2); label(8.4, 6.2, ': 1열 단수 ①~④ 차단 위치', fs=4.8, ha='left')
cross(6, 2.2, PUR); label(8.4, 2.2, ': 동시 사고 ①·② 차단 위치(연결관)', fs=4.8, ha='left', c=PUR)
fig.savefig(SC + r'\out\fig_schem.png', dpi=300)
print('저장 fig_schem.png')


