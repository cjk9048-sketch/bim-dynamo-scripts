using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «선형에 따라 원지반을 삭제시키는 기능 — 선형을 다중 선택하고 엔터 · 폭 입력하면 원지반이 그 폭만큼 남기고 삭제 ·
///   단순히 숨기기가 아니고 리소스 줄이기 위해 정말 삭제»] 원지반 수정 = 노선 띠만 남기고 진짜로 줄인다.
/// 부지정지의 «원지형 자르기»는 띠 밖을 가리는(숨김 경계) 방식이라 자료는 그대로 남는다. 여기서는
///   ① 옛 원지반의 삼각망 점 가운데 띠(선에서 폭의 절반 안) 안의 것만 모아
///   ② 그 점들로 지표면을 새로 짓고(가장자리의 긴 삼각형은 빼고)
///   ③ 새 면이 제대로 섰는지 본 뒤에 옛 면과 원본 등고선 · 표고점 객체를 지운다(지우기 전에 만들고, 확인한 뒤에 지운다).
/// 새 면은 옛 면의 이름 · 스타일 · 레이어를 물려받는다. 면 객체가 바뀌므로(핸들이 달라짐) 노선을 만들기 전 — 노선계획 단계 — 에만 한다.
/// </summary>
internal static class GroundTrim
{
    /// <summary>부지정지가 원지반을 지을 때 그려 넣는 원본 객체의 레이어(등고선 · 계곡선 · 표고점).</summary>
    private static readonly string[] SourceLayers = { "DH-등고선", "DH-등고선-계곡선", "DH-표고점" };

    internal sealed record Result(int Before, int Kept, int After, int TrisBefore, int TrisAfter, int Sources, string Name);

