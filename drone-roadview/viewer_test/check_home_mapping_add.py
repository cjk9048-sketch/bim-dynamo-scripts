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
    r_all = api.scan_mapping(PHOTOS)
    files = [os.path.join(PHOTOS, p['name']) for p in r_all['photos']]
    n = len(files)
    first = api.scan_mapping_files(files[:n - 5])
    J('RVMap._test.take(%s)' % json.dumps(first))
    ok('처음 부름 → 작은 칸 · × 숨김 · [사진 추가]', J('RVMap._S.photos.length') == n - 5 and not vis('#mPhX') and vis('#mLoad') and vis('#mArea')
       and J('document.getElementById("mLoadT").textContent') == '사진 추가', J('document.getElementById("mInfo").textContent'))
    more = api.scan_mapping_files(files[n - 8:])                     # 3장 겹침 + 5장 새것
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
