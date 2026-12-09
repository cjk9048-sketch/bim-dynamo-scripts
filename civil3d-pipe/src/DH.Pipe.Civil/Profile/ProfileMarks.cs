using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Fitting;
using DH.Pipe.Core.Model;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil;

/// <summary>
/// 종단뷰 위의 곡관 지시선 라벨(JACK 1130 «종단에서 알맞은 곡관 라벨 · PVI 를 고치면 수평 · 수직곡관이 실시간으로 라벨화»).
/// 양식 = 2D 샘플 종평면도: 지반선에서 위로 세운 빨간 선 + 그 선을 따라 세로로 쓴 측점 + 30° 기운 선반 위 «수 평 곡 관» · 아래 «D=150x22+1/2°»(글 높이 3 · 수직곡관 글은 초록).
/// 가까이 붙은 라벨은 선을 더 높이 세워 겹치지 않게 한다.
/// 종단(PVI) · 선형이 바뀌면 다음 한가한 때 저절로 다시 그린다.
/// </summary>
internal static class ProfileMarks
{
    internal const string LineLayer = "DHP-종단-지시선", TextLayer = "DHP-종단-지시글", PipeLayer = "DHP-종단-관", GuideLayer = "DHP-종단-도곽범위", GroundLayer = "DHP-종단-지반";
    /// <summary>주황 가이드(A1 종이) 왼쪽 끝에서 종단뷰의 구간 시작까지(종이 mm) = 그림 자리 왼쪽 + 띄움 + 축척 화살표 10 + 띠 표 제목 칸 20 + 여유.</summary>
    internal const double HeadMm = DH.Pipe.Core.Draw.SheetGeom.DrawL + DH.Pipe.Core.Draw.SheetGeom.Pad + 32;
    /// <summary>주황 가이드 아래 끝에서 종단뷰의 바닥(가장 낮은 표고)까지(종이 mm) = 표제란 자리 50 + 띄움 3 + 축척 화살표 10 + 띠 표 140 + 틈 10 + 여유.</summary>
    internal const double BaseMm = 194;
    /// <summary>띠 표 한 칸(정사각 · 종이 mm) · 그래프와 띠 표 사이 — 부지정지 종단도와 같은 값.</summary>
    internal const double CellMm = 18, TopGapMm = 3;        // ★[JACK 1201 «띠 표와 그래프 사이를 붙이고 · 줄 높이 10 % 줄여 그래프 자리를»] 20 → 18 · 10 → 3
    internal static string Group(RouteData route) => CivilUtil.GroupName("PMARK", route.AlignHandle);
    internal static string BandGroup(RouteData route) => CivilUtil.GroupName("PBAND", route.AlignHandle);
    internal static string KeyGroup(RouteData route) => CivilUtil.GroupName("PKEY", route.AlignHandle);
    /// <summary>평면 위의 가상 경계(장 · 조각의 테두리) — 숨김 레이어(처음 만들 때 끔 · 출력 안 함).</summary>
    internal const string BoundLayer = "DHP-가상경계";

