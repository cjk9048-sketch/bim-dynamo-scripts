using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Core.Fitting;

/// <summary>굽은 점을 옮겨 맞춘 결과.</summary>
public sealed class MoveFit
{
    public List<P2> Pts { get; init; } = new();
    /// <summary>옮긴 거리(m).</summary>
    public double Shift { get; init; }
    /// <summary>옮긴 뒤 그 굽은 점의 곡관.</summary>
    public string Name { get; init; } = "";
    public P2 To { get; init; }
}

/// <summary>
/// 보정 — 미해결(⚠) 굽은 점을 조금 옮겨 편각이 규격 곡관 각과 똑같아지게 한다(JACK 1130 «보정 때는 느낌표만 · 시점 · 종점은 고정»).
///
/// 셈: 앞 점 A · 뒤 점 B 를 그대로 두고 굽은 점 P 만 옮긴다. «A-P-B 의 편각 = β»인 자리는 A · B 를 지나는 원호다(원주각).
/// 그 원호에서 지금 자리와 가장 가까운 점이 가장 적게 옮기는 답이다.
/// 옮기면 앞 · 뒤 이웃 굽은 점의 편각도 바뀐다 — <b>멀쩡하던 이웃이 나빠지면 그 답은 버린다</b>(자문 회신 1130 P0).
/// </summary>
public static class BendFix
{
    private static bool Fine(BendVerdict v) => v.Confirmed || v.Status == BendStatus.None;

    /// <summary>
    /// ★[JACK 1202 «각 맞춤은 허용각과 관계없이 부품 각에 딱 맞추는 기능 — 무조건 실행» · 기록 «못 옮김 — 이웃 IP 가 안 맞게 됨 · 허용폭 1 m»]
    /// 그 굽은 점을 가장 덜 옮겨서 규격 각(11¼ · 22½ · 33¾ · 45 · 56¼ · 67½ · 90)에 딱 맞춘다.
    /// 이웃이 어떻게 되는지 · 옮기는 거리는 따지지 않는다(결과 글에 옮긴 거리를 적는다 — 이웃은 곡관 목록의 표시로 본다).
    /// 앞 · 뒤 굽은 점은 그대로 두므로, 이 점에서 앞 · 뒤 점을 보는 각이 (180 − 규격 각)인 원 위의 가장 가까운 점으로 옮긴다.
    /// </summary>
    public static MoveFit? MoveExact(IReadOnlyList<P2> pts, int vertex, out string why)
    {
        why = "";
        if (vertex <= 0 || vertex >= pts.Count - 1) { why = "굽은 점 아님(시점 · 종점은 고정)"; return null; }
        P2 a = pts[vertex - 1], p = pts[vertex], b = pts[vertex + 1];
        double abx = b.X - a.X, aby = b.Y - a.Y, ab = Math.Sqrt(abx * abx + aby * aby);
        if (ab < 1e-6) { why = "앞 · 뒤 점이 같은 자리"; return null; }
        double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        double nx = -aby / ab, ny = abx / ab;
        if ((p.X - mx) * nx + (p.Y - my) * ny < 0) { nx = -nx; ny = -ny; }
        MoveFit? best = null;
        foreach (double deg in BendLabel.Targets)
        {
            if (deg >= 179) continue;
            double theta = (180 - deg) * Math.PI / 180;
            double r = ab / (2 * Math.Sin(theta));
            double cx = mx + nx * r * Math.Cos(theta), cy = my + ny * r * Math.Cos(theta);
            double dx = p.X - cx, dy = p.Y - cy, dl = Math.Sqrt(dx * dx + dy * dy);
            if (dl < 1e-9) continue;
            var q = new P2(cx + dx / dl * r, cy + dy / dl * r);
            if ((q.X - mx) * nx + (q.Y - my) * ny <= 1e-9) continue;
            double shift = Math.Sqrt(Math.Pow(q.X - p.X, 2) + Math.Pow(q.Y - p.Y, 2));
            if (best != null && shift >= best.Shift) continue;
            var moved = pts.ToList();
            moved[vertex] = q;
            best = new MoveFit { Pts = moved, Shift = shift, Name = BendLabel.Name(deg) + "°", To = q };
        }
        if (best == null) why = "맞는 자리 없음";
        return best;
    }

