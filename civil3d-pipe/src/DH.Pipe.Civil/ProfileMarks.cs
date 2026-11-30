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
    internal const string LineLayer = "DHP-종단-지시선", TextLayer = "DHP-종단-지시글", PipeLayer = "DHP-종단-관";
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
            if (vid.IsNull || b.Ctx.Profile.IsEmpty) { tr.Commit(); return 0; }
            var pv = (CivilDb.ProfileView)tr.GetObject(vid, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(pv.OwnerId, OpenMode.ForWrite);
            ObjectId lineLay = CivilUtil.EnsureLayer(db, tr, LineLayer, 1), textLay = CivilUtil.EnsureLayer(db, tr, TextLayer, 7), pipeLay = CivilUtil.EnsureLayer(db, tr, PipeLayer, 4);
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

            // ── 관 모양(JACK 1130 «관 모양인데 움직일 수 있는 PVI») — PVI 선(Civil 종단)은 그대로 끌어 고치고, 거기에 맞춰 관 하단 · 상단 두 줄을 그린다.
            //    PVI 를 고치면 이 두 줄도 라벨과 함께 다시 그려진다. 샘플 양식: 청록 두 줄.
            var pl = b.Ctx.Profile.Pvi;
            for (int i = 0; i + 1 < pl.Count; i++)
            {
                double od = route.PipeAt((pl[i].S + pl[i + 1].S) / 2).Od;
                double x1 = 0, y1 = 0, x2 = 0, y2 = 0, x3 = 0, y3 = 0, x4 = 0, y4 = 0;
                if (!pv.FindXYAtStationAndElevation(b.StaBase + pl[i].S, pl[i].Z, ref x1, ref y1) || !pv.FindXYAtStationAndElevation(b.StaBase + pl[i + 1].S, pl[i + 1].Z, ref x2, ref y2)) continue;
                if (!pv.FindXYAtStationAndElevation(b.StaBase + pl[i].S, pl[i].Z + od, ref x3, ref y3) || !pv.FindXYAtStationAndElevation(b.StaBase + pl[i + 1].S, pl[i + 1].Z + od, ref x4, ref y4)) continue;
                Put(new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0)), pipeLay);
                Put(new Line(new Point3d(x3, y3, 0), new Point3d(x4, y4, 0)), pipeLay);
            }

            // ── 곡관 라벨. 같은 자리(수평 · 수직이 한 측점)의 곡관은 지시선 하나에서 위아래로 갈라 적는다(JACK 1130 «1개 지시선에서 위아래로 분기»).
            //    가까운 라벨끼리는 선반이 겹치지 않게 지시선을 한 단씩 더 높이 세운다(«겹치지 않게 알아서 간격을 위아래로»).
            var groups = new List<List<BendMark>>();
            foreach (var m in marks)
            {
                if (groups.Count > 0 && Math.Abs(groups[^1][0].Sta - m.Sta) < 0.5) groups[^1].Add(m);
                else groups.Add(new List<BendMark> { m });
            }
            var placed = new List<(double X, double Y)>();
            int n = 0;
            const double Step = 9.0;                 // 선반 사이(글 두 줄 + 틈)
            foreach (var grp in groups)
            {
                double x = 0, y = 0;
                double s = Math.Clamp(grp[0].Sta, b.S0, b.S1);
                if (!pv.FindXYAtStationAndElevation(b.StaBase + s, b.Ground.At(s), ref x, ref y)) continue;
                double top = y + 30 * f;
                for (int level = 0; level < 20; level++)
                {
                    top = y + (30 + Step * level) * f;
                    bool clear = true;
                    for (int k = 0; k < grp.Count && clear; k++)
                    {
                        double ty = top + Step * k * f;
                        clear = placed.All(p => Math.Abs(x - p.X) > 70 * f || Math.Abs(-s30 * (x - p.X) + c30 * (ty - p.Y)) >= 7.8 * f);
                    }
                    if (clear) break;
                }
                double stemTop = top + Step * (grp.Count - 1) * f;
                Put(new Line(new Point3d(x, y, 0), new Point3d(x, stemTop, 0)), lineLay);
                // 측점: 세운 선의 왼쪽에 세로로 · 첫 선반 높이에서 끝난다
                Text(new Point3d(x - 2.0 * f, top - 0.5 * f, 0), "No." + DH.Pipe.Core.Quantity.StationPlan.Name(grp[0].Sta, iv), Math.PI / 2, TextHorizontalMode.TextRight);
                for (int k = 0; k < grp.Count; k++)
                {
                    var m = grp[k];
                    double ty = top + Step * k * f;
                    placed.Add((x, ty));
                    short color = (short)(m.Vertical ? 3 : 256);
                    double len = (m.Pieces.Length > 1 ? 44 : 33) * f;
                    Put(new Line(new Point3d(x, ty, 0), new Point3d(x + len * c30, ty + len * s30, 0)), lineLay);
                    // 선반 위 = 종류(글자 사이를 띄운다) · 아래 = 규격
                    double ux = -s30, uy = c30;
                    Text(new Point3d(x + 4 * f * c30 + 2.3 * f * ux, ty + 4 * f * s30 + 2.3 * f * uy, 0), string.Join(" ", m.Title.ToCharArray()), Math.PI / 6, TextHorizontalMode.TextLeft, color);
                    Text(new Point3d(x + 3 * f * c30 - 2.3 * f * ux, ty + 3 * f * s30 - 2.3 * f * uy, 0), m.Text, Math.PI / 6, TextHorizontalMode.TextLeft, color);
                    n++;
                }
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
