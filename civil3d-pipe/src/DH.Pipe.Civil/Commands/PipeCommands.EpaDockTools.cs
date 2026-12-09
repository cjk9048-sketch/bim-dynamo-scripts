using System.Globalization;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: ★[JACK 1206 «EPANET과 캐드 연동사이에서 할수있는 기능들을 여기 도킹팝업창에 버튼으로»] EPANET 도킹 칸의 단추들
//   해석 돌리기 · 결과 그리기(시각) · 범례 · 기준 · 수리계산서 · 관 위에 넣기 · 방향 뒤집기 · 찾기 · 표고 · 수요 · 점검 · 위성지도 · INP 저장.
//   EPANET 모드(DHEPA…)의 명령은 그 모드의 자료를 메모리에 쥐고 돌아 도킹 연동에서는 못 쓴다 → 도킹 연동의 길(EpaDockLink · 저장된 관 자료)로 새로 만든 것.
public sealed partial class PipeCommands
{
    /// <summary>도킹 칸 명령 감싸기 — «못 함 — 까닭»도 칸의 띠 · 마지막 알림에(단추로 보낸 명령은 명령 줄을 안 볼 수 있음). 알림 · 기록은 Run 이 그대로.</summary>
    private static void DockRun(string name, Action<Document> body, [System.Runtime.CompilerServices.CallerMemberName] string member = "") => Run(name, doc =>
    {
        try { body(doc); }
        catch (InvalidOperationException ex) { EpaDockTools.Refused(ex.Message); throw; }
    }, member);      // ★[1206 자가 시험 죽음과 같은 꼴] 명령 함수 이름을 넘겨야 PipeArgs 가 그 명령의 값을 찾음

    private static void DockNoMode(Document doc)
    {
        if (EpaMode.Of(doc) != null) throw new InvalidOperationException("EPANET 모드가 켜져 있음 → 모드를 끄고 다시(모드에는 리본의 단추)");
    }

    private static double? DockNum(string key) => double.TryParse(Arg(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    /// <summary>이 도면이 EPANET 과 이어진 도면이고 보낸 관망이 있는가.</summary>
    private static bool DockHere(Document doc) => EpaDockLink.Cur != null && ReferenceEquals(EpaDockLink.Doc, doc);

    private const string DockPulling = "EPANET 에서 고친 것을 받는 중 — 잠시 뒤 다시(지금 보내면 EPANET 에서 고친 것이 덮임)";

    /// <summary>
    /// ★[검토 0.71 A] EPANET 에서 고친 것을 받는 중(EXPORT 가 오는 중 · 받아 두고 아직 안 받음)이면 거절 — 지금 보내면(Prepare) 보낸 표식이 바뀌어
    /// 뒤이어 받는 EPANET 고침이 «다른 파일»로 버려진다(조용히 사라짐). 받기는 캐드가 한가할 때 곧 된다(DHEPADOCKPULL).
    /// doc 을 주면 그 도면을 연동 중일 때만 본다(EPANET 에 안 보내는 명령은 막지 않음). 명령이 도면을 고치기 전에 부른다.
    /// </summary>
    private static void DockNotPulling(Document? doc = null)
    {
        if (doc != null && !(EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc))) return;
        if (EpaDockLink.AddOnMustWait()) throw new InvalidOperationException(DockPulling);
    }

    /// <summary>관 자료를 고친 뒤 — 연동 중(이 도면)이면 곧바로 다시 보내고(골격만) · 아니면 [다시 보내기] 뒤에 들어간다고 알린다. 돌려줌 = 덧붙일 글.</summary>
    private static string DockResend(Document doc)
    {
        if (EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc))
        {
            // ★[검토 0.71 A] 그사이(작성기 창을 연 동안 등) EPANET 고침이 오는 중이면 지금 안 보내고 받은 뒤로(한가할 때 받기가 먼저 · 그다음 다시 보내기)
            if (EpaDockLink.AddOnMustWait()) { EpaDockLink.SendLater(); return "EPANET 에서 고친 것을 받은 뒤 EPANET 에 적용"; }
            EpaDockLink.TakeNewLines(doc);      // 그사이 관망 레이어에 그린 새 선도 함께(DHEPADOCKSYNC 와 같이)
            string path = EpaDockLink.Prepare(doc, out _, live: true);
            if (!PipeLog.Headless) EpaDock.Reload(path);
            return "EPANET 에 바로 적용";
        }
        return DockHere(doc) ? "EPANET 에는 [다시 보내기] 뒤에 들어감" : "";
    }

