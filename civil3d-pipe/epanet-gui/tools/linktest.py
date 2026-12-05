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


# JACK 1205 «모양의 주인 = 캐드»: 연동 중 막은 모양 편집이 보이는 안내(상태 표시줄)
SHAPE_NOTE = '모양은 캐드에서 고칩니다'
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


def edit_prop(app, main_hwnd, recv, kind, oid, row, value):
    """속성 창에서 kind('LINK' | 'NODE') oid 의 row 번째 줄을 value 로 고친다(창 메시지만):
    SELECT → Browser [Edit] → 격자 맨 위로(↑ 키) → row 줄 값 칸에 누름 · 놓음(PropEdit 의
    GridMouseUp 이 그 줄 편집을 엶 · 읽기만인 줄이면 안 엶) → 글 칸에 값 → Enter.
    (격자에 보낸 WM_CHAR Enter 는 LCL 이 바로 앞 ↑ 키의 글자로 여겨 버림 — 그래서 누름 · 놓음)
    돌려줌 = 글 칸이 떴는가(읽기만인 줄이면 False) · 속성 창을 못 찾으면 None."""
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
    때만(캐드 모달 창이면 안 가림) — 사용자 바탕화면 상태에 따라 «유지» 기대를 그때그때 맞춤."""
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
        if want and not ok:
            want = False
            name += '(바탕화면: %s → 풂 기대)' % why
        win32gui.SendMessage(app_w, win32con.WM_ACTIVATEAPP, 0, tid)
        pump(0.3)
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
    ③ 펌프 · 밸브 도구로 관 위(절점 아님)를 찍으면 ADDON <PUMP|VALVE> <x> <y> <gap> <관 ID>
       (관을 끊는 일은 캐드) · 도구는 그대로 · 캐드가 다시 보내도(RELOAD) 그대로.
    ④ «모양의 주인 = 캐드»: 절점 끌기 · 꺾인 점 · 새 링크(관 · 밸브) · 빈 곳 새 절점 · 지우기
       (Browser · Del · 영역) · Browser Add · 속성 창 좌표 · ID · 양 끝 절점 · Import Map 은 막힘 —
       관망 그대로(시험마다 앞뒤 EXPORT 로 견줌) · CHANGED 없음 · 모달 창 없음 · 상태 표시줄 안내
       (비우고 시작 · 한 번만). 절점 없는 영역 지우기는 원본대로(확인 창). Import Scenario 는
       좌표 · 꺾인 점만 건너뛰고 값은 넣음(CHANGED · 안내).
    상태 표시줄의 X,Y 칸(지도 위 마우스 자리의 월드 좌표)과 확대 % 칸을 읽어 잰다."""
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
        """지도 클라이언트 점 (x, y) 의 월드 좌표(상태 표시줄) · 소수 자리."""
        win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(x, y))
        m = re.search(r'X,Y:\s*(-?[\d.]+),\s*(-?[\d.]+)', win32gui.GetWindowText(xy_panel))
        if not m:
            return None
        d = len(m.group(1).split('.')[1]) if '.' in m.group(1) else 0
        return float(m.group(1)), float(m.group(2)), d

    def zoom():
        return int(win32gui.GetWindowText(zoom_panel).rstrip('%') or 0)

    def wheel(sx, sy, d):
        win32gui.SendMessage(mw, win32con.WM_MOUSEWHEEL, win32api.MAKELONG(0, d & 0xFFFF),
                             win32api.MAKELONG(sx & 0xFFFF, sy & 0xFFFF))
        pump(0.8)

    def wheel_anchor(where):
        l, t, r, b = win32gui.GetClientRect(mw)
        cx, cy = r // 2 + 37, b // 2 - 23
        sx, sy = win32gui.ClientToScreen(mw, (cx, cy))
        z0, w0 = zoom(), world(cx, cy)
        wheel(sx, sy, 120)
        z1, w1 = zoom(), world(cx, cy)
        wheel(sx, sy, -120)
        z2, w2 = zoom(), world(cx, cy)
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
    # 맨 위로(다른 창에 가리면 LCL 이 마우스 밑 컨트롤을 못 찾아 도구 단추가 안 눌림)
    win32gui.SetWindowPos(main_hwnd, win32con.HWND_TOPMOST, nx, ny, w, h, win32con.SWP_NOACTIVATE)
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
            lp = win32api.MAKELONG(left + 11, 11)
            win32gui.PostMessage(tb, win32con.WM_MOUSEMOVE, 0, lp)
            win32gui.PostMessage(tb, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(tb, win32con.WM_LBUTTONUP, 0, lp)
            pump(0.6)

        def click(x, y):
            lp = win32api.MAKELONG(x, y)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONDOWN, 1, lp)
            win32gui.PostMessage(mw, win32con.WM_LBUTTONUP, 0, lp)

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
        click(int(round(node_px[0])), int(round(node_px[1])))      # 절점 = 링크 시작 자리(연동 중엔 막힘)
        pump(1)
        check(not any(s.startswith('ADDON ') for t, s in GOT if t >= t0)
              and SHAPE_NOTE in win32gui.GetWindowText(xy_panel),
              '밸브 도구로 절점 찍기 → ADDON 아님 · 링크 시작 안 함(안내: %r)' % win32gui.GetWindowText(xy_panel).strip())
        t0 = time.time()
        esc(mw)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL NONE', '밸브 도구로 절점 찍은 뒤 Esc → SEL NONE')
        t0 = time.time()
        click(mx, my)
        got = wait_for(lambda s: s.startswith('SEL ') or s.startswith('ADDON '), 3, t0)
        pump(0.8)
        check(got == 'SEL LINK ' + target and not any(s == 'CHANGED' for t, s in GOT if t >= t0),
              'Esc 뒤 도구 = Select Object(밸브 안 생김 · CHANGED 없음): %s' % got)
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

        def node_count():
            n_exp[0] += 1
            f = os.path.join(out, 'count_%d.inp' % n_exp[0])
            t0 = time.time()
            send(main_hwnd, recv, 'EXPORT ' + f)
            wait_for(lambda s: s.startswith('EXPORTED '), 10, t0)
            return len(inp_geometry(f)[0]) if os.path.exists(f) else -1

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
            """expect = (x, y, id) → ADDON 기대 · None → 막힘(«모양의 주인 = 캐드»: ADDON 없고
            절점 안 늘고 CHANGED 없고 상태 표시줄 안내)."""
            n0 = node_count()
            t0 = time.time()
            pt = what[1]
            click(int(round(pt[0])), int(round(pt[1])))
            got = wait_for(lambda s: s.startswith('ADDON '), 2.5 if expect else 1.5, t0)
            pump(1)
            note = win32gui.GetWindowText(xy_panel)
            changed = any(s == 'CHANGED' for t, s in GOT if t >= t0)
            n1 = node_count()
            tag = what[0]
            if expect:
                p = got.split() if got else []
                ok = (len(p) == 6 and p[1] == kind and p[4] == '0' and p[5] == expect[2]
                      and abs(float(p[2]) - expect[0]) <= expect[3] and abs(float(p[3]) - expect[1]) <= expect[3])
                check(ok, '%s → %s (기대: ADDON %s %.3f %.3f 0 %s)' % (tag, got, kind, expect[0], expect[1], expect[2]))
                check(n1 == n0, '%s → EPANET 에 절점 안 늘림(%d → %d)' % (tag, n0, n1))
            else:
                check(got is None, '%s → ADDON 안 보냄: %s' % (tag, got))
                check(n1 == n0 and not changed,
                      '%s → 막힘: 새 절점 안 만듦(%d → %d) · CHANGED 없음' % (tag, n0, n1))
                check(note.count(SHAPE_NOTE) == 1, '%s → 상태 표시줄 안내 한 번: %r' % (tag, note.strip()))

        tol = 1.5 / ppw + 10 ** -wa[2]
        tool(169)
        probe(('절점 도구 · 관 가운데', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        probe(('절점 도구 · 도구 그대로 한 번 더', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(캐드가 나눈 뒤 흉내)')
        pump(3)
        probe(('RELOAD 뒤에도 절점 도구', (mx, my)), 'JUNC', (mid[0], mid[1], target, tol), 169)
        probe(('절점 도구 · 빈 자리', empty), 'JUNC', None, 169)
        tool(192)
        probe(('배수지 도구 · 절점 %s 위' % jid, pix(jw)), 'RES', (jw[0], jw[1], jid, 0.002), 192)
        probe(('배수지 도구 · 빈 자리', empty), 'RES', None, 192)
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(배수지 뒤)')
        pump(3)
        tool(215)
        probe(('탱크 도구 · 절점 %s 위' % jid, pix(jw)), 'TANK', (jw[0], jw[1], jid, 0.002), 215)
        probe(('탱크 도구 · 빈 자리', empty), 'TANK', None, 215)

        # ── JACK 1205 (4) «모양의 주인 = 캐드»: 연동 중 모양 편집 막음 ──
        # 막힌 편집마다: 관망 그대로(앞뒤 EXPORT 견줌) · CHANGED 없음 · 모달 창 없음 · 안내
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(모양 막음 시험 앞)')
        pump(3)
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
        base = net_state(main_hwnd, recv, out, 'shape_base')
        check(bool(base.get('[PIPES]')) and bool(base.get('[COORDINATES]')), '기준 관망 EXPORT')
        nblk = [0]
        note_t = [time.time()]

        def fresh_panel():
            """상태 표시줄 X,Y 칸을 안내 없는 새 글로: 앞 안내(4초)가 지난 뒤 지도에 버튼 없는
            MOUSEMOVE(FormMouseMove 가 X,Y 만 씀). WM_SETTEXT 로 비우면 안 됨 — LCL 은 판(TPanel)의
            글을 스스로 기억해 같은 안내를 다시 쓰지 않으므로 창에는 빈 글이 남음."""
            left = 4.3 - (time.time() - note_t[0])
            if left > 0:
                pump(left)
            # 같은 자리로 거듭 온 MOUSEMOVE 는 LCL 이 버리므로 한 점 옆을 거쳐 감
            ex0, ey0 = empty or (12, 12)
            for dx in (1, 0):
                win32gui.SendMessage(mw, win32con.WM_MOUSEMOVE, 0, win32api.MAKELONG(ex0 + dx, ey0))
            pump(0.2)
            return win32gui.GetWindowText(xy_panel)

        def blocked(what, act, note=True, wait=1.0, allow=()):
            """allow = 떠도 되는 창 제목(속성 창 시험의 그 속성 창).
            기준 관망은 매번 새로 잼(앞 시험이 실패해 관망이 바뀌어도 줄줄이 실패하지 않게) ·
            상태 표시줄 X,Y 칸은 안내 없는 새 글로 시작(앞 시험의 안내가 남아 거짓 통과하지 않게)."""
            nblk[0] += 1
            base = net_state(main_hwnd, recv, out, 'blk%da' % nblk[0])
            pre = fresh_panel()
            t0 = time.time()
            before = set(app.windows())
            act()
            pump(wait)
            note_t[0] = time.time()
            txt = win32gui.GetWindowText(xy_panel)
            extra = [h for h in app.windows() if h not in before and win32gui.GetWindowText(h) not in allow]
            names = [win32gui.GetWindowText(h) for h in extra]
            for h in extra:              # (옛 판) 확인 창 · 파일 창 — 시험이 멈추지 않게 닫음
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            if extra:
                pump(1.5)
            changed = any(s == 'CHANGED' for t, s in GOT if t >= t0)
            st = net_state(main_hwnd, recv, out, 'blk%d' % nblk[0])
            check(not extra, '%s → 창 안 뜸(모달 없음)%s' % (what, ' — 뜬 창 %s' % names if names else ''))
            check(st == base, '%s → 관망 그대로%s' % (what, '' if st == base else ' — 바뀐 구역 %s' % state_diff(st, base)))
            check(not changed, '%s → CHANGED 안 보냄' % what)
            if note:
                check(SHAPE_NOTE not in pre and txt.count(SHAPE_NOTE) == 1,
                      '%s → 상태 표시줄 안내 한 번: %r(앞: %r)' % (what, txt.strip(), pre.strip()))
            return txt

        def key(hwnd, vk):
            win32gui.PostMessage(hwnd, win32con.WM_KEYDOWN, vk, 0x00010001)
            win32gui.PostMessage(hwnd, win32con.WM_KEYUP, vk, 0xC0010001)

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
        blocked('절점 %s 끌어 옮기기' % jid, drag_node)

        # 꺾인 점: 관을 고른 뒤 Edit › Select Vertex(흐림) → Insert 키(원본이면 꺾인 점 더함)
        t0 = time.time()
        click(mx, my)
        check(wait_for(lambda s: s.startswith('SEL '), 3, t0) == 'SEL LINK ' + target, '꺾인 점 앞: 관 %s 고름' % target)
        check(menu_grayed(app, 'Edit', 'Select Vertex'), '관을 골라도 Edit › Select Vertex 흐림')

        def vertex_add():
            app.menu('Edit', 'Select Vertex')
            pump(0.6)
            key(mw, win32con.VK_INSERT)
            key(mw, win32con.VK_INSERT)
        blocked('꺾인 점 더하기(Select Vertex → Insert)', vertex_add, note=False)
        app.menu('Edit', 'Select Object')
        pump(0.5)

        # 새 링크: 관 도구(흐림 — 눌러도 도구 안 바뀜) · 밸브 도구로 절점 → 절점
        # 두 누름 사이 = 두 번 누름 시간보다 길게(LCL 은 자리가 달라도 두 번 누름으로 읽어
        # Select 도구면 원본 FormDblClick 이 속성 창을 엶)
        gap = win32gui.GetDoubleClickTime() / 1000.0 + 0.4

        def draw(left):
            def go():
                tool(left)
                click(nx, ny)
                pump(gap)
                click(ox, oy)
            return go
        blocked('관 도구(흐림)로 절점 %s → %s 새 관' % (jid, oid), draw(238), note=False)
        blocked('밸브 도구로 절점 %s → %s 새 밸브(안내 두 번 찍혀도 한 줄)' % (jid, oid), draw(284))
        esc(mw)
        pump(0.5)

        # 지우기: Browser [Delete] · 지도 Del 키 · 영역(Edit › Select All) 뒤 Del
        def del_browser():
            send(main_hwnd, recv, 'SELECT NODE ' + jid)
            pump(0.8)
            browser_button(page, 38, 30)
        blocked('Browser [Delete] — 절점 %s' % jid, del_browser)

        def del_key():
            send(main_hwnd, recv, 'SELECT LINK ' + target)
            pump(0.8)
            key(mw, win32con.VK_DELETE)
        blocked('지도 Del 키 — 관 %s' % target, del_key)

        def del_region():
            app.menu('Edit', 'Select All')
            pump(0.8)
            key(mw, win32con.VK_DELETE)
        blocked('영역 고르기(Edit › Select All) 뒤 Del — 영역 지우기', del_region)
        esc(mw)
        pump(0.5)

        # 절점 없는 영역(빈 곳의 작은 세모)은 원본대로: 영역 지우기 확인 창이 뜸 · 지울 것 없음 ·
        # 안내 없음(Edit › Select Region → 누름 세 번 → Enter = EndFencing → Del)
        ex_, ey_ = empty or (40, 40)
        tri = [(ex_ - 14, ey_ - 12), (ex_ + 14, ey_ - 12), (ex_, ey_ + 14)]
        npx_now = [pix(v) for v in coords.values()]
        check(all(min(((x - q[0]) ** 2 + (y - q[1]) ** 2) ** 0.5 for q in npx_now) > 25 for x, y in tri),
              '빈 영역 세모 안팎에 절점 없음(%d,%d)' % (ex_, ey_))
        base_e = net_state(main_hwnd, recv, out, 'region_empty_a')
        pre = fresh_panel()
        app.menu('Edit', 'Select Region')
        pump(0.5)
        for x, y in tri:
            click(x, y)
            pump(gap)
        key(mw, win32con.VK_RETURN)
        pump(0.5)
        t0 = time.time()
        before = set(app.windows())
        key(mw, win32con.VK_DELETE)
        pump(1.2)
        txt = win32gui.GetWindowText(xy_panel)
        note_t[0] = time.time()
        new = [h for h in app.windows() if h not in before]
        names = [win32gui.GetWindowText(h) for h in new]
        for h in new:                    # 확인 창 — 닫음(아니오와 같음 · 지울 절점도 없음)
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        pump(1.5)
        st = net_state(main_hwnd, recv, out, 'region_empty_b')
        check(bool(new) and SHAPE_NOTE not in pre + txt and st == base_e,
              '절점 없는 영역 → 원본대로 영역 지우기 확인 창(%s) · 안내 없음 · 관망 그대로%s'
              % (names, '' if st == base_e else ' — 바뀐 구역 %s' % state_diff(st, base_e)))
        esc(mw)
        pump(0.5)

        # Browser [Add](목록이 절점일 때 — 원본이면 좌표 없는 새 절점)
        def add_browser():
            send(main_hwnd, recv, 'SELECT NODE ' + jid)
            pump(0.8)
            browser_button(page, 11, 27)
        blocked('Browser [Add] — 새 절점', add_browser)

        # 속성 창: 절점 X 좌표 · 관 Start Node 는 읽기만(글 칸이 안 뜸)
        shown = []
        blocked('속성 창 X 좌표 고치기 — 절점 %s' % jid,
                lambda: shown.append(edit_prop(app, main_hwnd, recv, 'NODE', jid, 1, '%.4f' % (jw[0] + 37.5))),
                note=False, wait=0.5, allow=('Junction ' + jid,))
        check(shown and shown[0] is False, '속성 창 X 좌표 줄 = 읽기만(글 칸 안 뜸): %s' % shown)
        shown = []
        blocked('속성 창 ID 바꾸기 — 절점 %s → %sX' % (jid, jid),
                lambda: shown.append(edit_prop(app, main_hwnd, recv, 'NODE', jid, 0, jid + 'X')),
                note=False, wait=0.5, allow=('Junction ' + jid,))
        check(shown and shown[0] is False, '속성 창 절점 ID 줄 = 읽기만(글 칸 안 뜸): %s' % shown)
        shown = []
        blocked('속성 창 Start Node 바꾸기 — 관 %s → %s' % (target, oid),
                lambda: shown.append(edit_prop(app, main_hwnd, recv, 'LINK', target, 1, oid)),
                note=False, wait=0.5, allow=('Junction ' + jid, 'Pipe ' + target))
        check(shown and shown[0] is False, '속성 창 Start Node 줄 = 읽기만(글 칸 안 뜸): %s' % shown)
        shown = []
        blocked('속성 창 ID 바꾸기 — 관 %s → %sX' % (target, target),
                lambda: shown.append(edit_prop(app, main_hwnd, recv, 'LINK', target, 0, target + 'X')),
                note=False, wait=0.5, allow=('Junction ' + jid, 'Pipe ' + target))
        check(shown and shown[0] is False, '속성 창 관 ID 줄 = 읽기만(글 칸 안 뜸): %s' % shown)

        # File › Import › Map(좌표 · 꺾인 점을 통째로 바꿈) — 흐림 · 눌러도 파일 창 안 뜸
        check(menu_grayed(app, 'File', 'Import', 'Map...'), 'File › Import › Map 흐림')
        blocked('File › Import › Map', lambda: app.menu('File', 'Import', 'Map...'), note=False)

        # File › Import › Scenario: [COORDINATES] · [VERTICES] 는 건너뜀(뒷문) · 값([DIAMETERS])은
        # 들어가고 CHANGED · 상태 표시줄 안내 한 번 — 파일 창은 창 메시지로(이름 칸 WM_SETTEXT · 열기)
        scn = os.path.normpath(os.path.abspath(os.path.join(out, 'shape.scn')))
        with open(scn, 'w', encoding='cp949', newline='') as f:
            f.write('[COORDINATES]\n%s  %.4f  %.4f\n[VERTICES]\n%s  %.4f  %.4f\n[DIAMETERS]\n%s  55\n[END]\n'
                    % (jid, jw[0] + 37.5, jw[1] + 21.25, target, mid[0] + 11.5, mid[1] + 7.25, target))
        base_s = net_state(main_hwnd, recv, out, 'scn_a')
        pre = fresh_panel()
        before = set(app.windows())
        t0 = time.time()
        app.menu('File', 'Import', 'Scenario...')
        dlg = None
        end = time.time() + 5
        while dlg is None and time.time() < end:
            pump(0.3)
            dlg = next((h for h in app.windows() if h not in before
                        and win32gui.GetClassName(h) == '#32770'), None)
        check(dlg is not None, 'File › Import › Scenario 파일 창 뜸')
        if dlg:
            kids = app.children(dlg)
            fe = next((c for c in kids if win32gui.GetClassName(c) == 'Edit'
                       and win32gui.GetClassName(win32gui.GetParent(c)) == 'ComboBox'
                       and win32gui.GetClassName(win32gui.GetParent(win32gui.GetParent(c))) == 'ComboBoxEx32'), None)
            ok = next((c for c in kids if win32gui.GetClassName(c) == 'Button' and win32gui.GetDlgCtrlID(c) == 1), None)
            if fe and ok:
                win32gui.SendMessage(fe, win32con.WM_SETTEXT, 0, scn)
                pump(0.3)
                win32gui.PostMessage(ok, win32con.BM_CLICK, 0, 0)
            end = time.time() + 5
            while time.time() < end and win32gui.IsWindow(dlg) and win32gui.IsWindowVisible(dlg):
                pump(0.3)
            gone = not (win32gui.IsWindow(dlg) and win32gui.IsWindowVisible(dlg))
            pump(0.5)
            txt = win32gui.GetWindowText(xy_panel)
            note_t[0] = time.time()
            new = [h for h in app.windows() if h not in before]
            names = [win32gui.GetWindowText(h) for h in new]
            for h in new:
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            if new:
                pump(1.5)
            got = wait_for(lambda s: s == 'CHANGED', 3, t0)
            st = net_state(main_hwnd, recv, out, 'scn_b')
            row = next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == target), [])
            check(fe is not None and ok is not None and gone and not new,
                  'Import Scenario 파일 열림 · 파일 창 닫힘 · 다른 창 없음 %s' % (names or ''))
            check(st.get('[COORDINATES]') == base_s.get('[COORDINATES]')
                  and st.get('[VERTICES]') == base_s.get('[VERTICES]'),
                  'Import Scenario → 좌표 · 꺾인 점 그대로(절점 %s · 관 %s)' % (jid, target))
            check(len(row) > 4 and float(row[4]) == 55 and state_diff(st, base_s) == ['[PIPES]']
                  and got is not None,
                  'Import Scenario → 값(관 %s 관경 55)은 들어감 · CHANGED: %s %s' % (target, row, got))
            check('시나리오의' not in pre and txt.count('시나리오의 좌표 · 꺾인 점은 안 읽음') == 1,
                  'Import Scenario → 상태 표시줄 안내 한 번: %r(앞: %r)' % (txt.strip(), pre.strip()))

        # 막지 않는 것: 값(관경)은 여전히 고쳐지고 CHANGED
        t0 = time.time()
        shown = edit_prop(app, main_hwnd, recv, 'LINK', target, 6, '77')
        got = wait_for(lambda s: s == 'CHANGED', 3, t0)
        st = net_state(main_hwnd, recv, out, 'shape_value')
        row = next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == target), [])
        check(shown and got is not None and len(row) > 4 and float(row[4]) == 77
              and state_diff(st, base) == ['[PIPES]'],
              '막지 않음: 속성 창 관경(관 %s → 77) 고침 → CHANGED · 관경만 바뀜: %s' % (target, row))
        for h in app.windows():                     # 속성 창 닫기
            if h != main_hwnd and win32gui.GetWindowText(h) in ('Pipe ' + target, 'Junction ' + jid):
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        send(main_hwnd, recv, 'RELOAD ' + inp)
        pump(3)
    finally:
        win32gui.SetWindowPos(main_hwnd, win32con.HWND_NOTOPMOST, 0, 0, 0, 0,
                              win32con.SWP_NOMOVE | win32con.SWP_NOSIZE | win32con.SWP_NOACTIVATE)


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

        # CHANGED: 값 고침 — 속성 창에서 관 <link_id> 의 관경(줄 6)을 고침(창 메시지만).
        # (JACK 1205 «모양의 주인 = 캐드»: 연동 중 지우기는 막혀서 예전의 «Browser Delete +
        #  확인 Yes» 대신 값 고침으로 잼 — 값 고침은 막지 않음)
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

        # RELOAD after a change: no save question, HasChanged false again
        t0 = time.time()
        before = set(app.windows())
        check(send(main_hwnd, recv, 'RELOAD ' + inp), 'RELOAD(고친 뒤) 바로 답')
        pump(3)
        check(set(app.windows()) <= before, 'RELOAD(고친 뒤) 저장 물음 없음')
        t1 = time.time()
        check(edit_prop(app, main_hwnd, recv, 'LINK', link_id, 6, '23') is True, 'RELOAD 뒤 다시 고치기')
        check(wait_for(lambda s: s == 'CHANGED', 3, t1) is not None,
              'RELOAD 뒤 다시 고치면 CHANGED 다시 보냄')
        st = net_state(main_hwnd, recv, out, 'value_after')
        row = next((x.split() for x in st.get('[PIPES]', []) if x.split()[0] == link_id), [])
        check(len(row) > 4 and float(row[4]) == 23 and state_diff(st, base) == ['[PIPES]'],
              '고친 값이 관망에 들어감(관 %s 관경 23 · 다른 구역 그대로): %s' % (link_id, row))
        for h in app.windows():                     # 속성 창 닫기(뒤 시험의 키가 그리로 안 가게)
            if h != main_hwnd and win32gui.GetWindowText(h) == 'Pipe ' + link_id:
                win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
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

        # JACK 1205 (2): 휠 좌표(도킹 자리) · Esc · 관 위 펌프/밸브 → ADDON · 모양 막음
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
