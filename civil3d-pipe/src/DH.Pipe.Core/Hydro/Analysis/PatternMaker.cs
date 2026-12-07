using System.Globalization;
using System.Text;

namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>1시간 평균을 낼 날 — 모두 · 평일(월~금) · 주말(토 · 일). 공휴일은 따로 가리지 않는다.</summary>
public enum DayKind { All, Weekday, Weekend }

/// <summary>시각별 1시간 평균 24값(0~23시) · 평균에 쓴 날 수 · 알림.</summary>
public sealed record HourlyMean(double[] Values, int Days, List<string> Warnings);

/// <summary>
/// 패턴 만들기 결과 — 시각별(0~23시) 공급량 Q · AZP 수압 P · 누수량 L · 사용량 U 와 세 패턴 계수(값 ÷ 24시간 평균).
/// 유량 단위는 넣은 그대로(㎥/hr 를 넣으면 ㎥/hr) · 수압 m.
/// </summary>
public sealed class PatternResult
{
    public double[] Supply { get; init; } = new double[24];
    public double[] PressureM { get; init; } = new double[24];
    public double[] Leak { get; init; } = new double[24];
    public double[] Use { get; init; } = new double[24];
    public double[] SupplyFactor { get; init; } = new double[24];
    public double[] UseFactor { get; init; } = new double[24];
    public double[] LeakFactor { get; init; } = new double[24];
    /// <summary>야간최소유량(MNF) · 그 시각(0~23) — 야간 창(NightFrom ~ NightTo 시 칸, 두 끝 포함) 안의 가장 작은 값.</summary>
    public double Mnf { get; set; }
    public int MnfHour { get; set; }
    public int NightFrom { get; set; }
    public int NightTo { get; set; }
    /// <summary>야간사용량 · 야간누수량 L₀ = MNF − 야간사용량 · MNF 시각의 수압 P₀(m) · 수압-누수 지수 N1.</summary>
    public double NightUse { get; set; }
    public double L0 { get; set; }
    public double P0 { get; set; }
    public double N1 { get; set; }
    /// <summary>공급량보다 커서 자른 누수량의 합(양수) — 그 시각은 L = Q · U = 0 으로 둔다(모델에 넣어도 공급보다 많이 나가지 않게).</summary>
    public double ClippedLeak { get; set; }
    /// <summary>합 보존: ΣQ − (ΣU + ΣL) — 0 이어야 한다(자른 누수는 L 에서 이미 빠짐).</summary>
    public double Gap => Supply.Sum() - Use.Sum() - Leak.Sum();
    public bool Balanced => Math.Abs(Gap) <= 1e-9 * Math.Max(1, Math.Abs(Supply.Sum()));
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «패턴 만들기»] 유량계 시계열로 공급 · 사용 · 누수 패턴을 만드는 순수 계산 — 가이드북 06장 표 6.4.
///   1) 1시간 평균 24값(여러 날 평균 · 평일/주말 나눔) 2) MNF 시각과 L₀ = MNF − 야간사용량
///   3) L_h = L₀ × (P_h / P₀)^N1 · U_h = Q_h − L_h 4) 패턴 계수 = 시각값 ÷ 24시간 평균.
/// EPANET 패턴 꼴(HydroPattern)로 바꾸기 · .pat 파일 읽기/쓰기(Dr.Pipe · EPANET 꼴: 1줄 머리 · 2줄 설명(패턴 이름) · 그 뒤 줄마다 곱수)도 둔다.
/// </summary>
public static class PatternMaker
{
    /// <summary>
    /// 시계열(시각, 값) → 시각별 1시간 평균 24값. 한 날의 같은 시(예: 3:00 ~ 3:59)의 값을 먼저 평균하고, 그 시의 날별 평균을 다시 평균한다
    /// (날마다 기록 수가 달라도 날의 무게가 같게). 시각은 기록 간격의 시작으로 본다(3:45 기록 = 3시 칸).
    /// 빈 시는 앞뒤 시의 값으로 고리 꼴(23시 다음 0시) 직선 보간하고 알린다. 숫자가 아닌 값은 뺀다.
    /// </summary>
    public static HourlyMean HourlyMeans(IEnumerable<(DateTime Time, double Value)>? series, DayKind days = DayKind.All)
    {
        var warn = new List<string>();
        var perDay = new Dictionary<(DateTime Date, int Hour), (double Sum, int N)>();
        int bad = 0;
        foreach (var (t, v) in series ?? Enumerable.Empty<(DateTime, double)>())
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) { bad++; continue; }
            bool weekend = t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if ((days == DayKind.Weekday && weekend) || (days == DayKind.Weekend && !weekend)) continue;
            var k = (t.Date, t.Hour);
            perDay[k] = perDay.TryGetValue(k, out var o) ? (o.Sum + v, o.N + 1) : (v, 1);
        }
        if (bad > 0) warn.Add($"숫자가 아닌 값 {bad}개 — 뺌");
        var vals = new double[24];
        int nDays = perDay.Keys.Select(k => k.Date).Distinct().Count();
        if (perDay.Count == 0) { warn.Add(days == DayKind.All ? "유량 자료 없음 — 24값을 0 으로" : $"{(days == DayKind.Weekday ? "평일" : "주말")} 자료 없음 — 24값을 0 으로"); return new HourlyMean(vals, 0, warn); }
        var has = new bool[24];
        for (int h = 0; h < 24; h++)
        {
            var hs = perDay.Where(kv => kv.Key.Hour == h).Select(kv => kv.Value.Sum / kv.Value.N).ToList();
            if (hs.Count == 0) continue;
            vals[h] = hs.Average(); has[h] = true;
        }
        var empty = FillGaps(vals, has);
        if (empty.Count > 0) warn.Add($"자료 없는 시 {string.Join(", ", empty.Select(h => h + "시"))} — 앞뒤 시의 값으로 보간");
        if (nDays > 0 && perDay.GroupBy(kv => kv.Key.Date).Any(g => g.Count() < 24)) warn.Add("24시간이 다 차지 않은 날이 있음 — 그 날은 있는 시만 평균에 씀");
        return new HourlyMean(vals, nDays, warn);
    }

    /// <summary>
    /// ★[0.72 도킹 칸 «패턴 만들기»] 유량계 기록 글(CSV · 탭 · 세미콜론) → 시계열. 줄마다 «시각, 값» —
    ///   시각 = «2026-11-03 01:15» · «2026/11/03 1:15:00» · «2026.11.03 01:15» · 날짜와 시각이 두 칸으로 나뉜 것(«2026-11-03, 01:15, 12.3») ·
    ///   값 = 그 줄의 마지막 숫자 칸. 빈 줄 · 못 읽는 줄은 건너뛰고 수를 알린다(첫 줄이 못 읽는 줄이면 머리 줄로 보고 세지 않음). 쉼표가 소수점인 글(«12,3»)은 안 받는다.
    /// </summary>
    public static List<(DateTime Time, double Value)> ReadSeries(string? text, List<string>? warnings = null)
    {
        var res = new List<(DateTime, double)>();
        int bad = 0, lines = 0;
        var inv = CultureInfo.InvariantCulture;
        string[] fmts =
        {
            "yyyy-M-d H:m:s", "yyyy-M-d H:m", "yyyy/M/d H:m:s", "yyyy/M/d H:m", "yyyy.M.d H:m:s", "yyyy.M.d H:m",
            "yyyy-M-d'T'H:m:s", "yyyy-M-d'T'H:m", "yyyyMMdd HHmm", "yyyyMMddHHmm", "yyyyMMdd H:m", "yyyyMMdd H:m:s",
        };
        foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim().Trim('\uFEFF');
            if (line.Length == 0) continue;
            lines++;
            var cells = line.Split(new[] { ',', '\t', ';' }).Select(c => c.Trim().Trim('"')).Where(c => c.Length > 0).ToArray();
            if (cells.Length < 2 || !double.TryParse(cells[^1], NumberStyles.Float, inv, out double v) || !double.IsFinite(v)) { if (lines > 1) bad++; continue; }
            string when = string.Join(" ", cells.Take(cells.Length - 1).Take(2));
            if (!DateTime.TryParseExact(when, fmts, inv, DateTimeStyles.AllowWhiteSpaces, out var t)
                && !DateTime.TryParseExact(cells[0], fmts, inv, DateTimeStyles.AllowWhiteSpaces, out t)) { if (lines > 1) bad++; continue; }
            res.Add((t, v));
        }
        if (warnings != null)
        {
            if (bad > 0) warnings.Add($"못 읽은 줄 {bad}개(시각 · 숫자 아님) — 건너뜀");
            if (res.Count == 0) warnings.Add(lines == 0 ? "빈 파일" : "읽은 기록 없음 — 줄마다 «시각, 유량»(예: 2026-11-03 01:15, 12.3)");
        }
        return res;
    }

    /// <summary>시계열로 바로 — 1시간 평균(1단계)을 낸 뒤 <see cref="Make(IReadOnlyList{double}, IReadOnlyList{double}?, double, double, int, int)"/>.</summary>
    public static PatternResult Make(IEnumerable<(DateTime Time, double Flow)> flow, IReadOnlyList<double>? pressure24, double nightUse, double n1 = 1.0, DayKind days = DayKind.All,
        int nightFrom = 0, int nightTo = 5)
    {
        var hm = HourlyMeans(flow, days);
        var r = Make(hm.Values, pressure24, nightUse, n1, nightFrom, nightTo);
        r.Warnings.InsertRange(0, hm.Warnings);
        return r;
    }

    /// <summary>빈 시(has 거짓)를 앞뒤 시의 값으로 고리 꼴(23시 다음 0시) 직선 보간한다. 돌려줌 = 채운 시. 다 비었으면 아무것도 안 한다.</summary>
    private static List<int> FillGaps(double[] vals, bool[] has)
    {
        var empty = Enumerable.Range(0, vals.Length).Where(h => !has[h]).ToList();
        if (empty.Count == 0 || empty.Count == vals.Length) return empty.Count == vals.Length ? new List<int>() : empty;
        int n = vals.Length;
        foreach (int h in empty)
        {
            int a = h, b = h, da = 0, db = 0;
            do { a = (a + n - 1) % n; da++; } while (!has[a]);
            do { b = (b + 1) % n; db++; } while (!has[b]);
            vals[h] = vals[a] + (vals[b] - vals[a]) * da / (da + db);
        }
        return empty;
    }

    /// <summary>
    /// 1시간 공급량 24값(0~23시)과 AZP 수압 24값(m · 없으면 일정)으로 2~4단계.
    ///   · MNF 는 야간 창(nightFrom ~ nightTo 시 칸, 두 끝 포함 · 처음 값 0~5시 · 자정을 넘는 창도 됨) 안의 가장 작은 값 — 창 밖에 더 작은 값이 있으면 알린다.
    ///   · 누수가 공급량보다 큰 시각은 누수를 공급량으로 자르고(사용량 0) 알린다.
    ///   · 숫자가 아닌 공급량 · 수압은 앞뒤 시의 값으로 보간하고 알린다 · 음수 공급량은 0 으로.
    ///   · 평균이 0 인 패턴은 계수를 모두 1 로 둔다(알림).
    /// </summary>
    public static PatternResult Make(IReadOnlyList<double> hourlyQ, IReadOnlyList<double>? pressure24, double nightUse, double n1 = 1.0, int nightFrom = 0, int nightTo = 5)
    {
        var r = new PatternResult();
        if (hourlyQ == null || hourlyQ.Count != 24)
        {
            r.Warnings.Add($"공급량은 24값(0~23시)이어야 함 — 받은 값 {hourlyQ?.Count ?? 0}개 · 패턴을 못 만듦");
            Fill(r.SupplyFactor, 1); Fill(r.UseFactor, 1); Fill(r.LeakFactor, 1);
            return r;
        }
        if (!(n1 > 0) || !double.IsFinite(n1)) { r.Warnings.Add($"N1 이 0 이하이거나 숫자가 아님({n1}) — 처음 값 1.0 으로"); n1 = 1.0; }
        if (!(nightUse >= 0) || !double.IsFinite(nightUse)) { r.Warnings.Add($"야간사용량이 음수 · 숫자 아님({nightUse}) — 0 으로"); nightUse = 0; }
        if (nightFrom is < 0 or > 23 || nightTo is < 0 or > 23) { r.Warnings.Add($"야간 창({nightFrom}~{nightTo}시)이 0~23 밖 — 처음 값 0~5시로"); nightFrom = 0; nightTo = 5; }
        var hasQ = new bool[24];
        int negQ = 0;
        for (int h = 0; h < 24; h++)
        {
            double q = hourlyQ[h];
            hasQ[h] = double.IsFinite(q);
            if (hasQ[h] && q < 0) { negQ++; q = 0; }
            r.Supply[h] = hasQ[h] ? q : 0;
        }
        if (!hasQ.Any(x => x))
        {
            r.Warnings.Add("공급량 24값이 모두 숫자가 아님 — 패턴을 못 만듦");
            Fill(r.SupplyFactor, 1); Fill(r.UseFactor, 1); Fill(r.LeakFactor, 1);
            return r;
        }
        var badQ = FillGaps(r.Supply, hasQ);
        if (badQ.Count > 0) r.Warnings.Add($"숫자가 아닌 공급량 {string.Join(", ", badQ.Select(h => h + "시"))} — 앞뒤 시의 값으로 보간");
        if (negQ > 0) r.Warnings.Add($"음수 공급량 {negQ}시 — 0 으로");
        bool flatP = pressure24 == null || pressure24.Count != 24;
        if (pressure24 != null && pressure24.Count != 24) r.Warnings.Add($"수압은 24값이어야 함(받은 값 {pressure24.Count}개) — 수압을 일정으로 봄");
        if (!flatP)
        {
            var hasP = new bool[24];
            for (int h = 0; h < 24; h++) { hasP[h] = double.IsFinite(pressure24![h]); r.PressureM[h] = hasP[h] ? pressure24[h] : 0; }
            if (!hasP.Any(x => x)) { r.Warnings.Add("수압 24값이 모두 숫자가 아님 — 수압을 일정으로 봄"); flatP = true; }
            else
            {
                var badP = FillGaps(r.PressureM, hasP);
                if (badP.Count > 0) r.Warnings.Add($"숫자가 아닌 수압 {string.Join(", ", badP.Select(h => h + "시"))} — 앞뒤 시의 값으로 보간");
            }
        }
        if (flatP) for (int h = 0; h < 24; h++) r.PressureM[h] = 1;
        // 2) MNF · L₀ — 야간 창 안
        var window = new List<int>();
        for (int h = nightFrom; ; h = (h + 1) % 24) { window.Add(h); if (h == nightTo) break; }
        int mh = window[0];
        foreach (int h in window) if (r.Supply[h] < r.Supply[mh]) mh = h;
        int all = 0;
        for (int h = 1; h < 24; h++) if (r.Supply[h] < r.Supply[all]) all = h;
        if (r.Supply[all] < r.Supply[mh] - 1e-12)
            r.Warnings.Add($"야간 창({nightFrom}~{nightTo}시) 밖 {all}시의 공급량({r.Supply[all]:0.###})이 MNF({r.Supply[mh]:0.###}, {mh}시)보다 작음 — 자료 · 창 확인");
        r.MnfHour = mh; r.Mnf = r.Supply[mh]; r.NightUse = nightUse; r.N1 = n1; r.NightFrom = nightFrom; r.NightTo = nightTo;
        double l0 = r.Mnf - nightUse;
        if (l0 < 0) { r.Warnings.Add($"야간사용량({nightUse:0.###})이 MNF({r.Mnf:0.###})보다 큼 — 야간누수량 L₀ 를 0 으로"); l0 = 0; }
        r.L0 = l0;
        double p0 = r.PressureM[mh];
        if (!flatP && !(p0 > 0)) { r.Warnings.Add($"MNF 시각({mh}시)의 수압이 0 이하({p0}) — 누수를 수압과 무관하게(일정) 봄"); flatP = true; }
        r.P0 = flatP ? 0 : p0;
        // 3) L_h · U_h — 누수가 공급량보다 크면 누수를 공급량으로 자른다(사용량 0)
        var over = new List<int>();
        for (int h = 0; h < 24; h++)
        {
            double ratio = flatP ? 1 : Math.Max(0, r.PressureM[h]) / p0;
            double l = l0 * Math.Pow(ratio, n1);
            if (l > r.Supply[h]) { over.Add(h); r.ClippedLeak += l - r.Supply[h]; l = r.Supply[h]; }
            r.Leak[h] = l;
            r.Use[h] = r.Supply[h] - l;
        }
        if (flatP) for (int h = 0; h < 24; h++) r.PressureM[h] = pressure24 is { Count: 24 } && double.IsFinite(pressure24[h]) ? pressure24[h] : 0;
        if (over.Count > 0) r.Warnings.Add($"누수가 공급량보다 큰 시 {string.Join(", ", over.Select(h => h + "시"))} — 누수를 공급량으로 자르고 사용량 0(자른 누수 합 {r.ClippedLeak:0.###})");
        // 4) 계수
        Factors(r.Supply, r.SupplyFactor, "공급량", r.Warnings);
        Factors(r.Use, r.UseFactor, "사용량", r.Warnings);
        Factors(r.Leak, r.LeakFactor, "누수량", r.Warnings);
        return r;
    }

    private static void Fill(double[] a, double v) { for (int i = 0; i < a.Length; i++) a[i] = v; }

    private static void Factors(double[] v, double[] f, string what, List<string> warn)
    {
        double mean = v.Average();
        if (!(mean > 0)) { Fill(f, 1); warn.Add($"{what} 24시간 평균이 0 이하 — 계수를 모두 1 로"); return; }
        for (int h = 0; h < 24; h++) f[h] = v[h] / mean;
    }

    /// <summary>
    /// EPANET 패턴 꼴로 — 공급량 · 사용량 · 누수량 패턴(이름 = 앞붙임 + SUPPLY · USE · LEAK, 31바이트 안).
    /// 누수를 emitter 로 넣었으면 누수 패턴은 쓰지 않는다(EPANET 이 수압으로 셈 — 가이드북 2.19 구현 메모).
    /// net 을 주면 관망에 이미 있는 패턴 이름과도 겹치지 않게 한다(겹치면 뒤에 번호). 설명은 CP949(.pat 글자표)에 있는 글자만 쓴다.
    /// </summary>
    public static (HydroPattern Supply, HydroPattern Use, HydroPattern Leak) ToPatterns(PatternResult r, string prefix = "", HydroNet? net = null)
    {
        var used = new HashSet<string>(net?.Patterns.Select(p => p.Id) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        string Id(string s) => HydroNames.Safe(prefix.Trim().Length > 0 ? prefix.Trim() + "_" + s : s, used);
        return (new HydroPattern { Id = Id("SUPPLY"), Description = "공급량 패턴(유량계)", Mult = r.SupplyFactor.ToList() },
                new HydroPattern { Id = Id("USE"), Description = "사용량 패턴(공급량 - 누수량)", Mult = r.UseFactor.ToList() },
                new HydroPattern { Id = Id("LEAK"), Description = $"누수량 패턴(L0 × (P/P0)^{r.N1:0.##})", Mult = r.LeakFactor.ToList() });
    }

    /// <summary>.pat 글 — 1줄 «EPANET Pattern Data» · 2줄 설명(없으면 이름) · 그 뒤 줄마다 곱수(EPANET 패턴 편집기 · Dr.Pipe 와 같은 꼴).</summary>
    public static string PatText(HydroPattern p)
    {
        var sb = new StringBuilder();
        sb.Append("EPANET Pattern Data\r\n");
        sb.Append((p.Description.Trim().Length > 0 ? p.Description.Trim() : p.Id).Replace('\r', ' ').Replace('\n', ' ')).Append("\r\n");
        foreach (double m in p.Mult) sb.Append(m.ToString("0.######", CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// .pat 글 읽기 — 1줄은 머리(건너뜀) · 2줄은 설명(Dr.Pipe 는 패턴 이름 — EPANET 이름으로 쓸 수 있으면 id 가 비었을 때 이름으로) ·
    /// 3줄부터 곱수(한 줄에 여럿이어도 공백 · 탭 · 쉼표로 나눠 읽음 · «;» 뒤는 주석). 못 읽는 조각은 빼고 알린다.
    /// </summary>
    public static HydroPattern ParsePat(string text, string id = "", List<string>? warnings = null)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
        string desc = lines.Length > 1 ? lines[1].Trim() : "";
        var p = new HydroPattern { Id = id.Length > 0 ? id : HydroNames.Valid(desc) ? desc : "", Description = desc };
        int bad = 0;
        for (int i = 2; i < lines.Length; i++)
        {
            string l = lines[i];
            int c = l.IndexOf(';');
            if (c >= 0) l = l[..c];
            foreach (string tok in l.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) p.Mult.Add(v); else bad++;
        }
        if (lines.Length < 3 || p.Mult.Count == 0) warnings?.Add("패턴 곱수 없음 — .pat 은 1줄 머리 · 2줄 설명 · 3줄부터 곱수");
        if (bad > 0) warnings?.Add($"못 읽은 곱수 {bad}개 — 뺌");
        return p;
    }

    /// <summary>.pat 파일 쓰기 — EPANET 프로그램과 같은 글자표(윈도우 ANSI · 한국어 = CP949).</summary>
    public static void WritePat(string path, HydroPattern p) => File.WriteAllText(path, PatText(p), HydroRunner.InpEncoding());

    /// <summary>.pat 파일 읽기 — UTF-8 BOM 이 있으면 UTF-8, 아니면 윈도우 ANSI(CP949).</summary>
    public static HydroPattern ReadPat(string path, string id = "", List<string>? warnings = null) => ParsePat(File.ReadAllText(path, HydroRunner.InpEncoding()), id, warnings);
}
