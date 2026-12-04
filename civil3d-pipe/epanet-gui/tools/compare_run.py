"""원본 · 이식판으로 같은 .net 을 해석해 임시 INP · 보고서 · 결과 파일을 견준다.

사용: python tools/compare_run.py <net 파일> <작업 폴더>
"""
import filecmp
import glob
import os
import shutil
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from guitest import App  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
PORT = os.path.normpath(os.path.join(HERE, '..', 'bin', 'Epanet2w_DH.exe'))


def _find_orig():
    """원본 Epanet2w.exe — 환경 변수 DH_EPANET_ORIG, 없으면 이 파일에서 위로
    올라가며 «참고자료\\epanet2.2» 를 찾는다(회사 · 집 PC 어디서나)."""
    env = os.environ.get('DH_EPANET_ORIG')
    if env:
        return env
    d = HERE
    for _ in range(6):
        d = os.path.dirname(d)
        p = os.path.join(d, '참고자료', 'epanet2.2', 'Epanet2w.exe')
        if os.path.exists(p):
            return p
    return os.path.normpath(os.path.join(HERE, '..', '..', '..', '참고자료',
                                         'epanet2.2', 'Epanet2w.exe'))


ORIG = _find_orig()


def run(exe, net, work, tag):
    tmp = os.path.join(work, 'temp_' + tag)
    shutil.rmtree(tmp, ignore_errors=True)
    app = App(exe, [net], appdata=os.path.join(work, 'appdata_' + tag),
              tempdir=tmp)
    try:
        app.wait_main()
        time.sleep(2)
        app.menu('Project', 'Run Analysis')
        dlg = app.find('Run Status', 30)
        time.sleep(1)
        if dlg:
            app.click(dlg, 'OK')
            time.sleep(1)
        out = os.path.join(work, 'files_' + tag)
        shutil.rmtree(out, ignore_errors=True)
        os.makedirs(out)
        for f in sorted(glob.glob(os.path.join(tmp, '*'))):
            shutil.copy(f, out)
        return sorted(glob.glob(os.path.join(out, '*')))
    finally:
        app.close()


def kind(path):
    data = open(path, 'rb').read(64)
    if b'[TITLE]' in data:
        return 'inp'
    if b'Page 1' in data or b'E P A N E T' in data:
        return 'rpt'
    return 'out'


def main():
    net, work = sys.argv[1], sys.argv[2]
    res = {}
    for tag, exe in (('orig', ORIG), ('port', PORT)):
        files = run(exe, net, work, tag)
        res[tag] = {kind(f): f for f in files if os.path.getsize(f) > 0}
        print(tag, {k: os.path.getsize(v) for k, v in res[tag].items()})
    for k in ('inp', 'rpt', 'out'):
        a, b = res['orig'].get(k), res['port'].get(k)
        if not a or not b:
            print(k, 'missing', a, b)
            continue
        if k == 'rpt':
            la = open(a, 'rb').read().splitlines()
            lb = open(b, 'rb').read().splitlines()
            diff = [(x, y) for x, y in zip(la, lb) if x != y]
            print(k, 'lines', len(la), len(lb), 'differing lines:', len(diff))
            for x, y in diff[:6]:
                print('   orig:', x[:90])
                print('   port:', y[:90])
        elif k == 'out':
            da, db = bytearray(open(a, 'rb').read()), bytearray(open(b, 'rb').read())
            # prolog bytes 300..819 hold the input/report file names
            # (temporary files, so they always differ)
            for d in (da, db):
                d[300:820] = bytes(520)
            print(k, 'identical (apart from the temp file names in the prolog)'
                  if da == db else 'DIFFERENT')
        else:
            print(k, 'identical' if filecmp.cmp(a, b, shallow=False)
                  else 'DIFFERENT')


if __name__ == '__main__':
    main()
