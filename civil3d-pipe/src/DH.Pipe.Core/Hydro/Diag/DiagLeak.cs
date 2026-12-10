using System.Globalization;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>파열누수 묶음(관재질 · 설치 연도)의 무게 — Auto = 누수 이력이 있으면 History · 없으면 Length.</summary>
public enum BurstWeight { Auto, History, Length }

/// <summary>누수량 분석의 계수 · 방식. 원문에 없는 값은 «근거 없음 — 내 판단».</summary>
public sealed class DiagLeakOptions
{
    /// <summary>배경누수 단위량 — 배수관 ℓ/km/일/m · 급수전 ℓ/전/일/m · 급수관 ℓ/km/일/m(수압 1 m 당). 근거: 설명서 45쪽 식 · 48쪽 «계수설정» 창 · 녹화 3.1(9.6 · 0.6 · 16).</summary>
    public double MainLpdPerKm { get; set; } = 9.6;
    public double ConnLpdPerConn { get; set; } = 0.6;
    public double ServiceLpdPerKm { get; set; } = 16.0;
    /// <summary>시설상태계수 ICF. 근거: 설명서 48쪽 · 녹화 3.1 «ICF : 4.00».</summary>
    public double Icf { get; set; } = 4;
    /// <summary>
    /// 급수전 하나마다 급수관 연장에서 빼는 길이(m). 근거: 녹화 3.3 관로 상세 표 28줄을 관마다 되짚으면 2 m 일 때만 모두 맞음(0 이면 급수관이 붙은 11줄이 0.01~0.05 큼) ·
    /// 설명서 49쪽 구역 표의 «옥내» 음수 6줄도 «급수관 0 − 급수전 × 2 m»로 맞음. 원문 식(설명서 45쪽)에는 없는 항 — 0 이면 원문 식 그대로.
    /// 관마다 뺀 길이가 음수면 0 으로 자름(내 판단 — Dr.Pipe 는 음수를 그대로 둔 것으로 보임 · 누수가 음수가 되지 않게).
    /// </summary>
    public double ServiceDeductPerConnM { get; set; } = 2.0;
    /// <summary>파열누수 묶음 무게. 근거: 설명서 45쪽 «관종 및 매설년도별 누수복구 현황과 관로연장» · 녹화 3.5(묶음마다 m 당 값 하나) — 무게 식은 원문에 없음(내 판단).</summary>
    public BurstWeight Weight { get; set; } = BurstWeight.Auto;
    /// <summary>묶음의 «건/m» 을 모든 관(구역 밖 포함)의 이력으로 셈(true) · 그 구역의 이력만(false). 근거 없음 — 내 판단(표본이 많은 쪽).</summary>
    public bool HistoryAllZones { get; set; } = true;
}

/// <summary>배경누수량 세 몫(㎥/일 · ICF 를 곱한 값 — 녹화 3.2 «이 판에서는 세 작은 열이 이미 ICF 를 곱한 값») — 배수관 · 급수시설(급수전) · 옥내(급수관).</summary>
public readonly record struct DiagBg(double Main, double Conn, double Service)
{
    public double Total => Main + Conn + Service;
    public static DiagBg operator +(DiagBg a, DiagBg b) => new(a.Main + b.Main, a.Conn + b.Conn, a.Service + b.Service);
}

/// <summary>구역 하나의 수량 — 유입유량 · 사용량(㎥/일) · 평균수압(m).</summary>
public sealed record DiagZoneFlow(double InflowM3PerDay, double UseM3PerDay, double AvgPressureM);

/// <summary>관 하나의 누수 — 녹화 3.3 관로 상세 표와 같은 열(관재질 · 관경 · 길이 · 설치 연도 · 급수관 연장 · 급수전 수 · 배경 · 파열 · 누수량 ㎥/일) + 붙은 누수지점 수.</summary>
public sealed class DiagLeakPipe
{
    public string Id { get; init; } = "";
    public string Mat { get; init; } = "";
    public int Year { get; init; }
    public double DiaMm { get; init; }
    public double LengthM { get; init; }
    public double ServiceM { get; init; }
    public int Conns { get; init; }
    public int Leaks { get; init; }
    public DiagBg Bg { get; set; }
    public double Burst { get; set; }
    public double Background => Bg.Total;
    public double Leak => Background + Burst;
}

/// <summary>파열누수 묶음 하나 — 관재질 · 설치 연도 · 그 구역 안 연장(m) · 무게에 쓴 누수 건수 · m 당 파열누수량(㎥/일/m) · 묶음 합(㎥/일).</summary>
public sealed record DiagBurstGroup(string Mat, int Year, double LengthM, int Leaks, double PerM, double Burst);

