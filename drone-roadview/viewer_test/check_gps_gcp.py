# -*- coding: utf-8 -*-
"""일반 드론 결과 (높이 자동 맞춤) + GCP 보정 · 없애기 · 화면 딱지 (JACK 1217).
python -X utf8 check_gps_gcp.py <일반 드론 매핑 결과 (work 있음)> <그림 폴더> [--rerun = 다시 만들기까지 (몇 분)]"""
import json, os, pathlib, shutil, sys, tempfile, time
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R)); sys.path.insert(0, str(R / 'viewer_test'))
from roadview import app as A  # noqa: E402
SRC, out = pathlib.Path(sys.argv[1]), sys.argv[2]; os.makedirs(out, exist_ok=True); BAD = []


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (str(i)[:230],), flush=True); c or BAD.append(n)


js = lambda p: json.loads((p / 'data/mapping.js').read_text(encoding='utf-8').split('=', 1)[1].strip().rstrip(';'))  # noqa: E731
gj = lambda p: json.loads((p / 'data/gcp.json').read_text(encoding='utf-8'))  # noqa: E731
near = lambda a, b, e=0.06: all(abs(x - y) < e for x, y in zip(a, b))  # noqa: E731


def geo(p):
    """결과물에 실제로 걸린 자리 → [3D 모델 범위 E0, N0, E1, N1 (원점 더함), 땅 높이 가운데값, 정사 왼쪽 위 E, N]"""
    import numpy as np
    from PIL import Image
    Image.MAX_IMAGE_PIXELS = None
    o = js(p)['origin']; q = json.loads((p / 'data/mesh.json').read_text(encoding='utf-8')); mo = q.get('origin') or o
    z = np.asarray(Image.open(p / '결과물/DTM.tif'), float); w = (p / '결과물/정사영상.tfw').read_text().split()
    return [q['min'][0] + mo[0], q['min'][1] + mo[1], q['max'][0] + mo[0], q['max'][1] + mo[1], float(np.median(z[z > -9000])), float(w[4]), float(w[5])]


def api(p):
    a = A.Api(); a._project = str(p); return a


