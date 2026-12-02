# -*- coding: utf-8 -*-
"""
큰 클래스 파일을 기능별 partial 파일로 나눈다(글자 그대로 옮기기만 한다 — 동작은 안 바뀐다).

쓰는 법:  python -X utf8 tools/split_partial.py <파일> <규칙 이름>

규칙: 클래스 몸통의 맨 바깥 줄(들여쓰기 4칸)에서 시작하는 것을 «조각» 하나로 본다(바로 위의 주석 · 속성 줄은 그 조각에 딸린다).
조각마다 이름(함수 · 필드 · 안쪽 형식) 또는 명령 이름([CommandMethod("…", "이름")])으로 묶음을 정하고, 묶음마다 «원본.묶음.cs» 로 쓴다.
묶음이 안 정해진 조각은 원본에 남는다.
"""
import io, re, sys, os

RULES = {
    "ops": {
        "Profile": "MakeProfile ReplacePvis AutoViewSpot SetProfileRef ViewSheets SheetViews ProfileViews ProfileSheetRanges PlanRule PlanBandMm PiecePolygons AutoHScale "
                   "SheetElev SplitByRelief ProfileSpaceMm LabelsOffForTest LabelStems LabelTopMm ScaleOverMm SpanRowsMm LabelRoomMm MakeViews ProfileSheetSetFromViews "
                   "FixVerticalBend EraseProfileView ProfileViewExtents DrawProfileSheet DrawProfileSheetSet".split(),
        "Route": "CreateRoute StyleOrNew NoLabelSet SnapToBreak SetMethod SetRun".split(),
        "Appt": "ApptColor ApptTag ApptRing MakeGuide".split(),
        "Output": "DrawXsec ExportXlsx WriteXlsx Make3D".split(),
        "Marks": "LastLabels HarvestLabelMoves ExistKind AddExisting ExistSummary DrawMarks".split(),
    },
    "commands": {
        "Ground": "DHPIPESURF DHPIPEGRADING DHPIPESTRATA DHPIPEBOREPICK DHPIPEBORE".split(),
        "Obst": "DHPIPEOBSTSHP DHPIPEOBSTDRAW DHPIPEOBST DHPIPEOBSTSEL DHPIPEOBSTDEL".split(),
        "Route": "DHPIPEROUTE DHPIPERUN DHPIPEZONE DHPIPEFEAT DHPIPEDRAW DHPIPESNAP DHPIPEBEND DHPIPEROUTEDEL DHPIPECLEAN DHPIPEVTX DHPIPETEE DHPIPETEEDEL "
                 "DHPIPEAPPT DHPIPEAPPTDEL DHPIPESTA DHPIPEMARKS DHPIPELABELRESET DHPIPEPICK DHPIPEGUIDE".split(),
        "Profile": "DHPIPEPROFMARKS DHPIPEPROFILE DHPIPEPROFPLACE DHPIPEBENDGO DHPIPEBENDFIX DHPIPECHECK DHPIPEPROFSHEET".split(),
        "Trench": "DHPIPEMETHOD DHPIPEMETHODDEL DHPIPEXSEC DHPIPEQTY DHPIPE3D".split(),
        "Sheet": "DHPIPESHEETDECO DHPIPESHEETDECO2 DHPIPESHEET DHPIPESHEETDEL DHPIPEFRAME".split(),
    },
}
RULES["panel"] = {
    "Ui": "Lab Head Txt Pick DnPick Row Btns Scroll A DelRow ClearAll B Card Status Send D HookDemo PipeCommands_Say".split(),
    "Bend": "ProfBendView PickBend SelBendArgs BendRowView _bendRows".split(),
    "Profile": "ScaleStale BreakArg _scaleBtn _scaleBlink _scaleStale".split(),
    "Sheet": "SheetFields SheetCard ReadSheet SaveSheet FillSheet".split(),
    "Std": "StdFields StdCard Get Put ApplyStd FillStd SaveBaseSurface XstdFields ParFields ParAll".split(),
    "Trench": "EditTrench EditTable ShowSection Go".split(),
    "Data": "Refresh Gather Fill".split(),
    "Obst": "PickShp SetShp ObstShape".split(),
}
TITLES = {
    "Profile": "종단 — 만들기 · 축척 · 종단뷰 · 종단도면", "Route": "노선 — 만들기 · 관 · 구간", "Appt": "밸브 · 소화전", "Output": "횡단면도 · 수량 · 3D 모형",
    "Marks": "평면 표시 · 라벨 · 현황 시설", "Ui": "화면 부품(이름표 · 칸 · 단추 · 카드) · 명령 보내기", "Bend": "곡관 목록",
    "Std": "기준값 · 매개변수 읽고 쓰기", "Data": "도면에서 자료 모으기 · 창 채우기", "Ground": "원지반 · 지층", "Obst": "지장물", "Trench": "터파기 구간 · 횡단면도 · 수량", "Sheet": "도면화(배치탭)",
}

