using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>
/// 기본 양식 모음 — 참고 과업들의 횡단면도 토적표를 본뜬 것(양식마다 어느 과업 꼴인지는 설명에).
/// 양식은 «줄 = 칸 목록»을 짧게 적는 도우미로 만든다.
/// </summary>
public static class TableBook
{
    private static TableCellDef T(string text, int rs = 1, int cs = 1) => new() { Text = text, RowSpan = rs, ColSpan = cs };
    private static TableCellDef V(string key, string unit = "", string zero = "0.00", int cs = 1) => new() { Key = key, Unit = unit, Zero = zero, Digits = 2, ColSpan = cs };
    private static TableCellDef F(string formula, string unit = "", int cs = 1) => new() { Formula = formula, Unit = unit, Zero = "0.00", Digits = 2, ColSpan = cs };
    private static TableCellDef E() => new();

    public static List<(string Name, string Tip, Func<TableDef> Make)> All(double depthLimit)
    {
        var all = TableItems.All(depthLimit).ToDictionary(i => i.Key);
        string N(string key) => "[" + all[key].Name + "]";
        var res = new List<(string, string, Func<TableDef>)>();
        void Add(string name, string tip, Func<TableDef> make) => res.Add((name, tip, () => { var t = make(); t.Name = name; return t; }));

        Add("간단 — 터파기 · 되메우기", "측점 · 지반고 · 관저고 · 터파기 · 모래부설 · 되메우기 · 잔토 — 가장 짧은 꼴", () =>
        {
            var t = new TableDef { ColW = new List<double> { 22, 18, 22, 18 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점"), new() { Key = TableItems.Sta, ColSpan = 3, Align = 1 }, E(), E() });
            t.Rows.Add(new() { T("지 반 고"), V(TableItems.Gh, "m"), T("관 저 고"), V(TableItems.Il, "m") });
            t.Rows.Add(new() { T("터 파 기"), V(TableItems.SumExc, "㎡"), T("모래부설"), V(Q.Bed, "㎡") });
            t.Rows.Add(new() { T("되메우기"), V(TableItems.SumBfPipe, "㎡"), T("잔토처리"), V(TableItems.Surplus, "㎡") });
            return t;
        });
        Add("토사 · 암 구분(두 칸)", "터파기를 토사 · 풍화암 · 연암으로 나누고 오른쪽에 되메우기 · 포장", () =>
        {
            var t = new TableDef { ColW = new List<double> { 12, 14, 16, 12, 14, 16 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점", 1, 2), E(), new() { Key = TableItems.Sta, ColSpan = 4, Align = 1 }, E(), E(), E() });
            t.Rows.Add(new() { T("지 반 고", 1, 2), E(), V(TableItems.Gh, "m"), T("관 저 고", 1, 2), E(), V(TableItems.Il, "m") });
            t.Rows.Add(new() { T("터파기", 4), T("토 사"), V(TableItems.SumRock + Q.RockCode[0], "㎡"), T("되메\\n우기", 3), T("모래부설"), V(Q.Bed, "㎡") });
            t.Rows.Add(new() { E(), T("풍화암"), V(TableItems.SumRock + Q.RockCode[1], "㎡"), E(), T("관주위"), V(Q.Zone, "㎡") });
            t.Rows.Add(new() { E(), T("연 암"), V(TableItems.SumRock + Q.RockCode[2], "㎡"), E(), T("관상단"), V(Q.Upper, "㎡") });
            t.Rows.Add(new() { E(), T("계"), V(TableItems.SumExc, "㎡"), T("잔토처리", 1, 2), E(), V(TableItems.Surplus, "㎡") });
            t.Rows.Add(new() { T("포장 파취", 1, 2), E(), V(TableItems.SumPav, "㎡"), T("보조기층", 1, 2), E(), V(Q.Subbase, "㎡") });
            return t;
        });
        Add("가시설 구간(두 칸)", "터파기고 · 폭 · 흙막이 높이(좌 · 우) · 근입 + 터파기 · 되메우기", () =>
        {
            var t = new TableDef { ColW = new List<double> { 12, 14, 16, 12, 14, 16 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점", 1, 2), E(), new() { Key = TableItems.Sta, Align = 1 }, T("공 법", 1, 2), E(), new() { Key = TableItems.Method, Align = 1 } });
            t.Rows.Add(new() { T("지 반 고", 1, 2), E(), V(TableItems.Gh, "m"), T("관 저 고", 1, 2), E(), V(TableItems.Il, "m") });
            t.Rows.Add(new() { T("터파기고", 1, 2), E(), V(Q.Depth, "m"), T("터파기 폭", 1, 2), E(), V(Q.BotWidth, "m") });
            t.Rows.Add(new() { T("흙막이", 3), T("좌"), V(Q.WallL, "m"), T("터파기", 3), T("육 상"), V(TableItems.SumDry, "㎡") });
            t.Rows.Add(new() { E(), T("우"), V(Q.WallR, "m"), E(), T("수 중"), V(TableItems.SumWet, "㎡") });
            t.Rows.Add(new() { E(), T("근 입"), V(TableItems.Embed, "m"), E(), T("계"), V(TableItems.SumExc, "㎡") });
            t.Rows.Add(new() { T("되메우기", 1, 2), E(), V(TableItems.SumBf, "㎡"), T("잔토처리", 1, 2), E(), V(TableItems.Surplus, "㎡") });
            return t;
        });
        Add("포장 복구(층별)", "포장 층마다 두께 · 넓이 + 깨기 및 복구 폭", () =>
        {
            var t = new TableDef { ColW = new List<double> { 14, 18, 16, 16 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점", 1, 2), E(), new() { Key = TableItems.Sta, ColSpan = 2, Align = 1 }, E() });
            t.Rows.Add(new() { T("구 분", 1, 2), E(), T("두께"), T("넓이") });
            t.Rows.Add(new() { T("포장", 4), T("표 층"), V(TableItems.LayT("ASP1"), "m"), V(TableItems.LayA("ASP1"), "㎡") });
            t.Rows.Add(new() { E(), T("기 층"), V(TableItems.LayT("ASP2"), "m"), V(TableItems.LayA("ASP2"), "㎡") });
            t.Rows.Add(new() { E(), T("보조기층"), V(TableItems.LayT("GRAVEL"), "m"), V(TableItems.LayA("GRAVEL"), "㎡") });
            t.Rows.Add(new() { E(), T("동상방지층"), V(TableItems.LayT("FROST"), "m"), V(TableItems.LayA("FROST"), "㎡") });
            t.Rows.Add(new() { T("깨기 및 복구 폭", 1, 2), E(), F($"{N(Q.CutAsp)} + {N(Q.CutCon)} + {N(Q.CutBlk)}", "m", 2), E() });
            return t;
        });
        Add("단면 제원(가로 한 줄)", "측점 · 지반고 · 관저고 · 토피 · 터파기고 · 폭을 가로로 — 단면 아래에 길게 놓는 꼴", () =>
        {
            var t = new TableDef { ColW = new List<double> { 20, 16, 16, 14, 16, 14, 14 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점"), T("지반고"), T("관저고"), T("토 피"), T("터파기고"), T("윗 폭"), T("바닥폭") });
            t.Rows.Add(new() { new() { Key = TableItems.Sta, Align = 1 }, V(TableItems.Gh), V(TableItems.Il), V(Q.Cover), V(Q.Depth), V(Q.TopWidth), V(Q.BotWidth) });
            return t;
        });
        Add("수량 가로 표", "터파기(육상 · 수중) · 모래부설 · 관주위 · 관상단 · 잔토를 가로로", () =>
        {
            var t = new TableDef { ColW = new List<double> { 20, 15, 15, 15, 15, 15, 15 }, RowH = 5 };
            t.Rows.Add(new() { T("측 점", 2), T("터 파 기", 1, 2), E(), T("모래\\n부설", 2), T("되 메 우 기", 1, 2), E(), T("잔토\\n처리", 2) });
            t.Rows.Add(new() { E(), T("육상"), T("수중"), E(), T("관주위"), T("관상단"), E() });
            t.Rows.Add(new() { new() { Key = TableItems.Sta, Align = 1 }, V(TableItems.SumDry), V(TableItems.SumWet), V(Q.Bed), V(Q.Zone), V(Q.Upper), V(TableItems.Surplus) });
            return t;
        });

        // ───────── 참고 과업들의 횡단면도에서 본뜬 양식(1202 조사 — 횡단면도 26개 · 양식 10가지 가운데 겹치지 않는 것)
        //   하수 계열은 단위 글이 없고(값만) 상수 계열은 값 뒤에 m · ㎡ 를 적는다 — 그 차이도 그대로 옮긴다.
        string lim = depthLimit.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        TableCellDef Sta6(int cs) => new() { Key = TableItems.StaNo, ColSpan = cs, Align = 1 };
        TableCellDef Head(int cs) => T("측 점 : No.", 1, cs);
        TableCellDef B(int cs = 1) => T("", 1, cs);

        Add("하수 관거 꼴 — 토피 · 파취 복구", "참고 과업(하수 BTL 계열 · 가장 흔함) — 48 × 28 mm · 단위 글 없음", () =>
        {
            var t = new TableDef { ColW = new List<double> { 5, 7, 12, 7, 5, 12 }, RowH = 3.5 };
            t.Rows.Add(new() { Sta6(6), E(), E(), E(), E(), E() });
            t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh), T("관저고", 1, 2), E(), V(TableItems.Il) });
            t.Rows.Add(new() { T("토피", 1, 2), E(), V(Q.Cover), new() { Key = TableItems.Surface, RowSpan = 2, Align = 1 }, T("파취"), V(TableItems.SumPav) });
            t.Rows.Add(new() { T("터파기", 1, 2), E(), V(TableItems.SumExc), E(), T("복구"), V(TableItems.SumCut) });
            t.Rows.Add(new() { T("되메\\n우기", 2), T("관주위"), V(Q.Zone), T("보조기층", 1, 2), E(), V(Q.Subbase) });
            t.Rows.Add(new() { E(), T("관상단"), V(Q.Upper), T("동상방지층", 1, 2), E(), V(TableItems.Frost) });
            t.Rows.Add(new() { T("잔토처리", 1, 2), E(), V(TableItems.Surplus), B(2), E(), B() });
            t.Rows.Add(new() { T("모래부설", 1, 2), E(), V(Q.Bed), B(2), E(), B() });
            return t;
        });
        Add("하수 관거 꼴 — 토사 · 풍화암 × 육상 · 용수", "참고 과업(하수 침수예방) — 터파기를 지층과 육상 · 용수로 나눔 · 단위 글 없음", () =>
        {
            var t = new TableDef { ColW = new List<double> { 6, 6, 12, 7, 5, 12 }, RowH = 3.5 };
            t.Rows.Add(new() { Sta6(6), E(), E(), E(), E(), E() });
            t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh), T("관저고", 1, 2), E(), V(TableItems.Il) });
            t.Rows.Add(new() { T("토피", 1, 2), E(), V(Q.Cover), new() { Key = TableItems.Surface, RowSpan = 2, Align = 1 }, T("파취"), V(TableItems.SumPav) });
            t.Rows.Add(new() { T("토사", 2), T("육상"), V(TableItems.Rw(0, false)), E(), T("복구"), V(TableItems.SumCut) });
            t.Rows.Add(new() { E(), T("용수"), V(TableItems.Rw(0, true)), T("보조기층", 1, 2), E(), V(Q.Subbase) });
            t.Rows.Add(new() { T("풍화암", 2), T("육상"), V(TableItems.Rw(1, false)), T("되메\\n우기", 2), T("관주위"), V(Q.Zone) });
            t.Rows.Add(new() { E(), T("용수"), V(TableItems.Rw(1, true)), E(), T("관상단"), V(Q.Upper) });
            t.Rows.Add(new() { B(2), E(), B(), T("모래부설", 1, 2), E(), V(Q.Bed) });
            return t;
        });
        Add("차집관거 꼴 — 육상 · 수중 + 포장 파취", "참고 과업(하수 차집관거) — 75 × 27 mm · 포장 절단 줄 수", () =>
        {
            var t = new TableDef { ColW = new List<double> { 12, 12, 14, 6.5, 17, 14.5 }, RowH = 4.5 };
            t.Rows.Add(new() { new() { Key = TableItems.Sta, ColSpan = 6, Align = 1 }, E(), E(), E(), E(), E() });
            t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh, "m"), T("관저고", 1, 2), E(), V(TableItems.Il, "m") });
            t.Rows.Add(new() { T("터파기", 2), T("육상"), V(TableItems.SumDry, "㎡"), T("포\\n장\\n파\\n취", 3), T("ASP포장"), V(Q.CutAsp, "m", "") });
            t.Rows.Add(new() { E(), T("수중"), V(TableItems.SumWet, "㎡"), E(), T("ASP절단"), V(Q.CutLines, "줄", "") });
            t.Rows.Add(new() { T("되메우기", 2), T("관주위"), V(Q.Zone, "㎡"), E(), T("보도포장"), V(Q.CutBlk, "m", "") });
            t.Rows.Add(new() { E(), T("관상단"), V(Q.Upper, "㎡"), T("모래부설", 1, 2), E(), V(Q.Bed, "㎡") });
            return t;
        });
        Add("상수도 꼴 — 육상 · 수중 × 토사 · 풍화암", "참고 과업(지방상수도 · 노후관 정비) — 72 × 36 mm · 포장 종류별 파취 폭", () =>
        {
            var t = new TableDef { ColW = new List<double> { 5, 5, 8, 18, 5, 13, 18 }, RowH = 4.5 };
            t.Rows.Add(new() { T("NO.", 1, 3), E(), E(), new() { Key = TableItems.Sta, ColSpan = 4, Align = 1 }, E(), E(), E() });
            t.Rows.Add(new() { T("지반고", 1, 3), E(), E(), V(TableItems.Gh, "m"), T("관저고", 1, 2), E(), V(TableItems.Il, "m") });
            t.Rows.Add(new() { T("터\\n파\\n기", 4), T("육\\n상", 2), T("토사"), V(TableItems.Rw(0, false), "㎡"), T("모래부설", 1, 2), E(), V(Q.Bed, "㎡") });
            t.Rows.Add(new() { E(), E(), T("풍화암"), V(TableItems.Rw(1, false), "㎡"), T("포\\n장\\n파\\n취", 4), T("ASP."), V(Q.CutAsp, "m", "") });
            t.Rows.Add(new() { E(), T("수\\n중", 2), T("토사"), V(TableItems.Rw(0, true), "㎡"), E(), T("CON'C"), V(Q.CutCon, "m", "") });
            t.Rows.Add(new() { E(), E(), T("풍화암"), V(TableItems.Rw(1, true), "㎡"), E(), T("ASP+CON'C"), new() { Unit = "m", Align = 2 } });
            t.Rows.Add(new() { T("되메우기", 2, 2), E(), T("관주위"), V(Q.Zone, "㎡"), E(), T("보도블럭"), V(Q.CutBlk, "m", "") });
            t.Rows.Add(new() { E(), E(), T("관상단"), V(Q.Upper, "㎡"), B(2), E(), B() });
            return t;
        });
        Add("상수 간선 꼴 — 육상 · 수중(70 × 31)", "참고 과업(공업용수 · 송수) — 샘플 꼴의 짧은 판(암 구분 없음)", () =>
        {
            var t = new TableDef { ColW = new List<double> { 11, 11, 13, 11, 11, 13 }, RowH = 4.4 };
            t.Rows.Add(new() { Head(2), E(), new() { Key = TableItems.Sta, ColSpan = 4, Align = 0 }, E(), E(), E() });
            t.Rows.Add(new() { T("지   반   고", 1, 2), E(), V(TableItems.Gh, "m"), T("파 취\\n및\\n복 구", 3), T("A.S.P"), V(Q.CutAsp, "m", "") });
            t.Rows.Add(new() { T("관   저   고", 1, 2), E(), V(TableItems.Il, "m"), E(), T("Con'C"), V(Q.CutCon, "m", "") });
            t.Rows.Add(new() { T("터파기", 2), T("육상"), V(TableItems.SumDry, "㎡"), E(), T("보도블럭"), V(Q.CutBlk, "m", "") });
            t.Rows.Add(new() { E(), T("수중"), V(TableItems.SumWet, "㎡"), T("모  래  부  설", 1, 2), E(), V(Q.Bed, "㎡") });
            t.Rows.Add(new() { T("되메우기", 2), T("관주위"), V(Q.Zone, "㎡"), T("보  조  기  층", 1, 2), E(), V(Q.Subbase, "㎡") });
            t.Rows.Add(new() { E(), T("관상단"), V(Q.Upper, "㎡"), T("동 상 방 지 층", 1, 2), E(), V(TableItems.Frost, "㎡") });
            return t;
        });
        Add("상수 갱생 꼴 — 되메우기 합 · 잔토", "참고 과업(광역상수도) — 일반 · 수중 터파기 + 관상단 및 관주위 + 잔토", () =>
        {
            var t = new TableDef { ColW = new List<double> { 10.5, 9.5, 15.5, 10.5, 9.5, 16 }, RowH = 4.4 };
            t.Rows.Add(new() { Head(2), E(), new() { Key = TableItems.Sta, ColSpan = 4, Align = 0 }, E(), E(), E() });
            t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh, "m"), T("파 취\\n및\\n복 구", 3), T("ASP"), V(Q.CutAsp, "m", "") });
            t.Rows.Add(new() { T("관저고", 1, 2), E(), V(TableItems.Il, "m"), E(), T("CON'C"), V(Q.CutCon, "m", "") });
            t.Rows.Add(new() { T("터파기", 2), T("일반"), V(TableItems.SumDry, "㎡"), E(), T("보도블럭"), V(Q.CutBlk, "m", "") });
            t.Rows.Add(new() { E(), T("수중"), V(TableItems.SumWet, "㎡"), T("동상방지층", 1, 2), E(), V(TableItems.Frost, "㎡") });
            t.Rows.Add(new() { T("되메우기", 1, 2), E(), V(TableItems.SumBf, "㎡"), T("모래부설", 1, 2), E(), V(Q.Bed, "㎡") });
            t.Rows.Add(new() { T("관상단 및 관주위", 1, 2), E(), V(TableItems.SumBfPipe, "㎡"), T("잔토처리", 1, 2), E(), V(TableItems.Surplus, "㎡") });
            return t;
        });
        Add("준공 횡단 꼴 — 세로 한 줄(중분류 묶음)", "참고 과업(하수 준공) — 48 mm 폭 · 터파기 · 되메우기 · 포장을 중분류로 묶음 · 단위 글 없음", () =>
        {
            var t = new TableDef { ColW = new List<double> { 18, 12, 18 }, RowH = 4.8 };
            t.Rows.Add(new() { Sta6(3), E(), E() });
            t.Rows.Add(new() { T("터파기", 3), T("토사"), V(TableItems.SumRock + Q.RockCode[0]) });
            t.Rows.Add(new() { E(), T("풍화암"), V(TableItems.SumRock + Q.RockCode[1]) });
            t.Rows.Add(new() { E(), T("연암"), V(TableItems.SumRock + Q.RockCode[2]) });
            t.Rows.Add(new() { T("되메우기", 3), T("관주위"), V(Q.Zone) });
            t.Rows.Add(new() { E(), T("관상단"), V(Q.Upper) });
            t.Rows.Add(new() { E(), T("모래"), V(Q.Bed) });
            t.Rows.Add(new() { T("잔토처리", 1, 2), E(), V(TableItems.Surplus) });
            t.Rows.Add(new() { T("포장", 3), T("절단"), V(Q.CutLines) });
            t.Rows.Add(new() { E(), T("깨기"), V(TableItems.SumPav) });
            t.Rows.Add(new() { E(), T("복구 폭"), V(TableItems.SumCut) });
            return t;
        });
        if (depthLimit > 0)
        {
            string RockD(bool deep) => string.Join(" + ", Enumerable.Range(1, Q.RockCount - 1).Select(k => N(TableItems.Rd(k, deep))));
            Add($"깊이 구분 꼴 — 0~{lim}m · {lim}m이상(일반 · 수중 · 암)", "참고 과업(상수 배수관로) — 터파기를 깊이로 나눔 · 71.5 × 39.6 mm", () =>
            {
                var t = new TableDef { ColW = new List<double> { 10.5, 9.5, 15.5, 10.5, 9.5, 16 }, RowH = 4.4 };
                t.Rows.Add(new() { Head(2), E(), new() { Key = TableItems.Sta, ColSpan = 4, Align = 0 }, E(), E(), E() });
                t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh, "m"), T("되메\\n우기", 2), T("관주위"), V(Q.Zone, "㎡") });
                t.Rows.Add(new() { T("관저고", 1, 2), E(), V(TableItems.Il, "m"), E(), T("관상단"), V(Q.Upper, "㎡") });
                t.Rows.Add(new() { T("터파기", 2), T($"0~{lim}m"), V(TableItems.Dw(false, false), "㎡"), T("파 취\\n및\\n복 구", 3), T("ASP"), V(Q.CutAsp, "m", "") });
                t.Rows.Add(new() { E(), T($"{lim}m이상"), V(TableItems.Dw(true, false), "㎡"), E(), T("CON'C"), V(Q.CutCon, "m", "") });
                t.Rows.Add(new() { T("수중\\n터파기", 2), T($"0~{lim}m"), V(TableItems.Dw(false, true), "㎡"), E(), T("보도블럭"), V(Q.CutBlk, "m", "") });
                t.Rows.Add(new() { E(), T($"{lim}m이상"), V(TableItems.Dw(true, true), "㎡"), T("보조기층", 1, 2), E(), V(Q.Subbase, "㎡") });
                t.Rows.Add(new() { T("암\\n터파기", 2), T($"0~{lim}m"), F(RockD(false), "㎡"), T("모래부설", 1, 2), E(), V(Q.Bed, "㎡") });
                t.Rows.Add(new() { E(), T($"{lim}m이상"), F(RockD(true), "㎡"), T("잔토처리", 1, 2), E(), V(TableItems.Surplus, "㎡") });
                return t;
            });
            Add($"소규모 하수 꼴 — {lim}미만 · {lim}이상 × 육상 · 수중 + 암", "참고 과업(소규모 하수처리) — 66 × 45 mm · 단위 글 없음", () =>
            {
                var t = new TableDef { ColW = new List<double> { 7.5, 11, 14.5, 10.5, 7.5, 15 }, RowH = 4.5 };
                t.Rows.Add(new() { Sta6(6), E(), E(), E(), E(), E() });
                t.Rows.Add(new() { T("지반고", 1, 2), E(), V(TableItems.Gh), T("관저고", 1, 2), E(), V(TableItems.Il) });
                t.Rows.Add(new() { T("토피", 1, 2), E(), V(Q.Cover), new() { Key = TableItems.Surface, RowSpan = 2, Align = 1 }, T("파취"), V(TableItems.SumPav, "", "-") });
                t.Rows.Add(new() { T("육\\n상", 2), T($"{lim}미만"), V(TableItems.Dw(false, false), "", "-"), E(), T("복구"), V(TableItems.SumCut, "", "-") });
                t.Rows.Add(new() { E(), T($"{lim}이상"), V(TableItems.Dw(true, false), "", "-"), T("보조기층", 1, 2), E(), V(Q.Subbase, "", "-") });
                t.Rows.Add(new() { T("수\\n중", 2), T($"{lim}미만"), V(TableItems.Dw(false, true), "", "-"), B(2), E(), B() });
                t.Rows.Add(new() { E(), T($"{lim}이상"), V(TableItems.Dw(true, true), "", "-"), B(2), E(), B() });
                t.Rows.Add(new() { T("암", 1, 2), E(), V(TableItems.SumRockAll, "", "-"), B(2), E(), B() });
                t.Rows.Add(new() { T("되메\\n우기", 2), T("관주위"), V(Q.Zone), T("잔토처리", 1, 2), E(), V(TableItems.Surplus) });
                t.Rows.Add(new() { E(), T("관상단"), V(Q.Upper), T("모래부설", 1, 2), E(), V(Q.Bed) });
                return t;
            });
        }
        return res;
    }
}
