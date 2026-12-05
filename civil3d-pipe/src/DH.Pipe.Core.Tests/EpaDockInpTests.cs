using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>JACK 1204 도킹 EPANET 연동 — 보낸 INP 와 EPANET 이 해석 때 쓴 INP 견주기 · 꺾인 점 · 판정.</summary>
public class EpaDockInpTests
{
    private const string Sent = @"[TITLE]
DH Pipe

[JUNCTIONS]
N1	100	86.4
N2	98.5	0
N3	97	172.8

[RESERVOIRS]
R1	150

[PIPES]
P1	R1	N1	120.5	300	130	0	Open
P2	N1	N2	80	200	130	0	Open
P3	N2	N3	60	150	130	0.5	Open

[COORDINATES]
R1	0	0
N1	100	0

[OPTIONS]
Units	CMD
Headloss	H-W

[END]
";

    [Fact]
    public void INP_읽기_칸과_단위()
    {
        var d = EpaDockInp.Read(Sent);
        Assert.Equal("CMD", d.Units);
        Assert.Equal(3, d.Junctions.Count);
        Assert.Equal(150, d.Reservoirs["R1"]);
        Assert.Equal(3, d.Pipes.Count);
        var p3 = d.Pipes["P3"];
        Assert.Equal(("N2", "N3", 60.0, 150.0, 130.0, 0.5, "Open"), (p3.N1, p3.N2, p3.Length, p3.Dia, p3.Rough, p3.Loss, p3.Status));
        Assert.Equal(86.4, d.Junctions["N1"].Demand, 6);
    }

    [Fact]
    public void 같은_INP_면_바뀐_것_없음()
    {
        var c = EpaDockInp.Diff(EpaDockInp.Read(Sent), EpaDockInp.Read(Sent));
        Assert.Equal(0, c.Count);
        Assert.Empty(c.Added); Assert.Empty(c.Removed);
    }

    [Fact]
    public void EPANET_에서_고친_관경_조도_상태_수요_수두를_찾는다()
    {
        // EPANET 이 쓰는 꼴(공백 · 다른 자릿수 · 주석 · [DEMANDS])로 — 관경 P2 200 → 250, 조도 P3 130 → 120, P1 닫힘, N3 수요(CMD) 172.8 → 259.2, R1 수두 150 → 155
        const string back = @"[TITLE]
[JUNCTIONS]
;ID   Elev   Demand   Pattern
 N1   100.000   86.400
 N2   98.5   0
 N3   97   0
[DEMANDS]
 N3   200   ;범주1
 N3   59.2
[RESERVOIRS]
 R1   155
[PIPES]
 P1   R1   N1   120.5   300   130   0   Closed
 P2   N1   N2   80.000  250   130   0   Open
 P3   N2   N3   60      150   120   0.5 Open
[OPTIONS]
 Units CMD
[END]";
        var c = EpaDockInp.Diff(EpaDockInp.Read(Sent), EpaDockInp.Read(back));
        Assert.Equal(3, c.Pipes.Count);
        var p1 = c.Pipes.Single(p => p.Id == "P1"); Assert.Equal("Closed", p1.Status); Assert.Null(p1.Dia);
        var p2 = c.Pipes.Single(p => p.Id == "P2"); Assert.Equal(250, p2.Dia); Assert.Null(p2.Length); Assert.Null(p2.Rough);
        var p3 = c.Pipes.Single(p => p.Id == "P3"); Assert.Equal(120, p3.Rough);
        var n3 = Assert.Single(c.Junctions); Assert.Equal("N3", n3.Id); Assert.Null(n3.Elev);
        Assert.Equal(259.2 / 86.4, n3.Demand!.Value, 6);          // 수요는 L/s 로 돌려준다(우리 자료의 단위)
        Assert.Equal(155, c.ReservoirHeads["R1"]);
    }

    [Fact]
    public void 단위를_EPANET_에서_바꿔도_수요는_L_s_로_견준다()
    {
        // CMD 86.4 = 1 L/s → LPS 로 바꾼 INP 에서 1 이면 같은 수요
        string lps = Sent.Replace("Units\tCMD", "Units\tLPS").Replace("N1\t100\t86.4", "N1\t100\t1").Replace("N3\t97\t172.8", "N3\t97\t2");
        var c = EpaDockInp.Diff(EpaDockInp.Read(Sent), EpaDockInp.Read(lps));
        Assert.Empty(c.Junctions);
    }

