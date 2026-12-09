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
public sealed partial class PipeCommands
{
    private static Document Doc => AcadApp.DocumentManager.MdiActiveDocument;

    internal static void Say(string text)
    {
        try { Doc?.Editor.WriteMessage("\n[DH 관로] " + text + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static readonly Dictionary<string, string> _cmdOf = new();
    /// <summary>명령 함수 이름 → 그 명령 이름(CommandMethod 의 GlobalName — 없으면 "").</summary>
    private static string CommandOf(string member)
    {
        if (member.Length == 0) return "";
        lock (_cmdOf)
        {
            if (_cmdOf.TryGetValue(member, out var c)) return c;
            c = typeof(PipeCommands).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static)
                .Where(m => m.Name == member)
                .Select(m => (m.GetCustomAttributes(typeof(CommandMethodAttribute), false).FirstOrDefault() as CommandMethodAttribute)?.GlobalName)
                .FirstOrDefault(n => n != null) ?? "";
            _cmdOf[member] = c;
            return c;
        }
    }

    /// <summary>명령 하나를 감싼다: 오류를 한 줄로 알리고 기록에 남긴다.</summary>
    private static void Run(string name, Action<Document> body, [System.Runtime.CompilerServices.CallerMemberName] string member = "")
    {
        var doc = Doc;
        if (doc == null) return;
        // ★[JACK 1208 작성기 = 띄운 채 쓰는 창] 작성기가 열린 동안 DH 관로 명령은 안 돈다(작성기가 쥔 자료와 엇갈림 — 닫을 때 작성기 것이 덮는다) → 작성기를 앞으로.
        //   붙여 둔 값(PipeArgs)은 건드리지 않는다 · 캐드 기본 명령(확대 · 옮기기 · 선 고치기)은 그대로
        if (HydroStudio.IsOpen) { HydroStudio.Front(); try { doc.Editor.WriteMessage("\n[DH 관로] 관망해석 작성기가 열려 있음 → 닫고 다시"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
        // ★[검토 1206 칸 재검토] 이 명령에 붙인 값만(명령 함수의 CommandMethod 이름 · 지금 도는 명령 이름) — 다른 명령이 가로채지 않게
        string live = "";
        try { live = doc.CommandInProgress ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _args = PipeArgs.Take(CommandOf(member), live);
        // ★[JACK 1130] 설치본은 원지반 · 평면 단계만 — 그 밖의 명령은 직접 쳐도 안 돈다(화면 없는 시험은 그대로)
        if (PipeStage.PlanOnly && !PipeLog.Headless)
        {
            string cmd = "";
            try { cmd = doc.CommandInProgress ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
    private static void RefreshPanels() { try { PipePalette.RefreshSoon(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { TrenchSpanWindow.RefreshSoon(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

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
        => PipeStore.Current(doc.Database) ?? throw new InvalidOperationException(PipeStore.All(doc.Database).Count > 1 ? "지금 노선을 모름(마지막으로 다룬 노선이 지워짐) → 도면에서 노선(선형)이나 종단선을 눌러 고르기" : "노선 없음 → [노선 만들기]");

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

    private static readonly (string Key, string Text)[] ApptKeys = { ("G", "제수밸브"), ("A", "공기밸브"), ("D", "이토밸브"), ("H", "소화전") };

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
        // 노선을 고친 뒤일 수 있다 → 평면 표시(측점 눈금 · IP)도 지금 노선으로 다시
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ex) { PipeLog.Line("[평면 표시] " + ex.Message); }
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
        try { ProfileMarks.Draw(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1202 스샷 «평면도에서 폴리선을 여러 개 고르면 종단은 마지막 것만 나와 · 떨어져 있으면 각각 별도로 종단도가 나와야»]
        //   [종단 만들기]는 «지금 노선» 하나에만 돌았다 → 아직 종단이 없는 다른 노선도 같은 값(토피 · 여유 · 축척)으로 함께 만든다.
        //   자리는 노선마다 도면 아래 빈 곳에 차례로(앞에서 만든 종단도 아래). 이미 종단이 있는 노선은 건드리지 않는다.
        if (!keep)
        {
            int more = 0;
            foreach (var other in PipeStore.All(db))
            {
                if (other.AlignHandle == route.AlignHandle || !CivilUtil.FromHandle(db, other.PipeProfileHandle).IsNull) continue;
                try
                {
                    other.Std.SmoothBand = route.Std.SmoothBand;
                    if (ArgNum("cover") is double cv2 && cv2 > 0) { other.Std.CoverSmall = cv2; other.Std.CoverLarge = cv2; }
                    other.Std.PlanBandMm = route.Std.PlanBandMm; other.Std.ScaleAuto = route.Std.ScaleAuto; other.Std.ProfileBreaks = route.Std.ProfileBreaks;
                    other.Std.AvoidObstacles = route.Std.AvoidObstacles; other.Std.ObstacleClearance = route.Std.ObstacleClearance;
                    other.Std.ProfileHScale = route.Std.ProfileHScale; other.Std.ProfileVScale = other.Std.ProfileVAsked = route.Std.ProfileVAsked;
                    if (other.Std.ScaleAuto) { var bo = RouteBuilder.Build(db, other, needProfile: false); other.Std.ProfileHScale = Ops.AutoHScale(other, bo.S1 - bo.S0); }
                    var log2 = new StringBuilder();
                    string m2 = Ops.MakeProfile(doc, other, other.Std.AvoidObstacles && other.Obstacles.Count > 0, Ops.AutoViewSpot(db, other), log2);
                    try { ProfileMarks.Draw(doc, other); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    try { TrenchPlan.Draw(doc, other); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    msg += "\n«" + other.Name + "» " + m2;
                    more++;
                }
                catch (System.Exception ex) { msg += "\n«" + other.Name + "» 종단 못 만듦 — " + ex.Message; }
            }
            if (more > 0) msg += "\n종단이 없던 노선 " + more + "개도 함께 만듦(자리 = 도면 아래 · [자리 옮기기]로 옮김)";
            // ★[중간 점검 1209] 다른 노선을 저장하면(PipeStore.Save) «지금 노선»이 그 노선으로 바뀌어, 다음 명령이 엉뚱한 노선에 돌았다 → 되돌린다
            PipeStore.SetCurrent(db, route.AlignHandle);      // ★[독립 검토 8] 저장 뒤 실패한 노선(more 가 안 오름)도 있으니 늘 되돌림
        }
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

    // ★[1206 자가 시험 중 죽음] 두 명령의 몸통 — 부른 명령 함수의 이름을 Run 에 넘겨 그 명령에 붙인 값(PipeArgs)을 찾게(DeleteBody 와 같음)
    private void SheetDecoBody([System.Runtime.CompilerServices.CallerMemberName] string member = "") => Run("평면 꾸미기", doc =>
    {
        var db = doc.Database;
        var inp = SheetInput.Load(db);
        if (Arg("img") is string im) inp.ShowImage = im == "Y";
        if (Arg("marks") is string mk) inp.ShowMarks = mk == "Y";
        inp.Save(db);
        string cur = "";
        try { cur = LayoutManager.Current.CurrentLayout ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        string h = PipeSheets.PlanProfRouteOf(db, cur);
        var route = h.Length > 0 ? PipeStore.Load(db, h) : PipeStore.Current(db);
        if (route == null) { Say("노선 없음"); return; }
        int n = PipeSheets.ApplyDeco(db, route, inp);
        try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"평면 뷰포트 {n}개 — 위성사진 {(inp.ShowImage ? "보임" : "숨김")} · 측점 라벨 {(inp.ShowMarks ? "보임" : "숨김")}");
    }, member);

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

    private static string Safe(string name)
    {
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return name;
    }

    internal static bool GradingLoaded()
    {
        try { return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "DH.Grading.Civil"); }
        catch { return false; }
    }
}
