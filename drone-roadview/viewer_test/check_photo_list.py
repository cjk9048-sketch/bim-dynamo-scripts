# -*- coding: utf-8 -*-
"""매핑 화면 사진 목록 · 빼기 · 여러 폴더 (JACK 1217). python -X utf8 check_photo_list.py <그림 폴더> [실제 DJI 사진 폴더]"""
import glob, json, os, pathlib, shutil, sys, tempfile
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R)); sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
from roadview import app as A, mapping as M  # noqa: E402
out = sys.argv[1]; os.makedirs(out, exist_ok=True); BAD = []


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (str(i)[:200],), flush=True); c or BAD.append(n)


# ---- 모으기 (파일)
tmp = tempfile.mkdtemp(prefix='rv_pl_'); a, b, d = (os.path.join(tmp, q) for q in ('A', 'B', 'work/모은사진'))
for q, n in ((a, 5), (b, 4)):
    os.makedirs(q)
    for i in range(n):
        open(os.path.join(q, 'DJI_%04d.JPG' % i), 'wb').write(os.urandom(1000 + i) + q[-1].encode())
src = [{'path': os.path.join(a, 'DJI_%04d.JPG' % i), 'name': 'DJI_%04d.JPG' % i} for i in range(5)] + [{'path': os.path.join(b, 'DJI_%04d.JPG' % i), 'name': 'DJI_%04d_2.JPG' % i} for i in range(4)]
rd = lambda p: open(p, 'rb').read()  # noqa: E731
keep = {p: rd(p) for p in glob.glob(tmp + '/[AB]/*')}
n = M.gather_photos(src, d, lambda s: print('  ' + s)); ok('두 폴더 · 같은 이름 = 9장 모두', len(n) == 9 and all(rd(os.path.join(d, s['name'])) == rd(s['path']) for s in src), len(n))
n = M.gather_photos(src[2:7], d, lambda s: print('  ' + s)); ok('다시 = 뺀 사진은 모은 폴더에서 사라짐', sorted(f for f in os.listdir(d) if f.endswith('.JPG')) == sorted(s['name'] for s in src[2:7]))
ok('원본은 그대로', all(os.path.exists(p) and rd(p) == v for p, v in keep.items()) and len(keep) == 9)
x = os.path.join(tmp, 'X'); os.makedirs(x); open(x + '/소중한파일.txt', 'w').write('1')
for nm, f in (('다른 파일이 든 폴더는 안 건드림', lambda: M.gather_photos(src, x, print)), ('모은 폴더를 다시 원본으로 = 거절', lambda: M.gather_photos([{'path': os.path.join(d, src[2]['name']), 'name': 'a.jpg'}], d, print))):
    try:
        f(); ok(nm, False)
    except (OSError, ValueError) as ex:
        ok(nm, os.path.exists(x + '/소중한파일.txt') and len([f for f in os.listdir(d) if f.endswith('.JPG')]) == 5, ex)
api = A.Api(); real = None
if len(sys.argv) > 2:
    L = sorted(glob.glob(sys.argv[2] + '/*.JPG')); r = api.map_photo_info(L[0]); ok('부르지 않은 폴더 사진 = 거절', not r['ok'], r)
    api._map_dir_add(sys.argv[2]); real = api.map_photo_info(L[0]); ok('사진 정보 · 미리보기', real['ok'] and real['img'].startswith('data:image/jpeg') and real['time'], {k: v for k, v in real.items() if k != 'img'})
r = api.start_mapping({'folder': a, 'out': os.path.join(tmp, 'o'), 'names': ['a', 'b', 'c'], 'outputs': ['mesh'], 'sources': [{'path': 'C:/Windows/x.jpg', 'name': 'x.jpg'}] * 3}); ok('부르지 않은 경로 = 시작 거절', not r['ok'], r['msg'])
shutil.rmtree(tmp, ignore_errors=True)

