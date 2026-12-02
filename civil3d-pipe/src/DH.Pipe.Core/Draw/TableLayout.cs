using System.Globalization;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>토적표의 한 칸 — <see cref="Key"/> 가 비면 글(<see cref="Text"/>), 있으면 그 항목의 값.</summary>
public sealed class TableCellDef
{
    public string Text { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>
    /// ★[JACK 1202 «토적표 만들기를 다시 — 중분류를 묶고 · 수식 계산기 · 양식 저장»]
    /// 수식(있으면 Key 보다 먼저) — 예 «[터파기 토사 육상] + [터파기 풍화암 육상]». <see cref="TableFormula"/>.
    /// </summary>
    public string Formula { get; set; } = "";
    /// <summary>값 뒤에 붙이는 단위(«m» · «㎡») — 비우면 안 붙인다.</summary>
    public string Unit { get; set; } = "";
    /// <summary>소수 자릿수(−1 = 항목의 기본 꼴).</summary>
    public int Digits { get; set; } = -1;
    /// <summary>값이 0 일 때 적는 글(«-» · «0.00» · 빈칸).</summary>
    public string Zero { get; set; } = "-";
    /// <summary>가로 맞춤: −1 저절로(글 = 가운데 · 값 = 오른쪽) · 0 왼쪽 · 1 가운데 · 2 오른쪽.</summary>
    public int Align { get; set; } = -1;
    /// <summary>칸 묶기 — 이 칸이 차지하는 줄 수 · 열 수(1 = 안 묶음). 묶인 자리의 다른 칸은 안 그린다.</summary>
    public int RowSpan { get; set; } = 1;
    public int ColSpan { get; set; } = 1;
    public TableCellDef Clone() => new() { Text = Text, Key = Key, Formula = Formula, Unit = Unit, Digits = Digits, Zero = Zero, Align = Align, RowSpan = RowSpan, ColSpan = ColSpan };
    /// <summary>값을 내는 칸인가(항목 또는 수식).</summary>
    public bool IsValue => Key.Length > 0 || Formula.Length > 0;
}

/// <summary>
/// ★[JACK 1201 «토적표도 별도 팝업창에서 우리가 표를 만들 수 있게 · 용어는 바꿀 수 있고 · 열 추가 행 추가»]
/// 사용자가 잡은 토적표 모양 — 열 폭(종이 mm) · 줄 높이(종이 mm) · 칸. 노선 자료에 둔다(없으면 값이 있는 항목으로 저절로).
/// </summary>
public sealed class TableDef
{
    /// <summary>양식 이름(저장한 양식 · 기본 양식에서 온 것이면).</summary>
    public string Name { get; set; } = "";
    public List<double> ColW { get; set; } = new() { 42, 17 };
    public double RowH { get; set; } = 5;
    public List<List<TableCellDef>> Rows { get; set; } = new();

    public int Cols => ColW.Count;

    public TableDef Clone() => new() { Name = Name, ColW = ColW.ToList(), RowH = RowH, Rows = Rows.Select(r => r.Select(c => c.Clone()).ToList()).ToList() };

    /// <summary>
    /// 칸마다 그 자리를 차지한 칸(묶음의 왼쪽 위 칸)의 (줄, 열). 묶음이 표 밖으로 나가거나 겹치면 잘라 맞춘다.
    /// </summary>
    public (int R, int C)[,] Owners()
    {
        int n = Rows.Count, m = Cols;
        var own = new (int R, int C)[n, m];
        var taken = new bool[n, m];
        for (int i = 0; i < n; i++)
            for (int c = 0; c < m; c++)
            {
                if (taken[i, c]) continue;
                var cell = Rows[i][c];
                int rs = Math.Clamp(cell.RowSpan, 1, n - i), cs = Math.Clamp(cell.ColSpan, 1, m - c);
                // 이미 차지된 칸에 닿으면 거기서 멈춘다
                for (int k = 1; k < cs; k++) if (taken[i, c + k]) { cs = k; break; }
                for (int k = 1; k < rs; k++) { bool hit = false; for (int q = 0; q < cs; q++) if (taken[i + k, c + q]) hit = true; if (hit) { rs = k; break; } }
                cell.RowSpan = rs; cell.ColSpan = cs;
                for (int a = 0; a < rs; a++) for (int b = 0; b < cs; b++) { taken[i + a, c + b] = true; own[i + a, c + b] = (i, c); }
            }
        return own;
    }

