using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Core.Draw;

/// <summary>노선을 따라 자른 한 장(3D 노선도의 뼈대) — 땅 · 터파기 · 관의 단면을 평면 자리와 함께 담는다.</summary>
public sealed class TrenchSlice
{
    public double Sta { get; set; }
    /// <summary>관 중심선의 평면 자리.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>진행 방향의 오른쪽(단위 벡터) — 단면의 가로(+)가 이 방향이다.</summary>
    public double Rx { get; set; }
    public double Ry { get; set; }
    /// <summary>땅(가로, 표고) — 왼쪽에서 오른쪽으로. 원지반이 없는 곳은 뺀다.</summary>
    public List<P2> Ground { get; set; } = new();
    /// <summary>터파기 선(가로, 표고) — 왼쪽 위에서 바닥을 지나 오른쪽 위까지. 단면을 못 만든 곳은 비어 있다.</summary>
    public List<P2> Trench { get; set; } = new();
    /// <summary>관(가로 · 중심 표고 · 반지름). 없으면 반지름 0.</summary>
    public double PipeX { get; set; }
    public double PipeZ { get; set; }
    public double PipeR { get; set; }
    /// <summary>호칭경(mm) · 토피(m · 관 위에서 땅까지) — 이름표에 적는다.</summary>
    public int Dn { get; set; }
    public double Cover { get; set; }
    /// <summary>포장 층 두께의 합(m · 벽 윗부분을 포장 단면으로 그린다) · 흙막이 근입 깊이(m · 바닥 아래).</summary>
    public double PaveT { get; set; }
    public double Embed { get; set; }
    public MethodKind Kind { get; set; }
    /// <summary>구간 목록의 번호(전체 구간 기본 = −1).</summary>
    public int Span { get; set; } = -1;
    /// <summary>흙막이(수직 벽)인가 — 벽을 판으로 덧그린다.</summary>
    public bool Shore { get; set; }
    /// <summary>
    /// ★[JACK 1202 «관의 이음은 애드인의 치수로 — 곡관 위치에 곡관 · 직관은 6 m 단위»] 이 측점에 놓이는 곡관(곡관 목록과 같은 것).
    /// 조각 수(0 = 곡관 없음) · 규격표의 곡률 반지름(m · 주철관) · 중심에서 끝까지의 길이(m).
    /// </summary>
    /// <summary>추진 케이싱의 반지름(m · 0 = 없음) — 관 바깥에 강관을 한 겹 더 그린다.</summary>
    public double CasingR { get; set; }
    public int BendPieces { get; set; }
    public double BendR { get; set; }
    public double BendLeg { get; set; }
}

/// <summary>
/// ★[JACK 1202 «노선도에 터파기 예상 구역을 · 에어로사이트처럼 3D로»] 3D 노선도의 자료를 만든다(그리기는 화면 쪽).
/// 측점마다(촘촘히 · 구간 경계는 앞뒤 따로) 단면 엔진을 돌려 터파기 선을 얻고, 땅은 원지반에서 넓게 읽는다.
/// </summary>
/// <summary>3D 노선도의 단면 묶음 + 횡단공(가물막이 — 단면이 아니라 따로 그리는 것).</summary>
public sealed class SliceList : List<TrenchSlice>
{
    public List<DH.Pipe.Core.Quantity.CrossDam> Dams { get; } = new();
}

