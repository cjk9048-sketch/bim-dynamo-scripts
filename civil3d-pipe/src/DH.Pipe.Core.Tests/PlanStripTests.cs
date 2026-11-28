using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Quantity;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 직선화 평면(«평면 및 종단면도»의 위 띠): 한 장의 측점 구간을 매치라인으로 끊어, 조각마다 시작 → 끝을 가로로 돌리고
/// 폭을 아래 종단의 그 측점 구간에 맞춘다 — 평면의 측점이 종단의 측점 바로 위에 와야 한다.
/// </summary>
public class PlanStripTests
{
    private const double Band = 200;      // 평면 띠 높이(mm)

    /// <summary>조각들이 구간을 빈틈없이 · 차례대로 덮는지.</summary>
    private static void AssertCovers(List<StripPiece> ps, double s0, double s1)
    {
        Assert.NotEmpty(ps);
        Assert.Equal(s0, ps[0].StaFrom, 6);
        Assert.Equal(s1, ps[^1].StaTo, 6);
        for (int i = 0; i + 1 < ps.Count; i++) Assert.Equal(ps[i].StaTo, ps[i + 1].StaFrom, 9);
        Assert.All(ps, p => Assert.True(p.LengthM > 1e-6));
    }

    /// <summary>폭을 맞춘 뒤 조각 안 측점의 평면 자리(현 방향 × 배율)와 종단 자리(측점 차)의 가장 큰 어긋남(m) — 다시 재서 조각이 말한 값과 견준다.</summary>
    private static double MeasureErr(PlanLine plan, StripPiece p)
    {
        double ux = (p.Bx - p.Ax) / p.ChordM, uy = (p.By - p.Ay) / p.ChordM, worst = 0;
        for (int i = 0; i <= 400; i++)
        {
            double s = p.StaFrom + p.LengthM * i / 400.0;
            var q = plan.PointAt(s);
            double u = (q.X - p.Ax) * ux + (q.Y - p.Ay) * uy;
            worst = Math.Max(worst, Math.Abs(u * p.Stretch - (s - p.StaFrom)));
        }
        return worst;
    }

    /// <summary>원호를 잘게 나눈 노선: 앞 직선 → 호(반지름 r · 왼쪽으로 deg 도) → 뒤 직선.</summary>
    private static PlanLine Arc(double lead, double r, double deg, double tail, double stepDeg = 2.5)
    {
        var pts = new List<P2>(); var kinds = new List<int>();
        if (lead > 0) { pts.Add(new P2(-lead, 0)); kinds.Add(0); }
        int n = Math.Max(2, (int)Math.Round(deg / stepDeg));
        for (int i = 0; i <= n; i++)
        {
            double t = deg * Math.PI / 180 * i / n;
            pts.Add(new P2(r * Math.Sin(t), r * (1 - Math.Cos(t))));
            kinds.Add(i == 0 || i == n ? 2 : 1);
        }
        if (tail > 0)
        {
            double t = deg * Math.PI / 180;
            pts.Add(new P2(pts[^1].X + tail * Math.Cos(t), pts[^1].Y + tail * Math.Sin(t)));
            kinds.Add(0);
        }
        return new PlanLine(pts, kinds);
    }

    [Fact]
    public void 곧은_노선은_한_조각이고_돌린_각이_노선_방향이다()
    {
        var east = new PlanLine(new[] { new P2(0, 0), new P2(2000, 0) });
        var p = Assert.Single(PlanStrip.Cut(east, 760, 1520, 1000, Band));
        Assert.Equal(760, p.StaFrom, 9);
        Assert.Equal(1520, p.StaTo, 9);
        Assert.Equal(0.0, p.RotRad, 9);
        Assert.Equal(1.0, p.Stretch, 9);
        Assert.Equal(0.0, p.ErrM, 9);
        Assert.Equal(1140, p.Cx, 6);
        Assert.Equal(0, p.Cy, 6);

        // 북쪽으로 가는 노선: 시계 방향으로 90° 돌려야(−π/2) 왼쪽 → 오른쪽
        var north = new PlanLine(new[] { new P2(0, 0), new P2(0, 1000) });
        var q = Assert.Single(PlanStrip.Cut(north, 0, 760, 1000, Band));
        Assert.Equal(-Math.PI / 2, q.RotRad, 9);
        Assert.Equal(0, q.Cx, 6);
        Assert.Equal(380, q.Cy, 6);
    }

