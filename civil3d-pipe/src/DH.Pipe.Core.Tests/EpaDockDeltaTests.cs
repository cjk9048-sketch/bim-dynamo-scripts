using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// ★[JACK 1211 «즉각»] 도킹 EPANET 에 «바뀐 것만» 보내기(EpaDockDelta) — 차이 → 명령 → 얹은 결과 = 보낼 관망 · 명령으로 못 하는 차이는 null(통째로 다시 읽기) ·
/// 새 선 어림(임시 이름 · 관 나누기) · 임시 묶음 걷어 내기(받기가 사람이 고친 것만 보게). 좌표 · 이름은 지어낸 값.
/// </summary>
public class EpaDockDeltaTests
{
    private const string Net = @"[TITLE]
DH Pipe
DHDOCK t1

[JUNCTIONS]
N1	100	1.5
N2	98.5	0
N3	97	2.25	PAT1

[RESERVOIRS]
R1	150

[PIPES]
P1	R1	N1	100	300	130	0	Open
P2	N1	N2	200	200	130	0	Open
P3	N2	N3	100	150	130	0.5	Open

[PATTERNS]
PAT1	1	1.2	0.8

[COORDINATES]
R1	0	0
N1	100	0
N2	300	0
N3	300	100

[VERTICES]
P2	200	0

[OPTIONS]
Units	LPS
Headloss	H-W

[END]
";

    private static EpaDockInp.Data D(string text) => EpaDockInp.Read(text);

    private static void SameNet(EpaDockInp.Data want, EpaDockInp.Data got)
    {
        Assert.True(EpaDockInp.Same(want, got, 0.0005), "얹은 결과가 보낼 관망과 다름");
    }

    [Fact]
    public void 같으면_빈_명령()
    {
        var a = D(Net);
        var c = EpaDockDelta.Commands(a, D(Net));
        Assert.NotNull(c);
        Assert.Empty(c!);
    }

    [Fact]
    public void 더하기_옮기기_값_지우기_얹으면_보낼_관망()
    {
        var has = D(Net);
        // 보낼 것: N4 · P4 더함(꺾인 점 둘) · N3 옮김 · 표고 · 수요 · P3 길이 · 관경 · 꺾인 점 · P1 지움 → R1 은 P5 로 N2 에 · N1 남음
        string want = Net
            .Replace("N3\t97\t2.25\tPAT1", "N3\t96.5\t3\tPAT1\nN4\t95\t0.5")
            .Replace("P1\tR1\tN1\t100\t300\t130\t0\tOpen\n", "P5\tR1\tN2\t300\t300\t130\t0\tOpen\n")
            .Replace("P3\tN2\tN3\t100\t150\t130\t0.5\tOpen", "P3\tN2\tN3\t130\t200\t130\t0.5\tOpen\nP4\tN3\tN4\t55.5\t100\t110\t0\tClosed")
            .Replace("N3\t300\t100", "N3\t320\t110\nN4\t350.25\t160.5")
            .Replace("P2\t200\t0", "P2\t200\t0\nP3\t310\t50\nP4\t330\t130\nP4\t340\t150");
        var w = D(want);
        var c = EpaDockDelta.Commands(has, w);
        Assert.NotNull(c);
        Assert.Contains("DELLINK P1", c!);
        Assert.Contains(c!, x => x.StartsWith("ADDJUNC N4 350.25 160.5 95 0.5", StringComparison.Ordinal));
        Assert.Contains(c!, x => x.StartsWith("MOVENODE N3 320 110", StringComparison.Ordinal));
        Assert.Contains(c!, x => x.StartsWith("SETJUNC N3 96.5 3", StringComparison.Ordinal));
        Assert.Contains("SETPIPE P3 * * 130 310,50 200 * * *", c!);      // 바뀐 칸만(끝 · 조도 · 부손실 · 상태 = «*»)
        Assert.Contains(c!, x => x.StartsWith("ADDPIPE P4 N3 N4 55.5 100 110 330,130;340,150 0 Closed", StringComparison.Ordinal));
        Assert.Contains(c!, x => x.StartsWith("ADDPIPE P5 R1 N2 300", StringComparison.Ordinal));
        SameNet(w, EpaDockDelta.Apply(has, c!));
        // 차례: 지울 관 → 더할 절점 → … → 더할 관(끝 절점이 먼저 있음)
        Assert.True(c!.IndexOf("DELLINK P1") < c.FindIndex(x => x.StartsWith("ADDPIPE P4", StringComparison.Ordinal)));
        Assert.True(c.FindIndex(x => x.StartsWith("ADDJUNC N4", StringComparison.Ordinal)) < c.FindIndex(x => x.StartsWith("ADDPIPE P4", StringComparison.Ordinal)));
    }

