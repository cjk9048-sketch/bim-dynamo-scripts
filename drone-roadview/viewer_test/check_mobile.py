# -*- coding: utf-8 -*-
"""휴대폰 · 태블릿 보기 시험 — python -X utf8 check_mobile.py <프로젝트 사본> <그림 폴더>
사본의 viewer 를 작업본으로 바꾼 뒤 390×844 · 844×390 · 820×1180 으로 열어 단추마다 화면 · 화면 밖 넘침 · 예외를 봄."""
import os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]
os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)
BAD = []
OUTSIDE = """(() => { const W = innerWidth, H = innerHeight, r = []; for (const e of document.querySelectorAll('button, .dlg, #side, #mBar, .card, #toast, select, input')) {
  const s = getComputedStyle(e), b = e.getBoundingClientRect(); if (s.display === 'none' || s.visibility === 'hidden' || b.width < 2 || b.height < 2 || !e.offsetParent && s.position !== 'fixed') continue;
  if (b.left < -2 || b.right > W + 2) r.push((e.id || e.className || e.tagName) + ' ' + Math.round(b.left) + '~' + Math.round(b.right)); } return JSON.stringify(r.slice(0, 12)); })()"""


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + ('  · %s' % (i,) if i != '' else ''), flush=True)
    if not c:
        BAD.append(n)


for nm, w, h in (('폰세로', 390, 844), ('폰가로', 844, 390), ('태블릿', 820, 1180), ('태블릿가로', 1180, 820)):
    with Edge(os.path.join(os.environ['TEMP'], 'dh_mob_prof'), size=(w, h), extra=['--allow-file-access-from-files']) as ed:
        J = ed.js
        ed.call('Emulation.setDeviceMetricsOverride', {'width': w, 'height': h, 'deviceScaleFactor': 2 if w < 820 or h < 600 else 1, 'mobile': True, 'screenWidth': w, 'screenHeight': h})
        ed.call('Emulation.setTouchEmulationEnabled', {'enabled': True, 'maxTouchPoints': 5})
        ed.goto((T / 'index.html').as_uri())
        ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(3)
        dev = J('window.RV_DEV'); ok(nm + ' 기기 판정', dev == ('tab' if nm.startswith('태블릿') else 'mob'), dev)
        ed.screenshot('%s/%s_0.png' % (out, nm))
        ok(nm + ' 처음 화면 밖 넘침 없음', J(OUTSIDE) == '[]', J(OUTSIDE))
        n = J("document.querySelectorAll('#mBar button').length") if dev == 'mob' else J("document.querySelectorAll('#sideTabs button').length")
        for i in range(n or 0):
            q = "document.querySelectorAll('%s button')[%d]" % ('#mBar' if dev == 'mob' else '#sideTabs', i)
            t = J(q + '.textContent.trim()'); vis = J(q + '.offsetParent !== null || getComputedStyle(%s).display !== "none"' % q)
            if not vis or J(q + '.hidden'):
                continue
            J(q + '.click()'); ed.pump(1.5); ed.screenshot('%s/%s_%d.png' % (out, nm, i + 1))
            ok('%s «%s» 넘침 없음' % (nm, t), J(OUTSIDE) == '[]', J(OUTSIDE))
        if dev == 'mob':                                                     # 공사비 전체 · 관 누르기 (정보 카드)
            J("document.querySelectorAll('#mBar button')[2].click()"); ed.pump(.5)
            if J("document.documentElement.dataset.mt") != 'qty':
                J("document.querySelectorAll('#mBar button')[2].click()"); ed.pump(.5)
            J("(() => { const b = [...document.querySelectorAll('#side .cat[data-cat=qty] .fb')][0]; b && b.click(); })()"); ed.pump(1); ed.screenshot('%s/%s_공사비.png' % (out, nm))
            ok(nm + ' 공사비 넘침 없음', J(OUTSIDE) == '[]', J(OUTSIDE))
            J("document.querySelectorAll('#mBar button')[2].click()"); ed.pump(.5)
            p = J("__map3d.pf.lineScr(Math.floor(__map3d.lines()[0].cum.length / 2))")
            for t in ('touchStart', 'touchEnd'):
                ed.call('Input.dispatchTouchEvent', {'type': t, 'touchPoints': [{'x': p[0], 'y': p[1]}] if t == 'touchStart' else []}); ed.pump(.12)
            ed.pump(1); ed.screenshot('%s/%s_관.png' % (out, nm)); ok(nm + ' 관 누르면 정보 카드', J("!document.getElementById('pipeCard').hidden"), p)
            ok(nm + ' 관 카드 넘침 없음', J(OUTSIDE) == '[]', J(OUTSIDE))
            sg = J("JSON.stringify(__map3d.gd.sites().map((q) => [q.el, q.pts.length]))")
            for _ in (0, 1):                                                 # 보기 전용: 두 번 두드려도 설계가 안 바뀜
                for t in ('touchStart', 'touchEnd'):
                    ed.call('Input.dispatchTouchEvent', {'type': t, 'touchPoints': [{'x': p[0], 'y': p[1]}] if t == 'touchStart' else []}); ed.pump(.06)
            ed.pump(.6); ok(nm + ' 두 번 두드려도 설계 그대로', sg == J("JSON.stringify(__map3d.gd.sites().map((q) => [q.el, q.pts.length]))"))
        else:
            for kd, id_ in (('pipe', "__map3d.lines()[0].src"), ('road', "(__map3d.gd.sites().find((q) => q.t === 'road' || q.kind === 'road' || q.road) || __map3d.gd.sites()[1]).id")):
                J("__map3d.pf.open('%s', %s)" % (kd, id_)); ed.pump(1.5); ed.screenshot('%s/%s_종단_%s.png' % (out, nm, kd))
                ok('%s 종단 %s 열림 · 넘침 없음' % (nm, kd), J("!document.getElementById('pfDlg').hidden") and J(OUTSIDE) == '[]', J(OUTSIDE))
                J("(() => { const x = document.querySelector('#pfDlg .x'); x && x.click(); })()"); ed.pump(.4)
        ok(nm + ' 예외 0', not ed.exceptions, ed.exceptions[:2])
print('%d 실패 %s' % (len(BAD), BAD))
