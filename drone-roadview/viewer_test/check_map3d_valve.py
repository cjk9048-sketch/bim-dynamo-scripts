"""신설관 밸브실 화면 시험 (JACK 1214) — 화면 없는 엣지 (브라우저 보기 = 저장 없이 넣고 바꾸기).
python -X utf8 viewer_test/check_map3d_valve.py <3D 매핑 프로젝트의 시험 사본 폴더> [그림 저장 폴더]

주의: 보기 파일 (index.html · viewer/) 을 저장소의 지금 것으로 덮어쓴다 → 시험 사본 폴더에만 쓸 것. 관로가 한 줄 이상 있어야 한다.
밸브실 = 가장 긴 관로 가운데 (현장 좌표를 시험에 적지 않음) · 스마트폰 보기 시험에 잠깐 쓴 data/valves.js 는 끝에 지움.
"""
import json
import math
import os
import pathlib
import shutil
import sys
import time

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "viewer_test"))
from cdp import Edge  # noqa: E402

RES = []


def ok(name, cond, info=""):
    RES.append((name, bool(cond)))
    print(("통과 " if cond else "실패 ") + name + ("  · " + str(info) if info != "" else ""))
    sys.stdout.flush()


def pit_vol(shape, a0, b0, n, H, steps=400):
    """굴착 부피 손셈 = 깊이를 잘게 나눠 단면 넓이 합 (사각 = (2a)(2b) · 원형 = π a²) · 식 (각뿔대 · 원뿔대) 과 다른 길로 셈."""
    v = 0.0
    for i in range(steps):
        h = (i + 0.5) / steps * H
        a, b = a0 + n * h, b0 + n * h
        v += (4 * a * b if shape == 'rect' else math.pi * a * a) * H / steps
    return v


def near(a, b, tol=0.05):
    return a is not None and b is not None and abs(a - b) <= tol * max(abs(b), 1e-9)


