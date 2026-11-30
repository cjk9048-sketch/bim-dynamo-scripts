using DH.Pipe.Core.Fitting;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 곡관 판정 엔진(자문 회신 1130 반영) — 제품 자료 · 이음 허용각 · 실제 다리 길이로 접합부마다 판정.
/// 자료 값은 핸드북 표와 견준다(주철관 핸드북 2020 · 강관 핸드북 KS D 3578 부도).
/// </summary>
public class BendJudgeTests
{
    static BendCase Case(double deg, int dn = 300, string mat = "DCIP", JointKind j = JointKind.KpMechanical) => new() { Deg = deg, Dn = dn, Material = mat, Joint = j };

    [Fact]
    public void 자료_핸드북_표와_같다()
    {
        // 주철관 조인트부 굴곡허용각도(핸드북 인쇄 194~195쪽)
        Assert.Equal(5.0, FittingCatalog.MaxDeflection(JointKind.KpMechanical, 150));
        Assert.Equal(4.0, FittingCatalog.MaxDeflection(JointKind.KpMechanical, 300));
        Assert.Equal(3.0, FittingCatalog.MaxDeflection(JointKind.KpMechanical, 500));
        Assert.Equal(2.0, FittingCatalog.MaxDeflection(JointKind.KpMechanical, 700));
        Assert.Equal(1.5, FittingCatalog.MaxDeflection(JointKind.KpMechanical, 800));
        Assert.Equal(5.0, FittingCatalog.MaxDeflection(JointKind.Tyton, 300));
        Assert.Equal(4.0, FittingCatalog.MaxDeflection(JointKind.Tyton, 400));
        Assert.Equal(3.0, FittingCatalog.MaxDeflection(JointKind.Tyton, 600));
        Assert.Equal(2.5, FittingCatalog.MaxDeflection(JointKind.Tyton, 900));
        Assert.Equal(2.0, FittingCatalog.MaxDeflection(JointKind.Tyton, 1200));
        Assert.Equal(0.0, FittingCatalog.MaxDeflection(JointKind.Weld, 600));
        Assert.Null(FittingCatalog.MaxDeflection(JointKind.KpMechanical, 1500));           // 표에 없는 관경 = 자료 없음
        // 주철 소켓곡관(핸드북 치수표): D300 45° R 300 · t 175 / 22½° t 110 / 11¼° t 80 · 5⅝° 는 없다
        var di = FittingCatalog.Bends("DCIP", 300);
        Assert.Equal(new[] { 90.0, 45, 22.5, 11.25 }, di.Select(b => b.Deg));
        Assert.Equal((0.175, 0.300), (di[1].LegA, di[1].Radius));
        Assert.Equal(0.110, di[2].LegA);
        Assert.Equal(0.080, di[3].LegA);
        Assert.False(di[0].Auto);                                                           // 90° 는 손으로 고를 때만
        // 강관(KS D 3578 부도): 5⅝° 는 1000 이상만 · D600 45° L 750 · D300 22½° L 250
        Assert.DoesNotContain(FittingCatalog.Bends("SP", 600), b => b.Deg == 5.625);
        Assert.Contains(FittingCatalog.Bends("SP", 1000), b => b.Deg == 5.625);
        Assert.Equal(0.750, FittingCatalog.Bends("SP", 600).First(b => b.Deg == 45).LegA);
        Assert.Equal(0.250, FittingCatalog.Bends("SP", 300).First(b => b.Deg == 22.5).LegA);
        Assert.Empty(FittingCatalog.Bends("DCIP", 1500));
    }

