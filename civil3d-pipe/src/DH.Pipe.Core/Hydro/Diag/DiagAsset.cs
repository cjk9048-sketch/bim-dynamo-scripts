using System.Globalization;

namespace DH.Pipe.Core.Hydro;

// ★ 관망 진단 ④ 시설진단 — 진단구간 분할 · 관 상태 간접평가(점수평가 · 물리적 모델 · 손익분기) · 관 상태 직접평가.
//   «2021» = 환경부 «상수도 관망진단 매뉴얼»(2021.04) · 쪽 = 본문 쪽(PDF 쪽 − 52).
//   «설명서» = 수공 Dr.Pipe 2.0 사용자 설명서(2011) · 쪽 = 설명서 쪽.
//   표 · 식의 원문과 읽지 못한 곳은 참고자료\_추출텍스트\상수도 관망진단 매뉴얼(2021.04)\요약_관상태평가.md 에 모았다.
//   표 값은 모두 옵션 객체의 처음 값 — 화면에서 바꿀 수 있다. 줄마다 근거(자료 · 쪽)나 «근거 없음 — 내 판단»을 적었다.
//   단위: 길이 m · 구경 mm · 관 두께 mm · 수압 kgf/cm² · 응력 · 강도 kgf/cm² · 돈 원.

// ═══════════════════════════════════════════════ 분류 ═══════════════════════════════════════════════

/// <summary>관종 묶음 — 점수평가 · 직접평가 표가 갈리는 단위(2021 표 2-51 · 3-24~3-29).</summary>
public enum AssetMaterial { Unknown, Steel, CmlDip, CipDip, NonMetal, Grp, Concrete }

/// <summary>관로 계통 — 점수평가의 조건값 · 등급 경계가 다르다. 배수 = 지방상수도(2021 표 2-75 · 2-76) · 송수 = 광역(표 2-53~2-59).</summary>
public enum AssetSystem { Distribution, Transmission }

/// <summary>도로형태(2021 표 2-53 · 2-75 · 98쪽) — 나대지 · 논밭은 이면도로(보도)로 넣는다.</summary>
public enum AssetRoad { Alley, OneLane, TwoLanesPlus, Highway }

/// <summary>되메움 토양 종류(비금속관만 · 2021 표 2-56 · 2-75).</summary>
public enum AssetSoil { Gravel, GravelySoil, OrdinarySoil, Sand }

/// <summary>점수평가 항목 11개(2021 표 2-51 · 2-57 차례).</summary>
public enum AssetItem { Diameter, Age, WaterLi, SoilResistivity, Cathodic, SoilType, Depth, Road, MaxPressure, BreakRate, BranchDensity }

/// <summary>물리적 모델의 관체 — 부식 · 강도 식이 갈리는 단위(설명서 112쪽 표 · 2021 부록5 310쪽).</summary>
public enum AssetBody { None, Cip, Dip, Steel, Plastic }

/// <summary>관재질 글을 묶음으로 바꾸는 곳.</summary>
public static class AssetMaterials
{
    // 근거: 2021 표 2-51(관종 다섯 갈래) · 128쪽 관종 목록 · 93쪽(콘크리트관 · 갱생관은 간접평가 없음) · 부록6 표 이름(CML-DCIP · Unlined-DCIP).
    //   DIP = 무라이닝 덕타일(2021 표 2-55 주2 · 1980~84년) · DCIP = 시멘트모르타르 라이닝 덕타일로 본다.
    //   STS(스테인리스)는 표가 없어 «모름»으로 둔다 — 근거 없음 — 내 판단. PFP · PEP(폴리에틸렌 피복 강관)는 강관 — 내 판단.
    private static readonly Dictionary<string, AssetMaterial> Exact = new(StringComparer.Ordinal)
    {
        ["SP"] = AssetMaterial.Steel, ["STEEL"] = AssetMaterial.Steel, ["GSP"] = AssetMaterial.Steel, ["SPP"] = AssetMaterial.Steel,
        ["SPPW"] = AssetMaterial.Steel, ["PFP"] = AssetMaterial.Steel, ["PEP"] = AssetMaterial.Steel, ["강관"] = AssetMaterial.Steel,
        ["도복장강관"] = AssetMaterial.Steel, ["아연도강관"] = AssetMaterial.Steel,
        ["DCIP"] = AssetMaterial.CmlDip, ["CMLDIP"] = AssetMaterial.CmlDip, ["CMLDCIP"] = AssetMaterial.CmlDip, ["덕타일주철관"] = AssetMaterial.CmlDip,
        ["DIP"] = AssetMaterial.CipDip, ["CIP"] = AssetMaterial.CipDip, ["주철관"] = AssetMaterial.CipDip, ["회주철관"] = AssetMaterial.CipDip,
        ["PE"] = AssetMaterial.NonMetal, ["HDPE"] = AssetMaterial.NonMetal, ["PVC"] = AssetMaterial.NonMetal, ["HIVP"] = AssetMaterial.NonMetal,
        ["PB"] = AssetMaterial.NonMetal, ["폴리에틸렌관"] = AssetMaterial.NonMetal,
        ["GRP"] = AssetMaterial.Grp, ["FRP"] = AssetMaterial.Grp, ["유리섬유복합관"] = AssetMaterial.Grp,
        ["PC"] = AssetMaterial.Concrete, ["PCC"] = AssetMaterial.Concrete, ["PCCP"] = AssetMaterial.Concrete, ["RC"] = AssetMaterial.Concrete,
        ["HUME"] = AssetMaterial.Concrete, ["흄관"] = AssetMaterial.Concrete, ["콘크리트관"] = AssetMaterial.Concrete,
        ["STS"] = AssetMaterial.Unknown,
    };

    /// <summary>관재질 글을 대문자로 · 띄어쓰기와 - _ ( ) 를 빼고 맞춘다.</summary>
    public static string Normalize(string? material)
    {
        if (string.IsNullOrWhiteSpace(material)) return "";
        var s = material.Trim().ToUpperInvariant();
        return new string(s.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_' && c != '(' && c != ')' && c != '.').ToArray());
    }

    /// <summary>관재질 글(SP · DCIP · DIP · CIP · PE · PVC · HI-VP · GRP · PC …) → 관종 묶음.</summary>
    public static AssetMaterial Classify(string? material)
    {
        var s = Normalize(material);
        if (s.Length == 0) return AssetMaterial.Unknown;
        if (Exact.TryGetValue(s, out var m)) return m;
        if (s.Contains("UNLINED") || s.Contains("무라이닝")) return AssetMaterial.CipDip;
        if (s.Contains("CML") || s.Contains("DCIP")) return AssetMaterial.CmlDip;
        if (s.Contains("GRP") || s.Contains("FRP")) return AssetMaterial.Grp;
        if (s.Contains("PCCP") || s.Contains("HUME") || s.Contains("흄") || s.Contains("콘크리트")) return AssetMaterial.Concrete;
        if (s.Contains("PVC") || s.Contains("HIVP") || s.Contains("폴리")) return AssetMaterial.NonMetal;
        if (s.StartsWith("PE", StringComparison.Ordinal)) return AssetMaterial.NonMetal;
        if (s.Contains("강관")) return AssetMaterial.Steel;
        if (s.Contains("주철")) return AssetMaterial.CipDip;
        return AssetMaterial.Unknown;
    }

    /// <summary>물리적 모델의 관체 — CIP · DIP(DCIP 포함) · 강관 · 합성수지관. 콘크리트 · 모르는 관은 None.</summary>
    public static AssetBody Body(string? material)
    {
        var s = Normalize(material);
        switch (Classify(material))
        {
            case AssetMaterial.Steel: return AssetBody.Steel;
            case AssetMaterial.CmlDip: return AssetBody.Dip;
            case AssetMaterial.CipDip:
                // 회주철(CIP)만 강도 식이 따로 — DIP · Unlined-DCIP 는 덕타일 식(2021 부록5 310쪽).
                return s == "CIP" || s.Contains("회주철") || (s.Contains("CIP") && !s.Contains("DIP") && !s.Contains("DCIP")) ? AssetBody.Cip : AssetBody.Dip;
            case AssetMaterial.NonMetal:
            case AssetMaterial.Grp: return AssetBody.Plastic;
            default: return AssetBody.None;
        }
    }

    /// <summary>관종 묶음의 쉬운 이름.</summary>
    public static string Label(AssetMaterial m) => m switch
    {
        AssetMaterial.Steel => "강관",
        AssetMaterial.CmlDip => "덕타일(라이닝)",
        AssetMaterial.CipDip => "주철(무라이닝)",
        AssetMaterial.NonMetal => "합성수지관",
        AssetMaterial.Grp => "유리섬유관",
        AssetMaterial.Concrete => "콘크리트관",
        _ => "모름",
    };

    /// <summary>점수평가 표를 찾을 때의 묶음 — 유리섬유관은 비금속관 표(2021 표 2-56 «PVC · Hi-vp · PE · GRP»).</summary>
    internal static AssetMaterial ScoreClass(AssetMaterial m) => m == AssetMaterial.Grp ? AssetMaterial.NonMetal : m;
}

// ═══════════════════════════════════════════════ 관 입력 ═══════════════════════════════════════════════

/// <summary>진단할 관 하나 — 속성 · 점수평가 항목 값 · 물리적 모델 값. null = 자료 없음.</summary>
public sealed class AssetPipe
{
    /// <summary>관 이름(관리번호).</summary>
    public string Name { get; set; } = "";
    /// <summary>한쪽 끝 절점 이름 — 이어짐을 볼 때 쓴다.</summary>
    public string NodeA { get; set; } = "";
    /// <summary>다른 쪽 끝 절점 이름.</summary>
    public string NodeB { get; set; } = "";
    /// <summary>관 길이(m).</summary>
    public double LengthM { get; set; }
    /// <summary>관재질 글(SP · DCIP · DIP · CIP · PE · PVC …).</summary>
    public string Material { get; set; } = "";
    /// <summary>공칭 구경(mm).</summary>
    public double DiameterMm { get; set; }
    /// <summary>설치(매설) 연도.</summary>
    public int? InstallYear { get; set; }
    /// <summary>구역 이름(소블록 · 진단구역).</summary>
    public string Zone { get; set; } = "";

    // ── 점수평가 항목(2021 97~98쪽 조사방법) ──
    /// <summary>수질부식성 — 랑게리아 지수 LI(= pHa − pHs). 계통(배수지)별 월 1회 이상 잰 평균.</summary>
    public double? WaterLi { get; set; }
    /// <summary>토양부식성 — 토양비저항(Ω·cm).</summary>
    public double? SoilResistivityOhmCm { get; set; }
    /// <summary>전기방식 — 방식전위(−850 mV) 기준을 채운 비율 0~1. 전기방식 없음 = 0 · 배수관로 표(유 · 무)에서는 있으면 1.</summary>
    public double? CathodicRatio { get; set; }
    /// <summary>되메움 토양 종류(비금속관만).</summary>
    public AssetSoil? SoilType { get; set; }
    /// <summary>매설깊이 — 지반고에서 관 위까지(m). 교량첨가관 · 노출관은 0.</summary>
    public double? DepthM { get; set; }
    /// <summary>도로형태.</summary>
    public AssetRoad? Road { get; set; }
    /// <summary>최대수압(kgf/cm²) — 잰 값 · 없으면 관망해석 값 · 그것도 없으면 정수압.</summary>
    public double? MaxPressureKgf { get; set; }
    /// <summary>파손건수(건/km/년) — 자연 파손만. 넣으면 그대로 쓴다.</summary>
    public double? BreaksPerKmYear { get; set; }
    /// <summary>최근 몇 해(<see cref="AssetScoreOptions.BreakYears"/>) 자연 파손 건수 — 구간으로 모아 건/km/년으로 바꿔 쓴다.</summary>
    public int? BreakCount { get; set; }
    /// <summary>밸브 · 분기점 밀도 — 배수 개/100 m · 송수 개/km. 넣으면 그대로 쓴다.</summary>
    public double? BranchDensity { get; set; }
    /// <summary>이 관 위의 분기점 수(수용가 분기 · 이토 · 공기밸브 분기) — 밀도로 바꿔 쓴다.</summary>
    public int? BranchCount { get; set; }

