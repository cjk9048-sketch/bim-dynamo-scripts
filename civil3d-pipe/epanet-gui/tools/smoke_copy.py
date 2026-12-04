"""Edit › Copy To 시험: 원본 · 이식판의 각 창을 «파일로» Bitmap / Metafile /
Data(Text) 로 받아 견준다.

사용: python -X utf8 tools/smoke_copy.py <작업 폴더> [net 파일] [--clipboard] [--calib]
  - net 을 안 주면 원본 폴더의 Examples\\Net1.net.
  - 창: 지도 · Status Report · Energy · 표(절점) · 시계열 그래프 · 등고선.
  - --calib: (Net1 용) Net1 수요로 만든 Demand 보정 자료를 Project ›
    Calibration Data 에 등록하고 Report › Calibration (선택 창 기본값) 보고서의
    세 쪽(통계 · 상관 그림 · 평균 비교)도 복사. 쪽마다 화면도 작업 폴더에 PNG.
  - 글 = 바이트 비교, BMP/EMF = 크기 · 빈 그림인지 · 픽셀 차이(그래프 꾸밈은
    TAChart 라 원래 다름).
  - --clipboard: 지도와 Status 창에서 «Clipboard × Data(Text)» 도 한 번씩
    (클립보드 글을 읽어 견줌 — 클립보드를 쓰므로 기본은 끔).
"""
import filecmp
import os
import shutil
import sys
import time

import win32clipboard
import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402
from compare_run import ORIG, PORT  # noqa: E402
from smoke_charts import pick_param  # noqa: E402
from smoke_files import log, LOG, sweep, emf_png, pixel_diff  # noqa: E402

FORMATS = (('bmp', 'Bitmap'), ('emf', 'Metafile'), ('txt', 'Data (Text)'))


def run_analysis(app):
    app.menu('Project', 'Run Analysis')
    dlg = app.find('Run Status', 30)
    time.sleep(1)
    if dlg:
        app.click(dlg, 'OK')
        time.sleep(1)


def copy_to(app, path, fmt, dest='File'):
    """Edit › Copy To… 를 눌러 dest · fmt 를 고르고(파일이면) 이름을 준다.
    고를 수 없는(흐린) 형식이면 False."""
    base = set(app.windows())
    app.menu('Edit', 'Copy To...')
    dlg = app.wait_new(base)
    if not dlg:
        raise RuntimeError('Copy To dialog not found')
    time.sleep(0.5)
    r = app.button_by_text(dlg, fmt)
    usable = r and win32gui.IsWindowEnabled(r)
    if usable:
        win32gui.SendMessage(r, win32con.BM_CLICK, 0, 0)
    elif fmt != 'Data (Text)':
        app.click(dlg, 'Cancel')
        time.sleep(0.5)
        return False
    win32gui.SendMessage(app.button_by_text(dlg, dest), win32con.BM_CLICK, 0, 0)
    time.sleep(0.3)
    base2 = set(app.windows())
    win32gui.PostMessage(app.button_by_text(dlg, 'OK'), win32con.BM_CLICK, 0, 0)
    if dest == 'File':
        app.file_dialog(base2, path)
    else:
        time.sleep(1.5)
    sweep(app, base, 'copy %s %s' % (fmt, os.path.basename(path)))
    return True


def clip_text():
    for _ in range(10):
        try:
            win32clipboard.OpenClipboard()
            try:
                return win32clipboard.GetClipboardData(
                    win32clipboard.CF_UNICODETEXT)
            finally:
                win32clipboard.CloseClipboard()
        except Exception:  # noqa: BLE001
            time.sleep(0.3)
    return None


def open_graph(app, kind, param):
    base = set(app.windows())
    app.menu('Report', 'Graph...')
    gd = app.find('Graph Selection', 5)
    if not gd:
        raise RuntimeError('Graph Selection not found')
    r = app.child_by_text(gd, kind)
    if r:
        win32gui.SendMessage(r, win32con.BM_CLICK, 0, 0)
        time.sleep(0.5)
    pick_param(app, gd, param)
    time.sleep(0.5)
    app.click(gd, 'OK')
    time.sleep(3)
    sweep(app, base | {gd}, 'graph ' + kind)


def open_table(app):
    base = set(app.windows())
    app.menu('Report', 'Table...')
    dlg = app.wait_new(base)
    time.sleep(1)
    app.click(dlg, 'OK')
    time.sleep(2)
    sweep(app, base | {dlg}, 'table')


