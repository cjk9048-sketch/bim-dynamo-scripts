using DH.Pipe.Core.Model;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Core.Fitting;

/// <summary>종단에 적는 곡관 하나(수평 = 평면의 꺾임 · 수직 = 종단의 꺾임).</summary>
/// <param name="Sta">측점(m).</param>
/// <param name="Vertical">수직곡관인가.</param>
/// <param name="Deg">꺾인 각(도 · 크기).</param>
/// <param name="Pieces">고른 규격 곡관 각(한 개 또는 두 개).</param>
/// <param name="Title">«수평곡관» · «수직곡관».</param>
/// <param name="Text">«D=150x22+1/2°» 꼴.</param>
public sealed record BendMark(double Sta, bool Vertical, double Deg, double[] Pieces, string Title, string Text, int Dn);

/// <summary>
/// 종단의 곡관 라벨(JACK 1130 «2D 처럼 노선은 자유롭게 잡고 종단에서 알맞은 곡관 수량 · 라벨만»).
/// 2D 실무(샘플 종평면도)의 길: 꺾인 점마다 <b>가장 가까운 규격 곡관</b>을 적는다 — 노선을 규격 각에 맞춰 고치지 않는다.
/// 규격 하나로 멀면 두 개를 한 점에 적는다(샘플의 «45°+11+1/4°» · «45°X2EA»). 90° 곡관은 쓰지 않는다(샘플에 0개 · JACK «90° 는 거의 안 씀»).
/// 이음에서 받을 수 있는 작은 꺾임(이음 형식 · 관경별 최대 굴곡 허용각 안)은 곡관을 안 적는다. 용접 강관은 가장 작은 규격의 절반 미만이면 안 적는다.
/// </summary>
public static class BendLabel
{
    private static readonly double[][] Combos =
    {
        new[] { 11.25 }, new[] { 22.5 }, new[] { 45.0 }, new[] { 22.5, 11.25 }, new[] { 45.0, 11.25 }, new[] { 45.0, 22.5 }, new[] { 45.0, 45.0 },
    };

    /// <summary>샘플 도면의 각 표기 — 11¼ = «11+1/4» · 22½ = «22+1/2».</summary>
    public static string Name(double deg) => deg switch { 45 => "45", 22.5 => "22+1/2", 11.25 => "11+1/4", 5.625 => "5+5/8", 90 => "90", _ => deg.ToString("0.##") };

    /// <summary>이 각보다 작은 꺾임은 곡관을 안 적는다.</summary>
    public static double NoneBelow(RouteData route, PipeSpec pipe)
    {
        var joint = BendPlan.JointOf(route, pipe);
        double lim = FittingCatalog.MaxDeflection(joint, pipe.Dn) ?? 0;
        return lim > 0 ? lim * (route.Std.SmallBendByJoints ? 2 : 1) : 5.625;
    }

    /// <summary>꺾인 각에 가장 가까운 규격 곡관(하나 또는 둘). 곡관이 필요 없으면 null.</summary>
    public static double[]? Pick(double absDeg, double noneBelow)
    {
        if (absDeg <= noneBelow + 1e-9) return null;
        double[] best = Combos[0];
        double bestDiff = double.MaxValue;
        foreach (var c in Combos)
        {
            double diff = Math.Abs(absDeg - c.Sum());
            if (diff < bestDiff - 1e-9) { best = c; bestDiff = diff; }      // 같으면 먼저 온(조각이 적은) 쪽
        }
        return best;
    }

    /// <summary>규격 곡관 조합의 각(11¼ · 22½ · 33¾ · 45 · … ) — 자동 조정이 맞출 목표.</summary>
    public static IEnumerable<double> Targets => Combos.Select(c => c.Sum()).Distinct().OrderBy(x => x);

    /// <summary>
    /// 그 곡관이 «정상»인가 — 꺾인 각과 규격 곡관 각의 차(남는 각)를 곡관 양쪽 이음 둘이 반씩 받는다 → 남는 각 ÷ 2 가 이음의 최대 굴곡 허용각 안이어야 한다.
    /// 용접 강관은 제작 곡관을 쓰면(설정) 정상, 아니면 남는 각 0.5° 안.
    /// </summary>
    public static (bool Ok, double Residual, double Limit) Check(RouteData route, BendMark m)
    {
        var pipe = route.PipeAt(m.Sta);
        double r = Math.Abs(m.Deg - m.Pieces.Sum());
        double? lim = FittingCatalog.MaxDeflection(BendPlan.JointOf(route, pipe), pipe.Dn);
        if (lim is double l && l > 0) return (r / 2 <= l + 1e-6, r, l);
        return (route.Std.SpFabricate || r <= 0.5, r, 0);
    }

    public static string Text(int dn, double[] pieces)
        => pieces.Length == 2 && pieces[0] == pieces[1] ? $"D={dn}x{Name(pieces[0])}°X2EA" : $"D={dn}x" + string.Join("°+", pieces.Select(Name)) + "°";

    /// <summary>노선의 수평곡관(평면 꺾임) · 수직곡관(종단 PVI 꺾임)을 측점 차례로.</summary>
    public static List<BendMark> List(RouteData route, PlanLine plan, ProfileLine? profile)
    {
        var res = new List<BendMark>();
        foreach (var (s, deg) in plan.Deflections())
        {
            var pipe = route.PipeAt(s);
            var pcs = Pick(Math.Abs(deg), NoneBelow(route, pipe));
            if (pcs != null) res.Add(new BendMark(s, false, Math.Abs(deg), pcs, "수평곡관", Text(pipe.Dn, pcs), pipe.Dn));
        }
        if (profile != null && !profile.IsEmpty)
        {
            var p = profile.Pvi;
            for (int i = 1; i + 1 < p.Count; i++)
            {
                double d1 = p[i].S - p[i - 1].S, d2 = p[i + 1].S - p[i].S;
                if (d1 < 1e-6 || d2 < 1e-6) continue;
                double deg = Math.Abs(Math.Atan((p[i + 1].Z - p[i].Z) / d2) - Math.Atan((p[i].Z - p[i - 1].Z) / d1)) * 180 / Math.PI;
                var pipe = route.PipeAt(p[i].S);
                var pcs = Pick(deg, NoneBelow(route, pipe));
                if (pcs != null) res.Add(new BendMark(p[i].S, true, deg, pcs, "수직곡관", Text(pipe.Dn, pcs), pipe.Dn));
            }
        }
        return res.OrderBy(m => m.Sta).ThenBy(m => m.Vertical ? 1 : 0).ToList();
    }

    /// <summary>곡관 수량 — 규격 각(관경별)마다 개수.</summary>
    public static List<(int Dn, double Deg, bool Vertical, int Count)> Count(IEnumerable<BendMark> marks)
        => marks.SelectMany(m => m.Pieces.Select(p => (m.Dn, Deg: p, m.Vertical)))
            .GroupBy(x => x).Select(g => (g.Key.Dn, g.Key.Deg, g.Key.Vertical, g.Count()))
            .OrderBy(x => x.Dn).ThenBy(x => x.Vertical ? 1 : 0).ThenByDescending(x => x.Deg).ToList();
}
