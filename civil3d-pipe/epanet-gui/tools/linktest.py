"""DH 연동 통로 시험(받는 쪽 역할) — 화면까지 확인.

사용: python tools/linktest.py <Epanet2w_DH.exe> <INP 파일> <출력 폴더> <링크 ID> <노드 ID>
      [Find 로 고를 링크 ID(111)] [Find 로 고를 노드 ID(21)]
      python tools/linktest.py fail <Epanet2w_DH.exe> tools/linktest_fail.inp <출력 폴더>
      (해석이 실패하는 망: RUNFAIL · Run Status 창 남음)

숨은 창(HWND_MESSAGE)을 만들어 /dhlink=<그 창> 으로 EPANET 을 띄우고,
WM_COPYDATA(dwData = 0x44480001, UTF-8)로 주고받는다. APPDATA · TEMP 는
출력 폴더 안으로 돌려 사용자 설정을 건드리지 않는다.
"""
import ctypes
import ctypes.wintypes as wt
import os
import shutil
import subprocess
import sys
import time

import win32api
import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402

DH = 0x44480001
user32 = ctypes.windll.user32


class COPYDATASTRUCT(ctypes.Structure):
    _fields_ = [('dwData', ctypes.c_size_t), ('cbData', wt.DWORD),
                ('lpData', ctypes.c_void_p)]


GOT = []          # (time, text)
FAILS = []
PASSES = []
UNDECIDED = []    # 판정 못 함(바탕화면 상태 때문에 기대를 정할 수 없음) — 통과로 세지 않음


def wndproc(hwnd, msg, wparam, lparam):
    if msg == win32con.WM_COPYDATA:
        cds = COPYDATASTRUCT.from_address(lparam)
        if cds.dwData == DH:
            txt = ctypes.string_at(cds.lpData, cds.cbData).decode('utf-8')
            GOT.append((time.time(), txt))
            print('  <-', txt)
            return 1
    return win32gui.DefWindowProc(hwnd, msg, wparam, lparam)


def make_receiver():
    wc = win32gui.WNDCLASS()
    wc.lpszClassName = 'DhLinkTestReceiver'
    wc.lpfnWndProc = wndproc
    win32gui.RegisterClass(wc)
    return win32gui.CreateWindow(wc.lpszClassName, 'dh', 0, 0, 0, 0, 0,
                                 win32con.HWND_MESSAGE, 0, 0, None)


def pump(sec):
    end = time.time() + sec
    while time.time() < end:
        win32gui.PumpWaitingMessages()
        time.sleep(0.02)


def wait_for(pred, sec, since=0.0):
    end = time.time() + sec
    while time.time() < end:
        win32gui.PumpWaitingMessages()
        for t, s in GOT:
            if t >= since and pred(s):
                return s
        time.sleep(0.02)
    return None


def send(target, recv, text):
    b = text.encode('utf-8')
    buf = ctypes.create_string_buffer(b)
    cds = COPYDATASTRUCT(DH, len(b), ctypes.cast(buf, ctypes.c_void_p))
    res = ctypes.c_size_t(0)
    t0 = time.time()
    ok = user32.SendMessageTimeoutW(wt.HWND(target), win32con.WM_COPYDATA,
                                    wt.WPARAM(recv), ctypes.byref(cds),
                                    2, 1000, ctypes.byref(res))
    print('  -> %s  [%s, %d ms]' % (text, 'ok' if ok and res.value else 'NO',
                                    (time.time() - t0) * 1000))
    return bool(ok and res.value)


def wheel_msg(app, mw, sx, sy, delta):
    """지도 창에 휠 한 번(WM_MOUSEWHEEL · 화면 좌표 sx, sy). LCL 은 받은 휠을 그 화면 점 밑의 창으로
    넘김(다른 프로그램 창이어도 — win32callback.inc DoMsgMouseWheel · 실측: 사용자가 쓰던 브라우저가
    시험 창 위에 있었음) → 점 밑이 시험이 띄운 EPANET 의 창이 아니면 보내지 않고 «판정 못 함» ·
    False(사용자 프로그램을 건드리지 않게). 휠 자리는 visible_point 로 고름."""
    import win32process
    h = win32gui.WindowFromPoint((sx, sy))
    if win32process.GetWindowThreadProcessId(h)[1] != app.pid:
        undecided('휠: 화면 점 (%d, %d) 밑이 다른 프로그램 창(%s) — 보내지 않음' % (sx, sy, win32gui.GetClassName(h)))
        return False
    win32gui.SendMessage(mw, win32con.WM_MOUSEWHEEL, win32api.MAKELONG(0, delta & 0xFFFF),
                         win32api.MAKELONG(sx & 0xFFFF, sy & 0xFFFF))
    return True


def visible_point(hwnd, cx, cy):
    """창 hwnd 의 클라이언트 점 가운데 화면에서 그 창이 보이는 점(그 화면 점 밑 = hwnd) — (cx, cy) 부터
    지도 곳곳을 차례로 봄 · 없으면 None. 사용자가 다른 프로그램 창을 시험 창 위에 두어도 휠을 쓸 자리.
    (시험 창을 맨 위로 올리는 길은 못 씀 — 앞 창 권한이 없는 프로세스의 창은 바깥에서 맨 위를 걸어도
    남지 않음 · 실측)"""
    l, t, r, b = win32gui.GetClientRect(hwnd)
    cands = [(cx, cy)] + [(int(r * fx), int(b * fy)) for fy in (0.5, 0.3, 0.7, 0.2, 0.8)
                          for fx in (0.5, 0.3, 0.7, 0.15, 0.85, 0.05, 0.95)]
    for x, y in cands:
        if 0 <= x < r and 0 <= y < b and win32gui.WindowFromPoint(win32gui.ClientToScreen(hwnd, (x, y))) == hwnd:
            return x, y
    return None


def check(cond, what):
    print('[%s] %s' % ('통과' if cond else '실패', what))
    (PASSES if cond else FAILS).append(what)


def undecided(what):
    print('[판정 못 함] %s' % what)
    UNDECIDED.append(what)


def summary():
    print('== 통과 %d · 실패 %d · 판정 못 함 %d' % (len(PASSES), len(FAILS), len(UNDECIDED)))
    if FAILS:
        print('== 실패 %d개' % len(FAILS))
    elif UNDECIDED:
        print('== 실패 없음 · 판정 못 함 %d개' % len(UNDECIDED))
    else:
        print('== 모두 통과')


def shift_inp(src, dst, d):
    """Copies an INP file, moving every coordinate by d (x and y)."""
    sec = ''
    lines = []
    with open(src, encoding='latin-1') as f:
        for ln in f.read().splitlines():
            t = ln.split(';')[0].split()
            if ln.strip().startswith('['):
                sec = ln.strip().upper()
            elif d and t and sec in ('[COORDINATES]', '[VERTICES]') and len(t) >= 3:
                ln = '%s %r %r' % (t[0], float(t[1]) + d, float(t[2]) + d)
            elif d and t and sec == '[LABELS]' and len(t) >= 3:
                ln = '%r %r %s' % (float(t[0]) + d, float(t[1]) + d, ' '.join(ln.split()[2:]))
            elif d and t and sec == '[BACKDROP]' and t[0].upper() == 'DIMENSIONS':
                ln = 'DIMENSIONS %r %r %r %r' % tuple(float(v) + d for v in t[1:5])
            lines.append(ln)
    with open(dst, 'w', encoding='latin-1', newline='\r\n') as f:
        f.write('\n'.join(lines) + '\n')


def map_pixels(app, main_hwnd, png):
    """The map's drawing area cut from a shot of the main window — 지도 창의 클라이언트 중 주 창
    MDI 틀 안에 보이는 만큼(0.71b 검토 F8: 전엔 창 테두리를 어림해 잘라 지도 창이 틀 아래로
    내려가면 상태 표시줄의 X,Y 글이 들어와 견줌이 흔들렸음). 지도 창의 보이는 자식 창(FlyOver 이름표 ·
    범례 패널) 자리는 im.info['masks'] 에 적어 small_diff 가 두 그림 모두에서 빼고 견줌 — 이름표는
    마지막 움직임 자리(마우스를 잡거나 놓을 때 Windows 가 진짜 커서 자리로 만든 움직임 포함)에 망
    요소가 있으면 0.5초 뒤 떠 한쪽 그림에만 끼었음(0.71b 검토 중 실측)."""
    from PIL import Image
    mw = map_window(app)
    m0 = win32gui.GetWindowRect(main_hwnd)
    l, t = win32gui.ClientToScreen(mw, (0, 0))
    r, b = win32gui.GetClientRect(mw)[2:]
    box = [l, t, l + r, t + b]
    p = win32gui.GetParent(mw)
    if p and p != main_hwnd:
        pl, pt = win32gui.ClientToScreen(p, (0, 0))
        pr, pb = win32gui.GetClientRect(p)[2:]
        box = [max(box[0], pl), max(box[1], pt), min(box[2], pl + pr), min(box[3], pt + pb)]
    masks = []

    def kid(h, _):
        if win32gui.IsWindowVisible(h):
            r = win32gui.GetWindowRect(h)
            masks.append((r[0] - box[0], r[1] - box[1], r[2] - box[0], r[3] - box[1]))
        return True
    win32gui.EnumChildWindows(mw, kid, None)
    box = (box[0] - m0[0], box[1] - m0[1], box[2] - m0[0], box[3] - m0[1])
    im = Image.open(png).convert('L').crop(box)
    n = sum(1 for v in im.tobytes() if v < 200)
    im.info['masks'] = masks
    return im, n


def small_diff(a, b, limit=24):
    """True when two map pictures differ at most in one small spot (the
    selection mark of the Browser's current object)."""
    from PIL import ImageChops, ImageDraw
    masks = a.info.get('masks', []) + b.info.get('masks', [])
    if masks:
        a, b = a.copy(), b.copy()
        for im in (a, b):
            d = ImageDraw.Draw(im)
            for r in masks:
                d.rectangle((r[0], r[1], r[2] - 1, r[3] - 1), fill=255)
    bb = ImageChops.difference(a, b).getbbox()
    return bb is None or (bb[2] - bb[0] <= limit and bb[3] - bb[1] <= limit)


class GUITHREADINFO(ctypes.Structure):
    _fields_ = [('cbSize', wt.DWORD), ('flags', wt.DWORD), ('hwndActive', wt.HWND),
                ('hwndFocus', wt.HWND), ('hwndCapture', wt.HWND), ('hwndMenuOwner', wt.HWND),
                ('hwndMoveSize', wt.HWND), ('hwndCaret', wt.HWND), ('rcCaret', wt.RECT)]


def capture_of(hwnd):
    """hwnd 의 스레드에서 마우스를 잡은 창(GetGUIThreadInfo · 없으면 0)."""
    gi = GUITHREADINFO()
    gi.cbSize = ctypes.sizeof(GUITHREADINFO)
    user32.GetGUIThreadInfo(user32.GetWindowThreadProcessId(hwnd, None), ctypes.byref(gi))
    return gi.hwndCapture or 0


def popup_auto_length(app, main_hwnd):
    """상태 표시줄 Auto-Length 칸의 오른쪽 메뉴(원본 PopupMenu1)로 Auto-Length 를 바꿈 — 칸에 오른쪽
    누름 · 놓음 → 뜬 메뉴(#32768)에 ↓ · Enter(창 메시지만). 파일을 열 때마다 원본이 끄므로(OpenFile ·
    ini 로는 못 켬) 이 길뿐. 돌려줌 = 바꾼 뒤 칸 글."""
    import win32process
    panel = next((c for c in app.children(main_hwnd)
                  if win32gui.GetWindowText(c).startswith('Auto-Length')), None)
    if not panel:
        return None

    def menus():
        res = []

        def cb(h, _):
            if (win32gui.GetClassName(h) == '#32768' and win32gui.IsWindowVisible(h)
                    and win32process.GetWindowThreadProcessId(h)[1] == app.pid):
                res.append(h)
            return True
        win32gui.EnumWindows(cb, None)
        return res

    lp = win32api.MAKELONG(20, 8)
    win32gui.PostMessage(panel, win32con.WM_RBUTTONDOWN, win32con.MK_RBUTTON, lp)
    win32gui.PostMessage(panel, win32con.WM_RBUTTONUP, 0, lp)
    m = []
    for _ in range(12):
        pump(0.25)
        m = menus()
        if m:
            break
    for vk in ((win32con.VK_DOWN, win32con.VK_RETURN) if m else ()):
        win32gui.PostMessage(m[0], win32con.WM_KEYDOWN, vk, 0)
        win32gui.PostMessage(m[0], win32con.WM_KEYUP, vk, 0)
        pump(0.3)
    pump(0.5)
    for h in menus():                                    # 남은 메뉴는 닫음
        win32gui.PostMessage(h, win32con.WM_KEYDOWN, win32con.VK_ESCAPE, 0)
    return win32gui.GetWindowText(panel)