public static class Trench3D
{
    /// <param name="step">장 사이 간격의 한도(m).</param>
    /// <param name="half">땅을 읽는 반폭(m) — 관 중심에서 좌우.</param>
    /// <param name="cols">땅을 읽는 칸 수(한쪽).</param>
    public static List<TrenchSlice> Build(RouteContext c, double step = 10, double half = 30, int cols = 10)
    {
        var res = new SliceList();
        var route = c.Route;
        double len = c.Plan.Length;
        if (len < 0.5) return res;

        // 장을 세울 측점: 간격 측점 + 굽은 점 + 촘촘한 채움 + 구간 경계(앞 · 뒤 두 장)
        // ★[JACK 1202 스샷 «구간이 바뀌는 곳이 어디는 사선으로 이어짐 — 각지게 가는 것이 맞다»]
        //   구간 경계의 측점은 반올림하지 않고 그대로 쓴다. 반올림하면(0.0005 m 안쪽으로도) 경계의 앞 · 뒤 두 장이 같은 구간으로 읽혀
        //   경계가 다음 장(10 m 앞)까지 비스듬히 벌어져 이어졌다.
        var stas = new SortedSet<double>();
        var cuts = new HashSet<double>();
        foreach (var m in route.Methods)
            foreach (double s in new[] { m.StaFrom, m.StaTo })
                if (s > 0.01 && s < len - 0.01) { stas.Add(s); cuts.Add(s); }
        // ★[JACK 1202 «추진 · 하천 횡단 — 3D 에도»] 횡단공: 추진 수직구는 그 자리의 단면을 «네모 구덩이»로 바꿔 넣는다
        //   (땅이 뚫리고 벽 · 마구리 벽이 흙막이 꼴로 저절로 생긴다). 수직구의 앞 · 뒤 끝은 구간 경계처럼 두 장씩 세워 각지게 끊는다.
        DH.Pipe.Core.Quantity.Crossings.Set? cross = null;
        try
        {
            var gp = new List<(double X, double Y)>();
            int gn = Math.Max(2, (int)Math.Ceiling(len / 2.0));
            for (int k = 0; k <= gn; k++) { double sg = len * k / gn; var pg = c.Plan.PointAt(sg); if (c.Tin.TryElevation(pg.X, pg.Y, out double zg)) gp.Add((sg, zg)); }
            if (gp.Count >= 2) cross = DH.Pipe.Core.Quantity.Crossings.Build(c, Pl.From(gp));
        }
        catch { }
        var pits = new List<(double A, double B, DH.Pipe.Core.Quantity.CrossShaft Shaft)>();
        if (cross != null)
        {
            foreach (var sh in cross.Shafts)
            {
                double pa = Math.Max(0, sh.Sta - sh.L / 2), pb = Math.Min(len, sh.Sta + sh.L / 2);
                if (pb - pa < 0.2) continue;
                pits.Add((pa, pb, sh));
                foreach (double s in new[] { pa, pb })
                    if (s > 0.01 && s < len - 0.01 && !cuts.Any(q => Math.Abs(q - s) < 0.01)) { stas.Add(s); cuts.Add(s); }
                stas.Add(Math.Round((pa + pb) / 2, 3));
            }
            res.Dams.AddRange(cross.Dams);
        }
        // 간격 측점 · 굽은 점 — 경계 바로 곁(1 cm 안)의 것은 뺀다(경계의 두 장과 겹친다)
        foreach (double s in RouteEngine.Stations(c, 0, len))
            if (!cuts.Any(q => Math.Abs(q - s) < 0.01)) stas.Add(Math.Round(s, 3));
        // 곡관 자리(수평 = 굽은 점 · 수직 = PVI) — 곡관 목록과 같은 규칙. 그 측점에 장을 꼭 세운다
        var bends = new List<DH.Pipe.Core.Fitting.BendMark>();
        try { bends = DH.Pipe.Core.Fitting.BendLabel.List(route, c.Plan, c.Profile); } catch { }
        foreach (var m in bends)
            if (m.Sta > 0.01 && m.Sta < len - 0.01 && !stas.Any(q => Math.Abs(q - m.Sta) < 0.01)) stas.Add(Math.Round(m.Sta, 3));
        var list = stas.ToList();
        for (int i = 0; i + 1 < list.Count; i++)
        {
            double a = list[i], b = list[i + 1];
            int n = (int)Math.Ceiling((b - a) / Math.Max(1, step));
            for (int k = 1; k < n; k++) stas.Add(a + (b - a) * k / n);
        }

        foreach (double s in stas)
        {
            if (cuts.Contains(s)) { res.Add(Pit(At(c, s, -1, half, cols), -1)); res.Add(Pit(At(c, s, +1, half, cols), +1)); }
            else res.Add(Pit(At(c, s, 0, half, cols), 0));
        }
        // 수직구 안의 단면은 네모 구덩이로(폭 = 수직구 폭 · 바닥 = 수직구 바닥 · 벽 = 수직구의 가시설)
        TrenchSlice Pit(TrenchSlice sl, int side)
        {
            double at = sl.Sta + side * 1e-4;
            foreach (var (pa, pb, sh) in pits)
            {
                if (at <= pa + 1e-6 || at >= pb - 1e-6 || sl.Ground.Count < 2) continue;
                double hw = sh.W / 2;
                sl.Trench = new List<P2> { new(-hw, ZAt(sl.Ground, -hw)), new(-hw, sh.BottomZ), new(hw, sh.BottomZ), new(hw, ZAt(sl.Ground, hw)) };
                sl.Shore = true;
                sl.Kind = sh.Wall == ShaftWall.Sheet && sh.Shape == ShaftShape.Rect ? MethodKind.SheetPile : MethodKind.HPile;
                sl.Span = sh.Span;
                sl.PaveT = 0;
                sl.Embed = c.Route.Std.ShaftHpEmbed;
                break;
            }
            return sl;
        }
        foreach (var m in bends)
        {
            var pipe = route.PipeAt(m.Sta);
            var prod = DH.Pipe.Core.Fitting.FittingCatalog.Bends(pipe.Material, m.Dn).FirstOrDefault(p => Math.Abs(p.Deg - m.Pieces.Max()) < 1e-6);
            foreach (var sl in res.Where(q => Math.Abs(q.Sta - m.Sta) < 0.01))
            {
                sl.BendPieces += m.Pieces.Length;
                if (prod != null) { sl.BendR = Math.Max(sl.BendR, prod.Radius); sl.BendLeg = Math.Max(sl.BendLeg, prod.LegA); }
            }
        }
        return res;
    }

