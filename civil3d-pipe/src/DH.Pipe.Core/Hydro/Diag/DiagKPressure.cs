namespace DH.Pipe.Core.Hydro;

// ★ 관망 진단 ② 수압관리 계산(K-PRESSURE) — 설명서 77 ~ 88쪽 · 핸드북 7.4 · 6.4.6.
//   관망해석 없이 유입점 · 평균수압지점(AZP) · 임계지점(CP)의 시간별 유량 · 수압만으로
//   현재상태 → 감압밸브(PRV) 세 방식(고정유출 · 시간제어 · 유량비례) → 누수 저감 · 편익 · 회수기간 → 밸브 구경.
//   기본식(설명서 78쪽): L1/L0 = (P1/P0)^N1 · hL = K·Q² (Q = ㎥/hr).
//   «되짚음» = 설명서에 식은 없고 화면 숫자로 맞춰 본 것(노트 «직접 셈») · «근거 없음 — 내 판단» = 설명서 붙임 B 2번처럼 원문에 없는 것.

/// <summary>한 시간의 측정값 — 유입지점 · 평균수압지점 · 임계지점 수압(m) · 유입유량(㎥/hr).</summary>
public sealed record KpHourInput(double InletPressureM, double AzpPressureM, double CpPressureM, double InflowM3h);

/// <summary>대수용가 한 곳 — 이름 · 월 사용량(㎥/월).</summary>
public sealed record KpLargeUser(string Name, double MonthlyM3);

/// <summary>구역 자료(설명서 80 ~ 81쪽 «자료입력» 탭).</summary>
public sealed class KpSite
{
    /// <summary>급수전 수 · 가정 수용가 수 · 비가정 수용가 수.</summary>
    public int Taps { get; set; }
    public int DomesticCustomers { get; set; }
    public int NonDomesticCustomers { get; set; }
    /// <summary>표고(EL.m) — 유입지점 · 평균수압지점 · 임계지점.</summary>
    public double InletElevM { get; set; }
    public double AzpElevM { get; set; }
    public double CpElevM { get; set; }
    /// <summary>대수용가(예외적 야간사용량의 바탕).</summary>
    public List<KpLargeUser> LargeUsers { get; set; } = new();
    /// <summary>현재 N1(수압누수지수) — 처음 값 1.0. 근거: 설명서 81쪽 · 핸드북 6.8 «수압단계시험을 못 하면 보통 1.0».</summary>
    public double N1 { get; set; } = 1.0;
    /// <summary>추정된 일일 비가정 총 소비량(㎥/일) — 요금자료로 넣음(설명서 81쪽 ⓕ). 절감된 소비량 계산에 쓴다.</summary>
    public double NonDomesticDailyM3 { get; set; }
    /// <summary>
    /// 임계지점 최소허용수압(m) — 처음 값 15. 근거: 설명서 80쪽 화면 예시(최대유량 시 15 · 야간 15).
    /// 화면은 «최대유량 시» · «야간» 두 칸인데 두 칸을 가르는 시간 규칙이 없어 하나로 묶음(근거 없음 — 내 판단).
    /// </summary>
    public double MinCpPressureM { get; set; } = 15;
}

/// <summary>계산 매개변수 — 처음 값은 설명서 화면 예시값.</summary>
public sealed class KpParams
{
    /// <summary>급수시설 수압독립 누수(L/hr/급수전) — 처음 값 0.5. 근거: 설명서 80쪽 «급수시설 · 옥내 누수는 각각 급수전 · 가정용 가구 수당 0.5 L/hr» + 화면 되짚음(319 × 0.5 = 0.16 ㎥/hr).</summary>
    public double SupplyIndependentLeakLph { get; set; } = 0.5;
    /// <summary>옥내 수압독립 누수(L/hr/가정 수용가) — 처음 값 0.5. 근거: 같은 곳(55 × 0.5 = 0.03 ㎥/hr).</summary>
    public double IndoorIndependentLeakLph { get; set; } = 0.5;
    /// <summary>가정 야간사용량(L/hr/수용가) — 처음 값 1.7. 근거: 설명서 81쪽 화면 예시 · 핸드북 5.9.3(2) 표 5.12 «1.7 ℓ/prop/hr».</summary>
    public double DomesticNightLph { get; set; } = 1.7;
    /// <summary>비가정 야간사용량(L/hr/수용가) — 처음 값 8. 근거: 설명서 81쪽 화면 예시 · 핸드북 5.9.3(2) «비가정 수용가 수 × 8 ℓ/hr».</summary>
    public double NonDomesticNightLph { get; set; } = 8;
    /// <summary>예외적 야간사용량 반영률(%) — 처음 값 50. 근거: 설명서 81쪽 화면 예시(대수용가를 실측했으면 실측과 같아지게 고칠 것).</summary>
    public double ExceptionalPct { get; set; } = 50;
    /// <summary>대수용가 월 사용량을 시간당으로 바꾸는 일수 — 처음 값 31. 근거: 설명서 81쪽 화면 되짚음(14,585 ÷ (31 × 24) × 0.5 = 9.80).</summary>
    public double LargeUserDaysPerMonth { get; set; } = 31;
    /// <summary>
    /// 밸브 유량계수 식의 배수 f — 유량계수 = Q(㎥/hr) ÷ √(f × (유입 수압 − PRV 유출 수압)(m)). 처음 값 0.734.
    /// 확인 필요 — 설명서에 식이 없고(붙임 B 2번), 83 ~ 85쪽 화면 숫자로 되짚은 짐작(46.16 ÷ √(0.734 × 44.92) = 8.04).
    /// 밸브 표(설명서 88쪽)가 이 값과 같은 단위라야 구경 선정이 맞다.
    /// </summary>
    public double FlowCoefFactor { get; set; } = 0.734;
}

