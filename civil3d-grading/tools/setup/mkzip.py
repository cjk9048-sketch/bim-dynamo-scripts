"""EXE가 막히는 환경용 — 수동 설치 ZIP 을 만든다.

★[JACK 1204] 싸는 묶음 = DH 설계 한 묶음(정지 + 관로 + 커스텀 EPANET · suite.py). zip 이름은 새 판 알림 · 안내문과 맞춰 그대로 둔다.

  DH정지플러그인_v93.8_수동설치.zip
    ├ 설치.bat          더블클릭 한 번
    ├ 설치.ps1
    ├ 읽어보세요.txt
    └ DH.Grading.bundle/  (설치.ps1 이 제 옆에서 이 폴더를 찾는다)
"""
import io
import os
import re
import shutil
import sys
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import updloc  # noqa: E402  ★새 판 확인 위치(--update) — 묶음에만 넣는다
import suite  # noqa: E402  ★[JACK 1204] DH 설계 한 묶음(정지 + 관로 + 커스텀 EPANET)

SRC = suite.build()
STAGE = "배포/DH.Grading_설치"
SKIP_DIR = {"template", "obj", "bin", ".git", ".vs"}
SKIP_EXT = {".zip", ".log", ".tmp"}

ver = io.open("src/DH.Grading.Civil/GradingSettings.cs", encoding='utf-8-sig').read()
v = re.search(r'Version = "(v[0-9.]+)', ver).group(1)
out = "배포/DH정지플러그인_" + v + "_수동설치.zip"
# ★[1204 검토] 이 판의 옛 zip 을 먼저 지운다 — 아래 검사에서 멈춰도 관로 없는 옛 zip 이 남아 배포되지 않게
if os.path.exists(out):
    os.remove(out)

# ① 스테이징의 번들을 현재 것으로 갈아 끼운다(옛 파일이 남지 않게 지우고 새로)
dstb = os.path.join(STAGE, "DH.Grading.bundle")
if os.path.isdir(dstb):
    shutil.rmtree(dstb)
n = 0
for root, dirs, names in os.walk(SRC):
    dirs[:] = [d for d in dirs if d not in SKIP_DIR]
    for nm in names:
        if os.path.splitext(nm)[1].lower() in SKIP_EXT:
            continue
        s = os.path.join(root, nm)
        rel = os.path.relpath(s, SRC)
        d = os.path.join(dstb, rel)
        os.makedirs(os.path.dirname(d), exist_ok=True)
        shutil.copy2(s, d)
        n += 1

# ★[v109 · 설치 전 검토 중간 ②] 내장 VWorld 키 · 사내 DB 접속 정보(설치 전용 · git에 없음)가 빠지면 멈춘다 — 이 ZIP은 사내 배포만
if not os.path.isfile(os.path.join(dstb, "Contents", "dh.keys.json")):
    raise SystemExit("Contents/dh.keys.json 이 없습니다 — 수동 설치 ZIP을 만들지 않습니다")
# ★[1125 · Civil 3D 2027] 매니페스트가 2027 묶음을 가리키는데 Contents/2027 DLL이 없으면 멈춘다(빌드: dotnet build -c Release -p:CivilYear=2027)
if "./Contents/2027/DH.Grading.Civil.dll" in io.open(os.path.join(dstb, "PackageContents.xml"), encoding="utf-8-sig").read() \
        and not os.path.isfile(os.path.join(dstb, "Contents", "2027", "DH.Grading.Civil.dll")):
    raise SystemExit("Contents/2027/DH.Grading.Civil.dll 이 없습니다 — 2027 판을 빌드하세요(-p:CivilYear=2027)")
# ★[JACK 1204] 관로 · 커스텀 EPANET — 빠지거나 옛 판이면 멈춘다
_have = {os.path.relpath(os.path.join(r, nm), dstb).replace(os.sep, "/") for r, _, ns in os.walk(dstb) for nm in ns}
_pbad, pver = suite.check_pipe(dstb, _have)
if _pbad:
    raise SystemExit("관로 쪽이 빠졌거나 옛 판입니다 — 수동 설치 ZIP을 만들지 않습니다: %s" % " · ".join(_pbad))
_k = os.path.join(dstb, "Contents", "dh.keys.json")   # 스테이징 사본만 고친다(원본 그대로)
_d = updloc.merged_keys(_k, updloc.locations())
io.open(_k, "wb").write(_d)
updloc.report(_d)

