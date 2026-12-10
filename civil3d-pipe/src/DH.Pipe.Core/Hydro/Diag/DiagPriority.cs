namespace DH.Pipe.Core.Hydro;

// ★ 관망 진단 ④ 종합의사결정 — 면적(구역) 개량 우선순위 · 선적(구간) 개량 우선순위(설명서 130 ~ 135쪽) ·
//   핸드북 6.5.2(4) 표 6.14 «관망정비 우선순위 1 ~ 7»을 구역에 적용하는 순위 목록.

/// <summary>면적 우선순위 평가 항목 여섯(설명서 131쪽).</summary>
public enum AreaItem { NonRevenue, PipeCondition, PoorPipe, LeakFrequency, WqViolation, WqComplaint }

/// <summary>가중치 벌 — 유수율 85 % 미만 / 이상(설명서 131쪽 «가중치 선택»).</summary>
public enum AreaWeightSet { Below85, AtOrAbove85 }

/// <summary>
/// 항목 값 → 등급(1 ~ 5) 규칙 — 경계 네 개. 값이 클수록 나쁜 항목은 «값 ≤ 경계1 → Ⅰ … 경계4 초과 → Ⅴ»,
/// 클수록 좋은 항목은 «값 ≥ 경계1 → Ⅰ … 경계4 미만 → Ⅴ».
/// </summary>
public sealed record AreaGradeRule(double[] Bounds, bool HigherIsWorse, string Unit)
{
    /// <summary>값의 등급(1 ~ 5) — 값이 없으면 0.</summary>
    public int Grade(double v)
    {
        if (!double.IsFinite(v)) return 0;
        int n = HigherIsWorse ? Bounds.Count(b => v > b + 1e-12) : Bounds.Count(b => v < b - 1e-12);
        return Math.Clamp(1 + n, 1, 5);
    }
}

/// <summary>면적 우선순위 설정 — 가중치 두 벌 · 항목별 등급 규칙 · 고른 벌.</summary>
public sealed class AreaPriorityOptions
{
    /// <summary>유수율 85 % 미만 가중치 — 근거: 설명서 131쪽 표(0.283 · 0.22 · 0.198 · 0.128 · 0.097 · 0.074 · 합 1).</summary>
    public Dictionary<AreaItem, double> WeightsBelow85 { get; set; } = new()
    {
        [AreaItem.NonRevenue] = 0.283, [AreaItem.PipeCondition] = 0.22, [AreaItem.PoorPipe] = 0.198,
        [AreaItem.LeakFrequency] = 0.128, [AreaItem.WqViolation] = 0.097, [AreaItem.WqComplaint] = 0.074,
    };

    /// <summary>유수율 85 % 이상 가중치 — 근거: 설명서 131쪽 표(0.066 · 0.271 · 0.198 · 0.167 · 0.169 · 0.129 · 합 1).</summary>
    public Dictionary<AreaItem, double> WeightsAtOrAbove85 { get; set; } = new()
    {
        [AreaItem.NonRevenue] = 0.066, [AreaItem.PipeCondition] = 0.271, [AreaItem.PoorPipe] = 0.198,
        [AreaItem.LeakFrequency] = 0.167, [AreaItem.WqViolation] = 0.169, [AreaItem.WqComplaint] = 0.129,
    };

    /// <summary>쓸 가중치 벌 — 처음 값 85 % 미만(설명서 131쪽 화면에서 골라진 쪽).</summary>
    public AreaWeightSet WeightSet { get; set; } = AreaWeightSet.Below85;

