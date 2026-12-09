using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «위성지도도 안 잘려» — 위성지도 켜기 = 원지반에서 불러온 경계대로] 위성지도(레이어 DH-배경지도의 그림)를 원지반의 테두리 모양대로 오려 낸다.
/// 그림 하나는 다각형 하나로만 오릴 수 있다 → 원지반이 여러 덩어리면 같은 그림을 덩어리 수만큼 겹쳐 놓고 하나씩 오린다(그림 파일은 하나 · 끄기는 레이어째 지우므로 함께 지워진다).
/// 다시 불러도 같은 결과(먼저 겹쳐 둔 것을 지우고 새로 오린다).
/// </summary>
internal static class BasemapClip
{
    internal const string Layer = "DH-배경지도";
    private const int MaxPieces = 200;

    /// <summary>오려 낸 덩어리 수(0 = 원지반 테두리를 못 읽었거나 그림이 없음 — 그림은 그대로).</summary>
    internal static int Apply(Database db)
    {
        var loops = new List<List<Point2d>>();
        using var tr = db.TransactionManager.StartTransaction();
        // ── 원지반의 테두리 고리(뽑아낸 임시 선은 바로 지운다)
        foreach (var (sid, _) in RouteBuilder.Surfaces(db))
        {
            try
            {
                var s = (CivilDb.TinSurface)tr.GetObject(sid, OpenMode.ForRead);
                foreach (ObjectId bid in s.ExtractBorder(Autodesk.Civil.SurfaceExtractionSettingsType.Model))
                {
                    var ent = tr.GetObject(bid, OpenMode.ForWrite);
                    var lp = new List<Point2d>();
                    if (ent is Polyline3d p3) { foreach (ObjectId v in p3) if (tr.GetObject(v, OpenMode.ForRead) is PolylineVertex3d pv) lp.Add(new Point2d(pv.Position.X, pv.Position.Y)); }
                    else if (ent is Polyline p2) for (int k = 0; k < p2.NumberOfVertices; k++) { var q = p2.GetPoint3dAt(k); lp.Add(new Point2d(q.X, q.Y)); }
                    try { ent.Erase(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (lp.Count >= 3 && Math.Abs(Area(lp)) >= 25) loops.Add(lp);
                }
            }
            catch (System.Exception ex) { PipeLog.Line("[위성지도 오리기] 테두리 — " + ex.Message); }
        }
        if (loops.Count == 0) { tr.Commit(); return 0; }
        loops = loops.OrderByDescending(l => Math.Abs(Area(l))).Take(MaxPieces).ToList();

        // ── 그림: 그림 파일(정의)마다 하나만 남기고 겹쳐 둔 것은 지운다
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var keep = new Dictionary<ObjectId, ObjectId>();
        var extra = new List<ObjectId>();
        foreach (ObjectId id in ms)
        {
            if (id.ObjectClass.DxfName != "IMAGE") continue;
            if (tr.GetObject(id, OpenMode.ForRead) is not RasterImage ri || !string.Equals(ri.Layer, Layer, StringComparison.OrdinalIgnoreCase)) continue;
            if (keep.ContainsKey(ri.ImageDefId)) extra.Add(id); else keep[ri.ImageDefId] = id;
        }
        foreach (ObjectId id in extra) { try { tr.GetObject(id, OpenMode.ForWrite).Erase(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        int made = 0;
        var bottom = new ObjectIdCollection();
        foreach (var (defId, firstId) in keep)
        {
            var first = (RasterImage)tr.GetObject(firstId, OpenMode.ForWrite);
            var def = (RasterImageDef)tr.GetObject(defId, OpenMode.ForRead);
            var toPixel = first.PixelToModelTransform.Inverse();
            // 그림의 네모(도면 좌표) — 이 그림과 안 겹치는 덩어리는 건너뛴다
            var o = first.Orientation;
            double ix0 = o.Origin.X, iy0 = o.Origin.Y, ix1 = ix0 + o.Xaxis.X, iy1 = iy0 + o.Yaxis.Y;
            bool used = false;
            foreach (var lp in loops)
            {
                if (lp.Max(p => p.X) < ix0 || lp.Min(p => p.X) > ix1 || lp.Max(p => p.Y) < iy0 || lp.Min(p => p.Y) > iy1) continue;
                var pc = new Point2dCollection();
                foreach (var p in lp)
                {
                    // 그림 밖으로 나간 꼭짓점은 그림의 네모 안으로 당긴다
                    var q = new Point3d(Math.Clamp(p.X, ix0, ix1), Math.Clamp(p.Y, iy0, iy1), 0).TransformBy(toPixel);
                    pc.Add(new Point2d(q.X, q.Y));
                }
                if (pc[0].GetDistanceTo(pc[pc.Count - 1]) > 1e-9) pc.Add(pc[0]);
                RasterImage ri;
                if (!used) { ri = first; used = true; }
                else
                {
                    ri = new RasterImage();
                    ri.SetDatabaseDefaults();
                    ri.ImageDefId = defId;
                    ri.Orientation = first.Orientation;
                    ri.ShowImage = true;
                    ri.LayerId = first.LayerId;
                    ms.AppendEntity(ri);
                    tr.AddNewlyCreatedDBObject(ri, true);
                    RasterImage.EnableReactors(true);
                    ri.AssociateRasterDef(def);
                    bottom.Add(ri.ObjectId);
                }
                try
                {
                    ri.SetClipBoundary(ClipBoundaryType.Poly, pc);
                    ri.DisplayOptions |= ImageDisplayOptions.Clip;
                    made++;
                }
                catch (System.Exception ex) { PipeLog.Line("[위성지도 오리기] 오리기 — " + ex.Message); }
            }
        }
        // 그림은 늘 맨 아래(선 · 글을 가리지 않게)
        if (bottom.Count > 0) try { ((DrawOrderTable)tr.GetObject(ms.DrawOrderTableId, OpenMode.ForWrite)).MoveToBottom(bottom); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        tr.Commit();
        PipeLog.Line($"[위성지도 오리기] 원지반 덩어리 {loops.Count} · 그림 {keep.Count} · 오린 것 {made}");
        return made;
    }

    private static double Area(List<Point2d> p)
    {
        double a = 0;
        for (int i = 0; i < p.Count; i++) { var q = p[(i + 1) % p.Count]; a += p[i].X * q.Y - q.X * p[i].Y; }
        return a / 2;
    }
}
