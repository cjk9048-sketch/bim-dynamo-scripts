using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>
/// 배분에 넣을 관 고르기 — 고른 관 이름(null = 모두) · 관경 범위(mm, 양 끝 포함). 펌프 · 밸브(Kind 가 빈 글이 아닌 것)는 늘 뺀다.
/// </summary>
public sealed record PipeFilter(IReadOnlySet<string>? Ids = null, double MinDiaMm = 0, double MaxDiaMm = double.PositiveInfinity)
{
    public bool Takes(HydroPipe p) => p.Kind.Length == 0 && (Ids == null || Ids.Contains(p.Id)) && p.DiaMm >= MinDiaMm - 1e-9 && p.DiaMm <= MaxDiaMm + 1e-9;
}

/// <summary>블록 하나의 배분 내역 — 이름 · 면적(ha) · 블록 총량(L/s) · 안에 든 관 수.</summary>
public sealed record BlockShare(string Name, double AreaHa, double TotalLps, int Pipes);

/// <summary>
/// 수요(또는 누수 수요) 배분 결과 — 절점별 수요(L/s)와 배분 전후 총량 맞춤.
/// 맞춤: 배분 전 총량 = 배분 후 총량(절점 수요의 합) + 못 나눈 양. <see cref="Balanced"/> 가 거짓이면 셈이 틀린 것이다.
/// </summary>
public sealed class DemandSplitResult
{
    /// <summary>방식 이름(«계량기-요금» · «관 길이 비례» · «블록 면적 × 원단위» · «계획 급수량 × 비율» · «파열누수» · «누수 일괄»).</summary>
    public string Method { get; init; } = "";
    /// <summary>
    /// 범주 이름 — 빈 글 = 기본 수요 · «파열누수» · «누수». 보고서에 남기는 이름이다 — 0.72 는 INP 에 범주로 쓰지 않고,
    /// 누수는 <see cref="LeakSplit.ToEmitters"/> 로 emitter 로 넣는다(조정자 정함 M10).
    /// </summary>
    public string Category { get; init; } = "";
    /// <summary>절점 이름 → 수요(L/s).</summary>
    public Dictionary<string, double> NodeLps { get; } = new();
    /// <summary>관 이름 → 그 관에 나눈 몫(L/s). 계량기 방식 · 일괄 방식은 비어 있다.</summary>
    public Dictionary<string, double> PipeLps { get; } = new();
    /// <summary>블록 방식의 블록별 내역(다른 방식은 비어 있다).</summary>
    public List<BlockShare> Blocks { get; } = new();
    /// <summary>배분 전 총량(L/s).</summary>
    public double InputLps { get; set; }
    /// <summary>못 나눈 양(L/s) — 나눌 관이 없음 · 관의 양 끝이 다 공급 점 · 관에 못 붙인 계량기 …</summary>
    public double LostLps { get; set; }
    /// <summary>배분 후 총량(L/s) = 절점 수요의 합.</summary>
    public double OutputLps => NodeLps.Values.Sum();
    /// <summary>배분 전 − (배분 후 + 못 나눈 양)(L/s) — 0 이어야 한다.</summary>
    public double Gap => InputLps - OutputLps - LostLps;
    public bool Balanced => Math.Abs(Gap) <= 1e-9 * Math.Max(1, Math.Abs(InputLps));
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «수요 배분 4방식»] 절점 기본 수요(L/s)를 내는 순수 계산 — 관망(HydroNet)은 읽기만 하고 고치지 않는다.
///   ① 계량기-요금(NetRepair.Build 가 이미 나눈 것을 같은 결과 형으로) ② 관 길이 비례 ③ 블록 면적 × 원단위 ④ 계획 급수량 × 비율.
/// 관의 몫은 양 끝 접합점에 반씩(가이드북 06장 표 6.2 «해당 배수관로 양 끝 절점에 반씩»). 한 끝이 공급 점(배수지 · 탱크)이면 다른 끝에 모두,
/// 두 끝이 다 공급 점이면 못 나눈 양으로 남긴다(공급 점은 수요를 받지 않는다 — NetRepair.Build 와 같은 규칙).
/// </summary>
public static class DemandSplit
{
    /// <summary>1 ㎥/일 = 1000 L / 86400 s → ㎥/일 ÷ 86.4 = L/s.</summary>
    public const double M3dPerLps = 86.4;

