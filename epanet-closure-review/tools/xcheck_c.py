"""기존 엑셀(02 엑셀 결과, 4시) ↔ C1 · C2(및 D1 · D2) 대조. 엑셀은 읽기만."""
import sys, os, json, openpyxl
import numpy as np
from epaout import Out

from workdir import SC, SRC
W = SRC + r'\02 엑셀 결과'
B = json.load(open(os.path.join(SC, 'out', 'results.json'), encoding='utf-8'))
K = 4
RES = {'일산정수장 유입': 'sis-c-001', '고양정수장 유입': 's1h-c-002', '파주정수장 유입': 's1h-c-001'}
O = {n: Out(os.path.join(SC, 'run', n + '.out')) for n in ['base', 'C1', 'C2', 'D1', 'D2']}


def load(fn):
    wb = openpyxl.load_workbook(os.path.join(W, fn + '.xlsx'), read_only=True, data_only=True)
    S = {sh: (lambda rows: (rows[0], rows[1:]))(list(wb[sh].iter_rows(values_only=True))) for sh in ['절점', '관로', '저수지']}
    wb.close()
    return S


for fn, scs in [('현재', ['base']), ('1단계 CL', ['C1', 'D2']), ('2단계 CL', ['C2', 'D1'])]:
    S = load(fn)
    hN, rN = S['절점']
    hL, rL = S['관로']
    ci, cp = hN.index('절점번호'), hN.index('압력')
    cd = [hN.index('실제 수요량')]
    P = {r[ci]: float(r[cp]) for r in rN if r[ci] is not None and r[cp] not in (None, '')}
    D = {r[ci]: float(r[cd[0]]) for r in rN if cd and r[ci] is not None and r[cd[0]] not in (None, '')}
    li, lq = hL.index('관로'), hL.index('유량')
    Q = {r[li]: float(r[lq]) for r in rL if r[li] is not None and r[lq] not in (None, '')}
    hR, rR = S['저수지']
    RQ = {r[0]: float(r[hR.index('유입유량(CMD)')]) for r in rR if r[0] and r[hR.index('유입유량(CMD)')] not in (None, '')}
    if fn == '현재':
        N0, L0 = set(P), set(Q)
    else:
        print('   현재 엑셀 대비 빠진 관로', len(L0 - set(Q)), sorted(L0 - set(Q)))
        print('   현재 엑셀 대비 빠진 절점', len(N0 - set(P)), sorted(N0 - set(P)))
    print(f'== {fn}: 절점 {len(P)} 관로 {len(Q)}행(유량 0 인 행 {sum(1 for v in Q.values() if v == 0)}) | 수요 열 {[hN[i] for i in cd]}')
    for j in ['s2s-2550', 's1s-2562']:
        print(f'   접속점 {j} 4시 압력 엑셀 {P.get(j)} | ' + ' '.join(f'{n} {O[n].node[K, 2, O[n].nidx[j]]:.2f}' for n in O))
    print('   엑셀에서 빠진 관로(복선 · 연결관):',
          [l for l in ['s1s-2062', 's1s-2875', 's2s-2055', 's2s-2056', 's1s-2740', 's2s-3691'] if l not in Q])
    for sc in scs:
        o = O[sc]
        dp = np.array([abs(o.node[K, 2, o.nidx[k]] - v) for k, v in P.items() if k in o.nidx])
        dq = np.array([abs(o.link[K, 0, o.lidx[k]] - v) for k, v in Q.items() if k in o.lidx])
        print(f'   ↔ {sc}: 전 절점 {len(dp)}개 압력 최대차 {dp.max():.3f} | 전 관로 {len(dq)}개 유량 최대차 {dq.max():.2f}')
        mp = mq = 0.0
        for p in B['points']:
            pe = P.get(p['pnode'])
            pm = float(o.node[K, 2, o.nidx[p['pnode']]])
            if p['flow_links']:
                # 유입 밸브는 엑셀에 없음 → 하류 저수지 유입유량으로 대신 비교(과천가압장은 대응 없음)
                rv = RES.get(p['name'])
                qe = RQ.get(rv) if rv else None
                qm = float(o.node[K, 0, o.nidx[rv]]) if rv else float(sum(abs(o.link[K, 0, o.lidx[l]]) for l in p['flow_links']))
            else:
                qe = D.get(p['pnode'])
                qm = float(o.node[K, 0, o.nidx[p['pnode']]])
            mp = max(mp, abs(pm - pe))
            if qe is not None:
                mq = max(mq, abs(qm - qe))
            print(f"      {p['name']:10s} 압력 엑셀 {pe:.3f} 해석 {pm:.3f} 차 {pm - pe:+.3f} | 유량 엑셀 "
                  f"{'없음' if qe is None else f'{qe:,.1f}'} 해석 {qm:,.1f} 차 {'' if qe is None else f'{qm - qe:+.2f}'}")
        print(f'      유입점 최대차: 압력 {mp:.3f} m, 유량 {mq:.2f} ㎥/일')