/// <summary>
/// 야간소비량(설명서 81쪽 ⓖ · ㎥/hr) — 급수시설 누수 · 옥내 누수 · 가정 · 비가정 · 예외적 야간사용량 · 총 야간수압독립 소비량 ·
/// 야간최소유량 · 야간누수량(= 야간최소유량 − 가정 − 비가정 − 예외적).
/// </summary>
public sealed record KpNightUse(double SupplyLeakM3h, double IndoorLeakM3h, double DomesticM3h, double NonDomesticM3h, double ExceptionalM3h,
    double IndependentM3h, double MnfM3h, double NightLeakM3h);

/// <summary>
/// 표의 한 시간 — 유입 · PRV 유출(현재상태는 유입과 같음) · 평균지점 · 임계지점 수압(m) · 손실수두(m) · 유량 계 · 수압종속 · 수압독립(㎥/hr) ·
/// K 계수 · 밸브 유량계수(현재상태 · 감압 없는 시간은 NaN) · 임계지점 수압이 최소허용 미만인가.
/// </summary>
public sealed record KpHour(int Hour, double InletPressureM, double OutletPressureM, double AzpPressureM, double CpPressureM,
    double HeadlossAzpM, double HeadlossCpM, double FlowM3h, double DependentM3h, double IndependentM3h, double KAzp, double KCp,
    double FlowCoef, bool CpBelowMin);

/// <summary>요약 칸(설명서 82쪽) — 하루 수압종속 · 수압독립 · 총 유입유량(㎥/일) · 주간/야간 계수 · 평균수압(평균지점 · m) · 임계지점 최소수압(m).</summary>
public sealed record KpSummary(double DependentM3d, double IndependentM3d, double InflowM3d, double DayNightFactor, double MeanAzpPressureM, double MinCpPressureM);

/// <summary>상태 종류 — 현재상태 · 고정유출 · 시간제어 · 유량비례제어.</summary>
public enum KpMode { Current, FixedOutlet, TimeControl, FlowProportional }

/// <summary>한 상태(현재 또는 PRV 운영 뒤)의 시간별 표와 요약.</summary>
public sealed class KpState
{
    public KpMode Mode { get; set; }
    public List<KpHour> Hours { get; } = new();
    /// <summary>야간최소유량 시간의 줄 번호(0 부터) — 주간/야간 계수의 분모 자리.</summary>
    public int MnfHour { get; set; }
    /// <summary>야간소비량(현재상태만 · 그 밖은 null).</summary>
    public KpNightUse? Night { get; set; }
    public List<string> Warnings { get; } = new();

    /// <summary>
    /// 요약 — 하루 값 = 시간 줄의 합(줄이 24개가 아니면 × 24/줄 수) · 주간/야간 계수 = 하루 수압종속 ÷ 야간최소유량 시간의 수압종속
    /// (설명서 82쪽 되짚음 1092.60 ÷ 46.92 = 23.29) · 평균수압 = 평균지점 수압의 시간 평균.
    /// </summary>
    public KpSummary Summary
    {
        get
        {
            if (Hours.Count == 0) return new KpSummary(0, 0, 0, double.NaN, double.NaN, double.NaN);
            double f = 24.0 / Hours.Count;
            double dep = Hours.Sum(h => h.DependentM3h) * f;
            double mnfDep = MnfHour >= 0 && MnfHour < Hours.Count ? Hours[MnfHour].DependentM3h : double.NaN;
            return new KpSummary(dep, Hours.Sum(h => h.IndependentM3h) * f, Hours.Sum(h => h.FlowM3h) * f,
                mnfDep > 0 ? dep / mnfDep : double.NaN, Hours.Average(h => h.AzpPressureM), Hours.Min(h => h.CpPressureM));
        }
    }

    /// <summary>일누수량(㎥/일) = 야간누수량 × 주간/야간 계수(설명서 81쪽 되짚음 47.11 × 23.29 = 1097.19). 야간소비량이 없으면 NaN.</summary>
    public double DailyLeakM3d => Night is null ? double.NaN : Night.NightLeakM3h * Summary.DayNightFactor;

    /// <summary>무수율(%) = 일누수량 ÷ 하루 유입유량 × 100(설명서 81쪽 되짚음 1097.19 ÷ 2161.18 = 50.8 %).</summary>
    public double NonRevenuePct => Summary.InflowM3d > 0 ? 100 * DailyLeakM3d / Summary.InflowM3d : double.NaN;

    /// <summary>
    /// «PRV 유출수압 Profile»(설명서 85쪽) — 유량(㎥/hr, 가로)에 대한 PRV 유출수압(m, 세로)의 곧은 맞춤선 y = 기울기·x + 절편과 R².
    /// 줄이 둘 미만이면 NaN. 유량이 다 같으면 기울기 NaN.
    /// </summary>
    public (double Slope, double Intercept, double R2) OutletProfile
    {
        get
        {
            var pts = Hours.Where(h => double.IsFinite(h.FlowM3h) && double.IsFinite(h.OutletPressureM)).ToList();
            if (pts.Count < 2) return (double.NaN, double.NaN, double.NaN);
            double mx = pts.Average(h => h.FlowM3h), my = pts.Average(h => h.OutletPressureM);
            double sxx = pts.Sum(h => (h.FlowM3h - mx) * (h.FlowM3h - mx)), sxy = pts.Sum(h => (h.FlowM3h - mx) * (h.OutletPressureM - my));
            double syy = pts.Sum(h => (h.OutletPressureM - my) * (h.OutletPressureM - my));
            if (sxx <= 0) return (double.NaN, my, double.NaN);
            double b = sxy / sxx, a = my - b * mx;
            double res = pts.Sum(h => Math.Pow(h.OutletPressureM - (a + b * h.FlowM3h), 2));
            return (b, a, syy > 0 ? 1 - res / syy : 1);
        }
    }
}

