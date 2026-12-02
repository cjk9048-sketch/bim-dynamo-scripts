using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Profile;

namespace DH.Pipe.Core.Quantity;

/// <summary>추진 수직구 하나의 자리(평면 · 높이).</summary>
public sealed class CrossShaft
{
    public int Span { get; set; }
    public bool Launch { get; set; }
    public string Name => Launch ? "추진기지" : "도달기지";
    public double Sta { get; set; }
    public ShaftShape Shape { get; set; }
    public ShaftWall Wall { get; set; }
    /// <summary>사각: 폭(노선에 직각) × 길이(노선 방향) · 원형: 지름(W = L).</summary>
    public double W { get; set; }
    public double L { get; set; }
    public double GroundZ { get; set; }
    public double BottomZ { get; set; }
    public double Depth => Math.Max(0, GroundZ - BottomZ);
    public P2 Center { get; set; }
    /// <summary>노선 방향(단위).</summary>
    public P2 Dir { get; set; }
    public string SizeText => Shape == ShaftShape.Rect ? $"{W:0.0}×{L:0.0}" : $"Ø{W:0.0}";
    /// <summary>평면 테두리(사각 = 네 귀 · 원형 = 24각).</summary>
    public List<P2> Outline()
    {
        var res = new List<P2>();
        double nx = Dir.Y, ny = -Dir.X;
        if (Shape == ShaftShape.Rect)
        {
            foreach (var (a, b) in new[] { (-0.5, -0.5), (0.5, -0.5), (0.5, 0.5), (-0.5, 0.5) })
                res.Add(new P2(Center.X + Dir.X * a * L + nx * b * W, Center.Y + Dir.Y * a * L + ny * b * W));
        }
        else
            for (int k = 0; k < 24; k++) { double t = 2 * Math.PI * k / 24; res.Add(new P2(Center.X + Math.Cos(t) * W / 2, Center.Y + Math.Sin(t) * W / 2)); }
        return res;
    }
}

/// <summary>추진 구간 하나 — 케이싱이 지나는 측점 범위(수직구 안쪽 면 사이) · 케이싱 지름 · 케이싱 중심 높이.</summary>
public sealed class CrossJack
{
    public int Span { get; set; }
    public double StaFrom { get; set; }
    public double StaTo { get; set; }
    public double CasingOd { get; set; }
    public double CenterZ { get; set; }
    public int Dn { get; set; }
    public double Length => Math.Max(0, StaTo - StaFrom);
}

/// <summary>가물막이 한 단계(평면 꺾은선 · 점마다 땅 높이).</summary>
public sealed class CrossDam
{
    public int Span { get; set; }
    public int Stage { get; set; }
    public DamKind Kind { get; set; }
    public List<P2> Pts { get; set; } = new();
    public List<double> Z { get; set; } = new();
    public double Height { get; set; }
    public double Length { get { double l = 0; for (int i = 0; i + 1 < Pts.Count; i++) l += Math.Sqrt(Math.Pow(Pts[i + 1].X - Pts[i].X, 2) + Math.Pow(Pts[i + 1].Y - Pts[i].Y, 2)); return l; } }
    public string Name => (Kind == DamKind.Bag ? "가물막이(톤마대)" : "가물막이(시트파일)") + $" {Stage}단계";
}

/// <summary>하천 횡단 구간 하나 — 가장 낮은 땅(하상)의 측점 · 높이 · 그 자리의 관 위 높이.</summary>
public sealed class CrossRiver
{
    public int Span { get; set; }
    public double StaFrom { get; set; }
    public double StaTo { get; set; }
    public double BedSta { get; set; }
    public double BedZ { get; set; }
    public double CrownZ { get; set; }
    public double Cover => BedZ - CrownZ;
}

/// <summary>
/// ★[JACK 1202 «추진하고 하천 횡단이 구현이 안 되어 있다 · 모두 추천안대로»]
/// 횡단공의 형상 — 추진 수직구 · 케이싱 · 가물막이를 평면 · 높이 자리로 만든다.
/// 평면 표시 · 종단 · 3D 가 모두 이 한 곳을 쓴다(수량은 <see cref="Summary"/> — 수직구 크기 식은 <see cref="ShaftSize"/> 하나를 함께 쓴다).
///   · 수직구는 추진 구간의 양 끝 측점에 가운데를 맞춘다(종점 쪽이 발진이면 Reverse)
///   · 수직구 바닥 = 케이싱 아래 − 기초 여유(JackBase) · 케이싱은 구간 가운데의 관 높이에 맞춘 수평
///   · 가물막이 = 반폭씩 두 단계: 단계마다 노선과 나란한 둑 두 줄(관에서 ±DamOffset) + 가운데의 가로 둑 한 줄(ㄷ 꼴)
/// </summary>
public static class Crossings
{
    public sealed class Set
    {
        public List<CrossShaft> Shafts { get; } = new();
        public List<CrossJack> Jacks { get; } = new();
        public List<CrossDam> Dams { get; } = new();
        public List<CrossRiver> Rivers { get; } = new();
        public bool Any => Shafts.Count + Dams.Count + Rivers.Count > 0;
    }