    /// <summary>
    /// 항목별 등급 경계 — 원문에 없음(설명서 붙임 B 1번). 처음 값:
    /// · 무수수량 = 급수전당 무수수량(㎥/일/전) 10 · 15 · 20 · 25 — 근거 없음 — 내 판단(설명서 132쪽 무수수량 탭 예 1.49 ~ 7.13 → Ⅰ · 37.85 → Ⅴ 와 맞게 고름 · 그 예도 «~로 보임»).
    /// · 관상태간접평가 = 연장 가중 관 상태점수(0 ~ 100 · 클수록 좋음) 80 · 70 · 60 · 50 — 근거 없음 — 내 판단(설명서 109쪽 신현3 60.6 점이 132쪽에서 Ⅲ 인 것과 맞게).
    /// · 불량관종 = 불량관종 연장 비율(%) 5 · 10 · 20 · 30 — 근거 없음 — 내 판단.
    /// · 누수사고빈도 = 건/km/년 0.8 · 1.0 · 1.2 · 1.5 — 근거: 핸드북 5장 [참고1] «누수 발생 년 8 · 10 · 12 · 15회/10 km»를 1 km 로 나눔(다섯 등급에 맞춘 것은 내 판단).
    /// · 수질기준위반율 = % 0 · 5 · 10 · 20 — 근거 없음 — 내 판단(위반 없음 = Ⅰ).
    /// · 수질민원빈도 = 건/1,000전/년 1 · 3 · 5 · 10 — 근거 없음 — 내 판단.
    /// </summary>
    public Dictionary<AreaItem, AreaGradeRule> Rules { get; set; } = new()
    {
        [AreaItem.NonRevenue] = new(new[] { 10.0, 15, 20, 25 }, true, "㎥/일/전"),
        [AreaItem.PipeCondition] = new(new[] { 80.0, 70, 60, 50 }, false, "점"),
        [AreaItem.PoorPipe] = new(new[] { 5.0, 10, 20, 30 }, true, "%"),
        [AreaItem.LeakFrequency] = new(new[] { 0.8, 1.0, 1.2, 1.5 }, true, "건/km/년"),
        [AreaItem.WqViolation] = new(new[] { 0.0, 5, 10, 20 }, true, "%"),
        [AreaItem.WqComplaint] = new(new[] { 1.0, 3, 5, 10 }, true, "건/1,000전/년"),
    };

    /// <summary>지금 고른 가중치.</summary>
    public Dictionary<AreaItem, double> Weights => WeightSet == AreaWeightSet.Below85 ? WeightsBelow85 : WeightsAtOrAbove85;
}

/// <summary>면적 우선순위 입력 한 구역 — 항목 값(규칙의 단위) · 직접 넣은 등급(1 ~ 5 · 있으면 값보다 먼저).</summary>
public sealed record AreaZoneInput(string Zone, IReadOnlyDictionary<AreaItem, double> Values, IReadOnlyDictionary<AreaItem, int>? Grades = null);

/// <summary>
/// 면적 우선순위 결과 한 구역 — 항목별 등급 · 점수(등급 × 가중치) · 합계 · 평가결과(합계 ÷ 5) · 우선순위(1 = 먼저) ·
/// 자료가 없어 뺀 항목(등급 0 · 합계는 남은 항목의 가중치로 나눠 같은 눈금으로).
/// </summary>
public sealed record AreaZoneResult(string Zone, IReadOnlyDictionary<AreaItem, int> Grades, IReadOnlyDictionary<AreaItem, double> Scores,
    double Sum, double Result, int Rank, IReadOnlyList<AreaItem> Missing);

/// <summary>개량방안 — 가벼운 것부터 무거운 것 차례(설명서 135쪽 범례를 거꾸로 · 무거운 차례로 본 것은 내 판단).</summary>
public enum RenewAction { Keep, Clean, Lining, Rehab, Reinforce, ReplaceSame, ReplaceUpsize, ReplaceUpsizeParallel }

