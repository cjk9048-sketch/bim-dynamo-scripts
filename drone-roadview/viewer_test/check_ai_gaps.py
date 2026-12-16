"""AI 넓이 항목이 임시점용을 빈틈 · 겹침 없이 덮는지 (JACK 1216) · AI 엔진 안 씀.
    python -X utf8 viewer_test/check_ai_gaps.py"""
import os
import sys

import numpy as np
from shapely.geometry import Polygon, box
from shapely.ops import unary_union

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from roadview import ai_budae as B  # noqa: E402
from roadview import ai_worker as w  # noqa: E402

bad = []


def ok(name, v, note=''):
    print('통과' if v else '실패', name, ' ·', note)
    if not v:
        bad.append(name)


dsm = np.full((600, 800), 5.0); A = (dsm, -10.0, 10.0, 0.05)


def f(cls, P, st='ai'):
    return {'cls': cls, 'kind': 'area', 'pts': [[x, y, 5.0] for x, y in P], 'height': None, 'conf': .9, 'src': [], 'attrs': {'area': Polygon(P).area}, 'status': st, 'note': ''}


sq = lambda a, b, c, d: [(a, b), (c, b), (c, d), (a, d)]   # noqa: E731
Z = box(0, 0, 20, 6)
kept = f('asphalt', [(0, 0), (20, 0), (20, 2), (18, 3), (0, 3)], 'ok')     # 확인한 아스팔트: 오른쪽 위 세모 1 m² 가 모자람
K = w._poly(kept)
new = f('asphalt', sq(-2, -2, 22, 3))                                       # 새로 찾은 아스팔트 (더 넓음)
unk = f('unk', [(0, 3), (19, 3), (20, 4.5), (20, 6), (0, 6)])              # 모서리가 잘린 미확인
F = w.fill_gaps(w.cut_keep([new], K, Z, *A) + [unk], K, Z, *A)
data, n = B.merge({'features': [dict(kept, id='f1')]}, {'features': F, 'keep_cut': True})
D = data['features']; gs = [w._poly(x) for x in D]
ok('확인한 것은 그대로', D[0]['status'] == 'ok' and D[0]['pts'] == kept['pts'])
ok('빈틈 없음', Z.difference(unary_union(gs).buffer(.01)).area < .02, '%.3f m²' % Z.difference(unary_union(gs)).area)
ov = sum(gs[i].intersection(gs[j]).area for i in range(len(gs)) for j in range(i))
ok('겹침 없음 (두 번 안 셈)', ov < .15, '%.3f m²' % ov)
ok('더 찾은 세모 = 아스팔트', sum(g.intersection(Polygon([(18, 3), (20, 2), (20, 3)])).area for x, g in zip(D, gs) if x['cls'] == 'asphalt' and x['status'] == 'ai') > .9)
other = w.cut_keep([f('concrete', sq(5, 0, 8, 5))], K, Z, *A)
ok('다른 종류로 다시 찾아도 확인한 땅은 안 겹침', sum(w._poly(x).intersection(K).area for x in other) < .01 and abs(sum(w._poly(x).area for x in other) - 6) < .1)
alone = w.fill_gaps([], w._poly(f('asphalt', sq(0, 0, 19, 6))), Z, *A)
ok('맞닿은 새 항목 없음 → 미확인으로', [x['cls'] for x in alone] == ['unk'] and abs(alone[0]['attrs']['area'] - 6) < .1)
big = w.fill_gaps([f('asphalt', sq(0, 0, 19, 6))], box(0, 0, 0, 0), Z, *A)
ok('큰 남는 자리 = 별도 미확인 조각', [x['cls'] for x in big] == ['asphalt', 'unk'] and abs(big[1]['attrs']['area'] - 6) < .1)
small = w.fill_gaps([f('asphalt', [(0, 0), (20, 0), (20, 5.3), (19.3, 6), (0, 6)])], box(0, 0, 0, 0), Z, *A)
ok('작은 자리 (0.25 m²) = 옆에 편입', len(small) == 1 and abs(w._poly(small[0]).intersection(Z).area - 120) < .02)
k2 = dict(f('asphalt', [(0, 0), (20, 0), (20, 5.3), (19.3, 6), (0, 6)], 'ok'), id='f7'); old = {'origin': [0, 0, 0], 'features': [k2]}; grow = {}
w.fill_gaps([], w._poly(k2), Z, *A, kp=[(B.keep_ids(old)[0], w._poly(k2))], grow=grow)
m = B.merge(old, {'features': [], 'keep_cut': True, 'keep_grow': grow, 'origin': [0, 0, 0]})[0]['features'][0]
ok('새 항목 없으면 확인한 것에 편입 · 확인 상태 그대로', m['status'] == 'ok' and abs(w._poly(m).intersection(Z).area - 120) < .02 and B.keep_ids({'features': [dict(k2, status='no')]}) == [None])
ring = w.cut_keep([f('asphalt', sq(0, 0, 10, 6))], box(3, 2, 5, 4), Z, *A)
ok('가운데 확인한 것 = 구멍 안 채움', abs(sum(w._poly(x).area for x in ring) - 56) < .1, [x['attrs']['area'] for x in ring])
# 둘레 포장과 같은 미확인 (색 · 높이) → 그 포장 · 색이 다르면 그대로 · 맞닿은 같은 종류 = 하나로
rgb = np.full((600, 800, 3), 110, np.uint8); rgb[:, 500:620] = (70, 120, 50)      # x 15 ~ 21 m = 풀색
Fs = [dict(f('asphalt', sq(0, 0, 8, 4)), conf=.8), f('unk', sq(8, 0, 9, 4)), dict(f('asphalt', sq(9, 0, 15, 4)), conf=.6), f('unk', sq(15, 0, 16, 4))]
R = w.same_pave(Fs, rgb, dsm, *A[1:])
ok('아스팔트 사이 같은 색 = 합쳐 하나 (60 m²) · 풀색 = 미확인 그대로', [(x['cls'], round(x['attrs']['area'])) for x in R] == [('asphalt', 60), ('unk', 4)], [(x['cls'], x['attrs']['area']) for x in R])
print('== %d 실패' % len(bad), bad); sys.exit(1 if bad else 0)
