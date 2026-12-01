using System.Globalization;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>토적표의 한 칸 — <see cref="Key"/> 가 비면 글(<see cref="Text"/>), 있으면 그 항목의 값.</summary>
public sealed class TableCellDef
{
    public string Text { get; set; } = "";
    public string Key { get; set; } = "";
    public TableCellDef Clone() => new() { Text = Text, Key = Key };
}

/// <summary>
/// ★[JACK 1201 «토적표도 별도 팝업창에서 우리가 표를 만들 수 있게 · 용어는 바꿀 수 있고 · 열 추가 행 추가»]
/// 사용자가 잡은 토적표 모양 — 열 폭(종이 mm) · 줄 높이(종이 mm) · 칸. 노선 자료에 둔다(없으면 값이 있는 항목으로 저절로).
/// </summary>
public sealed class TableDef
{
    public List<double> ColW { get; set; } = new() { 42, 17 };
    public double RowH { get; set; } = 5;
    public List<List<TableCellDef>> Rows { get; set; } = new();

    public int Cols => ColW.Count;

    public TableDef Clone() => new() { ColW = ColW.ToList(), RowH = RowH, Rows = Rows.Select(r => r.Select(c => c.Clone()).ToList()).ToList() };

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
        ("실무 기본", "터파기 · 모래부설 · 관주위 · 관상단 · 잔토처리 · 포장 파취 · 복구 — 참고 과업에 가장 흔한 꼴",
            new[] { TableItems.Sta, TableItems.Gh, TableItems.Il, Q.Cover, TableItems.SumExc, Q.Bed, Q.Zone, Q.Upper, TableItems.Surplus, TableItems.SumPav, Q.Subbase, TableItems.SumCut }),
        ("지층 · 수중 구분", "터파기를 토사 · 풍화암 · 연암과 육상 · 수중으로 나눔",
            new[] { TableItems.Sta, TableItems.Rw(0, false), TableItems.Rw(0, true), TableItems.Rw(1, false), TableItems.Rw(1, true), TableItems.Rw(2, false), TableItems.Rw(2, true),
                    TableItems.SumRockAll, Q.Bed, Q.Zone, Q.Upper, TableItems.Surplus }),
        ("가시설 구간", "공법 · 터파기고 · 바닥폭 · 흙막이 높이",
            new[] { TableItems.Sta, TableItems.Method, Q.Depth, Q.BotWidth, Q.TopWidth, Q.WallL, Q.WallR, TableItems.SumWall, TableItems.SumExc, TableItems.SumBf, TableItems.Surplus }),
        ("포장 · 부대공", "지표 구분 · 포장 파취 · 보조기층 · 복구 폭 · 절단 · 연석 · 측구",
            new[] { TableItems.Sta, TableItems.Surface, Q.PavAsp, Q.PavCon, Q.PavBlk, Q.Subbase, Q.CutAsp, Q.CutCon, Q.CutBlk, Q.CutLines, Q.Curb,
                    Q.Aux(FeatureKind.GutterL), Q.Aux(FeatureKind.GutterU), Q.Aux(FeatureKind.StoneWall), Q.Aux(FeatureKind.RetainWall), Q.Aux(FeatureKind.Fence) }),
        ("단면 제원", "지반고 · 관저고 · 토피 · 폭 · 관",
            new[] { TableItems.Sta, TableItems.Method, TableItems.Gh, TableItems.GhL, TableItems.GhR, TableItems.Il, Q.Cover, Q.Depth, Q.TopWidth, Q.BotWidth, TableItems.Od, TableItems.Pipes }),
    };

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
            _ => Q.IsLen(key) ? r.L(key) : r.A(key),
        };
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
        if (key is Gh or GhL or GhR or Il or Crown or Bottom) return v.ToString("0.00", CultureInfo.InvariantCulture);
        if (key is Pipes or Tape) return v > 0 ? v.ToString("0", CultureInfo.InvariantCulture) : "-";
        return v > 0.004 ? v.ToString("0.00", CultureInfo.InvariantCulture) : "-";
    }
}
