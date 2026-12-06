using System.Globalization;

namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>
/// 배경누수(BABE) 배분 입력 — 가이드북 06장 표 6.2 · Dr.Pipe 쪽 45.
/// 관마다 C = ICF × (배수관 km × 9.6 + 급수전 수 × 0.6 + 옥내관(계량기 뒤) km × 16.0) [L/일/m — 수압 1 m 당 하루 누수 L].
/// 셋째 항은 원문 «옥내연장»이다 — 급수관(배수관 → 계량기) 길이가 아니다.
/// </summary>
public sealed class BackgroundLeakInput
{
    /// <summary>시설상태계수 ICF — 처음 값 2.0(가이드북 07장 «수압하강시험 불가 시 2.0»).</summary>
    public double Icf { get; set; } = 2.0;
    /// <summary>수압-누수 지수 N1 — 처음 값 1.0(가이드북 06장 6.4.6 · Dr.Pipe «실험값 없으면 1.0»). EPANET 의 Emitter Exponent 로 들어간다.</summary>
    public double N1 { get; set; } = 1.0;
    /// <summary>단위 누수량(L/일/m) — 배수관 km 당 9.6 · 급수전 하나당 0.6 · 옥내관 km 당 16.0(가이드북 06장 표 6.2).</summary>
    public double MainLpdPerKm { get; set; } = 9.6;
    public double ConnLpdPerConn { get; set; } = 0.6;
    public double InhouseLpdPerKm { get; set; } = 16.0;
    /// <summary>관 이름 → 급수전 수 · 옥내관(계량기 뒤) 길이(km). 준 관은 그 값을 쓴다.</summary>
    public Dictionary<string, double> Connections { get; set; } = new();
    public Dictionary<string, double> InhouseKm { get; set; } = new();
    /// <summary>총 급수전 수 · 총 옥내관 길이(km) — (총계 − 관별로 준 값의 합)을 관별 값이 없는 관에 관 길이 비로 나눈다.</summary>
    public double TotalConnections { get; set; }
    public double TotalInhouseKm { get; set; }
    /// <summary>
    /// 급수전 하나당 옥내관 길이(m) — 처음 값 4(가이드북 07장 «급수전당 4 m»). 옥내관 길이를 하나도 안 주면(관별 · 총계 모두 없음)
    /// 관마다 급수전 수 × 이 값을 쓰고 알린다.
    /// </summary>
    public double InhouseMPerConnection { get; set; } = 4.0;
    /// <summary>
    /// 평균 수압(m) — 주면 배경누수 예상량(㎥/일) = ΣC × P ÷ 1000 을 내고, N1 ≠ 1 이면 이 수압에서 누수량이 같도록 계수를 맞춘다
    /// (가이드북 2.6 구현 메모 «절점별 C = 기준 누수량 / (기준 수압)^N1»). 관망 평균 수압 하나로 맞추므로 총 누수량은 그 수압에서만 같다.
    /// </summary>
    public double? AvgPressureM { get; set; }
    public PipeFilter? Filter { get; set; }
}