/// <summary>
/// 선적 우선순위 규칙표 — 원문에 없음(설명서 붙임 B 7번). 처음 값은 아래 근거로 정한 내 판단.
/// 최종 개량방안 = 시설 · 수리 · 수질 각 평가가 고른 방안 가운데 가장 무거운 것.
/// </summary>
public sealed class LinePriorityOptions
{
    /// <summary>
    /// 시설적 평가 등급(R · 1 ~ 5) → 방안: Ⅰ 계속사용 · Ⅱ 세척 · Ⅲ 갱생(방식) · Ⅳ 교체(동일관경) · Ⅴ 교체(동일관경).
    /// 근거: 설명서 121쪽 직접평가 개량 판단기준(Ⅰ 계속 사용 · Ⅱ 세척 · Ⅲ 갱생 · Ⅳ 갱생/교체 · Ⅴ 교체) + 134쪽 화면 예 «R(Ⅳ) → 교체 → 교체(동일관경)»
    /// (Ⅳ 의 갱생/교체 가운데 교체를 고른 것은 화면 예를 따른 내 판단).
    /// </summary>
    public Dictionary<int, RenewAction> FacilityActions { get; set; } = new()
    {
        [1] = RenewAction.Keep, [2] = RenewAction.Clean, [3] = RenewAction.Rehab, [4] = RenewAction.ReplaceSame, [5] = RenewAction.ReplaceSame,
    };

    /// <summary>
    /// 수리적 평가 등급(H · 1 ~ 3) → 방안: Ⅰ 양호 → 계속사용 · Ⅱ 출수불량(저수압) → 세관(방식라이닝) · Ⅲ 관경 부족(과유속) → 교체(관경확대).
    /// 근거: 핸드북 6.4.3(5) «파손위험 없고 결절로 출수불량 → 방식 라이닝» · 과유속에 관경확대는 근거 없음 — 내 판단.
    /// </summary>
    public Dictionary<int, RenewAction> HydraulicActions { get; set; } = new()
    {
        [1] = RenewAction.Keep, [2] = RenewAction.Lining, [3] = RenewAction.ReplaceUpsize,
    };

    /// <summary>
    /// 수질적 평가 등급(W · 수질안전성 1 ~ 4) → 방안: Ⅰ · Ⅱ 계속사용 · Ⅲ 세척 · Ⅳ 세관(방식라이닝).
    /// 근거: 핸드북 6.4.3(5) «슬라임 등 축적물로 수질 문제 → 세척 · 결절로 적수 → 방식 라이닝» — 어느 등급에 어느 방안인지는 내 판단.
    /// </summary>
    public Dictionary<int, RenewAction> QualityActions { get; set; } = new()
    {
        [1] = RenewAction.Keep, [2] = RenewAction.Keep, [3] = RenewAction.Clean, [4] = RenewAction.Lining,
    };

    /// <summary>갱생(라이닝)이 안 되는 관종 — 갱생 · 세관이 나오면 교체(동일관경)로. 근거: 핸드북 6.4.3(5) «PE · PVC 갱생 불가» · 설명서 108쪽 PE/PVC 개량방안에 갱생 없음.</summary>
    public HashSet<string> NoRehabMaterials { get; set; } = new(StringComparer.OrdinalIgnoreCase) { "PE", "PVC", "HIVP", "HI-VP" };
}

/// <summary>
/// 선적 우선순위 입력 한 관 — 관 이름 · 구역 · 관종 · 구경(mm) · 길이(m) · 시설(R 1 ~ 5) · 수리(H 1 ~ 3) · 수질(W 1 ~ 4) 등급(모르면 null) ·
/// 사용자가 고른 최종방안(설명서 134쪽 ⑥ — 수량 · 경제적 평가를 보고 고름 · 있으면 그대로 씀).
/// </summary>
public sealed record LinePipeInput(string Id, string Zone, string Material, double DiaMm, double LengthM,
    int? FacilityGrade, int? HydraulicGrade, int? QualityGrade, RenewAction? FinalOverride = null);

/// <summary>
/// 선적 우선순위 결과 한 관 — 시설적 평가 방안 · 자동 방안(시설/수리/수질만 반영 — 설명서 134쪽 ④) · 최종방안(사용자 것이 있으면 그것) ·
/// 평가했는가(등급이 하나도 없고 사용자 방안도 없으면 미실시) · 까닭(짧은 글).
/// </summary>
public sealed record LinePipeResult(LinePipeInput Input, RenewAction? FacilityAction, RenewAction? Proposed, RenewAction? Final, bool Evaluated, string Reason);

