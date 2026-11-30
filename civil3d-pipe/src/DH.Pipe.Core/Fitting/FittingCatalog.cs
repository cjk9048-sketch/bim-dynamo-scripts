namespace DH.Pipe.Core.Fitting;

/// <summary>이음 형식 — 굴곡 허용각이 형식마다 다르다(자문 회신 1130 P0).</summary>
public enum JointKind
{
    /// <summary>KP 메커니컬 조인트(주철관).</summary>
    KpMechanical = 0,
    /// <summary>타이튼 조인트(주철관).</summary>
    Tyton = 1,
    /// <summary>용접(강관) — 이음에서 각을 흡수하지 않는다.</summary>
    Weld = 2,
}

/// <summary>
/// 곡관 제품 하나(규격 곡관). 곡관은 점이 아니라 «다리 둘이 꺾인 점에서 만나는 물건»이다 —
/// 다리 길이(꺾인 점 ~ 접속 끝)가 있어야 접합부의 자리와 두 곡관 사이에 들어갈 단관 길이를 셈할 수 있다(자문 회신 1130 P0 · P1).
/// </summary>
/// <param name="Material">관종 — DCIP · SP.</param>
/// <param name="Dn">호칭지름(mm).</param>
/// <param name="Deg">곡관의 명목 각(도).</param>
/// <param name="LegA">앞 다리 — 꺾인 점에서 앞 접속 끝까지(m).</param>
/// <param name="LegB">뒤 다리(m).</param>
/// <param name="Radius">중심선 반경(m · 참고).</param>
/// <param name="Auto">프로그램이 저절로 고를 수 있는가(90° 는 손으로 고를 때만 — JACK 1130).</param>
/// <param name="Source">근거(책 · 표 · 쪽).</param>
public sealed record BendProduct(string Material, int Dn, double Deg, double LegA, double LegB, double Radius, bool Auto, string Source)
{
    public string Name => Deg switch { 90 => "90°", 45 => "45°", 22.5 => "22½°", 11.25 => "11¼°", 5.625 => "5⅝°", _ => Deg.ToString("0.##") + "°" };
}

/// <summary>
/// 곡관 제품 목록 — 규격 각을 코드에 박아 두지 않고 «관종 · 관경마다 실제로 있는 제품»만 후보로 쓴다(자문 회신 1130: 5⅝° 는 대구경 강관에만).
/// 값의 출처:
///  · 주철관 = 한국주철관 «덕타일 주철관 핸드북(2020)» Ⅴ. 덕타일 주철 이형관 4 ~ 7(90° · 45° · 22½° · 11¼° 소켓곡관) 치수표의 R · t — 인쇄 93 ~ 97쪽. A형(양쪽 소켓) 기준.
///  · 강관 = «강관 핸드북» 부록 KS D 3578 상수도용 도복장 강관 이형관 부도 1 ~ 5(90° · 45° · 22½° · 11¼° · 5⅝° 곡관)의 L — 인쇄 157 ~ 161쪽(스캔본을 눈으로 읽어 옮김 → 검수 필요).
/// 표에 없는 관경은 후보를 내지 않는다(«제품 자료 없음») — 가까운 관경의 값으로 짐작하지 않는다.
/// </summary>
public static class FittingCatalog
{
    public const string SrcDi = "덕타일 주철관 핸드북(2020) 소켓곡관 치수표";
    public const string SrcSp = "강관 핸드북 KS D 3578 부도 1~5(눈으로 옮김 · 검수 필요)";

    private static readonly int[] DiDn = { 80, 100, 125, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200 };

    // 주철 소켓곡관: (R, t) mm — 관경 차례는 DiDn
    private static readonly (int R, int T)[] Di90 =
    {
        (75, 150), (95, 170), (120, 195), (145, 220), (195, 270), (240, 320), (290, 370), (340, 420), (390, 470), (435, 520), (485, 570), (580, 670),
        (680, 770), (775, 870), (870, 970), (970, 1070), (1070, 1170), (1165, 1270),
    };
    private static readonly (int R, int T)[] Di45 =
    {
        (88, 80), (100, 90), (120, 100), (145, 110), (200, 135), (245, 155), (300, 175), (350, 200), (400, 220), (450, 245), (495, 265), (595, 310),
        (695, 355), (795, 395), (895, 440), (995, 485), (1095, 525), (1195, 575),
    };
    private static readonly (int R, int T)[] Di22 =
    {
        (85, 65), (105, 65), (130, 75), (155, 80), (195, 90), (240, 100), (300, 110), (345, 120), (390, 135), (435, 145), (495, 155), (590, 175),
        (695, 200), (800, 220), (890, 245), (995, 265), (1050, 295), (1150, 310),
    };
    private static readonly (int R, int T)[] Di11 =
    {
        (75, 55), (115, 55), (125, 60), (150, 60), (185, 65), (230, 75), (310, 80), (345, 85), (380, 90), (415, 95), (495, 100), (570, 110),
        (685, 120), (760, 135), (875, 145), (995, 155), (1075, 165), (1195, 175),
    };

    private static readonly int[] SpDn =
    {
        80, 100, 125, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200, 1350, 1500,
        1600, 1650, 1800, 1900, 2000, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000,
    };

