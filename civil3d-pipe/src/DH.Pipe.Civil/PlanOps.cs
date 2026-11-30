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
            catch { }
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
        try { Ops.DrawMarks(doc, route); } catch { }
        bool hasProfile = !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull;
        string msg = $"노선 {oldPlan.Length:0.0} → {newPlan.Length:0.0} m · 점 {pts.Count}" + (hasProfile ? " · 종단 확인(필요하면 [종단 다시 만들기])" : "");
        PipeLog.Line($"[굽은 점] «{route.Name}» {msg}");
        return msg;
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
