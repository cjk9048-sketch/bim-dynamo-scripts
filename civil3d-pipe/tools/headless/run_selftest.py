"""DH 관로 — 화면 없는 Civil 3D(accoreconsole) 자가 시험.

빈 Civil 도면(템플릿 사본)을 열어 DLL 을 올리고 DHPIPESELFTEST 를 돌린다. 결과 = <작업 폴더>\\selftest.txt.
JACK 의 Civil(acad.exe) · 설정은 건드리지 않는다(/isolate 로 따로 둔 프로필 · 도면은 사본).

쓰기:  python -X utf8 tools/headless/run_selftest.py [--year 2026|2027] [--plain] [--work <폴더>]
  --plain  Civil 스타일이 없는 맨 도면(acad 템플릿)에서 — 스타일이 없어도 도는지 본다
  --bench 500,2000,5000  자가 시험 대신 도킹 EPANET 연동 속도를 관망 크기별로 잰다(DHPIPEBENCH · 결과 bench.txt)
끝 코드: 0 = 전부 통과 · 1 = 실패 있음(죽음 · 시간 초과 포함) · 2 = 못 돌림

★[1206 자가 시험 중 죽음 — JACK 화면에 «Autodesk CER - System Error: cer_dialog.exe is missing»]
  · 한 번에 하나만 돈다(이름 붙은 뮤텍스 + 떠 있는 accoreconsole 이 끝나길 기다림) — 여러 작업자가 같은 사본에서 동시에 돌리지 않게.
  · accoreconsole 을 숨은 데스크톱(다른 화면)에 띄운다 — 죽을 때 뜨는 오류 창(CER 의 senddmp · Windows 오류 보고)은 그 화면에 떠 JACK 화면에 안 보인다.
    SetErrorMode(0x8003)도 물려준다(Windows 오류 창 몫 — CER 의 창은 senddmp 가 띄우는 메시지 창이라 이것만으로는 안 막힘).
  · 감시: 숨은 화면에 창이 뜨거나 · 시험이 묻는 창을 띄워 스크립트의 다음 줄을 먹었거나 · 결과 없이 끝나면 곧바로 끊고 «죽음 — 단계 · 까닭»을 낸다.
★[검토 1206 L6 · L7 · L8]
  · 작업 폴더 · 압력관 카탈로그 «전 값»은 뮤텍스를 잡은 뒤에 고른다(이름에 PID — 같은 초에 둘이 떠도 안 겹침 · 앞 시험이 잠깐 바꾼 값을 «전 값»으로 잡지 않음) ·
    --work 로 같은 폴더를 다시 쓰면 묵은 결과(selftest.txt · bench.txt · 단계 파일)를 먼저 지운다.
  · accoreconsole 에는 넘길 핸들(stdin · stdout)만 물려준다(STARTUPINFOEX 의 핸들 목록) · 정상으로 끝나도 숨은 화면에 남은 창의 프로세스를 끝낸다.
  · 숨은 화면을 못 만들면 한 줄로 알림 · 떠 있는 다른 accoreconsole 을 기다리는 동안 30초마다 알림.
"""
import argparse, ctypes, msvcrt, os, shutil, subprocess, sys, time, winreg
from ctypes import wintypes as W

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
ap = argparse.ArgumentParser()
ap.add_argument("--year", default="2026")
ap.add_argument("--plain", action="store_true")
ap.add_argument("--work", default="")
ap.add_argument("--timeout", type=int, default=420)
ap.add_argument("--bench", default="")
ap.add_argument("--dll", default="", help="다른 DLL 로(예: 설치된 묶음의 것 — 고치기 전 판과 견줄 때)")
a = ap.parse_args()

acc = rf"C:\Program Files\Autodesk\AutoCAD {a.year}\accoreconsole.exe"
sub = "\\2027" if a.year == "2027" else ""
dll = a.dll or os.path.join(ROOT, "src", "DH.Pipe.Civil", "DH.Pipe.bundle", "Contents" + sub, "DH.Pipe.Civil.dll")
local = os.environ.get("LOCALAPPDATA", "")
if a.plain:
    tpl = os.path.join(local, "Autodesk", f"C3D {a.year}", "kor", "Template", "AutoCAD Template", "acadiso.dwt")
else:
    tpl = os.path.join(local, "Autodesk", f"C3D {a.year}", "kor", "Template", "_Autodesk Civil 3D (Metric) NCS.dwt")
for p, what in ((acc, "accoreconsole"), (dll, "DLL(먼저 Release 빌드)"), (tpl, "템플릿")):
    if not os.path.exists(p):
        print(f"원인: {what} 없음 — {p}")
        sys.exit(2)

