using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using DH.Pipe.Core.Draw;

namespace DH.Pipe.Civil;

/// <summary>
/// 종단도 놓을 자리 찍기(JACK 1130 «부지정지처럼 원하는 위치를 찍으면 나오게 · 주황색 가이드»).
/// 커서를 따라 주황 가이드(A1 종이 × 장 수)가 움직인다 — 찍은 점 = 첫 장의 왼쪽 아래.
/// </summary>
internal sealed class SheetJig : DrawJig
{
    private readonly int _sheets;
    private readonly double _f;
    private readonly string _message;
    private Point3d _pt;

    private SheetJig(int sheets, double f, string message) { _sheets = Math.Max(1, sheets); _f = f; _message = message; }

    /// <summary>돌려줌: (찍은 점 · 그만둠). 점이 null 이고 그만둠이 아니면 Enter.</summary>
    internal static (Point3d? At, bool Cancelled) Ask(Document doc, int sheets, double f, string message)
    {
        var ed = doc.Editor;
        if (!PipeLog.Headless)
        {
            try
            {
                var jig = new SheetJig(sheets, f, message);
                var r = ed.Drag(jig);
                if (r.Status == PromptStatus.OK) return (jig._pt, false);
                if (r.Status == PromptStatus.None) return (null, false);
                return (null, true);
            }
            catch (System.Exception ex) { PipeLog.Line("[종단] 자리 미리보기 못 띄움 → 점만 받음 — " + ex.Message); }
        }
        var ppr = ed.GetPoint(new PromptPointOptions("\n" + message) { AllowNone = true });
        if (ppr.Status == PromptStatus.OK) return (ppr.Value.TransformBy(ed.CurrentUserCoordinateSystem), false);
        return (null, ppr.Status != PromptStatus.None);
    }

    protected override SamplerStatus Sampler(JigPrompts prompts)
    {
        var o = new JigPromptPointOptions("\n" + _message) { UserInputControls = UserInputControls.NullResponseAccepted | UserInputControls.Accept3dCoordinates };
        var r = prompts.AcquirePoint(o);
        if (r.Status != PromptStatus.OK) return SamplerStatus.Cancel;
        var p = new Point3d(r.Value.X, r.Value.Y, 0);
        if (p.DistanceTo(_pt) < 1e-9) return SamplerStatus.NoChange;
        _pt = p;
        return SamplerStatus.OK;
    }

    protected override bool WorldDraw(WorldDraw draw)
    {
        draw.SubEntityTraits.Color = 30;          // 주황
        double w = SheetGeom.PaperW * _f, h = SheetGeom.PaperH * _f;
        for (int k = 0; k < _sheets; k++)
        {
            double x = _pt.X + SheetGeom.OriginX(k, _f), y = _pt.Y;
            draw.Geometry.Polygon(new Point3dCollection { new(x, y, 0), new(x + w, y, 0), new(x + w, y + h, 0), new(x, y + h, 0) });
            // 종단이 놓일 바닥 줄(띠 표 위)
            double by = y + ProfileMarks.BaseMm * _f;
            draw.Geometry.WorldLine(new Point3d(x + ProfileMarks.HeadMm * _f, by, 0), new Point3d(x + (SheetGeom.DrawR - SheetGeom.Pad) * _f, by, 0));
        }
        return true;
    }
}
