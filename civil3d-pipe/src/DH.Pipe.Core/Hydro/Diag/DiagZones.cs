using System.Globalization;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>진단 점의 종류(DiagPoint.Kind) — 계량기(급수전) · 누수지점(사고 이력) · 제수밸브 · 유량계 · 배수지 · 수압민원 · 수질민원.</summary>
public static class DiagKind
{
    public const string Meter = "METER", Leak = "LEAK", Valve = "VALVE", Flow = "FLOW", Resv = "RESV", Cp = "CP", Cq = "CQ";
}

/// <summary>
/// 진단 구역(블록) — 이름 · 경계 고리(좌표 m · 처음과 끝이 달라도 닫아서 봄).
/// 처음 점 = 끝 점이면 닫힌 고리 — SHP 면은 원래 그렇고, 캐드의 닫힌 폴리선(Closed)은 처음 점을 끝에 한 번 더 넣어 줄 것.
/// 처음과 끝이 OpenGapM 넘게 다르면 «안 닫힘»(OPEN) 알림을 낸다(선으로 그린 경계의 끝이 안 붙은 경우).
/// </summary>
public sealed record DiagZone(string Name, List<P2> Ring);

/// <summary>관 하나 — 이름 · 꺾은선(m) · 관경(mm) · 관재질 · 설치 연도(0 = 모름) · 급수관인가(false = 배수관).</summary>
public sealed record DiagPipe(string Id, List<P2> Pts, double DiaMm, string Mat, int Year, bool Service);

/// <summary>점 하나 — 자리 · 종류(<see cref="DiagKind"/>) · 속성.</summary>
public sealed record DiagPoint(P2 At, string Kind, Dictionary<string, string> Props);

/// <summary>
/// 구역 묶기에서 나온 알림 하나 — 종류(OPEN 안 닫힌 고리 · OVERLAP 겹침 · SAME 같은 경계 두 번 · BAD 못 쓰는 고리 · NOTE 그 밖의 셈) ·
/// 구역 번호(없으면 −1) · 상대 구역 번호(없으면 −1) · 자리(뷰를 옮길 곳 · 없으면 null) · 글.
/// </summary>
public sealed record DiagIssue(string Kind, int Zone, int Other, P2? At, string Text);

/// <summary>구역 묶기 · 현황 · 평가의 기준 값. 원문에 없는 값은 «근거 없음 — 내 판단».</summary>
public sealed class DiagZoneOptions
{
    /// <summary>고리 양 끝이 이보다 멀면(m) «안 닫힘» 알림 — 닫아서 보는 것은 같다. 근거 없음 — 내 판단(Dr.Pipe 검증 창의 «시설물 및 계량기 보정범위 1 m»를 빌림 · 녹화 1장).</summary>
    public double OpenGapM { get; set; } = 1.0;
    /// <summary>겹침으로 보지 않는 경계 근처 폭(m) — 맞붙은 두 구역의 경계선 떨림. 근거 없음 — 내 판단.</summary>
    public double OverlapTolM { get; set; } = 1.0;
    /// <summary>같은 점으로 보는 거리(m · 배수관 고리 세기). 근거: 녹화 1장 «관망도 검증» 오차범위 0.01 m(RepairOptions.Tol 과 같음).</summary>
    public double NodeTolM { get; set; } = 0.01;
    /// <summary>계량기가 급수관 끝에서 이 안이면(m) 그 급수관이 붙은 배수관에 붙인다. 근거: 녹화 1장 «시설물 및 계량기 보정범위 1 m».</summary>
    public double MeterSnapM { get; set; } = 1.0;
    /// <summary>배수관에서 이보다 멀리(m) 붙은 계량기 · 누수지점은 수를 알린다. 근거 없음 — 내 판단.</summary>
    public double FarWarnM { get; set; } = 50;

    /// <summary>소블록 급수전 수 범위. 근거: 핸드북 5.2 표(5.5.4 표 5.4) «500~1,500전».</summary>
    public double MinMeters { get; set; } = 500;
    public double MaxMeters { get; set; } = 1500;
    /// <summary>소블록 공급량 범위(㎥/일). 근거: 핸드북 5.2 표 «700~3,500 ㎥/일».</summary>
    public double MinSupplyM3PerDay { get; set; } = 700;
    public double MaxSupplyM3PerDay { get; set; } = 3500;
    /// <summary>블록 안 표고차 한도(m). 근거: 핸드북 5.2 표 «20~30 m 이내» · 5.1 «25~30 m» — 위 끝 30 을 씀(내 판단).</summary>
    public double MaxElevDiffM { get; set; } = 30;
    /// <summary>소블록 평가 «블록의 크기» 기준. 근거: 핸드북 5.3 «배수관 연장 2.5-3.0 ㎞ 또는 500~700개 수도계량기».</summary>
    public double SizeMainKmLo { get; set; } = 2.5;
    public double SizeMainKmHi { get; set; } = 3.0;
    public double SizeMetersLo { get; set; } = 500;
    public double SizeMetersHi { get; set; } = 700;
}

/// <summary>
/// 구역 묶기 결과 — 관 · 점마다 구역 번호(−1 = 구역 밖) · 급수관 · 계량기 · 누수지점이 붙은 배수관 · 배수관마다 붙은 급수전 수 · 급수관 연장 · 누수 건수 · 알림.
/// 배열의 번호는 넣은 목록(Pipes · Points)의 차례와 같다.
/// </summary>
public sealed class DiagSet
{
    internal DiagSet(IReadOnlyList<DiagZone> zones, IReadOnlyList<DiagPipe> pipes, IReadOnlyList<DiagPoint> points, DiagZoneOptions o)
    {
        Zones = zones; Pipes = pipes; Points = points; Options = o;
        PipeZone = Filled(pipes.Count, -1); PointZone = Filled(points.Count, -1);
        PipeLength = new double[pipes.Count]; ServiceMain = Filled(pipes.Count, -1);
        PointPipe = Filled(points.Count, -1); PointDist = new double[points.Count]; Array.Fill(PointDist, double.NaN);
        Conns = new int[pipes.Count]; ServiceM = new double[pipes.Count]; LeakCount = new int[pipes.Count];
    }

    private static int[] Filled(int n, int v) { var a = new int[n]; Array.Fill(a, v); return a; }

