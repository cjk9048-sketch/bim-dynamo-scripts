namespace DH.Pipe.Core.Hydro;

// ★ 관망 진단 ③ 수질 — 잔류염소 수체반응계수(Kb) · 수질 기초진단(기준 견주기 · 위반율 · 변동률) · 일반진단(수질안전성 평가).
//   «설명서» = Dr.Pipe 2.0 사용자 설명서(58 ~ 62 · 89 ~ 104쪽) · «핸드북» = 유수율 제고 관리 핸드북 6.4.4.
//   단위: 모든 값은 mg/L(일반세균 CFU/mL · 탁도 NTU · pH 무차원 · 대장균류는 검출 = 1 이상 · 불검출 = 0).
//   총트리할로메탄 · 할로아세틱에시드도 mg/L 로 넣는다(안전성 조건값 표의 ㎍/L 경계를 mg/L 로 바꿔 적음 — 100 ㎍/L = 0.1 mg/L).

/// <summary>수질 항목 14개(설명서 91쪽 수질안전성 평가 항목 차례).</summary>
public enum WqItem { FreeChlorine, Hpc, EColi, TotalColiform, Iron, Copper, Manganese, Zinc, Turbidity, Thm, Haa, Ammonia, Chloride, Ph }

/// <summary>조건값 구간 한 줄 — [From, To) 처럼 양 끝 포함 여부를 따로 · 그 구간의 조건값(0 ~ 1).</summary>
public sealed record WqBand(double From, double To, double Value, bool FromInclusive = true, bool ToInclusive = false)
{
    /// <summary>값이 이 구간에 드는가.</summary>
    public bool Contains(double v) =>
        (FromInclusive ? v >= From - 1e-12 : v > From + 1e-12) && (ToInclusive ? v <= To + 1e-12 : v < To - 1e-12);
}

/// <summary>수질기준 한 항목 — 아래 값 · 위 값(없으면 null) · 검출 여부만 보는가 · 기준 글.</summary>
public sealed record WqStandard(double? Min, double? Max, bool DetectOnly, string Text);

/// <summary>수질 진단 기준 — 기준표 · 가중치 · 조건값 표. 모두 바꿀 수 있다.</summary>
public sealed class WqOptions
{
    /// <summary>
    /// 수질기준 — 처음 값 근거: 설명서 89 ~ 90쪽 «수도꼭지 수질검사 항목» 표(잔류염소 0.1 ~ 4.0 · 일반세균 100 CFU/mL · 대장균류 불검출 · 철 0.3 · 구리 1.0 ·
    /// 아연 3.0 · 망간 0.05 · 암모니아성 질소 0.5 · 염소이온 250 · THM 0.1 · HAA 0.1 · 탁도 0.5 NTU · pH 5.8 ~ 8.5).
    /// 설명서 93 · 99쪽 화면의 기준 칸은 망간 0.3 · 탁도 1 NTU · 잔류염소 «4.0 이하»만으로 다름(정수장 기준으로 보임 — 확인 필요).
    /// </summary>
    public Dictionary<WqItem, WqStandard> Standards { get; set; } = new()
    {
        [WqItem.FreeChlorine] = new(0.1, 4.0, false, "0.1 ~ 4.0 mg/L"),
        [WqItem.Hpc] = new(null, 100, false, "100 CFU/mL 이하"),
        [WqItem.EColi] = new(null, null, true, "불검출/100 mL"),
        [WqItem.TotalColiform] = new(null, null, true, "불검출/100 mL"),
        [WqItem.Iron] = new(null, 0.3, false, "0.3 mg/L 이하"),
        [WqItem.Copper] = new(null, 1.0, false, "1.0 mg/L 이하"),
        [WqItem.Manganese] = new(null, 0.05, false, "0.05 mg/L 이하"),
        [WqItem.Zinc] = new(null, 3.0, false, "3.0 mg/L 이하"),
        [WqItem.Turbidity] = new(null, 0.5, false, "0.5 NTU 이하"),
        [WqItem.Thm] = new(null, 0.1, false, "0.1 mg/L 이하"),
        [WqItem.Haa] = new(null, 0.1, false, "0.1 mg/L 이하"),
        [WqItem.Ammonia] = new(null, 0.5, false, "0.5 mg/L 이하"),
        [WqItem.Chloride] = new(null, 250, false, "250 mg/L 이하"),
        [WqItem.Ph] = new(5.8, 8.5, false, "5.8 ~ 8.5"),
    };