    private static double DockViewSize()
    {
        try { return Math.Max(1, Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture)); } catch { return 100; }
    }

    /// <summary>
    /// [해석 돌리기] — 캐드에서 EPANET 해석(Run)을 돌려 결과를 받는다(받으면 DHEPADOCKAPPLY 가 도면에 색 · 글).
    ///  · 이 도면의 EPANET 이 떠 있고 도면이 그대로면: 다시 보내지 않고 Run 만(EPANET 에서 고친 값을 안 덮음 — 결과와 함께 받음)
    ///  · 아니면(꺼짐 · 다른 도면 · 연동 중 도면이 바뀜): 지금 도면으로 보내고(골격) 열거나 다시 읽혀 Run
    ///  · EPANET 프로그램이 없으면(설치에 없음 · 화면 없는 시험 · engine=1): 같은 엔진(EPANET 2.2 툴킷 · 해석 도우미)으로 보낸 INP 를 그대로 풀어 바로 반영
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKRUN", CommandFlags.Modal)]
    public void EpaDockRun() => DockRun("해석 돌리기", doc =>
    {
        DockNoMode(doc);
        bool here = DockHere(doc);
        bool noExe = !File.Exists(EpaDock.ExePath());
        bool engine = PipeLog.Headless || noExe || Arg("engine") == "1";
        // ★[JACK 1206] 관망 레이어가 아닌 새 선도(닿았으면 받음) — ★[검토 1206 H2] 먼저 닿음을 봄(안 닿아 기다리는 선 때문에 해석마다 다시 보내지 않게)
        if (here && EpaDockLink.Linked && EpaDockLink.MaybePending) EpaDockLink.TakeTouching(doc.Database);
        bool behind = here && EpaDockLink.Linked && (EpaDockLink.Dirty || EpaDockLink.PendingNew > 0);
        if (!engine && here && !behind && EpaDock.RunNow())
        {
            EpaDockTools.Tell("EPANET 에서 해석 중 — 결과가 오면 도면에 색 · 글(EPANET 에서 고친 값도 함께 받음)");
            return;
        }
        bool live = EpaDockLink.Linked && (here || EpaDockLink.Doc == null);
        DockNotPulling();      // ★[검토 0.71 A] 보내기(Prepare) 앞 — EPANET 에서 고친 것을 받는 중이면 덮지 않게(받은 뒤 다시)
        // ★[검토 0.71 K] 다른 도면과 이어져 있었으면 EPANET(과 연동)이 이 도면으로 옮겨감 — 알림에 적는다
        string moved = EpaDockLink.Doc is { } was && !ReferenceEquals(was, doc)
            ? $" · EPANET 을 이 도면으로 옮김(앞 도면 «{Path.GetFileName(was.Name)}»{(EpaDockLink.Linked ? " · 연동도 이 도면으로" : "")})" : "";
        if (behind) EpaDockLink.TakeNewLines(doc);
        string path = EpaDockLink.Prepare(doc, out string summary, live: live);
        var cur = EpaDockLink.Cur!;
        if (cur.Links.Count == 0) throw new InvalidOperationException("관 없음 → 관부터(관망 레이어에 그리기 · [수요 넣기] 작성기에서 고르기)");
        if (!engine)
        {
            EpaDock.OpenRun(path);
            EpaDockTools.Tell($"보내고 EPANET 에서 해석 — {summary} · 결과가 오면 도면에" + moved);
            return;
        }
        string inpText = File.ReadAllText(path, HydroRunner.InpEncoding());
        string outPath = EpaDockTools.RunEngine(inpText, Path.Combine(EpaDockLink.WorkDir(doc), "엔진해석"));
        if (!PipeLog.Headless && EpaDock.Alive) EpaDock.Reload(path);      // 떠 있는 EPANET 도 같은 관망으로(engine=1)
        EpaDock.PutRun(new EpaDock.Run(cur.Token, inpText, outPath));
        string note = EpaDockLink.ApplyPending(doc);
        EpaDockTools.AfterApply(doc);
        EpaDockTools.Tell((noExe ? "EPANET 프로그램 없음 → 같은 엔진(EPANET 2.2)으로 해석 · " : "엔진으로 해석 · ") + note + $" · 넘는 곳 {EpaDockTools.Over.Count}" + moved);
        if (!PipeLog.Headless) try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    });

    /// <summary>
    /// [결과 색 · 글 그리기] · [시간 고르기] — 받은 결과를 그 시각(period · -1 = 가장 나쁜 값 · 없으면 지금 시각)으로 다시 판정해 그린다.
    /// 그린 시각은 EPANET 에도(TIME k · CAPS 에 TIME 이 있을 때). EPANET 에서 고른 시각은 DHEPADOCKTIME 이 그린다(다시 안 보냄 — 메아리 막기).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKDRAW", CommandFlags.Modal)]
    public void EpaDockDraw() => DockRun("결과 그리기", doc =>
    {
        DockNoMode(doc);
        var run = EpaDockTools.Result(doc) ?? throw new InvalidOperationException(EpaDockTools.NoResult(doc));
        int period = int.TryParse(Arg("period"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) ? Math.Max(-1, k) : EpaDockTools.Shown;
        DockDraw(doc, run, period, fromEpa: false);
    });

    /// <summary>
    /// ★[검토 0.71 B] EPANET 에서 고른 시각을 그린다 — 도킹 창이 TIME 을 받으면 한가할 때 저절로 부른다(사람이 치는 명령 아님).
    /// 되풀이 기록(Enter) · 되돌리기 표시를 안 남기고(연동이 저절로 부르는 명령 — 0.68 규칙) · 화면 다시 그리기(REGEN) · 명령 줄 알림 없이(재생 중 0.3초마다 올 수 있음).
    /// 돌 때 받아 둔 마지막 시각만 그린다(도킹 창은 이 명령을 하나만 보냄 — 그리는 사이 온 시각은 솎아 냄). 명령 감싸기(Run — 종단 라벨 다시 그리기 · 칸 새로)도 안 거침.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKTIME", CommandFlags.Modal | CommandFlags.NoHistory | CommandFlags.NoUndoMarker)]
    public void EpaDockTime()
    {
        var doc = Doc;
        if (doc == null) return;
        try
        {
            int k = EpaDockTools.TimeDue(doc);
            if (k < 0 || EpaMode.Of(doc) != null || EpaDockTools.Result(doc) is not { } run) return;
            DockDraw(doc, run, k, fromEpa: true);
        }
        catch (System.Exception ex) { EpaDockTools.Refused("EPANET 시각 그리기 — " + ex.Message); PipeLog.Line("[EPANET 시각 그리기] 오류 — " + ex); }
    }

    /// <summary>받은 결과를 그 시각으로 다시 판정해 그린다(결과 그림 · 넘는 곳 목록 · 범례). fromEpa = EPANET 에서 고른 시각(다시 안 보냄 · 칸의 띠에만 알림 · REGEN 없음).</summary>
    private static void DockDraw(Document doc, EpaDock.Run run, int period, bool fromEpa)
    {
        var (periods, _, _) = EpaDockTools.Times(run.Out);
        if (period >= periods) period = periods - 1;
        var j = EpaDockTools.Judge(doc, run, period);
        int n = EpaDockLink.DrawResults(doc, j.Net, j.Res, j.Verdicts);
        EpaDockTools.Shown = j.Periods <= 1 ? -1 : period;
        EpaDockTools.MarkShown(doc.Database, run);      // ★[칸 재검토 3차 1 · 4차 1] 같은 명령 안 — U · REDO 가 이 그림을 되돌리면 표시도 돌아가 칸 · EPANET 이 그 결과 · 시각을 따름
        EpaDockTools.SetOver(j);
        if (EpaDockTools.LegendOn(doc)) EpaDockTools.DrawLegend(doc, EpaDockTools.LegendPlace(), j);
        // ★[시각 맞추기 1206] 가장 나쁜 값(-1)은 EPANET 에 없어 안 보냄 · 차례는 EPANET 시각 목록 차례와 같은 수
        EpaDockTools.ShownByEpa = fromEpa;
        bool told = !fromEpa && EpaDockTools.SendTime(EpaDockTools.Shown);
        string say = $"결과 그림 — {j.Time}{(fromEpa ? "(EPANET 에서 고름)" : told ? " · EPANET 도 이 시각" : "")} · 부적합 {j.Verdicts.Count(v => !v.Ok && v.Why != "결과 없음")} · 객체 {n:N0}";
        if (fromEpa) { EpaDockTools.Note(say); return; }
        EpaDockTools.Tell(say);
        if (!PipeLog.Headless) try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>
    /// ★[JACK 1207 «EPANET의 브라우저창의 노드와 링크를 구현해놔 … 해당하는 걸로 맞추면 똑같이 뜨게»] [보기 항목] — 절점(node) · 관(link)의 보기 항목을 이 도면에 저장하고
    /// 결과가 있으면 그 항목의 값으로 다시 색칠한다(범례 구간 = EPANET 처음 값 · 범례를 넣어 뒀으면 함께). 항목 이름은 EPANET 그대로(Pressure · Velocity …).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKVIEW", CommandFlags.Modal)]
    public void EpaDockView() => DockRun("보기 항목", doc =>
    {
        DockNoMode(doc);
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        var (n0, l0) = EpaDockTools.ViewsOf(p);
        string Pick(string? want, string[] list, string now, string what)
        {
            if (want == null) return now;
            string? hit = list.FirstOrDefault(v => string.Equals(v, want, StringComparison.OrdinalIgnoreCase));
            return hit ?? throw new InvalidOperationException($"{what} 보기 항목 «{want}» 없음 — " + string.Join(" · ", list));
        }
        string n = Pick(Arg("node"), EpaDockTools.NodeViews, n0, "절점"), l = Pick(Arg("link"), EpaDockTools.LinkViews, l0, "관");
        p.NodeView = n; p.LinkView = l;
        // ★[중간 점검 1209 독립 검토 L-12] 저장 실패를 삼킨 뒤 «보기 — …» 성공 알림을 냈다(못 읽은 관망 자료 · 쓰기 실패) → 실패면 올린다
        //   (저장 거절 = InvalidOperationException → DockRun 이 칸 띠 · Run 이 명령 줄 · 그 밖의 예외 → Run 이 «원인:»으로 명령 줄 · 기록)
        HydroOps.Save(db, p, rethrow: true);
        EpaDockTools.ViewsSaved(db, n, l);
        if (EpaDockTools.Result(doc) is { } run) { DockDraw(doc, run, EpaDockTools.Shown, fromEpa: false); EpaDockTools.Tell($"보기 — 절점 {n} · 관 {l} · {EpaDockTools.Last}"); }
        else EpaDockTools.Tell($"보기 — 절점 {n} · 관 {l}(결과를 받으면 이 항목으로 색칠)");
    });

    /// <summary>[범례 넣기 · 빼기] — 있으면 뺀다(on=1 이면 다시 그림). 넣을 때는 자리(범례의 왼쪽 위)를 찍는다 · 인자 x · y.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKLEGEND", CommandFlags.Modal)]
    public void EpaDockLegend() => DockRun("범례", doc =>
    {
        DockNoMode(doc);
        if (Arg("on") != "1" && EpaDockTools.ClearLegend(doc.Database) > 0) { EpaDockTools.Tell("범례 뺌"); return; }
        var run = EpaDockTools.Result(doc) ?? throw new InvalidOperationException(EpaDockTools.NoResult(doc));
        P2 at;
        if (DockNum("x") is double x && DockNum("y") is double y) at = new P2(x, y);
        else if (PipeLog.Headless) at = EpaDockTools.DefaultLegendAt();
        else
        {
            var r = doc.Editor.GetPoint("\n[범례] 넣을 자리(범례의 왼쪽 위)를 찍으세요: ");
            if (r.Status != PromptStatus.OK) return;
            var w = r.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            at = new P2(w.X, w.Y);
        }
        var j = EpaDockTools.Judge(doc, run, EpaDockTools.Shown);
        int n = EpaDockTools.DrawLegend(doc, at, j);
        EpaDockTools.Tell($"범례 넣음 — {j.Time} · 객체 {n}");
    });

    /// <summary>
    /// [기준 적용 · 넘는 곳 목록] — 압력 · 유속 기준(minp · maxp · maxv · minv · grad)을 이 도면에 저장하고, 결과가 있으면 다시 판정해 그리고 넘는 곳 목록을 만든다.
    /// 저장한 기준은 다음 EPANET 결과 반영에도 쓴다(EpaDockLink.Apply 가 관 자료의 기준으로 판정).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKCRIT", CommandFlags.Modal)]
    public void EpaDockCrit() => DockRun("수리 기준", doc =>
    {
        DockNoMode(doc);
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        var c = p.Criteria;
        bool changed = false;
        void Set(string key, string name, Action<double> set, double min, double max)
        {
            if (DockNum(key) is not double v) return;
            if (v < min || v > max) throw new InvalidOperationException($"{name} {v} — {min} ~ {max} 사이로");
            set(v); changed = true;
        }
        if (Arg("ask") == "1" && !PipeLog.Headless)      // 도킹(카드가 EPANET 밑에 가림) — 메뉴에서 명령 줄로 묻기
        {
            foreach (var (name, get, set) in new (string, Func<double>, Action<double>)[]
            {
                ("최소 압력(m)", () => c.MinPressure, v => c.MinPressure = v), ("최대 압력(m)", () => c.MaxPressure, v => c.MaxPressure = v),
                ("최대 유속(m/s)", () => c.MaxVelocity, v => c.MaxVelocity = v),
            })
            {
                var r = doc.Editor.GetDouble(new PromptDoubleOptions($"\n[수리 기준] {name} <{get():0.##}>: ") { AllowNone = true, AllowNegative = name.Contains("압력"), AllowZero = name.Contains("압력") });
                if (r.Status == PromptStatus.Cancel) return;
                if (r.Status == PromptStatus.OK && Math.Abs(r.Value - get()) > 1e-9) { set(r.Value); changed = true; }
            }
            if (c.MaxVelocity <= 0) throw new InvalidOperationException("최대 유속은 0 보다 크게");
        }
        Set("minp", "최소 압력", v => c.MinPressure = v, -100, 1000);
        Set("maxp", "최대 압력", v => c.MaxPressure = v, -100, 1000);
        Set("maxv", "최대 유속", v => c.MaxVelocity = v, 0.001, 100);
        Set("minv", "최소 유속", v => c.MinVelocity = v, 0, 100);
        Set("grad", "허용 동수경사", v => c.MaxGradient = v, 0, 100000);
        if (c.MinPressure >= c.MaxPressure) throw new InvalidOperationException($"최소 압력 {c.MinPressure} ≥ 최대 압력 {c.MaxPressure} — 고쳐서 다시");
        if (changed) HydroOps.Save(db, p, rethrow: true);      // ★[중간 점검 1209 독립 검토 L-12] 저장 실패를 삼키고 «기준 저장» 알림을 냈다 → 실패면 올림(DockRun · Run 이 알림)
        EpaDockTools.CritSaved(db, c);
        var run = EpaDockTools.Result(doc);
        if (run == null) { EpaDockTools.Tell($"기준 저장 — {EpaDockTools.CritText(c)} · 결과가 오면 이 기준으로 판정({EpaDockTools.NoResult(doc)})"); return; }
        var j = EpaDockTools.Judge(doc, run, EpaDockTools.Shown);
        EpaDockLink.DrawResults(doc, j.Net, j.Res, j.Verdicts);
        EpaDockTools.MarkShown(doc.Database, run);      // ★[칸 5차 2] 지금 결과로 다시 그림 — 표시도 지금 결과로(앞 결과 그림 위에 [기준 적용] 뒤 U 가 «앞 결과»로 잘못 알리지 않게)
        EpaDockTools.SetOver(j);
        if (EpaDockTools.LegendOn(doc)) EpaDockTools.DrawLegend(doc, EpaDockTools.LegendPlace(), j);
        EpaDockTools.Tell($"기준 {EpaDockTools.CritText(c)} — {EpaDockTools.OverNote}");
        if (!PipeLog.Headless) try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    });

    /// <summary>[수리계산서 엑셀] — 받은 결과(지금 그린 시각)로 요약 · 절점 · 관 · 펌프 · 밸브 시트. 인자 path(없으면 저장 창 · 화면 없는 시험은 작업 폴더).</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKXLSX", CommandFlags.Modal)]
    public void EpaDockXlsx() => DockRun("수리계산서 엑셀", doc =>
    {
        DockNoMode(doc);
        var run = EpaDockTools.Result(doc) ?? throw new InvalidOperationException(EpaDockTools.NoResult(doc));
        var j = EpaDockTools.Judge(doc, run, EpaDockTools.Shown);
        string path = Arg("path") ?? "";
        if (path.Length == 0)
        {
            string dir = EpaDockLink.WorkDir(doc);
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "수리계산서_" + DateTime.Now.ToString("yyMMdd_HHmm", CultureInfo.InvariantCulture) + ".xlsx");
            if (!PipeLog.Headless)
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "수리계산서 엑셀 저장", Filter = "엑셀 (*.xlsx)|*.xlsx", FileName = Path.GetFileName(path), InitialDirectory = dir, AddExtension = true, DefaultExt = ".xlsx" };
                if (DH.Grading.Civil.DhBrand.ShowFileDialog(dlg) != true) return;
                path = dlg.FileName;
            }
        }
        try
        {
            HydroWorkbook.Write(new HydroWorkbook.Input
            {
                Title = "수리계산서", Drawing = Path.GetFileName(doc.Name), Made = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), Time = j.Time,
                Net = j.Net, Res = j.Res, Criteria = j.Criteria, Verdicts = j.Verdicts,
            }, path);
        }
        catch (System.Exception ex)
        {
            // ★[검토 0.71 J] 모든 실패를 «못 함»으로(칸의 띠에) · 까닭마다 안내를 나눔
            string why = ex switch
            {
                UnauthorizedAccessException => "쓸 권한이 없음(읽기 전용 폴더 · 파일) → 다른 폴더에",
                DirectoryNotFoundException => "그 폴더가 없음 → 있는 폴더에",
                PathTooLongException => "경로가 너무 김 → 짧은 폴더에",
                IOException => "다른 프로그램(엑셀)에서 열려 있으면 닫고 다시",
                _ => "엑셀 파일을 만들다 멈춤",
            };
            throw new InvalidOperationException($"엑셀 파일을 못 씀 — {why} — {ex.Message}");
        }
        EpaDockTools.Tell($"수리계산서 엑셀 — {j.Time} · 절점 {j.Net.Junctions.Count:N0} · 관 {j.Net.Pipes.Count:N0} · {path}");
    });

    /// <summary>
    /// [관 위에 절점 · 펌프 · 밸브 넣기] · [절점에 배수지 · 탱크 놓기] — 도면에서 찍은 자리로 EPANET 의 ADDON 과 같은 길(EpaDockLink.AddOn)을 밟는다:
    /// 관을 나누고(설계 평면선도 그 자리에서 자름) · 끊어진 관 길이는 자리 비율로 · 다시 보냄. 연동 중(이 도면)에만. 여러 번 찍기(Enter = 끝).
    /// ★[검토 0.71 R · 의도] 한 번 누른 넣기는 명령 하나 — 여러 번 찍은 것은 U 한 번에 함께 되돌아간다(EPANET 도 되돌린 캐드대로 다시 받음). 단추 풀이에도 적음.
    /// 인자(시험): kind = JUNC · PUMP · VALVE · RES · TANK · x · y(한 번) · gap(받는 거리 · m).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKPUT", CommandFlags.Modal)]
    public void EpaDockPut() => DockRun("캐드에서 관망 고치기", doc =>
    {
        DockNoMode(doc);
        string kind = (Arg("kind") ?? "JUNC").ToUpperInvariant();
        string what = kind switch { "JUNC" => "절점", "PUMP" => "펌프", "VALVE" => "밸브", "RES" => "배수지", "TANK" => "탱크", _ => throw new InvalidOperationException("넣을 것 — JUNC · PUMP · VALVE · RES · TANK") };
        if (!EpaDockLink.Linked || !DockHere(doc)) throw new InvalidOperationException($"{what} 넣기는 [EPANET 연동하기]를 켠 뒤(이 도면) — EPANET 에서 넣는 것(ADDON)과 같은 길");
        DockNotPulling();
        bool node = kind is "RES" or "TANK";
        bool once = DockNum("x") != null && DockNum("y") != null;
        int done = 0;
        while (true)
        {
            P2 at; double gap;
            if (once) { at = new P2(DockNum("x")!.Value, DockNum("y")!.Value); gap = DockNum("gap") ?? 1.0; }
            else
            {
                var r = doc.Editor.GetPoint($"\n[{what}] {(node ? "절점" : "관 위")}을 찍으세요(Enter = 끝): ");
                if (r.Status != PromptStatus.OK) break;
                var w = r.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                at = new P2(w.X, w.Y);
                gap = DockViewSize() * 0.012;      // 화면 10 px 쯤 — 찍은 자리에서 관 · 절점까지 받아 주는 거리(EPANET 이 보내는 벌림과 같은 뜻)
                // ★[검토 0.71 A] 찍는 사이 EPANET 에서 고친 것이 오면 멈춤 — 넣을 때마다 다시 보내므로 받지 않은 고침이 덮인다(명령이 끝나면 한가할 때 받음)
                if (EpaDockLink.AddOnMustWait()) { EpaDockTools.Tell((done > 0 ? $"{what} {done}개 넣음 · " : "") + "멈춤 — " + DockPulling); return; }
            }
            string id = node ? EpaDockTools.NearNode(at, gap) : EpaDockTools.NearLink(at, gap);
            string arg = string.Format(CultureInfo.InvariantCulture, "{0} {1:0.####} {2:0.####} {3:0.####}{4}", kind, at.X, at.Y, gap, id.Length > 0 ? " " + id : "");
            string note = EpaDockLink.AddOn(doc, arg, out bool ok);
            if (ok)
            {
                done++;
                EpaDockLink.TakeNewLines(doc);
                string path = EpaDockLink.Prepare(doc, out _, live: true);
                if (!PipeLog.Headless) EpaDock.Reload(path);
            }
            EpaDockTools.Tell(note + (ok && EpaDockLink.LastCutNote.Length > 0 ? " · " + EpaDockLink.LastCutNote : ""));
            if (once) break;
        }
        if (!once && done > 1) EpaDockTools.Tell($"{what} {done}개 넣음 — EPANET 에 바로 적용");
    });

    /// <summary>
    /// ★[JACK 1206 «관위에 절점넣기가있으면 절점지우기(지워지면 앞뒤관이 연결되어야됨), 밸브, 펌프 지우기도 있어야해(지워지면 생겼던 노드자리는 버텍스로 바뀌고 앞뒤관이 합성되게)»]
    /// [관 위 절점 지우기] · [펌프 · 밸브 지우기] — 도면에서 찍은 절점 · 펌프 · 밸브(기호 블록을 찍어도)를 지우고 앞뒤 관을 하나로(그 자리 = 꺾인 점 · 수리 길이 = 합 · 캐드 선도 하나로).
    /// 연동 중(이 도면)에만 · 여러 번 찍기(Enter = 끝) · 한 명령 = U 한 번(찍은 것 모두). 못 지우는 자리(끝 · 분기 · 배수지 · 탱크 · 펌프 · 밸브가 붙음 …)는 아무것도 안 바꾸고 까닭.
    /// 수요가 있는 절점 · ★[검토 1206 M2] 상태(Open · Closed · CV)가 다른 두 관을 합칠 때는 물어봄(처음 값 = 아니오 · 지우면 수요도 빠짐 · 합친 관 = 앞 관 상태).
    /// 인자(시험): kind = JUNC · SPECIAL · x · y(한 번) · gap(받는 거리 · m) · yes = 1(수요가 있어도 · 상태가 달라도 지움).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKDROP", CommandFlags.Modal)]
    public void EpaDockDrop() => DockRun("캐드에서 관망 고치기", doc =>
    {
        DockNoMode(doc);
        string kind = (Arg("kind") ?? "JUNC").ToUpperInvariant();
        bool junc = kind switch { "JUNC" => true, "SPECIAL" => false, _ => throw new InvalidOperationException("지울 것 — JUNC(관 위 절점) · SPECIAL(펌프 · 밸브)") };
        string what = junc ? "절점" : "펌프 · 밸브";
        if (!EpaDockLink.Linked || !DockHere(doc)) throw new InvalidOperationException($"{what} 지우기는 [EPANET 연동하기]를 켠 뒤(이 도면)");
        DockNotPulling();
        bool once = DockNum("x") != null && DockNum("y") != null;
        int done = 0;
        while (true)
        {
            P2 at; double gap;
            if (once) { at = new P2(DockNum("x")!.Value, DockNum("y")!.Value); gap = DockNum("gap") ?? 1.0; }
            else
            {
                var r = doc.Editor.GetPoint($"\n[{what} 지우기] {(junc ? "관 위 절점" : "펌프 · 밸브(기호)")}을 찍으세요(Enter = 끝): ");
                if (r.Status != PromptStatus.OK) break;
                var w = r.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                at = new P2(w.X, w.Y);
                gap = DockViewSize() * 0.012;      // 화면 10 px 쯤(넣기와 같음)
                if (EpaDockLink.AddOnMustWait()) { EpaDockTools.Tell((done > 0 ? $"{what} {done}개 지움 · " : "") + "멈춤 — " + DockPulling); return; }
            }
            bool ok;
            string note;
            bool allowDemand = Arg("yes") == "1", allowStatus = allowDemand;
            for (int round = 0; ; round++)
            {
                string ask;
                note = junc ? PumpBlocks.DropJunction(doc, at, gap, allowDemand, allowStatus, out ok, out ask) : PumpBlocks.DropSpecial(doc, at, gap, allowStatus, out ok, out ask);
                if (ask.Length == 0 || round >= 2) break;
                // 수요가 있는 절점 · ★[검토 1206 M2] 상태가 다른 두 관 — 물어봄(처음 값 = 아니오 · 화면 없는 시험은 인자 yes 로만 — 칸 단추로 불러도 물음)
                string yn = "N";
                if (!PipeLog.Headless && Arg("yes") == null)
                {
                    var pko = new PromptKeywordOptions($"\n{note} — 지울까요? ") { AllowNone = true };
                    pko.Keywords.Add("Y", "Y", "예(Y)");
                    pko.Keywords.Add("N", "N", "아니오(N)");
                    pko.Keywords.Default = "N";
                    var kr = doc.Editor.GetKeywords(pko);
                    if (kr.Status == PromptStatus.OK) yn = kr.StringResult;
                }
                if (yn != "Y") { note = $"{what} 지우기 안 함 — " + note + (PipeLog.Headless ? "(yes=1 이면 지움)" : ""); ok = false; break; }
                if (ask == "demand") allowDemand = true; else allowStatus = true;
            }
            if (ok)
            {
                done++;
                EpaDockLink.TakeNewLines(doc);
                string path = EpaDockLink.Prepare(doc, out _, live: true);
                if (!PipeLog.Headless) EpaDock.Reload(path);
            }
            EpaDockTools.Tell(note);
            if (once) break;
        }
        if (!once && done > 1) EpaDockTools.Tell($"{what} {done}개 지움 — EPANET 에 바로 적용");
    });

    /// <summary>
    /// [관 방향 뒤집기] — 도면에서 관(설계 평면선 · 결과 그림)을 고르거나 인자 id(EPANET 이름).
    /// 설계 평면선이면 캐드 선의 방향을 뒤집고(모양의 주인은 캐드 — JACK 1205) 관 자료가 그 차례를 따른다 · 불러온 관(SHP)이면 관 자료만 ·
    /// 신설 노선의 관 · 펌프 · 밸브 · 밸브 · 펌프가 든 선은 안 뒤집는다. 연동 중이면 바로 다시 보낸다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKREVERSE", CommandFlags.Modal)]
    public void EpaDockReverse() => DockRun("관 방향 뒤집기", doc =>
    {
        DockNoMode(doc);
        DockNotPulling(doc);      // ★[검토 0.71 A] 연동 중이면 뒤집은 뒤 바로 보내므로 — 받는 중이면 고치기 전에 거절
        var db = doc.Database;
        string id = Arg("id") ?? "", handle = "";
        if (id.Length == 0)
        {
            var peo = new PromptEntityOptions("\n[관 방향 뒤집기] 관(설계 평면선) 또는 도면의 결과 그림을 고르세요: ");
            peo.SetRejectMessage("\n선 · 폴리선만");
            peo.AddAllowedClass(typeof(Curve), false);
            peo.AddAllowedClass(typeof(BlockReference), false);      // ★[JACK 1207] 펌프 · 밸브 기호도
            var r = doc.Editor.GetEntity(peo);
            if (r.Status != PromptStatus.OK) return;
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var ent = (Entity)tr.GetObject(r.ObjectId, OpenMode.ForRead);
            using (var xd = ent.GetXDataForApplication(EpaDockLink.XApp))
                if (xd != null)
                    foreach (TypedValue tv in xd)
                        if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t && t.StartsWith("L:", StringComparison.Ordinal)) id = t[2..];
            // ★[JACK 1207 «펌프나 밸브는 방향도 중요»] 펌프 · 밸브 기호를 고름 → 그 펌프 · 밸브(관 자료의 블록 손잡이로 찾음)
            if (id.Length == 0 && ent is BlockReference)
            {
                var p0 = HydroOps.Load(db, saveSynced: false);
                string bh = ent.Handle.ToString();
                var sq = p0.Pipes.FirstOrDefault(q => q.Kind.Length > 0 && q.Props.TryGetValue(PumpBlocks.Key, out string? kh) && string.Equals(kh, bh, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("펌프 · 밸브 기호가 아님 — 관 · 결과 그림 · 펌프 · 밸브 기호를 고를 것");
                id = p0.Names.Of("P" + sq.Uid);
            }
            if (id.Length == 0) handle = ent.Handle.ToString();
            tr.Commit();
        }
        if (id.Length > 0)
        {
            if (!DockHere(doc)) throw new InvalidOperationException("보낸 관망 없음 → [다시 보내기]부터(또는 도면에서 선을 고르기)");
            var lk = EpaDockLink.Cur!.Links.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"관 {id} 없음 — 보낸 관망에서 못 찾음");
            if (lk.Kind == "Pipe" && lk.Src == HydroProject.RouteSource) throw new InvalidOperationException($"관 {lk.Id} = 신설 노선의 관 — 노선의 방향을 따름(노선을 뒤집을 것)");
            id = lk.Id; handle = lk.Kind == "Pipe" ? lk.Handle : "";
        }
        var p = HydroOps.Load(db, saveSynced: false);
        string done;
        if (handle.Length > 0)
        {
            var group = p.Pipes.Where(q => q.Source == "DWG:" + handle).ToList();
            if (group.Count == 0) throw new InvalidOperationException("관망에 없는 선 — 관망 레이어의 선 · 보낸 관(결과 그림)을 고를 것");
            if (group.Any(q => q.Kind.Length > 0)) throw new InvalidOperationException("밸브 · 펌프가 든 선 — 방향이 밸브 · 펌프에 걸려 여기서 안 뒤집음(EPANET 에서 그 밸브 · 펌프를 지운 뒤)");
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var oid = CivilUtil.FromHandle(db, handle);
                if (oid.IsNull || oid.IsErased || tr.GetObject(oid, OpenMode.ForRead) is not Curve c) throw new InvalidOperationException("그 설계 평면선이 도면에 없음");
                // ★[검토 0.71 Q] 잠긴 레이어면 «못 함»으로(쓰기로 열면 eOnLockedLayer 가 «원인:»으로만 나옴)
                if (tr.GetObject(c.LayerId, OpenMode.ForRead) is LayerTableRecord { IsLocked: true } locked) throw new InvalidOperationException($"설계 평면선의 레이어 «{locked.Name}»가 잠겨 있음 → 잠금을 풀고 다시");
                c.UpgradeOpen();
                try { c.ReverseCurve(); }
                catch (Autodesk.AutoCAD.Runtime.Exception ex) { throw new InvalidOperationException($"이 선({c.GetType().Name})은 방향을 못 뒤집음 — 폴리선으로 바꾼 뒤({ex.ErrorStatus})"); }
                tr.Commit();
            }
            HydroOps.Load(db, saveSynced: true);      // 도면 다시 읽기 — 뒤집힌 점 차례로 관 자료를 고치고 저장(넣은 값의 자리 지문도 따라감)
            done = $"관 방향 뒤집음 — 설계 평면선 {handle}" + (id.Length > 0 ? $"(관 {id})" : "");
        }
        else
        {
            var rp = p.RawOf(id) ?? throw new InvalidOperationException($"관 {id} = 신설 노선의 관 — 노선의 방향을 따름(노선을 뒤집을 것)");
            // ★[JACK 1207] 펌프 · 밸브 = 관 자료의 그 토막을 뒤집음(기호는 다시 보낼 때 그 방향으로 · EPANET 에도 뒤집힌 양 끝이 감)
            if (rp.Kind.Length == 0 && "P" + rp.Uid != p.Names.InnerOf(id, false)) throw new InvalidOperationException($"관 {id} = 분기 자리에서 나뉜 토막 — 토막 하나만은 못 뒤집음");
            rp.Pts.Reverse();
            (rp.ZFrom, rp.ZTo) = (rp.ZTo, rp.ZFrom);
            // ★[중간 점검 1209] 저장 실패를 삼키고 «뒤집음»으로 알린 뒤 다시 보내 EPANET 도 옛 방향으로 돌아갔다 — 실패면 못 함(칸 · 명령 줄에 알림 · 보내지 않음)
            try { HydroOps.Save(db, p, rethrow: true); }
            catch (System.Exception ex) { throw new InvalidOperationException($"관 자료 저장 실패 — 방향을 안 뒤집음({ex.Message})", ex); }
            done = rp.Kind.Length > 0 ? $"{(rp.Kind == "Pump" ? "펌프" : "밸브")} {id} 방향 뒤집음" : $"관 {id} 방향 뒤집음(불러온 관 — 관 자료)";
        }
        string tail = DockResend(doc);
        EpaDockTools.Tell(done + (tail.Length > 0 ? " · " + tail : ""));
    });

    /// <summary>
    /// [이름으로 찾기] · 목록 줄 누르기 — EPANET 이름(id · kind = node · link)이면 그 자리로 도면을 확대하고 도면에서 강조 · EPANET 에서도 고른다.
    /// 자리(x · y · r)만 주면 그 자리로. 인자가 없으면 이름을 묻는다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKFIND", CommandFlags.Modal)]
    public void EpaDockFind() => DockRun("이름으로 찾기", doc =>
    {
        string id = Arg("id") ?? "", kind = Arg("kind") ?? "";
        double? x = DockNum("x"), y = DockNum("y");
        if (id.Length == 0 && (x == null || y == null))
        {
            if (PipeLog.Headless) throw new InvalidOperationException("찾을 이름(id) 없음");
            var r = doc.Editor.GetString(new PromptStringOptions("\n[이름으로 찾기] EPANET 이름(ID): ") { AllowSpaces = false });
            if (r.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(r.StringResult)) return;
            id = r.StringResult.Trim();
        }
        P2 at; double rad; string say;
        var hit = id.Length > 0 && DockHere(doc) ? EpaDockTools.Locate(id, kind) : null;
        if (x != null && y != null)      // 목록 줄 — 찾은 자리 그대로(안 닿은 끝 · 짧은 관 …) · 이름이 있으면 EPANET 에서도 고름
        {
            at = new P2(x.Value, y.Value); rad = DockNum("r") ?? 15;
            say = hit is { } h0 ? $"그 자리로 — {(h0.Node ? "절점" : "관")} {h0.Id} ({at.X:0.##}, {at.Y:0.##})" : $"그 자리로 — ({at.X:0.##}, {at.Y:0.##})";
        }
        else if (hit is { } h1) { at = h1.At; rad = h1.R; say = $"찾음 — {(h1.Node ? "절점" : "관")} {h1.Id} ({at.X:0.##}, {at.Y:0.##})"; }
        else if (EpaDockLink.Doc != null && !ReferenceEquals(EpaDockLink.Doc, doc)) throw new InvalidOperationException("EPANET 은 다른 도면과 연동 중 — 그 도면에서 찾기");
        else if (!DockHere(doc)) throw new InvalidOperationException("보낸 관망 없음 → [다시 보내기]부터");
        else throw new InvalidOperationException($"이름 «{id}» 없음 — 보낸 관망(절점 {EpaDockLink.Cur!.Nodes.Count:N0} · 관 {EpaDockLink.Cur.Links.Count:N0})에서 못 찾음");
        if (!PipeLog.Headless)
        {
            if (hit is { } h)
            {
                EpaDockLink.Highlight(h.Node ? "Junction" : "Pipe", h.Id);      // 도면에서 강조(화면 그림)
                EpaDock.Find(h.Node, h.Id);                                       // EPANET 에서도 고름
            }
            try
            {
                if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE"), CultureInfo.InvariantCulture) != 1) say += " · 배치 탭이라 확대 안 함(모형 탭에서 다시)";
                else HydroOps.ZoomTo(doc, at.X, at.Y, rad);
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        EpaDockTools.Tell(say);
    });

    /// <summary>[절점 표고 다시 읽기] — EPANET 에서 넣은 절점 표고를 버리고 지표면(원지반 · 없으면 서버 등고선 — 받아 둔 것도 버림)에서 다시 읽어 보낸다.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKGL", CommandFlags.Modal)]
    public void EpaDockGl() => DockRun("절점 표고 다시 읽기", doc =>
    {
        DockNoMode(doc);
        DockNotPulling(doc);      // ★[검토 0.71 A]
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        int dropped = 0;
        foreach (var (nid, e) in p.Edits.Nodes.ToList())
        {
            if (e.Elev == null) continue;
            e.Elev = null; dropped++;
            if (e.IsEmpty) p.Edits.Nodes.Remove(nid);
        }
        // ★[중간 점검 1209 독립 검토 L-12] 받아 둔 서버 등고선을 먼저 버린 뒤 저장 실패를 삼키고 «다시 읽음» 알림을 냈다(넣은 표고는 그대로인데 등고선만 사라짐)
        //   → 저장이 된 뒤에만 등고선을 버리고 · 실패면 올린다(DockRun · Run 이 알림 — 등고선 · 관 자료 모두 그대로)
        HydroOps.Save(db, p, rethrow: true);
        HydroOps.ClearField(db);
        string note = $"절점 표고를 지표면에서 다시 읽음 — EPANET 에서 넣은 표고 {dropped}개 버림";
        // ★[검토 0.71 C] 다른 단추와 같은 규칙 — 연동 중(이 도면)이면 바로 · 아니면 [다시 보내기] 뒤에(연동을 끈 채 EPANET 에서 고친 것을 다시 열어 지우지 않게)
        string tail = DockResend(doc);
        EpaDockTools.Tell(note + (tail.Length > 0 ? " · " + tail : ""));
    });

    /// <summary>[수요 넣기] — 관망해석 작성기를 «사용량 설정»(수요점 · 계량기) 단계로 연다. 닫은 뒤 연동 중이면 바로 다시 보냄 · [INP 생성]이면 그 길(DHEPADOCK).</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKPREP", CommandFlags.Modal)]
    public void EpaDockPrep() => DockRun("수요 넣기", doc =>
    {
        DockNoMode(doc);
        DockNotPulling(doc);      // ★[검토 0.71 A] 닫은 뒤 바로 보내므로 — 받는 중이면 열기 전에 거절(연 동안 온 것은 DockResend 가 받은 뒤로 미룸)
        if (PipeLog.Headless) { EpaDockTools.Tell("수요 넣기(관망해석 작성기)는 창이라 화면에서만"); return; }
        // ★[JACK 1208] 띄운 채 쓰는 창 — 닫은 뒤의 일은 닫힐 때(도면을 잠근 채). 창이 열린 동안 연동의 받기 · 반영은 미뤄져 있다(EpaDockLink.OnIdle)
        HydroStudio.ShowIt(doc, 3, w =>
        {
            EpaDockTools.CritForget();      // 작성기에서 기준을 바꿨을 수 있음 — 칸의 기준 칸을 다시 읽게
            if (w.After.Length > 0)
            {
                PipeArgs.Set(w.After, w.AfterArgs);
                doc.SendStringToExecute(w.After + " ", true, false, true);
                return;
            }
            try
            {
                string tail = DockResend(doc);
                EpaDockTools.Tell("작성기 닫음" + (tail.Length > 0 ? " — " + tail : ""));
            }
            catch (InvalidOperationException ex) { EpaDockTools.Refused(ex.Message); }
        });
    });

    /// <summary>[관망 점검] — 안 이어진 곳 · 아주 짧은 관(short · 처음 값 1 m) · 겹친 관 … 목록(칸에서 누르면 그 자리로).</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKCHECK", CommandFlags.Modal)]
    public void EpaDockCheck() => DockRun("관망 점검", doc =>
    {
        DockNoMode(doc);
        double shortLen = DockNum("short") is double s && s > 0 ? s : 1.0;
        EpaDockTools.Tell(EpaDockTools.Check(doc, shortLen));
    });

    /// <summary>
    /// [위성지도 켜기 · 끄기] — 깔려 있으면 지우고(DHMAPOFF) · 없으면 관망 범위(+ 여유)에 부지정지의 위성지도 추가(DHMAP)로 깐다(좌표계 · 화질 · 그림 붙이기는 그 명령이).
    /// 받기는 인터넷 · 지도 부품이 있는 화면에서만(화면 없는 시험은 범위까지).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKBACK", CommandFlags.Modal)]
    public void EpaDockBack() => DockRun("위성지도", doc =>
    {
        DockNoMode(doc);
        var db = doc.Database;
        if (GradingLoaded() && HasBasemapSafe(db))
        {
            if (!PipeLog.Headless) doc.SendStringToExecute("DHMAPOFF ", true, false, true);
            EpaDockTools.Tell("위성지도 지움");
            return;
        }
        var box = EpaDockTools.Box(doc) ?? throw new InvalidOperationException("관망 없음 → 관부터(위성지도는 관망 범위에 깖)");
        string range = EpaDockTools.MapRange(box);      // ★[검토 0.71 I] 월드 좌표(«*») — 사용자 좌표를 돌린 도면에서도 관망 범위 그대로
        string size = $"{box.X1 - box.X0:N0} × {box.Y1 - box.Y0:N0} m";
        if (PipeLog.Headless) { EpaDockTools.Tell($"위성지도 — 관망 범위 {size}(받기는 화면에서만)"); return; }
        if (!GradingLoaded()) throw new InvalidOperationException("부지정지 부품 없음 → 설치 확인(위성지도는 부지정지의 위성지도 추가로 깖)");
        EpaDockTools.Tell($"위성지도 — 관망 범위 {size} 받는 중");
        DH.Grading.Civil.BusyPopup.Show("관망 범위로 위성지도 다운로드 중…");
        CommandEventHandler? end = null;
        UnknownCommandEventHandler? unknown = null;
        // ★[검토 0.71 I] 팝업이 남지 않게 — DHMAP 이 끝 · 취소 · 실패하거나, 그런 명령이 없거나(부지정지가 덜 실림), 3분이 지나면 닫음
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        void Off()
        {
            limit.Stop();
            try { doc.CommandEnded -= end; doc.CommandCancelled -= end; doc.CommandFailed -= end; doc.UnknownCommand -= unknown; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { DH.Grading.Civil.BusyPopup.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        end = (_, e) => { if (string.Equals(e.GlobalCommandName, "DHMAP", StringComparison.OrdinalIgnoreCase)) Off(); };
        unknown = (_, e) => { if (string.Equals(e.GlobalCommandName, "DHMAP", StringComparison.OrdinalIgnoreCase)) { Off(); EpaDockTools.Tell("못 함 — 위성지도 명령(DHMAP) 없음 → 부지정지 설치 확인"); } };
        limit.Tick += (_, _) => Off();
        doc.CommandEnded += end; doc.CommandCancelled += end; doc.CommandFailed += end; doc.UnknownCommand += unknown;
        limit.Start();
        try { doc.SendStringToExecute("DHMAP " + range + " ", true, false, true); }
        catch { Off(); throw; }
    });

    /// <summary>[INP 저장] — 도면의 지금 관망을 EPANET 입력 파일로(보내기와 같은 규칙 · 보낸 연동 · 표식 · 관 자료는 그대로). 인자 path(없으면 저장 창 · 화면 없는 시험은 작업 폴더).</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKSAVE", CommandFlags.Modal)]
    public void EpaDockSave() => DockRun("INP 저장", doc =>
    {
        // ★[검토 0.71 L · 재검토 1 · 5] 늘 지금 관 자료에서 다시 만든다 — 보낸 파일을 베끼면 EPANET 에서 값만 받은 뒤(보낸 파일은 그대로 · 받은 값은 관 자료에)
        //   고친 값이 빠졌다. 연동 중인 이 도면은 보내기와 같은 선택값(끊긴 관 · 관 없는 절점까지) · 알림의 수 = 파일에 쓴 관망의 수
        bool linked = EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc);
        var s = EpaDockTools.Build(doc, linked);
        var net = s.Built!.Net;
        if (net.Pipes.Count == 0) throw new InvalidOperationException("관 없음 → 관부터");
        // ★[칸 재검토 3차 3] 설계 평면선 OD 에서 사람이 막 고친(보내기가 아직 안 받은) 칸도 — 이 파일의 관망에만 얹음(관 자료 · OD 기준은 그대로 · 받기는 다음 보내기)
        int odIn = linked ? EpaDockLink.OdPeek(doc, s) : 0;
        string inp = EpaDockTools.InpOf(s);      // 보내기와 한 벌(꺾인 점 · 지도 위 글)
        string from = (linked ? "연동 중 · 보내기와 같은 규칙 — 끊긴 관 · 관 없는 절점까지" : "지금 도면") + (odIn > 0 ? $" · OD 에서 고친 값 {odIn}칸" : "");
        string path = Arg("path") ?? "";
        if (path.Length == 0)
        {
            string dir = EpaDockLink.WorkDir(doc);
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "관망_" + DateTime.Now.ToString("yyMMdd_HHmm", CultureInfo.InvariantCulture) + ".inp");
            if (!PipeLog.Headless)
            {
                var dlg = new Microsoft.Win32.SaveFileDialog { Title = "INP 저장", Filter = "EPANET 입력 (*.inp)|*.inp", FileName = Path.GetFileName(path), InitialDirectory = dir, AddExtension = true, DefaultExt = ".inp" };
                if (DH.Grading.Civil.DhBrand.ShowFileDialog(dlg) != true) return;
                path = dlg.FileName;
            }
        }
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        File.WriteAllText(path, inp, HydroRunner.InpEncoding());      // EPANET 프로그램과 같은 글자표(한글 이름 — Error 252 막기)
        int fatal = net.Validate().Count(i => i.Fatal);
        EpaDockTools.Tell($"INP 저장({from}) — 절점 {net.Nodes.Count:N0} · 관 {net.Pipes.Count:N0}" + (fatal > 0 ? $" · 입력 오류 {fatal}개(EPANET 에서 확인)" : "")
            + (net.UnsentNote() is { Length: > 0 } unsent ? " · " + unsent : "") + $" · {path}");      // ★[1207 P3] 뺀 제어 · 규칙 알림
    });

    /// <summary>
    /// ★[JACK 1206 «도킹팝업에 inp파일부르기기능넣어줘 inp부르면 관망도로 들어오게» · 관망이 있으면 «더하기»(JACK 고름)]
    /// [INP 불러오기] — EPANET 파일(.inp · .net)을 이 도면의 관망에 더한다(EpaInpLoad): 관 = 파일 이름의 새 레이어 폴리선 · 펌프 · 밸브 = 기호 블록 ·
    /// 빈 관망이면 파일의 옵션 · 아니면 지금 옵션(단위를 맞춤) · 이름이 겹치면 새 이름 · 같은 자리 절점 = 이음. 한 명령 = U 한 번 · 불러온 범위로 확대.
    /// 연동 중(이 도면)이면 곧바로 EPANET 에 보냄 · 아니면 [다시 보내기]처럼 보내고 EPANET 을 엶. 인자(시험): path = 파일.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKLOAD", CommandFlags.Modal)]
    public void EpaDockLoad() => DockRun("INP 불러오기", doc =>
    {
        DockNoMode(doc);
        string path = Arg("path") ?? "";
        if (path.Length == 0)
        {
            if (PipeLog.Headless) throw new InvalidOperationException("불러올 파일 — path=");
            string dir = EpaDockLink.WorkDir(doc);
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "INP 불러오기 — 지금 관망에 더함", Filter = "EPANET 파일 (*.inp;*.net)|*.inp;*.net|모든 파일 (*.*)|*.*", InitialDirectory = Directory.Exists(dir) ? dir : "" };
            if (DH.Grading.Civil.DhBrand.ShowFileDialog(dlg) != true) return;
            path = dlg.FileName;
        }
        if (!File.Exists(path)) throw new InvalidOperationException("파일 없음 — " + path);
        DockNotPulling(doc);      // 연동 중 EPANET 고침을 받는 중이면 거절(곧바로 보내면 덮임)
        EpaInpLoad.Result r;
        try { r = EpaInpLoad.Load(doc, path); }
        catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message); }
        ZoomTo(doc, r.Ext);
        string sent;
        if (EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc)) sent = DockResend(doc);      // (받는 중이면 DockResend 가 받은 뒤로 미룸)
        else
        {
            string inp = EpaDockLink.Prepare(doc, out string summary);
            if (!PipeLog.Headless) EpaDock.Open(inp);
            sent = "EPANET 으로 보냄(" + summary + ")";
        }
        EpaDockTools.Tell($"INP 불러오기 — {Path.GetFileName(path)} → 레이어 «{r.Layer}» · 관 {r.Pipes:N0} · 펌프 · 밸브 {r.Specials} · 절점 {r.Nodes:N0} · 배수지 · 탱크 {r.Sources}"
            + (r.Empty ? " · 빈 관망 — 파일의 옵션" : " · 지금 관망에 더함") + (r.Notes.Count > 0 ? " · " + string.Join(" · ", r.Notes) : "") + (sent.Length > 0 ? " · " + sent : ""));
    });
}
