"""유입점에서 상류로(가장 큰 유입 관로를 따라) 합류점 s2s-2273까지 거슬러 올라가며 거치는 계통 이름 모으기."""
import sys, re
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
STOP = 's2s-2273'
for lab, nid in [('일산정수장', '일산(정)유입압력'), ('고양정수장', '고양(정)유입압력'), ('반월정2단계', 's3s-2622'),
                 ('과천가압장', '2단계과천가압장유입압력'), ('파주정수장', '파주공업(정)유입압력'),
                 ('고촌정수장', '한강1차고촌(정)유입압력'), ('부평정수장', 's1s-3792'), ('광암', 's2s-2183')]:
    cur = nid
    seen = []
    length = 0.0
    via = []
    for _ in range(5000):
        if cur == STOP:
            break
        best = None
        for l in adj[cur]:
            q = o.link[K, 0, o.lidx[l]]
            L = links[l]
            inflow = (q > 0 and L['n2'] == cur) or (q < 0 and L['n1'] == cur)
            if inflow and abs(q) > 1 and (best is None or abs(q) > best[1]):
                best = (l, abs(q))
        if best is None:
            via.append('(상류 끝: ' + cur + ')')
            break
        L = links[best[0]]
        length += L.get('length', 0.0)
        if L['kind'] != '관로':
            via.append(f"[{L['kind']} {best[0]} {L.get('desc','')}]")
        m = re.match(r'([^:]+:[^:]+)', L.get('desc', ''))
        if m and (not seen or seen[-1] != m.group(1)):
            seen.append(m.group(1))
        cur = L['n1'] if L['n2'] == cur else L['n2']
    print(f'{lab}: 합류점까지 {length/1000:.1f} km | 거친 계통(하류→상류): {" ← ".join(seen)}')
    print('    거친 시설:', ' '.join(via[:8]))
