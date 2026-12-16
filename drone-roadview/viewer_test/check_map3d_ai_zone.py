"""AI 부대공 = 임시점용 안만 (JACK 1216): 값 · 수량을 5 cm 격자로 따로 센 넓이와 견줌 (밸브실 자리와 관로 띠가 겹친 곳을 두 번 안 세는지).
    python -X utf8 viewer_test/check_map3d_ai_zone.py <3D 매핑 프로젝트 시험 사본> <그림 폴더> [견줄 옛 map3d.js]"""
import os
import pathlib
import shutil
import sys

import cv2
import numpy as np

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'viewer_test'))
from cdp import Edge  # noqa: E402

proj = pathlib.Path(sys.argv[1]).resolve(); out = sys.argv[2]; os.makedirs(out, exist_ok=True)
old = sys.argv[3] if len(sys.argv) > 3 else None
shutil.copy2(ROOT / 'viewer' / 'map3d.html', proj / 'index.html')
for fn in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(ROOT / 'viewer' / fn, proj / 'viewer' / fn)
if old:
    shutil.copy2(old, proj / 'viewer' / 'map3d.js')
bad = []


def ok(name, v, note=''):
    print('통과' if v else '실패', name, ' ·', note)
    if not v:
        bad.append(name)


with Edge(os.path.join(os.environ['TEMP'], 'dh_aizone_prof'), size=(1400, 880), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js
    ed.goto((proj / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
    J("window.__errs = []; window.addEventListener('error', (e) => __errs.push(String(e.message) + ' @' + e.lineno));")
    J("""(() => { const m = __map3d, L = m.lines().slice().sort((a, b) => b.len - a.len)[0]; m.trSet({ on: true }); m.setMode('trench');
      document.documentElement.classList.add('shot'); m.vc.add(L.src, L.len * 0.3); m.vc.set(0, { dig: 'vert', shore: 'hpile', shape: 'rect' }); })()""")
    ed.pump(1.5)
    polys = J('__map3d.ai.zonePolys()')
    P = [np.array(p, float) for p in polys]; A = np.concatenate(P); lo = A.min(0) - 5; hi = A.max(0) + 5
    o = J('[window.RV_MAPPING.origin].map((o) => Array.isArray(o) ? o : [o.E, o.N, o.H || 0])[0]')
    # 영역을 3 m 넓게 덮는 아스팔트 하나 + 가로지르는 연석 하나 + 영역 밖 연석 하나
    feats = [{'id': 'a', 'cls': 'asphalt', 'kind': 'area', 'status': 'ok', 'conf': .9, 'attrs': {},
              'pts': [[float(x - o[0]), float(y - o[1]), None] for x, y in ((lo[0], lo[1]), (hi[0], lo[1]), (hi[0], hi[1]), (lo[0], hi[1]))]}]
    J('__map3d.ai.set({ version: 1, origin: %s, features: %s })' % (o, str(feats).replace('None', 'null')))
    ed.pump(1)
    c = 0.05; W, H = np.ceil((hi - lo) / c).astype(int)
    m = np.zeros((H, W), np.uint8); s = 0.0
    for p in P:
        q = ((p - lo) / c * 256).round().astype(np.int32)
        one = np.zeros_like(m); cv2.fillPoly(one, [q], 1, cv2.LINE_8, 8); m |= one
        x, y = p[:, 0] - lo[0], p[:, 1] - lo[1]; s += abs(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))) / 2
    per = sum(cv2.arcLength(k, True) for k in cv2.findContours(m, cv2.RETR_LIST, cv2.CHAIN_APPROX_NONE)[0])
    true = float(m.sum()) * c * c - per * c * c / 2                 # 테두리 칸은 절반만 안 → 반 칸 뺌
    q = J('(() => { const q = __map3d.ai.qty(); let a = 0; for (const k in q) if (k !== "un") a += q[k].bd_asphalt || 0; return a; })()')
    ok('아스팔트 수량 = 격자로 센 임시점용 넓이', abs(q - true) < 0.01 * true, '수량 %.1f · 격자 %.1f · 칸을 그냥 더하면 %.1f m²' % (q, true, s))
    if not old:
        f = J("__map3d.ai.feat('a')")
        ok('이름표 값 = 수량', abs(f['inMeas'] - q) < 0.05, '%.1f (항목 전체 %.0f)' % (f['inMeas'], f['meas']))
    J("""(() => { const m = __map3d; m.setMode('area'); m.tabOf('hd_ai'); const b = document.getElementById('hd_ai');
      if (b && b.getAttribute('aria-expanded') !== 'true') b.click();
      const G = m.vc.geo(0), v = m.V, T = m.T(); v.tgt = [G.e + T[0], G.n + T[1], G.g + T[2]]; v.az = 0; v.el = 70; v.d = 28; m.redraw(); })()""")
    ed.pump(2.5); ed.screenshot(os.path.join(out, 'ai_zone%s.png' % ('_old' if old else '')))
    e = J('JSON.stringify(window.__errs)'); ok('JS 오류 없음', e == '[]' and not ed.exceptions, e)
print('== %d 실패' % len(bad), bad)
