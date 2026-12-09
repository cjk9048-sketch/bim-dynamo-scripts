namespace DH.Pipe.Core.Hydro;

// ★ 관망 진단 ① 수리진단 — 수압진단 · 유속진단 · 수량진단 · 조도계수 보정(오차 지표 · 탐색기).
//   «설명서» = 수공 Dr.Pipe 2.0 사용자 설명서 · «핸드북» = 수공 유수율 제고 관리 핸드북.
//   기준값은 모두 옵션의 처음 값 — 줄마다 근거(쪽 · 절)나 «근거 없음 — 내 판단»을 적었다.

/// <summary>수압 등급 — 적합 · 저수압 · 고수압.</summary>
public enum HydPressureGrade { Ok, Low, High }

/// <summary>유속 등급 — 적정 · 저유속 · 과유속.</summary>
public enum HydVelocityGrade { Ok, Low, High }

/// <summary>진단할 절점 하나 — 이름 · 수압(m) · 구역 이름 · 급수전 수(모르면 0).</summary>
public sealed record HydDiagNode(string Name, double PressureM, string Zone = "", int Taps = 0);

/// <summary>진단할 관 하나 — 이름 · 유속(m/s) · 구경(mm) · 단위 손실(m/km) · 길이(m) · 구역 이름.</summary>
public sealed record HydDiagPipe(string Name, double VelocityMs, double DiaMm, double UnitHeadlossMPerKm, double LengthM, string Zone = "");

/// <summary>관경별 적정 유속 한 줄 — 구경 범위(mm · 양 끝 포함) · 적정 유속 범위(m/s).</summary>
public sealed record HydVelocityBand(double FromMm, double ToMm, double MinMs, double MaxMs);

/// <summary>수압 · 유속 진단 기준 — 모두 바꿀 수 있다.</summary>
public sealed class HydDiagOptions
{
    /// <summary>물 1 m = 9.80665 kPa.</summary>
    public const double KpaPerM = 9.80665;

    /// <summary>최소 동수압(m) — 처음 값 150 kPa ≈ 15.30 m. 근거: 핸드북 6.5.2 표 6.11 «최소동수압 150 kPa 이상». 이 값 미만 = 저수압.</summary>
    public double MinPressureM { get; set; } = 150 / KpaPerM;

    /// <summary>최대 동수압(m) — 처음 값 4.0 kgf/㎠ = 40 m. 근거: 핸드북 6.5.2 표 6.11 «4.0 kgf/㎠ 이상이면 감압밸브 검토». 이 값 이상 = 고수압.</summary>
    public double MaxPressureM { get; set; } = 40;

    /// <summary>
    /// 관경별 적정 유속 — 처음 값 근거: 핸드북 5.7 표 5.5(75~150: 0.7~1.0 · 200~300: 0.8~1.2 · 350~600: 0.9~1.4 m/s).
    /// 표 사이 구경(150~200 · 300~350)은 가장 가까운 줄을 쓴다(근거 없음 — 내 판단). 비우면 모든 관에 대체 범위를 쓴다(Dr.Pipe 방식).
    /// </summary>
    public List<HydVelocityBand> VelocityBands { get; set; } = new() { new(75, 150, 0.7, 1.0), new(200, 300, 0.8, 1.2), new(350, 600, 0.9, 1.4) };

    /// <summary>표 밖 구경(75 미만 · 600 초과 · 구경 모름)의 적정 유속 아래 값(m/s) — 처음 값 0.1. 근거: 설명서 76쪽 «최저유속은 0.1 m/sec 로 검토하는 경우가 많음».</summary>
    public double FallbackMinMs { get; set; } = 0.1;

    /// <summary>표 밖 구경의 적정 유속 위 값(m/s) — 처음 값 3.0. 근거: 설명서 76쪽 «상수도 시설기준 0.3 ~ 3.0 m/sec» 의 위 끝.</summary>
    public double FallbackMaxMs { get; set; } = 3.0;

    /// <summary>단위 손실이 이 값(m/km) 이상이면 «손실 큼» 표시 — 처음 값 null(판정 안 함). 근거: 핸드북 10장 4 «수두손실 숫자 기준 없음».</summary>
    public double? HighHeadlossMPerKm { get; set; }
}