    [Fact]
    public void 잔여_편각은_곡관_양쪽_이음_둘에_나뉜다()
    {
        // 주철관 D300 KP(허용 4°) · 편각 47.2° · 45° 곡관: 잔여 2.2° → 이음마다 1.1°
        var v = BendJudge.Evaluate(Case(47.2));
        Assert.Equal(BendStatus.Ok, v.Status);
        Assert.Equal(45.0, v.Chosen!.Product.Deg);
        Assert.Equal(2.2, v.Chosen.Residual, 6);
        Assert.Equal(1.1, v.Chosen.Joint[0], 6);
        Assert.Equal(1.1, v.Chosen.Joint[1], 6);
        // 접합부 자리: 다리 0.175 m 쯤(이음이 조금 틀어진 만큼만 다르다)
        Assert.InRange(v.Chosen.UsePrev, 0.17, 0.19);
        Assert.InRange(v.Chosen.UseNext, 0.17, 0.19);
        // 편각 52°: 잔여 7° → 이음마다 3.5° ≤ 4° 라 D300 KP 에서는 45° 하나로 된다 — 차이 7° 를 한 이음의 각으로 보면 틀린다
        Assert.Equal(BendStatus.Ok, BendJudge.Evaluate(Case(52)).Status);
        // 같은 52° 라도 D600 KP(허용 2°)는 안 된다
        var big = BendJudge.Evaluate(Case(52, 600));
        Assert.Equal(BendStatus.Unresolved, big.Status);
        Assert.False(big.Confirmed);
        Assert.Contains("허용 2°", big.Text);
        // 이음 형식에 따라 허용각이 다르다(타이튼 D600 = 3°)
        Assert.Equal(3.0, BendJudge.Evaluate(Case(52, 600, "DCIP", JointKind.Tyton)).JointLimit);
    }

    [Fact]
    public void 좌회전과_우회전은_같은_판정이다()
    {
        var l = BendJudge.Evaluate(Case(30));
        var r = BendJudge.Evaluate(Case(-30));
        Assert.Equal(l.Status, r.Status);
        Assert.Equal(l.Chosen!.Product.Deg, r.Chosen!.Product.Deg);
        Assert.Equal(l.Chosen.UsePrev, r.Chosen.UsePrev, 9);
    }

    [Fact]
    public void 작은_편각은_곡관_없이_이음에서()
    {
        Assert.Equal(BendStatus.None, BendJudge.Evaluate(Case(3.5)).Status);              // D300 KP 4° 안
        Assert.NotEqual(BendStatus.None, BendJudge.Evaluate(Case(3.5, 800)).Status);      // D800 KP 1.5° — 곡관을 찾아야 한다
        Assert.Equal(BendStatus.None, BendJudge.Evaluate(Case(0.01, 600, "SP", JointKind.Weld)).Status);
    }

    [Fact]
    public void 구십도는_저절로_안_고르고_사십오_단관_사십오를_내놓는다()
    {
        var v = BendJudge.Evaluate(Case(90));
        Assert.Equal(BendStatus.Unresolved, v.Status);
        var best = v.Splits[0];
        Assert.True(best.Fits, best.Why);
        Assert.Equal((45.0, 45.0), (best.First.Deg, best.Second.Deg));
        Assert.Equal(1.0, best.Spool, 9);                                                   // D300 기본 단관 1 m(임시값)
        Assert.All(best.Joint, j => Assert.Equal(0.0, j, 9));
        // 꺾인 점 사이 거리(Lgeom) = 다리 + 단관 + 다리 — 단관 길이와 같은 값이 아니다(자문 회신 P0)
        Assert.Equal(0.175 + 1.0 + 0.175, best.Lgeom, 6);
        // 손으로 90° 를 고르면 그 곡관으로 판정한다
        var m = BendJudge.Evaluate(new BendCase { Deg = 90, Dn = 300, ManualDeg = 90 });
        Assert.Equal(BendStatus.Manual, m.Status);
        Assert.True(m.Confirmed);
        Assert.Equal(0.370, m.Chosen!.UsePrev, 6);                                          // 90° D300 t = 370
    }

