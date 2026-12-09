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

// Ops 의 한 부분: 종단 — 만들기 · 축척 · 종단뷰 · 종단도면
internal static partial class Ops
{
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
                try { using var trE = db.TransactionManager.StartTransaction(); trE.GetObject(pid, OpenMode.ForWrite).Erase(); trE.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
    internal const double SpanRowsMm = 21;      // 1203: 두 줄을 3 mm 올림(구배 글과 떨어지게)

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
                    // ★[JACK 1203 스샷 «지반이 낮다고 표현 고도를 낮게 쓰지 말고 최소한 라벨 포함해서 그래프 영역의 3/4 이상을 써서» ·
                    //   «종단면도 자리와 라벨 가장 높은 곳 끝의 간격이 많이 비어서 아래쪽 관종 표기 · 터파기 표시가 갑갑 — 도면 공간을 최대한 활용»]
                    //   표고 차가 작은(평탄한) 구간은 그래프가 납작해 종단 자리의 위쪽이 텅 비고, 관 아래의 표기 자리는 좁았다
                    //   → 라벨 꼭대기가 종단 자리의 위 끝에 닿을 때까지 그래프의 바닥(가장 낮은 표고)을 1 m 단위로 내린다(축척은 그대로 · 종단 자리는 안 넘게).
                    //   관 · 지반 선이 위로 올라가고 그 아래가 넓어진다.
                    {
                        double perM = 1000.0 / v;
                        // ★[JACK 1203 스샷 «마지막 장이 이상해 — 평면도 자리를 침범»] 라벨이 하나도 없는 장은 라벨 높이가 0 으로 나와
                        //   그래프를 종단 자리만큼 통째로 더 키웠다 → «지금 높이» = 라벨 꼭대기와 그래프 꼭대기 가운데 높은 쪽
                        double topMm = Math.Max(LabelTopMm(stems0, b, got, ranges[k].A, hs1, v), got.Max(p => p.Hi - p.Lo) * perM);
                        double add = Math.Floor((spaceMm - topMm) / perM + 1e-6);
                        if (add >= 1) got = got.Select(p => (p.A, p.B, p.Lo - add, p.Hi)).ToList();
                        // ★[JACK 1203 스샷 «축척 재계산했는데 라벨 끝과 종단면도 사이에 공간이 있는데도 아래를 갑갑하게 쓰고 있음»] 읽어서는 까닭을 못 찾아 잰다 —
                        //   장마다: 조각 수 · 라벨 꼭대기 · 그래프 높이 · 종단 자리 · 내린 표고
                        PipeLog.Line($"[종단 자리] 장 {k + 1} 1:{v:0} — 조각 {got.Count} · 라벨 꼭대기 {LabelTopMm(stems0, b, got, ranges[k].A, hs1, v):0} mm · 그래프 {got.Max(p => p.Hi - p.Lo) * perM:0} mm · 종단 자리 {spaceMm:0} mm · 바닥 {add:0} m 내림");
                    }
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
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        double Ang(double z) => Math.Abs(Sgn(z));
        // ★[JACK 1202 스샷 «수직 4.9° 는 [각 맞춤]을 눌러도 변함이 없어» · 기록 «2 m 안에서 규격 각이 안 나옴»]
        //   꺾인 각을 부호 없이 재면 «곧게(0°)»를 지나는 곳에서 부호가 안 바뀌어 그 답을 못 찾았다 → 부호 있는 각으로 잰다(+ = 골 · − = 마루).
        //   PVI 를 올리면 각이 줄고(마루 쪽으로) 내리면 는다(골 쪽으로) — 한 방향으로만 변하므로 목표 각마다 답이 하나다.
        double Sgn(double z) => (Math.Atan((p[i + 1].Z - z) / d2) - Math.Atan((z - p[i - 1].Z) / d1)) * 180 / Math.PI;
        var pipe = route.PipeAt(p[i].S);
        double ground = b.Ground.At(p[i].S), cover = Math.Min(route.Std.CoverSmall, route.Std.CoverLarge);
        // ★[JACK 1203 스샷 «각 맞춤 했더니 지표면을 뚫고 올라가 버렸어»] 토피는 PVI 한 점이 아니라 양쪽 구간 전체에서 본다 —
        //   PVI 를 올리면 양쪽 관이 통째로 들리므로, PVI 자리는 괜찮아도 구간 가운데가 땅 위로 나올 수 있다.
        //   답은 «구간에서 가장 얕은 토피가 기준(최소 토피)보다 나빠지지 않는 것»만 쓴다(이미 얕던 구간은 지금보다 더 얕아지지만 않으면 됨).
        var seeAt = new List<double>();
        for (double sv = p[i - 1].S; sv < p[i + 1].S; sv += 5) seeAt.Add(sv);
        seeAt.Add(p[i].S); seeAt.Add(p[i + 1].S);
        foreach (var gp in b.Ground.Points()) if (gp.X > p[i - 1].S && gp.X < p[i + 1].S) seeAt.Add(gp.X);
        double MinCover(double z)
        {
            double worst = double.MaxValue;
            foreach (double sv in seeAt)
            {
                double pz = sv <= p[i].S ? p[i - 1].Z + (z - p[i - 1].Z) * (sv - p[i - 1].S) / d1 : z + (p[i + 1].Z - z) * (sv - p[i].S) / d2;
                worst = Math.Min(worst, b.Ground.At(sv) - (pz + route.PipeAt(sv).Od));
            }
            return worst;
        }
        double floorCover = Math.Min(cover, MinCover(z0));
        double best = double.NaN, bestT = 0, loose = double.NaN, looseT = 0;
        const double Reach = 5.0;                              // 위 · 아래로 찾는 범위(m)
        foreach (double t0 in DH.Pipe.Core.Fitting.BendLabel.Targets.Prepend(0.0))
            foreach (double t in t0 < 1e-9 ? new[] { 0.0 } : new[] { t0, -t0 })
            {
                double lo = z0 - Reach, hi = z0 + Reach;
                double flo = Sgn(lo) - t, fhi = Sgn(hi) - t;
                if (flo * fhi > 0) continue;                    // 이 범위에서는 그 각이 안 나온다
                for (int it = 0; it < 60; it++) { double mid = (lo + hi) / 2, fm = Sgn(mid) - t; if (flo * fm <= 0) hi = mid; else { lo = mid; flo = fm; } }
                double z = (lo + hi) / 2;
                bool coverOk = z <= z0 || MinCover(z) >= floorCover - 1e-6;      // 내리는 쪽은 늘 됨 · 올리는 쪽은 구간 전체의 토피를 지킬 때만
                if (coverOk && (double.IsNaN(best) || Math.Abs(z - z0) < Math.Abs(best - z0))) { best = z; bestT = Math.Abs(t); }
                if (double.IsNaN(loose) || Math.Abs(z - z0) < Math.Abs(loose - z0)) { loose = z; looseT = Math.Abs(t); }
            }
        // 토피를 지키는 답이 없으면 맞추지 않는다 — 관이 땅 위로 나오는 답은 답이 아니다(1202 에는 «늘 실행 + 알림»이었으나 지표면을 뚫었다 — JACK 1203)
        bool thin = false;
        if (double.IsNaN(best) && !double.IsNaN(loose))
            throw new InvalidOperationException($"못 맞춤 — 규격 각({(looseT < 1e-9 ? "곧게" : DH.Pipe.Core.Fitting.BendLabel.Name(looseT) + "°")})에 맞추려면 PVI 를 {loose - z0:+0.00;-0.00} m 옮겨야 하는데 토피가 {MinCover(loose):0.00} m 가 됨(최소 {cover:0.00} m) → 이 구간에 PVI 를 하나 더 넣어 나눌 것");
        if (double.IsNaN(best)) throw new InvalidOperationException($"못 맞춤 — 위 · 아래 {Reach:0} m 안에서 규격 각이 안 나옴 → 이 구간에 PVI 를 하나 더 넣어 나눌 것");
        ObjectId pid = CivilUtil.FromHandle(db, route.PipeProfileHandle);
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var pr = (CivilDb.Profile)tr.GetObject(pid, OpenMode.ForWrite);
            bool done = false;
            // ★[JACK 1203 «각 맞춤으로 직관이 되어 곡관이 사라졌다면 측점에서도 빼야 — 그래야 종단 밴드도 업데이트되고 구배도 수정»]
            //   곧게 맞춘 PVI 는 더는 꺾인 점이 아니다 → 종단에서 그 PVI 를 지운다(양쪽 구간이 한 구배의 한 구간이 되고, 띠 표의 그 측점 줄도 빠진다)
            bool straight = bestT < 1e-9;
            int at = 0;
            foreach (CivilDb.ProfilePVI v in pr.PVIs)
            {
                if (Math.Abs(v.RawStation - (b.StaBase + p[i].S)) < 0.05)
                {
                    if (straight) pr.PVIs.RemoveAt(at);
                    else v.Elevation = best + route.Std.RefDrop(pipe);
                    done = true; break;
                }
                at++;
            }
            if (!done) throw new InvalidOperationException("Civil 종단에서 그 PVI 를 못 찾음");
            tr.Commit();
        }
        return $"PVI {(best - z0 >= 0 ? "+" : "")}{best - z0:0.000} m → 꺾인 각 {Ang(z0):0.0}° → {(bestT < 1e-9 ? "곧게(곡관 없음) · 그 PVI 를 종단에서 뺌" : DH.Pipe.Core.Fitting.BendLabel.Name(bestT) + "°")}"
            + (thin ? $" · ⚠ 토피 {ground - (best + pipe.Od):0.00} m(최소 {cover:0.00} m 보다 얕음)" : "");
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
}
