using DH.Pipe.Core.Fitting;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>종단의 곡관 라벨 — 가장 가까운 규격(하나 또는 둘) · 샘플 도면의 글 꼴.</summary>
public class BendLabelTests
{
    [Fact]
    public void 가장_가까운_규격을_고른다()
    {
        Assert.Null(BendLabel.Pick(3.0, 5.0));                                   // 이음에서 받음
        Assert.Equal(new[] { 11.25 }, BendLabel.Pick(9.0, 5.0));
        Assert.Equal(new[] { 22.5 }, BendLabel.Pick(18.5, 5.0));
        Assert.Equal(new[] { 22.5, 11.25 }, BendLabel.Pick(30.0, 5.0));
        Assert.Equal(new[] { 45.0 }, BendLabel.Pick(41.5, 5.0));
        Assert.Equal(new[] { 45.0, 11.25 }, BendLabel.Pick(54.7, 5.0));
        Assert.Equal(new[] { 45.0, 22.5 }, BendLabel.Pick(68.2, 5.0));
        Assert.Equal(new[] { 45.0, 45.0 }, BendLabel.Pick(90.0, 5.0));           // 90° 곡관은 안 쓴다
    }

    [Fact]
    public void 글은_샘플_도면의_꼴이다()
    {
        Assert.Equal("D=150x22+1/2°", BendLabel.Text(150, new[] { 22.5 }));
        Assert.Equal("D=150x11+1/4°", BendLabel.Text(150, new[] { 11.25 }));
        Assert.Equal("D=150x45°+11+1/4°", BendLabel.Text(150, new[] { 45.0, 11.25 }));
        Assert.Equal("D=150x45°X2EA", BendLabel.Text(150, new[] { 45.0, 45.0 }));
    }

    [Fact]
    public void 수평은_평면_꺾임_수직은_종단_꺾임()
    {
        var route = new RouteData();
        route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = 1e9, Pipe = PipeCatalog.Make("DCIP", 150) });
        double r = 22.0 * Math.PI / 180;
        var plan = new PlanLine(new[] { new P2(0, 0), new P2(100, 0), new P2(100 + 100 * Math.Cos(r), 100 * Math.Sin(r)) });
        // 종단: 50 m 에서 기울기 0 → −20 %(11.3°) · 150 m 에서 −20 % → −19 %(이음에서 받음)
        var prof = new ProfileLine(new[] { (0.0, 10.0), (50.0, 10.0), (150.0, -10.0), (200.0, -19.5) });
        var m = BendLabel.List(route, plan, prof);
        Assert.Equal(2, m.Count);
        Assert.True(m[0].Vertical);
        Assert.Equal(50.0, m[0].Sta, 6);
        Assert.Equal("수직곡관", m[0].Title);
        Assert.Equal("D=150x11+1/4°", m[0].Text);
        Assert.False(m[1].Vertical);
        Assert.Equal(100.0, m[1].Sta, 6);
        Assert.Equal("D=150x22+1/2°", m[1].Text);
        var c = BendLabel.Count(m);
        Assert.Contains((150, 22.5, false, 1), c);
        Assert.Contains((150, 11.25, true, 1), c);
        // 종단이 없으면 수평만
        Assert.Single(BendLabel.List(route, plan, null));
    }
}
