"""현재 vs 차단 경우 비교: 유입점 5곳 · 최종 절점 43곳 · 관로 · 저수지 · 경고."""
import sys, json, re
import numpy as np
from epaout import Out
from inpnet import parse
from trace_zone import zone, SRC
import networkx as nx

from workdir import SC
R = SC + r'\run'
SCEN = json.load(open(SC + r'\out\scen.json'))
NAMES = ['base'] + list(SCEN)
nodes, links = parse(R + r'\base.inp')
O = {n: Out(f'{R}\\{n}.out') for n in NAMES}
b = O['base']

POINTS = [
    ('일산정수장 유입', '일산(정)유입압력', ['sis-w-001', 'sis-w-002'], None),
    ('고양정수장 유입', '고양(정)유입압력', ['s1h-w-005'], None),
    ('반월정 2단계 유입', 's3s-2622', None, 's3s-2622'),
    ('과천가압장 유입', '2단계과천가압장유입압력', ['273'], None),
    ('파주정수장 유입', '파주공업(정)유입압력', ['s1h-w-001'], None),
]
LINES = [('1단계 1열', 's1s-2062'), ('1단계 2열', 's1s-2875'), ('2단계 1열', 's2s-2055'), ('2단계 2열', 's2s-2056'),
         ('1단계 연결관', 's1s-2740'), ('2단계 연결관', 's2s-3691'), ('팔당 공통관', 's1s-2913')]


def pflow(o, links_, dem):
    if dem:
        return o.demand(dem)
    return sum(np.abs(o.flow(l)) for l in links_)


out = {'points': {}, 'lines': {}, 'res': {}, 'terminals': {}, 'warn': {}, 'zone_min': {}}
for name in NAMES:
    o = O[name]
    out['points'][name] = {p[0]: dict(press=o.pressure(p[1]).tolist(), head=o.head(p[1]).tolist(),
                                      flow=pflow(o, p[2], p[3]).tolist()) for p in POINTS}
    out['lines'][name] = {lab: dict(flow=o.flow(l).tolist(), vel=o.link[:, 1, o.lidx[l]].tolist(),
                                    hl=o.link[:, 2, o.lidx[l]].tolist(), st=o.status(l).tolist()) for lab, l in LINES}
    out['res'][name] = {s: (-o.demand(s)).tolist() for s in SRC}

# 최종 절점(현재 기준 43곳)과 경우별 값
res_b, tf_b, _ = zone(b, list(range(b.nper)), SRC)
K = 4
term = [i for i in range(b.nN) if res_b[K][i] > 0.001 and b.node[K, 0, i] > 1.0]
tids = [b.node_ids[i] for i in term]
out['terminal_ids'] = tids
out['terminal_info'] = {t: dict(kind=nodes[t]['kind'], desc=nodes[t].get('desc', ''), frac=float(res_b[K][b.nidx[t]])) for t in tids}

# 1단계/2단계 관로를 지난 물의 비율(관로 추적, 4시)
def link_tag_frac(o, k, tagged):
    q = o.link[k, 0]
    ups = [[] for _ in range(o.nN)]
    G = nx.DiGraph()
    for j in range(o.nL):
        if abs(q[j]) < 1e-3:
            continue
        a, c = o.link_n1[j], o.link_n2[j]
        u, v = (a, c) if q[j] > 0 else (c, a)
        ups[v].append((u, abs(q[j]), j))
        G.add_edge(u, v)
    tj = set(o.lidx[t] for t in tagged)
    fr = np.zeros(o.nN)
    for n in nx.topological_sort(G):
        tot = sum(w for _, w, _ in ups[n])
        if tot > 0:
            fr[n] = sum(w * (1.0 if j in tj else fr[u]) for u, w, j in ups[n]) / tot
    return fr

