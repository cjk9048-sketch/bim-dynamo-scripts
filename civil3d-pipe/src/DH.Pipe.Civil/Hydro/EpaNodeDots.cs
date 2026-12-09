using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1207 «EPANET 연동모드일 때는 예전처럼 캐드 관망도에 절점도 생성되게 하고 절점을 끌어서 움직일 수 있게 예전 EPANET 구현한 거처럼» ·
///   «작도만 캐드고 해석과 그 외의 기능은 EPANET 이» · «노선계획이 들어가고 나면 캐드에서 작업한 EPANET 관련 내용은 동수경사선 자료 외 삭제»]
/// 연동 중 보낸 관망의 절점마다 도면에 절점 기호(블록)를 둔다 — 접합점 = 채운 점 · 배수지 · 탱크 = 네모. 임시 객체다: 연동을 끄면 걷고(Hide) 다시 켜면 새로 그린다.
///   · 맞추기(Sync) = 보내기 끝마다: 없는 절점의 기호는 지우고 · 새 절점은 만들고 · 자리가 다르면 절점 자리로(관망이 기준).
///   · 끌어 옮기기 = 사람이 기호를 옮기면(그립 · MOVE) 한가할 때 DHEPADOCKNODEMOVE 가 «EPANET 에서 그 절점을 옮긴 것»과 같은 길(EpaDockLink.Pull — 받기)로 넣는다:
///     보낸 INP 의 그 절점 좌표만 바꾼 글(MovedInp)을 받은 것처럼 → 붙은 관 끝 · 넣은 값의 자리 지문 · 공급 점 · 펌프 · 밸브 기호가 함께 따라감 · 다시 보냄.
///     못 옮기는 선(잠긴 레이어 …)이면 받기가 알리고, 다음 맞추기가 기호를 절점 자리로 되돌린다.
///   · 기호에는 결과 그림과 같은 꼬리표(XData «N:이름»)를 단다 — 도면에서 고르면 EPANET 에서도 그 절점이 골라진다.
/// </summary>
internal static class EpaNodeDots
{
    internal const string Layer = "DHP-수리검토-절점기호", JuncName = "DH_EPA_NODE", SrcName = "DH_EPA_SOURCE", ResName = "DH_EPA_RESERVOIR", TankName = "DH_EPA_TANK";

    /// <summary>우리 기호 블록(옛 네모 «DH_EPA_SOURCE»도 — 맞추기가 새 기호로 바꿔 그림).</summary>
    private static bool IsOurs(string name) => name == JuncName || name == SrcName || name == ResName || name == TankName;

    /// <summary>
    /// ★[JACK 1207 «노드가 줌인아웃 상관없이 고정되어야 하는데 계속 크기가 바껴 · 과거에 했던 내용»] 기호 크기 = 화면 높이의 일정 비율(예전 EPANET 모드의 NodeRatio 와 같은 값) —
    /// 확대 · 축소해도 화면에서 같은 크기로 보이게 한가할 때 배율만 다시 맞춘다(<see cref="ResizeIfZoomed"/> · 되돌리기 기록에 안 남김).
    /// </summary>
    private const double NodeRatio = 0.0042;
    private static double _drawnView;
    private static readonly List<ObjectId> _ids = new();

    private static double ViewSize()
    {
        if (PipeLog.Headless) return 0;
        try { return Convert.ToDouble(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture); } catch { return 0; }
    }

    /// <summary>기호의 배율(절점 반지름) — 화면이 있으면 화면 높이 기준 · 없으면(시험) 관망 크기 기준.</summary>
    private static double Radius(IReadOnlyList<EpaDockLink.NodeMap> nodes, double view) => view > 0 ? view * NodeRatio : SizeOf(nodes) * 0.3;

