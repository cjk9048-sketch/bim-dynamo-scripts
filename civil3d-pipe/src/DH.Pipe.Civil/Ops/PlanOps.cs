using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// 평면 단계의 일(JACK 1130 «5번부터 하나씩»): 점을 찍어 노선 그리기 · 굽은 점 고치기(옮김 · 더함 · 뺌) · 분기(T자).
/// 명령과 자가 시험이 같은 함수를 부른다.
/// </summary>
internal static class PlanOps
{
    /// <summary>찍은 점들 → 노선. 임시 폴리선을 만들어 <see cref="Ops.CreateRoute"/> 에 넘기고 지운다.</summary>
    internal static RouteData DrawRoute(Document doc, IReadOnlyList<Point3d> pts, ObjectId surfId, string? name, StringBuilder log)
    {
        if (pts.Count < 2) throw new InvalidOperationException("점 2개 이상 필요");
        var db = doc.Database;
        ObjectId tmp;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var pl = new Polyline();
            for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0, 0, 0);
            tmp = ms.AppendEntity(pl);
            tr.AddNewlyCreatedDBObject(pl, true);
            tr.Commit();
        }
        try { return Ops.CreateRoute(doc, tmp, surfId, name, log); }
        finally
        {
            try
            {
                using var tr = db.TransactionManager.StartTransaction();
                if (!tmp.IsErased) tr.GetObject(tmp, OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    /// <summary>노선의 꼭짓점(직선만으로 된 선형). 곡선이 있으면 못 고친다 — 까닭을 던진다.</summary>
    internal static List<P2> Vertices(Database db, RouteData route)
    {
        ObjectId aid = CivilUtil.FromHandle(db, route.AlignHandle);
        if (aid.IsNull) throw new InvalidOperationException("노선 없음 → [노선 만들기]");
        using var tr = db.TransactionManager.StartTransaction();
        var al = (CivilDb.Alignment)tr.GetObject(aid, OpenMode.ForRead);
        for (int i = 0; i < al.Entities.Count; i++)
        {
            var e = al.Entities.GetEntityByOrder(i);
            for (int j = 0; j < e.SubEntityCount; j++)
                if (e[j].SubEntityType != CivilDb.AlignmentSubEntityType.Line)
                    throw new InvalidOperationException("곡선 있는 노선 → Civil 선형 그립으로 고치기");
        }
        var pts = RouteBuilder.ReadPlan(al).Pts.ToList();
        tr.Commit();
        return pts;
    }

    /// <summary>
    /// 노선의 꼭짓점을 새 점들로 바꾼다(선형은 그대로 — 종단 · 종단뷰가 붙어 있다).
    /// 측점으로 적어 둔 것(관 · 공법 구간 · 지장물 · 부속 · 분기 …)은 땅 위의 같은 자리로 다시 옮긴다.
    /// </summary>
    internal static string SetVertices(Document doc, RouteData route, IReadOnlyList<P2> pts)
    {
        if (pts.Count < 2) throw new InvalidOperationException("점 2개 이상 필요");
        for (int i = 0; i + 1 < pts.Count; i++)
            if (Math.Abs(pts[i].X - pts[i + 1].X) < 1e-4 && Math.Abs(pts[i].Y - pts[i + 1].Y) < 1e-4) throw new InvalidOperationException("겹친 점 → 다른 자리");
        var db = doc.Database;
        ObjectId aid = CivilUtil.FromHandle(db, route.AlignHandle);
        if (aid.IsNull) throw new InvalidOperationException("노선 없음 → [노선 만들기]");
        PlanLine oldPlan, newPlan;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var al = (CivilDb.Alignment)tr.GetObject(aid, OpenMode.ForWrite);
            oldPlan = RouteBuilder.ReadPlan(al);
            al.Entities.Clear();
            int prev = -1;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var a = new Point3d(pts[i].X, pts[i].Y, 0);
                var b = new Point3d(pts[i + 1].X, pts[i + 1].Y, 0);
                var line = prev < 0 ? al.Entities.AddFixedLine(a, b) : al.Entities.AddFixedLine(prev, a, b);
                prev = line.EntityId;
            }
            newPlan = RouteBuilder.ReadPlan(al);
            tr.Commit();
        }
        PlanRemap.Apply(route, oldPlan, newPlan);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        bool hasProfile = !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull;
        string msg = $"노선 {oldPlan.Length:0.0} → {newPlan.Length:0.0} m · 점 {pts.Count}" + (hasProfile ? " · 종단 확인(필요하면 [종단 다시 만들기])" : "");
        PipeLog.Line($"[굽은 점] «{route.Name}» {msg}");
        return msg;
    }

    /// <summary>
    /// 굽은 점 하나를 곡관 + 단관 + 곡관으로 나눈다(JACK 1130 «한 곳에 두 개 곡관이 아니고 단관을 넣어서라도») —
    /// 판정 엔진이 통과시킨 첫 후보(실제 다리 길이 · 이음 넷의 각 · 앞뒤 직선 길이까지 본 것)로. 굽은 점의 앞 · 뒤 직선은 그대로다.
    /// </summary>
    internal static string SplitAt(Document doc, RouteData route, int vertex)
    {
        var db = doc.Database;
        var pts = Vertices(db, route);
        var bp = DH.Pipe.Core.Fitting.BendPlan.Evaluate(route, new PlanLine(pts)).FirstOrDefault(x => x.Vertex == vertex)
            ?? throw new InvalidOperationException("굽은 점 아님");
        var split = bp.Verdict.Splits.FirstOrDefault(x => x.Fits);
        if (split == null)
            throw new InvalidOperationException("못 나눔 — " + (bp.Verdict.Splits.Count > 0 ? bp.Verdict.Splits[0].Name + ": " + bp.Verdict.Splits[0].Why : "후보 없음"));
        route.BendChoices.Remove(bp.Key);
        return SetVertices(doc, route, DH.Pipe.Core.Fitting.BendPlan.ApplySplit(pts, bp, split))
            + $" · IP.{bp.Ip} 나눔: {split.Name}(꺾인 점 사이 {split.Lgeom:0.00} m · 이음 {Math.Abs(split.Joint[0]):0.0}°×4)";
    }

    /// <summary>미해결(⚠) 굽은 점을 모두 나눈다 — 하나 나눌 때마다 다시 판정한다(나눈 자리는 정상이 되어 다시 안 걸린다).</summary>
    internal static string SplitAll(Document doc, RouteData route)
    {
        var db = doc.Database;
        int done = 0;
        var failed = new HashSet<string>();
        for (int guard = 0; guard < 200; guard++)
        {
            var pts = Vertices(db, route);
            var bends = DH.Pipe.Core.Fitting.BendPlan.Evaluate(route, new PlanLine(pts));
            var bp = bends.LastOrDefault(x => x.Verdict.Status == DH.Pipe.Core.Fitting.BendStatus.Unresolved && !failed.Contains(x.Key));
            if (bp == null) break;
            var split = bp.Verdict.Splits.FirstOrDefault(x => x.Fits);
            if (split == null) { failed.Add(bp.Key); continue; }
            route.BendChoices.Remove(bp.Key);
            SetVertices(doc, route, DH.Pipe.Core.Fitting.BendPlan.ApplySplit(pts, bp, split));
            done++;
        }
        if (done == 0) return failed.Count > 0 ? $"못 나눔 {failed.Count}곳 — 직선이 짧거나 맞는 짝 없음" : "나눌 굽은 점 없음";
        return $"굽은 점 {done}곳 나눔(곡관 + 단관 + 곡관)" + (failed.Count > 0 ? $" · 못 나눔 {failed.Count}곳" : "");
    }

    /// <summary>
    /// 보정 — 미해결(⚠) 굽은 점 하나를 허용폭 안에서 옮겨 편각이 규격 곡관 각이 되게 한다(시점 · 종점 고정 · 멀쩡한 이웃이 나빠지면 안 옮김).
    /// </summary>
    /// <summary>[각 맞춤](곡관 목록) — 검사 없이 가장 가까운 규격 각에 딱 맞춘다.</summary>
    internal static string MoveExact(Document doc, RouteData route, int vertex)
    {
        var pts = Vertices(doc.Database, route);
        var fit = DH.Pipe.Core.Fitting.BendFix.MoveExact(pts, vertex, out string why)
            ?? throw new InvalidOperationException("못 맞춤 — " + why);
        if (fit.Shift < 1e-4) return $"이미 {fit.Name}";
        return SetVertices(doc, route, fit.Pts) + $" · 굽은 점 {fit.Shift:0.00} m 옮김 → {fit.Name}";
    }

    internal static string MoveFix(Document doc, RouteData route, int vertex)
    {
        var pts = Vertices(doc.Database, route);
        var fit = DH.Pipe.Core.Fitting.BendFix.Move(route, pts, vertex, route.Std.SnapTol, out string why)
            ?? throw new InvalidOperationException("못 옮김 — " + why);
        return SetVertices(doc, route, fit.Pts) + $" · 굽은 점 {fit.Shift:0.00} m 옮김 → {fit.Name}";
    }

    /// <summary>보정 — 미해결(⚠) 굽은 점을 모두 옮겨 맞춘다. 멀쩡한 굽은 점은 안 건드린다.</summary>
    internal static string MoveFixAll(Document doc, RouteData route)
    {
        var pts = Vertices(doc.Database, route);
        var (fixedPts, moved, left, max) = DH.Pipe.Core.Fitting.BendFix.MoveAll(route, pts, route.Std.SnapTol);
        if (moved == 0) return left > 0 ? $"못 옮김 {left}곳 — 허용폭({route.Std.SnapTol:0.##} m) 밖이거나 이웃이 나빠짐 → [나누기]" : "옮길 굽은 점 없음";
        return SetVertices(doc, route, fixedPts) + $" · ⚠ {moved}곳 옮겨 맞춤(최대 {max:0.00} m)" + (left > 0 ? $" · {left}곳은 남음 → [나누기]" : "");
    }

    /// <summary>
    /// 노선(선형)이 도면에서 지워졌는데 남아 있는 평면 표시(측점 눈금 · 이름 · 곡관 라벨 …)를 지운다(JACK 1130 «노선을 지워도 측점이 안 지워져»).
    /// 노선 자료는 남겨 둔다 — 되돌리기(UNDO)로 선형이 돌아오면 [평면 표시 다시]로 다시 그릴 수 있다. 지운 묶음 수를 돌려준다.
    /// </summary>
    internal static int CleanOrphanMarks(Database db)
    {
        int n = 0;
        foreach (var r in PipeStore.All(db, withErased: true))
        {
            if (!CivilUtil.FromHandle(db, r.AlignHandle).IsNull) continue;
            using var tr = db.TransactionManager.StartTransaction();
            int erased = CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName("MARK", r.AlignHandle));
            TrenchPlan.Erase(db, tr, r.AlignHandle);
            tr.Commit();
            if (erased > 0) { n++; PipeLog.Line($"[노선] «{r.Name}» 선형이 지워짐 → 평면 표시 {erased}개 지움"); }
        }
        return n;
    }

    /// <summary>노선을 통째로 지운다 — 선형(종단 · 종단뷰가 딸려 지워진다) · 평면 표시 · 3D · 노선 자료.</summary>
    internal static string DeleteRoute(Document doc, RouteData route)
    {
        var db = doc.Database;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (string kind in new[] { "MARK", "3D", "TRENCH" })
                CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName(kind, route.AlignHandle));
            ObjectId aid = CivilUtil.FromHandle(db, route.AlignHandle);
            foreach (ObjectId vid in Ops.ProfileViews(db, route)) try { tr.GetObject(vid, OpenMode.ForWrite).Erase(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            foreach (string kind in new[] { "PMARK", "PBAND" }) CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName(kind, route.AlignHandle));
            if (!aid.IsNull) tr.GetObject(aid, OpenMode.ForWrite).Erase();
            tr.Commit();
        }
        PipeStore.Delete(db, route.AlignHandle);
        PipeLog.Line($"[노선] «{route.Name}» 지움");
        return $"노선 «{route.Name}» 지움(선형 · 평면 표시 · 노선 자료)";
    }

    /// <summary>분기(T자)를 더한다 — 같은 자리(0.05 m 안)에 있으면 바꾼다.</summary>
    internal static Tee AddTee(RouteData route, double sta, int side, int dn)
    {
        route.Tees.RemoveAll(t => Math.Abs(t.Sta - sta) < 0.05);
        var tee = new Tee { Sta = sta, Side = side >= 0 ? 1 : -1, Dn = Math.Clamp(dn, 50, 3000) };
        route.Tees.Add(tee);
        route.Tees = route.Tees.OrderBy(t => t.Sta).ToList();
        return tee;
    }
}
