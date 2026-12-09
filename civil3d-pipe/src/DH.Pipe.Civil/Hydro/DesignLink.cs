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
            var after = new List<Action>();      // 되살리기 기록(_cut) 고침은 도면 거래가 커밋된 뒤에만(7차 검토 — 오류로 되감기면 기록만 바뀐 채 남았다)
            // ★[중간 점검 1209] 관 자료 고침(Source · 지문 · Label · ChordKey · DesignErase)을 트랜잭션 안에서 먼저 하고 예외는 아래 catch 가 삼켜, 도면은 되감기는데
            //   Save 는 고친 자료를 저장했다(자료에 없는 핸들 · 비워진 DesignErase → 설계 평면선이 영영 안 지워짐) → 모아 두었다가 Commit 뒤에 적용한다
            var data = new List<Action>();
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
                    string nk = Dwg + ent.Handle.ToString();
                    data.Add(() => { foreach (var q in g) q.Source = nk; });
                    n++;
                }
                else if (revived) n++;
                var chains = Chains(g.ToList(), tol);
                var cur = HydroOps.EntityPts(tr, ent);
                var first = Ring(Orient(chains[0].Pts, cur), cur, tol);
                // ★[검토 1205 · 재검토 신1] 관 줄과 지금 선이 서로의 위를 차례대로 지나고 양 끝이 같으면 모양은 그대로(분기로 나뉜 자리 · 호를 나눈 점만 다름) →
                //   선을 덮어쓰지 않는다(호를 꺾은선으로 펴지 않게). 양방향으로 봐야 꺾인 점을 지우거나 옮긴 것을 놓치지 않는다.
                //   0.66 에서 이어받은 «현을 따르는» 토막(ChordKey)은 선의 꼭짓점 줄과도 견준다(호를 현으로 펴지 않게).
                bool chord = chains[0].Pieces.Any(q => q.Props.ContainsKey(HydroOps.ChordKey));
                bool same = HydroOps.SigOf(first) == HydroOps.SigOf(cur) || SameShape(first, cur, tol)
                    || chord && SameShape(first, HydroOps.VertexPts(tr, ent), tol);
                if (!same)
                {
                    // 현을 따르는 토막은 옮긴 꼭짓점만 고치고 호는 그대로(4차 검토 낮음 — 자동 보정으로 끝만 옮긴 0.66 호 관을 펴지 않게) · 안 되면 모양을 다시 씀
                    if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline bp && Restore(tr, bp, first, tol, after)) n++;      // 잘라 내기 전 모양으로 돌아옴(되돌리기) = 그 선 그대로
                    else if (chord && ent is Autodesk.AutoCAD.DatabaseServices.Polyline cp && MoveVertices(cp, first, tol, Math.Max(tol, p.Options.Gap))) n++;
                    // 줄이 지금 선 위의 한 구간(EPANET 에서 한쪽 토막 · 고리 반쪽을 지움) = 그 구간만 잘라 남김 — 호 · 핸들 그대로(5차 검토 — 다시 쓰면 호가 꺾은선이 됐다)
                    else if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline tp && (Follows(first, cur, tol) || Follows(Enumerable.Reverse(first).ToList(), cur, tol)) && TrimTo(tp, first, tol, after)) n++;
                    else
                    {
                        ent = SetShape(tr, ms, ent, first, g.ToList(), tol); n++;
                        var c0 = chains[0].Pieces;
                        data.Add(() => { foreach (var q in c0) q.Props.Remove(HydroOps.ChordKey); });
                    }
                }
                string key = Dwg + ent.Handle.ToString(), sig = HydroOps.EntitySig(tr, ent), lay0 = ent.Layer;
                var p0 = chains[0].Pieces;
                data.Add(() => { foreach (var q in p0) { q.Source = key; q.Props[HydroOps.SigKey] = sig; q.Label = lay0; } });
                present.Add(key);
                // 끊긴 나머지 줄 = 같은 레이어의 새 폴리선
                foreach (var c in chains.Skip(1))
                {
                    var e2 = NewPoly(tr, ms, ent.Layer, c.Pts);
                    string k2 = Dwg + e2.Handle.ToString(), s2 = HydroOps.EntitySig(tr, e2), l2 = e2.Layer;
                    data.Add(() => { foreach (var q in c.Pieces) { q.Source = k2; q.Props[HydroOps.SigKey] = s2; q.Props.Remove(HydroOps.ChordKey); q.Label = l2; } });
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
                    string k3 = Dwg + e.Handle.ToString(), s3 = HydroOps.EntitySig(tr, e);
                    data.Add(() => { q.Source = k3; q.Label = lay; q.Props[HydroOps.SigKey] = s3; });
                    present.Add(k3);
                    n++;
                }
            }
            // ── 3) EPANET 에서 «지운» 관(지우기 명령이 적어 둔 것)의 원본 — 그 사이 되돌리기로 토막이 돌아왔으면 안 지운다
            foreach (string key in p.DesignErase.ToList())
            {
                data.Add(() => p.DesignErase.Remove(key));
                if (present.Contains(key)) continue;
                ObjectId id = ObjectId.Null;
                try { id = CivilUtil.FromHandle(db, key[Dwg.Length..]); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                if (id.IsNull || id.IsErased) continue;
                if (tr.GetObject(id, OpenMode.ForWrite) is Entity e) { e.Erase(); n++; }
            }
            tr.Commit();
            foreach (var a in data) a();
            foreach (var a in after) a();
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
        try { id = CivilUtil.FromHandle(db, key[Dwg.Length..]); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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

    /// <summary>
    /// 두 꺾은선이 같은 모양인가 — 양 끝이 같고(tol) 서로의 점이 차례대로 상대 선 위(tol)에 있다(꼭짓점 수 · 호를 나눈 점 · 분기로 나뉜 자리만 다른 것).
    /// ★[재검토 1205 신1] 한 방향만 보면 꺾인 점을 지운 관(점이 모두 선 위)을 «같음»으로 봐 설계 평면선에 안 갔다.
    /// </summary>
    internal static bool SameShape(List<P2> a, List<P2> b, double tol)
    {
        if (a.Count < 2 || b.Count < 2) return false;
        if (RawPipe.DistPublic(a[0], b[0]) > tol || RawPipe.DistPublic(a[^1], b[^1]) > tol) return false;
        return Follows(a, b, tol) && Follows(b, a, tol);
    }

    /// <summary>
    /// 둘 다 닫힌 줄이면 관 줄을 지금 선의 시점에서 시작하게 돌리고 방향도 맞춘다 — 닫힌 선은 Orient 가 늘 비겨 못 맞춘다.
    /// ★[재검토 1205 보통 4] 환상관에 가지를 둘 넘게 붙이면 토막 차례가 바뀌어 줄이 다른 점에서 시작 → 거짓 «다름»으로 선을 다시 써 닫힘이 풀리고 호가 꺾은선이 됐다.
    /// </summary>
    private static List<P2> Ring(List<P2> f, List<P2> c, double tol)
    {
        bool fc = f.Count > 3 && RawPipe.DistPublic(f[0], f[^1]) <= tol, cc = c.Count > 3 && RawPipe.DistPublic(c[0], c[^1]) <= tol;
        if (!fc || !cc) return f;
        int k = 0;
        for (int i = 1; i < f.Count - 1; i++) if (RawPipe.DistPublic(f[i], c[0]) < RawPipe.DistPublic(f[k], c[0])) k = i;
        if (RawPipe.DistPublic(f[k], c[0]) > tol) return f;
        var r = f.Skip(k).Take(f.Count - 1 - k).Concat(f.Take(k + 1)).ToList();      // f_k … f_(n−1), f_0 … f_k
        // 방향 = 넓이 부호(돌아가는 방향)로 — 두 번째 점끼리 거리로 고르면 현을 따르는 줄(꼭짓점 · 현)과 호를 잘게 나눈 선에서 틀렸다(4차 검토 보통)
        double ar = Area(r), ac = Area(c), lim = tol * Math.Max(Length(r), Length(c));      // 기준 = 오차범위 × 둘레(큰 좌표의 계산 잡음에 안 흔들리게 — 5차 검토 낮음)
        if (Math.Abs(ar) > lim && Math.Abs(ac) > lim) { if (Math.Sign(ar) != Math.Sign(ac)) r.Reverse(); return r; }
        if (SameShape(r, c, tol)) return r;
        var rv = Enumerable.Reverse(r).ToList();
        return SameShape(rv, c, tol) ? rv : (RawPipe.DistPublic(r[1], c[1]) <= RawPipe.DistPublic(rv[1], c[1]) ? r : rv);
    }

    /// <summary>닫힌 줄의 넓이(부호 있음 — 반시계 +) · 첫 점을 원점으로 옮겨 셈(TM 좌표의 큰 수끼리 빼는 잡음을 줄임).</summary>
    private static double Area(List<P2> q)
    {
        double s = 0, ox = q[0].X, oy = q[0].Y;
        for (int i = 0; i + 1 < q.Count; i++) s += (q[i].X - ox) * (q[i + 1].Y - oy) - (q[i + 1].X - ox) * (q[i].Y - oy);
        return s / 2;
    }

    /// <summary>
    /// 구간만 잘라 남기기 전의 선(꼭짓점 · 볼록 · 닫힘) — 도면 · 핸들마다 최근 몇 개. 관 줄이 그 모양으로 돌아오면(EPANET 모드 되돌리기 · Ctrl+Z) 그대로 되살린다.
    /// ★[6차 검토 1205 보통] 되돌리기는 자료만 되돌린 뒤 모양을 다시 써서 호가 잘게 나눈 꺾은선이 됐다.
    /// </summary>
    private static readonly Dictionary<(IntPtr Db, string H), List<(List<(Point2d V, double B)> Verts, bool Closed)>> _cut = new();

    private static (IntPtr, string) CutKey(Autodesk.AutoCAD.DatabaseServices.Polyline pl) => (pl.Database.UnmanagedObject, pl.Handle.ToString());

    /// <summary>도면을 닫을 때 그 도면의 되살리기 기록을 버린다(같은 자리를 다른 도면이 다시 쓸 수 있음 — 7차 검토).</summary>
    internal static void Forget(IntPtr db) { foreach (var k in _cut.Keys.Where(k => k.Db == db).ToList()) _cut.Remove(k); }

    /// <summary>관 줄이 잘라 내기 전의 모양과 같으면 그 선(호 · 닫힘 포함)을 제자리에 되살린다.</summary>
    private static bool Restore(Transaction tr, Autodesk.AutoCAD.DatabaseServices.Polyline pl, List<P2> pts, double tol, List<Action> after)
    {
        if (!_cut.TryGetValue(CutKey(pl), out var list)) return false;
        for (int k = list.Count - 1; k >= 0; k--)
        {
            var (verts, closed) = list[k];
            List<P2> op;
            try
            {
                using var tmp = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                tmp.Normal = pl.Normal; tmp.Elevation = pl.Elevation;
                for (int i = 0; i < verts.Count; i++) tmp.AddVertexAt(i, verts[i].V, verts[i].B, 0, 0);
                tmp.Closed = closed;
                op = HydroOps.EntityPts(tr, tmp);
            }
            catch { continue; }
            var r = Ring(pts, op, tol);
            if (!SameShape(r, op, tol) && !SameShape(Enumerable.Reverse(r).ToList(), op, tol)) continue;
            if (!pl.IsWriteEnabled) pl.UpgradeOpen();
            if (pl.Closed) pl.Closed = false;
            while (pl.NumberOfVertices > verts.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
            for (int i = 0; i < verts.Count; i++)
            {
                if (i < pl.NumberOfVertices) { pl.SetPointAt(i, verts[i].V); pl.SetBulgeAt(i, verts[i].B); }
                else pl.AddVertexAt(i, verts[i].V, verts[i].B, 0, 0);
            }
            if (closed) pl.Closed = true;
            int from = k;
            after.Add(() => { if (from < list.Count) list.RemoveRange(from, list.Count - from); });
            return true;
        }
        return false;
    }

    /// <summary>
    /// 폴리선을 줄(pts — 그 선 위의 한 구간)의 양 끝에서 잘라 그 구간만 남긴다 — 그 조각의 꼭짓점 · 볼록(호)을 제자리에 옮겨 써 핸들 · 확장 자료가 그대로.
    /// 닫힌 선은 구간 끝이 시점에 닿을 때만 시작 매개변수도 넣어 자른다(받기 ③과 같은 규칙).
    /// 맞는 조각(가운데 점 · 모든 꼭짓점이 줄 위 · 길이가 같음)이 없거나 자르다 오류가 나면 false(선은 안 건드림 — 6차 검토 낮음).
    /// </summary>
    private static bool TrimTo(Autodesk.AutoCAD.DatabaseServices.Polyline pl, List<P2> pts, double tol, List<Action> after)
    {
        if (pts.Count < 2 || RawPipe.DistPublic(pts[0], pts[^1]) <= tol) return false;
        Autodesk.AutoCAD.DatabaseServices.Polyline? pick = null;
        DBObjectCollection? parts = null;
        double near = Math.Max(tol, 0.005);
        double OnChain(Point3d q) { double md = double.MaxValue; for (int i = 0; i + 1 < pts.Count; i++) md = Math.Min(md, SegDist(pts[i], pts[i + 1], new P2(q.X, q.Y))); return md; }
        try
        {
            double z = pl.StartPoint.Z;
            var prms = new List<double>();
            bool atStart = false;
            foreach (var q in new[] { pts[0], pts[^1] })
            {
                var on = pl.GetClosestPointTo(new Point3d(q.X, q.Y, z), false);
                if (RawPipe.DistPublic(new P2(on.X, on.Y), q) > tol) return false;
                double prm = pl.GetParameterAtPoint(on);
                if (prm > pl.StartParam + 1e-9 && prm < pl.EndParam - 1e-9) { if (!prms.Any(x => Math.Abs(x - prm) < 1e-9)) prms.Add(prm); }
                else atStart = true;
            }
            if (prms.Count == 0) return false;
            prms.Sort();
            if (pl.Closed && atStart) prms.Insert(0, pl.StartParam);
            parts = pl.GetSplitCurves(new DoubleCollection(prms.ToArray()));
            double want = Length(pts);
            foreach (DBObject o in parts)
            {
                if (pick == null && o is Autodesk.AutoCAD.DatabaseServices.Polyline c)
                {
                    double len = c.GetDistanceAtParameter(c.EndParam);
                    bool ok = OnChain(c.GetPointAtDist(len / 2)) <= near && Math.Abs(len - want) <= Math.Max(10 * tol, 0.002 * want);
                    // 조각의 모든 꼭짓점도 줄 위 — 꺾인 점 지우기와 끝 자르기가 한꺼번에 오면 꺾인 점이 남은 조각을 고를 수 있었다(6차 검토 낮음)
                    for (int i = 0; ok && i < c.NumberOfVertices; i++) ok = OnChain(c.GetPoint3dAt(i)) <= near;
                    if (ok) pick = c;
                }
            }
        }
        catch (System.Exception ex) { pick = null; PipeLog.Line("[수리검토] 평면선 구간 남기기 — " + ex.Message + " → 모양을 다시 씀"); }
        finally { if (parts != null) foreach (DBObject o in parts) if (!ReferenceEquals(o, pick)) o.Dispose(); }      // 고르지 않은 조각은 오류가 나도 모두 버림(7차 검토)
        if (pick == null) return false;
        // 되살릴 수 있게 자르기 전의 선을 적어 둔다
        var key = CutKey(pl);
        var snap = (Enumerable.Range(0, pl.NumberOfVertices).Select(i => (pl.GetPoint2dAt(i), pl.GetBulgeAt(i))).ToList(), pl.Closed);
        after.Add(() =>
        {
            if (!_cut.TryGetValue(key, out var hist)) _cut[key] = hist = new();
            hist.Add(snap);
            if (hist.Count > 8) hist.RemoveAt(0);
        });
        int m = pick.NumberOfVertices;
        if (!pl.IsWriteEnabled) pl.UpgradeOpen();
        if (pl.Closed) pl.Closed = false;
        while (pl.NumberOfVertices > m) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
        for (int i = 0; i < m; i++)
        {
            var v = pick.GetPoint2dAt(i); double bu = pick.GetBulgeAt(i);
            if (i < pl.NumberOfVertices) { pl.SetPointAt(i, v); pl.SetBulgeAt(i, bu); }
            else pl.AddVertexAt(i, v, bu, 0, 0);
        }
        pick.Dispose();
        return true;
    }

    /// <summary>
    /// 현을 따르는 줄(0.66 에서 이어받은 토막 — 꼭짓점 · 현 위의 나뉜 점)로 폴리선의 꼭짓점만 옮긴다 — 볼록(호)은 그대로.
    /// 현 위의 나뉜 점(앞뒤 점과 한 줄)을 빼고 꼭짓점 수가 같을 때만 · 멀리 옮긴 꼭짓점의 앞뒤 토막은 곧게(받기와 같은 10 % 규칙). 못 하면 false(모양을 다시 씀).
    /// </summary>
    private static bool MoveVertices(Autodesk.AutoCAD.DatabaseServices.Polyline pl, List<P2> pts, double tol, double gap)
    {
        var v = new List<P2>(pts);
        for (int i = v.Count - 2; i >= 1; i--) if (SegDist(v[i - 1], v[i + 1], v[i]) <= tol) v.RemoveAt(i);
        bool ring = v.Count > 3 && RawPipe.DistPublic(v[0], v[^1]) <= tol;
        if (ring) v.RemoveAt(v.Count - 1);
        int nv = pl.NumberOfVertices;
        if (ring != pl.Closed || v.Count != nv) return false;
        var o = v.Select(q => CivilUtil.ToOcs(pl, q)).ToList();
        if (o.Any(q => q == null)) return false;
        var old = Enumerable.Range(0, nv).Select(i => { var q = pl.GetPoint3dAt(i); return new P2(q.X, q.Y); }).ToList();
        if (Enumerable.Range(0, nv).Any(i => RawPipe.DistPublic(old[i], v[i]) > gap)) return false;      // 보정범위보다 멀리 옮긴 꼭짓점 = 차례가 어긋났거나 크게 바뀜 → 다시 씀(5차 검토 — «절반» 규칙은 양 끝을 보정한 두 점 호 관을 막았다)
        for (int i = 0; i < nv; i++)      // 옮긴 꼭짓점이 다른 꼭짓점 자리에 있음 = 차례가 밀림(짧은 토막의 닫힌 선) → 다시 씀(6차 검토 낮음)
            if (RawPipe.DistPublic(old[i], v[i]) > tol && Enumerable.Range(0, nv).Any(j => j != i && RawPipe.DistPublic(old[j], v[i]) <= tol)) return false;
        if (!pl.IsWriteEnabled) pl.UpgradeOpen();
        for (int i = 0; i < nv; i++)
        {
            double d = RawPipe.DistPublic(old[i], v[i]);
            if (d <= tol) continue;
            foreach (int sg in new[] { i - 1, i })
            {
                if ((sg < 0 || sg >= nv - 1) && !pl.Closed) continue;
                int s0 = (sg + nv) % nv;
                if (d > 0.1 * RawPipe.DistPublic(old[s0], old[(s0 + 1) % nv])) pl.SetBulgeAt(s0, 0);
            }
            pl.SetPointAt(i, o[i]!.Value);
        }
        return true;
    }

    /// <summary>a 의 점이 차례대로 b 위(tol)에 있는가 — b 의 토막을 앞으로만 나아가며 찾는다.</summary>
    private static bool Follows(List<P2> a, List<P2> b, double tol)
    {
        int j = 0;
        foreach (var q in a)
        {
            while (j < b.Count - 1 && SegDist(b[j], b[j + 1], q) > tol) j++;
            if (j >= b.Count - 1) return false;
        }
        return true;
    }

    private static double SegDist(P2 a, P2 b, P2 q)
    {
        double vx = b.X - a.X, vy = b.Y - a.Y, l2 = vx * vx + vy * vy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * vx + (q.Y - a.Y) * vy) / l2, 0, 1);
        return RawPipe.DistPublic(new P2(a.X + vx * t, a.Y + vy * t), q);
    }

    /// <summary>원본 모양을 바꾼다 — 폴리선은 꼭짓점을 고치고 · 선은 두 점이면 끝점만 · 그 밖은 같은 레이어의 새 폴리선으로 갈음(토막의 연결도 새 객체로).</summary>
    private static Entity SetShape(Transaction tr, BlockTableRecord ms, Entity ent, List<P2> pts, List<RawPipe> pieces, double tol)
    {
        // ★[검토 1205 높음 · 재검토 신4] 꼭짓점은 폴리선 좌표계(OCS)로 바꿔 쓴다 — 거울 복사한 폴리선(법선 −Z)도 제자리에서(갈음하면 핸들 · 확장 자료 · OD 를 잃음)
        if (ent is Autodesk.AutoCAD.DatabaseServices.Polyline pl && pts.All(q => CivilUtil.ToOcs(pl, q) != null))
        {
            if (!pl.IsWriteEnabled) pl.UpgradeOpen();
            // 닫힌 줄이면 겹친 끝점을 빼고 닫힌 선으로(4차 검토 의견 — 열고 끝을 겹쳐 쓰던 것) · 열린 선이라도 — 고리 반쪽을 지운 뒤 되돌리면 다시 닫힘(5차 검토)
            bool ring = pts.Count > 3 && RawPipe.DistPublic(pts[0], pts[^1]) <= tol;
            if (ring) pts = pts.Take(pts.Count - 1).ToList();
            while (pl.NumberOfVertices > pts.Count) pl.RemoveVertexAt(pl.NumberOfVertices - 1);
            for (int i = 0; i < pts.Count; i++)
            {
                var v = CivilUtil.ToOcs(pl, pts[i])!.Value;
                if (i < pl.NumberOfVertices) { pl.SetPointAt(i, v); pl.SetBulgeAt(i, 0); }
                else pl.AddVertexAt(i, v, 0, 0, 0);
            }
            if (pl.Closed != ring) pl.Closed = ring;
            return pl;
        }
        if (ent is Line ln && pts.Count == 2)
        {
            if (!ln.IsWriteEnabled) ln.UpgradeOpen();
            ln.StartPoint = new Point3d(pts[0].X, pts[0].Y, ln.StartPoint.Z); ln.EndPoint = new Point3d(pts[1].X, pts[1].Y, ln.EndPoint.Z);
            return ln;
        }
        var np = NewPoly(tr, ms, ent.Layer, pts);
        try { np.Color = ent.Color; np.Linetype = ent.Linetype; np.LineWeight = ent.LineWeight; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (!ent.IsWriteEnabled) ent.UpgradeOpen();
        ent.Erase();
        // ★[중간 점검 1209] 토막의 연결(Source)은 여기서 안 바꾼다 — 부르는 Push 가 Commit 뒤에 모든 토막을 이 객체 · 나머지 줄의 새 객체로 적는다(전: 되감겨도 여기 고침이 남음)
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
        => p.Pipes.Where(q => q.Source.StartsWith(Dwg, StringComparison.Ordinal) && q.Label.Length > 0 && !q.Props.ContainsKey(EpaDockLink.TouchKey)).GroupBy(q => q.Label).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? FallbackLayer;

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