/// <summary>비용 · 편익 계수(설명서 86쪽 «결과요약» 탭) — 처음 값은 화면 예시.</summary>
public sealed class KpCost
{
    /// <summary>변동비(원/㎥) — 처음 값 400(설명서 86쪽 화면). 누수 저감 편익 단가(원정수 구입 · 동력 · 약품 · 수선유지 …).</summary>
    public double VariableCostWonPerM3 { get; set; } = 400;
    /// <summary>평균요금(원/㎥) — 처음 값 656(설명서 86쪽 화면).</summary>
    public double AvgTariffWonPerM3 { get; set; } = 656;
    /// <summary>
    /// 승수(%) — 처음 값 100(설명서 86쪽 화면). «절감된 손실에 따른 편익을 조정하는 비율» 이라 절감된 구입량에만 곱함
    /// (확인 필요 — 화면 예시가 100 % 라 어디에 곱하는지 되짚을 수 없음).
    /// </summary>
    public double MultiplierPct { get; set; } = 100;
    /// <summary>수압종속 소비량 비율(%) — 가정 10 · 비가정 2(설명서 86쪽 화면).</summary>
    public double DomesticDependentPct { get; set; } = 10;
    public double NonDomesticDependentPct { get; set; } = 2;
    /// <summary>소비량 수정 N1 — 처음 값 0.5(설명서 86쪽 «수도꼭지에서 줄어들므로 오리피스와 같이 0.5»).</summary>
    public double ConsumptionN1 { get; set; } = 0.5;
    /// <summary>
    /// 고정비용(천원) — 차례 = [고정유출, 시간제어, 유량제어]. 처음 값은 설명서 86쪽 화면 예시 그대로
    /// (감압밸브 3,000 · 시간제어설비 2,000/10/10 · 유량제어설비 4,000/10/10 · 설치비 2,000 → 계 11,000 / 5,020 / 5,020).
    /// 열 뜻과 값이 어긋나 보이는 예시라 실제 단가로 바꿀 것.
    /// </summary>
    public double[] PrvKwon { get; set; } = { 3000, 3000, 3000 };
    public double[] TimeEquipKwon { get; set; } = { 2000, 10, 10 };
    public double[] FlowEquipKwon { get; set; } = { 4000, 10, 10 };
    public double[] InstallKwon { get; set; } = { 2000, 2000, 2000 };

    /// <summary>그 방식의 고정비용 계(천원). 현재상태는 0.</summary>
    public double FixedCostKwon(KpMode mode)
    {
        int i = mode switch { KpMode.FixedOutlet => 0, KpMode.TimeControl => 1, KpMode.FlowProportional => 2, _ => -1 };
        if (i < 0) return 0;
        static double At(double[] a, int k) => k < a.Length && double.IsFinite(a[k]) ? a[k] : 0;
        return At(PrvKwon, i) + At(TimeEquipKwon, i) + At(FlowEquipKwon, i) + At(InstallKwon, i);
    }
}

/// <summary>
/// 결과요약 한 줄(설명서 86쪽) — 연간 유입량(㎥) · 편익(㎥/년: 관망내 절감손실 · 절감된 소비량 · 계) ·
/// 편익(천원/년: 절감된 구입량 · 줄어든 수익(음수) · 계) · 고정비용(천원) · 회수기간(개월 · 그대로 / 화면처럼 소수 첫째 자리 올림).
/// </summary>
public sealed record KpBenefit(double AnnualInflowM3, double SavedLossM3y, double SavedConsumptionM3y, double SavedTotalM3y,
    double PurchaseSavingKwon, double RevenueLossKwon, double BenefitKwon, double FixedCostKwon, double PaybackMonths, double PaybackMonthsShown);

/// <summary>
/// 감압밸브 형식 표(설명서 88쪽) — 구경(mm)마다 개도 100 % 유량계수와 개도(%)별 유량계수 비율(%). [밸브추가]처럼 새로 만들어 쓸 수 있다.
/// </summary>
public sealed class KpValveTable
{
    public string Name { get; set; } = "";
    public double[] DiametersMm { get; set; } = Array.Empty<double>();
    public double[] Coef100 { get; set; } = Array.Empty<double>();
    public double[] OpeningPct { get; set; } = Array.Empty<double>();
    public double[] RatioPct { get; set; } = Array.Empty<double>();
    /// <summary>적정 제어개도(%) — 처음 값 20 ~ 70. 근거: 설명서 87쪽 «밸브 적정 제어개도 20 ~ 70 % 범위».</summary>
    public double OpenMinPct { get; set; } = 20;
    public double OpenMaxPct { get; set; } = 70;
    /// <summary>사용유속 한도(m/s) — 처음 값 3. 근거: 유수율제고 관리 핸드북 7.4.6(6) «감압밸브 사용유속은 일반적으로 3 m/s 이내». 0 이하면 유속을 안 봄.</summary>
    public double MaxVelocityMs { get; set; } = 3;

