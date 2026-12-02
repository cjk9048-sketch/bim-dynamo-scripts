using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Model3D;
using DH.Pipe.Core.Profile;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using CivilApp = Autodesk.Civil.ApplicationServices;
using CivilDb = Autodesk.Civil.DatabaseServices;
using CivilStyles = Autodesk.Civil.DatabaseServices.Styles;

namespace DH.Pipe.Civil;

/// <summary>
/// 묻지 않고 하는 일들(노선 만들기 · 종단 · 공법 · 그리기 · 엑셀 · 3D).
/// 명령(묻는 쪽)과 자가 시험이 같은 함수를 부른다. 못 하면 까닭을 적어 던진다.
/// </summary>
internal static class Ops
{
    /// <summary>한 노선의 계산 결과 한 벌.</summary>
    internal sealed class Calc
    {
        public Built B { get; set; } = new();
        public List<StationRow> Rows { get; set; } = new();
        public EarthTable Earth { get; set; } = new();
        public Summary Sum { get; set; } = new();
        public List<ProfileIssue> Issues { get; set; } = new();
        public List<ObstacleCheck> Obst { get; set; } = new();
        /// <summary>알림(원지반 범위 · 종단이 짧음 · 종단 곡선 …).</summary>
        public List<string> Notes => B.Notes;

        /// <summary>그릴 단면들(경계 측점은 전 · 후 두 장).</summary>
        public List<SectionResult> Sections()
        {
            var secs = new List<SectionResult>();
            foreach (var r in Rows)
            {
                secs.Add(r.Before);
                if (r.IsBreak) secs.Add(r.After);
            }
            return secs;
        }
    }

    /// <param name="built">이미 읽어 둔 자료(있으면 도면을 다시 읽지 않는다).</param>
    internal static Calc Compute(Database db, RouteData route, Built? built = null)
    {
        var b = built ?? RouteBuilder.Build(db, route);
        if (b.Ctx.Profile.IsEmpty) throw new InvalidOperationException("종단 없음 → [처음 종단]");
        var c = new Calc { B = b };
        double s0 = Math.Max(b.S0, b.Ctx.Profile.S0), s1 = Math.Min(b.S1, b.Ctx.Profile.S1);
        if (s1 - s0 < 0.5) throw new InvalidOperationException("종단이 노선과 안 겹침 → [처음 종단]");
        b.Ctx.Bore?.ResetCount();
        c.Rows = RouteEngine.BuildRows(b.Ctx, s0, s1);
        // 암선이 위층을 뚫고 올라온 자리는 눌러 내렸다 — 그 자리 수량은 덜 믿어야 한다(부지정지와 같은 알림)
        if (b.Ctx.Bore is { Fixed: > 0 } bore && !b.Notes.Any(n => n.StartsWith("지층 역전", StringComparison.Ordinal)))
            b.Notes.Add($"지층 역전 눌러 내림(최대 {bore.FixedMax:0.00} m) — 보링공 값 확인");
        int outside = c.Rows.Count(r => r.After.Messages.Contains(RouteEngine.OutsideStrata) || r.Before.Messages.Contains(RouteEngine.OutsideStrata));
        if (outside > 0) b.Notes.Add($"지층면 밖 측점 {outside}곳 — " + (route.Strata.Count > 0 ? "땅속 값으로 셈" : "토사로 셈"));
        c.Earth = EarthTable.Build(c.Rows, route.Std.DepthLimit);
        c.Sum = Summary.Build(b.Ctx, c.Rows, b.Ground);
        c.Issues = ProfileCheck.Run(b.Ctx.Profile, b.Ground, route);
        c.Obst = ProfileCheck.Obstacles(b.Ctx.Profile, b.Ground, route);
        return c;
    }

    private static ObjectId StyleOrNew(Database db, CivilStyles.StyleCollectionBase coll, string newName, params string[] prefer)
    {
        var id = CivilUtil.PickStyle(db, coll, prefer);
        if (!id.IsNull) return id;
        try { return coll.Add(newName); }
        catch (System.Exception ex)
        {
            PipeLog.Line($"[스타일] {coll.GetType().Name} 에 «{newName}» 못 만듦 — {ex.GetType().Name}: {ex.Message} · 개수 {coll.Count}");
            return ObjectId.Null;
        }
    }

