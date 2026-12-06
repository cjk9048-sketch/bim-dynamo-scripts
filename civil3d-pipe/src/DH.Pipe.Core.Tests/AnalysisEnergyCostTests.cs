using DH.Pipe.Core.Hydro;
using DH.Pipe.Core.Hydro.Analysis;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class AnalysisEnergyCostTests
{
    /// <summary>시험용 단가(원) — 꾸민 숫자(실제 요금이 아님). 계절 [여름 · 봄가을 · 겨울] × 시간대 [경 · 중간 · 최대].</summary>
    private static PowerTariff Tariff() => new()
    {
        BasicWonPerKwMonth = 1000,
        EnergyWonPerKwh = new[] { new double[] { 50, 100, 150 }, new double[] { 40, 80, 120 }, new double[] { 60, 110, 160 } },
    };

    private static PumpDay Flat(string id, double kw, double vol) => new() { Id = id, Kw = Enumerable.Repeat(kw, 24).ToArray(), VolumeM3 = vol };

    [Fact]
    public void 직접_계산_P_는_9_8_곱하기_Q_곱하기_H_나누기_효율()
    {
        // 손셈: Q 100 L/s = 0.1 ㎥/s · H 50 m · η 0.8 → 9.8 × 0.1 × 50 ÷ 0.8 = 61.25 kW · 양수량 100 × 3.6 × 24 = 8640 ㎥/일
        var d = EnergyCost.FromFlowHead("PU1", Enumerable.Repeat(100.0, 24).ToArray(), Enumerable.Repeat(50.0, 24).ToArray(), 0.8);
        Assert.All(d.Kw, k => Assert.Equal(61.25, k, 9));
        Assert.Equal(8640, d.VolumeM3, 9);
        Assert.Empty(d.Warnings);
        var pct = EnergyCost.FromFlowHead("PU1", Enumerable.Repeat(100.0, 24).ToArray(), Enumerable.Repeat(50.0, 24).ToArray(), 80);
        Assert.Equal(61.25, pct.Kw[0], 9);
        Assert.Contains(pct.Warnings, w => w.Contains("%"));
    }

    [Fact]
    public void 직접_계산_경계_효율_0_값_수_틀림_음수()
    {
        var z = EnergyCost.FromFlowHead("A", new double[24], new double[24], 0);
        Assert.All(z.Kw, k => Assert.Equal(0, k));
        Assert.NotEmpty(z.Warnings);
        var n = EnergyCost.FromFlowHead("B", new double[3], new double[24], 0.7);
        Assert.Contains(n.Warnings, w => w.Contains("24값"));
        var q = Enumerable.Repeat(10.0, 24).ToArray(); q[0] = -5;
        var neg = EnergyCost.FromFlowHead("C", q, Enumerable.Repeat(20.0, 24).ToArray(), 0.5);
        Assert.Equal(0, neg.Kw[0]);
        Assert.Contains(neg.Warnings, w => w.Contains("음수"));
    }

    [Fact]
    public void 동력비_손셈_100_kW_하루_내내_계약_120_kW()
    {
        // 하루 2400 kWh · 시간대는 처음 값표(경 10시간 · 중간 8 · 최대 6)
        //   여름 하루 = 1000×50 + 800×100 + 600×150 = 220,000 원 × 92일(6~8월) = 20,240,000
        //   봄가을 하루 = 1000×40 + 800×80 + 600×120 = 176,000 원 × 153일 = 26,928,000
        //   겨울 하루 = 1000×60 + 800×110 + 600×160 = 244,000 원 × 120일 = 29,280,000
        //   전력량요금 76,448,000 + 기본요금 120 × 1000 × 12 = 1,440,000 → 77,888,000 원/년
        var r = EnergyCost.Calc(new[] { Flat("PU1", 60, 600), Flat("PU2", 40, 400) }, Tariff(), 120);
        Assert.Equal(2400, r.DailyKwh, 9);
        Assert.Equal(100, r.PeakKw, 9);
        Assert.Equal(100, r.AvgKw, 9);
        Assert.Equal(1440, r.PumpDailyKwh["PU1"], 9);
        Assert.Equal(876000, r.AnnualKwh, 6);
        Assert.Equal(76448000, r.AnnualEnergyWon, 3);
        Assert.Equal(1440000, r.AnnualBasicWon, 3);
        Assert.Equal(77888000, r.AnnualWon, 3);
        Assert.Equal(31 * 220000 + 120000, r.MonthWon[6], 3);     // 7월
        Assert.Equal(31 * 244000 + 120000, r.MonthWon[0], 3);     // 1월
        Assert.Equal(1000, r.VolumeM3PerDay, 9);
        Assert.Equal(77888000.0 / 365000, r.WonPerM3, 9);
        Assert.Equal(2.4, r.KwhPerM3, 9);
        Assert.Equal(77888000.0 / 365, r.DailyWon, 6);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void 처음_값_요금표는_단가_0_이라_사용자_확인을_알리고_시간대_나누기는_정해져_있다()
    {
        var t = new PowerTariff();
        foreach (PowerSeason s in Enum.GetValues<PowerSeason>())
        {
            Assert.Equal(10, Enumerable.Range(0, 24).Count(h => t.BandOf(s, h) == LoadBand.Light));
            Assert.Equal(8, Enumerable.Range(0, 24).Count(h => t.BandOf(s, h) == LoadBand.Mid));
            Assert.Equal(6, Enumerable.Range(0, 24).Count(h => t.BandOf(s, h) == LoadBand.Peak));
        }
        Assert.Equal(PowerSeason.Summer, t.SeasonOf(7));
        Assert.Equal(PowerSeason.Winter, t.SeasonOf(1));
        Assert.Equal(PowerSeason.SpringFall, t.SeasonOf(10));
        var r = EnergyCost.Calc(new[] { Flat("PU1", 50, 0) }, t);
        Assert.Equal(0, r.AnnualWon);
        Assert.Equal(50, r.ContractKw);                           // 계약전력이 없으면 최대 kW
        Assert.Contains(r.Warnings, w => w.Contains("기본요금 단가 0"));
        Assert.Contains(r.Warnings, w => w.Contains("전력량요금 단가가 0"));
        Assert.Contains(r.Warnings, w => w.Contains("계약전력이 없음"));
        Assert.Contains(r.Warnings, w => w.Contains("양수량 0"));
        Assert.Equal(0, r.WonPerM3);
    }

    [Fact]
    public void 동력비_경계_펌프_없음_값_수_틀림_음수_kW()
    {
        var e = EnergyCost.Calc(Array.Empty<PumpDay>(), Tariff());
        Assert.Equal(0, e.AnnualWon);
        Assert.Contains(e.Warnings, w => w.Contains("펌프 없음"));
        var bad = new PumpDay { Id = "X", Kw = new double[5] };
        var kw = Enumerable.Repeat(10.0, 24).ToArray(); kw[0] = -50;
        var r = EnergyCost.Calc(new[] { bad, new PumpDay { Id = "Y", Kw = kw, VolumeM3 = 10 } }, Tariff(), 10);
        Assert.Contains(r.Warnings, w => w.Contains("X") && w.Contains("24값"));
        Assert.Equal(230, r.DailyKwh, 9);                          // 음수 kW 는 0 으로
    }

    [Fact]
    public void EPANET_결과의_펌프_에너지로_하루_kWh_를_내고_유량_양정_꼴로_시각에_나눈다()
    {
        // 펌프 에너지: 가동률 50 % · 평균 80 kW(가동 중) → 하루 80 × 0.5 × 24 = 960 kWh
        // 보고 24번(1시간): 0~11시 유량 360 ㎥/h(100 L/s) · 양정 50 m(손실 −50) · 12~23시 멈춤 → 0~11시에 80 kWh 씩 · 양수량 4320 ㎥
        string[] nodes = { "A", "B" }, links = { "P1", "PU" };
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 1, 2 }, 8, 1, 0, 24, 3600,
            (t, k, i) => 0,
            (t, k, i) => i == 1 && t < 12 ? (k == EpaOutFile.LFlow ? 360f : k == EpaOutFile.LHeadloss ? -50f : 0f) : 0f,
            (2, new float[] { 50, 75, 0.3f, 80, 90, 0 }));
        var d = EnergyCost.FromOut(o, "PU");
        Assert.Equal(960, d.Kw.Sum(), 4);
        Assert.Equal(80, d.Kw[0], 4);
        Assert.Equal(80, d.Kw[11], 4);
        Assert.Equal(0, d.Kw[12], 9);
        Assert.Equal(4320, d.VolumeM3, 3);
        Assert.Empty(d.Warnings);
        var miss = EnergyCost.FromOut(o, "없는펌프");
        Assert.All(miss.Kw, k => Assert.Equal(0, k));
        Assert.NotEmpty(miss.Warnings);
        var noRec = EnergyCost.FromOut(o, "P1");
        Assert.Contains(noRec.Warnings, w => w.Contains("에너지 기록 없음"));
    }

    [Fact]
    public void 모의_시작_시각을_주면_시각_칸이_그만큼_밀린다_M8()
    {
        // 위와 같은 결과(보고 0~11번째 시각에 80 kWh) · 모의 시작 6:00 → 시계 6~17시 칸 · 18~5시는 0
        string[] nodes = { "A", "B" }, links = { "P1", "PU" };
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 1, 2 }, 8, 1, 0, 24, 3600,
            (t, k, i) => 0,
            (t, k, i) => i == 1 && t < 12 ? (k == EpaOutFile.LFlow ? 360f : k == EpaOutFile.LHeadloss ? -50f : 0f) : 0f,
            (2, new float[] { 50, 75, 0.3f, 80, 90, 0 }));
        var d = EnergyCost.FromOut(o, "PU", startClockSec: 6 * 3600);
        Assert.Equal(0, d.Kw[0], 9);
        Assert.Equal(0, d.Kw[5], 9);
        Assert.Equal(80, d.Kw[6], 4);
        Assert.Equal(80, d.Kw[17], 4);
        Assert.Equal(0, d.Kw[18], 9);
        Assert.Equal(960, d.Kw.Sum(), 4);                          // 하루 합은 그대로
        // 22:00 시작 → 22 · 23 · 0~9시 칸(자정을 넘어 돈다)
        var late = EnergyCost.FromOut(o, "PU", startClockSec: 22 * 3600);
        Assert.Equal(80, late.Kw[22], 4);
        Assert.Equal(80, late.Kw[9], 4);
        Assert.Equal(0, late.Kw[10], 9);
        // 같은 kW 라도 최대부하 시각으로 밀리면 동력비가 달라진다
        var t = Tariff();
        Assert.NotEqual(EnergyCost.Calc(new[] { EnergyCost.FromOut(o, "PU") }, t, 80).AnnualWon,
                        EnergyCost.Calc(new[] { d }, t, 80).AnnualWon);
    }

    [Fact]
    public void 직접_계산은_숫자가_아닌_유량_양정을_0_으로_두고_알린다_효율은_종합효율_L5_L14()
    {
        var q = Enumerable.Repeat(100.0, 24).ToArray(); q[3] = double.NaN;
        var h = Enumerable.Repeat(50.0, 24).ToArray(); h[4] = double.PositiveInfinity;
        // 종합효율 0.8 × 0.9 = 0.72 → 9.8 × 0.1 × 50 ÷ 0.72 = 68.0556 kW
        var d = EnergyCost.FromFlowHead("P", q, h, 0.8 * 0.9);
        Assert.Equal(0, d.Kw[3]);
        Assert.Equal(0, d.Kw[4]);
        Assert.Equal(9.8 * 0.1 * 50 / 0.72, d.Kw[0], 9);
        Assert.All(d.Kw, k => Assert.True(double.IsFinite(k)));
        Assert.True(double.IsFinite(d.VolumeM3));
        Assert.Contains(d.Warnings, w => w.Contains("숫자가 아닌"));
        var nanEta = EnergyCost.FromFlowHead("P", Enumerable.Repeat(100.0, 24).ToArray(), Enumerable.Repeat(50.0, 24).ToArray(), double.NaN);
        Assert.All(nanEta.Kw, k => Assert.Equal(0, k));
        Assert.NotEmpty(nanEta.Warnings);
    }

    [Fact]
    public void 정상_상태_결과_한_시각뿐이면_빈_시는_앞_시_값을_이어_고르게_나눈다()
    {
        string[] nodes = { "A", "B" }, links = { "PU" };
        var o = AnalysisFakeOut.Make(nodes, links, new[] { 2 }, 5, 1, 0, 1, 3600,
            (t, k, i) => 0,
            (t, k, i) => k == EpaOutFile.LFlow ? 50f : k == EpaOutFile.LHeadloss ? -30f : 0f,
            (1, new float[] { 100, 70, 0.2f, 21, 21, 0 }));
        var d = EnergyCost.FromOut(o, "PU");
        Assert.All(d.Kw, k => Assert.Equal(21, k, 4));            // 21 × 1.0 × 24 ÷ 24
        Assert.Equal(50 * 3.6 * 24, d.VolumeM3, 3);
    }
}