    /// <summary>
    /// ① 계량기-요금 방식 — NetRepair.Build 가 계량기 수요를 관 위 자리 비율로 양 끝 절점에 나눈 결과를 같은 결과 형으로 감싼다.
    /// 배분 전 = 계량기 수요의 합 · 배분 후 = 만든 관망의 접합점 수요 합 ·
    /// 못 나눈 양 = built.DemandLost(관에 못 붙인 계량기 · 끊긴 덩어리) + 공급 점에서 뺀 수요(= 배분 전 − built.DemandTotal − built.DemandLost).
    /// 그래서 맞춤(Gap)은 «built.DemandTotal = 관망의 접합점 수요 합»을 확인한다. NetRepair.Build 의 알림(Notes)도 그대로 담는다.
    /// </summary>
    public static DemandSplitResult FromMeters(RawNet raw, NetRepair.Built built)
    {
        var r = new DemandSplitResult { Method = "계량기-요금" };
        r.InputLps = raw.Meters.Sum(m => m.Demand);
        foreach (var n in built.Net.Nodes)
            if (IsJunction(n) && n.Demand != 0) r.NodeLps[n.Id] = n.Demand;
        double atSupply = r.InputLps - built.DemandTotal - built.DemandLost;
        r.LostLps = built.DemandLost + atSupply;
        if (raw.Meters.Count == 0) r.Warnings.Add("계량기 없음 — 나눈 수요 0");
        if (raw.Meters.Any(m => m.Demand < 0)) r.Warnings.Add("수요가 음수인 계량기가 있음 — 사용량 표를 확인");
        if (Math.Abs(built.DemandLost) > 1e-9) r.Warnings.Add($"못 나눈 수요 {built.DemandLost:0.###} L/s(관에 못 붙인 계량기 · 끊긴 덩어리)");
        if (Math.Abs(atSupply) > 1e-9) r.Warnings.Add($"공급 점에서 뺀 수요 {atSupply:0.###} L/s");
        if (!r.Balanced) r.Warnings.Add($"관망의 접합점 수요 합({r.OutputLps:0.###})이 배분한 수요({built.DemandTotal:0.###})와 다름 — 관망 확인");
        r.Warnings.AddRange(built.Notes);
        return r;
    }

    /// <summary>
    /// ② 관 길이 비례 — 총 수요(L/s)를 고른 관의 길이 비로 나눠 관마다 양 끝 절점에 반씩.
    /// </summary>
    public static DemandSplitResult ByLength(HydroNet net, double totalLps, PipeFilter? filter = null)
    {
        var r = new DemandSplitResult { Method = "관 길이 비례" };
        if (!Positive(totalLps, "총 수요", r)) return r;
        r.InputLps = totalLps;
        ByWeight(net, Pipes(net, filter).Select(p => (p, p.Length)).ToList(), totalLps, r);
        return r;
    }

    /// <summary>
    /// ③ 블록 면적 × 원단위 — 블록마다 총량(블록 총량이 있으면 그것, 없으면 면적(ha) × 원단위(L/s/ha))을
    /// 블록 안의 관(양 끝 절점을 이은 곧은 선의 가운데 점이 다각형 안에 든 관)에 길이 비로 나눈다.
    /// 좌표는 m 로 본다(면적 ㎡ ÷ 10000 = ha). 겹친 블록 안의 관은 두 블록에서 다 받는다(알림).
    /// </summary>
    public static DemandSplitResult ByBlocks(HydroNet net, IEnumerable<DemandBlock> blocks, PipeFilter? filter = null)
    {
        var r = new DemandSplitResult { Method = "블록 면적 × 원단위" };
        var nodes = NodeMap(net);
        var pipes = Pipes(net, filter).ToList();
        var hits = new Dictionary<string, int>();
        int count = 0;
        foreach (var b in blocks ?? Enumerable.Empty<DemandBlock>())
        {
            count++;
            string name = b.Name.Length > 0 ? b.Name : $"블록{count}";
            if (b.Polygon.Count < 3) { r.Warnings.Add($"{name}: 다각형 점이 3개 미만 — 뺌"); continue; }
            double ha = Area(b.Polygon) / 10000.0;
            double total = b.TotalLps ?? ha * b.UnitLpsPerHa;
            if (!double.IsFinite(total) || total <= 0) { r.Warnings.Add($"{name}: 블록 총량이 0 이하(면적 {ha:0.###} ha · 원단위 {b.UnitLpsPerHa:0.###} L/s/ha) — 뺌"); continue; }
            var inside = new List<(HydroPipe P, double W)>();
            foreach (var p in pipes)
            {
                if (!nodes.TryGetValue(p.From, out var a) || !nodes.TryGetValue(p.To, out var c)) continue;
                if (!Inside(new P2((a.X + c.X) / 2, (a.Y + c.Y) / 2), b.Polygon)) continue;
                inside.Add((p, p.Length));
                hits[p.Id] = hits.TryGetValue(p.Id, out int h) ? h + 1 : 1;
            }
            r.InputLps += total;
            r.Blocks.Add(new BlockShare(name, ha, total, inside.Count));
            if (inside.Count == 0) { r.LostLps += total; r.Warnings.Add($"{name}: 안에 든 관 없음 — {total:0.###} L/s 를 못 나눔"); continue; }
            ByWeight(net, inside, total, r);
        }
        if (count == 0) r.Warnings.Add("블록 없음 — 나눈 수요 0");
        int twice = hits.Count(kv => kv.Value > 1);
        if (twice > 0) r.Warnings.Add($"블록이 겹쳐 두 번 넘게 받은 관 {twice}개 — 블록 경계를 확인");
        return r;
    }

