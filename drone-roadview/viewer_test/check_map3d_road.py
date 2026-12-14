"""부지정지 안 «도로 작성» 화면 시험 (JACK 1214) — 화면 없는 엣지 (브라우저 보기 = 저장 없이 그리기).
python -X utf8 viewer_test/check_map3d_road.py <3D 매핑 프로젝트의 시험 사본 폴더> [그림 저장 폴더]

주의: 보기 파일 (index.html · viewer/) 을 저장소의 지금 것으로 덮어쓴다 → 시험 사본 폴더에만 쓸 것. 관로가 한 줄 이상 있어야 한다.
도로 = 첫 관로 가운데 점 둘레에 지어낸 꺾은선 (현장 좌표를 시험에 적지 않음).
"""
import json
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


def main():
    if len(sys.argv) < 2 or not os.path.exists(os.path.join(sys.argv[1], "data", "mapping.js")):
        print(__doc__)
        return 2
    proj = pathlib.Path(sys.argv[1]).resolve()
    shots = sys.argv[2] if len(sys.argv) > 2 else None
    shutil.copy2(ROOT / "viewer" / "map3d.html", proj / "index.html")
    for fn in ("map3d.js", "river.js", "cost.js", "road.js"):
        shutil.copy2(ROOT / "viewer" / fn, proj / "viewer" / fn)
    url = (proj / "index.html").as_uri() + "?view=pc"
    prof = os.path.join(os.environ.get("TEMP", "."), "dh_road_prof")
    with Edge(prof, size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
        J = ed.js
        ed.goto(url)
        ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
        ok("도로 셈 모듈 읽힘 · [도로 그리기] 보임 · [도로 SHP] 는 브라우저에서 숨김",
           J("!!window.RV_ROAD && !document.getElementById('gdRoad').hidden && document.getElementById('gdRoadShp').hidden"))
        info = J("""(() => { const m = __map3d, L = m.lines()[0], n = L.pts.length / 3, k = n >> 1, T = m.T(), O = RV_MAPPING.origin;
          return { k, px: L.pts[k * 3] + T[0] + O[0], py: L.pts[k * 3 + 1] + T[1] + O[1], g0: m.gAt(L, k), far: m.gAt(L, 0),
                   d0: Math.hypot(L.pts[0] - L.pts[k * 3], L.pts[1] - L.pts[k * 3 + 1]) }; })()""")
        px, py = info['px'], info['py']
        n0 = len(J("__map3d.gd.sites()"))
        sid = J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f],[%f,%f]] })" % (px - 60, py - 30, px, py, px + 35, py - 50))   # 급한 꺾임 + 짧은 직선 = 기준 반지름 60 m 가 안 들어감
        time.sleep(1.0)
        S = J("__map3d.gd.sites()")
        i = len(S) - 1
        r = J("__map3d.gd.road(%d)" % i)
        ok("도로 추가 (기본 = 국지도로 2차로)", sid is not None and len(S) == n0 + 1 and S[i]['kind'] == 'road' and S[i]['rt'] == 'local' and S[i]['lanes'] == 2, S[i].get('rt'))
        ok("도로 셈 = 길이 · 세모 · 포장 면적", r and not r['bad'] and 90 < r["len"] < 135 and r['tris'] > 100 and abs(r['pave'] - 8 * r['len']) < 1, r and (round(r['len'], 1), r['tris'], round(r['pave'])))
        ok("굽은 곳 둥글림 + 직선 짧아 기준 미달 알림", r and len(r['fillets']) == 1 and any(w.startswith('radius') for w in r['warns']), r and r['warns'][:2])
        ok("3D 그물 · 모델 버리는 범위 만들어짐", J("__map3d.redraw(), true") and ed.wait_js("__map3d.gd.tris() > 100 && __map3d.gd.tex()", 10) and not J("__map3d.gd.err()"), J("__map3d.gd.tris()"))
        # 도로 위 관로 = 도로 면 높이 (관로 땅 높이가 읽는 함수 hAt · 직선 구간 가운데 = 도로 안 · 옆으로 80 m = 밖)
        h = J("""(() => { const m = __map3d, T = m.T(), O = RV_MAPPING.origin, f = (x, y) => m.gd.hAt(x - T[0] - O[0], y - T[1] - O[1]);
          return { on: f(%f, %f), off: f(%f, %f) }; })()""" % (px - 30, py - 15, px - 30 + 80, py - 15 + 160))
        ok("도로 안 = 도로 면 높이 (땅 ±3 m) · 도로 밖 = 없음", h['on'] is not None and abs(h['on'] - info['g0']) < 3.0 and h['off'] is None, h)
        far = J("(() => { const m = __map3d, L = m.lines()[0]; return m.gAt(L, 0); })()")
        if info['d0'] > 80:
            ok("도로 밖 (먼 끝) 관로 땅 높이는 그대로", abs(far - info['far']) < 1e-6)
        # 목록 · 설정 칸
        J("__map3d.gd.pick(%d)" % i)
        time.sleep(0.5)
        row = J("(() => { const e = document.querySelector('#gdList .gdRow.sel'); return e ? e.innerText : ''; })()") or ''
        ok("목록 줄 = 이름 · 종류 · 길이 · 절토 · 성토", '도로 1' in row and '국지도로' in row and '절토' in row and ' m' in row, row.replace('\n', ' | '))
        ok("설정 칸 = 도로 종류 · 숫자 열 칸 · 높이 방식 · 기준 글", J("!!document.getElementById('rd_type') && document.querySelectorAll('#gdSet input[type=number]').length === 10 && !!document.getElementById('rd_pf')")
           and '2015 시행본' in (J("document.getElementById('rdBasis').textContent") or ''), J("document.getElementById('rdBasis').textContent"))
        ok("기준 미달 알림 글 (⚠ 반지름)", '반지름' in (J("document.getElementById('rdWarn').textContent") or ''), J("document.getElementById('rdWarn').textContent"))
        # 중심선 점 끌기 (진짜 마우스 흉내): 끝 점 손잡이를 누르고 60 px 끌었다 뗌
        J("__map3d.gd.pick(%d, true)" % i)
        ed.pump(1.5)
        hs = J("__map3d.gd.roadHandles()")
        h = hs[-1] if hs else None
        if h:
            def mouse(kind, x, y, btn):
                ed.call('Input.dispatchMouseEvent', {'type': kind, 'x': x, 'y': y, 'button': 'left', 'buttons': btn, 'clickCount': 1, 'pointerType': 'mouse'})
            p0 = J("__map3d.gd.sites()[%d].pts" % i)[-1]
            len0 = J("__map3d.gd.road(%d).len" % i)
            mouse('mousePressed', h[0], h[1], 1)
            mid = None
            for k in range(1, 7):
                mouse('mouseMoved', h[0] + 10 * k, h[1] + 4 * k, 1)
                time.sleep(0.08)
                if k == 3:
                    mid = J("__map3d.gd.rdrag()")
            mouse('mouseReleased', h[0] + 60, h[1] + 24, 0)
            time.sleep(0.8)
            p1 = J("__map3d.gd.sites()[%d].pts" % i)[-1]
            len1 = J("__map3d.gd.road(%d).len" % i)
            ok("점 끌기 = 끝 점이 옮겨지고 도로가 다시 셈됨", mid == len(hs) - 1 and abs(p1[0] - p0[0]) + abs(p1[1] - p0[1]) > 0.5 and abs(len1 - len0) > 0.2 and J("__map3d.gd.rdrag()") == -1,
               (mid, [round(p0[0] - p1[0], 1), round(p0[1] - p1[1], 1)], round(len0, 1), '→', round(len1, 1)))
            ok("끌고 난 뒤 그물 · 모델 버리는 범위 다시 만들어짐", ed.wait_js("__map3d.gd.tris() > 100 && __map3d.gd.tex()", 10) and not J("__map3d.gd.err()"))
        else:
            ok("점 끌기 (손잡이 자리)", False, hs)
        # 종류 바꾸기 = 실시간
        J("(() => { const s = document.getElementById('rd_type'); s.value = 'mgmt'; s.dispatchEvent(new Event('change')); })()")
        time.sleep(0.6)
        S2 = J("__map3d.gd.sites()")[i]
        r2 = J("__map3d.gd.road(%d)" % i)
        ok("종류 = 관리용 도로 → 1차로 · 폭 4 m · 반지름 15 로 바로 바뀜", S2['rt'] == 'mgmt' and S2['lanes'] == 1 and S2['rad'] == 15 and abs(r2['pave'] - 4 * r2['len']) < 1, (S2['lanes'], S2['rad'], round(r2['pave'])))
        ok("칸 값도 따라 바뀜 (차로 수 칸 = 1)", J("document.getElementById('rd_lanes').value") == '1')
        # 숫자 바꾸기 = 실시간
        J("(() => { const s = document.getElementById('rd_lw'); s.value = '3.5'; s.dispatchEvent(new Event('input')); })()")
        time.sleep(0.5)
        r3 = J("__map3d.gd.road(%d)" % i)
        ok("차로 폭 3.5 → 포장 면적 바로 늘어남", abs(r3['pave'] - 4.5 * r3['len']) < 1, round(r3['pave']))
        # 높이 방식
        J("(() => { const s = document.getElementById('rd_pf'); s.value = 'ends'; s.dispatchEvent(new Event('change')); })()")
        time.sleep(0.6)
        z0 = J("document.getElementById('rd_z0') ? document.getElementById('rd_z0').value : null")
        ok("높이 = 시점 · 종점 → 두 칸이 지금 계획고로 채워짐", z0 not in (None, ''), z0)
        cut_a = J("__map3d.gd.road(%d)" % i)
        J("(() => { const s = document.getElementById('rd_z0'); s.value = String(Number(s.value) + 3); s.dispatchEvent(new Event('input')); })()")
        time.sleep(0.6)
        cut_b = J("__map3d.gd.road(%d)" % i)
        ok("시점 높이 +3 m → 성토 늘어남 (실시간)", cut_b['fill'] > cut_a['fill'] + 20, (round(cut_a['fill']), '→', round(cut_b['fill'])))
        # 수량 · 공사비
        J("document.getElementById('qkGrade').click()")
        time.sleep(1.0)
        txt = J("(() => { const e = document.getElementById('qkGrade').closest('.cat'); return e ? e.innerText : ''; })()") or ''
        ok("개략공사비 [정지] = 도로 연장 · 도로 포장 줄", '도로 연장' in txt and '도로 포장' in txt, txt.replace('\n', ' | ')[:300])
        # 저장 글 = roads 따로
        D = json.loads(J("(() => { const t = __map3d.gd.text(); return t.slice(t.indexOf('{'), t.lastIndexOf('}') + 1); })()"))
        ok("저장 꼴 = roads 에 도로 · sites 에는 다각형 부지만", len(D.get('roads', [])) == 1 and D['roads'][0]['rt'] == 'mgmt' and all(len(s['pts']) >= 3 for s in D['sites']), list(D))
        if shots:
            J("__map3d.gd.pick(%d, true)" % i)
            ed.pump(2.5)
            ed.screenshot(os.path.join(shots, "road_3d.png"))
        # ---- 보도 · 차선 · 교차로 (JACK 1214): 십자 (+) 와 삼거리 (ㅗ) 를 새로 그려 봄 (앞 시험 도로는 그대로 둠)
        base = len(J("__map3d.gd.sites()"))
        ax, ay = px + 40, py + 60                                           # 앞 시험 도로에서 떨어진 자리
        ra = J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f]], name: '본선' })" % (ax - 70, ay, ax + 70, ay))
        rb = J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f]], name: '가로지름' })" % (ax - 20, ay - 50, ax - 20, ay + 50))
        rc = J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f]], name: '가지' })" % (ax + 30, ay + 55, ax + 30, ay + 3))   # 끝이 본선 중심선 3 m 못 미침
        time.sleep(1.0)
        ia, ib, ic = base, base + 1, base + 2
        J("__map3d.gd.pick(%d)" % ia)
        J("(() => { const s = document.getElementById('rd_walk'); s.value = '1'; s.dispatchEvent(new Event('change')); })()")
        time.sleep(0.6)
        Sa = J("__map3d.gd.sites()[%d]" % ia)
        ok("보도 = 양쪽 → 폭 2 m · 폭 칸 생김", Sa.get('wk') == 2 and J("!!document.getElementById('rd_wk')"), Sa.get('wk'))
        X = J("__map3d.gd.junc()")
        ok("엇갈림 찾음: 사거리 1 · 삼거리 1", X and X['cross'] == 1 and X['tee'] == 1, X)
        zz = J("__map3d.gd.juncZ()")
        ok("엇갈린 점에서 두 도로 높이 같음 (5 cm 안)", zz and all(abs(d) < 0.05 for d in zz), zz and [round(d, 3) for d in zz])
        ok("가지 끝이 본선 중심선까지 늘어남", X and X.get('moved') == 1, X)
        # 줄줄이 엇갈림 (1214 검토): 넷째 도로가 «가로지름» 과 «가지» 를 함께 가로지름 → 모든 엇갈린 점에서 높이가 맞아야 함 (본선부터 차례로 다시 지음)
        rd4 = J("__map3d.gd.addRoad({ pts: [[%f,%f],[%f,%f]], name: '넷째' })" % (ax - 60, ay + 30, ax + 70, ay + 30))
        time.sleep(1.0)
        X4 = J("__map3d.gd.junc()")
        z4 = J("__map3d.gd.juncZ()")
        ok("도로 넷 · 엇갈림 넷 (사거리 3 · 삼거리 1) → 모든 점 높이 맞음 (5 cm 안)", rd4 is not None and X4['cross'] == 3 and X4['tee'] == 1 and z4 and all(abs(d) < 0.05 for d in z4), (X4, z4 and [round(d, 3) for d in z4]))
        J("__map3d.gd.del(%d)" % (base + 3))
        time.sleep(0.5)
        txt = ''
        J("document.getElementById('qkGrade').click()")
        time.sleep(1.0)
        txt = J("(() => { const e = document.getElementById('qkGrade').closest('.cat'); return e ? e.innerText : ''; })()") or ''
        ok("개략공사비 = 보도 포장 (블록) · 도로 경계석 줄", '보도 포장' in txt and '도로 경계석' in txt)
        ok("그물 오류 없음", not J("window.__rdErr || ''") and not J("__map3d.gd.err()") and J("__map3d.gd.tris()") > 1000, J("window.__rdErr || ''"))
        if shots:
            J("__map3d.gd.pick(%d, true)" % ia)
            J("(() => { const v = __map3d.V; v.d = 150; v.el = 62; v.az = 20; __map3d.redraw(); })()")
            ed.pump(2.5)
            ed.screenshot(os.path.join(shots, "road_junction.png"))
            J("__map3d.gd.pick(%d, true)" % ib)                               # 가로지르는 도로 가운데 = 사거리
            J("(() => { const v = __map3d.V; v.d = 42; v.el = 55; v.az = 30; __map3d.redraw(); })()")
            ed.pump(2.0)
            ed.screenshot(os.path.join(shots, "road_junction_near.png"))
            J("__map3d.gd.pick(%d, true)" % ic)                               # 가지 = 삼거리
            J("(() => { const v = __map3d.V; v.d = 75; v.el = 50; v.az = 200; __map3d.redraw(); })()")
            ed.pump(2.0)
            ed.screenshot(os.path.join(shots, "road_tee.png"))
        for k in (ic, ib, ia):
            J("__map3d.gd.del(%d)" % k)
        time.sleep(0.5)
        # 지우기 → 원래 땅
        J("(() => { const S = __map3d.gd.sites(); document.querySelectorAll('#gdList .gdRow')[%d].querySelector('.shDel').click(); })()" % i)
        time.sleep(0.3)
        J("(() => { const b = document.querySelector('#toast button, .toast button'); if (b) b.click(); })()")
        time.sleep(0.8)
        if len(J("__map3d.gd.sites()")) == n0:
            b = J("(() => { const m = __map3d, L = m.lines()[0]; return m.gAt(L, %d); })()" % info['k'])
            ok("도로 지우면 관로 땅 높이 원래대로", abs(b - info['g0']) < 1e-6, round(b, 2))
        else:
            ok("도로 지우기 (알림 단추)", False, "지우기 확인 단추 못 찾음")
        ok("오류 없음", not J("window.__rdErr || ''") and not J("__map3d.gd.err()"), J("window.__rdErr || ''"))
    bad = [n for n, c in RES if not c]
    print("== %d 통과 · %d 실패" % (len(RES) - len(bad), len(bad)), bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
