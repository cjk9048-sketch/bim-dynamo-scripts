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

/// <summary>
/// 명령(묻는 쪽). 실제 일은 <see cref="Ops"/> 가 한다.
/// 알림 글은 단답형: «~ 없음 → 할 일».
/// </summary>
public sealed class PipeCommands
{
    private static Document Doc => AcadApp.DocumentManager.MdiActiveDocument;

    internal static void Say(string text)
    {
        try { Doc?.Editor.WriteMessage("\n[DH 관로] " + text + "\n"); } catch { }
    }

    /// <summary>명령 하나를 감싼다: 오류를 한 줄로 알리고 기록에 남긴다.</summary>
    private static void Run(string name, Action<Document> body)
    {
        var doc = Doc;
        if (doc == null) return;
        _args = PipeArgs.Take();
        // ★[JACK 1130] 설치본은 원지반 · 평면 단계만 — 그 밖의 명령은 직접 쳐도 안 돈다(화면 없는 시험은 그대로)
        if (PipeStage.PlanOnly && !PipeLog.Headless)
        {
            string cmd = "";
            try { cmd = doc.CommandInProgress ?? ""; } catch { }
            if (PipeStage.Blocked.Contains(cmd)) { _args = null; Say("준비 중 — 이번 판은 원지반 · 평면 단계만"); return; }
        }
        try
        {
            body(doc);
            // 종단뷰가 있는 노선은 명령 뒤에 곡관 라벨(수평 · 수직)을 다시 그린다 — 노선 · 관 · 이음이 바뀌면 라벨도 따라간다
            try
            {
                if (!PipeLog.Headless) ProfileMarks.Watch(doc);
                var cur = PipeStore.Current(doc.Database);
                if (cur != null && Ops.ProfileViews(doc.Database, cur).Count > 0) ProfileMarks.Draw(doc, cur);
            }
            catch (System.Exception ex) { PipeLog.Line($"[{name}] 종단 라벨 — {ex.Message}"); }
        }
        catch (Cancelled) { }
        catch (InvalidOperationException ex) { Say(ex.Message); PipeLog.Line($"[{name}] 못 함 — {ex.Message}"); }
        catch (System.Exception ex) { Say("원인: " + ex.Message); PipeLog.Line($"[{name}] 오류 — {ex}"); }
        finally { _args = null; if (!PipeLog.Headless) RefreshPanels(); }
    }

    /// <summary>도킹 창 다시 읽기 — 화면 없는 Civil 에는 도킹 창 부품(AcWindows)이 없어 이 함수 자체를 안 부른다.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void RefreshPanels() { try { PipePalette.RefreshSoon(); } catch { } try { TrenchSpanWindow.RefreshSoon(); } catch { } }