    /// <summary>
    /// 수질안전성 가중치 — 처음 값 근거: 설명서 91쪽 표(합 1.00) · 100쪽 화면 «가중치 설정»과 같음.
    /// (핸드북 6.4.4 표 6.6 은 13항목 다른 가중치 — 쓰려면 바꿔 넣을 것.)
    /// </summary>
    public Dictionary<WqItem, double> Weights { get; set; } = new()
    {
        [WqItem.FreeChlorine] = 0.11, [WqItem.Hpc] = 0.10, [WqItem.EColi] = 0.12, [WqItem.TotalColiform] = 0.12,
        [WqItem.Iron] = 0.04, [WqItem.Copper] = 0.04, [WqItem.Manganese] = 0.03, [WqItem.Zinc] = 0.04,
        [WqItem.Turbidity] = 0.10, [WqItem.Thm] = 0.10, [WqItem.Haa] = 0.10, [WqItem.Ammonia] = 0.03,
        [WqItem.Chloride] = 0.02, [WqItem.Ph] = 0.05,
    };

    /// <summary>
    /// 구간별 조건값 — 처음 값 근거: 설명서 91쪽 표 그대로(경계는 93쪽 화면 글처럼 «a 이상 ~ b 미만»).
    /// 원문 그대로 둔 곳: 잔류염소 4.0 은 «4.0 이상 → 0»(표) · pH 는 «5.8 이하, 8.3 이상 → 0»(기준표의 8.5 와 다름) ·
    /// 망간 «0.015 ~ 0.005 → 0.75»는 0.005 이상 ~ 0.015 미만으로 읽음 · HAA 는 80 ㎍/L 에서 0(기준표는 0.1 mg/L).
    /// </summary>
    public Dictionary<WqItem, List<WqBand>> Bands { get; set; } = DefaultBands();

    /// <summary>
    /// 빠진 항목이 있을 때 점수를 있는 항목의 가중치 합으로 나눠 100점 만점으로 맞출까 — 처음 값 true.
    /// 근거 없음 — 내 판단(원식은 Σ(조건값 × 가중치) × 100 · 14항목이 다 있으면 같은 값. 일반 지역은 미생물 4항목만 검사하므로(설명서 90쪽) 안 맞추면 늘 45점 아래).
    /// </summary>
    public bool NormalizeMissing { get; set; } = true;

    private static Dictionary<WqItem, List<WqBand>> DefaultBands()
    {
        const double Inf = double.PositiveInfinity, NInf = double.NegativeInfinity;
        // 다섯 칸짜리(값이 클수록 나쁨) — 경계 b1 > b2 > b3 > b4 : [b1,∞) 0 · [b2,b1) 0.25 · [b3,b2) 0.5 · [b4,b3) 0.75 · (−∞,b4) 1
        static List<WqBand> Five(double b1, double b2, double b3, double b4) => new()
        {
            new(b1, Inf, 0.00), new(b2, b1, 0.25), new(b3, b2, 0.50), new(b4, b3, 0.75), new(NInf, b4, 1.00),
        };
        return new()
        {
            [WqItem.FreeChlorine] = new() { new(4.0, Inf, 0.00), new(1.0, 4.0, 0.25), new(0.7, 1.0, 0.50), new(0.4, 0.7, 0.75), new(0.1, 0.4, 1.00), new(NInf, 0.1, 0.00) },
            // 100 이상 0 · 100 미만(검출) 0.5 · N.D.(0) 1
            [WqItem.Hpc] = new() { new(100, Inf, 0.00), new(0, 100, 0.50, FromInclusive: false), new(NInf, 0, 1.00, ToInclusive: true) },
            [WqItem.EColi] = new() { new(0, Inf, 0.00, FromInclusive: false), new(NInf, 0, 1.00, ToInclusive: true) },
            [WqItem.TotalColiform] = new() { new(0, Inf, 0.00, FromInclusive: false), new(NInf, 0, 1.00, ToInclusive: true) },
            [WqItem.Iron] = Five(0.3, 0.15, 0.075, 0.03),
            [WqItem.Copper] = Five(1.0, 0.6, 0.3, 0.1),
            [WqItem.Manganese] = Five(0.05, 0.03, 0.015, 0.005),
            [WqItem.Zinc] = Five(3.0, 1.5, 0.75, 0.3),
            [WqItem.Turbidity] = Five(0.5, 0.4, 0.25, 0.1),
            [WqItem.Thm] = Five(0.1, 0.06, 0.03, 0.01),      // 100 · 60 · 30 · 10 ㎍/L
            [WqItem.Haa] = Five(0.08, 0.05, 0.03, 0.01),     // 80 · 50 · 30 · 10 ㎍/L
            [WqItem.Ammonia] = Five(0.5, 0.3, 0.15, 0.05),
            [WqItem.Chloride] = Five(250, 150, 75, 30),
            [WqItem.Ph] = new() { new(NInf, 5.8, 0.00, ToInclusive: true), new(5.8, 8.3, 1.00, FromInclusive: false), new(8.3, Inf, 0.00) },
        };
    }
}

