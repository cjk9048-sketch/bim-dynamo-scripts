using System.Globalization;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class AnalysisLeakSplitTests
{
    private static HydroNet One()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "A", X = 0, Y = 0 });
        n.Nodes.Add(new HydroNode { Id = "B", X = 1000, Y = 0 });
        n.Pipes.Add(new HydroPipe { Id = "P", From = "A", To = "B", Length = 1000, DiaMm = 150 });
        return n;
    }

    private static double V(Dictionary<string, double> d, string id) => d.TryGetValue(id, out double v) ? v : 0;

    /// <summary>시험용 누수 결과 — 계수(L/s/m^N1) · 계수를 셀 때 쓴 절점 수압(m).</summary>
    private static LeakEmitterResult Em(double n1, Dictionary<string, double> coef, Dictionary<string, double>? pressureM = null, string category = "파열누수")
    {
        var r = new LeakEmitterResult { N1 = n1, Category = category };
        foreach (var (k, v) in coef) r.NodeEmitter[k] = v;
        foreach (var (k, v) in pressureM ?? new()) r.PressureM[k] = v;
        return r;
    }

    private static BackgroundLeakResult Bg(double n1, Dictionary<string, double> coef, double? avgPressureM = null)
    {
        var r = new BackgroundLeakResult { N1 = n1, AvgPressureM = avgPressureM };
        foreach (var (k, v) in coef) r.NodeEmitter[k] = v;
        return r;
    }

    private static double Ev(HydroNet net, string id) => net.Node(id)!.Props.TryGetValue("Emitter", out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : 0;

    [Fact]
    public void 배경누수_BABE_손셈_관_하나()
    {
        // 손셈: 배수관 1 km · 급수전 20 · 옥내관(계량기 뒤) 0.08 km · ICF 2
        //   C = 2 × (1 × 9.6 + 20 × 0.6 + 0.08 × 16.0) = 2 × 22.88 = 45.76 L/일/m
        //   emitter = 45.76 ÷ 86400 = 5.2963e-4 L/s/m → 양 끝에 반씩 2.6481e-4
        //   평균 수압 50 m → 45.76 × 50 = 2288 L/일 = 2.288 ㎥/일
        var r = LeakSplit.Background(One(), new BackgroundLeakInput
        {
            Connections = new() { ["P"] = 20 }, InhouseKm = new() { ["P"] = 0.08 }, AvgPressureM = 50,
        });
        Assert.Equal(45.76, r.PipeLpdPerM["P"], 9);
        Assert.Equal(45.76 / 86400 / 2, V(r.NodeEmitter, "A"), 12);
        Assert.Equal(45.76 / 86400 / 2, V(r.NodeEmitter, "B"), 12);
        Assert.Equal(2.288, r.ExpectedM3PerDay!.Value, 9);
        Assert.Equal(2.0, r.Icf);
        Assert.Equal(1.0, r.N1);
        Assert.True(r.Balanced);
    }

    [Fact]
    public void 배경누수_총계는_관별_값을_뺀_나머지를_길이_비로_나누고_합이_맞는다()
    {
        // 급수전 총 40 · P1 에 10 → 나머지 30 을 P2(200) · P3(100) 에 20 · 10 / 옥내관 총 0.4 km → 0.1 · 0.2 · 0.1
        //   C: P1 = 2(0.96 + 6 + 1.6) = 17.12 · P2 = 2(1.92 + 12 + 3.2) = 34.24 · P3 = 17.12 → ΣC 68.48
        //   절점: P1 은 한 끝이 배수지 → J1 17.12 / P2 → J1 · J2 17.12 / P3 → J2 · J3 8.56 (÷ 86400)
        var net = AnalysisDemandSplitTests.Net();
        var r = LeakSplit.Background(net, new BackgroundLeakInput { TotalConnections = 40, Connections = new() { ["P1"] = 10 }, TotalInhouseKm = 0.4 });
        Assert.Equal(20, r.PipeConnections["P2"], 9);
        Assert.Equal(10, r.PipeConnections["P3"], 9);
        Assert.Equal(0.2, r.PipeInhouseKm["P2"], 9);
        Assert.Equal(17.12, r.PipeLpdPerM["P1"], 9);
        Assert.Equal(34.24, r.PipeLpdPerM["P2"], 9);
        Assert.Equal(68.48, r.SumLpdPerM, 9);
        Assert.Equal(34.24 / 86400, V(r.NodeEmitter, "J1"), 12);
        Assert.Equal(25.68 / 86400, V(r.NodeEmitter, "J2"), 12);
        Assert.Equal(8.56 / 86400, V(r.NodeEmitter, "J3"), 12);
        Assert.Equal(0, V(r.NodeEmitter, "R"));
        Assert.False(r.PipeLpdPerM.ContainsKey("PU"));
        Assert.Equal(68.48, r.EmitterLpdPerM, 9);
        Assert.True(r.Balanced);
        Assert.Null(r.ExpectedM3PerDay);
    }

    [Fact]
    public void 배경누수_N1_이_1_이_아니면_평균_수압에서_누수량이_같게_계수를_맞추고_관망에_넣는다()
    {
        // N1 1.5 · 평균 수압 36 m → 배율 36^(−0.5) = 1/6 → 계수 × 36^1.5 = C × 36 / 86400(36 m 에서 1차 식과 같은 누수)
        var net = One();
        net.Options.FlowUnits = "CMD";
        var r = LeakSplit.Background(net, new BackgroundLeakInput { N1 = 1.5, AvgPressureM = 36, Connections = new() { ["P"] = 20 }, InhouseKm = new() { ["P"] = 0.08 } });
        Assert.Equal(1.0 / 6, r.Scale, 12);
        double leakAt36 = r.NodeEmitter.Values.Sum() * Math.Pow(36, 1.5) * 86400 / 1000;     // ㎥/일
        Assert.Equal(r.ExpectedM3PerDay!.Value, leakAt36, 9);
        Assert.Equal(45.76 * 36 / 1000, leakAt36, 9);
        Assert.True(r.Balanced);
        // 관망에 넣기: 흐름 단위 CMD(1 L/s = 86.4 ㎥/일)로 바꾼 계수 · Emitter Exponent
        LeakSplit.ApplyAll(net, r.N1, background: r);
        double put = double.Parse(net.Node("A")!.Props["Emitter"], CultureInfo.InvariantCulture);
        Assert.Equal(r.NodeEmitter["A"] * 86.4, put, 9);
        Assert.Equal("1.5", net.Options.Extra["Emitter Exponent"]);
        string inp = net.ToInp();
        Assert.Contains("[EMITTERS]", inp);
        Assert.Contains("Emitter Exponent\t1.5", inp);
        Assert.DoesNotContain(LeakSplit.LeakMark, inp);                  // 표식은 INP 에 안 쓰임
        // O3: 평균 수압 하나로 맞춘다는 알림
        Assert.Contains(r.Warnings, w => w.Contains("평균 수압 36 m 하나로"));
    }

    [Fact]
    public void 옥내관_길이가_없으면_급수전_하나당_4m_로_세고_알린다_M9()
    {
        // 급수전 20 × 4 m = 0.08 km → 첫 손셈과 같은 C 45.76 L/일/m
        var r = LeakSplit.Background(One(), new BackgroundLeakInput { Connections = new() { ["P"] = 20 } });
        Assert.Equal(0.08, r.PipeInhouseKm["P"], 12);
        Assert.Equal(45.76, r.PipeLpdPerM["P"], 9);
        Assert.Contains(r.Warnings, w => w.Contains("옥내관(계량기 뒤) 길이 없음") && w.Contains("4 m"));
        // 급수전당 길이를 바꾸면 그 값으로: 10 m → 0.2 km → C = 2 × (9.6 + 12 + 3.2) = 49.6
        var t = LeakSplit.Background(One(), new BackgroundLeakInput { Connections = new() { ["P"] = 20 }, InhouseMPerConnection = 10 });
        Assert.Equal(49.6, t.PipeLpdPerM["P"], 9);
        // 옥내관 길이를 주면 기본값을 안 씀(알림 없음)
        var g = LeakSplit.Background(One(), new BackgroundLeakInput { Connections = new() { ["P"] = 20 }, InhouseKm = new() { ["P"] = 0 } });
        Assert.Equal(0, g.PipeInhouseKm["P"]);
        Assert.DoesNotContain(g.Warnings, w => w.Contains("옥내관(계량기 뒤) 길이 없음"));
    }

    [Fact]
    public void 파열_일괄_누수는_절점_수압으로_emitter_계수로_바꾸고_합이_맞는다_M10()
    {
        // 파열 1 L/s → J1 0.75 · J2 0.25. J1 수압 25 m(해석 결과) · J2 는 수압 없음 → 평균 16 m
        //   N1 1 → C(J1) = 0.75 ÷ 25 = 0.03 · C(J2) = 0.25 ÷ 16 = 0.015625 → 그 수압에서 Σ C × P = 1 L/s
        var burst = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), new Dictionary<string, double> { ["P1"] = 2, ["P2"] = 1 }, 86.4);
        var e = LeakSplit.ToEmitters(burst, 1.0, new Dictionary<string, double> { ["J1"] = 25 }, 16);
        Assert.Equal("파열누수", e.Category);
        Assert.Equal(0.03, e.NodeEmitter["J1"], 12);
        Assert.Equal(0.015625, e.NodeEmitter["J2"], 12);
        Assert.Equal(16, e.PressureM["J2"]);
        Assert.Equal(1, e.OutputLps, 9);
        Assert.True(e.Balanced);
        Assert.Contains(e.Warnings, w => w.Contains("평균 수압 16 m"));
        // N1 1.5 → C = q ÷ P^1.5 : J1 = 0.75 ÷ 125 = 0.006
        var e15 = LeakSplit.ToEmitters(burst, 1.5, new Dictionary<string, double> { ["J1"] = 25, ["J2"] = 16 });
        Assert.Equal(0.006, e15.NodeEmitter["J1"], 12);
        Assert.Equal(0.25 / 64, e15.NodeEmitter["J2"], 12);
        Assert.True(e15.Balanced);
        // 수압이 하나도 없으면 못 바꾼 양으로(합 보존)
        var none = LeakSplit.ToEmitters(LeakSplit.Uniform(AnalysisDemandSplitTests.Net(), 345.6));
        Assert.Empty(none.NodeEmitter);
        Assert.Equal(4, none.LostLps, 9);
        Assert.True(none.Balanced);
        Assert.Contains(none.Warnings, w => w.Contains("못 바꾼 절점 4곳"));
        // 배경 계수와 더해 관망에 넣기(LPS) — J1 = 배경 + 파열
        var net = AnalysisDemandSplitTests.Net();
        var bg = LeakSplit.Background(net, new BackgroundLeakInput { TotalConnections = 40, TotalInhouseKm = 0.4 });
        var notes = LeakSplit.ApplyAll(net, 1.0, background: bg, burst: e);
        double j1 = double.Parse(net.Node("J1")!.Props["Emitter"], CultureInfo.InvariantCulture);
        Assert.Equal(bg.NodeEmitter["J1"] + 0.03, j1, 9);
        Assert.Equal("1", net.Options.Extra["Emitter Exponent"]);
        Assert.False(net.Node("R")!.Props.ContainsKey("Emitter"));
        Assert.DoesNotContain(notes, n => n.Contains("바꾸지 않음"));          // 표식 없는 emitter 가 없어 지수를 N1 으로 바꿈
        // 빈 입력 · 음수
        var empty = LeakSplit.ToEmitters(new DemandSplitResult(), double.NaN);
        Assert.Equal(1.0, empty.N1);
        Assert.Contains(empty.Warnings, w => w.Contains("바꿀 절점 누수 없음"));
    }

    [Fact]
    public void 누수_emitter_는_표식을_달고_다시_넣을_때_앞_누수만_지우고_소화전_emitter_와_지수는_지킨다_L2()
    {
        var net = AnalysisDemandSplitTests.Net();
        net.Node("J3")!.Props["Emitter"] = "0.8";                       // 소화전(표식 없음)
        net.Options.Extra["Emitter Exponent"] = "0.5";
        // 지수 0.5 + 소화전 → 지수 그대로 · 누수 계수는 평균 수압 25 m 에서 같은 양이 되게 C × 25^(1 − 0.5) = 5C
        var first = new Dictionary<string, double> { ["J1"] = 0.001, ["J2"] = 0.002, ["J3"] = 0.003 };
        var n1 = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, first), avgPressureM: 25);
        Assert.Equal("0.8", net.Node("J3")!.Props["Emitter"]);           // 덮지 않음
        Assert.False(net.Node("J3")!.Props.ContainsKey(LeakSplit.LeakMark));
        Assert.Equal("0.5", net.Options.Extra["Emitter Exponent"]);      // 소화전이 있어 지수 그대로
        Assert.Contains(n1, n => n.Contains("Emitter Exponent 가 0.5") && n.Contains("바꾸지 않음"));
        Assert.Contains(n1, n => n.Contains("다른 emitter(소화전 등)가 이미 있는 절점 1곳"));
        Assert.Equal("0.005", net.Node("J1")!.Props["Emitter"]);
        Assert.Equal("0.005|N1=1|파열=0.001@25", net.Node("J1")!.Props[LeakSplit.LeakMark]);   // 넣은 값|N1|갈래=계수@기준 수압
        // 다시 넣기: J2 만 → 앞 누수 J1 은 지움 · J2 는 새 값(0.005 × 5) · 소화전 J3 그대로
        var n2 = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J2"] = 0.005 }), avgPressureM: 25);
        Assert.False(net.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.False(net.Node("J1")!.Props.ContainsKey(LeakSplit.LeakMark));
        Assert.Equal("0.025", net.Node("J2")!.Props["Emitter"]);
        Assert.Equal("0.8", net.Node("J3")!.Props["Emitter"]);
        Assert.Contains(n2, n => n.Contains("앞서 넣은 누수 emitter 2곳"));
        // 사용자가 손댄 누수 emitter(표식과 값이 다름)는 그대로 두고 그 위에 더하지 않음
        net.Node("J2")!.Props["Emitter"] = "0.009";
        var n3 = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J2"] = 0.004 }), avgPressureM: 25);
        Assert.Equal("0.009", net.Node("J2")!.Props["Emitter"]);
        Assert.Contains(n3, n => n.Contains("표식과 값이 다른 emitter 1곳"));
        // 다른 emitter 가 없으면 지수를 N1 로 맞추고 알림
        var clean = AnalysisDemandSplitTests.Net();
        clean.Options.Extra["Emitter Exponent"] = "0.5";
        var n4 = LeakSplit.ApplyAll(clean, 1.5, burst: Em(1.5, new() { ["J1"] = 0.001 }));
        Assert.Equal("1.5", clean.Options.Extra["Emitter Exponent"]);
        Assert.Contains(n4, n => n.Contains("0.5 → 1.5"));
        // L-d: 지수를 N1 으로 바꾸면 이후 넣는 소화전 emitter 도 그 지수를 따른다고 알림
        Assert.Contains(n4, n => n.Contains("0.5 → 1.5") && n.Contains("이후 넣는 소화전 emitter 도 이 지수를 따름(EPANET 지수는 관망에 하나)"));
        // 빈 결과: 그 갈래의 앞 누수만 지움
        var n5 = LeakSplit.ApplyAll(clean, 1.5, burst: Em(1.5, new()));
        Assert.False(clean.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.Contains(n5, n => n.Contains("넣을 누수 emitter 없음"));
    }

    [Fact]
    public void 지수_옵션이_비어_있으면_0_5_로_읽어_소화전이_있으면_지수를_안_바꾼다_N1()
    {
        // 소화전 계수 2.0 · 옵션 빈칸(EPANET 처음 값 0.5) · N1 = 1 → 지수를 «1»로 적지 않음(30 m 에서 10.95 → 60 L/s 로 바뀌지 않게) + 알림
        var net = AnalysisDemandSplitTests.Net();
        net.Node("J3")!.Props["Emitter"] = "2.0";
        Assert.Equal("", net.Options.Ex("Emitter Exponent"));
        var notes = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }));
        Assert.Equal("", net.Options.Ex("Emitter Exponent"));
        Assert.DoesNotContain("Emitter Exponent\t1", net.ToInp());
        Assert.Contains(notes, n => n.Contains("빈칸(EPANET 처음 값 0.5)") && n.Contains("바꾸지 않음"));
        // 기준 수압이 없으면 계수를 맞출 수 없어 넣지 않음(조용히 틀린 양을 넣지 않게)
        Assert.False(net.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.Contains(notes, n => n.Contains("기준 수압이 없어") && n.Contains("몫 1개"));
        // 소화전이 없으면 빈칸 → N1 으로 바꾸고 알림 · N1 = 0.5 이면 같은 지수라 알림 없음
        var clean = AnalysisDemandSplitTests.Net();
        var c1 = LeakSplit.ApplyAll(clean, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }));
        Assert.Equal("1", clean.Options.Extra["Emitter Exponent"]);
        Assert.Contains(c1, n => n.Contains("빈칸(EPANET 처음 값 0.5) → 1") && n.Contains("이후 넣는 소화전 emitter 도 이 지수를 따름"));   // L-d
        var half = AnalysisDemandSplitTests.Net();
        half.Node("J3")!.Props["Emitter"] = "2.0";
        var h = LeakSplit.ApplyAll(half, 0.5, burst: Em(0.5, new() { ["J1"] = 0.01 }));
        Assert.Equal("0.01", half.Node("J1")!.Props["Emitter"]);
        Assert.DoesNotContain(h, n => n.Contains("Emitter Exponent"));
        // 못 읽는 옵션 → 0.5 로 봄
        var odd = AnalysisDemandSplitTests.Net();
        odd.Node("J3")!.Props["Emitter"] = "2.0";
        odd.Options.Extra["Emitter Exponent"] = "abc";
        Assert.Contains(LeakSplit.ApplyAll(odd, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }), avgPressureM: 30), n => n.Contains("못 읽음"));
    }

    [Fact]
    public void 지수가_부딪치면_계수를_기준_수압에서_같은_양이_되게_바꿔_넣는다_N5()
    {
        // 지수 0.5 · 소화전 · N1 = 1 · 계수 0.01 · P = 30 m → C' = 0.01 × 30^0.5 = 0.054772 → EPANET(지수 0.5) 누수 = C' × 30^0.5 = 0.300 L/s
        var net = AnalysisDemandSplitTests.Net();
        net.Node("J3")!.Props["Emitter"] = "2.0";
        net.Options.Extra["Emitter Exponent"] = "0.5";
        var notes = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }), refPressureM: new Dictionary<string, double> { ["J1"] = 30 });
        double c = double.Parse(net.Node("J1")!.Props["Emitter"], CultureInfo.InvariantCulture);
        Assert.Equal(0.01 * Math.Sqrt(30), c, 9);
        Assert.Equal(0.300, c * Math.Pow(30, 0.5), 9);                   // 해석이 셀 누수(지수 0.5 · 30 m)
        Assert.Equal("0.5", net.Options.Extra["Emitter Exponent"]);
        Assert.Contains(notes, n => n.Contains("C × P^(1 − 0.5)"));
        // 절점 수압이 없으면 평균 수압으로(알림) · 흐름 단위 CMD 면 단위도 바꿔 적음
        var cmd = AnalysisDemandSplitTests.Net();
        cmd.Options.FlowUnits = "CMD";
        cmd.Node("J3")!.Props["Emitter"] = "2.0";
        cmd.Options.Extra["Emitter Exponent"] = "0.5";
        var n2 = LeakSplit.ApplyAll(cmd, 1.0, uniform: Em(1.0, new() { ["J2"] = 0.01 }, category: "누수"), avgPressureM: 16);
        Assert.Equal(0.01 * 4 * 86.4, double.Parse(cmd.Node("J2")!.Props["Emitter"], CultureInfo.InvariantCulture), 9);
        Assert.Contains(n2, n => n.Contains("평균 수압 16 m"));
        // 파열 갈래는 계수를 셀 때 쓴 절점 수압을 기준으로 — 그 수압에서 넣은 누수량 그대로
        var burst = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), new Dictionary<string, double> { ["P1"] = 2, ["P2"] = 1 }, 86.4);
        var em = LeakSplit.ToEmitters(burst, 1.0, new Dictionary<string, double> { ["J1"] = 25, ["J2"] = 36 });
        var hyd = AnalysisDemandSplitTests.Net();
        hyd.Node("J3")!.Props["Emitter"] = "2.0";
        LeakSplit.ApplyAll(hyd, 1.0, burst: em);
        double q1 = double.Parse(hyd.Node("J1")!.Props["Emitter"], CultureInfo.InvariantCulture) * Math.Sqrt(25);
        double q2 = double.Parse(hyd.Node("J2")!.Props["Emitter"], CultureInfo.InvariantCulture) * Math.Sqrt(36);
        Assert.Equal(0.75, q1, 9);
        Assert.Equal(0.25, q2, 9);
        // 배경 갈래는 입력의 평균 수압이 기준
        var bgNet = One();
        bgNet.Node("A")!.Props["Emitter"] = "1.0";
        var bg = LeakSplit.Background(bgNet, new BackgroundLeakInput { Connections = new() { ["P"] = 20 }, InhouseKm = new() { ["P"] = 0.08 }, AvgPressureM = 49 });
        Assert.Equal(49, bg.AvgPressureM);
        LeakSplit.ApplyAll(bgNet, bg.N1, background: bg);
        double qb = double.Parse(bgNet.Node("B")!.Props["Emitter"], CultureInfo.InvariantCulture) * Math.Sqrt(49);
        Assert.Equal(bg.NodeEmitter["B"] * 49, qb, 9);                    // Emitter 글은 소수 12자리
    }

    [Fact]
    public void 누수_표식을_사용자_값_HydroEdits_에도_남겨_관망을_다시_만들어도_앞_누수를_지운다()
    {
        var net = AnalysisDemandSplitTests.Net();
        var edits = new HydroEdits();
        LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.001, ["J2"] = 0.002 }));
        var k1 = LeakSplit.KeepInEdits(net, edits);
        Assert.Equal("0.001", edits.Nodes["J1"].Extra["Emitter"]);
        Assert.Equal("0.001|N1=1|파열=0.001@", edits.Nodes["J1"].Extra[LeakSplit.LeakMark]);     // 기준 수압 없음 = «@» 뒤 빈칸
        Assert.Equal(HydroEdits.AtText((100, 0)), edits.Nodes["J1"].At);
        Assert.Contains(k1, n => n.Contains("2곳"));
        // 관망을 새로 만들고(표식 없음) 사용자 값을 넣으면 표식이 돌아온다 → 다시 넣을 때 앞 누수로 알아보고 지움
        var again = AnalysisDemandSplitTests.Net();
        Assert.Empty(edits.Apply(again));
        Assert.Equal("0.001|N1=1|파열=0.001@", again.Node("J1")!.Props[LeakSplit.LeakMark]);
        var n2 = LeakSplit.ApplyAll(again, 1.0, burst: Em(1.0, new() { ["J2"] = 0.003 }));
        Assert.Contains(n2, n => n.Contains("앞서 넣은 누수 emitter 2곳"));
        Assert.False(again.Node("J1")!.Props.ContainsKey("Emitter"));
        var k2 = LeakSplit.KeepInEdits(again, edits);
        Assert.False(edits.Nodes.ContainsKey("J1"));                     // 남은 것이 없으면 그 절점 값을 뺌
        Assert.Equal("0.003", edits.Nodes["J2"].Extra["Emitter"]);
        Assert.Contains(k2, n => n.Contains("앞 누수 emitter 1곳"));
        // 다른 사용자 값(표고)이 있는 절점은 누수 칸만 뗌
        edits.Nodes["J2"].Elev = 12;
        LeakSplit.ApplyAll(again, 1.0, burst: Em(1.0, new()));
        LeakSplit.KeepInEdits(again, edits);
        Assert.Equal(12, edits.Nodes["J2"].Elev);
        Assert.False(edits.Nodes["J2"].Extra.ContainsKey("Emitter"));
        Assert.Empty(LeakSplit.KeepInEdits(new HydroNet(), new HydroEdits()));
    }

    [Fact]
    public void 누수는_ApplyAll_하나로_넣고_배경_뒤_파열을_넣어도_둘_다_남고_배경만_다시_넣으면_파열은_그대로_M_b()
    {
        // 손셈(LPS · 지수 같음 → 계수 그대로 더함): 배경 J1 0.005 → 파열 J1 0.001 · J2 0.003 더함 → J1 0.006 · J2 0.003
        var net = AnalysisDemandSplitTests.Net();
        LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new() { ["J1"] = 0.005 }));
        Assert.Equal(0.005, Ev(net, "J1"), 12);
        var nb = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.001, ["J2"] = 0.003 }));
        Assert.Equal(0.006, Ev(net, "J1"), 12);                         // 배경이 지워지지 않음(3차 검토 장면: 배경 → 없음)
        Assert.Equal(0.003, Ev(net, "J2"), 12);
        Assert.Equal("0.006|N1=1|배경=0.005@;파열=0.001@", net.Node("J1")!.Props[LeakSplit.LeakMark]);
        Assert.Contains(nb, n => n.Contains("이번에 넣지 않은 갈래(배경)의 앞 몫은 그대로 남김"));
        // 배경만 다시(0.002): 배경 몫만 바뀜 → J1 = 0.002 + 0.001 = 0.003 · 파열만 있는 J2 는 글까지 그대로
        string j2Mark = net.Node("J2")!.Props[LeakSplit.LeakMark];
        var nr = LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new() { ["J1"] = 0.002 }));
        Assert.Equal(0.003, Ev(net, "J1"), 12);
        Assert.Equal("0.003", net.Node("J2")!.Props["Emitter"]);
        Assert.Equal(j2Mark, net.Node("J2")!.Props[LeakSplit.LeakMark]);
        Assert.Contains(nr, n => n.Contains("이번 갈래(배경)의 몫을 지우고 다시 넣음"));
        // 빈 배경 결과 → 배경 몫만 빠짐(J1 = 파열 0.001)
        LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new()));
        Assert.Equal(0.001, Ev(net, "J1"), 12);
        Assert.Equal(0.003, Ev(net, "J2"), 12);
        // 갈래를 하나도 안 주면 지우는 것이 없음(앞 몫 그대로 다시 씀)
        LeakSplit.ApplyAll(net, 1.0);
        Assert.Equal(0.001, Ev(net, "J1"), 12);
        // 세 갈래를 한 번에: 합 보존 — 관망 Σ Emitter = Σ 배경 + Σ 파열 + Σ 일괄
        var all = AnalysisDemandSplitTests.Net();
        var bg = Bg(1.0, new() { ["J1"] = 0.004, ["J2"] = 0.002 });
        var bu = Em(1.0, new() { ["J2"] = 0.001 });
        var un = Em(1.0, new() { ["J1"] = 0.0005, ["J2"] = 0.0005, ["J3"] = 0.0005 }, category: "누수");
        LeakSplit.ApplyAll(all, 1.0, bg, bu, un);
        Assert.Equal(0.0045, Ev(all, "J1"), 12);
        Assert.Equal(0.0035, Ev(all, "J2"), 12);
        Assert.Equal(0.0005, Ev(all, "J3"), 12);
        double sum = all.Nodes.Sum(n => Ev(all, n.Id));
        Assert.Equal(bg.NodeEmitter.Values.Sum() + bu.NodeEmitter.Values.Sum() + un.NodeEmitter.Values.Sum(), sum, 12);
    }

    [Fact]
    public void ApplyAll_경계_N1_이_다른_결과는_빼고_앞_갈래의_N1_이_다르면_지운다_M_b_F1()
    {
        var net = AnalysisDemandSplitTests.Net();
        // 결과의 N1(1.5)이 넣는 N1(1.0)과 다름 → 그 갈래만 빼고 알림 · 배경은 넣음
        var n1 = LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new() { ["J1"] = 0.002 }), burst: Em(1.5, new() { ["J2"] = 0.001 }));
        Assert.Equal(0.002, Ev(net, "J1"), 12);
        Assert.False(net.Node("J2")!.Props.ContainsKey("Emitter"));
        Assert.Contains(n1, n => n.Contains("파열 N1 1.5 ≠ 1 — 이번 파열은 빼고 앞 파열 몫 그대로 둠"));
        // 다른 N1 으로 다른 갈래를 넣으면 앞 갈래(배경 · N1 1)는 섞을 수 없어 지우고 알림
        var n2 = LeakSplit.ApplyAll(net, 1.5, burst: Em(1.5, new() { ["J2"] = 0.001 }));
        Assert.False(net.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.Equal(0.001, Ev(net, "J2"), 12);
        Assert.Contains(n2, n => n.Contains("앞서 넣은 갈래(배경)는 N1 이 달라 지움"));
        // N1 · 평균 수압이 숫자가 아님 → 처음 값 · 안 씀(예외 없이 알림)
        var n3 = LeakSplit.ApplyAll(AnalysisDemandSplitTests.Net(), double.NaN, burst: Em(1.0, new() { ["J1"] = 0.001 }), avgPressureM: -3);
        Assert.Contains(n3, n => n.Contains("N1 이 0 이하이거나 숫자가 아님"));
        Assert.Contains(n3, n => n.Contains("평균 수압이 0 이하이거나 숫자가 아님"));
        // 옛 꼴 표식(값만) → 통째로 지우고 알림
        var old = AnalysisDemandSplitTests.Net();
        old.Node("J1")!.Props["Emitter"] = "0.007";
        old.Node("J1")!.Props[LeakSplit.LeakMark] = "0.007";
        var n4 = LeakSplit.ApplyAll(old, 1.0, burst: Em(1.0, new() { ["J2"] = 0.001 }));
        Assert.False(old.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.Contains(n4, n => n.Contains("옛 꼴이거나 N1 을 못 읽는 누수 표식 1곳 — 통째로 지움"));
    }

    [Fact]
    public void N1_이_달라_빠진_갈래는_앞_몫을_지우지_않고_알림은_하나다_F1()
    {
        // 배경 J1 0.005(N1 1) → 다음에 배경 N1 1.5 · J1 0.002 를 넣으려 함 → 이번 배경은 빼고 앞 배경 0.005 그대로
        var net = AnalysisDemandSplitTests.Net();
        LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new() { ["J1"] = 0.005 }));
        string mark = net.Node("J1")!.Props[LeakSplit.LeakMark];
        var notes = LeakSplit.ApplyAll(net, 1.0, background: Bg(1.5, new() { ["J1"] = 0.002 }));
        Assert.Equal(0.005, Ev(net, "J1"), 12);
        Assert.Equal(mark, net.Node("J1")!.Props[LeakSplit.LeakMark]);
        Assert.Equal("배경 N1 1.5 ≠ 1 — 이번 배경은 빼고 앞 배경 몫 그대로 둠(같은 N1 으로 다시 셀 것)", Assert.Single(notes));   // 어긋난 알림 없음
        // 다른 갈래와 함께면: 파열은 넣고 배경은 앞 몫 그대로 · «넣지 않은 갈래(배경)» 알림을 겹쳐 내지 않음
        var n2 = LeakSplit.ApplyAll(net, 1.0, background: Bg(1.5, new() { ["J1"] = 0.002 }), burst: Em(1.0, new() { ["J1"] = 0.001 }));
        Assert.Equal(0.006, Ev(net, "J1"), 12);
        Assert.Contains(n2, n => n.Contains("이번 배경은 빼고 앞 배경 몫 그대로 둠"));
        Assert.Contains(n2, n => n.Contains("이번 갈래(파열)의 몫을 지우고 다시 넣음"));
        Assert.DoesNotContain(n2, n => n.Contains("이번에 넣지 않은 갈래(배경)"));
        Assert.DoesNotContain(n2, n => n.Contains("넣을 누수 emitter 없음"));
    }

    [Fact]
    public void 빠진_갈래의_앞_몫도_N1_이_달라_지워지면_알림을_한_줄로_낸다_G1()
    {
        // 배경 J1 0.005 를 N1 1.5 로 넣음 → ApplyAll(1.0, 배경 N1 1.5 · 파열 N1 1.0 J2 0.001)
        //   이번 배경은 N1 이 달라 빠지고, 앞 배경 몫(N1 1.5)도 넣는 N1(1)과 달라 지워짐 → J1 없음 · 파열 J2 0.001 · 지수 1.5 → 1
        var net = AnalysisDemandSplitTests.Net();
        LeakSplit.ApplyAll(net, 1.5, background: Bg(1.5, new() { ["J1"] = 0.005 }));
        Assert.Equal("1.5", net.Options.Ex("Emitter Exponent"));
        var notes = LeakSplit.ApplyAll(net, 1.0, background: Bg(1.5, new() { ["J1"] = 0.002 }), burst: Em(1.0, new() { ["J2"] = 0.001 }));
        Assert.False(net.Node("J1")!.Props.ContainsKey("Emitter"));
        Assert.False(net.Node("J1")!.Props.ContainsKey(LeakSplit.LeakMark));
        Assert.Equal(0.001, Ev(net, "J2"), 12);
        Assert.Equal("1", net.Options.Ex("Emitter Exponent"));
        // 배경 알림은 한 줄 — «그대로 둠»과 «지움»이 따로 나오지 않음
        Assert.Equal("이번 배경은 N1 이 달라(1.5 ≠ 1) 빼고, 앞 배경 몫도 N1 이 달라 지움 — 지금 관망에 배경누수 없음(같은 N1 으로 다시 셀 것)",
            Assert.Single(notes, n => n.Contains("배경")));
        Assert.DoesNotContain(notes, n => n.Contains("몫 그대로 둠") || n.Contains("앞서 넣은 갈래("));
    }

    [Fact]
    public void 넣은_몫이_없으면_지수_칸을_건드리지_않는다_F2()
    {
        // 새 관망(지수 빈칸 · 소화전 없음) + 갈래 없음 · 빈 결과 · 관망에 없는 절점만 → 지수 빈칸 그대로(뒤에 넣는 소화전이 0.5 로 셈해지게)
        var net = AnalysisDemandSplitTests.Net();
        var a = LeakSplit.ApplyAll(net, 1.0);
        Assert.Equal("", net.Options.Ex("Emitter Exponent"));
        Assert.DoesNotContain(a, n => n.Contains("Emitter Exponent"));
        LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new()));
        Assert.Equal("", net.Options.Ex("Emitter Exponent"));
        var m = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["없는절점"] = 0.01 }));
        Assert.Equal("", net.Options.Ex("Emitter Exponent"));
        Assert.Contains(m, n => n.Contains("관망에 없거나 접합점이 아닌 절점 1곳"));
        // 넣은 몫이 있으면 그때 바꿈(빈칸 → 1)
        LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }));
        Assert.Equal("1", net.Options.Ex("Emitter Exponent"));
    }

    [Fact]
    public void 깨진_누수_표식은_N1_을_못_읽으면_통째로_지우고_읽지_못한_몫은_세어_알린다_F3()
    {
        var net = AnalysisDemandSplitTests.Net();
        // (a) «@» 없는 몫 · (b) N1 빈칸 · N1 못 읽음 · (c) 모르는 갈래 이름 · 수압 글이 숫자 아님
        void Put(string id, string ev, string mark) { net.Node(id)!.Props["Emitter"] = ev; net.Node(id)!.Props[LeakSplit.LeakMark] = mark; }
        Put("J1", "0.005", "0.005|N1=1|배경=0.005");
        Put("J2", "0.004", "0.004||배경=0.004@25");
        Put("J3", "0.003", "0.003|N1=abc|배경=0.003@25");
        Put("J4", "0.002", "0.002|N1=1|기타=0.001@;일괄=0.001@abc");
        var notes = LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.001 }));
        Assert.Equal(0.001, Ev(net, "J1"), 12);                         // 배경 몫(읽지 못함)은 빠지고 파열만
        Assert.False(net.Node("J2")!.Props.ContainsKey("Emitter"));        // N1 을 못 읽음 → 몫도 버림(다시 넣지 않음)
        Assert.False(net.Node("J3")!.Props.ContainsKey("Emitter"));
        Assert.False(net.Node("J4")!.Props.ContainsKey("Emitter"));
        Assert.Contains(notes, n => n.Contains("옛 꼴이거나 N1 을 못 읽는 누수 표식 2곳 — 통째로 지움"));
        Assert.Contains(notes, n => n.Contains("읽지 못한 누수 몫 3개 — 지움"));
        Assert.DoesNotContain(notes, n => n.Contains("이번에 넣지 않은 갈래"));
    }

    [Fact]
    public void 지수가_부딪칠_때_남긴_갈래도_표식의_기준_수압으로_다시_맞춘다_M_b_N5()
    {
        // 지수 0.5 · 소화전 · N1 1: 파열 J1 0.01 @ 30 m → 0.01 × √30 · 배경 J1 0.002 @ 평균 25 m → 0.002 × 5
        //   배경을 넣은 뒤 J1 = 0.01 × √30 + 0.01 = 0.064772… · 파열 몫은 표식(0.01@30)에서 다시 셈해 같은 값
        var net = AnalysisDemandSplitTests.Net();
        net.Node("J3")!.Props["Emitter"] = "2.0";
        net.Options.Extra["Emitter Exponent"] = "0.5";
        LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01 }, new() { ["J1"] = 30 }));
        Assert.Equal(0.01 * Math.Sqrt(30), Ev(net, "J1"), 9);
        LeakSplit.ApplyAll(net, 1.0, background: Bg(1.0, new() { ["J1"] = 0.002 }, 25));
        Assert.Equal(0.01 * Math.Sqrt(30) + 0.002 * 5, Ev(net, "J1"), 9);
        Assert.Equal("2.0", net.Node("J3")!.Props["Emitter"]);
        Assert.Equal("0.5", net.Options.Extra["Emitter Exponent"]);
    }

    [Fact]
    public void KeepInEdits_는_자리가_다른_옛_사용자_값에_누수를_붙이지_않고_알린다_L_c()
    {
        // J1 은 (100, 0) — 옛 사용자 값은 (100, 200)을 가리킴(설계 평면선을 고쳐 이름이 옮겨 감)
        var net = AnalysisDemandSplitTests.Net();
        LeakSplit.ApplyAll(net, 1.0, burst: Em(1.0, new() { ["J1"] = 0.01, ["J2"] = 0.02 }));
        var edits = new HydroEdits();
        edits.Nodes["J1"] = new HydroEdits.NodeEdit { Elev = 7, At = "100,200" };
        edits.Nodes["J2"] = new HydroEdits.NodeEdit { Elev = 9, At = "300.4,0" };   // 0.5 m 안 → 같은 자리
        var k = LeakSplit.KeepInEdits(net, edits);
        Assert.Empty(edits.Nodes["J1"].Extra);                            // 붙이지 않음
        Assert.Equal(7, edits.Nodes["J1"].Elev);
        Assert.Equal("0.02", edits.Nodes["J2"].Extra["Emitter"]);
        Assert.Contains(k, n => n.Contains("다른 자리를 가리키는 절점 1곳"));
        Assert.Contains(k, n => n.Contains("누수 emitter 1곳을 사용자 값"));
        // 자리 지문이 빈 옛 값은 자리를 안 보므로 붙임
        var e2 = new HydroEdits();
        e2.Nodes["J1"] = new HydroEdits.NodeEdit { Elev = 7 };
        LeakSplit.KeepInEdits(net, e2);
        Assert.Equal("0.01", e2.Nodes["J1"].Extra["Emitter"]);
    }

    [Fact]
    public void 배경누수_경계_빈_관망_ICF_0_음수_관별_합이_총계보다_큼()
    {
        var e = LeakSplit.Background(new HydroNet(), new BackgroundLeakInput());
        Assert.Empty(e.NodeEmitter);
        Assert.Contains(e.Warnings, w => w.Contains("배분할 관 없음"));
        var r = LeakSplit.Background(One(), new BackgroundLeakInput { Icf = 0, N1 = -1, AvgPressureM = -5, Connections = new() { ["P"] = -3 }, TotalInhouseKm = -1 });
        Assert.Equal(2.0, r.Icf);
        Assert.Equal(1.0, r.N1);
        Assert.Null(r.ExpectedM3PerDay);
        Assert.Equal(0, r.PipeConnections["P"]);
        Assert.Equal(2 * 9.6, r.PipeLpdPerM["P"], 9);           // 배수관 몫만
        Assert.True(r.Balanced);
        Assert.True(r.Warnings.Count >= 5);
        var over = LeakSplit.Background(AnalysisDemandSplitTests.Net(), new BackgroundLeakInput { TotalConnections = 5, Connections = new() { ["P1"] = 10 } });
        Assert.Contains(over.Warnings, w => w.Contains("총계(5)보다 큼"));
        Assert.Equal(0, over.PipeConnections["P2"]);
    }

    [Fact]
    public void 파열누수는_건수비_곱하기_연장비_점수를_총량에_맞춰_정규화한다()
    {
        // 건수 P1 2 · P2 1 · P3 0 (Σ 3) · 연장 100 · 200 · 100 (Σ 400)
        //   점수 P1 = 2/3 × 1/4 = 1/6 · P2 = 1/3 × 2/4 = 1/6 → 가이드북 식 그대로면 합이 총량의 1/3 뿐 → 정규화해 0.5 · 0.5
        //   총 86.4 ㎥/일 = 1 L/s → P1 0.5(한 끝이 배수지 → J1) · P2 0.5(J1 · J2 0.25)
        var counts = new Dictionary<string, double> { ["P1"] = 2, ["P2"] = 1, ["P3"] = 0, ["없는관"] = 5 };
        var r = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), counts, 86.4);
        Assert.Equal("파열누수", r.Category);
        Assert.Equal(0.5, V(r.PipeLps, "P1"), 9);
        Assert.Equal(0.5, V(r.PipeLps, "P2"), 9);
        Assert.Equal(0, V(r.PipeLps, "P3"));
        Assert.Equal(0.75, V(r.NodeLps, "J1"), 9);
        Assert.Equal(0.25, V(r.NodeLps, "J2"), 9);
        Assert.Equal(1, r.InputLps, 9);
        Assert.Equal(1, r.OutputLps, 9);
        Assert.True(r.Balanced);
        Assert.Contains(r.Warnings, w => w.Contains("고른 관에 없는"));
    }

    [Fact]
    public void 파열누수_경계_이력_없음_0_음수()
    {
        var none = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), new Dictionary<string, double>(), 86.4);
        Assert.Empty(none.NodeLps);
        Assert.Equal(1, none.LostLps, 9);
        Assert.True(none.Balanced);
        Assert.Contains(none.Warnings, w => w.Contains("누수 이력이 없음"));
        var zero = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), new Dictionary<string, double> { ["P1"] = 3 }, 0);
        Assert.Empty(zero.NodeLps);
        Assert.Equal(0, zero.InputLps);
        var neg = LeakSplit.Burst(AnalysisDemandSplitTests.Net(), new Dictionary<string, double> { ["P1"] = -2, ["P3"] = 1 }, 86.4);
        Assert.Equal(0, V(neg.PipeLps, "P1"));
        Assert.Equal(1, V(neg.PipeLps, "P3"), 9);
        Assert.True(neg.Balanced);
        Assert.Contains(neg.Warnings, w => w.Contains("음수"));
    }

    [Fact]
    public void 총누수_일괄은_접합점_수로_똑같이_나눈다()
    {
        // 접합점 J1~J4 = 4곳 · 345.6 ㎥/일 = 4 L/s → 1 L/s 씩(배수지 R 은 빠짐)
        var r = LeakSplit.Uniform(AnalysisDemandSplitTests.Net(), 345.6);
        Assert.Equal("누수", r.Category);
        Assert.Equal(4, r.NodeLps.Count);
        Assert.All(r.NodeLps.Values, v => Assert.Equal(1, v, 9));
        Assert.False(r.NodeLps.ContainsKey("R"));
        Assert.True(r.Balanced);
        var two = LeakSplit.Uniform(AnalysisDemandSplitTests.Net(), 345.6, new HashSet<string> { "J1", "J2", "R" });
        Assert.Equal(2, V(two.NodeLps, "J1"), 9);
        Assert.Equal(2, V(two.NodeLps, "J2"), 9);
        var empty = LeakSplit.Uniform(new HydroNet(), 86.4);
        Assert.Equal(1, empty.LostLps, 9);
        Assert.True(empty.Balanced);
        Assert.Empty(LeakSplit.Uniform(AnalysisDemandSplitTests.Net(), -1).NodeLps);
    }
}
