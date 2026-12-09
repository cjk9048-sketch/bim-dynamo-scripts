using System.Text.Json;
using System.Text.Json.Serialization;

namespace DH.Pipe.Core.Model;

/// <summary>관로 용도 — 이격 거리 · 소화전 여부가 달라진다(KDS 57).</summary>
public enum PipeUse
{
    /// <summary>도수 · 송수관(다른 매설물과 0.5 m).</summary>
    Transmission = 0,
    /// <summary>배수관(0.3 m · 소화전).</summary>
    Distribution = 1,
}

/// <summary>관 한 종류.</summary>
public sealed class PipeSpec
{
    /// <summary>관종: DCIP(덕타일 주철관) · SP(도복장 강관) · 기타.</summary>
    public string Material { get; set; } = "DCIP";
    /// <summary>호칭경(mm).</summary>
    public int Dn { get; set; } = 300;
    /// <summary>바깥지름(m).</summary>
    public double Od { get; set; } = 0.326;
    /// <summary>관 두께(m).</summary>
    public double Wall { get; set; } = 0.008;
    /// <summary>한 본 길이(m).</summary>
    public double UnitLength { get; set; } = 6.0;

    [JsonIgnore] public double Id => Od - 2 * Wall;
    [JsonIgnore] public string Name => $"{Material} D{Dn}";

    public PipeSpec Clone() => (PipeSpec)MemberwiseClone();
}

/// <summary>관 규격표. 값의 출처를 줄마다 적는다(짐작 값 금지).</summary>
public static class PipeCatalog
{
    // 덕타일 주철관 2종관: 호칭경 → (실바깥지름 mm, 관 두께 mm). 출처 = 참고자료\주철관 규격표.xlsx «상수 2종관»(덕타일 주철관 핸드북 75쪽).
    // 1100 의 1144 는 핸드북 값 그대로(ISO 2531 은 1152 로 알려져 있어 확인 필요).
    private static readonly (int Dn, double De, double E)[] Dcip =
    {
        (80, 98, 6.7), (100, 118, 6.8), (125, 144, 6.9), (150, 170, 7.0), (200, 222, 7.1), (250, 274, 7.5),
        (300, 326, 8.0), (350, 378, 8.5), (400, 429, 9.0), (450, 480, 9.5), (500, 532, 10.0), (600, 635, 11.0),
        (700, 738, 12.0), (800, 842, 13.0), (900, 945, 14.0), (1000, 1048, 15.0), (1100, 1144, 16.0), (1200, 1255, 17.0),
    };

    // 도복장 강관: 호칭경 → (바깥지름 mm, 두께 mm). 바깥지름 = KS D 3565 표준 값(인치 계열).
    // 두께는 현장 샘플 A 산출서의 «D500 ~ 700 t6 · D900 t7»만 확인 — 나머지는 임시 값(사용자가 구간에서 고칠 것).
    private static readonly (int Dn, double De, double E)[] Sp =
    {
        (80, 89.1, 4.2), (100, 114.3, 4.5), (150, 165.2, 5.0), (200, 216.3, 5.8), (250, 267.4, 6.0), (300, 318.5, 6.0),
        (350, 355.6, 6.0), (400, 406.4, 6.0), (450, 457.2, 6.0), (500, 508.0, 6.0), (600, 609.6, 6.0), (700, 711.2, 6.0),
        (800, 812.8, 7.0), (900, 914.4, 7.0), (1000, 1016.0, 8.0), (1100, 1117.6, 8.0), (1200, 1219.2, 9.0),
        (1350, 1371.6, 10.0), (1500, 1524.0, 11.0), (1650, 1676.4, 12.0), (1800, 1828.8, 13.0), (2000, 2032.0, 15.0),
    };

    public static IReadOnlyList<string> Materials { get; } = new[] { "DCIP", "SP", "기타" };

    public static IReadOnlyList<int> Sizes(string material)
        => (material == "SP" ? Sp : Dcip).Select(r => r.Dn).ToArray();

    /// <summary>규격표에서 관을 만든다. 표에 없는 관경은 가장 가까운 큰 규격.</summary>
    public static PipeSpec Make(string material, int dn)
    {
        if (material == "SP") return FromTable(Sp, "SP", dn, 6.1);
        if (material == "DCIP") return FromTable(Dcip, "DCIP", dn, 6.0);
        // 기타: 외경 = 호칭경 · 두께 0(사용자가 고침)
        return new PipeSpec { Material = material, Dn = dn, Od = dn / 1000.0, Wall = 0, UnitLength = 6.0 };
    }

    private static PipeSpec FromTable((int Dn, double De, double E)[] t, string mat, int dn, double unit)
    {
        var row = t.FirstOrDefault(r => r.Dn >= dn);
        if (row.Dn == 0) row = t[^1];
        return new PipeSpec { Material = mat, Dn = row.Dn, Od = row.De / 1000.0, Wall = row.E / 1000.0, UnitLength = unit };
    }
}

/// <summary>관 구간(측점 범위에 한 관).</summary>
public sealed class PipeRun
{
    public double StaFrom { get; set; }
    public double StaTo { get; set; }
    public PipeSpec Pipe { get; set; } = new();
}

/// <summary>터파기 방식(공법).</summary>
public enum MethodKind
{
    /// <summary>Open Cut(경사 개착).</summary>
    Open = 0,
    /// <summary>조립식 간이 흙막이(SK 판넬).</summary>
    ShoreSk = 1,
    /// <summary>조절식 간이 흙막이(TS 판넬).</summary>
    ShoreTs = 2,
    /// <summary>H-Pile + 토류판.</summary>
    HPile = 3,
    /// <summary>시트파일.</summary>
    SheetPile = 4,
    /// <summary>하천 횡단(개착 + 가물막이).</summary>
    RiverOpen = 5,
    /// <summary>추진(수직구 + 케이싱).</summary>
    Jacking = 6,
}

public enum DamKind { Bag = 0, Sheet = 1 }
public enum ShaftShape { Rect = 0, Circle = 1 }
public enum ShaftWall { HPile = 0, Sheet = 1 }

/// <summary>
/// 공법 구간 — «구간 = 공법»이 이 애드인의 첫째 자료다.
/// 숫자 칸은 null 이면 기준값(<see cref="Standards"/>)을 쓴다.
/// </summary>
public sealed class MethodSpan
{
    public double StaFrom { get; set; }
    public double StaTo { get; set; }
    public MethodKind Kind { get; set; } = MethodKind.Open;

