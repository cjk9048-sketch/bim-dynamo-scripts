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
    internal const string LineLayer = "DHP-종단-지시선", TextLayer = "DHP-종단-지시글";
    internal static string Group(RouteData route) => CivilUtil.GroupName("PMARK", route.AlignHandle);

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
            ObjectId vid = CivilUtil.FromHandle(db, route.ProfileViewHandle);
            if (vid.IsNull || marks.Count == 0) { tr.Commit(); return 0; }
            var pv = (CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(pv.OwnerId, OpenMode.ForWrite);
            ObjectId lineLay = CivilUtil.EnsureLayer(db, tr, LineLayer, 1), textLay = CivilUtil.EnsureLayer(db, tr, TextLayer, 7);
            ObjectId style = CivilUtil.EnsureTextStyle(db, tr);
            var ids = new ObjectIdCollection();
            double f = Math.Max(1, route.Std.ProfileHScale) / 1000.0;
            double iv = route.Std.StationInterval > 0 ? route.Std.StationInterval : 20;
            double c30 = Math.Cos(Math.PI / 6), s30 = Math.Sin(Math.PI / 6);
            void Put(Entity e, ObjectId lay, short color = 256)
            {
                e.LayerId = lay;
                if (color != 256) e.ColorIndex = color;
                ids.Add(ms.AppendEntity(e));
                tr.AddNewlyCreatedDBObject(e, true);
            }
            void Text(Point3d at, string s, double rot, TextHorizontalMode mode, short color = 256)
            {
                var t = new DBText { TextString = s, Height = 3.0 * f, TextStyleId = style, Rotation = rot, Position = at, HorizontalMode = mode, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = at };
                Put(t, textLay, color);
                try { t.AdjustAlignment(db); } catch { }
            }
            var placed = new List<(double X, double Y)>();
            int n = 0;
            foreach (var m in marks)
            {
                double x = 0, y = 0;
                double s = Math.Clamp(m.Sta, b.S0, b.S1);
                if (!pv.FindXYAtStationAndElevation(b.StaBase + s, b.Ground.At(s), ref x, ref y)) continue;
                // 선반은 서로 나란하다(30°) — 가까운 라벨과 선반 사이가 글 두 줄(7.5)보다 좁으면 한 단 더 높이 세운다
                double top = y + 30 * f;
                for (int level = 0; level < 14; level++)
                {
                    top = y + (30 + 9 * level) * f;
                    double tx = x, ty = top;
                    if (placed.All(p => Math.Abs(tx - p.X) > 60 * f || Math.Abs(-s30 * (tx - p.X) + c30 * (ty - p.Y)) >= 7.5 * f)) break;
                }
                placed.Add((x, top));
                short color = (short)(m.Vertical ? 3 : 256);
                double len = Math.Max(m.Pieces.Length > 1 ? 44 : 33, 0) * f;
                Put(new Line(new Point3d(x, y, 0), new Point3d(x, top, 0)), lineLay);
                Put(new Line(new Point3d(x, top, 0), new Point3d(x + len * c30, top + len * s30, 0)), lineLay);
                // 측점: 세운 선의 왼쪽에 세로로 · 선 꼭대기에서 끝난다
                Text(new Point3d(x - 2.0 * f, top - 0.5 * f, 0), "No." + DH.Pipe.Core.Quantity.StationPlan.Name(m.Sta, iv), Math.PI / 2, TextHorizontalMode.TextRight);
                // 선반 위 = 종류(글자 사이를 띄운다) · 아래 = 규격
                double ux = -s30, uy = c30;
                Text(new Point3d(x + 4 * f * c30 + 2.3 * f * ux, top + 4 * f * s30 + 2.3 * f * uy, 0), string.Join(" ", m.Title.ToCharArray()), Math.PI / 6, TextHorizontalMode.TextLeft, color);
                Text(new Point3d(x + 3 * f * c30 - 2.3 * f * ux, top + 3 * f * s30 - 2.3 * f * uy, 0), m.Text, Math.PI / 6, TextHorizontalMode.TextLeft, color);
                n++;
            }
            if (ids.Count > 0) CivilUtil.MakeGroup(db, tr, Group(route), ids, "DH 관로 종단 곡관 라벨");
            tr.Commit();
            return n;
        }
        finally { _busy = false; }
    }

    // ---------------------------------------------------------------- 저절로 다시 그리기
    private static readonly HashSet<IntPtr> _watched = new();
    private static bool _busy, _pending;

    /// <summary>그 도면의 종단 · 선형이 바뀌는 것을 지켜본다(도면마다 한 번).</summary>
    internal static void Watch(Document doc)
    {
        try
        {
            if (PipeLog.Headless || !_watched.Add(doc.UnmanagedObject)) return;
            doc.Database.ObjectModified += (_, e) =>
            {
                try
                {
                    if (_busy || _pending) return;
                    if (e.DBObject is not (CivilDb.Profile or CivilDb.Alignment)) return;
                    _pending = true;
                    AcadApp.Idle += OnIdle;
                }
                catch { }
            };
        }
        catch (System.Exception ex) { PipeLog.Line("[종단 라벨] 지켜보기 실패 — " + ex.Message); }
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) { AcadApp.Idle -= OnIdle; _pending = false; return; }
        // 명령(그립 끌기 포함)이 도는 동안은 기다린다 — 끝난 뒤 한 번에
        try { if (!string.IsNullOrEmpty(doc.CommandInProgress)) return; } catch { }
        AcadApp.Idle -= OnIdle;
        _pending = false;
        try
        {
            using (doc.LockDocument())
                foreach (var r in PipeStore.All(doc.Database))
                    if (!CivilUtil.FromHandle(doc.Database, r.ProfileViewHandle).IsNull) Draw(doc, r);
            PipePalette.RefreshSoon();
        }
        catch (System.Exception ex) { PipeLog.Line("[종단 라벨] 다시 그리기 — " + ex.Message); }
    }
}
