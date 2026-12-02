using DH.Pipe.Core.Fitting;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>노선 전체의 굽은 점 판정 · 나누기 적용 · 옮겨 맞추기(이웃 검사).</summary>
public class BendPlanTests
{
    static RouteData Route(string mat = "DCIP", int dn = 300)
    {
        var r = new RouteData();
        r.Runs.Add(new PipeRun { StaFrom = 0, StaTo = 1e9, Pipe = PipeCatalog.Make(mat, dn) });
        return r;
    }

    static P2 Turn(P2 from, double dirDeg, double len) => new(from.X + len * Math.Cos(dirDeg * Math.PI / 180), from.Y + len * Math.Sin(dirDeg * Math.PI / 180));

    /// <summary>방향 각을 차례로 주어 꺾인 선을 만든다.</summary>
    static List<P2> Line(double len, params double[] dirs)
    {
        var pts = new List<P2> { new(0, 0) };
        foreach (double d in dirs) pts.Add(Turn(pts[^1], d, len));
        return pts;
    }

    [Fact]
    public void 굽은_점마다_판정한다()
    {
        var route = Route();
        var pts = Line(30, 0, 45, 45 - 68.2, 45 - 68.2 + 3);
        var bends = BendPlan.Evaluate(route, new PlanLine(pts));
        Assert.Equal(3, bends.Count);
        Assert.Equal(BendStatus.Ok, bends[0].Verdict.Status);                 // 45°
        Assert.Equal(BendStatus.Unresolved, bends[1].Verdict.Status);         // 68.2° 우회전
        Assert.True(bends[1].Deg < 0);
        Assert.Equal(BendStatus.None, bends[2].Verdict.Status);               // 3° — 이음에서
        Assert.Equal(new[] { 1, 2, 3 }, bends.Select(b => b.Ip));
        Assert.Equal(new[] { 1, 2, 3 }, bends.Select(b => b.Vertex));
        // 강관이면 이음 = 용접
        Assert.Equal(JointKind.Weld, BendPlan.Evaluate(Route("SP", 600), new PlanLine(pts))[0].Joint);
        // 이음 형식 옵션
        route.Std.Joint = JointKind.Tyton;
        Assert.Equal(5.0, BendPlan.Evaluate(route, new PlanLine(pts))[0].Verdict.JointLimit);
    }

    [Fact]
    public void 나누면_그_자리가_정상_곡관_둘이_된다_앞뒤_직선은_그대로()
    {
        var route = Route();
        foreach (double turn in new[] { 90.0, -90.0, 68.2, -68.2 })
        {
            var pts = Line(30, 0, turn);
            var bp = BendPlan.Evaluate(route, new PlanLine(pts)).Single();
            Assert.Equal(BendStatus.Unresolved, bp.Verdict.Status);
            var split = bp.Verdict.Splits.First(s => s.Fits);
            var two = BendPlan.ApplySplit(pts, bp, split);
            Assert.Equal(4, two.Count);
            // 새 두 점은 옛 앞 · 뒤 직선 위에 있지 않아도 된다(이음이 나눠 가진 만큼 살짝 벗어난다) — 시점 · 종점은 그대로
            Assert.Equal(pts[0], two[0]);
            Assert.Equal(pts[2], two[3]);
            var after = BendPlan.Evaluate(route, new PlanLine(two));
            Assert.Equal(2, after.Count);
            Assert.All(after, b => Assert.Equal(BendStatus.Ok, b.Verdict.Status));
            Assert.Equal(split.First.Deg, after[0].Verdict.Chosen!.Product.Deg);
            Assert.Equal(split.Second.Deg, after[1].Verdict.Chosen!.Product.Deg);
            // 꺾인 점 사이 거리 = 엔진이 낸 Lgeom
            double d = Math.Sqrt(Math.Pow(two[2].X - two[1].X, 2) + Math.Pow(two[2].Y - two[1].Y, 2));
            Assert.Equal(split.Lgeom, d, 6);
        }
    }