    /// <summary>바닥폭 직접 지정(m). null = 공법 규칙.</summary>
    public double? Width { get; set; }
    /// <summary>관 옆 여유(한쪽 m) — Open Cut · 하천 횡단.</summary>
    public double? Clearance { get; set; }
    /// <summary>경사 1:n (토사 · 풍화암 · 연암) — Open Cut · 하천 횡단.</summary>
    public double? SlopeSoil { get; set; }
    public double? SlopeWr { get; set; }
    public double? SlopeRock { get; set; }
    /// <summary>묶인 포장 층을 수직으로 자를지.</summary>
    public bool? PaveVertical { get; set; }
    /// <summary>관 기초 두께 · 관주위 윗면 여유 · 포장 절단 여유(m) — 터파기 유형이 정한다.</summary>
    public double? Bedding { get; set; }
    public double? ZoneTop { get; set; }
    public double? PaveCutExtra { get; set; }
    /// <summary>이 구간에 지정한 터파기 유형의 이름(<see cref="RouteData.TrenchTypes"/>). 비면 기본(노선 기준값).</summary>
    public string TrenchType { get; set; } = "";
    /// <summary>이 구간의 지표(포장 종류)를 유형이 정한다. null = 평면에 그린 포장 구역을 따른다.</summary>
    public SurfaceKind? Surface { get; set; }
    /// <summary>포장 층(위에서 아래) — <see cref="Surface"/> 가 있을 때만 쓴다.</summary>
    public List<PaveLayer>? Layers { get; set; }
    /// <summary>
    /// 대표 지표가 아닌 지표의 층 구성(평면 포장 구역이 걸칠 때 쓴다) — 그 지표를 대표로 가진 횡단의 층. 없는 지표는 기준값.
    /// </summary>
    public Dictionary<SurfaceKind, List<PaveLayer>>? LayerSets { get; set; }
    /// <summary>가시설 근입 깊이(m). null = 기준값.</summary>
    public double? Embed { get; set; }
    /// <summary>관 보호공.</summary>
    public ProtectKind Protect { get; set; }
    /// <summary>관 보호공 두께(m). null = 기준값(<see cref="Standards.EncaseT"/>).</summary>
    public double? ProtectT { get; set; }

    /// <summary>하천 횡단 · 추진: 구간에서 가장 낮은 땅 아래 토피(m).</summary>
    public double? Cover { get; set; }
    /// <summary>하천 횡단: 콘크리트 보호공.</summary>
    public bool Encase { get; set; }
    public DamKind Dam { get; set; } = DamKind.Bag;

    /// <summary>추진: 수직구.</summary>
    public ShaftShape Shaft { get; set; } = ShaftShape.Rect;
    public ShaftWall Wall { get; set; } = ShaftWall.HPile;
    /// <summary>추진: 종점 쪽이 발진구.</summary>
    public bool Reverse { get; set; }
    /// <summary>추진: 케이싱 바깥지름(m). null = 관 + 여유.</summary>
    public double? CasingOd { get; set; }
    /// <summary>
    /// ★[JACK 1202 «수직구 크기 = 기본값 + 구간마다 고칠 수 있게»] 추진기지 · 도달기지의 크기(m). null = 기준값.
    /// 사각 = 폭(노선에 직각) × 길이(노선 방향) · 원형 = 지름(W 만 쓴다).
    /// </summary>
    public double? LaunchW { get; set; }
    public double? LaunchL { get; set; }
    public double? ArriveW { get; set; }
    public double? ArriveL { get; set; }

    public string Note { get; set; } = "";

    public MethodSpan Clone() => (MethodSpan)MemberwiseClone();

    [JsonIgnore] public bool IsVertical => Kind is MethodKind.ShoreSk or MethodKind.ShoreTs or MethodKind.HPile or MethodKind.SheetPile;
    [JsonIgnore] public bool IsLevel => Kind is MethodKind.RiverOpen or MethodKind.Jacking;

    public static string NameOf(MethodKind k) => k switch
    {
        MethodKind.Open => "Open Cut",
        MethodKind.ShoreSk => "조립식 간이 흙막이",
        MethodKind.ShoreTs => "조절식 간이 흙막이",
        MethodKind.HPile => "H-Pile+토류판",
        MethodKind.SheetPile => "시트파일",
        MethodKind.RiverOpen => "하천 횡단",
        MethodKind.Jacking => "추진",
        _ => k.ToString(),
    };
}

/// <summary>
/// ★[JACK 1201 «터파기 설정은 구간마다 다를 수 있다 · 매개변수로 만들어 저장 · Open Cut 구간마다 지정»]
/// 터파기 유형 — 이름 붙인 터파기 설정 한 벌. 구간 공법(Open Cut)에 지정하면 그 구간의 단면이 이 값으로 선다.
/// </summary>
public sealed class TrenchType
{
    public string Name { get; set; } = "";
    public double Clearance { get; set; } = 0.2;
    public double SlopeSoil { get; set; } = 1.2;
    public double SlopeWr { get; set; } = 1.0;
    public double SlopeRock { get; set; } = 1.0;
    public double Bedding { get; set; }
    public double ZoneTop { get; set; }
    public double PaveCutExtra { get; set; }
    public bool PaveVertical { get; set; } = true;

    // ★[JACK 1201 «가시설을 체크하면 구배 0 · 수직 · 가시설 종류 선택 / 표층 · 기층 · 보조기층 · 동상방지층을 더하고 빼고 값 입력 / 관보호공»]
    /// <summary>가시설. Open = 없음(경사 터파기) · 그 밖 = 그 흙막이로 수직 터파기.</summary>
    public MethodKind Shore { get; set; } = MethodKind.Open;
    /// <summary>가시설 근입 깊이(m). 0 = 기준값.</summary>
    public double Embed { get; set; }
    /// <summary>지표(포장 종류). null = 평면에 그린 포장 구역을 따른다(층은 기준값).</summary>
    public SurfaceKind? Surface { get; set; }
    /// <summary>포장 층(위에서 아래) — <see cref="Surface"/> 를 정했을 때 쓴다.</summary>
    public List<PaveLayer> Layers { get; set; } = new();
    /// <summary>관 보호공 · 두께(m).</summary>
    public ProtectKind Protect { get; set; }
    public double ProtectT { get; set; } = 0.2;

    [JsonIgnore] public bool IsShore => Shore is MethodKind.ShoreSk or MethodKind.ShoreTs or MethodKind.HPile or MethodKind.SheetPile;

    public TrenchType Clone() => PipeJson.Clone(this);

    public static TrenchType From(Standards s, string name) => new()
    {
        Name = name, Clearance = s.Clearance, SlopeSoil = s.SlopeSoil, SlopeWr = s.SlopeWr, SlopeRock = s.SlopeRock,
        Bedding = s.Bedding, ZoneTop = s.ZoneTop, PaveCutExtra = s.PaveCutExtra, PaveVertical = s.PaveVertical,
    };

