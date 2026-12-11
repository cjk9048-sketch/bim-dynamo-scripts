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
    private const int NowLimit = 400;
    private static DateTime _movedAt;
    private static System.Windows.Threading.DispatcherTimer? _ringTimer;
    /// <summary>줄에 남은 기호를 마우스를 안 움직여도 이어서 맞추는 박자(40 ms) — 줄이 비거나 명령이 돌면 쉰다.</summary>
    private static void RingTimer(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (_ringTimer != null) { if (!_ringTimer.IsEnabled && _ring.Count > 0) _ringTimer.Start(); return; }
        _ringTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        _ringTimer.Tick += (_, _) =>
        {
            try
            {
                var d = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;
                if (_ring.Count == 0 || d == null || _ids.Count == 0 || _ids[0].Database != d.Database || _layerOff) { _ringTimer!.Stop(); return; }
                if ((DateTime.UtcNow - _movedAt).TotalSeconds < 0.3) return;
                if (Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("CMDACTIVE"), CultureInfo.InvariantCulture) != 0) return;      // 명령 중에는 도면을 안 고친다
                if (Math.Abs(ViewSize() / Math.Max(_seenView, 1e-9) - 1) > 0.02) return;      // 화면이 다시 움직였다 — 다음 맞추기가 줄을 새로 세운다
                RingStep(d, _seenView * NodeRatio);
            }
            catch (System.Exception ex) { _ringTimer!.Stop(); PipeLog.Line("[EPANET 도킹] 절점 기호 박자 — " + ex.Message); }
        };
        if (_ring.Count > 0) _ringTimer.Start();
    }

    /// <summary>도면을 닫음 — 기호 목록 · 색인을 버린다(닫힌 도면의 객체를 건드리지 않게).</summary>
    internal static void Forget() { _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear(); _layerOff = false; _seenView = 0; _fx.Clear(); _fxAll = 0; _fixView = 0; _fixHw = 0; _fixHh = 0; _tag.Clear(); _want.Clear(); _synced = false; lock (_check) _check.Clear(); }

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
            // [JACK 1210 · 독립 검토 2] 한 번에 8 ms 까지만(전: 1,500개 — 수십 ms 씩 잇달아 걸려 줌 뒤에 끊겼다)
            var budget = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; _ring.Count > 0 && (n % 40 != 0 || budget.ElapsedMilliseconds < 8); n++)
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

    // ───────────────────────────────────────────────────────── 화면 크기 고정 그리기
    // ★[JACK 1210 «줌인 아웃 때 절점 크기가 변하는 데 시간이 너무 오래 걸려 · 부드럽게 즉각적으로 되게 시스템 구조를 바꿔 줘 · 객체의 크기를 줌과 상관없이 고정시키는 기능은 없나»]
    //   전: 줌이 바뀔 때마다 기호(블록)의 배율을 «도면에서» 고쳤다(잠금 · 트랜잭션 · 수천 개 — 늦게 따라옴).
    //   지금: 기호를 그리는 일만 가로챈다(DrawableOverrule) — 캐드가 화면을 그릴 때 «그 순간의 화면 배율»로 기호를 그린다(뷰에 따라 다시 그리는 그림).
    //   도면 객체는 한 글자도 안 고친다 → 줌과 함께 곧바로 같은 크기. 기호(블록 · 손잡이 · 끌어 옮기기 · 고르기 · OD)는 그대로.
    //   못 걸면(예외) 전의 방식(ResizeIfZoomed)으로 돌아간다. 끄기 = 설정 글 «EpaDotFixed» = "0".
    private sealed class DotDraw : Autodesk.AutoCAD.GraphicsInterface.DrawableOverrule
    {
        public override bool IsApplicable(Autodesk.AutoCAD.Runtime.RXObject o)
        {
            try { return o is BlockReference br && Kind(br.BlockTableRecord) != 0; } catch { return false; }
        }
        public override int SetAttributes(Autodesk.AutoCAD.GraphicsInterface.Drawable d, Autodesk.AutoCAD.GraphicsInterface.DrawableTraits t)
            => base.SetAttributes(d, t) | (int)Autodesk.AutoCAD.GraphicsInterface.DrawableAttributes.ViewDependentViewportDraw;
        // 세계 그림은 안 그린다(거짓) → 화면마다 ViewportDraw 가 불린다
        public override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.Drawable d, Autodesk.AutoCAD.GraphicsInterface.WorldDraw wd) => false;
        public override void ViewportDraw(Autodesk.AutoCAD.GraphicsInterface.Drawable d, Autodesk.AutoCAD.GraphicsInterface.ViewportDraw vd)
        {
            try
            {
                if (d is not BlockReference br) return;
                int kind = Kind(br.BlockTableRecord);
                var p = br.Position;
                var px = vd.Viewport.GetNumPixelsInUnitSquare(p);      // 그 자리에서 도면 1 단위 = 몇 화소
                double perUnit = Math.Max(Math.Abs(px.X), Math.Abs(px.Y));
                if (!(perUnit > 1e-12)) return;
                double r = DotPx / perUnit;                              // 화면에서 늘 DotPx 화소
                var g = vd.Geometry;
                vd.SubEntityTraits.FillType = Autodesk.AutoCAD.GraphicsInterface.FillType.FillAlways;
                if (kind == 1) g.Circle(p, r, Vector3d.ZAxis);
                else
                {
                    // 배수지 · 탱크 = 채운 네모(폭 4r · 높이 2r) + 테
                    double w = r * 2, h = r;
                    var pts = new Point3dCollection { new(p.X - w, p.Y - h, p.Z), new(p.X + w, p.Y - h, p.Z), new(p.X + w, p.Y + h, p.Z), new(p.X - w, p.Y + h, p.Z) };
                    g.Polygon(pts);
                    if (kind == 3)
                    {
                        vd.SubEntityTraits.FillType = Autodesk.AutoCAD.GraphicsInterface.FillType.FillNever;
                        g.Polygon(new Point3dCollection { new(p.X - w / 2, p.Y - h * 3, p.Z), new(p.X + w / 2, p.Y - h * 3, p.Z), new(p.X + w / 2, p.Y - h, p.Z), new(p.X - w / 2, p.Y - h, p.Z) });
                    }
                }
            }
            catch (System.Exception ex) { if (_drawFail++ < 3) PipeLog.Line("[EPANET 도킹] 절점 기호 그리기 — " + ex.Message); }
        }
    }
    // ★[JACK 1210 «이건 관로도 마찬가지야»] 연동 중 관(도면 선)의 굵기 = EPANET 지도 설정의 관 크기 — 그리는 순간에 선가중치만 바꿔 그린다(도면 객체는 그대로 · 화면 굵기는 줌과 무관)
    private sealed class LinkDraw : Autodesk.AutoCAD.GraphicsInterface.DrawableOverrule
    {
        public override bool IsApplicable(Autodesk.AutoCAD.Runtime.RXObject o)
        {
            try { return _linkLw != LineWeight.ByLayer && o is Curve cv && EpaDockLink.IsSrc(cv.Handle.ToString()); } catch { return false; }
        }
        public override int SetAttributes(Autodesk.AutoCAD.GraphicsInterface.Drawable d, Autodesk.AutoCAD.GraphicsInterface.DrawableTraits t)
        {
            int r = base.SetAttributes(d, t);
            try { t.LineWeight = _linkLw; } catch (System.Exception ex) { if (_drawFail++ < 3) PipeLog.Line("[EPANET 도킹] 관 굵기 — " + ex.Message); }
            return r;
        }
    }
    private static LinkDraw? _linkDraw;
    private static LineWeight _linkLw = LineWeight.ByLayer;
    /// <summary>EPANET 지도 설정의 관 크기(처음 값 1 = 도면 그대로) → 선가중치.</summary>
    internal static void SetLinkSize(int epanetSize)
    {
        var lw = epanetSize switch { <= 1 => LineWeight.ByLayer, 2 => LineWeight.LineWeight030, 3 => LineWeight.LineWeight050, 4 => LineWeight.LineWeight070, 5 => LineWeight.LineWeight090, 6 => LineWeight.LineWeight120, 7 => LineWeight.LineWeight158, _ => LineWeight.LineWeight211 };
        if (lw == _linkLw) return;
        _linkLw = lw;
        PipeLog.Line($"[EPANET 도킹] 관 굵기 — EPANET {epanetSize}");
        if (_draw == null) return;
        try
        {
            if (lw != LineWeight.ByLayer && Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("LWDISPLAY")) == 0)
            {
                _lwWas ??= Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("LWDISPLAY");
                Autodesk.AutoCAD.ApplicationServices.Core.Application.SetSystemVariable("LWDISPLAY", 1);      // 선가중치 보기를 켜야 굵기가 보인다
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _regen = true;
    }
    private static double DotPx = 4.5;
    /// <summary>EPANET 지도 설정의 절점 크기(처음 값 3) → 화면 화소(3 = 4.5 · 전과 같은 크기). 바뀌면 화면을 다시 그린다.</summary>
    internal static void SetSize(int epanetSize)
    {
        double px = Math.Clamp(epanetSize, 1, 20) * 1.5;
        if (Math.Abs(px - DotPx) < 1e-9) return;
        DotPx = px;
        PipeLog.Line($"[EPANET 도킹] 절점 기호 크기 — EPANET {epanetSize} → {px:0.#} 화소");
        _regen = true;
    }
    private static int _drawFail;
    private static bool _regen;
    private static object? _lwWas;      // 켜기 전의 «선가중치 보기»(LWDISPLAY) — 연동을 끌 때 되돌림
    private static DotDraw? _draw;
    private static ObjectId _jId, _rId, _tId, _sId;
    /// <summary>우리 기호 블록인가 — 1 = 접합점 · 2 = 배수지(옛 네모 포함) · 3 = 탱크 · 0 = 아님.</summary>
    private static int Kind(ObjectId btr) => btr.IsNull ? 0 : btr == _jId ? 1 : btr == _rId || btr == _sId ? 2 : btr == _tId ? 3 : 0;
    /// <summary>화면 크기 고정 그리기가 켜져 있는가.</summary>
    internal static bool Fixed => _draw != null;

    /// <summary>연동을 켤 때 — 기호 그리기를 가로챈다(이미 걸려 있으면 그대로).</summary>
    internal static void FixedOn()
    {
        if (_draw != null || PipeLog.Headless) return;
        try
        {
            if (PipeSettings.LoadText("EpaDotFixed", "1") == "0") return;
            var ov = new DotDraw();
            ov.SetCustomFilter();
            Autodesk.AutoCAD.Runtime.Overrule.AddOverrule(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)), ov, false);
            Autodesk.AutoCAD.Runtime.Overrule.Overruling = true;
            _draw = ov;
            var lv = new LinkDraw();
            lv.SetCustomFilter();
            Autodesk.AutoCAD.Runtime.Overrule.AddOverrule(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Curve)), lv, false);
            _linkDraw = lv;
            PipeLog.Line("[EPANET 도킹] 절점 기호 — 화면 크기 고정 그리기 켬");
        }
        catch (System.Exception ex) { _draw = null; PipeLog.Line("[EPANET 도킹] 절점 기호 — 화면 크기 고정 그리기 못 켬(전의 방식으로): " + ex.Message); }
    }
    /// <summary>연동을 끌 때 — 가로채기를 푼다.</summary>
    internal static void FixedOff()
    {
        if (_draw == null) return;
        try { Autodesk.AutoCAD.Runtime.Overrule.RemoveOverrule(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference)), _draw); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _draw = null;
        try { if (_lwWas != null) { Autodesk.AutoCAD.ApplicationServices.Core.Application.SetSystemVariable("LWDISPLAY", _lwWas); _lwWas = null; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (_linkDraw != null) { try { Autodesk.AutoCAD.Runtime.Overrule.RemoveOverrule(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Curve)), _linkDraw); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } _linkDraw = null; }
    }
    /// <summary>이 도면의 기호 블록 정의를 기억한다(그릴 때 종류를 가리는 데 씀).</summary>
    private static void Learn(Database db, Transaction tr)
    {
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        _jId = bt.Has(JuncName) ? bt[JuncName] : ObjectId.Null; _rId = bt.Has(ResName) ? bt[ResName] : ObjectId.Null;
        var j0 = _jId;
        _tId = bt.Has(TankName) ? bt[TankName] : ObjectId.Null; _sId = bt.Has(SrcName) ? bt[SrcName] : ObjectId.Null;
        if (_jId != j0) _regen = true;
    }

    // ★[JACK 1211 스샷 «노드크기가 이상해» — 확대하니 절점 원이 관을 덮을 만큼 커짐]
    //   원인(코드 · 로그): 화면 크기 고정 그리기(DotDraw)는 «그려지는 순간»의 화면 배율로 반지름을 정하는데, 휠로 확대 · 축소한 뒤에는 캐드가 기호를 다시 그리지 않아
    //   멀리서 그려 둔 그림이 그대로 커진 것으로 보인다(다시 그리게 하던 곳 = 크기 설정이 바뀔 때 한 번뿐 · 오류 기록 없음).
    //   고침: 화면이 바뀌고 멈추면(0.15초) 화면 둘레(2배)의 기호만 «그림이 바뀜»으로 알려 다시 그리게 한다 — 도면 값(배율 · 자리)은 안 고친다.
    //   화면 둘레의 기호가 FixedLimit 를 넘으면(아주 멀리서 봄) 한 번 통째로 다시 그린다. 기호마다 «마지막으로 그린 화면 높이»를 기억해 이미 맞는 것은 건너뛴다.
    private const int FixedLimit = 6000;
    private static readonly Dictionary<ObjectId, double> _fx = new();
    private static double _fxAll, _fixView, _fixX, _fixY, _fixHw, _fixHh, _fixPend;
    private static System.Windows.Threading.DispatcherTimer? _fixTimer;

    /// <summary>지금 화면 — 높이 · 가운데 · 반폭 · 반높이(돌아간 화면은 감싸는 네모). 못 읽으면 false.</summary>
    private static bool ViewBox(Autodesk.AutoCAD.ApplicationServices.Document doc, out double view, out double cx, out double cy, out double hw, out double hh)
    {
        view = ViewSize(); cx = cy = hw = hh = 0;
        if (view <= 0) return false;
        try
        {
            var ctr = (Point3d)Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("VIEWCTR");
            var w = ctr.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            cx = w.X; cy = w.Y;
            double aspect = 2;
            var ss = (Point2d)Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("SCREENSIZE");
            if (ss.Y > 1) aspect = Math.Max(0.2, ss.X / ss.Y);
            hw = view * aspect / 2; hh = view / 2;
            double tw = Convert.ToDouble(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("VIEWTWIST"), CultureInfo.InvariantCulture);
            double ct = Math.Abs(Math.Cos(tw)), st = Math.Abs(Math.Sin(tw));
            (hw, hh) = (hw * ct + hh * st, hw * st + hh * ct);
            return true;
        }
        catch { return false; }
    }

    /// <summary>화면 크기 고정 그리기 중 — 화면이 바뀌었으면(배율 2 % · 다시 그려 둔 범위 밖) 잠깐 뒤 화면 둘레의 기호를 다시 그리게 한다.</summary>
    private static void FixedIfMoved(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (_ids.Count == 0 || _at.Count != _ids.Count) return;
        if (_ids[0].Database != doc.Database) return;
        if (!ViewBox(doc, out double view, out double cx, out double cy, out double hw, out double hh)) return;
        bool zoomed = !(_fixView > 0) || Math.Abs(view / _fixView - 1) > 0.02;
        bool outside = cx - hw < _fixX - _fixHw || cx + hw > _fixX + _fixHw || cy - hh < _fixY - _fixHh || cy + hh > _fixY + _fixHh;
        if (!zoomed && !outside) return;
        _fixPend = view;
        if (_fixTimer == null)
        {
            _fixTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
            _fixTimer.Tick += (_, _) =>
            {
                try
                {
                    var d = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;
                    if (d == null || _draw == null || _ids.Count == 0 || _ids[0].Database != d.Database) { _fixTimer!.Stop(); return; }
                    if (Convert.ToInt32(Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("CMDACTIVE"), CultureInfo.InvariantCulture) != 0) return;      // 명령 중 — 다음 박자에
                    double now = ViewSize();
                    if (now > 0 && Math.Abs(now / Math.Max(_fixPend, 1e-9) - 1) > 0.02) { _fixPend = now; return; }      // 아직 움직이는 중 — 멈춘 뒤에
                    _fixTimer!.Stop();
                    FixedRedraw(d);
                }
                catch (System.Exception ex) { _fixTimer!.Stop(); PipeLog.Line("[EPANET 도킹] 절점 기호 다시 그리기 박자 — " + ex.Message); }
            };
        }
        if (!_fixTimer.IsEnabled) _fixTimer.Start();
    }

    /// <summary>화면 둘레(2배)의 기호 가운데 지금 화면 높이로 안 그려진 것만 다시 그리게 한다(도면 값은 그대로).</summary>
    private static void FixedRedraw(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (!ViewBox(doc, out double view, out double cx, out double cy, out double hw, out double hh)) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var db = doc.Database;
        double bw = hw * 2, bh = hh * 2;
        var list = _at.Count == _ids.Count ? InView(cx - bw, cy - bh, cx + bw, cy + bh, FixedLimit) : null;
        int n = 0; bool whole = list == null;
        bool was = EpaDockLink.Cutting, undoOff = false;
        EpaDockLink.Cutting = true;      // 우리가 건드리는 것 — «사람이 기호를 옮김»으로 보지 않게
        try
        {
            if (whole)
            {
                doc.Editor.Regen();
                _fx.Clear(); _fxAll = view; _fixHw = double.MaxValue; _fixHh = double.MaxValue;
            }
            else
            {
                var todo = new List<int>();
                foreach (int i in list!)
                {
                    double drawn = _fx.TryGetValue(_ids[i], out double v) ? v : _fxAll;
                    if (!(drawn > 0) || Math.Abs(drawn / view - 1) > 0.05) todo.Add(i);
                }
                if (todo.Count > 0)
                {
                    using var _lock = doc.LockDocument();
                    try { db.DisableUndoRecording(true); undoOff = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    using var tr = db.TransactionManager.StartTransaction();
                    foreach (int i in todo)
                    {
                        var id = _ids[i];
                        if (id.IsNull || id.IsErased) continue;
                        if (tr.GetObject(id, OpenMode.ForRead, false, true) is not BlockReference br || Locked(tr, br)) continue;
                        br.UpgradeOpen();
                        br.RecordGraphicsModified(true);
                        _fx[id] = view; n++;
                    }
                    tr.Commit();
                }
                _fixHw = bw; _fixHh = bh;
            }
            _fixView = view; _fixX = cx; _fixY = cy;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 기호 다시 그리기 — " + ex.Message); _fixView = view; _fixX = cx; _fixY = cy; _fixHw = bw; _fixHh = bh; }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } EpaDockLink.Cutting = was; }
        if (sw.ElapsedMilliseconds >= 50 || whole)
            PipeLog.Line($"[EPANET 도킹] 절점 기호 다시 그리기 {sw.ElapsedMilliseconds} ms — 절점 {_ids.Count:N0} · " + (whole ? "화면 둘레가 많아 통째로" : $"화면 둘레 {list!.Count:N0} · 다시 그린 기호 {n:N0}"));
    }

    /// <summary>화면이 바뀌었으면 절점 기호를 화면에 맞춘다(멀리서 = 끔 · 가까이서 = 화면 안의 것만 배율) — 한가할 때 부른다(문서 잠금은 여기서).</summary>
    internal static void ResizeIfZoomed(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (_draw != null)
        {
            // [JACK 1210] 화면 크기 고정 그리기가 켜져 있으면 도면의 배율을 고칠 일이 없다 · [독립 검토 1210] 크기 · 굵기 · 기호 정의가 바뀌었으면 한가할 때 한 번 다시 그린다
            if (_regen && doc.Editor.IsQuiescent)
            {
                _regen = false;
                try { doc.Editor.Regen(); _fxAll = ViewSize(); _fx.Clear(); _fixView = _fxAll; _fixHw = double.MaxValue; _fixHh = double.MaxValue; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                return;
            }
            FixedIfMoved(doc);
            return;
        }
        double view = ViewSize();
        if (view <= 0 || _ids.Count == 0) return;
        var db = doc.Database;
        if (_ids[0].Database != db) { _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _tag.Clear(); _want.Clear(); _synced = false; return; }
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
            //   화면이 멈추고 0.3초 뒤부터 · 그 뒤는 박자(RingTimer)가 마우스를 안 움직여도 이어서 맞춘다
            if (_ring.Count > 0 && !_layerOff && (DateTime.UtcNow - _movedAt).TotalSeconds >= 0.3) { RingStep(doc, _seenView * NodeRatio); RingTimer(doc); }
            return;
        }
        _ring.Clear(); _movedAt = DateTime.UtcNow;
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
        // ★[JACK 1210 «노드가 어느 줌 단계부터는 아예 안 보여 — 느려짐을 해결하랬지 줌아웃에서 안 보이게 하란 건 아니야»] 레이어를 끄지 않는다.
        //   화면 안의 기호가 ShowLimit 를 넘으면(멀리서 봄) 그 자리에서 고치지 않고 줄(_ring)에 세워, 화면이 멈춰 있는 동안 1,500개씩 맞춘다
        //   → 휠을 돌리는 동안에는 객체를 안 고쳐 가볍고 · 멈추면 곧 화면에 맞는 크기가 된다. (전에 느렸던 것 = 휠 한 칸마다 3만 개를 한꺼번에 고침 · 숨기고 켤 때의 다시 그리기 0.5초)
        var inView = InView(cx - hw, cy - hh, cx + hw, cy + hh, int.MaxValue) ?? new List<int>();
        bool many = inView.Count > ShowLimit;
        const bool off = false;
        double r = view * NodeRatio;
        int changed = 0; bool layerChanged = false;
        bool was = EpaDockLink.Cutting, undoOff = false;
        EpaDockLink.Cutting = true;      // 우리가 고치는 것 — «사람이 기호를 옮김»으로 보지 않게
        try
        {
            var todo = many ? new List<int>() : inView.Where(i => !(Math.Abs(_sc[i] / r - 1) < 0.12)).ToList();
            // [독립 검토 2] 그 자리에서 고칠 것이 많으면(휠 한 칸에 수백 개 넘게) 그것도 줄에 세운다 — 휠을 돌리는 동안에는 도면을 거의 안 고친다
            if (todo.Count > NowLimit) { foreach (int i in todo) _ring.Enqueue(i); todo = new List<int>(); }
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
            if (many) { foreach (int i in inView) if (!(Math.Abs(_sc[i] / r - 1) < 0.12)) _ring.Enqueue(i); }      // 멀리서 봄 — 화면 안의 것을 멈춰 있는 동안 나눠서
            else
            {
                var around = InView(cx - hw * 2.5, cy - hh * 2.5, cx + hw * 2.5, cy + hh * 2.5, 15000);
                if (around != null) foreach (int i in around) if (!(Math.Abs(_sc[i] / r - 1) < 0.12)) _ring.Enqueue(i);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 절점 기호 맞추기 — " + ex.Message); _seenView = view; _seenX = cx; _seenY = cy; }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } EpaDockLink.Cutting = was; }
        if (sw.ElapsedMilliseconds >= 50 || layerChanged)
            PipeLog.Line($"[EPANET 도킹] 절점 기호 맞추기 {sw.ElapsedMilliseconds} ms — 절점 {_ids.Count:N0} · 화면 안 {inView.Count:N0} · 고친 기호 {changed:N0}" + (many ? $" · 나눠 맞출 것 {_ring.Count:N0}" : "") + (layerChanged ? " · 레이어 켬" : ""));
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

    // ★[JACK 1211 «즉각 되게» · 계획_연동_즉각반영 1단계 (가) 절점 기호는 새것만] 전: 보낼 때마다 모형 공간 전체(관 8,664 도면 — 기호 8,528개 + 다른 객체)를
    //   훑어 0.38 s(1211 11:03 잰 값 · 만듦 2). 지금: 마지막 맞추기가 남긴 목록(절점 이름 · 기호 · 자리 · 종류 — _tag · _ids · _at · _want)과 보낸 관망을 견줘
    //   새 절점 = 만듦 · 없어진 절점 = 지움 · 자리가 바뀐 절점 = 옮김 · 그대로인 것은 안 엶(Quick).
    //   전과 같게 지키는 것: 사람이 지운 기호(지워짐 표시 — 열지 않고 앎) = 다시 만듦 · 사람이 옮긴 기호(DotTouched → _check) = 열어 견줘 절점 자리로(keep 은 그대로 —
    //   검토 1207 H1) · 잠긴 레이어의 기호는 그대로 · 종류가 바뀐 절점(접합점 ↔ 배수지 · 탱크) = 지우고 새로.
    //   통째로 훑기(전의 방식 · Full)는: 연동을 켤 때 · [다시 보내기](live 아님) · 되돌리기 뒤(U · REDO — 기호가 되살아나거나 사라짐) · 기호가 복사됨(같은 이름 둘) ·
    //   다른 도면 · 걷은 뒤 · 새것만 맞추기가 실패했을 때(그 자리에서 통째로 다시).
    private static readonly List<string> _tag = new(), _want = new();
    private static IntPtr _syncDb;
    private static bool _synced, _needFull = true;
    private static readonly HashSet<string> _check = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>다음 맞추기는 통째로(연동 켬 · 되돌리기 · 기호 복사).</summary>
    internal static void NeedFull() => _needFull = true;
    /// <summary>사람이 옮긴 기호(손잡이) — 새것만 맞추기가 열어 견줌.</summary>
    internal static void Touched(string handle) { lock (_check) _check.Add(handle); }
    /// <summary>마지막 맞추기가 새것만이었나(기록 · 시험).</summary>
    internal static bool LastQuick { get; private set; }

    /// <summary>지금 화면에서 절점 기호의 반지름(도면 단위) — 새 선의 임시 기호를 진짜 기호와 같은 크기로(화면 크기 고정 = DotPx 화소 · 아니면 화면 높이 비율). 못 재면 0.</summary>
    internal static double NowRadius()
    {
        double view = ViewSize();
        if (!(view > 0)) return 0;
        if (_draw == null) return view * NodeRatio;
        try
        {
            var ss = (Point2d)Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("SCREENSIZE");
            return ss.Y > 1 ? DotPx * view / ss.Y : view * NodeRatio;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); return view * NodeRatio; }
    }

    /// <summary>
    /// 맞추기 — 보낸 관망(EpaDockLink.Cur)의 절점대로. 돌려줌 = (만든 수 · 옮긴 수 · 지운 수). 잠긴 레이어의 기호는 그대로 둔다.
    /// 열린 명령 안(보내기 끝)에서 부른다 — 우리가 고치는 것이라 지켜보기는 끈 채(Cutting).
    /// ★[JACK 1211 (가)] 할 수 있으면 새것만(Quick) · full 이거나 통째로 할 까닭이 있으면 전처럼 모형 공간을 훑음(Full).
    /// </summary>
    /// <param name="keep">사람이 옮겨 아직 안 넣은 기호(손잡이) — 자리를 되돌리지 않는다(검토 1207 H1).</param>
    /// <param name="full">통째로 훑기([다시 보내기] · 옮긴 거리가 짧아 제자리로).</param>
    internal static (int Made, int Moved, int Erased) Sync(Database db, ISet<string>? keep = null, bool full = false)
    {
        var cur = EpaDockLink.Cur;
        LastQuick = false;
        if (cur == null) return (0, 0, 0);
        bool was = EpaDockLink.Cutting;
        EpaDockLink.Cutting = true;
        try
        {
            if (!full && !_needFull && _synced && _syncDb == db.UnmanagedObject && _tag.Count == _ids.Count && _want.Count == _ids.Count && _at.Count == _ids.Count && _sc.Count == _ids.Count)
            {
                try
                {
                    var r = Quick(db, cur, keep);
                    LastQuick = true;
                    if (r.Made + r.Erased > 0) EpaDockLink.ShapeTouched = true;
                    return r;
                }
                catch (System.Exception ex) { _synced = false; PipeLog.Line("[EPANET 도킹] 절점 기호 새것만 맞추기 못 함(통째로 다시) — " + ex.Message); }
            }
            return Full(db, cur, keep);
        }
        finally { EpaDockLink.Cutting = was; }
    }

    /// <summary>★[JACK 1211 (가)] 새것만 맞추기 — 위 주석. 트랜잭션 하나 · 끝까지 되면 목록을 바꿈(중간에 예외면 목록 · 도면 그대로 → 부르는 쪽이 통째로).</summary>
    private static (int Made, int Moved, int Erased) Quick(Database db, EpaDockLink.Map cur, ISet<string>? keep)
    {
        int made = 0, moved = 0, erased = 0;
        var old = new Dictionary<string, int>(_tag.Count, StringComparer.Ordinal);
        for (int i = 0; i < _tag.Count; i++) old[_tag[i]] = i;
        var used = new bool[_ids.Count];
        int n0 = cur.Nodes.Count;
        var nIds = new List<ObjectId>(n0); var nAt = new List<(double X, double Y)>(n0); var nSc = new List<double>(n0); var nTag = new List<string>(n0); var nWant = new List<string>(n0);
        HashSet<string> check;
        lock (_check) check = new HashSet<string>(_check, StringComparer.OrdinalIgnoreCase);
        double view = ViewSize();
        double rad = Radius(cur.Nodes, view);
        using var tr = db.TransactionManager.StartTransaction();
        try { Learn(db, tr); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        BlockTableRecord? ms = null;
        ObjectId lay = ObjectId.Null;
        foreach (var n in cur.Nodes)
        {
            string want = n.Kind == "Junction" ? JuncName : n.Kind == "Tank" ? TankName : ResName;
            if (old.TryGetValue(n.Id, out int i) && !used[i] && _want[i] == want && !_ids[i].IsNull && !_ids[i].IsErased && _ids[i].Database == db)
            {
                used[i] = true;
                var id = _ids[i];
                bool shifted = Math.Abs(_at[i].X - n.X) > 1e-6 || Math.Abs(_at[i].Y - n.Y) > 1e-6;
                // 옮겨야 할 수 있는 것만 연다(절점이 옮겨짐 · 사람이 옮긴 기호) — 사람이 옮겨 아직 안 넣은 것(keep)은 그대로(Full 과 같음) · 손잡이 글은 그때만
                if (shifted || check.Count > 0)
                {
                    string h = id.Handle.ToString();
                    if ((shifted || check.Contains(h)) && (keep == null || !keep.Contains(h)) && tr.GetObject(id, OpenMode.ForRead) is BlockReference br
                        && (Math.Abs(br.Position.X - n.X) > 1e-6 || Math.Abs(br.Position.Y - n.Y) > 1e-6 || Math.Abs(br.Position.Z) > 1e-6) && !Locked(tr, br))
                    {
                        br.UpgradeOpen();
                        br.Position = new Point3d(n.X, n.Y, 0);
                        moved++;
                    }
                }
                nIds.Add(id); nAt.Add((n.X, n.Y)); nSc.Add(_sc[i]); nTag.Add(n.Id); nWant.Add(want);
                continue;
            }
            if (ms == null)
            {
                ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                lay = CivilUtil.EnsureLayer(db, tr, Layer, 7);
                var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(EpaDockLink.XApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = EpaDockLink.XApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
            }
            var nb = new BlockReference(new Point3d(n.X, n.Y, 0), Def(db, tr, want, lay)) { ScaleFactors = new Scale3d(rad), LayerId = lay, ColorIndex = 256 };
            ms.AppendEntity(nb); tr.AddNewlyCreatedDBObject(nb, true);
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, EpaDockLink.XApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, "N:" + n.Id))) nb.XData = rb;
            nIds.Add(nb.ObjectId); nAt.Add((n.X, n.Y)); nSc.Add(rad); nTag.Add(n.Id); nWant.Add(want);
            made++;
        }
        // 없어진 절점 · 종류가 바뀐 절점의 옛 기호 — 지움(잠긴 레이어 · 이미 지워진 것은 둠)
        for (int i = 0; i < _ids.Count; i++)
        {
            if (used[i]) continue;
            var id = _ids[i];
            if (id.IsNull || id.IsErased || id.Database != db) continue;
            if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || Locked(tr, br)) continue;
            br.UpgradeOpen(); br.Erase(); erased++;
        }
        if (made > 0) { try { Learn(db, tr); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }      // 이번에 처음 만든 블록 정의도
        tr.Commit();
        _ids.Clear(); _ids.AddRange(nIds); _at.Clear(); _at.AddRange(nAt); _sc.Clear(); _sc.AddRange(nSc); _tag.Clear(); _tag.AddRange(nTag); _want.Clear(); _want.AddRange(nWant);
        _ring.Clear();
        _drawnView = view;
        Reindex();
        lock (_check) _check.RemoveWhere(h => keep == null || !keep.Contains(h));      // 견준 것은 비움 · 아직 안 넣은 것(keep)은 다음에도 견줌
        return (made, moved, erased);
    }

    /// <summary>통째로 맞추기(전의 방식) — 모형 공간의 우리 기호를 모두 훑어 보낸 관망대로.</summary>
    private static (int Made, int Moved, int Erased) Full(Database db, EpaDockLink.Map cur, ISet<string>? keep)
    {
        int made = 0, moved = 0, erased = 0;
        _synced = false;
        {
            using var tr = db.TransactionManager.StartTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            try { Learn(db, tr); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            var have = new Dictionary<string, BlockReference>(StringComparer.Ordinal);
            var extra = new List<BlockReference>();
            foreach (ObjectId id in ms)
            {
                if (id.ObjectClass != Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))) continue;
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference br || !IsOurs(br.Name)) continue;
                string tag = TagOf(br);
                if (tag.Length == 0 || have.ContainsKey(tag)) extra.Add(br); else have[tag] = br;
            }
            if (cur.Nodes.Count == 0 && have.Count == 0 && extra.Count == 0)
            {
                // 빈 관망 · 기호 없음 — 목록도 비어 있어야 다음 새것만 맞추기가 맞다([JACK 1211 (가)])
                _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear(); _tag.Clear(); _want.Clear();
                Synced(db, keep);
                return (0, 0, 0);
            }
            double view = ViewSize();
            double rad = Radius(cur.Nodes, view);
            _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear(); _tag.Clear(); _want.Clear();      // [검토 1208] 도중에 예외가 나도 옛 색인이 남지 않게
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
                    _ids.Add(nb.ObjectId); _at.Add((n.X, n.Y)); _sc.Add(rad); _tag.Add(n.Id); _want.Add(want);
                    made++;
                    continue;
                }
                _ids.Add(br.ObjectId); _at.Add((n.X, n.Y)); _sc.Add(br.ScaleFactors.X); _tag.Add(n.Id); _want.Add(want);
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
            try { Learn(db, tr); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 이번에 처음 만든 블록 정의도
            tr.Commit();
            _drawnView = view;
            Reindex();
        }
        Synced(db, keep);
        if (made + erased > 0) EpaDockLink.ShapeTouched = true;
        return (made, moved, erased);
    }

    /// <summary>통째로 맞춘 뒤 — 목록이 도면과 맞음(다음은 새것만 할 수 있음) · 견준 옮긴 기호는 비움(아직 안 넣은 것 = keep 은 남김).</summary>
    private static void Synced(Database db, ISet<string>? keep)
    {
        _syncDb = db.UnmanagedObject; _synced = true; _needFull = false;
        lock (_check) _check.RemoveWhere(h => keep == null || !keep.Contains(h));
    }

    /// <summary>절점 기호를 모두 걷는다(연동 끔 · 잠긴 레이어의 것은 둠). 돌려줌 = 걷은 수.</summary>
    internal static int Hide(Database db)
    {
        int n = 0;
        _layerOff = false; _ids.Clear(); _at.Clear(); _sc.Clear(); _grid.Clear(); _ring.Clear(); _tag.Clear(); _want.Clear(); _synced = false;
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