    /// <summary>
    /// ★[JACK 1202 스샷 «기존 토적표처럼 중분류를 묶은 표»] 샘플 꼴 — 참고 과업 A 관로 횡단면도의 표(70 × 44 mm · 줄 4.4).
    /// 이 노선에 값이 있는 그 밖의 항목(extraKeys)은 아래에 두 칸씩 더한다.
    /// </summary>
    public static TableDef Sample(IReadOnlyList<string> extraKeys, double depthLimit)
    {
        var t = new TableDef { Name = "기본(샘플)", ColW = new List<double> { 11, 11, 13, 11, 11, 13 }, RowH = 4.4 };
        static TableCellDef T(string text, int rs = 1, int cs = 1) => new() { Text = text, RowSpan = rs, ColSpan = cs };
        static TableCellDef V(string key, string unit, string zero) => new() { Key = key, Unit = unit, Zero = zero, Digits = 2 };
        static TableCellDef F(string formula, string unit) => new() { Formula = formula, Unit = unit, Zero = "0.00", Digits = 2 };
        static TableCellDef E() => new();
        var all = TableItems.All(depthLimit).ToDictionary(i => i.Key);
        string N(string key) => "[" + all[key].Name + "]";
        // 연암 줄 = 연암 + 보통암 + 경암(수식의 본보기)
        string Rock(bool wet) => string.Join(" + ", Enumerable.Range(2, Q.RockCount - 2).Select(k => N(TableItems.Rw(k, wet))));
        t.Rows.Add(new() { T("측 점 : No.", 1, 2), E(), new() { Key = TableItems.Sta, ColSpan = 2, Align = 0 }, E(), new() { Key = TableItems.Method, ColSpan = 2, Align = 2 }, E() });
        t.Rows.Add(new() { T("지   반   고", 1, 2), E(), V(TableItems.Gh, "m", "0.00"), T("되메우기", 2), T("관상부"), V(Q.Upper, "㎡", "0.00") });
        t.Rows.Add(new() { T("관   저   고", 1, 2), E(), V(TableItems.Il, "m", "0.00"), E(), T("관주위"), V(Q.Zone, "㎡", "0.00") });
        t.Rows.Add(new() { T("계   획   고", 1, 2), E(), new() { Unit = "m", Align = 2 }, T("파 취\n및\n복 구", 4), T("A.S.P"), V(Q.CutAsp, "m", "") });
        t.Rows.Add(new() { T("터 파 기\n(육상)", 3), T("토사"), V(TableItems.Rw(0, false), "㎡", "0.00"), E(), T("CON'C"), V(Q.CutCon, "m", "") });
        t.Rows.Add(new() { E(), T("풍화암"), V(TableItems.Rw(1, false), "㎡", "0.00"), E(), T("덧씌우기"), new() { Unit = "m", Align = 2 } });
        t.Rows.Add(new() { E(), T("연암"), F(Rock(false), "㎡"), E(), T("보도블럭"), V(Q.CutBlk, "m", "") });
        t.Rows.Add(new() { T("터 파 기\n(수중)", 3), T("토사"), V(TableItems.Rw(0, true), "㎡", "0.00"), T("모  래  부  설", 1, 2), E(), V(Q.Bed, "㎡", "0.00") });
        t.Rows.Add(new() { E(), T("풍화암"), V(TableItems.Rw(1, true), "㎡", "0.00"), T("보  조  기  층", 1, 2), E(), V(Q.Subbase, "㎡", "0.00") });
        t.Rows.Add(new() { E(), T("연암"), F(Rock(true), "㎡"), T("동 상 방 지 층", 1, 2), E(), V(TableItems.Frost, "㎡", "0.00") });
        var extra = extraKeys.Where(k => !InSample(k)).ToList();
        for (int i = 0; i < extra.Count; i += 2)
        {
            var row = new List<TableCellDef>();
            for (int q = 0; q < 2; q++)
            {
                if (i + q >= extra.Count) { row.Add(T("", 1, 2)); row.Add(E()); row.Add(E()); continue; }
                string k = extra[i + q];
                all.TryGetValue(k, out var it);
                string unit = it?.Unit ?? "";
                row.Add(T((it?.Name ?? Q.NameOf(k, depthLimit)).Replace("흙막이 높이", "흙막이").Replace(" 포장 파취", " 파취"), 1, 2));
                row.Add(E());
                row.Add(V(k, unit, unit == "㎡" ? "0.00" : ""));
            }
            t.Rows.Add(row);
        }
        return t;
    }

    /// <summary>샘플 표가 이미 담는 항목.</summary>
    public static bool InSample(string k) => k.StartsWith("EXC.") || k is Q.Upper or Q.Zone or Q.Bed or Q.Subbase or Q.CutAsp or Q.CutCon or Q.CutBlk;

    /// <summary>줄마다 칸 수를 열 수에 맞춘다 · 폭 · 높이를 쓸 만한 값으로.</summary>
    public void Fix()
    {
        if (ColW.Count == 0) ColW.Add(42);
        for (int i = 0; i < ColW.Count; i++) ColW[i] = double.IsFinite(ColW[i]) ? Math.Clamp(ColW[i], 5, 200) : 20;
        RowH = double.IsFinite(RowH) ? Math.Clamp(RowH, 3, 20) : 5;
        foreach (var r in Rows)
        {
            while (r.Count < ColW.Count) r.Add(new TableCellDef());
            if (r.Count > ColW.Count) r.RemoveRange(ColW.Count, r.Count - ColW.Count);
        }
    }

