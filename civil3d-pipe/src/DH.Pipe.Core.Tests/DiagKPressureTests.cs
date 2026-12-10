using DH.Pipe.Core.Hydro;
using Xunit;

namespace DH.Pipe.Core.Tests;

public class DiagKPressureTests
{
    /// <summary>설명서 80쪽 화면 예시 구역(급수전 319 · 가정 55 · 비가정 410 · 표고 3.9 / 2.1 / 2.5 · 대수용가 «역전» 14,585 ㎥/월).</summary>
    private static KpSite Site() => new()
    {
        Taps = 319, DomesticCustomers = 55, NonDomesticCustomers = 410,
        InletElevM = 3.9, AzpElevM = 2.1, CpElevM = 2.5,
        LargeUsers = { new KpLargeUser("역전", 14585) }, N1 = 1.0, NonDomesticDailyM3 = 345,
    };

    /// <summary>설명서 82쪽 현재상태 표의 세 줄(00-01 · 04-05 · 07-08) — 수압종속은 화면 값 그대로 넣음.</summary>
    private static KpState ScreenState()
    {
        var hours = new[]
        {
            new KpHourInput(64.92, 60.62, 60.22, 77.40),
            new KpHourInput(65.81, 63.71, 63.31, 60.28),
            new KpHourInput(64.43, 60.03, 59.63, 78.60),
        };
        return KPressure.CurrentFromSplit(hours, new[] { 46.20, 46.92, 45.85 }, Site(), 1);
    }

    [Fact]
    public void 야간소비량_설명서_81쪽_화면값()
    {
        var n = KPressure.NightUse(Site(), 60.28);
        Assert.Equal(0.16, Math.Round(n.SupplyLeakM3h, 2));
        Assert.Equal(0.03, Math.Round(n.IndoorLeakM3h, 2));
        Assert.Equal(0.09, Math.Round(n.DomesticM3h, 2));
        Assert.Equal(3.28, Math.Round(n.NonDomesticM3h, 2));
        Assert.Equal(9.80, Math.Round(n.ExceptionalM3h, 2));
        Assert.Equal(13.36, Math.Round(n.IndependentM3h, 2));
        // 화면 47.11 = 60.28 − (0.09 + 3.28 + 9.80 · 반올림한 칸의 합 13.17). 반올림 없이는 60.28 − 13.1752 = 47.105
        Assert.Equal(47.11, n.NightLeakM3h, 0.01);
        Assert.Equal(60.28 - (55 * 1.7 + 410 * 8) / 1000 - 14585 / 744.0 * 0.5, n.NightLeakM3h, 9);
    }

    [Fact]
    public void N1_수압단계시험_설명서_81쪽()
    {
        // 평균지점 수압 · 누수량(= 유입량 − 총야간사용량 13.36)
        var st = new[] { (52.0, 72 - 13.36), (42.6, 61.2 - 13.36), (38.0, 56.2 - 13.36), (34.0, 53.7 - 13.36) };
        var (pairs, mean) = KPressure.N1FromSteps(st);
        Assert.Equal(new[] { 1.02, 1.00, 0.97, 0.88, 0.76, 0.54 }, pairs.Select(v => Math.Round(v, 2)).ToArray());
        Assert.Equal(0.86, Math.Round(mean, 2));
    }

    [Fact]
    public void N1_핸드북_표6_9()
    {
        // 핸드북 6.8 표 6.9 — 누수량 = 유입량 − 2.79
        var st = new[] { (22.0, 26.0 - 2.79), (18.0, 22.9 - 2.79), (15.0, 20.3 - 2.79), (9.0, 15.3 - 2.79) };
        var (pairs, mean) = KPressure.N1FromSteps(st);
        Assert.Equal(new[] { 0.71, 0.74, 0.76, 0.69, 0.68, 0.66 }, pairs.Select(v => Math.Round(v, 2)).ToArray());
        Assert.Equal(0.71, Math.Round(mean, 2));
        Assert.True(double.IsNaN(KPressure.N1(20, 10, 20, 8)));     // 수압이 같으면 셀 수 없음
    }

