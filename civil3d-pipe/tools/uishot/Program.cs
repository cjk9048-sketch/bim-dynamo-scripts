// DH 관로 — 화면 밖 그리기(Civil 없이).
// 도킹 창을 시범 자료로 채워 PNG 로 찍고, 리본 단추 그림을 한 장에 모아 찍는다 — 눈으로 확인하는 용도.
// 쓰기: dotnet run --project tools/uishot -- <출력 폴더>
// ※ 창을 채우는 함수(PipePanel.Fill)와 그림(PipeIcons)은 Autodesk 형을 안 쓰므로 Civil 없이 돈다.
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DH.Pipe.Civil;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Preview;

namespace DH.Pipe.UiShot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "dhpipe-uishot");
        Directory.CreateDirectory(outDir);
        _ = new Application();                       // pack:// 주소 · 기본 꾸밈을 쓸 수 있게
        if (args.Length > 1 && args[1] == "epa") { EpaWindows(outDir); return 0; }      // EPANET 모드의 창(패턴 · 곡선)만
        if (args.Length > 1 && args[1] == "dock") { DockWindows(outDir); return 0; }    // 도킹 EPANET 연동 표시 · 설명 창(JACK 1205)
        if (args.Length > 1 && args[1] == "demand") { DemandWindows(outDir); return 0; }    // 도킹 칸 카드 · 수요 · 누수 · 패턴 창(0.72)
        if (args.Length > 1 && args[1] == "dbf") { DbfShots(outDir); return 0; }      // DBF 속성편집기 표(찾기 줄 · 필터 창 — JACK 1207)
        if (args.Length > 1 && args[1] == "icons") { Icons(Path.Combine(outDir, "icons.png")); return 0; }      // 리본 그림만 빨리

        // ---------------------------------------------------------------- 시범 자료(엔진 미리보기와 같은 것)
        var c = Demo.Context(out Pl ground);
        var route = c.Route;
        route.AlignHandle = "DEMO";
        c.Profile = InitialProfile.Make(ground, route, avoid: true).Line;
        route.Appts.AddRange(Guide.Make(c.Profile, route));
        var rows = RouteEngine.BuildRows(c, ground.X0, ground.X1);
        var earth = EarthTable.Build(rows, route.Std.DepthLimit);
        var issues = ProfileCheck.Run(c.Profile, ground, route);

        // ---------------------------------------------------------------- ① 도킹 창
        var d = new PanelData { Route = route, SurfText = "원지반 = 시험 지형" };
        d.SetRoute(route, c.Plan.Length, c.Plan.Deflections().Count, c.Zones.Count, Array.Empty<string>());
        d.SetCalc(route, c.Profile.Pvi.Count, rows, earth, issues.Count);
        d.SetStrata(route, new[] { "매립토=토사", "풍화암=풍화암", "연암=연암" }, true);
        d.Sheet = new SheetInput { Project = "○○ 송수관로 공사", NoPrefix = "C-", NoStart = 101 };
        d.SheetText = "아직 없음";
        d.Frames = new List<(string, string)> { ("KWATER", "K-water(기본)"), ("SIMPLE", "단순 도곽") };
        d.FrameCurrent = "KWATER";
        // 굽은 점 줄 — 창과 같은 꼴(정상 · ⚠ 옮기기/나누기 · ⚠ 못 옮김)
        d.BendRows.Add(new BendRow { Text = "IP.1  No.3+5.20  좌 47.2°  →  45° · Δ 47.2° · 이음 1.1°×2", Degs = { 90, 45, 22.5, 11.25 } });
        d.BendRows.Add(new BendRow { Text = "IP.2  No.8+0.00  우 68.2°  →  ⚠ 미정 · Δ 68.2°(45°: 이음 11.6° > 허용 4°)", Warn = true, Vertex = 2, Degs = { 90, 45, 22.5, 11.25 },
            MoveWhy = "45° 로 맞추려면 6.20 m 옮겨야 함(허용폭 1 m)", SplitText = "45° + 단관 1 m + 22½°", SplitXy = new double[] { 0, 0, 1, 1, 2, 2, 3, 3 } });
        d.BendRows.Add(new BendRow { Text = "IP.3  No.12+4.10  좌 37.0°  →  ⚠ 미정 · Δ 37.0°(45°: 이음 4.0° > 허용 4°)", Warn = true, Vertex = 3, Degs = { 90, 45, 22.5, 11.25 },
            MoveText = "0.42 m → 45° · Δ 45.0°", MoveXy = new double[] { 0, 0, 1, 1, 2, 2 }, SplitWhy = "22½° + 단관 1 m + 11¼°: 앞 직선 부족" });
        route.Tees.Add(new Tee { Sta = 180, Dn = 150, Side = 1 });
        route.Tees.Add(new Tee { Sta = 420, Dn = 100, Side = -1 });
        d.Surfaces = new List<string> { "원지반", "시험 지형" };
        d.SurfCurrent = "시험 지형";
        d.HasProfile = true;
        d.Issues.Add("[토피] No.5+0.00 토피 1.05 < 1.20");
        var panel = new PipePanel();
        panel.Fill(d);
        // 단계마다 한 장(맨 위 드롭박스로 고른 모습)
        for (int st = 0; st < 8; st++)
        {
            panel.GoStage(st);
            Shot(panel, PipePanel.PanelWidth, null, Path.Combine(outDir, $"stage_{st}.png"));
        }
        panel.GoStage(4);
        // 따로 뜨는 창: 평면 창 · 지장물 창(맨 위 도움말 애니메이션 포함)
        route.Appts.Add(new Appurtenance { Sta = 120, Kind = ApptKind.GateValve, Auto = false });
        route.ExtraStations.Add(233.5);
        var planWin = new PipePanel(2);
        planWin.Fill(d);
        planWin.DemoAt("bend", 4.0);
        Shot(planWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_plan.png"));
        d.ProfBends.AddRange(new[] { "No.0+10.00  수평곡관 41.5°  →  D=150x45°", "No.1+14.00  수평곡관 12.0°  →  D=150x11+1/4°", "No.1+32.60  수직곡관 20.4°  →  D=150x22+1/2°", "No.2+20.50  수평곡관 54.7°  →  D=150x45°+11+1/4°" });
        { int bi = 0; foreach (string bl in d.ProfBends) { d.ProfBendRows.Add(new ProfBendRow { Sta = 10 + 20 * bi, Vertical = bl.Contains("수직"), Text = bl, Ok = bi != 3, Note = "남는 각 1.0°" }); bi++; } }
        d.ProfBendSum = "수량: D150 45° 2개 · D150 22+1/2° 1개 · D150 11+1/4° 2개";
        var profWin = new PipePanel(3);
        profWin.Fill(d);
        profWin.DemoAt("blabel", 4.2);
        Shot(profWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_prof.png"));
        profWin.PickBend(70, false);        // 조정이 필요한 수평곡관을 고른 모습
        Shot(profWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_prof_pick.png"));
        profWin.PickBend(50, true);         // 정상인 수직곡관을 고른 모습
        Shot(profWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_prof_pick2.png"));
        var groundWin = new PipePanel(0);
        groundWin.Fill(d);
        groundWin.DemoAt("ground", 3.4);
        Shot(groundWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_ground.png"));
        var obstWin = new PipePanel(1);
        obstWin.Fill(d);
        obstWin.SetShp(@"C:\자료\하수관로.shp", new[] { "FTR_IDN", "관경", "심도", "재질" });
        obstWin.DemoAt("shp", 4.6);
        Shot(obstWin, PipePanel.PanelWidth, null, Path.Combine(outDir, "win_obst.png"));
        // 도움말 장면마다 끝 그림 · 가운데 그림
        var demo = new PipeDemoView();
        foreach (string key in PipeDemoView.Keys)
        {
            demo.DrawAt(key, PipeDemoView.PeriodOf(key));
            Shot(demo, 440, null, Path.Combine(outDir, $"demo_{key}_end.png"));
            demo.DrawAt(key, PipeDemoView.PeriodOf(key) * 0.45);
            Shot(demo, 440, null, Path.Combine(outDir, $"demo_{key}_mid.png"));
        }
        // 실제 도킹 창 크기(첫 화면) · 전체 길이(스크롤 끝까지)
        Shot(panel, PipePanel.PanelWidth, 780, Path.Combine(outDir, "panel_first.png"));
        double full = Shot(panel, PipePanel.PanelWidth, null, Path.Combine(outDir, "panel_full.png"));
        Console.WriteLine($"도킹 창: 너비 {PipePanel.PanelWidth} · 전체 높이 {full:0}");
        // 공법이 다른 단면 몇 장(미리보기 칸이 공법마다 어떻게 보이는지)
        var secs = d.Secs;
        var seen = new HashSet<MethodKind>();
        for (int i = 0; i < secs.Count; i++)
        {
            if (!secs[i].Ok || !seen.Add(secs[i].Method)) continue;
            panel.Go(i);
            Shot(panel, PipePanel.PanelWidth, null, Path.Combine(outDir, $"panel_sec_{secs[i].Method}.png"));
        }
        // 좁은 도킹(사용자가 줄였을 때) · 빈 도면(노선 없음)
        Shot(panel, PipePanel.PanelWidth - 40, 780, Path.Combine(outDir, "panel_narrow.png"));
        var empty = new PipePanel();
        empty.Fill(new PanelData { SurfText = "원지반 없음 → [원지반 만들기]", RouteText = "노선 없음 → [노선 만들기]" });
        Shot(empty, PipePanel.PanelWidth, 780, Path.Combine(outDir, "panel_empty.png"));

        // ---------------------------------------------------------------- ①-1 터파기 횡단 작성기 · 터파기 구간 설정(JACK 1201)
        {
            var tAsp = new TrenchType { Name = "ASP 포장구간", Clearance = 0.2, SlopeSoil = 0.3, SlopeWr = 0.3, SlopeRock = 0.1, Bedding = 0.1, ZoneTop = 0.2, PaveCutExtra = 0.15, Surface = SurfaceKind.Asphalt };
            tAsp.Layers.AddRange(new[] { new PaveLayer { Name = "표층", Thk = 0.05, Vertical = true }, new PaveLayer { Name = "기층", Thk = 0.10, Vertical = true }, new PaveLayer { Name = "보조기층", Thk = 0.20 }, new PaveLayer { Name = "동상방지층", Thk = 0.20 } });
            var tShore = new TrenchType { Name = "가시설(조립식)", Clearance = 0.5, SlopeSoil = 0, SlopeWr = 0, SlopeRock = 0, Bedding = 0.1, ZoneTop = 0.2, Shore = MethodKind.ShoreSk, Surface = SurfaceKind.Asphalt };
            tShore.Layers.AddRange(tAsp.Layers.Take(3).Select(l => l.Clone()));
            var tSheet = new TrenchType { Name = "시트파일 + 보호공", Clearance = 0.6, SlopeSoil = 0, SlopeWr = 0, SlopeRock = 0, Bedding = 0.2, ZoneTop = 0.3, Shore = MethodKind.SheetPile, Embed = 2.5, Protect = ProtectKind.Full, ProtectT = 0.2 };
            var tSoil = new TrenchType { Name = "토사 구간", Clearance = 0.2, SlopeSoil = 0.5, SlopeWr = 0.5, SlopeRock = 0.1, Bedding = 0.1, ZoneTop = 0.2, Surface = SurfaceKind.Unpaved, Protect = ProtectKind.Slab, ProtectT = 0.15 };
            var types = new List<TrenchType> { tAsp, tShore, tSheet, tSoil };
            foreach (var t in types)
            {
                var tw = TrenchTypeWindow.Make(route.Std, types, t.Name);
                Shot((FrameworkElement)tw.Content, 1560, 860, Path.Combine(outDir, $"trench_{types.IndexOf(t)}.png"), 1.5);
            }
            var tw0 = TrenchTypeWindow.Make(route.Std, new List<TrenchType>());
            Shot((FrameworkElement)tw0.Content, 1560, 860, Path.Combine(outDir, "trench_base.png"), 1.5);

            // 토적표 만들기 창 — 샘플 꼴(묶은 칸) · 수식 칸을 고른 모습 · 한 줄씩 양식
            {
                var okSecs = secs.Where(q => q.Ok).ToList();
                var keysT = DH.Pipe.Core.Draw.SectionDrawing.TableKeys(okSecs);
                var smp = okSecs.Count > 0 ? okSecs[okSecs.Count / 2] : null;
                var xw = XsecTableWindow.Make(null, smp, keysT, route.Std.DepthLimit, 100, okSecs);
                Shot((FrameworkElement)xw.Content, 1360, 860, Path.Combine(outDir, "table_sample.png"), 1.5);
                xw.PickCell(6, 2);
                Shot((FrameworkElement)xw.Content, 1360, 860, Path.Combine(outDir, "table_formula.png"), 1.5);
                var xw2 = XsecTableWindow.Make(DH.Pipe.Core.Draw.TableBook.All(route.Std.DepthLimit)[1].Make(), smp, keysT, route.Std.DepthLimit, 100, new[] { new DH.Pipe.Core.Section.SectionResult() });
                Shot((FrameworkElement)xw2.Content, 1360, 860, Path.Combine(outDir, "table_missing.png"), 1.5);
            }

            var r2 = PipeJson.Clone(route);
            r2.AlignHandle = "DEMO";
            r2.TrenchTypes = types;
            r2.Methods.Clear();
            double len = c.Plan.Length;
            void Span(double a, double b, TrenchType? t, MethodKind k = MethodKind.Open)
            {
                var m = new MethodSpan { StaFrom = len * a, StaTo = len * b, Kind = k };
                t?.ApplyTo(m);
                r2.Methods.Add(m);
            }
            Span(0.00, 0.22, tAsp); Span(0.22, 0.34, tShore); Span(0.34, 0.40, tSheet); Span(0.52, 0.60, null, MethodKind.Jacking); Span(0.60, 0.86, tAsp);
            r2.DefaultTrenchType = tSoil.Name;
            r2.ApplyTrenchTypes();
            var mapPts = new List<(double S, double X, double Y)>();
            for (int i = 0; i < c.Plan.Pts.Count; i++) mapPts.Add((c.Plan.Cum[i], c.Plan.Pts[i].X, c.Plan.Pts[i].Y));
            var c3 = new DH.Pipe.Core.Quantity.RouteContext { Route = r2, Plan = c.Plan, Tin = c.Tin, Profile = c.Profile, Zones = c.Zones, Curbs = c.Curbs, Features = c.Features, Strata = c.Strata };
            var swT = System.Diagnostics.Stopwatch.StartNew();
            var slices3 = DH.Pipe.Core.Draw.Trench3D.Build(c3);
            long tBuild = swT.ElapsedMilliseconds; swT.Restart();
            var sceneT = DH.Pipe.Core.Draw.Trench3DMesh.Build(slices3, _ => (0.5, 0.5, 0.5));
            Console.WriteLine($"3D 다시 만들기 시간: 단면 {tBuild} ms · 그물 {swT.ElapsedMilliseconds} ms(꼭짓점 {sceneT.V.Count / 14})");
            Console.WriteLine($"3D 장 {slices3.Count} · 터파기 {slices3.Count(q => q.Trench.Count >= 3)} · 땅 {slices3.Count(q => q.Ground.Count >= 2)}");
            // 웹 3D 화면이 읽는 폴더(브라우저로 따로 찍어 본다)
            {
                var pal = new[] { Color.FromRgb(0x27, 0xC8, 0xE6), Color.FromRgb(0xF2, 0x8C, 0x45), Color.FromRgb(0x8C, 0x8E, 0xF0), Color.FromRgb(0xE8, 0x63, 0xB0) };
                string wdir = Path.Combine(outDir, "web3d");
                bool cut = Web3DScene.Write(wdir, slices3, i => i < 0 ? Color.FromRgb(0x6F, 0x79, 0x80) : pal[i % pal.Length], 1, true, true, null);
                Console.WriteLine($"웹 3D 폴더: {wdir} · 터파기 {(cut ? "있음" : "없음")} · scene.bin {new FileInfo(Path.Combine(wdir, "scene.bin")).Length / 1024} KB");
            }
            // 실제 웹 보기 부품으로 띄워 본다(인자에 web 이 있을 때 · 화면 밖 창) — 뜨는지 · 장면을 읽는지 · 그려진 그림
            if (args.Contains("web"))
            {
                var pal2 = new[] { Color.FromRgb(0x27, 0xC8, 0xE6), Color.FromRgb(0xF2, 0x8C, 0x45), Color.FromRgb(0x8C, 0x8E, 0xF0), Color.FromRgb(0xE8, 0x63, 0xB0) };
                var view = new Web3DView();
                var win = new Window { Width = 1000, Height = 720, Left = -3000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, Content = view, Title = "웹 3D 시험" };
                string result = "시간 넘김(20초)";
                bool done = false;
                view.Ready += n => { result = $"읽음 · 세모 번호 {n}"; done = true; };
                view.Failed += why => { result = "못 띄움 — " + why; done = true; };
                win.Show();
                // 웹 보기는 창의 일 처리 고리가 돌고 있어야 뜬다 → 고리를 돌리면서 기다린다
                void Pump(Func<bool> stop, double seconds)
                {
                    var frame = new DispatcherFrame();
                    var until = DateTime.UtcNow.AddSeconds(seconds);
                    var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                    tick.Tick += (_, _) => { if (stop() || DateTime.UtcNow > until) { tick.Stop(); frame.Continue = false; } };
                    tick.Start();
                    Dispatcher.PushFrame(frame);
                }
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                {
                    view.Set(slices3, i => i < 0 ? Color.FromRgb(0x6F, 0x79, 0x80) : pal2[i % pal2.Length], false);
                    view.Select(1);
                }));
                Pump(() => done, 25);
                Console.WriteLine("웹 보기 시험: " + result);
                if (done && result.StartsWith("읽음"))
                {
                    Pump(() => false, 2);
                    var cap = view.CaptureAsync(Path.Combine(outDir, "web_host.png"));
                    Pump(() => cap.IsCompleted, 10);
                    Console.WriteLine("웹 보기 그림: " + (cap.IsCompletedSuccessfully ? "찍음" : "못 찍음 " + cap.Exception?.GetBaseException().Message));
                }
                view.Close();
                win.Close();
            }
            var sw3 = TrenchSpanWindow.Make(r2, mapPts, -2, slices3);
            Shot((FrameworkElement)sw3.Content, 1320, 800, Path.Combine(outDir, "span_window_3d_all.png"), 1.5);
            foreach (var (sel, name, dist, yaw, pitch) in new[] { (1, "shore", 15.0, 0.0, 30.0), (0, "open", 15.0, 0.0, 30.0) })
            {
                var swn = TrenchSpanWindow.Make(r2, mapPts, sel, slices3);
                swn.Look3D(dist, yaw, pitch);
                Shot((FrameworkElement)swn.Content, 1320, 800, Path.Combine(outDir, $"span_window_3d_{name}.png"), 1.5);
            }
            var sw = TrenchSpanWindow.Make(r2, mapPts, 1, slices3);
            Shot((FrameworkElement)sw.Content, 1320, 800, Path.Combine(outDir, "span_window.png"), 1.5);
            // 위성 배경 시험: 시범 노선을 중부원점의 아무 자리(공개 지도 범위)로 옮겨 타일을 받아 깐다
            if (args.Length > 1 && args[1] == "sat")
            {
                var far = mapPts.Select(p => (p.S, p.X + 200000.0, p.Y + 551000.0)).ToList();
                var sw2 = TrenchSpanWindow.Make(r2, far, 1);
                double fx0 = far.Min(p => p.Item2), fx1 = far.Max(p => p.Item2), fy0 = far.Min(p => p.Item3), fy1 = far.Max(p => p.Item3), pad = 250;
                var (pic, note) = Task.Run(() => PipeSat.Load(fx0 - pad, fy0 - pad, fx1 + pad, fy1 + pad, 127, 600000)).GetAwaiter().GetResult();
                Console.WriteLine("위성 배경: " + (pic == null ? "없음" : $"{pic.Image.PixelWidth}×{pic.Image.PixelHeight}") + " " + note);
                sw2.Backdrop(pic);
                Shot((FrameworkElement)sw2.Content, 1320, 800, Path.Combine(outDir, "span_window_sat.png"), 1.5);
            }
        }

        // ---------------------------------------------------------------- ①-2 지층 창(보링공 표 · 기둥 미리보기)
        double Gz(double x, double y) => DemoTerrain.Z(x, y);
        BoreHole Bh(string name, double x, double y, double? water, params double?[] v) => new() { Name = name, X = x, Y = y, Water = water, V = v.ToList() };
        var byGl = new BoreData { ByThickness = false, Layers = BoreData.Seed(false) };
        byGl.Holes.Add(Bh("BH1", 50, 5, Gz(50, 5) - 1.5, Gz(50, 5) - 3.0, Gz(50, 5) - 4.2));
        byGl.Holes.Add(Bh("BH2", 300, 60, Gz(300, 60) - 0.8, Gz(300, 60) - 1.6, Gz(300, 60) - 3.1, Gz(300, 60) - 6.0));
        byGl.Holes.Add(Bh("BH3", 560, 28, null, Gz(560, 28) - 4.4));
        byGl.Holes.Add(Bh("BH4", 900, 28, null));                                   // 원지반 밖
        var strata = new PipeStrataPanel { Offline = true };
        strata.Fill(byGl, (x, y) => x < 700 ? Gz(x, y) : null, "시험 지형");
        Shot(strata, PipeStrataPanel.PanelWidth, null, Path.Combine(outDir, "strata_gl.png"));
        var byTh = new BoreData { ByThickness = true, Layers = BoreData.Seed(true) };
        byTh.Holes.Add(Bh("BH1", 50, 5, 2.5, 1.0, 2.0, 1.5));
        byTh.Holes.Add(Bh("BH2", 300, 60, 1.2, 0.5, 1.1, 2.4, 3.0));
        strata.Fill(byTh, (x, y) => Gz(x, y), "시험 지형");
        Shot(strata, PipeStrataPanel.PanelWidth, null, Path.Combine(outDir, "strata_thk.png"));
        var strataEmpty = new PipeStrataPanel { Offline = true };
        strataEmpty.Fill(new BoreData(), (_, _) => null, "원지반 없음 → 원지반 먼저", groundOk: false);
        Shot(strataEmpty, PipeStrataPanel.PanelWidth, 600, Path.Combine(outDir, "strata_empty.png"));
        // 엑셀에서 붙여넣기(탭 = 열 · 줄바꿈 = 행): 빈 표에 X · Y · 지하수위 · 풍화암 · 연암 다섯 열 세 줄 → 공 셋이 생기고 값이 제 칸에(가운데 빈 칸은 그대로 빈 칸)
        var paste = new PipeStrataPanel { Offline = true };
        paste.Fill(new BoreData(), (x, y) => Gz(x, y), "시험 지형");
        paste.PasteText(string.Join("\r\n", "50\t5\t20.8\t19.3\t18.1", "300\t60\t\t22.1\t20.6", "560\t28\t25.4\t\t21.0", ""));
        // 이름 칸부터 붙이는 표(이름 · X · Y · 지하수위 · 풍화암): 이름은 건너뛰고 X 가 X 칸에 간다(지반고 칸이 값을 먹지 않는다)
        paste.PasteText("A1\t51\t6\t20.9\t19.4", row: 0, col: 0);
        foreach (var h in paste.Data.Holes)
            Console.WriteLine($"붙여넣기 {h.Name}: X {h.X} · Y {h.Y} · 수위 {(h.Water?.ToString("0.##") ?? "-")} · 층 [{string.Join(", ", h.V.Select(v => v?.ToString("0.##") ?? "-"))}]");
        Shot(paste, PipeStrataPanel.PanelWidth, null, Path.Combine(outDir, "strata_paste.png"));

        // ---------------------------------------------------------------- ② 리본 단추 그림
        Icons(Path.Combine(outDir, "icons.png"));
        Console.WriteLine("끝 → " + outDir);
        return 0;
    }

    /// <summary>
    /// 화면에 안 붙은 요소를 그 크기로 배치해 PNG 로 찍는다. height 가 없으면 내용 전체 높이로.
    /// ※ 높이를 «끝없음»으로 재면 스크롤 창이 너비 제한까지 풀어 줄바꿈이 사라진다 →
    ///   먼저 보통 높이로 배치해 내용 길이(스크롤 범위)를 읽고, 그 길이로 다시 배치한다.
    /// </summary>
    private static double Shot(FrameworkElement el, double width, double? height, string path, double scale = 2.0)
    {
        void Lay(double hh)
        {
            el.Measure(new Size(width, hh));
            el.Arrange(new Rect(0, 0, width, hh));
            el.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);     // 미뤄 둔 배치 · 그리기를 끝낸다
            el.UpdateLayout();
        }
        double h = height ?? 780;
        Lay(h);
        if (height == null && Find<System.Windows.Controls.ScrollViewer>(el) is { } sv)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                double need = Math.Clamp(Math.Ceiling(sv.ExtentHeight) + 1, 100, 6000);
                if (Math.Abs(need - h) < 0.5) break;
                h = need;
                Lay(h);
            }
        }
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, h));
            dc.DrawRectangle(new VisualBrush(el) { AutoLayoutContent = false, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, h));
        }
        Save(dv, width, h, scale, path);
        return h;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T hit) return hit;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } sub) return sub;
        return null;
    }

    private static void Save(Visual v, double w, double h, double scale, string path)
    {
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(v);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>EPANET 모드의 Pattern Editor · Curve Editor 를 화면에 띄우지 않고 그림으로(원본과 견주려고). 창의 생성자는 숨겨져 있어 이름으로 찾아 만든다.</summary>
    private static void EpaWindows(string outDir)
    {
        var asm = typeof(PipeIcons).Assembly;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;      // 첫 창을 닫아도 다음 창을 띄울 수 있게
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        void Shot(Window w, string name)
        {
            asm.GetType("DH.Pipe.Civil.EpaStyle")!.GetMethod("Apply", flags)!.Invoke(null, new object[] { w });
            w.WindowStyle = WindowStyle.None; w.ShowActivated = false; w.Left = -5000; w.Top = -5000; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)w.Content;
            double cw = w.ActualWidth, ch = w.ActualHeight;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(0, 0, cw, ch)); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, root.ActualWidth + root.Margin.Left + root.Margin.Right, root.ActualHeight + root.Margin.Top + root.Margin.Bottom)); }
            Save(dv, cw, ch, 2.0, Path.Combine(outDir, name));
            w.Close();
        }
        // 보고서 표: 칸 제목에 «/» · «.» · 줄바꿈이 들어도 값이 보이는지
        var dt = new System.Data.DataTable();
        foreach (string c in new[] { "Link ID", "Flow\nCMD", "Velocity\nm/s", "Unit Headloss\nm/km", "Bulk Coeff." }) dt.Columns.Add(c);
        dt.Rows.Add("Pipe 1", "117.74", "0.52", "1.21", "0.00"); dt.Rows.Add("Pump P02", "-30.00", "0.00", "-26.67", "0.00");
        var tg = (System.Windows.Controls.DataGrid)asm.GetType("DH.Pipe.Civil.EpaReports")!.GetMethod("TableGrid", flags)!.Invoke(null, new object[] { dt })!;
        Shot(new Window { Width = 520, Height = 160, Background = Brushes.White, Content = tg }, "epa_table.png");
        var pat = new DH.Pipe.Core.Hydro.HydroPattern { Id = "1", Mult = { 1, 1.23, 1.845 } };
        var pats = new List<DH.Pipe.Core.Hydro.HydroPattern> { pat };
        var pw = (Window)asm.GetType("DH.Pipe.Civil.EpaPatternWindow")!.GetConstructors(flags)[0].Invoke(new object?[] { pats, pat, "1:00" });
        Shot(pw, "epa_pattern.png");
        var cur = new DH.Pipe.Core.Hydro.HydroCurve { Id = "P02", Type = "PUMP", Description = "펌프", Pts = { new[] { 30.0, 20.0 } } };
        var curs = new List<DH.Pipe.Core.Hydro.HydroCurve> { cur };
        var cw2 = (Window)asm.GetType("DH.Pipe.Civil.EpaCurveWindow")!.GetConstructors(flags)[0].Invoke(new object?[] { curs, cur, "CMD" });
        Shot(cw2, "epa_curve.png");
    }

    /// <summary>도킹 EPANET 연동 중 모형 탭 왼쪽 위 표시 상자 · «일반 캐드와 다른 점» 창.</summary>
    private static void DockWindows(string outDir)
    {
        var asm = typeof(PipeIcons).Assembly;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        var t = asm.GetType("DH.Pipe.Civil.EpaDockBadge")!;
        foreach (var (method, name) in new[] { ("BuildBadge", "dock_badge.png"), ("BuildExplain", "dock_explain.png"), ("BuildBadgeSample", "dock_badge_warn.png"), ("BuildExplainSample", "dock_explain_warn.png") })
        {
            var w = (Window)t.GetMethod(method, flags)!.Invoke(null, null)!;
            w.ShowActivated = false; w.Left = -6000; w.Top = -6000; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)w.Content;
            double cw = w.ActualWidth, ch = w.ActualHeight;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(0, 0, cw, ch)); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, cw, ch)); }
            Save(dv, cw, ch, 1.5, Path.Combine(outDir, name));
            w.Hide();
        }
    }

    /// <summary>
    /// ★[0.72] 도킹 칸의 카드 화면(EpaDockCards) · 수요 배분 · 누수 배분 · 패턴 만들기 창(EpaFormWindow)을 화면에 띄우지 않고 그림으로.
    /// 창의 미리 계산은 진짜 셈(EpaDemandOps)을 작은 관망(배수지 1 · 접합점 3 · 관 3)으로 돌린다.
    /// </summary>
    /// <summary>DBF 속성편집기의 표(DbfGrid) — 찾기 줄 · 열 제목의 ▾ · 필터가 걸린 모습 · 필터 창의 속.</summary>
    private static void DbfShots(string outDir)
    {
        var asm = typeof(PipeIcons).Assembly;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        var gt = asm.GetType("DH.Pipe.Civil.DbfGrid")!;
        var ui = asm.GetType("DH.Pipe.Civil.PipeUi")!;
        var skin = (ResourceDictionary)ui.GetProperty("Skin", flags)!.GetValue(null)!;
        var wall = (Brush)ui.GetField("Wall", flags)!.GetValue(null)!;
        var card = (Brush)ui.GetField("Card", flags)!.GetValue(null)!;
        var grid = (FrameworkElement)Activator.CreateInstance(gt, true)!;
        var heads = new List<string> { "번호", "묶음", "길이 m", "구경", "관재질", "비고" };
        var mats = new[] { "DCIP", "PE", "STS", "", "DCIP", "PE" };
        var rows = new List<string[]>();
        for (int i = 1; i <= 18; i++) rows.Add(new[] { i.ToString(), i % 2 == 0 ? "송수" : "배수", (40 + i * 13.5).ToString("0.0"), i % 5 == 0 ? "" : (i % 3 == 0 ? "300" : i % 3 == 1 ? "150" : "80"), mats[i % 6], i % 4 == 0 ? "교체" : "" });
        // 줄 색(구경 미입력 · 관재질 미입력)과 «색으로 필터»(JACK 1210)
        var red = new SolidColorBrush(Color.FromRgb(0xF0, 0x4A, 0x4A)); var yel = new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x3D));
        var tn = (List<(Brush, string)>)gt.GetProperty("TintNames", flags)!.GetValue(grid)!;
        tn.Add((red, "구경 미입력")); tn.Add((yel, "관재질 미입력"));
        gt.GetField("RowTint", flags)!.SetValue(grid, new Func<System.Data.DataRow, Brush?>(dr => (dr[3] as string ?? "") == "" ? red : (dr[4] as string ?? "") == "" ? yel : null));
        gt.GetMethod("Load", flags)!.Invoke(grid, new object[] { heads, 3, rows });
        var host = new System.Windows.Controls.Border { Background = wall, Padding = new Thickness(12), Child = grid };
        host.Resources.MergedDictionaries.Add(skin);
        Shot(host, 760, 420, Path.Combine(outDir, "dbf_grid.png"));
        Shot(host, 300, 260, Path.Combine(outDir, "dbf_narrow.png"));      // 좁게 — 가로 스크롤바 모양
        var panel = (FrameworkElement)gt.GetMethod("BuildFilterPanel", flags)!.Invoke(grid, new object[] { "관재질" })!;
        var ph = new System.Windows.Controls.Border { Background = card, Padding = new Thickness(10), Child = panel };
        ph.Resources.MergedDictionaries.Add(skin);
        Shot(ph, 250, 520, Path.Combine(outDir, "dbf_filter.png"));
        gt.GetMethod("SetTintFilter", flags)!.Invoke(grid, new object?[] { "구경 미입력" });
        Shot(host, 760, 420, Path.Combine(outDir, "dbf_tint.png"));
        Console.WriteLine("색 필터 뒤 보이는 줄 = " + ((System.Data.DataTable)gt.GetProperty("Table", flags)!.GetValue(grid)!).DefaultView.Count);
        gt.GetMethod("ClearFilter", flags)!.Invoke(grid, null);
        gt.GetMethod("SortBy", flags)!.Invoke(grid, new object[] { "구경", false });
        Shot(host, 760, 420, Path.Combine(outDir, "dbf_sorted.png"));
        Console.WriteLine("dbf 그림 → " + outDir);
    }

    private static void DemandWindows(string outDir)
    {
        var asm = typeof(PipeIcons).Assembly;
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        void Shot(Window w, string name)
        {
            w.ShowActivated = false; w.Left = -6000; w.Top = -6000; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)w.Content;
            double cw = w.ActualWidth, ch = w.ActualHeight;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(0, 0, cw, ch)); dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); }
            Save(dv, cw, ch, 1.5, Path.Combine(outDir, name));
            w.Close();
        }
        IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is T t) yield return t;
                foreach (var x in Find<T>(c)) yield return x;
            }
        }

        // 작은 관망
        var net = new DH.Pipe.Core.Hydro.HydroNet();
        net.Nodes.Add(new DH.Pipe.Core.Hydro.HydroNode { Id = "R1", Kind = DH.Pipe.Core.Hydro.HydroNodeKind.Reservoir, Head = 80 });
        for (int i = 1; i <= 3; i++) net.Nodes.Add(new DH.Pipe.Core.Hydro.HydroNode { Id = "J" + i, X = i * 300, Elev = 40, Demand = i == 1 ? 1.5 : 0 });
        net.Pipes.Add(new DH.Pipe.Core.Hydro.HydroPipe { Id = "P1", From = "R1", To = "J1", Length = 300, DiaMm = 300 });
        net.Pipes.Add(new DH.Pipe.Core.Hydro.HydroPipe { Id = "P2", From = "J1", To = "J2", Length = 450, DiaMm = 200 });
        net.Pipes.Add(new DH.Pipe.Core.Hydro.HydroPipe { Id = "P3", From = "J2", To = "J3", Length = 250, DiaMm = 150 });
        object proj = Activator.CreateInstance(asm.GetType("DH.Pipe.Civil.HydroProject")!, true)!;
        var ops = asm.GetType("DH.Pipe.Civil.EpaDemandOps")!;
        var formT = asm.GetType("DH.Pipe.Civil.EpaFormWindow")!;
        var press = new Dictionary<string, double> { ["J1"] = 38, ["J2"] = 35, ["J3"] = 31 };
        string csv = Path.Combine(outDir, "유량기록_시범.csv");
        var sb = new System.Text.StringBuilder("시각,유량(㎥/hr)\n");
        for (int d = 3; d <= 4; d++) for (int h = 0; h < 24; h++) sb.Append($"2026-11-{d:00} {h:00}:00,{(45 + 20 * Math.Sin((h - 7) / 24.0 * 2 * Math.PI) + (h is >= 1 and <= 4 ? -5 : 0)).ToString("0.0", CultureInfo.InvariantCulture)}\n");
        File.WriteAllText(csv, sb.ToString(), new System.Text.UTF8Encoding(true));

        (string, IReadOnlyList<string>, bool) Calc(string method, IReadOnlyDictionary<string, string> v)
        {
            object?[] a = method == "Leak" ? new object?[] { net, proj, v, press } : new object?[] { net, proj, v };
            object plan = ops.GetMethod(method, flags)!.Invoke(null, a)!;
            var pt = plan.GetType();
            return ((string)pt.GetProperty("Text")!.GetValue(plan)!, (List<string>)pt.GetProperty("Notes")!.GetValue(plan)!, (bool)pt.GetProperty("Ok")!.GetValue(plan)!);
        }
        foreach (var (method, fieldsOf, fargs, title, sub, fill, name) in new (string, string, object?[]?, string, string, string[], string)[]
        {
            ("Demand", "DemandFields", null, "수요 배분", "총 수요를 접합점에 나눠 넣음", new[] { "25" }, "form_demand.png"),
            ("Leak", "LeakFields", new object?[] { true }, "누수 배분", "절점 emitter 로 넣음", new[] { "120" }, "form_leak.png"),
            ("Pattern", "PatternFields", null, "패턴 만들기", "유량계 기록 → 24시간 패턴", new[] { csv, "6" }, "form_pattern.png"),
        })
        {
            object fields = ops.GetMethod(fieldsOf, flags)!.Invoke(null, fargs)!;
            string m = method;
            Func<IReadOnlyDictionary<string, string>, (string, IReadOnlyList<string>, bool)> calc = v => Calc(m, v);
            var w = (Window)formT.GetConstructors(flags)[0].Invoke(new object?[] { title, sub, fields, calc, "넣기" });
            w.ShowActivated = false; w.Left = -6000; w.Top = -6000; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Show();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var boxes = Find<System.Windows.Controls.TextBox>(w).Where(b => b.IsVisible).ToList();
            for (int i = 0; i < fill.Length && i < boxes.Count; i++) boxes[i].Text = fill[i];
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Shot(w, name);
        }

        // 카드 화면(상태 = 연동 중 · 결과 없음)
        try
        {
            var cardsT = asm.GetType("DH.Pipe.Civil.EpaDockCards")!;
            var cards = (FrameworkElement)cardsT.GetConstructors(flags)[0].Invoke(new object?[] { new Action<string>(_ => { }) });
            Shot(new Window { Width = 380, Height = 1500, Content = cards, WindowStyle = WindowStyle.None }, "dock_cards.png");
        }
        catch (Exception ex) { Console.WriteLine("카드 화면 못 뽑음 — " + (ex.InnerException ?? ex).Message); }
    }

    /// <summary>리본 그림 전부: 큰 것(32) · 작은 것(16)과 이름.</summary>
    private static void Icons(string path)
    {
        string[] names = PipeIcons.All;
        const int cols = 6;
        const double cw = 110, ch = 92;
        int rowsN = (names.Length + cols - 1) / cols;
        double w = cols * cw, h = rowsN * ch;
        var face = new Typeface(new FontFamily("Malgun Gothic"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x3B, 0x44, 0x53)), null, new Rect(0, 0, w, h));      // 어두운 리본 색 위에서 본다
            for (int i = 0; i < names.Length; i++)
            {
                double x = i % cols * cw, y = i / cols * ch;
                dc.DrawImage(PipeIcons.Glyph(names[i], 32), new Rect(x + 20, y + 12, 48, 48));
                dc.DrawImage(PipeIcons.Glyph(names[i], 16), new Rect(x + 78, y + 28, 16, 16));
                var ft = new FormattedText(names[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 11, Brushes.Gainsboro, 1.0);
                dc.DrawText(ft, new Point(x + (cw - ft.Width) / 2, y + 68));
            }
        }
        Save(dv, w, h, 2.0, path);
    }
}
