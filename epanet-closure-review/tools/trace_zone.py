"""팔당 4개 저수지(1-a-001, 1-a-002, 2-a-001, 2-a-002) 물이 닿는 최종 절점 찾기.
정상상태 혼합: 절점 비율 = Σ(유입유량 × 상류 비율) / Σ유입유량. 배수지는 채워질 때의 평균 비율을 씀."""
import sys, json
import numpy as np
import networkx as nx
from epaout import Out
from inpnet import parse

from workdir import SC
SRC = ['1-a-001', '1-a-002', '2-a-001', '2-a-002']


def fractions(o, k, src_ids, tank_frac, eps=1e-3):
    """시각 k의 절점별 원수 비율(src_ids 물). 배수지는 tank_frac 고정값."""
    nN = o.nN
    q = o.link[k, 0]
    G = nx.DiGraph()
    inflow = np.zeros(nN)
    acc = np.zeros(nN)
    ups = [[] for _ in range(nN)]
    for j in range(o.nL):
        a, b, f = o.link_n1[j], o.link_n2[j], q[j]
        if abs(f) < eps:
            continue
        u, v = (a, b) if f > 0 else (b, a)
        ups[v].append((u, abs(f)))
        G.add_edge(u, v)
    src = set(o.nidx[s] for s in src_ids)
    tanks = set(int(t) for t in o.tank_idx)
    fr = np.zeros(nN)
    fixed = {}
    for n in tanks:
        fixed[n] = 1.0 if n in src else tank_frac.get(n, 0.0)
    for n in src:
        fixed[n] = 1.0
    # 순환이 있으면 반복법, 없으면 위상순서
    try:
        order = list(nx.topological_sort(G))
        cyc = False
    except nx.NetworkXUnfeasible:
        order = list(G.nodes)
        cyc = True
    for it in range(200 if cyc else 1):
        old = fr.copy()
        for n in order:
            if n in fixed:
                fr[n] = fixed[n]
                continue
            tot = sum(w for _, w in ups[n])
            fr[n] = sum(w * fr[u] for u, w in ups[n]) / tot if tot > 0 else 0.0
        if cyc and np.abs(fr - old).max() < 1e-9:
            break
    for n, v in fixed.items():
        fr[n] = v
    # 배수지 유입 비율(채워질 때)
    tin = {}
    for n in tanks:
        tot = sum(w for _, w in ups[n])
        if tot > 0:
            tin[n] = (tot, sum(w * fr[u] for u, w in ups[n]) / tot)
    return fr, tin, cyc


def zone(o, ks, src_ids):
    tank_frac = {}
    for p in range(3):  # 배수지 비율 수렴
        acc = {}
        res = {}
        for k in ks:
            fr, tin, cyc = fractions(o, k, src_ids, tank_frac)
            res[k] = fr
            for n, (w, f) in tin.items():
                a = acc.setdefault(n, [0.0, 0.0])
                a[0] += w
                a[1] += w * f
        new = {n: a[1] / a[0] for n, a in acc.items() if a[0] > 0}
        tank_frac = new
    return res, tank_frac, cyc


if __name__ == '__main__':
    nodes, links = parse(SC + r'\run\base.inp')
    o = Out(SC + r'\run\base.out')
    ks = list(range(o.nper))
    res, tank_frac, cyc = zone(o, ks, SRC)
    print('순환 흐름 있음:', cyc)
    K = 4
    fr = res[K]
    d = o.node[K, 0]
    p = o.node[K, 2]
    rows = []
    for i, nid in enumerate(o.node_ids):
        info = nodes.get(nid, {})
        if fr[i] > 0.001 and d[i] > 1.0:
            favg = float(np.mean([res[k][i] for k in ks]))
            rows.append(dict(id=nid, kind=info.get('kind'), desc=info.get('desc', ''), frac=float(fr[i]), frac_avg=favg,
                             demand=float(d[i]), press=float(p[i]), from_src=float(fr[i] * d[i])))
    rows.sort(key=lambda r: -r['from_src'])
    tot = sum(r['from_src'] for r in rows)
    print('최종 절점 수:', len(rows), ' 팔당 물 합계(4시):', round(tot), ' 공급량 합:', round(-sum(o.demand(s)[K] for s in SRC)))
    for r in rows:
        print(f"{r['id']:16s} {r['kind']:4s} 비율 {r['frac']*100:6.1f}%  평균비율 {r['frac_avg']*100:6.1f}%  유량 {r['demand']:11.1f}  팔당물 {r['from_src']:11.1f}  압력 {r['press']:7.2f}  {r['desc'][:60]}")
    print('배수지 유입 비율:', {o.node_ids[n]: round(v, 3) for n, v in tank_frac.items() if v > 0.001})
    json.dump(rows, open(SC + r'\out\zone_base.json', 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