    /// <summary>
    /// [터파기 구간 설정] 창이 고른 구간을 도면에 보인다 — 굵은 선(임시 그림) + zoom 이면 화면을 그 구간으로.
    /// xy = x, y, x, y …(평면 좌표).
    /// </summary>
    internal static void ShowSpan(double[] xy, bool zoom)
    {
        var doc = Doc;
        if (doc == null || xy.Length < 4) return;
        if (zoom)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (int i = 0; i + 1 < xy.Length; i += 2) { x0 = Math.Min(x0, xy[i]); x1 = Math.Max(x1, xy[i]); y0 = Math.Min(y0, xy[i + 1]); y1 = Math.Max(y1, xy[i + 1]); }
            double pad = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.25, 10);
            try { using (doc.LockDocument()) ZoomTo(doc, new Extents3d(new Point3d(x0 - pad, y0 - pad, 0), new Point3d(x1 + pad, y1 + pad, 0))); }
            catch (System.Exception ex) { PipeLog.Line("[화면] 구간으로 — " + ex.Message); }
        }
        PipePreview.Span(xy);
    }

    /// <summary>
    /// 도킹 창이 넘긴 값(JACK 1130 «모든 기능이 도킹 창에») — 있으면 명령줄에서 묻지 않는다:
    /// 창이 준 값은 그대로 · 안 준 값은 기본값. 도면에서 찍는 것(점 · 선)만 마우스로 남는다. 명령줄에 직접 친 명령은 예전처럼 묻는다.
    /// </summary>
    [ThreadStatic] private static Dictionary<string, string>? _args;
    private static bool FromPanel => _args != null;
    private static string? Arg(string key) => _args != null && _args.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
    private static double? ArgNum(string key)
        => Arg(key) is string t && double.TryParse(t.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;

    private static RouteData NeedRoute(Document doc)
        => PipeStore.Current(doc.Database) ?? throw new InvalidOperationException("노선 없음 → [노선 만들기]");

    private static string Sta(RouteData r, double s) => "No." + StationPlan.Name(s, r.Std.StationInterval);

    /// <summary>명령을 끊고 나간다(ESC) — <see cref="Run"/> 이 조용히 받는다.</summary>
    private sealed class Cancelled : System.Exception { }

    /// <summary>평면에서 한 점을 찍어 노선의 측점으로. Enter = null(기본값을 쓰라는 뜻) · ESC = 명령을 끊는다.</summary>
    private static double? PickStation(Document doc, PlanLine plan, RouteData r, string prompt, double s0, double s1)
    {
        var ppo = new PromptPointOptions("\n" + prompt) { AllowNone = true };
        var ppr = doc.Editor.GetPoint(ppo);
        if (ppr.Status == PromptStatus.Cancel || ppr.Status == PromptStatus.Error) throw new Cancelled();
        if (ppr.Status != PromptStatus.OK) return null;
        var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
        var (s, off) = plan.Project(new P2(w.X, w.Y));
        s = Math.Clamp(s, s0, s1);
        Say($"{Sta(r, s)} (노선에서 {Math.Abs(off):0.0} m)");
        return s;
    }

    private static string? Keyword(Document doc, string key, string message, string def, params (string Key, string Text)[] items)
    {
        if (FromPanel) return Arg(key) is string a && items.Any(x => x.Key == a) ? a : def;
        var pko = new PromptKeywordOptions("\n" + message) { AllowNone = true };
        foreach (var (k, t) in items) pko.Keywords.Add(k, k, $"{t}({k})");
        pko.Keywords.Default = def;
        var r = doc.Editor.GetKeywords(pko);
        if (r.Status == PromptStatus.None) return def;
        return r.Status == PromptStatus.OK ? r.StringResult : null;
    }

    private static double? Number(Document doc, string key, string message, double def, bool allowZero = true)
    {
        if (FromPanel) return ArgNum(key) is double a && a >= 0 && (allowZero || a > 0) ? a : def;
        var o = new PromptDoubleOptions("\n" + message) { DefaultValue = def, UseDefaultValue = true, AllowNegative = false, AllowZero = allowZero, AllowNone = true };
        var r = doc.Editor.GetDouble(o);
        if (r.Status == PromptStatus.None) return def;
        return r.Status == PromptStatus.OK ? r.Value : null;
    }

    private static readonly (string Key, string Text)[] MethodKeys =
    {
        ("O", "Open Cut"), ("S", "조립식"), ("T", "조절식"), ("H", "H파일"), ("P", "시트파일"), ("R", "하천횡단"), ("J", "추진"),
    };

    private static MethodKind KindOf(string key) => key switch
    {
        "S" => MethodKind.ShoreSk, "T" => MethodKind.ShoreTs, "H" => MethodKind.HPile, "P" => MethodKind.SheetPile,
        "R" => MethodKind.RiverOpen, "J" => MethodKind.Jacking, _ => MethodKind.Open,
    };

    // ================================================================ 창 · 정보
    [CommandMethod("DH_PIPE", "DHPIPE", CommandFlags.Session)]
    public void OpenPalette() { try { PipePalette.Show(); } catch (System.Exception ex) { Say("원인: " + ex.Message); PipeLog.Line("[창] " + ex); } }

    [CommandMethod("DH_PIPE", "DHPIPEABOUT", CommandFlags.Modal)]
    public void About()
    {
        Say($"{PipeSettings.ProductName} {PipeSettings.Version} · 기록 {PipeLog.FilePath}");
        try { if (!PipeLog.Headless) AboutWindow.ShowIt(); } catch (System.Exception ex) { PipeLog.Line("[정보] " + ex.Message); }
    }

    // ================================================================ ① 원지반
    [CommandMethod("DH_PIPE", "DHPIPESURF", CommandFlags.Modal)]
    public void PickSurface() => Run("원지반", doc =>
    {
        var db = doc.Database;
        var list = RouteBuilder.Surfaces(db);
        if (list.Count == 0) throw new InvalidOperationException("원지반(TIN 지표면) 없음 → 먼저 만들기");
        ObjectId pick = list[0].Id;
        if (Arg("surf") is string want)
        {
            if (list.All(x => x.Name != want)) throw new InvalidOperationException("그 지표면 없음 → [새로 고침]");
            pick = list.First(x => x.Name == want).Id;
        }
        else if (list.Count > 1 && !FromPanel)
        {
            var sb = new StringBuilder("지표면:");
            for (int i = 0; i < list.Count; i++) sb.Append($"\n  {i + 1}. {list[i].Name}");
            Say(sb.ToString());
            var o = new PromptIntegerOptions("\n원지반 번호") { LowerLimit = 1, UpperLimit = list.Count, DefaultValue = 1, UseDefaultValue = true, AllowNone = true };
            var r = doc.Editor.GetInteger(o);
            if (r.Status != PromptStatus.OK && r.Status != PromptStatus.None) return;
            pick = list[(r.Status == PromptStatus.OK ? r.Value : 1) - 1].Id;
        }
        string handle = CivilUtil.Handle(pick);
        PipeStore.SetText(db, "SURFACE", handle);       // 도면 안에(레지스트리에 두면 다른 도면의 같은 손잡이와 섞인다 — 검토 보통)
        var route = PipeStore.Current(db);
        if (route != null) { route.SurfaceHandle = handle; PipeStore.Save(db, route); }
        Say("원지반 = " + list.First(s => s.Id == pick).Name);
    });

    // ================================================================ ② 노선
    [CommandMethod("DH_PIPE", "DHPIPEROUTE", CommandFlags.Modal)]
    public void MakeRoute() => Run("노선", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var surfs = RouteBuilder.Surfaces(db);
        if (surfs.Count == 0) throw new InvalidOperationException("원지반(TIN 지표면) 없음 → 먼저 만들기");
        var peo = new PromptEntityOptions("\n노선으로 쓸 폴리선 선택: ");
        peo.SetRejectMessage("\n폴리선 · 선만.");
        peo.AddAllowedClass(typeof(Polyline), false);
        peo.AddAllowedClass(typeof(Polyline2d), false);
        peo.AddAllowedClass(typeof(Polyline3d), false);
        peo.AddAllowedClass(typeof(Line), false);
        var per = ed.GetEntity(peo);
        if (per.Status != PromptStatus.OK) return;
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
        // 원지반: 지금 노선이 쓰던 것 · 마지막에 고른 것 · 하나뿐이면 그것
        ObjectId surf = CivilUtil.FromHandle(db, PipeStore.GetText(db, "SURFACE"));
        if (surf.IsNull || surfs.All(s => s.Id != surf)) surf = surfs.Count == 1 ? surfs[0].Id : ObjectId.Null;
        var log = new StringBuilder();
        var route = Ops.CreateRoute(doc, per.ObjectId, surf, name, log);
        try { Ops.DrawMarks(doc, route); } catch { }        // 측점 눈금 · 이름
        route.Runs[0].Pipe = PipeCatalog.Make(mat == "S" ? "SP" : "DCIP", dia);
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
        Say(log.ToString().TrimEnd() + $" · {route.Runs[0].Pipe.Name}" + snapMsg + (surf.IsNull ? " · 원지반 여럿 → [지표면 고르기]" : ""));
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
        try { Ops.DrawMarks(doc, route); } catch { }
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
                    catch { }
                }
                if (pts.Count >= (area != null ? 3 : 2) && !Ops.AddExisting(db, k, pts.Select(p => new Point2d(p.X, p.Y)).ToList(), h, w).IsNull)
                {
                    made++;
                    try { doc.TransactionManager.QueueForGraphicsFlush(); doc.TransactionManager.FlushGraphics(); ed.UpdateScreen(); } catch { }
                }
                else if (pts.Count > 0) Say(area != null ? "점 3개 이상 필요" : "점 2개 이상 필요");
                if (cancel || pts.Count == 0) break;          // 첫 점에서 Enter = 끝 · 여러 개를 이어 그린다
            }
        }
        if (made > 0 && PipeStore.Current(db) is { } route) { try { Ops.DrawMarks(doc, route); } catch { } }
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
            catch { }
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
        try { Ops.DrawMarks(doc, route); } catch { }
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
        try { Ops.DrawMarks(doc, route); } catch { }
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var bp = DH.Pipe.Core.Fitting.BendPlan.Evaluate(route, b.Ctx.Plan).FirstOrDefault(x => x.Key == key);
        Say(bp == null ? "그 굽은 점 없음 → [새로 고침]" : $"IP.{bp.Ip} = {bp.Verdict.Text}");
    });

    /// <summary>화면을 그 범위로 옮긴다(모형 · 평면 보기).</summary>
    private static void ZoomTo(Document doc, Extents3d? ext)
    {
        if (ext == null || PipeLog.Headless) return;
        try
        {
            var e = ext.Value;
            double w = e.MaxPoint.X - e.MinPoint.X, h = e.MaxPoint.Y - e.MinPoint.Y;
            if (w <= 0 || h <= 0) return;
            if (!string.Equals(LayoutManager.Current.CurrentLayout, "Model", StringComparison.OrdinalIgnoreCase)) LayoutManager.Current.CurrentLayout = "Model";
            using var v = doc.Editor.GetCurrentView();
            // 보기의 가운데 · 크기는 화면 좌표(DCS)다 — 보기 기준점(Target)이 원점이 아니거나 보기가 돌아가 있으면 도면 좌표와 다르다.
            //   도면 좌표를 그대로 넣으면 엉뚱한 곳으로 간다(JACK 1130 «화면이 이상한 곳으로 가서 꼭 Z E 를 해야»)
            var toDcs = (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var c in new[] { e.MinPoint, new Point3d(e.MaxPoint.X, e.MinPoint.Y, 0), e.MaxPoint, new Point3d(e.MinPoint.X, e.MaxPoint.Y, 0) })
            {
                var d = new Point3d(c.X, c.Y, 0).TransformBy(toDcs);
                x0 = Math.Min(x0, d.X); y0 = Math.Min(y0, d.Y); x1 = Math.Max(x1, d.X); y1 = Math.Max(y1, d.Y);
            }
            v.CenterPoint = new Point2d((x0 + x1) / 2, (y0 + y1) / 2);
            v.Height = (y1 - y0) * 1.12;
            v.Width = (x1 - x0) * 1.12;
            doc.Editor.SetCurrentView(v);
        }
        catch (System.Exception ex) { PipeLog.Line("[화면] 옮기기 — " + ex.Message); }
    }

    /// <summary>
    /// 평면이든 종단뷰든 한 점을 찍어 측점으로 — 종단뷰 안을 찍었으면 그 측점, 아니면 노선에 내린 발.
    /// 있는 측점 가까이(측점 간격의 1/10 · 0.2 ~ 2 m) 찍으면 그 측점에 맞춘다. 아니면 찍은 자리 — 공법 경계는 저절로 새 측점이 된다.
    /// </summary>
    private static double? PickSpanEnd(Document doc, RouteData route, Built b, IReadOnlyList<double> stations, string prompt)
    {
        var ppr = doc.Editor.GetPoint(new PromptPointOptions("\n" + prompt) { AllowNone = true });
        if (ppr.Status == PromptStatus.Cancel || ppr.Status == PromptStatus.Error) throw new Cancelled();
        if (ppr.Status != PromptStatus.OK) return null;
        var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
        double s = double.NaN;
        using (var tr = doc.Database.TransactionManager.StartTransaction())
        {
            foreach (ObjectId vid in Ops.ProfileViews(doc.Database, route))
            {
                var pv = (Autodesk.Civil.DatabaseServices.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
                double s1 = 0, e1 = 0, pad = Math.Max(1.0, (pv.ElevationMax - pv.ElevationMin) * 0.5);
                if (!pv.FindStationAndElevationAtXY(w.X, w.Y, ref s1, ref e1) || s1 < pv.StationStart - 1e-6 || s1 > pv.StationEnd + 1e-6) continue;
                if (e1 < pv.ElevationMin - pad || e1 > pv.ElevationMax + pad) continue;
                s = s1 - b.StaBase;
                break;
            }
            tr.Commit();
        }
        bool inProf = !double.IsNaN(s);
        if (!inProf) s = b.Ctx.Plan.Project(new P2(w.X, w.Y)).Item1;
        s = Math.Clamp(s, b.S0, b.S1);
        double snapped = SnapStation(s, stations, route.Std.StationInterval);
        Say($"{Sta(route, snapped)} · {(inProf ? "종단" : "평면")}에서 찍음 · {(Math.Abs(snapped - s) > 1e-9 || stations.Any(x => Math.Abs(x - s) < 1e-6) ? "있는 측점" : "새 측점")}");
        return snapped;
    }

    /// <summary>있는 측점 가까이면 그 측점 · 아니면 그대로.</summary>
    internal static double SnapStation(double s, IReadOnlyList<double> stations, double interval)
    {
        double best = s, bd = Math.Clamp(interval * 0.1, 0.2, 2.0);
        foreach (double x in stations) { double d = Math.Abs(x - s); if (d < bd) { bd = d; best = x; } }
        return best;
    }

    /// <summary>종단뷰 안의 한 점을 찍어 그 측점(우리 측점)을 받는다.</summary>
    private static double? PickStationInProfile(Document doc, RouteData route, Built b, string prompt)
    {
        var ppr = doc.Editor.GetPoint(new PromptPointOptions("\n" + prompt) { AllowNone = true });
        if (ppr.Status == PromptStatus.None) return null;
        if (ppr.Status != PromptStatus.OK) throw new Cancelled();
        var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
        using var tr = doc.Database.TransactionManager.StartTransaction();
        double sta = 0, elev = 0;
        bool ok = false;
        // 종단도가 여러 장이면 찍은 점이 든 장을 찾는다
        foreach (ObjectId vid in Ops.ProfileViews(doc.Database, route))
        {
            var pv = (Autodesk.Civil.DatabaseServices.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
            double s1 = 0, e1 = 0;
            if (!pv.FindStationAndElevationAtXY(w.X, w.Y, ref s1, ref e1) || s1 < pv.StationStart - 1e-6 || s1 > pv.StationEnd + 1e-6) continue;
            sta = s1; elev = e1; ok = true;
            break;
        }
        tr.Commit();
        if (!ok) throw new InvalidOperationException("종단뷰 밖 → 종단뷰 안에서 찍기");
        return Math.Clamp(sta - b.StaBase, b.S0, b.S1);
    }

    /// <summary>
    /// 종단뷰의 곡관 라벨(수평 · 수직)을 다시 그린다 — 창에서 이음 형식을 바꾸면 그 값으로.
    /// 평소에는 종단(PVI) · 노선이 바뀔 때 저절로 다시 그려진다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEPROFMARKS", CommandFlags.Modal)]
    public void ProfMarks() => Run("곡관 라벨", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (Arg("joint") is string j)
        {
            route.Std.Joint = j == "T" ? DH.Pipe.Core.Fitting.JointKind.Tyton : DH.Pipe.Core.Fitting.JointKind.KpMechanical;
            PipeStore.Save(db, route);
        }
        if (Arg("notes") is string nt) { route.Std.SheetNotes = nt.Replace("|", "\n"); PipeStore.Save(db, route); }
        string refMsg = "";
        if (Arg("ref") is string rf) refMsg = Ops.SetProfileRef(doc, route, rf == "T" ? 2 : rf == "C" ? 1 : 0) + " · ";
        if (Ops.ProfileViews(db, route).Count == 0) { if (refMsg.Length > 0) { Say(refMsg.TrimEnd(' ', '·')); return; } throw new InvalidOperationException("종단뷰 없음 → [종단 만들기]"); }
        int n = ProfileMarks.Draw(doc, route);
        Say(refMsg + $"곡관 라벨 {n}개(수평 · 수직) · 이음 {DH.Pipe.Core.Fitting.FittingCatalog.JointName(route.Std.Joint)}");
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
        try { Ops.DrawMarks(doc, route); } catch { }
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
        try { Ops.DrawMarks(doc, route); } catch { }
        Say($"분기 지움 · 남은 것 {route.Tees.Count}");
    });

    private static readonly (string Key, string Text)[] ApptKeys = { ("G", "제수밸브"), ("A", "공기밸브"), ("D", "이토밸브"), ("H", "소화전") };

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
            route.Appts.Add(new Appurtenance { Sta = s.Value, Kind = kind, Auto = false, Reason = inProf ? "종단에서 넣음" : "평면에서 넣음" });
            route.Appts = route.Appts.OrderBy(x => x.Sta).ToList();
            PipeStore.Save(db, route);
            try { Ops.DrawMarks(doc, route); } catch { }
            // ★[JACK 1130 «단추를 누르고 종단에 찍으면 바로 반영되게»] 찍을 때마다 종단도(기호 · 라벨)를 바로 다시 그리고 화면을 새로 고친다 — 명령이 끝나기를 기다리지 않는다
            try { ProfileMarks.Draw(doc, route); } catch (System.Exception ex) { PipeLog.Line("[밸브] 종단 다시 그리기 — " + ex.Message); }
            try { doc.TransactionManager.QueueForGraphicsFlush(); doc.TransactionManager.FlushGraphics(); doc.Editor.UpdateScreen(); } catch { }
            n++;
            doc.Editor.WriteMessage($"\n{Appurtenance.NameOf(kind)} No.{StationPlan.Name(s.Value, route.Std.StationInterval)} 넣음");
        }
        if (n > 0) Say($"{Appurtenance.NameOf(kind)} {n}곳 넣음 · 부속 모두 {route.Appts.Count}");
    });

    [CommandMethod("DH_PIPE", "DHPIPEAPPTDEL", CommandFlags.Modal)]
    public void DelAppt() => Run("밸브 지우기", doc =>
    {
        var db = doc.Database;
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
        try { Ops.DrawMarks(doc, route); } catch { }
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
        try { Ops.DrawMarks(doc, route); } catch { }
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

    // ================================================================ 지장물(JACK 1130): SHP 가져오기 · 그리기
    /// <summary>지장물 선의 레이어 — 종류마다.</summary>
    private static (string Layer, short Color) ObstLayer(string kind) => (PipeLayers.Obst + "-" + kind, kind switch
    {
        "상수" => (short)5, "하수" => (short)30, "우수" => (short)4, "가스" => (short)2, "통신" => (short)3, "전력" => (short)1, _ => (short)8,
    });

    /// <summary>선(점 목록)이 노선과 만나는 곳마다 지장물을 더한다. 더한 수를 돌려준다.</summary>
    private static int AddCrossings(RouteData route, Built b, IReadOnlyList<P2> pts, Obstacle proto, double? topElev)
    {
        int n = 0;
        foreach (double s in b.Ctx.Plan.Crossings(pts))
        {
            if (s < b.S0 || s > b.S1) continue;
            if (route.Obstacles.Any(o => Math.Abs(o.Sta - s) < 0.05 && o.Kind == proto.Kind)) continue;
            route.Obstacles.Add(new Obstacle { Sta = s, Kind = proto.Kind, Width = proto.Width, Height = proto.Height, Round = proto.Round, Depth = proto.Depth, TopElev = topElev });
            n++;
        }
        return n;
    }

    /// <summary>
    /// 지하시설물 SHP(선) → 평면에 그 종류의 레이어로 그리고, 노선과 만나는 곳마다 지장물.
    /// 관경 · 깊이는 SHP 의 칸에서(창에서 고른 칸) — 값이 없는 줄은 창의 값. 좌표는 파일 값 그대로(도면과 같은 좌표계여야 한다).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEOBSTSHP", CommandFlags.Modal)]
    public void ObstaclesFromShp() => Run("지장물 SHP", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? path = Arg("path");
        if (path == null)
        {
            var r = doc.Editor.GetFileNameForOpen(new PromptOpenFileOptions("\n지하시설물 SHP 고르기") { Filter = "SHP (*.shp)|*.shp" });
            if (r.Status != PromptStatus.OK) return;
            path = r.StringResult;
        }
        if (!File.Exists(path)) throw new InvalidOperationException("SHP 파일 없음");
        var proto = AskObstacle(doc);
        if (proto == null) return;
        DH.Pipe.Core.Export.ShapeFile sf;
        try { sf = DH.Pipe.Core.Export.ShapeFile.Read(path); }
        catch (System.Exception ex) { throw new InvalidOperationException("SHP 못 읽음 — " + ex.Message); }
        if (!sf.IsLine) throw new InvalidOperationException("선 SHP 아님(점 · 기타) → 관로 선 SHP");
        string? fDia = Arg("fdia"), fDep = Arg("fdep");
        double diaUnit = Arg("diaunit") == "m" ? 1.0 : 0.001;          // 관경 칸의 단위(기본 mm)
        // 노선 둘레(테두리 + 200 m) 안의 선만 그린다 — 시 전체 SHP 를 통째로 도면에 넣지 않게
        double x0 = b.Ctx.Plan.Pts.Min(p => p.X) - 200, x1 = b.Ctx.Plan.Pts.Max(p => p.X) + 200;
        double y0 = b.Ctx.Plan.Pts.Min(p => p.Y) - 200, y1 = b.Ctx.Plan.Pts.Max(p => p.Y) + 200;
        int drawn = 0, added = 0, withZ = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var (layer, color) = ObstLayer(proto.Kind);
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, layer, color);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            foreach (var rec in sf.Records)
            {
                var one = new Obstacle { Kind = proto.Kind, Round = proto.Round, Width = proto.Width, Height = proto.Height, Depth = proto.Depth };
                if (sf.Number(rec, fDia) is double d && d > 0) { one.Round = true; one.Width = one.Height = d * diaUnit; }
                if (sf.Number(rec, fDep) is double dep && dep > 0) one.Depth = dep;
                foreach (var part in rec.Parts)
                {
                    if (part.Count < 2 || !part.Any(p => p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1)) continue;
                    var pl = new Polyline { LayerId = lay };
                    for (int i = 0; i < part.Count; i++) pl.AddVertexAt(i, new Point2d(part[i].X, part[i].Y), 0, 0, 0);
                    // 높이(Z)가 든 SHP 면 그 높이를 윗면 표고로(0 은 «없음»으로 본다)
                    double zAvg = rec.HasZ ? part.Average(p => p.Z) : 0;
                    double? z = Math.Abs(zAvg) > 1e-6 ? zAvg : null;
                    if (z.HasValue) pl.Elevation = z.Value;
                    ms.AppendEntity(pl);
                    tr.AddNewlyCreatedDBObject(pl, true);
                    drawn++;
                    int k = AddCrossings(route, b, part.Select(p => new P2(p.X, p.Y)).ToList(), one, z);
                    added += k;
                    if (z.HasValue) withZ += k;
                }
            }
            tr.Commit();
        }
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        PipeLog.Line($"[지장물 SHP] {path} · 줄 {sf.Records.Count} · 그린 선 {drawn} · 지장물 {added} · 범위 {sf.MinX:0},{sf.MinY:0} ~ {sf.MaxX:0},{sf.MaxY:0}");
        Say(drawn == 0
            ? $"노선 둘레에 선 없음(SHP {sf.Records.Count}줄 · 범위 X {sf.MinX:0} ~ {sf.MaxX:0}) → 좌표계 확인"
            : $"{proto.Kind} 선 {drawn}개 그림 · 지장물 {added}개 더함" + (withZ > 0 ? $"(높이를 윗면 표고로 {withZ})" : "") + $" · 모두 {route.Obstacles.Count}개");
    });

    /// <summary>지장물 선을 평면에 직접 그린다(점 찍기 · Enter 로 끝) — 그 종류의 레이어에 남고 노선과 만나는 곳마다 지장물.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEOBSTDRAW", CommandFlags.Modal)]
    public void DrawObstacle() => Run("지장물 그리기", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var proto = AskObstacle(doc);
        if (proto == null) return;
        var ucs = ed.CurrentUserCoordinateSystem;
        var pts = new List<Point3d>();
        ObjectId plId = ObjectId.Null;
        while (true)
        {
            var ppo = new PromptPointOptions(pts.Count == 0 ? $"\n{proto.Kind} 선 시작점: " : "\n다음 점 <끝>: ") { AllowNone = true };
            if (pts.Count > 0) { ppo.UseBasePoint = true; ppo.BasePoint = pts[^1].TransformBy(ucs.Inverse()); }
            var ppr = ed.GetPoint(ppo);
            if (ppr.Status != PromptStatus.OK) break;
            var w = ppr.Value.TransformBy(ucs);
            pts.Add(new Point3d(w.X, w.Y, 0));
            if (pts.Count < 2) continue;
            // 찍는 대로 선이 자란다
            using var tr = db.TransactionManager.StartTransaction();
            var (layer, color) = ObstLayer(proto.Kind);
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, layer, color);
            if (plId.IsNull)
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Polyline { LayerId = lay };
                pl.AddVertexAt(0, new Point2d(pts[0].X, pts[0].Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(pts[1].X, pts[1].Y), 0, 0, 0);
                plId = ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
            }
            else
            {
                var pl = (Polyline)tr.GetObject(plId, OpenMode.ForWrite);
                pl.AddVertexAt(pl.NumberOfVertices, new Point2d(pts[^1].X, pts[^1].Y), 0, 0, 0);
            }
            tr.Commit();
        }
        if (pts.Count < 2) { Say("점 2개 이상 필요"); return; }
        int n = AddCrossings(route, b, pts.Select(p => new P2(p.X, p.Y)).ToList(), proto, null);
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        Say(n > 0 ? $"{proto.Kind} 선 그림 · 지장물 {n}개 더함 · 모두 {route.Obstacles.Count}개" : $"{proto.Kind} 선 그림 · 노선과 안 만남(지장물 0)");
    });

    // ================================================================ ③ 종단
    [CommandMethod("DH_PIPE", "DHPIPEPROFILE", CommandFlags.Modal)]
    public void MakeProfile() => Run("처음 종단", doc => ProfileBody(doc, false));

    /// <summary>PVI 는 그대로 두고 종단도의 자리 · 축척(장 나눔)만 다시.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEPROFPLACE", CommandFlags.Modal)]
    public void PlaceProfile() => Run("종단도 자리 · 축척", doc => ProfileBody(doc, true));

    /// <summary>
    /// ★[JACK 1130 «종단 만들기 하면 부지정지처럼 원하는 위치를 찍으면 나오게 · 주황색 가이드 도곽 안에 · 만들 때 축척으로 도면 분리»]
    /// 축척(가로 · 세로)을 받고 → 놓을 자리를 찍으면(주황 가이드가 커서를 따라온다) → 그 자리에 A1 가이드 장마다 종단뷰 하나씩.
    /// </summary>
    private static void ProfileBody(Document doc, bool keep)
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        bool has = !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull;
        if (keep && !has) throw new InvalidOperationException("종단 없음 → [종단 만들기]");
        if (has && !keep)
        {
            string? yn = Keyword(doc, "redo", "종단이 이미 있음 — PVI 를 새로 만들까요", "N", ("Y", "새로"), ("N", "그대로"));
            if (yn != "Y") return;
        }
        if (!keep)
        {
            double? band = Number(doc, "band", $"여유(토피 띠 두께 m — 크면 PVI 적음)", route.Std.SmoothBand, false);
            if (band == null) return;
            route.Std.SmoothBand = band.Value;
            // ★[JACK 1130 «매개변수로 토피고 받아오기»] 창에서 온 토피 = 이 노선의 최소 토피
            if (ArgNum("cover") is double cv && cv > 0) { route.Std.CoverSmall = cv; route.Std.CoverLarge = cv; }
        }
        if (ArgNum("planh") is double ph && ph > 0) route.Std.PlanBandMm = Math.Clamp(ph, 60, 300);
        if (Arg("sauto") is string sa) route.Std.ScaleAuto = sa == "Y"; if (ArgNum("pbreak") is double pbk && pbk >= 0) route.Std.ProfileBreaks = (int)Math.Clamp(Math.Round(pbk), 0, Standards.BreaksFree);
        if (Arg("avoid") is string av) route.Std.AvoidObstacles = av == "Y";
        if (ArgNum("clear") is double cl && cl >= 0) route.Std.ObstacleClearance = Math.Min(cl, 5);
        if (FromPanel)
        {
            if (ArgNum("hs") is double h1 && h1 >= 1) route.Std.ProfileHScale = Math.Clamp(h1, 50, 20000);
            if (ArgNum("vs") is double v1 && v1 >= 1) route.Std.ProfileVScale = route.Std.ProfileVAsked = Math.Clamp(v1, 10, 20000);
        }
        else
        {
            double? hs = Number(doc, "hs", "가로 축척 1:", route.Std.ProfileHScale, false);
            double? vs = hs == null ? null : Number(doc, "vs", "세로 축척 1:", route.Std.ProfileVScale, false);
            if (vs == null) return;
            route.Std.ProfileHScale = Math.Clamp(hs!.Value, 50, 20000);
            route.Std.ProfileVScale = route.Std.ProfileVAsked = Math.Clamp(vs.Value, 10, 20000);
        }
        // 놓을 자리 — 장 수만큼의 주황 가이드가 커서를 따라온다. Enter = 지난 자리(없으면 도면 아래 빈 곳)
        var b0 = RouteBuilder.Build(db, route, needProfile: false);
        if (route.Std.ScaleAuto) route.Std.ProfileHScale = Ops.AutoHScale(route, b0.S1 - b0.S0);
        int sheets = Math.Max(1, Ops.ProfileSheetRanges(route, b0.S0, b0.S1).Count);
        Point3d? last = route.ProfileSheetAt is { Length: 2 } sp ? new Point3d(sp[0], sp[1], 0) : null;
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
        // ★[JACK 1130 «위치는 처음 만들 때만 찍게 · 다시 만들기는 바로 반영 · 위치 변경 단추는 따로»]
        //   창에서: 놓은 적이 있으면 묻지 않고 그 자리에 다시 그린다. [위치 변경](pick=Y)이거나 처음일 때만 찍는다
        Point3d? got = null;
        if (!FromPanel || last == null || Arg("pick") == "Y")
        {
            bool cancelled;
            (got, cancelled) = SheetJig.Ask(doc, sheets, f, $"종단도 놓을 자리(왼쪽 아래 · {sheets}장) <Enter = {(last != null ? "지난 자리" : "도면 아래 빈 곳")}>: ");
            if (cancelled) return;
        }
        Point3d at = got ?? last ?? Ops.AutoViewSpot(db, route);
        if (Ops.ProfileViews(db, route).Count > 0) Ops.EraseProfileView(db, route);
        var log = new StringBuilder();
        string msg;
        if (keep)
        {
            var b = RouteBuilder.Build(db, route, needProfile: true);
            int n = Ops.MakeViews(db, route, b, b.Ctx.Profile, at, log);
            msg = $"종단도 {n}장 · H 1:{route.Std.ProfileHScale:0} V 1:{route.Std.ProfileVScale:0}(PVI 그대로)";
        }
        else
        {
            // ★[JACK 1130 «매개변수에 따라 보호공 · 지장물을 자동으로 피하고»] 지장물 피하기를 켜면 이격만큼 위 · 아래로 비켜 간다(하천 횡단 · 추진 구간은 늘 반영)
            msg = Ops.MakeProfile(doc, route, route.Std.AvoidObstacles && route.Obstacles.Count > 0, at, log);
            int n = Ops.ProfileViews(db, route).Count;
            msg += $" · 종단도 {n}장(H 1:{route.Std.ProfileHScale:0} V 1:{route.Std.ProfileVScale:0})";
        }
        try { ProfileMarks.Draw(doc, route); } catch { }
        ZoomTo(doc, Ops.ProfileViewExtents(db, route));
        Say(msg + (log.Length > 0 ? "\n" + log.ToString().TrimEnd() : ""));
    }

    /// <summary>
    /// 곡관의 자리와 둘레 범위 — ★[JACK 1130 «수평곡관이면 평면에서 · 수직곡관이면 종단에서 해당 측점이 화면에서 어떤 거라는 게 보이게»]
    /// 수평 = 평면의 굽은 점 · 수직 = 종단도의 그 PVI(관 가운데 높이).
    /// </summary>
    private static (Point3d At, Extents3d Ext, double R)? BendSpot(Document doc, RouteData route, double sta, bool vertical)
    {
        var db = doc.Database;
        var b = RouteBuilder.Build(db, route, needProfile: vertical);
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
        double sv = Math.Clamp(sta, b.S0, b.S1);
        if (!vertical)
        {
            var p = b.Ctx.Plan.PointAt(Math.Clamp(sta, 0, b.Ctx.Plan.Length));
            return (new Point3d(p.X, p.Y, 0), new Extents3d(new Point3d(p.X - 60 * f, p.Y - 40 * f, 0), new Point3d(p.X + 60 * f, p.Y + 40 * f, 0)), 5 * f);
        }
        using var tr = db.TransactionManager.StartTransaction();
        foreach (ObjectId vid in Ops.ProfileViews(db, route))
        {
            var pv = (Autodesk.Civil.DatabaseServices.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
            double st = b.StaBase + sv;
            if (st < pv.StationStart - 1e-6 || st > pv.StationEnd + 1e-6) continue;
            double z = b.Ctx.Profile.IsEmpty ? b.Ground.At(sv) : b.Ctx.Profile.At(sv) + route.PipeAt(sv).Od / 2;
            double x = 0, y = 0;
            if (!pv.FindXYAtStationAndElevation(st, Math.Clamp(z, pv.ElevationMin, pv.ElevationMax), ref x, ref y)) continue;
            tr.Commit();
            return (new Point3d(x, y, 0), new Extents3d(new Point3d(x - 70 * f, y - 45 * f, 0), new Point3d(x + 70 * f, y + 75 * f, 0)), 4 * f);
        }
        tr.Commit();
        return null;
    }

    /// <summary>곡관 목록에서 고른 곡관으로 화면을 옮기고(수평 = 평면 · 수직 = 종단도) 그 자리에 표시를 남긴다.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBENDGO", CommandFlags.Modal)]
    public void BendGo() => Run("곡관 자리로", doc =>
    {
        var route = NeedRoute(doc);
        if (ArgNum("sta") is not double sta) return;
        bool vertical = Arg("v") == "Y";
        var spot = BendSpot(doc, route, sta, vertical);
        if (spot == null) { Say("종단도에 그 측점 없음 → [종단 만들기]"); return; }
        ZoomTo(doc, spot.Value.Ext);
        PipePreview.Mark(spot.Value.At.X, spot.Value.At.Y, spot.Value.R);
    });

    /// <summary>곡관 목록에서 고른 곡관을 자동 조정 — mode M = 각 맞춤(수직: PVI 높이 · 수평: 굽은 점 옮기기) · S = 단관 넣어 둘로(수평).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBENDFIX", CommandFlags.Modal)]
    public void BendFix() => Run("곡관 자동 조정", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (ArgNum("sta") is not double sta) { Say("목록에서 곡관을 먼저 고르기"); return; }
        bool vertical = Arg("v") == "Y", split = Arg("mode") == "S";
        if (vertical)
        {
            if (split) throw new InvalidOperationException("수직곡관은 [각 맞춤]만 — 단관으로 나누려면 PVI 를 하나 더 넣어 끌기");
            Say(Ops.FixVerticalBend(doc, route, sta));
            // 고친 뒤의 자리에 표시를 다시(PVI 가 위 · 아래로 옮겨졌다)
            if (BendSpot(doc, route, sta, true) is { } sp) PipePreview.Mark(sp.At.X, sp.At.Y, sp.R);
            return;
        }
        var b = RouteBuilder.Build(db, route, needProfile: false);
        int vtx = -1;
        for (int k = 1; k + 1 < b.Ctx.Plan.Pts.Count; k++) if (Math.Abs(b.Ctx.Plan.Cum[k] - sta) < 0.05) vtx = k;
        if (vtx < 0) throw new InvalidOperationException("그 자리에 굽은 점 없음");
        Say(split ? PlanOps.SplitAt(doc, route, vtx) : PlanOps.MoveFix(doc, route, vtx));
        // 고친 뒤의 굽은 점에 표시를 다시(옮겼으면 새 자리 · 나눴으면 첫 굽은 점)
        try
        {
            var pts = PlanOps.Vertices(db, route);
            if (vtx < pts.Count) PipePreview.Mark(pts[vtx].X, pts[vtx].Y, 5 * Math.Max(1, route.Std.ProfileHScale) / 1000.0);
        }
        catch { }
    });

    /// <summary>배치탭 «평면 꾸미기» 창 — 종평면도의 평면에 위성사진 · 측점 라벨을 보일지(탭을 다시 만들지 않는다).</summary>
    [CommandMethod("DH_PIPE", "DHPIPESHEETDECO", CommandFlags.Modal | CommandFlags.NoTileMode | CommandFlags.NoPaperSpace)]
    public void SheetDecoModel() => SheetDecoBody();

    [CommandMethod("DH_PIPE", "DHPIPESHEETDECO2", CommandFlags.Modal)]
    public void SheetDeco() => SheetDecoBody();

    private void SheetDecoBody() => Run("평면 꾸미기", doc =>
    {
        var db = doc.Database;
        var inp = SheetInput.Load(db);
        if (Arg("img") is string im) inp.ShowImage = im == "Y";
        if (Arg("marks") is string mk) inp.ShowMarks = mk == "Y";
        inp.Save(db);
        string cur = "";
        try { cur = LayoutManager.Current.CurrentLayout ?? ""; } catch { }
        string h = PipeSheets.PlanProfRouteOf(db, cur);
        var route = h.Length > 0 ? PipeStore.Load(db, h) : PipeStore.Current(db);
        if (route == null) { Say("노선 없음"); return; }
        int n = PipeSheets.ApplyDeco(db, route, inp);
        try { doc.Editor.Regen(); } catch { }
        Say($"평면 뷰포트 {n}개 — 위성사진 {(inp.ShowImage ? "보임" : "숨김")} · 측점 라벨 {(inp.ShowMarks ? "보임" : "숨김")}");
    });

    [CommandMethod("DH_PIPE", "DHPIPECHECK", CommandFlags.Modal)]
    public void Check() => Run("종단 검사", doc =>
    {
        var route = NeedRoute(doc);
        var c = Ops.Compute(doc.Database, route);
        var sb = new StringBuilder($"PVI {c.B.Ctx.Profile.Pvi.Count} · 측점 {c.Rows.Count} · 경고 {c.Issues.Count}");
        foreach (string n in c.Notes) sb.Append("\n  [알림] " + n);
        foreach (var i in c.Issues) sb.Append($"\n  [{i.Kind}] {Sta(route, i.StaFrom)}" + (i.StaTo - i.StaFrom > 0.01 ? $" ~ {Sta(route, i.StaTo)}" : "") + " " + i.Text);
        foreach (var r in c.Rows.Where(r => !r.After.Ok || !r.Before.Ok)) sb.Append($"\n  [단면] No.{r.Name} " + string.Join(" · ", r.After.Messages.Concat(r.Before.Messages).Distinct()));
        Say(sb.ToString());
    });

    [CommandMethod("DH_PIPE", "DHPIPEOBST", CommandFlags.Modal)]
    public void AddObstacle() => Run("지장물", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        double? s = PickStation(doc, b.Ctx.Plan, route, "지장물 자리(평면에서 찍기): ", b.S0, b.S1);
        if (s == null) return;
        var o = AskObstacle(doc);
        if (o == null) return;
        o.Sta = s.Value;
        route.Obstacles.Add(o);
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        Say($"{Sta(route, o.Sta)} {o.Kind} " + (o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.00}×{o.Height:0.00}") + $" · 윗면 깊이 {o.Depth:0.00} · 지장물 {route.Obstacles.Count}개");
    });

    private static readonly (string Key, string Text)[] ObstKeys =
    {
        ("W", "상수"), ("S", "하수"), ("R", "우수"), ("G", "가스"), ("T", "통신"), ("E", "전력"), ("B", "구조물"), ("X", "기타"),
    };

    /// <summary>지장물 종류 · 크기 · 깊이를 묻는다.</summary>
    private static Obstacle? AskObstacle(Document doc)
    {
        string? k = Keyword(doc, "okind", "종류", "S", ObstKeys);
        if (k == null) return null;
        string kind = ObstKeys.First(x => x.Key == k).Text;
        var o = new Obstacle { Kind = kind };
        if (k == "B")
        {
            double? w = Number(doc, "ow", "폭(m)", 1.0, false);
            double? h = w == null ? null : Number(doc, "oh", "높이(m)", 1.0, false);
            if (h == null) return null;
            o.Round = false; o.Width = w!.Value; o.Height = h.Value;
        }
        else
        {
            double? d = Number(doc, "od", "관경(mm)", 300, false);
            if (d == null) return null;
            o.Width = o.Height = d.Value / 1000.0;
        }
        double? dep = Number(doc, "odep", "윗면까지 깊이(지반 아래 m)", 1.0);
        if (dep == null) return null;
        o.Depth = dep.Value;
        return o;
    }

    [CommandMethod("DH_PIPE", "DHPIPEOBSTSEL", CommandFlags.Modal)]
    public void ObstaclesFromLines() => Run("지장물 선", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var pso = new PromptSelectionOptions { MessageForAdding = "\n지하시설물 선(노선과 만나는 폴리선 · 선) 선택: " };
        var psr = doc.Editor.GetSelection(pso, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE") }));
        if (psr.Status != PromptStatus.OK) return;
        var proto = AskObstacle(doc);
        if (proto == null) return;
        int n = 0, withZ = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in psr.Value.GetObjectIds())
            {
                if (id == b.AlignId) continue;
                var pts = CivilUtil.PolyPoints(tr, id, out bool closed);
                if (closed && pts.Count > 0) pts.Add(pts[0]);
                // 선에 높이(Z)가 있으면 그 높이를 윗면 표고로
                double? z = null;
                var ent = tr.GetObject(id, OpenMode.ForRead);
                if (ent is Polyline pl && Math.Abs(pl.Elevation) > 1e-6) z = pl.Elevation;
                else if (ent is Line ln && Math.Abs(ln.StartPoint.Z) > 1e-6) z = 0.5 * (ln.StartPoint.Z + ln.EndPoint.Z);
                foreach (double s in b.Ctx.Plan.Crossings(pts))
                {
                    if (s < b.S0 || s > b.S1) continue;
                    if (route.Obstacles.Any(o => Math.Abs(o.Sta - s) < 0.05 && o.Kind == proto.Kind)) continue;
                    route.Obstacles.Add(new Obstacle { Sta = s, Kind = proto.Kind, Width = proto.Width, Height = proto.Height, Round = proto.Round, Depth = proto.Depth, TopElev = z });
                    n++;
                    if (z.HasValue) withZ++;
                }
            }
            tr.Commit();
        }
        route.Obstacles = route.Obstacles.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        Say($"지장물 {n}개 더함(선의 높이를 윗면 표고로 쓴 것 {withZ}) · 모두 {route.Obstacles.Count}개");
    });

    [CommandMethod("DH_PIPE", "DHPIPEOBSTDEL", CommandFlags.Modal)]
    public void DelObstacle() => Run("지장물 지우기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (route.Obstacles.Count == 0) throw new InvalidOperationException("지장물 없음");
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? k = Keyword(doc, "what", "지울 것", "P", ("P", "찍은곳"), ("A", "모두"));
        if (k == null) return;
        int before = route.Obstacles.Count;
        if (k == "A") route.Obstacles.Clear();
        else if (ArgNum("i") is double oi)
        {
            int ix = (int)oi;
            if (ix < 0 || ix >= route.Obstacles.Count) throw new InvalidOperationException("그 지장물 없음 → [새로 고침]");
            route.Obstacles.RemoveAt(ix);
        }
        else
        {
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 지장물 가까이 찍기: ", b.S0, b.S1);
            if (s == null) return;
            var near = route.Obstacles.OrderBy(o => Math.Abs(o.Sta - s.Value)).First();
            if (Math.Abs(near.Sta - s.Value) > 10) throw new InvalidOperationException("10 m 안에 지장물 없음");
            route.Obstacles.Remove(near);
        }
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        Say($"지장물 {before - route.Obstacles.Count}개 지움 · 남은 것 {route.Obstacles.Count}");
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
        try { Ops.DrawMarks(doc, route); } catch { }
        Say(pre + msg + (log.Length > 0 ? "\n" + log.ToString().TrimEnd() : ""));
    });

    [CommandMethod("DH_PIPE", "DHPIPEPROFSHEET", CommandFlags.Modal)]
    public void ProfileSheet() => Run("종단도면", doc =>
    {
        var route = NeedRoute(doc);
        double? hs = Number(doc, "hs", "가로 축척 1:", route.Std.ProfileHScale, false);
        double? vs = hs == null ? null : Number(doc, "vs", "세로 축척 1:", route.Std.ProfileVScale, false);
        if (vs == null) return;
        route.Std.ProfileHScale = hs!.Value;
        route.Std.ProfileVScale = route.Std.ProfileVAsked = vs.Value;
        var ppr = doc.Editor.GetPoint("\n종단도면 놓을 자리(왼쪽 아래): ");
        if (ppr.Status != PromptStatus.OK) return;
        PipeStore.Save(doc.Database, route);
        Say(Ops.DrawProfileSheet(doc, route, ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem)));
    });

    // ================================================================ ④ 구간 공법 · 땅속
    [CommandMethod("DH_PIPE", "DHPIPEMETHOD", CommandFlags.Modal)]
    public void AddMethod() => Run("구간 공법", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        // ★[JACK 1201 «구간 공법은 평면뿐 아니라 종단에서도 · 기존 측점을 찍으면 그 측점 · 없는 곳을 찍으면 측점이 추가»]
        var stations = RouteEngine.Stations(b.Ctx, b.S0, b.S1);
        double? a = PickSpanEnd(doc, route, b, stations, "구간 시작점(평면 또는 종단뷰에서 찍기): ");
        if (a == null) return;
        double? e = PickSpanEnd(doc, route, b, stations, "구간 끝점: ");
        if (e == null) return;
        string? k = Keyword(doc, "mkind", "터파기 방식", "O", MethodKeys);
        if (k == null) return;
        var m = new MethodSpan { Kind = KindOf(k) };
        switch (m.Kind)
        {
            case MethodKind.Open:
            {
                double? n = Number(doc, "slope", "토사 경사 1:", route.Std.SlopeSoil);
                if (n == null) return;
                if (Math.Abs(n.Value - route.Std.SlopeSoil) > 1e-9) m.SlopeSoil = n.Value;
                break;
            }
            case MethodKind.RiverOpen:
            {
                double? cv = Number(doc, "cover", "하상 아래 토피(m)", route.Std.RiverCover, false);
                if (cv == null) return;
                m.Cover = cv.Value;
                string? enc = Keyword(doc, "encase", "콘크리트 보호공", "Y", ("Y", "있음"), ("N", "없음"));
                if (enc == null) return;
                m.Encase = enc == "Y";
                string? dam = Keyword(doc, "dam", "가물막이", "B", ("B", "톤마대"), ("S", "시트파일"));
                if (dam == null) return;
                m.Dam = dam == "S" ? DamKind.Sheet : DamKind.Bag;
                break;
            }
            case MethodKind.Jacking:
            {
                double? cv = Number(doc, "cover", "하상(가장 낮은 땅) 아래 토피(m · 케이싱 윗면)", route.Std.JackCover, false);
                if (cv == null) return;
                m.Cover = cv.Value;
                string? sh = Keyword(doc, "shaft", "수직구", "R", ("R", "사각"), ("C", "원형"));
                if (sh == null) return;
                m.Shaft = sh == "C" ? ShaftShape.Circle : ShaftShape.Rect;
                if (m.Shaft == ShaftShape.Rect)
                {
                    string? w = Keyword(doc, "wall", "수직구 흙막이", "H", ("H", "H파일토류판"), ("S", "시트파일"));
                    if (w == null) return;
                    m.Wall = w == "S" ? ShaftWall.Sheet : ShaftWall.HPile;
                }
                break;
            }
            default:
            {
                double? w = Number(doc, "width", "바닥폭(m) <0 = 규칙대로>", 0);
                if (w == null) return;
                if (w.Value > 0) m.Width = w.Value;
                break;
            }
        }
        // ★[JACK 1201] 저장해 둔 터파기 유형을 이 구간에 지정(창에서 고른 것) — 유형의 값 · 방식(가시설 유형이면 그 흙막이)이 먼저다
        if (!m.IsLevel && Arg("ttype") is string tt)
        {
            var type = route.TrenchTypes.FirstOrDefault(x => x.Name == tt) ?? throw new InvalidOperationException($"터파기 유형 «{tt}» 없음 → [터파기 횡단 작성기]");
            type.ApplyTo(m);
        }
        Ops.SetMethod(route, a.Value, e.Value, m);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        bool level = m.IsLevel && !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull;
        Say($"{Sta(route, Math.Min(a.Value, e.Value))} ~ {Sta(route, Math.Max(a.Value, e.Value))} = {MethodSpan.NameOf(m.Kind)} · 구간 {route.Methods.Count}개"
            + (level ? " · 종단을 이 구간 높이에 맞추려면 [처음 종단]을 다시" : ""));
    });

    [CommandMethod("DH_PIPE", "DHPIPEMETHODDEL", CommandFlags.Modal)]
    public void DelMethod() => Run("구간 지우기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (route.Methods.Count == 0) throw new InvalidOperationException("공법 구간 없음(전부 Open Cut)");
        MethodSpan hit;
        if (ArgNum("i") is double mi)
        {
            int ix = (int)mi;
            if (ix < 0 || ix >= route.Methods.Count) throw new InvalidOperationException("그 구간 없음 → [새로 고침]");
            hit = route.Methods[ix];
        }
        else
        {
            var b = RouteBuilder.Build(db, route, needProfile: false);
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 구간 안을 찍기: ", b.S0, b.S1);
            if (s == null) return;
            hit = route.Methods.FirstOrDefault(m => s.Value >= m.StaFrom && s.Value <= m.StaTo) ?? throw new InvalidOperationException("그 자리에 구간 없음");
        }
        route.Methods.Remove(hit);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch { }
        Say($"{MethodSpan.NameOf(hit.Kind)} 구간 지움 → Open Cut · 남은 구간 {route.Methods.Count}");
    });

    [CommandMethod("DH_PIPE", "DHPIPESTRATA", CommandFlags.Modal)]
    public void AddStrata() => Run("땅속 값", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? k = Keyword(doc, "sop", "땅속 값", "A", ("A", "더하기"), ("C", "모두지우기"));
        if (k == null) return;
        if (k == "C") { route.Strata.Clear(); PipeStore.Save(db, route); Say("땅속 값 지움 → 전부 토사 · 육상"); return; }
        if (ArgNum("i") is double si)
        {
            int ix = (int)si;
            if (ix < 0 || ix >= route.Strata.Count) throw new InvalidOperationException("그 값 없음 → [새로 고침]");
            route.Strata.RemoveAt(ix);
            PipeStore.Save(db, route);
            Say($"땅속 값 지움 · 남은 것 {route.Strata.Count}곳");
            return;
        }
        double? s = Arg("where") == "all" ? null : PickStation(doc, b.Ctx.Plan, route, "시추 자리(평면에서 찍기) <노선 전체>: ", b.S0, b.S1);
        double? soil = Number(doc, "soil", "토사 두께(m) <0 = 끝없이 토사>", 0);
        if (soil == null) return;
        double? wr = soil.Value > 0 ? Number(doc, "wr", "풍화암 두께(m) <0 = 그 아래 전부 풍화암>", 0) : 0;
        if (wr == null) return;
        double? wd = Number(doc, "wd", "지하수위 깊이(지반 아래 m) <0 = 없음>", 0);
        if (wd == null) return;
        var p = new StrataPoint
        {
            Sta = s ?? 0,
            SoilThk = soil.Value > 0 ? soil.Value : null,
            WrThk = wr.Value > 0 ? wr.Value : null,
            WaterDepth = wd.Value > 0 ? wd.Value : null,
        };
        route.Strata.RemoveAll(x => Math.Abs(x.Sta - p.Sta) < 0.05);
        route.Strata.Add(p);
        route.Strata = route.Strata.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        Say($"{Sta(route, p.Sta)} 토사 {(p.SoilThk.HasValue ? p.SoilThk.Value.ToString("0.0") : "끝없이")} · 풍화암 {(p.WrThk.HasValue ? p.WrThk.Value.ToString("0.0") : "-")} · 지하수위 {(p.WaterDepth.HasValue ? p.WaterDepth.Value.ToString("0.0") : "없음")} · 시추 {route.Strata.Count}곳");
    });

    // ================================================================ ⑤ 횡단도
    [CommandMethod("DH_PIPE", "DHPIPEXSEC", CommandFlags.Modal)]
    public void XsecSheets() => Run("횡단도", doc =>
    {
        var route = NeedRoute(doc);
        double? sc = Number(doc, "sc", "축척 1:", route.Std.XsecScale, false);
        if (sc == null) return;
        route.Std.XsecScale = sc.Value;
        var ppr = doc.Editor.GetPoint("\n횡단도 놓을 자리(첫 장 왼쪽 아래): ");
        if (ppr.Status != PromptStatus.OK) return;
        PipeStore.Save(doc.Database, route);
        Say(Ops.DrawXsec(doc, route, ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem)));
    });

    // ================================================================ ⑥ 수량 · 3D
    [CommandMethod("DH_PIPE", "DHPIPEQTY", CommandFlags.Modal)]
    public void Qty() => Run("수량", doc =>
    {
        var route = NeedRoute(doc);
        string dir = "";
        try { dir = Path.GetDirectoryName(doc.Name) ?? ""; } catch { }
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string path = Path.Combine(dir, $"{Safe(route.Name)}_수량산출서.xlsx");
        if (!PipeLog.Headless)
        {
            var o = new PromptSaveFileOptions("\n엑셀 저장") { Filter = "엑셀 (*.xlsx)|*.xlsx", InitialDirectory = dir, InitialFileName = Path.GetFileName(path) };
            var r = doc.Editor.GetFileNameForSave(o);
            if (r.Status != PromptStatus.OK) return;
            path = r.StringResult;
        }
        string msg;
        try { msg = Ops.ExportXlsx(doc, route, path); }
        catch (IOException) { throw new InvalidOperationException("엑셀 파일이 열려 있음 → 닫고 다시"); }
        Say(msg + "\n  " + path);
    });

    private static string Safe(string name)
    {
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name;
    }

    [CommandMethod("DH_PIPE", "DHPIPE3D", CommandFlags.Modal)]
    public void Model3D() => Run("3D", doc => Say(Ops.Make3D(doc, NeedRoute(doc))));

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

    /// <summary>부지정지 애드인의 명령을 부른다(원지반 만들기 · 지층 · 로드뷰).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEGRADING", CommandFlags.Modal)]
    public void CallGrading() => Run("부지정지 부르기", doc =>
    {
        if (!GradingLoaded()) throw new InvalidOperationException("부지정지 애드인 없음 → 설치 · 이미 있는 지표면은 [지표면 고르기]");
        string? k = Keyword(doc, "g", "원지반", "G", ("G", "원지반창"), ("N", "수치지도"), ("C", "자르기"), ("S", "지층"), ("V", "로드뷰"));
        if (k == null) return;
        string cmd = k switch { "N" => "DHNGII", "C" => "DHCROP", "S" => "DHSTRATA", "V" => "DHROADVIEW", _ => "DHGROUNDPANEL" };
        doc.SendStringToExecute(cmd + " ", true, false, true);
    });

    /// <summary>지층 창에서 [평면에서 찍기] — 찍는 대로 도면에 저장하고 표식을 그린다(Enter 로 끝).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBOREPICK", CommandFlags.Modal)]
    public void PickBore() => Run("보링공 찍기", doc =>
    {
        var db = doc.Database;
        int n = 0, total = 0;
        // 찍는 동안에는 창을 잠근다(창과 명령이 서로의 값을 덮어쓰지 않게). 잠글 때 창의 안 쓴 값이 저장될 수 있으므로 «잠근 뒤에» 도면에서 읽는다
        PipeStrataPalette.Picking(true);
        try
        {
            var d = PipeBore.Load(db);
            var route = PipeStore.Current(db);
            var (ground, gname, gok) = PipeBore.Ground(db, route);
            if (!gok) Say(gname + " — 지반고는 원지반이 생기면 읽음");
            double hs = route?.Std.ProfileHScale ?? 1000;
            while (true)
            {
                var ppr = doc.Editor.GetPoint(new PromptPointOptions($"\n보링공 자리 찍기({d.NextName()}) <끝>: ") { AllowNone = true });
                if (ppr.Status != PromptStatus.OK) break;
                var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var h = new BoreHole { Name = d.NextName(), X = Math.Round(w.X, 3), Y = Math.Round(w.Y, 3) };
                d.Holes.Add(h);
                PipeBore.Save(db, d);
                PipeBore.DrawMarks(db, d, hs);
                double? gl = ground(h.X, h.Y);
                Say($"{h.Name} — 지반고 {(gl == null ? "못 읽음(원지반 밖)" : gl.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))}");
                n++;
            }
            total = d.Holes.Count;
        }
        finally { PipeStrataPalette.Picking(false); }        // 창을 풀고 도면의 값을 다시 읽는다
        if (n > 0) Say($"보링공 {n}개 더함 · 모두 {total}개 → 표에 값 넣기");
    });

    [CommandMethod("DH_PIPE", "DHPIPEBORE", CommandFlags.Session)]
    public void Boreholes() => Run("지층", doc =>
    {
        // 관로의 지층 창(JACK 1128 «관로에 지층 창은 따로 둬») — 보링공 값을 도면에 저장하고 계산할 때 바로 쓴다.
        // 부지정지가 만든 지층면이 도면에 있으면, 관로 지층 창에 값을 넣기 전까지는 그 면을 그대로 읽는다.
        PipeStrataPalette.Show();
    });

    [CommandMethod("DH_PIPE", "DHPIPESHEET", CommandFlags.Modal)]
    public void MakeSheets() => Run("도면화", doc =>
    {
        var route = NeedRoute(doc);
        var inp = SheetInput.Load(doc.Database);
        // ★[JACK 1130 «종평면도가 안 보여 · 매치라인까지 자동으로 끊어서 보여져야»] 종평면도 창의 [종평면도 만들기]:
        //   축척은 창의 칸에서 · 평면 및 종단면도만 · 매치라인마다 한 장씩 배치탭에 만들고 그 탭을 바로 연다
        if (Arg("pp") == "Y")
        {
            if (ArgNum("hs") is double hs && hs >= 1) route.Std.ProfileHScale = hs;
            if (ArgNum("planh") is double ph && ph > 0) route.Std.PlanBandMm = Math.Clamp(ph, 60, 300);
            if (Arg("sauto") is string sa) route.Std.ScaleAuto = sa == "Y"; if (ArgNum("pbreak") is double pbk && pbk >= 0) route.Std.ProfileBreaks = (int)Math.Clamp(Math.Round(pbk), 0, Standards.BreaksFree);
            if (ArgNum("vs") is double vs && vs >= 1) route.Std.ProfileVScale = route.Std.ProfileVAsked = vs;
            PipeStore.Save(doc.Database, route);
            inp.PlanProf = true; inp.Xsec = false;
        }
        var r = PipeSheets.Make(doc, route, inp);
        if (r.Ok) try { PipeSheets.ApplyDeco(doc.Database, route, inp); PlanDecoWindow.Check(); } catch (System.Exception ex) { PipeLog.Line("[평면 꾸미기] " + ex.Message); }
        Say(r.Line);
        if (Arg("pp") == "Y" && !PipeLog.Headless)
        {
            try
            {
                var tabs = PipeSheets.TabNames(doc.Database, route.AlignHandle).ToList();
                if (tabs.Count > 0) LayoutManager.Current.CurrentLayout = tabs[0];
            }
            catch (System.Exception ex) { PipeLog.Line("[도면화] 탭 열기 — " + ex.Message); }
        }
    });

    [CommandMethod("DH_PIPE", "DHPIPESHEETDEL", CommandFlags.Modal)]
    public void EraseSheets() => Run("도면화 지우기", doc =>
    {
        var route = NeedRoute(doc);
        if (!PipeSheets.ConfirmLoss(doc, PipeSheets.TabNames(doc.Database, route.AlignHandle))) { Say("취소 — 탭 그대로"); return; }
        int n = PipeSheets.Erase(doc.Database, route, new StringBuilder());
        Say(n > 0 ? $"도면화 탭 {n}개 지움" : "지울 도면화 탭 없음");
    });

    [CommandMethod("DH_PIPE", "DHPIPEFRAME", CommandFlags.Modal)]
    public void PickFrame() => Run("도곽", doc =>
    {
        var o = new PromptOpenFileOptions("\n도곽 DWG 고르기") { Filter = "도면 (*.dwg)|*.dwg" };
        var r = doc.Editor.GetFileNameForOpen(o);
        if (r.Status != PromptStatus.OK) return;
        var (ok, msg) = DH.Grading.Civil.FrameLibrary.Pick(r.StringResult);
        Say(ok ? "도곽 저장 — 이 PC 의 모든 도면에 씀" + (msg.Length > 0 ? " · " + msg : "") : "원인: " + msg);
    });

    internal static bool GradingLoaded()
    {
        try { return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "DH.Grading.Civil"); }
        catch { return false; }
    }
}