    // ── 물리적 모델 ──
    /// <summary>관 두께(mm) — 처음 두께(물리적 모델) 또는 실측 평균 두께.</summary>
    public double? WallThicknessMm { get; set; }
    /// <summary>내면 도장 · 라이닝 수명(년) — 이 해가 지나야 내면 부식이 자란다. null = 관종 처음 값.</summary>
    public double? InnerLiningLifeYears { get; set; }
    /// <summary>외면 도장 수명(년) — 이 해가 지나야 외면 부식이 자란다. null = 관종 처음 값.</summary>
    public double? OuterCoatingLifeYears { get; set; }
    /// <summary>순금속 인장강도(kgf/cm²) — 인장시험으로 잰 값. 있으면 잔존강도 = 이 값 × (1 − 부식비율)(2021 부록5 309쪽).</summary>
    public double? NetTensileKgf { get; set; }
}

// ═══════════════════════════════════════════════ 진단구간 분할 ═══════════════════════════════════════════════

/// <summary>구경으로 묶는 법 — 같은 구경 · 구경 구간.</summary>
public enum AssetDiameterMode { Exact, Bins }

/// <summary>설치 연도로 묶는 법 — 매설연수 구간 · 같은 설치 연도.</summary>
public enum AssetAgeMode { Bins, ExactYear }

/// <summary>진단구간 분할 기준 — 모두 바꿀 수 있다.</summary>
public sealed class AssetSegmentOptions
{
    /// <summary>분석 기준 연도 — 매설연수를 셀 때.</summary>
    public int AnalysisYear { get; set; } = DateTime.Now.Year;
    /// <summary>구역(소블록)이 같아야 묶는다. 근거: 2021 127쪽 «조사구역 분할은 소블록을 기준으로 … 구역내 관로 특성에 따라 분할».</summary>
    public bool ByZone { get; set; } = true;
    /// <summary>
    /// 이어진 관끼리만 묶는다. 근거: 사용자 요청(«이어진 관끼리»). 설명서 4.1.3(41~43쪽)과 2021 그림 2-15(92쪽)는 속성만 같으면 떨어진 관도
    /// 한 그룹으로 묶는다(«동일» 표시) — false 로 두면 그 방식.
    /// </summary>
    public bool RequireConnected { get; set; } = true;
    /// <summary>구경 묶는 법 — 처음 값 같은 구경. 근거: 2021 128쪽 «동일 관경을 그룹화하되, 여건에 따라 다음 조건 활용».</summary>
    public AssetDiameterMode DiameterMode { get; set; } = AssetDiameterMode.Exact;
    /// <summary>
    /// 구경 구간 경계(mm · 아래 끝 포함). 근거: 2021 128쪽(배수관로) «100 미만 · 100~300 · 300~500 · 600~800 · 800~1200 · 1200~1600 · 1650~2000 · 2000 이상».
    /// 원문에 빈 500~600 은 따로 한 칸(600 경계를 넣음) · 1600~1650 은 1200~1650 칸에 넣었다 — 내 판단.
    /// 송수관로(91~92쪽)는 «300 미만 · 400~600 · 700~800 · 900~1200 · 1200~1600 · 1650~2000 · 2000 이상»이다.
    /// </summary>
    public double[] DiameterEdgesMm { get; set; } = { 100, 300, 500, 600, 800, 1200, 1650, 2000 };
    /// <summary>설치 연도 묶는 법 — 처음 값 매설연수 구간. 근거: 2021 128쪽 · 92쪽.</summary>
    public AssetAgeMode AgeMode { get; set; } = AssetAgeMode.Bins;
    /// <summary>매설연수 구간 경계(년 · 위 끝 포함) — 5년 이하 · 6~10 · 11~15 · 16~20 · 21~25 · 26~30 · 31년 이상. 근거: 2021 128쪽.</summary>
    public int[] AgeEdges { get; set; } = { 5, 10, 15, 20, 25, 30 };
    /// <summary>
    /// 구간 길이 기준(m) — 한 묶음이 이보다 길면 고르게 나눈다(0 = 나누지 않음). 근거: 2021 127~128쪽 배수관로 «조사구간 연장 1,000 m(1 km) 기준».
    /// 송수관로는 91쪽 «1.5~5.0 km». 나누는 법(관을 자르지 않고 깊이 우선 차례로 길이를 고르게)은 근거 없음 — 내 판단.
    /// </summary>
    public double TargetLengthM { get; set; } = 1000;
}

/// <summary>진단구간 하나 — 관 묶음 · 길이 · 대표 구경 · 대표 설치 연도.</summary>
public sealed class AssetSegment
{
    /// <summary>구간 이름(G1 · G2 …) — 2021 부록6 사례의 이름 꼴.</summary>
    public string Id { get; init; } = "";
    /// <summary>쉬운 설명(구역 · 관재질 · 구경 · 매설연수).</summary>
    public string Label { get; init; } = "";
    public string Zone { get; init; } = "";
    /// <summary>관재질(맞춘 글).</summary>
    public string Material { get; init; } = "";
    public AssetMaterial MaterialClass { get; init; }
    /// <summary>구경 칸 글(같은 구경이면 «150» · 구간이면 «100~300»).</summary>
    public string DiameterText { get; init; } = "";
    /// <summary>매설연수 칸 글(«6~10년» · 같은 연도면 «1995년»).</summary>
    public string AgeText { get; init; } = "";
    public IReadOnlyList<string> PipeNames { get; init; } = Array.Empty<string>();
    public double LengthM { get; init; }
    /// <summary>길이 가중 평균 구경(mm).</summary>
    public double MeanDiameterMm { get; init; }
    /// <summary>길이 가중 평균 설치 연도(반올림) — 모르면 null.</summary>
    public int? MeanInstallYear { get; init; }
    /// <summary>구간 안 관이 모두 이어져 있는가.</summary>
    public bool Connected { get; init; }
}

/// <summary>진단구간 분할 — 관재질 · 구경 · 매설연수(· 구역)가 같고 이어진 관을 묶고, 길면 기준 길이로 나눈다.</summary>
public static class AssetSegmenter
{
    /// <summary>관들을 진단구간으로 나눈다.</summary>
    public static IReadOnlyList<AssetSegment> Split(IEnumerable<AssetPipe> pipes, AssetSegmentOptions o)
    {
        var list = pipes.Where(p => p != null).ToList();
        var groups = new SortedDictionary<string, (string Zone, string Mat, string Dia, string Age, double DiaSort, int AgeSort, List<AssetPipe> Pipes)>(StringComparer.Ordinal);
        foreach (var p in list)
        {
            var mat = AssetMaterials.Normalize(p.Material);
            var (diaText, diaSort) = DiameterKey(p.DiameterMm, o);
            var (ageText, ageSort) = AgeKey(p.InstallYear, o);
            var zone = o.ByZone ? (p.Zone ?? "").Trim() : "";
            var key = string.Join("\u001f", zone, mat, diaSort.ToString("000000.000", CultureInfo.InvariantCulture), ageSort.ToString("0000000", CultureInfo.InvariantCulture));
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = (zone, mat, diaText, ageText, diaSort, ageSort, new List<AssetPipe>());
            g.Pipes.Add(p);
        }

        var result = new List<AssetSegment>();
        int seq = 0;
        foreach (var g in groups.Values)
        {
            var comps = Components(g.Pipes);
            var sets = o.RequireConnected ? comps : new List<List<AssetPipe>> { comps.SelectMany(c => c).ToList() };
            foreach (var set in sets)
            {
                foreach (var chunk in Chunk(set, o.TargetLengthM))
                {
                    seq++;
                    double len = chunk.Sum(p => Math.Max(0, p.LengthM));
                    double w = len > 0 ? len : chunk.Count;
                    double Wt(AssetPipe p) => len > 0 ? Math.Max(0, p.LengthM) : 1;
                    var withYear = chunk.Where(p => p.InstallYear.HasValue).ToList();
                    double wy = withYear.Sum(Wt);
                    int? year = withYear.Count == 0 ? null
                        : (int)Math.Round(wy > 0 ? withYear.Sum(p => Wt(p) * p.InstallYear!.Value) / wy : withYear.Average(p => p.InstallYear!.Value), MidpointRounding.AwayFromZero);
                    var cls = AssetMaterials.Classify(chunk[0].Material);
                    var label = string.Join(" · ", new[] { g.Zone, g.Mat.Length > 0 ? g.Mat : "관재질 없음", "Ø" + g.Dia, g.Age }.Where(s => s.Length > 0));
                    result.Add(new AssetSegment
                    {
                        Id = "G" + seq.ToString(CultureInfo.InvariantCulture),
                        Label = label,
                        Zone = g.Zone,
                        Material = g.Mat,
                        MaterialClass = cls,
                        DiameterText = g.Dia,
                        AgeText = g.Age,
                        PipeNames = chunk.Select(p => p.Name).ToList(),
                        LengthM = len,
                        MeanDiameterMm = chunk.Sum(p => Wt(p) * p.DiameterMm) / w,
                        MeanInstallYear = year,
                        Connected = Components(chunk).Count == 1,
                    });
                }
            }
        }
        return result;
    }

    /// <summary>관 하나를 구간 하나로 — 설명서 117쪽 «분석단위: 개별관로»용.</summary>
    public static IReadOnlyList<AssetSegment> OnePerPipe(IEnumerable<AssetPipe> pipes)
    {
        int seq = 0;
        return pipes.Select(p => new AssetSegment
        {
            Id = "G" + (++seq).ToString(CultureInfo.InvariantCulture),
            Label = p.Name,
            Zone = p.Zone,
            Material = AssetMaterials.Normalize(p.Material),
            MaterialClass = AssetMaterials.Classify(p.Material),
            DiameterText = p.DiameterMm.ToString("0.#", CultureInfo.InvariantCulture),
            AgeText = p.InstallYear is int y ? y.ToString(CultureInfo.InvariantCulture) + "년" : "연도 없음",
            PipeNames = new[] { p.Name },
            LengthM = Math.Max(0, p.LengthM),
            MeanDiameterMm = p.DiameterMm,
            MeanInstallYear = p.InstallYear,
            Connected = true,
        }).ToList();
    }

    /// <summary>구경 칸 — (보일 글, 차례 값).</summary>
    internal static (string Text, double Sort) DiameterKey(double dMm, AssetSegmentOptions o)
    {
        if (o.DiameterMode == AssetDiameterMode.Exact || o.DiameterEdgesMm.Length == 0)
        {
            double r = Math.Round(dMm, 1);
            return (r.ToString("0.#", CultureInfo.InvariantCulture), r);
        }
        var e = o.DiameterEdgesMm.OrderBy(v => v).ToArray();
        int bin = e.Count(v => dMm >= v);                  // 아래 끝 포함(«미만» 꼴의 구간)
        string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        string text = bin == 0 ? F(e[0]) + " 미만" : bin == e.Length ? F(e[^1]) + " 이상" : F(e[bin - 1]) + "~" + F(e[bin]);
        return (text, bin);
    }

    /// <summary>매설연수 칸 — (보일 글, 차례 값). 연도가 없으면 맨 뒤 «연도 없음».</summary>
    internal static (string Text, int Sort) AgeKey(int? installYear, AssetSegmentOptions o)
    {
        if (installYear is null) return ("연도 없음", 999999);
        if (o.AgeMode == AssetAgeMode.ExactYear || o.AgeEdges.Length == 0)
            return (installYear.Value.ToString(CultureInfo.InvariantCulture) + "년", installYear.Value);
        int age = Math.Max(0, o.AnalysisYear - installYear.Value);
        var e = o.AgeEdges.OrderBy(v => v).ToArray();
        int bin = e.Count(v => age > v);                    // 위 끝 포함(«5년 이하 · 6~10년» 꼴)
        string text = bin == 0 ? $"{e[0]}년 이하" : bin == e.Length ? $"{e[^1] + 1}년 이상" : $"{e[bin - 1] + 1}~{e[bin]}년";
        return (text, bin);
    }

    /// <summary>같은 절점 이름을 나누는 관끼리 이은 덩어리들 — 덩어리 안은 깊이 우선 차례(끝 관에서 시작).</summary>
    internal static List<List<AssetPipe>> Components(List<AssetPipe> pipes)
    {
        var byNode = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < pipes.Count; i++)
            foreach (var n in new[] { pipes[i].NodeA, pipes[i].NodeB })
                if (!string.IsNullOrWhiteSpace(n))
                {
                    if (!byNode.TryGetValue(n, out var l)) byNode[n] = l = new List<int>();
                    if (!l.Contains(i)) l.Add(i);
                }
        IEnumerable<int> Next(int i) => new[] { pipes[i].NodeA, pipes[i].NodeB }
            .Where(n => !string.IsNullOrWhiteSpace(n) && byNode.ContainsKey(n)).SelectMany(n => byNode[n]).Where(j => j != i);

        var seen = new bool[pipes.Count];
        var comps = new List<List<int>>();
        foreach (int s in Enumerable.Range(0, pipes.Count).OrderBy(i => pipes[i].Name, StringComparer.Ordinal))
        {
            if (seen[s]) continue;
            var members = new List<int>();
            var q = new Queue<int>();
            q.Enqueue(s); seen[s] = true;
            while (q.Count > 0)
            {
                int i = q.Dequeue(); members.Add(i);
                foreach (int j in Next(i)) if (!seen[j]) { seen[j] = true; q.Enqueue(j); }
            }
            comps.Add(members);
        }

        var result = new List<List<AssetPipe>>();
        foreach (var members in comps)
        {
            var set = new HashSet<int>(members);
            int Degree(string n) => string.IsNullOrWhiteSpace(n) || !byNode.TryGetValue(n, out var l) ? 0 : l.Count(set.Contains);
            // 시작 = 한쪽 끝이 막힌(그 절점에 이 관만 닿은) 관 가운데 이름이 앞선 것 · 없으면(고리) 이름이 앞선 관.
            int start = members.Where(i => Degree(pipes[i].NodeA) <= 1 || Degree(pipes[i].NodeB) <= 1)
                .OrderBy(i => pipes[i].Name, StringComparer.Ordinal).DefaultIfEmpty(members.OrderBy(i => pipes[i].Name, StringComparer.Ordinal).First()).First();
            var order = new List<AssetPipe>();
            var done = new HashSet<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (!done.Add(i)) continue;
                order.Add(pipes[i]);
                foreach (int j in Next(i).Where(set.Contains).Distinct().OrderByDescending(j => pipes[j].Name, StringComparer.Ordinal))
                    if (!done.Contains(j)) stack.Push(j);
            }
            result.Add(order);
        }
        return result;
    }

    /// <summary>차례대로 놓인 관들을 길이 기준으로 고르게 나눈다 — 관의 가운데가 들어가는 칸에 관을 넣는다(관은 자르지 않음).</summary>
    internal static List<List<AssetPipe>> Chunk(List<AssetPipe> ordered, double targetM)
    {
        double total = ordered.Sum(p => Math.Max(0, p.LengthM));
        if (targetM <= 0 || total <= targetM || ordered.Count <= 1) return new List<List<AssetPipe>> { ordered };
        int n = (int)Math.Ceiling(total / targetM - 1e-9);
        double per = total / n;
        var chunks = Enumerable.Range(0, n).Select(_ => new List<AssetPipe>()).ToList();
        double cum = 0;
        foreach (var p in ordered)
        {
            double l = Math.Max(0, p.LengthM);
            int k = Math.Min(n - 1, (int)Math.Floor((cum + l / 2) / per));
            chunks[k].Add(p);
            cum += l;
        }
        return chunks.Where(c => c.Count > 0).ToList();
    }
}

// ═══════════════════════════════════════════════ 간접평가 ① 점수평가 ═══════════════════════════════════════════════

/// <summary>
/// 점수평가 항목 하나의 규칙 — 가중치 · 조건값 칸.
/// 칸: 경계 e[0] &lt; e[1] &lt; … 와 값 v[0..n]. x 가 e[i] 보다 작으면(위 끝 포함이면 같아도) v[i] · 모든 경계를 넘으면 v[n].
/// 도로형태 · 토양종류는 열거형 차례 번호(0, 1, 2, 3)를 x 로 넣는다.
/// </summary>
public sealed class AssetItemRule
{
    public AssetItem Item { get; set; }
    /// <summary>가중치 — 화면에서 바꿀 수 있다.</summary>
    public double Weight { get; set; }
    public double[] Edges { get; set; } = Array.Empty<double>();
    public double[] Values { get; set; } = Array.Empty<double>();
    /// <summary>경계가 위 끝 포함인가(«~이하 · a~b» 꼴 = true · «미만 · 이상» 꼴 = false).</summary>
    public bool UpperInclusive { get; set; }
    /// <summary>단위 글.</summary>
    public string Unit { get; set; } = "";
    /// <summary>근거(자료 · 쪽).</summary>
    public string Source { get; set; } = "";

    /// <summary>잰 값 → 조건값(0~1).</summary>
    public double Condition(double x)
    {
        for (int i = 0; i < Edges.Length; i++)
            if (UpperInclusive ? x <= Edges[i] : x < Edges[i]) return Values[i];
        return Values[^1];
    }

    public AssetItemRule Clone() => new()
    {
        Item = Item, Weight = Weight, Edges = (double[])Edges.Clone(), Values = (double[])Values.Clone(),
        UpperInclusive = UpperInclusive, Unit = Unit, Source = Source,
    };
}

