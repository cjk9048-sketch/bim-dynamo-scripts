"""check_obst_kinds.py 의 화면 쪽 (3D 매핑 화면 · 화면 없는 Edge · hostmock = 가짜 프로그램 · 넣기 = 진짜 pipes_update 로 씀).

시험 사본 폴더에 index_obk.html (hostmock 넣은 것) 과 viewer/ 파일을 저장소 것으로 복사해 쓴다 (끝나면 index_obk.html · hostmock.js 지움).
"""
import json
import os
import pathlib
import shutil
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
sys.path.insert(0, ROOT)
from cdp import Edge  # noqa: E402
from roadview import pipes_update as pu  # noqa: E402
import check_obst_kinds as ck  # noqa: E402

PAGE = 'index_obk.html'


def _setup(proj):
    shutil.copy2(os.path.join(ROOT, 'viewer', 'map3d.html'), os.path.join(proj, 'index.html'))
    for fn in ('map3d.js', 'river.js', 'cost.js', 'road.js'):
        shutil.copy2(os.path.join(ROOT, 'viewer', fn), os.path.join(proj, 'viewer', fn))
    shutil.copy2(os.path.join(HERE, 'hostmock.js'), os.path.join(proj, 'viewer', 'hostmock.js'))
    html = open(os.path.join(proj, 'index.html'), encoding='utf-8').read()
    tag = '<script src="viewer/map3d.js"></script>'
    assert tag in html
    open(os.path.join(proj, PAGE), 'w', encoding='utf-8').write(html.replace(tag, '<script src="viewer/hostmock.js"></script>\n' + tag))


def _cleanup(proj):
    for p in (os.path.join(proj, PAGE), os.path.join(proj, 'viewer', 'hostmock.js')):
        if os.path.exists(p):
            os.remove(p)


def _import(proj, a):
    """app.py import_obstacles 와 같은 인자 → 진짜 update_obstacles."""
    nz = lambda v: v if v not in (None, '', '(없음)') else None   # noqa: E731
    return pu.update_obstacles(proj, a['path'], nz(a.get('type_field')), nz(a.get('dia_field')), nz(a.get('depth_field')), nz(a.get('label_field')),
                               float(a.get('default_depth') or 1.0), log=lambda s: None, code=nz(a.get('code')), name=nz(a.get('name')),
                               sub=nz(a.get('sub')), default_dia=nz(a.get('default_dia')), box=a.get('box'), pt=a.get('pt'))


def _wait_cmd(ed, cmd, n0, timeout=10):
    t0 = time.time()
    while time.time() - t0 < timeout:
        ed.pump(0.1)
        if any(t == 'SELFTEST HOSTCMD ' + cmd for _, t in ed.console[n0:]):
            return True
    return False


def _scr(J, e, n, z):
    """관로 좌표 → 페이지 좌표 (캔버스 위치 더함)."""
    return json.loads(J("JSON.stringify((() => { const s = __map3d.toScr(%f, %f, %f), r = document.getElementById('c').getBoundingClientRect(); return s ? [s[0] + r.left, s[1] + r.top] : null; })())" % (e, n, z)))


def _click(ed, x, y):
    for t in ('mousePressed', 'mouseReleased'):
        ed.call('Input.dispatchMouseEvent', {'type': t, 'x': x, 'y': y, 'button': 'left', 'buttons': 1 if t == 'mousePressed' else 0, 'clickCount': 1})
    ed.frames(2)


