namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>관경별 적정 유속 한 줄 — 관경 범위(mm · 양 끝 포함) · 적정 유속 범위(m/s).</summary>
public sealed record VelocityBand(double FromMm, double ToMm, double VMin, double VMax);

/// <summary>진단 기준값 — 모두 바꿀 수 있다. 처음 값의 근거는 줄마다 적었다.</summary>
public sealed class CriteriaLimits
{
    /// <summary>물 1 m = 9.80665 kPa · 1 kgf/㎠ = 10 m · 1 psi = 0.70307 m.</summary>
    public const double KpaPerM = 9.80665, MPerKgfCm2 = 10.0, MPerPsi = 0.70307;
    /// <summary>최소 동수압(kPa) — 처음 값 150(상수도 설계기준 2022 4.3.3(1) · 가이드북 06장 표 6.14).</summary>
    public double MinPressureKpa { get; set; } = 150;
    /// <summary>
    /// 최대 정수압(kPa) — 처음 값 700(설계기준 4.3.3(2)). 정수압은 관망으로 직접 센 값(공급 수두 − 표고)을 쓰고,
    /// 펌프 · 감압밸브가 있어 직접 못 세면 시각별 동수압의 가장 큰 값으로 근사한다(항목 이름 «최대 동수압(정수압 근사)»).
    /// </summary>
    public double MaxStaticKpa { get; set; } = 700;
    /// <summary>감압밸브 검토 최대 동수압(kgf/㎠) — 처음 값 4.0(가이드북 06장 표 6.14 «4.0 kgf/㎠ 이상이면 감압밸브 설치 검토»).</summary>
    public double PrvReviewKgfCm2 { get; set; } = 4.0;
    /// <summary>유속 과다(m/s) — 처음 값 1.2(가이드북 06장 6.4.1(2) «일최대 시 1.2 m/s 이상 구간 → 적정구경 교체»). 이 값 이상이면 과다.</summary>
    public double HighVelocity { get; set; } = 1.2;
    /// <summary>정체(m/s) — 처음 값 0.01(같은 곳 «0.01 m/s 이하 → 정체»). 시각별 유속의 가장 큰 값도 이 값 이하면 정체.</summary>
    public double StagnantVelocity { get; set; } = 0.01;
    /// <summary>
    /// 관경별 적정 유속 — 처음 값 가이드북 05장 표 5.5(75~150: 0.7~1.0 · 200~300: 0.8~1.2 · 350~600: 0.9~1.4 m/s).
    /// 표는 호칭 관경이고 관망의 관경은 안지름이라, 표 사이(150~200 · 300~350)는 가까운 줄 · 표 끝 밖은 <see cref="BandEndToleranceLow"/> · <see cref="BandEndToleranceHigh"/> 안이면 끝 줄.
    /// </summary>
    public List<VelocityBand> Bands { get; set; } = new() { new(75, 150, 0.7, 1.0), new(200, 300, 0.8, 1.2), new(350, 600, 0.9, 1.4) };
    /// <summary>
    /// 표 끝 허용 폭(비율) — 아래 0.25 · 위 0.05(처음 값 — 사용자 확인 필요 · 조정자 정함 N7): 가장 작은 줄의 아래 끝 × 0.75 ~ 가장 큰 줄의 위 끝 × 1.05 까지는 끝 줄을 쓴다.
    /// 아래는 작은 관의 안지름이 호칭보다 많이 작아서(호칭 75 → 안지름 70 안팎 · 그 밖 관종 차이) 넓게, 위는 안지름 차이만 맞추게 좁게 둔다(D700 · D750 은 기준 없음).
    /// </summary>
    public double BandEndToleranceLow { get; set; } = 0.25;
    public double BandEndToleranceHigh { get; set; } = 0.05;
    /// <summary>
    /// 적정 유속 · 과대 구경 판정의 관경 하한(mm, 관망의 관경) — 처음 값 150(처음 값 — 사용자 확인 필요 · 표 5.5 는 블록 배수본관 기준으로 보여
    /// 그보다 작은 배수 지관은 판정하지 않고 개수만 알린다). 유속 과다 · 정체는 모든 관을 본다. 적정 구경 추천도 이 값 이상의 관경에서만 고른다(N8).
    /// 관망의 관경(안지름)으로 견주므로(+ 0.5 mm 여유), 호칭이 바깥지름인 PE 관은 «150»(바깥지름 160 · 안지름 약 131)도 하한에 걸려 빠진다 —
    /// PE 관망은 관경을 호칭으로 넣거나 이 값을 낮춰 볼 것.
    /// </summary>
    public double MinJudgeDiaMm { get; set; } = 150;
    /// <summary>체류시간(일) — 처음 값 5 · 7(가이드북 05장 5.8.2(3) «권장 5~7일 미만» → 이 값 이상이면 걸림).</summary>
    public double AgeDays1 { get; set; } = 5;
    public double AgeDays2 { get; set; } = 7;

