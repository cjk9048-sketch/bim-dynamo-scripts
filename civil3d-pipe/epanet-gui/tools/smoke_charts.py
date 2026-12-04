"""차트 화면 시험: Energy · Reaction · Graph Options · Contour (원본 · 이식판 공통).

사용: python tools/smoke_charts.py <exe> <net 파일> <출력 폴더> <작업 폴더>
"""
import os
import sys
import time

import win32api
import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402


def pick_param(app, dlg, name):
    for c in app.children(dlg):
        cn = win32gui.GetClassName(c)
        if 'ComboBox' in cn:
            idx = win32gui.SendMessage(c, win32con.CB_FINDSTRINGEXACT, -1, name)
            # CB_ERR(-1) comes back unsigned (0xFFFFFFFF) — the original's
            # hidden Time Period combo would otherwise be "found" first
            if idx & 0x80000000:
                idx -= 0x100000000
            if idx >= 0:
                win32gui.SendMessage(c, win32con.CB_SETCURSEL, idx, 0)
                win32gui.SendMessage(
                    win32gui.GetParent(c), win32con.WM_COMMAND,
                    win32api.MAKELONG(win32gui.GetDlgCtrlID(c),
                                      win32con.CBN_SELCHANGE), c)
                return True
    return False


def close_new(app, base):
    for h in app.windows():
        if h not in base:
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
    time.sleep(1)


def main():
    exe, net, out, work = sys.argv[1:5]
    os.makedirs(out, exist_ok=True)
    tag = os.path.basename(out)
    app = App(exe, [net], appdata=os.path.join(work, 'appdata_' + tag),
              tempdir=os.path.join(work, 'temp_' + tag))
    try:
        app.wait_main()
        time.sleep(2)
        app.menu('Project', 'Run Analysis')
        dlg = app.find('Run Status', 30)
        time.sleep(1)
        if dlg:
            app.click(dlg, 'OK')
            time.sleep(1)
        base = set(app.windows())

        app.menu('Report', 'Energy')
        time.sleep(2)
        app.shot(app.main, os.path.join(out, 'energy.png'))
        close_new(app, base)

        app.menu('Report', 'Reaction')
        time.sleep(2)
        app.shot(app.main, os.path.join(out, 'reaction.png'))
        close_new(app, base)

        # contour plot of pressure
        app.menu('Report', 'Graph...')
        gd = app.find('Graph Selection', 5)
        if gd:
            r = app.child_by_text(gd, 'Contour Plot')
            if r:
                win32gui.SendMessage(r, win32con.BM_CLICK, 0, 0)
                time.sleep(0.5)
            pick_param(app, gd, 'Pressure')
            time.sleep(0.5)
            app.click(gd, 'OK')
            time.sleep(3)
            app.shot(app.main, os.path.join(out, 'contour.png'))

        # time series graph + graph options dialog
        app.menu('Report', 'Graph...')
        gd = app.find('Graph Selection', 5)
        if gd:
            r = app.child_by_text(gd, 'Time Series')
            if r:
                win32gui.SendMessage(r, win32con.BM_CLICK, 0, 0)
                time.sleep(0.5)
            pick_param(app, gd, 'Pressure')
            time.sleep(0.5)
            app.click(gd, 'OK')
            time.sleep(2)
            base2 = set(app.windows())
            app.menu('Report', 'Options...')
            time.sleep(2)
            for h in app.windows():
                if h not in base2:
                    print('options window:', repr(win32gui.GetWindowText(h)))
                    app.shot(h, os.path.join(out, 'graph_options.png'))
                    win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            time.sleep(1)
        for h in app.windows():
            print('window:', repr(win32gui.GetWindowText(h)))
    finally:
        app.close()


if __name__ == '__main__':
    main()