    private static readonly double[] Dia = { 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600 };
    private static readonly double[] Open = { 10, 15, 20, 30, 40, 50, 60, 65, 70, 80, 90 };

    /// <summary>A형식(설명서 88쪽 표 그대로).</summary>
    public static KpValveTable A => new()
    {
        Name = "A형식", DiametersMm = (double[])Dia.Clone(), OpeningPct = (double[])Open.Clone(),
        Coef100 = new double[] { 58, 230, 530, 940, 1440, 2140, 2300, 3820, 3960, 4100, 8490 },
        RatioPct = new double[] { 2, 5, 8, 30, 41, 50, 59, 65, 70, 82, 91 },
    };

    /// <summary>B형식(설명서 88쪽 표 그대로).</summary>
    public static KpValveTable B => new()
    {
        Name = "B형식", DiametersMm = (double[])Dia.Clone(), OpeningPct = (double[])Open.Clone(),
        Coef100 = new double[] { 58, 230, 530, 940, 1440, 2140, 2300, 3820, 3960, 4100, 8490 },
        RatioPct = new double[] { 12, 22, 30, 46, 60, 70, 80, 84, 87, 93, 97 },
    };

    /// <summary>C형식(설명서 88쪽 표 그대로).</summary>
    public static KpValveTable C => new()
    {
        Name = "C형식", DiametersMm = (double[])Dia.Clone(), OpeningPct = (double[])Open.Clone(),
        Coef100 = new double[] { 55, 220, 582, 882, 1378, 1984, 2700, 3527, 3960, 4100, 8490 },
        RatioPct = new double[] { 12, 22, 30, 46, 60, 70, 80, 84, 87, 93, 97 },
    };

    /// <summary>개도(%) → 유량계수 비율(%) — 표 사이는 곧은 보간 · 0 % = 0 · 100 % = 100 을 양 끝에 더함(내 판단).</summary>
    public double RatioAt(double openingPct)
    {
        var (o, r) = Curve();
        return Interp(o, r, openingPct);
    }

    /// <summary>유량계수 비율(%) → 개도(%) — <see cref="RatioAt"/> 의 거꿀셈. 비율이 100 % 를 넘으면 그 비율 그대로(100 보다 큼 = 그 구경으로는 모자람).</summary>
    public double OpeningAt(double ratioPct)
    {
        if (ratioPct > 100) return ratioPct;
        var (o, r) = Curve();
        return Interp(r, o, ratioPct);
    }

    private (double[] O, double[] R) Curve()
    {
        var o = new List<double> { 0 }; var r = new List<double> { 0 };
        for (int i = 0; i < Math.Min(OpeningPct.Length, RatioPct.Length); i++) { o.Add(OpeningPct[i]); r.Add(RatioPct[i]); }
        if (o[^1] < 100) { o.Add(100); r.Add(100); }
        return (o.ToArray(), r.ToArray());
    }

    private static double Interp(double[] x, double[] y, double v)
    {
        if (v <= x[0]) return y[0];
        for (int i = 1; i < x.Length; i++)
            if (v <= x[i]) return x[i] - x[i - 1] > 0 ? y[i - 1] + (y[i] - y[i - 1]) * (v - x[i - 1]) / (x[i] - x[i - 1]) : y[i];
        return y[^1];
    }
}

/// <summary>
/// 감압밸브 최적규격검토 결과(설명서 87쪽) — 최소 · 최대 유량(㎥/h) · 1차측(유입) · 2차측(유출) 최소 · 최대 수압(m) · 최소 · 최대 차압(m) ·
/// 최소 · 최대 유량계수 · 고른 구경(mm, 없으면 null) · 그 구경에서의 최소 · 최대 개도(%) · 최소 · 최대 유속(m/s) · 알림.
/// </summary>
public sealed record KpValveSizing(double MinFlowM3h, double MaxFlowM3h, double MinInletM, double MaxInletM, double MinOutletM, double MaxOutletM,
    double MinDiffM, double MaxDiffM, double MinCoef, double MaxCoef, double? DiameterMm, double MinOpeningPct, double MaxOpeningPct,
    double MinVelocityMs, double MaxVelocityMs, string Note);

/// <summary>K-PRESSURE 계산 — 야간소비량 · 현재상태 · N1 · PRV 세 방식 · 편익 · 밸브 구경.</summary>
public static class KPressure
{
    /// <summary>
    /// 야간소비량(설명서 81쪽 ⓖ — 식은 화면 되짚음): 급수시설 누수 = 급수전 × 0.5 L/hr · 옥내 누수 = 가정 × 0.5 · 가정 야간 = 가정 × 1.7 ·
    /// 비가정 야간 = 비가정 × 8 · 예외적 = 대수용가 월사용량 합 ÷ (31 × 24) × 반영률 · 총 야간수압독립 = 다섯의 합 ·
    /// 야간누수량 = 야간최소유량 − (가정 + 비가정 + 예외적).
    /// </summary>
    public static KpNightUse NightUse(KpSite site, double mnfM3h, KpParams? p = null)
    {
        p ??= new KpParams();
        double sup = Math.Max(0, site.Taps) * p.SupplyIndependentLeakLph / 1000;
        double ind = Math.Max(0, site.DomesticCustomers) * p.IndoorIndependentLeakLph / 1000;
        double dom = Math.Max(0, site.DomesticCustomers) * p.DomesticNightLph / 1000;
        double non = Math.Max(0, site.NonDomesticCustomers) * p.NonDomesticNightLph / 1000;
        double monthly = site.LargeUsers.Where(u => double.IsFinite(u.MonthlyM3) && u.MonthlyM3 > 0).Sum(u => u.MonthlyM3);
        double ex = p.LargeUserDaysPerMonth > 0 ? monthly / (p.LargeUserDaysPerMonth * 24) * p.ExceptionalPct / 100 : 0;
        return new KpNightUse(sup, ind, dom, non, ex, sup + ind + dom + non + ex, mnfM3h, mnfM3h - (dom + non + ex));
    }

