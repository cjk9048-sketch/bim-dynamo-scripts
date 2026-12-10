using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using Polyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «도면에서 고르기 — Ctrl 을 누른 채 선택하면 연결된 모든 객체 · Alt 를 누른 채 선택하면 그 객체의 레이어에서 폴리선 · 선만 ·
///   마우스 커서에 부지정지 때 라벨처럼 두 줄로(부지정지 라벨의 60 % 크기)»] 관망해석 작성기의 «도면에서 고르기».
/// 캐드의 객체 고르기는 Ctrl · Alt 를 제 뜻(하위 객체 등)으로 쓰므로 자리 찍기로 받는다: 선을 누르면 그 선 · 빈 곳을 누르면 상자(오른쪽으로 = 안에 든 것 · 왼쪽으로 = 걸친 것) ·
/// 고른 것을 다시 누르면 빠짐 · Enter 로 끝. 라벨은 지그 그림이라 도면에 아무것도 안 남는다.
/// </summary>
internal static class NetPick
{
    private const string Line1 = "Ctrl: 연결된 객체 모두 선택", Line2 = "Alt: 선택한 객체 레이어 모두 선택";
    // 부지정지 커서 라벨(글 15 px)의 60 %
    private const double TextPx = 9, OffPx = 18, UpPx = 20, PadX = 7, PadY = 4, RadPx = 3;
    private static readonly SelectionFilter Lines = new(new[] { new TypedValue((int)DxfCode.Start, "LWPOLYLINE,LINE,POLYLINE") });

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    private static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    private static double Dpi() { try { uint d = GetDpiForSystem(); return d >= 96 ? d / 96.0 : 1.0; } catch { return 1.0; } }

