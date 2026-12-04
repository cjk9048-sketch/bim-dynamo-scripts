"""그래프 화면 나란히 캡처: 시계열 · 프로파일 · 빈도 · 시스템 흐름 · 반응 파이 ·
그래프 옵션 창 (원본 · 이식판 공통). MDI 자식(그래프 창)만 PrintWindow 로 뜬다.

사용: python -X utf8 tools/cmp_graphs.py <exe> <net 파일> <출력 폴더> <작업 폴더> [이름 ...]
  이름을 주면 그 그래프만(ts · tslink · profile · freq · flow · reaction · options)
그 뒤 tools/imgdiff.py 로 두 폴더를 견준다.
"""
import os
import sys
import time

import win32api
import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402

# Net1 기준 항목
GRAPHS = [
    # 이름, 종류, 객체(Nodes/Links), 변수, 항목
    ('ts', 'Time Series', 'Nodes', 'Pressure', ['10', '22', '23']),
    ('tslink', 'Time Series', 'Links', 'Flow', ['10', '110']),
    ('profile', 'Profile Plot', 'Nodes', 'Pressure',
     ['9', '10', '11', '12', '13', '23', '32']),
    ('freq', 'Frequency Plot', 'Nodes', 'Pressure', []),
    ('flow', 'System Flow', None, None, []),
]


def pick_param(app, dlg, name):
    # 보이는 콤보 상자에서 name 을 고른다(CB_ERR = -1 은 부호 없이 오므로 걸러냄)
    for c in app.children(dlg):
        if ('ComboBox' in win32gui.GetClassName(c)
                and win32gui.IsWindowVisible(c)):
            idx = win32gui.SendMessage(c, win32con.CB_FINDSTRINGEXACT, -1, name)
            if 0 <= idx < 0x80000000:
                win32gui.SendMessage(c, win32con.CB_SETCURSEL, idx, 0)
                win32gui.SendMessage(
                    win32gui.GetParent(c), win32con.WM_COMMAND,
                    win32api.MAKELONG(win32gui.GetDlgCtrlID(c),
                                      win32con.CBN_SELCHANGE), c)
                return True
    return False


def mdi_children(app):
    cl = None
    for h in app.children(app.main):
        if win32gui.GetClassName(h) == 'MDIClient':
            cl = h
            break
    res = []
    if not cl:
        return res
    h = win32gui.GetWindow(cl, win32con.GW_CHILD)
    while h:
        if win32gui.IsWindowVisible(h):
            res.append(h)
        h = win32gui.GetWindow(h, win32con.GW_HWNDNEXT)
    return res


def find_listbox(app, dlg):
    for c in app.children(dlg):
        if 'ListBox' in win32gui.GetClassName(c):
            return c
    return None


def radio(app, dlg, text):
    r = app.child_by_text(dlg, text)
    if r:
        win32gui.SendMessage(r, win32con.BM_CLICK, 0, 0)
        time.sleep(0.4)
    return r


def make_graph(app, kind, obj, var, items):
    base = set(mdi_children(app))
    app.menu('Report', 'Graph...')
    gd = app.find('Graph Selection', 5)
    if not gd:
        return None
    radio(app, gd, kind)
    if obj:
        radio(app, gd, obj)
    if var:
        pick_param(app, gd, var)
        time.sleep(0.3)
    if items:
        lb = find_listbox(app, gd)
        win32gui.SendMessage(lb, win32con.LB_RESETCONTENT, 0, 0)
        for it in items:
            win32gui.SendMessage(lb, win32con.LB_ADDSTRING, 0, it)
    app.click(gd, 'OK')
    time.sleep(2.5)
    new = [h for h in mdi_children(app) if h not in base]
    return new[0] if new else None


SIZE = (640, 440)


def fit(h):
    # 두 프로그램 모두 같은 바깥 크기로(그래프 창 크기가 화면에 따라 달라지므로)
    win32gui.SetWindowPos(h, 0, 0, 0, SIZE[0], SIZE[1],
                          win32con.SWP_NOZORDER | win32con.SWP_NOACTIVATE)
    time.sleep(1.0)


def main():
    exe, net, out, work = sys.argv[1:5]
    only = set(sys.argv[5:])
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
        for name, kind, obj, var, items in GRAPHS:
            if only and name not in only:
                continue
            h = make_graph(app, kind, obj, var, items)
            if not h:
                print('no window:', name)
                continue
            fit(h)
            app.shot(h, os.path.join(out, name + '.png'))
            if name == 'ts' and (not only or 'options' in only):
                tops = set(app.windows())
                app.menu('Report', 'Options...')
                time.sleep(2)
                for t in app.windows():
                    if t not in tops:
                        app.shot(t, os.path.join(out, 'options.png'))
                        win32gui.PostMessage(t, win32con.WM_CLOSE, 0, 0)
                time.sleep(1)
            win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
            time.sleep(0.8)
        if not only or 'reaction' in only:
            base = set(mdi_children(app))
            app.menu('Report', 'Reaction')
            time.sleep(2.5)
            new = [h for h in mdi_children(app) if h not in base]
            if new:
                fit(new[0])
                app.shot(new[0], os.path.join(out, 'reaction.png'))
                win32gui.PostMessage(new[0], win32con.WM_CLOSE, 0, 0)
    finally:
        app.close()


if __name__ == '__main__':
    main()
