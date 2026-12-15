using Autodesk.AutoCAD.Runtime;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 관망해석
public sealed partial class PipeCommands
{
    /// <summary>관망해석 창을 연다 — 기존 관 · 수요 · 공급 점 · 검증 · 보정 · EPANET 해석.</summary>
    [CommandMethod("DH_PIPE", "DHPIPENET", CommandFlags.Modal)]
    public void HydroNet() => Run("관망해석", doc =>
    {
        // ★[JACK 1208] 띄운 채 쓰는 창 — 닫은 뒤의 일은 닫힐 때(도면을 잠근 채)
        HydroStudio.ShowIt(doc, 0, w =>
        {
            // ③ 원지반 단계의 [원지반 가져오기] — 창을 닫고 부지정지의 원지반 가져오기 창을 연다
            if (w.After.Length > 0)
            {
                PipeArgs.Set(w.After, w.AfterArgs);
                doc.SendStringToExecute(w.After + " ", true, false, true);
            }
        });
    });

    /// <summary>
    /// 노선 가져오기 창 — SHP 또는 도면의 기존 관(레이어)을 불러 구경 · 재질 칸을 맞추고 속성을 넣는다.
    /// [노선으로 만들기]로 닫으면 그 관들을 골라 둔 채 노선 만들기(DHPIPEROUTE)로 넘긴다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEIMPORT", CommandFlags.Modal)]
    public void ImportPipes() => Run("노선 가져오기", doc =>
    {
        var keep = _args;                       // 창에서 온 이름 · 관 값(노선으로 만들 때 쓴다)
        // [JACK 1214] 평면도 창의 아래 단추: mode = pick(객체 선택) · layer(선택객체 레이어) · linked(선택객체 연결관) — 먼저 도면에서 고르고 창을 띄움
        string mode = Arg("mode") ?? "";
        System.Collections.Generic.List<Autodesk.AutoCAD.DatabaseServices.ObjectId>? pre = null; string preName = "";
        if (mode is "pick" or "layer" or "linked")
        {
            var got = PipeImportWindow.PickForImport(doc, mode);
            if (got == null) { Say("노선 가져오기 취소"); return; }
            pre = got.Value.Ids; preName = got.Value.Name;
            Say($"노선 가져오기 — {preName}");
        }
        var w = PipeImportWindow.ShowIt(doc, pre, preName);
        if (w.ToRoutes.Count == 0) return;
        doc.Editor.SetImpliedSelection(w.ToRoutes.ToArray());
        PipeArgs.Set("DHPIPEROUTE", keep ?? new System.Collections.Generic.Dictionary<string, string>());
        doc.SendStringToExecute("DHPIPEROUTE ", true, false, true);
    });
}
