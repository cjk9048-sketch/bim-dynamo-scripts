"""도로 교차로 · 이어 붙이기 · 점 추가 · 높이 조정 · Delete (JACK 1216) — 진짜 마우스 · 키.
    python -X utf8 viewer_test/check_map3d_junction.py <3D 매핑 프로젝트 시험 사본> <그림 폴더>"""
import os
import pathlib
import shutil
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'viewer_test'))
from cdp import Edge  # noqa: E402
import check_edit as ce  # noqa: E402

proj = pathlib.Path(sys.argv[1]).resolve(); out = sys.argv[2]; os.makedirs(out, exist_ok=True)
shutil.copy2(ROOT / 'viewer' / 'map3d.html', proj / 'index.html')
for fn in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(ROOT / 'viewer' / fn, proj / 'viewer' / fn)
bad = []


def ok(name, v, note=''):
    print('통과' if v else '실패', name, ' ·', note); sys.stdout.flush()
    if not v:
        bad.append(name)


with Edge(os.path.join(os.environ['TEMP'], 'dh_junc_prof'), size=(1400, 880), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js
    ed.goto((proj / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
    J("window.__errs = []; window.addEventListener('error', (e) => __errs.push(String(e.message) + ' @' + e.lineno));")
    inp = next(c for c in vars(ce).values() if isinstance(c, type) and hasattr(c, 'dblclick'))(ed)
    J("document.documentElement.classList.add('shot2'); (() => { const s = __map3d.gd.sites(); for (let i = s.length - 1; i >= 0; i--) __map3d.gd.del(i); })()")
    p = J("(() => { const m = __map3d, L = m.lines()[0], k = Math.floor(L.pts.length / 6) * 3, T = m.T(), o = window.RV_MAPPING.origin, a = Array.isArray(o) ? o : [o.E, o.N]; return [L.pts[k] + T[0] + a[0], L.pts[k + 1] + T[1] + a[1]]; })()")
    cx, cy = p[0] - 45, p[1] + 25

    def view(d, el, az, dx=0, dy=0):
        J("(() => { const m = __map3d, v = m.V, o = window.RV_MAPPING.origin, a = Array.isArray(o) ? o : [o.E, o.N, o.H]; const s = m.gd.sites()[0]; v.tgt = [%f - a[0], %f - a[1], (s ? s.el : a[2]) - a[2]]; v.d = %f; v.el = %f; v.az = %f; m.redraw(); })()" % (cx + dx, cy + dy, d, el, az))
        ed.pump(1.6)

    def road(pts, extra=''):
        return J("__map3d.gd.addRoad({ pts: %s %s })" % ([[cx + a, cy + b] for a, b in pts], extra))

    def clear():
        J("(() => { for (let i = __map3d.gd.sites().length - 1; i >= 0; i--) __map3d.gd.del(i); })()"); ed.pump(.2)

    # 높이 이음: 먼저 놓인 도로 가장자리를 따라 두 면 차이 · 모서리 포장 가장자리 차이
    GAP = """(() => { const R = __map3d.gd.solve(), RD = window.RV_ROAD; let w = 0, n = 0; R.stat.pts.forEach((q) => { for (const [A, B] of [[R.B[q.i], R.B[q.j]], [R.B[q.j], R.B[q.i]]]) for (const k of ['left', 'right']) for (const s of A.sections) {
      const p = s[k][2]; for (const d of [-0.05, 0.05]) { const u = [p[0] - s[k][0][0], p[1] - s[k][0][1]], l = Math.hypot(u[0], u[1]), x = p[0] + u[0] / l * d, y = p[1] + u[1] / l * d;
        if (Math.abs(RD.nearCar(B, x, y).d) > 0.3 && RD.surfAt(B, x, y)) continue; const a = RD.nearCar(A, x, y), b = RD.surfAt(B, x, y), c = b && b.kind < 2 ? b : R.all.slice(R.B.length).map((o) => RD.surfAt(o, x, y)).find((o) => o && o.kind === 0); if (c) { w = Math.max(w, Math.abs(c.z - a.z)); n++; } } } }); return [w, n, R.all.length - R.B.length, R.stat.cross, R.stat.tee]; })()"""
    cases = [('cross18', [[(-9, 0), (9, 1)], [(1, -9), (-1, 9)]], '', (30, 45, 25), 4), ('cross', [[(-40, -4), (40, 6)], [(5, -40), (-6, 40)]], '', (60, 50, 20), 4),
             ('slant', [[(-40, 0), (40, 0)], [(-25, -30), (25, 30)]], '', (60, 55, 10), 4), ('tee', [[(-40, 0), (40, 0)], [(0, 2), (4, 45)]], '', (60, 50, 30), 2),
             ('lane4', [[(-45, 0), (45, 0)], [(0, -45), (0, 45)]], ', lanes: 4', (85, 55, 20), 4)]
    for nm, rs, ex, (d, el, az), nc in cases:
        clear(); [road(r, ex) for r in rs]; ed.pump(.8)
        g = J(GAP)
        ok('%s: 두 도로 높이 이어짐 (3 cm 안) · 모서리 %d' % (nm, nc), g and g[0] < 0.03 and g[1] > 10 and g[2] == nc and g[3] + g[4] == 1, g)
        view(d, el, az); ed.screenshot(os.path.join(out, 'j_%s.png' % nm))
    ok('4차로', J('__map3d.gd.sites()[0].lanes') == 4)
    # 높은 성토 위 교차로: 도로 · 모서리 가장자리 바로 밖 (0.15 m) 이 어디서나 덮여 있어야 함 (사면 틈 없음) · 실 같은 사면 (폭 8 cm 아래) 없음
    COV = """(() => { const R = __map3d.gd.solve(), RD = window.RV_ROAD, hole = []; let n = 0, thin = 0;
      const any = (x, y) => [[0, 0], [.015, 0], [-.015, 0], [0, .015], [0, -.015]].filter(([a, b]) => R.all.some((o) => RD.surfAt(o, x + a, y + b))).length >= 2, pav = (x, y) => R.all.some((o) => { const q = RD.surfAt(o, x, y); return q && q.kind < 2; });   // 1.5 cm 안 네 곳 중 둘 넘게 덮임 = 덮임 (세모 경계에 딱 걸린 점)
      // 가장자리에서 u m 밖: 1:1.5 성토면 (1:1 절토면) 이 원래 땅보다 15 cm 넘게 위 (아래) 면 사면이 덮고 있어야 함
      R.B.forEach((b) => { for (const k of ['left', 'right']) for (let i = 2; i + 2 < b.sections.length; i++) { const A = b.sections[i][k], B = b.sections[i + 1][k]; for (const t of [0, .25, .5, .75]) {
        const p = [0, 1, 2].map((d) => A[2][d] + (B[2][d] - A[2][d]) * t), c = [0, 1].map((d) => A[0][d] + (B[0][d] - A[0][d]) * t), l = Math.hypot(p[0] - c[0], p[1] - c[1]);
        for (const u of [.15, .4, .8, 1.3, 2]) { const x = p[0] + (p[0] - c[0]) / l * u, y = p[1] + (p[1] - c[1]) / l * u, g = __map3d.gd.ground(x, y), g0 = __map3d.gd.ground(p[0], p[1]);
          if (!(g0 < p[2] ? p[2] - u / 1.5 > g + .15 : p[2] + u < g - .15)) break; n++; if (!any(x, y)) hole.push([b.sections[i].s.toFixed(1), k, u, +(p[2] - g).toFixed(2)]); } }
        const w = b.sections[i][k]; if (w.length > 3 && Math.hypot(w[w.length - 1][0] - w[2][0], w[w.length - 1][1] - w[2][1]) < .08 && pav(w[2][0] + (w[2][0] - w[0][0]) * .03, w[2][1] + (w[2][1] - w[0][1]) * .03)) thin++; } });
      return [n, hole.length, thin, hole.slice(0, 6)]; })()"""
    for nm, up in (('fill', 2.0), ('cut', -1.5)):
        clear(); z = J("__map3d.H0 || 0")
        road([(-40, -4), (40, 6)]); g0 = J("__map3d.gd.solve().B[0].axis.map((a) => a.z)"); zz = sum(g0) / len(g0) + up; clear()
        road([(-40, -4), (0, 1), (40, 6)], ", pf: 'ends', z0: %f, z1: %f" % (zz, zz)); road([(5, -35), (-6, 35)], ", pf: 'ends', z0: %f, z1: %f" % (zz + .8, zz - .6)); ed.pump(.8)
        c = J(COV); ok('%s 위 교차로: 사면 틈 없음 · 실 사면 없음' % ('성토' if up > 0 else '절토'), c[0] > 200 and c[1] == 0 and c[2] == 0, c)
        view(45, 40, 30); ed.screenshot(os.path.join(out, 'j_%s.png' % nm)); view(22, 35, 140, 8, -8); ed.screenshot(os.path.join(out, 'j_%s2.png' % nm))
    # JACK 1216 스샷 꼴: 짧은 굽은 본선 (36 m) + 짧은 가로지름 · 성토
    clear(); road([(-22, 6), (0, 0), (14, 12)], ", pf: 'ends', z0: %f, z1: %f" % (zz + 3.5, zz + 3.2)); road([(-9, -16), (5, 20)], ", pf: 'ends', z0: %f, z1: %f" % (zz + 3.0, zz + 4.0)); ed.pump(.8)
    c = J(COV); ok('굽은 짧은 본선: 사면 틈 없음', c[0] > 50 and c[1] == 0, c); view(40, 89, 0); ed.screenshot(os.path.join(out, 'j_jack_top.png')); view(30, 35, 30); ed.screenshot(os.path.join(out, 'j_jack.png'))
    # 보도 (JACK 1216 시연 스샷): 둘 다 · 한쪽만 · 짧은 도로 · 삼거리 — 보도가 차도 위에 안 남음 · 가장자리 덮임
    WK = """(() => { const R = __map3d.gd.solve(), RD = window.RV_ROAD; let bad = 0, n = 0; __map3d.gd.sites().forEach((s, i) => { const T = __map3d.gd.tri(i); T.forEach((t) => { if (t.rk !== 4) return; n++; const x = (t.p[0][0] + t.p[1][0] + t.p[2][0]) / 3, y = (t.p[0][1] + t.p[1][1] + t.p[2][1]) / 3; if (R.B.some((o) => { const q = RD.nearCar(o, x, y); return q && q.d < -0.05; })) bad++; }); });
      let hole = 0, m = 0; const all = (x, y) => [0, 1].some((i) => __map3d.gd.hit(i, x, y));
      R.B.forEach((b) => b.sections.forEach((q, i) => { if (i < 3 || i + 3 >= b.sections.length) return; for (const k of ['left', 'right']) { const c = q[k][0], p = q[k][2], l = Math.hypot(p[0] - c[0], p[1] - c[1]); for (const u of [.05, .5, 1, 1.5, 1.95]) { m++; if (!all(p[0] + (p[0] - c[0]) / l * u, p[1] + (p[1] - c[1]) / l * u)) hole++; } } }));
      return [n, bad, m, hole]; })()"""
    for nm, rs, w2, (d, el, az) in (('walk', [[(-30, -3), (30, 4)], [(3, -30), (-4, 30)]], ', wk: 2', (45, 48, 25)), ('walk1', [[(-30, -3), (30, 4)], [(3, -30), (-4, 30)]], '', (45, 48, 25)),
                                    ('walkS', [[(-13, 0), (13, 5)], [(-6, 18), (-2, 2), (5, -14)]], ', wk: 2', (34, 55, 15)), ('walkT', [[(-30, 0), (30, 0)], [(0, 2), (3, 30)]], ', wk: 2', (45, 48, 25))):
        clear(); road(rs[0], ', wk: 2'); road(rs[1], w2); ed.pump(.8); c = J(WK)
        ok('%s: 보도가 차도 위에 없음 · 보도 자리 빈틈 없음' % nm, c[0] > 20 and c[1] == 0 and (c[3] == 0 if nm != 'walk1' else True), c)
        view(d, el, az); ed.screenshot(os.path.join(out, 'j_%s.png' % nm)); view(16, 40, az, 5, -6); ed.screenshot(os.path.join(out, 'j_%sn.png' % nm))
    # 끝과 끝 = 한 도로 · 90도
    clear(); road([(-40, 0), (0, 0)]); road([(0, 0), (0, 35)])
    J("__map3d.gd.join(1)"); ed.pump(.8)
    s = J('__map3d.gd.sites()'); ok('90도로 이어 붙임 → 도로 하나 · 점 셋', len(s) == 1 and len(s[0]['pts']) == 3, [len(q['pts']) for q in s])
    view(55, 55, 15); ed.screenshot(os.path.join(out, 'j_join.png'))
    clear(); road([(-8, 0), (0, 0)]); road([(0, 0), (0, 7)]); J("__map3d.gd.join(1)"); ed.pump(.8); view(30, 50, 15); ed.screenshot(os.path.join(out, 'j_short.png'))
    clear(); road([(-40, 0), (0, 0)]); road([(0, 0), (0, 35)]); J("__map3d.gd.join(1)"); ed.pump(.8)
    # 중심선 두 번 누르기 = 점 추가 · 점 누름 → ↕ 손잡이 끌기 = 높이 · Delete
    scr = lambda: J('__map3d.gd.nodes()')   # noqa: E731
    view(60, 45, 0, -10, 5)
    a = scr(); mx, my = (a[0][0] + a[1][0]) / 2, (a[0][1] + a[1][1]) / 2
    inp.dblclick(*J('__map3d.gd.axisScr(12)')); ed.pump(.6)
    s = J('__map3d.gd.sites()[0]'); ok('중심선 두 번 누르기 = 점 추가 (고른 점)', len(s['pts']) == 4 and J('__map3d.gd.rsel()') >= 0, (len(s['pts']), J('__map3d.gd.rsel()')))
    i = J('__map3d.gd.rsel()'); h = J('__map3d.gd.handle()'); z0 = J('__map3d.gd.nodes()[%d][2]' % i)
    inp.drag((h[0], h[1]), (h[0], h[1] - 60))
    ed.pump(.6); z1 = J('__map3d.gd.nodes()[%d][2]' % i); s = J('__map3d.gd.sites()[0]')
    ok('↕ 손잡이 위로 끌기 = 높이 올라감 · «점마다 높이»', z1 > z0 + .5 and s['pf'] == 'points', '%.2f → %.2f' % (z0, z1))
    ed.screenshot(os.path.join(out, 'j_node.png'))
    inp.key('ArrowDown', 'ArrowDown', 40); ed.pump(.4); z2 = J('__map3d.gd.nodes()[%d][2]' % i); ok('↓ 키 = 0.1 m 내림', abs(z1 - z2 - .1) < .02, '%.2f' % (z1 - z2))
    inp.key('Delete', 'Delete', 46); ed.pump(.4); ok('Delete = 고른 점 지움', len(J('__map3d.gd.sites()[0]')['pts']) == 3)
    inp.key('Delete', 'Delete', 46); ed.pump(.4); ok('다시 Delete = 도로 지움', J('__map3d.gd.sites().length') == 0)
    J("document.querySelector('#toast button').click()"); ed.pump(.4); ok('[되돌리기] = 살아남', J('__map3d.gd.sites().length') == 1)
    clear()
    e = J('JSON.stringify(window.__errs)'); ok('오류 없음', e == '[]' and not ed.exceptions and not J("window.__rdErr || ''"), (e, J("window.__rdErr || ''"), [str(x)[:200] for x in ed.exceptions][:2]))
print('== %d 실패' % len(bad), bad); sys.exit(1 if bad else 0)