/// <summary>구역 하나의 누수량 분석 — 녹화 3.2 구역 표와 같은 열 + 관 · 묶음 내역.</summary>
public sealed class DiagLeakZone
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    /// <summary>다듬은 경계 고리(절점이 어느 구역인지 볼 때 씀).</summary>
    public List<P2> Ring { get; init; } = new();
    public double InflowM3PerDay { get; init; }
    public double UseM3PerDay { get; init; }
    public double AvgPressureM { get; init; }
    /// <summary>무수수량 = 유입 − 사용(㎥/일).</summary>
    public double NonRevenue => InflowM3PerDay - UseM3PerDay;
    /// <summary>유수율(%) = 사용 ÷ 유입 × 100(유입이 0 이하면 null).</summary>
    public double? RevenueRatioPct => InflowM3PerDay > 0 ? UseM3PerDay / InflowM3PerDay * 100 : null;
    /// <summary>배경누수량(관 값의 합 — 녹화 3.4).</summary>
    public DiagBg Bg { get; set; }
    public double Background => Bg.Total;
    /// <summary>파열누수량 = 무수 − 배경(음수면 0 — 알림).</summary>
    public double Burst { get; set; }
    public double Leak => Background + Burst;
    /// <summary>관에 못 나눈 파열누수(㎥/일 — 배수관이 없음).</summary>
    public double Unplaced { get; set; }
    /// <summary>쓴 묶음 무게(«이력» · «길이» · 나눌 것이 없으면 빈 글).</summary>
    public string Weight { get; set; } = "";
    public List<DiagLeakPipe> Pipes { get; } = new();
    public List<DiagBurstGroup> Groups { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>누수량 분석 결과 — 분석한 구역(유입 · 사용량을 준 구역)들 · 알림.</summary>
public sealed class DiagLeakResult
{
    public List<DiagLeakZone> Zones { get; } = new();
    public List<string> Warnings { get; } = new();
    public double InflowM3PerDay => Zones.Sum(z => z.InflowM3PerDay);
    public double UseM3PerDay => Zones.Sum(z => z.UseM3PerDay);
    public double BackgroundM3PerDay => Zones.Sum(z => z.Background);
    public double BurstM3PerDay => Zones.Sum(z => z.Burst);
}

/// <summary>구역 하나의 사용량 패턴 · 누수량 패턴(null = 처음 값 — 녹화 9장 «패턴은 진단구역마다 고름»).</summary>
public sealed record DiagZonePattern(HydroPattern? Use, HydroPattern? Leak);

/// <summary>누수량을 관망에 실을 때의 설정.</summary>
public sealed class DiagLoadOptions
{
    /// <summary>모든 구역의 사용량 · 누수량 패턴(구역 패턴이 없을 때). 사용량 패턴이 없으면 절점의 지금 패턴(Props «Pattern») 그대로 · 누수량 패턴이 없으면 «LEAK»(24칸 모두 1).</summary>
    public HydroPattern? UsePattern { get; set; }
    public HydroPattern? LeakPattern { get; set; }
    /// <summary>구역 이름 → 그 구역의 패턴.</summary>
    public Dictionary<string, DiagZonePattern> ZonePatterns { get; } = new(StringComparer.Ordinal);
    /// <summary>관의 누수 가운데 시작 절점(From)이 받는 몫 — 나머지는 끝 절점. 근거 없음 — 내 판단(원문에 절점 배분 규칙 없음 · 녹화 10장 «읽지 못함»).</summary>
    public double FromShare { get; set; } = 0.5;
    /// <summary>해석 관 → 진단 관 이름(DiagPipe.Id). null 이면 같은 이름, 없으면 «_» 앞 이름(나뉜 토막 «P12_1» → «P12»).</summary>
    public Func<HydroPipe, string?>? DiagIdOf { get; set; }
}

/// <summary>구역 하나의 싣기 검산(㎥/일) — 유입 · 구역 사용량(요금) · 모델 사용량(그 구역 절점의 USE 합) · 실은 배경 · 파열 · 못 실은 누수.</summary>
public sealed record DiagLoadZone(string Name, double InflowM3PerDay, double ZoneUseM3PerDay, double ModelUseM3PerDay, double BackgroundM3PerDay, double BurstM3PerDay, double LostM3PerDay)
{
    /// <summary>유입 − (모델 사용량 + 실은 누수) — 0 이면 «사용 + 누수 = 유입»(녹화 6장 5057.8 + 3942.2 = 9000).</summary>
    public double Gap => InflowM3PerDay - ModelUseM3PerDay - BackgroundM3PerDay - BurstM3PerDay;
}

/// <summary>누수량을 관망에 실은 결과 — 구역별 · 전체 검산 · 수요 줄을 단 절점 수 · 알림.</summary>
public sealed class DiagLoadResult
{
    public List<DiagLoadZone> Zones { get; } = new();
    public int Nodes { get; set; }
    public List<string> Warnings { get; } = new();
    public double InflowM3PerDay => Zones.Sum(z => z.InflowM3PerDay);
    public double ModelUseM3PerDay => Zones.Sum(z => z.ModelUseM3PerDay);
    public double BackgroundM3PerDay => Zones.Sum(z => z.BackgroundM3PerDay);
    public double BurstM3PerDay => Zones.Sum(z => z.BurstM3PerDay);
    public double LostM3PerDay => Zones.Sum(z => z.LostM3PerDay);
    /// <summary>유입 − (사용 + 실은 누수).</summary>
    public double Gap => InflowM3PerDay - ModelUseM3PerDay - BackgroundM3PerDay - BurstM3PerDay;
    /// <summary>분석한 누수 − (실은 누수 + 못 실은 누수) — 0 이어야 한다(누수 합 보존).</summary>
    public double LeakGap { get; set; }
    public bool Balanced => Math.Abs(LeakGap) <= 1e-9 * Math.Max(1, BackgroundM3PerDay + BurstM3PerDay + LostM3PerDay);
}

/// <summary>수압 · 누수계수 방식의 절점 방출계수(Emitter) — 절점 → C(L/s/m^N1) · 관 → k × 10⁻⁵ × L(L/s/m^N1).</summary>
public sealed class DiagEmitterResult
{
    public double N1 { get; init; }
    public Dictionary<string, double> NodeCoef { get; } = new();
    public Dictionary<string, double> PipeCoef { get; } = new();
    /// <summary>양 끝이 다 공급 점이라 못 옮긴 계수의 합(L/s/m^N1).</summary>
    public double LostCoef { get; set; }
    public List<string> Warnings { get; } = new();
    /// <summary>절점 수압(m)에서의 누수 합(L/s) = Σ C × P^N1(수압이 0 이하이거나 없는 절점은 0) — Dr.Pipe 의 «Sum of Leakage» 와 견줌.</summary>
    public double LeakLps(IReadOnlyDictionary<string, double> nodePressureM)
        => NodeCoef.Sum(kv => nodePressureM.TryGetValue(kv.Key, out double p) && p > 0 ? kv.Value * Math.Pow(p, N1) : 0);
}

/// <summary>
/// ★[계획_관망진단_R2 4장 ③ 누수량 분석 · ④ 관망해석] 구역 누수량 분석(무수 · 배경 · 파열) · 관 배분 · 관망에 싣기(수요 범주 셋 + 패턴 둘) · 수압 누수계수 방식 — 순수 계산.
/// 근거: Dr.Pipe 설명서 45~50 · 68~73쪽 · 녹화_누수량배분_1208(실제 화면의 숫자 — 가장 믿을 만함) · 핸드북 6.4.6.
/// 단위: 수량 ㎥/일 · 길이 m · 수압 m · 관망의 수요 L/s(㎥/일 ÷ 86.4).
/// </summary>
public static class DiagLeak
{
    /// <summary>1 ㎥/일 = 1000 L ÷ 86400 s → ㎥/일 ÷ 86.4 = L/s.</summary>
    public const double M3dPerLps = 86.4;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>월 값(㎥/월) → 일 값(㎥/일). 근거: 녹화 2.1 «사용량변환 30» · 151,734 ÷ 30 = 5,057.8(달의 실제 날 수가 아니라 고정 30).</summary>
    public static double PerDay(double perMonth, double daysPerMonth = 30) => daysPerMonth > 0 ? perMonth / daysPerMonth : 0;

    /// <summary>
    /// 배경누수량(㎥/일) = (배수관 km × 9.6 + 급수전 수 × 0.6 + (급수관 m − 급수전 × 2 m) km × 16) × ICF × 평균수압 ÷ 1000 — 세 몫을 따로.
    /// 관 하나(그 관의 길이 · 붙은 급수전 · 급수관)에도 구역(합계)에도 쓴다. 검산: 길이 m × 0.00192(수압 50 · ICF 4) · 급수시설 = 급수전 × 0.12(녹화 3.2 · 3.4).
    /// </summary>
    public static DiagBg Background(double mainM, double conns, double serviceM, double avgPressureM, DiagLeakOptions? o = null)
    {
        o ??= new DiagLeakOptions();
        double k = o.Icf * Math.Max(0, avgPressureM) / 1000;          // ℓ → ㎥
        double svc = Math.Max(0, serviceM - Math.Max(0, conns) * o.ServiceDeductPerConnM);
        return new DiagBg(mainM / 1000 * o.MainLpdPerKm * k, conns * o.ConnLpdPerConn * k, svc / 1000 * o.ServiceLpdPerKm * k);
    }

    /// <summary>
    /// 구역마다 누수량 분석 — flows 에 이름이 있는 구역만(구역 이름 → 유입 · 사용량 · 평균수압).
    ///   ① 무수수량 = 유입 − 사용 ② 배경 = 관마다 식(<see cref="Background"/>)의 합 ③ 파열 = 무수 − 배경(음수면 0 · 알림)
    ///   ④ 파열을 관에: (관재질 · 설치 연도) 묶음마다 m 당 값 하나 · 묶음 안은 길이 비례(녹화 3.5). 묶음 무게 = 누수 이력의 «건/m»(이력이 있을 때) 또는 길이.
    ///      구역의 관 파열 합 = 구역 파열누수량.
    /// 관은 그 구역에 묶인 배수관(급수관은 급수관 연장으로 배수관에 들어감).
    /// </summary>
    public static DiagLeakResult Analyze(DiagSet set, IReadOnlyDictionary<string, DiagZoneFlow> flows, DiagLeakOptions? o = null)
    {
        o ??= new DiagLeakOptions();
        var res = new DiagLeakResult();
        // 묶음(관재질 · 연도)의 모든 이력 — HistoryAllZones
        var allLen = new Dictionary<(string, int), double>();
        var allLeaks = new Dictionary<(string, int), int>();
        for (int k = 0; k < set.Pipes.Count; k++)
        {
            if (set.Pipes[k].Service) continue;
            var key = Key(set.Pipes[k]);
            allLen[key] = (allLen.TryGetValue(key, out double l) ? l : 0) + set.PipeLength[k];
            allLeaks[key] = (allLeaks.TryGetValue(key, out int c) ? c : 0) + set.LeakCount[k];
        }
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int z = 0; z < set.Zones.Count; z++)
        {
            string name = set.Zones[z].Name ?? "";
            if (!flows.TryGetValue(name, out var f) || f == null) continue;
            used.Add(name);
            if (set.Rings[z].Count < 3) { res.Warnings.Add($"«{name}» 경계를 못 써서 분석 안 함"); continue; }
            var zr = new DiagLeakZone { Index = z, Name = name, Ring = set.Rings[z], InflowM3PerDay = f.InflowM3PerDay, UseM3PerDay = f.UseM3PerDay, AvgPressureM = f.AvgPressureM };
            if (!(f.AvgPressureM > 0)) zr.Warnings.Add("평균수압이 0 이하 — 배경누수 0(측정 또는 해석 수압을 넣을 것)");
            if (zr.NonRevenue < 0) zr.Warnings.Add($"사용량({f.UseM3PerDay.ToString("N1", Inv)})이 유입유량({f.InflowM3PerDay.ToString("N1", Inv)})보다 큼 — 무수수량 음수 · 파열누수 0");
            // 관마다 배경누수
            int clipped = 0;
            for (int k = 0; k < set.Pipes.Count; k++)
            {
                var p = set.Pipes[k];
                if (p.Service || set.PipeZone[k] != z) continue;
                if (set.ServiceM[k] < set.Conns[k] * o.ServiceDeductPerConnM && set.Conns[k] > 0) clipped++;
                var bg = Background(set.PipeLength[k], set.Conns[k], set.ServiceM[k], f.AvgPressureM, o);
                zr.Pipes.Add(new DiagLeakPipe
                {
                    Id = p.Id, Mat = (p.Mat ?? "").Trim(), Year = p.Year, DiaMm = p.DiaMm, LengthM = set.PipeLength[k],
                    ServiceM = set.ServiceM[k], Conns = set.Conns[k], Leaks = set.LeakCount[k], Bg = bg,
                });
                zr.Bg += bg;
            }
            if (clipped > 0) zr.Warnings.Add($"급수관 연장이 급수전 × {o.ServiceDeductPerConnM.ToString("0.##", Inv)} m 보다 짧은 관 {clipped}개 — 옥내 몫 0 으로");
            double burst = zr.NonRevenue - zr.Background;
            if (burst < 0)
            {
                // [끝까지 시험 1208] 배경누수를 통째로 실으면 공급이 유입을 넘는다(유입 16,198 에 20,839 가 흘렀음) → 배경누수를 무수수량까지만(관마다 같은 비율로 줄임) · 파열 0
                double was = zr.Background, cut = was > 0 ? Math.Max(0, zr.NonRevenue) / was : 0;
                foreach (var lp in zr.Pipes) lp.Bg = new DiagBg(lp.Bg.Main * cut, lp.Bg.Conn * cut, lp.Bg.Service * cut);
                zr.Bg = new DiagBg(zr.Bg.Main * cut, zr.Bg.Conn * cut, zr.Bg.Service * cut);
                zr.Warnings.Add($"배경누수량({was.ToString("N2", Inv)})이 무수수량({zr.NonRevenue.ToString("N2", Inv)})보다 큼 — 배경누수를 무수수량까지만 싣고 파열누수 0(평균수압 · ICF · 유입유량 확인)");
                burst = 0;
            }
            zr.Burst = burst;
            SplitBurst(zr, o, allLen, allLeaks);
            res.Zones.Add(zr);
        }
        foreach (string k in flows.Keys) if (!used.Contains(k)) res.Warnings.Add($"구역 «{k}» 이 없음 — 그 유입 · 사용량은 안 씀");
        return res;
    }

    private static (string, int) Key(DiagPipe p) => ((p.Mat ?? "").Trim(), p.Year > 0 ? p.Year : 0);

    /// <summary>파열누수를 묶음의 m 당 값으로 관에 — 묶음 무게 rate(건/m) × 그 구역 묶음 연장으로 나눠 묶음 몫을 정하고, 묶음 안은 길이 비례.</summary>
    private static void SplitBurst(DiagLeakZone zr, DiagLeakOptions o, Dictionary<(string, int), double> allLen, Dictionary<(string, int), int> allLeaks)
    {
        var groups = zr.Pipes.GroupBy(p => (p.Mat, p.Year > 0 ? p.Year : 0)).Select(g => (Key: g.Key, Len: g.Sum(p => p.LengthM), Leaks: g.Sum(p => p.Leaks), Pipes: g.ToList())).ToList();
        double total = groups.Sum(g => g.Len);
        if (zr.Burst <= 0) { foreach (var g in groups) zr.Groups.Add(new DiagBurstGroup(g.Key.Item1, g.Key.Item2, g.Len, g.Leaks, 0, 0)); return; }
        if (total <= 0) { zr.Unplaced = zr.Burst; zr.Warnings.Add($"배수관이 없음 — 파열누수 {zr.Burst.ToString("N2", Inv)} ㎥/일을 관에 못 나눔"); return; }
        double Rate((string, int) k, double len, int leaks) => o.HistoryAllZones
            ? (allLen.TryGetValue(k, out double al) && al > 0 && allLeaks.TryGetValue(k, out int ac) ? ac / al : 0)
            : (len > 0 ? leaks / len : 0);
        double w = groups.Sum(g => Rate(g.Key, g.Len, g.Leaks) * g.Len);
        bool history = o.Weight != BurstWeight.Length && w > 0;
        if (o.Weight == BurstWeight.History && !history) zr.Warnings.Add("누수 이력이 없음 — 파열누수를 길이 비례로");
        else if (o.Weight == BurstWeight.Auto && !history) zr.Warnings.Add("누수 이력이 없음 — 파열누수를 길이 비례로(이력이 있으면 이력 비례)");
        zr.Weight = history ? "이력" : "길이";
        foreach (var g in groups.OrderBy(g => g.Key.Item1, StringComparer.Ordinal).ThenBy(g => g.Key.Item2))
        {
            double perM = history ? zr.Burst * Rate(g.Key, g.Len, g.Leaks) / w : zr.Burst / total;
            foreach (var p in g.Pipes) p.Burst = perM * p.LengthM;
            int leaks = o.HistoryAllZones && history ? (allLeaks.TryGetValue(g.Key, out int ac) ? ac : 0) : g.Leaks;
            zr.Groups.Add(new DiagBurstGroup(g.Key.Item1, g.Key.Item2, g.Len, leaks, perM, perM * g.Len));
        }
    }

    /// <summary>24칸(또는 count 칸) 모두 1 인 패턴 — 누수량 패턴의 처음 값(녹화 4장 «누수량» = 24칸 모두 1).</summary>
    public static HydroPattern FlatPattern(string id = HydroDemand.LeakPattern, int count = 24)
        => new() { Id = id, Description = "누수량 패턴(모두 1)", Mult = Enumerable.Repeat(1.0, Math.Max(1, count)).ToList() };

    /// <summary>
    /// 시간별 유량(유입 · 24칸이 보통) → 사용량 패턴(값 ÷ 평균). 숫자가 아닌 값 · 음수는 0 으로, 평균이 0 이하면 모두 1(알림).
    /// 날짜 붙은 시계열은 PatternMaker.HourlyMeans 로 24칸 평균을 먼저 낸다 · 야간최소유량으로 누수를 떼는 패턴은 PatternMaker.Make.
    /// </summary>
    public static HydroPattern PatternFromFlow(IReadOnlyList<double> hourly, string id = HydroDemand.UsePattern, List<string>? warnings = null)
    {
        var v = (hourly ?? Array.Empty<double>()).Select(x => double.IsFinite(x) && x > 0 ? x : 0).ToList();
        int bad = (hourly ?? Array.Empty<double>()).Count(x => !double.IsFinite(x) || x < 0);
        if (bad > 0) warnings?.Add($"숫자가 아니거나 음수인 유량 {bad}칸 — 0 으로");
        double mean = v.Count > 0 ? v.Average() : 0;
        if (!(mean > 0)) { warnings?.Add("유량 평균이 0 이하 — 패턴을 모두 1 로"); return FlatPattern(id, v.Count > 0 ? v.Count : 24); }
        return new HydroPattern { Id = id, Description = "사용량 패턴(유량 ÷ 평균)", Mult = v.Select(x => x / mean).ToList() };
    }

    /// <summary>
    /// 누수량을 관망에 싣는다 — 구역 안 접합점(자리가 분석한 구역 안이거나 그 구역 관에서 누수를 받은 것)마다 수요 줄 셋:
    /// [USE(지금 Demand · 사용량 패턴) · BGLEAK(배경 · 누수량 패턴) · BURST(파열 · 누수량 패턴)] (L/s = ㎥/일 ÷ 86.4 · 녹화 7.1 «Demand Categories 3»).
    ///   · 관의 누수는 그 관의 해석 토막들에 길이 비로, 토막마다 양 끝 접합점에 FromShare · 나머지(한 끝이 공급 점이면 다른 끝에 모두 · 둘 다면 못 실음).
    ///   · ★[JACK 1210 남은 일 ④] 구역 경계를 넘는 토막(한 끝만 그 구역 안)은 구역 안쪽 끝에 모두 — 전에는 절반이 이웃 구역 절점에 실려 구역별 검산이 ±1 % 어긋났다.
    ///   · 패턴: 구역 패턴 → 전체 패턴 → (사용량) 절점의 지금 패턴 · (누수량) «LEAK» 24칸 모두 1. 준 패턴은 관망 패턴 목록에 넣는다(같은 이름은 바꿈).
    ///   · 다시 실으면 앞의 줄은 지우고 새로(사용량은 늘 Demand 에서).
    /// 돌려줌 = 구역별 · 전체 검산(사용 + 누수 = 유입 · 누수 합 보존).
    /// </summary>
    public static DiagLoadResult Load(HydroNet net, DiagLeakResult leak, DiagLoadOptions? o = null)
    {
        o ??= new DiagLoadOptions();
        var r = new DiagLoadResult();
        double share = o.FromShare;
        if (!(share >= 0 && share <= 1)) { r.Warnings.Add($"시작 절점 몫 {share} 이 0~1 밖 — 0.5 로"); share = 0.5; }
        // 진단 관 이름 → (구역 번호(결과 차례), 관)
        var lp = new Dictionary<string, (int Zone, DiagLeakPipe P)>(StringComparer.Ordinal);
        for (int zi = 0; zi < leak.Zones.Count; zi++) foreach (var p in leak.Zones[zi].Pipes) lp[p.Id] = (zi, p);
        string? DefaultKey(HydroPipe hp)
        {
            if (lp.ContainsKey(hp.Id)) return hp.Id;
            int k = hp.Id.LastIndexOf('_');
            return k > 0 && lp.ContainsKey(hp.Id[..k]) ? hp.Id[..k] : null;
        }
        var pieces = new Dictionary<string, List<HydroPipe>>(StringComparer.Ordinal);
        foreach (var hp in net.Pipes.Where(p => p.Kind.Length == 0))
        {
            string? key = o.DiagIdOf != null ? o.DiagIdOf(hp) : DefaultKey(hp);
            if (key != null && lp.ContainsKey(key)) (pieces.TryGetValue(key, out var l) ? l : pieces[key] = new()).Add(hp);
        }
        var nodes = new Dictionary<string, HydroNode>(StringComparer.Ordinal);
        foreach (var n in net.Nodes) nodes[n.Id] = n;
        static bool Junction(HydroNode? n) => n != null && n.Kind == HydroNodeKind.Junction && !n.Tank;
        var bg = new Dictionary<string, double>(StringComparer.Ordinal);
        var bu = new Dictionary<string, double>(StringComparer.Ordinal);
        var fromZone = new Dictionary<string, double[]>(StringComparer.Ordinal);
        int nz = leak.Zones.Count;
        var zBg = new double[nz]; var zBu = new double[nz]; var zLost = new double[nz];
        int noPiece = 0, noEnd = 0;
        void Put(string id, int zi, double b, double s)
        {
            bg[id] = (bg.TryGetValue(id, out double x) ? x : 0) + b;
            bu[id] = (bu.TryGetValue(id, out double y) ? y : 0) + s;
            (fromZone.TryGetValue(id, out var a) ? a : fromZone[id] = new double[nz])[zi] += b + s;
            zBg[zi] += b; zBu[zi] += s;
        }
        var inCache = new Dictionary<(string, int), bool>();
        bool InZone(HydroNode n, int zi)
        {
            if (leak.Zones[zi].Ring.Count < 3) return false;
            if (!inCache.TryGetValue((n.Id, zi), out bool v)) inCache[(n.Id, zi)] = v = DiagGeom.Inside(new P2(n.X, n.Y), leak.Zones[zi].Ring);
            return v;
        }
        foreach (var (id, (zi, p)) in lp)
        {
            if (p.Leak == 0) continue;
            if (!pieces.TryGetValue(id, out var list)) { noPiece++; zLost[zi] += p.Leak; continue; }
            double tl = list.Sum(q => Math.Max(0, q.Length));
            foreach (var q in list)
            {
                double f = tl > 0 ? Math.Max(0, q.Length) / tl : 1.0 / list.Count;
                double b = p.Background * f, s = p.Burst * f;
                bool a1 = Junction(nodes.GetValueOrDefault(q.From)), a2 = Junction(nodes.GetValueOrDefault(q.To));
                if (a1 && a2)
                {
                    bool i1 = InZone(nodes[q.From], zi), i2 = InZone(nodes[q.To], zi);
                    if (i1 && !i2) Put(q.From, zi, b, s);
                    else if (i2 && !i1) Put(q.To, zi, b, s);
                    else { Put(q.From, zi, b * share, s * share); Put(q.To, zi, b * (1 - share), s * (1 - share)); }
                }
                else if (a1) Put(q.From, zi, b, s);
                else if (a2) Put(q.To, zi, b, s);
                else { noEnd++; zLost[zi] += b + s; }
            }
        }
        if (noPiece > 0) r.Warnings.Add($"관망에 없는 진단 관 {noPiece}개 — 그 누수는 못 실음(관 이름 짝 확인 · DiagIdOf)");
        if (noEnd > 0) r.Warnings.Add($"양 끝이 다 공급 점이거나 절점이 없는 관 토막 {noEnd}개 — 그 누수는 못 실음");
        // 절점 → 구역(자리가 든 구역 → 아니면 누수를 가장 많이 준 구역)
        var zoneUse = new double[nz];
        var nodeZone = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var n in net.Nodes.Where(Junction))
        {
            int zi = -1;
            for (int i = 0; i < nz && zi < 0; i++) if (leak.Zones[i].Ring.Count >= 3 && DiagGeom.Inside(new P2(n.X, n.Y), leak.Zones[i].Ring)) zi = i;
            if (zi < 0 && fromZone.TryGetValue(n.Id, out var fz)) { double best = 0; for (int i = 0; i < nz; i++) if (fz[i] > best) { best = fz[i]; zi = i; } }
            if (zi < 0) continue;
            nodeZone[n.Id] = zi;
        }
        // 패턴
        string Register(HydroPattern p, string fallbackId)
        {
            string id = (p.Id ?? "").Trim();
            if (id.Length == 0) id = fallbackId;
            if (!HydroNames.Valid(id)) { string a = HydroDemand.InpName(id); r.Warnings.Add($"패턴 이름 «{id}» 을 엔진이 못 읽음 — «{(a.Length > 0 ? a : fallbackId)}» 로"); id = a.Length > 0 ? a : fallbackId; }
            net.Patterns.RemoveAll(x => x.Id == id);
            net.Patterns.Add(new HydroPattern { Id = id, Description = p.Description, Mult = (p.Mult.Count > 0 ? p.Mult : new List<double> { 1 }).ToList() });
            return id;
        }
        var usePat = new string?[nz]; var leakPat = new string[nz];
        string? allUse = o.UsePattern != null ? Register(o.UsePattern, HydroDemand.UsePattern) : null;
        string? allLeak = o.LeakPattern != null ? Register(o.LeakPattern, HydroDemand.LeakPattern) : null;
        for (int i = 0; i < nz; i++)
        {
            o.ZonePatterns.TryGetValue(leak.Zones[i].Name, out var zp);
            usePat[i] = zp?.Use != null ? Register(zp.Use, HydroDemand.UsePattern) : allUse;
            string? lpid = zp?.Leak != null ? Register(zp.Leak, HydroDemand.LeakPattern) : allLeak;
            if (lpid == null)
            {
                if (!net.Patterns.Any(x => x.Id == HydroDemand.LeakPattern)) net.Patterns.Add(FlatPattern());
                lpid = HydroDemand.LeakPattern;
            }
            leakPat[i] = lpid;
        }
        foreach (string k in o.ZonePatterns.Keys) if (!leak.Zones.Any(z => z.Name == k)) r.Warnings.Add($"패턴을 준 구역 «{k}» 이 분석 결과에 없음 — 안 씀");
        // 수요 줄 셋
        foreach (var (id, zi) in nodeZone)
        {
            var n = nodes[id];
            string up = usePat[zi] ?? (n.Props.TryGetValue("Pattern", out var np) ? HydroInpExtras.Pat(net, (np ?? "").Trim()) : "");
            n.Demands = new List<HydroDemand>
            {
                new(n.Demand, up, HydroDemand.Use),
                new((bg.TryGetValue(id, out double b) ? b : 0) / M3dPerLps, leakPat[zi], HydroDemand.BgLeak),
                new((bu.TryGetValue(id, out double s) ? s : 0) / M3dPerLps, leakPat[zi], HydroDemand.Burst),
            };
            zoneUse[zi] += n.Demand * M3dPerLps;
            r.Nodes++;
        }
        for (int i = 0; i < nz; i++)
        {
            var z = leak.Zones[i];
            r.Zones.Add(new DiagLoadZone(z.Name, z.InflowM3PerDay, z.UseM3PerDay, zoneUse[i], zBg[i], zBu[i], zLost[i] + z.Unplaced));
        }
        r.LeakGap = leak.Zones.Sum(z => z.Leak) - (r.BackgroundM3PerDay + r.BurstM3PerDay + r.LostM3PerDay);
        foreach (var z in r.Zones)
            if (Math.Abs(z.Gap) > Math.Max(1, z.InflowM3PerDay * 0.005)) r.Warnings.Add($"«{z.Name}» 사용 {z.ModelUseM3PerDay.ToString("N1", Inv)} + 누수 {(z.BackgroundM3PerDay + z.BurstM3PerDay).ToString("N1", Inv)} ≠ 유입 {z.InflowM3PerDay.ToString("N1", Inv)} ㎥/일(차 {z.Gap.ToString("N1", Inv)} — 모델 사용량 {z.ModelUseM3PerDay.ToString("N1", Inv)} · 요금 사용량 {z.ZoneUseM3PerDay.ToString("N1", Inv)})");
        return r;
    }

    /// <summary>
    /// 관 하나의 누수(L/s) — Dr.Pipe «수압&amp;누수계수를 고려한 수리모의»의 식(설명서 4.4.3 · 73쪽 예제로 되짚음 — 표의 모든 줄과 맞음):
    /// q = (누수계수 × 10⁻⁵) × 길이(m) × (양 끝 절점 수압의 평균 m)^N1. 평균 수압이 0 이하면 0.
    /// </summary>
    public static double PipeLeakLps(double coef1e5, double lengthM, double pFromM, double pToM, double n1 = 1.0)
    {
        double p = (pFromM + pToM) / 2;
        return p > 0 ? coef1e5 * 1e-5 * lengthM * Math.Pow(p, n1) : 0;
    }

    /// <summary>
    /// 관의 누수계수(×10⁻⁵ · Dr.Pipe 화면 단위 · 처음 값 1.0~2.0 — 설명서 70쪽)를 절점 방출계수(EPANET Emitter)로 옮긴다.
    ///   관 계수 K = 누수계수 × 10⁻⁵ × 길이(L/s/m^N1). 절점 C = Σ(닿은 관의 K × 그 끝의 몫 — 처음 값 반씩 · 한 끝이 공급 점이면 다른 끝에 모두).
    ///   환산: Dr.Pipe 관 누수 = K × P̄^N1(P̄ = 양 끝 수압 평균) · EPANET 절점 누수 = C × P^n(n = Emitter Exponent = N1).
    ///   → 관망 합 Σ C·P^N1 = Σ K × (몫·P_시작^N1 + 나머지·P_끝^N1). N1 = 1 · 반씩이면 Σ K × P̄ 와 정확히 같고, N1 ≠ 1 이면 (P_a^N1 + P_b^N1)/2 ≥ P̄^N1 만큼 조금 크다
    ///   (73쪽 예제 N1 1.18: 6.00 L/s ↔ 6.00). 절점마다의 값은 Dr.Pipe(닿은 관 누수 합의 ½)와 조금 다르다.
    /// coef1e5 = 모든 관의 일괄 값 · perPipe1e5 = 관 이름 → 그 관의 값(일괄 값을 갈음). 펌프 · 밸브는 뺀다. N1 처음 값 1.0(설명서 70쪽 «통상 1.0»).
    /// </summary>
    public static DiagEmitterResult ToEmitters(HydroNet net, double coef1e5, double n1 = 1.0, IReadOnlyDictionary<string, double>? perPipe1e5 = null, double fromShare = 0.5)
    {
        var r = new DiagEmitterResult { N1 = n1 > 0 && double.IsFinite(n1) ? n1 : 1.0 };
        if (!(n1 > 0) || !double.IsFinite(n1)) r.Warnings.Add($"N1 이 0 이하이거나 숫자가 아님({n1}) — 1.0 으로");
        if (!(fromShare >= 0 && fromShare <= 1)) { r.Warnings.Add($"시작 절점 몫 {fromShare} 이 0~1 밖 — 0.5 로"); fromShare = 0.5; }
        var nodes = new Dictionary<string, HydroNode>(StringComparer.Ordinal);
        foreach (var n in net.Nodes) nodes[n.Id] = n;
        static bool Junction(HydroNode? n) => n != null && n.Kind == HydroNodeKind.Junction && !n.Tank;
        void Add(string id, double c) => r.NodeCoef[id] = (r.NodeCoef.TryGetValue(id, out double o) ? o : 0) + c;
        int neg = 0;
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0))
        {
            double k1 = perPipe1e5 != null && perPipe1e5.TryGetValue(p.Id, out double v) ? v : coef1e5;
            if (!double.IsFinite(k1) || k1 < 0) { neg++; continue; }
            double kc = k1 * 1e-5 * Math.Max(0, p.Length);
            if (kc <= 0) continue;
            r.PipeCoef[p.Id] = kc;
            bool a = Junction(nodes.GetValueOrDefault(p.From)), b = Junction(nodes.GetValueOrDefault(p.To));
            if (a && b) { Add(p.From, kc * fromShare); Add(p.To, kc * (1 - fromShare)); }
            else if (a) Add(p.From, kc);
            else if (b) Add(p.To, kc);
            else r.LostCoef += kc;
        }
        if (neg > 0) r.Warnings.Add($"누수계수가 음수이거나 숫자가 아닌 관 {neg}개 — 뺌");
        if (r.LostCoef > 0) r.Warnings.Add("양 끝이 다 공급 점인 관의 계수는 못 옮김");
        return r;
    }

    /// <summary>
    /// 방출계수를 관망에 넣는다 — 절점 Props «Emitter» = C × (흐름 단위 환산 · INP [EMITTERS] 는 단위를 안 바꿈) · 옵션 «Emitter Exponent» = N1(EPANET 지수는 관망에 하나).
    /// 그 절점에 다른 emitter(소화전 등)가 있었으면 갈음하고 수를 알린다. 수요 범주(Demands)는 건드리지 않는다(방식이 다름 — 누수를 둘 다 넣지 말 것). 돌려줌 = 알림.
    /// </summary>
    public static List<string> ApplyEmitters(HydroNet net, DiagEmitterResult r)
    {
        var notes = new List<string>();
        double f = HydroOptions.PerLps(net.Options.FlowUnits);
        int replaced = 0, put = 0;
        var nodes = new Dictionary<string, HydroNode>(StringComparer.Ordinal);
        foreach (var n in net.Nodes) nodes[n.Id] = n;
        foreach (var (id, c) in r.NodeCoef)
        {
            if (!nodes.TryGetValue(id, out var n) || c <= 0) continue;
            if (n.Props.TryGetValue("Emitter", out var old) && double.TryParse(old, NumberStyles.Float, Inv, out double ov) && ov > 0) replaced++;
            n.Props["Emitter"] = (c * f).ToString("0.############", Inv);
            put++;
        }
        string want = r.N1.ToString("0.###", Inv), have = net.Options.Ex("Emitter Exponent");
        net.Options.Extra["Emitter Exponent"] = want;
        if (have.Length > 0 && have != want) notes.Add($"Emitter Exponent {have} → {want} — 다른 emitter(소화전 등)도 이 지수를 따름");
        if (replaced > 0) notes.Add($"emitter 가 이미 있던 절점 {replaced}곳 — 누수 계수로 갈음");
        notes.Add($"방출계수 {put}곳 · 지수 N1 {want}");
        return notes;
    }
}