    /// <summary>노선 기준값에 넣는다(«기본»).</summary>
    public void ApplyTo(Standards s)
    {
        s.Clearance = Clearance; s.SlopeSoil = SlopeSoil; s.SlopeWr = SlopeWr; s.SlopeRock = SlopeRock;
        s.Bedding = Bedding; s.ZoneTop = ZoneTop; s.PaveCutExtra = PaveCutExtra; s.PaveVertical = PaveVertical;
    }

    /// <summary>구간에 넣는다 — 가시설 유형이면 구간의 방식도 그 흙막이로, 아니면 Open Cut 으로.</summary>
    public void ApplyTo(MethodSpan m)
    {
        m.TrenchType = Name;
        m.Kind = IsShore ? Shore : MethodKind.Open;
        m.Width = null;
        m.Clearance = Clearance; m.SlopeSoil = SlopeSoil; m.SlopeWr = SlopeWr; m.SlopeRock = SlopeRock;
        m.Bedding = Bedding; m.ZoneTop = ZoneTop; m.PaveCutExtra = PaveCutExtra; m.PaveVertical = PaveVertical;
        m.Embed = IsShore && Embed > 0 ? Embed : null;
        m.Surface = Surface;
        m.Layers = Surface.HasValue ? Layers.Select(l => l.Clone()).ToList() : null;
        m.Protect = Protect;
        m.ProtectT = Protect == ProtectKind.None ? null : ProtectT;
    }

    /// <summary>구간에서 유형의 흔적을 지운다(기본으로).</summary>
    public static void Clear(MethodSpan m)
    {
        m.TrenchType = "";
        m.Clearance = m.SlopeSoil = m.SlopeWr = m.SlopeRock = m.Bedding = m.ZoneTop = m.PaveCutExtra = m.Embed = m.ProtectT = null;
        m.PaveVertical = null;
        m.Surface = null;
        m.Layers = null;
        m.LayerSets = null;
        m.Protect = ProtectKind.None;
    }
}

/// <summary>포장 층 하나(이름 · 두께 · 수직 절단).</summary>
public sealed class PaveLayer
{
    public string Name { get; set; } = "";
    public double Thk { get; set; }
    /// <summary>수직으로 끊는 층(묶인 층 = 절단 · 깨기 · 복구 대상). 위에서부터 이어진 층만 수직으로 본다.</summary>
    public bool Vertical { get; set; }

    public PaveLayer Clone() => (PaveLayer)MemberwiseClone();

    /// <summary>지표 종류의 처음 층 구성 — 기준값의 두께를 층으로 나눈 것(아스콘 = 표층 0.05 + 기층 나머지).</summary>
    public static List<PaveLayer> Defaults(SurfaceKind k, Standards s)
    {
        var p = s.Pavement(k);
        var l = new List<PaveLayer>();
        switch (k)
        {
            case SurfaceKind.Asphalt:
            {
                double top = Math.Min(0.05, p.Bound);
                if (top > 1e-9) l.Add(new PaveLayer { Name = "표층", Thk = top, Vertical = true });
                if (p.Bound - top > 1e-9) l.Add(new PaveLayer { Name = "기층", Thk = Math.Round(p.Bound - top, 3), Vertical = true });
                break;
            }
            case SurfaceKind.Concrete:
                if (p.Bound > 1e-9) l.Add(new PaveLayer { Name = "콘크리트 포장", Thk = p.Bound, Vertical = true });
                break;
            case SurfaceKind.Block:
            {
                double blk = Math.Min(0.06, p.Bound);
                if (blk > 1e-9) l.Add(new PaveLayer { Name = "보도블록", Thk = blk, Vertical = true });
                if (p.Bound - blk > 1e-9) l.Add(new PaveLayer { Name = "모래", Thk = Math.Round(p.Bound - blk, 3), Vertical = true });
                break;
            }
        }
        if (k != SurfaceKind.Unpaved && p.Subbase > 1e-9) l.Add(new PaveLayer { Name = "보조기층", Thk = p.Subbase });
        return l;
    }
}

/// <summary>관 보호공 꼴.</summary>
public enum ProtectKind
{
    None = 0,
    /// <summary>콘크리트로 관을 다 감싼다(360°).</summary>
    Full = 1,
    /// <summary>콘크리트 받침 — 관 아래에서 관 중심까지(180°).</summary>
    Half = 2,
    /// <summary>관 위에 콘크리트 보호판.</summary>
    Slab = 3,
}

public static class Protect
{
    public static string NameOf(ProtectKind k) => k switch
    {
        ProtectKind.Full => "콘크리트 보호공(360°)", ProtectKind.Half => "콘크리트 받침(180°)", ProtectKind.Slab => "콘크리트 보호판", _ => "없음",
    };
}

/// <summary>지표 종류(포장).</summary>
public enum SurfaceKind { Unpaved = 0, Asphalt = 1, Concrete = 2, Block = 3 }

/// <summary>
/// 현황 시설(땅 위에 이미 있는 선 시설) — ★[JACK 1201 «기존 시설물 대표되는 걸 쉽게 그리는 도구»]
/// 평면에 선으로 그려 두면 단면마다 표준 모양으로 서고, 터파기에 걸리는지 가려 부대공 수량이 된다.
/// </summary>
public enum FeatureKind { Curb = 0, GutterL = 1, GutterU = 2, StoneWall = 3, RetainWall = 4, Fence = 5 }

/// <summary>단면에서 현황 시설의 상태: 존치 · 근접(터파기 끝 가까이) · 걸림(터파기 윗폭 안).</summary>
public enum FeatureState { Keep = 0, Near = 1, Hit = 2 }