# ② 읽어보세요.txt
readme = os.path.join(STAGE, "읽어보세요.txt")
io.open(readme, "w", encoding="utf-8-sig", newline="\r\n").write(
    "DH 설계(정지 · 관로) 플러그인 — 수동 설치\r\n"
    + "=" * 44 + "\r\n\r\n"   # ★[1204] 앞의 + 가 빠져 있어 «제목 + =» 가 44번 되풀이됐다
    + "버전 : 정지 " + v + " · 관로 " + pver + "\r\n"
    "들어 있는 것 : 부지정지 · 상수 관로 · 관망해석(EPANET 도킹 화면 포함 — 따로 설치할 것 없음)\r\n"
    "대상 : Autodesk Civil 3D 2026 (2026.1 업데이트 이상) · Civil 3D 2027 · Windows 64비트\r\n\r\n"
    "설치 방법\r\n"
    "  1) Civil 3D 를 <완전히> 닫습니다. (켜져 있으면 파일이 잠겨 설치가 중단됩니다)\r\n"
    "  2) 이 폴더의 '설치.bat' 을 더블클릭합니다.\r\n"
    "  3) 검은 창에 '설치 완료' 가 뜨면 끝입니다.\r\n"
    "  4) Civil 3D 를 실행하면 리본에 'DH 설계' 탭이 올라옵니다(홈 · 부지설계 · 관로설계).\r\n\r\n"
    "설치되는 곳\r\n"
    "  %APPDATA%\\Autodesk\\ApplicationPlugins\\DH.Grading.bundle\r\n"
    "  한국 좌표계 9종(사용자 사전이 없을 때만 새로 넣습니다. 이미 있으면 건드리지 않습니다)\r\n\r\n"
    "  (예전에 관로만 따로 깐 DH.Pipe.bundle 이 있으면 지웁니다 — 남으면 관로가 두 번 올라옵니다)\r\n\r\n"
    "지우려면\r\n"
    "  위 DH.Grading.bundle 폴더를 통째로 지우면 됩니다.\r\n\r\n"
    "잘 안 될 때\r\n"
    "  · '실행 중입니다' 가 뜨면 작업관리자에서 acad.exe 가 남아 있는지 보세요.\r\n"
    "  · 회사 보안정책으로 exe 가 막히면 이 ZIP 판을 쓰시면 됩니다(같은 내용입니다).\r\n"
    "  · 그래도 안 뜨면 Civil 3D 명령창에 NETLOAD 를 치고 위 폴더의\r\n"
    "    Contents\\DH.Grading.Civil.dll 을 직접 지정해 보세요.\r\n"
    "    (Civil 3D 2027 은 Contents\\2027\\DH.Grading.Civil.dll)\r\n")

# ③ zip
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    # ★[배포 점검 1123] cmd는 줄끝이 LF뿐인 .bat을 잘못 읽는다(실측: 'rshell' is not recognized → 아무것도 안 깔림) → CRLF로 맞춘다.
    #   Windows PowerShell 5.1은 BOM 없는 UTF-8 .ps1을 ANSI(CP949)로 읽어 한글이 깨진다 → BOM을 붙인다.
    _bat = io.open(os.path.join("배포", "설치.bat"), "rb").read().replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")
    try:
        _bat.decode("ascii")
    except UnicodeDecodeError:
        raise SystemExit("배포/설치.bat 에 한글(ASCII 밖 글자)이 있습니다 — cmd가 잘못 읽습니다. 영문으로만 쓰세요")
    z.writestr("설치.bat", _bat)
    _ps = io.open(os.path.join("배포", "설치.ps1"), "rb").read()
    if not _ps.startswith(b"\xef\xbb\xbf"):
        _ps = b"\xef\xbb\xbf" + _ps
    z.writestr("설치.ps1", _ps)
    z.write(readme, "읽어보세요.txt")
    for root, dirs, names in os.walk(dstb):
        for nm in names:
            p = os.path.join(root, nm)
            z.write(p, os.path.relpath(p, STAGE).replace(os.sep, "/"))

print("bundle files staged =", n)
print("zip =", out, "%.1f MB" % (os.path.getsize(out) / 1e6))
with zipfile.ZipFile(out) as z:
    for x in sorted(z.namelist()):
        print("   ", x)
