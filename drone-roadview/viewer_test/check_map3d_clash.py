# -*- coding: utf-8 -*-
"""간섭 = 밸브실 ↔ 지장물 (선 · 점) · 관 ↔ 점 지장물 (JACK 1217 «밸브실이랑 겹친 게 인식이 안 돼»). python -X utf8 check_map3d_clash.py <관로가 든 시험 사본> <그림 폴더>"""
import json, os, pathlib, shutil, sys
R = pathlib.Path(__file__).resolve().parents[1]; sys.path.insert(0, str(R / 'viewer_test'))
from cdp import Edge  # noqa: E402
T, out = pathlib.Path(sys.argv[1]), sys.argv[2]; BAD = []; os.makedirs(out, exist_ok=True)
shutil.copy2(R / 'viewer/map3d.html', T / 'index.html')
for f in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
    shutil.copy2(R / 'viewer' / f, T / 'viewer' / f)


def ok(n, c, i=''):
    print(('통과 ' if c else '실패 ') + n + '  · %s' % (i,), flush=True); c or BAD.append(n)


with Edge(os.path.join(os.environ['TEMP'], 'dh_cl_%d' % os.getpid()), size=(1500, 850), extra=['--allow-file-access-from-files']) as ed:
    J = ed.js; ed.goto((T / 'index.html').as_uri() + '?view=pc')
    ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 150); ed.pump(2)
    J("(() => { const v = __map3d.vc; while (v.list().length) v.del(0); __map3d.catSet('cf', true); })()")
    L = json.loads(J("JSON.stringify((() => { const L = __map3d.lines()[0]; return { src: L.src, len: L.len }; })())"))
    J("__map3d.vc.add(%d, %f)" % (L['src'], L['len'] / 2)); ed.pump(1)
    G = json.loads(J("JSON.stringify((() => { const G = __map3d.vc.geo(0); return G; })())")); ax = G['ax']; bx = [-ax[1], ax[0]]
    print('밸브실 폭 %.2f · 길이 %.2f · 바닥 %.2f · 윗면 %.2f · 땅 %.2f' % (G['W'], G['Lo'], G['zb'], G['zt'], G['g']))

    def put(lines=(), points=()):                            # lines = (관 방향 거리 b, 깊이 z(중심 표고), 지름) = 관에 직각으로 지나감 / points = (a, b, 꼴)
        g = G['g']; O = {'origin': None, 'groups': [{'id': 'g1', 'code': 'water', 'name': '상수', 'color': '#2f81f7', 'geom': 'line'}, {'id': 'g2', 'code': 'mh', 'name': '맨홀', 'color': '#c084fc', 'geom': 'point'}], 'lines': [], 'points': []}
        J("window.__D = (x, y) => { const L = 0; return 0; }")
        for b, z, d in lines:
            P = [[G['e'] + ax[0] * a + bx[0] * b, G['n'] + ax[1] * a + bx[1] * b, None] for a in (-12, 12)]; O['lines'].append({'group': 'g1', 'tag': '상수', 'dia': d, 'depth': 1.0, 'pts': P, '_z': z})
        for a, b, s in points:
            O['points'].append(dict({'group': 'g2', 'tag': '맨홀', 'x': G['e'] + ax[0] * a + bx[0] * b, 'y': G['n'] + ax[1] * a + bx[1] * b}, **s))
        J("(() => { const O = %s; __map3d.hx.K.ob.put(JSON.stringify(O)); const o = __map3d.obst(); O.lines.forEach((l, i) => { for (let k = 0; k < o[i].pts.length / 3; k++) o[i].pts[k * 3 + 2] = l._z; }); })()" % json.dumps(O)); ed.pump(1.2)   # 높이는 시험 값으로 (땅 기울기 빼고)
        return json.loads(J("JSON.stringify(__map3d.cf().map((s) => ({ p: s.p, o: s.o, c: s.c, k: s.kind || '' })))"))
    name = J("__map3d.vc.list()[0].name"); mine = lambda r: [q for q in r if q['p'] == name]; mid = (G['zb'] + G['zt']) / 2  # noqa: E731
    r = put([(0.4, mid, 0.1)]); m = mine(r); exp = -(G['Lo'] / 2 - 0.4) - 0.05
    ok('밸브실을 뚫고 지나감 = 간섭 (겹침)', len(m) == 1 and m[0]['c'] < -0.3 and abs(m[0]['c'] - max(exp, -(G['zt'] - mid) - 0.05, -G['W'] / 2 - 0.05)) < 0.06, [m, round(exp, 2)])
    J("document.querySelector('#qList').scrollIntoView({block: 'center'})"); J("(() => { const b = [...document.querySelectorAll('#qList button')].find((q) => q.textContent.includes('%s')); b && b.click(); })()" % name); ed.pump(1.2); ed.screenshot(out + '/clash.png'); ok('목록 글', name + ' ↔ 상수' in J("document.getElementById('qList').textContent") and '겹침' in J("document.getElementById('qList').textContent"), J("document.getElementById('qList').textContent"))
    z1 = G['zb'] + G['tbs'] + 0.6; e = G['Lo'] / 2 + 0.05
    for nm, b, want in (('벽에서 0.2 m = 이격 (0.3) 안 → 간섭', e + 0.2, 0.2), ('벽에서 0.5 m = 간섭 아님', e + 0.5, None)):
        m = mine(put([(b, z1, 0.1)])); ok(nm, (len(m) == 1 and abs(m[0]['c'] - want) < 0.03) if want else not m, m)
    J("(() => { const g = document.getElementById('qGap'); g.value = '0.6'; g.dispatchEvent(new Event('input')); })()"); m = mine(put([(e + 0.5, z1, 0.1)])); ok('이격을 0.6 으로 = 걸림', len(m) == 1 and abs(m[0]['c'] - 0.5) < 0.03, m)
    J("(() => { const g = document.getElementById('qGap'); g.value = '0.3'; g.dispatchEvent(new Event('input')); })()")
    m = mine(put([(0.4, G['zb'] - 0.6, 0.1)])); ok('밸브실 밑 0.55 m 로 지나감 = 아님', not m, m)
    m = mine(put([(0.4, G['zb'] - 0.2, 0.1)])); ok('밸브실 밑 0.15 m = 간섭', len(m) == 1 and abs(m[0]['c'] - 0.15) < 0.03, m)
    if G['neck']:
        m = mine(put([(1.1, (G['zt'] + G['g']) / 2 + 0.1, 0.02)])); print('  (윗슬래브 위 · 맨홀 목 옆) ', m)
    MH = {'shape': 'round', 'dia': 1.0, 'depth': 1.5}
    r = put((), [(G['W'] / 2 + 0.3, 0, MH)]); m = mine(r); ok('맨홀이 밸브실에 물림 = 간섭 (선 지장물이 없어도)', len(m) == 1 and m[0]['c'] < 0 and m[0]['k'] == '맨홀' and not J("document.getElementById('qClr').hidden"), m)
    r = put((), [(G['W'] / 2 + 1.0, 0, MH)]); ok('맨홀 0.5 m 떨어짐 = 아님', not mine(r), r)
    p = [q for q in put((), [(0, G['Lo'] / 2 + 3, dict(MH, depth=3.0))]) if q['p'] != name]; ok('맨홀이 관 위에 = 관로 간섭', len(p) == 1 and p[0]['c'] < 0, p)
    put([(0.4, mid, 0.1)]); n0 = J("__map3d.cf().length"); J("__map3d.vc.del(0)"); ed.pump(1.2); ok('밸브실을 지우면 사라짐 (관 ↔ 상수는 따로)', not mine(json.loads(J("JSON.stringify(__map3d.cf().map((s) => ({ p: s.p })))"))), n0)
    ok('예외 0', not ed.exceptions, ed.exceptions[:2])
print('== %d 실패 %s' % (len(BAD), BAD))
