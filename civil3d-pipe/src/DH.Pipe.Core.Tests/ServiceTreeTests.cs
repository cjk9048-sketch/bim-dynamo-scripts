using System;
using System.Collections.Generic;
using System.Linq;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>[JACK 1210] 도로 이용 급수관 연결(나뭇가지) — 계획서 «계획_도로이용_급수관.html»의 경우를 작은 자료로 하나씩.</summary>
public class ServiceTreeTests
{
    private static RawPipe P(double dia, params (double X, double Y)[] pts) => new() { DiaMm = dia, Pts = pts.Select(q => new P2(q.X, q.Y)).ToList() };
    private static List<P2> Ring(double x0, double y0, double x1, double y1) => new() { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) };
    private static RoadArea Rect(double x0, double y0, double x1, double y1) => new() { Rings = { Ring(x0, y0, x1, y1) } };
    private static bool In(RoadArea a, P2 p, double pad) { var r = a.Rings[0]; return p.X >= r[0].X - pad && p.X <= r[2].X + pad && p.Y >= r[0].Y - pad && p.Y <= r[2].Y + pad; }
    private static double Len(IReadOnlyList<P2> pts) { double s = 0; for (int k = 0; k + 1 < pts.Count; k++) s += RawPipe.DistPublic(pts[k], pts[k + 1]); return s; }

    /// <summary>넓은 길(폭 20 m · 가운데에 배수관) + 막다른 골목(폭 4 m · 길이 110 m).</summary>
    private static RawNet Alley()
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.RoadAreas.Add(Rect(98, 10, 102, 120));
        return net;
    }

    [Fact]
    public void 골목_안의_계량기들은_한_줄기를_함께_쓰고_길은_도로_안으로만_간다()
    {
        var net = Alley();
        foreach (var (x, y) in new[] { (92.0, 30.0), (108.0, 60.0), (92.0, 90.0), (108.0, 110.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(4, r.Links.Count);
        Assert.All(r.Links, l => { Assert.True(l.ByRoad); Assert.Equal(0, l.Pipe); Assert.InRange(l.T, 0.47, 0.53); });
        // 길의 가운데 점들(계량기 · 닿은 자리 빼고)은 도로 면 안(곧게 펴는 여유 2.5 m)
        foreach (var l in r.Links)
            foreach (var p in l.Path.Skip(1).Take(l.Path.Count - 2))
                Assert.True(net.RoadAreas.Any(a => In(a, p, 2.5)), $"도로 밖 {p.X:0.0},{p.Y:0.0}");
        // 한 줄기: 줄기 길이의 합이 골목 길이(110) 남짓 — 계량기마다 따로 그렸으면 30 + 60 + 90 + 110 = 290
        var (trunks, stubs) = NetRepair.ServiceLines(r.Links);
        Assert.Equal(4, stubs.Count);
        Assert.InRange(trunks.Sum(t => RawPipe.DistPublic(t.A, t.B)), 100, 140);
        // 배수관에 붙은 자리는 하나 · 거기 딸린 계량기 4
        Assert.Single(r.Taps);
        Assert.Equal(4, r.Taps[0].Meters);
    }

    [Fact]
    public void 기존_급수관이_골목_입구까지만_있으면_그_끝에서_이어_그린다()
    {
        var net = Alley();
        net.Services.Add(P(50, (100, 0), (100, 40)));
        net.Meters.Add(new RawMeter { At = new P2(92, 90), Demand = 1 });
        net.Meters.Add(new RawMeter { At = new P2(108, 110), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(2, r.Links.Count);
        Assert.All(r.Links, l =>
        {
            Assert.True(l.ByRoad); Assert.Equal(0, l.Pipe); Assert.InRange(l.T, 0.47, 0.53);      // 수요가 갈 곳 = 그 급수관이 배수관에 닿은 자리
            Assert.InRange(l.Path[^1].Y, 30, 42);                                                  // 새 선은 기존 급수관(끝 y = 40)까지만 — 배수관(y = 0)까지 내려가지 않음
            Assert.InRange(l.Path[^1].X, 98, 102);
            Assert.DoesNotContain(l.Path, p => p.Y < 28);
        });
        Assert.Empty(r.Joins);
    }

    [Fact]
    public void 기존_급수관_곁의_계량기는_새로_안_그리고_그_급수관에_붙인다()
    {
        var net = Alley();
        net.Services.Add(P(50, (100, 0), (100, 40)));
        net.Meters.Add(new RawMeter { At = new P2(103, 20), Demand = 1 });
        var l = ServiceTree.Build(net, new RepairOptions()).Links.Single();
        Assert.True(l.ByRoad);
        Assert.Equal(2, l.Path.Count);
        Assert.Equal(100, l.Path[1].X, 6); Assert.Equal(20, l.Path[1].Y, 6);
        Assert.Equal(0, l.Pipe); Assert.InRange(l.T, 0.49, 0.51);
    }

    [Fact]
    public void 배수관에_안_닿은_기존_급수관은_배수관까지_이어_그린다()
    {
        var net = Alley();
        net.Services.Add(P(50, (100, 50), (100, 80)));                    // 골목 안에 떠 있는 급수관
        net.Meters.Add(new RawMeter { At = new P2(103, 70), Demand = 1 });   // 그 급수관 곁
        var r = ServiceTree.Build(net, new RepairOptions());
        var join = Assert.Single(r.Joins);
        Assert.Equal(100, join[0].X, 6); Assert.Equal(50, join[0].Y, 6);   // 가까운 끝(y = 50)에서 시작
        Assert.InRange(join[^1].Y, -1.5, 1.5);                             // 배수관까지
        Assert.InRange(Len(join), 48, 60);
        var l = Assert.Single(r.Links);
        Assert.Equal(2, l.Path.Count);                                     // 계량기는 그 급수관에 붙이기만
        Assert.Equal(0, l.Pipe); Assert.InRange(l.T, 0.45, 0.55);
        Assert.Contains(r.Notes, n => n.Contains("끊긴 기존 급수관 1"));
    }

    [Fact]
    public void 넓은_길_건너편의_배수관으로는_건너는_자리를_함께_쓴다()
    {
        // 폭 20 m 도로 · 배수관은 북쪽 변 · 계량기 넷은 남쪽 — 저마다 건너면 횡단이 넷
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 8), (300, 8)));
        net.RoadAreas.Add(Rect(0, -10, 300, 10));
        foreach (double x in new[] { 100.0, 112, 124, 136 }) net.Meters.Add(new RawMeter { At = new P2(x, -14), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(4, r.Links.Count);
        var (trunks, _) = NetRepair.ServiceLines(r.Links);
        int crossings = trunks.Count(t => (t.A.Y - 0.01) * (t.B.Y - 0.01) < 0);      // 도로 가운데(y = 0)를 지나는 줄기 토막
        Assert.InRange(crossings, 1, 2);
    }

    [Fact]
    public void 도로에서_먼_계량기는_가장_가까운_배수관에_곧게_붙이고_알린다()
    {
        var net = Alley();
        net.Meters.Add(new RawMeter { At = new P2(20, 95), Demand = 1 });      // 도로(골목 x = 98 · 큰길 y = 10)에서 78 m · 85 m — 인입 한도 60 m 밖
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.False(l.ByRoad);
        Assert.Equal(2, l.Path.Count);
        Assert.Contains(r.Notes, n => n.Contains("도로로 못 이어"));
    }

    [Fact]
    public void 수요는_급수관이_닿은_배수관의_가까운_끝_절점에_통째로_실린다()
    {
        // 골목이 배수관의 30 % 자리(x = 60)에서 갈라짐 → 시점 쪽 절점(0, 0)에 통째로
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Pipes.Add(P(200, (200, 0), (200, 100)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.RoadAreas.Add(Rect(58, 10, 62, 120));
        net.Meters.Add(new RawMeter { At = new P2(52, 60), Demand = 3 });
        net.Meters.Add(new RawMeter { At = new P2(68, 100), Demand = 2 });
        net.Sources.Add(new RawSource { At = new P2(200, 100), Head = 80 });
        var b = NetRepair.Build(net, new RepairOptions(), _ => 30.0, depth: 1.5);
        Assert.Equal(5.0, b.Net.Nodes.Single(n => Math.Abs(n.X) < 1e-6 && Math.Abs(n.Y) < 1e-6).Demand, 6);
        Assert.Equal(0.0, b.Net.Nodes.Single(n => Math.Abs(n.X - 200) < 1e-6 && Math.Abs(n.Y) < 1e-6).Demand, 6);
        Assert.Equal(5.0, b.DemandTotal, 6);
    }
    [Fact]
    public void 시가지_크기에서도_몇_초_안에_끝난다()
    {
        // 2 km × 2 km · 100 m 간격의 격자 도로(폭 8 m · 가로 21 + 세로 21줄) · 배수관은 400 m 간격 · 계량기 3,000개
        var net = new RawNet();
        for (int k = 0; k <= 20; k++)
        {
            net.RoadAreas.Add(Rect(0, k * 100 - 4, 2000, k * 100 + 4));
            net.RoadAreas.Add(Rect(k * 100 - 4, 0, k * 100 + 4, 2000));
            if (k % 4 == 0) { net.Pipes.Add(P(200, (0, k * 100), (2000, k * 100))); net.Pipes.Add(P(200, (k * 100, 0), (k * 100, 2000))); }
        }
        var rnd = new Random(7);
        for (int m = 0; m < 3000; m++) net.Meters.Add(new RawMeter { At = new P2(rnd.NextDouble() * 2000, rnd.NextDouble() * 2000), Demand = 0.01 });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = ServiceTree.Build(net, new RepairOptions());
        sw.Stop();
        Assert.Equal(3000, r.Links.Count);
        Assert.True(r.Links.Count(l => l.ByRoad) > 2900);
        var (trunks, _) = NetRepair.ServiceLines(r.Links);
        double trunkLen = trunks.Sum(t => RawPipe.DistPublic(t.A, t.B)), eachLen = r.Links.Sum(l => Len(l.Path));
        Assert.True(trunkLen < eachLen * 0.6, $"줄기 {trunkLen:0} m · 계량기마다 따로면 {eachLen:0} m");      // 가지를 함께 쓴다
        Assert.True(sw.ElapsedMilliseconds < 15000, $"{sw.ElapsedMilliseconds} ms");
        Console.WriteLine($"[급수관 나무] 3,000전 · {sw.ElapsedMilliseconds} ms · 줄기 {trunkLen:0} m / 따로 {eachLen:0} m");
    }

    [Fact]
    public void 도로_면의_구멍_블록_안으로는_길이_지나가지_않는다()
    {
        // 블록(100 × 100)을 폭 8 m 도로가 둘러싼 한 면 — 구멍 = 블록. 배수관은 남쪽 도로 · 계량기는 북쪽 도로 건너(블록 밖 북쪽)
        var net = new RawNet();
        net.Pipes.Add(P(200, (-8, -4), (108, -4)));
        net.RoadAreas.Add(new RoadArea { Rings = { Ring(-8, -8, 108, 108), Ring(0, 0, 100, 100) } });
        net.Meters.Add(new RawMeter { At = new P2(50, 114), Demand = 1 });
        var l = Assert.Single(ServiceTree.Build(net, new RepairOptions()).Links);
        Assert.True(l.ByRoad);
        // 블록 안쪽(여유 3 m 를 뺀 6 ~ 94)을 지나는 점이 없어야 한다 — 구멍을 무시하면 블록을 곧게 가로지른다
        Assert.DoesNotContain(l.Path.Skip(1), p => p.X > 6 && p.X < 94 && p.Y > 6 && p.Y < 94);
        Assert.True(l.Distance > 150, $"길이 {l.Distance:0}");      // 블록을 돌아서 간다(곧게면 약 118)
    }
    // [독립 검토 1210 중간 5] 길 안에서 배수관 바로 곁(3 m)에 끝난 끊긴 급수관 — 길 가장자리로 돌아가지 않고 곧게 잇는다
    [Fact]
    public void 길_안에서_배수관_곁에_끝난_끊긴_급수관은_곧게_잇는다()
    {
        var net = Alley();
        net.Services.Add(P(50, (100, 3), (100, 60)));
        var r = ServiceTree.Build(net, new RepairOptions());
        var join = Assert.Single(r.Joins);
        Assert.InRange(Len(join), 2.5, 4.5);
    }

    // [독립 검토 1210 높음 1] 기존 급수관이 많아도(6,000개) 덩어리 묶기가 몇 초 안에 끝난다 — 전에는 급수관 수의 제곱
    [Fact]
    public void 기존_급수관이_많아도_빨리_끝난다()
    {
        var net = new RawNet();
        for (int k = 0; k <= 20; k++) { net.RoadAreas.Add(Rect(0, k * 100 - 4, 2000, k * 100 + 4)); net.RoadAreas.Add(Rect(k * 100 - 4, 0, k * 100 + 4, 2000)); if (k % 4 == 0) net.Pipes.Add(P(200, (0, k * 100), (2000, k * 100))); }
        var rnd = new Random(3);
        for (int i = 0; i < 6000; i++) { double x = rnd.NextDouble() * 2000; int k = rnd.Next(0, 21); net.Services.Add(P(20, (x, k * 100), (x, k * 100 + 15))); }
        for (int m = 0; m < 500; m++) net.Meters.Add(new RawMeter { At = new P2(rnd.NextDouble() * 2000, rnd.NextDouble() * 2000), Demand = 0.01 });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = ServiceTree.Build(net, new RepairOptions());
        sw.Stop();
        Assert.True(r.Links.Count >= 480);
        Assert.True(sw.ElapsedMilliseconds < 15000, $"{sw.ElapsedMilliseconds} ms");
    }

    // ★[JACK 1210 스샷 «다발로 생기는 급수관들이 너무 많아»] 한데 모인 계량기들은 저마다 길까지 긋지 않고, 먼저 놓인 인입선에 붙는다(길 밖에서도 가지를 함께 씀)
    [Fact]
    public void 한데_모인_계량기들은_인입선_하나에_가지로_붙는다()
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -4, 200, 4));
        // 길에서 40 m 들어간 곳에 계량기 여섯(3 m 간격으로 모여 있음)
        foreach (var (x, y) in new[] { (100.0, 40.0), (103.0, 42.0), (97.0, 43.0), (101.0, 46.0), (105.0, 45.0), (99.0, 48.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(6, r.Links.Count);
        Assert.All(r.Links, l => Assert.True(l.ByRoad));
        var (trunks, stubs) = NetRepair.ServiceLines(r.Links);
        double total = trunks.Sum(t => RawPipe.DistPublic(t.A, t.B)) + stubs.Sum(t => RawPipe.DistPublic(t.A, t.B));
        // 저마다 길까지 그으면 약 6 × 40 = 240 m — 가지를 함께 쓰면 길까지 한 줄(약 36 m) + 짧은 가지들
        Assert.True(total < 90, $"그린 길이 {total:0.0} m");
        // 길(경계 y = 4)에 닿는 인입은 하나뿐
        Assert.Single(stubs.Concat(trunks).Where(t => Math.Min(t.A.Y, t.B.Y) < 6 && Math.Max(t.A.Y, t.B.Y) > 20));
    }

    // ★[JACK 1210 스샷 «수용가 16개가 번호는 다르지만 위치가 중복 — 관도 똑같이 다 중복돼서 만들어져»] 같은 자리의 계량기들은 선 하나를 함께 쓴다
    [Fact]
    public void 같은_자리에_겹친_계량기들은_급수관을_한_번만_그린다()
    {
        var one = new RawNet(); var many = new RawNet();
        foreach (var net in new[] { one, many }) { net.Pipes.Add(P(200, (0, 0), (200, 0))); net.RoadAreas.Add(Rect(0, -4, 200, 4)); }
        one.Meters.Add(new RawMeter { At = new P2(100, 40), Key = "A0", Demand = 1 });
        for (int k = 0; k < 16; k++) many.Meters.Add(new RawMeter { At = new P2(100, 40), Key = "A" + k, Demand = 1 });
        var r1 = ServiceTree.Build(one, new RepairOptions()); var r16 = ServiceTree.Build(many, new RepairOptions());
        Assert.Equal(16, r16.Links.Count);                                   // 수요는 16개 모두 실린다
        var (t1, s1) = NetRepair.ServiceLines(r1.Links); var (t16, s16) = NetRepair.ServiceLines(r16.Links);
        Assert.Equal(t1.Count + s1.Count, t16.Count + s16.Count);            // 그리는 선은 하나일 때와 같다
    }

    // ★[JACK 1210 스샷 «급수관이 길을 따라 부드럽게 만들어지지 않고 각지게 계단처럼»] 비스듬한 길(30°)에서도 줄기가 계단이 아니라 곧은 선으로
    [Fact]
    public void 비스듬한_길에서도_줄기는_계단이_아니라_곧게_간다()
    {
        // 원점에서 30° 방향으로 200 m 뻗은 폭 5 m 길 · 배수관은 길 어귀를 가로지름 · 계량기는 길 끝 곁
        double ang = Math.PI / 6, ux = Math.Cos(ang), uy = Math.Sin(ang), nx = -uy, ny = ux;
        var road = new RoadArea { Rings = { new List<P2> { new(-nx * 2.5, -ny * 2.5), new(ux * 200 - nx * 2.5, uy * 200 - ny * 2.5), new(ux * 200 + nx * 2.5, uy * 200 + ny * 2.5), new(nx * 2.5, ny * 2.5) } } };
        var net = new RawNet();
        net.Pipes.Add(P(200, (nx * 40, ny * 40), (-nx * 40, -ny * 40)));          // 길 어귀(원점)를 가로지르는 배수관
        net.RoadAreas.Add(road);
        net.Meters.Add(new RawMeter { At = new P2(ux * 190 + nx * 8, uy * 190 + ny * 8), Demand = 1 });
        var l = Assert.Single(ServiceTree.Build(net, new RepairOptions()).Links);
        Assert.True(l.ByRoad);
        Assert.True(l.Path.Count <= 6, $"꺾인 점 {l.Path.Count}개");                 // 계단이면 수십 개
        // 길이 = 거의 곧은 거리(계단이면 약 1.2배)
        double straight = RawPipe.DistPublic(l.Path[1], l.Path[^1]);
        Assert.InRange(Len(l.Path.Skip(1).ToList()), straight, straight * 1.03);
    }

    // ★[JACK 1210 «연동하고 관로 추가하는 시간» — 관 하나 추가에 급수관을 처음부터 다시 계산해 16초] 계량기 · 급수관 · 길이 그대로면 다시 쓰고, 배수관만 바뀌면 닿은 자리만 다시 찾는다
    [Fact]
    public void 배수관만_바뀌면_가지는_그대로_두고_닿은_자리만_다시_찾는다()
    {
        ServiceTree.Forget();
        var net = Alley();
        foreach (var (x, y) in new[] { (92.0, 30.0), (108.0, 60.0), (92.0, 90.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var o = new RepairOptions();
        var first = ServiceTree.Cached(net, o);
        Assert.Same(first, ServiceTree.Cached(net, o));                     // 그대로면 같은 결과를 다시 씀
        // 배수관을 골목 어귀(x = 100)에서 둘로 나눔 + 멀리 관 하나 추가
        net.Pipes.Clear();
        net.Pipes.Add(P(200, (0, 0), (100, 0))); net.Pipes.Add(P(200, (100, 0), (200, 0))); net.Pipes.Add(P(100, (200, 0), (200, 80)));
        var again = ServiceTree.Cached(net, o);
        Assert.NotSame(first, again);
        Assert.Equal(3, again.Links.Count);
        Assert.All(again.Links, l => { Assert.InRange(l.Pipe, 0, 1); Assert.True(l.T > 0.9 || l.T < 0.1); });      // 닿은 자리(x ≈ 100)는 새 관 번호 · 자리 비율로
        for (int k = 0; k < 3; k++) Assert.Equal(first.Links[k].Path, again.Links[k].Path);                          // 그린 길은 그대로
        // 계량기가 바뀌면 처음부터 다시
        net.Meters.Add(new RawMeter { At = new P2(108, 110), Demand = 1 });
        Assert.Equal(4, ServiceTree.Cached(net, o).Links.Count);
        ServiceTree.Forget();
    }

    // ★[JACK 1210 스샷 «좁은 공간에 배수관으로 계속 붙는 관은 가장 먼 관 하나를 그리고 그 관에 붙이는 식으로»]
    [Fact]
    public void 배수관_바로_앞에_줄지은_계량기는_가장_먼_것의_선에_가지로_붙는다()
    {
        ServiceTree.Forget();
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (100, 0)));
        // 배수관에서 2 · 4 · 6 · 8 m — 거의 한 줄(옆으로 0.3 m 씩 어긋남)
        for (int k = 0; k < 4; k++) net.Meters.Add(new RawMeter { At = new P2(50 + k * 0.3, 2 + k * 2), Demand = 1 });
        net.Services.Add(new RawPipe { Pts = new List<P2> { new(500, 500), new(510, 500) } });      // 나무 엔진이 돌게(먼 곳의 급수관)
        var res = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(4, res.Links.Count);
        // 배수관에 붙은 자리는 하나
        Assert.Single(res.Links.Select(l => Math.Round(l.Path[^1].X, 2)).Distinct());
    }

    // ★[JACK 1210 «건물 경계도 가져와서 — 계량기에서 가장 가까운 도로까지 이을 때 건물 경계는 침범하지 않게 최단거리로»]
    [Fact]
    public void 인입선은_다른_건물을_지나지_않고_돌아간다()
    {
        ServiceTree.Forget();
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (100, 0)));
        net.Meters.Add(new RawMeter { At = new P2(50, 9), Demand = 1 });
        net.Services.Add(new RawPipe { Pts = new List<P2> { new(500, 500), new(510, 500) } });
        // 계량기와 배수관 사이에 남의 건물(x 44 ~ 56 · y 2 ~ 6)
        var b = new RoadArea(); b.Rings.Add(new List<P2> { new(44, 2), new(56, 2), new(56, 6), new(44, 6) });
        net.Buildings.Add(b);
        var res = ServiceTree.Build(net, new RepairOptions());
        var path = Assert.Single(res.Links).Path;
        Assert.True(path.Count >= 3);
        for (int k = 0; k + 1 < path.Count; k++)
            for (int q = 1; q < 20; q++)
            {
                double x = path[k].X + (path[k + 1].X - path[k].X) * q / 20, y = path[k].Y + (path[k + 1].Y - path[k].Y) * q / 20;
                Assert.False(x > 44.2 && x < 55.8 && y > 2.2 && y < 5.8, $"건물 안 ({x:0.0},{y:0.0})");
            }
        // 제가 든 건물은 지나도 된다(곧게)
        var n2 = new RawNet();
        n2.Pipes.Add(P(200, (0, 0), (100, 0)));
        n2.Meters.Add(new RawMeter { At = new P2(50, 9), Demand = 1 });
        n2.Services.Add(new RawPipe { Pts = new List<P2> { new(500, 500), new(510, 500) } });
        var own = new RoadArea(); own.Rings.Add(new List<P2> { new(44, 2), new(56, 2), new(56, 12), new(44, 12) });
        n2.Buildings.Add(own);
        Assert.Equal(2, Assert.Single(ServiceTree.Build(n2, new RepairOptions()).Links).Path.Count);
    }
}
