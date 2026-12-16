# -*- coding: utf-8 -*-
"""Esc = 고른 도로 · 부지 풀기 (JACK 1216). python -X utf8 check_map3d_esc.py <시험 사본> <그림 폴더>  (도로 · 부지가 든 프로젝트)"""
import os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_esc_prof'), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js
    ed.call('Page.enable'); ed.call('Page.addScriptToEvaluateOnNewDocument', {'source': "window.pywebview={api:new Proxy({}, {get(t,k){ if(k==='then') return undefined; return (...a)=>Promise.resolve({ok:true}); }})};"})
    ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)

    def esc():
        for t in ('keyDown', 'keyUp'):
            ed.call('Input.dispatchKeyEvent', {'type': t, 'key': 'Escape', 'code': 'Escape', 'windowsVirtualKeyCode': 27})
        ed.pump(.5)

    def click(x, y):
        for t in ('mousePressed', 'mouseReleased'):
            ed.call('Input.dispatchMouseEvent', {'type': t, 'x': x, 'y': y, 'button': 'left', 'clickCount': 1})
        ed.pump(.8)
    sel = lambda: J("__map3d.gd.sel()")  # noqa: E731
    kinds = J("JSON.stringify(__map3d.gd.sites().map((s) => s.kind || 'site'))"); print('든 것', kinds)
    road = J("__map3d.gd.sites().findIndex((s) => s.kind === 'road')"); site = J("__map3d.gd.sites().findIndex((s) => s.kind !== 'road')"); n0 = J("__map3d.gd.sites().length")
    J("__map3d.catSet('grade', true)"); ed.pump(.5)
    J("__map3d.gd.node(%d, 0)" % road); ed.pump(.5); ed.screenshot(out + '/esc0.png')
    esc(); ok('점 고름 → Esc 한 번 = 점만 풀림', sel() == road, sel()); esc(); ok('Esc 두 번 = 도로 풀림', sel() == -1, sel()); ed.screenshot(out + '/esc1.png')
    esc(); ok('더 눌러도 그대로 · 지워지지 않음', sel() == -1 and J("__map3d.gd.sites().length") == n0, n0)
    J("__map3d.gd.node(%d, -1)" % site); ed.pump(.4); esc(); ok('부지도 풀림', sel() == -1, sel())
    J("__map3d.catSet('view', true)"); J("__map3d.gd.node(%d, -1)" % road); ed.pump(.4); esc(); ok('보기 탭에서도 풀림', sel() == -1, sel())
    # 진짜 마우스로 다시 고르기 + 폭 칸에 커서가 있던 뒤
    J("__map3d.catSet('grade', true)"); J("__map3d.gd.node(%d, -1)" % road); ed.pump(.6)
    q = J("JSON.stringify(__map3d.gd.roadHandles())"); print('점 자리', str(q)[:200])
    import json
    h = json.loads(q); g = lambda p: (p[0], p[1]) if isinstance(p, list) else (p['x'], p['y'])  # noqa: E731
    a, b = g(h[0]), g(h[1]); m = (a[0] * .6 + b[0] * .4, a[1] * .6 + b[1] * .4)
    J("(() => { const i = document.querySelector('#gdSet input[type=number], #gdSet input'); if (i) i.focus(); })()"); ed.pump(.2); print('커서', J("document.activeElement.tagName"))
    esc(); ok('숫자 칸에 커서가 있어도 Esc = 풀림', sel() == -1, [sel(), J("document.activeElement.tagName")])
    J("__map3d.gd.node(-1, -1)"); click(*m); ok('마우스로 도로 다시 고름', sel() >= 0, [sel(), m, J("document.activeElement.tagName")]); esc(); esc(); ok('그 뒤 Esc = 풀림', sel() == -1, sel())
    J("__map3d.catSet('grade', true); document.getElementById('gdDraw').scrollIntoView({block: 'center'})"); ed.pump(.6); ed.screenshot(out + '/name.png')
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
