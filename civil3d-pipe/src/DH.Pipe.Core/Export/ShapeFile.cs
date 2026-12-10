using System.Text;

namespace DH.Pipe.Core.Export;

/// <summary>SHP 한 줄(도형 하나) — 선 · 면은 조각(Parts)마다 점 목록 · 점은 조각 하나에 점 하나. 속성은 DBF 의 같은 줄.</summary>
public sealed class ShapeRec
{
    public List<List<(double X, double Y, double Z)>> Parts { get; } = new();
    public string[] Attr { get; set; } = Array.Empty<string>();
    public bool HasZ { get; set; }
}

/// <summary>
/// SHP(+ DBF) 읽기 — 지하시설물도(상수 · 하수 · 가스 · 통신 · 전력 관로)를 지장물로 가져오려는 것(JACK 1130 «지장물은 shp으로 가져오기»).
/// 읽는 도형: 점(1 · 11 · 21) · 선(3 · 13 · 23) · 면(5 · 15 · 25). 좌표는 파일에 든 값 그대로다 — 도면과 같은 좌표계여야 한다(바꾸지 않는다).
/// DBF 글자는 .cpg 가 UTF-8 이면 UTF-8 · 아니면 한글 완성형(949).
/// </summary>
public sealed class ShapeFile
{
    public int ShapeType { get; private set; }
    public double MinX { get; private set; }
    public double MinY { get; private set; }
    public double MaxX { get; private set; }
    public double MaxY { get; private set; }
    public List<string> Fields { get; } = new();
    public List<ShapeRec> Records { get; } = new();
    /// <summary>못 읽은 줄 수(모르는 도형 · 깨진 줄).</summary>
    public int Skipped { get; private set; }

    public bool IsLine => ShapeType is 3 or 13 or 23 or 5 or 15 or 25;

