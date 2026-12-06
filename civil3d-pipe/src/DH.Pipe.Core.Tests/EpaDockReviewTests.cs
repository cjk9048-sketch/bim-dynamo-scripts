using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using Xunit;
using Xunit.Abstractions;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// ★[검토 1206 조건부 승인] 도킹 EPANET 받기의 캐드 없는 부분 — 같은 받기에서 지우고 이름 다시 쓰기(보통 2) · 이름 책 속도(보통 4) ·
/// 나머지 칸 받기(조건 2 — 칸마다 왕복 · 어느 쪽이 이기나) · 같은 관망 가리기(조건 1 ⓑ).
/// </summary>
public class EpaDockReviewTests
{
    private readonly ITestOutputHelper _o;
    public EpaDockReviewTests(ITestOutputHelper o) => _o = o;

    private const string Cad = "[JUNCTIONS]\nN1\t100\t0\nN2\t98\t0\nN3\t97\t0\nN4\t96\t0\n\n[RESERVOIRS]\nR1\t150\n\n[PIPES]\nA\tR1\tN1\t100\t300\t130\t0\tOpen\nB\tN2\tN3\t100\t200\t130\t0\tOpen\nC\tN1\tN4\t100\t200\t130\t0\tOpen\n\n"
        + "[COORDINATES]\nR1\t0\t0\nN1\t100\t0\nN2\t200\t100\nN3\t300\t100\nN4\t100\t100\n\n[END]\n";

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
    public void 보통2_R1_관을_지우고_그_이름을_다른_관에_다시_쓰면_이름_바꾸기()
    {
        // EPANET: B 지움(절점 N2 · N3 은 남음) → A 의 ID 를 B 로 = «A 의 이름을 B 로 바꿈 · 옛 B 는 지움»(전: B 를 A 자리로 옮김)
        string back = Edit(Cad, (sec, l) =>
        {
            var t = l.Split('\t');
            if (sec == "[PIPES]" && t[0] == "B") return null;
            if (sec == "[PIPES]" && t[0] == "A") { t[0] = "B"; return string.Join("\t", t); }
            return l;
        });
        var cad = EpaDockInp.Read(Cad); var b = EpaDockInp.Read(back);
        var (nodes, links) = EpaDockInp.Renames(cad, b, 0.011);
        Assert.Empty(nodes);
        Assert.Equal("A", Assert.Single(links).Value);
        var o = EpaDockInp.Renamed(b, nodes, links);
        Assert.True(o.Ends.ContainsKey("A") && !o.Ends.ContainsKey("B"));      // 보낸 이름으로: A 그대로 · B 없어짐(지움)
        Assert.Equal(cad.Ends["A"], o.Ends["A"]);
    }

    [Fact]
    public void 보통2_R2_절점을_지우고_그_이름을_다른_절점에_다시_쓰면_이름_바꾸기()
    {
        string back = Edit(Cad, (sec, l) =>
        {
            var t = l.Split('\t');
            if (t[0] == "N2") return null;
            if (sec == "[PIPES]" && t[0] == "B") return null;
            if (t[0] == "N4") t[0] = "N2";
            for (int i = 1; i < Math.Min(3, t.Length); i++) if (sec == "[PIPES]" && t[i] == "N4") t[i] = "N2";
            return string.Join("\t", t);
        });
        var cad = EpaDockInp.Read(Cad); var b = EpaDockInp.Read(back);
        var (nodes, _) = EpaDockInp.Renames(cad, b, 0.011);
        Assert.Equal("N4", Assert.Single(nodes, kv => kv.Key == "N2").Value);
        var o = EpaDockInp.Renamed(b, nodes, new Dictionary<string, string>());
        Assert.Equal(cad.Coords["N4"], o.Coords["N4"]);      // N4 = 안 옮김
        Assert.False(o.Coords.ContainsKey("N2"));            // 옛 N2 = 지움
        Assert.Equal(("N1", "N4"), o.Ends["C"]);
    }