    /// <summary>저절로 만드는 표: «측 점» + 값이 있는 항목마다 한 줄(이름 · 값).</summary>
    public static TableDef Auto(IReadOnlyList<string> keys, double depthLimit)
    {
        var t = new TableDef();
        t.Rows.Add(new List<TableCellDef> { new() { Text = "측 점" }, new() { Key = TableItems.Sta } });
        foreach (string k in keys)
            t.Rows.Add(new List<TableCellDef> { new() { Text = TableItems.NameOf(k, depthLimit) }, new() { Key = k } });
        return t;
    }

    /// <summary>
    /// ★[JACK 1201 «샘플 도면들을 학습한 걸 토대로 최대한 자료를 많이»] 참고 과업의 횡단면도 · 터파기 표준도에 되풀이되는 표 꼴.
    /// 이름 · 값 · 단위 세 열. 이름은 그 항목의 기본 이름(창에서 고친다).
    /// </summary>
    public static readonly (string Name, string Tip, string[] Keys)[] Presets =
    {
        ("기본", "터파기 · 모래부설 · 관주위 · 관상단 · 잔토처리 · 포장 파취 · 복구 — 참고 과업에 가장 흔한 꼴",
            new[] { TableItems.Sta, TableItems.Gh, TableItems.Il, Q.Cover, TableItems.SumExc, Q.Bed, Q.Zone, Q.Upper, TableItems.Surplus, TableItems.SumPav, Q.Subbase, TableItems.SumCut }),
        ("지층 · 수중", "터파기를 토사 · 풍화암 · 연암과 육상 · 수중으로 나눔",
            new[] { TableItems.Sta, TableItems.Rw(0, false), TableItems.Rw(0, true), TableItems.Rw(1, false), TableItems.Rw(1, true), TableItems.Rw(2, false), TableItems.Rw(2, true),
                    TableItems.SumRockAll, Q.Bed, Q.Zone, Q.Upper, TableItems.Surplus }),
        ("가시설", "공법 · 터파기고 · 바닥폭 · 흙막이 높이",
            new[] { TableItems.Sta, TableItems.Method, Q.Depth, Q.BotWidth, Q.TopWidth, Q.WallL, Q.WallR, TableItems.SumWall, TableItems.SumExc, TableItems.SumBf, TableItems.Surplus }),
        ("포장 · 부대공", "지표 구분 · 포장 파취 · 보조기층 · 복구 폭 · 절단 · 연석 · 측구",
            new[] { TableItems.Sta, TableItems.Surface, Q.PavAsp, Q.PavCon, Q.PavBlk, Q.Subbase, Q.CutAsp, Q.CutCon, Q.CutBlk, Q.CutLines, Q.Curb,
                    Q.Aux(FeatureKind.GutterL), Q.Aux(FeatureKind.GutterU), Q.Aux(FeatureKind.StoneWall), Q.Aux(FeatureKind.RetainWall), Q.Aux(FeatureKind.Fence) }),
        ("단면 제원", "지반고 · 관저고 · 토피 · 폭 · 관",
            new[] { TableItems.Sta, TableItems.Method, TableItems.Gh, TableItems.GhL, TableItems.GhR, TableItems.Il, Q.Cover, Q.Depth, Q.TopWidth, Q.BotWidth, TableItems.Od, TableItems.Pipes }),
    };

    /// <summary>
    /// ★[JACK 1202 «기본 양식은 드롭박스에서 고르게 · 샘플 양식을 참고해서 많이»] 기본 양식 전부(이름 · 설명 · 만드는 법).
    /// </summary>
    public static List<(string Name, string Tip, Func<TableDef> Make)> Builtins(IReadOnlyList<string> autoKeys, double depthLimit)
    {
        var res = new List<(string, string, Func<TableDef>)>
        {
            ("기본(샘플)", "참고 과업 A 의 표 — 육상 · 수중 × 토사 · 풍화암 · 연암(70 × 44 mm)", () => { var t = Sample(autoKeys, depthLimit); t.Name = "기본(샘플)"; return t; }),
        };
        foreach (var (name, tip, make) in TableBook.All(depthLimit)) res.Add((name, tip, make));
        for (int i = 0; i < Presets.Length; i++)
        {
            int k = i;
            res.Add(("목록 · " + Presets[k].Name, Presets[k].Tip, () => { var t = Preset(k, depthLimit); t.Name = "목록 · " + Presets[k].Name; return t; }));
        }
        res.Add(("목록 · 값 있는 것", "이 노선에 값이 있는 항목만 한 줄씩", () => { var t = Auto(autoKeys, depthLimit); t.Name = "목록 · 값 있는 것"; return t; }));
        return res;
    }

