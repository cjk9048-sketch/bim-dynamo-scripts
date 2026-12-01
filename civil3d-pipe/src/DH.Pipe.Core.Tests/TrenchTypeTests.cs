using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>터파기 유형(포장 층 · 가시설 · 관보호공 · 전체 구간 기본) — 손계산과 견준다.</summary>
public class TrenchTypeTests
{
    private static readonly TrenchSketch.Cond Cond = new() { Od = 0.3, Cover = 1.2 };

    private static TrenchType Asp() => new()
    {
        Name = "ASP", Clearance = 0.2, SlopeSoil = 0.3, SlopeWr = 0.3, SlopeRock = 0.1, Bedding = 0.1, ZoneTop = 0.2, PaveCutExtra = 0.15, Surface = SurfaceKind.Asphalt,
        Layers = { new PaveLayer { Name = "표층", Thk = 0.05, Vertical = true }, new PaveLayer { Name = "기층", Thk = 0.10, Vertical = true }, new PaveLayer { Name = "보조기층", Thk = 0.20 } },
    };

    [Fact]
    public void 포장층_층마다_넓이_손계산()
    {
        var r = SectionBuilder.Build(TrenchSketch.Input(Asp(), new Standards(), Cond));
        Assert.True(r.Ok);
        // 깊이 1.6 · 바닥폭 0.7 · 묶인 층 0.15 밑까지 경사 1:0.3 → 윗폭 = 0.7 + 2 × 0.3 × 1.45 = 1.57
        Assert.Equal(1.57, r.L(Q.TopWidth), 3);
        // 수직으로 끊는 층(표층 · 기층)의 폭 = 윗폭 + 절단 여유 2 × 0.15 = 1.87
        Assert.Equal(1.87 * 0.05, r.A(Q.Lay("표층")), 4);
        Assert.Equal(1.87 * 0.10, r.A(Q.Lay("기층")), 4);
        Assert.Equal(1.87 * 0.15, r.A(Q.PavAsp), 4);
        // 보조기층은 경사를 따라: 위 폭 1.57 · 아래 폭 1.57 − 2 × 0.3 × 0.2 = 1.45
        Assert.Equal((1.57 + 1.45) / 2 * 0.20, r.A(Q.Lay("보조기층")), 4);
        Assert.Equal(r.A(Q.Subbase), r.A(Q.Lay("보조기층")), 6);
        Assert.Equal(3, r.Layers.Count);
        Assert.True(r.Layers[1].Vertical);
        Assert.False(r.Layers[2].Vertical);
    }

    [Fact]
    public void 가시설_유형은_수직_바닥폭은_관_옆_여유()
    {
        var t = new TrenchType { Name = "가시설", Clearance = 0.5, Bedding = 0.1, ZoneTop = 0.2, Shore = MethodKind.SheetPile, Embed = 2.5, Surface = SurfaceKind.Unpaved };
        var s = TrenchSketch.Input(t, new Standards(), Cond);
        Assert.Equal(MethodKind.SheetPile, s.Method.Kind);
        var r = SectionBuilder.Build(s);
        Assert.True(r.Ok);
        Assert.Equal(1.3, r.L(Q.BotWidth), 6);
        Assert.Equal(1.3, r.L(Q.TopWidth), 6);
        Assert.Equal(1.6, r.L(Q.WallL), 6);
        Assert.Equal(2.5, r.Embed, 6);
        Assert.Equal(1.3 * 1.6, r.ExcTotal, 4);
        Assert.Contains(r.Lines, l => l.Key == "STRUT");
    }

    [Theory]
    [InlineData(ProtectKind.Full, 0.7 * 0.7 - 0.0706858)]      // 상자 (0.3 + 0.4) × (0.3 + 0.4) − 관
    [InlineData(ProtectKind.Half, 0.7 * 0.35 - 0.0353429)]     // 관 아래 0.2 + 관 반 0.15 − 관 반
    [InlineData(ProtectKind.Slab, 0.7 * 0.2)]                  // 관 위 보호판
    public void 관보호공_넓이_손계산(ProtectKind kind, double want)
    {
        var t = new TrenchType { Name = "보호", Clearance = 0.5, SlopeSoil = 0.5, Bedding = 0.3, ZoneTop = 0.5, Surface = SurfaceKind.Unpaved, Protect = kind, ProtectT = 0.2 };
        var r = SectionBuilder.Build(TrenchSketch.Input(t, new Standards(), Cond));
        Assert.True(r.Ok);
        Assert.Equal(want, r.A(Q.Encase), 4);
        Assert.Equal(kind, r.Protect);
        // 터파기 = 되메우기 + 보호공 + 관(비포장 · 전부 토사)
        Assert.Equal(r.ExcTotal, r.BackfillTotal + r.A(Q.Encase) + Math.PI * 0.15 * 0.15, 3);
    }

    [Fact]
    public void 전체_구간_기본_유형과_지운_유형()
    {
        var route = new RouteData();
        route.TrenchTypes.Add(Asp());
        route.TrenchTypes.Add(new TrenchType { Name = "가시설", Clearance = 0.5, Shore = MethodKind.ShoreSk });
        route.Methods.Add(new MethodSpan { StaFrom = 10, StaTo = 20 });
        route.TrenchTypes[1].ApplyTo(route.Methods[0]);
        Assert.Equal(MethodKind.ShoreSk, route.Methods[0].Kind);
        route.DefaultTrenchType = "ASP";
        route.ApplyTrenchTypes();
        Assert.Equal("ASP", route.MethodAt(5).TrenchType);
        Assert.Equal(0.3, route.MethodAt(5).SlopeSoil);
        Assert.Equal(3, route.MethodAt(5).Layers!.Count);
        // 저장 · 불러오기 뒤에도 같다
        var again = PipeJson.Load<RouteData>(PipeJson.Save(route))!;
        Assert.Equal("ASP", again.MethodAt(5).TrenchType);
        Assert.Equal(MethodKind.ShoreSk, again.MethodAt(15).Kind);
        // 유형을 지우면 구간은 Open Cut 기본으로, 전체 기본도 비운다
        again.TrenchTypes.Clear();
        again.ApplyTrenchTypes();
        Assert.Equal(MethodKind.Open, again.MethodAt(15).Kind);
        Assert.Null(again.MethodAt(15).Clearance);
        Assert.Equal("", again.DefaultTrenchType);
        Assert.Equal("", again.MethodAt(5).TrenchType);
    }

    [Fact]
    public void 예시_그림에_치수와_층_이름()
    {
        var (d, r) = TrenchSketch.Build(Asp(), new Standards(), Cond);
        Assert.True(r.Ok);
        var texts = d.Items.Where(i => i.Kind == DrawKind.Text).Select(i => i.Text).ToList();
        Assert.Contains(texts, t => t.StartsWith("표층 T=0.05"));
        Assert.Contains(texts, t => t.StartsWith("보조기층 T=0.20"));
        Assert.Contains("1 : 0.3", texts);
        Assert.Contains("바닥폭 B = 0.70", texts);
        Assert.Contains("토피 1.20", texts);
        Assert.Contains("관 하단 0.10", texts);
    }
}
