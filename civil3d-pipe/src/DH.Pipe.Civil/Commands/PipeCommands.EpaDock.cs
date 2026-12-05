using Autodesk.AutoCAD.Runtime;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 도킹 창의 원본 EPANET 과 연동(JACK 1204 — 골격화는 캐드 · 해석은 도킹 EPANET · 화면 둘로 나눠 연동)
public sealed partial class PipeCommands
{
    /// <summary>
    /// 지금 관망 자료(신설관 수리검토 작성기에서 고른 관 · 설계 평면선)로 INP 를 만들어 도킹 창의 원본 EPANET 으로 연다.
    /// 작성기의 [INP 생성] · 도킹 창의 [다시 보내기]가 부른다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCK", CommandFlags.Modal)]
    public void EpaDockSend() => Run("EPANET 보내기", doc =>
    {
        string path = EpaDockLink.Prepare(doc, out string summary);
        Say($"INP 생성 — {summary}\n  {path}");
        if (PipeLog.Headless) return;
        EpaDock.Open(path);
        EpaDock.Status($"보냄 — {summary} · EPANET 에서 Run 하면 결과가 도면에");
    });

    /// <summary>
    /// 받아 둔 EPANET 해석(Run)을 도면에 반영한다 — 고친 값은 자료로 · 수압 · 유속 · 판정은 도면에. 도킹 창이 해석을 받으면 한가할 때 저절로 부른다
    /// (★검토 1204: 명령 밖에서 바꾸면 앞 · 뒤 명령의 되돌리기에 섞인다 → 명령 하나로).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKAPPLY", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockApply() => Run("EPANET 결과 반영", doc =>
    {
        string note = EpaDockLink.ApplyPending(doc);
        if (note.Length == 0) return;
        Say(note);
        if (PipeLog.Headless) return;
        EpaDock.Status(EpaDockLink.LastNote.Length > 0 && note.StartsWith("EPANET 결과", StringComparison.Ordinal) ? EpaDockLink.LastNote : note);
        // 화면 다시 그리기는 화면 없는 시험으로 못 잰다 → 실사용 기록에 걸린 시간을 남긴다(큰 도면에서 느린지 보려고 — 1204)
        var swR = System.Diagnostics.Stopwatch.StartNew();
        try { doc.Editor.Regen(); } catch { }
        PipeLog.Line($"[EPANET 도킹] 결과 반영 뒤 화면 다시 그리기(REGEN) {swR.ElapsedMilliseconds} ms");
    });

    /// <summary>
    /// ★[JACK 1204 «연동하기 상태 시 모형탭에서 만든 관로를 실시간으로 도킹창의 EPANET 으로»] 도면의 바뀜(관망 레이어의 새 선 · 설계 평면선 고침 · 지움)을
    /// EPANET 에 적용 — 새 선을 관으로 넣고 INP 를 다시 만들어 EPANET 을 다시 열고 Run. 연동하기 상태에서 한가할 때 저절로 부른다.
    /// (원본 EPANET 에는 바깥에서 관을 넣는 통로가 없어 «다시 열기»로 한다 — 커스텀 EPANET 이 되면 다시 열지 않고 바로)
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKSYNC", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockSync() => Run("EPANET 실시간 적용", doc =>
    {
        if (!EpaDockLink.Linked || !ReferenceEquals(EpaDockLink.Doc, doc)) return;
        int added = EpaDockLink.TakeNewLines(doc);
        string path = EpaDockLink.Prepare(doc, out string summary, live: true);      // 연동이 저절로 보내는 파일은 한 이름으로 갈아 씀(폴더에 안 쌓이게)
        Say($"EPANET 연동 — 도면 바뀜 적용{(added > 0 ? $" · 새 관 {added}개" : "")} · {summary}");
        if (PipeLog.Headless) return;
        EpaDock.Reload(path);      // ★[JACK 1205] 골격만(해석 안 함) — 해석은 EPANET 에서 Run
        // ★[JACK 1205 «연동모드면 무조건 캐드도»] 분기 자리에서 캐드 선을 자른 것도 상태 띠에(«캐드 선 n개를 분기 자리에서 자름»)
        EpaDock.Status($"연동 — 골격 적용{(added > 0 ? $" · 새 관 {added}개" : "")}{(EpaDockLink.LastCutNote.Length > 0 ? " · " + EpaDockLink.LastCutNote : "")} · "
            + (EpaDockLink.LastSyncNote.Length > 0 ? "⚠ " + EpaDockLink.LastSyncNote : "해석은 EPANET 에서 Run"));
    });

    /// <summary>
    /// ★[JACK 1205 «INP 를 수정했을 때 캐드에 반영» — 고칠 때마다] EPANET 이 쓴 지금 관망(EXPORTED)에서 고친 값을 관 자료로. 한가할 때 저절로 부른다.
    /// ★[JACK 1205 결정 «모양의 주인은 캐드»] EPANET 에서 바꾼 모양(옮긴 절점 · 꺾인 점 · 더하거나 지운 것)은 도면에 넣지 않고
    /// 곧바로 골격을 다시 보내 EPANET 을 캐드 모양으로 되돌린다(알림 «EPANET 에서 바꾼 모양 n개는 안 받음 — 모양은 캐드에서(되돌림)»).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKPULL", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockPull() => Run("EPANET 고친 것 받기", doc =>
    {
        string note = EpaDockLink.Pull(doc, out bool revert);
        if (note.Length == 0) return;
        Say(note);
        if (revert)
        {
            EpaDockLink.TakeNewLines(doc);      // 그사이 관망 레이어에 그린 새 선도 함께(다시 보내기가 지켜보던 새 선을 비우므로 — DHEPADOCKSYNC 와 같이)
            string path = EpaDockLink.Prepare(doc, out _, live: true);
            if (!PipeLog.Headless) EpaDock.Reload(path);
        }
        if (!PipeLog.Headless) EpaDock.Status(note);      // (다시 보내기가 LastNote 를 비우므로 받은 글을 그대로)
    });

    /// <summary>
    /// ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 해줘. 물론 끊어진 관은 자동으로 길이 조정되어야 해»]
    /// EPANET 이 보낸 부탁(ADDON)대로 관을 나눠 펌프 · 밸브 · 절점을 넣거나(그 자리에서 설계 평면선도 자름) 절점을 배수지 · 탱크로 바꾸고 다시 보낸다(골격만).
    /// 한가할 때 저절로 부른다(EPANET 에서 고친 것을 다 받은 뒤). 못 넣으면 상태 띠 · 실사용 기록에 알리고 아무것도 안 바꾼다.
    /// ★[JACK 1205] 되돌리기: 이 명령 하나가 도면 선 자르기 · 관 자료 저장(HYDRO) · OD 적기 · 다시 보내기를 모두 하므로 캐드 UNDO 한 번에 함께 되돌아간다
    ///   (NoHistory 는 되풀이 기록만 막음 — 되돌리기 표시는 남김) · 되돌린 뒤 바뀐 선을 지켜보기가 알아채 EPANET 에도 다시 보낸다
    ///   (연동 + 자동 분할의 분기 자리 자르기도 그 보내기 명령 하나 — 되돌리기 뒤 첫 보내기는 다시 안 자름: EpaDockLink.AfterUndo).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKADDON", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockAddOn() => Run("EPANET 관 위에 넣기", doc =>
    {
        if (!EpaDockLink.Linked || !ReferenceEquals(EpaDockLink.Doc, doc)) return;
        if (EpaDockLink.AddOnMustWait()) return;      // EPANET 고침을 먼저 받는다(한가할 때 다시)
        var notes = new List<string>();
        bool any = false;
        while (EpaDockLink.TakeAddOn() is string arg) { notes.Add(EpaDockLink.AddOn(doc, arg, out bool ok)); any |= ok; }
        if (notes.Count == 0) return;
        string note = string.Join(" · ", notes);
        Say(note);
        if (any)
        {
            EpaDockLink.TakeNewLines(doc);      // 그사이 관망 레이어에 그린 새 선도 함께(다시 보내기가 지켜보던 새 선을 비우므로 — DHEPADOCKSYNC 와 같이)
            string path = EpaDockLink.Prepare(doc, out _, live: true);
            if (!PipeLog.Headless) EpaDock.Reload(path);
        }
        if (!PipeLog.Headless) EpaDock.Status(note + (any && EpaDockLink.LastCutNote.Length > 0 ? " · " + EpaDockLink.LastCutNote : ""));
    });

    /// <summary>도면에 그린 수리검토 결과(색 · 글)를 지운다.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKCLEAR", CommandFlags.Modal)]
    public void EpaDockClear() => Run("수리검토 결과 지우기", doc =>
    {
        int n = EpaDockLink.ClearResults(doc.Database);
        EpaDockLink.ClearHighlight();
        Say(n > 0 ? $"수리검토 결과 지움 — 객체 {n:N0}개" : "지울 결과 없음");
        if (!PipeLog.Headless) EpaDock.Status(n > 0 ? "도면의 결과 지움" : "지울 결과 없음");
    });

    /// <summary>
    /// ★[JACK 1205 «자동분할을 켜고 끄는 단추는 어디 있어?»] 도킹 위 [자동 분할] — 이 도면의 자동 분할을 켜고 끈다(도면에 저장).
    /// 연동 중이면 곧바로 다시 보낸다(나누는 규칙이 바뀌어 관망이 달라짐). 모형 탭 EPANET 모드가 켜진 도면은 그 모드의 리본 단추로.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKJOIN", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockJoin() => Run("자동 분할", doc =>
    {
        if (EpaMode.Of(doc) != null) { Say("EPANET 모드가 켜져 있음 — 리본 «추가 기능»의 [자동 분할] 단추로"); return; }
        var db = doc.Database;
        var p = HydroOps.Load(db, saveSynced: false);
        p.AutoJoin = !p.AutoJoin;
        HydroOps.Save(db, p);
        bool linked = EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc);
        if (EpaDockLink.Doc == null || ReferenceEquals(EpaDockLink.Doc, doc)) EpaDockLink.JoinOn = p.AutoJoin;      // 연동을 끊은 그 도면도(검토 1205 보통)
        string what = p.AutoJoin ? "켬 — 선 끝을 기존 관 위에 놓으면 그 자리에서 관이 나뉘고 절점이 생김" : "끔 — 캐드처럼 자유롭게(정확히 겹친 끝점만 하나로)";
        Say("자동 분할 " + what + (linked ? "" : " · EPANET 에는 [다시 보내기] 뒤에 들어감"));
        PipeLog.Line("[EPANET 도킹] 자동 분할 " + (p.AutoJoin ? "켬" : "끔"));
        if (PipeLog.Headless) return;
        EpaDock.ShowJoin();
        EpaDock.Status("자동 분할 " + what);
        if (linked) EpaDockLink.Resend();
    });

    /// <summary>숨겨진 EPANET 도킹 창을 다시 보인다(다른 도킹 창이 숨긴 경우) — EPANET 이 꺼져 있으면 지금 관망으로 다시 보낸다.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKSHOW", CommandFlags.Modal)]
    public void EpaDockShow() => Run("EPANET 보이기", doc =>
    {
        if (PipeLog.Headless) return;
        if (EpaDock.ShowIfAlive()) { Say("EPANET 도킹 창 보임"); return; }
        string path = EpaDockLink.Prepare(doc, out string summary);
        Say($"INP 생성 — {summary}\n  {path}");
        EpaDock.Open(path);
    });

    /// <summary>도킹 창의 EPANET 을 닫는다.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKOFF", CommandFlags.Modal)]
    public void EpaDockOff() => Run("EPANET 닫기", doc =>
    {
        if (!PipeLog.Headless) EpaDock.Close();
        Say("EPANET 닫음");
    });
}
