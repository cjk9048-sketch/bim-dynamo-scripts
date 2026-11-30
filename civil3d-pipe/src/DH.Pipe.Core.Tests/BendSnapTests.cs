using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Quantity;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>곡관 규격 보정(JACK 1130) — 보정한 노선의 꺾인 각은 모두 11¼° 의 배수 · 작은 꺾임(이음 조정)은 그대로.</summary>
public class BendSnapTests
{
    [Fact]
    public void 보정하면_꺾인_각이_규격_각이다()
    {
        var pts = new[] { new P2(0, 0), new P2(200, 0), new P2(262, 55), new P2(420, 61), new P2(600, 20), new P2(700, 22) };
        var s = BendSnap.Snap(pts);
        Assert.Equal(pts.Length, s.Count);
        Assert.Equal((0.0, 0.0), (s[0].X, s[0].Y));
        Assert.Equal((200.0, 0.0), (s[1].X, s[1].Y));
        var before = new PlanLine(pts).Deflections();
        var after = new PlanLine(s).Deflections();
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < after.Count; i++)
        {
            double deg = Math.Abs(after[i].Deg);
            if (Math.Abs(before[i].Deg) < Summary.JointAdjustDeg) { Assert.Equal(Math.Abs(before[i].Deg), deg, 6); continue; }   // 이음 조정은 그대로
            // 규격 각 하나(90 · 45 · 22½ · 11¼) — 한 굽은 점에 곡관 하나
            Assert.Contains(Summary.StdBends, x => Math.Abs(x.Deg - deg) < 1e-6);
            Assert.Equal(Summary.NearestBend(before[i].Deg).Deg, deg, 6);
        }
        // 굽은 점이 멀리 달아나지 않는다
        Assert.True(BendSnap.MaxShift(pts, s) < 80, $"가장 많이 옮겨진 거리 {BendSnap.MaxShift(pts, s):0.0} m");
    }

    [Fact]
    public void 허용폭_밖은_제자리에_둔다()
    {
        // 둘째 꺾임(50°)을 45° 로 맞추려면 끝 점이 멀리 옮겨져야 한다 — 허용폭 0.5 m 면 그 점은 그대로
        var pts = new[] { new P2(0, 0), new P2(100, 0), new P2(200, 119.18), new P2(400, 119.18) };
        var s = BendSnap.Snap(pts, Summary.JointAdjustDeg, 0.5, out int kept);
        Assert.True(kept >= 1);
        Assert.True(BendSnap.MaxShift(pts, s) <= 0.5 + 1e-9, $"{BendSnap.MaxShift(pts, s)}");
        BendSnap.Snap(pts, Summary.JointAdjustDeg, 100, out int kept2);
        Assert.Equal(0, kept2);
    }

    [Fact]
    public void 곡관_제원_주철관은_이음에서_흡수_강관은_제작()
    {
        var std = new DH.Pipe.Core.Model.Standards();          // 주철관 흡수 3° · 강관 허용 1° · 제작 허용
        var dcip = DH.Pipe.Core.Model.PipeCatalog.Make("DCIP", 300);
        var sp = DH.Pipe.Core.Model.PipeCatalog.Make("SP", 600);
        Assert.Equal(Summary.FitKind.Joint, Summary.Fit(1.5, dcip, std).Kind);
        var a = Summary.Fit(47.2, dcip, std);                  // 45° 와 2.2° 차이 — 이음에서 흡수
        Assert.Equal((Summary.FitKind.Standard, "45°"), (a.Kind, a.Fitting));
        Assert.Equal(2.2, a.Residual, 6);
        Assert.Equal("45° (I.A=47.2° · 이음 2.2°)", Summary.FitText(47.2, dcip, std));
        Assert.Equal(Summary.FitKind.Over, Summary.Fit(-50.0, dcip, std).Kind);      // 45° 와 5° 차이 — 한도 초과
        Assert.Contains("나누기", Summary.FitText(-50.0, dcip, std));
        // 한 굽은 점에 곡관 하나 — 68° 를 45° + 22½° 로 붙여 적지 않는다
        Assert.Equal(Summary.FitKind.Over, Summary.Fit(68.2, dcip, std).Kind);
        Assert.DoesNotContain("+", Summary.FitText(68.2, dcip, std));
        Assert.Equal("90°", Summary.FittingOf(68.2));
        Assert.Equal("45° (I.A=45.0°)", Summary.FitText(45.0, sp, std));
        Assert.Equal("제작 47.2°", Summary.FitText(47.2, sp, std));                   // 강관: 1° 넘으면 제작
        std.SpFabricate = false;
        Assert.Equal(Summary.FitKind.Over, Summary.Fit(47.2, sp, std).Kind);
    }

    [Fact]
    public void 굽은_점_나누기_곡관_단관_곡관()
    {
        // 68.2° 꺾임 하나 → 45° + 단관 1 m + 23.2°(22½° 에 0.7° 차이 — 이음에서 흡수)
        double rad = 68.2 * Math.PI / 180;
        var pts = new[] { new P2(0, 0), new P2(100, 0), new P2(100 + 80 * Math.Cos(rad), 80 * Math.Sin(rad)) };
        var two = BendSnap.Split(pts, 1, 1.0, out double a1, out double a2);
        Assert.NotNull(two);
        Assert.Equal(4, two!.Count);
        Assert.Equal(45.0, a1, 9);
        Assert.Equal(23.2, a2, 6);
        var def = new PlanLine(two).Deflections();
        Assert.Equal(2, def.Count);
        Assert.Equal(45.0, def[0].Deg, 6);
        Assert.Equal(23.2, def[1].Deg, 6);
        // 단관 길이 1 m · 앞 · 뒤 변은 제자리(새 두 점이 옛 변 위에 있다)
        Assert.Equal(1.0, Math.Sqrt(Math.Pow(two[2].X - two[1].X, 2) + Math.Pow(two[2].Y - two[1].Y, 2)), 9);
        Assert.Equal(0.0, two[1].Y, 9);
        Assert.Equal(0.0, (two[2].X - 100) * Math.Sin(rad) - two[2].Y * Math.Cos(rad), 9);
        // 둘 다 곡관 하나로 된다
        var std = new DH.Pipe.Core.Model.Standards();
        var dcip = DH.Pipe.Core.Model.PipeCatalog.Make("DCIP", 300);
        Assert.All(def, x => Assert.Equal(Summary.FitKind.Standard, Summary.Fit(x.Deg, dcip, std).Kind));
        // 변이 짧으면 못 나눈다
        Assert.Null(BendSnap.Split(new[] { new P2(0, 0), new P2(0.3, 0), new P2(0.3 + Math.Cos(rad), Math.Sin(rad)) }, 1, 1.0, out _, out _));
    }

    [Fact]
    public void 이미_규격_각이면_그대로다()
    {
        double c = Math.Cos(Math.PI / 4) * 100;
        var pts = new[] { new P2(0, 0), new P2(100, 0), new P2(100 + c, c), new P2(100 + c, c + 80) };
        var s = BendSnap.Snap(pts);
        Assert.True(BendSnap.MaxShift(pts, s) < 1e-9);
    }
}
