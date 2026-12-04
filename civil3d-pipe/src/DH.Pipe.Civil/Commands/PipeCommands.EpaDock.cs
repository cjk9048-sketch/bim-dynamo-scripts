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
    [CommandMethod("DH_PIPE", "DHEPADOCKAPPLY", CommandFlags.Modal)]
    public void EpaDockApply() => Run("EPANET 결과 반영", doc =>
    {
        string note = EpaDockLink.ApplyPending(doc);
        if (note.Length == 0) return;
        Say(note);
        if (PipeLog.Headless) return;
        EpaDock.Status(EpaDockLink.LastNote.Length > 0 && note.StartsWith("EPANET 결과", StringComparison.Ordinal) ? EpaDockLink.LastNote : note);
        try { doc.Editor.Regen(); } catch { }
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