    public static TableDef Preset(int index, double depthLimit)
    {
        var all = TableItems.All(depthLimit).ToDictionary(i => i.Key);
        var t = new TableDef { ColW = new List<double> { 44, 17, 9 } };
        foreach (string k in Presets[Math.Clamp(index, 0, Presets.Length - 1)].Keys)
        {
            if (!all.TryGetValue(k, out var it)) continue;
            t.Rows.Add(new List<TableCellDef> { new() { Text = k == TableItems.Sta ? "측 점" : it.Name }, new() { Key = k }, new() { Text = it.Unit } });
        }
        return t;
    }
}

/// <summary>토적표 칸에 넣을 수 있는 항목 전부(합집합) — 창의 항목 단추가 이 목록을 쓴다. 엔진이 셀 수 있는 것만 둔다.</summary>
public static class TableItems
{
    public sealed record Item(string Key, string Group, string Name, string Unit);

    public const string Sta = "I.STA";
    public const string StaNo = "I.STANO";
    public const string Gh = "I.GH";
    public const string GhL = "I.GH.L";
    public const string GhR = "I.GH.R";
    public const string Il = "I.IL";
    public const string Crown = "I.CROWN";
    public const string Bottom = "I.BOTTOM";
    public const string Method = "I.METHOD";
    public const string Surface = "I.SURFACE";
    public const string Od = "I.OD";
    public const string Pipes = "I.PIPES";
    public const string PipeArea = "I.PIPEAREA";
    public const string Tape = "I.TAPE";
    // ★[JACK 1202 «뽑아낼 수 있는 모든 값을 목록화 — 더 많은 값이 있는지 검토»] 단면에서 더 뽑을 수 있던 값들
    public const string StaM = "I.STAM";          // 누가거리(m)
    public const string PipeCl = "I.PIPECL";      // 관 중심고
    public const string WidthL = "I.XL";          // 터파기 윗폭 — 관 중심에서 왼쪽
    public const string WidthR = "I.XR";          // 터파기 윗폭 — 관 중심에서 오른쪽
    public const string Embed = "I.EMBED";        // 흙막이 근입 깊이
    public const string ProtT = "I.PROT";         // 관 보호공 두께
    public const string WaterEl = "I.WATER";      // 지하수위 표고(관 중심 자리)
    public const string WaterDp = "I.WATERDP";    // 지하수위 깊이(지반에서)
    public const string WrEl = "I.WR";            // 풍화암선 표고
    public const string SrEl = "I.SR";            // 연암선 표고
    public const string PaveT = "I.PAVT";         // 포장 층 두께의 합
    /// <summary>포장 층 종류별 넓이 · 두께. 종류 = 표층(ASP1) · 기층(ASP2) · 보조기층(GRAVEL) · 콘크리트(CONC) · 블록(BLOCK) · 모래(SAND) · 동상방지층(FROST).</summary>
    public static string LayA(string tex) => "S.LAY." + tex;
    public static string LayT(string tex) => "I.THK." + tex;
    private static readonly (string Tex, string Name)[] LayKinds =
        { ("ASP1", "표층"), ("ASP2", "기층"), ("GRAVEL", "보조기층(층)"), ("CONC", "콘크리트 포장층"), ("BLOCK", "블록 포장층"), ("SAND", "모래층"), ("FROST", "동상방지층(층)") };

    /// <summary>동상방지층 넓이(포장 층 가운데 이름에 «동상» · «선택»이 든 층).</summary>
    public const string Frost = "S.FROST";
    public const string SumExc = "S.EXC";
    public const string SumDry = "S.EXC.DRY";
    public const string SumWet = "S.EXC.WET";
    public const string SumLe = "S.EXC.LE";
    public const string SumGt = "S.EXC.GT";
    public const string SumRock = "S.EXC.R.";      // + 암 코드
    public const string SumRockAll = "S.EXC.ROCK"; // 토사 아닌 것 전부
    public const string SumBf = "S.BF";
    public const string SumBfPipe = "S.BF.PIPE";   // 관주위 + 관상단
    public const string Surplus = "S.SURPLUS";
    public const string SumPav = "S.PAV";
    public const string SumCut = "S.CUT";
    public const string SumWall = "S.WALL";
    public const string SumAux = "S.AUX";
    /// <summary>지층 × 육상/수중 합(깊이 구분을 합침). 예 «S.RW.SOIL.WET».</summary>
    public static string Rw(int rock, bool wet) => $"S.RW.{Q.RockCode[rock]}.{(wet ? "WET" : "DRY")}";
    /// <summary>깊이 × 육상/수중 합(지층을 합침). 예 «S.DW.GT.DRY».</summary>
    public static string Dw(bool deep, bool wet) => $"S.DW.{(deep ? "GT" : "LE")}.{(wet ? "WET" : "DRY")}";
    /// <summary>지층 × 깊이 합(육상 · 수중을 합침). 예 «S.RD.WR.LE».</summary>
    public static string Rd(int rock, bool deep) => $"S.RD.{Q.RockCode[rock]}.{(deep ? "GT" : "LE")}";

