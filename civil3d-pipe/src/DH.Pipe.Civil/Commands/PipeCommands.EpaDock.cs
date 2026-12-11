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
        // ★[검토 1206 칸 재검토] 연동 중 EPANET 에서 고친 것이 오는 중이면(CHANGED · RELOADNO 뒤 · 받아 두고 아직 안 넣음) 지금 보내면 그 고침을 덮는다
        //   (작성기의 [INP 생성] · 칸 위 [다시 보내기]) → 받은 뒤 보냄(한가할 때 실시간 적용으로)
        //   ★[검토 1206 P2] 잘린 파일을 다시 읽으며 기다리는 중이면 먼저 그 파일을 곧바로 다시 읽어 봄(다 읽으면 받고 그 뒤 보냄)
        if (EpaDockLink.SendMustWait(doc))
        {
            EpaDockLink.SendLater();
            string wait = EpaDockLink.PullNow() ? "EPANET 이 쓴 관망 파일을 다시 읽어 봄 — 받은 뒤 보냄" : "EPANET 에서 고친 것을 받는 중 — 받은 뒤 보냄";
            Say(wait);
            if (!PipeLog.Headless) EpaDock.Status(wait);
            return;
        }
        // ★[JACK 1211 즉각 반영] 연동 중 손을 떼기를 기다리던 새 선(임시 절점 기호)도 함께 — 전: 이 보내기가 모은 새 선을 비워(Use) 그 선이 관 자료에서 빠졌다
        //   (기다림이 0.3 → 0.8초로 길어져 그 틈에 [다시 보내기]를 누를 수 있음 · DHEPADOCKSYNC 와 같이)
        if (EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc)) EpaDockLink.TakeNewLines(doc);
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
        if (note.StartsWith("EPANET 결과", StringComparison.Ordinal)) EpaDockTools.AfterApply(doc);      // ★[JACK 1206 도킹 칸] 넘는 곳 목록 · 시각 · 범례를 새 결과로
        Say(note);
        if (PipeLog.Headless) return;
        EpaDock.Status(EpaDockLink.LastNote.Length > 0 && note.StartsWith("EPANET 결과", StringComparison.Ordinal) ? EpaDockLink.LastNote : note);
        // 화면 다시 그리기는 화면 없는 시험으로 못 잰다 → 실사용 기록에 걸린 시간을 남긴다(큰 도면에서 느린지 보려고 — 1204)
        var swR = System.Diagnostics.Stopwatch.StartNew();
        try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        if (EpaDockLink.SendMustWait(doc)) return;      // ★[검토 1206 칸 재검토] EPANET 에서 고친 것을 먼저 받는다(도면 바뀜은 남아 받은 뒤 한가할 때 다시)
        // ★[JACK 1207 «관로 끝이 선택될 때가 있어서 드래그하면 노드가 또 생겨»] 절점에 붙은 관 끝을 그립으로 끈 것 = 그 절점을 끈 것(붙은 관이 함께 따라감 · 새 절점 안 생김)
        if (EpaDockLink.EndDragsTaken(doc) > 0) { NodeMoveBody(doc); return; }
        int added = EpaDockLink.TakeNewLines(doc);
        string path = EpaDockLink.Prepare(doc, out string summary, live: true);      // 연동이 저절로 보내는 파일은 한 이름으로 갈아 씀(폴더에 안 쌓이게)
        Say($"EPANET 연동 — 도면 바뀜 적용{(added > 0 ? $" · 새 관 {added}개" : "")} · {summary}");
        if (PipeLog.Headless) return;
        EpaDock.Reload(path);      // ★[JACK 1205] 골격만(해석 안 함) — 해석은 EPANET 에서 Run
        // ★[JACK 1205 «연동모드면 무조건 캐드도»] 분기 자리에서 캐드 선을 자른 것도 상태 띠에(«캐드 선 n개를 분기 자리에서 자름»)
        // ★[검토 1206 2차 M3 · e] 관망에 없는 이름이라 안 보낸 제어 · 규칙 · 기호를 지운 펌프 · 밸브의 앞뒤 관 상태가 달라 안 합침 — 이 상태 띠가 덮지 않게 함께
        string alert = string.Join(" · ", new[] { EpaDockLink.LastSymNote.Length > 0 ? PumpBlocks.LastStatusNote : "", EpaDockLink.LastCtrlNote }.Where(t => t.Length > 0));
        EpaDock.Status($"연동 — 골격 적용{(added > 0 ? $" · 새 관 {added}개" : "")}{(EpaDockLink.LastCutNote.Length > 0 ? " · " + EpaDockLink.LastCutNote : "")} · "
            + (EpaDockLink.LastSyncNote.Length > 0 ? "⚠ " + EpaDockLink.LastSyncNote : "해석은 EPANET 에서 Run") + (alert.Length > 0 ? " · ⚠ " + alert : ""));
    });

    /// <summary>
    /// ★[JACK 1205 «INP 를 수정했을 때 캐드에 반영» — 고칠 때마다] EPANET 이 쓴 지금 관망(EXPORTED)에서 고친 것을 캐드로. 한가할 때 저절로 부른다.
    /// ★[JACK 1206 «epanet연동하기 모드면 양방향 링크되어야해» · «epanet에서 수정하면 캐드도 수정»] 값 · 모양(옮긴 절점 · 꺾인 점 · 끝 절점 · 더하거나 지운 관 · 펌프 · 밸브 ·
    /// 절점 · 배수지 · 탱크) · 이름을 도면 선 · 관 자료에 넣고(EpaDockLink.Pull), 모양 · 이름이 바뀌었으면 같은 명령 안에서 곧바로 골격을 다시 보내 짝 표 · 기준을 맞춘다
    /// (받기 · 다시 보내기가 한 명령 = 캐드 U 한 번 — 되돌리면 EPANET 도 캐드대로 다시 보냄). 1205 의 «모양은 캐드에서만(되돌림)»은 걷음.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKPULL", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockPull() => Run("EPANET 고친 것 받기", doc =>
    {
        string note = EpaDockLink.Pull(doc, out bool resend);
        if (note.Length == 0 && !resend) return;
        if (note.Length > 0) Say(note);
        if (resend)
        {
            string path;
            try
            {
                EpaDockLink.TakeNewLines(doc);      // 그사이 관망 레이어에 그린 새 선도 함께(다시 보내기가 지켜보던 새 선을 비우므로 — DHEPADOCKSYNC 와 같이)
                path = EpaDockLink.Prepare(doc, out _, live: true);
            }
            catch
            {
                // ★[중간 점검 1209] 받기(Pull)는 이미 커밋됐는데 다시 보내기가 실패하면 Cur · _cadSent 는 옛것 · _epaHas 만 새것 — 다음 받기가 같은 구조 고침을 또 넣어
                //   더한 관 폴리선이 두 번 그려질 수 있었다 → 캐드 앞섬을 켜 곧 다시 보냄(SYNC — 그 보내기가 기준을 맞춤) · 예외는 그대로 올려 알림
                // ★[중간 점검 1209 독립 검토 L-5] 전에는 늘 SendLater 라, 다시 보내기가 «되풀이해도 같은» 까닭(관 자료 저장 실패 · 못 읽은 관망 자료 · 새 선 저장 실패)으로
                //   실패해 Prepare · TakeNewLines 가 이미 저절로 보내기를 막아 두었어도(_holdN) 그 막음을 풀고(_holdN = -1 · 바뀜 순번도 늘림) 곧바로 같은 실패를 한 번 더 했다
                //   → 막아 두었으면(SyncHeld) 그대로 둔다(캐드에서 고치거나 [다시 보내기]로) · 막지 않은 실패(파일 쓰기 등 — 곧 풀릴 수 있음)만 전처럼 곧 다시 보냄.
                //   받기 전 값(_epaHas · _lastPull · _keepIfSame)으로 되돌리기는 안 함 — 캐드에는 이미 받은 고침이 들어가 있어, 되돌리면 같은 EXPORT 가 또 올 때 «방금 받은 것»으로
                //   못 걸러 같은 고침을 두 번 넣는다(어긋남을 푸는 길은 성공한 다시 보내기뿐)
                EpaDockLink.ResendOwed();      // ★[JACK 1210 남은 일 L6] 다시 보내기가 될 때까지 받기를 막음(관이 두 번 그려지지 않게)
                if (!EpaDockLink.SyncHeld) EpaDockLink.SendLater();
                throw;
            }
            // ★[검토 1206 6차 2] 받기 직전에 EPANET 이 꺼져 있었으면(다 쓴 파일을 남기고 끝남) 다시 띄우지 않음 — 짝 표 · 기준만 맞추고(Prepare) 캐드 앞섬을 켜 다음에 켤 때 보냄
            //   (전: Reload 가 Start 로 사용자가 막 닫은 EPANET 을 다시 띄움 · 연동 중 일반 SYNC 의 «꺼져 있으면 띄움»은 그대로)
            if (EpaDockLink.PulledClosed)
            {
                string later = EpaDockLink.SendWhenOpen() + (EpaDockLink.TakeRunAfter() ? " · 미룬 해석은 버림(EPANET 을 켠 뒤 [해석 돌리기])" : "");      // ★[검토 1206 7차] 사용자가 닫은 EPANET 의 미룬 해석이 다음에 켤 때 말없이 돌지 않게
                note = note.Length > 0 ? note + " · " + later : later;
                Say(later);
                if (!PipeLog.Headless) EpaDock.Status(note);
                return;
            }
            // ★[검토 1206 조건 1 ⓑ] 다시 보낼 관망이 EPANET 이 보낸 것과 같으면 다시 읽히지 않는다(표식도 EPANET 것 그대로 — 6만 관망 깜박임 줄임)
            //   ★[검토 1206 L3 → N4] 같은데 해석이 밀려 있으면(거절된 RELOADRUN · 받기 전 관망의 해석) 다시 읽히지 않고 RUN 만(같은 내용을 통째로 다시 읽히면 6만 관망이 깜박임)
            bool runOnly = EpaDockLink.SameAsEpanet && EpaDockLink.TakeRunAfter();
            //   ★[검토 1206 P10] EPANET 이 RUN 을 못 받으면(닫는 중 · 1초 안에 답 없음) 표시를 되돌리고(다음 보내기가 RELOADRUN) 알림 — 아래 띠에 받기 알림과 함께
            if (!PipeLog.Headless)
            {
                if (!EpaDockLink.SameAsEpanet) EpaDock.Reload(path);
                else if (runOnly && !EpaDock.RunNow()) { string lost = EpaDockLink.RunNotTaken(); note = note.Length > 0 ? note + " · " + lost : lost; }
            }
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
        // ★[JACK 1211 즉각 · 검토 1211 ③] 새 선 어림의 임시 이름(~) 관 · 절점 위 부탁 — 먼저 온전히 보내 진짜 관 · 절점으로(같은 명령 = U 한 번) · 부탁은 찍은 자리로 찾음
        if (EpaDockLink.AddOnOnTmp())
        {
            EpaDockLink.TakeNewLines(doc);
            string p0 = EpaDockLink.Prepare(doc, out _, live: true);
            if (!PipeLog.Headless) EpaDock.Reload(p0);
        }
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

    /// <summary>
    /// ★[JACK 1207 «연동모드 끄면 캐드에서는 관망해석과 관련된 객체는 다 없애는 기능을 추가해»] 연동을 끄면 칸이 부른다 — 도면의 관망해석 객체를 모두 걷음:
    /// 결과 색 · 글 · 범례 · 고른 것 강조 · 펌프 · 밸브 기호 블록. 관(설계 평면선) · 관 자료(펌프 · 밸브 · 수요 · 넣은 값)는 그대로 — 다시 연동하면 기호는 새로 그려짐. U 한 번에 되돌아감.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKCLEAN", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockClean() => Run("관망해석 객체 걷기", doc =>
    {
        if (EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc)) { Say("연동 중 — 걷지 않음(연동을 끈 뒤에)"); return; }
        var db = doc.Database;
        // ★[JACK 1211 즉각 반영 · 계획 2단계 «연동을 끄면 밀린 것을 먼저 끝내고»] 끄기 바로 전에 그려 아직 관 자료에 안 넣은 새 선 — 걷기 전에 관 자료에 넣음
        //   (같은 명령 = U 한 번 · EPANET 에는 [다시 보내기] 때 · 못 넣으면 기록하고 걷기는 계속 — 다시 연동하면 받음)
        EpaDockLink.FlushNewLines(doc);
        int res = EpaDockLink.ClearResults(db) + EpaDockTools.ClearLegend(db);
        EpaDockLink.ClearHighlight();
        // ★[중간 점검 1209 독립 검토 L-2] 관망 자료를 못 읽은 도면(LoadFail)이면 Hide 가 블록을 지우기 전에 거절한다(전: 빈 자료라 저장 없이 블록만 지우고 커밋) — 그 글은 Run 이 명령 줄에
        int sym = PumpBlocks.Hide(db, HydroOps.Load(db, saveSynced: false)) + EpaNodeDots.Hide(db);
        string note = res + sym > 0 ? $"연동 끔 — 도면의 관망해석 객체를 걷음(결과 · 범례 {res:N0}개 · 절점 · 펌프 · 밸브 기호 {sym:N0}개) · 관 · 넣은 값은 그대로 · 다시 연동하면 기호는 새로" : "연동 끔";
        Say(note);
        PipeLog.Line("[EPANET 도킹] " + note);
        if (!PipeLog.Headless) { EpaDock.Status(note); if (res + sym > 0) try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
    });

    /// <summary>
    /// ★[JACK 1207 «절점을 끌어서 움직일 수 있게 예전 EPANET 구현한 거처럼»] 사람이 옮긴 절점 기호를 관망에 넣는다 — 연동이 저절로 부른다(사람이 치는 명령 아님).
    /// «EPANET 에서 그 절점을 옮긴 것»과 같은 길: 보낸 INP 의 그 절점 좌표만 바꾼 글을 받은 것처럼(EpaDockLink.Pull) → 붙은 관 끝 · 넣은 값 · 공급 점 · 기호가 따라감 → 다시 보냄(EPANET 은 늘 다시 읽힘).
    /// 못 옮기는 선(잠긴 레이어 …)이면 받기가 알리고 기호는 절점 자리로 돌아간다. 옮긴 한 번 = 이 명령 하나 = U 한 번(기호를 끈 것은 그 앞 U).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKNODEMOVE", CommandFlags.Modal | CommandFlags.NoHistory)]
    public void EpaDockNodeMove() => Run("절점 옮기기", NodeMoveBody);

    /// <summary>절점 옮기기의 몸 — 관 끝 그립을 끈 것(DHEPADOCKSYNC 가 절점 끌기로 바꾼 뒤)도 이 길로.</summary>
    private void NodeMoveBody(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (!EpaDockLink.Linked || !ReferenceEquals(EpaDockLink.Doc, doc) || EpaDockLink.Cur == null) { EpaDockLink.DotMovedTaken(); return; }
        if (EpaDockLink.SendMustWait(doc)) { EpaDockLink.DotMovedLater(); return; }      // EPANET 에서 고친 것을 먼저 받는다(끈 기호는 그 자리에 둠 — 받은 뒤 넣음)
        var db = doc.Database;
        EpaDockLink.EndDragsTaken(doc);      // ★[검토 1207 보통 2] 이 명령이 SYNC 보다 먼저 돌 때도 그립으로 끈 관 끝을 절점 끌기로(아래 보내기가 새 절점을 만들지 않게)
        // ★[검토 1207 H1 · M2] 사람이 옮긴 기호만(손잡이) — 받기를 기다리는 사이의 맞추기는 그 기호를 안 되돌렸고, 지난 일로 어긋난 다른 기호는 안 넣음
        var touched = EpaDockLink.DotHandles();
        var moved = EpaNodeDots.Moved(db, 0.011, touched);
        EpaDockLink.DotMovedTaken(touched);
        if (moved.Count == 0) { if (touched.Count > 0) { EpaNodeDots.Sync(db, full: true); Say("절점 기호 — 옮긴 거리가 너무 짧음(1 cm 안) · 제자리로"); } return; }
        // ★[검토 1207 M3] 다른 절점 자리에 놓으면 캐드는 두 절점을 하나로 잇는다(선 끝이 겹침) — 알림에 적음
        var cur0 = EpaDockLink.Cur;
        int onto = moved.Count(m => cur0.Nodes.Any(n => n.Id != m.Id && Math.Abs(n.X - m.To.X) <= 0.011 && Math.Abs(n.Y - m.To.Y) <= 0.011));
        string sentPath = EpaDockLink.Cur.Inp;
        var miss = new List<string>();
        string text = EpaNodeDots.MovedInp(File.ReadAllText(sentPath, DH.Pipe.Core.Hydro.HydroRunner.InpEncoding()), moved.ToDictionary(m => m.Id, m => m.To), miss);
        string movedPath = EpaNodeDots.WriteMoved(sentPath, text);
        EpaDockLink.PutPull(movedPath);
        string note = EpaDockLink.Pull(doc, out _, own: true);
        try { File.Delete(movedPath); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        EpaDockLink.TakeNewLines(doc);
        string path = EpaDockLink.Prepare(doc, out _, live: true);      // 늘 다시 보냄(절점 기호도 관망 자리로 맞춤)
        if (!PipeLog.Headless) { if (EpaDockLink.PulledClosed) EpaDockLink.SendWhenOpen(); else EpaDock.Reload(path); }
        string say = $"절점 {moved.Count}개 옮김({string.Join(", ", moved.Take(4).Select(m => m.Id))}{(moved.Count > 4 ? " …" : "")})"
            + (miss.Count > 0 ? $" · 보낸 관망에 없는 절점 {miss.Count}" : "") + (onto > 0 ? $" · ⚠ 다른 절점 자리에 놓은 것 {onto}곳 — 두 절점이 하나로 이어짐(되돌리려면 U)" : "") + (note.Length > 0 ? " — " + note.Replace("EPANET 에서 고친 것 — ", "") : " — 바뀐 것 없음(기호는 절점 자리로)");
        Say(say);
        PipeLog.Line("[EPANET 도킹] " + say);
        if (!PipeLog.Headless) EpaDock.Status(say);
    }

    /// <summary>도면에 그린 수리검토 결과(색 · 글)를 지운다.</summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKCLEAR", CommandFlags.Modal)]
    public void EpaDockClear() => Run("수리검토 결과 지우기", doc =>
    {
        int n = EpaDockLink.ClearResults(doc.Database);
        n += EpaDockTools.ClearLegend(doc.Database);      // ★[JACK 1206 도킹 칸] 범례도 함께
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
        HydroOps.Save(db, p, rethrow: true);      // ★[중간 점검 1209 독립 검토 L-12 같은 꼴] 저장 실패를 삼키고 «켬/끔»을 알렸다 → 실패면 Run 이 «원인:»으로 알리고 바꾸지 않음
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
