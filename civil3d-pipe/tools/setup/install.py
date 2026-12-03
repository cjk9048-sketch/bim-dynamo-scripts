"""DH 관로 — 설치.

★[JACK 1203 «부지정지랑 관로 애드인을 1개로 합치자 — 하나의 설치 파일 · 하나의 애드인»] 관로는 이제 따로 깔지 않는다.
  부지정지와 한 묶음(DH.Grading.bundle)으로 조립해 깐다 — 여기서는 그 도구(AI/dh-suite)를 부르기만 한다.
  (따로 깔면 관로가 두 번 올라온다: 한 묶음 안의 것 + 옛 DH.Pipe.bundle)

쓰기: python -X utf8 tools/setup/install.py [--check]     (그 전에 두 판 Release 빌드 · pkg.py)
끝 코드: 0 = 됨 · 1 = 지문 다름 · 2 = 못 함
"""
import os
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SUITE = os.path.join(os.path.dirname(ROOT), "dh-suite")
if not os.path.isdir(SUITE):
    print("원인: 한 묶음 도구(AI/dh-suite) 없음")
    sys.exit(2)
r = subprocess.run([sys.executable, "-X", "utf8", os.path.join(SUITE, "mksuite.py")])
if r.returncode != 0:
    sys.exit(2)
sys.exit(subprocess.run([sys.executable, "-X", "utf8", os.path.join(SUITE, "install.py")] + [a for a in sys.argv[1:] if a == "--check"]).returncode)