def test_points(ed, J, proj, shots, report):
    """점 지장물: 두 번 누르기 → 작은 창 → 지름 · 사각 · 삭제 · 찍기 (관 위만) · 저장 글."""
    P = json.loads(J("JSON.stringify(__map3d.obPts().map((q) => ({e: q.e, n: q.n, g: q.g, tag: q.tag, on: q.on, src: q.src, shape: q.shape})))"))
    q = next(p for p in P if p['tag'] == 'MH' and not p['on'])
    J("(() => { const v = __map3d.V, T = __map3d.T(); v.tgt[0] = %f + T[0]; v.tgt[1] = %f + T[1]; v.d = 40; v.el = 89; v.az = 0; __map3d.xray(false); __map3d.redraw(); })()" % (q['e'], q['n']))
    ed.frames(4)
    s = _scr(J, q['e'], q['n'], q['g'])
    J("document.getElementById('c').dispatchEvent(new MouseEvent('dblclick', {clientX: %f, clientY: %f, bubbles: true}))" % (s[0], s[1]))
    ed.frames(2)
    st = json.loads(J("JSON.stringify({vis: !document.getElementById('obPop').hidden, name: document.getElementById('obPopName').textContent, i: __map3d.OP.i, rows: [...document.querySelectorAll('#obPopBody input')].map((i) => i.id)})"))
    report('점 두 번 누르기 → 작은 창 (MH · 지름 · 높이)', st['vis'] and st['name'] == 'MH' and st['i'] == q['src'] and st['rows'] == ['opDia', 'opH'], json.dumps(st))
    ed.screenshot(os.path.join(shots, 'pop_round.png'))
    g0 = J("__map3d.obm().gen")
    J("(() => { const i = document.getElementById('opDia'); i.value = '1.6'; i.dispatchEvent(new Event('input')); __map3d.redraw(); })()")
    ed.frames(2)
    st = json.loads(J("JSON.stringify({dia: window.RV_OBST.points[%d].dia, pt: __map3d.obPts().find((p) => p.src === %d).dia, gen: __map3d.obm().gen})" % (q['src'], q['src'])))
    report('지름 1.6 → 자료 · 모형 바로 바뀜 (그물 다시)', st['dia'] == 1.6 and st['pt'] == 1.6 and st['gen'] != g0, json.dumps(st))
    t0 = J("__map3d.obm().pts")
    J("document.querySelector('#obPopBody .obSeg button[data-k=rect]').click(); __map3d.redraw()")
    ed.frames(2)
    st = json.loads(J("JSON.stringify({shape: window.RV_OBST.points[%d].shape, rows: [...document.querySelectorAll('#obPopBody input')].map((i) => i.id), pts: __map3d.obm().pts})" % q['src']))
    report('사각으로 → 가로 · 세로 · 높이 칸 · 상자 그물 (세모 48 줄어듦)', st['shape'] == 'rect' and st['rows'] == ['opW', 'opL', 'opH'] and t0 - st['pts'] == 48, '%s · %d → %d' % (st['rows'], t0, st['pts']))
    J("(() => { const i = document.getElementById('opW'); i.value = '2.2'; i.dispatchEvent(new Event('input')); })()")
    ed.screenshot(os.path.join(shots, 'pop_rect.png'))
    n0 = J("window.RV_OBST.points.length")
    J("document.getElementById('opDel').click()")
    ed.frames(2)
    report('[삭제] → 점 빠짐 · 창 닫힘', J("window.RV_OBST.points.length") == n0 - 1 and J("document.getElementById('obPop').hidden"))
    # 찍기: 가스 관 위 = 넣음 · 관 밖 = «지장물 관 위만»
    L = json.loads(J("JSON.stringify((() => { const L = __map3d.obst().find((q) => q.tag === 'GAS'), k = (L.pts.length / 3) >> 1; return {e: L.pts[k * 3], n: L.pts[k * 3 + 1], g: L.g[k], group: L.group, li: L.li}; })())"))
    J("(() => { const v = __map3d.V, T = __map3d.T(); v.tgt[0] = %f + T[0]; v.tgt[1] = %f + T[1]; v.d = 40; v.el = 89; __map3d.redraw(); })()" % (L['e'], L['n']))
    ed.frames(4)
    report('[찍기] 줄 보임 (밸브실 기본)', not J("document.getElementById('obPickRow').hidden") and J("document.getElementById('obPickKind').value") == 'valve')
    J("document.getElementById('obPickGo').click()")
    n1 = J("window.RV_OBST.points.length")
    s = _scr(J, L['e'], L['n'], L['g'])
    _click(ed, s[0] + 4, s[1] + 3)
    pk = json.loads(J("JSON.stringify(window.RV_OBST.points[window.RV_OBST.points.length - 1])"))
    ok1 = J("window.RV_OBST.points.length") == n1 + 1 and pk['group'] == 'pick_valve' and pk['on'] == {'group': L['group'], 'line': L['li']}
    report('찍기 → 가스 관 위 밸브실 (관에 붙음 · on)', ok1 and pk['shape'] == 'rect' and pk['w'] == 1.5, json.dumps(pk, ensure_ascii=False)[:160])
    s2 = _scr(J, L['e'] + 9, L['n'] + 13, L['g'])
    _click(ed, s2[0], s2[1])
    report('관 밖 누름 → 안 넣음 · «지장물 관 위만»', J("window.RV_OBST.points.length") == n1 + 1 and '지장물 관 위만' in (J("document.getElementById('toast').textContent") or ''),
           J("document.getElementById('toast').textContent"))
    ed.call('Input.dispatchKeyEvent', {'type': 'keyDown', 'key': 'Escape', 'code': 'Escape', 'windowsVirtualKeyCode': 27})
    ed.call('Input.dispatchKeyEvent', {'type': 'keyUp', 'key': 'Escape', 'code': 'Escape', 'windowsVirtualKeyCode': 27})
    ed.frames(2)
    report('Esc → 찍기 끝', not J("__map3d.OP.arm"))
    ed.screenshot(os.path.join(shots, 'pick_valve.png'))
    J("(() => { const v = __map3d.V; v.el = 35; v.az = 30; v.d = 18; __map3d.xray(true); __map3d.redraw(); })()")
    ed.frames(4)
    ed.screenshot(os.path.join(shots, 'vault_xray.png'))
    J("(() => { __map3d.xray(false); __map3d.redraw(); })()")
    ed.frames(4)
    ed.screenshot(os.path.join(shots, 'vault_lid.png'))
    # 저장 글 → 프로그램 저장 → 파일
    txt = J("__map3d.obText()")
    n = pu.save_obst_points(proj, txt)
    D = pu._read_js(os.path.join(proj, 'data', 'obstacles.js'), 'RV_OBST')
    report('저장 글 → save_obst_points → 파일 (지운 점 빠짐 · 찍은 밸브실 · 찍기 묶음)', n == n1 + 1 and len(D['points']) == n and any(g['id'] == 'pick_valve' for g in D['groups'])
           and not any(abs(p['x'] - (q['e'])) < 1e-6 and p.get('dia') == 1.6 for p in D['points']), '점 %d' % n)


