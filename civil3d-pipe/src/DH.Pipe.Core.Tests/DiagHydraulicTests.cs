using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class DiagHydraulicTests
{
    [Fact]
    public void 수압_등급_경계_150kPa_와_4kgf()
    {
        // 최소 150 kPa = 15.296 m(미만 = 저수압) · 최대 40 m(이상 = 고수압)
        Assert.Equal(150 / 9.80665, new HydDiagOptions().MinPressureM, 9);
        Assert.Equal(HydPressureGrade.Low, HydDiag.GradePressure(15.29));
        Assert.Equal(HydPressureGrade.Ok, HydDiag.GradePressure(15.30));
        Assert.Equal(HydPressureGrade.Ok, HydDiag.GradePressure(39.99));
        Assert.Equal(HydPressureGrade.High, HydDiag.GradePressure(40.0));
        Assert.Equal(HydPressureGrade.Low, HydDiag.GradePressure(-2));
        Assert.Equal("저수압", HydDiag.Text(HydPressureGrade.Low));
        Assert.Equal("과유속", HydDiag.Text(HydVelocityGrade.High));
    }

    [Fact]
    public void 유속_관경별_표5_5_와_대체범위()
    {
        // D100 → 0.7 ~ 1.0 · D250 → 0.8 ~ 1.2 · D175(표 사이 · 양쪽 25 mm 같음) → 작은 줄 · D50 · D700 → 대체 0.1 ~ 3.0
        Assert.Equal(HydVelocityGrade.Low, HydDiag.GradeVelocity(0.5, 100).Grade);
        Assert.Equal(HydVelocityGrade.Ok, HydDiag.GradeVelocity(-0.85, 100).Grade);   // 방향은 안 봄
        Assert.Equal(HydVelocityGrade.High, HydDiag.GradeVelocity(1.3, 250).Grade);
        var mid = HydDiag.GradeVelocity(0.9, 175);
        Assert.Equal((0.7, 1.0), (mid.MinMs, mid.MaxMs));
        var near = HydDiag.GradeVelocity(0.9, 320);                 // 300 에 20 · 350 에 30 → 200~300 줄
        Assert.Equal((0.8, 1.2), (near.MinMs, near.MaxMs));
        var small = HydDiag.GradeVelocity(0.05, 50);
        Assert.Equal((HydVelocityGrade.Low, 0.1, 3.0), small);
        Assert.Equal(HydVelocityGrade.Ok, HydDiag.GradeVelocity(2.5, 700).Grade);
        Assert.Equal(HydVelocityGrade.Ok, HydDiag.GradeVelocity(0.2, 0).Grade);      // 구경 모름 → 대체 범위
        // 표를 비우면 Dr.Pipe 처럼 모든 관에 0.1 ~ 3.0
        Assert.Equal(HydVelocityGrade.Ok, HydDiag.GradeVelocity(0.3, 100, new HydDiagOptions { VelocityBands = new() }).Grade);
    }

    [Fact]
    public void 구역_집계_손셈()
    {
        var nodes = new[]
        {
            new HydDiagNode("N1", 10, "가", 10), new HydDiagNode("N2", 30, "가", 30), new HydDiagNode("N3", 45, "가", 0),
            new HydDiagNode("N4", 20, "나", 5), new HydDiagNode("N5", double.NaN, "나"),
        };
        var pipes = new[]
        {
            new HydDiagPipe("P1", 0.5, 100, 2.0, 100, "가"),   // 저유속
            new HydDiagPipe("P2", 0.8, 100, 4.0, 300, "가"),   // 적정
            new HydDiagPipe("P3", 1.5, 100, 10.0, 100, "가"),  // 과유속
        };
        var r = HydDiag.Run(nodes, pipes, new HydDiagOptions { HighHeadlossMPerKm = 5 });
        var a = r.PressureZones.Single(z => z.Zone == "가");
        Assert.Equal((3, 1, 1, 1), (a.Nodes, a.Low, a.High, a.Ok));
        Assert.Equal(100.0 / 3, a.LowPct, 9);
        Assert.Equal(25.0, a.LowTapPct, 9);       // 급수전 10 ÷ 40
        Assert.Equal(0.0, a.HighTapPct, 9);
        Assert.Equal((10.0, 45.0, 35.0), (a.MinM, a.MaxM, a.SpreadM));
        Assert.Equal(85.0 / 3, a.MeanM, 9);
        Assert.Equal(1, r.PressureZones.Single(z => z.Zone == "나").Nodes);
        Assert.Equal(4, r.PressureTotal!.Nodes);
        Assert.Contains(r.Warnings, w => w.Contains("수압 값이 없는 절점 1곳"));

        var v = r.VelocityZones.Single();
        Assert.Equal((3, 1, 1, 1, 500.0), (v.Pipes, v.Low, v.High, v.Ok, v.LengthM));
        Assert.Equal(20.0, v.LowLengthPct, 9);     // 100 ÷ 500
        Assert.Equal(60.0, v.OkLengthPct, 9);
        Assert.Equal(1.0, v.SpreadMs, 9);
        Assert.Equal(10.0, v.MaxUnitHeadloss, 9);
        Assert.Equal((2 * 100 + 4 * 300 + 10 * 100) / 500.0, v.MeanUnitHeadloss, 9);
        Assert.Equal(1, v.HighHeadloss);
    }

    [Fact]
    public void 수량진단_설명서_74쪽_예시를_재현()
    {
        // 설명서 74쪽 화면(진단구역 · 관로연장 m · 급수전 · 유입 · 사용 ㎥/월) → 유수율 · 무수율 · 급수전당 무수수량(㎥/일/전)
        var zones = new[]
        {
            new HydQuantityZone("신현3", 13422.8, 806, 55, 186496, 90519),
            new HydQuantityZone("배수본관직결", 12333.7, 39, 55, 203516, 162638),
            new HydQuantityZone("신현5", 7409.9, 375, 55, 71455, 36713),
            new HydQuantityZone("신현4", 13098.5, 567, 55, 116622, 76691),
            new HydQuantityZone("신현1", 6256.2, 159, 55, 78771, 49895),
            new HydQuantityZone("신현2", 16727.6, 835, 55, 119385, 84131),
        };
        var r = HydDiag.Quantity(zones);
        Assert.Equal(48.537, Math.Round(r[0].RevenuePct, 3));
        Assert.Equal(51.463, Math.Round(r[0].NonRevenuePct, 3));
        Assert.Equal(3.969, Math.Round(r[0].NrwPerTapM3d, 3));
        Assert.Equal(34.938, Math.Round(r[1].NrwPerTapM3d, 3));
        Assert.InRange(r[1].RevenuePct, 79.914, 79.916);       // 화면 79.915(마지막 자리 반올림 차)
        Assert.Equal(3.088, Math.Round(r[2].NrwPerTapM3d, 3));
        Assert.Equal(2.348, Math.Round(r[3].NrwPerTapM3d, 3));
        Assert.Equal(6.054, Math.Round(r[4].NrwPerTapM3d, 3));
        Assert.Equal(1.407, Math.Round(r[5].NrwPerTapM3d, 3));
        Assert.Equal(65.760, Math.Round(r[3].RevenuePct, 3));
        // 급수전밀도: 화면 0.060(전/m) → 글의 단위 전/km 로 60.05
        Assert.Equal(60.05, Math.Round(r[0].TapDensityPerKm, 2));
        Assert.Equal(95977 / 30.0 / 13.4228, r[0].NrwPerKmM3d, 9);
        Assert.All(r, x => Assert.Equal("나쁨", x.Verdict));    // 모두 85 % 미만
        var good = HydDiag.Quantity(new[] { new HydQuantityZone("좋은곳", 1000, 10, 40, 100, 90) }).Single();
        Assert.Equal("좋음", good.Verdict);
        var tapBad = HydDiag.Quantity(new[] { new HydQuantityZone("곳", 1000, 10, 40, 100, 90) }, new HydQuantityOptions { BadNrwPerTapM3d = 0.03 }).Single();
        Assert.Equal("나쁨", tapBad.Verdict);                  // 10 ÷ 30 ÷ 10 = 0.033 ≥ 0.03
        Assert.Equal("", HydDiag.Quantity(new[] { new HydQuantityZone("빈곳", 0, 0, 0, 0, 0) }).Single().Verdict);
    }

    [Fact]
    public void 오차_지표_설명서_57쪽_값()
    {
        // 설명서 57쪽 측정 · 모의 압력(7 지점). 화면의 차 −0.47 · −5.27 은 화면 반올림 — 여기서는 −0.46 · −5.26
        var meas = new Dictionary<string, double> { ["3284"] = 51.23, ["2854"] = 75.44, ["2690"] = 26.17, ["2671"] = 34.12, ["2882"] = 41.87, ["2980"] = 42.65, ["3049"] = 30.87, ["9999"] = 40 };
        var sim = new Dictionary<string, double> { ["3284"] = 50.11, ["2854"] = 75.90, ["2690"] = 30.44, ["2671"] = 39.38, ["2882"] = 42.94, ["2980"] = 42.87, ["3049"] = 34.96 };
        var e = HydDiag.CalibError(meas, sim);
        Assert.Equal(7, e.Points.Count);
        Assert.Equal(1, e.Missing);
        Assert.Equal(1.12, e.Points.Single(p => p.Node == "3284").DiffM, 9);
        Assert.Equal(-4.27, e.Points.Single(p => p.Node == "2690").DiffM, 9);
        // 손셈: |차| 합 16.49 ÷ 7 = 2.35571 · 제곱합 65.2879 ÷ 7 → √9.32684 = 3.05399
        Assert.Equal(16.49 / 7, e.MaeM, 9);
        Assert.Equal(Math.Sqrt(65.2879 / 7), e.RmseM, 9);
        Assert.Equal(5.26, e.MaxAbsM, 9);
        Assert.True(double.IsNaN(HydDiag.CalibError(meas, null).RmseM));
    }

    private static Dictionary<string, double> Linear(IReadOnlyDictionary<string, double> c) => new()
    {
        ["A"] = 30 + 0.2 * c["g1"],
        ["B"] = 20 + 0.1 * c["g1"] + 0.15 * c["g2"],
        ["C"] = 40 - 0.05 * c["g2"],
    };

    [Fact]
    public void 조도_탐색기_선형_모형에서_참값을_찾음()
    {
        var truth = new Dictionary<string, double> { ["g1"] = 120, ["g2"] = 90 };
        var meas = Linear(truth);
        var init = new Dictionary<string, double> { ["g1"] = 100, ["g2"] = 100 };
        var r = HydDiag.Calibrate(init, meas, Linear);
        Assert.InRange(r.Roughness["g1"], 119, 121);
        Assert.InRange(r.Roughness["g2"], 89, 91);
        Assert.True(r.After.RmseM < 0.1);
        Assert.True(r.Before.RmseM > r.After.RmseM);
        Assert.True(r.Converged);
        // 같은 입력 → 같은 답(결정적)
        var r2 = HydDiag.Calibrate(init, meas, Linear);
        Assert.Equal(r.Roughness["g1"], r2.Roughness["g1"]);
        Assert.Equal(r.Evaluations, r2.Evaluations);
    }

    [Fact]
    public void 조도_탐색기_범위_끝과_해석_실패()
    {
        var meas = Linear(new Dictionary<string, double> { ["g1"] = 170, ["g2"] = 90 });
        var r = HydDiag.Calibrate(new Dictionary<string, double> { ["g1"] = 100, ["g2"] = 100 }, meas, Linear);
        Assert.Equal(150, r.Roughness["g1"], 9);                  // 범위 70 ~ 150 끝
        var fail = HydDiag.Calibrate(new Dictionary<string, double> { ["g1"] = 100 }, meas, _ => null);
        Assert.Equal(100, fail.Roughness["g1"]);
        Assert.Contains(fail.Warnings, w => w.Contains("처음 해석이 실패"));
        var outRange = HydDiag.Calibrate(new Dictionary<string, double> { ["g1"] = 200, ["g2"] = 90 }, meas, Linear);
        Assert.Contains(outRange.Warnings, w => w.Contains("범위"));
    }

    [Fact]
    public void 묶음_이름과_측정_평균()
    {
        Assert.Equal("DCIP/D150/1990", HydDiag.RoughnessGroup("dcip", 150, 1994));
        Assert.Equal("관종모름/D모름/연도모름", HydDiag.RoughnessGroup("", 0, null));
        var m = HydDiag.MeasuredMean(new[] { ("3284", 51.4), ("3284", 53.2), ("2854", 75.0), ("2854", double.NaN) });
        Assert.Equal(52.3, m["3284"], 9);
        Assert.Equal(75.0, m["2854"], 9);
    }
}