/// <summary>배경누수 배분 결과 — 관별 C(L/일/m) · 절점별 emitter 계수(L/s/m^N1) · 맞춤.</summary>
public sealed class BackgroundLeakResult
{
    public double Icf { get; init; }
    public double N1 { get; init; }
    /// <summary>계수 바꿈 배율 — emitter 계수 = C × Scale ÷ 86400. N1 = 1 이거나 평균 수압이 없으면 1, 아니면 P^(1 − N1).</summary>
    public double Scale { get; init; } = 1;
    /// <summary>관 이름 → C(L/일/m).</summary>
    public Dictionary<string, double> PipeLpdPerM { get; } = new();
    /// <summary>관 이름 → 그 관에 쓴 급수전 수 · 옥내관 km(관별 값 · 총계를 길이 비로 나눈 값 · 또는 급수전 × 4 m).</summary>
    public Dictionary<string, double> PipeConnections { get; } = new();
    public Dictionary<string, double> PipeInhouseKm { get; } = new();
    /// <summary>절점 이름 → emitter 계수(L/s/m^N1).</summary>
    public Dictionary<string, double> NodeEmitter { get; } = new();
    /// <summary>ΣC(L/일/m).</summary>
    public double SumLpdPerM => PipeLpdPerM.Values.Sum();
    /// <summary>못 나눈 C(L/일/m) — 양 끝이 다 공급 점인 관.</summary>
    public double LostLpdPerM { get; set; }
    /// <summary>절점 계수를 C 로 되돌린 합(L/일/m) = Σ 계수 × 86400 ÷ Scale.</summary>
    public double EmitterLpdPerM => NodeEmitter.Values.Sum() * 86400 / Scale;
    public double Gap => SumLpdPerM - EmitterLpdPerM - LostLpdPerM;
    public bool Balanced => Math.Abs(Gap) <= 1e-9 * Math.Max(1, SumLpdPerM);
    /// <summary>배경누수 예상량(㎥/일) — 평균 수압을 줬을 때만.</summary>
    public double? ExpectedM3PerDay { get; set; }
    /// <summary>입력의 평균 수압(m · 0 이하 · 숫자 아님은 null) — 관망의 Emitter Exponent 와 N1 이 다를 때 계수를 맞추는 기준 수압.</summary>
    public double? AvgPressureM { get; init; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 절점 누수(L/s)를 emitter 로 바꾼 결과 — 계수 C = q ÷ P^N1(L/s/m^N1) · 쓴 수압(m) · 맞춤(넣은 수압에서 Σ C × P^N1 + 못 바꾼 양 = 넣은 양).
/// </summary>
public sealed class LeakEmitterResult
{
    /// <summary>원래 범주 이름(«파열누수» · «누수») — 보고서에 남기는 이름(INP 에 범주로 쓰지 않는다).</summary>
    public string Category { get; init; } = "";
    public double N1 { get; init; }
    public Dictionary<string, double> NodeEmitter { get; } = new();
    /// <summary>절점 이름 → 계수를 셀 때 쓴 수압(m).</summary>
    public Dictionary<string, double> PressureM { get; } = new();
    /// <summary>넣은 누수(L/s) — 배분 결과의 절점 합.</summary>
    public double InputLps { get; set; }
    /// <summary>수압이 없어 emitter 로 못 바꾼 양(L/s).</summary>
    public double LostLps { get; set; }
    /// <summary>쓴 수압에서의 누수 합(L/s) = Σ C × P^N1.</summary>
    public double OutputLps => NodeEmitter.Sum(kv => kv.Value * Math.Pow(PressureM[kv.Key], N1));
    public double Gap => InputLps - OutputLps - LostLps;
    public bool Balanced => Math.Abs(Gap) <= 1e-9 * Math.Max(1, Math.Abs(InputLps));
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «누수 배분» · 5절 «내가 정한 것»] 누수량을 관망에 나누는 순수 계산.
///   · 배경누수(BABE) → 절점 emitter(지수 N1) — 06장 식(수압에 1차)을 그대로. 07장 계산기(지수 1.5)는 여기서 쓰지 않는다.
///   · 파열누수 → 관별 누수 이력 건수 점수(건수 비 × 연장 비)를 합이 총 파열누수가 되게 맞춰 절점 누수(L/s)로.
///     가이드북 식(두 비율의 곱)은 관별 합이 총량과 다르므로 정규화한다(가이드북 정리 2.18 «내 판단»).
///   · 총누수 일괄 → 총누수 ÷ 접합점 수(Dr.Pipe 관망해석 ① · 가이드북 참고3 ②).
/// ★[조정자 정함 1206 M10] 0.72 에서는 HydroModel 에 수요 범주([DEMANDS])를 넣지 않는다 — 누수는 모두 emitter 로 넣는다:
///   파열 · 일괄의 절점 L/s 는 <see cref="ToEmitters"/> 로 C = q ÷ P^N1 로 바꾸고, 배경누수 계수와 함께 <see cref="ApplyAll"/> 로 넣는다
///   (관망에 넣는 길은 이것 하나 — 한 갈래만 넣을 때도).
///   그러면 누수가 사용량 패턴을 따라 움직이지 않고 수압을 따른다(가이드북 2.19).
/// </summary>
public static class LeakSplit
{
    /// <summary>
    /// 누수 emitter 표식 — 절점 Props 의 이 칸에 «넣은 Emitter 글|N1=…|갈래=계수@기준 수압;…»을 적어 둔다
    /// (갈래 = <see cref="BranchBackground"/> · <see cref="BranchBurst"/> · <see cref="BranchUniform"/> · 계수 L/s/m^N1 · 기준 수압 m).
    /// 다시 넣을 때 넣으려는 갈래의 몫만 지우고 나머지 갈래는 다시 셈해 남긴다. INP 에는 안 쓰인다.
    /// </summary>
    public const string LeakMark = "LeakEmitter";
    public const string BranchBackground = "배경", BranchBurst = "파열", BranchUniform = "일괄";

    private static bool Ok(double v) => double.IsFinite(v);

    /// <summary>배경누수 — 관별 C 와 절점 emitter 계수.</summary>
    public static BackgroundLeakResult Background(HydroNet net, BackgroundLeakInput input)
    {
        var warn = new List<string>();
        double icf = input.Icf, n1 = input.N1;
        if (!(icf > 0) || !Ok(icf)) { warn.Add($"ICF 가 0 이하이거나 숫자가 아님({icf}) — 처음 값 2.0 으로"); icf = 2.0; }
        if (!(n1 > 0) || !Ok(n1)) { warn.Add($"N1 이 0 이하이거나 숫자가 아님({n1}) — 처음 값 1.0 으로"); n1 = 1.0; }
        double scale = 1;
        double? p = input.AvgPressureM;
        if (p is double pm && (!(pm > 0) || !Ok(pm))) { warn.Add($"평균 수압이 0 이하이거나 숫자가 아님({pm} m) — 예상량을 안 냄"); p = null; }
        if (Math.Abs(n1 - 1) > 1e-12)
        {
            if (p is double pr)
            {
                scale = Math.Pow(pr, 1 - n1);
                warn.Add($"N1 = {n1:0.###} — 계수를 관망 평균 수압 {pr:0.##} m 하나로 맞춤(총 누수량은 그 수압에서만 1차 식과 같음)");
            }
            else warn.Add($"N1 = {n1:0.###} 인데 평균 수압이 없음 — 계수를 1차 식 그대로 씀(평균 수압을 넣으면 그 수압에서 누수량이 맞게 바뀜)");
        }
        var r = new BackgroundLeakResult { Icf = icf, N1 = n1, Scale = scale, AvgPressureM = p };
        r.Warnings.AddRange(warn);
        var pipes = DemandSplit.Pipes(net, input.Filter).ToList();
        if (pipes.Count == 0) { r.Warnings.Add("배분할 관 없음 — 배경누수 0"); return r; }
        Share(pipes, input.Connections, input.TotalConnections, "급수전 수", r.PipeConnections, r.Warnings);
        bool noInhouse = input.InhouseKm.Count == 0 && !(input.TotalInhouseKm > 0);
        if (noInhouse)
        {
            double per = Ok(input.InhouseMPerConnection) ? Math.Max(0, input.InhouseMPerConnection) : 4.0;
            foreach (var q in pipes) r.PipeInhouseKm[q.Id] = r.PipeConnections[q.Id] * per / 1000;
            r.Warnings.Add($"옥내관(계량기 뒤) 길이 없음 — 급수전 하나당 {per:0.##} m 로 셈(가이드북 07장)");
        }
        else Share(pipes, input.InhouseKm, input.TotalInhouseKm, "옥내관 길이(km)", r.PipeInhouseKm, r.Warnings);
        var nodes = DemandSplit.NodeMap(net);
        int oneEnd = 0, noEnd = 0;
        foreach (var q in pipes)
        {
            double c = icf * (q.Length / 1000 * input.MainLpdPerKm + r.PipeConnections[q.Id] * input.ConnLpdPerConn + r.PipeInhouseKm[q.Id] * input.InhouseLpdPerKm);
            if (!Ok(c)) { r.Warnings.Add($"{q.Id}: C 가 숫자가 아님(길이 · 단위 누수량 확인) — 뺌"); continue; }
            r.PipeLpdPerM[q.Id] = c;
            int got = DemandSplit.ToEnds(nodes, q, c * scale / 86400, r.NodeEmitter);
            if (got == 1) oneEnd++;
            else if (got == 0) { noEnd++; r.LostLpdPerM += c; }
        }
        if (oneEnd > 0) r.Warnings.Add($"한 끝이 공급 점인 관 {oneEnd}개 — 그 계수는 다른 끝 절점에 모두");
        if (noEnd > 0) r.Warnings.Add($"양 끝이 다 공급 점이거나 절점이 없는 관 {noEnd}개 — 그 계수를 못 나눔");
        if (p is double avg) r.ExpectedM3PerDay = r.SumLpdPerM * avg / 1000;
        return r;
    }

    /// <summary>
    /// 관별 값(급수전 수 · 옥내관 km) — 관별로 준 관은 그 값, 나머지 관은 (총계 − 준 값의 합)을 관 길이 비로. 음수 · 숫자 아님 · 남는 몫이 음수면 알림.
    /// </summary>
    private static void Share(List<HydroPipe> pipes, Dictionary<string, double> given, double total, string what, Dictionary<string, double> into, List<string> warn)
    {
        double used = 0;
        var rest = new List<HydroPipe>();
        int neg = 0;
        foreach (var q in pipes)
        {
            if (given.TryGetValue(q.Id, out double v) && Ok(v))
            {
                if (v < 0) { neg++; v = 0; }
                into[q.Id] = v; used += v;
            }
            else { into[q.Id] = 0; rest.Add(q); }
        }
        if (neg > 0) warn.Add($"{what}이(가) 음수인 관 {neg}개 — 0 으로");
        if (!Ok(total)) { warn.Add($"총 {what}이(가) 숫자가 아님({total}) — 0 으로"); total = 0; }
        if (total < 0) { warn.Add($"총 {what}이(가) 음수({total}) — 0 으로"); total = 0; }
        double left = total - used;
        if (total > 0 && left < -1e-9) { warn.Add($"관별 {what}의 합({used:0.###})이 총계({total:0.###})보다 큼 — 총계를 안 나눔"); return; }
        if (left <= 1e-12) return;
        double len = rest.Sum(q => q.Length);
        if (rest.Count == 0 || len <= 0) { warn.Add($"총 {what} 가운데 {left:0.###} 을(를) 나눌 관 없음(모든 관에 관별 값이 있거나 길이 0)"); return; }
        foreach (var q in rest) into[q.Id] = left * q.Length / len;
    }

    /// <summary>
    /// 파열누수 — 관별 누수 이력 건수 점수 = (건수 ÷ 총건수) × (연장 ÷ 총연장) → 점수의 합으로 나눠 총 파열누수(㎥/일)에 맞춤 →
    /// 관마다 양 끝 절점에 반씩, 절점 누수(L/s · 범주 이름 «파열누수»). 총연장 · 총건수는 고른 관 안에서 센다. 관망에는 <see cref="ToEmitters"/> 로 넣는다.
    /// </summary>
    public static DemandSplitResult Burst(HydroNet net, IReadOnlyDictionary<string, double> burstCounts, double totalBurstM3PerDay, PipeFilter? filter = null)
    {
        var r = new DemandSplitResult { Method = "파열누수", Category = "파열누수" };
        if (!DemandSplit.Positive(totalBurstM3PerDay, "총 파열누수", r)) return r;
        double total = totalBurstM3PerDay / DemandSplit.M3dPerLps;
        r.InputLps = total;
        var pipes = DemandSplit.Pipes(net, filter).ToList();
        var ids = new HashSet<string>(pipes.Select(q => q.Id));
        int outside = burstCounts.Keys.Count(k => !ids.Contains(k));
        if (outside > 0) r.Warnings.Add($"고른 관에 없는 누수 이력 {outside}건 줄 — 뺌");
        int neg = burstCounts.Count(kv => ids.Contains(kv.Key) && (kv.Value < 0 || !Ok(kv.Value)));
        if (neg > 0) r.Warnings.Add($"누수 건수가 음수이거나 숫자가 아닌 관 {neg}개 — 0 으로");
        double n = pipes.Sum(q => Count(burstCounts, q.Id)), len = pipes.Sum(q => Ok(q.Length) ? q.Length : 0);
        if (n <= 0 || len <= 0)
        {
            r.LostLps = total;
            r.Warnings.Add($"고른 관에 누수 이력이 없음(또는 연장 0) — 파열누수 {totalBurstM3PerDay:0.###} ㎥/일을 못 나눔");
            return r;
        }
        DemandSplit.ByWeight(net, pipes.Select(q => (q, Count(burstCounts, q.Id) / n * ((Ok(q.Length) ? q.Length : 0) / len))).Where(x => x.Item2 > 0).ToList(), total, r);
        return r;
    }

    private static double Count(IReadOnlyDictionary<string, double> d, string id) => d.TryGetValue(id, out double v) && v > 0 && Ok(v) ? v : 0;

    /// <summary>총누수 일괄 — 총누수(㎥/일) ÷ 접합점 수를 절점마다 같게, 절점 누수(L/s · 범주 이름 «누수»). nodeIds 를 주면 그 접합점만. 관망에는 <see cref="ToEmitters"/> 로 넣는다.</summary>
    public static DemandSplitResult Uniform(HydroNet net, double totalLeakM3PerDay, IReadOnlySet<string>? nodeIds = null)
    {
        var r = new DemandSplitResult { Method = "누수 일괄", Category = "누수" };
        if (!DemandSplit.Positive(totalLeakM3PerDay, "총누수", r)) return r;
        double total = totalLeakM3PerDay / DemandSplit.M3dPerLps;
        r.InputLps = total;
        var js = net.Nodes.Where(n => DemandSplit.IsJunction(n) && (nodeIds == null || nodeIds.Contains(n.Id))).ToList();
        if (js.Count == 0) { r.LostLps = total; r.Warnings.Add($"접합점 없음 — 총누수 {totalLeakM3PerDay:0.###} ㎥/일을 못 나눔"); return r; }
        foreach (var n in js) DemandSplit.Add(r.NodeLps, n.Id, total / js.Count);
        return r;
    }

    /// <summary>
    /// 절점 누수(L/s — 파열 · 일괄 배분 결과)를 emitter 계수로 — C = q ÷ P^N1(L/s/m^N1). P 는 절점 수압(m — 최근 해석 결과),
    /// 없거나 0 이하면 관망 평균 수압(avgPressureM) + 알림, 그것도 없으면 그 절점은 못 바꾼 양으로 남긴다.
    /// 그 수압에서만 넣은 누수량과 같고, 해석에서는 수압에 따라 움직인다(사용량 패턴을 따르지 않음).
    /// </summary>
    public static LeakEmitterResult ToEmitters(DemandSplitResult leak, double n1 = 1.0, IReadOnlyDictionary<string, double>? nodePressureM = null, double? avgPressureM = null)
    {
        var warn = new List<string>();
        if (!(n1 > 0) || !Ok(n1)) { warn.Add($"N1 이 0 이하이거나 숫자가 아님({n1}) — 처음 값 1.0 으로"); n1 = 1.0; }
        double? avg = avgPressureM;
        if (avg is double a0 && (!(a0 > 0) || !Ok(a0))) { warn.Add($"관망 평균 수압이 0 이하이거나 숫자가 아님({a0} m) — 안 씀"); avg = null; }
        var r = new LeakEmitterResult { Category = leak.Category, N1 = n1 };
        r.Warnings.AddRange(warn);
        int byAvg = 0, none = 0, neg = 0;
        foreach (var (id, q) in leak.NodeLps)
        {
            if (!(q > 0) || !Ok(q)) { if (q != 0) neg++; continue; }
            r.InputLps += q;
            double? p = nodePressureM != null && nodePressureM.TryGetValue(id, out double pn) && pn > 0 && Ok(pn) ? pn : null;
            if (p == null && avg != null) { p = avg; byAvg++; }
            if (p is not double pp) { none++; r.LostLps += q; continue; }
            r.NodeEmitter[id] = q / Math.Pow(pp, n1);
            r.PressureM[id] = pp;
        }
        if (byAvg > 0) r.Warnings.Add($"절점 수압이 없는 {byAvg}곳 — 관망 평균 수압 {avg:0.##} m 로 셈");
        if (none > 0) r.Warnings.Add($"수압이 없어 emitter 로 못 바꾼 절점 {none}곳({r.LostLps:0.###} L/s) — 해석 결과나 평균 수압을 넣을 것");
        if (neg > 0) r.Warnings.Add($"누수가 음수이거나 숫자가 아닌 절점 {neg}곳 — 뺌");
        if (leak.NodeLps.Count == 0) r.Warnings.Add("바꿀 절점 누수 없음");
        return r;
    }

    /// <summary>EPANET 의 Emitter Exponent 처음 값(옵션이 비었을 때 엔진이 쓰는 값).</summary>
    public const double EpanetDefaultExponent = 0.5;

    /// <summary>한 갈래의 넣을 몫 — 절점 → 계수(L/s/m^N1) · 기준 수압(절점 수압 → 없으면 평균 수압).</summary>
    private sealed record Branch(string Name, IReadOnlyDictionary<string, double> Coef, IReadOnlyDictionary<string, double>? NodeP, IReadOnlyDictionary<string, double>? NodeP2, double? AvgP);

    /// <summary>표식의 갈래 몫 — 계수(L/s/m^N1 · 흐름 단위 바꾸기 전) · 기준 수압(m · 모르면 null).</summary>
    private sealed record MarkPart(string Name, double Coef, double? P);

    private static string MarkValue(string? mark) => (mark ?? "").Split('|')[0].Trim();

    /// <summary>
    /// 표식 글 읽기 — «값|N1=…|갈래=계수@수압;…». 옛 꼴(값만)이나 N1 을 못 읽는 표식은 N1 = null · 갈래 없음(통째로 지움 — F3).
    /// 갈래 몫 가운데 읽지 못한 것(«=» · «@» 없음 · 계수가 0 이하 · 수압 글이 숫자 아님 · 모르는 갈래 이름)은 bad 로 센다.
    /// </summary>
    private static (string Value, double? N1, List<MarkPart> Parts, int Bad) ParseMark(string? mark)
    {
        var inv = CultureInfo.InvariantCulture;
        var seg = (mark ?? "").Split('|');
        var parts = new List<MarkPart>();
        if (seg.Length < 2 || !seg[1].StartsWith("N1=", StringComparison.Ordinal)
            || !double.TryParse(seg[1][3..], NumberStyles.Float, inv, out double n1) || !(n1 > 0) || !Ok(n1))
            return (seg[0].Trim(), null, parts, 0);
        int bad = 0;
        if (seg.Length >= 3)
            foreach (string one in seg[2].Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = one.IndexOf('='), at = one.IndexOf('@');
                string name = eq > 0 ? one[..eq].Trim() : "", ptext = at > eq ? one[(at + 1)..].Trim() : "";
                if (eq <= 0 || at < eq || name is not (BranchBackground or BranchBurst or BranchUniform)
                    || !double.TryParse(one[(eq + 1)..at], NumberStyles.Float, inv, out double c) || !(c > 0) || !Ok(c)) { bad++; continue; }
                double? p = null;
                if (ptext.Length > 0)
                {
                    if (!double.TryParse(ptext, NumberStyles.Float, inv, out double pv) || !(pv > 0) || !Ok(pv)) { bad++; continue; }
                    p = pv;
                }
                parts.Add(new MarkPart(name, c, p));
            }
        return (seg[0].Trim(), n1, parts, bad);
    }

    /// <summary>
    /// 누수 emitter 를 관망에 넣는 하나뿐인 길(조정자 정함 M-b) — 배경 · 파열 · 일괄을 한 번에 더해 넣는다. 돌려줌 = 알림.
    ///   · 갈래마다 기준 수압 규칙: 배경 = 그 결과의 평균 수압(없으면 avgPressureM) · 파열 · 일괄 = 계수를 셀 때 쓴 절점 수압(없으면 refPressureM → avgPressureM).
    ///   · 결과의 N1 이 넣는 N1 과 다른 갈래는 빼고 알린다(EPANET 지수는 관망에 하나).
    ///   · 다시 넣기: 앞서 넣은 누수 emitter(표식 값 = Emitter 값) 가운데 «이번에 넣는 갈래»의 몫만 지운다. 넣지 않는 갈래의 몫은 표식에서 다시 읽어
    ///     함께 넣는다(N1 이 다르면 지우고 알림). 갈래를 비우려면 빈 결과를 넘긴다. 표식과 값이 다르면 손댄 값으로 보고 그대로 둔다.
    ///   · 계수는 관망의 흐름 단위로 바꿔 Props["Emitter"] 에 적는다(INP [EMITTERS] 는 단위를 안 바꾼다). 표식 없는 emitter(소화전 등)가 있는 절점에는 더하지 않는다.
    ///   · 지수: 옵션 «Emitter Exponent» 가 비었으면 EPANET 처음 값 0.5 로 읽는다(N1).
    ///      같음 → 그대로 · 다르고 표식 없는 emitter 가 없음 → 옵션을 N1 로 바꾸고 알림(이후 넣는 소화전도 이 지수를 따름) ·
    ///      다르고 표식 없는 emitter 가 있음 → 옵션은 그대로 두고 누수 계수를 C × P^(N1 − 있는 지수)로 바꿔 넣는다(N5 · 기준 수압 P 에서 같은 양 · P 가 없으면 그 몫은 넣지 않음).
    /// </summary>
    public static List<string> ApplyAll(HydroNet net, double n1, BackgroundLeakResult? background = null, LeakEmitterResult? burst = null, LeakEmitterResult? uniform = null,
        IReadOnlyDictionary<string, double>? refPressureM = null, double? avgPressureM = null)
    {
        var notes = new List<string>();
        if (!(n1 > 0) || !Ok(n1)) { notes.Add($"N1 이 0 이하이거나 숫자가 아님({n1}) — 처음 값 1.0 으로"); n1 = 1.0; }
        double? avg = avgPressureM;
        if (avg is double a0 && (!(a0 > 0) || !Ok(a0))) { notes.Add($"평균 수압이 0 이하이거나 숫자가 아님({a0} m) — 안 씀"); avg = null; }
        var branches = new List<Branch>();
        var asked = new List<string>();
        var rejected = new Dictionary<string, double>();          // 갈래 이름 → 그 결과의 N1(알림은 Apply 에서 — G1)
        void Add(string name, double bn1, IReadOnlyDictionary<string, double> coef, IReadOnlyDictionary<string, double>? np, IReadOnlyDictionary<string, double>? np2, double? ap)
        {
            if (Math.Abs(bn1 - n1) > 1e-9)
            {
                // F1: N1 이 다른 결과는 «넣지 않은 갈래» — 앞 몫을 지우지 않고 표식에서 다시 넣는다
                rejected[name] = bn1;
                return;
            }
            asked.Add(name);
            branches.Add(new Branch(name, coef, np, np2, ap));
        }
        if (background != null) Add(BranchBackground, background.N1, background.NodeEmitter, null, null, background.AvgPressureM ?? avg);
        if (burst != null) Add(BranchBurst, burst.N1, burst.NodeEmitter, burst.PressureM, refPressureM, avg);
        if (uniform != null) Add(BranchUniform, uniform.N1, uniform.NodeEmitter, uniform.PressureM, refPressureM, avg);
        notes.AddRange(Apply(net, n1, asked, rejected, branches));
        return notes;
    }

    private static List<string> Apply(HydroNet net, double n1, IReadOnlyCollection<string> asked, IReadOnlyDictionary<string, double> rejected, IReadOnlyList<Branch> branches)
    {
        var notes = new List<string>();
        var inv = CultureInfo.InvariantCulture;
        static bool Positive(Dictionary<string, string> props) =>
            props.TryGetValue("Emitter", out var ev) && double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out double e) && e > 0;
        var names = new HashSet<string>(asked);
        // 1) 앞 누수 emitter — 표식과 값이 같으면 떼고, 이번에 넣지 않는 갈래의 몫은 남겨 다시 넣는다
        var all = new Dictionary<string, List<MarkPart>>();
        void Put(string id, MarkPart part) { if (!all.TryGetValue(id, out var l)) all[id] = l = new List<MarkPart>(); l.Add(part); }
        int removed = 0, edited = 0, oldForm = 0, badParts = 0;
        var keptNames = new SortedSet<string>(StringComparer.Ordinal);
        var droppedN1 = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var n in net.Nodes)
        {
            if (!n.Props.TryGetValue(LeakMark, out var mark)) continue;
            var (val, mn1, parts, bad) = ParseMark(mark);
            if (n.Props.TryGetValue("Emitter", out var ev) && (ev ?? "").Trim() == val)
            {
                n.Props.Remove("Emitter"); removed++;
                if (mn1 == null) oldForm++;
                badParts += bad;
                foreach (var part in parts)
                {
                    if (names.Contains(part.Name)) continue;
                    if (mn1 is double x && Math.Abs(x - n1) > 1e-9) { droppedN1.Add(part.Name); continue; }
                    Put(n.Id, part);
                    if (!rejected.ContainsKey(part.Name)) keptNames.Add(part.Name);
                }
            }
            else edited++;
            n.Props.Remove(LeakMark);
        }
        // 빠진 갈래(N1 다름) 알림 — 앞 몫도 N1 이 달라 지워졌으면 한 줄로(G1: «그대로 둠» · «지움» 두 줄이 어긋나지 않게)
        foreach (var (name, bn1) in rejected)
        {
            string rn = bn1.ToString("0.###", inv), wn = n1.ToString("0.###", inv);
            if (droppedN1.Remove(name)) notes.Add($"이번 {name}은 N1 이 달라({rn} ≠ {wn}) 빼고, 앞 {name} 몫도 N1 이 달라 지움 — 지금 관망에 {name}누수 없음(같은 N1 으로 다시 셀 것)");
            else notes.Add($"{name} N1 {rn} ≠ {wn} — 이번 {name}은 빼고 앞 {name} 몫 그대로 둠(같은 N1 으로 다시 셀 것)");
        }
        // 2) 이번 갈래들의 몫
        int byAvg = 0;
        var avgUsed = new SortedSet<double>();
        foreach (var b in branches)
            foreach (var (id, c) in b.Coef)
            {
                if (!(c > 0) || !Ok(c)) continue;
                static double? Valid(IReadOnlyDictionary<string, double>? d, string k) => d != null && d.TryGetValue(k, out double v) && v > 0 && Ok(v) ? v : null;
                double? p = Valid(b.NodeP, id) ?? Valid(b.NodeP2, id);
                if (p == null && b.AvgP is double ap && ap > 0 && Ok(ap)) { p = ap; if (b.Name != BranchBackground) { byAvg++; avgUsed.Add(ap); } }
                Put(id, new MarkPart(b.Name, c, p));
            }
        // 3) 지수 — 빈 옵션은 EPANET 처음 값 0.5 · 옵션 칸은 넣은 몫이 있을 때만 바꾼다(아래 5 · F2)
        string have = net.Options.Ex("Emitter Exponent");
        double haveV = EpanetDefaultExponent;
        bool badHave = have.Length > 0 && !(double.TryParse(have, NumberStyles.Float, inv, out haveV) && haveV > 0 && Ok(haveV));
        if (badHave) haveV = EpanetDefaultExponent;
        string label = have.Length == 0 ? "빈칸(EPANET 처음 값 0.5)" : have, want = n1.ToString("0.###", inv);
        bool others = net.Nodes.Any(n => Positive(n.Props));          // 표식은 위에서 다 뗐다 — 남은 emitter 는 모두 표식 없는 것
        bool same = Math.Abs(haveV - n1) < 1e-9, convert = !same && others;
        // 4) 절점마다 더해 넣기
        double f = HydroOptions.PerLps(net.Options.FlowUnits);
        var nodes = DemandSplit.NodeMap(net);
        int put = 0, foreign = 0, missing = 0, noRef = 0;
        foreach (var (id, parts) in all)
        {
            if (!nodes.TryGetValue(id, out var n) || !DemandSplit.IsJunction(n)) { missing++; continue; }
            if (Positive(n.Props)) { foreign++; continue; }
            double sum = 0;
            var used = new List<MarkPart>();
            foreach (var part in parts)
            {
                double c = part.Coef;
                if (convert)
                {
                    if (part.P is not double pp) { noRef++; continue; }
                    c *= Math.Pow(pp, n1 - haveV);
                }
                sum += c; used.Add(part);
            }
            if (used.Count == 0) continue;
            string s = (sum * f).ToString("0.############", inv);
            string Num(double v) => v.ToString("R", inv);
            n.Props["Emitter"] = s;
            n.Props[LeakMark] = s + "|N1=" + Num(n1) + "|" + string.Join(";", used.Select(u => $"{u.Name}={Num(u.Coef)}@{(u.P is double q ? Num(q) : "")}"));
            put++;
        }
        // 5) 지수 옵션 칸 — 넣은 몫이 없으면 건드리지 않는다(F2: 누수 없이 지수만 N1 으로 바뀌어 뒤에 넣는 소화전이 틀리지 않게)
        if (all.Count > 0 && badHave) notes.Add($"Emitter Exponent «{have}» 를 못 읽음 — EPANET 처음 값 0.5 로 봄");
        if (put > 0 && same) net.Options.Extra["Emitter Exponent"] = have.Length > 0 ? have : want;
        else if (put > 0 && !others)
        {
            net.Options.Extra["Emitter Exponent"] = want;
            notes.Add($"Emitter Exponent {label} → {want}(표식 없는 emitter 없음) — 이후 넣는 소화전 emitter 도 이 지수를 따름(EPANET 지수는 관망에 하나)");
        }
        else if (convert && all.Count > 0)
            notes.Add($"Emitter Exponent 가 {label} — 표식 없는 emitter(소화전 등)가 있어 바꾸지 않음 · 누수 계수를 기준 수압 P 에서 같은 양이 되게 "
                + $"C × P^({want} − {haveV.ToString("0.###", inv)}) 로 바꿔 넣음(P 와 다른 수압에서는 지수 {haveV.ToString("0.###", inv)} 로 움직임)");
        if (removed > 0 && (asked.Count > 0 || rejected.Count == 0)) notes.Add(asked.Count > 0 ? $"앞서 넣은 누수 emitter {removed}곳에서 이번 갈래({string.Join(" · ", asked)})의 몫을 지우고 다시 넣음"
            : $"넣을 갈래가 없음 — 앞서 넣은 누수 emitter {removed}곳을 그대로 다시 넣음(갈래를 비우려면 빈 결과를 넘길 것)");
        if (keptNames.Count > 0) notes.Add($"이번에 넣지 않은 갈래({string.Join(" · ", keptNames)})의 앞 몫은 그대로 남김");
        if (droppedN1.Count > 0) notes.Add($"앞서 넣은 갈래({string.Join(" · ", droppedN1)})는 N1 이 달라 지움 — 그 갈래도 N1 = {want} 로 다시 넣을 것");
        if (oldForm > 0) notes.Add($"옛 꼴이거나 N1 을 못 읽는 누수 표식 {oldForm}곳 — 통째로 지움");
        if (badParts > 0) notes.Add($"읽지 못한 누수 몫 {badParts}개 — 지움");
        if (edited > 0) notes.Add($"누수 표식과 값이 다른 emitter {edited}곳 — 손댄 값으로 보고 그대로 둠(표식만 뗌)");
        if (foreign > 0) notes.Add($"다른 emitter(소화전 등)가 이미 있는 절점 {foreign}곳 — 누수를 더하지 않음");
        if (convert && byAvg > 0) notes.Add($"절점 기준 수압이 없어 평균 수압 {string.Join(" · ", avgUsed.Select(v => v.ToString("0.##", inv)))} m 로 계수를 맞춘 몫 {byAvg}개");
        if (noRef > 0) notes.Add($"기준 수압이 없어 지수를 맞추지 못해 넣지 않은 몫 {noRef}개 — 절점 수압이나 평균 수압을 넣을 것");
        if (missing > 0) notes.Add($"관망에 없거나 접합점이 아닌 절점 {missing}곳 — 뺌");
        if (put == 0 && all.Count == 0) notes.Add("넣을 누수 emitter 없음");
        return notes;
    }

    /// <summary>
    /// 관망의 누수 emitter 표식을 사용자 값(HydroEdits — 도킹 칸이 관망을 다시 만들 때 Props 로 다시 넣는 값)에도 남긴다. 돌려줌 = 알림.
    ///   · 표식 단 절점 → edits 의 그 절점 Extra 에 «Emitter»(넣은 값) · «LeakEmitter»(표식 글 그대로) — 새 NodeEdit 이면 자리 지문(At)도.
    ///     그 절점의 옛 사용자 값이 다른 자리(At · 0.5 m 넘게)를 가리키면 붙이지 않고 알린다(L-c).
    ///   · edits 에 누수 표식이 있는데 관망에서 표식이 없어진 절점(다시 넣으며 지운 앞 누수) → Extra 의 두 칸을 뗀다(Emitter 는 표식과 같을 때만).
    /// 한계: .net 파일(EPANET 원래 꼴)에는 표식 칸이 없다 — .net 으로 저장했다 다시 읽은 관망에서는 누수 emitter 가 표식 없는 emitter(소화전처럼)로 보여
    /// 다시 넣을 때 지워지지 않는다. HydroEdits 를 같이 저장 · 적용하는 흐름(도킹 칸)에서만 표식이 이어진다. 또 표식 칸은 EPANET 속성 창의
    /// 나머지 줄(Extra)에 «LeakEmitter» 로 보일 수 있다.
    /// </summary>
    public static List<string> KeepInEdits(HydroNet net, HydroEdits edits)
    {
        var notes = new List<string>();
        var marked = new HashSet<string>();
        int kept = 0, cleared = 0, moved = 0;
        foreach (var n in net.Nodes)
        {
            if (!n.Props.TryGetValue(LeakMark, out var mark) || !n.Props.TryGetValue("Emitter", out var ev) || (ev ?? "").Trim() != MarkValue(mark)) continue;
            marked.Add(n.Id);
            if (edits.Nodes.TryGetValue(n.Id, out var e))
            {
                // 옛 사용자 값이 다른 자리를 가리키면(이름이 다른 절점으로 옮겨 감) 붙이지 않는다 — 다시 만들 때 «주인 잃은 값»이 되어 누수가 빠지므로
                if (e.At.Length > 0 && HydroEdits.ParseAt(e.At) is { Count: 1 } at && (Math.Abs(at[0].X - n.X) > 0.5 || Math.Abs(at[0].Y - n.Y) > 0.5)) { moved++; continue; }
            }
            else edits.Nodes[n.Id] = e = new HydroEdits.NodeEdit { At = HydroEdits.AtText((n.X, n.Y)) };
            e.Extra["Emitter"] = MarkValue(mark); e.Extra[LeakMark] = mark!; kept++;
        }
        foreach (var (id, e) in edits.Nodes.ToList())
        {
            if (marked.Contains(id) || !e.Extra.TryGetValue(LeakMark, out var mark)) continue;
            if (e.Extra.TryGetValue("Emitter", out var ev) && (ev ?? "").Trim() == MarkValue(mark)) e.Extra.Remove("Emitter");
            e.Extra.Remove(LeakMark); cleared++;
            if (e.IsEmpty) edits.Nodes.Remove(id);
        }
        if (kept > 0) notes.Add($"누수 emitter {kept}곳을 사용자 값(HydroEdits)에 표식과 함께 남김");
        if (cleared > 0) notes.Add($"사용자 값에서 앞 누수 emitter {cleared}곳을 뗌");
        if (moved > 0) notes.Add($"사용자 값이 다른 자리를 가리키는 절점 {moved}곳 — 누수를 붙이지 않음(옛 사용자 값 확인 · 관망을 다시 만들면 그 누수는 빠짐)");
        return notes;
    }
}
