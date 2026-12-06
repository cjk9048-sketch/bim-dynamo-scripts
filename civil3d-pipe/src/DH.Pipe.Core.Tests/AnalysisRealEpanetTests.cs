using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

/// <summary>
/// 실제 EPANET 2.2 엔진(runepanet)이 쓴 결과 파일(.out)로 — 시험이 코드의 생각을 베끼지 않게 엔진이 적은 번호 · 값을 그대로 읽는다.
/// Data/analysis_m.inp(흐름 LPS → 수압 m) · analysis_kpa.inp(같은 관망 + «Pressure KPA»)를 EPANET 2.2 로 푼 .out 이 함께 있다.
/// 관망: 배수지 R1(수두 40) — P1 — J1(표고 10) — 펌프 PU(곡선 8 L/s · 30 m) — J2(표고 12 · 5 L/s) — P2 — J3(표고 15 · 3 L/s) · J1 — P3(닫힘) — J3 ·
/// 패턴 DAY(1시간) · 24시간 · 수질 AGE · 펌프 효율 75 %.
/// </summary>
public class AnalysisRealEpanetTests
{
    private static string DataPath(string name)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string p = Path.Combine(dir, "Data", name), q = Path.Combine(dir, "DH.Pipe.Core.Tests", "Data", name);
            if (File.Exists(p)) return p;
            if (File.Exists(q)) return q;
            dir = Path.GetDirectoryName(dir) ?? dir;
        }
        throw new FileNotFoundException(name);
    }

    /// <summary>analysis_*.inp 와 같은 관망.</summary>
    private static HydroNet Net()
    {
        var n = new HydroNet();
        n.Nodes.Add(new HydroNode { Id = "J1", Elev = 10 });
        n.Nodes.Add(new HydroNode { Id = "J2", Elev = 12, Demand = 5 });
        n.Nodes.Add(new HydroNode { Id = "J3", Elev = 15, Demand = 3 });
        n.Nodes.Add(new HydroNode { Id = "R1", Kind = HydroNodeKind.Reservoir, Head = 40 });
        n.Pipes.Add(new HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 500, DiaMm = 200 });
        n.Pipes.Add(new HydroPipe { Id = "P2", From = "J2", To = "J3", Length = 800, DiaMm = 150 });
        n.Pipes.Add(new HydroPipe { Id = "P3", From = "J1", To = "J3", Length = 300, DiaMm = 100, Status = "Closed" });
        n.Pipes.Add(new HydroPipe { Id = "PU", From = "J1", To = "J2", Kind = "Pump" });
        return n;
    }

    [Fact]
    public void 실제_EPANET_결과의_수압_단위_번호를_m_와_kPa_로_바르게_읽는다_H1()
    {
        var om = EpaOutFile.Read(DataPath("analysis_m.out"));
        var ok = EpaOutFile.Read(DataPath("analysis_kpa.out"));
        Assert.Equal(5, om.FlowUnits);                  // LPS
        Assert.Equal(2, om.PressureUnits);              // SI 흐름이면 엔진이 METERS(2)로 적는다
        Assert.Equal(1, ok.PressureUnits);              // «Pressure KPA» → KPA(1)
        var net = Net();
        var cm = CriteriaInput.FromOut(om, net);
        var ck = CriteriaInput.FromOut(ok, net);
        foreach (var n in net.Nodes.Where(x => x.Kind == HydroNodeKind.Junction))
        {
            int i = om.NodeIndex(n.Id);
            for (int t = 0; t < om.Periods; t++)
            {
                double headMinusElev = om.Node(t, EpaOutFile.NHead, i) - n.Elev;          // 수두(m) − 표고 = 수압(m)
                Assert.Equal(headMinusElev, cm.NodePressureM[n.Id][t], 2);
                // kPa 파일: EPANET 안쪽 환산 9.8018 kPa/m 와 9.80665 의 차이(0.05 %)만큼 — 0.1 % 안
                Assert.Equal(headMinusElev, ck.NodePressureM[n.Id][t], Math.Abs(headMinusElev) * 0.001);
                Assert.Equal(om.Node(t, EpaOutFile.NPressure, i) * 9.8018 / 9.80665, ck.NodePressureM[n.Id][t], 0.005);
            }
        }
        // 같은 해석을 단위만 달리 적은 두 파일 → 진단이 같다
        var rm = CriteriaCheck.Run(cm); var rk = CriteriaCheck.Run(ck);
        Assert.Equal(rm.LowPressure, rk.LowPressure);
        Assert.Equal(rm.HighStatic, rk.HighStatic);
        Assert.Equal(rm.MinPressureM, rk.MinPressureM, rm.MinPressureM * 0.001);
        Assert.InRange(rm.MinPressureM, 5, 60);          // m 로 읽었으면 수십 m — kPa 를 m 로 잘못 읽으면 수백
    }

    [Fact]
    public void 실제_EPANET_결과의_닫힌_관과_짧은_모의_기간을_알아본다_L15_M7()
    {
        var o = EpaOutFile.Read(DataPath("analysis_m.out"));
        var c = CriteriaInput.FromOut(o, Net());
        Assert.Contains("P3", c.ClosedPipes);           // INP 에서 Closed 로 둔 관 — 엔진 상태 2
        Assert.Equal(24, c.DurationH!.Value, 9);
        var r = CriteriaCheck.Run(c);
        Assert.Equal(1, r.Closed);
        Assert.True(r.AgeUndecided);                    // 24 h 모의 < 7일
        Assert.Equal(3, r.AgeNodes);
        Assert.All(c.NodeAgeH.Values, a => Assert.True(a.Max() <= 24 + 1e-6));
    }

    [Fact]
    public void 실제_EPANET_펌프_에너지는_9_8_곱하기_QH_나누기_효율과_맞는다()
    {
        // EPANET 의 펌프 kW = Q × H × 비중 ÷ η × (환산 9.802…) — 1시간 보고 · 탱크 없음이라 수리 시간 간격도 1시간
        var o = EpaOutFile.Read(DataPath("analysis_m.out"));
        int pu = o.LinkIndex("PU");
        var q = new double[24]; var h = new double[24];
        for (int t = 0; t < 24; t++) { q[t] = o.Link(t, EpaOutFile.LFlow, pu); h[t] = -o.Link(t, EpaOutFile.LHeadloss, pu); }
        var byOut = EnergyCost.FromOut(o, "PU");
        var byHand = EnergyCost.FromFlowHead("PU", q, h, 0.75);
        Assert.Empty(byOut.Warnings);
        Assert.Equal(byHand.Kw.Sum(), byOut.Kw.Sum(), byHand.Kw.Sum() * 0.005);         // 0.5 % 안
        Assert.Equal(byHand.VolumeM3, byOut.VolumeM3, byHand.VolumeM3 * 0.05);          // 양수량(24시 칸은 0시 칸에 평균)
        Assert.True(byOut.Kw[8] > byOut.Kw[0]);                                          // 패턴 1.4(8시) > 0.5(0시)
    }
}