    /// <summary>고른 선 · 폴리선(null = Esc).</summary>
    internal static List<ObjectId>? Pick(Document doc)
    {
        var ed = doc.Editor; var db = doc.Database;
        var picked = new HashSet<ObjectId>();
        Graph? graph = null;
        // ★[JACK 1210 «Alt 누르고 객체 선택까지는 되는데 그 상태에서 엔터나 스페이스바를 누르면 바로 들어가야 하는데 꼭 마우스를 눌러 줘야 돼»]
        //   원인(짐작 — 윈도우의 Alt 동작): Alt 를 눌렀다 떼면 창이 «메뉴 모드»로 들어가 키 입력이 리본 · 메뉴로 간다 → 도면을 한 번 눌러야 Enter 가 명령으로 온다.
        //   고르는 동안에는 Alt 의 누름 · 뗌 · 메뉴 켜기 메시지를 삼키고, Ctrl · Alt 로 고른 뒤에는 도면 창에 초점을 다시 준다.
        PreTranslateMessageEventHandler eatAlt = (_, e) =>
        {
            try
            {
                int msg = e.Message.message; long wp = e.Message.wParam.ToInt64();
                if ((msg is 0x0104 or 0x0105) && wp == 0x12) e.Handled = true;                 // WM_SYSKEYDOWN · WM_SYSKEYUP + VK_MENU
                else if (msg == 0x0112 && (wp & 0xFFF0) == 0xF100) e.Handled = true;           // WM_SYSCOMMAND · SC_KEYMENU
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        };
        bool hooked = false;
        try { Autodesk.AutoCAD.ApplicationServices.Application.PreTranslateMessage += eatAlt; hooked = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try
        {
            while (true)
            {
                var jig = new LabelJig(ed, $"\n선 고르기 — {picked.Count:N0}개: ");
                PromptResult r;
                try { r = ed.Drag(jig); } catch (System.Exception ex) { PipeLog.Line("[도면에서 고르기] 지그 — " + ex.Message); return Fallback(ed); }
                if (r.Status != PromptStatus.OK) { if (jig.Last == PromptStatus.None) return picked.ToList(); return null; }
                bool ctrl = Down(0x11), alt = Down(0x12);
                var toUcs = ed.CurrentUserCoordinateSystem.Inverse();
                var p = jig.Point.TransformBy(toUcs);
                double d = 6 * jig.Px;
                var hit = ed.SelectCrossingWindow(new Point3d(p.X - d, p.Y - d, p.Z), new Point3d(p.X + d, p.Y + d, p.Z), Lines);
                var ids = new List<ObjectId>();
                if (hit.Status == PromptStatus.OK && hit.Value.Count > 0)
                {
                    ObjectId seed = hit.Value.GetObjectIds()[0];
                    if (ctrl) { graph ??= new Graph(db); ids.AddRange(graph.Connected(seed)); }
                    else if (alt) ids.AddRange(SameLayer(db, seed));
                    else if (picked.Contains(seed)) { Mark(db, new[] { seed }, false); picked.Remove(seed); continue; }
                    else ids.Add(seed);
                }
                else
                {
                    // 빈 곳 = 상자로 고르기
                    var c = ed.GetCorner(new PromptCornerOptions("\n반대 구석: ", p));
                    if (c.Status != PromptStatus.OK) continue;
                    var box = c.Value.X >= p.X ? ed.SelectWindow(p, c.Value, Lines) : ed.SelectCrossingWindow(p, c.Value, Lines);
                    if (box.Status == PromptStatus.OK) ids.AddRange(box.Value.GetObjectIds());
                }
                var add = ids.Where(picked.Add).ToList();
                Mark(db, add, true);
                if (ctrl || alt)
                {
                    ed.WriteMessage($"\n{(ctrl ? "연결된 것" : "같은 레이어")} {ids.Count:N0}개");
                    try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
            }
        }
        finally
        {
            Mark(db, picked, false);
            if (hooked) try { Autodesk.AutoCAD.ApplicationServices.Application.PreTranslateMessage -= eatAlt; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    private static List<ObjectId>? Fallback(Editor ed)
    {
        var r = ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n관으로 넣을 선 · 폴리선 고르기: " }, Lines);
        return r.Status == PromptStatus.OK ? r.Value.GetObjectIds().ToList() : null;
    }

    private static void Mark(Database db, IEnumerable<ObjectId> ids, bool on)
    {
        try
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            foreach (ObjectId id in ids)
                try { if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Entity e) { if (on) e.Highlight(); else e.Unhighlight(); } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            tr.Commit();
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>
    /// ★[JACK 1203 «선과 폴리선이 섞여 있으면 다 폴리선으로 자동 변환»] 고른 것에 선(LINE)과 폴리선이 함께 있으면 선을 폴리선으로 바꾼다
    /// (레이어 · 색 · 선 종류 · 확장 자료 · 객체 자료(OD)는 물려받고 옛 선은 지운다). 한 가지뿐이면 그대로.
    /// </summary>
    internal static List<ObjectId> Unify(Database db, List<ObjectId> ids, out int turned)
    {
        turned = 0;
        var lines = ids.Where(i => i.ObjectClass.DxfName == "LINE").ToList();
        if (lines.Count == 0 || lines.Count == ids.Count) return ids;
        var map = new Dictionary<ObjectId, ObjectId>();
        var od = new List<(ObjectId Old, ObjectId Neo, string Table, Dictionary<string, string> Vals)>();
        // ★[중간 점검 1209 W11] 옛 선을 먼저 지운 뒤 객체 자료(OD)를 옮겨, 못 옮기면(MapOd.Write 는 던지지 않고 0 을 돌려줘 catch 도 안 걸림) GIS 속성이 사라지고 관경 0 이 됐다
        //   → 폴리선만 먼저 만들고 · OD 를 쓴 뒤 · 쓴 것만 옛 선을 지운다(못 쓴 것은 새 폴리선을 지우고 옛 선을 그대로 둠)
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            foreach (ObjectId id in lines)
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not Line ln) continue;
                string table = ""; Dictionary<string, string> vals = new();
                try { table = MapOd.TableOf(id); if (table.Length > 0) vals = MapOd.Read(id); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                var pl = new Polyline();
                pl.AddVertexAt(0, new Point2d(ln.StartPoint.X, ln.StartPoint.Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(ln.EndPoint.X, ln.EndPoint.Y), 0, 0, 0);
                pl.Elevation = ln.StartPoint.Z;
                pl.SetPropertiesFrom(ln);
                ObjectId neo = ms.AppendEntity(pl);
                tr.AddNewlyCreatedDBObject(pl, true);
                try { using var xd = ln.XData; if (xd != null) pl.XData = xd; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                map[id] = neo;
                if (table.Length > 0 && vals.Count > 0) od.Add((id, neo, table, vals));
            }
            tr.Commit();
        }
        // 객체 자료(OD)는 표마다 한 번에 옮긴다 — 다 못 쓴 표의 선은 «못 옮김»
        var failed = new HashSet<ObjectId>();
        string why = "";
        foreach (var g in od.GroupBy(o => o.Table))
        {
            var rows = new List<(ObjectId, string[])>();
            int done = 0;
            try
            {
                var fields = g.SelectMany(o => o.Vals.Keys).Distinct().ToList();
                rows = g.Select(o => (o.Neo, fields.Select(f => o.Vals.TryGetValue(f, out string? v) ? v : "").ToArray())).ToList();
                (done, why) = MapOd.Write(db, g.Key, fields, rows);
            }
            catch (System.Exception ex) { why = ex.Message; }
            if (done < rows.Count || rows.Count == 0) foreach (var o in g) failed.Add(o.Old);
        }
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (var (old, neo) in map)
                try { if (tr.GetObject(failed.Contains(old) ? neo : old, OpenMode.ForWrite) is Entity e) e.Erase(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            tr.Commit();
        }
        foreach (var old in failed) map.Remove(old);
        turned = map.Count;
        if (failed.Count > 0)
        {
            string note = $"선 {failed.Count:N0}개는 객체 자료(OD)를 못 옮겨 폴리선으로 안 바꿈(원래 선 그대로) — {why}";
            PipeLog.Line("[도면에서 고르기] " + note);
            try { foreach (Document d in AcadApp.DocumentManager) if (d.Database.UnmanagedObject == db.UnmanagedObject) { d.Editor.WriteMessage("\n[DH 관로] " + note + "\n"); break; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        return ids.Select(i => map.TryGetValue(i, out ObjectId n) ? n : i).ToList();
    }

    private static bool IsLine(ObjectId id) => id.ObjectClass.DxfName is "LWPOLYLINE" or "LINE" or "POLYLINE";

    /// <summary>그 객체의 레이어에 있는 모형의 선 · 폴리선.</summary>
    internal static List<ObjectId> SameLayer(Database db, ObjectId seed)
    {
        var res = new List<ObjectId>();
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        ObjectId layer = ((Entity)tr.GetObject(seed, OpenMode.ForRead)).LayerId;
        var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        foreach (ObjectId id in ms)
            if (IsLine(id) && tr.GetObject(id, OpenMode.ForRead) is Entity e && e.LayerId == layer) res.Add(id);
        tr.Commit();
        return res;
    }

    /// <summary>
    /// 모형의 선 · 폴리선이 서로 이어진 모양 — «한 선의 끝점이 다른 선의 꼭짓점(끝점 포함)에 닿으면 이어진 것»(1 cm 안).
    /// 선의 중간(꼭짓점이 아닌 자리)에 닿기만 한 것은 이어진 것으로 안 본다. 한 번 만들고 고르는 동안 다시 쓴다.
    /// </summary>
    internal sealed class Graph
    {
        private const double Tol = 0.01;
        private readonly Dictionary<ObjectId, (List<(long, long)> Ends, List<(long, long)> Verts)> _of = new();
        private readonly Dictionary<(long, long), List<ObjectId>> _byEnd = new(), _byVert = new();

        internal Graph(Database db)
        {
            using var tr = db.TransactionManager.StartOpenCloseTransaction();
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!IsLine(id)) continue;
                var pts = new List<Point3d>();
                try
                {
                    switch (tr.GetObject(id, OpenMode.ForRead))
                    {
                        case Line ln: pts.Add(ln.StartPoint); pts.Add(ln.EndPoint); break;
                        case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) pts.Add(pl.GetPoint3dAt(i)); break;
                        case Polyline3d p3: foreach (ObjectId v in p3) if (tr.GetObject(v, OpenMode.ForRead) is PolylineVertex3d pv) pts.Add(pv.Position); break;
                        case Polyline2d p2: foreach (ObjectId v in p2) if (tr.GetObject(v, OpenMode.ForRead) is Vertex2d pv) pts.Add(p2.VertexPosition(pv)); break;
                    }
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                if (pts.Count < 2) continue;
                var verts = pts.Select(Key).Distinct().ToList();
                var ends = new List<(long, long)> { Key(pts[0]), Key(pts[^1]) };
                _of[id] = (ends, verts);
                foreach (var k in ends) Put(_byEnd, k, id);
                foreach (var k in verts) Put(_byVert, k, id);
            }
            tr.Commit();
        }

        private static (long, long) Key(Point3d p) => ((long)Math.Round(p.X / Tol), (long)Math.Round(p.Y / Tol));
        private static void Put(Dictionary<(long, long), List<ObjectId>> m, (long, long) k, ObjectId id) { if (!m.TryGetValue(k, out var l)) m[k] = l = new(); l.Add(id); }
        private static IEnumerable<ObjectId> Near(Dictionary<(long, long), List<ObjectId>> m, (long X, long Y) k)
        {
            for (long dx = -1; dx <= 1; dx++) for (long dy = -1; dy <= 1; dy++)
                if (m.TryGetValue((k.X + dx, k.Y + dy), out var l)) foreach (var id in l) yield return id;
        }

        /// <summary>seed 와 이어진 것 모두(seed 포함).</summary>
        internal List<ObjectId> Connected(ObjectId seed)
        {
            var seen = new HashSet<ObjectId> { seed };
            if (!_of.ContainsKey(seed)) return seen.ToList();
            var todo = new Queue<ObjectId>(); todo.Enqueue(seed);
            while (todo.Count > 0)
            {
                var (ends, verts) = _of[todo.Dequeue()];
                foreach (var k in ends) foreach (var n in Near(_byVert, k)) if (seen.Add(n)) todo.Enqueue(n);
                foreach (var k in verts) foreach (var n in Near(_byEnd, k)) if (seen.Add(n)) todo.Enqueue(n);
            }
            return seen.ToList();
        }
    }

    /// <summary>자리 찍기 + 커서 오른쪽 위의 두 줄 라벨(청록 카드 · 흰 글 — 부지정지 커서 라벨과 같은 꼴 · 60 % 크기).</summary>
    private sealed class LabelJig : DrawJig
    {
        private static TextStyle? _style;
        private readonly JigPromptPointOptions _opt;
        private readonly TextStyle _ts;
        private Vector3d _right = Vector3d.XAxis, _up = Vector3d.YAxis, _normal = Vector3d.ZAxis;
        private readonly double _dpi = Dpi();
        private bool _has;
        internal Point3d Point;
        internal double Px = 1;
        internal PromptStatus Last = PromptStatus.Cancel;

        internal LabelJig(Editor ed, string message)
        {
            _opt = new JigPromptPointOptions(message) { UserInputControls = UserInputControls.Accept3dCoordinates | UserInputControls.NullResponseAccepted };
            try { _opt.Cursor = CursorType.EntitySelect; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (_style == null)
            {
                _style = new TextStyle();
                try { _style.Font = new FontDescriptor("Malgun Gothic", true, false, 129, 34); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            _ts = _style;
            try
            {
                using var v = ed.GetCurrentView();
                var n = v.ViewDirection.GetNormal();
                var m = Matrix3d.Rotation(-v.ViewTwist, n, Point3d.Origin) * Matrix3d.PlaneToWorld(n);
                _right = Vector3d.XAxis.TransformBy(m).GetNormal(); _up = Vector3d.YAxis.TransformBy(m).GetNormal(); _normal = n;
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            Px = PixelSize();
        }

        private double PixelSize()
        {
            try
            {
                double vs = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"));
                var sc = (Point2d)AcadApp.GetSystemVariable("SCREENSIZE");
                if (vs > 0 && sc.Y > 1) return vs / sc.Y * _dpi;
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return 1.0;
        }

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            var r = prompts.AcquirePoint(_opt);
            Last = r.Status;
            if (r.Status != PromptStatus.OK) return SamplerStatus.Cancel;
            double px = PixelSize();
            bool zoomed = Math.Abs(px - Px) > 1e-9 * Math.Max(1.0, px);
            Px = px;
            if (_has && !zoomed && r.Value.IsEqualTo(Point)) return SamplerStatus.NoChange;
            Point = r.Value; _has = true;
            return SamplerStatus.OK;
        }

        private double Width(string s)
        {
            try { var e = _ts.ExtentsBox(s, true, true, null); if (e.MaxPoint.X > e.MinPoint.X) return e.MaxPoint.X - e.MinPoint.X; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return s.Length * _ts.TextSize * 0.8;
        }

        protected override bool WorldDraw(WorldDraw draw)
        {
            if (!_has) return true;
            try
            {
                double u = Px, h = TextPx * u;
                _ts.TextSize = h;
                Point3d P(double x, double y) => Point + _right * x + _up * y;
                double w = Math.Max(Width(Line1), Width(Line2));
                double x0 = OffPx * u, yB = UpPx * u, x1 = x0 + PadX * 2 * u + w, pitch = h * 1.75, yT = yB + PadY * 2 * u + pitch * 2, rad = RadPx * u;
                var tr = draw.SubEntityTraits;
                try { tr.Transparency = new Autodesk.AutoCAD.Colors.Transparency(255); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                tr.FillType = FillType.FillNever;
                // 바탕 = 화면 1 화소마다 가로선(지그의 면 채우기는 반투명으로 나온다 — 부지정지에서 잰 것) · 모서리는 둥글게
                tr.TrueColor = new Autodesk.AutoCAD.Colors.EntityColor(0x0A, 0x62, 0x69);
                double step = Math.Max(u / Math.Max(_dpi, 1.0), 1e-9) * 0.9;
                for (double y = yB; y <= yT + 1e-12; y += step)
                {
                    double dy = y < yB + rad ? yB + rad - y : y > yT - rad ? y - (yT - rad) : 0;
                    double inset = dy > 0 ? rad - Math.Sqrt(Math.Max(0, rad * rad - dy * dy)) : 0;
                    draw.Geometry.WorldLine(P(x0 + inset, y), P(x1 - inset, y));
                }
                tr.TrueColor = new Autodesk.AutoCAD.Colors.EntityColor(0x5F, 0xB3, 0xB8);
                var edge = new Point3dCollection { P(x0 + rad, yB), P(x1 - rad, yB), P(x1, yB + rad), P(x1, yT - rad), P(x1 - rad, yT), P(x0 + rad, yT), P(x0, yT - rad), P(x0, yB + rad), P(x0 + rad, yB) };
                draw.Geometry.Polyline(edge, _normal, IntPtr.Zero);
                tr.TrueColor = new Autodesk.AutoCAD.Colors.EntityColor(255, 255, 255);
                double xT = x0 + PadX * u;
                draw.Geometry.Text(P(xT, yB + PadY * u + pitch + h * 0.4), _normal, _right, Line1, true, _ts);
                draw.Geometry.Text(P(xT, yB + PadY * u + h * 0.4), _normal, _right, Line2, true, _ts);
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            return true;
        }
    }
}
