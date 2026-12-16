# -*- coding: utf-8 -*-
"""되돌리기 = 무엇을 바꿨든 시간 순서대로 하나씩 (JACK 1216). python -X utf8 check_map3d_undo.py <시험 사본> <그림 폴더>  (관로 · 부지 · 도로 · 지장물이 든 프로젝트)"""
import json, os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test')); sys.path.insert(0, str(R))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)
MOCK = """window.__saved={}; window.pywebview={api:new Proxy({}, {get(t,k){ if(k==='then') return undefined; return (...a)=>{ window.__saved[k]=a;
 if(k==='pick_pipes') return Promise.resolve({path:'x/a.shp',kind:'shp',name:'a.shp',fields:[],n:1});
 if(k==='gcp_get') return Promise.resolve({ok:true,pts:[]});
 return Promise.resolve({ok:true,lines:1}); }; }})};"""


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_undo_prof'), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js
    ed.call('Page.enable'); ed.call('Page.addScriptToEvaluateOnNewDocument', {'source': MOCK})
    ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    ST = "JSON.stringify([__map3d.hx.pipes()].concat(['gd','vc','ob','ai','cfg','ck'].map((k) => __map3d.hx.snap(k))))"

    def key(k, code, vk, mod=0):
        for t in ('rawKeyDown', 'keyUp'):
            ed.call('Input.dispatchKeyEvent', {'type': t, 'key': k, 'code': code, 'windowsVirtualKeyCode': vk, 'modifiers': mod})
        ed.pump(.35)
    J("__map3d.catSet('grade', true)"); ed.pump(.5)
    J("""window.__c = (() => { const M = __map3d, S = M.gd.sites(), r = S.findIndex((s) => s.kind === 'road'), p = S.findIndex((s) => s.kind !== 'road'), L = M.lines()[0], q = S[r].pts[0];
      return { r, p, src: L.src, e: q[0], n: q[1] }; })()""")
    STEP = [
        ('부지 계획고', "__map3d.gd.pick(__c.p), __map3d.gd.set('el', __map3d.gd.sites()[__c.p].el + 1)"),
        ('밸브실 넣기', "__map3d.vc.add(__c.src, 8)"),
        ('도로 그리기', "__map3d.gd.addRoad({pts: [[__c.e + 60, __c.n + 60], [__c.e + 100, __c.n + 75]]})"),
        ('터파기 깊이', "(() => { const e = document.getElementById('cover'); e.value = '2.2'; e.dispatchEvent(new Event('input')); })()"),
        ('관로 자르기', "(() => { const L = __map3d.lines().find((q) => q.src === __c.src), n = L.pts.length / 3; __map3d.pipeCut(__c.src, Math.floor(n / 2), 0.5); })()"),
        ('터파기 기울기', "__map3d.trSet({ n: 0.8 })"),
        ('도로 지우기', "__map3d.gd.del(__c.r)"),
        ('밸브실 지우기', "__map3d.vc.del(__map3d.vc.list().length - 1)"),
        ('지장물 점 지우기', "(() => { const P = window.RV_OBST.points; if (P.length) { __map3d.hx.K.ob.put(JSON.stringify(Object.assign({}, window.RV_OBST, { points: P.slice(1) }))); } else { const O = JSON.parse(JSON.stringify(window.RV_OBST)); O.points.push({ group: O.groups[0].id, x: 1, y: 1, shape: 'round', dia: 1 }); __map3d.hx.K.ob.put(JSON.stringify(O)); } })()"),
        ('AI 직접 입력', "__map3d.hx.K.ai.put(JSON.stringify({ version: 1, origin: [0, 0, 0], features: [{ id: 'm1', cls: 'curb', kind: 'manual', pts: [], qty: 3, status: 'ok', attrs: {} }] }))"),
    ]
    S = [J(ST)]; n0 = J("__map3d.hx.n()")
    for nm, js in STEP:
        J(js + ', 1' if not js.startswith('(()') else js); ed.pump(1.4); S.append(J(ST))
        ok('한 일 = 한 칸 · ' + nm, J("__map3d.hx.n()") == n0 + len(S) - 1 and S[-1] != S[-2], J("__map3d.hx.n()"))
    ed.screenshot(out + '/undo_all.png')
    for i in range(len(STEP) - 1, -1, -1):
        key('z', 'KeyZ', 90, 2); t = J("document.getElementById('toast').textContent"); ok('Ctrl+Z → «%s» 전으로' % STEP[i][0], J(ST) == S[i], t)
    key('z', 'KeyZ', 90, 2); ok('더 누르면 알림만', J(ST) == S[0], J("document.getElementById('toast').textContent")); ed.screenshot(out + '/undo_0.png')
    for i in range(len(STEP)):
        key('y', 'KeyY', 89, 2); ok('Ctrl+Y → «%s» 다시' % STEP[i][0], J(ST) == S[i + 1], J("document.getElementById('toast').textContent"))
    for i in range(len(STEP)):
        key('z', 'KeyZ', 90, 2)
    ok('다시 모두 되돌림 = 처음', J(ST) == S[0])
    # 그려서 이어 붙은 도로 = 한 칸 (그리기 + 합치기) · 숫자 칸에 커서가 있어도 Ctrl+Z
    a = J("__map3d.hx.n()")
    J("(() => { const i = document.querySelector('#gdSet input[type=number]') || (__map3d.gd.pick(__c.p), null); })()"); J("__map3d.gd.pick(__c.p)"); ed.pump(1.5)
    J("(() => { const i = document.querySelector('#gdSet input[type=number]'); i.focus(); i.value = String(Number(i.value) + 2); i.dispatchEvent(new Event('input', {bubbles: true})); i.dispatchEvent(new Event('change', {bubbles: true})); })()"); ed.pump(.5)
    ok('숫자 칸 고침 = 한 칸', J("__map3d.hx.n()") == a + 1 and J(ST) != S[0], [J("document.activeElement.tagName"), a, J("__map3d.hx.n()"), J("__map3d.gd.sel()"), J("JSON.stringify([...document.querySelectorAll('#gdSet input')].map((i) => i.id + '=' + i.value))")])
    key('z', 'KeyZ', 90, 2); c = J(ST); x = [(i, p[:0] + [str(p)[max(0, k - 60):k + 60], str(q)[max(0, k - 60):k + 60]]) for i, (p, q) in enumerate(zip(json.loads(c), json.loads(S[0]))) if p != q for k in [next((j for j, (u, v) in enumerate(zip(p, q)) if u != v), 0)]]
    ok('숫자 칸에 커서 · Ctrl+Z', c == S[0], [J("document.activeElement.tagName"), J("__map3d.hx.n()"), x])
    # 관로 SHP 불러오기 (가짜) = 한 칸으로 되돌아감
    pj = T / 'data/pipes.js'; org = pj.read_bytes(); txt = org.decode('utf-8'); D = json.loads(txt.split('=', 1)[1].strip().rstrip(';'))
    L0 = [q for q in D['lines'] if q.get('pts')][0]; L1 = dict(L0); L1['label'] = '불러온 관'; L1['pts'] = [[p[0] + 5] + p[1:] for p in L0['pts']]
    E = dict(D); E['lines'] = [L1]; J("__map3d.vc.add(__c.src, 6), 1"); ed.pump(1); S1 = J(ST); n1 = J("__map3d.hx.n()")
    pj.write_text('window.RV_PIPES = ' + json.dumps(E, ensure_ascii=False) + ';\n', encoding='utf-8')
    J("document.getElementById('pmPick').click()"); ed.pump(1); J("document.getElementById('pmDepth').value = '1.9'; document.getElementById('pmGo').click()"); ed.pump(3); pj.write_bytes(org)
    ok('관로 불러오기 = 한 칸', J("__map3d.hx.n()") == n1 + 1 and '불러온 관' in J(ST), [J("__map3d.hx.n()"), n1]); S2 = J(ST)
    key('z', 'KeyZ', 90, 2); ok('불러오기 되돌림 = 전 관로 · 밸브실 · 깊이', J(ST) == S1, J("document.getElementById('toast').textContent"))
    key('y', 'KeyY', 89, 2); ok('불러오기 다시', J(ST) == S2); key('z', 'KeyZ', 90, 2); key('z', 'KeyZ', 90, 2); ok('그 앞 (밸브실) 까지 되돌림', J(ST) == S[0])
    # 지운 뒤 Ctrl+Z 하고 알림의 [되돌리기] 도 누름 = 둘이 되지 않음 (1216 검토)
    J("[...document.querySelectorAll('.gdRow')][__c.p].querySelector('.shDel').click()"); ed.pump(.4); k = J("__map3d.gd.sites().length")
    J("(() => { window.__b = document.querySelector('#toast button'); })()"); hb = J("!!window.__b"); J("__map3d.hx.undo(false)"); J("window.__b && window.__b.click()"); ed.pump(.4)
    ids = json.loads(J("JSON.stringify(__map3d.gd.sites().map((s) => s.id))")); ok('지움 → Ctrl+Z + 알림 [되돌리기] = 하나만', hb and k == 2 and len(ids) == len(set(ids)) == 3, [k, ids, hb]); ok('상태 = 처음', J(ST) == S[0])
    # 그리는 중 Ctrl+Z = 마지막 점만
    J("(() => { const M = __map3d.MS, P = __map3d.lines()[0].pts, T = __map3d.T(); document.getElementById('gdDraw').click(); M.pts = [[P[0] + T[0], P[1] + T[1], 0], [P[0] + T[0] + 9, P[1] + T[1], 0]]; })()"); ed.pump(.4)
    key('z', 'KeyZ', 90, 2); ok('그리는 중 Ctrl+Z = 마지막 점', J("__map3d.MS.pts.length") == 1 and J(ST) == S[0], J("__map3d.MS.pts.length")); key('Escape', 'Escape', 27)
    ed.pump(1); ok('예외 0', not ed.exceptions, ed.exceptions[:2])
# 지장물 묶음째 되돌린 것 저장 (파일) : 묶음 지운 뒤 통째로 다시 씀
from roadview.pipes_update import save_obst_points, _obst_read, remove_obstacles  # noqa: E402
B = pathlib.Path(os.environ['TEMP']) / 'dh_undo_ob'; shutil.rmtree(B, ignore_errors=True); (B / 'data').mkdir(parents=True); shutil.copy2(T / 'data/obstacles.js', B / 'data/obstacles.js')
o = _obst_read(str(B)); remove_obstacles(str(B), o['lines'][0]['group']); mid = len((_obst_read(str(B)) or {'lines': []})['lines'])
save_obst_points(str(B), 'window.RV_OBST = ' + json.dumps(dict(o, full=True)) + ';'); o2 = _obst_read(str(B))
ok('지운 지장물 묶음 되돌려 저장', len(o2['lines']) == len(o['lines']) > mid and 'full' not in o2 and [g['id'] for g in o2['groups']] == [g['id'] for g in o['groups']], [len(o['lines']), mid, len(o2['lines'])])
print('== %d 실패 %s' % (len(BAD), BAD))
