using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>1203 검토에서 나온 것들 — 이름 · 수요 범주 · 곡선 종류 · 탱크 넘침 · 밸브 부손실 · 이름의 «_».</summary>
public class EpaReviewFixTests
{
    [Fact]
    public void 못_쓰는_이름은_고쳐서_쓰고_겹치면_번호()
    {
        var used = new HashSet<string>();
        Assert.Equal("A.1", HydroNames.Safe("A.1", used));              // 점 · 기호는 EPANET 이 받는다
        Assert.Equal("배수지1", HydroNames.Safe("배수지1", used));       // 한글 이름은 그대로(EPANET 과 같은 글자표로 센다)
        Assert.True(System.Text.Encoding.GetEncoding(949).GetByteCount(HydroNames.Safe(new string('가', 20), used)) <= 31);      // 31 «바이트»로 자름
        Assert.Equal("a_b", HydroNames.Safe("a b", used));
        Assert.Equal("a_b_2", HydroNames.Safe("a;b", used));            // 겹치면 번호
        Assert.True(HydroNames.Valid("N-1.5#A")); Assert.False(HydroNames.Valid("a b")); Assert.False(HydroNames.Valid("a;b"));
        Assert.Equal(31, HydroNames.Safe(new string('x', 40), used).Length);
    }

    private const string Inp = @"[JUNCTIONS]
J1 10 5
J2 12 0
[RESERVOIRS]
R1 50
[TANKS]
T1 40 5 0 10 20 0 VC YES
T2 40 5 0 10 20 0 * YES
[PIPES]
P1 R1 J1 100 200 100 0 Open
P2 J1 J2 100 150 100 0 Open
P3 J2 T1 50 150 100 0 Open
P4 J2 T2 50 150 100 0 Open
[PUMPS]
PU1 R1 J2 HEAD HC
[VALVES]
V1 J1 J2 150 GPV GC 0
[DEMANDS]
J1 3 PAT1
J1 4
[CURVES]
HC 10 30
VC 0 0
VC 10 3000
GC 5 2
EC 10 70
[ENERGY]
Pump PU1 Efficiency EC
Global Price 0.1
[MIXING]
T1 2COMP 0.3
[COORDINATES]
J1 100 0
J2 200 0
R1 0 0
T1 250 0
T2 250 50
[OPTIONS]
Units LPS
";

    [Fact]
    public void INP_의_수요_범주_곡선_종류_탱크_넘침_에너지_섞임()
    {
        var f = EpaNetBridge.ReadInp(Inp);
        var j1 = f.Junctions.Single(n => n.Id == "J1");
        Assert.Equal(2, j1.Demands.Count); Assert.Equal("3", j1.Data[3]);       // [DEMANDS] 가 [JUNCTIONS] 의 5 를 갈음
        Assert.Equal("VOLUME", f.Curves.Single(c => c.Id == "VC").Type);
        Assert.Equal("EFFICIENCY", f.Curves.Single(c => c.Id == "EC").Type);
        Assert.Equal("HEADLOSS", f.Curves.Single(c => c.Id == "GC").Type);
        Assert.Equal("PUMP", f.Curves.Single(c => c.Id == "HC").Type);
        Assert.Equal("Yes", f.Tanks.Single(t => t.Id == "T1").Data[16]); Assert.Equal("VC", f.Tanks.Single(t => t.Id == "T1").Data[8]);
        Assert.Equal("", f.Tanks.Single(t => t.Id == "T2").Data[8]); Assert.Equal("Yes", f.Tanks.Single(t => t.Id == "T2").Data[16]);
        Assert.Equal("2Comp", f.Tanks.Single(t => t.Id == "T1").Data[9]); Assert.Equal("0.3", f.Tanks.Single(t => t.Id == "T1").Data[10]);
        Assert.Equal("EC", f.Pumps[0].Data[7]); Assert.Equal("0.1", f.Options[33]);
        var im = EpaNetBridge.ToImport(f);
        Assert.Equal(7, im.Junctions.Single(q => q.Id == "J1").Demand, 9);      // 범주 합계 3 + 4
        Assert.Contains(im.Notes, n => n.Contains("수요 범주"));
        Assert.Equal("Yes", im.Sources.First(q => q.Tank).Props["Overflow"]);
    }

    [Fact]
    public void 탱크_넘침은_INP_에_YES_로_나가고_밸브의_부손실은_넣은_값을_따른다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "T1", Kind = HydroNodeKind.Reservoir, Tank = true, Head = 45, Props = new() { ["Elev"] = "40", ["InitLevel"] = "5", ["MaxLevel"] = "10", ["Diameter"] = "20", ["Overflow"] = "Yes" } });
        net.Nodes.Add(new HydroNode { Id = "J1", X = 100, Elev = 10, Demand = 1 });
        net.Nodes.Add(new HydroNode { Id = "J2", X = 100.1, Elev = 10 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "T1", To = "J1", Length = 100, DiaMm = 200, Rough = 100 });
        net.Pipes.Add(new HydroPipe { Id = "V1", From = "J1", To = "J2", DiaMm = 200, Kind = "Valve", Props = new() { ["Type"] = "TCV", ["Setting"] = "0" } });
        var edits = new HydroEdits();
        edits.Pipes["V1"] = new HydroEdits.PipeEdit { Loss = 2.5 };
        edits.Apply(net);
        Assert.Equal(2.5, net.Pipes[1].Loss, 9);
        string inp = net.ToInp();
        Assert.Contains("\t*\tYES", inp);
        Assert.Contains("TCV\t0\t2.5", inp);
    }

    [Fact]
    public void 이름의_밑줄_물려받기는_안쪽_이름일_때만()
    {
        var e = new HydroEdits();
        e.Pipes["MAIN"] = new HydroEdits.PipeEdit { Status = "Closed" };
        Assert.NotNull(e.Pipe("MAIN_2"));           // 안쪽 이름(나뉜 토막)일 때의 옛 동작
        e.Inherit = false;
        Assert.Null(e.Pipe("MAIN_2"));              // 파일에서 온 이름 «MAIN_2»는 MAIN 과 다른 관
        Assert.NotNull(e.Pipe("MAIN"));
    }

    [Fact]
    public void 같은_자리의_절점은_떼어_놓고_좌표가_없으면_거절()
    {
        var f = new EpaNetFile();
        f.Junctions.Add(new EpaNetFile.Node { Id = "A", X = 10, Y = 10 });
        f.Junctions.Add(new EpaNetFile.Node { Id = "B", X = 10, Y = 10 });
        f.Reservoirs.Add(new EpaNetFile.Node { Id = "R", X = 0, Y = 0 });
        f.Pipes.Add(new EpaNetFile.Link { Id = "1", Node1 = "A", Node2 = "B" });
        var im = EpaNetBridge.ToImport(f);
        Assert.NotEqual(im.Pipes[0].Pts[0], im.Pipes[0].Pts[^1]);
        Assert.Contains(im.Notes, n => n.Contains("겹친 절점"));
        var g = new EpaNetFile();
        g.Junctions.Add(new EpaNetFile.Node { Id = "A" }); g.Junctions.Add(new EpaNetFile.Node { Id = "B" });
        Assert.Throws<System.IO.InvalidDataException>(() => EpaNetBridge.ToImport(g));
    }
}
