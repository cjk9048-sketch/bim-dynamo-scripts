"""1 · 2단계 복선 관로가 하류에서 어디서 갈라지고 합쳐지는지 따라가기 + 최종 절점 표."""
import sys, json
import numpy as np
from epaout import Out
from inpnet import parse
from workdir import SC
nodes, links = parse(SC + r'\run\base.inp')
o = Out(SC + r'\run\base.out')
K = 4
adj = {}
for lid, L in links.items():
    adj.setdefault(L['n1'], []).append(lid)
    adj.setdefault(L['n2'], []).append(lid)


def follow(start_link, start_node, maxstep=400):
    """유량 방향을 따라 하류로; 갈림(유출 2개 이상)이나 합류(유입 2개 이상)에서 멈춤."""
    lid, nid = start_link, start_node
    length = 0.0
    path = [lid]
    for _ in range(maxstep):
        L = links[lid]
        length += L.get('length', 0.0)
        nxt = L['n2'] if L['n1'] == nid else L['n1']
        outs, ins = [], []
        for l2 in adj[nxt]:
            if l2 == lid:
                ins.append(l2); continue
            q = o.link[K, 0, o.lidx[l2]]
            a = links[l2]['n1']
            if abs(q) < 1e-3:
                continue
            if (q > 0 and a == nxt) or (q < 0 and a != nxt):
                outs.append(l2)
            else:
                ins.append(l2)
        dem = o.node[K, 0, o.nidx[nxt]]
        if len(outs) != 1 or len(ins) != 1 or abs(dem) > 1:
            return dict(end=nxt, desc=nodes[nxt].get('desc', ''), length=round(length), n=len(path), outs=outs, ins=ins,
                        last=lid, diams=sorted(set(int(links[p].get('diam', 0)) for p in path)), path=path)
        lid, nid = outs[0], nxt
        path.append(lid)
    return dict(end=None)

PATHS = {}
for lab, l, n in [('1단계 1열', 's1s-2062', 's1s-2562'), ('1단계 2열', 's1s-2875', 's1s-2562'),
                  ('2단계 1열', 's2s-2055', 's2s-2550'), ('2단계 2열', 's2s-2056', 's2s-2550')]:
    r = follow(l, n)
    PATHS[lab] = r['path']
    json.dump(PATHS, open(SC + r'\out\paths.json', 'w', encoding='utf-8'), ensure_ascii=False)
    print(f"{lab}: {l} → … → 절점 {r['end']} ({r['desc'][:50]}) 연장 {r['length']} m, 관로 {r['n']}개, 관경 {r['diams']}, 유입 {r['ins']} 유출 {r['outs']}")
    print('    경로 앞뒤:', r['path'][:4], '…', r['path'][-3:])
    for e in r['ins'] + r['outs']:
        L = links[e]
        print(f"      연결 {L['kind']} {e} D{L.get('diam',0):.0f} {L['n1']}→{L['n2']} 유량 {o.link[K,0,o.lidx[e]]:.0f}  {L.get('desc','')[:50]}")
