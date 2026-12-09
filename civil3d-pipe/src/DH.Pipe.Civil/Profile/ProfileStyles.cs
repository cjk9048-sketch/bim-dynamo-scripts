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
    internal const string ViewName = "DHP-종단뷰", GroundName = "DHP-지반", PipeName = "DHP-관", PipeHiddenName = "DHP-관(감춤)";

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
            try { st.GetDisplayStylePlan(t).Visible = false; off++; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
                d.Color = aci < 0 ? Color.FromRgb(16, 18, 20) : Color.FromColorIndex(ColorMethod.ByAci, aci);
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        tr.Commit();
        return id;
    }

    internal const string BannerName = "DH_축척배너";

    /// <summary>
    /// 축척 화살표(ㄴ자 V · H) 블록 — 부지정지 애드인의 템플릿(DHT)에 있는 그 블록을 그대로 쓴다(JACK 1130 «VH 축척 화살표 등 모두 부지정지 그대로»).
    /// 도면에 없으면 DLL 안의 작은 도면에서 들인다. 못 들이면 Null.
    /// </summary>
    internal static ObjectId BannerBlock(Database db)
    {
        try
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                ObjectId have = bt.Has(BannerName) ? bt[BannerName] : ObjectId.Null;
                tr.Commit();
                if (!have.IsNull) return have;
            }
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DH.Pipe.ScaleBanner.dwg");
            using (var rs = typeof(ProfileStyles).Assembly.GetManifestResourceStream("DH.Pipe.ScaleBanner.dwg"))
            {
                if (rs == null) { PipeLog.Line("[스타일] 축척 화살표 블록 자료 없음"); return ObjectId.Null; }
                using var fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write);
                rs.CopyTo(fs);
            }
            using var src = new Database(false, true);
            src.ReadDwgFile(path, System.IO.FileShare.Read, true, "");
            return db.Insert(BannerName, src, true);
        }
        catch (System.Exception ex) { PipeLog.Line("[스타일] 축척 화살표 블록 못 들임 — " + ex.Message); return ObjectId.Null; }
    }

    private static readonly HashSet<string> _codeMissing = new();

    /// <summary>
    /// 지하시설물 상수도 코드표의 블록(SA200 제수밸브 · SA203 공기밸브 · SA202 이토밸브 · SA119-1 소화전 …) — JACK 1130 «붙임2 지하시설물 상수도코드표.dwg 안의 블록을 그대로 사용».
    /// 도면에 없으면 DLL 안의 코드표 도면에서 그 블록만 들인다. 못 들이면 Null.
    /// </summary>
    internal static ObjectId CodeBlock(Database db, string name)
    {
        try
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                ObjectId have = bt.Has(name) ? bt[name] : ObjectId.Null;
                tr.Commit();
                if (!have.IsNull) return have;
            }
            if (_codeMissing.Contains(name)) return ObjectId.Null;
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DH.Pipe.WaterCodes.dwg");
            using (var rs = typeof(ProfileStyles).Assembly.GetManifestResourceStream("DH.Pipe.WaterCodes.dwg"))
            {
                if (rs == null) { _codeMissing.Add(name); return ObjectId.Null; }
                try { using var fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write); rs.CopyTo(fs); }
                catch (System.IO.IOException) { }                 // 다른 Civil 이 잡고 있으면 있는 파일을 그대로 읽는다
            }
            using var src = new Database(false, true);
            src.ReadDwgFile(path, System.IO.FileShare.Read, true, "");
            var ids = new ObjectIdCollection();
            using (var trS = src.TransactionManager.StartTransaction())
            {
                var btS = (BlockTable)trS.GetObject(src.BlockTableId, OpenMode.ForRead);
                if (btS.Has(name)) ids.Add(btS[name]);
                trS.Commit();
            }
            if (ids.Count == 0) { _codeMissing.Add(name); PipeLog.Line($"[스타일] 코드표에 블록 «{name}» 없음"); return ObjectId.Null; }
            var map = new IdMapping();
            db.WblockCloneObjects(ids, db.BlockTableId, map, DuplicateRecordCloning.Ignore, false);
            using var tr2 = db.TransactionManager.StartTransaction();
            var bt2 = (BlockTable)tr2.GetObject(db.BlockTableId, OpenMode.ForRead);
            ObjectId got = bt2.Has(name) ? bt2[name] : ObjectId.Null;
            tr2.Commit();
            return got;
        }
        catch (System.Exception ex) { _codeMissing.Add(name); PipeLog.Line($"[스타일] 코드표 블록 «{name}» 못 들임 — {ex.Message}"); return ObjectId.Null; }
    }

    /// <summary>그 노선의 종단뷰 · 지반 종단 · 설계 종단에 우리 스타일을 입힌다(이미 만든 것에도).</summary>
    internal static void Apply(Database db, DH.Pipe.Core.Model.RouteData route)
    {
        try
        {
            ObjectId vs = View(db, route.Std.ProfileHScale, route.Std.ProfileVScale), gs = Line(db, GroundName, 8);
            // ★[JACK 1130 «관 중심으로 했을 경우 선이 3개로 보여 헷갈림 — 가운데 갖다 댔을 때 잡히고 평소엔 감춰»]
            //   PVI 선 = 관 중심이면 배경에 묻히는 색으로 그린다(커서를 대면 강조되어 보이고, 관을 눌러도 이 선이 잡힌다)
            ObjectId ps = route.Std.ProfileRef == 1 ? Line(db, PipeHiddenName, -1) : Line(db, PipeName, 4);
            using var tr = db.TransactionManager.StartTransaction();
            ObjectId gid = CivilUtil.FromHandle(db, route.GroundProfileHandle), pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
            if (!vs.IsNull) foreach (ObjectId vid in Ops.ProfileViews(db, route)) ((CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForWrite)).StyleId = vs;
            if (!gid.IsNull && !gs.IsNull) ((CivilDb.Profile)tr.GetObject(gid, OpenMode.ForWrite)).StyleId = gs;
            if (!pid.IsNull && !ps.IsNull) ((CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite)).StyleId = ps;
            tr.Commit();
        }
        catch (System.Exception ex) { PipeLog.Line("[스타일] 입히기 — " + ex.Message); }
    }
}