/// <summary>점수평가 표 — 관종별 항목 규칙 · 매설연수 보정계수 · 등급 경계. 모두 바꿀 수 있다.</summary>
public sealed class AssetScoreTable
{
    public AssetSystem System { get; set; }
    /// <summary>관종 묶음별 항목 규칙(강관 · 덕타일(라이닝) · 주철(무라이닝) · 합성수지관).</summary>
    public Dictionary<AssetMaterial, List<AssetItemRule>> Rules { get; set; } = new();
    /// <summary>매설연수 보정계수 경계(년 · 위 끝 포함) — 근거: 2021 표 2-58(100쪽) · 설명서 108쪽 «0~10 · 10~20 · 20~30 · 30년 초과».</summary>
    public double[] AgeFactorEdges { get; set; } = { 10, 20, 30 };
    /// <summary>매설연수 보정계수 DPmax — 100 · 90 · 80 · 75. 근거: 2021 표 2-58 · 설명서 108쪽.</summary>
    public double[] AgeFactorValues { get; set; } = { 100, 90, 80, 75 };
    /// <summary>등급 경계(Ⅰ 이상 점수, Ⅱ 이상 점수) — 관종 묶음별. 근거: 배수 2021 표 2-76(131쪽) · 송수 표 2-59(100쪽).</summary>
    public Dictionary<AssetMaterial, (double Good, double Fair)> GradeBounds { get; set; } = new();

    /// <summary>관종 묶음의 규칙 — 유리섬유관은 합성수지관 표. 표가 없으면 빈 목록.</summary>
    public IReadOnlyList<AssetItemRule> For(AssetMaterial m)
        => Rules.TryGetValue(AssetMaterials.ScoreClass(m), out var l) ? l : Array.Empty<AssetItemRule>();

    /// <summary>관종 묶음의 가중치 합.</summary>
    public double WeightSum(AssetMaterial m) => For(m).Sum(r => r.Weight);

    /// <summary>처음 값 표 — 2021 매뉴얼 표 그대로(계통별).</summary>
    public static AssetScoreTable Default(AssetSystem system)
    {
        bool dist = system == AssetSystem.Distribution;
        string tbl = dist ? "2021 표 2-75(130쪽)" : "2021 표 2-53~2-56(94~97쪽)";
        string wsrc = "가중치 2021 표 2-57(99쪽)";
        AssetItemRule R(AssetItem item, double w, double[] e, double[] v, bool upper, string unit, string note = "")
            => new() { Item = item, Weight = w, Edges = e, Values = v, UpperInclusive = upper, Unit = unit, Source = tbl + " · " + wsrc + (note.Length > 0 ? " · " + note : "") };

        // 공통 칸(관종 사이 같은 것)
        double[] ageE = { 10, 20, 30 }, ageV = { 1.00, 0.70, 0.35, 0.00 };
        double[] liE = { -2, -1, 0 }, liV = { 0.00, 0.35, 0.70, 1.00 };
        const string liNote = "LI≤−2 → 0 · −2<LI≤−1 → 0.35 · −1<LI≤0 → 0.70 · 0<LI → 1(표 2-53 꼴 — 표 2-75 글 «−2초과 → 0 · 0이하 → 1»은 서로 겹쳐 오기로 봄)";
        double[] depE = { 1.0, 2.0, 3.0 }, depV = { 0.10, 1.00, 0.75, 0.00 };
        double[] roadE = { 0, 1, 2 }, roadV = { 1.00, 0.70, 0.50, 0.00 };   // 이면도로(보도) · 편도1차선 · 편도2차선 이상 · 고속 · 산업도로
        double[] presE = { 3, 5, 7 }, presV = { 1.00, 0.70, 0.35, 0.00 };
        double[] brkE = dist ? new[] { 0.25, 0.5, 0.75, 1.0 } : new[] { 0.025, 0.05, 0.075, 0.1 };
        double[] brkV = { 1.00, 0.75, 0.50, 0.25, 0.00 };
        double[] brE = { 1, 3, 5 }, brV = { 1.00, 0.70, 0.35, 0.00 };
        string brUnit = dist ? "개/100 m" : "개/km";
        double[] steelDiaE = { 500, 800, 1200 }, castDiaE = { 300, 500, 800 }, diaV = { 0.00, 0.35, 0.70, 1.00 };
        const string steelDiaNote = "원문 칸 «500~700 · 800~1,200» 사이 700~800 은 0.35 칸에 붙임 — 내 판단";
        double[] soilSteelE = { 1000, 2000, 5000, 10000 }, soilSteelV = { 0.00, 0.20, 0.50, 0.80, 1.00 };
        double[] soilCastE = { 700, 1000, 1200, 1500, 2000 }, soilCastV = { 0.00, 0.20, 0.50, 0.80, 0.90, 1.00 };
        // 전기방식(강관만): 배수 표 2-75 = 무 0 · 유 1 / 송수 표 2-53 = 방식전위 기준 만족 비율(없음 · 1/3 미만 0 · 1/3 이상 0.35 · 2/3 이상 0.70 · 모두 1).
        double[] catE = dist ? new[] { 1.0 } : new[] { 1.0 / 3, 2.0 / 3, 1.0 };
        double[] catV = dist ? new[] { 0.00, 1.00 } : new[] { 0.00, 0.35, 0.70, 1.00 };
        double[] soilTypeE = { 0, 1, 2 }, soilTypeV = { 0.00, 0.35, 0.70, 1.00 };   // 자갈 · 자갈섞인 흙 · 일반토사 · 모래

        var t = new AssetScoreTable { System = system };
        t.Rules[AssetMaterial.Steel] = new()
        {
            R(AssetItem.Diameter, 0.098, steelDiaE, diaV, false, "mm", steelDiaNote),
            R(AssetItem.Age, 0.255, ageE, ageV, true, "년"),
            R(AssetItem.WaterLi, 0.041, liE, liV, true, "LI", liNote),
            R(AssetItem.SoilResistivity, 0.059, soilSteelE, soilSteelV, true, "Ω·cm"),
            R(AssetItem.Cathodic, 0.118, catE, catV, false, dist ? "유 1 · 무 0" : "만족 비율"),
            R(AssetItem.Depth, 0.028, depE, depV, true, "m"),
            R(AssetItem.Road, 0.037, roadE, roadV, true, "도로형태"),
            R(AssetItem.MaxPressure, 0.083, presE, presV, true, "kgf/cm²"),
            R(AssetItem.BreakRate, 0.194, brkE, brkV, true, "건/km/년"),
            R(AssetItem.BranchDensity, 0.087, brE, brV, true, brUnit),
        };
        t.Rules[AssetMaterial.CmlDip] = new()
        {
            R(AssetItem.Diameter, 0.052, castDiaE, diaV, false, "mm"),
            R(AssetItem.Age, 0.236, ageE, ageV, true, "년"),
            R(AssetItem.WaterLi, 0.034, liE, liV, true, "LI", liNote),
            R(AssetItem.SoilResistivity, 0.071, soilCastE, soilCastV, true, "Ω·cm"),
            R(AssetItem.Depth, 0.038, depE, depV, true, "m"),
            R(AssetItem.Road, 0.039, roadE, roadV, true, "도로형태"),
            R(AssetItem.MaxPressure, 0.125, presE, presV, true, "kgf/cm²"),
            R(AssetItem.BreakRate, 0.249, brkE, brkV, true, "건/km/년"),
            R(AssetItem.BranchDensity, 0.156, brE, brV, true, brUnit),
        };
        t.Rules[AssetMaterial.CipDip] = new()
        {
            R(AssetItem.Diameter, 0.065, castDiaE, diaV, false, "mm"),
            R(AssetItem.Age, 0.234, ageE, ageV, true, "년"),
            R(AssetItem.WaterLi, 0.085, liE, liV, true, "LI", liNote),
            R(AssetItem.SoilResistivity, 0.098, soilCastE, soilCastV, true, "Ω·cm"),
            R(AssetItem.Depth, 0.032, depE, depV, true, "m"),
            R(AssetItem.Road, 0.039, roadE, roadV, true, "도로형태"),
            R(AssetItem.MaxPressure, 0.103, presE, presV, true, "kgf/cm²"),
            R(AssetItem.BreakRate, 0.227, brkE, brkV, true, "건/km/년"),
            R(AssetItem.BranchDensity, 0.117, brE, brV, true, brUnit),
        };
        t.Rules[AssetMaterial.NonMetal] = new()
        {
            R(AssetItem.Age, 0.050, ageE, ageV, true, "년"),
            R(AssetItem.SoilType, 0.160, soilTypeE, soilTypeV, true, "토양종류"),
            R(AssetItem.Depth, 0.047, depE, depV, true, "m"),
            R(AssetItem.Road, 0.055, roadE, roadV, true, "도로형태"),
            R(AssetItem.MaxPressure, 0.187, presE, presV, true, "kgf/cm²"),
            R(AssetItem.BreakRate, 0.323, brkE, brkV, true, "건/km/년"),
            R(AssetItem.BranchDensity, 0.178, brE, brV, true, brUnit),
        };
        t.GradeBounds = dist
            ? new() { [AssetMaterial.Steel] = (45, 35), [AssetMaterial.CmlDip] = (45, 35), [AssetMaterial.CipDip] = (65, 55), [AssetMaterial.NonMetal] = (45, 35) }
            : new() { [AssetMaterial.Steel] = (60, 40), [AssetMaterial.CmlDip] = (55, 40), [AssetMaterial.CipDip] = (75, 65), [AssetMaterial.NonMetal] = (45, 35) };
        return t;
    }
}

/// <summary>점수평가 옵션.</summary>
public sealed class AssetScoreOptions
{
    /// <summary>분석 기준 연도.</summary>
    public int AnalysisYear { get; set; } = DateTime.Now.Year;
    /// <summary>점수평가 표 — 처음 값 배수관로(지방상수도) 표.</summary>
    public AssetScoreTable Table { get; set; } = AssetScoreTable.Default(AssetSystem.Distribution);
    /// <summary>
    /// 자료가 있는 항목의 가중치 합이 이보다 작으면 점수를 내지 않는다(«자료 부족»). 근거: 2021 98쪽
    /// «가중치 합이 최소 0.8 이상 되도록 평가항목 자료를 수집». 0 이면 따지지 않음.
    /// </summary>
    public double MinWeightSum { get; set; } = 0.8;
    /// <summary>
    /// 값이 없는 항목을 어떻게 셀까. false(처음 값) = 빼고 남은 항목의 가중치 합으로 나눈다(식의 Σw 로 나누는 꼴 그대로 · 2021 99쪽).
    /// true = 조건값 0(가장 나쁨)으로 넣는다 — 근거 없음 — 내 판단(보수적으로 보고 싶을 때).
    /// </summary>
    public bool MissingAsWorst { get; set; }
    /// <summary>파손건수(<see cref="AssetPipe.BreakCount"/>)를 모은 햇수 — 근거: 2021 94쪽 · 98쪽 «최근 3년간».</summary>
    public int BreakYears { get; set; } = 3;
}

/// <summary>항목 하나의 셈 — 이름 · 넣은 값(없으면 null) · 조건값 · 가중치.</summary>
public sealed record AssetItemScore(AssetItem Item, string Name, double? Value, double? Condition, double Weight);

/// <summary>관 하나의 점수평가 결과.</summary>
public sealed class AssetScoreResult
{
    public string PipeName { get; init; } = "";
    public AssetMaterial Material { get; init; }
    public double LengthM { get; init; }
    /// <summary>간접평가 점수(0~100) — 못 냈으면 null.</summary>
    public double? Score { get; init; }
    /// <summary>등급 1~3(Ⅰ~Ⅲ) · 0 = 못 냄.</summary>
    public int Grade { get; init; }
    /// <summary>등급 이름(«Ⅰ 양호» 꼴).</summary>
    public string GradeText { get; init; } = "";
    /// <summary>할 일(«계속 사용 · 세척» 꼴).</summary>
    public string Action { get; init; } = "";
    /// <summary>알림(«자료 부족» 등) — 없으면 빈 글.</summary>
    public string Note { get; init; } = "";
    /// <summary>Σ(조건값 × 가중치).</summary>
    public double SumFw { get; init; }
    /// <summary>자료가 있는 항목의 가중치 합.</summary>
    public double WeightUsed { get; init; }
    /// <summary>매설연수 보정계수 DPmax.</summary>
    public double AgeFactor { get; init; }
    public IReadOnlyList<AssetItemScore> Items { get; init; } = Array.Empty<AssetItemScore>();
}

/// <summary>진단구간 하나의 점수평가 결과 — 관로 길이 가중평균(2021 그림 2-15 · 설명서 108쪽).</summary>
public sealed class AssetSegmentScore
{
    public string SegmentId { get; init; } = "";
    public AssetMaterial Material { get; init; }
    public double LengthM { get; init; }
    /// <summary>관 수 · 점수를 낸 관 수(설명서 109쪽 «총관로수 · 평가관로수»).</summary>
    public int Pipes { get; init; }
    public int ScoredPipes { get; init; }
    public double? Score { get; init; }
    public int Grade { get; init; }
    public string GradeText { get; init; } = "";
    public string Action { get; init; } = "";
    /// <summary>구간에서 점수가 가장 낮은 관(직접평가 굴착 후보 · 설명서 123쪽).</summary>
    public string WorstPipe { get; init; } = "";
    public string Note { get; init; } = "";
}

/// <summary>간접평가 ① 점수평가 — 점수 = (Σ f·w ÷ Σ w) × DPmax(2021 99쪽 · 설명서 108쪽).</summary>
public static class AssetScoring
{
    /// <summary>항목의 쉬운 이름.</summary>
    public static string ItemName(AssetItem i) => i switch
    {
        AssetItem.Diameter => "관경",
        AssetItem.Age => "매설연수",
        AssetItem.WaterLi => "수질부식성",
        AssetItem.SoilResistivity => "토양부식성",
        AssetItem.Cathodic => "전기방식",
        AssetItem.SoilType => "토양종류",
        AssetItem.Depth => "매설깊이",
        AssetItem.Road => "도로형태",
        AssetItem.MaxPressure => "최대수압",
        AssetItem.BreakRate => "파손건수",
        AssetItem.BranchDensity => "밸브 · 분기 밀도",
        _ => i.ToString(),
    };

    /// <summary>점수 식 그대로 — (Σ f·w ÷ Σ w) × DPmax. 항목이 없거나 Σw = 0 이면 NaN.</summary>
    public static double Score(IEnumerable<(double F, double W)> items, double ageFactor)
    {
        double fw = 0, w = 0;
        foreach (var (f, wt) in items) { fw += f * wt; w += wt; }
        return w > 0 ? fw / w * ageFactor : double.NaN;
    }