    /// <summary>참고 과업의 도면에서 쓰는 말(횡단면도 · 터파기 표준도) — 토적표의 기본 이름.</summary>
    private static string Practice(string key, double depthLimit) => key switch
    {
        Q.Bed => "모래부설", Q.Zone => "관주위 되메우기", Q.Upper => "관상단 되메우기",
        Q.PavAsp => "아스콘 포장 파취", Q.PavCon => "콘크리트 포장 파취", Q.PavBlk => "보도블럭 철거",
        Q.CutAsp => "아스콘 포장 복구 폭", Q.CutCon => "콘크리트 포장 복구 폭", Q.CutBlk => "보도블럭 복구 폭",
        Q.CutLines => "포장 절단", Q.Encase => "콘크리트 보호공", Q.Bore => "추진 굴착",
        _ => Q.NameOf(key, depthLimit).Replace("용수", "수중"),
    };

    public static List<Item> All(double depthLimit)
    {
        string lim = depthLimit.ToString("0.#", CultureInfo.InvariantCulture);
        var l = new List<Item>
        {
            new(Sta, "단면", "측점", ""), new(StaNo, "단면", "측점(STA. NO.)", ""), new(Method, "단면", "공법", ""), new(Surface, "단면", "지표 구분", ""),
            new(Gh, "단면", "지반고", "m"), new(GhL, "단면", "지반고(터파기 좌측 끝)", "m"), new(GhR, "단면", "지반고(터파기 우측 끝)", "m"),
            new(Il, "단면", "관저고", "m"), new(Crown, "단면", "관 상단고", "m"), new(Bottom, "단면", "터파기 바닥고", "m"),
            new(Q.Cover, "단면", "토피", "m"), new(Q.Depth, "단면", "터파기고", "m"), new(Q.TopWidth, "단면", "터파기 윗폭", "m"), new(Q.BotWidth, "단면", "터파기 바닥폭", "m"),
            new(Od, "단면", "관 외경", "m"), new(Pipes, "단면", "관 수", "열"), new(PipeArea, "단면", "관 단면적", "㎡"), new(Tape, "단면", "경고 테이프", "줄"),
            new(StaM, "단면", "누가거리", "m"), new(PipeCl, "단면", "관 중심고", "m"), new(WidthL, "단면", "터파기 윗폭(좌)", "m"), new(WidthR, "단면", "터파기 윗폭(우)", "m"),
            new(ProtT, "단면", "관 보호공 두께", "m"),
            new(WaterEl, "지층 · 수위", "지하수위", "m"), new(WaterDp, "지층 · 수위", "지하수위 깊이", "m"), new(WrEl, "지층 · 수위", "풍화암선 표고", "m"), new(SrEl, "지층 · 수위", "연암선 표고", "m"),
            new(Embed, "가시설", "흙막이 근입 깊이", "m"),
            new(Q.WallL, "가시설", "흙막이 높이(좌)", "m"), new(Q.WallR, "가시설", "흙막이 높이(우)", "m"), new(SumWall, "가시설", "흙막이 높이 합(양쪽)", "m"),
            new(SumExc, "터파기 합계", "터파기", "㎡"), new(SumDry, "터파기 합계", "터파기 육상", "㎡"), new(SumWet, "터파기 합계", "터파기 수중", "㎡"),
        };
        if (depthLimit > 0)
        {
            l.Add(new(SumLe, "터파기 합계", $"터파기 {lim}m이하", "㎡"));
            l.Add(new(SumGt, "터파기 합계", $"터파기 {lim}m초과", "㎡"));
            foreach (bool deep in new[] { false, true })
                foreach (bool wet in new[] { false, true })
                    l.Add(new(Dw(deep, wet), "터파기 합계", $"터파기 {(wet ? "수중" : "육상")} {lim}m{(deep ? "초과" : "이하")}", "㎡"));
        }
        for (int i = 0; i < Q.RockCount; i++) l.Add(new(SumRock + Q.RockCode[i], "터파기 합계", $"터파기 {Q.RockName[i]}", "㎡"));
        l.Add(new(SumRockAll, "터파기 합계", "터파기 암(토사 제외)", "㎡"));
        for (int i = 0; i < Q.RockCount; i++)
            foreach (bool wet in new[] { false, true })
                l.Add(new(Rw(i, wet), "터파기 지층 × 수중", $"터파기 {Q.RockName[i]} {(wet ? "수중" : "육상")}", "㎡"));
        if (depthLimit > 0)
            for (int i = 0; i < Q.RockCount; i++)
                foreach (bool deep in new[] { false, true })
                    l.Add(new(Rd(i, deep), "터파기 지층 × 깊이", $"터파기 {Q.RockName[i]} {lim}m{(deep ? "초과" : "이하")}", "㎡"));
        foreach (bool wet in new[] { false, true })
            foreach (bool deep in new[] { false, true })
                for (int i = 0; i < Q.RockCount; i++)
                {
                    string k = Q.Exc(wet, deep, i);
                    l.Add(new(k, "터파기 낱개", Practice(k, depthLimit), "㎡"));
                }
        l.Add(new(Q.Bore, "터파기 합계", Practice(Q.Bore, depthLimit), "㎡"));
        l.Add(new(SumBf, "되메우기", "되메우기 합계", "㎡"));
        l.Add(new(Q.Bed, "되메우기", Practice(Q.Bed, depthLimit), "㎡"));
        l.Add(new(Q.Zone, "되메우기", Practice(Q.Zone, depthLimit), "㎡"));
        l.Add(new(Q.Upper, "되메우기", Practice(Q.Upper, depthLimit), "㎡"));
        l.Add(new(SumBfPipe, "되메우기", "되메우기(관주위 + 관상단)", "㎡"));
        l.Add(new(Surplus, "되메우기", "잔토처리", "㎡"));
        l.Add(new(Q.Encase, "되메우기", Practice(Q.Encase, depthLimit), "㎡"));
        l.Add(new(SumPav, "포장", "포장 파취", "㎡"));
        foreach (string k in new[] { Q.PavAsp, Q.PavCon, Q.PavBlk }) l.Add(new(k, "포장", Practice(k, depthLimit), "㎡"));
        l.Add(new(Q.Subbase, "포장", "보조기층", "㎡"));
        l.Add(new(Frost, "포장", "동상방지층", "㎡"));
        l.Add(new(PaveT, "포장 층", "포장 두께 합", "m"));
        foreach (var (tex, nm) in LayKinds) l.Add(new(LayA(tex), "포장 층", nm + " 넓이", "㎡"));
        foreach (var (tex, nm) in LayKinds) l.Add(new(LayT(tex), "포장 층", nm + " 두께", "m"));
        l.Add(new(SumCut, "포장", "포장 복구 폭", "m"));
        foreach (string k in new[] { Q.CutAsp, Q.CutCon, Q.CutBlk }) l.Add(new(k, "포장", Practice(k, depthLimit), "m"));
        l.Add(new(Q.CutLines, "포장", Practice(Q.CutLines, depthLimit), "줄"));
        l.Add(new(SumAux, "부대공", "걸린 시설 합계", "줄"));
        l.Add(new(Q.Curb, "부대공", "연석", "줄"));
        foreach (string k in Q.AuxKeys) l.Add(new(k, "부대공", Q.NameOf(k), "줄"));
        return l;
    }

