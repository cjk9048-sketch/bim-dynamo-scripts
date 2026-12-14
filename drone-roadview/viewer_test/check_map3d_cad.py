"""지적도 입히기 · 국공유지 범례 · 편입용지 점용 목록 시험 (JACK 1214) — 인터넷 없이 (지어낸 필지) · 화면 없는 엣지.
python -X utf8 viewer_test/check_map3d_cad.py <3D 매핑 프로젝트의 시험 사본 폴더> [그림 저장 폴더]

주의: 보기 파일 (index.html · viewer/) 을 저장소의 지금 것으로 덮어쓴다 → 시험 사본 폴더에만. 관로가 한 줄 이상 있어야 한다.
필지 = 첫 관로 가운데 점 둘레에 지어낸 네모들 (현장 좌표 · 실제 지번을 시험에 적지 않음). 엑셀은 roadview/cadastral.py 로 직접 써서 읽어 봄.
"""
import os
import pathlib
import shutil
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "viewer_test"))
from cdp import Edge  # noqa: E402
from roadview import cadastral as C  # noqa: E402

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
    # 프로그램 쪽: 소유 구분 · 지번 나누기 · 엑셀 (인터넷 없음)
    ok("소유 구분: 국유 · 공유 · 사유 · 섞임 · 모름", [C.own_kind(x) for x in (['02'], ['04'], ['05', '04'], ['01', '06'], ['02', '01'], [], ['99'])]
       == ['nat', 'pub', 'pub', 'pri', 'mix', 'unk', 'unk'])
    ok("지번 글 나누기", C.split_jibun('189 답') == ('189', '답') and C.split_jibun('산45임') == ('산45', '임야') and C.split_jibun('598 도') == ('598', '도로') and C.split_jibun('12-3') == ('12-3', ''))
    ok("상자 나누기 (2 km² 한도)", len(C.split_box((0, 0, 3000, 1000))) == 2 and len(C.split_box((0, 0, 500, 500))) == 1)
    tmp = tempfile.mkdtemp(prefix="dh_cad_")
    try:
        import openpyxl
        xp = os.path.join(tmp, "land.xlsx")
        n = C.write_land_xlsx(xp, {'title': '시험', 'crs': 'EPSG:5186', 'rows': [
            {'jibun': '1 답', 'own': 'pri', 'code': '개인', 'area': 1000, 'perm': 3.5, 'temp': 40},
            {'jibun': '2 도', 'own': 'nat', 'code': '국유지', 'area': 500, 'perm': 10, 'temp': 100, 'road': 30},
            {'jibun': '3 임', 'own': 'pub', 'code': '군유지', 'area': 9000, 'site': 120}]})
        wb = openpyxl.load_workbook(xp)
        ok("엑셀 시트 = 관로 간지 · 관로 · 부지 간지 · 부지", wb.sheetnames == ['관로 간지', '관로', '부지 간지', '부지'], wb.sheetnames)
        ok("간지 제목", wb['관로 간지']['A12'].value == '관로 편입용지 · 점용 목록' and wb['부지 간지']['A12'].value == '부지 편입용지 목록')
        w1, w2 = wb['관로'], wb['부지']
        ok("관로 시트 = 점용 있는 필지만 (2) · 열 = 영구 · 임시", n == 4 and w1['B5'].value == '1' and w1['C6'].value == '도로' and w1['B7'].value is None
           and '영구점용' in w1['G4'].value and '임시점용' in w1['H4'].value and w1['I5'].value == '=SUM(G5:H5)', [c.value for c in w1[4]])
        ok("부지 시트 = 부지 · 도로 있는 필지만 (2)", w2['B5'].value == '2' and w2['B6'].value == '3' and '부지정지' in w2['G4'].value and '도로' in w2['H4'].value)
        ok("소유별 합계 (관로): 국유지 · 사유지 줄", any(r[0].value == '국유지' for r in w1.iter_rows(min_row=9, max_row=16)) and any(r[0].value == '사유지' for r in w1.iter_rows(min_row=9, max_row=16)))
    finally:
        shutil.rmtree(tmp, ignore_errors=True)

    # 화면 쪽
    shutil.copy2(ROOT / "viewer" / "map3d.html", proj / "index.html")
    for fn in ("map3d.js", "river.js", "cost.js", "road.js"):
        shutil.copy2(ROOT / "viewer" / fn, proj / "viewer" / fn)
    had = (proj / "data" / "cadastral.js").exists()
    if had:
        shutil.move(str(proj / "data" / "cadastral.js"), str(proj / "data" / "cadastral.js.bak"))
    try:
        prof = os.path.join(os.environ.get("TEMP", "."), "dh_cad_prof")
        with Edge(prof, size=(1500, 900), extra=['--allow-file-access-from-files']) as ed:
            J = ed.js
            ed.goto((proj / "index.html").as_uri() + "?view=pc")
            ed.wait_js(Edge.NEW + " && window.__map3d && document.getElementById('load').style.display === 'none'", 120)
            ok("지적 자료 없음 + 브라우저 = [지적도] 단추 숨김 · 편입용지 칸 숨김 (프로그램 전용)",
               J("document.getElementById('bCad').hidden && document.querySelector('[data-cat=land]').hidden"))
            # 지어낸 필지 넷: 관로 가운데 점을 꼭짓점으로 하는 60 m 네모 (국유 · 공유 · 사유 · 모름) — 좌표 = 원점 뺀 값
            n = J("""(() => { const m = __map3d, L = m.lines()[0], k = (L.pts.length / 3) >> 1, T = m.T(), x = L.pts[k * 3] + T[0], y = L.pts[k * 3 + 1] + T[1];
              const sq = (a, b, c, d) => [[a, b], [c, b], [c, d], [a, d], [a, b]], O = RV_MAPPING.origin;
              return m.cad.set({ origin: [O[0], O[1]], made: '2026-01-01 00:00', note: '', parcels: [
                { j: '1 도', o: 'nat', c: '국유지', r: [sq(x - 60, y - 60, x, y)] }, { j: '2 구', o: 'pub', c: '군유지', r: [sq(x, y - 60, x + 60, y)] },
                { j: '3 답', o: 'pri', c: '개인', r: [sq(x - 60, y, x, y + 60)] }, { j: '4 전', o: 'zzz', c: '', r: [sq(x, y, x + 60, y + 60)] }] }); })()""")
            ok("필지 넷 읽음 (모르는 구분 = 자료 없음)", n == 4 and J("__map3d.cad.cnt()") == {'nat': 1, 'pub': 1, 'pri': 1, 'unk': 1}, J("__map3d.cad.cnt()"))
            p0 = J("__map3d.cad.paints()")
            J("__map3d.cad.show(true)")
            ed.pump(1.5)
            ok("켬 → 땅 위 그림 다시 그림 · 단추 켜짐", J("__map3d.cad.on()") and J("__map3d.cad.paints()") > p0 and J("document.getElementById('bCad').classList.contains('on')"))
            leg = J("(() => { const e = document.getElementById('cadLegend'); return e && !e.hidden ? e.innerText : ''; })()") or ''
            ok("범례 = 뷰 창에 · 국유지 · 공유지 · 사유지 · 자료 없음 + 필지 수", all(k in leg for k in ('국유지', '공유지', '사유지', '소유 자료 없음', '1필지')), leg.replace('\n', ' | '))
            ok("범례 [다시 받기] = 프로그램 전용 (브라우저에 없음)", J("!document.getElementById('cadRe')"))
            r = J("(() => { const r = __map3d.cad.calc(); return { rows: r.rows, cell: r.cell }; })()")
            rows = r['rows']
            ok("편입 · 점용 셈: 관로가 걸린 필지 줄 · 임시점용 ≥ 영구점용 > 0", len(rows) >= 1 and sum(q['temp'] for q in rows) >= sum(q['perm'] for q in rows) > 0,
               [(q['jibun'], q['perm'], q['temp']) for q in rows])
            ok("필지 면적 = 3,600 m²", all(abs(q['area'] - 3600) < 0.5 for q in rows if q['jibun'][0] in '1234'))
            # 부지 하나를 국유지 네모 안에 → 부지 편입 면적 ≈ 평탄면 + 사면
            J("""(() => { const m = __map3d, L = m.lines()[0], k = (L.pts.length / 3) >> 1, T = m.T(), O = RV_MAPPING.origin, x = L.pts[k * 3] + T[0] + O[0], y = L.pts[k * 3 + 1] + T[1] + O[1];
              m.gd.add({ pts: [[x - 40, y - 40], [x - 20, y - 40], [x - 20, y - 20], [x - 40, y - 20]], name: '시험 부지' }); })()""")
            ed.pump(1.0)
            r2 = J("__map3d.cad.calc().rows")
            site = sum(q['site'] for q in r2)
            ok("부지 넣으면 부지 편입 면적 생김 (평탄면 400 m² 이상)", site >= 399, round(site, 1))
            if shots:
                J("(() => { const v = __map3d.V; v.el = 70; v.d = 200; __map3d.redraw(); })()")
                ed.pump(2.0)
                ed.screenshot(os.path.join(shots, "cad_test.png"))
            J("__map3d.cad.show(false)")
            ed.pump(0.5)
            ok("끔 → 범례 숨김", J("document.getElementById('cadLegend').hidden"))
            ok("오류 없음", not J("window.__errs ? window.__errs.length : 0"))
    finally:
        if had:
            shutil.move(str(proj / "data" / "cadastral.js.bak"), str(proj / "data" / "cadastral.js"))
    bad = [n for n, c in RES if not c]
    print("== %d 통과 · %d 실패" % (len(RES) - len(bad), len(bad)), bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