/// <summary>구역별 최종개량방안 관로연장(설명서 134쪽 아래 표) — 총 연장 · 방안별 연장 · 미실시 연장(m) · 교체비율(%) = 교체 세 가지 연장 ÷ 총 연장 × 100.</summary>
public sealed record LineZoneSummary(string Zone, double TotalLengthM, IReadOnlyDictionary<RenewAction, double> LengthByAction, double NotEvaluatedM, double ReplacePct);

/// <summary>핸드북 순위 목록 입력 한 구역 — 표 6.14 의 일곱 항목 값(모르면 NaN · 0).</summary>
public sealed record ZoneRankInput(string Zone, int SupplyComplaints, double PoorPipePct, double LeakPerKmYear, double ProblemPipePct,
    double NonRevenueM3d, double RevenuePct, int UnknownConnections);

/// <summary>핸드북 순위 목록의 걸림 경계 — 원문에 숫자 경계 없음(핸드북 6.5.2(4) «순위 목록뿐»). 처음 값은 줄마다 근거.</summary>
public sealed class ZoneRankOptions
{
    /// <summary>1순위 출수불량 · 적수 민원 건수가 이 값 이상 — 처음 값 1(한 건이라도). 근거 없음 — 내 판단.</summary>
    public int ComplaintMin { get; set; } = 1;
    /// <summary>2순위 불량관종 연장 비율(%)이 이 값 초과 — 처음 값 0(조금이라도 있으면). 근거 없음 — 내 판단.</summary>
    public double PoorPipePctOver { get; set; }
    /// <summary>3순위 누수 건/km/년이 이 값 이상 — 처음 값 1.5. 근거: 핸드북 5장 [참고1] 가장 낮은 점수 «15회/10 km 이상»(누수다발로 본 것은 내 판단).</summary>
    public double LeakPerKmYearMin { get; set; } = 1.5;
    /// <summary>4순위 문제관(정비 대상) 연장 비율(%)이 이 값 이상 — 처음 값 10. 근거 없음 — 내 판단.</summary>
    public double ProblemPipePctMin { get; set; } = 10;
    /// <summary>5순위 무수수량(㎥/일)이 이 값 초과 — 처음 값 null = 구역들의 평균 초과(구역끼리 견줌). 근거 없음 — 내 판단.</summary>
    public double? NonRevenueM3dOver { get; set; }
    /// <summary>6순위 유수율(%)이 이 값 미만 — 처음 값 85. 근거: 설명서 131쪽 «유수율 85 %» 기준을 빌림(저조로 본 것은 내 판단).</summary>
    public double RevenuePctBelow { get; set; } = 85;
    /// <summary>7순위 미확인관 연결 건수가 이 값 이상 — 처음 값 1. 근거 없음 — 내 판단.</summary>
    public int UnknownMin { get; set; } = 1;
}

/// <summary>핸드북 순위 목록 결과 한 구역 — 차례(1 = 먼저) · 일곱 항목 걸림(차례대로) · 걸린 항목 이름.</summary>
public sealed record ZoneRankResult(string Zone, int Rank, IReadOnlyList<bool> Flags, IReadOnlyList<string> Reasons);

/// <summary>종합의사결정 계산 — 면적 · 선적 우선순위 · 핸드북 순위 목록.</summary>
public static class RenewPriority
{
    /// <summary>항목 이름(화면 글).</summary>
    public static string Name(AreaItem i) => i switch
    {
        AreaItem.NonRevenue => "무수수량", AreaItem.PipeCondition => "관상태간접평가", AreaItem.PoorPipe => "불량관종",
        AreaItem.LeakFrequency => "누수사고빈도", AreaItem.WqViolation => "수질기준위반율", _ => "수질민원빈도",
    };

