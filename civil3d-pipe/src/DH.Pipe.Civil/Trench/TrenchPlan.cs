using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;

namespace DH.Pipe.Civil;

/// <summary>
/// 평면의 터파기 영역 — ★[JACK 1201 «평면에서 터파기 영역을 실시간으로 · 가시설로 구간을 설정하면 그에 맞춰 · 종단에서 관로 깊이를 바꾸면 맞춰서»]
/// 측점마다 단면 엔진이 낸 «터파기가 지반과 닿는 양 끝»을 평면에 옮겨 주황 점선 테두리로 그린다.
/// 공법(Open Cut · 간이 흙막이 · H-Pile · 시트파일)이 바뀌는 곳에서는 폭이 계단처럼 바뀌고, 관이 깊어지면 Open Cut 폭이 넓어진다.
/// 추진 구간처럼 땅을 안 여는 곳은 테두리가 끊긴다. 평면 표시 · 종단 라벨을 다시 그릴 때마다 함께 다시 그린다.
/// </summary>
internal static class TrenchPlan
{
    internal const string Layer = "DHP-터파기";
    internal static string Group(RouteData r) => CivilUtil.GroupName("TRENCH", r.AlignHandle);

    /// <summary>마지막으로 그린 결과(시험 · 로그용): 테두리 수 · 단면 수 · 가장 좁은 폭 · 가장 넓은 폭.</summary>
    internal static (int Rings, int Sections, double MinW, double MaxW) Last;
    /// <summary>횡단공(추진 수직구 · 케이싱 · 가물막이)의 평면 표시 레이어.</summary>
    internal const string CrossLayer = "DHP-횡단공";