def export_n1(app, main_hwnd, recv, out, inp, link_id):
    """0.71b 검토 N1 — 캐드는 EXPORTED 를 받을 때까지 같은 EXPORT 를 다시 부탁함(H1). 전: 첫 EXPORT 를
    쓰는 사이 닿은 같은 부탁이 같은 파일을 처음부터 다시 써 EXPORTED 를 받고 읽는 캐드가 잘린 INP 를
    받을 수 있었음. 이제 <이름>.tmp 에 다 쓴 뒤 바꿔 넣고 · 고친 것이 없고 그때 쓴 파일이 그대로면
    다시 쓰지 않음(EXPORTED 만). Q1: 캐드가 읽는 중이라 못 바꾸면 0.1초마다 약 10초까지 다시 ·
    그사이 메시지를 돌림(화면 · PING) · 캐드 명령은 줄에서 기다림 · 그사이 고친 것은 캐드로 안 간
    고침 · 끝내 못 쓰면 EXPORTFAIL · 앞 고침 표시 지킴.
    ⓐ 고친 뒤 같은 EXPORT 를 곧바로 두 번(사이 0 · 2 · 10 ms) — 그동안 0.5 ms 마다 읽은 파일이 늘
       [END] 로 끝남 · 답은 모두 EXPORTED(둘째가 큐에서 합쳐지면 하나) · 마지막 값이 실림.
    ⓑ 캐드가 읽는 중처럼 파일을 열어 둔 채(지우기 공유 없이) 고친 뒤 EXPORT → 여는 동안 답 없음 ·
       PING 곧 PONG · 화면 답함 · 그사이 속성 창에서 고침 → CHANGED · 파일은 앞 것 그대로 · 닫으면 곧
       EXPORTED(고치기 전 값) · 이어 RELOAD → RELOADNO(그사이 고침은 캐드로 안 감).
       10초 넘게 열어 두면 EXPORTFAIL <까닭> · 파일 그대로 · .tmp 안 남음 · RELOAD → RELOADNO(앞
       고침 표시 지킴) · 닫고 다시 EXPORT → 못 간 고침이 실림.
       열어 둔 채 같은 EXPORT 를 한 번 더 → 기다렸다 차례로(끼어들지 않음): 답 EXPORTED 둘 · 둘째는
       다시 안 씀(파일 고친 시각 = 첫째가 쓴 때).
    G1(3차): 열어 둔 채 EXPORT → 기다리는 동안 File › New · Open → 막힘 · 상태 표시줄 알림 · 창 안 뜸 ·
       닫으면 EXPORTED 둘(캐드 파일 = 빈 망 아님) · EPANET 망 그대로.
    3차: 기다리는 동안 윈도 끄기 물음 → «아니오»(미룸) · 끝난 뒤엔 원래 답.
    ⓒ 고친 것 없이 같은 EXPORT → 다시 쓰지 않음(고친 시각 · 파일 번호 그대로) · EXPORTED 만.
       (내가 더함) 다시 읽은 뒤 · 파일을 밖에서 바꾼 뒤에는 다시 씀.
    끝나면 cad_reload(처음 망)."""
    f = os.path.join(out, 'n1_export.inp')
    tag = 'EXPORTED ' + f

    def diam():
        """관 link_id 의 관경(파일 f 에서)."""
        if not os.path.exists(f):
            return None
        with open(f, encoding='cp949', errors='replace') as fh:
            sec = ''
            for ln in fh:
                s = ln.split(';')[0].strip()
                if s.startswith('['):
                    sec = s.upper()
                elif sec == '[PIPES]' and s.split()[:1] == [link_id]:
                    return s.split()[4]

    def stamp():
        st = os.stat(f)
        return st.st_mtime_ns, st.st_ino, st.st_size

    # ⓐ 읽기는 따로 실(스레드)에서 보내기 전부터 계속(캐드처럼) — 둘째 보냄은 EPANET 이 첫째를 쓰는
    # 동안 막히므로 같은 실에서 읽으면 쓰는 때를 놓침
    import threading
    bad, reads, ans = [], [0], []

    def reader(stop, val):
        while not stop.is_set():
            try:
                with open(f, 'rb') as fh:
                    data = fh.read()
                reads[0] += 1
                if not data.rstrip().endswith(b'[END]'):
                    bad.append((val, len(data)))
            except OSError:
                pass
            spin = time.perf_counter() + 0.0004          # 0.4 ms 쉼(파일은 닫은 채 — 바꿔 넣을 틈)
            while time.perf_counter() < spin:
                pass

    for val, gap in (('61', 0), ('62', 0.002), ('63', 0.01)):
        edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, val)
        pump(0.5)
        stop = threading.Event()
        th = threading.Thread(target=reader, args=(stop, val))
        th.start()
        t0 = time.time()
        send(main_hwnd, recv, 'EXPORT ' + f)
        time.sleep(gap)
        send(main_hwnd, recv, 'EXPORT ' + f)
        end = time.time() + 5
        while time.time() < end:
            pump(0.02)
            a = [t for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
            if len(a) >= 2 or (a and time.time() - a[0] > 0.8):
                break
        pump(0.2)
        stop.set()
        th.join()
        ans.append([s for t, s in GOT if t >= t0 and s.startswith('EXPORT')])
    reads = reads[0]
    check(not bad and all(a and set(a) == {tag} and len(a) <= 2 for a in ans) and diam() == '63',
          'N1 ⓐ 고친 뒤 같은 EXPORT 를 곧바로 두 번 × 3 → 읽은 %d번 모두 [END] 로 끝남(잘림 %s) · 답 %s · '
          '마지막 값 %s' % (reads, bad[:3], [len(a) for a in ans], diam()))

    # ⓑ 읽는 중(지우기 공유 없이 열어 둠 — 캐드가 읽는 동안처럼) · 기다리는 동안 SELECT 도 줄에서
    # 기다리므로 속성 창을 먼저 엶
    def ui_alive():
        try:
            win32gui.SendMessageTimeout(main_hwnd, win32con.WM_NULL, 0, 0, win32con.SMTO_ABORTIFHUNG, 500)
            return True
        except Exception:
            return False

    edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '64')
    pump(0.5)
    pw = prop_window(app, main_hwnd, recv, 'LINK', link_id)
    old = open(f, 'rb').read()
    fh = open(f, 'rb')
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    pump(0.5)
    during = [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
    tp = time.time()
    send(main_hwnd, recv, 'PING')
    pong = wait_for(lambda s: s == 'PONG', 1, tp)
    pong_s = next((t for t, s in GOT if t >= tp and s == 'PONG'), tp + 9) - tp
    alive = ui_alive()
    shown = bool(pw) and edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '66', got=pw)
    pump(0.6)
    during += [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
    changed = len([1 for t, s in GOT if t >= t0 and s == 'CHANGED'])
    with open(f, 'rb') as g:
        mid = g.read()
    held = time.time() - t0
    fh.close()
    got = wait_for(lambda s: s.startswith('EXPORT'), 3, t0)
    when = next((t for t, s in GOT if t >= t0 and s == got), t0) - t0
    check(not during and pong == 'PONG' and pong_s < 0.5 and alive and shown and changed >= 1 and mid == old
          and got == tag and diam() == '64' and when >= held - 0.1,
          'N1 · Q1 ⓑ 캐드가 읽는 중(파일 %.1f초 열어 둠)에 고친 뒤 EXPORT → 여는 동안 답 없음 %s · PING → %s(%.2f초) · '
          '화면 답함 %s · 그사이 속성 창에서 고침 %s → CHANGED %d번 · 파일 앞 것 그대로 %s · 닫으면 %s(%.2f초) · '
          '쓴 값 %s(고치기 전 64)' % (held, during, pong, pong_s, alive, shown, changed, mid == old, got, when, diam()))
    t0 = time.time()
    send(main_hwnd, recv, 'RELOAD ' + inp)
    pump(1.5)
    got = [s for t, s in GOT if t >= t0]
    check('RELOADNO' in got, 'N1 · Q1 ⓑ 그사이 고친 것(66)은 캐드로 안 감 → RELOAD → RELOADNO: %s' % got)

    # 10초 넘게 열어 둠 → EXPORTFAIL · 앞 고침 표시(66 — 아직 캐드로 안 감) 지킴
    old = open(f, 'rb').read()
    fh = open(f, 'rb')
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    pump(3)
    alive = ui_alive()
    got = wait_for(lambda s: s.startswith('EXPORT'), 12, t0)
    when = next((t for t, s in GOT if t >= t0 and s == got), t0) - t0
    t1 = time.time()
    send(main_hwnd, recv, 'RELOAD ' + inp)
    pump(1.5)
    got2 = [s for t, s in GOT if t >= t1]
    fh.close()
    check(got is not None and got.startswith('EXPORTFAIL ') and got.endswith(' ' + f) and 9.5 <= when <= 11.5
          and alive and open(f, 'rb').read() == old and not os.path.exists(f + '.tmp') and 'RELOADNO' in got2,
          'N1 · Q1 ⓑ 10초 넘게 열어 두면 → %r(%.1f초) · 기다리는 동안 화면 답함 %s · 파일 앞 것 그대로 · .tmp 안 남음 · '
          '이어 RELOAD → %s(앞 고침 표시 지킴)' % (got, when, alive, got2))
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    got = wait_for(lambda s: s.startswith('EXPORT'), 3, t0)
    check(got == tag and diam() == '66', 'N1 · Q1 ⓑ 닫은 뒤 다시 EXPORT → %s · 새 값 %s(못 간 고침이 남아 있었음)'
          % (got, diam()))

    # 열어 둔 채 같은 EXPORT 를 한 번 더 → 끼어들지 않고 차례로 · 둘째는 다시 안 씀
    edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '67')
    pump(0.5)
    fh = open(f, 'rb')
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    pump(0.5)
    send(main_hwnd, recv, 'EXPORT ' + f)
    pump(0.8)
    during = [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
    tc = time.time()
    fh.close()
    end = time.time() + 4
    while time.time() < end and len([1 for t, s in GOT if t >= t0 and s.startswith('EXPORT')]) < 2:
        pump(0.05)
    pump(0.5)
    ans = [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
    wrote = os.stat(f).st_mtime - t0
    check(not during and ans == [tag, tag] and diam() == '67' and wrote < tc - t0 - 0.5
          and open(f, 'rb').read().rstrip().endswith(b'[END]') and not os.path.exists(f + '.tmp'),
          'N1 · Q1 ⓑ 열어 둔 채 같은 EXPORT 를 한 번 더 → 여는 동안 답 없음 %s · 닫으면 %s · 값 %s · 파일 고친 시각 '
          '+%.2f초(첫째가 쓴 때 · 닫은 때 +%.2f초 — 둘째는 다시 안 씀)' % (during, ans, diam(), wrote, tc - t0))

    # ⓒ 고친 것 없이 같은 EXPORT → 다시 쓰지 않음
    s1 = stamp()
    pump(0.3)
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    got = wait_for(lambda s: s.startswith('EXPORT'), 3, t0)
    s2 = stamp()
    check(got == tag and s1 == s2, 'N1 ⓒ 고친 것 없이 같은 EXPORT → %s · 다시 쓰지 않음(고친 시각 · 파일 번호 · '
          '크기 %s)' % (got, s1 == s2))
    # 밖에서 파일을 바꿈 → 다시 씀
    with open(f, 'ab') as g:
        g.write(b'\r\n')
    s3 = stamp()
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    got = wait_for(lambda s: s.startswith('EXPORT'), 3, t0)
    s4 = stamp()
    check(got == tag and s4 != s3 and s4[2] == s1[2], 'N1 ⓒ 파일을 밖에서 바꾼 뒤 같은 EXPORT → 다시 씀(%s · 크기 %d → %d)'
          % (got, s3[2], s4[2]))
    # 다시 읽은 뒤(망을 새로 엶) → 다시 씀
    t0 = time.time()
    send(main_hwnd, recv, 'RELOAD ' + inp)
    pump(2)
    s5 = stamp()
    send(main_hwnd, recv, 'EXPORT ' + f)
    got = wait_for(lambda s: s.startswith('EXPORT'), 3, t0)
    s6 = stamp()
    check(got == tag and s6 != s5 and diam() != '67', 'N1 ⓒ 다시 읽은 뒤 같은 EXPORT → 다시 씀(%s · 관경 %s)'
          % (got, diam()))

    # 0.71b 3차 G1: 바꿔 넣기를 기다리는 동안 File › New · Open 은 막힘(상태 표시줄 알림 · 창 안 뜸) —
    # 전: New 가 망을 비운 뒤 기다리던 같은 EXPORT(캐드의 다시 부탁)가 빈 망을 캐드로 보냄(검토 exp14).
    # 고친 것 없이 다시 쓰게 하려고 파일을 밖에서 바꿔 둠. (최근 파일 · 불러오기 셋도 같은 막음)
    # 0.71.2 I2: 불러오기 셋(File › Import › Map · Scenario · Network)도 같은 막음인지 잼(최근 파일은
    # 시험 칸의 설정이 비어 있어 줄이 없음 — 같은 DhHoldBlocked 를 거침)
    for mpath in (('New',), ('Open...',), ('Import', 'Map...'), ('Import', 'Scenario...'), ('Import', 'Network...')):
        item = ' › '.join(mpath)
        fx = os.path.join(out, 'g1_%s.inp' % mpath[-1].strip('.').lower())
        t = time.time()
        send(main_hwnd, recv, 'EXPORT ' + fx)
        wait_for(lambda s: s == 'EXPORTED ' + fx, 5, t)
        with open(fx, 'ab') as g:
            g.write(b'\r\n')
        fh = open(fx, 'rb')
        before = set(app.windows())
        t0 = time.time()
        send(main_hwnd, recv, 'EXPORT ' + fx)
        pump(0.5)
        win32gui.PostMessage(main_hwnd, win32con.WM_COMMAND, app.menu_id('File', *mpath), 0)
        pump(1.0)
        new = [(win32gui.GetWindowText(h), win32gui.GetClassName(h)) for h in app.windows() if h not in before]
        note = [win32gui.GetWindowText(c) for c in app.children(main_hwnd)
                if '캐드로 보내는 중' in win32gui.GetWindowText(c)]
        send(main_hwnd, recv, 'EXPORT ' + fx)          # 캐드의 같은 부탁(H1)
        pump(0.3)
        during = [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
        for h in [h for h in app.windows() if h not in before]:     # 못 막았으면 뜬 창(파일 열기 …) 닫음
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        pump(0.3)
        fh.close()
        end = time.time() + 4
        while time.time() < end and len([1 for t, s in GOT if t >= t0 and s.startswith('EXPORT')]) < 2:
            pump(0.05)
        pump(0.3)
        ans = [s for t, s in GOT if t >= t0 and s.startswith('EXPORT')]
        pipes, sec = 0, ''
        with open(fx, encoding='cp949', errors='replace') as g:
            for ln in g:
                t_ = ln.split(';')[0].strip()
                if t_.startswith('['):
                    sec = t_.upper()
                elif t_ and sec == '[PIPES]':
                    pipes += 1
        st = net_state(main_hwnd, recv, out, 'g1_' + mpath[-1].strip('.').lower())
        alive = app.proc.poll() is None
        check(not new and bool(note) and not during and ans == ['EXPORTED ' + fx] * 2 and pipes > 0
              and any(x.split()[0] == link_id for x in st.get('[PIPES]', [])) and alive,
              'G1 파일을 열어 둔 채 EXPORT → 기다리는 동안 File › %s → 막힘(뜬 창 %s · 상태 표시줄 %r) · 여는 동안 '
              '답 없음 %s · 닫으면 %s · 캐드 파일 관 %d개(0 이면 빈 망) · EPANET 망 그대로 %s'
              % (item, new, note[:1], during, [x.split()[0] for x in ans], pipes,
                 any(x.split()[0] == link_id for x in st.get('[PIPES]', []))))

    # 0.71b 3차: 바꿔 넣기를 기다리는 동안 윈도 끄기 물음(WM_QUERYENDSESSION · 숨은 앱 창) → «아니오»
    # (미룸) · 끝나면 원래 답 — LCL 은 끄기에 폼을 닫지 않고 그대로 끝나 쓰던 EXPORT 가 답 없이 사라짐.
    # 물은 뒤엔 WM_ENDSESSION(끄지 않음)으로 마무리.
    aw = win32gui.GetWindow(main_hwnd, win32con.GW_OWNER)

    def ask_end():
        try:
            r = win32gui.SendMessageTimeout(aw, win32con.WM_QUERYENDSESSION, 0, 0,
                                            win32con.SMTO_ABORTIFHUNG, 2000)[1]
        except Exception as e:
            r = repr(e)
        try:
            win32gui.SendMessageTimeout(aw, win32con.WM_ENDSESSION, 0, 0, win32con.SMTO_ABORTIFHUNG, 2000)
        except Exception:
            pass
        return r

    fx = os.path.join(out, 'g1_end.inp')
    t = time.time()
    send(main_hwnd, recv, 'EXPORT ' + fx)
    wait_for(lambda s: s == 'EXPORTED ' + fx, 5, t)
    with open(fx, 'ab') as g:
        g.write(b'\r\n')
    fh = open(fx, 'rb')
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + fx)
    pump(0.5)
    held = ask_end()
    pump(0.3)
    during = [s for t_, s in GOT if t_ >= t0 and s.startswith('EXPORT')]
    fh.close()
    got = wait_for(lambda s: s.startswith('EXPORT'), 4, t0)
    pump(0.3)
    after = ask_end()
    check(aw and held == 0 and not during and got == 'EXPORTED ' + fx and after not in (0, None)
          and isinstance(after, int),
          '파일을 열어 둔 채 EXPORT → 기다리는 동안 윈도 끄기 물음 → %r(0 = 아니오 · 미룸) · 여는 동안 답 없음 %s · '
          '닫으면 %s · 끝난 뒤 물음 → %r(원래 답)' % (held, during, (got or '')[:9], after))
    cad_reload(main_hwnd, recv, out, inp)


def auto_length(app, main_hwnd, recv, out, inp, node_id):
    """0.71b 검토 F5 — Auto-Length(상태 표시줄 오른쪽 메뉴로 켬): 고른 절점을 누르기만(안 움직임) → 이어진
    관 길이 그대로 · CHANGED 없음(전: 누르기만 해도 길이를 다시 재 바꾸고 캐드로 보냄) / 실제로 끌면 →
    이어진 관 길이 다시 셈 + CHANGED(원본 Auto-Length). 끝나면 cad_reload(다시 열면 원본대로 꺼짐)."""
    import re
    status = popup_auto_length(app, main_hwnd)
    check(status == 'Auto-Length On', 'Auto-Length 켬(상태 표시줄 오른쪽 메뉴): %s' % status)
    if status != 'Auto-Length On':
        return
    mw = map_window(app)
    app.menu('View', 'Full Extent')
    pump(1)
    app.menu('Edit', 'Select Object')
    pump(0.5)
    r, b = win32gui.GetClientRect(mw)[2:]
    pa, pb = (10, 10), (r - 10, b - 10)

    def world(x, y):
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x + 1, y))
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x, y))
        for c in app.children(main_hwnd):
            m = re.search(r'X,Y:\s*(-?[\d.]+),\s*(-?[\d.]+)', win32gui.GetWindowText(c))
            if m:
                return float(m.group(1)), float(m.group(2))

    def lengths(st):
        return {p[0]: p[3] for p in (x.split() for x in st.get('[PIPES]', [])) if node_id in p[1:3]}
    wa, wb = world(*pa), world(*pb)
    st0 = net_state(main_hwnd, recv, out, 'autolen0')
    xy = next((x.split() for x in st0.get('[COORDINATES]', []) if x.split()[0] == node_id), None)
    L0 = lengths(st0)
    if not wa or not wb or wb[0] == wa[0] or not xy or not L0:
        check(False, 'Auto-Length 시험 준비(지도 비례 · 절점 %s 좌표 · 이어진 관)' % node_id)
        return
    ppw = (pb[0] - pa[0]) / (wb[0] - wa[0])
    nx = int(round(pa[0] + (float(xy[1]) - wa[0]) * ppw))
    ny = int(round(pa[1] - (float(xy[2]) - wa[1]) * ppw))
    MK = win32con.MK_LBUTTON

    def press(drag, tag):
        """고른 절점을 누름(drag 면 끌고) · 놓음 → (받은 CHANGED, 이어진 관 길이).
        누르기 앞에 절점 자리 움직임 → 0.7초: 원본 BeginSelecting 은 FlyOver 타이머(0.5초)가 마지막
        움직임 자리에서 FindObject 로 정한 SelectedObject 를 봄 — 마우스를 잡거나 놓을 때 Windows 가
        진짜 커서 자리로 만든 움직임(사용자가 움직여도)이 끼면 그 자리가 되어 누름이 끌기로 안 이어짐
        (실측 · 이번 고침과 무관 — F1 변이도 같음 · 실제 마우스는 커서 = 누른 자리)."""
        send(main_hwnd, recv, 'SELECT NODE ' + node_id)
        pump(0.8)
        world(nx, ny)
        pump(0.7)
        t0 = time.time()
        win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, MK, win32api.MAKELONG(nx, ny))
        pump(0.4)
        end = (nx, ny)
        for k in ((1, 2) if drag else ()):
            end = (nx + 10 * k, ny + 6 * k)
            win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(*end))
            pump(0.2)
        win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, win32api.MAKELONG(*end))
        pump(1.5)
        ch_ = [s for t, s in GOT if t >= t0 and s == 'CHANGED']
        return ch_, lengths(net_state(main_hwnd, recv, out, tag))

    # 실제로 끌면 → 다시 셈(원본) — 이 길로 누름이 절점에 닿음을 먼저 보임 · 위 까닭으로 안 끌렸으면
    # (CHANGED 없음 · 길이 그대로) 세 번까지
    for n_try in (1, 2, 3):
        ch, L2 = press(True, 'autolen_drag%d' % n_try)
        if ch or L2 != L0:
            break
    check(ch and L2 and all(L2.get(k) != v for k, v in L0.items()),
          'Auto-Length: 실제로 끌면 → 이어진 관 길이 다시 셈 %s → %s · CHANGED %d번 (%d번째에 끌림)'
          % (L0, L2, len(ch), n_try))
    cad_reload(main_hwnd, recv, out, inp)            # 다시 열면 원본대로 Auto-Length 꺼짐 → 다시 켬
    status = popup_auto_length(app, main_hwnd)
    app.menu('View', 'Full Extent')
    pump(1)
    ch, L1 = press(False, 'autolen_press')
    check(status == 'Auto-Length On' and L1 == L0 and not ch,
          'Auto-Length(%s): 고른 절점 %s 를 누르기만(안 움직임) → 이어진 관 길이 그대로 %s · CHANGED 없음 %s'
          % (status, node_id, L1, ch))
    cad_reload(main_hwnd, recv, out, inp)


def main_view():
    """python tools/linktest.py view <Epanet2w_DH.exe> <tools/linktest_view.inp> <출력 폴더>

    RELOAD keeps the zoomed view when the reloaded network overlaps it and
    shows the full extent when it does not."""
    exe, inp, out = sys.argv[2:5]
    inp, out = os.path.abspath(inp), os.path.abspath(out)   # EPANET 은 bin 에서 뜸 — 상대 경로는 못 찾음
    os.makedirs(out, exist_ok=True)
    far = os.path.join(out, 'far.inp')
    shift_inp(inp, far, 100000.0)
    recv = make_receiver()
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env')
    os.makedirs(env['APPDATA'], exist_ok=True)
    proc = subprocess.Popen([exe, inp, '/dhlink=%X' % recv], env=env,
                            cwd=os.path.dirname(exe))
    app = App.__new__(App)
    app.proc, app.pid, app.main = proc, proc.pid, None
    try:
        hello = wait_for(lambda s: s.startswith('HELLO '), 20)
        check(hello is not None, 'HELLO 받음')
        if not hello:
            return
        main_hwnd = app.main = int(hello.split()[1], 16)
        pump(1.5)
        shots = {}

        def shot(name):
            fn = os.path.join(out, name + '.png')
            app.shot(main_hwnd, fn)
            shots[name] = map_pixels(app, main_hwnd, fn)

        shot('full')
        mw = map_window(app)
        for _ in range(2):                       # View|Zoom In at the centre
            app.menu('View', 'Zoom In')
            pump(0.5)
            r = win32gui.GetClientRect(mw)
            lp = win32api.MAKELONG(r[2] // 2 + 40, r[3] // 2 + 30)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, lp)
            pump(1)
        shot('zoomed')
        for name, f in (('same', inp), ('far', far), ('back', inp)):
            check(send(main_hwnd, recv, 'RELOAD ' + f), 'RELOAD %s 바로 답' % name)
            pump(3)
            shot(name)
        print('   ink full %d · zoomed %d · same %d · far %d · back %d' %
              tuple(shots[n][1] for n in ('full', 'zoomed', 'same', 'far', 'back')))
        # (after RELOAD the Browser's current object J1 is kept and marked on
        #  the map; a freshly opened file shows no mark -> small_diff)
        check(shots['zoomed'][1] > 0 and not small_diff(shots['zoomed'][0], shots['full'][0]),
              '확대됨(전체 보기와 다름)')
        check(small_diff(shots['same'][0], shots['zoomed'][0]),
              'RELOAD(겹치는 망): 확대 범위 그대로(지도 화면 같음)')
        check(small_diff(shots['far'][0], shots['full'][0]),
              'RELOAD(안 겹치는 망): 전체 보기(처음 연 화면과 같음 · 선택 표시만 다름)')
        check(small_diff(shots['back'][0], shots['full'][0]),
              'RELOAD(다시 안 겹침): 전체 보기')
        check(not any(s.startswith('SEL ') for t, s in GOT),
              'RELOAD 로 고른 것이 그대로면 SEL 안 보냄')
        t0 = time.time()
        win32gui.PostMessage(main_hwnd, win32con.WM_CLOSE, 0, 0)
        check(wait_for(lambda s: s == 'BYE', 8, t0) is not None, '닫으면 BYE')
        try:
            proc.wait(8)
        except subprocess.TimeoutExpired:
            pass
        check(proc.poll() is not None, '저장 물음 없이 닫힘')
    finally:
        if proc.poll() is None:
            proc.kill()
    summary()


def map_window(app):
    for c in app.children(app.main):
        if win32gui.GetWindowText(c) == 'Network Map':
            return c
    return None


def inp_geometry(path):
    """INP 의 절점 좌표 · 관(양 끝) · 꺾인 점."""
    coords, pipes, verts, sec = {}, {}, {}, ''
    with open(path, encoding='cp949', errors='replace') as f:
        for ln in f:
            s = ln.split(';')[0].strip()
            if not s:
                continue
            if s.startswith('['):
                sec = s.upper()
                continue
            tk = s.split()
            if sec == '[COORDINATES]' and len(tk) >= 3:
                coords[tk[0]] = (float(tk[1]), float(tk[2]))
            elif sec == '[PIPES]' and len(tk) >= 3:
                pipes[tk[0]] = (tk[1], tk[2])
            elif sec == '[VERTICES]' and len(tk) >= 3:
                verts.setdefault(tk[0], []).append((float(tk[1]), float(tk[2])))
    return coords, pipes, verts


def seg_dist(p, a, b):
    """점 p 에서 선분 ab 까지 거리."""
    dx, dy = b[0] - a[0], b[1] - a[1]
    L2 = dx * dx + dy * dy
    t = 0.0 if L2 == 0 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / L2))
    return ((p[0] - a[0] - t * dx) ** 2 + (p[1] - a[1] - t * dy) ** 2) ** 0.5


# EXPORT 에서 견주는 구역 — 연동 중 모양 편집(JACK 1206 «EPANET의 원래기능은 다되어야해»)이
# 캐드로 가는 INP 에 실리는지 잼
SHAPE_SECS = ('[JUNCTIONS]', '[RESERVOIRS]', '[TANKS]', '[PIPES]', '[PUMPS]', '[VALVES]',
              '[COORDINATES]', '[VERTICES]')


def net_state(main_hwnd, recv, out, tag):
    """EXPORT 로 쓴 지금 관망 — 절점 · 링크 · 좌표 · 꺾인 점 구역의 줄(구역 → 줄 목록).
    EXPORT 는 고침 표시를 끄므로(다음 고침에 CHANGED 를 다시 보냄) CHANGED 는 그 앞에 볼 것."""
    f = os.path.join(out, 'state_%s.inp' % tag)
    if os.path.exists(f):
        os.remove(f)
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    wait_for(lambda s: s == 'EXPORTED ' + f, 10, t0)
    st, sec = {}, ''
    if os.path.exists(f):
        with open(f, encoding='cp949', errors='replace') as fh:
            for ln in fh:
                s = ln.split(';')[0].strip()
                if s.startswith('['):
                    sec = s.upper()
                elif s and sec in SHAPE_SECS:
                    st.setdefault(sec, []).append(' '.join(s.split()))
    return st


def cad_reload(main_hwnd, recv, out, path, wait=3):
    """시험이 고친 망을 처음으로 되돌림: EXPORT 먼저(캐드가 CHANGED 에 받아 가듯) → RELOAD.
    0.71 부터 마지막 EXPORT 뒤에 고친 것이 있으면 EPANET 은 다시 읽지 않고 RELOADNO 를 보냄
    (아직 캐드로 안 간 고침을 지킴) — 고친 뒤 되돌리는 자리는 이 길로."""
    f = os.path.join(out, 'state_before_reload.inp')
    t0 = time.time()
    send(main_hwnd, recv, 'EXPORT ' + f)
    wait_for(lambda s: s == 'EXPORTED ' + f, 10, t0)
    ok = send(main_hwnd, recv, 'RELOAD ' + path)
    pump(wait)
    return ok


def state_diff(a, b):
    """두 net_state 의 다른 구역 이름(보고용)."""
    return [k for k in SHAPE_SECS if a.get(k) != b.get(k)]


def menu_grayed(app, *path):
    """주 메뉴 항목이 흐린가 — Win32 메뉴 상태(GetMenuState)를 바로 읽음(메뉴를 펼치지 않음:
    LCL 은 TMenuItem.Enabled 를 바꿀 때 곧바로 EnableMenuItem 으로 Win32 메뉴에 반영)."""
    mid = app.menu_id(*path)
    st = user32.GetMenuState(win32gui.GetMenu(app.main), mid, win32con.MF_BYCOMMAND) & 0xFFFFFFFF
    return st != 0xFFFFFFFF and bool(st & (win32con.MF_GRAYED | win32con.MF_DISABLED))


def browser_page(app, main_hwnd):
    """Browser 의 Data 쪽(항목 목록 격자와 Add · Delete · Edit 단추가 든 창)."""
    br = next((c for c in app.children(main_hwnd) if win32gui.GetWindowText(c) == 'Browser'), None)
    if not br:
        return None
    grids = [c for c in app.children(br) if win32gui.GetClassName(c) == 'Window'
             and 100 < win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1] < 180]
    if not grids:
        return None
    grid = min(grids, key=lambda c: (win32gui.GetWindowRect(c)[2] - win32gui.GetWindowRect(c)[0])
               * (win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1]))
    return win32gui.GetParent(grid)