    [Fact]
    public void EPANET_에서_더하고_지운_것은_따로_센다()
    {
        string s0 = Sent.Replace("\r", "");          // 소스 파일의 줄바꿈(CRLF/LF)과 상관없게
        string back = s0.Replace("P3\tN2\tN3\t60\t150\t130\t0.5\tOpen\n", "").Replace("[PIPES]\n", "[PIPES]\nP9\tN1\tN3\t50\t100\t130\t0\tOpen\n").Replace("N3\t97\t172.8\n", "N3\t97\t172.8\nJ7\t90\t0\n");
        Assert.NotEqual(s0, back);
        var c = EpaDockInp.Diff(EpaDockInp.Read(s0), EpaDockInp.Read(back));
        Assert.Contains("Pipe P9", c.Added); Assert.Contains("Junction J7", c.Added);
        Assert.Contains("Pipe P3", c.Removed);
    }

    [Fact]
    public void EPANET_에서_지운_탱크_펌프_밸브도_모양_차이로_센다()
    {
        // ★[JACK 1205 «모양의 주인은 캐드»] 지운 탱크 · 펌프 · 밸브도 Removed 에(받지 않고 되돌릴 모양 차이 — 전: 안 세어 말없이 빠짐)
        string s0 = Sent.Replace("\r", "").Replace("[PIPES]\n", "[TANKS]\nT1\t95\t2\t0\t4\t10\t0\n\n[PUMPS]\nPU1\tN1\tN2\tHEAD\tC1\n\n[VALVES]\nV1\tN2\tN3\t150\tPRV\t30\t0\n\n[PIPES]\n");
        string back = s0.Replace("T1\t95\t2\t0\t4\t10\t0\n", "").Replace("PU1\tN1\tN2\tHEAD\tC1\n", "").Replace("V1\tN2\tN3\t150\tPRV\t30\t0\n", "");
        var c = EpaDockInp.Diff(EpaDockInp.Read(s0), EpaDockInp.Read(back));
        Assert.Contains("Tank T1", c.Removed); Assert.Contains("Pump PU1", c.Removed); Assert.Contains("Valve V1", c.Removed);
        Assert.Empty(c.Added);
    }

    [Fact]
    public void 꺾인_점은_END_앞에_넣고_두_번_넣지_않는다()
    {
        var links = new List<(string, IReadOnlyList<P2>)>
        {
            ("P1", new List<P2> { new(0, 0), new(50, 10), new(80, -5), new(100, 0) }),
            ("P2", new List<P2> { new(100, 0), new(180, 0) }),          // 꺾인 점 없음 → 안 적음
        };
        string s = EpaDockInp.WithVertices(Sent, links);
        int v = s.IndexOf("[VERTICES]", StringComparison.Ordinal), e = s.LastIndexOf("[END]", StringComparison.Ordinal);
        Assert.True(v > 0 && v < e);
        Assert.Contains("P1\t50\t10", s); Assert.Contains("P1\t80\t-5", s);
        Assert.DoesNotContain("P2\t", s[v..]);
        Assert.Equal(s, EpaDockInp.WithVertices(s, links));
        // 꺾인 점이 하나도 없으면 그대로
        Assert.Equal(Sent, EpaDockInp.WithVertices(Sent, new List<(string, IReadOnlyList<P2>)> { ("P2", new List<P2> { new(0, 0), new(1, 1) }) }));
        // ★[JACK 1205 모양 반영] 읽기: 꺾인 점은 차례대로 · 절점 자리
        var d = EpaDockInp.Read(s + "\n[COORDINATES]\nN1\t0\t0\nN2\t100\t0\n");
        Assert.Equal(2, d.Verts["P1"].Count);
        Assert.Equal(new P2(50, 10), d.Verts["P1"][0]); Assert.Equal(new P2(80, -5), d.Verts["P1"][1]);
        Assert.False(d.Verts.ContainsKey("P2"));
        Assert.Equal(new P2(100, 0), d.Coords["N2"]);
    }