    public double MinPressureM => MinPressureKpa / KpaPerM;
    public double MaxStaticM => MaxStaticKpa / KpaPerM;
    public double PrvReviewM => PrvReviewKgfCm2 * MPerKgfCm2;
}

/// <summary>
/// 진단 입력 — 해석 결과의 시각별 값. 접합점만 넣는다(배수지 · 탱크 빼고).
/// 단위: 수압 m · 수령 시간(h) · 유속 m/s · 유량 L/s · 관경 mm · 수요 L/s.
/// </summary>
public sealed class CriteriaInput
{
    /// <summary>접합점 이름 → 시각별 수압(m).</summary>
    public Dictionary<string, double[]> NodePressureM { get; } = new();
    /// <summary>접합점 이름 → 정수압(m, 관망으로 직접 셈 — <see cref="StaticPressure"/>). 없는 절점은 최대 동수압으로 근사한다.</summary>
    public Dictionary<string, double> NodeStaticM { get; } = new();
    /// <summary>접합점 이름 → 기본 수요(L/s) — 비율의 분모(수요가 0 보다 큰 절점) · 수요 가중 비율. 수요가 0 보다 큰 절점이 없으면 모든 절점을 센다.</summary>
    public Dictionary<string, double> NodeDemandLps { get; } = new();
    /// <summary>접합점 이름 → 시각별 수령(h) — 수질을 «Age» 로 푼 결과. 비면 체류시간을 안 본다.</summary>
    public Dictionary<string, double[]> NodeAgeH { get; } = new();
    /// <summary>모의 기간(h) — 수령 기준(둘째 기준 일수)보다 짧으면 체류시간 «판정 불가». null = 모름.</summary>
    public double? DurationH { get; set; }
    /// <summary>관 이름 → 시각별 유속(m/s) — 닫힌 시각은 NaN(빼고 봄).</summary>
    public Dictionary<string, double[]> PipeVelocity { get; } = new();
    /// <summary>관 이름 → 시각별 유량(L/s) — 없으면 최대 유속 × 단면적으로 셈.</summary>
    public Dictionary<string, double[]> PipeFlowLps { get; } = new();
    /// <summary>관 이름 → 관경(mm).</summary>
    public Dictionary<string, double> PipeDiaMm { get; } = new();
    /// <summary>모든 시각에 닫힌 관(결과 파일의 상태 0~2) — 정체 · 관경 판정에서 뺀다.</summary>
    public HashSet<string> ClosedPipes { get; } = new();

