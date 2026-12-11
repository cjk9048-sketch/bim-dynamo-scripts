using System.Diagnostics;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcadDoc = Autodesk.AutoCAD.ApplicationServices.Document;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// 연동 속도 재기 명령 DHPIPEBENCH — 도킹 EPANET 실시간 연동 한 번이 도면 쪽에서 얼마나 걸리는지 관망 크기별로 잰다.
/// ★[JACK 1204 «바뀐 관만 보내기(4단계)»] 짓기 전에 어디가 느린지부터 잰다(EPANET 쪽은 epanet-gui\tools\linkbench.py).
///   연동 한 번 = 보내기(자료 읽기 → 관망 다시 만들기 → 저장 → INP 쓰기) + EPANET 의 다시 읽기 · 해석 + 결과 받기(결과 읽기 → 판정 → 도면에 그리기).
/// 화면 없는 Civil(시험 실행기 `tools/headless/run_selftest.py --bench 500,2000,5000`) 전용. 결과 = DH_PIPE_TEST_OUT 폴더의 bench.txt.
/// ※ 빈 도면에서만 쓸 것(격자 관망 · 지형을 만든다).
/// </summary>
public sealed class SelfBench
{
    private const string Lay = "DHP벤치_평면선";
    private const double X0 = 200000, Y0 = 500000, Step = 50;

    private static long T(Action a) { var sw = Stopwatch.StartNew(); a(); return sw.ElapsedMilliseconds; }

