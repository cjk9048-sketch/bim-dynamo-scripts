using DH.Pipe.Core.Fitting;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>6 m 관의 이음 배치로 작은 꺾임을 판정한다(JACK 1203) — 이음 수 · 앞뒤 직선 · 이웃 굽은 점 · 11¼° 한도.</summary>
public class JointLayoutTests
{
    private static RouteData Route()
    {
        var r = new RouteData();
        r.Runs.Add(new PipeRun { StaFrom = 0, StaTo = 1e9, Pipe = PipeCatalog.Make("DCIP", 150) });
        return r;
    }

    private static double Lim(RouteData r) => FittingCatalog.MaxDeflection(BendPlan.JointOf(r, r.PipeAt(0)), 150) ?? 0;

    /// <summary>측점마다 정한 각만큼 왼쪽으로 꺾이는 평면 노선.</summary>
    private static PlanLine Plan(double total, params (double Sta, double Deg)[] bends)
    {
        var pts = new List<P2> { new(0, 0) };
        double dir = 0, at = 0, x = 0, y = 0;
        foreach (var (sta, deg) in bends)
        {
            x += (sta - at) * Math.Cos(dir); y += (sta - at) * Math.Sin(dir); at = sta;
            pts.Add(new P2(x, y));
            dir += deg * Math.PI / 180;
        }
        pts.Add(new P2(x + (total - at) * Math.Cos(dir), y + (total - at) * Math.Sin(dir)));
        return new PlanLine(pts);
    }

    [Fact]
    public void 직선이_넉넉하면_이음_여러_곳이_나눠_받는다()
    {
        var r = Route();
        double lim = Lim(r);
        Assert.True(lim > 0);
        double deg = lim * JointLayout.Use * 2.5;                         // 이음 3곳이 필요한 각
        if (deg >= JointLayout.FittingFrom) return;                        // 허용각이 아주 큰 관이면 이 시험은 뜻이 없다
        var v = JointLayout.Judge(r, Plan(200, (100, deg)), null).Single();
        Assert.True(v.ByJoints);
        Assert.Equal(3, v.Joints);
        Assert.Equal(6.0, v.NeedEach, 6);                                  // (3 − 1) × 6 ÷ 2
        Assert.True(v.PerJoint <= lim * JointLayout.Use + 1e-9);
        Assert.Equal(new[] { 94.0, 100.0, 106.0 }, v.JointStas(6.0).ToArray());
        Assert.Empty(BendLabel.List(r, Plan(200, (100, deg)), null));      // 곡관 없음
    }

    [Fact]
    public void 이웃_굽은_점이_가까우면_곡관이_되고_까닭이_남는다()
    {
        var r = Route();
        double deg = Lim(r) * JointLayout.Use * 2.5;
        if (deg >= JointLayout.FittingFrom) return;
        var plan = Plan(200, (100, deg), (104, 0.6));                      // 4 m 뒤에 작은 굽은 점
        var vs = JointLayout.Judge(r, plan, null);
        Assert.False(vs[0].ByJoints);
        Assert.Contains("굽은 점까지", vs[0].Why);
        var marks = BendLabel.List(r, plan, null);
        Assert.Contains(marks, m => Math.Abs(m.Sta - 100) < 1e-6 && m.Why.Length > 0);
        // 충분히 떨어뜨리면 둘 다 이음으로
        Assert.All(JointLayout.Judge(r, Plan(200, (100, deg), (120, 0.6)), null), v => Assert.True(v.ByJoints));
    }

    [Fact]
    public void 가장_작은_곡관_이상은_곡관_노선_끝이_가까워도_곡관()
    {
        var r = Route();
        var big = JointLayout.Judge(r, Plan(200, (100, 12.0)), null).Single();
        Assert.False(big.ByJoints); Assert.Equal("", big.Why);
        Assert.Single(BendLabel.List(r, Plan(200, (100, 12.0)), null));
        double deg = Lim(r) * JointLayout.Use * 2.5;
        if (deg >= JointLayout.FittingFrom) return;
        var nearStart = JointLayout.Judge(r, Plan(200, (2, deg)), null).Single();
        Assert.False(nearStart.ByJoints);
        Assert.Contains("시점까지", nearStart.Why);
    }

    // ★[JACK 1203 «왜 2.9° 는 빨간색»] 큰 꺾임이 곡관으로 돌아가면 그 둘레의 작은 꺾임은 이음으로 남아야 한다(서로 밀어내 둘 다 곡관이 되면 안 됨)
    [Fact]
    public void 자리가_겹치면_큰_쪽만_곡관이_되고_작은_쪽은_이음으로_남는다()
    {
        var r = Route();
        double use = Lim(r) * JointLayout.Use;
        double big = use * 6.5, small = use * 0.9;                          // 큰 것 = 이음 7곳(앞뒤 18 m) · 작은 것 = 이음 1곳
        if (big >= JointLayout.FittingFrom) return;
        var vs = JointLayout.Judge(r, Plan(300, (150, big), (160, small)), null);      // 10 m 떨어짐 — 큰 것의 자리 안
        Assert.False(vs[0].ByJoints);                                        // 큰 쪽이 곡관
        Assert.True(vs[1].ByJoints, vs[1].Why);                              // 작은 쪽은 이음(곡관과 1 m 넘게 떨어져 있다)
    }

    [Fact]
    public void 아주_작은_꺾임은_이음_한_곳_직선이_없어도_된다()
    {
        var r = Route();
        var v = JointLayout.Judge(r, Plan(200, (100, Lim(r) * JointLayout.Use * 0.8)), null).Single();
        Assert.True(v.ByJoints); Assert.Equal(1, v.Joints); Assert.Equal(0, v.NeedEach, 9);
    }
}