    /// <summary>DBF 의 칸 이름만 읽는다(창에서 «관경 칸 · 깊이 칸»을 고르게).</summary>
    public static List<string> ReadFields(string shpPath)
    {
        string dbf = Path.ChangeExtension(shpPath, ".dbf");
        var names = new List<string>();
        if (!File.Exists(dbf)) return names;
        using var fs = new FileStream(dbf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var br = new BinaryReader(fs);
        ReadDbfHeader(br, Enc(shpPath), names, out _, out _, out _, out _);
        return names;
    }

    public static ShapeFile Read(string shpPath, int maxRecords = 200000)
    {
        var sf = new ShapeFile();
        using (var fs = new FileStream(shpPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var br = new BinaryReader(fs))
        {
            if (fs.Length < 100 || Be(br.ReadInt32()) != 9994) throw new InvalidDataException("SHP 파일 아님");
            fs.Position = 32;
            sf.ShapeType = br.ReadInt32();
            sf.MinX = br.ReadDouble(); sf.MinY = br.ReadDouble(); sf.MaxX = br.ReadDouble(); sf.MaxY = br.ReadDouble();
            fs.Position = 100;
            while (fs.Position + 8 <= fs.Length && sf.Records.Count < maxRecords)
            {
                br.ReadInt32();                                   // 줄 번호
                long len = (long)Be(br.ReadInt32()) * 2;          // 내용 길이(바이트)
                long next = fs.Position + len;
                if (len < 4 || next > fs.Length) break;
                var rec = new ShapeRec();
                try
                {
                    int t = br.ReadInt32();
                    if (t is 1 or 11 or 21)
                    {
                        double x = br.ReadDouble(), y = br.ReadDouble(), z = t == 11 && len >= 28 ? br.ReadDouble() : 0;
                        rec.HasZ = t == 11;
                        rec.Parts.Add(new List<(double, double, double)> { (x, y, z) });
                    }
                    else if (t is 3 or 13 or 23 or 5 or 15 or 25)
                    {
                        fs.Position += 32;                        // 테두리
                        int nParts = br.ReadInt32(), nPts = br.ReadInt32();
                        if (nParts < 0 || nPts < 0 || 44L + 4L * nParts + 16L * nPts > len) throw new InvalidDataException();
                        var starts = new int[nParts];
                        for (int i = 0; i < nParts; i++) starts[i] = br.ReadInt32();
                        var xy = new (double X, double Y)[nPts];
                        for (int i = 0; i < nPts; i++) xy[i] = (br.ReadDouble(), br.ReadDouble());
                        var zs = new double[nPts];
                        if (t is 13 or 15 && fs.Position + 16 + 8L * nPts <= next)
                        {
                            fs.Position += 16;
                            for (int i = 0; i < nPts; i++) zs[i] = br.ReadDouble();
                            rec.HasZ = true;
                        }
                        for (int p = 0; p < nParts; p++)
                        {
                            int a = starts[p], b = p + 1 < nParts ? starts[p + 1] : nPts;
                            if (a < 0 || b > nPts || b - a < 1) continue;
                            var part = new List<(double, double, double)>(b - a);
                            for (int i = a; i < b; i++) part.Add((xy[i].X, xy[i].Y, zs[i]));
                            rec.Parts.Add(part);
                        }
                    }
                    else if (t != 0) sf.Skipped++;
                }
                catch { sf.Skipped++; rec.Parts.Clear(); }
                sf.Records.Add(rec);                              // 빈 도형도 줄은 센다 — DBF 와 줄이 맞아야 한다
                fs.Position = next;
            }
        }
        string dbf = Path.ChangeExtension(shpPath, ".dbf");
        if (File.Exists(dbf))
        {
            using var fs = new FileStream(dbf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var br = new BinaryReader(fs);
            var enc = Enc(shpPath);
            var lens = ReadDbfHeader(br, enc, sf.Fields, out int n, out int headLen, out int recLen, out _);
            for (int r = 0; r < n && r < sf.Records.Count; r++)
            {
                fs.Position = headLen + (long)r * recLen;
                if (fs.Position + recLen > fs.Length) break;
                var buf = br.ReadBytes(recLen);
                var attr = new string[lens.Count];
                int off = 1;                                      // 맨 앞 1바이트 = 지움 표시
                for (int f = 0; f < lens.Count; f++)
                {
                    attr[f] = off + lens[f] <= buf.Length ? enc.GetString(buf, off, lens[f]).Trim().Trim('\0') : "";
                    off += lens[f];
                }
                sf.Records[r].Attr = attr;
            }
        }
        return sf;
    }

    /// <summary>그 줄의 그 칸 값을 숫자로(없거나 숫자가 아니면 null).</summary>
    public double? Number(ShapeRec rec, string? field)
    {
        if (string.IsNullOrEmpty(field)) return null;
        int i = Fields.IndexOf(field);
        if (i < 0 || i >= rec.Attr.Length) return null;
        return double.TryParse(rec.Attr[i].Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    private static int Be(int v) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v);

    private static Encoding Enc(string shpPath)
    {
        try
        {
            string cpg = Path.ChangeExtension(shpPath, ".cpg");
            if (File.Exists(cpg) && File.ReadAllText(cpg).Trim().Replace("-", "").Equals("UTF8", StringComparison.OrdinalIgnoreCase)) return Encoding.UTF8;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(949);
        }
        catch { return Encoding.UTF8; }
    }

    private static List<int> ReadDbfHeader(BinaryReader br, Encoding enc, List<string> names, out int n, out int headLen, out int recLen, out int nFields)
    {
        var lens = new List<int>();
        var fs = br.BaseStream;
        n = headLen = recLen = nFields = 0;
        if (fs.Length < 32) return lens;
        fs.Position = 4;
        n = br.ReadInt32();
        headLen = br.ReadUInt16();
        recLen = br.ReadUInt16();
        fs.Position = 32;
        while (fs.Position + 32 <= fs.Length && fs.Position + 32 <= headLen)
        {
            var d = br.ReadBytes(32);
            if (d[0] == 0x0D) break;
            int end = Array.IndexOf(d, (byte)0, 0, 11);
            names.Add(enc.GetString(d, 0, end < 0 ? 11 : end).Trim());
            lens.Add(d[16]);
        }
        nFields = lens.Count;
        return lens;
    }
}