    private static TrenchSlice At(RouteContext c, double sta, int side, double half, int cols)
    {
        var route = c.Route;
        var p = c.Plan.PointAt(sta);
        // ★[JACK 1202 스샷 «버팀대가 직각이 아니고 폭도 일정하지 않고 벌어져»]
        //   굽은 점의 단면은 앞뒤 직각 방향의 가운데(반각)로 선다. 그 방향으로 폭을 그대로 재면 벽이 굽은 점에서 좁아지므로(× cos 반각)
        //   방향 벡터를 1 / cos(반각) 만큼 늘린다(모서리 맞춤) → 굽은 점 앞뒤의 벽이 노선과 나란하고 폭이 일정하다.
        //   (측점을 0.001 로 반올림해 두었으므로 굽은 점 찾기의 허용 오차도 그만큼)
        var right = c.Plan.RightAt(sta, 1e-3);
        {
            var near = c.Plan.RightAt(sta > 0.05 ? sta - 0.05 : sta + 0.05, 1e-6);
            double cs = right.X * near.X + right.Y * near.Y;
            if (cs < 1 - 1e-9) { double k = 1 / Math.Max(cs, 0.35); right = new P2(right.X * k, right.Y * k); }
        }
        var m = route.MethodAt(sta, side);
        var sl = new TrenchSlice
        {
            Sta = sta, X = p.X, Y = p.Y, Rx = right.X, Ry = right.Y, Kind = m.Kind, Span = route.Methods.IndexOf(m),
            Shore = m.Kind is MethodKind.ShoreSk or MethodKind.ShoreTs or MethodKind.HPile or MethodKind.SheetPile,
        };
        // 땅: 원지반에서 넓게(없는 곳은 건너뜀)
        for (int k = -cols; k <= cols; k++)
        {
            double d = half * k / cols;
            if (c.Tin.TryElevation(p.X + right.X * d, p.Y + right.Y * d, out double z)) sl.Ground.Add(new P2(d, z));
        }
        // 터파기 · 관: 단면 엔진(종단이 없거나 원지반 밖이면 비어 있다)
        try
        {
            var r = RouteEngine.SectionAt(c, sta, side);
            if (r.Ok)
            {
                sl.PaveT = r.Layers.Count > 0 ? r.Layers.Sum(q => q.Thk) : r.A(Q.PavAsp) + r.A(Q.PavCon) + r.A(Q.PavBlk) > 1e-6 ? route.Std.Pavement(SurfaceKind.Asphalt).Bound : 0;
                sl.Embed = Math.Max(0, r.Embed);
                var t = r.Lines.FirstOrDefault(l => l.Key == "TRENCH");
                if (t != null && t.Pts.Count >= 3) sl.Trench = t.Pts.Select(q => new P2(q.X, q.Y)).ToList();
                var casing = r.Circles.FirstOrDefault(q => q.Key == "CASING");
                if (casing != null) sl.CasingR = casing.R;
                var pipe = r.Circles.FirstOrDefault(q => q.Key == "PIPE");
                if (pipe != null)
                {
                    sl.PipeX = pipe.X; sl.PipeZ = pipe.Z; sl.PipeR = pipe.R;
                    sl.Dn = route.PipeAt(sta + side * 1e-4).Dn;
                    var gl = r.Lines.FirstOrDefault(l => l.Key == "GROUND");
                    if (gl != null) sl.Cover = ZAt(gl.Pts, pipe.X) - (pipe.Z + pipe.R);
                }
                // 터파기 둘레의 땅은 단면이 읽은 것을 쓴다(터파기 위 끝과 딱 맞게)
                var g = r.Lines.FirstOrDefault(l => l.Key == "GROUND");
                if (g != null && g.Pts.Count >= 2)
                {
                    double x0 = g.Pts[0].X, x1 = g.Pts[^1].X;
                    sl.Ground = sl.Ground.Where(q => q.X < x0 - 0.05 || q.X > x1 + 0.05).Concat(g.Pts.Select(q => new P2(q.X, q.Y))).OrderBy(q => q.X).ToList();
                }
            }
        }
        catch { /* 그 장은 땅만 */ }
        return sl;
    }