    public IReadOnlyList<DiagZone> Zones { get; }
    public IReadOnlyList<DiagPipe> Pipes { get; }
    public IReadOnlyList<DiagPoint> Points { get; }
    public DiagZoneOptions Options { get; }
    /// <summary>구역마다 다듬은 고리(겹친 점 · 닫는 점을 뺌) — 못 쓰는 고리(점 3개 미만 · 넓이 0)는 빈 목록.</summary>
    public List<List<P2>> Rings { get; } = new();
    /// <summary>관 → 구역 번호(길이가 가장 많이 걸친 구역 · −1 = 구역 밖).</summary>
    public int[] PipeZone { get; }
    /// <summary>점 → 구역 번호(안에 든 첫 구역 · −1 = 구역 밖).</summary>
    public int[] PointZone { get; }
    /// <summary>관 길이(m).</summary>
    public double[] PipeLength { get; }
    /// <summary>급수관 → 붙은 배수관 번호(−1 = 못 붙임 · 배수관은 −1).</summary>
    public int[] ServiceMain { get; }
    /// <summary>계량기 · 누수지점 → 붙은 배수관 번호(−1 = 못 붙임 · 다른 점은 −1) · 그 배수관까지 곧은 거리(m · 없으면 NaN).</summary>
    public int[] PointPipe { get; }
    public double[] PointDist { get; }
    /// <summary>배수관마다 붙은 계량기(급수전) 수 · 급수관 연장(m) · 누수지점 수(급수관은 0).</summary>
    public int[] Conns { get; }
    public double[] ServiceM { get; }
    public int[] LeakCount { get; }

    /// <summary>
    /// ★[중간 점검 1209] <see cref="LeakCount"/> 는 모든 해의 누수지점을 세는데 파손율은 «최근 BreakYears 년»으로 나눠 사고이력이 길면 파손율이 부풀었다 →
    /// 누수지점 속성의 연도(칸 이름에 연도 · 년도 · YEAR · 일자 · 날짜 · DATE 가 든 것의 첫 4자리 연도)가 fromYear ~ toYear 안인 것만 배수관마다 센다.
    /// 연도를 못 읽는 지점은 «그 기간 것으로 봄»(센다) — 그 수를 noYear 로 돌려주니 부르는 쪽이 알림에 남길 것(부르는 쪽: 분석 연도 − BreakYears + 1 ~ 분석 연도).
    /// </summary>
    public int[] LeakCountInYears(int fromYear, int toYear, out int noYear)
    {
        var res = new int[Pipes.Count];
        noYear = 0;
        for (int k = 0; k < Points.Count; k++)
        {
            if (Points[k].Kind != DiagKind.Leak || PointPipe[k] < 0) continue;
            int? y = LeakYear(Points[k].Props);
            if (y is null) noYear++;
            else if (y < fromYear || y > toYear) continue;
            res[PointPipe[k]]++;
        }
        return res;
    }

    /// <summary>기간 안 누수지점 수를 구역마다(PointZone 번호) — 연도 없는 지점은 기간 안으로 셈(<see cref="LeakCountInYears"/> 와 같은 규칙).</summary>
    public int[] LeakZoneCountInYears(int fromYear, int toYear, int zoneCount)
    {
        var res = new int[Math.Max(0, zoneCount)];
        for (int k = 0; k < Points.Count; k++)
        {
            if (Points[k].Kind != DiagKind.Leak || PointZone[k] < 0 || PointZone[k] >= res.Length) continue;
            int? y = LeakYear(Points[k].Props);
            if (y is int yy && (yy < fromYear || yy > toYear)) continue;
            res[PointZone[k]]++;
        }
        return res;
    }

    /// <summary>누수지점 연도 가운데 가장 늦은 해(못 읽으면 null) — 기간의 끝 해(«올해»로 자르면 해가 바뀐 1월에 자료의 마지막 해가 빠졌다 · 독립 검토 4).</summary>
    public int? LeakLatestYear()
    {
        int? best = null;
        for (int k = 0; k < Points.Count; k++)
            if (Points[k].Kind == DiagKind.Leak && LeakYear(Points[k].Props) is int y && (best is null || y > best)) best = y;
        return best;
    }

    /// <summary>
    /// ★[중간 점검 1209 독립 검토 1 · 2 · 3] 누수지점의 사고 연도 — 점수평가 · 구역 점수 · 손익분기가 모두 이 규칙(전에는 둘이 서로 달랐다).
    /// 칸: 이름에 연도 · 년도 · YEAR · 일자 · 날짜 · DATE · DAT · YMD 가 든 것. 발생 · 누수 · 사고 · 파손 · 보수 · LEK · LEAK · ACC · BRK 가 든 칸을 먼저 보고,
    ///     설치 · 부설 · 준공 · 등록 · 입력 · 수정 · 갱신 · 변경 · UPD · REG · INST · CRT 가 든 칸(사고 날이 아님)은 뺀다.
    /// 값: 처음 나오는 숫자 덩어리(4자리 이상)의 앞 4자리 — «2015» · «2015-04-02» · «20150402»(DBF 날짜 칸) · «２０１５년»(전각). 1900 ~ 2200 만.
    /// </summary>
    public static int? LeakYear(Dictionary<string, string>? props)
    {
        if (props == null) return null;
        static bool Has(string k, params string[] w) => w.Any(x => k.Contains(x, StringComparison.Ordinal));
        int? first = null, other = null;
        foreach (var (k0, v) in props)
        {
            string k = k0.ToUpperInvariant();
            if (!Has(k, "연도", "년도", "YEAR", "일자", "날짜", "DATE", "DAT", "YMD")) continue;
            if (Has(k, "설치", "부설", "준공", "등록", "입력", "수정", "갱신", "변경", "UPD", "REG", "INST", "CRT")) continue;
            if (YearIn(v) is not int y) continue;
            if (Has(k, "발생", "누수", "사고", "파손", "보수", "LEK", "LEAK", "ACC", "BRK")) { first ??= y; }
            else other ??= y;
        }
        return first ?? other;
    }

    private static int? YearIn(string? v)
    {
        if (string.IsNullOrEmpty(v)) return null;
        string t = v.Normalize(System.Text.NormalizationForm.FormKC);      // 전각 숫자 → 반각
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] is < '0' or > '9') continue;
            int j = i; while (j < t.Length && t[j] is >= '0' and <= '9') j++;
            if (j - i >= 4)
            {
                int y = (t[i] - '0') * 1000 + (t[i + 1] - '0') * 100 + (t[i + 2] - '0') * 10 + (t[i + 3] - '0');
                if (y is >= 1900 and <= 2200) return y;
            }
            i = j;
        }
        return null;
    }
    public List<DiagIssue> Issues { get; } = new();

    /// <summary>그 자리가 든 첫 구역 번호(−1 = 구역 밖).</summary>
    public int ZoneOf(P2 p)
    {
        for (int z = 0; z < Rings.Count; z++) if (Rings[z].Count >= 3 && DiagGeom.Inside(p, Rings[z])) return z;
        return -1;
    }
}

