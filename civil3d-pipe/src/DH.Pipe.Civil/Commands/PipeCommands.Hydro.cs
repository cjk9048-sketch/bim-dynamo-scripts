using Autodesk.AutoCAD.Runtime;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 관망해석
public sealed partial class PipeCommands
{
    /// <summary>관망해석 창을 연다 — 기존 관 · 수요 · 공급 점 · 검증 · 보정 · EPANET 해석.</summary>
    [CommandMethod("DH_PIPE", "DHPIPENET", CommandFlags.Modal)]
    public void HydroNet() => Run("관망해석", doc => HydroWindow.ShowIt(doc));
}
