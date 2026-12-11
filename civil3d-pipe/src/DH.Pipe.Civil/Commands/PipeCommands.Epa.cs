using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: EPANET 모드(계획_EPANET모드.html 1b)
public sealed partial class PipeCommands
{
    /// <summary>
    /// ★[JACK 1211 스샷 «Civil 3D 처음 켤 때 자꾸 이 화면(EPANET 모드)으로 켜져»] 원인(명령 줄 기록 «properties → EPANET → DHEPANET»):
    ///   캐드는 끌 때 떠 있던 도킹 창을 다음에 켤 때 «그 창 이름의 명령»으로 되살린다. 우리 도킹 창 이름이 «EPANET» 인데 그런 명령이 없어
    ///   캐드가 비슷한 이름인 DHEPANET(EPANET 모드 켜기)을 대신 돌렸다(보임 — 캐드의 자동 고침). → 이름이 똑같은 명령을 두어 여기서 끝낸다:
    ///   EPANET 이 살아 있으면 도킹 창만 다시 보이고, 아니면 아무것도 안 한다.
    /// </summary>
    [CommandMethod("DH_PIPE", "EPANET", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaPaletteRestore()
    {
        try { if (!DH.Pipe.Civil.EpaDock.ShowIfAlive()) PipeLog.Line("[EPANET 도킹] 캐드가 도킹 창을 되살리려 함(명령 EPANET) — EPANET 이 꺼져 있어 아무것도 안 함"); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 명령 EPANET — " + ex.Message); }
    }

    /// <summary>EPANET 모드를 켜고 끈다. 켜면 리본 «EPANET» 탭 · 브라우저 · 모형의 관망도가 생기고, 끄면 셋 다 사라진다.</summary>
    [CommandMethod("DH_PIPE", "DHEPANET", CommandFlags.Modal)]
    public void EpaToggle() => Run("EPANET 모드", doc =>
    {
        bool on = EpaMode.Of(doc) != null;
        if (Arg("on") == "1") { if (!on) EpaMode.On(doc); return; }
        if (on) { EpaMode.Off(doc); Say("EPANET 모드 끔"); }
        else
        {
            EpaMode.On(doc);
            var s = EpaMode.Of(doc)!;
            Say($"EPANET 모드 켬 — 절점 {s.Built?.Net.Nodes.Count ?? 0} · 관 {s.Built?.Net.Pipes.Count ?? 0}" + (s.Built?.Notes.Count > 0 ? " · " + string.Join(" · ", s.Built.Notes) : ""));
        }
    });

    /// <summary>
    /// ★[JACK 1203 «EPANET 모드는 두 가지 — 홈에 EPANET 기능만 쓰는 사람을 위한 것 · 관로설계를 위한 것. 관로설계 때는 기존 관망으로 EPANET 하는 경우가 없어
    ///   SHP 가져오기 · 계량기 가져오기 단추는 없애고, 홈에서 수행하는 EPANET 만 가져오기 기능»] 홈의 [EPANET] = 가져오기까지 다 있는 쪽.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPAHOME", CommandFlags.Modal)]
    public void EpaHome() => Run("EPANET", doc => EpaEnter(doc, true));

    /// <summary>관로설계의 [관망해석] — 신설 노선 · 도면의 선으로 하는 쪽(SHP · 계량기 가져오기 없음).</summary>
    [CommandMethod("DH_PIPE", "DHEPADESIGN", CommandFlags.Modal)]
    public void EpaDesign() => Run("관망해석", doc => EpaEnter(doc, false));

    /// <summary>
    /// 꺼져 있으면 켜고 · 켜져 있으면 끈다.
    /// ★[JACK 1204 «홈의 EPANET 과 관로설계의 신설관 수리검토는 엄밀히 말하면 다른 프로젝트» · «홈 EPANET = 켜면 늘 빈 관망» · «부지 · 관로 애드인 레이어에 영향을 주면 안 돼»]
    ///   홈 [EPANET] = 새 도면(새 페이지)을 열어 그 도면에서 EPANET 모드(빈 관망 · 설계 도면의 자료 · 레이어 · 평면선은 그대로). 그 도면 안에서 다시 누르면 끄고 켠다.
    ///   관로설계 쪽(DHEPADESIGN — 작성기의 [INP 생성]이 부름) = 이 도면에서(설계 평면선과 상시 연동 — DesignLink).
    /// </summary>
    private static void EpaEnter(Autodesk.AutoCAD.ApplicationServices.Document doc, bool standalone)
    {
        if (standalone && !HydroOps.IsHome(doc.Database) && !PipeLog.Headless) { OpenHome(); return; }
        bool on = EpaMode.Of(doc) != null;
        EpaMode.Standalone = standalone || HydroOps.IsHome(doc.Database);
        string name = EpaMode.Standalone ? "EPANET" : "관망해석";
        if (on) { EpaMode.Off(doc); Say(name + " 끔"); PipeApp.UpdateStages(true); return; }
        if (!PipeLog.Headless) PipeApp.CloseDesignDocks();
        EpaMode.On(doc);
        PipeApp.UpdateStages(true);
        var s = EpaMode.Of(doc)!;
        Say($"{name} 켬 — 절점 {s.Built?.Net.Nodes.Count ?? 0} · 관 {s.Built?.Net.Pipes.Count ?? 0}" + (EpaMode.Standalone ? "" : " · 관로를 고치면 설계 평면선에 바로 반영"));
    }

    /// <summary>홈 EPANET — 새 도면을 열고(QNEW 서식 · 없으면 acadiso) 그 도면에서 EPANET 모드를 켠다(명령 밖에서 — 도면을 바꿔야 하므로).</summary>
    private static void OpenHome()
    {
        var dm = AcadApp.DocumentManager;
        try
        {
            dm.ExecuteInApplicationContext(_ =>
            {
                try
                {
                    string tpl = "";
                    try { dynamic pref = AcadApp.Preferences; tpl = Convert.ToString(pref.Files.QNewTemplateFile) ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    Autodesk.AutoCAD.ApplicationServices.Document nd;
                    try { nd = Autodesk.AutoCAD.ApplicationServices.DocumentCollectionExtension.Add(dm, tpl.Length > 0 ? tpl : "acadiso.dwt"); }
                    catch { nd = Autodesk.AutoCAD.ApplicationServices.DocumentCollectionExtension.Add(dm, "acad.dwt"); }
                    dm.MdiActiveDocument = nd;
                    nd.SendStringToExecute("\u0003\u0003DHEPAHOMEON ", true, false, true);
                }
                catch (System.Exception ex) { PipeLog.Line("[EPANET] 새 도면 열기 — " + ex.Message); }
            }, null);
            Say("EPANET — 새 도면(빈 관망)에서 엶 · 설계 도면은 그대로");
        }
        catch (System.Exception ex) { Say("새 도면을 못 엶 — " + ex.Message); }
    }

    /// <summary>홈 EPANET 의 새 도면에서 — 이 도면을 홈 EPANET 도면으로 적고 모드를 켠다(OpenHome 이 보냄).</summary>
    [CommandMethod("DH_PIPE", "DHEPAHOMEON", CommandFlags.Modal)]
    public void EpaHomeOn() => Run("EPANET", doc =>
    {
        HydroOps.MarkHome(doc.Database);
        EpaMode.Standalone = true;
        if (EpaMode.Of(doc) == null) { EpaMode.On(doc); }
        PipeApp.UpdateStages(true);
        Say("EPANET 켬 — 새 도면 · 빈 관망(설계 도면과 따로인 프로젝트)");
    });

    private static EpaMode.State? Epa(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        var s = EpaMode.Of(doc);
        if (s == null) Say("EPANET 모드가 꺼져 있음 → 리본 «EPANET 모드»");
        return s;
    }

    private static void EpaAgain(Autodesk.AutoCAD.ApplicationServices.Document doc, EpaMode.State s)
    {
        HydroOps.Save(doc.Database, s.P);      // 저장하면서 관 모양을 설계 평면선에도(DesignLink — HydroOps.Save 안)
        s.SaveDirty = false;
        EpaMode.Rebuild(doc, s);
        EpaMode.Draw(doc, s);
        EpaMode.ReloadBrowser();
    }

    [CommandMethod("DH_PIPE", "DHEPAREFRESH", CommandFlags.Modal)]
    public void EpaRefresh() => Run("EPANET 다시 읽기", doc =>
    {
        if (Epa(doc) is not { } s) return;
        EpaAgain(doc, s);
        Say($"관망 다시 읽음 — 절점 {s.Built!.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count}" + (s.Built.Notes.Count > 0 ? " · " + string.Join(" · ", s.Built.Notes) : ""));
    });

    /// <summary>
    /// ★[JACK 1203 «관의 절점은 시점 · 종점 둘뿐 — 그 경로에 시종점보다 높은 지점 · 낮은 지점이 있으면 자동으로 끊기고 노드가 생기는 기능 ·
    ///   임계점과 최소점은 수압에서 중요한데 사람이 그리다 보니 시종점만 보고 압력에 문제없다고 착각»] 관로 임계점 끊기.
    /// 관마다 길을 따라 지반고를 읽어(10 m 마다) 양 끝 절점의 표고보다 높은 가장 높은 점 · 낮은 가장 낮은 점을 찾고, 그 자리에서 관을 나눠 절점을 넣는다.
    /// 새 절점의 표고는 그 자리의 지반고(자동 GL). 고른 관이 있으면 그 관만, 없으면 관 전부. 밸브 · 펌프는 건너뛴다.
    /// ★[JACK 1203 «모든 관에 대해서 하는 건 아니고 관 길이가 최소 300 m 를 넘는 관에 한해서만» → «아니다 500 m 를 넘는 관에 한해서만»] 길이 500 m 를 넘는 관만 본다.
    /// 창: 임계점 · 최소점 체크 + 대상 관로 길이. 인자(창 없이): high / low = 0 이면 끔 · minlen.
    /// 인자: tol = 양 끝보다 이만큼 넘게 높거나 낮아야 끊음(m · 처음 값 0.5) · step = 읽는 간격(m · 처음 값 10) · minlen = 보는 관의 가장 짧은 길이(m · 처음 값 500).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPACRIT", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void EpaCritical() => Run("EPANET 관로 임계점 끊기", doc =>
    {
        if (Epa(doc) is not { } s) return;
        if (s.Built == null) { Say("관망 없음"); return; }
        var db = doc.Database;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        double tol = double.TryParse(Arg("tol"), System.Globalization.NumberStyles.Float, inv, out double t0) && t0 >= 0 ? t0 : 0.5;
        double step = double.TryParse(Arg("step"), System.Globalization.NumberStyles.Float, inv, out double s0) && s0 > 0.5 ? s0 : 10;
        // ★[JACK 1203 «버튼을 누르면 팝업 — 임계점 · 최소점 체크박스 · 대상 관로 길이(디폴트 500 m) · 확인 누르면 바로 실행»] 값을 인자로 주면(시험 · 스크립트) 창 없이 돈다
        bool doHigh = Arg("high") != "0", doLow = Arg("low") != "0";
        double minLen = 500;
        if (Arg("minlen") is string ml) { if (double.TryParse(ml, System.Globalization.NumberStyles.Float, inv, out double m0) && m0 >= 0) minLen = m0; }
        else
        {
            var pick = EpaCritWindow.ShowIt();
            if (pick == null) return;
            doHigh = pick.High; doLow = pick.Low; minLen = pick.MinLen;
        }
        const double endGap = 5;      // 끝에서 이 안쪽은 안 끊는다(절점 바로 옆에 또 절점이 생기지 않게)
        // 고른 관만(없으면 전부)
        var picked = new HashSet<string>();
        var sel = doc.Editor.SelectImplied();
        if (sel.Status == PromptStatus.OK && sel.Value != null)
        {
            using var trS = db.TransactionManager.StartOpenCloseTransaction();
            foreach (ObjectId id in sel.Value.GetObjectIds())
            {
                if (trS.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                using var xd = ent.GetXDataForApplication(EpaMode.IdApp);
                if (xd == null) continue;
                foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string tg && tg.StartsWith("L:", StringComparison.Ordinal)) picked.Add(tg);
            }
            trS.Commit();
        }
        // 관마다 읽을 자리(길을 따라 step 마다)
        var jobs = new List<(string Id, double Za, double Zb, bool ResA, bool ResB, List<P2> Pts)>();
        // ★[중간 점검 1209] 관마다 이름으로 관 · 양 끝 절점을 선형으로 찾아 관 3만이면 O(n²) → 명령 시작에 색인을 한 번(같은 이름이 둘이면 첫 것 — 전의 FirstOrDefault 와 같다)
        var pipeById = new Dictionary<string, HydroPipe>(); foreach (var cp in s.Built.Net.Pipes) pipeById.TryAdd(cp.Id, cp);
        var nodeById = new Dictionary<string, HydroNode>(); foreach (var cn in s.Built.Net.Nodes) nodeById.TryAdd(cn.Id, cn);
        foreach (var (tag, pts) in s.LinkAt)
        {
            if (picked.Count > 0 && !picked.Contains(tag)) continue;
            var hp = pipeById.GetValueOrDefault(tag[2..]);
            if (hp == null || hp.Kind.Length > 0 || pts.Count < 2) continue;
            var a = nodeById.GetValueOrDefault(hp.From); var b = nodeById.GetValueOrDefault(hp.To);
            if (a == null || b == null) continue;
            double total = 0;
            for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.DistPublic(pts[k], pts[k + 1]);
            if (total <= minLen || total < 2 * endGap + 1) continue;
            var samples = new List<P2>();
            for (double d = endGap; d <= total - endGap + 1e-9; d += step)
            {
                double run = 0;
                for (int k = 0; k + 1 < pts.Count; k++)
                {
                    double seg = RawPipe.DistPublic(pts[k], pts[k + 1]);
                    if (d <= run + seg + 1e-9 && seg > 1e-9) { double f = (d - run) / seg; samples.Add(new P2(pts[k].X + (pts[k + 1].X - pts[k].X) * f, pts[k].Y + (pts[k + 1].Y - pts[k].Y) * f)); break; }
                    run += seg;
                }
            }
            // 꺾인 점도 본다(고개 · 골이 꺾인 점에 있기 쉽다)
            for (int k = 1; k + 1 < pts.Count; k++) samples.Add(pts[k]);
            bool ra = a.Kind == HydroNodeKind.Reservoir, rb = b.Kind == HydroNodeKind.Reservoir;
            jobs.Add((hp.Id, a.Elev, b.Elev, ra, rb, new List<P2> { new P2(a.X, a.Y), new P2(b.X, b.Y) }.Concat(samples).ToList()));
        }
        if (jobs.Count == 0) { Say(picked.Count > 0 ? $"고른 것 가운데 볼 관 없음({minLen:0} m 를 넘는 관만 봄 · 밸브 · 펌프 건너뜀)" : $"{minLen:0} m 를 넘는 관 없음"); return; }
        var cuts = new List<(P2 At, bool High, string Id, double Z)>();
        var notes = new List<string>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var elev = HydroOps.ElevFunc(db, tr, s.P, jobs.SelectMany(j => j.Pts), notes);
            if (elev == null) { tr.Commit(); Say("지반고를 읽을 곳 없음 → 지표면을 두거나 사내망(서버 등고선)에 이어야 함" + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : "")); return; }
            foreach (var j in jobs)
            {
                // 배수지 · 탱크 쪽 끝은 수두가 아니라 그 자리의 지반고와 견준다
                //   견주는 높이 = 지반고 − 관 깊이(절점의 자동 표고와 같은 기준 — NetRepair.Build 가 그렇게 넣는다)
                double dep = s.P.EffDepth;
                double za = j.ResA ? (elev(j.Pts[0]) - dep) ?? j.Za : j.Za, zb = j.ResB ? (elev(j.Pts[1]) - dep) ?? j.Zb : j.Zb;
                double hi = Math.Max(za, zb) + tol, lo = Math.Min(za, zb) - tol;
                P2? top = null, bot = null; double topZ = hi, botZ = lo;
                for (int k = 2; k < j.Pts.Count; k++)
                {
                    if (elev(j.Pts[k]) is not double g) continue;
                    double z = g - dep;
                    if (RawPipe.DistPublic(j.Pts[k], j.Pts[0]) < endGap || RawPipe.DistPublic(j.Pts[k], j.Pts[1]) < endGap) continue;
                    if (z > topZ) { topZ = z; top = j.Pts[k]; }
                    if (z < botZ) { botZ = z; bot = j.Pts[k]; }
                }
                if (doHigh && top is P2 tp) cuts.Add((tp, true, j.Id, topZ));
                if (doLow && bot is P2 bp) cuts.Add((bp, false, j.Id, botZ));
            }
            tr.Commit();
        }
        if (cuts.Count == 0) { Say($"{minLen:0} m 넘는 관 {jobs.Count}개 — 양 끝보다 {tol:0.##} m 넘게 높거나 낮은 지점 없음"); return; }
        var stored = s.P.ToRaw();
        int high = 0, low = 0, miss = 0;
        foreach (var c in cuts)
        {
            var near = NetRepair.Nearest(stored, c.At, 0.5);
            if (near.Index < 0 || !SplitKeep(s, stored, near.Index, near.Q)) { miss++; continue; }
            if (c.High) high++; else low++;
        }
        s.P.TakePipes(stored);
        HydroOps.Save(db, s.P);
        EpaAgain(doc, s);
        PipeLog.Line($"[EPANET] 임계점 끊기 — 관 {jobs.Count}개 · 높은 점 {high} · 낮은 점 {low} · 못 끊음 {miss}: " + string.Join(" / ", cuts.Take(12).Select(c => $"{c.Id} {(c.High ? "▲" : "▼")}{c.Z:0.0}")));
        Say($"임계점 끊기 — {minLen:0} m 넘는 관 {jobs.Count}개를 봄 · 높은 점 {high}곳 · 낮은 점 {low}곳에 절점을 넣음" + (miss > 0 ? $" · 못 끊음 {miss}곳" : "") + " → Run 으로 압력 확인");
    });

    /// <summary>EPANET 의 Reverse — 관의 방향(시작 · 끝 절점)을 뒤집는다. 신설 노선의 관은 노선의 방향을 따른다(여기서 못 뒤집음).</summary>
    [CommandMethod("DH_PIPE", "DHEPAREVERSE", CommandFlags.Modal)]
    public void EpaReverse() => Run("EPANET Reverse", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string tag = Arg("tag") ?? "";
        if (!tag.StartsWith("L:", StringComparison.Ordinal)) { Say("관을 고를 것"); return; }
        var rp = s.P.RawOf(tag[2..]);
        if (rp != null && "P" + rp.Uid != s.P.Names.InnerOf(tag[2..], false)) { Say("신설 노선과 닿아 나뉜 토막 — 여기서 못 뒤집음"); return; }
        if (rp == null) { Say("신설 노선의 관 — 노선의 방향을 따름"); return; }
        rp.Pts.Reverse();
        (rp.ZFrom, rp.ZTo) = (rp.ZTo, rp.ZFrom);
        HydroOps.Save(doc.Database, s.P);
        EpaAgain(doc, s);
        Say("관 " + tag[2..] + " 방향 뒤집음");
    });

