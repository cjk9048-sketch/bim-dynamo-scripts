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

// PipeCommands 의 한 부분: 노선 — 만들기 · 관 · 구간
public sealed partial class PipeCommands
{
    // ================================================================ ② 노선
    [CommandMethod("DH_PIPE", "DHPIPEROUTE", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void MakeRoute() => Run("노선", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var surfs = RouteBuilder.Surfaces(db);
        if (surfs.Count == 0) throw new InvalidOperationException("원지반(TIN 지표면) 없음 → 먼저 만들기");
        // ★[JACK 1202 «폴리선이 끊어져 있어도 연속적으로 선택할 수 있게 · 떨어져 있으면 각각 별도로 종단도가»]
        //   여러 개를 한 번에 고른다. 끝이 맞닿은 것(0.5 m 안)끼리는 이어 한 노선으로, 떨어진 것은 따로따로 노선으로 만든다.
        var pso0 = new PromptSelectionOptions { MessageForAdding = "\n노선으로 쓸 폴리선 · 선 고르기(여러 개 가능 — 맞닿은 것은 한 노선으로 이음): " };
        // 미리 골라 둔 것이 있으면 그것으로([노선 가져오기] 창의 «노선으로 만들기»)
        var psr0 = ed.SelectImplied();
        if (psr0.Status != PromptStatus.OK || psr0.Value == null || psr0.Value.Count == 0)
            psr0 = ed.GetSelection(pso0, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE,LINE") }));
        if (psr0.Status != PromptStatus.OK) return;
        try { ed.SetImpliedSelection(Array.Empty<ObjectId>()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!Ops.AnyPathable(db, psr0.Value.GetObjectIds())) throw new InvalidOperationException("폴리선 점 부족 — 고른 선에 점이 2개 이상인 것이 없음");      // ★[독립 검토 17] 세 번 묻고 나서 실패하지 않게
        var pso = new PromptStringOptions("\n노선 이름") { DefaultValue = "관로", UseDefaultValue = true, AllowSpaces = true };
        string name = "관로";
        if (FromPanel) name = Arg("name") ?? name;
        else
        {
            var psr = ed.GetString(pso);
            if (psr.Status != PromptStatus.OK && psr.Status != PromptStatus.None) return;
            if (psr.Status == PromptStatus.OK && !string.IsNullOrWhiteSpace(psr.StringResult)) name = psr.StringResult;
        }
        string? mat = Keyword(doc, "mat", "관종", "D", ("D", "주철관"), ("S", "강관"));
        if (mat == null) return;
        var dn = new PromptIntegerOptions("\n관경(mm)") { DefaultValue = 300, UseDefaultValue = true, LowerLimit = 50, UpperLimit = 3000, AllowNone = true };
        int dia = 300;
        if (FromPanel) dia = (int)Math.Clamp(ArgNum("dn") ?? 300, 50, 3000);
        else
        {
            var dr = ed.GetInteger(dn);
            if (dr.Status != PromptStatus.OK && dr.Status != PromptStatus.None) return;
            if (dr.Status == PromptStatus.OK) dia = dr.Value;
        }
        // ★[중간 점검 1209] 맞닿은 선을 잇는 임시 폴리선을 묻기(이름 · 관종 · 관경) 앞에 만들어, 묻는 중 ESC 면 원본 위에 겹친 채 남았다 → 묻기 뒤에 만든다
        var chains = Ops.ChainPolylines(db, psr0.Value.GetObjectIds(), 0.5);
        if (chains.Count == 0) throw new InvalidOperationException("폴리선 점 부족");
        // 원지반: 지금 노선이 쓰던 것 · 마지막에 고른 것 · 하나뿐이면 그것
        ObjectId surf = CivilUtil.FromHandle(db, PipeStore.GetText(db, "SURFACE"));
        if (surf.IsNull || surfs.All(s => s.Id != surf)) surf = surfs.Count == 1 ? surfs[0].Id : ObjectId.Null;
        var log = new StringBuilder();
        var made = new List<string>();
        string pipeName = "", snapAll = "";
        // ★[JACK 1203 스샷 «한 객체만 노선이 되어 다시 만들었더니 전체가 만들어졌는데 측점들이 이상해»] 같은 선 위에 노선이 두 번 생겨 측점 · 굽은 점 표식이 포개졌다
        //   → 새로 만들 선 위에 통째로 얹혀 있는 옛 노선은 먼저 지운다(종단을 이미 만든 노선은 설계가 들어 있으므로 남기고 알린다).
        List<Point2d> PathOf(ObjectId id)
        {
            var pts = new List<Point2d>();
            try
            {
                using var trP = db.TransactionManager.StartTransaction();
                switch (trP.GetObject(id, OpenMode.ForRead))
                {
                    case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint2dAt(i)); break;
                    case Line ln: pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); break;
                }
                trP.Commit();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return pts;
        }
        static double Off(Point2d q, List<Point2d> path)
        {
            double best = double.MaxValue;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                var a = path[i]; var b = path[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy) / l2, 0, 1);
                best = Math.Min(best, Math.Sqrt(Math.Pow(q.X - a.X - t * dx, 2) + Math.Pow(q.Y - a.Y - t * dy, 2)));
            }
            return best;
        }
        try
        {
        foreach (var chain in chains)
        {
            var path = PathOf(chain.Id);
            if (path.Count >= 2)
                foreach (var old in PipeStore.All(db))
                {
                    try
                    {
                        var ov = PlanOps.Vertices(db, old);
                        if (ov.Count < 2 || !ov.All(q => Off(new Point2d(q.X, q.Y), path) <= 0.5)) continue;
                        if (old.PipeProfileHandle.Length > 0) { log.AppendLine($"같은 선 위의 노선 «{old.Name}»(종단 있음)은 남김 → 필요 없으면 [이 노선 지우기]"); continue; }
                        // ★[중간 점검 1209] 종단이 없어도 관 구간 · 공법 · 지장물 · 부속 · 분기 · 측점을 넣은 노선이면 설계 자료가 통째로 사라진다 → 남기고 알린다
                        if (HasDesign(old))
                        { log.AppendLine($"같은 선 위의 노선 «{old.Name}»(설계 자료 있음)은 남김 → 필요 없으면 [이 노선 지우기]"); continue; }
                        PlanOps.DeleteRoute(doc, old);
                        log.AppendLine($"같은 선 위의 옛 노선 «{old.Name}» 지움");
                    }
                    catch (System.Exception ex) { PipeLog.Line("[노선] 겹친 옛 노선 확인 — " + ex.Message); }
                }
            var route = Ops.CreateRoute(doc, chain.Id, surf, name, log);
            try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }        // 측점 눈금 · 이름
            // 고른 선에 속성(구경 · 관재질)이 있으면 그 값으로 — 없으면 창 · 명령줄의 값
            var attr = PipeAttr.Read(db, chain.First);
            int diaC = attr != null && attr.Dn >= 50 ? (int)Math.Clamp(Math.Round(attr.Dn), 50, 3000) : dia;
            string matC = attr != null && attr.Mat.Length > 0 ? (attr.Mat.Contains("강", StringComparison.Ordinal) || attr.Mat.StartsWith("S", StringComparison.OrdinalIgnoreCase) ? "SP" : "DCIP") : mat == "S" ? "SP" : "DCIP";
            route.Runs[0].Pipe = PipeCatalog.Make(matC, diaC);
            route.Std.BendSnap = Arg("snap") == "Y";
            PipeStore.Save(db, route);
            string snapMsg = "";
            if (route.Std.BendSnap)
            {
                try
                {
                    var raw = PlanOps.Vertices(db, route);
                    if (ArgNum("snaptol") is double tol0) route.Std.SnapTol = Math.Clamp(tol0, 0, 1000);
                    var fixedPts = BendSnap.Snap(raw, route.Std.JointAdjustDeg, route.Std.SnapTol, out _);
                    if (BendSnap.MaxShift(raw, fixedPts) > 1e-4) { PlanOps.SetVertices(doc, route, fixedPts); snapMsg = $" · 규격 보정(굽은 점 최대 {BendSnap.MaxShift(raw, fixedPts):0.00} m 옮김)"; }
                }
                catch (InvalidOperationException ex) { snapMsg = " · 규격 보정 못 함(" + ex.Message + ")"; }
            }
            made.Add(route.Name);
            PipeAttr.Sync(db, route);
            pipeName = route.Runs[0].Pipe.Name;
            snapAll += snapMsg;
            // 이어 붙이려고 만든 임시 폴리선은 지운다(선형이 따로 생겼다)
            if (chain.Temp) try { using var trT = db.TransactionManager.StartTransaction(); if (!chain.Id.IsErased) trT.GetObject(chain.Id, OpenMode.ForWrite).Erase(); trT.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        }
        finally
        {
            // ★[중간 점검 1209] 반복 중간에 예외가 나도 남은 임시 폴리선을 지운다(전에는 원본 위에 겹친 채 남았다)
            foreach (var c in chains.Where(c => c.Temp))
                try { using var trT = db.TransactionManager.StartTransaction(); if (!c.Id.IsErased) trT.GetObject(c.Id, OpenMode.ForWrite).Erase(); trT.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        Say(log.ToString().TrimEnd() + $" · {pipeName}" + snapAll + (surf.IsNull ? " · 원지반 여럿 → [지표면 고르기]" : "")
            + (chains.Count > 1 ? $"\n떨어진 선 {chains.Count}묶음 → 노선 {made.Count}개(종단은 [종단 만들기]를 누르면 노선마다 따로)" : "")
            + (chains.Any(c => c.Parts > 1) ? $" · 맞닿은 선을 이음({string.Join(" · ", chains.Where(c => c.Parts > 1).Select(c => c.Parts + "개 → 하나"))})" : ""));
    });

    [CommandMethod("DH_PIPE", "DHPIPERUN", CommandFlags.Modal)]
    public void SetRun() => Run("관 구간", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        double len = b.Ctx.Plan.Length;
        bool whole = Arg("range") == "all";
        double? a = whole ? null : PickStation(doc, b.Ctx.Plan, route, "관을 바꿀 구간 시작점 <처음부터>: ", 0, len);
        double? e = a == null ? null : PickStation(doc, b.Ctx.Plan, route, "끝점 <끝까지>: ", 0, len);
        string? mat = Keyword(doc, "mat", "관종", "D", ("D", "주철관"), ("S", "강관"));
        if (mat == null) return;
        var dn = new PromptIntegerOptions("\n관경(mm)") { DefaultValue = 300, UseDefaultValue = true, LowerLimit = 50, UpperLimit = 3000, AllowNone = true };
        int dia = 300;
        if (FromPanel) dia = (int)Math.Clamp(ArgNum("dn") ?? 300, 50, 3000);
        else
        {
            var dr = doc.Editor.GetInteger(dn);
            if (dr.Status != PromptStatus.OK && dr.Status != PromptStatus.None) return;
            if (dr.Status == PromptStatus.OK) dia = dr.Value;
        }
        var pipe = PipeCatalog.Make(mat == "S" ? "SP" : "DCIP", dia);
        Ops.SetRun(route, a ?? 0, e ?? len, pipe, len);
        PipeStore.Save(db, route);
        PipeAttr.Sync(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"{Sta(route, a ?? 0)} ~ {Sta(route, e ?? len)} = {pipe.Name} (외경 {pipe.Od * 1000:0} mm)");
    });

    [CommandMethod("DH_PIPE", "DHPIPEZONE", CommandFlags.Modal)]
    public void TagZones() => Run("지표 구역", doc =>
    {
        var db = doc.Database;
        string? k = Keyword(doc, "kind", "지표 종류", "A", ("A", "아스콘"), ("C", "콘크리트"), ("B", "보도블록"), ("K", "연석선"));
        if (k == null) return;
        bool curb = k == "K";
        var pso = new PromptSelectionOptions { MessageForAdding = curb ? "\n연석 선(폴리선 · 선) 선택: " : "\n구역 테두리(닫힌 폴리선) 선택: " };
        var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, curb ? "LWPOLYLINE,LINE,POLYLINE" : "LWPOLYLINE,POLYLINE") });
        var psr = doc.Editor.GetSelection(pso, filter);
        if (psr.Status != PromptStatus.OK) return;
        var kind = k == "A" ? SurfaceKind.Asphalt : k == "C" ? SurfaceKind.Concrete : SurfaceKind.Block;
        int n = 0, open = 0, locked = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            ObjectId lay = curb ? CivilUtil.EnsureLayer(db, tr, PipeLayers.Curb, 3) : CivilUtil.EnsureLayer(db, tr, PipeLayers.ZoneLayer(kind), PipeLayers.ZoneColor(kind));
            foreach (ObjectId id in psr.Value.GetObjectIds())
            {
                try
                {
                    var ent = (Entity)tr.GetObject(id, OpenMode.ForRead);
                    if (!curb && ent is Polyline pl && !pl.Closed) { open++; continue; }
                    ent.UpgradeOpen();                  // 잠긴 레이어의 객체는 여기서 막힌다 → 그것만 건너뜀
                    ent.LayerId = lay;
                    n++;
                }
                catch { locked++; }
            }
            tr.Commit();
        }
        Say($"{(curb ? "연석 선" : "구역")} {n}개(레이어를 «{(curb ? PipeLayers.Curb : PipeLayers.ZoneLayer(kind))}» 로 옮김)"
            + (open > 0 ? $" · 안 닫힌 폴리선 {open}개 뺌 → 닫기" : "") + (locked > 0 ? $" · 잠긴 레이어 {locked}개 뺌" : ""));
    });

    /// <summary>
    /// 현황(기존 시설물) 넣기 — ★[JACK 1201 «현황을 그리는 툴»] 종류를 고르고 ① 평면에 점을 찍어 그리거나 ② 있는 선(측량도)을 골라 지정한다.
    /// 지정은 원본을 그대로 두고 사본을 우리 레이어에 만든다(측량도를 안 건드린다).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEFEAT", CommandFlags.Modal)]
    public void AddExisting() => Run("현황", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        string? k = Keyword(doc, "fkind", "현황 종류", "K", ("A", "아스콘"), ("C", "콘크리트"), ("B", "보도블록"), ("K", "연석"), ("L", "L형측구"), ("U", "U형측구"), ("S", "석축"), ("R", "옹벽"), ("F", "담장"));
        if (k == null) return;
        string? mode = Keyword(doc, "fmode", "넣는 방법", "D", ("D", "그리기"), ("P", "있는선지정"));
        if (mode == null) return;
        var (area, _, kname) = Ops.ExistKind(k);
        double h = ArgNum("fh") ?? 0, w = ArgNum("fw") ?? 0;
        int made = 0, skipped = 0;
        if (mode == "P")
        {
            var pso = new PromptSelectionOptions { MessageForAdding = area != null ? $"\n{kname} 테두리(닫힌 폴리선) 선택: " : $"\n{kname} 선(폴리선 · 선) 선택: " };
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, area != null ? "LWPOLYLINE,POLYLINE" : "LWPOLYLINE,LINE,POLYLINE") });
            var psr = ed.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK) return;
            var sets = new List<List<Point2d>>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    try
                    {
                        var pts = CivilUtil.PolyPoints(tr, id, out bool closed);
                        if (pts.Count < (area != null ? 3 : 2)) { skipped++; continue; }
                        var list = pts.Select(p => new Point2d(p.X, p.Y)).ToList();
                        if (area == null && closed) list.Add(list[0]);
                        sets.Add(list);
                    }
                    catch { skipped++; }
                }
                tr.Commit();
            }
            foreach (var list in sets) if (!Ops.AddExisting(db, k, list, h, w).IsNull) made++;
        }
        else
        {
            var ucs = ed.CurrentUserCoordinateSystem;
            while (true)
            {
                var pts = new List<Point3d>();
                var marks = new List<ObjectId>();
                bool cancel = false;
                try
                {
                    while (true)
                    {
                        var ppo = new PromptPointOptions(pts.Count == 0 ? $"\n{kname} 첫 점 <끝>: " : $"\n다음 점(지금 {pts.Count}점) <이 {kname} 끝>: ") { AllowNone = true };
                        if (pts.Count > 0) { ppo.UseBasePoint = true; ppo.BasePoint = pts[^1].TransformBy(ucs.Inverse()); }
                        var ppr = ed.GetPoint(ppo);
                        if (ppr.Status == PromptStatus.None) break;
                        if (ppr.Status != PromptStatus.OK) { cancel = true; break; }
                        var q = ppr.Value.TransformBy(ucs);
                        q = new Point3d(q.X, q.Y, 0);
                        if (pts.Count > 0 && q.DistanceTo(pts[^1]) < 1e-3) continue;
                        if (pts.Count > 0)
                        {
                            using var tr = db.TransactionManager.StartTransaction();
                            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                            var ln = new Line(pts[^1], q) { ColorIndex = 2 };
                            marks.Add(ms.AppendEntity(ln));
                            tr.AddNewlyCreatedDBObject(ln, true);
                            tr.Commit();
                        }
                        pts.Add(q);
                    }
                }
                finally
                {
                    try
                    {
                        using var tr = db.TransactionManager.StartTransaction();
                        foreach (var id in marks) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase();
                        tr.Commit();
                    }
                    catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                if (pts.Count >= (area != null ? 3 : 2) && !Ops.AddExisting(db, k, pts.Select(p => new Point2d(p.X, p.Y)).ToList(), h, w).IsNull)
                {
                    made++;
                    try { doc.TransactionManager.QueueForGraphicsFlush(); doc.TransactionManager.FlushGraphics(); ed.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                else if (pts.Count > 0) Say(area != null ? "점 3개 이상 필요" : "점 2개 이상 필요");
                if (cancel || pts.Count == 0) break;          // 첫 점에서 Enter = 끝 · 여러 개를 이어 그린다
            }
        }
        if (made > 0 && PipeStore.Current(db) is { } route) { try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        Say(made > 0 ? $"{kname} {made}개 넣음" + (skipped > 0 ? $" · 못 쓰는 선 {skipped}개 뺌" : "") : skipped > 0 ? $"못 쓰는 선 {skipped}개 — 닫힌 폴리선 · 점 수 확인" : "넣은 것 없음");
    });

    // ================================================================ 평면 단계(JACK 1130): 노선 그리기 · 굽은 점 · 분기
    /// <summary>평면에 점을 찍어 노선을 바로 그린다(Enter 로 끝 · 폴리선을 미리 안 그려도 된다).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEDRAW", CommandFlags.Modal)]
    public void DrawRoute() => Run("노선 그리기", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var surfs = RouteBuilder.Surfaces(db);
        if (surfs.Count == 0) throw new InvalidOperationException("원지반(TIN 지표면) 없음 → 먼저 만들기");
        var ucs = ed.CurrentUserCoordinateSystem;
        var pts = new List<Point3d>();
        var marks = new List<ObjectId>();          // 찍는 동안 보이는 임시 선
        try
        {
            while (true)
            {
                var ppo = new PromptPointOptions(pts.Count == 0 ? "\n노선 시작점: " : $"\n다음 점(지금 {pts.Count}점) <끝>: ") { AllowNone = true };
                if (pts.Count > 0) { ppo.UseBasePoint = true; ppo.BasePoint = pts[^1].TransformBy(ucs.Inverse()); }
                var ppr = ed.GetPoint(ppo);
                if (ppr.Status == PromptStatus.None) break;
                if (ppr.Status != PromptStatus.OK) return;
                var w = ppr.Value.TransformBy(ucs);
                w = new Point3d(w.X, w.Y, 0);
                if (pts.Count > 0 && w.DistanceTo(pts[^1]) < 1e-3) continue;
                if (pts.Count > 0)
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var ln = new Line(pts[^1], w) { ColorIndex = 2 };
                    marks.Add(ms.AppendEntity(ln));
                    tr.AddNewlyCreatedDBObject(ln, true);
                    tr.Commit();
                }
                pts.Add(w);
            }
        }
        finally
        {
            try
            {
                using var tr = db.TransactionManager.StartTransaction();
                foreach (var id in marks) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        if (pts.Count < 2) { Say("점 2개 이상 필요"); return; }
        string name = "관로"; string? mat = "D"; int dia = 300;
        if (FromPanel) { name = Arg("name") ?? name; mat = Arg("mat") == "S" ? "S" : "D"; dia = (int)Math.Clamp(ArgNum("dn") ?? 300, 50, 3000); }
        else
        {
            var psr = ed.GetString(new PromptStringOptions("\n노선 이름") { DefaultValue = "관로", UseDefaultValue = true, AllowSpaces = true });
            if (psr.Status == PromptStatus.OK && !string.IsNullOrWhiteSpace(psr.StringResult)) name = psr.StringResult;
            mat = Keyword(doc, "mat", "관종", "D", ("D", "주철관"), ("S", "강관"));
            if (mat == null) return;
            double? d = Number(doc, "dn", "관경(mm)", 300, false);
            if (d == null) return;
            dia = (int)Math.Clamp(d.Value, 50, 3000);
        }
        ObjectId surf = CivilUtil.FromHandle(db, PipeStore.GetText(db, "SURFACE"));
        if (surf.IsNull || surfs.All(s => s.Id != surf)) surf = surfs.Count == 1 ? surfs[0].Id : ObjectId.Null;
        var log = new StringBuilder();
        // ② 보정(창에서 고름): 노선을 만든 뒤 ⚠ 굽은 점만 허용폭 안에서 옮겨 맞춘다(시점 · 종점 고정 · 멀쩡한 점은 그대로)
        bool snap = Arg("snap") == "Y";
        string snapMsg = "";
        var route = PlanOps.DrawRoute(doc, pts, surf, name, log);
        route.Runs[0].Pipe = PipeCatalog.Make(mat == "S" ? "SP" : "DCIP", dia);
        route.Std.BendSnap = snap;
        if (ArgNum("snaptol") is double tolD) route.Std.SnapTol = Math.Clamp(tolD, 0, 1000);
        PipeStore.Save(db, route);
        if (snap)
        {
            var fx = DH.Pipe.Core.Fitting.BendFix.MoveAll(route, PlanOps.Vertices(db, route), route.Std.SnapTol);
            if (fx.Moved > 0) PlanOps.SetVertices(doc, route, fx.Pts);
            if (fx.Moved > 0 || fx.Left > 0)
                snapMsg = $" · 보정: ⚠ {fx.Moved}곳 옮겨 맞춤" + (fx.Moved > 0 ? $"(최대 {fx.MaxShift:0.00} m)" : "") + (fx.Left > 0 ? $" · {fx.Left}곳은 남음 → 목록에서 [나누기]" : "");
        }
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeAttr.Sync(db, route);          // 그린 노선에 구경 · 관재질 · 연장을 속성으로
        Say(log.ToString().TrimEnd() + $" · {route.Runs[0].Pipe.Name}" + snapMsg + (surf.IsNull ? " · 원지반 여럿 → 지표면 고르기" : ""));
    });

    /// <summary>
    /// 곡관 방식을 바꾼다 — 규격 보정(Y): 지금 노선의 굽은 점을 꺾인 각이 규격 각이 되게 고치고 앞으로도 그렇게 / 그린 그대로(N): 노선은 두고 가장 가까운 규격으로 수량만.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPESNAP", CommandFlags.Modal)]
    public void SnapBends() => Run("곡관 방식", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        string? k = Keyword(doc, "snap", "곡관", "Y", ("Y", "규격보정"), ("N", "그린그대로"));
        if (k == null) return;
        route.Std.BendSnap = k == "Y";
        PipeStore.Save(db, route);
        // ★[JACK 1130 인터뷰] 방식만 바꾼다 — 노선은 안 건드린다. ② 보정 = 그릴 때 ⚠ 굽은 점을 옮겨 맞춤 · 이미 그린 노선의 ⚠ 는 목록에서 점마다 [옮기기] · [나누기].
        Say(k == "Y" ? "곡관 = ② 보정 · ⚠ 굽은 점은 목록에서 [옮기기] · [나누기]" : "곡관 = ① 있는 그대로 · 안 맞는 곳은 ⚠");
    });

    /// <summary>
    /// 굽은 점의 곡관을 손으로 정한다(JACK 1130 «프로그램이 먼저 잡고 손으로 바꿀 수 있음») — 곡관 각(90 · 45 · 22.5 · 11.25 · 5.625) · 제작 곡관(F) · 자동(A).
    /// 창의 목록에서는 굽은 점 열쇠와 값을 넘긴다. 명령줄에서는 굽은 점 가까이 찍고 고른다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEBEND", CommandFlags.Modal)]
    public void ChooseBend() => Run("곡관 고르기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        string? key = Arg("key"), pick = Arg("pick");
        if (key == null)
        {
            var pts = PlanOps.Vertices(db, route);
            var ppr = doc.Editor.GetPoint(new PromptPointOptions("\n곡관을 정할 굽은 점 가까이 찍기: "));
            if (ppr.Status != PromptStatus.OK) return;
            var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            int i = PlanRemap.NearestVertex(pts, new P2(w.X, w.Y));
            if (i <= 0 || i >= pts.Count - 1) throw new InvalidOperationException("굽은 점 아님(시점 · 종점)");
            key = DH.Pipe.Core.Fitting.BendPlan.KeyOf(pts[i]);
            pick = Keyword(doc, "pick", "곡관", "A", ("A", "자동"), ("90", "90도"), ("45", "45도"), ("22.5", "22.5도"), ("11.25", "11.25도"), ("5.625", "5.625도"), ("F", "제작"));
            if (pick == null) return;
        }
        pick = (pick ?? "A").Trim();
        if (pick is "A" or "") route.BendChoices.Remove(key);
        else route.BendChoices[key] = pick == "F" ? "fab" : pick;
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var bp = DH.Pipe.Core.Fitting.BendPlan.Evaluate(route, b.Ctx.Plan).FirstOrDefault(x => x.Key == key);
        Say(bp == null ? "그 굽은 점 없음 → [새로 고침]" : $"IP.{bp.Ip} = {bp.Verdict.Text}");
    });

    /// <summary>지금 노선을 통째로 지운다(선형 · 평면 표시 · 노선 자료).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEROUTEDEL", CommandFlags.Modal)]
    public void DeleteRoute() => Run("노선 지우기", doc =>
    {
        var route = NeedRoute(doc);
        if (!FromPanel)
        {
            string? yn = Keyword(doc, "yes", $"노선 «{route.Name}» 을 지울까요(선형 · 종단 · 평면 표시)", "N", ("Y", "지움"), ("N", "그대로"));
            if (yn != "Y") return;
        }
        Say(PlanOps.DeleteRoute(doc, route));
    });

    /// <summary>선형이 지워진 노선의 남은 평면 표시를 지운다(창이 저절로 부른다).</summary>
    [CommandMethod("DH_PIPE", "DHPIPECLEAN", CommandFlags.Modal)]
    public void CleanOrphans() => Run("남은 표시 정리", doc =>
    {
        int n = PlanOps.CleanOrphanMarks(doc.Database);
        Say(n > 0 ? $"노선이 지워진 평면 표시 {n}묶음 지움" : "남은 평면 표시 없음");
    });

    /// <summary>굽은 점 고치기 — 옮기기(M) · 더하기(A) · 빼기(D). 선형은 그대로 두고 꼭짓점만 바꾼다.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEVTX", CommandFlags.Modal)]
    public void EditVertex() => Run("굽은 점", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var route = NeedRoute(doc);
        string? op = Keyword(doc, "op", "굽은 점", "M", ("M", "옮기기"), ("A", "더하기"), ("D", "빼기"), ("S", "나누기"), ("X", "안맞는곳모두나누기"), ("F", "옮겨맞추기"), ("Y", "안맞는곳모두옮겨맞추기"));
        if (op == null) return;
        var pts = PlanOps.Vertices(db, route);
        if (op == "X") { Say(PlanOps.SplitAll(doc, route)); return; }
        if (op == "Y") { Say(PlanOps.MoveFixAll(doc, route)); return; }
        if (op == "F" && ArgNum("v") is double fv) { Say(PlanOps.MoveFix(doc, route, (int)fv)); return; }
        // 창의 ⚠ 목록에서 그 굽은 점의 [나누기]를 누른 경우 — 찍지 않는다
        if (op == "S" && ArgNum("v") is double sv) { Say(PlanOps.SplitAt(doc, route, (int)sv)); return; }
        var ucs = ed.CurrentUserCoordinateSystem;
        P2? Pick(string prompt, P2? from = null)
        {
            var ppo = new PromptPointOptions("\n" + prompt);
            if (from is P2 f) { ppo.UseBasePoint = true; ppo.BasePoint = new Point3d(f.X, f.Y, 0).TransformBy(ucs.Inverse()); }
            var ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) return null;
            var w = ppr.Value.TransformBy(ucs);
            return new P2(w.X, w.Y);
        }
        if (op == "A")
        {
            var q = Pick("새 굽은 점 자리: ");
            if (q == null) return;
            pts.Insert(PlanRemap.InsertIndex(pts, q.Value), q.Value);
        }
        else
        {
            var near = Pick(op == "M" ? "옮길 굽은 점 가까이 찍기: " : op == "S" ? "나눌 굽은 점 가까이 찍기: " : "뺄 굽은 점 가까이 찍기: ");
            if (near == null) return;
            int i = PlanRemap.NearestVertex(pts, near.Value);
            if (i < 0) return;
            if (op == "S") { Say(PlanOps.SplitAt(doc, route, i)); return; }
            if (op == "F") { Say(PlanOps.MoveFix(doc, route, i)); return; }
            if (op == "D")
            {
                if (pts.Count <= 2) throw new InvalidOperationException("점 2개뿐 → 못 뺌");
                pts.RemoveAt(i);
            }
            else
            {
                var to = Pick("새 자리: ", pts[i]);
                if (to == null) return;
                pts[i] = to.Value;
            }
        }
        if (route.Std.BendSnap) pts = BendSnap.Snap(pts, route.Std.JointAdjustDeg, route.Std.SnapTol, out _);
        Say(PlanOps.SetVertices(doc, route, pts) + (route.Std.BendSnap ? " · 규격 보정" : ""));
    });

    /// <summary>분기(T자) — 평면에서 자리를 찍는다(노선의 어느 쪽에 찍었는지가 분기 방향).</summary>
    [CommandMethod("DH_PIPE", "DHPIPETEE", CommandFlags.Modal)]
    public void AddTee() => Run("분기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        double? dn = Number(doc, "tdn", "분기 관경(mm)", 150, false);
        if (dn == null) return;
        var ppr = doc.Editor.GetPoint(new PromptPointOptions("\n분기 자리(갈라지는 쪽에 찍기): "));
        if (ppr.Status != PromptStatus.OK) return;
        var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
        var (s, off) = b.Ctx.Plan.Project(new P2(w.X, w.Y));
        s = Math.Clamp(s, b.S0, b.S1);
        var tee = PlanOps.AddTee(route, s, off > 0 ? -1 : 1, (int)dn.Value);      // 오른쪽(+)에 찍으면 오른쪽 분기
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"{Sta(route, s)} {tee.NameOn(route.PipeAt(s).Dn)} · {(tee.Side > 0 ? "왼쪽" : "오른쪽")} · 분기 {route.Tees.Count}개");
    });

    [CommandMethod("DH_PIPE", "DHPIPETEEDEL", CommandFlags.Modal)]
    public void DelTee() => Run("분기 지우기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (route.Tees.Count == 0) throw new InvalidOperationException("분기 없음");
        int ix;
        if (ArgNum("i") is double ti) ix = (int)ti;
        else
        {
            var b = RouteBuilder.Build(db, route, needProfile: false);
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 분기 가까이 찍기: ", b.S0, b.S1);
            if (s == null) return;
            ix = route.Tees.IndexOf(route.Tees.OrderBy(t => Math.Abs(t.Sta - s.Value)).First());
        }
        if (ix < 0 || ix >= route.Tees.Count) throw new InvalidOperationException("그 분기 없음 → [새로 고침]");
        route.Tees.RemoveAt(ix);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"분기 지움 · 남은 것 {route.Tees.Count}");
    });

    /// <summary>밸브 · 소화전 자리를 평면에서 찍어 넣는다(가이드안이 만든 것과 달리 손으로 넣은 것 — 가이드안이 다시 만들어도 남는다).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEAPPT", CommandFlags.Modal)]
    public void AddAppt() => Run("밸브 자리", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? k = Keyword(doc, "akind", "종류", "G", ApptKeys);
        if (k == null) return;
        var kind = k switch { "A" => ApptKind.AirValve, "D" => ApptKind.Drain, "H" => ApptKind.Hydrant, _ => ApptKind.GateValve };
        bool inProf = Arg("in") == "prof";
        if (inProf && Ops.ProfileViews(db, route).Count == 0) throw new InvalidOperationException("종단뷰 없음 → [종단 만들기]");
        int n = 0;
        while (true)
        {
            double? s = null;
            try
            {
                // ★[JACK 1130 «밸브 자리는 평면뿐 아니라 종단에서 해야 하는 경우도 많아»] 종단뷰에서 찍으면 그 측점에 넣는다
                s = inProf ? PickStationInProfile(doc, route, b, $"{Appurtenance.NameOf(kind)} 자리(종단뷰에서 찍기) <끝>: ")
                    : PickStation(doc, b.Ctx.Plan, route, $"{Appurtenance.NameOf(kind)} 자리(평면에서 찍기) <끝>: ", b.S0, b.S1);
            }
            catch (Cancelled) { break; }
            if (s == null) break;
            route.Appts.RemoveAll(x => x.Kind == kind && Math.Abs(x.Sta - s.Value) < 0.05);
            route.Appts.Add(new Appurtenance { Sta = s.Value, Kind = kind, Auto = false, Reason = inProf ? "종단에서 넣음" : "평면에서 넣음", Spec = DH.Pipe.Core.Profile.Guide.SpecOf(kind, route.PipeAt(s.Value).Dn, route.Std) });
            route.Appts = route.Appts.OrderBy(x => x.Sta).ToList();
            PipeStore.Save(db, route);
            try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            // ★[JACK 1130 «단추를 누르고 종단에 찍으면 바로 반영되게»] 찍을 때마다 종단도(기호 · 라벨)를 바로 다시 그리고 화면을 새로 고친다 — 명령이 끝나기를 기다리지 않는다
            try { ProfileMarks.Draw(doc, route); } catch (System.Exception ex) { PipeLog.Line("[밸브] 종단 다시 그리기 — " + ex.Message); }
            try { doc.TransactionManager.QueueForGraphicsFlush(); doc.TransactionManager.FlushGraphics(); doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            n++;
            doc.Editor.WriteMessage($"\n{Appurtenance.NameOf(kind)} No.{StationPlan.Name(s.Value, route.Std.StationInterval)} 넣음");
        }
        if (n > 0) Say($"{Appurtenance.NameOf(kind)} {n}곳 넣음 · 부속 모두 {route.Appts.Count}");
    });

    [CommandMethod("DH_PIPE", "DHPIPEAPPTDEL", CommandFlags.Modal)]
    public void DelAppt() => Run("밸브 지우기", doc =>
    {
        var db = doc.Database;
        // 기호를 캐드에서 지웠을 때(ApptWatch) — 그 표식의 밸브들을 어느 노선의 것이든 찾아 지운다
        // ★[중간 점검 1209] 전에는 이 앞에서 «지금 노선에 밸브 0개 → 멈춤»을 먼저 봐서, 다른 노선의 기호를 지우면 자료에 남아 다음 표시 때 되살아났다
        if (Arg("ids") is string idList)
        {
            var want = new HashSet<string>(idList.Split(',', StringSplitOptions.RemoveEmptyEntries));
            int gone = 0;
            foreach (var rt in PipeStore.All(db))
            {
                int n0 = rt.Appts.RemoveAll(x => want.Contains(x.Id));
                if (n0 == 0) continue;
                gone += n0;
                PipeStore.Save(db, rt);
                try { Ops.DrawMarks(doc, rt); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                try { if (Ops.ProfileViews(db, rt).Count > 0) ProfileMarks.Draw(doc, rt); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            Say(gone > 0 ? $"밸브 {gone}개 지움(그 자리의 측점도 빠짐 — 원래 있던 측점은 그대로)" : "지운 기호의 밸브를 못 찾음");
            return;
        }
        var route = NeedRoute(doc);
        if (route.Appts.Count == 0) throw new InvalidOperationException("밸브 없음");
        int ix;
        if (ArgNum("i") is double ai) ix = (int)ai;
        else
        {
            var b = RouteBuilder.Build(db, route, needProfile: false);
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 밸브 가까이 찍기: ", b.S0, b.S1);
            if (s == null) return;
            ix = route.Appts.IndexOf(route.Appts.OrderBy(t => Math.Abs(t.Sta - s.Value)).First());
        }
        if (ix < 0 || ix >= route.Appts.Count) throw new InvalidOperationException("그 밸브 없음 → [새로 고침]");
        route.Appts.RemoveAt(ix);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"밸브 지움 · 남은 것 {route.Appts.Count}");
    });

    /// <summary>측점 더하기 — 간격 측점 말고 꼭 단면을 볼 자리(도로 횡단 · 구조물 앞 …).</summary>
    [CommandMethod("DH_PIPE", "DHPIPESTA", CommandFlags.Modal)]
    public void AddStation() => Run("측점", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (ArgNum("i") is double si)
        {
            int ix = (int)si;
            if (ix < 0 || ix >= route.ExtraStations.Count) throw new InvalidOperationException("그 측점 없음 → [새로 고침]");
            route.ExtraStations.RemoveAt(ix);
        }
        else
        {
            var b = RouteBuilder.Build(db, route, needProfile: false);
            double? s = PickStation(doc, b.Ctx.Plan, route, "더할 측점 자리(평면에서 찍기): ", b.S0, b.S1);
            if (s == null) return;
            if (!route.ExtraStations.Any(x => Math.Abs(x - s.Value) < 0.05)) route.ExtraStations.Add(Math.Round(s.Value, 2));
            route.ExtraStations.Sort();
        }
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"더한 측점 {route.ExtraStations.Count}곳");
    });

    /// <summary>평면 표시(측점 · 곡관 · 분기 · 밸브 · 이름표)를 다시 그린다 — 매개변수를 바꾼 뒤.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEMARKS", CommandFlags.Modal)]
    public void RedrawMarks() => Run("평면 표시", doc =>
    {
        var route = NeedRoute(doc);
        // 창의 «라벨 글» 칸이 넘긴 글 꼴(종류 → «{필드}»가 든 글)을 저장한다 — 비우면 기본값으로
        bool any = false;
        foreach (var (key, _, _) in DH.Pipe.Core.Draw.LabelFormat.Kinds)
        {
            if (_args == null || !_args.TryGetValue("lbl." + key, out string? t)) continue;
            any = true;
            if (string.IsNullOrWhiteSpace(t) || t.Trim() == DH.Pipe.Core.Draw.LabelFormat.Defaults[key]) route.Std.Labels.Remove(key);
            else route.Std.Labels[key] = t.Trim();
        }
        if (any) PipeStore.Save(doc.Database, route);
        int n = Ops.DrawMarks(doc, route);
        var (labels, moved, orphans) = Ops.LastLabels;
        Say($"평면 표시 {n}개 다시 그림 · 라벨 {labels}" + (moved > 0 ? $" · 손으로 옮긴 것 {moved}(자리 그대로)" : "") + (orphans > 0 ? $" · 원본 없는 옮긴 기록 {orphans} 정리" : ""));
    });

    /// <summary>손으로 옮긴 라벨을 저절로 놓이는 자리로 되돌린다(전부).</summary>
    [CommandMethod("DH_PIPE", "DHPIPELABELRESET", CommandFlags.Modal)]
    public void ResetLabels() => Run("라벨 자리", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        // 도면의 라벨을 지운 뒤(옮긴 자리를 다시 읽지 않게) 기록을 비우고 새로 그린다
        using (var tr = db.TransactionManager.StartTransaction())
        {
            CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName("MARK", route.AlignHandle));
            tr.Commit();
        }
        int had = route.LabelMoves.Count;
        route.LabelMoves.Clear();
        PipeStore.Save(db, route);
        Ops.DrawMarks(doc, route);
        Say($"라벨 자리 되돌림 · 옮겼던 것 {had}개");
    });

    [CommandMethod("DH_PIPE", "DHPIPEGUIDE", CommandFlags.Modal)]
    public void MakeGuide() => Run("가이드안", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var log = new StringBuilder();
        string pre = "";
        if (route.Obstacles.Count > 0)
        {
            string? k = Keyword(doc, "avoid", "지장물을 피하게 종단을 다시 만들까요(지금 PVI 는 지워짐)", "N", ("Y", "회피"), ("N", "자리제안만"));
            if (k == null) return;
            if (k == "Y") pre = Ops.MakeProfile(doc, route, true, null, log) + "\n";
        }
        string msg = Ops.MakeGuide(doc, route, log);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say(pre + msg + (log.Length > 0 ? "\n" + log.ToString().TrimEnd() : ""));
    });

    [CommandMethod("DH_PIPE", "DHPIPEPICK", CommandFlags.Modal)]
    public void PickRoute() => Run("노선 고르기", doc =>
    {
        var db = doc.Database;
        var all = PipeStore.All(db);
        if (all.Count == 0) throw new InvalidOperationException("노선 없음 → [노선 만들기]");
        var peo = new PromptEntityOptions("\n다룰 노선(선형) 선택: ");
        peo.SetRejectMessage("\n선형만.");
        peo.AddAllowedClass(typeof(CivilDb.Alignment), false);
        var per = doc.Editor.GetEntity(peo);
        if (per.Status != PromptStatus.OK) return;
        string h = CivilUtil.Handle(per.ObjectId);
        var r = all.FirstOrDefault(x => x.AlignHandle == h) ?? throw new InvalidOperationException("관로 노선이 아님 → [노선 만들기]");
        PipeStore.SetCurrent(db, h);
        Say("지금 노선 = " + r.Name);
    });

    /// <summary>
    /// ★[중간 점검 1209 독립 검토 5] 같은 선으로 노선을 다시 만들 때 옛 노선(종단 없음)을 지워도 되는지 — 사람이 넣은 설계 자료가 하나라도 있으면 안 지운다.
    /// 관 구간 · 공법 · 지층 점 · 지장물 · 부속 · 분기 · 측점 · 터파기 형식 · 전체 구간 기본 방식 · 곡관 고름 · 라벨 옮김 · 횡단 표 · 관저고를 본다.
    /// 구간 하나의 관종 · 관경을 바꾼 것은 만들 때 고른 값과 가릴 수 없어 못 본다(남는 틈 — 그 노선은 지워질 수 있음).
    /// </summary>
    private static bool HasDesign(RouteData r) =>
        r.Runs.Count > 1 || r.Methods.Count > 0 || r.Strata.Count > 0 || r.Obstacles.Count > 0 || r.Appts.Count > 0 || r.Tees.Count > 0
        || r.ExtraStations.Count > 0 || r.TrenchTypes.Count > 0 || r.BendChoices.Count > 0 || r.LabelMoves.Count > 0 || r.XsecTable != null
        || r.StartInvert != null || r.EndInvert != null || r.DefaultTrenchType.Length > 0 || r.DefaultKind != MethodKind.Open;
}
