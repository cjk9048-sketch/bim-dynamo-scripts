using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>평면 단계(JACK 1130): 굽은 점을 고쳐 길이가 바뀌어도 측점으로 적어 둔 것은 땅 위의 같은 자리에 남는다.</summary>
public class PlanRemapTests
{
    static RouteData Route(double len)
    {
        var r = new RouteData();
        r.Runs.Add(new PipeRun { StaFrom = 0, StaTo = 150, Pipe = PipeCatalog.Make("DCIP", 300) });
        r.Runs.Add(new PipeRun { StaFrom = 150, StaTo = len, Pipe = PipeCatalog.Make("SP", 600) });
        r.Methods.Add(new MethodSpan { Kind = MethodKind.HPile, StaFrom = 250, StaTo = 290 });
        r.Obstacles.Add(new Obstacle { Sta = 280 });
        r.Tees.Add(new Tee { Sta = 50, Dn = 150, Side = 1 });
        return r;
    }

    [Fact]
    public void 굽은_점을_옮겨도_지장물과_분기는_제자리다()
    {
        var oldPlan = new PlanLine(new[] { new P2(0, 0), new P2(200, 0), new P2(200, 100) });
        var newPlan = new PlanLine(new[] { new P2(0, 0), new P2(180, 0), new P2(200, 40), new P2(200, 100) });
        var r = Route(oldPlan.Length);
        var obst = oldPlan.PointAt(280);                       // (200, 80)
        PlanRemap.Apply(r, oldPlan, newPlan);
        var q = newPlan.PointAt(r.Obstacles[0].Sta);
        Assert.True(Math.Abs(q.X - obst.X) < 1e-6 && Math.Abs(q.Y - obst.Y) < 1e-6, $"({q.X}, {q.Y})");
        Assert.Equal(50, r.Tees[0].Sta, 6);
        Assert.Equal(0, r.Runs[0].StaFrom, 9);
        Assert.Equal(150, r.Runs[0].StaTo, 6);
        Assert.Equal(newPlan.Length, r.Runs[^1].StaTo, 9);
        Assert.Equal(40, r.Methods[0].StaTo - r.Methods[0].StaFrom, 6);
    }

    [Fact]
    public void 끼울_자리와_가까운_점()
    {
        var pts = new[] { new P2(0, 0), new P2(100, 0), new P2(100, 100) };
        Assert.Equal(1, PlanRemap.InsertIndex(pts, new P2(40, 5)));
        Assert.Equal(2, PlanRemap.InsertIndex(pts, new P2(105, 50)));
        Assert.Equal(0, PlanRemap.InsertIndex(pts, new P2(-30, 0)));      // 시점 앞 = 맨 앞에 잇는다
        Assert.Equal(3, PlanRemap.InsertIndex(pts, new P2(100, 140)));    // 종점 뒤 = 맨 뒤에 잇는다
        Assert.Equal(1, PlanRemap.NearestVertex(pts, new P2(90, 8)));
    }
}
