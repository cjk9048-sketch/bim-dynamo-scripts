using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>★[검토 1206 M3] 제어 · 규칙 글의 이름 — 지운 펌프 · 밸브 · 절점의 제어 줄 · 규칙 빼기 · 관망에 없는 이름 경고 · ★[검토 1206 2차] 보낼 때 빼기 · RULE 머리 · 대소문자.</summary>
public class HydroControlRefsTests
{
    private const string Controls = "LINK PU1 OPEN IF NODE T1 BELOW 2\nLINK PU1 CLOSED IF NODE T1 ABOVE 5\nLINK P7 CLOSED AT TIME 3 ; PU1 은 주석\nLINK V2 OPEN AT CLOCKTIME 6 AM";
    private const string Rules = "RULE 1\nIF TANK T1 LEVEL BELOW 2\nTHEN PUMP PU1 STATUS IS OPEN\nPRIORITY 1\n\nRULE 2\nIF SYSTEM TIME > 3\nTHEN PIPE P7 STATUS IS CLOSED\n";

    [Fact]
    public void 지운_펌프를_가리키는_제어_줄과_규칙_묶음을_통째로_뺀다()
    {
        var (c, r, nl, nr) = HydroControlRefs.Drop(Controls, Rules, new HashSet<string>(), new HashSet<string> { "PU1" });
        Assert.Equal(2, nl);
        Assert.Equal(1, nr);
        Assert.DoesNotContain("LINK PU1", c);
        Assert.Contains("LINK P7 CLOSED AT TIME 3 ; PU1 은 주석", c);      // 주석 속 이름은 안 봄
        Assert.Contains("LINK V2", c);
        Assert.DoesNotContain("RULE 1", r);
        Assert.DoesNotContain("PUMP PU1", r);
        Assert.Contains("RULE 2", r);
        Assert.Contains("PIPE P7", r);
    }

    [Fact]
    public void 지운_절점을_가리키는_제어와_규칙도_빼고_종류가_다른_같은_이름은_남긴다()
    {
        var (c, r, nl, nr) = HydroControlRefs.Drop("LINK T1 OPEN AT TIME 1\nLINK PU1 OPEN IF NODE T1 BELOW 2", Rules, new HashSet<string> { "T1" }, new HashSet<string>());
        Assert.Equal(1, nl);
        Assert.Equal(1, nr);
        Assert.Contains("LINK T1 OPEN AT TIME 1", c);      // 선 «T1» 은 절점 «T1» 과 다름
        Assert.DoesNotContain("NODE T1", c);
        Assert.DoesNotContain("TANK T1", r);
    }

    [Fact]
    public void 뺄_것이_없으면_글이_그대로다()
    {
        var (c, r, nl, nr) = HydroControlRefs.Drop(Controls, Rules, new HashSet<string> { "J9" }, new HashSet<string> { "P99" });
        Assert.Equal((Controls, Rules, 0, 0), (c, r, nl, nr));
    }

    [Fact]
    public void 탭으로_띄운_RULE_머리도_묶음의_시작으로_본다()
    {
        // ★[검토 1206 2차 b] «RULE<탭>R3» — 전: «RULE » 만 봐 앞 묶음(RULE 2)에 붙어 함께 빠졌다
        string rules = Rules + "RULE\tR3\nIF NODE J9 PRESSURE BELOW 10\nTHEN PUMP PU1 STATUS IS OPEN\n";
        var (_, r, _, nr) = HydroControlRefs.Drop("", rules, new HashSet<string> { "J9" }, new HashSet<string>());
        Assert.Equal(1, nr);
        Assert.Contains("RULE 2", r);
        Assert.Contains("PIPE P7", r);
        Assert.DoesNotContain("R3", r);
    }

    [Fact]
    public void 이름은_대소문자를_가린다_툴킷처럼()
    {
        // ★[검토 1206 2차 c] EPANET 2.2 툴킷은 이름을 strcmp 로 찾음 — «pu1» 은 «PU1» 이 아님
        var miss = HydroControlRefs.Missing("LINK pu1 OPEN AT TIME 1\nLINK PU1 CLOSED AT TIME 2", "", new string[0], new[] { "PU1" });
        Assert.Equal(new[] { (false, "pu1") }, miss.ToArray());
        var (c, _, nl, _) = HydroControlRefs.KeepKnown("LINK pu1 OPEN AT TIME 1\nLINK PU1 CLOSED AT TIME 2", "", new HashSet<string>(), new HashSet<string> { "PU1" });
        Assert.Equal(1, nl);
        Assert.Equal("LINK PU1 CLOSED AT TIME 2", c);
    }