NEXT = "_.QUIT" if a.bench else "_.DXFOUT"      # 시험 명령 바로 뒤 줄 — 결과 파일이 생기기 전에 기록에 보이면 시험이 묻는 창을 띄워 스크립트를 먹은 것
work = ""      # 뮤텍스를 잡은 뒤에 고름(L6)

# 2027 을 돌리면 압력관 카탈로그 경로(사용자 설정)가 바뀔 수 있다 — 돌리기 전 값을 적어 두었다가 되돌린다
KEY, VAL = r"Software\Autodesk\UtilitiesContent\1.0", "ContentPath"
def read_content():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY) as k:
            return winreg.QueryValueEx(k, VAL)[0]
    except OSError:
        return None

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
u32 = ctypes.WinDLL("user32", use_last_error=True)
k32.CreateMutexW.restype = W.HANDLE
k32.CreateMutexW.argtypes = [ctypes.c_void_p, W.BOOL, W.LPCWSTR]
k32.WaitForSingleObject.argtypes = [W.HANDLE, W.DWORD]
k32.ReleaseMutex.argtypes = [W.HANDLE]
k32.CloseHandle.argtypes = [W.HANDLE]
k32.GetExitCodeProcess.argtypes = [W.HANDLE, ctypes.POINTER(W.DWORD)]
u32.CreateDesktopW.restype = W.HANDLE
u32.CreateDesktopW.argtypes = [W.LPCWSTR, W.LPCWSTR, ctypes.c_void_p, W.DWORD, W.DWORD, ctypes.c_void_p]
u32.CloseDesktop.argtypes = [W.HANDLE]
ENUM = ctypes.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
u32.EnumDesktopWindows.argtypes = [W.HANDLE, ENUM, W.LPARAM]
u32.EnumChildWindows.argtypes = [W.HWND, ENUM, W.LPARAM]
u32.GetWindowTextW.argtypes = [W.HWND, W.LPWSTR, ctypes.c_int]
u32.GetClassNameW.argtypes = [W.HWND, W.LPWSTR, ctypes.c_int]
u32.IsWindowVisible.argtypes = [W.HWND]
u32.GetWindowThreadProcessId.argtypes = [W.HWND, ctypes.POINTER(W.DWORD)]


class STARTUPINFOW(ctypes.Structure):
    _fields_ = [("cb", W.DWORD), ("lpReserved", W.LPWSTR), ("lpDesktop", W.LPWSTR), ("lpTitle", W.LPWSTR),
                ("dwX", W.DWORD), ("dwY", W.DWORD), ("dwXSize", W.DWORD), ("dwYSize", W.DWORD),
                ("dwXCountChars", W.DWORD), ("dwYCountChars", W.DWORD), ("dwFillAttribute", W.DWORD),
                ("dwFlags", W.DWORD), ("wShowWindow", W.WORD), ("cbReserved2", W.WORD), ("lpReserved2", ctypes.c_void_p),
                ("hStdInput", W.HANDLE), ("hStdOutput", W.HANDLE), ("hStdError", W.HANDLE)]


class PROCINFO(ctypes.Structure):
    _fields_ = [("hProcess", W.HANDLE), ("hThread", W.HANDLE), ("dwProcessId", W.DWORD), ("dwThreadId", W.DWORD)]


class STARTUPINFOEXW(ctypes.Structure):
    _fields_ = [("StartupInfo", STARTUPINFOW), ("lpAttributeList", ctypes.c_void_p)]


k32.CreateProcessW.argtypes = [W.LPCWSTR, W.LPWSTR, ctypes.c_void_p, ctypes.c_void_p, W.BOOL, W.DWORD, ctypes.c_void_p, W.LPCWSTR,
                               ctypes.c_void_p, ctypes.POINTER(PROCINFO)]
k32.InitializeProcThreadAttributeList.argtypes = [ctypes.c_void_p, W.DWORD, W.DWORD, ctypes.POINTER(ctypes.c_size_t)]
k32.UpdateProcThreadAttribute.argtypes = [ctypes.c_void_p, W.DWORD, ctypes.c_size_t, ctypes.c_void_p, ctypes.c_size_t, ctypes.c_void_p, ctypes.c_void_p]
k32.DeleteProcThreadAttributeList.argtypes = [ctypes.c_void_p]