    /// <summary>
    /// EPANET 이진 결과(.out)와 관망에서 — 접합점의 시각별 수압 · 수령(수질이 Age 일 때) · 기본 수요 · 정수압(직접 셀 수 있을 때) ·
    /// 관의 시각별 유속 · 유량 · 관경 · 모의 기간.
    ///   · 흐름 단위는 미터계(LPS · LPM · MLD · CMH · CMD)만 L/s 로 바꾼다.
    ///   · 수압 단위 번호는 EPANET 2.2 types.h 차례: 0 = psi(× 0.70307 → m · 알림) · 1 = kPa(÷ 9.80665) · 2 = m(그대로).
    ///     EPANET 2.2 는 안에서 kPa = ft × 0.4333 × 6.895(= m × 9.8018) · psi = ft × 0.4333 로 적으므로, 여기서 되돌린 m 는 엔진의 m 보다 0.05 % 작다
    ///     (kPa 기준값과 견주는 판정은 EPANET 이 보여 주는 kPa 숫자와 같아진다 — 실제 EPANET 결과 시험으로 잼).
    ///   · 관의 상태(0 = 양정 부족으로 닫힘 · 1 = 잠시 닫힘 · 2 = 닫힘)인 시각의 유속 · 유량은 NaN — 모든 시각이 닫히면 <see cref="ClosedPipes"/>.
    /// </summary>
    public static CriteriaInput FromOut(EpaOutFile o, HydroNet net, List<string>? warnings = null)
    {
        var c = new CriteriaInput();
        double qf = OutUnits.LpsPerFlowUnit(o.FlowUnits, warnings);
        double pf = o.PressureUnits switch { 0 => CriteriaLimits.MPerPsi, 1 => 1 / CriteriaLimits.KpaPerM, 2 => 1, _ => 1 };
        if (o.PressureUnits == 0) warnings?.Add("수압 단위가 psi — m 로 바꿈(× 0.70307)");
        else if (o.PressureUnits is not (1 or 2)) warnings?.Add($"모르는 수압 단위 번호({o.PressureUnits}) — 값을 그대로 m 로 봄");
        c.DurationH = o.Duration / 3600.0;
        int miss = 0;
        foreach (var n in net.Nodes.Where(DemandSplit.IsJunction))
        {
            int i = o.NodeIndex(n.Id);
            if (i < 0) { miss++; continue; }
            c.NodePressureM[n.Id] = Enumerable.Range(0, o.Periods).Select(t => o.Node(t, EpaOutFile.NPressure, i) * pf).ToArray();
            c.NodeDemandLps[n.Id] = n.Demand;
            if (o.QualityKind == 2) c.NodeAgeH[n.Id] = Enumerable.Range(0, o.Periods).Select(t => (double)o.Node(t, EpaOutFile.NQuality, i)).ToArray();
        }
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0))
        {
            int i = o.LinkIndex(p.Id);
            if (i < 0) { miss++; continue; }
            var open = Enumerable.Range(0, o.Periods).Select(t => Math.Round(o.Link(t, EpaOutFile.LStatus, i)) > 2).ToArray();
            if (o.Periods > 0 && !open.Any(x => x)) { c.ClosedPipes.Add(p.Id); continue; }
            c.PipeVelocity[p.Id] = Enumerable.Range(0, o.Periods).Select(t => open[t] ? o.Link(t, EpaOutFile.LVelocity, i) : double.NaN).ToArray();
            c.PipeFlowLps[p.Id] = Enumerable.Range(0, o.Periods).Select(t => open[t] ? o.Link(t, EpaOutFile.LFlow, i) * qf : double.NaN).ToArray();
            c.PipeDiaMm[p.Id] = p.DiaMm;
        }
        if (miss > 0) warnings?.Add($"결과 파일에 없는 절점 · 관 {miss}개 — 뺌(관망을 고친 뒤 다시 해석할 것)");
        if (o.QualityKind != 2) warnings?.Add("수질을 Age 로 풀지 않은 결과 — 체류시간을 안 봄");
        if (StaticPressure(net, warnings) is { } st)
            foreach (var id in c.NodePressureM.Keys) if (st.TryGetValue(id, out double s)) c.NodeStaticM[id] = s;
        return c;
    }

    /// <summary>
    /// 정수압(m)을 관망으로 직접 — 접합점마다 «이어진 공급 점의 가장 높은 수두 − 표고». 공급 수두: 배수지 = 수두 · 탱크 = 바닥 표고 + 최고 수위
    /// (속성이 없으면 INP 처음 값 0 · 20). 닫힌 관 · 닫힌 밸브는 잇지 않는다(체크밸브 방향은 안 봄 — 높게 보는 쪽).
    /// 펌프나 감압밸브(PRV · PBV — 형식이 빈 밸브는 INP 처음 값 PRV)가 있으면 직접 셀 수 없어 null + 알림(«수요 0 해석을 넣으세요»).
    /// </summary>
    public static Dictionary<string, double>? StaticPressure(HydroNet net, List<string>? warnings = null)
    {
        bool blocked = net.Pipes.Any(p => p.Kind == "Pump" || (p.Kind == "Valve" && (p.Prop("Type").ToUpperInvariant() is "" or "PRV" or "PBV")));
        if (blocked)
        {
            warnings?.Add("펌프 · 감압밸브(PRV · PBV)가 있는 관망 — 정수압을 직접 셈 못 함(수요 0 해석을 넣으세요) · 최대 동수압으로 근사");
            return null;
        }
        var adj = new Dictionary<string, List<string>>();
        foreach (var p in net.Pipes)
        {
            bool closed = p.Kind.Length == 0 ? p.Status == "Closed" : p.Prop("Status") == "Closed";
            if (closed) continue;
            (adj.TryGetValue(p.From, out var a) ? a : adj[p.From] = new()).Add(p.To);
            (adj.TryGetValue(p.To, out var b) ? b : adj[p.To] = new()).Add(p.From);
        }
        var nodes = DemandSplit.NodeMap(net);
        var head = new Dictionary<string, double>();
        foreach (var n in net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir))
        {
            double h = n.Head;
            if (n.Tank)
            {
                double P(string k, double d) => n.Props.TryGetValue(k, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : d;
                h = P("Elev", 0) + P("MaxLevel", 20);
            }
            // 이 공급 점에서 닿는 절점들의 공급 수두 = 닿는 공급 점 가운데 가장 높은 값
            var seen = new HashSet<string> { n.Id };
            var stack = new Stack<string>(); stack.Push(n.Id);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (!head.TryGetValue(id, out double o) || h > o) head[id] = h;
                if (adj.TryGetValue(id, out var nb)) foreach (string q in nb) if (seen.Add(q)) stack.Push(q);
            }
        }
        var res = new Dictionary<string, double>();
        int alone = 0;
        foreach (var n in net.Nodes.Where(DemandSplit.IsJunction))
        {
            if (head.TryGetValue(n.Id, out double h)) res[n.Id] = h - n.Elev;
            else alone++;
        }
        if (alone > 0) warnings?.Add($"공급 점과 안 이어진 접합점 {alone}곳 — 정수압 없음(최대 동수압으로 근사)");
        return res;
    }
}

