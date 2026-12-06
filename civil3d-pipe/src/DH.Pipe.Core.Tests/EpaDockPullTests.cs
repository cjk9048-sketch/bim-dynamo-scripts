using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Model;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// ★[JACK 1206 «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정»] 도킹 EPANET 에서 고친 모양을 받는 캐드 없는 부분 —
/// 선 끝 · 탱크 값 읽기 · 이름 바꾸기 가리기 · 관 자료 꺾은선 고치기(옮긴 절점 · 꺾인 점) · 길이 글 더하기(F2).
/// </summary>
public class EpaDockPullTests
{
    private const string Cad = @"[TITLE]
DH Pipe

[JUNCTIONS]
N1	100	0
N2	98	0
N3	97	0

[RESERVOIRS]
R1	150

[TANKS]
T1	50	3	0	6	12	0	*	Yes

[PIPES]
P1	R1	N1	100	300	130	0	Open
P2	N1	N2	100	200	130	0	Open
P3	N2	N3	50	150	130	0	Open

[PUMPS]
U1	N3	T1	HEAD C1

[VALVES]
V1	N2	N3	150	PRV	30	0

[CONTROLS]
LINK P2 CLOSED IF NODE N3 BELOW 10
LINK U1 OPEN AT TIME 2

[COORDINATES]
R1	0	0
N1	100	0
N2	200	0
N3	200	50
T1	250	50

[VERTICES]
P3	210	25

[END]
";

