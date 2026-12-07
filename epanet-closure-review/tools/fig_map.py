"""수리해석 검토 구간도 (모형 좌표 EPSG:5181)."""
import sys, json
import numpy as np
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
from matplotlib.collections import LineCollection
from inpnet import parse
plt.rcParams['font.family'] = 'Malgun Gothic'
plt.rcParams['axes.unicode_minus'] = False

from workdir import SC
R = json.load(open(SC + r'\out\results.json', encoding='utf-8'))
nodes, links = parse(SC + r'\run\base.inp')
coord, vert = {}, {}
sec = None
for line in open(SC + r'\run\base.inp', encoding='cp949', errors='replace'):
    s = line.strip()
    if s.startswith('['):
        sec = s.upper(); continue
    if not s or s.startswith(';'):
        continue
    t = s.split(';')[0].split()
    if sec == '[COORDINATES]' and len(t) >= 3:
        coord[t[0]] = (float(t[1]), float(t[2]))
    elif sec == '[VERTICES]' and len(t) >= 3:
        vert.setdefault(t[0], []).append((float(t[1]), float(t[2])))


def seg(lid):
    L = links[lid]
    if L['n1'] not in coord or L['n2'] not in coord:
        return None
    return [coord[L['n1']]] + vert.get(lid, []) + [coord[L['n2']]]

zone = set(z['id'] for z in R['zone']['nodes']) | set(t['id'] for t in R['terminals'])
PATHS = json.load(open(SC + r'\out\paths.json', encoding='utf-8'))
closed_ids = set(sum(PATHS.values(), []))
allseg, zseg = [], []
for lid, L in links.items():
    s = seg(lid)
    if s is None:
        continue
    if L['n1'] in zone and L['n2'] in zone:
        zseg.append(s)
    else:
        allseg.append(s)

PTS = [('팔당취수장', '1-a-001', (6, 6)), ('일산정수장', '일산(정)유입압력', (-52, 8)), ('고양정수장', '고양(정)유입압력', (8, -12)),
       ('파주정수장', '파주공업(정)유입압력', (8, 4)), ('과천가압장', '2단계과천가압장유입압력', (8, -12)),
       ('반월정(2단계)', 's3s-2622', (8, -4)), ('고촌정수장', '한강1차고촌(정)유입압력', (-50, -12)),
       ('부평정수장', 's1s-3792', (-20, 8)), ('광암정수장', 's2s-2183', (-30, -14))]

fig = plt.figure(figsize=(16.5 / 2.54, 17.5 / 2.54), dpi=300)
ax = fig.add_axes([0.01, 0.392, 0.98, 0.598])
ax.add_collection(LineCollection(allseg, colors='#C8C8C8', linewidths=0.35))
ax.add_collection(LineCollection(zseg, colors='#1F5FBF', linewidths=0.9))
for lab, nid, off in PTS:
    x, y = coord[nid]
    ax.plot(x, y, marker='s' if nid == '1-a-001' else 'o', ms=5 if nid == '1-a-001' else 4, color='#C00000' if nid == '1-a-001' else '#FFB000',
            mec='k', mew=0.5, zorder=5)
    ax.annotate(lab, (x, y), xytext=off, textcoords='offset points', fontsize=6.5, fontweight='bold',
                bbox=dict(boxstyle='round,pad=0.15', fc='white', ec='none', alpha=0.8))
# 검토 구간 박스
xs = [coord[links[l][k]][0] for l in closed_ids for k in ('n1', 'n2') if links[l][k] in coord]
ys = [coord[links[l][k]][1] for l in closed_ids for k in ('n1', 'n2') if links[l][k] in coord]
bx0, bx1, by0, by1 = min(xs) - 600, max(xs) + 600, min(ys) - 600, max(ys) + 600
ax.add_patch(plt.Rectangle((bx0, by0), bx1 - bx0, by1 - by0, fill=False, ec='#C00000', lw=1.0))
ax.annotate('검토 구간', ((bx0 + bx1) / 2, by1), xytext=(0, 9), textcoords='offset points', ha='center', fontsize=7, color='#C00000', fontweight='bold')
allx = [p[0] for s in zseg for p in s]
ally = [p[1] for s in zseg for p in s]
ax.set_xlim(min(allx) - 9000, max(allx) + 3500)
ax.set_ylim(min(ally) - 2500, max(ally) + 2500)
ax.set_aspect('equal')
ax.set_xticks([]); ax.set_yticks([])
for sp in ax.spines.values():
    sp.set_color('#808080'); sp.set_linewidth(0.6)
ax.plot([], [], color='#1F5FBF', lw=1.2, label='팔당취수장 공급구역 관로')
ax.plot([], [], color='#C8C8C8', lw=1.2, label='수도권 광역 관망(기타)')
ax.plot([], [], color='#E00000', lw=2.0, label='검토 관로(1·2단계 복선)')
ax.legend(loc='lower left', fontsize=6.5, frameon=True, framealpha=0.9)

