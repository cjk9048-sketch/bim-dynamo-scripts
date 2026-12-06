using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>
/// ★[JACK 1206 «EPANET에서 노드를 움직이거나 하는게 안되» · «epanet에서 수정하면 캐드도 수정»] EPANET 에서 고친 모양을 관 자료의 꺾은선(도면 선이 아닌 관 —
/// SHP · EPANET 에서 그린 관)에 넣는 캐드 없는 셈. 도면 선(폴리선)은 EpaDockLink 가 같은 규칙으로 꼭짓점 · 볼록을 고친다.
/// </summary>
public static class ShapeEdit
{
    private static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>꺾은선 길이.</summary>
    public static double PathLen(IReadOnlyList<P2> pts)
    {
        double l = 0;
        for (int i = 0; i + 1 < pts.Count; i++) l += Dist(pts[i], pts[i + 1]);
        return l;
    }

    /// <summary>점 q 에 가장 가까운 꺾은선 위 자리 — 시작에서 거리 · 선에서 떨어진 거리 · 토막 번호 · 토막 안 비율.</summary>
    public static (double Sta, double Off, int Seg, double T) Locate(IReadOnlyList<P2> pts, P2 q)
    {
        double best = double.MaxValue, sta = 0, acc = 0, bt = 0;
        int seg = -1;
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            double vx = pts[k + 1].X - pts[k].X, vy = pts[k + 1].Y - pts[k].Y, l2 = vx * vx + vy * vy, l = Math.Sqrt(l2);
            double t = l2 < 1e-18 ? 0 : Math.Clamp(((q.X - pts[k].X) * vx + (q.Y - pts[k].Y) * vy) / l2, 0, 1);
            double d = Dist(new P2(pts[k].X + vx * t, pts[k].Y + vy * t), q);
            if (d < best) { best = d; sta = acc + l * t; seg = k; bt = t; }
            acc += l;
        }
        if (pts.Count == 1) return (0, Dist(pts[0], q), 0, 0);
        return (sta, best, seg, bt);
    }

    /// <summary>
    /// 옮긴 절점(from → to): from 에 있는 꼭짓점(tol 안)을 모두 to 로 · 꼭짓점이 없고 선 가운데(tol 안 · 양 끝 아님)면 그 자리에 꼭짓점을 넣어 to 로.
    /// 돌려줌 = 바뀜.
    /// </summary>
    public static bool MovePoint(List<P2> pts, P2 from, P2 to, double tol)
    {
        bool hit = false;
        for (int k = 0; k < pts.Count; k++)
            if (Dist(pts[k], from) <= tol) { pts[k] = to; hit = true; }
        if (hit || pts.Count < 2) return hit;
        var (_, off, seg, t) = Locate(pts, from);
        if (seg < 0 || off > tol || t <= 1e-9 || t >= 1 - 1e-9) return false;
        pts.Insert(seg + 1, to);
        return true;
    }

    /// <summary>꺾은선의 거리 sa ~ sb(sa ≤ sb) 사이 부분 — 양 끝 점 + 그 사이 꼭짓점.</summary>
    public static List<P2> Sub(IReadOnlyList<P2> pts, double sa, double sb)
    {
        var line = new RawPipe { Pts = pts.ToList() };
        double len = line.Length;
        if (len <= 1e-12) return new List<P2> { pts[0], pts[^1] };
        var r = new List<P2> { NetRepair.PointAt(line, Math.Clamp(sa / len, 0, 1)) };
        double acc = 0;
        for (int k = 0; k + 2 < pts.Count; k++)
        {
            acc += Dist(pts[k], pts[k + 1]);
            if (acc > sa + 1e-9 && acc < sb - 1e-9) r.Add(pts[k + 1]);
        }
        r.Add(NetRepair.PointAt(line, Math.Clamp(sb / len, 0, 1)));
        return r;
    }

    /// <summary>
    /// 꺾은선에서 a ~ b 구간(둘 다 선 위 tol 안)을 a + inner + b 로 갈음한다(EPANET 에서 그 관의 꺾인 점을 고침 — 한 선에 관이 여럿일 때 그 관의 구간만).
    /// inner = a → b 차례. a · b 가 거꾸로 놓였으면 inner 도 뒤집어 넣는다. mid(옛 관의 가운데 점)가 있으면 그 자리가 구간 안이어야(닫힌 선에서 반대쪽 구간을 갈지 않게).
    /// 못 찾으면(선 밖 · 같은 자리 · mid 가 구간 밖) null.
    /// </summary>
    public static List<P2>? ReplaceRange(IReadOnlyList<P2> pts, P2 a, P2 b, IReadOnlyList<P2> inner, double tol, P2? mid = null)
    {
        if (pts.Count < 2) return null;
        var la = Locate(pts, a);
        var lb = Locate(pts, b);
        if (la.Off > tol || lb.Off > tol || Math.Abs(la.Sta - lb.Sta) <= tol) return null;
        var mids = inner.ToList();
        if (la.Sta > lb.Sta) { (la, lb) = (lb, la); (a, b) = (b, a); mids.Reverse(); }
        if (mid is P2 m)
        {
            var lm = Locate(pts, m);
            if (lm.Sta < la.Sta - tol || lm.Sta > lb.Sta + tol) return null;
        }
        var res = new List<P2>();
        double acc = 0;
        for (int k = 0; k < pts.Count; k++)
        {
            if (k > 0) acc += Dist(pts[k - 1], pts[k]);
            if (acc < la.Sta - tol) res.Add(pts[k]);
        }
        res.Add(a);
        res.AddRange(mids);
        res.Add(b);
        acc = 0;
        for (int k = 0; k < pts.Count; k++)
        {
            if (k > 0) acc += Dist(pts[k - 1], pts[k]);
            if (acc > lb.Sta + tol) res.Add(pts[k]);
        }
        return res;
    }
}
