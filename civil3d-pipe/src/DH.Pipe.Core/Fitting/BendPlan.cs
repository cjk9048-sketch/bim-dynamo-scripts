using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Core.Fitting;

/// <summary>노선의 굽은 점 하나 — 자리 · 편각 · 판정.</summary>
public sealed class BendPoint
{
    /// <summary>굽은 점 번호(IP.n — 1부터).</summary>
    public int Ip { get; init; }
    /// <summary>노선 꼭짓점 번호.</summary>
    public int Vertex { get; init; }
    public double Sta { get; init; }
    /// <summary>편각 Δ(도 · 왼쪽 +).</summary>
    public double Deg { get; init; }
    public P2 At { get; init; }
    /// <summary>앞 직선의 진행 방향(단위 벡터).</summary>
    public P2 Dir { get; init; }
    public PipeSpec Pipe { get; init; } = new();
    public JointKind Joint { get; init; }
    /// <summary>설계자가 손으로 정한 것("" = 프로그램이 고름 · "fab" = 제작 곡관 · 그 밖 = 곡관 각).</summary>
    public string Choice { get; init; } = "";
    public string Key { get; init; } = "";
    public BendVerdict Verdict { get; init; } = new();

    /// <summary>굽은 점을 원점 · 앞 진행 방향을 +x · 꺾이는 쪽을 +y 로 둔 자리 → 도면 좌표.</summary>
    public P2 World(P2 local)
    {
        double sgn = Deg >= 0 ? 1 : -1;
        double nx = -Dir.Y * sgn, ny = Dir.X * sgn;
        return new P2(At.X + local.X * Dir.X + local.Y * nx, At.Y + local.X * Dir.Y + local.Y * ny);
    }
}

/// <summary>
/// 노선 전체의 굽은 점을 판정한다(평면 단계) — 굽은 점마다 관종 · 관경 · 이음 형식 · 손으로 고른 곡관 · 쓸 수 있는 직선 길이를 모아 <see cref="BendJudge"/> 에 묻는다.
/// 쓸 수 있는 직선 길이 = 이웃 굽은 점과 나눠 쓰는 변은 절반 · 시점 · 종점으로 가는 변은 전부(이웃 곡관과 겹치지 않게 하는 간단한 규칙).
/// </summary>
public static class BendPlan
{
    /// <summary>굽은 점의 열쇠 — 자리(cm 까지). 손으로 고른 곡관을 이 열쇠로 적어 둔다(굽은 점을 옮기면 다시 프로그램이 고른다).</summary>
    public static string KeyOf(P2 p) => p.X.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static JointKind JointOf(RouteData route, PipeSpec pipe) => pipe.Material == "SP" ? JointKind.Weld : route.Std.Joint;

    public static List<BendPoint> Evaluate(RouteData route, PlanLine plan)
    {
        var res = new List<BendPoint>();
        var pts = plan.Pts;
        var cum = plan.Cum;
        int ip = 0;
        foreach (var (s, deg) in plan.Deflections())
        {
            int i = -1;
            for (int k = 1; k + 1 < pts.Count; k++) if (Math.Abs(cum[k] - s) < 1e-6) { i = k; break; }
            if (i < 0) continue;
            ip++;
            double lenPrev = cum[i] - cum[i - 1], lenNext = cum[i + 1] - cum[i];
            double availPrev = i - 1 == 0 ? lenPrev : lenPrev / 2, availNext = i + 1 == pts.Count - 1 ? lenNext : lenNext / 2;
            double dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y, dl = Math.Sqrt(dx * dx + dy * dy);
            var pipe = route.PipeAt(s);
            var joint = JointOf(route, pipe);
            string key = KeyOf(pts[i]);
            route.BendChoices.TryGetValue(key, out string? choice);
            choice ??= "";
            double? manual = null;
            if (choice.Length > 0 && choice != "fab" && double.TryParse(choice, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double md)) manual = md;
            var verdict = BendJudge.Evaluate(new BendCase
            {
                Deg = deg, Material = pipe.Material, Dn = pipe.Dn, Joint = joint, AvailPrev = availPrev, AvailNext = availNext,
                ManualDeg = manual, Fabricate = choice == "fab", Spool = route.Std.BendGap, Allow90InSplit = route.Std.Allow90InSplit,
            });
            res.Add(new BendPoint
            {
                Ip = ip, Vertex = i, Sta = s, Deg = deg, At = pts[i], Dir = dl > 1e-9 ? new P2(dx / dl, dy / dl) : new P2(1, 0),
                Pipe = pipe, Joint = joint, Choice = choice, Key = key, Verdict = verdict,
            });
        }
        return res;
    }

    /// <summary>굽은 점 하나를 그 나누기 후보로 나눈 꼭짓점 목록(굽은 점 자리에 두 곡관의 꺾인 점 둘).</summary>
    public static List<P2> ApplySplit(IReadOnlyList<P2> pts, BendPoint bp, SplitFit split)
    {
        var res = new List<P2>(pts.Count + 1);
        for (int k = 0; k < pts.Count; k++)
        {
            if (k == bp.Vertex) { res.Add(bp.World(split.V1)); res.Add(bp.World(split.V2)); }
            else res.Add(pts[k]);
        }
        return res;
    }
}
