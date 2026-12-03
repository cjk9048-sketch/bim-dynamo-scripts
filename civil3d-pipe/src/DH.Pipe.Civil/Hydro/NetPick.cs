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
    private const double TextPx = 9, OffPx = 18, UpPx = 20, PadX = 7, PadY = 5, GapPx = 3, RadPx = 3;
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
        try
        {
            while (true)
            {
                var jig = new LabelJig(ed, $"\n관으로 넣을 선 고르기(Ctrl = 연결된 것 모두 · Alt = 같은 레이어 모두 · Enter = 끝) — {picked.Count:N0}개: ");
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
                if (ctrl || alt) ed.WriteMessage($"\n{(ctrl ? "연결된 것" : "같은 레이어")} {ids.Count:N0}개");
            }
        }
        finally { Mark(db, picked, false); }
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
                try { if (!id.IsErased && tr.GetObject(id, OpenMode.ForRead) is Entity e) { if (on) e.Highlight(); else e.Unhighlight(); } } catch { }
            tr.Commit();
        }
        catch { }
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
                catch { }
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
            try { _opt.Cursor = CursorType.EntitySelect; } catch { }
            if (_style == null)
            {
                _style = new TextStyle();
                try { _style.Font = new FontDescriptor("Malgun Gothic", true, false, 129, 34); } catch { }
            }
            _ts = _style;
            try
            {
                using var v = ed.GetCurrentView();
                var n = v.ViewDirection.GetNormal();
                var m = Matrix3d.Rotation(-v.ViewTwist, n, Point3d.Origin) * Matrix3d.PlaneToWorld(n);
                _right = Vector3d.XAxis.TransformBy(m).GetNormal(); _up = Vector3d.YAxis.TransformBy(m).GetNormal(); _normal = n;
            }
            catch { }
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
            catch { }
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
            try { var e = _ts.ExtentsBox(s, true, true, null); if (e.MaxPoint.X > e.MinPoint.X) return e.MaxPoint.X - e.MinPoint.X; } catch { }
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
                double x0 = OffPx * u, yB = UpPx * u, x1 = x0 + PadX * 2 * u + w, yT = yB + PadY * 2 * u + h * 2 + GapPx * u, rad = RadPx * u;
                var tr = draw.SubEntityTraits;
                try { tr.Transparency = new Autodesk.AutoCAD.Colors.Transparency(255); } catch { }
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
                draw.Geometry.Text(P(xT, yB + PadY * u + h + GapPx * u + h * 0.12), _normal, _right, Line1, true, _ts);
                draw.Geometry.Text(P(xT, yB + PadY * u + h * 0.12), _normal, _right, Line2, true, _ts);
            }
            catch { }
            return true;
        }
    }
}
