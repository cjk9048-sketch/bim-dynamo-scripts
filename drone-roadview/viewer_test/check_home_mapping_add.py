"""매핑 화면 «사진 넣기» 팝업 닫기(×) · [사진 부르기 / 사진 추가] 시험 (실제 WebView2 · 작은 창 · 매핑은 안 돌림 · JACK 1214).

    python -X utf8 viewer_test\\check_home_mapping_add.py 사진폴더
"""
import json
import os
import sys
import time

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), '..')))
import webview  # noqa: E402
from roadview import app as A  # noqa: E402

PHOTOS = os.path.abspath(sys.argv[1])
FAIL = []


def ok(name, cond, val=None):
    if not cond:
        FAIL.append(name)
    print(('통과 ' if cond else '실패 ') + name + ('' if val is None else ' · ' + json.dumps(val, ensure_ascii=False, default=str)[:260]))
    sys.stdout.flush()


def run(w, api):
    J = w.evaluate_js
    import tempfile
    A.SPEED_FILE = __import__('pathlib').Path(tempfile.mkdtemp()) / 'speed.json'   # 시험이 내 PC 의 예상 시간 기록을 건드리지 않게
    time.sleep(3)
    vis = lambda s: J('(() => { const e = document.querySelector(%s); return !!e && !!e.offsetParent && getComputedStyle(e).display !== "none"; })()' % json.dumps(s))   # noqa: E731
    J('RVMap.open()')
    time.sleep(0.5)
    ok('처음 = 팝업 보임 · × 보임 · 도구 줄 숨김', vis('#mPhotoBox') and vis('#mPhX') and not vis('#mLoad'))
    J('document.getElementById("mPhX").click()')
    ok('× → 팝업 닫힘 · [사진 부르기] 만 보임', not vis('#mPhotoBox') and vis('#mLoad') and not vis('#mArea') and J('document.getElementById("mLoadT").textContent') == '사진 부르기')
    J('document.querySelector(".mstep[data-step=photo]").click()')
    ok('① 사진 단계 누름 → 팝업 다시', vis('#mPhotoBox') and not vis('#mLoad'))
    J('document.getElementById("mPhX").click(); RVMap.close(); RVMap.open()')
    ok('화면 다시 열면 팝업 다시', vis('#mPhotoBox'))
    # 지도 밝기 · 지도 종류 · 숫자 칸 화살표 · 카드 이름 (JACK 1214)
    veil = lambda: float(J('getComputedStyle(document.querySelector("#mp .mveil")).opacity'))   # noqa: E731
    J('document.querySelector("#mp .mveil").style.transition = "none"')          # 작은(숨은) 창에서는 서서히 바뀜이 안 흘러감 → 끄고 잼
    J('document.querySelector(".mstep[data-step=photo]").click()'); time.sleep(0.6)
    v_on = veil(); J('document.getElementById("mPhX").click()'); time.sleep(0.6); v_off = veil()
    ok('팝업 떠 있을 때만 어두운 막 · 닫으면 밝게', v_on > 0.9 and v_off < 0.05, [v_on, v_off])
    ok('지도 종류 단추 (오른쪽 아래) · 처음 = 위성지도', vis('#mBase') and J('document.querySelector("#mBase button.on").textContent') == '위성지도')
    J('document.querySelector("#mBase button[data-base=Base]").click()'); time.sleep(0.5)
    srcs = json.loads(J('JSON.stringify([...document.querySelectorAll("#mMap .tiles img")].map(i => i.src))'))
    ok('일반지도 → 타일 주소 Base · png', bool(srcs) and all('/Base/' in u and u.endswith('.png') for u in srcs) and J('localStorage.getItem("rv.map.base")') == 'Base', [len(srcs)])
    time.sleep(2.5)
    okn = J('[...document.querySelectorAll("#mMap .tiles img")].filter(i => i.complete && i.naturalWidth > 0).length')
    ok('일반지도 그림 실제로 받음', okn > 0, okn)
    J('document.querySelector("#mBase button[data-base=Satellite]").click()'); time.sleep(0.5)
    srcs = json.loads(J('JSON.stringify([...document.querySelectorAll("#mMap .tiles img")].map(i => i.src))'))
    ok('위성지도 → 타일 주소 Satellite · jpeg', bool(srcs) and all('/Satellite/' in u and u.endswith('.jpeg') for u in srcs))
    ok('어두운 화면용 기본 부품 (숫자 칸 화살표)', 'dark' in J('getComputedStyle(document.documentElement).colorScheme'), J('getComputedStyle(document.documentElement).colorScheme'))
    ok('카드 이름 «3D 매핑» · «포인트 클라우드»', J('document.querySelector("#mCards .tcard .cn").textContent') == '3D 매핑'
       and J('document.querySelector("#mCards .tcard [data-o=las]").closest(".tcard").querySelector(".cn").textContent') == '포인트 클라우드(LAS)')
    ok('등고선 «기준 높이» 칸 숨김 · 라벨 · 삭제 칸은 그대로', J('getComputedStyle(document.querySelector("input[data-k=ctBase]").closest(".tr")).display') == 'none'
       and J('getComputedStyle(document.querySelector("input[data-k=ctLabel]").closest(".tr")).display') != 'none')
    # 사진 부르기 → [폴더] [파일] 펴짐 (JACK 1214)
    hid = lambda: J('document.getElementById("mLoadMenu").classList.contains("hide")')   # noqa: E731
    J('document.getElementById("mPhX").click()')
    ok('처음엔 [폴더] [파일] 접힘', hid() is True)
    J('document.getElementById("mLoad").click()')
    ok('[사진 부르기] 누르면 [폴더] [파일] 펴짐', hid() is False and vis('#mLoadDir') and vis('#mLoadFiles')
       and [J('document.getElementById("mLoadDir").textContent.trim()'), J('document.getElementById("mLoadFiles").textContent.trim()')] == ['폴더', '파일'])
    J('document.body.click()')
    ok('바깥을 누르면 접힘', hid() is True)
    calls = []
    api.pick_mapping_folder = lambda: (calls.append('folder'), None)[1]
    api.pick_mapping_files = lambda: (calls.append('files'), None)[1]
    J('document.getElementById("mLoad").click(); document.getElementById("mLoadDir").click()'); time.sleep(0.8)
    J('document.getElementById("mLoad").click(); document.getElementById("mLoadFiles").click()'); time.sleep(0.8)
    ok('[폴더] = 폴더 창 · [파일] = 파일 창 · 누르면 접힘', calls == ['folder', 'files'] and hid() is True, calls)
    del api.pick_mapping_folder, api.pick_mapping_files
    # 예상 시간 = 이 PC 배수 (JACK 1214: 처음 = 사양 어림 · 그 뒤 = 실제 기록으로 배움)
    ok('사양 어림: 기준 PC = 1 · 약한 PC 일수록 큼', A._speed_guess(20, True, 16) == 1.0 and 1.5 < A._speed_guess(8, True, 8) < A._speed_guess(8, False, 0) < A._speed_guess(4, False, 0) <= 8.0,
       [A._speed_guess(8, True, 8), A._speed_guess(8, False, 0), A._speed_guess(4, False, 0)])
    r1 = A._speed_learn('normal', 2.0, 80); r2 = A._speed_learn('normal', 3.0, 80)
    ok('배움: 처음 = 그 값 · 다음 = 반씩 섞음 · 터무니없는 값은 버림', r1['f'] == 2.0 and r2['f'] == 2.5 and r2['n'] == 2 and A._speed_learn('normal', 100.0) is None
       and A._speed_load()['normal']['f'] == 2.5)
    sp = api.sysinfo()['speed']
    ok('장치 정보에 배운 값 + 어림', sp['learned']['normal'] == {'f': 2.5, 'n': 2} and sp['guess'] > 0, sp)
    r_all = api.scan_mapping(PHOTOS)
    files = [os.path.join(PHOTOS, p['name']) for p in r_all['photos']]
    n = len(files)
    first = api.scan_mapping_files(files[:n - 5])
    J('RVMap._test.take(%s)' % json.dumps(first))
    ok('처음 부름 → 작은 칸 · × 숨김 · [사진 추가]', J('RVMap._S.photos.length') == n - 5 and not vis('#mPhX') and vis('#mLoad') and vis('#mArea')
       and J('document.getElementById("mLoadT").textContent') == '사진 추가', J('document.getElementById("mInfo").textContent'))
    # 화면: 예상 시간이 배수만큼 늘고 · 출처 글이 붙음 · [3D 매핑] 이 기준 예상 초를 보냄
    J('RVMap._S.sys = Object.assign({}, RVMap._S.sys || {}, { speed: { learned: {}, guess: 1 } }); RVMap._est()')
    t1 = J('document.getElementById("mp").innerText')
    b1 = J('RVMap._test.baseSec ? RVMap._test.baseSec() : -1')
    J('RVMap._S.q = "normal"; RVMap._S.sys.speed = { learned: { normal: { f: 2.5, n: 2 } }, guess: 1 }; RVMap._est()')
    ok('배운 값이 있으면 «이 PC 실측 기준 (2회)»', '이 PC 실측 기준 (2회)' in J('document.getElementById("mp").innerText') and b1 > 0, b1)
    J('RVMap._S.sys.speed = { learned: {}, guess: 3.3 }; RVMap._est()')
    ok('없으면 «사양 기준 어림 · 첫 실행 후 실측 반영»', '사양 기준 어림 · 첫 실행 후 실측 반영' in J('document.getElementById("mp").innerText'))
    got = []
    api.start_mapping = lambda p: (got.append(p), {'ok': False, 'msg': '시험'})[1]
    J('document.getElementById("mBuild").click()'); time.sleep(1.5)
    ok('[3D 매핑] → 기준 예상 초를 보냄 (배수 안 곱한 값)', bool(got) and abs(got[-1].get('est_sec', 0) - round(b1)) <= 1 and got[-1]['est_sec'] > 60, [got[-1].get('est_sec') if got else None, b1])
    del api.start_mapping
    # 작업이 끝나면 배움: 새로 돌린 매핑만 (앞 단계를 다시 쓴 실행 · 짧은 예상은 안 배움)
    class FakeProc:
        def __init__(self, lines): self.stdout = __import__('io').BytesIO(('\n'.join(lines) + '\n').encode('utf-8'))
        def wait(self): return 0
    def fake_job(lines, est, ago):
        j = A.Job.__new__(A.Job); j.trace = ''; j.kind = 'map'; j.state = 'run'; j.pct = 0; j.line = ''; j.lines = []; j.url = ''; j.out = ''
        j.t0 = time.time() - ago; j.label = ''; j.eta_at = None; j.stage = None; j.inner = False; j.est = est; j.reused = False; j.total = 0
        j.proc = FakeProc(lines); j._read(); return j
    A.SPEED_FILE.unlink()
    fake_job(['10:00:00 특징점 12초', '10:05:00 끝 · 600초'], {'q': 'fast', 'sec': 300.0, 'n': 50}, 600)
    ok('새로 돌린 매핑 600초 ÷ 기준 300초 → 배수 2.0', A._speed_load().get('fast', {}).get('f') == 2.0, A._speed_load())
    fake_job(['10:00:00 특징점 · 지난번 것 씀', '10:00:10 끝 · 10초'], {'q': 'fast', 'sec': 300.0, 'n': 50}, 10)
    fake_job(['10:00:00 끝'], None, 500)
    ok('앞 단계를 다시 쓴 실행 · 예상 없는 실행은 안 배움', A._speed_load()['fast'] == dict(A._speed_load()['fast'], f=2.0, n=1))
    more = api.scan_mapping_files(files[n - 8:])                     # 3장 겹침 + 5장 새것
    nv = json.loads(J('JSON.stringify([document.querySelectorAll("#mMap .ov path.dView").length, document.querySelectorAll("#mMap .ov .dLook, #mMap .ov .dRay").length, document.querySelectorAll("#mMap .ov circle.dShot").length, getComputedStyle(document.querySelector("#mMap .ov path.dView")).stroke])'))
    ok('촬영 방향 = 작은 초록 카메라 뿔 (사진마다 하나 · 노란 점 · 선 없음)', nv[0] == nv[2] > 0 and nv[1] == 0 and '92, 240, 122' in nv[3], nv)
    # 휠 단추 끌기 = 지도 옮기기 (작업 영역 지정이 켜져 있어도 · JACK 1214) · 왼쪽 단추 끌기 = 네모
    drag = """(() => { const el = document.getElementById('mMap'), r = el.getBoundingClientRect(), x = r.left + r.width / 2, y = r.top + r.height / 2;
      const ev = (t, dx, b) => el.dispatchEvent(new PointerEvent(t, { bubbles: true, cancelable: true, pointerId: 1, button: b, buttons: b === 1 ? 4 : 1, clientX: x + dx, clientY: y + dx }));
      el.setPointerCapture = () => {}; ev('pointerdown', 0, %d); ev('pointermove', 60, %d); ev('pointerup', 60, %d); return true; })()"""
    J('if (!document.getElementById("mMap").classList.contains("area")) document.getElementById("mArea").click()')
    st = lambda: json.loads(J('JSON.stringify([RVMap._S.area, !!RVMap._S.range, RVMap._S.sel.size, document.querySelector("#mMap .tiles img") ? document.querySelector("#mMap .tiles img").style.left : ""])'))   # noqa: E731
    s0 = st(); J(drag % (1, 1, 1)); s1 = st()
    ok('휠 단추 끌기 → 영역 안 생김 · 고른 사진 그대로 · 지도는 옮겨짐', s0[0] is True and s1[1] is False and s1[2] == s0[2] and s1[3] != s0[3], [s0, s1])
    J(drag % (0, 0, 0)); s2 = st()
    ok('왼쪽 단추 끌기 → 작업 영역 생김', s2[1] is True, s2)
    J('document.getElementById("mAll").click()')
    ok('[모든 사진] → 작업 영역 지정 풀림 · 영역 없음 · 모두 고름', J('RVMap._S.area') is False and not J('document.getElementById("mArea").classList.contains("on")')
       and not J('document.getElementById("mMap").classList.contains("area")') and J('!RVMap._S.range') and J('RVMap._S.sel.size === RVMap._S.photos.length'))
    J('RVMap._test.addMore(%s)' % json.dumps(more))
    names = json.loads(J('JSON.stringify(RVMap._S.photos.map(p => p.name))'))
    ok('추가 → 겹친 것 빼고 5장 늘어남 · 모두 고름 · 이름 차례', len(names) == n and len(set(names)) == n and names == sorted(names) and J('RVMap._S.sel.size') == n,
       [len(names), J('document.getElementById("mInfo").textContent')])
    J('RVMap._test.addMore(%s)' % json.dumps(more))
    ok('같은 것 다시 → 그대로', J('RVMap._S.photos.length') == n)
    other = dict(more, folder=PHOTOS + '_다른폴더')
    J('RVMap._test.addMore(%s)' % json.dumps(other))
    ok('다른 폴더 → 안 넣음', J('RVMap._S.photos.length') == n and J('RVMap._S.folder') == first['folder'])
    w.destroy()


def main():
    api = A.Api()
    w = webview.create_window('시험', A.HOME_HTML.resolve().as_uri(), js_api=api, width=1500, height=920, minimized=True)
    api._window = w
    webview.start(run, (w, api), gui='edgechromium', private_mode=True)
    print('== %d 실패' % len(FAIL), FAIL)
    return 1 if FAIL else 0


if __name__ == '__main__':
    sys.exit(main())
