"""확대도용 값 재기: 경로별 관로 수 · 길이 · 관경, 연결관 위치, 분기/합류점 수두 · 수압."""
import sys, json
import numpy as np
from inpnet import parse
from epaout import Out
from workdir import SC
sys.stdout.reconfigure(encoding='utf-8')
R = json.load(open(SC + r'\out\results.json', encoding='utf-8'))
nodes, links = parse(SC + r'\run\base.inp')
PATHS = json.load(open(SC + r'\out\paths.json', encoding='utf-8'))
print('링크 필드 예', list(links[next(iter(links))].keys()))
for lab, ids in PATHS.items():
    ln = sum(float(links[i].get('len', 0) or 0) for i in ids)
    ds = sorted(set(str(links[i].get('dia')) for i in ids))
    print(lab, '관로 수', len(ids), '첫', ids[0], '끝', ids[-1], '길이', round(ln, 1), '관경', ds)
for i in ('s1s-2740', 's2s-3691', 's1s-2913'):
    L = links[i]
    print(i, L['n1'], '->', L['n2'], 'len', L.get('len'), 'dia', L.get('dia'))
print('lines ids', [l['id'] for l in R['lines']])
o = Out(SC + r'\run\base.out')
for n in ('s1s-3439', 's2s-2273'):
    hs = o.head(n)
    print(n, 'H 최저 %.2f 평균 %.2f' % (hs.min(), hs.mean()), '수압 최저 %.2f' % o.pressure(n).min() if hasattr(o, 'pressure') else '')
print('손실수두(평균)', {k: round(v, 2) for k, v in R['section_loss'].items()})
for l in R['lines']:
    print(l['id'], {k: (round(l['vals'][k]['q']), round(l['vals'][k]['v'], 2)) for k in ('base', 'S1', 'C1', 'C2')})
