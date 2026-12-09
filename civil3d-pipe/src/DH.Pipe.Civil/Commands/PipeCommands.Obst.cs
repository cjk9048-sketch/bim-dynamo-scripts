using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 지장물
public sealed partial class PipeCommands
{
    /// <summary>
    /// 지하시설물 SHP(선) → 평면에 그 종류의 레이어로 그리고, 노선과 만나는 곳마다 지장물.
    /// 관경 · 깊이는 SHP 의 칸에서(창에서 고른 칸) — 값이 없는 줄은 창의 값. 좌표는 파일 값 그대로(도면과 같은 좌표계여야 한다).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEOBSTSHP", CommandFlags.Modal)]
    public void ObstaclesFromShp() => Run("지장물 SHP", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? path = Arg("path");
        if (path == null)
        {
            var r = doc.Editor.GetFileNameForOpen(new PromptOpenFileOptions("\n지하시설물 SHP 고르기") { Filter = "SHP (*.shp)|*.shp" });
            if (r.Status != PromptStatus.OK) return;
            path = r.StringResult;
        }
        if (!File.Exists(path)) throw new InvalidOperationException("SHP 파일 없음");
        var proto = AskObstacle(doc);
        if (proto == null) return;
        DH.Pipe.Core.Export.ShapeFile sf;
        try { sf = DH.Pipe.Core.Export.ShapeFile.Read(path); }
        catch (System.Exception ex) { throw new InvalidOperationException("SHP 못 읽음 — " + ex.Message); }
        if (!sf.IsLine) throw new InvalidOperationException("선 SHP 아님(점 · 기타) → 관로 선 SHP");
        string? fDia = Arg("fdia"), fDep = Arg("fdep");
        double diaUnit = Arg("diaunit") == "m" ? 1.0 : 0.001;          // 관경 칸의 단위(기본 mm)
        // 노선 둘레(테두리 + 200 m) 안의 선만 그린다 — 시 전체 SHP 를 통째로 도면에 넣지 않게
        double x0 = b.Ctx.Plan.Pts.Min(p => p.X) - 200, x1 = b.Ctx.Plan.Pts.Max(p => p.X) + 200;
        double y0 = b.Ctx.Plan.Pts.Min(p => p.Y) - 200, y1 = b.Ctx.Plan.Pts.Max(p => p.Y) + 200;
        int drawn = 0, added = 0, withZ = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var (layer, color) = ObstLayer(proto.Kind);
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, layer, color);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            foreach (var rec in sf.Records)
            {
                var one = new Obstacle { Kind = proto.Kind, Round = proto.Round, Width = proto.Width, Height = proto.Height, Depth = proto.Depth };
                if (sf.Number(rec, fDia) is double d && d > 0) { one.Round = true; one.Width = one.Height = d * diaUnit; }
                if (sf.Number(rec, fDep) is double dep && dep > 0) one.Depth = dep;
                foreach (var part in rec.Parts)
                {
                    if (part.Count < 2 || !part.Any(p => p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1)) continue;
                    var pl = new Polyline { LayerId = lay };
                    for (int i = 0; i < part.Count; i++) pl.AddVertexAt(i, new Point2d(part[i].X, part[i].Y), 0, 0, 0);
                    // 높이(Z)가 든 SHP 면 그 높이를 윗면 표고로(0 은 «없음»으로 본다)
                    double zAvg = rec.HasZ ? part.Average(p => p.Z) : 0;
                    double? z = Math.Abs(zAvg) > 1e-6 ? zAvg : null;
                    if (z.HasValue) pl.Elevation = z.Value;
                    ms.AppendEntity(pl);
                    tr.AddNewlyCreatedDBObject(pl, true);
                    drawn++;
                    int k = AddCrossings(route, b, part.Select(p => new P2(p.X, p.Y)).ToList(), one, z);
                    added += k;
                    if (z.HasValue) withZ += k;
                }
            }
            tr.Commit();
        }
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line($"[지장물 SHP] {path} · 줄 {sf.Records.Count} · 그린 선 {drawn} · 지장물 {added} · 범위 {sf.MinX:0},{sf.MinY:0} ~ {sf.MaxX:0},{sf.MaxY:0}");
        Say(drawn == 0
            ? $"노선 둘레에 선 없음(SHP {sf.Records.Count}줄 · 범위 X {sf.MinX:0} ~ {sf.MaxX:0}) → 좌표계 확인"
            : $"{proto.Kind} 선 {drawn}개 그림 · 지장물 {added}개 더함" + (withZ > 0 ? $"(높이를 윗면 표고로 {withZ})" : "") + $" · 모두 {route.Obstacles.Count}개");
    });

    /// <summary>지장물 선을 평면에 직접 그린다(점 찍기 · Enter 로 끝) — 그 종류의 레이어에 남고 노선과 만나는 곳마다 지장물.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEOBSTDRAW", CommandFlags.Modal)]
    public void DrawObstacle() => Run("지장물 그리기", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var proto = AskObstacle(doc);
        if (proto == null) return;
        var ucs = ed.CurrentUserCoordinateSystem;
        var pts = new List<Point3d>();
        ObjectId plId = ObjectId.Null;
        while (true)
        {
            var ppo = new PromptPointOptions(pts.Count == 0 ? $"\n{proto.Kind} 선 시작점: " : "\n다음 점 <끝>: ") { AllowNone = true };
            if (pts.Count > 0) { ppo.UseBasePoint = true; ppo.BasePoint = pts[^1].TransformBy(ucs.Inverse()); }
            var ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) break;
            var w = ppr.Value.TransformBy(ucs);
            pts.Add(new Point3d(w.X, w.Y, 0));
            if (pts.Count < 2) continue;
            // 찍는 대로 선이 자란다
            using var tr = db.TransactionManager.StartTransaction();
            var (layer, color) = ObstLayer(proto.Kind);
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, layer, color);
            if (plId.IsNull)
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Polyline { LayerId = lay };
                pl.AddVertexAt(0, new Point2d(pts[0].X, pts[0].Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(pts[1].X, pts[1].Y), 0, 0, 0);
                plId = ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
            }
            else
            {
                var pl = (Polyline)tr.GetObject(plId, OpenMode.ForWrite);
                pl.AddVertexAt(pl.NumberOfVertices, new Point2d(pts[^1].X, pts[^1].Y), 0, 0, 0);
            }
            tr.Commit();
        }
        if (pts.Count < 2) { Say("점 2개 이상 필요"); return; }
        int n = AddCrossings(route, b, pts.Select(p => new P2(p.X, p.Y)).ToList(), proto, null);
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say(n > 0 ? $"{proto.Kind} 선 그림 · 지장물 {n}개 더함 · 모두 {route.Obstacles.Count}개" : $"{proto.Kind} 선 그림 · 노선과 안 만남(지장물 0)");
    });

    [CommandMethod("DH_PIPE", "DHPIPEOBST", CommandFlags.Modal)]
    public void AddObstacle() => Run("지장물", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        double? s = PickStation(doc, b.Ctx.Plan, route, "지장물 자리(평면에서 찍기): ", b.S0, b.S1);
        if (s == null) return;
        var o = AskObstacle(doc);
        if (o == null) return;
        o.Sta = s.Value;
        route.Obstacles.Add(o);
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"{Sta(route, o.Sta)} {o.Kind} " + (o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.00}×{o.Height:0.00}") + $" · 윗면 깊이 {o.Depth:0.00} · 지장물 {route.Obstacles.Count}개");
    });

    [CommandMethod("DH_PIPE", "DHPIPEOBSTSEL", CommandFlags.Modal)]
    public void ObstaclesFromLines() => Run("지장물 선", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var pso = new PromptSelectionOptions { MessageForAdding = "\n지하시설물 선(노선과 만나는 폴리선 · 선) 선택: " };
        var psr = doc.Editor.GetSelection(pso, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE") }));
        if (psr.Status != PromptStatus.OK) return;
        var proto = AskObstacle(doc);
        if (proto == null) return;
        int n = 0, withZ = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in psr.Value.GetObjectIds())
            {
                if (id == b.AlignId) continue;
                var pts = CivilUtil.PolyPoints(tr, id, out bool closed);
                if (closed && pts.Count > 0) pts.Add(pts[0]);
                // 선에 높이(Z)가 있으면 그 높이를 윗면 표고로
                double? z = null;
                var ent = tr.GetObject(id, OpenMode.ForRead);
                if (ent is Polyline pl && Math.Abs(pl.Elevation) > 1e-6) z = pl.Elevation;
                else if (ent is Line ln && Math.Abs(ln.StartPoint.Z) > 1e-6) z = 0.5 * (ln.StartPoint.Z + ln.EndPoint.Z);
                foreach (double s in b.Ctx.Plan.Crossings(pts))
                {
                    if (s < b.S0 || s > b.S1) continue;
                    if (route.Obstacles.Any(o => Math.Abs(o.Sta - s) < 0.05 && o.Kind == proto.Kind)) continue;
                    route.Obstacles.Add(new Obstacle { Sta = s, Kind = proto.Kind, Width = proto.Width, Height = proto.Height, Round = proto.Round, Depth = proto.Depth, TopElev = z });
                    n++;
                    if (z.HasValue) withZ++;
                }
            }
            tr.Commit();
        }
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"지장물 {n}개 더함(선의 높이를 윗면 표고로 쓴 것 {withZ}) · 모두 {route.Obstacles.Count}개");
    });

    [CommandMethod("DH_PIPE", "DHPIPEOBSTDEL", CommandFlags.Modal)]
    public void DelObstacle() => Run("지장물 지우기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (route.Obstacles.Count == 0) throw new InvalidOperationException("지장물 없음");
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? k = Keyword(doc, "what", "지울 것", "P", ("P", "찍은곳"), ("A", "모두"));
        if (k == null) return;
        int before = route.Obstacles.Count;
        if (k == "A") route.Obstacles.Clear();
        else if (ArgNum("i") is double oi)
        {
            int ix = (int)oi;
            if (ix < 0 || ix >= route.Obstacles.Count) throw new InvalidOperationException("그 지장물 없음 → [새로 고침]");
            route.Obstacles.RemoveAt(ix);
        }
        else
        {
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 지장물 가까이 찍기: ", b.S0, b.S1);
            if (s == null) return;
            var near = route.Obstacles.OrderBy(o => Math.Abs(o.Sta - s.Value)).First();
            if (Math.Abs(near.Sta - s.Value) > 10) throw new InvalidOperationException("10 m 안에 지장물 없음");
            route.Obstacles.Remove(near);
        }
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"지장물 {before - route.Obstacles.Count}개 지움 · 남은 것 {route.Obstacles.Count}");
    });
}
