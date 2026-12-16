"""엔진 지킴 시험 (JACK 1215 · mapping.run: PC 함께 쓰기 · 멈춤 · 메모리 · 디스크 · 다시 시도) — 실제 엔진은 안 띄움.
python -X utf8 viewer_test/check_guard.py

가짜 엔진 = 짧은 파이썬 한 줄 (sleep · 잠깐 바쁜 루프 1코어 · 메모리 300 MB 한 번) · 임시 폴더에서 · 한도는 초 단위로 줄여 씀 (mapping.GUARD).
메모리 · 디스크 여유는 «읽는 함수» (mapping._mem_status · _disk_free) 를 가짜로 바꿔 흉내 (PC 메모리를 실제로 채우지 않음).
"""
import ctypes
import os
import pathlib
import re
import shutil
import sys
import tempfile
import time

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
from roadview import mapping as M  # noqa: E402

RES = []
LINES = []
GB = M.GB
PY = sys.executable
FAST = dict(poll=0.25, stall=6.0, stall_warn=4.0, stall_cpu=1.0, files_every=0.5, slow_warn=5.0, jump=60.0, low_sec=1.0,
            retry_wait=0.2, threads=2, gentle=True)
REAL = {'mem': M._mem_status, 'disk': M._disk_free, 'thr': M.threads_cmd}


def ok(name, cond, info=""):
    RES.append((name, bool(cond)))
    print(("통과 " if cond else "실패 ") + name + ("  · " + str(info) if info != "" else ""))
    sys.stdout.flush()


def fake_log(msg, fp=None):                  # 화면 기록 줄 (mapping.log) 을 모아 봄
    LINES.append(msg)
    print("   │ " + msg, flush=True)


M.log = fake_log
M._NOW.update(pct=12.0, label="시험 단계")


def has(s):
    return any(s in l for l in LINES)


def fake(code, *extra):
    return [PY, "-X", "utf8", "-c", code] + [str(x) for x in extra]


def alive(pid):
    k = ctypes.WinDLL("kernel32")
    k.OpenProcess.restype = ctypes.c_void_p
    k.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
    k.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
    k.CloseHandle.argtypes = [ctypes.c_void_p]
    h = k.OpenProcess(0x00100000 | 0x1000, False, int(pid))
    if not h:
        return False
    try:
        return k.WaitForSingleObject(h, 0) != 0             # 0 = 끝남
    finally:
        k.CloseHandle(h)


class Case:
    """시험 하나 = 임시 폴더 (기록 · 실행 폴더) · 한도 · 가짜 함수 되돌림."""

    def __init__(self, tmp, name, **guard):
        self.d = tmp / name
        self.cwd = self.d / "cwd"
        self.cwd.mkdir(parents=True)
        self.log = self.d / "엔진.log"
        M.GUARD.update(FAST)
        M.GUARD.update(guard)
        M._mem_status, M._disk_free, M.threads_cmd = REAL['mem'], REAL['disk'], REAL['thr']
        LINES.clear()
        print("\n── %s" % name, flush=True)

    def run(self, cmd):
        t = time.time()
        rc = M.run(cmd, str(self.log), str(self.cwd))
        self.sec = time.time() - t
        self.text = self.log.read_text(encoding="utf-8", errors="replace")
        return rc

    def pids(self):
        return [int(x) for x in re.findall(r"PID (\d+)", self.text)]

    def tries(self):
        return self.text.count("==== 다시 시도") + 1


PIDLINE = "import os,sys,time,ctypes\nk=ctypes.windll.kernel32\npm=ctypes.c_size_t();sm=ctypes.c_size_t()\n" \
          "k.GetCurrentProcess.restype=ctypes.c_void_p\n" \
          "k.GetProcessAffinityMask.argtypes=[ctypes.c_void_p,ctypes.POINTER(ctypes.c_size_t),ctypes.POINTER(ctypes.c_size_t)]\n" \
          "k.GetPriorityClass.argtypes=[ctypes.c_void_p]\n"
SHOW = "time.sleep(0.4)\nk.GetProcessAffinityMask(k.GetCurrentProcess(),ctypes.byref(pm),ctypes.byref(sm))\n" \
       "print('PID',os.getpid(),'OMP',os.environ.get('OMP_NUM_THREADS'),'PRI',hex(k.GetPriorityClass(k.GetCurrentProcess())),'MASK',hex(pm.value),flush=True)\n"


