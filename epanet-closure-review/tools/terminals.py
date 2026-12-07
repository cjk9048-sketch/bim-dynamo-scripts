import sys, json
import numpy as np
from epaout import Out
from inpnet import parse
from trace_zone import zone, SRC
from workdir import SC
A = json.load(open(SC + r'\out\analysis.json', encoding='utf-8'))
NAMES = ['base', 'S1', 'S2', 'S3', 'S4', 'D1', 'D2']
nodes, links = parse(SC + r'\run\base.inp')
O = {n: Out(f'{SC}\\run\\{n}.out') for n in NAMES}
b = O['base']
print('최종 절점 43곳: 압력 = 24시간 최저, 유량 = 24시간 평균 (현재 → 경우별 변화)')
print(f"{'절점':16s} {'구분':4s} {'팔당%':>5s} {'현재압력':>7s} " + ' '.join(f'{n:>6s}' for n in NAMES[1:]) + f" {'현재유량':>10s} " + ' '.join(f'{n:>8s}' for n in NAMES[1:]))
for t in A['terminal_ids']:
    T = A['terminals']
    pb = min(T['base'][t]['press']); qb = np.mean(T['base'][t]['flow'])
    dp = [min(T[n][t]['press']) - pb for n in NAMES[1:]]
    dq = [np.mean(T[n][t]['flow']) - qb for n in NAMES[1:]]
    info = A['terminal_info'][t]
    print(f"{t[:16]:16s} {info['kind']:4s} {info['frac']*100:5.1f} {pb:7.2f} " + ' '.join(f'{x:+6.2f}' for x in dp) + f" {qb:10.1f} " + ' '.join(f'{x:+8.0f}' for x in dq) + '  ' + info['desc'][:22])

# 공급구역 절점 전체에서 압력 감소 최대
res_b, _, _ = zone(b, list(range(b.nper)), SRC)
zn = [i for i in range(b.nN) if max(res_b[k][i] for k in range(b.nper)) > 0.01 and nodes.get(b.node_ids[i], {}).get('kind') == '절점']
Pb = b.node[:, 2, zn].min(axis=0)
print('\n공급구역 절점', len(zn), '개: 경우별 24h 최저압력 변화')
for n in NAMES[1:]:
    P = O[n].node[:, 2, zn].min(axis=0)
    d = P - Pb
    j = int(np.argmin(d))
    print(f"  {n}: 최대 감소 {d[j]:+.2f} m @ {b.node_ids[zn[j]]} ({nodes[b.node_ids[zn[j]]].get('desc','')[:40]}) | 평균 변화 {d.mean():+.3f} | 1m 이상 감소 {int((d<=-1).sum())}곳 | 최저압력 {P.min():.2f} @ {b.node_ids[zn[int(np.argmin(P))]]} | 0 미만 {int((P<0).sum())}곳")