    /// <summary>꺾은선 위의 표고(가로 x 에서) — 범위 밖은 끝 값.</summary>
    public static double ZAt(List<P2> line, double x)
    {
        if (line.Count == 0) return 0;
        if (x <= line[0].X) return line[0].Y;
        for (int i = 0; i + 1 < line.Count; i++)
            if (x <= line[i + 1].X)
            {
                double d = line[i + 1].X - line[i].X;
                return d < 1e-9 ? line[i].Y : line[i].Y + (line[i + 1].Y - line[i].Y) * (x - line[i].X) / d;
            }
        return line[^1].Y;
    }

    /// <summary>꺾은선을 길이 비율로 n 점에 다시 놓는다(장마다 점 수가 달라도 면으로 이을 수 있게).</summary>
    public static List<P2> Resample(List<P2> line, int n)
    {
        var res = new List<P2>(n);
        if (line.Count == 0) return res;
        var cum = new double[line.Count];
        for (int i = 1; i < line.Count; i++) cum[i] = cum[i - 1] + Math.Sqrt(Math.Pow(line[i].X - line[i - 1].X, 2) + Math.Pow(line[i].Y - line[i - 1].Y, 2));
        double total = cum[^1];
        int seg = 0;
        for (int k = 0; k < n; k++)
        {
            double s = total * k / Math.Max(1, n - 1);
            while (seg + 2 < line.Count && cum[seg + 1] < s) seg++;
            double d = cum[Math.Min(seg + 1, line.Count - 1)] - cum[seg];
            double t = d < 1e-9 ? 0 : Math.Clamp((s - cum[seg]) / d, 0, 1);
            var a = line[seg]; var b = line[Math.Min(seg + 1, line.Count - 1)];
            res.Add(new P2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
        }
        return res;
    }
}
