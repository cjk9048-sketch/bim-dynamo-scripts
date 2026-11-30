using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using CivilApp = Autodesk.Civil.ApplicationServices;
using CivilDb = Autodesk.Civil.DatabaseServices;
using CivilStyles = Autodesk.Civil.DatabaseServices.Styles;

namespace DH.Pipe.Civil;

/// <summary>
/// 종단뷰 · 종단의 Civil 스타일(JACK 1130 «종단이 스타일이 없음 — 샘플 파일과 같은 스타일로»).
/// 종단뷰 = Civil 의 제목 · 격자 · 눈금 · 축 글을 모두 끄고(영어 «PROFILE · Station · Elevation»과 격자가 샘플과 다르다), 세로 과장만 축척에 맞춘다.
/// 축 · 표고 눈금 · 띠 표는 <see cref="ProfileMarks"/> 가 샘플 양식으로 직접 그린다.
/// 지반 종단 = 회색(8) · 설계(PVI) 종단 = 청록(4) — 샘플의 지반선 · 관 선 색.
/// </summary>
internal static class ProfileStyles
{
    internal const string ViewName = "DHP-종단뷰", GroundName = "DHP-지반", PipeName = "DHP-관";

    private static ObjectId Ensure(CivilStyles.StyleCollectionBase col, string name)
    {
        try { return col.Contains(name) ? col[name] : col.Add(name); }
        catch (System.Exception ex) { PipeLog.Line($"[스타일] «{name}» 못 만듦 — {ex.Message}"); return ObjectId.Null; }
    }

    /// <summary>종단뷰 스타일 — 다 끄고 세로 과장만.</summary>
    internal static ObjectId View(Database db, double hScale, double vScale)
    {
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        ObjectId id = Ensure(cdoc.Styles.ProfileViewStyles, ViewName);
        if (id.IsNull) return id;
        using var tr = db.TransactionManager.StartTransaction();
        var st = (CivilStyles.ProfileViewStyle)tr.GetObject(id, OpenMode.ForWrite);
        try { st.GraphStyle.VerticalExaggeration = Math.Clamp(hScale / Math.Max(1, vScale), 0.1, 100); }
        catch (System.Exception ex) { PipeLog.Line("[스타일] 세로 과장 — " + ex.Message); }
        int off = 0;
        foreach (CivilStyles.ProfileViewDisplayStyleType t in Enum.GetValues(typeof(CivilStyles.ProfileViewDisplayStyleType)))
        {
            try { st.GetDisplayStylePlan(t).Visible = false; off++; } catch { }
        }
        tr.Commit();
        PipeLog.Line($"[스타일] 종단뷰 «{ViewName}» — 끈 것 {off} · 세로 과장 {hScale / Math.Max(1, vScale):0.##}");
        return id;
    }

    /// <summary>종단 스타일 — 선만 보이고 그 색으로.</summary>
    internal static ObjectId Line(Database db, string name, short aci)
    {
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        ObjectId id = Ensure(cdoc.Styles.ProfileStyles, name);
        if (id.IsNull) return id;
        using var tr = db.TransactionManager.StartTransaction();
        var st = (CivilStyles.ProfileStyle)tr.GetObject(id, OpenMode.ForWrite);
        foreach (CivilStyles.ProfileDisplayStyleProfileType t in Enum.GetValues(typeof(CivilStyles.ProfileDisplayStyleProfileType)))
        {
            try
            {
                var d = st.GetDisplayStyleProfile(t);
                string n = t.ToString();
                d.Visible = !n.Contains("Extension", StringComparison.OrdinalIgnoreCase) && !n.Contains("Arrow", StringComparison.OrdinalIgnoreCase) && !n.Contains("Hatch", StringComparison.OrdinalIgnoreCase);
                d.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
            }
            catch { }
        }
        tr.Commit();
        return id;
    }

    /// <summary>그 노선의 종단뷰 · 지반 종단 · 설계 종단에 우리 스타일을 입힌다(이미 만든 것에도).</summary>
    internal static void Apply(Database db, DH.Pipe.Core.Model.RouteData route)
    {
        try
        {
            ObjectId vs = View(db, route.Std.ProfileHScale, route.Std.ProfileVScale), gs = Line(db, GroundName, 8), ps = Line(db, PipeName, 4);
            using var tr = db.TransactionManager.StartTransaction();
            ObjectId vid = CivilUtil.FromHandle(db, route.ProfileViewHandle), gid = CivilUtil.FromHandle(db, route.GroundProfileHandle), pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
            if (!vid.IsNull && !vs.IsNull) ((CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForWrite)).StyleId = vs;
            if (!gid.IsNull && !gs.IsNull) ((CivilDb.Profile)tr.GetObject(gid, OpenMode.ForWrite)).StyleId = gs;
            if (!pid.IsNull && !ps.IsNull) ((CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite)).StyleId = ps;
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[스타일] 입히기 — " + ex.Message); }
    }
}
