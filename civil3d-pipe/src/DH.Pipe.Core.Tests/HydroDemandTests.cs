using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>절점 수요 범주(HydroNode.Demands) — INP [DEMANDS] 쓰기 · ASCII 이름 · 없는 패턴 · 합 보존(JACK 1208 «수요 카테고리 셋 + 패턴 둘»).</summary>
public class HydroDemandTests
{
    private static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 10, Demand = 2, X = 100 });
        n.Nodes.Add(new HydroNode { Id = "J2", Elev = 12, Demand = 3, X = 200 });
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 50 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 100, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 100, DiaMm = 150 });
        return n;
    }

    /// <summary>INP 의 한 묶음 줄들(머리 다음부터 빈 줄 · 다음 머리 전까지).</summary>
    private static List<string> Sec(string inp, string head)
    {
        var lines = inp.Replace("\r", "").Split('\n');
        int i = Array.IndexOf(lines, head);
        var res = new List<string>();
        if (i < 0) return res;
        for (int k = i + 1; k < lines.Length && lines[k].Length > 0 && !lines[k].StartsWith("["); k++) res.Add(lines[k]);
        return res;
    }

    [Fact]
    public void 범주가_없으면_DEMANDS_를_안_쓰고_전과_같다()
    {
        string inp = Net().ToInp();
        Assert.DoesNotContain("[DEMANDS]", inp);
        Assert.Equal(new[] { "J1\t10\t2", "J2\t12\t3" }, Sec(inp, "[JUNCTIONS]"));
        Assert.Empty(Sec(inp, "[PATTERNS]"));
    }

    [Fact]
    public void 범주가_있으면_DEMANDS_에_범주마다_한_줄_이름은_ASCII()
    {
        var net = Net();
        net.Patterns.Add(new HydroPattern { Id = "USE", Mult = new() { 0.8, 1.2 } });
        net.Nodes[0].Demands = new()
        {
            new HydroDemand(2, "USE", "사용량"),
            new HydroDemand(0.5, "누수량", "배경누수"),
            new HydroDemand(0.25, "LEAK", HydroDemand.Burst),
        };
        string inp = net.ToInp();
        // [JUNCTIONS] 에는 첫 줄(EPANET 이 저장하는 꼴) · [DEMANDS] 가 그것을 갈음
        Assert.Equal("J1\t10\t2\tUSE", Sec(inp, "[JUNCTIONS]")[0]);
        Assert.Equal("J2\t12\t3", Sec(inp, "[JUNCTIONS]")[1]);
        Assert.Equal(new[] { "J1\t2\tUSE\t;USE", "J1\t0.5\tLEAK\t;BGLEAK", "J1\t0.25\tLEAK\t;BURST" }, Sec(inp, "[DEMANDS]"));
        // 모델에 없는 LEAK 은 곱수 1 로 함께 씀(한 번만) · 관망의 패턴 목록은 그대로
        var pats = Sec(inp, "[PATTERNS]");
        Assert.Equal(new[] { "USE\t0.8\t1.2", "LEAK\t1" }, pats);
        Assert.Single(net.Patterns);
        // 한글 이름은 쓰지 않음
        Assert.DoesNotContain(Sec(inp, "[DEMANDS]"), l => l.Any(c => c > 127));
    }

    [Fact]
    public void 흐름_단위로_바꿔_쓴다()
    {
        var net = Net();
        net.Options.FlowUnits = "CMD";
        net.Nodes[0].Demands = new() { new HydroDemand(1, "", HydroDemand.Use), new HydroDemand(0.5, "", HydroDemand.BgLeak) };
        string inp = net.ToInp();
        Assert.Equal(new[] { "J1\t86.4\t\t;USE", "J1\t43.2\t\t;BGLEAK" }, Sec(inp, "[DEMANDS]"));
        Assert.Equal("J1\t10\t86.4", Sec(inp, "[JUNCTIONS]")[0]);
        Assert.Empty(Sec(inp, "[PATTERNS]"));                // 패턴이 빈 줄은 기본 패턴 — 더할 것 없음
    }

    [Fact]
    public void 다시_읽으면_수요_합과_범주_수가_보존된다()
    {
        var net = Net();
        net.Nodes[0].Demands = new() { new HydroDemand(2, "USE", HydroDemand.Use), new HydroDemand(0.4, "LEAK", HydroDemand.BgLeak), new HydroDemand(1.6, "LEAK", HydroDemand.Burst) };
        string inp = net.ToInp();
        var d = EpaDockInp.Read(inp);                       // 도킹 받기: [DEMANDS] 가 [JUNCTIONS] 를 갈음 → 합
        Assert.Equal(4.0, d.Junctions["J1"].Demand, 9);
        Assert.Equal(3.0, d.Junctions["J2"].Demand, 9);
        Assert.Contains("J1", d.MultiDemand);
        var f = EpaNetBridge.ReadInp(inp);                  // .net 쪽: 범주 셋
        Assert.Equal(3, f.Junctions.Single(j => j.Id == "J1").Demands.Count);
    }

    [Fact]
    public void 수요가_범주에만_있어도_모두_0_알림이_안_난다()
    {
        var net = Net();
        foreach (var n in net.Nodes) n.Demand = 0;
        Assert.Contains(net.Validate(), i => i.Text.StartsWith("수요량이 모두 0"));
        net.Nodes[1].Demands = new() { new HydroDemand(0, "", HydroDemand.Use), new HydroDemand(0.3, "", HydroDemand.Burst) };
        Assert.DoesNotContain(net.Validate(), i => i.Text.StartsWith("수요량이 모두 0"));
    }

    [Fact]
    public void INP_이름은_ASCII_로()
    {
        Assert.Equal("USE", HydroDemand.InpName("사용량"));
        Assert.Equal("BGLEAK", HydroDemand.InpName("배경누수량"));
        Assert.Equal("BURST", HydroDemand.InpName("파손누수량"));
        Assert.Equal("LEAK", HydroDemand.InpName("누수량"));
        Assert.Equal("A_B", HydroDemand.InpName("A B"));
        Assert.Equal("__1", HydroDemand.InpName("신현1"));
        Assert.Equal("", HydroDemand.InpName("신현"));
        Assert.Equal(31, HydroDemand.InpName(new string('x', 40)).Length);
    }
}
