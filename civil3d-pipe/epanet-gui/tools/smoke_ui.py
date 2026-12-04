"""원본 · 이식판 공통 화면 시험 2: 속성 편집기 · 표 · 그래프 · 찾기.

사용: python tools/smoke_ui.py <exe> <net 파일> <출력 폴더> <APPDATA 폴더>
"""
import os
import sys
import time

import win32api
import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402


def find_child(app, top, title):
    for c in app.children(top):
        if win32gui.GetWindowText(c) == title:
            return c
    return None


def dblclick(h, x, y):
    lp = win32api.MAKELONG(x, y)
    win32gui.PostMessage(h, win32con.WM_LBUTTONDOWN, win32con.MK_LBUTTON, lp)
    win32gui.PostMessage(h, win32con.WM_LBUTTONUP, 0, lp)
    win32gui.PostMessage(h, win32con.WM_LBUTTONDBLCLK, win32con.MK_LBUTTON, lp)
    win32gui.PostMessage(h, win32con.WM_LBUTTONUP, 0, lp)


def main():
    exe, net, out, appdata = sys.argv[1:5]
    os.makedirs(out, exist_ok=True)
    app = App(exe, [net], appdata=appdata, tempdir=appdata + '_temp')
    try:
        app.wait_main()
        time.sleep(2)
        # run first so that tables/graphs have results
        app.menu('Project', 'Run Analysis')
        dlg = app.find('Run Status', 15)
        if dlg:
            time.sleep(1)
            app.click(dlg, 'OK')
            time.sleep(1)

        # Browser: list of items (largest child window of the data page)
        br = find_child(app, app.main, 'Browser')
        kids = [(win32gui.GetClassName(c), c, win32gui.GetWindowRect(c))
                for c in app.children(br)]
        for k in kids:
            print('browser child', k[0], repr(win32gui.GetWindowText(k[1])), k[2])
        # item list: tallest child whose class is a grid
        # the item list is about 132 px high (taller tab pages are skipped)
        grids = [k for k in kids if k[0] in ('TVirtualListBox', 'Window')
                 and 100 < (k[2][3] - k[2][1]) < 180]
        if grids:
            g = grids[0][1]
            dblclick(g, 10, 6)
            time.sleep(2)
            pe = app.find('Junction', 5) or app.find('Property Editor', 2)
            print('property editor:', pe and win32gui.GetWindowText(pe))
            if pe:
                app.shot(pe, os.path.join(out, 'propedit.png'))
                win32gui.PostMessage(pe, win32con.WM_CLOSE, 0, 0)
                time.sleep(0.5)

        # View | Find
        app.menu('View', 'Find...')
        fd = app.find('Map Finder', 5)
        print('find:', fd and win32gui.GetWindowText(fd))
        if fd:
            app.shot(fd, os.path.join(out, 'find.png'))
            win32gui.PostMessage(fd, win32con.WM_CLOSE, 0, 0)
            time.sleep(0.5)

        # Report | Table
        app.menu('Report', 'Table...')
        td = app.find('Table Selection', 5)
        print('table dialog:', td and win32gui.GetWindowText(td))
        if td:
            app.shot(td, os.path.join(out, 'table_dialog.png'))
            app.click(td, 'OK')
            time.sleep(2)
            app.shot(app.main, os.path.join(out, 'table.png'))

        # Report | Graph
        app.menu('Report', 'Graph...')
        gd = app.find('Graph Selection', 5)
        print('graph dialog:', gd and win32gui.GetWindowText(gd))
        if gd:
            # choose "Pressure" in the Parameter combo box
            for c in app.children(gd):
                cn = win32gui.GetClassName(c)
                if 'ComboBox' in cn or cn == 'TComboBox':
                    idx = win32gui.SendMessage(c, win32con.CB_FINDSTRINGEXACT,
                                               -1, 'Pressure')
                    if idx >= 0:
                        win32gui.SendMessage(c, win32con.CB_SETCURSEL, idx, 0)
                        cid = win32gui.GetDlgCtrlID(c)
                        win32gui.SendMessage(
                            win32gui.GetParent(c), win32con.WM_COMMAND,
                            win32api.MAKELONG(cid, win32con.CBN_SELCHANGE), c)
                        print('parameter set:', idx)
            time.sleep(0.5)
            app.shot(gd, os.path.join(out, 'graph_dialog.png'))
            app.click(gd, 'OK')
            time.sleep(2)
            for h in app.windows():
                print('  window:', repr(win32gui.GetWindowText(h)))
            app.shot(app.main, os.path.join(out, 'graph.png'))
    finally:
        app.close()


if __name__ == '__main__':
    main()
