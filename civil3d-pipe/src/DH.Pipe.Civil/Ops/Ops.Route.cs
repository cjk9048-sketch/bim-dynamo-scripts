using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Model3D;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using CivilApp = Autodesk.Civil.ApplicationServices;
using CivilDb = Autodesk.Civil.DatabaseServices;
using CivilStyles = Autodesk.Civil.DatabaseServices.Styles;

namespace DH.Pipe.Civil;

// Ops 의 한 부분: 노선 — 만들기 · 관 · 구간
internal static partial class Ops
{
    private static ObjectId StyleOrNew(Database db, CivilStyles.StyleCollectionBase coll, string newName, params string[] prefer)
    {
        var id = CivilUtil.PickStyle(db, coll, prefer);
        if (!id.IsNull) return id;
        try { return coll.Add(newName); }
        catch (System.Exception ex)
        {
            PipeLog.Line($"[스타일] {coll.GetType().Name} 에 «{newName}» 못 만듦 — {ex.GetType().Name}: {ex.Message} · 개수 {coll.Count}");
            return ObjectId.Null;
        }
    }

    /// <summary>
    /// 선형의 라벨 묶음 = 라벨이 없는 것(«_없음» · «None» …) · 없으면 빈 묶음 «DHP 라벨 없음»을 만든다.
    /// 측점 눈금 · 이름은 평면 표시(<see cref="DrawMarks"/>)가 종단의 측점과 같은 이름으로 그린다 — Civil 라벨까지 붙으면 글이 겹친다.
    /// </summary>
    private static ObjectId NoLabelSet(Database db, CivilApp.CivilDocument cdoc)
    {
        var coll = cdoc.Styles.LabelSetStyles.AlignmentLabelSetStyles;
        const string Ours = "DHP 라벨 없음";
        try
        {
            ObjectId none = ObjectId.Null, ours = ObjectId.Null;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in coll)
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not CivilStyles.StyleBase sb) continue;
                    string nm = (sb.Name ?? "").Trim();
                    if (nm == Ours) ours = id;
                    else if (none.IsNull && (nm.Contains("없음") || nm.Equals("None", StringComparison.OrdinalIgnoreCase) || nm.IndexOf("No Label", StringComparison.OrdinalIgnoreCase) >= 0)) none = id;
                }
                tr.Commit();
            }
            if (!ours.IsNull) return ours;
            if (!none.IsNull) return none;
            return coll.Add(Ours);
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[스타일] 라벨 없는 묶음 못 만듦 — " + ex.Message + " → 있는 묶음을 씀");
            return StyleOrNew(db, coll, "DHP", "_없음", "None", "표준", "Standard");
        }
    }

    // ================================================================ ② 노선
    /// <summary>
    /// ★[JACK 1202 «폴리선이 끊어져 있어도 연속적으로 선택 · 떨어져 있으면 각각 별도로»]
    /// 고른 선 · 폴리선을 끝이 맞닿은 것끼리(tol 안) 이어 사슬로 묶는다. 하나짜리 사슬은 그 객체 그대로,
    /// 여럿을 이은 사슬은 임시 폴리선을 새로 만들어 돌려준다(Temp = true — 노선을 만든 뒤 지운다).
    /// 한 점에서 셋 이상이 만나면(가지) 먼저 맞는 둘만 잇고 나머지는 따로 사슬이 된다.
    /// </summary>
    internal static List<(ObjectId Id, bool Temp, int Parts, ObjectId First)> ChainPolylines(Database db, IEnumerable<ObjectId> ids, double tol)
    {
        var items = new List<(ObjectId Id, List<Point2d> Pts)>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in ids)
            {
                var pts = new List<Point2d>();
                switch (tr.GetObject(id, OpenMode.ForRead))
                {
                    case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint2dAt(i)); break;
                    case Line ln: pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); break;
                    case Polyline3d p3: foreach (ObjectId vid in p3) if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                    case Polyline2d p2: foreach (ObjectId vid in p2) if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                }
                if (pts.Count >= 2) items.Add((id, pts));
            }
            tr.Commit();
        }
        var res = new List<(ObjectId, bool, int, ObjectId)>();
        var used = new bool[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var chain = new List<Point2d>(items[i].Pts);
            int parts = 1;
            bool grew = true;
            while (grew)
            {
                grew = false;
                for (int j = 0; j < items.Count; j++)
                {
                    if (used[j]) continue;
                    var q = items[j].Pts;
                    if (chain[^1].GetDistanceTo(q[0]) <= tol) chain.AddRange(q.Skip(1));
                    else if (chain[^1].GetDistanceTo(q[^1]) <= tol) chain.AddRange(Enumerable.Reverse(q).Skip(1));
                    else if (chain[0].GetDistanceTo(q[^1]) <= tol) chain.InsertRange(0, q.Take(q.Count - 1));
                    else if (chain[0].GetDistanceTo(q[0]) <= tol) chain.InsertRange(0, Enumerable.Reverse(q).Take(q.Count - 1));
                    else continue;
                    used[j] = true; parts++; grew = true;
                }
            }
            if (parts == 1) { res.Add((items[i].Id, false, 1, items[i].Id)); continue; }
            using var tr2 = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr2.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var np = new Polyline();
            int n = 0;
            foreach (var q in chain) { if (n > 0 && np.GetPoint2dAt(n - 1).GetDistanceTo(q) < 1e-6) continue; np.AddVertexAt(n++, q, 0, 0, 0); }
            ObjectId nid = ms.AppendEntity(np);
            tr2.AddNewlyCreatedDBObject(np, true);
            tr2.Commit();
            res.Add((nid, true, parts, items[i].Id));
        }
        return res;
    }

    /// <summary>폴리선 → Civil 선형 + 노선 자료. 원본 폴리선은 그대로 둔다.</summary>
    internal static RouteData CreateRoute(Document doc, ObjectId plineId, ObjectId surfId, string? name, StringBuilder log)
    {
        var db = doc.Database;
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        ObjectId lay = CivilUtil.EnsureLayer(db, PipeLayers.Align, 2);
        ObjectId flat = CivilUtil.FlatCopy(db, plineId, lay, out int nv, out double len);
        if (flat.IsNull) throw new InvalidOperationException("폴리선 점 부족");
        string nm = CivilUtil.UniqueAlignName(db, cdoc, string.IsNullOrWhiteSpace(name) ? "관로" : name!.Trim());
        ObjectId aid;
        try
        {
            aid = CivilDb.Alignment.Create(cdoc,
                new CivilDb.PolylineOptions { PlineId = flat, EraseExistingEntities = true, AddCurvesBetweenTangents = false },
                nm, ObjectId.Null, lay,
                StyleOrNew(db, cdoc.Styles.AlignmentStyles, "DHP", "기본", "Standard", "Basic"),
                NoLabelSet(db, cdoc));
        }
        catch
        {
            try { using var trE = db.TransactionManager.StartTransaction(); if (!flat.IsErased) trE.GetObject(flat, OpenMode.ForWrite).Erase(); trE.Commit(); } catch { }
            throw;
        }
        var route = new RouteData { Name = nm, AlignHandle = CivilUtil.Handle(aid), SurfaceHandle = CivilUtil.Handle(surfId) };
        route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = len, Pipe = PipeCatalog.Make("DCIP", 300) });
        PipeStore.Save(db, route);
        log.AppendLine($"노선 «{nm}» · 점 {nv} · {len:0.0} m");
        PipeLog.Line($"[노선] «{nm}» 만듦 · 점 {nv} · {len:0.0} m · 손잡이 {route.AlignHandle}");
        return route;
    }

    // ================================================================ ④ 구간
    /// <summary>[a, b] 를 새 공법 구간으로. 겹치는 옛 구간은 잘라 낸다.</summary>
    /// <summary>
    /// 새 경계가 이미 있는 경계(공법 · 관)에서 10 cm 안이면 그 자리에 맞춘다.
    /// 눈으로 «같은 점»을 찍어도 몇 mm ~ 몇 cm 어긋나는데, 그러면 같은 이름의 단면이 두 줄 나온다(2차 검토 낮음).
    /// </summary>
    internal static double SnapToBreak(RouteData route, double s)
    {
        double best = s, bestD = RouteEngine.NearBreak;
        void Try(double x) { double d = Math.Abs(x - s); if (d < bestD) { bestD = d; best = x; } }
        foreach (var m in route.Methods) { Try(m.StaFrom); Try(m.StaTo); }
        foreach (var r in route.Runs) { Try(r.StaFrom); Try(r.StaTo); }
        return best;
    }

    internal static void SetMethod(RouteData route, double a, double b, MethodSpan proto)
    {
        if (b < a) (a, b) = (b, a);
        a = SnapToBreak(route, a);
        b = SnapToBreak(route, b);
        if (b - a < 0.01) throw new InvalidOperationException("구간 길이 0");
        var keep = new List<MethodSpan>();
        foreach (var m in route.Methods)
        {
            if (m.StaTo <= a + 1e-6 || m.StaFrom >= b - 1e-6) { keep.Add(m); continue; }     // 안 겹침
            if (m.StaFrom < a - 1e-6) { var left = m.Clone(); left.StaTo = a; keep.Add(left); }
            if (m.StaTo > b + 1e-6) { var right = m.Clone(); right.StaFrom = b; keep.Add(right); }
        }
        var span = proto.Clone();
        span.StaFrom = a;
        span.StaTo = b;
        keep.Add(span);
        route.Methods = keep.OrderBy(m => m.StaFrom).ToList();
    }

    /// <summary>[a, b] 의 관을 바꾼다. 관 구간은 빈틈없이 이어지게 유지한다.</summary>
    internal static void SetRun(RouteData route, double a, double b, PipeSpec pipe, double length)
    {
        if (b < a) (a, b) = (b, a);
        if (route.Runs.Count == 0) route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = length, Pipe = PipeCatalog.Make("DCIP", 300) });
        a = Math.Max(0, SnapToBreak(route, a));
        b = Math.Min(length, SnapToBreak(route, b));
        if (b - a < 0.01) throw new InvalidOperationException("구간 길이 0");
        var keep = new List<PipeRun>();
        foreach (var r in route.Runs)
        {
            if (r.StaTo <= a + 1e-6 || r.StaFrom >= b - 1e-6) { keep.Add(r); continue; }
            if (r.StaFrom < a - 1e-6) keep.Add(new PipeRun { StaFrom = r.StaFrom, StaTo = a, Pipe = r.Pipe.Clone() });
            if (r.StaTo > b + 1e-6) keep.Add(new PipeRun { StaFrom = b, StaTo = r.StaTo, Pipe = r.Pipe.Clone() });
        }
        keep.Add(new PipeRun { StaFrom = a, StaTo = b, Pipe = pipe.Clone() });
        route.Runs = keep.OrderBy(r => r.StaFrom).ToList();
    }
}
