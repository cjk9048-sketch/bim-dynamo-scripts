# -*- coding: utf-8 -*-
"""이어진 관이 많을 때 멈추지 않는지 (1216 검토: 깊이 셈이 관마다 두 배). python -X utf8 check_map3d_chain.py <시험 사본> [관 수 …]"""
import json, os, pathlib, shutil, sys, time
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T = pathlib.Path(sys.argv[1]); N = [int(v) for v in sys.argv[2:]] or [8, 20, 100, 400]; BAD = []; base = None
if os.environ.get('RV_KEEP') != '1':
    shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
    for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
        shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)
with Edge(os.path.join(os.environ['TEMP'], 'dh_chain_prof%d' % os.getpid()), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    for n in N:
        # n 개가 한 줄로 이어짐 (관마다 4 m · 뱀처럼 40 m 폭)
        J("""(() => { const P = window.RV_PIPES, b = P.lines.find((l) => l.pts && l.pts.length), x0 = b.pts[0][0], y0 = b.pts[0][1], at = (i) => { const r = Math.floor(i / 10), c = i %% 10; return [x0 + (r %% 2 ? 9 - c : c) * 4 - 20, y0 + r * 4 - 40, null]; };
          P.lines = []; for (let i = 0; i < %d; i++) P.lines.push({ layer: 0, label: '', dia: 0.3, hasZ: false, mat: 'dcip', pts: [at(i), at(i + 1)], ctrl: [0, 1] }); })()""" % n)
        t = time.time(); J("(() => { const a = performance.now(); __map3d.rebuild(); window.__mk = performance.now() - a; })()"); ed.frames(1); first = time.time() - t
        ms = J("""new Promise((res) => { const t = []; let k = 0; const go = () => { const a = performance.now(); __map3d.V.az += 0.5; __map3d.redraw(); requestAnimationFrame(() => { t.push(performance.now() - a); if (++k < 20) go(); else { t.sort((p, q) => p - q); res(t[10]); } }); }; go(); })""", True)
        base = base or ms; ok = first < 5 and ms < base * 2 + 20; ok or BAD.append(n)
        print('%s 이어진 관 %d개 · 처음 그리기 %.2f 초 · 돌리기 한 장 %.0f ms' % ('통과' if ok else '실패', n, first, ms), flush=True)
print('== %d 실패 %s' % (len(BAD), BAD))
