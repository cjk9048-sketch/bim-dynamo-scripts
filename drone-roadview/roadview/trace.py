"""전 과정 기록 (JACK 1209 «다른 사람 PC 에서 매핑이 멈춘다 · 단계마다 무슨 문제인지 보이게 · 사진을 부른 폴더에»).

    사진 폴더\\에어로사이트_로그_<일>_<날짜>_<시각>.txt   (못 쓰면 결과 폴더 → %LOCALAPPDATA%\\DH.Roadview\\logs)

담는 것: PC 사양 · 명령 · 화면에 찍힌 모든 줄 · 엔진 명령과 엔진이 남긴 글 · 1분마다 살아 있는지(엔진 CPU · 메모리 · 디스크 · 기록이 느는지)
        · 멈춘 듯하면 ⚠ 줄 · 오류 전문(traceback) · 끝난 까닭(종료 코드).
비밀번호 · 세션 값은 찍지 않는다 (share.py 가 화면에 안 찍으므로 여기도 안 들어옴 · 명령줄의 _sid · passwd 는 가림).
"""
from __future__ import annotations

import ctypes
import os
import platform
import re
import shutil
import subprocess
import sys
import threading
import time
import traceback

NO_WINDOW = 0x08000000 if os.name == 'nt' else 0
BEAT_SEC = 60            # 살아 있는지 적는 간격
STALL_SEC = 300          # 엔진 CPU 가 안 돌고 기록도 안 늘면 «멈춘 듯»
QUIET_SEC = 600          # 엔진 없이 아무 글도 없으면 알림
_T = {'path': None, 'lock': threading.Lock(), 't0': 0.0, 'last_out': 0.0, 'watch': None, 'out': None, 'stop': False, 'kind': ''}


def path():
    return _T['path']


def _stamp():
    return time.strftime('%Y-%m-%d %H:%M:%S')


def _mask(s):
    return re.sub(r'(?i)(_sid|sid|passwd|password|pass|key|token)=([^&\s"]+)', r'\1=***', str(s))


def write(msg, tag='  '):
    """기록 파일에 한 줄 (열고 쓰고 닫음 — 앱 · 명령 프로그램 두 곳에서 같은 파일에 덧붙여도 안 섞이게)."""
    p = _T['path']
    if not p:
        return
    try:
        with _T['lock']:
            with open(p, 'a', encoding='utf-8', errors='replace') as f:
                for ln in str(msg).splitlines() or ['']:
                    f.write('%s %s %s\n' % (_stamp(), tag, _mask(ln)))
    except OSError:
        pass


def append(p, msg, tag='앱'):
    """다른 프로세스(앱)가 같은 파일에 한 줄."""
    if not p:
        return
    try:
        with open(p, 'a', encoding='utf-8', errors='replace') as f:
            for ln in str(msg).splitlines() or ['']:
                f.write('%s %s %s\n' % (_stamp(), tag, _mask(ln)))
    except OSError:
        pass


class _Tee:
    """화면(stdout · stderr)에 찍는 모든 줄을 기록에도 — «@진행» 같은 막대용 줄은 뺌."""

    def __init__(self, base, tag):
        self.base, self.tag, self.buf = base, tag, ''

    def write(self, s):
        try:
            n = self.base.write(s)
        except Exception:                                    # noqa: BLE001
            n = len(s)
        _T['last_out'] = time.time()
        self.buf += s
        while '\n' in self.buf:
            ln, self.buf = self.buf.split('\n', 1)
            if ln.strip() and not ln.startswith('@'):
                write(ln.rstrip(), self.tag)
        return n

    def flush(self):
        try:
            self.base.flush()
        except Exception:                                    # noqa: BLE001
            pass

    def __getattr__(self, k):
        return getattr(self.base, k)


# ---------------------------------------------------------------- PC 상태 (추가 설치 없이 · ctypes)
class _MS(ctypes.Structure):
    _fields_ = [('dwLength', ctypes.c_ulong), ('dwMemoryLoad', ctypes.c_ulong), ('ullTotalPhys', ctypes.c_ulonglong),
                ('ullAvailPhys', ctypes.c_ulonglong), ('ullTotalPageFile', ctypes.c_ulonglong), ('ullAvailPageFile', ctypes.c_ulonglong),
                ('ullTotalVirtual', ctypes.c_ulonglong), ('ullAvailVirtual', ctypes.c_ulonglong), ('ullAvailExtendedVirtual', ctypes.c_ulonglong)]


