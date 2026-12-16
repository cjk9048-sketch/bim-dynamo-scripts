# -*- coding: utf-8 -*-
"""1216 검토에서 고친 것: 이어 붙이기 되돌리기 · 점 둘 도로 Del · AI 테두리 그리기 시간 (긴 관로).
python -X utf8 check_map3d_review1216.py <3D 매핑 프로젝트 시험 사본>"""
import os, pathlib, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
import shutil
T = pathlib.Path(sys.argv[1]); BAD = []
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_rev_prof'), size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    J("(() => { for (let i = __map3d.gd.sites().length - 1; i >= 0; i--) __map3d.gd.del(i); })()")
    o = J("(() => { const o = window.RV_MAPPING.origin, a = Array.isArray(o) ? o : [o.E, o.N, o.H], m = window.RV_MAPPING.bbox; return [(m[0]+m[2])/2, (m[1]+m[3])/2, a[0], a[1], a[2]]; })()"); x, y = o[0], o[1]
    A, B = [[x - 30, y], [x, y]], [[x, y], [x + 30, y + 4]]
    J("__map3d.gd.addRoad({ pts: %s, lanes: 2 })" % A); J("__map3d.gd.addRoad({ pts: %s, lanes: 4 })" % B); ed.pump(.5)
    s0 = J("JSON.stringify(__map3d.gd.sites().map((s) => [s.pts.length, s.lanes, s.id]))")
    J("__map3d.gd.join(1)"); ed.pump(.5); n1 = J("__map3d.gd.sites().length")
    ok('끝이 맞닿은 두 도로 = 하나로', n1 == 1, n1)
    J("__map3d.gd.joinBack()"); ed.pump(.5); s1 = J("JSON.stringify(__map3d.gd.sites().map((s) => [s.pts.length, s.lanes, s.id]))")
    ok('되돌리기 = 두 도로 · 차로 수 그대로', s0 == s1, (s0, s1))
    J("__map3d.gd.node(0, -1)"); ed.pump(.6); J("__map3d.gd.node(0, 0)"); ed.pump(.1)
    J("window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Delete', bubbles: true }))"); ed.pump(.4)
    ok('점 둘 도로 · 점 고르고 Del = 도로가 안 지워짐', J("__map3d.gd.sites().length") == 2, J("document.getElementById('toast').textContent"))
    # 이름표 레이어를 꺼도 고른 도로의 중심선 · 점은 보임 (JACK 1216 «노드랑 중심선이 안 보여»)
    CNT = "(() => { const c = document.getElementById('ov'), d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data; let n = 0; for (let i = 3; i < d.length; i += 4) if (d[i]) n++; return n; })()"
    J("(() => { const v = __map3d.V; v.tgt = [%f, %f, %f]; v.d = 70; v.el = 60; __map3d.redraw(); })()" % (x - o[2], y - o[3], 0)); J("(() => { const b = document.getElementById('tgLbl'); if (b.classList.contains('on')) b.click(); const p = document.getElementById('tgPipe') || {}; })()")
    J("__map3d.gd.node(-1, -1)"); ed.pump(.8); c0 = J(CNT); J("__map3d.gd.node(0, -1)"); ed.pump(.8); c1 = J(CNT)
    ok('이름표 끔 + 도로 고름 = 중심선 · 점이 그려짐', c1 > c0 + 300, (c0, c1))
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
