"""DH 애드인 한 묶음을 이 PC 의 Civil 3D 에 설치한다.

- Civil 3D(acad.exe)가 켜져 있으면 멈춘다.
- 깔려 있던 DH.Grading.bundle · DH.Pipe.bundle 은 백업 폴더로 옮긴 뒤 지운다(관로는 이제 정지와 한 묶음 — 따로 남아 있으면 두 번 올라온다).
- 복사한 뒤 모든 파일의 지문(SHA-256)이 묶음과 같은지 확인한다.

쓰기: python -X utf8 install.py [--check]     (그 전에 mksuite.py)
끝 코드: 0 = 됨 · 1 = 지문 다름 · 2 = 못 함
"""
import hashlib
import os
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "out", "DH.Grading.bundle")
PLUG = os.path.join(os.environ.get("APPDATA", ""), "Autodesk", "ApplicationPlugins")
DST = os.path.join(PLUG, "DH.Grading.bundle")
OLD_PIPE = os.path.join(PLUG, "DH.Pipe.bundle")
BACKUP = os.path.join(os.path.dirname(HERE), "설치백업")


def sha(p):
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def files(base):
    res = {}
    for d, _, names in os.walk(base):
        for n in names:
            p = os.path.join(d, n)
            res[os.path.relpath(p, base)] = p
    return res


def compare():
    src, dst = files(SRC), files(DST) if os.path.isdir(DST) else {}
    bad = [r for r in src if r not in dst or sha(src[r]) != sha(dst[r])]
    extra = [r for r in dst if r not in src]
    return src, bad, extra


def unlock(func, path, exc):
    """읽기 전용이라 못 지운 파일 — 쓰기 가능으로 바꿔 다시."""
    import stat
    os.chmod(path, stat.S_IWRITE)
    func(path)


if not os.path.exists(os.path.join(SRC, "PackageContents.xml")):
    print("원인: 묶음 없음 → 먼저 mksuite.py")
    sys.exit(2)

if "--check" in sys.argv:
    src, bad, extra = compare()
    print(f"묶음 파일 {len(src)}개 · 다른 것 {len(bad)}개 · 설치본에만 있는 것 {len(extra)}개 · 따로 깔린 관로 묶음 {'있음(지워야 함)' if os.path.isdir(OLD_PIPE) else '없음'}")
    for r in bad[:20]:
        print("  다름:", r)
    sys.exit(1 if bad or os.path.isdir(OLD_PIPE) else 0)

out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq acad.exe"], capture_output=True, text=True, errors="replace").stdout
if "acad.exe" in out.lower():
    print("원인: Civil 3D(acad.exe)가 켜져 있음 → 닫고 다시")
    sys.exit(2)

stamp = time.strftime("%Y%m%d_%H%M")
os.makedirs(BACKUP, exist_ok=True)
for old, name in ((DST, "DH정지백업_"), (OLD_PIPE, "DH관로백업_")):
    if not os.path.isdir(old):
        continue
    bk = os.path.join(BACKUP, name + stamp)
    k = 2
    while os.path.exists(bk):
        bk = os.path.join(BACKUP, name + stamp + f"_{k}")
        k += 1
    # 따라 하기 영상(수백 MB) · 옛 템플릿 찌꺼기는 백업에서 뺀다
    shutil.copytree(old, bk, ignore=shutil.ignore_patterns("Tutorial", "template"))
    print("백업:", bk)
    shutil.rmtree(old, onexc=unlock)      # 읽기 전용 파일(옛 template 밑 .git 조각)에서 멈추지 않게
shutil.copytree(SRC, DST)
src, bad, extra = compare()
print(f"설치: {DST}")
print(f"파일 {len(src)}개 · 지문 다른 것 {len(bad)}개")
for n in ("DH.Grading.Civil.dll", "DH.Pipe.Civil.dll", os.path.join("2027", "DH.Grading.Civil.dll"), os.path.join("2027", "DH.Pipe.Civil.dll")):
    p = os.path.join(DST, "Contents", n)
    print(f"  {n} {sha(p)[:8] if os.path.exists(p) else '없음'}")
sys.exit(1 if bad else 0)
