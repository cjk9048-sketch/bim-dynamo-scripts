using DH.Pipe.Core.Model;

namespace DH.Pipe.Core.Quantity;

/// <summary>
/// 노선의 굽은 점을 고치면(옮김 · 더함 · 뺌) 길이가 바뀌어 측점이 밀린다 —
/// 측점으로 적어 둔 것(관 구간 · 공법 구간 · 지장물 · 부속 · 분기 · 땅속 값)을 «땅 위의 같은 자리»로 다시 옮긴다:
/// 옛 노선의 그 측점 자리(좌표)를 새 노선에 내려 새 측점으로.
/// </summary>
public static class PlanRemap
{
    public static void Apply(RouteData route, PlanLine oldPlan, PlanLine newPlan)
    {
        double oldLen = oldPlan.Length, newLen = newPlan.Length;
        double F(double s) => Math.Clamp(newPlan.Project(oldPlan.PointAt(Math.Clamp(s, 0, oldLen))).S, 0, newLen);

        // 관 구간 — 빈틈없이 처음부터 끝까지
        var runs = new List<PipeRun>();
        double at = 0;
        for (int i = 0; i < route.Runs.Count; i++)
        {
            double end = i == route.Runs.Count - 1 ? newLen : Math.Max(at, F(route.Runs[i].StaTo));
            if (end - at > 0.01) runs.Add(new PipeRun { StaFrom = at, StaTo = end, Pipe = route.Runs[i].Pipe });
            at = Math.Max(at, end);
        }
        if (runs.Count == 0 && route.Runs.Count > 0) runs.Add(new PipeRun { StaFrom = 0, StaTo = newLen, Pipe = route.Runs[0].Pipe });
        if (runs.Count > 0) { runs[0].StaFrom = 0; runs[^1].StaTo = newLen; }
        route.Runs = runs;

        var methods = new List<MethodSpan>();
        foreach (var m in route.Methods)
        {
            double a = F(m.StaFrom), b = F(m.StaTo);
            if (b < a) (a, b) = (b, a);
            if (b - a < 0.01) continue;
            m.StaFrom = a; m.StaTo = b;
            methods.Add(m);
        }
        route.Methods = methods.OrderBy(m => m.StaFrom).ToList();

        foreach (var o in route.Obstacles) o.Sta = F(o.Sta);
        route.Obstacles = route.Obstacles.OrderBy(o => o.Sta).ToList();
        foreach (var a in route.Appts) a.Sta = F(a.Sta);
        route.Appts = route.Appts.OrderBy(a => a.Sta).ToList();
        foreach (var t in route.Tees) t.Sta = F(t.Sta);
        route.Tees = route.Tees.OrderBy(t => t.Sta).ToList();
        foreach (var p in route.Strata) p.Sta = F(p.Sta);
        route.Strata = route.Strata.OrderBy(p => p.Sta).ToList();
        route.ExtraStations = route.ExtraStations.Select(F).Distinct().OrderBy(s => s).ToList();
    }

    /// <summary>점에 가장 가까운 꼭짓점 번호.</summary>
    public static int NearestVertex(IReadOnlyList<Geom.P2> pts, Geom.P2 q)
    {
        int best = -1; double bd = double.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            double dx = pts[i].X - q.X, dy = pts[i].Y - q.Y, d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    /// <summary>새 점을 끼울 자리 — 그 점에 가장 가까운 변의 뒤 꼭짓점 번호(1 … 끝). 노선 끝 밖이면 맨 앞(0) · 맨 뒤(개수)에 잇는다.</summary>
    public static int InsertIndex(IReadOnlyList<Geom.P2> pts, Geom.P2 q)
    {
        int best = 1; double bd = double.MaxValue, bt = 0.5;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double ax = pts[i].X, ay = pts[i].Y, bx = pts[i + 1].X - ax, by = pts[i + 1].Y - ay;
            double l2 = bx * bx + by * by;
            double t = l2 < 1e-12 ? 0 : ((q.X - ax) * bx + (q.Y - ay) * by) / l2;
            double tc = Math.Clamp(t, 0, 1);
            double dx = q.X - (ax + bx * tc), dy = q.Y - (ay + by * tc), d = dx * dx + dy * dy;
            if (d < bd - 1e-12) { bd = d; best = i + 1; bt = t; }
        }
        if (best == 1 && bt < 0) return 0;
        if (best == pts.Count - 1 && bt > 1) return pts.Count;
        return best;
    }
}