    /// <summary>그 꼭짓점을 옮겨 맞춘다 — 못 맞추면 null 과 까닭.</summary>
    public static MoveFit? Move(RouteData route, IReadOnlyList<P2> pts, int vertex, double maxShift, out string why)
    {
        why = "";
        if (vertex <= 0 || vertex >= pts.Count - 1) { why = "굽은 점 아님(시점 · 종점은 고정)"; return null; }
        var before = BendPlan.Evaluate(route, new PlanLine(pts.ToList()));
        var me = before.FirstOrDefault(b => b.Vertex == vertex);
        if (me == null) { why = "굽은 점 아님"; return null; }
        P2 a = pts[vertex - 1], p = pts[vertex], b = pts[vertex + 1];
        double abx = b.X - a.X, aby = b.Y - a.Y, ab = Math.Sqrt(abx * abx + aby * aby);
        if (ab < 1e-6) { why = "앞 · 뒤 점이 같은 자리"; return null; }
        double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        // P 쪽을 보는 법선
        double nx = -aby / ab, ny = abx / ab;
        if ((p.X - mx) * nx + (p.Y - my) * ny < 0) { nx = -nx; ny = -ny; }

        MoveFit? best = null;
        string firstWhy = "";
        string farWhy = "";
        double farShift = double.MaxValue;
        foreach (var prod in FittingCatalog.Bends(me.Pipe.Material, me.Pipe.Dn).Where(x => x.Auto))
        {
            double theta = (180 - prod.Deg) * Math.PI / 180;                // P 에서 A · B 를 보는 각
            double r = ab / (2 * Math.Sin(theta));
            double cx = mx + nx * r * Math.Cos(theta), cy = my + ny * r * Math.Cos(theta);
            double dx = p.X - cx, dy = p.Y - cy, dl = Math.Sqrt(dx * dx + dy * dy);
            if (dl < 1e-9) continue;
            var q = new P2(cx + dx / dl * r, cy + dy / dl * r);
            if ((q.X - mx) * nx + (q.Y - my) * ny <= 1e-9) continue;        // 반대쪽 호
            double shift = Math.Sqrt(Math.Pow(q.X - p.X, 2) + Math.Pow(q.Y - p.Y, 2));
            if (shift > maxShift + 1e-9) { if (shift < farShift) { farShift = shift; farWhy = $"{prod.Name} 로 맞추려면 {shift:0.00} m 옮겨야 함(허용폭 {maxShift:0.##} m)"; } continue; }
            if (best != null && shift >= best.Shift) continue;
            var moved = pts.ToList();
            moved[vertex] = q;
            var after = BendPlan.Evaluate(route, new PlanLine(moved));
            var now = after.FirstOrDefault(x => x.Vertex == vertex);
            if (now == null || !Fine(now.Verdict)) { if (firstWhy.Length == 0) firstWhy = $"{prod.Name}: {now?.Verdict.Text ?? "굽은 점이 없어짐"}"; continue; }
            // 이웃이 나빠지면 버린다
            string worse = "";
            foreach (int nb in new[] { vertex - 1, vertex + 1 })
            {
                var was = before.FirstOrDefault(x => x.Vertex == nb);
                var isNow = after.FirstOrDefault(x => x.Vertex == nb);
                bool wasFine = was == null || Fine(was.Verdict), isFine = isNow == null || Fine(isNow.Verdict);
                if (wasFine && !isFine) worse = $"{prod.Name} 로 옮기면 이웃 IP.{isNow!.Ip} 가 안 맞게 됨";
            }
            if (worse.Length > 0) { if (firstWhy.Length == 0) firstWhy = worse; continue; }
            best = new MoveFit { Pts = moved, Shift = shift, Name = now.Verdict.Text, To = q };
        }
        if (best == null) why = firstWhy.Length > 0 ? firstWhy : farWhy.Length > 0 ? farWhy : "옮겨서 맞는 자리 없음";
        return best;
    }

    /// <summary>미해결 굽은 점을 모두 옮겨 맞춘다(하나 옮길 때마다 다시 판정). 돌려주는 값 = 새 꼭짓점 · 옮긴 곳 수 · 못 옮긴 곳 수 · 가장 많이 옮긴 거리.</summary>
    public static (List<P2> Pts, int Moved, int Left, double MaxShift) MoveAll(RouteData route, IReadOnlyList<P2> pts, double maxShift)
    {
        var cur = pts.ToList();
        int moved = 0;
        double max = 0;
        var failed = new HashSet<int>();
        for (int guard = 0; guard < 500; guard++)
        {
            var bp = BendPlan.Evaluate(route, new PlanLine(cur)).FirstOrDefault(x => x.Verdict.Status == BendStatus.Unresolved && !failed.Contains(x.Vertex));
            if (bp == null) break;
            var fit = Move(route, cur, bp.Vertex, maxShift, out _);
            if (fit == null) { failed.Add(bp.Vertex); continue; }
            cur = fit.Pts; moved++; max = Math.Max(max, fit.Shift);
        }
        return (cur, moved, failed.Count, max);
    }
}