def browser_button(page, left, width):
    """Browser Data 쪽 단추 누름(TSpeedButton 은 창이 없어 쪽 창에 보냄 · LFM Top 184 높이 27):
    Add = (11, 27) · Delete = (38, 30) · Edit = (68, 28)."""
    lp = win32api.MAKELONG(left + width // 2, 184 + 13)
    win32gui.PostMessage(page, win32con.WM_LBUTTONDOWN, 1, lp)
    win32gui.PostMessage(page, win32con.WM_LBUTTONUP, 0, lp)


def time_controls(app, main_hwnd):
    """Browser 지도 쪽의 보고 시각 목록(LCLComboBox · 첫 항목 «0:00 Hrs» 꼴)과 그 스크롤 막대 —
    쪽이 숨어 있어도 창은 있음. 못 찾으면 (None, None)."""
    br = next((c for c in app.children(main_hwnd) if win32gui.GetWindowText(c) == 'Browser'), None)
    if not br:
        return None, None

    def first(h):
        n = win32gui.SendMessage(h, 0x149, 0, 0)          # CB_GETLBTEXTLEN
        if n <= 0:
            return ''
        buf = ctypes.create_unicode_buffer(n + 1)
        user32.SendMessageW(h, 0x148, 0, buf)              # CB_GETLBTEXT
        return buf.value
    combos = [c for c in app.children(br) if win32gui.GetClassName(c) == 'LCLComboBox']
    box = next((c for c in combos if 'Hrs' in first(c)), None)
    bar = next((c for c in app.children(br) if win32gui.GetClassName(c) == 'ScrollBar'), None)
    return box, bar


def edit_prop(app, main_hwnd, recv, kind, oid, row, value, got=None):
    """속성 창에서 kind('LINK' | 'NODE') oid 의 row 번째 줄을 value 로 고친다(창 메시지만):
    SELECT → Browser [Edit] → 격자 맨 위로(↑ 키) → row 줄 값 칸에 누름 · 놓음(PropEdit 의
    GridMouseUp 이 그 줄 편집을 엶 · 읽기만인 줄이면 안 엶) → 글 칸에 값 → Enter.
    (격자에 보낸 WM_CHAR Enter 는 LCL 이 바로 앞 ↑ 키의 글자로 여겨 버림 — 그래서 누름 · 놓음)
    돌려줌 = 글 칸이 떴는가(읽기만인 줄이면 False) · 속성 창을 못 찾으면 None.
    got = 먼저 연 prop_window 결과(주면 SELECT 를 안 보냄 — 캐드 명령이 줄에서 기다리는 동안 고칠 때)."""
    if got is None:
        got = prop_window(app, main_hwnd, recv, kind, oid)
    if not got:
        return None
    pe, pgrid, fedit, rh = got

    def key(vk):
        win32gui.PostMessage(pgrid, win32con.WM_KEYDOWN, vk, 0x00480001)
        win32gui.PostMessage(pgrid, win32con.WM_KEYUP, vk, 0xC0480001)

    for _ in range(25):
        key(win32con.VK_UP)
    pump(0.6)
    gw = win32gui.GetClientRect(pgrid)[2]
    lp = win32api.MAKELONG(gw * 3 // 4, row * rh + rh // 2)
    before = set(app.windows())
    win32gui.PostMessage(pgrid, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
    win32gui.PostMessage(pgrid, win32con.WM_LBUTTONUP, 0, lp)
    pump(0.6)
    # 0.69 까지: 편집 칸이 열리자마자 닫히고 «Cannot focus …» 예외 창(PropEdit Resize) — 닫고 못 고침
    oops = [h for h in app.windows() if h not in before and win32gui.GetClassName(h) == '#32770']
    if oops:
        for h in oops:
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        pump(1)
        check(False, '속성 창 편집 칸 열 때 예외 창 없음(PropEdit Resize)')
        return False
    shown = bool(win32gui.IsWindow(fedit) and win32gui.IsWindowVisible(fedit))
    if shown:
        win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, value)
        win32gui.PostMessage(fedit, win32con.WM_CHAR, 13, 0x001C0001)
    pump(1)
    return shown


def prop_window(app, main_hwnd, recv, kind, oid):
    """속성 창을 엶(SELECT → Browser [Edit]) → (창, 격자, 글 칸, 줄 높이) · 못 찾으면 None."""
    send(main_hwnd, recv, 'SELECT %s %s' % (kind, oid))
    pump(1)
    page = browser_page(app, main_hwnd)
    if not page:
        return None
    browser_button(page, 68, 28)
    pump(1.5)
    names = ('Pipe', 'Pump', 'Valve') if kind == 'LINK' else ('Junction', 'Reservoir', 'Tank')
    pe = next((h for h in app.windows() if h != main_hwnd
               and win32gui.GetWindowText(h) in ['%s %s' % (n, oid) for n in names]), None)
    if not pe:
        return None
    kids = app.children(pe)
    fedit = next((c for c in kids if win32gui.GetClassName(c) == 'Edit'
                  and win32gui.GetClassName(win32gui.GetParent(c)) != 'LCLComboBox'), None)
    grids = [c for c in kids if win32gui.GetClassName(c) == 'Window' and win32gui.GetParent(c) != pe]
    if not fedit or not grids:
        return None
    pgrid = max(grids, key=lambda c: win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1])
    # 줄 높이 = 콤보 높이 + 1(PropEdit CreateComponents) · 맨 위 줄이 0
    combo = next((c for c in kids if win32gui.GetClassName(c) == 'LCLComboBox'), None)
    rh = (win32gui.GetWindowRect(combo)[3] - win32gui.GetWindowRect(combo)[1] + 1) if combo else 24
    return pe, pgrid, fedit, rh


def prop_resize(app, main_hwnd, recv, link_id):
    """속성 창 크기를 바꾼 뒤 값 칸 너비(PropEdit Resize · 0.70 검토): 넓힘(한 번에 150 px) ·
    좁힘(되돌림) · 조금씩 넓힘(5 px × 10) 뒤마다 관경 줄 칸을 열어 «칸 너비 = 격자 너비 − 0열 − 1»
    (격자 너비 = 격자 클라이언트 너비 · 0열 = 칸 왼쪽 − 격자 창 왼쪽) · 칸이 열린 채 크기 바꿈 ·
    모두 예외 창 없음. 칸은 Esc 로 닫아 값은 안 바뀜. 전: 첫 Resize 때 격자가 아직 옛 너비인데
    두 번째(같은 크기) Resize 를 건너뛰어 칸이 한 박자 늦었음(150 px 넓혀도 칸 78 = 처음 너비)."""
    got = prop_window(app, main_hwnd, recv, 'LINK', link_id)
    check(got is not None, '속성 창 크기 시험: 관 %s 속성 창 엶' % link_id)
    if not got:
        return
    pe, pgrid, fedit, rh = got
    flags = win32con.SWP_NOMOVE | win32con.SWP_NOZORDER | win32con.SWP_NOACTIVATE

    def key(hwnd, vk):
        win32gui.PostMessage(hwnd, win32con.WM_KEYDOWN, vk, 0x00480001)
        win32gui.PostMessage(hwnd, win32con.WM_KEYUP, vk, 0xC0480001)

    def size(dw, dh=0):
        l, t, r, b = win32gui.GetWindowRect(pe)
        win32gui.SetWindowPos(pe, 0, 0, 0, r - l + dw, b - t + dh, flags)

    def oops(before):
        hs = [h for h in app.windows() if h not in before and win32gui.GetClassName(h) == '#32770']
        names = [win32gui.GetWindowText(h) for h in hs]
        for h in hs:
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        if hs:
            pump(1)
        return names

    def open_check(what):
        for _ in range(25):
            key(pgrid, win32con.VK_UP)
        pump(0.6)
        gw = win32gui.GetClientRect(pgrid)[2]
        lp = win32api.MAKELONG(gw * 3 // 4, 6 * rh + rh // 2)      # 6 = 관경 줄
        before = set(app.windows())
        win32gui.PostMessage(pgrid, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
        win32gui.PostMessage(pgrid, win32con.WM_LBUTTONUP, 0, lp)
        pump(0.8)
        bad = oops(before)
        if not (win32gui.IsWindow(pe) and win32gui.IsWindow(fedit)):
            check(False, '속성 창 %s → 속성 창이 사라짐 · 예외 창 %s' % (what, bad or '없음'))
            return False
        shown = bool(win32gui.IsWindowVisible(fedit))
        fl, ft, fr, fb = win32gui.GetWindowRect(fedit)
        # SetEditBounds: 칸 Left = 격자 Left + CellRect(1).Left(= 0열 너비) — 격자 창 왼쪽 기준
        col0 = fl - win32gui.GetWindowRect(pgrid)[0]
        check(not bad and shown and col0 > 0 and fr - fl == gw - col0 - 1,
              '속성 창 %s → 칸 뜸 %s · 칸 너비 %d = 격자 %d − 0열 %d − 1 · 예외 창 %s'
              % (what, shown, fr - fl, gw, col0, bad or '없음'))
        win32gui.PostMessage(fedit, win32con.WM_KEYDOWN, win32con.VK_ESCAPE, 0x00010001)
        win32gui.PostMessage(fedit, win32con.WM_KEYUP, win32con.VK_ESCAPE, 0xC0010001)
        pump(0.6)
        return True

    l, t, r, b = win32gui.GetWindowRect(pe)
    w0, h0 = r - l, b - t
    try:
        if not open_check('처음'):
            return
        size(150)
        pump(1)
        if not open_check('150 px 넓힌 뒤'):
            return
        size(-150)
        pump(1)
        if not open_check('다시 좁힌 뒤'):
            return
        for _ in range(10):
            size(5)
            pump(0.05)
        pump(0.8)
        if not open_check('5 px × 10 넓힌 뒤'):
            return
        # 칸이 열린 채 크기 바꿈(원본: EditExit 로 닫음) — 예외 창 없음
        for _ in range(25):
            key(pgrid, win32con.VK_UP)
        pump(0.6)
        gw = win32gui.GetClientRect(pgrid)[2]
        lp = win32api.MAKELONG(gw * 3 // 4, 6 * rh + rh // 2)
        win32gui.PostMessage(pgrid, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
        win32gui.PostMessage(pgrid, win32con.WM_LBUTTONUP, 0, lp)
        pump(0.8)
        oops(set(app.windows()) - {h for h in app.windows() if win32gui.GetClassName(h) == '#32770'})
        if not win32gui.IsWindow(pe):
            check(False, '속성 창 칸이 열린 채 크기 바꿈 → 속성 창이 사라짐')
            return
        before = set(app.windows())
        size(-60, 40)
        pump(1)
        bad = oops(before)
        check(not bad, '속성 창 칸이 열린 채 크기 바꿈 → 예외 창 없음 %s' % (bad or ''))
        win32gui.PostMessage(fedit, win32con.WM_KEYDOWN, win32con.VK_ESCAPE, 0x00010001)
        win32gui.PostMessage(fedit, win32con.WM_KEYUP, win32con.VK_ESCAPE, 0xC0010001)
        pump(0.6)
        open_check('열린 채 바꾼 뒤 다시')
    finally:
        if win32gui.IsWindow(pe):          # (옛 판) 예외 뒤 속성 창이 사라질 수 있음
            win32gui.SetWindowPos(pe, 0, 0, 0, w0, h0, flags)
            pump(0.3)
            win32gui.PostMessage(pe, win32con.WM_CLOSE, 0, 0)
            pump(0.5)


def top_keep(app, main_hwnd, recv, link_id):
    """뒤로 갈 때 맨 위 유지(EPANET 쪽 `DhLink.DhAppProc`): LCL 은 앱이 뒤로 갈 때(숨은 앱
    창이 받는 WM_ACTIVATEAPP 0) 제 창들의 맨 위(TOPMOST)를 스스로 푼다. 도킹(PIN 1)이고
    앞으로 가는 앱이 통로 상대(캐드 · 여기서는 이 시험 프로세스)면 같은 메시지 안에서 되걸고,
    다른 프로그램(작업표시줄 Shell_TrayWnd 의 탐색기)이면 원본대로 푼다. 창 분리(PIN 0)면
    상대로 가도 푼다(맨 위 폼 — 여기서는 속성 창 — 이 캐드 · 다른 프로그램 위에 남지 않게).
    옛 판(0.68)은 상대로 가도 풀렸고 0.70 첫 판은 PIN 0 에서도 되걸었음.
    되걸기는 그 순간 앞 창이 있고(GetForegroundWindow ≠ 0) 그 창의 맨 위 주인이 잠기지 않았을
    때만(캐드 모달 창이면 안 가림) — 그렇지 않은 바탕화면 상태면 «유지» 를 기대할 수 없으므로
    통과로 세지 않고 «판정 못 함»으로 셈(0.70 검토: 기대를 «풂»으로 낮춰 통과로 세던 것)."""
    import win32process

    def top(h):
        return bool(win32gui.GetWindowLong(h, win32con.GWL_EXSTYLE) & win32con.WS_EX_TOPMOST)

    def fg_ok():
        fg = win32gui.GetForegroundWindow()
        if not fg:
            return False, '앞 창 없음'
        root = user32.GetAncestor(fg, 3)               # GA_ROOTOWNER
        if root and not win32gui.IsWindowEnabled(root):
            return False, '앞 창의 주인이 잠김(모달)'
        return True, ''

    app_w = win32gui.GetWindow(main_hwnd, win32con.GW_OWNER)
    check(app_w != 0, '숨은 앱 창 찾음(주 창의 주인 %X)' % app_w)
    if not app_w:
        return
    me_tid = win32api.GetCurrentThreadId()
    shell = win32gui.FindWindow('Shell_TrayWnd', None)
    other_tid = win32process.GetWindowThreadProcessId(shell)[0] if shell else 0
    check(other_tid != 0, '작업표시줄(Shell_TrayWnd) 스레드 찾음')

    def away(h, tid, want, name, pin_top=True):
        # 실제처럼 먼저 앞으로 온 뒤(LCL 이 앞서 푼 목록을 되살림) 뒤로 보냄
        win32gui.SendMessage(app_w, win32con.WM_ACTIVATEAPP, 1, me_tid)
        pump(0.3)
        if pin_top:
            win32gui.SetWindowPos(h, win32con.HWND_TOPMOST, 0, 0, 0, 0,
                                  win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE)
            pump(0.3)
        t0 = top(h)
        ok, why = fg_ok()
        win32gui.SendMessage(app_w, win32con.WM_ACTIVATEAPP, 0, tid)
        pump(0.3)
        if want and not ok:
            undecided('뒤로 감 — %s: 바탕화면 %s → «유지» 기대를 못 정함(맨 위 %s)' % (name, why, top(h)))
            return
        check(t0 and top(h) == want, '뒤로 감 — %s: 맨 위 %s(기대 %s)' % (name, top(h), want))

    pe = None
    try:
        for name, tid, want in (('캐드(통로 상대)로', me_tid, True),
                                ('다른 프로그램(탐색기)으로', other_tid, False),
                                ('다시 캐드로', me_tid, True)):
            away(main_hwnd, tid, want, name)
        win32gui.SetWindowPos(main_hwnd, win32con.HWND_NOTOPMOST, 0, 0, 0, 0,
                              win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE)
        # 맨 위 폼(속성 창 · fsStayOnTop — LCL 이 앞으로 올 때 맨 위를 되걸음)
        got = prop_window(app, main_hwnd, recv, 'LINK', link_id)
        check(got is not None, '맨 위 시험: 속성 창 엶')
        if not got:
            return
        pe = got[0]
        for pin, name, tid, want in (('0', 'PIN 0(창 분리) · 속성 창 · 캐드로', me_tid, False),
                                     ('0', 'PIN 0 · 속성 창 · 다른 프로그램으로', other_tid, False),
                                     ('1', 'PIN 1(도킹) · 속성 창 · 캐드로', me_tid, True),
                                     ('1', 'PIN 1 · 속성 창 · 다른 프로그램으로', other_tid, False)):
            send(main_hwnd, recv, 'PIN ' + pin)
            pump(0.3)
            away(pe, tid, want, name, pin_top=False)
    finally:
        send(main_hwnd, recv, 'PIN 1')
        win32gui.SendMessage(app_w, win32con.WM_ACTIVATEAPP, 1, me_tid)
        pump(0.3)
        if pe:
            win32gui.PostMessage(pe, win32con.WM_CLOSE, 0, 0)
            pump(0.5)
        win32gui.SetWindowPos(main_hwnd, win32con.HWND_NOTOPMOST, 0, 0, 0, 0,
                              win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE)


def dh_1205(app, main_hwnd, recv, mw, inp, out, ex_path, link_id):
    """JACK 1205 실사용 (2) — 연동으로 띄웠을 때:
    ① 휠: 커서 밑 월드 좌표가 확대 앞뒤로 같음 · 창을 화면 오른쪽 아래(도킹 자리)로
       옮겨도 확대됨(전: LCL 이 이미 클라이언트 좌표로 준 MousePos 를 한 번 더 바꿔
       지도 밖으로 보고 그냥 빠짐).
    ② Esc: 고른 것 풂(SEL NONE) · 그리던 링크 취소 · 도구 = Select Object · 다시 읽어도 풀린 채.
       0.71b 검토 F4: 그리는 중(손 뗌) 받은 RELOAD · EXPORT 는 기다리며 상태 표시줄에 «캐드 명령 대기 —
       그리기를 끝내거나 Esc» · Esc 뒤 곧 처리 · 알림 지움.
    ③ 펌프 · 밸브 도구로 관 위(절점 아님)를 찍으면 ADDON <PUMP|VALVE> <x> <y> <gap> <관 ID>
       (관을 끊는 일은 캐드) · 도구는 그대로 · 캐드가 다시 보내도(RELOAD) 그대로.
    ④ JACK 1206 «EPANET의 원래기능은 다되어야해»: 연동 중에도 모양 편집이 원본대로 됨 — 절점 끌기 ·
       꺾인 점 · 새 링크(관 · 밸브) · 빈 곳 새 절점 · 지우기(Browser · Del · 영역 — 원본 확인 창 Yes) ·
       Browser Add · 속성 창 좌표 · ID · Start Node · Import Map · Import Scenario(좌표 · 꺾인 점 ·
       관경 — [COORDINATES] 가 맨 앞이어도 예외 없음 · 수질 구역 뒤여도) — 편집마다 CHANGED(캐드가
       EXPORT 로 받아 감) · 앞뒤 EXPORT 를 견줘 바뀐 내용이 실림 · 다른 창 없음 · 끝나면 RELOAD.
    ⑤ JACK 1206 휠 줌 아웃: 전체 범위(100%)에서 멈추지 않고 1% 까지 · 커서 밑 점 고정 · 100% 를
       건너가는 한 칸은 100% 에서 멈춤 · 전체 범위보다 줄이면 View › Zoom Out 흐림(눌러도 확대 안 됨) ·
       Zoom In → Zoom Out 이 앞 단계로 · 처음 지도 범위 밖에 놓은 새 절점을 휠로 찾아가 고름 ·
       RELOAD 가 줄인 화면을 지킴(같은 망 · 지도 크기가 커진 망 — 확대 % 는 새 전체 범위 기준 ·
       전체 범위(100%)에서 RELOAD 해도). 0.71b 검토 7번 — 개관 지도(찍은 그림 · 창 메시지): 전체 범위보다
       줄이면 빨간 네모 숨김 · 끌어도 지도 그대로 · Zoom In 두 번 → 네모 · 네모 끌면 지도 옮김 · 화면을
       전체 범위 왼쪽 밖으로 → 나간 변을 안쪽 끝에(세로 빨간 줄).
    ⑥ 0.71 검토: 손짓 중 캐드 명령 — 절점을 끄는 동안 CHANGED 없음(놓은 뒤 한 번) · 끄는 도중
       EXPORT 는 놓을 때까지 기다려 놓은 자리를 씀 · 끄는 도중 RELOAD 는 기다렸다가 놓은 뒤
       RELOADNO(끈 고침이 아직 캐드로 안 감) · 꺾인 점 고치기 중 RELOAD 뒤에도 그 모드 ·
       Import Map 이 파일에 없는 관의 꺾인 점 차례를 안 바꿈 · 파일의 꺾인 점은 파일 차례로.
       0.71b 검토 F1: 누른 채 잡음을 잃으면(WM_CANCELMODE) 끌기를 그 자리에서 마무리 → EXPORT 곧(끈
       자리) · RELOAD 곧 · 잃은 채 곧바로 빈 곳을 누르고 놓아도 오류 창 없음.
    상태 표시줄의 X,Y 칸(지도 위 마우스 자리의 월드 좌표)과 확대 % 칸을 읽어 잰다.
    맨 위(TOPMOST)는 도구 단추를 누를 때 · 휠을 보낼 때만(사용자 화면을 오래 가리지 않게)."""
    import re
    xy_panel = zoom_panel = None
    for c in app.children(main_hwnd):
        t = win32gui.GetWindowText(c)
        if t.lstrip().startswith('X'):
            xy_panel = c
        elif re.fullmatch(r'\d+%', t):
            zoom_panel = c
    check(xy_panel is not None and zoom_panel is not None, '상태 표시줄 X,Y 칸 · 확대 % 칸 찾음')
    if not xy_panel or not zoom_panel:
        return

    def world(x, y):
        """지도 클라이언트 점 (x, y) 의 월드 좌표(상태 표시줄) · 소수 자리. LCL 은 바로 앞과 같은 자리
        움직임을 버리므로(win32callback DoMsgMouseMove) 옆 점을 먼저 보냄 — 전: 휠 앞뒤 같은 점을 읽으면
        뒤 값이 옛 글 그대로라 «커서 밑 점 같음»이 늘 참(0.71b 검토 중 찾음)."""
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x + 1, y))
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x, y))
        m = re.search(r'X,Y:\s*(-?[\d.]+),\s*(-?[\d.]+)', win32gui.GetWindowText(xy_panel))
        if not m:
            return None
        d = len(m.group(1).split('.')[1]) if '.' in m.group(1) else 0
        return float(m.group(1)), float(m.group(2)), d

    def zoom():
        return int(win32gui.GetWindowText(zoom_panel).rstrip('%') or 0)

    top = [False]

    def on_top(up):
        """맨 위(TOPMOST)는 필요할 때만 — LCL 도구 단추는 «마우스가 안에 있음»을 화면 맨 위 창으로
        판정 · 휠은 그 화면 점 밑 창으로 감. 그 밖엔 내려 둠(시험 창이 사용자 화면을 몇 분씩 가리지 않게)."""
        flags = win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE
        win32gui.SetWindowPos(main_hwnd, win32con.HWND_TOPMOST if up else win32con.HWND_NOTOPMOST,
                              0, 0, 0, 0, flags)
        top[0] = up

    def wheel(sx, sy, d):
        sent = wheel_msg(app, mw, sx, sy, d)
        pump(0.8)
        return sent

    def wheel_anchor(where):
        was = top[0]
        on_top(True)
        try:
            wheel_anchor1(where)
        finally:
            on_top(was)

    def wheel_anchor1(where):
        l, t, r, b = win32gui.GetClientRect(mw)
        pt = visible_point(mw, r // 2 + 37, b // 2 - 23)
        if not pt:
            undecided('%s: 지도가 다른 프로그램 창에 다 가려 휠 기준점 판정 안 함' % where)
            return
        cx, cy = pt
        sx, sy = win32gui.ClientToScreen(mw, (cx, cy))
        z0, w0 = zoom(), world(cx, cy)
        up = wheel(sx, sy, 120)
        z1, w1 = zoom(), world(cx, cy)
        down = wheel(sx, sy, -120)
        z2, w2 = zoom(), world(cx, cy)
        if not (up and down):
            undecided('%s: 휠을 못 보내 휠 기준점 판정 안 함' % where)
            return
        if None in (w0, w1, w2):
            check(False, '%s: 상태 표시줄 X,Y 읽기' % where)
            return
        tol = 1.5 * 10 ** -w0[2]
        same = lambda a, b: abs(a[0] - b[0]) <= tol and abs(a[1] - b[1]) <= tol
        check(z1 > z0, '%s(화면 %d,%d): 휠 올림 → 확대 %d%% → %d%%' % (where, sx, sy, z0, z1))
        check(same(w0, w1), '%s: 확대 앞뒤 커서 밑 월드 좌표 같음 %s → %s' % (where, w0[:2], w1[:2]))
        check(z2 == z0 and same(w0, w2), '%s: 휠 내림 → 처음 배율 · 같은 점(%d%% %s)' % (where, z2, w2[:2]))

    # ① 휠 — 처음 자리, 그다음 화면 오른쪽 아래(도킹 자리 — 좁고 긴 창)
    wheel_anchor('처음 자리')
    sw, sh = win32api.GetSystemMetrics(0), win32api.GetSystemMetrics(1)
    w, h = 900, min(1000, sh - 100)
    nx, ny = max(1200, sw - w - 20), max(0, sh - h - 60)
    # 자리만 옮김 — 맨 위는 도구 단추 · 휠 때만(on_top)
    win32gui.SetWindowPos(main_hwnd, 0, nx, ny, w, h, win32con.SWP_NOZORDER | win32con.SWP_NOACTIVATE)
    pump(1)
    send(main_hwnd, recv, 'ARRANGE')          # 지도 · Browser 를 새 창 크기에 맞춤(도킹 때처럼)
    pump(1.5)
    try:
        x_now = win32gui.GetWindowRect(main_hwnd)[0]
        check(x_now >= 1200, '주 창을 화면 오른쪽 아래로 옮김(x=%d · %dx%d · 화면 %dx%d)' % (x_now, w, h, sw, sh))
        wheel_anchor('오른쪽 아래(도킹 자리)')

        # ③ 관 위 펌프 · 밸브 → ADDON
        app.menu('View', 'Full Extent')
        pump(1.5)
        l, t, r, b = win32gui.GetClientRect(mw)
        pa, pb = (r // 5, b // 5), (4 * r // 5, 4 * b // 5)
        wa, wb = world(*pa), world(*pb)
        if not wa or not wb or wb[0] == wa[0]:
            check(False, '지도 ↔ 월드 비례 재기')
            return
        ppw = (pb[0] - pa[0]) / (wb[0] - wa[0])        # 화면 px / 월드 단위

        def pix(p):
            return pa[0] + (p[0] - wa[0]) * ppw, pa[1] - (p[1] - wa[1]) * ppw

        coords, pipes, verts = inp_geometry(ex_path)
        lines = {k: [coords[a]] + verts.get(k, []) + [coords[z]]
                 for k, (a, z) in pipes.items() if a in coords and z in coords}
        nodes_px = [pix(p) for p in coords.values()]
        target = None
        for k in [link_id] + sorted(lines):
            if k not in lines:
                continue
            pts = lines[k]
            a, z = max(zip(pts, pts[1:]), key=lambda s: (s[0][0] - s[1][0]) ** 2 + (s[0][1] - s[1][1]) ** 2)
            pa_, pz_ = pix(a), pix(z)
            if ((pa_[0] - pz_[0]) ** 2 + (pa_[1] - pz_[1]) ** 2) ** 0.5 < 60:
                continue
            mid_w = ((a[0] + z[0]) / 2, (a[1] + z[1]) / 2)
            m = pix(mid_w)
            if not (30 < m[0] < r - 30 and 30 < m[1] < b - 30):
                continue
            if min(((m[0] - q[0]) ** 2 + (m[1] - q[1]) ** 2) ** 0.5 for q in nodes_px) < 20:
                continue
            others = [seg_dist(m, pix(u), pix(v)) for j, ps in lines.items() if j != k
                      for u, v in zip(ps, ps[1:])]
            if others and min(others) < 10:
                continue
            target, mid, mid_px, node_px = k, mid_w, m, pix(pts[0])
            break
        check(target is not None, '시험할 관 고름(화면 안 · 절점 · 다른 관과 떨어진 가운데): %s' % target)
        if not target:
            return
        mx, my = int(round(mid_px[0])), int(round(mid_px[1]))

        # 지도 도구 막대(오른쪽 TToolBar) 단추 — LFM 의 Left: Select 0 · Pump 261 · Valve 284
        bars = [c for c in app.children(main_hwnd)
                if 280 <= win32gui.GetWindowRect(c)[2] - win32gui.GetWindowRect(c)[0] <= 360
                and 18 <= win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1] <= 30]
        tb = max(bars, key=lambda c: win32gui.GetWindowRect(c)[0]) if bars else None
        check(tb is not None, '지도 도구 막대 찾음')
        if not tb:
            return

        def tool(left):
            was = top[0]
            on_top(True)                 # 다른 창에 가리면 LCL 이 단추를 안 누름
            lp = win32api.MAKELONG(left + 11, 11)
            win32gui.PostMessage(tb, win32con.WM_MOUSEMOVE, 0, lp)
            win32gui.PostMessage(tb, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(tb, win32con.WM_LBUTTONUP, 0, lp)
            pump(0.6)
            on_top(was)

        def click(x, y):
            lp = win32api.MAKELONG(x, y)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, lp)

        def hover(x, y):
            """누르기 전 마우스 올림(버튼 없는 MOUSEMOVE) — 원본은 새 절점 자리(CurrentX · Y)를
            MOUSEMOVE 때만 잼(진짜 손은 늘 움직인 뒤 누름). 같은 자리 MOUSEMOVE 는 LCL 이 버려 옆을 거침."""
            for dx in (1, 0):
                win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x + dx, y))

        def esc(hwnd):
            win32gui.PostMessage(hwnd, win32con.WM_KEYDOWN, win32con.VK_ESCAPE, 0x00010001)
            win32gui.PostMessage(hwnd, win32con.WM_KEYUP, win32con.VK_ESCAPE, 0xC0010001)

        def addon(kind, what):
            t0 = time.time()
            click(mx, my)
            got = wait_for(lambda s: s.startswith('ADDON '), 3, t0)
            p = got.split() if got else []
            ok = len(p) == 6 and p[1] == kind and p[5] == target and ',' not in got
            if ok:
                x, y, gap = float(p[2]), float(p[3]), float(p[4])
                tol = 1.5 / ppw + 10 ** -wa[2]
                ok = (abs(x - mid[0]) <= tol and abs(y - mid[1]) <= tol
                      and abs(gap * ppw - 16) <= 0.5)
            check(ok, '%s → %s (기대: ADDON %s ≈%.3f ≈%.3f gap≈%.3f %s)'
                  % (what, got, kind, mid[0], mid[1], 16 / ppw, target))
            pump(0.8)
            check(not any(s == 'CHANGED' for t, s in GOT if t >= t0),
                  '%s → EPANET 은 스스로 안 넣음(CHANGED 없음 — 넣기는 캐드)' % what)

        tool(261)
        addon('PUMP', '펌프 도구로 관 %s 가운데 찍기' % target)
        addon('PUMP', '도구 그대로 — 한 번 더 찍기')
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(캐드가 나눈 뒤 다시 보냄 흉내) 바로 답')
        pump(3)
        addon('PUMP', 'RELOAD 뒤에도 펌프 도구 그대로')
        tool(284)
        addon('VALVE', '밸브 도구로 관 위 찍기')

        # ② Esc
        t0 = time.time()
        esc(mw)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL NONE', '지도에서 Esc → SEL NONE')
        t1 = time.time()
        esc(mw)
        pump(1)
        check(not any(s.startswith('SEL ') for t, s in GOT if t >= t1), 'Esc 또 누름 → 안 보냄(같은 것 연달아 금지)')
        t0 = time.time()
        click(mx, my)
        got = wait_for(lambda s: s.startswith('SEL ') or s.startswith('ADDON '), 3, t0)
        check(got == 'SEL LINK ' + target, 'Esc 뒤 도구 = Select Object(관을 찍으면 고름): %s' % got)
        tool(284)
        t0 = time.time()
        click(int(round(node_px[0])), int(round(node_px[1])))      # 절점 = 원본대로 링크 시작
        pump(1)
        check(not any(s.startswith('ADDON ') for t, s in GOT if t >= t0), '밸브 도구로 절점 찍기 → 원본대로(ADDON 아님)')
        # 0.71b 검토 F4(+ E5): 그리는 중(링크 — 손을 떼도 이어짐) 캐드 RELOAD · EXPORT 는 기다림 · 상태
        # 표시줄에 «캐드 명령 대기 — 그리기를 끝내거나 Esc» · Esc 로 그리기를 끝내면 곧 차례로 처리 · 알림 지움
        f_wait = os.path.join(out, 'state_linking_wait.inp')
        if os.path.exists(f_wait):
            os.remove(f_wait)
        t_w = time.time()
        send(main_hwnd, recv, 'RELOAD ' + inp)
        send(main_hwnd, recv, 'EXPORT ' + f_wait)
        pump(1.5)
        early = [s for t, s in GOT if t >= t_w and not s.startswith('SEL ')]
        note = win32gui.GetWindowText(xy_panel)
        check(not early and '캐드 명령 대기 — 그리기를 끝내거나 Esc' in note,
              '그리는 중(밸브 — 손 뗌) 캐드 RELOAD · EXPORT → 기다림(받은 것 %s) · 상태 표시줄 %r' % (early, note.strip()))
        t0 = time.time()
        esc(mw)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL NONE', '그리던 밸브 있을 때 Esc → SEL NONE')
        done = wait_for(lambda s: s == 'EXPORTED ' + f_wait, 3, t0)
        pump(0.5)
        note = win32gui.GetWindowText(xy_panel)
        check(done is not None and '캐드 명령 대기' not in note,
              'Esc 로 그리기를 끝내면 기다리던 RELOAD · EXPORT 곧 처리(%s) · 알림 지움(%r)'
              % ('%.2f초' % (next(t for t, s in GOT if t >= t0 and s == done) - t0) if done else None, note.strip()))
        t0 = time.time()
        click(mx, my)
        got = wait_for(lambda s: s.startswith('SEL ') or s.startswith('ADDON '), 3, t0)
        pump(0.8)
        check(got == 'SEL LINK ' + target and not any(s == 'CHANGED' for t, s in GOT if t >= t0),
              'Esc 로 그리던 밸브 취소 · 도구 = Select Object(밸브 안 생김 · CHANGED 없음): %s' % got)
        br = next((c for c in app.children(main_hwnd) if win32gui.GetWindowText(c) == 'Browser'), None)
        grids = [c for c in app.children(br) if win32gui.GetClassName(c) == 'Window'
                 and 100 < win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1] < 180] if br else []
        if grids:
            grid = min(grids, key=lambda c: (win32gui.GetWindowRect(c)[2] - win32gui.GetWindowRect(c)[0])
                       * (win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1]))
            t0 = time.time()
            esc(grid)
            check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL NONE', 'Browser 목록에서 Esc → SEL NONE')
        else:
            check(False, 'Browser 목록 찾기')
        t0 = time.time()
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(Esc 뒤) 바로 답')
        pump(3)
        check(not any(s.startswith('SEL ') for t, s in GOT if t >= t0), 'Esc 로 푼 뒤 RELOAD → 다시 고르지 않음(SEL 없음)')
        app.shot(main_hwnd, os.path.join(out, 'esc_reload.png'))
        t0 = time.time()
        click(mx, my)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL LINK ' + target, '그다음 관을 찍으면 다시 SEL LINK')

        # ── JACK 1205 (3): 0.1 m 펌프 기호 선택 · 절점 도구 · 배수지/탱크 도구 ──
        def remap():
            nonlocal wa, wb, ppw
            app.menu('View', 'Full Extent')
            pump(1.5)
            wa, wb = world(*pa), world(*pb)
            ppw = (pb[0] - pa[0]) / (wb[0] - wa[0])

        def junction_ids(path):
            ids, sec = [], ''
            with open(path, encoding='cp949', errors='replace') as f:
                for ln in f:
                    t = ln.split(';')[0].strip()
                    if t.startswith('['):
                        sec = t.upper()
                    elif t and sec == '[JUNCTIONS]':
                        ids.append(t.split()[0])
            return ids

        n_exp = [0]

        def node_coords():
            """EXPORT 로 쓴 지금 관망의 절점 좌표(ID → (x, y))."""
            n_exp[0] += 1
            f = os.path.join(out, 'count_%d.inp' % n_exp[0])
            t0 = time.time()
            send(main_hwnd, recv, 'EXPORT ' + f)
            wait_for(lambda s: s.startswith('EXPORTED '), 10, t0)
            return inp_geometry(f)[0] if os.path.exists(f) else None

        # ① 0.1 m 짧은 펌프: 기호(가운데)를 찍으면 절점이 아니라 펌프가 골라짐
        tiny = os.path.join(out, 'tiny_pump.inp')
        # 0.1 m 펌프 망(관 · 펌프 · 절점 ID 는 INP 규칙대로)
        tiny_txt = '[TITLE]\nTiny pump\n[RESERVOIRS]\nR1 100\n[JUNCTIONS]\nPA 10 0\nPB 10 0\nJ2 10 0\n[PIPES]\nK1 R1 PA 500 300 100 0 Open\nK2 PB J2 500 300 100 0 Open\n[PUMPS]\nPU PA PB POWER 10\n[OPTIONS]\nUnits LPS\nHeadloss H-W\n[COORDINATES]\nR1 0 0\nPA 500 0\nPB 500.1 0\nJ2 1000 0\n[END]\n'
        with open(tiny, 'w', encoding='cp949', newline='') as f:
            f.write(tiny_txt)
        check(send(main_hwnd, recv, 'RELOAD ' + tiny), 'RELOAD 0.1 m 펌프 망')
        pump(3)
        remap()
        sx, sy = pix((500.05, 0))
        sx, sy = int(round(sx)), int(round(sy))
        t0 = time.time()
        click(sx, sy)
        got = wait_for(lambda s: s.startswith('SEL '), 3, t0)
        check(got == 'SEL LINK PU', '0.1 m 펌프 기호를 찍으면 절점이 아니라 펌프(기대 SEL LINK PU): %s' % got)
        t0 = time.time()
        click(int(round(pix((0, 0))[0])), int(round(pix((0, 0))[1])))
        got = wait_for(lambda s: s.startswith('SEL '), 3, t0)
        check(got == 'SEL NODE R1', '펌프에서 떨어진 절점은 그대로 절점 선택: %s' % got)

        # ② 원래 망으로
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD 원래 망')
        pump(3)
        remap()
        mx, my = int(round(pix(mid)[0])), int(round(pix(mid)[1]))
        jids = set(junction_ids(ex_path))
        jn = [(k, v) for k, v in coords.items() if k in jids and 30 < pix(v)[0] < r - 30 and 30 < pix(v)[1] < b - 30]
        check(bool(jn), '화면 안 절점(Junction) 있음')
        jid, jw = jn[0]
        npx = [pix(v) for v in coords.values()]
        lpx = [(pix(u), pix(v)) for ps in lines.values() for u, v in zip(ps, ps[1:])]
        empty = None
        for yy in range(40, b - 40, 8):
            for xx in range(40, r - 40, 8):
                if (all(((xx - q[0]) ** 2 + (yy - q[1]) ** 2) ** 0.5 > 40 for q in npx)
                        and all(seg_dist((xx, yy), u, v) > 30 for u, v in lpx)):
                    empty = (xx, yy)
                    break
            if empty:
                break
        check(empty is not None, '빈 자리(절점 · 관에서 떨어진 곳) 고름: %s' % (empty,))
        if not (empty and jn):
            return

        def probe(what, kind, expect, left):
            """expect = (x, y, id) → ADDON 기대(EPANET 은 절점을 안 늘림) · None → 원본대로 새 절점
            (ADDON 없음 · 찍은 자리에 절점 하나 · CHANGED — 캐드가 EXPORT 로 받아 감)."""
            c0 = node_coords() or {}
            t0 = time.time()
            pt = what[1]
            hover(int(round(pt[0])), int(round(pt[1])))
            click(int(round(pt[0])), int(round(pt[1])))
            got = wait_for(lambda s: s.startswith('ADDON '), 2.5 if expect else 1.5, t0)
            pump(1)
            changed = any(s == 'CHANGED' for t, s in GOT if t >= t0)
            c1 = node_coords() or {}
            n0, n1 = len(c0), len(c1)
            tag = what[0]
            if expect:
                p = got.split() if got else []
                ok = (len(p) == 6 and p[1] == kind and p[4] == '0' and p[5] == expect[2]
                      and abs(float(p[2]) - expect[0]) <= expect[3] and abs(float(p[3]) - expect[1]) <= expect[3])
                check(ok, '%s → %s (기대: ADDON %s %.3f %.3f 0 %s)' % (tag, got, kind, expect[0], expect[1], expect[2]))
                check(n1 == n0, '%s → EPANET 에 절점 안 늘림(%d → %d)' % (tag, n0, n1))
            else:
                new = [k for k in c1 if k not in c0]
                wx = wa[0] + (pt[0] - pa[0]) / ppw
                wy = wa[1] - (pt[1] - pa[1]) / ppw
                at = c1[new[0]] if len(new) == 1 else None
                near = at is not None and abs(at[0] - wx) <= tol and abs(at[1] - wy) <= tol
                check(got is None, '%s → ADDON 안 보냄: %s' % (tag, got))
                check(n1 == n0 + 1 and near and changed,
                      '%s → 원본대로 새 절점 %s(%d → %d) · 찍은 자리 %s ≈ (%.3f, %.3f) · CHANGED %s'
                      % (tag, new, n0, n1, at, wx, wy, changed))

        tol = 1.5 / ppw + 10 ** -wa[2]
        tool(169)
        probe(('절점 도구 · 관 가운데', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        probe(('절점 도구 · 도구 그대로 한 번 더', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(캐드가 나눈 뒤 흉내)')
        pump(3)
        probe(('RELOAD 뒤에도 절점 도구', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        probe(('절점 도구 · 빈 자리', empty), 'JUNC', None, 169)
        # 빈 자리에 원본대로 절점이 생김 → 다시 비워야 다음 «빈 자리» 가 빈 자리(아니면 그 절점 위 = ADDON)
        check(cad_reload(main_hwnd, recv, out, inp), 'EXPORT · RELOAD(빈 자리의 새 절점 지움)')
        tool(192)
        probe(('배수지 도구 · 절점 %s 위' % jid, pix(jw)), 'RES', (jw[0], jw[1], jid, 0.002), 192)
        probe(('배수지 도구 · 빈 자리', empty), 'RES', None, 192)
        check(cad_reload(main_hwnd, recv, out, inp), 'EXPORT · RELOAD(배수지 뒤)')
        tool(215)
        probe(('탱크 도구 · 절점 %s 위' % jid, pix(jw)), 'TANK', (jw[0], jw[1], jid, 0.002), 215)
        probe(('탱크 도구 · 빈 자리', empty), 'TANK', None, 215)

        # ── ④ JACK 1206 «EPANET의 원래기능은 다되어야해»: 연동 중에도 모양 편집이 원본대로 ──
        # 편집마다: CHANGED(캐드가 EXPORT 로 받아 감) · 앞뒤 EXPORT 를 견줘 바뀐 내용이 실림 ·
        # 원본 확인 창(지우기)은 Yes · 다른 창 없음 · 끝나면 RELOAD + Full Extent(같은 망 · 같은 화면)
        check(cad_reload(main_hwnd, recv, out, inp), 'EXPORT · RELOAD(모양 편집 시험 앞)')
        remap()
        mx, my = int(round(pix(mid)[0])), int(round(pix(mid)[1]))
        nx, ny = (int(round(v)) for v in pix(jw))
        on = [(k, v) for k, v in coords.items() if k != jid
              and 30 < pix(v)[0] < r - 30 and 30 < pix(v)[1] < b - 30]
        check(bool(on), '화면 안 다른 절점 있음')
        if not on:
            return
        oid, ow = on[0]
        ox, oy = (int(round(v)) for v in pix(ow))
        page = browser_page(app, main_hwnd)
        check(page is not None, 'Browser Data 쪽 찾음')
        nblk = [0]
        dg = 10 ** -wa[2]                    # 좌표 소수 자리(상태 표시줄 · INP 가 같은 자릿수)
        gap = win32gui.GetDoubleClickTime() / 1000.0 + 0.4
        # 두 누름 사이 = 두 번 누름 시간보다 길게(LCL 은 자리가 달라도 두 번 누름으로 읽어
        # Select 도구면 원본 FormDblClick 이 속성 창을 엶)

        def rows(st, sec):
            return {x.split()[0]: x.split() for x in st.get(sec, [])}

        def key(hwnd, vk):
            win32gui.PostMessage(hwnd, win32con.WM_KEYDOWN, vk, 0x00010001)
            win32gui.PostMessage(hwnd, win32con.WM_KEYUP, vk, 0xC0010001)

        def confirm_yes(before):
            """원본 확인 창(Confirmation)에서 Yes — LCL 단추는 글이 없어 [Yes] [No] 의 왼쪽."""
            h = next((h for h in app.windows() if h not in before
                      and win32gui.GetWindowText(h) == 'Confirmation'), None)
            btns = sorted([c for c in app.children(h) if win32gui.GetClassName(c) == 'Button'],
                          key=lambda c: win32gui.GetWindowRect(c)[0]) if h else []
            if btns:
                win32gui.PostMessage(btns[0], win32con.BM_CLICK, 0, 0)
            return bool(btns)

        def edited(what, act, expect, confirm=False, allow=(), wait=1.0):
            """원본대로 됨: act() → (confirm 이면 확인 창 Yes) → CHANGED → 뒤 EXPORT 가 앞과 다르고
            expect(앞, 뒤) = (참/거짓, 설명). allow = 떠도 되는 창 제목의 앞부분(속성 창).
            기준 관망은 매번 새로 잼(앞 시험이 실패해도 줄줄이 실패하지 않게)."""
            nblk[0] += 1
            base = net_state(main_hwnd, recv, out, 'ed%da' % nblk[0])
            t0 = time.time()
            before = set(app.windows())
            act()
            yes = False
            end = time.time() + (5 if confirm else wait)
            while time.time() < end:
                pump(0.2)
                if confirm and not yes and confirm_yes(before):
                    yes = True
                    end = time.time() + wait
            # CHANGED 는 뒤 EXPORT 앞에 봄(EXPORT 가 고침 표시를 끔)
            got = wait_for(lambda s: s == 'CHANGED', 2, t0)
            extra = [h for h in app.windows() if h not in before
                     and not win32gui.GetWindowText(h).startswith(allow)]
            names = [win32gui.GetWindowText(h) for h in extra]
            for h in extra:              # 예외 창 등 — 시험이 멈추지 않게 닫음
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            if extra:
                pump(1.5)
            st = net_state(main_hwnd, recv, out, 'ed%d' % nblk[0])
            if confirm:
                check(yes, '%s → 원본 확인 창(Confirmation) → Yes' % what)
            check(not extra, '%s → 다른 창 안 뜸%s' % (what, ' — 뜬 창 %s' % names if names else ''))
            check(got is not None, '%s → CHANGED(캐드가 EXPORT 로 받아 감)' % what)
            ok, why = expect(base, st)
            check(ok and st != base, '%s → EXPORT 에 실림: %s · 바뀐 구역 %s' % (what, why, state_diff(st, base)))
            send(main_hwnd, recv, 'RELOAD ' + inp)
            pump(3)
            app.menu('View', 'Full Extent')
            pump(1)
            return st

        def at(oid_, xy):
            """절점 oid_ 의 좌표가 xy(좌표 소수 자리 안)."""
            def f(a, st):
                c = rows(st, '[COORDINATES]').get(oid_)
                ok = (c is not None and abs(float(c[1]) - xy[0]) <= dg * 1.01
                      and abs(float(c[2]) - xy[1]) <= dg * 1.01)
                return ok, '절점 %s 좌표 %s(기대 %.4f %.4f)' % (oid_, c[1:3] if c else None, xy[0], xy[1])
            return f

        def gone(sec, oid_, kind):
            def f(a, st):
                ra, rb = rows(a, sec), rows(st, sec)
                return (oid_ in ra and oid_ not in rb,
                        '%s %s 지워짐(앞 %s · 뒤 %s)' % (kind, oid_, oid_ in ra, oid_ in rb))
            return f

        def new_link(sec, kind):
            def f(a, st):
                ra, rb = rows(a, sec), rows(st, sec)
                new = [k for k in rb if k not in ra]
                ok = len(new) == 1 and rb[new[0]][1:3] == [jid, oid]
                return ok, '새 %s %s(기대: 하나 · %s → %s)' % (kind, [' '.join(rb[k][:3]) for k in new], jid, oid)
            return f

        def renamed(sec, old, kind):
            def f(a, st):
                rb = rows(st, sec)
                return (old not in rb and old + 'X' in rb,
                        '%s %s → %sX(뒤: %s %s · %sX %s)' % (kind, old, old, old, old in rb, old, old + 'X' in rb))
            return f

        def open_file(path, fname):
            """파일 창(#32770)을 창 메시지로: 이름 칸 WM_SETTEXT → 열기 BM_CLICK → 닫힐 때까지.
            돌려줌 = 파일 창이 떴다가 닫힘(경로는 백슬래시)."""
            before = set(app.windows())
            app.menu(*path)
            dlg = None
            end = time.time() + 5
            while dlg is None and time.time() < end:
                pump(0.3)
                dlg = next((h for h in app.windows() if h not in before
                            and win32gui.GetClassName(h) == '#32770'), None)
            if not dlg:
                return False
            kids = app.children(dlg)
            fe = next((c for c in kids if win32gui.GetClassName(c) == 'Edit'
                       and win32gui.GetClassName(win32gui.GetParent(c)) == 'ComboBox'
                       and win32gui.GetClassName(win32gui.GetParent(win32gui.GetParent(c))) == 'ComboBoxEx32'), None)
            ok = next((c for c in kids if win32gui.GetClassName(c) == 'Button' and win32gui.GetDlgCtrlID(c) == 1), None)
            if not (fe and ok):
                win32gui.PostMessage(dlg, win32con.WM_CLOSE, 0, 0)
                pump(1)
                return False
            win32gui.SendMessage(fe, win32con.WM_SETTEXT, 0, fname)
            pump(0.3)
            win32gui.PostMessage(ok, win32con.BM_CLICK, 0, 0)
            end = time.time() + 5
            while time.time() < end and win32gui.IsWindow(dlg) and win32gui.IsWindowVisible(dlg):
                pump(0.3)
            return not (win32gui.IsWindow(dlg) and win32gui.IsWindowVisible(dlg))

        # 지도에서 절점 끌어 옮기기(Select Object · 고른 절점을 누른 채 MOUSEMOVE — 진짜 커서는 안 움직임)
        app.menu('Edit', 'Select Object')
        pump(0.5)
        t0 = time.time()
        click(nx, ny)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL NODE ' + jid, '끌기 앞: 절점 %s 고름' % jid)
        pump(1.2)                        # 바로 누르면 LCL 이 두 번 누름(속성 창 열기)으로 읽음

        def drag_node():
            # 먼저 절점 위에 올림(버튼 없는 MOUSEMOVE) — 원본의 떠 있는 힌트(GoFlyover · 타이머)가
            # 마지막 마우스 자리에서 FindObject 를 다시 돌리므로, 예전 자리가 빈 곳이면 고른 것이
            # 풀려(SelectedObject = -1) 누름이 끌기로 안 이어짐. 진짜 손도 올린 뒤 누름.
            win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(nx, ny))
            pump(0.6)
            MK = win32con.MK_LBUTTON
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, MK, win32api.MAKELONG(nx, ny))
            pump(0.4)
            for k in (1, 2, 3):
                win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(nx + 15 * k, ny + 10 * k))
                pump(0.2)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, win32api.MAKELONG(nx + 45, ny + 30))
        # 놓은 자리(nx + 45, ny + 30)의 월드 좌표 — 원본 MoveNode 는 절점을 마우스 자리로 옮김
        to = (wa[0] + (nx + 45 - pa[0]) / ppw, wa[1] - (ny + 30 - pa[1]) / ppw)
        tl = 1.5 / ppw + dg

        def moved(a, st):
            c = rows(st, '[COORDINATES]').get(jid)
            ok = c is not None and abs(float(c[1]) - to[0]) <= tl and abs(float(c[2]) - to[1]) <= tl
            return ok, '절점 %s → %s(기대 ≈ %.3f %.3f)' % (jid, c[1:3] if c else None, to[0], to[1])
        edited('절점 %s 끌어 옮기기' % jid, drag_node, moved)

        # ⑥ 손짓 중 캐드 명령(0.71 검토): 끄는 동안 CHANGED 없음 → 놓은 뒤 한 번 · 끄는 도중 EXPORT 는
        # 놓을 때까지 기다렸다가 놓은 자리 · 끄는 도중 RELOAD 는 기다렸다가 놓은 뒤 RELOADNO(놓은 고침이
        # 아직 캐드로 안 감 — 다시 읽지 않음) + CHANGED · 끈 자리 그대로(전: 끌던 것이 지워져 놓아도 아무 일 없음)
        def hold(during):
            """절점 jid 를 누른 채 끌고 during() 을 한 뒤 놓음 — 돌려줌 = (누른 때, 놓은 때)."""
            send(main_hwnd, recv, 'SELECT NODE ' + jid)
            pump(0.8)
            MK = win32con.MK_LBUTTON
            win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(nx, ny))
            pump(0.6)
            t_down = time.time()
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, MK, win32api.MAKELONG(nx, ny))
            pump(0.4)
            for k in (1, 2):
                win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(nx + 15 * k, ny + 10 * k))
                pump(0.2)
            during()
            win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(nx + 45, ny + 30))
            pump(0.3)
            t_up = time.time()
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, win32api.MAKELONG(nx + 45, ny + 30))
            return t_down, t_up

        def reset_view():
            cad_reload(main_hwnd, recv, out, inp)
            app.menu('View', 'Full Extent')
            pump(1)

        t_down, t_up = hold(lambda: pump(1.2))
        pump(1.5)
        during = [s for t, s in GOT if t_down <= t < t_up and s == 'CHANGED']
        after = [s for t, s in GOT if t >= t_up and s == 'CHANGED']
        ok, why = moved(None, net_state(main_hwnd, recv, out, 'hold_plain'))
        check(not during and len(after) == 1 and ok,
              '절점을 끄는 동안(%.1f초) CHANGED %d번 → 놓은 뒤 %d번 · %s' % (t_up - t_down, len(during), len(after), why))
        reset_view()

        f_hold = os.path.join(out, 'state_hold_export.inp')
        if os.path.exists(f_hold):
            os.remove(f_hold)
        t_x = []

        def mid_export():
            t_x.append(time.time())
            send(main_hwnd, recv, 'EXPORT ' + f_hold)
            pump(1.2)
        t_down, t_up = hold(mid_export)
        got = wait_for(lambda s: s == 'EXPORTED ' + f_hold, 4, t_x[0])
        when = next((t for t, s in GOT if t >= t_x[0] and s == 'EXPORTED ' + f_hold), None)
        c = inp_geometry(f_hold)[0].get(jid) if got and os.path.exists(f_hold) else None
        ok = c is not None and abs(c[0] - to[0]) <= tl and abs(c[1] - to[1]) <= tl
        check(got is not None and when >= t_up and ok,
              '끄는 도중 EXPORT → 놓을 때까지 기다림(놓은 뒤 %s초) · 놓은 자리 %s(기대 ≈ %.3f %.3f)'
              % ('%.2f' % (when - t_up) if when else None, c, to[0], to[1]))
        reset_view()

        t_r = []

        def mid_reload():
            t_r.append(time.time())
            send(main_hwnd, recv, 'RELOAD ' + inp)
            pump(1.2)
        t_down, t_up = hold(mid_reload)
        no = wait_for(lambda s: s == 'RELOADNO', 3, t_r[0])
        pump(0.6)
        when = next((t for t, s in GOT if t >= t_r[0] and s == 'RELOADNO'), None)
        ch = [s for t, s in GOT if t >= t_up and s == 'CHANGED']
        ok, why = moved(None, net_state(main_hwnd, recv, out, 'hold_reload'))
        check(no is not None and when >= t_up and ch and ok,
              '끄는 도중 RELOAD → 놓을 때까지 기다림 → 놓은 뒤 RELOADNO(%s) + CHANGED %d번 · 다시 읽지 않음: %s'
              % ('%.2f초' % (when - t_up) if when else None, len(ch), why))
        reset_view()

        # 0.71b 검토 F1(조건): 놓기를 잃은 끌기 — 누른 채 마우스 잡음을 잃으면(WM_CANCELMODE · 다른 창이
        # 잡음 등) 그 자리에서 끌기를 마무리 → 캐드 EXPORT 는 곧 처리(끈 자리까지 실림) · 이어 RELOAD 도
        # 곧 다시 읽음(전: Moving 이 남아 캐드 명령이 끝없이 기다림)
        MK = win32con.MK_LBUTTON
        send(main_hwnd, recv, 'SELECT NODE ' + jid)
        pump(0.8)
        win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(nx, ny))
        pump(0.6)
        win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, MK, win32api.MAKELONG(nx, ny))
        pump(0.4)
        cap1 = capture_of(main_hwnd)
        for k in (1, 2):
            win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(nx + 15 * k, ny + 10 * k))
            pump(0.2)
        win32gui.PostMessage(mw, win32con.WM_CANCELMODE, 0, 0)
        pump(0.3)
        cap2 = capture_of(main_hwnd)
        f_lost = os.path.join(out, 'state_lost_export.inp')
        if os.path.exists(f_lost):
            os.remove(f_lost)
        t_l = time.time()
        send(main_hwnd, recv, 'EXPORT ' + f_lost)
        got = wait_for(lambda s: s == 'EXPORTED ' + f_lost, 3, t_l)
        when = next((t for t, s in GOT if t >= t_l and s == got), None) if got else None
        to2 = (wa[0] + (nx + 30 - pa[0]) / ppw, wa[1] - (ny + 20 - pa[1]) / ppw)
        c = inp_geometry(f_lost)[0].get(jid) if got and os.path.exists(f_lost) else None
        ok = c is not None and abs(c[0] - to2[0]) <= tl and abs(c[1] - to2[1]) <= tl
        check(cap1 == mw and cap2 != mw and got is not None and when - t_l < 1.5 and ok,
              '누른 채 잡음을 잃음(잡은 창 %X → %X · 지도 %X) → 캐드 EXPORT 곧 처리(%s) · 끈 자리 %s(기대 ≈ %.3f %.3f)'
              % (cap1, cap2, mw, '%.2f초' % (when - t_l) if when else None, c, to2[0], to2[1]))
        t_r2 = time.time()
        send(main_hwnd, recv, 'RELOAD ' + inp)
        pump(2)
        got = [s for t, s in GOT if t >= t_r2]
        c = rows(net_state(main_hwnd, recv, out, 'lost_reload'), '[COORDINATES]').get(jid)
        ok = c is not None and abs(float(c[1]) - jw[0]) <= tl and abs(float(c[2]) - jw[1]) <= tl
        check('RELOADNO' not in got and ok,
              '이어 RELOAD → 곧 다시 읽음(RELOADNO 없음 %s · 절점 %s 처음 자리 %s)' % (got, jid, c[1:3] if c else None))
        reset_view()

        # 잡음을 잃은 채 곧바로(타이머가 마무리하기 전) 빈 곳을 누르고 놓음 — 새 누름은 새로(Moving 풂) ·
        # 강조 없는 것은 놓아도 처리 안 함(전: EndSelecting → UpdateBrowser(-1, -1) → Access violation 창)
        send(main_hwnd, recv, 'SELECT NODE ' + jid)
        pump(0.8)
        win32gui.PostMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(nx, ny))
        pump(0.6)
        ex, ey = empty
        before = set(app.windows())
        t_e = time.time()
        for m, w_, lp_ in ((win32con.WM_LBUTTONDOWN, MK, (nx, ny)), (win32con.WM_CANCELMODE, 0, None),
                           (win32con.WM_LBUTTONDOWN, MK, (ex, ey)), (win32con.WM_LBUTTONUP, 0, (ex, ey))):
            win32gui.PostMessage(mw, m, w_, win32api.MAKELONG(*lp_) if lp_ else 0)
        pump(1.5)
        new = [(win32gui.GetWindowText(h), win32gui.GetClassName(h)) for h in app.windows() if h not in before]
        for h in app.windows():
            if h not in before:
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        pump(0.5 if new else 0)
        t_p = time.time()
        send(main_hwnd, recv, 'PING')
        pong = wait_for(lambda s: s == 'PONG', 3, t_p)
        sel = [s for t, s in GOT if t >= t_e and s.startswith('SEL ')]
        check(not new and pong is not None and app.proc.poll() is None,
              '놓기를 잃은 채 곧바로 빈 곳 %s 누름 · 놓음 → 오류 창 없음 %s · 살아 있음 · SEL %s' % ((ex, ey), new, sel))
        reset_view()

        # 꺾인 점: 관을 고른 뒤 Edit › Select Vertex → Insert 두 번(원본: 고른 꺾인 점 뒤에 하나씩)
        t0 = time.time()
        click(mx, my)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL LINK ' + target, '꺾인 점 앞: 관 %s 고름' % target)
        check(not menu_grayed(app, 'Edit', 'Select Vertex'), '관을 고르면 Edit › Select Vertex 켜짐(원본)')

        def vertex_add():
            app.menu('Edit', 'Select Vertex')
            pump(0.6)
            key(mw, win32con.VK_INSERT)
            key(mw, win32con.VK_INSERT)

        def two_more(a, st):
            n0 = sum(1 for x in a.get('[VERTICES]', []) if x.split()[0] == target)
            n1 = sum(1 for x in st.get('[VERTICES]', []) if x.split()[0] == target)
            return n1 == n0 + 2, '관 %s 꺾인 점 %d → %d(기대 +2)' % (target, n0, n1)
        edited('꺾인 점 더하기(Edit › Select Vertex → Insert 두 번)', vertex_add, two_more)
        app.menu('Edit', 'Select Object')
        pump(0.5)

        # 꺾인 점 고치기 중 캐드가 받아 간 것(EXPORT)을 다시 보냄(RELOAD) → 그 모드 · 고른 꺾인 점
        # 그대로라 다음 Insert 도 들어감(0.71 검토 — 전: Select Object 로 돌아가 Insert 가 헛돎 · 하나만)
        def vertex_reload():
            send(main_hwnd, recv, 'SELECT LINK ' + target)
            pump(0.8)
            app.menu('Edit', 'Select Vertex')
            pump(0.6)
            key(mw, win32con.VK_INSERT)
            pump(0.8)
            net_state(main_hwnd, recv, out, 'vx_mid')
            send(main_hwnd, recv, 'RELOAD ' + os.path.join(out, 'state_vx_mid.inp'))
            pump(3)
            key(mw, win32con.VK_INSERT)
        edited('꺾인 점: Insert → 캐드 EXPORT · RELOAD → Insert(고치기 모드 이어짐)', vertex_reload, two_more)
        app.menu('Edit', 'Select Object')
        pump(0.5)

        # 새 링크: 관 도구 · 밸브 도구로 절점 → 절점
        def draw(left):
            def go():
                tool(left)
                click(nx, ny)
                pump(gap)
                click(ox, oy)
            return go
        edited('관 도구로 절점 %s → %s 새 관' % (jid, oid), draw(238), new_link('[PIPES]', '관'))
        edited('밸브 도구로 절점 %s → %s 새 밸브' % (jid, oid), draw(284), new_link('[VALVES]', '밸브'))
        esc(mw)
        pump(0.5)

        # 지우기: Browser [Delete] · 지도 Del 키 · 영역(Edit › Select All) 뒤 Del — 원본 확인 창 Yes
        def del_browser():
            send(main_hwnd, recv, 'SELECT NODE ' + jid)
            pump(0.8)
            browser_button(page, 38, 30)
        edited('Browser [Delete] — 절점 %s' % jid, del_browser, gone('[JUNCTIONS]', jid, '절점'), confirm=True)

        def del_key():
            send(main_hwnd, recv, 'SELECT LINK ' + target)
            pump(0.8)
            key(mw, win32con.VK_DELETE)
        edited('지도 Del 키 — 관 %s' % target, del_key, gone('[PIPES]', target, '관'), confirm=True)

        def del_region():
            app.menu('Edit', 'Select All')
            pump(0.8)
            key(mw, win32con.VK_DELETE)

        def fewer(a, st):
            n0, n1 = len(a.get('[COORDINATES]', [])), len(st.get('[COORDINATES]', []))
            return n1 < n0, '좌표 있는 절점 %d → %d' % (n0, n1)
        edited('영역 고르기(Edit › Select All) 뒤 Del — 영역 지우기', del_region, fewer, confirm=True)
        esc(mw)
        pump(0.5)

        # 절점 없는 영역(빈 곳의 작은 세모): 원본대로 영역 지우기 확인 창이 뜸 · 닫으면(No) 그대로
        # (Edit › Select Region → 누름 세 번 → Enter = EndFencing → Del)
        ex_, ey_ = empty or (40, 40)
        tri = [(ex_ - 14, ey_ - 12), (ex_ + 14, ey_ - 12), (ex_, ey_ + 14)]
        npx_now = [pix(v) for v in coords.values()]
        check(all(min(((x - q[0]) ** 2 + (y - q[1]) ** 2) ** 0.5 for q in npx_now) > 25 for x, y in tri),
              '빈 영역 세모 안팎에 절점 없음(%d,%d)' % (ex_, ey_))
        base_e = net_state(main_hwnd, recv, out, 'region_empty_a')
        app.menu('Edit', 'Select Region')
        pump(0.5)
        for x, y in tri:
            click(x, y)
            pump(gap)
        key(mw, win32con.VK_RETURN)
        pump(0.5)
        before = set(app.windows())
        key(mw, win32con.VK_DELETE)
        pump(1.2)
        new = [h for h in app.windows() if h not in before]
        names = [win32gui.GetWindowText(h) for h in new]
        for h in new:                    # 확인 창 — 닫음(아니오와 같음 · 지울 절점도 없음)
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        pump(1.5)
        st = net_state(main_hwnd, recv, out, 'region_empty_b')
        check(names == ['Confirmation'] and st == base_e,
              '절점 없는 영역 → 원본대로 영역 지우기 확인 창(%s) · 닫으면 관망 그대로%s'
              % (names, '' if st == base_e else ' — 바뀐 구역 %s' % state_diff(st, base_e)))
        esc(mw)
        pump(0.5)

        # Browser [Add](목록이 절점일 때) — 원본: 좌표 없는 새 절점 + 그 속성 창
        def add_browser():
            send(main_hwnd, recv, 'SELECT NODE ' + jid)
            pump(0.8)
            browser_button(page, 11, 27)

        def new_junc(a, st):
            ra, rb = rows(a, '[JUNCTIONS]'), rows(st, '[JUNCTIONS]')
            new = [k for k in rb if k not in ra]
            return len(new) == 1, '새 절점 %s(좌표 없음 — 원본 Browser Add)' % new
        edited('Browser [Add] — 새 절점', add_browser, new_junc, allow=('Junction ',))

        # 속성 창: 절점 X 좌표 · ID · 관 Start Node · ID — 고칠 수 있음(글 칸 뜸)
        shown = []

        def prop(kind, oid_, row, value):
            return lambda: shown.append(edit_prop(app, main_hwnd, recv, kind, oid_, row, value))
        nxv = round(jw[0] + 37.5, 6)
        edited('속성 창 X 좌표 고치기 — 절점 %s' % jid, prop('NODE', jid, 1, '%.4f' % nxv),
               at(jid, (nxv, jw[1])), allow=('Junction ',))
        check(shown[-1:] == [True], '속성 창 X 좌표 줄 = 고칠 수 있음(글 칸 뜸): %s' % shown[-1:])
        edited('속성 창 ID 바꾸기 — 절점 %s → %sX' % (jid, jid), prop('NODE', jid, 0, jid + 'X'),
               renamed('[JUNCTIONS]', jid, '절점'), allow=('Junction ',))
        check(shown[-1:] == [True], '속성 창 절점 ID 줄 = 고칠 수 있음: %s' % shown[-1:])

        def start_node(a, st):
            p_ = rows(st, '[PIPES]').get(target)
            return (p_ is not None and p_[1] == oid,
                    '관 %s Start Node = %s(기대 %s)' % (target, p_[1] if p_ else None, oid))
        edited('속성 창 Start Node 바꾸기 — 관 %s → %s' % (target, oid), prop('LINK', target, 1, oid),
               start_node, allow=('Junction ', 'Pipe '))
        check(shown[-1:] == [True], '속성 창 Start Node 줄 = 고칠 수 있음: %s' % shown[-1:])
        edited('속성 창 ID 바꾸기 — 관 %s → %sX' % (target, target), prop('LINK', target, 0, target + 'X'),
               renamed('[PIPES]', target, '관'), allow=('Junction ', 'Pipe '))
        check(shown[-1:] == [True], '속성 창 관 ID 줄 = 고칠 수 있음: %s' % shown[-1:])

        # File › Import › Map(좌표를 파일대로) — 메뉴 켜짐 · 파일 창(창 메시지) → 좌표 바뀜.
        # 먼저 다른 관 vp 에 꺾인 점 셋 · 관 target 에 하나를 넣은 망을 읽어 둠 → 지도 파일에 없는 vp 는
        # 차례 그대로(전: 원본 ReverseVertexLists 가 모든 링크를 뒤집음) · 파일의 target 꺾인 점 둘은
        # 파일 차례로 옛것을 바꿈(0.71 검토)
        check(not menu_grayed(app, 'File', 'Import', 'Map...'), 'File › Import › Map 켜짐(원본)')
        vp = next((k for k in sorted(pipes) if k != target and pipes[k][0] in coords and pipes[k][1] in coords), None)

        def vpts(k, fr):
            a_, z_ = coords[pipes[k][0]], coords[pipes[k][1]]
            return [(a_[0] + (z_[0] - a_[0]) * f_ + 3.25 * (-1) ** i, a_[1] + (z_[1] - a_[1]) * f_ + 2.5)
                    for i, f_ in enumerate(fr)]
        vp3, tg1, tg2 = vpts(vp, (0.25, 0.5, 0.75)), vpts(target, (0.5,)), vpts(target, (0.3, 0.7))
        with open(ex_path, encoding='cp949', errors='replace') as f:
            txt = f.read()
        i = txt.index('[VERTICES]')
        j = txt.index('\n', i) + 1
        while txt[j:j + 1] == ';':
            j = txt.index('\n', j) + 1
        add = ''.join('%s  %.4f  %.4f\n' % (k, x, y) for k, ps in ((vp, vp3), (target, tg1)) for x, y in ps)
        vinp = os.path.join(out, 'shape_vertices.inp')
        with open(vinp, 'w', encoding='cp949', newline='') as f:
            f.write(txt[:j] + add + txt[j:])
        check(send(main_hwnd, recv, 'RELOAD ' + vinp), 'RELOAD(관 %s 꺾인 점 셋 · 관 %s 하나)' % (vp, target))
        pump(3)
        opened = []
        mp = os.path.normpath(os.path.abspath(os.path.join(out, 'shape.map')))
        mxy = (jw[0] + 41.25, jw[1] - 13.75)
        with open(mp, 'w', encoding='cp949', newline='') as f:
            f.write('[COORDINATES]\n%s  %.4f  %.4f\n[VERTICES]\n%s[END]\n'
                    % (jid, mxy[0], mxy[1], ''.join('%s  %.4f  %.4f\n' % (target, x, y) for x, y in tg2)))

        def vlist(st, k):
            return [(float(x.split()[1]), float(x.split()[2])) for x in st.get('[VERTICES]', []) if x.split()[0] == k]

        def near_all(got_, want_):
            return len(got_) == len(want_) and all(abs(g[0] - w_[0]) <= dg * 1.01 and abs(g[1] - w_[1]) <= dg * 1.01
                                                   for g, w_ in zip(got_, want_))

        def map_ok(a, st):
            ok1, w1 = at(jid, mxy)(a, st)
            va, vb, tb_ = vlist(a, vp), vlist(st, vp), vlist(st, target)
            ok2 = near_all(va, vp3) and vb == va
            ok3 = near_all(tb_, tg2)
            return (ok1 and ok2 and ok3, '%s · 파일에 없는 관 %s 꺾인 점 %d개 차례 그대로 %s · 관 %s = 파일의 둘(차례대로) %s'
                    % (w1, vp, len(vb), vb == va, target, ok3))
        edited('File › Import › Map', lambda: opened.append(open_file(('File', 'Import', 'Map...'), mp)), map_ok)
        check(opened[-1:] == [True], 'Import Map 파일 창 열고 닫힘')

        # File › Import › Scenario — 좌표 · 꺾인 점 · 관경이 모두 들어감. 구역 순서 두 가지:
        #  A [COORDINATES] 가 맨 앞 — 시나리오의 절점 목록(NodeList)이 빈 채 정렬 표시 없음 → 전: FPC
        #    TStringList.Find 예외(처리 안 된 예외 창 · 0.70 은 이 구역을 건너뛰어 좌표 검사가 헛돎)
        #  B [QUALITY] 뒤 [COORDINATES] — 절점 목록이 채워지고 정렬된 길
        # (꺾인 점 둘 — 파일 차례대로 들어감: 전엔 옛 꺾인 점 앞에 거꾸로 붙음 · 0.71 검토)
        sxy = (jw[0] + 37.5, jw[1] + 21.25)
        vxy = [(mid[0] + 11.5, mid[1] + 7.25), (mid[0] - 9.25, mid[1] - 5.5)]
        scn_a = os.path.normpath(os.path.abspath(os.path.join(out, 'shape_a.scn')))
        with open(scn_a, 'w', encoding='cp949', newline='') as f:
            f.write('[COORDINATES]\n%s  %.4f  %.4f\n[VERTICES]\n%s[DIAMETERS]\n%s  55\n[END]\n'
                    % (jid, sxy[0], sxy[1], ''.join('%s  %.4f  %.4f\n' % (target, x, y) for x, y in vxy), target))

        def scn_a_ok(a, st):
            ok1, w1 = at(jid, sxy)(a, st)
            vb = vlist(st, target)
            ok2 = near_all(vb, vxy)
            p_ = rows(st, '[PIPES]').get(target)
            ok3 = p_ is not None and float(p_[4]) == 55
            return (ok1 and ok2 and ok3, '%s · 관 %s 꺾인 점 = 파일의 둘(차례대로) %s · 관경 %s'
                    % (w1, target, ok2, p_[4] if p_ else None))
        edited('Import Scenario A([COORDINATES] 맨 앞) — 예외 없이 좌표 · 꺾인 점 · 관경',
               lambda: opened.append(open_file(('File', 'Import', 'Scenario...'), scn_a)), scn_a_ok)
        check(opened[-1:] == [True], 'Import Scenario A 파일 창 열고 닫힘')
        sxy_b = (jw[0] - 29.5, jw[1] + 17.75)
        scn_b = os.path.normpath(os.path.abspath(os.path.join(out, 'shape_b.scn')))
        with open(scn_b, 'w', encoding='cp949', newline='') as f:
            f.write('[QUALITY]\n%s  0.5\n[COORDINATES]\n%s  %.4f  %.4f\n[END]\n' % (jid, jid, sxy_b[0], sxy_b[1]))
        edited('Import Scenario B([QUALITY] 뒤 [COORDINATES]) — 좌표',
               lambda: opened.append(open_file(('File', 'Import', 'Scenario...'), scn_b)), at(jid, sxy_b))
        check(opened[-1:] == [True], 'Import Scenario B 파일 창 열고 닫힘')

        # 값(관경) 고침도 그대로 — CHANGED · 관경만 바뀜
        base = net_state(main_hwnd, recv, out, 'value_a')
        t0 = time.time()
        shown = edit_prop(app, main_hwnd, recv, 'LINK', target, 6, '77')
        got = wait_for(lambda s: s == 'CHANGED', 3, t0)
        st = net_state(main_hwnd, recv, out, 'shape_value')
        row = next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == target), [])
        check(shown and got is not None and len(row) > 4 and float(row[4]) == 77
              and state_diff(st, base) == ['[PIPES]'],
              '값: 속성 창 관경(관 %s → 77) 고침 → CHANGED · 관경만 바뀜: %s' % (target, row))
        for h in app.windows():                     # 속성 창 닫기
            if h != main_hwnd and win32gui.GetWindowText(h).startswith(('Pipe ', 'Junction ')):
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        cad_reload(main_hwnd, recv, out, inp)

        # ── ⑤ JACK 1206 «EPANET 최초 디멘션 때문에 휠로 줌아웃이 한계» — 연동 중 휠은 전체 범위 밖으로 ──
        remap()                                      # Full Extent — wa · wb · ppw = 전체 범위
        on_top(True)
        pt = visible_point(mw, r // 2 + 37, b // 2 - 23)
        on_top(False)
        if not pt:
            undecided('⑤ 휠 줌 아웃: 지도가 다른 프로그램 창에 다 가려 판정 안 함')
            return
        cx, cy = pt
        sx, sy = win32gui.ClientToScreen(mw, (cx, cy))
        box = (world(0, 0), world(r - 1, b - 1))     # 전체 범위 화면의 월드 범위(왼쪽 위 · 오른쪽 아래)

        def view():
            """지금 화면 비례(화면 px / 월드 단위)와 커서 점(cx, cy)의 월드 좌표."""
            u, v = world(*pa), world(*pb)
            return (pb[0] - pa[0]) / (v[0] - u[0]), world(cx, cy)

        def same_pt(c1, c2, s):
            t = 1.5 / s + dg
            return abs(c1[0] - c2[0]) <= t and abs(c1[1] - c2[1]) <= t

        def wheel1(d):
            on_top(True)
            wheel_msg(app, mw, sx, sy, d)
            pump(0.5)
            on_top(False)

        check(zoom() == 100 and menu_grayed(app, 'View', 'Zoom Out'),
              '전체 범위 = %d%% · View › Zoom Out 흐림(원본)' % zoom())
        s0, c0 = view()
        wheel1(-120)
        s1, c1 = view()
        check(zoom() == 80 and same_pt(c0, c1, s1),
              '100%% 에서 휠 내림 → %d%%(전: 100%% 에서 멈춤) · 커서 밑 점 그대로 %s → %s' % (zoom(), c0[:2], c1[:2]))
        check(menu_grayed(app, 'View', 'Zoom Out') and not menu_grayed(app, 'View', 'Zoom In'),
              '전체 범위보다 줄이면 View › Zoom Out 흐림(앞 단계 = 전체 범위가 오히려 확대) · Zoom In 켜짐')
        wheel1(-120 * 25)
        s2, c2 = view()
        check(zoom() == 1 and same_pt(c0, c2, s2) and 95 <= s0 / s2 <= 105,
              '휠 많이 내림 → 끝 = 전체 범위의 1%%: %d%% · 화면 폭 = 전체의 %.1f배 · 커서 밑 점 %s'
              % (zoom(), s0 / s2, c2[:2]))
        wheel1(-120)
        check(zoom() == 1, '1%% 에서 더 내려도 %d%%' % zoom())
        wheel1(120 * 25)
        check(zoom() == 100 and menu_grayed(app, 'View', 'Zoom Out'),
              '1%% 에서 크게 올림 → 100%% 에서 한 번 멈춤(전체 범위 배율): %d%% · Zoom Out 흐림' % zoom())
        wheel1(120)
        z125 = zoom()
        check(z125 == 125 and not menu_grayed(app, 'View', 'Zoom Out'), '다시 올림 → %d%% · Zoom Out 켜짐' % z125)
        app.menu('View', 'Zoom Out')
        pump(0.5)
        click(cx, cy)
        pump(1)
        check(zoom() == 100, '125%% 에서 View › Zoom Out(누름) → 전체 범위 %d%%' % zoom())

        # Zoom In · Zoom Out 단계(전체 범위보다 줄인 데서): 51% → Zoom In 2배 → Zoom Out = 51%(확대 아님)
        wheel1(-120 * 3)
        z51 = zoom()
        check(z51 == 51, '휠 세 칸 내림 → %d%%' % z51)
        app.menu('View', 'Zoom In')
        pump(0.5)
        click(cx, cy)
        pump(1)
        zi = zoom()
        check(abs(zi - 2 * z51) <= 2 and not menu_grayed(app, 'View', 'Zoom Out'),
              'View › Zoom In(누름) → %d%% → %d%% · Zoom Out 켜짐(앞 단계가 더 줄임)' % (z51, zi))
        app.menu('View', 'Zoom Out')
        pump(0.5)
        click(cx, cy)
        pump(1)
        check(zoom() == z51 and menu_grayed(app, 'View', 'Zoom Out'),
              'View › Zoom Out(누름) → 앞 단계 %d%%(확대 아님) · 다시 Zoom Out 흐림' % zoom())
        app.menu('View', 'Zoom Out')                 # 흐린 메뉴(LCL 은 처리기를 안 부름) + 지도 누름 → 그대로
        pump(0.5)
        t0 = time.time()
        click(cx, cy)
        pump(1)
        check(zoom() == z51, '흐린 Zoom Out 을 눌러 보고 지도 누름 → %d%% 그대로(확대 안 됨)' % zoom())

        # 0.71b 검토 7번(+ E4): 개관 지도 — 전체 범위보다 줄이면 빨간 네모 숨김(개관 지도를 다 덮어 보여 줄
        # 것이 없음 · 끌어도 지도 그대로) · 확대하면 네모(원본 — 네모를 끌면 지도가 옮겨짐) · 확대한 채 화면을
        # 전체 범위 밖으로 옮기면 나간 변을 개관 지도 안쪽 끝에 그림(왼쪽 끝 세로 빨간 줄). 그림 = 개관 지도 찍기
        from PIL import Image
        app.menu('View', 'Overview Map')
        pump(1.5)
        ov = next((h for h in app.windows() if win32gui.GetWindowText(h) == 'Overview Map'), None)
        check(ov is not None, '개관 지도 창 열림(View › Overview Map)')
        if ov:
            n_ov = [0]

            def ov_red():
                """개관 지도 클라이언트의 빨간 점 → (개수, 왼쪽 끝 0~5열에 빨간 점이 있는 줄 수, 빨간 점 범위)."""
                n_ov[0] += 1
                fn = os.path.join(out, 'overview_%d.png' % n_ov[0])
                app.shot(ov, fn)
                wl, wt_ = win32gui.GetWindowRect(ov)[:2]
                ol, ot = win32gui.ClientToScreen(ov, (0, 0))
                ow_, oh_ = win32gui.GetClientRect(ov)[2:]
                im = Image.open(fn).convert('RGB').crop((ol - wl, ot - wt_, ol - wl + ow_, ot - wt_ + oh_))
                px = im.load()
                red = [(x, y) for y in range(oh_) for x in range(ow_)
                       if px[x, y][0] > 180 and px[x, y][1] < 90 and px[x, y][2] < 90]
                box = (min(x for x, y in red), min(y for x, y in red),
                       max(x for x, y in red), max(y for x, y in red)) if red else None
                return len(red), len({y for x, y in red if x <= 5}), box

            def ov_drag(x, y):
                """개관 지도 (x, y) 에서 (+20, +15) 끌기 → 지도 커서 점의 월드 좌표가 바뀌었나.
                (world 가 옆 점을 먼저 보내 끈 뒤 X,Y 칸이 새로 쓰임)"""
                w0 = world(cx, cy)
                MK = win32con.MK_LBUTTON
                win32gui.PostMessage(ov, win32con.WM_LBUTTONDOWN, MK, win32api.MAKELONG(x, y))
                pump(0.3)
                win32gui.PostMessage(ov, win32con.WM_MOUSEMOVE, MK, win32api.MAKELONG(x + 20, y + 15))
                pump(0.3)
                win32gui.PostMessage(ov, win32con.WM_LBUTTONUP, 0, win32api.MAKELONG(x + 20, y + 15))
                pump(1)
                return world(cx, cy)[:2] != w0[:2]

            ow, oh = win32gui.GetClientRect(ov)[2:]
            n0, e0, b0 = ov_red()
            mv0 = ov_drag(ow // 2, oh // 2)
            check(n0 == 0 and not mv0, '전체 범위보다 줄임(%d%%) → 개관 지도 빨간 네모 숨김(빨간 점 %d) · '
                  '개관 지도 가운데를 끌어도 지도 그대로(%s)' % (zoom(), n0, not mv0))
            for _ in range(2):
                app.menu('View', 'Zoom In')
                pump(0.5)
                click(cx, cy)
                pump(1)
            n1, e1, b1 = ov_red()
            check(zoom() > 150 and n1 > 0 and b1 is not None and b1[0] > 5,
                  'View › Zoom In 두 번(%d%%) → 개관 지도 빨간 네모(원본 · 빨간 점 %d · 범위 %s)' % (zoom(), n1, b1))
            if b1:
                check(ov_drag((b1[0] + b1[2]) // 2, (b1[1] + b1[3]) // 2),
                      '확대한 채 개관 지도의 네모를 끌면 지도가 옮겨짐(원본)')
                n1, e1, b1 = ov_red()
            if b1:
                # 휠 버튼 끌기로 지도를 오른쪽으로 → 화면이 전체 범위 왼쪽 밖으로 → 네모 왼쪽 변이 개관 지도 밖
                # (네모 폭 = 지도 창 폭 · 네모 왼쪽 + 폭/3 만큼 옮김)
                bw = max(1, b1[2] - b1[0])
                need = int((b1[0] + bw / 3.0) * r / bw)
                MKM = 0x10                                  # MK_MBUTTON
                while need > 0:
                    step = min(need, r * 8 // 10)
                    x0, y0 = r // 10, b // 2
                    win32gui.SendMessage(mw, win32con.WM_MBUTTONDOWN, MKM, win32api.MAKELONG(x0, y0))
                    pump(0.3)                       # 잡을 때 끼어드는 진짜 커서 움직임 먼저(위 drag 와 같음)
                    win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, MKM, win32api.MAKELONG(x0 + step, y0))
                    win32gui.SendMessage(mw, win32con.WM_MBUTTONUP, 0, win32api.MAKELONG(x0 + step, y0))
                    pump(0.6)
                    need -= step
                n2, e2, b2 = ov_red()
                check(n2 > 0 and e2 >= 15,
                      '확대한 채 화면을 전체 범위 왼쪽 밖으로 → 개관 지도 네모의 나간 왼쪽 변을 안쪽 끝에 그림'
                      '(왼쪽 끝 빨간 줄 %d줄 · 빨간 점 범위 %s → %s)' % (e2, b1, b2))
            win32gui.PostMessage(ov, win32con.WM_CLOSE, 0, 0)
            pump(0.5)
        esc(mw)
        pump(0.5)
        app.menu('View', 'Full Extent')
        pump(1.5)
        check(zoom() == 100, 'View › Full Extent → %d%%' % zoom())

        # 처음 지도 범위 밖 새 절점: 41% 로 줄여 화면 왼쪽 위(전체 범위 밖 빈 자리)에 절점 도구 →
        # Full Extent(지도 크기는 그대로 — 화면 밖) → 휠로 줄여 찾아가 Select 로 찍으면 그 절점
        wheel1(-120 * 4)
        p_out = (16, 16)
        w_out = world(*p_out)
        x_lo, x_hi = sorted((box[0][0], box[1][0]))
        y_lo, y_hi = sorted((box[0][1], box[1][1]))
        check(zoom() == 41 and not (x_lo <= w_out[0] <= x_hi and y_lo <= w_out[1] <= y_hi),
              '%d%% 화면 왼쪽 위 %s = 전체 범위(%.1f~%.1f, %.1f~%.1f) 밖' % (zoom(), w_out[:2], x_lo, x_hi, y_lo, y_hi))
        far0 = net_state(main_hwnd, recv, out, 'far_a')
        tool(169)
        t0 = time.time()
        hover(*p_out)
        click(*p_out)
        got = wait_for(lambda s: s == 'CHANGED', 3, t0)
        esc(mw)
        pump(0.5)
        far1 = net_state(main_hwnd, recv, out, 'far_node')
        new = [k for k in rows(far1, '[COORDINATES]') if k not in rows(far0, '[COORDINATES]')]
        nid = new[0] if len(new) == 1 else None
        nxy = tuple(float(v) for v in rows(far1, '[COORDINATES]')[nid][1:3]) if nid else (0.0, 0.0)
        s41, _ = view()
        check(nid is not None and got is not None and same_pt(nxy, w_out, s41),
              '전체 범위 밖 빈 자리에 절점 도구 → 원본대로 새 절점 %s %s · CHANGED · EXPORT 에 실림' % (new, nxy))
        app.menu('View', 'Full Extent')
        pump(1.5)

        def topix(p):
            s, c = view()
            return cx + (p[0] - c[0]) * s, cy - (p[1] - c[1]) * s
        q = topix(nxy)
        check(not (0 <= q[0] < r and 0 <= q[1] < b),
              'Full Extent(지도 크기 그대로) → 새 절점은 화면 밖(%.0f, %.0f)' % q)
        found = None
        for _ in range(12):
            wheel1(-120)
            q = topix(nxy)
            if 12 <= q[0] < r - 12 and 12 <= q[1] < b - 12:
                found = (int(round(q[0])), int(round(q[1])))
                break
        check(found is not None, '휠로 줄여 새 절점 %s 가 화면에 들어옴(%d%%)' % (nid, zoom()))
        if found and nid:
            app.menu('Edit', 'Select Object')
            pump(0.5)
            t0 = time.time()
            click(*found)
            got = wait_for(lambda s: s.startswith('SEL '), 3, t0)
            check(got == 'SEL NODE ' + nid, '그 자리를 찍으면 새 절점이 골라짐(지도에 그려짐): %s' % got)

        # RELOAD 가 줄인 화면을 지킴: 같은 망 → % · 화면 그대로 / 새 절점이 든 망(지도 크기 커짐) →
        # 화면 그대로 · 확대 % 는 새 전체 범위 기준(ZoomIndex · ZoomFactor 맞음) · Zoom Out 흐림도 그대로 맞음
        za = zoom()
        sa, ca = view()
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(같은 망 · 줄인 화면 %d%%)' % za)
        pump(3)
        sb, cb = view()
        check(zoom() == za and abs(sb - sa) <= 0.01 * sa and same_pt(cb, ca, sb),
              'RELOAD(같은 망) → 줄인 화면 그대로 %d%% → %d%%' % (za, zoom()))
        # EXPORT 한 망에는 [BACKDROP] DIMENSIONS(그때 지도 크기)가 있어 다시 읽어도 전체 범위가 안
        # 바뀜 → 그 줄을 빼 새 절점까지 든 범위로(캐드 INP 처럼) — 커진 망 길을 정말 지나게
        with open(os.path.join(out, 'state_far_node.inp'), encoding='cp949', errors='replace') as f_:
            far_txt = [ln for ln in f_ if not ln.strip().upper().startswith('DIMENSIONS')]
        far_inp = os.path.join(out, 'far_node_nodim.inp')
        with open(far_inp, 'w', encoding='cp949', newline='') as f_:
            f_.writelines(far_txt)
        check(send(main_hwnd, recv, 'RELOAD ' + far_inp), 'RELOAD(새 절점이 든 망 · 지도 크기 줄 없음)')
        pump(3)
        zc = zoom()
        sc, cc = view()
        gray = menu_grayed(app, 'View', 'Zoom Out')
        check(abs(sc - sa) <= 0.01 * sa and same_pt(cc, ca, sc),
              'RELOAD(지도 크기가 커진 망) → 화면 그대로(비례 %.4f → %.4f)' % (sa, sc))
        app.menu('View', 'Full Extent')
        pump(1.5)
        sf, _ = view()
        want = round(100 * sa / sf)
        check(sf < 0.98 * s0, '새 절점이 든 망의 전체 범위가 정말 커짐(전체 범위 비례 %.4f → %.4f)' % (s0, sf))
        check(abs(zc - want) <= 1 and gray == (zc < 100),
              'RELOAD 뒤 확대 %d%% = 새 전체 범위 기준 %d%% · Zoom Out 흐림 %s(전체 범위보다 줄였으면 흐림)'
              % (zc, want, gray))
        # 전체 범위(100% · ZoomIndex 0)에서 커진 망 RELOAD → 화면 그대로 · 확대 % = 새 전체 범위 기준
        # (100 넘음) · Zoom Out 켜짐(앞 단계 = 새 전체 범위가 줄임) — 전: 옛 배율만 넣으면 ZoomIndex 0 에
        # 남아 100% · Zoom Out 흐림
        send(main_hwnd, recv, 'RELOAD ' + inp)
        pump(3)
        app.menu('View', 'Full Extent')
        pump(1.5)
        s100, c100 = view()
        z100 = zoom()
        send(main_hwnd, recv, 'RELOAD ' + far_inp)
        pump(3)
        zd = zoom()
        sd, cd = view()
        gray = menu_grayed(app, 'View', 'Zoom Out')
        want = round(100 * s100 / sf)
        check(z100 == 100 and abs(sd - s100) <= 0.01 * s100 and same_pt(cd, c100, sd)
              and want > 100 and abs(zd - want) <= 1 and not gray,
              '100%% 에서 RELOAD(커진 망) → 화면 그대로(비례 %.4f → %.4f) · 확대 %d%% = 새 전체 범위 기준 %d%% · '
              'Zoom Out 켜짐 %s' % (s100, sd, zd, want, not gray))
        send(main_hwnd, recv, 'RELOAD ' + inp)
        pump(3)
        app.menu('View', 'Full Extent')
        pump(1)
    finally:
        win32gui.SetWindowPos(main_hwnd, win32con.HWND_NOTOPMOST, 0, 0, 0, 0,
                              win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE)


def g1_exit(exe, inp, out, recv, link_id):
    """0.71b 3차 G1 — 바꿔 넣기를 기다리는 동안 File › Exit(Close 를 바로 불러 WM_CLOSE 훅을 안 거침).
    전: 곧바로 BYE · 망을 푼 뒤 기다리던 EXPORT 가 EXPORTFAIL Access violation · 고친 값이 캐드로 못 감
    (검토 exp14). 이제 닫기를 끝난 뒤로 미룸: 고친 값이 캐드 파일에 들어간 뒤 BYE · 종료 코드 0 ·
    오류 창 · .tmp 없음. EPANET 을 닫으므로 따로 띄움(이 시험이 띄운 것만 닫음)."""
    out = os.path.join(out, 'g1_exit')
    os.makedirs(out, exist_ok=True)
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env')
    os.makedirs(env['APPDATA'], exist_ok=True)
    netc = os.path.join(out, 'g1_exit' + os.path.splitext(inp)[1])     # 망 파일은 복사본으로
    shutil.copyfile(inp, netc)
    t_start = time.time()
    proc = subprocess.Popen([exe, netc, '/dhlink=%X' % recv], env=env, cwd=os.path.dirname(exe))
    app = App.__new__(App)
    app.proc, app.pid, app.main = proc, proc.pid, None
    fh = None
    try:
        hello = wait_for(lambda s: s.startswith('HELLO '), 20, t_start)
        if not hello:
            check(False, 'G1 File › Exit 시험: HELLO 못 받음')
            return
        mh = int(hello.split()[1], 16)
        app.main = mh
        pump(1.5)
        f = os.path.join(out, 'g1_exit.inp')
        t = time.time()
        send(mh, recv, 'EXPORT ' + f)
        wait_for(lambda s: s == 'EXPORTED ' + f, 5, t)
        edit_prop(app, mh, recv, 'LINK', link_id, 6, '74')
        pump(0.6)
        fh = open(f, 'rb')                       # 캐드가 읽는 중(지우기 공유 없이)
        before = set(app.windows())
        t0 = time.time()
        send(mh, recv, 'EXPORT ' + f)
        pump(0.5)
        t1 = time.time()
        win32gui.PostMessage(mh, win32con.WM_COMMAND, app.menu_id('File', 'Exit'), 0)
        pump(0.6)
        send(mh, recv, 'EXPORT ' + f)            # 캐드의 같은 부탁(H1)
        pump(0.9)
        mid = [s for t_, s in GOT if t_ >= t1]
        alive = proc.poll() is None
        dlg = [(win32gui.GetWindowText(h), win32gui.GetClassName(h)) for h in app.windows()
               if h not in before and win32gui.GetClassName(h) == '#32770']
        fh.close()
        fh = None
        wait_for(lambda s: s == 'BYE', 6, t1)
        try:
            proc.wait(8)
        except subprocess.TimeoutExpired:
            pass
        ans = [s.split()[0] for t_, s in GOT if t_ >= t0 and (s.startswith('EXPORT') or s == 'BYE')]
        val, ends = None, False
        if os.path.exists(f):
            data = open(f, 'rb').read()
            ends = data.rstrip().endswith(b'[END]')
            sec = ''
            for ln in data.decode('cp949', 'replace').splitlines():
                s_ = ln.split(';')[0].strip()
                if s_.startswith('['):
                    sec = s_.upper()
                elif sec == '[PIPES]' and s_.split()[:1] == [link_id]:
                    val = s_.split()[4]
        check(alive and not mid and not dlg and ans[:1] == ['EXPORTED'] and ans[-1:] == ['BYE']
              and 'EXPORTFAIL' not in ans and val == '74' and ends and not os.path.exists(f + '.tmp')
              and proc.poll() == 0,
              'G1 파일을 열어 둔 채 EXPORT → 기다리는 동안 File › Exit → 닫기 미룸(그동안 살아 있음 %s · 받은 것 %s · '
              '오류 창 %s) → 닫으면 %s · 캐드 파일 관경 %s(고친 값 74) · [END] %s · .tmp 없음 %s · 종료 코드 %s'
              % (alive, [x[:40] for x in mid], dlg, ans, val, ends, not os.path.exists(f + '.tmp'), proc.poll()))
    finally:
        if fh:
            fh.close()
        if proc.poll() is None:
            for h in app.windows():
                if win32gui.GetClassName(h) == '#32770':
                    win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            pump(0.5)
            try:
                win32gui.PostMessage(app.main, win32con.WM_CLOSE, 0, 0)
                pump(2)
                proc.wait(5)
            except Exception:
                proc.kill()


def main():
    exe, inp, out, link_id, node_id = sys.argv[1:6]
    inp, out = os.path.abspath(inp), os.path.abspath(out)   # EPANET 은 bin 에서 뜸 — 상대 경로는 못 찾음
    # second objects for the Find test (another link / node of the network)
    link2 = sys.argv[6] if len(sys.argv) > 6 else '111'
    node2 = sys.argv[7] if len(sys.argv) > 7 else '21'
    os.makedirs(out, exist_ok=True)
    recv = make_receiver()
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env')
    os.makedirs(env['APPDATA'], exist_ok=True)
    proc = subprocess.Popen([exe, inp, '/dhlink=%X' % recv], env=env,
                            cwd=os.path.dirname(exe))
    app = App.__new__(App)          # reuse helpers without launching again
    app.proc, app.pid, app.main = proc, proc.pid, None
    try:
        hello = wait_for(lambda s: s.startswith('HELLO '), 20)
        check(hello is not None, 'HELLO 받음')
        if not hello:
            return
        main_hwnd = int(hello.split()[1], 16)
        app.main = main_hwnd
        check(win32gui.GetMenu(main_hwnd) != 0, 'HELLO 핸들 = 주 폼(주 메뉴가 있는 창)')
        pump(1)

        # 0.71b 검토 F5: Auto-Length 켬 · 누르기만 → 관 길이 그대로 · CHANGED 없음 / 끌면 → 다시 셈
        auto_length(app, main_hwnd, recv, out, inp, node_id)

        # SELECT LINK -> map + Browser show it; no SEL echo
        t0 = time.time()
        check(send(main_hwnd, recv, 'SELECT LINK ' + link_id), 'SELECT LINK 바로 답')
        pump(1.5)
        check(not any(s.startswith('SEL ') for t, s in GOT if t >= t0),
              'SELECT LINK 뒤 SEL 되돌림 없음')
        app.shot(main_hwnd, os.path.join(out, 'select_link.png'))

        # SELECT NODE -> no echo
        t0 = time.time()
        send(main_hwnd, recv, 'SELECT NODE ' + node_id)
        pump(1.5)
        check(not any(s.startswith('SEL ') for t, s in GOT if t >= t0),
              'SELECT NODE 뒤 SEL 되돌림 없음')
        app.shot(main_hwnd, os.path.join(out, 'select_node.png'))

        # unknown ID: answered, ignored, no window
        before = set(app.windows())
        send(main_hwnd, recv, 'SELECT LINK 없는관_XYZ')
        pump(1)
        check(set(app.windows()) <= before, '없는 ID: 창 안 뜸')

        # user selection by View|Find (Map Finder) -> SEL; the Browser list,
        # a map click and Find all end in TBrowserForm.UpdateBrowser.
        # (A click posted to the Browser's list grid is not usable here: an
        #  LCL grid ignores a mouse press when it cannot take the focus, and
        #  a window started by this script is not the foreground window.)
        app.menu('View', 'Find...')
        fd = app.find('Map Finder', 5)
        check(fd is not None, 'View|Find 창 열림')
        if fd:
            ed = [c for c in app.children(fd) if win32gui.GetClassName(c) == 'Edit'][0]

            def find(kind, oid):
                app.click(fd, kind)
                pump(0.3)
                win32gui.SendMessage(ed, win32con.WM_SETTEXT, 0, oid)
                t0 = time.time()
                app.click(fd, 'Find')
                return t0

            t0 = find('Node', node2)
            s1 = wait_for(lambda s: s.startswith('SEL '), 3, t0)
            check(s1 == 'SEL NODE ' + node2, 'Find 로 노드 고르면 %s' % s1)
            t0 = find('Link', link2)
            s2 = wait_for(lambda s: s.startswith('SEL '), 3, t0)
            check(s2 == 'SEL LINK ' + link2, 'Find 로 링크 고르면 %s' % s2)
            t0 = find('Link', link2)
            pump(1.5)
            check(not any(s.startswith('SEL ') for t, s in GOT if t >= t0),
                  '같은 것을 다시 고르면 SEL 안 보냄(연달아 같은 것 금지)')
            app.shot(main_hwnd, os.path.join(out, 'find_link.png'))
            win32gui.PostMessage(fd, win32con.WM_CLOSE, 0, 0)
            pump(0.5)

        # zoom in twice (View|Zoom In + click on the map), then RELOAD
        mw = map_window(app)
        for _ in range(2):
            app.menu('View', 'Zoom In')
            pump(0.5)
            r = win32gui.GetClientRect(mw)
            lp = win32api.MAKELONG(r[2] // 3, r[3] // 3)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, lp)
            pump(1)
        app.shot(main_hwnd, os.path.join(out, 'before_reload.png'))
        t0 = time.time()
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD 바로 답')
        pump(3)
        app.shot(main_hwnd, os.path.join(out, 'after_reload.png'))
        check(proc.poll() is None, 'RELOAD 뒤 살아 있음')

        # TIME (1206 «보고 시각 맞추기»): 해석 결과가 없으면 무시(목록 빈 채 · 되보냄 없음)
        t0 = time.time()
        check(send(main_hwnd, recv, 'TIME 2'), 'TIME 2(해석 결과 없음) 바로 답')
        pump(1)
        tbox, tbar = time_controls(app, main_hwnd)
        check(proc.poll() is None and not any(s.startswith('TIME') for t, s in GOT if t >= t0)
              and (tbox is None or win32gui.SendMessage(tbox, 0x146, 0, 0) <= 0),
              '해석 결과 없을 때 TIME 2 → 무시(살아 있음 · 시각 목록 빔 · 되보냄 없음)')

        # RUN -> RUN <inp>|<out>
        t0 = time.time()
        send(main_hwnd, recv, 'RUN')
        run = wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'), 60, t0)
        check(run is not None and run.startswith('RUN '), 'RUN 알림: %s' % run)
        if run and run.startswith('RUN '):
            a, b = run[4:].split('|')
            check(os.path.isfile(a) and os.path.isfile(b), 'RUN 두 경로가 실제 파일')
            with open(b, 'rb') as f:
                check(int.from_bytes(f.read(4), 'little') == 516114521, '결과 파일 표식')
        check(not any(win32gui.GetWindowText(h) == 'Run Status' for h in app.windows()),
              'Run Status 창이 남지 않음')

        # TIME (1206 «보고 시각 맞추기» — 캐드 도킹 칸의 시간 고르기와 양방향): CAPS 에 TIME ·
        # TIME <k> → 보고 시각 k(Browser 시각 목록 · 스크롤 막대 · 지도 시간 범례 = 사람이 목록에서
        # 고를 때와 같은 길) · 받은 TIME 은 되보내지 않음 · 범위 밖 · 수 아님 · 빈 값은 무시 · 사람이
        # 바꾸면(스크롤 막대 WM_HSCROLL — 창 메시지) 0.3초 묶어 마지막 값만 TIME <k>
        caps = [s for t, s in GOT if s.startswith('CAPS ')]
        check(bool(caps) and 'TIME' in caps[0].split()[1:], 'CAPS 에 TIME: %s' % (caps[:1],))
        tbox, tbar = time_controls(app, main_hwnd)
        check(tbox is not None and tbar is not None, 'Browser 보고 시각 목록 · 스크롤 막대 찾음')
        if tbox and tbar:
            def period():
                return (win32gui.SendMessage(tbox, 0x147, 0, 0),     # CB_GETCURSEL
                        win32gui.SendMessage(tbar, 0xE1, 0, 0))      # SBM_GETPOS

            def legend():
                return next((win32gui.GetWindowText(c) for c in app.children(mw)
                             if win32gui.GetWindowText(c).startswith('Day ')), '')
            nper = win32gui.SendMessage(tbox, 0x146, 0, 0)          # CB_GETCOUNT
            check(period() == (0, 0) and nper > 6, '해석 뒤 보고 시각 0 · 시각 %d개' % nper)
            t0 = time.time()
            check(send(main_hwnd, recv, 'TIME 2'), 'TIME 2 바로 답')
            pump(1)
            check(period() == (2, 2) and legend().endswith(' 2:00 AM'),
                  'TIME 2 → 보고 시각 2(목록 · 스크롤 막대 %s · 지도 시간 범례 %r)' % (period(), legend()))
            check(not any(s.startswith('TIME') for t, s in GOT if t >= t0), '받은 TIME 2 를 되보내지 않음')
            t0 = time.time()
            for bad in ('TIME %d' % nper, 'TIME -1', 'TIME abc', 'TIME'):
                send(main_hwnd, recv, bad)
            pump(1)
            check(period() == (2, 2) and not any(s.startswith('TIME') for t, s in GOT if t >= t0),
                  '범위 밖(TIME %d · -1) · 수 아님 · 빈 TIME → 무시(보고 시각 %s) · 되보냄 없음' % (nper, period()))
            t0 = time.time()
            for code in (win32con.SB_LINEDOWN,) * 3 + (win32con.SB_ENDSCROLL,):
                win32gui.PostMessage(win32gui.GetParent(tbar), win32con.WM_HSCROLL, code, tbar)
            pump(1.5)
            out_t = [s for t, s in GOT if t >= t0 and s.startswith('TIME')]
            check(period() == (5, 5) and legend().endswith(' 5:00 AM') and out_t == ['TIME 5'],
                  '사람이 스크롤 막대로 세 번 바꿈 → 보고 시각 %s · 0.3초 묶어 마지막 값만 보냄 %s' % (period(), out_t))
            t0 = time.time()
            send(main_hwnd, recv, 'TIME 0')
            pump(1)
            check(period() == (0, 0) and not any(s.startswith('TIME') for t, s in GOT if t >= t0),
                  'TIME 0 → 첫 보고 시각 · 되보냄 없음')
            # 0.71b 검토 3번(낡은 TIME): 사람이 시각을 바꾼 뒤 0.3초 묶음이 가기 전에 ⓐ 캐드 RUN → 기다리던
            # TIME 을 버림(DhTimeCancel — 해석이 시각을 0 으로 되돌린 뒤 TIME 이 가지 않음) · ⓑ 사람이
            # Project › Run Analysis → 묶음이 해석 중(결과 없음 · Run Status 창이 떠 있음)에 돌면 안 보냄
            # (SendTime 은 보낼 때의 RunFlag · CurrentPeriod 를 봄 — 기다리던 값을 그대로 보내지 않음)
            hs = win32gui.GetParent(tbar)
            t0 = time.time()
            win32gui.SendMessage(hs, win32con.WM_HSCROLL, win32con.SB_LINEDOWN, tbar)
            changed_to = period()
            send(main_hwnd, recv, 'RUN')
            run2 = wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'), 30, t0)
            pump(1)
            out_t = [s for t, s in GOT if t >= t0 and s.startswith('TIME')]
            check(changed_to == (1, 1) and run2 is not None and run2.startswith('RUN ') and not out_t
                  and period() == (0, 0),
                  '시각을 %s 로 바꾸고 0.3초 안에 캐드 RUN → 기다리던 TIME 버림(해석 뒤 보고 시각 %s · 보낸 TIME %s)'
                  % (changed_to, period(), out_t))
            t0 = time.time()
            win32gui.SendMessage(hs, win32con.WM_HSCROLL, win32con.SB_LINEDOWN, tbar)
            win32gui.SendMessage(hs, win32con.WM_HSCROLL, win32con.SB_LINEDOWN, tbar)
            changed_to = period()
            app.menu('Project', 'Run Analysis')
            rs = None
            for _ in range(20):
                pump(0.25)
                rs = next((h for h in app.windows() if win32gui.GetWindowText(h) == 'Run Status'), None)
                if rs and time.time() - t0 > 1.2:
                    break
            out_t = [s for t, s in GOT if t >= t0 and s.startswith('TIME')]
            if rs:
                app.click(rs, 'OK')
                pump(1.5)
            out_t2 = [s for t, s in GOT if t >= t0 and s.startswith('TIME')]
            check(changed_to == (2, 2) and rs is not None and not out_t2 and period() == (0, 0)
                  and not any(win32gui.GetWindowText(h) == 'Run Status' for h in app.windows()),
                  '시각을 %s 로 바꾸고 곧바로 Project › Run Analysis → 해석 중(Run Status 창 %s)엔 TIME 안 보냄 %s · '
                  'OK 뒤 보고 시각 %s · 보낸 TIME %s' % (changed_to, rs is not None, out_t, period(), out_t2))

        # ARRANGE by the main menu's WM_COMMAND (what the add-in does)
        win32gui.SetWindowPos(mw, 0, 300, 200, 500, 400, win32con.SWP_NOZORDER)
        pump(0.5)
        r1 = win32gui.GetWindowRect(mw)
        app.menu('Window', 'Arrange')
        pump(1.5)
        r2 = win32gui.GetWindowRect(mw)
        check(r1 != r2, '주 메뉴 WM_COMMAND 로 Arrange: %s -> %s' % (r1, r2))
        win32gui.SetWindowPos(mw, 0, 300, 200, 500, 400, win32con.SWP_NOZORDER)
        pump(0.5)
        send(main_hwnd, recv, 'ARRANGE')
        pump(1.5)
        check(win32gui.GetWindowRect(mw) == r2, 'ARRANGE 명령 = Window|Arrange')

        # Pinned while docked (JACK 1205): the caption and the borders of the
        # Network Map and the Browser answer HTBORDER, so a drag does nothing
        # (Arrange above still places them).
        HTBORDER = 18
        bw = next((c for c in app.children(main_hwnd) if win32gui.GetWindowText(c) == 'Browser'), None)

        def hits(w):
            l, t, r, b = win32gui.GetWindowRect(w)
            pts = {'제목줄': ((l + r) // 2 - 20, t + 10), '왼쪽 테두리': (l + 1, (t + b) // 2),
                   '오른쪽 아래 모서리': (r - 2, b - 2)}
            return {k: win32gui.SendMessage(w, win32con.WM_NCHITTEST, 0,
                                            win32api.MAKELONG(x & 0xFFFF, y & 0xFFFF))
                    for k, (x, y) in pts.items()}

        for name, w in (('Network Map', mw), ('Browser', bw)):
            if not w:
                check(False, '%s 창 찾기' % name)
                continue
            got = hits(w)
            check(all(v == HTBORDER for v in got.values()), '%s 고정 — 잡아 끌 곳 없음 %s' % (name, got))

        # JACK 1205 «창 분리»: PIN 0 → 고정 풂(제목줄 = HTCAPTION · 테두리 = 크기 바꾸기 자리,
        # 원본 그대로) · RELOAD 뒤에도 풂 유지 · PIN 1 → 다시 고정(모두 HTBORDER)
        caps = [s for t, s in GOT if s.startswith('CAPS ')]
        check(bool(caps) and 'PIN' in caps[0].split()[1:], 'CAPS 에 PIN: %s' % (caps[:1],))
        HTCAPTION, HTLEFT, HTBOTTOMRIGHT = 2, 10, 17
        free = {'제목줄': HTCAPTION, '왼쪽 테두리': HTLEFT, '오른쪽 아래 모서리': HTBOTTOMRIGHT}
        check(send(main_hwnd, recv, 'PIN 0'), 'PIN 0 바로 답')
        pump(0.8)
        for name, w in (('Network Map', mw), ('Browser', bw)):
            if w:
                got = hits(w)
                check(got == free, 'PIN 0 → %s 고정 풂(원본처럼 끌고 크기 바꿈) %s' % (name, got))
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(PIN 0 상태)')
        pump(3)
        got = hits(mw)
        check(got == free, 'RELOAD 뒤에도 PIN 0 유지(마지막 상태) — Network Map %s' % got)
        check(send(main_hwnd, recv, 'PIN 1'), 'PIN 1 바로 답')
        pump(0.8)
        for name, w in (('Network Map', mw), ('Browser', bw)):
            if w:
                got = hits(w)
                check(all(v == HTBORDER for v in got.values()), 'PIN 1 → %s 다시 고정 %s' % (name, got))

        # CAD-like wheel zoom and wheel-button pan while docked (JACK 1205):
        # in then out (or there and back) gives the same map as before.
        from PIL import ImageChops

        def mapshot(name):
            fn = os.path.join(out, name + '.png')
            app.shot(main_hwnd, fn)
            return map_pixels(app, main_hwnd, fn)[0]

        def same(a, b):
            return small_diff(a, b, 6)

        # 0.71b 검토 F8: 견줌은 지도 그림 자리만(map_pixels) · 고른 것의 강조 네모는 깜박이므로
        # (Fmap Timer1 — 찍는 때에 따라 있다 없다) 먼저 Esc 로 풂
        win32gui.PostMessage(mw, win32con.WM_KEYDOWN, win32con.VK_ESCAPE, 0x00010001)
        win32gui.PostMessage(mw, win32con.WM_KEYUP, win32con.VK_ESCAPE, 0xC0010001)
        pump(0.8)
        cl, ct, cr, cb = win32gui.GetClientRect(mw)
        pt = visible_point(mw, cr // 2 + 37, cb // 2 - 23)     # off centre · 화면에 보이는 자리
        sx, sy = win32gui.ClientToScreen(mw, pt) if pt else (0, 0)
        w0 = mapshot('wheel0')
        up = bool(pt) and wheel_msg(app, mw, sx, sy, 120)
        pump(1)
        w1 = mapshot('wheel1')
        down = bool(pt) and wheel_msg(app, mw, sx, sy, -120)
        pump(1)
        w2 = mapshot('wheel2')
        if up and down:
            check(ImageChops.difference(w0, w1).getbbox() is not None, '휠 올림 → 확대(지도 바뀜)')
            check(same(w0, w2), '휠 올렸다 내림 → 처음 그대로(커서 밑 점 고정)')
        else:
            undecided('휠 올림 → 확대 · 올렸다 내림 → 처음 그대로 — 휠을 못 보냄')
        cl, ct, cr, cb = win32gui.GetClientRect(mw)
        x0, y0 = cr // 2, cb // 2
        MK_MBUTTON = 0x10

        def drag(ax, ay, bx, by):
            win32gui.SendMessage(mw, win32con.WM_MBUTTONDOWN, MK_MBUTTON, win32api.MAKELONG(ax, ay))
            # 0.71b: 휠 버튼 끌기도 누른 동안 마우스를 잡음 → 잡을 때 Windows 가 진짜 커서 자리로 만든
            # WM_MOUSEMOVE 가 끼어듦(화면 이동은 움직임마다 더함) — 그것이 먼저 처리되게 잠깐 쉼
            pump(0.3)
            win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, MK_MBUTTON, win32api.MAKELONG(bx, by))
            win32gui.SendMessage(mw, win32con.WM_MBUTTONUP, 0, win32api.MAKELONG(bx, by))
            pump(1)
        p0 = mapshot('pan0')
        cur0 = win32gui.GetCursorPos()
        drag(x0, y0, x0 + 60, y0 + 30)
        p1 = mapshot('pan1')
        drag(x0 + 60, y0 + 30, x0, y0)
        p2 = mapshot('pan2')
        cur1 = win32gui.GetCursorPos()
        check(ImageChops.difference(p0, p1).getbbox() is not None, '휠 버튼 끌기 → 지도 이동')
        # 끄는 동안 진짜 마우스가 이 창 위에서 움직이면 그 MOUSEMOVE 도 끌기에 들어감(사용자가 PC 를 쓰는 중)
        if not same(p0, p2) and cur1 != cur0:
            undecided('되돌려 끌면 처음 그대로 — 그사이 진짜 마우스가 움직임(%s → %s)' % (cur0, cur1))
        else:
            check(same(p0, p2), '되돌려 끌면 처음 그대로%s' % (
                '' if same(p0, p2) else ' — 차이 자리 %s · 커서 %s' % (ImageChops.difference(p0, p2).getbbox(), cur1)))

        # CHANGED: 값 고침 — 속성 창에서 관 <link_id> 의 관경(줄 6)을 고침(창 메시지만).
        # (모양 편집 — 지우기 · 끌기 · 그리기 … — 의 CHANGED · EXPORT 는 dh_1205 ④ 에서 잼)
        base = net_state(main_hwnd, recv, out, 'value_base')
        t0 = time.time()
        check(edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '21') is True,
              '속성 창 관 %s 관경 고치기(글 칸 뜸)' % link_id)
        check(wait_for(lambda s: s == 'CHANGED', 3, t0) is not None, '처음 고치면 CHANGED')
        t1 = time.time()
        check(edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '22') is True, '한 번 더 고치기')
        pump(1.5)
        check(not any(s == 'CHANGED' for t, s in GOT if t >= t1),
              '이미 고친 상태에서 또 고치면 CHANGED 안 보냄')
        app.shot(main_hwnd, os.path.join(out, 'changed.png'))

        # RELOAD after a change (0.71 RELOADNO — 캐드와 같은 약속): 마지막 EXPORT 뒤에 고친 것이
        # 있으면(아직 캐드로 안 감) 다시 읽지 않음 → RELOADNO + CHANGED(캐드가 EXPORT 로 받아 감) ·
        # 망 그대로 · 저장 물음 없음. EXPORT 뒤 RELOAD → 다시 읽음(고침 표시도 꺼짐).
        def pipe_row(st):
            return next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == link_id), [])
        caps = [s for t, s in GOT if s.startswith('CAPS ')]
        check(bool(caps) and 'RELOADNO' in caps[0].split()[1:], 'CAPS 에 RELOADNO: %s' % (caps[:1],))
        t0 = time.time()
        before = set(app.windows())
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(고친 뒤 · EXPORT 전) 바로 답')
        pump(2)
        got = [s for t, s in GOT if t >= t0]
        check(set(app.windows()) <= before, 'RELOAD(고친 뒤) 저장 물음 없음')
        row = pipe_row(net_state(main_hwnd, recv, out, 'reload_no'))
        check('RELOADNO' in got and 'CHANGED' in got[got.index('RELOADNO'):]
              and len(row) > 4 and float(row[4]) == 22,
              '고친 뒤 EXPORT 전에 RELOAD → RELOADNO + CHANGED · 다시 읽지 않음(관 %s 관경 22 그대로): %s · %s'
              % (link_id, got, row[:5]))
        t0 = time.time()
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(EXPORT 뒤) 바로 답')
        pump(3)
        st = net_state(main_hwnd, recv, out, 'reload_yes')
        check('RELOADNO' not in [s for t, s in GOT if t >= t0] and st == base,
              'EXPORT 뒤 RELOAD → 다시 읽음(관 %s 관경 처음 값 %s)' % (link_id, pipe_row(st)[4:5]))
        t1 = time.time()
        check(edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '23') is True, 'RELOAD 뒤 다시 고치기')
        check(wait_for(lambda s: s == 'CHANGED', 3, t1) is not None,
              'RELOAD 뒤 다시 고치면 CHANGED 다시 보냄')
        st = net_state(main_hwnd, recv, out, 'value_after')
        row = next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == link_id), [])
        check(len(row) > 4 and float(row[4]) == 23 and state_diff(st, base) == ['[PIPES]'],
              '고친 값이 관망에 들어감(관 %s 관경 23 · 다른 구역 그대로): %s' % (link_id, row))
        # RELOADRUN 도 같은 약속: 고친 뒤 EXPORT 전이면 다시 읽지도 해석하지도 않음 → RELOADNO + CHANGED
        t1 = time.time()
        edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '24')
        wait_for(lambda s: s == 'CHANGED', 3, t1)
        t0 = time.time()
        check(send(main_hwnd, recv, 'RELOADRUN ' + inp), 'RELOADRUN(고친 뒤 · EXPORT 전) 바로 답')
        pump(3)
        got = [s for t, s in GOT if t >= t0]
        row = pipe_row(net_state(main_hwnd, recv, out, 'reloadrun_no'))
        check('RELOADNO' in got and 'CHANGED' in got[got.index('RELOADNO'):]
              and not any(s.startswith(('RUN ', 'RUNFAIL')) for s in got) and len(row) > 4 and float(row[4]) == 24,
              '고친 뒤 RELOADRUN → RELOADNO + CHANGED · 다시 읽지도 해석하지도 않음(관경 24 그대로): %s · %s'
              % (got, row[:5]))
        cad_reload(main_hwnd, recv, out, inp)

        def open_row(row_no):
            """속성 창(관 link_id)의 row_no 줄 편집 칸을 엶 — (창, 글 칸, 열림, 까닭) · 못 찾으면 None.
            RELOAD 바로 뒤엔 칸이 안 열릴 때가 있어(실측 · 다시 하면 열림) 한 번 더 함 — 까닭은 남김."""
            why_ = []
            for _ in range(2):
                got_pw = prop_window(app, main_hwnd, recv, 'LINK', link_id)
                if not got_pw:
                    why_.append('속성 창 못 찾음')
                    pump(1)
                    continue
                pe_, pgrid_, fedit_, rh_ = got_pw
                for _ in range(25):
                    win32gui.PostMessage(pgrid_, win32con.WM_KEYDOWN, win32con.VK_UP, 0x00480001)
                    win32gui.PostMessage(pgrid_, win32con.WM_KEYUP, win32con.VK_UP, 0xC0480001)
                pump(0.6)
                lp = win32api.MAKELONG(win32gui.GetClientRect(pgrid_)[2] * 3 // 4, row_no * rh_ + rh_ // 2)
                win32gui.PostMessage(pgrid_, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
                win32gui.PostMessage(pgrid_, win32con.WM_LBUTTONUP, 0, lp)
                pump(0.6)
                if win32gui.IsWindowVisible(fedit_):
                    return pe_, fedit_, True, why_
                why_.append('칸 안 열림')
            return None if not why_ or why_[-1] == '속성 창 못 찾음' else (pe_, fedit_, False, why_)

        # 0.71b 검토 F3: 속성 창 글 칸에 치던 값(Enter 전) — RELOAD 앞에 원본(창을 떠날 때 FormDeactivate)
        # 처럼 확정 → 고친 것이라 RELOADNO + CHANGED · 그 값이 망에 남음(전: 다시 읽어 말없이 사라짐) /
        # 잘못된 값이면(3차 G4) 오류 창 없이 상태 표시줄 알림 · 곧 RELOADNO · 치던 값 그대로
        opened = open_row(6)
        if not opened or not opened[2]:
            check(False, '속성 창 관 %s 관경 줄 편집 칸 열기: %s' % (link_id, opened[3] if opened else '속성 창 못 찾음'))
        else:
            pe, fedit = opened[:2]
            win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, '55')
            before = set(app.windows())
            t0 = time.time()
            send(main_hwnd, recv, 'RELOAD ' + inp)
            pump(2)
            got = [s for t, s in GOT if t >= t0]
            new = [win32gui.GetWindowText(h) for h in app.windows() if h not in before]
            row = pipe_row(net_state(main_hwnd, recv, out, 'typed'))
            check('RELOADNO' in got and 'CHANGED' in got[got.index('RELOADNO'):] and not new
                  and len(row) > 4 and float(row[4]) == 55,
                  '속성 창 글 칸에 55 를 치던 중(Enter 전) RELOAD → 먼저 확정 → RELOADNO + CHANGED · '
                  '다시 읽지 않음(관경 %s) · 창 없음 %s: %s' % (row[4:5], new, got))
            # 0.71.2 I1 뒤: 틀린 값 + «캐드로 안 간 고침»이 함께 있을 때만 RELOADNO(고침이 없으면 미룸 — 아래 I1 시험).
            # 바로 위 net_state 가 EXPORT 로 55 를 받아 갔으므로 여기서 한 번 더 고쳐(56 · EXPORT 안 함) 고침을 남김
            edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '56')
            pump(0.5)
            opened = open_row(6)
            fedit = opened[1] if opened else fedit
            win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, 'abc')
            # 0.71b 3차 G4: 틀린 값이면 오류 창 없이 상태 표시줄 알림 · 곧 RELOADNO · 치던 값은 편집 칸에
            # 그대로(전: 원본 오류 창 — 캐드 뒤에 가려지면 사람이 닫을 때까지 RELOADNO 가 늦어짐)
            before = set(app.windows())
            t0 = time.time()
            send(main_hwnd, recv, 'RELOAD ' + inp)
            no = wait_for(lambda s: s == 'RELOADNO', 2, t0)
            when = next((t for t, s in GOT if t >= t0 and s == 'RELOADNO'), t0 + 9) - t0
            pump(0.5)
            dlg = [(win32gui.GetWindowText(h), win32gui.GetClassName(h)) for h in app.windows()
                   if h not in before and win32gui.GetClassName(h) == '#32770']
            for h in [h for h in app.windows() if h not in before and win32gui.GetClassName(h) == '#32770']:
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            got = [s for t, s in GOT if t >= t0]
            note = [win32gui.GetWindowText(c) for c in app.children(main_hwnd)
                    if '속성 창 값이 틀림' in win32gui.GetWindowText(c)]
            buf = ctypes.create_unicode_buffer(64)        # 다른 프로세스의 글 칸은 WM_GETTEXT 로만 읽힘
            user32.SendMessageW(fedit, win32con.WM_GETTEXT, 64, buf)
            kept = win32gui.IsWindow(fedit) and win32gui.IsWindowVisible(fedit) and buf.value == 'abc'
            win32gui.PostMessage(fedit, win32con.WM_CHAR, 27, 0x00010001)     # 편집 취소(원본 Esc)
            pump(0.5)
            row = pipe_row(net_state(main_hwnd, recv, out, 'typed_bad'))
            check(no == 'RELOADNO' and when < 1.0 and not dlg and bool(note) and kept
                  and len(row) > 4 and float(row[4]) == 56,
                  '고친 것(56)이 있고 잘못된 값(abc)을 치던 중 RELOAD → 오류 창 없음 %s · 상태 표시줄 %r · RELOADNO(%.2f초) · 치던 값 '
                  '편집 칸에 그대로 %s · 다시 읽지 않음(관경 %s): %s' % (dlg, note[:1], when, kept, row[4:5], got))
            # 0.71.2 I1: 틀린 값만 있고 캐드로 안 간 고침은 없음(바로 위 net_state 가 EXPORT 로 받아 감) →
            # RELOADNO 를 보내지 않고 미룸(전: RELOADNO → 캐드 EXPORT · 다시 보냄 → 또 RELOADNO … 값을 고칠
            # 때까지 되풀이) · 치던 값 그대로 · PING 은 곧 답 · 편집을 취소하면 미룬 RELOAD 가 다시 읽음
            opened = open_row(6)
            if not opened or not opened[2]:
                check(False, 'I1 속성 창 관 %s 관경 줄 편집 칸 열기: %s' % (link_id, opened[3] if opened else '속성 창 못 찾음'))
            else:
                pe, fedit = opened[:2]
                win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, 'abc')
                before = set(app.windows())
                t0 = time.time()
                send(main_hwnd, recv, 'RELOAD ' + inp)
                pump(4)
                got = [s for t, s in GOT if t >= t0]
                dlg = [h for h in app.windows() if h not in before and win32gui.GetClassName(h) == '#32770']
                note = [win32gui.GetWindowText(c) for c in app.children(main_hwnd)
                        if '창을 닫으면 캐드 관망을 읽음' in win32gui.GetWindowText(c)]
                buf = ctypes.create_unicode_buffer(64)
                user32.SendMessageW(fedit, win32con.WM_GETTEXT, 64, buf)
                kept = win32gui.IsWindow(fedit) and win32gui.IsWindowVisible(fedit) and buf.value == 'abc'
                t_p = time.time()
                send(main_hwnd, recv, 'PING')
                pong = wait_for(lambda s: s == 'PONG', 2, t_p)
                check('RELOADNO' not in got and 'CHANGED' not in got and not dlg and bool(note) and kept
                      and pong is not None,
                      'I1 고친 것 없이 틀린 값(abc)만 남은 채 RELOAD → RELOADNO 없이 미룸(받은 것 %s) · 오류 창 없음 %s · '
                      '상태 표시줄 %r · 치던 값 그대로 %s · PING 답 %s' % (got, len(dlg), note[:1], kept, pong))
                win32gui.PostMessage(fedit, win32con.WM_CHAR, 27, 0x00010001)     # 편집 취소(원본 Esc)
                pump(3)
                st = net_state(main_hwnd, recv, out, 'defer_done')
                got = [s for t, s in GOT if t >= t0]
                check('RELOADNO' not in got and st == base,
                      'I1 편집을 취소하면 미룬 RELOAD 가 다시 읽음(RELOADNO 없음 · 관 %s 관경 처음 값 %s)'
                      % (link_id, pipe_row(st)[4:5]))
            win32gui.PostMessage(pe, win32con.WM_CLOSE, 0, 0)
            pump(0.5)
        cad_reload(main_hwnd, recv, out, inp)

        # 0.71b 검토 F2(+ D1): File › Save 가 고침 표시를 꺼도 캐드로 안 간 고침은 남음 — ⓐ 고침(CHANGED)
        # → Save → RELOAD → RELOADNO · ⓑ 고치고 곧바로 Save(감시 0.25초 안 — CHANGED 를 못 본 채)여도
        # Save 가 CHANGED 를 보내고 RELOAD → RELOADNO. 저장은 출력 폴더의 복사본(.net)에(창 없이 ·
        # 시험에 준 파일은 안 건드림) · 끝나면 cad_reload 로 처음 파일
        if inp.lower().endswith('.net'):
            import shutil
            netc = os.path.join(out, 'save_copy.net')
            shutil.copyfile(inp, netc)
            send(main_hwnd, recv, 'RELOAD ' + netc)
            pump(3)
            t0 = time.time()
            edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '31')
            ch = wait_for(lambda s: s == 'CHANGED', 3, t0)
            before = set(app.windows())
            app.menu('File', 'Save')
            pump(1.5)
            new = [win32gui.GetWindowText(h) for h in app.windows() if h not in before]
            t1 = time.time()
            send(main_hwnd, recv, 'RELOAD ' + inp)
            pump(2)
            got = [s for t, s in GOT if t >= t1]
            row = pipe_row(net_state(main_hwnd, recv, out, 'saved'))
            check(ch is not None and not new and 'RELOADNO' in got and 'CHANGED' in got[got.index('RELOADNO'):]
                  and len(row) > 4 and float(row[4]) == 31,
                  '고침(CHANGED) → File › Save(창 없음 %s) → RELOAD → RELOADNO + CHANGED · 다시 읽지 않음(관경 %s): %s'
                  % (new, row[4:5], got))
            opened = open_row(6)
            if not opened or not opened[2]:
                check(False, '속성 창 관 %s 관경 줄 편집 칸 열기(저장 시험): %s'
                      % (link_id, opened[3] if opened else '속성 창 못 찾음'))
            else:
                pe, fedit = opened[:2]
                win32gui.SendMessage(fedit, win32con.WM_SETTEXT, 0, '41')
                t2 = time.time()
                win32gui.PostMessage(fedit, win32con.WM_CHAR, 13, 0x001C0001)
                win32gui.PostMessage(main_hwnd, win32con.WM_COMMAND, app.menu_id('File', 'Save'), 0)
                pump(1.5)
                ch2 = [s for t, s in GOT if t >= t2 and s == 'CHANGED']
                t3 = time.time()
                send(main_hwnd, recv, 'RELOAD ' + inp)
                pump(2)
                got = [s for t, s in GOT if t >= t3]
                row = pipe_row(net_state(main_hwnd, recv, out, 'saved_fast'))
                check(len(ch2) == 1 and 'RELOADNO' in got and len(row) > 4 and float(row[4]) == 41,
                      '고치고(Enter) 곧바로 File › Save(감시 타이머 사이) → Save 가 CHANGED %d번 · RELOAD → %s · '
                      '다시 읽지 않음(관경 %s)' % (len(ch2), got, row[4:5]))
                win32gui.PostMessage(pe, win32con.WM_CLOSE, 0, 0)
                pump(0.5)
            cad_reload(main_hwnd, recv, out, inp)
        else:
            undecided('File › Save 뒤 RELOAD(F2) — 시험 망이 .net 이 아니라(Save 가 다른 이름 창을 띄움) 판정 안 함')
        for h in app.windows():                     # 속성 창 닫기(뒤 시험의 키가 그리로 안 가게)
            if h != main_hwnd and win32gui.GetWindowText(h) == 'Pipe ' + link_id:
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        cad_reload(main_hwnd, recv, out, inp)

        # PING
        t0 = time.time()
        send(main_hwnd, recv, 'PING')
        check(wait_for(lambda s: s == 'PONG', 3, t0) is not None, 'PING -> PONG')

        # EXPORT (JACK 1205 — changes made in EPANET go to the CAD): CAPS
        # names it, the network is written with the map, EXPORTED answers
        caps = [s for t, s in GOT if s.startswith('CAPS ')]
        check(bool(caps) and 'EXPORT' in caps[0].split()[1:], 'CAPS 에 EXPORT')
        ex_path = os.path.join(out, 'export_test.inp')
        if os.path.exists(ex_path):
            os.remove(ex_path)
        t0 = time.time()
        check(send(main_hwnd, recv, 'EXPORT ' + ex_path), 'EXPORT 바로 답')
        got = wait_for(lambda s: s.startswith('EXPORTED ') or s.startswith('EXPORTFAIL'), 10, t0)
        check(got == 'EXPORTED ' + ex_path, 'EXPORT → EXPORTED <경로> (%s)' % got)
        txt = open(ex_path, 'rb').read().decode('cp949', 'replace') if os.path.exists(ex_path) else ''
        check('[COORDINATES]' in txt and '[PIPES]' in txt and '[JUNCTIONS]' in txt, 'EXPORT 파일 = 지도까지 든 INP')
        # 0.71b 검토 F6: 못 쓰는 자리(없는 폴더)로 EXPORT → EXPORTFAIL <OS 까닭> <경로>(한 줄 · 전: 원본
        # «File not open» 만) · 상태 표시줄에 «EXPORT 실패» · 창 없음 · 살아 있음
        bad = os.path.join(out, 'no_such_dir', 'x.inp')
        before = set(app.windows())
        t0 = time.time()
        send(main_hwnd, recv, 'EXPORT ' + bad)
        got = wait_for(lambda s: s.startswith('EXPORTED ') or s.startswith('EXPORTFAIL'), 5, t0)
        pump(0.5)
        sb = [win32gui.GetWindowText(c) for c in app.children(main_hwnd)
              if 'EXPORT 실패' in win32gui.GetWindowText(c)]
        check(got is not None and got.startswith('EXPORTFAIL ') and got.endswith(' ' + bad)
              and len(got) > len('EXPORTFAIL  ' + bad) and 'File not open' not in got
              and bool(sb) and set(app.windows()) <= before and proc.poll() is None,
              '없는 폴더로 EXPORT → %r · 상태 표시줄 %r' % (got, sb[:1]))
        # 0.71b 검토 N1: 같은 EXPORT 다시 부탁 — 다 쓴 뒤 바꿔 넣음 · 고친 것 없으면 다시 안 씀
        export_n1(app, main_hwnd, recv, out, inp, link_id)
        # 알림은 X,Y 칸에 씀 — 지도 위에서 마우스가 움직이면 X,Y 로 돌아옴(4초 동안은 뒤에 붙음).
        # 옆 점을 먼저(LCL 은 바로 앞과 같은 자리 움직임을 버림 — dh_1205 world() 참고)
        cr_, cb_ = win32gui.GetClientRect(mw)[2:]
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(cr_ // 2 + 1, cb_ // 2))
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(cr_ // 2, cb_ // 2))
        pump(0.3)
        xy = [win32gui.GetWindowText(c) for c in app.children(main_hwnd)
              if 'X,Y' in win32gui.GetWindowText(c)]
        why = ''
        if not (xy and xy[0].lstrip().startswith('X,Y')):
            # 못 돌아오면 까닭을 보임: 상태 표시줄 글 · 지도 창 크기 · 마우스를 잡은 창
            class GTI(ctypes.Structure):
                _fields_ = [('cbSize', wt.DWORD), ('flags', wt.DWORD)] + [
                    (n, wt.HWND) for n in ('act', 'focus', 'cap', 'menu', 'move', 'caret')] + [('rc', wt.RECT)]
            g = GTI()
            g.cbSize = ctypes.sizeof(GTI)
            ctypes.windll.user32.GetGUIThreadInfo(ctypes.windll.user32.GetWindowThreadProcessId(mw, None),
                                                  ctypes.byref(g))
            gti = (0, 0, 0, g.cap or 0)
            why = ' · 칸 %r · 지도 창 %s 보임 %s · 잡은 창 %s(지도 %s)' % (
                [win32gui.GetWindowText(c)[:60] for c in app.children(main_hwnd)
                 if any(k in win32gui.GetWindowText(c) for k in ('X', 'EXPORT', '%'))][:6],
                win32gui.GetClientRect(mw), win32gui.IsWindowVisible(mw), hex(gti[3]), hex(mw))
        check(bool(xy) and xy[0].lstrip().startswith('X,Y'), '알림 뒤 지도 위 마우스 → X,Y 칸 되돌아옴 %r%s' % (xy[:1], why))

        # JACK 1205 (2): 휠 좌표(도킹 자리) · Esc · 관 위 펌프/밸브 → ADDON ·
        # JACK 1206: 모양 편집도 원본대로(CHANGED · EXPORT 에 실림) · 휠 줌 아웃 한계 풀림
        if os.path.exists(ex_path):
            dh_1205(app, main_hwnd, recv, mw, inp, out, ex_path, link_id)

        # JACK 1205: 뒤로 갈 때 맨 위 유지(도킹이고 캐드로 가면 유지 · 다른 프로그램 · 창 분리면 풂)
        top_keep(app, main_hwnd, recv, link_id)

        # 0.70 검토: 속성 창 크기를 바꾼 뒤 값 칸 너비가 바로 따라감
        prop_resize(app, main_hwnd, recv, link_id)

        # close: BYE, no save question
        t0 = time.time()
        win32gui.PostMessage(main_hwnd, win32con.WM_CLOSE, 0, 0)
        check(wait_for(lambda s: s == 'BYE', 8, t0) is not None, '닫으면 BYE')
        try:
            proc.wait(8)
        except subprocess.TimeoutExpired:
            pass
        check(proc.poll() is not None, '저장 물음 없이 닫힘')

        # 0.71b 3차 G1: 바꿔 넣기를 기다리는 동안 File › Exit → 닫기 미룸(따로 띄운 EPANET)
        g1_exit(exe, inp, out, recv, link_id)
    finally:
        if proc.poll() is None:
            proc.kill()
    summary()


def main_fail():
    """python tools/linktest.py fail <Epanet2w_DH.exe> <tools/linktest_fail.inp> <출력 폴더>

    A run that fails: RUNFAIL comes while the Run Status window is still up,
    and that window stays until the user closes it."""
    exe, inp, out = sys.argv[2:5]
    inp, out = os.path.abspath(inp), os.path.abspath(out)   # EPANET 은 bin 에서 뜸 — 상대 경로는 못 찾음
    os.makedirs(out, exist_ok=True)
    recv = make_receiver()
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env')
    os.makedirs(env['APPDATA'], exist_ok=True)
    proc = subprocess.Popen([exe, inp, '/dhlink=%X' % recv], env=env,
                            cwd=os.path.dirname(exe))
    app = App.__new__(App)
    app.proc, app.pid, app.main = proc, proc.pid, None
    try:
        hello = wait_for(lambda s: s.startswith('HELLO '), 20)
        check(hello is not None, 'HELLO 받음')
        if not hello:
            return
        main_hwnd = app.main = int(hello.split()[1], 16)
        pump(1)
        t0 = time.time()
        check(send(main_hwnd, recv, 'RUN'), 'RUN 바로 답')
        r = wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'), 30, t0)
        check(r is not None and r.startswith('RUNFAIL '), '실패 알림: %s' % r)
        pump(1)
        rs = [h for h in app.windows() if win32gui.GetWindowText(h) == 'Run Status']
        check(len(rs) == 1, 'Run Status 창이 남아 있음(실패)')
        if rs:
            app.shot(rs[0], os.path.join(out, 'run_failed.png'))
            check(send(main_hwnd, recv, 'PING') and
                  wait_for(lambda s: s == 'PONG', 3, time.time() - 0.5) is not None,
                  '창이 떠 있어도 PING -> PONG')
            app.click(rs[0], 'OK')
            pump(2)
        check(not any(s.startswith('RUN') for t, s in GOT if t > t0 and s != r),
              'RUN/RUNFAIL 은 한 번만')
        app.shot(main_hwnd, os.path.join(out, 'after_fail.png'))
        # the Status Report is shown after a failed run (as the original)
        t0 = time.time()
        win32gui.PostMessage(main_hwnd, win32con.WM_CLOSE, 0, 0)
        check(wait_for(lambda s: s == 'BYE', 8, t0) is not None, '닫으면 BYE')
        try:
            proc.wait(8)
        except subprocess.TimeoutExpired:
            pass
        check(proc.poll() is not None, '닫힘')
    finally:
        if proc.poll() is None:
            proc.kill()
    summary()


def main_big():
    """python tools/linktest.py big <Epanet2w_DH.exe> <출력 폴더> [관 수(60000)]

    A large grid network: CAPS right after HELLO, and RELOADRUN (one
    command) ends in exactly one RUN even when reloading takes longer than
    the sender's 1 s wait (RELOAD + a separate RUN lost the RUN there)."""
    import linkbench as lb
    exe, out = sys.argv[2:4]
    out = os.path.abspath(out)
    pipes = int(sys.argv[4]) if len(sys.argv) > 4 else 60000
    os.makedirs(out, exist_ok=True)
    a = os.path.join(out, 'big_a.inp')
    b = os.path.join(out, 'big_b.inp')
    n = lb.grid_inp(a, pipes)
    lb.grid_inp(b, pipes, changed=True)
    recv = make_receiver()
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env')
    os.makedirs(env['APPDATA'], exist_ok=True)
    proc = subprocess.Popen([exe, a, '/dhlink=%X' % recv], env=env,
                            cwd=os.path.dirname(exe))
    try:
        hello = wait_for(lambda s: s.startswith('HELLO '), 180)
        check(hello is not None, 'HELLO 받음(관 %d)' % n)
        if not hello:
            return
        main_hwnd = int(hello.split()[1], 16)
        caps = wait_for(lambda s: s.startswith('CAPS '), 5)
        check(caps is not None and 'RELOADRUN' in caps.split()[1:], 'HELLO 뒤 CAPS RELOADRUN')
        pump(1)
        for k, f in enumerate((b, a)):
            t0 = time.time()
            check(send(main_hwnd, recv, 'RELOADRUN ' + f), 'RELOADRUN %d 바로 답' % (k + 1))
            got = wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'), 180, t0)
            took = time.time() - t0
            check(got is not None and got.startswith('RUN '),
                  'RELOADRUN %d → 해석 알림 RUN(%.1f 초)' % (k + 1, took))
            pump(1.5)
            check(sum(1 for t, s in GOT if t >= t0 and s.startswith('RUN ')) == 1,
                  'RELOADRUN %d → 해석은 한 번' % (k + 1))
            if got and got.startswith('RUN '):
                paths = got[4:].split('|')
                check(len(paths) == 2 and all(os.path.exists(p) for p in paths),
                      'RELOADRUN %d → RUN 두 경로가 실제 파일' % (k + 1))
        # The same RELOADRUN arriving while one waits is dropped (the waiting
        # one reads the file when it runs): three in a row -> two runs (the
        # first, then the one that waited), not three.
        t0 = time.time()
        for _ in range(3):
            lb.send_wait(main_hwnd, recv, 'RELOADRUN ' + b)
        wait_for(lambda s: False, 1)
        end = time.time() + 120
        while time.time() < end and sum(1 for t, s in GOT if t >= t0 and s.startswith('RUN ')) < 2:
            pump(0.5)
        pump(10)
        runs = sum(1 for t, s in GOT if t >= t0 and s.startswith('RUN '))
        check(runs == 2, 'RELOADRUN 셋 잇달아(해석 중 쌓임) → 해석 두 번(같은 것 버림) · 실제 %d번' % runs)
        t0 = time.time()
        check(send(main_hwnd, recv, 'RELOADRUN ' + os.path.join(out, 'no_such_file.inp')),
              'RELOADRUN 없는 파일 — 바로 답')
        pump(3)
        check(not any(s.startswith('RUN') for t, s in GOT if t >= t0),
              'RELOADRUN 없는 파일 → 아무 일 없음(해석 안 함)')
        t0 = time.time()
        win32gui.PostMessage(main_hwnd, win32con.WM_CLOSE, 0, 0)
        check(wait_for(lambda s: s == 'BYE', 15, t0) is not None, '닫으면 BYE')
        try:
            proc.wait(15)
        except subprocess.TimeoutExpired:
            pass
        check(proc.poll() is not None, '저장 물음 없이 닫힘')
    finally:
        if proc.poll() is None:
            proc.kill()
    summary()


if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == 'fail':
        main_fail()
    elif len(sys.argv) > 1 and sys.argv[1] == 'view':
        main_view()
    elif len(sys.argv) > 1 and sys.argv[1] == 'big':
        main_big()
    else:
        main()
