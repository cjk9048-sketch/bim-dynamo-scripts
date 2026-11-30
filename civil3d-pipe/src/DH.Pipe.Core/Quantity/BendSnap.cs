using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Quantity;

/// <summary>
/// 곡관 규격 보정(JACK 1130 «곡관을 정말 KS D 규격에 맞게 그릴 때 보정해서 만들어 주는 기능»):
/// 굽은 점마다 꺾인 각을 가장 가까운 규격 각 하나(90° · 45° · 22½° · 11¼°)에 딱 맞게 노선을 고친다.
/// 시점과 첫 변의 방향은 그대로 두고, 굽은 점은 «새 방향 위에서 원래 자리에 가장 가까운 곳»에 놓는다(변 길이를 조절 — 끝으로 갈수록 밀리지 않게).
/// 이음 조정 각보다 작은 꺾임은 곡관이 아니므로 그대로 둔다.
/// </summary>
public static class BendSnap
{
    /// <summary>규격 각의 단위(도) — 11¼°.</summary>
    public const double UnitDeg = 11.25;

    public static List<P2> Snap(IReadOnlyList<P2> pts, double jointAdjustDeg = Summary.JointAdjustDeg) => Snap(pts, jointAdjustDeg, double.PositiveInfinity, out _);

    /// <param name="maxShift">굽은 점을 옮겨도 되는 폭(m) — 이보다 멀리 옮겨야 하는 점은 원래 자리에 둔다(그 앞 굽은 점은 규격 각이 안 된다).</param>
    /// <param name="kept">허용폭 때문에 원래 자리에 둔 점 수.</param>
    public static List<P2> Snap(IReadOnlyList<P2> pts, double jointAdjustDeg, double maxShift, out int kept)
    {
        kept = 0;
        var res = new List<P2>();
        if (pts.Count == 0) return res;
        res.Add(pts[0]);
        if (pts.Count == 1) return res;
        res.Add(pts[1]);
        double dir = Math.Atan2(pts[1].Y - pts[0].Y, pts[1].X - pts[0].X);         // 지금 변의 방향(보정된 값)
        for (int i = 2; i < pts.Count; i++)
        {
            // 원래 그림의 꺾인 각
            double a0 = Math.Atan2(pts[i - 1].Y - pts[i - 2].Y, pts[i - 1].X - pts[i - 2].X);
            double a1 = Math.Atan2(pts[i].Y - pts[i - 1].Y, pts[i].X - pts[i - 1].X);
            double turn = Math.IEEERemainder(a1 - a0, 2 * Math.PI) * 180 / Math.PI;
            double want = turn;
            if (Math.Abs(turn) >= jointAdjustDeg) want = Math.Sign(turn) * Summary.NearestBend(turn).Deg;
            dir += want * Math.PI / 180;
            double ux = Math.Cos(dir), uy = Math.Sin(dir);
            var from = res[^1];
            // 새 방향 위에서 원래 점에 가장 가까운 곳(변이 너무 짧아지면 원래 길이의 1/4 은 남긴다)
            double len0 = Math.Sqrt(Math.Pow(pts[i].X - pts[i - 1].X, 2) + Math.Pow(pts[i].Y - pts[i - 1].Y, 2));
            double len = (pts[i].X - from.X) * ux + (pts[i].Y - from.Y) * uy;
            len = Math.Max(len, 0.25 * len0);
            var q = new P2(from.X + ux * len, from.Y + uy * len);
            if (Math.Sqrt(Math.Pow(q.X - pts[i].X, 2) + Math.Pow(q.Y - pts[i].Y, 2)) > maxShift)
            {
                // 허용폭 밖 — 이 점은 제자리. 다음 굽은 점은 실제 변의 방향에서 다시 맞춘다
                q = pts[i];
                kept++;
                dir = Math.Atan2(q.Y - from.Y, q.X - from.X);
            }
            res.Add(q);
        }
        return res;
    }

    /// <summary>
    /// 굽은 점 나누기(JACK 1130 «단관을 넣어서라도») — 곡관 하나로 안 되는 굽은 점 i 를 규격 각 둘로 나눈다:
    /// 앞 변 위의 V1 에서 첫 곡관(a1)으로 꺾고 → 단관(길이 gap)을 지나 → 뒤 변 위의 V2 에서 나머지로 꺾는다.
    /// 앞 · 뒤 변의 자리는 그대로다(모서리를 깎는 꼴). 두 각의 합은 원래 꺾인 각과 같다 — a1 은 규격 각 그대로, 둘째는 «꺾인 각 − a1»(규격에 가장 가깝게 고른다).
    /// 못 나누면(변이 짧다 · 각이 너무 작다) null.
    /// </summary>
    public static List<P2>? Split(IReadOnlyList<P2> pts, int i, double gap, out double a1, out double a2)
    {
        a1 = a2 = 0;
        if (i < 1 || i + 1 >= pts.Count || gap <= 0) return null;
        double inX = pts[i].X - pts[i - 1].X, inY = pts[i].Y - pts[i - 1].Y, inL = Math.Sqrt(inX * inX + inY * inY);
        double outX = pts[i + 1].X - pts[i].X, outY = pts[i + 1].Y - pts[i].Y, outL = Math.Sqrt(outX * outX + outY * outY);
        if (inL < 1e-6 || outL < 1e-6) return null;
        double turn = Math.Atan2(inX * outY - inY * outX, inX * outX + inY * outY) * 180 / Math.PI;
        double d = Math.Abs(turn);
        // 규격 각 둘의 합이 꺾인 각에 가장 가까운 짝(큰 것을 앞에)
        double best = double.MaxValue;
        foreach (var x in Summary.StdBends)
            foreach (var y in Summary.StdBends)
            {
                if (y.Deg > x.Deg) continue;
                double err = Math.Abs(d - (x.Deg + y.Deg));
                if (err < best - 1e-9) { best = err; a1 = x.Deg; a2 = y.Deg; }
            }
        if (a1 >= d - 0.5) return null;                       // 첫 곡관이 꺾인 각보다 크면 나눌 수 없다
        a2 = d - a1;                                          // 둘째 굽은 점의 실제 꺾인 각(규격과의 차이는 이음 · 보정에서)
        double sinD = Math.Sin(d * Math.PI / 180);
        if (sinD < 1e-6) return null;
        double d1 = gap * Math.Sin(a2 * Math.PI / 180) / sinD, d2 = gap * Math.Sin(a1 * Math.PI / 180) / sinD;
        if (d1 > 0.9 * inL || d2 > 0.9 * outL) return null;   // 변이 짧아 단관이 안 들어간다
        var v1 = new P2(pts[i].X - inX / inL * d1, pts[i].Y - inY / inL * d1);
        var v2 = new P2(pts[i].X + outX / outL * d2, pts[i].Y + outY / outL * d2);
        var res = new List<P2>(pts.Count + 1);
        for (int k = 0; k < pts.Count; k++)
        {
            if (k == i) { res.Add(v1); res.Add(v2); }
            else res.Add(pts[k]);
        }
        return res;
    }

    /// <summary>보정으로 굽은 점이 가장 많이 옮겨진 거리(m) — 알림에 쓴다.</summary>
    public static double MaxShift(IReadOnlyList<P2> a, IReadOnlyList<P2> b)
    {
        double m = 0;
        for (int i = 0; i < a.Count && i < b.Count; i++) m = Math.Max(m, Math.Sqrt(Math.Pow(a[i].X - b[i].X, 2) + Math.Pow(a[i].Y - b[i].Y, 2)));
        return m;
    }
}