    /// <summary>두 단계 사이 N1 = ln(L1/L0) ÷ ln(P1/P0)(설명서 78쪽 식 · 핸드북 6.8 되짚음). 셀 수 없으면 NaN.</summary>
    public static double N1(double p0, double l0, double p1, double l1)
    {
        if (!(p0 > 0 && p1 > 0 && l0 > 0 && l1 > 0) || Math.Abs(p1 - p0) < 1e-12) return double.NaN;
        return Math.Log(l1 / l0) / Math.Log(p1 / p0);
    }

    /// <summary>
    /// 수압단계시험의 N1 — 단계(평균지점 수압 m · 누수량 ㎥/hr = 유입량 − 총야간사용량)의 모든 쌍(0→1, 0→2, 1→2, 0→3, …)마다 N1 을 구해 평균.
    /// 근거: 설명서 81쪽 되짚음(여섯 값 평균 0.86) · 핸드북 6.8 표 6.9(평균 0.71).
    /// </summary>
    public static (List<double> Pairs, double Mean) N1FromSteps(IReadOnlyList<(double AzpPressureM, double LeakM3h)> stages)
    {
        var pairs = new List<double>();
        for (int j = 1; j < stages.Count; j++)
            for (int i = 0; i < j; i++)
            {
                double v = N1(stages[i].AzpPressureM, stages[i].LeakM3h, stages[j].AzpPressureM, stages[j].LeakM3h);
                if (double.IsFinite(v)) pairs.Add(v);
            }
        return (pairs, pairs.Count > 0 ? pairs.Average() : double.NaN);
    }

    /// <summary>
    /// 밸브 유량계수 = Q ÷ √(f × 차압) — 차압 = 유입 수압 − PRV 유출 수압(m). 차압이 0 이하(감압 없음)면 NaN.
    /// 식은 확인 필요(<see cref="KpParams.FlowCoefFactor"/> 참고).
    /// </summary>
    public static double FlowCoef(double flowM3h, double inletM, double outletM, double factor = 0.734)
    {
        double dp = inletM - outletM;
        if (!(dp > 1e-9) || !(factor > 0) || !double.IsFinite(flowM3h)) return double.NaN;
        return flowM3h / Math.Sqrt(factor * dp);
    }

    /// <summary>
    /// 현재상태 — 야간최소유량(유입유량이 가장 작은 시간)에서 수압종속 누수를 정하고, 시간마다 평균지점 수압으로 FAVAD 비례:
    /// 수압종속(t) = (야간최소유량 − 총 야간수압독립 소비량) × (평균지점 수압(t) ÷ 야간최소유량 시간의 평균지점 수압)^N1 ·
    /// 수압독립(t) = 유입유량(t) − 수압종속(t).
    /// 근거: 시간별로 가르는 식은 설명서에 없음(붙임 B 2번) — 핸드북 5.9.3(5) NDF 의 변수 설명(«Pmin = 야간최소유량 시간의 AZP 수압 · Pi = 시간별 AZP 수압»)에
    /// 맞춘 내 판단. 확인 필요 — 설명서 82쪽 화면의 갈래 값은 유입지점 수압에 비례하는 것으로 보여(46.20 = 0.7116 × 64.92) 이 식과 다르다.
    /// 화면처럼 가르려면 <see cref="CurrentFromSplit"/> 에 수압종속 값을 직접 넣을 것.
    /// </summary>
    public static KpState Current(IReadOnlyList<KpHourInput> hours, KpSite site, KpParams? p = null)
    {
        p ??= new KpParams();
        if (hours.Count == 0)
        {
            var empty = new KpState { Mode = KpMode.Current };
            empty.Warnings.Add("시간 자료가 없음");
            return empty;
        }
        int mnf = 0;
        for (int i = 1; i < hours.Count; i++) if (hours[i].InflowM3h < hours[mnf].InflowM3h) mnf = i;
        var night = NightUse(site, hours[mnf].InflowM3h, p);
        double ldep = hours[mnf].InflowM3h - night.IndependentM3h;
        var warn = new List<string>();
        if (ldep < 0) { warn.Add("야간 수압독립 소비량이 야간최소유량보다 큼 — 수압종속 누수를 0 으로 봄(단위 사용량을 고칠 것)"); ldep = 0; }
        double p0 = hours[mnf].AzpPressureM;
        var dep = new double[hours.Count];
        for (int t = 0; t < hours.Count; t++)
            dep[t] = t == mnf ? ldep : p0 > 0 && hours[t].AzpPressureM > 0 ? ldep * Math.Pow(hours[t].AzpPressureM / p0, site.N1) : 0;
        var s = CurrentFromSplit(hours, dep, site, mnf, p);
        s.Warnings.InsertRange(0, warn);
        return s;
    }