class _PMC(ctypes.Structure):
    _fields_ = [('cb', ctypes.c_ulong), ('PageFaultCount', ctypes.c_ulong), ('PeakWorkingSetSize', ctypes.c_size_t),
                ('WorkingSetSize', ctypes.c_size_t), ('QuotaPeakPagedPoolUsage', ctypes.c_size_t), ('QuotaPagedPoolUsage', ctypes.c_size_t),
                ('QuotaPeakNonPagedPoolUsage', ctypes.c_size_t), ('QuotaNonPagedPoolUsage', ctypes.c_size_t),
                ('PagefileUsage', ctypes.c_size_t), ('PeakPagefileUsage', ctypes.c_size_t)]


def mem_gb():
    """(전체, 여유, 가상 여유) GB · 모르면 (0, 0, 0)."""
    try:
        m = _MS(); m.dwLength = ctypes.sizeof(_MS)
        if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m)):
            return m.ullTotalPhys / 2 ** 30, m.ullAvailPhys / 2 ** 30, m.ullAvailPageFile / 2 ** 30
    except Exception:                                        # noqa: BLE001
        pass
    return 0.0, 0.0, 0.0


def disk_free_gb(p):
    try:
        d = p
        while d and not os.path.isdir(d):
            nd = os.path.dirname(d)
            if nd == d:
                break
            d = nd
        return shutil.disk_usage(d).free / 2 ** 30
    except OSError:
        return -1.0


def drive_kind(p):
    """폴더가 놓인 곳 → ('local' | 'usb' | 'net' | 'other', 글). JACK 1209 «NAS · USB 에서 바로 부르면 매핑이 멈춘다고 함»."""
    try:
        p = os.path.abspath(p or '')
        if p.startswith('\\\\'):
            return 'net', '네트워크 폴더 (%s)' % '\\'.join(p.split('\\')[:4])
        root = os.path.splitdrive(p)[0] + '\\'
        k = ctypes.windll.kernel32
        t = k.GetDriveTypeW(ctypes.c_wchar_p(root))
        if t == 4:
            return 'net', '네트워크 드라이브 %s (NAS · 연결 드라이브)' % root[:2]
        if t == 2:
            return 'usb', '이동식 드라이브 %s (USB · 메모리 카드)' % root[:2]
        if t == 5:
            return 'other', 'CD/DVD 드라이브 %s' % root[:2]
        # 고정 디스크로 보이는 USB 외장 하드 · SSD · 가상 드라이브(RaiDrive 등) 가리기: 저장 장치 연결 방식 (BusType 7 = USB · 15 = 파일로 만든 가상 · 14 = 가상)
        k.CreateFileW.restype = ctypes.c_void_p
        h = k.CreateFileW(ctypes.c_wchar_p('\\\\.\\' + root[:2]), 0, 3, None, 3, 0, None)
        if h and h != ctypes.c_void_p(-1).value:
            try:
                q = (ctypes.c_ulong * 3)(0, 0, 0)            # StorageDeviceProperty · PropertyStandardQuery
                buf = ctypes.create_string_buffer(1024)
                n = ctypes.c_ulong(0)
                if k.DeviceIoControl(ctypes.c_void_p(h), 0x2D1400, q, ctypes.sizeof(q), buf, 1024, ctypes.byref(n), None):
                    bus = int.from_bytes(buf.raw[28:32], 'little')
                    if bus == 7:
                        return 'usb', 'USB 외장 드라이브 %s' % root[:2]
                    if bus in (14, 15):
                        return 'net', '가상 드라이브 %s (NAS 연결 프로그램일 수 있음)' % root[:2]
                    return 'local', 'PC 안 디스크 %s' % root[:2]
            finally:
                k.CloseHandle(ctypes.c_void_p(h))
        return ('local', 'PC 안 디스크 %s' % root[:2]) if t == 3 else ('other', '종류 모름 %s (형 %d · 가상 드라이브일 수 있음)' % (root[:2], t))
    except Exception as ex:                                  # noqa: BLE001
        return 'other', '종류 확인 실패 · %s' % ex


