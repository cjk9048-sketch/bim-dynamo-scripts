"""파일 쓰기 · 읽기 시험: 원본 · 이식판에 같은 일을 시켜 나온 파일을 견준다.

사용: python -X utf8 tools/smoke_files.py <작업 폴더> [net 파일 ...]
  - net 파일을 안 주면 원본 폴더의 Examples\\Net1.net · Net2.net · Net3.net
    과 한글 ID 망(도구가 만듦)을 씀.
  - 작업 폴더 아래 «한글 폴더» 를 만들어 그 안에서 저장 · 읽기를 함.
  - 원본 실행 파일 = 환경 변수 DH_EPANET_ORIG, 없으면 compare_run.py 처럼 찾음.

하는 일(원본 · 이식판 각각):
  1. 망 열기 → File › Save As(.net) · Export › Network(.inp) ·
     Export › Map(.map · .emf · .dxf 접점 3가지) · Export › Scenario(.scn, 모두 체크)
  2. 엇갈려 열기: 상대가 저장한 .net 을 열어 Export › Network
     → 내가 낸 .inp 와 같은지
  3. Import › Network(상대 .inp) → Save As(.net)
  4. Import › Map(상대 .map) → Export › Map(.map)
  5. Import › Scenario(바꾼 .scn) → Export › Network(.inp)
  그 뒤 원본 · 이식판이 낸 같은 이름 파일을 바이트로 견주고(EMF 는 그려서 견줌),
  도중에 뜬 메시지 창은 글과 함께 적는다.
"""
import filecmp
import os
import re
import shutil
import sys
import time

import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402
from compare_run import ORIG, PORT  # noqa: E402

KOR_INP = """[TITLE]
한글 ID 시험망

[JUNCTIONS]
;ID              	Elev        	Demand      	Pattern
 절점1           	100         	10          	                	;
 절점2           	95          	20          	                	;
 Node3           	90          	15          	패턴1           	;

[RESERVOIRS]
;ID              	Head        	Pattern
 수원            	150         	                	;

[PIPES]
;ID              	Node1           	Node2           	Length      	Diameter    	Roughness   	MinorLoss   	Status
 관1             	수원            	절점1           	1000        	300         	100         	0           	Open  	;
 관2             	절점1           	절점2           	800         	200         	100         	0           	Open  	;
 관3             	절점2           	Node3           	600         	150         	100         	0           	Open  	;

[PATTERNS]
;ID              	Multipliers
 패턴1           	1.0         	1.2         	0.8

[OPTIONS]
 Units              	LPS
 Headloss           	H-W

[TIMES]
 Duration           	6:00
 Hydraulic Timestep 	1:00

[COORDINATES]
;Node            	X-Coord           	Y-Coord
 절점1           	1000.00           	1000.00
 절점2           	2000.00           	1000.00
 Node3           	2000.00           	2000.00
 수원            	0.00              	1000.00

[VERTICES]
;Link            	X-Coord           	Y-Coord
 관3             	2200.00           	1500.00

[LABELS]
;X-Coord           Y-Coord          Label & Anchor Node
 500.00            1200.00          "한글 표지"

[END]
"""

LOG = []


def log(*a):
    s = ' '.join(str(x) for x in a)
    print(s, flush=True)
    LOG.append(s)


def dialog_text(app, h):
    parts = [win32gui.GetWindowText(h)]
    for c in app.children(h):
        t = win32gui.GetWindowText(c)
        if t and win32gui.GetClassName(c) in ('Static', 'TLabel', 'Edit',
                                              'TMemo', 'Memo'):
            parts.append(t)
    return ' | '.join(p.replace('\r\n', ' ') for p in parts if p)


def sweep(app, base, what):
    """일 뒤에 남은 새 창(메시지 창 등)을 적고 닫는다."""
    log('   ok', what)
    time.sleep(0.8)
    for h in app.new_windows(base):
        # 제목 없는 창(진행 막대 · 풍선 도움말 따위)은 건드리지 않음
        if not win32gui.IsWindowVisible(h) or not win32gui.GetWindowText(h):
            continue
        log('   !! %s: window %r' % (what, dialog_text(app, h)))
        # 메시지 창은 첫 단추(OK/Yes)를 눌러 닫음 — 없으면 WM_CLOSE
        win32gui.PostMessage(h, win32con.WM_CLOSE, 0, 0)
        time.sleep(0.5)


def save_as(app, path):
    base = set(app.windows())
    app.menu('File', 'Save As...')
    app.file_dialog(base, path)
    sweep(app, base, 'save as')