    /// <summary>매설연수 보정계수 DPmax(표 2-58 · 위 끝 포함 — «20~30 → 80 · 30년 초과 → 75»).</summary>
    public static double AgeFactor(double ageYears, AssetScoreTable t)
    {
        for (int i = 0; i < t.AgeFactorEdges.Length; i++)
            if (ageYears <= t.AgeFactorEdges[i]) return t.AgeFactorValues[i];
        return t.AgeFactorValues[^1];
    }

    /// <summary>점수 → 등급(1~3) · 이름 · 할 일. 근거: 2021 표 2-76 · 2-59(«45점 이상 Ⅰ · 35~45 Ⅱ · 35점 미만 Ⅲ» 꼴).</summary>
    public static (int Grade, string Text, string Action) Grade(AssetMaterial m, double score, AssetScoreTable t)
    {
        if (double.IsNaN(score) || !t.GradeBounds.TryGetValue(AssetMaterials.ScoreClass(m), out var b)) return (0, "", "");
        if (score >= b.Good) return (1, "Ⅰ 양호", "계속 사용 · 세척");
        if (score >= b.Fair) return (2, "Ⅱ 노후 진행", "갱생 검토");
        return (3, "Ⅲ 노후 심함", "갱생 · 교체 검토");
    }

    /// <summary>밸브 · 분기 밀도 — 넣은 밀도가 있으면 그것 · 없으면 분기 수를 계통 단위로 바꾼다.</summary>
    public static double? BranchDensity(AssetPipe p, AssetSystem system)
    {
        if (p.BranchDensity.HasValue) return p.BranchDensity;
        if (p.BranchCount is not int n || p.LengthM <= 0) return null;
        // 배수: 개/100 m 로 늘 환산(설명서 107쪽 «100 m 가 안 되면 100 m당 개소수로 환산» · 2021 부록6 «100 m 기준으로 환산»).
        // 송수: 개/km · 1 km 가 안 되는 관은 환산하지 않고 개수 그대로(2021 98쪽).
        if (system == AssetSystem.Distribution) return n / p.LengthM * 100.0;
        return p.LengthM < 1000 ? n : n / p.LengthM * 1000.0;
    }

    /// <summary>관 하나의 점수평가. segmentBreakRate = 구간에서 모은 파손율(건/km/년 · 관에 값이 없을 때 씀).</summary>
    public static AssetScoreResult ScorePipe(AssetPipe p, AssetScoreOptions o, double? segmentBreakRate = null)
    {
        var cls = AssetMaterials.Classify(p.Material);
        var rules = o.Table.For(cls);
        AssetScoreResult Fail(string note) => new() { PipeName = p.Name, Material = cls, LengthM = p.LengthM, Note = note };
        if (cls == AssetMaterial.Concrete) return Fail("콘크리트관은 점수평가 없음 — 직접평가만");   // 2021 93쪽
        if (rules.Count == 0) return Fail("점수표 없는 관종");
        if (p.InstallYear is null) return Fail("설치 연도 없음");

        double age = Math.Max(0, o.AnalysisYear - p.InstallYear.Value);
        double dp = AgeFactor(age, o.Table);
        double? breaks = p.BreaksPerKmYear ?? segmentBreakRate
            ?? (p.BreakCount is int bc && p.LengthM > 0 && o.BreakYears > 0 ? bc / (p.LengthM / 1000.0) / o.BreakYears : (double?)null);
        double? Value(AssetItem i) => i switch
        {
            AssetItem.Diameter => p.DiameterMm > 0 ? p.DiameterMm : (double?)null,
            AssetItem.Age => age,
            AssetItem.WaterLi => p.WaterLi,
            AssetItem.SoilResistivity => p.SoilResistivityOhmCm,
            AssetItem.Cathodic => p.CathodicRatio,
            AssetItem.SoilType => p.SoilType is AssetSoil s ? (int)s : (double?)null,
            AssetItem.Depth => p.DepthM,
            AssetItem.Road => p.Road is AssetRoad r ? (int)r : (double?)null,
            AssetItem.MaxPressure => p.MaxPressureKgf,
            AssetItem.BreakRate => breaks,
            AssetItem.BranchDensity => BranchDensity(p, o.Table.System),
            _ => null,
        };

        var items = new List<AssetItemScore>();
        double fw = 0, w = 0;
        foreach (var r in rules)
        {
            var v = Value(r.Item);
            double? f = v.HasValue && !double.IsNaN(v.Value) ? r.Condition(v.Value) : (o.MissingAsWorst ? 0.0 : (double?)null);
            items.Add(new AssetItemScore(r.Item, ItemName(r.Item), v, f, r.Weight));
            if (f.HasValue) { fw += f.Value * r.Weight; w += r.Weight; }
        }
        if (w <= 0 || (o.MinWeightSum > 0 && w < o.MinWeightSum - 1e-9))
        {
            var missing = string.Join(" · ", items.Where(i => i.Condition is null).Select(i => i.Name));
            return new AssetScoreResult
            {
                PipeName = p.Name, Material = cls, LengthM = p.LengthM, SumFw = fw, WeightUsed = w, AgeFactor = dp, Items = items,
                Note = $"자료 부족(가중치 {w.ToString("0.000", CultureInfo.InvariantCulture)} < {o.MinWeightSum.ToString("0.0##", CultureInfo.InvariantCulture)}) — 없음: {missing}",
            };
        }
        double score = fw / w * dp;
        var (g, text, act) = Grade(cls, score, o.Table);
        int miss = items.Count(i => i.Value is null);
        return new AssetScoreResult
        {
            PipeName = p.Name, Material = cls, LengthM = p.LengthM, Score = score, Grade = g, GradeText = text, Action = act,
            SumFw = fw, WeightUsed = w, AgeFactor = dp, Items = items,
            Note = miss > 0 ? $"빈 항목 {miss}개 빼고 셈" : "",
        };
    }

    /// <summary>
    /// 진단구간별 점수평가 — 관마다 점수를 내고 구간은 관로 길이 가중평균. 파손건수는 관에 건/km/년이 없으면
    /// 구간의 파손 건수 합 ÷ 구간 길이(km) ÷ 햇수로 구간 안 관에 같이 쓴다(2021 98쪽 · 설명서 107쪽 «진단구간 값 적용»).
    /// </summary>
    public static IReadOnlyList<AssetSegmentScore> ScoreSegments(IReadOnlyList<AssetSegment> segments, IEnumerable<AssetPipe> pipes,
        AssetScoreOptions o, out IReadOnlyList<AssetScoreResult> pipeResults)
    {
        var byName = new Dictionary<string, AssetPipe>(StringComparer.Ordinal);
        foreach (var p in pipes) byName[p.Name] = p;
        var all = new List<AssetScoreResult>();
        var res = new List<AssetSegmentScore>();
        foreach (var s in segments)
        {
            var ps = s.PipeNames.Where(byName.ContainsKey).Select(n => byName[n]).ToList();
            var withCount = ps.Where(p => p.BreakCount.HasValue).ToList();
            double km = withCount.Sum(p => Math.Max(0, p.LengthM)) / 1000.0;
            double? segRate = withCount.Count > 0 && km > 0 && o.BreakYears > 0 ? withCount.Sum(p => p.BreakCount!.Value) / km / o.BreakYears : null;
            var rs = ps.Select(p => ScorePipe(p, o, segRate)).ToList();
            all.AddRange(rs);
            var scored = rs.Where(r => r.Score.HasValue).ToList();
            double lw = scored.Sum(r => Math.Max(0, r.LengthM));
            double? score = scored.Count == 0 ? null
                : lw > 0 ? scored.Sum(r => Math.Max(0, r.LengthM) * r.Score!.Value) / lw : scored.Average(r => r.Score!.Value);
            var cls = s.MaterialClass;
            var (g, text, act) = score.HasValue ? Grade(cls, score.Value, o.Table) : (0, "", "");
            res.Add(new AssetSegmentScore
            {
                SegmentId = s.Id, Material = cls, LengthM = s.LengthM, Pipes = ps.Count, ScoredPipes = scored.Count,
                Score = score, Grade = g, GradeText = text, Action = act,
                WorstPipe = scored.OrderBy(r => r.Score).Select(r => r.PipeName).FirstOrDefault() ?? "",
                Note = scored.Count == 0 ? (rs.FirstOrDefault()?.Note ?? "관 없음") : scored.Count < ps.Count ? $"{ps.Count - scored.Count}개 관은 점수 없음" : "",
            });
        }
        pipeResults = all;
        return res;
    }

    /// <summary>
    /// 직접평가 굴착 후보 — 등급 Ⅱ · Ⅲ 구간에서 점수가 가장 낮은 관(점수 낮은 구간부터). 근거: 설명서 123쪽 · 2021 127쪽.
    /// </summary>
    public static IReadOnlyList<(string SegmentId, string PipeName, double Score)> SurveyCandidates(IEnumerable<AssetSegmentScore> segs)
        => segs.Where(s => s.Grade >= 2 && s.Score.HasValue && s.WorstPipe.Length > 0)
               .OrderBy(s => s.Score).Select(s => (s.SegmentId, s.WorstPipe, s.Score!.Value)).ToList();

    /// <summary>간접평가 등급에 흔히 맞는 직접평가 등급(2021 표 2-60 · 참고용).</summary>
    public static IReadOnlyList<int> ExpectedDirectGrades(int indirectGrade) => indirectGrade switch
    {
        1 => new[] { 1, 2 },
        2 => new[] { 2, 3 },
        3 => new[] { 3, 4, 5 },
        _ => Array.Empty<int>(),
    };
}

// ═══════════════════════════════════════════════ 간접평가 ② 물리적 모델 ═══════════════════════════════════════════════

/// <summary>부식깊이 성장 모델 — 선형 kT · 누승 kTⁿ · 지수 aT + b(1 − e^(−cT))(설명서 112쪽).</summary>
public enum AssetCorrosionModel { Linear, Power, Exponential }

/// <summary>한쪽 면(외면 또는 내면)의 부식깊이 성장 계수 — T = 부식이 자란 햇수 · 깊이 mm.</summary>
public sealed class AssetCorrosionCurve
{
    public double LinK { get; set; }
    public double PowK { get; set; }
    public double PowN { get; set; }
    public double ExpA { get; set; }
    public double ExpB { get; set; }
    public double ExpC { get; set; }

    /// <summary>T 년 뒤 부식깊이(mm) — 계수가 없으면(NaN) NaN.</summary>
    public double Depth(AssetCorrosionModel m, double years)
    {
        if (years <= 0) return 0;
        return m switch
        {
            AssetCorrosionModel.Power => PowK * Math.Pow(years, PowN),
            AssetCorrosionModel.Exponential => ExpA * years + ExpB * (1 - Math.Exp(-ExpC * years)),
            _ => LinK * years,
        };
    }
}

/// <summary>외면 · 내면 부식 계수 한 쌍.</summary>
public sealed class AssetCorrosionPair
{
    public AssetCorrosionCurve Outer { get; set; } = new();
    public AssetCorrosionCurve Inner { get; set; } = new();
}

/// <summary>물리적 모델 옵션 — 하중 · 응력 계수 · 부식 · 강도 모델. 모두 바꿀 수 있다.</summary>
public sealed class AssetPhysicalOptions
{
    /// <summary>분석 기준 연도.</summary>
    public int AnalysisYear { get; set; } = DateTime.Now.Year;
    /// <summary>분석 기준 연도 뒤로 몇 해까지 셀까 — 근거 없음 — 내 판단(100년).</summary>
    public int HorizonYears { get; set; } = 100;
    /// <summary>외면 부식 모델 — 처음 값 선형(설명서 112쪽 화면의 처음 고름).</summary>
    public AssetCorrosionModel OuterModel { get; set; } = AssetCorrosionModel.Linear;
    /// <summary>내면 부식 모델 — 처음 값 선형(설명서 112쪽).</summary>
    public AssetCorrosionModel InnerModel { get; set; } = AssetCorrosionModel.Linear;

    /// <summary>
    /// 부식 계수 — 근거: 설명서 112쪽 «부식성장모델 변수 편집» 표(CIP · DIP/DCIP · SP 세 칸 · 숫자는 흐린 화면에서 확대해 읽음).
    /// 강관 누승 외면 k · n 은 화면 칸이 비어 읽지 못함 → NaN(확인 필요 · 이때는 선형으로 셈).
    /// </summary>
    public Dictionary<AssetBody, AssetCorrosionPair> Corrosion { get; set; } = new()
    {
        [AssetBody.Cip] = new() { Outer = new() { LinK = 0.086, PowK = 0.881, PowN = 0.281, ExpA = 0.030, ExpB = 1.406, ExpC = 0.863 },
                                  Inner = new() { LinK = 0.195, PowK = 1.516, PowN = 0.364, ExpA = 0.079, ExpB = 2.830, ExpC = 2.135 } },
        [AssetBody.Dip] = new() { Outer = new() { LinK = 0.086, PowK = 0.881, PowN = 0.281, ExpA = 0.030, ExpB = 1.406, ExpC = 0.863 },
                                  Inner = new() { LinK = 0.195, PowK = 1.516, PowN = 0.364, ExpA = 0.079, ExpB = 2.830, ExpC = 2.135 } },
        [AssetBody.Steel] = new() { Outer = new() { LinK = 0.057, PowK = double.NaN, PowN = double.NaN, ExpA = 0.000, ExpB = 1.736, ExpC = 1.737 },
                                    Inner = new() { LinK = 0.074, PowK = 1.874, PowN = 0.095, ExpA = 0.022, ExpB = 1.582, ExpC = 0.810 } },
    };

    /// <summary>
    /// 잔존 인장강도 직선식 σ = a − b·pc(kgf/cm² · pc = 부식깊이 ÷ 관두께 0~1) — 시편을 못 딸 때. 근거: 2021 부록5 그림 부록5-13(310쪽)
    /// CIP = −2367.2pc + 1938.1 · DIP = −3776.8pc + 4132.1 · SP = −4573.2pc + 4520.3(설명서 114쪽 화면 4132.10 · 4088.79 와 맞음).
    /// </summary>
    public Dictionary<AssetBody, (double A, double B)> StrengthLinear { get; set; } = new()
    {
        [AssetBody.Cip] = (1938.1, 2367.2),
        [AssetBody.Dip] = (4132.1, 3776.8),
        [AssetBody.Steel] = (4520.3, 4573.2),
    };

