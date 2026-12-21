# -*- coding: utf-8 -*-
"""3D 설계 = 지도 기반 3D (JACK 1221). python -X utf8 check_design.py <그림 폴더> [build]  (build = 실제 사내 지형 DB · 위성지도로 한 현장 끝까지)"""
import json, os, pathlib, shutil, sys, tempfile, time
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R)); sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
from roadview import app as A, mapdesign as D  # noqa: E402
out = sys.argv[1]; os.makedirs(out, exist_ok=True); BAD = []


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (str(i)[:220],), flush=True); c or BAD.append(n)


api = A.Api()
r = api.design_search('서울특별시 중구 을지로 30'); ok('도로명 주소 검색', r['ok'] and r['items'] and 37.4 < r['items'][0]['lat'] < 37.7, r['items'][:1] or r)
r2 = api.design_search('서울특별시 중구 소공동 1'); ok('지번 검색', r2['ok'] and len(r2['items']) >= 1, r2['items'][:1] or r2)
r3 = api.design_search('36.5, 127.26'); ok('좌표로 찾기', r3['ok'] and abs(r3['items'][0]['lat'] - 36.5) < 1e-6, r3['items'])
ok('짧은 글 = 빈 목록', api.design_search('a') == {'ok': True, 'items': []})
i = api.design_info(); ok('창 정보', i['ok'] and i['parent'] and i['max_km2'] > 1, i)
sq = lambda la, lo, d: [[la, lo], [la, lo + d * 1.25], [la + d, lo + d * 1.25], [la + d, lo]]  # noqa: E731
tmp = tempfile.mkdtemp(prefix='rv_dz_')
ok('너무 작은 범위 = 거절', not api.start_design({'poly': sq(36.5, 127.26, 0.0002), 'title': '가', 'parent': tmp})['ok'])
ok('너무 넓은 범위 = 거절', not api.start_design({'poly': sq(36.4, 127.2, 0.08), 'title': '가', 'parent': tmp})['ok'])
ok('이름 없음 = 거절', not api.start_design({'poly': sq(36.5, 127.26, 0.004), 'title': ' ', 'parent': tmp})['ok'])
ok('점 2개 = 거절', not api.start_design({'poly': [[36.5, 127.2], [36.6, 127.3]], 'title': '가', 'parent': tmp})['ok'])
X, ar = D.poly_to_crs(sq(36.5, 127.26, 0.004) + [[36.5, 127.26]], 'EPSG:5186'); ok('범위 → 도면 좌표 (닫는 점 뺌 · 넓이)', len(X) == 4 and 180000 < ar < 220000, ar)
import numpy as np  # noqa: E402
ok('다각형 안팎', list(D.in_poly(np.array([[0, 0], [10, 0], [10, 10], [5, 4], [0, 10]], float), [5, 5, 1], [2, 8, 5])) == [True, False, True])
proj = None
if 'build' in sys.argv:
    tri = [[37.5640, 126.9740], [37.5640, 126.9820], [37.5695, 126.9780]]            # 세모 범위 (다각형 자르기 확인)
    s = api.start_design({'poly': tri, 'title': '설계시험', 'parent': tmp, 'opts': {'cell': 2, 'sigma': 20, 'zoom': 18, 'smooth': 40, 'margin': 3, 'crossfall': 0, 'floor_h': 4, 'no_floor': 1, 'tree_den': 0.5}}); ok('만들기 시작 (옵션 넣어)', s['ok'], s)
    t0 = time.time(); seen = set()
    while s['ok'] and time.time() - t0 < 240:
        j = api.job(s['job']); seen.add(j.get('label') or '')
        if j['state'] != 'run':
            break
        time.sleep(.5)
    ok('작업 끝 (done) · 진행 글 여럿', s['ok'] and j['state'] == 'done' and j['pct'] >= 99 and len(seen) >= 3, (j['state'], j.get('pct'), sorted(seen)[:4], round(time.time() - t0)))
    proj = s.get('out')
    if proj and j['state'] == 'done':
        m = json.load(open(proj + '/data/mesh.json', encoding='utf-8')); P = json.loads(open(proj + '/data/mapping.js', encoding='utf-8').read().split('=', 1)[1].strip().rstrip(';'))
        ok('도로 다듬기 · 건물 기록', (P['source'].get('roads') or {}).get('roads', 0) > 0 and (P['source'].get('bldg') or {}).get('n', 0) > 0, (P['source'].get('roads'), P['source'].get('bldg'), P['source'].get('trees')))
        ok('mapping.js = 지도 기반 · 위성 그림', P['source']['kind'] == 'map' and P['source']['tex'] == 'sat' and P['source']['tex_zoom'] == 18 and P['source']['bldg']['floor_h'] == 4 and P['kind'] == 'mapping' and P['photos'] == 0, P['source'])
        b = open(proj + '/data/' + m['tiles'][0]['bin'], 'rb').read(); ok('조각 파일 크기 = 세모 × (9 + 6) × 4', len(b) == m['tiles'][0]['tris'] * 60, (len(b), m['tiles'][0]['tris']))
        X, ar = D.poly_to_crs(tri, 'EPSG:5186'); ok('세모 넓이 = 범위 넓이 (칸 넓이 합 ±3 %)', abs(sum(t['tris'] for t in m['tiles'] if not t.get('kind')) / 2 * P['cell'] ** 2 - ar) / ar < 0.03, ar)
        ok('정보.txt · 보기 파일', os.path.exists(proj + '/결과물/정보.txt') and os.path.exists(proj + '/viewer/map3d.js') and os.path.exists(proj + '/index.html'))
        r = api.start_design({'poly': tri, 'title': '설계시험', 'parent': tmp}); ok('같은 이름 다시 = 덮어 만들기 허용 (지도 기반끼리)', r['ok'], r)
        while r['ok'] and api.job(r['job'])['state'] == 'run':
            time.sleep(.5)