    [Fact]
    public void 현재상태_손실수두와_K_설명서_82쪽()
    {
        var s = ScreenState();
        Assert.Equal(6.10, Math.Round(s.Hours[0].HeadlossAzpM, 2));
        Assert.Equal(0.001018, Math.Round(s.Hours[0].KAzp, 6));
        Assert.Equal(3.90, Math.Round(s.Hours[1].HeadlossAzpM, 2));
        Assert.Equal(0.001073, Math.Round(s.Hours[1].KAzp, 6));
        Assert.Equal(6.20, Math.Round(s.Hours[2].HeadlossAzpM, 2));
        Assert.Equal(0.001004, Math.Round(s.Hours[2].KAzp, 6));
        Assert.Equal(31.20, s.Hours[0].IndependentM3h, 9);
        Assert.Equal(13.36, s.Hours[1].IndependentM3h, 9);
        Assert.NotNull(s.Night);
        Assert.Contains(s.Warnings, w => w.Contains("24개가 아님"));
    }

    [Fact]
    public void 고정유출_20m_설명서_83쪽()
    {
        var f = KPressure.FixedOutlet(ScreenState(), Site(), 20);
        var h0 = f.Hours[0];
        Assert.Equal((20.00, 19.63, 19.23, 2.17, 2.17, 46.16, 14.96, 31.20),
            (h0.OutletPressureM, R(h0.AzpPressureM), R(h0.CpPressureM), R(h0.HeadlossAzpM), R(h0.HeadlossCpM), R(h0.FlowM3h), R(h0.DependentM3h), R(h0.IndependentM3h)));
        Assert.Equal(8.04, h0.FlowCoef, 0.015);
        var h1 = f.Hours[1];     // 04-05
        Assert.Equal((20.91, 20.51, 0.89, 28.76, 15.40), (R(h1.AzpPressureM), R(h1.CpPressureM), R(h1.HeadlossAzpM), R(h1.FlowM3h), R(h1.DependentM3h)));
        Assert.Equal(4.96, h1.FlowCoef, 0.015);
        var h2 = f.Hours[2];     // 07-08
        Assert.Equal((19.52, 19.12, 2.28, 47.66, 14.91), (R(h2.AzpPressureM), R(h2.CpPressureM), R(h2.HeadlossAzpM), R(h2.FlowM3h), R(h2.DependentM3h)));
        Assert.Equal(8.34, h2.FlowCoef, 0.015);
        Assert.Equal(KpMode.FixedOutlet, f.Mode);
        Assert.Equal(1, f.MnfHour);
    }

    [Fact]
    public void 시간제어_07시_30m_설명서_84쪽()
    {
        var t = KPressure.TimeControl(ScreenState(), Site(), new[] { 20.0, 20.0, 30.0 });
        var h = t.Hours[2];
        Assert.Equal((30.00, 28.79, 28.39, 3.01, 3.01, 54.74, 21.99, 32.75),
            (h.OutletPressureM, R(h.AzpPressureM), R(h.CpPressureM), R(h.HeadlossAzpM), R(h.HeadlossCpM), R(h.FlowM3h), R(h.DependentM3h), R(h.IndependentM3h)));
        Assert.Equal(10.89, h.FlowCoef, 0.015);
        Assert.Throws<ArgumentException>(() => KPressure.TimeControl(ScreenState(), Site(), new[] { 20.0 }));
    }