    /// <summary>
    /// 합성수지관 강도식 σ = α·10^[(log t + a − c/T) ÷ (d − b/T)] 계수 — 근거: 설명서 112쪽 «관종별 잔존강도 모델 변수(합성수지관)»
    /// (PVC · PE 같은 값 · b · c 는 소수 넷째 자리부터 화면에서 잘림). t = 시간(h) · T = 절대온도(K) · 결과 MPa 로 보고 α 로 kgf/cm² 로 바꿈 — 내 판단.
    /// 화면의 «보정계수 20 · 40년후 0.1» 칸은 뜻이 설명서에 없어 쓰지 않음(확인 필요).
    /// </summary>
    public double PlasticA { get; set; } = 143.456;
    public double PlasticB { get; set; } = 40529.263;
    public double PlasticC { get; set; } = 61556.343;
    public double PlasticD { get; set; } = 74.614;
    /// <summary>합성수지관 강도식 온도(℃) — 설명서 112쪽 «온도 20».</summary>
    public double PlasticTempC { get; set; } = 20;
    /// <summary>합성수지관 강도식 앞 계수 α — MPa → kgf/cm²(10.197). 근거 없음 — 내 판단.</summary>
    public double PlasticAlpha { get; set; } = 10.197;

    // ── 하중(2021 표 3-21 · 186쪽) ──
    /// <summary>흙의 단위중량 γ(kg/cm³) — 2021 표 3-21 «0.0018».</summary>
    public double SoilUnitWeight { get; set; } = 0.0018;
    /// <summary>되메움 흙의 내부마찰각 θ(°) — 2021 표 3-21 «30» · 굴착 사면 마찰각 θ' 도 같다고 봄(같은 표).</summary>
    public double SoilFrictionDeg { get; set; } = 30;
    /// <summary>굴착 폭 = 관 바깥지름 + 이 값(cm). 근거 없음 — 내 판단(양옆 30 cm).</summary>
    public double TrenchExtraCm { get; set; } = 60;
    /// <summary>차량하중을 넣을까 — 근거 없음 — 내 판단(보수적으로 늘 넣음).</summary>
    public bool TruckLoad { get; set; } = true;
    /// <summary>트럭 후륜(1륜) 하중 P(kg) — 2021 표 3-21 «9600».</summary>
    public double TruckWheelKg { get; set; } = 9600;
    /// <summary>점유폭에 나란한 트럭 대수 n — 2021 표 3-21 · 설명서 112쪽 «1».</summary>
    public int TruckCount { get; set; } = 1;
    /// <summary>후륜 중심간격 L(cm) — 2021 표 3-21 «175».</summary>
    public double WheelSpacingCm { get; set; } = 175;
    /// <summary>이웃 트럭 후륜 중심간격 C(cm) — 2021 표 3-21 «100».</summary>
    public double TruckGapCm { get; set; } = 100;
    /// <summary>후륜 접지폭 b(cm) — 2021 표 3-21 «50».</summary>
    public double WheelWidthCm { get; set; } = 50;
    /// <summary>차륜 접지장 a(cm) — 2021 표 3-21 «20».</summary>
    public double WheelLengthCm { get; set; } = 20;
    /// <summary>분산각 θ(°) — 2021 표 3-21 «45».</summary>
    public double SpreadDeg { get; set; } = 45;
    /// <summary>
    /// 충격계수 i — null 이면 토피 H 로: 1.5 m 미만 0.5 · 6.5 m 미만 0.65 − 0.1H · 그 밖 0.
    /// 근거 없음 — 일반 값(일본 수도시설설계지침 꼴로 알려진 규칙 · 2021 · 설명서 모두 값 없음) · 확인 필요.
    /// </summary>
    public double? ImpactFactor { get; set; }

    // ── 내압(2021 표 3-21) ──
    /// <summary>수충격압을 넣을까 — 2021 표 3-22 «Pt = ps + pd».</summary>
    public bool WaterHammer { get; set; } = true;
    /// <summary>최대 유속변화 V(cm/s) — 설명서 112쪽 «60».</summary>
    public double SurgeVelocityCms { get; set; } = 60;
    /// <summary>중력가속도 g(cm/s²) — 2021 표 3-21 · 설명서 112쪽 «980».</summary>
    public double GravityCms2 { get; set; } = 980;
    /// <summary>물의 비중 — 2021 표 3-21 «1.0».</summary>
    public double WaterSpecificGravity { get; set; } = 1.0;
    /// <summary>물의 탄성계수 k(kgf/cm²) — 2021 표 3-21 «2.1×10⁴».</summary>
    public double WaterBulkKgf { get; set; } = 21000;
    /// <summary>
    /// 관 탄성계수 E(kgf/cm²) — DIP 1,600,000 · SP 2,100,000(2021 표 3-21). CIP 1,000,000 · 합성수지관 30,000(PVC 꼴 · PE 는 약 9,000)은
    /// 근거 없음 — 일반 값 · 확인 필요.
    /// </summary>
    public Dictionary<AssetBody, double> Modulus { get; set; } = new()
    {
        [AssetBody.Dip] = 1_600_000, [AssetBody.Steel] = 2_100_000, [AssetBody.Cip] = 1_000_000, [AssetBody.Plastic] = 30_000,
    };

    // ── 응력(2021 표 3-22 · 187쪽) ──
    /// <summary>주철관 밑바닥 지지각 계수 Kf — 설명서 112쪽 화면 «0.16»(2021 표 3-22 는 값 없음).</summary>
    public double CastKf { get; set; } = 0.16;
    /// <summary>주철관 차량하중 계수 Kt — 2021 표 3-22 «관의 상단 0.076»(설명서 112쪽 «관정 0.076»).</summary>
    public double CastKt { get; set; } = 0.076;
    /// <summary>내압 + 외압 인장응력 σhb = σh + 이 값 × σb — 2021 표 3-23 «0.7»(설명서 128쪽 화면 값 106.961 + 0.7 × 18.692 = 120.045 와 맞음).</summary>
    public double CombinedBendFactor { get; set; } = 0.7;
    /// <summary>강관 형상계수 f — 2021 표 3-22 «1.5».</summary>
    public double SteelShapeFactor { get; set; } = 1.5;
    /// <summary>강관 지지각 휨모먼트 계수 Kb — 근거 없음 — 일반 값(지지각 90° 로 흔히 쓰는 값 · 2021 은 기호만) · 확인 필요.</summary>
    public double SteelKb { get; set; } = 0.157;
    /// <summary>강관 처짐 계수 Kx — 근거 없음 — 일반 값(지지각 90° · Spangler 표로 알려진 값 · 2021 은 기호만) · 확인 필요.</summary>
    public double SteelKx { get; set; } = 0.096;
    /// <summary>흙의 반력계수 E'(kgf/cm²) — 설명서 112쪽 «e' 70».</summary>
    public double SoilReactionKgf { get; set; } = 70;

    // ── 입력이 없을 때 ──
    /// <summary>매설깊이가 없을 때(m) — 근거 없음 — 일반 값(표준 토피 1.2 m) · 확인 필요.</summary>
    public double DefaultDepthM { get; set; } = 1.2;
    /// <summary>
    /// 내면 도장 · 라이닝 수명(년)이 관에 없을 때 — 강관 · 덕타일(라이닝) 30, 무라이닝 주철 0. 근거: 설명서 112쪽 «도장재 정보»
    /// (에폭시 · 콜타르에나멜 · 시멘트모르터 30년) · 114쪽 그림(내면 부식이 매설 30년 뒤부터 자람) — 관종별 고름은 내 판단.
    /// </summary>
    public double InnerLifeLined { get; set; } = 30;
    /// <summary>외면 도장 수명(년)이 관에 없을 때 — 강관 30(아스팔트 · 폴리에틸렌 30년 · 설명서 112쪽) · 주철 0(설명서 114쪽 표에서 외면 부식이 1년째부터 자람). 관종별 고름은 내 판단.</summary>
    public double OuterLifeSteel { get; set; } = 30;

    /// <summary>관 탄성계수 — 없으면 NaN.</summary>
    public double E(AssetBody b) => Modulus.TryGetValue(b, out var e) ? e : double.NaN;
}

/// <summary>응력 셈 결과(kgf/cm²) — 해당 없는 값은 NaN.</summary>
/// <param name="WaterHammerKgf">수충격압 pd.</param>
/// <param name="EarthKgf">토압(압력 꼴).</param>
/// <param name="TruckKgf">차량하중 Wt.</param>
/// <param name="HoopKgf">내압에 의한 원주방향 응력 σh.</param>
/// <param name="ExternalKgf">외압에 의한 응력 — 주철 σb(휨) · 강관 σr(원주방향).</param>
/// <param name="CombinedKgf">내압 + 외압 인장응력 σhb(주철만).</param>
public sealed record AssetStress(double WaterHammerKgf, double EarthKgf, double TruckKgf, double HoopKgf, double ExternalKgf, double CombinedKgf);

/// <summary>한 해의 물리적 모델 값.</summary>
public sealed record AssetPhysYear(int Year, double OuterMm, double InnerMm, double ResidualMm, double Ratio, double StrengthKgf,
    double SfInternal, double SfExternal, double SfCombined, double SfMin);

/// <summary>관 하나의 물리적 모델 결과.</summary>
public sealed class AssetPhysicalResult
{
    public string PipeName { get; init; } = "";
    public AssetBody Body { get; init; }
    /// <summary>분석 연도의 최소 안전계수 — 못 셌으면 null.</summary>
    public double? SfNow { get; init; }
    /// <summary>파손위험성 등급 1~3 · 0 = 못 냄. 근거: 설명서 110쪽 «2.5 < SF Ⅰ · 1.0~2.5 Ⅱ · ≤ 1.0 Ⅲ».</summary>
    public int Grade { get; init; }
    public string GradeText { get; init; } = "";
    public string Action { get; init; } = "";
    /// <summary>최소 안전계수가 처음 1.0 이하가 되는 해 — 셈 기간 안에 없으면 null.</summary>
    public int? FailYear { get; init; }
    /// <summary>물리적 잔존수명(년) = 파손 해 − 분석 연도(음수 = 이미 지남 · 설명서 111쪽 표 «−19»). 셈 기간 안에 없으면 null.</summary>
    public int? RemainingYears { get; init; }
    public string Note { get; init; } = "";
    public IReadOnlyList<AssetPhysYear> Years { get; init; } = Array.Empty<AssetPhysYear>();
}

/// <summary>간접평가 ② 물리적 모델 — 하중 · 응력(2021 표 3-21~3-23) · 부식 성장(설명서 112쪽) · 잔존강도(2021 부록5) → 안전계수 · 잔존수명.</summary>
public static class AssetPhysical
{
    /// <summary>수충격압 pd(kgf/cm²) = (a/g)(비중/1000)V · a = 4660×30.48 ÷ √(1 + k·d/(E·t)). 근거: 2021 표 3-21. d · t 는 cm.</summary>
    public static double WaterHammer(double dCm, double tCm, double eKgf, AssetPhysicalOptions o)
    {
        if (dCm <= 0 || tCm <= 0 || !(eKgf > 0)) return 0;
        double a = 4660 * 30.48 / Math.Sqrt(1 + o.WaterBulkKgf * dCm / (eKgf * tCm));
        return a / o.GravityCms2 * (o.WaterSpecificGravity / 1000.0) * o.SurgeVelocityCms;
    }

    /// <summary>
    /// Marston 계산상수 Cd = (1 − e^(−2Kr·μ'·H/Bd)) ÷ (2Kr·μ') · Kr = (1 − sinθ)/(1 + sinθ) · μ' = tanθ'. 근거: 2021 표 3-21.
    /// </summary>
    public static double MarstonCd(double hCm, double bdCm, AssetPhysicalOptions o)
    {
        double th = o.SoilFrictionDeg * Math.PI / 180;
        double kr = (1 - Math.Sin(th)) / (1 + Math.Sin(th));
        double mu = Math.Tan(th);
        double k = 2 * kr * mu;
        return k > 0 ? (1 - Math.Exp(-k * hCm / bdCm)) / k : hCm / bdCm;
    }

    /// <summary>
    /// 주철관 토압(압력 꼴 kgf/cm²) = Cd·γ·Bd. 2021 표 3-21 의 We = Cd·γ·Bd² 는 단위 길이당 하중(kgf/cm)이라 단위(kgf/cm²)와 맞지 않아
    /// Bd 로 나눈 꼴로 쓴다(일본 수도 설계식의 Janssen 꼴과 같음) — 내 판단 · 확인 필요.
    /// </summary>
    public static double EarthMarston(double hCm, double bdCm, AssetPhysicalOptions o)
        => hCm <= 0 || bdCm <= 0 ? 0 : MarstonCd(hCm, bdCm, o) * o.SoilUnitWeight * bdCm;

    /// <summary>강관 토압 Pe = γH(kgf/cm²). 근거: 2021 표 3-21 둘째 줄(강관).</summary>
    public static double EarthPrism(double hCm, AssetPhysicalOptions o) => Math.Max(0, hCm) * o.SoilUnitWeight;

    /// <summary>충격계수 i — 옵션에 값이 있으면 그것.</summary>
    public static double Impact(double hM, AssetPhysicalOptions o)
        => o.ImpactFactor ?? (hM < 1.5 ? 0.5 : hM < 6.5 ? 0.65 - 0.1 * hM : 0);

    /// <summary>
    /// 차량하중 Wt(kgf/cm²) = 2nP(1+i) ÷ {[nL + (n−1)C + b + 2H·tanθ](a + 2H·tanθ)}. 근거: 2021 표 3-21. H 는 cm.
    /// </summary>
    public static double Truck(double hCm, AssetPhysicalOptions o)
    {
        int n = Math.Max(1, o.TruckCount);
        double tan = Math.Tan(o.SpreadDeg * Math.PI / 180);
        double h = Math.Max(0, hCm);
        double width = n * o.WheelSpacingCm + (n - 1) * o.TruckGapCm + o.WheelWidthCm + 2 * h * tan;
        double len = o.WheelLengthCm + 2 * h * tan;
        return 2 * n * o.TruckWheelKg * (1 + Impact(h / 100, o)) / (width * len);
    }

    /// <summary>내압에 의한 원주방향 응력 σh = Pt·d ÷ 2t(kgf/cm²). 근거: 2021 표 3-22. d · t 는 cm.</summary>
    public static double Hoop(double pressureKgf, double dCm, double tCm) => tCm > 0 ? pressureKgf * dCm / (2 * tCm) : double.PositiveInfinity;

    /// <summary>주철관 외압 휨응력 σb = 6(Kf·We + Kt·Wt)R² ÷ t²(kgf/cm²). 근거: 2021 표 3-22. R · t 는 cm.</summary>
    public static double CastIronBending(double weKgf, double wtKgf, double rCm, double tCm, AssetPhysicalOptions o)
        => tCm > 0 ? 6 * (o.CastKf * weKgf + o.CastKt * wtKgf) * rCm * rCm / (tCm * tCm) : double.PositiveInfinity;

