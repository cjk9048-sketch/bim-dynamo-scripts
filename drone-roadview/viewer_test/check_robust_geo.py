"""위치 맞춤이 엉뚱하게 풀린 사진에 안 흔들리는지 (1216 실측: 한 장 때문에 현장 전체가 77 % 크기).
    python -X utf8 viewer_test/check_robust_geo.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from roadview import mapping as m  # noqa: E402

bad = []


def ok(name, v, note=''):
    print('통과' if v else '실패', name, ' ·', note)
    if not v:
        bad.append(name)


g = np.random.default_rng(3)
X = np.c_[g.uniform(-200, 200, 300), g.uniform(-300, 300, 300), g.uniform(80, 110, 300)]
q, _ = np.linalg.qr(g.normal(size=(3, 3))); R = q * np.sign(np.linalg.det(q)); t = np.array([-3.1e6, 4.1e6, 3.7e6])
run = lambda Y, P: m.robust_sim(Y, P)   # noqa: E731
P = (R @ X.T).T + t + g.normal(0, .05, X.shape)
s, R1, t1, k, e = run(X, P); ok('모두 멀쩡 → 모두 씀 · 배율 1', k.all() and abs(s - 1) < 1e-3, s)
for n in (1, 10, 100):
    Y = X.copy(); Y[:n] += g.normal(0, 2000, (n, 3)); s, *_, k, e = run(Y, P)
    ok('%d장 엉뚱 → 그 %d장만 뺌 · 배율 1' % (n, n), (~k[:n]).all() and k[n:].all() and abs(s - 1) < 1e-3, '%.5f (예전 방식 %.5f)' % (s, m._sim_fit(Y, P)[0]))
s, *_, k, e = run(X * 4.2, P); ok('모델 배율이 제멋대로 (1/4.2)', abs(s * 4.2 - 1) < 1e-3 and k.all())
P2 = P + g.normal(0, 3, P.shape); s, *_, k, e = run(X, P2); ok('GPS 가 3 m 씩 흔들려도 거의 다 씀 (RTK 없는 사진)', k.mean() > .95 and abs(s - 1) < .01, '%.3f · %d장' % (s, k.sum()))
L = X.copy(); L[:, 0] = 0; L[:, 2] = 100; s, *_, k, e = run(L, (R @ L.T).T + t + g.normal(0, .05, L.shape)); ok('한 줄 비행도 멈추지 않음', abs(s - 1) < 1e-2, s)
print('== %d 실패' % len(bad), bad); sys.exit(1 if bad else 0)
