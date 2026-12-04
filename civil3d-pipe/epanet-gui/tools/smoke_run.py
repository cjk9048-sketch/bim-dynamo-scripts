"""원본 · 이식판을 같은 순서로 몰아 화면을 뜬다.

사용: python tools/smoke_run.py <exe> <net 파일> <출력 폴더> <APPDATA 폴더>
순서: 파일 열기 → Project|Run Analysis → Run Status 창 캡처 → OK
      → Report|Status 캡처 → 닫기
"""
import os
import sys
import time

import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402


def main():
    exe, net, out, appdata = sys.argv[1:5]
    os.makedirs(out, exist_ok=True)
    app = App(exe, [net], appdata=appdata, tempdir=appdata + '_temp')
    try:
        app.wait_main()
        time.sleep(2)
        app.menu('Project', 'Run Analysis')
        dlg = app.find('Run Status', 15)
        print('run status window:', bool(dlg))
        if dlg:
            time.sleep(1.5)
            app.shot(dlg, os.path.join(out, 'run_status.png'))
            app.click(dlg, 'OK')
            time.sleep(1)
        app.menu('Report', 'Status')
        time.sleep(2)
        app.shot(app.main, os.path.join(out, 'status_report.png'))
        for h in app.windows():
            print('window:', repr(win32gui.GetWindowText(h)))
    finally:
        app.close()


if __name__ == '__main__':
    main()