    /// <summary>
    /// 강관 외압 원주방향 응력 σ = 2/(fZ)·(We + Wt)·[Kb·R²·E·I + (0.06146Kb − 0.08303Kx)E'·R⁵] ÷ (E·I + 0.06146E'·R³) · Z = t²/6 · I = t³/12.
    /// 근거: 2021 표 3-22. R · t 는 cm.
    /// </summary>
    public static double SteelRing(double weKgf, double wtKgf, double rCm, double tCm, double eKgf, AssetPhysicalOptions o)
    {
        if (tCm <= 0) return double.PositiveInfinity;
        double z = tCm * tCm / 6, i = tCm * tCm * tCm / 12, ep = o.SoilReactionKgf, kb = o.SteelKb, kx = o.SteelKx;
        double num = kb * rCm * rCm * eKgf * i + (0.06146 * kb - 0.08303 * kx) * ep * Math.Pow(rCm, 5);
        double den = eKgf * i + 0.06146 * ep * rCm * rCm * rCm;
        return 2 / (o.SteelShapeFactor * z) * (weKgf + wtKgf) * num / den;
    }

    /// <summary>
    /// 관 한 곳의 응력 — 구경 · 처음 두께(수충격압 · 굴착 폭에 씀) · 잔존 두께(응력에 씀) · 매설깊이 · 운전수압.
    /// 잔존 두께로 응력을 세는 것은 설명서 114쪽 표(1992 → 2005 안전계수 줄어든 비)와 맞춘 것.
    /// </summary>
    public static AssetStress Stress(AssetBody body, double diameterMm, double nominalMm, double residualMm, double depthM, double pressureKgf, AssetPhysicalOptions o)
    {
        double d = diameterMm / 10, tn = nominalMm / 10, tr = Math.Max(residualMm, 0) / 10, h = Math.Max(0, depthM) * 100;
        double e = o.E(body);
        double pd = o.WaterHammer ? WaterHammer(d, tn, e, o) : 0;
        double hoop = Hoop(pressureKgf + pd, d, tr);
        if (body == AssetBody.Plastic) return new AssetStress(pd, double.NaN, double.NaN, hoop, double.NaN, double.NaN);   // 2021 표 3-21~3-23 주: 내압만
        double wt = o.TruckLoad ? Truck(h, o) : 0;
        double r = d / 2;
        if (body == AssetBody.Steel)
        {
            double pe = EarthPrism(h, o);
            return new AssetStress(pd, pe, wt, hoop, SteelRing(pe, wt, r, tr, e, o), double.NaN);
        }
        double bd = d + 2 * tn + o.TrenchExtraCm;
        double we = EarthMarston(h, bd, o);
        double bend = CastIronBending(we, wt, r, tr, o);
        return new AssetStress(pd, we, wt, hoop, bend, hoop + o.CombinedBendFactor * bend);
    }

    /// <summary>
    /// 잔존 인장강도(kgf/cm²) — 순금속 강도를 알면 × (1 − pc)(2021 부록5 309쪽) · 모르면 관종 직선식(310쪽) ·
    /// 합성수지관은 시간 강도식(설명서 112쪽). pc = 부식깊이 ÷ 관두께(0~1) · years = 매설 뒤 햇수.
    /// </summary>
    public static double ResidualStrength(AssetBody body, double ratio, double? netKgf, double years, AssetPhysicalOptions o)
    {
        double pc = Math.Clamp(ratio, 0, 1);
        if (netKgf is double net && net > 0) return net * (1 - pc);
        if (body == AssetBody.Plastic)
        {
            double hours = Math.Max(1, years * 8760);
            double tk = o.PlasticTempC + 273.15;
            double expo = (Math.Log10(hours) + o.PlasticA - o.PlasticC / tk) / (o.PlasticD - o.PlasticB / tk);
            return o.PlasticAlpha * Math.Pow(10, expo);
        }
        return o.StrengthLinear.TryGetValue(body, out var c) ? Math.Max(0, c.A - c.B * pc) : double.NaN;
    }

    /// <summary>최소 안전계수 → 파손위험성 등급. 근거: 설명서 110쪽 · 2021 195쪽.</summary>
    public static (int Grade, string Text, string Action) Grade(double minSf)
    {
        if (double.IsNaN(minSf)) return (0, "", "");
        if (minSf > 2.5) return (1, "Ⅰ 구조 양호", "계속 사용");
        if (minSf > 1.0) return (2, "Ⅱ 보강 필요", "갱생 · 보강 검토");
        return (3, "Ⅲ 교체", "교체");
    }

    /// <summary>안전계수 = 잔존강도 ÷ 응력(2021 표 3-23) — 셋(내압 · 외압 · 내압+외압)과 최소값.</summary>
    public static (double Internal, double External, double Combined, double Min) Safety(double strength, AssetStress s)
    {
        double F(double stress) => double.IsNaN(stress) ? double.NaN : stress <= 0 ? double.PositiveInfinity : strength / stress;
        double a = F(s.HoopKgf), b = F(s.ExternalKgf), c = F(s.CombinedKgf);
        double min = new[] { a, b, c }.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Min();
        return (a, b, c, min);
    }

    /// <summary>관 하나의 물리적 모델 — 매설 해부터 분석 연도 + 셈 기간까지 해마다.</summary>
    public static AssetPhysicalResult Run(AssetPipe p, AssetPhysicalOptions o)
    {
        var body = AssetMaterials.Body(p.Material);
        AssetPhysicalResult Fail(string note) => new() { PipeName = p.Name, Body = body, Note = note };
        if (body == AssetBody.None) return Fail("물리적 모델 없는 관종");
        if (p.InstallYear is null) return Fail("설치 연도 없음");
        if (p.WallThicknessMm is not double t0 || t0 <= 0) return Fail("관 두께 없음");
        if (p.DiameterMm <= 0) return Fail("구경 없음");
        if (p.MaxPressureKgf is not double ps) return Fail("수압 없음");

        var notes = new List<string>();
        double depth = p.DepthM ?? o.DefaultDepthM;
        if (p.DepthM is null) notes.Add($"매설깊이 없음 → {o.DefaultDepthM.ToString("0.0#", CultureInfo.InvariantCulture)} m");
        bool metal = body != AssetBody.Plastic;
        var cls = AssetMaterials.Classify(p.Material);
        double innerLife = p.InnerLiningLifeYears ?? (body == AssetBody.Steel || cls == AssetMaterial.CmlDip ? o.InnerLifeLined : 0);
        double outerLife = p.OuterCoatingLifeYears ?? (body == AssetBody.Steel ? o.OuterLifeSteel : 0);
        o.Corrosion.TryGetValue(body, out var cor);
        var outerModel = o.OuterModel; var innerModel = o.InnerModel;
        if (metal && cor != null)
        {
            if (double.IsNaN(cor.Outer.Depth(outerModel, 1))) { notes.Add("외면 부식 계수 없음 → 선형으로 셈"); outerModel = AssetCorrosionModel.Linear; }
            if (double.IsNaN(cor.Inner.Depth(innerModel, 1))) { notes.Add("내면 부식 계수 없음 → 선형으로 셈"); innerModel = AssetCorrosionModel.Linear; }
        }

        int y0 = p.InstallYear.Value;
        int yNow = Math.Max(o.AnalysisYear, y0);
        int yEnd = yNow + Math.Max(0, o.HorizonYears);
        var years = new List<AssetPhysYear>();
        int? fail = null;
        for (int y = y0; y <= yEnd; y++)
        {
            double age = y - y0;
            double outer = 0, inner = 0;
            if (metal && cor != null)
            {
                outer = cor.Outer.Depth(outerModel, age - outerLife);
                inner = cor.Inner.Depth(innerModel, age - innerLife);
            }
            double total = outer + inner;
            double resid = Math.Max(0, t0 - total);
            double ratio = Math.Min(1, total / t0);
            double strength = ResidualStrength(body, ratio, p.NetTensileKgf, age, o);
            var st = Stress(body, p.DiameterMm, t0, resid, depth, ps, o);
            var sf = resid <= 0 ? (0.0, 0.0, 0.0, 0.0) : Safety(strength, st);
            years.Add(new AssetPhysYear(y, outer, inner, resid, ratio, strength, sf.Item1, sf.Item2, sf.Item3, sf.Item4));
            if (fail is null && !double.IsNaN(sf.Item4) && sf.Item4 <= 1.0) fail = y;
        }
        var now = years.First(r => r.Year == yNow);
        var (g, text, act) = Grade(now.SfMin);
        if (fail is null) notes.Add($"{o.HorizonYears}년 안에 안전계수 1 아래로 안 내려감");
        return new AssetPhysicalResult
        {
            PipeName = p.Name, Body = body, SfNow = double.IsNaN(now.SfMin) ? null : now.SfMin, Grade = g, GradeText = text, Action = act,
            FailYear = fail, RemainingYears = fail - o.AnalysisYear, Note = string.Join(" · ", notes), Years = years,
        };
    }

    /// <summary>구간 요약 — 구간 안 관들 가운데 가장 나쁜 값(최소 안전계수 · 가장 짧은 잔존수명). 근거 없음 — 내 판단.</summary>
    public static (double? MinSf, int? MinRemaining, int Grade) SegmentWorst(AssetSegment s, IEnumerable<AssetPhysicalResult> results)
    {
        var rs = results.Where(r => s.PipeNames.Contains(r.PipeName) && r.SfNow.HasValue).ToList();
        if (rs.Count == 0) return (null, null, 0);
        double min = rs.Min(r => r.SfNow!.Value);
        int? rem = rs.Where(r => r.RemainingYears.HasValue).Select(r => r.RemainingYears).Min();
        return (min, rem, Grade(min).Grade);
    }
}

// ═══════════════════════════════════════════════ 간접평가 ③ 손익분기 분석 ═══════════════════════════════════════════════

/// <summary>파손(누수 복구) 한 건 — 관 이름 · 연도. 원인 거르기(자연 파손만 등)는 부르는 쪽에서.</summary>
public sealed record AssetBreak(string PipeName, int Year);

/// <summary>파손예측 모델 — GPBM · 선형 · 지수(설명서 117쪽 «분석방법»).</summary>
public enum AssetBreakModel { Gpbm, Linear, Exponential }

/// <summary>관경별 보수비용 한 줄(원/건) — 직접비 · 직접비+간접비.</summary>
public sealed record AssetRepairCostRow(double DiameterMm, double Direct, double Total);

/// <summary>관경별 교체비용 한 줄(원/m) — 관자재비 · 공사비(토사구간 · 도로구간).</summary>
public sealed record AssetReplaceCostRow(double DiameterMm, double Material, double SoilWork, double RoadWork);

/// <summary>손익분기 분석 옵션 — 할인율 · 모델 · 비용표. 모두 바꿀 수 있다.</summary>
public sealed class AssetBreakEvenOptions
{
    public int AnalysisYear { get; set; } = DateTime.Now.Year;
    /// <summary>할인율 R — 설명서 115쪽 «기본값 0.045».</summary>
    public double DiscountRate { get; set; } = 0.045;
    /// <summary>인플레이션율 i — 설명서 115쪽 «기본값 0.0».</summary>
    public double InflationRate { get; set; }
    /// <summary>파손예측 모델 — 처음 값 GPBM(설명서 118쪽 화면의 처음 고름).</summary>
    public AssetBreakModel Model { get; set; } = AssetBreakModel.Gpbm;
    /// <summary>자료 모은 기간(연도) — null = 파손 자료의 처음 · 끝 해.</summary>
    public int? DataFromYear { get; set; }
    public int? DataToYear { get; set; }
    /// <summary>이보다 파손이 적은 구간은 맞춤을 하지 않음 — 설명서 120쪽 표(0~1건 구간은 계수 칸이 빔)에서 2건으로 둠.</summary>
    public int MinBreaks { get; set; } = 2;
    /// <summary>보수비용에 간접비를 넣을까 — 설명서 119쪽 화면 «⊙ 직접비+간접비».</summary>
    public bool RepairWithIndirect { get; set; } = true;
    /// <summary>교체비용을 도로구간 값으로 — 설명서 119쪽 화면 «⊙ 도로구간».</summary>
    public bool OnRoad { get; set; } = true;
    /// <summary>비용을 추세식으로(아니면 관경별 표를 직선 보간) — 설명서 119쪽 화면 «⊙ 추세식».</summary>
    public bool UseTrend { get; set; } = true;
    /// <summary>보수비 추세식이 바뀌는 관경(mm) — 설명서 119쪽 «관경 600 이상 · 600 미만».</summary>
    public double RepairTrendSplitMm { get; set; } = 600;
    /// <summary>보수비 추세식(a·D² + b·D + c · 원/건) — 근거: 설명서 119쪽 화면(SP 탭).</summary>
    public (double A, double B, double C) RepairDirectSmall { get; set; } = (0.667, 1693.3, 181292);
    public (double A, double B, double C) RepairTotalSmall { get; set; } = (1.6702, 4630.1, 471674);
    public (double A, double B, double C) RepairDirectLarge { get; set; } = (8.0938, 3146.2, 982585);
    public (double A, double B, double C) RepairTotalLarge { get; set; } = (23.374, 8334.8, 3000000);
    /// <summary>교체비 추세식(원/m) — 근거: 설명서 119쪽 화면(DCIP 탭) 토사구간 · 도로구간.</summary>
    public (double A, double B, double C) ReplaceSoil { get; set; } = (0.4409, 199.28, 88370);
    public (double A, double B, double C) ReplaceRoad { get; set; } = (0.5912, 268.27, 217496);
    /// <summary>
    /// 보수비용 표(원/건) — 근거: 설명서 119쪽 화면(SP 탭 · 단위는 화면에 없어 원/건으로 봄 · 800 mm 줄은 화면 끝에서 잘려 «~로 보임»).
    /// 다른 관종 탭의 값은 설명서에 없어 모든 관종에 이 표를 쓴다(확인 필요).
    /// </summary>
    public List<AssetRepairCostRow> RepairTable { get; set; } = new()
    {
        new(80, 324870, 861209), new(100, 353435, 940807), new(150, 443642, 1186368), new(200, 556978, 1494064),
        new(250, 642173, 1729234), new(300, 757847, 2031156), new(350, 837691, 2240423), new(400, 981847, 2638377),
        new(450, 1068561, 2866929), new(500, 1197785, 3213852), new(600, 1947197, 5295945), new(700, 2247292, 6115963),
        new(800, 2826814, 7644290),
    };
    /// <summary>
    /// 교체비용 표(원/m) — 근거: 설명서 119쪽 화면(DCIP 탭 · 단위는 원/m 로 봄). 표로 셀 때 교체비 = 관자재비 + 공사비(내 판단).
    /// </summary>
    public List<AssetReplaceCostRow> ReplaceTable { get; set; } = new()
    {
        new(100, 32000, 79000, 280000), new(150, 49000, 90000, 300000), new(200, 63000, 98000, 319000), new(250, 82000, 108000, 340000),
        new(300, 103000, 117000, 359000), new(350, 127000, 132000, 395000), new(400, 151000, 150000, 424000), new(450, 177000, 167000, 452000),
        new(500, 206000, 182000, 477000), new(600, 259000, 214000, 530000), new(700, 332000, 244000, 581000), new(800, 411000, 290000, 648000),
    };
}

/// <summary>파손예측 맞춤 결과 — GPBM 계수 · 결정계수 R².</summary>
public sealed class AssetGpbmFit
{
    public double WF { get; init; }
    public double Alin { get; init; }
    public double Blin { get; init; }
    public double Aexp { get; init; }
    public double Bexp { get; init; }
    public double R2 { get; init; }
    /// <summary>맞춤에 쓴 점(매설 뒤 햇수, 누적 파손 건수).</summary>
    public IReadOnlyList<(double T, double N)> Points { get; init; } = Array.Empty<(double, double)>();