    // ★[JACK 1208 «크리티컬 — 관로 개수가 3만 개만 넘어가도 EPANET 연동모드일 때 줌인 줌아웃 등이 너무 버벅여 · 노드 뷰 문제인 것 같은데 · 획기적으로 개선»]
    //   원인(코드): 화면 배율이 12 % 넘게 바뀔 때마다 «모든» 기호(절점 3만 개 = 블록 3만 개)의 배율을 한 트랜잭션에서 고쳤다 — 휠 한 칸마다 객체 3만 개 고치기.
    //   고침: 화면에 들어온 절점만 본다.
    //    · 화면 안의 절점이 ShowLimit(2,500) 넘음 = 멀리서 봄(기호가 점으로 뭉개지는 배율) → 기호 레이어를 통째로 끈다(한 번의 일 · 다시 그릴 것도 3만 개 줄어든다)
    //    · 그 아래 = 가까이 봄 → 레이어를 켜고 «화면 안의 기호만» 배율을 맞춘다(화면 밖은 안 건드림 — 화면에 들어올 때 맞춤)
    //   절점 자리는 칸(200 m) 색인으로 찾는다(Sync 가 채움). 걸린 시간이 50 ms 넘으면 기록에 남긴다(다음에 재 보게).
    private const int ShowLimit = 2500;
    private const double GridCell = 200;
    private static readonly List<(double X, double Y)> _at = new();
    private static readonly List<double> _sc = new();
    private static readonly Dictionary<(int, int), List<int>> _grid = new();
    private static double _seenView, _seenX, _seenY;
    private static bool _layerOff, _toldOff;

    private static void Reindex()
    {
        _grid.Clear();
        for (int i = 0; i < _at.Count; i++)
        {
            var key = ((int)Math.Floor(_at[i].X / GridCell), (int)Math.Floor(_at[i].Y / GridCell));
            if (!_grid.TryGetValue(key, out var l)) _grid[key] = l = new List<int>();
            l.Add(i);
        }
        _seenView = 0;
    }

    /// <summary>화면에 든 기호의 번호들 — limit 를 넘으면 거기서 그만(null = 너무 많음).</summary>
    private static List<int>? InView(double x0, double y0, double x1, double y1, int limit)
    {
        int cx0 = (int)Math.Floor(x0 / GridCell), cx1 = (int)Math.Floor(x1 / GridCell), cy0 = (int)Math.Floor(y0 / GridCell), cy1 = (int)Math.Floor(y1 / GridCell);
        var res = new List<int>();
        // 칸이 아주 많으면(아주 멀리서 봄) 칸을 돌지 않고 절점을 바로 센다
        if ((long)(cx1 - cx0 + 1) * (cy1 - cy0 + 1) > _grid.Count * 2L)
        {
            for (int i = 0; i < _at.Count; i++)
                if (_at[i].X >= x0 && _at[i].X <= x1 && _at[i].Y >= y0 && _at[i].Y <= y1) { res.Add(i); if (res.Count > limit) return null; }
            return res;
        }
        for (int cx = cx0; cx <= cx1; cx++)
            for (int cy = cy0; cy <= cy1; cy++)
            {
                if (!_grid.TryGetValue((cx, cy), out var l)) continue;
                foreach (int i in l)
                    if (i < _at.Count && _at[i].X >= x0 && _at[i].X <= x1 && _at[i].Y >= y0 && _at[i].Y <= y1) { res.Add(i); if (res.Count > limit) return null; }
            }
        return res;
    }

    private static readonly Queue<int> _ring = new();

    /// <summary>도면을 닫음 — 기호 목록 · 색인을 버린다(닫힌 도면의 객체를 건드리지 않게).</summary>
    internal static void Forget() { _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear(); _layerOff = false; _seenView = 0; }

