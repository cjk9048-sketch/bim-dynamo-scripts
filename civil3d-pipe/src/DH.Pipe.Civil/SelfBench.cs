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
            try { doc.Editor.WriteMessage("\n[DH 관로] 속도 재기는 시험 실행기(tools/headless/run_selftest.py --bench) 전용\n"); } catch { }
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
            foreach (int n in sizes)
            {
                try { One(doc, n, dir, sb); }
                catch (System.Exception ex) { sb.AppendLine($"관 {n:N0}  실패 — {ex.GetType().Name}: {ex.Message}"); PipeLog.Line($"[속도 재기] 관 {n} — {ex}"); }
            }
        }
        catch (System.Exception ex) { sb.AppendLine("실패 — " + ex.Message); PipeLog.Line("[속도 재기] " + ex); }
        File.WriteAllText(Path.Combine(dir, "bench.txt"), sb.ToString(), new UTF8Encoding(false));
        try { doc.Editor.WriteMessage("\n" + sb + "\n"); } catch { }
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
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var layId = CivilUtil.EnsureLayer(db, tr, Lay, 2);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            void Seg(double ax, double ay, double bx, double by)
            {
                var pl = new AcPolyline { LayerId = layId };
                pl.AddVertexAt(0, new Point2d(ax, ay), 0, 0, 0); pl.AddVertexAt(1, new Point2d(bx, by), 0, 0, 0);
                ids.Add(ms.AppendEntity(pl)); tr.AddNewlyCreatedDBObject(pl, true);
                p.Pipes.Add(new RawPipe { Pts = new() { new P2(ax, ay), new P2(bx, by) }, DiaMm = 200, Rough = 110, Source = "DWG:" + pl.Handle, Label = Lay });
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
        string back = EpaDockInp.WithToken(net.ToInp(), map.Token), outPath = Path.Combine(runDir, "net.out");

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
        EpaDockLink.SetLinked(false);

        sb.AppendLine($"관 {net.Pipes.Count:N0} · 절점 {net.Nodes.Count:N0}");
        sb.AppendLine($"  보내기 {tPrepare} = 자료 읽기 {tLoad} + 관망 다시 만들기 {tRebuild} + 저장 {tSave} + INP 글 {tInp} + (파일 · 짝 표)");
        sb.AppendLine($"  저장의 조각: 글 {json.Length:N0}자 · {chunks:N0}조각 · 하나씩 붙여 만들기 {tAdd} · 배열로 한 번에 만들기 {tArr} · 도면에 쓰기 {tSet} · 읽기 {tGet}");
        sb.AppendLine($"  결과 받기 {tApply} = 읽기 {tRead + tResult} + 판정 {tJudge} + 그리기 {tDraw2}(처음 {tDraw1} · 객체 {drawn:N0})");
        sb.AppendLine($"  연동 중 관 하나 고친 뒤 다시 보내기 {tSync}(바뀜 감지 {(dirty ? "됨" : "안 됨")}) · 참고: 도우미 해석 {tEngine}");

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
}
