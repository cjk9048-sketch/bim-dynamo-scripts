"""참고 수량산출서(엑셀)의 시트 이름 · 글 · 산식을 읽는다 — 원본은 읽기만.

쓰기:  python -X utf8 tools/headless/read_qty_books.py <목록.tsv> <결과 폴더> [--rows 250] [--sheets 60]
  목록.tsv = 복사 목록(종류 · 크기 · 날짜 · 원본 · 사본) — 사본을 읽는다
결과: 책마다 한 파일(시트 · 글 · 산식 보기) + _모음.txt(여러 책에 나온 시트 이름 · 용어 · 단위 · 산식 꼴)
"""
import argparse, collections, io, os, re, sys, warnings

warnings.filterwarnings("ignore")
ap = argparse.ArgumentParser()
ap.add_argument("list")
ap.add_argument("out")
ap.add_argument("--rows", type=int, default=250)
ap.add_argument("--sheets", type=int, default=60)
ap.add_argument("--maxmb", type=float, default=25)
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)

books = []
for line in io.open(a.list, encoding="utf-8-sig"):
    p = line.rstrip("\n").split("\t")
    if len(p) >= 5 and p[0] not in ("종류", "실패"): books.append((int(p[1]), p[4]))


def read_xlsx(path):
    import openpyxl
    wb = openpyxl.load_workbook(path, read_only=True, data_only=False)
    for ws in wb.worksheets[:a.sheets]:
        cells = []
        for r, row in enumerate(ws.iter_rows(max_row=a.rows, max_col=40, values_only=True)):
            for c, v in enumerate(row):
                if v is not None and v != "": cells.append((r, c, v))
        yield ws.title, cells
    wb.close()


def read_xls(path):
    import xlrd
    wb = xlrd.open_workbook(path, on_demand=True)
    for name in wb.sheet_names()[:a.sheets]:
        sh = wb.sheet_by_name(name)
        cells = []
        for r in range(min(sh.nrows, a.rows)):
            for c in range(min(sh.ncols, 40)):
                v = sh.cell_value(r, c)
                if v != "": cells.append((r, c, v))
        yield name, cells
        wb.unload_sheet(name)


def norm(t):
    return re.sub(r"\s+", "", str(t))


sheet_df, term_df, unit_df, form_df = collections.Counter(), collections.Counter(), collections.Counter(), collections.Counter()
UNIT = re.compile(r"^(m|M|㎡|㎥|m2|m3|M2|M3|개|개소|EA|ea|조|본|ton|TON|톤|kg|KG|식|공|매|㎏|㎞|km|L|ℓ|줄|회|일|인|대|m²|m³)$")
ok = fail = 0
index = []
for size, path in books:
    name = os.path.basename(path)
    proj = os.path.basename(os.path.dirname(os.path.dirname(path)))
    if size > a.maxmb * 1e6:
        index.append(f"건너뜀\t{proj}\t{name}\t{size / 1e6:.0f} MB"); continue
    try:
        ext = os.path.splitext(path)[1].lower()
        sheets = list(read_xls(path) if ext == ".xls" else read_xlsx(path))
    except Exception as ex:
        fail += 1
        index.append(f"실패\t{proj}\t{name}\t{type(ex).__name__}: {str(ex)[:80]}"); continue
    ok += 1
    s_names, terms, units, forms, out = set(), set(), set(), set(), []
    for title, cells in sheets:
        s_names.add(norm(re.sub(r"[0-9()\-_.]+", "#", title)))
        texts, fx, calc = [], [], []
        for r, c, v in cells:
            if isinstance(v, str):
                t = v.strip()
                if t.startswith("="):
                    fx.append(t)
                    forms.add(re.sub(r"[A-Z]{1,2}\$?[0-9]+", "셀", re.sub(r"[0-9.]+", "#", t))[:60])
                    continue
                n = norm(t)
                if UNIT.match(n): units.add(n); continue
                if re.search(r"[가-힣]", n) and 2 <= len(n) <= 28:
                    terms.add(re.sub(r"[0-9.,]+", "#", n)); texts.append(t.replace("\n", " "))
                # 글로 적은 산식(예: «(1.2+2.4)/2*1.5»)
                if re.fullmatch(r"[0-9.+\-*/×÷()\[\]{}\s=xX,㎡㎥mM%π]+", t) and re.search(r"[+\-*/×]", t) and len(t) >= 5: calc.append(t)
        out.append(f"\n## 시트 «{title}» — 칸 {len(cells)} · 글 {len(texts)} · 산식 {len(fx)} · 글 산식 {len(calc)}")
        seen = []
        for t in texts:
            if t not in seen: seen.append(t)
            if len(seen) >= 120: break
        out.append(" | ".join(seen))
        if fx: out.append("산식 보기: " + " ‖ ".join(fx[:8]))
        if calc: out.append("글 산식 보기: " + " ‖ ".join(calc[:8]))
    for x in s_names: sheet_df[x] += 1
    for x in terms: term_df[x] += 1
    for x in units: unit_df[x] += 1
    for x in forms: form_df[x] += 1
    safe = re.sub(r'[\\/:*?"<>|]', "_", f"{proj}__{os.path.splitext(name)[0]}")[:150]
    io.open(os.path.join(a.out, safe + ".txt"), "w", encoding="utf-8-sig").write(f"# {path}\n# 과업 {proj} · 시트 {len(sheets)}\n" + "\n".join(out) + "\n")
    index.append(f"읽음\t{proj}\t{name}\t시트 {len(sheets)}")

io.open(os.path.join(a.out, "_색인.tsv"), "w", encoding="utf-8-sig").write("\n".join(index) + "\n")
with io.open(os.path.join(a.out, "_모음.txt"), "w", encoding="utf-8-sig") as f:
    f.write(f"읽은 책 {ok} · 실패 {fail}\n\n=== 시트 이름(나온 책 수)\n" + " · ".join(f"{t}({n})" for t, n in sheet_df.most_common(250) if n >= 2))
    f.write("\n\n=== 용어(나온 책 수)\n" + " · ".join(f"{t}({n})" for t, n in term_df.most_common(900) if n >= 3))
    f.write("\n\n=== 단위(나온 책 수)\n" + " · ".join(f"{t}({n})" for t, n in unit_df.most_common(60)))
    f.write("\n\n=== 산식 꼴(나온 책 수)\n" + "\n".join(f"{n}\t{t}" for t, n in form_df.most_common(120) if n >= 2) + "\n")
print(f"읽음 {ok} · 실패 {fail} · 건너뜀 {len(books) - ok - fail} → {a.out}")