/// <summary>진단에 걸린 것 한 줄 — 무엇 · 어디 · 값 · 단위 · 기준.</summary>
public sealed record CriteriaItem(string What, string Where, double Value, string Unit, string Criterion);

/// <summary>
/// 관 하나의 관경 적정성 — 최대 유속(m/s) · 최대 유량(L/s) · 적용한 적정 유속 줄 · 판정 · 추천 관경(mm, 없으면 null) ·
/// 추천 알림(빈 글 = 적정 범위 안 · «범위 밖 — 가까운 값» · «표 밖 — 추천 없음» …).
/// </summary>
public sealed record PipeSizing(string Id, double DiaMm, double VMax, double QMaxLps, VelocityBand? Band, string Verdict, double? RecommendedMm, string RecommendNote);

/// <summary>진단 결과 — 걸린 것 목록과 요약 숫자.</summary>
public sealed class CriteriaReport
{
    public List<CriteriaItem> Items { get; } = new();
    public List<PipeSizing> Sizing { get; } = new();
    /// <summary>수압: 본 접합점 수 · 최소 동수압 미달 · 최대 정수압 초과 · 감압밸브 검토 대상의 수(모든 절점).</summary>
    public int Nodes { get; set; }
    public int LowPressure { get; set; }
    public int HighStatic { get; set; }
    public int PrvReview { get; set; }
    /// <summary>정수압을 직접 못 세어 최대 동수압으로 근사한 절점 수.</summary>
    public int StaticApprox { get; set; }
    /// <summary>비율의 분모 — 수요가 0 보다 큰 절점 수(수요를 모르면 모든 절점) · 그 수요 합(L/s).</summary>
    public int DemandNodes { get; set; }
    public double DemandLps { get; set; }
    /// <summary>비율(%) — 수요가 0 보다 큰 절점 가운데 걸린 절점의 비율.</summary>
    public double LowPressurePct { get; set; }
    public double HighStaticPct { get; set; }
    public double PrvReviewPct { get; set; }
    /// <summary>수요 가중 비율(%) — 걸린 절점의 수요 합 ÷ 전체 수요 합. 수요를 모르면 0.</summary>
    public double LowPressureDemandPct { get; set; }
    public double HighStaticDemandPct { get; set; }
    public double PrvReviewDemandPct { get; set; }
    /// <summary>전체 시각 · 접합점의 가장 낮은 · 높은 수압(m).</summary>
    public double MinPressureM { get; set; }
    public double MaxPressureM { get; set; }
    /// <summary>관: 본 관 수 · 유속 과다 · 정체 · 적정 · 과대 구경 · 과소 구경 · 기준 없음 · 관경 하한 미만(판정 안 함) · 닫힌 관(뺌).</summary>
    public int Pipes { get; set; }
    public int OverVelocity { get; set; }
    public int Stagnant { get; set; }
    public int Adequate { get; set; }
    public int Oversized { get; set; }
    public int Undersized { get; set; }
    public int NoStandard { get; set; }
    public int BelowMinDia { get; set; }
    public int Closed { get; set; }
    /// <summary>체류시간: 본 접합점 수 · 첫째 기준(5일) 이상(둘째 기준 이상 포함) · 둘째 기준(7일) 이상.</summary>
    public int AgeNodes { get; set; }
    public int AgeOver1 { get; set; }
    public int AgeOver2 { get; set; }
    /// <summary>모의 기간이 둘째 기준보다 짧아 체류시간을 판정할 수 없다(찾은 기준 이상 절점은 그대로 적는다).</summary>
    public bool AgeUndecided { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «수압분포 평가 · 관경 적정성 · 체류시간»] 해석 결과를 기준값에 견주는 순수 계산(0.73).
///   · 수압분포: 최소 동수압 미달(시각별 수압의 가장 낮은 값) · 최대 정수압 초과(직접 센 정수압, 없으면 최대 동수압 근사) ·
///     최대 동수압 4.0 kgf/㎠ 이상(감압밸브 검토) — 가이드북 08장 8.4.3(3) · 06장 표 6.14 · 설계기준 4.3.3
///   · 관경 적정성: 시각별 유속의 가장 큰 값으로 관경별 적정 유속(관경 하한 이상만) · 유속 과다(1.2 이상) · 정체 판정, 적정 구경 추천 —
///     가이드북 05장 표 5.5 · 06장 6.4.1(2). 표 5.5(설계 적정 유속)와 1.2 m/s(교체 검토)는 출처가 달라 한 관이 «적정»이면서 «유속 과다»일 수 있다(알림).
///   · 체류시간: 시각별 수령의 가장 큰 값이 5일 · 7일 이상인 접합점 — 가이드북 05장 5.8.2(3)
/// 비율의 분모는 수요가 0 보다 큰 절점(가이드북 식의 «전수» = 급수전 수에 가깝게) · 수요 가중 비율도 함께 낸다.
/// </summary>
public static class CriteriaCheck
{
    public static CriteriaReport Run(CriteriaInput input, CriteriaLimits? limits = null, IReadOnlyList<double>? standardSizesMm = null)
    {
        var L = limits ?? new CriteriaLimits();
        var r = new CriteriaReport();
        // 수압분포
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        int emptyN = 0;
        bool knowDemand = input.NodeDemandLps.Values.Any(q => q > 0 && double.IsFinite(q));
        int dLow = 0, dHigh = 0, dPrv = 0;
        double qAll = 0, qLow = 0, qHigh = 0, qPrv = 0;
        foreach (var (id, ps0) in input.NodePressureM)
        {
            var ps = Clean(ps0);
            if (ps.Length == 0) { emptyN++; continue; }
            r.Nodes++;
            double q = input.NodeDemandLps.TryGetValue(id, out double qd) && double.IsFinite(qd) ? qd : 0;
            bool counted = !knowDemand || q > 0;
            if (counted) { r.DemandNodes++; if (q > 0) qAll += q; }
            double mn = ps.Min(), mx = ps.Max();
            lo = Math.Min(lo, mn); hi = Math.Max(hi, mx);
            bool direct = input.NodeStaticM.TryGetValue(id, out double st) && double.IsFinite(st);
            if (!direct) { st = mx; r.StaticApprox++; }
            if (mn < L.MinPressureM - 1e-9)
            {
                r.LowPressure++; if (counted) { dLow++; qLow += Math.Max(0, q); }
                r.Items.Add(new("최소 동수압 미달", id, mn, "m", $"≥ {L.MinPressureM:0.0} m ({L.MinPressureKpa:0} kPa)"));
            }
            if (st > L.MaxStaticM + 1e-9)
            {
                r.HighStatic++; if (counted) { dHigh++; qHigh += Math.Max(0, q); }
                r.Items.Add(new(direct ? "최대 정수압 초과" : "최대 동수압(정수압 근사) 초과", id, st, "m", $"≤ {L.MaxStaticM:0.0} m ({L.MaxStaticKpa:0} kPa)"));
            }
            if (mx >= L.PrvReviewM - 1e-9)
            {
                r.PrvReview++; if (counted) { dPrv++; qPrv += Math.Max(0, q); }
                r.Items.Add(new("감압밸브 검토(최대 동수압)", id, mx, "m", $"< {L.PrvReviewM:0.0} m ({L.PrvReviewKgfCm2:0.0#} kgf/㎠)"));
            }
        }
        r.MinPressureM = r.Nodes > 0 ? lo : 0; r.MaxPressureM = r.Nodes > 0 ? hi : 0;
        r.DemandLps = qAll;
        r.LowPressurePct = Pct(dLow, r.DemandNodes); r.HighStaticPct = Pct(dHigh, r.DemandNodes); r.PrvReviewPct = Pct(dPrv, r.DemandNodes);
        r.LowPressureDemandPct = qAll > 0 ? 100 * qLow / qAll : 0; r.HighStaticDemandPct = qAll > 0 ? 100 * qHigh / qAll : 0; r.PrvReviewDemandPct = qAll > 0 ? 100 * qPrv / qAll : 0;
        if (input.NodePressureM.Count == 0) r.Warnings.Add("절점 수압 없음 — 수압분포를 안 봄");
        if (emptyN > 0) r.Warnings.Add($"수압 값이 빈 절점 {emptyN}곳 — 뺌");
        if (r.Nodes > 0 && !knowDemand) r.Warnings.Add("절점 수요 없음 — 비율 분모를 모든 절점으로 셈(수요 가중 비율 0)");
        if (r.StaticApprox > 0) r.Warnings.Add($"정수압을 직접 못 센 절점 {r.StaticApprox}곳 — 최대 동수압으로 근사(«최대 동수압(정수압 근사)» · 수요 0 해석을 넣으면 정수압 그대로)");
        // 관경 적정성
        var sizes = standardSizesMm?.Where(d => d > 0 && double.IsFinite(d)).Distinct().OrderBy(d => d).ToList();
        if (sizes == null || sizes.Count == 0) r.Warnings.Add("표준 관경 목록이 없음 — 적정 구경을 추천하지 않음");
        int emptyP = 0, noDia = 0, bothFlag = 0;
        foreach (var (id, vs0) in input.PipeVelocity)
        {
            if (input.ClosedPipes.Contains(id)) continue;
            var vs = Clean(vs0);
            if (vs.Length == 0) { emptyP++; continue; }
            double dia = input.PipeDiaMm.TryGetValue(id, out double d0) ? d0 : 0;
            if (!(dia > 0) || !double.IsFinite(dia)) { noDia++; continue; }
            r.Pipes++;
            double vmax = vs.Max(Math.Abs);
            double area = Math.PI * dia * dia / 4 / 1e6;       // ㎡
            double qmax = input.PipeFlowLps.TryGetValue(id, out var qs0) && Clean(qs0) is { Length: > 0 } qs ? qs.Max(Math.Abs) : vmax * area * 1000;
            bool over = vmax >= L.HighVelocity - 1e-9;
            if (over) { r.OverVelocity++; r.Items.Add(new("유속 과다", id, vmax, "m/s", $"< {L.HighVelocity:0.0#} m/s")); }
            if (vmax <= L.StagnantVelocity + 1e-12) { r.Stagnant++; r.Items.Add(new("정체", id, vmax, "m/s", $"> {L.StagnantVelocity:0.0##} m/s")); }
            if (dia < L.MinJudgeDiaMm - 0.5)
            {
                r.BelowMinDia++;
                r.Sizing.Add(new PipeSizing(id, dia, vmax, qmax, null, "판정 안 함(관경 하한 미만)", null, ""));
                continue;
            }
            var band = BandOf(dia, L.Bands, L.BandEndToleranceLow, L.BandEndToleranceHigh);
            string verdict;
            if (band == null) { verdict = "기준 없음"; r.NoStandard++; }
            else if (vmax < band.VMin - 1e-9) { verdict = "과대 구경"; r.Oversized++; }
            else if (vmax > band.VMax + 1e-9) { verdict = "과소 구경"; r.Undersized++; }
            else { verdict = "적정"; r.Adequate++; if (over) bothFlag++; }
            var (rec, recNote) = sizes is { Count: > 0 } ? RecommendWithNote(qmax, sizes, L.Bands, L.BandEndToleranceLow, L.BandEndToleranceHigh, L.MinJudgeDiaMm) : (null, "");
            r.Sizing.Add(new PipeSizing(id, dia, vmax, qmax, band, verdict, rec, recNote));
            if (band != null && verdict != "적정")
                r.Items.Add(new($"관경 부적정({verdict})", id, vmax, "m/s", $"D{band.FromMm:0}~{band.ToMm:0}: {band.VMin:0.0#}~{band.VMax:0.0#} m/s"
                    + (rec is double rd ? $" · 추천 D{rd:0}" + (recNote.Length > 0 ? $"({recNote})" : "") : " · 추천 없음")));
        }
        r.Closed = input.ClosedPipes.Count;
        if (input.PipeVelocity.Count == 0 && r.Closed == 0) r.Warnings.Add("관 유속 없음 — 관경 적정성을 안 봄");
        if (emptyP > 0) r.Warnings.Add($"유속 값이 빈 관 {emptyP}개 — 뺌");
        if (noDia > 0) r.Warnings.Add($"관경을 모르는 관 {noDia}개 — 뺌");
        if (r.Closed > 0) r.Warnings.Add($"모든 시각에 닫힌 관 {r.Closed}개 — 정체 · 관경 판정에서 뺌");
        if (r.BelowMinDia > 0) r.Warnings.Add($"관경 {L.MinJudgeDiaMm:0} mm 미만 관 {r.BelowMinDia}개 — 적정 유속 · 과대 구경을 판정 안 함(유속 과다 · 정체는 봄)");
        if (bothFlag > 0) r.Warnings.Add($"적정 유속 범위 안이지만 유속 과다({L.HighVelocity:0.0#} m/s 이상)인 관 {bothFlag}개 — 두 기준은 출처가 다름(표 5.5 설계 적정 유속 · 6.4.1(2) 교체 검토)");
        // 체류시간
        double h1 = L.AgeDays1 * 24, h2 = L.AgeDays2 * 24;
        foreach (var (id, as0) in input.NodeAgeH)
        {
            var ag = Clean(as0);
            if (ag.Length == 0) continue;
            r.AgeNodes++;
            double mx = ag.Max();
            if (mx >= h2 - 1e-9) { r.AgeOver1++; r.AgeOver2++; r.Items.Add(new($"체류시간 {L.AgeDays2:0.#}일 이상", id, mx / 24, "일", $"< {L.AgeDays2:0.#}일")); }
            else if (mx >= h1 - 1e-9) { r.AgeOver1++; r.Items.Add(new($"체류시간 {L.AgeDays1:0.#}일 이상", id, mx / 24, "일", $"< {L.AgeDays1:0.#}일")); }
        }
        if (input.NodeAgeH.Count == 0) r.Warnings.Add("수령 없음 — 체류시간을 안 봄(수질 Age 로 기준 일수보다 길게 모의할 것)");
        else if (input.DurationH is double dh && dh < h2 - 1e-9)
        {
            r.AgeUndecided = true;
            r.Warnings.Add($"모의 기간이 짧아 판정 불가 — 모의 {dh:0.#} h < 기준 {h2:0} h({L.AgeDays2:0.#}일) · 기준보다 길게 모의할 것(찾은 기준 이상 절점은 그대로 적음)");
        }
        return r;
    }