def accore_pids(but=0):
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq accoreconsole.exe", "/FO", "CSV", "/NH"], capture_output=True, timeout=30).stdout.decode("mbcs", "replace")
    except (OSError, subprocess.SubprocessError):
        return []
    res = []
    for l in out.splitlines():
        t = l.strip().strip('"').split('","')
        if len(t) > 1 and t[0].lower() == "accoreconsole.exe" and t[1].isdigit() and int(t[1]) != but:
            res.append(int(t[1]))
    return res


CONSOLE = {"ConsoleWindowClass", "PseudoConsoleWindow", "CASCADIA_HOSTING_WINDOW_CLASS"}      # 콘솔 창(숨은 화면에 같이 생길 수 있음) = 오류 창 아님


def windows(hdesk, every=False):
    """숨은 화면에 뜬 창(보이는 것 · every = 안 보이는 것과 콘솔까지 — 끝낼 프로세스 찾기) — (제목 · 안의 글 · 프로세스 번호)."""
    found = []

    def text(h):
        b = ctypes.create_unicode_buffer(512)
        u32.GetWindowTextW(h, b, 512)
        return b.value.strip()

    def top(h, _):
        cls = ctypes.create_unicode_buffer(256)
        u32.GetClassNameW(h, cls, 256)
        if every or (u32.IsWindowVisible(h) and cls.value not in CONSOLE):
            parts = []

            def child(c, _):
                t = text(c)
                if t and t not in parts:
                    parts.append(t)
                return True
            u32.EnumChildWindows(h, ENUM(child), 0)
            pid = W.DWORD()
            u32.GetWindowThreadProcessId(h, ctypes.byref(pid))
            found.append((text(h), " / ".join(parts)[:300], pid.value))
        return True
    u32.EnumDesktopWindows(hdesk, ENUM(top), 0)
    return found


def last_step():
    try:
        with open(os.path.join(work, "selftest_단계.txt"), encoding="utf-8") as f:
            return f.read().strip()
    except OSError:
        return ""


# 한 번에 하나만 — 다른 자가 시험(이 스크립트)과는 뮤텍스로, 그 밖에 떠 있는 accoreconsole 과는 끝나길 기다려
mutex = k32.CreateMutexW(None, False, "Local\\dhpipe-headless-selftest")
if mutex and k32.WaitForSingleObject(mutex, 0) == 0x102:
    print("다른 자가 시험이 돌고 있음 — 끝나길 기다림", flush=True)
    if k32.WaitForSingleObject(mutex, max(a.timeout, 60) * 1000) == 0x102:
        print("원인: 다른 자가 시험이 안 끝남(기다린 시간 넘음)")
        sys.exit(2)
waited, said = time.time(), -1e9
while (busy := accore_pids()) and time.time() - waited < max(a.timeout, 60):
    if time.time() - said >= 30:      # ★[L8] 기다리는 동안 30초마다 알림(못 돌림까지 말없이 서 있지 않게)
        said = time.time()
        print(f"떠 있는 accoreconsole(PID {', '.join(map(str, busy))})이 끝나길 기다림 — {time.time() - waited:.0f}초 / 최대 {max(a.timeout, 60)}초", flush=True)
    time.sleep(3)
if accore_pids():
    print("원인: 떠 있는 accoreconsole 이 안 끝남(기다린 시간 넘음)")
    sys.exit(2)

# ★[L6] 작업 폴더 · 압력관 카탈로그 «전 값» — 뮤텍스를 잡은 뒤(앞 시험과 안 겹침)
work = a.work or os.path.join(os.environ.get("TEMP", "."), "dhpipe-headless", time.strftime("%m%d_%H%M%S") + f"_{os.getpid()}" + ("_plain" if a.plain else "") + "_" + a.year)
os.makedirs(os.path.join(work, "tmp"), exist_ok=True)
os.makedirs(os.path.join(work, "iso"), exist_ok=True)
for stale in ("selftest.txt", "bench.txt", "selftest_단계.txt", "out.dxf"):      # --work 로 다시 쓸 때 묵은 결과를 이번 것으로 읽지 않게
    try:
        os.remove(os.path.join(work, stale))
    except OSError:
        pass
dwg = os.path.join(work, "test.dwg")
shutil.copyfile(tpl, dwg)
scr = os.path.join(work, "run.scr")
out_dxf = os.path.join(work, "out.dxf")
with open(scr, "w", encoding="ascii") as f:
    if a.bench:
        f.write("SECURELOAD\n0\nFILEDIA\n0\nNETLOAD\n\"" + dll + "\"\nDHPIPEBENCH\n_.QUIT\n_Y\n")
    else:
        f.write("SECURELOAD\n0\nFILEDIA\n0\nNETLOAD\n\"" + dll + "\"\nDHPIPESELFTEST\n_.DXFOUT\n\"" + out_dxf + "\"\n16\n_.QUIT\n_Y\n")