    /// <summary>
    /// 계획 급수량(L/s) = 일최대급수량(㎥/일) × 몫(이 관망이 맡는 비율) × 시간계수(첨두) ÷ 86.4.
    /// 시간계수는 설계기준(2022) 1.9 대로 실적 · 유사지역 조사로 정한다 — 처음 값 1.0(첨두를 안 곱함).
    /// </summary>
    public static double PlanLps(double dailyMaxM3PerDay, double share = 1, double peakFactor = 1) => dailyMaxM3PerDay * share * peakFactor / M3dPerLps;

    /// <summary>
    /// ④ 계획 급수량 × 비율 — <see cref="PlanLps"/> 로 바꾼 총량을, 절점 비율(nodeWeights · 합으로 나눠 씀)이 있으면 그 비율로 접합점에,
    /// 없으면 관 길이 비례(②)로 나눈다.
    /// </summary>
    public static DemandSplitResult ByPlan(HydroNet net, double dailyMaxM3PerDay, double share = 1, double peakFactor = 1, PipeFilter? filter = null, IReadOnlyDictionary<string, double>? nodeWeights = null)
    {
        var r = new DemandSplitResult { Method = "계획 급수량 × 비율" };
        if (!Positive(dailyMaxM3PerDay, "일최대급수량", r) || !Positive(share, "몫(비율)", r) || !Positive(peakFactor, "시간계수", r)) return r;
        if (share > 1) r.Warnings.Add($"몫(비율) {share:0.###} 이 1 보다 큼 — 계획 급수량보다 많이 나눔");
        double total = PlanLps(dailyMaxM3PerDay, share, peakFactor);
        r.InputLps = total;
        if (nodeWeights == null) { ByWeight(net, Pipes(net, filter).Select(p => (p, p.Length)).ToList(), total, r); return r; }
        var nodes = NodeMap(net);
        var take = new List<(string Id, double W)>();
        int bad = 0;
        foreach (var (id, w) in nodeWeights)
        {
            if (!(w > 0)) { if (w < 0 || double.IsNaN(w)) bad++; continue; }
            if (!nodes.TryGetValue(id, out var n) || !IsJunction(n)) { bad++; continue; }
            take.Add((id, w));
        }
        if (bad > 0) r.Warnings.Add($"비율을 못 쓴 절점 {bad}곳(없는 이름 · 공급 점 · 음수) — 나머지 절점의 비율 합으로 나눔");
        double sw = take.Sum(x => x.W);
        if (sw <= 0) { r.LostLps = total; r.Warnings.Add($"쓸 수 있는 절점 비율 없음 — {total:0.###} L/s 를 못 나눔"); return r; }
        foreach (var (id, w) in take) Add(r.NodeLps, id, total * w / sw);
        return r;
    }

    // ── 안쪽 도우미(누수 배분도 함께 씀) ─────────────────────────────

    /// <summary>값이 0 보다 큰가 — 아니면 알림을 남기고 거짓.</summary>
    internal static bool Positive(double v, string what, DemandSplitResult r)
    {
        if (v > 0 && !double.IsInfinity(v)) return true;
        r.Warnings.Add($"{what}이(가) 0 이하이거나 숫자가 아님({v}) — 나눌 것 없음");
        return false;
    }

    internal static IEnumerable<HydroPipe> Pipes(HydroNet net, PipeFilter? filter) => net.Pipes.Where(p => (filter ?? new PipeFilter()).Takes(p));

