using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DH.Pipe.Core.Hydro.Analysis;

/// <summary>
/// 단가표 한 줄(CSV 한 줄) — 구분 · 관종 · 관경(mm) · 항목 · 값 · 단위 · 기준연월 · 출처 · 비고.
/// 같은 키는 한 줄만 있다 — 키 = 구분 · 관종 · 관경 · 항목(구분 «지수»는 기준연월까지 · 구분 «시간대»는 값(시각 · 달)까지).
/// 관종이 빈 줄은 «공통»(그 관종의 줄이 없을 때 쓴다) · 관경이 빈 줄은 관경과 무관한 값.
/// 관경mm 칸은 가압장 줄에서 주관 관경으로, 2차식 계수 줄(항목#a · #b · #c)에서는 그 식을 쓰기 시작하는 관경(구간의 아래 끝 · 빈칸 = 0)으로 쓴다.
/// </summary>
public sealed record PriceRow(string Kind, string Material, double? DiaMm, string Item, double Value, string Unit = "", string YearMonth = "", string Source = "", string Note = "")
{
    /// <summary>어디서 왔나 — «처음 값»(엔진 내장 표) · «사용자»(사용자 표).</summary>
    public string Origin { get; init; } = "";
    /// <summary>사용자 값이 같은 키의 처음 값을 덮었는가.</summary>
    public bool Overrode { get; init; }
    /// <summary>
    /// 사용자 줄이 처음 값 줄과 출처 · 기준연월은 같고 값만 다르다(내보낸 표에서 값만 고친 줄) — 알림만 낸다.
    /// 시점 보정은 다른 줄처럼 기준연월 칸대로 한다(조정자 정함 N3 — 합치기를 하든 안 하든 같은 CSV 는 같은 값).
    /// </summary>
    public bool ValueOnlyEdit { get; init; }
    public string Key => PriceTable.KeyOf(Kind, Material, DiaMm, Item, YearMonth, Value);
}

/// <summary>
/// 단가 하나를 찾은 결과 — 값(표의 단위) · 단위 · 찾은 법(«표» · «보간» · «끝 값» · «2차식») · 쓴 줄들 · 알림(지수 보정 등) · 원 단위 값.
/// 쓴 줄들에서 출처 · 기준연월 · 사용자 고침 여부를 보고서에 낸다.
/// </summary>
/// <param name="Won">원 단위 값 — 단위가 «천원…»이면 × 1,000 · «백만원…»이면 × 1,000,000(지수 보정까지 한 값).</param>
public sealed record PriceQuote(double Value, string Unit, string How, IReadOnlyList<PriceRow> Rows, string Note, double Won)
{
    public bool Interpolated => How == "보간";
    public string Sources => string.Join(" · ", Rows.Select(r => r.Source.Trim()).Where(s => s.Length > 0).Distinct());
    public string YearMonths => string.Join(" · ", Rows.Select(r => PriceTable.NormYm(r.YearMonth)).Where(s => s.Length > 0).Distinct());
    public bool UserEdited => Rows.Any(r => r.Origin == PriceTable.OriginUser);
    /// <summary>
    /// 시점 보정을 하라고 했는데(보정 연월이 있음) 지수를 끝내 못 찾았거나 기준연월이 없는 줄을 썼다 — 값은 기준연월 값 그대로.
    /// 보정 연월을 안 줬는데(null) 표에 지수 줄이 하나도 없고 기준연월이 있는 줄을 쓴 것도 여기에 든다(L-a).
    /// </summary>
    public bool NotEscalated { get; init; }
    /// <summary>
    /// 지수 표가 성김 — 뒤의 지수 줄이 없어 앞의 지수 줄 값을 그대로 썼는데 그 줄이 12달(<see cref="PriceTable.IndexSparseMonths"/>) 넘게 떨어졌다:
    /// 그 거리(달 · 여러 줄이면 가장 먼 것). 0 이면 없음. 보정은 한 것이므로 <see cref="NotEscalated"/> 와 따로(조정자 정함 M-a).
    /// </summary>
    public int SparseIndexMonths { get; init; }
}

/// <summary>
/// ★[JACK 1206 «단가는 표준단가 자료를 찾아서 산정하고 수정가능하게»] 단가표 — CSV 로 읽고 쓰는 표.
///   칸: 구분,관종,관경mm,항목,값,단위,기준연월,출처,비고
///   · 처음 값 표는 엔진 안의 내장 자원(Hydro/Analysis/단가_처음값.csv) — 사용자 표가 같은 키로 덮는다(<see cref="Merge"/>).
///   · 엔진이 셈에 쓰는 구분: 관로공사 · 가압장 · 지수 · 전기요금기본 · 전기요금량 · 전기요금기타 · 시간대.
///     «…(참고)» 구분(관로시공 · 토공 · 포장복구 · 배수지 · 다른 계열 지수)은 셈에 안 쓰고 읽기 · 쓰기 · 합치기만 한다.
///   · 관로공사 항목: «포장/직접비» · «포장/간접비»(원/m) · «포장/간접비율»(%) · «포장/개략공사비»(총공사비, 원/m) · «공사계수/교체» · «공사계수/갱생»(배).
///     포장 이름(ASP포장 · 콘크리트포장 · 비포장 · 토사 …)은 표에서 읽는다(<see cref="Grounds"/>).
///   · 관경 보간: 같은 구분 · 관종 · 항목의 관경 줄 사이는 선형 보간(«보간») · 밖은 2차식 줄(항목#a · #b · #c → a·D² + b·D + c)이 있으면 그것(«2차식»),
///     없으면 끝 값(«끝 값»). 2차식의 세 계수는 같은 관종 묶음 · 같은 관경 구간에서만 고른다.
///   · 시점 보정: 구분 «지수» · 항목 «건설공사비지수» 줄(기준연월 = 그 지수의 연월 · «2014» 처럼 해만 있으면 연평균)로
///     값 × (지수[지금] ÷ 지수[기준연월]). 지금을 안 주면 표의 지수 줄 가운데 가장 늦은 달.
///     그 연월의 지수 줄이 없으면 <see cref="IndexFind"/> 차례(달 → 앞뒤 줄 직선 보간(연평균은 그해 7월) · 해 → 연평균 줄 → 그해 달 줄 6개 이상의 평균
///     → 7월 보간 · 둘 다 앞 줄만 있으면 그 값 · 12달 넘게 떨어지면 «지수 표가 성김»)로 찾고 메모에 적는다.
///   · 단위: «천원…» × 1,000 · «백만원…» × 1,000,000 으로 원 값(<see cref="PriceQuote.Won"/>).
///   · 전기요금: «전기요금기본» · «전기요금량»(관종 칸 = 계약종별) · «전기요금기타» · «시간대»로 <see cref="ToTariff"/>.
/// </summary>
public sealed class PriceTable
{
    public const string Header = "구분,관종,관경mm,항목,값,단위,기준연월,출처,비고";
    public const string OriginDefault = "처음 값", OriginUser = "사용자";
    public const string IndexKind = "지수", IndexItem = "건설공사비지수";
    /// <summary>지수 표가 성김 기준(달) — 앞 줄만 있을 때 이보다 멀리 떨어진 값을 쓰면 알린다(조정자 정함 M-a).</summary>
    public const int IndexSparseMonths = 12;
    /// <summary>해를 물을 때 그해 달 줄 평균을 쓰는 최소 달 수 — 이보다 적으면 그해 7월로 보고 앞뒤 줄을 직선 보간(조정자 정함 M-a).</summary>
    public const int YearAverageMinMonths = 6;
    /// <summary>해 물음의 달 평균 — 1~6월 · 7~12월에 각각 있어야 하는 최소 달 수(조정자 정함 F4).</summary>
    public const int HalfYearMinMonths = 3;
    public const string PipeKind = "관로공사", BoosterKind = "가압장", BoosterItem = "가압펌프실", WorkFactor = "공사계수";
    public const string BasicKind = "전기요금기본", EnergyKind = "전기요금량", EtcKind = "전기요금기타", BandKind = "시간대";
    /// <summary>계약종별을 안 주면 쓰는 종별 — 이 종별 줄이 없으면 표의 첫 종별.</summary>
    public const string DefaultGrade = "산업용(을) 고압A 선택Ⅱ";
    /// <summary>내장 자원 이름(csproj 의 LogicalName 과 같아야 한다).</summary>
    public const string ResourceName = "DH.Pipe.Core.Hydro.Analysis.PriceDefaults.csv";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public List<PriceRow> Rows { get; } = new();
    public List<string> Warnings { get; } = new();

    private static string Norm(string? s) => (s ?? "").Trim().ToUpperInvariant();