def proc_stat(pr):
    """돌고 있는 엔진의 (CPU 초, 메모리 GB) · 모르면 None."""
    try:
        h = int(pr._handle)                                  # noqa: SLF001
        k = ctypes.windll.kernel32
        ft = [ctypes.c_ulonglong() for _ in range(4)]
        if not k.GetProcessTimes(ctypes.c_void_p(h), *[ctypes.byref(x) for x in ft]):
            return None
        cpu = (ft[2].value + ft[3].value) / 1e7
        pm = _PMC(); pm.cb = ctypes.sizeof(_PMC)
        gp = ctypes.windll.psapi.GetProcessMemoryInfo
        gp.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
        mem = pm.WorkingSetSize / 2 ** 30 if gp(ctypes.c_void_p(h), ctypes.byref(pm), pm.cb) else 0.0
        return cpu, mem
    except Exception:                                        # noqa: BLE001
        return None


def _gpu_line():
    try:
        r = subprocess.run(['nvidia-smi', '--query-gpu=name,driver_version,memory.total,memory.used,utilization.gpu', '--format=csv,noheader,nounits'],
                           capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=10, creationflags=NO_WINDOW)
        if r.returncode == 0 and r.stdout.strip():
            return ' / '.join('%s · 드라이버 %s · %s MB 중 %s MB 씀 · 사용률 %s %%' % tuple(x.strip() for x in ln.split(','))
                              for ln in r.stdout.strip().splitlines() if ln.count(',') == 4)
        return 'nvidia-smi 응답 없음 (종료 %s)' % r.returncode
    except FileNotFoundError:
        return 'NVIDIA 그래픽 없음 (nvidia-smi 없음) → 엔진이 CPU 로만 돌아 훨씬 느림'
    except Exception as ex:                                  # noqa: BLE001
        return '그래픽 확인 실패 · %s' % ex


def _cpu_name():
    try:
        import winreg
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r'HARDWARE\DESCRIPTION\System\CentralProcessor\0') as k:
            return ' '.join(str(winreg.QueryValueEx(k, 'ProcessorNameString')[0]).split())
    except Exception:                                        # noqa: BLE001
        return platform.processor() or '?'


def _version():
    try:
        from .app import APP_VERSION
        return APP_VERSION
    except Exception:                                        # noqa: BLE001
        try:
            here = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'app.py')
            return re.search(r"APP_VERSION = '([\d.]+)'", open(here, encoding='utf-8').read()).group(1)
        except Exception:                                    # noqa: BLE001
            return '?'


def _writable(folder):
    try:
        if not folder or not os.path.isdir(folder):
            return False
        t = os.path.join(folder, '.rv_write_%d.tmp' % os.getpid())
        with open(t, 'w') as f:
            f.write('x')
        os.remove(t)
        return True
    except OSError:
        return False


# ---------------------------------------------------------------- 시작 · 지켜보기
def start(kind, photo_dir, out_dir=None, argv=None):
    """기록 시작 · 파일 경로를 돌려줌 (이미 시작했으면 그 경로). kind = 매핑 · 360만들기 · 웹공유 …"""
    if _T['path']:
        return _T['path']
    try:                                                     # 엔진이 죽을 때 윈도우 오류 창이 떠서 기다리며 멈추는 일 막기 (자식 프로세스가 물려받음)
        ctypes.windll.kernel32.SetErrorMode(0x0001 | 0x0002 | 0x8000)
    except Exception:                                        # noqa: BLE001
        pass
    name = '에어로사이트_로그_%s_%s.txt' % (kind, time.strftime('%Y%m%d_%H%M%S'))
    want = os.environ.get('RV_TRACE')
    cands = [os.path.dirname(want)] if want else []
    cands += [photo_dir, out_dir, os.path.join(os.environ.get('LOCALAPPDATA', os.path.expanduser('~')), 'DH.Roadview', 'logs')]
    p, why = None, []
    for i, d in enumerate(cands):
        if not d:
            continue
        d = os.path.abspath(d)
        try:
            os.makedirs(d, exist_ok=True) if i == len(cands) - 1 else None
        except OSError:
            pass
        if _writable(d):
            p = os.path.join(d, os.path.basename(want) if (want and i == 0) else name)
            break
        why.append(d)
    if not p:
        return None
    _T.update(path=p, t0=time.time(), last_out=time.time(), out=out_dir, kind=kind, stop=False)
    tot, free, vfree = mem_gb()
    head = ['=' * 78,
            'DH 에어로사이트 %s · %s · 전 과정 기록' % (_version(), kind),
            '이 파일 = %s' % p]
    if why:
        head.append('(쓸 수 없던 폴더: %s → 여기에 씀)' % ' · '.join(why))
    head += ['PC = %s · 윈도우 %s (%s)' % (platform.node(), platform.release(), platform.version()),
             'CPU = %s · 코어 %s' % (_cpu_name(), os.cpu_count()),
             '메모리 = 전체 %.1f GB · 여유 %.1f GB · 가상 여유 %.1f GB' % (tot, free, vfree),
             '그래픽 = %s' % _gpu_line(),
             '사진 폴더 = %s (여유 %.1f GB · %s)' % (photo_dir, disk_free_gb(photo_dir or ''), drive_kind(photo_dir)[1]),
             '결과 폴더 = %s (여유 %.1f GB · %s)' % (out_dir, disk_free_gb(out_dir or ''), drive_kind(out_dir)[1] if out_dir else '-'),
             '실행 = %s' % sys.executable,
             '명령 = %s' % ' '.join(('"%s"' % x) if ' ' in str(x) else str(x) for x in (argv if argv is not None else sys.argv[1:])),
             '=' * 78]
    for ln in head:
        write(ln, '==')
    sys.stdout = _Tee(sys.stdout, '  ')
    sys.stderr = _Tee(sys.stderr, '!!')
    threading.Thread(target=_beat, daemon=True).start()
    print('전 과정 기록 = %s' % p, flush=True)
    return p