    /// <summary>화면 둘레의 기호를 한 번에 1,500개씩 맞춘다(한가할 때마다 이어서).</summary>
    private static void RingStep(Autodesk.AutoCAD.ApplicationServices.Document doc, double r)
    {
        var db = doc.Database;
        bool was = EpaDockLink.Cutting, undoOff = false;
        EpaDockLink.Cutting = true;
        try
        {
            using var _lock = doc.LockDocument();
            try { db.DisableUndoRecording(true); undoOff = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            using var tr = db.TransactionManager.StartTransaction();
            for (int n = 0; n < 1500 && _ring.Count > 0; n++)
            {
                int i = _ring.Dequeue();
                if (i >= _ids.Count || i >= _sc.Count) continue;
                var id = _ids[i];
                if (id.IsNull || id.IsErased) continue;
                if (tr.GetObject(id, OpenMode.ForRead, false, true) is not BlockReference br || Locked(tr, br)) continue;
                br.UpgradeOpen(); br.ScaleFactors = new Scale3d(r); _sc[i] = r;
            }
            tr.Commit();
        }
        catch (System.Exception ex) { _ring.Clear(); PipeLog.Line("[EPANET 도킹] 절점 기호 둘레 맞추기 — " + ex.Message); }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } EpaDockLink.Cutting = was; }
    }

    /// <summary>기호 레이어를 끄거나 켠다(바뀌었으면 true).</summary>
    private static bool LayerOff(Autodesk.AutoCAD.ApplicationServices.Document doc, Transaction tr, bool off)
    {
        var lt = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
        if (!lt.Has(Layer)) return false;
        var rec = (LayerTableRecord)tr.GetObject(lt[Layer], OpenMode.ForRead);
        if (rec.IsOff == off) return false;
        rec.UpgradeOpen(); rec.IsOff = off;
        return true;
    }

    /// <summary>화면이 바뀌었으면 절점 기호를 화면에 맞춘다(멀리서 = 끔 · 가까이서 = 화면 안의 것만 배율) — 한가할 때 부른다(문서 잠금은 여기서).</summary>
    internal static void ResizeIfZoomed(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        double view = ViewSize();
        if (view <= 0 || _ids.Count == 0) return;
        var db = doc.Database;
        if (_ids[0].Database != db) { _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); return; }
        if (_at.Count != _ids.Count) return;      // 색인이 아직 없음(다음 맞추기가 채움)
        double cx, cy, aspect = 2;
        try
        {
            var ctr = (Point3d)Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("VIEWCTR");
            var w = ctr.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            cx = w.X; cy = w.Y;
            var ss = (Point2d)Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("SCREENSIZE");
            if (ss.Y > 1) aspect = Math.Max(0.2, ss.X / ss.Y);
        }
        catch { return; }
        // 화면이 거의 그대로면 아무것도 안 함(배율 2 % · 가운데가 화면의 2 % 안)
        if (_seenView > 0 && Math.Abs(view / _seenView - 1) < 0.02 && Math.Abs(cx - _seenX) < view * 0.02 && Math.Abs(cy - _seenY) < view * 0.02)
        {
            // ★[JACK 1208 «휠로 뷰 이동 시에도 부드럽게 — 계속 바뀌는 게 순간적으로 보이는 건 없어야»] 화면이 멈춰 있는 동안 화면 둘레(2.5배)의 기호를 조금씩 미리 맞춰 둔다
            //   → 화면을 옮겨 새로 들어오는 기호는 이미 맞는 크기다
            if (_ring.Count > 0 && !_layerOff) RingStep(doc, _seenView * NodeRatio);
            return;
        }
        _ring.Clear();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double hw = view * aspect / 2 * 1.15, hh = view / 2 * 1.15;
        // [검토 1208] 화면이 돌아가 있으면(UCS 를 돌리고 PLAN) 돌린 네모를 감싸는 네모로
        try
        {
            double tw = Convert.ToDouble(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("VIEWTWIST"), CultureInfo.InvariantCulture);
            double ct = Math.Abs(Math.Cos(tw)), st = Math.Abs(Math.Sin(tw));
            (hw, hh) = (hw * ct + hh * st, hw * st + hh * ct);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var inView = _ids.Count <= ShowLimit ? InView(cx - hw, cy - hh, cx + hw, cy + hh, int.MaxValue) : InView(cx - hw, cy - hh, cx + hw, cy + hh, ShowLimit);
        // 켜고 끄는 경계에서 깜박이지 않게: 끌 때는 2,500 넘음 · 다시 켤 때는 2,000 아래
        bool off = inView == null || (_layerOff && inView.Count > ShowLimit * 4 / 5);
        double r = view * NodeRatio;
        int changed = 0; bool layerChanged = false;
        bool was = EpaDockLink.Cutting, undoOff = false;
        EpaDockLink.Cutting = true;      // 우리가 고치는 것 — «사람이 기호를 옮김»으로 보지 않게
        try
        {
            var todo = off || inView == null ? new List<int>() : inView.Where(i => !(Math.Abs(_sc[i] / r - 1) < 0.12)).ToList();
            if (off != _layerOff || todo.Count > 0)
            {
                using var _lock = doc.LockDocument();
                try { db.DisableUndoRecording(true); undoOff = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                using var tr = db.TransactionManager.StartTransaction();
                layerChanged = LayerOff(doc, tr, off);
                foreach (int i in todo)
                {
                    var id = _ids[i];
                    if (id.IsNull || id.IsErased) continue;
                    if (tr.GetObject(id, OpenMode.ForRead, false, true) is not BlockReference br || Locked(tr, br)) continue;
                    br.UpgradeOpen();
                    br.ScaleFactors = new Scale3d(r);
                    _sc[i] = r; changed++;
                }
                tr.Commit();
                _layerOff = off;
                if (layerChanged) { try { doc.Editor.ApplyCurDwgLayerTableChanges(); doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            }
            _seenView = view; _seenX = cx; _seenY = cy; _drawnView = view;
            // 화면 둘레(2.5배 범위)에서 배율이 안 맞는 기호 — 다음 한가할 때부터 조금씩(위 RingStep)
            if (!off)
            {
                var around = InView(cx - hw * 2.5, cy - hh * 2.5, cx + hw * 2.5, cy + hh * 2.5, 15000);
                if (around != null) foreach (int i in around) if (!(Math.Abs(_sc[i] / r - 1) < 0.12)) _ring.Enqueue(i);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 기호 맞추기 — " + ex.Message); _seenView = view; _seenX = cx; _seenY = cy; }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } EpaDockLink.Cutting = was; }
        if (layerChanged && off && !_toldOff) { _toldOff = true; try { EpaDockTools.Tell($"절점 기호 — 화면에 {ShowLimit:N0}개 넘게 들어오면 숨김(확대하면 다시 보임 · 확대 · 축소가 가벼워짐)"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        if (sw.ElapsedMilliseconds >= 50 || layerChanged)
            PipeLog.Line($"[EPANET 도킹] 절점 기호 맞추기 {sw.ElapsedMilliseconds} ms — 절점 {_ids.Count:N0} · 화면 안 {(inView == null ? ShowLimit + " 넘음" : inView.Count.ToString("N0"))} · 고친 기호 {changed:N0}" + (layerChanged ? (off ? " · 레이어 끔" : " · 레이어 켬") : ""));
    }

    /// <summary>우리 절점 기호인가(연 객체).</summary>
    internal static bool IsDot(DBObject? o)
    {
        try { return o is BlockReference br && IsOurs(br.Name); }
        catch { return false; }
    }

    /// <summary>블록 정의(없으면 만듦) — 반지름 1 짜리(배율이 크기): 접합점 = 채운 점 · 배수지 · 탱크 = 네모(한 변 2).</summary>
    private static ObjectId Def(Database db, Transaction tr, string name, ObjectId lay)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (bt.Has(name)) return bt[name];
        bt.UpgradeOpen();
        var btr = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
        var id = bt.Add(btr);
        tr.AddNewlyCreatedDBObject(btr, true);
        // ★[JACK 1207 «배수지도 단순한 네모야. EPANET처럼»] 원본 EPANET 지도의 기호(예전 EPANET 모드와 같은 꼴 · 배율 1 = 절점 반지름 1):
        //   접합점 = 채운 점 / 배수지 = 물(폭 4 · 높이 2 채움) + 위가 트인 통의 벽(물 위로 1 솟음) / 탱크 = 윗판(폭 4 · 높이 2) + 기둥(폭 2 · 높이 2)
        void Put(AcPolyline p) { p.LayerId = lay; p.ColorIndex = 256; btr.AppendEntity(p); tr.AddNewlyCreatedDBObject(p, true); }
        if (name == JuncName)
        {
            var pl = new AcPolyline { Closed = true };
            pl.AddVertexAt(0, new Point2d(-0.5, 0), 1, 1, 1);
            pl.AddVertexAt(1, new Point2d(0.5, 0), 1, 1, 1);
            Put(pl);
        }
        else if (name == TankName)
        {
            var pl = new AcPolyline();
            pl.AddVertexAt(0, new Point2d(0, 2), 0, 4, 4); pl.AddVertexAt(1, new Point2d(0, 0), 0, 2, 2); pl.AddVertexAt(2, new Point2d(0, -2), 0, 0, 0);
            Put(pl);
        }
        else
        {
            var water = new AcPolyline();
            water.AddVertexAt(0, new Point2d(-2, 0), 0, 2, 2); water.AddVertexAt(1, new Point2d(2, 0), 0, 0, 0);
            Put(water);
            var wall = new AcPolyline();
            wall.AddVertexAt(0, new Point2d(-2, 2), 0, 0.25, 0.25); wall.AddVertexAt(1, new Point2d(-2, -1), 0, 0.25, 0.25);
            wall.AddVertexAt(2, new Point2d(2, -1), 0, 0.25, 0.25); wall.AddVertexAt(3, new Point2d(2, 2), 0, 0, 0);
            Put(wall);
        }
        return id;
    }

    private static string TagOf(BlockReference br)
    {
        using var xd = br.GetXDataForApplication(EpaDockLink.XApp);
        if (xd == null) return "";
        foreach (TypedValue tv in xd)
            if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && t.StartsWith("N:", StringComparison.Ordinal)) return t[2..];
        return "";
    }

    private static bool Locked(Transaction tr, Entity e) => tr.GetObject(e.LayerId, OpenMode.ForRead) is LayerTableRecord { IsLocked: true };

    /// <summary>기호 크기의 바탕 = 결과 그림과 같은 규칙(관망 대각선의 1/300 · 0.3 ~ 6 m).</summary>
    private static double SizeOf(IReadOnlyList<EpaDockLink.NodeMap> nodes)
    {
        if (nodes.Count == 0) return 1;
        double x0 = nodes.Min(n => n.X), x1 = nodes.Max(n => n.X), y0 = nodes.Min(n => n.Y), y1 = nodes.Max(n => n.Y);
        double diag = x1 > x0 || y1 > y0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        return Math.Clamp(diag / 300, 0.3, 6);
    }

    /// <summary>
    /// 맞추기 — 보낸 관망(EpaDockLink.Cur)의 절점대로. 돌려줌 = (만든 수 · 옮긴 수 · 지운 수). 잠긴 레이어의 기호는 그대로 둔다.
    /// 열린 명령 안(보내기 끝)에서 부른다 — 우리가 고치는 것이라 지켜보기는 끈 채(Cutting).
    /// </summary>
    /// <param name="keep">사람이 옮겨 아직 안 넣은 기호(손잡이) — 자리를 되돌리지 않는다(검토 1207 H1).</param>
    internal static (int Made, int Moved, int Erased) Sync(Database db, ISet<string>? keep = null)
    {
        var cur = EpaDockLink.Cur;
        if (cur == null) return (0, 0, 0);
        int made = 0, moved = 0, erased = 0;
        bool was = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var have = new Dictionary<string, BlockReference>(StringComparer.Ordinal);
            var extra = new List<BlockReference>();
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass != Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))) continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || !IsOurs(br.Name)) continue;
                string tag = TagOf(br);
                if (tag.Length == 0 || have.ContainsKey(tag)) extra.Add(br); else have[tag] = br;
            }
            if (cur.Nodes.Count == 0 && have.Count == 0 && extra.Count == 0) return (0, 0, 0);
            double view = ViewSize();
            double rad = Radius(cur.Nodes, view);
            _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear();      // [검토 1208] 도중에 예외가 나도 옛 색인이 남지 않게
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, Layer, 7);
            // [검토 1208] 레이어가 꺼진 채 남은 도면(멀리서 본 채 저장 · 연동 끔)이면 켜고 시작 — 화면에 맞추기가 다시 판단한다
            if (tr.GetObject(lay, OpenMode.ForRead) is LayerTableRecord { IsOff: true } lrec) { lrec.UpgradeOpen(); lrec.IsOff = false; }
            _layerOff = false;
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(EpaDockLink.XApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = EpaDockLink.XApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in cur.Nodes)
            {
                live.Add(n.Id);
                string want = n.Kind == "Junction" ? JuncName : n.Kind == "Tank" ? TankName : ResName;
                if (have.TryGetValue(n.Id, out var br) && br.Name != want) { extra.Add(br); have.Remove(n.Id); br = null; }
                if (br == null)
                {
                    if (!ms.IsWriteEnabled) ms.UpgradeOpen();
                    var nb = new BlockReference(new Point3d(n.X, n.Y, 0), Def(db, tr, want, lay)) { ScaleFactors = new Scale3d(rad), LayerId = lay, ColorIndex = 256 };
                    ms.AppendEntity(nb); tr.AddNewlyCreatedDBObject(nb, true);
                    using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, EpaDockLink.XApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, "N:" + n.Id))) nb.XData = rb;
                    _ids.Add(nb.ObjectId); _at.Add((n.X, n.Y)); _sc.Add(rad);
                    made++;
                    continue;
                }
                _ids.Add(br.ObjectId); _at.Add((n.X, n.Y)); _sc.Add(br.ScaleFactors.X);
                // [1208] 배율은 여기서 다 맞추지 않는다 — 화면에 든 것만 한가할 때 맞춤(ResizeIfZoomed · 3만 개를 보낼 때마다 고치지 않게)
                if (keep != null && keep.Contains(br.Handle.ToString())) continue;
                if ((Math.Abs(br.Position.X - n.X) > 1e-6 || Math.Abs(br.Position.Y - n.Y) > 1e-6 || Math.Abs(br.Position.Z) > 1e-6) && !Locked(tr, br))
                {
                    br.UpgradeOpen();
                    br.Position = new Point3d(n.X, n.Y, 0);
                    moved++;
                }
            }
            foreach (var (id, br) in have) if (!live.Contains(id)) extra.Add(br);
            foreach (var br in extra)
            {
                if (br.IsErased || Locked(tr, br)) continue;
                br.UpgradeOpen(); br.Erase(); erased++;
            }
            tr.Commit();
            _drawnView = view;
            Reindex();
        }
        finally { EpaDockLink.Cutting = was; }
        if (made + erased > 0) EpaDockLink.ShapeTouched = true;
        return (made, moved, erased);
    }

    /// <summary>절점 기호를 모두 걷는다(연동 끔 · 잠긴 레이어의 것은 둠). 돌려줌 = 걷은 수.</summary>
    internal static int Hide(Database db)
    {
        int n = 0;
        _layerOff = false; _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear();
        bool was = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass != Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))) continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || !IsOurs(br.Name) || Locked(tr, br)) continue;
                br.UpgradeOpen(); br.Erase(); n++;
            }
            // [검토 1208] 꺼 둔 레이어는 켜 둔다(다음 연동 때 기호가 안 보이는 일이 없게)
            var lt0 = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt0.Has(Layer) && tr.GetObject(lt0[Layer], OpenMode.ForRead) is LayerTableRecord { IsOff: true } lr0) { lr0.UpgradeOpen(); lr0.IsOff = false; }
            tr.Commit();
        }
        finally { EpaDockLink.Cutting = was; }
        return n;
    }

    /// <summary>모형 공간의 절점 기호 수(시험 · 알림).</summary>
    internal static int Count(Database db)
    {
        int n = 0;
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
            if (id.ObjectClass == Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)) && tr.GetObject(id, OpenMode.ForRead) is BlockReference br && IsOurs(br.Name)) n++;
        return n;
    }

    /// <summary>사람이 옮긴 기호 — 보낸 관망의 그 절점 자리와 tol 넘게 다른 것(이름 · 옛 자리 · 새 자리). 같은 이름의 기호가 여럿이면(복사) 첫 것만.</summary>
    /// <param name="only">이 손잡이의 기호만(사람이 옮긴 것 — 검토 1207 M2) · null = 모두.</param>
    internal static List<(string Id, P2 From, P2 To)> Moved(Database db, double tol, ISet<string>? only = null)
    {
        var res = new List<(string, P2, P2)>();
        var cur = EpaDockLink.Cur;
        if (cur == null) return res;
        var at = cur.Nodes.ToDictionary(n => n.Id, n => new P2(n.X, n.Y), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.ObjectClass != Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))) continue;
            if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || !IsOurs(br.Name)) continue;
            if (only != null && !only.Contains(br.Handle.ToString())) continue;
            string tag = TagOf(br);
            if (tag.Length == 0 || !at.TryGetValue(tag, out var was) || !seen.Add(tag)) continue;
            var now = new P2(br.Position.X, br.Position.Y);
            double d = Math.Sqrt((now.X - was.X) * (now.X - was.X) + (now.Y - was.Y) * (now.Y - was.Y));
            if (d > tol) res.Add((tag, was, now));
        }
        return res;
    }

    /// <summary>
    /// ★[JACK 1207 «노드가 찍히는 게 아니라 관로 끝이 선택될 때가 있어서 드래그하면 노드가 또 생겨»] 절점에 붙은 관 끝의 그립을 끈 것 = 그 절점을 끈 것으로 바꾼다:
    /// 끈 관 끝은 절점 자리로 되돌리고 그 절점의 기호를 놓은 자리로 옮겨 «사람이 옮긴 기호»로 적는다 → 절점 옮기기(DHEPADOCKNODEMOVE 의 길)가 붙은 관 끝을 모두 데려간다.
    /// 안 바꾸는 것(평소대로 보냄): 양 끝이 다 바뀜(통째 옮김) · 놓은 자리가 다른 절점이나 다른 관 위(= 다른 곳에 다시 이음) · 잠긴 레이어 · 기호가 없는 절점 · 선 · 폴리선이 아닌 것.
    /// 돌려줌 = 바꾼 수.
    /// </summary>
    internal static int EndDragsToDots(Database db, IReadOnlyCollection<string> handles, IEnumerable<string> allLines)
    {
        var cur = EpaDockLink.Cur;
        if (cur == null || handles.Count == 0) return 0;
        const double tol = 0.011;
        static bool Near(double x, double y, double[] p) => Math.Abs(x - p[0]) <= tol && Math.Abs(y - p[1]) <= tol;
        int n = 0;
        bool was = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            Curve? Open(string h)
            {
                try { return db.TryGetObjectId(new Handle(Convert.ToInt64(h, 16)), out var oid) && !oid.IsErased ? tr.GetObject(oid, OpenMode.ForRead) as Curve : null; }
                catch { return null; }
            }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var dots = new Dictionary<string, BlockReference>(StringComparer.Ordinal);
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass != Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))) continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || !IsOurs(br.Name)) continue;
                string tag = TagOf(br);
                if (tag.Length > 0 && !dots.ContainsKey(tag)) dots[tag] = br;
            }
            List<Curve>? others = null;
            var done = new List<string>();
            foreach (string h in handles)
            {
                // 이 선의 옛 양 끝 = 이 선에서 나온 관(링크)들의 끝 가운데 한 번만 나온 자리
                var ends = new List<double[]>();
                foreach (var l in cur.Links)
                {
                    if (!string.Equals(l.Handle, h, StringComparison.OrdinalIgnoreCase) || l.Pts.Count < 2) continue;
                    foreach (var p in new[] { l.Pts[0], l.Pts[^1] })
                    {
                        int k = ends.FindIndex(q => Near(p[0], p[1], q));
                        if (k >= 0) ends.RemoveAt(k); else ends.Add(p);
                    }
                }
                if (ends.Count != 2) continue;
                var cv = Open(h);
                if (cv == null || cv.Closed || cv is not (Line or AcPolyline) || Locked(tr, cv)) continue;
                Point3d s = cv.StartPoint, e = cv.EndPoint;
                bool s0 = Near(s.X, s.Y, ends[0]), s1 = Near(s.X, s.Y, ends[1]), e0 = Near(e.X, e.Y, ends[0]), e1 = Near(e.X, e.Y, ends[1]);
                bool atStart; double[] old;
                if (s0 && !e0 && !e1) { atStart = false; old = ends[1]; }
                else if (s1 && !e0 && !e1) { atStart = false; old = ends[0]; }
                else if (e0 && !s0 && !s1) { atStart = true; old = ends[1]; }
                else if (e1 && !s0 && !s1) { atStart = true; old = ends[0]; }
                else continue;
                Point3d now = atStart ? s : e;
                var node = cur.Nodes.FirstOrDefault(q => Near(q.X, q.Y, old));
                if (node == null || !dots.TryGetValue(node.Id, out var dot) || Locked(tr, dot)) continue;
                if (cur.Nodes.Any(q => q.Id != node.Id && Math.Abs(q.X - now.X) <= tol && Math.Abs(q.Y - now.Y) <= tol)) continue;      // 다른 절점에 다시 이음
                others ??= allLines.Select(Open).Where(c => c != null).Select(c => c!).ToList();
                // ★[검토 1207 보통 1] 같은 절점에 붙은 관은 «다른 관»이 아님(이웃 관 쪽으로 끈 것 · 겹친 그립을 함께 끈 것도 절점 끌기)
                var same = new HashSet<string>(cur.Links.Where(l => l.Pts.Count >= 2 && (Near(l.Pts[0][0], l.Pts[0][1], old) || Near(l.Pts[^1][0], l.Pts[^1][1], old))).Select(l => l.Handle), StringComparer.OrdinalIgnoreCase);
                bool onLine = false;
                foreach (var oc in others)
                {
                    if (oc.Handle == cv.Handle || same.Contains(oc.Handle.ToString())) continue;
                    try
                    {
                        var cp = oc.GetClosestPointTo(new Point3d(now.X, now.Y, oc.StartPoint.Z), false);
                        if (Math.Abs(cp.X - now.X) <= tol && Math.Abs(cp.Y - now.Y) <= tol) { onLine = true; break; }
                    }
                    catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                if (onLine) continue;      // 다른 관 위에 놓음 = 그 관에 다시 이음
                if (cv is Line ln) { ln.UpgradeOpen(); if (atStart) ln.StartPoint = new Point3d(old[0], old[1], s.Z); else ln.EndPoint = new Point3d(old[0], old[1], e.Z); }
                else if (cv is AcPolyline pl && CivilUtil.ToOcs(pl, new P2(old[0], old[1])) is Point2d tv) { pl.UpgradeOpen(); pl.SetPointAt(atStart ? 0 : pl.NumberOfVertices - 1, tv); }
                else continue;
                dot.UpgradeOpen();
                dot.Position = new Point3d(now.X, now.Y, 0);
                done.Add(dot.Handle.ToString());
                n++;
            }
            tr.Commit();
            foreach (string dh in done) EpaDockLink.DotTouched(dh);      // 넣은 뒤에만(예외로 버려지면 헛알림 없게 — 검토 1207)
        }
        finally { EpaDockLink.Cutting = was; }
        return n;
    }

    /// <summary>
    /// 보낸 INP 글에서 그 절점들의 좌표([COORDINATES])만 바꾼 글 — «EPANET 이 그 절점을 옮겨 내보낸 관망»과 같은 꼴(표식 · 나머지 구역 그대로).
    /// 좌표는 소수 셋째 자리(mm)까지. 못 찾은 절점은 notFound 에.
    /// </summary>
    internal static string MovedInp(string sentInp, IReadOnlyDictionary<string, P2> to, List<string> notFound)
    {
        var inv = CultureInfo.InvariantCulture;
        var left = new HashSet<string>(to.Keys, StringComparer.Ordinal);
        var sb = new StringBuilder(sentInp.Length + 64);
        bool inCoords = false;
        foreach (string raw in sentInp.Replace("\r", "").Split('\n'))
        {
            string t = raw.Trim();
            if (t.StartsWith("[", StringComparison.Ordinal)) inCoords = t.Equals("[COORDINATES]", StringComparison.OrdinalIgnoreCase);
            else if (inCoords && t.Length > 0 && !t.StartsWith(";", StringComparison.Ordinal))
            {
                string id = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0];
                if (to.TryGetValue(id, out var q))
                {
                    sb.Append(id).Append('\t').Append(q.X.ToString("0.###", inv)).Append('\t').Append(q.Y.ToString("0.###", inv)).Append("\r\n");
                    left.Remove(id);
                    continue;
                }
            }
            sb.Append(raw).Append("\r\n");
        }
        notFound.AddRange(left);
        return sb.ToString();
    }

    /// <summary>옮긴 절점을 넣을 «받을 파일»을 쓴다(보낸 INP 곁 · 한 이름) — 돌려줌 = 경로.</summary>
    internal static string WriteMoved(string sentPath, string text)
    {
        string path = Path.Combine(Path.GetDirectoryName(sentPath) ?? Path.GetTempPath(), "수리검토_절점옮김.inp");
        File.WriteAllText(path, text, HydroRunner.InpEncoding());
        return path;
    }
}