/// <summary>구역 하나의 현황 — 연장(m) · 관재질 · 10년 단위 연도 · 구경별 배수관 연장 · 급수전 · 사고 · 민원 · 표고 · 배수관 고리 수.</summary>
public sealed class DiagZoneStats
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    /// <summary>배수관 · 급수관 연장(m — 구역에 든 관의 온 길이) · 관 수.</summary>
    public double MainM { get; set; }
    public double ServiceM { get; set; }
    public int MainPipes { get; set; }
    public int ServicePipes { get; set; }
    /// <summary>배수관 연장(m) — 관재질별(빈 글 = 모름) · 10년 단위 설치 연도별(1990 = 1990~1999 · 0 = 모름) · 구경별(mm).</summary>
    public SortedDictionary<string, double> MainByMat { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<int, double> MainByDecade { get; } = new();
    public SortedDictionary<double, double> MainByDia { get; } = new();
    /// <summary>급수전(계량기) 수 · 사고(누수지점) 수 · 수압민원 · 수질민원 · 유량계 · 제수밸브 수.</summary>
    public int Meters { get; set; }
    public int Leaks { get; set; }
    public int PressureComplaints { get; set; }
    public int QualityComplaints { get; set; }
    public int Flows { get; set; }
    public int Valves { get; set; }
    public int Complaints => PressureComplaints + QualityComplaints;
    /// <summary>사고 건수 ÷ 배수관 km(배수관이 없으면 null).</summary>
    public double? LeaksPerKm => MainM > 0 ? Leaks / (MainM / 1000) : null;
    /// <summary>종류마다 점 수(DiagKind 밖의 종류도).</summary>
    public Dictionary<string, int> PointsByKind { get; } = new(StringComparer.Ordinal);
    /// <summary>표고(m) — 계량기 자리 + 배수관 꼭짓점에서 잰 최저 · 최고 · 평균(평균은 계량기 표고가 있으면 계량기만 — 핸드북 5.5 «급수전 평균표고»). 표고 함수가 없거나 못 읽으면 null.</summary>
    public double? ElevMin { get; set; }
    public double? ElevMax { get; set; }
    public double? ElevMean { get; set; }
    public double? ElevDiff => ElevMin is double a && ElevMax is double b ? b - a : null;
    /// <summary>표고를 읽은 점 수 · 못 읽은 점 수.</summary>
    public int ElevSamples { get; set; }
    public int ElevMissing { get; set; }
    /// <summary>배수관 고리 수(독립 순환 = 관 − 절점 + 덩어리 · 끝점이 NodeTolM 안이면 같은 절점). 0 = 수지상. 연결부위가 안 나뉜 관(T 자)은 고리를 덜 센다.</summary>
    public int Loops { get; set; }
}

/// <summary>판정 — 맞음 · 안 맞음 · 자료 없음.</summary>
public enum DiagVerdict { Ok, Bad, NoData }

/// <summary>블록 적정성 한 줄(핸드북 5.2) — 구분 · 점검 항목 · 기준 · 이 구역 값 · 판정 · 근거.</summary>
public sealed record DiagCheck(string Group, string Item, string Criterion, string Value, DiagVerdict Verdict, string Basis);

/// <summary>소블록 평가 한 줄(핸드북 5.3) — 항목 · 배점 · 점수(null = 자료 없음) · 이 구역 값 · 근거.</summary>
public sealed record DiagScore(string Item, int Max, int? Score, string Value, string Basis);

/// <summary>평가에 더 넣을 값 — 모두 null 이면 «자료 없음». Manual = 사람이 넣는 항목의 점수(항목 이름 → 점수 · 계산한 항목도 덮어씀).</summary>
public sealed class DiagScoreInput
{
    /// <summary>공급량(유입유량 ㎥/일) — 5.2 공급량 판정.</summary>
    public double? SupplyM3PerDay { get; set; }
    /// <summary>유수율(%) — 5.3 «유수율 실적»(DiagLeakZone.RevenueRatioPct).</summary>
    public double? RevenueRatioPct { get; set; }
    /// <summary>블록 안 수압 편차(kPa · 해석 결과의 최고 − 최저) — 5.3 «블록 내의 수압».</summary>
    public double? PressureSpreadKpa { get; set; }
    /// <summary>블록 안팎 정체부 개소 — 5.3.</summary>
    public int? StagnantSpots { get; set; }
    /// <summary>누수지점 자료가 덮는 기간(년) — 5.3 «누수 발생»(년 · 10 km 당 건수).</summary>
    public double? LeakYears { get; set; }
    /// <summary>★[중간 점검 1209] 그 기간 안의 누수지점 수(없으면 모든 해의 수 — 옛 동작).</summary>
    public int? LeakCount { get; set; }
    public Dictionary<string, int> Manual { get; } = new(StringComparer.Ordinal);
}