    /// <summary>선들(평면 꺾은선)에서 폭의 절반 안의 점만 남긴다. 실패하면 예외(옛 면은 그대로).</summary>
    internal static Result Run(Document doc, ObjectId surfaceId, IReadOnlyList<List<Point2d>> lines, double width)
    {
        var db = doc.Database;
        double half = width / 2;
        // ── 선분을 칸(반폭 크기)에 담아 «이 점이 띠 안인가»를 빨리 본다
        double cell = Math.Max(half, 1);
        var grid = new Dictionary<(long, long), List<(Point2d A, Point2d B)>>();
        foreach (var path in lines)
            for (int i = 0; i + 1 < path.Count; i++)
            {
                var a = path[i]; var b = path[i + 1];
                long x0 = (long)Math.Floor((Math.Min(a.X, b.X) - half) / cell), x1 = (long)Math.Floor((Math.Max(a.X, b.X) + half) / cell);
                long y0 = (long)Math.Floor((Math.Min(a.Y, b.Y) - half) / cell), y1 = (long)Math.Floor((Math.Max(a.Y, b.Y) + half) / cell);
                for (long cx = x0; cx <= x1; cx++) for (long cy = y0; cy <= y1; cy++)
                {
                    if (!grid.TryGetValue((cx, cy), out var l)) grid[(cx, cy)] = l = new();
                    l.Add((a, b));
                }
            }
        bool Inside(double x, double y)
        {
            if (!grid.TryGetValue(((long)Math.Floor(x / cell), (long)Math.Floor(y / cell)), out var segs)) return false;
            foreach (var (a, b) in segs)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / l2, 0, 1);
                double ex = x - a.X - t * dx, ey = y - a.Y - t * dy;
                if (ex * ex + ey * ey <= half * half) return true;
            }
            return false;
        }

        // ── ① 옛 면의 점 · 이름 · 꾸밈
        var keep = new List<Point3d>();
        string name; ObjectId styleId, layerId; int before = 0, trisBefore = 0, kept = 0, sampled = 0;
        // 더하는 점의 간격: 폭의 1/5(5 ~ 25 m)
        double step = Math.Clamp(width / 5, 5, 25);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var old = (CivilDb.TinSurface)tr.GetObject(surfaceId, OpenMode.ForRead);
            name = old.Name; styleId = old.StyleId; layerId = old.LayerId;
            try { trisBefore = (int)old.GetTinProperties().NumberOfTriangles; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            foreach (CivilDb.TinSurfaceVertex v in old.Vertices)
            {
                before++;
                var q = v.Location;
                if (Inside(q.X, q.Y)) keep.Add(q);
            }
            kept = keep.Count;
            // ★[JACK 1203 스샷 «이상하게 잘려» — 띠가 조각남] 등고선으로 지은 원지반은 평평한 곳에 점이 드물다 → 띠 안의 옛 점만으로는
            //   삼각형이 길어져 «긴 삼각형 빼기»에 걸려 구멍이 났다. 옛 면에서 높이를 읽은 점을 띠 안에 고르게(간격 step) + 띠의 가장자리를 따라 더한다
            //   → 옛 면이 있던 곳은 띠 전체가 남고, 가장자리가 띠 모양대로 매끈하다.
            double Z(double x, double y) { try { return old.FindElevationAtXY(x, y); } catch { return double.NaN; } }
            void Sample(double x, double y) { double z = Z(x, y); if (!double.IsNaN(z)) { keep.Add(new Point3d(x, y, z)); sampled++; } }
            foreach (var (cx, cy) in grid.Keys)
                for (double gx = Math.Ceiling(cx * cell / step) * step; gx < (cx + 1) * cell; gx += step)
                    for (double gy = Math.Ceiling(cy * cell / step) * step; gy < (cy + 1) * cell; gy += step)
                        if (Inside(gx, gy)) Sample(gx, gy);
            double edge = half * 0.999;
            foreach (var path in lines)
                for (int i = 0; i + 1 < path.Count; i++)
                {
                    var a = path[i]; var b = path[i + 1];
                    double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-6) continue;
                    double nx = -dy / len * edge, ny = dx / len * edge;
                    int n = Math.Max(1, (int)Math.Ceiling(len / step));
                    for (int k = 0; k <= n; k++)
                    {
                        double px = a.X + dx * k / n, py = a.Y + dy * k / n;
                        Sample(px, py); Sample(px + nx, py + ny); Sample(px - nx, py - ny);
                    }
                }
            tr.Commit();
        }
        if (keep.Count < 3) throw new InvalidOperationException($"띠 안에 원지반이 없음 → 폭을 넓히거나 선을 다시 고르기");
        if (kept >= before) throw new InvalidOperationException("띠가 원지반 전부를 덮음 — 줄일 것 없음");

        // ── ② 새 면(지우기 전에 만든다). TinSurface.Create 는 트랜잭션 밖에서 부른다(안에서 부르면 조용히 실패)
        string temp = name + "_줄임_" + DateTime.Now.ToString("HHmmss");
        ObjectId neo = CivilDb.TinSurface.Create(db, temp);
        int trisAfter = 0;
        try
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var s = (CivilDb.TinSurface)tr.GetObject(neo, OpenMode.ForWrite);
                try { s.StyleId = styleId; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { s.LayerId = layerId; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                // 가장자리에서 띠의 오목한 쪽을 가로지르는 긴 삼각형은 뺀다
                try { s.BuildOptions.UseMaximumTriangleLength = true; s.BuildOptions.MaximumTriangleLength = step * 3; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                const int chunk = 50000;
                for (int i = 0; i < keep.Count; i += chunk)
                    using (var pc = new Point3dCollection(keep.Skip(i).Take(chunk).ToArray())) s.AddVertices(pc);
                try { s.Rebuild(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { trisAfter = (int)s.GetTinProperties().NumberOfTriangles; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                tr.Commit();
            }
            if (trisAfter < 1) throw new InvalidOperationException("새 원지반에 삼각형이 안 생김");
        }
        catch
        {
            // 새 면이 제대로 안 섰으면 그것만 치우고 옛 면은 그대로 둔다
            try { using var trX = db.TransactionManager.StartTransaction(); trX.GetObject(neo, OpenMode.ForWrite).Erase(); trX.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            throw;
        }

        // ── ③ 확인한 뒤에 지운다: 옛 면 → 새 면에 옛 이름 → 원본 등고선 · 표고점 객체
        int sources = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            tr.GetObject(surfaceId, OpenMode.ForWrite).Erase();
            tr.Commit();
        }
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var s = (CivilDb.TinSurface)tr.GetObject(neo, OpenMode.ForWrite);
            try { s.Name = name; } catch (System.Exception ex) { PipeLog.Line("[노선으로 자르기] 이름 물려주기 — " + ex.Message); name = temp; }
            // 원본 객체는 모아 두고 나서 지운다(훑으면서 손대지 않는다)
            var want = new HashSet<string>(SourceLayers, StringComparer.OrdinalIgnoreCase);
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            var layerIds = new HashSet<ObjectId>();
            foreach (string ln in want) if (lt.Has(ln)) layerIds.Add(lt[ln]);
            var doomed = new List<ObjectId>();
            if (layerIds.Count > 0)
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    string dxf = id.ObjectClass.DxfName;
                    if (dxf is not ("LWPOLYLINE" or "POLYLINE" or "POINT" or "LINE")) continue;
                    if (tr.GetObject(id, OpenMode.ForRead) is Entity e && layerIds.Contains(e.LayerId)) doomed.Add(id);
                }
            }
            foreach (ObjectId id in doomed) { try { tr.GetObject(id, OpenMode.ForWrite).Erase(); sources++; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            tr.Commit();
        }
        // 관로가 «이 도면의 원지반»으로 적어 둔 것을 새 면으로
        try { PipeStore.SetText(db, "SURFACE", neo.Handle.ToString()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line($"[노선으로 자르기] «{name}» 점 {before:N0} → {keep.Count:N0}(옛 점 {kept:N0} + 높이 읽은 점 {sampled:N0} · 간격 {step:0.#} m) · 삼각형 {trisBefore:N0} → {trisAfter:N0} · 폭 {width:0.#} m · 선 {lines.Count} · 원본 객체 {sources:N0}개 지움");
        // 위성지도가 깔려 있으면 새 테두리대로 다시 오린다
        try { if (Commands.PipeCommands.HasBasemap(db)) BasemapClip.Apply(db); } catch (System.Exception ex) { PipeLog.Line("[노선으로 자르기] 위성지도 오리기 — " + ex.Message); }
        return new Result(before, kept, keep.Count, trisBefore, trisAfter, sources, name);
    }
}
