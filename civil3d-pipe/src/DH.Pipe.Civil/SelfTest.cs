using DH.Pipe.Core.Fitting;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// 자가 시험 명령 DHPIPESELFTEST — 지금 도면에 가짜 지형과 노선을 만들어 ① ~ ⑥ 을 실제 기능으로 끝까지 돌리고 결과를 적는다.
/// 화면 없는 Civil(accoreconsole)에서 설치 전 확인에 쓴다. 결과 = 환경변수 DH_PIPE_TEST_OUT 폴더의 selftest.txt.
/// ※ 빈 도면에서만 쓸 것(객체를 만든다).
/// </summary>
public sealed partial class SelfTest
{
    private readonly StringBuilder _out = new();
    private int _pass, _fail;

    // ★[1206 자가 시험 중 죽음] 화면 없는 시험에서 명령이 물으면(넘긴 값을 못 받음) 그 물음이 스크립트의 다음 줄(_.DXFOUT …)을 먹고 accoreconsole 이 죽는다(CER 오류 창).
    //   → 지금 단계를 파일(selftest_단계.txt)에 적어 두고, 묻는 순간 그 단계를 FAIL 로 · 파일에도 «묻는 창»을 적는다 — 시험 실행기(run_selftest.py)가 보고 곧바로 끊어 «죽음 — 단계»를 낸다.
    private string _step = "", _stepFile = "";
    private bool _watch;

    private void WatchPrompts(Autodesk.AutoCAD.EditorInput.Editor ed)
    {
        _watch = true;
        ed.PromptingForSelection += (_, e) => Asked(e.Options.MessageForAdding);
        ed.PromptingForPoint += (_, e) => Asked(e.Options.Message);
        ed.PromptingForEntity += (_, e) => Asked(e.Options.Message);
        ed.PromptingForString += (_, e) => Asked(e.Options.Message);
        ed.PromptingForKeyword += (_, e) => Asked(e.Options.Message);
        ed.PromptingForInteger += (_, e) => Asked(e.Options.Message);
        ed.PromptingForDouble += (_, e) => Asked(e.Options.Message);
        ed.PromptingForDistance += (_, e) => Asked(e.Options.Message);
    }

    private void Asked(string? msg)
    {
        if (!_watch || string.IsNullOrWhiteSpace(msg)) return;      // 메시지 없는 물음 = 캐드 · Civil 안쪽(스크립트를 안 먹음 — 시험 실행기의 «다음 줄» 감시가 뒤를 받침)
        string what = $"묻는 창 «{(msg ?? "").Trim()}»";
        Check($"{_step} — 화면 없는 시험에서 명령이 물음(값을 PipeArgs 로 넘겨야 함 · 그대로 두면 스크립트를 먹고 죽음)", false, what);
        PipeLog.Line($"[자가 시험] {_step} — {what}");
        if (_stepFile.Length > 0) try { File.WriteAllText(_stepFile, $"{_step} · {what}", new UTF8Encoding(false)); } catch { }
    }

    private void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        string line = $"{(ok ? "PASS" : "FAIL")}  {name}{(detail == "" ? "" : "  — " + detail)}";
        _out.AppendLine(line);
        try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + line); } catch { }
    }

    private void Note(string text)
    {
        _out.AppendLine("      " + text);
        try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n      " + text); } catch { }
    }

    private void Step(string name, Action body)
    {
        _step = name;
        if (_stepFile.Length > 0) try { File.WriteAllText(_stepFile, name, new UTF8Encoding(false)); } catch { }
        try { body(); }
        catch (System.Exception ex) { Check(name, false, ex.GetType().Name + ": " + ex.Message); PipeLog.Line($"[자가 시험] {name} — {ex}"); }
    }

    /// <summary>★[JACK 1205] 그 레이어의 모형 공간 선 · 폴리선(손잡이 · 시점 · 종점 · 길이) — 설계 평면선 자르기 시험용.</summary>
    private static List<(string H, Point3d A, Point3d B, double Len)> LayerCurves(Database db, string layer)
    {
        var res = new List<(string H, Point3d A, Point3d B, double Len)>();
        using var tr = db.TransactionManager.StartTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId oid in ms)
            if (tr.GetObject(oid, OpenMode.ForRead) is Curve c && c.Layer == layer)
                res.Add((c.Handle.ToString(), c.StartPoint, c.EndPoint, c.GetDistanceAtParameter(c.EndParam)));
        tr.Commit();
        return res;
    }

    private static bool Near2(Point3d q, double x, double y) => Math.Abs(q.X - x) < 1e-6 && Math.Abs(q.Y - y) < 1e-6;

    /// <summary>폴리선(손잡이)의 i 번 꼭짓점을 옮긴다 — 캐드에서 선을 고친 것처럼.</summary>
    private static void SetVertex(Database db, string handle, int i, double x, double y)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var pl = (Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(CivilUtil.FromHandle(db, handle), OpenMode.ForWrite);
        pl.SetPointAt(i, new Point2d(x, y));
        tr.Commit();
    }

    /// <summary>그 레이어에 폴리선 하나(꼭짓점들)를 그린다.</summary>
    private static ObjectId MakePl(Database db, string layer, params (double X, double Y)[] v)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EnsureLayer(db, tr, layer, 4);
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = layer };
        for (int k = 0; k < v.Length; k++) pl.AddVertexAt(k, new Point2d(v[k].X, v[k].Y), 0, 0, 0);
        var id = ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
        tr.Commit();
        return id;
    }

    [CommandMethod("DH_PIPE", "DHPIPESELFTEST", CommandFlags.Modal)]
    public void Run()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database;
        // 시험 지형 · 노선 · 도면을 만든다 → 화면 없는 Civil(시험 실행기)에서만. 작업 도면에서 실수로 치지 않게(검토 보통)
        if (!PipeLog.Headless && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DH_PIPE_TEST_OUT")))
        {
            try { doc.Editor.WriteMessage("\n[DH 관로] 자가 시험은 시험 실행기(tools/headless/run_selftest.py) 전용\n"); } catch { }
            return;
        }
        string dir = Environment.GetEnvironmentVariable("DH_PIPE_TEST_OUT") ?? "";
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) dir = Path.GetTempPath();
        _stepFile = Path.Combine(dir, "selftest_단계.txt");
        if (PipeLog.Headless) WatchPrompts(doc.Editor);
        _out.AppendLine($"# {PipeSettings.ProductName} {PipeSettings.Version} 자가 시험 · {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {(PipeLog.Headless ? "화면 없음" : "화면")}");

        ObjectId surfId = ObjectId.Null, plId = ObjectId.Null;
        RouteData? route = null;

        Step("① 지형 만들기", () =>
        {
            surfId = CivilDb.TinSurface.Create(db, "DHP시험지형");
            using var tr = db.TransactionManager.StartTransaction();
            var tin = (CivilDb.TinSurface)tr.GetObject(surfId, OpenMode.ForWrite);
            var pts = new Point3dCollection();
            for (double x = DemoTerrain.X0; x <= DemoTerrain.X1 + 1e-9; x += 5)
                for (double y = DemoTerrain.Y0; y <= DemoTerrain.Y1 + 1e-9; y += 5)
                    pts.Add(new Point3d(x, y, DemoTerrain.Z(x, y)));
            tin.AddVertices(pts);
            tr.Commit();
            var idx = RouteBuilder.ReadTin(db, surfId);
            Check("① 지형 만들기", idx.Count > 1000, $"점 {pts.Count} · 세모 {idx.Count}");
        });

        Step("② 노선 만들기", () =>
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Polyline();
                for (int i = 0; i < DemoTerrain.Plan.Length; i++) pl.AddVertexAt(i, new Point2d(DemoTerrain.Plan[i].X, DemoTerrain.Plan[i].Y), 0, 0, 0);
                plId = ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
                // 지표 구역(첫 구간 아스콘 도로 · 보도) · 연석
                void Zone(string layer, short aci, bool closed, params (double X, double Y)[] p)
                {
                    var z = new Polyline();
                    for (int i = 0; i < p.Length; i++) z.AddVertexAt(i, new Point2d(p[i].X, p[i].Y), 0, 0, 0);
                    z.Closed = closed;
                    z.LayerId = CivilUtil.EnsureLayer(db, tr, layer, aci);
                    ms.AppendEntity(z);
                    tr.AddNewlyCreatedDBObject(z, true);
                }
                Zone(PipeLayers.ZoneAsp, 8, true, (-10, -5), (205, -5), (205, 4), (-10, 4));
                Zone(PipeLayers.ZoneBlk, 30, true, (-10, 4), (205, 4), (205, 7), (-10, 7));
                Zone(PipeLayers.Curb, 3, false, (-10, 4), (205, 4));
                tr.Commit();
            }
            var log = new StringBuilder();
            route = Ops.CreateRoute(doc, plId, surfId, "시험관로", log);
            bool origKept;
            using (var tr = db.TransactionManager.StartTransaction()) { origKept = !plId.IsErased && tr.GetObject(plId, OpenMode.ForRead) is Polyline; tr.Commit(); }
            var b = RouteBuilder.Build(db, route, needProfile: false);
            Check("② 노선 만들기", Math.Abs(b.Ctx.Plan.Length - 629.24) < 0.05 && b.Ctx.Plan.Deflections().Count == 3,
                $"{log.ToString().Trim()} · 길이 {b.Ctx.Plan.Length:0.00} · 꺾인 점 {b.Ctx.Plan.Deflections().Count}");
            Check("② 원본 폴리선은 그대로", origKept);
            Check("② 지표 구역 · 연석 읽기", b.Ctx.Zones.Count == 2 && b.Ctx.Curbs.Count == 1, $"구역 {b.Ctx.Zones.Count} · 연석 {b.Ctx.Curbs.Count}");
            Check("② 지반 종단", Math.Abs(b.Ground.X1 - b.Ctx.Plan.Length) < 0.05 && b.Ground.Count > 100, $"지반 점 {b.Ground.Count} · 알림 {b.Notes.Count}");
        });
        if (route == null) { Finish(dir); return; }

        Step("관 · 공법 · 땅속 · 지장물 넣기", () =>
        {
            double len = RouteBuilder.Build(db, route, needProfile: false).Ctx.Plan.Length;
            Ops.SetRun(route, 284.85, len, PipeCatalog.Make("SP", 600), len);
            Ops.SetMethod(route, 120, 200, new MethodSpan { Kind = MethodKind.ShoreSk });
            Ops.SetMethod(route, 320, 370, new MethodSpan { Kind = MethodKind.RiverOpen, Encase = true });
            Ops.SetMethod(route, 470, 520, new MethodSpan { Kind = MethodKind.Jacking });
            Ops.SetMethod(route, 560, len, new MethodSpan { Kind = MethodKind.HPile });
            route.Strata.Add(new StrataPoint { Sta = 0, SoilThk = 2.2, WrThk = 1.5, WaterDepth = 2.6 });
            route.Strata.Add(new StrataPoint { Sta = 300, SoilThk = 1.6, WrThk = 2.0, WaterDepth = 1.2 });
            route.Strata.Add(new StrataPoint { Sta = len, SoilThk = 3.0, WrThk = 2.0, WaterDepth = 3.0 });
            route.Obstacles.Add(new Obstacle { Sta = 60, Kind = "하수", Width = 0.6, Height = 0.6, Depth = 1.4 });
            route.Obstacles.Add(new Obstacle { Sta = 150, Kind = "가스", Width = 0.2, Height = 0.2, Depth = 0.9 });
            route.Std.Use = PipeUse.Distribution;
            PipeStore.Save(db, route);
            var back = PipeStore.Current(db);
            Check("도면 안 저장 · 다시 읽기", back != null && back.Methods.Count == 4 && back.Runs.Count == 2 && back.Obstacles.Count == 2 && back.AlignHandle == route.AlignHandle,
                back == null ? "못 읽음" : $"구간 {back.Methods.Count} · 관 {back.Runs.Count} · 지장물 {back.Obstacles.Count}");
        });

        Step("③ 처음 종단", () =>
        {
            var log = new StringBuilder();
            string msg = Ops.MakeProfile(doc, route, false, new Point3d(0, -400, 0), log);
            var b = RouteBuilder.Build(db, route);
            int n = b.Ctx.Profile.Pvi.Count;
            Check("③ 처음 종단(Civil 종단에 PVI)", n >= 4 && n <= 40 && !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull, $"{msg} · 지반 점 {b.Ground.Count} → PVI {n}");
            Check("③ 지반 종단(Civil)", !CivilUtil.FromHandle(db, route.GroundProfileHandle).IsNull, log.ToString().Trim());
            bool view = !CivilUtil.FromHandle(db, route.ProfileViewHandle).IsNull;
            if (view) Check("③ 종단뷰", true);
            if (view)
            {
                // 종단뷰의 곡관 라벨(수평 · 수직) — 샘플 양식: 세운 선 + 30° 선반 · 종류 글 + 규격 글 + 측점 글
                var pm = BendLabel.List(route, b.Ctx.Plan, b.Ctx.Profile);
                // 같은 측점의 수평 · 수직은 지시선 하나에서 갈라진다 → 세운 선 수 = 측점 묶음 수 · 관은 PVI 구간마다 두 줄
                int stems = 0; double lastSta = double.MinValue;
                foreach (var x in pm) { if (Math.Abs(x.Sta - lastSta) >= 0.5) { stems++; lastSta = x.Sta; } }
                int drawn = ProfileMarks.Draw(doc, route);
                int lines = CivilUtil.GroupCount(db, ProfileMarks.Group(route), "LINE"), txt = CivilUtil.GroupCount(db, ProfileMarks.Group(route), "TEXT");
                int bandLines = CivilUtil.GroupCount(db, ProfileMarks.BandGroup(route), "LINE"), bandTexts = CivilUtil.GroupCount(db, ProfileMarks.BandGroup(route), "TEXT");
                int again = ProfileMarks.Draw(doc, route);
                Check("③ 종단 곡관 라벨(수평 · 수직) — 다시 그려도 겹쳐 쌓이지 않음",
                    pm.Count > 0 && drawn == pm.Count && lines >= stems + drawn + (b.Ctx.Profile.Pvi.Count - 1) && txt <= stems + 2 * drawn + 6 * (route.Methods.Count + route.Runs.Count + 2) && txt > 2 * drawn && bandLines > 20 && bandTexts > 30 && again == drawn && CivilUtil.GroupCount(db, ProfileMarks.Group(route), "LINE") == lines,
                    $"곡관 {pm.Count}(수평 {pm.Count(x => !x.Vertical)} · 수직 {pm.Count(x => x.Vertical)}) · 그린 것 {drawn} · 지시선 {stems} · 선 {lines}(관 한 줄 포함 — PVI 선과 겹치는 줄은 안 그림) · 글 {txt} · 띠 표 선 {bandLines} 글 {bandTexts} · 예 " + string.Join(" | ", pm.Take(3).Select(x => x.Title + " " + x.Text)));

                // ★[JACK 1130 «찍은 자리 · 주황 가이드 도곽 안 · 축척으로 도면 분리»] 가로 축척을 줄이면 종단도가 여러 장(장마다 종단뷰 · 주황 가이드)으로 나뉜다
                double hs0 = route.Std.ProfileHScale;
                int guides1 = CivilUtil.GroupCount(db, ProfileMarks.BandGroup(route), "LWPOLYLINE");
                route.Std.ProfileHScale = 200;
                Ops.EraseProfileView(db, route);
                var log2 = new StringBuilder();
                var at2 = new Point3d(5000, -3000, 0);
                int made = Ops.MakeViews(db, route, b, b.Ctx.Profile, at2, log2);
                int drawn2 = ProfileMarks.Draw(doc, route);
                int polys = CivilUtil.GroupCount(db, ProfileMarks.BandGroup(route), "LWPOLYLINE");
                var ext = Ops.ProfileViewExtents(db, route);
                int wantSheets = Ops.ProfileSheetRanges(route, Math.Max(b.S0, b.Ctx.Profile.S0), Math.Min(b.S1, b.Ctx.Profile.S1)).Count;
                bool atSpot = ext.HasValue && Math.Abs(ext.Value.MinPoint.X - at2.X) < 0.01 && Math.Abs(ext.Value.MinPoint.Y - at2.Y) < 0.01;
                Check("③ 종단도 — 찍은 자리에 · 축척에 따라 여러 장(장마다 주황 가이드) · 곡관 라벨은 한 번씩",
                    guides1 >= 17 && made >= 2 && made == wantSheets && Ops.ProfileViews(db, route).Count == made && polys >= 17 * made && drawn2 == pm.Count && atSpot,
                    $"1:{hs0:0} 가이드+띠 테두리 {guides1} → 1:200 종단뷰 {made}장(셈 {wantSheets}) · 가이드+띠 테두리 {polys} · 라벨 {drawn2}/{pm.Count} · 자리 " + (ext.HasValue ? $"({ext.Value.MinPoint.X:0.##}, {ext.Value.MinPoint.Y:0.##})" : "모름") + " " + log2.ToString().Trim());
                // ★[JACK 1130 «목록에서 고른 곡관을 자동 조정 — 허용 각도 안에 들어오게»] 수직곡관의 PVI 높이를 옮겨 규격 각에 맞춘다
                {
                    var pvAll = b.Ctx.Profile.Pvi;
                    // 추진 수직구(5 cm 간격의 PVI)는 뺀다 — 앞뒤 PVI 가 5 m 넘게 떨어진 수직곡관 가운데 남는 각이 가장 큰 것
                    bool Roomy(double sv) { int k = pvAll.FindIndex(p => Math.Abs(p.S - sv) < 0.01); return k > 0 && k + 1 < pvAll.Count && pvAll[k].S - pvAll[k - 1].S > 5 && pvAll[k + 1].S - pvAll[k].S > 5; }
                    var before = BendLabel.List(route, b.Ctx.Plan, b.Ctx.Profile).Where(x => x.Vertical && Roomy(x.Sta)).OrderByDescending(x => Math.Abs(x.Deg - x.Pieces.Sum())).First();
                    string fixMsg = Ops.FixVerticalBend(doc, route, before.Sta);
                    var b3 = RouteBuilder.Build(db, route);
                    var after = BendLabel.List(route, b3.Ctx.Plan, b3.Ctx.Profile).FirstOrDefault(x => x.Vertical && Math.Abs(x.Sta - before.Sta) < 0.05);
                    double resBefore = Math.Abs(before.Deg - before.Pieces.Sum()), resAfter = after == null ? 0 : Math.Abs(after.Deg - after.Pieces.Sum());
                    Check("③ 수직곡관 자동 조정 — PVI 높이를 옮겨 규격 각에", resAfter < 0.01 && (after == null || BendLabel.Check(route, after).Ok), $"남는 각 {resBefore:0.00}° → {resAfter:0.000}° · {fixMsg}");
                    b = b3;
                }
                // ★[JACK 1201 «평면에서 터파기 영역 · 가시설 구간에 맞춰 · 관 깊이에 맞춰»]
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int rings = TrenchPlan.Draw(doc, route);
                    sw.Stop();
                    var t0 = TrenchPlan.Last;
                    double W(double s) { var r = DH.Pipe.Core.Quantity.RouteEngine.SectionAt(RouteBuilder.Build(db, route).Ctx, s, 0); return r.XRight - r.XLeft; }
                    double wOpen = W(60), wShore = W(160);          // 120 ~ 200 = 조립식 간이 흙막이
                    Check("③ 평면 터파기 테두리 — 공법 구간에 따라 폭이 다름", rings >= 1 && CivilUtil.GroupCount(db, TrenchPlan.Group(route)) == rings && wShore < wOpen - 0.2 && t0.MinW < t0.MaxW - 0.2,
                        $"테두리 {rings} · 단면 {t0.Sections} · 폭 {t0.MinW:0.00} ~ {t0.MaxW:0.00} m · 자연 {wOpen:0.00} / 흙막이 {wShore:0.00} · {sw.ElapsedMilliseconds} ms");
                    // 그 구간을 Open Cut로 바꾸면 폭이 넓어진다 → 되돌린다
                    var keep = route.Methods.Select(m => m.Clone()).ToList();
                    Ops.SetMethod(route, 120, 200, new MethodSpan { Kind = MethodKind.Open });
                    TrenchPlan.Draw(doc, route);
                    double wOpen2 = W(160);
                    route.Methods.Clear(); route.Methods.AddRange(keep);
                    TrenchPlan.Draw(doc, route);
                    Check("③ 평면 터파기 — 공법을 바꾸면 폭이 따라 바뀜", wOpen2 > wShore + 0.2 && Math.Abs(W(160) - wShore) < 1e-6, $"흙막이 {wShore:0.00} → 자연 {wOpen2:0.00} → 되돌림 {W(160):0.00}");
                    // 관을 0.5 m 더 깊이 묻으면 Open Cut 폭이 넓어진다(종단을 내린 것과 같은 계산)
                    var ctxD = RouteBuilder.Build(db, route).Ctx;
                    var r1 = DH.Pipe.Core.Quantity.RouteEngine.SectionAt(ctxD, 60, 0);
                    for (int k = 0; k < ctxD.Profile.Pvi.Count; k++) ctxD.Profile.Pvi[k] = (ctxD.Profile.Pvi[k].S, ctxD.Profile.Pvi[k].Z - 0.5);
                    var r2 = DH.Pipe.Core.Quantity.RouteEngine.SectionAt(ctxD, 60, 0);
                    double w1 = r1.XRight - r1.XLeft, w2 = r2.XRight - r2.XLeft;
                    Check("③ 평면 터파기 — 관이 깊어지면 폭이 넓어짐 · 다시 그려도 묶음 하나", w2 > w1 + 0.1 && CivilUtil.GroupCount(db, TrenchPlan.Group(route)) == TrenchPlan.Last.Rings, $"폭 {w1:0.00} → {w2:0.00} m(0.5 m 더 깊이) · 묶음 안 {CivilUtil.GroupCount(db, TrenchPlan.Group(route))}");
                }
                // ★[JACK 1201 «현황을 그리는 툴 · 횡단을 그리는 툴»] 현황 선을 평면에 넣으면 단면에 표준 모양으로 서고 걸림 · 근접 · 존치가 갈린다
                {
                    var ctx0 = RouteBuilder.Build(db, route).Ctx;
                    var r0 = DH.Pipe.Core.Quantity.RouteEngine.SectionAt(ctx0, 60, 0);
                    List<Autodesk.AutoCAD.Geometry.Point2d> Off(double off)
                    {
                        var l = new List<Autodesk.AutoCAD.Geometry.Point2d>();
                        for (double s = 30; s <= 100 + 1e-6; s += 10) { var p = ctx0.Plan.PointAt(s); var rr = ctx0.Plan.RightAt(s); l.Add(new Autodesk.AutoCAD.Geometry.Point2d(p.X + rr.X * off, p.Y + rr.Y * off)); }
                        return l;
                    }
                    var exMade = new List<ObjectId>
                    {
                        Ops.AddExisting(db, "S", Off(1.5), 1.2),                       // 석축: 터파기 안 → 걸림
                        Ops.AddExisting(db, "F", Off(r0.XRight + 0.35)),              // 담장: 터파기 끝에서 0.2 m → 근접
                        Ops.AddExisting(db, "U", Off(r0.XLeft - 1.6)),                // U형 측구: 끝에서 1.35 m → 존치
                    };
                    var ctx1 = RouteBuilder.Build(db, route).Ctx;
                    var r1 = DH.Pipe.Core.Quantity.RouteEngine.SectionAt(ctx1, 60, 0);
                    DH.Pipe.Core.Section.FeatureShape? Of(DH.Pipe.Core.Model.FeatureKind k) => r1.Features.FirstOrDefault(q => q.Kind == k);
                    var fw = Of(DH.Pipe.Core.Model.FeatureKind.StoneWall); var ff = Of(DH.Pipe.Core.Model.FeatureKind.Fence); var fu = Of(DH.Pipe.Core.Model.FeatureKind.GutterU);
                    Check("③ 현황 — 평면의 선이 단면에 표준 모양으로(걸림 · 근접 · 존치)",
                        exMade.All(id => !id.IsNull) && ctx1.Features.Count == ctx0.Features.Count + 3
                        && fw is { State: DH.Pipe.Core.Model.FeatureState.Hit } && Math.Abs(fw.Height - 1.2) < 1e-6
                        && ff is { State: DH.Pipe.Core.Model.FeatureState.Near } && fu is { State: DH.Pipe.Core.Model.FeatureState.Keep }
                        && Math.Abs(r1.L(DH.Pipe.Core.Section.Q.Aux(DH.Pipe.Core.Model.FeatureKind.StoneWall)) - 1) < 1e-9
                        && r1.L(DH.Pipe.Core.Section.Q.Aux(DH.Pipe.Core.Model.FeatureKind.Fence)) == 0
                        && r1.Messages.Any(m => m.Contains("석축 걸림")) && Math.Abs(r1.ExcTotal - r0.ExcTotal) < 1e-9,
                        $"현황 선 {ctx1.Features.Count} · 석축 {fw?.Label} · 담장 {ff?.Label} · U형 측구 {fu?.Label} · 알림 {string.Join(" / ", r1.Messages)}");
                    var keys1 = DH.Pipe.Core.Draw.SectionDrawing.TableKeys(new[] { r1 });
                    var cell = DH.Pipe.Core.Draw.SectionDrawing.Cell(r1, keys1, route.Std.DepthLimit, 100);
                    var rows1 = DH.Pipe.Core.Quantity.RouteEngine.BuildRows(ctx1, 30, 100);
                    var earth1 = DH.Pipe.Core.Quantity.EarthTable.Build(rows1, route.Std.DepthLimit);
                    double wallLen = earth1.T(DH.Pipe.Core.Section.Q.Aux(DH.Pipe.Core.Model.FeatureKind.StoneWall));
                    Check("③ 현황 — 횡단 그림(빨간 테 + 이름표) · 토적표(걸린 길이)",
                        cell.Draw.Items.Any(it => it.Layer == DH.Pipe.Core.Draw.Lay.ExistHit && it.Kind == DH.Pipe.Core.Draw.DrawKind.Text && it.Text.Contains("석축"))
                        && cell.Draw.Items.Any(it => it.Layer == DH.Pipe.Core.Draw.Lay.ExistNear) && cell.Draw.Items.Any(it => it.Layer == DH.Pipe.Core.Draw.Lay.Exist)
                        && keys1.Contains(DH.Pipe.Core.Section.Q.Aux(DH.Pipe.Core.Model.FeatureKind.StoneWall)) && Math.Abs(wallLen - 70) < 1.0,
                        $"그림 조각 {cell.Draw.Items.Count} · 석축 걸린 길이 {wallLen:0.0} m(30 ~ 100)");
                    // 뒤 시험에 안 섞이게 지운다 — 지우면 단면에서도 사라진다
                    using (var trE = db.TransactionManager.StartTransaction())
                    {
                        foreach (var id in exMade) if (!id.IsNull) trE.GetObject(id, OpenMode.ForWrite).Erase();
                        trE.Commit();
                    }
                    var ctx2 = RouteBuilder.Build(db, route).Ctx;
                    Check("③ 현황 — 평면에서 지우면 단면에서도 빠짐", ctx2.Features.Count == ctx0.Features.Count, $"현황 선 {ctx2.Features.Count}");
                }
                // ★[JACK 1201 «폭을 매개변수로 · 토적표를 팝업에서 만들기 · 구간 공법을 종단에서도 + 양쪽 화살표 공법명 L»]
                {
                    double vl0 = route.Std.XsecViewLeft, vr0 = route.Std.XsecViewRight;
                    double GroundW(DH.Pipe.Core.Section.SectionResult r)
                    {
                        var cl = DH.Pipe.Core.Draw.SectionDrawing.Cell(r, new List<string>(), route.Std.DepthLimit, 100, table: false);
                        var g = cl.Draw.Items.First(it => it.Layer == DH.Pipe.Core.Draw.Lay.Ground && it.Pts.Count >= 2);
                        return g.Pts.Max(p => p.X) - g.Pts.Min(p => p.X);
                    }
                    route.Std.XsecViewLeft = 0; route.Std.XsecViewRight = 0;
                    var rN = RouteEngine.SectionAt(RouteBuilder.Build(db, route).Ctx, 60, 0);
                    route.Std.XsecViewLeft = 8; route.Std.XsecViewRight = 9;
                    var rW = RouteEngine.SectionAt(RouteBuilder.Build(db, route).Ctx, 60, 0);
                    double wN = GroundW(rN), wW = GroundW(rW);
                    Check("④ 횡단 폭 — 매개변수(좌 8 · 우 9)만큼 지반선 · 수량은 그대로",
                        Math.Abs(wW - 17) < 0.05 && wN < 16 && Math.Abs(rW.ExcTotal - rN.ExcTotal) < 1e-6 && Math.Abs(rW.BackfillTotal - rN.BackfillTotal) < 1e-6,
                        $"지반선 폭 {wN:0.00} → {wW:0.00} m · 터파기 {rN.ExcTotal:0.000} / {rW.ExcTotal:0.000} ㎡");
                    route.Std.XsecViewLeft = vl0; route.Std.XsecViewRight = vr0;

                    var def = new DH.Pipe.Core.Draw.TableDef { ColW = new List<double> { 30, 15, 12 } };
                    def.Rows.Add(new() { new() { Text = "구분" }, new() { Text = "값" }, new() { Text = "단위" } });
                    def.Rows.Add(new() { new() { Text = "흙 파기" }, new() { Key = DH.Pipe.Core.Draw.TableItems.SumExc }, new() { Text = "㎡" } });
                    def.Rows.Add(new() { new() { Text = "윗폭" }, new() { Key = DH.Pipe.Core.Section.Q.TopWidth }, new() { Text = "m" } });
                    route.XsecTable = def;
                    PipeStore.Save(db, route);
                    var back = PipeStore.Load(db, route.AlignHandle)?.XsecTable;
                    var cellT = DH.Pipe.Core.Draw.SectionDrawing.Cell(rW, new List<string>(), route.Std.DepthLimit, 100, true, back);
                    var tt = cellT.Draw.Items.Where(it => it.Kind == DH.Pipe.Core.Draw.DrawKind.Text).Select(it => it.Text).ToList();
                    string excText = rW.ExcTotal.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), topText = rW.L(DH.Pipe.Core.Section.Q.TopWidth).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    Check("④ 토적표 — 잡은 모양(3줄 3열 · 고친 용어 · 고른 값)이 저장되고 그림에",
                        back != null && back.Rows.Count == 3 && back.Cols == 3 && tt.Contains("흙 파기") && tt.Contains("단위") && tt.Contains(excText) && tt.Contains(topText)
                        && DH.Pipe.Core.Draw.TableItems.All(route.Std.DepthLimit).Count >= 50,
                        $"되읽은 표 {back?.Rows.Count}줄 {back?.Cols}열 · 흙 파기 {excText} · 윗폭 {topText} · 고를 수 있는 항목 {DH.Pipe.Core.Draw.TableItems.All(route.Std.DepthLimit).Count}");
                    route.XsecTable = null;
                    PipeStore.Save(db, route);

                    var keepM = route.Methods.ToList();
                    var stas = RouteEngine.Stations(RouteBuilder.Build(db, route).Ctx, b.S0, b.S1);
                    double snapA = DH.Pipe.Civil.Commands.PipeCommands.SnapStation(40.7, stas, route.Std.StationInterval), snapB = DH.Pipe.Civil.Commands.PipeCommands.SnapStation(73.3, stas, route.Std.StationInterval);
                    Ops.SetMethod(route, snapA, snapB, new MethodSpan { Kind = MethodKind.ShoreSk });
                    ProfileMarks.Draw(doc, route);
                    var mt = new List<string>();
                    using (var trq = db.TransactionManager.StartTransaction())
                    {
                        var gd = (DBDictionary)trq.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                        string gn = ProfileMarks.Group(route);
                        if (gd.Contains(gn))
                            foreach (ObjectId id in ((Group)trq.GetObject(gd.GetAt(gn), OpenMode.ForRead)).GetAllEntityIds())
                                if (!id.IsErased && trq.GetObject(id, OpenMode.ForRead) is DBText dt && dt.TextString.StartsWith("L=")) mt.Add(dt.TextString);
                        trq.Commit();
                    }
                    string want = $"L={snapB - snapA:0.00}M";
                    var stas2 = RouteEngine.Stations(RouteBuilder.Build(db, route).Ctx, b.S0, b.S1);
                    Check("④ 구간 공법 — 측점 가까이는 그 측점 · 아니면 새 측점 · 종단에 화살표(공법명 + L)",
                        Math.Abs(snapA - 40) < 1e-9 && Math.Abs(snapB - 73.3) < 1e-9 && stas2.Any(x => Math.Abs(x - 73.3) < 1e-6) && mt.Contains(want) && mt.Count >= 3,
                        $"40.7 → {snapA:0.00} · 73.3 → {snapB:0.00} · 종단 글 {string.Join(" / ", mt)}");
                    // ★[JACK 1201 «터파기 설정을 유형으로 저장 · Open Cut 구간마다 지정»] 유형을 지정한 구간은 그 값으로 단면이 선다
                    var gentle = TrenchType.From(route.Std, "완경사");
                    gentle.SlopeSoil = route.Std.SlopeSoil + 0.8; gentle.Bedding = route.Std.Bedding + 0.1;
                    route.TrenchTypes.Add(gentle);
                    var om = new MethodSpan { Kind = MethodKind.Open };
                    gentle.ApplyTo(om);
                    Ops.SetMethod(route, snapA, snapB, om);
                    route.ApplyTrenchTypes();
                    PipeStore.Save(db, route);
                    var routeT = PipeStore.Load(db, route.AlignHandle)!;
                    var rT = RouteEngine.SectionAt(RouteBuilder.Build(db, routeT).Ctx, 60, 0);
                    var rO = RouteEngine.SectionAt(RouteBuilder.Build(db, routeT).Ctx, 20, 0);
                    ProfileMarks.Draw(doc, routeT);
                    bool typeLabel = false;
                    using (var trq = db.TransactionManager.StartTransaction())
                    {
                        var gd = (DBDictionary)trq.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                        string gn = ProfileMarks.Group(routeT);
                        if (gd.Contains(gn))
                            foreach (ObjectId id in ((Group)trq.GetObject(gd.GetAt(gn), OpenMode.ForRead)).GetAllEntityIds())
                                if (!id.IsErased && trq.GetObject(id, OpenMode.ForRead) is DBText dt && dt.TextString == "OPEN CUT(완경사)") typeLabel = true;
                        trq.Commit();
                    }
                    double topN = rN.L(DH.Pipe.Core.Section.Q.TopWidth), topT = rT.L(DH.Pipe.Core.Section.Q.TopWidth);
                    Check("④ 터파기 유형 — 지정한 Open Cut 구간만 그 값(구배 · 기초)으로 · 종단 글에 유형 이름",
                        routeT.TrenchTypes.Count == 1 && routeT.MethodAt(60).TrenchType == "완경사" && topT > topN + 1.0
                        && Math.Abs((rT.Invert - rT.Bottom) - (rN.Invert - rN.Bottom) - 0.1) < 0.02 && routeT.MethodAt(20).TrenchType == "" && rO.Ok && typeLabel,
                        $"윗폭 기본 {topN:0.00} → 유형 {topT:0.00} m · 바닥 {rN.Invert - rN.Bottom:0.00} → {rT.Invert - rT.Bottom:0.00} · 종단 글 {(typeLabel ? "있음" : "없음")}");
                    route.TrenchTypes.Clear();
                    route.Methods = keepM;
                    PipeStore.Save(db, route);
                    ProfileMarks.Draw(doc, route);
                }
                // ★[JACK 1201 스샷 «한 장에서 구배가 급하면 중간에 축척 바를 다시 넣어 새 종단이 이어서»] 표고 차가 종단 자리보다 크면 뷰를 나눠 축을 다시 세운다(세로 축척은 그대로)
                {
                    int sheetsS = 0, viewsS = 0;
                    double usedV = 0;
                    string logS = "", trailS = "";
                    // 라벨 자리를 실제 높이로 재면서 그래프가 커졌다 — 이 시험 지형은 보통 높이에서는 끊을 일이 없다.
                    // 평면 자리를 키워(종단 자리를 좁혀) 끊기는 경우를 만든다. 시험 뒤 되돌린다.
                    double band0 = route.Std.PlanBandMm;
                    bool foundS = false;
                    Ops.LabelsOffForTest = true;                 // 표고 차만으로 끊기는 것을 본다(라벨 높이는 아래 «③ 라벨 자리» 시험에서 따로)
                    foreach (double bandS in new[] { band0 })
                    foreach (double v in new[] { 150.0, 125, 110, 100, 95, 90, 85, 80, 75, 70, 65, 60, 55, 50 })      // 라벨 자리를 실제 높이로 재면서 그래프가 커졌다 → 끊기는 축척을 촘촘히 찾는다
                    {
                        if (foundS) break;
                        route.Std.PlanBandMm = bandS;
                        route.Std.ScaleAuto = false; route.Std.ProfileHScale = hs0; route.Std.ProfileVScale = v;
                        Ops.EraseProfileView(db, route);
                        var lg = new StringBuilder();
                        sheetsS = Ops.MakeViews(db, route, b, b.Ctx.Profile, at2, lg);
                        viewsS = Ops.ProfileViews(db, route).Count; usedV = v; logS = lg.ToString().Trim();
                        trailS = $"평면 {bandS:0} mm · 1:{v:0}"; if (viewsS > sheetsS && Math.Abs(route.Std.ProfileVScale - v) < 1e-6) foundS = true;      // 넣은 축척 그대로 끊긴 것만
                    }
                    int drawnS = ProfileMarks.Draw(doc, route);
                    bool keptV = Math.Abs(route.Std.ProfileVScale - usedV) < 1e-6;
                    int groupsS = Ops.SheetViews(db, route).Count;
                    bool joined = true;
                    string datums = "";
                    int guidesS = 0, spanTexts = 0;
                    using (var trs = db.TransactionManager.StartTransaction())
                    {
                        var vs2 = Ops.ProfileViews(db, route).Select(id => (CivilDb.ProfileView)trs.GetObject(id, OpenMode.ForRead)).OrderBy(v => v.StationStart).ToList();
                        var sheetOf = Ops.ViewSheets(db, route);
                        for (int i = 0; i < vs2.Count; i++)
                        {
                            datums += $"{vs2[i].StationStart - b.StaBase:0}~{vs2[i].StationEnd - b.StaBase:0} m = EL {vs2[i].ElevationMin:0}~{vs2[i].ElevationMax:0} / ";
                            if (i + 1 >= vs2.Count || sheetOf[vs2[i].ObjectId] != sheetOf[vs2[i + 1].ObjectId]) continue;
                            double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                            if (!vs2[i].FindXYAtStationAndElevation(vs2[i].StationEnd, vs2[i].ElevationMin, ref x1, ref y1) || !vs2[i + 1].FindXYAtStationAndElevation(vs2[i + 1].StationStart, vs2[i + 1].ElevationMin, ref x2, ref y2)
                                || Math.Abs(x1 - x2) > 0.01 || Math.Abs(y1 - y2) > 0.01 || Math.Abs(vs2[i].StationEnd - vs2[i + 1].StationStart) > 1e-6) joined = false;
                        }
                        var gdS = (DBDictionary)trs.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                        foreach (string gn in new[] { ProfileMarks.BandGroup(route), ProfileMarks.Group(route) })
                            if (gdS.Contains(gn))
                                foreach (ObjectId id in ((Group)trs.GetObject(gdS.GetAt(gn), OpenMode.ForRead)).GetAllEntityIds())
                                {
                                    if (id.IsErased) continue;
                                    var ent = trs.GetObject(id, OpenMode.ForRead);
                                    if (ent is DBText dt && dt.TextString.Contains("종단면도 ") && dt.TextString.Contains(" / ")) guidesS++;
                                    if (ent is DBText dq && (dq.TextString.StartsWith("OPEN CUT") || dq.TextString.StartsWith("D") && dq.TextString.EndsWith(")"))) spanTexts++;
                                }
                        trs.Commit();
                    }
                    Check("③ 종단 단차 — 표고 차가 종단 자리보다 크면 중간에 축을 다시 세움(세로 축척 그대로 · 조각은 가로로 이어짐 · 장 수 그대로) · 관경 · 공법 두 줄",
                        viewsS > sheetsS && groupsS == sheetsS && guidesS == sheetsS && keptV && joined && drawnS == pm.Count && spanTexts >= 2 * viewsS,
                        $"1:{usedV:0} · {sheetsS}장 · 뷰 {viewsS} · 장 제목 {guidesS} · {datums}라벨 {drawnS}/{pm.Count} · 관경 · 공법 글 {spanTexts} · {logS} · {trailS}");
                    route.Std.PlanBandMm = band0;
                    Ops.LabelsOffForTest = false;
                    // ★[JACK 1202 «라벨 자리는 만들 때 기준으로 계산 · 그 뒤 넘치면 축척 재계산 필요만 알림»]
                    //   만든 직후에는 넘침 0 · 밸브를 한 자리에 여럿 더하면(라벨이 높이 쌓임) 넘침 > 0 — 도면은 그대로
                    {
                        route.Std.ProfileVScale = 100; route.Std.ProfileVAsked = 100;
                        Ops.EraseProfileView(db, route);
                        Ops.MakeViews(db, route, b, b.Ctx.Profile, at2, new StringBuilder());
                        double over0 = Ops.ScaleOverMm(route, b, b.Ctx.Profile);
                        int views0 = Ops.ProfileViews(db, route).Count;
                        var keepAppts = route.Appts.ToList();
                        double sMid = (b.S0 + b.S1) / 2;
                        for (int q = 0; q < 14; q++) route.Appts.Add(new Appurtenance { Sta = sMid + q * 1.2, Kind = ApptKind.GateValve });
                        double over1 = Ops.ScaleOverMm(route, b, b.Ctx.Profile);
                        int views1 = Ops.ProfileViews(db, route).Count;
                        route.Appts.Clear(); route.Appts.AddRange(keepAppts);
                        route.Std.ProfileVAsked = 0;
                        Check("③ 라벨 자리 = 만들 때의 실제 높이 · 그 뒤 넘치면 알리기만(도면 그대로)", over0 <= 0.5 && over1 > 0.5 && views0 == views1,
                            $"만든 직후 넘침 {over0:0.0} mm · 밸브 14개를 한 자리에 더한 뒤 {over1:0.0} mm · 뷰 {views0} → {views1}");
                    }
                }
                // ★[JACK 1130 «평면 높이에 따라 종단 세로가 줄어들어야 · 축척 자동 모드»] 세로 축척이 종단 자리를 넘으면 들어가는 축척까지 줄인다 · 자동은 가로도 정한다
                route.Std.ProfileHScale = hs0; route.Std.ProfileVScale = 20;
                int breaks0 = route.Std.ProfileBreaks;
                route.Std.ProfileBreaks = 0;                                       // 안 끊음 → 들어갈 때까지 축척을 줄인다
                Ops.EraseProfileView(db, route);
                var log3 = new StringBuilder();
                Ops.MakeViews(db, route, b, b.Ctx.Profile, at2, log3);
                double vFit = route.Std.ProfileVScale;
                string note3 = route.ProfileScaleNote;
                route.Std.ProfileBreaks = breaks0;
                route.Std.ScaleAuto = true; route.Std.ProfileHScale = 300; route.Std.ProfileVScale = 50;
                Ops.EraseProfileView(db, route);
                Ops.MakeViews(db, route, b, b.Ctx.Profile, at2, log3);
                double hAuto = route.Std.ProfileHScale, vAuto = route.Std.ProfileVScale;
                route.Std.ScaleAuto = false;
                Check("③ 세로 축척 = 종단 자리에 맞춤 · 축척 자동", vFit > 20 && log3.ToString().Contains("세로 축척 1:20") && note3.StartsWith("세로 1:20 → 1:") && hAuto == Ops.AutoHScale(route, b.S1 - b.S0) && vAuto >= 200,
                    $"1:20 → 1:{vFit:0} · 자동 H 1:{hAuto:0} V 1:{vAuto:0} · {log3.ToString().Trim()}");
                route.Std.ProfileVScale = 200;
                // 원래 축척 · 자리로 되돌린다(뒤 시험은 한 장 기준)
                route.Std.ProfileHScale = hs0;
                Ops.EraseProfileView(db, route);
                Ops.MakeViews(db, route, b, b.Ctx.Profile, new Point3d(0, -400, 0), log2);
                ProfileMarks.Draw(doc, route);
            }
            else Note("종단뷰 못 만듦(이 도면에 종단뷰 스타일이 없을 수 있음) — " + log.ToString().Trim());
            {
                // PVI 선 기준(관 하단 → 관 상단 → 관 하단): 관은 제자리 · 도면의 PVI 선만 외경만큼 오르내린다
                double z0 = b.Ctx.Profile.Pvi[1].Z, s0 = b.Ctx.Profile.Pvi[1].S, od0 = route.PipeAt(s0).Od;
                double raw0 = RouteBuilder.ReadProfile(db, route.PipeProfileHandle, b.StaBase, out _).Pvi[1].Z;
                string m1 = Ops.SetProfileRef(doc, route, 2);
                double rawTop = RouteBuilder.ReadProfile(db, route.PipeProfileHandle, b.StaBase, out _).Pvi[1].Z;
                double zTop = RouteBuilder.Build(db, route).Ctx.Profile.Pvi[1].Z;
                Ops.SetProfileRef(doc, route, 0);
                double rawBack = RouteBuilder.ReadProfile(db, route.PipeProfileHandle, b.StaBase, out _).Pvi[1].Z;
                Check("③ PVI 선 기준(관 하단 · 중심 · 상단) — 관은 제자리",
                    Math.Abs(rawTop - raw0 - od0) < 1e-6 && Math.Abs(zTop - z0) < 1e-6 && Math.Abs(rawBack - raw0) < 1e-6 && route.Std.ProfileRef == 0,
                    $"{m1} · 도면 PVI {raw0:0.000} → {rawTop:0.000}(외경 {od0:0.000}) → {rawBack:0.000} · 관저고 {z0:0.000} = {zTop:0.000}");
            }
            // 지장물 회피로 다시(있는 종단의 PVI 바꾸기 길)
            string msg2 = Ops.MakeProfile(doc, route, true, null, log);
            var b2 = RouteBuilder.Build(db, route);
            var chk = DH.Pipe.Core.Profile.ProfileCheck.Obstacles(b2.Ctx.Profile, b2.Ground, route);
            Check("③ 지장물 회피(PVI 바꾸기)", chk.Count == 2 && chk.All(c => c.Gap >= route.Std.ClearanceToOthers - 0.011),
                msg2 + " · 이격 " + string.Join(" / ", chk.Select(c => c.Gap.ToString("0.00"))));
        });

        Step("③ 가이드안", () =>
        {
            var log = new StringBuilder();
            string msg = Ops.MakeGuide(doc, route, log);
            Check("③ 가이드안", route.Appts.Any(a => a.Kind == ApptKind.AirValve) && route.Appts.Any(a => a.Kind == ApptKind.Drain)
                && route.Appts.Count(a => a.Kind == ApptKind.GateValve) >= 6 && route.Appts.Any(a => a.Kind == ApptKind.Hydrant), msg);
            int marks = Ops.DrawMarks(doc, route);
            Check("③ 평면 표시", marks > 0, $"객체 {marks}");
        });

        Ops.Calc? calc = null;
        Step("④ 단면 계산", () =>
        {
            calc = Ops.Compute(db, route);
            var secs = calc.Sections();
            int bad = secs.Count(s => !s.Ok);
            Check("④ 단면 계산", bad == 0 && secs.Count >= 40, $"측점 {calc.Rows.Count} · 단면 {secs.Count} · 못 만든 것 {bad}");
            var kinds = secs.Select(s => s.Method).Distinct().ToList();
            Check("④ 공법 다섯 가지가 단면에 나옴", kinds.Count == 5, string.Join(" · ", kinds.Select(MethodSpan.NameOf)));
            Check("④ 경계 측점은 전 · 후 두 장", calc.Rows.Count(r => r.IsBreak) >= 7, $"경계 {calc.Rows.Count(r => r.IsBreak)}곳");
            Check("④ 포장 · 지층 · 용수가 수량에 나옴", calc.Earth.T(DH.Pipe.Core.Section.Q.PavAsp) > 0 && calc.Earth.AreaKeys.Any(k => k.Contains("WET")) && calc.Earth.AreaKeys.Any(k => k.EndsWith("WR")),
                string.Join(" ", calc.Earth.AreaKeys));
            Check("④ 토공 합계", calc.Earth.ExcTotal > 3000 && calc.Earth.ExcTotal < 8000 && calc.Earth.MissingIntervals == 0,
                $"터파기 {calc.Earth.ExcTotal:0.00} · 되메우기 {calc.Earth.BackfillTotal:0.00} · 잔토 {calc.Earth.Surplus:0.00}");
            foreach (var q in calc.Sum.Spans) Note($"구간 {q.StaFrom:0.0} ~ {q.StaTo:0.0} {MethodSpan.NameOf(q.Span.Kind)} 평균 깊이 {q.AvgDepth:0.00} {q.SpecText}");
            foreach (var i in calc.Issues) Note($"검사 [{i.Kind}] {i.StaFrom:0.0} ~ {i.StaTo:0.0} {i.Text}");
        });

        Step("⑤ 횡단도", () =>
        {
            string msg = Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
            string g = CivilUtil.GroupName("XSEC", route.AlignHandle);
            int n1 = CivilUtil.GroupCount(db, g);
            int all1 = Tagged(db, g);
            string msg2 = Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
            int n2 = CivilUtil.GroupCount(db, g);
            Check("⑤ 횡단도 그리기", n1 > 1000, $"{msg} · 객체 {n1}");
            Check("⑤ 다시 그리면 옛 그림을 지움", n1 == n2 && Tagged(db, g) == all1, $"{n1} → {n2} · 표식 달린 것 {all1} → {Tagged(db, g)}");
            Check("⑤ 해치", CivilUtil.GroupCount(db, g, "HATCH") > 50, $"해치 {CivilUtil.GroupCount(db, g, "HATCH")}");
            // 사용자가 묶음을 풀어도(묶음만 지움) 다시 그릴 때 옛 그림이 남지 않아야 한다
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                if (gd.Contains(g)) tr.GetObject(gd.GetAt(g), OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
            Check("⑤ 묶음을 풀어도 옛 그림을 지움", Tagged(db, g) == all1, $"표식 달린 것 {Tagged(db, g)} (한 벌 = {all1})");
            // 사용자가 그림 일부를 복사해 둔 것(표식은 따라가지만 묶음에는 안 듦)은 다시 그려도 남아야 한다(2차 검토 권장)
            ObjectId copyId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                var grp = (Group)tr.GetObject(gd.GetAt(g), OpenMode.ForRead);
                var src = (Entity)tr.GetObject(grp.GetAllEntityIds().First(id => id.ObjectClass.DxfName == "LINE"), OpenMode.ForRead);
                var cp = (Entity)src.Clone();
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                copyId = ms.AppendEntity(cp);
                tr.AddNewlyCreatedDBObject(cp, true);
                using (var xd = src.GetXDataForApplication(CivilUtil.TagApp)) if (xd != null) cp.XData = xd;     // COPY 명령처럼 표식이 따라가게
                tr.Commit();
            }
            int withCopy = Tagged(db, g);
            Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
            Check("⑤ 복사해 둔 그림은 남김", withCopy == all1 + 1 && !copyId.IsErased && Tagged(db, g) == all1 + 1,
                $"복사 뒤 표식 {withCopy} · 다시 그린 뒤 {Tagged(db, g)} (한 벌 {all1} + 복사 1) · 복사본 {(copyId.IsErased ? "지워짐" : "남음")}");
            using (var tr = db.TransactionManager.StartTransaction())
            {
                if (!copyId.IsErased) tr.GetObject(copyId, OpenMode.ForWrite).Erase();
                tr.Commit();
            }
        });

        Step("③ 종단도면", () =>
        {
            string msg = Ops.DrawProfileSheet(doc, route, new Point3d(0, -900, 0));
            int n = CivilUtil.GroupCount(db, CivilUtil.GroupName("PROF", route.AlignHandle));
            Check("③ 종단도면 그리기", n > 300, $"{msg} · 객체 {n}");
        });

        Step("⑥ 엑셀", () =>
        {
            string path = Path.Combine(dir, "selftest_수량산출서.xlsx");
            try { File.Delete(path); } catch { }
            string msg = Ops.ExportXlsx(doc, route, path);
            var fi = new FileInfo(path);
            Check("⑥ 토적표 엑셀", fi.Exists && fi.Length > 8000, $"{msg} · {(fi.Exists ? fi.Length : 0)} 바이트");
        });

        Step("⑥ 3D", () =>
        {
            string msg = Ops.Make3D(doc, route);
            int n = CivilUtil.GroupCount(db, CivilUtil.GroupName("3D", route.AlignHandle));
            Check("⑥ 3D 모형", n >= 5, $"{msg} · 객체 {n}");
        });

        // ---------------------------------------------------------------- 지층면(부지정지의 지층 지표면을 그대로 읽는 길)
        Step("⑦ 지층면", () =>
        {
            // 부지정지 [지층]이 만드는 것과 같은 꼴: «DH_지층_n_이름» = n번 층의 윗면 · 설명란에 암 분류 · «DH_지하수위»
            void Surf(string name, double below, string? desc)
            {
                var id = CivilDb.TinSurface.Create(db, name);
                using var tr = db.TransactionManager.StartTransaction();
                var tin = (CivilDb.TinSurface)tr.GetObject(id, OpenMode.ForWrite);
                var pts = new Point3dCollection();
                for (double x = DemoTerrain.X0; x <= DemoTerrain.X1 + 1e-9; x += 10)
                    for (double y = DemoTerrain.Y0; y <= DemoTerrain.Y1 + 1e-9; y += 10)
                        pts.Add(new Point3d(x, y, DemoTerrain.Z(x, y) - below));
                tin.AddVertices(pts);
                if (desc != null) tin.Description = desc;
                tr.Commit();
            }
            Surf("DH_지층_1_매립토", 0.0, "DH_ROCK=Soil;DH_SHOW=0;DH_SVER=2");
            Surf("DH_지층_2_풍화암", 2.0, "DH_ROCK=Weathered;DH_SHOW=1;DH_SVER=2");
            Surf("DH_지층_3_연암", 3.5, "DH_SHOW=1;DH_SVER=2");                  // 분류 없음 → 이름으로 어림
            Surf("DH_지층_4_경암", 4.5, "DH_ROCK=Hard;DH_SHOW=1;DH_SVER=2");
            Surf("DH_지하수위", 2.5, null);

            Check("⑦ 지층면은 원지반 후보가 아님", RouteBuilder.Surfaces(db).Count == 1, $"원지반 후보 {RouteBuilder.Surfaces(db).Count}");
            var c = Ops.Compute(db, route);
            var st = c.B.Ctx.Strata;
            Check("⑦ 지층면 읽기", st.Count == 4 && st.Select(x => x.Rock).SequenceEqual(new[] { 0, 1, 2, 4 }) && c.B.Ctx.WaterTin != null,
                string.Join(" · ", st.Select(x => $"{x.Order} {x.Name}={DH.Pipe.Core.Section.Q.RockName[x.Rock]}")) + (c.B.Ctx.WaterTin != null ? " · 지하수위 면" : ""));
            // Open Cut 한 곳: 토사 2.0 m · 그 아래는 풍화암(깊이 2.2 m 안팎) · 하천 횡단(깊이 4.8 m)에는 경암까지
            var open = c.Rows.First(r => r.After.Ok && r.After.Method == MethodKind.Open && r.Sta > 20 && r.Sta < 100).After;
            bool layerLine = open.Lines.Any(l => l.Key == "LAYER" && l.Label == "풍화암");
            bool hard = c.Earth.AreaKeys.Any(k => k.EndsWith(".HR", StringComparison.Ordinal));
            Check("⑦ 단면이 지층면을 따름", layerLine && hard && !open.Lines.Any(l => l.Key is "STRATA1" or "STRATA2"),
                $"No.{open.Label} 층 선 {string.Join("/", open.Lines.Where(l => l.Key == "LAYER").Select(l => l.Label))} · 터파기 {open.ExcTotal:0.00} · 암 분류 {string.Join(" ", c.Earth.AreaKeys.Where(k => k.StartsWith("EXC")).Select(k => k.Split('.')[3]).Distinct())}");
            // 옛 지층면(«DH_SVER» 없음 = 층의 아랫면 기준): 한 칸 밀어 읽고 알린다 → 풍화암의 윗면 = 1번 면(지반) → 토사 0
            void Describe(Func<string, string> edit)
            {
                var cdoc = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(db);
                using var tr = db.TransactionManager.StartTransaction();
                foreach (ObjectId sid in cdoc.GetSurfaceIds())
                    if (tr.GetObject(sid, OpenMode.ForRead) is CivilDb.TinSurface t && t.Name.StartsWith(RouteBuilder.StrataPrefix, StringComparison.Ordinal))
                    { t.UpgradeOpen(); t.Description = edit(t.Description ?? ""); }
                tr.Commit();
            }
            Describe(d => d.Replace("DH_SVER=2", "DH_SVER=1"));
            var cOld = Ops.Compute(db, route);
            var openOld = cOld.Rows.First(r => Math.Abs(r.Sta - open.Station) < 1e-6).After;
            double soilOld = openOld.A(DH.Pipe.Core.Section.Q.Exc(false, false, 0)) + openOld.A(DH.Pipe.Core.Section.Q.Exc(true, false, 0));
            double soilNew = open.A(DH.Pipe.Core.Section.Q.Exc(false, false, 0)) + open.A(DH.Pipe.Core.Section.Q.Exc(true, false, 0));
            Describe(d => d.Replace("DH_SVER=1", "DH_SVER=2"));
            Check("⑦ 옛 지층면(아래 기준)은 한 칸 밀어 읽음", cOld.Notes.Any(n => n.StartsWith("옛 지층면")) && soilOld < 0.01 && soilNew > 1.0 && !Ops.Compute(db, route).Notes.Any(n => n.StartsWith("옛 지층면")),
                $"No.{open.Label} 토사 — 새 방식 {soilNew:0.00} · 옛 방식으로 읽으면 {soilOld:0.00} · 알림 {(cOld.Notes.Any(n => n.StartsWith("옛 지층면")) ? "있음" : "없음")}");
            // 도면도 다시: 횡단도에 층 선 · 종단도면에 지층선 · 수위선
            Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
            string pm = Ops.DrawProfileSheet(doc, route, new Point3d(0, -900, 0));
            int nStrata = CountOnLayer(db, CivilUtil.GroupName("PROF", route.AlignHandle), DH.Pipe.Core.Draw.Lay.Name("종단", DH.Pipe.Core.Draw.Lay.Strata));
            int nWater = CountOnLayer(db, CivilUtil.GroupName("PROF", route.AlignHandle), DH.Pipe.Core.Draw.Lay.Name("종단", DH.Pipe.Core.Draw.Lay.Water));
            Check("⑦ 종단도면에 지층선 · 수위선", nStrata >= 3 && nWater >= 1 && pm.Contains("지층면 4"), $"{pm} · 지층선 객체 {nStrata} · 수위선 객체 {nWater}");
        });

        // ---------------------------------------------------------------- 관로 지층 창(보링공 값을 도면에 저장 → 계산할 때 바로 잰다)
        Step("⑦ 지층 창", () =>
        {
            // 층별 GL값 · 공 셋: 풍화암 상단 = 지반 − 3.0 · 연암 상단 = 지반 − 4.0 · 지하수위 표고 = 지반 − 1.5 (보통암 · 경암은 비움)
            var d = new BoreData { ByThickness = false, Layers = BoreData.Seed(false) };
            foreach (var (x, y) in new[] { (50.0, 5.0), (300.0, 55.0), (560.0, 25.0) })
            {
                double gl = DemoTerrain.Z(x, y);
                d.Holes.Add(new BoreHole { Name = d.NextName(), X = x, Y = y, Water = gl - 1.5, V = new List<double?> { gl - 3.0, gl - 4.0, null, null } });
            }
            PipeBore.Save(db, d);
            int marks = PipeBore.DrawMarks(db, d, route.Std.ProfileHScale);
            var back = PipeBore.Load(db);
            Check("⑦ 보링공 값 저장 · 표식", back.Holes.Count == 3 && back.Holes[1].V[1].HasValue && Math.Abs(back.Holes[1].V[1]!.Value - (DemoTerrain.Z(300, 55) - 4.0)) < 1e-9
                && !back.Holes[0].V[2].HasValue && marks == 3 && CivilUtil.GroupCount(db, PipeBore.Group) == 18,
                $"되읽은 공 {back.Holes.Count} · 표식 {marks}(객체 {CivilUtil.GroupCount(db, PipeBore.Group)})");
            var c = Ops.Compute(db, route);
            var bore = c.B.Ctx.Bore;
            Check("⑦ 보링공이 지층면보다 먼저", bore != null && bore.Holes == 3 && c.B.Ctx.Strata.Count == 0 && bore.Names.SequenceEqual(new[] { "토사", "풍화암", "연암", "보통암", "경암" })
                && bore.Has.SequenceEqual(new[] { true, true, true, false, false }) && bore.HasWater,
                bore == null ? "보링공 모델 없음 · " + string.Join(" · ", c.Notes) : $"보링공 {bore.Holes} · 층 {string.Join(" · ", bore.Names.Where((_, k) => bore.Has[k]))} · 지층면 {c.B.Ctx.Strata.Count}");
            if (bore == null) return;
            // 공 자리에서는 넣은 값 그대로 · 공 사이도 지반에서 3.0 ~ 3.6 아래(공마다 깊이가 같으니 표고로 이어도 그 둘레)
            var tops = new double[5];
            bore.TopsAt(300, 55, DemoTerrain.Z(300, 55), tops, out double w);
            bool atHole = Math.Abs(tops[1] - (DemoTerrain.Z(300, 55) - 3.0)) < 1e-6 && Math.Abs(tops[2] - (DemoTerrain.Z(300, 55) - 4.0)) < 1e-6 && Math.Abs(w - (DemoTerrain.Z(300, 55) - 1.5)) < 1e-6;
            // 단면: 얕은 Open Cut(깊이 2.2 m)는 풍화암(지반 − 3.0)에 못 미쳐 전부 토사 — 지층면(풍화암이 지반 − 2.0)일 때는 풍화암이 있었다.
            //       깊은 하천 횡단(깊이 4.8 m)에는 풍화암 · 연암 선이 나온다. 경암은 없다(보링공에 안 넣었다)
            var open = c.Rows.First(r => r.After.Ok && r.After.Method == MethodKind.Open && r.Sta > 20 && r.Sta < 100).After;
            var river = c.Rows.First(r => r.After.Ok && r.After.Method == MethodKind.RiverOpen).After;
            bool hard = c.Earth.AreaKeys.Any(k => k.EndsWith(".HR", StringComparison.Ordinal));
            double wrOpen = open.A(DH.Pipe.Core.Section.Q.Exc(false, false, 1)) + open.A(DH.Pipe.Core.Section.Q.Exc(true, false, 1));
            var names = river.Lines.Where(l => l.Key == "LAYER").Select(l => l.Label).ToList();
            Check("⑦ 단면이 보링공을 따름", atHole && !hard && wrOpen < 1e-6 && names.Contains("풍화암") && names.Contains("연암") && !open.Messages.Contains(RouteEngine.OutsideStrata),
                $"BH2 자리 풍화암 {tops[1]:0.00} · 연암 {tops[2]:0.00} · 수위 {w:0.00}(지반 {DemoTerrain.Z(300, 55):0.00}) · No.{open.Label} 풍화암 {wrOpen:0.00} ㎡ · 하천 횡단 No.{river.Label} 층 선 {string.Join("/", names)} · 경암 {(hard ? "있음" : "없음")}");
            string pm = Ops.DrawProfileSheet(doc, route, new Point3d(0, -900, 0));
            int nStrata = CountOnLayer(db, CivilUtil.GroupName("PROF", route.AlignHandle), DH.Pipe.Core.Draw.Lay.Name("종단", DH.Pipe.Core.Draw.Lay.Strata));
            int nWater = CountOnLayer(db, CivilUtil.GroupName("PROF", route.AlignHandle), DH.Pipe.Core.Draw.Lay.Name("종단", DH.Pipe.Core.Draw.Lay.Water));
            Check("⑦ 종단도면에 보링공 지층선 · 수위선", pm.Contains("보링공 3") && nStrata >= 2 && nWater >= 1, $"{pm} · 지층선 객체 {nStrata} · 수위선 객체 {nWater}");
            // 값을 비우면 다시 부지정지 지층면으로 · 원지반 밖의 공만 있으면 못 쓴다고 알린다
            PipeBore.Save(db, new BoreData());
            var c2 = Ops.Compute(db, route);
            var far = new BoreData { Layers = BoreData.Seed(false) };
            far.Holes.Add(new BoreHole { Name = "BH1", X = 5000, Y = 5000, V = new List<double?> { 10 } });
            PipeBore.Save(db, far);
            var c3 = Ops.Compute(db, route);
            Check("⑦ 값이 없으면 지층면으로 · 못 쓰면 알림", c2.B.Ctx.Bore == null && c2.B.Ctx.Strata.Count == 4 && c3.B.Ctx.Bore == null && c3.B.Ctx.Strata.Count == 4 && c3.Notes.Any(n => n.StartsWith("지층(보링공) 못 씀", StringComparison.Ordinal)),
                $"비운 뒤 지층면 {c2.B.Ctx.Strata.Count} · 밖의 공만 있을 때 알림 «{c3.Notes.FirstOrDefault(n => n.StartsWith("지층(보링공)", StringComparison.Ordinal))}»");
            // 지하수위만 넣은 보링공: 층은 부지정지 지층면 그대로(가리지 않는다 — 1128 검토 높음) · 수위만 보링공의 것
            var onlyW = new BoreData { Layers = BoreData.Seed(false) };
            onlyW.Holes.Add(new BoreHole { Name = "BH1", X = 300, Y = 55, Water = DemoTerrain.Z(300, 55) - 0.5 });
            PipeBore.Save(db, onlyW);
            var c4 = Ops.Compute(db, route);
            bool hard4 = c4.Earth.AreaKeys.Any(k => k.EndsWith(".HR", StringComparison.Ordinal));
            double wet4 = c4.Earth.AreaKeys.Where(k => k.StartsWith("EXC.WET", StringComparison.Ordinal)).Sum(k => c4.Rows.Sum(r => r.After.A(k)));
            double wet2 = c2.Earth.AreaKeys.Where(k => k.StartsWith("EXC.WET", StringComparison.Ordinal)).Sum(k => c2.Rows.Sum(r => r.After.A(k)));
            Check("⑦ 수위만 넣은 보링공은 층을 가리지 않음", c4.B.Ctx.Bore is { HasLayers: false, HasWater: true } && c4.B.Ctx.Strata.Count == 4 && hard4 && wet4 > wet2 + 1.0,
                $"지층면 {c4.B.Ctx.Strata.Count} · 경암 {(hard4 ? "있음" : "없음")} · 용수 터파기 단면 합 {wet2:0.0} → {wet4:0.0} ㎡(수위 지반 − 2.5 → − 0.5)");
            // 뒤의 도면화(PDF)에 보링공 지층선 · 평면의 보링공 표식이 나오게 값을 다시 넣어 둔다
            PipeBore.Save(db, d);
            PipeBore.DrawMarks(db, d, route.Std.ProfileHScale);
            Ops.DrawXsec(doc, route, new Point3d(0, -1500, 0));
        });

        // ---------------------------------------------------------------- 도면화(배치탭)
        Step("⑧ 도면화", () =>
        {
            string gProf = CivilUtil.GroupName("PROF", route.AlignHandle), gXsec = CivilUtil.GroupName("XSEC", route.AlignHandle);
            string frameProf = DH.Pipe.Core.Draw.Lay.Name("종단", DH.Pipe.Core.Draw.Lay.Frame), frameXsec = DH.Pipe.Core.Draw.Lay.Name("횡단", DH.Pipe.Core.Draw.Lay.Frame);
            new SheetInput { Project = "시험 공사", NoPrefix = "C-", NoStart = 101 }.Save(db);
            var r = PipeSheets.Make(doc, route, SheetInput.Load(db));
            Check("⑧ 도면화 작성(평면 및 종단면도 · 횡단면도)", r.Ok && r.Tabs == 2 && r.TabNames.Count == 2 && r.TabNames[0].EndsWith("평면 및 종단면도", StringComparison.Ordinal), r.Line);
            if (!r.Ok) return;
            int xs = PipeSheets.ModelSheets(db, gXsec, frameXsec).Count;
            int pf = Ops.ProfileViews(db, route).Count;   // 종평면도의 종단 = 주황 가이드 종단도(장마다 종단뷰 하나)
            var pp = PipeSheets.Inspect(db, r.TabNames[0]);
            var xsec = PipeSheets.Inspect(db, r.TabNames[1]);
            // 평면 및 종단: 장마다 도곽 하나 · 종단 뷰포트 하나 + 평면 조각마다 뷰포트 하나
            Check("⑧ 장마다 도곽 · 뷰포트", pp.Frames == pf && pp.Vps.Count == pf + r.PlanPieces && r.PlanPieces >= 2 && xsec.Frames == xs && xsec.Vps.Count == xs && pf >= 1 && xs >= 1,
                $"평면 및 종단 도곽 {pp.Frames} · 뷰포트 {pp.Vps.Count}(종단 {pf} + 평면 조각 {r.PlanPieces}) · 횡단 {xsec.Frames}/{xsec.Vps.Count}(모형 {xs})");
            Check("⑧ 한 장에 위 평면 · 아래 종단", SheetLayoutOk(pp, r, out string lay) && xsec.Vps.All(v => Math.Abs(v.Scale - 10.0) < 1e-9), lay);
            // 직선화 평면 = 엔진이 매치라인으로 끊은 조각 그대로 · 매치라인마다 측점 글 · 방위표
            var planVps = PlanVps(pp);
            int wantMatch = 2 * r.PlanPieces - 2;       // 조각의 양 끝마다 매치라인(샘플처럼 이웃한 두 조각에 하나씩) · 노선의 시점 · 종점에는 없다
            var matchTexts = pp.Texts.Where(t => t.StartsWith("MATCH LINE NO.", StringComparison.Ordinal)).ToList();
            Check("⑧ 평면을 매치라인으로 끊어 곧게", planVps.Count == r.Pieces.Count
                && r.Pieces.All(p => planVps.Any(v => Math.Abs(v.Tx - p.Piece.Cx) < 1e-6 && Math.Abs(v.Ty - p.Piece.Cy) < 1e-6 && Math.Abs(v.Twist - p.Piece.RotRad) < 1e-9))
                && planVps.Select(v => Math.Round(v.Twist, 6)).Distinct().Count() >= 2 && r.MatchLines == wantMatch && matchTexts.Count == wantMatch && pp.Norths >= pf,
                $"조각 {r.Pieces.Count} · 돌림 {string.Join(" / ", r.Pieces.Select(p => (p.Piece.RotRad * 180 / Math.PI).ToString("0.##") + "°"))} · 매치라인 {r.MatchLines}({string.Join(" · ", matchTexts)}) · 방위표 {pp.Norths}");
            // ★ 평면의 측점이 종단의 측점 바로 위에 오는가(JACK 1128) — 조각마다 양 끝과 그 사이를 평면 뷰포트로 종이에 옮긴 가로 자리와
            //   같은 측점을 종단 뷰포트로 옮긴 가로 자리를 견준다. 양 끝(매치라인) = 꼭 맞음 · 그 사이 = 0.5 mm 안
            var bb = RouteBuilder.Build(db, route);
            var (endErr, midErr, yErr) = AlignErr(pp, r, bb.Ctx.Plan);
            Check("⑧ 평면은 축척 그대로(늘이지 않음 · 종단 측점과 위아래로 맞추지 않음 — 2D 샘플)", r.MaxStretch < 1e-9 && yErr >= 0 && endErr >= 0 && midErr >= 0,
                $"매치라인에서 {endErr:0.######} mm · 조각 안 가장 큰 어긋남 {midErr:0.###} mm(엔진이 말한 값 {r.MaxErrMm:0.###}) · 매치라인에서 노선 높이 차 {yErr:0.######} mm · 폭 맞춤 최대 +{r.MaxStretch * 100:0.###} %");
            // 보링공 이름은 종이에 바로 적는다(조각마다 돌려 보는 평면에서 모형의 글은 기운다) — 모형의 이름 글 레이어는 평면 뷰포트에서 얼림
            Check("⑧ 보링공 이름은 종이에", r.BoreNames == 3 && new[] { "BH1", "BH2", "BH3" }.All(nm => pp.Texts.Count(t => t == nm) == 1), $"종이의 보링공 이름 {r.BoreNames} · {string.Join(" ", pp.Texts.Where(t => t.StartsWith("BH", StringComparison.Ordinal)))}");
            int setups = CountSetups(db);
            Check("⑧ 페이지 설정(A1 · A3)", setups == 2 * (pf + xs), $"페이지 설정 {setups} (장 {pf + xs} × 2)");
            // 배치탭 «평면 꾸미기»: 평면 뷰포트에서만 측점 · 라벨(과 위성사진) 레이어를 얼리고 녹인다 — 탭을 다시 만들지 않는다
            {
                int nOff = PipeSheets.ApplyDeco(db, route, new SheetInput { ShowImage = false, ShowMarks = false });
                int nOn = PipeSheets.ApplyDeco(db, route, new SheetInput());
                Check("⑧ 평면 꾸미기(위성사진 · 측점 라벨 켜고 끄기)", nOff == r.PlanPieces && nOn == r.PlanPieces && PipeSheets.PlanProfRouteOf(db, r.TabNames[0]) == route.AlignHandle, $"평면 뷰포트 {nOff} / 조각 {r.PlanPieces}");
            }
            // 다시 만들면 바꿔치기(탭이 늘지 않음 · 종단 장도 제자리에 다시)
            var at1 = PipeSheets.ProfileAnchor(db, route.AlignHandle, route.Std.ProfileHScale);
            var r2 = PipeSheets.Make(doc, route, SheetInput.Load(db));
            int tabs2 = CountTabs(db);
            var at2 = PipeSheets.ProfileAnchor(db, route.AlignHandle, route.Std.ProfileHScale);
            Check("⑧ 다시 만들면 바꿔치기", r2.Ok && tabs2 == 2 && CountSetups(db) == setups && at1.DistanceTo(at2) < 1e-6 && Ops.ProfileViews(db, route).Count == pf,
                $"탭 {tabs2} · 페이지 설정 {CountSetups(db)} · 종단 장 자리 ({at1.X:0.#}, {at1.Y:0.#}) → ({at2.X:0.#}, {at2.Y:0.#})");
            // 옛 판(v0.2.0)의 따로 된 «평면도» 탭이 남아 있으면 «평면 및 종단면도»가 갈음해 지운다
            string oldTab = "옛 평면도 탭";
            MakeOldTab(db, oldTab, "PLAN", route.AlignHandle);
            int tabsOld = CountTabs(db);
            var r2b = PipeSheets.Make(doc, route, SheetInput.Load(db));
            Check("⑧ 옛 평면도 탭은 갈음", tabsOld == 3 && r2b.Ok && CountTabs(db) == 2 && !LayoutManager.Current.LayoutExists(oldTab), $"옛 탭 넣은 뒤 {tabsOld} → 다시 작성 뒤 {CountTabs(db)}");
            // 가로 축척 1:500 — 한 장 300 m(오른쪽 칸을 뺀 폭) → 노선 629 m 가 세 장 · 장과 장 사이 매치라인에 이어지는 도면번호
            double hs0 = route.Std.ProfileHScale;
            route.Std.ProfileHScale = 500;
            try
            {
                var rp = PipeSheets.Make(doc, route, new SheetInput { PlanProf = true, Xsec = false, NoPrefix = "C-", NoStart = 101 });
                var pp2 = rp.Ok ? PipeSheets.Inspect(db, rp.TabNames[0]) : default;
                string lay2 = "";
                var (e2, m2, y2) = rp.Ok ? AlignErr(pp2, rp, bb.Ctx.Plan) : (9, 9, 9);
                var mt2 = rp.Ok ? pp2.Texts.Where(t => t.StartsWith("MATCH LINE NO.", StringComparison.Ordinal)).ToList() : new List<string>();
                Check("⑧ 여러 장(1:500) — 장 사이 매치라인", rp.Ok && pp2.Frames == 3 && SheetLayoutOk(pp2, rp, out lay2) && rp.MatchLines == 2 * rp.PlanPieces - 2 && mt2.Count == rp.MatchLines
                    && mt2.Count(t => t.EndsWith("(C-102)", StringComparison.Ordinal)) == 2 && mt2.Count(t => t.EndsWith("(C-101)", StringComparison.Ordinal)) == 1
                    && e2 >= 0 && m2 >= 0 && y2 >= 0 && CountTabs(db) == 2,
                    rp.Ok ? $"장 {pp2.Frames} · {lay2} · 매치라인 {string.Join(" · ", mt2)} · 어긋남 끝 {e2:0.######} · 안 {m2:0.###} mm · 탭 {CountTabs(db)}" : rp.Line);
                if (rp.Ok)
                    for (int k = 1; k <= 2; k++)
                        try { _out.AppendLine($"      PDF 1:500 {k}장 — " + PlotFirstSheet(doc, rp.TabNames[0], Path.Combine(dir, $"sheet_pp500_{k}.pdf"), k)); }
                        catch (System.Exception ex) { _out.AppendLine($"      PDF 1:500 {k}장 못 뽑음 — {ex.GetType().Name}: {ex.Message}"); }
            }
            finally { route.Std.ProfileHScale = hs0; }
            int erased = PipeSheets.Erase(db, route, new StringBuilder());
            Check("⑧ 지우기", erased == 2 && CountTabs(db) == 0 && CountSetups(db) == 0, $"지운 탭 {erased} · 남은 탭 {CountTabs(db)} · 페이지 설정 {CountSetups(db)}");
            var r3 = PipeSheets.Make(doc, route, SheetInput.Load(db));
            // 눈으로 볼 PDF(첫 장씩) — 못 뽑아도 시험은 안 떨어뜨림(화면 없는 Civil 의 출력 장치 사정)
            foreach (var tab in r3.TabNames)
            {
                try
                {
                    string pdf = Path.Combine(dir, "sheet_" + (r3.TabNames.IndexOf(tab) + 1) + ".pdf");
                    string how = PlotFirstSheet(doc, tab, pdf);
                    _out.AppendLine($"      PDF «{tab}» — {how}");
                }
                catch (System.Exception ex) { _out.AppendLine($"      PDF «{tab}» 못 뽑음 — {ex.GetType().Name}: {ex.Message}"); }
            }
        });

        // ---------------------------------------------------------------- 서쪽으로 가는 노선(직선화 평면이 조각을 거의 180° 돌린다)
        Step("⑨ 서쪽으로 가는 노선", () =>
        {
            // 같은 길을 거꾸로(동 → 서) 가는 노선. 평면 표시의 글을 세계 좌표 기준으로 «거꾸로 서지 않게» 뒤집어 두면
            // 180° 돌린 조각에서 도면의 글이 거꾸로 선다(1128 검토 보통) → 글은 진행 방향으로 쓴다. 여기서 잰다.
            ObjectId wid;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Polyline();
                int n = DemoTerrain.Plan.Length;
                for (int i = 0; i < n; i++) pl.AddVertexAt(i, new Point2d(DemoTerrain.Plan[n - 1 - i].X, DemoTerrain.Plan[n - 1 - i].Y - 30), 0, 0, 0);
                wid = ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
                tr.Commit();
            }
            var log = new StringBuilder();
            var west = Ops.CreateRoute(doc, wid, surfId, "서쪽관로", log);
            Ops.MakeProfile(doc, west, avoid: false, viewAt: null, log);
            PipeStore.Save(db, west);
            var rw = PipeSheets.Make(doc, west, new SheetInput { PlanProf = true, Xsec = false, NoPrefix = "W-", NoStart = 1 });
            if (!rw.Ok) { Check("⑨ 서쪽으로 가는 노선 도면화", false, rw.Line); return; }
            var tab = PipeSheets.Inspect(db, rw.TabNames[0]);
            var bw = RouteBuilder.Build(db, west);
            var (e9, m9, y9) = AlignErr(tab, rw, bw.Ctx.Plan);
            bool turned = rw.Pieces.Any(p => Math.Abs(Math.Abs(p.Piece.RotRad) - Math.PI) < 0.5);
            // 조각마다: 그 조각 구간(끝에서 2 m 안쪽)에 놓인 평면 표시 글의 돌림 + 조각의 돌림 = 종이에서의 글 기울기 → ±90° 안이어야 바로 선다
            int texts = 0, upside = 0;
            double worstTilt = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                string g = CivilUtil.GroupName("MARK", west.AlignHandle);
                if (gd.Contains(g))
                    foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(g), OpenMode.ForRead)).GetAllEntityIds())
                    {
                        if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not DBText t) continue;
                        var at = t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase ? t.Position : t.AlignmentPoint;
                        double s = bw.Ctx.Plan.Project(new DH.Pipe.Core.Geom.P2(at.X, at.Y)).S;
                        foreach (var (_, pc) in rw.Pieces)
                        {
                            if (s < pc.StaFrom + 2 || s > pc.StaTo - 2) continue;
                            double tilt = Math.IEEERemainder(t.Rotation + pc.RotRad, 2 * Math.PI);
                            texts++;
                            worstTilt = Math.Max(worstTilt, Math.Abs(tilt));
                            if (Math.Abs(tilt) > Math.PI / 2 + 0.75) upside++;          // 측점 이름은 샘플처럼 노선에 직각(아래에서 위로 읽음 = 90°) — 그보다 더 누운 것만 거꾸로
                        }
                    }
                tr.Commit();
            }
            // 옆 노선(시험관로)의 평면 표시는 이 노선의 평면 뷰포트에서 얼려 있다(측점 이름이 섞이지 않게) · 제 것은 보인다
            int vpAll = 0, vpHidOther = 0, vpShowMine = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                string mine = PipeLayers.MarkOf(west), other = PipeLayers.MarkOf(route);
                var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var lo = (Layout)tr.GetObject(ld.GetAt(rw.TabNames[0]), OpenMode.ForRead);
                if (lt.Has(mine) && lt.Has(other))
                    foreach (ObjectId id in (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead))
                    {
                        if (tr.GetObject(id, OpenMode.ForRead) is not Viewport v || v.Layer != PipeSheets.LayVp || Math.Abs(v.ViewTarget.X) + Math.Abs(v.ViewTarget.Y) < 1e-9) continue;
                        vpAll++;
                        if (v.IsLayerFrozenInViewport(lt[other])) vpHidOther++;
                        if (!v.IsLayerFrozenInViewport(lt[mine])) vpShowMine++;
                    }
                tr.Commit();
            }
            Check("⑨ 옆 노선의 평면 표시는 숨김", vpAll == rw.Pieces.Count && vpHidOther == vpAll && vpShowMine == vpAll, $"평면 뷰포트 {vpAll} · 옆 노선 표시 얼림 {vpHidOther} · 제 표시 보임 {vpShowMine}");
            Check("⑨ 평면 조각의 양 끝 = 비스듬한 직선 매치라인(2D 샘플)", rw.Mitres >= 1 && rw.Pieces.Count >= 2, $"조각 {rw.Pieces.Count} · 다각형으로 자른 것 {rw.Mitres}");
            Check("⑨ 서쪽으로 가는 노선 — 평면 글이 바로 섬 · 측점이 맞음", turned && texts > 20 && upside == 0 && e9 >= 0 && m9 >= 0 && y9 >= 0,
                $"조각 {rw.Pieces.Count} · 돌림 {string.Join(" / ", rw.Pieces.Select(p => (p.Piece.RotRad * 180 / Math.PI).ToString("0.#") + "°"))} · 글 {texts}개 가운데 거꾸로 {upside} · 가장 기운 글 {worstTilt * 180 / Math.PI:0.#}° · 어긋남 끝 {e9:0.######} · 안 {m9:0.###} mm · {rw.Line}");
            try { _out.AppendLine("      PDF 서쪽 노선 — " + PlotFirstSheet(doc, rw.TabNames[0], Path.Combine(dir, "sheet_west.pdf"))); }
            catch (System.Exception ex) { _out.AppendLine($"      PDF 서쪽 노선 못 뽑음 — {ex.GetType().Name}: {ex.Message}"); }
        });

        // ---------------------------------------------------------------- 평면 단계(JACK 1130): 점으로 노선 그리기 · 굽은 점 고치기 · 분기 · 곡관 표시
        Step("⑩ 평면 단계", () =>
        {
            var log = new StringBuilder();
            // 점 넷으로 그린다(시험 지형 안 · 남쪽으로 60 m 내린 길): 45° 한 번 꺾임
            var pts = new List<Point3d> { new(20, -60, 0), new(200, -60, 0), new(260, 0, 0), new(400, 0, 0) };
            var r = PlanOps.DrawRoute(doc, pts, surfId, "평면시험", log);
            var b0 = RouteBuilder.Build(db, r, needProfile: false);
            double len0 = b0.Ctx.Plan.Length;
            Check("⑩ 점을 찍어 노선 그리기", Math.Abs(len0 - (180 + Math.Sqrt(7200) + 140)) < 0.01 && PlanOps.Vertices(db, r).Count == 4, $"길이 {len0:0.00} · 점 {PlanOps.Vertices(db, r).Count}");

            Ops.MakeProfile(doc, r, avoid: false, viewAt: null, log);
            // 측점으로 적어 둔 것: 공법 구간(끝 직선 위) · 지장물(끝 직선 위 x = 350) · 분기(첫 직선 위 x = 100)
            Ops.SetMethod(r, len0 - 100, len0 - 40, new MethodSpan { Kind = MethodKind.HPile });
            r.Obstacles.Add(new Obstacle { Sta = len0 - 50, Kind = "하수", Width = 0.6, Height = 0.6, Depth = 1.4 });
            var tee = PlanOps.AddTee(r, 80, +1, 150);
            PipeStore.Save(db, r);
            var before = b0.Ctx.Plan.PointAt(len0 - 50);

            // 굽은 점 옮기기: 둘째 점을 (200,−60) → (180,−60) — 길이가 바뀌어도 지장물 · 분기는 땅 위의 같은 자리
            var v = PlanOps.Vertices(db, r);
            v[1] = new DH.Pipe.Core.Geom.P2(180, -60);
            string m1 = PlanOps.SetVertices(doc, r, v);
            var r2 = PipeStore.Load(db, r.AlignHandle)!;
            var b1 = RouteBuilder.Build(db, r2, needProfile: false);
            var after = b1.Ctx.Plan.PointAt(r2.Obstacles[0].Sta);
            double moved = Math.Sqrt(Math.Pow(after.X - before.X, 2) + Math.Pow(after.Y - before.Y, 2));
            var teeAt = b1.Ctx.Plan.PointAt(r2.Tees[0].Sta);
            bool profKept = !CivilUtil.FromHandle(db, r2.PipeProfileHandle).IsNull;
            Check("⑩ 굽은 점 옮기기 — 지장물 · 분기 · 공법 구간이 제자리 · 종단은 남음",
                Math.Abs(b1.Ctx.Plan.Length - len0) > 0.5 && moved < 0.01 && Math.Abs(teeAt.X - 100) < 0.01 && Math.Abs(teeAt.Y + 60) < 0.01
                && r2.Methods.Count == 1 && Math.Abs((r2.Methods[0].StaTo - r2.Methods[0].StaFrom) - 60) < 0.01 && profKept
                && Math.Abs(r2.Runs[^1].StaTo - b1.Ctx.Plan.Length) < 1e-6,
                $"{m1} · 지장물 어긋남 {moved:0.000} m · 분기 ({teeAt.X:0.0}, {teeAt.Y:0.0}) · 공법 구간 {r2.Methods.Count} · 종단 {(profKept ? "있음" : "없음")}");

            // 더하기 · 빼기: 끝 직선 가운데 위쪽에 점을 더하면 굽은 점이 둘 늘고, 빼면 되돌아온다
            v = PlanOps.Vertices(db, r2);
            var add = new DH.Pipe.Core.Geom.P2(330, 12);
            v.Insert(PlanRemap.InsertIndex(v, add), add);
            PlanOps.SetVertices(doc, r2, v);
            int nAdd = PlanOps.Vertices(db, r2).Count;
            int bendsAdd = RouteBuilder.Build(db, r2, needProfile: false).Ctx.Plan.Bends().Count;
            v = PlanOps.Vertices(db, r2);
            v.RemoveAt(PlanRemap.NearestVertex(v, new DH.Pipe.Core.Geom.P2(331, 11)));
            PlanOps.SetVertices(doc, r2, v);
            var b3 = RouteBuilder.Build(db, r2, needProfile: false);
            Check("⑩ 굽은 점 더하기 · 빼기", nAdd == 5 && bendsAdd == 3 && PlanOps.Vertices(db, r2).Count == 4 && Math.Abs(b3.Ctx.Plan.Length - b1.Ctx.Plan.Length) < 0.01,
                $"더한 뒤 점 {nAdd} · 굽은 점 {bendsAdd} · 뺀 뒤 점 {PlanOps.Vertices(db, r2).Count} · 길이 {b3.Ctx.Plan.Length:0.00}");

            // 평면 표시: 곡관 글 · 분기 글이 있다
            Ops.DrawMarks(doc, r2);
            var texts = new List<string>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                string g = CivilUtil.GroupName("MARK", r2.AlignHandle);
                if (gd.Contains(g))
                    foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(g), OpenMode.ForRead)).GetAllEntityIds())
                        if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is DBText t) texts.Add(t.TextString);
                tr.Commit();
            }
            Check("⑩ 평면 표시 — 굽은 점(번호 · 측점 · 꺾인 각) · 분기", texts.Count(t => t.StartsWith("Δ=36.9°", StringComparison.Ordinal)) == 2 && texts.Count(t => t.StartsWith("IP.", StringComparison.Ordinal)) == 2 && texts.Contains(tee.NameOn(300)),
                "굽은 점 라벨 [" + string.Join(" | ", texts.Where(t => t.StartsWith("Δ=", StringComparison.Ordinal) || t.StartsWith("IP.", StringComparison.Ordinal))) + "] · 분기 글 " + (texts.Contains(tee.NameOn(300)) ? tee.NameOn(300) : "없음"));
        });

        // ---------------------------------------------------------------- 지장물 SHP · 곡관 규격 보정(JACK 1130) — 창이 값을 넘기는 길 그대로(PipeArgs → 명령)
        Step("⑪ 지장물 SHP · 곡관 규격 보정", () =>
        {
            var all = PipeStore.All(db);
            var r = all.First(x => x.Name.StartsWith("평면시험", StringComparison.Ordinal));
            PipeStore.SetCurrent(db, r.AlignHandle);
            int before = r.Obstacles.Count;
            // 끝 직선(y = 0 · x 260 ~ 400)을 x = 300 에서 가로지르는 선 하나 + 멀리 떨어진 선 하나. 칸: 관경(mm) · 심도(m)
            string shp = Path.Combine(dir, "obst_test.shp");
            WriteTestShp(shp, new[] { new[] { (300.0, -50.0), (300.0, 50.0) }, new[] { (9000.0, 9000.0), (9100.0, 9000.0) } }, new[] { ("600", "1.8"), ("300", "1.0") });
            PipeArgs.Set("DHPIPEOBSTSHP", new Dictionary<string, string> { ["path"] = shp, ["okind"] = "S", ["od"] = "250", ["odep"] = "1.2", ["fdia"] = "관경", ["fdep"] = "심도", ["diaunit"] = "mm" });
            new Commands.PipeCommands().ObstaclesFromShp();
            var r1 = PipeStore.Load(db, r.AlignHandle)!;
            var b1 = RouteBuilder.Build(db, r1, needProfile: false);
            var added = r1.Obstacles.Where(o => o.Kind == "하수" && Math.Abs(b1.Ctx.Plan.PointAt(o.Sta).X - 300) < 0.01).ToList();
            int lines = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                    if (id.ObjectClass.DxfName == "LWPOLYLINE" && tr.GetObject(id, OpenMode.ForRead) is Polyline pl && pl.Layer == PipeLayers.Obst + "-하수") lines++;
                tr.Commit();
            }
            Check("⑪ SHP 가져오기 — 노선과 만나는 곳이 지장물 · 관경 · 깊이는 SHP 칸에서 · 먼 선은 안 그림",
                r1.Obstacles.Count == before + 1 && added.Count == 1 && Math.Abs(added[0].Width - 0.6) < 1e-9 && Math.Abs(added[0].Depth - 1.8) < 1e-9 && lines == 1,
                $"지장물 {before} → {r1.Obstacles.Count} · x = 300 의 하수 {added.Count}개" + (added.Count == 1 ? $"(D{added[0].Width * 1000:0} · 깊이 {added[0].Depth:0.0})" : "") + $" · 그린 선 {lines}");

            // 보정: 방식만 바꾸는 명령은 노선을 안 건드린다 · ⚠ 굽은 점만 옮겨 맞춘다(허용폭 넉넉히 50 m · 시점 · 종점 고정)
            r1.Std.SnapTol = 50;
            PipeStore.Save(db, r1);
            var v0 = PlanOps.Vertices(db, r1);
            PipeArgs.Set("DHPIPESNAP", new Dictionary<string, string> { ["snap"] = "Y" });
            new Commands.PipeCommands().SnapBends();
            var r2 = PipeStore.Load(db, r.AlignHandle)!;
            bool same = BendSnap.MaxShift(v0, PlanOps.Vertices(db, r2)) < 1e-9;
            var before0 = BendPlan.Evaluate(r2, new PlanLine(v0));
            int warn0 = before0.Count(x => x.Verdict.Status == BendStatus.Unresolved);
            string fixMsg = PlanOps.MoveFixAll(doc, r2);
            var r3 = PipeStore.Load(db, r.AlignHandle)!;
            var v1 = PlanOps.Vertices(db, r3);
            var after0 = BendPlan.Evaluate(r3, new PlanLine(v1));
            bool ends = v1.Count == v0.Count && Math.Abs(v0[0].X - v1[0].X) + Math.Abs(v0[0].Y - v1[0].Y) + Math.Abs(v0[^1].X - v1[^1].X) + Math.Abs(v0[^1].Y - v1[^1].Y) < 1e-9;
            Check("⑪ 보정 — 방식 바꾸기는 노선 그대로 · ⚠ 굽은 점만 옮겨 맞춤 · 시점 · 종점 고정",
                same && r2.Std.BendSnap && warn0 > 0 && ends && after0.All(x => x.Verdict.Status != BendStatus.Unresolved),
                "앞 " + string.Join(" | ", before0.Select(x => x.Verdict.Text)) + " → " + fixMsg + " → 뒤 " + string.Join(" | ", after0.Select(x => x.Verdict.Text)));
        });

        // ---------------------------------------------------------------- 관리 라벨(기획서 5장 · JACK 1130): 손으로 옮긴 자리 보존 · 값만 갱신 · 원본 없는 기록 정리 · 글 꼴
        Step("⑫ 관리 라벨", () =>
        {
            var _all = new List<(string Text, Point3d At)>();
            var r = PipeStore.Load(db, PipeStore.All(db).First(x => x.Name.StartsWith("평면시험", StringComparison.Ordinal)).AlignHandle)!;
            Ops.DrawMarks(doc, r);
            string g = CivilUtil.GroupName("MARK", r.AlignHandle);
            // 평면 표시의 글(내용 → 자리) · 열쇠 달린 글 수
            Dictionary<string, Point3d> Texts(out int tagged)
            {
                var d = new Dictionary<string, Point3d>();
                _all = new List<(string, Point3d)>();
                tagged = 0;
                using var tr = db.TransactionManager.StartTransaction();
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(g), OpenMode.ForRead)).GetAllEntityIds())
                {
                    if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not DBText t) continue;
                    d[t.TextString] = t.AlignmentPoint;
                    _all.Add((t.TextString, t.AlignmentPoint));
                    using var rb = t.GetXDataForApplication(Ops.LabelApp);
                    if (rb != null) tagged++;
                }
                tr.Commit();
                return d;
            }
            // 글 하나를 손으로 옮긴다(MOVE 와 같은 일)
            void MoveText(string starts, Vector3d by)
            {
                using var tr = db.TransactionManager.StartTransaction();
                var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(g), OpenMode.ForRead)).GetAllEntityIds())
                    if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is DBText t && t.TextString.StartsWith(starts, StringComparison.Ordinal))
                    { t.UpgradeOpen(); t.TransformBy(Matrix3d.Displacement(by)); break; }
                tr.Commit();
            }
            var t0 = Texts(out int tagged0);
            string ip1 = t0.Keys.First(k => k.StartsWith("IP.1 ", StringComparison.Ordinal));
            // IP.1 의 둘째 줄 = 첫 줄에 가장 가까운 «곡관» 글(두 굽은 점의 둘째 줄은 글이 같을 수 있어 자리로 가린다)
            var line2Delta = _all.Where(x => x.Text.StartsWith("Δ=", StringComparison.Ordinal)).OrderBy(x => x.At.DistanceTo(t0[ip1])).First().At - t0[ip1];
            string teeText = r.Tees[0].NameOn(300);
            MoveText("IP.1 ", new Vector3d(7, 4, 0));
            MoveText(teeText, new Vector3d(-3, 5, 0));
            // 값을 바꾸고(관경 300 → 400) 다시 그린다: 옮긴 자리는 그대로 · 글만 바뀜 · 곡관 둘째 줄은 첫 줄을 따라감
            Ops.SetRun(r, 0, 1e9, PipeCatalog.Make("DCIP", 400), RouteBuilder.Build(db, r, needProfile: false).Ctx.Plan.Length);
            PipeStore.Save(db, r);
            Ops.DrawMarks(doc, r);
            var t1 = Texts(out int tagged1);
            var (labels, movedN, _) = Ops.LastLabels;
            var line2 = _all.Where(x => x.Text.StartsWith("Δ=", StringComparison.Ordinal)).OrderBy(x => x.At.DistanceTo(t0[ip1] + new Vector3d(7, 4, 0) + line2Delta)).FirstOrDefault();
            string bend2New = line2.Text ?? "";
            string teeNew = r.Tees[0].NameOn(400);
            bool ipKept = t1.TryGetValue(ip1, out var pIp) && pIp.DistanceTo(t0[ip1] + new Vector3d(7, 4, 0)) < 1e-6;
            bool line2Follows = bend2New != "" && line2.At.DistanceTo(t0[ip1] + new Vector3d(7, 4, 0) + line2Delta) < 1e-6;
            bool teeKept = t1.TryGetValue(teeNew, out var pTee) && pTee.DistanceTo(t0[teeText] + new Vector3d(-3, 5, 0)) < 1e-6;
            Check("⑫ 손으로 옮긴 라벨은 자리 그대로 · 값만 갱신", ipKept && line2Follows && teeKept && movedN == 2 && tagged0 > 10 && tagged1 == labels,
                $"관리 라벨 {labels} · 옮긴 것 {movedN} · IP.1 {(ipKept ? "그대로" : "어긋남")} · 곡관 둘째 줄 {(line2Follows ? "따라감" : "어긋남")}({bend2New}) · 분기 {(teeKept ? "그대로" : "어긋남")}({teeNew})");

            // 원본(분기)을 지우면 그 라벨의 옮긴 기록은 정리된다 · 한 번 더 그려도 IP.1 은 그 자리
            r.Tees.Clear();
            PipeStore.Save(db, r);
            Ops.DrawMarks(doc, r);
            int orphans = Ops.LastLabels.Orphans;
            Ops.DrawMarks(doc, r);
            var t2 = Texts(out _);
            Check("⑫ 원본 없는 옮긴 기록 정리 · 여러 번 그려도 자리 그대로", orphans == 1 && r.LabelMoves.Count == 1 && t2[ip1].DistanceTo(t0[ip1] + new Vector3d(7, 4, 0)) < 1e-6,
                $"정리 {orphans} · 남은 옮긴 기록 {r.LabelMoves.Count}({string.Join(" ", r.LabelMoves.Keys)})");

            // 글 꼴을 바꾼다 → 라벨 글이 그 꼴로(자리는 그대로) · 되돌리기 → 저절로 놓이는 자리
            r.Std.Labels["Bend1"] = "굽은 점 {번호} ({측점})";
            PipeStore.Save(db, r);
            Ops.DrawMarks(doc, r);
            var t3 = Texts(out _);
            string custom = t3.Keys.FirstOrDefault(k => k.StartsWith("굽은 점 1 (", StringComparison.Ordinal)) ?? "";
            bool fmtOk = custom != "" && t3[custom].DistanceTo(t0[ip1] + new Vector3d(7, 4, 0)) < 1e-6;
            PipeStore.SetCurrent(db, r.AlignHandle);
            PipeArgs.Set("DHPIPELABELRESET", new Dictionary<string, string>());
            new Commands.PipeCommands().ResetLabels();
            var t4 = Texts(out _);
            var r4 = PipeStore.Load(db, r.AlignHandle)!;
            Check("⑫ 글 꼴 바꾸기 · 옮긴 라벨 되돌리기", fmtOk && r4.LabelMoves.Count == 0 && custom != "" && t4.TryGetValue(custom, out var back) && back.DistanceTo(t0[ip1]) < 1e-6,
                $"바꾼 글 «{custom}» · 되돌린 뒤 옮긴 기록 {r4.LabelMoves.Count}");
        });

        // ---------------------------------------------------------------- 한 굽은 점에 곡관 하나 · 굽은 점 나누기 · 노선을 지우면 표시도(JACK 1130)
        Step("⑬ 굽은 점 나누기 · 노선 지움", () =>
        {
            var log = new StringBuilder();
            // 68.2° 로 꺾이는 노선 — 곡관 하나(가장 가까운 90° 와 21.8° 차이)로는 안 된다
            double rad = 68.2 * Math.PI / 180;
            var pts = new List<Point3d> { new(20, -120, 0), new(200, -120, 0), new(200 + 150 * Math.Cos(rad), -120 + 150 * Math.Sin(rad), 0) };
            var r = PlanOps.DrawRoute(doc, pts, surfId, "나누기시험", log);
            var b0 = BendPlan.Evaluate(r, new PlanLine(PlanOps.Vertices(db, r)));
            string msg = PlanOps.SplitAll(doc, r);
            var r1 = PipeStore.Load(db, r.AlignHandle)!;
            var pv = PlanOps.Vertices(db, r1);
            var b1 = BendPlan.Evaluate(r1, new PlanLine(pv));
            double gap = pv.Count == 4 ? Math.Sqrt(Math.Pow(pv[2].X - pv[1].X, 2) + Math.Pow(pv[2].Y - pv[1].Y, 2)) : -1;
            // 주철관 D300: 45° 다리 0.175 + 단관 1.0 + 22½° 다리 0.110 = 꺾인 점 사이 1.285 m(이음이 0.7° 를 넷에 나눠 가져 mm 만큼 다르다)
            Check("⑬ 한 굽은 점에 곡관 하나 — 안 되는 곳은 곡관 + 단관 + 곡관으로 나눔(실제 다리 길이)",
                b0.Count == 1 && b0[0].Verdict.Status == BendStatus.Unresolved && b1.Count == 2 && b1.All(x => x.Verdict.Status == BendStatus.Ok)
                && b1[0].Verdict.Chosen!.Product.Deg == 45 && b1[1].Verdict.Chosen!.Product.Deg == 22.5 && Math.Abs(gap - 1.285) < 0.01,
                $"나누기 전 «{(b0.Count == 1 ? b0[0].Verdict.Text : "?")}» → {msg} · 꺾인 점 사이 {gap:0.000} m · 제원 " + string.Join(" | ", b1.Select(x => x.Verdict.Text)));

            // 노선(선형)을 도면에서 그냥 지우면 — 남은 평면 표시(측점 · 라벨)를 정리한다
            string g = CivilUtil.GroupName("MARK", r1.AlignHandle);
            int marks = CivilUtil.GroupCount(db, g);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                tr.GetObject(CivilUtil.FromHandle(db, r1.AlignHandle), OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            int cleaned = PlanOps.CleanOrphanMarks(db);
            Check("⑬ 노선을 지우면 측점 · 라벨도 지워짐", marks > 10 && cleaned == 1 && CivilUtil.GroupCount(db, g) == 0 && PlanOps.CleanOrphanMarks(db) == 0,
                $"표시 {marks}개 → 정리 {cleaned}묶음 · 남은 것 {CivilUtil.GroupCount(db, g)}");
            // [이 노선 지우기] — 선형 · 표시 · 노선 자료
            var r2 = PlanOps.DrawRoute(doc, new List<Point3d> { new(300, 30, 0), new(380, 30, 0) }, surfId, "지움시험", log);
            Ops.DrawMarks(doc, r2);
            string h = r2.AlignHandle;
            PlanOps.DeleteRoute(doc, r2);
            Check("⑬ 노선 지우기 — 선형 · 표시 · 노선 자료", CivilUtil.FromHandle(db, h).IsNull && CivilUtil.GroupCount(db, CivilUtil.GroupName("MARK", h)) == 0 && PipeStore.Load(db, h) == null,
                $"선형 {(CivilUtil.FromHandle(db, h).IsNull ? "없음" : "남음")} · 표시 {CivilUtil.GroupCount(db, CivilUtil.GroupName("MARK", h))} · 자료 {(PipeStore.Load(db, h) == null ? "없음" : "남음")}");
        });

        // ★[EPANET 모드 계획 0단계] 모형에 관망을 실제 객체로 그리는 방식이 버티는가 — 실자료 크기(관 4천 · 계량기 3천)로 그리기 · 지우기 시간과 «끄면 0개»
        Step("⑭ EPANET 모드 기술 확인", () =>
        {
            var net = new DH.Pipe.Core.Hydro.RawNet();
            for (int ix = 0; ix < 45; ix++)
                for (int iy = 0; iy < 45; iy++)
                {
                    double x = 300000 + ix * 60, y = 500000 + iy * 60;
                    net.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { new DH.Pipe.Core.Geom.P2(x, y), new DH.Pipe.Core.Geom.P2(x + 60, y) }, DiaMm = 150 });
                    net.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { new DH.Pipe.Core.Geom.P2(x, y), new DH.Pipe.Core.Geom.P2(x, y + 60) }, DiaMm = 100 });
                    if ((ix + iy) % 2 == 0) net.Meters.Add(new DH.Pipe.Core.Hydro.RawMeter { At = new DH.Pipe.Core.Geom.P2(x + 20, y + 8), Demand = 0.01 });
                }
            net.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = new DH.Pipe.Core.Geom.P2(300000, 500000), Head = 60 });
            net.EnsureUids();
            var o = new DH.Pipe.Core.Hydro.RepairOptions();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var built = DH.Pipe.Core.Hydro.NetRepair.Build(net, o, null, 1.5, new DH.Pipe.Core.Hydro.NodeBook());
            long tBuild = sw.ElapsedMilliseconds; sw.Restart();
            int drawn = HydroOps.Draw(doc, net, built, null, null, null, 1000);
            long tDraw = sw.ElapsedMilliseconds; sw.Restart();
            int again = HydroOps.Draw(doc, net, built, null, null, null, 1000);          // 다시 그리기 = 지우고 그리기
            long tRedraw = sw.ElapsedMilliseconds;
            Check("⑭ 관 4천 · 계량기 1천으로 관망 만들기 · 모형에 그리기", built.Net.Pipes.Count == 4050 && drawn > 6000 && again == drawn && CivilUtil.GroupCount(db, HydroOps.Group) == drawn,
                $"절점 {built.Net.Nodes.Count} · 관 {built.Net.Pipes.Count} · 객체 {drawn} · 만들기 {tBuild} ms · 그리기 {tDraw} ms · 다시 그리기 {tRedraw} ms");
            // 사용자가 관망 레이어를 잠가 둔 채 모드를 꺼도 남는 객체가 없어야 한다
            using (var trL = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)trL.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId lid in lt)
                {
                    var l = (LayerTableRecord)trL.GetObject(lid, OpenMode.ForRead);
                    if (l.Name.StartsWith("DHP-관망-", StringComparison.Ordinal)) { l.UpgradeOpen(); l.IsLocked = true; }
                }
                trL.Commit();
            }
            sw.Restart();
            int left;
            using (var trE = db.TransactionManager.StartTransaction()) { CivilUtil.EraseGroup(db, trE, HydroOps.Group); trE.Commit(); }
            long tErase = sw.ElapsedMilliseconds;
            left = CountOnLayerPrefix(db, "DHP-관망-");
            Check("⑭ 모드를 끄면 관망 객체 0개 — 레이어가 잠겨 있어도", left == 0, $"남은 객체 {left} · 지우기 {tErase} ms");
        });

        // EPANET 모드 1b: 켜기 → 관 · 배수지 → 값 넣기 → 실제 EPANET 엔진으로 해석 → 색칠 → INP → 끄면 0개
        Step("⑮ EPANET 모드", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false;
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(1000, 1000), Q(1100, 1000) }, DiaMm = 200, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(1100, 1000), Q(1200, 1000) }, DiaMm = 150, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(1100, 1000), Q(1100, 1080) }, DiaMm = 100, Rough = 100 });
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(1000, 1000), Head = 50, Label = "Reservoir1" });
            st.P.Loose.Add(Q(1300, 1040));                       // 먼저 찍어 둔 절점(관 없음)
            EpaMode.Rebuild(doc, st);
            string IdAt(double x, double y) => st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6).Id;
            string a = IdAt(1200, 1000), b = IdAt(1100, 1080);
            st.P.Edits.Nodes[a] = new() { Demand = 5, Elev = 10 };
            st.P.Edits.Nodes[b] = new() { Demand = 2, Elev = 12 };
            string msg = EpaMode.Run(doc, st);
            double pa = st.Res != null && st.Res.Nodes.TryGetValue(a, out var oa) ? oa.Pressure : double.NaN, pb = st.Res != null && st.Res.Nodes.TryGetValue(b, out var ob) ? ob.Pressure : double.NaN;
            // ★[중간 점검 1209 E2] 가운데 절점(값을 안 넣음)은 지반고를 못 읽어 표고 0 → 전에는 «Run was successful.» · 이제 확인할 것(경고)으로 알린다
            bool zeroWarned = st.Status == "Warning messages were generated. See Status Report for details." && msg.Contains("표고를 못 읽어 0 으로 푼 절점 1곳", StringComparison.Ordinal);
            Check("⑮ 표고를 못 읽어 0 으로 푼 수요 절점이 있으면 «성공»이 아니라 경고로 알림(중간 점검 1209 E2)", zeroWarned, $"{st.Status} · {msg.Replace("\n", " / ")}");
            Check("⑮ 켜기 → 넣은 값(수요 · 표고)으로 EPANET 해석", (st.Status == "Run was successful." || zeroWarned) && pa > 30 && pa < 40 && pb > 30 && pb < 38,
                $"{st.Status} · 압력 {a} {pa:0.00} m · {b} {pb:0.00} m · {msg.Replace("\n", " / ")}");
            // 넣은 값은 관을 더해도 제 절점에 남는다(이름이 안 흔들림)
            st.P.Pipes.Insert(0, new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(1200, 1000), Q(1300, 1040) }, DiaMm = 100, Rough = 100 });
            EpaMode.Rebuild(doc, st);
            var na = st.Built!.Net.Node(a);
            Check("⑮ 관을 더해도 넣은 값이 제 절점에", na != null && Math.Abs(na.X - 1200) < 1e-6 && Math.Abs(na.Demand - 5) < 1e-9 && Math.Abs(na.Elev - 10) < 1e-9 && st.LooseIds.Count == 0 && st.Lost.Count == 0,
                $"{a} 자리 {(na == null ? "없음" : $"{na.X:0},{na.Y:0}")} · 수요 {na?.Demand} · 따로 선 절점 {st.LooseIds.Count} · 주인 잃은 값 {st.Lost.Count}");
            st.P.NodeView = "Pressure"; st.P.LinkView = "Velocity";
            EpaMode.Run(doc, st);
            int objs = CountOnLayerPrefix(db, "DHP-EPA-");
            string inp = EpaMode.Inp(doc, st);
            Check("⑮ 모형에 관망도 · INP 생성", objs == 9 && inp.Contains("[PIPES]") && inp.Contains("[RESERVOIRS]") && inp.Contains("Units\tCMD"), $"객체 {objs}(관 4 + 절점 5 — 절점의 채움은 화면에만 그리는 그림이라 객체가 아님) · INP {inp.Length}자");
            // 값만 바뀌면(보는 값 바꾸기 · 시각 넘기기) 객체를 다시 만들지 않고 색만 고친다
            {
                var before = st.Ent.ToDictionary(kv => kv.Key, kv => kv.Value);
                st.P.NodeView = "Elevation"; st.P.LinkView = "Flow";
                EpaMode.Draw(doc, st);
                bool same = st.Ent.Count == before.Count && before.All(kv => st.Ent.TryGetValue(kv.Key, out var id2) && id2 == kv.Value && !id2.IsErased);
                Check("⑮ 값만 바뀌면 객체는 그대로(색만 고침)", same && CountOnLayerPrefix(db, "DHP-EPA-") == objs, $"객체 {before.Count} → {st.Ent.Count} · 같은 객체 {same}");
                st.P.NodeView = "Pressure"; st.P.LinkView = "Velocity";
            }
            EpaMode.Off(doc);
            Check("⑮ 끄면 관망 객체 0개 · 자료는 도면에 남음", CountOnLayerPrefix(db, "DHP-EPA-") == 0 && EpaMode.Of(doc) == null && HydroOps.Load(db).Pipes.Count == 4 && HydroOps.Load(db).Edits.Nodes.Count == 2,
                $"남은 객체 {CountOnLayerPrefix(db, "DHP-EPA-")} · 저장된 관 {HydroOps.Load(db).Pipes.Count} · 넣은 값 {HydroOps.Load(db).Edits.Nodes.Count}");
        });

        // 지반고(GL): 지표면이 없는 자리는 등고선 묶음에서 — 한 번 받으면 도면에 넣어 두고, 모자란 칸만 더 받는다
        Step("⑯ 절점 GL = 등고선에서", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            int calls = 0, cellsAsked = 0;
            // 시험 등고선: 높이 = x / 10 (50 m 마다 세로 등고선 · 5 m 간격)
            HydroOps._glFillForTest = (f, cells) =>
            {
                calls++; cellsAsked += cells.Count;
                var lines = new List<(double, DH.Pipe.Core.Geom.P2[])>();
                foreach (var (ca, cb) in cells)
                    for (double x = ca * DH.Pipe.Core.Hydro.ContourField.Cell; x < (ca + 1) * DH.Pipe.Core.Hydro.ContourField.Cell - 1e-6; x += 50)
                        lines.Add((x / 10, new[] { Q(x, cb * DH.Pipe.Core.Hydro.ContourField.Cell), Q(x, (cb + 1) * DH.Pipe.Core.Hydro.ContourField.Cell) }));
                f.Add(cells, lines);
                return (true, $"시험 등고선 {lines.Count}가닥");
            };
            try
            {
                HydroOps.ClearField(db);
                EpaMode.On(doc);
                var st = EpaMode.Of(doc)!;
                st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false; st.P.Depth = 1.5; st.P.UseCover = true; st.P.SurfaceHandle = "";
                HydroOps.ClearField(db); calls = 0; cellsAsked = 0;      // 켤 때 앞 시험의 관으로 받은 것은 버린다
                st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(900100, 900000), Q(900220, 900000) }, DiaMm = 200, Rough = 100 });
                EpaMode.Rebuild(doc, st);
                double E(double x) => st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - x) < 1e-6).Elev;
                double e1 = E(900100), e2 = E(900220);
                Check("⑯ 절점 표고 = 등고선 사이 높이 − 관 깊이", calls == 1 && Math.Abs(e1 - (90010 - 1.5)) < 0.02 && Math.Abs(e2 - (90022 - 1.5)) < 0.02, $"받기 {calls}번 · {e1:0.00} · {e2:0.00}");
                EpaMode.Rebuild(doc, st);
                int stored = PipeStore.GetText(db, "HYDROGL").Length;
                Check("⑯ 다시 만들어도 서버에 안 감 · 도면에 넣어 둠", calls == 1 && stored > 0, $"받기 {calls}번 · 넣어 둔 글 {stored}자");
                // 절점을 옮김(같은 칸 안) → 안 받고 새 자리 높이 / 멀리 관을 더 그림 → 모자란 칸만
                st.P.Pipes[0].Pts[1] = Q(900180, 900050);
                st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(900180, 900050), Q(903030, 900050) }, DiaMm = 150, Rough = 100 });
                int before = cellsAsked;
                EpaMode.Rebuild(doc, st);
                double e3 = E(900180), e4 = E(903030);
                Check("⑯ 절점을 옮기면 그 자리 GL · 관을 더 그리면 모자란 칸만 받음", calls == 2 && cellsAsked - before <= 6 && Math.Abs(e3 - (90018 - 1.5)) < 0.02 && Math.Abs(e4 - (90303 - 1.5)) < 0.02,
                    $"받기 {calls}번 · 더 받은 칸 {cellsAsked - before} · {e3:0.00} · {e4:0.00}");
                st.P.Pipes.Clear();
                EpaMode.Off(doc);
            }
            finally { HydroOps._glFillForTest = null; HydroOps.ClearField(db); }
        });

        // 빈 자리에 찍은 배수지 · 절점 = 점 객체 · 객체 자료(OD) 표 «EPANET» 양방향
        Step("⑰ 배수지 제자리 · 점 객체 · OD", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false;
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(2000, 2000), Q(2100, 2000) }, DiaMm = 200, Rough = 100 });
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(2000, 2000), Head = 40, Label = "R1" });
            // 관에서 30 m 떨어진 빈 자리에 배수지를 먼저 찍는다
            st.P.Loose.Add(Q(2100, 2030));
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(2100, 2030), Head = 55, Label = "R2" });
            EpaMode.Rebuild(doc, st); EpaMode.Draw(doc, st);
            var near = st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - 2100) < 1e-6);
            Check("⑰ 빈 자리의 배수지는 제자리에(가까운 절점을 배수지로 안 바꿈)", st.LooseRes.Count == 1 && near.Kind == DH.Pipe.Core.Hydro.HydroNodeKind.Junction && st.NodeAt.Count(q => q.Value.Res) == 2,
                $"따로 선 배수지 {st.LooseRes.Count} · 가까운 절점 {near.Kind} · 배수지 기호 {st.NodeAt.Count(q => q.Value.Res)}");
            bool point;
            using (var trP = db.TransactionManager.StartTransaction()) { point = trP.GetObject(st.Ent["N:" + near.Id], OpenMode.ForRead) is DBPoint; trP.Commit(); }
            string resTag = st.NodeAt.First(q => q.Value.Res).Key;
            bool resPoint;
            using (var trP = db.TransactionManager.StartTransaction()) { resPoint = trP.GetObject(st.Ent[resTag], OpenMode.ForRead) is DBPoint; trP.Commit(); }
            Check("⑰ 절점 · 배수지 = 점 객체", point && resPoint, $"절점 {point} · 배수지 {resPoint}");
            // OD: 그릴 때 적고 → OD 쪽 값이 다르면 받아들인다(적어 둔 값을 일부러 바꿔 «OD 에서 고친 것»처럼)
            string ltag = st.Ent.Keys.First(k => k.StartsWith("L:", StringComparison.Ordinal));
            bool wrote = st.OdWritten.ContainsKey(ltag) && st.OdWritten[ltag][13] == "200";
            if (wrote) st.OdWritten[ltag][14] = "77";
            int got = wrote ? EpaOd.Pull(db, st) : -1;
            double? rough = st.P.Edits.Pipes.TryGetValue(ltag[2..], out var pe) ? pe.Rough : null;
            // 화면 없는 Civil 에는 지도 프로젝트가 없어 OD 를 못 쓴다 → 그때는 판정하지 않는다(통과로 세지 않음 — 실제 Civil 에서 확인할 것)
            if (EpaOd.Unavailable) PipeLog.Line("[자가 시험] ⑰ 객체 자료(OD) — 이 환경에는 지도 부품이 없어 판정 안 함");
            else Check("⑰ 객체 자료(OD) 표 «EPANET» — 적기 · 고친 값 받아들이기", wrote && got == 1 && rough == 100, $"적음 {st.OdWritten.Count}개 · 받아들인 칸 {got} · 조도 {rough}");
            st.P.Pipes.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new();
            EpaMode.Off(doc);
        });

        // 밸브 · 펌프: 관 사이에 선 꼴로 들어가고(10 cm) 양쪽 관의 수리 길이 합은 넣기 전 그대로 — 실제 엔진으로 해석
        Step("⑱ 밸브 · 펌프", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.Curves.Clear(); st.P.IncludeRoutes = false;
            // 배수지(수두 60) — 관 50 — [PRV 20 m] — 관 50 — 절점(수요 5) — 관 — [펌프 5 kW] — 관 — 절점(수요 2)
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3000, 3000), Q(3049.95, 3000) }, DiaMm = 200, Rough = 100, Len = 50 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3049.95, 3000), Q(3050.05, 3000) }, DiaMm = 200, Kind = "Valve", Props = new() { ["Type"] = "PRV", ["Setting"] = "20", ["Status"] = "None" } });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3050.05, 3000), Q(3100, 3000) }, DiaMm = 200, Rough = 100, Len = 50 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3100, 3000), Q(3149.95, 3000) }, DiaMm = 150, Rough = 100, Len = 50 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3149.95, 3000), Q(3150.05, 3000) }, DiaMm = 150, Kind = "Pump", Props = new() { ["Power"] = "5", ["Speed"] = "1", ["Status"] = "Open" } });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(3150.05, 3000), Q(3200, 3000) }, DiaMm = 150, Rough = 100, Len = 50 });
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(3000, 3000), Head = 60, Label = "R1" });
            EpaMode.Rebuild(doc, st);
            string IdAt(double x) => st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - x) < 1e-6).Id;
            string mid = IdAt(3100), end = IdAt(3200), afterValve = IdAt(3050.05);
            foreach (var nd in st.Built!.Net.Nodes) st.P.Edits.Nodes[nd.Id] = new() { Elev = 0 };
            st.P.Edits.Nodes[mid].Demand = 5; st.P.Edits.Nodes[end].Demand = 2;
            string msg = EpaMode.Run(doc, st);
            string status18 = st.Status;
            double pv = st.Res != null && st.Res.Nodes.TryGetValue(afterValve, out var ov) ? ov.Pressure : double.NaN;
            double pm = st.Res != null && st.Res.Nodes.TryGetValue(mid, out var om) ? om.Pressure : double.NaN, pe2 = st.Res != null && st.Res.Nodes.TryGetValue(end, out var oe) ? oe.Pressure : double.NaN;
            double lenSum = st.Built!.Net.Pipes.Where(q => q.Kind.Length == 0).Sum(q => q.Length);
            string inp = EpaMode.Inp(doc, st);
            Check("⑱ PRV 뒤 압력 = 설정 20 m · 펌프 뒤가 앞보다 높음 · 관 길이 합 그대로", status18 == "Run was successful." && Math.Abs(pv - 20) < 0.05 && pe2 > pm + 1 && Math.Abs(lenSum - 200) < 1e-6,
                $"{status18} · 밸브 뒤 {pv:0.00} · 펌프 앞 {pm:0.00} · 뒤 {pe2:0.00} · 관 길이 합 {lenSum:0.###} · {msg.Replace("\n", " / ")}");
            // 한글 알림: 펌프 곡선을 수요(2 L/s)보다 작게(설계점 0.5 L/s · 10 m → 최대 1 L/s) → «낼 수 있는 유량을 넘음»으로 그 펌프를 짚어 알린다
            var pumpRaw = st.P.Pipes.First(q => q.Kind == "Pump");
            st.P.Curves.Add(new DH.Pipe.Core.Hydro.HydroCurve { Id = "C1", Type = "PUMP", Pts = new() { new[] { 0.5, 10.0 } } });
            pumpRaw.Props["Power"] = ""; pumpRaw.Props["Curve"] = "C1";
            EpaMode.Run(doc, st);
            var issues = EpaDiagnose.Find(st);
            string pumpId = st.Built!.Net.Pipes.First(q => q.Kind == "Pump").Id;
            Check("⑱ 해석 알림(한글) — 펌프를 짚음", issues.Any(i => i.Tag == "L:" + pumpId && i.Title.Contains("유량을 넘음") && i.Why.Length > 0 && i.Fix.Length > 0),
                string.Join(" / ", issues.Take(3).Select(i => i.Title)));
            pumpRaw.Props["Power"] = "5"; pumpRaw.Props["Curve"] = ""; st.P.Curves.Clear();
            Check("⑱ INP 에 [VALVES] · [PUMPS] · 기호 2개", inp.Contains("[VALVES]") && inp.Contains("PRV") && inp.Contains("[PUMPS]") && inp.Contains("POWER") && st.SpecialAt.Count == 2, $"기호 {st.SpecialAt.Count} · INP {inp.Length}자");
            st.P.Pipes.Clear(); st.P.Sources.Clear(); st.P.Edits = new();
            EpaMode.Off(doc);
        });

        // 절점 끌어 옮기기: 점을 옮기면 붙은 관의 끝 · 이름 · 넣은 값이 따라가고 길이가 새로 / 밸브의 두 절점은 한 몸
        Step("⑲ 절점 끌어 옮기기", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false;
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(4000, 4000), Q(4100, 4000) }, DiaMm = 200, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(4100, 4000), Q(4149.95, 4000) }, DiaMm = 200, Rough = 100, Len = 50 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(4149.95, 4000), Q(4150.05, 4000) }, DiaMm = 200, Kind = "Valve", Props = new() { ["Type"] = "TCV", ["Setting"] = "0" } });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(4150.05, 4000), Q(4200, 4000) }, DiaMm = 200, Rough = 100, Len = 50 });
            EpaMode.Rebuild(doc, st); EpaMode.Draw(doc, st);
            string nid = st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - 4100) < 1e-6).Id, vid = st.Built.Net.Nodes.Single(n => Math.Abs(n.X - 4149.95) < 1e-6).Id;
            st.P.Edits.Nodes[nid] = new() { Demand = 3 };
            void MovePoint(string id, double x, double y)
            {
                using var trM = db.TransactionManager.StartTransaction();
                ((DBPoint)trM.GetObject(st.Ent["N:" + id], OpenMode.ForWrite)).Position = new Point3d(x, y, 0);
                trM.Commit();
            }
            // ① 보통 절점을 위로 30 m
            MovePoint(nid, 4100, 4030);
            bool seen = st.Moved.ContainsKey("N:" + nid);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaMove();
            var moved = st.Built!.Net.Node(nid);
            double l1 = st.Built.Net.Pipes.First(p => p.From == nid || p.To == nid).Length;
            Check("⑲ 절점을 옮기면 이름 · 넣은 값이 따라가고 붙은 관의 길이가 새로", seen && moved != null && Math.Abs(moved.Y - 4030) < 1e-6 && Math.Abs(moved.Demand - 3) < 1e-9 && Math.Abs(l1 - Math.Sqrt(100 * 100 + 30 * 30)) < 1e-6,
                $"감지 {seen} · {nid} 자리 {(moved == null ? "없음" : $"{moved.X:0.##},{moved.Y:0.##}")} · 수요 {moved?.Demand} · 길이 {l1:0.###}");
            // ② 밸브의 한쪽 절점을 아래로 20 m → 반대쪽도 같이(밸브 선은 10 cm 그대로)
            MovePoint(vid, 4149.95, 3980);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaMove();
            var valve = st.P.Pipes.First(p => p.Kind == "Valve");
            double vlen = valve.Length;
            Check("⑲ 밸브의 두 절점은 한 몸(밸브는 늘 한 점)", Math.Abs(vlen - 0.1) < 1e-6 && Math.Abs(valve.Pts[0].Y - 3980) < 1e-6 && Math.Abs(valve.Pts[^1].Y - 3980) < 1e-6 && st.Built!.Net.Node(vid) != null,
                $"밸브 선 {vlen:0.###} m · 양 끝 Y {valve.Pts[0].Y:0.##} / {valve.Pts[^1].Y:0.##}");
            st.P.Pipes.Clear(); st.P.Edits = new();
            EpaMode.Off(doc);
        });

        // File 메뉴: .net 으로 저장 → 비움 → 다시 열기 → 같은 관망 · 같은 해석
        Step("⑳ EPANET 파일(.net) 저장 · 열기", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            EpaFiles.Clear(st);
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(5000, 5000), Q(5050, 5020), Q(5100, 5000) }, DiaMm = 200, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(5100, 5000), Q(5100.1, 5000) }, DiaMm = 200, Kind = "Valve", Props = new() { ["Type"] = "PRV", ["Setting"] = "25", ["Status"] = "None" } });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(5100.1, 5000), Q(5200, 5000) }, DiaMm = 150, Rough = 110 });
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(5000, 5000), Head = 70, Label = "R1" });
            EpaMode.Rebuild(doc, st);
            string end = st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - 5200) < 1e-6).Id;
            foreach (var nd in st.Built.Net.Nodes) st.P.Edits.Nodes[nd.Id] = new() { Elev = 3 };
            st.P.Edits.Nodes[end].Demand = 4;
            EpaMode.Run(doc, st);
            double p1 = st.Res != null && st.Res.Nodes.TryGetValue(end, out var o1) ? o1.Pressure : double.NaN;
            string path = System.IO.Path.Combine(dir, "시험.net");
            string saved = EpaFiles.Save(doc, st, path);
            var back = DH.Pipe.Core.Hydro.EpaNetFile.Read(System.IO.File.ReadAllBytes(path));
            Check("⑳ .net 으로 저장(EPANET 2.2 판)", back.Version == DH.Pipe.Core.Hydro.EpaNetFile.Version2 && back.Junctions.Count == 3 && back.Reservoirs.Count == 1 && back.Pipes.Count == 2 && back.Valves.Count == 1 && back.Pipes[0].Vertices.Count == 1,
                saved + $" · 판 {back.Version} · 꺾인 점 {back.Pipes[0].Vertices.Count}");
            EpaFiles.Clear(st);
            var idsBefore = string.Join(",", back.Junctions.Select(q => q.Id).Concat(back.Pipes.Select(q => q.Id)).Concat(back.Valves.Select(q => q.Id)).OrderBy(q => q));
            var notes = EpaFiles.Open(doc, st, path);
            var n2 = st.Built!.Net.Nodes.SingleOrDefault(n => Math.Abs(n.X - 5200) < 1e-6);
            string idsAfter = string.Join(",", st.Built.Net.Nodes.Where(n => n.Kind == DH.Pipe.Core.Hydro.HydroNodeKind.Junction).Select(n => n.Id).Concat(st.Built.Net.Pipes.Select(p => p.Id)).OrderBy(q => q));
            Check("⑳ 이름(ID)이 파일을 거쳐도 그대로(EPANET 식 1 · 2 · 3 …)", idsBefore == idsAfter && n2?.Id == end && end.All(char.IsDigit), $"저장 {idsBefore} · 열기 {idsAfter} · 끝 절점 {end} → {n2?.Id}");
            EpaMode.Run(doc, st);
            double p2 = n2 != null && st.Res != null && st.Res.Nodes.TryGetValue(n2.Id, out var o2) ? o2.Pressure : double.NaN;
            Check("⑳ 비우고 다시 열면 같은 관망 · 같은 해석", st.Built.Net.Pipes.Count == 3 && st.Built.Net.Pipes.Count(p => p.Kind == "Valve") == 1 && n2 != null && Math.Abs(n2.Demand - 4) < 1e-9 && Math.Abs(n2.Elev - 3) < 1e-9
                && st.P.Pipes[0].Pts.Count == 3 && Math.Abs(p1 - p2) < 0.01 && Math.Abs(p2 - 25) < 0.5,
                $"관 {st.Built.Net.Pipes.Count} · 끝 절점 수요 {n2?.Demand} · 표고 {n2?.Elev} · 압력 {p1:0.00} → {p2:0.00} · {string.Join(" / ", notes)}");
            EpaFiles.Clear(st); HydroOps.Save(db, st.P);
            EpaMode.Off(doc);
        });

        // 탱크 · 3D: 절점 = 표고 높이의 점 · 관 = 양 끝 절점 높이를 잇는 3D 폴리선 · 탱크는 [TANKS] 로
        Step("㉑ 탱크 · 3D 객체", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            EpaFiles.Clear(st);
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(6000, 6000), Q(6050, 6040), Q(6100, 6000) }, DiaMm = 200, Rough = 100 });
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(6000, 6000), Label = "T1", Tank = true, Props = new() { ["Elev"] = "40", ["InitLevel"] = "10", ["MinLevel"] = "0", ["MaxLevel"] = "20", ["Diameter"] = "30" } });
            EpaMode.Rebuild(doc, st);
            string end = st.Built!.Net.Nodes.Single(n => Math.Abs(n.X - 6100) < 1e-6).Id, tk = st.Built.Net.Nodes.Single(n => n.Tank).Id;
            st.P.Edits.Nodes[end] = new() { Elev = 12, Demand = 3 };
            string msg = EpaMode.Run(doc, st);
            string status = st.Status;
            double head = st.Res != null && st.Res.Nodes.TryGetValue(tk, out var ot) ? ot.Head : double.NaN;
            string inp = st.Built!.Net.ToInp();
            Check("㉑ 탱크: 바닥 40 + 수위 10 = 수두 50 · INP 의 [TANKS]", status == "Run was successful." && Math.Abs(head - 50) < 0.01 && inp.Contains("[TANKS]") && !inp.Contains("[RESERVOIRS]\r\n" + tk),
                $"{status} · 탱크 수두 {head:0.00} · {msg.Replace("\n", " / ")}");
            double zEnd, zTank, zFirst, zLast, zMid; bool is3d;
            using (var trZ = db.TransactionManager.StartTransaction())
            {
                zEnd = ((DBPoint)trZ.GetObject(st.Ent["N:" + end], OpenMode.ForRead)).Position.Z;
                zTank = ((DBPoint)trZ.GetObject(st.Ent["N:" + tk], OpenMode.ForRead)).Position.Z;
                // ★[JACK 1204 «offset 등 캐드 기능으로도 관로»] 관 = 평면 폴리선(LWPOLYLINE · 높이 0) — 3D 폴리선은 간격띄우기가 안 된다
                var link = trZ.GetObject(st.Ent.First(kv => kv.Key.StartsWith("L:", StringComparison.Ordinal)).Value, OpenMode.ForRead) as Autodesk.AutoCAD.DatabaseServices.Polyline;
                is3d = link == null;
                var zs = new List<double>();
                if (link != null) for (int k = 0; k < link.NumberOfVertices; k++) zs.Add(link.GetPoint3dAt(k).Z);
                zFirst = zs.Count > 0 ? zs[0] : double.NaN; zLast = zs.Count > 0 ? zs[^1] : double.NaN; zMid = zs.Count == 3 ? zs[1] : double.NaN;
                trZ.Commit();
            }
            Check("㉑ 관망도는 평면(높이 0) — 절점 · 탱크 · 관 모두 · 관은 평면 폴리선", !is3d && Math.Abs(zEnd) < 1e-9 && Math.Abs(zTank) < 1e-9 && Math.Abs(zFirst) < 1e-9 && Math.Abs(zLast) < 1e-9 && Math.Abs(zMid) < 1e-9,
                $"평면 폴리선 아님 {is3d} · 절점 Z {zEnd:0.##} · 탱크 Z {zTank:0.##} · 관 Z {zFirst:0.##} → {zMid:0.##} → {zLast:0.##}");
            EpaFiles.Clear(st); HydroOps.Save(db, st.P);
            EpaMode.Off(doc);
        });

        // EPANET 의 예제(Net1 — 미국 단위 · 탱크 · 펌프 곡선 · 수요 패턴 · 제어 · 24 시간)를 열어 풀고 EPANET 이 내는 값과 견준다
        Step("㉒ EPANET 예제 Net1 — 시간 모의", () =>
        {
            string net1 = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EPANET Projects", "Examples", "net1.net");
            if (!System.IO.File.Exists(net1)) { PipeLog.Line("[자가 시험] ㉒ EPANET 예제 파일이 이 PC 에 없어 판정 안 함 — " + net1); return; }
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            var notes = EpaFiles.Open(doc, st, net1);
            string msg = EpaMode.Run(doc, st);
            string status = st.Status;
            var o = st.Res?.Out;
            // EPANET 2.2 가 Net1 의 0 시에 내는 값: 절점 10 수두 1004.35 ft · 관 10 유량 1866.18 GPM · 탱크 2 수두 970 ft
            double h10 = st.Res != null && st.Res.Nodes.TryGetValue("10", out var n10) ? n10.Head : double.NaN;
            double q10 = st.Res != null && st.Res.Pipes.TryGetValue("10", out var p10) ? p10.Flow : double.NaN;
            double hTank = st.Res != null && st.Res.Nodes.TryGetValue("2", out var n2) ? n2.Head : double.NaN;
            Check("㉒ 0 시의 값이 EPANET 과 같다(미터계로 바꿔 견줌)", status.StartsWith("Run was successful", StringComparison.Ordinal) && o != null && o.Periods == 25
                && Math.Abs(h10 - 1004.35 * 0.3048) < 0.05 && Math.Abs(q10 - 1866.18 * 0.0630902) < 0.1 && Math.Abs(hTank - 970 * 0.3048) < 0.02,
                $"{status} · 보고 시각 {o?.Periods} · 절점 10 수두 {h10:0.000}(EPANET {1004.35 * 0.3048:0.000}) · 관 10 유량 {q10:0.000}(EPANET {1866.18 * 0.0630902:0.000}) · 탱크 {hTank:0.000} · {string.Join(" / ", notes)}");
            // 12 시로 옮기면 값이 바뀐다(수요 패턴 · 탱크 수위)
            st.Res?.Show(12);
            double h10b = st.Res != null && st.Res.Nodes.TryGetValue("10", out var n10b) ? n10b.Head : double.NaN;
            double hTankB = st.Res != null && st.Res.Nodes.TryGetValue("2", out var n2b) ? n2b.Head : double.NaN;
            // 보고서 자료(표 · 그래프 · 전체 보고서 · 에너지)가 같은 결과에서 나온다
            var j10 = st.Built!.Net.Node("10")!;
            double pr0 = EpaReports.NodeAt(st, j10, "Pressure", 0) ?? double.NaN;
            string full = st.Res?.Out != null ? EpaReports.FullText(st) : "";
            var en = st.Res?.Out?.Energy;
            Check("㉒ 표 · 전체 보고서 · 펌프 에너지", Math.Abs(pr0 - (1004.35 - 710) * 0.3048) < 0.05 && full.Contains("Node Results at 0:00 Hrs") && full.Contains("Link Results at 24:00 Hrs") && en != null && en.Count == 1 && en[0].Utilization > 10 && en[0].AvgKw > 1,
                $"절점 10 압력 {pr0:0.000} m · 보고서 {full.Length:N0}자 · 펌프 가동률 {(en != null && en.Count > 0 ? en[0].Utilization : 0):0.0} % · 평균 {(en != null && en.Count > 0 ? en[0].AvgKw : 0):0.0} kW");
            // 수질(염소): 처음 농도 0.5 mg/L · 배수지의 공급 농도 1.0 mg/L — 펌프가 도는 동안 절점 10 은 1.0 에 가까워진다
            var oq = st.Res?.Out;
            double q0 = EpaReports.NodeAt(st, j10, "Quality", 0) ?? double.NaN, qMax = double.NaN;
            if (oq != null) { qMax = 0; for (int t = 0; t < oq.Periods; t++) qMax = Math.Max(qMax, EpaReports.NodeAt(st, j10, "Quality", t) ?? 0); }
            Check("㉒ 수질(염소) — 처음 0.5 mg/L · 공급 1.0 mg/L", oq != null && oq.QualityKind == 1 && Math.Abs(q0 - 0.5) < 0.01 && qMax > 0.9 && qMax < 1.01, $"수질 종류 {oq?.QualityKind} · 절점 10: 0 시 {q0:0.00} · 최대 {qMax:0.00} mg/L");
            // 측정값 견주기: 절점 10 의 0 시 압력을 «측정값»으로 넣으면 오차 0 · 다른 값이면 그만큼
            var obs = EpaExtras.ReadCalib("10  0  " + pr0.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "\n    12:00  50\n; 메모 줄\n");
            string calib = oq != null ? EpaExtras.CalibText(st, "Pressure", obs) : "";
            Check("㉒ 측정값 견주기(Calibration)", obs.Count == 2 && obs[1].Time == 12 * 3600 && calib.Contains("Network") && calib.Contains("Correlation"), $"측정 {obs.Count}줄 · {calib.Split('\n').FirstOrDefault(l => l.Contains("Network"))?.Trim()}");
            Check("㉒ 시간을 옮기면 그 시각의 값(탱크 수위가 변함)", st.Res?.Period == 12 && Math.Abs(hTankB - hTank) > 0.5 && !double.IsNaN(h10b), $"12 시: 절점 10 수두 {h10b:0.000} · 탱크 {hTankB:0.000}(0 시 {hTank:0.000})");
            EpaFiles.Clear(st); HydroOps.Save(db, st.P);
            EpaMode.Off(doc);
        });

        // 검토 1203: 저장하면 끊긴 덩어리 · 외톨이 절점이 파일에서 빠지던 것 — 파일에는 있는 것 전부가 들어가야 한다
        Step("㉓ 끊긴 관 · 외톨이 절점까지 저장", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            EpaFiles.Clear(st);
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(7000, 7000), Q(7100, 7000) }, DiaMm = 200, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(7500, 7500), Q(7600, 7500) }, DiaMm = 150, Rough = 100 });      // 공급 점과 안 이어진 관
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(7000, 7000), Head = 30, Label = "R1" });
            st.P.Loose.Add(Q(7300, 7300));                                                                                                  // 관이 안 붙은 절점
            EpaMode.Rebuild(doc, st);
            int solved = st.Built!.Net.Pipes.Count;
            string path = System.IO.Path.Combine(dir, "끊긴것.net");
            EpaFiles.Save(doc, st, path);
            var back = DH.Pipe.Core.Hydro.EpaNetFile.Read(System.IO.File.ReadAllBytes(path));
            Check("㉓ 해석에서는 1개 · 파일에는 관 2개 · 절점 4개 · 배수지 1개", solved == 1 && back.Pipes.Count == 2 && back.Junctions.Count == 4 && back.Reservoirs.Count == 1,
                $"해석용 관 {solved} · 파일의 관 {back.Pipes.Count} · 절점 {back.Junctions.Count} · 배수지 {back.Reservoirs.Count}");
            EpaFiles.Clear(st);
            EpaFiles.Open(doc, st, path);
            Check("㉓ 다시 열면 끊긴 관 · 외톨이 절점이 그대로", st.P.Pipes.Count == 2 && st.P.Loose.Count == 1 && st.Built!.Cut.Count == 1, $"관 {st.P.Pipes.Count} · 외톨이 {st.P.Loose.Count} · 빠진 관 {st.Built!.Cut.Count}");
            EpaFiles.Clear(st); HydroOps.Save(db, st.P);
            EpaMode.Off(doc);
        });

        // 관로 임계점 끊기: 500 m 를 넘는 관의 길에서 양 끝보다 높은 점 · 낮은 점에 절점을 넣는다(짧은 관은 안 건드림)
        Step("㉔ 관로 임계점 끊기", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            // 시험 등고선: x = 900400 에서 가장 높은 «고개»(높이 100) · 양쪽으로 10 m 에 1 m 씩 내려감
            HydroOps._glFillForTest = (f, cells) =>
            {
                var lines = new List<(double, DH.Pipe.Core.Geom.P2[])>();
                foreach (var (ca, cb) in cells)
                    for (double x = ca * DH.Pipe.Core.Hydro.ContourField.Cell; x < (ca + 1) * DH.Pipe.Core.Hydro.ContourField.Cell - 1e-6; x += 50)
                        lines.Add((100 - Math.Abs(x - 900400) / 10, new[] { Q(x, cb * DH.Pipe.Core.Hydro.ContourField.Cell), Q(x, (cb + 1) * DH.Pipe.Core.Hydro.ContourField.Cell) }));
                f.Add(cells, lines);
                return (true, "시험 등고선");
            };
            try
            {
                HydroOps.ClearField(db);
                EpaMode.On(doc);
                var st = EpaMode.Of(doc)!;
                EpaFiles.Clear(st); st.P.IncludeRoutes = false; st.P.Depth = 1.5; st.P.UseCover = true; st.P.SurfaceHandle = "";
                st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(900100, 900000), Q(900700, 900000) }, DiaMm = 200, Rough = 100 });      // 600 m · 가운데가 고개
                st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(900200, 900100), Q(900600, 900100) }, DiaMm = 200, Rough = 100 });      // 400 m · 고개를 넘지만 짧아서 안 봄
                EpaMode.Rebuild(doc, st); EpaMode.Draw(doc, st);
                PipeArgs.Set("DHEPACRIT", new Dictionary<string, string> { ["minlen"] = "500" });      // 값을 주면 창 없이 돈다
                new Commands.PipeCommands().EpaCritical();
                var net = st.Built!.Net;
                var top = net.Nodes.Where(n => Math.Abs(n.Y - 900000) < 1e-6 && n.X > 900150 && n.X < 900650).ToList();
                Check("㉔ 600 m 관은 고개에서 나뉘고 400 m 관은 그대로", net.Pipes.Count == 3 && top.Count == 1 && Math.Abs(top[0].X - 900400) <= 10 && net.Nodes.Count(n => Math.Abs(n.Y - 900100) < 1e-6) == 2,
                    $"관 {net.Pipes.Count} · 새 절점 {(top.Count == 1 ? $"x {top[0].X:0} · 표고 {top[0].Elev:0.00}" : top.Count + "개")}");
                Check("㉔ 새 절점의 표고 = 그 자리 지반고 − 관 깊이(양 끝보다 높음)", top.Count == 1 && top[0].Elev > 95 && top[0].Elev < 99, top.Count == 1 ? $"{top[0].Elev:0.00}(양 끝 68.5)" : "절점 없음");
                PipeArgs.Set("DHEPACRIT", new Dictionary<string, string> { ["minlen"] = "500" });      // 값을 주면 창 없이 돈다
                new Commands.PipeCommands().EpaCritical();
                Check("㉔ 다시 눌러도 더 안 나뉨(나뉜 토막은 500 m 가 안 됨)", st.Built!.Net.Pipes.Count == 3, $"관 {st.Built!.Net.Pipes.Count}");
                EpaFiles.Clear(st); HydroOps.Save(db, st.P);
                EpaMode.Off(doc);
            }
            finally { HydroOps._glFillForTest = null; HydroOps.ClearField(db); }
        });

        // 원지반 수정: 선 둘레의 띠만 남기고 진짜로 줄인다(새로 짓고 → 확인하고 → 옛 것을 지운다)
        Step("㉕ 원지반 수정(띠만 남기고 줄임)", () =>
        {
            string keepSurf = PipeStore.GetText(db, "SURFACE");
            ObjectId sid = CivilDb.TinSurface.Create(db, "DHP줄임시험");
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var tin = (CivilDb.TinSurface)tr.GetObject(sid, OpenMode.ForWrite);
                var pc = new Point3dCollection();
                for (double x = 0; x <= 1000; x += 20) for (double y = 0; y <= 400; y += 20) pc.Add(new Point3d(800000 + x, 800000 + y, x / 10));
                tin.AddVertices(pc);
                tr.Commit();
            }
            var line = new List<Point2d> { new(800100, 800200), new(800900, 800200) };
            var r = GroundTrim.Run(doc, sid, new[] { line }, 100);
            double zIn = double.NaN; bool outGone = false, oldGone = sid.IsErased; string nm = "";
            ObjectId neo = CivilUtil.FromHandle(db, PipeStore.GetText(db, "SURFACE"));
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var tin = (CivilDb.TinSurface)tr.GetObject(neo, OpenMode.ForRead);
                nm = tin.Name;
                try { zIn = tin.FindElevationAtXY(800500, 800200); } catch { }
                try { tin.FindElevationAtXY(800500, 800380); } catch { outGone = true; }
                tr.Commit();
            }
            Check("㉕ 띠 안의 점만 남음 · 이름 그대로 · 옛 면은 지워짐", r.Kept < r.Before && r.Kept > 50 && r.After > r.Kept && nm == "DHP줄임시험" && oldGone, $"점 {r.Before} → 옛 점 {r.Kept} + 읽은 점 {r.After - r.Kept} · 삼각형 {r.TrisBefore} → {r.TrisAfter} · 이름 {nm} · 옛 면 지워짐 {oldGone}");
            Check("㉕ 띠 안의 높이는 그대로 · 띠 밖은 없음", Math.Abs(zIn - 50) < 0.01 && outGone, $"띠 안 {zIn:0.00}(50) · 띠 밖 없음 {outGone}");
            // 위성지도 오리기: 작은 그림 한 장을 깔고 원지반 테두리대로 오려지는지
            try
            {
                string png = System.IO.Path.Combine(dir, "sat_test.png");
                var bmp = new System.Windows.Media.Imaging.WriteableBitmap(64, 32, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = System.IO.File.Create(png)) enc.Save(fs);
                ObjectId imgId, defId;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    ObjectId dictId = RasterImageDef.GetImageDictionary(db);
                    if (dictId.IsNull) dictId = RasterImageDef.CreateImageDictionary(db);
                    var dict = (DBDictionary)tr.GetObject(dictId, OpenMode.ForWrite);
                    var def = new RasterImageDef { SourceFileName = png };
                    def.Load();
                    defId = dict.SetAt("DHP_SAT_TEST", def);
                    tr.AddNewlyCreatedDBObject(def, true);
                    var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                    if (!lt.Has(BasemapClip.Layer)) { var lr = new LayerTableRecord { Name = BasemapClip.Layer }; lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true); }
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                    var ri = new RasterImage();
                    ri.SetDatabaseDefaults();
                    ri.ImageDefId = defId;
                    ri.Orientation = new CoordinateSystem3d(new Point3d(800000, 800000, 0), new Vector3d(1000, 0, 0), new Vector3d(0, 400, 0));
                    ri.Layer = BasemapClip.Layer;
                    imgId = ms.AppendEntity(ri);
                    tr.AddNewlyCreatedDBObject(ri, true);
                    RasterImage.EnableReactors(true);
                    ri.AssociateRasterDef(def);
                    tr.Commit();
                }
                int cut = BasemapClip.Apply(db);
                bool clipped = false; int nClip = 0; double w = 0, h = 0;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ri = (RasterImage)tr.GetObject(imgId, OpenMode.ForRead);
                    clipped = ri.IsClipped; var cb = ri.GetClipBoundary(); nClip = cb.Count;
                    var m = ri.PixelToModelTransform;
                    var ps = cb.Cast<Point2d>().Select(p => new Point3d(p.X, p.Y, 0).TransformBy(m)).ToList();
                    w = ps.Max(p => p.X) - ps.Min(p => p.X); h = ps.Max(p => p.Y) - ps.Min(p => p.Y);
                    tr.Commit();
                }
                Check("㉕ 위성지도를 원지반 테두리대로 오림", cut == 1 && clipped && nClip > 4 && Math.Abs(w - 900) < 30 && Math.Abs(h - 100) < 30, $"오린 것 {cut} · 오려짐 {clipped} · 꼭짓점 {nClip} · 오린 크기 {w:0} × {h:0} m(띠 약 900 × 100)");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    tr.GetObject(imgId, OpenMode.ForWrite).Erase();
                    tr.GetObject(defId, OpenMode.ForWrite).Erase();
                    tr.Commit();
                }
            }
            catch (System.Exception ex) { Check("㉕ 위성지도를 원지반 테두리대로 오림", false, ex.GetType().Name + " " + ex.Message); }
            using (var tr = db.TransactionManager.StartTransaction()) { tr.GetObject(neo, OpenMode.ForWrite).Erase(); tr.Commit(); }
            PipeStore.SetText(db, "SURFACE", keepSurf);
        });

        // 도면에서 고르기: Ctrl = 이어진 것 모두 · Alt = 같은 레이어의 선 · 폴리선
        Step("㉖ 도면에서 고르기(연결 · 레이어)", () =>
        {
            var made = new List<ObjectId>();
            ObjectId a, b, c, d;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                foreach (string ln in new[] { "DHP고르기X", "DHP고르기Y" })
                    if (!lt.Has(ln)) { var lr = new LayerTableRecord { Name = ln }; lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true); }
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                ObjectId Add(Entity e, string layer) { e.Layer = layer; var id = ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); made.Add(id); return id; }
                a = Add(new Line(new Point3d(700000, 700000, 0), new Point3d(700010, 700000, 0)), "DHP고르기X");
                var pl = new Polyline(); pl.AddVertexAt(0, new Point2d(700010, 700000), 0, 0, 0); pl.AddVertexAt(1, new Point2d(700010, 700010), 0, 0, 0); pl.AddVertexAt(2, new Point2d(700020, 700010), 0, 0, 0);
                b = Add(pl, "DHP고르기X");
                c = Add(new Line(new Point3d(700100, 700100, 0), new Point3d(700110, 700100, 0)), "DHP고르기X");
                // 다른 레이어 · b 의 가운데 꼭짓점에 끝이 닿음
                d = Add(new Line(new Point3d(700010, 700010, 0), new Point3d(700010, 700030, 0)), "DHP고르기Y");
                Add(new Circle(new Point3d(700000, 700000, 0), Vector3d.ZAxis, 3), "DHP고르기X");
                tr.Commit();
            }
            var con = new NetPick.Graph(db).Connected(a);
            var lay = NetPick.SameLayer(db, a);
            Check("㉖ Ctrl = 이어진 것 모두(다른 레이어 포함 · 떨어진 것 제외)", con.Count == 3 && con.Contains(b) && con.Contains(d) && !con.Contains(c), $"{con.Count}개(3)");
            Check("㉖ Alt = 같은 레이어의 선 · 폴리선만(원 제외)", lay.Count == 3 && lay.Contains(c) && !lay.Contains(d), $"{lay.Count}개(3)");
            using (var tr = db.TransactionManager.StartTransaction()) { foreach (ObjectId id in made) tr.GetObject(id, OpenMode.ForWrite).Erase(); tr.Commit(); }
        });

        // 도면에서 가져온 관: 도면의 객체를 고치면 다음에 읽을 때 따라온다
        Step("㉗ 도면 객체를 고치면 관망에 반영", () =>
        {
            string keep = PipeStore.GetText(db, "HYDRO");
            ObjectId a, b;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var l1 = new Line(new Point3d(710000, 710000, 0), new Point3d(710100, 710000, 0)); a = ms.AppendEntity(l1); tr.AddNewlyCreatedDBObject(l1, true);
                var l2 = new Line(new Point3d(710100, 710000, 0), new Point3d(710100, 710080, 0)); b = ms.AppendEntity(l2); tr.AddNewlyCreatedDBObject(l2, true);
                tr.Commit();
            }
            var p = new HydroProject();
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { a, b }, 0));
            p.Pipes[0].DiaMm = 200;
            HydroOps.Save(db, p);
            var same = HydroOps.Load(db);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                ((Line)tr.GetObject(a, OpenMode.ForWrite)).EndPoint = new Point3d(710150, 710000, 0);
                tr.GetObject(b, OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            var neo = HydroOps.Load(db);
            Check("㉗ 안 고쳤으면 그대로 · 늘인 선은 늘어나고(구경 지킴) · 지운 선은 빠짐",
                same.Pipes.Count == 2 && neo.Pipes.Count == 1 && Math.Abs(neo.Pipes[0].Length - 150) < 1e-6 && Math.Abs(neo.Pipes[0].DiaMm - 200) < 1e-9,
                $"고치기 전 {same.Pipes.Count}개 · 뒤 {neo.Pipes.Count}개 · 길이 {(neo.Pipes.Count > 0 ? neo.Pipes[0].Length : 0):0.#}(150) · 구경 {(neo.Pipes.Count > 0 ? neo.Pipes[0].DiaMm : 0):0}(200)");
            using (var tr = db.TransactionManager.StartTransaction()) { tr.GetObject(a, OpenMode.ForWrite).Erase(); tr.Commit(); }
            PipeStore.SetText(db, "HYDRO", keep);
        });

        // EPANET 모드: 도면의 원래 레이어를 끄고(관망 레이어는 둠) 다시 켠다 — 원래 꺼져 있던 것은 그대로
        Step("㉘ EPANET 모드에서 도면의 원래 것 가리기", () =>
        {
            ObjectId a, b, c;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                ObjectId Make(string n, bool off) { if (lt.Has(n)) return lt[n]; var lr = new LayerTableRecord { Name = n, IsOff = off }; var id = lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true); return id; }
                a = Make("DHP가림_켜짐", false); b = Make("DHP가림_꺼짐", true); c = Make("DHP-EPA-가림시험", false);
                tr.Commit();
            }
            bool Off(ObjectId id) { using var tr = db.TransactionManager.StartOpenCloseTransaction(); return ((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).IsOff; }
            EpaHide.Hide(db);
            bool h1 = Off(a) && Off(b) && !Off(c);
            EpaHide.Show(db, forget: false);
            bool s1 = !Off(a) && Off(b);
            EpaHide.Hide(db);
            EpaHide.Show(db, forget: true);
            bool s2 = !Off(a) && Off(b) && !Off(c);
            Check("㉘ 가리면 원래 레이어만 꺼짐 · 다시 보이면 우리가 끈 것만 켜짐(원래 꺼진 것은 그대로)", h1 && s1 && s2, $"가림 {h1} · 잠깐 보임 {s1} · 끝 {s2}");
        });

        // ★[JACK 1204 «골격화는 캐드 · 해석은 도킹 EPANET · 화면 둘로 나눠 연동 · 3단계까지»] 보내기(INP · 짝 표) → EPANET 이 해석 때 쓰는 INP · 결과 파일 받기
        //   (화면 없는 Civil 에는 EPANET 화면이 없다 — EPANET 의 해석은 같은 엔진(도우미)으로 대신 돌려 그 결과 파일을 쓴다)
        Step("㉙ EPANET 도킹 연동(보내기 · 결과 받기)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string handle;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                pl.AddVertexAt(0, new Point2d(5000, 5000), 0, 0, 0); pl.AddVertexAt(1, new Point2d(5050, 5030), 0, 0, 0); pl.AddVertexAt(2, new Point2d(5100, 5000), 0, 0, 0);
                ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                handle = pl.Handle.ToString();
                tr.Commit();
            }
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(5000, 5000), Q(5050, 5030), Q(5100, 5000) }, DiaMm = 200, Rough = 130, Source = "DWG:" + handle });
            p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(5100, 5000), Q(5200, 5000) }, DiaMm = 150, Rough = 130 });
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(5000, 5000), Head = 60, Label = "Reservoir1" });
            HydroOps.Save(db, p);
            // ① 보내기
            string path = EpaDockLink.Prepare(doc, out string sum);
            var map = EpaDockLink.Cur!;
            string sent = File.ReadAllText(path, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            bool sendOk = File.Exists(path) && File.Exists(Path.ChangeExtension(path, ".map.json")) && map.Links.Count == 2 && map.Links.Count(l => l.Handle == handle) == 1
                && sent.Contains("[VERTICES]") && sent.Contains("\t5050\t5030") && map.Nodes.Count == 3;
            Check("㉙ 보내기 — INP · 짝 표 · 관의 꺾인 점 · 설계 평면선 손잡이", sendOk,
                $"{sum} · 짝 표 관 {map.Links.Count} · 절점 {map.Nodes.Count} · 손잡이 {map.Links.Count(l => l.Handle == handle)} · 꺾인 점 {sent.Contains("[VERTICES]")}");
            // ③ EPANET 에서 관경을 바꾸고 해석한 셈 — 같은 엔진으로 돌려 결과 파일(이진)을 얻는다
            var st = new EpaMode.State { P = HydroOps.Load(db) };
            EpaMode.Rebuild(doc, st);
            var net = st.Built!.Net;
            var target = net.Pipes.First(q => q.Kind.Length == 0 && Math.Abs(q.DiaMm - 150) < 1e-6);
            target.DiaMm = 250;
            string runDir = Path.Combine(Path.GetTempPath(), "dhpipe-epadock-test", "run");
            var res0 = DH.Pipe.Core.Hydro.HydroRunner.Run(net, HydroOps.RunnerPath(), runDir);
            // 보낸 관망이 아닌 해석(표식 없음 — 사용자가 따로 연 관망 등)은 안 받는다
            bool refused = false;
            try { EpaDockLink.Apply(doc, net.ToInp(), DH.Pipe.Core.Hydro.HydroRunner.BinPath(runDir)); } catch (InvalidOperationException) { refused = true; }
            Check("㉙ 표식 없는(보낸 관망이 아닌) 해석은 안 받음 · 자료 그대로", refused && HydroOps.Load(db).Edits.Pipes.Count == 0 && CivilUtil.GroupCount(db, EpaDockLink.Group) == 0, $"거절 {refused} · 넣은 값 {HydroOps.Load(db).Edits.Pipes.Count}");
            // EPANET 이 해석 때 쓰는 INP: 꺾인 점이 없고(ExportDataBase(…, False)) [TITLE] 의 메모 줄(표식)은 그대로 다시 쓴다
            string back = DH.Pipe.Core.Hydro.EpaDockInp.WithToken(net.ToInp(), map.Token);
            var r = EpaDockLink.Apply(doc, back, DH.Pipe.Core.Hydro.HydroRunner.BinPath(runDir));
            var p2 = HydroOps.Load(db);
            bool edited = p2.Edits.Pipes.TryGetValue(target.Id, out var pe) && pe.DiaMm == 250 && pe.At.Length > 0;
            int drawn = CivilUtil.GroupCount(db, EpaDockLink.Group);
            Check("㉙ 결과 받기 — EPANET 에서 바꾼 관경은 자료로 · 수압 · 유속 · 판정은 도면에", res0.Ok && r.Changed == 1 && edited && drawn >= 4 && r.Added == 0 && r.Removed == 0,
                $"해석 {res0.Ok} {res0.Error} · 받은 값 {r.Changed} · 관경 {(pe?.DiaMm?.ToString() ?? "없음")} · 그린 객체 {drawn} · {r.Note}");
            var r2 = EpaDockLink.Apply(doc, back, DH.Pipe.Core.Hydro.HydroRunner.BinPath(runDir));
            Check("㉙ 같은 해석을 다시 받으면 고친 값 0 · 그림은 지우고 다시(개수 같음)", r2.Changed == 0 && CivilUtil.GroupCount(db, EpaDockLink.Group) == drawn, $"받은 값 {r2.Changed} · 그린 객체 {CivilUtil.GroupCount(db, EpaDockLink.Group)}");
            int cleared = EpaDockLink.ClearResults(db);
            Check("㉙ 결과 지우기 = 0개", cleared == drawn && CivilUtil.GroupCount(db, EpaDockLink.Group) == 0, $"지운 객체 {cleared}");
            EpaDockLink.Forget();
        });

        // ★[JACK 1204 «연동하기 상태 시 모형탭에서 만든 관로를 실시간으로 EPANET 에»] 연동 중 관망 레이어에 새 선 → 관으로 받아 다시 보냄(EPANET 다시 열기는 화면에서만)
        Step("㉛ EPANET 실시간 연동(새 선 → 관)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_평면선";
            string handle;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 2);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                pl.AddVertexAt(0, new Point2d(7000, 7000), 0, 0, 0); pl.AddVertexAt(1, new Point2d(7100, 7000), 0, 0, 0);
                ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                handle = pl.Handle.ToString();
                tr.Commit();
            }
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(7000, 7000), Q(7100, 7000) }, DiaMm = 200, Rough = 130, Source = "DWG:" + handle, Label = lay });
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(7000, 7000), Head = 50 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _);
            int links0 = EpaDockLink.Cur!.Links.Count;
            EpaDockLink.SetLinked(true);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var a = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };        // 관망 레이어 = 관으로
                a.AddVertexAt(0, new Point2d(7100, 7000), 0, 0, 0); a.AddVertexAt(1, new Point2d(7100, 7080), 0, 0, 0);
                var b = new Line(new Point3d(7000, 7200, 0), new Point3d(7100, 7200, 0)) { Layer = "0" };       // 다른 레이어 = 안 받음
                ms.AppendEntity(a); tr.AddNewlyCreatedDBObject(a, true);
                ms.AppendEntity(b); tr.AddNewlyCreatedDBObject(b, true);
                tr.Commit();
            }
            int pending = EpaDockLink.PendingNew;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            int links1 = EpaDockLink.Cur!.Links.Count, pipes = HydroOps.Load(db).Pipes.Count;
            Check("㉛ 연동 중 관망 레이어에 그린 선만 관으로 받아 다시 보냄", pending == 1 && pipes == 2 && links0 == 1 && links1 == 2 && !EpaDockLink.Dirty,
                $"모은 새 선 {pending}(관망 레이어 것만) · 저장된 관 {pipes} · 보낸 관 {links0} → {links1}");
            // ★[1204] 연동이 저절로 보내는 INP 는 한 이름으로 갈아 씀(고칠 때마다 폴더에 쌓이지 않게) · 짝 표도 새 관망으로
            string live1 = EpaDockLink.Cur!.Inp, dirL = Path.GetDirectoryName(live1)!;
            int files1 = Directory.GetFiles(dirL, "*.inp").Length;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var c = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                c.AddVertexAt(0, new Point2d(7100, 7080), 0, 0, 0); c.AddVertexAt(1, new Point2d(7180, 7080), 0, 0, 0);
                ms.AppendEntity(c); tr.AddNewlyCreatedDBObject(c, true);
                tr.Commit();
            }
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            string live2 = EpaDockLink.Cur!.Inp;
            string mapText = File.ReadAllText(Path.ChangeExtension(live2, ".map.json"));
            Check("㉛ 연동 INP = 한 이름으로 갈아 씀(파일이 안 늘어남) · 짝 표도 새 관망", Path.GetFileNameWithoutExtension(live1) == EpaDockLink.LiveName && live2 == live1
                && Directory.GetFiles(dirL, "*.inp").Length == files1 && EpaDockLink.Cur!.Links.Count == 3 && mapText.Contains(EpaDockLink.Cur!.Token) && !File.Exists(live2 + ".tmp"),
                $"{Path.GetFileName(live1)} → {Path.GetFileName(live2)} · INP 파일 {files1} → {Directory.GetFiles(dirL, "*.inp").Length} · 보낸 관 {EpaDockLink.Cur!.Links.Count}");
            // ★[JACK 1205 «연동모드일때 단순히 pl로 그리면 분할이 되어야해»] 기존 관의 가운데(7050, 7000)에서 PL → 그 관이 둘로 나뉘고 새 선이 이어짐(관 3 → 5)
            int links3 = EpaDockLink.Cur!.Links.Count;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var d = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                d.AddVertexAt(0, new Point2d(7050, 7000), 0, 0, 0); d.AddVertexAt(1, new Point2d(7050, 6950), 0, 0, 0);
                ms.AppendEntity(d); tr.AddNewlyCreatedDBObject(d, true);
                tr.Commit();
            }
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            var lk = EpaDockLink.Cur!.Links;
            // ★[JACK 1205 «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할»] 도면 선도 그 자리에서 둘로 — 원래 선 = 앞(7000 ~ 7050 · 핸들 그대로) · 새 선 = 뒤(7050 ~ 7100)
            string cutNote = EpaDockLink.LastCutNote;
            var cs = LayerCurves(db, lay);
            var c0 = cs.FirstOrDefault(c => c.H == handle);
            var c1 = cs.FirstOrDefault(c => c.H != handle && Near2(c.A, 7050, 7000) && Near2(c.B, 7100, 7000));
            bool splitOk = lk.Count == links3 + 2 && lk.Count(l => l.Handle == handle) == 1 && c0.H != null && c1.H != null && lk.Count(l => l.Handle == c1.H) == 1
                && Near2(c0.A, 7000, 7000) && Near2(c0.B, 7050, 7000) && Math.Abs(c0.Len + c1.Len - 100) < 1e-6 && cutNote.Contains("캐드 선 1개");
            EpaDockLink.Prepare(doc, out _, live: true);
            bool cutOnce = EpaDockLink.LastCutNote.Length == 0 && LayerCurves(db, lay).Count == cs.Count && EpaDockLink.Cur!.Links.Count == lk.Count;
            Check("㉛ 연동 중 기존 관 가운데에서 PL → 그 관이 그 자리에서 나뉘어 분기 · 도면 선도 둘로(원래 선 = 앞 · 핸들 그대로) · 길이 합 그대로 · 다시 보내도 안 자름", splitOk && cutOnce,
                $"보낸 관 {links3} → {lk.Count} · 처음 선에서 나온 관 {lk.Count(l => l.Handle == handle)} · 처음 선 {(c0.H == null ? "없음" : $"{c0.A.X:0.###} ~ {c0.B.X:0.###}")} · 새 선 {(c1.H == null ? "없음" : c1.H)} · «{cutNote}» · 다시 보내기 {cutOnce}");
            // ★[JACK 1205 «모형에서 전체를 지워도 INP 에서 지워지지 않아»] 관 선을 모두 지우면 빈 관망을 보냄(전: «관 없음»으로 멈춤)
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId oid in ms) if (tr.GetObject(oid, OpenMode.ForRead) is Entity en && en.Layer == lay) { en.UpgradeOpen(); en.Erase(); }
                tr.Commit();
            }
            string emptyErr = "";
            try { new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync(); } catch (System.Exception ex) { emptyErr = ex.Message; }
            string emptyInp = File.ReadAllText(EpaDockLink.Cur!.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            Check("㉛ 연동 중 관을 모두 지우면 빈 관망을 보냄", emptyErr.Length == 0 && EpaDockLink.Cur!.Links.Count == 0 && !DH.Pipe.Core.Hydro.EpaDockInp.Read(emptyInp).Pipes.Any(),
                $"보낸 관 {EpaDockLink.Cur!.Links.Count}{(emptyErr.Length > 0 ? " · " + emptyErr : "")}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205 «반대로 INP 를 수정했을 때 캐드에 반영이 안 돼»] EPANET 이 지금 관망을 쓴 INP(EXPORTED)를 받는 일 —
        //   화면 없는 Civil 에는 EPANET 이 없으니 보낸 INP 를 EPANET 에서 고친 것처럼 고쳐 넣는다
        // ★[JACK 1206 «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정»] 값(관경)도 모양(지운 토막 · 옮긴 절점 · 더한 관)도 캐드에 —
        //   다시 보내도 EPANET 의 이름 그대로(1205 의 «모양은 되돌림»은 걷음)
        Step("㉜ EPANET 에서 고친 것 받기(값 + 모양 · 양방향)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_받기";
            string hA, hC;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 4);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var a = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                a.AddVertexAt(0, new Point2d(8000, 8000), 0, 0, 0); a.AddVertexAt(1, new Point2d(8200, 8000), 0, 0, 0);
                var c = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                c.AddVertexAt(0, new Point2d(8100, 8000), 0, 0, 0); c.AddVertexAt(1, new Point2d(8100, 8100), 0, 0, 0);
                ms.AppendEntity(a); tr.AddNewlyCreatedDBObject(a, true);
                ms.AppendEntity(c); tr.AddNewlyCreatedDBObject(c, true);
                hA = a.Handle.ToString(); hC = c.Handle.ToString();
                tr.Commit();
            }
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(8000, 8000), Q(8200, 8000) }, DiaMm = 200, Rough = 110, Source = "DWG:" + hA, Label = lay });
            p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(8100, 8000), Q(8100, 8100) }, DiaMm = 150, Rough = 110, Source = "DWG:" + hC, Label = lay });
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(8000, 8000), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            var map = EpaDockLink.Cur!;
            var a2 = map.Links.First(l => l.Handle == hA && (Math.Abs(l.Pts[0][0] - 8200) < 1e-6 || Math.Abs(l.Pts[^1][0] - 8200) < 1e-6));
            var a1 = map.Links.First(l => l.Handle == hA && l.Id != a2.Id);
            var cEnd = map.Nodes.First(nd => Math.Abs(nd.X - 8100) < 1e-6 && Math.Abs(nd.Y - 8100) < 1e-6);
            string sent = File.ReadAllText(map.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            // EPANET 에서 고친 셈: A 뒤 토막 지움 · C 끝 절점 옮김(8150, 8120) · 새 관 NEW1(C 끝 → 새 절점 J99, 꺾인 점 하나, 관경 250) · A 앞 토막 관경 300
            var outL = new List<string>();
            string sec = "";
            var adds = new Dictionary<string, string[]>
            {
                ["[JUNCTIONS]"] = new[] { "J99\t0\t0" },
                ["[PIPES]"] = new[] { $"NEW1\t{cEnd.Id}\tJ99\t150\t250\t110\t0\tOpen" },
                ["[COORDINATES]"] = new[] { "J99\t8300\t8100" },
            };
            bool hadVerts = false;
            foreach (string raw in sent.Replace("\r", "").Split('\n'))
            {
                string line = raw;
                if (line.StartsWith('['))
                {
                    if (adds.TryGetValue(sec, out var ad)) outL.AddRange(ad);
                    if (sec == "[VERTICES]") outL.Add("NEW1\t8250\t8150");
                    sec = line.Trim().ToUpperInvariant();
                    if (sec == "[VERTICES]") hadVerts = true;
                    if (sec == "[END]" && !hadVerts) { outL.Add("[VERTICES]"); outL.Add("NEW1\t8250\t8150"); }
                    outL.Add(line);
                    continue;
                }
                var t = line.Split('\t');
                if (sec == "[PIPES]" && t[0] == a2.Id) continue;
                if (sec == "[PIPES]" && t[0] == a1.Id && t.Length > 4) { t[4] = "300"; line = string.Join("\t", t); }
                if (sec == "[COORDINATES]" && t[0] == cEnd.Id) line = $"{cEnd.Id}\t8150\t8120";
                outL.Add(line);
            }
            string back = string.Join("\r\n", outL);
            string ex = EpaDockLink.ExportPath()!;
            File.WriteAllText(ex, back, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            EpaDockLink.PutPull(ex);
            long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
            string note = "";      // 받기 알림(실사용 기록 — 곧이어 다시 보내기가 LastNote 를 비우므로)
            try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; note = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
            note = note.Split('\n').FirstOrDefault(l => l.Contains("EPANET 에서 고친 것 —")) ?? "";
            // 도면: A 는 뒤 토막만 잘라 냄(원래 선 = 앞 조각 8000~8100 · 손잡이 그대로) · C 의 끝이 옮긴 절점으로 · NEW1 = 관망의 관 레이어에 새 선(꺾인 점 포함)
            var lines = new List<(string H, List<(double X, double Y)> Pts)>();
            bool aAlive;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                aAlive = CivilUtil.FromHandle(db, hA) is var ia && !ia.IsNull && !ia.IsErased;
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId oid in ms)
                    if (tr.GetObject(oid, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline pl && pl.Layer == lay)
                    {
                        var pts = new List<(double, double)>();
                        for (int k = 0; k < pl.NumberOfVertices; k++) { var q = pl.GetPoint2dAt(k); pts.Add((q.X, q.Y)); }
                        lines.Add((pl.Handle.ToString(), pts));
                    }
                tr.Commit();
            }
            static bool Near((double X, double Y) a, double x, double y) => Math.Abs(a.X - x) < 0.02 && Math.Abs(a.Y - y) < 0.02;
            var al = lines.FirstOrDefault(l => l.H == hA).Pts;
            bool keptA = aAlive && al != null && al.Count == 2 && (Near(al[0], 8000, 8000) && Near(al[1], 8100, 8000) || Near(al[1], 8000, 8000) && Near(al[0], 8100, 8000));
            var cl = lines.FirstOrDefault(l => l.H == hC).Pts;
            bool cMoved = cl != null && cl.Count == 2 && cl.Any(q => Near(q, 8100, 8000)) && cl.Any(q => Near(q, 8150, 8120));
            bool newOk = lines.Any(l => l.Pts.Count == 3 && Near(l.Pts[0], 8150, 8120) && Near(l.Pts[1], 8250, 8150) && Near(l.Pts[2], 8300, 8100));
            // 다시 보낸 관망: 링크 3(A 앞 토막 + C + NEW1) · EPANET 의 이름 그대로(A 앞 토막 · C 끝 절점 · NEW1 · J99) · A 앞 토막 관경 300 · NEW1 관경 250
            var cur = EpaDockLink.Cur!;
            var resent = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(cur.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding()));
            int linksAfter = cur.Links.Count;
            bool names = resent.Pipes.ContainsKey(a1.Id) && resent.Pipes.ContainsKey("NEW1") && resent.Junctions.ContainsKey("J99") && !resent.Pipes.ContainsKey(a2.Id)
                && resent.Coords.TryGetValue(cEnd.Id, out var ce2) && Math.Abs(ce2.X - 8150) < 0.02 && Math.Abs(ce2.Y - 8120) < 0.02;
            bool dia300 = resent.Pipes.TryGetValue(a1.Id, out var fp) && Math.Abs(fp.Dia - 300) < 1e-6;
            bool dia250 = resent.Pipes.TryGetValue("NEW1", out var np1) && Math.Abs(np1.Dia - 250) < 1e-6;
            bool said = note.Contains("값 1개 받음") && note.Contains("모양 —") && note.Contains("더한 관 1");
            Check("㉜ EPANET 에서 고친 것 받기 — 지운 토막 = 그 부분만 · 옮긴 절점 = 선이 따라감 · 더한 관 = 새 선 · 고친 관경 = 남은 선에 · 다시 보내도 EPANET 의 이름 그대로",
                keptA && cMoved && newOk && names && dia300 && dia250 && linksAfter == 3 && said,
                $"A 앞 조각(손잡이 그대로) {keptA} · C 끝 옮김 {cMoved} · 새 관 선 {newOk} · 이름 그대로 {names} · 관경 300 {dia300} · 새 관 250 {dia250} · 다시 보낸 관 {linksAfter} · 알림 {said} · {note}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205 «참고자료 교차처리 설계기준 — 표시·경고만» · «OSNAP 쪽도 확인»]
        //   ① 호(곡선) 관 위에 근처점 스냅으로 놓은 끝 = 분기(전: 호를 현으로 읽어 20 m 벌어져 안 이어짐) · 관 길이 = 호 길이
        //   ② 가운데끼리 엇갈림 · 관에서 0.3 m 떨어진 끝(스냅 안 걸림)은 안 잇고 알리기만 · 공급 점과 안 이어져 빠진 관도 셈
        Step("㉝ 연동 — 호 관에 스냅한 분기 · 엇갈림 · 안 닿은 끝 알림", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_평면선_호";
            string arcHandle; double arcLen; Point3d onArc, nearArc, outDir;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 3);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                // (9000,9000) → (9200,9000) 호 하나(bulge 0.2 = 가운데가 아래로 20 m · 반지름 약 260 m)
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                pl.AddVertexAt(0, new Point2d(9000, 9000), 0.2, 0, 0); pl.AddVertexAt(1, new Point2d(9200, 9000), 0, 0, 0);
                ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                arcHandle = pl.Handle.ToString();
                arcLen = pl.GetDistanceAtParameter(pl.EndParam);
                onArc = pl.GetPointAtParameter(0.37);                          // 근처점 스냅이 놓는 자리 = 참 호 위
                var c = pl.GetArcSegment2dAt(0).Center;
                var q8 = pl.GetPointAtParameter(0.8);
                outDir = new Point3d(q8.X - c.X, q8.Y - c.Y, 0);
                double ol = Math.Sqrt(outDir.X * outDir.X + outDir.Y * outDir.Y);
                outDir = new Point3d(outDir.X / ol, outDir.Y / ol, 0);
                nearArc = new Point3d(q8.X + outDir.X * 0.3, q8.Y + outDir.Y * 0.3, 0);      // 스냅 없이 놓아 호에서 0.3 m
                tr.Commit();
            }
            var p = new HydroProject { IncludeRoutes = false };
            ObjectId arcId = CivilUtil.FromHandle(db, arcHandle);
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { arcId }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(9000, 9000), Head = 50 });
            HydroOps.Save(db, p);
            double readLen = p.Pipes[0].Length;
            EpaDockLink.Prepare(doc, out _);
            EpaDockLink.SetLinked(true);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                void Pl(params Point2d[] v)
                {
                    var e = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                    for (int k = 0; k < v.Length; k++) e.AddVertexAt(k, v[k], 0, 0, 0);
                    ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
                }
                Pl(new Point2d(onArc.X, onArc.Y), new Point2d(onArc.X, onArc.Y - 40));                                       // ① 호 위에 스냅한 가지
                Pl(new Point2d(9100, 8950), new Point2d(9100, 9010));                                                         // ② 호와 가운데끼리 엇갈림((9100, 8980))
                Pl(new Point2d(nearArc.X, nearArc.Y), new Point2d(nearArc.X + outDir.X * 40, nearArc.Y + outDir.Y * 40));     // ② 0.3 m 떨어진 끝
                tr.Commit();
            }
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            var lk = EpaDockLink.Cur!.Links;
            // ★[JACK 1205 «연동모드면 무조건 캐드도»] 호 선도 그 자리에서 둘로 잘림 — 원래 선(앞 호) + 새 선(뒤 호 · 볼록 그대로) · 두 호 길이 합 = 처음 호 길이
            var arcs = new List<(string H, double Len)>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId oid in ms)
                    if (tr.GetObject(oid, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline ap && ap.Layer == lay && Math.Abs(ap.GetBulgeAt(0)) > 1e-9)
                        arcs.Add((ap.Handle.ToString(), ap.GetDistanceAtParameter(ap.EndParam)));
                tr.Commit();
            }
            var arcHs = arcs.Select(a => a.H).ToHashSet();
            int arcPieces = lk.Count(l => arcHs.Contains(l.Handle));
            double sentArc = lk.Where(l => arcHs.Contains(l.Handle)).Sum(l => Enumerable.Range(0, l.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(l.Pts[k + 1][0] - l.Pts[k][0], 2) + Math.Pow(l.Pts[k + 1][1] - l.Pts[k][1], 2))));
            Check("㉝ 호 관 위에 근처점 스냅으로 놓은 끝 = 그 자리에서 분기 · 호 선도 둘로(원래 선 = 앞 호) · 관 길이 = 호 길이(현 아님)",
                arcPieces == 2 && arcs.Count == 2 && arcHs.Contains(arcHandle) && arcHs.All(h => lk.Count(l => l.Handle == h) == 1) && Math.Abs(arcs.Sum(a => a.Len) - arcLen) < 1e-6
                && Math.Abs(readLen - arcLen) < 0.01 && Math.Abs(sentArc - arcLen) < 0.01,
                $"호 관 토막 {arcPieces} · 호 선 {arcs.Count}(길이 합 {arcs.Sum(a => a.Len):0.000}) · 호 길이 {arcLen:0.000} · 읽은 길이 {readLen:0.000} · 보낸 길이 {sentArc:0.000}");
            string sum = "";
            EpaDockLink.Prepare(doc, out sum, live: true);
            // ★[JACK 1205 «먼저 상하월은 표시하지 마»] 엇갈림(②의 (9100, 8980))은 잇지도 알리지도 않는다 — 안 닿은 끝 · 빠진 관만
            // ★[JACK 1206 양방향 연동] 연동 중엔 공급 점과 안 이어진 관도 EPANET 에 감(EPANET 처럼 — 해석하면 오류) · 알림은 그대로
            bool cutSent = EpaDockLink.WarnCutSent && DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding())).Pipes.Count == EpaDockLink.Cur!.Links.Count(l => l.Kind == "Pipe")
                && EpaDockLink.Cur!.Links.Count >= 5;
            Check("㉝ 엇갈림은 안 잇고 안 알림 · 안 닿은 끝은 알리기만 · 공급 점과 안 이어진 관도 셈(연동 중엔 EPANET 에도 감)", !sum.Contains("엇갈림")
                && EpaDockLink.WarnLoose.Count == 1 && EpaDockLink.WarnCut.Count == 2 && sum.Contains("안 닿은 끝 1곳") && sum.Contains("공급 점과 안 이어진 관 2개(EPANET 에도 감") && cutSent,
                $"안 닿은 끝 {EpaDockLink.WarnLoose.Count} · 안 이어진 관 {EpaDockLink.WarnCut.Count} · 보냄 {cutSent}(선 {EpaDockLink.Cur!.Links.Count}) · {sum}");
            // ★[JACK 1205 «공급점과 안 이어진 관의 수는 어디서 보지?»] 공급 점이 없으면 «안 이어진 관»을 셀 수 없다 → «공급 점 없음»을 알림 · 다시 넣으면 사라짐
            var pNo = HydroOps.Load(db, saveSynced: false);
            var keepSrc = pNo.Sources.ToList();
            pNo.Sources.Clear(); HydroOps.Save(db, pNo);
            EpaDockLink.Prepare(doc, out string sumNo, live: true);
            bool noSrc = EpaDockLink.WarnNoSource && sumNo.Contains("공급 점 없음") && EpaDockLink.WarnCut.Count == 0;
            pNo = HydroOps.Load(db, saveSynced: false); pNo.Sources.AddRange(keepSrc); HydroOps.Save(db, pNo);
            EpaDockLink.Prepare(doc, out string sumYes, live: true);
            Check("㉝ 공급 점이 없으면 «공급 점 없음»을 알림(안 이어진 관은 못 셈) · 다시 넣으면 사라짐", noSrc && !EpaDockLink.WarnNoSource && !sumYes.Contains("공급 점 없음"),
                $"없을 때: {sumNo} / 넣은 뒤: {sumYes}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[검토 1205 높음 · JACK 1206] ① 거울 복사한 폴리선(법선 −Z) — EPANET 에서 옮긴 절점 · 넣은 꺾인 점을 제자리에 받음(전: 세계 좌표를 폴리선 좌표계로 써 선이 거울 자리로 튐)
        //   ② 0.66 에서 가져온 호 관(옛 지문 = 꼭짓점만 읽은 것) — 0.67 첫 읽기에서 «바뀜»이 아님: 보정 토막 · 넣은 값 그대로 · 한 관이면 참 호 모양으로
        Step("㉞ 거울 복사 선 · 옛 지문 이어받기(검토 1205)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_거울";
            string hM, hArc2, hArc1, hM2, hS, hM3;
            Point3d w0, w1;
            double arcLen;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 5);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var m = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                m.Normal = -Vector3d.ZAxis;      // 거울 복사본과 같음 — 폴리선 좌표 (x, y) = 세계 (−x, y)
                m.AddVertexAt(0, new Point2d(-8500, 8500), 0, 0, 0); m.AddVertexAt(1, new Point2d(-8700, 8500), 0, 0, 0);
                ms.AppendEntity(m); tr.AddNewlyCreatedDBObject(m, true);
                hM = m.Handle.ToString(); w0 = m.GetPoint3dAt(0); w1 = m.GetPoint3dAt(1);
                var m2 = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                m2.Normal = -Vector3d.ZAxis;
                m2.AddVertexAt(0, new Point2d(-8500, 8400), 0, 0, 0); m2.AddVertexAt(1, new Point2d(-8700, 8400), 0, 0, 0);
                ms.AppendEntity(m2); tr.AddNewlyCreatedDBObject(m2, true);
                hM2 = m2.Handle.ToString();
                var m3 = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };      // m2 와 함께 거울 복사한 이웃 선 — 세계 (8700, 8400) 에서 m2 의 끝과 만남
                m3.Normal = -Vector3d.ZAxis;
                m3.AddVertexAt(0, new Point2d(-8700, 8400), 0, 0, 0); m3.AddVertexAt(1, new Point2d(-8800, 8500), 0, 0, 0);
                ms.AppendEntity(m3); tr.AddNewlyCreatedDBObject(m3, true);
                hM3 = m3.Handle.ToString();
                var sl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                sl.AddVertexAt(0, new Point2d(8800, 8600), 0, 0, 0); sl.AddVertexAt(1, new Point2d(9000, 8600), 0, 0, 0);
                ms.AppendEntity(sl); tr.AddNewlyCreatedDBObject(sl, true);
                hS = sl.Handle.ToString();
                Autodesk.AutoCAD.DatabaseServices.Polyline Arc(double y)
                {
                    var a = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                    a.AddVertexAt(0, new Point2d(8800, y), 0.2, 0, 0); a.AddVertexAt(1, new Point2d(9000, y), 0, 0, 0);
                    ms.AppendEntity(a); tr.AddNewlyCreatedDBObject(a, true);
                    return a;
                }
                var a2 = Arc(8800); var a1 = Arc(8700);
                hArc2 = a2.Handle.ToString(); hArc1 = a1.Handle.ToString();
                arcLen = a1.GetDistanceAtParameter(a1.EndParam);
                tr.Commit();
            }
            // ② 옛 지문: 0.66 은 호를 꼭짓점 둘(현)로 읽었다
            string legacy2 = HydroOps.SigOf(new List<DH.Pipe.Core.Geom.P2> { Q(8800, 8800), Q(9000, 8800) });
            string legacy1 = HydroOps.SigOf(new List<DH.Pipe.Core.Geom.P2> { Q(8800, 8700), Q(9000, 8700) });
            var pm = new HydroProject { IncludeRoutes = false };
            DH.Pipe.Core.Hydro.RawPipe Old(string h, string sig, double dia, params DH.Pipe.Core.Geom.P2[] v)
            {
                var r = new DH.Pipe.Core.Hydro.RawPipe { Pts = v.ToList(), DiaMm = dia, Rough = 110, Source = "DWG:" + h, Label = lay };
                r.Props[HydroOps.SigKey] = sig;
                return r;
            }
            pm.Pipes.Add(Old(hArc2, legacy2, 250, Q(8800, 8800), Q(8900, 8800)));      // 보정으로 나뉜 두 토막 · 넣은 관경 250
            pm.Pipes.Add(Old(hArc2, legacy2, 250, Q(8900, 8800), Q(9000, 8800)));
            pm.Pipes.Add(Old(hArc1, legacy1, 300, Q(8800, 8700), Q(9000, 8700)));      // 한 관(옛 읽기 그대로)
            // 거울 복사 선의 두 토막(0.66 은 폴리선 좌표계 = 거울 자리 (−x, y)로 읽었다) · 넣은 관경 150
            string legacyM = HydroOps.SigOf(new List<DH.Pipe.Core.Geom.P2> { Q(-8500, 8400), Q(-8700, 8400) });
            pm.Pipes.Add(Old(hM2, legacyM, 150, Q(-8500, 8400), Q(-8600, 8400)));
            pm.Pipes.Add(Old(hM2, legacyM, 150, Q(-8600, 8400), Q(-8700, 8400)));
            var valve = Old(hM2, legacyM, 150, Q(-8600, 8400), Q(-8600.1, 8400)); valve.Kind = "Valve";      // 0.66 에서 그 선에 넣은 밸브
            pm.Pipes.Add(valve);
            var tie = new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(-8700, 8400), Q(-8700, 8300) }, DiaMm = 100, Rough = 110, Source = "EPA" };      // 그 자리에 붙인 관
            pm.Pipes.Add(tie);
            pm.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(-8500, 8400), Head = 40 });
            // 4차 검토 높음: 함께 거울 복사한 이웃 선(한 토막 · 옛 읽기 그대로) — 한 선의 옮김이 이웃 선의 끝까지 옮겨 두 번 변환되면 안 됨
            string legacyM3 = HydroOps.SigOf(new List<DH.Pipe.Core.Geom.P2> { Q(-8700, 8400), Q(-8800, 8500) });
            pm.Pipes.Add(Old(hM3, legacyM3, 100, Q(-8700, 8400), Q(-8800, 8500)));
            int bookN = pm.Book.At(Q(-8700, 8400), 0.01);      // 0.66 의 거울 자리 절점 이름표(넣은 수요 · 표고가 매인 이름)
            // 3차 검토 높음 1: 0.66 에서 [자동 보정]이 끝을 0.4 m 옮긴 한 토막(지문은 그대로) — 선이 안 바뀌었으니 보정한 모양을 지킨다
            string legacyS = HydroOps.SigOf(new List<DH.Pipe.Core.Geom.P2> { Q(8800, 8600), Q(9000, 8600) });
            pm.Pipes.Add(Old(hS, legacyS, 200, Q(8800, 8600), Q(9000.4, 8600)));
            int synced = HydroOps.SyncFromDrawing(db, pm);
            int again = HydroOps.SyncFromDrawing(db, pm);      // 한 번만 이어받음(같은 자료로 다시 = 0)
            var p2s = pm.Pipes.Where(r => r.Source == "DWG:" + hArc2).ToList();
            var p1s = pm.Pipes.Where(r => r.Source == "DWG:" + hArc1).ToList();
            var pms = pm.Pipes.Where(r => r.Source == "DWG:" + hM2 && r.Kind.Length == 0).ToList();
            var pss = pm.Pipes.Where(r => r.Source == "DWG:" + hS).ToList();
            bool attachedOk = Math.Abs(valve.Pts[0].X - 8600) < 1e-6 && Math.Abs(valve.Pts[^1].X - 8600.1) < 1e-6
                && Math.Abs(tie.Pts[0].X - 8700) < 1e-6 && Math.Abs(tie.Pts[^1].X + 8700) < 1e-6 && pm.Sources.Any(s => Math.Abs(s.At.X - 8500) < 1e-6 && Math.Abs(s.At.Y - 8400) < 1e-6);
            bool corrKept = pss.Count == 1 && Math.Abs(pss[0].Pts[^1].X - 9000.4) < 1e-6;
            var pm3 = pm.Pipes.Where(r => r.Source == "DWG:" + hM3).ToList();
            bool nbOk = pm3.Count == 1 && Math.Abs(pm3[0].Pts[0].X - 8700) < 1e-6 && Math.Abs(pm3[0].Pts[0].Y - 8400) < 1e-6 && Math.Abs(pm3[0].Pts[^1].X - 8800) < 1e-6
                && pms.Any(r => Math.Abs(r.Pts[^1].X - 8700) < 1e-6) && pm.Book.At(Q(8700, 8400), 0.01) == bookN;
            string sig2, sig1;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                sig2 = HydroOps.EntitySig(tr, (Entity)tr.GetObject(CivilUtil.FromHandle(db, hArc2), OpenMode.ForRead));
                sig1 = HydroOps.EntitySig(tr, (Entity)tr.GetObject(CivilUtil.FromHandle(db, hArc1), OpenMode.ForRead));
            }
            bool keptPieces = p2s.Count == 2 && p2s.All(r => Math.Abs(r.DiaMm - 250) < 1e-6 && r.Pts.Count == 2 && r.Props[HydroOps.SigKey] == sig2 && r.Props.ContainsKey(HydroOps.ChordKey));
            bool arcNow = p1s.Count == 1 && Math.Abs(p1s[0].DiaMm - 300) < 1e-6 && p1s[0].Pts.Count > 2 && Math.Abs(p1s[0].Length - arcLen) < 0.01 && p1s[0].Props[HydroOps.SigKey] == sig1;
            bool mirrorOk = pms.Count == 2 && pms.All(r => Math.Abs(r.DiaMm - 150) < 1e-6 && r.Pts.All(q => q.X > 0))
                && pms.Any(r => Math.Abs(r.Pts[0].X - 8500) < 1e-6 && Math.Abs(r.Pts[^1].X - 8600) < 1e-6) && pms.Any(r => Math.Abs(r.Pts[0].X - 8600) < 1e-6 && Math.Abs(r.Pts[^1].X - 8700) < 1e-6);
            Check("㉞ 0.66 지문 이어받기 — 호 토막 · 관경 그대로(현을 따름 표시) · 한 관은 참 호 · 거울 복사 토막(밸브 · 붙은 관 끝 · 공급 점 · 이름표 함께)은 제자리로 · 함께 거울 복사한 이웃 선도 제자리 · 자동 보정한 끝은 지킴 · 한 번만",
                keptPieces && arcNow && mirrorOk && attachedOk && corrKept && nbOk && synced == 5 && again == 0,
                $"호 토막 {p2s.Count}(관경 {string.Join("/", p2s.Select(r => r.DiaMm))} · 현 표시 {p2s.Count(r => r.Props.ContainsKey(HydroOps.ChordKey))}) · 한 관 점 {p1s.FirstOrDefault()?.Pts.Count} · 길이 {p1s.FirstOrDefault()?.Length:0.000} / 호 {arcLen:0.000} · 거울 토막 {string.Join(" ", pms.Select(r => $"({r.Pts[0].X:0},{r.Pts[^1].X:0})"))} · 밸브 · 붙은 끝 · 공급 점 {attachedOk} · 보정한 끝 {pss.FirstOrDefault()?.Pts[^1].X:0.0} · 이웃 거울 선 · 이름표 {nbOk}({string.Join(" ", pm3.Select(r => $"({r.Pts[0].X:0},{r.Pts[0].Y:0})-({r.Pts[^1].X:0},{r.Pts[^1].Y:0})"))}) · 센 것 {synced} · 다시 {again}");

            // ① 거울 복사 선을 EPANET 에서 고침: 끝 절점 옮김(+20, +10) · 꺾인 점 하나
            //   ★[JACK 1206 양방향 연동] 그 선 그대로(손잡이 · 법선 −Z 유지) 제자리에 받음 — 끝 꼭짓점이 옮긴 자리로 · 꺾인 점은 그 자리에 꼭짓점(폴리선 좌표계로 바꿔 넣음)
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { CivilUtil.FromHandle(db, hM) }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(w0.X, w0.Y), Head = 60 });
            HydroOps.Save(db, p);
            bool readOk = p.Pipes.Count == 1 && Math.Abs(p.Pipes[0].Pts[0].X - 8500) < 1e-6 && Math.Abs(p.Pipes[0].Pts[^1].X - 8700) < 1e-6;
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            var map = EpaDockLink.Cur!;
            var lm = map.Links.First(l => l.Handle == hM);
            var endN = map.Nodes.First(nd => Math.Abs(nd.X - w1.X) < 1e-6 && Math.Abs(nd.Y - w1.Y) < 1e-6);
            string sent = File.ReadAllText(map.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            string vtx = $"{lm.Id}\t8600\t8530";
            var outL = new List<string>();
            string sec = "";
            bool hadVerts = false;
            foreach (string raw in sent.Replace("\r", "").Split('\n'))
            {
                string line = raw;
                if (line.StartsWith('['))
                {
                    if (sec == "[VERTICES]") outL.Add(vtx);
                    sec = line.Trim().ToUpperInvariant();
                    if (sec == "[VERTICES]") hadVerts = true;
                    if (sec == "[END]" && !hadVerts) { outL.Add("[VERTICES]"); outL.Add(vtx); }
                    outL.Add(line);
                    continue;
                }
                var t = line.Split('\t');
                if (sec == "[COORDINATES]" && t[0] == endN.Id) line = $"{endN.Id}\t{w1.X + 20}\t{w1.Y + 10}";
                outL.Add(line);
            }
            string ex = EpaDockLink.ExportPath()!;
            File.WriteAllText(ex, string.Join("\r\n", outL), DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
            EpaDockLink.PutPull(ex);
            long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
            var after = new List<Point3d>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var oid = CivilUtil.FromHandle(db, hM);
                if (!oid.IsNull && !oid.IsErased && tr.GetObject(oid, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
                    for (int k = 0; k < pl.NumberOfVertices; k++) after.Add(pl.GetPoint3dAt(k));
                tr.Commit();
            }
            string note = "";      // 받기 알림(실사용 기록 — 곧이어 다시 보내기가 LastNote 를 비우므로)
            try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; note = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
            note = note.Split('\n').FirstOrDefault(l => l.Contains("EPANET 에서 고친 것 —")) ?? "";
            bool flipped = false;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                flipped = tr.GetObject(CivilUtil.FromHandle(db, hM), OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline fpl && fpl.Normal.Z < 0;
            static bool At(Point3d q, double x, double y) => Math.Abs(q.X - x) < 0.02 && Math.Abs(q.Y - y) < 0.02;
            bool took = after.Count == 3 && At(after[0], w0.X, w0.Y) && At(after[1], 8600, 8530) && At(after[2], w1.X + 20, w1.Y + 10);
            // 다시 보낸 관망: 끝 절점 = EPANET 에서 옮긴 자리 · 꺾인 점 하나 · 이름 그대로
            var cur = EpaDockLink.Cur!;
            var lm2 = cur.Links.FirstOrDefault(l => l.Handle == hM);
            bool resent = lm2 != null && lm2.Id == lm.Id && lm2.Pts.Count == 3 && cur.Nodes.Any(nd => nd.Id == endN.Id && Math.Abs(nd.X - (w1.X + 20)) < 0.02 && Math.Abs(nd.Y - (w1.Y + 10)) < 0.02);
            bool said = note.Contains("옮긴 절점 1") && note.Contains("꺾인 점 1");
            Check("㉞ 거울 복사 선(법선 −Z) = 제자리로 읽음 · EPANET 에서 고친 모양(꺾인 점 · 옮긴 절점)을 그 선 그대로(핸들 · 법선 유지) 제자리에 받음 · 다시 보내도 그대로", readOk && took && flipped && resent && said,
                $"읽기 {readOk} · 받음 {took}({string.Join(" ", after.Select(q => $"({q.X:0.##},{q.Y:0.##})"))}) · 법선 −Z 그대로 {flipped} · 다시 보냄 {resent} · 알림 {said} · {note}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[재검토 1205 신1 · 신4] 설계 연동(EPANET 모드 → 설계 평면선)
        //   ① 꺾인 점을 지운 관 = 평면선도 곧게(전: 한 방향 검사로 «같은 모양»으로 봐 놓침)
        //   ② 분기 자리에서 둘로 나뉜 호 관 = 평면선을 덮어쓰지 않음(호 그대로) · 다음 읽기 «안 바뀜»
        //   ③ 거울 복사 평면선(법선 −Z) = 갈음하지 않고 제자리에서(핸들 · 법선 유지 — 확장 자료 · OD 를 안 잃음)
        Step("㉟ 설계 연동 — 꺾인 점 지움 · 나뉜 호 · 거울 복사 평면선(재검토 1205)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_설계연동";
            ObjectId dId, eId, fId, rId, cId, gId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 6);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                ObjectId Pl(bool flip, params (double X, double Y, double B)[] v)
                {
                    var e = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                    if (flip) e.Normal = -Vector3d.ZAxis;
                    for (int k = 0; k < v.Length; k++) e.AddVertexAt(k, new Point2d(v[k].X, v[k].Y), v[k].B, 0, 0);
                    ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
                    return e.ObjectId;
                }
                dId = Pl(false, (7000, 7000, 0), (7050, 7050, 0), (7100, 7000, 0));
                eId = Pl(false, (7200, 7000, 0.2), (7400, 7000, 0));
                fId = Pl(true, (-7500, 7000, 0), (-7600, 7000, 0));      // 세계 (7500, 7000) → (7600, 7000)
                rId = Pl(false, (7000, 7200, 0), (7100, 7200, 0), (7100, 7300, 0), (7000, 7300, 0));
                ((Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(rId, OpenMode.ForWrite)).Closed = true;      // ④ 환상관(닫힌 평면선)
                cId = Pl(false, (7000, 7400, 0.2), (7100, 7400, 0), (7100, 7410, 0), (7000, 7410, 0));
                ((Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(cId, OpenMode.ForWrite)).Closed = true;      // ⑤ 첫 토막이 호인 0.66 환상관 · 마지막 토막 10 m
                gId = Pl(false, (7200, 7600, 0.2), (7400, 7600, 0));                                                    // ⑥ 0.66 호 관(현으로 읽힘)
                tr.Commit();
            }
            bool home = HydroOps.IsHome(db);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false;
            st.P.Pipes.AddRange(HydroOps.FromEntities(db, new[] { dId, eId, fId }, 200));
            string Src(ObjectId id) => "DWG:" + id.Handle.ToString();
            var pd = st.P.Pipes.First(q => q.Source == Src(dId));
            var pe = st.P.Pipes.First(q => q.Source == Src(eId));
            var pf = st.P.Pipes.First(q => q.Source == Src(fId));
            pd.Pts = new() { pd.Pts[0], pd.Pts[^1] };                                  // ① 꺾인 점 지움
            int mid = pe.Pts.Count / 2;                                                  // ② 호 관을 가운데 점에서 둘로(모양 그대로)
            var tail = new DH.Pipe.Core.Hydro.RawPipe { Pts = pe.Pts.Skip(mid).ToList(), DiaMm = pe.DiaMm, Rough = pe.Rough, Source = pe.Source, Label = pe.Label };
            foreach (var kv in pe.Props) tail.Props[kv.Key] = kv.Value;
            pe.Pts = pe.Pts.Take(mid + 1).ToList();
            st.P.Pipes.Add(tail);
            pf.Pts = new() { pf.Pts[0], Q(7620, 7010) };                                // ③ 거울 복사 선의 끝을 옮김
            // ④ 환상관에 가지 둘을 붙여 세 토막 — 토막 차례가 바뀌어 이은 줄이 시점(7000, 7200)이 아닌 (7050, 7300)에서 시작(3차 검토 보통 4)
            DH.Pipe.Core.Hydro.RawPipe Piece(params DH.Pipe.Core.Geom.P2[] v) => new() { Pts = v.ToList(), DiaMm = 200, Rough = 110, Source = Src(rId), Label = lay };
            st.P.Pipes.Add(Piece(Q(7000, 7200), Q(7100, 7200), Q(7100, 7250)));
            st.P.Pipes.Add(Piece(Q(7050, 7300), Q(7000, 7300), Q(7000, 7200)));
            st.P.Pipes.Add(Piece(Q(7100, 7250), Q(7100, 7300), Q(7050, 7300)));
            // ⑤ 0.66 에서 이어받은 현을 따르는 세 토막(시계 방향) — 방향을 두 번째 점 거리로 고르면 거꾸로 골라 호를 펴고 닫힘을 풀었다(4차 검토 보통)
            DH.Pipe.Core.Hydro.RawPipe Chord(ObjectId id, params DH.Pipe.Core.Geom.P2[] v) { var r = new DH.Pipe.Core.Hydro.RawPipe { Pts = v.ToList(), DiaMm = 200, Rough = 110, Source = Src(id), Label = lay }; r.Props[HydroOps.ChordKey] = "1"; return r; }
            st.P.Pipes.Add(Chord(cId, Q(7000, 7405), Q(7000, 7410), Q(7100, 7410), Q(7100, 7405)));
            st.P.Pipes.Add(Chord(cId, Q(7100, 7405), Q(7100, 7400), Q(7000, 7400)));
            st.P.Pipes.Add(Chord(cId, Q(7000, 7400), Q(7000, 7405)));
            // ⑥ 0.66 [자동 보정]이 끝을 0.4 m 옮긴 호 관(현을 따름) — 꼭짓점만 옮기고 호는 그대로(4차 검토 낮음)
            st.P.Pipes.Add(Chord(gId, Q(7200, 7600), Q(7400.4, 7600)));
            int pushed = DesignLink.Push(doc, st);
            int resync = HydroOps.SyncFromDrawing(db, st.P);
            var dv = new List<Point3d>(); var fv = new List<Point3d>();
            int eVerts = 0, rVerts = 0, cVerts = 0, gVerts = 0; double eBulge = 0, cBulge = 0, gBulge = 0, gX = 0; bool fAlive = false, fFlip = false, rClosed = false, cClosed = false;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                if (!dId.IsErased && tr.GetObject(dId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline d)
                    for (int k = 0; k < d.NumberOfVertices; k++) dv.Add(d.GetPoint3dAt(k));
                if (!eId.IsErased && tr.GetObject(eId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline e) { eVerts = e.NumberOfVertices; eBulge = e.GetBulgeAt(0); }
                if (!rId.IsErased && tr.GetObject(rId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline rp) { rVerts = rp.NumberOfVertices; rClosed = rp.Closed; }
                if (!cId.IsErased && tr.GetObject(cId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline cp) { cVerts = cp.NumberOfVertices; cClosed = cp.Closed; cBulge = cp.GetBulgeAt(0); }
                if (!gId.IsErased && tr.GetObject(gId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline gp) { gVerts = gp.NumberOfVertices; gBulge = gp.GetBulgeAt(0); gX = gp.GetPoint3dAt(gp.NumberOfVertices - 1).X; }
                if (!fId.IsErased && tr.GetObject(fId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline f)
                {
                    fAlive = true; fFlip = f.Normal.Z < 0;
                    for (int k = 0; k < f.NumberOfVertices; k++) fv.Add(f.GetPoint3dAt(k));
                }
            }
            static bool At(Point3d q, double x, double y) => Math.Abs(q.X - x) < 1e-6 && Math.Abs(q.Y - y) < 1e-6;
            bool dOk = dv.Count == 2 && At(dv[0], 7000, 7000) && At(dv[1], 7100, 7000);
            bool eOk = eVerts == 2 && Math.Abs(eBulge - 0.2) < 1e-9;
            bool fOk = fAlive && fFlip && fv.Count == 2 && At(fv[0], 7500, 7000) && At(fv[1], 7620, 7010);
            bool rOk = rClosed && rVerts == 4;
            bool cOk = cClosed && cVerts == 4 && Math.Abs(cBulge - 0.2) < 1e-9;
            bool gOk = gVerts == 2 && Math.Abs(gBulge - 0.2) < 1e-9 && Math.Abs(gX - 7400.4) < 1e-6;
            Check("㉟ 설계 연동 — 꺾인 점 지운 관 = 평면선도 곧게 · 나뉜 호 = 평면선 그대로 · 거울 복사 평면선 = 제자리에서 고침 · 세 토막 환상관 · 현을 따르는 0.66 호 환상관 = 그대로(닫힘 유지) · 끝만 보정한 0.66 호 관 = 꼭짓점만 · 다음 읽기 «안 바뀜»",
                !home && dOk && eOk && fOk && rOk && cOk && gOk && pushed == 3 && resync == 0,
                $"홈 도면 {home} · 꺾인 점 지움 {dOk}({string.Join(" ", dv.Select(q => $"({q.X:0.##},{q.Y:0.##})"))}) · 호 그대로 {eOk}(꼭짓점 {eVerts} · 볼록 {eBulge:0.###}) · " +
                $"거울 {fOk}(살아 있음 {fAlive} · −Z {fFlip} · {string.Join(" ", fv.Select(q => $"({q.X:0.##},{q.Y:0.##})"))}) · 환상관 그대로 {rOk}(닫힘 {rClosed} · 꼭짓점 {rVerts}) · 0.66 호 환상관 그대로 {cOk}(닫힘 {cClosed} · 꼭짓점 {cVerts} · 볼록 {cBulge:0.###}) · 0.66 호 관 끝만 {gOk}(볼록 {gBulge:0.###} · 끝 {gX:0.0}) · 바꾼 선 {pushed} · 다시 읽음 {resync}");
            st.P.Pipes.Clear(); st.P.Sources.Clear(); st.P.Edits = new();
            EpaMode.Off(doc);
        });

        // ★[재검토 1205 신8 · 3차 Q1] 연동 중 닫힌 고리 관(닫힌 폴리선) = 가장 먼 꼭짓점에서 둘로 나눠 EPANET 에(전: 양 끝이 한 절점이라 말없이 빠짐) ·
        //   ★[JACK 1206 양방향 연동] EPANET 에서 반쪽을 지우면 도면 선도 그 반쪽만 잘라 냄(남은 반쪽 = 원래 선 · 손잡이 그대로)
        Step("㊱ 연동 — 닫힌 고리 관 둘로 · EPANET 에서 반쪽 지우기(재검토 1205 · JACK 1206)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_고리";
            string hR, hMain;
            ObjectId rId, mId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 2);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var main = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                main.AddVertexAt(0, new Point2d(6400, 6500), 0, 0, 0); main.AddVertexAt(1, new Point2d(6500, 6500), 0, 0, 0);
                var ring = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                ring.AddVertexAt(0, new Point2d(6500, 6500), 0, 0, 0); ring.AddVertexAt(1, new Point2d(6600, 6500), 0, 0, 0);
                ring.AddVertexAt(2, new Point2d(6600, 6600), 0, 0, 0); ring.AddVertexAt(3, new Point2d(6500, 6600), 0, 0, 0);
                ring.Closed = true;
                ms.AppendEntity(main); tr.AddNewlyCreatedDBObject(main, true);
                ms.AppendEntity(ring); tr.AddNewlyCreatedDBObject(ring, true);
                hR = ring.Handle.ToString(); hMain = main.Handle.ToString(); rId = ring.ObjectId; mId = main.ObjectId;
                tr.Commit();
            }
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { mId, rId }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(6400, 6500), Head = 50 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            var map = EpaDockLink.Cur!;
            var ringLinks = map.Links.Where(l => l.Handle == hR).ToList();
            double ringLen = ringLinks.Sum(l => Enumerable.Range(0, l.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(l.Pts[k + 1][0] - l.Pts[k][0], 2) + Math.Pow(l.Pts[k + 1][1] - l.Pts[k][1], 2))));
            bool two = ringLinks.Count == 2 && Math.Abs(ringLen - 400) < 1e-6;
            // EPANET 에서 (6500, 6600)을 지나는 반쪽을 지움
            var gone = ringLinks.FirstOrDefault(l => l.Pts.Any(q => Math.Abs(q[0] - 6500) < 1e-6 && Math.Abs(q[1] - 6600) < 1e-6));
            bool ringAlive = false, kept = false, one = false, said = false;
            string note = "";
            if (two && gone != null)
            {
                string sent = File.ReadAllText(map.Inp, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
                var outL = new List<string>();
                string sec = "";
                foreach (string raw in sent.Replace("\r", "").Split('\n'))
                {
                    if (raw.StartsWith('[')) { sec = raw.Trim().ToUpperInvariant(); outL.Add(raw); continue; }
                    var tk = raw.Split('\t');
                    if ((sec == "[PIPES]" || sec == "[VERTICES]") && tk[0] == gone.Id) continue;
                    outL.Add(raw);
                }
                string ex = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex, string.Join("\r\n", outL), DH.Pipe.Core.Hydro.HydroRunner.InpEncoding());
                EpaDockLink.PutPull(ex);
                long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; note = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
                note = note.Split('\n').FirstOrDefault(l => l.Contains("EPANET 에서 고친 것 —")) ?? "";
                said = note.Contains("지운 관 · 펌프 · 밸브 1");
                // 다시 보낸 관망: 고리 선의 관 하나(남은 반쪽 · 길이 200)
                var back2 = EpaDockLink.Cur!.Links.Where(l => l.Handle == hR).ToList();
                double len2 = back2.Sum(l => Enumerable.Range(0, l.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(l.Pts[k + 1][0] - l.Pts[k][0], 2) + Math.Pow(l.Pts[k + 1][1] - l.Pts[k][1], 2))));
                one = back2.Count == 1 && Math.Abs(len2 - 200) < 1e-6;
                using var tr = db.TransactionManager.StartOpenCloseTransaction();
                ringAlive = !rId.IsErased;
                static bool At(Point3d q, double x, double y) => Math.Abs(q.X - x) < 0.02 && Math.Abs(q.Y - y) < 0.02;
                // 남은 반쪽 = 원래 고리 선(손잡이 그대로 · 열린 선) — (6500, 6500) → (6600, 6500) → (6600, 6600)
                if (ringAlive && tr.GetObject(rId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline pl && !pl.Closed && pl.NumberOfVertices == 3)
                {
                    var a = pl.GetPoint3dAt(0); var b = pl.GetPoint3dAt(1); var c = pl.GetPoint3dAt(2);
                    kept = At(b, 6600, 6500) && (At(a, 6500, 6500) && At(c, 6600, 6600) || At(c, 6500, 6500) && At(a, 6600, 6600));
                }
            }
            Check("㊱ 연동 — 닫힌 고리 관 = 둘로 나눠 EPANET 에(길이 400) · EPANET 에서 반쪽을 지우면 남은 반쪽만(원래 선 그대로 손잡이 · 열린 선) · 다시 보내면 관 하나",
                two && gone != null && ringAlive && kept && one && said,
                $"고리 관 {ringLinks.Count}개 · 길이 {ringLen:0.###} · 지운 반쪽 {gone?.Id} · 원래 선 남음 {ringAlive} · 남은 반쪽 {kept} · 다시 보낸 관 하나 {one} · 알림 {said} · {note}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[4차 검토 1205 보통] EPANET 모드(캐드 쪽)에서 닫힌 고리 관의 한쪽(«P번호» 또는 «P번호_r»)을 지우면 그 반쪽만 빠진다 —
        //   전: «P번호»를 지우면 고리 전체가 지워지고 설계 평면선까지 지울 것으로 적힘 · «_r»은 틀린 안내로 거절
        Step("㊲ EPANET 모드 — 고리 관 반쪽 지우기(4차 검토 1205)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_고리지움";
            ObjectId rId, mId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 3);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var main = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                main.AddVertexAt(0, new Point2d(5900, 6200), 0, 0, 0); main.AddVertexAt(1, new Point2d(6000, 6200), 0, 0, 0);
                var ring = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                ring.AddVertexAt(0, new Point2d(6000, 6200), 0, 0, 0); ring.AddVertexAt(1, new Point2d(6100, 6200), 0, 0, 0);
                ring.AddVertexAt(2, new Point2d(6100, 6300), 0.1, 0, 0); ring.AddVertexAt(3, new Point2d(6000, 6300), 0, 0, 0);      // 남을 뒤 반쪽의 첫 토막(꼭짓점 2 → 3) = 호
                ring.Closed = true;
                ms.AppendEntity(main); tr.AddNewlyCreatedDBObject(main, true);
                ms.AppendEntity(ring); tr.AddNewlyCreatedDBObject(ring, true);
                rId = ring.ObjectId; mId = main.ObjectId;
                tr.Commit();
            }
            bool home = HydroOps.IsHome(db);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false;
            st.P.Pipes.AddRange(HydroOps.FromEntities(db, new[] { mId, rId }, 200));
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(5900, 6200), Head = 50 });
            EpaMode.Rebuild(doc, st);
            var rp = st.P.Pipes.First(q => q.Source == "DWG:" + rId.Handle.ToString());
            string headId = st.P.Names.Of("P" + rp.Uid), tailId = st.P.Names.Of("P" + rp.Uid + "_r");
            bool split = st.Raw != null && st.Raw.Pipes.Any(q => q.Uid == rp.Uid + "_r");
            var ringPts = new List<DH.Pipe.Core.Geom.P2>(rp.Pts);
            st.P.Edits.Pipes[tailId] = new() { Rough = 123 };      // 남을 반쪽에 넣은 값 — 이름이 «P번호»로 바뀌어도 따라가야 함
            // 앞 반쪽(«P번호» — 시점 (6000, 6200) → (6100, 6200) → (6100, 6300))을 지움
            PipeArgs.Set("DHEPADEL", new Dictionary<string, string> { ["tag"] = "L:" + headId, ["yes"] = "1" });
            new Commands.PipeCommands().EpaDelete();
            static bool Near(DH.Pipe.Core.Geom.P2 q, double x, double y) => Math.Abs(q.X - x) < 1e-6 && Math.Abs(q.Y - y) < 1e-6;
            bool kept = st.P.Pipes.Contains(rp) && Near(rp.Pts[0], 6100, 6300) && Near(rp.Pts[^1], 6000, 6200) && rp.Length > 200.6 && rp.Length < 200.7;
            string keptTxt = $"({rp.Pts[0].X:0},{rp.Pts[0].Y:0})→({rp.Pts[^1].X:0},{rp.Pts[^1].Y:0}) 길이 {rp.Length:0.000}";
            string nowId = st.P.Names.Of("P" + rp.Uid);
            bool editKept = st.P.Edits.Pipes.TryGetValue(nowId, out var ed) && ed.Rough == 123;
            bool notErase = !st.P.DesignErase.Contains("DWG:" + rId.Handle.ToString());
            bool plOk = false; int plN = 0; bool plClosed = true; double plBulge = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                if (!rId.IsErased && tr.GetObject(rId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
                {
                    plN = pl.NumberOfVertices; plClosed = pl.Closed; plBulge = plN > 0 ? pl.GetBulgeAt(0) : 0;
                    plOk = plN == 3 && !plClosed && Math.Abs(plBulge - 0.1) < 1e-9 && pl.GetPoint3dAt(0).DistanceTo(new Point3d(6100, 6300, 0)) < 1e-6 && pl.GetPoint3dAt(2).DistanceTo(new Point3d(6000, 6200, 0)) < 1e-6;
                }
            int links = st.Built?.Net.Pipes.Count ?? -1;
            // 되돌리기와 같은 것(화면 없는 실행은 되돌리기 기록을 안 남김): 지우기 전 고리 자료로 → 설계 연동 → 잘라 내기 전 선 그대로(닫힘 · 꼭짓점 4 · 호 0.1 — 6차 검토)
            rp.Pts = ringPts;
            DesignLink.Push(doc, st);
            bool backClosed = false; double backLen = 0, backBulge = 0; int backN = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                if (!rId.IsErased && tr.GetObject(rId, OpenMode.ForRead) is Autodesk.AutoCAD.DatabaseServices.Polyline pl)
                { backClosed = pl.Closed; backLen = pl.GetDistanceAtParameter(pl.EndParam); backN = pl.NumberOfVertices; backBulge = backN > 2 ? pl.GetBulgeAt(2) : 0; }
            double ringLen = Enumerable.Range(0, ringPts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(ringPts[k + 1].X - ringPts[k].X, 2) + Math.Pow(ringPts[k + 1].Y - ringPts[k].Y, 2)));
            bool backOk = backClosed && backN == 4 && Math.Abs(backBulge - 0.1) < 1e-9 && Math.Abs(backLen - ringLen) < 0.01;
            // 두 반쪽을 한 번에(창 선택 · 앞 반쪽이 먼저) — 고리 전체를 지움(5차 검토: 전에는 뒤 반쪽이 «노선과 닿아 나뉜 토막»으로 거절돼 남음)
            EpaMode.Rebuild(doc, st);
            st.P.Names.Set("P" + rp.Uid + "_r", "고리뒤");                    // 뒤 반쪽에 이름 · 넣은 값 — 통째로 지우면 둘 다 없어져야 함(7차 검토: 전 시험은 처음부터 없어서 재지 못함)
            st.P.Edits.Pipes["고리뒤"] = new() { Rough = 99 };
            string h2 = st.P.Names.Of("P" + rp.Uid), t2 = st.P.Names.Of("P" + rp.Uid + "_r");
            PipeArgs.Set("DHEPADEL", new Dictionary<string, string> { ["tags"] = "L:" + h2 + (char)31 + "L:" + t2, ["yes"] = "1" });
            new Commands.PipeCommands().EpaDelete();
            bool bothGone = !st.P.Pipes.Contains(rp) && !st.P.Pipes.Any(q => q.Source == "DWG:" + rId.Handle.ToString()) && rId.IsErased
                && t2 == "고리뒤" && !st.P.Names.Map.ContainsKey("P" + rp.Uid + "_r") && !st.P.Edits.Pipes.ContainsKey("고리뒤");
            Check("㊲ EPANET 모드 — 고리 관의 한쪽을 지우면 그 반쪽만(남은 반쪽 = 저장된 관 · 넣은 값 따라감 · 설계 평면선은 그 구간만 잘라 남김 · 호 그대로) · 되돌리면 그 선 그대로(닫힘 · 호) · 두 반쪽을 한 번에 지우면 통째로",
                !home && split && kept && editKept && notErase && plOk && links == 2 && backOk && bothGone,
                $"나뉨 {split}({headId} · {tailId}) · 남은 반쪽 {kept}({keptTxt}) · 이름 {nowId} · 넣은 값 따라감 {editKept} · " +
                $"평면선 지울 것 아님 {notErase} · 평면선 {plOk}(꼭짓점 {plN} · 닫힘 {plClosed} · 호 {plBulge:0.###}) · 해석 관 {links} · 되돌린 뒤 그 선 그대로 {backOk}(닫힘 {backClosed} · 꼭짓점 {backN} · 호 {backBulge:0.###} · 둘레 {backLen:0.000} / {ringLen:0.000}) · 두 반쪽 한 번에 = 통째 {bothGone}({h2} · {t2})");
            st.P.Pipes.Clear(); st.P.Sources.Clear(); st.P.Edits = new();
            EpaMode.Off(doc);
        });

        // ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 해줘. 물론 끊어진 관은 자동으로 길이 조정되어야 해»]
        //   ① 나누는 규칙(캐드 EPANET 모드 — HydroOps.InsertOnPipe) ② 도킹 연동: EPANET 이 보낸 ADDON → 관 2 + 펌프 1 · 새 절점 2 · 길이 합 그대로 · 평면선도 그 자리에서 둘로(JACK 1205)
        //   ③ EPANET 에서 넣은 밸브 · 펌프 값(FCV · 12.5 · 닫힘 · 관경 · 부손실 · 곡선 C9 · 속도 1.2)이 받은 뒤 다시 보낸 INP 에 남음
        Step("㊳ EPANET 에서 관 위에 펌프 · 밸브(ADDON) — 관 나눔 · 길이 나눔 · 값 남음", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            static bool Num(string s, double v) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x) && Math.Abs(x - v) < 1e-6;
            // ① 공용 규칙: 관 100 m(고친 길이 250 · 관경 300)의 40 m 자리에 밸브(벌림 2 m)
            var hp = new HydroProject { IncludeRoutes = false };
            hp.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(0, 0), Q(100, 0) }, DiaMm = 200, Rough = 110 });
            var raw0 = hp.ToRaw();
            string id0 = hp.Names.Of("P" + raw0.Pipes[0].Uid);
            var e0 = hp.Edits.Pipes[id0] = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit { Length = 250, DiaMm = 300 };
            string why0 = HydroOps.InsertOnPipe(hp, raw0, 0, Q(40, 0.2), "Valve", 2, () => new HashSet<string> { id0 });
            var h0 = raw0.Pipes[0]; var v0 = raw0.Pipes[^2]; var f0 = raw0.Pipes[^1];
            bool rule = why0.Length == 0 && raw0.Pipes.Count == 3 && v0.Kind == "Valve" && v0.Props["Type"] == "PRV" && v0.Props["Setting"] == "0"
                && Math.Abs(v0.Length - 2) < 1e-6 && Math.Abs(v0.Pts[0].X - 39) < 1e-6 && Math.Abs(h0.HydLength - 100) < 1e-6 && Math.Abs(f0.HydLength - 150) < 1e-6
                && e0.Length == null && hp.Edits.Pipes.TryGetValue(hp.Names.Of("P" + f0.Uid), out var fe0) && fe0.DiaMm == 300 && fe0.Length == null;
            string onValve = HydroOps.InsertOnPipe(hp, raw0, raw0.Pipes.IndexOf(v0), Q(40, 0), "Pump", 2, () => new HashSet<string>());
            var hs = new HydroProject { IncludeRoutes = false };
            hs.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(0, 0), Q(0.3, 0) }, DiaMm = 200 });
            var rawS = hs.ToRaw();
            string shortWhy = HydroOps.InsertOnPipe(hs, rawS, 0, Q(0.15, 0), "Valve", 2, () => new HashSet<string>());
            Check("㊳ 관 위에 넣는 규칙(캐드 EPANET 모드 · 도킹 같이 씀) — 찍은 자리에서 둘로 · 벌림 · 길이를 자리 비율로(합 = 고친 길이) · 관경은 뒤 토막도 · 못 넣는 곳",
                rule && onValve.Contains("밸브 · 펌프 위") && shortWhy.Contains("짧음") && rawS.Pipes.Count == 1,
                $"까닭 «{why0}» · 토막 {raw0.Pipes.Count} · 밸브 {v0.Kind}/{string.Join(",", v0.Props.Select(kv => kv.Key + "=" + kv.Value))} · 벌림 {v0.Length:0.###} · 길이 {h0.HydLength:0.###} + {f0.HydLength:0.###} · " +
                $"앞 고친 길이 {e0.Length} · 뒤 관경 {(hp.Edits.Pipes.TryGetValue(hp.Names.Of("P" + f0.Uid), out var fe1) ? fe1.DiaMm : null)} · 밸브 위 «{onValve}» · 짧은 관 «{shortWhy}»");

            // ② 도킹 연동: 설계 평면선 하나(200 m · 관경 200) → 보냄 → EPANET 에서 길이 250 · 관경 300 으로 고쳐 받음
            string lay = "DHP시험_관위넣기";
            ObjectId plId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                CivilUtil.EnsureLayer(db, tr, lay, 4);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var a = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                a.AddVertexAt(0, new Point2d(9600, 9300), 0, 0, 0); a.AddVertexAt(1, new Point2d(9800, 9300), 0, 0, 0);
                plId = ms.AppendEntity(a); tr.AddNewlyCreatedDBObject(a, true);
                tr.Commit();
            }
            string h = plId.Handle.ToString();
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plId }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(9600, 9300), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            var lk0 = EpaDockLink.Cur!.Links.Single(l => l.Handle == h);
            int nodes0 = EpaDockLink.Cur!.Nodes.Count;
            // EPANET 이 쓴 INP 를 흉내: 줄을 고치고(edit) · 단락 끝에 줄을 더함(없는 단락은 [END] 앞에)
            static string Rewrite(string inp, Func<string, string[], string?> edit, Dictionary<string, string[]> adds)
            {
                var outL = new List<string>();
                var seen = new HashSet<string>();
                string sec = "";
                foreach (string raw in inp.Replace("\r", "").Split('\n'))
                {
                    if (raw.StartsWith('['))
                    {
                        if (adds.TryGetValue(sec, out var ad)) outL.AddRange(ad);
                        sec = raw.Trim().ToUpperInvariant();
                        seen.Add(sec);
                        if (sec == "[END]") foreach (var (k, v) in adds) if (!seen.Contains(k)) { outL.Add(k); outL.AddRange(v); outL.Add(""); }
                        outL.Add(raw);
                        continue;
                    }
                    var t = raw.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    outL.Add(t.Length == 0 || t[0].StartsWith(';') ? raw : edit(sec, t) ?? raw);
                }
                return string.Join("\r\n", outL);
            }
            string back1 = Rewrite(File.ReadAllText(EpaDockLink.Cur!.Inp, enc),
                (sec, t) => sec == "[PIPES]" && t[0] == lk0.Id && t.Length > 4 ? string.Join("\t", t.Take(3).Append("250").Append("300").Concat(t.Skip(5))) : null, new());
            string ex1 = EpaDockLink.ExportPath()!;
            File.WriteAllText(ex1, back1, enc);
            EpaDockLink.PutPull(ex1);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();

            // EPANET 에서 관 위(9650, 9300.4 — 화면에서 몇 px 벗어남)에 펌프 · 벌림 4 m
            EpaDockLink.PutAddOn($"PUMP 9650 9300.4 4 {lk0.Id}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var m1 = EpaDockLink.Cur!;
            var inp1 = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(m1.Inp, enc));
            var pipes1 = m1.Links.Where(l => l.Kind == "Pipe").OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var pump1 = m1.Links.FirstOrDefault(l => l.Kind == "Pump");
            double Len(DH.Pipe.Core.Hydro.EpaDockInp.Data d, string id) => d.Pipes.TryGetValue(id, out var ip) ? ip.Length : double.NaN;
            double gap1 = pump1 == null ? 0 : Math.Sqrt(Math.Pow(pump1.Pts[^1][0] - pump1.Pts[0][0], 2) + Math.Pow(pump1.Pts[^1][1] - pump1.Pts[0][1], 2));
            bool dia1 = pipes1.All(l => inp1.Pipes.TryGetValue(l.Id, out var ip) && Math.Abs(ip.Dia - 300) < 1e-6);
            bool pumpInit = pump1 != null && inp1.Specials.TryGetValue(pump1.Id, out var sp1) && Num(sp1.Props["Speed"], 1) && sp1.Props["Status"] == "Open";
            // ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지» · «차지하는 픽셀을 동일하게»] 평면선도 찍은 자리(9650)에서 둘로 — 원래 선 = 9600 ~ 9650(핸들 그대로 · 관 + 펌프) ·
            //   새 선 = 9650 ~ 9800(뒤 관) · 펌프 길이 = 늘 FixedGap(EPANET 이 보낸 벌림 4 는 안 씀)
            double gapFix = HydroOps.FixedGap(p.Options);
            var stored1 = HydroOps.Load(db, saveSynced: false).Pipes;
            var curves1 = LayerCurves(db, lay);
            var cA = curves1.FirstOrDefault(c => c.H == h); var cB = curves1.FirstOrDefault(c => c.H != h);
            bool sameSrc = stored1.Count == 3 && cB.H != null && stored1.Count(r => r.Source == "DWG:" + h) == 2 && stored1.Single(r => r.Kind == "Pump").Source == "DWG:" + h
                && stored1.Count(r => r.Source == "DWG:" + cB.H && r.Kind.Length == 0) == 1;
            bool plSame = curves1.Count == 2 && cA.H != null && Near2(cA.A, 9600, 9300) && Near2(cA.B, 9650, 9300) && Near2(cB.A, 9650, 9300) && Near2(cB.B, 9800, 9300);
            bool add1 = pipes1.Count == 2 && pump1 != null && m1.Nodes.Count == nodes0 + 2 && Math.Abs(gap1 - gapFix) < 1e-6 && dia1 && pumpInit && sameSrc && plSame
                && Math.Abs(Len(inp1, pipes1[0].Id) - 62.5) < 0.01 && Math.Abs(Len(inp1, pipes1[1].Id) - 187.5) < 0.01;
            Check($"㊳ 도킹 — EPANET 이 관 위에 찍은 펌프(ADDON) = 관 2 + 펌프 1 · 새 절점 2 · 길이 합 = 고친 길이 250(자리 비율) · 관경 300 · 평면선도 그 자리에서 둘로(원래 선 = 앞) · 펌프 길이 {gapFix} · 처음 값 Speed 1 · Open",
                add1, $"관 {pipes1.Count} · 펌프 {pump1?.Id} · 절점 {nodes0} → {m1.Nodes.Count} · 벌림 {gap1:0.###} · 길이 {string.Join(" + ", pipes1.Select(l => Len(inp1, l.Id).ToString("0.###")))} · 관경 300 {dia1} · 처음 값 {pumpInit} · " +
                $"관 자료 {stored1.Count}(원본 나눔 {sameSrc}) · 평면선 {curves1.Count}(자름 {plSame}) · {EpaDockLink.LastNote}");

            // 못 넣는 곳: 펌프 위 · 관에서 먼 곳 · 글이 모자람 → 아무것도 안 바꿈(관 자료 · 도면 선)
            int cnt1 = stored1.Count;
            string f1 = EpaDockLink.AddOn(doc, $"VALVE 9650 9300 4 {pump1?.Id}", out bool ok1);
            string f2 = EpaDockLink.AddOn(doc, "VALVE 9700 9400 4", out bool ok2);
            string f3 = EpaDockLink.AddOn(doc, "VALVE 9700", out bool ok3);
            int cnt2 = HydroOps.Load(db, saveSynced: false).Pipes.Count;
            Check("㊳ 도킹 — 펌프 위 · 관에서 먼 곳 · 잘못된 부탁은 안 넣고 아무것도 안 바꿈", !ok1 && !ok2 && !ok3 && f1.Contains("밸브 · 펌프 위") && f2.Contains("관 위를 찍을 것") && cnt2 == cnt1
                && LayerCurves(db, lay).Count == curves1.Count,
                $"«{f1}» · «{f2}» · «{f3}» · 관 자료 {cnt1} → {cnt2} · 평면선 {curves1.Count} → {LayerCurves(db, lay).Count}");

            // 뒤 토막에 밸브(9750, 9299.8) → 길이 합 여전히 250
            EpaDockLink.PutAddOn($"VALVE 9750 9299.8 4 {pipes1[^1].Id}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var m2 = EpaDockLink.Cur!;
            string sent2 = File.ReadAllText(m2.Inp, enc);
            var inp2 = DH.Pipe.Core.Hydro.EpaDockInp.Read(sent2);
            var pipes2 = m2.Links.Where(l => l.Kind == "Pipe").ToList();
            var valve2 = m2.Links.FirstOrDefault(l => l.Kind == "Valve");
            var pump2 = m2.Links.FirstOrDefault(l => l.Kind == "Pump");
            double sum2 = pipes2.Sum(l => Len(inp2, l.Id));
            Check("㊳ 도킹 — 나뉜 뒤 토막(새 선)에 밸브를 또 넣어도 길이 합 그대로(250) · 새 절점 2 더 · 평면선 셋",
                pipes2.Count == 3 && valve2 != null && pump2 != null && Math.Abs(sum2 - 250) < 0.01 && m2.Nodes.Count == nodes0 + 4 && LayerCurves(db, lay).Count == 3,
                $"관 {pipes2.Count} · 밸브 {valve2?.Id} · 길이 합 {sum2:0.###}({string.Join(" + ", pipes2.Select(l => Len(inp2, l.Id).ToString("0.###")))}) · 절점 {m2.Nodes.Count} · 평면선 {LayerCurves(db, lay).Count} · {EpaDockLink.LastNote}");

            // ③ EPANET 속성 창에서 넣은 값: 밸브 FCV 12.5 · 관경 250 · 부손실 0.3 · 닫힘 / 펌프 곡선 C9(새로 만듦) · 속도 1.2 → 받기 → 다시 보낸 INP 에 남음
            if (valve2 != null && pump2 != null)
            {
                string back2 = Rewrite(sent2, (sec, t) =>
                        sec == "[VALVES]" && t[0] == valve2.Id ? $"{t[0]}\t{t[1]}\t{t[2]}\t250\tFCV\t12.5\t0.3"
                        : sec == "[PUMPS]" && t[0] == pump2.Id ? $"{t[0]}\t{t[1]}\t{t[2]}\tHEAD C9\tSPEED 1.2" : null,
                    new() { ["[STATUS]"] = new[] { $"{valve2.Id}\tClosed" }, ["[CURVES]"] = new[] { ";PUMP: EPANET 에서 만든 곡선", "C9\t10\t50", "C9\t20\t40" } });
                string ex2 = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex2, back2, enc);
                EpaDockLink.PutPull(ex2);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                string pullNote = EpaDockLink.LastNote;
                EpaDockLink.Prepare(doc, out _, live: true);
                var inp3 = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
                var v3 = inp3.Specials.GetValueOrDefault(valve2.Id); var u3 = inp3.Specials.GetValueOrDefault(pump2.Id);
                bool valveKept = v3 != null && v3.Props["Type"] == "FCV" && Num(v3.Props["Setting"], 12.5) && string.Equals(v3.Props["Status"], "Closed", StringComparison.OrdinalIgnoreCase)
                    && Math.Abs(v3.Dia - 250) < 1e-6 && Math.Abs(v3.Loss - 0.3) < 1e-6;
                bool pumpKept = u3 != null && u3.Props["Curve"] == "C9" && Num(u3.Props["Speed"], 1.2);
                bool curveSent = inp3.Curves.TryGetValue("C9", out var c9) && c9.Count == 2 && Math.Abs(c9[1][0] - 20) < 1e-6 && Math.Abs(c9[1][1] - 40) < 1e-6;
                var p3 = HydroOps.Load(db, saveSynced: false);
                bool curveStored = p3.Curves.Any(c => c.Id == "C9" && c.Type == "PUMP" && c.Pts.Count == 2);
                Check("㊳ 받기 — EPANET 에서 넣은 밸브(FCV · 12.5 · 관경 250 · 부손실 0.3 · 닫힘) · 펌프(곡선 C9 · 속도 1.2) 값과 새 곡선이 다시 보낸 INP 에 남음",
                    valveKept && pumpKept && curveSent && curveStored,
                    $"밸브 {valveKept}({(v3 == null ? "없음" : string.Join(",", v3.Props.Select(kv => kv.Key + "=" + kv.Value)) + $" · 관경 {v3.Dia} · 부손실 {v3.Loss}")}) · " +
                    $"펌프 {pumpKept}({(u3 == null ? "없음" : string.Join(",", u3.Props.Select(kv => kv.Key + "=" + kv.Value)))}) · 곡선 보냄 {curveSent} · 곡선 자료 {curveStored} · {pullNote}");
            }

            // 연동을 끄면 받지 않음(대기열에 안 들어감)
            EpaDockLink.SetLinked(false);
            EpaDockLink.PutAddOn("PUMP 9650 9300 4");
            Check("㊳ 연동이 꺼져 있으면 관 위 넣기(ADDON)를 받지 않음", EpaDockLink.TakeAddOn() == null);
            EpaDockLink.Forget();
        });

        // ★[검토 1205 보통 — ADDON 으로 자주 걸림] 밸브 · 펌프가 든 설계 평면선을 캐드에서 고치면 토막(관 · 밸브 · 펌프)을 새 모양 위에 다시 놓는다(HydroOps.Relay)
        // ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지»] 밸브를 넣으면 평면선이 그 자리에서 잘린다 — 밸브 = 앞 선(원래 선)의 끝 토막 · 뒤 관 = 새 선
        //   ① 뒤 선 끝 늘림 = 밸브 그대로 · 관 해석 길이 50 + 200 = 두 선 길이 · 이름 · 넣은 값 그대로 ② 두 선을 통째로 옮김 = 밸브가 앞 선 끝을 따라감 · 밸브 양 끝 절점 이름 따라감
        //   ③ 못 놓음(앞 선을 밸브보다 짧게) = 관 하나(Len 비움) · 밸브 그대로 · 알림 ④ ADDON 뒤 EPANET 에서 앞 관 길이 70 · 관경 400 · 뒤 관 길이 200 → 옆 토막으로 안 번짐
        Step("㊴ 밸브가 든 설계 평면선 고침 — 토막 다시 놓기 · ADDON 뒤 EPANET 고침 받기", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            static bool At(DH.Pipe.Core.Geom.P2 q, double x, double y) => Math.Abs(q.X - x) < 1e-6 && Math.Abs(q.Y - y) < 1e-6;
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_밸브다시놓기";
            ObjectId Pl200(double y) => MakePl(db, lay, (12600, y), (12800, y));
            void SetPl(string handle, double x0, double y0, double x1, double y1) { SetVertex(db, handle, 0, x0, y0); SetVertex(db, handle, 1, x1, y1); }
            // EPANET 이 쓴 INP 흉내 — 보낸 INP 의 [PIPES] 줄에서 길이 · 관경만 고쳐 받기
            void Pull(Dictionary<string, (double? Len, double? Dia)> ch, Dictionary<string, double>? elev = null)
            {
                var outL = new List<string>();
                string sec = "";
                foreach (string raw in File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n'))
                {
                    if (raw.StartsWith('[')) sec = raw.Trim().ToUpperInvariant();
                    var t = raw.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (sec == "[PIPES]" && t.Length > 4 && ch.TryGetValue(t[0], out var c))
                    {
                        if (c.Len is double l) t[3] = l.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (c.Dia is double d) t[4] = d.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        outL.Add(string.Join("\t", t));
                    }
                    else if (sec == "[JUNCTIONS]" && t.Length > 1 && elev != null && elev.TryGetValue(t[0], out double z))
                    {
                        t[1] = z.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        outL.Add(string.Join("\t", t));
                    }
                    else outL.Add(raw);
                }
                string ex = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex, string.Join("\r\n", outL), enc);
                EpaDockLink.PutPull(ex);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
            }
            DH.Pipe.Core.Hydro.EpaDockInp.Data Sent() => DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            int Lost() { var s = new EpaMode.State { P = HydroOps.Load(db, saveSynced: false) }; EpaMode.Rebuild(doc, s); return s.Lost.Count; }
            string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Id ?? "";
            List<DH.Pipe.Core.Hydro.RawPipe> Segs(string src, bool save = false) => HydroOps.Load(db, saveSynced: save).Pipes.Where(r => r.Source == src).ToList();
            double gap = HydroOps.FixedGap(new DH.Pipe.Core.Hydro.RepairOptions());

            // ① 설계 평면선 200 m(관경 200) → 보냄 → 연동 중 EPANET 에서 관 위(12650)에 밸브 → 선이 12650 에서 둘로(앞 선 = 관 + 밸브 · 뒤 선 = 관)
            //   → 앞 관경 400 · 뒤 관경 250 을 고쳐 받음 → 캐드에서 뒤 선 끝을 12850 으로 늘림
            var plA = Pl200(12300);
            string hA = plA.Handle.ToString(), srcA = "DWG:" + hA;
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plA }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(12600, 12300), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            EpaDockLink.PutAddOn($"VALVE 12650 12300 4 {EpaDockLink.Cur!.Links.Single(l => l.Src == srcA).Id}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            string hF = LayerCurves(db, lay).FirstOrDefault(c => c.H != hA && Near2(c.A, 12650, 12300)).H ?? "", srcF = "DWG:" + hF;
            var linksA = EpaDockLink.Cur!.Links.Where(l => l.Src == srcA || l.Src == srcF).ToList();
            var pipesA = linksA.Where(l => l.Kind == "Pipe").OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            string valveId = linksA.FirstOrDefault(l => l.Kind == "Valve")?.Id ?? "";
            if (pipesA.Count != 2 || valveId.Length == 0 || hF.Length == 0)
            {
                Check("㊴ 준비 — 연동 중 ADDON 으로 밸브 넣기(평면선 자름)", false, $"관 {pipesA.Count} · 밸브 «{valveId}» · 새 선 «{hF}» · {EpaDockLink.LastNote}");
                EpaDockLink.SetLinked(false); EpaDockLink.Forget();
                return;
            }
            string headId = pipesA[0].Id, farId = pipesA[1].Id;
            Pull(new() { [headId] = (null, 400), [farId] = (null, 250) });
            var uidsA = Segs(srcA).Concat(Segs(srcF)).Select(r => r.Uid).OrderBy(u => u).ToList();
            SetPl(hF, 12650, 12300, 12850, 12300);
            EpaDockLink.Prepare(doc, out _, live: true);
            var segB = Segs(srcA).Concat(Segs(srcF)).ToList();
            var vB = segB.FirstOrDefault(r => r.Kind == "Valve");
            var pB = segB.Where(r => r.Kind.Length == 0).OrderBy(r => r.Pts[0].X).ToList();
            var linksB = EpaDockLink.Cur!.Links.Where(l => l.Src == srcA || l.Src == srcF).ToList();
            var inpB = Sent();
            var hB = inpB.Pipes.GetValueOrDefault(headId); var fB = inpB.Pipes.GetValueOrDefault(farId);
            bool valveB = vB != null && vB.Source == srcA && At(vB.Pts[0], 12650 - gap, 12300) && At(vB.Pts[^1], 12650, 12300);
            bool lenB = pB.Count == 2 && Math.Abs(pB[0].HydLength - 50) < 1e-6 && Math.Abs(pB[1].HydLength - 200) < 1e-6 && At(pB[1].Pts[^1], 12850, 12300);
            bool namesB = segB.Select(r => r.Uid).OrderBy(u => u).SequenceEqual(uidsA) && linksB.Count == 3
                && linksB.Any(l => l.Id == headId && l.Kind == "Pipe") && linksB.Any(l => l.Id == farId && l.Kind == "Pipe") && linksB.Any(l => l.Id == valveId && l.Kind == "Valve");
            bool editB = hB != null && Math.Abs(hB.Dia - 400) < 1e-6 && Math.Abs(hB.Length - 50) < 0.01 && fB != null && Math.Abs(fB.Dia - 250) < 1e-6 && Math.Abs(fB.Length - 200) < 0.01;
            int lostB = Lost();
            Check("㊴ ① 밸브로 잘린 뒤 선의 끝 늘림(150 → 200 m) — 밸브는 앞 선 끝 그대로 · 관 해석 길이 50(밸브 길이 안 뺌) + 200 = 두 선 길이 · 이름 · 넣은 값(관경 400 · 250) 그대로 · 주인 잃은 값 없음",
                valveB && lenB && namesB && editB && lostB == 0,
                $"밸브 {valveB}({(vB == null ? "없음" : $"{vB.Pts[0].X:0.###} ~ {vB.Pts[^1].X:0.###}")}) · 해석 길이 {string.Join(" + ", pB.Select(r => r.HydLength.ToString("0.###")))} · " +
                $"이름 {namesB}({string.Join(", ", linksB.Select(l => l.Kind + " " + l.Id))}) · 보낸 값 {editB}(앞 {hB?.Length:0.###} · {hB?.Dia} / 뒤 {fB?.Length:0.###} · {fB?.Dia}) · 주인 잃은 값 {lostB}");

            // ② 두 선을 통째로 (30, 40) 옮김 → 밸브는 앞 선 끝(12680)을 따라감 · 밸브 양 끝 절점 이름 따라감(배수지도 함께 옮겨 이어진 관망으로 보냄)
            string vn0 = NodeAt(12650 - gap, 12300), vn1 = NodeAt(12650, 12300);
            SetPl(hA, 12630, 12340, 12680, 12340);
            SetPl(hF, 12680, 12340, 12880, 12340);
            var pC = HydroOps.Load(db);
            var segC = pC.Pipes.Where(r => r.Source == srcA || r.Source == srcF).ToList();
            var vC = segC.FirstOrDefault(r => r.Kind == "Valve");
            var pCs = segC.Where(r => r.Kind.Length == 0).OrderBy(r => r.Pts[0].X).ToList();
            bool valveC = vC != null && At(vC.Pts[0], 12680 - gap, 12340) && At(vC.Pts[^1], 12680, 12340);
            bool lenC = pCs.Count == 2 && Math.Abs(pCs[0].HydLength - 50) < 1e-6 && Math.Abs(pCs[1].HydLength - 200) < 1e-6 && At(pCs[0].Pts[0], 12630, 12340) && At(pCs[1].Pts[^1], 12880, 12340);
            pC.Sources[0].At = Q(12630, 12340);
            HydroOps.Save(db, pC);
            EpaDockLink.Prepare(doc, out _, live: true);
            var inpC = Sent();
            var hC = inpC.Pipes.GetValueOrDefault(headId); var fC = inpC.Pipes.GetValueOrDefault(farId);
            bool editC = hC != null && Math.Abs(hC.Dia - 400) < 1e-6 && fC != null && Math.Abs(fC.Dia - 250) < 1e-6 && inpC.Valves.Contains(valveId);
            string vm0 = NodeAt(12680 - gap, 12340), vm1 = NodeAt(12680, 12340);
            bool nodesC = vn0.Length > 0 && vn1.Length > 0 && vm0 == vn0 && vm1 == vn1;
            int lostC = Lost();
            Check("㊴ ② 두 선을 통째로 옮김(30, 40) — 밸브가 앞 선 끝(12680)을 따라옴 · 관 해석 길이 50 + 200 · 넣은 값 · 밸브 양 끝 절점 이름 그대로 · 주인 잃은 값 없음",
                valveC && lenC && editC && nodesC && lostC == 0,
                $"밸브 {valveC}({(vC == null ? "없음" : $"{vC.Pts[0].X:0.###},{vC.Pts[0].Y:0.###} ~ {vC.Pts[^1].X:0.###}")}) · 해석 길이 {lenC}({string.Join(" + ", pCs.Select(r => r.HydLength.ToString("0.###")))}) · " +
                $"보낸 값 {editC} · 절점 {vn0}/{vn1} → {vm0}/{vm1} · 주인 잃은 값 {lostC}");

            // ③ 앞 선을 밸브(+ 가장 짧은 관 토막)보다 짧게(0.12 m) → 관은 하나로(Len 비움 = 새 선 길이) · 밸브는 그대로 · «못 놓음 — 다시 넣을 것» 알림
            long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
            SetPl(hA, 12630, 12340, 12630.12, 12340);
            var segD = Segs(srcA, save: true);
            string logD = "";
            try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; logD = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
            var vD = segD.FirstOrDefault(r => r.Kind == "Valve");
            var pDs = segD.Where(r => r.Kind.Length == 0).ToList();
            bool failD = pDs.Count == 1 && pDs[0].Len == null && Math.Abs(pDs[0].HydLength - 0.12) < 1e-6
                && vD != null && At(vD.Pts[0], 12680 - gap, 12340) && At(vD.Pts[^1], 12680, 12340) && logD.Contains("못 놓음");
            Check("㊴ ③ 앞 선을 밸브를 못 담게 아주 짧게 줄임(0.12 m) — 관은 하나로(해석 길이 = 새 선 0.12 m · Len 비움) · 밸브는 그대로 · «못 놓음 — 다시 넣을 것» 알림",
                failD, $"관 {pDs.Count}(Len {(pDs.Count > 0 ? pDs[0].Len?.ToString() ?? "비움" : "-")} · 해석 길이 {(pDs.Count > 0 ? pDs[0].HydLength : 0):0.###}) · " +
                $"밸브 {(vD == null ? "없음" : $"{vD.Pts[0].X:0.###} ~ {vD.Pts[^1].X:0.###}")} · 알림 {logD.Contains("못 놓음")}");

            // ④ ADDON 뒤 EPANET 고침 받기: 새 평면선 200 m 에 연동 중 밸브(12650) → EPANET 에서 앞 관 길이 70 · 관경 400 · 뒤 관 길이 200 → 앞 = 70 · 400 · 뒤 = 200 · 옛 관경 200
            var plB = Pl200(12500);
            string hB0 = plB.Handle.ToString(), srcB = "DWG:" + hB0;
            var p4 = new HydroProject { IncludeRoutes = false };
            p4.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plB }, 200));
            p4.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(12600, 12500), Head = 60 });
            HydroOps.Save(db, p4);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.PutAddOn($"VALVE 12650 12500 4 {EpaDockLink.Cur!.Links.Single(l => l.Src == srcB).Id}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            string hFB = LayerCurves(db, lay).FirstOrDefault(c => c.H != hB0 && Near2(c.A, 12650, 12500)).H ?? "", srcFB = "DWG:" + hFB;
            var pipes4 = EpaDockLink.Cur!.Links.Where(l => (l.Src == srcB || l.Src == srcFB) && l.Kind == "Pipe").OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            if (pipes4.Count == 2) Pull(new() { [pipes4[0].Id] = (70, 400), [pipes4[1].Id] = (200, null) });
            EpaDockLink.Prepare(doc, out _, live: true);
            var inp4 = Sent();
            var h4 = pipes4.Count == 2 ? inp4.Pipes.GetValueOrDefault(pipes4[0].Id) : null;
            var f4 = pipes4.Count == 2 ? inp4.Pipes.GetValueOrDefault(pipes4[1].Id) : null;
            int lost4 = Lost();
            Check("㊴ ④ ADDON 뒤 EPANET 에서 앞 관 길이 70 · 관경 400 · 뒤 관 길이 200 고쳐 받음 — 앞 = 70 · 400 · 뒤 = 200 · 옛 관경 200(옆 토막으로 안 번짐) · 주인 잃은 값 없음",
                hFB.Length > 0 && h4 != null && Math.Abs(h4.Length - 70) < 0.01 && Math.Abs(h4.Dia - 400) < 1e-6 && f4 != null && Math.Abs(f4.Length - 200) < 0.01 && Math.Abs(f4.Dia - 200) < 1e-6 && lost4 == 0,
                $"관 {pipes4.Count} · 뒤 선 «{hFB}» · 앞 {h4?.Length:0.###} · {h4?.Dia} / 뒤 {f4?.Length:0.###} · {f4?.Dia} · 주인 잃은 값 {lost4} · {EpaDockLink.LastNote}");

            // ⑤ [재검토 1205 낮음] EPANET 에서 밸브 앞 절점 표고 55 → 캐드에서 두 선을 통째로 (30, 40) 옮김 → 밸브가 앞 선 끝(12680)으로 따라가고 그 절점 표고 55 도 따라감(주인 잃은 값 아님)
            string vnE = NodeAt(12650 - gap, 12500);
            if (vnE.Length > 0) Pull(new(), new() { [vnE] = 55 });
            SetPl(hB0, 12630, 12540, 12680, 12540);
            if (hFB.Length > 0) SetPl(hFB, 12680, 12540, 12830, 12540);
            var pE = HydroOps.Load(db);
            pE.Sources[0].At = Q(12630, 12540);
            HydroOps.Save(db, pE);
            EpaDockLink.Prepare(doc, out _, live: true);
            var inpE = Sent();
            string vmE = NodeAt(12680 - gap, 12540);
            double? zE = vmE.Length > 0 && inpE.Junctions.TryGetValue(vmE, out var jE) ? jE.Elev : null;
            int lostE = Lost();
            Check("㊴ ⑤ EPANET 에서 밸브 앞 절점 표고 55 → 두 선을 통째로 옮김 — 절점이 밸브와 함께 앞 선 끝으로 · 표고 55 그대로 · 주인 잃은 값 없음",
                vnE.Length > 0 && vmE == vnE && zE is double ze && Math.Abs(ze - 55) < 1e-6 && lostE == 0,
                $"절점 {vnE} → {vmE} · 표고 {zE?.ToString() ?? "없음"} · 주인 잃은 값 {lostE}");

            // ⑥ [재검토 1205 보통] 앞 관 길이 70 · 관경 400 을 넣은 채 밸브를 못 담게 앞 선을 0.12 m 로 줄임 → 관 하나(길이 = 새 선 0.12 m — 앞 관에만 맞던 70 은 뺌) · 관경 400 은 남음 · 요약 · 상태 띠에 알림
            SetPl(hB0, 12630, 12540, 12630.12, 12540);
            EpaDockLink.Prepare(doc, out string sumF, live: true);
            var inpF = Sent();
            var pipesF = EpaDockLink.Cur!.Links.Where(l => l.Src == srcB && l.Kind == "Pipe").ToList();
            var hF6 = pipesF.Count == 1 ? inpF.Pipes.GetValueOrDefault(pipesF[0].Id) : null;
            bool noteF = sumF.Contains("못 놓음") && sumF.Contains("길이 70") && EpaDockLink.LastSyncNote.Contains("못 놓음");
            Check("㊴ ⑥ 앞 관 길이 70 을 넣은 채 밸브를 못 놓게 앞 선을 줄임(0.12 m) — 관 하나 · 길이 = 새 선 0.12 m(70 을 뺌) · 관경 400 남음 · «못 놓음» · «넣은 길이 70 m 뺌» 알림",
                hF6 != null && Math.Abs(hF6.Length - 0.12) < 0.01 && Math.Abs(hF6.Dia - 400) < 1e-6 && noteF,
                $"관 {pipesF.Count} · {hF6?.Length:0.###} m · {hF6?.Dia} · 알림 {noteF} · {sumF}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205 «EPANET에서는 분할되었는데 캐드에서는 왜 분할이 안되지» · «밸브와 펌프 절점은 캐드상에 없는 객체이니 그냥 관만 나눠져야됨» ·
        //   «밸브랑 펌프가 나눠졌을 때 차지하는 픽셀을 동일하게 · 이 차지하는 길이 때문에 원래 관 길이가 공제되지 않도록»]
        //   연동 중 EPANET 이 관 위에 찍은 펌프 → 설계 평면선도 그 자리에서 둘로(원래 선 = 앞 · 핸들 그대로 / 새 선 = 뒤) · 펌프 = 원래 선 끝 토막(길이 = FixedGap · EPANET 이 보낸 벌림 무시) ·
        //   앞 관 길이 = 전체 × 자리 비율(펌프 길이 안 뺌) · 선 고침(앞 선 시작 늘림 · 뒤 선 끝 옮김 · 만나는 점을 두 선 함께 옮김)에도 펌프가 앞 선 끝을 따라감 · 길이 합 = 두 선 길이
        Step("㊵ 연동 — 관 위 펌프 = 캐드 선도 자름 · 선 끝 펌프가 선 고침을 따라감", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            static bool At(DH.Pipe.Core.Geom.P2 q, double x, double y) => Math.Abs(q.X - x) < 1e-6 && Math.Abs(q.Y - y) < 1e-6;
            static double D(DH.Pipe.Core.Geom.P2 a, DH.Pipe.Core.Geom.P2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            string lay = "DHP시험_펌프자르기";
            var plA = MakePl(db, lay, (14000, 14000), (14200, 14000));
            string hA = plA.Handle.ToString(), srcA = "DWG:" + hA;
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plA }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(14200, 14000), Head = 60 });
            HydroOps.Save(db, p);
            double gap = HydroOps.FixedGap(p.Options);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            string idA = EpaDockLink.Cur!.Links.Single(l => l.Src == srcA).Id;
            EpaDockLink.PutAddOn($"PUMP 14050 14000.3 16 {idA}");      // EPANET 이 보낸 벌림 16 은 안 씀(찍은 자리 받는 거리만)
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var cs = LayerCurves(db, lay);
            var ca = cs.FirstOrDefault(c => c.H == hA); var cb = cs.FirstOrDefault(c => c.H != hA);
            string hB = cb.H ?? "", srcB = "DWG:" + hB;
            var st = HydroOps.Load(db, saveSynced: false).Pipes;
            var head = st.FirstOrDefault(r => r.Source == srcA && r.Kind.Length == 0);
            var pump = st.FirstOrDefault(r => r.Kind == "Pump");
            var far = st.FirstOrDefault(r => r.Source == srcB);
            bool draw = cs.Count == 2 && ca.H != null && cb.H != null && Near2(ca.A, 14000, 14000) && Near2(ca.B, 14050, 14000) && Near2(cb.A, 14050, 14000) && Near2(cb.B, 14200, 14000);
            bool data = st.Count == 3 && head != null && pump != null && far != null && pump.Source == srcA
                && At(head.Pts[0], 14000, 14000) && At(head.Pts[^1], 14050 - gap, 14000) && At(pump.Pts[0], 14050 - gap, 14000) && At(pump.Pts[^1], 14050, 14000)
                && At(far.Pts[0], 14050, 14000) && At(far.Pts[^1], 14200, 14000) && Math.Abs(head.HydLength - 50) < 1e-9 && far.Len == null && Math.Abs(head.HydLength + far.HydLength - 200) < 1e-9;
            string sigA = "", sigB = "";
            using (var tr = db.TransactionManager.StartTransaction())
            {
                sigA = HydroOps.EntitySig(tr, (Entity)tr.GetObject(plA, OpenMode.ForRead));
                if (hB.Length > 0) sigB = HydroOps.EntitySig(tr, (Entity)tr.GetObject(CivilUtil.FromHandle(db, hB), OpenMode.ForRead));
                tr.Commit();
            }
            bool sig = head != null && far != null && head.Props.GetValueOrDefault(HydroOps.SigKey) == sigA && far.Props.GetValueOrDefault(HydroOps.SigKey) == sigB;
            var pumpLk = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Kind == "Pump");
            double pumpLen = pumpLk == null ? 0 : Math.Sqrt(Math.Pow(pumpLk.Pts[^1][0] - pumpLk.Pts[0][0], 2) + Math.Pow(pumpLk.Pts[^1][1] - pumpLk.Pts[0][1], 2));
            EpaDockLink.Prepare(doc, out _, live: true);
            bool again = EpaDockLink.LastCutNote.Length == 0 && EpaDockLink.LastSyncNote.Length == 0 && LayerCurves(db, lay).Count == 2 && HydroOps.Load(db, saveSynced: false).Pipes.Count == 3;
            Check($"㊵ 관 위 펌프(ADDON) — 캐드 선도 그 자리에서 둘로(원래 선 = 앞 · 핸들 그대로 / 새 선 = 뒤) · 펌프 = 원래 선 끝 토막(길이 늘 {gap} · EPANET 벌림 16 안 씀) · 앞 관 50(펌프 길이 안 뺌) + 뒤 150 = 200 · 모양 지문 · 다시 보내도 그대로",
                draw && data && sig && Math.Abs(pumpLen - gap) < 1e-6 && again,
                $"선 {cs.Count}({draw}) · 관 자료 {st.Count}({data}) · 앞 {head?.HydLength:0.###} · 뒤 {far?.HydLength:0.###}(Len {far?.Len?.ToString() ?? "비움"}) · 지문 {sig} · 펌프 {pumpLen:0.###} · 다시 보냄 {again} · {EpaDockLink.LastNote}");

            // 펌프 위에 절점 · 밸브 = 안 넣음(아무것도 안 바뀜)
            string j1 = EpaDockLink.AddOn(doc, $"JUNC 14049.95 14000 0 {pumpLk?.Id}", out bool jk1);
            string j2 = EpaDockLink.AddOn(doc, $"VALVE 14049.95 14000 0 {pumpLk?.Id}", out bool jk2);
            Check("㊵ 펌프 위에 절점 · 밸브는 안 넣음(아무것도 안 바뀜)", !jk1 && !jk2 && j1.Contains("밸브 · 펌프 위") && j2.Contains("밸브 · 펌프 위") && HydroOps.Load(db, saveSynced: false).Pipes.Count == 3 && LayerCurves(db, lay).Count == 2,
                $"«{j1}» · «{j2}»");

            // ⓐ 앞 선 시작을 늘림(14000 → 13980) → 펌프는 앞 선 끝 그대로 · 앞 관 해석 길이 = 앞 선 길이 70(펌프 길이 안 뺌)
            SetVertex(db, hA, 0, 13980, 14000);
            var sa = HydroOps.Load(db).Pipes;
            var ha = sa.FirstOrDefault(r => r.Source == srcA && r.Kind.Length == 0); var pa = sa.FirstOrDefault(r => r.Kind == "Pump"); var fa = sa.FirstOrDefault(r => r.Source == srcB);
            bool okA = ha != null && pa != null && fa != null && At(ha.Pts[0], 13980, 14000) && At(pa.Pts[0], 14050 - gap, 14000) && At(pa.Pts[^1], 14050, 14000)
                && Math.Abs(ha.HydLength - 70) < 1e-6 && Math.Abs(ha.HydLength + fa.HydLength - 220) < 1e-6;
            // ⓑ 뒤 선 끝을 옮김(14200 → 14250) → 뒤 관 = 새 길이 200 · 앞 · 펌프 그대로
            SetVertex(db, hB, 1, 14250, 14000);
            var sb2 = HydroOps.Load(db).Pipes;
            var hb = sb2.FirstOrDefault(r => r.Source == srcA && r.Kind.Length == 0); var pb = sb2.FirstOrDefault(r => r.Kind == "Pump"); var fb = sb2.FirstOrDefault(r => r.Source == srcB);
            bool okB = hb != null && pb != null && fb != null && At(fb.Pts[^1], 14250, 14000) && Math.Abs(fb.HydLength - 200) < 1e-6 && Math.Abs(hb.HydLength - 70) < 1e-6
                && At(pb.Pts[^1], 14050, 14000) && Math.Abs(hb.HydLength + fb.HydLength - 270) < 1e-6;
            // ⓒ 만나는 점(14050)을 두 선 함께 (14060, 14010) 으로 → 펌프가 따라감(끝 = 새 점 · 길이 그대로) · 길이 합 = 두 선 길이
            SetVertex(db, hA, 1, 14060, 14010);
            SetVertex(db, hB, 0, 14060, 14010);
            var sc = HydroOps.Load(db).Pipes;
            string relayNote = HydroOps.TakeSyncNotes();
            var hc = sc.FirstOrDefault(r => r.Source == srcA && r.Kind.Length == 0); var pc = sc.FirstOrDefault(r => r.Kind == "Pump"); var fc = sc.FirstOrDefault(r => r.Source == srcB);
            double lenA = D(Q(13980, 14000), Q(14060, 14010)), lenB = D(Q(14060, 14010), Q(14250, 14000));
            bool okC = hc != null && pc != null && fc != null && At(pc.Pts[^1], 14060, 14010) && Math.Abs(pc.Length - gap) < 1e-6 && At(fc.Pts[0], 14060, 14010) && At(hc.Pts[^1], pc.Pts[0].X, pc.Pts[0].Y)
                && Math.Abs(hc.HydLength - lenA) < 1e-6 && Math.Abs(fc.HydLength - lenB) < 1e-6 && !relayNote.Contains("못 놓음");
            EpaDockLink.Prepare(doc, out _, live: true);
            var lkC = EpaDockLink.Cur!.Links;
            bool netC = lkC.Count(l => l.Kind == "Pipe") == 2 && lkC.Count(l => l.Kind == "Pump") == 1 && EpaDockLink.LastCutNote.Length == 0;
            Check("㊵ 선 고침 — ⓐ 앞 선 시작 늘림 · ⓑ 뒤 선 끝 옮김 · ⓒ 만나는 점을 두 선 함께 옮김 → 펌프가 앞 선 끝을 따라감 · 길이 합 = 두 선 길이(펌프 길이 안 뺌)",
                okA && okB && okC && netC,
                $"ⓐ {okA}(앞 {ha?.HydLength:0.###}) · ⓑ {okB}(뒤 {fb?.HydLength:0.###}) · ⓒ {okC}(앞 {hc?.HydLength:0.###} / {lenA:0.###} · 뒤 {fc?.HydLength:0.###} / {lenB:0.###} · 펌프 {pc?.Length:0.###}) · 관망 {netC} · {relayNote}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205] EPANET 이 관 위에 찍은 절점(ADDON JUNC) — 관을 그 자리에서 둘로(앞 = 이름 그대로 · 뒤 = 새 이름 + 넣은 값 물려받음 · 길이 = 넣은 길이를 자리 비율로) ·
        //   캐드 선도 그 자리에서 둘로 · 이미 절점인 자리(방금 넣은 자리 · 관 끝) · 관에서 먼 곳은 안 넣음(아무것도 안 바뀜)
        Step("㊶ 연동 — 관 위 절점(ADDON JUNC) = 관 · 캐드 선 둘로 · 이름 · 값 · 길이 비율 · 못 넣는 곳", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_절점넣기";
            var plJ = MakePl(db, lay, (15000, 15000), (15200, 15000));
            string hJ = plJ.Handle.ToString(), srcJ = "DWG:" + hJ;
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { plJ }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(15000, 15000), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            string idJ = EpaDockLink.Cur!.Links.Single(l => l.Src == srcJ).Id;
            var pj = HydroOps.Load(db, saveSynced: false);
            pj.Edits.Pipes[idJ] = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit { Length = 400, DiaMm = 300 };      // 수리 길이 400(도면 200) · 관경 300
            HydroOps.Save(db, pj);
            EpaDockLink.Prepare(doc, out _, live: true);
            int nodes0 = EpaDockLink.Cur!.Nodes.Count;
            EpaDockLink.PutAddOn($"JUNC 15050 15000.2 4 {idJ}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var m = EpaDockLink.Cur!;
            var inp = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(m.Inp, enc));
            var cs = LayerCurves(db, lay);
            var c0 = cs.FirstOrDefault(c => c.H == hJ); var c1 = cs.FirstOrDefault(c => c.H != hJ);
            var pipes = m.Links.Where(l => l.Kind == "Pipe").OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var ph = pipes.Count == 2 ? inp.Pipes.GetValueOrDefault(pipes[0].Id) : null; var pf = pipes.Count == 2 ? inp.Pipes.GetValueOrDefault(pipes[1].Id) : null;
            bool split = pipes.Count == 2 && pipes[0].Id == idJ && pipes[1].Id != idJ && m.Nodes.Count == nodes0 + 1 && m.Links.Count == 2
                && ph != null && pf != null && Math.Abs(ph.Length - 100) < 0.01 && Math.Abs(pf.Length - 300) < 0.01 && Math.Abs(ph.Dia - 300) < 1e-6 && Math.Abs(pf.Dia - 300) < 1e-6;
            bool draw = cs.Count == 2 && c0.H != null && c1.H != null && Near2(c0.A, 15000, 15000) && Near2(c0.B, 15050, 15000) && Near2(c1.A, 15050, 15000) && Near2(c1.B, 15200, 15000)
                && pipes.Count == 2 && pipes[0].Handle == hJ && pipes[1].Handle == c1.H;
            Check("㊶ 관 위 절점(ADDON JUNC) — 관 둘(앞 = 이름 그대로 · 뒤 = 새 이름) · 절점 +1 · 길이 = 넣은 길이 400 을 자리 비율로(100 + 300) · 관경 300 물려받음 · 캐드 선도 그 자리에서 둘로",
                split && draw,
                $"관 {pipes.Count}({string.Join(", ", pipes.Select(l => l.Id))}) · 절점 {nodes0} → {m.Nodes.Count} · 길이 {ph?.Length:0.###} + {pf?.Length:0.###} · 관경 {ph?.Dia}/{pf?.Dia} · 선 {cs.Count}({draw}) · {EpaDockLink.LastNote}");
            // 못 넣는 곳 — 아무것도 안 바뀜
            int cnt = HydroOps.Load(db, saveSynced: false).Pipes.Count;
            string r1 = EpaDockLink.AddOn(doc, $"JUNC 15050 15000 0 {(pipes.Count == 2 ? pipes[1].Id : "")}", out bool k1);      // 방금 넣은 절점 자리
            string r2 = EpaDockLink.AddOn(doc, $"JUNC 15000.004 15000 0 {idJ}", out bool k2);                                          // 관 끝(이미 절점) 곁
            string r3 = EpaDockLink.AddOn(doc, "JUNC 15100 15100 0", out bool k3);                                                     // 관에서 멂
            Check("㊶ 이미 절점인 자리 · 관 끝 곁 · 관에서 먼 곳은 절점을 안 넣음(관 자료 · 도면 선 그대로)",
                !k1 && !k2 && !k3 && r1.Contains("이미 절점") && r2.Contains("이미 절점") && r3.Contains("관 위를 찍을 것") && HydroOps.Load(db, saveSynced: false).Pipes.Count == cnt && LayerCurves(db, lay).Count == 2,
                $"«{r1}» · «{r2}» · «{r3}»");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205] EPANET 이 절점을 배수지 · 탱크로(ADDON RES|TANK) — 그 절점 자리에 공급 점 · 다시 보낸 INP 에 그 자리 배수지(절점 아님) · EPANET 에서 고친 수두가 공급 점으로 ·
        //   배수지가 된 절점 · 절점 없는 자리는 안 바꿈 · 탱크 = 바닥 표고(그 절점 표고) · 지름 처음 값
        Step("㊷ 연동 — 절점을 배수지 · 탱크로(ADDON RES · TANK) · 수두 받기", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_배수지바꾸기";
            var l1 = MakePl(db, lay, (15000, 15300), (15100, 15300));
            var l2 = MakePl(db, lay, (15100, 15300), (15200, 15300));
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { l1, l2 }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(15000, 15300), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.SetLinked(true);
            string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Id ?? "";
            string KindAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 1e-6 && Math.Abs(n.Y - y) < 1e-6)?.Kind ?? "";
            string nid = NodeAt(15100, 15300), tid = NodeAt(15200, 15300);
            EpaDockLink.PutAddOn($"RES 15100 15300 0 {nid}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var inp = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            string rid = NodeAt(15100, 15300);
            bool atRes = inp.Coords.TryGetValue(rid, out var rq) && Math.Abs(rq.X - 15100) < 1e-6 && Math.Abs(rq.Y - 15300) < 1e-6;
            bool noJunc = !inp.Junctions.Keys.Any(j => inp.Coords.TryGetValue(j, out var jq) && Math.Abs(jq.X - 15100) < 1e-6 && Math.Abs(jq.Y - 15300) < 1e-6);
            var srcs = HydroOps.Load(db, saveSynced: false).Sources;
            bool res = nid.Length > 0 && KindAt(15100, 15300) == "Reservoir" && inp.Reservoirs.ContainsKey(rid) && atRes && noJunc
                && srcs.Count == 2 && srcs.Any(s => Math.Abs(s.At.X - 15100) < 1e-6 && Math.Abs(s.At.Y - 15300) < 1e-6 && !s.Tank && s.Head == 0);
            Check("㊷ 절점 → 배수지(ADDON RES) — 그 절점 자리에 공급 점(수두 0) · 다시 보낸 INP 에 그 자리 배수지 · 그 자리 절점 없음",
                res, $"절점 {nid} → {KindAt(15100, 15300)} {rid} · INP 배수지 {inp.Reservoirs.ContainsKey(rid)} · 자리 {atRes} · 절점 없음 {noJunc} · 공급 점 {srcs.Count} · {EpaDockLink.LastNote}");
            // EPANET 에서 그 배수지 수두 77.5 → 받기 → 공급 점의 수두
            var outL = new List<string>();
            string sec = "";
            foreach (string raw in File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n'))
            {
                if (raw.StartsWith('[')) sec = raw.Trim().ToUpperInvariant();
                var t = raw.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (sec == "[RESERVOIRS]" && t.Length > 1 && t[0] == rid) { t[1] = "77.5"; outL.Add(string.Join("\t", t)); }
                else if (sec == "[JUNCTIONS]" && t.Length > 1 && t[0] == tid) { t[1] = "33.25"; outL.Add(string.Join("\t", t)); }      // 탱크로 바꿀 절점 표고도 함께 고침
                else outL.Add(raw);
            }
            string ex = EpaDockLink.ExportPath()!;
            File.WriteAllText(ex, string.Join("\r\n", outL), enc);
            EpaDockLink.PutPull(ex);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
            var srcs2 = HydroOps.Load(db, saveSynced: false).Sources;
            EpaDockLink.Prepare(doc, out _, live: true);      // 받은 값으로 다시 보낸 INP 의 그 절점 표고
            var sentT = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            double zT = sentT.Junctions.TryGetValue(tid, out var jt) ? jt.Elev : double.NaN;
            bool head = srcs2.Any(s => Math.Abs(s.At.X - 15100) < 1e-6 && Math.Abs(s.At.Y - 15300) < 1e-6 && Math.Abs(s.Head - 77.5) < 1e-6);
            Check("㊷ EPANET 에서 고친 배수지 수두 77.5 → 받기 → 그 공급 점의 수두 · 절점 표고 33.25 도 받음", head && Math.Abs(zT - 33.25) < 1e-6,
                $"절점 {tid} 표고 {zT:0.###} · 공급 점 {string.Join(", ", srcs2.Select(s => $"{s.Label}({s.At.X:0.###},{s.At.Y:0.###}) {s.Head:0.###}"))} · {EpaDockLink.LastNote}");
            // 못 바꿈: 이미 배수지 · 그 자리에 절점 없음
            string r1 = EpaDockLink.AddOn(doc, $"RES 15100 15300 0 {rid}", out bool k1);
            string r2 = EpaDockLink.AddOn(doc, "RES 15150 15500 0 X999", out bool k2);
            Check("㊷ 이미 배수지인 절점 · 절점 없는 자리는 안 바꿈(공급 점 그대로)", !k1 && !k2 && r1.Contains("Junction") && r2.Contains("절점 없음") && HydroOps.Load(db, saveSynced: false).Sources.Count == 2,
                $"«{r1}» · «{r2}»");
            // 절점 → 탱크: 바닥 표고 = 그 절점 표고(EPANET 에서 고친 33.25) · 지름 · 수위 처음 값
            EpaDockLink.PutAddOn($"TANK 15200 15300 0 {tid}");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockAddOn();
            var srcT = HydroOps.Load(db, saveSynced: false).Sources.FirstOrDefault(s => s.Tank && Math.Abs(s.At.X - 15200) < 1e-6 && Math.Abs(s.At.Y - 15300) < 1e-6);
            bool tank = tid.Length > 0 && srcT != null && srcT.Props.TryGetValue("Elev", out var ev) && Math.Abs(zT - 33.25) < 1e-6 && Math.Abs(double.Parse(ev, System.Globalization.CultureInfo.InvariantCulture) - 33.25) < 1e-6
                && srcT.Props.ContainsKey("Diameter") && KindAt(15200, 15300) == "Tank";
            Check("㊷ 절점 → 탱크(ADDON TANK) — 바닥 표고 = 그 절점 표고(33.25) · 지름 · 수위 처음 값 · 다시 보낸 관망에 탱크", tank,
                $"절점 {tid} → {KindAt(15200, 15300)} · 표고 {(srcT != null && srcT.Props.TryGetValue("Elev", out var ev2) ? ev2 : "없음")} / {zT:0.##} · {EpaDockLink.LastNote}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1205 «연동모드면 무조건 캐드도 — 자동분할 켰으면 캐드도 EPANET도 자동분할되어야 해»] 도킹 연동 중 · 자동 분할 켬:
        //   ⓐ 연동을 켠 뒤 첫 보내기 = 이미 있던 분기 자리(T)에서 도면 선을 자름 · EPANET 이름 · 통째의 관 값(관경 350) · 길이 합 그대로 · «캐드 선 1개를 분기 자리에서 자름»
        //   ⓑ 다시 보내도 안 자름 ⓒ 연동 중 새 PL 끝을 기존 선 가운데에 스냅 → 그 선이 둘로(원래 선 = 앞 · 핸들 그대로) · 관 셋 · 길이 합 · 이름 · 값
        //   ⓓ 가운데끼리 엇갈림(상월 · 하월)은 안 자름 ⓔ 자동 분할 끔 = 안 자르고 «닿았지만 안 이음»
        Step("㊸ 연동 + 자동 분할 = 캐드 선도 분기 자리에서 자름(연동 켬 · 새 PL · 한 번만 · 엇갈림 · 자동 분할 끔)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_자동자르기";
            int Lost() { var s = new EpaMode.State { P = HydroOps.Load(db, saveSynced: false) }; EpaMode.Rebuild(doc, s); return s.Lost.Count; }
            DH.Pipe.Core.Hydro.EpaDockInp.Data Sent() => DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            double LenOf(EpaDockLink.LinkMap l) => Enumerable.Range(0, l.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(l.Pts[k + 1][0] - l.Pts[k][0], 2) + Math.Pow(l.Pts[k + 1][1] - l.Pts[k][1], 2)));
            var l1 = MakePl(db, lay, (16000, 16000), (16200, 16000));
            var t1 = MakePl(db, lay, (16080, 16000), (16080, 15950));
            string h1 = l1.Handle.ToString(), src1 = "DWG:" + h1, ht1 = t1.Handle.ToString();
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { l1, t1 }, 200));
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(16000, 16000), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);      // 연동 전 보내기 — 관망만 나눔(선은 그대로)
            var before = EpaDockLink.Cur!.Links.Where(l => l.Src == src1).OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).Select(l => l.Id).ToList();
            bool notYet = before.Count == 2 && LayerCurves(db, lay).Count == 2;
            // 통째의 관에 넣은 값(관경 350 · 양 끝 = 선의 양 끝) — 분기가 생기기 전에 넣은 값처럼
            var pv = HydroOps.Load(db, saveSynced: false);
            if (before.Count == 2) pv.Edits.Pipes[before[0]] = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit { DiaMm = 350, At = DH.Pipe.Core.Hydro.HydroEdits.AtText((16000, 16000), (16200, 16000)), Src = src1 };
            HydroOps.Save(db, pv);

            // ⓐ 연동을 켠 뒤 첫 보내기(화면에서는 켜는 순간 저절로)
            EpaDockLink.SetLinked(true);
            EpaDockLink.Prepare(doc, out string sumOn, live: true);
            string noteOn = EpaDockLink.LastCutNote;
            var cs = LayerCurves(db, lay);
            var c1 = cs.FirstOrDefault(c => c.H == h1); var c2 = cs.FirstOrDefault(c => c.H != h1 && c.H != ht1);
            string h2 = c2.H ?? "", src2 = "DWG:" + h2;
            var lkOn = EpaDockLink.Cur!.Links.Where(l => l.Src == src1 || l.Src == src2).OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var inpOn = Sent();
            bool cutOn = notYet && noteOn.Contains("캐드 선 1개") && sumOn.Contains("캐드 선 1개") && cs.Count == 3 && c1.H != null && c2.H != null
                && Near2(c1.A, 16000, 16000) && Near2(c1.B, 16080, 16000) && Near2(c2.A, 16080, 16000) && Near2(c2.B, 16200, 16000)
                && lkOn.Count == 2 && lkOn[0].Src == src1 && lkOn[1].Src == src2 && lkOn.Select(l => l.Id).SequenceEqual(before)
                && lkOn.All(l => inpOn.Pipes.TryGetValue(l.Id, out var ip) && Math.Abs(ip.Dia - 350) < 1e-6) && Math.Abs(lkOn.Sum(LenOf) - 200) < 1e-6 && Lost() == 0;
            Check("㊸ ⓐ 연동을 켠 뒤 첫 보내기 — 이미 있던 분기 자리(T)에서 도면 선을 자름(원래 선 = 앞) · EPANET 이름 · 통째의 관 값(관경 350) · 길이 합 200 그대로 · «캐드 선 1개를 분기 자리에서 자름»",
                cutOn, $"전 {string.Join(",", before)} → 뒤 {string.Join(",", lkOn.Select(l => l.Id))} · 선 {cs.Count} · «{noteOn}» · 관경 {string.Join("/", lkOn.Select(l => inpOn.Pipes.TryGetValue(l.Id, out var ip) ? ip.Dia : 0))} · 길이 합 {lkOn.Sum(LenOf):0.###} · 주인 잃은 값 {Lost()}");
            // ⓑ 한 번만 — 다시 보내도 안 자름
            EpaDockLink.Prepare(doc, out _, live: true);
            bool once = EpaDockLink.LastCutNote.Length == 0 && LayerCurves(db, lay).Count == 3 && EpaDockLink.Cur!.Links.Where(l => l.Src == src1 || l.Src == src2).Select(l => l.Id).OrderBy(x => x).SequenceEqual(before.OrderBy(x => x));
            Check("㊸ ⓑ 다시 보내도 같은 자리를 다시 안 자름(Join 도 안 나눔)", once, $"«{EpaDockLink.LastCutNote}» · 선 {LayerCurves(db, lay).Count}");

            // ⓒ 연동 중 새 PL 끝을 뒤 조각 가운데(16150)에 스냅 → 그 선이 둘로 · 관 셋 · 길이 합 200 · 앞 조각 이름 그대로 · 관경 350
            int stored0 = HydroOps.Load(db, saveSynced: false).Pipes.Count;
            MakePl(db, lay, (16150, 16000), (16150, 16050));
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            string noteC = EpaDockLink.LastCutNote;
            var csC = LayerCurves(db, lay);
            var c2b = csC.FirstOrDefault(c => c.H == h2); var c3 = csC.FirstOrDefault(c => c.H != h1 && c.H != h2 && Near2(c.A, 16150, 16000) && Near2(c.B, 16200, 16000));
            string src3 = "DWG:" + (c3.H ?? "");
            var lkC = EpaDockLink.Cur!.Links.Where(l => l.Src == src1 || l.Src == src2 || l.Src == src3).OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var inpC = Sent();
            bool cutC = noteC.Contains("캐드 선 1개") && c2b.H != null && c3.H != null && Near2(c2b.A, 16080, 16000) && Near2(c2b.B, 16150, 16000)
                && lkC.Count == 3 && lkC[0].Id == before[0] && lkC[1].Id == before[1] && lkC[1].Src == src2 && lkC[2].Src == src3
                && lkC.All(l => inpC.Pipes.TryGetValue(l.Id, out var ip) && Math.Abs(ip.Dia - 350) < 1e-6) && Math.Abs(lkC.Sum(LenOf) - 200) < 1e-6
                && HydroOps.Load(db, saveSynced: false).Pipes.Count == stored0 + 2 && Lost() == 0;
            EpaDockLink.Prepare(doc, out _, live: true);
            bool onceC = EpaDockLink.LastCutNote.Length == 0 && LayerCurves(db, lay).Count == csC.Count;
            Check("㊸ ⓒ 연동 중 새 PL 끝을 기존 선 가운데에 스냅 → 도면 선 둘(원래 선 = 앞 · 핸들 그대로) · 관 셋 · 길이 합 200 · 이름 · 관경 350 그대로 · 다시 보내도 안 자름",
                cutC && onceC, $"«{noteC}» · 선 {csC.Count} · 관 {string.Join(", ", lkC.Select(l => $"{l.Id}({LenOf(l):0.###})"))} · 다시 보냄 {onceC}");

            // ⓓ 가운데끼리 엇갈림(상월 · 하월) — 안 자름
            int nC = LayerCurves(db, lay).Count;
            MakePl(db, lay, (16120, 15980), (16120, 16020));
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            var csD = LayerCurves(db, lay);
            var c2d = csD.FirstOrDefault(c => c.H == h2);
            bool cross = EpaDockLink.LastCutNote.Length == 0 && csD.Count == nC + 1 && c2d.H != null && Near2(c2d.A, 16080, 16000) && Near2(c2d.B, 16150, 16000);
            Check("㊸ ⓓ 가운데끼리 엇갈린 PL(상월 · 하월)은 도면 선을 안 자름", cross, $"선 {nC} → {csD.Count} · «{EpaDockLink.LastCutNote}»");

            // ⓔ 자동 분할 끔 — 새 PL 끝이 앞 조각 가운데(16020)에 닿아도 안 자름 · «닿았지만 안 이음» 표시
            var pOff = HydroOps.Load(db, saveSynced: false);
            pOff.AutoJoin = false;
            HydroOps.Save(db, pOff);
            MakePl(db, lay, (16020, 16000), (16020, 15950));
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            var csE = LayerCurves(db, lay);
            var c1e = csE.FirstOrDefault(c => c.H == h1);
            bool off = EpaDockLink.LastCutNote.Length == 0 && csE.Count == csD.Count + 1 && c1e.H != null && Near2(c1e.A, 16000, 16000) && Near2(c1e.B, 16080, 16000)
                && EpaDockLink.WarnTouch.Any(w => Math.Abs(w.X - 16020) < 1e-6 && Math.Abs(w.Y - 16000) < 1e-6);
            Check("㊸ ⓔ 자동 분할 끔 — 관 가운데에 닿은 PL 끝이어도 도면 선을 안 자름 · «닿았지만 안 이음» 표시", off,
                $"선 {csD.Count} → {csE.Count} · 앞 선 {(c1e.H == null ? "없음" : $"{c1e.A.X:0.###} ~ {c1e.B.X:0.###}")} · 닿았지만 안 이음 {EpaDockLink.WarnTouch.Count}");

            // ⓕ 자동 분할 다시 켬 → ⓔ 에서 남긴 T(16020)는 이제 자름 · 닫힌 선(고리 관) 가운데에 닿은 PL 끝 → 닫힌 선은 안 자름(관망만 나눔) · 요약에 «닫힌 선 … 안 자름»
            var pOn = HydroOps.Load(db, saveSynced: false);
            pOn.AutoJoin = true;
            HydroOps.Save(db, pOn);
            ObjectId ring;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline { Layer = lay };
                var sq = new[] { (16300.0, 16300.0), (16400.0, 16300.0), (16400.0, 16400.0), (16300.0, 16400.0) };
                for (int k = 0; k < sq.Length; k++) pl.AddVertexAt(k, new Point2d(sq[k].Item1, sq[k].Item2), 0, 0, 0);
                pl.Closed = true;
                ring = ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                tr.Commit();
            }
            string hRing = ring.Handle.ToString();
            MakePl(db, lay, (16350, 16300), (16350, 16250));
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            string noteF = EpaDockLink.LastCutNote;
            EpaDockLink.Prepare(doc, out string sumF, live: true);
            var csF = LayerCurves(db, lay);
            var ringF = csF.FirstOrDefault(c => c.H == hRing);
            var c1f = csF.FirstOrDefault(c => c.H == h1);
            bool closed = noteF.Contains("캐드 선 1개") && EpaDockLink.LastCutNote.Length == 0 && csF.Count == csE.Count + 3 && ringF.H != null && Math.Abs(ringF.Len - 400) < 1e-6
                && c1f.H != null && Near2(c1f.A, 16000, 16000) && Near2(c1f.B, 16020, 16000) && csF.Any(c => Near2(c.A, 16020, 16000) && Near2(c.B, 16080, 16000))
                && sumF.Contains("닫힌 선 · 2D · 3D 폴리선 1개는 분기 자리에서 캐드 선을 안 자름");
            Check("㊸ ⓕ 자동 분할 다시 켬 — ⓔ 에서 남긴 T(16020)는 자름 · 닫힌 선(고리 관)은 안 자름(한 줄 · 둘레 400 그대로) · 요약에 «닫힌 선 … 안 자름(관망만 나눔)»", closed,
                $"선 {csE.Count} → {csF.Count} · 앞 선 {(c1f.H == null ? "없음" : $"{c1f.A.X:0.###} ~ {c1f.B.X:0.###}")} · 고리 {(ringF.H == null ? "없음" : $"{ringF.Len:0.###}")} · «{noteF}» · {sumF}");

            // ⓖ 되돌리기 뒤 첫 보내기는 안 자름(자르기를 되돌린 것을 곧바로 다시 자르면 UNDO 가 앞 명령까지 못 감) — 그다음 보내기에서 자름
            //   (UNDO 명령 자체는 화면 없는 시험 명령 안에서 못 부름 → 되돌리기 명령의 시작 · 끝 사건(BeforeUndo · AfterUndo)과 그사이 관 자료가 바뀐 것만 흉내)
            MakePl(db, lay, (16050, 16000), (16050, 15950));
            EpaDockLink.BeforeUndo(doc, "U");
            PipeStore.SetText(db, HydroOps.Key, PipeStore.GetText(db, HydroOps.Key) + " ");      // 되돌리기가 관 자료를 바꾼 셈(검토 1205 N1 — 바꾼 되돌리기만 다시 보냄)
            EpaDockLink.AfterUndo(doc, "U");
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            string noteG1 = EpaDockLink.LastCutNote; int nG1 = LayerCurves(db, lay).Count;
            EpaDockLink.Prepare(doc, out _, live: true);
            string noteG2 = EpaDockLink.LastCutNote; int nG2 = LayerCurves(db, lay).Count;
            bool undo = noteG1.Length == 0 && nG1 == csF.Count + 1 && noteG2.Contains("캐드 선 1개") && nG2 == nG1 + 1;
            Check("㊸ ⓖ 되돌리기(U) 뒤 첫 보내기는 분기 자리 캐드 선을 안 자름 · 그다음 보내기에서 자름", undo,
                $"되돌리기 뒤 «{noteG1}» · 선 {csF.Count} → {nG1} / 다음 «{noteG2}» · 선 {nG2}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1211 «캐드에서 작도해서 분할해도 관로가 끊어지지 않아» → «도면 선과 같은 규칙으로»] SHP 로 불러온 관(도면 선이 아님)도
        //   그린 선의 끝이 가운데에 닿으면 관 자료를 그 자리에서 나눈다 — EPANET 이름 그대로 · 길이 합 그대로 · 다시 보내도 한 번만
        Step("㊸-2 연동 + 자동 분할 = SHP 관도 분기 자리에서 관 자료를 나눔", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            string lay = "DHP시험_SHP자르기";
            var tmp = MakePl(db, lay, (17000, 17000), (17200, 17000));
            var tee = MakePl(db, lay, (17080, 17000), (17080, 16950));
            var p = new HydroProject { IncludeRoutes = false };
            var made = HydroOps.FromEntities(db, new[] { tmp, tee }, 200);
            var shp = made.First(q => q.Source == "DWG:" + tmp.Handle);
            shp.Source = "SHP:1"; shp.Layer = "SAA004시험";      // SHP 에서 온 관처럼(도면 선 없음)
            p.Pipes.AddRange(made);
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(17000, 17000), Head = 60 });
            using (var tr = db.TransactionManager.StartTransaction()) { tr.GetObject(tmp, OpenMode.ForWrite).Erase(); tr.Commit(); }
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);      // 연동 전 — 관망만 나눔
            var before = EpaDockLink.Cur!.Links.Where(l => l.Src == "SHP:1").Select(l => l.Id).OrderBy(x => x).ToList();
            int rec0 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "SHP:1");
            // 모형 그림(작성기가 그리는 것처럼 — SHP 관 한 줄 = 선 하나)
            HydroOps.Draw(doc, HydroOps.Load(db, saveSynced: false).ToRaw(), null, null, null, null, 1000);
            int drawn0 = LayerCurves(db, "DHP-관망-관").Count;
            EpaDockLink.SetLinked(true);
            EpaDockLink.Prepare(doc, out _, live: true);
            string note = EpaDockLink.LastCutNote;
            var recs = HydroOps.Load(db, saveSynced: false).Pipes.Where(q => q.Source == "SHP:1").OrderBy(q => Math.Min(q.Pts[0].X, q.Pts[^1].X)).ToList();
            var after = EpaDockLink.Cur!.Links.Where(l => l.Src == "SHP:1").Select(l => l.Id).OrderBy(x => x).ToList();
            double sum = recs.Sum(q => Enumerable.Range(0, q.Pts.Count - 1).Sum(k => Math.Sqrt(Math.Pow(q.Pts[k + 1].X - q.Pts[k].X, 2) + Math.Pow(q.Pts[k + 1].Y - q.Pts[k].Y, 2))));
            bool ok = before.Count == 2 && rec0 == 1 && note.Contains("SHP 관 1개") && recs.Count == 2
                && Math.Abs(Math.Max(recs[0].Pts[0].X, recs[0].Pts[^1].X) - 17080) < 1e-6 && Math.Abs(Math.Min(recs[1].Pts[0].X, recs[1].Pts[^1].X) - 17080) < 1e-6
                && after.SequenceEqual(before) && Math.Abs(sum - 200) < 1e-6;
            Check("㊸-2 ⓐ 연동을 켠 뒤 보내기 — SHP 관 한 줄이 분기 자리(17080)에서 두 줄로 · EPANET 이름 그대로 · 길이 합 200", ok,
                $"«{note}» · 관 자료 {rec0} → {recs.Count} · 이름 {string.Join(",", before)} → {string.Join(",", after)} · 길이 합 {sum:0.###}");
            var drawn = LayerCurves(db, "DHP-관망-관").OrderBy(c => Math.Min(c.A.X, c.B.X)).ToList();
            bool lines = drawn0 == 1 && drawn.Count == 2 && Math.Abs(Math.Max(drawn[0].A.X, drawn[0].B.X) - 17080) < 1e-6 && Math.Abs(Math.Min(drawn[1].A.X, drawn[1].B.X) - 17080) < 1e-6;
            Check("㊸-2 ⓒ 모형의 관 선도 보낸 관망대로 둘로(17080 에서 나뉨)", lines, $"선 {drawn0} → {drawn.Count} · " + string.Join(" / ", drawn.Select(c => $"({c.A.X:0},{c.A.Y:0})-({c.B.X:0},{c.B.Y:0})")) + " · 훑음 " + HydroOps.LastModelScan);
            EpaDockLink.Prepare(doc, out _, live: true);
            Check("㊸-2 ⓓ 다시 보내도 모형 선 수 그대로", LayerCurves(db, "DHP-관망-관").Count == 2, $"선 {LayerCurves(db, "DHP-관망-관").Count}");
            int rec2 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "SHP:1");
            Check("㊸-2 ⓑ 다시 보내도 같은 자리를 다시 안 나눔", EpaDockLink.LastCutNote.Length == 0 && rec2 == 2, $"«{EpaDockLink.LastCutNote}» · 관 자료 {rec2}");
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[검토 1205 — 분기 자리 캐드 선 자르기 손질]
        //   ⓐ 잠긴 레이어의 선은 그 선만 안 자르고(알림) 나머지는 자름(보통 3 — 전: 쓰기로 열다 예외 → 모든 자르기가 함께 안 됨)
        //   ⓑ 통째의 관에 넣은 길이 400 = 나뉜 토막에 자리 비율로 100 + 300(보통 5 — 전: 말없이 지움) ⓒ 선 끝 0.05 m 곁의 분기는 캐드 선을 안 자름(낮음 — 짧은 토막 막기)
        //   ⓓ 자동 보정(엇갈림)이 나눈 토막 끝 · 자동 보정(벌어짐)이 관 자료의 끝만 옮긴 자리는 자르지 않음(열린 물음)
        //   ⓔ 되돌리기 뒤 관 자료에서 빠진 새 선을 다음 보내기에서 다시 넣음(보통 1 — 전: 영영 빠짐)
        //   ⓖ 길이 칸(연장) 합 = 원래 값(v0.70 검토 보통 1 — 전: 새 선에 통째로 복사) ⓗ 캐드 선을 못 자른 자리는 관 자료도 안 나눔(v0.70 검토 낮음 L4)
        //   ⓔ' 되돌리기가 관 자료 · 관망 선을 실제로 바꿨을 때만 다시 보냄(v0.70 재검토 N1 — 다시 보낸 것만 되돌린 U · 상관없는 U · OD 만 되돌아간 U 는 안 보냄)
        //   ⓘ 자동 보정으로 나뉜 선의 한 토막 값 → 자른 뒤 다른 토막 그대로(v0.70 재검토 N2)
        Step("㊹ 연동 분기 자리 자르기 — 잠긴 레이어 · 넣은 길이 비율 · 짧은 토막 · 자동 보정 자리 · 되돌리기 뒤 새 선 · 되돌리기 판단 · 길이 칸 · 못 자른 자리 · 토막 값(검토 1205)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_자르기검토", layLock = "DHP시험_자르기검토_잠금";
            int Lost() { var s = new EpaMode.State { P = HydroOps.Load(db, saveSynced: false) }; EpaMode.Rebuild(doc, s); return s.Lost.Count; }
            var m1 = MakePl(db, lay, (17000, 17000), (17200, 17000));
            var s1 = MakePl(db, lay, (17050, 17000), (17050, 16950));          // M1 의 50 m 자리 T
            var k1 = MakePl(db, layLock, (17000, 17100), (17200, 17100));
            var s2 = MakePl(db, lay, (17100, 17100), (17100, 17150));         // 잠긴 레이어 선 K 의 가운데 T
            var x1 = MakePl(db, lay, (17000, 17300), (17200, 17300));
            var x2 = MakePl(db, lay, (17100, 17250), (17100, 17350));         // X1 · X2 가운데끼리 엇갈림(자동 보정이 둘 다 나눈 셈)
            var g1 = MakePl(db, lay, (17000, 17500), (17200, 17500));
            var g2 = MakePl(db, lay, (17100, 17502), (17100, 17550));         // 도면 끝은 2 m 떨어짐 — 자동 보정(벌어짐)이 관 자료의 끝만 G1 위로 옮긴 셈
            var m3 = MakePl(db, lay, (17000, 17900), (17200, 17900));
            var s3 = MakePl(db, lay, (17199.95, 17900), (17199.95, 17950));  // M3 끝에서 0.05 m 곁의 T
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                ((LayerTableRecord)tr.GetObject(lt[layLock], OpenMode.ForWrite)).IsLocked = true;
                tr.Commit();
            }
            string S(ObjectId id) => "DWG:" + id.Handle.ToString();
            var p = new HydroProject { IncludeRoutes = false };
            // ⓖ M1 의 길이 칸 «연장» 200 — 객체 자료(OD — 지도 부품이 있는 캐드에서만 · 화면 없는 시험은 없어 엔진 시험이 같은 함수 PipeWords.SplitLens 를 잼) · 관 자료 «DBF:연장»
            bool od = !PipeLog.Headless && !EpaOd.Unavailable;
            if (od) MapOd.Write(db, "DHP시험_길이", new[] { "연장" }, new[] { (m1, new[] { "200" }) });
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { m1, s1, k1, s2, g1, m3, s3 }, 200));
            foreach (var q in p.Pipes.Where(q => q.Source == S(m1))) q.Props["DBF:연장"] = "200";
            // 자동 보정한 셈: X1 · X2 를 엇갈린 자리(17100, 17300)에서 둘씩 · G2 의 관 자료 끝을 G1 위(17100, 17500)로
            foreach (var (id, a, m, b) in new[] { (x1, Q(17000, 17300), Q(17100, 17300), Q(17200, 17300)), (x2, Q(17100, 17250), Q(17100, 17300), Q(17100, 17350)) })
            {
                var r = HydroOps.FromEntities(db, new[] { id }, 200)[0];
                p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { a, m }, DiaMm = r.DiaMm, Rough = r.Rough, Source = r.Source, Label = r.Label, Layer = r.Layer, Props = new(r.Props) });
                p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { m, b }, DiaMm = r.DiaMm, Rough = r.Rough, Source = r.Source, Label = r.Label, Layer = r.Layer, Props = new(r.Props) });
            }
            var rg2 = HydroOps.FromEntities(db, new[] { g2 }, 200)[0];
            rg2.Pts[0] = Q(17100, 17500);
            p.Pipes.Add(rg2);
            foreach (double y in new[] { 17000.0, 17100, 17300, 17500, 17900 }) p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(17000, y), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _, live: true);      // 연동 전 보내기 — 이름만
            string m1Id = EpaDockLink.Cur!.Links.First(l => l.Src == S(m1) && l.Pts.Any(q => Math.Abs(q[0] - 17000) < 1e-6)).Id;
            var pv = HydroOps.Load(db, saveSynced: false);
            pv.Edits.Pipes[m1Id] = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit { DiaMm = 300, Length = 400, At = DH.Pipe.Core.Hydro.HydroEdits.AtText((17000, 17000), (17200, 17000)), Src = S(m1) };
            HydroOps.Save(db, pv);

            EpaDockLink.SetLinked(true);
            EpaDockLink.Prepare(doc, out string sum, live: true);
            string note = EpaDockLink.LastCutNote;
            var cs = LayerCurves(db, lay);
            var ks = LayerCurves(db, layLock);
            var inp = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            bool Has(double ax, double ay, double bx, double by) => cs.Any(c => Near2(c.A, ax, ay) && Near2(c.B, bx, by));
            // ⓐ M1 은 자르고(한 곳) 잠긴 레이어의 K 는 그대로(한 줄) · 관망은 K 도 나눔(관 둘)
            bool lockOk = note.Contains("캐드 선 1개") && Has(17000, 17000, 17050, 17000) && Has(17050, 17000, 17200, 17000)
                && ks.Count == 1 && Near2(ks[0].A, 17000, 17100) && Near2(ks[0].B, 17200, 17100)
                && EpaDockLink.Cur!.Links.Count(l => l.Src == S(k1)) == 2 && sum.Contains("잠긴 레이어의 선 1개는 분기 자리에서 캐드 선을 안 자름");
            Check("㊹ ⓐ 잠긴 레이어의 선만 안 자름(그 선 그대로 · 관망은 나눔 · 요약에 «잠긴 레이어의 선 1개 … 안 자름») · 다른 선은 자름", lockOk,
                $"«{note}» · 잠긴 선 {ks.Count}({string.Join(" ", ks.Select(c => $"{c.A.X:0.##}~{c.B.X:0.##}"))}) · K 관 {EpaDockLink.Cur!.Links.Count(l => l.Src == S(k1))} · {sum}");
            // ⓑ 넣은 길이 400 → 앞 토막 100 + 뒤 토막 300(자리 비율 50 : 150) · 관경 300 둘 다 · 주인 잃은 값 없음
            var mLinks = EpaDockLink.Cur!.Links.Where(l => l.Pts.All(q => Math.Abs(q[1] - 17000) < 1e-6) && l.Pts.All(q => q[0] >= 17000 - 1e-6 && q[0] <= 17200 + 1e-6))
                .OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var mPipes = mLinks.Select(l => inp.Pipes.TryGetValue(l.Id, out var ip) ? ip : null).ToList();
            int lost = Lost();
            bool lenOk = mLinks.Count == 2 && mPipes.All(ip => ip != null && Math.Abs(ip.Dia - 300) < 1e-6)
                && Math.Abs(mPipes[0]!.Length - 100) < 1e-6 && Math.Abs(mPipes[1]!.Length - 300) < 1e-6 && lost == 0;
            Check("㊹ ⓑ 통째의 관에 넣은 길이 400 = 나뉜 토막에 자리 비율로 100 + 300(관경 300 둘 다 · 주인 잃은 값 없음)", lenOk,
                $"{string.Join(" · ", mLinks.Select((l, i) => $"{l.Id} 길이 {mPipes[i]?.Length:0.###} 관경 {mPipes[i]?.Dia:0.###}"))} · 주인 잃은 값 {lost}");
            // ⓖ 길이 칸 합 = 원래 값 — M1(200)을 50 자리에서 자름 → 원래 선 50 + 새 선 150(전: 새 선에 통째로 200 → 합 400)
            var rearM1 = cs.FirstOrDefault(c => c.H != m1.Handle.ToString() && Near2(c.A, 17050, 17000) && Near2(c.B, 17200, 17000));
            var savedG = HydroOps.Load(db, saveSynced: false);
            static decimal Num(string? v) => decimal.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal x) ? x : -1;
            decimal Dbf(string src) => savedG.Pipes.Where(q => q.Source == src).Sum(q => q.Props.TryGetValue("DBF:연장", out string? v) ? Num(v) : 0);
            decimal dA = Dbf(S(m1)), dB = rearM1.H != null ? Dbf("DWG:" + rearM1.H) : -1;
            bool odOk = true;
            string odTxt = "화면 없는 시험 — 객체 자료(OD) 없음(엔진 시험이 같은 함수를 잼)";
            if (od)
            {
                decimal oA = Num(MapOd.Read(m1).GetValueOrDefault("연장")), oB = rearM1.H != null ? Num(MapOd.Read(CivilUtil.FromHandle(db, rearM1.H)).GetValueOrDefault("연장")) : -1;
                odOk = oA == 50 && oB == 150;
                odTxt = $"객체 자료(OD) {oA} + {oB}";
            }
            Check("㊹ ⓖ 길이 칸(연장 200) 합 = 원래 값 — 관 자료 «DBF:» 50 + 150 · 객체 자료(OD)도 같음(전: 새 선에 통째로 복사 → 합 400)", dA == 50 && dB == 150 && odOk,
                $"관 자료 {dA} + {dB} · {odTxt}");
            // ⓒ 선 끝 0.05 m 곁의 T — M3 는 안 자름 · 요약에 알림
            bool nearOk = cs.Count(c => c.H == m3.Handle.ToString()) == 1 && Has(17000, 17900, 17200, 17900) && sum.Contains("짧은 토막 막기");
            Check("㊹ ⓒ 선 끝에서 FixedGap(0.1 m) 안의 분기는 캐드 선을 안 자름(짧은 토막 막기 · 요약에 알림)", nearOk, sum);
            // ⓓ 엇갈림 · 벌어짐 자동 보정 자리 — X1 · X2 · G1 은 그대로
            bool fixOk = Has(17000, 17300, 17200, 17300) && Has(17100, 17250, 17100, 17350) && Has(17000, 17500, 17200, 17500)
                && !cs.Any(c => Near2(c.A, 17100, 17300) || Near2(c.B, 17100, 17300) || Near2(c.A, 17100, 17500) || Near2(c.B, 17100, 17500));
            Check("㊹ ⓓ 자동 보정이 엇갈림에서 나눈 토막 끝 · 관 자료의 끝만 옮긴 자리(도면 끝은 안 닿음)는 도면 선을 안 자름", fixOk,
                string.Join(" ", cs.Where(c => c.A.Y >= 17250 && c.A.Y <= 17550).Select(c => $"({c.A.X:0.##},{c.A.Y:0.##})-({c.B.X:0.##},{c.B.Y:0.##})")));
            // ⓔ 연동 중 새 선 → 관으로 넣음 → (되돌리기로 관 자료에서만 빠진 셈) → 되돌리기 뒤 다음 보내기에서 다시 넣음
            //   되돌리기 = 시작 · 끝 사건(BeforeUndo · AfterUndo)과 그사이 도면 · 관 자료가 바뀐 것을 흉내(UNDO 명령은 화면 없는 시험 명령 안에서 못 부름)
            var nl = MakePl(db, lay, (17000, 17700), (17100, 17700));
            string dataBefore = PipeStore.GetText(db, HydroOps.Key);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            bool inFirst = HydroOps.Load(db, saveSynced: false).Pipes.Any(q => q.Source == S(nl));
            EpaDockLink.BeforeUndo(doc, "U");
            PipeStore.SetText(db, HydroOps.Key, dataBefore);      // U = 새 선만 받은 보내기를 되돌림(관 자료만 옛 글 · 선은 남음)
            EpaDockLink.AfterUndo(doc, "U");
            bool q1 = EpaDockLink.Dirty;      // Q1 — 관 자료가 바뀜 → 다시 보냄
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            bool back = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == S(nl)) == 1;
            Check("㊹ ⓔ 되돌리기로 관 자료에서 빠진 새 선 = 되돌리기 뒤 다시 보내고(Q1) 그 보내기에서 다시 넣음", inFirst && q1 && back, $"처음 넣음 {inFirst} · 다시 보냄 {q1} · 다시 넣음 {back}");
            // ⓔ' ★[검토 1205 N1 · N10 · Q-b] 다시 보낸 것만 되돌린 U(관 자료 = 그 보내기의 출발 글 · OD 가 되돌아가며 지켜보는 선이 «고쳐짐» — 모양은 그대로) → 또 안 보냄
            EpaDockLink.BeforeUndo(doc, "U");
            PipeStore.SetText(db, HydroOps.Key, dataBefore);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                ((Entity)tr.GetObject(m1, OpenMode.ForWrite)).ColorIndex = 3;      // 모양 · 레이어는 그대로 고침(OD 가 되돌아간 셈)
                tr.Commit();
            }
            EpaDockLink.AfterUndo(doc, "U");
            bool loopCut = !EpaDockLink.Dirty;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();      // (사람이 고친 다음 보내기) 새 선은 한 번만(두 번 넣지 않음)
            bool once = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == S(nl)) == 1;
            // 상관없는 U(관 자료 · 선 그대로) → 안 보냄(전: U 마다 다시 보내 U 를 두 번 눌러야 했고 REDO 가 안 됐다)
            EpaDockLink.BeforeUndo(doc, "U");
            EpaDockLink.AfterUndo(doc, "U");
            bool quiet = !EpaDockLink.Dirty;
            // 지켜보는 선의 모양을 되돌린 U → 보냄(그 보내기는 분기 자리 캐드 선을 안 자름)
            EpaDockLink.BeforeUndo(doc, "U");
            using (var tr = db.TransactionManager.StartTransaction())
            {
                ((Autodesk.AutoCAD.DatabaseServices.Polyline)tr.GetObject(nl, OpenMode.ForWrite)).SetPointAt(1, new Point2d(17080, 17700));
                tr.Commit();
            }
            EpaDockLink.AfterUndo(doc, "U");
            bool shapeU = EpaDockLink.Dirty;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();      // 되돌리기 뒤 첫 보내기(안 자름)를 써 버림 — 아래 ⓕ 는 자르는 보내기
            Check("㊹ ⓔ' 되돌리기가 바꿨을 때만 다시 보냄 — 다시 보낸 것만 되돌린 U(OD 만 되돌아감) · 상관없는 U 는 안 보냄 · 선 모양을 되돌린 U 는 보냄 · 새 선은 한 번만(검토 1205 N1)",
                loopCut && quiet && shapeU && once, $"다시 보낸 것만 되돌림 → 안 보냄 {loopCut} · 상관없는 U → 안 보냄 {quiet} · 모양 되돌림 → 보냄 {shapeU} · 한 번만 {once}");
            // ⓕ 자른 바로 뒤 보내기가 실패해도(관망 만들기 전 예외 흉내) 잘린 도면 선과 관 자료가 맞음 — 자른 곳에서 곧바로 저장(보통 2 · 전: 반쪽만 바뀐 채 남음)
            var m5 = MakePl(db, lay, (17000, 18100), (17200, 18100));
            MakePl(db, lay, (17080, 18100), (17080, 18150));
            EpaDockLink.TakeNewLines(doc);
            EpaDockLink.AfterCutForTest = () => throw new InvalidOperationException("시험 — 자른 뒤 실패");
            string err = "";
            try { EpaDockLink.Prepare(doc, out _, live: true); }
            catch (System.Exception ex) { err = ex.Message; }
            finally { EpaDockLink.AfterCutForTest = null; }
            var cs5 = LayerCurves(db, lay);
            var front5 = cs5.FirstOrDefault(c => c.H == m5.Handle.ToString());
            var rear5 = cs5.FirstOrDefault(c => c.H != m5.Handle.ToString() && Near2(c.A, 17080, 18100) && Near2(c.B, 17200, 18100));
            var saved = HydroOps.Load(db, saveSynced: false);
            bool half = err.Contains("자른 뒤 실패") && front5.H != null && Near2(front5.B, 17080, 18100) && rear5.H != null
                && saved.Pipes.Any(q => q.Source == "DWG:" + rear5.H) && saved.Pipes.Where(q => q.Source == S(m5)).All(q => q.Pts.All(pt => pt.X <= 17080 + 1e-6));
            Check("㊹ ⓕ 자른 바로 뒤 보내기가 실패해도 잘린 도면 선과 관 자료가 맞음(자른 곳에서 곧바로 저장)", half,
                $"«{err}» · 앞 선 {(front5.H == null ? "없음" : $"{front5.A.X:0.##}~{front5.B.X:0.##}")} · 뒤 선 {rear5.H ?? "없음"} · 관 자료 뒤 선 {(rear5.H != null && saved.Pipes.Any(q => q.Source == "DWG:" + rear5.H))}");
            // ⓗ 캐드 선을 못 자른 자리 — M7 의 관 자료 끝만 4 cm 옮김(분기 자리가 도면 선에서 2 cm · 오차범위 밖 → 자르기 실패)
            //   → 관 자료도 안 나눔(관 하나 그대로 · 관망만 나눔) · 그 가지를 지우면 관 하나로(전: 관 자료는 나뉜 채 저장 → 관 둘 · 절점 하나가 영구히)
            var m7 = MakePl(db, lay, (17000, 18300), (17200, 18300));
            var b7 = MakePl(db, lay, (17100, 18300.02), (17100, 18350));
            var p7 = HydroOps.Load(db, saveSynced: false);
            var r7 = HydroOps.FromEntities(db, new[] { m7 }, 200)[0];
            r7.Pts[^1] = Q(17200, 18300.04);
            p7.Pipes.Add(r7);
            p7.Pipes.AddRange(HydroOps.FromEntities(db, new[] { b7 }, 200));
            p7.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(17000, 18300), Head = 60 });
            HydroOps.Save(db, p7);
            EpaDockLink.Prepare(doc, out string sum7, live: true);
            int pieces7 = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == S(m7));
            int links7 = EpaDockLink.Cur!.Links.Count(l => l.Src == S(m7));
            var cs7 = LayerCurves(db, lay).Where(c => c.H == m7.Handle.ToString()).ToList();
            bool uncut7 = cs7.Count == 1 && Near2(cs7[0].A, 17000, 18300) && Near2(cs7[0].B, 17200, 18300);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                tr.GetObject(b7, OpenMode.ForWrite).Erase();
                tr.Commit();
            }
            EpaDockLink.Prepare(doc, out _, live: true);
            int links7b = EpaDockLink.Cur!.Links.Count(l => l.Src == S(m7));
            Check("㊹ ⓗ 캐드 선을 못 자른 분기 자리는 관 자료도 안 나눔(관 하나 · 관망만 나눔) · 그 가지를 지우면 관 하나로", pieces7 == 1 && links7 == 2 && uncut7 && links7b == 1,
                $"관 자료 토막 {pieces7} · 관망 관 {links7} → 가지 지운 뒤 {links7b} · 도면 선 {(uncut7 ? "그대로" : "바뀜")} · {sum7}");
            // ⓘ ★[검토 1205 N2] 자동 보정이 나눈 선(N9 — 관 자료 A [17000~17100] · B [17100~17200])의 A 에만 관경 300 → A 가운데 가지에서 자르면
            //   A 의 두 토막만 300 · B 는 제 값 200 그대로(전: 값이 없는 형제 토막에 모두 복사 — B 도 300)
            var n9 = MakePl(db, lay, (17000, 18500), (17200, 18500));
            var p9 = HydroOps.Load(db, saveSynced: false);
            var r9 = HydroOps.FromEntities(db, new[] { n9 }, 200)[0];
            foreach (var (a, b) in new[] { (Q(17000, 18500), Q(17100, 18500)), (Q(17100, 18500), Q(17200, 18500)) })
                p9.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { a, b }, DiaMm = r9.DiaMm, Rough = r9.Rough, Source = r9.Source, Label = r9.Label, Layer = r9.Layer, Props = new(r9.Props) });
            p9.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(17000, 18500), Head = 60 });
            HydroOps.Save(db, p9);
            EpaDockLink.Prepare(doc, out _, live: true);      // 이름
            string a9 = EpaDockLink.Cur!.Links.First(l => l.Src == S(n9) && l.Pts.Any(q => Math.Abs(q[0] - 17000) < 1e-6 && Math.Abs(q[1] - 18500) < 1e-6)).Id;
            var pe9 = HydroOps.Load(db, saveSynced: false);
            pe9.Edits.Pipes[a9] = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit { DiaMm = 300, At = DH.Pipe.Core.Hydro.HydroEdits.AtText((17000, 18500), (17100, 18500)), Src = S(n9) };
            HydroOps.Save(db, pe9);
            MakePl(db, lay, (17050, 18500), (17050, 18550));      // A 의 가운데에 가지
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            string note9 = EpaDockLink.LastCutNote;
            var inp9 = DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            var l9 = EpaDockLink.Cur!.Links.Where(l => l.Pts.All(q => Math.Abs(q[1] - 18500) < 1e-6)).OrderBy(l => Math.Min(l.Pts[0][0], l.Pts[^1][0])).ToList();
            var d9 = l9.Select(l => inp9.Pipes.TryGetValue(l.Id, out var ip) ? ip.Dia : -1).ToList();
            bool own9 = note9.Contains("캐드 선 1개") && l9.Count == 3 && Math.Abs(d9[0] - 300) < 1e-6 && Math.Abs(d9[1] - 300) < 1e-6 && Math.Abs(d9[2] - 200) < 1e-6;
            Check("㊹ ⓘ 자동 보정으로 나뉜 선의 한 토막 값(관경 300) → 그 토막을 자른 뒤 그 두 토막만 300 · 다른 토막은 제 값 그대로(검토 1205 N2)", own9,
                $"«{note9}» · " + string.Join(" · ", l9.Select((l, i) => $"{l.Id} 관경 {d9[i]:0.###}")));
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                ((LayerTableRecord)tr.GetObject(lt[layLock], OpenMode.ForWrite)).IsLocked = false;
                tr.Commit();
            }
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1206 «EPANET에서 노드를 움직이거나 하는게 안되» · «EPANET의 원래기능은 다되어야해» · «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정»]
        //   EPANET 에서 고친 것을 캐드에(양방향 연동) — 화면 없는 Civil 에는 EPANET 이 없으니 보낸 INP 를 EPANET 에서 고친 것처럼 고쳐 넣는다(EXPORTED → DHEPADOCKPULL).
        //   ⓐ 옮긴 절점(선 끝 · 선 가운데 분기 자리 · 선(LINE) 끝) ⓑ 꺾인 점(한 선에 관 둘 · 선(LINE) → 폴리선) ⓒ 더한 관 ⓓ 더한 펌프 · 밸브 ⓔ 지운 관 · 토막 · 절점 · 펌프 · 밸브
        //   ⓕ 빈 자리의 절점 · 배수지 · 탱크(다시 보내도 남음 · 나중에 관을 이으면 그 관의 끝) ⓖ 이름 바꾸기 ⓗ 끝 절점 바꾸기 ·
        //   왕복(받은 EPANET 관망 = 곧이어 다시 보낸 관망 — 이름 · 끝 · 자리 · 꺾인 점 · 값) · 받기를 되돌리면(U) EPANET 도 캐드대로 · OD 기준 사본(검토 1205 F1)
        Step("㊺ 양방향 연동 — EPANET 에서 고친 모양 · 이름 · 값을 캐드에(JACK 1206)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            static bool Near((double X, double Y) a, double x, double y) => Math.Abs(a.X - x) < 0.02 && Math.Abs(a.Y - y) < 0.02;
            var enc = DH.Pipe.Core.Hydro.HydroRunner.InpEncoding();
            string lay = "DHP시험_양방향";
            var mId = MakePl(db, lay, (20000, 20000), (20300, 20000));
            var bId = MakePl(db, lay, (20100, 20000), (20100, 20100));                       // M 가운데의 분기
            var dId = MakePl(db, lay, (20300, 20100), (20400, 20100), (20400, 20200));
            var d2Id = MakePl(db, lay, (20000, 20300), (20300, 20300));                      // 한 선에 관 둘(자동 보정이 나눈 셈)
            ObjectId cId;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var ln = new Line(new Point3d(20300, 20000, 0), new Point3d(20300, 20100, 0)) { Layer = lay };
                ms.AppendEntity(ln); tr.AddNewlyCreatedDBObject(ln, true);
                cId = ln.ObjectId;
                tr.Commit();
            }
            string hM = mId.Handle.ToString(), hB = bId.Handle.ToString(), hC = cId.Handle.ToString(), hD2 = d2Id.Handle.ToString();
            var p = new HydroProject { IncludeRoutes = false };
            p.Pipes.AddRange(HydroOps.FromEntities(db, new[] { mId, bId, cId, dId }, 200));
            var r2 = HydroOps.FromEntities(db, new[] { d2Id }, 200)[0];
            foreach (var (a, b2) in new[] { (Q(20000, 20300), Q(20150, 20300)), (Q(20150, 20300), Q(20300, 20300)) })
                p.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { a, b2 }, DiaMm = r2.DiaMm, Rough = r2.Rough, Source = r2.Source, Label = r2.Label, Layer = r2.Layer, Props = new(r2.Props) });
            p.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(20000, 20000), Head = 60 });
            HydroOps.Save(db, p);
            EpaDockLink.Prepare(doc, out _);
            EpaDockLink.SetLinked(true);
            EpaDockLink.Prepare(doc, out _, live: true);      // 연동 첫 보내기 — 분기 자리(B 가 M 가운데)에서 M 을 자름 · 공급 점과 안 이어진 D2 도 보냄

            DH.Pipe.Core.Hydro.EpaDockInp.Data Sent() => DH.Pipe.Core.Hydro.EpaDockInp.Read(File.ReadAllText(EpaDockLink.Cur!.Inp, enc));
            string NodeAt(double x, double y) => EpaDockLink.Cur!.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) < 0.02 && Math.Abs(n.Y - y) < 0.02)?.Id ?? "?";
            string LinkOf(string h, double x, double y) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == h && l.Pts.Any(q => Math.Abs(q[0] - x) < 0.02 && Math.Abs(q[1] - y) < 0.02))?.Id ?? "?";
            string HandleOf(string id) => EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Id == id)?.Handle ?? "";
            List<(double X, double Y)> Pts(string h)
            {
                var res = new List<(double X, double Y)>();
                if (h.Length == 0) return res;
                var oid = CivilUtil.FromHandle(db, h);
                if (oid.IsNull || oid.IsErased) return res;
                using var tr = db.TransactionManager.StartOpenCloseTransaction();
                var o = tr.GetObject(oid, OpenMode.ForRead);
                if (o is Autodesk.AutoCAD.DatabaseServices.Polyline pl) for (int k = 0; k < pl.NumberOfVertices; k++) { var q = pl.GetPoint3dAt(k); res.Add((q.X, q.Y)); }
                else if (o is Line ln) { res.Add((ln.StartPoint.X, ln.StartPoint.Y)); res.Add((ln.EndPoint.X, ln.EndPoint.Y)); }
                return res;
            }
            // EPANET 에서 고친 셈: 보낸 INP 의 줄을 고치거나(null = 지움) 칸에 줄을 더해 EXPORTED 로 넣고 받는다 — 돌려줌 = 받기 알림(실사용 기록)
            string backText = "";
            string Pull(Func<string, string, string?>? edit, params (string Sec, string Row)[] add)
            {
                var adds = add.GroupBy(x => x.Sec).ToDictionary(g => g.Key, g => g.Select(x => x.Row).ToList());
                var outL = new List<string>();
                var seen = new HashSet<string>();
                string sec = "";
                foreach (string raw in File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n'))
                {
                    if (raw.StartsWith('['))
                    {
                        sec = raw.Trim().ToUpperInvariant();
                        if (sec == "[END]") foreach (var (s0, rows) in adds) if (!seen.Contains(s0)) { outL.Add(s0); outL.AddRange(rows); outL.Add(""); }
                        seen.Add(sec);
                        outL.Add(raw);
                        if (adds.TryGetValue(sec, out var ad)) outL.AddRange(ad);
                        continue;
                    }
                    string? r = edit == null || raw.Trim().Length == 0 || raw.TrimStart().StartsWith(';') ? raw : edit(sec, raw);
                    if (r != null) outL.Add(r);
                }
                backText = string.Join("\r\n", outL);
                string ex = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex, backText, enc);
                EpaDockLink.PutPull(ex);
                long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                string log = "";
                try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; log = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
                return log.Split('\n').FirstOrDefault(l => l.Contains("EPANET 에서 고친 것 —"))?.Trim() ?? "";
            }
            static string Id0(string l) => l.Split('\t')[0].Trim();
            // 왕복 — 받은 EPANET 관망(backText)과 곧이어 다시 보낸 관망이 같은가(이름 · 양 끝 · 자리 · 꺾인 점 · 관경 · 조도 · 절점 값 — 소수 반올림만 · 길이는 새 모양에서라 안 봄)
            var trips = new List<string>();
            void Trip(string what)
            {
                var b = DH.Pipe.Core.Hydro.EpaDockInp.Read(backText);
                var s = Sent();
                var bad = new List<string>();
                if (!new HashSet<string>(b.NodeIds).SetEquals(s.NodeIds)) bad.Add("절점 " + string.Join(",", b.NodeIds.Except(s.NodeIds)) + " ↔ " + string.Join(",", s.NodeIds.Except(b.NodeIds)));
                if (!new HashSet<string>(b.LinkIds).SetEquals(s.LinkIds)) bad.Add("선 " + string.Join(",", b.LinkIds.Except(s.LinkIds)) + " ↔ " + string.Join(",", s.LinkIds.Except(b.LinkIds)));
                foreach (var (id, q) in b.Coords) if (s.Coords.TryGetValue(id, out var w) && (Math.Abs(q.X - w.X) > 0.011 || Math.Abs(q.Y - w.Y) > 0.011)) bad.Add($"{id} 자리");
                foreach (var (id, e) in b.Ends) if (s.Ends.TryGetValue(id, out var f) && e != f && e != (f.N2, f.N1)) bad.Add($"{id} 끝");
                foreach (var (id, bp) in b.Pipes) if (s.Pipes.TryGetValue(id, out var sp) && (Math.Abs(bp.Dia - sp.Dia) > 1e-6 || Math.Abs(bp.Rough - sp.Rough) > 1e-6)) bad.Add($"{id} 관경 · 조도");
                foreach (var (id, j) in b.Junctions) if (s.Junctions.TryGetValue(id, out var sj) && (Math.Abs(j.Elev - sj.Elev) > 1e-6 || Math.Abs(j.Demand - sj.Demand) > 1e-6)) bad.Add($"{id} 표고 · 수요");
                foreach (var (id, h) in b.Reservoirs) if (s.Reservoirs.TryGetValue(id, out double sh) && Math.Abs(h - sh) > 1e-6) bad.Add($"{id} 수두");
                static bool SameV(List<DH.Pipe.Core.Geom.P2> x, List<DH.Pipe.Core.Geom.P2> y)
                {
                    if (x.Count != y.Count) return false;
                    bool f = true, r = true;
                    for (int i = 0; i < x.Count; i++)
                    {
                        f &= Math.Abs(x[i].X - y[i].X) <= 0.011 && Math.Abs(x[i].Y - y[i].Y) <= 0.011;
                        r &= Math.Abs(x[i].X - y[^(i + 1)].X) <= 0.011 && Math.Abs(x[i].Y - y[^(i + 1)].Y) <= 0.011;
                    }
                    return f || r;
                }
                foreach (string id in b.LinkIds.Intersect(s.LinkIds))
                {
                    var bv = b.Verts.TryGetValue(id, out var x1) ? x1 : new List<DH.Pipe.Core.Geom.P2>();
                    var sv = s.Verts.TryGetValue(id, out var x2) ? x2 : new List<DH.Pipe.Core.Geom.P2>();
                    if (!SameV(bv, sv)) bad.Add($"{id} 꺾인 점 {bv.Count}/{sv.Count}");
                }
                if (bad.Count > 0) trips.Add(what + ": " + string.Join(" · ", bad.Take(8)));
            }
            int Curves() => LayerCurves(db, lay).Count;

            // ── 받기를 되돌리면(U) EPANET 도 캐드대로: B 의 끝 절점 옮김 → 받음 → U(관 자료 · 선을 받기 전으로) → 다시 보냄(옛 자리 · 같은 이름)
            string idBEnd = NodeAt(20100, 20100);
            string dataBefore = PipeStore.GetText(db, HydroOps.Key);
            string nU = Pull((sec, l) => sec == "[COORDINATES]" && Id0(l) == idBEnd ? $"{idBEnd}\t20110\t20140" : l);
            var pb = Pts(hB);
            bool movedB = pb.Count == 2 && pb.Any(q => Near(q, 20110, 20140)) && pb.Any(q => Near(q, 20100, 20000));
            Trip("U 앞 받기");
            EpaDockLink.BeforeUndo(doc, "U");
            PipeStore.SetText(db, HydroOps.Key, dataBefore);
            int bi = pb.FindIndex(q => Near(q, 20110, 20140));
            if (bi >= 0) SetVertex(db, hB, bi, 20100, 20100);
            EpaDockLink.AfterUndo(doc, "U");
            bool dirtyU = EpaDockLink.Dirty;
            new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
            bool resync = NodeAt(20100, 20100) == idBEnd && NodeAt(20110, 20140) == "?" && Sent().Coords.TryGetValue(idBEnd, out var qb) && Math.Abs(qb.X - 20100) < 0.02 && Math.Abs(qb.Y - 20100) < 0.02;
            Check("㊺ ⓐ 옮긴 절점(선 끝) = 그 선의 끝이 따라감", movedB && nU.Contains("옮긴 절점 1"), $"B {string.Join(" ", pb.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · {nU}");
            Check("㊺ 받기를 되돌리면(U) 다시 보냄 — EPANET 도 캐드대로(옛 자리 · 같은 이름)", dirtyU && resync, $"다시 보냄 {dirtyU} · 옛 자리 · 같은 이름 {resync}");

            // ── ⓐ 선 가운데 분기 자리(D2 의 두 관 사이 — 꼭짓점이 없는 곳) · 선(LINE) C 의 끝(= M 뒤 토막의 끝)
            string idMid = NodeAt(20150, 20300), idE = NodeAt(20300, 20000);
            string nA = Pull((sec, l) => sec != "[COORDINATES]" ? l : Id0(l) == idMid ? $"{idMid}\t20150\t20320" : Id0(l) == idE ? $"{idE}\t20310\t19990" : l);
            Trip("ⓐ");
            var pd2 = Pts(hD2);
            bool midOk = pd2.Count == 3 && Near(pd2[0], 20000, 20300) && Near(pd2[1], 20150, 20320) && Near(pd2[2], 20300, 20300);
            var pc = Pts(hC);
            bool lineOk = !cId.IsErased && pc.Count == 2 && Near(pc[0], 20310, 19990) && Near(pc[1], 20300, 20100);
            bool mBack = LayerCurves(db, lay).Any(c => c.H != hC && (Math.Abs(c.B.X - 20310) < 0.02 && Math.Abs(c.B.Y - 19990) < 0.02 || Math.Abs(c.A.X - 20310) < 0.02 && Math.Abs(c.A.Y - 19990) < 0.02));
            var pA = HydroOps.Load(db, saveSynced: false);
            bool d2Pieces = pA.Pipes.Count(q => q.Source == "DWG:" + hD2) == 2 && pA.Pipes.Where(q => q.Source == "DWG:" + hD2).All(q => q.Pts.Any(w => Math.Abs(w.X - 20150) < 0.02 && Math.Abs(w.Y - 20320) < 0.02));
            Check("㊺ ⓐ 옮긴 절점 — 선 가운데 분기 자리 = 꼭짓점을 넣어 옮김(두 관 그대로) · 선(LINE) 끝 · 이웃 폴리선 끝도 같이",
                midOk && d2Pieces && lineOk && mBack && nA.Contains("옮긴 절점 2"),
                $"D2 {string.Join(" ", pd2.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · 관 둘 {d2Pieces} · C(LINE) {lineOk} · M 뒤 끝 {mBack} · {nA}");

            // ── ⓑ 꺾인 점: D2 의 뒤 관만(한 선에 관 둘) · 선(LINE) C → 폴리선
            string idD2b = LinkOf(hD2, 20300, 20300), idC = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hC)?.Id ?? "?";
            string nB = Pull(null, ("[VERTICES]", $"{idD2b}\t20225\t20340"), ("[VERTICES]", $"{idC}\t20330\t20050"));
            Trip("ⓑ");
            var pd2b = Pts(hD2);
            bool bendOk = pd2b.Count == 4 && Near(pd2b[0], 20000, 20300) && Near(pd2b[1], 20150, 20320) && Near(pd2b[2], 20225, 20340) && Near(pd2b[3], 20300, 20300);
            string hC2 = HandleOf(idC);
            var pc2 = Pts(hC2);
            bool lineBent = cId.IsErased && hC2.Length > 0 && hC2 != hC && pc2.Count == 3 && Near(pc2[1], 20330, 20050);
            Check("㊺ ⓑ 꺾인 점 — 한 선에 관이 둘이면 그 관의 구간만 · 선(LINE)은 폴리선으로 바꿔(같은 레이어)",
                bendOk && lineBent && nB.Contains("꺾인 점 2"),
                $"D2 {string.Join(" ", pd2b.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · C → 폴리선 {lineBent}({hC} → {hC2}) · {nB}");

            // ── ⓒ 더한 관(꺾인 점 · 관경 250 · 조도 120) · ⓕ 빈 자리의 절점 · 배수지 · 탱크(관 없이)
            string idDEnd = NodeAt(20400, 20200);
            int c0 = Curves();
            string nC = Pull(null,
                ("[JUNCTIONS]", "NJ\t5\t0"), ("[JUNCTIONS]", "FJ\t12\t0.5"), ("[RESERVOIRS]", "FR\t70"), ("[TANKS]", "FT\t30\t2\t0\t5\t10\t0"),
                ("[PIPES]", $"NEWP\t{idDEnd}\tNJ\t141.42\t250\t120\t0\tOpen"),
                ("[COORDINATES]", "NJ\t20500\t20200"), ("[COORDINATES]", "FJ\t20700\t20700"), ("[COORDINATES]", "FR\t20800\t20700"), ("[COORDINATES]", "FT\t20900\t20700"),
                ("[VERTICES]", "NEWP\t20450\t20250"));
            Trip("ⓒ ⓕ");
            var s3 = Sent();
            string hNew = HandleOf("NEWP");
            var pn = Pts(hNew);
            bool newLine = pn.Count == 3 && Near(pn[0], 20400, 20200) && Near(pn[1], 20450, 20250) && Near(pn[2], 20500, 20200) && Curves() == c0 + 1
                && LayerCurves(db, lay).Any(c => c.H == hNew);
            var pC = HydroOps.Load(db, saveSynced: false);
            bool newRaw = pC.Pipes.Any(q => q.Source == "DWG:" + hNew && Math.Abs(q.DiaMm - 250) < 1e-6 && Math.Abs(q.Rough - 120) < 1e-6 && q.Pts.Count == 3);
            bool newSent = s3.Pipes.TryGetValue("NEWP", out var np) && Math.Abs(np.Dia - 250) < 1e-6 && Math.Abs(np.Rough - 120) < 1e-6
                && s3.Junctions.TryGetValue("NJ", out var nj) && Math.Abs(nj.Elev - 5) < 1e-6;
            Check("㊺ ⓒ 더한 관 = 관망의 관 레이어에 폴리선(꺾인 점) · 관경 · 조도 = EPANET 의 값 · 다시 보내도 같은 이름", newLine && newRaw && newSent && nC.Contains("더한 관 1"),
                $"선 {newLine}({string.Join(" ", pn.Select(q => $"({q.X:0.##},{q.Y:0.##})"))}) · 관 자료 {newRaw} · 보냄 {newSent} · {nC}");
            s3.Junctions.TryGetValue("FJ", out var fj);
            bool hasFr = s3.Reservoirs.TryGetValue("FR", out double fr);
            s3.TankProps.TryGetValue("FT", out var ft);
            bool freeOk = fj != null && Math.Abs(fj.Elev - 12) < 1e-6 && Math.Abs(fj.Demand - 0.5) < 1e-6 && hasFr && Math.Abs(fr - 70) < 1e-6
                && s3.Tanks.Contains("FT") && ft != null && ft.GetValueOrDefault("Elev") == "30" && ft.GetValueOrDefault("MaxLevel") == "5"
                && s3.Coords.TryGetValue("FT", out var fq) && Math.Abs(fq.X - 20900) < 0.02;
            Check("㊺ ⓕ 빈 자리의 절점 · 배수지 · 탱크 = 다시 보내도 그대로(이름 · 자리 · 표고 · 수요 · 수두 · 탱크 값 · 캐드 객체 없음)", freeOk && nC.Contains("더한 절점 4"),
                $"FJ {fj?.Elev}/{fj?.Demand} · FR {fr} · FT {string.Join(",", ft ?? new())} · {nC}");

            // ── ⓓ 더한 밸브 · 펌프(절점 → 절점) = 관 자료 + 기호 블록(★JACK 1206 — 같은 명령의 다시 보내기가 그림 · 관 선은 없음) · 값 = EPANET 의 것
            int c1 = Curves();
            string nD = Pull(null,
                ("[JUNCTIONS]", "NJ2\t5\t0"), ("[JUNCTIONS]", "NJ3\t5\t0"),
                ("[VALVES]", "NV\tNJ\tNJ2\t250\tPRV\t30\t0"), ("[PUMPS]", "NU\tNJ2\tNJ3\tPOWER 5"),
                ("[COORDINATES]", "NJ2\t20530\t20200"), ("[COORDINATES]", "NJ3\t20560\t20200"));
            Trip("ⓓ");
            var pD = HydroOps.Load(db, saveSynced: false);
            bool spData = pD.Pipes.Any(q => q.Kind == "Valve" && q.Source == "EPA" && q.Props.GetValueOrDefault("Type") == "PRV") && pD.Pipes.Any(q => q.Kind == "Pump" && q.Source == "EPA");
            var s4 = Sent();
            bool spSent = s4.Valves.Contains("NV") && s4.Pumps.Contains("NU") && s4.Specials.TryGetValue("NV", out var sv) && sv.Props.GetValueOrDefault("Setting") == "30"
                && Math.Abs(sv.Dia - 250) < 1e-6 && s4.Specials.TryGetValue("NU", out var su) && su.Props.GetValueOrDefault("Power") == "5";
            var symD = SymHandles(db);
            var wantD = pD.Pipes.Where(q => q.Kind.Length > 0 && q.Source == "EPA").Select(q => q.Props.GetValueOrDefault(PumpBlocks.Key) ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool symOk = symD.Count == 2 && wantD.Count == 2 && symD.SetEquals(wantD);
            Check("㊺ ⓓ 더한 밸브 · 펌프 = 관 자료 + 기호 블록 둘(관 선은 없음) · 값(PRV 30 · 관경 250 · 동력 5) 그대로 다시 보냄", spData && spSent && symOk && Curves() == c1 && nD.Contains("더한 펌프 · 밸브 2") && nD.Contains("더한 절점 2"),
                $"관 자료 {spData} · 보냄 {spSent} · 기호 {symD.Count}({symOk}) · 선 {c1} → {Curves()} · {nD}");

            // ── ⓕ 빈 자리의 절점 · 배수지에 관을 이음 → 그 관 선의 끝 · 배수지 그대로
            string nE = Pull(null, ("[PIPES]", "FP\tFJ\tFR\t100\t150\t110\t0\tOpen"));
            Trip("ⓕ 이음");
            var s5 = Sent();
            string hFP = HandleOf("FP");
            var pfp = Pts(hFP);
            bool joinOk = hFP.Length > 0 && pfp.Count == 2 && pfp.Any(q => Near(q, 20700, 20700)) && pfp.Any(q => Near(q, 20800, 20700))
                && s5.Reservoirs.TryGetValue("FR", out double fr2) && Math.Abs(fr2 - 70) < 1e-6 && s5.Junctions.TryGetValue("FJ", out var fj2) && Math.Abs(fj2.Elev - 12) < 1e-6
                && s5.Ends.TryGetValue("FP", out var fpe) && new[] { fpe.N1, fpe.N2 }.OrderBy(x => x).SequenceEqual(new[] { "FJ", "FR" });
            Check("㊺ ⓕ 빈 자리의 절점 · 배수지에 나중에 관을 이으면 그 관 선의 끝(이름 · 표고 · 수두 그대로)", joinOk, $"FP 선 {string.Join(" ", pfp.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · {nE}");

            // ── ⓗ 끝 절점 바꾸기: FP 의 FJ 끝 → NJ3 — 그 선의 끝만 새 절점 자리로(FJ 는 떨어진 절점으로 남음)
            string nF = Pull((sec, l) => sec == "[PIPES]" && Id0(l) == "FP" ? "FP\tNJ3\tFR\t100\t150\t110\t0\tOpen" : l);
            Trip("ⓗ");
            var s6 = Sent();
            var pfp2 = Pts(hFP);
            bool rewOk = pfp2.Count == 2 && pfp2.Any(q => Near(q, 20560, 20200)) && pfp2.Any(q => Near(q, 20800, 20700)) && HandleOf("FP") == hFP
                && s6.Ends.TryGetValue("FP", out var fpe2) && new[] { fpe2.N1, fpe2.N2 }.OrderBy(x => x).SequenceEqual(new[] { "FR", "NJ3" }) && s6.Junctions.ContainsKey("FJ");
            Check("㊺ ⓗ 끝 절점을 바꾼 관 = 그 선의 끝을 새 절점으로(손잡이 그대로 · 옛 절점은 떨어진 절점으로 남음)", rewOk && nF.Contains("끝 절점 바꾼 관 1"),
                $"FP 선 {string.Join(" ", pfp2.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · {nF}");

            // ── ⓔ 지우기: B(선 통째) · D2 의 뒤 관(선의 그 구간만) · 절점 NJ2 와 거기 붙은 밸브 NV · 펌프 NU(영역 지우기처럼 한 번에)
            string idB = LinkOf(hB, 20100, 20000), idD2b2 = LinkOf(hD2, 20300, 20300);
            string nG = Pull((sec, l) =>
            {
                string id = Id0(l);
                if ((sec == "[PIPES]" || sec == "[VERTICES]") && (id == idB || id == idD2b2)) return null;
                if ((sec == "[VALVES]" || sec == "[PUMPS]" || sec == "[STATUS]") && (id == "NV" || id == "NU")) return null;
                if ((sec == "[JUNCTIONS]" || sec == "[COORDINATES]") && id == "NJ2") return null;
                return l;
            });
            Trip("ⓔ");
            var pd2c = Pts(hD2);
            bool cutOk = pd2c.Count == 2 && Near(pd2c[0], 20000, 20300) && Near(pd2c[1], 20150, 20320);
            var pG = HydroOps.Load(db, saveSynced: false);
            var s7 = Sent();
            bool goneOk = bId.IsErased && cutOk && !pG.Pipes.Any(q => q.Source == "EPA") && pG.Pipes.Count(q => q.Source == "DWG:" + hD2) == 1
                && !s7.LinkIds.Contains(idB) && !s7.LinkIds.Contains(idD2b2) && !s7.LinkIds.Contains("NV") && !s7.LinkIds.Contains("NU") && !s7.NodeIds.Contains("NJ2")
                && s7.NodeIds.Contains(idBEnd) && s7.Junctions.ContainsKey("NJ3");
            int symG = SymHandles(db).Count;
            Check("㊺ ⓔ 지운 관 = 선 통째 · 한 선의 한 관 = 그 구간만 잘라 냄(원래 선 · 손잡이 그대로) · 지운 절점 · 밸브 · 펌프 = 관 자료에서(기호 블록도 지움) · 홀로 남은 절점은 그대로",
                goneOk && symG == 0 && nG.Contains("지운 관 · 펌프 · 밸브 4") && nG.Contains("지운 절점 1"),
                $"B 지움 {bId.IsErased} · D2 {string.Join(" ", pd2c.Select(q => $"({q.X:0.##},{q.Y:0.##})"))} · 남은 절점 {s7.NodeIds.Contains(idBEnd)} · 기호 {symG} · {nG}");

            // ── ⓖ 이름만 바꿈: 절점(C 의 끝 · 둘이 닿은 곳) · 관(NEWP) — 지우고 다시 그리지 않음(선 · 손잡이 · 값 그대로)
            string idE2 = NodeAt(20310, 19990);
            int c2 = Curves();
            string Ren(string l)
            {
                var t = l.Split('\t');
                for (int i = 0; i < Math.Min(3, t.Length); i++) { if (t[i].Trim() == idE2) t[i] = "EREN"; else if (t[i].Trim() == "NEWP") t[i] = "NEWR"; }
                return string.Join("\t", t);
            }
            string nH = Pull((sec, l) => sec is "[JUNCTIONS]" or "[PIPES]" or "[COORDINATES]" or "[VERTICES]" or "[VALVES]" or "[PUMPS]" ? Ren(l) : l);
            Trip("ⓖ");
            var s8 = Sent();
            bool renOk = s8.NodeIds.Contains("EREN") && !s8.NodeIds.Contains(idE2) && s8.Coords.TryGetValue("EREN", out var eq) && Math.Abs(eq.X - 20310) < 0.02
                && s8.Pipes.TryGetValue("NEWR", out var nr) && Math.Abs(nr.Dia - 250) < 1e-6 && !s8.LinkIds.Contains("NEWP") && HandleOf("NEWR") == hNew && Curves() == c2;
            Check("㊺ ⓖ 이름만 바꾼 절점 · 관 = 이름 짝만(선 · 손잡이 · 관경 그대로) · 다시 보내도 새 이름", renOk && nH.Contains("이름 바꿈 2개"), $"{renOk} · {nH}");

            // ── 왕복: 위 받기마다 받은 EPANET 관망 = 곧이어 다시 보낸 관망 · 고친 것 없는 관망(EPANET 의 소수 둘째 자리 반올림)은 받을 것도 다시 보낼 것도 없음
            string token0 = EpaDockLink.Cur!.Token;
            string nZ = Pull((sec, l) =>
            {
                if (sec != "[COORDINATES]") return l;
                var t = l.Split('\t');
                return t.Length >= 3 && double.TryParse(t[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)
                    && double.TryParse(t[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double y)
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}\t{1:0.00}\t{2:0.00}", t[0], x, y) : l;
            });
            bool quiet = nZ.Length == 0 && EpaDockLink.Cur!.Token == token0;
            Check("㊺ 왕복 — 받은 EPANET 관망 = 다시 보낸 관망(이름 · 끝 · 자리 · 꺾인 점 · 값 — 받기 8번) · 고친 것 없으면 안 받고 안 보냄", trips.Count == 0 && quiet,
                (trips.Count > 0 ? string.Join(" / ", trips) : "모두 같음") + $" · 고친 것 없음 → 조용 {quiet}{(nZ.Length > 0 ? " · " + nZ : "")}");

            // ── ★[검토 1205 F1] 되돌리기로 관 자료가 그 지문에 돌아오면 OD 기준 = 그때 우리가 적은 OD(사본) → 아직 안 받은 사람의 OD 고침을 다음 보내기가 받음
            //   (화면 없는 시험엔 객체 자료(OD)가 없어 OD 읽기를 시험 사전으로 대신 · 조도 칸)
            var odNow = new Dictionary<string, string[]>();
            EpaDockLink.OdReadForTest = (_, ids) => ids.Where(i => odNow.ContainsKey(i.Handle.ToString())).ToDictionary(i => i, i => (string[])odNow[i.Handle.ToString()].Clone());
            try
            {
                var row = Enumerable.Repeat("", EpaOd.ColEndP + 1).ToArray();
                row[EpaOd.ColRough] = "110";
                EpaDockLink.OdBaseForTest.Clear();
                EpaDockLink.OdBaseForTest[hM] = row;
                EpaDockLink.OdSnap();                                                      // 지문 H1 에서 적은 OD(조도 110)
                odNow[hM] = (string[])row.Clone();
                odNow[hM][EpaOd.ColRough] = "135";                                         // 사람이 OD 를 고침(아직 안 보냄)
                string dataH1 = PipeStore.GetText(db, HydroOps.Key);
                var pz = HydroOps.Load(db, saveSynced: false);
                pz.Edits.Nodes["ZZ시험"] = new DH.Pipe.Core.Hydro.HydroEdits.NodeEdit { Elev = 1 };
                HydroOps.Save(db, pz);                                                     // 관 자료가 바뀐 일(지문 H2)
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, dataH1);                               // U → 지문 H1
                EpaDockLink.AfterUndo(doc, "U");
                bool baseBack = EpaDockLink.OdBaseForTest.TryGetValue(hM, out var bb) && bb[EpaOd.ColRough] == "110";
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                string mPipe = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hM)?.Id ?? "?";
                bool took = Sent().Pipes.TryGetValue(mPipe, out var mp) && Math.Abs(mp.Rough - 135) < 1e-6;
                Check("㊺ F1 관 자료를 되돌린 U = OD 기준은 그 지문에서 적은 사본(조도 110) → 아직 안 받은 OD 고침(135)을 다음 보내기가 받음(전: 기준을 지금 OD 로 읽어 놓침)",
                    baseBack && took, $"기준 {bb?[EpaOd.ColRough]} · 보낸 조도 {mp?.Rough}");
            }
            finally { EpaDockLink.OdReadForTest = null; EpaDockLink.OdBaseForTest.Clear(); }
            // ── ★[검토 1205 F8] 관 위 넣기(ADDON)에서 관 자료의 길이 칸을 숫자로 못 읽어 못 나누면 알림(전: 그 수를 버려 말없이 두 토막 모두 원래 값)
            var pf = HydroOps.Load(db, saveSynced: false);
            foreach (var q in pf.Pipes.Where(q => q.Source == "DWG:" + hM)) q.Props = new(q.Props) { ["DBF:연장"] = "약 100" };
            HydroOps.Save(db, pf);
            EpaDockLink.Prepare(doc, out _, live: true);
            string mId0 = EpaDockLink.Cur!.Links.FirstOrDefault(l => l.Handle == hM)?.Id ?? "?";
            string f8 = EpaDockLink.AddOn(doc, $"VALVE 20050 20000 4 {mId0}", out bool ok8);
            Check("㊺ F8 관 위 넣기 — 관 자료의 길이 칸이 숫자가 아니면 «못 나눔»을 알림(두 토막 모두 원래 값)", ok8 && f8.Contains("관 자료의 길이 칸 1개가 숫자가 아니라 못 나눔"), f8);

            // ── ★[검토 1206] 조건 1 · 2 · 받는 중 막기 · 기준만 바꾼 U · 명령별 값(PipeArgs)
            string PullText(string text)
            {
                backText = text;
                string ex = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex, text, enc);
                EpaDockLink.PutPull(ex);
                long logAt = File.Exists(PipeLog.FilePath) ? new FileInfo(PipeLog.FilePath).Length : 0;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                string log = "";
                try { var bytes = File.ReadAllBytes(PipeLog.FilePath); int at0 = bytes.Length >= logAt ? (int)logAt : 0; log = Encoding.UTF8.GetString(bytes, at0, bytes.Length - at0); } catch { }
                return log.Split('\n').FirstOrDefault(l => l.Contains("EPANET 에서 고친 것 —") || l.Contains("EPANET 관망이 보낸 것과 다름"))?.Trim() ?? "";
            }
            static string AddRows(string text, string sec, params string[] rows)
            {
                var ls = text.Replace("\r", "").Split('\n').ToList();
                int i = ls.FindIndex(l => l.Trim().Equals(sec, StringComparison.OrdinalIgnoreCase));
                if (i < 0) { i = ls.FindIndex(l => l.Trim().Equals("[END]", StringComparison.OrdinalIgnoreCase)); ls.InsertRange(i, new[] { sec }.Concat(rows).Append("")); }
                else ls.InsertRange(i + 1, rows);
                return string.Join("\r\n", ls);
            }
            EpaDockLink.Prepare(doc, out _, live: true);
            EpaDockLink.Caps("RELOADRUN EXPORT PIN RELOADNO");
            try
            {
                // 조건 1: 첫 고침(EPANET 에서 새 관 NQ1) 받기 → 다시 보냄(그사이 캐드에서 Trials 를 고쳐 EPANET 것과 달라 RELOAD) → EPANET 이 거절(RELOADNO — 그사이 둘째 고침 NQ2)
                //   → 옛 표식의 EXPORT(NQ1 + NQ2) → NQ2 만 새로(NQ1 을 두 번 그리지 않음) · 캐드의 Trials 그대로 · 다시 보냄 · 왕복 같음
                var pt = HydroOps.Load(db, saveSynced: false); pt.Hydro.Trials = 77; HydroOps.Save(db, pt);
                string tokA = EpaDockLink.Cur!.Token;
                int cv0 = Curves();
                string n1 = Pull(null, ("[JUNCTIONS]", "NQa\t5\t0"), ("[JUNCTIONS]", "NQb\t5\t0"), ("[PIPES]", "NQ1\tNQa\tNQb\t100\t150\t110\t0\tOpen"),
                    ("[COORDINATES]", "NQa\t21000\t21000"), ("[COORDINATES]", "NQb\t21100\t21000"));
                string export1 = backText;
                string tokB = EpaDockLink.Cur!.Token;
                bool sent1 = tokB != tokA && !EpaDockLink.SameAsEpanet && Curves() == cv0 + 1;
                EpaDockLink.ReloadRefused();
                bool waits = EpaDockLink.SendMustWait(doc);
                string export2 = AddRows(AddRows(AddRows(export1, "[JUNCTIONS]", "NQc\t5\t0", "NQd\t5\t0"), "[PIPES]", "NQ2\tNQc\tNQd\t100\t150\t110\t0\tOpen"),
                    "[COORDINATES]", "NQc\t21000\t21100", "NQd\t21100\t21100");
                string n2 = PullText(export2);
                Trip("조건1");
                var s9 = Sent();
                bool once = Curves() == cv0 + 2 && s9.Pipes.ContainsKey("NQ1") && s9.Pipes.ContainsKey("NQ2") && s9.Pipes.Keys.Count(k => k.StartsWith("NQ", StringComparison.Ordinal)) == 2
                    && s9.Extras.TryGetValue("OPTIONS|TRIALS", out var tr9) && tr9 == "77" && EpaDockLink.Cur!.Token != tokA && !EpaDockLink.SendMustWait(doc);
                Check("㊺ 조건1 받고 다시 보낸 RELOAD 를 EPANET 이 거절(RELOADNO) → 옛 표식 EXPORT 를 받아 그 뒤 고친 것만(새 관 두 번 안 그림) · 캐드 고침 그대로 · 다시 보냄 · 왕복 같음",
                    sent1 && waits && once && trips.Count == 0 && n2.Contains("EPANET 이 안 읽음") && !n2.Contains("다른 파일"),
                    $"첫 보냄 {sent1} · 기다림 {waits} · 한 번씩 {once}(선 {Curves() - cv0} · 관 {string.Join(",", s9.Pipes.Keys.Where(k => k.StartsWith("NQ", StringComparison.Ordinal)))} · Trials {(s9.Extras.TryGetValue("OPTIONS|TRIALS", out var trd) ? trd : "없음")} · 표식 바뀜 {EpaDockLink.Cur!.Token != tokA} · 아직 기다림 {EpaDockLink.SendMustWait(doc)}) · {(trips.Count > 0 ? string.Join(" / ", trips) : "왕복 같음")} · {n1} / {n2}");
                // 조건 1 ⓑ: 받은 것을 캐드에 넣고 다시 만든 관망 = EPANET 이 보낸 것 → 다시 읽히지 않음(표식도 그대로)
                string tokC = EpaDockLink.Cur!.Token;
                string n3 = Pull((sec, l) => sec == "[COORDINATES]" && Id0(l) == "NQa" ? "NQa\t21000\t21050" : sec == "[PIPES]" && Id0(l) == "NQ1" ? "NQ1\tNQa\tNQb\t111.80\t150\t110\t0\tOpen" : l);
                Trip("조건1ⓑ");
                Check("㊺ 조건1 ⓑ 다시 만든 관망 = 받은 EXPORT(자릿수만 다름) → 다시 안 읽힘 · 표식 = EPANET 것", EpaDockLink.SameAsEpanet && EpaDockLink.Cur!.Token == tokC && trips.Count == 0 && n3.Contains("옮긴 절점 1"),
                    $"같음 {EpaDockLink.SameAsEpanet} · 표식 {tokC}→{EpaDockLink.Cur!.Token} · {n3}");

                // 받는 중 막기: EPANET 에서 NQ1 관경 175 로 고쳐 EXPORTED(아직 안 받음) → [다시 보내기](DHEPADOCK) · SYNC 는 기다림 → 받은 뒤 보냄(고침 그대로)
                string tokW = EpaDockLink.Cur!.Token;
                string ex2 = EpaDockLink.ExportPath()!;
                File.WriteAllText(ex2, string.Join("\r\n", File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n')
                    .Select(l => l.StartsWith("NQ1\t", StringComparison.Ordinal) && l.Split('\t').Length > 4 ? string.Join("\t", l.Split('\t').Select((x, i) => i == 4 ? "175" : x)) : l)), enc);
                EpaDockLink.PutPull(ex2);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSend();
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                bool held = EpaDockLink.Cur!.Token == tokW && EpaDockLink.Dirty;
                EpaDockLink.ExportWait(true);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();      // (CHANGED 뒤 EXPORT 기다림 동안에도 받은 것은 넣음)
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                bool heldBusy = EpaDockLink.Cur!.Token == tokW;
                EpaDockLink.ExportWait(false);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();      // 받은 뒤 = 보냄
                bool kept = Sent().Pipes.TryGetValue("NQ1", out var nq1) && Math.Abs(nq1.Dia - 175) < 1e-6 && EpaDockLink.Cur!.Token != tokW && !EpaDockLink.Dirty;
                Check("㊺ 받는 중 [다시 보내기] · SYNC 는 기다림 → 받은 뒤 보냄(EPANET 고침을 안 덮음)", held && heldBusy && kept, $"받아 두고 안 넣음 {held} · EXPORT 오는 중 {heldBusy} · 뒤에 보냄 · 관경 175 {kept}");

                // 조건 2: EPANET 에서 시간 · 패턴 · 절점 패턴 · 제어 · 지도 글을 고침 → 관 자료에 · 다시 보내도 그대로(전: RELOAD 가 캐드 값으로 덮음)
                string n4 = Pull((sec, l) => sec == "[TIMES]" && l.TrimStart().StartsWith("Duration", StringComparison.OrdinalIgnoreCase) ? "Duration\t24:00"
                        : sec == "[JUNCTIONS]" && Id0(l) == "NQb" ? "NQb\t5\t0\tPQ" : l,
                    ("[PATTERNS]", "PQ\t1.0\t1.5\t0.5"), ("[CONTROLS]", "LINK NQ1 CLOSED AT TIME 2"), ("[LABELS]", "21050\t21020\t\"시험 글\""));
                var p4 = HydroOps.Load(db, saveSynced: false);
                bool took4 = p4.Hydro.Ex("T:Duration") == "24:00" && p4.Patterns.Any(q => q.Id == "PQ" && q.Mult.Count == 3) && p4.Controls.Contains("LINK NQ1 CLOSED AT TIME 2")
                    && p4.Labels.Any(q => q.Text == "시험 글") && p4.Edits.Nodes.TryGetValue("NQb", out var eb) && eb.Extra.TryGetValue("Pattern", out var pat) && pat == "PQ";
                EpaDockLink.Prepare(doc, out _, live: true);      // 다시 보냄(캐드의 다른 고침으로 RELOAD 하는 셈)
                var s4b = Sent();
                bool back4 = s4b.Extras.TryGetValue("TIMES|DURATION", out var du) && du == "24:00" && s4b.Extras.ContainsKey("PATTERNS|PQ") && s4b.Extras.TryGetValue("PATTERN|NQb", out var pb4) && pb4 == "PQ"
                    && s4b.Extras.TryGetValue("CONTROLS", out var ct) && ct.Contains("LINK NQ1 CLOSED AT TIME 2") && s4b.Extras.TryGetValue("LABELS", out var lb) && lb.Contains("시험 글");
                Check("㊺ 조건2 EPANET 에서 고친 시간 · 패턴 · 절점 패턴 · 제어 · 지도 글 = 관 자료에 · 다시 보내도 그대로", took4 && back4 && n4.Contains("값 5개 받음"), $"관 자료 {took4} · 다시 보낸 INP {back4} · {n4}");

                // 기준만 바꾼 저장을 되돌린 U = 관망 그대로 → 다시 안 보냄(칸의 [기준 적용])
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                string crit0 = PipeStore.GetText(db, HydroOps.Key);
                var pcr = HydroOps.Load(db, saveSynced: false); pcr.Criteria.MaxVelocity += 0.5; HydroOps.Save(db, pcr);
                EpaDockLink.BeforeUndo(doc, "U");
                PipeStore.SetText(db, HydroOps.Key, crit0);
                EpaDockLink.AfterUndo(doc, "U");
                bool calm = !EpaDockLink.Dirty;
                Check("㊺ 기준(Criteria)만 바꾼 저장을 되돌린 U = 다시 안 보냄", calm, $"다시 보냄 {!calm}");

                // 명령별 값(PipeArgs): 다른 명령은 못 가져감 · 그 명령만(앞의 Esc · 대소문자 무관)
                PipeArgs.Set("\u0003\u0003DHPIPE시험값 ", new Dictionary<string, string> { ["a"] = "1" });
                bool argsOk = PipeArgs.Take("DHEPADOCKSYNC") == null && PipeArgs.Take("dhpipe시험값")?["a"] == "1" && PipeArgs.Take("DHPIPE시험값") == null;
                Check("㊺ 명령별 값(PipeArgs) — 그 명령만 가져감", argsOk, argsOk ? "" : "다른 명령이 가져감");

                // ── ★[검토 1206 L2] 같은 명령을 빠르게 두 번(창 단추 두 번) — 첫 명령 = 첫 값 · 둘째 = 둘째 값(전: 둘째 값이 덮어 첫 명령이 가져가고 둘째는 값 없이)
                PipeArgs.Set("DHPIPE시험값", new Dictionary<string, string> { ["a"] = "1" });
                PipeArgs.Set("DHPIPE시험값", new Dictionary<string, string> { ["a"] = "2" });
                string rvA = PipeArgs.Take("DHPIPE시험값")?["a"] ?? "없음", rvB = PipeArgs.Take("DHPIPE시험값")?["a"] ?? "없음", rvC = PipeArgs.Take("DHPIPE시험값")?["a"] ?? "없음";
                Check("㊺ L2 같은 명령 두 번 — 값이 차례대로(첫 = 1 · 둘째 = 2 · 셋째 = 없음)", rvA == "1" && rvB == "2" && rvC == "없음", $"{rvA} · {rvB} · {rvC}");

                // ── ★[검토 1206 M4] 잠긴 레이어 선 K(분기 자리를 캐드 선에서 못 자름 — 관 자료 하나 · 관망은 둘) 가운데의 가지 T · EPANET 에서 K 앞 토막 길이 123.4(넣은 값)
                //   → EPANET 에서 T 를 지움 → 남은 분기 절점 자리에서 관 자료를 나눔(보통 3) · 두 토막 길이 = EPANET 것 그대로(앞 123.4 · 뒤 120 — 전: 넣은 길이를 통째로 보고 비율로 나눔)
                static string RvCol(string l, int i, string v) { var t = l.Split('\t'); if (t.Length > i) t[i] = v; return string.Join("\t", t); }
                string rvLayK = "DHP시험_양방향_잠금";
                var rvK = MakePl(db, rvLayK, (22000, 22000), (22200, 22000));
                var rvT = MakePl(db, lay, (22080, 22000), (22080, 22100));
                using (var trK = db.TransactionManager.StartTransaction())
                {
                    var ltK = (LayerTable)trK.GetObject(db.LayerTableId, OpenMode.ForRead);
                    ((LayerTableRecord)trK.GetObject(ltK[rvLayK], OpenMode.ForWrite)).IsLocked = true;
                    trK.Commit();
                }
                var rvP = HydroOps.Load(db, saveSynced: false);
                rvP.Pipes.AddRange(HydroOps.FromEntities(db, new[] { rvK, rvT }, 200));
                HydroOps.Save(db, rvP);
                EpaDockLink.Prepare(doc, out _, live: true);
                string rvHK = rvK.Handle.ToString();
                string rvK1 = LinkOf(rvHK, 22000, 22000), rvK2 = LinkOf(rvHK, 22200, 22000), rvTL = LinkOf(rvT.Handle.ToString(), 22080, 22100);
                string rvN1 = Pull((sec, l) => sec == "[PIPES]" && Id0(l) == rvK1 ? RvCol(l, 3, "123.4") : l);
                // 둘째 고침은 EPANET 이 가진 것(첫 받기의 EXPORT — 123.4)에서 — 캐드의 보낸 INP(80)에서 만들면 «EPANET 이 길이를 80 으로 되돌림»이 된다
                var rvLines = new List<string>();
                string rvSec = "";
                foreach (string l in backText.Replace("\r", "").Split('\n'))
                {
                    if (l.StartsWith('[')) rvSec = l.Trim().ToUpperInvariant();
                    else if ((rvSec == "[PIPES]" || rvSec == "[VERTICES]") && Id0(l) == rvTL) continue;
                    rvLines.Add(l);
                }
                string rvN2 = PullText(string.Join("\r\n", rvLines));
                int rvTrip0 = trips.Count;
                Trip("M4");
                var rvS = Sent();
                double RvLen(double ax, double bx)
                {
                    foreach (var (id, e) in rvS.Ends)
                        if (rvS.Coords.TryGetValue(e.N1, out var c1) && rvS.Coords.TryGetValue(e.N2, out var c2) && Math.Abs(c1.Y - 22000) < 0.02 && Math.Abs(c2.Y - 22000) < 0.02
                            && Math.Abs(Math.Min(c1.X, c2.X) - ax) < 0.02 && Math.Abs(Math.Max(c1.X, c2.X) - bx) < 0.02 && rvS.Pipes.TryGetValue(id, out var sp)) return sp.Length;
                    return -1;
                }
                double rvL1 = RvLen(22000, 22080), rvL2 = RvLen(22080, 22200);
                int rvPieces = HydroOps.Load(db, saveSynced: false).Pipes.Count(q => q.Source == "DWG:" + rvHK);
                Check("㊺ M4 가지를 지워 분기 자리에서 관 자료를 나눠도 넣은 값 그대로 — 두 토막 길이 = EPANET 것(앞 123.4 · 뒤 120)",
                    rvK1 != rvK2 && Math.Abs(rvL1 - 123.4) < 0.01 && Math.Abs(rvL2 - 120) < 0.01 && rvPieces == 2 && rvT.IsErased,
                    $"K 관 {rvK1} · {rvK2} · 가지 {rvTL} · 길이 {rvL1:0.###} · {rvL2:0.###} · 관 자료 토막 {rvPieces} · 가지 선 지움 {rvT.IsErased} · 왕복 {(trips.Count == rvTrip0 ? "같음" : string.Join(" / ", trips.Skip(rvTrip0)))} · {rvN1} · {rvN2}");

                // ── ★[검토 1206 H1] EXPORT 를 기다린 지 21초(전: 20초에 풀려 SYNC 가 RELOAD → 늦게 처리된 EXPORT 뒤에 들어가 EPANET 고침이 지워짐)
                //   → SYNC 는 안 보냄 · 늦은 EXPORTED 를 받은 뒤 보냄(EPANET 고침 · 캐드 고침 둘 다)
                var rvPh = HydroOps.Load(db, saveSynced: false); rvPh.Hydro.Trials = 55; HydroOps.Save(db, rvPh);
                string rvTokH = EpaDockLink.Cur!.Token, rvInpH = File.ReadAllText(EpaDockLink.Cur!.Inp, enc);
                EpaDockLink.ExportWait(true);
                typeof(EpaDockLink).GetField("_exportAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, DateTime.UtcNow.AddSeconds(-21));
                EpaDockLink.SendLater();
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                bool rvHeld = EpaDockLink.Cur!.Token == rvTokH && EpaDockLink.ExportBusy && EpaDockLink.SendMustWait(doc);
                string rvExH = EpaDockLink.ExportPath()!;
                File.WriteAllText(rvExH, string.Join("\r\n", rvInpH.Replace("\r", "").Split('\n').Select(l => l.StartsWith("NQ1\t", StringComparison.Ordinal) ? RvCol(l, 4, "160") : l)), enc);
                EpaDockLink.PutPull(rvExH);      // 늦은 EXPORTED
                bool rvFreed = !EpaDockLink.ExportBusy;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockSync();
                var rvSH = Sent();
                bool rvSentH = EpaDockLink.Cur!.Token != rvTokH && rvSH.Pipes.TryGetValue("NQ1", out var rvQh) && Math.Abs(rvQh.Dia - 160) < 1e-6
                    && rvSH.Extras.TryGetValue("OPTIONS|TRIALS", out var rvTrH) && rvTrH == "55";
                Check("㊺ H1 EXPORT 를 21초 기다려도 SYNC 는 안 보냄(시간으로 안 풂) → 늦은 EXPORTED 를 받은 뒤 보냄(EPANET 고침 · 캐드 고침 둘 다)", rvHeld && rvFreed && rvSentH,
                    $"21초 뒤 안 보냄 {rvHeld} · EXPORTED 로 풀림 {rvFreed} · 뒤에 보냄(관경 160 · Trials 55) {rvSentH}");

                // ── ★[검토 1206 M2 · L1 · M3 · L4] 거절(RELOADNO)이 통로에서 사라짐(잰 것: EPANET 의 SendMessageTimeout 이 1초를 넘기면 그 알림은 안 닿음) —
                //   캐드는 보낸 줄 앎(T2) · EPANET 은 T1 + 고침 → T1 의 EXPORT = 캐드가 보낸 적 있는 표식 → 그 관망과 견줘 받고 다시 보냄 · 같은 EXPORT 두 번째는 건너뜀 · 모르는 표식은 안 받음
                string rvTok1 = EpaDockLink.Cur!.Token, rvInp1 = File.ReadAllText(EpaDockLink.Cur!.Inp, enc);
                var rvPm = HydroOps.Load(db, saveSynced: false); rvPm.Hydro.Trials = 66; rvPm.Hydro.Accuracy = 0.002;
                if (!rvPm.Edits.Pipes.TryGetValue("NQ1", out var rvEq)) rvPm.Edits.Pipes["NQ1"] = rvEq = new DH.Pipe.Core.Hydro.HydroEdits.PipeEdit();
                rvEq.DiaMm = 185;      // 캐드 속성 창에서 NQ1 관경 185(EPANET 은 190 — 양쪽이 고침)
                HydroOps.Save(db, rvPm);
                EpaDockLink.Prepare(doc, out _, live: true);      // T2 — EPANET 은 거절했지만 캐드는 모름
                string rvTok2 = EpaDockLink.Cur!.Token;
                bool rvIdle = !EpaDockLink.RunLater(rvTok1) && EpaDockLink.KnownOld(rvTok1) && !EpaDockLink.KnownOld(rvTok2) && !EpaDockLink.RunLater("없는표식");
                EpaDockLink.ExportWait(true);      // CHANGED 를 받음(EXPORT 기다림) — 그사이 EPANET 이 T1 으로 해석(RUN)
                bool rvDefer = EpaDockLink.RunLater(rvTok1) && EpaDockLink.RunAfter;
                EpaDockLink.ExportWait(false);
                string rvExM = string.Join("\r\n", rvInp1.Replace("\r", "").Split('\n').Select(l =>
                    l.StartsWith("NQ1\t", StringComparison.Ordinal) ? RvCol(l, 4, "190") + "\t;EPANET 설명"
                    : l.TrimStart().StartsWith("Accuracy", StringComparison.OrdinalIgnoreCase) ? "Accuracy\t0.003"
                    : l.TrimStart().StartsWith("Unbalanced", StringComparison.OrdinalIgnoreCase) ? "Unbalanced\tContinue 7" : l));
                rvExM = AddRows(AddRows(rvExM, "[TAGS]", "LINK\tNQ1\t시험꼬리표"), "[DEMANDS]", "NQa\t1\t\t;주거", "NQa\t2");
                string rvM1 = PullText(rvExM);
                // L3: 미룬 해석 · 거절된 «읽고 해석»(RELOADRUN)은 받은 뒤 다시 보낼 때까지 남음(EpaDock.Reload 가 꺼내 RELOADRUN — 화면 없는 시험엔 EPANET 이 없어 꺼내지 않음)
                //   (★N3: 다음 받기가 다시 보내지 않고 끝나면(아래 겹침 건너뜀) RUN 만으로 꺼내므로 받은 바로 뒤에 봄)
                bool rvL3a = EpaDockLink.RunAfter && EpaDockLink.TakeRunAfter() && !EpaDockLink.RunAfter;
                var rvSM = Sent();
                string rvTok3 = EpaDockLink.Cur!.Token;
                bool rvGot = rvM1.Contains("EPANET 이 안 읽음") && rvTok3 != rvTok2 && rvSM.Pipes.TryGetValue("NQ1", out var rvQm) && Math.Abs(rvQm.Dia - 190) < 1e-6
                    && rvSM.Extras.TryGetValue("OPTIONS|TRIALS", out var rvTrm) && rvTrm == "66";
                string rvM2 = PullText(rvExM);      // 같은 EXPORT 가 또 옴(다시 부탁이 겹침)
                bool rvDup = rvM2.Length == 0 && EpaDockLink.Cur!.Token == rvTok3;
                string rvM3 = PullText(rvExM.Replace(rvTok1, rvTok1 + "Z"));
                bool rvUnk = rvM3.Contains("다른 파일") && EpaDockLink.Cur!.Token == rvTok3;
                Check("㊺ M2 거절이 사라져도 옛 표식(보낸 적 있음)의 EXPORT 를 그 관망과 견줘 받고 다시 보냄 · 같은 EXPORT 두 번째는 건너뜀 · 모르는 표식은 안 받음", rvGot && rvDup && rvUnk,
                    $"받음 {rvGot} · 겹침 건너뜀 {rvDup} · 모름 {rvUnk} · {rvM1} / «{rvM2}» / {rvM3}");
                string rvAcc = rvSM.Extras.TryGetValue("OPTIONS|ACCURACY", out var rvAc) ? rvAc : "없음";
                Check("㊺ L1 양쪽이 고친 칸(Accuracy · 관 NQ1 관경) = EPANET 값으로 덮고 캐드 값과 함께 알림 · 한쪽만 고친 칸(Trials)은 캐드 것",
                    rvAcc == "0.003" && rvM1.Contains("EPANET 값으로 덮음") && rvM1.Contains("ACCURACY") && rvM1.Contains("관 NQ1 관경 캐드 «185» → EPANET «190»") && rvGot,
                    $"Accuracy {rvAcc} · {rvM1}");
                string rvUb = rvSM.Extras.TryGetValue("OPTIONS|UNBALANCED", out var rvU) ? rvU : "없음";
                Check("㊺ M3 받을 곳이 없는 칸(설명 · [TAGS] · 수요 범주 여럿)은 «못 받음» · 범주 여럿은 따로 경고 · Unbalanced Continue N 은 왕복",
                    rvM1.Contains("못 받음 2") && rvM1.Contains("설명") && rvM1.Contains("[TAGS]") && rvM1.Contains("수요 범주가 여럿인 절점 1곳") && rvUb.Equals("Continue 7", StringComparison.OrdinalIgnoreCase),
                    $"Unbalanced {rvUb} · {rvM1}");
                Check("㊺ L4 받기 전 관망(옛 표식)의 해석 — 받는 중이면 결과는 안 받고 받은 뒤 다시 해석 · 받는 중이 아니면 안 미룸(옛 표식 · 모르는 표식)", rvIdle && rvDefer,
                    $"한가할 때 안 미룸 {rvIdle} · 받는 중 미룸 {rvDefer}");

                // ── ★[검토 1206 M1] EXPORTFAIL(EPANET 이 관망을 못 씀) → 기다림 · 거절을 풀고 기준을 되돌림 · SendMustWait 거짓(전: _refused 가 안 풀려 보내기가 영영 멈춤) · 알림
                EpaDockLink.ReloadRefused(run: true);
                bool rvL3b = EpaDockLink.RunAfter;
                bool rvWaitF = EpaDockLink.SendMustWait(doc) && EpaDockLink.ExportBusy;
                EpaDockLink.ExportLost("시험 — EXPORTFAIL");
                bool rvFreeF = !EpaDockLink.SendMustWait(doc) && !EpaDockLink.ExportBusy && !EpaDockLink.RunAfter;
                string rvNoteF = EpaDockLink.LastNote;
                Check("㊺ L3 받기 전 미룬 해석 · 거절된 «읽고 해석»은 받은 뒤 다시 보낼 때까지 남음(RELOADRUN 으로)", rvL3a && rvL3b, $"받은 뒤 남음 {rvL3a} · 거절된 RELOADRUN {rvL3b}");
                Check("㊺ M1 EXPORTFAIL 뒤 SendMustWait 거짓(거절 · 기다림 · 미룬 해석 풀림) · 알림 «못 받음 … [다시 보내기]»",
                    rvWaitF && rvFreeF && rvNoteF.Contains("EPANET 고친 것을 못 받음") && rvNoteF.Contains("[다시 보내기]"),
                    $"기다림 {rvWaitF} · 풀림 {rvFreeF} · {rvNoteF}");
                // ── ★[검토 1206 N2] 거절된 캐드 고침이 있던 EXPORTFAIL — 캐드가 앞섬(Dirty 그대로 → [해석 돌리기]가 먼저 보냄 · 전: 꺼져 EPANET 의 옛 관망만 돌리고 헛돎) ·
                //   저절로 다시 보내기(SYNC)만 막음 → 캐드에서 고치면(지켜보는 선 고침) 풀림
                bool rvAhead = EpaDockLink.Dirty && EpaDockLink.SyncHeld;
                string rvHw = EpaDockLink.Cur!.Links.Select(rvL => rvL.Handle).First(rvH => rvH.Length > 0 && rvH != rvHK && CivilUtil.FromHandle(db, rvH) is { IsNull: false, IsErased: false });
                using (var trW = db.TransactionManager.StartTransaction()) { ((Entity)trW.GetObject(CivilUtil.FromHandle(db, rvHw), OpenMode.ForWrite)).ColorIndex = 4; trW.Commit(); }
                bool rvUnheld = EpaDockLink.Dirty && !EpaDockLink.SyncHeld;
                Check("㊺ N2 거절 뒤 EXPORTFAIL — 캐드가 앞섬(Dirty)은 그대로 · SYNC 만 막음 · 캐드에서 고치면 풀림", rvAhead && rvUnheld, $"앞섬 · 막음 {rvAhead} · 고친 뒤 풀림 {rvUnheld}");
                EpaDockLink.Prepare(doc, out _, live: true);      // 기준을 지금 캐드로

                // ── ★[검토 1206 N1 · P2 · P4 · P7] EPANET 이 같은 EXPORT 파일을 다시 쓰는 도중에 읽음(끝 [END] 없는 잘린 글 · 검토자 재현: 패턴 · 제어 · 꺾인 점이 지워진 것으로 받음)
                //   → 안 받고 받을 파일을 남겨 다시 읽음(SendMustWait 참) · 첫 잘림은 EXPORT 다시 부탁 안 함 · 파일 크기 · 고친 시각이 두 번 잇달아 그대로면(셋째 읽기) 다시 부탁 ·
                //   다 쓴 것이 오면 받고 SYNC 막음도 풂(P7) · 살아 있는 EPANET 과 연동 중이면 6번을 넘어도 포기하지 않고 기다림 알림(P2) · [다시 보내기] = 곧바로 다시 읽기
                double RvEditDia(string id) => HydroOps.Load(db, saveSynced: false).Edits.Pipes.TryGetValue(id, out var rvEd) && rvEd.DiaMm is double rvDd ? rvDd : -1;
                string rvFullN = string.Join("\r\n", File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n').Select(l => l.StartsWith("NQ1\t", StringComparison.Ordinal) ? RvCol(l, 4, "205") : l));
                string rvTornN = rvFullN[..(int)(rvFullN.Length * 0.6)];
                EpaDockLink.ExportLost("시험 — P7 막음");      // SYNC 막음을 걸어 둠(온전히 받으면 풀려야 함)
                bool rvHeld7 = EpaDockLink.SyncHeld;
                string rvNoteN = EpaDockLink.LastNote;
                string rvT1 = PullText(rvTornN);
                bool rvTornHeld = rvT1.Length == 0 && !EpaDockLink.ExportBusy && EpaDockLink.SendMustWait(doc) && EpaDockLink.TornWait && Math.Abs(RvEditDia("NQ1") - 205) > 1e-6 && EpaDockLink.LastNote == rvNoteN;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();      // 같은 파일을 다시 읽음(그대로 1번 — 아직 부탁 안 함)
                bool rvAsk2 = !EpaDockLink.ExportBusy && EpaDockLink.TornWait;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();      // 그대로 2번 → EXPORT 다시 부탁
                bool rvAsk3 = EpaDockLink.ExportBusy && EpaDockLink.SendMustWait(doc);
                string rvT2 = PullText(rvFullN);
                bool rvTornGot = rvT2.Contains("값") && !EpaDockLink.ExportBusy && !EpaDockLink.SendMustWait(doc) && !EpaDockLink.TornWait && Math.Abs(RvEditDia("NQ1") - 205) < 1e-6;
                bool rvP7 = rvHeld7 && !EpaDockLink.SyncHeld;
                bool rvTornWait = true;
                for (int rvTk = 1; rvTk <= 8; rvTk++) { PullText(rvTornN); rvTornWait &= EpaDockLink.SendMustWait(doc) && EpaDockLink.TornWait; }
                bool rvTornNote = !EpaDockLink.ExportBusy && EpaDockLink.LastNote.Contains("아직 끝까지 못 읽음(8번)") && !EpaDockLink.LastNote.Contains("못 받음");
                bool rvNow = EpaDockLink.PullNow();
                PullText(rvFullN);
                bool rvTornEnd = !EpaDockLink.TornWait && !EpaDockLink.SendMustWait(doc);
                Check("㊺ N1 · P2 · P4 · P7 쓰는 도중의 EXPORT(끝 [END] 없음)는 안 받고 다시 읽음(첫 잘림은 EXPORT 다시 부탁 안 함 · 그대로 두 번이면 부탁) · 다 쓴 것이 오면 받고 SYNC 막음 풂 · 연동 중이면 6번을 넘어도 기다림 알림 · [다시 보내기] = 곧바로 다시 읽기",
                    rvTornHeld && rvAsk2 && rvAsk3 && rvTornGot && rvP7 && rvTornWait && rvTornNote && rvNow && rvTornEnd,
                    $"잘림 → 기다림 {rvTornHeld} · 그대로 1번 부탁 안 함 {rvAsk2} · 2번 부탁 {rvAsk3} · 다 쓴 것 받음 {rvTornGot}({rvT2}) · 막음 풂 {rvP7} · 8번 기다림 {rvTornWait} · 알림 {rvTornNote} · 곧바로 {rvNow} · 끝 {rvTornEnd} · {EpaDockLink.LastNote}");

                // ── ★[검토 1206 N3] 받는 중에 미룬 해석(RunAfter) — 받기가 다시 보내지 않고 끝나면(값만) RUN 만 부탁하고 표시를 지움(전: 남아 한참 뒤 관계없는 보내기가 RELOADRUN)
                string rvTokO = EpaDockLink.Cur!.Token;
                EpaDockLink.Prepare(doc, out _, live: true);
                EpaDockLink.ExportWait(true);
                bool rvLater3 = EpaDockLink.RunLater(rvTokO);
                EpaDockLink.ExportWait(false);
                string rvN3 = Pull((sec, l) => sec == "[PIPES]" && Id0(l) == "NQ1" ? RvCol(l, 4, "215") : l);
                bool rvN3ok = rvLater3 && !EpaDockLink.RunAfter && Math.Abs(RvEditDia("NQ1") - 215) < 1e-6 && !rvN3.Contains("EPANET 이 안 읽음");
                Check("㊺ N3 받는 중 미룬 해석 — 다시 안 보낸 받기 끝에 RUN 만(표시 지움)", rvN3ok, $"미룸 {rvLater3} · 남음 {EpaDockLink.RunAfter} · 관경 {RvEditDia("NQ1")} · {rvN3}");

                // ── ★[검토 1206 P8 · P10] 미룬 해석이 있는데 캐드에 아직 안 보낸 고침(Dirty)이 있으면 받기 끝에 RUN 을 안 보내고 표시를 남김(다음 SYNC 가 RELOADRUN —
                //   결과가 새 표식이라 버려지지 않음) · RUN 을 못 받으면(P10) 표시를 되돌리고 알림
                using (var trP8 = db.TransactionManager.StartTransaction()) { ((Entity)trP8.GetObject(CivilUtil.FromHandle(db, rvHw), OpenMode.ForWrite)).ColorIndex = 5; trP8.Commit(); }
                EpaDockLink.RunNotTaken();
                bool rvP10 = EpaDockLink.RunAfter && EpaDockLink.LastNote.Contains("미룬 해석(RUN)을 못 받음");
                string rvP8 = Pull((sec, l) => sec == "[PIPES]" && Id0(l) == "NQ1" ? RvCol(l, 4, "212") : l);
                bool rvP8ok = EpaDockLink.Dirty && EpaDockLink.RunAfter && Math.Abs(RvEditDia("NQ1") - 212) < 1e-6;
                EpaDockLink.TakeRunAfter();
                Check("㊺ P8 · P10 받기 끝에 캐드에 안 보낸 고침이 있으면 미룬 해석은 RUN 대신 다음 보내기(RELOADRUN)로 남김 · RUN 을 못 받으면 표시 되돌림 · 알림",
                    rvP8ok && rvP10, $"남김 {rvP8ok} · 되돌림 {rvP10} · 관경 {RvEditDia("NQ1")} · {rvP8}");

                // ── ★[검토 1206 N4] 받고 다시 만든 관망 = EPANET 것(다시 안 읽힘)인데 해석이 밀려 있으면 RUN 만 — 같은 관망을 통째로 다시 읽히지 않음(화면 없는 시험은 표시만 봄)
                string rvTokP = EpaDockLink.Cur!.Token;
                EpaDockLink.Prepare(doc, out _, live: true);
                EpaDockLink.ExportWait(true);
                bool rvLater4 = EpaDockLink.RunLater(rvTokP);
                EpaDockLink.ExportWait(false);
                string rvN4 = Pull((sec, l) => sec == "[COORDINATES]" && Id0(l) == "NQa" ? "NQa\t21000\t21000" : sec == "[PIPES]" && Id0(l) == "NQ1" ? RvCol(l, 3, "100.00") : l);
                bool rvN4ok = rvLater4 && EpaDockLink.SameAsEpanet && !EpaDockLink.RunAfter;
                Check("㊺ N4 다시 만든 관망 = EPANET 것 + 밀린 해석 → 다시 안 읽히고 RUN 만(표시 꺼냄)", rvN4ok, $"미룸 {rvLater4} · 같음 {EpaDockLink.SameAsEpanet} · 남음 {EpaDockLink.RunAfter} · {rvN4}");

                // ── ★[검토 1206 N5] 알림 전용 칸(설명 · 꼬리표 · 수요 범주) — 앞 EXPORT 와 같으면 다시 안 알림(값 하나 고칠 때마다 같은 «못 받음» · «⚠ 수요 범주»가 붙지 않게) · 새로 생긴 것은 알림
                string RvN5(string dia, bool more) => Pull((sec, l) => sec == "[PIPES]" && Id0(l) == "NQ1" ? RvCol(l, 4, dia) + "\t;EPANET 설명" : more && sec == "[JUNCTIONS]" && Id0(l) == "NQb" ? l + "\t;새 설명" : l,
                    ("[TAGS]", "LINK\tNQ1\t시험꼬리표"), ("[DEMANDS]", "NQa\t1\t\t;주거"), ("[DEMANDS]", "NQa\t2"));
                string rvN5a = RvN5("220", false), rvN5b = RvN5("225", false), rvN5c = RvN5("225", true);
                bool rvN5ok = rvN5a.Contains("못 받음 2") && rvN5a.Contains("수요 범주가 여럿인 절점 1곳")
                    && rvN5b.Contains("값") && !rvN5b.Contains("못 받음") && !rvN5b.Contains("수요 범주")
                    && rvN5c.Contains("못 받음 1") && !rvN5c.Contains("수요 범주");
                Check("㊺ N5 설명 · 꼬리표 · 수요 범주 «못 받음»은 앞 EXPORT 와 달라진 것만(되풀이 안 함 · 새것은 알림)", rvN5ok, $"{rvN5a} / {rvN5b} / {rvN5c}");

                // ── ★[검토 1206 R2] 잘린 읽기 뒤 다 쓴 파일이 왔는데(EXPORTED) 받기 전에 EPANET 이 꺼짐(Reset → ExportLost ended) → 버리지 않고 곧바로 다시 읽어 받음 ·
                //   그래도 잘렸으면(쓴 EPANET 이 끝남) 기다리지 않고 포기 · «EPANET 이 꺼져 …» 알림
                string rvFull2 = string.Join("\r\n", File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n').Select(l => l.StartsWith("NQ1\t", StringComparison.Ordinal) ? RvCol(l, 4, "230") : l));
                PullText(rvTornN);
                File.WriteAllText(EpaDockLink.ExportPath()!, rvFull2, enc);
                EpaDockLink.PutPull(EpaDockLink.ExportPath()!);
                EpaDockLink.ExportLost("", ended: true);
                bool rvR2keep = EpaDockLink.SendMustWait(doc);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                bool rvR2got = rvR2keep && Math.Abs(RvEditDia("NQ1") - 230) < 1e-6 && !EpaDockLink.TornWait && !EpaDockLink.SendMustWait(doc);
                PullText(rvTornN);
                EpaDockLink.ExportLost("", ended: true);
                bool rvR2keep2 = EpaDockLink.SendMustWait(doc) && EpaDockLink.TornWait;
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                bool rvR2gone = rvR2keep2 && !EpaDockLink.TornWait && !EpaDockLink.SendMustWait(doc) && EpaDockLink.LastNote.Contains("EPANET 이 꺼져 고친 것을 못 받음");
                Check("㊺ R2 받기 전에 EPANET 이 꺼져도 남은 파일을 곧바로 다시 읽음 — 다 썼으면 받음 · 잘렸으면 포기(꺼짐 알림)", rvR2got && rvR2gone,
                    $"다 쓴 것 받음 {rvR2got}(관경 {RvEditDia("NQ1")}) · 잘린 것 포기 {rvR2gone} · {EpaDockLink.LastNote}");
                // ── ★[검토 1206 6차 2] 받기 직전에 EPANET 이 꺼졌는데 다시 보내야 하는 받기(모양 — 절점 옮김) → 꺼진 EPANET 을 다시 띄우지 않음:
                //   캐드 앞섬(Dirty)을 켜고 저절로 보내기(SYNC)는 막음 · 알림 «EPANET 이 닫혀 있어 다음에 켤 때 보냄»
                string rvSec6 = "";
                string rvMoved = string.Join("\r\n", File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n').Select(l =>
                {
                    if (l.StartsWith('[')) rvSec6 = l.Trim().ToUpperInvariant();
                    return rvSec6 == "[COORDINATES]" && Id0(l) == "NQa" ? "NQa\t21030\t21000" : l;
                }));
                File.WriteAllText(EpaDockLink.ExportPath()!, rvMoved, enc);
                EpaDockLink.PutPull(EpaDockLink.ExportPath()!);
                EpaDockLink.ExportLost("", ended: true);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                bool rvR6 = EpaDockLink.PulledClosed && EpaDockLink.Dirty && EpaDockLink.SyncHeld && !EpaDockLink.SendMustWait(doc) && EpaDockLink.LastNote.Contains("EPANET 이 닫혀 있어 다음에 켤 때 보냄");
                Check("㊺ 6차 2 받기 직전에 EPANET 이 꺼졌으면 다시 보내야 하는 받기여도 다시 띄우지 않음 — 캐드 앞섬만 켜고 SYNC 막음 · 다음에 켤 때 보냄 알림", rvR6,
                    $"꺼진 채 받음 {EpaDockLink.PulledClosed} · 앞섬 {EpaDockLink.Dirty} · 막음 {EpaDockLink.SyncHeld} · {EpaDockLink.LastNote}");

                // ── ★[EPANET 3차 재검토 Q-b] EPANET 에서 File › New 가 끼어들어 빈 관망(관 · 절점 0개 · [END] 있음 · 표식은 그대로)이 EXPORTED 로 옴 → 받지 않음:
                //   도면 선 · 관 자료 그대로 · 알림 · 받기 기다림(거절 포함)은 풀림(전: «지운 관 = 선 통째 잘라 냄»대로 도면 선을 모두 지울 수 있었음)
                int RvEnt() { using var trE = db.TransactionManager.StartTransaction(); var msE = (BlockTableRecord)trE.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead); int nE = 0; foreach (ObjectId _ in msE) nE++; trE.Commit(); return nE; }
                int RvLines() => EpaDockLink.Cur!.Links.Count(rvL => rvL.Handle.Length > 0 && CivilUtil.FromHandle(db, rvL.Handle) is { IsNull: false, IsErased: false });
                var rvTl = File.ReadAllText(EpaDockLink.Cur!.Inp, enc).Replace("\r", "").Split('\n');
                int rvTa = Array.FindIndex(rvTl, l => l.Trim().Equals("[TITLE]", StringComparison.OrdinalIgnoreCase));
                int rvTb = Array.FindIndex(rvTl, rvTa + 1, l => l.StartsWith('['));
                string rvEmpty = string.Join("\r\n", rvTl[rvTa..rvTb].Append("[END]"));
                int rvEnt0 = RvEnt(), rvLn0 = RvLines(), rvEd0 = HydroOps.Load(db, saveSynced: false).Edits.Pipes.Count;
                double rvDia0 = RvEditDia("NQ1");
                EpaDockLink.ReloadRefused();
                PullText(rvEmpty);
                bool rvQbOk = RvEnt() == rvEnt0 && RvLines() == rvLn0 && rvLn0 > 0 && HydroOps.Load(db, saveSynced: false).Edits.Pipes.Count == rvEd0 && Math.Abs(RvEditDia("NQ1") - rvDia0) < 1e-9
                    && EpaDockLink.LastNote.Contains("EPANET 이 빈 관망을 보냄 — 받지 않음") && !EpaDockLink.SendMustWait(doc) && !EpaDockLink.ExportBusy;
                Check("㊺ Q-b EPANET 이 빈 관망을 보내면 받지 않음 — 도면 선 · 관 자료 그대로 · 알림 · 받기 기다림 풂", rvQbOk,
                    $"개체 {rvEnt0}→{RvEnt()} · 선 {rvLn0}→{RvLines()} · 관 자료 {rvEd0} · 관경 {rvDia0}→{RvEditDia("NQ1")} · 기다림 {EpaDockLink.SendMustWait(doc)} · {EpaDockLink.LastNote}");

                // ── ★[검토 1206 P9 · R3] 받기가 일찍 끝남 — 다른 도면에서 불리면 받을 파일을 되돌려 둠(연동한 도면이 앞에 오면 받음 · 잘림 셈 · 미룬 해석도 그대로) ·
                //   받을 파일 없음 = 잘림 셈 · 거절 · 기다림 · 미룬 해석을 모두 풀고 알림
                PullText(rvTornN);
                EpaDockLink.RunNotTaken();
                EpaDockLink.Pull(null!, out _);
                bool rvP9a = EpaDockLink.RunAfter && EpaDockLink.TornWait && EpaDockLink.SendMustWait(doc);
                EpaDockLink.ReloadRefused();
                EpaDockLink.PutPull(EpaDockLink.ExportPath()! + ".없음");
                EpaDockLink.Pull(doc, out _);
                bool rvP9b = !EpaDockLink.RunAfter && !EpaDockLink.TornWait && !EpaDockLink.ExportBusy && !EpaDockLink.SendMustWait(doc) && EpaDockLink.LastNote.Contains("받을 관망 파일이 없음");
                Check("㊺ P9 · R3 받기가 일찍 끝나면 — 다른 도면은 받을 파일을 되돌려 둠 · 받을 파일 없음은 잘림 셈 · 거절 · 미룬 해석을 풀고 알림", rvP9a && rvP9b,
                    $"다른 도면 되돌림 {rvP9a} · 파일 없음 풂 {rvP9b} · {EpaDockLink.LastNote}");

                // ── ★[검토 1206 P1 · R5] 잘린 파일을 기다리는 중 연동을 끔 → 다음 읽기에서 한 번에 포기(받을 파일 비움) · 알림 «못 받고 연동을 끔 — 다시 켜면 캐드 것을 보냄»
                //   (화면 없는 시험은 EPANET 이 없어 연동 끔으로 잼)
                PullText(rvTornN);
                bool rvP1w = EpaDockLink.TornWait && EpaDockLink.SendMustWait(doc);
                EpaDockLink.SetLinked(false);
                new DH.Pipe.Civil.Commands.PipeCommands().EpaDockPull();
                bool rvP1g = !EpaDockLink.TornWait && EpaDockLink.LastNote.Contains("못 받고 연동을 끔") && EpaDockLink.LastNote.Contains("캐드 것을 보냄");
                EpaDockLink.SetLinked(true);
                bool rvP1e = !EpaDockLink.SendMustWait(doc) && !EpaDockLink.PullNow();
                Check("㊺ P1 · R5 잘린 파일을 기다리다 연동을 끄면 한 번에 포기 · 받을 파일 비움 · 알림 «다시 켜면 캐드 것을 보냄»", rvP1w && rvP1g && rvP1e,
                    $"기다림 {rvP1w} · 포기 {rvP1g} · 비움 {rvP1e} · {EpaDockLink.LastNote}");
                EpaDockLink.Prepare(doc, out _, live: true);      // 기준을 지금 캐드로
            }
            finally { EpaDockLink.Caps(""); EpaDockLink.ExportWait(false); EpaDockLink.TakeRunAfter(); }
            EpaDockLink.SetLinked(false);
            EpaDockLink.Forget();
        });

        // ★[JACK 1204 스샷 «자동 분할을 끄나 켜나 선 끝을 기존 관로로 옮겨도 안 끊어져»] 외톨이 관(X: — 공급 점과 안 이어진 선)의 끝점 옮기기
        Step("㉚ 외톨이 관 끝점 옮기기(자동 분할 켬 · 끔)", () =>
        {
            static DH.Pipe.Core.Geom.P2 Q(double x, double y) => new(x, y);
            EpaMode.On(doc);
            var st = EpaMode.Of(doc)!;
            st.P.Pipes.Clear(); st.P.Meters.Clear(); st.P.Sources.Clear(); st.P.Loose.Clear(); st.P.Edits = new(); st.P.IncludeRoutes = false; st.P.AutoJoin = true;
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(6000, 6000), Q(6200, 6000) }, DiaMm = 200, Rough = 100 });
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(6100, 6050), Q(6100, 6120) }, DiaMm = 150, Rough = 100 });      // 외톨이
            st.P.Sources.Add(new DH.Pipe.Core.Hydro.RawSource { At = Q(6000, 6000), Head = 50 });
            EpaMode.Rebuild(doc, st); EpaMode.Draw(doc, st);
            void Grip(string tag, int k, double x, double y)
            {
                st.Cmd = "GRIP_STRETCH";      // 캐드 명령 안에서 손잡이로 옮긴 셈
                using (var trM = db.TransactionManager.StartTransaction()) { ((Autodesk.AutoCAD.DatabaseServices.Polyline)trM.GetObject(st.Ent[tag], OpenMode.ForWrite)).SetPointAt(k, new Point2d(x, y)); trM.Commit(); }
                st.Cmd = "";
            }
            string x1 = st.Ent.Keys.FirstOrDefault(k => k.StartsWith("X:", StringComparison.Ordinal)) ?? "";
            int before = st.Built!.Net.Pipes.Count;
            if (x1.Length > 0) Grip(x1, 0, 6100, 6000);         // 끝점을 관 한가운데로
            bool seen = st.LinkTouched.Contains(x1);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaMove();
            bool joined = st.Built!.Net.Nodes.Any(n => Math.Abs(n.X - 6100) < 1e-6 && Math.Abs(n.Y - 6000) < 1e-6);
            Check("㉚ 켬: 외톨이 관 끝점을 관 위로 옮기면 그 관을 끊고 이어짐(절점 생김)", x1.Length > 0 && seen && before == 1 && st.Built.Net.Pipes.Count == 3 && joined && !st.Ent.Keys.Any(k => k.StartsWith("X:", StringComparison.Ordinal)),
                $"외톨이 {x1} · 감지 {seen} · 관 {before} → {st.Built.Net.Pipes.Count} · 이음 절점 {joined}");
            // 끔: 옮긴 자리로만(붙이지 · 끊지 않음 — 캐드처럼)
            st.P.AutoJoin = false;
            st.P.Pipes.Add(new DH.Pipe.Core.Hydro.RawPipe { Pts = new() { Q(6150, 6080), Q(6150, 6150) }, DiaMm = 100, Rough = 100 });
            EpaMode.Rebuild(doc, st); EpaMode.Draw(doc, st);
            string x2 = st.Ent.Keys.FirstOrDefault(k => k.StartsWith("X:", StringComparison.Ordinal)) ?? "";
            int mid = st.Built!.Net.Pipes.Count;
            if (x2.Length > 0) Grip(x2, 0, 6150, 6010);
            new DH.Pipe.Civil.Commands.PipeCommands().EpaMove();
            bool movedOnly = st.P.Pipes.Any(q => q.Pts.Count == 2 && Math.Abs(q.Pts[0].X - 6150) < 1e-6 && Math.Abs(q.Pts[0].Y - 6010) < 1e-6 && Math.Abs(q.Pts[^1].Y - 6150) < 1e-6);
            Check("㉚ 끔: 옮긴 자리로만(안 붙음 · 안 끊음)", x2.Length > 0 && movedOnly && st.Built!.Net.Pipes.Count == mid && st.Ent.Keys.Any(k => k.StartsWith("X:", StringComparison.Ordinal)),
                $"외톨이 {x2} · 옮김 {movedOnly} · 관 {mid} → {st.Built!.Net.Pipes.Count}");
            st.P.Pipes.Clear(); st.P.Sources.Clear(); st.P.Edits = new(); st.P.AutoJoin = true;
            EpaMode.Off(doc);
        });

        DockTools(doc, db);      // ★[JACK 1206] EPANET 도킹 칸 단추들 — SelfTest.EpaDockTools.cs
        DockDemand(doc, db);     // ★[0.72] 수요 배분 · 누수 배분 · 패턴 만들기(도킹 칸 카드)
        DockSym(doc, db);        // ★[JACK 1206] 펌프 · 밸브 기호 · 절점 · 펌프 · 밸브 지우기 · 관망에 닿은 새 선 — SelfTest.EpaDockSym.cs
        DockQuick(doc, db);      // ★[JACK 1211] 연동 즉각 반영(이어 쓰기 · 저장 한 번 · 기호 새것만 = 통째로와 같음) — SelfTest.EpaDockQuick.cs
        DockDelta(doc, db);      // ★[JACK 1211 v2] 바뀐 것만 보내기(새 선 어림 · 차이 묶음 · 받기 뒤 차이 · 임시 묶음 걷어 내기 · 거절 → 통째로) — SelfTest.EpaDockDelta.cs
        DockLoad(doc, db);       // ★[JACK 1206] [INP 불러오기] — SelfTest.EpaDockLoad.cs
        Finish(dir);
    }

    /// <summary>이름이 그 말로 시작하는 레이어 위의 모형 객체 수.</summary>
    private static int CountOnLayerPrefix(Database db, string prefix)
    {
        int n = 0;
        using var tr = db.TransactionManager.StartTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.IsErased) continue;
            if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer.StartsWith(prefix, StringComparison.Ordinal)) n++;
        }
        tr.Commit();
        return n;
    }

    /// <summary>시험용 선 SHP(+ DBF: 관경 · 심도 두 칸)를 쓴다.</summary>
    private static void WriteTestShp(string shp, (double X, double Y)[][] lines, (string Dia, string Dep)[] attr)
    {
        static int Be(int v) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v);
        using (var w = new BinaryWriter(File.Create(shp)))
        {
            w.Write(Be(9994)); for (int i = 0; i < 5; i++) w.Write(0); w.Write(Be(0)); w.Write(1000); w.Write(3);
            for (int i = 0; i < 8; i++) w.Write(0.0);
            int no = 1;
            foreach (var ln in lines)
            {
                int bytes = 4 + 32 + 4 + 4 + 4 + 16 * ln.Length;
                w.Write(Be(no++)); w.Write(Be(bytes / 2));
                w.Write(3); for (int i = 0; i < 4; i++) w.Write(0.0);
                w.Write(1); w.Write(ln.Length); w.Write(0);
                foreach (var p in ln) { w.Write(p.X); w.Write(p.Y); }
            }
        }
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var kr = System.Text.Encoding.GetEncoding(949);
        using (var w = new BinaryWriter(File.Create(Path.ChangeExtension(shp, ".dbf"))))
        {
            (string Name, int Len)[] f = { ("관경", 8), ("심도", 8) };
            int recLen = 1 + f.Sum(x => x.Len), headLen = 32 + 32 * f.Length + 1;
            w.Write((byte)3); w.Write(new byte[3]); w.Write(attr.Length); w.Write((ushort)headLen); w.Write((ushort)recLen); w.Write(new byte[20]);
            foreach (var (name, len) in f)
            {
                var nb = new byte[11]; var src = kr.GetBytes(name); Array.Copy(src, nb, Math.Min(src.Length, 10));
                w.Write(nb); w.Write((byte)'C'); w.Write(new byte[4]); w.Write((byte)len); w.Write(new byte[15]);
            }
            w.Write((byte)0x0D);
            foreach (var (dia, dep) in attr)
            {
                w.Write((byte)' ');
                w.Write(kr.GetBytes(dia.PadRight(8)));
                w.Write(kr.GetBytes(dep.PadRight(8)));
            }
        }
    }

    /// <summary>평면 조각 뷰포트 = 보는 곳(ViewTarget)이 원점이 아닌 것(종단 · 횡단 뷰포트는 원점을 기준으로 본다).</summary>
    private static List<PipeSheets.VpInfo> PlanVps((int Frames, List<PipeSheets.VpInfo> Vps, List<string> Texts, int Norths) tab)
        => tab.Vps.Where(v => Math.Abs(v.Tx) + Math.Abs(v.Ty) > 1e-9).ToList();

    /// <summary>
    /// «평면 및 종단면도» 한 장의 짜임: 종단 뷰포트는 장마다 하나 · 축척 = 가로 축척 · 그림 자리의 아래쪽 /
    /// 평면 조각은 모두 종단 뷰포트 위 · 서로 맞붙어 한 띠 · 축척은 가로 축척에서 폭 맞춤(3 % 안)만큼만 큼.
    /// </summary>
    private static bool SheetLayoutOk((int Frames, List<PipeSheets.VpInfo> Vps, List<string> Texts, int Norths) tab, PipeSheets.Result r, out string text)
    {
        var plan = PlanVps(tab);
        var prof = tab.Vps.Except(plan).ToList();
        double cs = 1000.0 / r.Set!.Scale;
        bool ok = prof.Count == r.Set.Sheets && prof.All(v => Math.Abs(v.Scale - cs) < 1e-9 && Math.Abs(v.Twist) < 1e-12) && plan.All(v => v.Scale >= cs * (1 - 1e-9) && v.Scale <= cs * 1.03 + 1e-9);
        double gapMax = 0, bandH = 0;
        for (int k = 0; k < prof.Count && ok; k++)
        {
            double x0 = prof[k].Cx - prof[k].W / 2, x1 = prof[k].Cx + prof[k].W / 2, top = prof[k].Cy + prof[k].H / 2;
            var mine = plan.Where(v => v.Cx > x0 && v.Cx < x1).OrderBy(v => v.Cx).ToList();
            if (mine.Count == 0) { ok = false; break; }
            // 위에 있다 · 같은 높이 · 서로 맞붙음
            ok &= mine.All(v => v.Cy + v.H / 2 <= top + 1e-6 && Math.Abs(v.H - mine[0].H) < 1e-6 && Math.Abs(v.Cy - mine[0].Cy) < 1e-6);
            for (int i = 0; i + 1 < mine.Count; i++) gapMax = Math.Max(gapMax, Math.Abs((mine[i].Cx + mine[i].W / 2) - (mine[i + 1].Cx - mine[i + 1].W / 2)));
            bandH = mine[0].H;
        }
        ok &= bandH >= DH.Pipe.Core.Draw.SheetGeom.PlanMin;
        text = $"종단 뷰포트 {prof.Count}(축척 {string.Join(",", prof.Select(v => v.Scale.ToString("0.###")))} · 높이 {prof.FirstOrDefault()?.H:0.#} mm) · 평면 띠 높이 {bandH:0.#} mm · 조각 축척 {string.Join(",", plan.Select(v => v.Scale.ToString("0.####")))} · 조각 사이 틈 {gapMax:0.######} mm";
        return ok;
    }

    /// <summary>
    /// 평면 측점과 종단 측점의 가로 어긋남(종이 mm): 조각 양 끝에서 가장 큰 값 · 조각 안(20 등분 + 꼭짓점)에서 가장 큰 값 ·
    /// 조각 양 끝에서 노선이 띠의 가운데 높이에서 벗어난 값(매치라인에서 노선이 이어져 보이는지).
    /// </summary>
    private static (double End, double Mid, double Y) AlignErr((int Frames, List<PipeSheets.VpInfo> Vps, List<string> Texts, int Norths) tab, PipeSheets.Result r, DH.Pipe.Core.Quantity.PlanLine line)
    {
        var plan = PlanVps(tab);
        var prof = tab.Vps.Except(plan).OrderBy(v => v.Cx).ToList();
        double end = 0, mid = 0, yv = 0;
        foreach (var (sheet, pc) in r.Pieces)
        {
            var vp = plan.FirstOrDefault(v => Math.Abs(v.Tx - pc.Cx) < 1e-6 && Math.Abs(v.Ty - pc.Cy) < 1e-6 && Math.Abs(v.Twist - pc.RotRad) < 1e-9);
            if (vp == null || sheet >= prof.Count) return (99, 99, 99);
            double f = r.Set!.Scale / 1000.0;
            // 종단: 측점 s 의 모형 가로 = 종단 첫 장의 왼쪽 + s + 그 장의 밀림
            double ProfX(double s) => prof[sheet].ToPaper(r.AnchorX + s + r.Set.StaShift[sheet], r.AnchorY + 100 * f).X;
            double PlanX(double s, out double y) { var q = line.PointAt(s); var w = vp.ToPaper(q.X, q.Y); y = w.Y; return w.X; }
            foreach (double s in new[] { pc.StaFrom, pc.StaTo })
            {
                end = Math.Max(end, Math.Abs(PlanX(s, out double y) - ProfX(s)));
                yv = Math.Max(yv, Math.Abs(y - vp.Cy));
            }
            var inner = Enumerable.Range(1, 19).Select(i => pc.StaFrom + pc.LengthM * i / 20.0).ToList();
            for (int i = 0; i < line.Pts.Count; i++) if (line.Cum[i] > pc.StaFrom + 1e-6 && line.Cum[i] < pc.StaTo - 1e-6) inner.Add(line.Cum[i]);
            foreach (double s in inner) mid = Math.Max(mid, Math.Abs(PlanX(s, out _) - ProfX(s)));
        }
        return (end, mid, yv);
    }

    /// <summary>옛 판(v0.2.0)이 만든 것 같은 탭 하나 — 표식의 종류를 옛 글자(PLAN · PROF)로.</summary>
    private static void MakeOldTab(Database db, string name, string code, string routeHandle)
    {
        var id = LayoutManager.Current.CreateLayout(name);
        using var tr = db.TransactionManager.StartTransaction();
        var lo = (Layout)tr.GetObject(id, OpenMode.ForWrite);
        if (lo.ExtensionDictionary.IsNull) lo.CreateExtensionDictionary();
        var xd = (DBDictionary)tr.GetObject(lo.ExtensionDictionary, OpenMode.ForWrite);
        var xr = new Xrecord { Data = new ResultBuffer(new[] { code, routeHandle, "v0.2.0", "0", "2026-11-27 21:00", lo.Handle.ToString() }.Select(v => new TypedValue((int)DxfCode.Text, v)).ToArray()) };
        xd.SetAt(PipeSheets.TabTag, xr);
        tr.AddNewlyCreatedDBObject(xr, true);
        tr.Commit();
    }

    private static int CountOnLayer(Database db, string group, string layer)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
        int n = 0;
        if (gd.Contains(group))
            foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(group), OpenMode.ForRead)).GetAllEntityIds())
                if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Entity e && e is not DBText && string.Equals(e.Layer, layer, StringComparison.OrdinalIgnoreCase)) n++;
        tr.Commit();
        return n;
    }

    private static string[] TagOf(Transaction tr, DBObject o)
    {
        try
        {
            if (o.ExtensionDictionary.IsNull) return Array.Empty<string>();
            var xd = (DBDictionary)tr.GetObject(o.ExtensionDictionary, OpenMode.ForRead);
            if (!xd.Contains(PipeSheets.TabTag)) return Array.Empty<string>();
            return ((Xrecord)tr.GetObject(xd.GetAt(PipeSheets.TabTag), OpenMode.ForRead)).Data?.AsArray().Select(v => v.Value?.ToString() ?? "").ToArray() ?? Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    private static int CountTabs(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        int n = 0;
        foreach (DBDictionaryEntry de in (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead))
            if (TagOf(tr, tr.GetObject(de.Value, OpenMode.ForRead)).Length >= 4) n++;
        tr.Commit();
        return n;
    }

    private static int CountSetups(Database db)
    {
        using var tr = db.TransactionManager.StartTransaction();
        int n = 0;
        foreach (DBDictionaryEntry de in (DBDictionary)tr.GetObject(db.PlotSettingsDictionaryId, OpenMode.ForRead))
            if (TagOf(tr, tr.GetObject(de.Value, OpenMode.ForRead)).Length >= 4) n++;
        tr.Commit();
        return n;
    }

    /// <summary>그 탭의 한 장(기본 = 첫 장)을 A3 페이지 설정으로 PDF 로 뽑는다(눈 확인용).</summary>
    private static string PlotFirstSheet(Document doc, string tab, string pdf, int sheetNo = 1)
    {
        var db = doc.Database;
        try { File.Delete(pdf); } catch { }
        var lm = LayoutManager.Current;
        lm.CurrentLayout = tab;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var lo = (Layout)tr.GetObject(lm.GetLayoutId(tab), OpenMode.ForRead);
            var kind = TagOf(tr, lo);
            PlotSettings? named = null;
            foreach (DBDictionaryEntry de in (DBDictionary)tr.GetObject(db.PlotSettingsDictionaryId, OpenMode.ForRead))
            {
                var ps0 = tr.GetObject(de.Value, OpenMode.ForRead);
                var t = TagOf(tr, ps0);
                if (t.Length >= 4 && t[0] == kind[0] && t[2] == sheetNo.ToString(System.Globalization.CultureInfo.InvariantCulture) && t[3] == "A3") { named = (PlotSettings)ps0; break; }
            }
            if (named == null) return "A3 페이지 설정 없음";
            using var ps = new PlotSettings(false);
            ps.CopyFrom(named);
            var pi = new Autodesk.AutoCAD.PlottingServices.PlotInfo { Layout = lo.ObjectId, OverrideSettings = ps };
            var piv = new Autodesk.AutoCAD.PlottingServices.PlotInfoValidator { MediaMatchingPolicy = Autodesk.AutoCAD.PlottingServices.MatchingPolicy.MatchEnabled };
            piv.Validate(pi);
            using var pe = Autodesk.AutoCAD.PlottingServices.PlotFactory.CreatePublishEngine();
            pe.BeginPlot(null, null);
            pe.BeginDocument(pi, doc.Name, null, 1, true, pdf);
            using var ppi = new Autodesk.AutoCAD.PlottingServices.PlotPageInfo();
            pe.BeginPage(ppi, pi, true, null);
            pe.BeginGenerateGraphics(null);
            pe.EndGenerateGraphics(null);
            pe.EndPage(null);
            pe.EndDocument(null);
            pe.EndPlot(null);
            tr.Commit();
        }
        lm.CurrentLayout = "Model";
        var fi = new FileInfo(pdf);
        return fi.Exists ? $"{fi.Length} 바이트" : "파일 안 생김";
    }

    /// <summary>모형 공간에서 그 표식이 달린 객체 수(묶음에 들었든 아니든).</summary>
    private static int Tagged(Database db, string name)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        int n = 0;
        foreach (ObjectId id in ms)
        {
            using var xd = tr.GetObject(id, OpenMode.ForRead).GetXDataForApplication(CivilUtil.TagApp);
            if (xd == null) continue;
            foreach (TypedValue tv in xd)
                if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string v && v == name) { n++; break; }
        }
        tr.Commit();
        return n;
    }

    private void Finish(string dir)
    {
        _watch = false;
        _step = "끝(결과 쓰기)";
        try { File.WriteAllText(_stepFile, _step, new UTF8Encoding(false)); } catch { }
        string sum = $"# 자가 시험 pass {_pass} · fail {_fail}";
        _out.AppendLine(sum);
        try { AcadApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + sum + "\n"); } catch { }
        try { File.WriteAllText(Path.Combine(dir, "selftest.txt"), _out.ToString(), new UTF8Encoding(false)); } catch { }
        PipeLog.Line("[자가 시험] " + sum);
    }
}