    private static double Pct(int a, int b) => b > 0 ? 100.0 * a / b : 0;

    private static double[] Clean(double[]? a) => (a ?? Array.Empty<double>()).Where(double.IsFinite).ToArray();

    /// <summary>
    /// 관경의 적정 유속 줄 — 범위 안이면 그 줄 · 표 사이(어느 줄에도 안 듦)는 가장 가까운 줄 · 표 끝 밖은 허용 폭(아래 끝 × (1 − low) ~ 위 끝 × (1 + high)) 안이면
    /// 끝 줄, 그 밖은 null(기준 없음).
    /// </summary>
    public static VelocityBand? BandOf(double diaMm, IReadOnlyList<VelocityBand> bands, double lowTolerance = 0.25, double highTolerance = 0.05)
    {
        if (bands.Count == 0 || !double.IsFinite(diaMm)) return null;
        foreach (var b in bands) if (diaMm >= b.FromMm - 1e-9 && diaMm <= b.ToMm + 1e-9) return b;
        var first = bands.OrderBy(b => b.FromMm).First(); var last = bands.OrderBy(b => b.ToMm).Last();
        double lo = double.IsFinite(lowTolerance) ? Math.Max(0, lowTolerance) : 0, hi = double.IsFinite(highTolerance) ? Math.Max(0, highTolerance) : 0;
        if (diaMm < first.FromMm) return diaMm >= first.FromMm * (1 - lo) - 1e-9 ? first : null;
        if (diaMm > last.ToMm) return diaMm <= last.ToMm * (1 + hi) + 1e-9 ? last : null;
        return bands.OrderBy(b => Math.Min(Math.Abs(diaMm - b.FromMm), Math.Abs(diaMm - b.ToMm))).First();
    }

