"""실제 휠 입력(mouse_event)으로 도킹 자리 EPANET 의 휠 확대 · 축소 확인.

EPANET 을 /dhlink 로 띄워 화면 오른쪽 아래 맨 위에 놓고(도킹처럼), 다른 창(캐드 흉내)을 앞 창으로 둔 채
커서를 지도 위에 놓고 진짜 휠을 굴린다 — Windows 의 휠 전달(앞 창이 아닌 창)까지 거친다.
사용: python tools/realwheel.py bin/Epanet2w_DH.exe tools/linktest_view.inp <출력 폴더>
마우스 커서가 10초쯤 화면에서 움직인다(끝나면 제자리). JACK 1205 «휠 확대 · 축소까지 다 되면» — linktest 는 지도 창에 WM_MOUSEWHEEL 을 바로 보냄 · 이것은 Windows 의 휠 전달을 거친다.
"""
import os
import re
import subprocess
import sys
import time
import tkinter as tk

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import linktest as L  # noqa: E402
from guitest import App  # noqa: E402
import win32api  # noqa: E402
import win32con  # noqa: E402
import win32gui  # noqa: E402
import win32process  # noqa: E402

exe, inp, out = (os.path.abspath(a) for a in sys.argv[1:4])
os.makedirs(out, exist_ok=True)
recv = L.make_receiver()
env = dict(os.environ)
for k in ('APPDATA', 'TEMP', 'TMP'):
    env[k] = os.path.join(out, 'env')
os.makedirs(env['APPDATA'], exist_ok=True)
proc = subprocess.Popen([exe, inp, '/dhlink=%X' % recv], env=env, cwd=os.path.dirname(exe))
app = App.__new__(App)
app.proc, app.pid, app.main = proc, proc.pid, None
cur0 = win32api.GetCursorPos()
root = None
fails = []


def check(c, what):
    print('[%s] %s' % ('통과' if c else '실패', what))
    if not c:
        fails.append(what)


def pump(sec):
    end = time.time() + sec
    while time.time() < end:
        win32gui.PumpWaitingMessages()
        if root is not None:
            root.update()
        time.sleep(0.02)


try:
    hello = L.wait_for(lambda s: s.startswith('HELLO '), 20)
    check(hello is not None, 'HELLO 받음')
    if not hello:
        raise SystemExit
    main_hwnd = app.main = int(hello.split()[1], 16)
    pump(1.5)
    sw, sh = win32api.GetSystemMetrics(0), win32api.GetSystemMetrics(1)
    w, h = 900, min(1000, sh - 100)
    nx, ny = max(1200, sw - w - 20), max(0, sh - h - 60)
    win32gui.SetWindowPos(main_hwnd, win32con.HWND_TOPMOST, nx, ny, w, h, win32con.SWP_NOACTIVATE)
    pump(1)
    L.send(main_hwnd, recv, 'ARRANGE')
    pump(1.5)
    mw = L.map_window(app)
    zp = next((c for c in app.children(main_hwnd) if re.fullmatch(r'\d+%', win32gui.GetWindowText(c))), None)
    check(mw is not None and zp is not None, '지도 창 · 확대 % 칸 찾음')

    # 캐드 흉내 — 다른 창을 앞 창으로(왼쪽 위)
    root = tk.Tk()
    root.title('CAD 흉내 (앞 창)')
    root.geometry('500x300+40+40')
    pump(0.5)
    fake = int(root.wm_frame(), 16)
    try:
        fg = win32gui.GetForegroundWindow()
        t1 = win32process.GetWindowThreadProcessId(fg)[0]
        t2 = win32api.GetCurrentThreadId()
        win32process.AttachThreadInput(t2, t1, True)
        win32gui.SetForegroundWindow(fake)
        win32process.AttachThreadInput(t2, t1, False)
    except Exception as ex:  # 앞 창으로 못 올려도 EPANET 만 앞이 아니면 됨
        print('  (앞 창 올리기: %s)' % ex)
    pump(0.8)

    def fg_pid():
        return win32process.GetWindowThreadProcessId(win32gui.GetForegroundWindow())[1]

    def zoom():
        return int(win32gui.GetWindowText(zp).rstrip('%') or 0)

    l, t, r, b = win32gui.GetClientRect(mw)
    sx, sy = win32gui.ClientToScreen(mw, (r // 2 + 37, b // 2 - 23))
    under = win32gui.WindowFromPoint((sx, sy))
    check(win32process.GetWindowThreadProcessId(under)[1] == proc.pid, '커서 자리(%d,%d) 밑 창 = EPANET' % (sx, sy))
    epa_fg = fg_pid() == proc.pid
    print('  앞 창: %s (EPANET 이 앞 창 %s)' % (win32gui.GetWindowText(win32gui.GetForegroundWindow()), epa_fg))
    win32api.SetCursorPos((sx, sy))
    pump(0.5)
    z0 = zoom()
    app.shot(main_hwnd, os.path.join(out, 'w0.png'))
    zs, moved = [z0], []

    def notch(d, name):
        win32api.SetCursorPos((sx, sy))          # 놓친 자리 · 사람이 마우스를 건드려도 같은 자리에서
        pump(0.2)
        win32api.mouse_event(win32con.MOUSEEVENTF_WHEEL, 0, 0, d, 0)
        pump(1.2)
        if win32api.GetCursorPos() != (sx, sy):
            moved.append(name)
        zs.append(zoom())
        print('  %s → %d%%  (커서 %s)' % (name, zs[-1], win32api.GetCursorPos()))
        app.shot(main_hwnd, os.path.join(out, name + '.png'))

    notch(120, 'up1')
    notch(120, 'up2')
    notch(-120, 'down1')
    notch(-120, 'down2')
    z1, z2, z3 = zs[1], zs[2], zs[4]
    if moved:
        print('  ⚠ 휠 사이에 커서가 움직임(사람이 마우스를 씀?): %s' % moved)
    check(z1 > z0 and z2 > z1, '실제 휠 위로 두 번 → 확대 %d%% → %d%% → %d%%' % (z0, z1, z2))
    check(z3 == z0, '실제 휠 아래로 두 번 → 처음 배율 %d%%' % z3)
    check(not epa_fg and fg_pid() != proc.pid, 'EPANET 이 앞 창이 아닌 채로(다른 창이 앞 — 도킹 때처럼)')
finally:
    win32api.SetCursorPos(cur0)
    if root is not None:
        root.destroy()
    if proc.poll() is None:
        proc.kill()
print('== 모두 통과' if not fails else '== 실패 %d개' % len(fails))
