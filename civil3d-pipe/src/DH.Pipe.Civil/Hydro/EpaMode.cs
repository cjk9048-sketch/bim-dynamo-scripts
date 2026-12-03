using System.Globalization;
using System.IO;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Windows;
using Autodesk.Windows;
using DH.Grading.Civil;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «EPANET 화면을 그대로 캐드에 구현 · 뷰 창 = 모형 탭 · 관망해석 모드를 끄면 위의 탭 · 옆의 브라우저가 모두 없어져야»
///   · «언제든지 EPANET 모드를 누르면 종단 작업을 했든 노선을 바꿨든 그 상태로 수리해석»]
/// EPANET 모드 — 켜면 ① 리본 «EPANET» 탭 ② 오른쪽 브라우저(Data · Map · 속성) ③ 모형 탭에 관망도가 생기고, 끄면 셋 다 사라진다.
/// 모형의 관망 객체는 보여 주는 그림일 뿐이다: 켤 때마다(그리고 [다시 읽기]) «저장된 기존 관망 + 지금의 신설 노선 + 넣어 둔 값»으로 새로 만든다.
/// 계획서 = 계획_EPANET모드.html · 원본 화면 명세 = 조사_EPANET화면명세.md.
/// </summary>
internal static class EpaMode
{
    internal const string Group = "DHP_EPA", IdApp = "DH_EPA_ID", FlagKey = "EPAMODE", TabId = "DH_EPANET_TAB";
    private const string LLink = "DHP-EPA-Links", LNode = "DHP-EPA-Nodes", LCut = "DHP-EPA-Unconnected";

    /// <summary>한 도면의 모드 상태.</summary>
    internal sealed class State
    {
        public HydroProject P = new();
        public RawNet Raw = new();
        public NetRepair.Built? Built;
        public HydroResult? Res;
        public List<string> Lost = new();
        public string Status = "";
        /// <summary>마지막 해석의 상태 보고(Report › Status).</summary>
        public string Report = "";
        /// <summary>이름 → 모형의 객체(목록에서 고르면 그 객체로 간다).</summary>
        public Dictionary<string, ObjectId> Ent = new();
        public bool SaveDirty, DrawDirty;
        /// <summary>관에 안 붙은 절점(먼저 찍어 둔 절점)의 이름 → 자리.</summary>
        public Dictionary<string, P2> LooseIds = new();
        /// <summary>절점 기호의 자리(이름표 → 자리 · 배수지인가) · 지금 그려진 반지름 · 그때의 화면 높이 — 확대 · 축소 뒤 기호 크기를 다시 맞출 때 쓴다.</summary>
        public Dictionary<string, (P2 At, bool Res)> NodeAt = new();
        public double NodeR, DrawnView;
    }

    private static readonly Dictionary<Document, State> _on = new();
    private static readonly HashSet<Document> _checked = new();
    private static bool _hooked, _selDirty;
    private static PaletteSet? _ps;
    private static EpaBrowser? _browser;

    internal static State? Of(Document? doc) => doc != null && _on.TryGetValue(doc, out var s) ? s : null;
    internal static State? Current => Of(AcadApp.DocumentManager.MdiActiveDocument);

    // ───────────────────────────────────────────────────────── 켜기 · 끄기
    /// <summary>명령 안에서 부른다(문서가 잠겨 있다).</summary>
    internal static void On(Document doc)
    {
        Hook();
        var s = new State { P = HydroOps.Load(doc.Database) };
        _on[doc] = s;
        _checked.Add(doc);
        PipeStore.SetText(doc.Database, FlagKey, "1");
        Rebuild(doc, s);
        Draw(doc, s);
        // 화면 없는 Civil(accoreconsole)에는 리본 · 도킹 창 부품이 없다 — 그 함수를 부르기만 해도 프로세스가 죽는다(자가 시험 ⑮에서 확인)
        if (!PipeLog.Headless) { ShowUi(true); _browser?.Reload(); }
        PipeLog.Line($"[EPANET] 모드 켬 — 절점 {s.Built?.Net.Nodes.Count ?? 0} · 관 {s.Built?.Net.Pipes.Count ?? 0}");
    }

    internal static void Off(Document doc)
    {
        if (_on.TryGetValue(doc, out var s)) { HydroOps.Save(doc.Database, s.P); _on.Remove(doc); }
        PipeStore.SetText(doc.Database, FlagKey, "");
        Sweep(doc.Database);
        if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch { }
        if (!PipeLog.Headless) ShowUi(false);
        PipeLog.Line("[EPANET] 모드 끔");
    }

