# -*- coding: utf-8 -*-
"""다른 AI 에게 맡길 코드 검토 묶음을 만든다(JACK 1209 «코드점검할 수 있게 파일로 만들어줘 — 다른 AI 한테 검토시킬 거야»).

쓰는 법:  python -X utf8 tools/review/mkreview.py <내보낼 폴더>
만드는 것:
  - 구획마다 글 파일 하나(01_ ~ 10_) — 파일마다 머리줄 «===== 파일: 경로 (N줄) =====» · 줄마다 «  123| 코드»(검토 의견에 줄 번호를 달 수 있게)
  - 소스.zip — 소스 폴더째(bin · obj 뺌)
  - 목차.txt — 구획 · 파일 · 줄 수 · 크기
검토 요청서(00_검토요청서.md) · 수정표는 사람이 쓴 것을 같은 폴더에 둔다(이 도구는 건드리지 않음).
"""
import os
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))   # civil3d-pipe
SRC = os.path.join(ROOT, "src")
GUI = os.path.join(ROOT, "epanet-gui", "src", "epanet2w")
# 부지정지(civil3d-grading) 저장소에서 «파일 연결»로 빌드에 넣는 파일 — 검토 범위 밖이지만 없으면 빌드가 안 되고 형을 못 찾으므로 참고로 싣는다
GRADING = os.path.join(os.path.dirname(ROOT), "civil3d-grading", "src")
LINKED = [
    "DH.Grading.Core/Strata.cs", "DH.Grading.Core/StrataInput.cs", "DH.Grading.Core/SheetBookRules.cs", "DH.Grading.Core/KoreaTm.cs",
    "DH.Grading.Civil/DhBrand.cs", "DH.Grading.Civil/DhDock.cs", "DH.Grading.Civil/DockClose.cs", "DH.Grading.Civil/BusyPopup.cs",
    "DH.Grading.Civil/ModalWatch.cs", "DH.Grading.Civil/DhHome.cs", "DH.Grading.Civil/SheetBook/FrameLibrary.cs", "DH.Grading.Civil/BundleContents.cs",
]


def cs_files(rel_dir, recurse=True, include=None, exclude=None):
    base = os.path.join(SRC, rel_dir)
    out = []
    for dp, dn, fn in os.walk(base):
        dn[:] = [d for d in dn if d not in ("bin", "obj")]
        if not recurse and dp != base:
            continue
        for f in sorted(fn):
            if not f.endswith(".cs"):
                continue
            p = os.path.join(dp, f)
            rel = os.path.relpath(p, SRC).replace("\\", "/")
            if include and not any(i(rel) for i in include):
                continue
            if exclude and any(e(rel) for e in exclude):
                continue
            out.append(p)
    return sorted(out)


def starts(*prefixes):
    return lambda rel: any(rel.startswith(p) for p in prefixes)


def name_has(*parts):
    return lambda rel: any(p in os.path.basename(rel) for p in parts)


HYDRO = "DH.Pipe.Civil/Hydro/"
LINK = ("EpaDock", "EpaNodeDots", "DesignLink", "PumpBlocks")
STUDIO = ("HydroStudio", "HydroOps", "HydroLayerAsk", "HydroNeeds", "NetPick", "HydroDem", "HydroGeo", "GlServer", "HydroWindow", "HydroBlink")


def is_link(rel):
    b = os.path.basename(rel)
    return (rel.startswith(HYDRO) and b.startswith(LINK)) or b.startswith("PipeCommands.EpaDock")


def is_studio(rel):
    return rel.startswith(HYDRO) and os.path.basename(rel).startswith(STUDIO)


PARTS = [
    ("01_엔진_관망정리_INP", "계산 엔진 — 관망 정리 · 자동 보정 · INP 쓰기/읽기 · 결과 파일 · SHP 줄 맞추기 · 경제성",
     lambda: cs_files("DH.Pipe.Core/Hydro", include=[lambda r: "/Diag/" not in r])),
    ("02_엔진_관망진단", "계산 엔진 — 관망 진단(구역 · 누수 · 수리 · 수압관리 · 수질 · 시설 · 종합)",
     lambda: cs_files("DH.Pipe.Core/Hydro/Diag")),
    ("03_엔진_관로설계", "계산 엔진 — 단면 · 수량 · 종단 · 도면화 · 기하 · 내보내기",
     lambda: cs_files("DH.Pipe.Core", exclude=[starts("DH.Pipe.Core/Hydro/")])),
    ("04_캐드_EPANET_양방향연동", "Civil — 캐드 ↔ 커스텀 EPANET 실시간 양방향 연동(가장 위험한 곳)",
     lambda: cs_files("DH.Pipe.Civil", include=[is_link], exclude=[name_has("SelfTest")])),
    ("05_캐드_관망해석작성기", "Civil — 관망해석 작성기(불러오기 → 검증 · 보정 → 지반고 → 수요 → INP → 진단 화면) · 도면 저장",
     lambda: cs_files("DH.Pipe.Civil", include=[is_studio])),
    ("06_캐드_EPANET모드_도우미", "Civil — EPANET 모드 · 캐드 안 EPANET 창들 · 해석 도우미(32비트)",
     lambda: cs_files("DH.Pipe.Civil", include=[lambda r: r.startswith(HYDRO) or os.path.basename(r) == "PipeCommands.Epa.cs"],
                      exclude=[is_link, is_studio]) + cs_files("DH.Pipe.Epanet")),
    ("07_캐드_설계본체_명령", "Civil — 관로 설계 명령 · 노선 · 종단 · 지반 · 앱 시작 · 설정",
     lambda: cs_files("DH.Pipe.Civil", include=[starts("DH.Pipe.Civil/Commands/", "DH.Pipe.Civil/Ops/", "DH.Pipe.Civil/Profile/"),
                                                lambda r: r.count("/") == 1 and not os.path.basename(r).startswith("SelfTest")],
                      exclude=[lambda r: os.path.basename(r).startswith("PipeCommands.Epa")])),
    ("08_캐드_설계본체_창_도면화", "Civil — 도킹 창 · 터파기 창 · 도면화(배치 탭) · 가져오기 · 화면 공통",
     lambda: cs_files("DH.Pipe.Civil", include=[lambda r: r.count("/") >= 2 and not r.startswith(("DH.Pipe.Civil/Hydro/", "DH.Pipe.Civil/Commands/", "DH.Pipe.Civil/Ops/", "DH.Pipe.Civil/Profile/"))])),
    ("09_커스텀EPANET_연동통로_파스칼", "커스텀 EPANET(원본 EPANET 2.2 화면 → Lazarus) 가운데 DH 가 고친 파일 — 연동 통로 DhLink.pas 와 그것을 부르는 화면",
     lambda: [os.path.join(GUI, f) for f in ("DhLink.pas", "Fmain.pas", "Fmap.pas", "Fbrowser.pas", "Fovmap.pas", "Fsimul.pas") if os.path.exists(os.path.join(GUI, f))]),
    ("10_시험", "시험 — 엔진 시험(xUnit) · 캐드 화면 없는 자가 시험(SelfTest)",
     lambda: cs_files("DH.Pipe.Core.Tests") + cs_files("DH.Pipe.Civil", include=[name_has("SelfTest")])),
    ("11_참고_부지정지_연결파일", "참고(검토 범위 밖) — 부지정지 저장소에서 파일 연결로 빌드에 넣는 것(지층 모델 · 좌표 변환 · 도킹 창 공통 · 도곽)",
     lambda: [p for p in (os.path.join(GRADING, f) for f in LINKED) if os.path.exists(p)]),
]