/// <summary>수질 측정 한 번 — 지점(노드ID 나 지점명) · 채수일(모르면 null) · 항목 → 값.</summary>
public sealed record WqSample(string Point, DateTime? Date, IReadOnlyDictionary<WqItem, double> Values);

/// <summary>
/// 기초진단 한 줄(지점 × 항목) — 측정 수 · 평균 · 최소 · 최대 · 표준편차(표본 · n−1) · 변동계수(표준편차 ÷ 평균 · 설명서 93쪽 되짚음) ·
/// 위반 수 · 수질위반율(%) · 기준 글.
/// </summary>
public sealed record WqItemStats(string Point, WqItem Item, int Count, double Mean, double Min, double Max, double StdDev, double Cv,
    int Violations, double ViolationPct, string Standard);

/// <summary>
/// 수질안전성 평가 한 지점 — 점수(0 ~ 100) · 등급(1 ~ 4 · 점수 없으면 0) · 등급 글 · 항목별 조건값 · 빠진 항목.
/// </summary>
public sealed record WqSafety(string Point, double Score, int Grade, string GradeText, IReadOnlyDictionary<WqItem, double> Conditions, IReadOnlyList<WqItem> Missing);

/// <summary>수질 진단 계산.</summary>
public static class WaterQualityDiag
{
    /// <summary>항목 이름(화면 글).</summary>
    public static string Name(WqItem i) => i switch
    {
        WqItem.FreeChlorine => "잔류염소", WqItem.Hpc => "일반세균", WqItem.EColi => "대장균", WqItem.TotalColiform => "총대장균군",
        WqItem.Iron => "철", WqItem.Copper => "구리", WqItem.Manganese => "망간", WqItem.Zinc => "아연", WqItem.Turbidity => "탁도",
        WqItem.Thm => "총트리할로메탄", WqItem.Haa => "할로아세틱에시드", WqItem.Ammonia => "암모니아성 질소", WqItem.Chloride => "염소이온",
        _ => "pH",
    };

    /// <summary>항목 단위(화면 글).</summary>
    public static string Unit(WqItem i) => i switch
    {
        WqItem.Hpc => "CFU/mL", WqItem.EColi or WqItem.TotalColiform => "검출 1 · 불검출 0", WqItem.Turbidity => "NTU", WqItem.Ph => "", _ => "mg/L",
    };

    // ── 잔류염소 수체반응계수 ─────────────────────────────

    /// <summary>
    /// 병 시험(시간 h · 잔류염소 mg/L)으로 Kb(1/hr) — 1차 감쇄 C(t) = C0·e^(Kb·t) 를 ln C 의 곧은 맞춤(절편도 맞춤)으로.
    /// 근거: 설명서 58 ~ 60쪽 «상관그래프로 Kb 산정» + 61쪽 «5도.txt» 자료로 −0.0020(화면 값) 재현. 점이 둘 미만이면 NaN.
    /// </summary>
    public static double BottleKb(IReadOnlyList<(double Hours, double ChlorineMgL)> data)
    {
        var pts = data.Where(d => double.IsFinite(d.Hours) && d.ChlorineMgL > 0).Select(d => (X: d.Hours, Y: Math.Log(d.ChlorineMgL))).ToList();
        if (pts.Count < 2) return double.NaN;
        double mx = pts.Average(p => p.X), my = pts.Average(p => p.Y);
        double sxx = pts.Sum(p => (p.X - mx) * (p.X - mx));
        return sxx > 0 ? pts.Sum(p => (p.X - mx) * (p.Y - my)) / sxx : double.NaN;
    }