    internal static Dictionary<string, HydroNode> NodeMap(HydroNet net)
    {
        var d = new Dictionary<string, HydroNode>();
        foreach (var n in net.Nodes) d[n.Id] = n;
        return d;
    }

    /// <summary>수요 · 누수를 받을 수 있는 절점(접합점) — 배수지 · 탱크는 아니다.</summary>
    internal static bool IsJunction(HydroNode? n) => n != null && n.Kind == HydroNodeKind.Junction && !n.Tank;

    internal static void Add(Dictionary<string, double> d, string id, double q)
    {
        if (q == 0) return;
        d[id] = (d.TryGetValue(id, out double o) ? o : 0) + q;
    }

    /// <summary>
    /// 관 하나의 몫 q 를 양 끝 접합점에 반씩 — 한 끝만 접합점이면 그 끝에 모두. 돌려줌 = 받은 끝의 수(0 이면 못 나눔).
    /// </summary>
    internal static int ToEnds(Dictionary<string, HydroNode> nodes, HydroPipe p, double q, Dictionary<string, double> into)
    {
        bool a = nodes.TryGetValue(p.From, out var na) && IsJunction(na);
        bool b = nodes.TryGetValue(p.To, out var nb) && IsJunction(nb);
        if (a && b) { Add(into, p.From, q / 2); Add(into, p.To, q / 2); return 2; }
        if (a) { Add(into, p.From, q); return 1; }
        if (b) { Add(into, p.To, q); return 1; }
        return 0;
    }

    /// <summary>총량을 관의 무게(길이 · 점수) 비로 나눠 관마다 양 끝 절점에 — 결과 r 에 더한다.</summary>
    internal static void ByWeight(HydroNet net, IReadOnlyList<(HydroPipe P, double W)> pipes, double total, DemandSplitResult r)
    {
        int bad = pipes.Count(x => !double.IsFinite(x.W));
        if (bad > 0) { r.Warnings.Add($"길이(무게)가 숫자가 아닌 관 {bad}개 — 뺌"); pipes = pipes.Where(x => double.IsFinite(x.W)).ToList(); }
        double sw = pipes.Where(x => x.W > 0).Sum(x => x.W);
        if (pipes.Count == 0 || sw <= 0)
        {
            r.LostLps += total;
            r.Warnings.Add(pipes.Count == 0 ? $"나눌 관 없음 — {total:0.###} L/s 를 못 나눔" : $"관 길이(무게) 합이 0 — {total:0.###} L/s 를 못 나눔");
            return;
        }
        var nodes = NodeMap(net);
        int oneEnd = 0, noEnd = 0;
        foreach (var (p, w) in pipes)
        {
            if (!(w > 0)) continue;
            double q = total * w / sw;
            Add(r.PipeLps, p.Id, q);
            int got = ToEnds(nodes, p, q, r.NodeLps);
            if (got == 1) oneEnd++;
            else if (got == 0) { noEnd++; r.LostLps += q; }
        }
        if (oneEnd > 0) r.Warnings.Add($"한 끝이 공급 점(배수지 · 탱크)인 관 {oneEnd}개 — 그 몫은 다른 끝 절점에 모두");
        if (noEnd > 0) r.Warnings.Add($"양 끝이 다 공급 점이거나 절점이 없는 관 {noEnd}개 — 그 몫을 못 나눔");
    }

    /// <summary>다각형 면적(㎡) — 신발끈 공식(점 차례가 시계 · 반시계 어느 쪽이든 양수).</summary>
    internal static double Area(IReadOnlyList<P2> poly)
    {
        double s = 0;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % poly.Count];
            s += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(s) / 2;
    }

    /// <summary>점이 다각형 안에 드는가 — 반직선 교차 수(경계 위는 어느 쪽으로든 갈 수 있음).</summary>
    internal static bool Inside(P2 q, IReadOnlyList<P2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > q.Y) != (b.Y > q.Y) && q.X < (b.X - a.X) * (q.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}

/// <summary>수요 블록 — 다각형(m 좌표) · 원단위(L/s/ha) 또는 블록 총량(L/s). 총량을 주면 그것이 먼저.</summary>
public sealed class DemandBlock
{
    public string Name { get; set; } = "";
    public List<P2> Polygon { get; set; } = new();
    /// <summary>원단위(L/s/ha) — 면적 × 원단위 = 블록 총량.</summary>
    public double UnitLpsPerHa { get; set; }
    /// <summary>블록 총량(L/s) — 주면 원단위 대신.</summary>
    public double? TotalLps { get; set; }
}