    /// <summary>터파기 테두리를 다시 그린다. 종단이 없으면 지우기만 한다. 돌려주는 값 = 테두리 수.</summary>
    internal static int Draw(Document doc, RouteData route)
    {
        var db = doc.Database;
        Last = (0, 0, 0, 0);
        Built? b = null;
        try { b = RouteBuilder.Build(db, route, needProfile: true); } catch (System.Exception ex) { PipeLog.Line("[터파기 평면] 노선 읽기 — " + ex.Message); }
        var runs = new List<(List<Point2d> L, List<Point2d> R)>();
        int nSec = 0; double minW = double.MaxValue, maxW = 0;
        // 횡단공(추진 수직구 · 케이싱 · 가물막이)의 평면 자리 — 종단이 있어야 높이가 정해진다
        DH.Pipe.Core.Quantity.Crossings.Set? cross = null;
        if (b != null && !b.Ctx.Profile.IsEmpty)
            try { cross = DH.Pipe.Core.Quantity.Crossings.Build(b.Ctx, b.Ground); } catch (System.Exception ex) { PipeLog.Line("[횡단공 평면] " + ex.Message); }
        if (b != null && !b.Ctx.Profile.IsEmpty && b.S1 - b.S0 > 0.5)
        {
            var c = b.Ctx; var plan = c.Plan;
            List<Point2d>? curL = null, curR = null;
            void Close() { if (curL != null && curL.Count >= 2) runs.Add((curL, curR!)); curL = null; curR = null; }
            // 꺾인 점에서는 앞뒤 직각의 가운데 방향으로 — 폭이 좁아지지 않게 1/cos(반각) 만큼 늘린다(모서리 이음)
            (double X, double Y) Dir(double s)
            {
                var r1 = plan.RightAt(Math.Max(0, s - 0.01)); var r2 = plan.RightAt(Math.Min(plan.Length, s + 0.01));
                double dot = r1.X * r2.X + r1.Y * r2.Y;
                if (dot > 0.99999) return (r2.X, r2.Y);
                double mx = r1.X + r2.X, my = r1.Y + r2.Y, len = Math.Sqrt(mx * mx + my * my);
                if (len < 1e-6) return (r2.X, r2.Y);
                double k = Math.Min(2.0, 1.0 / Math.Max(0.5, Math.Sqrt((1 + dot) / 2))) / len;
                return (mx * k, my * k);
            }
            void Add(double s, int side)
            {
                SectionResult? r = null;
                try { r = RouteEngine.SectionAt(c, s, side); } catch (System.Exception ex) { PipeLog.Line($"[터파기 평면] 단면 {s:0.0} — {ex.Message}"); }
                if (r == null || double.IsNaN(r.XLeft) || double.IsNaN(r.XRight) || r.XRight - r.XLeft < 0.05) { Close(); return; }
                nSec++;
                double w = r.XRight - r.XLeft; minW = Math.Min(minW, w); maxW = Math.Max(maxW, w);
                var p = plan.PointAt(s); var d = Dir(s);
                curL ??= new List<Point2d>(); curR ??= new List<Point2d>();
                curL.Add(new Point2d(p.X + d.X * r.XLeft, p.Y + d.Y * r.XLeft));
                curR.Add(new Point2d(p.X + d.X * r.XRight, p.Y + d.Y * r.XRight));
            }
            var stas = RouteEngine.Stations(c, b.S0, b.S1);
            foreach (double s in stas)
            {
                bool first = s <= b.S0 + 1e-6, last = s >= b.S1 - 1e-6;
                if (!first && !last && RouteEngine.IsBreak(route, s)) { Add(s, -1); Add(s, +1); }      // 공법 · 관이 바뀌는 곳 = 전 · 후 두 폭(계단)
                else Add(s, first ? +1 : last ? -1 : 0);
            }
            Close();
        }
        using var tr = db.TransactionManager.StartTransaction();
        string g = Group(route);
        CivilUtil.EraseGroup(db, tr, g);
        if (runs.Count > 0 || cross is { Any: true })
        {
            double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
            ObjectId lay = CivilUtil.EnsureLayer(db, tr, Layer, 30);
            ObjectId lt = CivilUtil.EnsureLinetype(db, tr, "DASHED");
            double lts = 0.22 * f / Math.Max(1e-6, db.Ltscale);
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var ids = new ObjectIdCollection();
            foreach (var (l, r) in runs)
            {
                var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                int n = 0;
                void V(Point2d q) { if (n > 0 && pl.GetPoint2dAt(n - 1).GetDistanceTo(q) < 1e-4) return; pl.AddVertexAt(n++, q, 0, 0, 0); }
                foreach (var q in l) V(q);
                for (int i = r.Count - 1; i >= 0; i--) V(r[i]);
                if (n < 3) { pl.Dispose(); continue; }
                pl.Closed = true; pl.Plinegen = true;
                pl.LayerId = lay; pl.ColorIndex = 256; pl.LinetypeId = lt; pl.LinetypeScale = lts; pl.LineWeight = LineWeight.LineWeight030;
                ids.Add(ms.AppendEntity(pl)); tr.AddNewlyCreatedDBObject(pl, true);
            }
            // ★[JACK 1202 «추진 · 하천 횡단을 도면화에 반영»] 평면: 추진 = 수직구 테두리 + 케이싱 구간(굵은 파선 · «추진 L=…») · 하천 = 가물막이 둑(단계마다 ㄷ 꼴)
            if (cross is { Any: true } && b != null)
            {
                ObjectId xl = CivilUtil.EnsureLayer(db, tr, CrossLayer, 6);
                ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
                var plan = b.Ctx.Plan;
                void PutE(Entity e, short color, LineWeight lw = LineWeight.LineWeight030) { e.LayerId = xl; e.ColorIndex = color; e.LineWeight = lw; ids.Add(ms.AppendEntity(e)); tr.AddNewlyCreatedDBObject(e, true); }
                void Label(double x, double y, double ang, string text, short color)
                {
                    // 글이 뒤집히지 않게(읽는 방향 = 왼쪽 → 오른쪽 · 아래 → 위)
                    if (ang > Math.PI / 2 + 1e-6 || ang < -Math.PI / 2 - 1e-6) ang += Math.PI;
                    var t = new DBText { TextString = text, Height = 2.5 * f, TextStyleId = style, Rotation = ang, Position = new Point3d(x, y, 0), HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextBottom, AlignmentPoint = new Point3d(x, y, 0) };
                    PutE(t, color, LineWeight.ByLayer);
                    try { t.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                Autodesk.AutoCAD.DatabaseServices.Polyline Poly(IEnumerable<DH.Pipe.Core.Geom.P2> pts, bool closed)
                {
                    var pl = new Autodesk.AutoCAD.DatabaseServices.Polyline();
                    int n = 0;
                    foreach (var q in pts) pl.AddVertexAt(n++, new Point2d(q.X, q.Y), 0, 0, 0);
                    pl.Closed = closed; pl.Plinegen = true;
                    return pl;
                }
                foreach (var sh in cross.Shafts)
                {
                    PutE(Poly(sh.Outline(), true), 6, LineWeight.LineWeight040);
                    double ang = Math.Atan2(sh.Dir.Y, sh.Dir.X);
                    double nx = sh.Dir.Y, ny = -sh.Dir.X, off = sh.W / 2 + 1.5 * f;
                    Label(sh.Center.X - nx * off, sh.Center.Y - ny * off, ang, $"{sh.Name} {sh.SizeText} · H={sh.Depth:0.00}", 6);
                }
                foreach (var j in cross.Jacks)
                {
                    if (j.Length < 0.1) continue;
                    var pts = new List<DH.Pipe.Core.Geom.P2>();
                    int nseg = Math.Max(1, (int)Math.Ceiling(j.Length / 2.0));
                    for (int k = 0; k <= nseg; k++) pts.Add(plan.PointAt(j.StaFrom + j.Length * k / nseg));
                    var pl = Poly(pts, false);
                    pl.LinetypeId = lt; pl.LinetypeScale = lts * 1.6;
                    pl.ConstantWidth = Math.Max(j.CasingOd, 0.6 * f);
                    PutE(pl, 6, LineWeight.ByLayer);
                    double sm = 0.5 * (j.StaFrom + j.StaTo);
                    var pm = plan.PointAt(sm); var rm = plan.RightAt(sm);
                    double off = j.CasingOd / 2 + 1.5 * f;
                    Label(pm.X - rm.X * off, pm.Y - rm.Y * off, Math.Atan2(rm.X, -rm.Y), $"추진 D{j.Dn} · 케이싱 Ø{j.CasingOd * 1000:0} · L={j.Length:0.00}m", 6);
                }
                foreach (var d in cross.Dams)
                {
                    if (d.Pts.Count < 2) continue;
                    var pl = Poly(d.Pts, false);
                    pl.ConstantWidth = d.Kind == DH.Pipe.Core.Model.DamKind.Bag ? Math.Max(route.Std.BagW, 0.5 * f) : 0.3 * f;
                    PutE(pl, 5, LineWeight.ByLayer);
                    // 이름은 가로 둑(가운데)의 바깥쪽에
                    var q0 = d.Pts[0]; var q1 = d.Pts[d.Pts.Count / 2 - 1 < 0 ? 0 : d.Pts.Count / 2 - 1];
                    double ang = Math.Atan2(q1.Y - q0.Y, q1.X - q0.X);
                    double mx = 0.5 * (q0.X + q1.X), my = 0.5 * (q0.Y + q1.Y);
                    double ox = -(q1.Y - q0.Y), oy = q1.X - q0.X, ol = Math.Sqrt(ox * ox + oy * oy);
                    if (ol > 1e-6) { ox /= ol; oy /= ol; }
                    Label(mx + ox * (route.Std.BagW / 2 + 1.5 * f), my + oy * (route.Std.BagW / 2 + 1.5 * f), ang, $"{d.Name} L={d.Length:0.0}m", 5);
                }
                PipeLog.Line($"[횡단공 평면] «{route.Name}» 수직구 {cross.Shafts.Count} · 추진 {cross.Jacks.Count} · 가물막이 {cross.Dams.Count}");
            }
            if (ids.Count > 0) CivilUtil.MakeGroup(db, tr, g, ids, route.Name + " 터파기 영역");
            Last = (ids.Count, nSec, minW == double.MaxValue ? 0 : minW, maxW);
        }
        tr.Commit();
        return Last.Rings;
    }

    /// <summary>그 노선의 터파기 테두리를 지운다(노선을 지울 때).</summary>
    internal static void Erase(Database db, Transaction tr, string alignHandle) => CivilUtil.EraseGroup(db, tr, CivilUtil.GroupName("TRENCH", alignHandle));
}