    /// <summary>누적 파손 건수 Nc(t) = WF·Bexp·e^(Aexp(t−t0)) + (1−WF)·[Blin + Alin(t−t0)](설명서 115쪽 · t0 = 0 매설 해).</summary>
    public double Predict(double t, double t0 = 0)
        => WF * Bexp * Math.Exp(Aexp * (t - t0)) + (1 - WF) * (Blin + Alin * (t - t0));
}

/// <summary>진단구간 하나의 손익분기 결과.</summary>
public sealed class AssetBreakEvenResult
{
    public string SegmentId { get; init; } = "";
    public double LengthM { get; init; }
    public int Breaks { get; init; }
    /// <summary>보수비용 C(원/건).</summary>
    public double RepairCostWon { get; init; }
    /// <summary>단위길이당 교체비용 F(원/m).</summary>
    public double ReplaceCostWonPerM { get; init; }
    /// <summary>한계파괴율 Brk_th(구간 전체 건/년).</summary>
    public double ThresholdRate { get; init; }
    public AssetGpbmFit? Fit { get; init; }
    /// <summary>경제적 최적 교체 시기 t*(매설 뒤 햇수 = 전체수명) — 못 셌거나 한계에 닿지 않으면 null.</summary>
    public double? OptimalAge { get; init; }
    /// <summary>경제적 잔존수명(년) = t* − 지금 매설연수.</summary>
    public double? RemainingYears { get; init; }
    /// <summary>잔존수명 등급 1~3 · 0 = 못 냄.</summary>
    public int Grade { get; init; }
    public string GradeText { get; init; } = "";
    public string Action { get; init; } = "";
    public string Note { get; init; } = "";
}

/// <summary>간접평가 ③ 손익분기 분석 — 한계파괴율(Loganathan 2002) · GPBM(Park 2002) · 경제적 교체시기(설명서 115~116쪽).</summary>
public static class AssetBreakEven
{
    /// <summary>한계파괴율 Brk_th = ln((1+R)/(1+i)) ÷ ln(1 + C/(F·L)) — 구간 전체의 건/년. 근거: 설명서 115쪽.</summary>
    public static double ThresholdRate(double discount, double inflation, double repairWon, double replaceWonPerM, double lengthM)
    {
        double fl = replaceWonPerM * lengthM;
        if (fl <= 0 || repairWon <= 0) return double.NaN;
        return Math.Log((1 + discount) / (1 + inflation)) / Math.Log(1 + repairWon / fl);
    }

    /// <summary>
    /// 경제적 교체시기 t* = (1/Aexp)·ln{[Brk − (1−WF)·Alin] ÷ [WF·Aexp·Bexp·e^(−Aexp·t0)]}. 근거: 설명서 116쪽.
    /// 선형 부분만으로 이미 한계를 넘으면 t0(지금 바로) · 파손율이 끝내 한계에 닿지 않으면 null.
    /// </summary>
    public static double? OptimalTime(double brk, double wf, double alin, double aexp, double bexp, double t0 = 0)
    {
        if (double.IsNaN(brk)) return null;
        double linRate = (1 - wf) * alin;
        double den = wf * aexp * bexp * Math.Exp(-aexp * t0);
        if (!(den > 0) || !(aexp > 0))
            return linRate >= brk ? t0 : null;                   // 지수 부분이 없거나 줄어듦 — 파손율이 늘지 않는다
        double num = brk - linRate;
        if (num <= 0) return t0;
        return Math.Log(num / den) / aexp;
    }

    /// <summary>
    /// 누적 파손 점들에 모델을 맞춘다 — 선형은 최소제곱 · 지수는 ln N 에 최소제곱(N &gt; 0 인 점) · GPBM 의 WF 는 두 곡선을 섞는 최소제곱(0~1).
    /// 맞춤 방법은 설명서에 없음 — 근거 없음 — 내 판단.
    /// </summary>
    public static AssetGpbmFit Fit(IReadOnlyList<(double T, double N)> pts, AssetBreakModel model)
    {
        var (alin, blin) = LineFit(pts.Select(p => (p.T, p.N)).ToList());
        var pos = pts.Where(p => p.N > 0).Select(p => (p.T, Math.Log(p.N))).ToList();
        double aexp = 0, bexp = 0;
        if (pos.Count >= 2 && pos.Select(p => p.T).Distinct().Count() >= 2)
        {
            var (sl, ic) = LineFit(pos);
            aexp = sl; bexp = Math.Exp(ic);
        }
        double wf = model switch { AssetBreakModel.Linear => 0, AssetBreakModel.Exponential => 1, _ => 0 };
        if (model == AssetBreakModel.Gpbm && bexp > 0)
        {
            double sxy = 0, sxx = 0;
            foreach (var (t, n) in pts)
            {
                double e = bexp * Math.Exp(aexp * t), l = blin + alin * t;
                sxy += (n - l) * (e - l); sxx += (e - l) * (e - l);
            }
            wf = sxx > 0 ? Math.Clamp(sxy / sxx, 0, 1) : 0;
        }
        var fit = new AssetGpbmFit { WF = wf, Alin = alin, Blin = blin, Aexp = aexp, Bexp = bexp, Points = pts.ToList() };
        double mean = pts.Count > 0 ? pts.Average(p => p.N) : 0;
        double sst = pts.Sum(p => (p.N - mean) * (p.N - mean));
        double sse = pts.Sum(p => (p.N - fit.Predict(p.T)) * (p.N - fit.Predict(p.T)));
        return new AssetGpbmFit { WF = wf, Alin = alin, Blin = blin, Aexp = aexp, Bexp = bexp, Points = fit.Points, R2 = sst > 0 ? 1 - sse / sst : 1 };
    }

    private static (double Slope, double Intercept) LineFit(IReadOnlyList<(double X, double Y)> pts)
    {
        if (pts.Count == 0) return (0, 0);
        double mx = pts.Average(p => p.X), my = pts.Average(p => p.Y);
        double sxx = pts.Sum(p => (p.X - mx) * (p.X - mx));
        if (sxx <= 0) return (0, my);
        double slope = pts.Sum(p => (p.X - mx) * (p.Y - my)) / sxx;
        return (slope, my - slope * mx);
    }

    /// <summary>보수비용 C(원/건) — 추세식 또는 관경별 표 직선 보간(밖은 끝 값).</summary>
    public static double RepairCost(double dMm, AssetBreakEvenOptions o)
    {
        if (o.UseTrend)
        {
            bool large = dMm >= o.RepairTrendSplitMm;
            var c = o.RepairWithIndirect ? (large ? o.RepairTotalLarge : o.RepairTotalSmall) : (large ? o.RepairDirectLarge : o.RepairDirectSmall);
            return c.A * dMm * dMm + c.B * dMm + c.C;
        }
        return Interp(o.RepairTable.Select(r => (r.DiameterMm, o.RepairWithIndirect ? r.Total : r.Direct)).ToList(), dMm);
    }

    /// <summary>교체비용 F(원/m) — 추세식(도로 · 토사) 또는 관경별 표의 관자재비 + 공사비(내 판단) 직선 보간.</summary>
    public static double ReplaceCost(double dMm, AssetBreakEvenOptions o)
    {
        if (o.UseTrend)
        {
            var c = o.OnRoad ? o.ReplaceRoad : o.ReplaceSoil;
            return c.A * dMm * dMm + c.B * dMm + c.C;
        }
        return Interp(o.ReplaceTable.Select(r => (r.DiameterMm, r.Material + (o.OnRoad ? r.RoadWork : r.SoilWork))).ToList(), dMm);
    }

    private static double Interp(List<(double X, double Y)> rows, double x)
    {
        if (rows.Count == 0) return double.NaN;
        rows = rows.OrderBy(r => r.X).ToList();
        if (x <= rows[0].X) return rows[0].Y;
        if (x >= rows[^1].X) return rows[^1].Y;
        for (int i = 1; i < rows.Count; i++)
            if (x <= rows[i].X)
            {
                var (x0, y0) = rows[i - 1]; var (x1, y1) = rows[i];
                return x1 > x0 ? y0 + (y1 - y0) * (x - x0) / (x1 - x0) : y1;
            }
        return rows[^1].Y;
    }

    /// <summary>경제적 잔존수명 → 등급. 근거: 설명서 116쪽 «10 &lt; Ⅰ 계속 사용 · 5~10 Ⅱ 5년 뒤 재진단 · ≤ 5 Ⅲ 단기 교체».</summary>
    public static (int Grade, string Text, string Action) Grade(double? remainingYears)
    {
        if (remainingYears is not double r) return (1, "Ⅰ 계속 사용", "계속 사용");   // 파손율이 한계에 닿지 않음
        if (r > 10) return (1, "Ⅰ 계속 사용", "계속 사용");
        if (r > 5) return (2, "Ⅱ 다시 진단", "5년 뒤 다시 진단");
        return (3, "Ⅲ 빨리 교체", "단기 교체");
    }