    [CommandMethod("DH_PIPE", "DHEPARUN", CommandFlags.Modal)]
    public void EpaRun() => Run("EPANET Run", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string msg = EpaMode.Run(doc, s);
        EpaMode.ReloadBrowser();
        Say(s.Status);
        if (PipeLog.Headless) return;
        // ★[JACK 1203 «EPANET 그대로 표출하지 말고 한글로 알기 쉽게 이유와 사유 · 해당 위치를 확인할 수 있는 기능»]
        //   알릴 것이 있으면 한글 알림 창(무엇이 · 왜 · 할 일 + 위치 보기) · 없으면 EPANET 의 한 줄
        bool clean = s.Res != null && s.Res.Ok && EpaDiagnose.Find(s).All(i => i.Level >= 2);
        if (clean) { EpaDiagnose.Close(); System.Windows.MessageBox.Show("Run was successful.", "Run Status"); }
        else EpaDiagnose.Show(s);
    });

    /// <summary>아직 없는 EPANET 단추 — 어느 단계에서 들어오는지 알린다(EPANET 과 같은 자리에 단추는 둔다 — JACK 1202 «똑같은 배치»).</summary>
    [CommandMethod("DH_PIPE", "DHEPASOON", CommandFlags.Modal)]
    public void EpaSoon() => Run("EPANET", doc => Say(Arg("what") ?? "준비 중"));

    /// <summary>
    /// ★[JACK 1203 «Backdrop 누르면 위성지도 삽입 기능 실행 — 드래그하면 위성지도 나오게»] View › Backdrop = 위성지도 넣기.
    /// DH 정지의 «위성지도 추가»(DHMAP — 두 점으로 범위를 끌면 그 범위의 위성사진을 도면 좌표계에 맞춰 깖)를 그대로 부른다. 도면에 좌표계가 없으면 좌표계 창부터.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPABACK", CommandFlags.Modal)]
    public void EpaBackdrop() => Run("EPANET Backdrop", doc =>
    {
        if (Epa(doc) is not { } s) return;
        if (HydroOps.DrawingEpsg(doc.Database) == 0) { Say("도면 좌표계 없음 → 좌표계부터 지정(그 뒤 Backdrop 을 다시)"); EpaMode.Send("DHEPAGL"); return; }
        EpaHide.KeepLayer(doc.Database, BasemapLayer);      // 모드 안에서 일부러 까는 배경은 가리지 않는다
        Say("위성지도 — 넣을 범위의 두 구석을 찍음");
        doc.SendStringToExecute("DHMAP ", true, false, true);
    });

    /// <summary>메뉴의 알림 창 — Project › Summary · Report › Status · Help › Units.</summary>
    [CommandMethod("DH_PIPE", "DHEPAINFO", CommandFlags.Modal)]
    public void EpaInfo() => Run("EPANET", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string what = Arg("what") ?? "summary";
        var net = s.Built?.Net;
        string title, text;
        if (what == "status") { title = "Status Report"; text = s.Report.Length > 0 ? s.Report : "해석 결과 없음 — Run"; }
        else if (what == "units")
        {
            string u = s.P.Hydro.FlowUnits;
            title = "Units";
            text = string.Join("\n", new[]
            {
                $"Flow · Demand : {u}", "Head · Elevation · Pressure : m", "Length : m", "Diameter : mm", "Velocity : m/s", "Unit Headloss : m/km",
                $"Roughness : {(s.P.Hydro.Headloss == "D-W" ? "mm (Darcy-Weisbach)" : s.P.Hydro.Headloss == "C-M" ? "Manning n" : "Hazen-Williams C")}",
            });
        }
        else
        {
            title = "Summary";
            int nj = net?.Nodes.Count(n => n.Kind == HydroNodeKind.Junction) ?? 0, nr = net?.Nodes.Count(n => n.Kind == HydroNodeKind.Reservoir) ?? 0, np = net?.Pipes.Count ?? 0;
            text = string.Join("\n", new[]
            {
                $"Number of Junctions    {nj:N0}", $"Number of Reservoirs   {nr:N0}", "Number of Tanks        0", $"Number of Pipes        {np:N0}", "Number of Pumps        0", "Number of Valves       0",
                $"Flow Units             {s.P.Hydro.FlowUnits}", $"Headloss Formula       {s.P.Hydro.Headloss}", "Quality Parameter      None",
                "", $"해석에서 빠진 관(공급 점과 안 이어짐)  {s.Built?.Cut.Count ?? 0:N0}", $"수요 합  {(s.Built?.DemandTotal ?? 0) * HydroOptions.PerLps(s.P.Hydro.FlowUnits):0.###} {s.P.Hydro.FlowUnits}",
            });
        }
        Say(title + " — " + text.Replace("\n", " / "));
        if (PipeLog.Headless) return;
        if (what == "status") EpaTextWindow.View(title, text); else System.Windows.MessageBox.Show(text, title);
    });

    /// <summary>Find — 이름으로 절점 · 관을 찾아 그 자리로 가고 브라우저에서 고른다.</summary>
    [CommandMethod("DH_PIPE", "DHEPAFIND", CommandFlags.Modal)]
    public void EpaFind() => Run("EPANET Find", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var r = doc.Editor.GetString(new PromptStringOptions("\nFind — 절점 · 관의 ID(예: N12 · P3): ") { AllowSpaces = false });
        if (r.Status != PromptStatus.OK || r.StringResult.Trim().Length == 0) return;
        string id = r.StringResult.Trim();
        string? tag = s.Ent.Keys.FirstOrDefault(t => string.Equals(t[2..], id, StringComparison.OrdinalIgnoreCase) && !t.StartsWith("X:", StringComparison.Ordinal));
        if (tag == null) { Say($"«{id}» 없음"); return; }
        EpaMode.GoTo(tag);
        EpaMode.SelectInBrowser(tag);
    });

    [CommandMethod("DH_PIPE", "DHEPAOPT", CommandFlags.Modal)]
    public void EpaOptions() => Run("EPANET Options", doc => { if (Epa(doc) != null) EpaMode.ShowOptions(); });

    /// <summary>자료 준비 창(기존 관 SHP · 계량기 · 검증 / 보정 · 자료조인) — 닫으면 관망을 다시 읽는다.</summary>
    [CommandMethod("DH_PIPE", "DHEPAPREP", CommandFlags.Modal)]
    public void EpaPrep() => Run("EPANET 자료 준비", doc =>
    {
        if (Epa(doc) is not { } s) return;
        CsFirst(doc, s);
        HydroOps.Save(doc.Database, s.P);
        // ★[JACK 1208] 띄운 채 쓰는 창 — 닫은 뒤의 일은 닫힐 때(도면을 잠근 채). 창이 열린 동안 DH 관로 명령은 막혀 있어(Run) 모드 상태는 그대로다
        HydroStudio.ShowIt(doc, 0, w =>
        {
            if (ReferenceEquals(EpaMode.Of(doc), s))
            {
                s.P = HydroOps.Load(doc.Database);
                // ★[JACK 1203 «만들지도 않았는데 작성기 닫으면 골격화가 돼 버림»] [관망 만들기]로 닫았을 때만 모형에 관망을 그린다.
                //   그냥 닫았으면 자료만 다시 읽고(브라우저는 맞춤) 모형의 그림은 그대로 둔다
                if (w.After == "DHEPANET") EpaAgain(doc, s);
                else { s.SaveDirty = false; EpaMode.Rebuild(doc, s); EpaMode.ReloadBrowser(); }
            }
            // [원지반 가져오기]로 닫았으면 서버 지도를 연다([관망 만들기]로 닫았으면 위에서 이미 모형에 다시 그렸다)
            if (w.After.Length > 0 && w.After != "DHEPANET")
            {
                PipeArgs.Set(w.After, w.AfterArgs);
                doc.SendStringToExecute(w.After + " ", true, false, true);
            }
        });
    });

    [CommandMethod("DH_PIPE", "DHEPAINP", CommandFlags.Modal)]
    public void EpaInp() => Run("INP 생성", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string text = EpaMode.Inp(doc, s);
        var bad = s.Built!.Net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0) Say("알림 — 이대로는 EPANET 이 못 품: " + string.Join(" · ", bad.Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)));
        string? path = Arg("path");
        if (path == null)
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "INP 생성", Filter = "EPANET (*.inp)|*.inp", FileName = Path.GetFileNameWithoutExtension(doc.Name) + ".inp" };
            if (d.ShowDialog() != true) return;
            path = d.FileName;
        }
        File.WriteAllText(path, text, HydroRunner.InpEncoding());
        string unsent = s.Built.Net.UnsentNote();      // ★[검토 1206 2차 M3] 관망에 없는 이름을 가리키는 제어 · 규칙은 INP 에서 뺐음
        Say($"INP 생성 — {Path.GetFileName(path)} (절점 {s.Built.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count})" + (unsent.Length > 0 ? " · " + unsent : ""));
    });

    /// <summary>찍은 점을 가까운 절점(관에 붙은 것 · 먼저 찍어 둔 것)에 붙인다 — 없으면 null.</summary>
    private static P2? EpaSnapNode(EpaMode.State s, P2 at, double r)
    {
        P2? best = null; double bd = r;
        if (s.Built != null)
            foreach (var n in s.Built.Net.Nodes) { double d = RawPipe.DistPublic(new P2(n.X, n.Y), at); if (d <= bd) { bd = d; best = new P2(n.X, n.Y); } }
        foreach (var q in s.Raw.Pipes) foreach (var e in new[] { q.Pts[0], q.Pts[^1] }) { double d = RawPipe.DistPublic(e, at); if (d <= bd) { bd = d; best = e; } }
        foreach (var q in s.P.Loose) { double d = RawPipe.DistPublic(q, at); if (d <= bd) { bd = d; best = q; } }
        return best;
    }

    /// <summary>
    /// ★[검토 1203 높음] 관을 나누되 «넣은 값»을 지킨다 — 앞 토막은 원래 이름이라 넣은 길이가 통째로 남고 뒤 토막은 새 이름이라 넣은 값이 하나도 없던 것.
    /// 넣은 길이는 수리 길이(Len)로 옮겨 자리 비율로 나누고(합이 그대로), 관경 · 조도 · 부손실 · 상태 · 설명 · 꼬리표는 뒤 토막도 물려받는다.
    /// </summary>
    private static bool SplitKeep(EpaMode.State s, RawNet stored, int index, P2 at)
    {
        var pipe = stored.Pipes[index];
        int before = stored.Pipes.Count;
        string id = s.P.Names.Of("P" + pipe.Uid);
        s.P.Edits.Pipes.TryGetValue(id, out var e);
        if (pipe.Kind.Length == 0 && e?.Length is double len && len > 0) { pipe.Len = len; e.Length = null; }      // 나누기가 Len 을 자리 비율로 나눈다
        if (!NetRepair.SplitAt(stored, index, at, s.P.Options.Tol)) return false;
        if (stored.Pipes.Count > before && e != null)
        {
            var tail = stored.Pipes[^1];
            var used = new HashSet<string>(s.P.Names.Map.Values);
            if (s.Built != null) foreach (var q in s.Built.Net.Pipes) used.Add(q.Id);
            s.P.Edits.Pipes[s.P.Names.Ensure("P" + tail.Uid, 3, used)] = new HydroEdits.PipeEdit { DiaMm = e.DiaMm, Rough = e.Rough, Loss = e.Loss, Status = e.Status, Description = e.Description, Tag = e.Tag, Extra = new(e.Extra) };
        }
        return true;
    }

    /// <summary>그 자리의 절점 이름표(«N:…») — 없으면 null.</summary>
    private static string? NodeTagAt(EpaMode.State s, P2 at, double tol)
    {
        string? best = null; double bd = tol;
        foreach (var (tag, v) in s.NodeAt) { double d = RawPipe.DistPublic(v.At, at); if (d <= bd) { bd = d; best = tag; } }
        return best;
    }

    /// <summary>화면 n 점(px)의 도면 길이(모르면 0).</summary>
    private static double PxToDwg(double px)
    {
        // 화면 없는 Civil(accoreconsole)은 SCREENSIZE 가 아주 작아 «2 px»가 100 m 를 넘었다(자가 시험 ⑲ — 옮긴 절점이 104 m 떨어진 절점에 붙음) → 화면이 없거나 화면 크기가 이상하면 0
        if (PipeLog.Headless) return 0;
        try
        {
            double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"));
            var sz = (Autodesk.AutoCAD.Geometry.Point2d)AcadApp.GetSystemVariable("SCREENSIZE");
            return sz.Y >= 200 && view > 0 ? view / sz.Y * px : 0;
        }
        catch { return 0; }
    }

    /// <summary>«닿음»의 거리 — 오차범위와 화면 2 px 가운데 큰 것(객체 스냅으로 찍은 끝점은 0 이므로 늘 닿음 · 떨어져 그린 선은 안 닿음).</summary>
    private static double JoinReach(EpaMode.State s) => Math.Max(s.P.Options.Tol, PxToDwg(2));

    /// <summary>
    /// 안 이은 관(외톨이)의 옮긴 끝 → 닿은 절점(관망 절점 · 저장된 관의 끝 · 먼저 찍은 절점) 또는 닿은 관(그 자리에서 끊어 분기).
    /// stored 에는 옮기는 관 자신이 빠져 있어야 한다(제 끝에 도로 붙지 않게). 밸브 · 펌프는 끊지 않는다. 못 붙이면 (false, 그 자리).
    /// </summary>
    private static (bool Hit, P2 At) AttachEnd(EpaMode.State s, RawNet stored, P2 at, double r)
    {
        P2? best = null; double bd = r;
        void Try(P2 q) { double d = RawPipe.DistPublic(q, at); if (d <= bd) { bd = d; best = q; } }
        if (s.Built != null) foreach (var n in s.Built.Net.Nodes) Try(new P2(n.X, n.Y));
        foreach (var q in stored.Pipes) if (q.Pts.Count >= 2) { Try(q.Pts[0]); Try(q.Pts[^1]); }
        foreach (var q in s.P.Loose) Try(q);
        if (best is P2 b) return (true, b);
        int bi = -1; P2 bq = at; double bd2 = r;
        for (int i = 0; i < stored.Pipes.Count; i++)
        {
            var q = stored.Pipes[i];
            if (q.Pts.Count < 2 || q.Kind.Length > 0) continue;
            for (int k = 0; k + 1 < q.Pts.Count; k++)
            {
                double vx = q.Pts[k + 1].X - q.Pts[k].X, vy = q.Pts[k + 1].Y - q.Pts[k].Y, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((at.X - q.Pts[k].X) * vx + (at.Y - q.Pts[k].Y) * vy) / l2, 0, 1);
                var p = new P2(q.Pts[k].X + vx * t, q.Pts[k].Y + vy * t);
                double d = RawPipe.DistPublic(p, at);
                if (d <= bd2) { bd2 = d; bi = i; bq = p; }
            }
        }
        if (bi >= 0 && SplitKeep(s, stored, bi, bq)) return (true, bq);
        return (false, at);
    }

    /// <summary>찍은 점을 절점 → 저장된 관(그 자리에서 나눔) → 빈 자리 차례로 붙인다.</summary>
    private static P2 EpaAttach(EpaMode.State s, RawNet stored, P2 at, double r)
    {
        if (EpaSnapNode(s, at, r) is P2 n) return n;
        var near = NetRepair.Nearest(stored, at, r);
        if (near.Index < 0) return at;
        SplitKeep(s, stored, near.Index, near.Q);
        return near.Q;
    }

    [CommandMethod("DH_PIPE", "DHEPAADD", CommandFlags.Modal)]
    public void EpaAdd() => Run("EPANET Add", doc =>
    {
        if (Epa(doc) is not { } s) return;
        CsFirst(doc, s);
        string kind = Arg("kind") ?? "J";
        var ed = doc.Editor;
        double r = 1.0;
        try { r = Math.Max(0.3, Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")) * 0.012); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var ucs = ed.CurrentUserCoordinateSystem;
        P2? Pick(string prompt, P2? from = null)
        {
            var o = new PromptPointOptions("\n" + prompt) { AllowNone = true };
            if (from is P2 f) { o.UseBasePoint = true; o.BasePoint = new Autodesk.AutoCAD.Geometry.Point3d(f.X, f.Y, 0).TransformBy(ucs.Inverse()); }
            var res = ed.GetPoint(o);
            if (res.Status != PromptStatus.OK) return null;
            var w = res.Value.TransformBy(ucs);
            return new P2(w.X, w.Y);
        }
        var stored = s.P.ToRaw();
        int n = 0;
        if (kind == "J")
        {
            while (Pick("Junction 자리 <Enter = 끝>: ") is P2 at)
            {
                if (EpaSnapNode(s, at, r) != null) { Say("그 자리에 이미 절점 있음"); continue; }
                var near = NetRepair.Nearest(stored, at, r);
                if (near.Index >= 0) SplitKeep(s, stored, near.Index, near.Q);
                else s.P.Loose.Add(at);
                n++;
                s.P.TakePipes(stored);
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
        }
        else if (kind is "R" or "T")
        {
            bool tank = kind == "T";
            while (Pick((tank ? "Tank" : "Reservoir") + " 자리 <Enter = 끝>: ") is P2 at)
            {
                P2 to = EpaAttach(s, stored, at, r);
                if (EpaSnapNode(s, to, s.P.Options.Tol) == null) s.P.Loose.Add(to);
                var src = new RawSource { At = to, Head = 0, Label = (tank ? "Tank" : "Reservoir") + (s.P.Sources.Count + 1), Tank = tank };
                if (tank)
                {
                    // EPANET 의 처음 값(미터계): 처음 수위 10 · 최저 0 · 최고 20 · 지름 50. 바닥 표고 = 그 자리의 지반고(읽히면)
                    double gl = 0;
                    try { using var trG = doc.Database.TransactionManager.StartTransaction(); gl = HydroOps.ElevFunc(doc.Database, trG, s.P, new[] { to })?.Invoke(to) ?? 0; trG.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    src.Props = new() { ["Elev"] = gl.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), ["InitLevel"] = (s.P.Defaults.TankHeight / 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), ["MinLevel"] = "0", ["MaxLevel"] = s.P.Defaults.TankHeight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), ["Diameter"] = s.P.Defaults.TankDia.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), ["Overflow"] = "No", ["MixModel"] = "Mixed" };
                    src.Head = src.Level;
                }
                s.P.Sources.Add(src);
                n++;
                s.P.TakePipes(stored);
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
            if (n > 0) Say(tank ? "Tank 의 바닥 표고 · 수위 · 지름을 속성 창에서 확인할 것(처음 값: 수위 10 · 지름 50)" : "Reservoir 의 *Total Head 를 속성 창에서 넣을 것(처음 값 0)");
        }
        else if (kind == "L")
        {
            // EPANET 의 Add Label — 자리를 찍고 글을 친다
            while (Pick("Label 자리 <Enter = 끝>: ") is P2 at)
            {
                var tr2 = ed.GetString(new PromptStringOptions("\nLabel 글: ") { AllowSpaces = true });
                if (tr2.Status != PromptStatus.OK || tr2.StringResult.Trim().Length == 0) break;
                s.P.Labels.Add(new EpaLabel { Text = tr2.StringResult.Trim(), X = at.X, Y = at.Y });
                n++;
                EpaMode.Draw(doc, s);
            }
            if (n > 0) { HydroOps.Save(doc.Database, s.P); Say($"Label {n}개 넣음"); EpaMode.ReloadBrowser(); }
            return;
        }
        else if (kind is "V" or "U")
        {
            // ★[JACK 1203 «밸브나 펌프 버튼을 눌러서 관로 위에 추가하면 자동으로 관이 앞뒤로 잘리면서 추가 · 이 길이 때문에 원래 관 길이가 공제되면 안 돼»]
            //   찍은 자리에서 관을 둘로 나누고 그 사이에 밸브 · 펌프(선 꼴 · 10 cm — 두 절점을 구분하려는 것일 뿐)를 넣는다.
            //   양쪽 관의 수리 길이 = 넣기 전 길이를 자리 비율로 나눈 값(합이 넣기 전과 같다). 화면에서는 두 절점이 겹쳐 보이고 그 위에 기호가 뜬다.
            //   ★[JACK 1205 «EPANET 에서 펌프와 밸브는 관로상에 찍었을 때 …»] 나누는 규칙은 도킹 연동(ADDON)과 같이 쓴다 → HydroOps.InsertOnPipe
            // ★[JACK 1204 «밸브 · 가압장을 관로 위에 설치 시 노드가 안 생겨»] 10 cm 로 붙인 두 절점이 기호(반길이 2.6r · 가림 3.2r)에 가려 숨겨졌다
            //   → 넣는 순간의 화면에서 기호 바깥에 두 절점이 보이게 벌린다(절점 반지름 r 의 8배 · 관 길이의 1/3 까지). 수리 길이는 그대로 나눠 가진다.
            double rNode = 0;
            if (!PipeLog.Headless) try { rNode = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")) * 0.0042 * Math.Clamp(s.P.Map.NodeSize, 1, 9) / 3.0; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 화면 없는 Civil = 예전 벌림(0.1 m)
            string what = kind == "V" ? "Valve" : "Pump";
            while (Pick(what + " 자리(관 위) <Enter = 끝>: ") is P2 at)
            {
                var near = NetRepair.Nearest(stored, at, r);
                if (near.Index < 0) { Say("관 위를 찍을 것"); continue; }
                string why = HydroOps.InsertOnPipe(s.P, stored, near.Index, near.Q, what, 8 * rNode, () => new HashSet<string>(s.Built!.Net.Pipes.Select(q => q.Id)));
                if (why.Length > 0) { Say(why); continue; }
                n++;
                s.P.TakePipes(stored);
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
                stored = s.P.ToRaw();
            }
            if (n > 0) Say(kind == "V" ? "Valve 의 *Type · *Setting 을 속성 창에서 넣을 것(처음 값 PRV · 0)" : "Pump 의 Pump Curve(Browser › Curves) 나 Power 를 속성 창에서 넣을 것");
        }
        else
        {
            while (Pick("Pipe 의 시작 절점 <Enter = 끝>: ") is P2 a)
            {
                var pts = new List<P2> { EpaAttach(s, stored, a, r) };
                // ★[JACK 1203 «파이프 기능 누르고 그릴 때 아무것도 안 보이다가 마지막에 엔터 쳐야 보여서 너무 불편»]
                //   찍은 구간을 바로 보여 준다(임시 그림 — 도면에는 안 들어감). 끝나면 지우고 진짜 관으로 그린다
                var tm = Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
                var none = new Autodesk.AutoCAD.Geometry.IntegerCollection();
                var ghost = new Autodesk.AutoCAD.DatabaseServices.Polyline { ColorIndex = 2 };
                ghost.AddVertexAt(0, new Autodesk.AutoCAD.Geometry.Point2d(pts[0].X, pts[0].Y), 0, 0, 0);
                bool shown = false;
                try
                {
                    while (Pick("다음 점(끝 절점에서 Enter): ", pts[^1]) is P2 q)
                    {
                        pts.Add(q);
                        ghost.AddVertexAt(ghost.NumberOfVertices, new Autodesk.AutoCAD.Geometry.Point2d(q.X, q.Y), 0, 0, 0);
                        try
                        {
                            if (!shown) { tm.AddTransient(ghost, Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectShortTerm, 128, none); shown = true; }
                            else tm.UpdateTransient(ghost, none);
                        }
                        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }
                }
                finally
                {
                    try { if (shown) tm.EraseTransient(ghost, none); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    ghost.Dispose();
                }
                if (pts.Count < 2) break;
                pts[^1] = EpaAttach(s, stored, pts[^1], r);
                if (RawPipe.DistPublic(pts[0], pts[^1]) <= s.P.Options.Tol && pts.Count == 2) { Say("시작과 끝이 같은 절점"); continue; }
                s.P.TakePipes(stored);
                // EPANET 의 처음 값: 조도 100. 관경은 미터계라 300 mm(EPANET 의 12 in 자리)
                s.P.Pipes.Add(new RawPipe { Pts = pts, DiaMm = s.P.Defaults.PipeDia, Rough = s.P.Defaults.PipeRough, Existing = true, Source = "EPA", Layer = "EPANET" });
                stored = s.P.ToRaw();
                n++;
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
        }
        s.P.TakePipes(stored);
        if (n > 0) EpaAgain(doc, s);
        Say(n == 0 ? "넣은 것 없음" : $"{(kind == "J" ? "Junction" : kind == "R" ? "Reservoir" : kind == "T" ? "Tank" : kind == "V" ? "Valve" : kind == "U" ? "Pump" : "Pipe")} {n}개 넣음");
    });

    /// <summary>
    /// ★[JACK 1203 «EPANET 모드에서 CAD에 반영 단추 — 고른 관로 · 절점 · 배수지만 캐드로 보냄 · 속성 OD 에 EPANET 에서 수행했던 속성이 다 ·
    ///   나중에 이걸로 종단 기능에서 수리종단도»] 고른 EPANET 객체를 보통의 캐드 객체로 남긴다(모드를 꺼도 남는다).
    /// 관 = 폴리선(레이어 EPANET-Pipes) · 절점 = 점(EPANET-Junctions · 점의 Z = 표고) · 배수지 = 점(EPANET-Reservoirs · Z = 수두).
    /// 객체마다 객체 자료(OD) 표 «EPANET» 한 줄(넣은 값 + 해석 결과). 같은 이름을 다시 보내면 앞 것을 갈아 끼운다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPATOCAD", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void EpaToCad() => Run("EPANET → CAD", doc =>
    {
        if (Epa(doc) is not { } s || s.Built == null) return;
        var db = doc.Database;
        var r = doc.Editor.SelectImplied();
        if (r.Status != PromptStatus.OK) r = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n평면도로 보낼 관로 고르기(절점 · 기호가 섞여도 관로만 보냄): " });
        if (r.Status != PromptStatus.OK) return;
        var tags = new List<string>();
        using var tr = db.TransactionManager.StartTransaction();
        foreach (ObjectId id in r.Value.GetObjectIds())
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
            using var xd = ent.GetXDataForApplication(EpaMode.IdApp);
            if (xd == null) continue;
            foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && !t.StartsWith("X:", StringComparison.Ordinal)) tags.Add(t);
        }
        // ★[JACK 1203 «캐드에 반영 시에도 사용자가 어떻게 선택해도 관로만 가져오게»] 절점 · 배수지 · 탱크 · 펌프 · 밸브는 골라도 뺀다 — 관만
        // ★[중간 점검 1209] 고른 것마다 · 관마다 이름으로 관 · 절점을 선형으로 찾아 관 3만이면 O(n²) → 명령 시작에 색인을 한 번(같은 이름이 둘이면 첫 것)
        var pipeById = new Dictionary<string, HydroPipe>(); foreach (var cp in s.Built.Net.Pipes) pipeById.TryAdd("L:" + cp.Id, cp);
        var nodeById = new Dictionary<string, HydroNode>(); foreach (var cn in s.Built.Net.Nodes) nodeById.TryAdd(cn.Id, cn);
        tags = tags.Distinct().Where(t => t.StartsWith("L:", StringComparison.Ordinal) && pipeById.TryGetValue(t, out var tp) && tp.Kind.Length == 0).ToList();
        if (tags.Count == 0) { tr.Commit(); Say("고른 것 가운데 관로 없음"); return; }
        // ★[JACK 1203 «관로 설계할 때 절점까지 보이면 평면도만 지저분 — 캐드에 반영은 관로만 하고 싶어»]
        //   절점은 딸려 보내지 않는다(고른 것만). 동수경사선에 필요한 양 끝 절점의 표고 · 수두 · 압력은 관의 OD 에 같이 적는다(EpaOd 의 Start… · End… 칸)
        // 앞서 보낸 같은 이름의 객체(표식 DH_EPA_CAD)는 갈아 끼운다
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(EpaMode.CadApp)) { rat.UpgradeOpen(); var rec = new RegAppTableRecord { Name = EpaMode.CadApp }; rat.Add(rec); tr.AddNewlyCreatedDBObject(rec, true); }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var want = new HashSet<string>(tags);
        int replaced = 0;
        foreach (ObjectId id in ms)
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity old) continue;
            using var xd = old.GetXDataForApplication(EpaMode.CadApp);
            if (xd == null) continue;
            foreach (TypedValue tv in xd)
                if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && want.Contains(t)) { old.UpgradeOpen(); old.Erase(); replaced++; break; }
        }
        ObjectId lp = CivilUtil.EnsureLayer(db, tr, "EPANET-Pipes", 4), lj = CivilUtil.EnsureLayer(db, tr, "EPANET-Junctions", 2), lr = CivilUtil.EnsureLayer(db, tr, "EPANET-Reservoirs", 5);
        // ★[JACK 1203 «캐드에 반영하면 EPANET 모드에도 남아서 겹쳐서 보여»] 반영한 객체의 레이어는 모드가 켜져 있는 동안 꺼 둔다(모드를 끄면 보인다)
        EpaMode.ShowCadLayers(db, tr, false);
        int nPipe = 0, nNode = 0, nRes = 0, od = 0;
        foreach (string tag in tags)
        {
            var vals = EpaOd.Values(s, tag);
            if (vals == null) continue;
            Entity? e = null;
            if (tag.StartsWith("L:", StringComparison.Ordinal))
            {
                var pts = s.LinkPts.GetValueOrDefault(tag);
                if (pts == null || pts.Count < 2) continue;
                // 3D 폴리선: 양 끝 = 절점의 높이(절점 = 표고 · 배수지 = 수두) · 가운데 = 길이 비례
                var hp = pipeById.GetValueOrDefault(tag);
                double Zn(string nid) { var nd = nodeById.GetValueOrDefault(nid); return nd == null ? 0 : nd.Kind == HydroNodeKind.Reservoir ? nd.Head : nd.Elev; }
                double za = hp != null ? Zn(hp.From) : 0, zb = hp != null ? Zn(hp.To) : 0, total = 0, run = 0;
                for (int k = 0; k + 1 < pts.Count; k++) total += RawPipe.DistPublic(pts[k], pts[k + 1]);
                var p3 = new Autodesk.AutoCAD.Geometry.Point3dCollection();
                for (int k = 0; k < pts.Count; k++)
                {
                    if (k > 0) run += RawPipe.DistPublic(pts[k - 1], pts[k]);
                    p3.Add(new Autodesk.AutoCAD.Geometry.Point3d(pts[k].X, pts[k].Y, total > 1e-9 ? za + (zb - za) * run / total : za));
                }
                e = new Polyline3d(Poly3dType.SimplePoly, p3, false) { LayerId = lp }; nPipe++;
            }
            else if (s.NodeAt.TryGetValue(tag, out var na))
            {
                var n = nodeById.GetValueOrDefault(tag[2..]);
                double z = na.Res ? (n?.Head ?? 0) : (n?.Elev ?? 0);
                e = new DBPoint(new Autodesk.AutoCAD.Geometry.Point3d(na.At.X, na.At.Y, z)) { LayerId = na.Res ? lr : lj };
                if (na.Res) nRes++; else nNode++;
            }
            if (e == null) continue;
            ms.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, EpaMode.CadApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag))) e.XData = rb;
            if (EpaOd.WriteTo(db, e, vals)) od++;
        }
        tr.Commit();
        bool solved = s.Res != null && s.Res.Ok;
        Say($"평면도로 관로 보내기(EPANET 모드를 끄면 보임) — 관 {nPipe}개" + (replaced > 0 ? $" · 갈아 끼움 {replaced}" : "") + (od < nPipe + nNode + nRes ? " · 객체 자료(OD) 못 적음" : " · OD «EPANET»")
            + (solved ? "" : " · 해석 결과 없음(Run 뒤에 다시 보내면 결과도 들어감)"));
    });

    /// <summary>
    /// ★[JACK 1203 «EPANET 모드에서 PL 로 그리면 기존 관과 붙으면 자동으로 그 지점에 노드가 생겨 분리되고 관로 길이도 자동 ·
    ///   새로 그린 관로의 노드도 자동 생성되면서 GL 도 자동»] 모드 중에 캐드의 선 · 폴리선 명령으로 그린 선을 관으로 받는다.
    /// 양 끝: 절점 곁이면 그 절점 · 기존 관 위면 그 자리에서 관을 나눔 · 빈 곳이면 새 절점. 가운데 꺾인 점이 기존 관 · 절점에 닿으면 거기서도 나눈다.
    /// 길이 = 그린 길이 · GL = 지표면 / 서버 등고선(다시 만들 때 저절로). 그린 선은 지우고 관망 객체로 바꿔 그린다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPATAKE", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaTake() => Run("EPANET 선 → 관", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var db = doc.Database;
        var todo = s.NewEnts.Distinct().ToList();
        s.NewEnts.Clear();
        if (todo.Count == 0) return;
        // ★[JACK 1204 «offset 을 5 m 하면 노드가 근처 아무 데나 붙어 버려»] 전에는 화면 높이의 0.6 %(멀리 보면 수 m) 안의 절점 · 관에 붙였다
        //   → 자동 분할 켬: 끝점 · 꺾인 점이 절점 · 관에 «닿을» 때만(오차범위 또는 화면 2 px — 객체 스냅으로 찍은 것) · 끔: 붙이지 않음(캐드처럼 자유롭게)
        bool auto = s.P.AutoJoin;
        double r = JoinReach(s), tol = r;
        var stored = s.P.ToRaw();
        int made = 0;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in todo)
            {
                if (id.IsNull || id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                // 우리가 그린 관망 객체는 건너뛴다 — 단 관을 복사 · 간격띄우기 · 대칭한 «사본»(이름표는 같은데 그 이름표의 진짜 객체가 아님)은 새 관으로 받는다(JACK 1204 «작도의 자유로움»)
                //   사본은 원래 관의 관경 · 조도를 이어받는다(넣은 값이 있으면 그 값)
                double dia = s.P.Defaults.PipeDia, rough = s.P.Defaults.PipeRough;
                using (var x1 = ent.GetXDataForApplication(EpaMode.IdApp))
                    if (x1 != null)
                    {
                        string tag = "";
                        foreach (TypedValue tv in x1) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t) tag = t;
                        bool copy = tag.StartsWith("L:", StringComparison.Ordinal) && s.Ent.TryGetValue(tag, out var real) && real != id;
                        if (!copy) continue;
                        var hp0 = s.Built?.Net.Pipes.FirstOrDefault(q => q.Id == tag[2..]);
                        if (hp0 != null && hp0.Kind.Length == 0) { if (hp0.DiaMm > 0) dia = hp0.DiaMm; if (hp0.Rough > 0) rough = hp0.Rough; }
                    }
                using (var x2 = ent.GetXDataForApplication(EpaMode.CadApp)) if (x2 != null) continue;       // «CAD에 반영»으로 남긴 객체
                // 세계 좌표 · 호는 잘게(★검토 1205 — 꼭짓점만 폴리선 좌표계로 읽으면 호가 현이 되고 거울 복사한 선은 거울 자리)
                var pts = ent is Autodesk.AutoCAD.DatabaseServices.Polyline or Line or Polyline3d or Polyline2d ? HydroOps.EntityPts(tr, ent) : new List<P2>();
                // 겹친 점은 하나로
                for (int k = pts.Count - 1; k > 0; k--) if (RawPipe.DistPublic(pts[k], pts[k - 1]) < 1e-6) pts.RemoveAt(k);
                if (pts.Count < 2) continue;
                if (auto)
                {
                    pts[0] = EpaAttach(s, stored, pts[0], r);
                    pts[^1] = EpaAttach(s, stored, pts[^1], r);
                }
                // 가운데 꺾인 점이 기존 관 · 절점에 닿으면 그 자리에서 나눈다(기존 관도 · 새 관도) — 자동 분할을 켰을 때만
                //   ★[재검토 1205 신5] 사용자가 찍은 꼭짓점만 — 호를 나눈 점은 후보가 아니다(엇갈린 호가 교차점 곁의 나눈 점에서 저절로 이어지지 않게)
                var verts = new HashSet<(double, double)>(HydroOps.VertexPts(tr, ent).Select(q => (q.X, q.Y)));
                var cuts = new List<int> { 0 };
                for (int k = 1; auto && k + 1 < pts.Count; k++)
                {
                    if (!verts.Contains((pts[k].X, pts[k].Y))) continue;
                    if (EpaSnapNode(s, pts[k], tol) is P2 nn) { pts[k] = nn; cuts.Add(k); continue; }
                    var near = NetRepair.Nearest(stored, pts[k], tol);
                    if (near.Index < 0) continue;
                    SplitKeep(s, stored, near.Index, near.Q);
                    pts[k] = near.Q; cuts.Add(k);
                }
                // 닫힌 선(시점 = 종점)은 시점에서 가장 먼 점에서 둘로 — 양 끝이 한 절점인 관은 해석에서 빠진다(재검토 1205 신8)
                if (pts.Count >= 3 && RawPipe.DistPublic(pts[0], pts[^1]) <= s.P.Options.Tol)
                {
                    int far = 1;
                    for (int k = 2; k + 1 < pts.Count; k++) if (RawPipe.DistPublic(pts[0], pts[k]) > RawPipe.DistPublic(pts[0], pts[far])) far = k;
                    if (!cuts.Contains(far)) { cuts.Add(far); cuts.Sort(); }
                }
                cuts.Add(pts.Count - 1);
                s.P.TakePipes(stored);
                for (int c = 0; c + 1 < cuts.Count; c++)
                {
                    var seg = pts.GetRange(cuts[c], cuts[c + 1] - cuts[c] + 1);
                    if (seg.Count == 2 && RawPipe.DistPublic(seg[0], seg[1]) <= s.P.Options.Tol) continue;
                    // EPANET 의 처음 값: 조도 100 · 관경은 미터계라 300 mm(EPANET 의 12 in 자리) — 관을 복사한 것이면 원래 관의 값
                    s.P.Pipes.Add(new RawPipe { Pts = seg, DiaMm = dia, Rough = rough, Existing = true, Source = "EPA", Layer = "EPANET" });
                    made++;
                }
                stored = s.P.ToRaw();
                ent.UpgradeOpen(); ent.Erase();
            }
            tr.Commit();
        }
        s.P.TakePipes(stored);
        if (made == 0) return;
        HydroOps.Save(db, s.P);
        EpaAgain(doc, s);
        Say($"그린 선 → Pipe {made}개(절점 · 길이 · GL 저절로 · 관경 300 · 조도 100 — 속성 창에서 고칠 것)");
    });

    /// <summary>
    /// ★[JACK 1203 «노드를 움직여서 관로 위치를 변경하면 그 위치에 맞게 GL 이 업데이트» · «관을 끌어 옮기는 기능은 없어 — 무조건 절점으로만» ·
    ///   «밸브나 펌프가 아닌 관은 끌어당기면 관 길이와 해당 위치의 노드 GL 이 업데이트»] 모형에서 절점(점 · 배수지)을 끌어 옮긴 것을 자료에 반영한다.
    ///  · 그 절점에 붙은 관의 끝이 따라간다 → 길이 = 새로 그려진 길이(직접 넣은 길이는 그대로) · GL = 새 자리(직접 넣은 표고는 그대로)
    ///  · 밸브 · 펌프의 두 절점은 한 몸 — 한쪽을 끌면 반대쪽도 같이 간다(밸브 · 펌프는 늘 한 점)
    ///  · 절점의 이름 · 넣은 값(수요 …)은 그대로 따라간다 · 신설 노선의 절점은 여기서 못 옮김(노선에서) · 관을 끈 것은 되돌린다
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPAMOVE", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaMove() => Run("EPANET 절점 옮기기", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var moves = s.Moved.ToList();
        var touched = s.LinkTouched.ToList();
        s.Moved.Clear(); s.Reverted = false; s.LinkTouched.Clear();
        double tol = Math.Max(s.P.Options.Tol, 0.02);
        int done = 0, skipped = 0, bent = 0, joined = 0, freeMoved = 0, xSkip = 0;
        // 꺾인 점(EPANET 의 Vertices): 그립으로 관의 가운데 점을 옮기거나 더하고 뺀 것 — 양 끝이 그대로면 받아들인다(끝은 절점으로만 옮긴다)
        if (touched.Count > 0)
        {
            using var trV = doc.Database.TransactionManager.StartTransaction();
            foreach (string tag in touched)
            {
                if (!s.Ent.TryGetValue(tag, out var lid) || lid.IsNull || lid.IsErased) continue;
                // ★[JACK 1204 스샷 «자동 분할을 끄나 켜나 선 끝을 기존 관로로 옮겨도 안 끊어져»] 외톨이 관(X: — 공급 점과 안 이어진 주황 선)
                //   저장된 관 하나가 통째로 이 선일 때 새 꼴을 받는다. 끝을 옮겼으면 자동 분할 켬 = 닿은 절점에 붙이거나 닿은 관을 그 자리에서 끊어 분기(절점 생김) ·
                //   끔 = 놓은 자리 그대로(캐드처럼 — 붙이지 않음)
                if (tag.StartsWith("X:", StringComparison.Ordinal))
                {
                    if (trV.GetObject(lid, OpenMode.ForRead) is not Autodesk.AutoCAD.DatabaseServices.Polyline xpl) continue;
                    var xr = s.Raw.Pipes.FirstOrDefault(q => "P" + q.Uid == tag[2..]);
                    if (xr == null || xr.Pts.Count < 2) continue;
                    var xs = s.P.ToRaw();
                    int xi = xs.Pipes.FindIndex(q => q.Uid == xr.Uid);
                    if (xi < 0) { xSkip++; continue; }      // 신설 노선 · 나뉜 토막은 여기서 못 고친다(다시 그리면 제자리)
                    var xq = xs.Pipes[xi];
                    // 잇기(노선과 잇기 · Gap)가 끝을 옮겼을 수 있다 — 그 범위까지는 같은 관으로 본다(재검토 1204)
                    double jt = Math.Max(tol, s.P.Options.Gap);
                    if (xq.Kind.Length > 0 || xq.Pts.Count < 2 || RawPipe.DistPublic(xq.Pts[0], xr.Pts[0]) > jt || RawPipe.DistPublic(xq.Pts[^1], xr.Pts[^1]) > jt) { xSkip++; continue; }
                    var xn = new List<P2>();
                    for (int k = 0; k < xpl.NumberOfVertices; k++) { var v = xpl.GetPoint2dAt(k); xn.Add(new P2(v.X, v.Y)); }
                    for (int k = xn.Count - 1; k > 0; k--) if (RawPipe.DistPublic(xn[k], xn[k - 1]) < 1e-6) xn.RemoveAt(k);
                    if (xn.Count < 2) continue;
                    // ★[검토 1204] «옮긴 끝»은 화면에 그린 점(잇기를 거친 s.Raw)과 견준다 — 저장값과 견주면 잇기가 끝을 조금 옮긴 관은 손대지 않은 끝도 «옮김»이 된다.
                    //   안 옮긴 끝은 저장된 자리 그대로(잇기가 옮긴 자리를 저장값으로 굳히지 않음)
                    bool xa = RawPipe.DistPublic(xn[0], xr.Pts[0]) > 1e-6, xb = RawPipe.DistPublic(xn[^1], xr.Pts[^1]) > 1e-6;
                    if (!xa) xn[0] = xq.Pts[0];
                    if (!xb) xn[^1] = xq.Pts[^1];
                    xs.Pipes.RemoveAt(xi);      // 붙일 곳을 찾을 때 저 자신은 뺀다
                    if (s.P.AutoJoin && (xa || xb))
                    {
                        double rj = JoinReach(s);
                        if (xa) { var (hit, at) = AttachEnd(s, xs, xn[0], rj); if (hit) { xn[0] = at; joined++; } }
                        if (xb) { var (hit, at) = AttachEnd(s, xs, xn[^1], rj); if (hit) { xn[^1] = at; joined++; } }
                    }
                    double xgeo = xq.Length;
                    xq.Pts = xn;
                    if (xq.Len is double xl) xq.Len = Math.Max(0.01, xq.Length + (xl - xgeo));
                    xs.Pipes.Insert(Math.Min(xi, xs.Pipes.Count), xq);
                    s.P.TakePipes(xs);
                    if (xa || xb) freeMoved++; else bent++;
                    continue;
                }
                var old = s.LinkPts.GetValueOrDefault(tag);      // ★[중간 점검 1209] 색인(고친 관마다 LinkAt 을 선형으로 훑었다)
                if (old == null || old.Count < 2) continue;
                var np = new List<P2>();
                var lobj = trV.GetObject(lid, OpenMode.ForRead);
                if (lobj is Polyline3d p3) foreach (ObjectId vid in p3) { var v = ((PolylineVertex3d)trV.GetObject(vid, OpenMode.ForRead)).Position; np.Add(new P2(v.X, v.Y)); }
                else if (lobj is Autodesk.AutoCAD.DatabaseServices.Polyline p2) for (int k = 0; k < p2.NumberOfVertices; k++) { var v = p2.GetPoint2dAt(k); np.Add(new P2(v.X, v.Y)); }      // 관 = 평면 폴리선(1204)
                else continue;
                for (int k = np.Count - 1; k > 0; k--) if (RawPipe.DistPublic(np[k], np[k - 1]) < 1e-6) np.RemoveAt(k);
                if (np.Count < 2) continue;
                bool endA = RawPipe.DistPublic(np[0], old[0]) > tol, endB = RawPipe.DistPublic(np[^1], old[^1]) > tol;
                if (endA || endB)
                {
                    // ★[JACK 1204 «허공에 그린 선도 (자동 분할이) 체크되어 있으면 끝점을 이동해서 관로에 놓으면 자동으로 끊기면서 분기되면서 절점이 생겨야»]
                    //   관의 끝점(그립)을 옮긴 것 = 그 끝의 절점을 옮긴 것으로 받는다(아래 절점 옮기기 · 닿은 관 나누기로). 끔이면 전처럼 되돌린다
                    if (s.P.AutoJoin)
                    {
                        if (endA && NodeTagAt(s, old[0], tol) is string ta) moves.Add(new KeyValuePair<string, P2>(ta, np[0]));
                        if (endB && NodeTagAt(s, old[^1], tol) is string tb) moves.Add(new KeyValuePair<string, P2>(tb, np[^1]));
                    }
                    continue;
                }
                var raw = s.P.RawOf(tag[2..]);
                // 저장된 관 하나가 통째로 이 관일 때만(나뉜 토막 · 신설 노선은 여기서 못 고친다)
                if (raw == null || raw.Pts.Count < 2 || RawPipe.DistPublic(raw.Pts[0], old[0]) > tol || RawPipe.DistPublic(raw.Pts[^1], old[^1]) > tol) continue;
                double geo = raw.Length;
                np[0] = raw.Pts[0]; np[^1] = raw.Pts[^1];
                raw.Pts = np;
                if (raw.Kind.Length == 0 && raw.Len is double l) raw.Len = Math.Max(0.01, raw.Length + (l - geo));
                bent++;
            }
            trV.Commit();
        }
        foreach (var (tag, to0) in moves)
        {
            if (!s.NodeAt.TryGetValue(tag, out var na)) continue;
            P2 from = na.At, to = to0;
            if (RawPipe.DistPublic(from, to) < 1e-6) continue;
            if (s.Raw.Pipes.Any(q => q.Source == HydroProject.RouteSource && q.Pts.Count >= 2 && (RawPipe.DistPublic(q.Pts[0], from) <= tol || RawPipe.DistPublic(q.Pts[^1], from) <= tol))) { skipped++; continue; }
            // ★[JACK 1204 자동 분할] 옮긴 자리가 다른 절점에 닿으면 그 절점으로(관망을 만들 때 하나가 됨) · 다른 관 위면 그 관을 끊어 분기
            if (s.P.AutoJoin)
            {
                double rj = JoinReach(s);
                P2? hitNode = null;
                foreach (var (t2, v2) in s.NodeAt) if (t2 != tag && RawPipe.DistPublic(v2.At, to) <= rj) { hitNode = v2.At; break; }
                if (hitNode is P2 hn) { to = hn; joined++; }
                else
                {
                    var stored = s.P.ToRaw();
                    int bi = -1; P2 bq = to; double bd = rj;
                    for (int i = 0; i < stored.Pipes.Count; i++)
                    {
                        var q = stored.Pipes[i];
                        if (q.Pts.Count < 2 || q.Kind.Length > 0) continue;                                                  // 밸브 · 펌프는 안 나눔
                        if (RawPipe.DistPublic(q.Pts[0], from) <= tol || RawPipe.DistPublic(q.Pts[^1], from) <= tol) continue;     // 이 절점에 붙은 관은 빼고
                        for (int k = 0; k + 1 < q.Pts.Count; k++)
                        {
                            double vx = q.Pts[k + 1].X - q.Pts[k].X, vy = q.Pts[k + 1].Y - q.Pts[k].Y, l2 = vx * vx + vy * vy;
                            double t = l2 < 1e-12 ? 0 : Math.Clamp(((to.X - q.Pts[k].X) * vx + (to.Y - q.Pts[k].Y) * vy) / l2, 0, 1);
                            var p = new P2(q.Pts[k].X + vx * t, q.Pts[k].Y + vy * t);
                            double d = RawPipe.DistPublic(p, to);
                            if (d <= bd) { bd = d; bi = i; bq = p; }
                        }
                    }
                    if (bi >= 0 && SplitKeep(s, stored, bi, bq)) { s.P.TakePipes(stored); to = bq; joined++; }
                }
            }
            double dx = to.X - from.X, dy = to.Y - from.Y;
            // 같이 옮길 자리: 그 절점 + 그 절점에 붙은 밸브 · 펌프의 반대쪽 절점
            var olds = new List<P2> { from };
            foreach (var q in s.P.Pipes)
            {
                if (q.Kind.Length == 0 || q.Pts.Count < 2) continue;
                if (RawPipe.DistPublic(q.Pts[0], from) <= tol) olds.Add(q.Pts[^1]);
                else if (RawPipe.DistPublic(q.Pts[^1], from) <= tol) olds.Add(q.Pts[0]);
            }
            bool Hit(P2 q) => olds.Any(o => RawPipe.DistPublic(o, q) <= tol);
            foreach (var q in s.P.Pipes)
            {
                if (q.Pts.Count < 2) continue;
                double geo = q.Length;
                bool a = Hit(q.Pts[0]), b = Hit(q.Pts[^1]);
                if (!a && !b) continue;
                if (a) q.Pts[0] = new P2(q.Pts[0].X + dx, q.Pts[0].Y + dy);
                if (b) q.Pts[^1] = new P2(q.Pts[^1].X + dx, q.Pts[^1].Y + dy);
                // 수리 길이를 따로 지닌 관(밸브 곁 · 종단 길이): 그려진 길이와의 차이는 지키고 새 길이를 따라간다
                if (q.Kind.Length == 0 && q.Len is double l) q.Len = Math.Max(0.01, q.Length + (l - geo));
            }
            for (int k = 0; k < s.P.Loose.Count; k++) if (Hit(s.P.Loose[k])) s.P.Loose[k] = new P2(s.P.Loose[k].X + dx, s.P.Loose[k].Y + dy);
            foreach (var src in s.P.Sources) if (Hit(src.At)) src.At = new P2(src.At.X + dx, src.At.Y + dy);
            // 이름은 자리에 매여 있다 → 이름표의 자리도 옮긴다(이름 · 넣은 값이 따라가게)
            foreach (var o in olds) s.P.Book.Move(o, new P2(o.X + dx, o.Y + dy), tol);
            done++;
        }
        HydroOps.Save(doc.Database, s.P);
        EpaAgain(doc, s);
        if (bent > 0) Say($"관 {bent}개의 꺾인 점 고침 — 길이 다시 계산");
        if (freeMoved > 0 && joined == 0) Say($"안 이은 관 {freeMoved}개의 끝 옮김" + (s.P.AutoJoin ? " — 닿은 절점 · 관 없음(객체 스냅으로 관 위에 놓을 것 · 신설 노선 관 위는 노선에서)" : " — 자동 분할 꺼짐(붙이지 않음)"));
        if (xSkip > 0) Say($"안 이은 관 {xSkip}개는 여기서 못 고침(신설 노선 · 나뉜 토막 · 노선에 붙은 끝) — 되돌림");
        if (joined > 0) Say($"닿은 절점 · 관에 {joined}곳 붙임(관은 끊어 분기 · 절점 생김 — 자동 분할)");
        if (done > 0 || skipped > 0) Say((done > 0 ? $"절점 {done}개 옮김 — 붙은 관의 길이 · GL 다시 계산" : "") + (skipped > 0 ? $"{(done > 0 ? " · " : "")}신설 노선의 절점 {skipped}개는 노선에서 옮길 것(되돌림)" : ""));
    });

    // ───────────────────────────────────────────────────────── File 메뉴(EPANET 그대로)
    /// <summary>File › Save · Save As — EPANET 의 프로젝트 파일(.net)로. 처음이거나 as=1 이면 이름을 묻는다.</summary>
    [CommandMethod("DH_PIPE", "DHEPASAVE", CommandFlags.Modal)]
    public void EpaSave() => Run("EPANET Save", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string? path = Arg("path");
        if (path == null && Arg("as") != "1" && s.P.NetPath.Length > 0 && Directory.Exists(Path.GetDirectoryName(s.P.NetPath) ?? "")) path = s.P.NetPath;
        if (path == null)
        {
            var d = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save Project As", Filter = "Network files (*.net)|*.net|Input files (*.inp)|*.inp",
                FileName = s.P.NetPath.Length > 0 ? Path.GetFileName(s.P.NetPath) : Path.GetFileNameWithoutExtension(doc.Name) + ".net",
            };
            if (d.ShowDialog() != true) return;
            path = d.FileName;
        }
        // 이름이 .inp 면 글 꼴로(EPANET 의 Save As 와 같다)
        if (path.EndsWith(".inp", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(path, EpaMode.Inp(doc, s), HydroRunner.InpEncoding());
            Say("저장 — " + Path.GetFileName(path));
            return;
        }
        Say("저장 — " + EpaFiles.Save(doc, s, path));
    });

    /// <summary>File › Open · Import Network — .net · .inp 를 읽어 이 도면의 관망을 그것으로 바꾼다.</summary>
    [CommandMethod("DH_PIPE", "DHEPAOPEN", CommandFlags.Modal)]
    public void EpaOpen() => Run("EPANET Open", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string? path = Arg("path");
        if (path == null)
        {
            bool inp = Arg("inp") == "1";
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = inp ? "Import Network" : "Open a Project",
                Filter = inp ? "Input files (*.inp)|*.inp|All files (*.*)|*.*" : "Network files (*.net)|*.net|Input files (*.inp)|*.inp|All files (*.*)|*.*",
            };
            if (d.ShowDialog() != true) return;
            path = d.FileName;
            if (s.P.Pipes.Count + s.P.Sources.Count > 0 && System.Windows.MessageBox.Show("지금 관망(관 · 절점 · 넣은 값)을 파일의 것으로 바꿈.\n계속?", "Open", System.Windows.MessageBoxButton.OKCancel) != System.Windows.MessageBoxResult.OK) return;
        }
        List<string> notes;
        try { notes = EpaFiles.Open(doc, s, path); }
        catch (System.Exception ex) { Say("못 읽음 — " + ex.Message); return; }
        if (!PipeLog.Headless) { EpaMode.ReloadBrowser(); try { doc.SendStringToExecute("'_.ZOOM _E ", true, false, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        Say($"열기 — {Path.GetFileName(path)} · 절점 {s.Built!.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count}" + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : ""));
        // ★[JACK 1203 «아예 처음부터 좌표계를 지정하는 순서»] 자료의 좌표계가 도면과 다르거나 도면에 좌표계가 없으면 좌표계 창을 먼저 띄운다
        if (!PipeLog.Headless && Arg("path") == null && (HydroOps.DrawingEpsg(doc.Database) == 0 || (s.P.Epsg != 0 && s.P.Epsg != HydroOps.DrawingEpsg(doc.Database)))) EpaMode.Send("DHEPAGL");
    });

    /// <summary>File › New — 이 도면의 관망을 비운다(신설 노선은 도면의 노선이라 그대로).</summary>
    [CommandMethod("DH_PIPE", "DHEPANEW", CommandFlags.Modal)]
    public void EpaNew() => Run("EPANET New", doc =>
    {
        if (Epa(doc) is not { } s) return;
        if (Arg("yes") != "1" && s.P.Pipes.Count + s.P.Sources.Count > 0
            && System.Windows.MessageBox.Show("이 도면의 관망(관 · 절점 · 넣은 값)을 모두 비움.\n계속?", "New", System.Windows.MessageBoxButton.OKCancel) != System.Windows.MessageBoxResult.OK) return;
        EpaFiles.Clear(s);
        HydroOps.ClearField(doc.Database);
        HydroOps.Save(doc.Database, s.P);
        EpaAgain(doc, s);
        Say("새 관망 — 비움");
        // ★[JACK 1203 «새 파일 누르면 관망해석 작성기가 뜨게»] 비운 뒤 바로 작성기(자료 불러오기부터)
        if (!PipeLog.Headless && Arg("yes") != "1") EpaMode.Send("DHEPAPREP");
    });

    /// <summary>
    /// 좌표계 — ① 도면 좌표계(기준) ② 불러온 자료의 좌표계(다르면 도면 좌표계로 바꿔 넣기). 리본 «좌표계» · 자료를 처음 불러올 때 · 좌표계 없는 도면에서 처음 켤 때.
    /// 인자(시험 · 다른 명령): draw=EPSG · data=EPSG · convert=1.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPAGL", CommandFlags.Modal)]
    public void EpaGl() => Run("EPANET 좌표계", doc =>
    {
        if (Epa(doc) is not { } s) return;
        CsDialog(doc, s);
    });

    /// <summary>
    /// ★[JACK 1203 «모드 누르자마자 바로 뜨게 하지 말고 불러오기나 작성 누르면 뜨게»] 좌표계가 없는 도면에서 불러오기 · 그리기를 처음 시작할 때 좌표계부터(한 번만).
    /// </summary>
    private static void CsFirst(Autodesk.AutoCAD.ApplicationServices.Document doc, EpaMode.State s)
    {
        if (PipeLog.Headless || s.P.CsAsked || HydroOps.DrawingEpsg(doc.Database) != 0) return;
        CsDialog(doc, s);
    }

    private static void CsDialog(Autodesk.AutoCAD.ApplicationServices.Document doc, EpaMode.State s)
    {
        var db = doc.Database;
        // 높이를 아는 절점 = 표고를 넣어 둔 절점(파일에서 온 것 · 직접 넣은 것) — 자동 판정의 단서
        var known = new List<(P2 At, double Z)>();
        if (s.Built != null)
            foreach (var n in s.Built.Net.Nodes)
                if (s.P.Edits.Nodes.TryGetValue(n.Id, out var e) && e.Elev is double z && Math.Abs(z) > 0.5) known.Add((new P2(n.X, n.Y), z));
        bool hasData = s.P.Pipes.Count + s.P.Sources.Count + s.P.Loose.Count > 0;
        EpaGlWindow.Result? r;
        if (Arg("draw") != null || Arg("data") != null)
            r = new EpaGlWindow.Result { DrawingEpsg = int.TryParse(Arg("draw"), out int a) ? a : 0, DataEpsg = int.TryParse(Arg("data"), out int b) ? b : 0, Convert = Arg("convert") == "1" };
        else { EpaMode.FitSymbols(doc, s); r = EpaGlWindow.ShowIt(db, s.P, known, hasData); }      // 창 뒤로 보이는 기호가 거대하지 않게
        s.P.CsAsked = true;
        if (r == null) { HydroOps.Save(db, s.P); return; }
        var notes = new List<string>();
        int before = HydroOps.EpsgFor(db, s.P, out _);      // ★[검토 1203 높음] 도면 좌표계를 바꾸기 전의 원점 — 바뀌면 받아 둔 등고선을 버린다
        // ① 도면 좌표계
        if (r.DrawingEpsg != 0)
        {
            string code = HydroOps.CsCodeOf(r.DrawingEpsg);
            try { Autodesk.Gis.Map.CoordinateSystem.AcMapCoordsysCore.SetCoordinateSystem(code, db); notes.Add("도면 좌표계 = " + code); }
            catch (System.Exception ex) { notes.Add("도면 좌표계 지정 실패 — " + ex.Message); }
        }
        int drawEpsg = HydroOps.DrawingEpsg(db);
        // ② 자료의 좌표계 — 다르면 도면 좌표계로 바꿔 넣는다(고른 경우)
        if (r.DataEpsg != 0 && r.Convert && drawEpsg != 0)
        {
            string err = HydroOps.Reproject(db, s.P, r.DataEpsg, drawEpsg);
            if (err.Length > 0) { notes.Add("자료를 도면 좌표계로 못 바꿈 — " + err); HydroOps.SetEpsg(db, s.P, r.DataEpsg); }
            else
            {
                HydroOps.ClearField(db);
                notes.Add($"자료를 {HydroOps.EpsgName(r.DataEpsg)} → {HydroOps.EpsgName(drawEpsg)} 로 바꿔 넣음");
                if (!PipeLog.Headless) try { doc.SendStringToExecute("'_.ZOOM _E ", true, false, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        }
        else HydroOps.SetEpsg(db, s.P, r.DataEpsg);
        if (HydroOps.EpsgFor(db, s.P, out _) != before) HydroOps.ClearField(db);
        HydroOps.Save(db, s.P);
        EpaAgain(doc, s);
        int now = HydroOps.EpsgFor(db, s.P, out string note);
        Say("좌표계 — " + (notes.Count > 0 ? string.Join(" · ", notes) + " · " : "") + $"지반고는 {HydroOps.EpsgName(now)}({note})로 읽음"
            + (s.P.Epsg != 0 && s.P.Epsg != drawEpsg ? " · 자료가 도면 좌표계와 달라 위성지도와는 어긋남" : ""));
    }

    /// <summary>이름(ID) 고치기 — EPANET 처럼 속성 창의 ID 칸에서. 넣은 값(수요 · 표고 …)은 새 이름으로 따라간다.</summary>
    [CommandMethod("DH_PIPE", "DHEPARENAME", CommandFlags.Modal)]
    public void EpaRename() => Run("EPANET ID", doc =>
    {
        if (Epa(doc) is not { } s || s.Built == null) return;
        string tag = Arg("tag") ?? "", to = (Arg("to") ?? "").Trim();
        if (tag.Length < 3) return;
        string old = tag[2..];
        bool node = tag.StartsWith("N:", StringComparison.Ordinal);
        if (to == old) return;
        if (!HydroNames.Valid(to)) { Say("ID — 영문 · 숫자 · _ · - 로 31자 안"); EpaMode.ReloadBrowser(); return; }
        bool taken = node ? s.Built.Net.Nodes.Any(n => n.Id == to) || s.LooseIds.ContainsKey(to) : s.Built.Net.Pipes.Any(p => p.Id == to);
        if (taken) { Say($"ID «{to}» 는 이미 있음"); EpaMode.ReloadBrowser(); return; }
        s.P.Names.Set(s.P.Names.InnerOf(old, node), to);
        if (node) { if (s.P.Edits.Nodes.Remove(old, out var ne)) s.P.Edits.Nodes[to] = ne; }
        else if (s.P.Edits.Pipes.Remove(old, out var pe)) s.P.Edits.Pipes[to] = pe;
        HydroOps.Save(doc.Database, s.P);
        EpaAgain(doc, s);
        if (!PipeLog.Headless) { EpaMode.SelectInBrowser((node ? "N:" : "L:") + to); EpaProps.Update((node ? "N:" : "L:") + to); }
        Say($"ID {old} → {to}");
    });

    [CommandMethod("DH_PIPE", "DHEPADEL", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void EpaDelete() => DeleteBody();

    /// <summary>
    /// ★[JACK 1205 «캐드에서 엔터나 스페이스하면 이어서 되는데 그게 안 돼»] 캐드 ERASE 뒤 저절로 부르는 지우기 — 되풀이 기록에 안 남김(Enter = 앞의 ERASE 그대로).
    /// 사람이 누르는 [Delete](DHEPADEL)는 기록에 남긴다(검토 1205 낮음).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADELAUTO", CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.NoHistory)]
    public void EpaDeleteAuto() => DeleteBody();

    /// <summary>
    /// ★[1206 자가 시험 중 죽음] 두 명령(DHEPADEL · DHEPADELAUTO)의 몸통 — 부른 명령 함수의 이름을 Run 에 넘겨 그 명령에 붙인 값(PipeArgs)을 찾게.
    /// 전: Run 이 «DeleteBody» 로 명령 이름을 못 찾아 화면 없는 시험(명령 함수를 곧바로 부름 — 도는 명령 = DHPIPESELFTEST)이 값을 못 받고
    /// «지울 관망 객체 고르기»를 물어 스크립트의 다음 줄을 먹고 accoreconsole 이 죽었다(CER 오류 창).
    /// </summary>
    private void DeleteBody([System.Runtime.CompilerServices.CallerMemberName] string member = "") => Run("EPANET Delete", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var tags = new List<string>();
        if (Arg("tag") is string one) tags.Add(one);
        else if (Arg("tags") is string many) tags.AddRange(many.Split((char)31).Where(t => t.Length > 2));      // 캐드의 지우기로 지운 것들(EpaMode.OnErased)
        else
        {
            var r = doc.Editor.SelectImplied();
            if (r.Status != PromptStatus.OK) r = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n지울 관망 객체 고르기: " });
            if (r.Status != PromptStatus.OK) return;
            using var tr = doc.Database.TransactionManager.StartTransaction();
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                using var xd = ent.GetXDataForApplication(EpaMode.IdApp);
                if (xd == null) continue;
                foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t) tags.Add(t);
            }
            tr.Commit();
        }
        // Preferences › Confirm Deletions
        if (s.P.Prefs.ConfirmDelete && !PipeLog.Headless && Arg("yes") != "1" && tags.Count > 0
            && System.Windows.MessageBox.Show(tags.Distinct().Count() == 1 ? "Delete selected object?" : $"Delete {tags.Distinct().Count()} selected objects?", "Confirm", System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes) return;
        int done = 0;
        var notes = new List<string>();
        // ★[검토 1203 높음] 글(«B:순번») · 해석에서 빠진 관(«X:P번호»)은 따로 — 예전에는 «B:3»이 관 «3»을 지웠다
        foreach (int li in tags.Distinct().Where(t => t.StartsWith("B:", StringComparison.Ordinal)).Select(t => int.TryParse(t[2..], out int v) ? v : -1).Where(v => v >= 0).OrderByDescending(v => v))
            if (li < s.P.Labels.Count) { s.P.Labels.RemoveAt(li); done++; }
        foreach (string xt in tags.Distinct().Where(t => t.StartsWith("X:P", StringComparison.Ordinal)))
            if (s.P.Pipes.RemoveAll(q => q.Uid == xt[3..]) > 0) done++;
        // 이번에 지울 선의 안쪽 이름 — 닫힌 고리 관의 두 반쪽(«P번호» · «P번호_r»)이 함께 오면 통째로 지운다(5차 검토 — 앞 반쪽을 먼저 빼면 뒤 반쪽이 거절돼 남았다)
        var delInner = tags.Distinct().Where(t => t.StartsWith("L:", StringComparison.Ordinal)).Select(t => s.P.Names.InnerOf(t[2..], false)).ToHashSet(StringComparer.Ordinal);
        foreach (string tag in tags.Distinct().Where(t => t.StartsWith("N:", StringComparison.Ordinal) || t.StartsWith("L:", StringComparison.Ordinal)))
        {
            string id = tag[2..];
            if (tag.StartsWith("N:", StringComparison.Ordinal))
            {
                var node = s.Built?.Net.Node(id);
                if (node == null && s.LooseIds.TryGetValue(id, out var lq)) { s.P.Loose.RemoveAll(q => RawPipe.DistPublic(q, lq) <= s.P.Options.Tol); if (s.LooseRes.TryGetValue(id, out var fr)) s.P.Sources.Remove(fr); s.P.Edits.Nodes.Remove(id); done++; }
                else if (node?.Kind == HydroNodeKind.Reservoir)
                {
                    var src = s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, new P2(node.X, node.Y))).FirstOrDefault();
                    if (src != null) { s.P.Sources.Remove(src); done++; }
                }
                else notes.Add($"{id}: 관이 붙은 절점 — 붙은 관을 먼저 지움");
                continue;
            }
            // 관: 보이는 이름 → 안쪽 이름(«P» + 고유 번호 · 나뉜 토막은 «_» 앞이 저장된 관의 번호) → 저장된 관
            string inner = s.P.Names.InnerOf(id, false);
            string uid = inner.StartsWith('P') ? inner[1..] : inner;
            var raw = s.Raw.Pipes.FirstOrDefault(q => q.Uid == uid);
            if (raw != null && raw.Source == HydroProject.RouteSource) { notes.Add($"{id}: 신설 노선의 관 — 평면도에서 노선을 고침"); continue; }
            var rootPipe = s.P.RawOf(id);
            // ★[4차 검토 1205 보통] 닫힌 고리 관은 해석에서 둘(«P번호» · «P번호_r»)로 보인다 — 한쪽을 지우면 그 반쪽만 빼고 남은 반쪽을 저장된 관으로
            //   (전: «P번호»를 지우면 고리 전체가 지워지고 설계 평면선까지 지울 것으로 적힘 · «_r»은 «노선과 닿아 나뉜 토막»이라는 틀린 안내로 거절)
            bool bothHalves = rootPipe != null && delInner.Contains("P" + rootPipe.Uid) && delInner.Contains("P" + rootPipe.Uid + "_r");
            if (bothHalves && uid == rootPipe!.Uid + "_r") continue;      // 앞 반쪽(«P번호»)이 고리 전체를 지운다
            if (rootPipe != null && !bothHalves && NetRepair.RingCut(rootPipe, s.P.Options.Tol) > 0 && (uid == rootPipe.Uid || uid == rootPipe.Uid + "_r"))
            {
                var head = s.Raw.Pipes.FirstOrDefault(q => q.Uid == rootPipe.Uid);
                var tailR = s.Raw.Pipes.FirstOrDefault(q => q.Uid == rootPipe.Uid + "_r");
                if (head != null && tailR != null && Math.Abs(head.Length + tailR.Length - rootPipe.Length) <= s.P.Options.Tol)
                {
                    string hIn = "P" + rootPipe.Uid, tIn = hIn + "_r";
                    bool dropHead = uid == rootPipe.Uid;
                    string keepOut = s.P.Names.Of(dropHead ? tIn : hIn);
                    var keepHalf = dropHead ? tailR : head;
                    rootPipe.Pts = new List<P2>(keepHalf.Pts);
                    rootPipe.Len = keepHalf.Len; rootPipe.ZFrom = keepHalf.ZFrom; rootPipe.ZTo = keepHalf.ZTo;      // 해석 길이 · 양 끝 표고도 그 반쪽 것(5차 검토 낮음)
                    s.P.Edits.Pipes.Remove(id);
                    if (dropHead)
                    {
                        // 남은 뒤 반쪽이 이제 «P번호» — 보이는 이름 · 넣은 값을 그대로 옮긴다
                        s.P.Names.Forget(hIn);
                        if (s.P.Names.Map.TryGetValue(tIn, out string? tv)) { s.P.Names.Forget(tIn); s.P.Names.Set(hIn, tv); }
                        string nowOut = s.P.Names.Of(hIn);
                        if (nowOut != keepOut && s.P.Edits.Pipes.Remove(keepOut, out var ed)) s.P.Edits.Pipes[nowOut] = ed;
                    }
                    else s.P.Names.Forget(tIn);
                    done++;
                    continue;
                }
                if (uid != rootPipe.Uid) { notes.Add($"{id}: 고리 관의 반쪽인데 노선과 닿아 더 나뉨 — 통째로는 못 지움(원래 관을 고를 것)"); continue; }
            }
            if (rootPipe != null && rootPipe.Uid != uid) { notes.Add($"{id}: 신설 노선과 닿아 나뉜 토막 — 통째로는 못 지움(노선을 옮기거나 원래 관을 고를 것)"); continue; }
            if (rootPipe != null)
            {
                s.P.Pipes.Remove(rootPipe); s.P.Edits.Pipes.Remove(id); s.P.Names.Forget(inner); done++;
                if (bothHalves) { string tIn = "P" + rootPipe.Uid + "_r"; s.P.Edits.Pipes.Remove(s.P.Names.Of(tIn)); s.P.Names.Forget(tIn); }      // 고리 뒤 반쪽의 이름 · 넣은 값도(6차 검토 — 새 관이 옛 값을 물려받지 않게)
                // ★[JACK 1204 «EPANET 에서 삭제한 걸 설계에 반영»] 이 관이 설계 평면선에서 왔고 그 평면선의 토막이 더 없으면 → 그 평면선도 지울 것으로 적는다(DesignLink)
                if (rootPipe.Source.StartsWith("DWG:", StringComparison.Ordinal) && !s.P.Pipes.Any(q => q.Source == rootPipe.Source) && !s.P.DesignErase.Contains(rootPipe.Source))
                    s.P.DesignErase.Add(rootPipe.Source);
            }
        }
        if (done > 0) EpaAgain(doc, s);
        Say((done > 0 ? $"{done}개 지움" : "지운 것 없음") + (notes.Count > 0 ? " · " + string.Join(" · ", notes.Take(3)) : ""));
    }, member);
}