env = dict(os.environ)
if a.bench:
    env["DH_PIPE_BENCH"] = a.bench
env["DH_PIPE_TEST_OUT"] = work
env["DH_PIPE_LOG_DIR"] = work
env["TEMP"] = env["TMP"] = os.path.join(work, "tmp")
before = read_content()

# 오류 창이 JACK 화면에 안 뜨게: 숨은 데스크톱 + 오류 모드(자식이 물려받음)
k32.SetErrorMode(0x0001 | 0x0002 | 0x8000)
desk_name = f"dhpipe-headless-{os.getpid()}"
hdesk = u32.CreateDesktopW(desk_name, None, None, 0, 0x10000000, None)
if not hdesk:      # ★[L8] 한 줄로 알림 — 이 화면에서 돈다(죽으면 오류 창이 보일 수 있음)
    print(f"숨은 화면을 못 만듦(오류 {ctypes.get_last_error()}) — 이 화면에서 돌림(죽으면 오류 창이 보일 수 있음)", flush=True)

t0 = time.time()
args = [acc, "/i", dwg, "/s", scr, "/isolate", "dhpipe" + a.year, os.path.join(work, "iso"), "/l", "ko-KR"]
rc, timed, died = None, False, ""
raw = os.path.join(work, "accore.raw")
fout = open(raw, "wb")
fin = open(os.devnull, "rb")
hout, hin = msvcrt.get_osfhandle(fout.fileno()), msvcrt.get_osfhandle(fin.fileno())
os.set_handle_inheritable(hout, True)
os.set_handle_inheritable(hin, True)
si = STARTUPINFOW()
si.cb = ctypes.sizeof(si)
si.lpDesktop = ("WinSta0\\" + desk_name) if hdesk else None
si.dwFlags = 0x100                                   # STARTF_USESTDHANDLES
si.hStdInput, si.hStdOutput, si.hStdError = hin, hout, hout
# ★[L7] 넘길 핸들(stdin · stdout)만 물려준다 — 이 프로세스의 다른 물려줄 수 있는 핸들(뮤텍스 등)이 accoreconsole 에 새지 않게(STARTUPINFOEX 핸들 목록)
six = STARTUPINFOEXW()
six.StartupInfo = si
six.StartupInfo.cb = ctypes.sizeof(six)
asz = ctypes.c_size_t()
k32.InitializeProcThreadAttributeList(None, 1, 0, ctypes.byref(asz))
abuf = ctypes.create_string_buffer(asz.value)
hlist = (W.HANDLE * 2)(hin, hout)
flags = 0x00000400
if k32.InitializeProcThreadAttributeList(abuf, 1, 0, ctypes.byref(asz)) and k32.UpdateProcThreadAttribute(abuf, 0, 0x00020002, hlist, ctypes.sizeof(hlist), None, None):
    six.lpAttributeList = ctypes.addressof(abuf)
    flags |= 0x00080000                              # EXTENDED_STARTUPINFO_PRESENT
    sip = ctypes.addressof(six)
else:
    print(f"넘길 핸들만 고르기를 못 함(오류 {ctypes.get_last_error()}) — 전처럼 물려줌", flush=True)
    sip = ctypes.addressof(si)
pi = PROCINFO()
block = ctypes.create_unicode_buffer("\0".join(f"{k}={v}" for k, v in sorted(env.items(), key=lambda kv: kv[0].upper())) + "\0\0")
cmd = ctypes.create_unicode_buffer(subprocess.list2cmdline(args))
# cwd = 작업 폴더 — 오류 보고(ErrorReports)가 저장소가 아니라 작업 폴더에 떨어지게
if not k32.CreateProcessW(None, cmd, None, None, True, flags, block, work, sip, ctypes.byref(pi)):
    print(f"원인: accoreconsole 을 못 띄움 — 오류 {ctypes.get_last_error()}")
    sys.exit(2)
if six.lpAttributeList:
    k32.DeleteProcThreadAttributeList(abuf)
k32.CloseHandle(pi.hThread)
res_file = os.path.join(work, "bench.txt" if a.bench else "selftest.txt")


def read_log():
    try:
        with open(raw, "rb") as f:
            return f.read().decode("utf-16-le", "replace").replace("\x00", "")
    except OSError:
        return ""


