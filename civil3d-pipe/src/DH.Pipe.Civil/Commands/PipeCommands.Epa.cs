using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil.Commands;

// PipeCommands 의 한 부분: EPANET 모드(계획_EPANET모드.html 1b)
public sealed partial class PipeCommands
{
    /// <summary>EPANET 모드를 켜고 끈다. 켜면 리본 «EPANET» 탭 · 브라우저 · 모형의 관망도가 생기고, 끄면 셋 다 사라진다.</summary>
    [CommandMethod("DH_PIPE", "DHEPANET", CommandFlags.Modal)]
    public void EpaToggle() => Run("EPANET 모드", doc =>
    {
        bool on = EpaMode.Of(doc) != null;
        if (Arg("on") == "1") { if (!on) EpaMode.On(doc); return; }
        if (on) { EpaMode.Off(doc); Say("EPANET 모드 끔"); }
        else
        {
            EpaMode.On(doc);
            var s = EpaMode.Of(doc)!;
            Say($"EPANET 모드 켬 — 절점 {s.Built?.Net.Nodes.Count ?? 0} · 관 {s.Built?.Net.Pipes.Count ?? 0}" + (s.Built?.Notes.Count > 0 ? " · " + string.Join(" · ", s.Built.Notes) : ""));
        }
    });

    private static EpaMode.State? Epa(Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        var s = EpaMode.Of(doc);
        if (s == null) Say("EPANET 모드가 꺼져 있음 → 리본 «EPANET 모드»");
        return s;
    }

    private static void EpaAgain(Autodesk.AutoCAD.ApplicationServices.Document doc, EpaMode.State s)
    {
        HydroOps.Save(doc.Database, s.P);
        s.SaveDirty = false;
        EpaMode.Rebuild(doc, s);
        EpaMode.Draw(doc, s);
        EpaMode.ReloadBrowser();
    }

    [CommandMethod("DH_PIPE", "DHEPAREFRESH", CommandFlags.Modal)]
    public void EpaRefresh() => Run("EPANET 다시 읽기", doc =>
    {
        if (Epa(doc) is not { } s) return;
        EpaAgain(doc, s);
        Say($"관망 다시 읽음 — 절점 {s.Built!.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count}" + (s.Built.Notes.Count > 0 ? " · " + string.Join(" · ", s.Built.Notes) : ""));
    });