T = pathlib.Path(tempfile.mkdtemp(prefix='rv_gg_', dir=str(SRC.parent))); p = T / '이동만'; shutil.copytree(SRC, p, ignore=shutil.ignore_patterns('work'))
m0, g0 = js(p), gj(p); dz = g0['t'][2]; a = api(p)
ok('처음 = 자동 높이만 (점 0)', g0['n'] == 0 and g0.get('auto') and m0['gps']['mode'] == 'gps', g0)
r = a.gcp_apply({'s': 1.0, 'rot_deg': 0.0, 'd': [1.5, -2.0, 0.7], 'n': 3, 'rms0': 2.5, 'rms1': 0.02}); m1 = js(p); g1 = gj(p)
ok('GCP (이동만) = 자동 높이 위에 더해짐', r['ok'] and near(g1['t'], [1.5, -2.0, dz + 0.7]) and g1['n'] == 3 and g1.get('auto') and near(m1['origin'], [m0['origin'][0] + 1.5, m0['origin'][1] - 2.0, m0['origin'][2] + 0.7]), g1['t'])
t = (p / '결과물/정보.txt').read_text(encoding='utf-8'); ok('정보.txt = GCP 줄 · 일반 GPS 경고 없음', 'GCP 보정: 점 3개' in t and '⚠ 일반 GPS' not in t and '높이 자동 맞춤' not in t)
r = a.gcp_clear(); m2 = js(p); g2 = gj(p)
ok('보정 없애기 = 자동 높이로 되돌아감 (원래 높이로 떨어지지 않음)', r['ok'] and near(g2['t'], [0, 0, dz]) and g2['n'] == 0 and near(m2['origin'], m0['origin']), m2['origin'])
t = (p / '결과물/정보.txt').read_text(encoding='utf-8'); ok('정보.txt = 경고 · 자동 높이 다시', '⚠ 일반 GPS' in t and '높이 자동 맞춤' in t and 'GCP 보정: 점' not in t)
r = a.gcp_clear(); ok('또 없애기 = 할 것 없음', r['ok'] and near(gj(p)['t'], [0, 0, dz]), r)
if '--rerun' in sys.argv:                                    # 중간 파일이 있는 프로젝트 = 회전 · 배율까지 → 결과물 단계 다시
    q = T / '다시'; shutil.copytree(SRC, q); b = api(q)

    def wait(r, nm):
        ok(nm + ' 시작', r.get('ok') and r.get('job'), r); t0 = time.time()
        while r.get('job') and time.time() - t0 < 900:
            s = b.job(r['job'])
            if s.get('state') != 'run':
                return s
            time.sleep(2)
        return {}
    piv = m0['origin']; s = wait(b.gcp_apply({'s': 1.0005, 'rot_deg': 0.2, 'pivot': piv, 'd': [1.5, -2.0, 0.7], 'n': 4, 'rms0': 2.5, 'rms1': 0.03}), 'GCP 다시 만들기 (회전 · 배율)')
    import math
    k0 = geo(SRC); k3 = geo(q); m3, g3 = js(q), gj(q); th = math.radians(0.2)
    fw = lambda E, N: (piv[0] + 1.0005 * (math.cos(th) * (E - piv[0]) - math.sin(th) * (N - piv[1])) + 1.5, piv[1] + 1.0005 * (math.sin(th) * (E - piv[0]) + math.cos(th) * (N - piv[1])) - 2.0)  # noqa: E731
    c0, c3 = [(k0[0] + k0[2]) / 2, (k0[1] + k0[3]) / 2], [(k3[0] + k3[2]) / 2, (k3[1] + k3[3]) / 2]; w = fw(*c0)
    ok('끝까지 · 점 수', s.get('state') == 'done' and m3['gcp']['n'] == 4 and g3.get('auto'), m3['gcp'])
    ok('3D 모델이 실제로 옮겨짐 (가운데 0.5 m 안)', abs(c3[0] - w[0]) < .5 and abs(c3[1] - w[1]) < .5, [[round(v, 2) for v in c0], [round(v, 2) for v in c3], [round(v, 2) for v in w]])
    ok('땅 높이 +0.7 m (DTM)', abs(k3[4] - k0[4] - 0.7) < 0.1, [round(k0[4], 2), round(k3[4], 2)])
    s = wait(b.gcp_clear(), '보정 없애기 다시 만들기'); k4, g4 = geo(q), gj(q); ok('자동 높이로 되돌아감', g4['n'] == 0 and near(g4['t'], [0, 0, dz], 0.1) and near(k4[:5], k0[:5], 0.1), [round(v, 2) for v in k4])
from cdp import Edge  # noqa: E402
for f in ('map3d.js', 'road.js', 'river.js', 'cost.js'):
    shutil.copy2(R / 'viewer' / f, p / 'viewer' / f)
shutil.copy2(R / 'viewer/map3d.html', p / 'index.html'); base = (p / 'data/mapping.js').read_text(encoding='utf-8'); M = js(p)
with Edge(os.path.join(os.environ['TEMP'], 'dh_gg%d' % os.getpid()), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    for nm, ch, want, bad in (('자동 높이', {}, True, False), ('높이 못 맞춤', {'gps': dict(M['gps'], dz=None, why='회사 망 밖'), 'gcp': None}, True, True), ('GCP 보정 뒤', {'gcp': {'n': 3}}, False, False), ('RTK 현장', {'gps': None, 'gcp': None}, False, False)):
        (p / 'data/mapping.js').write_text('window.RV_MAPPING = ' + json.dumps(dict(M, **ch), ensure_ascii=False) + ';\n', encoding='utf-8')
        ed.goto((p / 'index.html').as_uri() + '?view=pc'); ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(1.5)
        g = ed.js("(() => { const e = document.getElementById('gpsTag'); return e ? [e.textContent, e.classList.contains('bad')] : null; })()"); ok('딱지 · ' + nm, (g is not None) == want and (not g or g[1] == bad), [g, ed.js("document.getElementById('info').textContent")])
        if nm in ('자동 높이', '높이 못 맞춤'):
            ed.screenshot(out + '/gps_%d.png' % bad)
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
shutil.rmtree(T, ignore_errors=True)
print('== %d 실패 %s' % (len(BAD), BAD))