def kill(why):
    global died
    died = died or why
    subprocess.run(["taskkill", "/PID", str(pi.dwProcessId), "/T", "/F"], capture_output=True)
    if hdesk:      # 숨은 화면에 남은 오류 창의 프로세스(CER 의 senddmp 등 — accoreconsole 의 자식이 아닐 수도)
        for _, _, pid in windows(hdesk):
            if pid:
                subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)


while k32.WaitForSingleObject(pi.hProcess, 1000) == 0x102:
    if time.time() - t0 > a.timeout:
        timed = True
        kill("시간 초과")
        break
    if hdesk and (wins := [w for w in windows(hdesk) if w[0] or w[1]]):
        kill("오류 창 — " + " | ".join(f"«{t}» {x}".strip() for t, x, _ in wins))
        break
    if "묻는 창" in last_step():      # 시험(DHPIPESELFTEST)이 묻는 순간 단계 파일에 적음 — 스크립트를 먹기 전에 끊음
        kill("시험에서 명령이 물음(넘긴 값을 못 받음) — 그대로 두면 스크립트를 먹고 죽음")
        break
    if not os.path.exists(res_file) and NEXT in read_log():
        kill(f"시험이 묻는 창을 띄워 스크립트의 다음 줄({NEXT})을 먹음 — 화면 없는 시험은 묻지 않아야 함")
        break
k32.WaitForSingleObject(pi.hProcess, 10000)
code = W.DWORD()
k32.GetExitCodeProcess(pi.hProcess, ctypes.byref(code))
rc = code.value
k32.CloseHandle(pi.hProcess)
fout.close()
fin.close()
if hdesk:
    # ★[L7] 정상으로 끝나도 숨은 화면에 남은 창의 프로세스(오류 보고 · 콘솔 호스트 등)를 끝낸다 — 숨은 화면에는 우리가 띄운 것만 있다
    KEEP = {"csrss.exe", "dwm.exe", "winlogon.exe", "explorer.exe", "svchost.exe", "python.exe", "pythonw.exe", "py.exe"}      # 만일 — 시스템 · 이 스크립트 쪽은 안 건드림
    for pid in sorted({w[2] for w in windows(hdesk, every=True)} - {0, os.getpid()}):
        try:
            row = subprocess.run(["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"], capture_output=True, timeout=30).stdout.decode("mbcs", "replace").strip()
        except (OSError, subprocess.SubprocessError):
            continue
        name = row.strip('"').split('","')[0].lower() if row.startswith('"') else ""
        if name and name not in KEEP:
            subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)
    u32.CloseDesktop(hdesk)
log = read_log()
with open(os.path.join(work, "accore.log"), "w", encoding="utf-8") as f:
    f.write(log)
try:
    os.remove(raw)
except OSError:
    pass
if not died and not os.path.exists(res_file):
    died = f"결과 없이 끝남(끝 코드 0x{rc:08X})" if rc >= 0xC0000000 else f"결과 없이 끝남(끝 코드 {rc})"

after = read_content()
if before is not None and after != before:
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY, 0, winreg.KEY_SET_VALUE) as k:
            winreg.SetValueEx(k, VAL, 0, winreg.REG_SZ, before)
        print("압력관 카탈로그 경로 되돌림")
    except OSError as ex:
        print("원인: 압력관 카탈로그 경로를 못 되돌림 —", ex)

res = os.path.join(work, "bench.txt" if a.bench else "selftest.txt")
print(f"작업 폴더: {work}")
print(f"Civil {a.year} · {'맨 도면' if a.plain else 'Civil 템플릿'} · {time.time() - t0:.0f}초 · 끝 코드 {rc}{' · 시간 초과' if timed else ''}")
if died:
    print(f"죽음 — 단계 «{last_step() or '모름(시험 시작 전)'}» · {died}")
    print("기록 끝부분:")
    print("\n".join(l for l in log.splitlines()[-25:] if l.strip()))
    if os.path.exists(res):
        print(open(res, encoding="utf-8").read())
    sys.exit(1)
if not os.path.exists(res):
    print("원인: 결과 파일 없음 — 기록 끝부분:")
    print("\n".join(l for l in log.replace("\x00", "").splitlines()[-40:] if l.strip()))
    sys.exit(2)
text = open(res, encoding="utf-8").read()
print(text)
fail = sum(1 for l in text.splitlines() if l.startswith("FAIL") or (a.bench and "실패" in l))
if not a.bench:
    print("DXF:", "있음" if os.path.exists(out_dxf) else "없음")
sys.exit(1 if fail or timed else 0)