    /// <summary>적정 구경 추천(mm) — <see cref="RecommendWithNote"/> 의 관경만.</summary>
    public static double? Recommend(double qMaxLps, IReadOnlyList<double> sizesMm, IReadOnlyList<VelocityBand> bands, double lowTolerance = 0.25, double highTolerance = 0.05, double minDiaMm = 0) =>
        RecommendWithNote(qMaxLps, sizesMm, bands, lowTolerance, highTolerance, minDiaMm).Mm;

    /// <summary>
    /// 적정 구경 추천 — 판정 하한(minDiaMm · 관경 하한 + 0.5 mm 여유) 이상의 표준 관경 가운데,
    /// 최대 유량(L/s)이 그 관경의 적정 유속 범위에 드는 가장 작은 관경(mm · 알림 빈 글).
    /// 그런 관경이 없으면 최대 유속(그 관경 줄의 위 끝)을 넘지 않는 가장 작은 관경(«범위 밖 — 가까운 값»).
    /// 하한 밖(더 작은 관경)에 범위에 드는 관경이 있으면 알림이 «하한보다 작은 관경이 맞음(판정 밖)»(관경은 하한 안에서 고른 값 · 없으면 null).
    /// 그것도 없으면(유량이 표의 가장 큰 관경으로도 넘침 · 표에 드는 관경이 없음) null «표 밖 — 추천 없음». 유량이 0 이면 null «유량 0 — 추천 안 함».
    /// </summary>
    public static (double? Mm, string Note) RecommendWithNote(double qMaxLps, IReadOnlyList<double> sizesMm, IReadOnlyList<VelocityBand> bands,
        double lowTolerance = 0.25, double highTolerance = 0.05, double minDiaMm = 0)
    {
        if (!(qMaxLps > 0) || !double.IsFinite(qMaxLps)) return (null, "유량 0 — 추천 안 함");
        const string Below = "하한보다 작은 관경이 맞음(판정 밖)";
        var cand = new List<(double D, VelocityBand B, double V)>();
        foreach (double d in sizesMm.Where(d => d > 0 && double.IsFinite(d)).Distinct().OrderBy(d => d))
            if (BandOf(d, bands, lowTolerance, highTolerance) is VelocityBand b) cand.Add((d, b, qMaxLps / 1000 / (Math.PI * d * d / 4 / 1e6)));
        static bool In((double D, VelocityBand B, double V) c) => c.V >= c.B.VMin - 1e-9 && c.V <= c.B.VMax + 1e-9;
        var judged = cand.Where(c => c.D >= minDiaMm - 0.5).ToList();
        foreach (var c in judged) if (In(c)) return (c.D, "");
        bool below = cand.Any(c => c.D < minDiaMm - 0.5 && In(c));
        foreach (var c in judged) if (c.V <= c.B.VMax + 1e-9) return (c.D, below ? Below : "범위 밖 — 가까운 값");
        return (null, below ? Below : "표 밖 — 추천 없음");
    }
}

/// <summary>EPANET 결과 파일의 흐름 단위 번호 → L/s 배율(미터계만).</summary>
internal static class OutUnits
{
    /// <summary>EPANET 흐름 단위 번호: 5 LPS · 6 LPM · 7 MLD · 8 CMH · 9 CMD(0~4 는 미국 단위 — 그대로 두고 알림).</summary>
    public static double LpsPerFlowUnit(int code, List<string>? warnings) => code switch
    {
        5 => 1,
        6 => 1 / 60.0,
        7 => 1 / 0.0864,
        8 => 1 / 3.6,
        9 => 1 / 86.4,
        _ => Warn(warnings, code),
    };

    private static double Warn(List<string>? w, int code) { w?.Add($"흐름 단위가 미터계가 아님(번호 {code}) — 값을 그대로 L/s 로 봄"); return 1; }
}
