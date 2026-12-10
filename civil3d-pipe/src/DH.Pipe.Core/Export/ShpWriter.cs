using DH.Pipe.Core.Geom;

namespace DH.Pipe.Core.Export;

/// <summary>
/// ★[JACK 1210 «DBF 저장 자체를 없애고 SHP 파일 업데이트 하나로 — 사실상 SHP 저장»] 도형과 속성을 한 벌(.shp · .shx · .dbf · .cpg)로 쓴다.
/// DBF 는 줄의 차례가 곧 도형과의 짝이라, 속성만 따로 저장하면(정렬 · 보정으로 줄이 달라진 뒤) 원본 SHP 와 어긋난다 → 늘 같은 차례로 함께 쓴다.
/// 도형: 점(1) 또는 선(3 · 조각 하나). 좌표는 준 값 그대로(좌표계를 바꾸지 않는다 — .prj 는 부른 쪽이 원본 것을 복사).
/// </summary>
public static class ShpWriter
{
    /// <summary>
    /// shapes[i] = i 번째 도형의 점들(점 SHP 는 첫 점만 · 선 SHP 는 두 점 이상) · rows[i] = 그 도형의 속성. 둘의 개수는 같아야 한다.
    /// 반환 = 쓴 DBF 열 정의(이름이 잘렸는지 부른 쪽이 알 수 있게).
    /// </summary>
    public static List<DbfWriter.Field> Write(string shpPath, bool point, IReadOnlyList<IReadOnlyList<P2>> shapes, IReadOnlyList<string> heads, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        // [검토 1210 중간 2] 같은 폴더의 임시 이름으로 세 파일을 다 쓴 뒤 바꿔 끼운다 — 도중에 실패해도(.dbf 가 잠김 등) 있던 한 벌이 «새 도형 + 옛 속성»으로 어긋나지 않게
        string dir = Path.GetDirectoryName(Path.GetFullPath(shpPath)) ?? ".";
        string tmp = Path.Combine(dir, "~dhshp_" + Guid.NewGuid().ToString("N") + ".shp");
        string[] exts = { ".shp", ".shx", ".dbf", ".cpg" };
        try
        {
            var fields = WriteSet(tmp, point, shapes, heads, rows);
            // 바꿔 끼우기 전에 있던 파일을 쓸 수 있는지 먼저 본다(하나라도 잠겨 있으면 아무것도 안 바꿈)
            foreach (string e in exts)
            {
                string to = Path.ChangeExtension(shpPath, e);
                if (File.Exists(to)) using (File.Open(to, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            foreach (string e in exts)
            {
                string from = Path.ChangeExtension(tmp, e), to = Path.ChangeExtension(shpPath, e);
                if (File.Exists(from)) File.Move(from, to, true);
            }
            // [검토 1210 중간 3] 옛 공간 색인 · 속성 색인(ArcGIS · QGIS)은 줄이 바뀐 새 파일과 안 맞는다 → 지운다(프로그램이 다시 만든다)
            foreach (string e in new[] { ".sbn", ".sbx", ".qix", ".atx", ".ain", ".aih", ".fbn", ".fbx", ".ixs", ".mxs" })
                try { string f = Path.ChangeExtension(shpPath, e); if (File.Exists(f)) File.Delete(f); } catch { }
            return fields;
        }
        finally
        {
            foreach (string e in exts) try { string f = Path.ChangeExtension(tmp, e); if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    private static List<DbfWriter.Field> WriteSet(string shpPath, bool point, IReadOnlyList<IReadOnlyList<P2>> shapes, IReadOnlyList<string> heads, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (shapes.Count != rows.Count) throw new ArgumentException($"도형 {shapes.Count}개와 속성 {rows.Count}줄의 수가 다름");
        for (int i = 0; i < shapes.Count; i++)
            if (shapes[i].Count < (point ? 1 : 2)) throw new ArgumentException($"{i + 1}번째 도형의 점이 모자람");
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var s in shapes)
            foreach (var p in point ? s.Take(1) : s) { if (p.X < x0) x0 = p.X; if (p.X > x1) x1 = p.X; if (p.Y < y0) y0 = p.Y; if (p.Y > y1) y1 = p.Y; }
        if (shapes.Count == 0) x0 = y0 = x1 = y1 = 0;
        int type = point ? 1 : 3;
        // 줄마다의 내용 길이(바이트)
        var lens = new int[shapes.Count];
        for (int i = 0; i < shapes.Count; i++) lens[i] = point ? 20 : 48 + 16 * shapes[i].Count;
        long total = 100; foreach (int l in lens) total += 8 + l;

        using (var shp = new BinaryWriter(File.Create(shpPath)))
        using (var shx = new BinaryWriter(File.Create(Path.ChangeExtension(shpPath, ".shx"))))
        {
            Header(shp, (int)(total / 2), type, x0, y0, x1, y1);
            Header(shx, (100 + 8 * shapes.Count) / 2, type, x0, y0, x1, y1);
            long at = 100;
            for (int i = 0; i < shapes.Count; i++)
            {
                Be(shx, (int)(at / 2)); Be(shx, lens[i] / 2);
                Be(shp, i + 1); Be(shp, lens[i] / 2);
                shp.Write(type);
                if (point) { shp.Write(shapes[i][0].X); shp.Write(shapes[i][0].Y); }
                else
                {
                    var s = shapes[i];
                    shp.Write(s.Min(p => p.X)); shp.Write(s.Min(p => p.Y)); shp.Write(s.Max(p => p.X)); shp.Write(s.Max(p => p.Y));
                    shp.Write(1); shp.Write(s.Count); shp.Write(0);
                    foreach (var p in s) { shp.Write(p.X); shp.Write(p.Y); }
                }
                at += 8 + lens[i];
            }
        }
        return DbfWriter.Write(Path.ChangeExtension(shpPath, ".dbf"), heads, rows);
    }

    private static void Header(BinaryWriter w, int lengthWords, int type, double x0, double y0, double x1, double y1)
    {
        Be(w, 9994); for (int i = 0; i < 5; i++) Be(w, 0);
        Be(w, lengthWords);
        w.Write(1000); w.Write(type);
        w.Write(x0); w.Write(y0); w.Write(x1); w.Write(y1);
        for (int i = 0; i < 4; i++) w.Write(0.0);      // Z · M 범위(안 씀)
    }

    private static void Be(BinaryWriter w, int v) { w.Write((byte)(v >> 24)); w.Write((byte)(v >> 16)); w.Write((byte)(v >> 8)); w.Write((byte)v); }
}
