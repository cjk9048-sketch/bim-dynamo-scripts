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

    internal const string BasemapLayer = "DH-배경지도";

    /// <summary>이 도면에 위성지도(부지정지의 배경지도 — 레이어 DH-배경지도의 그림)가 깔려 있는가. 객체를 열지 않고 종류부터 거른다.</summary>
    // ★[JACK 1210 «연동 관련 버벅임» · 독립 검토 3] 단계 표시가 2초마다 이 함수로 모형 공간 전체(관 3만 + 절점 기호 2.9만)를 훑었다 → 도면마다 30초 동안은 앞의 답을 쓴다
    private static IntPtr _bmDb; private static DateTime _bmAt; private static bool _bmHas;
    internal static bool HasBasemap(Database db)
    {
        if (_bmDb == db.UnmanagedObject && (DateTime.UtcNow - _bmAt).TotalSeconds < 30) return _bmHas;
        bool has = ScanBasemap(db);
        _bmDb = db.UnmanagedObject; _bmAt = DateTime.UtcNow; _bmHas = has;
        return has;
    }
    private static bool ScanBasemap(Database db)
    {
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
        {
            if (id.ObjectClass.DxfName != "IMAGE") continue;
            if (tr.GetObject(id, OpenMode.ForRead) is RasterImage ri && string.Equals(ri.Layer, BasemapLayer, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool HasBasemapSafe(Database db) { try { return HasBasemap(db); } catch { return false; } }

    /// <summary>
    /// ★[JACK 1203 «위성지도 켜기(불러와져 있으면 끄기로 이름 바뀜) — 켜면 원지반에서 불러온 경계대로 위성지도가 매핑되고 다시 끄기를 누르면 없어지게»]
    /// 위성지도 켜기 / 끄기 — 깔려 있으면 지우고(부지정지의 DHMAPOFF), 없으면 원지반(지표면)의 범위에 깐다(DHMAP 에 두 구석을 넘김).
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPESAT", CommandFlags.Modal)]
    public void SatToggle() => Run("위성지도", doc =>
    {
        var db = doc.Database;
        if (!GradingLoaded()) throw new InvalidOperationException("부지정지 부품 없음 → 설치 확인");
        if (HasBasemap(db)) { doc.SendStringToExecute("DHMAPOFF ", true, false, true); return; }
        var surfs = RouteBuilder.Surfaces(db);
        if (surfs.Count == 0) throw new InvalidOperationException("원지반 없음 → 먼저 [원지반 작성]");
        // ★[JACK 1207 «원지반을 서로 다른 멀리 떨어진 두 곳을 가져오면 엄청 넓게 가져와서 튕겨버려»] 원지반마다의 네모를 모으고,
        //   가까운 것(200 m 안)끼리만 한 범위로 합친다 → 멀리 떨어진 곳은 따로따로 받는다(전: 모두를 감싸는 네모 하나 — 그 사이의 빈 땅까지 받음)
        const double Near = 200;
        var boxes = new List<(double X0, double Y0, double X1, double Y1)>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (var (id, _) in surfs)
                try
                {
                    var e = ((Entity)tr.GetObject(id, OpenMode.ForRead)).GeometricExtents;
                    if (e.MaxPoint.X - e.MinPoint.X >= 1 && e.MaxPoint.Y - e.MinPoint.Y >= 1) boxes.Add((e.MinPoint.X, e.MinPoint.Y, e.MaxPoint.X, e.MaxPoint.Y));
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            tr.Commit();
        }
        if (boxes.Count == 0) throw new InvalidOperationException("원지반의 범위를 못 읽음");
        for (bool merged = true; merged;)
        {
            merged = false;
            for (int a = 0; a < boxes.Count && !merged; a++)
                for (int c = a + 1; c < boxes.Count && !merged; c++)
                {
                    var (p, q) = (boxes[a], boxes[c]);
                    if (p.X0 - Near > q.X1 || q.X0 - Near > p.X1 || p.Y0 - Near > q.Y1 || q.Y0 - Near > p.Y1) continue;
                    boxes[a] = (Math.Min(p.X0, q.X0), Math.Min(p.Y0, q.Y0), Math.Max(p.X1, q.X1), Math.Max(p.Y1, q.Y1));
                    boxes.RemoveAt(c);
                    merged = true;
                }
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Say(boxes.Count == 1 ? $"위성지도 — 원지반 범위 {boxes[0].X1 - boxes[0].X0:N0} × {boxes[0].Y1 - boxes[0].Y0:N0} m"
            : $"위성지도 — 떨어진 원지반 {boxes.Count}곳을 따로 받음({string.Join(" · ", boxes.Take(4).Select(q => $"{q.X1 - q.X0:N0} × {q.Y1 - q.Y0:N0} m"))}{(boxes.Count > 4 ? " …" : "")})");
        PipeLog.Line($"[위성지도] 원지반 {surfs.Count}개 → 받을 범위 {boxes.Count}곳");
        // 부지정지의 «위성지도 추가»에 두 구석을 그대로 넘긴다(그 명령이 좌표계 · 화질 · 그림 붙이기를 다 한다 · 여러 번 부르면 여러 곳에 깔린다)
        // ★[JACK 1203 «위성지도 켜기 시 불러오는 시간이 걸리니 부지정지 때처럼 로딩 팝업 — 원지반 경계로 위성지도 다운로드 중»]
        //   DHMAP 은 이 명령이 끝난 뒤에 돈다 → 지금 띄우고, 마지막 DHMAP 이 끝나면(끝 · 취소 · 실패) 닫는다. 알림 창이 뜨면 팝업이 저절로 숨는다(BusyPopup).
        DH.Grading.Civil.BusyPopup.Show(boxes.Count == 1 ? "원지반 경계로 위성지도 다운로드 중…" : $"원지반 경계로 위성지도 다운로드 중… ({boxes.Count}곳)");
        CommandEventHandler? done = null;
        int left = boxes.Count;
        void Off() { try { doc.CommandEnded -= done; doc.CommandCancelled -= done; doc.CommandFailed -= done; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { DH.Grading.Civil.BusyPopup.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        // ★[JACK 1203 «위성지도도 안 잘려»] 깔린 뒤에 원지반의 테두리 모양대로 오려 낸다(네모로 깔고 → 오림)
        void Clip()
        {
            try { using (doc.LockDocument()) { int n = BasemapClip.Apply(db); if (n > 0) { try { doc.Editor.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } } } }
            catch (System.Exception ex) { PipeLog.Line("[위성지도] 오리기 — " + ex.Message); }
        }
        done = (_, e) =>
        {
            if (!string.Equals(e.GlobalCommandName, "DHMAP", StringComparison.OrdinalIgnoreCase) || --left > 0) return;
            bool ok = HasBasemapSafe(db); Off(); if (ok) Clip();
        };
        doc.CommandEnded += done; doc.CommandCancelled += done; doc.CommandFailed += done;
        try { doc.SendStringToExecute(string.Concat(boxes.Select(q => string.Format(inv, "DHMAP {0:0.###},{1:0.###} {2:0.###},{3:0.###} ", q.X0, q.Y0, q.X1, q.Y1))), true, false, true); }
        catch { Off(); throw; }
    });

    /// <summary>
    /// ★[JACK 1203 «원지반 수정 — 선형을 다중 선택하고 엔터 · 폭 입력하면 원지반이 그 폭만큼 남기고 삭제 · 숨기기가 아니고 정말 삭제»]
    /// 원지반 수정: 선(폴리선 · 선 · 선형) 여러 개 → Enter → 띠 전체 폭 → 띠 밖의 원지반을 진짜로 지운다(GroundTrim).
    /// 인자(시험): ids 대신 미리 골라 둔 것 · width.
    /// </summary>
    [CommandMethod("DH_PIPE", "DHPIPEGROUNDTRIM", CommandFlags.Modal | CommandFlags.UsePickSet)]
    public void GroundTrimCmd() => Run("노선으로 자르기", doc =>
    {
        var db = doc.Database;
        var ed = doc.Editor;
        var surfs = RouteBuilder.Surfaces(db);
        if (surfs.Count == 0) throw new InvalidOperationException("원지반 없음 → 먼저 [원지반 가져오기]");
        if (PipeStore.All(db).Count > 0) throw new InvalidOperationException("노선이 이미 있음 — 노선으로 자르기는 노선을 만들기 전에(지표면이 새로 지어져 노선의 지반선이 끊김)");
        // 원지반: 적어 둔 것 → 하나뿐이면 그것 → 여럿이면 고르게
        ObjectId surf = CivilUtil.FromHandle(db, PipeStore.GetText(db, "SURFACE"));
        if (surf.IsNull || surfs.All(s => s.Id != surf))
        {
            if (surfs.Count == 1) surf = surfs[0].Id;
            else
            {
                var pe = new PromptEntityOptions("\n자를 원지반(지표면) 누르기: ");
                pe.SetRejectMessage("\n지표면 아님");
                pe.AddAllowedClass(typeof(CivilDb.TinSurface), true);
                var pr = ed.GetEntity(pe);
                if (pr.Status != PromptStatus.OK) return;
                surf = pr.ObjectId;
            }
        }
        var sel = ed.SelectImplied();
        if (sel.Status != PromptStatus.OK || sel.Value == null || sel.Value.Count == 0)
            sel = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n남길 자리의 선 고르기(폴리선 · 선 · 선형 — 여러 개 · Enter 로 끝): " });
        if (sel.Status != PromptStatus.OK || sel.Value == null) return;
        try { ed.SetImpliedSelection(Array.Empty<ObjectId>()); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var lines = new List<List<Point2d>>();
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in sel.Value.GetObjectIds())
            {
                var pts = new List<Point2d>();
                switch (tr.GetObject(id, OpenMode.ForRead))
                {
                    case Polyline pl:
                        // 호가 든 폴리선은 5 m 마다 잘게
                        if (pl.HasBulges) { double len = pl.Length; for (double d = 0; d < len; d += 5) { var q = pl.GetPointAtDist(d); pts.Add(new Point2d(q.X, q.Y)); } var e2 = pl.GetPointAtDist(len); pts.Add(new Point2d(e2.X, e2.Y)); }
                        else for (int i = 0; i < pl.NumberOfVertices; i++) { var q = pl.GetPoint3dAt(i); pts.Add(new Point2d(q.X, q.Y)); }
                        if (pl.Closed && pts.Count > 2) pts.Add(pts[0]);
                        break;
                    case Line ln: pts.Add(new Point2d(ln.StartPoint.X, ln.StartPoint.Y)); pts.Add(new Point2d(ln.EndPoint.X, ln.EndPoint.Y)); break;
                    case Polyline3d p3: foreach (ObjectId vid in p3) if (tr.GetObject(vid, OpenMode.ForRead) is PolylineVertex3d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                    case Polyline2d p2: foreach (ObjectId vid in p2) if (tr.GetObject(vid, OpenMode.ForRead) is Vertex2d v) pts.Add(new Point2d(v.Position.X, v.Position.Y)); break;
                    case CivilDb.Alignment al:
                        for (double st = al.StartingStation; ; st += 5)
                        {
                            double sv = Math.Min(st, al.EndingStation), x = 0, y = 0;
                            al.PointLocation(sv, 0, ref x, ref y); pts.Add(new Point2d(x, y));
                            if (sv >= al.EndingStation - 1e-9) break;
                        }
                        break;
                }
                if (pts.Count >= 2) lines.Add(pts);
            }
            tr.Commit();
        }
        if (lines.Count == 0) throw new InvalidOperationException("선이 없음 → 폴리선 · 선 · 선형 고르기");
        double width;
        if (ArgNum("width") is double w0) width = w0;
        else
        {
            var pw = new PromptDoubleOptions("\n남길 띠의 전체 폭(m · 선 양쪽 반씩)") { DefaultValue = _trimWidth, UseDefaultValue = true, AllowNegative = false, AllowZero = false };
            var wr = ed.GetDouble(pw);
            if (wr.Status != PromptStatus.OK) return;
            width = wr.Value;
        }
        if (width < 2) throw new InvalidOperationException("폭 2 m 미만 → 다시");
        _trimWidth = width;
        var r = GroundTrim.Run(doc, surf, lines, width);
        try { ed.Regen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"노선으로 자르기 — «{r.Name}» 점 {r.Before:N0} → {r.After:N0}개 · 삼각형 {r.TrisBefore:N0} → {r.TrisAfter:N0}개" + (r.Sources > 0 ? $" · 원본 등고선 · 표고점 {r.Sources:N0}개 지움" : "") + $" · 선 {lines.Count}개 · 폭 {width:0.#} m");
    });
    private static double _trimWidth = 200;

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
