# -*- coding: utf-8 -*-
"""관 중심 맞춤 · 직각 분기 · 분기관 · 가시설 폭 (JACK 1216) — python -X utf8 check_map3d_tee.py <시험 사본> <그림 폴더>"""
import json, os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_tee_prof'), size=(1600, 950), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    m = J("(() => { const L = __map3d.lines()[0], k = Math.floor(L.pts.length / 6); window.__L0 = L.src; return [L.pts[k*3], L.pts[k*3+1], L.pts[k*3+3] - L.pts[k*3], L.pts[k*3+4] - L.pts[k*3+1], L.dia, L.src]; })()")
    ln = (m[2] ** 2 + m[3] ** 2) ** .5; t = (m[2] / ln, m[3] / ln); n = (-t[1], t[0]); J0 = (m[0] + m[2] * .4, m[1] + m[3] * .4)
    # 비스듬한 분기 (본관과 35°) · 가는 관 D150
    far = [J0[0] + t[0] * 12 + n[0] * 8.4, J0[1] + t[1] * 12 + n[1] * 8.4]
    b = J("__map3d.tee.draw(%s, 150, 'ci')" % json.dumps([[J0[0], J0[1], m[5], 'mid'], far + [None, '']])); ed.pump(1)
    q = J("__map3d.tee.info(%d)" % b)
    ok('분기 점 = 관 중심 같음', abs(q['z0'] - q['zq']) < 0.002, (q['z0'], q['zq']))
    d = (q['p'][1][0] - q['p'][0][0], q['p'][1][1] - q['p'][0][1]); l = (d[0] ** 2 + d[1] ** 2) ** .5
    ok('본관에서 직각으로 나옴', abs(d[0] * t[0] + d[1] * t[1]) / l < 0.02, '%.4f · 나온 길이 %.2f m' % (abs(d[0] * t[0] + d[1] * t[1]) / l, l))
    ok('점 하나 늘어남 (직각 → 사선)', len(q['p']) == 3, len(q['p']))
    ok('분기관 모형 하나', len(q['tees']) >= 1, q['tees'])
    cov = J("__map3d.tee.cover()"); J("__map3d.tee.cover(%f)" % (cov + .5)); ed.pump(.5); q2 = J("__map3d.tee.info(%d)" % b)
    ok('평균매설깊이를 바꿔도 중심 같음', abs(q2['z0'] - q2['zq']) < 0.002, (q2['z0'], q2['zq'])); J("__map3d.tee.cover(%f)" % cov); ed.pump(.3)
    # 끝에서 굵은 관으로 이어 그림 = 중심 맞춤
    e = J("(() => { const L = __map3d.lines().find((q) => q.src === %d), c = L.pts.length / 3 - 1; return [L.pts[c*3], L.pts[c*3+1], L.pts[c*3] - L.pts[c*3-3], L.pts[c*3+1] - L.pts[c*3-2]]; })()" % b)
    c = J("__map3d.tee.draw(%s, 400, 'ci')" % json.dumps([[e[0], e[1], b, 'end'], [e[0] + e[2] * 3, e[1] + e[3] * 3, None, '']])); ed.pump(1); q3 = J("__map3d.tee.info(%d)" % c)
    ok('관경이 다른 이어 그리기 = 중심 같음', abs(q3['z0'] - q3['zq']) < 0.002, (q3['z0'], q3['zq']))
    # 본관을 깊게 (깊이 직접 정함) → 분기한 관도 따라감
    J("__map3d.tee.deep(%d, -0.6)" % m[5]); ed.pump(.8); q4 = J("__map3d.tee.info(%d)" % b)
    ok('본관 깊이를 바꾸면 분기 관도 따라감', abs(q4['z0'] - q4['zq']) < 0.002 and q4['zq'] < q['zq'] - .3, (q['zq'], q4['zq'], q4['z0']))
    for nm, dd, el, az in (('위', 9, 62, 20), ('비스듬', 6, 35, 60)):
        J("(() => { const d = document.getElementById('mDepth'); if (!d.classList.contains('on')) d.click(); const q = __map3d.tee.info(%d), v = __map3d.V; v.tgt = q.w; v.d = %f; v.el = %f; v.az = %f; __map3d.redraw(); })()" % (b, dd, el, az)); ed.pump(2.5); ed.screenshot('%s/tee_%s.png' % (out, nm))
    J("__map3d.pf.open('pipe', %d)" % m[5]); ed.pump(1); ed.screenshot(out + '/tee_종단.png'); J("document.querySelector('#pfDlg .dlgHead button').click()")
    # 가시설 폭 체크
    J("__map3d.catSet('shore', true)"); ed.pump(1)
    if J("document.querySelectorAll('#shList .shRow').length"):
        J("document.querySelector('#shList .shRow .shGo').click()"); ed.pump(.6)
        w0 = J("[document.getElementById('sh_w').disabled, document.getElementById('sh_w').value]"); ok('폭 = 자동 값이 보이고 잠김', w0[0] and float(w0[1]) > 0, w0)
        J("document.querySelector('#shList .shW input').click()"); ed.pump(.6)
        ok('체크 = 폭 칸 열림', J("!document.getElementById('sh_w').disabled"))
        J("(() => { const i = document.getElementById('sh_w'); i.value = '2.5'; i.dispatchEvent(new Event('change')); })()"); ed.pump(.8)
        ok('직접 넣은 폭이 기록됨', J("__map3d.lines().some((L) => L.shore.some((q) => q.w === 2.5))")); ed.screenshot(out + '/tee_폭.png')
        J("document.querySelector('#shList .shW input').click()"); ed.pump(.6); w1 = J("[document.getElementById('sh_w').disabled, document.getElementById('sh_w').value]")
        ok('체크 끔 = 자동으로 돌아감', w1 == w0, w1)
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