    // 강관 곡관의 L(꺾인 점 ~ 관 끝 · mm) — 관경 구간으로
    private static int Sp90(int dn) => dn switch
    {
        <= 125 => 400, 150 => 450, 200 => 500, 250 => 550, <= 350 => 600, 400 => 650, <= 500 => 700, 600 => 850, <= 800 => 950, 900 => 1050, <= 1100 => 1100,
        1200 => 1150, 1350 => 1200, 1500 => 1250, 1600 => 1350, 1650 => 1400, 1800 => 1450, 1900 => 1500, 2000 => 1550, 2100 => 1600, 2200 => 1650,
        2300 => 1700, 2400 => 1750, 2500 => 1800, 2600 => 1850, 2700 => 1900, 2800 => 1950, 2900 => 2000, _ => 2050,
    };
    private static int Sp45(int dn) => dn switch
    {
        <= 125 => 350, <= 300 => 450, <= 500 => 500, <= 700 => 750, <= 2000 => 1000, <= 2200 => 1050, <= 2400 => 1100, <= 2700 => 1150, <= 2900 => 1200, _ => 1250,
    };
    /// <summary>22½° · 11¼° · 5⅝° 는 같은 구간이다.</summary>
    private static int SpSmall(int dn) => dn switch { <= 150 => 200, <= 300 => 250, <= 500 => 500, <= 700 => 750, _ => 1000 };

    /// <summary>그 관종 · 관경에 있는 곡관 제품(각이 큰 것부터). 표에 없는 관경이면 빈 목록.</summary>
    public static List<BendProduct> Bends(string material, int dn)
    {
        var res = new List<BendProduct>();
        if (material == "SP")
        {
            if (Array.IndexOf(SpDn, dn) < 0) return res;
            res.Add(new BendProduct("SP", dn, 90, Sp90(dn) / 1000.0, Sp90(dn) / 1000.0, 0, false, SrcSp));
            res.Add(new BendProduct("SP", dn, 45, Sp45(dn) / 1000.0, Sp45(dn) / 1000.0, 0, true, SrcSp));
            res.Add(new BendProduct("SP", dn, 22.5, SpSmall(dn) / 1000.0, SpSmall(dn) / 1000.0, 0, true, SrcSp));
            res.Add(new BendProduct("SP", dn, 11.25, SpSmall(dn) / 1000.0, SpSmall(dn) / 1000.0, 0, true, SrcSp));
            if (dn >= 1000) res.Add(new BendProduct("SP", dn, 5.625, SpSmall(dn) / 1000.0, SpSmall(dn) / 1000.0, 0, true, SrcSp));     // 부도 5: 1000 ~ 3000
            return res;
        }
        int i = Array.IndexOf(DiDn, dn);
        if (i < 0) return res;
        void Add(double deg, (int R, int T) v, bool auto) => res.Add(new BendProduct("DCIP", dn, deg, v.T / 1000.0, v.T / 1000.0, v.R / 1000.0, auto, SrcDi));
        Add(90, Di90[i], false);
        Add(45, Di45[i], true);
        Add(22.5, Di22[i], true);
        Add(11.25, Di11[i], true);
        return res;
    }

    /// <summary>
    /// 이음의 최대 굴곡 허용각(도). 주철관 = 핸드북 «주철관 조인트부의 굴곡허용각도(상수도시설기준 2017 발췌)» — 인쇄 194 ~ 195쪽.
    /// 용접 = 0(흡수 안 함). 표에 없는 관경 · 형식은 null(«이음 자료 없음» — 정상으로 치지 않는다).
    /// JACK 1130: 설계에 쓰는 값 = 이 최대 허용각 그대로.
    /// </summary>
    public static double? MaxDeflection(JointKind kind, int dn)
    {
        if (kind == JointKind.Weld) return 0;
        if (Array.IndexOf(DiDn, dn) < 0) return null;
        if (kind == JointKind.KpMechanical)
            return dn switch { <= 150 => 5.0, <= 300 => 4.0, <= 500 => 3.0, <= 700 => 2.0, _ => 1.5 };
        return dn switch { <= 300 => 5.0, <= 400 => 4.0, <= 600 => 3.0, <= 900 => 2.5, _ => 2.0 };
    }

    public const string SrcJoint = "덕타일 주철관 핸드북(2020) 조인트부 굴곡허용각도 표(상수도시설기준 2017 발췌 · 인쇄 194~195쪽)";

    public static string JointName(JointKind k) => k switch { JointKind.KpMechanical => "KP 메커니컬", JointKind.Tyton => "타이튼", _ => "용접" };

    /// <summary>
    /// 두 곡관 사이에 넣는 단관의 기본 길이 · 최소 길이(m · 접속 끝에서 끝까지).
    /// ★근거 미확인 — 내가 정한 임시값이다(자문 회신 1130: 제품 · 접합 형식별 검증 전에는 제안값으로만). 사용자가 바꾼다.
    /// </summary>
    public static (double Default, double Min) Spool(int dn) => dn switch { <= 300 => (1.0, 0.5), <= 600 => (1.5, 1.0), <= 1000 => (2.0, 1.0), _ => (3.0, 1.5) };
}
