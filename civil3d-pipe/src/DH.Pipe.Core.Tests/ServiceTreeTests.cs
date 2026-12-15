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
        Assert.True(l.ByRoad);      // 길에 들어선 뒤로는 길을 따라 닿았으므로 «길 경유»(닿은 자리 기준으로 수요를 실음)
        // [JACK 1211] 곧게 가다 길(물이 닿는 칸)에 들어서면 거기서부터는 길의 줄기를 따른다 — 배수관까지 곧은 선으로 길을 가로지르지 않음
        Assert.True(l.Path.Count >= 2);
        Assert.InRange(l.Path[1].X, 18, 23);      // 첫 토막은 배수관 쪽으로 곧게(닿는 자리 = 길 칸의 가운데라 2.5 m 칸 안에서 조금 옆)
        Assert.InRange(l.Path[1].Y, 5, 12);      // 큰길 가장자리(y = 10)에서 멈춤
        Assert.Contains(r.Notes, n => n.Contains("도로로 못 이어"));
    }

    [Fact]
    public void 길로_가면_세_배_넘게_돌아가면_가까운_배수관으로_곧게_간다()
    {
        // [JACK 1211 스샷] 큰길(y = 0)의 배수관에서 골목(x = 198) → 윗길(y = 298)로 돌아 480 m 쯤 · 길 밖 배수관은 계량기에서 30 m
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.RoadAreas.Add(Rect(196, 10, 200, 300));
        net.RoadAreas.Add(Rect(0, 296, 200, 300));
        net.Meters.Add(new RawMeter { At = new P2(20, 290), Demand = 1 });
        var far = Assert.Single(ServiceTree.Build(net, new RepairOptions()).Links);
        Assert.Equal(0, far.Pipe);      // 가까운 배수관이 없으면 길을 따라 돈다(전과 같음)
        net.Pipes.Add(P(100, (20, 275), (60, 275)));      // 계량기에서 15 m(지름길은 20 m 안일 때만)
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.Equal(1, l.Pipe);
        double len = 0;
        for (int k = 0; k + 1 < l.Path.Count; k++) len += RawPipe.Dist(l.Path[k], l.Path[k + 1]);
        Assert.InRange(len, 14, 20);
        Assert.Contains(r.Notes, n => n.Contains("돌아가"));
    }

    [Fact]
    public void 인입선은_임목지를_지나지_않고_돌아간다()
    {
        // [JACK 1211 «임목구간은 피해서»] 배수관(y = 0)과 계량기(50, 40) 사이에 숲(x 30 ~ 70 · y 10 ~ 30) · 숲 안의 빈터(구멍)는 숲이 아님
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Meters.Add(new RawMeter { At = new P2(50, 40), Demand = 1 });
        var straight = Assert.Single(ServiceTree.Build(net, new RepairOptions()).Links);
        Assert.Equal(2, straight.Path.Count);
        var wood = Rect(30, 10, 70, 30);
        net.Forests.Add(wood);
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.True(l.Path.Count > 2);
        for (int k = 0; k + 1 < l.Path.Count; k++)
            for (int q = 0; q <= 20; q++)
            {
                double x = l.Path[k].X + (l.Path[k + 1].X - l.Path[k].X) * q / 20, y = l.Path[k].Y + (l.Path[k + 1].Y - l.Path[k].Y) * q / 20;
                Assert.False(x > 31 && x < 69 && y > 11 && y < 29, $"숲 안을 지남 ({x:0.0}, {y:0.0})");
            }
        Assert.Contains(r.Notes, n => n.Contains("임목지"));
        // 숲 안에 든 계량기는 제 숲을 지나 나온다(곧게)
        net.Meters[0] = new RawMeter { At = new P2(50, 20), Demand = 1 };
        Assert.Equal(2, Assert.Single(ServiceTree.Build(net, new RepairOptions()).Links).Path.Count);
    }

    [Fact]
    public void 계량기는_늘_선의_끝점이고_분기관은_반_미터_넘는다()
    {
        // [JACK 1211 스샷] 배수관(y = 0)에서 먼 순서로 줄지은 계량기 — 앞 계량기의 자리에 그대로 붙어 이어진 선이 계량기를 꼭짓점으로 지나갔다
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        foreach (double y in new[] { 9.0, 7.0, 5.0, 3.0 }) net.Meters.Add(new RawMeter { At = new P2(50 + (9 - y) * 0.4, y), Demand = 1 });
        net.Meters.Add(new RawMeter { At = new P2(50.2, 8.9), Demand = 1 });      // 앞 계량기 바로 곁(0.22 m)
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(net.Meters.Count, r.Links.Count);
        var lines = NetRepair.ServicePolys(r.Links);
        foreach (var mt in net.Meters)
        {
            int ends = 0;
            foreach (var pl in lines)
            {
                for (int k = 1; k + 1 < pl.Count; k++) Assert.False(RawPipe.DistPublic(pl[k], mt.At) < 0.02, $"계량기({mt.At.X:0.0}, {mt.At.Y:0.0})가 선의 가운데 꼭짓점");
                if (RawPipe.DistPublic(pl[0], mt.At) < 0.02 || RawPipe.DistPublic(pl[^1], mt.At) < 0.02) ends++;
            }
            Assert.True(ends >= 1, $"계량기({mt.At.X:0.0}, {mt.At.Y:0.0})가 어느 선의 끝점도 아님");
        }
        foreach (var l in r.Links) Assert.True(RawPipe.DistPublic(l.Path[0], l.Path[1]) >= 0.2, "첫 토막(분기관)이 너무 짧음");      // 선 곁의 계량기는 직각 그대로(짧아도)
    }

    [Fact]
    public void 앞_계량기의_첫머리에_붙으면_앞_계량기는_직각_가지로_붙는다()
    {
        // [JACK 1211 스샷 «눕지 않고 직각으로»] 길가의 계량기 H(50, 30)의 뒤쪽 멀리 길 없는 계량기 P(50, 85) — P 의 선이 H 곁 0.5 m 를 지나고 H 는 그 선에 직각으로
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.Meters.Add(new RawMeter { At = new P2(50, 30), Demand = 1 });
        net.Meters.Add(new RawMeter { At = new P2(50, 85), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(2, r.Links.Count);
        var h = r.Links.Single(l => l.Meter == 0).Path; var pth = r.Links.Single(l => l.Meter == 1).Path;
        P2 q = h[1];
        Assert.Equal(0.5, RawPipe.DistPublic(h[0], q), 3);
        Assert.Contains(pth, v => RawPipe.DistPublic(v, q) < 1e-6);      // P 의 선이 그 자리를 지남
        double ax = h[0].X - q.X, ay = h[0].Y - q.Y, bx = pth[0].X - q.X, by = pth[0].Y - q.Y;
        double cos = (ax * bx + ay * by) / (Math.Sqrt(ax * ax + ay * ay) * Math.Sqrt(bx * bx + by * by));
        Assert.InRange(cos, -0.02, 0.02);      // 직각
        foreach (var pl in NetRepair.ServicePolys(r.Links))
            for (int k = 1; k + 1 < pl.Count; k++) Assert.False(RawPipe.DistPublic(pl[k], h[0]) < 0.02, "앞 계량기가 선의 가운데 꼭짓점");
    }

    [Fact]
    public void 직각_가지로_바꿔도_같은_자리의_계량기는_같은_길을_간다()
    {
        // [독립 검토 1211 높음 (가)] H 와 같은 자리의 계량기(계량기함)가 H 의 첫 점에 붙어 있을 때 H 의 선을 꺾으면 — 둘의 길이 갈라져 작은 고리가 생겼다
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.Meters.Add(new RawMeter { At = new P2(50, 30), Demand = 1 });
        net.Meters.Add(new RawMeter { At = new P2(50, 30), Demand = 1 });      // 같은 자리
        net.Meters.Add(new RawMeter { At = new P2(50, 85), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(3, r.Links.Count);
        var h = r.Links.Single(l => l.Meter == 0).Path; var twin = r.Links.Single(l => l.Meter == 1).Path;
        Assert.Equal(h.Count, twin.Count);
        for (int k = 0; k < h.Count; k++) Assert.True(RawPipe.DistPublic(h[k], twin[k]) < 1e-6, $"{k}번째 꼭짓점이 다름");
    }

    [Fact]
    public void 곧게_가면_건물에_막히면_길을_따라_간다()
    {
        // [JACK 1211 스샷 «건물 다 가로질러서 작성되는 급수관»] 가까운 배수관(y = 260)과 계량기 사이를 긴 건물이 막음 → 곧게 긋지 않고 길로 돌아감
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.RoadAreas.Add(Rect(196, 10, 200, 300));
        net.RoadAreas.Add(Rect(0, 296, 200, 300));
        net.Pipes.Add(P(100, (20, 260), (60, 260)));
        net.Buildings.Add(Rect(-300, 270, 150, 280));      // 둘레 30 m 안으로는 돌아갈 수 없는 긴 건물
        net.Meters.Add(new RawMeter { At = new P2(20, 290), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.Equal(0, l.Pipe);      // 길을 따라 큰길의 배수관으로
        for (int k = 0; k + 1 < l.Path.Count; k++)
            for (int q = 0; q <= 20; q++)
            {
                double x = l.Path[k].X + (l.Path[k + 1].X - l.Path[k].X) * q / 20, y = l.Path[k].Y + (l.Path[k + 1].Y - l.Path[k].Y) * q / 20;
                Assert.False(x > -299 && x < 149 && y > 271 && y < 279, $"건물 안을 지남 ({x:0.0}, {y:0.0})");
            }
        Assert.Contains(r.Notes, n => n.Contains("길을 따라 감"));
    }

    [Theory]
    [InlineData(3.0, 30)]
    [InlineData(3.0, 45)]
    [InlineData(2.6, 20)]
    [InlineData(4.0, 60)]
    public void 좁고_비스듬한_길도_따라간다(double width, double deg)
    {
        // [JACK 1211 스샷 «분명 인근 도로가 있는데도 아래 수용가 급수관에서 따 온 것으로»] 폭 3 m 쯤의 비스듬한 길 — 칸(2.5 m)으로 바꾸면 대각선으로만 이어져 «못 가는 길»이 됐다
        double ang = deg * Math.PI / 180, ux = Math.Cos(ang), uy = Math.Sin(ang), nx = -uy, ny = ux, h = width / 2;
        var road = new RoadArea { Rings = { new List<P2> { new(-nx * h, -ny * h), new(ux * 150 - nx * h, uy * 150 - ny * h), new(ux * 150 + nx * h, uy * 150 + ny * h), new(nx * h, ny * h) } } };
        var net = new RawNet();
        net.Pipes.Add(P(200, (nx * 40, ny * 40), (-nx * 40, -ny * 40)));          // 길 어귀(원점)를 가로지르는 배수관
        net.RoadAreas.Add(road);
        net.Meters.Add(new RawMeter { At = new P2(ux * 140 + nx * 6, uy * 140 + ny * 6), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.True(l.ByRoad, string.Join(" · ", r.Notes));
        // 길을 따라감 = 모든 꼭짓점(계량기 빼고)이 길 중심선에서 폭 안
        foreach (var v in l.Path.Skip(1)) Assert.True(Math.Abs(v.X * nx + v.Y * ny) <= h + 2.0, $"길 밖 ({v.X:0.0}, {v.Y:0.0})");
        Assert.DoesNotContain(r.Notes, n => n.Contains("도로로 못 이어") || n.Contains("외딴"));
    }

    [Fact]
    public void 좁은_길을_따라_오고_거쳐가는_수용가는_직각으로_붙는다()
    {
        // [JACK 1211 스샷(빨간 선으로 그린 것)] 큰길의 배수관 → 좁은 길(폭 3 m · 비스듬)을 따라 옴 → 길가 수용가 H 는 짧은 가지로 ·
        //   길에서 먼 수용가 P 는 H 의 선 쪽으로 곧게 오되 H 를 꼭짓점으로 지나지 않음 · 길 끝 너머의 수용가 E 도 길을 따라
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, -50), (0, 50)));
        net.RoadAreas.Add(Rect(-5, -50, 5, 50));
        double ex = 200, ey = -60, len = Math.Sqrt(ex * ex + ey * ey), ux = ex / len, uy = ey / len, nx = -uy, ny = ux, hw = 1.5;
        net.RoadAreas.Add(new RoadArea { Rings = { new List<P2> { new(-nx * hw, -ny * hw), new(ex - nx * hw, ey - ny * hw), new(ex + nx * hw, ey + ny * hw), new(nx * hw, ny * hw) } } });
        P2 On(double along, double off) => new(ux * along + nx * off, uy * along + ny * off);
        var h = On(150, 7); var far = On(165, 110); var end = On(212, -6);
        net.Meters.Add(new RawMeter { At = h, Demand = 1 });
        net.Meters.Add(new RawMeter { At = far, Demand = 1 });
        net.Meters.Add(new RawMeter { At = end, Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(3, r.Links.Count);
        Assert.All(r.Links, l => Assert.Equal(0, l.Pipe));
        double Off(P2 v) => v.X * nx + v.Y * ny;      // 길 중심선에서 떨어진 거리(부호)
        double Along(P2 v) => v.X * ux + v.Y * uy;
        // 셋 다 좁은 길을 따라 큰길까지: 길 위(중심선 ±3.5 m)의 꼭짓점이 길의 앞쪽(20 m 안)과 뒤쪽(120 m 밖)에 모두 있음
        foreach (var l in r.Links)
        {
            var onRoad = l.Path.Where(v => Math.Abs(Off(v)) <= 3.5 && Along(v) > 6 && Along(v) < 201).ToList();
            Assert.True(onRoad.Any(v => Along(v) < 30) && onRoad.Any(v => Along(v) > 120), $"계량기 {l.Meter}: 길을 안 따름 — " + string.Join(" ", l.Path.Select(v => $"({Along(v):0},{Off(v):0})")));
        }
        // 거쳐가는 수용가 H 는 어느 이어진 선의 가운데 꼭짓점도 아님
        foreach (var pl in NetRepair.ServicePolys(r.Links))
            for (int k = 1; k + 1 < pl.Count; k++) Assert.False(RawPipe.DistPublic(pl[k], h) < 0.02, "거쳐가는 수용가가 선의 가운데 꼭짓점");
    }

    [Fact]
    public void 외딴_계량기는_삼백_미터_안의_가장_가까운_선에_붙는다()
    {
        // [JACK 1211 스샷 «안 들어간 수용가»] 길 60 m · 배수관 100 m 밖의 계량기 — 전에는 못 붙임
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.RoadAreas.Add(Rect(0, -10, 200, 10));
        net.Meters.Add(new RawMeter { At = new P2(100, 250), Demand = 1 });
        net.Meters.Add(new RawMeter { At = new P2(100, 700), Demand = 1 });      // 배수관 · 앞 계량기의 선 모두 300 m 밖 — 그대로 못 붙임
        var r = ServiceTree.Build(net, new RepairOptions());
        var l = Assert.Single(r.Links);
        Assert.Equal(0, l.Meter);
        Assert.Contains(r.Notes, n => n.Contains("외딴 계량기 1개"));
        Assert.Contains(r.Notes, n => n.Contains("1개는 못 붙임"));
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
        Assert.True(l.Path.Count <= 16, $"꺾인 점 {l.Path.Count}개");      // [1211] 꺾인 자리를 둥글게 깎아 점이 조금 늘었다(모서리마다 최대 4점) — 계단이면 수십 개                 // 계단이면 수십 개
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

    private static bool Crosses(P2 p0, P2 p1, P2 a, P2 b, double eps = 1e-3)
    {
        double rx = p1.X - p0.X, ry = p1.Y - p0.Y, sx = b.X - a.X, sy = b.Y - a.Y, den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-12) return false;
        double u = ((a.X - p0.X) * sy - (a.Y - p0.Y) * sx) / den, v = ((a.X - p0.X) * ry - (a.Y - p0.Y) * rx) / den;
        double lu = Math.Sqrt(rx * rx + ry * ry), lv = Math.Sqrt(sx * sx + sy * sy);
        return u * lu > eps && (1 - u) * lu > eps && v * lv > eps && (1 - v) * lv > eps;      // 두 토막 모두의 속에서 만남(끝에서 닿는 것은 가지)
    }

    /// <summary>[JACK 1211] 흩어진 계량기 — 급수관끼리 가로지르지 않고 · 배수관을 가로질러 건너가지 않는다(길이 있을 때 · 없을 때).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]      // [JACK 1214] 도로 경계를 못 받은 날 — 중심선만
    public void 급수관은_서로_가로지르지_않고_배수관을_건너가지_않는다(int mode)
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (300, 0)));
        net.Pipes.Add(P(100, (150, 0), (150, 200)));
        bool roads = mode == 1;
        if (mode == 2) { net.Roads.Add(new RoadLine { Pts = new() { new P2(0, 0), new P2(300, 0) }, Width = 12 }); net.Roads.Add(new RoadLine { Pts = new() { new P2(150, 0), new P2(150, 200) }, Width = 8 }); net.Roads.Add(new RoadLine { Pts = new() { new P2(42, 0), new P2(42, 98), new P2(150, 98) }, Width = 4 }); }
        if (roads) { net.RoadAreas.Add(Rect(0, -6, 300, 6)); net.RoadAreas.Add(Rect(146, 6, 154, 200)); net.RoadAreas.Add(Rect(40, 6, 44, 150)); net.RoadAreas.Add(Rect(44, 96, 146, 100)); }
        uint seed = 12345;
        double Rnd() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216.0; }
        for (int k = 0; k < 120; k++) net.Meters.Add(new RawMeter { At = new P2(5 + Rnd() * 290, 8 + Rnd() * 85), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.True(r.Links.Count >= 100, $"붙은 계량기 {r.Links.Count}");
        var polys = NetRepair.ServicePolys(r.Links);
        var segs = polys.SelectMany((q, id) => Enumerable.Range(0, q.Count - 1).Select(k => (A: q[k], B: q[k + 1], Id: id))).ToList();
        for (int i = 0; i < segs.Count; i++)
            for (int j = i + 1; j < segs.Count; j++)
                Assert.False(Crosses(segs[i].A, segs[i].B, segs[j].A, segs[j].B), $"가로지름 {segs[i].A.X:0.0},{segs[i].A.Y:0.0} ~ {segs[i].B.X:0.0},{segs[i].B.Y:0.0} × {segs[j].A.X:0.0},{segs[j].A.Y:0.0} ~ {segs[j].B.X:0.0},{segs[j].B.Y:0.0}");
        foreach (var sg in segs)
            foreach (var mp in net.Pipes)
                for (int k = 0; k + 1 < mp.Pts.Count; k++)
                    Assert.False(Crosses(sg.A, sg.B, mp.Pts[k], mp.Pts[k + 1]), $"배수관을 건넘 {sg.A.X:0.0},{sg.A.Y:0.0} ~ {sg.B.X:0.0},{sg.B.Y:0.0}");
    }

    /// <summary>[JACK 1214 스샷] 길 자료가 없을 때(도로 받기 실패) — 한데 모인 계량기들이 저마다 배수관까지 긴 선을 긋지 않는다(다발 금지).</summary>
    [Theory]
    [InlineData(100, 5)]
    [InlineData(150, 12)]
    [InlineData(40, 4)]
    public void 길이_없어도_모인_계량기는_다발로_긋지_않는다(double far, double gap)
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (400, 0)));
        for (int i = 0; i < 4; i++) { net.Meters.Add(new RawMeter { At = new P2(200 + gap * i, -far - gap * 0.6 * i), Demand = 1 }); net.Meters.Add(new RawMeter { At = new P2(200 + gap * i + gap * 0.8, -far - gap * 0.6 * i - gap), Demand = 1 }); }
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(8, r.Links.Count);
        var polys = NetRepair.ServicePolys(r.Links);
        double sum = polys.Sum(q => Len(q));
        Assert.True(r.Taps.Count <= 2, $"배수관에 붙은 자리 {r.Taps.Count}");
        Assert.True(sum < far * 2.2 + gap * 16, $"길이 합 {sum:0}");
    }

    /// <summary>[JACK 1211] 급수관 = 이어진 선 — 긴 길부터 한 줄 · 선 수는 계량기 수를 넘지 않고 · 길이의 합은 토막으로 셀 때와 같다.</summary>
    [Fact]
    public void 급수관은_이어진_선으로_묶인다()
    {
        var net = Alley();
        foreach (var (x, y) in new[] { (92.0, 30.0), (108.0, 60.0), (92.0, 90.0), (108.0, 110.0) }) net.Meters.Add(new RawMeter { At = new P2(x, y), Demand = 1 });
        var r = ServiceTree.Build(net, new RepairOptions());
        var polys = NetRepair.ServicePolys(r.Links);
        var (trunks, stubs) = NetRepair.ServiceLines(r.Links);
        Assert.True(polys.Count <= 4, $"선 {polys.Count}개");
        Assert.Equal(trunks.Concat(stubs).Sum(t => RawPipe.DistPublic(t.A, t.B)), polys.Sum(q => Len(q)), 3);
        Assert.Equal(r.Links.Max(l => Len(l.Path)), polys.Max(q => Len(q)), 3);      // 가장 긴 길이 한 줄
    }

    /// <summary>[JACK 1211 스샷] 먼저 놓인 인입선을 가로지르게 되는 인입선은 만난 자리에서 멈춰 거기에 붙는다(가지) — 건너가지 않는다.</summary>
    [Fact]
    public void 먼저_놓인_인입선을_만나면_거기에_붙는다()
    {
        // 건물(가로로 긴 네모) 때문에 A 의 인입선이 건물을 돌아 비스듬히 내려온다 → B 의 곧은 인입선이 그 선과 만나게 됨
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Buildings.Add(Rect(60, 20, 140, 30));
        net.Meters.Add(new RawMeter { At = new P2(100, 45), Demand = 1 });      // A — 건물 뒤(돌아감)
        net.Meters.Add(new RawMeter { At = new P2(150, 38), Demand = 1 });      // B
        net.Meters.Add(new RawMeter { At = new P2(50, 38), Demand = 1 });       // C
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(3, r.Links.Count);
        var polys = NetRepair.ServicePolys(r.Links);
        var segs = polys.SelectMany(q => Enumerable.Range(0, q.Count - 1).Select(k => (A: q[k], B: q[k + 1]))).ToList();
        for (int i = 0; i < segs.Count; i++)
            for (int j = i + 1; j < segs.Count; j++)
                Assert.False(Crosses(segs[i].A, segs[i].B, segs[j].A, segs[j].B), "가로지름");
    }

    /// <summary>[JACK 1211] 같은 배수관의 가까운 자리(3 m 안)에 닿는 인입선들은 한 분기점으로 모인다 — 배수관 양쪽의 계량기.</summary>
    [Fact]
    public void 가까운_자리에_닿는_인입선은_한_분기점으로_모인다()
    {
        var net = new RawNet();
        net.Pipes.Add(P(200, (0, 0), (200, 0)));
        net.Meters.Add(new RawMeter { At = new P2(100, 8), Demand = 1 });      // 위쪽
        net.Meters.Add(new RawMeter { At = new P2(101.5, -7), Demand = 1 });   // 아래쪽 — 닿을 자리가 1.5 m 옆
        net.Meters.Add(new RawMeter { At = new P2(120, 6), Demand = 1 });      // 20 m 떨어진 것은 따로
        var r = ServiceTree.Build(net, new RepairOptions());
        Assert.Equal(3, r.Links.Count);
        Assert.Equal(2, r.Taps.Count);
        Assert.Contains(r.Taps, t => t.Meters == 2);
    }
}