    [Fact]
    public void 절점_지우기는_붙은_관을_먼저_바꾼_뒤()
    {
        var has = D(Net);
        // N2 를 없애고 P2 가 N1 → N3 으로 · P3 지움
        string want = Net.Replace("N2\t98.5\t0\n", "").Replace("P2\tN1\tN2\t200", "P2\tN1\tN3\t220").Replace("P3\tN2\tN3\t100\t150\t130\t0.5\tOpen\n", "").Replace("N2\t300\t0\n", "");
        var w = D(want);
        var c = EpaDockDelta.Commands(has, w)!;
        Assert.NotNull(c);
        int del = c.IndexOf("DELNODE N2"), set = c.FindIndex(x => x.StartsWith("SETPIPE P2 * N3 220", StringComparison.Ordinal)), dl = c.IndexOf("DELLINK P3");
        Assert.True(del > set && del > dl && dl >= 0 && set >= 0, string.Join(" | ", c));
        SameNet(w, EpaDockDelta.Apply(has, c));
    }

    [Theory]
    [InlineData("R1\t150", "R1\t151")]                                      // 배수지 수두
    [InlineData("Headloss\tH-W", "Headloss\tD-W")]                          // 옵션
    [InlineData("Units\tLPS", "Units\tCMD")]                                // 단위
    [InlineData("PAT1\t1\t1.2\t0.8", "PAT1\t1\t1.3\t0.8")]                  // 패턴 정의
    [InlineData("N3\t97\t2.25\tPAT1", "N3\t97\t2.25\tPAT2")]                // 남는 절점의 패턴
    [InlineData("R1\t0\t0", "R1\t5\t5\n[STATUS]\nP2\tClosed\n[PUMPS]\nU1\tN1\tN2\tHEAD\tC1")]   // 펌프 더함
    public void 명령으로_못_하는_차이는_null(string from, string to)
    {
        Assert.Null(EpaDockDelta.Commands(D(Net), D(Net.Replace(from, to))));
    }

    [Fact]
    public void 너무_많으면_null()
    {
        var has = D(Net);
        string want = Net.Replace("N1\t100\t0", "N1\t101\t0").Replace("N2\t300\t0", "N2\t301\t0").Replace("N3\t300\t100", "N3\t301\t100");
        Assert.NotNull(EpaDockDelta.Commands(has, D(want)));
        Assert.Null(EpaDockDelta.Commands(has, D(want), max: 2));
    }

    [Fact]
    public void 새_선_어림_절점에서_빈_곳으로()
    {
        var has = D(Net);
        int seq = 0;
        var s = EpaDockDelta.Sketch(has, new[] { new List<P2> { new(300, 100), new(350, 120), new(400, 100) } }, 0.01, split: true, dia: 150, rough: 110, ref seq);
        Assert.NotNull(s);
        Assert.Equal(new[] { "ADDJUNC ~N1 400 100 97 0", "ADDPIPE ~P2 N3 ~N1 " + EpaDockDelta.Fmt(Math.Round(2 * Math.Sqrt(50 * 50 + 20 * 20), 3)) + " 150 110 350,120 0 Open" }, s!.Cmds);
        Assert.Equal(2, seq);
        SameNet(s.Post, EpaDockDelta.Apply(has, s.Cmds));
        Assert.Equal((1, 1, 0), (s.Pipes, s.Nodes, s.Splits));
    }

