using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class HydroTests
{
    /// <summary>배수지 하나 · 절점 셋 · 관 넷(고리 하나) — 수요 합 8 L/s.</summary>
    private static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 100 });
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 50 });
        n.Nodes.Add(new HydroNode { Id = "J2", Elev = 45, Demand = 5 });
        n.Nodes.Add(new HydroNode { Id = "J3", Elev = 40, Demand = 3 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 500, DiaMm = 300 });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 400, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P3", From = "J2", To = "J3", Length = 300, DiaMm = 150 });
        n.Pipes.Add(new HydroPipe { Id = "P4", From = "J1", To = "J3", Length = 600, DiaMm = 150 });
        return n;
    }

    [Fact]
    public void 검사는_끊긴_관망과_빠진_값을_잡는다()
    {
        Assert.Empty(Net().Validate());
        var a = Net(); a.Nodes.Add(new HydroNode { Id = "J9", Elev = 30, Demand = 1 });
        Assert.Contains(a.Validate(), i => i.Fatal && i.Where == "J9" && i.Text.Contains("이어지지"));
        var b = Net(); b.Nodes.RemoveAll(q => q.Kind == HydroNodeKind.Reservoir); b.Pipes.RemoveAll(q => q.From == "R1");
        Assert.Contains(b.Validate(), i => i.Fatal && i.Text.Contains("배수지"));
        var c = Net(); c.Pipes[1].DiaMm = 0; c.Pipes[2].To = "없음"; c.Pipes.Add(new HydroPipe { Id = "P1", From = "J1", To = "J2", Length = 10, DiaMm = 100 });
        var ci = c.Validate();
        Assert.Contains(ci, i => i.Where == "P2" && i.Text.Contains("관경"));
        Assert.Contains(ci, i => i.Where == "P3" && i.Text.Contains("끝 절점"));
        Assert.Contains(ci, i => i.Where == "P1" && i.Text.Contains("겹침"));
        var d = Net(); d.Nodes.Add(new HydroNode { Id = "한글 이름", Elev = 1 });
        Assert.Contains(d.Validate(), i => i.Fatal && i.Text.Contains("EPANET"));
    }

    [Fact]
    public void INP_는_절점_배수지_관을_단위와_함께_쓴다()
    {
        string inp = Net().ToInp();
        Assert.Contains("[JUNCTIONS]", inp);
        Assert.Contains("J2\t45\t5", inp);
        Assert.Contains("R1\t100", inp);
        Assert.Contains("P2\tJ1\tJ2\t400\t200\t110\t0\tOpen", inp);
        Assert.Contains("Units\tLPS", inp);
        Assert.Contains("Headloss\tH-W", inp);
        Assert.EndsWith("[END]", inp.TrimEnd());
    }

    [Fact]
    public void 판정은_압력과_유속을_기준과_견준다()
    {
        var net = Net();
        var res = HydroResult.Parse("N\tJ1\t99.9\t49.9\t0\nN\tJ2\t99.8\t10.0\t5\nN\tJ3\t99.8\t80.0\t3\nN\tR1\t100\t0\t-8\nL\tP1\t8\t0.11\t0.04\nL\tP2\t5.75\t3.5\t0.13\nL\tP3\t0.75\t0.04\t9\nL\tP4\t-2.25\t-0.13\t0.14\nOK\t1\n");
        Assert.True(res.Ok);
        var v = new HydroCriteria { MinPressure = 15, MaxPressure = 70, MaxVelocity = 3, MaxGradient = 10 }.Judge(net, res);
        Assert.True(v.Single(q => q.Id == "J1").Ok);
        Assert.Contains("최소", v.Single(q => q.Id == "J2").Why);
        Assert.Contains("최대", v.Single(q => q.Id == "J3").Why);
        Assert.Contains("유속", v.Single(q => q.Id == "P2").Why);
        Assert.Contains("동수경사", v.Single(q => q.Id == "P3").Why);           // 9 m / 300 m = 30 m/km
        Assert.True(v.Single(q => q.Id == "P4").Ok);                             // 거꾸로 흐르는 관도 크기로 본다
        Assert.False(HydroResult.Parse("E\tEPANET 110 cannot solve\n").Ok);
    }

    /// <summary>
    /// 실제 EPANET 으로 푼다 — 도우미(DH.Pipe.Epanet.exe · 32비트)와 epanet2.dll 이 빌드돼 있을 때만.
    /// (epanet2.dll 은 저장소에 없다 — 참고자료 폴더가 없는 PC 에서는 이 시험이 아무것도 안 본다.)
    /// </summary>
    [Fact]
    public void EPANET_으로_풀면_유량_합이_수요와_맞고_압력이_수두에서_표고를_뺀_값이다()
    {
        string dir = AppContext.BaseDirectory;
        string? exe = null;
        for (int up = 0; up < 8 && exe == null; up++)
        {
            string p = Path.Combine(dir, "DH.Pipe.Epanet", "bin", "Release", "net48", "DH.Pipe.Epanet.exe");
            if (File.Exists(p) && File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "epanet2.dll"))) exe = p;
            dir = Path.GetDirectoryName(dir) ?? dir;
        }
        if (exe == null) return;
        var net = Net();
        string work = Path.Combine(Path.GetTempPath(), "dhpipe-hydro-test");
        var res = HydroRunner.Run(net, exe, work);
        Assert.True(res.Ok, res.Error);
        Assert.Equal(8.0, res.Pipes["P1"].Flow, 2);                                              // 배수지에서 나가는 물 = 수요 합
        Assert.Equal(5.0, res.Pipes["P2"].Flow - res.Pipes["P3"].Flow, 2);                       // J2 의 물 수지
        Assert.Equal(3.0, res.Pipes["P3"].Flow + res.Pipes["P4"].Flow, 2);                       // J3
        foreach (var n in net.Nodes.Where(q => q.Kind == HydroNodeKind.Junction))
            Assert.Equal(res.Nodes[n.Id].Head - n.Elev, res.Nodes[n.Id].Pressure, 2);
        Assert.True(res.Nodes["J3"].Head < res.Nodes["J1"].Head && res.Nodes["J1"].Head < 100);
        Assert.All(new HydroCriteria().Judge(net, res).Where(q => q.IsPipe), q => Assert.True(q.Ok, q.Why));
        // 끊긴 관망은 도우미를 띄우기 전에 막는다
        net.Nodes.Add(new HydroNode { Id = "J9", Elev = 1, Demand = 1 });
        Assert.Contains("입력 오류", HydroRunner.Run(net, exe, work).Error);
    }
}