public static class Feature
{
    public static readonly FeatureKind[] All = { FeatureKind.Curb, FeatureKind.GutterL, FeatureKind.GutterU, FeatureKind.StoneWall, FeatureKind.RetainWall, FeatureKind.Fence };
    public static string NameOf(FeatureKind k) => k switch
    {
        FeatureKind.Curb => "연석", FeatureKind.GutterL => "L형 측구", FeatureKind.GutterU => "U형 측구",
        FeatureKind.StoneWall => "석축", FeatureKind.RetainWall => "옹벽", FeatureKind.Fence => "담장", _ => k.ToString(),
    };
    public static string Code(FeatureKind k) => k switch
    {
        FeatureKind.Curb => "CURB", FeatureKind.GutterL => "GUTL", FeatureKind.GutterU => "GUTU",
        FeatureKind.StoneWall => "SWALL", FeatureKind.RetainWall => "RWALL", FeatureKind.Fence => "FENCE", _ => "ETC",
    };
    /// <summary>표준 폭(m) — 값을 안 넣었을 때.</summary>
    public static double DefaultW(FeatureKind k) => k switch { FeatureKind.Curb => 0.20, FeatureKind.GutterL => 0.50, FeatureKind.GutterU => 0.50, _ => 0 };
    /// <summary>표준 높이 · 깊이(m). 석축 · 옹벽의 0 = 지반 높이 차에서 잰다.</summary>
    public static double DefaultH(FeatureKind k) => k switch { FeatureKind.Curb => 0.30, FeatureKind.GutterU => 0.50, FeatureKind.Fence => 1.50, _ => 0 };
    public static bool IsWall(FeatureKind k) => k is FeatureKind.StoneWall or FeatureKind.RetainWall;
    /// <summary>걸렸을 때 단면 · 수량에 적는 말.</summary>
    public static string WorkOf(FeatureKind k) => IsWall(k) ? "걸림 · 처리 확인" : "철거 및 재설치";
}

/// <summary>단면 안 현황 시설 하나(가로 자리 x · 값 0 = 표준).</summary>
public sealed class SectionFeature
{
    public FeatureKind Kind { get; set; }
    public double X { get; set; }
    public double W { get; set; }
    public double H { get; set; }
}

/// <summary>포장 층 두께.</summary>
public sealed class PavementSpec
{
    /// <summary>묶인 층(표층 + 기층 · 콘크리트 · 블록 + 모래) 두께(m) — 깨기 · 복구 대상.</summary>
    public double Bound { get; set; }
    /// <summary>보조기층 두께(m).</summary>
    public double Subbase { get; set; }
}

/// <summary>단면 안 지표 구역 [X0, X1] = 종류.</summary>
public sealed class ZoneSpan
{
    public double X0 { get; set; }
    public double X1 { get; set; }
    public SurfaceKind Kind { get; set; }
}

/// <summary>땅속 값(측점 표). 사이 = 직선 · 끝 = 수평 연장(실무 방식).</summary>
public sealed class StrataPoint
{
    public double Sta { get; set; }
    /// <summary>토사 두께(m). null = 끝없이 토사.</summary>
    public double? SoilThk { get; set; }
    /// <summary>풍화암 두께(m). null = 그 아래 전부 풍화암.</summary>
    public double? WrThk { get; set; }
    /// <summary>지하수위 심도(지반 아래 m). null = 지하수 없음.</summary>
    public double? WaterDepth { get; set; }
}

/// <summary>지장물(기존 매설관 · 구조물).</summary>
public sealed class Obstacle
{
    /// <summary>바뀌지 않는 고유 번호 — 평면 라벨이 이 번호로 제 원본을 찾는다(기획서 2.2 · 5.7).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public double Sta { get; set; }
    /// <summary>종류: 상수 · 하수 · 우수 · 가스 · 통신 · 전력 · 구조물 · 기타.</summary>
    public string Kind { get; set; } = "기타";
    /// <summary>폭(m) — 관이면 바깥지름.</summary>
    public double Width { get; set; } = 0.3;
    /// <summary>높이(m) — 관이면 바깥지름.</summary>
    public double Height { get; set; } = 0.3;
    /// <summary>윗면 표고(m). null 이면 Depth 를 쓴다.</summary>
    public double? TopElev { get; set; }
    /// <summary>지반에서 윗면까지 깊이(m).</summary>
    public double Depth { get; set; } = 1.0;
    public bool Round { get; set; } = true;
    public string Name { get; set; } = "";
}

public enum ApptKind { AirValve = 0, Drain = 1, GateValve = 2, Hydrant = 3 }

/// <summary>분기(T자관) — 노선에서 갈라지는 자리 · 분기 관경 · 어느 쪽으로.</summary>
public sealed class Tee
{
    /// <summary>바뀌지 않는 고유 번호 — 평면 라벨이 이 번호로 제 원본을 찾는다(기획서 2.2 · 5.7).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public double Sta { get; set; }
    /// <summary>분기 관경(mm).</summary>
    public int Dn { get; set; } = 150;
    /// <summary>진행 방향의 왼쪽 = +1 · 오른쪽 = −1.</summary>
    public int Side { get; set; } = 1;

    /// <summary>T자관 이름(본관 × 분기) — 예 «T D300×D150».</summary>
    public string NameOn(int mainDn) => $"T D{mainDn}×D{Dn}";
}

/// <summary>부속(밸브 · 소화전). 가이드안이 만들거나 사용자가 넣는다.</summary>
public sealed class Appurtenance
{
    /// <summary>바뀌지 않는 고유 번호 — 평면 라벨이 이 번호로 제 원본을 찾는다(기획서 2.2 · 5.7).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public double Sta { get; set; }
    public ApptKind Kind { get; set; }
    public string Spec { get; set; } = "";
    public string Reason { get; set; } = "";
    public bool Auto { get; set; } = true;

    public static string NameOf(ApptKind k) => k switch
    {
        ApptKind.AirValve => "공기밸브",
        ApptKind.Drain => "이토밸브",
        ApptKind.GateValve => "제수밸브",
        ApptKind.Hydrant => "소화전",
        _ => k.ToString(),
    };
}

/// <summary>
/// 기준값 묶음. 근거는 검토서 · 설계기준표(원문 확인 / 샘플 / 내가 정함)를 따른다. 전부 사용자가 고칠 수 있다.
/// </summary>
public sealed class Standards
{
    // ---- 용도
    public PipeUse Use { get; set; } = PipeUse.Transmission;