# 확대도 — 검토 구간 수리해석 결과(현재)
from epaout import Out
from matplotlib.lines import Line2D
_o = Out(SC + r'\run\base.out')
LV = {l['id']: l['vals']['base'] for l in R['lines']}
BR, MG = 's1s-3439', 's2s-2273'          # 분기점 · 합류점
ax2 = fig.add_axes([0.01, 0.01, 0.98, 0.355])
near = []
for lid, L in links.items():
    s = seg(lid)
    if s is None:
        continue
    if any(bx0 - 1500 <= p[0] <= bx1 + 1500 and by0 - 1500 <= p[1] <= by1 + 1500 for p in s):
        near.append((lid, s))
CONN = {'s1s-2740': ('1단계 연결관', 150, '동시 ②'), 's2s-3691': ('2단계 연결관', -150, '동시 ①')}
SKIP = closed_ids | set(CONN)
ax2.add_collection(LineCollection([s for l, s in near if l not in SKIP], colors='#8FB0DD', linewidths=0.7, zorder=1))
COL = {'1단계 1열': '#E00000', '1단계 2열': '#F08080', '2단계 1열': '#7030A0', '2단계 2열': '#C080E0'}
OFF = {'1단계 1열': 225, '1단계 2열': 75, '2단계 1열': -75, '2단계 2열': -225}
LBL = {'1단계 1열': (0.22, 34), '1단계 2열': (0.70, 34), '2단계 1열': (0.22, -34), '2단계 2열': (0.70, -34)}
CNO = {'s2s-2055': '①', 's2s-2056': '②', 's1s-2062': '③', 's1s-2875': '④'}
mgx, mgy = coord[MG]