    /// <summary>
    /// 현재상태(수압종속 값을 넣어서) — 손실수두 = 유입 수압 + (유입 표고 − 그 지점 표고) − 그 지점 수압(설명서 82쪽 되짚음 64.92 + 1.8 − 60.62 = 6.10) ·
    /// K = 손실수두 ÷ 유량²(6.10 ÷ 77.40² = 0.001018) · 수압독립 = 유입유량 − 수압종속(음수면 0 으로 · 알림).
    /// 임계지점 손실수두도 같은 식(설명서 화면의 임계지점 값은 이 식과 1.5 m 다름 — 식 확인 못 함 · 확인 필요).
    /// </summary>
    public static KpState CurrentFromSplit(IReadOnlyList<KpHourInput> hours, IReadOnlyList<double> dependentM3h, KpSite site, int mnfHour, KpParams? p = null)
    {
        p ??= new KpParams();
        if (dependentM3h.Count != hours.Count) throw new ArgumentException("수압종속 값의 개수가 시간 줄 수와 다름", nameof(dependentM3h));
        var s = new KpState { Mode = KpMode.Current, MnfHour = Math.Clamp(mnfHour, 0, Math.Max(0, hours.Count - 1)) };
        if (hours.Count == 0) { s.Warnings.Add("시간 자료가 없음"); return s; }
        double dzA = site.InletElevM - site.AzpElevM, dzC = site.InletElevM - site.CpElevM;
        int negHl = 0, negInd = 0;
        for (int t = 0; t < hours.Count; t++)
        {
            var h = hours[t];
            double q = h.InflowM3h;
            double hlA = h.InletPressureM + dzA - h.AzpPressureM, hlC = h.InletPressureM + dzC - h.CpPressureM;
            if (hlA < 0 || hlC < 0) negHl++;
            double kA = q > 0 ? Math.Max(0, hlA) / (q * q) : 0, kC = q > 0 ? Math.Max(0, hlC) / (q * q) : 0;
            double dep = Math.Max(0, dependentM3h[t]), ind = q - dep;
            if (ind < 0) { negInd++; dep = Math.Max(0, q); ind = 0; }
            s.Hours.Add(new KpHour(t, h.InletPressureM, h.InletPressureM, h.AzpPressureM, h.CpPressureM, hlA, hlC, q, dep, ind, kA, kC,
                double.NaN, h.CpPressureM < site.MinCpPressureM - 1e-9));
        }
        s.Night = NightUse(site, hours[s.MnfHour].InflowM3h, p);
        if (hours.Count != 24) s.Warnings.Add($"시간 줄이 {hours.Count}개(24개가 아님) — 하루 값은 × 24/{hours.Count} 로 셈");
        if (negHl > 0) s.Warnings.Add($"손실수두가 음수인 시간 {negHl}개 — K 를 0 으로 봄(표고 · 수압 측정을 볼 것)");
        if (negInd > 0) s.Warnings.Add($"수압종속이 유입유량보다 큰 시간 {negInd}개 — 수압독립을 0 으로 봄");
        return s;
    }

    /// <summary>고정유출식 — 하루 내내 같은 PRV 유출 수압(m)(설명서 83쪽).</summary>
    public static KpState FixedOutlet(KpState current, KpSite site, double outletM, KpParams? p = null) =>
        Simulate(current, site, KpMode.FixedOutlet, _ => outletM, p ?? new KpParams());

    /// <summary>시간제어식 — 시간마다 PRV 유출 수압(m)(설명서 84쪽). 값의 개수 = 시간 줄 수.</summary>
    public static KpState TimeControl(KpState current, KpSite site, IReadOnlyList<double> outletM, KpParams? p = null)
    {
        if (outletM.Count != current.Hours.Count) throw new ArgumentException("PRV 유출 수압 개수가 시간 줄 수와 다름", nameof(outletM));
        return Simulate(current, site, KpMode.TimeControl, t => outletM[t], p ?? new KpParams());
    }

    /// <summary>
    /// 유량비례제어식 — 임계지점 수압이 시간마다 목표값(m)이 되게 PRV 유출 수압을 거꾸로 구함(설명서 85쪽 «넣은 목표수압과 시간대별 임계지점 계산 수압이 같게»).
    /// 유입 수압 그대로(감압 없음)로도 목표에 못 미치는 시간은 유출 = 유입 · 알림.
    /// </summary>
    public static KpState FlowProportional(KpState current, KpSite site, double targetCpM, KpParams? p = null)
    {
        p ??= new KpParams();
        double dzA = site.InletElevM - site.AzpElevM, dzC = site.InletElevM - site.CpElevM;
        int unreachable = 0;
        var s = Simulate(current, site, KpMode.FlowProportional, t =>
        {
            var h = current.Hours[t];
            double top = h.InletPressureM;
            if (Solve(h, top, dzA, dzC, site.N1).Pcp < targetCpM - 1e-9) { unreachable++; return top; }
            double lo = Math.Max(0, targetCpM - dzC), hi = top;
            if (Solve(h, lo, dzA, dzC, site.N1).Pcp >= targetCpM) return lo;
            for (int i = 0; i < 100; i++)
            {
                double m = (lo + hi) / 2;
                if (Solve(h, m, dzA, dzC, site.N1).Pcp < targetCpM) lo = m; else hi = m;
            }
            return (lo + hi) / 2;
        }, p);
        if (unreachable > 0) s.Warnings.Add($"감압 없이도 임계지점이 목표({targetCpM:0.0#} m)에 못 미치는 시간 {unreachable}개 — 그 시간은 감압 안 함");
        return s;
    }

