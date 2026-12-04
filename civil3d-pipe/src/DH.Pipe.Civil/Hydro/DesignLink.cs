using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «EPANET 모드에서 노선을 수정하거나 추가 · 삭제한 걸 원래 설계 모드에 반영 — 관로 외 나머지는 가상이니 가져오면 안 돼» ·
///   «관로 애드인 안의 신설관 수리검토는 항시 설계 모드와 수리검토 모드가 연동» · 반영 대상 = 평면선(평면선으로 노선계획 → 수리검토 → 적정하면 평면선형 → 종횡단)]
/// 설계 프로젝트(홈 EPANET 도면이 아닌 도면)에서 EPANET 모드로 관을 고칠 때마다 도면의 평면선(가져온 원본 객체)을 같은 모양으로 맞춘다.
///   · 원본 객체가 있는 관(Source «DWG:핸들»): 그 원본에서 나온 토막(나뉜 관 · 밸브 · 가압장 토막 포함)을 이어 한 줄 → 원본 객체의 꼴을 그것으로.
///     가운데 토막을 지워 둘 이상으로 끊겼으면 첫 줄은 원본에 · 나머지는 같은 레이어의 새 폴리선(그 토막들은 새 객체와 연결).
///   · EPANET 에서 새로 그린 관(Source «EPA»): 평면선 레이어(가져온 관에 가장 많은 레이어)에 새 폴리선 → 그 관은 이제 그 객체와 연결.
///   · EPANET 에서 지운 관(전에 연결됐던 원본의 토막이 하나도 없음): 원본 객체를 지운다(되돌리기로 관이 돌아오면 다시 살린다).
///   · 절점 · 배수지 · 탱크 · 수요 · 해석 값 · 밸브 · 가압장 기호는 안 보낸다(가상) — 관의 «모양»만.
///   · 반대쪽(설계에서 고친 평면선 → 관망)은 모드에 들어갈 때 HydroOps.SyncFromDrawing(모양 지문 SigKey)이 맡는다 — 여기서 지문을 새 모양으로 적어 둬 서로 되받지 않는다.
/// </summary>
internal static class DesignLink
{
    private const string Dwg = "DWG:";
    private const string FallbackLayer = "DH-수리검토-관로";

