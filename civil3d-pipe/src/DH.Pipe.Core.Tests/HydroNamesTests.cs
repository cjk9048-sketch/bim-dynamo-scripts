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

    [Fact]
    public void 묵은_짝의_ID_는_새_관이_못_가져간다()
    {
        // ★[검토 1205 보통 3] «P5_1» 이 «1» 을 받은 채 잠시 없어짐(되돌리기 · 자르기) → 새 관 P9 가 빈 «1» 을 받음 → P5_1 이 다시 생기면 둘 다 «1» 이던 것
        var names = new HydroNames { Epanet = true };
        names.Set("P5_1", "1");
        names.Set("N4", "1");
        var net1 = new HydroNet();
        net1.Nodes.Add(new HydroNode { Id = "N1" }); net1.Nodes.Add(new HydroNode { Id = "N2" });
        net1.Pipes.Add(new HydroPipe { Id = "P9", From = "N1", To = "N2" });
        names.Apply(net1);
        Assert.Equal("2", net1.Pipes[0].Id);                            // 묵은 «1»(P5_1)은 비워 둠
        Assert.Equal(new[] { "2", "3" }, net1.Nodes.Select(n => n.Id));  // 절점도 같음(묵은 N4 의 «1»)
        var net2 = new HydroNet();
        net2.Nodes.Add(new HydroNode { Id = "N1" }); net2.Nodes.Add(new HydroNode { Id = "N2" }); net2.Nodes.Add(new HydroNode { Id = "N4" });
        net2.Pipes.Add(new HydroPipe { Id = "P9", From = "N1", To = "N2" });
        net2.Pipes.Add(new HydroPipe { Id = "P5_1", From = "N2", To = "N4" });
        names.Apply(net2);
        Assert.Equal(new[] { "2", "1" }, net2.Pipes.Select(p => p.Id));  // 되살아난 P5_1 은 제 «1» · 겹침 없음
        Assert.Equal(new[] { "2", "3", "1" }, net2.Nodes.Select(n => n.Id));
    }

    [Fact]
    public void 이미_같은_ID_를_받아_둔_두_짝은_뒤의_것이_새_번호()
    {
        // 이 고침 전에 저장된 자료(두 짝이 같은 «1») — 관망에 둘이 함께 있으면 뒤의 것은 새 번호(치명 «관 이름 겹침»으로 막히지 않게)
        var names = new HydroNames { Epanet = true };
        names.Set("P9", "1"); names.Set("P5_1", "1");
        var net = new HydroNet();
        net.Pipes.Add(new HydroPipe { Id = "P9", From = "N1", To = "N2" });
        net.Pipes.Add(new HydroPipe { Id = "P5_1", From = "N2", To = "N3" });
        names.Apply(net);
        Assert.Equal(new[] { "1", "2" }, net.Pipes.Select(p => p.Id));
        Assert.Equal("2", names.Of("P5_1"));
    }
}
