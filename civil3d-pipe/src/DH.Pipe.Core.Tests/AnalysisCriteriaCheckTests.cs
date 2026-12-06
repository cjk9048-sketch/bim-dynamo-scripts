using System.Text;
using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 시험용 EPANET 이진 결과 파일(.out) 쓰개 — EpaOutFile.Read 가 읽는 꼴(EPANET 2.2 «Output File Format»)과 같은 차례.
/// 수압 단위 번호는 EPANET 2.2 types.h 차례(0 = psi · 1 = kPa · 2 = m) · 관 상태는 0~2 = 닫힘 · 3 = 열림.
/// </summary>
internal static class AnalysisFakeOut
{
    /// <param name="node">(시각, 값 종류 0~3, 절점 번호) → 값.</param>
    /// <param name="link">(시각, 값 종류 0~7, 선 번호) → 값.</param>
    /// <param name="pumps">펌프 에너지: 선 번호(1부터) · 가동률 · 효율 · kWh/㎥ · 평균 kW · 최대 kW · 하루 비용.</param>
    public static EpaOutFile Make(string[] nodeIds, string[] linkIds, int[] linkTypes, int flowUnits, int pressUnits, int qualKind, int periods, int step,
        Func<int, int, int, float> node, Func<int, int, int, float> link, params (int Link, float[] Six)[] pumps)
    {
        string path = Path.Combine(Path.GetTempPath(), "dh_out_" + Guid.NewGuid().ToString("N") + ".out");
        try
        {
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                foreach (int v in new[] { EpaOutFile.Magic, 20200, nodeIds.Length, 0, linkIds.Length, pumps.Length, 0, qualKind, 0, flowUnits, pressUnits, 0, 0, step, step * Math.Max(0, periods - 1) }) w.Write(v);
                w.Write(new byte[3 * 80 + 2 * 260 + 64]);
                foreach (string id in nodeIds.Concat(linkIds)) w.Write(Id32(id));
                w.Write(new byte[8 * linkIds.Length]);
                foreach (int t in linkTypes) w.Write(t);
                w.Write(new byte[4 * nodeIds.Length + 8 * linkIds.Length]);
                foreach (var (l, six) in pumps) { w.Write(l); foreach (float f in six) w.Write(f); }
                w.Write(0f);
                for (int t = 0; t < periods; t++)
                {
                    for (int k = 0; k < 4; k++) for (int i = 0; i < nodeIds.Length; i++) w.Write(node(t, k, i));
                    for (int k = 0; k < 8; k++) for (int i = 0; i < linkIds.Length; i++) w.Write(link(t, k, i));
                }
                for (int i = 0; i < 4; i++) w.Write(0f);
                w.Write(periods); w.Write(0); w.Write(EpaOutFile.Magic);
            }
            return EpaOutFile.Read(path);
        }
        finally { File.Delete(path); }
    }

    private static byte[] Id32(string s)
    {
        var b = new byte[32];
        var e = Encoding.ASCII.GetBytes(s);
        Array.Copy(e, b, Math.Min(31, e.Length));
        return b;
    }
}

public class AnalysisCriteriaCheckTests
{
    private static readonly double[] Sizes = { 75, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800 };

