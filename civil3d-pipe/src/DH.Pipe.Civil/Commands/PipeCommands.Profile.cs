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

// PipeCommands 의 한 부분: 종단 — 만들기 · 축척 · 종단뷰 · 종단도면
public sealed partial class PipeCommands
{
    /// <summary>
    /// 종단뷰의 곡관 라벨(수평 · 수직)을 다시 그린다 — 창에서 이음 형식을 바꾸면 그 값으로.
    /// 평소에는 종단(PVI) · 노선이 바뀔 때 저절로 다시 그려진다.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEPROFMARKS", CommandFlags.Modal)]
    public void ProfMarks() => Run("곡관 라벨", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (Arg("joint") is string j)
        {
            route.Std.Joint = j == "T" ? DH.Pipe.Core.Fitting.JointKind.Tyton : DH.Pipe.Core.Fitting.JointKind.KpMechanical;
            PipeStore.Save(db, route);
        }
        if (Arg("small") is string sm) { route.Std.SmallBendByJoints = sm == "Y"; PipeStore.Save(db, route); }
        if (Arg("notes") is string nt) { route.Std.SheetNotes = nt.Replace("|", "\n"); PipeStore.Save(db, route); }
        string refMsg = "";
        if (Arg("ref") is string rf) refMsg = Ops.SetProfileRef(doc, route, rf == "T" ? 2 : rf == "C" ? 1 : 0) + " · ";
        if (Ops.ProfileViews(db, route).Count == 0) { if (refMsg.Length > 0) { Say(refMsg.TrimEnd(' ', '·')); return; } throw new InvalidOperationException("종단뷰 없음 → [종단 만들기]"); }
        int n = ProfileMarks.Draw(doc, route);
        Say(refMsg + $"곡관 라벨 {n}개(수평 · 수직) · 이음 {DH.Pipe.Core.Fitting.FittingCatalog.JointName(route.Std.Joint)}");
    });

    // ================================================================ ③ 종단
    [CommandMethod("DH_PIPE", "DHPIPEPROFILE", CommandFlags.Modal)]
    public void MakeProfile() => Run("처음 종단", doc => ProfileBody(doc, false));

    /// <summary>PVI 는 그대로 두고 종단도의 자리 · 축척(장 나눔)만 다시.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEPROFPLACE", CommandFlags.Modal)]
    public void PlaceProfile() => Run("종단도 자리 · 축척", doc => ProfileBody(doc, true));

    /// <summary>곡관 목록에서 고른 곡관으로 화면을 옮기고(수평 = 평면 · 수직 = 종단도) 그 자리에 표시를 남긴다.</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBENDGO", CommandFlags.Modal)]
    public void BendGo() => Run("곡관 자리로", doc =>
    {
        var route = NeedRoute(doc);
        if (ArgNum("sta") is not double sta) return;
        bool vertical = Arg("v") == "Y";
        var spot = BendSpot(doc, route, sta, vertical);
        if (spot == null) { Say("종단도에 그 측점 없음 → [종단 만들기]"); return; }
        ZoomTo(doc, spot.Value.Ext);
        PipePreview.Mark(spot.Value.At.X, spot.Value.At.Y, spot.Value.R);
    });

    /// <summary>곡관 목록에서 고른 곡관을 자동 조정 — mode M = 각 맞춤(수직: PVI 높이 · 수평: 굽은 점 옮기기) · S = 단관 넣어 둘로(수평).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBENDFIX", CommandFlags.Modal)]
    public void BendFix() => Run("곡관 자동 조정", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (ArgNum("sta") is not double sta) { Say("목록에서 곡관을 먼저 고르기"); return; }
        bool vertical = Arg("v") == "Y", split = Arg("mode") == "S";
        if (vertical)
        {
            if (split) throw new InvalidOperationException("수직곡관은 [각 맞춤]만 — 단관으로 나누려면 PVI 를 하나 더 넣어 끌기");
            Say(Ops.FixVerticalBend(doc, route, sta));
            // 고친 뒤의 자리에 표시를 다시(PVI 가 위 · 아래로 옮겨졌다)
            if (BendSpot(doc, route, sta, true) is { } sp) PipePreview.Mark(sp.At.X, sp.At.Y, sp.R);
            return;
        }
        var b = RouteBuilder.Build(db, route, needProfile: false);
        int vtx = -1;
        for (int k = 1; k + 1 < b.Ctx.Plan.Pts.Count; k++) if (Math.Abs(b.Ctx.Plan.Cum[k] - sta) < 0.05) vtx = k;
        if (vtx < 0) throw new InvalidOperationException("그 자리에 굽은 점 없음");
        Say(split ? PlanOps.SplitAt(doc, route, vtx) : PlanOps.MoveExact(doc, route, vtx));
        // 고친 뒤의 굽은 점에 표시를 다시(옮겼으면 새 자리 · 나눴으면 첫 굽은 점)
        try
        {
            var pts = PlanOps.Vertices(db, route);
            if (vtx < pts.Count) PipePreview.Mark(pts[vtx].X, pts[vtx].Y, 5 * Math.Max(1, route.Std.ProfileHScale) / 1000.0);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    });

    [CommandMethod("DH_PIPE", "DHPIPECHECK", CommandFlags.Modal)]
    public void Check() => Run("종단 검사", doc =>
    {
        var route = NeedRoute(doc);
        var c = Ops.Compute(doc.Database, route);
        var sb = new StringBuilder($"PVI {c.B.Ctx.Profile.Pvi.Count} · 측점 {c.Rows.Count} · 경고 {c.Issues.Count}");
        foreach (string n in c.Notes) sb.Append("\n  [알림] " + n);
        foreach (var i in c.Issues) sb.Append($"\n  [{i.Kind}] {Sta(route, i.StaFrom)}" + (i.StaTo - i.StaFrom > 0.01 ? $" ~ {Sta(route, i.StaTo)}" : "") + " " + i.Text);
        foreach (var r in c.Rows.Where(r => !r.After.Ok || !r.Before.Ok)) sb.Append($"\n  [단면] No.{r.Name} " + string.Join(" · ", r.After.Messages.Concat(r.Before.Messages).Distinct()));
        Say(sb.ToString());
    });

    [CommandMethod("DH_PIPE", "DHPIPEPROFSHEET", CommandFlags.Modal)]
    public void ProfileSheet() => Run("종단도면", doc =>
    {
        var route = NeedRoute(doc);
        double? hs = Number(doc, "hs", "가로 축척 1:", route.Std.ProfileHScale, false);
        double? vs = hs == null ? null : Number(doc, "vs", "세로 축척 1:", route.Std.ProfileVScale, false);
        if (vs == null) return;
        route.Std.ProfileHScale = hs!.Value;
        route.Std.ProfileVScale = route.Std.ProfileVAsked = vs.Value;
        var ppr = doc.Editor.GetPoint("\n종단도면 놓을 자리(왼쪽 아래): ");
        if (ppr.Status != PromptStatus.OK) return;
        PipeStore.Save(doc.Database, route);
        Say(Ops.DrawProfileSheet(doc, route, ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem)));
    });
}