    public static string NameOf(string key, double depthLimit)
        => All(depthLimit).FirstOrDefault(i => i.Key == key)?.Name ?? Q.NameOf(key, depthLimit);

    /// <summary>글로 나오는 항목(숫자가 아님)인지.</summary>
    public static bool IsText(string key) => key is Sta or StaNo or Method or Surface;

    private static double GroundAt(SectionResult r, double x)
    {
        var g = r.Lines.FirstOrDefault(l => l.Key == "GROUND");
        if (g == null || g.Pts.Count < 2 || double.IsNaN(x)) return double.NaN;
        for (int i = 0; i + 1 < g.Pts.Count; i++)
        {
            var a = g.Pts[i]; var b = g.Pts[i + 1];
            if (x < a.X - 1e-9 || x > b.X + 1e-9 || b.X - a.X < 1e-12) continue;
            return a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
        }
        return double.NaN;
    }

    /// <summary>항목의 숫자 값(글 항목은 0 · 없는 값은 NaN).</summary>
    public static double Number(SectionResult r, string key)
    {
        double Exc(Func<string[], bool> pick) => r.Area.Where(kv => kv.Key.StartsWith("EXC.") && pick(kv.Key.Split('.'))).Sum(kv => kv.Value);
        var pipes = r.Circles.Where(c => c.Key == "PIPE").ToList();
        if (key.StartsWith(SumRock)) { string code = key[SumRock.Length..]; return Exc(p => p.Length > 3 && p[3] == code); }
        if (key.StartsWith("S.RW.")) { var q = key.Split('.'); return Exc(p => p.Length > 3 && p[3] == q[2] && p[1] == q[3]); }
        if (key.StartsWith("S.DW.")) { var q = key.Split('.'); return Exc(p => p.Length > 3 && p[2] == q[2] && p[1] == q[3]); }
        if (key.StartsWith("S.RD.")) { var q = key.Split('.'); return Exc(p => p.Length > 3 && p[3] == q[2] && p[2] == q[3]); }
        if (key.StartsWith("S.LAY.")) return LayerArea(r, key[6..]);
        if (key.StartsWith("I.THK.")) { string tex = key[6..]; return r.Layers.GroupBy(q => q.Name).Select(g => g.First()).Where(q => TrenchSketch.LayerTex(q.Name) == tex).Sum(q => q.Thk); }
        double LineAt(string lk) { var ln = r.Lines.FirstOrDefault(q => q.Key == lk); return ln == null || ln.Pts.Count < 2 ? double.NaN : Trench3D.ZAt(ln.Pts.Select(q => new Geom.P2(q.X, q.Y)).ToList(), 0); }
        return key switch
        {
            Gh => r.GroundCl,
            GhL => GroundAt(r, r.XLeft),
            GhR => GroundAt(r, r.XRight),
            Il => r.Invert,
            Crown => pipes.Count > 0 ? pipes.Max(c => c.Z + c.R) : double.NaN,
            Bottom => r.Bottom,
            Od => pipes.Select(c => 2 * c.R).DefaultIfEmpty(0).Max(),
            Pipes or Tape => pipes.Count,
            PipeArea => pipes.Sum(c => Math.PI * c.R * c.R),
            SumExc => r.ExcTotal,
            SumDry => Exc(p => p[1] == "DRY"),
            SumWet => Exc(p => p[1] == "WET"),
            SumLe => Exc(p => p[2] == "LE"),
            SumGt => Exc(p => p[2] == "GT"),
            SumRockAll => Exc(p => p.Length > 3 && p[3] != Q.RockCode[0]),
            SumBf => r.BackfillTotal,
            SumBfPipe => r.A(Q.Zone) + r.A(Q.Upper),
            Surplus => r.ExcTotal - r.A(Q.Upper),
            SumPav => r.A(Q.PavAsp) + r.A(Q.PavCon) + r.A(Q.PavBlk),
            SumCut => r.L(Q.CutAsp) + r.L(Q.CutCon) + r.L(Q.CutBlk),
            SumWall => r.L(Q.WallL) + r.L(Q.WallR),
            SumAux => r.L(Q.Curb) + Q.AuxKeys.Sum(k => r.L(k)),
            Frost => LayerArea(r, "FROST"),
            StaM => r.Station,
            PipeCl => pipes.Count > 0 ? pipes[0].Z : double.NaN,
            WidthL => double.IsNaN(r.XLeft) ? double.NaN : Math.Abs(r.XLeft),
            WidthR => double.IsNaN(r.XRight) ? double.NaN : Math.Abs(r.XRight),
            Embed => r.Embed,
            ProtT => r.ProtectT,
            WaterEl => LineAt("WATER"),
            WaterDp => r.GroundCl - LineAt("WATER"),
            WrEl => LineAt("STRATA1"),
            SrEl => LineAt("STRATA2"),
            PaveT => r.Layers.GroupBy(q => q.Name).Select(g => g.First()).Sum(q => q.Thk),
            _ => Q.IsLen(key) ? r.L(key) : r.A(key),
        };
    }