f1 = link_tag_frac(b, K, ['s1s-2062', 's1s-2875'])
f2 = link_tag_frac(b, K, ['s2s-2055', 's2s-2056'])
out['stage_frac'] = {t: (float(f1[b.nidx[t]]), float(f2[b.nidx[t]])) for t in tids}
for p in POINTS:
    out['stage_frac'][p[0]] = (float(f1[b.nidx[p[1]]]), float(f2[b.nidx[p[1]]]))

for name in NAMES:
    o = O[name]
    out['terminals'][name] = {t: dict(press=o.pressure(t).tolist(), flow=o.demand(t).tolist()) for t in tids}

# 팔당 공급구역 안 절점의 최저 압력(현재 기준 비율>1%인 절점, 저수지 · 배수지 제외)
zone_nodes = [i for i in range(b.nN) if max(res_b[k][i] for k in range(b.nper)) > 0.01 and nodes.get(b.node_ids[i], {}).get('kind') == '절점']
out['zone_count'] = len(zone_nodes)
for name in NAMES:
    o = O[name]
    P = o.node[:, 2, zone_nodes]
    kmin = np.unravel_index(np.argmin(P), P.shape)
    neg = int((P.min(axis=0) < 0).sum())
    out['zone_min'][name] = dict(min=float(P.min()), node=b.node_ids[zone_nodes[kmin[1]]], hour=int(kmin[0]), neg_nodes=neg)

# 경고 비교 (rpt)
def warns(name):
    s = set()
    for line in open(f'{R}\\{name}.rpt', encoding='cp949', errors='replace'):
        m = re.search(r'WARNING: (.*?) at (\d+):', line)
        if m:
            s.add(m.group(1).strip())
    return s
wb_ = warns('base')
for name in NAMES[1:]:
    w = warns(name)
    out['warn'][name] = dict(new=sorted(w - wb_), gone=sorted(wb_ - w))
json.dump(out, open(SC + r'\out\analysis.json', 'w', encoding='utf-8'), ensure_ascii=False)

# 요약 출력
H = list(range(b.nper))
print('공급구역 절점 수', len(zone_nodes), '최종 절점', len(tids))
for name in NAMES:
    print(f'\n######## {name} {SCEN.get(name, "")}')
    for lab, d in out['points'][name].items():
        p, q = np.array(d['press']), np.array(d['flow'])
        pb, qb = np.array(out['points']['base'][lab]['press']), np.array(out['points']['base'][lab]['flow'])
        print(f'  {lab:12s} 압력 4시 {p[K]:7.2f} (변화 {p[K]-pb[K]:+6.2f}) 24h {p.min():6.2f}~{p.max():6.2f} | 유량 4시 {q[K]:10.1f} (변화 {q[K]-qb[K]:+10.1f}) 24h {q.min():10.1f}~{q.max():10.1f}')
    for lab, d in out['lines'][name].items():
        print(f'  {lab:10s} 유량 {d["flow"][K]:12.1f}  유속 {d["vel"][K]:5.2f}  손실 {d["hl"][K]:6.3f} m/km  상태 {d["st"][K]:.0f}')
    print('  저수지:', {s: round(v[K], 1) for s, v in out['res'][name].items()}, '합', round(sum(v[K] for v in out['res'][name].values()), 1))
    print('  구역 최저압력:', out['zone_min'][name])
    if name != 'base':
        print('  새 경고:', out['warn'][name]['new'][:12])
        print('  사라진 경고:', out['warn'][name]['gone'][:12])
print('\n단계별 비율(1단계, 2단계):')
for k, v in out['stage_frac'].items():
    if k in dict((p[0], 1) for p in POINTS) or out['terminal_info'].get(k, {}).get('kind') != '절점' or b.demand(k)[K] >= 30000:
        print(f'  {k:20s} 1단계 {v[0]*100:5.1f}%  2단계 {v[1]*100:5.1f}%  {out["terminal_info"].get(k, {}).get("desc", "")[:30]}')