    /// <summary>
    /// 줄의 키 — 구분 · 관종 · 관경 · 항목(대소문자 · 앞뒤 공백 무시). 구분 «지수»는 기준연월까지(연월마다 지수 값이 따로 있음) ·
    /// 구분 «시간대»는 값까지(한 항목에 한 줄 한 시각 · 한 달).
    /// </summary>
    public static string KeyOf(string kind, string material, double? diaMm, string item, string yearMonth = "", double value = 0)
    {
        string k = $"{Norm(kind)}|{Norm(material)}|{(diaMm is double d ? d.ToString("0.###", Inv) : "")}|{Norm(item)}";
        if (Norm(kind) == Norm(IndexKind)) k += "|" + NormYm(yearMonth);
        else if (Norm(kind) == Norm(BandKind)) k += "|" + value.ToString("0.###", Inv);
        return k;
    }

    private static readonly string[] MonthNames = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    /// <summary>
    /// 연월 글 → «yyyy-MM»(2025-01 · 2025.1 · 202501 · 2025-01-15 · 2026년 9월 을 읽음) · 해만 있으면 «yyyy»(연평균 — 2014 · 2014년). 못 읽으면 빈 글.
    ///   1) «4자리 해 + 구분(- . / 년) + 1~2자리 달» 꼴을 먼저 읽는다(«2026-09 (May 잠정)» → 2026-09 · 달이 1~12 밖이면 빈 글).
    ///   2) 엑셀이 날짜로 바꿔 쓴 꼴(«Sep-26» · «26-Sep» · «1-Sep-26» · «September 2026» · «Sept. 2026»)은 달 이름(약자 · 온 이름만 — «Decimal» 은 아님)과
    ///      4자리 해, 없으면 2자리 수를 해(엑셀 규칙: 00~29 → 20xx · 30~99 → 19xx)로 읽는다. 달 이름 옆에 1자리 수뿐이면(«1-Sep» — 일-달) 해 근거가 없어 빈 글.
    ///   3) 그 밖은 숫자 덩이로(«202609» · «2014»).
    /// </summary>
    public static string NormYm(string? s)
    {
        s ??= "";
        var num = Regex.Match(s, @"(?<!\d)(\d{4})\s*(?:[-./]|년)\s*(\d{1,2})(?!\d)");
        if (num.Success)
        {
            int y0 = int.Parse(num.Groups[1].Value, Inv), m0 = int.Parse(num.Groups[2].Value, Inv);
            return y0 >= 1900 && y0 <= 9999 && m0 >= 1 && m0 <= 12 ? $"{y0:0000}-{m0:00}" : "";
        }
        var name = Regex.Match(s, @"(?i)(?<![A-Za-z])(jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)(?![A-Za-z])");
        if (name.Success)
        {
            int mo = Array.IndexOf(MonthNames, name.Groups[1].Value[..3].ToUpperInvariant()) + 1;
            var nums = Regex.Matches(s, @"\d+").Select(x => x.Value).ToList();
            string? yy = nums.FirstOrDefault(x => x.Length == 4) ?? nums.LastOrDefault(x => x.Length == 2);
            if (yy == null || !int.TryParse(yy, NumberStyles.Integer, Inv, out int yr)) return "";
            if (yy.Length == 2) yr += yr < 30 ? 2000 : 1900;
            return yr >= 1900 && yr <= 9999 ? $"{yr:0000}-{mo:00}" : "";
        }
        var parts = Regex.Split(s, @"\D+").Where(p => p.Length > 0).ToArray();
        int y, m;
        if (parts.Length >= 2 && int.TryParse(parts[0], out y) && int.TryParse(parts[1], out m)) { }
        else if (parts.Length == 1 && parts[0].Length == 6 && int.TryParse(parts[0][..4], out y) && int.TryParse(parts[0][4..], out m)) { }
        else if (parts.Length == 1 && parts[0].Length == 4 && int.TryParse(parts[0], out y)) return y >= 1900 && y <= 9999 ? $"{y:0000}" : "";
        else return "";
        return y >= 1900 && y <= 9999 && m >= 1 && m <= 12 ? $"{y:0000}-{m:00}" : "";
    }

    /// <summary>단위 칸의 원 배수 — «백만원…» × 1,000,000 · «천원…» × 1,000 · 그 밖 × 1.</summary>
    public static double WonPerUnit(string? unit)
    {
        string u = (unit ?? "").Trim();
        return u.StartsWith("백만원") ? 1e6 : u.StartsWith("천원") ? 1e3 : 1;
    }

    // ── CSV ─────────────────────────────────────────────

    /// <summary>
    /// CSV 글 읽기 — 첫 줄이 머리(«구분» · «값» 이 있음)면 칸 이름으로 찾고, 아니면 정해진 차례로 읽는다. 따옴표 칸(쉼표 · 줄바꿈 · "" 포함) 됨.
    /// 값을 못 읽는 줄 · 구분이 빈 줄은 빼고 알린다. 같은 키가 두 번이면 뒤의 줄. 글 맨 앞의 BOM 은 뗀다.
    /// 글 칸이 «'=» · «'+» · «'-» · «'@» 로 시작하면 앞의 «'»(엑셀 수식 막음 — <see cref="ToCsv"/>)를 뗀다.
    /// </summary>
    public static PriceTable Parse(string csv, string origin = OriginUser)
    {
        var t = new PriceTable();
        string text = (csv ?? "").TrimStart('﻿');
        var recs = Records(text);
        string[] names = { "구분", "관종", "관경mm", "항목", "값", "단위", "기준연월", "출처", "비고" };
        var col = Enumerable.Range(0, names.Length).ToArray();
        int start = 0;
        if (recs.Count > 0 && recs[0].Select(c => c.Trim()).ToList() is var head && head.Contains("구분") && head.Contains("값"))
        {
            for (int i = 0; i < names.Length; i++)
            {
                col[i] = head.IndexOf(names[i]);
                if (col[i] < 0 && names[i] == "관경mm") col[i] = head.IndexOf("관경");
            }
            start = 1;
        }
        else if (text.Contains('�')) t.Warnings.Add("머리 줄을 못 찾았고 깨진 글자(�)가 있음 — 글자표 확인(UTF-8 또는 CP949 로 저장할 것)");
        var at = new Dictionary<string, int>();
        int bad = 0, twice = 0;
        for (int k = start; k < recs.Count; k++)
        {
            var f = recs[k];
            if (f.All(x => x.Trim().Length == 0)) continue;
            string C(int i) => col[i] >= 0 && col[i] < f.Count ? f[col[i]].Trim() : "";
            string T(int i) => Unescape(C(i));
            string dia = C(2), val = C(4).Replace(",", "");
            if (T(0).Length == 0 || !double.TryParse(val, NumberStyles.Float, Inv, out double v) || !double.IsFinite(v)) { bad++; continue; }
            double? d = null;
            if (dia.Length > 0) { if (double.TryParse(dia.Replace(",", ""), NumberStyles.Float, Inv, out double dv) && double.IsFinite(dv)) d = dv; else { bad++; continue; } }
            var row = new PriceRow(T(0), T(1), d, T(3), v, T(5), T(6), T(7), T(8)) { Origin = origin };
            if (at.TryGetValue(row.Key, out int j)) { t.Rows[j] = row; twice++; }
            else { at[row.Key] = t.Rows.Count; t.Rows.Add(row); }
        }
        if (bad > 0) t.Warnings.Add($"못 읽은 줄 {bad}개(구분이 비었거나 값 · 관경이 숫자가 아님) — 뺌");
        if (twice > 0) t.Warnings.Add($"같은 키(구분 · 관종 · 관경 · 항목)가 두 번 나온 줄 {twice}개 — 뒤의 줄을 씀");
        return t;
    }

    /// <summary>
    /// CSV 글 — 머리 줄 + 줄마다 9칸(쉼표 · 따옴표 · 줄바꿈이 든 칸은 따옴표로 묶음).
    /// 글 칸이 = · + · @ (또는 숫자가 아닌 -)로 시작하면 앞에 «'»를 붙인다(엑셀이 수식으로 읽지 않게 — <see cref="Parse"/> 가 뗀다).
    /// </summary>
    public string ToCsv()
    {
        var sb = new StringBuilder(Header).Append("\r\n");
        foreach (var r in Rows)
            sb.Append(string.Join(",", new[]
            {
                Escape(r.Kind), Escape(r.Material), r.DiaMm is double d ? d.ToString("0.###", Inv) : "", Escape(r.Item), r.Value.ToString("0.############", Inv),
                Escape(r.Unit), Escape(r.YearMonth), Escape(r.Source), Escape(r.Note),
            }.Select(Quote))).Append("\r\n");
        return sb.ToString();
    }

