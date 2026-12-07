using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil.Commands;

// ★[0.72 · JACK 1206 «INP 작성기 자체를 없애고 도킹 팝업창에서 … 바로 작도 및 수요량 배분 · 누수량 검토 · 패턴 만들기»]
// 도킹 칸 «수요 · 누수 · 패턴» 카드의 명령 셋 — 수요 배분(DHEPADOCKDEMAND) · 누수 배분(DHEPADOCKLEAK) · 패턴 만들기(DHEPADOCKPATTERN).
//   · 값은 인자로(화면 없는 시험 · 스크립트) — 인자 «method»(패턴은 «file»)가 없으면 작은 창(EpaFormWindow)을 띄워 받는다. 창은 값만 모으고 셈 · 넣기는 여기서(한 길).
//   · 관망 = 도면의 지금 관망(보내기와 같은 규칙 — EpaDockTools.Build) · 넣은 값은 관 자료에 저장(U 한 번) · 연동 중이면 곧바로 EPANET 에.
public partial class PipeCommands
{
    /// <summary>명령에 넘어온 값 전부(없으면 빈 사전).</summary>
    private static Dictionary<string, string> DockArgs() => _args != null ? new Dictionary<string, string>(_args) : new Dictionary<string, string>();

    /// <summary>
    /// 카드 명령의 공통 몸통 — 관망을 만들고(plan 이 미리 계산) · 인자가 없으면 창에서 값을 받고 · 넣고 · 저장하고 · 연동 중이면 다시 보낸다.
    /// need = 이 인자가 있으면 창 없이 바로(시험 · 스크립트).
    /// </summary>
    private static void DockForm(Document doc, string title, string subtitle, string need, EpaFormWindow.Field[] fields,
        Func<EpaMode.State, IReadOnlyDictionary<string, string>, EpaDemandOps.Plan> plan, bool whole = false)
    {
        DockNoMode(doc);
        DockNotPulling(doc);
        bool linked = EpaDockLink.Linked && ReferenceEquals(EpaDockLink.Doc, doc);
        // ★[검토 1207 M4] whole = 연동 중이 아니어도 있는 것 전부(공급 점과 안 이어진 덩어리 포함)로 만듦 — 누수: 만든 관망에 없는 절점의 누수 표식을 KeepInEdits 가 지우지 않게
        var s = EpaDockTools.Build(doc, linked || whole);
        if (s.Built!.Net.Pipes.Count == 0) throw new InvalidOperationException("관 없음 → 관부터");
        var v = DockArgs();
        if (!v.ContainsKey(need))
        {
            if (PipeLog.Headless) { EpaDockTools.Tell(title + " — 화면 없는 실행은 값을 인자로(" + need + " …)"); return; }
            var got = EpaFormWindow.ShowIt(title, subtitle, fields, vals => { var q = plan(s, vals); return (q.Text, q.Notes, q.Ok); });
            if (got == null) { EpaDockTools.Tell(title + " — 닫음(넣지 않음)"); return; }
            v = got;
        }
        var pl = plan(s, v);
        if (!pl.Ok || pl.Apply == null) throw new InvalidOperationException(pl.Text);
        var done = pl.Apply();
        HydroOps.Save(doc.Database, s.P);
        foreach (string n in done.Skip(1).Concat(pl.Notes).Distinct().Take(12)) PipeLog.Line("[EPANET 도킹] " + title + " — " + n);
        string tail = DockResend(doc);
        EpaDockTools.Tell((done.Count > 0 ? done[0] : title) + (tail.Length > 0 ? " · " + tail : ""));
    }

    /// <summary>
    /// [수요 배분] — 총 수요를 접합점에 나눠 넣는다. 인자: method = length | plan · total(L/s) · daily(㎥/일) · share(%) · peak · mind · maxd(mm) · mode = replace | add.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKDEMAND", CommandFlags.Modal)]
    public void EpaDockDemand() => DockRun("수요 배분", doc =>
        DockForm(doc, "수요 배분", "총 수요를 접합점에 나눠 넣음", "method", EpaDemandOps.DemandFields(), (s, v) => EpaDemandOps.Demand(s.Built!.Net, s.P, v)));

    /// <summary>
    /// [누수 배분] — 누수량을 절점 emitter 로. 인자: method = uniform | background | clear · total(㎥/일) · icf · conn · inhouse(km) · n1 · avgp(m).
    /// 기준 수압 = 받은 해석 결과(이 도면 · 지금 관망)의 절점 수압 · 없으면 avgp.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKLEAK", CommandFlags.Modal)]
    public void EpaDockLeak() => DockRun("누수 배분", doc =>
    {
        string? outPath = EpaDockTools.Result(doc)?.Out;
        Dictionary<string, double>? press = null;
        bool read = false;
        DockForm(doc, "누수 배분", "절점 emitter 로 넣음", "method", EpaDemandOps.LeakFields(outPath != null), (s, v) =>
        {
            if (!read) { press = EpaDemandOps.PressureOf(outPath, s.Built!.Net); read = true; }
            return EpaDemandOps.Leak(s.Built!.Net, s.P, v, press);
        }, whole: true);
    });

    /// <summary>
    /// [패턴 만들기] — 유량계 기록(CSV)으로 공급 · 사용 · 누수 패턴. 인자: file · days = all | weekday | weekend · nightuse · n1 · from · to · prefix · base = 1 · leakpat = 1.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHEPADOCKPATTERN", CommandFlags.Modal)]
    public void EpaDockPattern() => DockRun("패턴 만들기", doc =>
        DockForm(doc, "패턴 만들기", "유량계 기록 → 24시간 패턴", "file", EpaDemandOps.PatternFields(), (s, v) => EpaDemandOps.Pattern(s.Built!.Net, s.P, v)));
}