    /// <summary>개량방안 이름(화면 글 · 설명서 134쪽 목록).</summary>
    public static string Name(RenewAction a) => a switch
    {
        RenewAction.Keep => "계속사용", RenewAction.Clean => "세척", RenewAction.Lining => "세관(방식라이닝)", RenewAction.Rehab => "갱생(방식)",
        RenewAction.Reinforce => "구조보강", RenewAction.ReplaceSame => "교체(동일관경)", RenewAction.ReplaceUpsize => "교체(관경확대)",
        _ => "교체(관경확대)/병행관로",
    };

    /// <summary>등급 숫자 → 로마 숫자(1 ~ 5).</summary>
    public static string Roman(int g) => g switch { 1 => "Ⅰ", 2 => "Ⅱ", 3 => "Ⅲ", 4 => "Ⅳ", 5 => "Ⅴ", _ => "−" };

    /// <summary>유수율로 가중치 벌 고르기 — 기준 미만이면 85 % 미만 벌.</summary>
    public static AreaWeightSet WeightSetFor(double revenuePct, double splitPct = 85) =>
        revenuePct < splitPct - 1e-9 ? AreaWeightSet.Below85 : AreaWeightSet.AtOrAbove85;

    /// <summary>
    /// 면적(구역) 개량 우선순위 — 항목 점수 = 등급(Ⅰ = 1 … Ⅴ = 5) × 가중치 · 합계 = 여섯 점수의 합 · 평가결과 = 합계 ÷ 5 ·
    /// 평가결과가 큰 구역부터 순위(설명서 132쪽 화면 숫자 되짚음). 같으면 구역 이름 차례(설명서 132쪽 «신현2 ⇒ 신현4» 와 맞음 — 내 판단).
    /// ★[JACK 1210 남은 일 G6] 값도 등급도 없는 항목은 빼고(등급 0 · Missing 에 적음) 남은 항목의 가중치 합으로 나눠 합계를 낸다
    ///   (전: Ⅰ = 가장 좋음으로 쳐서 자료가 빈 구역이 뒤로 밀렸다 · 최저로 치면 빈 구역이 앞으로 온다 → 어느 쪽으로도 안 기울게 뺌 — 내 판단).
    ///   여섯 항목이 다 비면 합계 0(맨 뒤).
    /// </summary>
    public static List<AreaZoneResult> Area(IEnumerable<AreaZoneInput> zones, AreaPriorityOptions? o = null)
    {
        o ??= new AreaPriorityOptions();
        var w = o.Weights;
        var rows = new List<(string Zone, Dictionary<AreaItem, int> G, Dictionary<AreaItem, double> S, double Sum, List<AreaItem> Miss)>();
        foreach (var z in zones)
        {
            var g = new Dictionary<AreaItem, int>();
            var s = new Dictionary<AreaItem, double>();
            var miss = new List<AreaItem>();
            double sum = 0, wUsed = 0, wAll = 0;
            foreach (AreaItem item in Enum.GetValues<AreaItem>())
            {
                int grade = 0;
                if (z.Grades != null && z.Grades.TryGetValue(item, out int gi) && gi >= 1) grade = Math.Clamp(gi, 1, 5);
                else if (z.Values.TryGetValue(item, out double v) && o.Rules.TryGetValue(item, out var rule)) grade = rule.Grade(v);
                double wi = w.TryGetValue(item, out double ww) && double.IsFinite(ww) ? ww : 0;
                wAll += wi;
                if (grade == 0) { miss.Add(item); g[item] = 0; s[item] = 0; continue; }
                g[item] = grade; s[item] = grade * wi; sum += grade * wi; wUsed += wi;
            }
            if (miss.Count > 0) sum = wUsed > 0 ? sum / wUsed * wAll : 0;      // 빈 항목의 가중치를 남은 항목에 비례로 나눔(다 찬 구역과 같은 눈금)
            rows.Add((z.Zone ?? "", g, s, sum, miss));
        }
        var ordered = rows.OrderByDescending(r => Math.Round(r.Sum / 5, 9)).ThenBy(r => r.Zone, StringComparer.Ordinal).ToList();
        return ordered.Select((r, i) => new AreaZoneResult(r.Zone, r.G, r.S, r.Sum, r.Sum / 5, i + 1, r.Miss)).ToList();
    }