    [Fact]
    public void 손으로_고른_곡관은_자리_열쇠로_적힌다()
    {
        var route = Route();
        var pts = Line(30, 0, 90);
        string key = BendPlan.KeyOf(pts[1]);
        route.BendChoices[key] = "90";
        var bp = BendPlan.Evaluate(route, new PlanLine(pts)).Single();
        Assert.Equal(BendStatus.Manual, bp.Verdict.Status);
        Assert.Equal("90", bp.Choice);
        route.BendChoices[key] = "fab";
        Assert.Equal(BendStatus.Fabricate, BendPlan.Evaluate(route, new PlanLine(pts)).Single().Verdict.Status);
        // 굽은 점을 옮기면 열쇠가 달라져 다시 프로그램이 고른다
        pts[1] = new P2(pts[1].X + 0.5, pts[1].Y);
        Assert.Equal("", BendPlan.Evaluate(route, new PlanLine(pts)).Single().Choice);
    }

    [Fact]
    public void 옮겨_맞추면_편각이_규격_각이_된다_시점_종점은_그대로()
    {
        var route = Route("SP", 600);                                         // 용접 강관 — 각이 맞아야 정상
        var pts = Line(40, 0, 47.2);
        Assert.Equal(BendStatus.Unresolved, BendPlan.Evaluate(route, new PlanLine(pts)).Single().Verdict.Status);
        var fit = BendFix.Move(route, pts, 1, 2.0, out string why);
        Assert.True(fit != null, why);
        Assert.Equal(pts[0], fit!.Pts[0]);
        Assert.Equal(pts[2], fit.Pts[2]);
        var after = BendPlan.Evaluate(route, new PlanLine(fit.Pts)).Single();
        Assert.Equal(BendStatus.Ok, after.Verdict.Status);
        Assert.Equal(45.0, Math.Abs(after.Deg), 6);
        Assert.InRange(fit.Shift, 0.1, 1.0);
        // 허용폭이 작으면 못 옮기고 까닭을 말한다
        Assert.Null(BendFix.Move(route, pts, 1, 0.05, out why));
        Assert.Contains("허용폭", why);
        // 시점 · 종점은 안 옮긴다
        Assert.Null(BendFix.Move(route, pts, 0, 2.0, out why));
    }

    [Fact]
    public void 옮겨서_멀쩡한_이웃이_나빠지면_버린다()
    {
        var route = Route("SP", 600);
        // 가운데 굽은 점은 47.2°(⚠) · 앞 이웃은 정확히 45°(정상) — 가운데를 옮기면 앞 이웃의 각이 틀어진다
        var pts = Line(40, 0, 45, 45 + 47.2);
        var before = BendPlan.Evaluate(route, new PlanLine(pts));
        Assert.Equal(BendStatus.Ok, before[0].Verdict.Status);
        Assert.Equal(BendStatus.Unresolved, before[1].Verdict.Status);
        var fit = BendFix.Move(route, pts, 2, 5.0, out string why);
        Assert.Null(fit);
        Assert.Contains("이웃", why);
        // 모두 옮기기도 그 점은 남긴다
        var all = BendFix.MoveAll(route, pts, 5.0);
        Assert.Equal((0, 1), (all.Moved, all.Left));
        // 주철관이면 이웃이 이음에서 받아 줘서 옮길 수 있다(D600 KP 2° · 가운데 52°)
        var di = Route("DCIP", 600);
        var pts2 = Line(40, 0, 45, 45 + 52);
        var fit2 = BendFix.Move(di, pts2, 2, 5.0, out why);
        Assert.True(fit2 != null, why);
        Assert.All(BendPlan.Evaluate(di, new PlanLine(fit2!.Pts)), b => Assert.True(b.Verdict.Confirmed, b.Verdict.Text));
    }

    [Fact]
    public void 각_맞춤은_검사_없이_가장_가까운_규격_각에_딱_맞춘다()
    {
        // 47.2° → 45° · 30° → 33¾°(22½ + 11¼) · 4° → 11¼° — 이웃 · 옮기는 거리는 따지지 않는다
        foreach (var (deg, want) in new[] { (47.2, 45.0), (30.0, 33.75), (4.0, 11.25), (80.0, 90.0) })
        {
            var pts = Line(40, 0, deg);
            var fit = BendFix.MoveExact(pts, 1, out string why);
            Assert.True(fit != null, why);
            Assert.Equal(pts[0], fit!.Pts[0]);
            Assert.Equal(pts[^1], fit.Pts[^1]);
            Assert.Equal(want, Math.Abs(new PlanLine(fit.Pts).Deflections().Single().Deg), 6);
        }
        Assert.Null(BendFix.MoveExact(Line(40, 0, 30), 0, out _));
    }
}
