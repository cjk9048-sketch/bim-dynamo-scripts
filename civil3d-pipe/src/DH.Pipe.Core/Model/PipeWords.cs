namespace DH.Pipe.Core.Model;

/// <summary>
/// ★[JACK 1203 «구경 · 관경 · 관구경을 혼용해서 쓰니 프로그램은 이 세 낱말을 하나로 보고 · 관재질 역시 관재질 · 관종이 혼용되니 어떤 걸 써도 인식하게 — 모든 부분»]
/// 속성 칸의 이름이 «구경»인지 «관재질»인지 알아보는 한 곳. 표 · SHP · 객체 자료(OD)의 칸 이름을 따지는 곳은 모두 여기를 쓴다.
/// </summary>
public static class PipeWords
{
    /// <summary>구경을 뜻하는 낱말(같은 뜻으로 본다).</summary>
    public static readonly string[] Dia = { "구경", "관경", "관구경" };
    /// <summary>관재질을 뜻하는 낱말.</summary>
    public static readonly string[] Mat = { "관재질", "관종", "재질" };
    // 영문 · 약어 칸 이름(SHP · GIS 자료) — 정확히 같지 않아도 들어 있으면 그 뜻으로 본다
    private static readonly string[] DiaHints = { "구경", "관경", "DIAMETER", "DIA", "PIPE_D", "PIP_DIP", "DIP", "SIZE" };
    private static readonly string[] MatHints = { "재질", "관종", "MATERIAL", "MAT", "MOP", "PIPE_T", "KIND" };

    private static string Norm(string? s) => new string((s ?? "").Where(c => !char.IsWhiteSpace(c) && c != '_' && c != '-').ToArray()).ToUpperInvariant();

    /// <summary>그 이름이 구경을 뜻하는 낱말인가(구경 = 관경 = 관구경 · 빈칸 · 밑줄은 안 따짐).</summary>
    public static bool IsDia(string? name) { string n = Norm(name); return Dia.Any(w => n == w); }
    /// <summary>그 이름이 관재질을 뜻하는 낱말인가(관재질 = 관종 = 재질).</summary>
    public static bool IsMat(string? name) { string n = Norm(name); return Mat.Any(w => n == w); }

    /// <summary>길이를 뜻하는 칸 이름(빈칸 · 밑줄 · 대소문자 무시 — 정확히 같을 때만: «LEN» 이 든 다른 칸을 길이로 보지 않게).</summary>
    public static readonly string[] Len = { "연장", "관연장", "관로연장", "길이", "관길이", "LENGTH", "LEN", "PIPELEN", "PIPELENGTH", "PIPLEN" };
    /// <summary>★[검토 1205 낮음] 그 이름이 길이 칸인가 — 관을 둘로 나눌 때 원본 속성의 길이 칸을 길이 비율로 나누려고(전: 길이째 복사됐다).</summary>
    public static bool IsLen(string? name) { string n = Norm(name); return Len.Any(w => n == w); }

    /// <summary>
    /// ★[검토 1205 보통 1] 길이 값 x 를 둘로 나눈 관(선)의 앞 · 뒤 몫으로 — 앞 = x × frac(앞 / 전체 · 소수 digits 자리에서 반올림) · 뒤 = 나머지(앞 + 뒤 = x 정확히).
    /// 관 자료의 원본 속성(«DBF:» 길이 칸 — HydroOps.SplitProps)과 캐드 선의 객체 자료(OD 길이 칸 — 선을 자를 때)가 같이 쓴다.
    /// </summary>
    public static (decimal Front, decimal Rear) SplitLen(decimal x, double frac, int digits = 3)
    {
        double r = double.IsFinite(frac) ? Math.Clamp(frac, 0, 1) : 0.5;
        decimal f = Math.Round(x * (decimal)r, digits, MidpointRounding.AwayFromZero);
        return (f, x - f);
    }

