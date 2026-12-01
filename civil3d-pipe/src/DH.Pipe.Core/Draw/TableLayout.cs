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
/// ★[JACK 1201 «토적표도 별도 팝업창에서 우리가 표를 만들 수 있게 · 용어는 바꿀 수 있고 값은 드롭박스 · 열 추가 행 추가»]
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
}

/// <summary>토적표 칸에 넣을 수 있는 항목 전부(합집합) — 창의 드롭박스가 이 목록을 쓴다.</summary>
public static class TableItems
{
    public sealed record Item(string Key, string Group, string Name, string Unit);

    public const string Sta = "I.STA";
    public const string Gh = "I.GH";
    public const string Il = "I.IL";
    public const string Method = "I.METHOD";
    public const string Od = "I.OD";
    public const string SumExc = "S.EXC";
    public const string SumDry = "S.EXC.DRY";
    public const string SumWet = "S.EXC.WET";
    public const string SumLe = "S.EXC.LE";
    public const string SumGt = "S.EXC.GT";
    public const string SumRock = "S.EXC.R.";      // + 암 코드
    public const string SumBf = "S.BF";
    public const string Surplus = "S.SURPLUS";
    public const string SumPav = "S.PAV";

    public static List<Item> All(double depthLimit)
    {
        var l = new List<Item>
        {
            new(Sta, "단면", "측점", ""), new(Method, "단면", "공법", ""), new(Gh, "단면", "지반고", "m"), new(Il, "단면", "관저고", "m"),
            new(Q.Cover, "단면", "토피", "m"), new(Q.Depth, "단면", "터파기고", "m"), new(Q.TopWidth, "단면", "터파기 윗폭", "m"), new(Q.BotWidth, "단면", "터파기 바닥폭", "m"),
            new(Od, "단면", "관 외경", "m"), new(Q.WallL, "단면", "흙막이 높이(좌)", "m"), new(Q.WallR, "단면", "흙막이 높이(우)", "m"),
            new(SumExc, "터파기", "터파기 합계", "㎡"), new(SumDry, "터파기", "터파기 육상 합계", "㎡"), new(SumWet, "터파기", "터파기 용수 합계", "㎡"),
        };
        if (depthLimit > 0)
        {
            l.Add(new(SumLe, "터파기", $"터파기 {depthLimit:0.#}m이하 합계", "㎡"));
            l.Add(new(SumGt, "터파기", $"터파기 {depthLimit:0.#}m초과 합계", "㎡"));
        }
        for (int i = 0; i < Q.RockCount; i++) l.Add(new(SumRock + Q.RockCode[i], "터파기", $"터파기 {Q.RockName[i]} 합계", "㎡"));
        foreach (bool wet in new[] { false, true })
            foreach (bool deep in new[] { false, true })
                for (int i = 0; i < Q.RockCount; i++)
                {
                    string k = Q.Exc(wet, deep, i);
                    l.Add(new(k, "터파기", Q.NameOf(k, depthLimit), "㎡"));
                }
        l.Add(new(Q.Bore, "터파기", "추진 굴착", "㎡"));
        l.Add(new(SumBf, "되메우기", "되메우기 합계", "㎡"));
        l.Add(new(Q.Bed, "되메우기", Q.NameOf(Q.Bed), "㎡"));
        l.Add(new(Q.Zone, "되메우기", Q.NameOf(Q.Zone), "㎡"));
        l.Add(new(Q.Upper, "되메우기", Q.NameOf(Q.Upper), "㎡"));
        l.Add(new(Surplus, "되메우기", "잔토", "㎡"));
        l.Add(new(Q.Encase, "되메우기", Q.NameOf(Q.Encase), "㎡"));
        l.Add(new(SumPav, "포장", "포장 깨기 합계", "㎡"));
        foreach (string k in new[] { Q.PavAsp, Q.PavCon, Q.PavBlk, Q.Subbase }) l.Add(new(k, "포장", Q.NameOf(k), "㎡"));
        foreach (string k in new[] { Q.CutAsp, Q.CutCon, Q.CutBlk }) l.Add(new(k, "포장", Q.NameOf(k), "m"));
        l.Add(new(Q.CutLines, "포장", Q.NameOf(Q.CutLines), "줄"));
        l.Add(new(Q.Curb, "부대공", "연석", "줄"));
        foreach (string k in Q.AuxKeys) l.Add(new(k, "부대공", Q.NameOf(k), "줄"));
        return l;
    }

    public static string NameOf(string key, double depthLimit)
    {
        if (key.StartsWith("I.") || key.StartsWith("S.")) return All(depthLimit).FirstOrDefault(i => i.Key == key)?.Name ?? key;
        return Q.NameOf(key, depthLimit);
    }

    /// <summary>글로 나오는 항목(숫자가 아님)인지.</summary>
    public static bool IsText(string key) => key is Sta or Method;

    /// <summary>항목의 숫자 값(글 항목은 0).</summary>
    public static double Number(SectionResult r, string key)
    {
        double Exc(Func<string[], bool> pick) => r.Area.Where(kv => kv.Key.StartsWith("EXC.") && pick(kv.Key.Split('.'))).Sum(kv => kv.Value);
        if (key.StartsWith(SumRock)) { string code = key[SumRock.Length..]; return Exc(p => p.Length > 3 && p[3] == code); }
        return key switch
        {
            Gh => r.GroundCl,
            Il => r.Invert,
            Od => r.Circles.Where(c => c.Key == "PIPE").Select(c => 2 * c.R).DefaultIfEmpty(0).Max(),
            SumExc => r.ExcTotal,
            SumDry => Exc(p => p[1] == "DRY"),
            SumWet => Exc(p => p[1] == "WET"),
            SumLe => Exc(p => p[2] == "LE"),
            SumGt => Exc(p => p[2] == "GT"),
            SumBf => r.BackfillTotal,
            Surplus => r.ExcTotal - r.A(Q.Upper),
            SumPav => r.A(Q.PavAsp) + r.A(Q.PavCon) + r.A(Q.PavBlk),
            _ => Q.IsLen(key) ? r.L(key) : r.A(key),
        };
    }

    /// <summary>칸에 적는 글 — 숫자는 둘째 자리 · 0 이면 «-».</summary>
    public static string Value(SectionResult r, string key)
    {
        if (key == Sta) return r.Label;
        if (key == Method) return MethodSpan.NameOf(r.Method);
        double v = Number(r, key);
        if (key is Gh or Il) return v.ToString("0.00", CultureInfo.InvariantCulture);
        return v > 0.004 ? v.ToString("0.00", CultureInfo.InvariantCulture) : "-";
    }
}
