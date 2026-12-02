using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class NetRepairTests
{
    private static RawPipe P(double dia, params (double X, double Y)[] pts) => new() { DiaMm = dia, Pts = pts.Select(q => new P2(q.X, q.Y)).ToList() };

    /// <summary>
    /// 오류가 섞인 관망: 본관(0,0)→(100,0)→(200,0) · 가지 (100,0)→(100,80) 인데
    ///   ① 본관이 가지 자리에서 안 나뉨(한 줄 0~200) ② 가지 끝이 본관에서 0.3 m 떨어짐 ③ 겹친 관 ④ 길이 0 관 ⑤ 멀리 떨어진 독립 관 둘 ⑥ 엇갈리는 관.
    /// </summary>
    private static RawNet Messy()
    {
        var n = new RawNet();
        n.Pipes.Add(P(200, (0, 0), (200, 0)));                       // 0 본관(안 나뉨)
        n.Pipes.Add(P(100, (100, 0.3), (100, 80)));                  // 1 가지(끝이 0.3 m 벌어짐)
        n.Pipes.Add(P(200, (200, 0), (0, 0)));                       // 2 본관과 겹침(거꾸로)
        n.Pipes.Add(P(100, (50, 50), (50, 50.001)));                 // 3 길이 0
        n.Pipes.Add(P(80, (500, 500), (520, 500)));                  // 4 독립
        n.Pipes.Add(P(80, (520, 500), (520, 520)));                  // 5 독립
        n.Pipes.Add(P(150, (150, -40), (150, 40)));                  // 6 본관과 엇갈림(절점 없음)
        n.Pipes.Add(P(100, (200, 0), (300, 0)));                     // 7 본관에 이어진 관
        return n;
    }

    [Fact]
    public void 검증은_DrPipe_의_오류_종류를_찾는다()
    {
        var iss = NetRepair.Check(Messy(), new RepairOptions());
        Assert.Contains(iss, i => i.Kind == NetCheck.Duplicate && i.Pipe == 2);
        Assert.Contains(iss, i => i.Kind == NetCheck.ShortPipe && i.Pipe == 3);
        Assert.Contains(iss, i => i.Kind == NetCheck.Gap && i.Pipe == 1);
        Assert.Contains(iss, i => i.Kind == NetCheck.Cross && Math.Abs(i.At.X - 150) < 1e-6 && Math.Abs(i.At.Y) < 1e-6);
        // 고치기 전에는 벌어진 가지 · 길이 0 관 · 엇갈린 관도 떨어진 덩어리다. 엇갈린 관은 저절로 지울 것이 아니다
        Assert.Equal(new[] { 1, 3, 4, 5, 6 }, iss.Where(i => i.Kind == NetCheck.Isolated).Select(i => i.Pipe).OrderBy(i => i).ToArray());
        Assert.False(iss.Single(i => i.Kind == NetCheck.Isolated && i.Pipe == 6).Fixable);
        Assert.DoesNotContain(iss, i => i.Kind == NetCheck.Isolated && i.Pipe is 0 or 7);
    }

    [Fact]
    public void 자동_보정은_겹침_벌어짐_안_나뉨_독립을_고치고_엇갈림은_그대로_둔다()
    {
        var net = Messy();
        var o = new RepairOptions();
        var done = NetRepair.Fix(net, o);
        Assert.Equal(1, done[NetCheck.Duplicate]);
        Assert.Equal(1, done[NetCheck.ShortPipe]);
        Assert.Equal(1, done[NetCheck.Gap]);
        Assert.True(done[NetCheck.Unsplit] >= 1);
        Assert.Equal(2, done[NetCheck.Isolated]);
        var left = NetRepair.Check(net, o);
        Assert.DoesNotContain(left, i => i.Kind is NetCheck.Duplicate or NetCheck.ShortPipe or NetCheck.Gap or NetCheck.Unsplit);
        Assert.DoesNotContain(left, i => i.Kind == NetCheck.Isolated && i.Fixable);
        Assert.Contains(left, i => i.Kind == NetCheck.Cross);                              // 위아래로 지나가는 관일 수 있다 — 사람이 정한다
        // 본관이 (100, 0) 에서 나뉘어 가지와 한 절점을 쓴다
        var (ends, nodes) = NetRepair.Nodes(net, o.Tol);
        int at = nodes.FindIndex(q => Math.Abs(q.X - 100) < 1e-6 && Math.Abs(q.Y) < 1e-6);
        Assert.True(at >= 0);
        Assert.Equal(3, ends.Count(e => e.A == at || e.B == at));
        // 길이는 그대로(본관 200 = 100 + 100)
        Assert.Equal(200 + 100 + 80 + 80, net.Pipes.Sum(p => p.Length), 3);
        // 엇갈림도 이으면 (150, 0) 에 절점이 생긴다
        o.JoinCross = true;
        Assert.Equal(1, NetRepair.Fix(net, o, new[] { NetCheck.Cross })[NetCheck.Cross]);
        Assert.DoesNotContain(NetRepair.Check(net, o), i => i.Kind == NetCheck.Cross);
    }

    [Fact]
    public void 계량기는_앞_도로의_관에_붙고_수요는_양_끝_절점에_나뉜다()
    {
        // 남북으로 나란한 두 도로(x = 0 · x = 60)에 관이 하나씩. 계량기는 x = 35 — 곧은 거리로는 동쪽 관(25 m)이 가깝지만 앞 도로는 서쪽(대문이 서쪽 길에 난 집).
        var net = new RawNet();
        net.Pipes.Add(P(100, (0, 0), (0, 100)));
        net.Pipes.Add(P(100, (60, 0), (60, 100)));
        net.Meters.Add(new RawMeter { At = new P2(35, 25), Key = "A", Demand = 4 });
        var o = new RepairOptions();
        var plain = NetRepair.LinkMeters(net, o).Single();
        Assert.Equal(1, plain.Pipe);                                                        // 도로 자료가 없으면 곧은 거리
        net.Roads.Add(new RoadLine { Pts = new() { new P2(0, -50), new P2(0, 150) }, Width = 8 });
        net.Roads.Add(new RoadLine { Pts = new() { new P2(90, -50), new P2(90, 150) }, Width = 8 });   // 동쪽 도로는 관에서 30 m 떨어져 있다(그 관은 «도로의 관»이 아니다)
        var road = NetRepair.LinkMeters(net, o).Single();
        Assert.Equal(0, road.Pipe);
        Assert.True(road.ByRoad);
        Assert.Equal(0.25, road.T, 6);
        net.Sources.Add(new RawSource { At = new P2(0, 100), Head = 80 });
        net.Pipes.Add(P(100, (0, 100), (60, 100)));
        var b = NetRepair.Build(net, o, _ => 30.0, depth: 1.5);
        var n0 = b.Net.Nodes.Single(n => Math.Abs(n.X) < 1e-6 && Math.Abs(n.Y) < 1e-6);
        Assert.Equal(3.0, n0.Demand, 6);                                                    // 가까운 쪽 끝에 3/4
        Assert.Equal(28.5, n0.Elev, 6);                                                     // 지반 30 − 깊이 1.5
        var src = b.Net.Nodes.Single(n => n.Kind == HydroNodeKind.Reservoir);
        Assert.Equal(80, src.Head, 6);
        Assert.Equal(0, src.Demand, 6);                                                     // 공급 점에 떨어진 1/4 은 뺀다
        Assert.Contains(b.Notes, s => s.Contains("공급 점"));
        Assert.DoesNotContain(b.Net.Validate(), i => i.Fatal);
    }

    [Fact]
    public void 사용량_표에서_수용가번호로_찾아_L_per_s_로_바꾼다()
    {
        var meters = new List<RawMeter> { new() { Key = "1001" }, new() { Key = "1002.0" }, new() { Key = "9999" } };
        var rows = new List<string[]>
        {
            new[] { "2026년 사용량" },
            new[] { "수용가번호", "성명", "사용량" },
            new[] { "1001", "가", "2,592" },          // ㎥/월 → 2592000 L / 2592000 s = 1 L/s
            new[] { "1002", "나", "1296" },
            new[] { "1002", "나", "3888" },            // 두 달 치 → 평균 2592
        };
        var (found, missing) = NetImport.ApplyUsage(meters, rows, "수용가번호", "사용량", UsageUnit.M3PerMonth, factor: 1.5);
        Assert.Equal((2, 1), (found, missing));
        Assert.Equal(1.5, meters[0].Demand, 9);
        Assert.Equal(1.5, meters[1].Demand, 9);
        Assert.True(meters[2].NoUsage);
        Assert.Equal(150, NetImport.Number("D150"));
        Assert.Equal(80, NetImport.Number("80mm"));
        Assert.Equal(0, NetImport.Number("미상"));
        Assert.Throws<InvalidOperationException>(() => NetImport.ApplyUsage(meters, rows, "수용가", "사용량", UsageUnit.Lps));
    }

    [Fact]
    public void 급수관은_배수관에서_도로를_따라_나뭇가지처럼_뻗는다()
    {
        // 큰길(y = 0 · x 0 ~ 200)에 배수관. 골목(x = 100 · y 0 ~ 120)에는 관이 없고 집 넷이 골목 양쪽에 있다.
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Roads.Add(new RoadLine { Pts = new() { new P2(0, 0), new P2(200, 0) }, Width = 10 });
        net.Roads.Add(new RoadLine { Pts = new() { new P2(100, 0), new P2(100, 120) }, Width = 6 });
        foreach (var (x, y) in new[] { (92.0, 30.0), (108.0, 60.0), (92.0, 90.0), (108.0, 110.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var links = NetRepair.LinkMeters(net, new RepairOptions());
        Assert.Equal(4, links.Count);
        Assert.All(links, l => { Assert.True(l.ByRoad); Assert.Equal(0, l.Pipe); Assert.Equal(0.5, l.T, 2); });   // 모두 골목 어귀(x = 100)에서 배수관에 닿는다
        // 길: 계량기 → 골목의 점 → 골목을 따라 내려와 → 배수관
        var far = links.Single(l => l.Meter == 3);
        Assert.Equal(new P2(108, 110), far.Path[0]);
        Assert.Equal(100, far.Path[1].X, 6);
        Assert.Equal(100, far.Path[^1].X, 1);
        Assert.Equal(0, far.Path[^1].Y, 1);
        Assert.True(far.Distance > 110);
        // 줄기는 함께 쓴다: 겹치는 토막을 하나로 치면 골목 길이(110 m)쯤 — 계량기마다 따로였다면 30 + 60 + 90 + 110 = 290 m
        var (trunks, stubs) = NetRepair.ServiceLines(links);
        Assert.Equal(4, stubs.Count);
        double trunkLen = trunks.Sum(t => Math.Sqrt(Math.Pow(t.A.X - t.B.X, 2) + Math.Pow(t.A.Y - t.B.Y, 2)));
        Assert.InRange(trunkLen, 105, 125);
        // 수요는 닿은 자리의 비율로 관의 양 끝에
        net.Sources.Add(new RawSource { At = new P2(0, 0), Head = 50 });
        var b = NetRepair.Build(net, new RepairOptions());
        Assert.Equal(2.0, b.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6).Demand, 1);
    }
}
