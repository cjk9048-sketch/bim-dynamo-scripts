namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>전력 시간대 — 경부하 · 중간부하 · 최대부하.</summary>
public enum LoadBand { Light = 0, Mid = 1, Peak = 2 }

/// <summary>요금 계절 — 여름 · 봄가을 · 겨울.</summary>
public enum PowerSeason { Summer = 0, SpringFall = 1, Winter = 2 }

/// <summary>
/// 전기요금표 — 기본요금(계약전력 kW × 원/kW/월) + 전력량요금(계절 × 시간대별 원/kWh + 기후환경요금 + 연료비조정단가) → 전기요금계,
/// 청구액 = 전기요금계 × (1 + 부가가치세율 + 전력산업기반기금률). 원 미만 · 10원 미만 끊음은 하지 않는다.
/// 단가 처음 값은 0(빈 칸)이고 0 이면 알린다 — 단가표(PriceTable.ToTariff · 내장 처음 값 표)나 사용자가 넣는다.
/// </summary>
public sealed class PowerTariff
{
    /// <summary>계약종별(단가표의 관종 칸 — 예 «산업용(을) 고압A 선택Ⅱ») · 손으로 만든 요금표면 빈 글.</summary>
    public string Grade { get; set; } = "";
    /// <summary>기본요금 단가(원/kW/월) — 처음 값 0: 사용자 확인 필요(계약 종별 단가를 넣을 것).</summary>
    public double BasicWonPerKwMonth { get; set; }
    /// <summary>전력량요금 단가(원/kWh) [계절][시간대] — 처음 값 0: 사용자 확인 필요.</summary>
    public double[][] EnergyWonPerKwh { get; set; } = { new double[3], new double[3], new double[3] };
    /// <summary>기후환경요금 · 연료비조정단가(원/kWh) — 모든 시간대 단가에 더한다. 처음 값 0.</summary>
    public double ClimateWonPerKwh { get; set; }
    public double FuelAdjWonPerKwh { get; set; }
    /// <summary>부가가치세율 · 전력산업기반기금률(%) — 전기요금계에 곱한다. 처음 값 0.</summary>
    public double VatPct { get; set; }
    public double FundPct { get; set; }
    /// <summary>청구액 ÷ 전기요금계 = 1 + (부가가치세율 + 기금률) ÷ 100.</summary>
    public double TaxFactor => 1 + (VatPct + FundPct) / 100;
    /// <summary>
    /// 달(1~12월 → 칸 0~11)의 계절 — 처음 값(처음 값 단가표 «시간대 · 계절/…» 줄과 같음 · 사용자 확인 필요):
    /// 여름 6~8월 · 봄가을 3~5 · 9~10월 · 겨울 11~2월.
    /// </summary>
    public PowerSeason[] MonthSeason { get; set; } =
    {
        PowerSeason.Winter, PowerSeason.Winter, PowerSeason.SpringFall, PowerSeason.SpringFall, PowerSeason.SpringFall, PowerSeason.Summer,
        PowerSeason.Summer, PowerSeason.Summer, PowerSeason.SpringFall, PowerSeason.SpringFall, PowerSeason.Winter, PowerSeason.Winter,
    };
    /// <summary>
    /// 계절별 시각(0~23시, 그 시부터 1시간)의 시간대 [계절][시] — 처음 값(처음 값 단가표의 2026-04 개편 시간대 줄(육지)과 같음 · 사용자 확인 필요):
    /// 여름 · 봄가을 = 경부하 22~08시 · 중간부하 08~15 · 21~22시 · 최대부하 15~21시,
    /// 겨울 = 경부하 22~08시 · 중간부하 08~09 · 12~16 · 19~22시 · 최대부하 09~12 · 16~19시.
    /// </summary>
    public LoadBand[][] HourBand { get; set; } = { Bands(SummerPeak, SummerMid), Bands(SummerPeak, SummerMid), Bands(WinterPeak, WinterMid) };
    /// <summary>값을 가져온 단가표 줄(출처 · 기준연월 · 사용자 고침 여부를 보고서에 낼 때) — 손으로 만든 요금표면 비어 있다.</summary>
    public List<PriceRow> Sources { get; } = new();

    private static readonly int[] SummerPeak = { 15, 16, 17, 18, 19, 20 }, SummerMid = { 8, 9, 10, 11, 12, 13, 14, 21 };
    private static readonly int[] WinterPeak = { 9, 10, 11, 16, 17, 18 }, WinterMid = { 8, 12, 13, 14, 15, 19, 20, 21 };