/// <summary>구역 하나의 평가 — 블록 적정성(5.2) 줄들 · 소블록 100점 평가(5.3) 줄들 · 합계 · 등급.</summary>
public sealed class DiagEval
{
    public string Zone { get; init; } = "";
    public List<DiagCheck> Checks { get; } = new();
    public List<DiagScore> Scores { get; } = new();
    /// <summary>점수를 낸 항목의 합 · 그 배점의 합 · 자료 없는 항목 수.</summary>
    public int KnownScore => Scores.Where(x => x.Score != null).Sum(x => x.Score!.Value);
    public int KnownMax => Scores.Where(x => x.Score != null).Sum(x => x.Max);
    public int Missing => Scores.Count(x => x.Score == null);
    /// <summary>합계(100점) — 자료 없는 항목이 있으면 null.</summary>
    public int? Total => Missing == 0 ? KnownScore : null;
    /// <summary>판정 등급(우수 · 양호 · 보통 · 불량 · 심각) — 합계가 없으면 «자료 없음».</summary>
    public string Grade => Total is int t ? DiagZones.Grade(t) : "자료 없음";
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_관망진단_R2 4장 ② 구역분할] 관 · 점을 구역(블록)으로 묶고 구역마다 현황을 세고 블록 적정성(핸드북 5.2) · 소블록 평가(핸드북 5.3)를 낸다 — 순수 계산.
/// 근거: Dr.Pipe 설명서 36~40쪽(블록분할 · 진단구역분할) · 녹화 2장(«소블록정보» 창) · 핸드북 5.2 · 5.3.
/// </summary>
public static class DiagZones
{
    /// <summary>소블록 평가(핸드북 5.3) 항목 이름 — 차례대로. DiagScoreInput.Manual 의 열쇠.</summary>
    public static readonly string[] ScoreItems =
    {
        "블록의 크기", "블록의 구성상태", "블록 내의 수압", "블록 내외의 정체부", "블록내의 누수량 측정시설",
        "누수량 측정관리", "누수 발생", "녹물 발생", "관의 스케일 부착", "유수율 실적",
    };
    private static readonly int[] ScoreMax = { 5, 10, 10, 5, 10, 10, 10, 10, 10, 20 };

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// 관 · 점을 구역에 묶고(관 = 길이가 가장 많이 걸친 구역 · 점 = 안에 든 첫 구역 · 없으면 −1), 같은 구역 안에서 급수관 · 계량기 · 누수지점을 가장 가까운 배수관에 붙인다.
    ///   · 급수관 → 양 끝 가운데 배수관에 더 가까운 끝의 배수관 · 계량기 → 급수관 끝(MeterSnapM 안)이면 그 급수관의 배수관, 아니면 가장 가까운 배수관 · 누수지점 → 가장 가까운 배수관.
    ///     (붙이는 규칙은 원문에 없음 — 내 판단. 구역 밖(−1)의 것은 구역 밖 배수관에만 붙는다.)
    ///   · 알림: 안 닫힌 고리(OPEN) · 겹침(OVERLAP) · 같은 경계 두 번(SAME) · 못 쓰는 고리(BAD) · 셈(NOTE).
    /// </summary>
    public static DiagSet Build(IReadOnlyList<DiagZone> zones, IReadOnlyList<DiagPipe> pipes, IReadOnlyList<DiagPoint> points, DiagZoneOptions? o = null)
    {
        o ??= new DiagZoneOptions();
        var s = new DiagSet(zones, pipes, points, o);
        // 1) 고리 다듬기
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int z = 0; z < zones.Count; z++)
        {
            var src = zones[z].Ring ?? new List<P2>();
            var r = new List<P2>();
            foreach (var p in src) if (double.IsFinite(p.X) && double.IsFinite(p.Y) && (r.Count == 0 || DiagGeom.Dist(r[^1], p) > 1e-9)) r.Add(p);
            double gap = r.Count >= 2 ? DiagGeom.Dist(r[0], r[^1]) : 0;
            if (r.Count >= 2 && gap <= 1e-9) { r.RemoveAt(r.Count - 1); gap = 0; }
            string nm = zones[z].Name ?? "";
            if (r.Count < 3 || DiagGeom.Area(r) <= 1e-9)
            {
                s.Rings.Add(new List<P2>());
                s.Issues.Add(new("BAD", z, -1, r.Count > 0 ? r[0] : null, $"«{nm}» 경계가 고리가 아님(점 {r.Count}개 · 넓이 0) — 이 구역은 뺌"));
                continue;
            }
            s.Rings.Add(r);
            if (gap > o.OpenGapM) s.Issues.Add(new("OPEN", z, -1, r[^1], $"«{nm}» 경계가 안 닫힘(양 끝 {gap.ToString("0.##", Inv)} m) — 닫아서 봄"));
            if (!names.Add(nm)) s.Issues.Add(new("NOTE", z, -1, r[0], $"구역 이름 «{nm}» 이 겹침 — 이름으로 찾는 값(유입유량 등)이 섞일 수 있음"));
        }
        var boxes = s.Rings.Select(r => r.Count > 0 ? DiagGeom.Box(r) : (0d, 0d, -1d, -1d)).ToList();
        bool Valid(int z) => s.Rings[z].Count >= 3;
        // 2) 겹침 · 같은 경계
        double tol = Math.Max(0, o.OverlapTolM);
        for (int i = 0; i < zones.Count; i++)
            for (int j = i + 1; j < zones.Count; j++)
            {
                if (!Valid(i) || !Valid(j) || !DiagGeom.Hit(boxes[i], boxes[j], tol)) continue;
                var ri = s.Rings[i]; var rj = s.Rings[j];
                string a = zones[i].Name, b = zones[j].Name;
                if (ri.All(p => DiagGeom.RingDist(p, rj) <= tol) && rj.All(p => DiagGeom.RingDist(p, ri) <= tol))
                {
                    s.Issues.Add(new("SAME", i, j, ri[0], $"«{a}» · «{b}» 경계가 같음(두 번 그려짐)"));
                    continue;
                }
                P2? at = Deep(rj, ri, tol) ?? Deep(ri, rj, tol);
                if (at != null) s.Issues.Add(new("OVERLAP", i, j, at, $"«{a}» · «{b}» 구역이 겹침"));
            }
        // 3) 관 → 구역(길이가 가장 많이 걸친 구역)
        int onePoint = 0;
        for (int k = 0; k < pipes.Count; k++)
        {
            var pts = pipes[k].Pts ?? new List<P2>();
            s.PipeLength[k] = DiagGeom.Length(pts);
            if (pts.Count < 2) { onePoint++; continue; }
            var box = DiagGeom.Box(pts);
            int best = -1; double bl = 1e-9;
            for (int z = 0; z < zones.Count; z++)
            {
                if (!Valid(z) || !DiagGeom.Hit(box, boxes[z], 0)) continue;
                double len = DiagGeom.InsidePieces(pts, false, s.Rings[z]).Sum(q => DiagGeom.Dist(q.A, q.B));
                if (len > bl) { bl = len; best = z; }
            }
            s.PipeZone[k] = best;
        }
        // 4) 점 → 구역(안에 든 첫 구역)
        for (int k = 0; k < points.Count; k++)
        {
            var p = points[k].At;
            for (int z = 0; z < zones.Count; z++)
                if (Valid(z) && p.X >= boxes[z].Item1 && p.X <= boxes[z].Item3 && p.Y >= boxes[z].Item2 && p.Y <= boxes[z].Item4 && DiagGeom.Inside(p, s.Rings[z])) { s.PointZone[k] = z; break; }
        }
        // 5) 같은 구역 안에서 가장 가까운 배수관에 붙이기
        var mains = Enumerable.Range(0, pipes.Count).Where(k => !pipes[k].Service && (pipes[k].Pts?.Count ?? 0) >= 2).ToList();
        var idx = new SegIndex(pipes, mains);
        var mainCount = new Dictionary<int, int>();
        foreach (int k in mains) mainCount[s.PipeZone[k]] = mainCount.TryGetValue(s.PipeZone[k], out int c) ? c + 1 : 1;
        (int Pipe, double D) NearestMain(P2 p, int zone) => mainCount.ContainsKey(zone) ? idx.Nearest(p, k => s.PipeZone[k] == zone) : (-1, double.PositiveInfinity);
        int lostSvc = 0;
        var svcEnds = new Dictionary<(long, long), List<(int Pipe, P2 At)>>();
        double cell = Math.Max(1e-6, o.MeterSnapM);
        (long, long) Key(P2 p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell));
        for (int k = 0; k < pipes.Count; k++)
        {
            if (!pipes[k].Service || (pipes[k].Pts?.Count ?? 0) < 2) continue;
            var pts = pipes[k].Pts!;
            var (m1, d1) = NearestMain(pts[0], s.PipeZone[k]);
            var (m2, d2) = NearestMain(pts[^1], s.PipeZone[k]);
            int m = d1 <= d2 ? m1 : m2;
            if (m < 0) { lostSvc++; continue; }
            s.ServiceMain[k] = m;
            s.ServiceM[m] += s.PipeLength[k];
            foreach (var e in new[] { pts[0], pts[^1] }) (svcEnds.TryGetValue(Key(e), out var l) ? l : svcEnds[Key(e)] = new()).Add((k, e));
        }
        int lostMeter = 0, lostLeak = 0, farMeter = 0, farLeak = 0;
        for (int k = 0; k < points.Count; k++)
        {
            string kind = points[k].Kind ?? "";
            if (kind != DiagKind.Meter && kind != DiagKind.Leak) continue;
            var p = points[k].At;
            int zone = s.PointZone[k], m = -1;
            bool bySvc = false;
            if (kind == DiagKind.Meter)
            {
                // 급수관 끝에 달린 계량기 → 그 급수관이 붙은 배수관(같은 구역일 때)
                var (kx, ky) = Key(p);
                double bd = o.MeterSnapM;
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (svcEnds.TryGetValue((kx + dx, ky + dy), out var l))
                            foreach (var (sp, at) in l)
                            {
                                double d = DiagGeom.Dist(p, at);
                                int sm = s.ServiceMain[sp];
                                if (d <= bd && sm >= 0 && s.PipeZone[sm] == zone) { bd = d; m = sm; bySvc = true; }
                            }
            }
            double dist;
            if (m < 0) (m, dist) = NearestMain(p, zone);
            else dist = DiagGeom.LineDist(p, pipes[m].Pts);
            if (m < 0) { if (kind == DiagKind.Meter) lostMeter++; else lostLeak++; continue; }
            s.PointPipe[k] = m; s.PointDist[k] = dist;
            if (kind == DiagKind.Meter) { s.Conns[m]++; if (!bySvc && dist > o.FarWarnM) farMeter++; }
            else { s.LeakCount[m]++; if (dist > o.FarWarnM) farLeak++; }
        }
        // 6) 셈 알림
        int outPipes = s.PipeZone.Count(z => z < 0), outPoints = s.PointZone.Count(z => z < 0);
        if (outPipes + outPoints > 0)
            s.Issues.Add(new("NOTE", -1, -1, null, $"구역 밖 관 {outPipes}개({Enumerable.Range(0, pipes.Count).Where(k => s.PipeZone[k] < 0).Sum(k => s.PipeLength[k]).ToString("N0", Inv)} m) · 점 {outPoints}개"));
        if (onePoint > 0) s.Issues.Add(new("NOTE", -1, -1, null, $"점이 하나뿐인 관 {onePoint}개 — 구역에 안 넣음"));
        if (lostSvc + lostMeter + lostLeak > 0)
            s.Issues.Add(new("NOTE", -1, -1, null, $"같은 구역에 배수관이 없어 못 붙인 급수관 {lostSvc}개 · 계량기 {lostMeter}개 · 누수지점 {lostLeak}개 — 배경 · 파열누수 배분에서 빠짐"));
        if (farMeter + farLeak > 0)
            s.Issues.Add(new("NOTE", -1, -1, null, $"배수관에서 {o.FarWarnM.ToString("0.#", Inv)} m 넘게 떨어져 붙은 계량기 {farMeter}개 · 누수지점 {farLeak}개 — 자리 확인"));
        return s;
    }

    /// <summary>선 line(닫힌 고리)이 고리 ring 안으로 경계에서 tol 넘게 들어간 곳의 자리 — 없으면 null.</summary>
    private static P2? Deep(List<P2> line, List<P2> ring, double tol)
    {
        foreach (var (a, b) in DiagGeom.InsidePieces(line, true, ring))
        {
            var mid = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            if (DiagGeom.RingDist(mid, ring) > tol) return mid;
        }
        return null;
    }

    /// <summary>
    /// 구역마다 현황(구역 차례 그대로 · 못 쓰는 고리의 구역도 빈 현황으로). elevAt = 자리 → 표고(m · 못 읽으면 null) — 표고는 계량기 자리와 배수관 꼭짓점에서 잰다(내 판단).
    /// 연장은 그 구역에 묶인 관의 온 길이다(경계를 넘는 관도 한 구역에 통째로 — 구역 합 = 전체).
    /// </summary>
    public static List<DiagZoneStats> Stats(DiagSet set, Func<P2, double?>? elevAt = null)
    {
        var res = new List<DiagZoneStats>();
        for (int z = 0; z < set.Zones.Count; z++)
        {
            var st = new DiagZoneStats { Index = z, Name = set.Zones[z].Name ?? "" };
            var mains = new List<int>();
            for (int k = 0; k < set.Pipes.Count; k++)
            {
                if (set.PipeZone[k] != z) continue;
                var p = set.Pipes[k];
                double len = set.PipeLength[k];
                if (p.Service) { st.ServiceM += len; st.ServicePipes++; continue; }
                mains.Add(k);
                st.MainM += len; st.MainPipes++;
                Add(st.MainByMat, (p.Mat ?? "").Trim(), len);
                Add(st.MainByDecade, p.Year > 0 ? p.Year / 10 * 10 : 0, len);
                Add(st.MainByDia, p.DiaMm, len);
            }
            var meterElev = new List<double>();
            var allElev = new List<double>();
            for (int k = 0; k < set.Points.Count; k++)
            {
                if (set.PointZone[k] != z) continue;
                string kind = set.Points[k].Kind ?? "";
                st.PointsByKind[kind] = st.PointsByKind.TryGetValue(kind, out int c) ? c + 1 : 1;
                switch (kind)
                {
                    case DiagKind.Meter:
                        st.Meters++;
                        if (elevAt != null) Sample(st, elevAt(set.Points[k].At), meterElev, allElev);
                        break;
                    case DiagKind.Leak: st.Leaks++; break;
                    case DiagKind.Cp: st.PressureComplaints++; break;
                    case DiagKind.Cq: st.QualityComplaints++; break;
                    case DiagKind.Flow: st.Flows++; break;
                    case DiagKind.Valve: st.Valves++; break;
                }
            }
            if (elevAt != null) foreach (int k in mains) foreach (var v in set.Pipes[k].Pts) Sample(st, elevAt(v), null, allElev);
            if (allElev.Count > 0) { st.ElevMin = allElev.Min(); st.ElevMax = allElev.Max(); st.ElevMean = (meterElev.Count > 0 ? meterElev : allElev).Average(); }
            st.Loops = Loops(set, mains);
            res.Add(st);
        }
        return res;
    }

    private static void Add<TK>(SortedDictionary<TK, double> d, TK k, double v) where TK : notnull => d[k] = (d.TryGetValue(k, out double o) ? o : 0) + v;

    private static void Sample(DiagZoneStats st, double? e, List<double>? meters, List<double> all)
    {
        if (e is double v && double.IsFinite(v)) { st.ElevSamples++; all.Add(v); meters?.Add(v); }
        else st.ElevMissing++;
    }

    /// <summary>배수관 고리 수 = 관 − 절점 + 덩어리(끝점이 NodeTolM 안이면 같은 절점).</summary>
    private static int Loops(DiagSet set, List<int> mains)
    {
        if (mains.Count == 0) return 0;
        double tol = Math.Max(1e-9, set.Options.NodeTolM);
        var pts = new List<P2>();
        var cells = new Dictionary<(long, long), List<int>>();
        var parent = new List<int>();
        int NodeAt(P2 p)
        {
            long cx = (long)Math.Floor(p.X / tol), cy = (long)Math.Floor(p.Y / tol);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var l)) foreach (int i in l) if (DiagGeom.Dist(pts[i], p) <= tol) return i;
            pts.Add(p); parent.Add(parent.Count);
            (cells.TryGetValue((cx, cy), out var l2) ? l2 : cells[(cx, cy)] = new()).Add(pts.Count - 1);
            return pts.Count - 1;
        }
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        foreach (int k in mains)
        {
            var q = set.Pipes[k].Pts;
            int a = Find(NodeAt(q[0])), b = Find(NodeAt(q[^1]));
            if (a != b) parent[a] = b;
        }
        int comps = Enumerable.Range(0, pts.Count).Count(i => Find(i) == i);
        return mains.Count - pts.Count + comps;
    }