    [Fact]
    public void 표식은_제목_다음_줄에_넣고_찾는다()
    {
        string s = EpaDockInp.WithToken(Sent, "abc123");
        Assert.Equal("abc123", EpaDockInp.TokenOf(s));
        var lines = s.Replace("\r", "").Split('\n');
        Assert.Equal("[TITLE]", lines[0]); Assert.Equal("DH Pipe", lines[1]); Assert.Equal("DHDOCK abc123", lines[2]);       // 첫 줄(제목)은 그대로
        Assert.Equal("", EpaDockInp.TokenOf(Sent));
        // EPANET 이 다시 쓴 꼴(제목을 고치고 메모가 더 붙어도) — [TITLE] 안이면 찾는다 · 다른 칸의 같은 글은 안 봄
        Assert.Equal("x9", EpaDockInp.TokenOf("[TITLE]\nMy Net\nDHDOCK x9\nnote\n\n[JUNCTIONS]\nDHDOCK zz\n"));
        Assert.Equal("", EpaDockInp.TokenOf("[TITLE]\nMy Net\n[JUNCTIONS]\nDHDOCK zz 1 2\n"));
        // 제목 칸이 비었으면 제목도 넣는다
        Assert.Equal("t1", EpaDockInp.TokenOf(EpaDockInp.WithToken("[TITLE]\n\n[JUNCTIONS]\n", "t1")));
    }

    [Fact]
    public void 밸브_펌프에_EPANET_에서_넣은_값과_곡선을_찾는다()
    {
        // ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] 캐드가 넣어 보낸 밸브(PRV 0) · 펌프(처음 값 POWER 1) — 우리 INP 꼴(HydroNet.ToInp)
        string s0 = Sent.Replace("\r", "").Replace("[COORDINATES]", "[PUMPS]\nU1\tN1\tN2\tPOWER 1\n\n[VALVES]\nV1\tN2\tN3\t200\tPRV\t0\t0\n\n[COORDINATES]");
        var same = EpaDockInp.Diff(EpaDockInp.Read(s0), EpaDockInp.Read(s0));
        Assert.Equal(0, same.Count);
        var d0 = EpaDockInp.Read(s0);
        Assert.Equal(("1", "1", "Open"), (d0.Specials["U1"].Props["Power"], d0.Specials["U1"].Props["Speed"], d0.Specials["U1"].Props["Status"]));
        Assert.Equal(("PRV", "0", "None", 200.0), (d0.Specials["V1"].Props["Type"], d0.Specials["V1"].Props["Setting"], d0.Specials["V1"].Props["Status"], d0.Specials["V1"].Dia));
        // EPANET 이 쓰는 꼴: 펌프 곡선 C1 · 속도 1.2(동력 지움) · 밸브 FCV 12.5 · 관경 250 · 부손실 0.3 · 닫힘([STATUS] 가 앞에 와도) · 곡선 주석 줄 · 숫자 자릿수 다름
        string back = Sent.Replace("\r", "").Replace("[COORDINATES]",
            "[STATUS]\n V1   Closed\n\n[PUMPS]\n U1  N1  N2  HEAD C1  SPEED 1.2  ;설명\n\n[VALVES]\n V1  N2  N3  250.000  fcv  12.5  0.3\n\n[CURVES]\n;PUMP: 시험\n C1  10  50\n C1  20  40\n\n[COORDINATES]");
        var c = EpaDockInp.Diff(EpaDockInp.Read(s0), EpaDockInp.Read(back));
        var u1 = c.Specials.Single(x => x.Id == "U1");
        Assert.Equal("Pump", u1.Kind);
        Assert.Equal("C1", u1.Props["Curve"]); Assert.Equal("1.2", u1.Props["Speed"]); Assert.Equal("", u1.Props["Power"]);
        Assert.False(u1.Props.ContainsKey("Status"));          // 안 바뀐 칸은 안 줌
        var v1 = c.Specials.Single(x => x.Id == "V1");
        Assert.Equal(("FCV", "12.5", "Closed"), (v1.Props["Type"], v1.Props["Setting"], v1.Props["Status"]));
        Assert.Equal(250, v1.Dia); Assert.Equal(0.3, v1.Loss);
        var c1 = Assert.Single(c.Curves);
        Assert.Equal(("C1", "PUMP", 2), (c1.Id, c1.Type, c1.Pts.Count));
        Assert.Equal(new[] { 20.0, 40.0 }, c1.Pts[1]);
        // 곡선 점이 같으면 안 셈 · 곡선이 빠져도(지움) 안 셈
        Assert.Empty(EpaDockInp.Diff(EpaDockInp.Read(back), EpaDockInp.Read(back.Replace(" C1  20  40", " C1  20.000  40"))).Curves);
        Assert.Empty(EpaDockInp.Diff(EpaDockInp.Read(back), EpaDockInp.Read(s0)).Curves);
    }