    [Fact]
    public void 새_선_어림_관_가운데에서_나눔()
    {
        var has = D(Net);
        int seq = 0;
        // P2(N1 100,0 → 꺾인 점 200,0 → N2 300,0 · 길이 200)의 250,0 에서 아래로 — 꺾인 점 뒤 자리
        var s = EpaDockDelta.Sketch(has, new[] { new List<P2> { new(250, 0.004), new(250, -80) } }, 0.01, split: true, dia: 100, rough: 120, ref seq)!;
        Assert.Equal(1, s.Splits);
        var p2 = s.Post.Pipes["P2"];
        Assert.Equal(("N1", "~N1"), (p2.N1, p2.N2));
        Assert.Equal(150, p2.Length, 3);
        Assert.Equal(new[] { new P2(200, 0) }, s.Post.Verts["P2"]);          // 앞 토막이 꺾인 점을 가짐
        var tail = s.Post.Pipes["~P2"];
        Assert.Equal(("~N1", "N2", 50.0, 200.0, 0.0), (tail.N1, tail.N2, Math.Round(tail.Length, 3), tail.Dia, tail.Loss));
        Assert.False(s.Post.Verts.ContainsKey("~P2"));
        Assert.Equal(new P2(250, 0), s.Post.Coords["~N1"]);
        Assert.Equal(98.875, s.Post.Junctions["~N1"].Elev, 3);                  // 100 → 98.5 의 0.75
        Assert.Equal("P2", s.Parent["~P2"]);                                       // 뒤 토막은 P2 의 원본을 물려받음(캐드 모형 선 맞춤)
        Assert.Equal(new[] { "~P4" }, s.NewPipes);                                 // 새 선의 관 = 사람의 도면 선
        SameNet(s.Post, EpaDockDelta.Apply(has, s.Cmds));
        // 나누기 끔 — 관 가운데라도 새 절점만
        int seq2 = 0;
        var s2 = EpaDockDelta.Sketch(has, new[] { new List<P2> { new(250, 0.004), new(250, -80) } }, 0.01, split: false, dia: 100, rough: 120, ref seq2)!;
        Assert.Equal(0, s2.Splits);
        Assert.Equal(200, s2.Post.Pipes["P2"].Length);
    }

    [Fact]
    public void 어림_뒤_온전한_보내기는_차이만으로_바로잡음()
    {
        var has = D(Net);
        int seq = 0;
        var s = EpaDockDelta.Sketch(has, new[] { new List<P2> { new(250, 0), new(250, -80) } }, 0.01, true, 100, 120, ref seq)!;
        // 캐드의 온전한 보내기: 진짜 이름(N5 · N6 · 뒤 토막 P2_1 · 새 관 P6) · 표고는 지표면에서
        string want = Net
            .Replace("N3\t97\t2.25\tPAT1", "N3\t97\t2.25\tPAT1\nN5\t98.9\t0\nN6\t99.4\t0")
            .Replace("P2\tN1\tN2\t200\t200\t130\t0\tOpen", "P2\tN1\tN5\t150\t200\t130\t0\tOpen\nP2_1\tN5\tN2\t50\t200\t130\t0\tOpen\nP6\tN5\tN6\t80\t100\t120\t0\tOpen")
            .Replace("N3\t300\t100", "N3\t300\t100\nN5\t250\t0\nN6\t250\t-80");
        var w = D(want);
        var c = EpaDockDelta.Commands(s.Post, w);
        Assert.NotNull(c);
        Assert.Contains("DELNODE ~N1", c!);
        Assert.Contains(c!, x => x.StartsWith("ADDPIPE P2_1 N5 N2", StringComparison.Ordinal));
        SameNet(w, EpaDockDelta.Apply(s.Post, c!));
        Assert.DoesNotContain(EpaDockDelta.Apply(s.Post, c!).NodeIds, id => id.StartsWith(EpaDockDelta.TmpHead, StringComparison.Ordinal));
    }