/// <summary>절점 한 줄의 판정.</summary>
public sealed record HydNodeResult(string Name, string Zone, double PressureM, int Taps, HydPressureGrade Grade);

/// <summary>관 한 줄의 판정 — 적용한 적정 유속 범위(m/s)와 손실 큼 표시를 함께.</summary>
public sealed record HydPipeResult(string Name, string Zone, double VelocityMs, double DiaMm, double LengthM, double UnitHeadlossMPerKm,
    double MinMs, double MaxMs, HydVelocityGrade Grade, bool HighHeadloss);

/// <summary>
/// 구역 수압 집계 — 절점 수 · 등급별 수 · 비율(%, 절점 수 기준) · 급수전 기준 비율(%, 급수전 수를 모르면 NaN) ·
/// 최저 · 최고 · 평균 수압(m) · 편차(최고 − 최저 · 설명서 75쪽 되짚음).
/// </summary>
public sealed record HydZonePressure(string Zone, int Nodes, int Low, int High, int Ok, double LowPct, double HighPct, double OkPct,
    double LowTapPct, double HighTapPct, double MinM, double MaxM, double MeanM, double SpreadM);

/// <summary>
/// 구역 유속 집계 — 관 수 · 등급별 수 · 관 연장(m) · 연장 기준 비율(%) · 최저 · 최고 · 평균 유속(m/s · 평균은 산술) · 편차(최고 − 최저) ·
/// 단위 손실의 최댓값 · 연장 가중 평균(m/km) · 손실 큼 관 수.
/// </summary>
public sealed record HydZoneVelocity(string Zone, int Pipes, int Low, int High, int Ok, double LengthM, double LowLengthPct, double HighLengthPct, double OkLengthPct,
    double MinMs, double MaxMs, double MeanMs, double SpreadMs, double MaxUnitHeadloss, double MeanUnitHeadloss, int HighHeadloss);