    /// <summary>
    /// 온도 보정 맞춤 — ln|Kb| = A + B·(1000/T)(T = ℃ + 273.15 K)의 최소제곱(아레니우스 꼴). 근거: 설명서 58 · 62쪽 «Arrhenius equation» ·
    /// 화면 그래프 축(1000/T · ln Kb) · 노트 되짚음(5 · 18 · 25 ℃ → 13 ℃ −0.0042 재현). 온도가 다른 점이 둘 미만이면 NaN.
    /// </summary>
    public static (double A, double B) ArrheniusFit(IReadOnlyList<(double TempC, double Kb)> points)
    {
        var pts = points.Where(p => double.IsFinite(p.TempC) && double.IsFinite(p.Kb) && p.Kb != 0)
            .Select(p => (X: 1000 / (p.TempC + 273.15), Y: Math.Log(Math.Abs(p.Kb)))).ToList();
        if (pts.Count < 2) return (double.NaN, double.NaN);
        double mx = pts.Average(p => p.X), my = pts.Average(p => p.Y);
        double sxx = pts.Sum(p => (p.X - mx) * (p.X - mx));
        if (sxx <= 0) return (double.NaN, double.NaN);
        double b = pts.Sum(p => (p.X - mx) * (p.Y - my)) / sxx;
        return (my - b * mx, b);
    }

    /// <summary>
    /// 그 온도(℃)의 Kb(1/hr · 감쇄라 음수) = −exp(A + B·1000/T). 점이 하나뿐이면 그 값(온도 보정 못 함) · 없으면 NaN.
    /// 단위: 설명서 화면은 1/hr 로 보임 — EPANET 의 Global Bulk 계수는 1/day 라 넣을 때는 <see cref="PerDay"/>(× 24 · 확인 필요).
    /// </summary>
    public static double KbAt(IReadOnlyList<(double TempC, double Kb)> points, double tempC)
    {
        var ok = points.Where(p => double.IsFinite(p.TempC) && double.IsFinite(p.Kb) && p.Kb != 0).ToList();
        if (ok.Count == 0) return double.NaN;
        if (ok.Select(p => p.TempC).Distinct().Count() < 2) return -ok.Average(p => Math.Abs(p.Kb));      // ★[중간 점검 1209] 온도가 한 가지뿐일 때 첫 점만 쓰던 것 → 같은 온도 점들의 Kb 평균
        var (a, b) = ArrheniusFit(ok);
        return -Math.Exp(a + b * 1000 / (tempC + 273.15));
    }

    /// <summary>1/hr → 1/day(× 24).</summary>
    public static double PerDay(double kbPerHour) => kbPerHour * 24;

    // ── 기초진단 ──────────────────────────────────────────

    /// <summary>수질기준 위반율(%) = 위반횟수 ÷ 측정횟수 × 100(설명서 89쪽 식). 측정이 없으면 NaN.</summary>
    public static double ViolationPct(int violations, int count) => count > 0 ? 100.0 * violations / count : double.NaN;

    /// <summary>수질변동률(%) = (관로수질 − 정수장수질) ÷ 정수장수질 × 100(설명서 89쪽 식). 정수장 값이 0 이면 NaN.</summary>
    public static double FluctuationPct(double pipeValue, double plantValue) =>
        plantValue != 0 && double.IsFinite(plantValue) && double.IsFinite(pipeValue) ? 100 * (pipeValue - plantValue) / plantValue : double.NaN;

    /// <summary>기준 위반인가 — 위 값 초과 · 아래 값 미만 · 검출 항목은 0 보다 크면 위반. 기준이 없는 항목은 false.</summary>
    public static bool Violates(WqItem item, double value, WqOptions? o = null)
    {
        o ??= new WqOptions();
        if (!double.IsFinite(value) || !o.Standards.TryGetValue(item, out var s)) return false;
        if (s.DetectOnly) return value > 0;
        return (s.Max is double mx && value > mx + 1e-12) || (s.Min is double mn && value < mn - 1e-12);
    }