    [Fact]
    public void 보통2_멀리_옮긴_절점은_그대로_옮김()
    {
        // 옛 자리가 비었어도 새 자리가 없어진 절점의 자리가 아니면 = 옮긴 것(이름 바꾸기 아님)
        string back = Edit(Cad, (sec, l) => sec == "[COORDINATES]" && l.StartsWith("N2\t") ? "N2\t500\t500" : l);
        var (nodes, links) = EpaDockInp.Renames(EpaDockInp.Read(Cad), EpaDockInp.Read(back), 0.011);
        Assert.Empty(nodes); Assert.Empty(links);
    }

    [Theory]
    [InlineData(60000, 1000)]
    [InlineData(60000, 3000)]
    public void 보통4_이름_책_지운_것_정리_시간(int pipes, int gone)
    {
        var names = new HydroNames { Epanet = true };
        for (int i = 1; i <= pipes; i++) { names.Set("P" + i, i.ToString()); names.Set("N" + i, "J" + i); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 1; k <= gone; k++)
        {
            string inner = names.InnerOf(k.ToString(), false);      // PullShape ⓔ 와 같은 꼴
            if (inner != k.ToString()) names.Forget(inner);
            names.Set("P" + (pipes + k), (pipes + k).ToString());   // 이름 맞추기의 Set 도 섞어
        }
        _o.WriteLine($"관 {pipes:N0} · 지운 관 {gone:N0} → {sw.ElapsedMilliseconds:N0} ms");
        Assert.True(sw.ElapsedMilliseconds < 3000, $"{sw.ElapsedMilliseconds} ms");      // 전: 3천 개 22초
        Assert.Equal("P" + (gone + 1), names.InnerOf((gone + 1).ToString(), false));
        Assert.Equal("1", names.InnerOf("1", false));      // 잊은 것 = 그 글 그대로
    }

    [Fact]
    public void 보통4_이름_책_뒤_표가_늘_맞다()
    {
        var rnd = new Random(1206);
        var names = new HydroNames { Epanet = true };
        for (int k = 0; k < 30000; k++)
        {
            string inner = (rnd.Next(2) == 0 ? "N" : "P") + rnd.Next(120);
            switch (rnd.Next(3))
            {
                case 0: names.Set(inner, rnd.Next(100).ToString()); break;
                case 1: names.Forget(inner); break;
                default:
                {
                    bool node = rnd.Next(2) == 0;
                    string q = rnd.Next(100).ToString();
                    string got = names.InnerOf(q, node);
                    bool any = names.Map.Any(kv => kv.Value == q && kv.Key.StartsWith("N", StringComparison.Ordinal) == node);
                    if (any) Assert.True(names.Map.TryGetValue(got, out var v) && v == q && got.StartsWith("N", StringComparison.Ordinal) == node, $"{k}: {q} → {got}");
                    else Assert.Equal(q, got);
                    break;
                }
            }
        }
    }