    /// <summary>관망 자료의 관 모양을 도면의 평면선에 맞춘다(문서 잠금 · 명령 안에서 부른다). 바꾼 객체 수.</summary>
    internal static int Push(Document doc, EpaMode.State s)
    {
        var db = doc.Database;
        if (HydroOps.IsHome(db)) return 0;      // 홈 EPANET = 따로인 프로젝트 — 설계와 연동하지 않는다
        var p = s.P;
        int n = 0;
        double tol = Math.Max(1e-6, p.Options.Tol);
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var present = new HashSet<string>(StringComparer.Ordinal);
            bool newLayer = false;
            // ── 1) 원본이 있는 관
            foreach (var g in p.Pipes.Where(q => q.Source.StartsWith(Dwg, StringComparison.Ordinal) && q.Pts.Count >= 2).GroupBy(q => q.Source).ToList())
            {
                var ent = Open(tr, db, g.Key, out bool revived);
                if (ent == null)
                {
                    // 핸들로 못 찾음(다른 세션에서 지운 뒤 정리됨) — 새 폴리선으로 다시 만든다
                    var lay = g.First().Label.Length > 0 ? g.First().Label : PlanLayer(p);
                    newLayer |= EnsureLayer(db, tr, lay);
                    ent = NewPoly(tr, ms, lay, Chains(g.ToList(), tol)[0].Pts);
                    foreach (var q in g) q.Source = Dwg + ent.Handle.ToString();
                    n++;
                }
                else if (revived) n++;
                var chains = Chains(g.ToList(), tol);
                var cur = HydroOps.EntityPts(tr, ent);
                var first = Orient(chains[0].Pts, cur);
                if (HydroOps.SigOf(first) != HydroOps.SigOf(cur)) { ent = SetShape(tr, ms, ent, first, g.ToList()); n++; }
                string key = Dwg + ent.Handle.ToString(), sig = HydroOps.SigOf(first);
                foreach (var q in chains[0].Pieces) { q.Source = key; q.Props[HydroOps.SigKey] = sig; q.Label = ent.Layer; }
                present.Add(key);
                // 끊긴 나머지 줄 = 같은 레이어의 새 폴리선
                foreach (var c in chains.Skip(1))
                {
                    var e2 = NewPoly(tr, ms, ent.Layer, c.Pts);
                    string k2 = Dwg + e2.Handle.ToString(), s2 = HydroOps.SigOf(c.Pts);
                    foreach (var q in c.Pieces) { q.Source = k2; q.Props[HydroOps.SigKey] = s2; q.Label = e2.Layer; }
                    present.Add(k2);
                    n++;
                }
            }
            // ── 2) EPANET 에서 새로 그린 관(밸브 · 펌프는 관을 나눠 들어간 것이라 원본 쪽에 이미 들어 있음)
            var added = p.Pipes.Where(q => q.Source == "EPA" && q.Kind.Length == 0 && q.Pts.Count >= 2).ToList();
            if (added.Count > 0)
            {
                string lay = PlanLayer(p);
                newLayer |= EnsureLayer(db, tr, lay);
                foreach (var q in added)
                {
                    var e = NewPoly(tr, ms, lay, q.Pts);
                    q.Source = Dwg + e.Handle.ToString(); q.Label = lay; q.Props[HydroOps.SigKey] = HydroOps.SigOf(q.Pts);
                    present.Add(q.Source);
                    n++;
                }
            }
            // ── 3) EPANET 에서 «지운» 관(지우기 명령이 적어 둔 것)의 원본 — 그 사이 되돌리기로 토막이 돌아왔으면 안 지운다
            foreach (string key in p.DesignErase.ToList())
            {
                p.DesignErase.Remove(key);
                if (present.Contains(key)) continue;
                ObjectId id = ObjectId.Null;
                try { id = CivilUtil.FromHandle(db, key[Dwg.Length..]); } catch { }
                if (id.IsNull || id.IsErased) continue;
                if (tr.GetObject(id, OpenMode.ForWrite) is Entity e) { e.Erase(); n++; }
            }
            tr.Commit();
            if (newLayer && !PipeLog.Headless && EpaMode.Of(doc) != null) EpaHide.Hide(db);      // 새로 만든 평면선 레이어도 모드 동안은 가린다
        }
        catch (System.Exception ex) { PipeLog.Line("[수리검토] 설계 평면선에 반영 — " + ex.Message); }
        if (n > 0) PipeLog.Line($"[수리검토] 설계 평면선에 반영 — {n}개");
        return n;
    }

    /// <summary>원본 객체를 연다(우리가 지운 것이면 되살린다 — 되돌리기로 관이 돌아왔을 때). 못 찾으면 null.</summary>
    private static Entity? Open(Transaction tr, Database db, string key, out bool revived)
    {
        revived = false;
        ObjectId id = ObjectId.Null;
        try { id = CivilUtil.FromHandle(db, key[Dwg.Length..]); } catch { }
        if (id.IsNull) return null;
        try
        {
            var obj = tr.GetObject(id, OpenMode.ForWrite, true);
            if (obj is not Entity e) return null;
            if (e.IsErased) { e.Erase(false); revived = true; }
            return e;
        }
        catch { return null; }
    }

    /// <summary>원본 모양을 바꾼다 — 폴리선은 꼭짓점을 고치고 · 선은 두 점이면 끝점만 · 그 밖은 같은 레이어의 새 폴리선으로 갈음(토막의 연결도 새 객체로).</summary>
    private static Entity SetShape(Transaction tr, BlockTableRecord ms, Entity ent, List<P2> pts, List<RawPipe> pieces)
    {
        if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
        {
            if (!pl.IsWriteEnabled) pl.UpgradeOpen();
            while (pl.NumberOfVertices > pts.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
            for (int i = 0; i < pts.Count; i++)
            {
                var v = new Point2d(pts[i].X, pts[i].Y);
                if (i < pl.NumberOfVertices) { pl.SetPointAt(i, v); pl.SetBulgeAt(i, 0); }
                else pl.AddVertexAt(i, v, 0, 0, 0);
            }
            if (pl.Closed) pl.Closed = false;
            return pl;
        }
        if (ent is Line ln && pts.Count == 2)
        {
            if (!ln.IsWriteEnabled) ln.UpgradeOpen();
            ln.StartPoint = new Point3d(pts[0].X, pts[0].Y, ln.StartPoint.Z); ln.EndPoint = new Point3d(pts[1].X, pts[1].Y, ln.EndPoint.Z);
            return ln;
        }
        var np = NewPoly(tr, ms, ent.Layer, pts);
        try { np.Color = ent.Color; np.Linetype = ent.Linetype; np.LineWeight = ent.LineWeight; } catch { }
        if (!ent.IsWriteEnabled) ent.UpgradeOpen();
        ent.Erase();
        foreach (var q in pieces) q.Source = Dwg + np.Handle.ToString();
        return np;
    }

    private static Autodesk.AutoCAD.DatabaseServices.Polyline NewPoly(Transaction tr, BlockTableRecord ms, string layer, List<P2> pts)
    {
        var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
        pl.SetDatabaseDefaults(ms.Database);
        for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, new Point2d(pts[i].X, pts[i].Y), 0, 0, 0);
        pl.Layer = layer;
        ms.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
        return pl;
    }

    private static bool EnsureLayer(Database db, Transaction tr, string name)
    {
        var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (lt.Has(name)) return false;
        CivilUtil.EnsureLayer(db, tr, name, 4);
        return true;
    }

    /// <summary>평면선 레이어 = 원본이 있는 관에 가장 많이 쓰인 레이어(없으면 «DH-수리검토-관로»).</summary>
    private static string PlanLayer(HydroProject p)
        => p.Pipes.Where(q => q.Source.StartsWith(Dwg, StringComparison.Ordinal) && q.Label.Length > 0).GroupBy(q => q.Label).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? FallbackLayer;

    /// <summary>토막들을 끝점끼리 이어 줄(들)로 — 가장 긴 줄이 앞.</summary>
    internal static List<(List<P2> Pts, List<RawPipe> Pieces)> Chains(List<RawPipe> pieces, double tol)
    {
        var left = pieces.Where(q => q.Pts.Count >= 2).ToList();
        var outList = new List<(List<P2>, List<RawPipe>)>();
        bool Near(P2 a, P2 b) => RawPipe.DistPublic(a, b) <= tol;
        while (left.Count > 0)
        {
            var seed = left[0]; left.RemoveAt(0);
            var pts = new List<P2>(seed.Pts); var used = new List<RawPipe> { seed };
            bool grew = true;
            while (grew)
            {
                grew = false;
                for (int i = 0; i < left.Count; i++)
                {
                    var q = left[i];
                    if (Near(q.Pts[0], pts[^1])) pts.AddRange(q.Pts.Skip(1));
                    else if (Near(q.Pts[^1], pts[^1])) pts.AddRange(Enumerable.Reverse(q.Pts).Skip(1));
                    else if (Near(q.Pts[^1], pts[0])) pts.InsertRange(0, q.Pts.Take(q.Pts.Count - 1));
                    else if (Near(q.Pts[0], pts[0])) pts.InsertRange(0, Enumerable.Reverse(q.Pts).Take(q.Pts.Count - 1));
                    else continue;
                    used.Add(q); left.RemoveAt(i); grew = true; break;
                }
            }
            outList.Add((pts, used));
        }
        return outList.OrderByDescending(c => Length(c.Item1)).ToList();
    }

    private static double Length(List<P2> pts) { double l = 0; for (int i = 0; i + 1 < pts.Count; i++) l += RawPipe.DistPublic(pts[i], pts[i + 1]); return l; }

    /// <summary>원래 객체와 같은 방향으로(시작점이 원래 시작점 쪽).</summary>
    private static List<P2> Orient(List<P2> chain, List<P2> cur)
    {
        if (cur.Count < 2 || chain.Count < 2) return chain;
        double keep = RawPipe.DistPublic(chain[0], cur[0]) + RawPipe.DistPublic(chain[^1], cur[^1]);
        double flip = RawPipe.DistPublic(chain[^1], cur[0]) + RawPipe.DistPublic(chain[0], cur[^1]);
        if (flip < keep) { var r = new List<P2>(chain); r.Reverse(); return r; }
        return chain;
    }
}