def d2(p, q):
    return (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2


def km(ids):
    return sum(float(links[i]['length']) for i in ids) / 1000


def dmm(i):
    return f"D{float(links[i]['diam']):,.0f}"


conn_end = {}
for cid, (clab, coff, cno) in CONN.items():
    s = seg(cid)
    far = s[0] if d2(s[0], coord[BR]) > d2(s[-1], coord[BR]) else s[-1]
    print(cid, '연결관 길이 %.0fm' % float(links[cid]['length']))
    end = (far[0], far[1] + coff)
    conn_end[clab[:3]] = end
    ax2.plot([coord[BR][0], end[0]], [coord[BR][1], end[1]], color='#404040', lw=2.6, solid_capstyle='round', zorder=3)
    mx, my = (coord[BR][0] + end[0]) / 2, (coord[BR][1] + end[1]) / 2
    ax2.plot(mx, my, marker='x', ms=6, mew=1.6, color='#7030A0', zorder=8)
    v = LV[cid]
    ax2.annotate(f'{clab} {cid} {dmm(cid)}\nQ={v["q"]:,.0f}㎥/일 · V={v["v"]:.2f}m/s\n× {cno}',
                 (mx, my), xytext=(12, 46) if coff > 0 else (12, -50), textcoords='offset points', fontsize=6.0,
                 ha='left', va='center', color='#202020',
                 bbox=dict(boxstyle='round,pad=0.25', fc='white', ec='#404040', lw=0.6),
                 arrowprops=dict(arrowstyle='-', color='#404040', lw=0.5), zorder=9)
for lab, ids in PATHS.items():
    off, col = OFF[lab], COL[lab]
    ss = [[(x, y + off) for x, y in seg(l)] for l in ids if seg(l)]
    pts = [p for s in ss for p in s]
    st = conn_end[lab[:3]]
    p_in = min(pts, key=lambda p: d2(p, st))
    p_out = min(pts, key=lambda p: d2(p, (mgx, mgy)))
    ss += [[st, p_in], [(mgx, mgy), p_out]]
    ax2.add_collection(LineCollection(ss, colors=col, linewidths=2.2, zorder=4))
    # 모델 절점(관로 끝점)
    for l in ids:
        for k in ('n1', 'n2'):
            n = links[l][k]
            if n in coord and n not in (BR, MG):
                ax2.plot(coord[n][0], coord[n][1] + off, 'o', ms=2.4, mfc='white', mec=col, mew=0.7, zorder=6)
    # 흐름 방향(합류점 쪽으로)
    for l in (ids[len(ids) // 3], ids[(2 * len(ids)) // 3]):
        s = [(x, y + off) for x, y in seg(l)]
        a, b = max(((s[i], s[i + 1]) for i in range(len(s) - 1)), key=lambda t: d2(*t))
        if d2(a, (mgx, mgy)) < d2(b, (mgx, mgy)):
            a, b = b, a
        m = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2)
        e = (m[0] + (b[0] - a[0]) * 0.02, m[1] + (b[1] - a[1]) * 0.02)
        ax2.annotate('', xy=e, xytext=m, arrowprops=dict(arrowstyle='-|>,head_length=0.6,head_width=0.3', color=col, lw=0, mutation_scale=9), zorder=7)
    # 1열 단수 차단 위치
    s0 = [(x, y + off) for x, y in seg(ids[0])]
    c0 = s0[len(s0) // 2] if len(s0) > 2 else ((s0[0][0] + s0[-1][0]) / 2, (s0[0][1] + s0[-1][1]) / 2)
    ax2.plot(*c0, marker='x', ms=5.5, mew=1.5, color='k', zorder=8)
    ax2.annotate(CNO[ids[0]], c0, xytext=(-5, 0), textcoords='offset points', fontsize=6.6, ha='right', va='center', fontweight='bold', zorder=8)
    # 관로 결과 꼬리표
    f, dy = LBL[lab]
    xs_ = [p[0] for p in pts]
    tx = min(xs_) + f * (max(xs_) - min(xs_))
    anc = min(pts, key=lambda p: abs(p[0] - tx))
    v = LV[ids[0]]
    ax2.annotate(f'{lab} {ids[0]} {dmm(ids[0])} L={km(ids):.2f}km\nQ={v["q"]:,.0f}㎥/일 · V={v["v"]:.2f}m/s',
                 anc, xytext=(0, dy), textcoords='offset points', fontsize=6.0, ha='center', va='center',
                 bbox=dict(boxstyle='round,pad=0.25', fc='white', ec=col, lw=0.9),
                 arrowprops=dict(arrowstyle='-', color=col, lw=0.6), zorder=9)
# 분기점 · 합류점 · 공통관
for nid, lab, xy in ((BR, '분기점', (48, -24)), (MG, '합류점', (-40, 26))):
    x, y = coord[nid]
    H, Pm = float(_o.head(nid).min()), float(_o.pressure(nid).min())
    ax2.plot(x, y, 'o', ms=5, mfc='k', mec='k', zorder=10)
    ax2.annotate(f'{lab} {nid}\nH={H:.2f}m · P={Pm:.2f}m', (x, y), xytext=xy, textcoords='offset points', fontsize=6.0,
                 ha='center', va='center', bbox=dict(boxstyle='square,pad=0.25', fc='#FFF8DC', ec='k', lw=0.6),
                 arrowprops=dict(arrowstyle='-', color='k', lw=0.5), zorder=11)
cs = seg('s1s-2913')
cm = min(cs, key=lambda p: abs(p[0] - (coord[BR][0] + 500)))
v = LV['s1s-2913']
ax2.plot([p[0] for p in cs], [p[1] for p in cs], color='#1F5FBF', lw=2.4, zorder=3)
ax2.annotate(f'공통관 s1s-2913 {dmm("s1s-2913")}\nQ={v["q"]:,.0f}㎥/일 · V={v["v"]:.2f}m/s', cm, xytext=(30, 20),
             textcoords='offset points', fontsize=6.0, ha='center', va='center',
             bbox=dict(boxstyle='round,pad=0.25', fc='white', ec='#1F5FBF', lw=0.8),
             arrowprops=dict(arrowstyle='-', color='#1F5FBF', lw=0.5), zorder=9)
ax2.text(0.005, 0.97, f'검토구간 손실수두 ΔH = {R["section_loss"]["base"]:.2f}m', transform=ax2.transAxes, ha='left', va='top',
         fontsize=6.6, fontweight='bold', bbox=dict(boxstyle='square,pad=0.3', fc='white', ec='#C00000', lw=0.7), zorder=12)
_bx, _by = coord[BR]
_mx = coord[MG][0]
_cy = (min(p[1] for l in closed_ids for p in seg(l)) + max(p[1] for l in closed_ids for p in seg(l))) / 2
_x0, _x1 = min(_mx, _bx) - 900, max(_mx, _bx) + 1500
_bb = ax2.get_position()
_ratio = (_bb.height * fig.get_figheight()) / (_bb.width * fig.get_figwidth())
ax2.set_xlim(_x0, _x1)
ax2.set_ylim(_cy - (_x1 - _x0) * _ratio / 2, _cy + (_x1 - _x0) * _ratio / 2)
ax2.set_aspect('equal', adjustable='box')
ax2.set_xticks([]); ax2.set_yticks([])
for sp in ax2.spines.values():
    sp.set_color('#C00000'); sp.set_linewidth(0.8)
hd = [Line2D([], [], color=COL[k], lw=2.2, label=k) for k in COL]
hd += [Line2D([], [], color='#404040', lw=2.6, label='연결관'),
       Line2D([], [], ls='', marker='o', ms=3, mfc='white', mec='k', label='모델 절점'),
       Line2D([], [], ls='', marker='x', ms=5, mew=1.4, color='k', label='1열 단수 차단(①~④)'),
       Line2D([], [], ls='', marker='x', ms=5, mew=1.4, color='#7030A0', label='동시 사고 차단(①②)')]
ax2.legend(handles=hd, loc='lower left', fontsize=5.6, ncol=4, frameon=True, framealpha=0.95, columnspacing=1.0, handlelength=1.8)
ax2.set_title('검토 구간 수리해석 결과(현재, EPANET 2.2) — 유량 · 유속 일평균, 수두(H) · 수압(P) 24시간 최저 · 병행 관로는 간격을 넓혀 표시',
              fontsize=6, pad=2)
fig.savefig(SC + r'\out\fig_map.png', dpi=300)
print('저장 fig_map.png')

