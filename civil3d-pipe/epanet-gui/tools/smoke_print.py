"""File › Print 시험: 원본 · 이식판의 각 창을 «Microsoft Print to PDF» 로 인쇄해
PDF 쪽 수 · 쪽 크기 · 글(뽑을 수 있으면)을 견준다.

사용: python -X utf8 tools/smoke_print.py <작업 폴더> [net 파일]
  - 기본 프린터가 «Microsoft Print to PDF» 일 때만 돈다(기본 프린터는 바꾸지
    않음). 인쇄하면 드라이버가 저장 창을 띄우므로 그 창에 PDF 경로를 넣는다.
  - 창: 지도 · Status Report · Energy · 표(절점) · 시계열 그래프 · 등고선.
"""
import os
import re
import shutil
import sys
import time
import zlib

import win32print

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402
from compare_run import ORIG, PORT  # noqa: E402
from smoke_files import log, LOG, sweep  # noqa: E402
from smoke_copy import run_analysis, open_graph, open_table  # noqa: E402

PDF_PRINTER = 'Microsoft Print to PDF'


def print_to(app, path, timeout=60):
    base = set(app.windows())
    app.menu('File', 'Print')
    app.file_dialog(base, path, timeout=20)
    t0 = time.time()
    while time.time() - t0 < timeout:
        if os.path.exists(path) and os.path.getsize(path) > 0:
            time.sleep(1)
            break
        time.sleep(0.5)
    sweep(app, base, 'print ' + os.path.basename(path))


def session(exe, tag, work, net, out):
    app = App(exe, [net], appdata=os.path.join(work, 'appdata_' + tag),
              tempdir=os.path.join(work, 'temp_' + tag))
    try:
        app.wait_main()
        time.sleep(2)
        run_analysis(app)
        print_to(app, os.path.join(out, 'map.pdf'))
        steps = [
            ('status', lambda: app.menu('Report', 'Status')),
            ('energy', lambda: app.menu('Report', 'Energy')),
            ('table', lambda: open_table(app)),
            ('graph', lambda: open_graph(app, 'Time Series', 'Pressure')),
            ('contour', lambda: open_graph(app, 'Contour Plot', 'Pressure')),
        ]
        for name, opener in steps:
            opener()
            time.sleep(2)
            print_to(app, os.path.join(out, name + '.pdf'))
    finally:
        app.close()


def pdf_info(path):
    """쪽 수 · 쪽 크기(MediaBox) · 쪽마다 그리기 명령 수 · 글 조각(Tj) 수."""
    data = open(path, 'rb').read()
    boxes = re.findall(rb'/MediaBox\s*\[([^\]]*)\]', data)
    pages = len(re.findall(rb'/Type\s*/Page[^s]', data))
    texts = 0
    ops = 0
    for m in re.finditer(rb'stream\r?\n(.*?)\r?\nendstream', data, re.S):
        try:
            s = zlib.decompress(m.group(1))
        except Exception:  # noqa: BLE001
            continue
        texts += len(re.findall(rb'\)\s*Tj|\]\s*TJ', s))
        ops += s.count(b'\n')
    return pages, sorted({b.decode().strip() for b in boxes}), texts, ops


def main():
    work = os.path.abspath(sys.argv[1])
    net = sys.argv[2] if len(sys.argv) > 2 else os.path.join(
        os.path.dirname(ORIG), 'Examples', 'Net1.net')
    dp = win32print.GetDefaultPrinter()
    if dp != PDF_PRINTER:
        print('default printer is %r, not %r — not run (the default printer '
              'is left as it is)' % (dp, PDF_PRINTER))
        return
    shutil.rmtree(work, ignore_errors=True)
    outs = {t: os.path.join(work, 'out_' + t) for t in ('orig', 'port')}
    for tag, exe in (('orig', ORIG), ('port', PORT)):
        os.makedirs(outs[tag])
        src = os.path.join(work, 'src_' + tag)
        os.makedirs(src)
        log(' print session', tag)
        session(exe, tag, work, shutil.copy(net, src), outs[tag])
    log(' compare (pages, MediaBox, text pieces, content lines)')
    for n in sorted(set(os.listdir(outs['orig'])) | set(os.listdir(outs['port']))):
        a, b = os.path.join(outs['orig'], n), os.path.join(outs['port'], n)
        ia = pdf_info(a) if os.path.exists(a) else 'missing'
        ib = pdf_info(b) if os.path.exists(b) else 'missing'
        log('  %-12s orig %s' % (n, ia))
        log('  %-12s port %s' % ('', ib))
    open(os.path.join(work, 'smoke_print.log'), 'w', encoding='utf-8').write(
        '\n'.join(LOG) + '\n')


if __name__ == '__main__':
    main()
