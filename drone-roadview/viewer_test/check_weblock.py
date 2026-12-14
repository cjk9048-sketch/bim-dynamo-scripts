"""웹 공유 = 가벼운 조각 + 비밀번호 잠금 시험 (JACK 1214) — 진짜 NAS 없이 이 PC 의 임시 웹 서버 + 화면 없는 엣지.
python -X utf8 viewer_test/check_weblock.py <3D 매핑 프로젝트 폴더> [그림 저장 폴더]

올리기와 같은 길 (share.scan → webpack.web_items → weblock.seal · lock_index) 로 임시 폴더에 «NAS 에 올라갈 것» 을 만들고
  ① 잠근 판: 비밀번호 칸 · 틀린 비밀번호 거절 · 맞는 비밀번호 → 3D 조각 전부 · 서버 파일은 암호문
  ② 안 잠근 판 (가벼운 조각만): 그대로 열림
보기 프로그램은 저장소의 지금 것 (viewer/) 을 쓴다.
"""
import functools
import http.server
import json
import os
import shutil
import sys
import tempfile
import threading
import pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "viewer_test"))
from cdp import Edge  # noqa: E402
from roadview import share, webpack, weblock  # noqa: E402

RES = []
PW = "시험-pw-1214"


def ok(name, cond, info=""):
    RES.append((name, bool(cond)))
    print(("통과 " if cond else "실패 ") + name + ("  · " + str(info) if info != "" else ""))


def build(proj, dst, password):
    """프로젝트 → dst 에 웹 공유본 (password = '' 이면 안 잠금). → (조각 수, 원래 바이트, 올릴 바이트)"""
    items = share.scan(proj)
    before = sum(i[2] for i in items)
    items = webpack.web_items(proj, items, True, log=lambda s: None)
    lock = key = None
    if password:
        lock, key = weblock.new_lock(password)
    total = 0
    for rel, p, sz, mt in items:
        if rel == "index.html" or rel.startswith("viewer/"):
            continue
        with open(p, "rb") as f:
            data = f.read()
        if key and weblock.is_locked_path(rel):
            data = weblock.seal(key, data, rel)
        out = os.path.join(dst, rel)
        os.makedirs(os.path.dirname(out), exist_ok=True)
        with open(out, "wb") as f:
            f.write(data)
        total += len(data)
    os.makedirs(os.path.join(dst, "viewer"), exist_ok=True)
    for fn in ("map3d.js", "river.js", "cost.js", "lock.js"):
        shutil.copy2(ROOT / "viewer" / fn, os.path.join(dst, "viewer", fn))
    if (ROOT / "viewer" / "textures").is_dir():
        shutil.copytree(ROOT / "viewer" / "textures", os.path.join(dst, "viewer", "textures"), dirs_exist_ok=True)
    html = share.bust((ROOT / "viewer" / "map3d.html").read_bytes(), "t1")
    if key:
        html = weblock.lock_index(html, lock, "시험부서", "시험담당", "t1")
    with open(os.path.join(dst, "index.html"), "wb") as f:
        f.write(html)
    with open(os.path.join(dst, "data", "mesh.json"), "rb") as f:
        raw = f.read()
    n = len(json.loads(raw)["tiles"]) if not key else None
    return n, before, total


class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a):
        pass


def serve(folder):
    srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Quiet, directory=folder))
    threading.Thread(target=srv.serve_forever, daemon=True).start()
    return srv


