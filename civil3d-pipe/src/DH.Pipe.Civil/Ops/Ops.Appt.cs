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

// Ops 의 한 부분: 밸브 · 소화전
internal static partial class Ops
{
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

    internal const string ApptApp = "DH_PIPE_APPT";

    /// <summary>
    /// ★[JACK 1203 «드레인밸브같이 원형 따로 내부 모양 따로인 것들 전부 하나의 블록으로 — 선택하기 편하게»] 밸브 · 소화전 기호 = 블록 하나.
    /// 종류마다 블록(DHP_APPT_종류)을 한 번 만들어 두고(원 + 코드표 블록 · 크기 1) 그 자리에 축척을 주어 넣는다. 누르면 통째로 잡힌다.
    /// </summary>
    internal static BlockReference ApptSymbol(Database db, Transaction tr, Point3d at, double f, ApptKind kind)
    {
        string name = "DHP_APPT_" + kind;
        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        ObjectId id;
        if (bt.Has(name)) id = bt[name];
        else
        {
            var parts = ApptRing(db, Point3d.Origin, 1, kind);
            bt.UpgradeOpen();
            var btr = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
            id = bt.Add(btr);
            tr.AddNewlyCreatedDBObject(btr, true);
            foreach (var e in parts) { btr.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
        }
        return new BlockReference(at, id) { ScaleFactors = new Scale3d(f) };
    }

    /// <summary>기호에 «어느 밸브인지»를 적어 둔다 — 사용자가 기호를 지우면 그 밸브를 찾아 지우려고.</summary>
    internal static void TagAppt(Database db, Transaction tr, Entity e, string id)
    {
        try
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(ApptApp))
            {
                rat.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = ApptApp };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            using var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, ApptApp), new TypedValue((int)DxfCode.ExtendedDataAsciiString, id));
            e.XData = rb;
        }
        catch (System.Exception ex) { PipeLog.Line("[밸브] 기호에 표식 — " + ex.Message); }
    }

    internal static string ApptIdOf(DBObject o)
    {
        try
        {
            using var rb = o.GetXDataForApplication(ApptApp);
            if (rb != null) foreach (TypedValue tv in rb) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string v) return v;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return "";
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
}