    [Fact]
    public void 유량비례_목표15m_설명서_85쪽()
    {
        var f = KPressure.FlowProportional(ScreenState(), Site(), 15);
        var h = f.Hours[0];
        Assert.Equal((15.48, 15.40, 15.00, 1.88, 42.94, 11.74, 31.20),
            (R(h.OutletPressureM), R(h.AzpPressureM), R(h.CpPressureM), R(h.HeadlossAzpM), R(h.FlowM3h), R(h.DependentM3h), R(h.IndependentM3h)));
        Assert.Equal(7.13, h.FlowCoef, 0.015);
        Assert.All(f.Hours, x => Assert.Equal(15.0, x.CpPressureM, 6));
        // 못 닿는 목표 → 감압 안 함 + 알림
        var hi = KPressure.FlowProportional(ScreenState(), Site(), 70);
        Assert.All(hi.Hours, x => Assert.Equal(x.InletPressureM, x.OutletPressureM, 9));
        Assert.Contains(hi.Warnings, w => w.Contains("목표"));
    }

    [Fact]
    public void 편익과_회수기간_설명서_86쪽_세_줄()
    {
        // 설명서 82 ~ 85쪽 요약 칸(수압종속 · 수압독립 · 총 유입 ㎥/일 · 주/야 계수 · 평균수압 · 임계 최소) → 86쪽 결과 표
        var cur = new KpSummary(1092.60, 1068.58, 2161.18, 23.29, 58.79, 52.97);
        var fixedS = new KpSummary(347.21, 1068.58, 1415.79, 22.54, 18.70, 15.69);
        var timeS = new KpSummary(426.99, 1068.58, 1495.57, 19.42, 22.86, 16.65);
        var flowS = new KpSummary(286.91, 1068.58, 1355.49, 22.26, 15.40, 15.00);

        var now = KPressure.Benefit(cur, cur, KpMode.Current, 345);
        Assert.Equal(788831, now.AnnualInflowM3, 1.0);
        Assert.Equal(0, now.SavedTotalM3y, 9);

        var b = KPressure.Benefit(cur, fixedS, KpMode.FixedOutlet, 345);
        Assert.Equal(516763, b.AnnualInflowM3, 1.0);
        Assert.Equal(272067, b.SavedLossM3y, 1.0);
        Assert.Equal(12613, b.SavedConsumptionM3y, 1.0);
        Assert.Equal(284681, b.SavedTotalM3y, 1.0);
        Assert.Equal(108827, b.PurchaseSavingKwon, 1.0);
        Assert.Equal(-8274, b.RevenueLossKwon, 1.0);
        Assert.Equal(100552, b.BenefitKwon, 1.0);
        Assert.Equal(11000, b.FixedCostKwon, 9);
        Assert.Equal(1.31, Math.Round(b.PaybackMonths, 2));
        Assert.Equal(1.4, b.PaybackMonthsShown, 9);              // 화면 1.4(올림)

        var t = KPressure.Benefit(cur, timeS, KpMode.TimeControl, 345);
        Assert.Equal((545883.0, 242948.0, 10890.0, 253837.0), (Math.Round(t.AnnualInflowM3), Math.Round(t.SavedLossM3y), Math.Round(t.SavedConsumptionM3y), Math.Round(t.SavedTotalM3y)));
        Assert.Equal((97179.0, -7144.0, 90035.0), (Math.Round(t.PurchaseSavingKwon), Math.Round(t.RevenueLossKwon), Math.Round(t.BenefitKwon)));
        Assert.Equal(5020, t.FixedCostKwon, 9);
        Assert.Equal(0.7, t.PaybackMonthsShown, 9);

        var f = KPressure.Benefit(cur, flowS, KpMode.FlowProportional, 345);
        Assert.Equal((494754.0, 294077.0, 14123.0, 308200.0), (Math.Round(f.AnnualInflowM3), Math.Round(f.SavedLossM3y), Math.Round(f.SavedConsumptionM3y), Math.Round(f.SavedTotalM3y)));
        Assert.Equal((117631.0, -9265.0, 108366.0), (Math.Round(f.PurchaseSavingKwon), Math.Round(f.RevenueLossKwon), Math.Round(f.BenefitKwon)));
        Assert.Equal(0.6, f.PaybackMonthsShown, 9);
    }