    [Fact]
    public void 임시_묶음_걷어_내기_사람_고침은_남김()
    {
        var pre = D(Net);
        int seq = 0;
        var s = EpaDockDelta.Sketch(pre, new[] { new List<P2> { new(250, 0), new(250, -80) } }, 0.01, true, 100, 120, ref seq)!;
        // EPANET 에서 사람이: P2 관경 200 → 250(묶음이 나눈 관의 값) · N3 표고 97 → 96(묶음 밖)
        var back = EpaDockDelta.Clone(s.Post);
        back.Pipes["P2"] = back.Pipes["P2"] with { Dia = 250 };
        back.Junctions["N3"] = back.Junctions["N3"] with { Elev = 96 };
        var un = EpaDockDelta.Unapply(back, pre, s.Post, s.Cmds);
        Assert.DoesNotContain(un.NodeIds.Concat(un.LinkIds), id => id.StartsWith(EpaDockDelta.TmpHead, StringComparison.Ordinal));
        Assert.Equal(("N1", "N2", 200.0, 250.0), (un.Pipes["P2"].N1, un.Pipes["P2"].N2, un.Pipes["P2"].Length, un.Pipes["P2"].Dia));
        Assert.Equal(new[] { new P2(200, 0) }, un.Verts["P2"]);
        Assert.Equal(96, un.Junctions["N3"].Elev);
        // 사람 고침만 남음 — 견주면 그 둘
        var ch = EpaDockInp.Diff(pre, un);
        Assert.Equal(2, ch.Count);
        Assert.Empty(ch.Added);
        Assert.Empty(ch.Removed);
        // 고침이 없으면 처음 그대로
        Assert.True(EpaDockInp.Same(pre, EpaDockDelta.Unapply(EpaDockDelta.Clone(s.Post), pre, s.Post, s.Cmds), 1e-6));
    }

    [Fact]
    public void 임시_객체_고침은_안_받고_진짜_객체_고침은_받음()
    {
        var pre = D(Net);
        int seq = 0;
        // P2 가운데(250,0)에서 아래로 → ~N1(나눈 자리) · ~P2(뒤 토막) · ~N3(빈 끝) · ~P4(새 관)
        var s = EpaDockDelta.Sketch(pre, new[] { new List<P2> { new(250, 0), new(250, -80) } }, 0.01, true, 100, 120, ref seq)!;
        Assert.Equal(new[] { "~N1", "~N3" }, s.Post.Junctions.Keys.Where(EpaDockDelta.IsTmp).OrderBy(x => x));
        // EPANET 에서 사람이: ~N3 이름을 J900 으로(그 관의 끝도 따라 바뀜) · J901 을 놓고 J900 → J901 관 P901 · 임시 관 ~P4 관경 고침 · ~N1 을 옮김 ·
        //   진짜 절점 N3 표고 97 → 96(받아야 함) · 진짜 관 P1 끝을 임시 절점 ~N1 으로 바꿈(안 받음 — 바탕 모양으로)
        var back = EpaDockDelta.Clone(s.Post);
        back.Junctions.Remove("~N3"); back.Junctions["J900"] = new EpaDockInp.Junction("J900", 99, 0);
        back.Coords["J900"] = back.Coords["~N3"]; back.Coords.Remove("~N3");
        back.Pipes["~P4"] = back.Pipes["~P4"] with { N2 = "J900", Dia = 150 }; back.Ends["~P4"] = ("~N1", "J900");
        back.Junctions["J901"] = new EpaDockInp.Junction("J901", 98, 0); back.Coords["J901"] = new P2(300, -150);
        back.Pipes["P901"] = new EpaDockInp.Pipe("P901", "J900", "J901", 70, 100, 110, 0, "Open"); back.Ends["P901"] = ("J900", "J901");
        back.Coords["~N1"] = new P2(251, 5);
        back.Junctions["N3"] = back.Junctions["N3"] with { Elev = 96 };
        back.Pipes["P1"] = back.Pipes["P1"] with { N2 = "~N1" }; back.Ends["P1"] = ("R1", "~N1");
        const double tol = 0.011;
        int edits = EpaDockDelta.TmpEdits(back, s.Post, s.Cmds, tol);
        var un = EpaDockDelta.Unapply(back, pre, s.Post, s.Cmds, tol);
        int dropped = EpaDockDelta.DropTmpTouched(un, pre, s.Post, tol);
        // 임시 이름 · 이름 바꾼 임시 절점 · 그에 이은 관이 남지 않음 · 모든 링크의 끝 절점이 있음
        Assert.DoesNotContain(un.NodeIds.Concat(un.LinkIds), id => EpaDockDelta.IsTmp(id) || id is "J900" or "P901");
        Assert.All(un.Ends, kv => Assert.True(un.NodeIds.Contains(kv.Value.N1) && un.NodeIds.Contains(kv.Value.N2), kv.Key));
        Assert.Equal(("R1", "N1"), (un.Pipes["P1"].N1, un.Pipes["P1"].N2));          // 임시 절점으로 바꾼 끝 = 바탕 모양으로
        // 받는 것: N3 표고 · 사람이 놓은 J901(임시 것과 안 이어진 절점)
        var ch = EpaDockInp.Diff(pre, un);
        Assert.Equal(1, ch.Count);
        Assert.Equal(96, un.Junctions["N3"].Elev);
        Assert.Equal(new[] { "Junction J901" }, ch.Added);
        Assert.Empty(ch.Removed);
        Assert.True(edits >= 3 && dropped >= 3, $"고침 {edits} · 뺌 {dropped}");      // ~N3 지움(이름 바뀜) · ~N1 옮김 · ~P4 값 · 끝 / J900 · P901 · P1 되돌림
    }

