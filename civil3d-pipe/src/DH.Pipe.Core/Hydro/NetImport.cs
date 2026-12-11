using System.Globalization;
using System.Text;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Hydro;

/// <summary>사용량의 단위 — 표의 값을 L/s 로 바꾼다.</summary>
public enum UsageUnit
{
    /// <summary>㎥/월(한 달 30일로 본다).</summary>
    M3PerMonth,
    /// <summary>㎥/일.</summary>
    M3PerDay,
    /// <summary>L/s.</summary>
    Lps,
}

/// <summary>
/// ★[JACK 1202 «관은 고르거나 SHP 로 · 속성에 구경 · 수요량은 급수 계량기 SHP(점)의 수용가번호와 일치하는 xls 에서 찾아»]
/// SHP · 엑셀에서 관망 자료를 읽는다.
/// </summary>
public static class NetImport
{
    /// <summary>글에서 숫자만(«D150» · «150mm» · «150.0» → 150). 못 읽으면 0.</summary>
    public static double Number(string s)
    {
        // ★[중간 점검 1209] «12,345» 가 12 로, «-5» 가 5 로 읽혔다 — 숫자 사이 «,» 뒤에 숫자 3자리면 천 단위 쉼표로 건너뛰고, 글 맨 앞의 «-» 는 부호로 살린다(«D-100» 같은 이름 꼴의 «-» 는 부호 아님).
        string t = (s ?? "").Normalize(NormalizationForm.FormKC);      // 전각 숫자 · 기호 → 반각(«１５０» 이 0 이 되지 않게)
        var sb = new StringBuilder();
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (char.IsDigit(c) || (c == '.' && sb.Length > 0 && !sb.ToString().Contains('.'))) sb.Append(c);
            else if (c == '-' && sb.Length == 0 && t[..i].Trim().Length == 0 && i + 1 < t.Length && (char.IsDigit(t[i + 1]) || t[i + 1] == '.')) sb.Append(c);
            else if (c == ',' && sb.Length > 0 && !sb.ToString().Contains('.') && i + 3 < t.Length && char.IsDigit(t[i + 1]) && char.IsDigit(t[i + 2]) && char.IsDigit(t[i + 3]) && (i + 4 >= t.Length || !char.IsDigit(t[i + 4]))) continue;
            else if (sb.Length > 0) break;
        }
        return double.TryParse(sb.ToString().TrimEnd('.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
    }

    /// <summary>관경으로 받을 수 있는 가장 큰 값(mm) — 넘으면 «관경 미입력»(0)으로 본다.</summary>
    public const double MaxDiaMm = 4000;

    /// <summary>
    /// ★[중간 점검 1209 독립 검토 8 · 9] 관경 칸의 글 → 관경(mm). 0 이하(«-100») · <see cref="MaxDiaMm"/> 초과(«150,200» 이 천 단위 쉼표로 150200 이 됨 등)는 0
    /// = «관경 미입력»으로 검증 목록에 올라 사람이 본다(말없이 엉뚱한 관경으로 해석하지 않게).
    /// </summary>
    public static double DiaMm(string s)
    {
        double d = Number(s);
        return d > 0 && d <= MaxDiaMm && double.IsFinite(d) ? d : 0;
    }

    /// <summary>선 SHP → 관(조각마다 하나). diaField = 관경 칸 이름(없으면 관경 0).</summary>
    public static List<RawPipe> Pipes(ShapeFile shp, string diaField, string labelField = "", string layer = "")
    {
        int di = shp.Fields.IndexOf(diaField), li = shp.Fields.IndexOf(labelField);
        var res = new List<RawPipe>();
        for (int r = 0; r < shp.Records.Count; r++)
        {
            var rec = shp.Records[r];
            for (int k = 0; k < rec.Parts.Count; k++)
            {
                var pts = new List<P2>();
                foreach (var q in rec.Parts[k]) { var p = new P2(q.X, q.Y); if (pts.Count == 0 || RawPipe.Dist(pts[^1], p) > 1e-9) pts.Add(p); }
                if (pts.Count < 2) continue;
                res.Add(new RawPipe
                {
                    Pts = pts, DiaMm = di >= 0 && di < rec.Attr.Length ? DiaMm(rec.Attr[di]) : 0, Source = "SHP:" + (r + 1) + (rec.Parts.Count > 1 ? "." + (k + 1) : ""),
                    Label = li >= 0 && li < rec.Attr.Length ? rec.Attr[li].Trim() : "", FromMulti = rec.Parts.Count > 1, Layer = layer,
                });
            }
        }
        return res;
    }

    /// <summary>점 SHP → 계량기. keyField = 수용가번호 칸.</summary>
    public static List<RawMeter> Meters(ShapeFile shp, string keyField, string layer = "")
    {
        int ki = shp.Fields.IndexOf(keyField);
        var res = new List<RawMeter>();
        for (int r = 0; r < shp.Records.Count; r++)
        {
            var rec = shp.Records[r];
            if (rec.Parts.Count == 0 || rec.Parts[0].Count == 0) continue;
            var q = rec.Parts[0][0];
            res.Add(new RawMeter { At = new P2(q.X, q.Y), Key = ki >= 0 && ki < rec.Attr.Length ? rec.Attr[ki].Trim() : "", Layer = layer, Row = r + 1 });
        }
        return res;
    }

    /// <summary>번호 글을 견주기 좋게(앞뒤 빈칸 · 소수 «.0» · 앞의 0 은 그대로 둔다).</summary>
    public static string Key(string s)
    {
        s = (s ?? "").Trim();
        if (s.EndsWith(".0", StringComparison.Ordinal) && s[..^2].All(char.IsDigit)) s = s[..^2];
        return s;
    }

    /// <summary>
    /// 엑셀(.xls · .xlsx) 또는 CSV 를 표로 — 첫 시트 · 줄마다 칸 글. 머리 줄은 «keyHeader 가 든 첫 줄».
    /// </summary>
    public static List<string[]> ReadTable(string path)
    {
        var rows = new List<string[]>();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".csv" or ".txt")
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            byte[] raw = File.ReadAllBytes(path);
            bool utf8 = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            string text = utf8 ? Encoding.UTF8.GetString(raw, 3, raw.Length - 3) : LooksUtf8(raw) ? Encoding.UTF8.GetString(raw) : Encoding.GetEncoding(949).GetString(raw);
            // ★[중간 점검 1209] 따옴표를 무시하고 쉼표로 잘라 «"A-001","1,234"» 가 갈라졌다 — 따옴표를 아는 공용 파서(PriceTable.Records)로 읽는다.
            // ★[중간 점검 1209 독립 검토 7] 구분자는 머리 줄로 정한다(파일 어딘가의 칸 하나에 탭이 있다고 쉼표 CSV 전체를 탭으로 자르지 않게)
            string head = text.Split('\n', 2)[0];
            char sep = head.Count(ch => ch == '\t') > head.Count(ch => ch == ',') ? '\t' : ',';
            foreach (var rec in DH.Pipe.Core.Hydro.Analysis.PriceTable.Records(text, sep))
                if (!(rec.Count == 1 && rec[0].Length == 0)) rows.Add(rec.Select(c => c.Trim()).ToArray());
            return rows;
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var rd = ExcelDataReader.ExcelReaderFactory.CreateReader(fs);
        while (rd.Read())
        {
            var cells = new string[rd.FieldCount];
            for (int c = 0; c < rd.FieldCount; c++)
            {
                object? v = rd.GetValue(c);
                cells[c] = v switch { null => "", double d => d.ToString("R", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };
            }
            rows.Add(cells);
        }
        return rows;
    }

    /// <summary>★[JACK 1210 «아래 sheet 목록도 나오게»] 엑셀의 모든 시트(이름 · 줄) — CSV 는 파일 이름의 시트 하나.</summary>
    public static List<(string Name, List<string[]> Rows)> ReadSheets(string path)
    {
        var res = new List<(string Name, List<string[]> Rows)>();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".csv" or ".txt") { res.Add((Path.GetFileNameWithoutExtension(path), ReadTable(path))); return res; }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var rd = ExcelDataReader.ExcelReaderFactory.CreateReader(fs);
        do
        {
            var rows = new List<string[]>();
            while (rd.Read())
            {
                var cells = new string[rd.FieldCount];
                for (int c = 0; c < rd.FieldCount; c++)
                {
                    object? v = rd.GetValue(c);
                    cells[c] = v switch { null => "", double d => d.ToString("R", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };
                }
                rows.Add(cells);
            }
            res.Add((rd.Name ?? "", rows));
        } while (rd.NextResult());
        return res;
    }

    private static bool LooksUtf8(byte[] raw)
    {
        try { new UTF8Encoding(false, true).GetString(raw); return true; } catch (DecoderFallbackException) { return false; }
    }

    /// <summary>표의 머리 줄(칸 이름들) — 글이 든 칸이 둘 이상인 첫 줄.</summary>
    public static (int Row, string[] Names) Header(List<string[]> rows)
    {
        for (int i = 0; i < rows.Count; i++) if (rows[i].Count(c => c.Trim().Length > 0) >= 2) return (i, rows[i].Select(c => c.Trim()).ToArray());
        return (-1, Array.Empty<string>());
    }

    /// <summary>
    /// 계량기에 사용량을 넣는다(수용가번호로 찾기). 같은 번호가 표에 여러 줄이면 평균(여러 달 치). 돌려줌 = (찾은 수, 못 찾은 수).
    /// factor = 시간계수 등 곱할 값(계획시간최대 ÷ 평균).
    /// </summary>
    /// <param name="daysPerMonth">㎥/월일 때 그 달의 날 수(28 ~ 31) — ㎥/일 = ㎥/월 ÷ 날 수. 처음 값 30.</param>
    public static (int Found, int Missing) ApplyUsage(List<RawMeter> meters, List<string[]> rows, string keyHeader, string valueHeader, UsageUnit unit, double factor = 1, double daysPerMonth = 30)
    {
        var (hr, names) = Header(rows);
        int ki = Array.IndexOf(names, keyHeader), vi = Array.IndexOf(names, valueHeader);
        if (hr < 0 || ki < 0 || vi < 0) throw new InvalidOperationException($"표에 «{(ki < 0 ? keyHeader : valueHeader)}» 칸 없음");
        var sum = new Dictionary<string, (double S, int N)>();
        var blank = new HashSet<string>(); var notNum = new HashSet<string>();      // 번호는 있는데 사용량을 못 읽은 줄(빈칸 · 숫자 아님)
        for (int r = hr + 1; r < rows.Count; r++)
        {
            if (rows[r].Length <= ki) continue;
            string k = Key(rows[r][ki]);
            if (k.Length == 0) continue;
            string raw = rows[r].Length > vi ? rows[r][vi].Trim() : "";
            if (raw.Length == 0) { blank.Add(k); continue; }
            if (!double.TryParse(raw.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) { notNum.Add(k); continue; }
            sum[k] = sum.TryGetValue(k, out var q) ? (q.S + v, q.N + 1) : (v, 1);
        }
        if (!(daysPerMonth >= 1)) daysPerMonth = 30;
        double toLps = unit switch { UsageUnit.M3PerMonth => 1000.0 / (daysPerMonth * 86400), UsageUnit.M3PerDay => 1000.0 / 86400, _ => 1 };
        int found = 0, missing = 0;
        foreach (var m in meters)
        {
            string mk = Key(m.Key);
            if (sum.TryGetValue(mk, out var q)) { m.Demand = q.S / q.N * toLps * factor; m.NoUsage = false; m.UseFail = null; found++; }
            else
            {
                m.Demand = 0; m.NoUsage = true; missing++;
                m.UseFail = mk.Length == 0 ? "수용가번호 없음" : notNum.Contains(mk) ? "사용량이 숫자 아님" : blank.Contains(mk) ? "사용량 빈칸" : "부과량리스트에 자료 없음";
            }
        }
        return (found, missing);
    }

    /// <summary>★[JACK 1210 «불일치 뜨면 목록에서 자동으로 필터 걸려서 나오게»] 표의 줄 가운데 수용가번호가 어느 계량기와도 안 맞는 줄(rows 의 0 부터 센 번호). 번호가 빈 줄은 뺀다.</summary>
    public static List<int> UnmatchedRows(IEnumerable<RawMeter> meters, List<string[]> rows, string keyHeader)
    {
        var res = new List<int>();
        var (hr, names) = Header(rows);
        int ki = Array.IndexOf(names, keyHeader);
        if (hr < 0 || ki < 0) return res;
        var have = new HashSet<string>(meters.Select(m => Key(m.Key)).Where(k => k.Length > 0));
        for (int r = hr + 1; r < rows.Count; r++)
        {
            if (rows[r].Length <= ki) continue;
            string k = Key(rows[r][ki]);
            if (k.Length > 0 && !have.Contains(k)) res.Add(r);
        }
        return res;
    }
}