    /// <summary>종합의견 글 — «관망개량 우선순위 : A ⇒ B ⇒ …»(설명서 132쪽 ⑦).</summary>
    public static string Opinion(IEnumerable<AreaZoneResult> results) =>
        "관망개량 우선순위 : " + string.Join(" ⇒ ", results.OrderBy(r => r.Rank).Select(r => r.Zone));

    /// <summary>
    /// 수리적 평가 등급(1 ~ 3) — 과유속 = Ⅲ(관경 부족) · 저수압 = Ⅱ(출수불량) · 그 밖 = Ⅰ. 저유속은 관 개량보다 이토 · 순환관로로 다룰 일이라 Ⅰ
    /// (근거: 핸드북 6.5.2(3) «유속 낮음 → 관로분할 · 구경 재검토» — 등급으로 묶은 것은 내 판단). 둘 다 모르면 null.
    /// </summary>
    public static int? HydraulicGrade(HydPressureGrade? pressure, HydVelocityGrade? velocity)
    {
        if (pressure is null && velocity is null) return null;
        if (velocity == HydVelocityGrade.High) return 3;
        if (pressure == HydPressureGrade.Low) return 2;
        return 1;
    }

    /// <summary>
    /// 선적(구간) 개량 우선순위 — 관마다 시설 · 수리 · 수질 등급의 방안을 규칙표로 고르고 가장 무거운 것을 자동 방안으로.
    /// 갱생이 안 되는 관종(PE · PVC)에 갱생 · 세관이 나오면 교체(동일관경). 사용자가 고른 최종방안이 있으면 그것이 최종(설명서 134쪽 ⑥).
    /// </summary>
    public static List<LinePipeResult> Line(IEnumerable<LinePipeInput> pipes, LinePriorityOptions? o = null)
    {
        o ??= new LinePriorityOptions();
        var res = new List<LinePipeResult>();
        foreach (var p in pipes)
        {
            var picks = new List<(RenewAction A, string Why)>();
            RenewAction? fac = null;
            if (p.FacilityGrade is int fg && o.FacilityActions.TryGetValue(fg, out var fa)) { fac = fa; picks.Add((fa, $"시설 R({Roman(fg)})")); }
            if (p.HydraulicGrade is int hg && o.HydraulicActions.TryGetValue(hg, out var ha)) picks.Add((ha, $"수리 H({Roman(hg)})"));
            if (p.QualityGrade is int qg && o.QualityActions.TryGetValue(qg, out var qa)) picks.Add((qa, $"수질 W({Roman(qg)})"));
            RenewAction? proposed = null;
            string why = "";
            if (picks.Count > 0)
            {
                var top = picks.OrderByDescending(x => x.A).First();
                proposed = top.A;
                why = top.Why;
                if (proposed is RenewAction.Rehab or RenewAction.Lining && o.NoRehabMaterials.Contains((p.Material ?? "").Trim()))
                {
                    proposed = RenewAction.ReplaceSame;
                    why += " · 갱생 안 되는 관종";
                }
            }
            var final = p.FinalOverride ?? proposed;
            if (p.FinalOverride != null) why = why.Length > 0 ? why + " · 사용자 고름" : "사용자 고름";
            res.Add(new LinePipeResult(p, fac, proposed, final, final != null, final == null ? "자료 없음" : why));
        }
        return res;
    }

