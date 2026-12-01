"""참고 도면(DWG)의 글 · 레이어를 읽는다 — 화면 없는 AutoCAD(accoreconsole)로 DXF 를 뽑아 글만 모은다.

원본은 건드리지 않는다(작업 폴더에 영문 이름 사본을 만들어 연다 — 한글 경로는 스크립트(ascii)에 못 적는다).

쓰기:  python -X utf8 tools/headless/read_dwgs.py <목록.tsv> <결과 폴더> [--max 80] [--jobs 3]
  목록.tsv = 복사 목록(종류 · 크기 · 날짜 · 원본 · 사본) — 사본을 읽는다
"""
import argparse, collections, io, os, re, shutil, subprocess, sys, time
from concurrent.futures import ThreadPoolExecutor

ap = argparse.ArgumentParser()
ap.add_argument("list")
ap.add_argument("out")
ap.add_argument("--max", type=int, default=80)
ap.add_argument("--jobs", type=int, default=3)
ap.add_argument("--kinds", default="횡단면도,가시설,포장 · 부대공,추진 · 횡단공,관 부설 · 보호공,종평면도,수량,종단면도")
ap.add_argument("--per", type=int, default=1)
a = ap.parse_args()

ACC = r"C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe"
if not os.path.exists(ACC):
    print("원인: accoreconsole 없음 —", ACC); sys.exit(2)
work = os.path.join(os.environ.get("TEMP", "."), "dhpipe-read", time.strftime("%m%d_%H%M%S"))
os.makedirs(work, exist_ok=True)
os.makedirs(a.out, exist_ok=True)

rows = []
for line in io.open(a.list, encoding="utf-8-sig"):
    p = line.rstrip("\n").split("\t")
    if len(p) < 5 or p[0] in ("종류", "실패"): continue
    rows.append((p[0], int(p[1]), p[2], p[4]))
kinds = [k.strip() for k in a.kinds.split(",")]
groups = collections.defaultdict(list)
for k, size, date, path in rows:
    if k not in kinds or size > 8_000_000: continue
    proj = os.path.basename(os.path.dirname(os.path.dirname(path)))
    groups[(k, proj)].append((size, date, path))
picked = []
for k in kinds:                                            # 종류를 돌아가며 과업마다 한두 장
    for (kk, proj), lst in sorted(groups.items()):
        if kk != k: continue
        lst.sort(key=lambda r: r[1], reverse=True)
        for size, date, path in lst[:a.per]: picked.append((k, proj, path))
# 종류가 고루 들어가게 번갈아 뽑아 --max 까지
by = collections.defaultdict(list)
for r in picked: by[r[0]].append(r)
final = []
while len(final) < a.max and any(by.values()):
    for k in kinds:
        if by[k] and len(final) < a.max: final.append(by[k].pop(0))
print(f"읽을 도면 {len(final)}장 · 작업 폴더 {work}")


def texts_of(dxf_path):
    raw = open(dxf_path, "rb").read()
    try: s = raw.decode("utf-8")
    except UnicodeDecodeError: s = raw.decode("cp949", "replace")
    lines = s.replace("\r\n", "\n").split("\n")
    texts, layers = [], collections.Counter()
    ent, cur, lay = None, [], ""
    def flush():
        if ent in ("TEXT", "MTEXT", "ATTRIB", "ATTDEF") and cur:
            t = "".join(cur)
            t = re.sub(r"\\[fFHhCcTtQqWwAaLlOoKk][^;]*;|\\[PpNn~]|[{}]|%%[uUoOcCdDpP]", " ", t)
            t = re.sub(r"\s+", " ", t).strip()
            if t: texts.append((lay, t))
    for i in range(0, len(lines) - 1, 2):
        code, val = lines[i].strip(), lines[i + 1]
        if code == "0":
            flush(); ent, cur, lay = val.strip(), [], ""
        elif code == "8": lay = val.strip(); layers[lay] += 1
        elif code in ("1", "3") and ent in ("TEXT", "MTEXT", "ATTRIB", "ATTDEF"):
            if code == "3": cur.insert(len(cur), val)
            else: cur.append(val)
    flush()
    return texts, layers


def one(job):
    i, (k, proj, path) = job
    d = os.path.join(work, f"j{i:03d}")
    os.makedirs(os.path.join(d, "iso"), exist_ok=True)
    dwg, dxf, scr = os.path.join(d, "in.dwg"), os.path.join(d, "out.dxf"), os.path.join(d, "run.scr")
    try: shutil.copyfile(path, dwg)
    except OSError as ex: return (k, proj, path, None, f"사본 실패 {ex}")
    with open(scr, "w", encoding="ascii") as f:
        f.write("FILEDIA\n0\n_.DXFOUT\n\"" + dxf + "\"\n16\n_.QUIT\n_Y\n")
    env = dict(os.environ)
    env["TEMP"] = env["TMP"] = d
    try:
        subprocess.run([ACC, "/i", dwg, "/s", scr, "/isolate", f"dhread{i % a.jobs}", os.path.join(d, "iso"), "/l", "ko-KR"],
                       stdin=subprocess.DEVNULL, capture_output=True, timeout=180, env=env, cwd=d)
    except subprocess.TimeoutExpired:
        return (k, proj, path, None, "시간 넘김")
    if not os.path.exists(dxf): return (k, proj, path, None, "DXF 안 나옴")
    try: texts, layers = texts_of(dxf)
    except Exception as ex: return (k, proj, path, None, f"읽기 실패 {ex}")
    finally:
        try: os.remove(dxf); os.remove(dwg)
        except OSError: pass
    return (k, proj, path, (texts, layers), "")


ok = 0
index = []
with ThreadPoolExecutor(a.jobs) as ex:
    for k, proj, path, res, why in ex.map(one, list(enumerate(final))):
        name = os.path.splitext(os.path.basename(path))[0]
        if res is None:
            index.append(f"실패\t{k}\t{proj}\t{name}\t{why}")
            continue
        texts, layers = res
        ok += 1
        safe = re.sub(r'[\\/:*?"<>|]', "_", f"{k}__{proj}__{name}")[:150]
        with io.open(os.path.join(a.out, safe + ".txt"), "w", encoding="utf-8-sig") as f:
            f.write(f"# {path}\n# 종류 {k} · 과업 {proj} · 글 {len(texts)} · 레이어 {len(layers)}\n\n## 레이어(객체 수)\n")
            for l, n in layers.most_common(80): f.write(f"{n}\t{l}\n")
            f.write("\n## 글(겹침 뺌 · 나온 횟수)\n")
            for (l, t), n in collections.Counter(texts).most_common(1500): f.write(f"{n}\t{l}\t{t}\n")
        index.append(f"읽음\t{k}\t{proj}\t{name}\t글 {len(texts)} · 레이어 {len(layers)}")
io.open(os.path.join(a.out, "_색인.tsv"), "w", encoding="utf-8-sig").write("\n".join(index) + "\n")
print(f"읽음 {ok} · 실패 {len(final) - ok} → {a.out}")