MOCK = """(() => { window.__st = null; const F = { app_info: () => ({ version: 'x', vworld: '' }), design_info: () => ({ ok: true, parent: 'C:\\\\문서\\\\DH에어로사이트', db: true, max_km2: 25, min_m: 60 }),
 design_search: (q) => ({ ok: true, items: /없는/.test(q) ? [] : [{ title: q + ' 1', sub: '도로명', lat: 36.5, lon: 127.26 }, { title: q + ' 2', sub: '지번', lat: 36.51, lon: 127.27 }] }),
 start_design: (p) => { window.__st = p; return { ok: true, job: 'j1', out: 'C:\\\\x' }; }, job: () => window.__job || { state: 'run', pct: 40, label: '지형 · 겉 그림 2 / 4' }, open_project: (p) => { window.__opened = p; return { ok: true }; } };
 window.pywebview = { api: new Proxy({}, { get: (t, k) => (...a) => Promise.resolve(F[k] ? F[k](...a) : null) }) }; })();"""
prof = os.path.join(os.environ['TEMP'], 'dh_dz_%d' % os.getpid())
with Edge(prof, size=(1600, 900), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.call('Page.enable'); ed.call('Page.addScriptToEvaluateOnNewDocument', {'source': MOCK})
    ed.goto((R / 'roadview/app_home/index.html').resolve().as_uri()); ed.pump(1.5); J("window.dispatchEvent(new Event('pywebviewready'))"); ed.pump(1.5); ed.screenshot(out + '/dz_home.png')
    w = json.loads(J("JSON.stringify(['bMapping','bCreate','bDesign'].map((i) => { const r = document.getElementById(i).getBoundingClientRect(); return [Math.round(r.left), Math.round(r.top), Math.round(r.width)]; }))"))
    ok('처음 화면 = 카드 셋 한 줄 · 3D 설계가 마지막', w[0][1] == w[1][1] == w[2][1] and w[0][0] < w[1][0] < w[2][0] and abs(w[0][2] - w[2][2]) < 3, w)
    ok('카드 글 = 3D 설계', J("document.querySelector('#bDesign .ttl b').textContent") == '3D 설계')
    J("document.getElementById('bDesign').click()"); ed.pump(.8)
    ok('카드 누르기 = 전용 창', J("!document.getElementById('dz').classList.contains('hide')") and J("document.getElementById('dzBuild').disabled"))
    J("(() => { const q = document.getElementById('dzQ'); q.value = '시청 앞길'; document.getElementById('dzGo').click(); })()"); ed.pump(.6)
    ok('검색 = 목록 2줄', J("document.querySelectorAll('.dzHit').length") == 2); ed.screenshot(out + '/dz_find.png')
    J("document.querySelector('.dzHit').click()"); ed.pump(.5)
    ok('고르기 = 지도 이동 · 핀 · 이름 채움', J("RVDesign._S.z") == 17 and J("document.querySelectorAll('.dzPin').length") == 1 and J("document.getElementById('dzTitle').value") == '시청 앞길 1')
    J("document.getElementById('dzRect').click()"); ed.pump(.3)
    r = json.loads(J("JSON.stringify((() => { const r = document.getElementById('dzMap').getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; })())"))
    x0, y0, x1, y1 = r[0] + r[2] * .3, r[1] + r[3] * .3, r[0] + r[2] * .7, r[1] + r[3] * .75
    for typ, x, y in (('mousePressed', x0, y0), ('mouseMoved', (x0 + x1) / 2, (y0 + y1) / 2), ('mouseMoved', x1, y1), ('mouseReleased', x1, y1)):
        ed.call('Input.dispatchMouseEvent', {'type': typ, 'x': x, 'y': y, 'button': 'left', 'buttons': 1, 'clickCount': 1}); ed.pump(.15)
    ed.pump(.4); P = json.loads(J("JSON.stringify(RVDesign._S.poly)"))
    ok('네모 끌기 = 범위 4점 · 크기 글 · 만들기 켜짐', P and len(P) == 4 and 'm' in J("document.getElementById('dzSize').textContent") and not J("document.getElementById('dzBuild').disabled"), J("document.getElementById('dzSize').textContent"))
    ok('범위 = 끈 자리 (위도 위아래 · 경도 좌우)', P and P[0][0] < P[2][0] and P[0][1] < P[1][1] and abs((P[0][0] + P[2][0]) / 2 - 36.5) < 0.01, P)
    ed.screenshot(out + '/dz_rect.png')
    print(J("(() => { try { RVDesign._t.setPoly([[36.4,127.2],[36.4,127.3],[36.5,127.3],[36.5,127.2]]); return 1; } catch (e) { return String(e.stack); } })()")); ed.pump(.3)
    ok('너무 넓음 = 만들기 꺼짐 · 까닭', J("document.getElementById('dzBuild').disabled") and '초과' in J("document.getElementById('dzEstSub').textContent"), J("document.getElementById('dzEstSub').textContent"))
    J("document.getElementById('dzPoly').click()"); ed.pump(.3)
    for fx, fy in ((.35, .35), (.65, .35), (.6, .7), (.4, .72)):
        for typ in ('mousePressed', 'mouseReleased'):
            ed.call('Input.dispatchMouseEvent', {'type': typ, 'x': r[0] + r[2] * fx, 'y': r[1] + r[3] * fy, 'button': 'left', 'buttons': 1, 'clickCount': 1})
        ed.pump(.35)
    ok('다각형 점 4개 찍힘', J("RVDesign._S.draft.length") == 4, J("RVDesign._S.draft.length")); ed.screenshot(out + '/dz_poly.png')
    ed.call('Input.dispatchKeyEvent', {'type': 'keyDown', 'key': 'Backspace', 'code': 'Backspace', 'windowsVirtualKeyCode': 8}); ed.pump(.2); ok('Backspace = 한 점 빼기', J("RVDesign._S.draft.length") == 3)
    ed.call('Input.dispatchKeyEvent', {'type': 'keyDown', 'key': 'Enter', 'code': 'Enter', 'windowsVirtualKeyCode': 13}); ed.pump(.3); ok('Enter = 닫기 · 범위 3점', J("RVDesign._S.poly && RVDesign._S.poly.length") == 3 and J("RVDesign._S.mode") == '')
    ok('아래 카드 여섯 장 · 처음엔 모두 켬', J("document.querySelectorAll('#dzCards .tcard').length") == 6 and J("document.querySelectorAll('#dzCards .tcard.off').length") == 0)
    J("document.querySelector('#dzCards .tcard[data-sec=trees] .cn').click()"); ed.pump(.3); ok('카드 누르기 = 끔', J("RVDesign._O.trees") is False and J("document.querySelector('#dzCards .tcard[data-sec=trees]').classList.contains('off')"))
    J("document.querySelector('#dzCards .tcard[data-sec=terrain] .cn').click()"); ed.pump(.2); ok('지형 카드 = 끌 수 없음', not J("document.querySelector('#dzCards .tcard[data-sec=terrain]').classList.contains('off')"))
    J("document.querySelector('#dzCards .tcard[data-sec=bldg] .cmore').click()"); ed.pump(.4)
    pr = json.loads(J("JSON.stringify((() => { const p = document.querySelector('#dzCards .tcard[data-sec=bldg] .mpop'), r = p.getBoundingClientRect(); return [p.classList.contains('open'), r.top, r.bottom, innerHeight, r.width]; })())"))
    ok('⋯ = 세부 옵션 창 (화면 안)', pr[0] and pr[1] >= 0 and pr[2] <= pr[3] and pr[4] > 200, pr); ed.screenshot(out + '/dz_opt.png')
    J("(() => { const e = document.querySelector('#dzCards [data-k=floorH]'); e.value = '4'; e.dispatchEvent(new Event('change', { bubbles: true })); })()"); ed.pump(.2)
    ok('옵션 바꾸기 · 켜고 끔은 안 바뀜', J("RVDesign._O.floorH") == '4' and J("RVDesign._O.bldg") is True)
    J("document.getElementById('dzTitle').value = ''; document.getElementById('dzBuild').click()"); ed.pump(.4); ok('이름 없이 만들기 = 시작 안 함', J("window.__st") is None)
    J("document.getElementById('dzTitle').value = '시험 현장'; document.getElementById('dzBuild').click()"); ed.pump(1.2)
    st = json.loads(J("JSON.stringify(window.__st)")); ok('만들기 = 범위 · 이름 · 좌표계 넘김', st and len(st['poly']) == 3 and st['title'] == '시험 현장' and st['crs'] == 'EPSG:5186', st)
    ok('만들기 = 카드 · 옵션 넘김', st['trees'] is False and st['bldg'] is True and st['furn'] is True and st['opts']['f_sign'] == 1 and st['roads'] is True and st['tex'] == 'sat' and st['opts']['floor_h'] == 4 and st['opts']['crossfall'] == 0.02 and st['opts']['tree_den'] == 1, st.get('opts'))
    ok('만드는 중 = 진행 막대 · 글 · 정지 단추', J("document.getElementById('dz').classList.contains('running')") and '2 / 4' in J("document.getElementById('dzRunLine').textContent") and J("document.getElementById('dzBar').style.width") == '40%')
    ed.screenshot(out + '/dz_run.png')
    J("window.__job = { state: 'done', pct: 100, out: 'C:\\\\끝난폴더' }"); ed.pump(1.6); ok('끝 = 설계 화면 열기 (open_project)', J("window.__opened") == 'C:\\끝난폴더', J("window.__opened"))
    J("RVDesign.close()"); ok('닫기', J("document.getElementById('dz').classList.contains('hide')")); ok('화면 오류 없음', not ed.exceptions, ed.exceptions[:3])
if proj and os.path.exists(proj + '/data/mesh.json'):
    with Edge(prof + 'b', size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
        J = ed.js; ed.goto((pathlib.Path(proj) / 'index.html').as_uri() + '?view=pc'); ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(3)
        ok('설계 화면 = 딱지 «지도 기반 지형 · 개략»', '지도 기반 지형' in (J("(document.getElementById('gpsTag') || {}).textContent") or ''), J("(document.getElementById('gpsTag') || {}).textContent"))
        ok('아래 글 = 지도 기반', '지도 기반' in J("document.getElementById('info').textContent") and 'RTK' not in J("document.getElementById('info').textContent"), J("document.getElementById('info').textContent"))
        ok('AI 칸 숨김 · 설계 탭 있음', J("document.querySelector('#side .cat[data-cat=ai]').hidden") and not J("document.querySelector('#sideTabs [data-tab=plan]') ? document.querySelector('#sideTabs [data-tab=plan]').hidden : false"))
        g = J("(() => { const M = __map3d; const f = M.ground || M.groundAt || M.demZ; return f ? JSON.stringify([f(0, 0), f(30, 40)]) : 'x'; })()"); print('  땅 높이', g)
        ok('건물 단추 = 조각 켜고 끔', (lambda a: (J("document.getElementById('tgBldg').click()"), ed.pump(.5), J('__mesh.tiles') >= 1 and not J("document.getElementById('tgBldg').classList.contains('on')"))[2])(0) if not J("document.getElementById('tgBldg').hidden") else True)
        ed.screenshot(out + '/dz_view.png'); ok('설계 화면 오류 없음', not ed.exceptions, ed.exceptions[:3])
shutil.rmtree(tmp, ignore_errors=True)
print('\n실패 %d개' % len(BAD), BAD); sys.exit(1 if BAD else 0)