/// <summary>수압 · 유속 진단 결과.</summary>
public sealed class HydDiagReport
{
    public List<HydNodeResult> Nodes { get; } = new();
    public List<HydPipeResult> Pipes { get; } = new();
    /// <summary>구역별 집계(구역 이름 차례) · 전체(이름 «전체»).</summary>
    public List<HydZonePressure> PressureZones { get; } = new();
    public List<HydZoneVelocity> VelocityZones { get; } = new();
    public HydZonePressure? PressureTotal { get; set; }
    public HydZoneVelocity? VelocityTotal { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 수량진단 입력 한 구역 — 관로 연장(m) · 급수전 수 · 평균수압(m) · 유입유량(㎥/기간) · 사용량(㎥/기간) · 기간 일수.
/// 기간 일수 처음 값 30 — 근거: 설명서 74쪽 화면 값 되짚음(«급수전당 무수수량 = (유입 − 사용) ÷ 급수전 ÷ 30일»).
/// </summary>
public sealed record HydQuantityZone(string Zone, double PipeLengthM, int Taps, double AvgPressureM, double InflowM3, double UsageM3, double Days = 30);

/// <summary>
/// 수량진단 결과 한 구역 — 급수전밀도(전/km) · 유수율 · 무수율(%) · 무수수량(㎥/기간 · ㎥/일) · 급수전당 무수수량(㎥/일/전) ·
/// 관로연장당 무수수량(㎥/일/km) · 판정(«좋음» · «나쁨» · 셀 수 없으면 빈 글).
/// </summary>
public sealed record HydQuantityResult(string Zone, double AvgPressureM, double TapDensityPerKm, double RevenuePct, double NonRevenuePct,
    double NonRevenueM3, double NonRevenueM3d, double NrwPerTapM3d, double NrwPerKmM3d, string Verdict);

/// <summary>수량진단 판정 경계 — 원문에 좋음/나쁨 경계가 없어(설명서 74쪽) 모두 옵션.</summary>
public sealed class HydQuantityOptions
{
    /// <summary>유수율이 이 값(%) 이상이면 좋음 — 처음 값 85. 근거: 설명서 131쪽 면적 우선순위의 «유수율 85 %» 기준을 빌림(좋음/나쁨 경계로 쓴 것은 근거 없음 — 내 판단).</summary>
    public double GoodRevenuePct { get; set; } = 85;
    /// <summary>급수전당 무수수량(㎥/일/전)이 이 값 이상이면 나쁨 — 처음 값 null(안 봄 · 근거 없음).</summary>
    public double? BadNrwPerTapM3d { get; set; }
    /// <summary>관로연장당 무수수량(㎥/일/km)이 이 값 이상이면 나쁨 — 처음 값 null(안 봄 · 근거 없음).</summary>
    public double? BadNrwPerKmM3d { get; set; }
}

/// <summary>측정 수압 대 계산 수압 한 지점 — 차 = 측정 − 계산(설명서 57쪽 되짚음 «압력차 = 측정압력 − 모의압력»).</summary>
public sealed record HydCalibPoint(string Node, double MeasuredM, double SimulatedM, double DiffM);

/// <summary>오차 지표 — 지점별 차 · 평균 절대오차(m) · RMSE(m) · 가장 큰 절대오차(m) · 계산 값이 없는 측정 지점 수.</summary>
public sealed record HydCalibError(IReadOnlyList<HydCalibPoint> Points, double MaeM, double RmseM, double MaxAbsM, int Missing);

/// <summary>조도계수 탐색 설정.</summary>
public sealed class HydCalibOptions
{
    /// <summary>조도계수(Hazen-Williams C) 범위 — 처음 값 70 ~ 150. 근거: 설명서 54쪽 화면 «조도계수 최소값 70 · 최대값 150».</summary>
    public double MinC { get; set; } = 70;
    public double MaxC { get; set; } = 150;
    /// <summary>처음 걸음 20 · 가장 작은 걸음 0.5 — 근거 없음 — 내 판단(범위 80 의 1/4 에서 시작해 반씩 줄임).</summary>
    public double InitialStep { get; set; } = 20;
    public double MinStep { get; set; } = 0.5;
    /// <summary>해석을 부르는 횟수의 한도 — 처음 값 2000. 근거 없음 — 내 판단.</summary>
    public int MaxEvaluations { get; set; } = 2000;
    /// <summary>줄일 값 — true = RMSE(처음 값) · false = 평균 절대오차. 설명서에 적합도 식이 없음(57쪽) — 내 판단.</summary>
    public bool UseRmse { get; set; } = true;
}

/// <summary>조도계수 탐색 결과 — 묶음별 조도 · 앞뒤 오차 · 해석 횟수 · 한 바퀴마다의 목표값 · 걸음이 하한 아래로 내려가 끝났는가 · 알림.</summary>
public sealed record HydCalibResult(IReadOnlyDictionary<string, double> Roughness, HydCalibError Before, HydCalibError After,
    int Evaluations, IReadOnlyList<double> History, bool Converged, IReadOnlyList<string> Warnings);

/// <summary>수리진단 계산 — 수압 · 유속 등급과 구역 집계, 수량 지표, 조도계수 보정.</summary>
public static class HydDiag
{
    /// <summary>등급 이름(화면 글).</summary>
    public static string Text(HydPressureGrade g) => g switch { HydPressureGrade.Low => "저수압", HydPressureGrade.High => "고수압", _ => "적합" };

    /// <summary>등급 이름(화면 글).</summary>
    public static string Text(HydVelocityGrade g) => g switch { HydVelocityGrade.Low => "저유속", HydVelocityGrade.High => "과유속", _ => "적정" };

    /// <summary>수압 등급 — 최소 미만 = 저수압 · 최대 이상 = 고수압 · 그 사이 = 적합.</summary>
    public static HydPressureGrade GradePressure(double pressureM, HydDiagOptions? o = null)
    {
        o ??= new HydDiagOptions();
        if (pressureM < o.MinPressureM - 1e-9) return HydPressureGrade.Low;
        if (pressureM >= o.MaxPressureM - 1e-9) return HydPressureGrade.High;
        return HydPressureGrade.Ok;
    }

    /// <summary>구경에 맞는 적정 유속 줄 — 범위 안이면 그 줄 · 표 사이면 가장 가까운 줄 · 표 끝 밖이나 구경을 모르면 null(대체 범위).</summary>
    public static HydVelocityBand? BandOf(double diaMm, IReadOnlyList<HydVelocityBand> bands)
    {
        if (bands.Count == 0 || !(diaMm > 0) || !double.IsFinite(diaMm)) return null;
        foreach (var b in bands) if (diaMm >= b.FromMm - 1e-9 && diaMm <= b.ToMm + 1e-9) return b;
        if (diaMm < bands.Min(b => b.FromMm) || diaMm > bands.Max(b => b.ToMm)) return null;
        return bands.OrderBy(b => Math.Min(Math.Abs(diaMm - b.FromMm), Math.Abs(diaMm - b.ToMm))).ThenBy(b => b.FromMm).First();
    }

    /// <summary>유속 등급과 적용한 범위 — 범위 아래 = 저유속 · 위 = 과유속(유속은 절댓값).</summary>
    public static (HydVelocityGrade Grade, double MinMs, double MaxMs) GradeVelocity(double velocityMs, double diaMm, HydDiagOptions? o = null)
    {
        o ??= new HydDiagOptions();
        var band = BandOf(diaMm, o.VelocityBands);
        double lo = band?.MinMs ?? o.FallbackMinMs, hi = band?.MaxMs ?? o.FallbackMaxMs;
        double v = Math.Abs(velocityMs);
        var g = v < lo - 1e-9 ? HydVelocityGrade.Low : v > hi + 1e-9 ? HydVelocityGrade.High : HydVelocityGrade.Ok;
        return (g, lo, hi);
    }

    /// <summary>수압진단 · 유속진단 — 절점 · 관마다 등급, 구역별 · 전체 집계.</summary>
    public static HydDiagReport Run(IEnumerable<HydDiagNode> nodes, IEnumerable<HydDiagPipe> pipes, HydDiagOptions? o = null)
    {
        o ??= new HydDiagOptions();
        var r = new HydDiagReport();
        int badN = 0, badP = 0, noDia = 0;
        foreach (var n in nodes)
        {
            if (!double.IsFinite(n.PressureM)) { badN++; continue; }
            r.Nodes.Add(new HydNodeResult(n.Name, ZoneName(n.Zone), n.PressureM, Math.Max(0, n.Taps), GradePressure(n.PressureM, o)));
        }
        foreach (var p in pipes)
        {
            if (!double.IsFinite(p.VelocityMs)) { badP++; continue; }
            if (!(p.DiaMm > 0) || !double.IsFinite(p.DiaMm)) noDia++;
            var (g, lo, hi) = GradeVelocity(p.VelocityMs, p.DiaMm, o);
            bool hl = o.HighHeadlossMPerKm is double lim && double.IsFinite(p.UnitHeadlossMPerKm) && Math.Abs(p.UnitHeadlossMPerKm) >= lim - 1e-9;
            r.Pipes.Add(new HydPipeResult(p.Name, ZoneName(p.Zone), Math.Abs(p.VelocityMs), p.DiaMm, double.IsFinite(p.LengthM) ? Math.Max(0, p.LengthM) : 0,
                p.UnitHeadlossMPerKm, lo, hi, g, hl));
        }
        foreach (var grp in r.Nodes.GroupBy(x => x.Zone).OrderBy(x => x.Key, StringComparer.Ordinal)) r.PressureZones.Add(ZoneP(grp.Key, grp.ToList()));
        foreach (var grp in r.Pipes.GroupBy(x => x.Zone).OrderBy(x => x.Key, StringComparer.Ordinal)) r.VelocityZones.Add(ZoneV(grp.Key, grp.ToList()));
        if (r.Nodes.Count > 0) r.PressureTotal = ZoneP("전체", r.Nodes);
        if (r.Pipes.Count > 0) r.VelocityTotal = ZoneV("전체", r.Pipes);
        if (badN > 0) r.Warnings.Add($"수압 값이 없는 절점 {badN}곳 — 뺌");
        if (badP > 0) r.Warnings.Add($"유속 값이 없는 관 {badP}개 — 뺌");
        if (noDia > 0) r.Warnings.Add($"구경 모르는 관 {noDia}개 — 대체 범위({o.FallbackMinMs:0.0#}~{o.FallbackMaxMs:0.0#} m/s)로 봄");
        return r;
    }

    private static string ZoneName(string? z) => string.IsNullOrWhiteSpace(z) ? "(구역 없음)" : z.Trim();

    private static double Pct(double a, double b) => b > 0 ? 100.0 * a / b : double.NaN;

    private static HydZonePressure ZoneP(string zone, IReadOnlyList<HydNodeResult> xs)
    {
        int low = xs.Count(x => x.Grade == HydPressureGrade.Low), high = xs.Count(x => x.Grade == HydPressureGrade.High), ok = xs.Count - low - high;
        double taps = xs.Sum(x => (double)x.Taps);
        double lowT = xs.Where(x => x.Grade == HydPressureGrade.Low).Sum(x => (double)x.Taps), highT = xs.Where(x => x.Grade == HydPressureGrade.High).Sum(x => (double)x.Taps);
        double mn = xs.Min(x => x.PressureM), mx = xs.Max(x => x.PressureM);
        return new HydZonePressure(zone, xs.Count, low, high, ok, Pct(low, xs.Count), Pct(high, xs.Count), Pct(ok, xs.Count),
            Pct(lowT, taps), Pct(highT, taps), mn, mx, xs.Average(x => x.PressureM), mx - mn);
    }

    private static HydZoneVelocity ZoneV(string zone, IReadOnlyList<HydPipeResult> xs)
    {
        double len = xs.Sum(x => x.LengthM);
        double Len(HydVelocityGrade g) => xs.Where(x => x.Grade == g).Sum(x => x.LengthM);
        int low = xs.Count(x => x.Grade == HydVelocityGrade.Low), high = xs.Count(x => x.Grade == HydVelocityGrade.High);
        double mn = xs.Min(x => x.VelocityMs), mx = xs.Max(x => x.VelocityMs);
        var hls = xs.Where(x => double.IsFinite(x.UnitHeadlossMPerKm)).ToList();
        double hlMax = hls.Count > 0 ? hls.Max(x => Math.Abs(x.UnitHeadlossMPerKm)) : double.NaN;
        double hlLen = hls.Sum(x => x.LengthM);
        double hlMean = hlLen > 0 ? hls.Sum(x => Math.Abs(x.UnitHeadlossMPerKm) * x.LengthM) / hlLen : hls.Count > 0 ? hls.Average(x => Math.Abs(x.UnitHeadlossMPerKm)) : double.NaN;
        return new HydZoneVelocity(zone, xs.Count, low, high, xs.Count - low - high, len,
            Pct(Len(HydVelocityGrade.Low), len), Pct(Len(HydVelocityGrade.High), len), Pct(Len(HydVelocityGrade.Ok), len),
            mn, mx, xs.Average(x => x.VelocityMs), mx - mn, hlMax, hlMean, xs.Count(x => x.HighHeadloss));
    }

    /// <summary>
    /// 수량진단 — 구역마다 수량관리 성능지표(설명서 74쪽 표의 열). 식은 화면 값 되짚음(설명서 74쪽 · 노트 «직접 셈»):
    /// 유수율 = 사용량 ÷ 유입유량 × 100 · 무수율 = 100 − 유수율 · 급수전당 무수수량 = (유입 − 사용) ÷ 급수전 ÷ 일수 ·
    /// 급수전밀도는 글의 단위(전/km)로 셈(화면은 전/m 로 보임 — 1,000 배 차이) · 관로연장당 무수수량 = (유입 − 사용) ÷ 일수 ÷ 연장(km).
    /// </summary>
    public static List<HydQuantityResult> Quantity(IEnumerable<HydQuantityZone> zones, HydQuantityOptions? o = null)
    {
        o ??= new HydQuantityOptions();
        var res = new List<HydQuantityResult>();
        foreach (var z in zones)
        {
            double days = z.Days > 0 ? z.Days : double.NaN;
            double km = z.PipeLengthM > 0 ? z.PipeLengthM / 1000 : double.NaN;
            double rev = z.InflowM3 > 0 ? 100 * z.UsageM3 / z.InflowM3 : double.NaN;
            double nrw = z.InflowM3 - z.UsageM3;
            double nrwD = nrw / days;
            double perTap = z.Taps > 0 ? nrwD / z.Taps : double.NaN;
            double perKm = nrwD / km;
            string verdict = "";
            if (double.IsFinite(rev))
            {
                bool bad = rev < o.GoodRevenuePct - 1e-9
                    || (o.BadNrwPerTapM3d is double t && double.IsFinite(perTap) && perTap >= t - 1e-9)
                    || (o.BadNrwPerKmM3d is double k && double.IsFinite(perKm) && perKm >= k - 1e-9);
                verdict = bad ? "나쁨" : "좋음";
            }
            res.Add(new HydQuantityResult(ZoneName(z.Zone), z.AvgPressureM, z.Taps / km, rev, 100 - rev, nrw, nrwD, perTap, perKm, verdict));
        }
        return res;
    }

    /// <summary>시간별 측정 수압(절점 · 수압 m)을 절점마다 평균 — 설명서 56쪽 «측정압력» 표의 값(절점마다 하나 · 평균으로 보임 — 확인 필요).</summary>
    public static Dictionary<string, double> MeasuredMean(IEnumerable<(string Node, double PressureM)> readings)
    {
        var res = new Dictionary<string, double>();
        foreach (var g in readings.Where(x => double.IsFinite(x.PressureM)).GroupBy(x => x.Node)) res[g.Key] = g.Average(x => x.PressureM);
        return res;
    }

    /// <summary>
    /// 조도 묶음 이름 — «관종/D구경/설치연대»(예 «DCIP/D150/1990»). 연대 폭 처음 값 10년(근거 없음 — 내 판단). 연도를 모르면 «연도모름».
    /// </summary>
    public static string RoughnessGroup(string material, double diaMm, int? installYear, int yearSpan = 10)
    {
        string m = string.IsNullOrWhiteSpace(material) ? "관종모름" : material.Trim().ToUpperInvariant();
        string d = diaMm > 0 && double.IsFinite(diaMm) ? $"D{diaMm:0}" : "D모름";
        string y = installYear is int yr && yr > 0 ? (yr / Math.Max(1, yearSpan) * Math.Max(1, yearSpan)).ToString() : "연도모름";
        return $"{m}/{d}/{y}";
    }

    /// <summary>측정 수압 대 계산 수압 오차 — 측정 지점 가운데 계산 값이 있는 곳만 셈(차 = 측정 − 계산).</summary>
    public static HydCalibError CalibError(IReadOnlyDictionary<string, double> measured, IReadOnlyDictionary<string, double>? simulated)
    {
        var pts = new List<HydCalibPoint>();
        int miss = 0;
        foreach (var (node, m) in measured.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (!double.IsFinite(m)) continue;
            if (simulated != null && simulated.TryGetValue(node, out double s) && double.IsFinite(s)) pts.Add(new HydCalibPoint(node, m, s, m - s));
            else miss++;
        }
        if (pts.Count == 0) return new HydCalibError(pts, double.NaN, double.NaN, double.NaN, miss);
        return new HydCalibError(pts, pts.Average(p => Math.Abs(p.DiffM)), Math.Sqrt(pts.Average(p => p.DiffM * p.DiffM)), pts.Max(p => Math.Abs(p.DiffM)), miss);
    }

    /// <summary>
    /// 조도계수 보정 탐색기 — 묶음(관종 · 구경 · 연도)마다 조도를 범위 안에서 바꿔 가며 측정 수압과의 오차를 줄인다.
    /// 방법: 좌표 하강(묶음 이름 차례로 하나씩 ± 걸음 → 좋아지면 받음 · 한 바퀴 내내 안 좋아지면 걸음을 반으로) — 결정적이고 설명하기 쉬움.
    /// 설명서(54쪽)는 유전자 알고리즘을 쓰지만 그대로 따르지 않았다(내 판단 · 같은 입력이면 늘 같은 답).
    /// 해석은 주입: simulate(묶음 → 조도) → 절점 → 수압(m) · 실패면 null(그 후보는 버림).
    /// </summary>
    public static HydCalibResult Calibrate(IReadOnlyDictionary<string, double> initial, IReadOnlyDictionary<string, double> measured,
        Func<IReadOnlyDictionary<string, double>, IReadOnlyDictionary<string, double>?> simulate, HydCalibOptions? o = null)
    {
        o ??= new HydCalibOptions();
        var warn = new List<string>();
        double lo = Math.Min(o.MinC, o.MaxC), hi = Math.Max(o.MinC, o.MaxC);
        double Clamp(double c) => double.IsFinite(c) ? Math.Clamp(c, lo, hi) : (lo + hi) / 2;
        var keys = initial.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var start = keys.ToDictionary(k => k, k => Clamp(initial[k]));
        if (initial.Any(kv => !double.IsFinite(kv.Value) || kv.Value < lo || kv.Value > hi)) warn.Add($"처음 조도가 범위({lo:0}~{hi:0}) 밖인 묶음 — 범위 안으로 옮김");
        int evals = 0;
        HydCalibError Err(IReadOnlyDictionary<string, double> c) { evals++; return CalibError(measured, simulate(c)); }
        double Obj(HydCalibError e) => e.Points.Count == 0 ? double.PositiveInfinity : o.UseRmse ? e.RmseM : e.MaeM;

        var before = Err(start);
        var cur = new Dictionary<string, double>(start);
        var bestErr = before;
        double best = Obj(before);
        var hist = new List<double> { best };
        if (double.IsPositiveInfinity(best))
        {
            warn.Add("처음 해석이 실패했거나 맞출 측정 지점이 없음 — 조도를 안 바꿈");
            return new HydCalibResult(cur, before, before, evals, hist, false, warn);
        }
        if (keys.Count == 0)
        {
            warn.Add("조도 묶음이 없음 — 바꿀 것이 없음");
            return new HydCalibResult(cur, before, before, evals, hist, true, warn);
        }
        // ★[중간 점검 1209] MinStep 이 0 · 아주 작으면 후보가 모두 continue 로 건너뛰어도 step 이 끝없이 반으로 줄어 무한 루프 · hist 가 끝없이 늘었다 → 바닥 1e-6 · 바퀴 수 상한을 둔다.
        double minStep = Math.Max(o.MinStep, 1e-6);
        double step = Math.Max(o.InitialStep, minStep);
        int failed = 0, rounds = 0;
        while (step >= minStep - 1e-12 && evals < o.MaxEvaluations && rounds++ < 10000)
        {
            bool improved = false;
            foreach (string k in keys)
            {
                foreach (int dir in new[] { 1, -1 })
                {
                    if (evals >= o.MaxEvaluations) break;
                    double c = Clamp(cur[k] + dir * step);
                    if (Math.Abs(c - cur[k]) < 1e-12) continue;
                    var trial = new Dictionary<string, double>(cur) { [k] = c };
                    var e = Err(trial);
                    double v = Obj(e);
                    if (double.IsPositiveInfinity(v)) { failed++; continue; }
                    if (v < best * (1 - 0.002) - 1e-12) { cur = trial; best = v; bestErr = e; improved = true; break; }      // 0.2 % 넘게 나아질 때만(티끌만 한 개선으로 조도를 크게 바꾸지 않게 — 끝까지 시험 1208)
                }
            }
            hist.Add(best);
            if (!improved) step /= 2;
        }
        bool converged = step < minStep - 1e-12;
        if (!converged) warn.Add($"해석 횟수 한도({o.MaxEvaluations}회)에 닿아 멈춤 — 더 줄일 수 있을 수 있음");
        if (failed > 0) warn.Add($"해석이 실패한 후보 {failed}개 — 버림");
        return new HydCalibResult(cur, before, bestErr, evals, hist, converged, warn);
    }
}
