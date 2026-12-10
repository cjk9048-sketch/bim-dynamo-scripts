using System.Globalization;
using System.Text;

namespace DH.Pipe.Core.Export;

/// <summary>★[JACK 1207 «저장 버튼도 — 속성만 편집하고 저장할 수 있도록» → DBF 파일로 내보내기] 표(열 이름 + 글 줄)를 dBASE III(.dbf)로.
/// 글자표 = 한글 완성형(CP949 · 엑셀 · ArcGIS · QGIS 가 읽는 꼴) + 옆에 .cpg. 열 종류: 값이 모두 숫자면 숫자(N), 아니면 글(C).
/// 열 이름은 DBF 규칙대로 10바이트(한글 5자)까지 — 넘으면 자르고, 겹치면 뒤에 번호.</summary>
public static class DbfWriter
{
    public sealed record Field(string Name, char Type, int Width, int Decimals);

    /// <summary>파일로 쓴다. 반환 = 쓴 열 정의(이름이 잘렸는지 부른 쪽이 알 수 있게).</summary>
    public static List<Field> Write(string path, IReadOnlyList<string> heads, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var kr = Encoding.GetEncoding(949);
        var fields = Plan(heads, rows, kr);
        int recLen = 1 + fields.Sum(f => f.Width);
        int headLen = 32 + 32 * fields.Count + 1;
        using (var w = new BinaryWriter(File.Create(path)))
        {
            var now = DateTime.Now;
            w.Write((byte)0x03); w.Write((byte)(now.Year - 1900)); w.Write((byte)now.Month); w.Write((byte)now.Day);
            w.Write(rows.Count); w.Write((short)headLen); w.Write((short)recLen);
            w.Write(new byte[17]); w.Write((byte)0x79); w.Write(new byte[2]);      // 29번째 = 글자표 표시(0x79 = 한글 949)
            foreach (var f in fields)
            {
                var nb = new byte[11]; var src = kr.GetBytes(f.Name); Array.Copy(src, nb, Math.Min(src.Length, 10));
                w.Write(nb); w.Write((byte)f.Type); w.Write(new byte[4]); w.Write((byte)f.Width); w.Write((byte)f.Decimals); w.Write(new byte[14]);
            }
            w.Write((byte)0x0D);
            foreach (var r in rows)
            {
                w.Write((byte)0x20);
                for (int c = 0; c < fields.Count; c++)
                {
                    var f = fields[c];
                    string v = c < r.Count ? (r[c] ?? "").Trim() : "";
                    var cell = Enumerable.Repeat((byte)0x20, f.Width).ToArray();
                    if (f.Type == 'N')
                    {
                        if (v.Length > 0 && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        {
                            var b = Encoding.ASCII.GetBytes(d.ToString(f.Decimals > 0 ? "F" + f.Decimals : "F0", CultureInfo.InvariantCulture));
                            if (b.Length <= f.Width) Array.Copy(b, 0, cell, f.Width - b.Length, b.Length);      // 숫자는 오른쪽 맞춤
                        }
                    }
                    else
                    {
                        var b = Cut(kr, v, f.Width);
                        Array.Copy(b, cell, b.Length);
                    }
                    w.Write(cell);
                }
            }
            w.Write((byte)0x1A);
        }
        try { File.WriteAllText(Path.ChangeExtension(path, ".cpg"), "CP949", Encoding.ASCII); } catch { }
        return fields;
    }

    /// <summary>열마다 이름 · 종류 · 너비를 정한다.</summary>
    public static List<Field> Plan(IReadOnlyList<string> heads, IReadOnlyList<IReadOnlyList<string>> rows, Encoding kr)
    {
        var fields = new List<Field>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int c = 0; c < heads.Count; c++)
        {
            string baseName = Encoding.GetEncoding(kr.CodePage).GetString(Cut(kr, (heads[c] ?? "").Trim().Replace(' ', '_'), 10));
            if (baseName.Length == 0) baseName = "F" + (c + 1).ToString(CultureInfo.InvariantCulture);
            string name = baseName;
            for (int n = 2; !used.Add(name); n++)
            {
                string tail = n.ToString(CultureInfo.InvariantCulture);
                name = kr.GetString(Cut(kr, baseName, 10 - tail.Length)) + tail;
            }
            bool any = false, num = true; int width = 1, dec = 0, intLen = 1;
            foreach (var r in rows)
            {
                string v = c < r.Count ? (r[c] ?? "").Trim() : "";
                if (v.Length == 0) continue;
                any = true;
                width = Math.Max(width, kr.GetByteCount(v));
                // 숫자 = 보통 꼴(부호 · 숫자 · 소수점)만 — «0012» 같은 번호 글이나 지수 꼴은 글로 둔다(앞의 0 을 잃지 않게)
                if (num && !(IsPlainNumber(v))) num = false;
                if (num)
                {
                    int dot = v.IndexOf('.');
                    dec = Math.Max(dec, dot < 0 ? 0 : v.Length - dot - 1);
                    intLen = Math.Max(intLen, dot < 0 ? v.Length : dot);
                }
            }
            // [검토 1210 높음 3] 숫자 열은 double 을 거쳐 쓴다 → 유효 숫자 15자리를 넘는 값(필지고유번호 19자리 등)은 끝자리가 바뀐다 → 그런 열은 글로 둔다
            if (any && num && intLen + dec <= 15)
                fields.Add(new Field(name, 'N', intLen + (dec > 0 ? dec + 1 : 0), dec));
            else fields.Add(new Field(name, 'C', Math.Min(width, 254), 0));
        }
        return fields;
    }

    static bool IsPlainNumber(string v)
    {
        int i = 0, digits = 0, dots = 0;
        if (v[0] == '-' ) i = 1;
        int first = i;
        for (; i < v.Length; i++)
        {
            char ch = v[i];
            if (ch >= '0' && ch <= '9') digits++;
            else if (ch == '.') dots++;
            else return false;
        }
        if (digits == 0 || dots > 1) return false;
        // 앞의 0(«0012» · «007»)은 번호 글 — 다만 «0» · «0.5»는 숫자
        if (v.Length - first > 1 && v[first] == '0' && v[first + 1] != '.') return false;
        return true;
    }

    /// <summary>바이트 수에 맞춰 자른다 — 한글(2바이트)이 반으로 잘리지 않게.</summary>
    static byte[] Cut(Encoding kr, string s, int max)
    {
        if (max <= 0) return Array.Empty<byte>();
        var b = kr.GetBytes(s);
        if (b.Length <= max) return b;
        int len = s.Length;
        while (len > 0 && kr.GetByteCount(s.AsSpan(0, len)) > max) len--;
        return kr.GetBytes(s.Substring(0, len));
    }
}