    private static double LayerArea(SectionResult r, string tex)
    {
        double sum = 0;
        foreach (var fl in r.Fills)
            if (fl.Key.StartsWith("LAY.") && TrenchSketch.LayerTex(fl.Key[4..]) == tex)
                foreach (var poly in fl.Polys)
                {
                    double a2 = 0;
                    for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var q = poly[(i + 1) % poly.Count]; a2 += p.X * q.Y - q.X * p.Y; }
                    sum += Math.Abs(a2) * 0.5;
                }
        return sum;
    }

    /// <summary>
    /// ★[JACK 1202 «지금 기준으로 뽑을 수 없는 값이 든 칸은 빨간색으로 — 예: 지층 모의를 안 했는데 지층 값이 든 양식»]
    /// 이 노선의 단면들을 보고, 항목마다 «지금은 뽑을 수 없는 까닭»을 돌려주는 함수를 만든다(뽑을 수 있으면 null).
    ///   · 지층(풍화암 · 연암 …) 값 — 지층선이 하나도 없으면 «지층 없음»
    ///   · 수중 · 지하수위 값 — 지하수위선이 하나도 없으면 «지하수위 없음»
    ///   · 포장 층 값 — 층을 정한 횡단이 하나도 없으면 «포장 층 없음»
    /// </summary>
    public static Func<string, string?> Missing(IEnumerable<SectionResult> secs)
    {
        var list = secs.ToList();
        bool hasStrata = list.Any(r => r.Lines.Any(l => l.Key is "STRATA1" or "STRATA2" or "LAYER") || r.Area.Any(kv => kv.Key.StartsWith("EXC.") && !kv.Key.EndsWith("." + Q.RockCode[0]) && kv.Value > 1e-9));
        bool hasWater = list.Any(r => r.Lines.Any(l => l.Key == "WATER") || r.Area.Any(kv => kv.Key.StartsWith("EXC.WET") && kv.Value > 1e-9));
        bool hasLayers = list.Any(r => r.Layers.Count > 0);
        return key =>
        {
            if (string.IsNullOrEmpty(key)) return null;
            var parts = key.Split('.');
            bool rock = key is WrEl or SrEl or SumRockAll || parts.Skip(1).Any(p => Array.IndexOf(Q.RockCode, p) > 0);
            bool wet = key is WaterEl or WaterDp or SumWet || parts.Contains("WET");
            bool lay = key is PaveT or Frost || key.StartsWith("S.LAY.") || key.StartsWith("I.THK.");
            if (rock && !hasStrata) return "지층 없음 → [지층 창]에서 지층을 넣으면 나옴";
            if (wet && !hasWater) return "지하수위 없음 → [지층 창]에서 지하수위를 넣으면 나옴";
            if (lay && !hasLayers) return "포장 층 없음 → 횡단 작성기에서 지표 · 포장 층을 정하면 나옴";
            return null;
        };
    }

