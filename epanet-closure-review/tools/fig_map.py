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
ax = fig.add_axes([0.01, 0.30, 0.98, 0.69])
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

# 확대도
ax2 = fig.add_axes([0.01, 0.01, 0.98, 0.27])
near = []
for lid, L in links.items():
    s = seg(lid)
    if s is None:
        continue
    if any(bx0 - 800 <= p[0] <= bx1 + 800 and by0 - 800 <= p[1] <= by1 + 800 for p in s):
        near.append((lid, s))
ax2.add_collection(LineCollection([s for l, s in near if l not in closed_ids], colors='#1F5FBF', linewidths=0.8))
COL = {'1단계 1열': '#E00000', '1단계 2열': '#F08080', '2단계 1열': '#7030A0', '2단계 2열': '#C080E0'}
OFF = {'1단계 1열': 165, '1단계 2열': 55, '2단계 1열': -55, '2단계 2열': -165}
for lab, ids in PATHS.items():
    ss = [[(x, y + OFF[lab]) for x, y in seg(l)] for l in ids if seg(l)]
    # 분기점 · 합류점과 잇기
    pts = [p for s in ss for p in s]
    for key in ('s1s-3439', 's2s-2273'):
        cx, cy = coord[key]
        near_p = min(pts, key=lambda p: (p[0] - cx) ** 2 + (p[1] - cy) ** 2)
        ss.append([coord[key], near_p])
    ax2.add_collection(LineCollection(ss, colors=COL[lab], linewidths=2.2))
    ax2.plot([], [], color=COL[lab], lw=2.2, label=f'{lab} ({ids[0]})')
for lab, nid, off in [('분기점(s1s-3439)', 's1s-3439', (18, 14)), ('합류점(s2s-2273)', 's2s-2273', (-6, -22)),
                      ('팔당취수장 저수지 4개소', '1-a-001', (6, 6))]:
    x, y = coord[nid]
    ax2.plot(x, y, 'o', ms=4, color='k', zorder=6)
    ax2.annotate(lab, (x, y), xytext=off, textcoords='offset points', fontsize=6.5, ha='center' if '점' in lab else 'left')
ax2.set_xlim(bx0 - 500, bx1 + 500)
ax2.set_ylim(by0 - 300, by1 + 300)
ax2.set_aspect('equal', adjustable='datalim')
ax2.set_xticks([]); ax2.set_yticks([])
for sp in ax2.spines.values():
    sp.set_color('#C00000'); sp.set_linewidth(0.8)
ax2.legend(loc='lower left', fontsize=6, ncol=2, frameon=True, framealpha=0.9)
ax2.set_title('검토 구간 확대 (분기점 ~ 합류점, 1단계 D2200×2열 L=약 2.76km · 2단계 D2400×2열 L=약 2.81km, 병행 관로는 구분을 위해 간격을 넓혀 표시)', fontsize=6.5, pad=2)
fig.savefig(SC + r'\out\fig_map.png', dpi=300)
print('저장 fig_map.png')

