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

    /// <summary>
    /// 곡관 하나로 안 되는 굽은 점을 모두 나눈다(JACK 1130 «한 곳에 두 개 곡관이 아니고 단관을 넣어서라도») —
    /// 굽은 점마다 가장 가까운 규격 하나와의 차이가 한도를 넘으면 규격 각 + 단관 + 나머지로. 뒤에서 앞으로 나눠 번호가 안 밀린다.
    /// </summary>
    internal static string SplitAll(Document doc, RouteData route)
    {
        var db = doc.Database;
        var pts = Vertices(db, route);
        var plan = new PlanLine(pts);
        int done = 0, failed = 0;
        for (int i = pts.Count - 2; i >= 1; i--)
        {
            double deg = plan.Deflections().Where(x => Math.Abs(x.S - plan.Cum[i]) < 1e-6).Select(x => x.Deg).FirstOrDefault();
            if (Math.Abs(deg) < 1e-9) continue;
            var kind = Summary.Fit(deg, route.PipeAt(plan.Cum[i]), route.Std).Kind;
            if (kind != Summary.FitKind.Over) continue;
            var two = BendSnap.Split(pts, i, route.Std.BendGap, out _, out _);
            if (two == null) { failed++; continue; }
            pts = two;
            done++;
        }
        if (done == 0) return failed > 0 ? $"못 나눔 {failed}곳 — 변이 짧음(단관 {route.Std.BendGap:0.##} m)" : "나눌 굽은 점 없음 — 모두 곡관 하나로 됨";
        return SetVertices(doc, route, pts) + $" · 굽은 점 {done}곳 나눔(단관 {route.Std.BendGap:0.##} m)" + (failed > 0 ? $" · 못 나눔 {failed}곳" : "");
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
            foreach (string kind in new[] { "MARK", "3D" })
                CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName(kind, route.AlignHandle));
            ObjectId aid = CivilUtil.FromHandle(db, route.AlignHandle);
            ObjectId vid = CivilUtil.FromHandle(db, route.ProfileViewHandle);
            if (!vid.IsNull) try { tr.GetObject(vid, OpenMode.ForWrite).Erase(); } catch { }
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
