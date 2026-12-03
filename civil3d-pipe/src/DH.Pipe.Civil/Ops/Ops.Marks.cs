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

// Ops 의 한 부분: 평면 표시 · 라벨 · 현황 시설
internal static partial class Ops
{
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
            // ★[JACK 1203 스샷] 노선이 오른쪽 → 왼쪽으로 가면 글이 거꾸로 섰다 → 글은 늘 바로 읽히게(왼쪽을 향하면 반 바퀴 돌리고 맞춤을 뒤집는다 — 차지하는 자리는 그대로)
            if (Math.Cos(rot) < -1e-9 || (Math.Abs(Math.Cos(rot)) <= 1e-9 && Math.Sin(rot) < 0))
            {
                rot += Math.PI;
                mode = mode == TextHorizontalMode.TextLeft ? TextHorizontalMode.TextRight : mode == TextHorizontalMode.TextRight ? TextHorizontalMode.TextLeft : mode;
            }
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