    [Fact]
    public void 현재상태_FAVAD_가르기_24시간_손셈()
    {
        // 표고 모두 0 · 유입 수압 60 · 평균지점 수압: 0 ~ 5시 50 · 6 ~ 23시 40 · 임계 = 평균지점 · 유입유량: 3시 20(최소) · 0 ~ 5시 30 · 6 ~ 23시 50
        // 비가정 500 → 야간 사용 4 ㎥/hr(급수전 · 가정 없음) → 수압종속 누수 16 · N1 1 → 밤 16 · 낮 16 × 40/50 = 12.8
        var hours = Enumerable.Range(0, 24).Select(t =>
        {
            double pz = t < 6 ? 50 : 40, q = t == 3 ? 20 : t < 6 ? 30 : 50;
            return new KpHourInput(60, pz, pz, q);
        }).ToList();
        var site = new KpSite { NonDomesticCustomers = 500 };
        var s = KPressure.Current(hours, site);
        Assert.Equal(3, s.MnfHour);
        Assert.Equal(16, s.Hours[0].DependentM3h, 9);
        Assert.Equal(14, s.Hours[0].IndependentM3h, 9);
        Assert.Equal(12.8, s.Hours[10].DependentM3h, 9);
        Assert.Equal(37.2, s.Hours[10].IndependentM3h, 9);
        var sum = s.Summary;
        Assert.Equal(6 * 16 + 18 * 12.8, sum.DependentM3d, 9);         // 326.4
        Assert.Equal(20 + 5 * 30 + 18 * 50, sum.InflowM3d, 9);          // 1070
        Assert.Equal(326.4 / 16, sum.DayNightFactor, 9);                 // 20.4
        Assert.Equal(42.5, sum.MeanAzpPressureM, 9);
        Assert.Equal(40, sum.MinCpPressureM, 9);
        Assert.Equal(16 * 20.4, s.DailyLeakM3d, 9);                      // 야간누수량 16 × 20.4
        Assert.Equal(100 * 326.4 / 1070, s.NonRevenuePct, 9);
        Assert.Equal(10, s.Hours[0].HeadlossAzpM, 9);
        Assert.Equal(10 / 900.0, s.Hours[0].KAzp, 12);
        Assert.Empty(s.Warnings);
        // N1 1.5 → 낮 16 × 0.8^1.5
        var s15 = KPressure.Current(hours, new KpSite { NonDomesticCustomers = 500, N1 = 1.5 });
        Assert.Equal(16 * Math.Pow(0.8, 1.5), s15.Hours[10].DependentM3h, 9);
    }

    [Fact]
    public void 일누수량_설명서_화면_값과_반올림만_다름()
    {
        // 화면: 47.11 × 23.29 = 1097.19 — 반올림 안 한 값(47.105 × 1092.60/46.92)은 1096.9
        double nd = 1092.60 / 46.92;
        Assert.Equal(23.29, Math.Round(nd, 2));
        var n = KPressure.NightUse(Site(), 60.28);
        Assert.InRange(n.NightLeakM3h * nd, 1096.5, 1097.3);
        Assert.Equal(50.8, Math.Round(100 * 1097.19 / 2161.18, 1));
    }

    [Fact]
    public void 가장_낮은_고정유출_수압_찾기()
    {
        var s = ScreenState();
        double? o = KPressure.MinFixedOutlet(s, Site(), 15);
        Assert.NotNull(o);
        var f = KPressure.FixedOutlet(s, Site(), o!.Value);
        Assert.Equal(15, f.Hours.Min(h => h.CpPressureM), 4);
        Assert.Null(KPressure.MinFixedOutlet(s, Site(), 100));
    }