    [Fact]
    public void 육십팔도는_사십오_단관_이십이반으로_나눈다()
    {
        var v = BendJudge.Evaluate(Case(68.2));
        Assert.Equal(BendStatus.Unresolved, v.Status);
        var s = v.Splits[0];
        Assert.True(s.Fits, s.Why);
        Assert.Equal((45.0, 22.5), (s.First.Deg, s.Second.Deg));
        Assert.Equal(0.7, s.Residual, 6);
        Assert.All(s.Joint, j => Assert.Equal(0.175, j, 6));                               // 0.7° 를 이음 넷에
        Assert.True(s.UsePrev > 0 && s.UseNext > 0);
        // 사슬이 닫힌다: 둘째 곡관의 꺾인 점에서 뒤 다리 끝이 뒤 직선 위에 온다
        double a = 68.2 * Math.PI / 180;
        double ex = s.V2.X + s.Second.LegB * Math.Cos((68.2 - 0.175) * Math.PI / 180), ey = s.V2.Y + s.Second.LegB * Math.Sin((68.2 - 0.175) * Math.PI / 180);
        Assert.Equal(0.0, ex * Math.Sin(a) - ey * Math.Cos(a), 9);                          // 뒤 직선(원점을 지나 a 방향) 위
        Assert.Equal(s.UseNext, ex * Math.Cos(a) + ey * Math.Sin(a), 9);
        // 뒤집은 차례(22½ 먼저)도 후보에 있다 — 큰 각 먼저는 기본 제안일 뿐
        Assert.Contains(v.Splits, x => x.First.Deg == 22.5 && x.Second.Deg == 45 && x.Fits);
    }

    [Fact]
    public void 직선이_짧으면_못_놓는다_단관이_최소보다_짧으면_안_된다()
    {
        var c = new BendCase { Deg = 90, Dn = 300, AvailPrev = 0.5, AvailNext = 50 };
        var v = BendJudge.Evaluate(c);
        Assert.DoesNotContain(v.Splits, s => s.Fits);
        Assert.Contains("앞 직선 부족", v.Splits[0].Why);
        var shortSpool = BendJudge.Evaluate(new BendCase { Deg = 90, Dn = 300, Spool = 0.3 });
        Assert.Contains("최소", shortSpool.Splits[0].Why);
        // 단관을 늘리면 앞 · 뒤 직선을 더 쓴다(굽은 점 자리는 그대로 — 두 곡관 자리만 움직인다)
        var a = BendJudge.Evaluate(new BendCase { Deg = 90, Dn = 300, Spool = 1.0 }).Splits[0];
        var b = BendJudge.Evaluate(new BendCase { Deg = 90, Dn = 300, Spool = 2.0 }).Splits[0];
        Assert.True(b.UsePrev > a.UsePrev && b.UseNext > a.UseNext);
        Assert.Equal(a.UsePrev + 1.0 * Math.Sin(Math.PI / 4), b.UsePrev, 6);
    }

    [Fact]
    public void 용접_강관은_이음에서_흡수하지_않는다()
    {
        Assert.Equal(BendStatus.Ok, BendJudge.Evaluate(Case(45, 600, "SP", JointKind.Weld)).Status);
        var v = BendJudge.Evaluate(Case(47.2, 600, "SP", JointKind.Weld));
        Assert.Equal(BendStatus.Unresolved, v.Status);
        Assert.Contains("용접", v.Text);
        // 설계자가 제작 곡관으로 지정 — 제작 검토 · 확정 수량에는 안 넣는다
        var f = BendJudge.Evaluate(new BendCase { Deg = 47.2, Dn = 600, Material = "SP", Joint = JointKind.Weld, Fabricate = true });
        Assert.Equal(BendStatus.Fabricate, f.Status);
        Assert.False(f.Confirmed);
    }

    [Fact]
    public void 자료가_없으면_정상으로_치지_않는다_되돌아가는_꼴은_풀지_않는다()
    {
        Assert.Equal(BendStatus.NoData, BendJudge.Evaluate(Case(45, 1500)).Status);
        var u = BendJudge.Evaluate(Case(179.8));
        Assert.Equal(BendStatus.Unresolved, u.Status);
        Assert.DoesNotContain(u.Splits, s => s.Fits);
        // 손으로 고른 각이 그 제품군에 없으면 저절로 바꾸지 않고 알린다(자문 회신 T10)
        var m = BendJudge.Evaluate(new BendCase { Deg = 6, Dn = 600, ManualDeg = 5.625 });
        Assert.Equal(BendStatus.Unresolved, m.Status);
        Assert.Contains("없음", m.Text);
    }
}
