using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class HydroNamesTests
{
    private static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "N7", Kind = HydroNodeKind.Reservoir });
        n.Nodes.Add(new HydroNode { Id = "N3" });
        n.Nodes.Add(new HydroNode { Id = "N9" });
        n.Pipes.Add(new HydroPipe { Id = "P4", From = "N7", To = "N3" });
        n.Pipes.Add(new HydroPipe { Id = "P5", From = "N3", To = "N9", Kind = "Valve" });
        return n;
    }

    [Fact]
    public void 옛_자료는_안쪽_이름_그대로()
    {
        var net = Net();
        new HydroNames().Apply(net);
        Assert.Equal(new[] { "N7", "N3", "N9" }, net.Nodes.Select(n => n.Id));
        Assert.Equal("N7", net.Pipes[0].From);
    }

    [Fact]
    public void EPANET_식은_다음_번호_그리고_다시_만들어도_같은_이름()
    {
        var names = new HydroNames { Epanet = true };
        var net = Net();
        names.Apply(net);
        Assert.Equal(new[] { "1", "2", "3" }, net.Nodes.Select(n => n.Id));        // 절점류는 한 줄로 번호
        Assert.Equal(new[] { "1", "2" }, net.Pipes.Select(p => p.Id));              // 선류는 따로 한 줄
        Assert.Equal("1", net.Pipes[0].From); Assert.Equal("3", net.Pipes[1].To);
        var again = Net();
        names.Apply(again);
        Assert.Equal(net.Nodes.Select(n => n.Id), again.Nodes.Select(n => n.Id));
        Assert.Equal("N3", names.InnerOf("2", node: true));                         // 절점 «2»와 밸브 «2»는 다른 것
        Assert.Equal("P5", names.InnerOf("2", node: false));
    }

    [Fact]
    public void 고친_이름과_머리글()
    {
        var names = new HydroNames { Epanet = true, Prefix = new[] { "J", "R", "T", "P", "PU", "V" }, Increment = 10 };
        names.Set("N3", "A-1");
        var net = Net();
        names.Apply(net);
        Assert.Equal(new[] { "R10", "A-1", "J10" }, net.Nodes.Select(n => n.Id));
        Assert.Equal(new[] { "P10", "V10" }, net.Pipes.Select(p => p.Id));
        Assert.True(HydroNames.Valid("A-1")); Assert.True(HydroNames.Valid("가")); Assert.False(HydroNames.Valid(new string('가', 16))); Assert.False(HydroNames.Valid(""));
    }
}