def export_network(app, path):
    base = set(app.windows())
    app.menu('File', 'Export', 'Network...')
    app.file_dialog(base, path)
    sweep(app, base, 'export network')


def export_map(app, path, kind, junc=None):
    base = set(app.windows())
    app.menu('File', 'Export', 'Map...')
    dlg = app.wait_new(base)
    if not dlg:
        raise RuntimeError('Map Export dialog not found')
    time.sleep(0.5)
    radio = {'map': 'Text File (.map)', 'emf': 'Enhanced Metafile (.emf)',
             'dxf': 'Drawing Exchange File (.dxf)'}[kind]
    win32gui.SendMessage(app.button_by_text(dlg, radio), win32con.BM_CLICK, 0, 0)
    time.sleep(0.3)
    if junc:
        win32gui.SendMessage(app.button_by_text(dlg, junc), win32con.BM_CLICK,
                             0, 0)
        time.sleep(0.3)
    base2 = set(app.windows())
    win32gui.PostMessage(app.button_by_text(dlg, 'OK'), win32con.BM_CLICK, 0, 0)
    app.file_dialog(base2, path)
    sweep(app, base, 'export map')


def export_scenario(app, path):
    base = set(app.windows())
    app.menu('File', 'Export', 'Scenario...')
    dlg = app.wait_new(base)
    if not dlg:
        raise RuntimeError('Export Scenario dialog not found')
    time.sleep(0.5)
    for t in ('Nodal Demands', 'Pipe Roughness', 'Initial Quality',
              'Reaction Coefficients', 'Controls', 'Pipe Diameters'):
        win32gui.SendMessage(app.button_by_text(dlg, t), win32con.BM_CLICK, 0, 0)
    time.sleep(0.3)
    base2 = set(app.windows())
    win32gui.PostMessage(app.button_by_text(dlg, 'OK'), win32con.BM_CLICK, 0, 0)
    app.file_dialog(base2, path)
    sweep(app, base, 'export scenario')


def import_(app, what, path):
    base = set(app.windows())
    app.menu('File', 'Import', what)
    app.file_dialog(base, path)
    time.sleep(1.5)
    sweep(app, base, 'import ' + what)


def start(exe, tag, work, arg):
    app = App(exe, [arg] if arg else [],
              appdata=os.path.join(work, 'appdata_' + tag),
              tempdir=os.path.join(work, 'temp_' + tag))
    try:
        app.wait_main()
    except Exception:
        for h in app.windows():
            log('   !! start: window %r' % dialog_text(app, h))
        app.close()
        raise
    time.sleep(2)
    return app


def phase1(exe, tag, work, net, out):
    # 원본 망을 작업 폴더로 복사해 연다(기본 저장 위치도 작업 폴더 안이 되게)
    src = os.path.join(work, 'src_' + tag)
    os.makedirs(src, exist_ok=True)
    net = shutil.copy(net, src)
    app = start(exe, tag, work, net)
    try:
        save_as(app, os.path.join(out, 'save.net'))
        export_network(app, os.path.join(out, 'export.inp'))
        export_map(app, os.path.join(out, 'map.map'), 'map')
        export_map(app, os.path.join(out, 'map.emf'), 'emf')
        for k, j in enumerate(('Open circles', 'Filled circles',
                               'Filled squares')):
            export_map(app, os.path.join(out, 'map_%d.dxf' % k), 'dxf', j)
        export_scenario(app, os.path.join(out, 'all.scn'))
    finally:
        app.close()


def phase2(exe, tag, work, other, out, scn):
    # 상대가 저장한 .net 열기 → INP
    app = start(exe, tag, work, os.path.join(other, 'save.net'))
    try:
        export_network(app, os.path.join(out, 'cross_net.inp'))
    finally:
        app.close()
    # Import Network(상대 INP) → .net 저장
    app = start(exe, tag, work, None)
    try:
        import_(app, 'Network...', os.path.join(other, 'export.inp'))
        save_as(app, os.path.join(out, 'imported.net'))
        export_network(app, os.path.join(out, 'imported.inp'))
        # Import Map(상대 .map) → 다시 .map
        import_(app, 'Map...', os.path.join(other, 'map.map'))
        export_map(app, os.path.join(out, 'reimport.map'), 'map')
        # Import Scenario(바꾼 .scn) → INP
        import_(app, 'Scenario...', scn)
        export_network(app, os.path.join(out, 'scenario.inp'))
    finally:
        app.close()