# ---- 화면
MOCK = """(() => { const mk = (dir, n, la, start, rtk) => ({ ok: true, folder: dir, out: 'D:\\\\매핑_시험', photos: Array.from({ length: n }, (q, i) => ({ name: 'DJI_' + String(start + i).padStart(4, '0') + '.JPG', lat: la + Math.floor(i / 10) * 0.0004, lon: 127.1 + (i % 10) * 0.0004, look_lat: la, look_lon: 127.1, alt: 120.3, rel: 80.2, yaw: 30 * i, pitch: -60, rtk: rtk ? 50 : i % 7 === 3 ? 34 : i === 5 ? 0 : 50, std: !rtk && i === 5 ? null : !rtk && i % 7 === 3 ? [0.28, 0.21] : !rtk && i === 8 ? [0.03, 0.04] : [0.0053, 0.0100], w: 5280, h: 3956, model: 'M4E', src: 'WideCamera' })) });
 const Q = [mk('D:\\\\현장\\\\1차 촬영', 60, 36.5, 1, true), mk('D:\\\\현장\\\\2차 촬영', 25, 36.503, 50, false), mk('D:\\\\현장\\\\1차 촬영', 60, 36.5, 1, true)]; window.__started = null;
 const F = { app_info: () => ({ version: 'x', vworld: '' }), pick_mapping_folder: () => { const r = Q.shift() || null; if (r && window.__nogps) r.photos.forEach((p) => { p.rtk = 0; p.std = null; }); return r; }, map_photo_info: () => (@@), start_mapping: (p) => { window.__started = p; return { ok: false, msg: '시험' }; } };
 window.pywebview = { api: new Proxy({}, { get: (t, k) => (...a) => Promise.resolve(F[k] ? F[k](...a) : null) }) }; })();""".replace('@@', json.dumps(real or {'ok': False}))
