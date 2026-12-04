"""DH 연동 통로 속도 재기 — 관망 크기별로 «다시 읽기(RELOAD) + 해석(RUN)» 시간.

4단계(바뀐 관만 보내기)를 지을지 정하는 근거: 바뀐 관만 보내면 EPANET 쪽에서
아끼는 시간은 «다시 읽기» 몫뿐이다(해석 · 결과 읽기 · 지도 그리기는 그대로).

사용: python tools/linkbench.py <Epanet2w_DH.exe> <출력 폴더> [관 수 ...]
      (관 수를 안 주면 500 2000 5000 20000)

격자 관망(배수지 1 · 절점 W×H · 관 약 2·W·H)을 만들어 /dhlink 로 띄우고,
관 하나의 관경만 바꾼 INP 로 RELOAD → RUN 을 세 번, RUN 만 세 번 잰다.
APPDATA · TEMP 는 출력 폴더 안으로 돌린다(사용자 설정을 건드리지 않음).
"""
import ctypes
import ctypes.wintypes as wt
import math
import os
import subprocess
import sys
import time

import win32con
import win32gui

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import linktest as lt  # noqa: E402

user32 = ctypes.windll.user32


def grid_inp(path, pipes, changed=False):
    """Writes a W x H grid network with about `pipes` pipes; returns the count."""
    w = max(2, int(round(math.sqrt(pipes / 2.0))))
    h = max(2, int(round(pipes / 2.0 / w)))
    L = ['[TITLE]', 'DH linkbench %d x %d' % (w, h), '', '[JUNCTIONS]']
    for y in range(h):
        for x in range(w):
            L.append('J%d_%d 10 0.002' % (x, y))
    L += ['', '[RESERVOIRS]', 'R1 60', '', '[PIPES]']
    n = 1
    L.append('P%d R1 J0_0 100 %d 110 0 Open' % (n, 350 if changed else 400))
    for y in range(h):
        for x in range(w):
            if x + 1 < w:
                n += 1
                L.append('P%d J%d_%d J%d_%d 100 300 110 0 Open' % (n, x, y, x + 1, y))
            if y + 1 < h:
                n += 1
                L.append('P%d J%d_%d J%d_%d 100 300 110 0 Open' % (n, x, y, x, y + 1))
    L += ['', '[OPTIONS]', ' Units LPS', ' Headloss H-W', '', '[TIMES]',
          ' Duration 0', '', '[COORDINATES]', 'R1 -100 0']
    for y in range(h):
        for x in range(w):
            L.append('J%d_%d %d %d' % (x, y, x * 100, y * 100))
    L += ['', '[END]', '']
    with open(path, 'w', encoding='ascii', newline='\r\n') as f:
        f.write('\n'.join(L))
    return n


def send_wait(target, recv, text, timeout_ms=180000):
    """Sends and waits until EPANET's window procedure takes the message
    (that is, until its main thread is free again)."""
    b = text.encode('utf-8')
    buf = ctypes.create_string_buffer(b)
    cds = lt.COPYDATASTRUCT(lt.DH, len(b), ctypes.cast(buf, ctypes.c_void_p))
    res = ctypes.c_size_t(0)
    ok = user32.SendMessageTimeoutW(wt.HWND(target), win32con.WM_COPYDATA,
                                    wt.WPARAM(recv), ctypes.byref(cds),
                                    0, timeout_ms, ctypes.byref(res))
    return bool(ok and res.value)


def wait_run(since, sec=180):
    return lt.wait_for(lambda s: s.startswith('RUN ') or s.startswith('RUNFAIL'),
                       sec, since)


def bench(exe, out, pipes, recv):
    a = os.path.join(out, 'grid_%d_a.inp' % pipes)
    b = os.path.join(out, 'grid_%d_b.inp' % pipes)
    n = grid_inp(a, pipes)
    grid_inp(b, pipes, changed=True)
    env = dict(os.environ)
    for k in ('APPDATA', 'TEMP', 'TMP'):
        env[k] = os.path.join(out, 'env_%d' % pipes)
    os.makedirs(env['APPDATA'], exist_ok=True)
    del lt.GOT[:]
    t0 = time.time()
    proc = subprocess.Popen([exe, a, '/dhlink=%X' % recv], env=env,
                            cwd=os.path.dirname(exe))
    row = {'pipes': n}
    try:
        hello = lt.wait_for(lambda s: s.startswith('HELLO '), 180)
        if not hello:
            row['error'] = 'HELLO 없음'
            return row
        row['open'] = time.time() - t0
        main = int(hello.split()[1], 16)
        lt.pump(1.0)

        both, only, ack = [], [], []
        for k in range(3):                       # RELOAD + RUN
            f = b if k % 2 == 0 else a
            t1 = time.time()
            send_wait(main, recv, 'RELOAD ' + f)
            send_wait(main, recv, 'RUN')         # taken once RELOAD is over
            ack.append(time.time() - t1)
            got = wait_run(t1)
            both.append(time.time() - t1)
            if not got or got.startswith('RUNFAIL'):
                row['error'] = got or 'RUN 알림 없음'
                return row
            lt.pump(0.5)
        for k in range(3):                       # RUN only
            t1 = time.time()
            send_wait(main, recv, 'RUN')
            got = wait_run(t1)
            only.append(time.time() - t1)
            if not got or got.startswith('RUNFAIL'):
                row['error'] = got or 'RUN 알림 없음'
                return row
            lt.pump(0.5)
        row['both'] = min(both)
        row['run'] = min(only)
        row['reload'] = min(ack)
        win32gui.PostMessage(main, win32con.WM_CLOSE, 0, 0)
        try:
            proc.wait(15)
        except subprocess.TimeoutExpired:
            pass
    finally:
        if proc.poll() is None:
            proc.kill()
    return row


def main():
    exe, out = sys.argv[1:3]
    sizes = [int(v) for v in sys.argv[3:]] or [500, 2000, 5000, 20000]
    os.makedirs(out, exist_ok=True)
    recv = lt.make_receiver()
    rows = [bench(exe, out, n, recv) for n in sizes]
    print()
    print('%8s %10s %16s %12s %14s' % ('관 수', '열기(s)', '다시읽기+해석(s)',
                                       '해석만(s)', '다시읽기(s)'))
    for r in rows:
        if 'error' in r:
            print('%8d  실패: %s' % (r['pipes'], r['error']))
        else:
            print('%8d %10.2f %16.2f %12.2f %14.2f' %
                  (r['pipes'], r['open'], r['both'], r['run'], r['reload']))


if __name__ == '__main__':
    main()
