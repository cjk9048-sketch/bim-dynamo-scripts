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

// Ops 의 한 부분: 횡단면도 · 수량 · 3D 모형
internal static partial class Ops
{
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
        route.XsecAt = new[] { at.X, at.Y };
        PipeStore.Save(db, route);
        int bad = secs.Count(s => !s.Ok);
        string msg = $"횡단도 {set.Sheets}장 · 단면 {set.Cells}개" + (bad > 0 ? $" · 못 만든 단면 {bad}" : "") + (set.Notes.Count > 0 ? " · " + string.Join(" · ", set.Notes) : "")
            + (c.Notes.Count > 0 ? " · " + string.Join(" · ", c.Notes) : "");
        PipeLog.Line($"[횡단도] «{route.Name}» {msg} · 객체 {ids.Count}(옛 것 {old} 지움) · 축척 1:{route.Std.XsecScale:0}");
        return msg;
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
}