    /// <summary>관망 객체를 모두 쓸어 낸다 — 묶음 + (묶음에서 빠진 것 · 복사본까지) 관망 레이어 위의 표식 달린 객체.</summary>
    internal static void Sweep(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.IsErased) continue;
            try
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead, false, true);
                if (!e.Layer.StartsWith("DHP-EPA-", StringComparison.Ordinal)) continue;
                using var xd = e.GetXDataForApplication(IdApp);
                if (xd == null) continue;
                var w = tr.GetObject(id, OpenMode.ForWrite, false, true);
                w.Erase();
            }
            catch { }
        }
        tr.Commit();
    }

    // ───────────────────────────────────────────────────────── 관망 만들기
    /// <summary>저장된 기존 관망 + 지금의 신설 노선 + 넣어 둔 값 → 해석용 관망. 해석 결과는 버린다(자료가 바뀌었다).</summary>
    internal static void Rebuild(Document doc, State s)
    {
        var db = doc.Database;
        // ★[JACK 1202 «원지반 때문인지 너무 느린데»] 어디가 느린지 재서 기록에 남긴다(노선 읽기 · 잇기 · 지반고 읽기 + 관망 만들기)
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var stored = s.P.ToRaw();
        var routes = s.P.IncludeRoutes ? HydroOps.RoutePipes(db) : new List<RawPipe>();
        long tRoutes = sw.ElapsedMilliseconds; sw.Restart();
        s.Raw = NetRepair.Join(stored, routes, s.P.Options);
        long tJoin = sw.ElapsedMilliseconds; sw.Restart();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            // 절점이 될 자리(관의 양 끝 · 먼저 찍어 둔 절점) — 지표면이 없는 자리는 서버 등고선에서(모자란 칸만 받는다)
            var need = new List<P2>();
            foreach (var rp in s.Raw.Pipes) if (rp.Pts.Count >= 2) { need.Add(rp.Pts[0]); need.Add(rp.Pts[^1]); }
            need.AddRange(s.P.Loose);
            var glNotes = new List<string>();
            var elev = HydroOps.ElevFunc(db, tr, s.P, need, glNotes);
            s.Built = NetRepair.Build(s.Raw, s.P.Options, elev, s.P.Depth, s.P.Book);
            s.Built.Notes.AddRange(glNotes);
            // 관에 안 붙은 절점(먼저 찍어 둔 것) — 관이 붙으면 같은 자리라 같은 이름을 받는다
            s.LooseIds.Clear();
            var used = new HashSet<string>(s.Built.Net.Nodes.Select(n => n.Id));
            foreach (var q in s.P.Loose)
            {
                string id = "N" + s.P.Book.At(q, s.P.Options.Tol);
                if (!used.Contains(id)) s.LooseIds[id] = q;
            }
            tr.Commit();
        }
        PipeLog.Line($"[EPANET] 관망 다시 만듦 — 노선 읽기 {tRoutes} ms · 잇기 {tJoin} ms · 지반고 + 관망 {sw.ElapsedMilliseconds} ms · 절점 {s.Built.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count}");
        s.Built.Net.Options = s.P.Hydro;
        s.Lost = s.P.Edits.Apply(s.Built.Net);
        s.Res = null;
        s.Status = "";
    }

    // ───────────────────────────────────────────────────────── 모형에 그리기
    private static readonly short[] Ramp = { 5, 4, 3, 2, 1 };      // EPANET 범례: 파랑 · 청록 · 초록 · 노랑 · 빨강

    private static short ColorOf(double v, double[] br)
    {
        int k = 0;
        while (k < br.Length && v >= br[k]) k++;
        return Ramp[Math.Min(k, Ramp.Length - 1)];
    }

    /// <summary>절점 보기 값(없으면 null — 해석 결과가 필요한데 아직 없음).</summary>
    internal static double? NodeValue(State s, HydroNode n, string view)
    {
        HydroResult.NodeOut? o = null;
        if (s.Res != null && s.Res.Ok) s.Res.Nodes.TryGetValue(n.Id, out o);
        return view switch
        {
            "Elevation" => n.Elev,
            "Base Demand" => n.Kind == HydroNodeKind.Junction ? n.Demand * HydroOptions.PerLps(s.P.Hydro.FlowUnits) : 0,
            "Demand" => o?.Demand,
            "Head" => o?.Head,
            "Pressure" => o?.Pressure,
            _ => null,
        };
    }

    internal static double? LinkValue(State s, HydroPipe p, string view)
    {
        HydroResult.PipeOut? o = null;
        if (s.Res != null && s.Res.Ok) s.Res.Pipes.TryGetValue(p.Id, out o);
        return view switch
        {
            "Length" => p.Length,
            "Diameter" => p.DiaMm,
            "Roughness" => s.P.Hydro.RoughAll > 0 ? s.P.Hydro.RoughAll : p.Rough,
            "Flow" => o == null ? null : Math.Abs(o.Flow),
            "Velocity" => o == null ? null : Math.Abs(o.Velocity),
            "Unit Headloss" => o == null ? null : (p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0),
            _ => null,
        };
    }

    /// <summary>명령 안이거나 문서를 잠근 채 부른다.</summary>
    internal static void Draw(Document doc, State s)
    {
        var db = doc.Database;
        var swDraw = System.Diagnostics.Stopwatch.StartNew();
        s.Ent.Clear();
        s.DrawDirty = false;
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, Group);
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(IdApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = IdApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId ll = CivilUtil.EnsureLayer(db, tr, LLink, 7), ln = CivilUtil.EnsureLayer(db, tr, LNode, 7), lc = CivilUtil.EnsureLayer(db, tr, LCut, 30);
        var ids = new ObjectIdCollection();
        void Put(Entity e, ObjectId layer, short color, string tag)
        {
            e.LayerId = layer; e.ColorIndex = color;
            var id = ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, IdApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag))) e.XData = rb;
            ids.Add(id);
            s.Ent[tag] = id;
        }
        // 기호 크기 — 관망 크기에 맞춤(EPANET 의 Node Size 3 쯤으로 보이게)
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in s.Raw.Pipes) foreach (var q in p.Pts) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        foreach (var q in s.LooseIds.Values) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        double diag = x1 > x0 ? Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) : 100;
        // ★[JACK 1202 «확대 · 축소해도 노드 크기가 그대로 유지되어야»] 기호 크기 = 지금 화면 높이의 일정 비율(EPANET 의 Node Size 3 쯤).
        //   화면 배율이 바뀌면 한가할 때 다시 맞춘다(OnIdle → ResizeNodes). 화면 없는 Civil 에서는 관망 크기에 맞춘다
        double view = ViewSize();
        double r = view > 0 ? view * NodeRatio : Math.Clamp(diag / 700, 0.15, 12);
        s.NodeR = r; s.DrawnView = view; s.NodeAt.Clear();
        var net = s.Built?.Net;
        // 관
        var pipeOfRaw = new Dictionary<int, HydroPipe>();
        if (s.Built != null) for (int k = 0; k < net!.Pipes.Count; k++) pipeOfRaw[s.Built.PipeOf[k]] = net.Pipes[k];
        var lbr = s.P.LegendOf(false, s.P.LinkView);
        for (int i = 0; i < s.Raw.Pipes.Count; i++)
        {
            var p = s.Raw.Pipes[i];
            if (p.Pts.Count < 2) continue;
            var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            for (int k = 0; k < p.Pts.Count; k++) pl.AddVertexAt(k, new Point2d(p.Pts[k].X, p.Pts[k].Y), 0, 0, 0);
            if (pipeOfRaw.TryGetValue(i, out var hp))
            {
                short c = 256;
                if (s.P.LinkView != "No View" && LinkValue(s, hp, s.P.LinkView) is double v) c = ColorOf(v, lbr);
                Put(pl, ll, c, "L:" + hp.Id);
            }
            else Put(pl, lc, 256, "X:P" + (p.Uid.Length > 0 ? p.Uid : (i + 1).ToString(CultureInfo.InvariantCulture)));     // 공급 점과 안 이어져 해석에서 빠진 관
        }
        // 절점: 속이 찬 동그라미(폭이 있는 닫힌 폴리선) · 배수지: 속이 찬 네모
        Entity Dot(double x, double y, double rad)
        {
            var d = new Autodesk.AutoCAD.DatabaseServices.Polyline();
            d.AddVertexAt(0, new Point2d(x - rad / 2, y), 1, rad, rad);
            d.AddVertexAt(1, new Point2d(x + rad / 2, y), 1, rad, rad);
            d.Closed = true;
            return d;
        }
        var nbr = s.P.LegendOf(true, s.P.NodeView);
        if (net != null)
            foreach (var n in net.Nodes)
            {
                short c = 256;
                if (s.P.NodeView != "No View" && NodeValue(s, n, s.P.NodeView) is double v) c = ColorOf(v, nbr);
                if (n.Kind == HydroNodeKind.Reservoir)
                {
                    var box = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    box.AddVertexAt(0, new Point2d(n.X - 2.2 * r, n.Y), 0, 2.6 * r, 2.6 * r);
                    box.AddVertexAt(1, new Point2d(n.X + 2.2 * r, n.Y), 0, 2.6 * r, 2.6 * r);
                    Put(box, ln, c, "N:" + n.Id);
                }
                else Put(Dot(n.X, n.Y, r), ln, c, "N:" + n.Id);
                s.NodeAt["N:" + n.Id] = (new P2(n.X, n.Y), n.Kind == HydroNodeKind.Reservoir);
            }
        foreach (var (id, q) in s.LooseIds) { Put(Dot(q.X, q.Y, r), ln, 8, "N:" + id); s.NodeAt["N:" + id] = (q, false); }
        CivilUtil.MakeGroup(db, tr, Group, ids, "DH 관로 — EPANET 모드");
        tr.Commit();
        PipeLog.Line($"[EPANET] 모형에 그림 — 객체 {ids.Count} · {swDraw.ElapsedMilliseconds} ms");
        if (!PipeLog.Headless) try { doc.Editor.UpdateScreen(); } catch { }
    }

    private const double NodeRatio = 0.0042;

    private static double ViewSize()
    {
        if (PipeLog.Headless) return 0;
        try { return Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture); } catch { return 0; }
    }

    /// <summary>
    /// 화면 배율이 바뀌었으면 절점 기호의 크기만 다시 맞춘다(문서를 잠근 채 부른다). 되돌리기 기록에는 남기지 않는다 — 확대할 때마다 «되돌리기» 한 칸이 생기면 안 된다.
    /// </summary>
    private static void ResizeNodes(Document doc, State s)
    {
        double view = ViewSize();
        if (view <= 0 || s.DrawnView <= 0 || s.NodeAt.Count == 0) return;
        double k = view / s.DrawnView;
        if (k < 1.12 && k > 0.89) return;
        double r = view * NodeRatio;
        var db = doc.Database;
        bool undoOff = false;
        try { db.DisableUndoRecording(true); undoOff = true; } catch { }
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            foreach (var (tag, (at, res)) in s.NodeAt)
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) continue;
                if (tr.GetObject(id, OpenMode.ForWrite, false, true) is not Autodesk.AutoCAD.DatabaseServices.Polyline pl || pl.NumberOfVertices != 2) continue;
                double half = res ? 2.2 * r : r / 2, w = res ? 2.6 * r : r;
                pl.SetPointAt(0, new Point2d(at.X - half, at.Y)); pl.SetPointAt(1, new Point2d(at.X + half, at.Y));
                pl.SetStartWidthAt(0, w); pl.SetEndWidthAt(0, w); pl.SetStartWidthAt(1, w); pl.SetEndWidthAt(1, w);
            }
            tr.Commit();
            s.NodeR = r; s.DrawnView = view;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 기호 크기 맞추기 — " + ex.Message); s.DrawnView = view; }
        finally { if (undoOff) try { db.DisableUndoRecording(false); } catch { } }
    }

    // ───────────────────────────────────────────────────────── 해석
    /// <summary>EPANET 의 Run Status 창과 같은 문구로 결과를 돌려준다.</summary>
    internal static string Run(Document doc, State s)
    {
        Rebuild(doc, s);
        var net = s.Built!.Net;
        var report = new List<string>();
        foreach (string n in s.Built.Notes) report.Add(n);
        if (s.Lost.Count > 0) report.Add($"주인을 못 찾은 값 {s.Lost.Count}개: {string.Join(", ", s.Lost.Take(8))}{(s.Lost.Count > 8 ? " …" : "")}");
        var bad = net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0)
        {
            report.AddRange(bad.Take(8).Select(i => (i.Where.Length > 0 ? i.Where + ": " : "") + i.Text));
            s.Status = "Run was unsuccessful. See Status Report for reasons.";
        }
        else
        {
            var swRun = System.Diagnostics.Stopwatch.StartNew();
            s.Res = HydroRunner.Run(net, HydroOps.RunnerPath(), Path.Combine(Path.GetTempPath(), "dhpipe-hydro"));
            PipeLog.Line($"[EPANET] 엔진 해석 {swRun.ElapsedMilliseconds} ms");
            if (!s.Res.Ok) { report.Add(s.Res.Error); s.Status = File.Exists(HydroOps.RunnerPath()) ? "Run was unsuccessful. See Status Report for reasons." : "Unable to run simulator."; }
            else if (s.Res.Warnings.Count > 0) { report.AddRange(s.Res.Warnings.Take(12)); s.Status = "Warning messages were generated. See Status Report for details."; }
            else s.Status = "Run was successful.";
        }
        s.Report = s.Status + (report.Count > 0 ? "\n\n" + string.Join("\n", report) : "");
        Draw(doc, s);
        PipeLog.Line("[EPANET] " + s.Status + (report.Count > 0 ? " — " + string.Join(" / ", report) : ""));
        return s.Status + (report.Count > 0 ? "\n\n" + string.Join("\n", report) : "");
    }

    internal static string Inp(Document doc, State s)
    {
        Rebuild(doc, s);
        Draw(doc, s);
        return s.Built!.Net.ToInp();
    }

    // ───────────────────────────────────────────────────────── 넣은 값 고치기(브라우저가 부른다 — 도면은 건드리지 않고, 저장 · 다시 그리기는 한가할 때)
    internal static void Touch(bool redraw)
    {
        var s = Current;
        if (s == null) return;
        s.SaveDirty = true;
        s.Res = null; s.Status = "";
        if (s.Built != null) s.Lost = s.P.Edits.Apply(s.Built.Net);
        if (redraw) s.DrawDirty = true;
    }

    // ───────────────────────────────────────────────────────── 화면(리본 탭 · 브라우저)
    private static void ShowUi(bool on)
    {
        if (PipeLog.Headless) return;
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon != null)
            {
                var tab = ribbon.FindTab(TabId);
                if (on && tab == null) { tab = BuildTab(); ribbon.Tabs.Add(tab); }
                if (!on && tab != null) ribbon.Tabs.Remove(tab);
                if (on && tab != null) tab.IsActive = true;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 리본 — " + ex.Message); }
        try
        {
            if (on)
            {
                if (_ps == null)
                {
                    _browser = new EpaBrowser();
                    _ps = new PaletteSet("Browser")
                    {
                        Style = PaletteSetStyles.ShowPropertiesMenu | PaletteSetStyles.ShowAutoHideButton,
                        DockEnabled = DockSides.Left | DockSides.Right,
                        MinimumSize = new System.Drawing.Size(240, 420),
                    };
                    _ps.AddVisual("Browser", _browser);
                    try { _ps.Size = new System.Drawing.Size(300, 780); } catch { }
                }
                DhDock.ShowRight(_ps, "Browser", 300);
            }
            else if (_ps != null) _ps.Visible = false;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 브라우저 — " + ex.Message); }
    }

    private sealed class Cmd(string command, Dictionary<string, string>? args = null) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Send(command, args);
    }

    /// <summary>명령으로 넘긴다(브라우저 · 리본은 도면을 직접 고치지 않는다).</summary>
    internal static void Send(string command, Dictionary<string, string>? args = null)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        PipeArgs.Set(args ?? new Dictionary<string, string>());
        doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
    }

    private static RibbonButton Btn(string text, string tip, string glyph, string command, Dictionary<string, string>? args = null)
        => new()
        {
            Text = text, ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph(glyph, 32), Image = PipeIcons.Glyph(glyph, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = text.Replace("\n", " "), Content = tip, IsHelpEnabled = false },
            CommandHandler = new Cmd(command, args), CommandParameter = command,
        };

    /// <summary>EPANET 도구줄 아이콘 — 원본과 같은 모양을 선 그림(벡터)으로 다시 그린 것(EpaIcons). 리본이 어두우면 밝은 선.</summary>
    private static System.Windows.Media.ImageSource? Icon(string name)
    {
        try
        {
            bool dark = true;
            try { dark = Convert.ToInt32(AcadApp.GetSystemVariable("COLORTHEME")) == 0; } catch { }
            return EpaIcons.Get(name, dark);
        }
        catch { return null; }
    }

    /// <summary>캐드 명령을 그대로 보낸다(확대 · 이동 · 저장 · 인쇄 — EPANET 의 그 단추가 하던 일을 캐드가 대신한다).</summary>
    private sealed class Raw(string text) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => AcadApp.DocumentManager.MdiActiveDocument?.SendStringToExecute(text, true, false, true);
    }

    /// <summary>EPANET 도구줄의 단추 하나 — 글 없이 그림만(마우스를 올리면 EPANET 의 이름 + 한글 풀이).</summary>
    private static RibbonButton Tool(string icon, string name, string tip, ICommand run)
        => new()
        {
            Text = name, ShowText = false, ShowImage = true, LargeImage = Icon(icon), Image = Icon(icon),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = name, Content = tip, IsHelpEnabled = false },
            CommandHandler = run, CommandParameter = name,
        };

    private static Cmd Soon(string what) => new("DHEPASOON", new() { ["what"] = what });

    /// <summary>EPANET 의 메뉴 하나(File · Edit …) — 누르면 아래로 펼쳐지는 목록. 항목 이름이 null 이면 구분선.</summary>
    private static RibbonSplitButton Menu(string title, params (string? Text, ICommand? Run)[] items)
    {
        var m = new RibbonSplitButton
        {
            Text = title, ShowText = true, ShowImage = false, IsSplit = false, Size = RibbonItemSize.Standard,
            IsSynchronizedWithCurrentItem = false, ListStyle = RibbonSplitButtonListStyle.List,
        };
        foreach (var (text, run) in items)
        {
            if (text == null) { m.Items.Add(new RibbonSeparator()); continue; }
            m.Items.Add(new RibbonButton { Text = text, ShowText = true, ShowImage = false, CommandHandler = run, CommandParameter = text });
        }
        return m;
    }

    private static RibbonLabel? _spacer;
    private static bool _sizeHooked;

    /// <summary>★[JACK 1202 «EPANET 모드일 때는 UI 아이콘을 왼쪽 정렬 말고 중간 정렬»] 탭 맨 앞의 빈 칸 너비를 리본 너비에 맞춰 단추들이 가운데 오게 한다.</summary>
    private static void Center()
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null || _spacer == null) return;
            // 단추 묶음의 너비(어림): 그림 단추 26개 · 구분선 · 글 단추 3개 · 칸 테두리
            const double content = 26 * 44 + 6 * 10 + 3 * 76 + 3 * 14;
            double w = Math.Max(0, (ribbon.ActualWidth - content) / 2 - 12);
            if (Math.Abs(_spacer.Width - w) > 4) { _spacer.Width = w; _spacer.MinWidth = w; }
        }
        catch { }
    }

    private static RibbonTab BuildTab()
    {
        var tab = new RibbonTab { Title = "EPANET", Id = TabId };
        void Panel(string title, params RibbonItem[] items)
        {
            var src = new RibbonPanelSource { Title = title };
            foreach (var b in items) src.Items.Add(b);
            tab.Panels.Add(new RibbonPanel { Source = src });
        }
        RibbonItem Sep() => new RibbonSeparator { SeparatorStyle = RibbonSeparatorStyle.Line };
        _spacer = new RibbonLabel { Text = " ", Width = 0 };
        Panel(" ", _spacer);

        // ★[JACK 1202 «버튼을 두 줄로 해서 원래 EPANET 처럼 File · Edit 부분도 구현»] 윗줄 = EPANET 의 메뉴 · 아랫줄 = Standard 도구줄 | Map 도구줄
        var rows = new RibbonRowPanel();
        Cmd C(string cmd, Dictionary<string, string>? args = null) => new(cmd, args);
        rows.Items.Add(Menu("File",
            ("New", Soon("New — 도면이 곧 프로젝트 · 새 도면은 캐드의 «새로 만들기»")),
            ("Open...", C("DHEPAPREP")),
            ("Save", new Raw("\u0003\u0003_.QSAVE ")),
            ("Save As...", new Raw("\u0003\u0003_.SAVEAS ")),
            (null, null),
            ("Import  Map...", Soon("Import Map — 배경은 도면이 대신함")),
            ("Import  Scenario...", Soon("Import Scenario — 저장 · 불러오기는 뺌(JACK 1202)")),
            ("Import  Network...", C("DHEPAPREP")),
            ("Export  Map...", Soon("Export Map — 도면이 곧 지도(캐드의 내보내기 · 플롯)")),
            ("Export  Scenario...", Soon("Export Scenario — 저장 · 불러오기는 뺌(JACK 1202)")),
            ("Export  Network...  (INP 생성)", C("DHEPAINP")),
            (null, null),
            ("Page Setup...", new Raw("\u0003\u0003_.PAGESETUP ")),
            ("Print Preview", new Raw("\u0003\u0003_.PREVIEW ")),
            ("Print", new Raw("\u0003\u0003_.PLOT ")),
            (null, null),
            ("Preferences...", Soon("Preferences — 4단계에서(글씨 크기 · 소수 자리)")),
            (null, null),
            ("Exit  (EPANET 모드 끄기)", C("DHEPANET"))));
        rows.Items.Add(Menu("Edit",
            ("Copy To...", new Raw("_.COPYCLIP ")),
            (null, null),
            ("Select Object", new Raw("\u0003\u0003")),
            ("Select Vertex", Soon("Select Vertex — 3단계에서")),
            ("Select Region", new Raw("\u0003\u0003")),
            ("Select All", new Raw("\u0003\u0003_.AI_SELALL ")),
            (null, null),
            ("Group Edit...", Soon("Group Edit — 3단계에서(영역을 잡아 한꺼번에 고치기)"))));
        rows.Items.Add(Menu("View",
            ("Dimensions...", Soon("Dimensions — 지도 치수는 도면 좌표가 대신함")),
            ("Backdrop", Soon("Backdrop — 배경은 도면이 대신함(위성지도는 DH 관로의 배경)")),
            (null, null),
            ("Pan", new Raw("'_.PAN ")),
            ("Zoom In", new Raw("'_.ZOOM 2X ")),
            ("Zoom Out", new Raw("'_.ZOOM .5X ")),
            ("Full Extent", new Raw("'_.ZOOM _E ")),
            (null, null),
            ("Find...", C("DHEPAFIND")),
            ("Query...", Soon("Query — 4단계에서")),
            (null, null),
            ("Overview Map", Soon("Overview Map — 캐드의 화면이 대신함")),
            ("Legends", Soon("Legends — 브라우저의 Map 탭에서 구간을 고침")),
            ("Toolbars", Soon("Toolbars — 이 탭이 도구줄")),
            (null, null),
            ("Options...", Soon("Map Options — 4단계에서(기호 크기 · 글씨 · 화살표)"))));
        rows.Items.Add(Menu("Project",
            ("Summary...", C("DHEPAINFO", new() { ["what"] = "summary" })),
            ("Defaults...", Soon("Defaults — 3단계에서(이름 머리글 · 처음 값)")),
            ("Calibration Data...", Soon("Calibration Data — 5단계에서")),
            (null, null),
            ("Analysis Options...", C("DHEPAOPT")),
            ("Run Analysis", C("DHEPARUN"))));
        rows.Items.Add(Menu("Report",
            ("Status", C("DHEPAINFO", new() { ["what"] = "status" })),
            ("Energy", Soon("Energy Report — 5단계에서")),
            ("Calibration", Soon("Calibration Report — 5단계에서")),
            ("Reaction", Soon("Reaction Report — 5단계에서")),
            ("Full...", Soon("Full Report — 4단계에서")),
            (null, null),
            ("Graph...", Soon("Graph — 4단계에서")),
            ("Table...", Soon("Table — 4단계에서")),
            (null, null),
            ("Options...", Soon("Report Options — 4단계에서"))));
        rows.Items.Add(Menu("Window",
            ("Arrange", Soon("Arrange — 창은 캐드가 관리함")),
            ("Close All", Soon("Close All — 창은 캐드가 관리함"))));
        rows.Items.Add(Menu("Help",
            ("Help Topics", Soon("Help Topics — EPANET 2.2 사용 설명서(참고자료)의 내용과 같음")),
            ("Units", C("DHEPAINFO", new() { ["what"] = "units" })),
            ("Tutorial", Soon("Tutorial — 준비 중")),
            (null, null),
            ("About...", C("DHPIPEABOUT"))));
        rows.Items.Add(new RibbonRowBreak());
        foreach (var it in new RibbonItem[]
        {
            Tool("std_00", "New", "새 프로젝트 — 여기서는 도면이 곧 프로젝트(새 도면은 캐드의 «새로 만들기»)", Soon("New — 도면이 곧 프로젝트 · 새 도면은 캐드의 «새로 만들기»")),
            Tool("std_01", "Open", "자료 불러오기 — 기존 관 SHP · 계량기 SHP · 도면의 선(자료 준비 창)", C("DHEPAPREP")),
            Tool("std_02", "Save", "저장 — 관망 자료는 도면 안에 저장됨(도면 저장)", new Raw("\u0003\u0003_.QSAVE ")),
            Tool("std_03", "Print", "인쇄 — 캐드의 플롯", new Raw("\u0003\u0003_.PLOT ")),
            Sep(),
            Tool("std_04", "Copy", "Copy To — 고른 객체를 클립보드로(캐드의 복사)", new Raw("_.COPYCLIP ")),
            Tool("std_05", "Delete", "Delete — 고른 객체를 지움", C("DHEPADEL")),
            Tool("std_06", "Find", "Find — 이름(ID)으로 절점 · 관을 찾아 그 자리로", C("DHEPAFIND")),
            Sep(),
            Tool("std_07", "Run", "Run Analysis — 지금의 노선 · 종단 · 넣은 값으로 해석", C("DHEPARUN")),
            Sep(),
            Tool("std_08", "Query", "Query — 조건에 맞는 객체 찾기", Soon("Query — 4단계(결과 보기)에서")),
            Tool("std_09", "Graph", "Graph — 그래프", Soon("Graph — 4단계(결과 보기)에서")),
            Tool("std_10", "Table", "Table — 표", Soon("Table — 4단계(결과 보기)에서")),
            Tool("std_11", "Options", "Options — 브라우저의 Options › Hydraulics", C("DHEPAOPT")),
            Sep(),
            Tool("map_00", "Select Object", "객체 고르기 — 캐드의 고르기(돌던 명령을 끝냄)", new Raw("\u0003\u0003")),
            Tool("map_01", "Select Vertex", "꺾인 점 고르기", Soon("Select Vertex — 3단계에서")),
            Tool("map_02", "Select Region", "영역 고르기 — 캐드의 창 고르기(빈 곳에서 끌기)", new Raw("\u0003\u0003")),
            Tool("map_03", "Pan", "Pan — 화면 옮기기", new Raw("'_.PAN ")),
            Tool("map_04", "Zoom In", "Zoom In — 확대", new Raw("'_.ZOOM 2X ")),
            Tool("map_05", "Zoom Out", "Zoom Out — 축소", new Raw("'_.ZOOM .5X ")),
            Tool("map_06", "Full Extent", "Full Extent — 전체 보기", new Raw("'_.ZOOM _E ")),
            Sep(),
            Tool("map_07", "Add Junction", "절점을 찍음 — 관 위를 찍으면 그 관을 나눔", C("DHEPAADD", new() { ["kind"] = "J" })),
            Tool("map_08", "Add Reservoir", "배수지(수두 고정 점)를 찍음 — Total Head 는 브라우저에서", C("DHEPAADD", new() { ["kind"] = "R" })),
            Tool("map_09", "Add Tank", "탱크", Soon("Add Tank — 3단계에서")),
            Tool("map_10", "Add Pipe", "관을 그림 — 시작 절점 · 꺾인 점들 · 끝 절점(Enter 로 끝)", C("DHEPAADD", new() { ["kind"] = "P" })),
            Tool("map_11", "Add Pump", "펌프", Soon("Add Pump — 3단계에서")),
            Tool("map_12", "Add Valve", "밸브", Soon("Add Valve — 3단계에서")),
            Tool("map_13", "Add Label", "라벨", Soon("Add Label — 3단계에서")),
        }) rows.Items.Add(it);
        Panel("EPANET", rows);
        // 우리가 더한 것 — EPANET 부분과 섞지 않고 따로
        Panel("DH 관로",
            Btn("다시 읽기", "지금의 노선 · 종단 · 저장된 관망으로 관망도를 다시 만듦", "pick", "DHEPAREFRESH"),
            Btn("INP 생성", "지금 관망을 EPANET 입력 파일(.inp)로 내보냄 — EPANET 에서 그대로 열림", "sheet", "DHEPAINP"),
            Btn("EPANET\n모드 끄기", "탭 · 브라우저 · 모형의 관망 객체를 모두 없앰(자료는 도면에 남음)", "del", "DHEPANET"));
        if (!_sizeHooked)
        {
            _sizeHooked = true;
            try { ComponentManager.Ribbon.SizeChanged += (_, _) => Center(); } catch { }
        }
        Center();
        return tab;
    }

    // ───────────────────────────────────────────────────────── 따라가기(선택 · 도면 바꿈 · 미룬 저장 / 그리기)
    private static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        var dm = AcadApp.DocumentManager;
        dm.DocumentActivated += (_, _) => { _selDirty = true; };
        dm.DocumentToBeDestroyed += (_, e) => { _on.Remove(e.Document); _checked.Remove(e.Document); };
        dm.DocumentCreated += (_, e) => Watch(e.Document);
        foreach (Document d in dm) Watch(d);
        AcadApp.Idle += OnIdle;
    }

    private static readonly HashSet<Document> _watched = new();
    private static void Watch(Document d)
    {
        if (!_watched.Add(d)) return;
        try { d.ImpliedSelectionChanged += (_, _) => _selDirty = true; } catch { }
    }

    /// <summary>애드인이 올라올 때 부른다 — 모드를 켠 채 저장한 도면을 열면 이어 간다.</summary>
    internal static void Init() => Hook();

    private static Document? _shownFor;

    private static void OnIdle(object? sender, EventArgs e)
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            bool quiet;
            try { quiet = doc.Editor.IsQuiescent; } catch { return; }
            if (!quiet) return;
            // 모드를 켠 채 저장한 도면을 열었다 → 이어 간다
            if (_checked.Add(doc))
            {
                string flag = "";
                try { flag = PipeStore.GetText(doc.Database, FlagKey); } catch { }
                if (flag == "1") { Send("DHEPANET", new() { ["on"] = "1" }); return; }
            }
            var s = Of(doc);
            // 도면을 바꾸면 그 도면의 모드 상태로 탭 · 브라우저를 맞춘다(작업공간을 바꿔 탭이 사라졌을 때도)
            // 리본이 닫혀 있으면(RIBBONCLOSE) 탭을 맞출 수 없다 — 그때는 도면이 바뀔 때만 본다(안 그러면 한가할 때마다 헛돈다)
            var ribbon = ComponentManager.Ribbon;
            bool tabThere = ribbon?.FindTab(TabId) != null;
            if (!ReferenceEquals(_shownFor, doc) || (ribbon != null && (s != null) != tabThere))
            {
                _shownFor = doc;
                ShowUi(s != null);
                if (s != null) _browser?.Reload();
            }
            if (s == null) return;
            // 확대 · 축소 뒤: 절점 기호를 지금 화면에 맞는 크기로
            double vnow = ViewSize();
            if (!s.DrawDirty && vnow > 0 && s.DrawnView > 0 && (vnow / s.DrawnView >= 1.12 || vnow / s.DrawnView <= 0.89))
                using (doc.LockDocument()) ResizeNodes(doc, s);
            if (s.DrawDirty || s.SaveDirty)
            {
                using (doc.LockDocument())
                {
                    if (s.SaveDirty) { s.SaveDirty = false; HydroOps.Save(doc.Database, s.P); }
                    if (s.DrawDirty) Draw(doc, s);
                }
            }
            if (_selDirty)
            {
                _selDirty = false;
                var r = doc.Editor.SelectImplied();
                if (r.Status == PromptStatus.OK && r.Value != null && r.Value.Count >= 1)
                {
                    using var tr = doc.Database.TransactionManager.StartOpenCloseTransaction();
                    foreach (ObjectId id in r.Value.GetObjectIds())
                    {
                        if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                        using var xd = ent.GetXDataForApplication(IdApp);
                        if (xd == null) continue;
                        string tag = "";
                        foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t) tag = t;
                        if (tag.Length > 2) { _browser?.SelectTag(tag); break; }
                    }
                    tr.Commit();
                }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 한가할 때 일 — " + ex.Message); }
    }

    /// <summary>브라우저의 목록에서 고른 객체로 화면을 옮기고 모형에서 골라 보인다.</summary>
    internal static void GoTo(string tag)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        var s = Of(doc);
        if (doc == null || s == null) return;
        try
        {
            using (doc.LockDocument())
            {
                if (!s.Ent.TryGetValue(tag, out var id) || id.IsNull || id.IsErased) return;
                P2? at = null;
                if (tag.StartsWith("N:", StringComparison.Ordinal))
                {
                    var n = s.Built?.Net.Node(tag[2..]);
                    if (n != null) at = new P2(n.X, n.Y); else if (s.LooseIds.TryGetValue(tag[2..], out var q)) at = q;
                }
                else if (s.Built != null)
                {
                    int k = s.Built.Net.Pipes.FindIndex(p => p.Id == tag[2..]);
                    if (k >= 0) { var rp = s.Raw.Pipes[s.Built.PipeOf[k]]; var a = rp.Pts[(rp.Pts.Count - 1) / 2]; var b = rp.Pts[(rp.Pts.Count - 1) / 2 + 1]; at = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2); }
                }
                if (at is P2 c) HydroOps.ZoomTo(doc, c.X, c.Y, 80);
                try { doc.Editor.SetImpliedSelection(new[] { id }); } catch { }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 객체로 가기 — " + ex.Message); }
    }

    internal static void ReloadBrowser() { if (!PipeLog.Headless) _browser?.Reload(); }
    internal static void ShowOptions() => _browser?.SelectTag("O:Hydraulics");
    internal static void SelectInBrowser(string tag) { if (!PipeLog.Headless) _browser?.SelectTag(tag); }
}