    // ---- 종단 (KDS 57 50 00 4.1.6 원문 확인)
    /// <summary>최소 토피: 관경 900 이하.</summary>
    public double CoverSmall { get; set; } = 1.2;
    /// <summary>최소 토피: 관경 1,000 이상.</summary>
    public double CoverLarge { get; set; } = 1.5;
    /// <summary>대구경은 토피 ≥ 관경(도로하중).</summary>
    public bool CoverAtLeastDiameter { get; set; } = true;
    /// <summary>동결심도(m) · 0 = 안 봄.</summary>
    public double FrostDepth { get; set; }
    /// <summary>도로관리청 조건 토피(m) · 0 = 안 봄.</summary>
    public double RoadPermitCover { get; set; }
    /// <summary>처음 종단의 여유(토피 띠 두께 m) — 내가 정함.</summary>
    public double SmoothBand { get; set; } = 0.8;
    /// <summary>종평면도 한 장에서 평면 자리의 높이(종이 mm) — 도곽 안 자리를 미리 정한다(위 왼쪽 = 평면 · 아래 = 종단 · 오른쪽 = 키맵 · 범례 · 노트).</summary>
    public double PlanBandMm { get; set; } = 140;
    /// <summary>종단도 축척을 저절로 정한다(가로 = 한 장에 들어가면 크게 · 아니면 1:1000 / 세로 = 종단 자리에 들어가는 가장 큰 그림).</summary>
    public bool ScaleAuto { get; set; }
    /// <summary>
    /// ★[JACK 1201 스샷 «너무 과하게 종단이 잘림 — 조정하는 매개변수»] 표고 차가 커서 한 장에 안 들어갈 때 한 장에서 축을 다시 세워 끊는 곳의 수(최대).
    /// 이보다 많이 끊어야 하면 끊지 않고 세로 축척을 줄인다. 0 = 안 끊음(늘 축척을 줄임).
    /// </summary>
    public int ProfileBreaks { get; set; } = 60;
    /// <summary>ProfileBreaks 가 이 값 이상이면 «끊는 수에 한도 없음 = 넣은 세로 축척을 지킨다».</summary>
    public const int BreaksFree = 60;
    /// <summary>
    /// ★[JACK 1202 «세로 100 을 넣었는데 150 으로 나와 · 직관적으로»] 사용자가 넣은 세로 축척(0 = 없음).
    /// ProfileVScale 은 «그려진» 축척이라 안 들어가면 바뀐다 — 칸에는 넣은 값을 그대로 보여 주고, 다시 만들 때도 넣은 값에서 시작한다.
    /// </summary>
    public double ProfileVAsked { get; set; }
    /// <summary>종단을 만들 때 지장물(횡단 매설물)을 이격만큼 피해 간다.</summary>
    public bool AvoidObstacles { get; set; } = true;
    /// <summary>종평면도 노트 칸의 글(줄바꿈으로 나눈 줄들).</summary>
    public string SheetNotes { get; set; } = "1. 치수 · 표고의 단위는 m 이다.\n2. 토피는 지반에서 관 상단까지의 깊이이다.\n3. 곡관은 평면 · 종단의 꺾임각에 가장 가까운 규격으로 표시하였다.\n4. 지장물의 위치 · 깊이는 시공 전 시험 굴착으로 확인한다.\n5. 밸브 · 부속의 자리는 현장 여건에 따라 감독원과 협의하여 조정할 수 있다.";
    /// <summary>이 각(도)보다 작은 꺾임은 곡관 없이 이음에서 조정하는 것으로 본다 — 평면 창의 매개변수.</summary>
    public double JointAdjustDeg { get; set; } = 2.5;
    /// <summary>곡관 규격 보정 — 켜면 굽은 점의 꺾인 각을 규격 각(11¼° 의 배수)에 맞게 노선을 고친다 · 끄면 그린 그대로 두고 가장 가까운 규격으로 수량만.</summary>
    public bool BendSnap { get; set; }
    /// <summary>규격 보정 때 굽은 점(종단은 PVI 높이)을 옮겨도 되는 폭(m) — 넘어야 맞는 곳은 그대로 두고 알린다.</summary>
    public double SnapTol { get; set; } = 1.0;
    /// <summary>굽은 점을 나눌 때 두 곡관 사이에 넣는 단관의 길이(m · 접속 끝 사이). 0 = 관경별 기본값.</summary>
    public double BendGap { get; set; }
    /// <summary>주철관의 이음 형식 — 굴곡 허용각이 형식마다 다르다(처음 값 = KP 메커니컬: 허용각이 작은 쪽).</summary>
    public DH.Pipe.Core.Fitting.JointKind Joint { get; set; } = DH.Pipe.Core.Fitting.JointKind.KpMechanical;
    /// <summary>
    /// ★[JACK 1202 «4° 곡관 건은 옵션으로 · 디폴트는 다 생기는 걸로»] 작은 꺾임을 곡관 없이 이음 두 곳에서 나눠 받는다(허용각의 2배까지 곡관을 안 적는다).
    /// 꺼 두면(처음 값) 이음 한 곳의 허용각을 넘는 꺾임에는 모두 곡관이 생긴다.
    /// </summary>
    public bool SmallBendByJoints { get; set; }
    /// <summary>나누기 후보에 90° 곡관을 넣는다(기본은 안 넣음 — 90° 는 손으로 고를 때만).</summary>
    public bool Allow90InSplit { get; set; }
    /// <summary>주철관: 규격 곡관과 실제 꺾인 각의 차이를 이음에서 흡수할 수 있는 한도(도). 내가 정한 기본값 — 관경 · 이음 형식의 허용 굴곡각으로 고칠 것.</summary>
    public double AbsorbDegDcip { get; set; } = 3.0;
    /// <summary>강관: 규격 곡관으로 볼 수 있는 각 차이 한도(도). 넘으면 제작 곡관(허용했을 때).</summary>
    public double AbsorbDegSp { get; set; } = 1.0;
    /// <summary>강관에서 규격으로 안 되는 곳은 제작 곡관(그린 각 그대로)으로 잡는다.</summary>
    public bool SpFabricate { get; set; } = true;
    /// <summary>라벨 글 꼴(종류 → «{필드}»가 든 글) — 비면 기본값(<see cref="DH.Pipe.Core.Draw.LabelFormat.Defaults"/>).</summary>
    public Dictionary<string, string> Labels { get; set; } = new();
    /// <summary>PVI 최소 간격(m) — 관 한 본.</summary>
    public double MinPviSpacing { get; set; } = 6.0;
    /// <summary>다른 매설물과의 이격(m). 0 = 용도에 따름(도 · 송수 0.5 · 배수 0.3).</summary>
    public double ObstacleClearance { get; set; }

    // ---- 단면 (현장 샘플 A 표준굴착단면도 · 산출서)
    /// <summary>관 기초(관 아래 모래 m).</summary>
    public double Bedding { get; set; } = 0.2;
    /// <summary>관주위 되메우기 윗면 = 관 윗면 + 이 값(m).</summary>
    public double ZoneTop { get; set; } = 0.3;
    /// <summary>관 옆 여유(한쪽 m) — Open Cut.</summary>
    public double Clearance { get; set; } = 0.2;
    // 경사 1:n — 산업안전보건기준에 관한 규칙 별표 11(그 밖의 흙 1.2 · 풍화암 · 연암 1.0)
    public double SlopeSoil { get; set; } = 1.2;
    public double SlopeWr { get; set; } = 1.0;
    public double SlopeRock { get; set; } = 1.0;
    /// <summary>경암 굴착면 기울기 1:n(산업안전보건기준에 관한 규칙 별표 11 — 경암 1:0.5). 연암 · 보통암은 <see cref="SlopeRock"/>.</summary>
    public double SlopeHard { get; set; } = 0.5;
    /// <summary>묶인 포장 층 수직 절단.</summary>
    public bool PaveVertical { get; set; } = true;
    /// <summary>포장 절단 여유(터파기 윗폭 바깥 한쪽 m).</summary>
    public double PaveCutExtra { get; set; }
    /// <summary>현황 시설이 터파기 끝에서 이 거리(m) 안이면 «근접»으로 알린다.</summary>
    public double FeatureNear { get; set; } = 0.5;
    /// <summary>깊이 구분(m) · 0 = 안 나눔.</summary>
    public double DepthLimit { get; set; } = 5.0;
    /// <summary>외경 = 호칭경(관 두께 무시 · 샘플 산출서 방식).</summary>
    public bool OdEqualsDn { get; set; }

