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
