using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>EPANET 의 프로젝트 파일(.net) — EPANET 이 깔아 주는 예제 파일(공개 자료)로 읽기 · 다시 쓰기를 확인한다.</summary>
public class EpaNetFileTests
{
    private static byte[] Sample(string name)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string p = Path.Combine(dir, "Data", name), q = Path.Combine(dir, "DH.Pipe.Core.Tests", "Data", name);
            if (File.Exists(p)) return File.ReadAllBytes(p);
            if (File.Exists(q)) return File.ReadAllBytes(q);
            dir = Path.GetDirectoryName(dir) ?? dir;
        }
        throw new FileNotFoundException(name);
    }

    [Fact]
    public void 예제_Net1_을_읽는다()
    {
        var f = EpaNetFile.Read(Sample("net1.net"));
        Assert.Equal(EpaNetFile.Version1, f.Version);
        Assert.Equal(9, f.Junctions.Count); Assert.Single(f.Reservoirs); Assert.Single(f.Tanks);
        Assert.Equal(12, f.Pipes.Count); Assert.Single(f.Pumps); Assert.Empty(f.Valves);
        Assert.Equal("GPM", f.Options[0]);
        Assert.Equal("10", f.Junctions[0].Id);
        Assert.Equal("710", f.Junctions[0].Data[2]);                       // Elevation
        Assert.Equal("10530", f.Pipes[0].Data[2]);                         // Length
        Assert.Equal("9", f.Reservoirs[0].Id);
        Assert.Single(f.Curves); Assert.Single(f.Patterns);
        Assert.Equal(3, f.Labels.Count);
    }

    [Theory]
    [InlineData("net1.net")]
    [InlineData("net3.net")]
    [InlineData("net4.net")]
    public void 읽어서_다시_쓰고_다시_읽으면_같다(string name)
    {
        var a = EpaNetFile.Read(Sample(name));
        var b = EpaNetFile.Read(a.Write());
        Assert.Equal(EpaNetFile.Version2, b.Version);
        Assert.Equal(a.Title, b.Title); Assert.Equal(a.Notes, b.Notes); Assert.Equal(a.Options, b.Options);
        Assert.Equal(a.Junctions.Count, b.Junctions.Count);
        for (int i = 0; i < a.Junctions.Count; i++)
        {
            Assert.Equal(a.Junctions[i].Id, b.Junctions[i].Id);
            Assert.Equal(a.Junctions[i].X, b.Junctions[i].X, 9); Assert.Equal(a.Junctions[i].Y, b.Junctions[i].Y, 9);
            Assert.Equal(a.Junctions[i].Data, b.Junctions[i].Data); Assert.Equal(a.Junctions[i].Demands, b.Junctions[i].Demands);
        }
        foreach (var (la, lb) in new[] { (a.Pipes, b.Pipes), (a.Pumps, b.Pumps), (a.Valves, b.Valves) })
        {
            Assert.Equal(la.Count, lb.Count);
            for (int i = 0; i < la.Count; i++)
            {
                Assert.Equal(la[i].Id, lb[i].Id); Assert.Equal(la[i].Node1, lb[i].Node1); Assert.Equal(la[i].Node2, lb[i].Node2);
                Assert.Equal(la[i].Vertices.Count, lb[i].Vertices.Count); Assert.Equal(la[i].Data, lb[i].Data);
            }
        }
        Assert.Equal(a.Tanks.Count, b.Tanks.Count); Assert.Equal(a.Reservoirs.Count, b.Reservoirs.Count);
        Assert.Equal(a.Curves.Count, b.Curves.Count); Assert.Equal(a.Patterns.Count, b.Patterns.Count);
        Assert.Equal(a.SimpleControls, b.SimpleControls); Assert.Equal(a.Rules, b.Rules);
        Assert.Equal(a.Labels.Count, b.Labels.Count);
        Assert.Equal(a.MapDims, b.MapDims); Assert.Equal(a.MapFlags, b.MapFlags); Assert.Equal(a.MapInts, b.MapInts);
        Assert.Equal(a.Legends, b.Legends); Assert.Equal(a.DefProps, b.DefProps);
        Assert.Equal(a.Footer, b.Footer); Assert.Equal(a.PageNumbers, b.PageNumbers);
    }

    [Fact]
    public void EPANET_2_2_가_쓴_파일은_한_바이트도_다르지_않게_다시_쓴다()
    {
        byte[] src = Sample("net4.net");
        var f = EpaNetFile.Read(src);
        Assert.Equal(EpaNetFile.Version2, f.Version);
        Assert.Equal(src, f.Write());
    }

    [Fact]
    public void 미국_단위_예제를_미터계로_읽는다()
    {
        var im = EpaNetBridge.ToImport(EpaNetFile.Read(Sample("net1.net")));
        Assert.Equal(13, im.Pipes.Count);                                   // 관 12 + 펌프 1
        Assert.Single(im.Pipes, p => p.Kind == "Pump");
        Assert.Equal(2, im.Sources.Count);                                  // 배수지 1 + 탱크 1
        Assert.Equal(9, im.Junctions.Count);
        Assert.Equal("LPS", im.Options.FlowUnits);
        Assert.Equal(710 * 0.3048, im.Junctions[0].Elev, 6);                // ft → m
        Assert.Equal(10530 * 0.3048, im.Pipes[0].Len!.Value, 6);            // ft → m
        Assert.Equal(18 * 25.4, im.Pipes[0].DiaMm, 6);                      // in → mm
        Assert.Equal(150 * 0.0630902, im.Junctions[1].Demand, 6);           // GPM → L/s
        var tank = Assert.Single(im.Sources, q => q.Tank);                 // 탱크: 바닥 850 ft · 처음 수위 120 ft
        Assert.Equal((850 + 120) * 0.3048, tank.Level, 6);
    }

    [Fact]
    public void 우리_관망을_net_으로_쓰고_INP_글도_읽는다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, X = 0, Y = 0, Head = 50 });
        net.Nodes.Add(new HydroNode { Id = "N1", X = 100, Y = 0, Elev = 10, Demand = 5 });
        net.Nodes.Add(new HydroNode { Id = "N2", X = 100.1, Y = 0, Elev = 10 });
        net.Nodes.Add(new HydroNode { Id = "N3", X = 200, Y = 0, Elev = 12, Demand = 2 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "N1", Length = 100, DiaMm = 200, Rough = 100 });
        net.Pipes.Add(new HydroPipe { Id = "P2", From = "N1", To = "N2", DiaMm = 200, Kind = "Valve", Props = new() { ["Type"] = "PRV", ["Setting"] = "20" } });
        net.Pipes.Add(new HydroPipe { Id = "P3", From = "N2", To = "N3", Length = 100, DiaMm = 150, Rough = 110, Status = "CV" });
        // .net: 쓰고 → 읽고 → 우리 쪽으로
        var f = EpaNetFile.Read(EpaNetBridge.FromNet(net, id => id == "P3" ? new[] { new P2(150, 30) } : null, null, "시험").Write());
        Assert.Equal("시험", f.Title);
        Assert.Equal(3, f.Junctions.Count); Assert.Single(f.Reservoirs); Assert.Equal(2, f.Pipes.Count); Assert.Single(f.Valves);
        Assert.Equal("5", f.Junctions[0].Data[3]); Assert.Equal("CV", f.Pipes[1].Data[6]); Assert.Single(f.Pipes[1].Vertices);
        var im = EpaNetBridge.ToImport(f);
        Assert.Equal(3, im.Pipes.Count);
        Assert.Equal(3, im.Pipes[1].Pts.Count);                             // 꺾인 점 하나 포함
        Assert.Equal("Valve", im.Pipes[2].Kind); Assert.Equal("20", im.Pipes[2].Props["Setting"]);
        Assert.Equal(5, im.Junctions[0].Demand, 9);
        // INP 글
        var g = EpaNetBridge.ReadInp(net.ToInp());
        Assert.Equal("LPS", g.Options[0]);
        Assert.Equal(3, g.Junctions.Count); Assert.Equal(2, g.Pipes.Count); Assert.Single(g.Valves);
        Assert.Equal(100.1, g.Junctions[1].X, 6);
        Assert.Equal("PRV", g.Valves[0].Data[3]); Assert.Equal("20", g.Valves[0].Data[4]);
        Assert.Equal("CV", g.Pipes[1].Data[6]);
    }
}
