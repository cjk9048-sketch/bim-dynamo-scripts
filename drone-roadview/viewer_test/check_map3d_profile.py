"""종단 보기 (JACK 1216): 오른쪽 메뉴 → 아래 긴 창 · 두 번 누르기 = 절점 · 절점 끌기 = 객체 높이. 진짜 마우스.
    python -X utf8 viewer_test/check_map3d_profile.py <3D 매핑 프로젝트 시험 사본> <그림 폴더>"""
import os
import pathlib
import shutil
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'viewer_test'))
from cdp import Edge  # noqa: E402
from check_edit import Inp  # noqa: E402

proj = pathlib.Path(sys.argv[1]).resolve(); out = sys.argv[2]; os.makedirs(out, exist_ok=True)
shutil.copy2(ROOT / 'viewer' / 'map3d.html', proj / 'index.html')
for fn in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(ROOT / 'viewer' / fn, proj / 'viewer' / fn)
bad = []


def ok(name, v, note=''):
    print('통과' if v else '실패', name, ' ·', note); sys.stdout.flush()
    if not v:
        bad.append(name)


with Edge(os.path.join(os.environ['TEMP'], 'dh_pf_prof'), size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; inp = Inp(ed)
    ed.goto((proj / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
    J("window.__errs = []; window.addEventListener('error', (e) => __errs.push(String(e.message) + ' @' + e.lineno));")

    def rclick(x, y):
        for t, b in (('mouseMoved', 0), ('mousePressed', 2), ('mouseReleased', 0)):
            ed.call('Input.dispatchMouseEvent', {'type': t, 'x': x, 'y': y, 'button': 'right' if t != 'mouseMoved' else 'none', 'buttons': b, 'clickCount': 1})
        ed.frames(3)

    menu = lambda i: J("(() => { const b = document.querySelector('#ctxMenu [data-id=\"%s\"]'); if (!b) return false; b.click(); return true; })()" % i)   # noqa: E731
    raw = lambda: J("(() => { const L = __map3d.lines()[0], l = window.RV_PIPES.lines[L.src]; return { n: L.ctrl.length, hasZ: l.hasZ === true, z: L.ctrl.map((k) => L.pts[k * 3 + 2]) }; })()")   # noqa: E731
    cv = J("(() => { const r = document.querySelector('canvas').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; })()")
    # 관로: 가운데로 보고 그 관 위에서 오른쪽
    J("(() => { const m = __map3d, L = m.lines()[0], k = Math.floor(L.cum.length / 2), T = m.T(), v = m.V; v.tgt = [L.pts[k * 3] + T[0], L.pts[k * 3 + 1] + T[1], L.g[k] + T[2]]; v.d = 60; v.el = 55; m.redraw(); })()"); ed.pump(1.2)
    cx, cy = J('__map3d.pf.lineScr(Math.floor(__map3d.lines()[0].cum.length / 2))')
    rclick(cx, cy)
    ok('관 위 오른쪽 메뉴 = «종단 보기»', menu('pProf')); ed.pump(.5)
    R = J("(() => { const r = document.getElementById('pfDlg').getBoundingClientRect(); return [r.left, r.top, r.width, r.height, innerWidth, innerHeight]; })()")
    ok('아래 긴 창', R[2] > 900 and R[1] + R[3] > R[5] - 30, [round(v) for v in R])
    nd = J('__map3d.pf.nd()'); r0 = raw(); ok('절점 = 관로 절점 수 · 땅 높이 있음', len(nd) == r0['n'] and all(q[4] is not None for q in nd), len(nd))
    i = max(range(len(nd) - 1), key=lambda k: nd[k + 1][2] - nd[k][2]); sm = (nd[i][2] + nd[i + 1][2]) / 2
    inp.dblclick(*J('__map3d.pf.px(%f)' % sm)); ed.pump(.5)
    r1 = raw(); nd1 = J('__map3d.pf.nd()')
    ok('두 번 누르기 → 종단 · 관로 둘 다 절점 +1 · 그 측점', r1['n'] == r0['n'] + 1 and len(nd1) == len(nd) + 1 and abs(nd1[i + 1][2] - sm) < .5, (r0['n'], r1['n'], round(nd1[i + 1][2] - sm, 2)))
    q = nd1[i + 1]; others = [a[3] for k, a in enumerate(nd1) if k != i + 1]
    inp.drag((q[0], q[1]), (q[0], q[1] + 40)); ed.pump(.5)
    r2 = raw(); nd2 = J('__map3d.pf.nd()')
    ok('절점 아래로 끌기 → 관로 높이도 내려감 · 다른 절점 그대로', r2['hasZ'] and abs(r2['z'][i + 1] - nd2[i + 1][3]) < .01 and nd2[i + 1][3] < q[3] - .2 and max(abs(a - b) for a, b in zip(others, [a[3] for k, a in enumerate(nd2) if k != i + 1])) < .01,
       '%.2f → %.2f' % (q[3], nd2[i + 1][3]))
    ed.screenshot(os.path.join(out, 'pf_pipe.png'))
    inp.drag((nd2[i + 1][0], nd2[i + 1][1]), (nd2[i + 1][0], 300)); ed.pump(.4); t = J('__map3d.pf.nd()')[i + 1]
    ok('땅 위로는 못 올림 (관 윗면 = 땅 0.3 m 아래까지)', t[3] < t[4] - .29, '%.2f < %.2f' % (t[3], t[4]))
    inp.key('z', 'KeyZ', 90, 2); inp.key('z', 'KeyZ', 90, 2); inp.key('z', 'KeyZ', 90, 2); ed.pump(.5); r3 = raw()
    ok('Ctrl+Z 세 번 = 처음으로', r3['n'] == r0['n'] and r3['hasZ'] == r0['hasZ'], r3['n'])
    # 밸브실: 사각 + 토류벽 / 원형 + 사면 → 종단에 둘 · 관을 확대
    J("(() => { const m = __map3d, L = m.lines()[0]; m.vc.add(L.src, L.len * 0.35); m.vc.set(0, { dig: 'vert', shore: 'hpile', shape: 'rect' }); m.vc.add(L.src, L.len * 0.35 + 14); m.vc.set(1, { shape: 'round', shore: false, dig: 'slope' }); m.pf.open('pipe', L.src); })()"); ed.pump(1)
    V = J('__map3d.pf.valves()'); ok('종단에 밸브실 둘 (이름 · 치수 · 측점)', len(V) == 2 and V[0][3] < V[0][4], V)
    x, y = J('__map3d.pf.px(%f)' % (V[0][2] + 7))
    for _ in range(9):
        ed.call('Input.dispatchMouseEvent', {'type': 'mouseWheel', 'x': x, 'y': y, 'deltaX': 0, 'deltaY': -120})
        ed.pump(.1)
    ed.pump(.6); ed.screenshot(os.path.join(out, 'pf_valve.png'))
    J("(() => { const m = __map3d; m.vc.del(1); m.vc.del(0); m.pf.close(); })()")
    # 관로를 가로지르는 도로 (땅보다 1.5 m 높게) → 그 구간 땅 = 도로 면
    J("""(() => { const m = __map3d, L = m.lines()[0], k = Math.floor(L.cum.length * .35), T = m.T(), o = window.RV_MAPPING.origin, a = Array.isArray(o) ? o : [o.E, o.N, o.H], e = L.pts[k * 3] + T[0] + a[0], n = L.pts[k * 3 + 1] + T[1] + a[1], dx = L.pts[k * 3 + 3] - L.pts[k * 3], dy = L.pts[k * 3 + 4] - L.pts[k * 3 + 1], l = Math.hypot(dx, dy), z = m.gAt(L, k) + T[2] + a[2] + 1.5;
      window.__g0 = m.gAt(L, k); window.__s0 = L.cum[k]; m.gd.addRoad({ pts: [[e - dy / l * 30, n + dx / l * 30], [e + dy / l * 30, n - dx / l * 30]], pf: 'ends', z0: z, z1: z }); m.pf.open('pipe', L.src); })()"""); ed.pump(1.2)
    G = J('__map3d.pf.gr()'); rd = [g for g in G if g[2]]; s0 = J('window.__s0'); c = min(G, key=lambda g: abs(g[0] - s0))
    ok('도로 구간 땅 = 도로 면 (+1.5 m) · 폭 ≈ 도로 + 사면', c[2] and abs(c[1] - J('window.__g0') - 1.5) < .15 and 8 <= rd[-1][0] - rd[0][0] <= 18, ('%.2f' % (c[1] - J('window.__g0')), '%.1f m' % (rd[-1][0] - rd[0][0])))
    z = J("(() => { const o = __map3d.gd.solve().B[0]; return __map3d.pf.gr().filter((g) => g[2]).map((g) => { const T = __map3d.T(), q = window.RV_ROAD.surfAt(o, g[3] + T[0], g[4] + T[1]); return q && q.kind < 2 ? Math.abs(q.z - (g[1] + T[2] + (window.RV_MAPPING.origin[2] || 0))) : 0; }); })()")
    ok('도로 면 높이와 5 cm 안', max(z) < .05, '%.3f' % max(z))
    x, y = J('__map3d.pf.px(%f)' % s0)
    for _ in range(9):
        ed.call('Input.dispatchMouseEvent', {'type': 'mouseWheel', 'x': x, 'y': y, 'deltaX': 0, 'deltaY': -120}); ed.pump(.1)
    ed.pump(.6); ed.screenshot(os.path.join(out, 'pf_onroad.png'))
    J("(() => { const m = __map3d; m.pf.close(); m.gd.del(0); })()"); ed.pump(.4)
    # 라벨: 꺾인 관 + 가시설 (시험 관 하나 · 손으로 정한 꺾임 23° · 47° · 8° (긴 직선 = 이음에서 받음) · 92° → 45 둘)
    J("""(() => { const P = window.RV_PIPES, L = __map3d.lines()[0], a = [0, 23, 70, 78, 170].map((d) => d * Math.PI / 180), p = [[L.pts[0] - 40, L.pts[1] + 20, 35]]; a.forEach((t, i) => { const q = p[p.length - 1]; p.push([q[0] + 30 * Math.cos(t), q[1] + 30 * Math.sin(t), i === 2 ? 30 : 35]); });
      P.lines.push({ layer: 0, label: '', dia: 0.3, mat: 'ci', hasZ: true, pts: p, ctrl: [0, 1, 2, 3, 4, 5], g: p.map(() => 38), shore: [{ a: 20, b: 55, t: 'hpile' }, { a: 90, b: 120, t: 'sheet' }] }); __map3d.rebuildPipes(); __map3d.pf.open('pipe', P.lines.length - 1); })()"""); ed.pump(1)
    B = J('__map3d.pf.bends()'); Hz = [(b['i'], b['t2']) for b in B if not b['vert']]; Vt = [(b['i'], b['t2']) for b in B if b['vert']]
    ok('수평곡관 = 22+1/2 · 45 · (8° 없음) · 45 둘', Hz == [(1, 'D=300x22+1/2°'), (2, 'D=300x45°'), (4, 'D=300x45°X2EA')], Hz)
    ok('수직곡관 = 꺾인 곳에', len(Vt) >= 1 and all('D=300x' in t for _, t in Vt), Vt)
    ed.screenshot(os.path.join(out, 'pf_label.png')); J('__map3d.pf.close()')
    # 도로
    p = J("(() => { const m = __map3d, L = m.lines()[0], k = Math.floor(L.pts.length / 6) * 3, T = m.T(), o = window.RV_MAPPING.origin, a = Array.isArray(o) ? o : [o.E, o.N]; return [L.pts[k] + T[0] + a[0] - 45, L.pts[k + 1] + T[1] + a[1] + 25]; })()")
    J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f],[%f,%f]] })" % (p[0] - 40, p[1], p[0], p[1] + 4, p[0] + 35, p[1] - 6)); ed.pump(.6)
    J("__map3d.gd.pick(__map3d.gd.sites().length - 1, true)"); J("(() => { __map3d.V.d = 90; __map3d.redraw(); })()"); ed.pump(1)
    a = J('__map3d.gd.axisScr(20)'); rclick(a[0], a[1] + cv[1])
    ok('도로 위 오른쪽 메뉴 = «종단 보기»', menu('rProf')); ed.pump(.5)
    s = lambda: J('(() => { const L = __map3d.gd.sites(); return L[L.length - 1]; })()')   # noqa: E731
    nd = J('__map3d.pf.nd()'); ok('도로 절점 셋 · 땅 없음 (도로만)', len(nd) == 3 and nd[0][4] is None, len(nd))
    inp.dblclick(*J('__map3d.pf.px(15)')); ed.pump(.5); ok('두 번 누르기 → 도로 점 +1', len(s()['pts']) == 4 and len(J('__map3d.pf.nd()')) == 4, len(s()['pts']))
    q = J('__map3d.pf.nd()')[1]; inp.drag((q[0], q[1]), (q[0], q[1] - 45)); ed.pump(.6); q2 = J('__map3d.pf.nd()')[1]; S = s()
    ok('점 위로 끌기 → 도로 높이 올라감', S['pf'] == 'points' and q2[3] > q[3] + .1 and S['zs'][1] > q[3] + .2, '%.2f → %.2f (점 %.2f)' % (q[3], q2[3], S['zs'][1]))
    ed.pump(1); ed.screenshot(os.path.join(out, 'pf_road.png'))
    n = lambda: J("document.querySelectorAll('#gdSet input[id^=rd_zs]').length")   # noqa: E731
    ok('점 높이 = 처음엔 접힘', n() == 0 and '4개' in (J("(document.getElementById('rd_zsT') || {}).textContent") or ''), J("(document.getElementById('rd_zsT') || {}).textContent"))
    J("document.getElementById('rd_zsT').click()"); ed.pump(.4); a1 = n(); ed.screenshot(os.path.join(out, 'pf_zs.png')); J("document.getElementById('rd_zsT').click()"); ed.pump(.4); ok('누르면 펼침 · 다시 누르면 접힘', a1 == 4 and n() == 0, (a1, n()))
    inp.key('Escape', 'Escape', 27); ok('Esc = 닫힘', J("document.getElementById('pfDlg').hidden"))
    e = J('JSON.stringify(window.__errs)'); ok('오류 없음', e == '[]' and not ed.exceptions, (e, [str(x)[:300] for x in ed.exceptions][:2]))
print('== %d 실패' % len(bad), bad); sys.exit(1 if bad else 0)