def rel_of(p):
    if os.path.abspath(p).startswith(os.path.abspath(GRADING)):
        return "연결파일/" + os.path.relpath(p, GRADING).replace("\\", "/")
    return os.path.relpath(p, ROOT).replace("\\", "/")


def read_text(p):
    raw = open(p, "rb").read()
    for enc in ("utf-8-sig", "cp949", "latin-1"):
        try:
            return raw.decode(enc)
        except UnicodeDecodeError:
            continue
    return raw.decode("utf-8", "replace")


def main():
    if len(sys.argv) < 2:
        print("쓰는 법: python -X utf8 tools/review/mkreview.py <내보낼 폴더>")
        sys.exit(2)
    out = os.path.abspath(sys.argv[1])
    os.makedirs(out, exist_ok=True)
    seen = {}
    toc = []
    for name, title, pick in PARTS:
        files = pick()
        lines_total = 0
        buf = [f"# {name} — {title}\n# 줄 앞 숫자 = 원본 파일의 줄 번호(검토 의견에 «파일:줄»로 적어 주세요)\n"]
        for p in files:
            r = rel_of(p)
            if r in seen:
                print(f"겹침: {r} — {seen[r]} 와 {name}")
                sys.exit(1)
            seen[r] = name
            text = read_text(p).replace("\r\n", "\n").split("\n")
            if text and text[-1] == "":
                text.pop()
            buf.append(f"\n===== 파일: {r} ({len(text)}줄) =====\n")
            w = len(str(len(text)))
            buf.extend(f"{i + 1:>{w}}| {t}\n" for i, t in enumerate(text))
            lines_total += len(text)
            toc.append((name, r, len(text)))
        body = "".join(buf)
        with open(os.path.join(out, name + ".txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write(body)
        print(f"{name}: 파일 {len(files)}개 · {lines_total:,}줄 · {len(body.encode('utf-8')) / 1024:,.0f} KB")
    # 빠진 C# 파일이 없는지
    every = cs_files("DH.Pipe.Core") + cs_files("DH.Pipe.Civil") + cs_files("DH.Pipe.Core.Tests") + cs_files("DH.Pipe.Epanet")
    missing = [rel_of(p) for p in every if rel_of(p) not in seen]
    if missing:
        print("구획에 안 든 파일:", missing)
        sys.exit(1)
    with open(os.path.join(out, "목차.txt"), "w", encoding="utf-8", newline="\n") as f:
        cur = None
        for name, r, n in toc:
            if name != cur:
                f.write(f"\n[{name}]\n")
                cur = name
            f.write(f"  {r}  ({n:,}줄)\n")
    zpath = os.path.join(out, "소스.zip")
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED) as z:
        for base in (SRC, os.path.join(ROOT, "epanet-gui", "src")):
            for dp, dn, fn in os.walk(base):
                dn[:] = [d for d in dn if d not in ("bin", "obj", "lib", "backup")]
                for f in fn:
                    if f.endswith((".cs", ".csproj", ".sln", ".pas", ".lfm", ".lpi", ".lpr", ".inc", ".props", ".targets", ".json", ".xml", ".md")):
                        p = os.path.join(dp, f)
                        z.write(p, rel_of(p))
        for f in LINKED:
            p = os.path.join(GRADING, f)
            if os.path.exists(p):
                z.write(p, rel_of(p))
        for extra in ("README.md", os.path.join("epanet-gui", "README.md")):
            p = os.path.join(ROOT, extra)
            if os.path.exists(p):
                z.write(p, rel_of(p))
    print(f"소스.zip {os.path.getsize(zpath) / 1024 / 1024:.1f} MB")


if __name__ == "__main__":
    main()
