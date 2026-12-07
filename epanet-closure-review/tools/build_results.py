"""검토서 · 엑셀용 결과 묶음(results.json). 수압 = 24시간 최저, 유량 = 일평균."""
import sys, os, json
import numpy as np
from epaout import Out
from inpnet import parse
from trace_zone import zone, SRC

from workdir import SC
NAMES = ['base', 'S1', 'S2', 'S3', 'S4', 'D1', 'D2', 'C1', 'C2']
CASE = {
    'base': dict(no='현재', title='현재(차단 없음)', closed=[]),
    'S1': dict(no='①', title='2단계 1열 차단', closed=['s2s-2055']),
    'S2': dict(no='②', title='2단계 2열 차단', closed=['s2s-2056']),
    'S3': dict(no='③', title='1단계 1열 차단', closed=['s1s-2062']),
    'S4': dict(no='④', title='1단계 2열 차단', closed=['s1s-2875']),
    'D1': dict(no='①', title='1단계 복선 동시 차단', closed=['s1s-2062', 's1s-2875']),
    'D2': dict(no='②', title='2단계 복선 동시 차단', closed=['s2s-2055', 's2s-2056']),
    'C1': dict(no='①', title='2단계 연결관 차단', closed=['s2s-3691']),
    'C2': dict(no='②', title='1단계 연결관 차단', closed=['s1s-2740']),
}
# (이름, 단계, 수압 절점, 유량 관로들, 유량 수요절점, 유입 방식)
POINTS = [
    ('일산정수장 유입', '1단계', '일산(정)유입압력', ['sis-w-001', 'sis-w-002'], None, '저수지 자연유입'),
    ('고양정수장 유입', '1단계', '고양(정)유입압력', ['s1h-w-005'], None, '저수지 자연유입'),
    ('반월정 2단계 유입', '2단계', 's3s-2622', None, 's3s-2622', '수요량 고정'),
    ('과천가압장 유입', '2단계', '2단계과천가압장유입압력', ['273'], None, 'FCV 유량제어'),
    ('파주정수장 유입', '1단계', '파주공업(정)유입압력', ['s1h-w-001'], None, 'FCV 유량제어'),
]
EXTRA = [
    ('고촌정수장 유입', '1단계', '한강1차고촌(정)유입압력', None, '한강1차고촌(정)유입압력', '수요량 고정'),
    ('부평정수장 유입', '1단계', 's1s-3792', None, 's1s-3792', '수요량 고정'),
    ('광암정수장 유입', '2단계', 's2s-2183', None, 's2s-2183', '수요량 고정'),
]
LINES = [('1단계 1열', 's1s-2062', 'D2200'), ('1단계 2열', 's1s-2875', 'D2200'), ('2단계 1열', 's2s-2055', 'D2400'),
         ('2단계 2열', 's2s-2056', 'D2400'), ('1단계 연결관', 's1s-2740', 'D2200'), ('2단계 연결관', 's2s-3691', 'D3000'),
         ('팔당 공통관', 's1s-2913', 'D3500')]
VST = {0: '수두부족폐쇄', 1: '임시폐쇄', 2: '폐쇄', 3: '열림', 4: '작동', 5: '유량초과', 6: 'FCV유량부족', 7: '압력부족'}

nodes, links = parse(SC + r'\run\base.inp')
O = {n: Out(f'{SC}\\run\\{n}.out') for n in NAMES}
b = O['base']
H = list(range(b.nper))


def pmin(o, nid):
    return float(o.pressure(nid).min())


def hmin(o, nid):
    return float(o.head(nid).min())


def qmean(o, lk, dem):
    if dem:
        return float(o.demand(dem).mean())
    return float(sum(np.abs(o.flow(l)) for l in lk).mean())


R = {'case': CASE, 'points': [], 'lines': [], 'supply': {}, 'reservoirs': {}, 'terminals': [], 'valves': [], 'zone': {}}
for p in POINTS + EXTRA:
    name, stage, pn, lk, dem, how = p
    row = dict(name=name, stage=stage, pnode=pn, how=how, extra=p in EXTRA, elev=float(nodes[pn]['elev']),
               flow_links=lk or [], vals={})
    for n in NAMES:
        o = O[n]
        row['vals'][n] = dict(p=pmin(o, pn), h=hmin(o, pn), q=qmean(o, lk, dem),
                              p_range=[float(o.pressure(pn).min()), float(o.pressure(pn).max())])
    R['points'].append(row)