def watch(pr, name, logs=(), cwd=None):
    """지금 도는 엔진을 지켜보기 (1분마다 CPU · 메모리 · 기록 크기) · 끝나면 unwatch."""
    _T['watch'] = {'pr': pr, 'name': name, 'logs': [x for x in logs if x], 'cwd': cwd, 't': time.time(), 'cpu': None, 'size': -1,
                   'idle': 0.0, 'warned': False}


def unwatch():
    _T['watch'] = None


def pause(on):
    """엔진을 우리가 잠시 세움 (mapping 메모리 · 디스크 지킴) — 1분 기록의 «멈춘 듯» 경고에서 뺌."""
    w = _T['watch']
    if w:
        w['paused'] = bool(on)


def _log_size(w):
    n = 0
    for f in w['logs']:
        try:
            n += os.path.getsize(f)
        except OSError:
            pass
    if w['cwd']:
        try:
            for fn in os.listdir(w['cwd']):
                if fn.lower().endswith('.log'):
                    fp = os.path.join(w['cwd'], fn)
                    if os.path.getmtime(fp) >= w['t'] - 2:
                        n += os.path.getsize(fp)
        except OSError:
            pass
    return n


def _beat():
    while not _T['stop']:
        time.sleep(BEAT_SEC)
        if _T['stop'] or not _T['path']:
            return
        try:
            el = time.time() - _T['t0']
            _, free, vfree = mem_gb()
            s = '%d분 지남 · 메모리 여유 %.1f GB (가상 %.1f) · 결과 폴더 여유 %.1f GB' % (el // 60, free, vfree, disk_free_gb(_T['out'] or ''))
            w = _T['watch']
            if w:
                st = proc_stat(w['pr'])
                size = _log_size(w)
                run_s = time.time() - w['t']
                if st:
                    d = None if w['cpu'] is None else st[0] - w['cpu']
                    s += ' · 엔진 %s %d분째 · CPU 누적 %.0f초%s · 메모리 %.1f GB · 엔진 기록 %d KB%s' % (
                        w['name'], run_s // 60, st[0], '' if d is None else ' (+%.0f)' % d, st[1], size // 1024,
                        '' if w['size'] < 0 else ' (+%d)' % ((size - w['size']) // 1024))
                    if w.get('paused'):
                        s += ' · 잠시 세움 (메모리 · 디스크 지킴)'
                    busy = d is None or d > 1.0 or size != w['size'] or w.get('paused')
                    w['idle'] = 0.0 if busy else w['idle'] + BEAT_SEC
                    w['cpu'] = st[0]
                else:
                    s += ' · 엔진 %s %d분째 (상태 못 읽음)' % (w['name'], run_s // 60)
                w['size'] = size
                write(s, '♥ ')
                if w['idle'] >= STALL_SEC and not w['warned']:
                    w['warned'] = True
                    write('멈춘 듯: 엔진 %s 가 %d분째 CPU 를 안 쓰고 기록도 안 늘어남 → 윈도우 오류 창 · 보안 프로그램 차단 · 메모리 부족(가상 여유 %.1f GB) · '
                          '그래픽 드라이버 멈춤일 수 있음' % (w['name'], w['idle'] // 60, vfree), '⚠ ')
                elif w['idle'] == 0.0 and w['warned']:
                    w['warned'] = False
                    write('엔진 %s 다시 움직임' % w['name'], '♥ ')
            else:
                q = time.time() - _T['last_out']
                if q >= QUIET_SEC:
                    s += ' · 마지막 글 뒤 %d분째 아무 글 없음' % (q // 60)
                write(s, '♥ ')
            if 0 <= free < 1.0:
                write('메모리 여유 %.1f GB — 거의 다 씀 (느려지거나 엔진이 죽을 수 있음)' % free, '⚠ ')
        except Exception as ex:                              # noqa: BLE001 — 지켜보기가 본 작업을 멈추지 않게
            write('지켜보기 오류 · %s' % ex, '⚠ ')


def engine_start(name, cmd, cwd=None):
    write('엔진 시작 · %s' % name, '▶ ')
    write('  명령 = %s' % ' '.join(('"%s"' % x) if ' ' in str(x) else str(x) for x in cmd))
    if cwd:
        write('  실행 폴더 = %s' % cwd)


def engine_end(name, rc, sec, logs=(), cwd=None, t0=0.0, ok=None, tail_ok=25, tail_bad=300):
    """엔진 끝 · 종료 코드와 엔진이 남긴 글 (성공 = 끝 25줄 · 실패 = 끝 300줄)."""
    bad = rc != 0 if ok is None else not ok
    write('엔진 끝 · %s · %d초 · 종료 코드 %d (0x%08X)%s' % (name, sec, rc, rc & 0xffffffff, ' · 실패' if bad else ''), '■ ')
    files = [x for x in logs if x]
    if cwd:
        try:
            files += [os.path.join(cwd, f) for f in os.listdir(cwd) if f.lower().endswith('.log') and os.path.getmtime(os.path.join(cwd, f)) >= t0 - 2]
        except OSError:
            pass
    for f in dict.fromkeys(files):
        try:
            sz = os.path.getsize(f)
            with open(f, 'rb') as fh:
                fh.seek(max(0, sz - (262144 if bad else 16384)))
                lines = [l.rstrip() for l in fh.read().decode('utf-8', errors='replace').splitlines() if l.strip()]
        except OSError:
            write('  엔진 기록 %s · 못 읽음' % f)
            continue
        n = tail_bad if bad else tail_ok
        write('  엔진 기록 %s · %d KB%s' % (f, sz // 1024, ' · 비어 있음' if not lines else ' · 끝 %d줄' % min(n, len(lines))))
        for l in lines[-n:]:
            write('      | ' + l[:400])


def fail(ex=None, where=''):
    """오류 전문 (traceback) 을 기록에."""
    write('오류%s · %s' % ((' (' + where + ')') if where else '', ex if ex is not None else ''), '✖ ')
    for ln in traceback.format_exc().splitlines():
        write('    ' + ln, '✖ ')


def end(rc):
    if not _T['path']:
        return
    _T['stop'] = True
    try:
        sys.stdout.flush(); sys.stderr.flush()
    except Exception:                                        # noqa: BLE001
        pass
    write('끝 · %s · 종료 코드 %s · 모두 %d초' % ('성공' if rc in (0, None) else '실패', rc, time.time() - _T['t0']), '==')


def guard(fn, argv=None):
    """명령 한 개를 감싸 돌림: 잡히지 않은 오류도 기록에 남기고 종료 코드를 적음."""
    rc = 1
    try:
        rc = fn(argv)
        return rc
    except SystemExit as ex:
        rc = ex.code if isinstance(ex.code, int) else (0 if ex.code is None else 1)
        raise
    except KeyboardInterrupt:
        write('사용자가 멈춤 (Ctrl+C)', '✖ ')
        rc = 130
        raise
    except BaseException as ex:                              # noqa: BLE001
        fail(ex, '잡히지 않은 오류')
        if not _T['path']:                                   # 기록 파일이 없는 명령 = 화면에라도 전문을
            traceback.print_exc()
        print('오류로 멈춤 · %s: %s' % (type(ex).__name__, ex), flush=True)
        if _T['path']:
            print('자세한 내용 = %s' % _T['path'], flush=True)
        rc = 1
        return 1
    finally:
        end(rc)