def run(proj, shots, report):
    print('== 화면 쪽 (3D 매핑 · 화면 없는 Edge)')
    os.makedirs(shots, exist_ok=True)
    M = pu._mapping(proj)
    tmp = tempfile.mkdtemp(prefix='obkui_')
    gas, water, box, pts, poly = ck.make_inputs(tmp, float(M['origin'][0]), float(M['origin'][1]), M['bbox'])
    ob = os.path.join(proj, 'data', 'obstacles.js')
    if os.path.exists(ob):
        os.remove(ob)
    pu.update_obstacles(proj, gas, dia_field='DIA', depth_field='DEP', log=lambda s: None, code='gas')
    pu.update_obstacles(proj, water, dia_field='DIA', depth_field='DEP', log=lambda s: None, code='water')
    pu.update_obstacles(proj, pts, depth_field='DEP', log=lambda s: None, code='mh')
    _setup(proj)
    url = pathlib.Path(proj, PAGE).as_uri() + '?view=pc'
    prof = os.path.join(tempfile.gettempdir(), 'dh_obk_prof')
    try:
        with Edge(prof, size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
            J = ed.js
            ed.goto(url)
            J('localStorage.clear()')
            ed.goto(url)
            report('불러옴', ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120))
            g = json.loads(J("JSON.stringify(__map3d.obGroups())"))
            rows = J("[...document.querySelectorAll('#obList .obRow')].map((r) => r.innerText.replace(/\\n/g, ' ')).join(' | ')")
            report('묶음 목록 3줄 (GAS · 상수 · MH) · × 있음 (프로그램)', [q['name'] for q in g] == ['GAS', '상수', 'MH']
                   and J("document.querySelectorAll('#obList .obRow .obX').length") == 3, rows)
            # ---- 넣기 창: 선 SHP
            infos = [pu.obst_info(box), pu.obst_info(pts), {'path': poly, 'kind': '', 'name': '면.shp', 'fields': [], 'error': '선 · 점 SHP 만 (이 파일 = 다각형)'}]
            J('window.__host.opicks = %s' % json.dumps(infos, ensure_ascii=False))
            J("document.getElementById('hObst').click()")
            J("document.getElementById('omPick').click()")
            report('선 SHP 고름 → 창 열림 · «선 SHP · 1개»', ed.wait_js("!document.getElementById('omShp').hidden", 5)
                   and J("document.getElementById('omGeom').textContent") == '선 SHP · 1개', J("document.getElementById('omGeom').textContent"))
            opts = J("[...document.getElementById('omKind').options].map((o) => o.textContent).join(',')")
            report('선 목록 = 상수도 · 하수도 · 우수 · 가스 · 통신 · 전기 · 암거(박스) · 사용자 지정', opts == '상수도,하수도,우수,가스,통신,전기,암거(박스),사용자 지정', opts)
            vis = lambda: json.loads(J("JSON.stringify(Object.fromEntries(['omNameRow','omSubRow','omBox','omPt','omDiaRow','omDiaDefRow','omDepRow','omDepDefRow'].map((k) => [k, !document.getElementById(k).hidden && document.getElementById(k).offsetParent !== null])))"))   # noqa: E731

            def kind(c):
                J("(() => { const s = document.getElementById('omKind'); s.value = '%s'; s.dispatchEvent(new Event('change')); })()" % c)
                ed.frames(1)
                return vis()
            v = kind('water')
            report('상수도 = 관경 · 깊이 칸만', not v['omNameRow'] and not v['omSubRow'] and not v['omBox'] and v['omDiaRow'] and v['omDiaDefRow'] and v['omDepDefRow']
                   and J("document.getElementById('omDiaDef').value") == '200', json.dumps(v))
            v = kind('user')
            report('사용자 지정 = 이름 칸 나타남', v['omNameRow'] and not v['omSubRow'], json.dumps(v))
            v = kind('sewer')
            sub = J("[...document.getElementById('omSub').options].map((o) => o.textContent).join(',')")
            report('하수도 = 관종 (흄관 · PE/PVC · 압력관)', v['omSubRow'] and sub == '흄관 (중력식),PE/PVC (중력식),압력관', sub)
            v = kind('box')
            svg0 = J("document.getElementById('omBoxSvg').innerHTML")
            report('암거 = 치수 칸 + 미리보기 · 관경 칸 숨김', v['omBox'] and not v['omDiaRow'] and not v['omDiaDefRow'] and '<rect' in svg0
                   and J("document.querySelectorAll('#omBoxSvg rect.cell').length") == 1, json.dumps(v))
            J("(() => { const i = document.getElementById('omBN'); i.value = '3'; i.dispatchEvent(new Event('input')); const w = document.getElementById('omBW'); w.value = '1.8'; w.dispatchEvent(new Event('input')); })()")
            svg1 = J("document.getElementById('omBoxSvg').innerHTML")
            report('암거 련 3 · 폭 1.8 → 미리보기 바뀜 (칸 3 · «3련»)', svg1 != svg0 and J("document.querySelectorAll('#omBoxSvg rect.cell').length") == 3 and '3련' in svg1,
                   J("document.getElementById('omBoxSvg').textContent"))
            ed.screenshot(os.path.join(shots, 'dlg_box.png'))
            # 넣기 → 진짜 update_obstacles 로 씀 → 다시 읽음
            n0 = len(ed.console)
            J("window.__hostAck = window.__hostAck || {}; window.__hostAck.write_obstacles = 0")
            J("document.getElementById('omGo').click()")
            okc = _wait_cmd(ed, 'write_obstacles', n0)
            arg = json.loads(J("JSON.stringify(window.__host.calls.filter((c) => c.name === 'import_obstacles').pop().arg)"))
            report('import_obstacles 인자 (code box · box n 3 · w 1.8 · 관경 항목 없음)', okc and arg['code'] == 'box' and arg['box'] == {'w': 1.8, 'h': 2, 'n': 3, 't': 0.3}
                   and arg['geom'] == 'line' and arg['dia_field'] is None and arg['default_dia'] is None, json.dumps(arg, ensure_ascii=False))
            _import(proj, arg)
            J("window.__hostAck = window.__hostAck || {}; window.__hostAck.write_obstacles = 1")
            report('넣음 → 창 닫힘 · 묶음 4 (BOX 더함)', ed.wait_js("document.getElementById('dlgBack').hidden && __map3d.obGroups().length === 4", 8),
                   J("__map3d.obGroups().map((g) => g.name).join(',')"))
            # 점 SHP
            J("document.getElementById('hObst').click()")
            J("document.getElementById('omPick').click()")
            ed.wait_js("document.getElementById('omGeom').textContent.indexOf('점 SHP') === 0", 5)
            opts = J("[...document.getElementById('omKind').options].map((o) => o.textContent).join(',')")
            report('점 SHP → 점 목록 (맨홀 · 밸브실 · 전주 · 소화전 · 사용자 지정)', opts == '맨홀,밸브실,전주,소화전,사용자 지정', opts)
            v = kind('pole')
            pr = J("['omPDia','omPW','omPL','omPDep','omPH'].filter((k) => !document.getElementById(k).closest('label').hidden).join(',')")
            report('전주 = 지름 · 높이 칸 · 깊이 칸 숨김 · 관경 숨김', v['omPt'] and pr == 'omPDia,omPH' and not v['omDepRow'] and not v['omDiaRow'] and not v['omDepDefRow'], pr)
            v = kind('valve')
            pr = J("['omPDia','omPW','omPL','omPDep','omPH'].filter((k) => !document.getElementById(k).closest('label').hidden).join(',')")
            report('밸브실 = 가로 · 세로 · 깊이 칸', pr == 'omPW,omPL,omPDep' and v['omDepRow'], pr)
            n0 = len(ed.console)
            J("window.__hostAck.write_obstacles = 0")
            J("document.getElementById('omGo').click()")
            _wait_cmd(ed, 'write_obstacles', n0)
            arg = json.loads(J("JSON.stringify(window.__host.calls.filter((c) => c.name === 'import_obstacles').pop().arg)"))
            report('밸브실 인자 (pt w · l · depth)', arg['code'] == 'valve' and arg['pt'] == {'w': 1.5, 'l': 1.5, 'depth': 1.8}, json.dumps(arg['pt']))
            _import(proj, arg)
            J("window.__hostAck.write_obstacles = 1")
            ed.wait_js("document.getElementById('dlgBack').hidden && __map3d.obGroups().length === 5", 8)
            # 다각형
            J("document.getElementById('hObst').click()")
            J("document.getElementById('omPick').click()")
            report('다각형 → «못 읽음 · … 선 · 점 SHP 만»', ed.wait_js("document.getElementById('omMsg').textContent.indexOf('선 · 점 SHP 만') >= 0", 5),
                   J("document.getElementById('omMsg').textContent"))
            J("document.querySelector('#obstDlg .dlgX').click()")
            # ---- 3D 그물: 암거 세모 수 · 점
            info = json.loads(J("""JSON.stringify((() => { const m = __map3d; m.redraw(); const L = m.obst().find((q) => q.box); const P = m.obPts();
              return { m: L ? L.pts.length / 3 : 0, box: L && L.box, pts: P.map((q) => q.shape), obm: (m.redraw(), m.obm()) }; })())"""))
            time.sleep(0.4)
            obm = json.loads(J("JSON.stringify(__map3d.obm())"))
            want_box = 8 * (info['m'] - 1) + 4
            report('암거 그물 = 네모 단면 (마디 × 8 + 끝 4 세모)', obm['box'] == want_box and info['box'] and abs(info['box']['W'] - (1.8 * 3 + 0.3 * 4)) < 1e-9,
                   '세모 %s / %s · 바깥 폭 %.2f · 높이 %.2f' % (obm['box'], want_box, info['box']['W'] if info['box'] else -1, info['box']['H'] if info['box'] else -1))
            want_pts = sum((64 if s != 'rect' else 16) + 192 for s in info['pts'])     # 몸통 + 뚜껑 · 테두리 (24 면 원판 둘 = 192)
            report('점 그물 (맨홀 원통 64 · 밸브실 상자 16 · 뚜껑 192 씩)', obm['pts'] == want_pts and sorted(info['pts']) == ['rect', 'rect', 'round', 'round'], '%s / %s · %s' % (obm['pts'], want_pts, info['pts']))
            test_points(ed, J, proj, shots, report)
            # ---- 땅 위 그림: 투시 끔 = 글 · 투시 켬 = 숨김
            cen = json.loads(J("""JSON.stringify((() => { const m = __map3d, L = m.obst().find((q) => q.tag === 'GAS'), T = m.T(), n = L.pts.length / 3, k = n >> 1;
              return [L.pts[k * 3] + T[0], L.pts[k * 3 + 1] + T[1]]; })())"""))
            J("(() => { const v = __map3d.V; v.tgt[0] = %f; v.tgt[1] = %f; v.d = 70; v.el = 89; v.az = 0; __map3d.xray(false); __map3d.redraw(); })()" % (cen[0], cen[1] + 8))
            ed.frames(4)
            time.sleep(0.5)
            ed.frames(2)
            dc = json.loads(J("JSON.stringify(__map3d.DC.ob)"))
            ed.screenshot(os.path.join(shots, 'ground_xray_off.png'))
            report('투시 끔 → 땅 위 글 반복 · 선 조각 · 점 꼴', dc['txt'] >= 6 and dc['seg'] >= 6 and dc['pts'] >= 3, json.dumps(dc))
            J("__map3d.xray(true)")
            ed.frames(4)
            dc2 = json.loads(J("JSON.stringify(__map3d.DC.ob)"))
            ed.screenshot(os.path.join(shots, 'ground_xray_on.png'))
            report('투시 켬 → 땅 위 지장물 표시 숨김', dc2['txt'] == 0 and dc2['seg'] == 0 and dc2['pts'] == 0, json.dumps(dc2))
            J("(() => { const v = __map3d.V; v.el = 40; v.az = 160; v.d = 55; __map3d.redraw(); })()")
            ed.frames(4)
            time.sleep(0.3)
            ed.screenshot(os.path.join(shots, 'box_3d_xray.png'))
            J("(() => { __map3d.xray(false); const v = __map3d.V; v.el = 89; v.az = 180; v.d = 70; __map3d.redraw(); })()")
            ed.frames(4)
            time.sleep(0.3)
            ed.screenshot(os.path.join(shots, 'ground_az180.png'))
            # ---- 묶음 켜고 끄기 · 지우기
            n_all = J("__map3d.obst().length")
            gid = J("__map3d.obGroups()[0].id")
            J("document.querySelector('#obList .obRow .tg').click()")
            n_off = J("__map3d.obst().length")
            hid = J("localStorage.getItem('rv_ui:obhide')")
            J("document.querySelector('#obList .obRow .tg').click()")
            report('묶음 끔 → 그 줄 빠짐 · 이 PC 기억 · 다시 켬', n_off == n_all - 2 and gid in (hid or '') and J("__map3d.obst().length") == n_all, '%d → %d · %s' % (n_all, n_off, hid))
            ng0 = J("__map3d.obGroups().length")
            x = "document.querySelectorAll('#obList .obRow .obX')[1]"
            J(x + ".click()")
            armed = J(x + ".textContent")
            n0 = len(ed.console)
            J(x + ".click()")
            okc = _wait_cmd(ed, 'remove_obstacles', n0)
            rid = J("window.__host.calls.filter((c) => c.name === 'remove_obstacles').pop().arg")
            pu.remove_obstacles(proj, rid)
            J("window.__hostAck = window.__hostAck || {}; window.__hostAck.remove_obstacles = 1")
            report('× 두 번 (지우기?) → remove_obstacles → 묶음 하나 빠짐', armed == '지우기' and okc and ed.wait_js("__map3d.obGroups().length === %d && __map3d.obGroups().every((g) => g.name !== '상수')" % (ng0 - 1), 8),
                   '%s · %s' % (armed, J("__map3d.obGroups().map((g) => g.name).join(',')")))
            exc = list(ed.exceptions) + [t for k, t in ed.console if k == 'error']
            report('JS 오류 0', not exc, ' | '.join(str(e)[:160] for e in exc[:3]))
    finally:
        _cleanup(proj)
        shutil.rmtree(tmp, ignore_errors=True)
    print('그림:', shots)