    // ---- 포장 층 (샘플 포장공: 표층 0.05 + 기층 0.10 · 보조기층 0.20 / 콘크리트 0.20 + 0.20 / 블록 0.06 + 모래 0.04 · 보조 0.10)
    public PavementSpec Asphalt { get; set; } = new() { Bound = 0.15, Subbase = 0.20 };
    public PavementSpec Concrete { get; set; } = new() { Bound = 0.20, Subbase = 0.20 };
    public PavementSpec Block { get; set; } = new() { Bound = 0.10, Subbase = 0.10 };
    /// <summary>구역을 안 그린 곳의 지표.</summary>
    public SurfaceKind DefaultSurface { get; set; } = SurfaceKind.Unpaved;

    // ---- 가시설 (샘플 표준굴착단면도 · 가시설 산출서)
    /// <summary>조립식: 관경 이 값(mm) 이하는 폭 고정.</summary>
    public int SkSmallDn { get; set; } = 500;
    public double SkSmallWidth { get; set; } = 1.5;
    /// <summary>조립식: 큰 관은 외경 + 이 값.</summary>
    public double SkExtra { get; set; } = 1.0;
    public double TsExtra { get; set; } = 1.4;
    public double HPileExtra { get; set; } = 1.8;
    public double SheetExtra { get; set; } = 1.8;
    public double HPilePitch { get; set; } = 1.8;
    public double HPileEmbed { get; set; } = 4.0;
    public double SheetWidth { get; set; } = 0.4;
    public double SheetEmbed { get; set; } = 3.0;

    // ---- 하천 횡단 · 추진 (에어로사이트 결정 + KDS 57 50 00 4.1.20 ~ 22)
    public double RiverCover { get; set; } = 2.0;
    public double RiverSlope { get; set; } = 1.5;
    /// <summary>하천 횡단 앞뒤 관 경사로(세로/가로) — 기준은 45° 이하 · 기본 1:2 는 내가 정함.</summary>
    public double RiverRampGrade { get; set; } = 0.5;
    public double EncaseT { get; set; } = 0.2;
    public double DamHeight { get; set; } = 1.5;
    public double DamOffset { get; set; } = 5.0;
    public double BagW { get; set; } = 1.1;
    public double BagH { get; set; } = 0.8;
    public double JackCover { get; set; } = 2.0;
    public double JackBase { get; set; } = 0.5;
    public double CasingExtra { get; set; } = 0.2;
    public double LaunchW { get; set; } = 3.0;
    public double LaunchL { get; set; } = 6.0;
    public double ArriveW { get; set; } = 2.5;
    public double ArriveL { get; set; } = 3.0;
    public double LaunchDia { get; set; } = 6.0;
    public double ArriveDia { get; set; } = 4.0;
    public double ShaftHpEmbed { get; set; } = 1.5;

    // ---- 접합부 터파기(강관 용접부 · 샘플 표준굴착단면도)
    public bool JointPit { get; set; } = true;
    public double JointPitLength { get; set; } = 1.0;
    public double JointPitSide { get; set; } = 0.6;
    public double JointPitDepthSmall { get; set; } = 0.6;
    public double JointPitDepthLarge { get; set; } = 0.8;
    public double JointPitLargeOd { get; set; } = 1.35;

    // ---- 가이드안 (KDS 57 50 00 4.1.8 ~ 10 · 57 65 00 4.4.4)
    /// <summary>제수밸브 최대 간격(m) — 기준 1 ~ 3 km 의 가운데.</summary>
    public double GateValveSpacing { get; set; } = 2000;
    /// <summary>소화전 간격(m) — 기준 100 ~ 140 m 이하.</summary>
    public double HydrantSpacing { get; set; } = 100;
    /// <summary>이 관경(mm) 이상은 급속공기밸브.</summary>
    public int AirValveRapidDn { get; set; } = 400;
    /// <summary>이토관 = 본관 × 이 비(1/2 ~ 1/4).</summary>
    public double DrainRatio { get; set; } = 0.5;
    /// <summary>볼록 · 오목으로 보는 최소 경사 차(%).</summary>
    public double CrestMinGradeChange { get; set; } = 0.5;

    // ---- 측점 · 도면
    public double StationInterval { get; set; } = 20;
    public double XsecScale { get; set; } = 100;
    public double ProfileHScale { get; set; } = 1000;
    public double ProfileVScale { get; set; } = 200;
    /// <summary>
    /// 종단의 PVI 선이 관의 어디인가(JACK 1130 «관 상단 · 관 중심 · 관 하단을 고를 수 있어야») — 0 = 관 하단(관저고 · 처음 값) · 1 = 관 중심 · 2 = 관 상단.
    /// 셈(토피 · 터파기 · 관저고)은 늘 관 하단으로 한다 — 도면의 PVI 높이에서 외경의 0 · ½ · 1 배를 뺀다.
    /// </summary>
    public int ProfileRef { get; set; }
    /// <summary>PVI 선에서 관 하단까지 내려가는 깊이(m).</summary>
    public double RefDrop(PipeSpec p) => ProfileRef == 2 ? p.Od : ProfileRef == 1 ? p.Od / 2 : 0;
    /// <summary>단면에서 지반을 읽는 반폭 최소(m).</summary>
    public double XsecHalfWidthMin { get; set; } = 6.0;
    /// <summary>
    /// ★[JACK 1201 «횡단에서 터파기 범위 밖도 표현 · 폭을 매개변수로»] 횡단면도에 그리는 폭 — 관 중심에서 왼쪽 · 오른쪽(m).
    /// 이 폭 안의 지반선 · 포장 · 현황을 다 그린다(수량은 그대로 — 걸린 것만 센다). 0 = 터파기 둘레만.
    /// </summary>
    public double XsecViewLeft { get; set; } = 10.0;
    public double XsecViewRight { get; set; } = 10.0;