    // ───────────────────────────────────────── 조건 2: 나머지 칸
    private static HydroNet Net()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 150, X = 0, Y = 0 });
        net.Nodes.Add(new HydroNode { Id = "J1", Kind = HydroNodeKind.Junction, Elev = 100, Demand = 1, X = 100, Y = 0 });
        net.Nodes.Add(new HydroNode { Id = "J2", Kind = HydroNodeKind.Junction, Elev = 98, Demand = 2, X = 200, Y = 0 });
        net.Nodes.Add(new HydroNode { Id = "T1", Kind = HydroNodeKind.Reservoir, Tank = true, X = 200, Y = 100,
            Props = new() { ["Elev"] = "120", ["InitLevel"] = "5", ["MinLevel"] = "0", ["MaxLevel"] = "10", ["Diameter"] = "20" } });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 100, DiaMm = 300, Rough = 130 });
        net.Pipes.Add(new HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 100, DiaMm = 200, Rough = 130 });
        net.Pipes.Add(new HydroPipe { Id = "P3", From = "J2", To = "T1", Length = 100, DiaMm = 200, Rough = 130 });
        return net;
    }

    private static EpaDockInp.ExtraTarget Target(HydroNet net) => new()
    {
        Options = net.Options, Patterns = net.Patterns, Controls = net.Controls, Rules = net.Rules,
        NodeProps = id => net.Node(id)?.Props,
        PipeProps = id => net.Pipes.FirstOrDefault(q => q.Id == id)?.Props,
    };

    /// <summary>INP 의 묶음(head)을 body 로 갈음(없으면 [END] 앞에 넣음).</summary>
    private static string Sec(string inp, string head, string body)
    {
        var lines = inp.Replace("\r", "").Split('\n').ToList();
        int s = lines.FindIndex(l => l.Trim().Equals(head, StringComparison.OrdinalIgnoreCase));
        if (s >= 0) { int e = s + 1; while (e < lines.Count && !lines[e].TrimStart().StartsWith('[')) e++; lines.RemoveRange(s, e - s); }
        int end = lines.FindIndex(l => l.Trim().Equals("[END]", StringComparison.OrdinalIgnoreCase));
        lines.InsertRange(end, new[] { head }.Concat(body.Split('\n')).Append(""));
        return string.Join("\n", lines);
    }

    /// <summary>묶음 안에서 key 로 시작하는 줄을 갈음(없으면 묶음 맨 앞에 더함 · 묶음이 없으면 새로).</summary>
    private static string Line(string inp, string head, string key, string line)
    {
        var lines = inp.Replace("\r", "").Split('\n').ToList();
        int s = lines.FindIndex(l => l.Trim().Equals(head, StringComparison.OrdinalIgnoreCase));
        if (s < 0) return Sec(inp, head, line);
        int e = s + 1; while (e < lines.Count && !lines[e].TrimStart().StartsWith('[')) e++;
        for (int i = s + 1; i < e; i++) if (lines[i].TrimStart().StartsWith(key + "\t", StringComparison.OrdinalIgnoreCase) || lines[i].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) { lines[i] = line; return string.Join("\n", lines); }
        lines.Insert(s + 1, line);
        return string.Join("\n", lines);
    }

    private static string Edited(string what, string inp) => what switch
    {
        "PATTERNS" => Sec(inp, "[PATTERNS]", "PAT1\t1.0\t1.2\t0.8\t0.9\t1.1\t1.3\nPAT1\t0.7"),
        "NODEPATTERN" => Line(Sec(inp, "[PATTERNS]", "PAT1\t1\t2"), "[JUNCTIONS]", "J2", "J2\t98\t2\tPAT1"),
        "CONTROLS" => Sec(inp, "[CONTROLS]", "LINK P2 CLOSED IF NODE J2 BELOW 10\nLINK P2 OPEN AT TIME 6"),
        "RULES" => Sec(inp, "[RULES]", "RULE 1\nIF NODE J2 PRESSURE ABOVE 20\nTHEN LINK P2 STATUS IS CLOSED\nPRIORITY 2"),
        "OPTIONS" => Line(Line(Line(Line(Line(inp, "[OPTIONS]", "Trials", "Trials\t55"), "[OPTIONS]", "Headloss", "Headloss\tD-W"), "[OPTIONS]", "Demand Multiplier", "Demand Multiplier\t1.50"),
            "[OPTIONS]", "Quality", "Quality\tAge"), "[OPTIONS]", "Emitter Exponent", "Emitter Exponent\t0.6"),
        "TIMES" => Line(Line(Line(inp, "[TIMES]", "Duration", "Duration\t24:00"), "[TIMES]", "Hydraulic Timestep", "Hydraulic Timestep\t0:30"), "[TIMES]", "Statistic", "Statistic\tAVERAGED"),
        "REACTIONS" => Sec(inp, "[REACTIONS]", "Order Bulk\t1\nGlobal Bulk\t-0.5\nBulk\tP2\t-1.2\nWall\tP2\t-0.3\nTank\tT1\t-0.1"),
        "EMITTERS" => Sec(inp, "[EMITTERS]", "J1\t0.7"),
        "QUALITY" => Sec(inp, "[QUALITY]", "J1\t0.5\nJ2\t0.25"),
        "SOURCES" => Sec(inp, "[SOURCES]", "R1\tCONCEN\t1.2"),
        "MIXING" => Sec(inp, "[MIXING]", "T1\t2COMP\t0.3"),
        "LABELS" => Sec(inp, "[LABELS]", "100\t200\t\"Pump house\"\n150.5\t-20\t\"J2 근처\"\tJ2"),
        "ENERGY" => Sec(inp, "[ENERGY]", "Global Efficiency\t80\nGlobal Price\t0.12"),
        _ => throw new ArgumentException(what),
    };

    [Theory]
    [InlineData("PATTERNS")]
    [InlineData("NODEPATTERN")]
    [InlineData("CONTROLS")]
    [InlineData("RULES")]
    [InlineData("OPTIONS")]
    [InlineData("TIMES")]
    [InlineData("REACTIONS")]
    [InlineData("EMITTERS")]
    [InlineData("QUALITY")]
    [InlineData("SOURCES")]
    [InlineData("MIXING")]
    [InlineData("LABELS")]
    [InlineData("ENERGY")]
    public void 조건2_EPANET_에서_고친_칸을_받아_다시_보내도_그대로(string what)
    {
        var net = Net();
        string inp0 = net.ToInp();
        string back = Edited(what, inp0);
        var sent = EpaDockInp.Read(inp0); var b = EpaDockInp.Read(back);
        var t = Target(net);
        int n = EpaDockInp.TakeExtras(sent, b, t);
        net.Controls = t.Controls; net.Rules = t.Rules;
        string inp1 = net.ToInp();
        if (t.Labels != null) inp1 = EpaDockInp.WithSection(inp1, "[LABELS]", t.Labels);
        var r = EpaDockInp.Read(inp1);
        foreach (var (k, v) in b.Extras) if (!r.Extras.TryGetValue(k, out var w) || w != v) _o.WriteLine($"{k}: 받은 «{v}» · 다시 보낸 «{(w ?? "없음")}»");
        Assert.True(n > 0, what + " — 받은 칸 없음");
        Assert.True(EpaDockInp.Same(r, b, 0.011), what + " — 다시 보낸 것이 EPANET 과 다름");
        Assert.Equal(0, EpaDockInp.TakeExtras(r, b, Target(Net())));      // 다시 받아도 고칠 것 없음
        Assert.False(EpaDockInp.Same(sent, b, 0.011));                   // (고치기 전과는 다름)
    }

    [Fact]
    public void 조건2_새_절점의_그_밖_값도_받음()
    {
        // ⓕ 새 절점(EPANET 에서 더함)의 수질 · 방사 · 패턴 — 모양 받기가 절점을 넣은 뒤 나머지 칸이 그 절점에
        var net = Net();
        string inp0 = net.ToInp();
        string back = Sec(Sec(Sec(Line(Line(Line(inp0, "[JUNCTIONS]", "J3", "J3\t90\t0.5\tPAT1"), "[PIPES]", "P4", "P4\tJ2\tJ3\t50\t150\t120\t0\tOpen"), "[COORDINATES]", "J3", "J3\t300\t0"),
            "[PATTERNS]", "PAT1\t1\t1.5"), "[QUALITY]", "J3\t0.9"), "[EMITTERS]", "J3\t0.2");
        net.Nodes.Add(new HydroNode { Id = "J3", Kind = HydroNodeKind.Junction, Elev = 90, Demand = 0.5, X = 300, Y = 0 });
        net.Pipes.Add(new HydroPipe { Id = "P4", From = "J2", To = "J3", Length = 50, DiaMm = 150, Rough = 120 });
        var b = EpaDockInp.Read(back);
        Assert.Equal(4, EpaDockInp.TakeExtras(EpaDockInp.Read(inp0), b, Target(net)));      // 패턴 · 절점 패턴 · 수질 · 방사
        Assert.Equal("0.9", net.Node("J3")!.Props["InitQual"]);
        Assert.True(EpaDockInp.Same(EpaDockInp.Read(net.ToInp()), b, 0.011));
    }

    [Fact]
    public void 조건2_캐드에서_고친_칸은_EPANET_이_안_고쳤으면_그대로()
    {
        // 어느 쪽이 이기나: 칸마다 마지막으로 고친 쪽 — 보낸 뒤 캐드에서 Trials · 패턴을 고치고 EPANET 은 Accuracy 만 고쳤으면 둘 다 남음
        var net = Net();
        net.Patterns.Add(new HydroPattern { Id = "PC", Mult = new() { 1, 2 } });
        string inp0 = net.ToInp();
        net.Options.Trials = 77;
        net.Patterns[0].Mult = new() { 3, 4 };
        string back = Line(inp0, "[OPTIONS]", "Accuracy", "Accuracy\t0.005");
        Assert.Equal(1, EpaDockInp.TakeExtras(EpaDockInp.Read(inp0), EpaDockInp.Read(back), Target(net)));
        Assert.Equal(77, net.Options.Trials);
        Assert.Equal(new List<double> { 3, 4 }, net.Patterns[0].Mult);
        Assert.Equal(0.005, net.Options.Accuracy, 9);
        // 같은 칸을 양쪽이 고쳤으면 받은 EPANET 값(나중 것)이 이김
        string back2 = Line(inp0, "[OPTIONS]", "Trials", "Trials\t33");
        EpaDockInp.TakeExtras(EpaDockInp.Read(inp0), EpaDockInp.Read(back2), Target(net));
        Assert.Equal(33, net.Options.Trials);
    }

    [Fact]
    public void 조건2_EPANET_이_처음_값으로_더_적은_칸은_고친_것이_아님()
    {
        var net = Net();
        string inp0 = net.ToInp();
        string back = Line(Line(inp0, "[OPTIONS]", "CHECKFREQ", "CHECKFREQ\t2"), "[OPTIONS]", "Quality", "Quality\tNone mg/L");
        back = Line(Line(back, "[TIMES]", "Statistic", "Statistic\tNONE"), "[TIMES]", "Hydraulic Timestep", "Hydraulic Timestep\t1:00");
        back = Sec(Sec(Sec(back, "[REACTIONS]", "Order Bulk\t1\nOrder Tank\t1\nGlobal Bulk\t0\nRoughness Correlation\t0"), "[ENERGY]", "Global Efficiency\t75\nDemand Charge\t0"), "[MIXING]", "T1\tMIXED");
        var a = EpaDockInp.Read(inp0); var b = EpaDockInp.Read(back);
        Assert.Equal(0, EpaDockInp.TakeExtras(a, b, Target(net)));
        Assert.True(EpaDockInp.Same(a, b, 0.011));
    }

    [Fact]
    public void 조건1_같은_관망_가리기()
    {
        string inp0 = Net().ToInp();
        var a = EpaDockInp.Read(inp0);
        Assert.True(EpaDockInp.Same(a, EpaDockInp.Read(inp0.Replace("\n", "\r\n")), 0.011));
        Assert.False(EpaDockInp.Same(a, EpaDockInp.Read(Line(inp0, "[JUNCTIONS]", "J1", "J1\t101\t1")), 0.011));      // 값
        Assert.False(EpaDockInp.Same(a, EpaDockInp.Read(Line(inp0, "[COORDINATES]", "J1", "J1\t100\t0.5")), 0.011));   // 자리
        Assert.True(EpaDockInp.Same(a, EpaDockInp.Read(Line(inp0, "[COORDINATES]", "J1", "J1\t100.004\t0")), 0.011));  // 자릿수 차이
        Assert.False(EpaDockInp.Same(a, EpaDockInp.Read(Line(inp0, "[PIPES]", "P2", "P2\tJ2\tJ1\t100\t200\t130\t0\tOpen")), 0.011));      // 방향
        Assert.False(EpaDockInp.Same(a, EpaDockInp.Read(Line(inp0, "[TIMES]", "Duration", "Duration\t6:00")), 0.011));  // 나머지 칸
        Assert.False(EpaDockInp.Same(a, EpaDockInp.Read(Sec(inp0, "[VERTICES]", "P2\t150\t10")), 0.011));              // 꺾인 점
    }

    [Fact]
    public void 조건2_이름을_바꾸면_나머지_칸의_이름도()
    {
        var net = Net();
        net.Nodes[1].Props["InitQual"] = "0.4";
        net.Controls = "LINK P2 CLOSED IF NODE J2 BELOW 10";
        string inp0 = net.ToInp();
        var b = EpaDockInp.Read(inp0.Replace("J2", "K2"));
        var o = EpaDockInp.Renamed(b, new Dictionary<string, string> { ["K2"] = "J2" }, new Dictionary<string, string>());
        Assert.Equal("LINK P2 CLOSED IF NODE J2 BELOW 10", o.Extras["CONTROLS"]);
        Assert.Equal(0, EpaDockInp.TakeExtras(EpaDockInp.Read(inp0), o, Target(Net())));
    }

    [Fact]
    public void M3_받을_곳이_없는_칸은_못_받음으로_알리고_같은_관망_가리기에서는_안_봄()
    {
        var net = Net();
        string inp0 = net.ToInp();
        var sent = EpaDockInp.Read(inp0);
        Assert.DoesNotContain(sent.Extras.Keys, k => k.StartsWith("DESC|") || k.StartsWith("TAGS|") || k.StartsWith("DEMANDS|"));      // 캐드는 설명 · 꼬리표 · 범주를 안 씀
        string back = Line(inp0, "[JUNCTIONS]", "J1", "J1\t100\t1\t;EPANET 설명");
        back = Line(back, "[PIPES]", "P2", "P2\tJ1\tJ2\t100\t200\t130\t0\tOpen\t;관 설명");
        back = Sec(back, "[TAGS]", "NODE\tJ1\t꼬리A\nLINK\tP2\t꼬리B");
        back = Sec(back, "[DEMANDS]", "J2\t1.5\t\t;주거\nJ2\t0.5\tPX\t;상가");
        back = Line(back, "[OPTIONS]", "Hydraulics", "Hydraulics\tSave\tx.hyd");
        back = Sec(back, "[REACTIONS]", "Order Tank\t0");
        var b = EpaDockInp.Read(back);
        Assert.Contains("J2", b.MultiDemand);
        Assert.Equal(2.0, b.Junctions["J2"].Demand, 9);      // 범주가 여럿이면 기본 수요의 합
        var t = Target(Net());
        EpaDockInp.TakeExtras(sent, b, t);
        foreach (string k in new[] { "DESC|N|J1", "DESC|L|P2", "TAGS|N|J1", "TAGS|L|P2", "DEMANDS|J2", "OPTIONS|HYDRAULICS", "REACTIONS|ORDER TANK" }) Assert.Contains(k, t.Lost);
        string text = EpaDockInp.LostText(t.Lost);
        _o.WriteLine(text);
        Assert.Contains("설명 2", text);
        Assert.Contains("[TAGS] 꼬리표 2", text);
        Assert.Contains("[OPTIONS] HYDRAULICS", text);
        Assert.Contains("[REACTIONS] ORDER TANK", text);
        // 알림 전용 칸만 다르면 같은 관망(받은 뒤 다시 읽히지 않음 — EPANET 의 설명을 곧바로 지우지 않게)
        Assert.True(EpaDockInp.Same(sent, EpaDockInp.Read(Line(Sec(inp0, "[TAGS]", "NODE\tJ1\t꼬리A"), "[JUNCTIONS]", "J1", "J1\t100\t1\t;설명")), 0.011));
        // 이름을 바꾸면 알림 전용 칸 · 범주 여럿 표시도
        var r = EpaDockInp.Renamed(b, new Dictionary<string, string> { ["J2"] = "K2", ["J1"] = "K1" }, new Dictionary<string, string> { ["P2"] = "Q2" });
        Assert.Contains("K2", r.MultiDemand);
        Assert.True(r.Extras.ContainsKey("DESC|N|K1") && r.Extras.ContainsKey("DESC|L|Q2") && r.Extras.ContainsKey("TAGS|L|Q2") && r.Extras.ContainsKey("DEMANDS|K2"));
    }

    [Fact]
    public void M3_Unbalanced_Continue_N_왕복()
    {
        var net = Net();
        string inp0 = net.ToInp();
        Assert.Contains("Continue 10", inp0);
        var b = EpaDockInp.Read(Line(inp0, "[OPTIONS]", "Unbalanced", "Unbalanced\tContinue 7"));
        var t = Target(net);
        Assert.Equal(1, EpaDockInp.TakeExtras(EpaDockInp.Read(inp0), b, t));
        Assert.Empty(t.Lost);
        Assert.Equal("Continue", net.Options.Unbalanced);
        string inp1 = net.ToInp();
        Assert.Contains("Continue 7", inp1);
        Assert.Equal(0, EpaDockInp.TakeExtras(EpaDockInp.Read(inp1), b, Target(net)));      // 다시 보낸 것 = 받은 것
        // Stop 으로 → N 은 지움 · «Continue»(N 없음) = «Continue 10»
        Assert.Equal(1, EpaDockInp.TakeExtras(EpaDockInp.Read(inp1), EpaDockInp.Read(Line(inp1, "[OPTIONS]", "Unbalanced", "Unbalanced\tStop")), Target(net)));
        Assert.Equal("Stop", net.Options.Unbalanced);
        Assert.False(net.Options.Extra.ContainsKey("Unbalanced N"));
        Assert.True(EpaDockInp.Same(EpaDockInp.Read(inp0), EpaDockInp.Read(Line(inp0, "[OPTIONS]", "Unbalanced", "Unbalanced\tContinue")), 0.011));
    }

    [Fact]
    public void L1_양쪽이_고친_칸은_EPANET_값으로_덮고_알림()
    {
        var net = Net();
        net.Options.Trials = 40;
        string inp0 = net.ToInp();
        var sent = EpaDockInp.Read(inp0);
        var b = EpaDockInp.Read(Line(Line(inp0, "[OPTIONS]", "Trials", "Trials\t77"), "[OPTIONS]", "Accuracy", "Accuracy\t0.005"));
        // 캐드: Trials 55(양쪽이 고침) · Accuracy 그대로(EPANET 만 고침)
        var cad = Net(); cad.Options.Trials = 55;
        var t = Target(Net());
        Assert.Equal(2, EpaDockInp.TakeExtras(sent, b, t, EpaDockInp.Read(cad.ToInp())));
        _o.WriteLine(string.Join(" / ", t.Overwrote));
        Assert.Single(t.Overwrote);
        Assert.Contains("TRIALS", t.Overwrote[0]);
        Assert.Contains("«55»", t.Overwrote[0]);
        Assert.Contains("«77»", t.Overwrote[0]);
        Assert.Equal(77, t.Options.Trials);      // 이김 규칙은 그대로 — EPANET 값
        // 캐드가 안 고쳤으면 알림 없음
        var t2 = Target(Net());
        EpaDockInp.TakeExtras(sent, b, t2, EpaDockInp.Read(net.ToInp()));
        Assert.Empty(t2.Overwrote);
    }

    /// <summary>
    /// ★[검토 1206 N1] EPANET 이 같은 EXPORT 파일을 다시 쓰는 도중에 읽은 글(검토자 재현: 35 · 50 · 70% 에서 자름 — 패턴 · 제어 · 규칙 · 꺾인 점이 지워진 것으로 받고
    /// 줄 가운데서 잘린 제어 글을 고침으로 받았다) = 끝이 [END] 가 아님 → 받는 쪽(Pull)이 안 받는다. 다 쓴 글은 끝의 빈 줄 · 공백 · CRLF 와 무관하게 받음.
    /// </summary>
    [Theory]
    [InlineData(0.35)]
    [InlineData(0.5)]
    [InlineData(0.7)]
    [InlineData(0.999)]
    public void N1_끝이_END_가_아닌_INP_는_쓰는_도중의_것(double frac)
    {
        var net = Net();
        net.Patterns.Add(new HydroPattern { Id = "PQ", Mult = new() { 1, 1.5, 0.5 } });
        net.Controls = "LINK P2 CLOSED AT TIME 2";
        net.Rules = "RULE 1\nIF NODE J2 PRESSURE BELOW 10\nTHEN LINK P2 STATUS IS CLOSED";
        string full = EpaDockInp.WithVertices(net.ToInp(), new List<(string, IReadOnlyList<P2>)> { ("P2", new List<P2> { new(100, 0), new(150, 30), new(200, 0) }) });
        Assert.True(EpaDockInp.Whole(full));
        Assert.True(EpaDockInp.Whole(full.TrimEnd() + "\r\n\r\n  \t\n"));
        Assert.True(EpaDockInp.Whole(full.Replace("\n", "\r\n")));
        string torn = full.TrimEnd()[..(int)(full.TrimEnd().Length * frac)];
        Assert.False(EpaDockInp.Whole(torn));
        Assert.False(EpaDockInp.Whole(""));
    }
}