    [Fact]
    public void 관망에_없는_이름을_찾고_점검이_치명_아닌_경고로_알린다()
    {
        var miss = HydroControlRefs.Missing(Controls, Rules, new[] { "T1", "J1" }, new[] { "P7" });
        Assert.Equal(new[] { (false, "PU1"), (false, "V2") }, miss.ToArray());
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 100 });
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 50, Demand = 1 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 100, DiaMm = 100 });
        Assert.Empty(n.Validate());
        n.Controls = "LINK PU9 OPEN AT TIME 1";
        var v = n.Validate();
        Assert.Contains(v, i => !i.Fatal && i.Where == "PU9" && i.Text.StartsWith("관망에 없는 이름이라 안 보낸 제어 · 규칙 1줄"));
        Assert.DoesNotContain(v, i => i.Fatal);
    }

    [Fact]
    public void INP_에는_관망에_없는_이름의_제어와_규칙을_빼고_관망_글은_그대로()
    {
        // ★[검토 1206 2차 M3] 캐드에서 선을 지워 빠진 펌프(PU9) — 보내는 INP 에서만 뺌(Error 204 막기) · 관망 글(→ 관 자료)은 그대로
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 100 });
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 50, Demand = 1 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 100, DiaMm = 100 });
        n.Controls = "LINK PU9 OPEN IF NODE J1 BELOW 60\nLINK P1 CLOSED AT TIME 2";
        n.Rules = "RULE A\nIF NODE J1 PRESSURE BELOW 10\nTHEN PUMP PU9 STATUS IS OPEN\n\nRULE B\nIF SYSTEM TIME > 3\nTHEN PIPE P1 STATUS IS OPEN\n";
        string inp = n.ToInp();
        Assert.DoesNotContain("PU9", inp);
        Assert.Contains("LINK P1 CLOSED AT TIME 2", inp);
        Assert.Contains("RULE B", inp);
        Assert.DoesNotContain("RULE A", inp);
        Assert.Contains("LINK PU9", n.Controls);
        Assert.Contains("RULE A", n.Rules);
        Assert.StartsWith("관망에 없는 이름이라 안 보낸 제어 · 규칙 2줄", n.UnsentNote());
        n.Controls = "LINK P1 CLOSED AT TIME 2"; n.Rules = "";
        Assert.Equal("", n.UnsentNote());
    }

    [Fact]
    public void 첫_RULE_머리_앞_줄이_없는_이름을_가리키면_그_앞_묶음을_빼고_센다()
    {
        // ★[1207 P5] 전: 머리 앞 줄은 걸려도 그대로 보내고 알림도 없었음
        string rules = "IF NODE J9 PRESSURE BELOW 10\n" + Rules;
        var (_, r, _, nr) = HydroControlRefs.KeepKnown("", rules, new HashSet<string> { "T1" }, new HashSet<string> { "PU1", "P7" });
        Assert.Equal(1, nr);
        Assert.DoesNotContain("J9", r);
        Assert.Contains("RULE 1", r);
        Assert.Contains("RULE 2", r);
    }

    [Fact]
    public void 받은_글에_보낼_때_뺀_줄을_다시_붙인다()
    {
        // ★[1207 P1] 보낼 때 뺀 줄(관망에 없는 PU1) — EPANET 이 제어 · 규칙을 고쳐 받은 글 뒤에 다시 붙여 관 자료에 남김
        var nodes = new HashSet<string> { "T1" };
        var links = new HashSet<string> { "P7", "V2" };
        var (sentC, sentR, _, _) = HydroControlRefs.KeepKnown(Controls, Rules, nodes, links);
        var (heldC, heldR) = HydroControlRefs.Unknown(Controls, Rules, nodes, links);
        Assert.Equal("LINK PU1 OPEN IF NODE T1 BELOW 2\nLINK PU1 CLOSED IF NODE T1 ABOVE 5", heldC);
        Assert.StartsWith("RULE 1", heldR);
        Assert.DoesNotContain("RULE 2", heldR);
        // EPANET 에서 제어 한 줄을 고치고 규칙 하나를 더함
        string backC = sentC.Replace("AT TIME 3", "AT TIME 4");
        string backR = sentR + "\nRULE 3\nIF SYSTEM TIME > 5\nTHEN PIPE P7 STATUS IS OPEN";
        string c = HydroControlRefs.Rejoin(backC, heldC, rules: false);
        string r = HydroControlRefs.Rejoin(backR, heldR, rules: true);
        Assert.Contains("AT TIME 4", c);
        Assert.EndsWith("LINK PU1 OPEN IF NODE T1 BELOW 2\nLINK PU1 CLOSED IF NODE T1 ABOVE 5", c);
        Assert.Contains("RULE 3", r);
        Assert.Contains("THEN PUMP PU1 STATUS IS OPEN", r);
        // 다시 보낼 글 = 받은 글 그대로(뺀 줄은 또 빠짐) · 두 번 붙여도 안 늘어남
        var (againC, againR, _, _) = HydroControlRefs.KeepKnown(c, r, nodes, links);
        Assert.Equal(backC.Trim(), againC.Trim());
        Assert.DoesNotContain("PU1", againR);
        Assert.Equal(c, HydroControlRefs.Rejoin(c, heldC, rules: false));
        Assert.Equal(r, HydroControlRefs.Rejoin(r, heldR, rules: true));
        // 뺀 것이 없으면 글 그대로
        Assert.Equal(backC, HydroControlRefs.Rejoin(backC, "", rules: false));
    }

    [Fact]
    public void 합쳐_없어진_관_이름은_남는_관_이름으로_바뀐다()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal) { ["P7"] = "P1" };
        string c = EpaDockInp.RenameInText(Controls, new Dictionary<string, string>(), map);
        Assert.Contains("LINK P1 CLOSED AT TIME 3", c);
        Assert.Contains("LINK PU1 OPEN IF NODE T1 BELOW 2", c);
    }
}