    private static LoadBand[] Bands(int[] peak, int[] mid)
    {
        var a = new LoadBand[24];
        foreach (int h in mid) a[h] = LoadBand.Mid;
        foreach (int h in peak) a[h] = LoadBand.Peak;
        return a;
    }

    /// <summary>그 달(1~12)의 계절 — 표가 모자라면 봄가을.</summary>
    public PowerSeason SeasonOf(int month) => MonthSeason is { Length: 12 } && month >= 1 && month <= 12 ? MonthSeason[month - 1] : PowerSeason.SpringFall;
    /// <summary>그 계절 · 시(0~23)의 시간대 — 표가 모자라면 중간부하.</summary>
    public LoadBand BandOf(PowerSeason s, int hour) => HourBand is { Length: 3 } && HourBand[(int)s] is { Length: 24 } hb && hour >= 0 && hour < 24 ? hb[hour] : LoadBand.Mid;
    /// <summary>그 계절 · 시간대의 단가(원/kWh) = 전력량요금 + 기후환경요금 + 연료비조정단가 — 표가 모자라면 전력량요금 0.</summary>
    public double Price(PowerSeason s, LoadBand b) => (EnergyWonPerKwh is { Length: 3 } && EnergyWonPerKwh[(int)s] is { Length: 3 } row ? row[(int)b] : 0) + ClimateWonPerKwh + FuelAdjWonPerKwh;
}