    [CommandMethod("DH_PIPE", "DHPIPEBENCH", CommandFlags.Modal)]
    public void Run()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        string dir = Environment.GetEnvironmentVariable("DH_PIPE_TEST_OUT") ?? "";
        if (!PipeLog.Headless && dir.Length == 0)
        {
            try { doc.Editor.WriteMessage("\n[DH 관로] 속도 재기는 시험 실행기(tools/headless/run_selftest.py --bench) 전용\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return;
        }
        if (dir.Length == 0 || !Directory.Exists(dir)) dir = Path.GetTempPath();
        var sizes = (Environment.GetEnvironmentVariable("DH_PIPE_BENCH") ?? "500,2000")
            .Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(v => int.TryParse(v, out int k) ? k : 0).Where(k => k >= 4).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"# {PipeSettings.ProductName} {PipeSettings.Version} 연동 속도 · {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {(PipeLog.Headless ? "화면 없음" : "화면")} · 단위 ms");
        try
        {
            Terrain(doc, sizes.Count == 0 ? 500 : sizes.Max());
            // DH_PIPE_BENCH_TEE = only → «선 가운데 T»(분기 자리 캐드 선 자르기)만 잰다(큰 관망의 해석 · 그리기를 건너뛰어 빨리)
            bool teeOnly = string.Equals(Environment.GetEnvironmentVariable("DH_PIPE_BENCH_TEE"), "only", StringComparison.OrdinalIgnoreCase);
            foreach (int n in sizes)
            {
                if (!teeOnly)
                {
                    try { One(doc, n, dir, sb); }
                    catch (System.Exception ex) { sb.AppendLine($"관 {n:N0}  실패 — {ex.GetType().Name}: {ex.Message}"); PipeLog.Line($"[속도 재기] 관 {n} — {ex}"); }
                }
                try { Tee(doc, n, Math.Max(1, n / 12), sb); }
                catch (System.Exception ex) { sb.AppendLine($"선 가운데 T — 관 {n:N0}  실패 — {ex.GetType().Name}: {ex.Message}"); PipeLog.Line($"[속도 재기] 선 가운데 T {n} — {ex}"); }
            }
        }
        catch (System.Exception ex) { sb.AppendLine("실패 — " + ex.Message); PipeLog.Line("[속도 재기] " + ex); }
        File.WriteAllText(Path.Combine(dir, "bench.txt"), sb.ToString(), new UTF8Encoding(false));
        try { doc.Editor.WriteMessage("\n" + sb + "\n"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static (int W, int H) Grid(int pipes)
    {
        int w = Math.Max(2, (int)Math.Round(Math.Sqrt(pipes / 2.0)));
        return (w, Math.Max(2, (int)Math.Round(pipes / 2.0 / w)));
    }

    /// <summary>격자 전체를 덮는 지형 하나 — 절점의 지반고를 실제처럼 지표면에서 읽게.</summary>
    private static void Terrain(AcadDoc doc, int maxPipes)
    {
        var db = doc.Database;
        var (w, h) = Grid(maxPipes);
        double x1 = X0 + w * Step + 200, y1 = Y0 + h * Step + 200;
        var id = CivilDb.TinSurface.Create(db, "DHP벤치지형");
        using var tr = db.TransactionManager.StartTransaction();
        var tin = (CivilDb.TinSurface)tr.GetObject(id, OpenMode.ForWrite);
        var pts = new Point3dCollection();
        for (int i = 0; i <= 40; i++)
            for (int j = 0; j <= 40; j++)
            {
                double x = X0 - 200 + (x1 - X0 + 200) * i / 40.0, y = Y0 - 200 + (y1 - Y0 + 200) * j / 40.0;
                pts.Add(new Point3d(x, y, 30 + 0.002 * (x - X0) + 0.001 * (y - Y0)));
            }
        tin.AddVertices(pts);
        tr.Commit();
    }

    private static void One(AcadDoc doc, int pipes, string dir, StringBuilder sb)
    {
        var db = doc.Database;
        var (w, h) = Grid(pipes);
        var ids = new List<ObjectId>();
        var p = new HydroProject { IncludeRoutes = false };
        int propN = int.TryParse(Environment.GetEnvironmentVariable("DH_PIPE_BENCH_PROPS"), out int pn) ? Math.Clamp(pn, 0, 200) : 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var layId = CivilUtil.EnsureLayer(db, tr, Lay, 2);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            void Seg(double ax, double ay, double bx, double by)
            {
                var pl = new AcPolyline { LayerId = layId };
                pl.AddVertexAt(0, new Point2d(ax, ay), 0, 0, 0); pl.AddVertexAt(1, new Point2d(bx, by), 0, 0, 0);
                ids.Add(ms.AppendEntity(pl)); tr.AddNewlyCreatedDBObject(pl, true);
                var rp = new RawPipe { Pts = new() { new P2(ax, ay), new P2(bx, by) }, DiaMm = 200, Rough = 110, Source = "DWG:" + pl.Handle, Label = Lay };
                // ★[JACK 1210 «선 하나에 10초»] 실제 도면처럼 관마다 원본 속성(객체 자료 · DBF 칸)을 붙여 잰다 — DH_PIPE_BENCH_PROPS = 칸 수(처음 값 0)
                for (int k = 0; k < propN; k++) rp.Props["DBF:속성칸" + k] = k % 3 == 0 ? (ids.Count * 7 + k).ToString() : k % 3 == 1 ? "덕타일주철관" : "2019-03-0" + (k % 9 + 1);
                p.Pipes.Add(rp);
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double ax = X0 + x * Step, ay = Y0 + y * Step;
                    if (x + 1 < w) Seg(ax, ay, ax + Step, ay);
                    if (y + 1 < h) Seg(ax, ay, ax, ay + Step);
                }
            tr.Commit();
        }
        p.Sources.Add(new RawSource { At = new P2(X0, Y0), Head = 80, Label = "Reservoir1" });
        HydroOps.Save(db, p);

        // ── 보내기: 조각별 → 통째
        HydroProject lp = null!;
        long tLoad = T(() => lp = HydroOps.Load(db));
        var st = new EpaMode.State { P = lp };
        long tRebuild = T(() => EpaMode.Rebuild(doc, st));
        long tSave = T(() => HydroOps.Save(db, st.P));
        // 저장의 조각: 도면 안 글(250자씩 자른 Xrecord)을 만드는 두 방법 · 쓰기 · 읽기
        string json = PipeStore.GetText(db, "HYDRO");
        int chunks = (json.Length + 249) / 250;
        long tAdd = T(() => { using var rb = new ResultBuffer(); for (int i = 0; i < json.Length; i += 250) rb.Add(new TypedValue((int)DxfCode.Text, json.Substring(i, Math.Min(250, json.Length - i)))); });
        long tArr = T(() =>
        {
            var arr = new TypedValue[chunks];
            for (int k = 0; k < chunks; k++) arr[k] = new TypedValue((int)DxfCode.Text, json.Substring(k * 250, Math.Min(250, json.Length - k * 250)));
            using var rb = new ResultBuffer(arr);
        });
        long tSet = T(() => PipeStore.SetText(db, "BENCHTMP", json));
        long tGet = T(() => PipeStore.GetText(db, "BENCHTMP"));
        PipeStore.SetText(db, "BENCHTMP", "");
        string inp = "";
        long tInp = T(() => inp = st.Built!.Net.ToInp());
        string path = "";
        long tPrepare = T(() => path = EpaDockLink.Prepare(doc, out _));
        var map = EpaDockLink.Cur!;

        // ── EPANET 의 해석 대신 같은 엔진(도우미)으로 결과 파일을 얻는다
        var st2 = new EpaMode.State { P = HydroOps.Load(db) };
        EpaMode.Rebuild(doc, st2);
        var net = st2.Built!.Net;
        string runDir = Path.Combine(dir, "run_" + pipes);
        HydroResult res0 = null!;
        long tEngine = T(() => res0 = HydroRunner.Run(net, HydroOps.RunnerPath(), runDir, 300000));
        if (!res0.Ok) throw new InvalidOperationException("해석 실패 — " + res0.Error);
        string back = EpaDockInp.WithToken(net.ToInp(), map.Token), outPath = HydroRunner.BinPath(runDir);

        // ── 결과 받기: 조각별 → 통째
        EpaDockInp.Data bd = null!;
        long tRead = T(() => bd = EpaDockInp.Read(back));
        HydroResult r1 = null!;
        long tResult = T(() => r1 = EpaDockInp.Result(bd, outPath));
        HydroResult worst = null!; List<HydroCriteria.Verdict> verdicts = null!;
        long tJudge = T(() => { worst = EpaDockInp.Worst(bd, r1, lp.Criteria).Res; verdicts = EpaDockInp.Judge(bd, worst, lp.Criteria); });
        long tDraw1 = T(() => EpaDockLink.DrawResults(doc, bd, worst, verdicts));
        int drawn = CivilUtil.GroupCount(db, EpaDockLink.Group);
        long tDraw2 = T(() => EpaDockLink.DrawResults(doc, bd, worst, verdicts));
        long tApply = T(() => EpaDockLink.Apply(doc, back, outPath));

        // ── 연동 중 관 하나의 모양을 고친 뒤 «다시 보내기»(DHEPADOCKSYNC 의 도면 쪽 일)
        EpaDockLink.SetLinked(true);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var pl = (AcPolyline)tr.GetObject(ids[ids.Count / 2], OpenMode.ForWrite);
            var a = pl.GetPoint2dAt(0); var b = pl.GetPoint2dAt(1);
            pl.AddVertexAt(1, new Point2d((a.X + b.X) / 2 + 3, (a.Y + b.Y) / 2 + 3), 0, 0, 0);
            tr.Commit();
        }
        bool dirty = EpaDockLink.Dirty;
        long tSync = T(() => new Commands.PipeCommands().EpaDockSync());
        // ── ★[JACK 1211 즉각 반영] 연동 중 새 선 하나(배수지 절점에서) → 다시 보내기 — 지금(관 자료 이어 씀 · 저장 한 번 · 절점 기호 새것만) ·
        //   견줌: 통째로(이어 쓸 자료를 버려 도면에서 다시 읽음 · 기호 전체 훑기 — 전 판은 여기에 저장이 한 번 더)
        long NewLine(double dx, bool whole)
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layId = CivilUtil.EnsureLayer(db, tr, Lay, 2);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new AcPolyline { LayerId = layId };
                pl.AddVertexAt(0, new Point2d(X0, Y0), 0, 0, 0); pl.AddVertexAt(1, new Point2d(X0 - dx, Y0 - 30), 0, 0, 0);
                ids.Add(ms.AppendEntity(pl)); tr.AddNewlyCreatedDBObject(pl, true);
                tr.Commit();
            }
            if (whole) { EpaDockLink.DropKept(); EpaNodeDots.NeedFull(); }
            return T(() => new Commands.PipeCommands().EpaDockSync());
        }
        long tNew = NewLine(10, whole: false);
        string newHow = $"{EpaDockLink.LastTakeSrc} · 기호 {(EpaNodeDots.LastQuick ? "새것만" : "전체")}";
        long tNewWhole = NewLine(20, whole: true);
        // ── ★[JACK 1211 «즉각» · 계획 v2] 바뀐 것만 보내기(EPANET 이 ADD 를 앎 — 화면 없는 시험엔 통로가 없어 «받음»으로 흉내):
        //   새 선 어림(선이 닿는 순간 캐드가 하는 일 — 보내기 전) · 그 뒤 온전한 보내기 안의 «EPANET 것과 견줌»(INP 글 읽기 + 차이 → 명령)
        long tSketch = -1, tFull = -1, tCmp = -1; int dLines = 0;
        EpaDockLink.CapAddForTest = true;
        EpaDockLink.SendForTest = _ => true;
        try
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layId = CivilUtil.EnsureLayer(db, tr, Lay, 2);
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                var pl = new AcPolyline { LayerId = layId };
                pl.AddVertexAt(0, new Point2d(X0, Y0), 0, 0, 0); pl.AddVertexAt(1, new Point2d(X0 - 30, Y0 - 30), 0, 0, 0);
                ids.Add(ms.AppendEntity(pl)); tr.AddNewlyCreatedDBObject(pl, true);
                tr.Commit();
            }
            tSketch = T(() => EpaDockLink.SketchForTest(doc));
            tFull = T(() => new Commands.PipeCommands().EpaDockSync());
            tCmp = EpaDockLink.LastCompareMs;
            dLines = EpaDockLink.LastDelta.Split('\n').Length;
        }
        finally { EpaDockLink.SendForTest = null; EpaDockLink.CapAddForTest = false; }
        EpaDockLink.SetLinked(false);

        sb.AppendLine($"관 {net.Pipes.Count:N0} · 절점 {net.Nodes.Count:N0}");
        sb.AppendLine($"  보내기 {tPrepare} = 자료 읽기 {tLoad} + 관망 다시 만들기 {tRebuild} + 저장 {tSave} + INP 글 {tInp} + (파일 · 짝 표)");
        sb.AppendLine($"  저장의 조각: 글 {json.Length:N0}자 · {chunks:N0}조각 · 하나씩 붙여 만들기 {tAdd} · 배열로 한 번에 만들기 {tArr} · 도면에 쓰기 {tSet} · 읽기 {tGet}");
        sb.AppendLine($"  결과 받기 {tApply} = 읽기 {tRead + tResult} + 판정 {tJudge} + 그리기 {tDraw2}(처음 {tDraw1} · 객체 {drawn:N0})");
        sb.AppendLine($"  연동 중 관 하나 고친 뒤 다시 보내기 {tSync}(바뀜 감지 {(dirty ? "됨" : "안 됨")}) · 참고: 도우미 해석 {tEngine}");
        sb.AppendLine($"  연동 중 새 선 하나 → 다시 보내기 {tNew}({newHow}) · 통째로 {tNewWhole}(다시 읽음 · 기호 전체) · 전 판 셈 ≈ 통째로 + 저장 {tSave}");
        sb.AppendLine($"  바뀐 것만: 새 선 어림 {tSketch}(선이 닿는 순간 · 캐드 쪽) · 손 뗀 뒤 온전한 보내기 {tFull} 가운데 EPANET 것과 견줌 {tCmp}(묶음 {dLines}줄 — RELOAD 대신)");

        // ── 다음 크기를 위해 치운다
        EpaDockLink.ClearResults(db);
        EpaDockLink.Forget();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (var id in ids) if (!id.IsErased && tr.GetObject(id, OpenMode.ForWrite) is Entity e) e.Erase();
            tr.Commit();
        }
        HydroOps.Save(db, new HydroProject { IncludeRoutes = false });
    }

    /// <summary>
    /// ★[검토 1205 보통 4 «6만 관 · 분기 5천 곳 = 관리 코드 2 초 안»] 연동 + 자동 분할의 분기 자리 캐드 선 자르기(EpaDockLink.CutTees) —
    /// 격자의 가로 관 가운데에 짧은 가지(10 m)의 끝을 놓은 T 를 tees 곳 만들고, 연동을 켠 뒤 첫 보내기(찾기 + 자르기)와 다시 보내기(자른 뒤 찾기만 — 보낼 때마다 드는 값)를 잰다.
    /// 찾기 = 관 자료 묶기 · 선 끝 칸 · 닿은 자리 · 자를 수 있나(도면 읽기) · 자르기 = 도면 선 자르기(선마다 하위 트랜잭션) · 관 자료 나누기 · 저장.
    /// </summary>
    private static void Tee(AcadDoc doc, int pipes, int tees, StringBuilder sb)
    {
        var db = doc.Database;
        var (w, h) = Grid(pipes);
        int horiz = (w - 1) * h, every = Math.Max(1, horiz / Math.Max(1, tees)), made = 0, hk = 0;
        var p = new HydroProject { IncludeRoutes = false };
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var layId = CivilUtil.EnsureLayer(db, tr, Lay, 2);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            void Seg(double ax, double ay, double bx, double by)
            {
                var pl = new AcPolyline { LayerId = layId };
                pl.AddVertexAt(0, new Point2d(ax, ay), 0, 0, 0); pl.AddVertexAt(1, new Point2d(bx, by), 0, 0, 0);
                ms.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                p.Pipes.Add(new RawPipe { Pts = new() { new P2(ax, ay), new P2(bx, by) }, DiaMm = 200, Rough = 110, Source = "DWG:" + pl.Handle, Label = Lay, Layer = Lay });
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double ax = X0 + x * Step, ay = Y0 + y * Step;
                    if (x + 1 < w)
                    {
                        Seg(ax, ay, ax + Step, ay);
                        if (hk++ % every == 0 && made < tees) { Seg(ax + Step / 2, ay, ax + Step / 2, ay + 10); made++; }      // 가로 관 가운데에 가지 끝 = T
                    }
                    if (y + 1 < h) Seg(ax, ay, ax, ay + Step);
                }
            tr.Commit();
        }
        p.Sources.Add(new RawSource { At = new P2(X0, Y0), Head = 80, Label = "Reservoir1" });
        HydroOps.Save(db, p);
        EpaDockLink.Prepare(doc, out _);      // 연동 전 보내기(짝 표 · 연동할 도면) — 안 잼
        EpaDockLink.SetLinked(true);
        string note = "";
        long t1 = T(() => { EpaDockLink.Prepare(doc, out _, live: true); note = EpaDockLink.LastCutNote; });
        var s1 = EpaDockLink.LastCutStat;
        long t2 = T(() => EpaDockLink.Prepare(doc, out _, live: true));
        var s2 = EpaDockLink.LastCutStat;
        EpaDockLink.SetLinked(false);
        sb.AppendLine($"선 가운데 T — 관 {p.Pipes.Count:N0}(가지 {made:N0} 포함) · T {made:N0}");
        sb.AppendLine($"  첫 보내기 {t1} 중 분기 자리 자르기 {s1.FindMs + s1.CutMs} = 찾기 {s1.FindMs} + 자르기(도면 선 · 관 자료 나누기 · 저장) {s1.CutMs} · 자른 곳 {s1.Jobs:N0} · «{note}»");
        sb.AppendLine($"  다시 보내기 {t2} 중 분기 자리 찾기 {s2.FindMs}(자를 곳 {s2.Jobs} — 한 번만)");

        // ── 치운다(자르며 생긴 새 선까지 — 그 레이어 전부)
        EpaDockLink.Forget();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
                if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer == Lay) { e.UpgradeOpen(); e.Erase(); }
            tr.Commit();
        }
        HydroOps.Save(db, new HydroProject { IncludeRoutes = false });
    }
}
