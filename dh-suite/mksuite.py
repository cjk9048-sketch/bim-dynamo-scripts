"""DH 애드인 한 묶음 — 부지정지(DH.Grading)와 관로(DH.Pipe)를 «하나의 애드인 묶음»으로 조립한다.

★[JACK 1203 «부지정지랑 관로 애드인을 1개로 합치자 — 하나의 설치 파일이고 하나의 애드인인데 지금처럼 부지정지 · 관로가 동시에 설치되게»]
  묶음 폴더 하나(DH.Grading.bundle — 설치 프로그램 · 새 판 알림 · 코드가 이 이름을 쓴다) 안에 두 DLL 을 같이 두고,
  매니페스트(PackageContents.xml) 하나에 두 애드인을 함께 적는다 → Civil 3D 가 켜질 때 «DH 정지» · «DH 관로» 탭이 같이 올라온다.
  두 묶음의 Contents 에서 이름이 같은 파일(공통 DLL · 도곽 · 키 파일)은 내용이 같아야 한다 — 다르면 멈춘다.

쓰기: python -X utf8 mksuite.py      (그 전에 두 애드인을 Release 로 빌드 · 각자의 pkg.py)
결과: out/DH.Grading.bundle
"""
import hashlib
import os
import re
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
AI = os.path.dirname(HERE)
G = os.path.join(AI, "civil3d-grading", "src", "DH.Grading.Civil", "DH.Grading.bundle")
P = os.path.join(AI, "civil3d-pipe", "src", "DH.Pipe.Civil", "DH.Pipe.bundle")
OUT = os.path.join(HERE, "out", "DH.Grading.bundle")
SKIP_DIR = {"template", "obj", "bin", ".git", ".vs"}
SKIP_EXT = {".zip", ".log", ".tmp"}


def sha(p):
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def files(base):
    res = {}
    for d, ds, names in os.walk(os.path.join(base, "Contents")):
        ds[:] = [x for x in ds if x not in SKIP_DIR]
        for n in names:
            if os.path.splitext(n)[1].lower() in SKIP_EXT:
                continue
            p = os.path.join(d, n)
            res[os.path.relpath(p, base)] = p
    return res


for base, must in ((G, "DH.Grading.Civil.dll"), (P, "DH.Pipe.Civil.dll")):
    for sub in ("", "2027"):
        if not os.path.exists(os.path.join(base, "Contents", sub, must)):
            print(f"원인: {os.path.join(base, 'Contents', sub, must)} 없음 → 먼저 Release 빌드(2026 · 2027)")
            sys.exit(2)

g, p = files(G), files(P)
clash = [r for r in p if r in g and sha(p[r]) != sha(g[r])]
if clash:
    print("원인: 두 묶음에 이름은 같은데 내용이 다른 파일 → 공통 DLL 의 판을 맞출 것")
    for r in clash:
        print("  ", r)
    sys.exit(2)

if os.path.isdir(OUT):
    shutil.rmtree(OUT)
for rel, src in list(g.items()) + [(r, s) for r, s in p.items() if r not in g]:
    dst = os.path.join(OUT, rel)
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(src, dst)

# 매니페스트: 부지정지의 것에 관로의 ComponentEntry 를 판(2026 · 2027)마다 끼운다
gx = open(os.path.join(G, "PackageContents.xml"), encoding="utf-8-sig").read()
px = open(os.path.join(P, "PackageContents.xml"), encoding="utf-8-sig").read()
entries = re.findall(r"[ \t]*<ComponentEntry AppName=\"DH\.Pipe\".*?</ComponentEntry>[ \t]*\r?\n", px, flags=re.S)
if len(entries) != 2:
    print(f"원인: 관로 매니페스트의 ComponentEntry 가 {len(entries)}개(2개여야 함)")
    sys.exit(2)
parts = gx.split("</Components>")
if len(parts) != 3:
    print(f"원인: 부지정지 매니페스트의 Components 가 {len(parts) - 1}개(2개여야 함)")
    sys.exit(2)
merged = parts[0].rstrip(" \t") + entries[0] + "  </Components>" + parts[1].rstrip(" \t") + entries[1] + "  </Components>" + parts[2]
gver = re.search(r'AppVersion="([0-9.]+)"', gx).group(1)
pver = re.search(r'AppVersion="([0-9.]+)"', px).group(1)
merged, n1 = re.subn(r'Name="DH 정지\(절성토\)"', 'Name="DH 정지 · 관로"', merged, count=1)
merged, n2 = re.subn(r'Description="[^"]*"', f'Description="DH 정지 {gver} + DH 관로 {pver} — 부지 정지 · 상수 관로 설계"', merged, count=1)
if n1 != 1 or n2 != 1:
    print("원인: 매니페스트의 이름 · 설명 줄을 못 찾음")
    sys.exit(2)
open(os.path.join(OUT, "PackageContents.xml"), "w", encoding="utf-8-sig", newline="").write(merged)
import xml.dom.minidom  # noqa: E402
doc = xml.dom.minidom.parse(os.path.join(OUT, "PackageContents.xml"))
mods = [e.getAttribute("ModuleName") for e in doc.getElementsByTagName("ComponentEntry")]
total = sum(os.path.getsize(os.path.join(d, n)) for d, _, ns in os.walk(OUT) for n in ns)
print(f"묶음: 정지 {gver} + 관로 {pver} · 파일 {len(g) + len([r for r in p if r not in g]) + 1}개 · {total / 1e6:.0f} MB → {OUT}")
print("  올리는 모듈:", ", ".join(mods))
