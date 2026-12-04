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


def check(cond, what):
    print('[%s] %s' % ('통과' if cond else '실패', what))
    if not cond:
        FAILS.append(what)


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
    """The map's drawing area cut from a shot of the main window."""
    from PIL import Image
    mr = win32gui.GetWindowRect(map_window(app))
    m0 = win32gui.GetWindowRect(main_hwnd)
    box = (mr[0] - m0[0] + 8, mr[1] - m0[1] + 32, mr[2] - m0[0] - 8, mr[3] - m0[1] - 8)
    im = Image.open(png).convert('L').crop(box)
    return im, sum(1 for v in im.tobytes() if v < 200)


def small_diff(a, b, limit=24):
    """True when two map pictures differ at most in one small spot (the
    selection mark of the Browser's current object)."""
    from PIL import ImageChops
    bb = ImageChops.difference(a, b).getbbox()
    return bb is None or (bb[2] - bb[0] <= limit and bb[3] - bb[1] <= limit)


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
    print('== 모두 통과' if not FAILS else '== 실패 %d개' % len(FAILS))


def map_window(app):
    for c in app.children(app.main):
        if win32gui.GetWindowText(c) == 'Network Map':
            return c
    return None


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
        for name, w in (('Network Map', mw), ('Browser', bw)):
            if not w:
                check(False, '%s 창 찾기' % name)
                continue
            l, t, r, b = win32gui.GetWindowRect(w)
            pts = {'제목줄': ((l + r) // 2 - 20, t + 10), '왼쪽 테두리': (l + 1, (t + b) // 2),
                   '오른쪽 아래 모서리': (r - 2, b - 2)}
            got = {k: win32gui.SendMessage(w, win32con.WM_NCHITTEST, 0,
                                           win32api.MAKELONG(x & 0xFFFF, y & 0xFFFF))
                   for k, (x, y) in pts.items()}
            check(all(v == HTBORDER for v in got.values()), '%s 고정 — 잡아 끌 곳 없음 %s' % (name, got))

        # CAD-like wheel zoom and wheel-button pan while docked (JACK 1205):
        # in then out (or there and back) gives the same map as before.
        from PIL import ImageChops

        def mapshot(name):
            fn = os.path.join(out, name + '.png')
            app.shot(main_hwnd, fn)
            return map_pixels(app, main_hwnd, fn)[0]

        def same(a, b):
            return small_diff(a, b, 6)

        l, t, r, b = win32gui.GetWindowRect(mw)
        sx, sy = (l + r) // 2 + 37, (t + b) // 2 - 23          # screen point (off centre)
        w0 = mapshot('wheel0')
        win32gui.SendMessage(mw, win32con.WM_MOUSEWHEEL, win32api.MAKELONG(0, 120), win32api.MAKELONG(sx & 0xFFFF, sy & 0xFFFF))
        pump(1)
        w1 = mapshot('wheel1')
        win32gui.SendMessage(mw, win32con.WM_MOUSEWHEEL, win32api.MAKELONG(0, (-120) & 0xFFFF), win32api.MAKELONG(sx & 0xFFFF, sy & 0xFFFF))
        pump(1)
        w2 = mapshot('wheel2')
        check(ImageChops.difference(w0, w1).getbbox() is not None, '휠 올림 → 확대(지도 바뀜)')
        check(same(w0, w2), '휠 올렸다 내림 → 처음 그대로(커서 밑 점 고정)')
        cl, ct, cr, cb = win32gui.GetClientRect(mw)
        x0, y0 = cr // 2, cb // 2
        MK_MBUTTON = 0x10

        def drag(ax, ay, bx, by):
            win32gui.SendMessage(mw, win32con.WM_MBUTTONDOWN, MK_MBUTTON, win32api.MAKELONG(ax, ay))
            win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, MK_MBUTTON, win32api.MAKELONG(bx, by))
            win32gui.SendMessage(mw, win32con.WM_MBUTTONUP, 0, win32api.MAKELONG(bx, by))
            pump(1)
        p0 = mapshot('pan0')
        drag(x0, y0, x0 + 60, y0 + 30)
        p1 = mapshot('pan1')
        drag(x0 + 60, y0 + 30, x0, y0)
        p2 = mapshot('pan2')
        check(ImageChops.difference(p0, p1).getbbox() is not None, '휠 버튼 끌기 → 지도 이동')
        check(same(p0, p2), '되돌려 끌면 처음 그대로')

        # CHANGED: delete the current object with the Browser's Delete button
        # (a speed button on the 'Data' page at 38,184 30x27) and answer Yes
        def delete_current():
            # the page holding the item list (the grid 132 px high)
            grid = min([c for c in app.children(br)
                        if 100 < win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1] < 180
                        and win32gui.GetClassName(c) == 'Window'],
                       key=lambda c: (win32gui.GetWindowRect(c)[2] - win32gui.GetWindowRect(c)[0])
                       * (win32gui.GetWindowRect(c)[3] - win32gui.GetWindowRect(c)[1]))
            page = win32gui.GetParent(grid)
            before = set(app.windows())
            lp = win32api.MAKELONG(38 + 15, 184 + 13)
            win32gui.PostMessage(page, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(page, win32con.WM_LBUTTONUP, 0, lp)
            end = time.time() + 5
            while time.time() < end:
                pump(0.2)
                new = [h for h in app.windows() if h not in before]
                for h in new:
                    if win32gui.GetWindowText(h) == 'Confirmation':
                        # LCL dialog buttons (TBitBtn) have no window text:
                        # Yes is the left one of [Yes] [No]
                        btns = sorted([c for c in app.children(h)
                                       if win32gui.GetClassName(c) == 'Button'],
                                      key=lambda c: win32gui.GetWindowRect(c)[0])
                        win32gui.PostMessage(btns[0], win32con.BM_CLICK, 0, 0)
                        pump(1)
                        return True
            return False

        br = [c for c in app.children(main_hwnd) if win32gui.GetWindowText(c) == 'Browser'][0]
        t0 = time.time()
        check(delete_current(), '지우기(확인 창 Yes)')
        check(wait_for(lambda s: s == 'CHANGED', 3, t0) is not None, '처음 고치면 CHANGED')
        t1 = time.time()
        check(delete_current(), '한 번 더 지우기')
        pump(1.5)
        check(not any(s == 'CHANGED' for t, s in GOT if t >= t1),
              '이미 고친 상태에서 또 고치면 CHANGED 안 보냄')
        app.shot(main_hwnd, os.path.join(out, 'changed.png'))

        # RELOAD after a change: no save question, HasChanged false again
        t0 = time.time()
        before = set(app.windows())
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(고친 뒤) 바로 답')
        pump(3)
        check(set(app.windows()) <= before, 'RELOAD(고친 뒤) 저장 물음 없음')
        t1 = time.time()
        check(delete_current(), 'RELOAD 뒤 다시 지우기')
        check(wait_for(lambda s: s == 'CHANGED', 3, t1) is not None,
              'RELOAD 뒤 다시 고치면 CHANGED 다시 보냄')
        send(main_hwnd, recv, 'RELOAD ' + inp)
        pump(3)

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

        # close: BYE, no save question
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
    print('== 모두 통과' if not FAILS else '== 실패 %d개' % len(FAILS))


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
    print('== 모두 통과' if not FAILS else '== 실패 %d개' % len(FAILS))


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
    print('== 모두 통과' if not FAILS else '== 실패 %d개' % len(FAILS))


if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == 'fail':
        main_fail()
    elif len(sys.argv) > 1 and sys.argv[1] == 'view':
        main_view()
    elif len(sys.argv) > 1 and sys.argv[1] == 'big':
        main_big()
    else:
        main()