    private static string Edit(string inp, Func<string, string, string?> line)
    {
        var res = new List<string>();
        string sec = "";
        foreach (string raw in inp.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith('[')) { sec = raw.Trim(); res.Add(raw); continue; }
            string? r = line(sec, raw);
            if (r != null) res.Add(r);
        }
        return string.Join("\n", res);
    }

    [Fact]
    public void 선의_양_끝_절점과_탱크_값을_읽는다()
    {
        var d = EpaDockInp.Read(Cad);
        Assert.Equal(("R1", "N1"), d.Ends["P1"]);
        Assert.Equal(("N3", "T1"), d.Ends["U1"]);
        Assert.Equal(("N2", "N3"), d.Ends["V1"]);
        var t = d.TankProps["T1"];
        Assert.Equal(("50", "3", "0", "6", "12", "0"), (t["Elev"], t["InitLevel"], t["MinLevel"], t["MaxLevel"], t["Diameter"], t["MinVol"]));
        Assert.False(t.ContainsKey("VolCurve"));      // «*» = 곡선 없음
        Assert.Equal("Yes", t["Overflow"]);
    }

    [Fact]
    public void 이름만_바꾼_절점과_관은_지우고_더한_것이_아니라_이름_바꾸기()
    {
        // EPANET 에서 절점 N2 → J2 · 관 P1 → MAIN · 펌프 U1 → PU (N2 에 닿은 관 P2 · P3 · 밸브 V1 의 끝 이름도 함께 바뀜)
        string back = Edit(Cad, (sec, l) =>
        {
            var t = l.Split('\t');
            if (t[0] == "N2") t[0] = "J2";
            if (t[0] == "P1") t[0] = "MAIN";
            if (t[0] == "U1") t[0] = "PU";
            for (int i = 1; i < Math.Min(3, t.Length); i++) if (t[i] == "N2") t[i] = "J2";
            if (sec == "[CONTROLS]") return l.Replace("N3", "N3");
            return string.Join("\t", t);
        });
        var cad = EpaDockInp.Read(Cad);
        var b = EpaDockInp.Read(back);
        var (nodes, links) = EpaDockInp.Renames(cad, b, 0.011);
        Assert.Equal(new Dictionary<string, string> { ["J2"] = "N2" }, nodes);
        Assert.Equal(new Dictionary<string, string> { ["MAIN"] = "P1", ["PU"] = "U1" }, links);
        // 옛 이름으로 돌린 사본은 보낸 것과 같다(값 · 모양 견주기에 바뀐 것 없음)
        var r = EpaDockInp.Renamed(b, nodes, links);
        var ch = EpaDockInp.Diff(cad, r);
        Assert.Equal(0, ch.Count);
        Assert.Empty(ch.Added); Assert.Empty(ch.Removed);
        Assert.Equal(("N1", "N2"), r.Ends["P2"]);
        Assert.Equal(new P2(200, 0), r.Coords["N2"]);
    }

    [Fact]
    public void 다른_자리에_더한_절점과_다른_끝의_관은_이름_바꾸기가_아니다()
    {
        // 지운 관 P3(N2 → N3) + 더한 관 P9(N1 → N3) · 지운 절점 N1 자리와 다른 곳의 새 절점 J9
        string back = Edit(Cad, (sec, l) =>
        {
            var t = l.Split('\t');
            if (sec == "[PIPES]" && t[0] == "P3") return "P9\tN1\tN3\t50\t150\t130\t0\tOpen";
            if (sec == "[VERTICES]" && t[0] == "P3") return null;
            if (sec == "[JUNCTIONS]" && t[0] == "N1") return l + "\nJ9\t0\t0";
            if (sec == "[COORDINATES]" && t[0] == "N1") return l + "\nJ9\t500\t500";
            return l;
        });
        var (nodes, links) = EpaDockInp.Renames(EpaDockInp.Read(Cad), EpaDockInp.Read(back), 0.011);
        Assert.Empty(nodes);
        Assert.Empty(links);
        // 끝은 같아도 꺾인 점이 다르면 이름 바꾸기가 아님(지우고 다시 그림)
        string bent = Edit(Cad, (sec, l) =>
        {
            var t = l.Split('\t');
            if ((sec == "[PIPES]" || sec == "[VERTICES]") && t[0] == "P3") t[0] = "P9";
            if (sec == "[VERTICES]" && t[0] == "P9") t[1] = "230";
            return string.Join("\t", t);
        });
        Assert.Empty(EpaDockInp.Renames(EpaDockInp.Read(Cad), EpaDockInp.Read(bent), 0.011).Links);
    }

    [Fact]
    public void 제어_글의_이름도_바꾼다()
    {
        string c = "LINK P2 CLOSED IF NODE N3 BELOW 10\nLINK U1 OPEN AT TIME 2\nRULE 1\nIF TANK T1 LEVEL ABOVE 5\nTHEN PUMP U1 STATUS IS CLOSED";
        string r = EpaDockInp.RenameInText(c, new Dictionary<string, string> { ["N3"] = "J3", ["T1"] = "TK" }, new Dictionary<string, string> { ["U1"] = "PU" });
        Assert.Equal("LINK P2 CLOSED IF NODE J3 BELOW 10\nLINK PU OPEN AT TIME 2\nRULE 1\nIF TANK TK LEVEL ABOVE 5\nTHEN PUMP PU STATUS IS CLOSED", r);
        Assert.Equal("LINK N3 OPEN", EpaDockInp.RenameInText("LINK N3 OPEN", new Dictionary<string, string> { ["N3"] = "J3" }, new Dictionary<string, string>()));      // 선 자리의 같은 글은 안 바꿈
    }

    [Fact]
    public void 옮긴_절점은_그_자리_꼭짓점을_옮기고_선_가운데면_꼭짓점을_넣는다()
    {
        var pts = new List<P2> { new(0, 0), new(100, 0), new(100, 100) };
        Assert.True(ShapeEdit.MovePoint(pts, new P2(100, 0), new P2(110, -5), 0.01));
        Assert.Equal(new List<P2> { new(0, 0), new(110, -5), new(100, 100) }, pts);
        // 선 가운데(분기 자리) — 꼭짓점을 넣어 옮김
        var q = new List<P2> { new(0, 0), new(100, 0) };
        Assert.True(ShapeEdit.MovePoint(q, new P2(40, 0), new P2(40, 10), 0.01));
        Assert.Equal(new List<P2> { new(0, 0), new(40, 10), new(100, 0) }, q);
        // 선 밖 · 선 끝 곁(꼭짓점 아님)은 안 바꿈
        Assert.False(ShapeEdit.MovePoint(q, new P2(50, 50), new P2(0, 0), 0.01));
    }

    [Fact]
    public void 한_선의_한_관_구간만_꺾인_점을_갈음한다()
    {
        // 선 0 → 300(꼭짓점 0 · 150 · 300) — 관이 셋(0~100 · 100~200 · 200~300) · 가운데 관의 꺾인 점을 (150, 20) 하나로
        var pts = new List<P2> { new(0, 0), new(150, 0), new(300, 0) };
        var r = ShapeEdit.ReplaceRange(pts, new P2(100, 0), new P2(200, 0), new[] { new P2(150, 20) }, 0.01);
        Assert.NotNull(r);
        Assert.Equal(new List<P2> { new(0, 0), new(100, 0), new(150, 20), new(200, 0), new(300, 0) }, r);
        // 관 방향이 선과 거꾸로(b → a) — 꺾인 점도 뒤집어 넣음
        var r2 = ShapeEdit.ReplaceRange(pts, new P2(200, 0), new P2(100, 0), new[] { new P2(180, 10), new P2(120, 10) }, 0.01);
        Assert.Equal(new List<P2> { new(0, 0), new(100, 0), new(120, 10), new(180, 10), new(200, 0), new(300, 0) }, r2);
        // 꺾인 점 지움 — 곧게
        var r3 = ShapeEdit.ReplaceRange(r!, new P2(100, 0), new P2(200, 0), Array.Empty<P2>(), 0.01);
        Assert.Equal(new List<P2> { new(0, 0), new(100, 0), new(200, 0), new(300, 0) }, r3);
        // 선 밖 · 가운데 점이 구간 밖이면 null
        Assert.Null(ShapeEdit.ReplaceRange(pts, new P2(100, 5), new P2(200, 0), Array.Empty<P2>(), 0.01));
        Assert.Null(ShapeEdit.ReplaceRange(pts, new P2(100, 0), new P2(200, 0), Array.Empty<P2>(), 0.01, new P2(250, 0)));
        // 부분 = 거리 sa ~ sb
        Assert.Equal(new List<P2> { new(50, 0), new(150, 0), new(250, 0) }, ShapeEdit.Sub(pts, 50, 250));
        Assert.Equal(300, ShapeEdit.PathLen(pts), 9);
    }

    [Fact]
    public void 나눈_길이_글을_다시_더한다_단위_그대로()
    {
        // ★[검토 1205 F2] 못 자른 분기 자리를 다시 붙일 때 «60 m» + «60 m» = «120 m»(전: 숫자만 읽어 «60 m» 로 남음)
        Assert.True(PipeWords.TrySplitLen("120 m", 0.5, out string f, out string r));
        Assert.True(PipeWords.TryAddLen(f, r, out string s));
        Assert.Equal("120 m", s);
        Assert.True(PipeWords.TryAddLen("80.25", "39.75", out s));
        Assert.Equal("120", s);
        Assert.True(PipeWords.TryAddLen("30 미터", "70 미터", out s));
        Assert.Equal("100 미터", s);
        Assert.False(PipeWords.TryAddLen("60 m", "60 km", out s));
        Assert.Equal("60 m", s);
        Assert.False(PipeWords.TryAddLen("약 60", "60", out s));
    }
}