def mdi_child(app, title_part):
    for h in app.children(app.main):
        if title_part.lower() in win32gui.GetWindowText(h).lower():
            return h
    return None


NET1_DEMANDS = {'11': 150, '12': 150, '13': 100, '21': 150, '22': 200,
                '23': 150, '31': 100, '32': 100}
NET1_PAT = (1.0, 1.2, 1.4, 1.6, 1.4, 1.2, 1.0, 0.8, 0.6, 0.4, 0.6, 0.8)


def make_net1_demand_calib(path):
    """Net1 의 절점 수요(기본 수요 × 패턴 1, 2시간 간격)를 바탕으로 조금씩
    흔든 «측정» 수요 자료를 만든다(Demand 보정용)."""
    lines = [';Demand calibration data made from Net1 demands',
             ';Node\tHour\tGPM']
    k = 0
    for node in sorted(NET1_DEMANDS):
        for hour in range(1, 24, 3):
            k += 1
            v = NET1_DEMANDS[node] * NET1_PAT[(hour // 2) % 12]
            v *= 1.0 + ((k * 37) % 21 - 10) / 100.0
            lines.append('%s\t%d\t%.2f' % (node, hour, v))
    open(path, 'w', encoding='ascii', newline='\r\n').write(
        '\n'.join(lines) + '\n')


def register_calib(app, path):
    """Project › Calibration Data… 의 첫 줄(Demand) 입력 칸에 파일 경로를 친다.
    (Browse 는 창 없는 TSpeedButton 이라 누를 수 없음 — 격자 편집기에 WM_CHAR)"""
    base = set(app.windows())
    app.menu('Project', 'Calibration Data...')
    dlg = app.wait_new(base)
    if not dlg:
        raise RuntimeError('Calibration Data dialog not found')
    time.sleep(1)
    eds = [c for c in app.children(dlg)
           if win32gui.GetClassName(c) in ('TInplaceEdit', 'Edit')]
    if not eds:
        raise RuntimeError('grid editor not found: %s' % sorted(
            {win32gui.GetClassName(c) for c in app.children(dlg)}))
    for ch in path:
        win32gui.SendMessage(eds[0], win32con.WM_CHAR, ord(ch), 0)
    time.sleep(0.5)
    app.click(dlg, 'OK')
    time.sleep(1)
    sweep(app, base, 'calibration data')


def open_calib(app):
    """Report › Calibration… → 선택 창 기본값으로 OK."""
    base = set(app.windows())
    app.menu('Report', 'Calibration')
    dlg = app.wait_new(base)
    if not dlg:
        raise RuntimeError('Calibration Report Options not found')
    time.sleep(1)
    app.click(dlg, 'OK')
    time.sleep(3)
    sweep(app, base | {dlg}, 'calibration report')


def calib_tab(app, idx):
    """보정 보고서의 쪽(0 통계 · 1 상관 그림 · 2 평균 비교)으로 바꾼다.
    TCM_SETCURFOCUS 는 TCN_SELCHANGE 알림까지 보내므로 VCL · LCL 다 바뀜."""
    rep = mdi_child(app, 'Calibration Report')
    tabs = [c for c in app.children(rep)
            if win32gui.GetClassName(c) in ('TPageControl', 'SysTabControl32')]
    if not tabs:
        raise RuntimeError('page control not found in %r: %s' % (
            rep and win32gui.GetWindowText(rep),
            sorted({win32gui.GetClassName(c) for c in app.children(rep)})
            if rep else '-'))
    win32gui.SendMessage(tabs[0], 0x1330, idx, 0)   # TCM_SETCURFOCUS
    time.sleep(1.5)


def session(exe, tag, work, net, out, clipboard, calib):
    app = App(exe, [net], appdata=os.path.join(work, 'appdata_' + tag),
              tempdir=os.path.join(work, 'temp_' + tag))
    clip = {}
    try:
        app.wait_main()
        time.sleep(2)
        run_analysis(app)

        def all_formats(name):
            for ext, fmt in FORMATS:
                ok = copy_to(app, os.path.join(out, '%s.%s' % (name, ext)), fmt)
                if not ok:
                    log('   %s %s: format not selectable' % (name, fmt))

        # 지도(시작 때 맨 앞 MDI 창)
        all_formats('map')
        if clipboard:
            copy_to(app, 'map(clipboard)', 'Data (Text)', 'Clipboard')
            clip['map'] = clip_text()
        steps = [
            ('status', lambda: app.menu('Report', 'Status')),
            ('energy', lambda: app.menu('Report', 'Energy')),
            ('table', lambda: open_table(app)),
            ('graph', lambda: open_graph(app, 'Time Series', 'Pressure')),
            ('contour', lambda: open_graph(app, 'Contour Plot', 'Pressure')),
        ]
        if calib:
            cal = os.path.join(work, 'demand_calib.dat')
            make_net1_demand_calib(cal)
            register_calib(app, cal)
            steps += [('calib_stats', lambda: open_calib(app)),
                      ('calib_corr', lambda: calib_tab(app, 1)),
                      ('calib_mean', lambda: calib_tab(app, 2))]
        for name, opener in steps:
            opener()
            time.sleep(2)
            if name.startswith('calib'):
                app.shot(app.main, os.path.join(out, '..', '%s_%s.png' % (
                    tag, name)))
            all_formats(name)
            if clipboard and name == 'status':
                copy_to(app, 'status(clipboard)', 'Data (Text)', 'Clipboard')
                clip['status'] = clip_text()
    finally:
        app.close()
    return clip


def picture_info(path):
    from PIL import Image
    try:
        im = Image.open(path)
        im.load()
        ex = im.convert('L').getextrema()
        return '%dx%d %s' % (im.size[0], im.size[1],
                             'blank' if ex[0] == ex[1] else 'drawn')
    except Exception as e:  # noqa: BLE001
        return 'unreadable (%s)' % e


def compare(oo, po, work):
    names = sorted(set(os.listdir(oo)) | set(os.listdir(po)))
    for n in names:
        a, b = os.path.join(oo, n), os.path.join(po, n)
        if not (os.path.exists(a) and os.path.exists(b)):
            log('  %-12s missing  orig=%s port=%s' % (n, os.path.exists(a),
                                                       os.path.exists(b)))
            continue
        if n.endswith('.txt'):
            if filecmp.cmp(a, b, shallow=False):
                log('  %-12s identical (%d bytes)' % (n, os.path.getsize(a)))
                continue
            la = open(a, 'rb').read().splitlines()
            lb = open(b, 'rb').read().splitlines()
            diff = [(i, x, y) for i, (x, y) in enumerate(zip(la, lb)) if x != y]
            log('  %-12s DIFFERENT lines %d / %d · differing %d' % (
                n, len(la), len(lb), len(diff)))
            for i, x, y in diff[:4]:
                log('     %4d orig: %r' % (i + 1, x[:110]))
                log('     %4d port: %r' % (i + 1, y[:110]))
            continue
        if n.endswith('.emf'):
            pa = os.path.join(work, 'orig_' + n + '.png')
            pb = os.path.join(work, 'port_' + n + '.png')
            emf_png(a, pa)
            emf_png(b, pb)
        else:
            pa, pb = a, b
        log('  %-12s bytes %d / %d · orig %s · port %s · %s' % (
            n, os.path.getsize(a), os.path.getsize(b), picture_info(pa),
            picture_info(pb), pixel_diff(pa, pb)))


def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    clipboard = '--clipboard' in argv
    calib = '--calib' in argv
    argv = [a for a in argv if a not in ('--clipboard', '--calib')]
    work = os.path.abspath(argv[0])
    net = argv[1] if len(argv) > 1 else os.path.join(
        os.path.dirname(ORIG), 'Examples', 'Net1.net')
    shutil.rmtree(work, ignore_errors=True)
    outs = {t: os.path.join(work, 'out_' + t) for t in ('orig', 'port')}
    clips = {}
    for tag, exe in (('orig', ORIG), ('port', PORT)):
        os.makedirs(outs[tag])
        src = os.path.join(work, 'src_' + tag)
        os.makedirs(src)
        n = shutil.copy(net, src)
        for extra in ('Net2-FL.dat',):  # 같은 폴더의 보정 자료가 있으면 함께
            p = os.path.join(os.path.dirname(net), extra)
            if os.path.exists(p):
                shutil.copy(p, src)
        log(' copy session', tag)
        clips[tag] = session(exe, tag, work, n, outs[tag], clipboard, calib)
    log(' compare')
    compare(outs['orig'], outs['port'], work)
    if clipboard:
        for k in clips['orig']:
            a, b = clips['orig'].get(k), clips['port'].get(k)
            log('  clipboard %-8s %s (%s / %s chars)' % (
                k, 'identical' if a == b else 'DIFFERENT',
                len(a or ''), len(b or '')))
    open(os.path.join(work, 'smoke_copy.log'), 'w', encoding='utf-8').write(
        '\n'.join(LOG) + '\n')


if __name__ == '__main__':
    main()