    /// <summary>그 노선의 종단뷰에 곡관 라벨을 다시 그린다. 돌려주는 값 = 라벨 수(종단뷰 · 종단이 없으면 0).</summary>
    internal static int Draw(Document doc, RouteData route)
    {
        var db = doc.Database;
        Built b;
        try { b = RouteBuilder.Build(db, route, needProfile: false); }
        catch (InvalidOperationException) { return 0; }
        var marks = b.Ctx.Profile.IsEmpty ? new List<BendMark>() : BendLabel.List(route, b.Ctx.Plan, b.Ctx.Profile);
        _busy = true;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            CivilUtil.EraseGroup(db, tr, Group(route));
            CivilUtil.EraseGroup(db, tr, BandGroup(route));
            CivilUtil.EraseGroup(db, tr, KeyGroup(route));
            var viewIds = Ops.ProfileViews(db, route);
            if (viewIds.Count == 0 || b.Ctx.Profile.IsEmpty) { tr.Commit(); return 0; }
            var views = viewIds.Select(id => (CivilDb.ProfileView)tr.GetObject(id, OpenMode.ForRead)).OrderBy(v => v.StationStart).ToList();
            var ms = (BlockTableRecord)tr.GetObject(views[0].OwnerId, OpenMode.ForWrite);
            ObjectId guideLay = CivilUtil.EnsureLayer(db, tr, GuideLayer, 30);
            ObjectId banner = ProfileStyles.BannerBlock(db);
            ObjectId groundLay = CivilUtil.EnsureLayer(db, tr, GroundLayer, 8);
            ObjectId lineLay = CivilUtil.EnsureLayer(db, tr, LineLayer, 1), textLay = CivilUtil.EnsureLayer(db, tr, TextLayer, 7), pipeLay = CivilUtil.EnsureLayer(db, tr, PipeLayer, 4);
            ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
            var ids = new ObjectIdCollection();
            var bandIds = new ObjectIdCollection();
            var cur = ids;
            double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
            double iv = route.Std.StationInterval > 0 ? route.Std.StationInterval : 20;
            double c30 = Math.Cos(Math.PI / 6), s30 = Math.Sin(Math.PI / 6);
            void Put(Entity e, ObjectId lay, short color = 256)
            {
                e.LayerId = lay;
                if (color != 256) e.ColorIndex = color;
                cur.Add(ms.AppendEntity(e));
                tr.AddNewlyCreatedDBObject(e, true);
            }
            void Text(Point3d at, string s, double rot, TextHorizontalMode mode, short color = 256, double h = 3.0)
            {
                var t = new DBText { TextString = s, Height = h * f, TextStyleId = style, Rotation = rot, Position = at, HorizontalMode = mode, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at };
                Put(t, textLay, color);
                try { t.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }

            // ── 관 모양(JACK 1130 «관 모양인데 움직일 수 있는 PVI») — PVI 선(Civil 종단)은 그대로 끌어 고치고, 거기에 맞춰 관 하단 · 상단 두 줄을 그린다.
            //    PVI 를 고치면 이 두 줄도 라벨과 함께 다시 그려진다. 샘플 양식: 청록 두 줄.
            var pl = b.Ctx.Profile.Pvi;
            // 관 선 → 그 노선의 설계 종단(PVI 선): 관을 누르면 종단선이 대신 선택되게 적어 둔다
            ObjectId pipeProfile = CivilUtil.FromHandle(db, route.PipeProfileHandle);
            foreach (var old in _pipeOf.Where(kv => kv.Value == pipeProfile || kv.Key.IsErased).Select(kv => kv.Key).ToList()) _pipeOf.Remove(old);
            int total = 0;
            // ★[JACK 1130 «밸브가 들어갔으면 해당 라벨도 · 라벨 정렬도 맞춰서 다시»] 밸브 · 소화전도 곡관과 같은 지시선 라벨로 — 같은 부채꼴 정렬에 함께 넣는다
            //   선반 위 = 이름(글자 사이 띄움) · 아래 = 규격(없으면 관경) · 색 = 종류 색
            var apptColor = new Dictionary<BendMark, short>();
            var labelMarks = new List<BendMark>(marks);
            foreach (var ap in route.Appts)
            {
                var pipeL = route.PipeAt(Math.Clamp(ap.Sta, b.S0, b.S1));
                string spec = string.IsNullOrWhiteSpace(ap.Spec) ? DH.Pipe.Core.Profile.Guide.SpecOf(ap.Kind, pipeL.Dn, route.Std) : ap.Spec;      // 손으로 넣은 옛 밸브(규격 글 없음)도 제안과 같은 글
                var am = new BendMark(ap.Sta, false, 0, Array.Empty<double>(), DH.Pipe.Core.Model.Appurtenance.NameOf(ap.Kind), spec, pipeL.Dn);
                labelMarks.Add(am);
                apptColor[am] = Ops.ApptColor(ap.Kind);
            }
            labelMarks = labelMarks.OrderBy(m => m.Sta).ThenBy(m => m.Pieces.Length == 0 ? 2 : m.Vertical ? 1 : 0).ToList();
            // 평면 조각(장마다) → 모형 좌표 테두리: 평면 위의 가상 경계 · 장마다의 키맵에 쓴다
            double planBand = Ops.PlanBandMm(route);
            // 장 = 종단뷰 하나 또는 여럿(★[JACK 1201] 표고 차가 커서 중간에 축을 다시 세운 장은 뷰가 여럿) — 뷰마다 장 번호 · 그 장의 첫 뷰인지
            var sheetMap = Ops.ViewSheets(db, route);
            var sheetIx = new int[views.Count];
            var headOf = new bool[views.Count];
            for (int v = 0; v < views.Count; v++)
            {
                int me = sheetMap.TryGetValue(views[v].ObjectId, out int si) ? si : -1 - v;
                int before = v == 0 ? int.MinValue : sheetMap.TryGetValue(views[v - 1].ObjectId, out int sj) ? sj : -v;
                headOf[v] = v == 0 || me != before;
                sheetIx[v] = v == 0 ? 0 : sheetIx[v - 1] + (headOf[v] ? 1 : 0);
            }
            int nSheets = sheetIx[^1] + 1;
            var sheetRange = Enumerable.Range(0, nSheets).Select(q => (A: views.Where((_, v) => sheetIx[v] == q).Min(v => v.StationStart) - b.StaBase, B: views.Where((_, v) => sheetIx[v] == q).Max(v => v.StationEnd) - b.StaBase)).ToList();
            var sheetPieces = sheetRange.Select(r => DH.Pipe.Core.Draw.PlanStrip.Cut(b.Ctx.Plan, r.A, r.B, Math.Max(1, route.Std.ProfileHScale), planBand, Ops.PlanRule())).ToList();
            var sheetPolys = Ops.PiecePolygons(sheetPieces, f, planBand);
            // ★[JACK 1130 스샷 «키맵은 이게 아니야 — 노선도를 중심으로 A1 같이 도면 사이즈로 샘플처럼 나눈 키맵»]
            //   키맵 = 노선 + 장마다 «도면 크기 네모»(한 장이 담는 길이 × 평면 자리 높이 · 그 장 구간의 시작 → 끝 방향으로 놓음). 조각 테두리는 평면 위 가상 경계에만 쓴다
            var keyPolys = new List<List<Point2d[]>>();
            var keyRoute = new List<Point2d>();
            var keyOfSheet = new int[nSheets];
            {
                // ★[JACK 1130 스샷 «키맵은 종평면도를 그리려고 나눈 박스가 아니고 — 노선 구간을 자동으로 인식해 A1 사이즈 정도의 박스에 번호를 붙여 배치»]
                //   네모 = A1 종이(841 × 594) × 가로 축척 · 반듯하게(돌리지 않는다). 시점을 가운데 둔 네모에서 시작해, 노선이 네모를 나가는 변에 다음 네모를 붙인다:
                //   옆으로 나가면 같은 높이로 옆에 · 위아래로 나가면 나간 자리를 가운데로 위 · 아래에.
                double bw = DH.Pipe.Core.Draw.SheetGeom.PaperW * f, bh = DH.Pipe.Core.Draw.SheetGeom.PaperH * f;
                var plan = b.Ctx.Plan;
                int nPt = Math.Max(2, (int)Math.Min(4000, Math.Ceiling(plan.Length / (Math.Min(bw, bh) / 40))));
                var boxes = new List<(double X0, double Y0, double S0)>();
                var p0 = plan.PointAt(0);
                boxes.Add((p0.X - bw / 2, p0.Y - bh / 2, 0));
                for (int q = 0; q <= nPt; q++)
                {
                    double sv = plan.Length * q / nPt;
                    var p = plan.PointAt(sv);
                    keyRoute.Add(new Point2d(p.X, p.Y));
                    var (cx0, cy0, _) = boxes[^1];
                    double ox = p.X < cx0 ? cx0 - p.X : p.X > cx0 + bw ? p.X - (cx0 + bw) : 0, oy = p.Y < cy0 ? cy0 - p.Y : p.Y > cy0 + bh ? p.Y - (cy0 + bh) : 0;
                    if (ox <= 0 && oy <= 0) continue;
                    if (ox >= oy) boxes.Add((p.X < cx0 ? cx0 - bw : cx0 + bw, cy0, sv));
                    else boxes.Add((p.X - bw / 2, p.Y < cy0 ? cy0 - bh : cy0 + bh, sv));
                }
                foreach (var (x0, y0, _) in boxes)
                    keyPolys.Add(new List<Point2d[]> { new[] { new Point2d(x0, y0), new Point2d(x0 + bw, y0), new Point2d(x0 + bw, y0 + bh), new Point2d(x0, y0 + bh) } });
                // 이 장(종단뷰)의 가운데 측점이 든 네모 = 지금 장
                for (int v = 0; v < nSheets; v++)
                {
                    double mid = Math.Clamp((sheetRange[v].A + sheetRange[v].B) / 2, 0, plan.Length);
                    int at = 0;
                    for (int q = 0; q < boxes.Count; q++) if (boxes[q].S0 <= mid + 1e-9) at = q;
                    keyOfSheet[v] = at;
                }
            }
            Polyline Box(double x0, double y0, double x1, double y1)
            {
                var p = new Polyline();
                p.AddVertexAt(0, new Point2d(x0, y0), 0, 0, 0); p.AddVertexAt(1, new Point2d(x1, y0), 0, 0, 0);
                p.AddVertexAt(2, new Point2d(x1, y1), 0, 0, 0); p.AddVertexAt(3, new Point2d(x0, y1), 0, 0, 0);
                p.Closed = true;
                return p;
            }
            // 꾸밈 도구 — ★[JACK 1130 «범례 · 노트 · 키맵의 틀이 너무 형편없어 — 확 꾸며줘 · 샘플 dwg 참고»]
            //   샘플의 꼴: 둥근 은색 테두리 + 은색 제목 띠(기운 글씨) + 안쪽 둥근 판. 은색은 RGB 로 준다(흑백 출력 스타일이 까맣게 바꾸지 않는다 → 종이에도 회색으로 찍힌다)
            var silver = Autodesk.AutoCAD.Colors.Color.FromRgb(196, 200, 205);
            var steel = Autodesk.AutoCAD.Colors.Color.FromRgb(120, 128, 136);
            var ink = Autodesk.AutoCAD.Colors.Color.FromRgb(28, 30, 34);
            Polyline Round(double x0, double y0, double x1, double y1, double r, double width = 0)
            {
                const double bg = 0.41421356;        // 90° 호
                r = Math.Min(r, Math.Min(x1 - x0, y1 - y0) / 2 - 1e-9);
                var p = new Polyline();
                p.AddVertexAt(0, new Point2d(x0 + r, y0), 0, width, width); p.AddVertexAt(1, new Point2d(x1 - r, y0), bg, width, width);
                p.AddVertexAt(2, new Point2d(x1, y0 + r), 0, width, width); p.AddVertexAt(3, new Point2d(x1, y1 - r), bg, width, width);
                p.AddVertexAt(4, new Point2d(x1 - r, y1), 0, width, width); p.AddVertexAt(5, new Point2d(x0 + r, y1), bg, width, width);
                p.AddVertexAt(6, new Point2d(x0, y1 - r), 0, width, width); p.AddVertexAt(7, new Point2d(x0, y0 + r), bg, width, width);
                p.Closed = true;
                return p;
            }
            Polyline Bar(double x0, double x1, double yMid, double height)
            {
                var p = new Polyline();
                p.AddVertexAt(0, new Point2d(x0, yMid), 0, height, height); p.AddVertexAt(1, new Point2d(x1, yMid), 0, height, height);
                return p;
            }
            void PutC(Entity e, ObjectId lay, Autodesk.AutoCAD.Colors.Color c) { e.Color = c; Put(e, lay); e.Color = c; }
            void TextC(Point3d at, string str, double hgt, Autodesk.AutoCAD.Colors.Color c, TextHorizontalMode mode, double oblique = 0)
            {
                var t = new DBText { TextString = str, Height = hgt * f, TextStyleId = style, Position = at, HorizontalMode = mode, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at, Oblique = oblique };
                PutC(t, textLay, c);
                try { t.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            // ★[JACK 1130 «도곽에서 키맵 · 종단 · 평면 · 노트 · 범례 부분을 미리 정하고 거기에 맞춰 배치 · 절대다수 모양은 모형탭에서»]
            //   장 안 자리(종이 mm · 가이드 왼쪽 아래에서): 평면 = 위 왼쪽(높이 PlanBandMm · 배치탭이 가상 경계를 비춘다) · 종단 = 그 아래 ·
            //   오른쪽 칸(폭 144) = 위에서부터 KEY PLAN · 범례 · NOTE
            void RightColumn(double gx, double gy, int sheet)
            {
                double G(double mm) => mm * f;
                double planT = DH.Pipe.Core.Draw.SheetGeom.ContentT - DH.Pipe.Core.Draw.SheetGeom.Pad, planB = planT - planBand;
                double colL = DH.Pipe.Core.Draw.SheetGeom.DrawR - DH.Pipe.Core.Draw.SheetGeom.KeyColMm + 6, colR = DH.Pipe.Core.Draw.SheetGeom.DrawR - DH.Pipe.Core.Draw.SheetGeom.Pad;
                double botMm = DH.Pipe.Core.Draw.SheetGeom.DrawB + DH.Pipe.Core.Draw.SheetGeom.Pad;
                // 평면 자리(모형에서만 보이는 안내 — 가이드 레이어)
                Put(Box(gx + G(DH.Pipe.Core.Draw.SheetGeom.DrawL + DH.Pipe.Core.Draw.SheetGeom.Pad), gy + G(planB), gx + G(colL - 6), gy + G(planT)), guideLay);
                var pt = new DBText { TextString = "평면도 자리 — 도면화(배치탭)에서 이 장의 가상 경계를 비춤", Height = 3.5 * f, TextStyleId = style, Position = new Point3d(gx + G(DH.Pipe.Core.Draw.SheetGeom.DrawL + 8), gy + G(planT - 8), 0) };
                Put(pt, guideLay);
                // 칸 셋
                double keyB = planT - 150, legB = keyB - 6 - 150;
                (string Title, double Top, double Bot)[] boxes = { ("KEY PLAN", planT, keyB), ("범  례", keyB - 6, legB), ("NOTE", legB - 6, botMm) };
                foreach (var (title, top, bot) in boxes)
                {
                    // 바깥 = 굵은 은색 둥근 테 · 제목 = 은색 띠 위 기운 글씨 · 안 = 가는 둥근 판(두 줄)
                    PutC(Round(gx + G(colL), gy + G(bot), gx + G(colR), gy + G(top), G(5), 0.9 * f), lineLay, silver);
                    PutC(Bar(gx + G(colL + 3.5), gx + G(colR - 3.5), gy + G(top - 6.2), G(7.2)), lineLay, silver);
                    PutC(Bar(gx + G(colL + 3.5), gx + G(colL + 5.5), gy + G(top - 6.2), G(7.2)), lineLay, steel);
                    PutC(Bar(gx + G(colR - 5.5), gx + G(colR - 3.5), gy + G(top - 6.2), G(7.2)), lineLay, steel);
                    TextC(new Point3d(gx + G(colL + 10), gy + G(top - 6.2), 0), title, 4.2, ink, TextHorizontalMode.TextLeft, 0.26);
                    PutC(Round(gx + G(colL + 2.5), gy + G(bot + 2.5), gx + G(colR - 2.5), gy + G(top - 11), G(3.5), 0.35 * f), lineLay, steel);
                    PutC(Round(gx + G(colL + 3.6), gy + G(bot + 3.6), gx + G(colR - 3.6), gy + G(top - 12.1), G(2.8)), lineLay, steel);
                }
                // KEY PLAN: 노선 + 번호 붙은 A1 크기 네모(북쪽이 위 · 칸에 맞춰 줄임) · 지금 장이 든 네모는 빨강 굵게
                var all = keyPolys.SelectMany(x => x).SelectMany(x => x).ToList();
                if (all.Count > 0)
                {
                    double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
                    double bw = G(colR - colL - 16), bh = G(150 - 10 - 16);
                    double k = Math.Min(bw / Math.Max(1e-6, x1 - x0), bh / Math.Max(1e-6, y1 - y0));
                    double cx = gx + G((colL + colR) / 2), cy = gy + G((keyB + planT - 10) / 2);
                    Point2d M(Point2d p) => new(cx + (p.X - (x0 + x1) / 2) * k, cy + (p.Y - (y0 + y1) / 2) * k);
                    for (int sIdx = 0; sIdx < keyPolys.Count; sIdx++)
                    {
                        bool me = sIdx == keyOfSheet[sheet];
                        double sx = 0, sy = 0; int cnt = 0;
                        foreach (var poly in keyPolys[sIdx])
                        {
                            var pl2 = new Polyline();
                            for (int q = 0; q < poly.Length; q++) { var m = M(poly[q]); pl2.AddVertexAt(q, m, 0, 0, 0); }
                            pl2.Closed = true;
                            if (me) pl2.ConstantWidth = 0.5 * f;
                            Put(pl2, lineLay, (short)(me ? 1 : 7));
                            var c1 = M(poly[0]); var c4 = M(poly[2]);
                            sx += (c1.X + c4.X) / 2; sy += (c1.Y + c4.Y) / 2; cnt++;
                        }
                        if (cnt > 0) Text(new Point3d(sx / cnt, sy / cnt, 0), (sIdx + 1).ToString("00"), 0, TextHorizontalMode.TextCenter, (short)(me ? 1 : 7), 2.5);
                    }
                    // 노선(청록)
                    {
                        var rl = new Polyline();
                        for (int q = 0; q < keyRoute.Count; q++) rl.AddVertexAt(q, M(keyRoute[q]), 0, 0, 0);
                        rl.ConstantWidth = 0.4 * f;
                        Put(rl, pipeLay);
                    }
                    // 방위(북)
                    double ax = gx + G(colL + 10), ay = gy + G(planT - 26);
                    Put(new Line(new Point3d(ax, ay - G(6), 0), new Point3d(ax, ay + G(6), 0)), lineLay, 7);
                    Put(new Line(new Point3d(ax, ay + G(6), 0), new Point3d(ax - G(2), ay + G(1), 0)), lineLay, 7);
                    Put(new Line(new Point3d(ax, ay + G(6), 0), new Point3d(ax + G(2), ay + G(1), 0)), lineLay, 7);
                    Text(new Point3d(ax, ay + G(9), 0), "N", 0, TextHorizontalMode.TextCenter, 7, 3.0);
                }
                // 범례 — ★[JACK 1130 범례 샘플 스샷 «여기에 소화전도 추가»] «명 칭 | 기 호» 표: 관로 · 제수밸브 · 공기밸브 · 이토밸브 · 소화전(+ 지장물이 있으면)
                {
                    var items = new List<(string Name, string Tag, short Color)> { ("관 로", "", 4), ("제 수 밸 브", "J", 5), ("공 기 밸 브", "A", 4), ("이 토 밸 브", "D", 3), ("소 화 전", "火", 1) };
                    if (route.Obstacles.Count > 0) items.Add(("지 장 물", "*", 6));
                    double tL = colL + 12, tR = colR - 12, tM = tL + (tR - tL) * 0.56, headH = 12;
                    double tTop = keyB - 6 - 12 - 8, rowH = Math.Min(15, (tTop - headH - (legB + 8)) / items.Count), tBot = tTop - headH - rowH * items.Count;
                    // 표: 둥근 은색 테 · 머리띠(은색 채움 · 짙은 글씨) · 줄은 가는 회색 · 명칭 칸과 기호 칸 사이 두 줄
                    PutC(Bar(gx + G(tL + 1.2), gx + G(tR - 1.2), gy + G(tTop - headH / 2), G(headH - 2.4)), lineLay, silver);
                    PutC(Round(gx + G(tL), gy + G(tBot), gx + G(tR), gy + G(tTop), G(4), 0.6 * f), lineLay, silver);
                    PutC(new Line(new Point3d(gx + G(tM - 0.5), gy + G(tBot + 1), 0), new Point3d(gx + G(tM - 0.5), gy + G(tTop - 1), 0)), lineLay, steel);
                    PutC(new Line(new Point3d(gx + G(tM + 0.5), gy + G(tBot + 1), 0), new Point3d(gx + G(tM + 0.5), gy + G(tTop - 1), 0)), lineLay, steel);
                    PutC(new Line(new Point3d(gx + G(tL + 1), gy + G(tTop - headH), 0), new Point3d(gx + G(tR - 1), gy + G(tTop - headH), 0)), lineLay, steel);
                    TextC(new Point3d(gx + G((tL + tM) / 2), gy + G(tTop - headH / 2), 0), "명    칭", 3.6, ink, TextHorizontalMode.TextCenter);
                    TextC(new Point3d(gx + G((tM + tR) / 2), gy + G(tTop - headH / 2), 0), "기    호", 3.6, ink, TextHorizontalMode.TextCenter);
                    for (int r = 0; r < items.Count; r++)
                    {
                        var (name, tag, color) = items[r];
                        double yc = tTop - headH - rowH * (r + 0.5), ym = gy + G(yc), xc = gx + G((tM + tR) / 2);
                        if (r > 0) PutC(new Line(new Point3d(gx + G(tL + 1), gy + G(yc + rowH / 2), 0), new Point3d(gx + G(tR - 1), gy + G(yc + rowH / 2), 0)), lineLay, steel);
                        Text(new Point3d(gx + G((tL + tM) / 2), ym, 0), name, 0, TextHorizontalMode.TextCenter, 7, 3.0);
                        if (tag.Length == 0)
                        {
                            var pl3 = new Polyline();
                            pl3.AddVertexAt(0, new Point2d(xc - G(16), ym), 0, 0, 0); pl3.AddVertexAt(1, new Point2d(xc + G(16), ym), 0, 0, 0);
                            pl3.ConstantWidth = 0.8 * f;
                            Put(pl3, pipeLay);
                        }
                        else if (tag == "*") Put(new Ellipse(new Point3d(xc, ym, 0), Vector3d.ZAxis, new Vector3d(G(4.5), 0, 0), 0.55, 0, 2 * Math.PI), lineLay, color);
                        else
                        {
                            var kindL = tag switch { "A" => DH.Pipe.Core.Model.ApptKind.AirValve, "D" => DH.Pipe.Core.Model.ApptKind.Drain, "J" => DH.Pipe.Core.Model.ApptKind.GateValve, _ => DH.Pipe.Core.Model.ApptKind.Hydrant };
                            Put(Ops.ApptSymbol(db, tr, new Point3d(xc, ym, 0), f * 1.25, kindL), lineLay, 256);
                        }
                    }
                }
                // NOTE: 줄마다 · 칸보다 길면 다음 줄로 넘긴다
                {
                    const int perLine = 38;
                    double y = legB - 6 - 12 - 8;
                    foreach (string raw in (route.Std.SheetNotes ?? "").Replace("\r", "").Split('\n'))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0) continue;
                        bool first = true;
                        while (line.Length > 0 && y > botMm + 4)
                        {
                            string part = line.Length > perLine + 2 ? line.Substring(0, perLine) : line;       // 두 글자쯤 남는 것은 줄을 넘기지 않는다
                            line = line.Substring(part.Length);
                            Text(new Point3d(gx + G(colL + (first ? 8 : 13)), gy + G(y), 0), part, 0, TextHorizontalMode.TextLeft, 7, 2.5);
                            y -= 5.5; first = false;
                        }
                        y -= 1.5;
                    }
                }
            }
            // ★[JACK 1130 «주황색 가이드 도곽 안에 · 축척으로 도면 분리»] 장(종단뷰)마다 그 측점 구간의 것만 그린다
            for (int vi = 0; vi < views.Count; vi++)
            {
            var pv = views[vi];
            cur = ids;
            double va = pv.StationStart - b.StaBase, vb = pv.StationEnd - b.StaBase;
            bool lastView = vi == views.Count - 1;
            bool InView(double sv) => sv >= va - 1e-6 && (lastView ? sv <= vb + 1e-6 : sv < vb - 1e-6);
            for (int i = 0; i + 1 < pl.Count; i++)
            {
                double od = route.PipeAt((pl[i].S + pl[i + 1].S) / 2).Od;
                double x1 = 0, y1 = 0, x2 = 0, y2 = 0, x3 = 0, y3 = 0, x4 = 0, y4 = 0;
                // 이 장의 구간으로 자른다
                double ca = Math.Max(pl[i].S, va), cb = Math.Min(pl[i + 1].S, vb);
                if (cb - ca < 1e-6) continue;
                double dS = pl[i + 1].S - pl[i].S;
                double za = pl[i].Z + (pl[i + 1].Z - pl[i].Z) * (ca - pl[i].S) / dS, zb = pl[i].Z + (pl[i + 1].Z - pl[i].Z) * (cb - pl[i].S) / dS;
                if (!pv.FindXYAtStationAndElevation(b.StaBase + ca, za, ref x1, ref y1) || !pv.FindXYAtStationAndElevation(b.StaBase + cb, zb, ref x2, ref y2)) continue;
                if (!pv.FindXYAtStationAndElevation(b.StaBase + ca, za + od, ref x3, ref y3) || !pv.FindXYAtStationAndElevation(b.StaBase + cb, zb + od, ref x4, ref y4)) continue;
                // 관 하단 · 상단 두 줄을 늘 그린다 — 배치탭(종평면도)에서는 Civil 종단뷰를 숨기고 이 선을 본다.
                //   PVI 선(Civil 종단)과 겹치는 줄을 눌러도 그 자리에서 Civil 설계 종단이 대신 골라진다(_pipeOf) → PVI 손잡이가 나온다
                if (true) { Put(new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0)), pipeLay); if (!pipeProfile.IsNull) _pipeOf[cur[cur.Count - 1]] = pipeProfile; }
                if (true) { Put(new Line(new Point3d(x3, y3, 0), new Point3d(x4, y4, 0)), pipeLay); if (!pipeProfile.IsNull) _pipeOf[cur[cur.Count - 1]] = pipeProfile; }
            }

            // 지반선(회색) — Civil 지반 종단과 같은 자리에 일반 선으로도 그린다(배치탭에서 보이는 것은 이 선)
            {
                var gp = new Polyline();
                void GAdd(double sv)
                {
                    double gx = 0, gy = 0;
                    if (pv.FindXYAtStationAndElevation(b.StaBase + sv, Math.Clamp(b.Ground.At(sv), pv.ElevationMin, pv.ElevationMax), ref gx, ref gy)) gp.AddVertexAt(gp.NumberOfVertices, new Point2d(gx, gy), 0, 0, 0);
                }
                double ga = Math.Max(va, b.S0), gb = Math.Min(vb, b.S1);
                GAdd(ga);
                foreach (var p in b.Ground.Points()) if (p.X > ga + 1e-6 && p.X < gb - 1e-6) GAdd(p.X);
                GAdd(gb);
                if (gp.NumberOfVertices >= 2) Put(gp, groundLay); else gp.Dispose();
            }

            // ── 관경 · 구간 공법 — ★[JACK 1201 스샷 «오픈컷이나 구경 같은 것을 아래에 표현한 것도 참고 — 우리도 똑같이»]
            //    샘플 양식: 그래프 바닥(띠 표 바로 위)에 두 줄 — 위 = 관경(관종) · 아래 = 공법. 줄마다 양쪽 화살표 치수선, 선 위에 이름 · 선 아래에 «L=…M».
            {
                double xq = 0, yBot = 0;
                // ★[JACK 1203 스샷 «한 페이지에서 세로 축척만 분리된 도면인데 맨 아래 관종 · 오픈컷 구간이 계속 반복되어 너무 복잡 — 통일되게 하나로» ·
                //   «구간 · 관종이 바뀌어도 세로를 나누지 않은 상태와 똑같아야»] 한 장을 표고 단차로 여러 조각(뷰)으로 끊었어도
                //   관경 · 공법 줄은 «장에 한 번» — 장의 첫 조각에서 장 전체 범위로 그린다(조각들은 가로로 이어져 있고 바닥이 나란하다 · 가로 1 m = 도면 1 단위)
                int SheetOf(int w) => sheetMap.TryGetValue(views[w].ObjectId, out int sn) ? sn : w;
                bool firstOfSheet = vi == 0 || SheetOf(vi - 1) != SheetOf(vi);
                double sheetB = vb;
                for (int w = vi + 1; w < views.Count && SheetOf(w) == SheetOf(vi); w++) sheetB = views[w].StationEnd - b.StaBase;
                double msA = Math.Max(va, b.S0), msB = Math.Min(sheetB, b.S1);
                if (firstOfSheet && msB - msA > 1e-6 && pv.FindXYAtStationAndElevation(b.StaBase + msA, pv.ElevationMin, ref xq, ref yBot))
                {
                    double XAt(double sv) => xq + (sv - msA);      // 장 안의 측점 → 가로 자리(다른 조각의 측점도)
                    List<(double A, double B, string Name)> Merge(Func<double, string> nameAt, IEnumerable<double> breaks)
                    {
                        var cuts = new List<double> { b.S0, b.S1 };
                        foreach (double c in breaks) cuts.Add(Math.Clamp(c, b.S0, b.S1));
                        cuts.Sort();
                        var res = new List<(double A, double B, string Name)>();
                        for (int ci = 0; ci + 1 < cuts.Count; ci++)
                        {
                            if (cuts[ci + 1] - cuts[ci] < 1e-3) continue;
                            string nm = nameAt((cuts[ci] + cuts[ci + 1]) / 2);
                            if (res.Count > 0 && res[^1].Name == nm) res[^1] = (res[^1].A, cuts[ci + 1], nm);
                            else res.Add((cuts[ci], cuts[ci + 1], nm));
                        }
                        return res;
                    }
                    var pipeRows = Merge(sv => { var pp = route.PipeAt(sv); return $"D{pp.Dn}({pp.Material})"; }, route.Runs.SelectMany(r => new[] { r.StaFrom, r.StaTo }));
                    var methodRows = Merge(sv => { var mm = route.MethodAt(sv); return MethodSpan.NameOf(mm.Kind) + (mm.TrenchType.Length > 0 ? "(" + mm.TrenchType + ")" : ""); },
                        route.Methods.SelectMany(mm => new[] { mm.StaFrom, mm.StaTo }));
                    // ★[JACK 1202 스샷 «OPEN CUT · 조립식 간이 흙막이처럼 겹치면 작은 구간은 지시선으로 빼서 — 떡지지 않게»]
                    //   글(이름 · L=)이 그 구간의 치수선 안에 안 들어가면 치수선 가운데에서 지시선을 위로 올려 선반 위에 «이름  L=…M» 을 적는다.
                    //   선반은 두 줄(관경 · 공법) 위쪽에 놓고, 서로 겹치면 한 단씩 올린다. 오른쪽으로 뻗되 그림 끝을 넘으면 왼쪽으로.
                    var shelves = new List<(double X0, double X1, int Level)>();
                    double xLimA = XAt(msA), xLimB = XAt(msB);
                    double shelfBase = yBot + 20.5 * f;
                    void Leader(double mx, double yd, string text)
                    {
                        double w = DH.Pipe.Core.Draw.DrawList.TextWidth(text, 2.5 * f) + 2 * f;
                        bool left = mx + w > xLimB && mx - w >= xLimA;
                        double x0 = left ? mx - w : mx, x1 = left ? mx : mx + w;
                        int lv = 0;
                        while (shelves.Any(q => q.Level == lv && q.X0 < x1 + 2 * f && q.X1 > x0 - 2 * f)) lv++;
                        shelves.Add((x0, x1, lv));
                        double ys = shelfBase + lv * 4.2 * f;
                        Put(new Line(new Point3d(mx, yd, 0), new Point3d(mx, ys, 0)), lineLay, 1);
                        Put(new Line(new Point3d(x0, ys, 0), new Point3d(x1, ys, 0)), lineLay, 1);
                        Text(new Point3d(left ? x1 - 1 * f : x0 + 1 * f, ys + 2.0 * f, 0), text, 0, left ? TextHorizontalMode.TextRight : TextHorizontalMode.TextLeft, 7, 2.5);
                    }
                    void Row(List<(double A, double B, string Name)> spans, double yd)
                    {
                        foreach (var (sA, sB, name) in spans)
                        {
                            double qa = Math.Max(sA, msA), qb = Math.Min(sB, msB);
                            if (qb - qa < 1e-6) continue;
                            double xa = XAt(qa), xb2 = XAt(qb);
                            Put(new Line(new Point3d(xa, yd, 0), new Point3d(xb2, yd, 0)), lineLay, 1);
                            double ah = Math.Min(2.2 * f, (xb2 - xa) * 0.4), aw = ah * 0.3;
            // ★[JACK 1203 «시작 장과 끝 장에만 화살표가 있고 중간에 있는 건 없어 — 모든 장마다 시종점에 화살표»]
                            //   장 · 단차가 잘라 낸 끝에도 화살표와 끝 금을 그린다(예전에는 구간의 진짜 시작 · 끝에만)
                            {
                                Put(new Line(new Point3d(xa, yd - 1.6 * f, 0), new Point3d(xa, yd + 1.6 * f, 0)), lineLay, 1);
                                Put(new Solid(new Point3d(xa, yd, 0), new Point3d(xa + ah, yd + aw, 0), new Point3d(xa + ah, yd - aw, 0)), lineLay, 1);
                            }
                            {
                                Put(new Line(new Point3d(xb2, yd - 1.6 * f, 0), new Point3d(xb2, yd + 1.6 * f, 0)), lineLay, 1);
                                Put(new Solid(new Point3d(xb2, yd, 0), new Point3d(xb2 - ah, yd + aw, 0), new Point3d(xb2 - ah, yd - aw, 0)), lineLay, 1);
                            }
                            // 글은 이 조각의 가운데에(구간이 여러 장 · 조각에 걸치면 조각마다 적힌다) — 좁으면 이름만
                            double mx = (xa + xb2) / 2;
                            string nameText = name.ToUpperInvariant(), lenText = $"L={sB - sA:0.00}M";
                            double need = Math.Max(DH.Pipe.Core.Draw.DrawList.TextWidth(nameText, 2.5 * f), DH.Pipe.Core.Draw.DrawList.TextWidth(lenText, 2.5 * f)) + 1.5 * f;
                            if (xb2 - xa >= need)
                            {
                                Text(new Point3d(mx, yd + 2.3 * f, 0), nameText, 0, TextHorizontalMode.TextCenter, 7, 2.5);
                                Text(new Point3d(mx, yd - 2.3 * f, 0), lenText, 0, TextHorizontalMode.TextCenter, 7, 2.5);
                            }
                            else Leader(mx, yd, nameText + "  " + lenText);
                        }
                    }
                    // ★[JACK 1203 «구배 라벨하고 간혹 겹치니깐 좀 위로»] 두 줄을 3 mm 올림(바로 아래 띠 표의 구배 글과 떨어지게)
                    Row(pipeRows, yBot + 16.2 * f);
                    Row(methodRows, yBot + 7.6 * f);
                }
            }

            // ── 횡단공 — ★[JACK 1202 «추진 · 하천 횡단을 도면화에 반영»] 종단: 추진 = 수직구(땅에서 바닥까지의 네모) + 케이싱 두 줄 · 하천 = 하상 아래 토피 치수
            try
            {
                var cross = DH.Pipe.Core.Quantity.Crossings.Build(b.Ctx, b.Ground);
                bool XY(double sta, double z, out Point3d p)
                {
                    double x = 0, y = 0;
                    bool ok = pv.FindXYAtStationAndElevation(b.StaBase + sta, Math.Clamp(z, pv.ElevationMin, pv.ElevationMax), ref x, ref y);
                    p = new Point3d(x, y, 0);
                    return ok;
                }
                foreach (var sh in cross.Shafts)
                {
                    double sa = Math.Max(va, sh.Sta - sh.L / 2), sb = Math.Min(vb, sh.Sta + sh.L / 2);
                    if (sb - sa < 0.05) continue;
                    if (!XY(sa, sh.GroundZ, out var p0) || !XY(sa, sh.BottomZ, out var p1) || !XY(sb, sh.BottomZ, out var p2) || !XY(sb, sh.GroundZ, out var p3)) continue;
                    var shaftPl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    int vk = 0;
                    foreach (var q in new[] { p0, p1, p2, p3 }) shaftPl.AddVertexAt(vk++, new Point2d(q.X, q.Y), 0, 0, 0);
                    Put(shaftPl, lineLay, 6);
                    // 벽 표시: 양쪽 벽 안쪽에 얇은 선(가시설)
                    double wt = Math.Min(1.2 * f, (p3.X - p0.X) * 0.2);
                    Put(new Line(new Point3d(p0.X + wt, p0.Y, 0), new Point3d(p1.X + wt, p1.Y, 0)), lineLay, 6);
                    Put(new Line(new Point3d(p3.X - wt, p3.Y, 0), new Point3d(p2.X - wt, p2.Y, 0)), lineLay, 6);
                    Text(new Point3d((p0.X + p3.X) / 2, Math.Max(p0.Y, p3.Y) + 6.0 * f, 0), sh.Name, 0, TextHorizontalMode.TextCenter, 6, 2.5);
                    Text(new Point3d((p0.X + p3.X) / 2, Math.Max(p0.Y, p3.Y) + 2.6 * f, 0), $"{sh.SizeText} H={sh.Depth:0.00}", 0, TextHorizontalMode.TextCenter, 6, 2.2);
                }
                foreach (var j in cross.Jacks)
                {
                    double sa = Math.Max(va, j.StaFrom), sb = Math.Min(vb, j.StaTo);
                    if (sb - sa < 0.05) continue;
                    foreach (double dz in new[] { j.CasingOd / 2, -j.CasingOd / 2 })
                        if (XY(sa, j.CenterZ + dz, out var q0) && XY(sb, j.CenterZ + dz, out var q1)) Put(new Line(q0, q1), lineLay, 6);
                    if (XY((sa + sb) / 2, j.CenterZ - j.CasingOd / 2, out var qm))
                        Text(new Point3d(qm.X, qm.Y - 3.0 * f, 0), $"추진 케이싱 Ø{j.CasingOd * 1000:0} L={j.Length:0.00}M", 0, TextHorizontalMode.TextCenter, 6, 2.5);
                }
                foreach (var rv in cross.Rivers)
                {
                    if (rv.BedSta < va - 1e-6 || rv.BedSta > vb + 1e-6 || rv.Cover <= 0.01) continue;
                    if (!XY(rv.BedSta, rv.BedZ, out var t0) || !XY(rv.BedSta, rv.CrownZ, out var t1)) continue;
                    // 하상에서 관 위까지의 치수선(양 끝 눈금) + 글
                    Put(new Line(t0, t1), lineLay, 5);
                    foreach (var q in new[] { t0, t1 }) Put(new Line(new Point3d(q.X - 1.2 * f, q.Y, 0), new Point3d(q.X + 1.2 * f, q.Y, 0)), lineLay, 5);
                    Text(new Point3d(t0.X + 2.0 * f, (t0.Y + t1.Y) / 2, 0), $"하상 아래 토피 {rv.Cover:0.00}", 0, TextHorizontalMode.TextLeft, 5, 2.5);
                    Text(new Point3d(t0.X, t0.Y + 3.0 * f, 0), $"하상 EL.{rv.BedZ:0.00}", 0, TextHorizontalMode.TextCenter, 5, 2.2);
                }
            }
            catch (System.Exception ex) { PipeLog.Line("[종단 횡단공] " + ex.Message); }

            // ── 밸브 · 소화전 — ★[JACK 1130 «밸브 자리 제안을 눌러도 아무것도 안 돼»] 종단에도 그린다: 관 위에 기호(종류 색 고리 + 약호) · 지반 위로 짧은 선 + 이름
            foreach (var ap in route.Appts)
            {
                double sv = Math.Clamp(ap.Sta, b.S0, b.S1);
                if (!InView(sv)) continue;
                var pipeA = route.PipeAt(sv);
                double zc = b.Ctx.Profile.At(sv) + pipeA.Od / 2, ax = 0, ay = 0, gx2 = 0, gy2 = 0;
                if (!pv.FindXYAtStationAndElevation(b.StaBase + sv, Math.Clamp(zc, pv.ElevationMin, pv.ElevationMax), ref ax, ref ay)) continue;
                var at3 = new Point3d(ax, ay, 0);
                { var sym = Ops.ApptSymbol(db, tr, at3, f, ap.Kind); Put(sym, lineLay, 256); Ops.TagAppt(db, tr, sym, ap.Id); }      // 블록 하나 · 지우면 그 밸브가 지워진다
                if (pv.FindXYAtStationAndElevation(b.StaBase + sv, Math.Clamp(b.Ground.At(sv), pv.ElevationMin, pv.ElevationMax), ref gx2, ref gy2) && gy2 > ay + 3.3 * f)
                    Put(new Line(new Point3d(ax, ay + 3.3 * f, 0), new Point3d(ax, gy2, 0)), lineLay, Ops.ApptColor(ap.Kind));
            }

            // ── 곡관 라벨. 같은 자리(수평 · 수직이 한 측점)의 곡관은 지시선 하나에서 위아래로 갈라 적는다(JACK 1130 «1개 지시선에서 위아래로 분기»).
            //    가까운 라벨끼리는 선반이 겹치지 않게 지시선을 한 단씩 더 높이 세운다(«겹치지 않게 알아서 간격을 위아래로»).
            var groups = new List<List<BendMark>>();
            foreach (var m in labelMarks)
            {
                if (!InView(Math.Clamp(m.Sta, b.S0, b.S1))) continue;
                if (groups.Count > 0 && Math.Abs(groups[^1][0].Sta - m.Sta) < 0.5) groups[^1].Add(m);
                else groups.Add(new List<BendMark> { m });
            }
            // ★[JACK 1130 스샷 «라벨이 죄다 겹쳐 보임 — 샘플처럼 겹치지 않게 올라가야»] 샘플의 부채꼴 배치:
            //   · 측점 글은 지시선의 아래쪽(지반 바로 위)에 세로로 — 선반(곡관 글)이 놓이는 높이와 섞이지 않게
            //   · 가까이 모인 지시선은 한 무리로 보고, 오른쪽으로 뻗는 선반은 왼쪽 지시선일수록 높게(오른쪽으로 갈수록 낮게) 세운다
            //     → 선반이 뒤 지시선의 꼭대기 위를 지나가므로 선과 글이 서로 안 걸린다
            //   · 무리가 크면(5개부터) 왼쪽 절반은 선반을 왼쪽 위로 뻗는다(샘플의 좌우 부채)
            int n = 0;
            const double Step = DH.Pipe.Core.Profile.LabelStack.ShelfStep;          // 한 지시선에서 갈라지는 선반 사이
            const double TextHalf = DH.Pipe.Core.Profile.LabelStack.ShelfTextHalf;  // 선반에서 글 바깥까지(위 · 아래)
            var stems = new List<(double X, double Y, double S, List<BendMark> Marks, string Sta)>();
            foreach (var grp in groups)
            {
                double x = 0, y = 0;
                double st = Math.Clamp(grp[0].Sta, b.S0, b.S1);
                if (!pv.FindXYAtStationAndElevation(b.StaBase + st, b.Ground.At(st), ref x, ref y)) continue;
                stems.Add((x, y, st, grp, "No." + DH.Pipe.Core.Quantity.StationPlan.Name(grp[0].Sta, iv)));
            }
            // 배치(측점 글 자리 · 선반 높이 · 왼쪽/오른쪽 부채)는 LabelStack.Layout 한 곳에서 정한다 — 축척을 정할 때 라벨 높이를 재는 것과 같은 함수
            //   ★[JACK 1130 스샷 «측점이 너무 떡질 경우 2D 처럼 생략»] 앞 지시선과 글 한 줄(4.2)보다 가까우면 그 측점 글은 안 쓴다(띠 표에 측점이 있다)
            var lay = DH.Pipe.Core.Profile.LabelStack.Layout(stems.Select(q => new DH.Pipe.Core.Profile.LabelStack.Stem(q.X / f, q.Y / f, q.Marks.Count, q.Sta.Length, q.Marks.Any(m => m.Pieces.Length > 1))).ToList());
            var textLo = lay.Select(q => q.TextLo * f).ToArray();
            var textHi = lay.Select(q => q.TextHi * f).ToArray();
            var textX = lay.Select(q => q.TextX * f).ToArray();      // 측점 글의 가로 자리(겹치면 왼쪽으로 밀린 자리 — JACK 1207)
            var lows = lay.Select(q => q.Low * f).ToArray();         // 그 지시선의 가장 낮은 선반 높이
            var left = lay.Select(q => q.Left).ToArray();            // 선반을 왼쪽으로 뻗는가
            // 선반의 글 띠(선반 ± 글 높이)를 모아 둔다 — 다른 지시선이 그 띠를 지나가야 하면 그 구간은 선을 긋지 않는다
            //   ★[JACK 1130 스샷 «어쩔 수 없을 땐 기존 지시선이 가린 듯한 모습으로»] 샘플처럼 글이 선을 가린 꼴
            var bandsOf = new List<(double X, double Y, double Ax, double Ay, double Len, int Stem)>();
            for (int k = 0; k < stems.Count; k++)
                for (int q = 0; q < stems[k].Marks.Count; q++)
                    bandsOf.Add((stems[k].X, lows[k] + Step * q * f, left[k] ? -c30 : c30, s30, (stems[k].Marks[q].Pieces.Length > 1 ? 44 : 33) * f, k));
            void StemLine(int self, double x, double y0, double y1)
            {
                var cuts = new List<(double A, double B)>();
                foreach (var sb in bandsOf)
                {
                    if (sb.Stem == self) continue;
                    double u = (x - sb.X) / sb.Ax;                         // 선반을 따라간 거리
                    if (u < 1.0 * f || u > sb.Len + 1.0 * f) continue;
                    double yc = sb.Y + u * sb.Ay, half = TextHalf * f / c30;
                    cuts.Add((yc - half, yc + half));
                }
                cuts.Sort((p, q) => p.A.CompareTo(q.A));
                double from = y0;
                foreach (var (ca, cb) in cuts)
                {
                    if (cb <= from) continue;
                    if (ca >= y1) break;
                    if (ca > from + 1e-9) Put(new Line(new Point3d(x, from, 0), new Point3d(x, Math.Min(ca, y1), 0)), lineLay);
                    from = Math.Max(from, cb);
                }
                if (from < y1 - 1e-9) Put(new Line(new Point3d(x, from, 0), new Point3d(x, y1, 0)), lineLay);
            }
            for (int k = 0; k < stems.Count; k++)
            {
                var (x, y, _, grp, staText) = stems[k];
                double stemTop = lows[k] + Step * (grp.Count - 1) * f;
                StemLine(k, x, y, stemTop);
                Text(new Point3d(textX[k], textLo[k], 0), staText, Math.PI / 2, TextHorizontalMode.TextLeft);
                double ax = left[k] ? -c30 : c30, ay = s30;            // 선반이 뻗는 방향
                double ux = left[k] ? s30 : -s30, uy = c30;            // 선반의 위쪽
                double rot = left[k] ? -Math.PI / 6 : Math.PI / 6;
                var mode = left[k] ? TextHorizontalMode.TextRight : TextHorizontalMode.TextLeft;
                for (int q = 0; q < grp.Count; q++)
                {
                    var m = grp[q];
                    double ty = lows[k] + Step * q * f;
                    short color = apptColor.TryGetValue(m, out short ac) ? ac : (short)(m.Vertical ? 3 : 256);
                    double len = (m.Pieces.Length > 1 ? 44 : 33) * f;
                    Put(new Line(new Point3d(x, ty, 0), new Point3d(x + len * ax, ty + len * ay, 0)), lineLay);
                    // 선반 위 = 종류(글자 사이를 띄운다) · 아래 = 규격
                    Text(new Point3d(x + 4 * f * ax + 2.3 * f * ux, ty + 4 * f * ay + 2.3 * f * uy, 0), string.Join(" ", m.Title.ToCharArray()), rot, mode, color);
                    Text(new Point3d(x + 3 * f * ax - 2.3 * f * ux, ty + 3 * f * ay - 2.3 * f * uy, 0), m.Text, rot, mode, color);
                    if (m.Pieces.Length > 0) n++;          // 돌려주는 수 = 곡관 라벨 수(밸브 라벨은 세지 않는다)
                }
            }

            // ── 축 · 띠 표(JACK 1130 «샘플 파일과 같은 스타일 · 밴드») — Civil 의 격자 · 제목은 끄고(ProfileStyles) 샘플 양식으로 직접 그린다:
            //    왼쪽 표고 축(빨강 두 줄 · 표고 글) · 아래 띠 표(테두리 청록 · 줄 빨강 · 줄 높이 15 · 글 2.5 세로):
            //    위에서부터 구배 · 토피 · 관저고 · 지반고 · 누가거리 · 구간거리 · 측점
            cur = bandIds;
            try
            {
                // ── 축 · 띠 표 · 꾸밈 — ★[JACK 1130 «그래프 축 · 밴드 꾸미는 것 · 글상자 꾸민 것 · 축척바 · VH 축척 화살표 등 모두 부지정지 애드인 그대로»]
                //    부지정지 종단도의 치수 · 색: 띠 표 칸 20 mm 정사각 · 그래프와 10 mm 띄움 · 제목칸 이중 테두리(0.5 · 1.0 mm 안쪽) ·
                //    체스판 표고바(폭 2.1 mm · 축선에 붙임) · 표고 숫자를 받치는 눈금선 · 표 왼쪽 아래 4 mm 밖에 ㄴ자 V · H 화살표(블록 DH_축척배너) ·
                //    지반에서 내린 세로줄 · 색 = 굵은 표선 청록(4) · 가는 선 빨강(1) · 제목 글 자홍(6) · 값 글 초록(3) · 글 높이 4.0 / 2.5
                double xL = 0, yB = 0, xR = 0, yT = 0;
                double e0 = pv.ElevationMin, e1 = pv.ElevationMax, st0 = pv.StationStart, st1 = pv.StationEnd;
                if (pv.FindXYAtStationAndElevation(st0, e0, ref xL, ref yB) && pv.FindXYAtStationAndElevation(st1, e1, ref xR, ref yT) && yT > yB && xR > xL)
                {
                    double perM = (yT - yB) / Math.Max(1e-9, e1 - e0);
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    // 표고바(체스판) + 표고 숫자
                    double major = new[] { 1.0, 2, 5, 10, 20, 50, 100 }.FirstOrDefault(v => v * perM >= 12 * f, 100);
                    int rowsPer = 5;
                    double RowMm(int k) => major / k * perM / f;
                    if (RowMm(rowsPer) < 3.0 || RowMm(rowsPer) > 15.0) rowsPer = new[] { 1, 2, 4, 5, 8, 10, 20 }.OrderBy(k => Math.Abs(RowMm(k) - 8.0)).First();
                    double rowM = major / rowsPer, barW = 2.1 * f, bxR = xL, bxL = xL - barW, bxM = (bxL + bxR) / 2;
                    double YofE(double z) => yB + (z - e0) * perM;
                    double zStart = Math.Floor(e0 / rowM + 1e-9) * rowM;
                    for (double z = zStart; z < e1 - 1e-9; z += rowM)
                    {
                        double a = Math.Max(z, e0), b2 = Math.Min(z + rowM, e1);
                        if (b2 - a < rowM * 0.05) continue;
                        int r = (int)Math.Round((z - zStart) / rowM);
                        for (int c = 0; c < 2; c++)
                        {
                            if ((r + c) % 2 != 0) continue;
                            double cl = c == 0 ? bxL : bxM, cr = c == 0 ? bxM : bxR;
                            Put(new Solid(new Point3d(cl, YofE(a), 0), new Point3d(cr, YofE(a), 0), new Point3d(cl, YofE(b2), 0), new Point3d(cr, YofE(b2), 0)), lineLay);
                        }
                    }
                    var bar = new Polyline();
                    bar.AddVertexAt(0, new Point2d(bxL, yB), 0, 0, 0); bar.AddVertexAt(1, new Point2d(bxR, yB), 0, 0, 0);
                    bar.AddVertexAt(2, new Point2d(bxR, yT), 0, 0, 0); bar.AddVertexAt(3, new Point2d(bxL, yT), 0, 0, 0);
                    bar.Closed = true;
                    Put(bar, lineLay);
                    for (double z = Math.Ceiling(e0 / major - 1e-9) * major; z <= e1 + 1e-9; z += major)
                    {
                        string zt = z.ToString("0.00", inv);
                        double tw = zt.Length * 2.5 * 0.62 * f, yy = YofE(z);
                        Put(new Line(new Point3d(bxL - 1.5 * f - tw, yy, 0), new Point3d(bxL, yy, 0)), lineLay);          // 숫자를 받치는 눈금선
                        Text(new Point3d(bxL - 1.5 * f - tw, yy + 1.8 * f, 0), zt, 0, TextHorizontalMode.TextLeft, 1, 2.5);
                    }
                    Put(new Line(new Point3d(xL, yB, 0), new Point3d(xR, yB, 0)), lineLay);                                // 그래프 바닥선

                    string[] rows = { "구배", "토피", "관저고", "지반고", "누가거리", "구간거리", "측점" };
                    // 장의 첫 조각만 제목 칸 · 축척 화살표 · 주황 가이드를 그린다(단차로 이어진 조각은 표의 몸통과 제 표고 축만)
                    bool head = headOf[vi];
                    double cell = CellMm * f, top = yB - TopGapMm * f, bot = top - rows.Length * cell, tL = head ? xL - cell : xL;
                    for (int r = 1; r < rows.Length; r++) Put(new Line(new Point3d(tL, top - r * cell, 0), new Point3d(xR, top - r * cell, 0)), lineLay);
                    Put(new Line(new Point3d(xL, top, 0), new Point3d(xL, bot, 0)), lineLay, 7);
                    var frame = new Polyline();
                    frame.AddVertexAt(0, new Point2d(tL, top), 0, 0, 0); frame.AddVertexAt(1, new Point2d(xR, top), 0, 0, 0);
                    frame.AddVertexAt(2, new Point2d(xR, bot), 0, 0, 0); frame.AddVertexAt(3, new Point2d(tL, bot), 0, 0, 0);
                    frame.Closed = true;
                    Put(frame, lineLay, 7);          // 띠 표 바깥 테 = 흰색/검은색(지시선의 청록과 구분 — JACK 1130)
                    for (int r = 0; head && r < rows.Length; r++)
                    {
                        double hi = top - r * cell, lo = hi - cell;
                        for (int k = 1; k <= 2; k++)                                   // 제목칸 이중 테두리
                        {
                            double d = 0.5 * k * f;
                            var deco = new Polyline();
                            deco.AddVertexAt(0, new Point2d(tL + d, lo + d), 0, 0, 0); deco.AddVertexAt(1, new Point2d(xL - d, lo + d), 0, 0, 0);
                            deco.AddVertexAt(2, new Point2d(xL - d, hi - d), 0, 0, 0); deco.AddVertexAt(3, new Point2d(tL + d, hi - d), 0, 0, 0);
                            deco.Closed = true;
                            Put(deco, lineLay);
                        }
                        Text(new Point3d(tL + cell / 2, lo + cell / 2, 0), rows[r], 0, TextHorizontalMode.TextCenter, 6, rows[r].Length >= 4 ? 3.0 : 4.0);
                    }
                    // 축척 화살표(ㄴ자) — 표 왼쪽 아래에서 4 mm 밖 · 기둥 안에 V · H 글
                    if (head)
                    {
                        var bp = new Point3d(tL - 4 * f, bot - 4 * f, 0);
                        if (!banner.IsNull)
                        {
                            var br = new BlockReference(bp, banner) { ScaleFactors = new Scale3d(f) };
                            Put(br, lineLay);
                        }
                        Text(new Point3d(bp.X - 1.94 * f, bp.Y + 8.0 * f, 0), $"V = 1:{route.Std.ProfileVScale:0}", Math.PI / 2, TextHorizontalMode.TextCenter, 1, 1.75);
                        Text(new Point3d(bp.X + 9.1 * f, bp.Y - 1.94 * f, 0), $"H = 1:{route.Std.ProfileHScale:0}", 0, TextHorizontalMode.TextCenter, 1, 1.75);
                    }
                    // 주황 가이드 = 이 장의 종이(A1 · 가로 축척) — 종단 · 라벨 · 띠 표가 이 안에 들어와야 한 장에 찍힌다(부지정지의 도곽범위와 같은 꼴)
                    if (head)
                    {
                        double gx = xL - HeadMm * f, gy = yB - BaseMm * f, gw = DH.Pipe.Core.Draw.SheetGeom.PaperW * f, gh = DH.Pipe.Core.Draw.SheetGeom.PaperH * f;
                        var guide = new Polyline();
                        guide.AddVertexAt(0, new Point2d(gx, gy), 0, 0, 0); guide.AddVertexAt(1, new Point2d(gx + gw, gy), 0, 0, 0);
                        guide.AddVertexAt(2, new Point2d(gx + gw, gy + gh), 0, 0, 0); guide.AddVertexAt(3, new Point2d(gx, gy + gh), 0, 0, 0);
                        guide.Closed = true;
                        Put(guide, guideLay);
                        var gt = new DBText { TextString = $"{route.Name} 종단면도 {sheetIx[vi] + 1} / {nSheets}   H = 1:{route.Std.ProfileHScale:0}  V = 1:{route.Std.ProfileVScale:0}", Height = 5 * f, TextStyleId = style, Position = new Point3d(gx + 6 * f, gy + gh + 3 * f, 0) };
                        Put(gt, guideLay);
                        RightColumn(gx, gy, sheetIx[vi]);
                    }

                    // 칸: 시점 · 종점 · 간격 측점 · PVI · 곡관 자리 — 글이 겹칠 만큼 가까우면(3.6) 건너뛴다
                    var prof = b.Ctx.Profile;
                    double a0 = Math.Max(Math.Max(b.S0, prof.S0), va), a1 = Math.Min(Math.Min(b.S1, prof.S1), vb);
                    var want = new SortedSet<double> { a0, a1 };
                    for (long k = (long)Math.Ceiling(a0 / iv - 1e-9); k * iv <= a1 + 1e-9; k++) want.Add(k * iv);
                    foreach (var p in prof.Pvi) if (p.S > a0 && p.S < a1) want.Add(p.S);
                    // ★[JACK 1201 «구간을 나눴을 때 종단에 측점 추가가 안 되고 있어»] 공법 구간의 경계 · 더한 측점도 띠 표의 칸으로
                    foreach (var mm in route.Methods) foreach (double mbs in new[] { mm.StaFrom, mm.StaTo }) if (mbs > a0 && mbs < a1) want.Add(mbs);
                    foreach (double xs in route.ExtraStations) if (xs > a0 && xs < a1) want.Add(xs);
                    foreach (var apS in route.Appts) if (apS.Sta > a0 && apS.Sta < a1 && !want.Any(w => Math.Abs(w - apS.Sta) < 0.05)) want.Add(apS.Sta);      // 밸브 자리도 측점으로
                    foreach (var m in marks) if (m.Sta > a0 && m.Sta < a1) want.Add(m.Sta);
                    // ★[JACK 1203 스샷 «한 장에서 세로로 구간이 나뉜 종단의 경우 밴드에 같은 측점이 연속으로 나옴»] 단차로 끊은 자리의 측점은
                    //   앞 조각의 끝 = 뒤 조각의 시작이라 두 번 적혔다 → 장의 첫 조각이 아니면 제 시작 측점은 안 적는다(앞 조각이 이미 적었다)
                    if (!head) want.Remove(a0);
                    double X(double sv) { double xx = 0, yy = 0; pv.FindXYAtStationAndElevation(b.StaBase + sv, e0, ref xx, ref yy); return xx; }
                    // ★[JACK 1130 «종단 시점의 측점이 제목칸에 닿음 · 측점이 가까울 때 글씨 겹침 안 되게 — 부지정지 때 로직으로»]
                    //   칸마다 글 자리를 따로 둔다: 왼쪽부터 앞 글과 3.4 mm 는 띄우고(시점은 제목칸에서 2.2 mm), 오른쪽 끝을 넘으면 뒤에서부터 당긴다.
                    //   그래도 다 못 넣을 만큼 빽빽하면(평균 3.4 mm 미만) 가까운 칸을 건너뛴다(종점은 꼭 적는다)
                    const double GapMm = 3.4, EdgeMm = 2.2;
                    var cols = new List<double>();
                    // ★[JACK 1201 스샷 «종단도에 28 측점이 없어»] 붙어서 하나만 남길 때는 간격 측점(No. 정수)을 남긴다 — PVI · 곡관 자리보다 먼저
                    bool Reg(double sv) => Math.Abs(sv / iv - Math.Round(sv / iv)) < 1e-6;
                    foreach (double sv in want)
                    {
                        if (cols.Count > 0 && X(sv) - X(cols[^1]) < 1.2 * f)
                        {
                            if ((sv >= a1 - 1e-9 && cols.Count > 1) || (Reg(sv) && !Reg(cols[^1]) && cols.Count > 1)) cols[^1] = sv;
                            continue;
                        }
                        cols.Add(sv);
                    }
                    while (cols.Count > 2 && (cols.Count - 1) * GapMm * f > (xR - xL) - 2 * EdgeMm * f)
                    {
                        // 가장 붙은 한 쌍에서 뒤 것을 뺀다(종점은 남긴다)
                        int worst = 1; double wd = double.MaxValue;
                        for (int q = 1; q < cols.Count; q++) { double d = X(cols[q]) - X(cols[q - 1]); if (d < wd) { wd = d; worst = q; } }
                        int drop = worst == cols.Count - 1 ? worst - 1 : worst;
                        if (Reg(cols[drop]) && drop - 1 >= 1 && !Reg(cols[drop - 1])) drop--;      // 간격 측점은 남기고 그 앞의 것을 뺀다
                        cols.RemoveAt(drop);
                    }
                    // ★[JACK 1207 스샷 «측점은 그렇다 쳐도, 아예 측점선이 밴드까지 안 생겨서 해당 곡관의 위치를 알 방법이 없어»]
                    //   가까워서 칸(값 글)을 뺀 자리라도 곡관 · 밸브 자리면 세로줄 · 눈금은 내린다(글만 생략 — 위 곡관 라벨의 지시선과 한 줄로 이어진다)
                    foreach (double sv in want)
                    {
                        if (cols.Contains(sv)) continue;
                        if (!marks.Any(m => Math.Abs(m.Sta - sv) < 1e-6) && !route.Appts.Any(ap => Math.Abs(ap.Sta - sv) < 1e-6)) continue;
                        double lx = X(sv);
                        Put(new Line(new Point3d(lx, YofE(Math.Clamp(b.Ground.At(sv), e0, e1)), 0), new Point3d(lx, top, 0)), lineLay);
                        for (int r = 1; r <= rows.Length; r++) Put(new Line(new Point3d(lx, top - r * cell - (r == rows.Length ? 0 : 1.0) * f, 0), new Point3d(lx, top - r * cell + 1.0 * f, 0)), lineLay);
                    }
                    var tx = cols.Select(X).ToArray();
                    for (int q = 0; q < tx.Length; q++) tx[q] = Math.Max(tx[q], q == 0 ? xL + EdgeMm * f : tx[q - 1] + GapMm * f);
                    for (int q = tx.Length - 1; q >= 0; q--) tx[q] = Math.Min(tx[q], q == tx.Length - 1 ? xR - EdgeMm * f : tx[q + 1] - GapMm * f);
                    double prev = a0;
                    for (int ci = 0; ci < cols.Count; ci++)
                    {
                        double sv = cols[ci];
                        double xx = X(sv), xt = tx[ci];
                        double gz = b.Ground.At(sv), pz = prof.At(sv), od = route.PipeAt(sv).Od;
                        // 지반에서 띠 표까지 내린 세로줄(빨강)
                        Put(new Line(new Point3d(xx, YofE(Math.Clamp(gz, e0, e1)), 0), new Point3d(xx, top, 0)), lineLay);
                        // 줄마다 눈금(줄 선의 위아래 1 mm) — 맨 아래 테두리에서는 표 안쪽으로만(JACK 1130 스샷 «밴드 아래도 눈금이 있어»)
                        for (int r = 1; r <= rows.Length; r++) Put(new Line(new Point3d(xx, top - r * cell - (r == rows.Length ? 0 : 1.0) * f, 0), new Point3d(xx, top - r * cell + 1.0 * f, 0)), lineLay);
                        long kk = (long)Math.Round(sv / iv);
                        bool whole = Math.Abs(sv - kk * iv) < 1e-6;
                        string[] val =
                        {
                            "", (gz - pz - od).ToString("0.00", inv), pz.ToString("0.00", inv), gz.ToString("0.00", inv), sv.ToString("0.00", inv), (sv - prev).ToString("0.00", inv),
                            whole ? "No. " + kk.ToString(inv) : "+" + (sv - Math.Floor(sv / iv + 1e-9) * iv).ToString("0.00", inv),
                        };
                        for (int r = 1; r < rows.Length; r++) Text(new Point3d(xt, top - (r + 0.5) * cell, 0), val[r], Math.PI / 2, TextHorizontalMode.TextCenter, 3, 2.5);
                        prev = sv;
                    }
                    // 구배: PVI 구간마다 «S=%» · 넓으면 «H= , L=»
                    // ★[JACK 1130 «구배 표시도 샘플처럼 원형으로 · 넣을 공간이 부족하면 자동으로 지시선을 빼서»]
                    //   꺾이는 자리(PVI)마다 구배 칸에 세로 타원 · 글이 안 들어가는 좁은 구간은 띠 표 위 틈으로 지시선을 빼서 «S=%»를 적는다(앞 글과 겹치면 옆으로)
                    double leadFree = double.NegativeInfinity, lastEll = double.NegativeInfinity;
                    for (int i = 0; i + 1 < prof.Pvi.Count; i++)
                    {
                        double sa = Math.Max(a0, prof.Pvi[i].S), sb = Math.Min(a1, prof.Pvi[i + 1].S);
                        if (sb - sa < 1e-6) continue;
                        double xa = X(sa), xb = X(sb), dz = prof.Pvi[i + 1].Z - prof.Pvi[i].Z, dl = prof.Pvi[i + 1].S - prof.Pvi[i].S;
                        // ★[JACK 1130 스샷 «구배 원형 안에 관저고 값 · 원을 가로지르는 선은 없애고 · 구배선은 흰색/검은색»]
                        //   꺾이는 자리(PVI)마다 세로 타원 + 그 안에 관저고(세로 글). 타원을 가로지르는 세로선은 긋지 않고, 경사선은 타원 가장자리에서 끊는다.
                        //   타원끼리 겹칠 만큼 가까운 PVI(5 mm 안)는 뒤 것의 타원을 뺀다
                        double ew = 2.4 * f;
                        bool ellA = i > 0 && sa > a0 + 1e-6 && xa - lastEll >= 5 * f;
                        bool ellB = i + 2 < prof.Pvi.Count && prof.Pvi[i + 1].S < a1 - 1e-6 && xb - (ellA ? xa : lastEll) >= 5 * f;
                        if (ellA)
                        {
                            Put(new Ellipse(new Point3d(xa, top - cell / 2, 0), Vector3d.ZAxis, new Vector3d(0, cell / 2 - 0.8 * f, 0), Math.Min(1.0, ew / (cell / 2 - 0.8 * f)), 0, 2 * Math.PI), lineLay);
                            Text(new Point3d(xa, top - cell / 2, 0), prof.At(sa).ToString("0.00", inv), Math.PI / 2, TextHorizontalMode.TextCenter, 3, 2.2);
                            lastEll = xa;
                        }
                        // 경사선(흰색/검은색): 오르막 = 왼쪽 아래 → 오른쪽 위 · 내리막 = 왼쪽 위 → 오른쪽 아래 · 수평 = 가운데
                        int dir = Math.Abs(dz) < 1e-6 ? 0 : dz > 0 ? 1 : -1;
                        double m2 = 1.5 * f;
                        double ya = dir == 0 ? top - cell / 2 : dir > 0 ? top - cell + m2 : top - m2, yb = dir == 0 ? top - cell / 2 : dir > 0 ? top - m2 : top - cell + m2;
                        double xs0 = xa + (ellA ? ew : 0), xs1 = xb - (ellB ? ew : 0);
                        if (xs1 - xs0 > 0.5 * f)
                            Put(new Line(new Point3d(xs0, ya + (yb - ya) * (xs0 - xa) / (xb - xa), 0), new Point3d(xs1, ya + (yb - ya) * (xs1 - xa) / (xb - xa), 0)), lineLay, 7);
                        if (xb - xa < 13 * f)
                        {
                            if (dl < 1.0) continue;                  // 추진 수직구처럼 거의 수직인 짧은 토막은 구배를 적지 않는다
                            // 좁은 구간: 구간 가운데에서 위 틈으로 지시선 · 글
                            string st2 = "S=" + Math.Abs(dz / dl * 100).ToString("0.00", inv) + "%";
                            double tw2 = st2.Length * 2.0 * 0.8 * f, mx2 = (xa + xb) / 2;
                            double tx0 = Math.Max(mx2 + 1.5 * f, leadFree + 1.5 * f), ty0 = top + 5.2 * f;
                            if (tx0 + tw2 <= xR)
                            {
                                Put(new Line(new Point3d(mx2, top - cell / 2, 0), new Point3d(mx2, top + 2.5 * f, 0)), lineLay, 4);
                                Put(new Line(new Point3d(mx2, top + 2.5 * f, 0), new Point3d(tx0, ty0 - 1.2 * f, 0)), lineLay, 4);
                                Put(new Line(new Point3d(tx0, ty0 - 1.2 * f, 0), new Point3d(tx0 + tw2, ty0 - 1.2 * f, 0)), lineLay, 4);
                                Text(new Point3d(tx0, ty0, 0), st2, 0, TextHorizontalMode.TextLeft, 3, 2.0);
                                leadFree = tx0 + tw2;
                            }
                            continue;
                        }
                        bool two = xb - xa >= 30 * f;
                        // 글은 경사선을 피해: 오르막 = «S» 왼쪽 위 · «H,L» 오른쪽 아래 / 내리막 = 그 반대 / 수평 = 선 위 · 아래
                        double wSpan = xb - xa;
                        double sxp = dir == 0 || !two ? (xa + xb) / 2 : dir > 0 ? xa + 0.3 * wSpan : xa + 0.7 * wSpan;
                        double hxp = dir == 0 ? (xa + xb) / 2 : dir > 0 ? xa + 0.7 * wSpan : xa + 0.3 * wSpan;
                        Text(new Point3d(sxp, top - 0.25 * cell, 0), "S=" + Math.Abs(dz / dl * 100).ToString("0.00", inv) + "%", 0, TextHorizontalMode.TextCenter, 3, 2.5);
                        if (two) Text(new Point3d(hxp, top - 0.78 * cell, 0), "H=" + Math.Abs(dz).ToString("0.00", inv) + ",L=" + dl.ToString("0.00", inv), 0, TextHorizontalMode.TextCenter, 3, 2.5);
                    }
                }
            }
            catch (System.Exception ex) { PipeLog.Line("[종단 띠] " + ex.Message); }
            cur = ids;
            total += n;
            }
            // ── 평면 위의 가상 경계: 장 · 조각의 테두리 + 장 번호. 숨김 레이어(처음 만들 때 꺼 둔다 · 출력 안 함) — 켜면 어느 구간이 어느 장인지 보인다
            try
            {
                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                bool fresh = !lt.Has(BoundLayer);
                ObjectId boundLay = CivilUtil.EnsureLayer(db, tr, BoundLayer, 30);
                if (fresh)
                {
                    var lr = (LayerTableRecord)tr.GetObject(boundLay, OpenMode.ForWrite);
                    lr.IsPlottable = false;
                    if (db.Clayer != boundLay) lr.IsOff = true;
                }
                var keyIds = new ObjectIdCollection();
                cur = keyIds;
                for (int sIdx = 0; sIdx < sheetPolys.Count; sIdx++)
                {
                    double sx = 0, sy = 0; int cnt = 0;
                    foreach (var poly in sheetPolys[sIdx])
                    {
                        var pl2 = new Polyline();
                        for (int q = 0; q < poly.Length; q++) pl2.AddVertexAt(q, poly[q], 0, 0, 0);
                        pl2.Closed = true;
                        Put(pl2, boundLay);
                        sx += (poly[1].X + poly[4].X) / 2; sy += (poly[1].Y + poly[4].Y) / 2; cnt++;
                    }
                    if (cnt > 0)
                    {
                        var at2 = new Point3d(sx / cnt, sy / cnt + planBand * f * 0.3, 0);
                        var t2 = new DBText { TextString = (sIdx + 1).ToString("00"), Height = 12 * f, TextStyleId = style, Position = at2, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at2 };
                        Put(t2, boundLay);
                        try { t2.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }
                }
                cur = ids;
                if (keyIds.Count > 0) CivilUtil.MakeGroup(db, tr, KeyGroup(route), keyIds, "DH 관로 종평면도 가상 경계");
            }
            catch (System.Exception ex) { cur = ids; PipeLog.Line("[가상 경계] " + ex.Message); }
            if (bandIds.Count > 0) CivilUtil.MakeGroup(db, tr, BandGroup(route), bandIds, "DH 관로 종단 축 · 띠 표");
            if (ids.Count > 0) CivilUtil.MakeGroup(db, tr, Group(route), ids, "DH 관로 종단 곡관 라벨");
            tr.Commit();
            return total;
        }
        finally { _busy = false; }
    }

    // ---------------------------------------------------------------- 저절로 다시 그리기
    private static readonly HashSet<IntPtr> _watched = new();
    private static bool _busy, _pending, _redirect;
    /// <summary>선형(노선)이 바뀌었다 — 평면의 측점 눈금 · IP 표시도 다시 그려야 한다.</summary>
    private static bool _alignDirty;
    /// <summary>우리가 그린 관 선 → 그 노선의 설계 종단(Civil 종단 · PVI 선).</summary>
    private static readonly Dictionary<ObjectId, ObjectId> _pipeOf = new();

    /// <summary>
    /// ★[JACK 1130 «관을 눌렀을 때 종단선이 보여야 하고 PVI 점이 보여야 — 크리티컬»]
    /// 관 모양 선은 우리가 그린 그냥 선이라 그것만 잡히면 고칠 손잡이가 없다 → 관 선을 고르면 그 자리에서 Civil 설계 종단을 대신 고른다.
    /// 그러면 종단선이 강조되고 PVI 손잡이가 나와 바로 끌 수 있다.
    /// </summary>
    /// <summary>
    /// ★[JACK 1202 «다룰 노선 고르기가 뭔지 모르겠어 — 복잡하니 빼자»] 단추를 없애고, 도면에서 노선(선형)이나 그 종단선을 누르면 그 노선이 «지금 노선»이 된다.
    /// 도면을 고치는 일이라 고른 그 자리에서 하지 않고 한가해졌을 때 한다.
    /// </summary>
    private static string _wantCurrent = "";
    private static void FollowPick(Document doc)
    {
        try
        {
            var r = doc.Editor.SelectImplied();
            if (r.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK || r.Value == null || r.Value.Count == 0 || r.Value.Count > 8) return;
            var routes = PipeStore.All(doc.Database);
            if (routes.Count < 2) return;
            string cur = PipeStore.Current(doc.Database)?.AlignHandle ?? "";
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                string h = CivilUtil.Handle(id);
                var hit = routes.FirstOrDefault(q => q.AlignHandle == h || q.PipeProfileHandle == h);
                if (hit == null || hit.AlignHandle == cur) continue;
                _wantCurrent = hit.AlignHandle;
                AcadApp.Idle -= OnIdleCurrent;
                AcadApp.Idle += OnIdleCurrent;
                return;
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static void OnIdleCurrent(object? sender, EventArgs e)
    {
        AcadApp.Idle -= OnIdleCurrent;
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        string h = _wantCurrent;
        _wantCurrent = "";
        if (doc == null || h.Length == 0) return;
        try
        {
            if (!string.IsNullOrEmpty(doc.CommandInProgress)) return;
            using (doc.LockDocument()) PipeStore.SetCurrent(doc.Database, h);
            var r = PipeStore.Current(doc.Database);
            if (r != null) doc.Editor.WriteMessage("\n지금 노선 → «" + r.Name + "»\n");
            PipePalette.RefreshSoon();
        }
        catch (System.Exception ex) { PipeLog.Line("[노선 고르기] " + ex.Message); }
    }

    private static void OnPick(Document doc)
    {
        if (!_redirect && !_busy) FollowPick(doc);
        if (_redirect || _busy || _pipeOf.Count == 0) return;
        try
        {
            var ed = doc.Editor;
            var r = ed.SelectImplied();
            if (r.Status != Autodesk.AutoCAD.EditorInput.PromptStatus.OK || r.Value == null) return;
            bool hit = false;
            var keep = new List<ObjectId>();
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                if (_pipeOf.TryGetValue(id, out var prof) && !prof.IsNull && !prof.IsErased) { hit = true; if (!keep.Contains(prof)) keep.Add(prof); }
                else if (!keep.Contains(id)) keep.Add(id);
            }
            if (!hit) return;
            _redirect = true;
            try { ed.SetImpliedSelection(keep.ToArray()); }
            finally { _redirect = false; }
        }
        catch (System.Exception ex) { PipeLog.Line("[종단] 관 → 종단선 고르기 — " + ex.Message); }
    }

    /// <summary>그 도면의 종단 · 선형이 바뀌는 것을 지켜본다(도면마다 한 번).</summary>
    internal static void Watch(Document doc)
    {
        try
        {
            ApptWatch.Hook(doc);
            if (PipeLog.Headless || !_watched.Add(doc.UnmanagedObject)) return;
            doc.ImpliedSelectionChanged += (_, _) => OnPick(doc);
            // 도면을 다시 열었을 때는 관 선 ↔ 종단의 짝을 모른다 → 처음 한 번 다시 그려 짝을 만든다
            if (!_pending) { _pending = true; AcadApp.Idle += OnIdle; }
            doc.Database.ObjectModified += (_, e) =>
            {
                try
                {
                    if (_busy) return;
                    if (e.DBObject is CivilDb.Alignment) _alignDirty = true;
                    if (_pending) return;
                    if (e.DBObject is not (CivilDb.Profile or CivilDb.Alignment)) return;
                    _pending = true;
                    AcadApp.Idle += OnIdle;
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            };
        }
        catch (System.Exception ex) { PipeLog.Line("[종단 라벨] 지켜보기 실패 — " + ex.Message); }
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) { AcadApp.Idle -= OnIdle; _pending = false; return; }
        // 명령(그립 끌기 포함)이 도는 동안은 기다린다 — 끝난 뒤 한 번에
        try { if (!string.IsNullOrEmpty(doc.CommandInProgress)) return; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        AcadApp.Idle -= OnIdle;
        _pending = false;
        try
        {
            // ★[JACK 1202 스샷 «노선을 끌어 바꿔도 보라색 IP 점 · 측점이 옛 자리»] 선형이 바뀌었으면 평면 표시(측점 눈금 · IP · 밸브)도 다시 그린다
            bool marks = _alignDirty;
            _alignDirty = false;
            using (doc.LockDocument())
                foreach (var r in PipeStore.All(doc.Database))
                {
                    if (marks)
                    {
                        _busy = true;
                        try { Ops.DrawMarks(doc, r); } catch (System.Exception ex) { PipeLog.Line("[평면 표시] " + ex.Message); }
                        finally { _busy = false; }
                    }
                    if (Ops.ProfileViews(doc.Database, r).Count > 0) Draw(doc, r);
                    // 종단(PVI)을 끌어 관 깊이가 바뀌면 평면의 터파기 테두리도 바로 다시(JACK 1201)
                    try { TrenchPlan.Draw(doc, r); } catch (System.Exception ex) { PipeLog.Line("[터파기 평면] " + ex.Message); }
                }
            PipePalette.RefreshSoon();
        }
        catch (System.Exception ex) { PipeLog.Line("[종단 라벨] 다시 그리기 — " + ex.Message); }
    }
}
