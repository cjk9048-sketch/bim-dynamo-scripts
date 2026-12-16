# -*- coding: utf-8 -*-
"""레이어 단추 = 껐다 켜면 (시점 그대로) 화면이 처음과 같아야 함 (JACK 1216 «껐다 켜도 안 나타나»).
python -X utf8 check_map3d_layers.py <시험 사본> <그림 폴더>  (관로 · 지장물 · 부지 · 도로가 든 프로젝트)"""
import os, pathlib, shutil, sys
import numpy as np
from PIL import Image
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_lay_prof'), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    J("(() => { const v = __map3d.V, L = __map3d.lines()[0], k = Math.floor(L.pts.length / 6); __map3d.catSet('grade', true); v.tgt = [L.pts[k*3], L.pts[k*3+1], v.tgt[2]]; v.d = 60; v.el = 55; __map3d.redraw(); })()"); ed.pump(3)

    def shot():
        ed.pump(1.3); p = out + '/_lay.png'; ed.screenshot(p); return np.asarray(Image.open(p).convert('RGB'), float)[60:780, 10:1180]

    def two(nm, i, other=None, want=40):
        if J("(() => { const b = document.getElementById('%s'); return !b || b.hidden; })()" % i):
            print('없음 ' + nm); return
        a = shot(); J("document.getElementById('%s').click()" % i); b = shot(); J("document.getElementById('%s').click()" % (other or i)); c = shot()
        n1, n2 = int((np.abs(a - b).max(2) > 24).sum()), int((np.abs(a - c).max(2) > 24).sum())
        ok(nm + ' 껐다 켜기 = 처음 화면', n2 < 60, '바뀐 화소 %d → 되돌린 뒤 차이 %d' % (n1, n2)); ok(nm + ' 누르면 화면이 바뀜', n1 > want, n1)

    J("if (!document.getElementById('mSurf').classList.contains('on')) document.getElementById('mSurf').click()")
    for x in ('관로', '지장물', '이름표'):
        two(x, {'관로': 'tgPipes', '지장물': 'tgObst', '이름표': 'tgLbl'}[x])
    two('임시점용', 'lgTmp'); two('영구점용', 'lgPerm'); two('터파기 ↔ 영역', 'mDepth', 'mSurf'); two('투시', 'bXray'); two('DTM', 'bDtm'); two('DSM', 'bDsm'); two('부지정지 보이기', 'gdShow')
    # 지장물 없이 (땅 위 그림이 하나도 없게 되는 길 · 이번 오류)
    J("document.getElementById('tgObst').hidden || (document.getElementById('tgObst').classList.contains('on') && document.getElementById('tgObst').click())"); two('관로 (지장물 끔)', 'tgPipes')
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