    /// <summary>판정 등급 — 90점 이상 우수 · 80~89 양호 · 70~79 보통 · 60~69 불량 · 59 이하 심각(핸드북 5.3).</summary>
    public static string Grade(int score) => score >= 90 ? "우수" : score >= 80 ? "양호" : score >= 70 ? "보통" : score >= 60 ? "불량" : "심각";

    /// <summary>
    /// 블록 적정성(핸드북 5.2 표)과 소블록 100점 평가(핸드북 5.3) — 이 자료와 input 으로 채울 수 있는 항목만 계산하고 나머지는 «자료 없음».
    /// input.Manual 에 항목 이름(ScoreItems)으로 점수를 넣으면 그 점수를 쓴다(계산한 항목도 덮어씀 · 0 ~ 배점 밖이면 알림 후 무시).
    /// </summary>
    public static DiagEval Evaluate(DiagZoneStats s, DiagScoreInput? input = null, DiagZoneOptions? o = null)
    {
        o ??= new DiagZoneOptions();
        input ??= new DiagScoreInput();
        var ev = new DiagEval { Zone = s.Name };
        string N(double v, string f = "N0") => v.ToString(f, Inv);
        const string H52 = "핸드북 5.2 표(5.5.4 표 5.4)";
        // ── 블록 적정성(5.2)
        bool meterOk = s.Meters >= o.MinMeters && s.Meters <= o.MaxMeters;
        ev.Checks.Add(new("블록분할", "급수전 수", $"{N(o.MinMeters)}~{N(o.MaxMeters)}전", $"{N(s.Meters)}전", meterOk ? DiagVerdict.Ok : DiagVerdict.Bad, H52));
        ev.Checks.Add(input.SupplyM3PerDay is double sup
            ? new("블록분할", "공급량", $"{N(o.MinSupplyM3PerDay)}~{N(o.MaxSupplyM3PerDay)} ㎥/일", $"{N(sup, "N1")} ㎥/일", sup >= o.MinSupplyM3PerDay && sup <= o.MaxSupplyM3PerDay ? DiagVerdict.Ok : DiagVerdict.Bad, H52)
            : new("블록분할", "공급량", $"{N(o.MinSupplyM3PerDay)}~{N(o.MaxSupplyM3PerDay)} ㎥/일", "자료 없음(유입유량)", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("블록분할", "고립 · 유입지점 1개 + 비상유입점", "고립 · 유입 1 + 비상 1 이상", "자료 없음(경계밸브 개폐)", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("블록분할", "배수본관에서 급수관 분기", "원칙적 불허", "자료 없음", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("블록분할", "대수용가 배수본관 직결", "수압을 급히 떨어뜨리는 대수용가는 직결", "자료 없음", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("유량감시", "블록 유량계", "유입점 유량계 있음", $"유량계 {s.Flows}개", s.Flows > 0 ? DiagVerdict.Ok : DiagVerdict.Bad, H52 + " · 핸드북 5.7 표 5.7"));
        ev.Checks.Add(new("유량감시", "대 → 중 → 소 계층화 · 종속 최소", "계층화", "자료 없음", DiagVerdict.NoData, H52));
        ev.Checks.Add(s.ElevDiff is double ed
            ? new("수압관리", "표고차", $"{N(o.MaxElevDiffM, "0.#")} m 이내", $"{N(ed, "0.0")} m", ed <= o.MaxElevDiffM ? DiagVerdict.Ok : DiagVerdict.Bad, H52 + " «20~30 m» · 5.1 «25~30 m» — 위 끝을 씀(내 판단)")
            : new("수압관리", "표고차", $"{N(o.MaxElevDiffM, "0.#")} m 이내", "자료 없음(표고)", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("수압관리", "수압 계측(유입점 · 평균수압지점 · 임계지점)", "계측 시설 있음", "자료 없음", DiagVerdict.NoData, H52));
        ev.Checks.Add(new("운영관리", "공기 · 이토 · 제수밸브 배치 · 관말 정체수", "배치 적정", $"제수밸브 {s.Valves}개(판정 자료 없음)", DiagVerdict.NoData, H52));

        // ── 소블록 100점 평가(5.3)
        const string H53 = "핸드북 5.3(환경부고시 제2007-12호)";
        var sc = new (int? Score, string Value, string Basis)[ScoreItems.Length];
        // 1 블록의 크기 — 배수관 연장 또는 계량기 수, 둘 중 기준에 가까운 쪽(«또는» — 내 판단) · 벗어난 정도 = 가까운 기준 끝에서의 비율(내 판단)
        if (s.MainM > 0 || s.Meters > 0)
        {
            static double Dev(double v, double lo, double hi) => v < lo ? (lo - v) / lo : v > hi ? (v - hi) / hi : 0;
            double dev = Math.Min(s.MainM > 0 ? Dev(s.MainM / 1000, o.SizeMainKmLo, o.SizeMainKmHi) : double.PositiveInfinity,
                                  s.Meters > 0 ? Dev(s.Meters, o.SizeMetersLo, o.SizeMetersHi) : double.PositiveInfinity);
            int p = dev <= 0 ? 5 : dev <= 0.2 + 1e-12 ? 4 : dev <= 0.5 + 1e-12 ? 3 : 2;
            sc[0] = (p, $"배수관 {N(s.MainM / 1000, "0.00")} km · 계량기 {N(s.Meters)}개", H53 + " — 둘 중 기준에 가까운 쪽(내 판단)");
        }
        else sc[0] = (null, "자료 없음(배수관 · 계량기)", H53);
        // 2 구성상태 — 배수관 고리가 있으면 망목상
        sc[1] = s.MainPipes > 0 ? (s.Loops > 0 ? 10 : 8, s.Loops > 0 ? $"망목상(고리 {s.Loops}개)" : "수지상(고리 없음)", H53 + " — 고리 1개 이상 = 망목상(내 판단)") : (null, "자료 없음(배수관)", H53);
        // 3 수압 편차
        sc[2] = input.PressureSpreadKpa is double ps ? (ps <= 200 ? 10 : ps <= 300 ? 9 : 8, $"{N(ps, "0")} kPa", H53) : (null, "자료 없음(해석 결과 수압 편차)", H53);
        // 4 정체부
        sc[3] = input.StagnantSpots is int ss ? (ss <= 0 ? 5 : ss == 1 ? 4 : ss <= 3 ? 3 : ss <= 5 ? 2 : 1, $"{ss}개소", H53) : (null, "자료 없음(정체부 개소)", H53);
        // 5 · 6 누수량 측정시설 · 측정관리 — 사람이 넣음
        sc[4] = (null, "자료 없음(직접 넣을 것)", H53);
        sc[5] = (null, "자료 없음(직접 넣을 것)", H53);
        // 7 누수 발생 — 년 · 10 km 당 건수
        // ★[중간 점검 1209 독립 검토 5] 모든 해의 누수지점(s.Leaks)을 기간으로 나눠 사고이력이 길면 누수율이 부풀었다 → 기간 안 건수(부르는 쪽이 넣음)
        int leaksIn = input.LeakCount ?? s.Leaks;
        if (input.LeakYears is double yrs && yrs > 0 && s.MainM > 0)
        {
            double rate = leaksIn / yrs / (s.MainM / 10000);
            sc[6] = (rate <= 8 ? 10 : rate <= 10 ? 9 : rate <= 12 ? 8 : rate <= 15 ? 7 : 5, $"년 {N(rate, "0.0")}회/10 km(누수지점 {leaksIn}건 · {N(yrs, "0.#")}년)", H53);
        }
        else sc[6] = (null, s.MainM > 0 ? $"자료 없음(누수지점 {s.Leaks}건 — 기간(년) 필요)" : "자료 없음(배수관)", H53);
        // 8 · 9 녹물 · 스케일 — 숫자 경계가 원문에 없음 → 사람이 넣음
        sc[7] = (null, $"자료 없음(수질민원 {s.QualityComplaints}건 — 원문에 건수 경계 없음 · 직접 넣을 것)", H53);
        sc[8] = (null, "자료 없음(직접 넣을 것)", H53);
        // 10 유수율 실적
        sc[9] = input.RevenueRatioPct is double rr ? (rr >= 90 ? 20 : rr >= 85 ? 17 : rr >= 80 ? 15 : rr >= 70 ? 12 : 10, $"{N(rr, "0.0")} %", H53) : (null, "자료 없음(유수율)", H53);
        for (int i = 0; i < ScoreItems.Length; i++)
        {
            var (score, value, basis) = sc[i];
            if (input.Manual.TryGetValue(ScoreItems[i], out int m))
            {
                if (m >= 0 && m <= ScoreMax[i]) { score = m; basis = "직접 넣음"; }
                else ev.Warnings.Add($"«{ScoreItems[i]}» 직접 넣은 점수 {m} 이 0~{ScoreMax[i]} 밖 — 무시");
            }
            ev.Scores.Add(new DiagScore(ScoreItems[i], ScoreMax[i], score, value, basis));
        }
        foreach (string k in input.Manual.Keys) if (Array.IndexOf(ScoreItems, k) < 0) ev.Warnings.Add($"모르는 평가 항목 «{k}» — 무시");
        return ev;
    }

    /// <summary>
    /// 가장 가까운 관 찾기용 칸(조각 → 칸) — 칸 크기 = √(넓이 ÷ 조각 수)(10 m 아래로는 안 줄임 · 근거 없음 — 내 판단).
    /// </summary>
    private sealed class SegIndex
    {
        private readonly List<(int Pipe, P2 A, P2 B)> _segs = new();
        private readonly Dictionary<(int, int), List<int>> _cells = new();
        private readonly double _cell = 1, _x0, _y0;
        private readonly int _nx, _ny;
        private readonly int[] _seen;
        private int _tick;

        public SegIndex(IReadOnlyList<DiagPipe> pipes, IEnumerable<int> which)
        {
            foreach (int k in which)
            {
                var p = pipes[k].Pts;
                for (int i = 0; i + 1 < p.Count; i++) _segs.Add((k, p[i], p[i + 1]));
            }
            _seen = new int[_segs.Count];
            if (_segs.Count == 0) return;
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var (_, a, b) in _segs) { x0 = Math.Min(x0, Math.Min(a.X, b.X)); y0 = Math.Min(y0, Math.Min(a.Y, b.Y)); x1 = Math.Max(x1, Math.Max(a.X, b.X)); y1 = Math.Max(y1, Math.Max(a.Y, b.Y)); }
            double w = Math.Max(x1 - x0, 1), h = Math.Max(y1 - y0, 1);
            _cell = Math.Max(10, Math.Sqrt(w * h / _segs.Count));
            _x0 = x0; _y0 = y0;
            _nx = (int)(w / _cell) + 1; _ny = (int)(h / _cell) + 1;
            for (int i = 0; i < _segs.Count; i++)
            {
                var (_, a, b) = _segs[i];
                int cx0 = Cx(Math.Min(a.X, b.X)), cx1 = Cx(Math.Max(a.X, b.X)), cy0 = Cy(Math.Min(a.Y, b.Y)), cy1 = Cy(Math.Max(a.Y, b.Y));
                for (int x = cx0; x <= cx1; x++)
                    for (int y = cy0; y <= cy1; y++)
                        (_cells.TryGetValue((x, y), out var l) ? l : _cells[(x, y)] = new()).Add(i);
            }
        }

        private int Cx(double x) => (int)Math.Floor((x - _x0) / _cell);
        private int Cy(double y) => (int)Math.Floor((y - _y0) / _cell);

        /// <summary>take 를 만족하는 관 가운데 p 에서 가장 가까운 관 · 거리(없으면 −1 · ∞).</summary>
        public (int Pipe, double D) Nearest(P2 p, Func<int, bool> take)
        {
            if (_segs.Count == 0 || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return (-1, double.PositiveInfinity);
            _tick++;
            int cx = Cx(p.X), cy = Cy(p.Y);
            int rMax = Math.Max(Math.Max(Math.Abs(cx), Math.Abs(cx - (_nx - 1))), Math.Max(Math.Abs(cy), Math.Abs(cy - (_ny - 1))));
            int best = -1; double bd = double.PositiveInfinity;
            void Visit(int x, int y)
            {
                if (!_cells.TryGetValue((x, y), out var l)) return;
                foreach (int i in l)
                {
                    if (_seen[i] == _tick) continue;
                    _seen[i] = _tick;
                    var (k, a, b) = _segs[i];
                    if (!take(k)) continue;
                    double d = DiagGeom.SegDist(p, a, b);
                    if (d < bd) { bd = d; best = k; }
                }
            }
            for (int r = 0; r <= rMax; r++)
            {
                if (r == 0) Visit(cx, cy);
                else
                {
                    int xa = cx - r, xb = cx + r, ya = cy - r, yb = cy + r;
                    for (int x = Math.Max(xa, 0); x <= Math.Min(xb, _nx - 1); x++) { if (ya >= 0 && ya < _ny) Visit(x, ya); if (yb >= 0 && yb < _ny) Visit(x, yb); }
                    for (int y = Math.Max(ya + 1, 0); y <= Math.Min(yb - 1, _ny - 1); y++) { if (xa >= 0 && xa < _nx) Visit(xa, y); if (xb >= 0 && xb < _nx) Visit(xb, y); }
                }
                if (best >= 0 && bd <= r * _cell) break;      // 아직 안 본 칸(고리 r+1 밖)은 r × 칸 넘게 떨어져 있다
            }
            return (best, bd);
        }
    }
}

/// <summary>진단 계산의 평면 도움 함수(좌표 m).</summary>
internal static class DiagGeom
{
    public static double Dist(P2 a, P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static double SegDist(P2 p, P2 a, P2 b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        if (l2 <= 0) return Dist(p, a);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        return Dist(p, new P2(a.X + dx * t, a.Y + dy * t));
    }

    /// <summary>열린 꺾은선까지의 거리.</summary>
    public static double LineDist(P2 p, IReadOnlyList<P2> line)
    {
        double d = line.Count == 1 ? Dist(p, line[0]) : double.PositiveInfinity;
        for (int i = 0; i + 1 < line.Count; i++) d = Math.Min(d, SegDist(p, line[i], line[i + 1]));
        return d;
    }

    /// <summary>닫힌 고리의 경계까지의 거리.</summary>
    public static double RingDist(P2 p, IReadOnlyList<P2> ring)
    {
        double d = double.PositiveInfinity;
        for (int i = 0; i < ring.Count; i++) d = Math.Min(d, SegDist(p, ring[i], ring[(i + 1) % ring.Count]));
        return d;
    }

    /// <summary>점이 고리 안에 드는가 — 반직선 교차 수(경계 위는 어느 쪽으로든 갈 수 있음).</summary>
    public static bool Inside(P2 q, IReadOnlyList<P2> ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i]; var b = ring[j];
            if ((a.Y > q.Y) != (b.Y > q.Y) && q.X < (b.X - a.X) * (q.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    public static double Length(IReadOnlyList<P2> pts)
    {
        double s = 0;
        for (int i = 0; i + 1 < pts.Count; i++) s += Dist(pts[i], pts[i + 1]);
        return s;
    }

    /// <summary>고리 넓이(㎡ · 신발끈 · 양수).</summary>
    public static double Area(IReadOnlyList<P2> ring)
    {
        double s = 0;
        for (int i = 0; i < ring.Count; i++) { var a = ring[i]; var b = ring[(i + 1) % ring.Count]; s += a.X * b.Y - b.X * a.Y; }
        return Math.Abs(s) / 2;
    }

    public static (double, double, double, double) Box(IReadOnlyList<P2> pts)
        => (pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));

    public static bool Hit((double, double, double, double) a, (double, double, double, double) b, double tol)
        => a.Item1 <= b.Item3 + tol && b.Item1 <= a.Item3 + tol && a.Item2 <= b.Item4 + tol && b.Item2 <= a.Item4 + tol;

    /// <summary>
    /// 꺾은선(closed = 닫힌 고리)의 조각 가운데 고리 ring 안에 든 토막들 — 조각을 고리 경계와 만나는 곳에서 끊고, 토막의 가운데 점이 안에 들면 낸다.
    /// 경계와 겹쳐 놓인 토막은 어느 쪽으로든 갈 수 있다.
    /// </summary>
    public static IEnumerable<(P2 A, P2 B)> InsidePieces(IReadOnlyList<P2> line, bool closed, IReadOnlyList<P2> ring)
    {
        int n = line.Count, segs = closed ? n : n - 1;
        for (int k = 0; k < segs; k++)
        {
            P2 a = line[k], b = line[(k + 1) % n];
            double rx = b.X - a.X, ry = b.Y - a.Y, len = Math.Sqrt(rx * rx + ry * ry);
            if (len <= 0) continue;
            var ts = new List<double> { 0, 1 };
            for (int e = 0; e < ring.Count; e++)
            {
                P2 c = ring[e], d = ring[(e + 1) % ring.Count];
                double sx = d.X - c.X, sy = d.Y - c.Y, den = rx * sy - ry * sx;
                if (Math.Abs(den) <= 1e-12 * len * Math.Sqrt(sx * sx + sy * sy)) continue;      // 나란함
                double qx = c.X - a.X, qy = c.Y - a.Y;
                double t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
                if (t > 0 && t < 1 && u >= -1e-12 && u <= 1 + 1e-12) ts.Add(t);
            }
            ts.Sort();
            for (int i = 0; i + 1 < ts.Count; i++)
            {
                double t0 = ts[i], t1 = ts[i + 1];
                if (t1 - t0 < 1e-12) continue;
                double tm = (t0 + t1) / 2;
                if (Inside(new P2(a.X + rx * tm, a.Y + ry * tm), ring)) yield return (new P2(a.X + rx * t0, a.Y + ry * t0), new P2(a.X + rx * t1, a.Y + ry * t1));
            }
        }
    }
}