    /// <summary>수직구의 크기(폭 · 길이) — 구간에 따로 적은 값이 있으면 그 값, 없으면 기준값.</summary>
    public static (double W, double L) ShaftSize(Standards std, MethodSpan m, bool launch)
    {
        if (m.Shaft == ShaftShape.Rect)
            return (launch ? m.LaunchW ?? std.LaunchW : m.ArriveW ?? std.ArriveW, launch ? m.LaunchL ?? std.LaunchL : m.ArriveL ?? std.ArriveL);
        double d = launch ? m.LaunchW ?? std.LaunchDia : m.ArriveW ?? std.ArriveDia;
        return (d, d);
    }

    public static Set Build(RouteContext c, Pl ground)
    {
        var set = new Set();
        var route = c.Route; var std = route.Std;
        if (c.Profile.IsEmpty) return set;
        double len = c.Plan.Length;
        for (int i = 0; i < route.Methods.Count; i++)
        {
            var m = route.Methods[i];
            double a = Math.Max(0, m.StaFrom), b = Math.Min(len, m.StaTo);
            if (b - a < 0.5) continue;
            if (m.Kind == MethodKind.Jacking)
            {
                var pipe = route.PipeAt(0.5 * (a + b));
                double cas = Math.Max(pipe.Od, m.CasingOd is > 0 ? m.CasingOd.Value : pipe.Od + std.CasingExtra);
                double inv = c.Profile.At(0.5 * (a + b));
                double cz = PipeGeom.OuterBottom(pipe, inv) + pipe.Od * 0.5;
                double bottom = cz - cas * 0.5 - std.JackBase;
                double l0 = 0, l1 = 0;
                foreach (bool atEnd in new[] { false, true })
                {
                    bool launch = atEnd == m.Reverse;
                    double sta = atEnd ? b : a;
                    var (w, l) = ShaftSize(std, m, launch);
                    var p = c.Plan.PointAt(sta);
                    var r = c.Plan.RightAt(atEnd ? Math.Max(0, sta - 0.05) : Math.Min(len, sta + 0.05), 1e-6);
                    set.Shafts.Add(new CrossShaft
                    {
                        Span = i, Launch = launch, Sta = sta, Shape = m.Shaft, Wall = m.Wall, W = w, L = l,
                        GroundZ = ground.At(sta), BottomZ = bottom, Center = p, Dir = new P2(-r.Y, r.X),
                    });
                    if (atEnd) l1 = l; else l0 = l;
                }
                set.Jacks.Add(new CrossJack { Span = i, StaFrom = a + l0 / 2, StaTo = b - l1 / 2, CasingOd = cas, CenterZ = cz, Dn = pipe.Dn });
            }
            else if (m.Kind == MethodKind.RiverOpen)
            {
                // 하상 = 구간에서 가장 낮은 땅
                double bedS = a, bedZ = double.MaxValue;
                for (double s = a; s <= b + 1e-9; s += Math.Max(0.5, (b - a) / 60)) { double z = ground.At(s); if (z < bedZ) { bedZ = z; bedS = s; } }
                var pipe = route.PipeAt(bedS);
                set.Rivers.Add(new CrossRiver { Span = i, StaFrom = a, StaTo = b, BedSta = bedS, BedZ = bedZ, CrownZ = PipeGeom.OuterTop(pipe, c.Profile.At(bedS)) });
                double mid = 0.5 * (a + b), off = std.DamOffset;
                for (int stage = 1; stage <= 2; stage++)
                {
                    double s0 = stage == 1 ? a : mid, s1 = stage == 1 ? mid : b;
                    double cross = stage == 1 ? s1 : s0;                    // 가로 둑은 하천 가운데 쪽
                    var dam = new CrossDam { Span = i, Stage = stage, Kind = m.Dam, Height = std.DamHeight };
                    // ㄷ 꼴: 왼쪽 둑(바깥 → 가운데) → 가로 둑 → 오른쪽 둑(가운데 → 바깥)
                    double outer = stage == 1 ? s0 : s1;
                    foreach (double s in Walk(c.Plan, outer, cross)) dam.Pts.Add(Off(c.Plan, s, -off));
                    foreach (double s in Walk(c.Plan, cross, outer)) dam.Pts.Add(Off(c.Plan, s, +off));
                    foreach (var q in dam.Pts) dam.Z.Add(c.Tin.TryElevation(q.X, q.Y, out double z) ? z : ground.At(cross));
                    set.Dams.Add(dam);
                }
            }
        }
        return set;
    }

    private static P2 Off(PlanLine plan, double s, double d)
    {
        var p = plan.PointAt(s); var r = plan.RightAt(s);
        return new P2(p.X + r.X * d, p.Y + r.Y * d);
    }

    /// <summary>a 에서 b 로 가며 찍을 측점들(양 끝 + 2 m 안쪽 간격 — 굽은 노선을 따라가게).</summary>
    private static IEnumerable<double> Walk(PlanLine plan, double a, double b)
    {
        int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(b - a) / 2.0));
        for (int k = 0; k <= n; k++) yield return a + (b - a) * k / n;
    }
}