    /// <summary>
    /// 선형의 라벨 묶음 = 라벨이 없는 것(«_없음» · «None» …) · 없으면 빈 묶음 «DHP 라벨 없음»을 만든다.
    /// 측점 눈금 · 이름은 평면 표시(<see cref="DrawMarks"/>)가 종단의 측점과 같은 이름으로 그린다 — Civil 라벨까지 붙으면 글이 겹친다.
    /// </summary>
    private static ObjectId NoLabelSet(Database db, CivilApp.CivilDocument cdoc)
    {
        var coll = cdoc.Styles.LabelSetStyles.AlignmentLabelSetStyles;
        const string Ours = "DHP 라벨 없음";
        try
        {
            ObjectId none = ObjectId.Null, ours = ObjectId.Null;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in coll)
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is not CivilStyles.StyleBase sb) continue;
                    string nm = (sb.Name ?? "").Trim();
                    if (nm == Ours) ours = id;
                    else if (none.IsNull && (nm.Contains("없음") || nm.Equals("None", StringComparison.OrdinalIgnoreCase) || nm.IndexOf("No Label", StringComparison.OrdinalIgnoreCase) >= 0)) none = id;
                }
                tr.Commit();
            }
            if (!ours.IsNull) return ours;
            if (!none.IsNull) return none;
            return coll.Add(Ours);
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[스타일] 라벨 없는 묶음 못 만듦 — " + ex.Message + " → 있는 묶음을 씀");
            return StyleOrNew(db, coll, "DHP", "_없음", "None", "표준", "Standard");
        }
    }

    // ================================================================ ② 노선
    /// <summary>폴리선 → Civil 선형 + 노선 자료. 원본 폴리선은 그대로 둔다.</summary>
    internal static RouteData CreateRoute(Document doc, ObjectId plineId, ObjectId surfId, string? name, StringBuilder log)
    {
        var db = doc.Database;
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        ObjectId lay = CivilUtil.EnsureLayer(db, PipeLayers.Align, 2);
        ObjectId flat = CivilUtil.FlatCopy(db, plineId, lay, out int nv, out double len);
        if (flat.IsNull) throw new InvalidOperationException("폴리선 점 부족");
        string nm = CivilUtil.UniqueAlignName(db, cdoc, string.IsNullOrWhiteSpace(name) ? "관로" : name!.Trim());
        ObjectId aid;
        try
        {
            aid = CivilDb.Alignment.Create(cdoc,
                new CivilDb.PolylineOptions { PlineId = flat, EraseExistingEntities = true, AddCurvesBetweenTangents = false },
                nm, ObjectId.Null, lay,
                StyleOrNew(db, cdoc.Styles.AlignmentStyles, "DHP", "기본", "Standard", "Basic"),
                NoLabelSet(db, cdoc));
        }
        catch
        {
            try { using var trE = db.TransactionManager.StartTransaction(); if (!flat.IsErased) trE.GetObject(flat, OpenMode.ForWrite).Erase(); trE.Commit(); } catch { }
            throw;
        }
        var route = new RouteData { Name = nm, AlignHandle = CivilUtil.Handle(aid), SurfaceHandle = CivilUtil.Handle(surfId) };
        route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = len, Pipe = PipeCatalog.Make("DCIP", 300) });
        PipeStore.Save(db, route);
        log.AppendLine($"노선 «{nm}» · 점 {nv} · {len:0.0} m");
        PipeLog.Line($"[노선] «{nm}» 만듦 · 점 {nv} · {len:0.0} m · 손잡이 {route.AlignHandle}");
        return route;
    }

    // ================================================================ ③ 종단
    /// <summary>
    /// 처음 종단(토피 띠 안 최소 꺾임)을 만들어 Civil 종단(레이아웃)으로 넣는다. 이미 있으면 PVI 를 바꾼다.
    /// viewAt 을 주면 종단뷰도(없을 때만).
    /// </summary>
    internal static string MakeProfile(Document doc, RouteData route, bool avoid, Point3d? viewAt, StringBuilder log)
    {
        var db = doc.Database;
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        var res = InitialProfile.Make(b.Ground, route, avoid);
        if (res.Line.Pvi.Count < 2) throw new InvalidOperationException("종단 못 만듦(지반 범위)");
        ObjectId lay = CivilUtil.EnsureLayer(db, PipeLayers.Profile, 6);
        var labels = StyleOrNew(db, cdoc.Styles.LabelSetStyles.ProfileLabelSetStyles, "DHP", "_없음", "None", "표준", "Standard");
        var gStyle = StyleOrNew(db, cdoc.Styles.ProfileStyles, "DHP", "기존", "Existing", "지반", "기본", "Standard");
        var pStyle = StyleOrNew(db, cdoc.Styles.ProfileStyles, "DHP", "설계", "Design", "계획", "기본", "Standard");
        // Civil 템플릿으로 만든 도면이 아니면 종단 라벨 묶음 뿌리가 없어 스타일을 만들 수도 없다(1127 화면 없는 Civil 실측 «Root Oid is not valid»)
        if (labels.IsNull || gStyle.IsNull || pStyle.IsNull) throw new InvalidOperationException("종단 스타일 없음 → Civil 3D 템플릿으로 만든 도면에서 시작");

        // 지반 종단(Civil) — 종단뷰에 보이라고 만든다. 못 만들어도 계속.
        // Civil 의 종단 만들기는 부른 그 자리에서 도면에 남는다 → 만든 직후 손잡이를 저장한다(뒤에서 실패해도 임자 없는 종단이 안 남게 — 검토 보통)
        if (CivilUtil.FromHandle(db, route.GroundProfileHandle).IsNull)
        {
            try
            {
                var gid = CivilDb.Profile.CreateFromSurface(CivilUtil.UniqueProfileName(db, b.AlignId, b.AlignName + "-지반"), b.AlignId, b.SurfId, lay, gStyle, labels);
                route.GroundProfileHandle = CivilUtil.Handle(gid);
                PipeStore.Save(db, route);
            }
            catch (System.Exception ex) { log.AppendLine("지반 종단 못 만듦 — " + ex.Message); PipeLog.Line("[종단] 지반 종단 실패 — " + ex); }
        }

        // Civil 은 선형 밖 측점의 PVI 를 거절한다 → 선형 범위 안으로(끝은 0.1 mm 안쪽)
        double staMax = Math.Max(b.StaBase, b.StaEnd - 1e-4);
        // 도면의 PVI 선 = 관 하단 · 중심 · 상단 가운데 고른 것(셈은 관 하단) → 그만큼 올려 적는다
        var pvi = res.Line.Pvi.Select(p => (S: Math.Clamp(p.S + b.StaBase, b.StaBase, staMax), Z: p.Z + route.Std.RefDrop(route.PipeAt(p.S)))).ToList();
        for (int i = pvi.Count - 1; i >= 1; i--) if (pvi[i].S - pvi[i - 1].S < 1e-6) pvi.RemoveAt(i - 1 == 0 ? i : i - 1);     // 잘라서 겹친 점
        if (pvi.Count < 2) throw new InvalidOperationException("종단 못 만듦(노선이 너무 짧음)");
        ObjectId pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
        if (pid.IsNull)
        {
            pid = CivilDb.Profile.CreateByLayout(CivilUtil.UniqueProfileName(db, b.AlignId, b.AlignName + "-관저고"), b.AlignId, lay, pStyle, labels);
            try
            {
                using var tr = db.TransactionManager.StartTransaction();
                var pr = (CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite);
                foreach (var (s, z) in pvi) pr.PVIs.AddPVI(s, z);
                tr.Commit();
            }
            catch
            {
                // PVI 를 못 넣었으면 빈 종단을 지운다
                try { using var trE = db.TransactionManager.StartTransaction(); trE.GetObject(pid, OpenMode.ForWrite).Erase(); trE.Commit(); } catch { }
                throw;
            }
            route.PipeProfileHandle = CivilUtil.Handle(pid);
            PipeStore.Save(db, route);
        }
        else ReplacePvis(db, pid, pvi);

        if (viewAt.HasValue && ProfileViews(db, route).Count == 0) MakeViews(db, route, b, res.Line, viewAt.Value, log);
        PipeStore.Save(db, route);
        // 종단뷰 · 지반 · 설계 종단에 우리 스타일(샘플 양식)을 입힌다 — 이미 있던 것에도
        ProfileStyles.Apply(db, route);
        foreach (string n in res.Notes) log.AppendLine(n);
        foreach (string n in b.Notes) log.AppendLine(n);
        string msg = $"PVI {res.Line.Pvi.Count}개 · 토피 평균 {res.AvgCover:0.00} 최소 {res.MinCover:0.00} 최대 {res.MaxCover:0.00}" + (avoid ? " · 지장물 회피" : "");
        PipeLog.Line($"[종단] «{route.Name}» {msg} · 지반 점 {b.Ground.Count}");
        return msg;
    }

    /// <summary>
    /// 종단의 PVI 를 새 목록으로 바꾼다.
    /// Civil 은 처음 · 끝 PVI 를 못 지우고 다 비운 종단에는 못 넣으므로(부지정지 1028 실측) 가운데만 지우고 양 끝을 옮긴 뒤 안쪽을 더한다.
    /// </summary>
    private static void ReplacePvis(Database db, ObjectId pid, List<(double S, double Z)> pvi)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var pr = (CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite);
        if (pr.PVIs.Count < 2)
        {
            foreach (var (s, z) in pvi) pr.PVIs.AddPVI(s, z);
            tr.Commit();
            return;
        }
        for (int i = pr.PVIs.Count - 2; i >= 1; i--) pr.PVIs.RemoveAt(i);
        var first = pr.PVIs[0]; var last = pr.PVIs[pr.PVIs.Count - 1];
        var (ns0, nz0) = pvi[0]; var (ns1, nz1) = pvi[^1];
        if (ns0 >= last.RawStation || (ns1 < last.RawStation && ns1 > first.RawStation)) { last.RawStation = ns1; first.RawStation = ns0; }
        else { first.RawStation = ns0; last.RawStation = ns1; }
        first.Elevation = nz0;
        last.Elevation = nz1;
        for (int k = 1; k + 1 < pvi.Count; k++) pr.PVIs.AddPVI(pvi[k].S, pvi[k].Z);
        if (pr.PVIs.Count != pvi.Count) throw new InvalidOperationException($"종단 PVI 수 다름({pr.PVIs.Count}/{pvi.Count}) — 안 바꿈");
        tr.Commit();
    }

    /// <summary>가이드안(공기밸브 · 이토 · 제수밸브 · 소화전 자리). 손으로 넣은 부속은 남긴다.</summary>
    /// <summary>
    /// 종단뷰를 저절로 놓을 자리 — 도면에 있는 모든 것(지도 · 원지반 · 노선)의 아래쪽 빈 곳.
    /// 노선 바로 아래에 놓으면 지도 · 항공사진 위에 겹쳐 알아볼 수 없다(JACK 1130 스샷).
    /// </summary>
    internal static Point3d AutoViewSpot(Database db, RouteData route)
    {
        var b = RouteBuilder.Build(db, route, needProfile: false);
        using var tr = db.TransactionManager.StartTransaction();
        var ext = ((Entity)tr.GetObject(b.AlignId, OpenMode.ForRead)).GeometricExtents;
        tr.Commit();
        double minX = ext.MinPoint.X, minY = ext.MinPoint.Y;
        try
        {
            db.UpdateExt(true);
            var lo = db.Extmin; var hi = db.Extmax;
            if (lo.X < hi.X && lo.Y < hi.Y && hi.Y - lo.Y < 1e7 && lo.Y < minY) minY = lo.Y;
        }
        catch { }
        // 주황 가이드(A1 종이) 한 장 높이 + 띄움
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
        return new Point3d(minX, minY - (SheetGeom.PaperH + SheetGeom.ModelGap) * f, 0);
    }

    /// <summary>
    /// PVI 선의 기준(관 하단 · 중심 · 상단)을 바꾼다 — 관은 제자리에 두고 PVI 선만 그 높이로 옮긴다.
    /// </summary>
    internal static string SetProfileRef(Document doc, RouteData route, int newRef)
    {
        var db = doc.Database;
        newRef = Math.Clamp(newRef, 0, 2);
        string name = newRef == 2 ? "관 상단" : newRef == 1 ? "관 중심" : "관 하단";
        if (newRef == route.Std.ProfileRef) return "PVI 선 = " + name;
        ObjectId pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
        if (pid.IsNull) { route.Std.ProfileRef = newRef; PipeStore.Save(db, route); return "PVI 선 = " + name; }
        var b = RouteBuilder.Build(db, route, needProfile: true);          // 관 하단 선(지금 기준으로 내린 것)
        route.Std.ProfileRef = newRef;
        double staMax = Math.Max(b.StaBase, b.StaEnd - 1e-4);
        var pvi = b.Ctx.Profile.Pvi.Select(p => (S: Math.Clamp(p.S + b.StaBase, b.StaBase, staMax), Z: p.Z + route.Std.RefDrop(route.PipeAt(p.S)))).ToList();
        ReplacePvis(db, pid, pvi);
        PipeStore.Save(db, route);
        ProfileStyles.Apply(db, route);          // 관 중심이면 PVI 선을 감춘다
        return $"PVI 선 = {name}(관은 제자리 · PVI {pvi.Count}개 옮김)";
    }

    /// <summary>종단뷰 → 장 번호(0부터 · 측점 순). 한 장을 여러 뷰로 나눈 곳(표고 단차)은 같은 번호.</summary>
    internal static Dictionary<ObjectId, int> ViewSheets(Database db, RouteData route)
    {
        var res = new Dictionary<ObjectId, int>();
        var hs = route.ProfileViewHandles.Count > 0 ? route.ProfileViewHandles : new List<string> { route.ProfileViewHandle };
        bool known = route.ProfileViewSheets.Count == hs.Count;
        for (int i = 0; i < hs.Count; i++)
        {
            ObjectId id = CivilUtil.FromHandle(db, hs[i]);
            if (!id.IsNull && !id.IsErased && !res.ContainsKey(id)) res[id] = known ? route.ProfileViewSheets[i] : i;
        }
        return res;
    }

    /// <summary>장마다의 종단뷰 묶음(장 순 · 묶음 안은 저장한 순서 = 측점 순).</summary>
    internal static List<List<ObjectId>> SheetViews(Database db, RouteData route)
        => ViewSheets(db, route).GroupBy(kv => kv.Value).OrderBy(g => g.Key).Select(g => g.Select(kv => kv.Key).ToList()).ToList();

    /// <summary>그 노선의 종단뷰들(장마다 하나 · 왼쪽부터). 지워진 것은 뺀다.</summary>
    internal static List<ObjectId> ProfileViews(Database db, RouteData route)
    {
        var res = new List<ObjectId>();
        IEnumerable<string> hs = route.ProfileViewHandles.Count > 0 ? route.ProfileViewHandles : new[] { route.ProfileViewHandle };
        foreach (string h in hs)
        {
            ObjectId id = CivilUtil.FromHandle(db, h);
            if (!id.IsNull && !id.IsErased && !res.Contains(id)) res.Add(id);
        }
        return res;
    }

    /// <summary>종단도 한 장에 담는 측점 구간들 — 가로 축척과 A1 가이드 폭으로 나눈다(종평면도의 장 나눔과 같은 규칙).</summary>
    internal static List<(double A, double B)> ProfileSheetRanges(RouteData route, double s0, double s1)
    {
        // 한 장의 길이 = 그림 자리 폭 − 오른쪽 칸(키맵 · 범례 · 노트) − 왼쪽(축척 화살표 · 띠 표 제목칸) − 오른쪽 여유, 측점 간격의 배수로 내림
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0, iv = route.Std.StationInterval;
        double room = (SheetGeom.DrawR - SheetGeom.KeyColMm - ProfileMarks.HeadMm - 4 - SheetGeom.Pad) * f;
        double n = iv > 0 ? Math.Floor(room / iv + 1e-9) : 0;
        return PlanSheets.Ranges(s0, s1, n >= 1 ? n * iv : room);
    }

    /// <summary>
    /// 평면 조각을 끊는 기준(JACK 1130 2D 샘플): 노선이 평면 자리(띠) 안에 머무는 동안은 끊지 않는다 — 굽은 채로 한 조각.
    /// 종단 측점과 위아래로 맞추거나 조각을 늘이는 일은 하지 않는다(그 한도를 풀어 둔다). 띠 가운데에서 높이의 36 % 넘게 벗어나면 그 앞에서 끊는다.
    /// </summary>
    internal static StripRule PlanRule() => new() { AlignTolMm = 1e9, MaxStretch = 0.45, MaxOffset = 0.36, MinPieceMm = 60 };

    /// <summary>평면 자리의 높이(종이 mm).</summary>
    internal static double PlanBandMm(RouteData route) => Math.Clamp(route.Std.PlanBandMm > 0 ? route.Std.PlanBandMm : 140, 60, 300);

    /// <summary>
    /// ★[JACK 1130 «종평면도를 위해 노선을 가상 경계로 쪼개야 · 키맵»] 평면 조각(장마다 여러 개)의 모형 좌표 테두리 —
    /// 조각 = 현(시작 → 끝)을 따라 놓은 띠(높이 = 평면 자리 ÷ 폭 맞춤), 조각과 조각이 만나는 끝은 꺾인 각의 이등분선으로 자른다(서로 딱 맞물린다).
    /// </summary>
    internal static List<List<Point2d[]>> PiecePolygons(List<List<StripPiece>> sheets, double f, double bandMm)
    {
        var flat = sheets.SelectMany(x => x).ToList();
        var polys = new List<Point2d[]>();
        double Ang(StripPiece p) => Math.Atan2(p.By - p.Ay, p.Bx - p.Ax);
        for (int i = 0; i < flat.Count; i++)
        {
            var p = flat[i];
            double len = Math.Max(1e-9, Math.Sqrt((p.Bx - p.Ax) * (p.Bx - p.Ax) + (p.By - p.Ay) * (p.By - p.Ay)));
            double ux = (p.Bx - p.Ax) / len, uy = (p.By - p.Ay) / len, nx = -uy, ny = ux;
            double hh = bandMm * f / 2, maxRec = 0.45 * len;
            double Cut(int a, int c) => Math.Clamp(Math.Tan(Math.Clamp(Math.IEEERemainder(Ang(flat[c]) - Ang(flat[a]), 2 * Math.PI), -2.6, 2.6) / 2) * hh, -maxRec, maxRec);
            // 직선으로 끊는다(JACK 1130) — 이등분선 자르기는 쓰지 않는다. 꺾이는 곳에서 이웃 네모와 겹치거나 벌어진다(평면을 일자로 펴서 놓기 때문)
            const bool Mitre = true;      // 매치라인 = 앞뒤 조각이 돌아간 각의 이등분선(직선) — 배치탭의 비스듬한 매치라인과 같은 선
            double tin = Mitre && i > 0 ? Cut(i - 1, i) : 0, tout = Mitre && i + 1 < flat.Count ? Cut(i, i + 1) : 0;
            double om = (p.OffMinM + p.OffMaxM) / 2;       // 노선이 띠의 가운데에 오게 옮긴 만큼(배치탭 뷰포트와 같게)
            Point2d P(double bx, double by, double side, double along) => new(bx + nx * (hh * side + om) + ux * along, by + ny * (hh * side + om) + uy * along);
            polys.Add(new[]
            {
                P(p.Ax, p.Ay, -1, -tin), new Point2d(p.Ax, p.Ay), P(p.Ax, p.Ay, 1, tin),
                P(p.Bx, p.By, 1, -tout), new Point2d(p.Bx, p.By), P(p.Bx, p.By, -1, tout),
            });
        }
        var res = new List<List<Point2d[]>>();
        int at = 0;
        foreach (var sh in sheets) { res.Add(polys.GetRange(at, sh.Count)); at += sh.Count; }
        return res;
    }

    /// <summary>
    /// ★[JACK 1130 «종단 만들기 하면 부지정지처럼 원하는 위치를 찍으면 나오게 · 주황색 가이드 도곽 안에 들어오게 · 축척으로 도면 분리»]
    /// 찍은 자리(첫 장 주황 가이드의 왼쪽 아래)부터 왼쪽 → 오른쪽으로 장을 놓는다. 장 = A1 종이(841 × 594 mm × 가로 축척)이고,
    /// 장마다 그 측점 구간만 보이는 Civil 종단뷰를 하나씩 만든다(설계 종단은 하나 — 어느 장에서든 PVI 를 끌 수 있다).
    /// 주황 가이드 · 축 · 띠 표 · 곡관 라벨은 <see cref="ProfileMarks"/> 가 뷰 자리에 맞춰 그린다.
    /// </summary>
    /// <summary>자동 가로 축척 — 노선이 한 장에 들어가는 가장 큰 그림(1:200 · 250 · 500 · 1000) · 안 들어가면 1:1000(여러 장).</summary>
    internal static double AutoHScale(RouteData route, double length)
    {
        double roomMm = SheetGeom.DrawR - SheetGeom.KeyColMm - ProfileMarks.HeadMm - 4 - SheetGeom.Pad;
        foreach (double h in new[] { 200.0, 250, 500, 1000 }) if (length <= roomMm * h / 1000.0 + 1e-6) return h;
        return 1000;
    }

    /// <summary>한 장의 표고 범위(지반 · 관) — 1 m 여유 · 정수.</summary>
    private static (double Lo, double Hi) SheetElev(Built b, RouteData route, ProfileLine line, double ra, double rb, double roomM = 0)
    {
        double zLo = double.MaxValue, zHi = double.MinValue;
        void See(double sv)
        {
            double g = b.Ground.At(sv), p = line.At(sv);
            zLo = Math.Min(zLo, Math.Min(g, p)); zHi = Math.Max(zHi, Math.Max(g, p + route.PipeAt(sv).Od));
        }
        See(ra); See(rb);
        foreach (var p in b.Ground.Points()) if (p.X > ra && p.X < rb) See(p.X);
        foreach (var p in line.Pvi) if (p.S > ra && p.S < rb) See(p.S);
        return (Math.Floor(zLo - 1.0 - roomM), Math.Ceiling(zHi + 1.0));
    }

    /// <summary>
    /// ★[JACK 1201 스샷 «한 장에서 구배가 급하면 중간에 축척 바를 다시 넣어 새 종단이 이어서 나오게»]
    /// 한 장의 측점 구간 [ra, rb] 를 표고 범위가 heightM 안에 드는 조각들로 나눈다(측점 간격의 눈금에서만 끊는다). 못 나누면 null.
    /// </summary>
    private static List<(double A, double B, double Lo, double Hi)>? SplitByRelief(Built b, RouteData route, ProfileLine line, double ra, double rb, double heightM, double roomM, double minLen, int maxPieces)
    {
        var res = new List<(double, double, double, double)>();
        var (l0, h0) = SheetElev(b, route, line, ra, rb, roomM);
        if (h0 - l0 <= heightM + 1e-6) { res.Add((ra, rb, l0, h0)); return res; }
        double iv = route.Std.StationInterval > 0 ? route.Std.StationInterval : 20;
        var ticks = new List<double>();
        for (double t = Math.Ceiling((ra + 1e-6) / iv) * iv; t < rb - 1e-6; t += iv) ticks.Add(t);
        ticks.Add(rb);
        double a = ra;
        while (a < rb - 1e-6)
        {
            double best = double.NaN, bl = 0, bh = 0;
            foreach (double t in ticks)
            {
                if (t <= a + 1e-6) continue;
                if (t < a + minLen - 1e-6 && t < rb - 1e-6) continue;
                var (lo, hi) = SheetElev(b, route, line, a, t, roomM);
                if (hi - lo > heightM + 1e-6) break;
                best = t; bl = lo; bh = hi;
            }
            if (double.IsNaN(best) || res.Count >= maxPieces) return null;
            // 끝에 너무 짧은 꼬리가 남지 않게 한 눈금 물린다
            if (best < rb - 1e-6 && rb - best < minLen)
            {
                double back = ticks.Where(t => t > a + minLen - 1e-6 && rb - t >= minLen - 1e-6 && t < best).DefaultIfEmpty(double.NaN).Max();
                if (!double.IsNaN(back)) { best = back; (bl, bh) = SheetElev(b, route, line, a, best, roomM); }
            }
            res.Add((a, best, bl, bh));
            a = best;
        }
        return res;
    }

    /// <summary>종단 자리의 높이(종이 mm) — 띠 표 위에서 평면 자리 아래까지. 그래프와 라벨이 이 안에 들어가야 한다.</summary>
    internal static double ProfileSpaceMm(RouteData route) => SheetGeom.ContentT - SheetGeom.Pad - PlanBandMm(route) - SheetGeom.PlanGap / 2 - ProfileMarks.BaseMm;

    /// <summary>자가 시험용 — 라벨 높이를 빼고 표고 차만으로 끊는 경우를 본다(시험 지형은 라벨 높이와 표고 차가 같은 축척에서 걸려 끊기는 경우가 따로 안 나온다).</summary>
    internal static bool LabelsOffForTest;

    /// <summary>라벨 지시선들(측점 · 선반 수 · 긴 선반 · 측점 글 길이) — 그리는 쪽(ProfileMarks)과 같은 묶음 규칙(0.5 m 안 = 한 지시선).</summary>
    internal static List<(double Sta, int Count, bool Long, int StaLen)> LabelStems(RouteData route, Built b, ProfileLine line)
    {
        var res = new List<(double, int, bool, int)>();
        try
        {
            var marks = new List<(double Sta, bool Long)>();
            foreach (var m in DH.Pipe.Core.Fitting.BendLabel.List(route, b.Ctx.Plan, line)) marks.Add((m.Sta, m.Pieces.Length > 1));
            foreach (var a in route.Appts) marks.Add((a.Sta, false));
            marks.Sort((p, q) => p.Sta.CompareTo(q.Sta));
            double iv = route.Std.StationInterval > 0 ? route.Std.StationInterval : 20;
            int i = 0;
            while (i < marks.Count)
            {
                int j = i;
                while (j + 1 < marks.Count && Math.Abs(marks[j + 1].Sta - marks[i].Sta) < 0.5) j++;
                bool lng = false;
                for (int k = i; k <= j; k++) lng |= marks[k].Long;
                res.Add((marks[i].Sta, j - i + 1, lng, ("No." + StationPlan.Name(marks[i].Sta, iv)).Length));
                i = j + 1;
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[종단] 라벨 높이 셈 — " + ex.Message); }
        return res;
    }

    /// <summary>
    /// 그 조각들 · 그 축척으로 라벨을 세웠을 때의 맨 위(그래프 바닥에서 종이 mm) — 라벨이 없으면 0.
    /// 조각들은 한 장 안에 가로로 이어져 있다(시작 측점 sheetA 에서부터 가로 축척대로).
    /// </summary>
    internal static double LabelTopMm(List<(double Sta, int Count, bool Long, int StaLen)> stems, Built b, List<(double A, double B, double Lo, double Hi)> parts, double sheetA, double hs, double vs)
    {
        var list = new List<DH.Pipe.Core.Profile.LabelStack.Stem>();
        foreach (var st in stems)
        {
            double sv = Math.Clamp(st.Sta, b.S0, b.S1);
            int pi = parts.FindIndex(p => sv >= p.A - 1e-6 && sv <= p.B + 1e-6);
            if (pi < 0) continue;
            double g = b.Ground.At(sv);
            if (double.IsNaN(g)) continue;
            list.Add(new((sv - sheetA) * 1000.0 / hs, (g - parts[pi].Lo) * 1000.0 / vs, st.Count, st.StaLen, st.Long));
        }
        if (list.Count == 0) return 0;
        return DH.Pipe.Core.Profile.LabelStack.Tops(list).Max();
    }

    /// <summary>
    /// ★[JACK 1202 «그 뒤 뭔가 추가되면 그냥 넘어가게 두고 · 넘어가는 것은 프로그램이 인식해 축척 적용 단추가 바뀌고 깜박»]
    /// 지금 설계(라벨 · 관 · 지반)가 지난번에 그린 종단 자리를 얼마나 넘는가(종이 mm · 0 = 안 넘음). 도면은 건드리지 않는다.
    /// </summary>
    internal static double ScaleOverMm(RouteData route, Built b, ProfileLine line)
    {
        try
        {
            if (route.ProfileViewSpans.Count == 0 || route.ProfileSheetScale is not { Length: 2 } sc) return 0;
            double hs = Math.Max(1, sc[0]), vs = Math.Max(1, sc[1]);
            double spaceMm = ProfileSpaceMm(route);
            var stems = LabelStems(route, b, line);
            double over = 0;
            foreach (var grp in route.ProfileViewSpans.Where(q => q.Length >= 6).GroupBy(q => (int)q[4]))
            {
                var parts = grp.Select(q => (A: q[0], B: q[1], Lo: q[2], Hi: q[3])).ToList();
                over = Math.Max(over, LabelTopMm(stems, b, parts, grp.First()[5], hs, vs) - spaceMm);
                // 관 · 지반이 그 뷰의 표고 범위를 벗어났는가
                foreach (var p in parts)
                {
                    var (lo, hi) = SheetElev(b, route, line, p.A, p.B, SpanRowsMm * vs / 1000.0);
                    over = Math.Max(over, Math.Max(p.Lo - lo, hi - p.Hi) * 1000.0 / vs);
                }
            }
            return Math.Max(0, over);
        }
        catch (System.Exception ex) { PipeLog.Line("[종단] 넘침 셈 — " + ex.Message); return 0; }
    }

    /// <summary>종단 그래프 바닥에서 관경 · 공법 구간 표기 두 줄이 차지하는 높이(종이 mm).</summary>
    internal const double SpanRowsMm = 18;

    /// <summary>곡관 라벨이 설 자리(종이 mm) — 종단 자리 높이를 따질 때 그래프 위에 남기는 몫.</summary>
    internal const double LabelRoomMm = 60;

    internal static int MakeViews(Database db, RouteData route, Built b, ProfileLine line, Point3d at, StringBuilder log)
    {
        var cdoc = CivilApp.CivilDocument.GetCivilDocument(db);
        double s0 = Math.Max(b.S0, line.S0), s1 = Math.Min(b.S1, line.S1);
        // ★[JACK 1130 «축척에 자동 모드 · 평면 높이에 따라 종단 세로가 줄어들어야 — 한없이 높아지면 안 되는 경계»]
        //   종단 자리 = 띠 표 위 ~ 평면 자리 아래. 그래프(표고 범위 ÷ 세로 축척) + 라벨 몫이 그 안에 들어가야 한다.
        //   자동: 가로 = 한 장에 들어가는 가장 큰 그림(아니면 1:1000) · 세로 = 1:200 부터 들어갈 때까지 줄인다
        //   수동: 넣은 세로 축척이 종단 자리를 넘으면 들어가는 축척까지 줄이고 알린다
        if (route.Std.ScaleAuto) route.Std.ProfileHScale = AutoHScale(route, s1 - s0);
        var ranges = ProfileSheetRanges(route, s0, s1);
        if (ranges.Count == 0) { log.AppendLine("종단뷰 못 만듦 — 종단 범위 없음"); return 0; }
        // 장마다의 조각(측점 구간 · 표고 범위 · 장 번호) — 표고 차가 종단 자리보다 크면 먼저 중간에 축을 다시 세워 나눠 보고, 그래도 안 되면 세로 축척을 줄인다
        var segs = new List<(double A, double B, double Lo, double Hi, int Sheet, double SheetA)>();
        {
            // 넣은 세로 축척(없으면 지금 축척)에서 시작한다 — 지난번에 줄여 그렸어도 다시 넣은 값부터 본다
            double asked = Math.Max(1, route.Std.ProfileVAsked > 0 ? route.Std.ProfileVAsked : route.Std.ProfileVScale), start = route.Std.ScaleAuto ? 200 : asked;
            // 끊는 곳의 한도: 0 = 안 끊음 · BreaksFree 이상 = 한도 없음(넣은 축척을 지킴) · 자동은 2곳까지
            int maxBreaks = Math.Clamp(route.Std.ProfileBreaks, 0, Standards.BreaksFree);
            if (route.Std.ScaleAuto) maxBreaks = Math.Min(maxBreaks, 2);
            double hs1 = Math.Max(1, route.Std.ProfileHScale);
            double spaceMm = ProfileSpaceMm(route);
            // ★[JACK 1202 «라벨 자리는 프로그램이 미리 정하지 말고 만들 때 · 축척 적용할 때 기준으로 계산»]
            //   전에는 «종이 60 mm 안에 모인 라벨 수 × 10.5 + 42 mm»를 미리 비워 뒀다 — 라벨은 부채꼴로 옆으로 퍼져 그만큼 높이 안 쌓이므로
            //   빈 띠가 남고 그래프가 낮아져 필요 없이 여러 번 끊겼다. 이제는 그 축척 · 그 조각으로 라벨을 실제로 세워 본 높이만큼만 비운다.
            var stems0 = LabelsOffForTest ? new List<(double Sta, int Count, bool Long, int StaLen)>() : LabelStems(route, b, line);
            double availMm = spaceMm;
            bool Plan(double v, int breaks)
            {
                segs.Clear();
                double room = SpanRowsMm * v / 1000.0;
                for (int k = 0; k < ranges.Count; k++)
                {
                    // 조각 하나가 가질 수 있는 표고 범위(heightM)를 종단 자리 전부에서 시작해, 세워 본 라벨이 넘는 만큼씩만 줄여 간다.
                    //   줄일 때는 «지금 조각들 가운데 가장 높은 것»에서 뺀다 — 그래프는 들어가는데 라벨만 넘칠 때도 조각이 실제로 낮아지게(끊기게)
                    double heightM = spaceMm * v / 1000.0;
                    List<(double A, double B, double Lo, double Hi)>? got = null;
                    for (int tries = 0; tries < 60; tries++)
                    {
                        if (heightM <= 0.5) return false;
                        List<(double A, double B, double Lo, double Hi)>? parts;
                        var (lo, hi) = SheetElev(b, route, line, ranges[k].A, ranges[k].B, room);
                        if (hi - lo <= heightM + 1e-6) parts = new() { (ranges[k].A, ranges[k].B, lo, hi) };
                        else
                        {
                            if (breaks <= 0) return false;
                            // 넣은 축척을 지키고 필요한 만큼 끊는다 — 측점 한 간격(종이 20 mm 이상)조차 안 들어갈 때만 못 나눈다
                            parts = SplitByRelief(b, route, line, ranges[k].A, ranges[k].B, heightM, room, Math.Max(route.Std.StationInterval > 0 ? route.Std.StationInterval : 20, 0.02 * hs1), breaks + 1);
                            if (parts == null) return false;
                        }
                        double over = LabelTopMm(stems0, b, parts, ranges[k].A, hs1, v) - spaceMm;
                        if (over <= 0.5) { got = parts; break; }
                        // 표고 범위는 1 m 단위다 → 가장 높은 조각이 1 m 라도 낮아지게 한 칸씩 조인다(넘친 만큼 한꺼번에 줄이면 필요 이상으로 줄어 못 끊는 수가 있다)
                        heightM = Math.Min(heightM, parts.Max(p => p.Hi - p.Lo)) - 0.5;
                    }
                    if (got == null) return false;
                    // 한 장의 조각들은 같은 높이의 그래프로(위 끝이 나란하게)
                    double hc = got.Max(p => p.Hi - p.Lo);
                    foreach (var p in got) segs.Add((p.A, p.B, p.Lo, got.Count > 1 ? p.Lo + hc : p.Hi, k, ranges[k].A));
                }
                return true;
            }
            double pick = start;
            // 넣은 축척이 한도 안에 안 들어갈 때: 한도 없이 끊으면 몇 곳인지(결과 줄에 알린다) · −1 = 끊어도 안 들어감
            int need = -1;
            if (!Plan(pick, maxBreaks))
            {
                if (!route.Std.ScaleAuto && Plan(asked, Standards.BreaksFree)) need = segs.Count - ranges.Count;
                // ★[JACK 1202 스샷 «세로 200 은 200 으로 나오는데 100 은 250 으로 나와»] 축척을 줄여 볼 때도 끊기(단차)를 함께 쓴다 —
                //   전에는 줄인 축척에서는 안 끊고 통째로만 재서, 1:200(두 곳 끊으면 들어감)을 건너뛰고 1:250 으로 갔다
                bool fit = false;
                foreach (double v in new[] { 100.0, 125, 150, 200, 250, 300, 400, 500, 600, 800, 1000, 1500, 2000, 3000, 5000 })
                {
                    if (v <= start + 1e-9 || !Plan(v, maxBreaks)) continue;
                    pick = v; fit = true; break;
                }
                if (!fit) { pick = 5000; segs.Clear(); for (int k = 0; k < ranges.Count; k++) { var (lo, hi) = SheetElev(b, route, line, ranges[k].A, ranges[k].B, SpanRowsMm * pick / 1000.0); segs.Add((ranges[k].A, ranges[k].B, lo, hi, k, ranges[k].A)); } }
            }
            int cutN = segs.Count - ranges.Count;
            // ---- 결과 한 줄(패널에 그대로 보인다): 넣은 축척이 어떻게 됐는지 · 왜 · 지키려면
            string note;
            if (route.Std.ScaleAuto) note = $"자동 → 세로 1:{pick:0}" + (cutN > 0 ? $" · {cutN}곳 끊어 이음" : "");
            else if (Math.Abs(pick - asked) <= 1e-6) note = $"세로 1:{pick:0} 그대로" + (cutN > 0 ? $" · {cutN}곳 끊어 이음" : "");
            else
            {
                string why = need < 0 ? $"1:{asked:0} 은 끊어도 안 들어감" : maxBreaks <= 0 ? $"1:{asked:0} 은 {need}곳 끊어야 들어감(지금 = 안 끊음)" : $"1:{asked:0} 은 {need}곳 끊어야 들어감(지금 = {maxBreaks}곳까지)";
                note = $"세로 1:{asked:0} → 1:{pick:0}" + (cutN > 0 ? $" · {cutN}곳 끊어 이음" : "") + " — " + why;
                log.AppendLine($"세로 축척 1:{asked:0} → 1:{pick:0} — {why} · 종단 자리 {availMm:0} mm");
            }
            route.ProfileScaleNote = note;
            route.Std.ProfileVScale = pick;
            if (cutN > 0) log.AppendLine($"표고 차가 커서 종단을 {cutN}곳에서 끊어 축을 다시 세움");
        }
        double hs = Math.Max(1, route.Std.ProfileHScale), vs = Math.Max(1, route.Std.ProfileVScale), f = hs / 1000.0, ev = hs / vs;
        var made = new List<ObjectId>();
        try
        {
            ObjectId bandSet = ObjectId.Null;
            try
            {
                // 띠(편경사 · 종단 기하 · 평면 기하 …)가 없는 빈 띠 묶음 — Civil 기본 띠는 관로 종단에 쓸모가 없다. 띠 표는 우리가 그린다
                var bands = cdoc.Styles.ProfileViewBandSetStyles;
                bandSet = bands.Contains("DHP-띠 없음") ? bands["DHP-띠 없음"] : bands.Add("DHP-띠 없음");
            }
            catch (System.Exception ex) { PipeLog.Line("[종단] 빈 띠 묶음 못 만듦 → 기본으로 — " + ex.Message); }
            long stamp = DateTime.Now.Ticks / 10000000 % 100000;
            double staMax = Math.Max(b.StaBase, b.StaEnd - 1e-4);
            var spots = new List<(double X, double Y)>();
            for (int q = 0; q < segs.Count; q++)
            {
                var (ra, rb, zLo, zHi, k, sheetA) = segs[q];
                double ox = at.X + SheetGeom.OriginX(k, f), oy = at.Y;
                // 조각의 왼쪽 = 장의 그래프 왼쪽 + 장 시작에서 온 거리(가로는 1 m = 도면 1 단위)
                var target = new Point3d(ox + ProfileMarks.HeadMm * f + (ra - sheetA), oy + ProfileMarks.BaseMm * f, 0);
                spots.Add((target.X, target.Y));
                ObjectId vid = ObjectId.Null;
                string name = $"{b.AlignName}-종단뷰-{stamp}-{q + 1}";
                if (!bandSet.IsNull) try { vid = CivilDb.ProfileView.Create(cdoc, name, bandSet, b.AlignId, target); } catch (System.Exception ex) { PipeLog.Line("[종단] 빈 띠 묶음으로 못 만듦 → 기본으로 — " + ex.Message); }
                if (vid.IsNull) vid = CivilDb.ProfileView.Create(b.AlignId, target);
                made.Add(vid);
                using var tr = db.TransactionManager.StartTransaction();
                var pv = (CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForWrite);
                pv.LayerId = CivilUtil.EnsureLayer(db, tr, PipeLayers.View, 7);
                try
                {
                    pv.StationRangeMode = CivilDb.StationRangeType.UserSpecified;
                    double a = Math.Clamp(b.StaBase + ra, b.StaBase, staMax), e = Math.Clamp(b.StaBase + rb, b.StaBase, Math.Max(b.StaBase, b.StaEnd));
                    if (a >= pv.StationEnd) { pv.StationEnd = e; pv.StationStart = a; } else { pv.StationStart = a; pv.StationEnd = e; }
                }
                catch (System.Exception ex) { log.AppendLine($"종단 {k + 1}장: 측점 구간 못 정함 — {ex.Message}"); }
                try
                {
                    pv.ElevationRangeMode = CivilDb.ElevationRangeType.UserSpecified;
                    if (zLo >= pv.ElevationMax) { pv.ElevationMax = zHi; pv.ElevationMin = zLo; } else { pv.ElevationMin = zLo; pv.ElevationMax = zHi; }
                }
                catch (System.Exception ex) { PipeLog.Line($"[종단] {k + 1}장 표고 범위 — {ex.Message}"); }
                tr.Commit();
                // 가이드보다 높으면 알린다(띠 표 위 ~ 그림 자리 위 · 곡관 라벨이 설 90 mm 쯤은 남겨야 한다)
                double needMm = ProfileMarks.BaseMm + (zHi - zLo) * ev / f;      // 라벨 몫은 축척을 정할 때 실제 높이로 이미 따졌다
                if (needMm > ProfileSpaceMm(route) + ProfileMarks.BaseMm + 1e-6) log.AppendLine($"종단 {k + 1}장: 종단 자리보다 높음 → 세로 축척 1:{vs:0} 을 키울 것");
            }
            route.ProfileViewHandles = made.Select(CivilUtil.Handle).ToList();
            route.ProfileViewHandle = route.ProfileViewHandles[0];
            route.ProfileViewSheets = segs.Take(made.Count).Select(s => s.Sheet).ToList();
            route.ProfileViewSpans = segs.Take(made.Count).Select(s => new[] { s.A, s.B, s.Lo, s.Hi, (double)s.Sheet, s.SheetA }).ToList();
            route.ProfileSheetAt = new[] { at.X, at.Y };
            route.ProfileSheetScale = new[] { hs, vs };
            PipeStore.Save(db, route);
            ProfileStyles.Apply(db, route);           // 세로 과장이 뷰의 크기를 정한다 → 먼저 입히고 자리를 맞춘다
            // 뷰의 격자 왼쪽 아래(구간 시작 · 가장 낮은 표고)가 가이드 안의 정한 자리에 오게 옮긴다
            for (int k = 0; k < made.Count; k++)
            {
                try
                {
                    using var tr = db.TransactionManager.StartTransaction();
                    var pv = (CivilDb.ProfileView)tr.GetObject(made[k], OpenMode.ForWrite);
                    double x = 0, y = 0;
                    double tx = spots[k].X, ty = spots[k].Y;
                    if (pv.FindXYAtStationAndElevation(pv.StationStart, pv.ElevationMin, ref x, ref y) && (Math.Abs(tx - x) > 1e-6 || Math.Abs(ty - y) > 1e-6))
                        pv.TransformBy(Matrix3d.Displacement(new Vector3d(tx - x, ty - y, 0)));
                    tr.Commit();
                }
                catch (System.Exception ex) { PipeLog.Line($"[종단] {k + 1}장 자리 맞추기 — {ex.Message}"); }
            }
            PipeLog.Line($"[종단] «{route.Name}» 종단도 {ranges.Count}장(뷰 {made.Count}) · H 1:{hs:0} V 1:{vs:0} · 자리 ({at.X:0.#}, {at.Y:0.#})");
        }
        catch (System.Exception ex)
        {
            log.AppendLine("종단뷰 못 만듦 — " + ex.Message); PipeLog.Line("[종단] 종단뷰 실패 — " + ex);
            if (made.Count > 0 && route.ProfileViewHandles.Count == 0)
            {
                route.ProfileViewHandles = made.Select(CivilUtil.Handle).ToList();
                route.ProfileViewHandle = route.ProfileViewHandles[0];
                PipeStore.Save(db, route);
            }
        }
        return made.Count == segs.Count ? ranges.Count : made.Count;
    }

    /// <summary>
    /// ★[JACK 1130 «그걸 기반으로 종단면도도 작성되게»] 종평면도(배치탭)가 쓸 장 묶음을 주황 가이드 종단도에서 만든다 —
    /// 장 자리 · 측점 구간 · 측점의 가로 자리 · 평면 띠(종단 그림 위의 빈 자리). 종단도가 없거나 축척 · 노선 길이가 달라졌으면 먼저 다시 놓는다(PVI 는 그대로).
    /// 옛 «종단도면»(따로 그리던 그림)은 지운다.
    /// </summary>
    internal static (string Msg, SheetSet Set, PlanLine Plan, Point3d At) ProfileSheetSetFromViews(Document doc, RouteData route, Func<Point3d> fallbackAt)
    {
        var db = doc.Database;
        var b = RouteBuilder.Build(db, route, needProfile: true);
        var prof = b.Ctx.Profile;
        double hs = Math.Max(1, route.Std.ProfileHScale), vs = Math.Max(1, route.Std.ProfileVScale), f = hs / 1000.0;
        var set = new SheetSet { SheetW = SheetGeom.PaperW * f, SheetH = SheetGeom.PaperH * f, Scale = hs };
        set.PlanT = SheetGeom.ContentT - SheetGeom.Pad;
        set.PlanB = SheetGeom.DrawB + SheetGeom.Pad;
        if (prof.IsEmpty) return ("종단 없음", set, b.Ctx.Plan, Point3d.Origin);
        var want = ProfileSheetRanges(route, Math.Max(b.S0, prof.S0), Math.Min(b.S1, prof.S1));
        var views = ProfileViews(db, route);
        if (route.Std.ScaleAuto) { route.Std.ProfileHScale = AutoHScale(route, Math.Min(b.S1, prof.S1) - Math.Max(b.S0, prof.S0)); hs = route.Std.ProfileHScale; f = hs / 1000.0; set.Scale = hs; set.SheetW = SheetGeom.PaperW * f; set.SheetH = SheetGeom.PaperH * f; want = ProfileSheetRanges(route, Math.Max(b.S0, prof.S0), Math.Min(b.S1, prof.S1)); if (route.ProfileSheetScale is { Length: 2 } s0c) { route.Std.ProfileVScale = s0c[1]; vs = s0c[1]; } }
        var groups = SheetViews(db, route);
        bool stale = groups.Count != want.Count || route.ProfileSheetScale is not { Length: 2 } sc || Math.Abs(sc[0] - hs) > 1e-6 || Math.Abs(sc[1] - vs) > 1e-6;
        if (!stale)
        {
            using var tr0 = db.TransactionManager.StartTransaction();
            var got = groups.Select(g => g.Select(id => (CivilDb.ProfileView)tr0.GetObject(id, OpenMode.ForRead)).ToList())
                .Select(g => (A: g.Min(v => v.StationStart) - b.StaBase, B: g.Max(v => v.StationEnd) - b.StaBase)).OrderBy(q => q.A).ToList();
            for (int k = 0; k < want.Count; k++) if (Math.Abs(got[k].A - want[k].A) > 0.01 || Math.Abs(got[k].B - want[k].B) > 0.01) stale = true;
            tr0.Commit();
        }
        var log = new StringBuilder();
        string how = "있는 종단도";
        if (stale)
        {
            Point3d at0 = route.ProfileSheetAt is { Length: 2 } sp ? new Point3d(sp[0], sp[1], 0) : fallbackAt();
            if (views.Count > 0) EraseProfileView(db, route);
            MakeViews(db, route, b, prof, at0, log);
            hs = Math.Max(1, route.Std.ProfileHScale); vs = Math.Max(1, route.Std.ProfileVScale); f = hs / 1000.0;
            set.Scale = hs; set.SheetW = SheetGeom.PaperW * f; set.SheetH = SheetGeom.PaperH * f;
            how = views.Count > 0 ? "종단도 다시 놓음(축척 · 길이 바뀜)" : "종단도 새로 놓음";
        }
        ProfileMarks.Draw(doc, route);
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName("PROF", route.AlignHandle));        // 옛 «종단도면»
        var pvs = SheetViews(db, route).Select(g => g.Select(id => (CivilDb.ProfileView)tr.GetObject(id, OpenMode.ForRead)).OrderBy(v => v.StationStart).ToList()).OrderBy(g => g[0].StationStart).ToList();
        if (pvs.Count == 0) { tr.Commit(); return ("종단도 못 만듦 — " + log.ToString().Trim(), set, b.Ctx.Plan, Point3d.Origin); }
        var cells = new List<(double Gx, double Gy, double XL, double A, double B, double Top)>();
        foreach (var g in pvs)
        {
            // 한 장 = 뷰 하나 또는 여럿(표고 단차) — 왼쪽 아래는 첫 뷰 · 꼭대기는 가장 높은 뷰
            var pv = g[0];
            double xL = 0, yB = 0, xR = 0, yT = 0, top = double.MinValue;
            if (!pv.FindXYAtStationAndElevation(pv.StationStart, pv.ElevationMin, ref xL, ref yB)) continue;
            foreach (var v in g) if (v.FindXYAtStationAndElevation(v.StationEnd, v.ElevationMax, ref xR, ref yT)) top = Math.Max(top, yT);
            if (top == double.MinValue) continue;
            cells.Add((xL - ProfileMarks.HeadMm * f, yB - ProfileMarks.BaseMm * f, xL, pv.StationStart - b.StaBase, g[^1].StationEnd - b.StaBase, top));
        }
        if (cells.Count == 0) { tr.Commit(); return ("종단도 자리를 못 읽음", set, b.Ctx.Plan, Point3d.Origin); }
        // 종단 그림의 꼭대기 = 그래프 위 끝과 곡관 라벨 가운데 높은 쪽(장마다 그 가이드 안의 것만)
        var tops = cells.Select(c => c.Top).ToArray();
        var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
        string gname = ProfileMarks.Group(route);
        if (gd.Contains(gname))
            foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(gname), OpenMode.ForRead)).GetAllEntityIds())
            {
                try
                {
                    if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not Entity e) continue;
                    var x = e.GeometricExtents;
                    double cx = (x.MinPoint.X + x.MaxPoint.X) / 2;
                    for (int k = 0; k < cells.Count; k++)
                        if (cx >= cells[k].Gx && cx <= cells[k].Gx + set.SheetW) { tops[k] = Math.Max(tops[k], x.MaxPoint.Y); break; }
                }
                catch { }
            }
        tr.Commit();
        var at = new Point3d(cells[0].Gx, cells[0].Gy, 0);
        double tallest = 0;
        for (int k = 0; k < cells.Count; k++)
        {
            set.Origins.Add((cells[k].Gx - at.X, cells[k].Gy - at.Y));
            set.Ranges.Add((cells[k].A, cells[k].B));
            set.StaShift.Add(cells[k].XL - at.X - cells[k].A);
            tallest = Math.Max(tallest, (tops[k] - cells[k].Gy) / f);
        }
        set.Sheets = cells.Count;
        // 도곽 안 자리는 미리 정해져 있다: 평면 = 위쪽 PlanBandMm · 그 아래가 종단. 종단(라벨 포함)이 평면 자리로 올라오면 알린다
        double band = PlanBandMm(route);
        set.PlanB = set.PlanT - band;
        if (tallest > set.PlanB - SheetGeom.PlanGap / 2 + 1e-6)
            set.Notes.Add($"종단이 평면 자리를 {tallest - set.PlanB + SheetGeom.PlanGap / 2:0} mm 침범 → 세로 축척 1:{vs:0} 을 키우거나 평면 높이를 줄일 것");
        string msg = $"{how} {set.Sheets}장 · 평면 자리 {Math.Max(0, band):0} mm" + (log.Length > 0 ? " · " + log.ToString().Trim() : "");
        PipeLog.Line($"[종평면도] «{route.Name}» {msg}");
        return (msg, set, b.Ctx.Plan, at);
    }

    /// <summary>
    /// ★[JACK 1130 «목록을 누른 상태에서 자동 조정 — 허용 각도 안에 들어오게 노선을 수정»] 수직곡관(PVI) 하나를 규격 곡관 각에 맞춘다:
    /// 그 PVI 의 높이만 위 · 아래로 옮겨 꺾인 각이 규격 조합(11¼ · 22½ · 33¾ · 45 …)이 되게 한다. 가장 조금 옮기는 답을 고르고, 토피가 모자라지는 답은 버린다.
    /// 이웃 PVI 의 꺾인 각도 조금 바뀐다(목록의 색으로 바로 보인다).
    /// </summary>
    internal static string FixVerticalBend(Document doc, RouteData route, double sta)
    {
        var db = doc.Database;
        var b = RouteBuilder.Build(db, route, needProfile: true);
        var p = b.Ctx.Profile.Pvi;
        int i = -1;
        for (int k = 1; k + 1 < p.Count; k++) if (Math.Abs(p[k].S - sta) < 0.05) i = k;
        if (i < 0) throw new InvalidOperationException("그 자리에 PVI 없음(시점 · 종점은 못 맞춤)");
        double d1 = p[i].S - p[i - 1].S, d2 = p[i + 1].S - p[i].S, z0 = p[i].Z;
        double Ang(double z) => Math.Abs(Math.Atan((p[i + 1].Z - z) / d2) - Math.Atan((z - p[i - 1].Z) / d1)) * 180 / Math.PI;
        var pipe = route.PipeAt(p[i].S);
        double ground = b.Ground.At(p[i].S), cover = Math.Min(route.Std.CoverSmall, route.Std.CoverLarge);
        double best = double.NaN, bestT = 0;
        foreach (double t in DH.Pipe.Core.Fitting.BendLabel.Targets.Prepend(0.0))
        {
            foreach (int dir in new[] { -1, 1 })
            {
                double prev = Ang(z0) - t;
                for (double dz = 0.005; dz <= 2.0 + 1e-9; dz += 0.005)
                {
                    double cur = Ang(z0 + dir * dz) - t;
                    if (Math.Abs(prev) < 1e-9 || prev * cur <= 0)
                    {
                        // 이 5 mm 안에 답이 있다 → 반으로 좁힌다
                        double a = z0 + dir * (dz - 0.005), c = z0 + dir * dz;
                        for (int it = 0; it < 40; it++) { double m = (a + c) / 2; if ((Ang(a) - t) * (Ang(m) - t) <= 0) c = m; else a = m; }
                        double z = (a + c) / 2;
                        bool coverOk = ground - (z + pipe.Od) >= cover - 1e-6 || z <= z0;      // 내리는 쪽은 늘 됨 · 올리는 쪽은 토피를 지킬 때만
                        if (coverOk && (double.IsNaN(best) || Math.Abs(z - z0) < Math.Abs(best - z0))) { best = z; bestT = t; }
                        break;
                    }
                    prev = cur;
                }
            }
        }
        if (double.IsNaN(best)) throw new InvalidOperationException("못 맞춤 — 2 m 안에서 규격 각이 안 나옴(또는 토피 부족)");
        ObjectId pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var pr = (CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite);
            bool done = false;
            foreach (CivilDb.ProfilePVI v in pr.PVIs)
                if (Math.Abs(v.RawStation - (b.StaBase + p[i].S)) < 0.05) { v.Elevation = best + route.Std.RefDrop(pipe); done = true; break; }
            if (!done) throw new InvalidOperationException("Civil 종단에서 그 PVI 를 못 찾음");
            tr.Commit();
        }
        return $"PVI {(best - z0 >= 0 ? "+" : "")}{best - z0:0.000} m → 꺾인 각 {Ang(z0):0.0}° → {(bestT < 1e-9 ? "곧게(곡관 없음)" : DH.Pipe.Core.Fitting.BendLabel.Name(bestT) + "°")}";
    }

    /// <summary>밸브 · 소화전 기호의 색 — 제수 파랑(5) · 공기 청록(4) · 이토 초록(3) · 소화전 빨강(1).</summary>
    internal static short ApptColor(ApptKind k) => k switch { ApptKind.GateValve => 5, ApptKind.AirValve => 4, ApptKind.Drain => 3, _ => 1 };
    /// <summary>기호 안의 글 — JACK 1130: 제수밸브 J · 공기밸브 A · 이토밸브 D · 소화전 火.</summary>
    internal static string ApptTag(ApptKind k) => k switch { ApptKind.AirValve => "A", ApptKind.Drain => "D", ApptKind.GateValve => "J", _ => "火" };

    /// <summary>
    /// 밸브 · 소화전 기호 — ★[JACK 1130 «코드표 도면 안의 블록을 그대로 사용 · 원형 안에 기호 · 원형이 없는 블록은 꼭 원형을 넣어서»]
    /// 지하시설물 상수도 코드표의 블록(제수 SA200 · 공기 SA203 · 이토 SA202 · 소화전 SA119-1)을 원(반지름 2.9 mm) 안에 맞춰 넣는다.
    /// 블록에 원이 들어 있으면(공기 · 소화전) 그 원이 테두리, 없으면(제수 · 이토) 빨간 원을 둘러 준다. 블록을 못 들이면 원 + 글자(J · A · D · 火).
    /// </summary>
    internal static List<Entity> ApptRing(Database db, Point3d at, double f, ApptKind kind)
    {
        // 블록 이름 · 블록 안 그림의 가운데 · 가운데에서 가장 먼 점까지 · 원이 들어 있는가
        var (name, cx, cy, half, hasCircle) = kind switch
        {
            ApptKind.GateValve => ("SA200", 0.0, 0.0, 0.90, false),
            ApptKind.AirValve => ("SA203", 0.0, 0.0, 0.75, true),
            ApptKind.Drain => ("SA202", -0.41, 0.21, 0.78, false),
            _ => ("SA119-1", 0.0, 0.0, 1.35, true),
        };
        double rad = 2.9 * f, sc = (hasCircle ? rad : rad * 0.80) / half;
        var res = new List<Entity>();
        ObjectId bid = ProfileStyles.CodeBlock(db, name);
        if (!bid.IsNull) res.Add(new BlockReference(new Point3d(at.X - cx * sc, at.Y - cy * sc, 0), bid) { ScaleFactors = new Scale3d(sc) });
        if (!hasCircle || bid.IsNull) res.Add(new Circle(at, Vector3d.ZAxis, rad) { ColorIndex = 1 });
        if (bid.IsNull)
        {
            var t = new DBText { TextString = ApptTag(kind), Height = 2.6 * f, Position = at, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at, ColorIndex = 1 };
            res.Add(t);
        }
        return res;
    }

    /// <summary>종단뷰(모든 장)와 그 곡관 라벨 · 띠 표 · 가이드를 지운다(다시 만들 때 — 종단 · PVI 는 그대로).</summary>
    internal static void EraseProfileView(Database db, RouteData route)
    {
        using var tr = db.TransactionManager.StartTransaction();
        CivilUtil.EraseGroup(db, tr, ProfileMarks.Group(route));
        CivilUtil.EraseGroup(db, tr, ProfileMarks.BandGroup(route));
        foreach (ObjectId vid in ProfileViews(db, route)) tr.GetObject(vid, OpenMode.ForWrite).Erase();
        tr.Commit();
        route.ProfileViewHandle = "";
        route.ProfileViewHandles = new List<string>();
        route.ProfileViewSheets = new List<int>();
        PipeStore.Save(db, route);
    }

    /// <summary>종단도(모든 장의 주황 가이드)의 범위(화면을 그리로 옮길 때) — 없으면 null.</summary>
    internal static Extents3d? ProfileViewExtents(Database db, RouteData route)
    {
        var views = ProfileViews(db, route);
        if (views.Count == 0) return null;
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
        using var tr = db.TransactionManager.StartTransaction();
        try
        {
            Extents3d? all = null;
            foreach (ObjectId vid in views)
            {
                var pv = (CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
                double x = 0, y = 0;
                Extents3d e;
                if (pv.FindXYAtStationAndElevation(pv.StationStart, pv.ElevationMin, ref x, ref y))
                {
                    double ox = x - ProfileMarks.HeadMm * f, oy = y - ProfileMarks.BaseMm * f;
                    e = new Extents3d(new Point3d(ox, oy, 0), new Point3d(ox + SheetGeom.PaperW * f, oy + SheetGeom.PaperH * f, 0));
                }
                else e = pv.GeometricExtents;
                if (all == null) all = e; else { var u = all.Value; u.AddExtents(e); all = u; }
            }
            return all;
        }
        catch { return null; }
        finally { tr.Commit(); }
    }

    internal static string MakeGuide(Document doc, RouteData route, StringBuilder log)
    {
        var db = doc.Database;
        var b = RouteBuilder.Build(db, route);
        var manual = route.Appts.Where(a => !a.Auto).ToList();
        var auto = Guide.Make(b.Ctx.Profile, route);
        route.Appts = manual.Concat(auto).OrderBy(a => a.Sta).ToList();
        PipeStore.Save(db, route);
        var issues = ProfileCheck.Run(b.Ctx.Profile, b.Ground, route);
        foreach (var i in issues) log.AppendLine($"[{i.Kind}] No.{StationPlan.Name(i.StaFrom, route.Std.StationInterval)} {i.Text}");
        string msg = string.Join(" · ", Enum.GetValues<ApptKind>().Select(k => $"{Appurtenance.NameOf(k)} {auto.Count(a => a.Kind == k)}"));
        PipeLog.Line($"[가이드안] «{route.Name}» {msg} · 경고 {issues.Count}");
        return msg + (issues.Count > 0 ? $" · 경고 {issues.Count}" : "");
    }

    // ================================================================ ④ 구간
    /// <summary>[a, b] 를 새 공법 구간으로. 겹치는 옛 구간은 잘라 낸다.</summary>
    /// <summary>
    /// 새 경계가 이미 있는 경계(공법 · 관)에서 10 cm 안이면 그 자리에 맞춘다.
    /// 눈으로 «같은 점»을 찍어도 몇 mm ~ 몇 cm 어긋나는데, 그러면 같은 이름의 단면이 두 줄 나온다(2차 검토 낮음).
    /// </summary>
    internal static double SnapToBreak(RouteData route, double s)
    {
        double best = s, bestD = RouteEngine.NearBreak;
        void Try(double x) { double d = Math.Abs(x - s); if (d < bestD) { bestD = d; best = x; } }
        foreach (var m in route.Methods) { Try(m.StaFrom); Try(m.StaTo); }
        foreach (var r in route.Runs) { Try(r.StaFrom); Try(r.StaTo); }
        return best;
    }

    internal static void SetMethod(RouteData route, double a, double b, MethodSpan proto)
    {
        if (b < a) (a, b) = (b, a);
        a = SnapToBreak(route, a);
        b = SnapToBreak(route, b);
        if (b - a < 0.01) throw new InvalidOperationException("구간 길이 0");
        var keep = new List<MethodSpan>();
        foreach (var m in route.Methods)
        {
            if (m.StaTo <= a + 1e-6 || m.StaFrom >= b - 1e-6) { keep.Add(m); continue; }     // 안 겹침
            if (m.StaFrom < a - 1e-6) { var left = m.Clone(); left.StaTo = a; keep.Add(left); }
            if (m.StaTo > b + 1e-6) { var right = m.Clone(); right.StaFrom = b; keep.Add(right); }
        }
        var span = proto.Clone();
        span.StaFrom = a;
        span.StaTo = b;
        keep.Add(span);
        route.Methods = keep.OrderBy(m => m.StaFrom).ToList();
    }

    /// <summary>[a, b] 의 관을 바꾼다. 관 구간은 빈틈없이 이어지게 유지한다.</summary>
    internal static void SetRun(RouteData route, double a, double b, PipeSpec pipe, double length)
    {
        if (b < a) (a, b) = (b, a);
        if (route.Runs.Count == 0) route.Runs.Add(new PipeRun { StaFrom = 0, StaTo = length, Pipe = PipeCatalog.Make("DCIP", 300) });
        a = Math.Max(0, SnapToBreak(route, a));
        b = Math.Min(length, SnapToBreak(route, b));
        if (b - a < 0.01) throw new InvalidOperationException("구간 길이 0");
        var keep = new List<PipeRun>();
        foreach (var r in route.Runs)
        {
            if (r.StaTo <= a + 1e-6 || r.StaFrom >= b - 1e-6) { keep.Add(r); continue; }
            if (r.StaFrom < a - 1e-6) keep.Add(new PipeRun { StaFrom = r.StaFrom, StaTo = a, Pipe = r.Pipe.Clone() });
            if (r.StaTo > b + 1e-6) keep.Add(new PipeRun { StaFrom = b, StaTo = r.StaTo, Pipe = r.Pipe.Clone() });
        }
        keep.Add(new PipeRun { StaFrom = a, StaTo = b, Pipe = pipe.Clone() });
        route.Runs = keep.OrderBy(r => r.StaFrom).ToList();
    }

    // ================================================================ ⑤ 도면
    internal static string DrawXsec(Document doc, RouteData route, Point3d at)
    {
        var db = doc.Database;
        var c = Compute(db, route);
        var secs = c.Sections();
        var keys = SectionDrawing.TableKeys(secs);
        var set = SectionDrawing.Sheets(secs, keys, route.Std.DepthLimit, route.Std.XsecScale, route.Name, route.XsecTable);
        using var tr = db.TransactionManager.StartTransaction();
        string g = CivilUtil.GroupName("XSEC", route.AlignHandle);
        int old = CivilUtil.EraseGroup(db, tr, g);
        var ids = DrawWriter.Write(db, tr, set.Draw, "횡단", at, route.Std.XsecScale);
        CivilUtil.MakeGroup(db, tr, g, ids, route.Name + " 횡단면도");
        tr.Commit();
        int bad = secs.Count(s => !s.Ok);
        string msg = $"횡단도 {set.Sheets}장 · 단면 {set.Cells}개" + (bad > 0 ? $" · 못 만든 단면 {bad}" : "") + (set.Notes.Count > 0 ? " · " + string.Join(" · ", set.Notes) : "")
            + (c.Notes.Count > 0 ? " · " + string.Join(" · ", c.Notes) : "");
        PipeLog.Line($"[횡단도] «{route.Name}» {msg} · 객체 {ids.Count}(옛 것 {old} 지움) · 축척 1:{route.Std.XsecScale:0}");
        return msg;
    }

    internal static string DrawProfileSheet(Document doc, RouteData route, Point3d at) => DrawProfileSheetSet(doc, route, at).Msg;

    /// <summary>
    /// 종단 장을 모형 공간에 그리고(옛 것은 지움) 그 장 묶음(측점 구간 · 측점의 가로 자리 · 평면 띠)과 평면 노선을 돌려준다 —
    /// 도면화가 이 묶음으로 «평면 및 종단면도»의 위 평면을 아래 종단에 맞춘다.
    /// </summary>
    internal static (string Msg, SheetSet Set, PlanLine Plan) DrawProfileSheetSet(Document doc, RouteData route, Point3d at)
    {
        var db = doc.Database;
        var c = Compute(db, route);
        var input = new ProfileDrawing.Input
        {
            Title = route.Name, Ground = c.B.Ground, Line = c.B.Ctx.Profile, Route = route,
            Stations = c.Rows.Select(r => r.Sta).ToList(), Spans = c.Sum.Spans, Pipes = c.Sum.Pipes,
        };
        // 지층선 · 수위선 — 셈(RouteEngine.InputAt)과 같은 차례로 고른다(그림과 수량이 달라지지 않게):
        //   층 = 관로 지층 창의 보링공(층 값이 있을 때) → 지층면(노선을 따라 뜬다) → 없으면 «땅속 값»으로 그린다
        //   수위 = 보링공의 수위(값이 있을 때) → 지하수위 면 → 없으면 «땅속 값»의 수위로 그린다
        string strataNote = "";
        var bore = c.B.Ctx.Bore;
        Pl? boreWater = null;
        if (bore != null)
        {
            var (layers, water) = bore.Along(c.B.Ctx.Plan, c.B.Ground);
            if (bore.HasLayers) foreach (var ly in layers.Where(x => x.Show)) input.Strata.Add((ly.Name, new List<Pl> { ly.Top }));
            boreWater = water;
            strataNote = $" · 보링공 {bore.Holes}";
        }
        if (bore == null || !bore.HasLayers)
        {
            foreach (var ly in c.B.Ctx.Strata.Where(x => x.Show)) input.Strata.Add((ly.Name, RouteEngine.SurfaceAlong(c.B.Ctx.Plan, ly.Tin)));
            if (c.B.Ctx.Strata.Count > 0) strataNote += $" · 지층면 {c.B.Ctx.Strata.Count}";
        }
        input.StrataGiven = (bore != null && bore.HasLayers) || c.B.Ctx.Strata.Count > 0;
        if (boreWater != null) input.Water = new List<Pl> { boreWater };
        else if (c.B.Ctx.WaterTin != null) input.Water = RouteEngine.SurfaceAlong(c.B.Ctx.Plan, c.B.Ctx.WaterTin);
        // 장마다 측점 구간 하나(A1 그림 자리의 아래에 붙임 · 위는 평면 자리 — 도면화가 이 장을 그대로 본다)
        var set = ProfileDrawing.Sheets(input);
        using var tr = db.TransactionManager.StartTransaction();
        string g = CivilUtil.GroupName("PROF", route.AlignHandle);
        int old = CivilUtil.EraseGroup(db, tr, g);
        var ids = DrawWriter.Write(db, tr, set.Draw, "종단", at, route.Std.ProfileHScale);
        CivilUtil.MakeGroup(db, tr, g, ids, route.Name + " 종단면도");
        tr.Commit();
        string msg = $"종단도면 {set.Sheets}장 · 측점 {c.Rows.Count} · PVI {c.B.Ctx.Profile.Pvi.Count}"
            + strataNote + (set.Notes.Count > 0 ? " · " + string.Join(" · ", set.Notes) : "");
        PipeLog.Line($"[종단도면] «{route.Name}» {msg} · 객체 {ids.Count}(옛 것 {old} 지움)");
        return (msg, set, c.B.Ctx.Plan);
    }

    // ================================================================ ⑥ 수량 · 3D
    internal static string ExportXlsx(Document doc, RouteData route, string path)
    {
        var c = Compute(doc.Database, route);
        WriteXlsx(route, c, path);
        string msg = $"터파기 {c.Earth.ExcTotal:#,##0.00} ㎥ · 되메우기 {c.Earth.BackfillTotal:#,##0.00} ㎥ · 잔토 {c.Earth.Surplus:#,##0.00} ㎥"
            + (c.Earth.MissingIntervals > 0 ? $" · 못 센 구간 {c.Earth.MissingIntervals}" : "")
            + (c.Notes.Count > 0 ? " · " + string.Join(" · ", c.Notes) : "");
        PipeLog.Line($"[수량] «{route.Name}» {msg} → {path}");
        return msg;
    }

    /// <summary>엑셀 라이브러리는 이 함수가 불릴 때만 올라온다(시작 때 안 올림 — 부지정지와 같은 방식).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void WriteXlsx(RouteData route, Calc c, string path)
    {
        QtyWorkbook.Write(new QtyWorkbook.Input
        {
            Title = route.Name, Version = PipeSettings.ProductName + " " + PipeSettings.Version, Route = route,
            Earth = c.Earth, Sum = c.Sum, Obstacles = c.Obst, Issues = c.Issues, Rows = c.Rows,
        }, path);
    }

    internal static string Make3D(Document doc, RouteData route)
    {
        var db = doc.Database;
        var c = Compute(db, route);
        // 수량 측점은 곡선의 시작 · 끝과 20 m 마다뿐이라 3D 가 곡선을 가로질러 간다 → 3D 에만 꺾임 10° 마다 고리를 더 넣는다
        var rows3 = c.Rows;
        var extra = c.B.Ctx.Plan.CurveStations(10.0);
        if (extra.Count > 0 && c.Rows.Count >= 2) rows3 = RouteEngine.BuildRows(c.B.Ctx, c.Rows[0].Sta, c.Rows[^1].Sta, extra);
        var meshes = Mesh3D.Build(c.B.Ctx, rows3, c.Sum, c.B.Ground);
        using var tr = db.TransactionManager.StartTransaction();
        string g = CivilUtil.GroupName("3D", route.AlignHandle);
        int old = CivilUtil.EraseGroup(db, tr, g);
        var ids = DrawWriter.WriteMeshes(db, tr, meshes);
        CivilUtil.MakeGroup(db, tr, g, ids, route.Name + " 3D");
        tr.Commit();
        string msg = $"3D 객체 {ids.Count}개 · 면 {meshes.Sum(m => m.F.Count)}개";
        PipeLog.Line($"[3D] «{route.Name}» {msg}(옛 것 {old} 지움) · " + string.Join(" ", meshes.GroupBy(m => m.Key).Select(x => $"{x.Key} {x.Count()}")));
        return msg;
    }

    /// <summary>평면 라벨의 확장 자료 이름 — 라벨마다 «열쇠 · 저절로 놓이는 자리»를 적어 둔다.</summary>
    internal const string LabelApp = "DH_PIPE_LBL";

    /// <summary>마지막 평면 표시의 라벨 셈(관리 라벨 · 손으로 옮긴 것 · 원본이 없어져 정리한 것).</summary>
    internal static (int Labels, int Moved, int Orphans) LastLabels;

    /// <summary>
    /// 도면의 평면 라벨에서 «손으로 옮긴 만큼»을 읽어 노선 자료에 적는다(기획서 5.7 — 수동 이동된 라벨은 위치를 보존하고 값만 갱신).
    /// 라벨의 글은 그릴 때 «열쇠 · 저절로 놓이는 자리»를 확장 자료로 달고 있다 — 지금 자리와의 차이가 옮긴 만큼이다.
    /// </summary>
    private static void HarvestLabelMoves(Database db, Transaction tr, string group, Dictionary<string, double[]> moves)
    {
        var gd = (DBDictionary)tr.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
        if (!gd.Contains(group)) return;
        foreach (ObjectId id in ((Group)tr.GetObject(gd.GetAt(group), OpenMode.ForRead)).GetAllEntityIds())
        {
            if (id.IsErased || tr.GetObject(id, OpenMode.ForRead) is not DBText t) continue;
            using var rb = t.GetXDataForApplication(LabelApp);
            if (rb == null) continue;
            var v = rb.AsArray();
            if (v.Length < 4 || v[1].Value is not string key) continue;
            double ax = Convert.ToDouble(v[2].Value), ay = Convert.ToDouble(v[3].Value);
            double dx = t.AlignmentPoint.X - ax, dy = t.AlignmentPoint.Y - ay;
            if (Math.Abs(dx) < 1e-4 && Math.Abs(dy) < 1e-4) moves.Remove(key);
            else moves[key] = new[] { Math.Round(dx, 4), Math.Round(dy, 4) };
        }
    }

    // ================================================================ 현황(기존 시설물)
    /// <summary>현황 종류 글자 → 포장 면(A 아스콘 · C 콘크리트 · B 보도블록) 또는 선 시설(K 연석 · L · U 측구 · S 석축 · R 옹벽 · F 담장).</summary>
    internal static (SurfaceKind? Area, FeatureKind? Line, string Name) ExistKind(string k) => k switch
    {
        "A" => (SurfaceKind.Asphalt, null, "아스콘 포장"), "C" => (SurfaceKind.Concrete, null, "콘크리트 포장"), "B" => (SurfaceKind.Block, null, "보도블록"),
        "K" => (null, FeatureKind.Curb, "연석"), "L" => (null, FeatureKind.GutterL, "L형 측구"), "U" => (null, FeatureKind.GutterU, "U형 측구"),
        "S" => (null, FeatureKind.StoneWall, "석축"), "R" => (null, FeatureKind.RetainWall, "옹벽"), _ => (null, FeatureKind.Fence, "담장"),
    };

    /// <summary>
    /// 현황 하나를 평면에 넣는다 — ★[JACK 1201 «기존 시설물 대표되는 걸 쉽게 그리는 도구»]
    /// 포장 = 닫힌 폴리선(포장 구역 레이어) · 선 시설 = 폴리선(종류 레이어 + 높이 · 폭 값). 돌려주는 값 = 만든 객체.
    /// </summary>
    internal static ObjectId AddExisting(Database db, string kind, IReadOnlyList<Point2d> pts, double h = 0, double w = 0)
    {
        var (area, line, _) = ExistKind(kind);
        if (pts.Count < (area != null ? 3 : 2)) return ObjectId.Null;
        using var tr = db.TransactionManager.StartTransaction();
        ObjectId lay = area != null
            ? CivilUtil.EnsureLayer(db, tr, PipeLayers.ZoneLayer(area.Value), PipeLayers.ZoneColor(area.Value))
            : CivilUtil.EnsureLayer(db, tr, PipeLayers.FeatLayer(line!.Value), PipeLayers.FeatColor(line.Value));
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
        for (int i = 0; i < pts.Count; i++) pl.AddVertexAt(i, pts[i], 0, 0, 0);
        pl.Closed = area != null;
        pl.LayerId = lay;
        ObjectId id = ms.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
        if (line != null && (h > 0 || w > 0))
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(PipeLayers.FeatApp))
            {
                rat.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = PipeLayers.FeatApp };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, PipeLayers.FeatApp),
                new TypedValue((int)DxfCode.ExtendedDataReal, Math.Max(0, h)), new TypedValue((int)DxfCode.ExtendedDataReal, Math.Max(0, w)));
            pl.XData = rb;
        }
        tr.Commit();
        return id;
    }

    /// <summary>현황 한 줄 요약(창에 보임): 종류별 개수.</summary>
    internal static string ExistSummary(RouteContext c)
    {
        var parts = new List<string>();
        foreach (var k in new[] { SurfaceKind.Asphalt, SurfaceKind.Concrete, SurfaceKind.Block })
        {
            int n = c.Zones.Count(z => z.Kind == k);
            if (n > 0) parts.Add($"{(k == SurfaceKind.Asphalt ? "아스콘" : k == SurfaceKind.Concrete ? "콘크리트" : "보도블록")} {n}");
        }
        foreach (var k in Feature.All)
        {
            int n = c.Features.Count(f => f.Kind == k);
            if (n > 0) parts.Add($"{Feature.NameOf(k)} {n}");
        }
        return parts.Count == 0 ? "현황 없음 → 종류를 고르고 [그리기]" : "현황: " + string.Join(" · ", parts);
    }

    // ================================================================ 평면 표시(측점 · 관 · 곡관 · 분기 · 밸브 · 지장물)
    /// <summary>
    /// 평면에 측점 · 이름표 · 곡관 제원 · 분기 · 밸브 · 지장물을 표시한다(다시 부르면 옛 표시를 지우고 새로).
    /// ★[JACK 1130 · 기획서 5장] 글은 «관리 라벨»이다: 원본(굽은 점 · 밸브 · 지장물 …)의 열쇠를 달고 있어
    ///   ① 값이 바뀌면 글만 바뀌고 ② 손으로 옮긴 자리는 다시 그려도 그대로이며 ③ 원본이 없어진 라벨의 옮긴 기록은 정리된다.
    ///   글 꼴은 «{필드}»로 바꿀 수 있다(<see cref="LabelFormat"/> · 노선의 기준값 Labels).
    /// </summary>
    internal static int DrawMarks(Document doc, RouteData route)
    {
        var db = doc.Database;
        var b = RouteBuilder.Build(db, route, needProfile: false);
        using var tr = db.TransactionManager.StartTransaction();
        string g = CivilUtil.GroupName("MARK", route.AlignHandle);
        // 지우기 전에: 손으로 옮긴 라벨의 자리를 읽어 둔다
        var moves = route.LabelMoves;
        string movesBefore = string.Join(";", moves.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value[0]},{k.Value[1]}"));
        try { HarvestLabelMoves(db, tr, g, moves); } catch (System.Exception ex) { PipeLog.Line("[라벨] 옮긴 자리 읽기 실패 — " + ex.Message); }
        CivilUtil.EraseGroup(db, tr, g);
        var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
        if (!rat.Has(LabelApp))
        {
            rat.UpgradeOpen();
            var rec = new RegAppTableRecord { Name = LabelApp };
            rat.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
        }
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        ObjectId lay = CivilUtil.EnsureLayer(db, tr, PipeLayers.MarkOf(route), 6);       // 노선마다 따로(옆 노선의 도면에서는 얼린다)
        ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
        var ids = new ObjectIdCollection();
        void Put(Entity e) { e.LayerId = lay; ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true); }
        // ── 관리 라벨: 열쇠마다 «옮긴 만큼»을 얹고, 글에 열쇠와 저절로 놓이는 자리를 적어 둔다
        var seen = new HashSet<string>();
        int nLabels = 0;
        Vector3d MoveOf(string key)
        {
            seen.Add(key);
            return moves.TryGetValue(key, out var m) && m.Length >= 2 ? new Vector3d(m[0], m[1], 0) : new Vector3d(0, 0, 0);
        }
        // 글 하나를 놓는다. key 를 주면 관리 라벨(auto = 저절로 놓이는 자리 · 실제 자리는 at)
        void TextAt(Point3d at, double h, string text, double rot, TextHorizontalMode mode, string? key = null, Point3d? auto = null)
        {
            var t = new DBText { TextString = text, Height = h, TextStyleId = style, Rotation = rot, Position = at, HorizontalMode = mode, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at };
            Put(t);
            try { t.AdjustAlignment(db); } catch { }
            if (key == null) return;
            var a = auto ?? at;
            using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, LabelApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, key),
                new TypedValue((int)DxfCode.ExtendedDataReal, a.X), new TypedValue((int)DxfCode.ExtendedDataReal, a.Y));
            t.XData = rb;
            nLabels++;
        }
        string Fmt(string kind, Dictionary<string, object?> v) => LabelFormat.Apply(LabelFormat.Of(route.Std.Labels, kind), v);
        // 크기는 평면도 축척(종단 가로 축척과 같게 쓴다)의 종이 mm 로 — 1:1000 이면 글자 2.2 mm = 2.2 m
        double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
        var plan = b.Ctx.Plan;
        // 글은 노선의 진행 방향으로 눕힌다 — 세계 좌표 기준으로 «거꾸로 서지 않게» 뒤집지 않는다.
        // «평면 및 종단면도»의 직선화 평면은 조각마다 진행 방향이 종이 오른쪽이라, 진행 방향으로 쓴 글은 어느 조각에서나 바로 선다.
        // 뒤집어 두면 서쪽으로 가는 구간의 글이 도면에서 거꾸로 선다(1128 검토 보통). 모형에서는 노선을 따라 읽는다.
        // toward: 0 = 그 자리에 가운데 · +1 = 그 자리에서 뒤(진행 방향)로 적음 · −1 = 앞으로 적음 — 시점 · 종점의 글이 노선 밖으로 반쯤 나가지 않게
        // lead = 진행 방향으로 띄울 거리 · side = 왼쪽(+) · 오른쪽(−)으로 띄울 거리
        void Along(double sta, double side, double h, string text, int toward = 0, double lead = 0, string? key = null)
        {
            var p = plan.PointAt(sta);
            var r = plan.RightAt(sta);
            double ang = Math.Atan2(r.X, -r.Y);          // 진행 방향 = 오른쪽 직각을 왼쪽으로 90° 돌린 것
            var q = new Point3d(p.X - r.X * side - r.Y * lead, p.Y - r.Y * side + r.X * lead, 0);
            var mode = toward > 0 ? TextHorizontalMode.TextLeft : toward < 0 ? TextHorizontalMode.TextRight : TextHorizontalMode.TextCenter;
            TextAt(key == null ? q : q + MoveOf(key), h, text, ang, mode, key, q);
        }
        void Tick(double sta, double half)
        {
            var p = plan.PointAt(sta);
            var r = plan.RightAt(sta);
            Put(new Line(new Point3d(p.X - r.X * half, p.Y - r.Y * half, 0), new Point3d(p.X + r.X * half, p.Y + r.Y * half, 0)));
        }
        // 측점 눈금 · 이름(간격 측점 + 시점 · 종점) — «평면 및 종단면도»에서 위 평면의 측점이 아래 종단의 측점 바로 위에 오는지 보는 눈금이다.
        // 이름은 종이에서 9 mm 보다 촘촘하면 건너뛴다(눈금은 다 긋는다).
        double iv = route.Std.StationInterval > 0 ? route.Std.StationInterval : 20;
        string StaLabel(double s) => Fmt("Sta", new() { ["측점"] = StationPlan.Name(s, iv) });
        int nameEvery = Math.Max(1, (int)Math.Ceiling(9 * f / iv - 1e-9));
        // ★[JACK 1130 «측점의 색 · 모양 · 폭 전부 샘플도면처럼»] 샘플 측점(블록 chain-n): 노선에 직각인 눈금 선(길이 3.04) · 가운데 초록 원(r 0.5) ·
        //   글(노랑 · 높이 2.4)은 눈금에서 1.2 띄워 노선에 직각으로 쓴다.
        void StaMark(double sta, string? text, string? key)
        {
            var p = plan.PointAt(sta);
            var r = plan.RightAt(sta);
            int first = ids.Count;
            Put(new Line(new Point3d(p.X - r.X * 1.52 * f, p.Y - r.Y * 1.52 * f, 0), new Point3d(p.X + r.X * 1.52 * f, p.Y + r.Y * 1.52 * f, 0)));
            if (text != null)
            {
                var q = new Point3d(p.X - r.X * 2.7 * f, p.Y - r.Y * 2.7 * f, 0);          // 왼쪽으로(눈금 끝에서 1.2 띄움)
                TextAt(key == null ? q : q + MoveOf(key), 2.4 * f, text, Math.Atan2(-r.Y, -r.X), TextHorizontalMode.TextLeft, key, q);
            }
            for (int k2 = first; k2 < ids.Count; k2++) ((Entity)tr.GetObject(ids[k2], OpenMode.ForWrite)).ColorIndex = 2;
            Put(new Circle(new Point3d(p.X, p.Y, 0), Vector3d.ZAxis, 0.5 * f) { ColorIndex = 3 });
        }
        StaMark(b.S0, StaLabel(b.S0), "sta:S");
        for (long k = (long)Math.Floor(b.S0 / iv + 1e-9) + 1; k * iv < b.S1 - 0.3 * iv; k++)
        {
            double s = k * iv;
            if (s - b.S0 < 0.3 * iv) continue;
            // 이름은 촘촘하면 건너뛴다(눈금은 다 긋는다) · 시점 · 종점 이름에서 종이 14 mm 안의 이름도 건너뛴다
            bool named = k % nameEvery == 0 && s - b.S0 > 14 * f && b.S1 - s > 14 * f;
            StaMark(s, named ? Fmt("Sta", new() { ["측점"] = k.ToString(System.Globalization.CultureInfo.InvariantCulture) }) : null, named ? "sta:" + k : null);
        }
        StaMark(b.S1, StaLabel(b.S1), "sta:E");
        // 더한 측점(간격 측점 말고 꼭 단면을 볼 자리) — 눈금을 조금 길게 · 이름은 왼쪽에
        foreach (double es in route.ExtraStations)
        {
            if (es < b.S0 + 1e-6 || es > b.S1 - 1e-6) continue;
            Tick(es, 2.2 * f);
            Along(es, 3.2 * f, 1.6 * f, StaLabel(es), 0, 0, "xsta:" + es.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }
        // 공법 구간(왼쪽) · 관(오른쪽) 이름표
        for (int i = 0; i < route.Methods.Count; i++)
        {
            var m = route.Methods[i];
            double a0 = Math.Max(b.S0, m.StaFrom), a1 = Math.Min(b.S1, m.StaTo);
            if (a1 - a0 < 1e-6) continue;
            Tick(a0, 4 * f);
            Tick(a1, 4 * f);
            Along(0.5 * (a0 + a1), 6 * f, 2.2 * f, Fmt("Method", new() { ["공법"] = MethodSpan.NameOf(m.Kind), ["연장"] = a1 - a0 }), 0, 0, "mth:" + i);
        }
        for (int i = 0; i < route.Runs.Count; i++)
        {
            var run = route.Runs[i];
            double a0 = Math.Max(b.S0, run.StaFrom), a1 = Math.Min(b.S1, run.StaTo);
            if (a1 - a0 < 1e-6) continue;
            Along(a0 + 0.25 * (a1 - a0), -7.5 * f, 2.2 * f,
                Fmt("Run", new() { ["관종"] = run.Pipe.Material, ["관경"] = run.Pipe.Dn, ["연장"] = a1 - a0, ["외경"] = run.Pipe.Od * 1000 }), 0, 0, "run:" + i);
        }
        // ★[JACK 1130 «지시선이 일반 2D 도면처럼 나오면서 라벨로 곡관 제원»] 굽은 점에서 바깥쪽으로 지시선을 빼고
        //   그 끝 가로줄 위 · 아래에 두 줄: «IP.n No.측점» / «관 곡관 조합 (I.A = 꺾인 각)». 종단 전이라 평면 꺾임의 제원이다.
        //   첫 줄 글이 손잡이다 — 그 글을 옮기면 다시 그릴 때 지시선 · 가로줄 · 둘째 줄이 함께 따라간다.
        //   ★[JACK 1130 · 자문 회신] 제원은 판정 엔진(BendPlan → BendJudge: 제품 · 이음 허용각 · 실제 다리 길이로 접합부마다)이 정한다.
        //   미해결(⚠) · 자료 없음은 라벨 · 원을 빨간색으로. 곡관 없음(이음에서 꺾음)은 안 적는다.
        foreach (var bp in DH.Pipe.Core.Fitting.BendPlan.Evaluate(route, plan))
        {
            double s = bp.Sta, deg = bp.Deg;
            int ip = bp.Ip;
            if (s < b.S0 - 1e-6 || s > b.S1 + 1e-6) continue;
            var pipeAt = bp.Pipe;
            var st = bp.Verdict.Status;
            // 평면에서 곡관을 판정하지 않을 때(지금) = 1° 넘게 꺾인 점마다 번호 · 측점 · 꺾인 각만 적는다
            if (PipeStage.BendInPlan ? st == DH.Pipe.Core.Fitting.BendStatus.None : Math.Abs(deg) < 1.0) continue;
            bool warn = PipeStage.BendInPlan && st is DH.Pipe.Core.Fitting.BendStatus.Unresolved or DH.Pipe.Core.Fitting.BendStatus.NoData && PipeStage.BendInPlan;
            string fit = PipeStage.BendInPlan ? bp.Verdict.Text : "";
            var p = plan.PointAt(s);
            double eps = Math.Min(0.05, 0.25 * Math.Max(0.01, Math.Min(s - b.S0, b.S1 - s)));
            var r1 = plan.RightAt(Math.Max(b.S0, s - eps)); var r2 = plan.RightAt(Math.Min(b.S1, s + eps));
            // 바깥쪽 = 두 변의 오른쪽 직각의 가운데 방향(왼쪽으로 꺾이면 오른쪽이 바깥 · 오른쪽으로 꺾이면 왼쪽)
            double ox = r1.X + r2.X, oy = r1.Y + r2.Y, ol = Math.Sqrt(ox * ox + oy * oy);
            if (ol < 1e-9) continue;
            double sg = deg > 0 ? 1 : -1;
            ox = sg * ox / ol; oy = sg * oy / ol;
            // 글 방향 = 바깥 방향에 직각 · 노선이 가는 쪽으로(직선화 평면에서 바로 선다)
            double dx = -oy, dy = ox;
            if (dx * -r2.Y + dy * r2.X < 0) { dx = -dx; dy = -dy; }
            double ux = -dy, uy = dx;                                   // 글의 위쪽
            double hText = 1.8 * f;
            var fields = new Dictionary<string, object?>
            {
                ["번호"] = ip, ["측점"] = StationPlan.Name(s, iv), ["꺾인각"] = Math.Abs(deg), ["관종"] = pipeAt.Material, ["관경"] = pipeAt.Dn, ["곡관"] = fit,
            };
            string l1 = Fmt("Bend1", fields), l2 = Fmt("Bend2", fields);
            double shelf = Math.Max(l1.Length, l2.Length) * hText * 0.72 + 2 * f;
            string key = "ip:" + ip;
            var mv = MoveOf(key);
            var q = new Point3d(p.X + ox * 11 * f, p.Y + oy * 11 * f, 0) + mv;
            int first = ids.Count;
            Put(new Circle(new Point3d(p.X, p.Y, 0), Vector3d.ZAxis, (warn ? 1.4 : 0.7) * f));
            // 지시선은 굽은 점에서 라벨 자리로(라벨을 옮겼으면 그 자리로 다시 긋는다)
            var from = new Point3d(p.X, p.Y, 0);
            var dir = q - from;
            if (dir.Length > 0.7 * f) from += dir.GetNormal() * 0.7 * f;
            Put(new Line(from, q));
            Put(new Line(q, new Point3d(q.X + dx * shelf, q.Y + dy * shelf, 0)));
            double rot = Math.Atan2(dy, dx);
            var at1 = new Point3d(q.X + dx * 1.0 * f + ux * 1.5 * f, q.Y + dy * 1.0 * f + uy * 1.5 * f, 0);
            var at2 = new Point3d(q.X + dx * 1.0 * f - ux * 1.5 * f, q.Y + dy * 1.0 * f - uy * 1.5 * f, 0);
            TextAt(at1, hText, l1, rot, TextHorizontalMode.TextLeft, key, at1 - mv);
            TextAt(at2, hText, l2, rot, TextHorizontalMode.TextLeft);
            // 미해결은 빨간색(이 굽은 점의 원 · 지시선 · 글 전부)
            if (warn)
                for (int k = first; k < ids.Count; k++)
                    ((Entity)tr.GetObject(ids[k], OpenMode.ForWrite)).ColorIndex = 1;
        }
        // 분기(T자) — 갈라지는 쪽으로 짧은 가지 + 이름
        foreach (var t in route.Tees)
        {
            if (t.Sta < b.S0 - 1e-6 || t.Sta > b.S1 + 1e-6) continue;
            var p = plan.PointAt(t.Sta);
            var r = plan.RightAt(t.Sta);
            double len = 9 * f, sgn = t.Side > 0 ? -1 : 1;          // 오른쪽 직각 r · 왼쪽 = −r
            Put(new Line(new Point3d(p.X, p.Y, 0), new Point3d(p.X + r.X * sgn * len, p.Y + r.Y * sgn * len, 0)));
            Along(t.Sta, t.Side * (len + 2.4 * f), 2.0 * f,
                Fmt("Tee", new() { ["관경"] = route.PipeAt(t.Sta).Dn, ["분기관경"] = t.Dn, ["측점"] = StationPlan.Name(t.Sta, iv), ["방향"] = t.Side > 0 ? "왼쪽" : "오른쪽" }), 0, 0, "tee:" + t.Id);
        }
        foreach (var o in route.Obstacles)
        {
            var p = plan.PointAt(o.Sta);
            Put(new Circle(new Point3d(p.X, p.Y, 0), Vector3d.ZAxis, Math.Max(1.0 * f, o.Width * 0.5)));
            string size = o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.##}×{o.Height:0.##}";
            Along(o.Sta, 2.6 * f, 2.0 * f, Fmt("Obst", new() { ["종류"] = o.Kind, ["크기"] = size, ["깊이"] = o.Depth, ["측점"] = StationPlan.Name(o.Sta, iv) }),
                +1, Math.Max(1.0 * f, o.Width * 0.5) + 0.6 * f, "obs:" + o.Id);
        }
        // 밸브 · 소화전 — 노선에서 가지를 빼고 원 안에 약호. 약호 글을 옮기면 원 · 가지가 따라간다
        foreach (var a in route.Appts)
        {
            var p = plan.PointAt(a.Sta);
            var r = plan.RightAt(a.Sta);
            string tag = ApptTag(a.Kind);
            string key = "apt:" + a.Id;
            var mv = MoveOf(key);
            var q = new Point3d(p.X - r.X * 12 * f, p.Y - r.Y * 12 * f, 0) + mv;
            Put(new Line(new Point3d(p.X, p.Y, 0), q));
            // ★[JACK 1130 «시설물 블록도 형편없으니 꾸미고»] 종류 색의 고리(바깥 2.9 · 안 2.35) + 가는 바깥 테 — 범례 · 종단의 기호와 같은 꼴
            { var ring = ApptRing(db, q, f, a.Kind); foreach (var e in ring) Put(e); }
            // 기호(블록)는 원 안에 · 약호 글(J · A · D · 火)은 원 바깥(노선 반대쪽)에 — 이 글을 옮기면 기호 · 가지가 따라간다
            var qt = new Point3d(q.X - r.X * 5.6 * f, q.Y - r.Y * 5.6 * f, 0);
            TextAt(qt, 2.4 * f, Fmt("Appt", new() { ["약호"] = tag, ["이름"] = Appurtenance.NameOf(a.Kind), ["측점"] = StationPlan.Name(a.Sta, iv) }),
                Math.Atan2(r.X, -r.Y), TextHorizontalMode.TextCenter, key, qt - mv);          // 원 안의 글도 진행 방향으로
        }
        // 원본이 없어진 라벨의 «옮긴 기록»은 정리한다(기획서 5.7 고아 라벨)
        var orphans = moves.Keys.Where(k => !seen.Contains(k)).ToList();
        foreach (string k in orphans) moves.Remove(k);
        LastLabels = (nLabels, moves.Count, orphans.Count);
        CivilUtil.MakeGroup(db, tr, g, ids, route.Name + " 표시");
        // 옮긴 자리 · 새로 매긴 고유 번호를 노선 자료에 적어 둔다(«지금 노선»은 안 바꾼다)
        string movesAfter = string.Join(";", moves.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value[0]},{k.Value[1]}"));
        try { PipeStore.SaveKeep(tr, db, route); } catch (System.Exception ex) { PipeLog.Line("[라벨] 저장 실패 — " + ex.Message); }
        if (movesAfter != movesBefore || orphans.Count > 0)
            PipeLog.Line($"[라벨] «{route.Name}» 관리 라벨 {nLabels} · 손으로 옮긴 것 {moves.Count}" + (orphans.Count > 0 ? $" · 원본 없는 기록 {orphans.Count} 정리({string.Join(" ", orphans)})" : ""));
        tr.Commit();
        // ★[JACK 1201 «평면에서 터파기 영역을 실시간으로»] 평면 표시를 다시 그릴 때마다(공법 구간 · 관 · 노선이 바뀔 때) 터파기 테두리도 다시
        try { TrenchPlan.Draw(doc, route); } catch (System.Exception ex) { PipeLog.Line("[터파기 평면] " + ex.Message); }
        return ids.Count;
    }
}