    /// <summary>그 칸이 지금 뽑을 수 없는 값을 쓰는가 — 까닭(없으면 null). 수식은 쓰인 항목을 모두 본다.</summary>
    public static string? MissingOf(TableCellDef c, Func<string, string?> missing, double depthLimit)
    {
        if (c.Formula.Length > 0)
        {
            var items = All(depthLimit);
            foreach (string name in TableFormula.Names(c.Formula))
            {
                var it = items.FirstOrDefault(i => i.Name == name) ?? items.FirstOrDefault(i => i.Key == name);
                if (it == null) return $"«{name}» 항목 없음";
                if (missing(it.Key) is string why) return $"«{name}» — {why}";
            }
            return null;
        }
        return c.Key.Length > 0 ? missing(c.Key) : null;
    }

    /// <summary>수식의 [이름] → 값. 이름은 항목의 이름(또는 열쇠). 없는 이름은 null.</summary>
    public static Func<string, double?> Lookup(SectionResult r, double depthLimit)
    {
        var items = All(depthLimit);
        return name =>
        {
            var it = items.FirstOrDefault(i => i.Name == name) ?? items.FirstOrDefault(i => i.Key == name);
            if (it == null || IsText(it.Key)) return null;
            double v = Number(r, it.Key);
            return double.IsNaN(v) ? 0 : v;
        };
    }

    /// <summary>칸에 적는 글 — 글 칸은 그 글 · 값 칸은 항목 또는 수식의 값(자릿수 · 0 일 때의 글 · 단위).</summary>
    public static string CellText(SectionResult r, TableCellDef c, double depthLimit)
    {
        if (!c.IsValue) return c.Unit.Length > 0 && c.Text.Length == 0 ? c.Unit : c.Text;
        double v;
        if (c.Formula.Length > 0)
        {
            v = TableFormula.Eval(c.Formula, Lookup(r, depthLimit), out string err);
            if (err.Length > 0) return "#수식";
        }
        else
        {
            if (IsText(c.Key)) return Value(r, c.Key);
            // 옛 표(단위 · 자릿수를 안 정한 칸)는 그 항목의 기본 꼴 그대로
            if (c.Digits < 0 && c.Unit.Length == 0 && c.Zero == "-") return Value(r, c.Key);
            v = Number(r, c.Key);
        }
        int dg = c.Digits < 0 ? 2 : Math.Min(c.Digits, 6);
        string body = double.IsNaN(v) || Math.Abs(v) < 0.5 * Math.Pow(10, -dg) ? c.Zero : v.ToString("F" + dg, CultureInfo.InvariantCulture);
        return c.Unit.Length == 0 ? body : (body.Length > 0 ? body + " " : "") + c.Unit;
    }

    /// <summary>지표 구분 — 참고 도면의 구간 이름(ASP 포장 구간 · CONC 포장 구간 · 보도 구간 · 비포장 구간).</summary>
    private static string SurfaceOf(SectionResult r)
    {
        var s = new List<string>();
        if (r.A(Q.PavAsp) > 1e-9 || r.L(Q.CutAsp) > 1e-9) s.Add("ASP");
        if (r.A(Q.PavCon) > 1e-9 || r.L(Q.CutCon) > 1e-9) s.Add("CONC");
        if (r.A(Q.PavBlk) > 1e-9 || r.L(Q.CutBlk) > 1e-9) s.Add("보도");
        return s.Count == 0 ? "비포장 구간" : string.Join("+", s) + (s.Count == 1 && s[0] == "보도" ? " 구간" : " 포장 구간");
    }

    /// <summary>칸에 적는 글 — 숫자는 둘째 자리 · 0 이면 «-».</summary>
    public static string Value(SectionResult r, string key)
    {
        if (key == Sta) return r.Label;
        if (key == StaNo) return "STA. NO." + r.Label;
        if (key == Method) return MethodSpan.NameOf(r.Method);
        if (key == Surface) return SurfaceOf(r);
        double v = Number(r, key);
        if (double.IsNaN(v)) return "-";
        if (key is Gh or GhL or GhR or Il or Crown or Bottom or PipeCl or WaterEl or WrEl or SrEl or StaM) return v.ToString("0.00", CultureInfo.InvariantCulture);
        if (key is Pipes or Tape) return v > 0 ? v.ToString("0", CultureInfo.InvariantCulture) : "-";
        return v > 0.004 ? v.ToString("0.00", CultureInfo.InvariantCulture) : "-";
    }
}