    /// <summary>
    /// 진단구간마다 손익분기 분석 — 구간의 파손을 해마다 누적해 모델을 맞추고(시간 = 매설 뒤 햇수 · t0 = 0)
    /// 한계파괴율에 닿는 해를 경제적 교체시기로. 개별관로 분석은 <see cref="AssetSegmenter.OnePerPipe"/> 로 구간을 만들어 넣는다.
    /// </summary>
    public static IReadOnlyList<AssetBreakEvenResult> Run(IReadOnlyList<AssetSegment> segments, IEnumerable<AssetBreak> breaks, AssetBreakEvenOptions o)
    {
        var all = breaks.ToList();
        int from = o.DataFromYear ?? (all.Count > 0 ? all.Min(b => b.Year) : o.AnalysisYear);
        int to = o.DataToYear ?? (all.Count > 0 ? all.Max(b => b.Year) : o.AnalysisYear);
        var res = new List<AssetBreakEvenResult>();
        foreach (var s in segments)
        {
            var names = new HashSet<string>(s.PipeNames, StringComparer.Ordinal);
            var bs = all.Where(b => names.Contains(b.PipeName) && b.Year >= from && b.Year <= to).ToList();
            double c = RepairCost(s.MeanDiameterMm, o), f = ReplaceCost(s.MeanDiameterMm, o);
            double brk = ThresholdRate(o.DiscountRate, o.InflationRate, c, f, s.LengthM);
            AssetBreakEvenResult Partial(string note) => new()
            {
                SegmentId = s.Id, LengthM = s.LengthM, Breaks = bs.Count, RepairCostWon = c, ReplaceCostWonPerM = f, ThresholdRate = brk, Note = note,
            };
            if (s.MeanInstallYear is not int y0) { res.Add(Partial("설치 연도 없음")); continue; }
            if (bs.Count < o.MinBreaks) { res.Add(Partial($"파손 {bs.Count}건 — {o.MinBreaks}건 이상 있어야 셈")); continue; }
            if (double.IsNaN(brk)) { res.Add(Partial("비용 · 길이 없음")); continue; }

            var pts = new List<(double T, double N)>();
            for (int y = from; y <= to; y++) pts.Add((y - y0, bs.Count(b => b.Year <= y)));
            var fit = Fit(pts, o.Model);
            double? tStar = OptimalTime(brk, fit.WF, fit.Alin, fit.Aexp, fit.Bexp, 0);
            double ageNow = o.AnalysisYear - y0;
            double? remain = tStar - ageNow;
            var (g, text, act) = Grade(remain);
            res.Add(new AssetBreakEvenResult
            {
                SegmentId = s.Id, LengthM = s.LengthM, Breaks = bs.Count, RepairCostWon = c, ReplaceCostWonPerM = f, ThresholdRate = brk,
                Fit = fit, OptimalAge = tStar, RemainingYears = remain, Grade = g, GradeText = text, Action = act,
                Note = tStar is null ? "파손율이 한계에 닿지 않음" : "",
            });
        }
        return res;
    }
}

// ═══════════════════════════════════════════════ 직접평가 ═══════════════════════════════════════════════

/// <summary>구조 판정에 무엇을 쓸까 — 관경으로 저절로 · 부식깊이비율 · 안전계수 · 둘 중 나쁜 쪽.</summary>
public enum AssetDirectBasis { Auto, CorrosionRatio, SafetyFactor, Worse }

/// <summary>직접평가 입력 — 현장조사 값. null = 조사 안 함.</summary>
public sealed class AssetDirectInput
{
    public string PipeName { get; set; } = "";
    public string Material { get; set; } = "";
    public double DiameterMm { get; set; }
    /// <summary>실측 관두께 tg(mm · 평균).</summary>
    public double? ThicknessMm { get; set; }
    /// <summary>외면 최대부식깊이 pec(mm).</summary>
    public double? OuterPitMm { get; set; }
    /// <summary>내면 최대부식깊이 pic(mm).</summary>
    public double? InnerPitMm { get; set; }
    /// <summary>안전계수(내압 또는 외압 가운데 최소) — 없으면 부식깊이비율로만 본다(<see cref="AssetPhysical"/> 로 셀 수 있음).</summary>
    public double? SafetyFactor { get; set; }
    /// <summary>내면 도장재(강관) · CML(덕타일) 상태가 좋은가.</summary>
    public bool? LiningGood { get; set; }
    /// <summary>강관 내면 도장재 박리비율(%).</summary>
    public double? PeelRatioPct { get; set; }
    /// <summary>CML 중성화율(% · 상하좌우 가운데 가장 큰 값).</summary>
    public double? CmlNeutralPct { get; set; }
    /// <summary>수질영향(탁질 · 적수 · 이물질) 또는 수질민원이 있는가.</summary>
    public bool WaterIssue { get; set; }
    /// <summary>연결부 이격(드로우 · mm) — 유리섬유관 · 콘크리트관. 누수 없이 0.</summary>
    public double? JointDrawMm { get; set; }
    /// <summary>콘크리트관 커버코트 두께(mm).</summary>
    public double? CoverCoatMm { get; set; }
    /// <summary>콘크리트관 인장응력의 허용응력 초과율(% · 0 이하 = 허용 안).</summary>
    public double? TensileOverPct { get; set; }
    /// <summary>콘크리트관 압축응력의 기준 초과율(%).</summary>
    public double? CompressiveOverPct { get; set; }
}

/// <summary>직접평가 기준 — 모두 바꿀 수 있다.</summary>
public sealed class AssetDirectOptions
{
    /// <summary>구조 판정 근거 — 처음 값 저절로(소구경은 부식깊이 · 중대구경은 안전계수 · 2021 그림 2-21 · 표 3-24~3-26 주).</summary>
    public AssetDirectBasis Basis { get; set; } = AssetDirectBasis.Auto;
    /// <summary>강관은 이 구경 이하를 부식깊이비율로 — 2021 표 3-24 주1 «300 이하 부식깊이비율 · 300 초과 안전계수»(183쪽 글 «강관 300 이상 안전계수»와 1 mm 어긋남 — 표를 따름).</summary>
    public double SteelRatioMaxMm { get; set; } = 300;
    /// <summary>주철관종은 이 구경 이하를 부식깊이비율로 — 2021 표 3-25 주3 · 3-26 주2 «200 이하».</summary>
    public double CastRatioMaxMm { get; set; } = 200;
    /// <summary>강관 부식깊이비율 경계(%) — Ⅲ 미만 35 · Ⅳ 미만 50. 근거: 2021 표 3-24 · 그림 3-41.</summary>
    public double SteelRatioIII { get; set; } = 35;
    public double SteelRatioIV { get; set; } = 50;
    /// <summary>주철관종 부식깊이비율 경계(%) — Ⅲ 50 · Ⅳ 미만 65. 근거: 2021 표 3-25 · 3-26.</summary>
    public double CastRatioIII { get; set; } = 50;
    public double CastRatioIV { get; set; } = 65;
    /// <summary>
    /// 덕타일(라이닝)은 부식깊이비율 50 % 를 Ⅲ 에 넣는다(표 3-25 «50% 이하» · 그림 3-42 «Pcd≤50%»). 무라이닝 주철은 표 3-26 «50% 미만»이라 Ⅳ.
    /// </summary>
    public bool CmlDipRatioIIIInclusive { get; set; } = true;
    /// <summary>외면 부식깊이비율이 이 값(%) 이상이면 주철관종은 늘 Ⅴ — 2021 표 3-25 · 3-26 · 설명서 122쪽 «모든 등급에서 외면 50% 이상».</summary>
    public double CastOuterReplacePct { get; set; } = 50;
    /// <summary>안전계수 경계 — 2.5 초과 Ⅲ · 1.0 초과 Ⅳ · 그 밖 Ⅴ(2021 표 3-24~3-26).</summary>
    public double SfIII { get; set; } = 2.5;
    public double SfV { get; set; } = 1.0;
    /// <summary>합성수지관 · 유리섬유관 교체 안전계수(이하) — 2021 표 3-27 · 3-28 «SF ≤ 1.5».</summary>
    public double PlasticSfV { get; set; } = 1.5;
    /// <summary>강관 박리비율 경계(%) — 이 값 미만이면 Ⅱ(세척). 근거: 2021 그림 3-41 «10%미만 → Ⅱ · 10%이상 → 안전율 · 부식깊이».</summary>
    public double SteelPeelPct { get; set; } = 10;
    /// <summary>콘크리트관 커버코트 기준(mm) — 2021 그림 3-46 «12 mm».</summary>
    public double ConcreteCoverMm { get; set; } = 12;
    /// <summary>콘크리트관 연결부 유출 기준(mm) — 2021 그림 3-46 «18 mm 기준».</summary>
    public double ConcreteDrawMm { get; set; } = 18;
    /// <summary>
    /// 유리섬유관 허용 드로우(mm) — (이 구경 이상, 허용값). 근거: 2021 표 3-28(193쪽) «150~200 18 · 250 20 · 300~350 30 · 400~500 40 ·
    /// 600~1,650 50 · 1,800~2,400 80 · 최소 18 mm». 표 사이의 빈 구경은 아래 칸 값 · 150 미만은 18 — 내 판단.
    /// </summary>
    public List<(double FromMm, double DrawMm)> GrpDraw { get; set; } = new() { (0, 18), (250, 20), (300, 30), (400, 40), (600, 50), (1800, 80) };
}

/// <summary>직접평가 결과 — 5등급.</summary>
public sealed class AssetDirectResult
{
    public string PipeName { get; init; } = "";
    public AssetMaterial Material { get; init; }
    /// <summary>등급 1~5(Ⅰ~Ⅴ) · 0 = 판정 못 함.</summary>
    public int Grade { get; init; }
    public string GradeText { get; init; } = "";
    public string Action { get; init; } = "";
    /// <summary>판정에 쓴 근거 한 줄(«부식깊이비율 40%» 꼴).</summary>
    public string Basis { get; init; } = "";
    /// <summary>부식깊이비율 Pcd(%).</summary>
    public double? Pcd { get; init; }
    /// <summary>외면 부식깊이비율 Pecd(%).</summary>
    public double? Pecd { get; init; }
    public double? SafetyFactor { get; init; }
    public string Note { get; init; } = "";
}

/// <summary>관 상태 직접평가 — 관종별 5등급 판단(2021 표 3-24~3-29 · 그림 3-41~3-46 · 설명서 121~122쪽).</summary>
public static class AssetDirect
{
    /// <summary>부식깊이비율 Pcd(%) = {1 − (tg − pec − pic)/tg} × 100 · (pec + pic) ≥ tg 면 100. 근거: 2021 183쪽.</summary>
    public static double CorrosionRatio(double tg, double pec, double pic)
        => tg <= 0 ? double.NaN : pec + pic >= tg ? 100 : (1 - (tg - pec - pic) / tg) * 100;

    /// <summary>외면 부식깊이비율 Pecd(%) = {1 − (tg − pec)/tg} × 100. 근거: 2021 183쪽.</summary>
    public static double OuterCorrosionRatio(double tg, double pec)
        => tg <= 0 ? double.NaN : pec >= tg ? 100 : (1 - (tg - pec) / tg) * 100;

    /// <summary>유리섬유관 허용 드로우(mm).</summary>
    public static double GrpAllowableDrawMm(double dMm, AssetDirectOptions o)
        => o.GrpDraw.OrderBy(r => r.FromMm).Where(r => dMm >= r.FromMm).Select(r => r.DrawMm).DefaultIfEmpty(o.GrpDraw.Min(r => r.DrawMm)).Last();

    /// <summary>등급 이름 · 할 일(2021 표 3-24~3-29 개량방안).</summary>
    public static (string Text, string Action) GradeText(int g, AssetMaterial m) => g switch
    {
        1 => ("Ⅰ 상태 양호", "계속 사용"),
        2 => ("Ⅱ 세척", "세척"),
        3 => ("Ⅲ 갱생", m == AssetMaterial.Steel ? "갱생 · 전기방식" : "갱생"),
        4 => ("Ⅳ 갱생 또는 교체", m == AssetMaterial.Steel ? "갱생 · 교체 · 전기방식" : "갱생 · 교체"),
        5 => ("Ⅴ 교체", "교체"),
        _ => ("", ""),
    };

    /// <summary>현장조사 값으로 직접평가 등급을 낸다.</summary>
    public static AssetDirectResult Evaluate(AssetDirectInput x, AssetDirectOptions o)
    {
        var cls = AssetMaterials.Classify(x.Material);
        double? pcd = null, pecd = null;
        if (x.ThicknessMm is double tg && tg > 0 && (x.OuterPitMm.HasValue || x.InnerPitMm.HasValue))
        {
            pcd = CorrosionRatio(tg, x.OuterPitMm ?? 0, x.InnerPitMm ?? 0);
            if (x.OuterPitMm is double pec) pecd = OuterCorrosionRatio(tg, pec);
        }
        double? sf = x.SafetyFactor;
        var notes = new List<string>();
        string basis = "";

        AssetDirectResult Done(int g)
        {
            var (t, a) = GradeText(g, cls);
            return new AssetDirectResult
            {
                PipeName = x.PipeName, Material = cls, Grade = g, GradeText = t, Action = a, Basis = basis,
                Pcd = pcd, Pecd = pecd, SafetyFactor = sf, Note = string.Join(" · ", notes),
            };
        }
        string P(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

        // 구조 판정(Ⅲ~Ⅴ) — 부식깊이비율 또는 안전계수
        int Structural(double ratioIII, double ratioIV, bool ratioIIIInclusive, double ratioMaxMm)
        {
            int? byRatio = null, bySf = null;
            if (pcd is double r) byRatio = (ratioIIIInclusive ? r <= ratioIII : r < ratioIII) ? 3 : r < ratioIV ? 4 : 5;
            if (sf is double s) bySf = s > o.SfIII ? 3 : s > o.SfV ? 4 : 5;
            var mode = o.Basis;
            if (mode == AssetDirectBasis.Auto) mode = x.DiameterMm <= ratioMaxMm ? AssetDirectBasis.CorrosionRatio : AssetDirectBasis.SafetyFactor;
            if (mode == AssetDirectBasis.CorrosionRatio && byRatio is null && bySf.HasValue) { notes.Add("부식깊이 없음 → 안전계수로"); mode = AssetDirectBasis.SafetyFactor; }
            if (mode == AssetDirectBasis.SafetyFactor && bySf is null && byRatio.HasValue) { notes.Add("안전계수 없음 → 부식깊이로"); mode = AssetDirectBasis.CorrosionRatio; }
            switch (mode)
            {
                case AssetDirectBasis.CorrosionRatio when byRatio.HasValue:
                    basis = $"부식깊이비율 {P(pcd!.Value)}%"; return byRatio.Value;
                case AssetDirectBasis.SafetyFactor when bySf.HasValue:
                    basis = $"안전계수 {sf!.Value.ToString("0.##", CultureInfo.InvariantCulture)}"; return bySf.Value;
                case AssetDirectBasis.Worse when byRatio.HasValue || bySf.HasValue:
                    basis = string.Join(" · ", new[] { pcd.HasValue ? $"부식깊이비율 {P(pcd.Value)}%" : "", sf.HasValue ? $"안전계수 {sf.Value.ToString("0.##", CultureInfo.InvariantCulture)}" : "" }.Where(s => s.Length > 0));
                    return Math.Max(byRatio ?? 0, bySf ?? 0);
            }
            return 0;
        }

        switch (cls)
        {
            case AssetMaterial.Steel:
            {
                if (x.LiningGood == true) { basis = "내면 도장 양호"; return Done(x.WaterIssue ? 2 : 1); }
                if (x.PeelRatioPct is double peel && peel < o.SteelPeelPct) { basis = $"박리비율 {P(peel)}%"; return Done(2); }
                int g = Structural(o.SteelRatioIII, o.SteelRatioIV, false, o.SteelRatioMaxMm);
                if (g == 0)
                {
                    if (x.LiningGood is null && x.PeelRatioPct is null) { notes.Add("조사 값 부족"); return Done(0); }
                    notes.Add("부식깊이 · 안전계수 없음"); return Done(0);
                }
                return Done(g);
            }
            case AssetMaterial.CmlDip:
            {
                bool? good = x.LiningGood ?? (x.CmlNeutralPct is double n ? n < 100 : (bool?)null);
                if (good == true) { basis = x.CmlNeutralPct is double nn ? $"CML 중성화 {P(nn)}%" : "CML 양호"; return Done(x.WaterIssue ? 2 : 1); }
                int g = Structural(o.CastRatioIII, o.CastRatioIV, o.CmlDipRatioIIIInclusive, o.CastRatioMaxMm);
                if (pecd is double pe && pe >= o.CastOuterReplacePct) { basis = $"외면 부식깊이비율 {P(pe)}%"; return Done(5); }
                if (g == 0) notes.Add(good is null ? "조사 값 부족" : "부식깊이 · 안전계수 없음");
                return Done(g);
            }
            case AssetMaterial.CipDip:
            {
                int g = Structural(o.CastRatioIII, o.CastRatioIV, false, o.CastRatioMaxMm);
                if (pecd is double pe && pe >= o.CastOuterReplacePct) { basis = $"외면 부식깊이비율 {P(pe)}%"; return Done(5); }
                if (g == 0) notes.Add("부식깊이 · 안전계수 없음");
                return Done(g);
            }
            case AssetMaterial.NonMetal:
            {
                if (sf is double s && s <= o.PlasticSfV) { basis = $"안전계수 {s.ToString("0.##", CultureInfo.InvariantCulture)}"; return Done(5); }
                if (sf is null) notes.Add("안전계수 없음 — 수질만 봄");
                basis = x.WaterIssue ? "수질 문제 있음" : "수질 문제 없음";
                return Done(x.WaterIssue ? 2 : 1);
            }
            case AssetMaterial.Grp:
            {
                if (sf is double s && s <= o.PlasticSfV) { basis = $"안전계수 {s.ToString("0.##", CultureInfo.InvariantCulture)}"; return Done(5); }
                if (sf is null) notes.Add("안전계수 없음");
                double allow = GrpAllowableDrawMm(x.DiameterMm, o);
                if (x.JointDrawMm is double dr && dr > allow) { basis = $"연결부 이격 {P(dr)} mm > {P(allow)} mm"; return Done(4); }
                basis = x.WaterIssue ? "수질 문제 있음" : "수질 문제 없음";
                return Done(x.WaterIssue ? 2 : 1);
            }
            case AssetMaterial.Concrete:
            {
                // 2021 그림 3-46 · 표 3-29: 커버코트 12 mm 미만이면 응력 허용기준부터 — 인장 10% 넘게 초과 또는 압축 25% 넘게 초과 Ⅴ ·
                // 인장이 허용을 넘거나 압축 10% 넘게 초과 Ⅳ · 아니면 연결부 유출(18 mm): 없음 Ⅰ · 기준 이하 Ⅱ · 기준 넘음 Ⅳ.
                if (x.CoverCoatMm is double cc && cc < o.ConcreteCoverMm)
                {
                    double ten = x.TensileOverPct ?? double.NaN, com = x.CompressiveOverPct ?? double.NaN;
                    if (double.IsNaN(ten) && double.IsNaN(com)) { notes.Add("응력 초과율 없음"); return Done(0); }
                    if (ten > 10 || com > 25) { basis = "응력 기준 크게 넘음"; return Done(5); }
                    if (ten > 0 || com > 10) { basis = "응력 기준 넘음"; return Done(4); }
                }
                if (x.JointDrawMm is double d)
                {
                    if (d > o.ConcreteDrawMm) { basis = $"연결부 유출 {P(d)} mm"; return Done(4); }
                    if (d > 0) { basis = $"연결부 유출 {P(d)} mm"; return Done(2); }
                    basis = "연결부 유출 없음"; return Done(1);
                }
                if (x.CoverCoatMm is null) { notes.Add("조사 값 부족"); return Done(0); }
                basis = "연결부 유출 값 없음"; return Done(1);
            }
            default:
                notes.Add("판단표 없는 관종");
                return Done(0);
        }
    }
}
