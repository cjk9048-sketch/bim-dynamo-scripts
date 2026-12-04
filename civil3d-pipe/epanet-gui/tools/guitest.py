"""EPANET 화면 프로그램(원본 · Lazarus 판) 시험 도구.

- 프로그램을 APPDATA 를 임시 폴더로 바꿔 띄운다(사용자의 진짜 epanet2.ini 를
  건드리지 않음).
- 메뉴 항목을 이름으로 찾아 WM_COMMAND 로 누른다(원본 VCL · LCL 둘 다 Win32
  메뉴라 같은 방식으로 됨).
- 창을 PrintWindow 로 PNG 로 뜬다.

파이썬에서 불러 쓴다:
    from guitest import App
    app = App(exe, args=[net], appdata=tmp)
    app.wait_main()
    app.menu('Project', 'Run Analysis')
    app.shot(app.main, 'out.png')
    app.close()
"""
import ctypes
import os
import subprocess
import time

import win32api
import win32con
import win32gui
import win32process
import win32ui
from PIL import Image

user32 = ctypes.windll.user32


def _clean(s):
    return s.replace('&', '').split('\t')[0].strip()


class App:
    def __init__(self, exe, args=(), appdata=None, cwd=None, tempdir=None):
        env = dict(os.environ)
        if appdata:
            os.makedirs(appdata, exist_ok=True)
            env['APPDATA'] = appdata
        if tempdir:
            os.makedirs(tempdir, exist_ok=True)
            env['TEMP'] = tempdir
            env['TMP'] = tempdir
        self.proc = subprocess.Popen([exe] + list(args), env=env,
                                     cwd=cwd or os.path.dirname(exe))
        self.pid = self.proc.pid
        self.main = None

    # ---- windows -------------------------------------------------------
    def windows(self, visible=True):
        res = []

        def cb(h, _):
            if visible and not win32gui.IsWindowVisible(h):
                return True
            _, pid = win32process.GetWindowThreadProcessId(h)
            if pid == self.pid:
                res.append(h)
            return True
        win32gui.EnumWindows(cb, None)
        return res

    def find(self, title_part, timeout=10.0):
        t0 = time.time()
        while time.time() - t0 < timeout:
            for h in self.windows():
                if title_part.lower() in win32gui.GetWindowText(h).lower():
                    return h
            time.sleep(0.2)
        return None

    def wait_main(self, title_part='EPANET', timeout=20.0):
        t0 = time.time()
        while time.time() - t0 < timeout:
            for h in self.windows():
                if (title_part in win32gui.GetWindowText(h)
                        and win32gui.GetMenu(h)):
                    self.main = h
                    return h
            time.sleep(0.3)
        raise RuntimeError('main window not found')

    def children(self, hwnd):
        res = []

        def cb(h, _):
            res.append(h)
            return True
        try:
            win32gui.EnumChildWindows(hwnd, cb, None)
        except Exception:
            pass
        return res

    def child_by_text(self, hwnd, text):
        for h in self.children(hwnd):
            if _clean(win32gui.GetWindowText(h)).lower() == text.lower():
                return h
        return None

    def click(self, hwnd, text):
        b = self.child_by_text(hwnd, text)
        if not b:
            raise RuntimeError('button %r not found' % text)
        win32gui.PostMessage(b, win32con.BM_CLICK, 0, 0)

    def new_windows(self, base):
        """보이는 창 가운데 base(이전 목록)에 없던 것."""
        return [h for h in self.windows() if h not in base]

    def wait_new(self, base, cls=None, timeout=10.0):
        """base 에 없던 새 창(cls 가 주어지면 그 클래스)을 기다린다."""
        t0 = time.time()
        while time.time() - t0 < timeout:
            for h in self.new_windows(base):
                if cls is None or win32gui.GetClassName(h) == cls:
                    return h
            time.sleep(0.2)
        return None

    def file_dialog(self, base, path, timeout=10.0):
        """Windows 파일 열기/저장 대화창(#32770)에 경로를 넣고 확인(ID 1)을 누른다.
        원본 VCL · LCL 둘 다 같은 시스템 대화창이라 파일 이름 칸 = Edit 1001."""
        dlg = None
        t0 = time.time()
        while time.time() - t0 < timeout and not dlg:
            for h in self.new_windows(base):
                if win32gui.GetClassName(h) == '#32770':
                    # 새 방식 = Edit 1001, 옛 탐색기 방식(글 미리보기 열기 창)
                    # = ComboBoxEx32 1148 안의 Edit(1148) 또는 Edit 1152
                    edits = [c for c in self.children(h)
                             if win32gui.GetClassName(c) == 'Edit'
                             and win32gui.GetDlgCtrlID(c) in (1001, 1148,
                                                               1152)]
                    if edits:
                        dlg = h
                        break
            time.sleep(0.2)
        if not dlg:
            raise RuntimeError('file dialog not found')
        ed = edits[0]
        # 새 방식(IFileDialog) 대화창은 WM_SETTEXT 로 넣은 이름을 무시하고
        # 기본 이름으로 저장함(실측) → 한 글자씩 WM_CHAR 로 친다. 대화창이
        # 늦게 기본 이름을 채우는 일도 있어 읽어 확인하고 다시 친다.
        buf = ctypes.create_unicode_buffer(1024)
        stable = 0
        t0 = time.time()
        time.sleep(0.5)
        while stable < 3 and time.time() - t0 < timeout:
            user32.SendMessageW(ed, win32con.WM_GETTEXT, 1024, buf)
            if buf.value == path:
                stable += 1
            else:
                stable = 0
                win32gui.SendMessage(ed, win32con.WM_SETTEXT, 0, '')
                for ch in path:
                    win32gui.SendMessage(ed, win32con.WM_CHAR, ord(ch), 0)
            time.sleep(0.3)
        if buf.value != path:
            raise RuntimeError('could not set file name %r' % buf.value)
        ok = win32gui.GetDlgItem(dlg, 1)
        win32gui.PostMessage(ok, win32con.BM_CLICK, 0, 0)
        t0 = time.time()
        while time.time() - t0 < timeout and win32gui.IsWindow(dlg):
            time.sleep(0.2)
        return dlg

    def button_by_text(self, hwnd, text):
        """단추류 자식 가운데 글자가 text 인 것(라디오 · 체크 상자 포함).
        VCL 은 TButton/TRadioButton/TGroupButton/TCheckBox, LCL 은 Button."""
        for h in self.children(hwnd):
            cls = win32gui.GetClassName(h).lower()
            if (('button' in cls or 'checkbox' in cls)
                    and _clean(win32gui.GetWindowText(h)).lower() == text.lower()):
                return h
        return None

    # ---- menus ---------------------------------------------------------
    def menu_id(self, *path):
        hm = win32gui.GetMenu(self.main)
        for k, name in enumerate(path):
            n = win32gui.GetMenuItemCount(hm)
            found = None
            for i in range(n):
                buf = ctypes.create_unicode_buffer(256)
                user32.GetMenuStringW(hm, i, buf, 256, win32con.MF_BYPOSITION)
                if _clean(buf.value).lower() == name.lower():
                    found = i
                    break
            if found is None:
                raise RuntimeError('menu %r not found' % (path,))
            if k == len(path) - 1:
                return win32gui.GetMenuItemID(hm, found)
            # let the program update item states as when the user opens it
            sub = win32gui.GetSubMenu(hm, found)
            win32gui.SendMessage(self.main, win32con.WM_INITMENUPOPUP, sub, found)
            hm = sub

    def menu(self, *path):
        mid = self.menu_id(*path)
        win32gui.PostMessage(self.main, win32con.WM_COMMAND, mid, 0)

    # ---- pictures ------------------------------------------------------
    def shot(self, hwnd, fname):
        l, t, r, b = win32gui.GetWindowRect(hwnd)
        w, h = r - l, b - t
        hdc = win32gui.GetWindowDC(hwnd)
        src = win32ui.CreateDCFromHandle(hdc)
        mem = src.CreateCompatibleDC()
        bmp = win32ui.CreateBitmap()
        bmp.CreateCompatibleBitmap(src, w, h)
        mem.SelectObject(bmp)
        user32.PrintWindow(hwnd, mem.GetSafeHdc(), 2)
        info = bmp.GetInfo()
        bits = bmp.GetBitmapBits(True)
        img = Image.frombuffer('RGB', (info['bmWidth'], info['bmHeight']),
                               bits, 'raw', 'BGRX', 0, 1)
        img.save(fname)
        win32gui.DeleteObject(bmp.GetHandle())
        mem.DeleteDC()
        src.DeleteDC()
        win32gui.ReleaseDC(hwnd, hdc)
        return fname

    # ---- end -----------------------------------------------------------
    def close(self, wait=5.0):
        try:
            self.proc.terminate()
        except Exception:
            pass
        try:
            self.proc.wait(wait)
        except Exception:
            pass
