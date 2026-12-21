# -*- coding: utf-8 -*-
"""직접 그리기 → 이어 그리기 → 되돌리기 → 다시 이어 그리기 (JACK 1217 «300 그리고 600 이어 그리고 취소 뒤 300 으로 하니 안 그려짐») · 진짜 마우스와 창으로.
python -X utf8 check_map3d_extend.py <시험 사본> <그림 폴더>"""
import json, os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_ext_prof%d' % os.getpid()), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js
    ed.call('Page.enable'); ed.call('Page.addScriptToEvaluateOnNewDocument', {'source': "window.pywebview={api:new Proxy({}, {get(t,k){ if(k==='then') return undefined; return (...a)=>Promise.resolve({ok:true}); }})};"})
    ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    J("(() => { const V = __map3d.V; V.d = 90; V.el = 89; V.az = 0; __map3d.redraw(); })()"); ed.pump(1.5)

    def click(x, y):
        ed.call('Input.dispatchMouseEvent', {'type': 'mouseMoved', 'x': x, 'y': y}); ed.pump(.15)
        for t in ('mousePressed', 'mouseReleased'):
            ed.call('Input.dispatchMouseEvent', {'type': t, 'x': x, 'y': y, 'button': 'left', 'clickCount': 1})
        ed.pump(.5)

    def key(k, code, vk, mod=0):
        for t in ('rawKeyDown', 'keyUp'):
            ed.call('Input.dispatchKeyEvent', {'type': t, 'key': k, 'code': code, 'windowsVirtualKeyCode': vk, 'modifiers': mod})
        ed.pump(.5)

    def draw(pts, mm):
        J("__map3d.tabGo && 0"); J("(() => { const b = document.getElementById('bNew') || document.querySelector('[data-ms=pipe]'); b.click(); })()"); ed.pump(.4)
        for p in pts:
            click(*p)
        key('Enter', 'Enter', 13)
        J("(() => { const i = document.getElementById('npDia'); i.value = '%d'; })()" % mm); J("document.getElementById('npGo').click()"); ed.pump(.8)
    LN = "JSON.stringify(__map3d.lines().map((L) => [L.src, Math.round(L.dia * 1000), +L.len.toFixed(1)]))"
    L = lambda: json.loads(J(LN))  # noqa: E731
    a0 = L(); y0 = 640; A, B, C, D = (250, y0), (400, y0), (550, y0 + 40), (560, y0 - 60)
    draw([A, B], 300); a1 = L(); ok('① 300 직접 그리기', len(a1) == len(a0) + 1 and a1[-1][1] == 300, a1)
    s = a1[-1][0]; len300 = a1[-1][2]
    draw([B, C], 600); a2 = L(); ok('② 끝점에서 600 이어 그리기 = 새 관', len(a2) == len(a1) + 1 and a2[-1][1] == 600, a2); ed.screenshot(out + '/ext2.png')
    key('z', 'KeyZ', 90, 2); a3 = L(); ok('③ 되돌리기 = 600 사라짐', a3 == a1, a3)
    draw([B, C], 300); a4 = L(); g = [q for q in a4 if q[0] == s][0]
    ok('④ 같은 자리에 300 이어 그리기 = 그 관이 늘어남', g[2] > len300 + 3 and len(a4) == len(a1), a4); ed.screenshot(out + '/ext4.png')
    key('z', 'KeyZ', 90, 2); ok('⑤ 되돌리기 = 처음 300', L() == a1, L())
    key('y', 'KeyY', 89, 2); ok('⑥ 다시 하기', L() == a4, L())
    draw([A, (150, y0 - 60)], 300); a5 = L(); g5 = [q for q in a5 if q[0] == s][0]; ok('⑦ 시작점 쪽으로 이어 그리기', g5[2] > g[2] + 3, a5)
    key('z', 'KeyZ', 90, 2); key('z', 'KeyZ', 90, 2); key('z', 'KeyZ', 90, 2); ok('⑧ 모두 되돌리기 = 처음', L() == a0, L())
    # 창에서 취소 = 그린 것도 버림 (예전 그대로)
    J("(document.getElementById('bNew') || document.querySelector('[data-ms=pipe]')).click()"); ed.pump(.3); click(*A); click(*B); key('Enter', 'Enter', 13); J("document.activeElement && document.activeElement.blur()"); key('Escape', 'Escape', 27)
    ok('⑨ 창에서 Esc = 안 넣음', L() == a0 and not J("__map3d.MS.kind"), J("__map3d.MS.kind")); ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