    /// <summary>
    /// 고정유출식에서 임계지점 최소수압이 목표값(m) 이상이 되는 가장 낮은 PRV 유출 수압(m) — 설명서 83쪽 ⓒ «되풀이해 고침»을 대신 셈.
    /// 감압 없이도 목표에 못 미치면 null.
    /// </summary>
    public static double? MinFixedOutlet(KpState current, KpSite site, double targetCpM, KpParams? p = null)
    {
        p ??= new KpParams();
        if (current.Hours.Count == 0) return null;
        double MinCp(double outlet) => FixedOutlet(current, site, outlet, p).Hours.Min(h => h.CpPressureM);
        double hi = current.Hours.Max(h => h.InletPressureM);
        if (MinCp(hi) < targetCpM - 1e-9) return null;
        double lo = 0;
        if (MinCp(lo) >= targetCpM) return lo;
        for (int i = 0; i < 100; i++)
        {
            double m = (lo + hi) / 2;
            if (MinCp(m) < targetCpM) lo = m; else hi = m;
        }
        return hi;
    }

    /// <summary>
    /// PRV 운영 뒤 한 시간 — 아래 넷이 서로 물려 있어 이분법으로 푼다(설명서 83쪽 되짚음 · 노트 «직접 셈» 1 ~ 6):
    /// 수압종속 = 현재 수압종속 × (새 평균지점 수압 ÷ 현재 평균지점 수압)^N1 · 유량 = 수압종속 + 현재 수압독립 ·
    /// 손실수두 = 현재 K × 유량² · 평균지점 수압 = PRV 유출 수압 + (유입 표고 − 평균지점 표고) − 손실수두. 임계지점도 그 지점의 K 로 같은 식.
    /// PRV 유출 수압은 유입 수압보다 높을 수 없다(높게 넣으면 유입 수압으로 — 내 판단).
    /// </summary>
    private static (double Pazp, double Pcp, double HlA, double HlC, double Q, double Dep) Solve(KpHour h0, double outlet, double dzA, double dzC, double n1)
    {
        double ind = Math.Max(0, h0.IndependentM3h), dep0 = Math.Max(0, h0.DependentM3h), p0 = h0.AzpPressureM;
        double Dep(double pr) => p0 > 0 ? (pr > 0 ? dep0 * Math.Pow(pr / p0, n1) : 0) : dep0;
        double Q(double pr) => ind + Dep(pr);
        double hi = outlet + dzA;
        double lo = hi - h0.KAzp * Q(hi) * Q(hi);
        for (int i = 0; i < 100; i++)
        {
            double m = (lo + hi) / 2;
            double f = outlet + dzA - h0.KAzp * Q(m) * Q(m) - m;
            if (f > 0) lo = m; else hi = m;
        }
        double pz = (lo + hi) / 2, q = Q(pz);
        double hlA = h0.KAzp * q * q, hlC = h0.KCp * q * q;
        return (pz, outlet + dzC - hlC, hlA, hlC, q, q - ind);
    }

    private static KpState Simulate(KpState cur, KpSite site, KpMode mode, Func<int, double> outletOf, KpParams p)
    {
        var s = new KpState { Mode = mode, MnfHour = cur.MnfHour };
        double dzA = site.InletElevM - site.AzpElevM, dzC = site.InletElevM - site.CpElevM;
        int raised = 0;
        for (int t = 0; t < cur.Hours.Count; t++)
        {
            var h = cur.Hours[t];
            double outlet = outletOf(t);
            if (!double.IsFinite(outlet)) outlet = h.InletPressureM;
            if (outlet > h.InletPressureM + 1e-9) { raised++; outlet = h.InletPressureM; }
            var r = Solve(h, outlet, dzA, dzC, site.N1);
            double coef = FlowCoef(r.Q, h.InletPressureM, outlet, p.FlowCoefFactor);
            s.Hours.Add(new KpHour(h.Hour, h.InletPressureM, outlet, r.Pazp, r.Pcp, r.HlA, r.HlC, r.Q, r.Dep, r.Q - r.Dep, h.KAzp, h.KCp,
                coef, r.Pcp < site.MinCpPressureM - 1e-9));
        }
        if (raised > 0) s.Warnings.Add($"PRV 유출 수압이 유입 수압보다 높은 시간 {raised}개 — 유입 수압으로 봄(감압 없음)");
        int below = s.Hours.Count(h => h.CpBelowMin);
        if (below > 0) s.Warnings.Add($"임계지점 수압이 최소허용({site.MinCpPressureM:0.0#} m) 미만인 시간 {below}개");
        return s;
    }

