"""메뉴로 여는 대화창 · 보고서 창을 차례로 띄워 캡처한다(원본 · 이식판 공통).

사용: python tools/smoke_dialogs.py <exe> <net 파일> <출력 폴더> <작업 폴더>
"""
import os
import sys
import time

import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402

ITEMS = [
    ('File', 'Page Setup...'),
    ('File', 'Preferences...'),
    ('View', 'Dimensions...'),
    ('View', 'Query...'),
    ('View', 'Options...'),
    ('View', 'Legends', 'Modify', 'Node...'),
    ('Project', 'Summary...'),
    ('Project', 'Defaults...'),
    ('Project', 'Calibration Data...'),
    ('Report', 'Energy'),
    ('Report', 'Reaction'),
    ('Report', 'Calibration...'),
    ('Report', 'Full...'),
    ('Help', 'About...'),
    ('File', 'Print Preview'),
]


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
        for path in ITEMS:
            name = '_'.join(p.replace('.', '').replace(' ', '') for p in path)
            try:
                app.menu(*path)
            except Exception as e:  # menu item missing / disabled
                print(name, 'menu error', e)
                continue
            time.sleep(2)
            new = [h for h in app.windows() if h not in base and
                   win32gui.GetWindowRect(h)[2] > win32gui.GetWindowRect(h)[0]]
            if new:
                for k, h in enumerate(new):
                    t = win32gui.GetWindowText(h)
                    print(name, '->', repr(t))
                    app.shot(h, os.path.join(out, '%s_%d.png' % (name, k)))
                for h in new:
                    win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
                time.sleep(1)
                # a "save changes?" style follow-up box
                for h in app.windows():
                    if h not in base and win32gui.IsWindowVisible(h):
                        print('   extra window', repr(win32gui.GetWindowText(h)))
                        win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
                time.sleep(0.5)
            else:
                print(name, '-> (MDI/none)')
                app.shot(app.main, os.path.join(out, '%s_main.png' % name))
    finally:
        app.close()


if __name__ == '__main__':
    main()