def main():
    path, rule = sys.argv[1], RULES[sys.argv[2]]
    raw = io.open(path, "rb").read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    text = raw.decode("utf-8-sig")
    crlf = "\r\n" in text
    lines = text.replace("\r\n", "\n").split("\n")

    # 클래스 선언 줄(들여쓰기 0 · class) → 그다음 «{» 줄이 몸통의 시작 · 마지막 «}»(들여쓰기 0)이 끝
    ci = next(i for i, l in enumerate(lines) if re.match(r"^(public|internal)\s+(static\s+|sealed\s+)*(partial\s+)?class\s+\w+", l))
    bi = next(i for i in range(ci, len(lines)) if lines[i].strip() == "{")
    # 클래스의 끝 = 몸통이 시작한 뒤 처음 나오는 들여쓰기 0 의 «}»(한 파일에 다른 형식이 더 있어도 그 클래스만 나눈다)
    ei = next(i for i in range(bi + 1, len(lines)) if lines[i] == "}")
    if "partial" not in lines[ci]:
        lines[ci] = re.sub(r"\bclass\b", "partial class", lines[ci], count=1)
    head = lines[:bi + 1]
    body = lines[bi + 1:ei]

    def is_start(l):
        if not l.startswith("    ") or l.startswith("     "):
            return False
        t = l[4:]
        return not t.startswith(("///", "//", "[", "{", "}", ")", ".", "+", "?", ":", "&&", "||", "=>", ","))

    def is_lead(l):
        return l.startswith("    ") and not l.startswith("     ") and l[4:].startswith(("///", "//", "["))

    starts = [i for i, l in enumerate(body) if is_start(l)]
    chunks = []          # (첫 줄, 끝 줄(밖), 시작 줄)
    for n, st in enumerate(starts):
        a = st
        while a > 0 and is_lead(body[a - 1]):
            a -= 1
        chunks.append([a, None, st])
    for n in range(len(chunks)):
        chunks[n][1] = chunks[n + 1][0] if n + 1 < len(chunks) else len(body)
    pre = body[:chunks[0][0]] if chunks else body

    by_name = {name: g for g, names in rule.items() for name in names}

    def group_of(a, b, st):
        seg = "\n".join(body[a:b])
        m = re.search(r'\[CommandMethod\("[^"]*",\s*"(\w+)"', "\n".join(body[a:st + 1]))
        if m and m.group(1) in by_name:
            return by_name[m.group(1)]
        sig = body[st]
        for name in re.findall(r"[A-Za-z_]\w*", sig.split("=>")[0].split("=")[0]):
            if name in by_name:
                # 이름이 선언의 이름 자리(괄호 · 세미콜론 · 등호 바로 앞)에 올 때만
                if re.search(r"\b" + re.escape(name) + r"\s*(\(|;|=|$|<)", sig):
                    return by_name[name]
        return None

    keep, out = list(pre), {}
    for a, b, st in chunks:
        g = group_of(a, b, st)
        (out.setdefault(g, []) if g else keep).extend(body[a:b])

    usings = [l for l in lines[:ci] if l.startswith("using ") or l.startswith("namespace ")]
    ns = next(l for l in lines[:ci] if l.startswith("namespace "))
    us = [l for l in lines[:ci] if l.startswith("using ")]
    base = os.path.splitext(path)[0]
    nl = "\r\n" if crlf else "\n"

    def write(p, ls):
        s = nl.join(ls)
        if not s.endswith(nl):
            s += nl
        io.open(p, "wb").write((b"\xef\xbb\xbf" if bom else b"") + s.encode("utf-8"))

    for g, ls in out.items():
        while ls and ls[-1].strip() == "":
            ls.pop()
        cls = os.path.basename(base)
        part = us + ["", ns, "", "// " + cls + " 의 한 부분: " + TITLES.get(g, g), lines[ci], "{"] + ls + ["}"]
        write(base + "." + g + ".cs", part)
        print(f"{os.path.basename(base)}.{g}.cs  {len(ls)} 줄")
    while keep and keep[-1].strip() == "":
        keep.pop()
    write(path, head + keep + lines[ei:])
    print(f"{os.path.basename(path)}  {len(head) + len(keep) + 1} 줄(남은 것)")

if __name__ == "__main__":
    main()
