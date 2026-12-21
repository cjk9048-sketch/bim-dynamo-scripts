# -*- coding: utf-8 -*-
"""분기 도로의 보도가 모서리 보도와 이어지는 자리 = 높이 차 · 빈틈 없음 (JACK 1217 «보도를 추가한 분기에서 깨짐»).
python -X utf8 check_map3d_walkjoin.py <프로젝트 사본> <그림 폴더>"""
import json, os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)
# 이음 자리 (cutB · cutM) 앞뒤 0.12 m 에서 실제로 그린 세모의 높이를 견줌 · 가장자리에서 u = 포장 −0.3 · 보도 안 · 가운데 · 바깥
JS = r"""(() => { const g = __map3d.gd, N = g.sites().length, so = g.solve(), TR = []; for (let i = 0; i < N; i++) for (const t of g.tri(i)) TR.push(t);
 const zs = (x, y, kinds) => { const o = []; for (const t of TR) { if (!kinds.includes(t.rk)) continue; const [a, b, c] = t.p, d = (b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0]); if (Math.abs(d) < 1e-9) continue; const u = ((x-a[0])*(c[1]-a[1])-(y-a[1])*(c[0]-a[0]))/d, v = ((b[0]-a[0])*(y-a[1])-(b[1]-a[1])*(x-a[0]))/d; if (u < -1e-6 || v < -1e-6 || u+v > 1+1e-6) continue; o.push(a[2]+(b[2]-a[2])*u+(c[2]-a[2])*v); } return o; };
 const res = []; so.map.forEach((m, id) => { (m.corner || []).forEach((c) => { for (const key of ['cutB', 'cutM']) { const P = c[key]; let best = null;
   so.B.forEach((B, bi) => { if (!B || !B.ok) return; for (const sd of ['left', 'right']) for (let i = 0; i + 1 < B.sections.length; i++) { const a = B.sections[i][sd][2], b = B.sections[i+1][sd][2], l = Math.hypot(b[0]-a[0], b[1]-a[1]); if (l < 1e-6) continue; const t = Math.max(0, Math.min(1, ((P[0]-a[0])*(b[0]-a[0])+(P[1]-a[1])*(b[1]-a[1]))/l/l)), d = Math.hypot(a[0]+(b[0]-a[0])*t-P[0], a[1]+(b[1]-a[1])*t-P[1]); if (!best || d < best.d) { const c0 = B.sections[i][sd][0]; let nx = a[0]-c0[0], ny = a[1]-c0[1]; const q = Math.hypot(nx, ny); best = { d, ux: (b[0]-a[0])/l, uy: (b[1]-a[1])/l, nx: nx/q, ny: ny/q, wk: B.prm.walk, bi }; } } });
   for (const u of [-0.3].concat(best.wk > 0 ? [0.15, best.wk / 2, best.wk - 0.15] : [])) { const k = u < 0 ? [0, 1] : [4], z = [-0.07, -0.02, 0.02, 0.07].map((s) => { const o = zs(P[0] + best.nx*u + best.ux*s, P[1] + best.ny*u + best.uy*s, k); return o.length ? Math.max(...o) : NaN; }), sl = [z[1] - z[0], z[3] - z[2]].filter(Number.isFinite); res.push({ key, u: +u.toFixed(2), z, gap: Number.isFinite(z[1]) && Number.isFinite(z[2]) ? Math.abs(z[2] - z[1] - (sl.length ? sl.reduce((a, b) => a + b, 0) / sl.length : 0)) : null, p: P }); } } }); });
 return JSON.stringify(res); })()"""
with Edge(os.path.join(os.environ['TEMP'], 'dh_wj_prof%d' % os.getpid()), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    c0 = json.loads(J("JSON.stringify((() => { const M = __map3d, m = M.mesh().meta, T = M.T(); return [(m.min[0]+m.max[0])/2 - T[0], (m.min[1]+m.max[1])/2 - T[1], (window.RV_PIPES && RV_PIPES.origin) || null]; })())"))
    org = json.loads(J("JSON.stringify((() => { const o = (window.RV_MAPPING && RV_MAPPING.origin) || [0, 0]; return Array.isArray(o) ? o : [o.E, o.N]; })())"))
    i = 0
    CASES = [((0, 0), 0, 0, 'terrain'), ((0, 0), 35, 0, 'terrain'), ((25, -20), 60, 2, 'terrain'), ((-25, 15), -30, 0, 'terrain'), ((10, 25), 90, 2, 'terrain'), ((0, 0), 35, 0, 'ends')]
    import math
    if len(sys.argv) > 3:                                              # 여러 자리 훑기 (본선 4차로 · 짧은 분기 20 m)
        CASES = [((x, y), g, 0, 'terrain') for x in (-60, 0, 60) for y in (-60, 0, 60) for g in (0, 50)]
    for (dx, dy), ang, wkM, pf in CASES:
        J("(() => { const g = __map3d.gd; while (g.sites().length) g.del(0); })()")
        E, N = org[0] + dx, org[1] + dy; a = math.radians(ang); u = (math.cos(a), math.sin(a)); v = (-u[1], u[0])
        main = [[E - 40 * u[0], N - 40 * u[1]], [E + 40 * u[0], N + 40 * u[1]]]; b0 = [E + 0.3 * v[0], N + 0.3 * v[1]]
        br = [b0, [E + 8 * v[0] + 1 * u[0], N + 8 * v[1] + 1 * u[1]], [E + 22 * v[0] + 0 * u[0], N + 22 * v[1] + 0 * u[1]]] if len(sys.argv) > 3 else [b0, [E + 14 * v[0] - 2 * u[0], N + 14 * v[1] - 2 * u[1]], [E + 30 * v[0] - 1 * u[0], N + 30 * v[1] - 1 * u[1]]]
        for pts, wk in ((main, wkM), (br, 3)):
            J("__map3d.gd.addRoad({ pts: %s, lanes: %d, wk: %g, pf: '%s' })" % (json.dumps(pts), 4 if len(sys.argv) > 3 and pts is main else 2, wk, pf))
        ed.pump(1.2); r = json.loads(J(JS)); w = [q for q in r if q['gap'] is not None]; miss = [q for q in r if q['gap'] is None and (q['u'] > 0)]
        mx = {k: round(max([q['gap'] for q in w if (q['u'] > 0) == k] or [0]), 3) for k in (False, True)}
        ok = len(w) > 0 and mx[True] < 0.03 and mx[False] < 0.03 and not miss; ok or BAD.append(i)
        print('%s 배치 %d (각 %d · 본선 보도 %g · %s): 이음 %d곳 · 포장 높이 차 %.3f m · 보도 높이 차 %.3f m · 빈틈 %d' % ('통과' if ok else '실패', i, ang, wkM, pf, len(r), mx[False], mx[True], len(miss)), [] if ok else [(q['key'], q['u'], [round(v or 0, 3) for v in q['z']]) for q in w if q['gap'] >= .03][:3], flush=True)
        J("(() => { const V = __map3d.V, T = __map3d.T(), p = %s; V.tgt = [p[0] - %f + 0, p[1] - %f + 0, V.tgt[2]]; V.d = 38; V.el = 28; V.az = %d; __map3d.redraw(); })()" % (json.dumps([E + 12 * v[0], N + 12 * v[1]]), org[0], org[1], ang + 120)); ed.pump(1); ed.screenshot('%s/wj%d%s.png' % (out, i, os.environ.get('RV_TAG', ''))); i += 1
    print('예외', ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