def main():
    tmp = pathlib.Path(tempfile.mkdtemp(prefix="guard_check_"))
    t_all = time.time()
    try:
        cases(tmp)
    finally:
        M._mem_status, M._disk_free, M.threads_cmd = REAL['mem'], REAL['disk'], REAL['thr']
        shutil.rmtree(tmp, ignore_errors=True)
    bad = [n for n, c in RES if not c]
    print("\n%d개 중 %d개 통과 · %d초%s" % (len(RES), len(RES) - len(bad), time.time() - t_all, (" · 실패: " + ", ".join(bad)) if bad else ""))
    return 1 if bad else 0


def cases(tmp):
    # ---------------------------------------------------------------- 단위: 스레드 단계 · 스레드 옵션 · 입력 확인
    ok("스레드 단계 20 = 100 · 75 · 50 · 25 % · 1개", M.thread_levels(20) == [20, 15, 10, 5, 1], M.thread_levels(20))
    ok("스레드 단계 1 · 2 · 3 · 8", [M.thread_levels(n) for n in (1, 2, 3, 8)] == [[1], [2, 1], [3, 2, 1], [8, 6, 4, 2, 1]],
       [M.thread_levels(n) for n in (1, 2, 3, 8)])
    c, put = M.threads_cmd(["C:/e/colmap.exe", "feature_extractor", "--database_path", "db.db"], 15)
    ok("COLMAP 특징점 = --FeatureExtraction.num_threads 붙임", put and c[-2:] == ["--FeatureExtraction.num_threads", "15"], c)
    c, put = M.threads_cmd(["colmap", "spatial_matcher", "--FeatureMatching.num_threads", "20", "--x", "1"], 10)
    ok("이미 있는 옵션은 값만 바꿈", put and c == ["colmap", "spatial_matcher", "--FeatureMatching.num_threads", "10", "--x", "1"], c)
    c, put = M.threads_cmd(["C:/m/DensifyPointCloud.exe", "scene.mvs", "-o", "x.mvs", "-w", "."], 5)
    ok("OpenMVS = --max-threads 붙임", put and c[-2:] == ["--max-threads", "5"], c)
    c, put = M.threads_cmd(["colmap", "pose_prior_mapper", "--Mapper.num_threads=8"], 4)
    ok("옵션=값 꼴도 바꿈", put and c[-1] == "--Mapper.num_threads=4", c)
    c, put = M.threads_cmd(["colmap", "image_undistorter", "--input_path", "m"], 4)
    ok("모르는 명령 (image_undistorter) = 그대로 · False", not put and c == ["colmap", "image_undistorter", "--input_path", "m"], c)
    c, put = M.threads_cmd([PY, "-c", "pass"], 4)
    ok("엔진이 아닌 명령 = 그대로", not put)
    ok("입력 없음 찾기 (--image_path)", M._missing_input(["colmap", "feature_extractor", "--image_path", str(tmp / "없음")], None) == str(tmp / "없음"))
    ok("입력 있음 = None", M._missing_input(["colmap", "feature_extractor", "--image_path", str(tmp)], None) is None)
    ok("OpenMVS 첫 인자 장면 · 실행 폴더 기준", M._missing_input(["C:/m/TextureMesh.exe", "scene.mvs"], str(tmp)) == "scene.mvs")
    ok("python -m 은 입력으로 안 봄", M._missing_input([PY, "-m", "없는모듈"], None) is None)
    gm = M._gentle_mask()
    n = os.cpu_count() or 1
    ok("PC 함께 쓰기 코어 마스크 = 논리 코어 %d개 중 %d개 비움" % (n, 2 if n > 8 else 1),
       gm is not None and bin(gm).count("1") == n - (2 if n > 8 else 1) and not (gm & 1), hex(gm or 0))
    M._awake(True); M._awake(False)
    ok("절전 막기 켜고 끄기 (오류 없음)", True)

    # ---------------------------------------------------------------- 우선순위 · 코어 마스크가 자식에 실제로 걸림
    cs = Case(tmp, "우선순위_마스크")
    rc = cs.run(fake(PIDLINE + SHOW))
    m = re.search(r"PRI (0x[0-9a-f]+) MASK (0x[0-9a-f]+)", cs.text)
    ok("켬: 자식 우선순위 = 보통보다 낮음 (0x4000)", rc == 0 and m and int(m.group(1), 16) == 0x4000, m and m.group(0))
    ok("켬: 자식 코어 마스크 = 비운 마스크", m and int(m.group(2), 16) == gm, m and m.group(2))
    cs = Case(tmp, "우선순위_끔", gentle=False)
    rc = cs.run(fake(PIDLINE + SHOW))
    m = re.search(r"PRI (0x[0-9a-f]+) MASK (0x[0-9a-f]+)", cs.text)
    full = bin(int(m.group(2), 16)).count("1") if m else 0
    ok("끔: 우선순위 낮춤 없음 · 코어 전부", rc == 0 and m and int(m.group(1), 16) != 0x4000 and full == n, m and m.group(0))

    # ---------------------------------------------------------------- 성공 한 번 = 다시 시도 없음
    cs = Case(tmp, "바로_성공")
    rc = cs.run(fake("print('끝', flush=True)"))
    ok("바로 성공 = 종료 0 · 한 번 · 알림 없음", rc == 0 and cs.tries() == 1 and not LINES, (rc, cs.tries(), LINES))

    # ---------------------------------------------------------------- 멈춤: 같은 스레드 한 번 → 줄임 → 1개에서도 멈춤 = 실패 코드
    cs = Case(tmp, "멈춤_끝까지")
    rc = cs.run(fake(PIDLINE + SHOW + "time.sleep(120)"))
    ok("멈춤 감지 → 끝내 RC_STALL", rc == M.RC_STALL, rc)
    ok("판정 전 미리 알림 «진행 신호 없음 · 뒤 이 단계를 다시 시작»", has("진행 신호 없음") and has("뒤 이 단계를 다시 시작"))
    ok("같은 스레드로 한 번 더 (1/2)", has("엔진 멈춤 → 같은 스레드 2개로 다시 시도 (1/2)"))
    ok("그래도 멈추면 한 단계 줄임 (2 → 1 · 2/2)", has("엔진 멈춤 → 스레드 2 → 1개로 다시 시도 (2/2)"))
    ok("마지막 글 «엔진 멈춤 (…간 진행 없음) → 스레드 1개까지 다시 시도해도 멈춤»", has("스레드 1개까지 다시 시도해도 멈춤"))
    ok("다시 시도 기록 한 줄 (4번)", any(l.strip().startswith("다시 시도 기록") and "4차" in l for l in LINES))
    omp = re.findall(r"OMP (\S+)", cs.text)
    masks = [int(x, 16) for x in re.findall(r"MASK (0x[0-9a-f]+)", cs.text)]
    ok("시도 4번 · 3 · 4번째는 스레드 1 (OMP_NUM_THREADS=1)", cs.tries() == 4 and omp[2:] == ["1", "1"] and omp[0] == os.environ.get("OMP_NUM_THREADS", "None"), omp)
    ok("모르는 명령 줄임 = 코어 1개 마스크", len(masks) == 4 and masks[0] == gm and bin(masks[2]).count("1") == 1, [hex(x) for x in masks])
    ok("멈춘 자식은 모두 끝남 (남은 프로세스 없음)", cs.pids() and not any(alive(p) for p in cs.pids()), cs.pids())
    ok("시도마다 약 6초 (줄인 한도)", 20 < cs.sec < 45, "%.1f초" % cs.sec)

    # ---------------------------------------------------------------- 멈춤 → 다시 시작하니 됨
    cs = Case(tmp, "멈춤_뒤_성공")
    mk = tmp / "표시_멈춤"
    rc = cs.run(fake("import os,sys,time\nm=sys.argv[1]\nif os.path.exists(m): print('두 번째 · 바로 끝', flush=True)\n"
                     "else:\n open(m,'w').close(); time.sleep(120)", mk))
    ok("멈춤 → 같은 스레드로 다시 → 성공 (종료 0 · 2번)", rc == 0 and cs.tries() == 2 and has("같은 스레드 2개로 다시 시도 (1/2)"), (rc, cs.tries()))

    # ---------------------------------------------------------------- 미리 알림 뒤 신호가 오면 취소
    cs = Case(tmp, "알림_뒤_취소", stall_warn=2.5, stall=8.0)
    rc = cs.run(fake("import time\ntime.sleep(4.5)\nprint('살아 있음', flush=True)\ntime.sleep(1)"))
    ok("미리 알림 → 신호 옴 → «다시 시작 취소» · 안 죽임", rc == 0 and has("진행 신호 없음") and has("진행 신호 다시 옴 → 다시 시작 취소")
       and cs.tries() == 1, (rc, cs.tries()))

    # ---------------------------------------------------------------- 기록을 계속 쓰는 엔진 = 안 죽임
    cs = Case(tmp, "기록_계속")
    rc = cs.run(fake("import time\nfor i in range(18):\n print('진행', i, flush=True); time.sleep(0.5)"))
    ok("기록이 늘면 한도(6초)를 넘어도 안 죽임", rc == 0 and cs.tries() == 1 and not has("진행 신호 없음") and cs.sec > 8, "%.1f초" % cs.sec)

    # ---------------------------------------------------------------- CPU 만 도는 엔진 = 안 죽임 · 경고만
    cs = Case(tmp, "CPU만")
    rc = cs.run(fake("import time\nt=time.time()\nwhile time.time()-t<9: pass"))
    ok("CPU 만 돎 (기록 · 결과 그대로) = 안 죽임", rc == 0 and cs.tries() == 1 and not has("다시 시도"), (rc, cs.tries()))
    ok("«오래 걸리는 중 · 계속 진행» 경고 한 줄", has("오래 걸리는 중 · 계속 진행"))

    # ---------------------------------------------------------------- 디스크 읽기만 (느린 NAS 흉내) = 안 죽임
    cs = Case(tmp, "디스크읽기만")
    src = tmp / "읽을파일.bin"
    src.write_bytes(os.urandom(4 << 20))
    rc = cs.run(fake("import sys,time\nt=time.time()\nwhile time.time()-t<9:\n with open(sys.argv[1],'rb',buffering=0) as f: f.read()\n time.sleep(0.3)", src))
    ok("CPU 는 한가 · 디스크 읽기만 늘어도 안 죽임", rc == 0 and cs.tries() == 1 and not has("진행 신호 없음"), (rc, cs.tries()))

    # ---------------------------------------------------------------- 메모리: 다른 프로그램 탓 → 잠시 세움 → 이어 감 (멈춤으로 안 셈)
    cs = Case(tmp, "메모리_잠시멈춤")
    st = {}
    M._mem_status = lambda: (16 * GB, int(0.5 * GB) if 1.0 <= time.time() - st["t"] < 9.0 else 10 * GB)
    st["t"] = time.time()
    tick = "import time\nfor i in range(40):\n print('T %.3f' % time.time(), flush=True); time.sleep(0.2)"
    rc = cs.run(fake(tick))
    ts = [float(x) for x in re.findall(r"T (\d+\.\d+)", cs.text)]
    gap = max(b - a for a, b in zip(ts, ts[1:])) if len(ts) > 1 else 0
    ok("«메모리 부족 → 잠시 멈춤 · 다른 프로그램을 닫으면 계속»", has("메모리 부족 → 잠시 멈춤 · 다른 프로그램을 닫으면 계속"))
    ok("여유 생기면 «메모리 여유 생김 → 이어 감»", has("메모리 여유 생김 → 이어 감"))
    ok("실제로 세워졌음 (자식 출력 끊김 %.1f초)" % gap, gap >= 5.0)
    ok("세운 동안(멈춤 한도 6초 넘게)도 멈춤 · 다시 시도로 안 셈 · 끝까지 감", rc == 0 and cs.tries() == 1 and not has("진행 신호 없음") and len(ts) == 40,
       (rc, cs.tries(), len(ts)))

    # ---------------------------------------------------------------- 메모리: 엔진 탓 (60 % 이상) → 끝내고 스레드 줄여 다시 → 그래도 넘침 = RC_MEM
    cs = Case(tmp, "메모리_엔진탓", thr_mem=None)
    M._mem_status = lambda: (400 * 2 ** 20, 10 * 2 ** 20)
    rc = cs.run(fake("import os,time\nb=b'x'*(300<<20)\nprint('PID',os.getpid(),'OMP',os.environ.get('OMP_NUM_THREADS'),flush=True)\nfor i in range(40): print(i, flush=True); time.sleep(0.25)"))
    omp = re.findall(r"OMP (\S+)", cs.text)
    ok("엔진 탓 → «메모리 부족 → 스레드 2 → 1개로 다시 시도 (2/2)»", has("메모리 부족 → 스레드 2 → 1개로 다시 시도 (2/2)"))
    ok("두 번째는 스레드 1 (OMP_NUM_THREADS=1)", omp[-1:] == ["1"], omp)
    ok("1개에서도 빠듯 → 안 죽이고 «느려도 이어 감» · 끝까지 (JACK 1216)", rc == 0 and cs.tries() == 2 and has("메모리 빠듯 → 느려도 이어 감"), (rc, cs.tries()))
    # ---------------------------------------------------------------- 1216 노트북: 여유가 끝내 안 생김 → 스스로 이어 감 · 스레드를 줄여도 소용없는 엔진은 안 죽임
    cs = Case(tmp, "메모리_안풀림", mem_wait=3.0)
    M._mem_status = lambda: (16 * GB, int(1.3 * GB))
    rc = cs.run(fake("import time\nfor i in range(40):\n print('T %.3f' % time.time(), flush=True); time.sleep(0.2)"))
    ok("여유가 끝내 안 생겨도 스스로 이어 감 · 끝까지 · 한 번만 셈", rc == 0 and cs.tries() == 1 and has("메모리 여유가 안 생김 → 느려도 이어 감") and sum("잠시 멈춤" in x for x in LINES) <= 2, (rc, cs.tries()))
    cs = Case(tmp, "메모리_점구름엔진", thr_mem=("feature_extractor",))
    M._mem_status = lambda: (400 * 2 ** 20, 10 * 2 ** 20)
    rc = cs.run(fake("import time\nb=b'x'*(300<<20)\nfor i in range(30): print(i, flush=True); time.sleep(0.2)"))
    ok("스레드와 상관없는 엔진 = 처음부터 안 죽이고 이어 감 (다시 시도 0)", rc == 0 and cs.tries() == 1 and has("메모리 빠듯 → 느려도 이어 감"), (rc, cs.tries()))
    sift = ["colmap.exe", "feature_extractor", "--FeatureExtraction.max_image_size", "3200"]
    got = []
    for av in (4, 8, 12, 55):
        M._mem_status = lambda av=av: (64 * GB, av * GB); got.append(M.sift_threads(sift, 18))
    ok("특징점 스레드 = 여유 4 · 8 · 12 · 55 GB → 4 · 9 · 14 · 18", got == [4, 9, 14, 18], got)
    ok("다른 엔진은 그대로 18", M.sift_threads(["DensifyPointCloud.exe", "scene.mvs"], 18) == 18)
    M._mem_status = REAL['mem']

    # ---------------------------------------------------------------- 디스크 여유 부족 → 잠시 세움 → 이어 감
    cs = Case(tmp, "디스크_잠시멈춤")
    st = {"t": time.time()}
    M._disk_free = lambda p: 1 * GB if 1.0 <= time.time() - st["t"] < 5.0 else 100 * GB
    rc = cs.run(fake(tick.replace("range(40)", "range(30)")))
    ts = [float(x) for x in re.findall(r"T (\d+\.\d+)", cs.text)]
    gap = max(b - a for a, b in zip(ts, ts[1:])) if len(ts) > 1 else 0
    ok("«디스크 여유 부족 → 잠시 멈춤 · 자리를 비우면 계속» → «디스크 여유 생김 → 이어 감»",
       has("디스크 여유 부족 → 잠시 멈춤 · 자리를 비우면 계속") and has("디스크 여유 생김 → 이어 감"))
    ok("디스크로 세운 뒤 끝까지 (끊김 %.1f초)" % gap, rc == 0 and gap >= 2.0 and len(ts) == 30, (rc, len(ts)))
    M._disk_free = REAL['disk']

    # ---------------------------------------------------------------- 비정상 종료
    cs = Case(tmp, "접근위반_뒤_성공")
    mk = tmp / "표시_접근위반"
    crash = "import ctypes\nctypes.windll.kernel32.ExitProcess(ctypes.c_uint(0xC0000005))"
    rc = cs.run(fake("import os,sys\nm=sys.argv[1]\nif os.path.exists(m): print('두 번째 성공', flush=True)\n"
                     "else:\n open(m,'w').close()\n " + crash.replace("\n", "\n "), mk))
    ok("접근 위반 → 같은 스레드로 다시 → 성공", rc == 0 and has("엔진 비정상 종료 (0xC0000005) → 같은 스레드 2개로 다시 시도 (1/2)"), rc)
    cs = Case(tmp, "접근위반_끝까지")
    rc = cs.run(fake(crash))
    ok("계속 죽음 → 같은 스레드 · 줄임 · 1개까지 → 그 코드로 실패", rc == 0xC0000005 and cs.tries() == 4 and has("스레드 1개까지 다시 시도해도 실패"),
       (hex(rc & 0xffffffff), cs.tries()))
    cs = Case(tmp, "같은오류")
    rc = cs.run(fake("import sys\nprint('error: 장면 파일이 이상함', flush=True)\nsys.exit(3)"))
    ok("엔진이 낸 같은 오류가 스레드를 줄여도 그대로 → 3번에서 그만", rc == 3 and cs.tries() == 3 and has("스레드를 줄여도 같은 오류"), (rc, cs.tries()))
    cs = Case(tmp, "bad_alloc")
    rc = cs.run(fake("import sys\nprint('std::bad_alloc', flush=True)\nsys.exit(1)"))
    ok("기록에 bad_alloc = 메모리 탓 → 바로 줄임 → RC_MEM", rc == M.RC_MEM and has("메모리 부족 → 스레드 2 → 1개로 다시 시도 (2/2)") and cs.tries() == 2,
       (rc, cs.tries()))

    # ---------------------------------------------------------------- 되풀이 안 하는 실패
    cs = Case(tmp, "입력없음")
    rc = cs.run(fake("import sys\nsys.exit(1)", "--image_path", tmp / "없는사진폴더"))
    ok("입력 없음 → 다시 시도 안 함", rc == 1 and cs.tries() == 1 and has("입력 없음") and has("다시 시도 안 함"), (rc, cs.tries()))
    cs = Case(tmp, "DLL없음")
    rc = cs.run(fake("import ctypes\nctypes.windll.kernel32.ExitProcess(ctypes.c_uint(0xC0000135))"))
    ok("DLL 없음 (0xC0000135) → 다시 시도 안 함", cs.tries() == 1 and has("DLL 없음"), cs.tries())
    cs = Case(tmp, "디스크가득")
    rc = cs.run(fake("import sys\nprint('No space left on device', flush=True)\nsys.exit(1)"))
    ok("디스크 가득 (기록 글) → 다시 시도 안 함", rc == 1 and cs.tries() == 1 and has("디스크 가득"), (rc, cs.tries()))
    try:
        M.run([str(tmp / "없는엔진.exe")], str(tmp / "x.log"))
        ok("실행 파일 없음 → OSError 그대로", False)
    except OSError:
        ok("실행 파일 없음 → OSError 그대로 (예전과 같음)", True)

    # ---------------------------------------------------------------- 엔진이 우리 스레드 옵션을 모름 → 옵션만 빼고 다시
    cs = Case(tmp, "옵션모름")
    M.threads_cmd = lambda cmd, n: ([str(x) for x in cmd] + ["--max-threads", str(n)], True)
    cnt = tmp / "횟수"
    rc = cs.run(fake("import os,sys\nif '--max-threads' in sys.argv: print(\"unrecognised option '--max-threads'\", flush=True); sys.exit(1)\n"
                     "c=sys.argv[1]\nn=int(open(c).read()) if os.path.exists(c) else 0\nopen(c,'w').write(str(n+1))\n"
                     "print('OMP', os.environ.get('OMP_NUM_THREADS'), flush=True)\n"
                     "if n<1: print('std::bad_alloc', flush=True); sys.exit(1)", cnt))
    omp = re.findall(r"OMP (\S+)", cs.text)
    ok("옵션 모름 → 옵션 빼고 OMP_NUM_THREADS 로만 → 성공", rc == 0 and cs.tries() == 3 and "unrecognised" in cs.text and omp[-1:] == ["1"], (rc, cs.tries(), omp))
    M.threads_cmd = REAL['thr']


if __name__ == "__main__":
    sys.exit(main())
