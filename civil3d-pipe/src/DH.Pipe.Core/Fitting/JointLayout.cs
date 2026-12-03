using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Profile;

namespace DH.Pipe.Core.Fitting;

/// <summary>굽은 점 하나의 판정 — 이음으로 받는가 · 이음 몇 곳 · 이음 한 곳의 각 · 앞뒤로 필요한 직선 · 까닭.</summary>
public sealed record JointVerdict(double Sta, bool Vertical, double Deg, int Dn, bool ByJoints, int Joints, double PerJoint, double NeedEach, string Why)
{
    /// <summary>이음 자리(측점) — 굽은 점을 가운데로 관 한 본 길이마다. 이음으로 받을 때만.</summary>
    public IEnumerable<double> JointStas(double unit)
    {
        if (!ByJoints || Joints <= 0) yield break;
        for (int k = 0; k < Joints; k++) yield return Sta + (k - (Joints - 1) / 2.0) * unit;
    }
}

/// <summary>
/// ★[JACK 1203 «관을 한 본 6 m 로 보고 가는 게 맞아» · «그렇게 해 놔야 뒤에 3D 모델링이나 횡단 구성기에서도 활용 가능»]
/// 굽은 점의 작은 꺾임을 «6 m 관을 놓았을 때의 이음들»이 받을 수 있는지 판정한다(예전의 «허용각의 2배» 약속을 갈음).
///  ① 이음 한 곳이 쓸 각 = 허용각 × <see cref="Use"/>(절반 — 시공 오차 · 침하 여유 · JACK 결정)
///  ② 필요한 이음 수 n = 꺾인 각 ÷ 쓸 각 을 올림 — 굽은 점의 이음과 앞뒤 관 한 본 간격의 이음들이 똑같이 나눠 받는다
///  ③ 굽은 점 앞뒤로 직선이 (n − 1) × 관 길이 ÷ 2 씩 있어야 한다. 그 안에 다른 굽은 점 · 곡관 · 분기 · 노선의 끝이 있으면 못 받는다
///     (같은 이음을 두 굽은 점이 같이 쓰면 그 이음이 허용각을 넘는다) — 이웃과는 단관 한 개(<see cref="MinShort"/>) 넘게 떨어져야 한다
///  ④ 가장 작은 규격 곡관(11¼°) 이상은 곡관을 쓴다(JACK 결정)
/// 이음에서 꺾을 수 없는 관(용접 강관 — 허용각 없음)은 예전처럼 가장 작은 곡관의 절반(5⅝°) 이하만 곡관 없이 둔다.
/// 이 배치(이음 자리 · 이음마다의 각)는 곡관 판정 · 3D · 횡단이 같이 쓴다.
/// </summary>
public static class JointLayout
{
    /// <summary>허용각 가운데 설계에서 쓰는 몫.</summary>
    public const double Use = 0.5;
    /// <summary>이 각 이상은 규격 곡관.</summary>
    public const double FittingFrom = 11.25;
    /// <summary>이웃 굽은 점 · 부속과의 사이에 남겨야 하는 가장 짧은 관(단관) 길이(m).</summary>
    public const double MinShort = 1.0;
    private const double Tiny = 0.05;      // 이보다 작은 각은 꺾임으로 안 본다

    /// <summary>노선의 모든 굽은 점(수평 = 평면 꺾임 · 수직 = 종단 PVI)을 판정한다 — 측점 차례.</summary>
    public static List<JointVerdict> Judge(RouteData route, PlanLine plan, ProfileLine? profile)
    {
        var raw = new List<(double Sta, bool Vertical, double Deg)>();
        foreach (var (s, deg) in plan.Deflections()) if (Math.Abs(deg) > Tiny) raw.Add((s, false, Math.Abs(deg)));
        if (profile != null && !profile.IsEmpty)
        {
            var p = profile.Pvi;
            for (int i = 1; i + 1 < p.Count; i++)
            {
                double d1 = p[i].S - p[i - 1].S, d2 = p[i + 1].S - p[i].S;
                if (d1 < 1e-6 || d2 < 1e-6) continue;
                double deg = Math.Abs(Math.Atan((p[i + 1].Z - p[i].Z) / d2) - Math.Atan((p[i].Z - p[i - 1].Z) / d1)) * 180 / Math.PI;
                if (deg > Tiny) raw.Add((p[i].S, true, deg));
            }
        }
        raw.Sort((a, b) => a.Sta != b.Sta ? a.Sta.CompareTo(b.Sta) : a.Vertical.CompareTo(b.Vertical));
        // 첫 판정: 각 · 허용각만으로(직선 길이는 아직 안 봄)
        var first = new List<(JointVerdict V, double Unit)>();
        foreach (var (sta, vertical, deg) in raw)
        {
            var pipe = route.PipeAt(sta);
            double unit = pipe.UnitLength > 0.5 ? pipe.UnitLength : 6.0;
            double lim = FittingCatalog.MaxDeflection(BendPlan.JointOf(route, pipe), pipe.Dn) ?? 0;
            JointVerdict v;
            if (lim <= 0) v = new(sta, vertical, deg, pipe.Dn, deg <= FittingFrom / 2 + 1e-9, 0, 0, 0, deg <= FittingFrom / 2 + 1e-9 ? "" : "이음에서 못 꺾는 관");
            else if (deg >= FittingFrom - 1e-9) v = new(sta, vertical, deg, pipe.Dn, false, 0, 0, 0, "");
            else
            {
                int n = Math.Max(1, (int)Math.Ceiling(deg / (lim * Use) - 1e-9));
                v = new(sta, vertical, deg, pipe.Dn, true, n, deg / n, (n - 1) * unit / 2, "");
            }
            first.Add((v, unit));
        }
        // 둘째 판정: 앞뒤 직선 — 다른 굽은 점 · 분기 · 노선의 끝과 자리가 겹치는가
        double end = plan.Length;
        var tees = route.Tees.Select(t => t.Sta).ToList();
        var res = new List<JointVerdict>();
        for (int i = 0; i < first.Count; i++)
        {
            var v = first[i].V;
            if (!v.ByJoints || v.Joints == 0) { res.Add(v); continue; }
            string why = "";
            void Block(double gap, double need, string what)
            {
                if (why.Length > 0 || gap >= need - 1e-6) return;
                why = $"이음 {v.Joints}곳 필요 · {what} {gap:0.0} m(필요 {need:0.0} m)";
            }
            // 노선의 끝: 이음이 노선 안에 있어야 한다
            Block(v.Sta, v.NeedEach, "시점까지");
            Block(end - v.Sta, v.NeedEach, "종점까지");
            foreach (double t in tees) Block(Math.Abs(t - v.Sta), v.NeedEach + MinShort, "분기까지");
            for (int j = 0; j < first.Count && why.Length == 0; j++)
            {
                if (j == i) continue;
                var o = first[j].V;
                double gap = Math.Abs(o.Sta - v.Sta);
                // 이웃도 이음으로 받는 굽은 점이면 그쪽의 자리까지 더한다(곡관이면 곡관 자리까지만)
                double need = v.NeedEach + (o.ByJoints ? o.NeedEach : 0) + MinShort;
                Block(gap, need, (o.Vertical ? "수직" : "수평") + " 굽은 점까지");
            }
            res.Add(why.Length == 0 ? v : v with { ByJoints = false, Why = why });
        }
        return res;
    }
}