    [CommandMethod("DH_PIPE", "DHEPARUN", CommandFlags.Modal)]
    public void EpaRun() => Run("EPANET Run", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string msg = EpaMode.Run(doc, s);
        EpaMode.ReloadBrowser();
        Say(s.Status);
        if (!PipeLog.Headless) System.Windows.MessageBox.Show(msg, "Run Status");
    });

    /// <summary>아직 없는 EPANET 단추 — 어느 단계에서 들어오는지 알린다(EPANET 과 같은 자리에 단추는 둔다 — JACK 1202 «똑같은 배치»).</summary>
    [CommandMethod("DH_PIPE", "DHEPASOON", CommandFlags.Modal)]
    public void EpaSoon() => Run("EPANET", doc => Say(Arg("what") ?? "준비 중"));

    /// <summary>메뉴의 알림 창 — Project › Summary · Report › Status · Help › Units.</summary>
    [CommandMethod("DH_PIPE", "DHEPAINFO", CommandFlags.Modal)]
    public void EpaInfo() => Run("EPANET", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string what = Arg("what") ?? "summary";
        var net = s.Built?.Net;
        string title, text;
        if (what == "status") { title = "Status Report"; text = s.Report.Length > 0 ? s.Report : "해석 결과 없음 — Run"; }
        else if (what == "units")
        {
            string u = s.P.Hydro.FlowUnits;
            title = "Units";
            text = string.Join("\n", new[]
            {
                $"Flow · Demand : {u}", "Head · Elevation · Pressure : m", "Length : m", "Diameter : mm", "Velocity : m/s", "Unit Headloss : m/km",
                $"Roughness : {(s.P.Hydro.Headloss == "D-W" ? "mm (Darcy-Weisbach)" : s.P.Hydro.Headloss == "C-M" ? "Manning n" : "Hazen-Williams C")}",
            });
        }
        else
        {
            title = "Summary";
            int nj = net?.Nodes.Count(n => n.Kind == HydroNodeKind.Junction) ?? 0, nr = net?.Nodes.Count(n => n.Kind == HydroNodeKind.Reservoir) ?? 0, np = net?.Pipes.Count ?? 0;
            text = string.Join("\n", new[]
            {
                $"Number of Junctions    {nj:N0}", $"Number of Reservoirs   {nr:N0}", "Number of Tanks        0", $"Number of Pipes        {np:N0}", "Number of Pumps        0", "Number of Valves       0",
                $"Flow Units             {s.P.Hydro.FlowUnits}", $"Headloss Formula       {s.P.Hydro.Headloss}", "Quality Parameter      None",
                "", $"해석에서 빠진 관(공급 점과 안 이어짐)  {s.Built?.Cut.Count ?? 0:N0}", $"수요 합  {(s.Built?.DemandTotal ?? 0) * HydroOptions.PerLps(s.P.Hydro.FlowUnits):0.###} {s.P.Hydro.FlowUnits}",
            });
        }
        Say(title + " — " + text.Replace("\n", " / "));
        if (!PipeLog.Headless) System.Windows.MessageBox.Show(text, title);
    });

    /// <summary>Find — 이름으로 절점 · 관을 찾아 그 자리로 가고 브라우저에서 고른다.</summary>
    [CommandMethod("DH_PIPE", "DHEPAFIND", CommandFlags.Modal)]
    public void EpaFind() => Run("EPANET Find", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var r = doc.Editor.GetString(new PromptStringOptions("\nFind — 절점 · 관의 ID(예: N12 · P3): ") { AllowSpaces = false });
        if (r.Status != PromptStatus.OK || r.StringResult.Trim().Length == 0) return;
        string id = r.StringResult.Trim();
        string? tag = s.Ent.Keys.FirstOrDefault(t => string.Equals(t[2..], id, StringComparison.OrdinalIgnoreCase) && !t.StartsWith("X:", StringComparison.Ordinal));
        if (tag == null) { Say($"«{id}» 없음"); return; }
        EpaMode.GoTo(tag);
        EpaMode.SelectInBrowser(tag);
    });

    [CommandMethod("DH_PIPE", "DHEPAOPT", CommandFlags.Modal)]
    public void EpaOptions() => Run("EPANET Options", doc => { if (Epa(doc) != null) EpaMode.ShowOptions(); });

    /// <summary>자료 준비 창(기존 관 SHP · 계량기 · 검증 / 보정 · 자료조인) — 닫으면 관망을 다시 읽는다.</summary>
    [CommandMethod("DH_PIPE", "DHEPAPREP", CommandFlags.Modal)]
    public void EpaPrep() => Run("EPANET 자료 준비", doc =>
    {
        if (Epa(doc) is not { } s) return;
        HydroOps.Save(doc.Database, s.P);
        var w = HydroStudio.ShowIt(doc);
        s.P = HydroOps.Load(doc.Database);
        EpaAgain(doc, s);
        // [원지반 가져오기]로 닫았으면 서버 지도를 연다([관망 만들기]로 닫았으면 위에서 이미 모형에 다시 그렸다)
        if (w.After.Length > 0 && w.After != "DHEPANET")
        {
            PipeArgs.Set(w.AfterArgs);
            doc.SendStringToExecute(w.After + " ", true, false, true);
        }
    });

    [CommandMethod("DH_PIPE", "DHEPAINP", CommandFlags.Modal)]
    public void EpaInp() => Run("INP 생성", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string text = EpaMode.Inp(doc, s);
        var bad = s.Built!.Net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0) Say("알림 — 이대로는 EPANET 이 못 품: " + string.Join(" · ", bad.Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)));
        string? path = Arg("path");
        if (path == null)
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = "INP 생성", Filter = "EPANET (*.inp)|*.inp", FileName = Path.GetFileNameWithoutExtension(doc.Name) + ".inp" };
            if (d.ShowDialog() != true) return;
            path = d.FileName;
        }
        File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
        Say($"INP 생성 — {Path.GetFileName(path)} (절점 {s.Built.Net.Nodes.Count} · 관 {s.Built.Net.Pipes.Count})");
    });

    /// <summary>찍은 점을 가까운 절점(관에 붙은 것 · 먼저 찍어 둔 것)에 붙인다 — 없으면 null.</summary>
    private static P2? EpaSnapNode(EpaMode.State s, P2 at, double r)
    {
        P2? best = null; double bd = r;
        if (s.Built != null)
            foreach (var n in s.Built.Net.Nodes) { double d = RawPipe.DistPublic(new P2(n.X, n.Y), at); if (d <= bd) { bd = d; best = new P2(n.X, n.Y); } }
        foreach (var q in s.Raw.Pipes) foreach (var e in new[] { q.Pts[0], q.Pts[^1] }) { double d = RawPipe.DistPublic(e, at); if (d <= bd) { bd = d; best = e; } }
        foreach (var q in s.P.Loose) { double d = RawPipe.DistPublic(q, at); if (d <= bd) { bd = d; best = q; } }
        return best;
    }

    /// <summary>찍은 점을 절점 → 저장된 관(그 자리에서 나눔) → 빈 자리 차례로 붙인다.</summary>
    private static P2 EpaAttach(EpaMode.State s, RawNet stored, P2 at, double r)
    {
        if (EpaSnapNode(s, at, r) is P2 n) return n;
        var near = NetRepair.Nearest(stored, at, r);
        if (near.Index < 0) return at;
        NetRepair.SplitAt(stored, near.Index, near.Q, s.P.Options.Tol);
        return near.Q;
    }

    [CommandMethod("DH_PIPE", "DHEPAADD", CommandFlags.Modal)]
    public void EpaAdd() => Run("EPANET Add", doc =>
    {
        if (Epa(doc) is not { } s) return;
        string kind = Arg("kind") ?? "J";
        var ed = doc.Editor;
        double r = 1.0;
        try { r = Math.Max(0.3, Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE")) * 0.012); } catch { }
        var ucs = ed.CurrentUserCoordinateSystem;
        P2? Pick(string prompt, P2? from = null)
        {
            var o = new PromptPointOptions("\n" + prompt) { AllowNone = true };
            if (from is P2 f) { o.UseBasePoint = true; o.BasePoint = new Autodesk.AutoCAD.Geometry.Point3d(f.X, f.Y, 0).TransformBy(ucs.Inverse()); }
            var res = ed.GetPoint(o);
            if (res.Status != PromptStatus.OK) return null;
            var w = res.Value.TransformBy(ucs);
            return new P2(w.X, w.Y);
        }
        var stored = s.P.ToRaw();
        int n = 0;
        if (kind == "J")
        {
            while (Pick("Junction 자리 <Enter = 끝>: ") is P2 at)
            {
                if (EpaSnapNode(s, at, r) != null) { Say("그 자리에 이미 절점 있음"); continue; }
                var near = NetRepair.Nearest(stored, at, r);
                if (near.Index >= 0) NetRepair.SplitAt(stored, near.Index, near.Q, s.P.Options.Tol);
                else s.P.Loose.Add(at);
                n++;
                s.P.TakePipes(stored);
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
        }
        else if (kind == "R")
        {
            while (Pick("Reservoir 자리 <Enter = 끝>: ") is P2 at)
            {
                P2 to = EpaAttach(s, stored, at, r);
                if (EpaSnapNode(s, to, s.P.Options.Tol) == null) s.P.Loose.Add(to);
                s.P.Sources.Add(new RawSource { At = to, Head = 0, Label = "Reservoir" + (s.P.Sources.Count + 1) });
                n++;
                s.P.TakePipes(stored);
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
            if (n > 0) Say("Reservoir 의 *Total Head 를 브라우저에서 넣을 것(처음 값 0)");
        }
        else
        {
            while (Pick("Pipe 의 시작 절점 <Enter = 끝>: ") is P2 a)
            {
                var pts = new List<P2> { EpaAttach(s, stored, a, r) };
                while (Pick("다음 점(끝 절점에서 Enter): ", pts[^1]) is P2 q) pts.Add(q);
                if (pts.Count < 2) break;
                pts[^1] = EpaAttach(s, stored, pts[^1], r);
                if (RawPipe.DistPublic(pts[0], pts[^1]) <= s.P.Options.Tol && pts.Count == 2) { Say("시작과 끝이 같은 절점"); continue; }
                s.P.TakePipes(stored);
                // EPANET 의 처음 값: 조도 100. 관경은 미터계라 300 mm(EPANET 의 12 in 자리)
                s.P.Pipes.Add(new RawPipe { Pts = pts, DiaMm = 300, Rough = 100, Existing = true, Source = "EPA", Layer = "EPANET" });
                stored = s.P.ToRaw();
                n++;
                EpaMode.Rebuild(doc, s); EpaMode.Draw(doc, s);
            }
        }
        s.P.TakePipes(stored);
        if (n > 0) EpaAgain(doc, s);
        Say(n == 0 ? "넣은 것 없음" : $"{(kind == "J" ? "Junction" : kind == "R" ? "Reservoir" : "Pipe")} {n}개 넣음");
    });

    [CommandMethod("DH_PIPE", "DHEPADEL", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void EpaDelete() => Run("EPANET Delete", doc =>
    {
        if (Epa(doc) is not { } s) return;
        var tags = new List<string>();
        if (Arg("tag") is string one) tags.Add(one);
        else
        {
            var r = doc.Editor.SelectImplied();
            if (r.Status != PromptStatus.OK) r = doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n지울 관망 객체 고르기: " });
            if (r.Status != PromptStatus.OK) return;
            using var tr = doc.Database.TransactionManager.StartTransaction();
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Entity ent) continue;
                using var xd = ent.GetXDataForApplication(EpaMode.IdApp);
                if (xd == null) continue;
                foreach (TypedValue tv in xd) if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString && tv.Value is string t) tags.Add(t);
            }
            tr.Commit();
        }
        int done = 0;
        var notes = new List<string>();
        foreach (string tag in tags.Distinct())
        {
            string id = tag[2..];
            if (tag.StartsWith("N:", StringComparison.Ordinal))
            {
                var node = s.Built?.Net.Node(id);
                if (node == null && s.LooseIds.TryGetValue(id, out var lq)) { s.P.Loose.RemoveAll(q => RawPipe.DistPublic(q, lq) <= s.P.Options.Tol); s.P.Edits.Nodes.Remove(id); done++; }
                else if (node?.Kind == HydroNodeKind.Reservoir)
                {
                    var src = s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, new P2(node.X, node.Y))).FirstOrDefault();
                    if (src != null) { s.P.Sources.Remove(src); done++; }
                }
                else notes.Add($"{id}: 관이 붙은 절점 — 붙은 관을 먼저 지움");
                continue;
            }
            // 관: 모형의 이름 «P» + 고유 번호(나뉜 토막은 «_» 앞이 저장된 관의 번호)
            string uid = id.StartsWith('P') ? id[1..] : id;
            var raw = s.Raw.Pipes.FirstOrDefault(q => q.Uid == uid);
            if (raw != null && raw.Source == HydroProject.RouteSource) { notes.Add($"{id}: 신설 노선의 관 — 평면도에서 노선을 고침"); continue; }
            int k = uid.IndexOf('_');
            string root = k > 0 ? uid[..k] : uid;
            int removed = s.P.Pipes.RemoveAll(q => q.Uid == root);
            if (removed > 0) { s.P.Edits.Pipes.Remove("P" + root); done++; }
        }
        if (done > 0) EpaAgain(doc, s);
        Say((done > 0 ? $"{done}개 지움" : "지운 것 없음") + (notes.Count > 0 ? " · " + string.Join(" · ", notes.Take(3)) : ""));
    });
}