def main():
    if len(sys.argv) < 2 or not os.path.exists(os.path.join(sys.argv[1], "data", "mapping.js")):
        print(__doc__)
        return 2
    proj = os.path.abspath(sys.argv[1])
    shots = sys.argv[2] if len(sys.argv) > 2 else None
    tmp = tempfile.mkdtemp(prefix="dh_weblock_")
    try:
        with open(os.path.join(proj, "data", "mesh.json"), encoding="utf-8") as f:
            tiles = len(json.load(f)["tiles"])
        a, b = os.path.join(tmp, "plain"), os.path.join(tmp, "locked")
        _, before, t_plain = build(proj, a, "")
        _, _, t_lock = build(proj, b, PW)
        ok("올릴 양 줄어듦", t_plain < before, "%.0f MB → %.0f MB" % (before / 1e6, t_plain / 1e6))
        ok("잠금 = 파일마다 28바이트만 늘어남", 0 < t_lock - t_plain < 28 * 400, t_lock - t_plain)
        with open(os.path.join(b, "data", "mapping.js"), "rb") as f:
            ok("서버의 자료 파일 = 암호문 (RV_MAPPING 글자 없음)", b"RV_MAPPING" not in f.read())
        with open(os.path.join(b, "index.html"), "rb") as f:
            h = f.read().decode("utf-8")
        ok("웹 페이지 = 잠금 문만 읽음 (비밀번호 글자 없음)", "viewer/lock.js" in h and h.count("<script src=") == 1 and PW not in h)

        s1, s2 = serve(a), serve(b)
        u1, u2 = "http://127.0.0.1:%d/index.html" % s1.server_address[1], "http://127.0.0.1:%d/index.html" % s2.server_address[1]
        with Edge(os.path.join(tmp, "prof"), size=(1280, 800)) as ed:
            # ② 안 잠근 판
            ed.goto(u1)
            done = ed.wait_js("!!(window.__mesh && window.__mesh.tiles)", timeout=180)
            ok("안 잠근 판: 가벼운 조각으로 3D 열림", done and ed.js("window.__mesh.tiles") == tiles, ed.js("window.__mesh && window.__mesh.tiles"))
            ok("안 잠근 판: 비밀번호 칸 없음", ed.js("!document.getElementById('dhLock')"))
            tris = ed.js("window.__mesh && window.__mesh.tris")
            if shots:
                ed.pump(2.0)
                ed.screenshot(os.path.join(shots, "weblock_plain.png"))
            # ① 잠근 판
            ed.goto(u2)
            ok("잠근 판: 비밀번호 칸 뜸", ed.wait_js("!!document.getElementById('dhLockPw')", timeout=30))
            ok("잠근 판: 문의 = 부서 · 담당자", ed.js("document.querySelector('#dhLock .w').textContent") == "문의: 시험부서 · 시험담당")
            ok("잠근 판: 열기 전 자료 없음", ed.js("typeof window.RV_MAPPING === 'undefined' && !window.__mesh"))
            ed.js("(() => { const i = document.getElementById('dhLockPw'); i.value = '틀린것'; document.querySelector('#dhLock form').requestSubmit(); })()")
            ok("틀린 비밀번호 = 거절", ed.wait_js("document.querySelector('#dhLock .e').textContent === '비밀번호 불일치'", timeout=30))
            ok("거절 뒤에도 자료 없음", ed.js("typeof window.RV_MAPPING === 'undefined'"))
            ed.js("(() => { const i = document.getElementById('dhLockPw'); i.value = %s; document.querySelector('#dhLock form').requestSubmit(); })()" % json.dumps(PW))
            done = ed.wait_js("!!(window.__mesh && window.__mesh.tiles)", timeout=240)
            ok("맞는 비밀번호 = 3D 조각 전부", done and ed.js("window.__mesh.tiles") == tiles, ed.js("window.__mesh && window.__mesh.tiles"))
            ok("잠근 판 세모 수 = 안 잠근 판", ed.js("window.__mesh && window.__mesh.tris") == tris, tris)
            ok("비밀번호 칸 사라짐", ed.js("!document.getElementById('dhLock')"))
            ok("자료 스크립트 풀림 (RV_MAPPING)", ed.js("!!(window.RV_MAPPING && window.RV_MAPPING.origin)"))
            if os.path.exists(os.path.join(proj, "data", "gs", "gs.json")):
                ok("가우시안 자료도 풀려 읽힘", ed.js("fetch('data/gs/gs.json').then((r) => r.json()).then((j) => !!j, () => false)", await_promise=True))
            if shots:
                ed.pump(2.0)
                ed.screenshot(os.path.join(shots, "weblock_locked.png"))
            ed.goto(u2)
            done = ed.wait_js("!!(window.__mesh && window.__mesh.tiles)", timeout=240)
            ok("같은 창 새로 고침 = 다시 안 물음", done and ed.js("!document.getElementById('dhLock')"))
        s1.shutdown(); s2.shutdown()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    bad = [n for n, c in RES if not c]
    print("== %d 통과 · %d 실패" % (len(RES) - len(bad), len(bad)), bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