    private const string Multi = "[DEMANDS]\nN2\t1.5\t\t;집\nN2\t2\tPAT1\t;가게\n\n";

    [Fact]
    public void 수요_범주_여럿인_절점_H1()
    {
        // 범주 둘(합 3.5) — 표고만 바뀜 → 수요 칸은 «*»(EPANET 의 첫 범주를 합으로 덮지 않음) · 얹어도 수요 그대로
        var has = D(Net.Replace("[COORDINATES]", Multi + "[COORDINATES]"));
        Assert.Equal(3.5, has.Junctions["N2"].Demand);
        var c = EpaDockDelta.Commands(has, D(Net.Replace("N2\t98.5\t0", "N2\t99\t0").Replace("[COORDINATES]", Multi + "[COORDINATES]")))!;
        Assert.Equal(new[] { "SETJUNC N2 99 *" }, c);
        Assert.Equal((99.0, 3.5), (EpaDockDelta.Apply(has, c).Junctions["N2"].Elev, EpaDockDelta.Apply(has, c).Junctions["N2"].Demand));
        // 범주의 수요가 바뀜 · 범주가 없어짐(캐드는 한 줄) · 범주가 생김 → 명령으로 못 함(통째로)
        Assert.Null(EpaDockDelta.Commands(has, D(Net.Replace("[COORDINATES]", Multi.Replace("2\tPAT1", "2.5\tPAT1") + "[COORDINATES]"))));
        Assert.Null(EpaDockDelta.Commands(has, D(Net.Replace("N2\t98.5\t0", "N2\t98.5\t3.5"))));
        Assert.Null(EpaDockDelta.Commands(D(Net.Replace("N2\t98.5\t0", "N2\t98.5\t3.5")), has));
        // EPANET 과 같은 검사 — 범주 여럿인 절점의 수요는 거절 · 표고만은 됨
        Assert.NotNull(EpaDockDelta.Check(has, new[] { "SETJUNC N2 * 5" }));
        Assert.Null(EpaDockDelta.Check(has, new[] { "SETJUNC N2 99 *" }));
    }

    [Fact]
    public void 바뀐_칸만_보내고_사람이_고친_다른_칸은_그대로_M3()
    {
        var has = D(Net);
        var c = EpaDockDelta.Commands(has, D(Net.Replace("P3\tN2\tN3\t100\t150", "P3\tN2\tN3\t100\t250")))!;
        Assert.Equal(new[] { "SETPIPE P3 * * * * 250 * * *" }, c);
        // EPANET 에서 사람이 P3 조도 130 → 90 · P3 꺾인 점을 더함(아직 캐드로 안 감) → 묶음을 얹어도 그 둘은 그대로 · 관경만 250
        var epa = EpaDockDelta.Clone(has);
        epa.Pipes["P3"] = epa.Pipes["P3"] with { Rough = 90 };
        epa.Verts["P3"] = new List<P2> { new(305, 50) };
        var got = EpaDockDelta.Apply(epa, c);
        Assert.Equal((250.0, 90.0, 100.0), (got.Pipes["P3"].Dia, got.Pipes["P3"].Rough, got.Pipes["P3"].Length));
        Assert.Equal(new[] { new P2(305, 50) }, got.Verts["P3"]);
        Assert.Equal(("N2", "N3"), got.Ends["P3"]);
    }