    public double MinCover(PipeSpec p)
    {
        double c = p.Dn >= 1000 ? CoverLarge : CoverSmall;
        if (CoverAtLeastDiameter && p.Dn >= 1000) c = Math.Max(c, p.Od);
        if (FrostDepth > 0) c = Math.Max(c, FrostDepth);
        if (RoadPermitCover > 0) c = Math.Max(c, RoadPermitCover);
        return c;
    }

    public double ClearanceToOthers => ObstacleClearance > 0 ? ObstacleClearance : (Use == PipeUse.Transmission ? 0.5 : 0.3);

    public PavementSpec Pavement(SurfaceKind k) => k switch
    {
        SurfaceKind.Asphalt => Asphalt,
        SurfaceKind.Concrete => Concrete,
        SurfaceKind.Block => Block,
        _ => new PavementSpec(),
    };

    public Standards Clone() => PipeJson.Clone(this);
}

/// <summary>노선 하나의 모든 자료(도면 안에 JSON 으로 저장).</summary>
public sealed class RouteData
{
    public int Schema { get; set; } = 1;
    public string Name { get; set; } = "관로";
    /// <summary>Civil 선형 손잡이(16진).</summary>
    public string AlignHandle { get; set; } = "";
    /// <summary>원지반 지표면 손잡이.</summary>
    public string SurfaceHandle { get; set; } = "";
    /// <summary>지반 종단 · 관저고 종단 · 종단뷰 손잡이.</summary>
    public string GroundProfileHandle { get; set; } = "";
    public string PipeProfileHandle { get; set; } = "";
    public string ProfileViewHandle { get; set; } = "";
    /// <summary>종단뷰가 여러 장일 때 모든 장의 손잡이(왼쪽부터). 비어 있으면 <see cref="ProfileViewHandle"/> 하나.</summary>
    public List<string> ProfileViewHandles { get; set; } = new();
    /// <summary>
    /// 종단뷰마다의 장 번호(<see cref="ProfileViewHandles"/> 와 같은 순서) — 한 장 안에서 표고 차가 커 축을 다시 세운 곳은 같은 번호의 뷰가 여럿이다.
    /// 비어 있으면 뷰 하나 = 한 장.
    /// </summary>
    public List<int> ProfileViewSheets { get; set; } = new();
    /// <summary>
    /// 종단뷰마다(ProfileViewHandles 와 같은 차례) 그릴 때의 값: [시작 측점, 끝 측점, 표고 아래, 표고 위, 장 번호, 그 장의 시작 측점].
    /// 그 뒤 설계가 바뀌어 라벨 · 관이 종단 자리를 넘는지 견주는 데 쓴다(넘어도 저절로 다시 그리지 않고 «축척 재계산 필요»만 알린다).
    /// </summary>
    public List<double[]> ProfileViewSpans { get; set; } = new();
    /// <summary>종단도를 놓은 자리(첫 장 주황 가이드의 왼쪽 아래 — X · Y). 없으면 null.</summary>
    public double[]? ProfileSheetAt { get; set; }
    /// <summary>
    /// ★[JACK 1202 «횡단면도가 그려진 뒤에 토적표를 바꾸면 업데이트 — 표 크기를 고려해 다시 작성»]
    /// 횡단면도를 놓은 자리(첫 장 왼쪽 아래) — 토적표 · 축척을 바꾼 뒤 같은 자리에 다시 그린다.
    /// </summary>
    public double[]? XsecAt { get; set; }
    /// <summary>종단도를 만든 축척(가로 · 세로). 지금 축척과 다르면 종평면도를 만들 때 종단도를 다시 놓는다.</summary>
    public double[]? ProfileSheetScale { get; set; }
    /// <summary>지난번 종단을 만들 때 세로 축척이 어떻게 정해졌는지(패널의 결과 줄) — «세로 1:100 그대로 · 3곳 끊어 이음» 같은 한 줄.</summary>
    public string ProfileScaleNote { get; set; } = "";

    public Standards Std { get; set; } = new();
    /// <summary>이름 붙인 터파기 설정들 — Open Cut 구간마다 지정한다(<see cref="MethodSpan.TrenchType"/>).</summary>
    public List<TrenchType> TrenchTypes { get; set; } = new();

    /// <summary>유형을 지정한 Open Cut 구간에 그 유형의 값을 넣는다(유형을 고친 뒤 · 구간에 지정한 뒤). 지워진 유형의 구간은 기본으로 돌린다.</summary>
    public void ApplyTrenchTypes()
    {
        foreach (var m in Methods)
        {
            if (m.TrenchType.Length == 0) continue;
            var t = m.IsLevel ? null : TrenchTypes.FirstOrDefault(x => x.Name == m.TrenchType);
            if (t != null) { t.ApplyTo(m); m.LayerSets = LayerSetsFor(t); continue; }
            bool wasShoreType = m.IsVertical && m.Clearance.HasValue;      // 가시설 유형이 지워졌으면 방식도 Open Cut 으로
            TrenchType.Clear(m);
            if (wasShoreType) m.Kind = MethodKind.Open;
        }
        if (DefaultTrenchType.Length > 0 && TrenchTypes.All(x => x.Name != DefaultTrenchType)) DefaultTrenchType = "";
        _default = null;
    }

    /// <summary>그 횡단의 대표 지표가 아닌 지표들의 층 구성 — 그 지표를 대표로 가진 다른 횡단(먼저 만든 것)의 층.</summary>
    private Dictionary<SurfaceKind, List<PaveLayer>>? LayerSetsFor(TrenchType t)
    {
        Dictionary<SurfaceKind, List<PaveLayer>>? res = null;
        foreach (var o in TrenchTypes)
        {
            if (ReferenceEquals(o, t) || !o.Surface.HasValue || o.Surface == t.Surface || o.Surface == SurfaceKind.Unpaved) continue;
            res ??= new Dictionary<SurfaceKind, List<PaveLayer>>();
            if (!res.ContainsKey(o.Surface.Value)) res[o.Surface.Value] = o.Layers.Select(l => l.Clone()).ToList();
        }
        return res;
    }

    /// <summary>
    /// ★[JACK 1201 «기본적으로 전체 구간에 적용되는 터파기 방식을 고를 수 있게»] 구간을 따로 안 정한 곳에 쓰는 터파기 유형의 이름.
    /// 비면 Open Cut + 노선 기준값.
    /// </summary>
    public string DefaultTrenchType { get; set; } = "";
    /// <summary>
    /// ★[JACK 1201 «전체 구간 기본이 오픈컷밖에 없어 — 다 있어야지 · 전부 가시설인 경우도»] 구간을 안 정한 곳의 방식(Open Cut 또는 흙막이 넷).
    /// <see cref="DefaultTrenchType"/> 이 있으면 그 유형이 방식까지 정한다.
    /// </summary>
    public MethodKind DefaultKind { get; set; } = MethodKind.Open;