    /// <summary>
    /// 결과요약(설명서 86쪽 — 식은 화면 되짚음): 연간 유입량 = 하루 유입 × 365 · 관망내 절감손실 = (현재 − 운영 뒤 수압종속) × 365 ·
    /// 절감된 소비량 = 365 × [(현재 하루 수압독립 − 비가정 하루 소비량) × 가정 비율 + 비가정 하루 소비량 × 비가정 비율] × (1 − (운영 뒤 평균수압 ÷ 현재 평균수압)^0.5)
    /// (설명서에 식 없음 — 화면 세 줄 12,613 · 10,890 · 14,123 을 모두 재현하는 꼴 · 확인 필요) ·
    /// 절감된 구입량(천원) = 절감손실 × 변동비 × 승수 ÷ 1000 · 줄어든 수익(천원) = −절감된 소비량 × 평균요금 ÷ 1000 ·
    /// 회수기간(개월) = 고정비용 ÷ 편익 계 × 12(화면은 소수 첫째 자리 올림으로 보임 — 확인 필요).
    /// </summary>
    public static KpBenefit Benefit(KpSummary current, KpSummary scenario, KpMode mode, double nonDomesticDailyM3, KpCost? cost = null)
    {
        cost ??= new KpCost();
        double savedLoss = (current.DependentM3d - scenario.DependentM3d) * 365;
        double nonDom = Math.Max(0, nonDomesticDailyM3);
        double depCons = Math.Max(0, current.IndependentM3d - nonDom) * cost.DomesticDependentPct / 100 + nonDom * cost.NonDomesticDependentPct / 100;
        double ratio = current.MeanAzpPressureM > 0 && scenario.MeanAzpPressureM > 0 ? Math.Pow(scenario.MeanAzpPressureM / current.MeanAzpPressureM, cost.ConsumptionN1) : 1;
        double savedCons = depCons * (1 - ratio) * 365;
        double purchase = savedLoss * cost.VariableCostWonPerM3 * cost.MultiplierPct / 100 / 1000;
        double revenue = -savedCons * cost.AvgTariffWonPerM3 / 1000;
        double benefit = purchase + revenue;
        double fixedCost = cost.FixedCostKwon(mode);
        double payback = benefit > 0 ? fixedCost / benefit * 12 : double.NaN;
        double shown = double.IsFinite(payback) ? Math.Ceiling(payback * 10 - 1e-9) / 10 : double.NaN;
        return new KpBenefit(scenario.InflowM3d * 365, savedLoss, savedCons, savedLoss + savedCons, purchase, revenue, benefit, fixedCost, payback, shown);
    }

    /// <summary>
    /// 감압밸브 최적규격검토(설명서 87 ~ 88쪽) — 감압하는 시간(차압 &gt; 0 · 유량 &gt; 0)의 유량계수 최소 · 최대가
    /// 그 구경의 적정 제어개도(20 ~ 70 %) 유량계수 사이(양 끝 포함)에 드는 가장 작은 구경을 고름.
    /// 개도 = 표의 비율을 곧게 보간해 거꾸로 셈(내 판단). 유속 = 유량 ÷ 그 구경의 단면적.
    /// ★[JACK 1210 남은 일 ③] 개도에 맞는 구경 가운데 최대 유속이 사용유속 한도(3 m/s) 안인 가장 작은 것을 고른다.
    ///   개도에는 맞는데 유속이 넘는 구경뿐이면 그 가운데 가장 큰 것(유속이 가장 낮음)을 고르고 알림에 «유속 초과»를 적는다(구경은 주되 그대로 쓰면 안 됨을 밝힘).
    /// </summary>
    public static KpValveSizing SizeValve(KpState scenario, KpValveTable table)
    {
        var hs = scenario.Hours.Where(h => h.FlowM3h > 0 && double.IsFinite(h.FlowCoef) && h.InletPressureM - h.OutletPressureM > 1e-9).ToList();
        if (hs.Count == 0)
            return new KpValveSizing(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
                null, double.NaN, double.NaN, double.NaN, double.NaN, "감압하는 시간이 없음 — 구경을 못 고름");
        double qMin = hs.Min(h => h.FlowM3h), qMax = hs.Max(h => h.FlowM3h);
        double dMin = hs.Min(h => h.InletPressureM - h.OutletPressureM), dMax = hs.Max(h => h.InletPressureM - h.OutletPressureM);
        double cMin = hs.Min(h => h.FlowCoef), cMax = hs.Max(h => h.FlowCoef);
        double rLo = table.RatioAt(table.OpenMinPct), rHi = table.RatioAt(table.OpenMaxPct);
        double? dia = null; double oMin = double.NaN, oMax = double.NaN, vMin = double.NaN, vMax = double.NaN;
        string note = $"적정 개도({table.OpenMinPct:0}~{table.OpenMaxPct:0} %)에 맞는 구경 없음";
        int n = Math.Min(table.DiametersMm.Length, table.Coef100.Length);
        foreach (int i in Enumerable.Range(0, n).OrderBy(i => table.DiametersMm[i]))
        {
            double c100 = table.Coef100[i];
            if (!(c100 > 0)) continue;
            if (cMin >= c100 * rLo / 100 - 1e-9 && cMax <= c100 * rHi / 100 + 1e-9)
            {
                dia = table.DiametersMm[i];
                oMin = table.OpeningAt(100 * cMin / c100); oMax = table.OpeningAt(100 * cMax / c100);
                double area = Math.PI * dia.Value * dia.Value / 4 / 1e6;
                vMin = qMin / 3600 / area; vMax = qMax / 3600 / area;
                bool fast = table.MaxVelocityMs > 0 && vMax > table.MaxVelocityMs + 1e-9;
                note = fast ? $"유속 {vMax:0.0} m/s — 사용유속 {table.MaxVelocityMs:0.#} m/s 초과(개도에 맞는 구경 가운데 유속 기준에 드는 것 없음)" : "";
                if (!fast) break;      // 유속이 넘으면 더 큰 구경을 본다(개도에 맞는 것이 더 없으면 이 가운데 가장 큰 것으로 남음)
            }
        }
        return new KpValveSizing(qMin, qMax, hs.Min(h => h.InletPressureM), hs.Max(h => h.InletPressureM), hs.Min(h => h.OutletPressureM), hs.Max(h => h.OutletPressureM),
            dMin, dMax, cMin, cMax, dia, oMin, oMax, vMin, vMax, note);
    }
}