    /// <summary>구역별 최종개량방안 관로연장(구역 이름 차례). 교체비율의 «교체» = 교체(동일관경) · 교체(관경확대) · 교체(관경확대)/병행관로(설명서 134쪽 되짚음 1,971 ÷ 23,473 = 8 %).</summary>
    public static List<LineZoneSummary> LineSummary(IEnumerable<LinePipeResult> results)
    {
        var res = new List<LineZoneSummary>();
        foreach (var g in results.GroupBy(r => r.Input.Zone ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            double Len(LinePipeResult r) => double.IsFinite(r.Input.LengthM) ? Math.Max(0, r.Input.LengthM) : 0;
            var by = Enum.GetValues<RenewAction>().ToDictionary(a => a, a => g.Where(r => r.Final == a).Sum(Len));
            double notEval = g.Where(r => r.Final == null).Sum(Len);
            double total = by.Values.Sum() + notEval;
            double repl = by[RenewAction.ReplaceSame] + by[RenewAction.ReplaceUpsize] + by[RenewAction.ReplaceUpsizeParallel];
            res.Add(new LineZoneSummary(g.Key, total, by, notEval, total > 0 ? 100 * repl / total : double.NaN));
        }
        return res;
    }

    /// <summary>핸드북 표 6.14 의 일곱 항목 이름(차례 = 순위).</summary>
    public static readonly IReadOnlyList<string> HandbookRankNames = new[]
    {
        "출수불량 · 적수 구역", "불량관종 구역", "누수다발 구역", "문제관 많은 구역", "누수량 큰 구역", "유수율 저조 구역", "미확인관 연결 구역",
    };

    /// <summary>
    /// 핸드북 6.5.2(4) 표 6.14 «관망정비 우선순위 1 ~ 7»을 구역에 적용 — 구역마다 일곱 항목에 걸리는지 보고,
    /// 1순위 항목에 걸린 구역부터(같으면 2순위 항목으로 … 견줌 · 다 같으면 구역 이름 차례) 줄 세움.
    /// 핸드북은 점수 식이 아니라 순위 목록이라 합산하지 않음(핸드북 노트 7.2).
    /// </summary>
    public static List<ZoneRankResult> HandbookRank(IEnumerable<ZoneRankInput> zones, ZoneRankOptions? o = null)
    {
        o ??= new ZoneRankOptions();
        var list = zones.ToList();
        var nrw = list.Select(z => z.NonRevenueM3d).Where(double.IsFinite).ToList();
        double nrwLim = o.NonRevenueM3dOver ?? (nrw.Count > 0 ? nrw.Average() : double.PositiveInfinity);
        static bool Fin(double v) => double.IsFinite(v);
        var rows = list.Select(z =>
        {
            var f = new[]
            {
                z.SupplyComplaints >= o.ComplaintMin && z.SupplyComplaints > 0,
                Fin(z.PoorPipePct) && z.PoorPipePct > o.PoorPipePctOver + 1e-12,
                Fin(z.LeakPerKmYear) && z.LeakPerKmYear >= o.LeakPerKmYearMin - 1e-12,
                Fin(z.ProblemPipePct) && z.ProblemPipePct >= o.ProblemPipePctMin - 1e-12,
                Fin(z.NonRevenueM3d) && z.NonRevenueM3d > nrwLim + 1e-12,
                Fin(z.RevenuePct) && z.RevenuePct < o.RevenuePctBelow - 1e-12,
                z.UnknownConnections >= o.UnknownMin && z.UnknownConnections > 0,
            };
            return (Zone: z.Zone ?? "", Flags: f);
        }).ToList();
        rows.Sort((a, b) =>
        {
            for (int i = 0; i < 7; i++)
                if (a.Flags[i] != b.Flags[i]) return a.Flags[i] ? -1 : 1;
            return StringComparer.Ordinal.Compare(a.Zone, b.Zone);
        });
        return rows.Select((r, i) => new ZoneRankResult(r.Zone, i + 1, r.Flags,
            r.Flags.Select((on, k) => on ? HandbookRankNames[k] : null).Where(s => s != null).Select(s => s!).ToList())).ToList();
    }
}
