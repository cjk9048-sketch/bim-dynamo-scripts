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

// PipeCommands 의 한 부분: 원지반 · 지층
public sealed partial class PipeCommands
{
    // ================================================================ ① 원지반
    [CommandMethod("DH_PIPE", "DHPIPESURF", CommandFlags.Modal)]
    public void PickSurface() => Run("원지반", doc =>
    {
        var db = doc.Database;
        var list = RouteBuilder.Surfaces(db);
        if (list.Count == 0) throw new InvalidOperationException("원지반(TIN 지표면) 없음 → 먼저 만들기");
        ObjectId pick = list[0].Id;
        if (Arg("surf") is string want)
        {
            if (list.All(x => x.Name != want)) throw new InvalidOperationException("그 지표면 없음 → [새로 고침]");
            pick = list.First(x => x.Name == want).Id;
        }
        else if (list.Count > 1 && !FromPanel)
        {
            var sb = new StringBuilder("지표면:");
            for (int i = 0; i < list.Count; i++) sb.Append($"\n  {i + 1}. {list[i].Name}");
            Say(sb.ToString());
            var o = new PromptIntegerOptions("\n원지반 번호") { LowerLimit = 1, UpperLimit = list.Count, DefaultValue = 1, UseDefaultValue = true, AllowNone = true };
            var r = doc.Editor.GetInteger(o);
            if (r.Status != PromptStatus.OK && r.Status != PromptStatus.None) return;
            pick = list[(r.Status == PromptStatus.OK ? r.Value : 1) - 1].Id;
        }
        string handle = CivilUtil.Handle(pick);
        PipeStore.SetText(db, "SURFACE", handle);       // 도면 안에(레지스트리에 두면 다른 도면의 같은 손잡이와 섞인다 — 검토 보통)
        var route = PipeStore.Current(db);
        if (route != null) { route.SurfaceHandle = handle; PipeStore.Save(db, route); }
        Say("원지반 = " + list.First(s => s.Id == pick).Name);
    });

    [CommandMethod("DH_PIPE", "DHPIPESTRATA", CommandFlags.Modal)]
    public void AddStrata() => Run("땅속 값", doc =>
    {
        var db = doc.Database;
        var route = NeedRoute(doc);
        var b = RouteBuilder.Build(db, route, needProfile: false);
        string? k = Keyword(doc, "sop", "땅속 값", "A", ("A", "더하기"), ("C", "모두지우기"));
        if (k == null) return;
        if (k == "C") { route.Strata.Clear(); PipeStore.Save(db, route); Say("땅속 값 지움 → 전부 토사 · 육상"); return; }
        if (ArgNum("i") is double si)
        {
            int ix = (int)si;
            if (ix < 0 || ix >= route.Strata.Count) throw new InvalidOperationException("그 값 없음 → [새로 고침]");
            route.Strata.RemoveAt(ix);
            PipeStore.Save(db, route);
            Say($"땅속 값 지움 · 남은 것 {route.Strata.Count}곳");
            return;
        }
        double? s = Arg("where") == "all" ? null : PickStation(doc, b.Ctx.Plan, route, "시추 자리(평면에서 찍기) <노선 전체>: ", b.S0, b.S1);
        double? soil = Number(doc, "soil", "토사 두께(m) <0 = 끝없이 토사>", 0);
        if (soil == null) return;
        double? wr = soil.Value > 0 ? Number(doc, "wr", "풍화암 두께(m) <0 = 그 아래 전부 풍화암>", 0) : 0;
        if (wr == null) return;
        double? wd = Number(doc, "wd", "지하수위 깊이(지반 아래 m) <0 = 없음>", 0);
        if (wd == null) return;
        var p = new StrataPoint
        {
            Sta = s ?? 0,
            SoilThk = soil.Value > 0 ? soil.Value : null,
            WrThk = wr.Value > 0 ? wr.Value : null,
            WaterDepth = wd.Value > 0 ? wd.Value : null,
        };
        route.Strata.RemoveAll(x => Math.Abs(x.Sta - p.Sta) < 0.05);
        route.Strata.Add(p);
        route.Strata = route.Strata.OrderBy(x => x.Sta).ToList();
        PipeStore.Save(db, route);
        Say($"{Sta(route, p.Sta)} 토사 {(p.SoilThk.HasValue ? p.SoilThk.Value.ToString("0.0") : "끝없이")} · 풍화암 {(p.WrThk.HasValue ? p.WrThk.Value.ToString("0.0") : "-")} · 지하수위 {(p.WaterDepth.HasValue ? p.WaterDepth.Value.ToString("0.0") : "없음")} · 시추 {route.Strata.Count}곳");
    });