    [Fact]
    public void 밸브_유량계수_와_구경_선정()
    {
        Assert.Equal(8.04, KPressure.FlowCoef(46.16, 64.92, 20), 0.01);
        Assert.Equal(10.89, KPressure.FlowCoef(54.74, 64.43, 30), 0.01);
        Assert.True(double.IsNaN(KPressure.FlowCoef(40, 30, 30)));

        var a = KpValveTable.A;
        Assert.Equal(8, a.RatioAt(20), 9);
        Assert.Equal(70, a.RatioAt(70), 9);
        Assert.Equal(20, a.OpeningAt(8), 9);
        Assert.Equal(19, a.RatioAt(25), 9);                              // 20 % 8 · 30 % 30 의 가운데 = 8 + 22 × 0.5

        // 유량계수 6 · 40 → A형식 D50(58 × 8 % = 4.64 ~ 58 × 70 % = 40.6 안)
        var st = State((10, 60, 20, 6), (50, 60, 20, 40));
        var v = KPressure.SizeValve(st, KpValveTable.A);
        Assert.Equal(50.0, v.DiameterMm);
        Assert.Equal((10.0, 50.0, 6.0, 40.0, 40.0, 40.0), (v.MinFlowM3h, v.MaxFlowM3h, v.MinCoef, v.MaxCoef, v.MinDiffM, v.MaxDiffM));
        Assert.Equal(20 + 10 * (100 * 6 / 58.0 - 8) / 22, v.MinOpeningPct, 9);
        Assert.Equal(65 + 5 * (100 * 40 / 58.0 - 65) / 5, v.MaxOpeningPct, 9);
        Assert.Equal(50 / 3600.0 / (Math.PI * 0.05 * 0.05 / 4), v.MaxVelocityMs, 9);
        // D50 에 50 ㎥/h = 7.1 m/s → 사용유속 3 m/s 초과(핸드북 7.4.6(6)) · 개도에 맞는 더 큰 구경이 없어 구경은 주되 알림
        Assert.Contains("유속", v.Note);
        // 유속을 안 보면(한도 0) 알림 없음
        var noV = KpValveTable.A; noV.MaxVelocityMs = 0;
        Assert.Equal("", KPressure.SizeValve(st, noV).Note);
        // 유량이 작으면(최대 20 ㎥/h = 2.8 m/s) 알림 없음
        var slow = KPressure.SizeValve(State((5, 60, 20, 6), (20, 60, 20, 40)), KpValveTable.A);
        Assert.Equal((50.0, ""), (slow.DiameterMm, slow.Note));
        // B형식은 20 % 비율이 30 % 라 D50 아래 끝 17.4 > 6 → 맞는 구경 없음
        Assert.Null(KPressure.SizeValve(st, KpValveTable.B).DiameterMm);
        // 유량계수 20 · 100 → A형식 D100(18.4 ~ 161)
        Assert.Equal(100.0, KPressure.SizeValve(State((10, 60, 20, 20), (50, 60, 20, 100)), KpValveTable.A).DiameterMm);
        // 감압 없는 상태 → 못 고름
        Assert.Null(KPressure.SizeValve(ScreenState(), KpValveTable.A).DiameterMm);
    }

    private static KpState State(params (double Q, double Pin, double Pout, double Coef)[] rows)
    {
        var s = new KpState { Mode = KpMode.FixedOutlet };
        int i = 0;
        foreach (var r in rows)
            s.Hours.Add(new KpHour(i++, r.Pin, r.Pout, r.Pout, r.Pout, 0, 0, r.Q, r.Q, 0, 0, 0, r.Coef, false));
        return s;
    }

    [Fact]
    public void 유출수압_맞춤선_손셈()
    {
        // (10, 12) · (20, 14) · (30, 16) → y = 0.2x + 10 · R² 1
        var st = State((10, 60, 12, 1), (20, 60, 14, 1), (30, 60, 16, 1));
        var (b, a, r2) = st.OutletProfile;
        Assert.Equal(0.2, b, 9);
        Assert.Equal(10, a, 9);
        Assert.Equal(1, r2, 9);
    }

    private static double R(double v) => Math.Round(v, 2);
}
