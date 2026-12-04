using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>급수원 추적(Shift + 휠) — 흐름 방향으로 한 단씩.</summary>
public class HydroTraceTests
{
    //  R1 ─P1→ A ─P2→ B ─P3→ C        (P4 = A ↔ D 고리 · P5 = D → C)
    //                  │
    //                  P6 (닫힘) ─ E
    private static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir });
        foreach (string id in new[] { "A", "B", "C", "D", "E" }) n.Nodes.Add(new HydroNode { Id = id });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "A" });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "A", To = "B" });
        n.Pipes.Add(new HydroPipe { Id = "P3", From = "B", To = "C" });
        n.Pipes.Add(new HydroPipe { Id = "P4", From = "D", To = "A" });      // 유량이 음수 = A → D
        n.Pipes.Add(new HydroPipe { Id = "P5", From = "D", To = "C" });
        n.Pipes.Add(new HydroPipe { Id = "P6", From = "B", To = "E", Status = "Closed" });
        return n;
    }

    private static readonly Dictionary<string, double> Flow = new()
    {
        ["P1"] = 10, ["P2"] = 6, ["P3"] = 6, ["P4"] = -4, ["P5"] = 4, ["P6"] = 0,
    };

    [Fact]
    public void 상류는_한_단씩_배수지까지()
    {
        var w = HydroTrace.Start(Net(), "C", up: true, Flow);
        Assert.Equal(2, HydroTrace.Step(w));                       // C 로 들어오는 P3 · P5
        Assert.Equal(new[] { "P3", "P5" }, w.Pipes.OrderBy(x => x));
        HydroTrace.Step(w);                                         // B ← P2 · D ← P4
        Assert.Contains("P2", w.Pipes); Assert.Contains("P4", w.Pipes);
        HydroTrace.Step(w);                                         // A ← P1 (R1 = 급수원)
        Assert.Contains("P1", w.Pipes);
        Assert.Equal(new[] { "R1" }, w.Sources);
        Assert.True(w.Done);
        Assert.DoesNotContain("P6", w.Pipes);                       // 흐름 0(닫힘)은 안 건넘
    }

    [Fact]
    public void 하류는_물이_나가는_관만()
    {
        var w = HydroTrace.Start(Net(), "A", up: false, Flow);
        HydroTrace.Run(w);
        Assert.Equal(new[] { "P2", "P3", "P4", "P5" }, w.Pipes.OrderBy(x => x));
        Assert.DoesNotContain("P1", w.Pipes);                       // 배수지 쪽(상류)은 안 감
        Assert.Empty(w.Sources);
    }

    [Fact]
    public void 해석_전에는_급수원_거리로()
    {
        var w = HydroTrace.Start(Net(), "B", up: true, null);
        Assert.False(w.ByFlow);
        HydroTrace.Run(w);
        Assert.Equal(new[] { "P1", "P2" }, w.Pipes.OrderBy(x => x));
        Assert.Equal(new[] { "R1" }, w.Sources);
        var down = HydroTrace.Start(Net(), "B", up: false, null);
        HydroTrace.Run(down);
        Assert.Contains("P3", down.Pipes);
        Assert.DoesNotContain("P6", down.Pipes);                    // 닫힌 관은 안 건넘
    }

    [Fact]
    public void 배수지에서_상류는_갈_곳_없음()
    {
        var w = HydroTrace.Start(Net(), "R1", up: true, Flow);
        Assert.Equal(0, HydroTrace.Step(w));
        Assert.True(w.Done);
        Assert.Empty(w.Pipes);
    }
}