    /// <summary>부지정지 애드인의 명령을 부른다(원지반 만들기 · 지층 · 로드뷰).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEGRADING", CommandFlags.Modal)]
    public void CallGrading() => Run("부지정지 부르기", doc =>
    {
        if (!GradingLoaded()) throw new InvalidOperationException("부지정지 애드인 없음 → 설치 · 이미 있는 지표면은 [지표면 고르기]");
        string? k = Keyword(doc, "g", "원지반", "G", ("G", "원지반창"), ("M", "서버지도"), ("N", "수치지도"), ("C", "자르기"), ("S", "지층"), ("V", "로드뷰"));
        if (k == null) return;
        string cmd = k switch { "N" => "DHNGII", "C" => "DHCROP", "S" => "DHSTRATA", "V" => "DHROADVIEW", "M" => "DHCONTOUR", _ => "DHGROUNDPANEL" };
        // ★[JACK 1202 «원지반 가져오기를 하면 서버에서 가져오기 창이 뜨고 관망 위치에 맞게 구역이 지정된 상태여야»]
        //   서버 지도를 바로 열고, 받은 범위(box = x0,y0,x1,y1 · 도면 좌표)를 지도에 미리 그려 두게 부지정지에 넘긴다
        if (k == "M" && Arg("box") is string box)
        {
            var v = box.Split(',').Select(t => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : double.NaN).ToArray();
            bool sent = false;
            if (v.Length == 4 && v.All(double.IsFinite))
                try
                {
                    var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "DH.Grading.Civil");
                    var m = asm?.GetTypes().FirstOrDefault(t => t.Name == "MapPalette")?.GetMethod("Preset", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (m != null) { m.Invoke(null, new object[] { v[0], v[1], v[2], v[3] }); sent = true; }
                }
                catch (System.Exception ex) { PipeLog.Line("[원지반] 범위 넘기기 — " + ex.Message); }
            Say(sent ? $"서버 지도에 관망 범위({v[2] - v[0]:N0} × {v[3] - v[1]:N0} m)를 그려 둠 → 지도에서 [가져오기]" : "부지정지 애드인이 옛 판 → 지도에서 범위를 직접 찍기(부지정지를 새로 설치하면 범위가 미리 그려짐)");
        }
        doc.SendStringToExecute(cmd + " ", true, false, true);
    });

    /// <summary>지층 창에서 [평면에서 찍기] — 찍는 대로 도면에 저장하고 표식을 그린다(Enter 로 끝).</summary>
    [CommandMethod("DH_PIPE", "DHPIPEBOREPICK", CommandFlags.Modal)]
    public void PickBore() => Run("보링공 찍기", doc =>
    {
        var db = doc.Database;
        int n = 0, total = 0;
        // 찍는 동안에는 창을 잠근다(창과 명령이 서로의 값을 덮어쓰지 않게). 잠글 때 창의 안 쓴 값이 저장될 수 있으므로 «잠근 뒤에» 도면에서 읽는다
        PipeStrataPalette.Picking(true);
        try
        {
            var d = PipeBore.Load(db);
            var route = PipeStore.Current(db);
            var (ground, gname, gok) = PipeBore.Ground(db, route);
            if (!gok) Say(gname + " — 지반고는 원지반이 생기면 읽음");
            double hs = route?.Std.ProfileHScale ?? 1000;
            while (true)
            {
                var ppr = doc.Editor.GetPoint(new PromptPointOptions($"\n보링공 자리 찍기({d.NextName()}) <끝>: ") { AllowNone = true });
                if (ppr.Status != PromptStatus.OK) break;
                var w = ppr.Value.TransformBy(doc.Editor.CurrentUserCoordinateSystem);
                var h = new BoreHole { Name = d.NextName(), X = Math.Round(w.X, 3), Y = Math.Round(w.Y, 3) };
                d.Holes.Add(h);
                PipeBore.Save(db, d);
                PipeBore.DrawMarks(db, d, hs);
                double? gl = ground(h.X, h.Y);
                Say($"{h.Name} — 지반고 {(gl == null ? "못 읽음(원지반 밖)" : gl.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))}");
                n++;
            }
            total = d.Holes.Count;
        }
        finally { PipeStrataPalette.Picking(false); }        // 창을 풀고 도면의 값을 다시 읽는다
        if (n > 0) Say($"보링공 {n}개 더함 · 모두 {total}개 → 표에 값 넣기");
    });

    [CommandMethod("DH_PIPE", "DHPIPEBORE", CommandFlags.Session)]
    public void Boreholes() => Run("지층", doc =>
    {
        // 관로의 지층 창(JACK 1128 «관로에 지층 창은 따로 둬») — 보링공 값을 도면에 저장하고 계산할 때 바로 쓴다.
        // 부지정지가 만든 지층면이 도면에 있으면, 관로 지층 창에 값을 넣기 전까지는 그 면을 그대로 읽는다.
        PipeStrataPalette.Show();
    });
}