    [Fact]
    public void EPANET_과_같은_묶음_검사()
    {
        var has = D(Net);
        Assert.Null(EpaDockDelta.Check(has, new[] { "ADDJUNC X1 1 2 3", "ADDPIPE PX X1 N3 10 100 110 -", "SETPIPE P3 * X1 * * * * * *", "DELLINK P1", "DELNODE R1", "MARK t2 t1" }));
        Assert.StartsWith("1번째 줄 — 절점 이름 있음", EpaDockDelta.Check(has, new[] { "ADDJUNC n1 1 2 3" }));      // 대소문자 무관(EPANET 목록과 같게)
        Assert.StartsWith("2번째 줄 — 절점 없음", EpaDockDelta.Check(has, new[] { "ADDJUNC X1 1 2 3", "ADDPIPE PX X1 NOPE 10 100 110 -" }));
        Assert.StartsWith("1번째 줄 — 관 없음", EpaDockDelta.Check(has, new[] { "SETPIPE PZ * * 5 *" }));
        Assert.StartsWith("1번째 줄 — 절점에 링크가 붙어 있음", EpaDockDelta.Check(has, new[] { "DELNODE N2" }));
        Assert.StartsWith("1번째 줄 — 양 끝이 같음", EpaDockDelta.Check(has, new[] { "SETPIPE P3 N3 * * *" }));
        Assert.StartsWith("1번째 줄 — 못 읽음", EpaDockDelta.Check(has, new[] { "MOVENODE N1 1,5 2" }));
        // 재검토 1211 ③ — «*» 라는 이름이 있으면 명령으로 못 함(통째로)
        Assert.Null(EpaDockDelta.Commands(has, D(Net.Replace("N3\t97\t2.25\tPAT1", "N3\t97\t2.25\tPAT1\n*\t95\t0").Replace("N3\t300\t100", "N3\t300\t100\n*\t1\t1"))));
    }

    [Fact]
    public void 받은_좌표의_반올림은_옮김이_아님_M1()
    {
        // 정밀 좌표(캐드 6자리)로 보낸 관망 → EPANET 이 3자리로 반올림해 EXPORT → 그대로 견주면 MOVENODE · 꺾인 점 SETPIPE 가 생김 · 맞추면(Snap) 없음
        string precise = Net.Replace("N1\t100\t0", "N1\t100.123456\t0.654321").Replace("N2\t300\t0", "N2\t300.987654\t0.111111").Replace("P2\t200\t0", "P2\t200.333333\t0.777777");
        string rounded = Net.Replace("N1\t100\t0", "N1\t100.123\t0.654").Replace("N2\t300\t0", "N2\t300.988\t0.111").Replace("P2\t200\t0", "P2\t200.333\t0.778");
        var sent = D(precise);
        var back = D(rounded);
        var raw = EpaDockDelta.Commands(back, sent)!;
        Assert.Contains(raw, x => x.StartsWith("MOVENODE N1", StringComparison.Ordinal));
        var snapped = EpaDockDelta.Snap(back, sent, 0.011);
        Assert.Empty(EpaDockDelta.Commands(snapped, sent)!);
        // 허용차 밖(사람이 옮김)은 받은 그대로
        var moved = D(rounded.Replace("N3\t300\t100", "N3\t310\t100"));
        Assert.Equal(new P2(310, 100), EpaDockDelta.Snap(moved, sent, 0.011).Coords["N3"]);
    }

    [Fact]
    public void 명령_글은_로캘과_무관한_소수점()
    {
        var old = System.Threading.Thread.CurrentThread.CurrentCulture;
        try
        {
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var has = D(Net);
            var c = EpaDockDelta.Commands(has, D(Net.Replace("N3\t300\t100", "N3\t300.5\t100.25")))!;
            Assert.Equal(new[] { "MOVENODE N3 300.5 100.25" }, c);
            Assert.Equal(new P2(300.5, 100.25), EpaDockDelta.Apply(has, c).Coords["N3"]);
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = old; }
    }
}
