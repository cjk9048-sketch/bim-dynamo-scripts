using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class DiagQualityTests
{
    [Fact]
    public void Kb_병시험_5도_설명서_61쪽()
    {
        // 설명서 61쪽 «5도.txt»(시간 h · 잔류염소 mg/L) → 화면 Kb −0.0020
        var d = new[] { (0.0, 0.76), (2, 0.74), (4, 0.75), (6, 0.73), (24, 0.7), (26, 0.68), (28, 0.65), (46, 0.62), (53, 0.61), (118, 0.57), (135, 0.56), (159, 0.55), (179, 0.5) };
        Assert.Equal(-0.0020, Math.Round(WaterQualityDiag.BottleKb(d), 4));
        Assert.True(double.IsNaN(WaterQualityDiag.BottleKb(new[] { (0.0, 0.7) })));
    }

    [Fact]
    public void Kb_온도보정_13도와_17도_설명서_62쪽_104쪽()
    {
        // 등록 5 · 18 · 25 ℃ → −0.0020 · −0.0062 · −0.0128 · 13 ℃ → 화면 −0.0042(62쪽) · 17 ℃ → 화면 −0.0061(104쪽)
        var pts = new[] { (5.0, -0.0020), (18.0, -0.0062), (25.0, -0.0128) };
        Assert.Equal(-0.0042, Math.Round(WaterQualityDiag.KbAt(pts, 13), 4));
        Assert.Equal(-0.0061, Math.Round(WaterQualityDiag.KbAt(pts, 17), 4));
        var (a, b) = WaterQualityDiag.ArrheniusFit(pts);
        Assert.Equal(-7.61, Math.Round(b, 2));                     // 노트 되짚음 «기울기 약 −7.61»
        Assert.True(double.IsFinite(a));
        Assert.Equal(-0.003, WaterQualityDiag.KbAt(new[] { (10.0, 0.003) }, 20), 12);   // 점 하나 → 그 값(음수로)
        Assert.True(double.IsNaN(WaterQualityDiag.KbAt(Array.Empty<(double, double)>(), 20)));
        Assert.Equal(-0.0042 * 24, WaterQualityDiag.PerDay(-0.0042), 12);
    }

    [Fact]
    public void 기준_위반_판정_설명서_89쪽_표()
    {
        Assert.True(WaterQualityDiag.Violates(WqItem.FreeChlorine, 0.05));
        Assert.False(WaterQualityDiag.Violates(WqItem.FreeChlorine, 0.1));
        Assert.False(WaterQualityDiag.Violates(WqItem.FreeChlorine, 4.0));
        Assert.True(WaterQualityDiag.Violates(WqItem.FreeChlorine, 4.01));
        Assert.True(WaterQualityDiag.Violates(WqItem.EColi, 1));
        Assert.False(WaterQualityDiag.Violates(WqItem.TotalColiform, 0));
        Assert.False(WaterQualityDiag.Violates(WqItem.Hpc, 100));
        Assert.True(WaterQualityDiag.Violates(WqItem.Hpc, 101));
        Assert.True(WaterQualityDiag.Violates(WqItem.Ph, 8.6));
        Assert.True(WaterQualityDiag.Violates(WqItem.Ph, 5.7));
        Assert.True(WaterQualityDiag.Violates(WqItem.Manganese, 0.06));
        Assert.False(WaterQualityDiag.Violates(WqItem.Thm, 0.1));
    }

    [Fact]
    public void 기초진단_통계와_위반율_손셈()
    {
        var s = new[]
        {
            new WqSample("가", null, new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 0.6, [WqItem.Iron] = 0.2 }),
            new WqSample("가", null, new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 0.8, [WqItem.Iron] = 0.4 }),
            new WqSample("가", null, new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 1.0 }),
        };
        var r = WaterQualityDiag.Basic(s);
        var cl = r.Single(x => x.Item == WqItem.FreeChlorine);
        Assert.Equal((3, 0.6, 1.0, 0), (cl.Count, cl.Min, cl.Max, cl.Violations));
        Assert.Equal(0.8, cl.Mean, 12);
        Assert.Equal(0.2, cl.StdDev, 12);        // 표본 표준편차
        Assert.Equal(0.25, cl.Cv, 12);           // 0.2 ÷ 0.8
        Assert.Equal(0, cl.ViolationPct, 12);
        var fe = r.Single(x => x.Item == WqItem.Iron);
        Assert.Equal((2, 1), (fe.Count, fe.Violations));
        Assert.Equal(50, fe.ViolationPct, 12);
        Assert.Equal("0.3 mg/L 이하", fe.Standard);
        Assert.Equal(-37.5, WaterQualityDiag.FluctuationPct(0.5, 0.8), 12);
        Assert.True(double.IsNaN(WaterQualityDiag.FluctuationPct(0.5, 0)));
        Assert.True(double.IsNaN(WaterQualityDiag.ViolationPct(0, 0)));
    }

    [Fact]
    public void 조건값_구간_경계_설명서_91쪽()
    {
        double C(WqItem i, double v) => WaterQualityDiag.Condition(i, v);
        // 잔류염소: 4.0 이상 0 · 1.0 ~ 4.0 0.25 · 0.7 ~ 1.0 0.5 · 0.4 ~ 0.7 0.75 · 0.1 ~ 0.4 1 · 0.1 미만 0
        Assert.Equal(new[] { 0, 0.25, 0.25, 0.5, 0.75, 1, 1, 0 }, new[] { 4.0, 3.99, 1.0, 0.99, 0.61, 0.34, 0.1, 0.099 }.Select(v => C(WqItem.FreeChlorine, v)).ToArray());
        // pH: 5.8 이하 · 8.3 이상 0 · 사이 1
        Assert.Equal(new[] { 0.0, 1, 1, 0 }, new[] { 5.8, 5.81, 8.29, 8.3 }.Select(v => C(WqItem.Ph, v)).ToArray());
        // 일반세균: N.D.(0) 1 · 100 미만 0.5 · 100 이상 0
        Assert.Equal(new[] { 1, 0.5, 0 }, new[] { 0.0, 5, 100 }.Select(v => C(WqItem.Hpc, v)).ToArray());
        Assert.Equal(new[] { 1.0, 0 }, new[] { 0.0, 1 }.Select(v => C(WqItem.EColi, v)).ToArray());
        // 망간 0.005 ~ 0.015 → 0.75(원문 «0.015 ~ 0.005») · THM 60 ㎍/L(0.06 mg/L) 이상 0.25 · 구리 0.116 → 0.75
        Assert.Equal(0.75, C(WqItem.Manganese, 0.01));
        Assert.Equal(0.25, C(WqItem.Thm, 0.06));
        Assert.Equal(0.5, C(WqItem.Haa, 0.03));
        Assert.Equal(0.75, C(WqItem.Copper, 0.116));
        Assert.Equal(1.0, C(WqItem.Chloride, 10));
        Assert.True(double.IsNaN(C(WqItem.Iron, double.NaN)));
        Assert.Equal(1.0, new WqOptions().Weights.Values.Sum(), 12);
        Assert.Equal(14, new WqOptions().Weights.Count);
    }

    [Fact]
    public void 수질안전성_정수장_예시_97_25점_설명서_93쪽()
    {
        // 화면 줄 «2008-01-02 │ Ⅰ │ 97.25 │ 잔류염소 0.61 · 일반세균 0 · 대장균군 불검출 · 총대장균군 불검출 · 철 0 · 구리 0 · 망간 0 …».
        // 안 보이는 항목은 모두 가장 좋은 구간에 든다고 두면 = 100 − 0.11 × (1 − 0.75) × 100 = 97.25
        var v = new Dictionary<WqItem, double>
        {
            [WqItem.FreeChlorine] = 0.61, [WqItem.Hpc] = 0, [WqItem.EColi] = 0, [WqItem.TotalColiform] = 0,
            [WqItem.Iron] = 0, [WqItem.Copper] = 0, [WqItem.Manganese] = 0, [WqItem.Zinc] = 0, [WqItem.Turbidity] = 0.05,
            [WqItem.Thm] = 0.005, [WqItem.Haa] = 0.005, [WqItem.Ammonia] = 0, [WqItem.Chloride] = 10, [WqItem.Ph] = 7.0,
        };
        var s = WaterQualityDiag.Safety("정수장", v);
        Assert.Equal(97.25, s.Score, 9);
        Assert.Equal(1, s.Grade);
        Assert.Equal("Ⅰ 양호", s.GradeText);
        Assert.Empty(s.Missing);
    }

    [Fact]
    public void 등급_경계와_빠진_항목()
    {
        Assert.Equal(new[] { 1, 2, 2, 3, 3, 4, 0 }, new[] { 75, 74.99, 50, 49.99, 25, 24.99, double.NaN }.Select(WaterQualityDiag.GradeOf).ToArray());
        // 미생물 4항목만(모두 가장 좋음) — 맞춤: 100 · 원식(맞춤 끔): (0.11 + 0.10 + 0.12 + 0.12) × 100 = 45
        var micro = new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 0.3, [WqItem.Hpc] = 0, [WqItem.EColi] = 0, [WqItem.TotalColiform] = 0 };
        var n = WaterQualityDiag.Safety("관말", micro);
        Assert.Equal(100, n.Score, 9);
        Assert.Equal(10, n.Missing.Count);
        var raw = WaterQualityDiag.Safety("관말", micro, new WqOptions { NormalizeMissing = false });
        Assert.Equal(45, raw.Score, 9);
        Assert.Equal(3, raw.Grade);
        var none = WaterQualityDiag.Safety("빈곳", new Dictionary<WqItem, double>());
        Assert.Equal(0, none.Grade);
        Assert.Equal("평가 못 함", none.GradeText);
    }

    [Fact]
    public void 지점별_안전성은_항목별_최댓값()
    {
        var s = new[]
        {
            new WqSample("가", new DateTime(2011, 5, 15), new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 0.3, [WqItem.Iron] = 0.2 }),
            new WqSample("가", new DateTime(2011, 5, 16), new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 1.2, [WqItem.Iron] = 0.01 }),
            new WqSample("나", null, new Dictionary<WqItem, double> { [WqItem.FreeChlorine] = 0.3 }),
        };
        var r = WaterQualityDiag.SafetyByPoint(s);
        Assert.Equal(new[] { "가", "나" }, r.Select(x => x.Point).ToArray());
        Assert.Equal(0.25, r[0].Conditions[WqItem.FreeChlorine]);   // 최댓값 1.2
        Assert.Equal(0.25, r[0].Conditions[WqItem.Iron]);           // 최댓값 0.2
        // (0.11 × 0.25 + 0.04 × 0.25) ÷ 0.15 × 100 = 25
        Assert.Equal(25, r[0].Score, 9);
        Assert.Equal(100, r[1].Score, 9);
    }
}