    private static string Escape(string s) =>
        s.Length > 0 && (s[0] is '=' or '+' or '@' || (s[0] == '-' && s.Length > 1 && !double.TryParse(s, NumberStyles.Float, Inv, out _))) ? "'" + s : s;

    private static string Unescape(string s) => s.Length > 1 && s[0] == '\'' && s[1] is '=' or '+' or '-' or '@' ? s[1..] : s;

    private static string Quote(string s) => s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    /// <summary>CSV 글 → 줄(칸 목록)들 — 따옴표 안의 쉼표 · 줄바꿈은 칸의 글.</summary>
    internal static List<List<string>> Records(string text, char sep = ',')
    {
        var recs = new List<List<string>>();
        var cur = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c != '"') sb.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                else q = false;
            }
            else if (c == '"' && sb.Length == 0) q = true;      // ★[중간 점검 1209 독립 검토 6] 칸 맨 앞의 따옴표만 묶음의 시작 — 칸 가운데의 «12"관» 같은 따옴표가 파일 끝까지를 한 칸으로 삼켰다
            else if (c == sep) { cur.Add(sb.ToString()); sb.Clear(); }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                cur.Add(sb.ToString()); sb.Clear(); recs.Add(cur); cur = new List<string>();
            }
            else sb.Append(c);
        }
        if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); recs.Add(cur); }
        return recs;
    }

    /// <summary>
    /// 파일 바이트 → 글. BOM 이 있으면 그 글자표(UTF-8 · UTF-16) · 없으면 엄격한 UTF-8 로 읽어 보고, 안 되면 CP949(한국어 엑셀 «CSV(쉼표로 분리)»)로 읽고 알린다.
    /// </summary>
    internal static string Decode(byte[] b, List<string> notes)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(false).GetString(b, 3, b.Length - 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            notes.Add("UTF-8 이 아님 — CP949(한국어 엑셀 CSV)로 읽음");
            return Encoding.GetEncoding(949).GetString(b);
        }
    }

    /// <summary>CSV 파일 읽기 — 글자표는 <see cref="Decode"/>(BOM · UTF-8 · CP949).</summary>
    public static PriceTable Read(string path, string origin = OriginUser)
    {
        var notes = new List<string>();
        var t = Parse(Decode(File.ReadAllBytes(path), notes), origin);
        t.Warnings.InsertRange(0, notes);
        return t;
    }

    /// <summary>CSV 파일 쓰기(UTF-8 BOM — 엑셀이 한글을 바로 읽게).</summary>
    public void Write(string path) => File.WriteAllText(path, ToCsv(), new UTF8Encoding(true));

    /// <summary>엔진에 내장된 처음 값 표(Hydro/Analysis/단가_처음값.csv). 자원이 없으면 빈 표 + 알림.</summary>
    public static PriceTable Defaults()
    {
        using var s = typeof(PriceTable).Assembly.GetManifestResourceStream(ResourceName);
        if (s == null) { var e = new PriceTable(); e.Warnings.Add("내장 단가표 없음 — 빈 표"); return e; }
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var notes = new List<string>();
        var t = Parse(Decode(ms.ToArray(), notes), OriginDefault);
        t.Warnings.InsertRange(0, notes);
        return t;
    }

    /// <summary>시간대 줄의 묶음 — 항목 «여름/경부하» → «여름» · «계절/여름» → «계절».</summary>
    private static string BandGroup(PriceRow r) => Norm(r.Item.Split('/')[0].Replace(" ", "").Replace("·", ""));

    private static string YmOrRaw(PriceRow r) => NormYm(r.YearMonth) is { Length: > 0 } n ? n : r.YearMonth.Trim();

    /// <summary>
    /// 합치기 — 처음 값 표에 사용자 표를 같은 키로 덮는다. 덮은 줄은 «사용자» · Overrode = 참, 새 키는 뒤에 붙는다.
    ///   · 값 · 출처 · 기준연월이 다 같은 사용자 줄(내보낸 표를 그대로 다시 넣음)은 처음 값 줄 그대로 둔다(사용자 고침 아님).
    ///   · 값만 다르고 출처 · 기준연월이 같은 줄은 사용자 줄로 덮고 «기준연월도 고칠 것»을 알린다(<see cref="PriceRow.ValueOnlyEdit"/>) —
    ///     시점 보정은 기준연월 칸대로 한다(합치기를 안 하고 사용자 표만 써도 같은 값).
    ///   · 구분 «시간대»는 묶음(계절 하나 · «계절» 달 줄들)째 바꾼다 — 사용자 표의 한 묶음 줄이 처음 값과 다르면 그 묶음의 처음 값 줄은 모두 빼고 사용자 줄만 둔다(섞지 않음).
    /// </summary>
    public static PriceTable Merge(PriceTable baseTable, PriceTable user)
    {
        var t = new PriceTable();
        t.Warnings.AddRange(baseTable.Warnings); t.Warnings.AddRange(user.Warnings);
        static bool IsBand(PriceRow r) => Norm(r.Kind) == Norm(BandKind);
        static string Sig(PriceRow r) => r.Key + "|" + r.Source.Trim() + "|" + YmOrRaw(r);
        var baseGroups = baseTable.Rows.Where(IsBand).GroupBy(BandGroup).ToDictionary(g => g.Key, g => new HashSet<string>(g.Select(Sig)));
        var touched = new List<string>();
        foreach (var g in user.Rows.Where(IsBand).GroupBy(BandGroup))
            if (!baseGroups.TryGetValue(g.Key, out var bs) || !bs.SetEquals(g.Select(Sig))) touched.Add(g.Key);
        var at = new Dictionary<string, int>();
        foreach (var r in baseTable.Rows)
        {
            if (IsBand(r) && touched.Contains(BandGroup(r))) continue;
            at[r.Key] = t.Rows.Count; t.Rows.Add(r);
        }
        int valueOnly = 0;
        foreach (var r in user.Rows)
        {
            if (IsBand(r))
            {
                string g = BandGroup(r);
                if (!touched.Contains(g)) continue;                     // 처음 값과 같은 묶음 — 처음 값 그대로
                var u = r with { Origin = OriginUser, Overrode = baseGroups.ContainsKey(g) };
                if (at.TryGetValue(u.Key, out int k)) t.Rows[k] = u;
                else { at[u.Key] = t.Rows.Count; t.Rows.Add(u); }
                continue;
            }
            if (at.TryGetValue(r.Key, out int j))
            {
                var b = t.Rows[j];
                bool sameSrc = b.Source.Trim() == r.Source.Trim() && YmOrRaw(b) == YmOrRaw(r);
                if (sameSrc && Math.Abs(b.Value - r.Value) <= 1e-12 * Math.Max(1, Math.Abs(b.Value))) continue;
                if (sameSrc) valueOnly++;
                t.Rows[j] = r with { Origin = OriginUser, Overrode = true, ValueOnlyEdit = sameSrc };
            }
            else { at[r.Key] = t.Rows.Count; t.Rows.Add(r with { Origin = OriginUser, Overrode = false }); }
        }
        if (touched.Count > 0) t.Warnings.Add($"사용자 표의 시간대 줄로 바꾼 묶음: {string.Join(" · ", touched)} — 그 묶음의 처음 값 줄은 모두 뺌(섞지 않음)");
        if (valueOnly > 0) t.Warnings.Add($"값만 바뀌고 출처 · 기준연월은 처음 값 그대로인 줄 {valueOnly}개 — 값을 지금 값으로 고쳤다면 기준연월도 지금으로 고치세요(기준연월 칸대로 시점 보정함)");
        return t;
    }

    // ── 지수 · 시점 보정 ──────────────────────────────────

    /// <summary>그 연월(또는 해 — 연평균)의 지수 값(구분 «지수» · 항목 기본 «건설공사비지수»). 없으면 null.</summary>
    public double? IndexAt(string yearMonth, string item = IndexItem)
    {
        string ym = NormYm(yearMonth);
        if (ym.Length == 0) return null;
        var r = Rows.FirstOrDefault(x => Norm(x.Kind) == Norm(IndexKind) && Norm(x.Item) == Norm(item) && NormYm(x.YearMonth) == ym && x.Value > 0);
        return r?.Value;
    }

    /// <summary>표의 지수 줄 가운데 가장 늦은 연월(없으면 빈 글) — 시점 보정의 «지금» 처음 값.</summary>
    public string LatestIndexYm(string item = IndexItem) =>
        Rows.Where(x => Norm(x.Kind) == Norm(IndexKind) && Norm(x.Item) == Norm(item) && x.Value > 0)
            .Select(x => NormYm(x.YearMonth)).Where(s => s.Length > 0).OrderBy(s => s, StringComparer.Ordinal).LastOrDefault() ?? "";

    /// <summary>
    /// 지수 찾기(조정자 정함 N2 · M-a · 달 물음 규칙 1206) — 그 연월의 줄이 없으면 이 차례로 찾고 어떻게 찾았는지 how 에 적는다(그 연월 줄이면 빈 글):
    ///   · 달(yyyy-MM): 1) 같은 달 줄 2) 앞뒤 줄 직선 보간 — 연평균 줄은 그해 7월에 두고 달 줄과 한 줄로 세운다(같은 자리면 달 줄)
    ///     3) 앞 줄만 있으면 그 값 4) 뒤 줄만 있으면 같은 해에서 가장 가까운 뒤 줄(달 줄이든 7월에 둔 연평균이든 · 같은 자리면 달 줄 — F5)
    ///     — 메모 «앞 지수 줄 없음 — 같은 해 …»(2014-01~06 → 2014 연평균) · 같은 해 줄이 없으면 null.
    ///     앞 줄이 있으면 같은 해 연평균을 먼저 쓰지 않는다(값이 가파르게 오른 해의 오차 — 2021-03 은 111.5 가 아니라 107.67).
    ///   · 해(yyyy): 1) 연평균 줄 2) 그해 달 줄이 6개(<see cref="YearAverageMinMonths"/>) 이상이고 1~6월 · 7~12월에 각각 3개(<see cref="HalfYearMinMonths"/>) 이상이면
    ///     그 평균(반년에 몰린 달로 평균 내지 않게 — F4) 3) 그해 7월로 보고 앞뒤 줄 직선 보간 4) 앞 줄만 있으면 그 값.
    ///   앞 줄만 쓸 때 12달(<see cref="IndexSparseMonths"/>) 넘게 떨어졌으면 staleMonths = 그 거리(how 에 «지수 표가 성김(n달 떨어진 값)»).
    /// 그 밖에 앞 줄이 없으면 null(뒤 줄만으로는 보정하지 않음).
    /// </summary>
    public double? IndexFind(string yearMonth, out string how, string item = IndexItem) => IndexFind(yearMonth, out how, out _, item);

    /// <inheritdoc cref="IndexFind(string, out string, string)"/>
    public double? IndexFind(string yearMonth, out string how, out int staleMonths, string item = IndexItem)
    {
        how = ""; staleMonths = 0;
        string ym = NormYm(yearMonth);
        if (ym.Length == 0) return null;
        var idx = Rows.Where(x => Norm(x.Kind) == Norm(IndexKind) && Norm(x.Item) == Norm(item) && x.Value > 0 && double.IsFinite(x.Value))
            .Select(x => (Ym: NormYm(x.YearMonth), x.Value)).Where(x => x.Ym.Length > 0).ToList();
        foreach (var x in idx) if (x.Ym == ym) return x.Value;
        string year = ym[..4], head;
        if (ym.Length == 7) head = $"{ym} 지수 없음";
        else
        {
            var months = idx.Where(x => x.Ym.Length == 7 && x.Ym.StartsWith(year + "-", StringComparison.Ordinal)).ToList();
            int first = months.Count(x => int.Parse(x.Ym[5..], Inv) <= 6), second = months.Count - first;
            if (months.Count >= YearAverageMinMonths && first >= HalfYearMinMonths && second >= HalfYearMinMonths)
            { how = $"{ym} 연평균 줄 없음 — {year}년 {months.Count}달 평균"; return months.Average(x => x.Value); }
            string why = months.Count == 0 ? "" : months.Count < YearAverageMinMonths ? $"(그해 달 줄 {months.Count}개 — {YearAverageMinMonths}개 미만)"
                : $"(그해 달 줄 {months.Count}개 — 1~6월 {first}개 · 7~12월 {second}개, 반년에 {HalfYearMinMonths}개 미만)";
            head = $"{ym} 연평균 줄 없음{why} · {year}-07 로 봄";
        }
        static int Ord(string s) => int.Parse(s[..4], Inv) * 12 + (s.Length == 7 ? int.Parse(s[5..], Inv) - 1 : 6);   // 연평균 · 해 물음 = 그해 7월
        static string Label(string s) => s.Length == 4 ? s + " 연평균" : s;
        int at = Ord(ym);
        var prev = idx.Where(x => Ord(x.Ym) <= at).OrderByDescending(x => Ord(x.Ym)).ThenByDescending(x => x.Ym.Length).ToList();
        if (prev.Count == 0)
        {
            // F5: 같은 해의 뒤 줄 가운데 가장 가까운 것(같은 자리면 달 줄)
            var same = ym.Length == 7 ? idx.Where(x => x.Ym[..4] == year).OrderBy(x => Ord(x.Ym)).ThenByDescending(x => x.Ym.Length).ToList() : new();
            if (same.Count == 0) return null;
            how = $"{ym} 앞 지수 줄 없음 — 같은 해 " + (same[0].Ym.Length == 4 ? $"연평균({year})" : $"가장 가까운 뒤 줄 {same[0].Ym}");
            return same[0].Value;
        }
        var p = prev[0];
        int gap = at - Ord(p.Ym);
        if (gap == 0) { how = $"{head} — {Label(p.Ym)}" + (p.Ym.Length == 4 && ym.Length == 7 ? "(연평균은 그해 7월)" : ""); return p.Value; }
        var next = idx.Where(x => Ord(x.Ym) > at).OrderBy(x => Ord(x.Ym)).ThenByDescending(x => x.Ym.Length).ToList();
        if (next.Count > 0)
        {
            var n = next[0];
            double t = (double)gap / (Ord(n.Ym) - Ord(p.Ym));
            how = $"{head} — {Label(p.Ym)} ~ {Label(n.Ym)} 직선 보간" + (p.Ym.Length == 4 || n.Ym.Length == 4 ? "(연평균은 그해 7월)" : "");
            return p.Value + (n.Value - p.Value) * t;
        }
        how = $"{head} — 앞의 가장 가까운 {Label(p.Ym)}";
        if (gap > IndexSparseMonths) { staleMonths = gap; how += $" · 지수 표가 성김({gap}달 떨어진 값)"; }
        return p.Value;
    }

    /// <summary>
    /// 시점 보정 — 값 × 지수[toYm] ÷ 지수[fromYm]. 그 연월의 지수 줄이 없으면 <see cref="IndexFind(string, out string, string)"/> 차례로 찾고 notes 에 적는다. 끝내 없으면 null.
    /// </summary>
    public double? Escalate(double value, string fromYm, string toYm, string item = IndexItem, List<string>? notes = null) =>
        Escalate(value, fromYm, toYm, out _, item, notes);

    /// <inheritdoc cref="Escalate(double, string, string, string, List{string}?)"/>
    /// <param name="staleMonths">앞 줄만 써서 12달 넘게 떨어진 지수 값을 쓴 거리(달 · 두 끝 가운데 먼 것 · 없으면 0).</param>
    public double? Escalate(double value, string fromYm, string toYm, out int staleMonths, string item = IndexItem, List<string>? notes = null)
    {
        staleMonths = 0;
        string f = NormYm(fromYm), t = NormYm(toYm);
        if (f.Length == 0 || t.Length == 0) return null;
        if (f == t) return value;
        if (IndexFind(f, out string hf, out int sf, item) is not double a || IndexFind(t, out string ht, out int st, item) is not double b) return null;
        staleMonths = Math.Max(sf, st);
        if (hf.Length > 0) notes?.Add(hf);
        if (ht.Length > 0) notes?.Add(ht);
        return value * b / a;
    }

    // ── 단가 찾기 ───────────────────────────────────────

    /// <summary>
    /// 단가 하나 — 같은 구분 · 항목의 그 관종 줄(없으면 관종이 빈 «공통» 줄)에서 관경으로 찾는다.
    ///   관경이 표에 있음(±0.5 mm) → «표» · 두 관경 사이 → 선형 «보간» · 표 밖 → 2차식 줄이 있으면(useCurve) «2차식», 없으면 가까운 끝 «끝 값»(메모 «표 밖 — 끝 값(D80)»).
    ///   관종 줄이 그 관경을 덮지 못하고(관종 줄의 관경 범위 밖) 공통 줄이 덮으면 공통 줄을 쓴다(메모 «관종 표 밖 — 공통 값» · 조정자 정함 N4).
    ///   관경 줄이 없고 관경이 빈 줄이 있으면 그 값(«표»). 아무것도 없으면 null(«단가 없음»).
    /// 시점 보정: atYearMonth = null → 표의 가장 늦은 지수 달 · 빈 글 → 보정 안 함 · 그 밖 → 그 연월(못 읽으면 알리고 보정 안 함).
    /// 지수를 끝내 못 찾았거나 기준연월이 없는 줄을 쓰면 <see cref="PriceQuote.NotEscalated"/>. 보정 연월이 null 인데 표에 지수 줄이 없고
    /// 기준연월이 있는 줄을 쓰면 그것도 NotEscalated(L-a — 보정이 안 된 값이 합계로 나가지 않게). 앞의 지수 줄만 써서 12달 넘게 떨어지면 <see cref="PriceQuote.SparseIndexMonths"/>.
    /// 셈은 줄마다 원 값(단위 배수 × 지수 보정)으로 한 뒤, Value 는 첫 줄의 단위로 되돌려 낸다.
    /// </summary>
    public PriceQuote? Quote(string kind, string material, string item, double diaMm, string? atYearMonth = null, bool useCurve = true)
    {
        var notes = new List<string>();
        string to = ResolveAt(atYearMonth, notes);
        bool notEsc = atYearMonth != null && atYearMonth.Trim().Length > 0 && to.Length == 0;
        bool noIndex = atYearMonth == null && to.Length == 0;          // 보정하라는 처음 값(null)인데 지수 줄이 하나도 없음
        int stale = 0;
        List<PriceRow> Of(string it, bool mine) => Rows.Where(r => Norm(r.Kind) == Norm(kind) && Norm(r.Item) == Norm(it)
            && (mine ? Norm(r.Material) == Norm(material) : r.Material.Trim().Length == 0)).ToList();
        bool Covers(List<PriceRow> rs)
        {
            var ds = rs.Where(r => r.DiaMm != null).Select(r => r.DiaMm!.Value).ToList();
            return ds.Count == 0 ? rs.Any(r => r.DiaMm == null) : diaMm >= ds.Min() - 0.5 && diaMm <= ds.Max() + 0.5;
        }
        var rows = Of(item, true);
        if (rows.Count == 0) rows = Of(item, false);
        else if (material.Trim().Length > 0 && double.IsFinite(diaMm) && !Covers(rows) && Of(item, false) is { Count: > 0 } common && Covers(common))
        {
            rows = common;
            notes.Add("관종 표 밖 — 공통 값");
        }
        double W(PriceRow r)
        {
            if (noIndex && NormYm(r.YearMonth).Length > 0) { notEsc = true; notes.Add("표에 지수 줄이 없음 — 시점 보정 못 함(기준연월 값 그대로)"); }
            double w = Esc(r.Value * WonPerUnit(r.Unit), r, to, notes, out bool ok, out int st);
            if (!ok) notEsc = true;
            stale = Math.Max(stale, st);
            return w;
        }
        PriceQuote Q(double won, string how, params PriceRow[] used)
        {
            var units = used.Select(u => u.Unit.Trim()).Where(u => u.Length > 0).Distinct().ToList();
            if (units.Count > 1) notes.Add("단위가 다른 줄을 섞음(" + string.Join(" · ", units) + ")");
            string unit = units.FirstOrDefault() ?? "";
            return new PriceQuote(won / WonPerUnit(unit), unit, how, used, string.Join(" · ", notes.Distinct()), won) { NotEscalated = notEsc, SparseIndexMonths = stale };
        }
        PriceQuote? Curve()
        {
            if (!useCurve) return null;
            foreach (bool mine in material.Trim().Length > 0 ? new[] { true, false } : new[] { false })
            {
                var a = Of(item + "#a", mine); var b = Of(item + "#b", mine); var c = Of(item + "#c", mine);
                static double Lb(PriceRow r) => r.DiaMm ?? 0;
                var bounds = a.Select(Lb).Where(x => x <= diaMm + 0.5 && b.Any(r => Lb(r) == x) && c.Any(r => Lb(r) == x)).ToList();
                if (bounds.Count == 0) continue;
                double lb = bounds.Max();
                PriceRow ra = a.First(r => Lb(r) == lb), rb = b.First(r => Lb(r) == lb), rc = c.First(r => Lb(r) == lb);
                double won = W(ra) * diaMm * diaMm + W(rb) * diaMm + W(rc);
                return won > 0 ? Q(won, "2차식", ra, rb, rc) : null;
            }
            return null;
        }
        if (!double.IsFinite(diaMm)) return null;
        var dia = rows.Where(r => r.DiaMm != null).OrderBy(r => r.DiaMm).ToList();
        if (dia.Count == 0)
        {
            var flat = rows.FirstOrDefault(r => r.DiaMm == null);
            return flat != null ? Q(W(flat), "표", flat) : Curve();
        }
        var hit = dia.FirstOrDefault(r => Math.Abs(r.DiaMm!.Value - diaMm) <= 0.5);
        if (hit != null) return Q(W(hit), "표", hit);
        if (diaMm > dia[0].DiaMm && diaMm < dia[^1].DiaMm)
        {
            int k = dia.FindIndex(r => r.DiaMm > diaMm);
            var lo = dia[k - 1]; var hi = dia[k];
            double t = (diaMm - lo.DiaMm!.Value) / (hi.DiaMm!.Value - lo.DiaMm.Value);
            return Q(W(lo) + (W(hi) - W(lo)) * t, "보간", lo, hi);
        }
        var end = diaMm < dia[0].DiaMm ? dia[0] : dia[^1];
        if (Curve() is PriceQuote curve) return curve;
        notes.Add($"표 밖 — 끝 값(D{end.DiaMm!.Value.ToString("0.#", Inv)})");
        return Q(W(end), "끝 값", end);
    }

    private string ResolveAt(string? at, List<string> notes)
    {
        if (at == null) return LatestIndexYm();
        if (at.Trim().Length == 0) return "";
        string ym = NormYm(at);
        if (ym.Length == 0) notes.Add($"보정 연월을 못 읽음(«{at}») — 시점 보정 안 함");
        return ym;
    }

    /// <summary>줄 하나의 시점 보정(원 값) — ok = 거짓이면 보정하라고 했는데 못 함(기준연월 없음 · 지수를 끝내 못 찾음) · stale = 성긴 지수 거리(달).</summary>
    private double Esc(double v, PriceRow r, string to, List<string> notes, out bool ok, out int stale)
    {
        ok = true; stale = 0;
        if (to.Length == 0) return v;
        string from = NormYm(r.YearMonth);
        if (from.Length == 0) { ok = false; notes.Add("기준연월 없음 — 시점 보정 못 함"); return v; }
        if (from == to) return v;
        var how = new List<string>();
        if (Escalate(1.0, from, to, out stale, IndexItem, how) is double k)
        {
            notes.AddRange(how);
            notes.Add($"지수 보정 {from} → {to} (×{k.ToString("0.###", Inv)})");
            return v * k;
        }
        ok = false;
        notes.Add($"지수 없음({from} 또는 {to} — 그 앞의 지수 줄도 없음) — 시점 보정 못 함");
        return v;
    }

    /// <summary>그 구분의 포장 이름(항목 «X/…»의 X, «공사계수» 빼고) — 표에 나온 차례.</summary>
    public List<string> Grounds(string kind = PipeKind) =>
        Rows.Where(r => Norm(r.Kind) == Norm(kind) && r.Item.Contains('/'))
            .Select(r => r.Item.Split('/')[0].Trim()).Where(g => g.Length > 0 && Norm(g) != Norm(WorkFactor))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>전기요금 계약종별 — «전기요금기본» · «전기요금량» 줄의 관종 칸(빈칸 빼고) · 표에 나온 차례.</summary>
    public List<string> Grades() =>
        Rows.Where(r => (Norm(r.Kind) == Norm(BasicKind) || Norm(r.Kind) == Norm(EnergyKind)) && r.Material.Trim().Length > 0)
            .Select(r => r.Material.Trim()).Distinct().ToList();

    // ── 전기요금표 ──────────────────────────────────────

    private static PowerSeason? SeasonName(string s) => s.Replace(" ", "").Replace("·", "") switch { "여름" => PowerSeason.Summer, "봄가을" => PowerSeason.SpringFall, "겨울" => PowerSeason.Winter, _ => null };
    private static LoadBand? BandName(string s) => s.Replace(" ", "") switch { "경부하" => LoadBand.Light, "중간부하" => LoadBand.Mid, "최대부하" => LoadBand.Peak, _ => null };

    /// <summary>
    /// 표의 전기요금 줄로 EnergyCost 의 요금표를 만든다.
    ///   · 계약종별(grade) — «전기요금기본» · «전기요금량» 줄의 관종 칸. null 이면 <see cref="DefaultGrade"/>, 그 종별이 없으면 첫 종별.
    ///     관종 칸이 빈 줄은 «공통»(그 종별 줄이 없는 항목에 씀).
    ///   · «전기요금기타»: 기후환경요금 · 연료비조정단가(원/kWh)는 모든 시간대 단가에 더하고, 부가가치세율 · 전력산업기반기금(%)은 전기요금계에 곱한다.
    ///     주말할인 줄은 셈하지 않는다(평일 요금으로 셈 — 알림).
    ///   · «시간대»: 한 계절에 줄이 하나라도 있으면 그 계절 24시를 그 줄들로만 새로 채운다(처음 값과 섞지 않음 · 빈 시는 중간부하 + 알림).
    ///     «계절/…» 달 줄도 같다(빈 달은 봄가을 + 알림). 줄이 없는 계절 · 달 나누기는 PowerTariff 의 처음 값.
    /// 쓴 줄은 요금표의 Sources 에 담는다(출처 · 기준연월 · 사용자 고침 여부).
    /// </summary>
    public PowerTariff ToTariff(string? grade = null, List<string>? warnings = null)
    {
        var t = new PowerTariff();
        var grades = Grades();
        string g = "";
        if (grades.Count > 0)
        {
            string? hit = grade == null ? null : grades.FirstOrDefault(x => Norm(x) == Norm(grade));
            if (hit != null) g = hit;
            else
            {
                g = grades.FirstOrDefault(x => Norm(x) == Norm(DefaultGrade)) ?? grades[0];
                if (grade != null && grade.Trim().Length > 0) warnings?.Add($"계약종별 «{grade}» 줄 없음 — «{g}»를 씀");
            }
        }
        else if (grade != null && grade.Trim().Length > 0) warnings?.Add($"계약종별 줄 없음 — «{grade}» 대신 관종 칸이 빈 줄을 씀");
        t.Grade = g;
        // 그 종별(또는 공통) 줄 — 같은 항목(시간대는 같은 항목 · 값)이면 종별 줄이 먼저
        List<PriceRow> Of(string kind) => Rows.Where(r => Norm(r.Kind) == Norm(kind) && (r.Material.Trim().Length == 0 || Norm(r.Material) == Norm(g)))
            .GroupBy(r => Norm(r.Item) + "|" + (Norm(kind) == Norm(BandKind) ? r.Value.ToString(Inv) : ""))
            .Select(gr => gr.FirstOrDefault(r => r.Material.Trim().Length > 0) ?? gr.First()).ToList();

        var basic = Of(BasicKind);
        if (basic.Count == 0) warnings?.Add("전기요금기본 줄 없음 — 기본요금 단가 0");
        else
        {
            var b0 = basic.FirstOrDefault(r => Norm(r.Item) == Norm("기본요금")) ?? basic[0];
            t.BasicWonPerKwMonth = b0.Value * WonPerUnit(b0.Unit); t.Sources.Add(b0);
            if (basic.Count > 1) warnings?.Add($"전기요금기본 줄이 {basic.Count}개 — «{b0.Item}» 줄을 씀");
        }
        var got = new bool[3, 3];
        int badName = 0;
        foreach (var r in Of(EnergyKind))
        {
            var p = r.Item.Split('/');
            if (p.Length != 2 || SeasonName(p[0]) is not PowerSeason s || BandName(p[1]) is not LoadBand b) { badName++; continue; }
            t.EnergyWonPerKwh[(int)s][(int)b] = r.Value * WonPerUnit(r.Unit); got[(int)s, (int)b] = true; t.Sources.Add(r);
        }
        var miss = new List<string>();
        foreach (PowerSeason s in Enum.GetValues<PowerSeason>())
            foreach (LoadBand b in Enum.GetValues<LoadBand>())
                if (!got[(int)s, (int)b]) miss.Add(SeasonText(s) + "/" + BandText(b));
        if (miss.Count > 0) warnings?.Add("전기요금량 없음: " + string.Join(", ", miss) + " — 단가 0");

        var etc = Of(EtcKind);
        bool weekend = false;
        int unknown = 0;
        foreach (var r in etc)
        {
            string it = r.Item.Replace(" ", "");
            if (it == "기후환경요금") t.ClimateWonPerKwh = r.Value;
            else if (it.StartsWith("연료비조정")) t.FuelAdjWonPerKwh = r.Value;
            else if (it.StartsWith("부가가치세") || it.StartsWith("부가세")) t.VatPct = r.Value;
            else if (it.StartsWith("전력산업기반기금")) t.FundPct = r.Value;
            else if (it.StartsWith("주말할인")) { weekend = true; continue; }
            else { unknown++; continue; }
            t.Sources.Add(r);
        }
        if (etc.Count == 0) warnings?.Add("전기요금기타 줄 없음 — 기후환경요금 · 연료비조정단가 · 부가가치세 · 전력산업기반기금 0");
        if (weekend) warnings?.Add("주말할인 줄이 있으나 셈하지 않음 — 모든 날을 평일 요금으로 셈");
        if (unknown > 0) warnings?.Add($"모르는 전기요금기타 항목 {unknown}개 — 뺌(기후환경요금 · 연료비조정단가 · 부가가치세율 · 전력산업기반기금 · 주말할인율)");

        var hourRows = new List<(PowerSeason S, int H, LoadBand B, PriceRow R)>();
        var monthRows = new List<(int M, PowerSeason S, PriceRow R)>();
        foreach (var r in Of(BandKind))
        {
            var p = r.Item.Split('/');
            int v = (int)Math.Round(r.Value);
            if (p.Length == 2 && p[0].Trim() == "계절" && SeasonName(p[1]) is PowerSeason ms && v >= 1 && v <= 12) { monthRows.Add((v, ms, r)); continue; }
            if (p.Length == 2 && SeasonName(p[0]) is PowerSeason s && BandName(p[1]) is LoadBand b && v >= 0 && v <= 23) { hourRows.Add((s, v, b, r)); continue; }
            badName++;
        }
        if (hourRows.Count == 0) warnings?.Add("시간대 줄 없음 — 시간대 나누기는 처음 값(사용자 확인 필요)");
        foreach (PowerSeason s in Enum.GetValues<PowerSeason>())
        {
            var mine = hourRows.Where(x => x.S == s).ToList();
            if (mine.Count == 0) { if (hourRows.Count > 0) warnings?.Add($"{SeasonText(s)} 시간대 줄 없음 — 그 계절은 처음 값(사용자 확인 필요)"); continue; }
            var arr = new LoadBand?[24];
            int clash = 0;
            foreach (var x in mine) { if (arr[x.H] is LoadBand o && o != x.B) clash++; arr[x.H] = x.B; t.Sources.Add(x.R); }
            int empty = arr.Count(v => v == null);
            t.HourBand[(int)s] = arr.Select(v => v ?? LoadBand.Mid).ToArray();
            if (empty > 0) warnings?.Add($"{SeasonText(s)} 시간대 줄이 {24 - empty}시만 — 나머지 {empty}시는 중간부하로 둠(처음 값과 섞지 않음)");
            if (clash > 0) warnings?.Add($"{SeasonText(s)} 같은 시각이 두 시간대에 든 줄 {clash}개 — 뒤의 줄을 씀");
        }
        if (monthRows.Count > 0)
        {
            var arr = new PowerSeason?[12];
            foreach (var x in monthRows) { arr[x.M - 1] = x.S; t.Sources.Add(x.R); }
            int empty = arr.Count(v => v == null);
            t.MonthSeason = arr.Select(v => v ?? PowerSeason.SpringFall).ToArray();
            if (empty > 0) warnings?.Add($"계절 줄이 {12 - empty}달만 — 나머지 {empty}달은 봄가을로 둠(처음 값과 섞지 않음)");
        }
        if (badName > 0) warnings?.Add($"이름을 못 읽은 전기요금 · 시간대 줄 {badName}개(항목은 «여름/경부하» · «계절/여름» 꼴, 시각 0~23 · 달 1~12) — 뺌");
        return t;
    }

    public static string SeasonText(PowerSeason s) => s switch { PowerSeason.Summer => "여름", PowerSeason.SpringFall => "봄가을", _ => "겨울" };
    public static string BandText(LoadBand b) => b switch { LoadBand.Light => "경부하", LoadBand.Mid => "중간부하", _ => "최대부하" };
}

/// <summary>경제성 매개변수 — 모두 바꿀 수 있다(계획 5절 «경제성»).</summary>
public sealed class EconParams
{
    /// <summary>할인율 — 처음 값 0.045(Dr.Pipe 손익분기분석의 처음 값, 쪽 115).</summary>
    public double DiscountRate { get; set; } = 0.045;
    /// <summary>분석 기간(년) — 처음 값 30.</summary>
    public int Years { get; set; } = 30;
    /// <summary>펌프 · 전기 설비 재투자 주기(년) — 처음 값 15. 분석 기간 안(끝 해 빼고)의 주기마다 설비비를 다시 쓴다. 0 이하 = 재투자 없음.</summary>
    public int ReinvestEveryYears { get; set; } = 15;
    /// <summary>
    /// 관(공사비) 내용연수(년) — 처음 값 30(처음 값 — 사용자 확인 필요). 분석 기간보다 길면 남은 햇수만큼의 정액 잔존가치를 분석 끝 해에 할인해 뺀다.
    /// </summary>
    public int PipeLifeYears { get; set; } = 30;
}

/// <summary>현재가치 셈 결과(원).</summary>
public sealed class EconResult
{
    public double DiscountRate { get; init; }
    public int Years { get; init; }
    public double Crf { get; init; }
    /// <summary>처음 투자(공사비 + 설비비) · 재투자의 현재가치 · 연비용의 현재가치 · 관 잔존가치의 현재가치(뺄 값) · 합(현재가치) · 연간균등비(= 현재가치 × CRF).</summary>
    public double CapitalWon { get; init; }
    public double ReinvestPvWon { get; init; }
    public double AnnualPvWon { get; init; }
    public double SalvagePvWon { get; init; }
    public double PresentValueWon => CapitalWon + ReinvestPvWon + AnnualPvWon - SalvagePvWon;
    public double AnnualEquivalentWon => PresentValueWon * Crf;
    /// <summary>재투자하는 해.</summary>
    public List<int> ReinvestYears { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>대안 하나 — 0.74 대안 비교 보고서의 입력.</summary>
public sealed class Alternative
{
    public string Name { get; set; } = "";
    /// <summary>공사비(원) — 관로 등(재투자 없음 · 잔존가치 셈 대상). null = 단가 없음(보고서에서 공사비 칸을 비움).</summary>
    public double? ConstructionWon { get; set; }
    /// <summary>펌프 · 전기 설비비(원) — 처음 투자에 들고, 재투자 주기마다 다시 쓴다.</summary>
    public double EquipmentWon { get; set; }
    /// <summary>연 동력비 · 연 유지비(원/년).</summary>
    public double AnnualPowerWon { get; set; }
    public double AnnualMaintenanceWon { get; set; }
    /// <summary>진단 기준(수압 · 유속 …)을 만족하는가.</summary>
    public bool MeetsCriteria { get; set; } = true;
}

/// <summary>대안 비교 표 한 줄 — 순위는 기준을 만족하고 공사비가 있는 대안 가운데 연간균등비가 작은 차례(1부터).</summary>
public sealed record AlternativeRow(string Name, double? ConstructionWon, double EquipmentWon, double AnnualPowerWon, double AnnualMaintenanceWon,
    double? PresentValueWon, double? AnnualEquivalentWon, bool MeetsCriteria, int? Rank, string Note);

public sealed class AlternativeTable
{
    public List<AlternativeRow> Rows { get; } = new();
    public double DiscountRate { get; init; }
    public int Years { get; init; }
    public double Crf { get; init; }
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// 공사비를 셀 관 — 관종 · 관경(mm) · 길이(m) · 포장(단가표 항목 «포장/…»의 앞 이름 — 빈 글이면 표의 첫 포장) · 공사(«신설» · «교체» · «갱생»).
/// </summary>
public sealed record CostPipe(string Id, string Material, double DiaMm, double LengthM, string Ground = "", string Work = "신설");

/// <summary>관 하나의 공사비 — 쓴 포장 · 공사 · 단가(원/m) · 금액(원). 단가가 없으면 둘 다 null.</summary>
public sealed record CostLine(string Id, string Material, double DiaMm, double LengthM, string Ground, string Work, double? UnitWonPerM, double? AmountWon, string Note, IReadOnlyList<PriceQuote> Quotes);

public sealed class CostResult
{
    public List<CostLine> Lines { get; } = new();
    /// <summary>단가가 있는 관의 금액 합(원) — 다 차지 않았을 수 있다(<see cref="CompleteTotalWon"/>).</summary>
    public double TotalWon => Lines.Sum(l => l.AmountWon ?? 0);
    /// <summary>단가 없는 관 수 · 그 길이(m). 0 이어야 공사비가 다 찬 것.</summary>
    public int Missing => Lines.Count(l => l.AmountWon == null);
    public double MissingLengthM => Lines.Where(l => l.AmountWon == null).Sum(l => l.LengthM);
    public bool Complete => Missing == 0 && Lines.Count > 0;
    /// <summary>시점 보정을 못 한 단가를 쓴 관 수(<see cref="PriceQuote.NotEscalated"/>) — 0 이어야 합이 «지금» 값.</summary>
    public int NotEscalated => Lines.Count(l => l.Quotes.Any(q => q.NotEscalated));
    /// <summary>모든 관의 단가가 있고 시점 보정도 다 됐을 때만 합(원) · 아니면 null(다 차지 않은 합 · 시점이 섞인 합을 공사비로 쓰지 않게).</summary>
    public double? CompleteTotalWon => Complete && NotEscalated == 0 ? TotalWon : null;
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// ★[계획_도킹칸_작도분석 3절 «대안 비교 보고서» · 5절 «경제성»] 경제성 순수 계산 — 0.74 보고서의 바탕(계산 함수와 형만).
///   · CRF = r(1+r)^N / ((1+r)^N − 1) · 현재가치 = 공사비 + 설비비 + Σ 재투자/(1+r)^t + Σ 연비용/(1+r)^t − 관 잔존가치/(1+r)^N ·
///     연간균등비 = 현재가치 × CRF (재투자 · 잔존가치가 없으면 = 공사비 × CRF + 연비용).
///   · 관 목록 + 단가표 → 공사비 · 가압장 공사비 · 대안 비교 표(순위).
/// </summary>
public static class Economics
{
    /// <summary>자본회수계수 CRF — r = 0 이면 1/N.</summary>
    public static double Crf(double r, int n)
    {
        if (n < 1) return 0;
        if (Math.Abs(r) < 1e-12) return 1.0 / n;
        double g = Math.Pow(1 + r, n);
        return r * g / (g - 1);
    }

    /// <summary>연금 현가 계수 Σ(t=1..N) 1/(1+r)^t = 1 / CRF.</summary>
    public static double PvFactor(double r, int n) => n < 1 ? 0 : 1 / Crf(r, n);

    /// <summary>
    /// 현재가치 · 연간균등비 — 공사비(관 · 잔존가치 셈 대상) · 설비비(재투자) · 연비용(동력비 + 유지비, 원/년).
    /// 관 잔존가치 = 공사비 × (내용연수 − 분석 기간) ÷ 내용연수(정액) — 내용연수가 분석 기간보다 길 때만, 분석 끝 해에 할인해 뺀다.
    /// </summary>
    public static EconResult Evaluate(double constructionWon, double equipmentWon, double annualWon, EconParams? p = null)
    {
        p ??= new EconParams();
        var warn = new List<string>();
        double Fin(double v, string what) { if (double.IsFinite(v)) return v; warn.Add($"{what}이(가) 숫자가 아님({v}) — 0 으로"); return 0; }
        constructionWon = Fin(constructionWon, "공사비"); equipmentWon = Fin(equipmentWon, "설비비"); annualWon = Fin(annualWon, "연비용");
        double r = p.DiscountRate;
        int n = p.Years;
        if (!double.IsFinite(r) || r <= -1) { warn.Add($"할인율이 잘못됨({r}) — 처음 값 0.045 로"); r = 0.045; }
        if (n < 1) { warn.Add($"분석 기간이 1년 미만({n}) — 1년으로"); n = 1; }
        if (constructionWon < 0 || equipmentWon < 0 || annualWon < 0) warn.Add("음수 비용이 있음 — 그대로 셈(입력 확인)");
        var years = new List<int>();
        double re = 0;
        if (p.ReinvestEveryYears > 0 && equipmentWon != 0)
            for (int t = p.ReinvestEveryYears; t < n; t += p.ReinvestEveryYears) { years.Add(t); re += equipmentWon / Math.Pow(1 + r, t); }
        double salvage = 0;
        if (p.PipeLifeYears > n && constructionWon > 0) salvage = constructionWon * (p.PipeLifeYears - n) / p.PipeLifeYears / Math.Pow(1 + r, n);
        else if (p.PipeLifeYears > 0 && p.PipeLifeYears < n) warn.Add($"관 내용연수({p.PipeLifeYears}년)가 분석 기간({n}년)보다 짧음 — 관 재투자는 셈 안 함");
        var res = new EconResult
        {
            DiscountRate = r, Years = n, Crf = Crf(r, n),
            CapitalWon = constructionWon + equipmentWon, ReinvestPvWon = re, AnnualPvWon = annualWon * PvFactor(r, n), SalvagePvWon = salvage,
        };
        res.ReinvestYears.AddRange(years);
        res.Warnings.AddRange(warn);
        return res;
    }

    /// <summary>
    /// 관 목록 + 단가표 → 공사비. 관마다 단가(원/m, 단가표 구분 kind · 관종 · 관경 · 포장)를 이 차례로 찾는다:
    ///   1) «포장/직접비» + «포장/간접비»(withIndirect — 간접비 줄이 없으면 «포장/간접비율»(%)로 직접비 × (1 + 비율))
    ///   2) 아니면 «포장/개략공사비» 하나(총공사비)  3) 둘 다 없으면 «단가 없음»(금액 null).
    /// 공사가 «교체» · «갱생»이면 «공사계수/교체» · «공사계수/갱생» 줄의 값을 곱한다(줄이 없으면 1 + 알림).
    /// 값은 원 단위(<see cref="PriceQuote.Won"/>) · 시점 보정은 atYearMonth(null = 표의 가장 늦은 지수 달). 보간 · 끝 값 · 2차식 · 지수 보정은 Note 에 남긴다.
    /// </summary>
    public static CostResult PipeCost(IEnumerable<CostPipe> pipes, PriceTable table, bool withIndirect = true, string? atYearMonth = null, string kind = PriceTable.PipeKind)
    {
        var res = new CostResult();
        string first = table.Grounds(kind).FirstOrDefault() ?? "";
        int noFactor = 0, badLen = 0;
        foreach (var p in pipes ?? Enumerable.Empty<CostPipe>())
        {
            string g = p.Ground.Trim().Length > 0 ? p.Ground.Trim() : first;
            string work = p.Work.Trim().Length > 0 ? p.Work.Trim() : "신설";
            var qs = new List<PriceQuote>();
            var notes = new List<string>();
            double len = p.LengthM;
            if (!double.IsFinite(len)) { badLen++; notes.Add($"길이가 숫자가 아님({len}) — 0 으로"); len = 0; }
            PriceQuote? Q(string item, string? at = null) => g.Length > 0 && double.IsFinite(p.DiaMm) ? table.Quote(kind, p.Material, item, p.DiaMm, at ?? atYearMonth) : null;
            void Use(PriceQuote q, string item)
            {
                qs.Add(q);
                if (q.How != "표") notes.Add($"{item} {q.How}");
                if (q.Note.Length > 0) notes.Add(q.Note);
            }
            double? unit = null;
            var missing = new List<string>();
            var dq = Q(g + "/직접비");
            if (dq == null) missing.Add(g + "/직접비");
            else if (!withIndirect) { unit = dq.Won; Use(dq, g + "/직접비"); }
            else if (Q(g + "/간접비") is PriceQuote iq) { unit = dq.Won + iq.Won; Use(dq, g + "/직접비"); Use(iq, g + "/간접비"); }
            else if (Q(g + "/간접비율", "") is PriceQuote rq) { unit = dq.Won * (1 + rq.Value / 100); Use(dq, g + "/직접비"); Use(rq, g + "/간접비율"); notes.Add($"간접비율 {rq.Value:0.##}%"); }
            else missing.Add(g + "/간접비");
            if (unit == null)
            {
                if (Q(g + "/개략공사비") is PriceQuote aq) { unit = aq.Won; Use(aq, g + "/개략공사비"); notes.Add("개략공사비(총공사비)"); }
                else { missing.Add(g + "/개략공사비"); notes.Add(g.Length > 0 ? $"단가 없음({string.Join(" · ", missing)})" : "단가 없음(포장 이름 없음)"); }
            }
            if (unit != null && work != "신설")
            {
                if (table.Quote(kind, p.Material, PriceTable.WorkFactor + "/" + work, p.DiaMm, "") is PriceQuote fq) { unit *= fq.Value; qs.Add(fq); notes.Add($"공사계수 {work} ×{fq.Value:0.###}"); }
                else { noFactor++; notes.Add($"공사계수/{work} 줄 없음 — 1 로"); }
            }
            if (!(len > 0)) notes.Add("길이 0");
            res.Lines.Add(new CostLine(p.Id, p.Material, p.DiaMm, len, g, work, unit, unit * Math.Max(0, len), string.Join(" · ", notes.Distinct()), qs));
        }
        if (res.Lines.Count == 0) res.Warnings.Add("관 없음 — 공사비 0");
        if (res.Missing > 0) res.Warnings.Add($"단가 없는 관 {res.Missing}개({res.MissingLengthM:N0} m) — 공사비 칸을 비움(단가표를 채울 것)");
        if (noFactor > 0) res.Warnings.Add($"공사계수 줄이 없는 관 {noFactor}개 — 계수 1 로 셈");
        if (badLen > 0) res.Warnings.Add($"길이가 숫자가 아닌 관 {badLen}개 — 길이 0 으로");
        if (res.NotEscalated > 0) res.Warnings.Add($"시점 보정 못 한 관 {res.NotEscalated}개 — 그 관은 기준연월 값 그대로(지수 줄 · 보정 연월 · 기준연월 확인) · 합계(CompleteTotalWon)를 비움");
        int sparse = res.Lines.Count(l => l.Quotes.Any(q => q.SparseIndexMonths > 0));
        if (sparse > 0)
            res.Warnings.Add($"지수 표가 성김({res.Lines.SelectMany(l => l.Quotes).Max(q => q.SparseIndexMonths)}달 떨어진 값) — 관 {sparse}개는 앞의 지수 줄 값으로 시점 보정함(지수 줄을 채울 것)");
        int interp = res.Lines.Count(l => l.Quotes.Any(q => q.Interpolated));
        if (interp > 0) res.Warnings.Add($"관경 보간한 관 {interp}개");
        return res;
    }

    /// <summary>
    /// 가압장 공사비(원/개소) — 단가표 «가압장/가압펌프실»(관종 빈칸 · 관경mm = 주관 관경)을 주관 관경으로 찾는다.
    /// 표 안은 직선 보간(편람 규칙) · 표 밖은 끝 값 + «표 밖» 알림(2차식은 안 씀). 원 단위 · 지수 보정(at = null → 표의 가장 늦은 지수 달). 줄이 없으면 null.
    /// </summary>
    public static PriceQuote? BoosterCost(double mainDiaMm, PriceTable t, string? at = null) =>
        t.Quote(PriceTable.BoosterKind, "", PriceTable.BoosterItem, mainDiaMm, at, useCurve: false);

    /// <summary>
    /// 대안 비교 표 — 대안마다 현재가치 · 연간균등비(공사비가 null 이면 둘 다 null) · 순위(기준 만족 · 공사비 있음 가운데 연간균등비 오름차순).
    /// 줄은 넣은 차례 그대로.
    /// </summary>
    public static AlternativeTable Compare(IEnumerable<Alternative> alts, EconParams? p = null)
    {
        p ??= new EconParams();
        var list = (alts ?? Enumerable.Empty<Alternative>()).ToList();
        var probe = Evaluate(0, 0, 0, p);
        var t = new AlternativeTable { DiscountRate = probe.DiscountRate, Years = probe.Years, Crf = probe.Crf };
        t.Warnings.AddRange(probe.Warnings);
        if (list.Count == 0) { t.Warnings.Add("대안 없음"); return t; }
        var eac = new double?[list.Count]; var pv = new double?[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (a.ConstructionWon is not double c) continue;
            var e = Evaluate(c, a.EquipmentWon, a.AnnualPowerWon + a.AnnualMaintenanceWon, p);
            pv[i] = e.PresentValueWon; eac[i] = e.AnnualEquivalentWon;
        }
        var order = Enumerable.Range(0, list.Count).Where(i => list[i].MeetsCriteria && eac[i] != null).OrderBy(i => eac[i]).ThenBy(i => i).ToList();
        var rank = new int?[list.Count];
        for (int k = 0; k < order.Count; k++) rank[order[k]] = k + 1;
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            string note = a.ConstructionWon == null ? "단가 없음 — 순위 밖" : !a.MeetsCriteria ? "기준 불만족 — 순위 밖" : "";
            t.Rows.Add(new AlternativeRow(a.Name, a.ConstructionWon, a.EquipmentWon, a.AnnualPowerWon, a.AnnualMaintenanceWon, pv[i], eac[i], a.MeetsCriteria, rank[i], note));
        }
        if (order.Count == 0) t.Warnings.Add("순위를 매길 대안 없음(기준 만족 · 공사비 있는 대안이 없음)");
        return t;
    }
}
