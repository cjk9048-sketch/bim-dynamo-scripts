"""배포본 = DH 설계 한 묶음(정지 + 관로) — dh-suite 가 조립한 묶음을 싼다.

★[JACK 1204 «다른 PC도 마찬가지야? 그럼 배포본에 포함해야 되는 거 아닌가»]
  배포본(설치 EXE · 수동 설치 ZIP)이 부지정지 묶음(src/DH.Grading.Civil/DH.Grading.bundle)만 싸서
  관로 애드인과 커스텀 EPANET(Epanet2w_DH.exe)이 빠져 있었다 → 이제 늘 dh-suite 묶음을 싼다.
  build() 는 mksuite 를 그 자리에서 다시 돌린다 — 소스 묶음을 다시 빌드하고 mksuite 를 잊어도 옛 묶음이 배포되지 않게.
  받는 사람은 Lazarus 가 필요 없다(Epanet2w_DH.exe 는 다 만든 프로그램으로 묶음에 들어 있다).
"""
import io
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
AI = os.path.normpath(os.path.join(HERE, "..", "..", ".."))
MKSUITE = os.path.join(AI, "dh-suite", "mksuite.py")
OUT = os.path.join(AI, "dh-suite", "out", "DH.Grading.bundle")
PIPE_SETTINGS = os.path.join(AI, "civil3d-pipe", "src", "DH.Pipe.Civil", "PipeSettings.cs")

# 관로 쪽 필수 파일 — 빠지면 설치는 되는데 관로 탭 · 관망해석 · 도킹 EPANET 이 안 뜬다
MUST_PIPE = [
    "Contents/DH.Pipe.Civil.dll", "Contents/DH.Pipe.Core.dll",
    "Contents/2027/DH.Pipe.Civil.dll", "Contents/2027/DH.Pipe.Core.dll",
    "Contents/Epanet/DH.Pipe.Epanet.exe", "Contents/Epanet/epanet2.dll",          # 관망해석 도우미(32비트)
    "Contents/Epanet/EPANET2.2/Epanet2w_DH.exe",                                  # 커스텀 EPANET(도킹 · 실시간 통로)
    "Contents/Epanet/EPANET2.2/epanet2.dll",
]


def build():
    """dh-suite 묶음을 지금 소스 묶음(정지 · 관로)으로 다시 조립하고 그 자리를 돌려준다."""
    print("◎ DH 설계 한 묶음 조립(dh-suite/mksuite.py)", flush=True)
    r = subprocess.run([sys.executable, "-X", "utf8", MKSUITE])
    if r.returncode != 0:
        raise SystemExit("한 묶음 조립 실패 — 위 «원인» 줄을 보세요(배포본을 만들지 않습니다)")
    return OUT


def pipe_version():
    return re.search(r'Version = "(v[0-9.]+)', io.open(PIPE_SETTINGS, encoding="utf-8-sig").read()).group(1)


def check_pipe(src, have):
    """관로 필수 파일 · 매니페스트 · 두 판(2026 · 2027) 관로 DLL 이 지금 판인지 본다. (문제 목록, 관로 판)을 돌려준다."""
    bad = [m for m in MUST_PIPE if m not in have]
    pc = io.open(os.path.join(src, "PackageContents.xml"), encoding="utf-8-sig").read()
    for m in ("./Contents/DH.Pipe.Civil.dll", "./Contents/2027/DH.Pipe.Civil.dll"):
        if m not in pc:
            bad.append("매니페스트에 " + m + " 없음")
    v = pipe_version()
    for sub in ("", "2027"):
        p = os.path.join(src, "Contents", sub, "DH.Pipe.Civil.dll")
        if os.path.isfile(p) and v.encode("utf-16-le") not in io.open(p, "rb").read():
            bad.append(f"관로 {sub or '2026'} DLL에 {v} 없음(관로를 두 판 다 다시 빌드)")
    return bad, v