    /// <summary>배수지 R(수두 100) — P1 — J1(표고 10) — P2 — J2(표고 20) · J2 — P3(닫힘) — J3(표고 5) — P4 — 탱크 T(바닥 50 · 최고 수위 40) · J4(홀로).</summary>
    private static HydroNet StaticNet()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, Head = 100 });
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 10, Demand = 1 });
        n.Nodes.Add(new HydroNode { Id = "J2", Elev = 20, Demand = 1 });
        n.Nodes.Add(new HydroNode { Id = "J3", Elev = 5, Demand = 1 });
        n.Nodes.Add(new HydroNode { Id = "J4", Elev = 0 });
        n.Nodes.Add(new HydroNode { Id = "T", Kind = HydroNodeKind.Reservoir, Tank = true, Props = new() { ["Elev"] = "50", ["MaxLevel"] = "40" } });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "J1", Length = 100, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 100, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P3", From = "J2", To = "J3", Length = 100, DiaMm = 200, Status = "Closed" });
        n.Pipes.Add(new HydroPipe { Id = "P4", From = "J3", To = "T", Length = 100, DiaMm = 200 });
        return n;
    }

    [Fact]
    public void 가이드북_사례_D300_최대_666_세제곱미터시_는_2_62_ms_로_과소이고_적정_D450_을_추천한다()
    {
        // 666 ㎥/h = 185 L/s → D300 2.617 · D350 1.923 · D400 1.472(> 1.4) · D450 1.163(0.9~1.4 안) → D450
        var c = new CriteriaInput();
        c.PipeVelocity["M"] = new[] { 1.8, 2.617 };
        c.PipeFlowLps["M"] = new[] { 127.0, -185.0 };       // 흐름 방향은 안 봄(절댓값)
        c.PipeDiaMm["M"] = 300;
        var r = CriteriaCheck.Run(c, null, Sizes);
        var s = Assert.Single(r.Sizing);
        Assert.Equal("과소 구경", s.Verdict);
        Assert.Equal(450, s.RecommendedMm);
        Assert.Equal("", s.RecommendNote);
        Assert.Equal(185, s.QMaxLps, 9);
        Assert.Equal(1, r.OverVelocity);
        Assert.Equal(1, r.Undersized);
        Assert.Contains(r.Items, i => i.What == "유속 과다" && i.Where == "M" && Math.Abs(i.Value - 2.617) < 1e-9);
        Assert.Contains(r.Items, i => i.What.StartsWith("관경 부적정") && i.Criterion.Contains("추천 D450"));
        Assert.Equal(450, CriteriaCheck.Recommend(185, Sizes, new CriteriaLimits().Bands));
    }

    [Fact]
    public void 관경별_적정유속_줄_찾기와_표_끝은_아래_25_위_5_퍼센트_안이면_끝_줄_M6_N7()
    {
        var b = new CriteriaLimits().Bands;
        Assert.Equal(0.7, CriteriaCheck.BandOf(100, b)!.VMin);
        Assert.Equal(0.8, CriteriaCheck.BandOf(250, b)!.VMin);
        Assert.Equal(0.9, CriteriaCheck.BandOf(600, b)!.VMin);
        Assert.Equal(0.7, CriteriaCheck.BandOf(160, b)!.VMin);        // 표 사이 → 가까운 줄(150 쪽)
        Assert.Equal(0.8, CriteriaCheck.BandOf(312, b)!.VMin);        // 안지름 312(호칭 300) → 300 쪽
        // 표 끝: 안지름 605 · 612(호칭 600) · 70(호칭 75) → 끝 줄 · 위 600 × 1.05 = 630 · 아래 75 × 0.75 = 56.25 까지
        Assert.Equal(0.9, CriteriaCheck.BandOf(605, b)!.VMin);
        Assert.Equal(0.9, CriteriaCheck.BandOf(612, b)!.VMin);
        Assert.Equal(0.7, CriteriaCheck.BandOf(70, b)!.VMin);
        Assert.Equal(0.9, CriteriaCheck.BandOf(630, b)!.VMin);
        Assert.Null(CriteriaCheck.BandOf(631, b));
        Assert.Null(CriteriaCheck.BandOf(700, b));                   // N7: D700 · D750 은 350~600 줄로 판정하지 않음
        Assert.Null(CriteriaCheck.BandOf(750, b));
        Assert.Equal(0.7, CriteriaCheck.BandOf(56.25, b)!.VMin);
        Assert.Null(CriteriaCheck.BandOf(56, b));
        Assert.Null(CriteriaCheck.BandOf(605, b, lowTolerance: 0, highTolerance: 0));     // 허용 폭 0 → 표 끝 밖은 기준 없음
        Assert.Equal(0.9, CriteriaCheck.BandOf(750, b, highTolerance: 0.25)!.VMin);       // 위 폭을 넓히면 옛 규칙
        var wide = CriteriaCheck.Run(new CriteriaInput { PipeVelocity = { ["W"] = new[] { 1.0 } }, PipeDiaMm = { ["W"] = 700 } }, new CriteriaLimits { BandEndToleranceHigh = 0.2 }, Sizes);
        Assert.Equal("적정", wide.Sizing[0].Verdict);
        // D800 · 유속 1.0 → 기준 없음 · 정체 아님
        var c = new CriteriaInput();
        c.PipeVelocity["B"] = new[] { 1.0 }; c.PipeDiaMm["B"] = 800;
        var r = CriteriaCheck.Run(c, null, Sizes);
        Assert.Equal("기준 없음", r.Sizing[0].Verdict);
        Assert.Equal(1, r.NoStandard);
        Assert.DoesNotContain(r.Items, i => i.What.StartsWith("관경 부적정"));
    }

    [Fact]
    public void 결과_파일에서_접합점_수압_수령_관_유속_유량을_단위를_바꿔_읽고_기준에_견준다()
    {
        var net = AnalysisDemandSplitTests.Net();
        string[] nodes = { "R", "J1", "J2", "J3", "J4" }, links = { "P1", "P2", "P3", "PU" };
        // 수압 m(번호 2) — J1 최소 10 m(< 15.3 m = 150 kPa) · J2 최대 81.6 m(> 71.4 m = 700 kPa · ≥ 40 m)
        float[][] m = { new[] { 0f, 0, 0 }, new[] { 30f, 20, 10 }, new[] { 81.6f, 80, 79 }, new[] { 30f, 30, 30 }, new[] { 30f, 30, 30 } };
        // 보고 간격 4일(96 h) · 3번 → 모의 기간 192 h(8일 ≥ 7일) · 수령은 모의 시각 안의 값
        float[][] age = { new[] { 0f, 0, 0 }, new[] { 0f, 96, 130 }, new[] { 0f, 96, 180 }, new[] { 0f, 10, 10 }, new[] { 0f, 10, 10 } };
        float[][] vel = { new[] { 0.5f, 0.9f, 0.6f }, new[] { 1.5f, 1.3f, 1.0f }, new[] { 0.005f, 0.002f, 0f }, new[] { 1f, 1, 1 } };
        float[][] cmh = { new[] { 100f, 101.8f, 50f }, new[] { 90f, 80, 60 }, new[] { 0.1f, 0.05f, 0f }, new[] { 10f, 10, 10 } };
        // 흐름 CMH(8) · 수압 m(2) · 수질 Age(2) · 관 상태 3(열림)
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 1, 1, 1, 2 }, 8, 2, 2, 3, 96 * 3600,
            (t, k, i) => k == EpaOutFile.NPressure ? m[i][t] : k == EpaOutFile.NQuality ? age[i][t] : 0,
            (t, k, i) => k == EpaOutFile.LVelocity ? vel[i][t] : k == EpaOutFile.LFlow ? cmh[i][t] : k == EpaOutFile.LStatus ? 3 : 0);
        var warn = new List<string>();
        var c = CriteriaInput.FromOut(o, net, warn);
        Assert.Equal(new[] { "J1", "J2", "J3", "J4" }, c.NodePressureM.Keys.OrderBy(x => x).ToArray());      // 배수지 R 빠짐
        Assert.Equal(10, c.NodePressureM["J1"][2], 4);                                                       // m 그대로
        Assert.Equal(101.8 / 3.6, c.PipeFlowLps["P1"][1], 4);
        Assert.False(c.PipeVelocity.ContainsKey("PU"));                                                       // 펌프 빠짐
        Assert.Equal(130, c.NodeAgeH["J1"][2], 4);
        Assert.Equal(200, c.PipeDiaMm["P1"]);
        Assert.Equal(192, c.DurationH!.Value, 9);
        Assert.Empty(c.NodeStaticM);                                                                          // 펌프가 있어 정수압을 직접 못 셈
        Assert.Contains(warn, w => w.Contains("펌프") && w.Contains("수요 0 해석"));

        var r = CriteriaCheck.Run(c, null, Sizes);
        Assert.Equal(4, r.Nodes);
        Assert.Equal(1, r.LowPressure);
        Assert.Equal(25, r.LowPressurePct, 9);                    // 시험 관망은 수요가 0 → 분모 = 모든 절점(알림)
        Assert.Contains(r.Warnings, w => w.Contains("절점 수요 없음"));
        Assert.Equal(1, r.HighStatic);
        Assert.Equal(1, r.PrvReview);
        Assert.Equal(4, r.StaticApprox);
        Assert.Contains(r.Items, i => i.What == "최소 동수압 미달" && i.Where == "J1" && Math.Abs(i.Value - 10) < 1e-4);
        Assert.Contains(r.Items, i => i.What == "최대 동수압(정수압 근사) 초과" && i.Where == "J2");
        Assert.Equal(10, r.MinPressureM, 4);
        // 관: P1 D200 최대 0.9(적정) · P2 D150 최대 1.5(과다 · 과소) · P3 D100 최대 0.005(정체 · 관경 하한 150 미만이라 판정 안 함)
        Assert.Equal(3, r.Pipes);
        Assert.Equal(1, r.Adequate);
        Assert.Equal(1, r.OverVelocity);
        Assert.Equal(1, r.Undersized);
        Assert.Equal(1, r.Stagnant);
        Assert.Equal(0, r.Oversized);
        Assert.Equal(1, r.BelowMinDia);
        Assert.Equal("판정 안 함(관경 하한 미만)", r.Sizing.Single(s => s.Id == "P3").Verdict);
        // P2 최대 유량 90 ㎥/h = 25 L/s → 어느 관경도 제 적정 범위에 안 듦 → 최대 유속을 안 넘는 가장 작은 관경 D200(0.796 ≤ 1.2) · 범위 밖
        var p2 = r.Sizing.Single(s => s.Id == "P2");
        Assert.Equal(200, p2.RecommendedMm);
        Assert.Equal("범위 밖 — 가까운 값", p2.RecommendNote);
        // 체류시간: J1 130 h(5.4일 ≥ 5) · J2 180 h(7.5일 ≥ 7) · 모의 192 h 라 판정 됨
        Assert.Equal(4, r.AgeNodes);
        Assert.Equal(2, r.AgeOver1);
        Assert.Equal(1, r.AgeOver2);
        Assert.False(r.AgeUndecided);
        Assert.Contains(r.Items, i => i.What == "체류시간 7일 이상" && i.Where == "J2" && Math.Abs(i.Value - 7.5) < 1e-4);
        Assert.Contains(r.Items, i => i.What == "체류시간 5일 이상" && i.Where == "J1");
    }

    [Fact]
    public void 결과_파일_수압_단위_번호는_0_psi_1_kPa_2_m_H1()
    {
        var net = new HydroNet();
        net.Nodes.Add(new HydroNode { Id = "R", Kind = HydroNodeKind.Reservoir, Head = 60 });
        net.Nodes.Add(new HydroNode { Id = "J1", X = 100 });
        net.Pipes.Add(new HydroPipe { Id = "P1", From = "R", To = "J1", Length = 100, DiaMm = 200 });
        CriteriaInput Read(int code, float v, List<string> w) => CriteriaInput.FromOut(AnalysisFakeOut.Make(new[] { "R", "J1" }, new[] { "P1" }, new[] { 1 }, 5, code, 0, 1, 3600,
            (t, k, i) => k == EpaOutFile.NPressure && i == 1 ? v : 0, (t, k, i) => k == EpaOutFile.LVelocity ? 0.5f : k == EpaOutFile.LStatus ? 3 : 0), net, w);
        var w2 = new List<string>(); var w1 = new List<string>(); var w0 = new List<string>();
        Assert.Equal(30, Read(2, 30f, w2).NodePressureM["J1"][0], 4);                           // 2 = m 그대로
        Assert.Equal(294.2 / 9.80665, Read(1, 294.2f, w1).NodePressureM["J1"][0], 4);          // 1 = kPa ÷ 9.80665 = 30.0 m
        Assert.Equal(42.67 * 0.70307, Read(0, 42.67f, w0).NodePressureM["J1"][0], 3);          // 0 = psi × 0.70307
        Assert.Contains(w0, w => w.Contains("psi"));
        Assert.DoesNotContain(w2, w => w.Contains("psi") || w.Contains("수압 단위"));
        // 30 m 는 최소 동수압(15.3 m)을 넘고 정수압(71.4 m) · 감압 검토(40 m) 아래 — 어느 번호로 읽어도 같은 판정
        foreach (var (code, v) in new[] { (2, 30f), (1, 294.2f) })
        {
            var r = CriteriaCheck.Run(Read(code, v, new List<string>()));
            Assert.Equal(0, r.LowPressure);
            Assert.Equal(0, r.HighStatic);
            Assert.Equal(0, r.PrvReview);
        }
    }

    [Fact]
    public void 정수압은_관망으로_직접_세고_펌프나_감압밸브가_있으면_동수압으로_근사한다_M4()
    {
        var net = StaticNet();
        var warn = new List<string>();
        var st = CriteriaInput.StaticPressure(net, warn)!;
        Assert.Equal(90, st["J1"], 9);                // 100 − 10
        Assert.Equal(80, st["J2"], 9);                // 100 − 20
        Assert.Equal(85, st["J3"], 9);                // P3 닫힘 → 탱크 50 + 40 − 5
        Assert.False(st.ContainsKey("J4"));
        Assert.Contains(warn, w => w.Contains("안 이어진 접합점 1곳"));
        // 동수압은 60 m 로 낮아도 정수압 90 m(> 71.4 m)로 걸린다(근사는 놓쳤을 것)
        var c = new CriteriaInput();
        foreach (string id in new[] { "J1", "J2", "J3" }) { c.NodePressureM[id] = new[] { 60.0 }; c.NodeStaticM[id] = st[id]; }
        var r = CriteriaCheck.Run(c);
        Assert.Equal(3, r.HighStatic);
        Assert.Equal(0, r.StaticApprox);
        Assert.Contains(r.Items, i => i.What == "최대 정수압 초과" && i.Where == "J1" && i.Value == 90);
        // 펌프 · PRV 가 있으면 직접 못 셈
        var pump = StaticNet(); pump.Pipes.Add(new HydroPipe { Id = "PU", Kind = "Pump", From = "J1", To = "J4" });
        var w2 = new List<string>();
        Assert.Null(CriteriaInput.StaticPressure(pump, w2));
        Assert.Contains(w2, w => w.Contains("수요 0 해석을 넣으세요"));
        var prv = StaticNet(); prv.Pipes.Add(new HydroPipe { Id = "V", Kind = "Valve", From = "J1", To = "J4", DiaMm = 100 });
        Assert.Null(CriteriaInput.StaticPressure(prv));
        var tcv = StaticNet(); tcv.Pipes.Add(new HydroPipe { Id = "V", Kind = "Valve", From = "J1", To = "J4", DiaMm = 100, Props = new() { ["Type"] = "TCV" } });
        Assert.Equal(100, CriteriaInput.StaticPressure(tcv)!["J4"], 9);
        // 정수압이 없는 절점은 «최대 동수압(정수압 근사)»
        var a = new CriteriaInput(); a.NodePressureM["X"] = new[] { 50.0, 75.0 };
        var ra = CriteriaCheck.Run(a);
        Assert.Contains(ra.Items, i => i.What == "최대 동수압(정수압 근사) 초과" && i.Value == 75);
        Assert.Contains(ra.Warnings, w => w.Contains("근사"));
    }

    [Fact]
    public void 적정구경_추천은_범위에_드는_관경이_없으면_최대_유속을_안_넘는_가장_작은_관경_M5()
    {
        double[] sizes = { 75, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600 };
        var bands = new CriteriaLimits().Bands;
        // 손셈(v = Q ÷ 단면적): 2 L/s D75 0.45 · 5 L/s D75 1.13(> 1.0) D100 0.64 · 10 L/s D100 1.27 D150 0.57 · 20 L/s D150 1.13 D200 0.64 ·
        //   38.5 L/s D200 1.23(> 1.2) D250 0.78 · 85.5 L/s D300 1.21(> 1.2) D350 0.89 — 어느 것도 제 범위 안이 아님 → 가까운 값
        foreach (var (q, d) in new[] { (2.0, 75.0), (5.0, 100.0), (10.0, 150.0), (20.0, 200.0), (38.5, 250.0), (85.5, 350.0) })
        {
            var (mm, note) = CriteriaCheck.RecommendWithNote(q, sizes, bands);
            Assert.Equal(d, mm);
            Assert.Equal("범위 밖 — 가까운 값", note);
        }
        var inBand = CriteriaCheck.RecommendWithNote(185, sizes, bands);
        Assert.Equal(450, inBand.Mm);
        Assert.Equal("", inBand.Note);
        // 표 밖: 1000 L/s 는 D600 으로도 3.5 m/s(> 1.4) → 추천 없음
        var (none, why) = CriteriaCheck.RecommendWithNote(1000, sizes, bands);
        Assert.Null(none);
        Assert.Equal("표 밖 — 추천 없음", why);
        Assert.Equal("유량 0 — 추천 안 함", CriteriaCheck.RecommendWithNote(0, sizes, bands).Note);
    }

    [Fact]
    public void 추천_관경은_판정_하한_이상에서_고르고_하한보다_작은_관경이_맞으면_알린다_N8()
    {
        // D200 · 최대 6 L/s → 유속 0.191 m/s(과대 구경). 하한 150 이상: D150 0.340 · D200 0.191 … 어느 것도 범위(0.7~)에 안 듦
        //   하한 밖 D100 은 0.764(0.7~1.0 안)이 맞음 → 추천은 하한 안의 가장 작은 D150 + «하한보다 작은 관경이 맞음(판정 밖)»
        var c = new CriteriaInput();
        c.PipeVelocity["S"] = new[] { 6 / 1000.0 / (Math.PI * 0.2 * 0.2 / 4) };
        c.PipeFlowLps["S"] = new[] { 6.0 };
        c.PipeDiaMm["S"] = 200;
        var r = CriteriaCheck.Run(c, null, Sizes);
        var s = Assert.Single(r.Sizing);
        Assert.Equal("과대 구경", s.Verdict);
        Assert.Equal(150, s.RecommendedMm);
        Assert.Equal("하한보다 작은 관경이 맞음(판정 밖)", s.RecommendNote);
        Assert.Contains(r.Items, i => i.Criterion.Contains("추천 D150(하한보다 작은 관경이 맞음(판정 밖))"));
        // 하한을 내리면 D100(범위 안 · 알림 없음)
        var low = CriteriaCheck.Run(c, new CriteriaLimits { MinJudgeDiaMm = 0 }, Sizes);
        Assert.Equal(100, low.Sizing[0].RecommendedMm);
        Assert.Equal("", low.Sizing[0].RecommendNote);
        // 25 L/s: 하한 안에 범위에 드는 관경이 없고(D200 0.796 < 0.8) 하한 밖도 안 맞음 → 가까운 값 D200 · 185 L/s → 범위 안 D450(알림 없음)
        var r25 = CriteriaCheck.RecommendWithNote(25, Sizes, new CriteriaLimits().Bands, minDiaMm: 150);
        Assert.Equal(200, r25.Mm);
        Assert.Equal("범위 밖 — 가까운 값", r25.Note);
        var r185 = CriteriaCheck.RecommendWithNote(185, Sizes, new CriteriaLimits().Bands, minDiaMm: 150);
        Assert.Equal(450, r185.Mm);
        Assert.Equal("", r185.Note);
        // 하한 안 후보가 모두 최대 유속을 넘고 하한 밖만 맞는 경우는 없으므로(큰 관이 더 느림) 표 밖은 그대로 «표 밖 — 추천 없음»
        Assert.Equal("표 밖 — 추천 없음", CriteriaCheck.RecommendWithNote(5000, Sizes, new CriteriaLimits().Bands, minDiaMm: 150).Note);
    }

    [Fact]
    public void 모의_기간이_수령_기준보다_짧으면_판정_불가로_알리고_표시한다_M7()
    {
        var net = AnalysisDemandSplitTests.Net();
        string[] nodes = { "R", "J1", "J2", "J3", "J4" }, links = { "P1", "P2", "P3", "PU" };
        // 1시간 간격 25번 = 24 h 모의 — 수령은 많아야 24 h
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 1, 1, 1, 2 }, 5, 2, 2, 25, 3600,
            (t, k, i) => k == EpaOutFile.NPressure ? 30f : k == EpaOutFile.NQuality ? t : 0,
            (t, k, i) => k == EpaOutFile.LVelocity ? 0.5f : k == EpaOutFile.LStatus ? 3 : 0);
        var r = CriteriaCheck.Run(CriteriaInput.FromOut(o, net), null, Sizes);
        Assert.True(r.AgeUndecided);
        Assert.Equal(0, r.AgeOver1);
        Assert.Contains(r.Warnings, w => w.Contains("모의 기간이 짧아 판정 불가") && w.Contains("24 h"));
        // 모의 기간을 모르면(손으로 넣은 입력) 판정 불가로 보지 않는다
        var c = new CriteriaInput(); c.NodeAgeH["A"] = new[] { 10.0 };
        Assert.False(CriteriaCheck.Run(c).AgeUndecided);
    }

    [Fact]
    public void 관경_하한_미만은_적정_유속을_판정하지_않고_개수만_알린다_O1()
    {
        var c = new CriteriaInput();
        c.PipeVelocity["S"] = new[] { 0.3 }; c.PipeDiaMm["S"] = 100;
        c.PipeVelocity["Z"] = new[] { 0.005 }; c.PipeDiaMm["Z"] = 80;
        var r = CriteriaCheck.Run(c, null, Sizes);
        Assert.Equal(2, r.BelowMinDia);
        Assert.Equal(0, r.Oversized);
        Assert.Equal(1, r.Stagnant);                              // 정체는 하한과 관계없이 봄
        Assert.All(r.Sizing, s => Assert.Null(s.RecommendedMm));
        Assert.Contains(r.Warnings, w => w.Contains("150 mm 미만 관 2개"));
        var all = CriteriaCheck.Run(c, new CriteriaLimits { MinJudgeDiaMm = 0 }, Sizes);
        Assert.Equal(2, all.Oversized);                           // 하한을 내리면 D100 0.3 m/s · D80 은 과대 구경
    }

    [Fact]
    public void 비율의_분모는_수요가_있는_절점이고_수요_가중_비율도_낸다()
    {
        var c = new CriteriaInput();
        foreach (var (id, p, q) in new[] { ("A", 10.0, 2.0), ("B", 10.0, 0.0), ("C", 30.0, 6.0), ("D", 30.0, 2.0) })
        {
            c.NodePressureM[id] = new[] { p };
            c.NodeDemandLps[id] = q;
        }
        var r = CriteriaCheck.Run(c);
        Assert.Equal(4, r.Nodes);
        Assert.Equal(2, r.LowPressure);                           // A · B(목록에는 모두)
        Assert.Equal(3, r.DemandNodes);                           // 수요 있는 A · C · D
        Assert.Equal(10, r.DemandLps, 9);
        Assert.Equal(100.0 / 3, r.LowPressurePct, 9);             // A 하나 ÷ 3
        Assert.Equal(20, r.LowPressureDemandPct, 9);              // 2 ÷ 10
    }

    [Fact]
    public void 닫힌_관은_정체_관경_판정에서_빼고_닫힌_시각의_유속도_뺀다_L15()
    {
        var net = AnalysisDemandSplitTests.Net();
        string[] nodes = { "R", "J1", "J2", "J3", "J4" }, links = { "P1", "P2", "P3", "PU" };
        // P2 = 모든 시각 닫힘(2) · P3 = 0시 닫힘(유속 0) 1시 열림(0.8)
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 1, 1, 1, 2 }, 5, 2, 0, 2, 3600,
            (t, k, i) => k == EpaOutFile.NPressure ? 30f : 0,
            (t, k, i) => k == EpaOutFile.LStatus ? (i == 1 || (i == 2 && t == 0) ? 2 : 3) : k == EpaOutFile.LVelocity ? (i == 2 && t == 0 ? 0f : i == 2 ? 0.8f : 0.9f) : 0);
        var c = CriteriaInput.FromOut(o, net);
        Assert.Contains("P2", c.ClosedPipes);
        Assert.True(double.IsNaN(c.PipeVelocity["P3"][0]));
        var r = CriteriaCheck.Run(c, new CriteriaLimits { MinJudgeDiaMm = 0 }, Sizes);
        Assert.Equal(1, r.Closed);
        Assert.Equal(0, r.Stagnant);
        Assert.Equal(0.8, r.Sizing.Single(s => s.Id == "P3").VMax, 6);
        Assert.Contains(r.Warnings, w => w.Contains("닫힌 관 1개"));
    }

    [Fact]
    public void 기준값과_꼭_같으면_걸리고_적정이면서_유속_과다는_알린다_L6_L7()
    {
        var c = new CriteriaInput();
        c.PipeVelocity["A"] = new[] { 1.2 }; c.PipeDiaMm["A"] = 250;          // 1.2 m/s «이상» → 과다
        c.PipeVelocity["B"] = new[] { 1.3 }; c.PipeDiaMm["B"] = 400;          // D400 0.9~1.4 적정이지만 1.2 이상
        c.NodeAgeH["N5"] = new[] { 120.0 };                                    // 정확히 5일
        c.NodeAgeH["N7"] = new[] { 168.0 };                                    // 정확히 7일
        var r = CriteriaCheck.Run(c, null, Sizes);
        Assert.Equal(2, r.OverVelocity);
        Assert.Equal("적정", r.Sizing.Single(s => s.Id == "B").Verdict);
        Assert.Contains(r.Warnings, w => w.Contains("유속 과다") && w.Contains("출처가 다름") && w.Contains("2개"));
        Assert.Equal(2, r.AgeOver1);
        Assert.Equal(1, r.AgeOver2);
        Assert.Contains(r.Items, i => i.What == "체류시간 5일 이상" && i.Where == "N5");
    }

    [Fact]
    public void 기준값은_인자로_바꾼다()
    {
        var c = new CriteriaInput();
        c.NodePressureM["A"] = new[] { 12.0, 14.0 };           // 117.7 ~ 137.3 kPa
        Assert.Equal(1, CriteriaCheck.Run(c).LowPressure);
        Assert.Equal(0, CriteriaCheck.Run(c, new CriteriaLimits { MinPressureKpa = 100 }).LowPressure);
        c.NodeAgeH["A"] = new[] { 50.0 };                       // 2.08일
        Assert.Equal(0, CriteriaCheck.Run(c).AgeOver1);
        Assert.Equal(1, CriteriaCheck.Run(c, new CriteriaLimits { AgeDays1 = 2, AgeDays2 = 3 }).AgeOver1);
    }

    [Fact]
    public void 진단_경계_빈_입력_빈_값_관경_0_NaN()
    {
        var r = CriteriaCheck.Run(new CriteriaInput());
        Assert.Equal(0, r.Nodes);
        Assert.Equal(0, r.LowPressurePct);
        Assert.Empty(r.Items);
        Assert.True(r.Warnings.Count >= 3);
        var c = new CriteriaInput();
        c.NodePressureM["E"] = Array.Empty<double>();
        c.NodePressureM["N"] = new[] { double.NaN, 20.0 };
        c.PipeVelocity["D0"] = new[] { 1.0 };                   // 관경 없음
        c.PipeVelocity["Z"] = new[] { 0.0, -0.0 }; c.PipeDiaMm["Z"] = 150;
        var s = CriteriaCheck.Run(c, null, Sizes);
        Assert.Equal(1, s.Nodes);
        Assert.Equal(20, s.MinPressureM, 9);
        Assert.Equal(1, s.Pipes);
        Assert.Equal(1, s.Stagnant);
        Assert.Null(s.Sizing.Single().RecommendedMm);           // 유량 0 → 추천 안 함
        Assert.Equal("유량 0 — 추천 안 함", s.Sizing.Single().RecommendNote);
        Assert.Contains(s.Warnings, w => w.Contains("관경을 모르는"));
        Assert.Contains(s.Warnings, w => w.Contains("수압 값이 빈"));
        Assert.Null(CriteriaCheck.Recommend(-5, Sizes, new CriteriaLimits().Bands));
        Assert.Null(CriteriaCheck.BandOf(double.NaN, new CriteriaLimits().Bands));
    }
}