    [Fact]
    public void 직각으로_꺾인_노선은_꺾인_점에서_끊는다()
    {
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(380, 0), new P2(380, 380) });
        var ps = PlanStrip.Cut(plan, 0, 760, 1000, Band);
        AssertCovers(ps, 0, 760);
        Assert.Equal(2, ps.Count);
        Assert.Equal(380, ps[0].StaTo, 9);                  // 매치라인 = 꺾인 점
        Assert.Equal(0.0, ps[0].RotRad, 9);
        Assert.Equal(-Math.PI / 2, ps[1].RotRad, 9);
        Assert.All(ps, p => { Assert.Equal(1.0, p.Stretch, 9); Assert.Equal(0.0, p.ErrM, 9); });
    }

    [Fact]
    public void 조금_꺾인_노선은_끊지_않고_폭만_맞춘다()
    {
        // 가운데서 3° 꺾임 — 현 길이 = 2 × 380 × cos 1.5° = 759.74 m → 평면을 0.034 % 키우면 종단과 폭이 같다
        double d = 3 * Math.PI / 180;
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(380, 0), new P2(380 + 380 * Math.Cos(d), 380 * Math.Sin(d)) });
        var p = Assert.Single(PlanStrip.Cut(plan, 0, 760, 1000, Band));
        Assert.Equal(760 * Math.Cos(d / 2), p.ChordM, 6);
        Assert.Equal(1 / Math.Cos(d / 2), p.Stretch, 9);
        Assert.Equal(0.0, p.ErrM, 6);                        // 양쪽이 같아 꺾인 점이 정확히 가운데
        Assert.Equal(-d / 2, p.RotRad, 9);
        Assert.Equal(-380 * Math.Sin(d / 2), p.OffMinM, 6); // 꺾인 점이 현에서 떨어진 거리(왼쪽으로 꺾이면 꺾인 점은 현의 오른쪽 = −)
        Assert.Equal(0.0, p.OffMaxM, 9);
        Assert.Equal(0.0, MeasureErr(plan, p), 6);
    }

    [Fact]
    public void 한쪽으로_치우친_꺾임은_어긋남이_커서_끊는다()
    {
        // 100 m 에서 20° 꺾임 · 한 조각이면 꺾인 점이 평면에서 97.69 m · 종단에서 100 m → 2.3 mm(1:1000) 어긋남(한도 0.5 mm) → 끊는다
        double d = 20 * Math.PI / 180;
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(100, 0), new P2(100 + 300 * Math.Cos(d), 300 * Math.Sin(d)) });
        double chord = Math.Sqrt(100 * 100 + 300 * 300 + 2 * 100 * 300 * Math.Cos(d));
        double one = Math.Abs((100 * 100 + 100 * 300 * Math.Cos(d)) / chord * (400 / chord) - 100);
        Assert.Equal(2.31, one, 2);
        var ps = PlanStrip.Cut(plan, 0, 400, 1000, Band);
        AssertCovers(ps, 0, 400);
        Assert.Equal(2, ps.Count);
        Assert.Equal(100, ps[0].StaTo, 9);
        Assert.Equal(-d, ps[1].RotRad, 9);
        // 어긋나도 되는 한도를 3 mm 로 풀면 안 끊는다
        var loose = Assert.Single(PlanStrip.Cut(plan, 0, 400, 1000, Band, new StripRule { AlignTolMm = 3 }));
        Assert.Equal(one, loose.ErrM, 6);
        Assert.Equal(one, MeasureErr(plan, loose), 2);
        // 축척이 작으면(1:5000) 같은 어긋남이 종이에서 0.46 mm → 안 끊는다 · 1:2500 이면 0.92 mm → 끊는다
        Assert.Single(PlanStrip.Cut(plan, 0, 400, 5000, Band));
        Assert.Equal(2, PlanStrip.Cut(plan, 0, 400, 2500, Band).Count);
    }

    [Fact]
    public void 긴_곡선은_어긋남이_한도_안이_되게_여러_조각으로()
    {
        // 반지름 300 · 교각 114.6°(호 600 m) — 한 조각이면 현 505 m(19 % 늘려야 함) → 여러 조각
        var plan = Arc(0, 300, 600.0 / 300 * 180 / Math.PI, 0);
        Assert.Equal(600, plan.Length, 0);
        var ps = PlanStrip.Cut(plan, 0, plan.Length, 1000, Band);
        AssertCovers(ps, 0, plan.Length);
        Assert.InRange(ps.Count, 4, 5);
        foreach (var p in ps)
        {
            Assert.True(p.ErrM <= 0.5 + 0.011, $"어긋남 {p.ErrM:0.000} m");
            Assert.True(p.Stretch - 1 <= 0.03 + 1e-9);
            Assert.True(p.LengthM >= 25);
            Assert.True(MeasureErr(plan, p) <= p.ErrM + 0.02);            // 조각이 말한 어긋남 = 다시 잰 어긋남
            Assert.True(p.OffMaxM <= 1e-9 && p.OffMinM >= -30);            // 왼쪽으로 굽은 호는 현의 오른쪽(−)에만 있다
        }
        // 돌린 각이 조각마다 달라진다(왼쪽으로 굽으니 점점 더 시계 방향으로 돌린다)
        for (int i = 0; i + 1 < ps.Count; i++) Assert.True(ps[i + 1].RotRad < ps[i].RotRad);
    }

    [Fact]
    public void 급한_굽이는_잘게_썰지_않는다()
    {
        // 직선 200 → 반지름 15 로 90° → 직선 200 : 굽이(호 23.6 m = 23.6 mm)를 40° 마다 끊으면 조각 폭이 10 mm — 그렇게 하지 않는다
        var plan = Arc(200, 15, 90, 200, 5);
        var ps = PlanStrip.Cut(plan, 0, plan.Length, 1000, Band);
        AssertCovers(ps, 0, plan.Length);
        Assert.Equal(2, ps.Count);
        Assert.All(ps, p => Assert.True(p.LengthM >= 25 - 1e-6, $"조각 폭 {p.LengthM:0.0} mm"));
        // 굽이 반쪽씩을 조각 끝에 달았으니 한도(0.5 mm)는 못 지킨다 — 남는 어긋남은 1.3 mm 안
        Assert.All(ps, p => Assert.InRange(p.ErrM, 0.5, 1.3));
        // 매치라인은 굽이 안(200 ~ 223.6)의 가운데쯤
        Assert.InRange(ps[0].StaTo, 208, 216);
    }

    [Fact]
    public void 짧은_어긋남은_한_조각에_둔다()
    {
        // 300 m 가다 옆으로 3 m 비켜서(직각 두 번) 다시 300 m — 3 mm 폭 조각을 만들지 않는다
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(300, 0), new P2(300, 3), new P2(600, 3) });
        var p = Assert.Single(PlanStrip.Cut(plan, 0, plan.Length, 1000, Band));
        Assert.InRange(p.ErrM, 1.4, 1.6);                   // 비켜선 3 m 가 양쪽으로 반씩
        Assert.Equal(p.ErrM, MeasureErr(plan, p), 2);
    }

    [Fact]
    public void 되돌아오는_노선과_크게_꺾이는_점이_많은_노선()
    {
        // 동 300 → 북 10 → 서 300(되돌아옴): 가운데 10 mm 짜리 조각을 만들지 않는다 — 두 조각(한도는 못 지킨다 · 남는 어긋남을 알린다)
        var uturn = new PlanLine(new[] { new P2(0, 0), new P2(300, 0), new P2(300, 10), new P2(0, 10) });
        var ps = PlanStrip.Cut(uturn, 0, uturn.Length, 1000, Band);
        AssertCovers(ps, 0, uturn.Length);
        Assert.Equal(2, ps.Count);
        Assert.All(ps, p => Assert.True(p.LengthM >= 25));
        Assert.Contains(ps, p => p.ErrM > 5);                // 그리는 쪽이 «굽이에서 측점 어긋남»으로 알린다
        // 서쪽으로 가는 조각도 왼쪽 → 오른쪽으로 돌린다(±180°)
        Assert.Contains(ps, p => Math.Abs(Math.Abs(p.RotRad) - Math.PI) < 0.1);
        // 톱니처럼 10 m 마다 ±12° 꺾이는 노선(크게 꺾이는 점 2000 개) — 후보를 한도(160)로 솎아 금방 끝난다
        var pts = new List<P2> { new(0, 0) };
        double ang = 0;
        for (int i = 0; i < 2000; i++)
        {
            ang = (i % 2 == 0 ? 6 : -6) * Math.PI / 180;
            pts.Add(new P2(pts[^1].X + 10 * Math.Cos(ang), pts[^1].Y + 10 * Math.Sin(ang)));
        }
        var saw = new PlanLine(pts);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var qs = PlanStrip.Cut(saw, 0, saw.Length, 20000, Band);
        sw.Stop();
        AssertCovers(qs, 0, saw.Length);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void 구간의_일부만_끊고_꼭짓점이_아주_많아도_된다()
    {
        // 꼭짓점 2400 개(0.05° 씩) — 후보를 솎아도 구간을 빈틈없이 덮고 어긋남 한도를 지킨다
        var plan = Arc(100, 500, 120, 100, 0.05);
        double s0 = 150, s1 = 150 + 760;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ps = PlanStrip.Cut(plan, s0, s1, 1000, Band);
        sw.Stop();
        AssertCovers(ps, s0, s1);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");
        Assert.All(ps, p => Assert.True(p.ErrM <= 0.5 + 0.011 && p.Stretch - 1 <= 0.03 + 1e-9));
        Assert.All(ps, p => Assert.True(MeasureErr(plan, p) <= p.ErrM + 0.02));
        // 빈 구간
        Assert.Empty(PlanStrip.Cut(plan, 300, 300, 1000, Band));
    }
}