    /// <summary>사용자가 잡은 토적표 모양(없으면 값이 있는 항목으로 저절로).</summary>
    public DH.Pipe.Core.Draw.TableDef? XsecTable { get; set; }
    public List<PipeRun> Runs { get; set; } = new();
    public List<MethodSpan> Methods { get; set; } = new();
    public List<StrataPoint> Strata { get; set; } = new();
    public List<Obstacle> Obstacles { get; set; } = new();
    public List<Appurtenance> Appts { get; set; } = new();
    /// <summary>분기(T자) — 평면 단계에서 넣는다.</summary>
    public List<Tee> Tees { get; set; } = new();
    /// <summary>
    /// 손으로 옮긴 평면 라벨(기획서 5.7 «수동 이동된 라벨은 위치를 보존하고 값만 갱신») — 라벨 열쇠 → 저절로 놓이는 자리에서 옮긴 만큼 [dx, dy].
    /// 평면 표시를 다시 그릴 때 도면에서 읽어 채우고, 다시 그린 라벨에 그대로 얹는다.
    /// </summary>
    public Dictionary<string, double[]> LabelMoves { get; set; } = new();
    /// <summary>
    /// 굽은 점마다 설계자가 손으로 정한 곡관(JACK 1130 «프로그램이 먼저 잡고 손으로 바꿀 수 있음») — 굽은 점 열쇠(자리) → 곡관 각("45" …) 또는 "fab"(제작 곡관).
    /// 없는 굽은 점은 프로그램이 고른다. 굽은 점을 옮기면 열쇠가 달라져 다시 프로그램이 고른다.
    /// </summary>
    public Dictionary<string, string> BendChoices { get; set; } = new();
    public List<double> ExtraStations { get; set; } = new();
    /// <summary>시점 · 종점 관저고 고정(없으면 자동).</summary>
    public double? StartInvert { get; set; }
    public double? EndInvert { get; set; }

    /// <summary>그 측점의 관. 구간이 없으면 기본 관.</summary>
    public PipeSpec PipeAt(double sta)
    {
        foreach (var r in Runs) if (sta >= r.StaFrom - 1e-6 && sta <= r.StaTo + 1e-6) return Effective(r.Pipe);
        return Effective(Runs.Count > 0 ? Runs[^1].Pipe : new PipeSpec());
    }

    private PipeSpec Effective(PipeSpec p)
    {
        if (!Std.OdEqualsDn) return p;
        var q = p.Clone();
        q.Od = p.Dn / 1000.0;
        q.Wall = 0;
        return q;
    }

    /// <summary>그 측점의 공법. side = -1 은 측점 바로 앞(전) · +1 은 바로 뒤(후). 구간이 없으면 Open Cut.</summary>
    public MethodSpan MethodAt(double sta, int side = 0)
    {
        double s = sta + side * 1e-4;
        foreach (var m in Methods) if (s >= m.StaFrom && s <= m.StaTo) return m;
        return DefaultMethod;
    }

    private MethodSpan? _default;
    private string _defaultFor = "\0";

    /// <summary>구간을 따로 안 정한 곳의 공법 — <see cref="DefaultTrenchType"/> 이 있으면 그 유형, 없으면 Open Cut + 기준값.</summary>
    [JsonIgnore]
    public MethodSpan DefaultMethod
    {
        get
        {
            string key = DefaultKind + "|" + DefaultTrenchType;
            if (_default != null && _defaultFor == key) return _default;
            var m = new MethodSpan { Kind = DefaultKind is MethodKind.RiverOpen or MethodKind.Jacking ? MethodKind.Open : DefaultKind, StaFrom = double.NegativeInfinity, StaTo = double.PositiveInfinity };
            var dt = TrenchTypes.FirstOrDefault(x => x.Name == DefaultTrenchType && DefaultTrenchType.Length > 0);
            if (dt != null) { dt.ApplyTo(m); m.LayerSets = LayerSetsFor(dt); }
            _defaultFor = key;
            return _default = m;
        }
    }

    /// <summary>측점의 땅속 값(사이 직선 · 끝 수평).</summary>
    public StrataPoint StrataAt(double sta)
    {
        if (Strata.Count == 0) return new StrataPoint { Sta = sta };
        var list = Strata.OrderBy(p => p.Sta).ToList();
        if (sta <= list[0].Sta) return Copy(list[0], sta);
        if (sta >= list[^1].Sta) return Copy(list[^1], sta);
        for (int i = 0; i + 1 < list.Count; i++)
        {
            var a = list[i]; var b = list[i + 1];
            if (sta < a.Sta || sta > b.Sta) continue;
            double t = (sta - a.Sta) / Math.Max(b.Sta - a.Sta, 1e-9);
            return new StrataPoint
            {
                Sta = sta,
                SoilThk = Lerp(a.SoilThk, b.SoilThk, t),
                WrThk = Lerp(a.WrThk, b.WrThk, t),
                WaterDepth = Lerp(a.WaterDepth, b.WaterDepth, t),
            };
        }
        return Copy(list[^1], sta);
    }

    private static StrataPoint Copy(StrataPoint p, double sta) => new() { Sta = sta, SoilThk = p.SoilThk, WrThk = p.WrThk, WaterDepth = p.WaterDepth };

    /// <summary>둘 다 값이 있을 때만 사이를 잇는다. 한쪽이 없으면 «없음»으로 둔다(지어내지 않음).</summary>
    private static double? Lerp(double? a, double? b, double t)
        => a.HasValue && b.HasValue ? a.Value + (b.Value - a.Value) * t : null;
}

/// <summary>JSON 저장 · 불러오기.</summary>
public static class PipeJson
{
    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Save<T>(T v) => JsonSerializer.Serialize(v, Opt);

    public static T? Load<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Opt); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// ★[중간 점검 1209] 위 Load 는 JsonException 을 null 로 삼켜 부르는 쪽이 «깨진 파일»과 «빈 자료»를 못 가렸다 — 실패 까닭을 error 로 돌려주는 오버로드(성공이면 error = null). 기존 Load 동작은 그대로.
    /// </summary>
    public static T? Load<T>(string json, out string? error) where T : class
    {
        try { error = null; return JsonSerializer.Deserialize<T>(json, Opt); }
        catch (JsonException ex) { error = ex.Message; return null; }
    }

    public static T Clone<T>(T v) where T : class => Load<T>(Save(v))!;
}
