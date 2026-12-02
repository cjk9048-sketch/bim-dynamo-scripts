using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 도면화(배치탭)
public sealed partial class PipeCommands
{
    /// <summary>배치탭 «평면 꾸미기» 창 — 종평면도의 평면에 위성사진 · 측점 라벨을 보일지(탭을 다시 만들지 않는다).</summary>
    [CommandMethod("DH_PIPE", "DHPIPESHEETDECO", CommandFlags.Modal | CommandFlags.NoTileMode | CommandFlags.NoPaperSpace)]
    public void SheetDecoModel() => SheetDecoBody();

    [CommandMethod("DH_PIPE", "DHPIPESHEETDECO2", CommandFlags.Modal)]
    public void SheetDeco() => SheetDecoBody();

    [CommandMethod("DH_PIPE", "DHPIPESHEET", CommandFlags.Modal)]
    public void MakeSheets() => Run("도면화", doc =>
    {
        var route = NeedRoute(doc);
        var inp = SheetInput.Load(doc.Database);
        // ★[JACK 1130 «종평면도가 안 보여 · 매치라인까지 자동으로 끊어서 보여져야»] 종평면도 창의 [종평면도 만들기]:
        //   축척은 창의 칸에서 · 평면 및 종단면도만 · 매치라인마다 한 장씩 배치탭에 만들고 그 탭을 바로 연다
        if (Arg("pp") == "Y")
        {
            if (ArgNum("hs") is double hs && hs >= 1) route.Std.ProfileHScale = hs;
            if (ArgNum("planh") is double ph && ph > 0) route.Std.PlanBandMm = Math.Clamp(ph, 60, 300);
            if (Arg("sauto") is string sa) route.Std.ScaleAuto = sa == "Y"; if (ArgNum("pbreak") is double pbk && pbk >= 0) route.Std.ProfileBreaks = (int)Math.Clamp(Math.Round(pbk), 0, Standards.BreaksFree);
            if (ArgNum("vs") is double vs && vs >= 1) route.Std.ProfileVScale = route.Std.ProfileVAsked = vs;
            PipeStore.Save(doc.Database, route);
            inp.PlanProf = true; inp.Xsec = false;
        }
        var r = PipeSheets.Make(doc, route, inp);
        if (r.Ok) try { PipeSheets.ApplyDeco(doc.Database, route, inp); PlanDecoWindow.Check(); } catch (System.Exception ex) { PipeLog.Line("[평면 꾸미기] " + ex.Message); }
        Say(r.Line);
        if (Arg("pp") == "Y" && !PipeLog.Headless)
        {
            try
            {
                var tabs = PipeSheets.TabNames(doc.Database, route.AlignHandle).ToList();
                if (tabs.Count > 0) LayoutManager.Current.CurrentLayout = tabs[0];
            }
            catch (System.Exception ex) { PipeLog.Line("[도면화] 탭 열기 — " + ex.Message); }
        }
    });

    [CommandMethod("DH_PIPE", "DHPIPESHEETDEL", CommandFlags.Modal)]
    public void EraseSheets() => Run("도면화 지우기", doc =>
    {
        var route = NeedRoute(doc);
        if (!PipeSheets.ConfirmLoss(doc, PipeSheets.TabNames(doc.Database, route.AlignHandle))) { Say("취소 — 탭 그대로"); return; }
        int n = PipeSheets.Erase(doc.Database, route, new StringBuilder());
        Say(n > 0 ? $"도면화 탭 {n}개 지움" : "지울 도면화 탭 없음");
    });

    [CommandMethod("DH_PIPE", "DHPIPEFRAME", CommandFlags.Modal)]
    public void PickFrame() => Run("도곽", doc =>
    {
        var o = new PromptOpenFileOptions("\n도곽 DWG 고르기") { Filter = "도면 (*.dwg)|*.dwg" };
        var r = doc.Editor.GetFileNameForOpen(o);
        if (r.Status != PromptStatus.OK) return;
        var (ok, msg) = DH.Grading.Civil.FrameLibrary.Pick(r.StringResult);
        Say(ok ? "도곽 저장 — 이 PC 의 모든 도면에 씀" + (msg.Length > 0 ? " · " + msg : "") : "원인: " + msg);
    });
}