    /// <summary>기초진단 — 지점 × 항목마다 통계 · 위반 수 · 수질위반율(지점 · 항목 차례). 기간 고르기는 넣기 전에 걸러서.</summary>
    public static List<WqItemStats> Basic(IEnumerable<WqSample> samples, WqOptions? o = null)
    {
        o ??= new WqOptions();
        var res = new List<WqItemStats>();
        var rows = samples.SelectMany(s => s.Values.Where(v => double.IsFinite(v.Value)).Select(v => (Point: s.Point ?? "", Item: v.Key, v.Value)));
        foreach (var g in rows.GroupBy(r => (r.Point, r.Item)).OrderBy(g => g.Key.Point, StringComparer.Ordinal).ThenBy(g => g.Key.Item))
        {
            var xs = g.Select(r => r.Value).ToList();
            double mean = xs.Average();
            double sd = xs.Count > 1 ? Math.Sqrt(xs.Sum(x => (x - mean) * (x - mean)) / (xs.Count - 1)) : 0;
            int viol = xs.Count(x => Violates(g.Key.Item, x, o));
            string std = o.Standards.TryGetValue(g.Key.Item, out var s) ? s.Text : "";
            res.Add(new WqItemStats(g.Key.Point, g.Key.Item, xs.Count, mean, xs.Min(), xs.Max(), sd, mean != 0 ? sd / mean : double.NaN,
                viol, ViolationPct(viol, xs.Count), std));
        }
        return res;
    }

    // ── 일반진단 = 수질안전성 평가 ─────────────────────────

    /// <summary>그 값의 조건값(0 ~ 1) — 맞는 구간이 없으면 NaN.</summary>
    public static double Condition(WqItem item, double value, WqOptions? o = null)
    {
        o ??= new WqOptions();
        if (!double.IsFinite(value) || !o.Bands.TryGetValue(item, out var bands)) return double.NaN;
        foreach (var b in bands) if (b.Contains(value)) return b.Value;
        return double.NaN;
    }

    /// <summary>점수 → 등급(1 ~ 4) — 75 이상 Ⅰ · 50 이상 Ⅱ · 25 이상 Ⅲ · 그 아래 Ⅳ(설명서 90쪽 표 · «Ⅰ등급 기준 75점»). 점수가 없으면 0.</summary>
    public static int GradeOf(double score)
    {
        if (!double.IsFinite(score)) return 0;
        return score >= 75 - 1e-9 ? 1 : score >= 50 - 1e-9 ? 2 : score >= 25 - 1e-9 ? 3 : 4;
    }

    /// <summary>등급 글 — «Ⅰ 양호» · «Ⅱ 적정» · «Ⅲ 미흡» · «Ⅳ 부족»(설명서 90쪽). 0 이면 «평가 못 함».</summary>
    public static string GradeText(int grade) => grade switch { 1 => "Ⅰ 양호", 2 => "Ⅱ 적정", 3 => "Ⅲ 미흡", 4 => "Ⅳ 부족", _ => "평가 못 함" };

    /// <summary>
    /// 수질안전성 점수 = Σ(조건값 × 가중치) × 100(설명서 90쪽 식) — 빠진 항목이 있으면 옵션에 따라 있는 항목의 가중치 합으로 나눔.
    /// values = 항목별 수질농도(설명서는 «최대값»을 넣으라 함 — <see cref="SafetyByPoint"/>).
    /// </summary>
    public static WqSafety Safety(string point, IReadOnlyDictionary<WqItem, double> values, WqOptions? o = null)
    {
        o ??= new WqOptions();
        var cond = new Dictionary<WqItem, double>();
        var missing = new List<WqItem>();
        double sum = 0, wsum = 0;
        foreach (var (item, w) in o.Weights.OrderBy(kv => kv.Key))
        {
            double c = values.TryGetValue(item, out double v) ? Condition(item, v, o) : double.NaN;
            if (!double.IsFinite(c)) { missing.Add(item); continue; }
            cond[item] = c;
            sum += c * w; wsum += w;
        }
        double score = cond.Count == 0 ? double.NaN : (o.NormalizeMissing ? (wsum > 0 ? sum / wsum : double.NaN) : sum) * 100;
        int g = GradeOf(score);
        return new WqSafety(point, score, g, GradeText(g), cond, missing);
    }

    /// <summary>지점마다 수질안전성 — 항목별로 그 지점 측정값의 최댓값을 씀(근거: 설명서 90쪽 · 핸드북 표 6.6 «항목별 수질농도(최대값)»). 지점 이름 차례.</summary>
    public static List<WqSafety> SafetyByPoint(IEnumerable<WqSample> samples, WqOptions? o = null)
    {
        o ??= new WqOptions();
        var res = new List<WqSafety>();
        foreach (var g in samples.GroupBy(s => s.Point ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var max = new Dictionary<WqItem, double>();
            foreach (var s in g)
                foreach (var (item, v) in s.Values)
                    if (double.IsFinite(v) && (!max.TryGetValue(item, out double m) || v > m)) max[item] = v;
            res.Add(Safety(g.Key, max, o));
        }
        return res;
    }
}