def make_scn(src, dst):
    """내보낸 .scn 의 수치를 바꿔(지름 ×2 · 거칠기 -10 · 수요 ×1.5) 새 시나리오를 만든다."""
    lines = open(src, 'rb').read().decode('cp949').splitlines()
    sec = ''
    res = []
    for ln in lines:
        s = ln.strip()
        if s.startswith('['):
            sec = s.upper()
        elif s and not s.startswith(';'):
            f = ln.split()
            try:
                if sec == '[DIAMETERS]':
                    f[1] = '%g' % (float(f[1]) * 2)
                elif sec == '[ROUGHNESS]':
                    f[1] = '%g' % (float(f[1]) - 10)
                elif sec == '[DEMANDS]':
                    f[1] = '%g' % (float(f[1]) * 1.5)
                ln = '  '.join(f)
            except (ValueError, IndexError):
                pass
        res.append(ln)
    open(dst, 'wb').write(('\r\n'.join(res) + '\r\n').encode('cp949'))


def emf_png(path, png):
    """EMF 를 Windows GDI(PlayEnhMetaFile)로 그려 PNG 로(PIL 은 일부 EMF 를
    못 읽음). 크기 = 머리의 rclBounds."""
    import ctypes
    from ctypes import wintypes
    from PIL import Image
    gdi, u32 = ctypes.windll.gdi32, ctypes.windll.user32
    gdi.GetEnhMetaFileW.restype = wintypes.HANDLE
    gdi.CreateCompatibleDC.restype = wintypes.HDC
    gdi.CreateCompatibleBitmap.restype = wintypes.HBITMAP
    gdi.SelectObject.restype = wintypes.HANDLE
    u32.GetDC.restype = wintypes.HDC
    h = gdi.GetEnhMetaFileW(path)
    if not h:
        return 'render error (not an EMF)'
    try:
        hdr = (ctypes.c_long * 22)()
        gdi.GetEnhMetaFileHeader(wintypes.HANDLE(h), ctypes.sizeof(hdr), hdr)
        # 그림 틀(rclFrame, 0.01 mm) → 기록한 장치의 픽셀
        fl, ft, fr, fb = hdr[6], hdr[7], hdr[8], hdr[9]
        szl, szm = (hdr[18], hdr[19]), (hdr[20], hdr[21])
        w = round((fr - fl) * szl[0] / (szm[0] * 100.0)) + 1
        ht = round((fb - ft) * szl[1] / (szm[1] * 100.0)) + 1
        if not (0 < w <= 10000 and 0 < ht <= 10000):
            return 'render error (frame %r)' % ((fl, ft, fr, fb),)
        sdc = u32.GetDC(0)
        mdc = gdi.CreateCompatibleDC(wintypes.HDC(sdc))
        bmp = gdi.CreateCompatibleBitmap(wintypes.HDC(sdc), w, ht)
        old = gdi.SelectObject(wintypes.HDC(mdc), wintypes.HANDLE(bmp))
        u32.FillRect(wintypes.HDC(mdc), ctypes.byref(wintypes.RECT(0, 0, w, ht)),
                     wintypes.HANDLE(gdi.GetStockObject(0)))  # WHITE_BRUSH
        rc = wintypes.RECT(0, 0, w, ht)
        gdi.PlayEnhMetaFile(wintypes.HDC(mdc), wintypes.HANDLE(h),
                            ctypes.byref(rc))
        buf = (ctypes.c_ubyte * (w * ht * 4))()

        class BIH(ctypes.Structure):
            _fields_ = [('biSize', ctypes.c_uint32), ('biWidth', ctypes.c_int32),
                        ('biHeight', ctypes.c_int32), ('biPlanes', ctypes.c_uint16),
                        ('biBitCount', ctypes.c_uint16),
                        ('biCompression', ctypes.c_uint32),
                        ('rest', ctypes.c_uint32 * 5), ('pal', ctypes.c_uint32 * 4)]
        bi = BIH(40, w, -ht, 1, 32, 0)
        gdi.SelectObject(wintypes.HDC(mdc), wintypes.HANDLE(old))
        gdi.GetDIBits(wintypes.HDC(mdc), wintypes.HBITMAP(bmp), 0, ht, buf,
                      ctypes.byref(bi), 0)
        Image.frombuffer('RGB', (w, ht), bytes(buf), 'raw', 'BGRX', 0, 1).save(png)
        gdi.DeleteObject(wintypes.HANDLE(bmp))
        gdi.DeleteDC(wintypes.HDC(mdc))
        u32.ReleaseDC(0, wintypes.HDC(sdc))
        return (w, ht)
    finally:
        gdi.DeleteEnhMetaFile(wintypes.HANDLE(h))