    /// <summary>
    /// 글로 적힌 길이 값을 <see cref="SplitLen"/> 로 — ★[검토 1205 L-a] 단위가 붙은 글(«120 m» · «120m»)은 숫자만 나누고 단위는 두 몫에 그대로.
    /// 숫자로 시작하지 않거나(«약 120») 단위 쪽에 숫자가 있으면(«1,200 m» · «120 m2») false(두 몫 모두 그 글 그대로 — 부르는 쪽이 알림).
    /// </summary>
    public static bool TrySplitLen(string v, double frac, out string front, out string rear)
    {
        front = rear = v;
        var m = LenText.Match(v ?? "");
        if (!m.Success || !decimal.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal x)) return false;
        var (f, r) = SplitLen(x, frac);
        string unit = m.Groups[2].Value;
        front = Txt(f) + unit; rear = Txt(r) + unit;
        return true;
    }

    /// <summary>
    /// ★[검토 1205 F2] <see cref="TrySplitLen"/> 로 나눈 두 몫을 다시 하나로 — 숫자는 더하고 단위는 그대로(«60 m» + «60 m» = «120 m»).
    /// 둘 중 하나라도 못 읽거나 단위가 다르면 false(sum = 앞 글 그대로). 못 자른 분기 자리를 다시 붙일 때(EpaDockLink.CutTees).
    /// </summary>
    public static bool TryAddLen(string a, string b, out string sum)
    {
        sum = a;
        var ma = LenText.Match(a ?? ""); var mb = LenText.Match(b ?? "");
        if (!ma.Success || !mb.Success) return false;
        if (!decimal.TryParse(ma.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal x)
            || !decimal.TryParse(mb.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal y)) return false;
        string ua = ma.Groups[2].Value, ub = mb.Groups[2].Value;
        if (ua.Trim() != ub.Trim()) return false;
        sum = Txt(x + y) + ua;
        return true;
    }

    /// <summary>길이 글 = 숫자(앞) + 숫자 없는 단위(뒤 · 없어도 됨).</summary>
    private static readonly System.Text.RegularExpressions.Regex LenText =
        new(@"^\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)(\s*[^\d\s][^\d]*?)?\s*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// ★[검토 1205 보통 1] 객체 자료(OD) 한 줄(칸 이름 · 값)을 둘로 자른 선의 앞 · 뒤 몫으로 — 길이 칸(<see cref="IsLen"/>)만 frac 비율로(<see cref="SplitLen"/> — 합 = 원래 값) ·
    /// 나머지 칸은 둘 다 그대로. 값의 꼴은 그대로(정수 = 정수로 · 실수 · 글). 숫자가 아닌 길이 칸도 그대로.
    /// </summary>
    public static (object[] Front, object[] Rear) SplitLens(IReadOnlyList<string> names, object[] vals, double frac) => SplitLens(names, vals, frac, out _);

    /// <param name="unsplit">길이 칸인데 못 나눈 수(숫자로 못 읽는 글 · 잘못된 수 — 두 몫 모두 그 값 그대로) · ★[검토 1205 L-a] 부르는 쪽이 알림. 빈 칸은 안 셈.</param>
    public static (object[] Front, object[] Rear) SplitLens(IReadOnlyList<string> names, object[] vals, double frac, out int unsplit)
    {
        unsplit = 0;
        var front = (object[])vals.Clone();
        var rear = (object[])vals.Clone();
        for (int i = 0; i < vals.Length && i < names.Count; i++)
        {
            if (!IsLen(names[i])) continue;
            switch (vals[i])
            {
                case int iv:
                    { var (f, r) = SplitLen(iv, frac, 0); front[i] = (int)f; rear[i] = (int)r; break; }
                case double dv when double.IsFinite(dv) && Math.Abs(dv) < 1e15:
                    { var (f, r) = SplitLen((decimal)dv, frac); front[i] = (double)f; rear[i] = (double)r; break; }
                case string sv when TrySplitLen(sv, frac, out string fs, out string rs):
                    front[i] = fs; rear[i] = rs; break;
                case null:
                case string sv0 when sv0.Trim().Length == 0:
                    break;
                default:
                    unsplit++; break;
            }
        }
        return (front, rear);
    }

    private static string Txt(decimal d) => d.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>칸 이름들 가운데 구경 칸 — 같은 뜻의 낱말이 먼저, 없으면 그 낱말이 든 이름. 없으면 빈 글.</summary>
    public static string FindDia(IEnumerable<string> names) => Find(names, IsDia, DiaHints);
    /// <summary>칸 이름들 가운데 관재질 칸.</summary>
    public static string FindMat(IEnumerable<string> names) => Find(names, IsMat, MatHints);

    private static string Find(IEnumerable<string> names, Func<string?, bool> exact, string[] hints)
    {
        var list = names.ToList();
        foreach (string n in list) if (exact(n)) return n;
        foreach (string h in hints) foreach (string n in list) if (n.Contains(h, StringComparison.OrdinalIgnoreCase)) return n;
        return "";
    }
}