    [Fact]
    public void CMD_의_작은_수요_고침도_찾는다()
    {
        string a = Sent.Replace("N2\t98.5\t0", "N2\t98.5\t1.2"), b = Sent.Replace("N2\t98.5\t0", "N2\t98.5\t1.5");
        var c = EpaDockInp.Diff(EpaDockInp.Read(a), EpaDockInp.Read(b));
        var n2 = Assert.Single(c.Junctions);
        Assert.Equal(1.5 / 86.4, n2.Demand!.Value, 9);
    }

    [Fact]
    public void 넣은_조도는_일괄_조도보다_앞선다()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, Head = 50 });
        net.Nodes.Add(new HydroNode { Id = "A", Kind = HydroNodeKind.Junction, X = 100 });
        net.Nodes.Add(new HydroNode { Id = "B", Kind = HydroNodeKind.Junction, X = 200 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "A", Length = 100, DiaMm = 200, Rough = 100 });
        net.Pipes.Add(new HydroPipe { Id = "P2", From = "A", To = "B", Length = 100, DiaMm = 150, Rough = 100 });
        net.Options.RoughAll = 130;
        var ed = new HydroEdits(); ed.Pipes["P2"] = new HydroEdits.PipeEdit { Rough = 95 };
        ed.Apply(net);
        var d = EpaDockInp.Read(net.ToInp());
        Assert.Equal(130, d.Pipes["P1"].Rough);          // 넣은 값 없는 관 = 일괄 조도
        Assert.Equal(95, d.Pipes["P2"].Rough);           // 넣은 값 = 그대로
    }

    [Fact]
    public void 자리_지문이_다르면_넣은_값을_안_붙인다()
    {
        HydroNet Net(double bx)
        {
            var n = new HydroNet();
            n.Nodes.Add(new HydroNode { Id = "N1", Kind = HydroNodeKind.Junction, X = 0, Y = 0 });
            n.Nodes.Add(new HydroNode { Id = "N2", Kind = HydroNodeKind.Junction, X = bx, Y = 0 });
            n.Pipes.Add(new HydroPipe { Id = "P1", From = "N1", To = "N2", Length = 100, DiaMm = 150 });
            return n;
        }
        var ed = new HydroEdits();
        ed.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 300, At = HydroEdits.AtText((100, 0), (0, 0)) };      // 방향이 반대여도 같은 관
        ed.Nodes["N2"] = new HydroEdits.NodeEdit { Elev = 33, At = HydroEdits.AtText((100, 0)) };
        var same = Net(100); var lost1 = ed.Apply(same);
        Assert.Empty(lost1); Assert.Equal(300, same.Pipes[0].DiaMm); Assert.Equal(33, same.Nodes[1].Elev);
        var moved = Net(160); var lost2 = ed.Apply(moved);          // 같은 이름이 다른 자리(설계 평면선을 고친 뒤)
        Assert.Equal(150, moved.Pipes[0].DiaMm); Assert.Equal(0, moved.Nodes[1].Elev);
        Assert.Contains("P1", lost2); Assert.Contains("N2", lost2);
        // 지문 없는 옛 값은 전처럼
        var ed2 = new HydroEdits(); ed2.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 250 };
        var old = Net(160); Assert.Empty(ed2.Apply(old)); Assert.Equal(250, old.Pipes[0].DiaMm);
    }

    [Fact]
    public void 끝이_옮겨져도_같은_원본의_관이_하나뿐이면_받고_지문을_새로()
    {
        HydroNet Net(double bx, bool twoPieces)
        {
            var n = new HydroNet();
            n.Nodes.Add(new HydroNode { Id = "N1", Kind = HydroNodeKind.Junction, X = 0, Y = 0 });
            n.Nodes.Add(new HydroNode { Id = "N2", Kind = HydroNodeKind.Junction, X = bx, Y = 0 });
            n.Pipes.Add(new HydroPipe { Id = "P1", From = "N1", To = "N2", Length = 100, DiaMm = 150, Source = "DWG:1A" });
            if (twoPieces) { n.Nodes.Add(new HydroNode { Id = "N3", Kind = HydroNodeKind.Junction, X = bx + 50, Y = 0 }); n.Pipes.Add(new HydroPipe { Id = "P1_2", From = "N2", To = "N3", Length = 50, DiaMm = 150, Source = "DWG:1A" }); }
            return n;
        }
        var ed = new HydroEdits { Inherit = false };
        ed.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 300, At = HydroEdits.AtText((0, 0), (100, 0)), Src = "DWG:1A" };
        var moved = Net(130, false);
        Assert.Empty(ed.Apply(moved));
        Assert.Equal(300, moved.Pipes[0].DiaMm);
        Assert.Equal(HydroEdits.AtText((0, 0), (130, 0)), ed.Pipes["P1"].At);      // 지문을 새 자리로
        // 같은 원본에서 나온 관이 둘(토막)이면 어느 관인지 모름 → 안 붙임
        var ed2 = new HydroEdits { Inherit = false };
        ed2.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 300, At = HydroEdits.AtText((0, 0), (100, 0)), Src = "DWG:1A" };
        var split = Net(130, true);
        Assert.Contains("P1", ed2.Apply(split));
        Assert.Equal(150, split.Pipes[0].DiaMm);
        // ★[JACK 1205 연동 중 분기] 양 끝은 그대로인데 닿은 관에서 둘로 나뉨((0,0)~(40,0) · (40,0)~(100,0)) → 통째로 넣은 값이니 토막 모두에(길이는 빼고)
        var tee = new HydroNet();
        tee.Nodes.Add(new HydroNode { Id = "N1", Kind = HydroNodeKind.Junction, X = 0, Y = 0 });
        tee.Nodes.Add(new HydroNode { Id = "N2", Kind = HydroNodeKind.Junction, X = 40, Y = 0 });
        tee.Nodes.Add(new HydroNode { Id = "N3", Kind = HydroNodeKind.Junction, X = 100, Y = 0 });
        tee.Pipes.Add(new HydroPipe { Id = "P1", From = "N1", To = "N2", Length = 40, DiaMm = 150, Source = "DWG:1A" });
        tee.Pipes.Add(new HydroPipe { Id = "P1_1", From = "N2", To = "N3", Length = 60, DiaMm = 150, Source = "DWG:1A" });
        var ed3 = new HydroEdits { Inherit = false };
        ed3.Pipes["P1"] = new HydroEdits.PipeEdit { DiaMm = 300, Length = 100, At = HydroEdits.AtText((0, 0), (100, 0)), Src = "DWG:1A" };
        Assert.Empty(ed3.Apply(tee));
        Assert.All(tee.Pipes, p => Assert.Equal(300, p.DiaMm));
        Assert.Equal(40, tee.Pipes[0].Length); Assert.Equal(60, tee.Pipes[1].Length);
    }

    // ★[검토 1205 높음] EPANET 에서 관 위에 펌프 · 밸브(ADDON)를 넣어 한 평면선이 «앞 관 · 펌프 · 뒤 관»이 된 뒤 EPANET 에서 토막 값을 고치면
    //   그 토막 제 값이다(전: «통째의 관 값»으로 보아 길이를 버리고 관경을 옆 토막에 번지게 했다)
    static HydroNet AddOnNet()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "N1", X = 9600, Y = 9300 });
        n.Nodes.Add(new HydroNode { Id = "N2", X = 9648, Y = 9300 });
        n.Nodes.Add(new HydroNode { Id = "N3", X = 9652, Y = 9300 });
        n.Nodes.Add(new HydroNode { Id = "N4", X = 9800, Y = 9300 });
        n.Pipes.Add(new HydroPipe { Id = "1", From = "N1", To = "N2", Length = 62.5, DiaMm = 200, Source = "DWG:h" });
        n.Pipes.Add(new HydroPipe { Id = "2", Kind = "Pump", From = "N2", To = "N3", Length = 4, DiaMm = 300, Source = "DWG:h" });
        n.Pipes.Add(new HydroPipe { Id = "3", From = "N3", To = "N4", Length = 187.5, DiaMm = 200, Source = "DWG:h" });
        return n;
    }

    [Fact]
    public void 펌프를_넣은_뒤_토막에_고친_값은_그_토막에만()
    {
        // 앞 관만 길이 70 · 관경 400
        var e1 = new HydroEdits { Inherit = false };
        e1.Pipes["1"] = new HydroEdits.PipeEdit { Length = 70, DiaMm = 400, At = HydroEdits.AtText((9600, 9300), (9648, 9300)), Src = "DWG:h" };
        var n1 = AddOnNet();
        Assert.Empty(e1.Apply(n1));
        Assert.Equal(70, n1.Pipes[0].Length); Assert.Equal(400, n1.Pipes[0].DiaMm);
        Assert.Equal(187.5, n1.Pipes[2].Length); Assert.Equal(200, n1.Pipes[2].DiaMm);      // 뒤 관으로 안 번짐
        // 둘 다 관경 300(넣기 전 값을 나눠 가짐) · 뒤 관 길이 200
        var e2 = new HydroEdits { Inherit = false };
        e2.Pipes["1"] = new HydroEdits.PipeEdit { DiaMm = 300, At = HydroEdits.AtText((9600, 9300), (9648, 9300)), Src = "DWG:h" };
        e2.Pipes["3"] = new HydroEdits.PipeEdit { DiaMm = 300, Length = 200, At = HydroEdits.AtText((9652, 9300), (9800, 9300)), Src = "DWG:h" };
        var n2 = AddOnNet();
        Assert.Empty(e2.Apply(n2));
        Assert.Equal(62.5, n2.Pipes[0].Length); Assert.Equal(200, n2.Pipes[2].Length);
        Assert.Equal(300, n2.Pipes[0].DiaMm); Assert.Equal(300, n2.Pipes[2].DiaMm);
        // 펌프 부손실은 그대로 받음
        var e3 = new HydroEdits { Inherit = false };
        e3.Pipes["2"] = new HydroEdits.PipeEdit { Loss = 0.3 };
        var n3 = AddOnNet();
        Assert.Empty(e3.Apply(n3));
        Assert.Equal(0.3, n3.Pipes[1].Loss);
        // 넣기 전 «통째의 관»(양 끝 = 선의 양 끝)에 넣은 값은 전처럼 관 토막 모두에(길이 빼고 · 펌프는 안 건드림)
        var e4 = new HydroEdits { Inherit = false };
        e4.Pipes["1"] = new HydroEdits.PipeEdit { DiaMm = 250, Length = 250, At = HydroEdits.AtText((9600, 9300), (9800, 9300)), Src = "DWG:h" };
        var n4 = AddOnNet();
        Assert.Empty(e4.Apply(n4));
        Assert.Equal(250, n4.Pipes[0].DiaMm); Assert.Equal(250, n4.Pipes[2].DiaMm); Assert.Equal(300, n4.Pipes[1].DiaMm);
        Assert.Equal(62.5, n4.Pipes[0].Length); Assert.Equal(187.5, n4.Pipes[2].Length);
    }

    [Fact]
    public void 판정은_설계_기준대로()
    {
        var d = EpaDockInp.Read(Sent);
        var res = new HydroResult();
        res.Nodes["N1"] = new(120, 20, 1); res.Nodes["N2"] = new(105, 6.5, 0); res.Nodes["N3"] = new(170, 73, 2);
        res.Pipes["P1"] = new(10, 0.8, 1); res.Pipes["P2"] = new(5, 3.4, 2);          // P3 결과 없음
        var v = EpaDockInp.Judge(d, res, new HydroCriteria { MinPressure = 15, MaxPressure = 70, MaxVelocity = 3 });
        Assert.True(v.Single(x => x.Id == "N1").Ok);
        Assert.Contains("최소", v.Single(x => x.Id == "N2").Why);
        Assert.Contains("최대", v.Single(x => x.Id == "N3").Why);
        Assert.True(v.Single(x => x.Id == "P1").Ok);
        Assert.Contains("유속", v.Single(x => x.Id == "P2").Why);
        Assert.Equal("결과 없음", v.Single(x => x.Id == "P3").Why);
        Assert.DoesNotContain(v, x => x.Id == "R1");          // 배수지는 판정 안 함
    }
}
