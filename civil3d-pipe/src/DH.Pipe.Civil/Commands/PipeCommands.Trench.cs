using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using CivilDb = Autodesk.Civil.DatabaseServices;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: 터파기 구간 · 횡단면도 · 수량
public sealed partial class PipeCommands
{
    // ================================================================ ④ 구간 공법 · 땅속
    [CommandMethod("DH_PIPE", "DHPIPEMETHOD", CommandFlags.Modal)]
    public void AddMethod() => Run("구간 공법", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        // ★[JACK 1201 «구간 공법은 평면뿐 아니라 종단에서도 · 기존 측점을 찍으면 그 측점 · 없는 곳을 찍으면 측점이 추가»]
        var stations = RouteEngine.Stations(b.Ctx, b.S0, b.S1);
        double? a = PickSpanEnd(doc, route, b, stations, "구간 시작점(평면 또는 종단뷰에서 찍기): ");
        if (a == null) return;
        double? e = PickSpanEnd(doc, route, b, stations, "구간 끝점: ");
        if (e == null) return;
        string? k = Keyword(doc, "mkind", "터파기 방식", "O", MethodKeys);
        if (k == null) return;
        var m = new MethodSpan { Kind = KindOf(k) };
        switch (m.Kind)
        {
            case MethodKind.Open:
            {
                double? n = Number(doc, "slope", "토사 경사 1:", route.Std.SlopeSoil);
                if (n == null) return;
                if (Math.Abs(n.Value - route.Std.SlopeSoil) > 1e-9) m.SlopeSoil = n.Value;
                break;
            }
            case MethodKind.RiverOpen:
            {
                double? cv = Number(doc, "cover", "하상 아래 토피(m)", route.Std.RiverCover, false);
                if (cv == null) return;
                m.Cover = cv.Value;
                string? enc = Keyword(doc, "encase", "콘크리트 보호공", "Y", ("Y", "있음"), ("N", "없음"));
                if (enc == null) return;
                m.Encase = enc == "Y";
                string? dam = Keyword(doc, "dam", "가물막이", "B", ("B", "톤마대"), ("S", "시트파일"));
                if (dam == null) return;
                m.Dam = dam == "S" ? DamKind.Sheet : DamKind.Bag;
                break;
            }
            case MethodKind.Jacking:
            {
                double? cv = Number(doc, "cover", "하상(가장 낮은 땅) 아래 토피(m · 케이싱 윗면)", route.Std.JackCover, false);
                if (cv == null) return;
                m.Cover = cv.Value;
                string? sh = Keyword(doc, "shaft", "수직구", "R", ("R", "사각"), ("C", "원형"));
                if (sh == null) return;
                m.Shaft = sh == "C" ? ShaftShape.Circle : ShaftShape.Rect;
                if (m.Shaft == ShaftShape.Rect)
                {
                    string? w = Keyword(doc, "wall", "수직구 흙막이", "H", ("H", "H파일토류판"), ("S", "시트파일"));
                    if (w == null) return;
                    m.Wall = w == "S" ? ShaftWall.Sheet : ShaftWall.HPile;
                }
                // 수직구 크기(창에서만 · «폭x길이» 또는 «지름») — 비었거나 못 읽으면 기준값
                static (double?, double?) Size(string? t)
                {
                    if (string.IsNullOrWhiteSpace(t)) return (null, null);
                    var p = t.Replace('×', 'x').Replace('X', 'x').Replace('*', 'x').Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    double? a = p.Length > 0 && double.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v0) && v0 >= 1 && v0 <= 30 ? v0 : null;
                    double? b2 = p.Length > 1 && double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v1) && v1 >= 1 && v1 <= 30 ? v1 : null;
                    return (a, b2 ?? a);
                }
                (m.LaunchW, m.LaunchL) = Size(Arg("launch"));
                (m.ArriveW, m.ArriveL) = Size(Arg("arrive"));
                break;
            }
            default:
            {
                double? w = Number(doc, "width", "바닥폭(m) <0 = 규칙대로>", 0);
                if (w == null) return;
                if (w.Value > 0) m.Width = w.Value;
                break;
            }
        }
        // ★[JACK 1201] 저장해 둔 터파기 유형을 이 구간에 지정(창에서 고른 것) — 유형의 값 · 방식(가시설 유형이면 그 흙막이)이 먼저다
        if (!m.IsLevel && Arg("ttype") is string tt)
        {
            var type = route.TrenchTypes.FirstOrDefault(x => x.Name == tt) ?? throw new InvalidOperationException($"터파기 유형 «{tt}» 없음 → [터파기 횡단 작성기]");
            type.ApplyTo(m);
        }
        Ops.SetMethod(route, a.Value, e.Value, m);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        bool level = m.IsLevel && !CivilUtil.FromHandle(db, route.PipeProfileHandle).IsNull;
        Say($"{Sta(route, Math.Min(a.Value, e.Value))} ~ {Sta(route, Math.Max(a.Value, e.Value))} = {MethodSpan.NameOf(m.Kind)} · 구간 {route.Methods.Count}개"
            + (level ? " · 종단을 이 구간 높이에 맞추려면 [처음 종단]을 다시" : ""));
    });

    [CommandMethod("DH_PIPE", "DHPIPEMETHODDEL", CommandFlags.Modal)]
    public void DelMethod() => Run("구간 지우기", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        if (route.Methods.Count == 0) throw new InvalidOperationException("공법 구간 없음(전부 Open Cut)");
        MethodSpan hit;
        if (ArgNum("i") is double mi)
        {
            int ix = (int)mi;
            if (ix < 0 || ix >= route.Methods.Count) throw new InvalidOperationException("그 구간 없음 → [새로 고침]");
            hit = route.Methods[ix];
        }
        else
        {
            var b = RouteBuilder.Build(db, route, needProfile: false);
            double? s = PickStation(doc, b.Ctx.Plan, route, "지울 구간 안을 찍기: ", b.S0, b.S1);
            if (s == null) return;
            hit = route.Methods.FirstOrDefault(m => s.Value >= m.StaFrom && s.Value <= m.StaTo) ?? throw new InvalidOperationException("그 자리에 구간 없음");
        }
        route.Methods.Remove(hit);
        PipeStore.Save(db, route);
        try { Ops.DrawMarks(doc, route); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"{MethodSpan.NameOf(hit.Kind)} 구간 지움 → Open Cut · 남은 구간 {route.Methods.Count}");
    });

    // ================================================================ ⑤ 횡단도
    [CommandMethod("DH_PIPE", "DHPIPEXSEC", CommandFlags.Modal)]
    public void XsecSheets() => Run("횡단도", doc =>
    {
        var route = NeedRoute(doc);
        double? sc = Number(doc, "sc", "축척 1:", route.Std.XsecScale, false);
        if (sc == null) return;
        route.Std.XsecScale = sc.Value;
        // redo=Y: 이미 그린 횡단면도를 같은 자리에 다시(토적표를 바꾼 뒤 — 표 크기에 맞춰 칸 · 장을 다시 나눈다). 그린 적이 없으면 아무것도 안 한다
        if (Arg("redo") == "Y")
        {
            if (CivilUtil.GroupCount(doc.Database, CivilUtil.GroupName("XSEC", route.AlignHandle)) == 0 || route.XsecAt is not { Length: 2 } xa) return;
            Say("횡단면도 다시 — " + Ops.DrawXsec(doc, route, new Point3d(xa[0], xa[1], 0)));
            return;
        }
        var ppr = doc.Editor.GetPoint("\n횡단도 놓을 자리(첫 장 왼쪽 아래): ");
        if (ppr.Status != PromptStatus.OK) return;
        PipeStore.Save(doc.Database, route);
        Say(Ops.DrawXsec(doc, route, ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem)));
    });

    // ================================================================ ⑥ 수량 · 3D
    [CommandMethod("DH_PIPE", "DHPIPEQTY", CommandFlags.Modal)]
    public void Qty() => Run("수량", doc =>
    {
        var route = NeedRoute(doc);
        string dir = "";
        try { dir = Path.GetDirectoryName(doc.Name) ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string path = Path.Combine(dir, $"{Safe(route.Name)}_수량산출서.xlsx");
        if (!PipeLog.Headless)
        {
            var o = new PromptSaveFileOptions("\n엑셀 저장") { Filter = "엑셀 (*.xlsx)|*.xlsx", InitialDirectory = dir, InitialFileName = Path.GetFileName(path) };
            var r = doc.Editor.GetFileNameForSave(o);
            if (r.Status != PromptStatus.OK) return;
            path = r.StringResult;
        }
        string msg;
        try { msg = Ops.ExportXlsx(doc, route, path); }
        catch (IOException) { throw new InvalidOperationException("엑셀 파일이 열려 있음 → 닫고 다시"); }
        Say(msg + "\n  " + path);
    });

    [CommandMethod("DH_PIPE", "DHPIPE3D", CommandFlags.Modal)]
    public void Model3D() => Run("3D", doc => Say(Ops.Make3D(doc, NeedRoute(doc))));
}
