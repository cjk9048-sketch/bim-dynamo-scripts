import sys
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


def show(nid, depth=2, seen=None, ind=''):
    seen = seen or set()
    if nid in seen or depth < 0:
        return
    seen.add(nid)
    n = nodes.get(nid, {})
    i = o.nidx[nid]
    print(f"{ind}[{n.get('kind')}] {nid}  표고 {n.get('elev')}  수요 {o.node[K,0,i]:.1f}  수두 {o.node[K,1,i]:.2f}  압력 {o.node[K,2,i]:.2f}  {n.get('desc','')[:50]}")
    for lid in adj.get(nid, []):
        L = links[lid]
        j = o.lidx[lid]
        other = L['n2'] if L['n1'] == nid else L['n1']
        extra = f" {L.get('vtype','')} 설정 {L.get('setting','')}" if L['kind'] == '밸브' else ''
        print(f"{ind}   -- {L['kind']} {lid} D{L.get('diam',0):.0f}{extra} 유량 {o.link[K,0,j]:.1f} 상태 {o.link[K,4,j]:.0f} -> {other}  {L.get('desc','')[:45]}")
        if depth > 0:
            show(other, depth - 1, seen, ind + '      ')

for nid in sys.argv[1:]:
    print('=' * 100)
    show(nid, depth=1)