prof = os.path.join(os.environ['TEMP'], 'dh_pl_%d' % os.getpid())
with Edge(prof, size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.call('Page.enable'); ed.call('Page.addScriptToEvaluateOnNewDocument', {'source': MOCK})
    ed.goto((R / 'roadview/app_home/index.html').resolve().as_uri()); ed.pump(1.5); J("window.dispatchEvent(new Event('pywebviewready'))"); ed.pump(1); J("RVMap.open()"); ed.pump(.5)
    vis = lambda i: J("(() => { const e = document.getElementById('%s'); return !!(e && e.offsetParent); })()" % i)  # noqa: E731
    N = lambda: J("RVMap._S.photos.length")  # noqa: E731
    click = lambda s: (J("document.querySelector(%s).click()" % json.dumps(s)), ed.pump(.5))  # noqa: E731
    ok('사진 없을 때 = 큰 단추 · 목록 단추 없음', vis('mPick') and vis('mPickFiles') and not vis('mListBtn'))
    click('#mLoad'); click('#mLoadDir'); ok('60장 · 아래 막대 = [사진 목록] · 폴더 열기 단추 없음', N() == 60 and vis('mListBtn') and not vis('mPick') and not vis('mPickFiles'), J("document.getElementById('mInfo').textContent")); ed.screenshot(out + '/pl0.png')
    click('#mLoad'); click('#mLoadDir'); ok('다른 폴더 25장 더하기 · 이름 겹침 = _2', N() == 85 and J("new Set(RVMap._S.photos.map((p) => p.name)).size") == 85 and J("RVMap._S.photos.filter((p) => p.name.includes('_2.')).length") == 11, J("document.getElementById('mInfo').textContent"))
    click('#mLoad'); click('#mLoadDir'); ok('같은 폴더 또 = 안 늘어남', N() == 85)
    click('#mInfo'); ok('아래 글 누르기 = 목록 열림 · 폴더 2묶음 · 85줄', vis('mList') and J("document.querySelectorAll('.plg').length") == 2 and J("document.querySelectorAll('.plr').length") == 85)
    click('.plr:nth-of-type(6)'); ed.pump(.6); ok('사진 누르기 = 정보 · 지도 표시', J("document.querySelectorAll('.plk').length") >= 9 and J("document.querySelectorAll('#mMap .dCur').length") == 1, J("document.querySelector('.plt').textContent")); ed.screenshot(out + '/pl1.png')
    ok('정확도 글 · 색', J("document.querySelector('.plr .pr').textContent") == '1.1 cm' and J("document.querySelectorAll('.plr .pr.a1').length") == 1 and J("document.querySelectorAll('.plr .pr.a2').length") == 4 and J("document.querySelectorAll('.plr .pr.a3').length") == 1, J("document.getElementById('mListBad').textContent"))
    click('#mListBad'); t = json.loads(J("JSON.stringify([...document.querySelectorAll('.plr .pr')].slice(0, 7).map((e) => e.textContent))")); ok('나쁜 것부터 = 없음 → 고정 안 됨 → 3 cm 초과 → 나머지', t == ['RTK 없음'] + ['35 cm'] * 4 + ['5.0 cm', '1.1 cm'], t)
    click('.plr:nth-of-type(3)'); ed.pump(.5); ed.screenshot(out + '/pl3.png'); click('#mListBad'); click('.plr:nth-of-type(6)')
    click('.plr.cur .plx1'); ok('× = 한 장 빠짐 · 다음 사진으로', N() == 84 and J("document.querySelectorAll('.plr.cur').length") == 1 and J("RVMap._S.sel.size") == 84)
    J("document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Delete', bubbles: true }))"); ed.pump(.4); ok('Delete = 또 한 장', N() == 83)
    click('#mUndo button'); ok('되돌리기 = 84', N() == 84)
    J("document.getElementById('mTitle').value = '시험'"); J("document.getElementById('mBuild').click()"); ed.pump(.6); s = json.loads(J("JSON.stringify(window.__started)") or 'null')
    ok('두 폴더로 만들기 = 사진마다 경로를 넘김', s and len(s['sources']) == 84 == len(s['names']) and any(q['name'] == 'DJI_0050_2.JPG' and q['path'].endswith('2차 촬영\\DJI_0050.JPG') for q in s['sources']), s and s['sources'][-1])
    click('.plg:first-of-type .plx'); ok('폴더 빼기 = 2차만 · 폴더도 바뀜', N() == 25 and J("RVMap._S.folder").endswith('2차 촬영'), J("document.getElementById('mInfo').textContent"))
    click('#mListAll'); ok('모두 빼기 = 처음 꼴', N() == 0 and vis('mPick') and not vis('mList') and not vis('mListBtn')); ed.screenshot(out + '/pl2.png'); click('#mUndo button'); ok('되돌리기 = 25', N() == 25 and vis('mListBtn'))
    J("RVMap._test.lockUi(true)"); J("RVMap._S.job = 'x'"); click('#mListBtn'); ok('만드는 중 = 볼 수만 있음', J("[...document.querySelectorAll('.plx, .plx1, #mListAll')].every((b) => b.disabled)") or not vis('mList'), vis('mList'))
    # 일반 드론 자동 인식 (JACK 1217): 모두 RTK 없음 → 딱지 · 글 · 알림 / RTK 폴더로 바꾸면 사라짐
    ed.goto((R / 'roadview/app_home/index.html').resolve().as_uri()); ed.pump(1.5); J("window.dispatchEvent(new Event('pywebviewready'))"); ed.pump(1); J("RVMap.open()"); ed.pump(.5)
    J("window.__nogps = true")
    click('#mLoad'); click('#mLoadDir'); ok('일반 드론 = 자동 전환 · 딱지', vis('mGps') and '일반 GPS 드론' in J("document.getElementById('mInfo').textContent"), J("document.getElementById('mInfo').textContent")); ed.screenshot(out + '/pl4.png')
    click('#mListBtn'); click('#mListAll'); ok('모두 빼면 딱지도 사라짐', not vis('mGps')); J("window.__nogps = false"); click('#mPick'); ok('RTK 사진 = 딱지 없음', N() > 0 and not vis('mGps') and 'RTK 고정' in J("document.getElementById('mInfo').textContent"), J("document.getElementById('mInfo').textContent"))
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