def main():
    if len(sys.argv) < 2 or not os.path.exists(os.path.join(sys.argv[1], "data", "mapping.js")):
        print(__doc__)
        return 2
    proj = pathlib.Path(sys.argv[1]).resolve()
    shots = sys.argv[2] if len(sys.argv) > 2 else None
    if shots:
        os.makedirs(shots, exist_ok=True)
    shutil.copy2(ROOT / "viewer" / "map3d.html", proj / "index.html")
    for fn in ("map3d.js", "river.js", "cost.js", "road.js"):
        shutil.copy2(ROOT / "viewer" / fn, proj / "viewer" / fn)
    vfile = proj / "data" / "valves.js"
    if vfile.exists():
        vfile.unlink()
    url = (proj / "index.html").as_uri()
    prof = os.path.join(os.environ.get("TEMP", "."), "dh_valve_prof")
    saved_text = None
    try:
        with Edge(prof, size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
            J = ed.js
            ed.goto(url + "?view=pc")
            ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
            J("window.__errs = []; window.addEventListener('error', (e) => __errs.push(String(e.message) + ' @' + e.lineno + ':' + e.colno))")
            ok("밸브실 단추 보임 · 처음 목록 비었음", J("!document.getElementById('vcAdd').hidden && __map3d.vc.list().length === 0"))
            z0 = len(J("__map3d.ai.zonePolys()"))
            info = J("""(() => { const m = __map3d, Ls = m.lines().slice().sort((a, b) => b.len - a.len), L = Ls[0];
              return { src: L.src, len: L.len, dia: L.dia, n: m.lines().length }; })()""")
            src, s0, D = info['src'], info['len'] / 2, info['dia']
            # 밸브실 0개 = 수량 표 전과 같음 (갈래 보기에서도 밸브실 줄 숨김 · 토공 소계 = «관로 본공사에 포함»)
            J("__map3d.qShow(true, 'earth')")
            time.sleep(0.5)
            z = J("(() => ({ h: ['q_vc_cut', 'qt_vc_fill'].every((id) => document.getElementById(id).hidden), s: document.getElementById('qSum').innerText }))()")
            ok("밸브실 0개 = 토공 갈래에 밸브실 줄 없음 · 소계 «관로 본공사에 포함»", z['h'] and '관로 본공사에 포함' in z['s'], z)
            J("__map3d.qShow(false)")
            q0 = J("__map3d.rv.lineQty(%d)" % src)
            i0 = J("__map3d.vc.add(%d, %f)" % (src, s0))
            J("__map3d.vc.fold(0, true)")                               # 1221: 세부설정 기본 접힘 (× 앞 ▾) → 펼친 뒤 설정 칸 시험
            J("__map3d.redraw()")
            ed.wait_js("__map3d.vc.tris() > 0", 10)
            L1 = J("__map3d.vc.list()")
            row = J("(() => { const e = document.querySelector('#vcList .vcRow'); return e ? e.innerText : ''; })()") or ''
            ok("넣기 = 목록 1 · 이름 «밸브실 1» · 고름", i0 == 0 and len(L1) == 1 and L1[0]['name'] == '밸브실 1' and '밸브실 1' in row and J("__map3d.vc.sel()") == 0, row)
            v = L1[0]
            # 초안 = 그 관경 (D)의 제수밸브실 표준도 (JACK 1215 · 표는 map3d.js VC_STD — 여기 따로 옮긴 값과 견줌)
            STD = [(350, 2.4, 1.5, 0.25, 0.25, 0.25), (700, 4.1, 2.3, 0.3, 0.35, 0.3), (900, 4.5, 3.5, 0.4, 0.4, 0.4), (1100, 4.7, 4.0, 0.4, 0.4, 0.4), (1350, 4.7, 4.3, 0.4, 0.4, 0.4), (1500, 4.8, 5.0, 0.4, 0.4, 0.4)]
            sd = next((r for r in STD if round(D * 1000) <= r[0]), None)
            ok("처음 값 = 표준도 (사각 · 도로구간 · 길이 × 폭 · 벽) · 여유 0.5 · 비탈 · 가시설 없음 · 깊이 자동",
               sd is not None and v['shape'] == 'rect' and v['road'] is True and abs(v['l'] - sd[1]) < 1e-9 and abs(v['w'] - sd[2]) < 1e-9 and abs(v['wall'] - sd[3]) < 1e-9 and v['margin'] == 0.5 and v['dig'] == 'slope' and v['shore'] is False and v['depth'] is None and v['off'] == 0 and v['h'] is None, v)
            J("__map3d.vc.set(0, { w: 1.5, l: 1.5, wall: 0.2 })")       # 아래 손셈은 작은 치수로 (안 높이 · 슬래브 · 내밈은 표준도 값 그대로)
            tris_rect = J("__map3d.vc.tris()")
            ok("모형 그물 세모 (몸통 + 뚜껑)", tris_rect >= 12 + 2 * 48, tris_rect)
            # 기본 깊이 = 그 자리 관 바닥 − 0.3 m (관 중심 높이는 시험 쪽에서 따로 보간)
            zc = J("""(() => { const m = __map3d, L = m.lines().find((q) => q.src === %d), s = %f; let k = 0;
              while (k + 2 < L.cum.length && L.cum[k + 1] < s) k++; const t = (s - L.cum[k]) / (L.cum[k + 1] - L.cum[k]);
              return m.zcAt(L, k) + (m.zcAt(L, k + 1) - m.zcAt(L, k)) * t; })()""" % (src, s0))
            G = J("__map3d.vc.geo(0)")
            want = max(G['g'] - (zc - D / 2 - 0.4 - G['tbs']), 0.25 + G['ts'] + G['hin'] + G['tbs'])
            ok("기본 깊이 = 큰 쪽 (관 바닥 − 0.4 − 바닥 슬래브 · 표준 0.25 + 윗슬래브 + 안 높이 + 바닥 슬래브)", abs(G['H'] - want) < 0.002 and abs(G['ts'] - sd[4]) < 1e-9 and abs(G['tbs'] - sd[5]) < 1e-9 and G['toe'] == 0.3, (round(G['H'], 3), round(want, 3)))
            ok("몸통 윗면 = 땅 − 0.25 아래 · 맨홀 목 있음", G['zt'] <= G['g'] - 0.25 + 1e-6 and G['neck'] is True, round(G['g'] - G['zt'], 3))
            ok("바깥 = 안 + 2 × 벽 (1.9 × 1.9)", abs(G['W'] - 1.9) < 1e-9 and abs(G['Lo'] - 1.9) < 1e-9, (G['W'], G['Lo']))
            # 비탈 (기울기 = 터파기 설정 n) · 각뿔대
            trn = J("__map3d.tr().n")
            a0, b0 = G['W'] / 2 + 0.3 + 0.5, G['Lo'] / 2 + 0.3 + 0.5          # 굴착 바닥 = 바닥판 (벽 바깥 + 0.3) + 여유 0.5
            TB, base = 0.1, (1.9 + 0.6 + 0.2) ** 2      # 기초 = 버림 콘크리트 0.1 · 넓이 = 바닥판 + 0.1 내밈
            vs = lambda g: (1.9 + 0.6) ** 2 * g['tbs'] + 1.9 * 1.9 * (g['zt'] - g['zb'] - g['tbs']) + (math.pi * 0.5 ** 2 * (g["g"] - g["zt"]) if g['neck'] else 0)
            hv = pit_vol('rect', a0, b0, trn, G['H'] + TB)
            ok("비탈 기울기 = 터파기 설정 값 · 부피 = 각뿔대 손셈 ±5 %", abs(G['nn'] - trn) < 1e-9 and near(G['V'], hv), (round(G['V'], 3), round(hv, 3), 'n', trn))
            ok("되메우기 = 굴착 − 구조물 바깥 부피 · 굴착 = 구덩이 − 관로 겹침", abs(G['fill'] - max(0, G['cut'] - vs(G) - base * 0.1)) < 1e-6 and abs(G['lean'] - base * 0.1) < 1e-9 and 'stone' not in G and abs(G['zx'] - (G['zb'] - TB)) < 1e-9 and 0 < G['ov'] <= G['V'] and abs(G['cut'] - (G['V'] - G['ov'])) < 1e-9,
               (round(G['cut'], 2), round(G['ov'], 2), round(G['fill'], 2)))
            # 직각 = 직육면체
            J("__map3d.vc.set(0, { dig: 'vert' })")
            G = J("__map3d.vc.geo(0)")
            ok("직각 = 직육면체 손셈 ±5 %", G['nn'] == 0 and near(G['V'], (2 * a0) * (2 * b0) * (G['H'] + TB)), (round(G['V'], 3), round(4 * a0 * b0 * G['H'], 3)))
            # 직각 · 가시설 없음 · 깊이 1.5 m 넘음 = ⚠
            J("__map3d.vc.set(0, { depth: 2.0 })")
            ed.wait_js("document.getElementById('vcWarn').textContent.includes('⚠')", 10)
            wt = J("document.getElementById('vcWarn').textContent")
            ok("직각 + 가시설 없음 + 깊이 2.0 = ⚠ (막지 않음)", J("__map3d.vc.geo(0)").get('warn') and '⚠' in (wt or ''), wt)
            # 가시설 있음 = 둘레 × 깊이
            J("__map3d.vc.set(0, { shore: true })")
            G = J("__map3d.vc.geo(0)")
            ok("가시설 있음 = 직각 · 면적 = 둘레 × 깊이", G['vert'] and G['shore'] == 'hpile' and abs(G['sh'] - 4 * (a0 + b0) * (2.0 + TB)) < 1e-6 and not G['warn'], (round(G['sh'], 3), 4 * (a0 + b0) * 2.0))
            # 원형 = 그물 바뀜 · 원뿔대 (비탈) · 원기둥 (가시설)
            J("__map3d.vc.set(0, { shape: 'round', dia: 1.2, shore: false, dig: 'slope', depth: null })")
            J("__map3d.redraw()")
            ed.wait_js("__map3d.vc.tris() !== %d" % tris_rect, 10)
            tris_round = J("__map3d.vc.tris()")
            G = J("__map3d.vc.geo(0)")
            r0 = (1.2 + 0.4) / 2 + 0.5                  # 원형 = 바닥판 없음 (옛 꼴)
            ok("원형으로 = 그물 바뀜 · 굴착은 네모 (각뿔대 손셈 ±5 %) · 구조물 테두리만 원", tris_round != tris_rect and near(G['V'], pit_vol('rect', r0, r0, trn, G['H'] + TB)) and len(G['bot']) == 4 and len(G['top']) == 4 and len(G['out']) == 24, (tris_rect, tris_round, round(G['V'], 3)))
            J("__map3d.vc.set(0, { shore: true })")
            G = J("__map3d.vc.geo(0)")
            ok("원형 가시설 = 직육면체 굴착 · 면적 = 네모 둘레 × 깊이", near(G['V'], 4 * r0 * r0 * (G['H'] + TB)) and abs(G['sh'] - 8 * r0 * (G['H'] + TB)) < 1e-6, round(G['sh'], 3))
            J("__map3d.vc.set(0, { shape: 'rect', shore: false, dig: 'slope' })")
            # 좌우 이동 (타이밸브실 · JACK 1215): 중심이 관에 직각으로 옮겨감 · 자리 x · y 는 관 위 그대로 · 원형 = 무시
            Ga = J("__map3d.vc.geo(0)")
            J("__map3d.vc.set(0, { off: 0.8 })")
            Gb = J("__map3d.vc.geo(0)"); vb = J("__map3d.vc.list()")[0]
            dd = math.hypot(Gb['e'] - Ga['e'], Gb['n'] - Ga['n'])
            ok("좌우 이동 0.8 = 중심 0.8 m 옮김 · 관 위 자리 (x · y) 그대로", abs(dd - 0.8) < 1e-6 and abs(Gb['pe'] - Ga['e']) < 1e-6 and abs(vb['x'] - Ga['e']) < 2e-3 and abs(vb['y'] - Ga['n']) < 2e-3, round(dd, 4))
            J("__map3d.vc.set(0, { shape: 'round' })")
            ok("원형 = 좌우 이동 안 씀", abs(J("__map3d.vc.geo(0)")['e'] - Ga['e']) < 1e-6)
            J("__map3d.vc.set(0, { shape: 'rect', off: 0 })")
            # 가시설 = 종류 (직각일 때만 고름)
            J("__map3d.vc.set(0, { dig: 'vert', shore: 'sheet' })"); ed.wait_js("document.getElementById('vcSh_sheet').classList.contains('on')", 10)
            ok("가시설 종류 = 시트파일 · 단추 켜짐", J("__map3d.vc.geo(0)")['shore'] == 'sheet' and J("document.getElementById('vcSh_sheet').classList.contains('on') && !document.getElementById('vcSh_sheet').disabled"))
            J("document.getElementById('vcSlope').click()"); ed.wait_js("document.getElementById('vcShN').disabled", 10)
            ok("비탈 = 가시설 꺼짐 · 종류 단추 못 고름", J("__map3d.vc.geo(0)")['shore'] is False and J("['vcShN','vcSh_panel','vcSh_hpile','vcSh_sheet'].every((id) => document.getElementById(id).disabled)"))
            # 합집합: 구덩이 목록이 셰이더로 (1 개) · 구덩이 면에 조각 번호
            ok("터파기 합집합에 밸브실 구덩이 1 개", J("__map3d.vc.cutN()") == 1)
            # 설정 칸
            ok("설정 칸 = 모양 · 방향 · 굴착 · 가시설 · 숫자 줄 (가로 · 세로 · 벽 · 깊이 · 여유 · 기울기)",
               J("['vcRound','vcRect','vcSlope','vcVert','vcShN','vcSh_panel','vcSh_hpile','vcSh_sheet','vc_off','vc_w','vc_l','vc_wall','vc_depth','vc_margin','vc_n','vcAuto'].every((id) => !!document.getElementById(id)) && !document.getElementById('vcSet').hidden"))
            J("(() => { const i = document.getElementById('vc_margin'); i.value = '0.8'; i.dispatchEvent(new Event('input')); })()")
            ok("숫자 칸 바꾸면 바로 반영 (여유폭 0.8)", J("__map3d.vc.list()[0].margin") == 0.8)
            ok("마지막으로 쓴 값 기억 (새 밸브실 기본)", J("__map3d.vc.defs().margin") == 0.8)
            # 수량 표
            G = J("__map3d.vc.geo(0)")
            q = J("__map3d.rv.lineQty(%d)" % src)
            ok("수량 줄 (그 관) = 개소 1 · 굴착 · 되메우기 = 셈과 같음", q['vc_n'] == 1 and abs(q['vc_cut'] - G['cut']) < 1e-6 and abs(q['vc_fill'] - G['fill']) < 1e-6, (q['vc_n'], round(q['vc_cut'], 2)))
            ok("임시점용 · 포장 깨기 += 굴착 윗변 − 띠 겹침 (여러 번 읽어도 안 쌓임)", 0 < G['occ'] < G['topA'] and abs(q['tmp'] - q0['tmp'] - G['occ']) < 1e-6 and abs(q['pav'] - q0['pav'] - G['occ']) < 1e-6
               and abs(J("__map3d.rv.lineQty(%d)" % src)['tmp'] - q['tmp']) < 1e-9, (round(G['occ'], 2), round(G['topA'], 2)))
            ok("같은 관 0.5 m 안 = 새로 안 만들고 그것을 고름", J("__map3d.vc.add(%d, %f)" % (src, s0 + 0.3)) == 0 and len(J("__map3d.vc.list()")) == 1)
            J("__map3d.qShow(true, 'earth')")
            time.sleep(0.6)
            t = J("(() => ({ lab: !document.getElementById('q_vc_cut').hidden, v: document.getElementById('qt_vc_cut').textContent, c: (document.getElementById('qc_vc_cut') || {}).className || '' }))()")
            ok("토공 갈래 = 밸브실 터파기 줄 + 단가 줄", t['lab'] and t['v'] not in ('', '-') and 'empty' not in t['c'], t)
            J("__map3d.qShow(true, 'pipe')")
            time.sleep(0.4)
            ok("관로 갈래 = 밸브실 개소 줄", J("!document.getElementById('q_vc_n').hidden && document.getElementById('qt_vc_n').textContent === '1'"), J("document.getElementById('qt_vc_n').textContent"))
            J("__map3d.qShow(false)")
            # 편입용지 · AI 영역 = 굴착 윗변 다각형 더해짐
            ok("임시점용 다각형 (aiZonePolys) 에 굴착 윗변 1개 더해짐", len(J("__map3d.ai.zonePolys()")) == z0 + 1, (z0, len(J("__map3d.ai.zonePolys()"))))
            # 저장 글 · 브라우저 = 저장 호출 없음
            txt = J("__map3d.vc.text()")
            D0 = json.loads(txt[txt.index('{'):txt.rindex('}') + 1])
            ok("저장 글 = window.RV_VALVES · 관 번호 + 거리", txt.startswith('window.RV_VALVES') and D0['version'] == 1 and D0['valves'][0]['src'] == src and abs(D0['valves'][0]['s'] - s0) < 0.01 and 'crs' in D0, D0['valves'][0])
            ok("브라우저 = 저장 호출 없음", J("__map3d.vc.saves()") == 0 and not J("__map3d.vc.saveT()"))
            # 찍기 (화면): 그쪽 보기 → 관 밖 = 거절 · 관 위 (밸브실에서 4 m) = 들어감
            J("document.querySelector('#vcList .shGo').click()")
            J("(() => { const v = __map3d.V; v.d = 25; v.el = 55; __map3d.redraw(); })()")
            ed.pump(1.0)
            J("__map3d.vc.arm(true)")
            ok("찍기 켜짐 (단추 켜짐)", J("__map3d.vc.armed() && document.getElementById('vcAdd').classList.contains('on')"))
            far = J("__map3d.vc.tap(4, 4)")
            ok("관 밖 찍기 = 거절 «관로 위만»", far is False and len(J("__map3d.vc.list()")) == 1 and '관로 위만' in (J("document.getElementById('toast').textContent") or ''))
            p = J("""(() => { const m = __map3d, L = m.lines().find((q) => q.src === %d), s = Math.min(L.len, %f + 4); let k = 0;
              while (k + 2 < L.cum.length && L.cum[k + 1] < s) k++; const t = (s - L.cum[k]) / (L.cum[k + 1] - L.cum[k]), P = L.pts;
              m.view(); return m.toScr(P[k * 3] + (P[k * 3 + 3] - P[k * 3]) * t, P[k * 3 + 1] + (P[k * 3 + 4] - P[k * 3 + 1]) * t, m.gAt(L, k) + (m.gAt(L, k + 1) - m.gAt(L, k)) * t); })()""" % (src, s0))
            hit = J("__map3d.vc.tap(%f, %f)" % (p[0], p[1])) if p else None
            L2 = J("__map3d.vc.list()")
            ok("관 위 찍기 = 들어감 (밸브실 2 · 같은 관 · 4 m 옆)", hit is True and len(L2) == 2 and L2[1]['src'] == src and abs(L2[1]['s'] - (s0 + 4)) < 0.6 and L2[1]['margin'] == 0.8, L2[-1] if L2 else None)
            sp2 = J("__map3d.vc.scr(1)")
            J("""(() => { const c = document.getElementById('c'), r = c.getBoundingClientRect();
              c.dispatchEvent(new MouseEvent('dblclick', { clientX: r.left + %f, clientY: r.top + %f, bubbles: true })); })()""" % (sp2[0], sp2[1]))
            time.sleep(0.3)
            ok("찍는 중 두 번 누르기 = 무시 (밸브실 그대로 · 관로 고치기 안 들어감)", len(J("__map3d.vc.list()")) == 2 and not J("__map3d.ED.on"))
            J("(() => { window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); })()")
            ok("Esc = 찍기 끝", not J("__map3d.vc.armed()"))
            J("__map3d.vc.arm(true); __map3d.setPipes(false)")
            ed.wait_js("!__map3d.vc.armed()", 10)       # 찍기 끝내기는 화면 한 바퀴 (vcUI) 뒤 — 소프트 그래픽은 한 바퀴가 0.3 초 넘기도 함
            ok("관로 보기 끄면 찍기 끝 · 관로 꺼짐 = 안 찍힘", not J("__map3d.vc.armed()") and J("__map3d.vc.tap(%f, %f)" % (p[0], p[1])) is False)
            ok("화면 오류 없음 (여기까지)", J("window.__errs") == [], J("window.__errs"))
            J("__map3d.setPipes(true)")
            # 관 없음 (관 번호가 없는 밸브실) = 목록 «관 없음» · 셈에서 뺌
            J("__map3d.vc.set(1, { src: 99999 })")
            ed.wait_js("(document.querySelectorAll('#vcList .vcRow')[1] || { innerText: '' }).innerText.includes('관 없음')", 10)
            row2 = J("(() => { const e = document.querySelectorAll('#vcList .vcRow')[1]; return e ? e.innerText : ''; })()") or ''
            ok("관 없음 = 목록 표시 · 지우지 않음 · 셈 1 개만", '관 없음' in row2 and len(J("__map3d.vc.list()")) == 2 and J("__map3d.vc.geo(1)") is None and J("__map3d.rv.lineQty(%d)" % src)['vc_n'] == 1, row2)
            J("__map3d.vc.del(1)")
            # 두 번 누르기 = 작은 창
            J("__map3d.xray(false)")
            J("(() => { const v = __map3d.V; v.d = 14; v.el = 60; __map3d.redraw(); })()")
            ed.pump(1.0)
            sp = J("__map3d.vc.scr(0)")
            if sp:
                J("""(() => { const c = document.getElementById('c'), r = c.getBoundingClientRect();
                  c.dispatchEvent(new MouseEvent('dblclick', { clientX: r.left + %f, clientY: r.top + %f, bubbles: true })); })()""" % (sp[0], sp[1]))
            ed.wait_js("!document.getElementById('vcPop').hidden", 10)
            pop = J("(() => { const p = document.getElementById('vcPop'); return { open: !p.hidden, name: document.getElementById('vcPopName').textContent, ins: [...p.querySelectorAll('input')].map((i) => i.id), seg: p.querySelectorAll('.obSeg button').length, ob: getComputedStyle(p).width }; })()")
            ok("두 번 누르기 = 작은 창 (모양 둘 · 가로 · 세로 · 높이)", sp and J("__map3d.vc.pop()") == 0 and pop['open'] and pop['name'] == '밸브실 1' and pop['ins'] == ['vpW', 'vpL', 'vpH'] and pop['seg'] == 2, pop)
            J("(() => { const i = document.getElementById('vpH'); i.value = '2.5'; i.dispatchEvent(new Event('input')); })()")
            ok("창에서 높이 2.5 = 바로 반영", abs(J("__map3d.vc.geo(0)")['H'] - 2.5) < 1e-9)
            J("(() => { const b = document.querySelector('#vcPop .obSeg button[data-k=round]'); b.click(); })()")
            ed.wait_js("__map3d.vc.list()[0].shape === 'round' && [...document.querySelectorAll('#vcPop input')].map((i) => i.id).join(',') === 'vpDia,vpH'", 10)
            ok("창에서 원형 = 지름 칸으로 바뀜", J("__map3d.vc.list()[0].shape") == 'round' and J("[...document.querySelectorAll('#vcPop input')].map((i) => i.id).join(',')") == 'vpDia,vpH')
            J("document.getElementById('vcPopX').click()")
            ok("× = 창 닫힘", J("document.getElementById('vcPop').hidden && __map3d.vc.pop() === -1"))
            J("__map3d.vc.set(0, { shape: 'rect', depth: null })")
            # 그림: 투시 끔 (뚜껑만) · 투시 (몸통) · 터파기 (구덩이 · 비탈 / 가시설)
            if shots:
                J("(() => { const v = __map3d.V; v.d = 9; v.el = 42; __map3d.redraw(); })()")
                ed.pump(2.0)
                ed.screenshot(os.path.join(shots, "valve_lid.png"))
                J("__map3d.xray(true)")
                ed.pump(1.5)
                ed.screenshot(os.path.join(shots, "valve_xray.png"))
            J("__map3d.setMode('trench')")
            J("__map3d.redraw()")
            ed.wait_js("__map3d.vc.pitTris() > 0", 10)
            ok("터파기 보기 = 밸브실 구덩이 면 그려짐", J("__map3d.vc.pitTris()") >= 4 * 2 + 2, J("__map3d.vc.pitTris()"))
            if shots:
                J("__map3d.xray(false)")
                J("(() => { const v = __map3d.V; v.d = 11; v.el = 48; __map3d.redraw(); })()")
                ed.pump(2.0)
                ed.screenshot(os.path.join(shots, "valve_pit_slope.png"))
                J("__map3d.vc.set(0, { shore: true })")
                ed.pump(1.5)
                ed.screenshot(os.path.join(shots, "valve_pit_shore.png"))
                J("__map3d.vc.set(0, { shore: false, shape: 'round' })")
                ed.pump(1.5)
                ed.screenshot(os.path.join(shots, "valve_pit_round.png"))
                J("__map3d.vc.set(0, { shape: 'rect' })")
            J("__map3d.setMode('area')")
            saved_text = J("__map3d.vc.text()")
            # 관을 다시 불러온 것처럼: 저장 자리 (x · y) 와 다른 관 번호 → 가까운 관에 다시 붙임 · 먼 자리 → «관 확인» · 옛 자료 (x · y 없음) = 그대로
            Dv = json.loads(saved_text[saved_text.index('{'):saved_text.rindex('}') + 1])
            v0 = Dv['valves'][0]
            ok("저장 글에 자리 좌표 x · y", isinstance(v0.get('x'), (int, float)) and isinstance(v0.get('y'), (int, float)), (v0.get('x') is not None))
            other = [L for L in range(info['n']) if L != src]
            if other:
                wrong = dict(v0, src=other[0], s=1.0)
                far = dict(v0, id='vfar', name='밸브실 9', x=v0['x'] + 1000.0)
                old = {k: v for k, v in dict(v0, id='vold', name='밸브실 8', src=other[0], s=1.0).items() if k not in ('x', 'y')}
                J("__map3d.vc.load(%s)" % json.dumps({'valves': [wrong, far, old]}))
                Lr = J("__map3d.vc.list()")
                rows = J("[...document.querySelectorAll('#vcList .vcRow')].map((e) => e.innerText)")
                ok("다른 관 번호 + 저장 자리 = 가까운 관에 다시 붙음 (5 m 안)", Lr[0]['src'] == src and abs(Lr[0]['s'] - v0['s']) < 0.05, (Lr[0]['src'], round(Lr[0]['s'], 2)))
                ok("먼 자리 = «⚠ 관 확인» · 지우지 않음 · 셈에서 뺌", J("__map3d.vc.bad()") == ['vfar'] and '관 확인' in rows[1] and J("__map3d.vc.geo(1)") is None and J("__map3d.rv.lineQty(%d)" % src)['vc_n'] == 1, rows[1])
                ok("옛 자료 (x · y 없음) = 그대로", Lr[2]['src'] == other[0] and abs(Lr[2]['s'] - 1.0) < 1e-9)
                J("__map3d.vc.load(%s)" % json.dumps({'valves': [v0]}))
            # 관 자르기: 밸브실보다 10 m 앞에서 자름 → 뒤 조각 (새 번호 · s − 자른 s) · 되돌리기 = 제자리
            sc = v0['s'] - 10
            kt = J("""(() => { const L = __map3d.lines().find((q) => q.src === %d), s = %f; let k = 0; while (k + 2 < L.cum.length && L.cum[k + 1] < s) k++;
              return [k, (s - L.cum[k]) / (L.cum[k + 1] - L.cum[k])]; })()""" % (src, sc))
            nl = J("RV_PIPES.lines.length")
            J("__map3d.pipeCut(%d, %d, %f)" % (src, kt[0], kt[1]))
            time.sleep(0.4)
            Lc = J("__map3d.vc.list()")
            ok("관 자르기 = 자른 점 뒤 밸브실은 뒤 조각 (새 번호 · 거리 − 자른 거리)", Lc[0]['src'] == nl and abs(Lc[0]['s'] - 10) < 0.05 and J("__map3d.vc.geo(0)") is not None, (Lc[0]['src'], round(Lc[0]['s'], 2)))
            J("window.dispatchEvent(new KeyboardEvent('keydown', { key: 'z', code: 'KeyZ', ctrlKey: true }))")
            time.sleep(0.4)
            Lu = J("__map3d.vc.list()")
            ok("되돌리기 = 밸브실도 원래 관 · 원래 거리", Lu[0]['src'] == src and abs(Lu[0]['s'] - v0['s']) < 0.01, (Lu[0]['src'], round(Lu[0]['s'], 2)))
            ok("JS 오류 없음", not ed.exceptions, ed.exceptions[:3])
        # 스마트폰 = 보기만 (저장된 밸브실은 보임 · 넣기 단추 · 설정 숨김)
        vfile.write_text(saved_text, encoding='utf-8')
        with Edge(prof + "_m", size=(420, 860), extra=['--allow-file-access-from-files']) as ed:
            J = ed.js
            ed.goto(url + "?view=mobile")
            ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
            J("__map3d.redraw()")
            ed.pump(1.0)
            m = J("(() => { const b = document.getElementById('vcAdd'), s = document.getElementById('vcSet'); return { add: b.hidden || getComputedStyle(b).display === 'none', set: s.hidden || getComputedStyle(s).display === 'none', n: __map3d.vc.list().length, del: document.querySelectorAll('#vcList .shDel').length, dev: __map3d.dev().dev }; })()")
            ok("스마트폰 = 밸브실 단추 · 설정 · × 숨김 · 읽은 밸브실 1 개", m['dev'] == 'mob' and m['add'] and m['set'] and m['n'] == 1 and m['del'] == 0, m)
            ed.wait_js("__map3d.vc.tris() > 0", 10)
            ok("스마트폰 = 밸브실 모형 보임 (보기만)", J("__map3d.vc.tris()") > 0)
            ok("스마트폰 JS 오류 없음", not ed.exceptions, ed.exceptions[:3])
    finally:
        if vfile.exists():
            vfile.unlink()
    bad = [n for n, c in RES if not c]
    print("== %d 통과 · %d 실패" % (len(RES) - len(bad), len(bad)), bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