def pixel_diff(pa, pb):
    """그린 두 그림의 다른 픽셀 수(크기가 다르면 그렇다고)."""
    from PIL import Image, ImageChops
    try:
        a, b = Image.open(pa).convert('RGB'), Image.open(pb).convert('RGB')
    except Exception as e:  # noqa: BLE001
        return 'no picture (%s)' % e
    if a.size != b.size:
        return 'picture sizes differ'
    d = ImageChops.difference(a, b).convert('L').point(lambda v: 255 if v else 0)
    n = sum(1 for v in d.getdata() if v)
    return 'same pixels' if n == 0 else '%d pixels differ in %s' % (
        n, d.getbbox())


def compare(oo, po, work):
    names = sorted(set(os.listdir(oo)) | set(os.listdir(po)))
    same = True
    for n in names:
        a, b = os.path.join(oo, n), os.path.join(po, n)
        if not (os.path.exists(a) and os.path.exists(b)):
            log('  %-16s missing  orig=%s port=%s' % (n, os.path.exists(a),
                                                       os.path.exists(b)))
            same = False
            continue
        if n.endswith('.emf'):
            pa = os.path.join(work, 'orig_' + n + '.png')
            pb = os.path.join(work, 'port_' + n + '.png')
            sa, sb = emf_png(a, pa), emf_png(b, pb)
            log('  %-16s size orig %d port %d · picture %s / %s · %s' % (
                n, os.path.getsize(a), os.path.getsize(b), sa, sb,
                pixel_diff(pa, pb)))
            continue
        if filecmp.cmp(a, b, shallow=False):
            log('  %-16s identical (%d bytes)' % (n, os.path.getsize(a)))
            continue
        same = False
        la = open(a, 'rb').read().splitlines()
        lb = open(b, 'rb').read().splitlines()
        diff = [(i, x, y) for i, (x, y) in enumerate(zip(la, lb)) if x != y]
        log('  %-16s DIFFERENT  lines %d / %d · differing %d' % (
            n, len(la), len(lb), len(diff)))
        for i, x, y in diff[:5]:
            log('     %4d orig: %r' % (i + 1, x[:100]))
            log('     %4d port: %r' % (i + 1, y[:100]))
    return same


def run_net(net, work):
    name = os.path.splitext(os.path.basename(net))[0]
    w = os.path.join(work, name)
    shutil.rmtree(w, ignore_errors=True)
    outs = {t: os.path.join(w, 'out_' + t) for t in ('orig', 'port')}
    for o in outs.values():
        os.makedirs(o)
    log('== %s' % net)
    for tag, exe in (('orig', ORIG), ('port', PORT)):
        log(' phase1', tag)
        phase1(exe, tag, w, net, outs[tag])
    # 같은 바꾼 시나리오를 양쪽에 줌(원본이 낸 .scn 에서 만듦)
    scn = os.path.join(w, 'mod.scn')
    if os.path.exists(os.path.join(outs['orig'], 'all.scn')):
        make_scn(os.path.join(outs['orig'], 'all.scn'), scn)
    for tag, exe in (('orig', ORIG), ('port', PORT)):
        other = outs['port' if tag == 'orig' else 'orig']
        log(' phase2', tag)
        phase2(exe, tag, w, other, outs[tag], scn)
    log(' compare')
    return compare(outs['orig'], outs['port'], w)


def main():
    work = os.path.join(os.path.abspath(sys.argv[1]), '한글 폴더')
    os.makedirs(work, exist_ok=True)
    nets = sys.argv[2:]
    if not nets:
        ex = os.path.join(os.path.dirname(ORIG), 'Examples')
        kor = os.path.join(work, '한글망.inp')
        open(kor, 'wb').write(KOR_INP.replace('\n', '\r\n').encode('cp949'))
        nets = [os.path.join(ex, 'Net%d.net' % i) for i in (1, 2, 3)] + [kor]
    ok = True
    for net in nets:
        try:
            ok = run_net(net, work) and ok
        except Exception as e:  # noqa: BLE001
            log('  ERROR', net, e)
            ok = False
    open(os.path.join(work, 'smoke_files.log'), 'w', encoding='utf-8').write(
        '\n'.join(LOG) + '\n')
    log('RESULT', 'all identical' if ok else 'differences found')


if __name__ == '__main__':
    main()
