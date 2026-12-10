using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class AnalysisDemandSplitTests
{
    /// <summary>
    /// 시험 관망: 배수지 R(0,0) — P1(100 m · D200) — J1(100,0) — P2(200 m · D150) — J2(300,0) — P3(100 m · D100) — J3(300,100)
    /// 그리고 J3 — 펌프 PU — J4(300,200)(펌프는 배분에서 늘 빠짐).
    /// </summary>
    internal static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, X = 0, Y = 0, Head = 60 });
        n.Nodes.Add(new HydroNode { Id = "J1", X = 100, Y = 0 });
        n.Nodes.Add(new HydroNode { Id = "J2", X = 300, Y = 0 });
        n.Nodes.Add(new HydroNode { Id = "J3", X = 300, Y = 100 });
        n.Nodes.Add(new HydroNode { Id = "J4", X = 300, Y = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "J1", Length = 100, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 200, DiaMm = 150 });
        n.Pipes.Add(new HydroPipe { Id = "P3", From = "J2", To = "J3", Length = 100, DiaMm = 100 });
        n.Pipes.Add(new HydroPipe { Id = "PU", From = "J3", To = "J4", Kind = "Pump", Length = 10, DiaMm = 100 });
        return n;
    }

    private static double Q(DemandSplitResult r, string id) => r.NodeLps.TryGetValue(id, out double v) ? v : 0;

    [Fact]
    public void 관_길이_비례는_길이_비로_나눠_양_끝에_반씩_주고_공급점_끝의_몫은_다른_끝으로()
    {
        // 손셈: 총 4 L/s · 길이 합 400 m(펌프 빼고) → P1 1.0 · P2 2.0 · P3 1.0
        //   P1 은 한 끝이 배수지 → J1 에 1.0 모두 / P2 → J1 1.0 · J2 1.0 / P3 → J2 0.5 · J3 0.5
        var r = DemandSplit.ByLength(Net(), 4);
        Assert.Equal(2.0, Q(r, "J1"), 9);
        Assert.Equal(1.5, Q(r, "J2"), 9);
        Assert.Equal(0.5, Q(r, "J3"), 9);
        Assert.Equal(0, Q(r, "R"));
        Assert.Equal(0, Q(r, "J4"));
        Assert.False(r.PipeLps.ContainsKey("PU"));
        Assert.Equal(4, r.InputLps, 9);
        Assert.Equal(4, r.OutputLps, 9);
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("공급 점"));
    }

    [Fact]
    public void 관_길이_비례는_고른_관이나_관경_범위로_거른다()
    {
        // 관경 100~150 → P2 · P3(길이 300) : P2 2.6667 → J1 · J2 1.3333 / P3 1.3333 → J2 · J3 0.6667
        var r = DemandSplit.ByLength(Net(), 4, new PipeFilter(MinDiaMm: 100, MaxDiaMm: 150));
        Assert.Equal(4.0 / 3, Q(r, "J1"), 9);
        Assert.Equal(2.0, Q(r, "J2"), 9);
        Assert.Equal(2.0 / 3, Q(r, "J3"), 9);
        Assert.True(r.Balanced);
        // 고른 관 하나(P3) → 양 끝 반씩
        var s = DemandSplit.ByLength(Net(), 4, new PipeFilter(Ids: new HashSet<string> { "P3" }));
        Assert.Equal(2, Q(s, "J2"), 9);
        Assert.Equal(2, Q(s, "J3"), 9);
        Assert.Equal(4, s.OutputLps, 9);
    }

    [Fact]
    public void 관_길이_비례의_경계_빈_관망_0_음수_양_끝_공급점()
    {
        foreach (double bad in new[] { 0.0, -3.0, double.NaN })
        {
            var r = DemandSplit.ByLength(Net(), bad);
            Assert.Empty(r.NodeLps);
            Assert.Equal(0, r.InputLps);
            Assert.True(r.Balanced);
            Assert.NotEmpty(r.Warnings);
        }
        var e = DemandSplit.ByLength(new HydroNet(), 5);
        Assert.Empty(e.NodeLps);
        Assert.Equal(5, e.LostLps, 9);
        Assert.True(e.Balanced);
        Assert.Contains(e.Warnings, w => w.Contains("나눌 관 없음"));
        // 양 끝이 다 배수지인 관 → 못 나눔(합은 맞음)
        var two = new HydroNet();
        two.Nodes.Add(new HydroNode { Id = "A", Kind = HydroNodeKind.Reservoir });
        two.Nodes.Add(new HydroNode { Id = "B", Kind = HydroNodeKind.Reservoir, X = 50 });
        two.Pipes.Add(new HydroPipe { Id = "X", From = "A", To = "B", Length = 50, DiaMm = 100 });
        var t = DemandSplit.ByLength(two, 2);
        Assert.Empty(t.NodeLps);
        Assert.Equal(2, t.LostLps, 9);
        Assert.True(t.Balanced);
    }

    [Fact]
    public void 블록_면적_원단위는_가운데_점이_든_관에_길이_비로_나누고_합이_맞는다()
    {
        var blocks = new[]
        {
            // 150~350 × −50~150 = 200 × 200 m = 4 ha × 0.5 L/s/ha = 2 L/s → P2(가운데 200,0) · P3(300,50)
            new DemandBlock { Name = "가", UnitLpsPerHa = 0.5, Polygon = new() { new P2(150, -50), new P2(350, -50), new P2(350, 150), new P2(150, 150) } },
            // 블록 총량 3 L/s → P1(가운데 50,0) 하나 · 한 끝이 배수지 → J1 에 모두
            new DemandBlock { Name = "나", TotalLps = 3, Polygon = new() { new P2(0, -10), new P2(100, -10), new P2(100, 10), new P2(0, 10) } },
            // 관이 없는 블록 → 못 나눔
            new DemandBlock { Name = "다", TotalLps = 1, Polygon = new() { new P2(1000, 1000), new P2(1100, 1000), new P2(1100, 1100) } },
        };
        var r = DemandSplit.ByBlocks(Net(), blocks);
        Assert.Equal(4.0, r.Blocks[0].AreaHa, 9);
        Assert.Equal(2.0, r.Blocks[0].TotalLps, 9);
        Assert.Equal(2, r.Blocks[0].Pipes);
        // 손셈: 가 = P2 4/3(J1 · J2 2/3) · P3 2/3(J2 · J3 1/3) / 나 = J1 3
        Assert.Equal(3 + 2.0 / 3, Q(r, "J1"), 9);
        Assert.Equal(1.0, Q(r, "J2"), 9);
        Assert.Equal(1.0 / 3, Q(r, "J3"), 9);
        Assert.Equal(6, r.InputLps, 9);
        Assert.Equal(5, r.OutputLps, 9);
        Assert.Equal(1, r.LostLps, 9);
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("다") && w.Contains("안에 든 관 없음"));
    }

    [Fact]
    public void 블록_경계_빈_목록_점_모자람_총량_0()
    {
        var r = DemandSplit.ByBlocks(Net(), Array.Empty<DemandBlock>());
        Assert.Empty(r.NodeLps);
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("블록 없음"));
        var s = DemandSplit.ByBlocks(Net(), new[]
        {
            new DemandBlock { Name = "선", TotalLps = 2, Polygon = new() { new P2(0, 0), new P2(10, 0) } },
            new DemandBlock { Name = "영", UnitLpsPerHa = 0, Polygon = new() { new P2(0, -10), new P2(100, -10), new P2(100, 10) } },
            new DemandBlock { Name = "음", TotalLps = -1, Polygon = new() { new P2(0, -10), new P2(100, -10), new P2(100, 10) } },
        });
        Assert.Empty(s.NodeLps);
        Assert.Equal(0, s.InputLps);
        Assert.Equal(3, s.Warnings.Count);
    }

    [Fact]
    public void 숫자가_아닌_총량_원단위_길이는_빼고_알린다_L5()
    {
        // 무한대 블록 총량 · 무한대 원단위는 뺌(합이 무한대가 되지 않게)
        var b = DemandSplit.ByBlocks(Net(), new[]
        {
            new DemandBlock { Name = "무한", TotalLps = double.PositiveInfinity, Polygon = new() { new P2(0, -10), new P2(100, -10), new P2(100, 10), new P2(0, 10) } },
            new DemandBlock { Name = "원단위", UnitLpsPerHa = double.PositiveInfinity, Polygon = new() { new P2(0, -10), new P2(100, -10), new P2(100, 10), new P2(0, 10) } },
        });
        Assert.Empty(b.NodeLps);
        Assert.Equal(0, b.InputLps);
        Assert.Equal(2, b.Warnings.Count(w => w.Contains("블록 총량이 0 이하")));
        Assert.True(b.Balanced);
        // 길이 NaN 관은 빼고 나머지로: P2(200) · P3(100) 에 3 L/s → P2 2 · P3 1
        var net = Net();
        net.Pipes[0].Length = double.NaN;
        var r = DemandSplit.ByLength(net, 3);
        Assert.Contains(r.Warnings, w => w.Contains("숫자가 아닌 관 1개"));
        Assert.Equal(2, r.PipeLps["P2"], 9);
        Assert.Equal(1, r.PipeLps["P3"], 9);
        Assert.True(double.IsFinite(r.OutputLps));
        Assert.True(r.Balanced);
        Assert.Contains(DemandSplit.ByLength(Net(), double.PositiveInfinity).Warnings, w => w.Contains("숫자가 아님"));
    }

    [Fact]
    public void 계획_급수량은_일최대_몫_첨두를_곱해_Lps_로_바꾸고_절점_비율이나_길이로_나눈다()
    {
        // 손셈: 8640 ㎥/일 × 0.5 × 1.5 ÷ 86.4 = 75 L/s
        Assert.Equal(75, DemandSplit.PlanLps(8640, 0.5, 1.5), 9);
        var w = new Dictionary<string, double> { ["J1"] = 1, ["J2"] = 2, ["J3"] = 1, ["R"] = 5, ["없음"] = 1 };
        var r = DemandSplit.ByPlan(Net(), 8640, 0.5, 1.5, nodeWeights: w);
        Assert.Equal(18.75, Q(r, "J1"), 9);
        Assert.Equal(37.5, Q(r, "J2"), 9);
        Assert.Equal(18.75, Q(r, "J3"), 9);
        Assert.Equal(0, Q(r, "R"));
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, x => x.Contains("2곳"));
        // 비율이 없으면 관 길이 비례: P1 18.75 → J1 · P2 37.5 → J1 · J2 18.75 · P3 18.75 → J2 · J3 9.375
        var s = DemandSplit.ByPlan(Net(), 8640, 0.5, 1.5);
        Assert.Equal(37.5, Q(s, "J1"), 9);
        Assert.Equal(28.125, Q(s, "J2"), 9);
        Assert.Equal(9.375, Q(s, "J3"), 9);
        Assert.Equal(75, s.OutputLps, 9);
        // 경계: 0 · 음수
        Assert.Empty(DemandSplit.ByPlan(Net(), 0).NodeLps);
        Assert.Empty(DemandSplit.ByPlan(Net(), 100, share: -1).NodeLps);
        var z = DemandSplit.ByPlan(Net(), 864, nodeWeights: new Dictionary<string, double> { ["J1"] = 0, ["J2"] = -1 });
        Assert.Empty(z.NodeLps);
        Assert.Equal(10, z.LostLps, 9);
        Assert.True(z.Balanced);
    }

    [Fact]
    public void 계량기_방식은_NetRepair_의_배분을_같은_결과_형으로_감싸고_합이_맞는다()
    {
        // 관 (0,0)→(100,0) · 계량기 (25,5) 2 L/s → 관 위 자리 비율 0.25 → (0,0) 1.5 · (100,0) 0.5
        // (0,0) 은 공급 점 → 그 1.5 는 빠짐 · 멀리 떨어진 계량기 1 L/s 는 못 붙임
        var raw = new RawNet();
        raw.Pipes.Add(new RawPipe { DiaMm = 100, Pts = new() { new P2(0, 0), new P2(100, 0) } });
        raw.Meters.Add(new RawMeter { At = new P2(25, 5), Key = "A", Demand = 2 });
        raw.Meters.Add(new RawMeter { At = new P2(5000, 5000), Key = "B", Demand = 1 });
        raw.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        var built = NetRepair.Build(raw, new RepairOptions());
        var r = DemandSplit.FromMeters(raw, built);
        Assert.Equal("계량기-요금", r.Method);
        Assert.Equal(3, r.InputLps, 9);
        Assert.Equal(2.0, r.OutputLps, 9);                                 // [JACK 1210] 가까운 절점에 통째로 — 가까운 끝이 공급 점이면 그 관의 다른 끝으로(전: 비율로 나눠 1.5 가 공급 점에서 빠짐)
        Assert.Equal(1.0, r.LostLps, 9);
        Assert.True(r.Balanced);
        Assert.Equal(built.DemandTotal, r.OutputLps, 9);                   // 관망 접합점 합 = 배분한 수요
        Assert.Contains(r.Warnings, w => w.Contains("못 나눈 수요 1 L/s"));
        Assert.DoesNotContain(r.Warnings, w => w.Contains("공급 점에서 뺀 수요"));
        // 경계: 계량기 없음
        var e = DemandSplit.FromMeters(new RawNet(), NetRepair.Build(new RawNet(), new RepairOptions()));
        Assert.Equal(0, e.InputLps);
        Assert.True(e.Balanced);
        Assert.Contains(e.Warnings, w => w.Contains("계량기 없음"));
    }
}