for lab, lid, d in LINES:
    L = links[lid]
    row = dict(name=lab, id=lid, diam=d, length=L['length'], vals={})
    for n in NAMES:
        o = O[n]
        j = o.lidx[lid]
        row['vals'][n] = dict(q=float(np.abs(o.link[:, 0, j]).mean()), v=float(o.link[:, 1, j].mean()),
                              hl=float(o.link[:, 2, j].mean()), st=int(o.link[4, 4, j]))
    R['lines'].append(row)
for n in NAMES:
    o = O[n]
    R['reservoirs'][n] = {s: float(-o.demand(s).mean()) for s in SRC}
    R['supply'][n] = float(sum(R['reservoirs'][n].values()))
    # 검토구간(분기점→합류점) 손실수두
    R.setdefault('section_loss', {})[n] = float((o.head('s1s-3439') - o.head('s2s-2273')).mean())

# 최종 절점 43곳
res_b, tank_frac, _ = zone(b, H, SRC)
K = 4
term = [i for i in range(b.nN) if res_b[K][i] > 0.001 and b.node[K, 0, i] > 1.0]
for i in term:
    t = b.node_ids[i]
    info = nodes[t]
    row = dict(id=t, kind=info['kind'], desc=info.get('desc', ''), frac=float(res_b[K][i]), elev=info['elev'], vals={})
    for n in NAMES:
        o = O[n]
        row['vals'][n] = dict(p=pmin(o, t), q=float(o.demand(t).mean()))
    R['terminals'].append(row)
R['terminals'].sort(key=lambda r: -r['vals']['base']['q'])

# 공급구역 절점 전체 + 밸브
zn = [i for i in range(b.nN) if max(res_b[k][i] for k in H) > 0.01 and nodes.get(b.node_ids[i], {}).get('kind') == '절점']
zset = set(b.node_ids[i] for i in zn)
closed_line_nodes = set()
for lid in ['s1s-2062', 's1s-2875', 's2s-2055', 's2s-2056']:
    pass
R['zone']['count'] = len(zn)
R['zone']['nodes'] = []
for i in zn:
    t = b.node_ids[i]
    R['zone']['nodes'].append(dict(id=t, desc=nodes[t].get('desc', ''), elev=nodes[t]['elev'], frac=float(res_b[K][i]),
                                   p={n: float(O[n].node[:, 2, i].min()) for n in NAMES}))
for lid, L in links.items():
    if L['kind'] != '밸브' or not (L['n1'] in zset or L['n2'] in zset):
        continue
    row = dict(id=lid, vtype=L['vtype'], diam=L['diam'], setting=L['setting'], n1=L['n1'], n2=L['n2'], desc=L.get('desc', ''), vals={})
    for n in NAMES:
        o = O[n]
        j = o.lidx[lid]
        row['vals'][n] = dict(q=float(np.abs(o.link[:, 0, j]).mean()), st=VST.get(int(o.link[K, 4, j]), str(int(o.link[K, 4, j]))),
                              hl=float(np.abs(o.link[:, 2, j]).mean()))
    R['valves'].append(row)
R['valves'].sort(key=lambda r: -r['vals']['base']['q'])
# 다른 작업이 읽는 중일 수 있으므로 임시 파일에 쓴 뒤 한 번에 바꿈
tmp = SC + r'\out\results.json.tmp'
with open(tmp, 'w', encoding='utf-8') as f:
    json.dump(R, f, ensure_ascii=False, indent=0)
os.replace(tmp, SC + r'\out\results.json')
print('유입점', len(R['points']), '최종절점', len(R['terminals']), '구역절점', R['zone']['count'], '밸브', len(R['valves']))
print('공급량', {n: round(v) for n, v in R['supply'].items()})
print('검토구간 손실수두', {n: round(v, 2) for n, v in R['section_loss'].items()})
for p in R['points']:
    print(p['name'], p['pnode'], {n: (round(v['p'], 2), round(v['q'])) for n, v in p['vals'].items()})