/// <summary>펌프 하루치 — 시각(0~23시)별 전력(kW) · 하루 양수량(㎥/일).</summary>
public sealed class PumpDay
{
    public string Id { get; init; } = "";
    public double[] Kw { get; init; } = new double[24];
    public double VolumeM3 { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 동력비 결과 — 일 · 월 · 연 kWh · 비용(원) · 원/㎥.
/// 비용: 전기요금계(세전 = 기본요금 + 전력량요금 — 기후환경 · 연료비조정 포함) · 부가가치세 · 전력산업기반기금 · 청구액(= 셋의 합).
/// </summary>
public sealed class EnergyResult
{
    /// <summary>시각별 전력 합(kW, 모든 펌프).</summary>
    public double[] HourKw { get; } = new double[24];
    public double DailyKwh { get; set; }
    public double PeakKw { get; set; }
    public double AvgKw => DailyKwh / 24;
    /// <summary>펌프별 하루 kWh.</summary>
    public Dictionary<string, double> PumpDailyKwh { get; } = new();
    /// <summary>하루 양수량(㎥/일, 모든 펌프).</summary>
    public double VolumeM3PerDay { get; set; }
    /// <summary>기본요금에 쓴 계약전력(kW).</summary>
    public double ContractKw { get; set; }
    /// <summary>달(칸 0~11 = 1~12월)마다 kWh · 전력량요금 · 기본요금 · 합(원).</summary>
    public double[] MonthKwh { get; } = new double[12];
    public double[] MonthEnergyWon { get; } = new double[12];
    public double MonthBasicWon { get; set; }
    public double[] MonthWon { get; } = new double[12];
    public double AnnualKwh => MonthKwh.Sum();
    public double AnnualEnergyWon => MonthEnergyWon.Sum();
    public double AnnualBasicWon => MonthBasicWon * 12;
    /// <summary>연 전기요금계(세전, 원) = 전력량요금 + 기본요금.</summary>
    public double AnnualWon => AnnualEnergyWon + AnnualBasicWon;
    /// <summary>쓴 부가가치세율 · 전력산업기반기금률(%) — 요금표의 값.</summary>
    public double VatPct { get; set; }
    public double FundPct { get; set; }
    /// <summary>연 부가가치세 · 전력산업기반기금 · 청구액(원).</summary>
    public double AnnualVatWon => AnnualWon * VatPct / 100;
    public double AnnualFundWon => AnnualWon * FundPct / 100;
    public double AnnualBilledWon => AnnualWon + AnnualVatWon + AnnualFundWon;
    /// <summary>하루 평균 비용(원/일) = 연 청구액 ÷ 365.</summary>
    public double DailyWon => AnnualBilledWon / 365;
    /// <summary>양수량 1 ㎥ 당 비용(원/㎥, 청구액 기준) · 전력(kWh/㎥) — 양수량이 0 이면 0.</summary>
    public double WonPerM3 => VolumeM3PerDay > 0 ? AnnualBilledWon / (VolumeM3PerDay * 365) : 0;
    public double KwhPerM3 => VolumeM3PerDay > 0 ? DailyKwh / VolumeM3PerDay : 0;
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «동력비 · 운영비» · 5절 «동력»] 펌프 전력 → 전기요금(순수 계산, 0.73). 두 자료(가이드북 · Dr.Pipe)에 없어 일반식으로 만든다.
///   · 펌프 전력: EPANET 결과의 펌프 에너지(.out) 또는 직접 계산 P(kW) = 9.8 × Q(㎥/s) × H(m) ÷ η
///   · 요금: 기본요금(계약전력 × 단가 × 12) + 전력량요금(시간대별 kWh × 계절 단가)
///   · 대표 하루(0~23시)가 해마다 모든 날 되풀이된다고 보고 달의 날 수(평년 365일)를 곱한다.
/// </summary>
public static class EnergyCost
{
    /// <summary>물의 단위 무게(kN/㎥) — P = 9.8 × Q × H ÷ η.</summary>
    public const double Gamma = 9.8;
    private static readonly int[] MonthDays = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };

    /// <summary>
    /// 직접 계산 — 시각별 유량(L/s) · 양정(m) 24값과 효율 η(0~1)로 P = 9.8 × Q/1000 × H ÷ η(kW), 양수량 = Σ Q × 3.6(㎥).
    /// η 는 종합효율(펌프 효율 × 전동기 효율)이다 — 펌프 효율만 넣으면 전동기 손실만큼 전력이 작게 나온다(EPANET 의 펌프 효율과 같은 뜻).
    /// η 가 1 보다 크면 %로 보고 100 으로 나눈다(알림). 음수 유량 · 양정은 0 으로 · 숫자가 아닌 값도 0 으로(알림).
    /// </summary>
    public static PumpDay FromFlowHead(string id, IReadOnlyList<double> flowLps24, IReadOnlyList<double> headM24, double efficiency)
    {
        var d = new PumpDay { Id = id };
        if (flowLps24 == null || headM24 == null || flowLps24.Count != 24 || headM24.Count != 24) { d.Warnings.Add($"{id}: 유량 · 양정은 24값이어야 함 — 전력 0"); return d; }
        double eta = efficiency;
        if (eta > 1) { d.Warnings.Add($"{id}: 효율 {eta} 를 %로 보고 {eta / 100:0.###} 로"); eta /= 100; }
        if (!(eta > 0) || !double.IsFinite(eta)) { d.Warnings.Add($"{id}: 효율이 0 이하이거나 숫자가 아님 — 전력 0"); return d; }
        int neg = 0, nan = 0;
        for (int h = 0; h < 24; h++)
        {
            double q = flowLps24[h], hm = headM24[h];
            if (!double.IsFinite(q) || !double.IsFinite(hm)) { nan++; q = double.IsFinite(q) ? q : 0; hm = double.IsFinite(hm) ? hm : 0; }
            if (q < 0 || hm < 0) { neg++; q = Math.Max(0, q); hm = Math.Max(0, hm); }
            d.Kw[h] = Gamma * q / 1000 * hm / eta;
            d.VolumeM3 += q * 3.6;
        }
        if (neg > 0) d.Warnings.Add($"{id}: 음수 유량 · 양정 {neg}시 — 0 으로");
        if (nan > 0) d.Warnings.Add($"{id}: 숫자가 아닌 유량 · 양정 {nan}시 — 0 으로");
        return d;
    }

    /// <summary>
    /// EPANET 결과(.out)의 펌프 에너지로 — 하루 kWh = 평균 kW(가동 중) × 가동률 × 24(엔진이 에너지 요약에 적은 값 그대로).
    /// 시각별 나눔은 보고 시각마다의 유량 × 양정 꼴(0~23시 칸 평균 · 빈 칸은 앞 칸 값 유지)로 나눈다 — 꼴이 없으면 고르게.
    /// 양수량은 보고 시각의 유량으로 센다(흐름 단위 미터계만).
    /// startClockSec = 모의 시작 시각(초, INP [TIMES] Start ClockTime — .out 에는 없다). 시각 칸 = (보고 시각 + 시작 시각) ÷ 3600 의 24 나머지.
    /// </summary>
    public static PumpDay FromOut(EpaOutFile o, string pumpId, int startClockSec = 0)
    {
        var d = new PumpDay { Id = pumpId };
        int li = o.LinkIndex(pumpId);
        if (li < 0) { d.Warnings.Add($"{pumpId}: 결과 파일에 없는 펌프 — 전력 0"); return d; }
        var e = o.Energy.FirstOrDefault(x => x.Link == li + 1);
        if (e == null) { d.Warnings.Add($"{pumpId}: 펌프 에너지 기록 없음 — 전력 0"); return d; }
        double dayKwh = e.AvgKw * e.Utilization / 100 * 24;
        double qf = OutUnits.LpsPerFlowUnit(o.FlowUnits, d.Warnings);
        var shape = new double[24]; var vol = new double[24]; var n = new int[24];
        for (int t = 0; t < o.Periods; t++)
        {
            int h = (int)(((long)o.TimeOf(t) + startClockSec) / 3600 % 24);
            if (h < 0) h += 24;
            double q = Math.Max(0, o.Link(t, EpaOutFile.LFlow, li) * qf);
            double head = Math.Max(0, -o.Link(t, EpaOutFile.LHeadloss, li));      // 펌프의 손실 = −(양정)
            shape[h] += q * head; vol[h] += q * 3.6; n[h]++;
        }
        int last = -1;
        for (int h = 0; h < 24; h++) if (n[h] > 0) { shape[h] /= n[h]; vol[h] /= n[h]; last = h; }
        for (int h = 0; h < 24; h++)       // 빈 칸 = 앞 칸 값 유지(0시가 비면 전날 마지막 칸)
        {
            if (n[h] > 0) last = h;
            else if (last >= 0) { shape[h] = shape[last]; vol[h] = vol[last]; }
        }
        double s = shape.Sum();
        for (int h = 0; h < 24; h++) d.Kw[h] = s > 0 ? dayKwh * shape[h] / s : dayKwh / 24;
        if (!(s > 0) && dayKwh > 0) d.Warnings.Add($"{pumpId}: 시각별 유량 · 양정이 없음 — 하루 kWh 를 24시간에 고르게");
        d.VolumeM3 = vol.Sum();
        return d;
    }

    /// <summary>
    /// 동력비 — 펌프들의 대표 하루를 더해 일 · 월 · 연 kWh · 전력량요금 · 기본요금 · 세금 · 청구액 · 원/㎥.
    /// 계약전력(kW)이 0 이하면 시각별 전력 합의 가장 큰 값을 쓴다(알림).
    /// </summary>
    public static EnergyResult Calc(IEnumerable<PumpDay> pumps, PowerTariff tariff, double contractKw = 0)
    {
        var r = new EnergyResult();
        var list = (pumps ?? Enumerable.Empty<PumpDay>()).ToList();
        if (list.Count == 0) r.Warnings.Add("펌프 없음 — 동력비 0");
        foreach (var p in list)
        {
            r.Warnings.AddRange(p.Warnings);
            if (p.Kw is not { Length: 24 }) { r.Warnings.Add($"{p.Id}: 전력은 24값이어야 함 — 뺌"); continue; }
            double day = 0;
            for (int h = 0; h < 24; h++)
            {
                double kw = double.IsFinite(p.Kw[h]) ? Math.Max(0, p.Kw[h]) : 0;
                r.HourKw[h] += kw; day += kw;
            }
            r.PumpDailyKwh[p.Id] = (r.PumpDailyKwh.TryGetValue(p.Id, out double o) ? o : 0) + day;
            r.VolumeM3PerDay += double.IsFinite(p.VolumeM3) ? Math.Max(0, p.VolumeM3) : 0;
        }
        r.DailyKwh = r.HourKw.Sum();
        r.PeakKw = r.HourKw.Max();
        r.ContractKw = double.IsFinite(contractKw) ? contractKw : 0;
        r.VatPct = tariff.VatPct; r.FundPct = tariff.FundPct;
        if (!(r.ContractKw > 0)) { r.ContractKw = r.PeakKw; if (r.PeakKw > 0) r.Warnings.Add($"계약전력이 없음 — 최대 전력 {r.PeakKw:0.##} kW 로 기본요금을 셈"); }
        r.MonthBasicWon = r.ContractKw * tariff.BasicWonPerKwMonth;
        bool zeroPrice = false;
        for (int m = 1; m <= 12; m++)
        {
            var s = tariff.SeasonOf(m);
            double won = 0;
            for (int h = 0; h < 24; h++)
            {
                double price = tariff.Price(s, tariff.BandOf(s, h));
                if (r.HourKw[h] > 0 && !(price > 0)) zeroPrice = true;
                won += r.HourKw[h] * price;
            }
            r.MonthKwh[m - 1] = r.DailyKwh * MonthDays[m - 1];
            r.MonthEnergyWon[m - 1] = won * MonthDays[m - 1];
            r.MonthWon[m - 1] = r.MonthEnergyWon[m - 1] + r.MonthBasicWon;
        }
        if (!(tariff.BasicWonPerKwMonth > 0)) r.Warnings.Add("기본요금 단가 0 — 사용자 확인 필요");
        if (zeroPrice) r.Warnings.Add("전력량요금 단가가 0 인 계절 · 시간대가 있음 — 사용자 확인 필요");
        if (list.Count > 0 && !(r.VolumeM3PerDay > 0)) r.Warnings.Add("양수량 0 — 원/㎥ 를 못 셈");
        return r;
    }
}
