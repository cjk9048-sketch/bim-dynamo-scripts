using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «노선도에 터파기 예상 구역을 · 그냥 드론 에어로사이트처럼 3D로» → «에어로사이트 퀄리티 그대로 · 관도 3D로»] 3D 노선도.
/// 땅(원지반 띠 · 위성사진) 위에 터파기가 실제 모양대로 파여 보인다: 흙벽(흙 질감) · 모래 바닥 · 이음이 달린 관 ·
/// 흙막이 구간은 땅 위로 올라온 강재 판과 노란 버팀대 · 구간마다 «D300 · 토피 1.2 m» 이름표 · 위 끝의 테 = 구간 색.
/// 왼쪽 끌기 = 돌리기 · 휠 단추/오른쪽 끌기 = 옮기기 · 휠 = 확대 · 두 번 누르기 = 전체 · 터파기를 누르면 그 구간을 고른다.
/// 웹 보기(WebView2)가 아니라 WPF 3D 로 그린다 — 딸린 파일이 없고 Civil 안의 다른 애드인과 부딪히지 않는다.
/// </summary>
internal sealed class Trench3DView : Grid
{
    private readonly Viewport3D _vp = new() { ClipToBounds = true };
    private readonly ModelVisual3D _scene = new();
    private readonly PerspectiveCamera _cam = new() { FieldOfView = 38, UpDirection = new Vector3D(0, 0, 1) };
    private readonly Canvas _labels = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly TextBlock _note = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0xBE, 0xC6)), FontSize = 11.5, Margin = new Thickness(12, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly TextBlock _empty = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xD2, 0xD8)), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    private readonly Dictionary<GeometryModel3D, int> _spanOf = new();
    private readonly List<(Point3D At, FrameworkElement Chip)> _tags = new();

    private List<TrenchSlice> _slices = new();
    private Func<int, Color> _colorOf = _ => Colors.Gray;
    private PipeSat.Backdrop? _pic;
    private int _sel = -2;
    private double _ox, _oy, _oz;                       // 그림의 원점(큰 좌표를 그대로 쓰면 떨린다)
    private Point3D _target;
    private double _dist = 200, _yaw = -62, _pitch = 36;
    private Point _down, _last;
    private bool _moved;
    private MouseButton? _btn;

    /// <summary>터파기를 눌렀다(구간 번호 · 전체 구간 기본 = −1).</summary>
    internal event Action<int>? Picked;

    internal Trench3DView()
    {
        Background = new LinearGradientBrush(Color.FromRgb(0x2A, 0x3B, 0x4C), Color.FromRgb(0x0E, 0x13, 0x19), 90);
        ClipToBounds = true;
        _vp.Camera = _cam;
        _vp.Children.Add(_scene);
        Children.Add(_vp);
        Children.Add(_labels);
        Children.Add(_empty);
        Children.Add(_note);
        _note.Text = "왼쪽 끌기 = 돌리기   휠 단추 · 오른쪽 끌기 = 옮기기   휠 = 확대 · 축소   두 번 누르기 = 전체";
        SizeChanged += (_, _) => PlaceTags();

        MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2) { Fit(); return; }
            _btn = e.ChangedButton; _down = _last = e.GetPosition(this); _moved = false;
            CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (_btn == null) return;
            var p = e.GetPosition(this);
            double dx = p.X - _last.X, dy = p.Y - _last.Y;
            _last = p;
            if (Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) > 3) _moved = true;
            if (!_moved) return;
            if (_btn == MouseButton.Left)
            {
                _yaw -= dx * 0.35;
                _pitch = Math.Clamp(_pitch + dy * 0.3, 6, 89);
            }
            else
            {
                // ★[JACK 1202 «휠 단추 이동 방향이 일반적이지 않아»] 잡은 땅이 마우스를 따라온다:
                //   오른쪽으로 끌면 그림이 오른쪽으로(= 보는 점은 왼쪽으로) · 아래로 끌면 그림이 아래로(= 보는 점은 앞쪽으로)
                //   비스듬히 볼수록 앞뒤는 화면에서 짧게 보이므로 그만큼 더 민다
                double yr = _yaw * Math.PI / 180, k = _dist * 0.0016;
                var rightV = new Vector3D(-Math.Sin(yr), Math.Cos(yr), 0);
                var fwd = new Vector3D(-Math.Cos(yr), -Math.Sin(yr), 0);
                double tilt = Math.Max(0.3, Math.Sin(_pitch * Math.PI / 180));
                _target += rightV * (-dx * k) + fwd * (dy * k / tilt);
            }
            Aim();
        };
        MouseUp += (_, e) =>
        {
            if (_btn == null) return;
            bool click = !_moved && _btn == MouseButton.Left;
            _btn = null;
            ReleaseMouseCapture();
            if (click) Pick(e.GetPosition(_vp));
        };
        MouseWheel += (_, e) => { _dist = Math.Clamp(_dist * (e.Delta > 0 ? 0.85 : 1.18), 2, 50000); Aim(); };
    }

    /// <summary>자료를 넣고 다시 그린다. keepView = 보는 자리를 그대로 둔다(같은 노선을 고쳤을 때).</summary>
    internal void Set(List<TrenchSlice> slices, Func<int, Color> colorOf, bool keepView)
    {
        bool first = _slices.Count == 0;
        _slices = slices;
        _colorOf = colorOf;
        Rebuild();
        if (!keepView || first) Fit();
    }

    internal void SetBackdrop(PipeSat.Backdrop? pic) { _pic = pic; Rebuild(); }

    /// <summary>구간을 고른다 — 그 구간으로 다가가고 밝게 보인다(−2 = 고른 것 없음).</summary>
    internal void Select(int index, bool fly = true)
    {
        if (_sel == index) return;
        _sel = index;
        Rebuild();
        if (!fly || index < 0) return;
        var mine = _slices.Where(s => s.Span == index).ToList();
        if (mine.Count == 0) return;
        var a = mine[0]; var b = mine[^1];
        double z = mine.Where(s => s.Ground.Count > 0).Select(s => Trench3D.ZAt(s.Ground, 0)).DefaultIfEmpty(_oz).Average();
        _target = new Point3D((a.X + b.X) / 2 - _ox, (a.Y + b.Y) / 2 - _oy, z - _oz);
        // 구간을 따라 비스듬히 내려다본다(터파기 안의 관 · 버팀대가 보이게) — 구간 시작 쪽 뒤에서 조금 옆으로
        _dist = Math.Clamp(Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) * 0.7, 16, 400);
        _yaw = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI + 180 + 16;
        _pitch = 34;
        Aim();
    }

    /// <summary>전체가 보이게.</summary>
    internal void Fit()
    {
        if (_slices.Count == 0) return;
        double x0 = _slices.Min(s => s.X), x1 = _slices.Max(s => s.X), y0 = _slices.Min(s => s.Y), y1 = _slices.Max(s => s.Y);
        _target = new Point3D((x0 + x1) / 2 - _ox, (y0 + y1) / 2 - _oy, 0);
        _dist = Math.Max(60, Math.Sqrt(Math.Pow(x1 - x0, 2) + Math.Pow(y1 - y0, 2)) * 1.6);
        _pitch = 40;
        // 노선의 긴 방향이 화면 가로로 오게 옆에서 본다
        double dir = Math.Atan2(_slices[^1].Y - _slices[0].Y, _slices[^1].X - _slices[0].X) * 180 / Math.PI;
        _yaw = dir - 90;
        Aim();
    }

    /// <summary>화면 밖 그리기 · 시험용 — 보는 자리를 직접 정한다.</summary>
    internal void Look(double dist, double yawAdd, double pitch) { _dist = dist; _yaw += yawAdd; _pitch = pitch; Aim(); }

    private void Aim()
    {
        double yr = _yaw * Math.PI / 180, pr = _pitch * Math.PI / 180;
        var off = new Vector3D(Math.Cos(pr) * Math.Cos(yr), Math.Cos(pr) * Math.Sin(yr), Math.Sin(pr)) * _dist;
        _cam.Position = _target + off;
        _cam.LookDirection = -off;
        _cam.NearPlaneDistance = Math.Max(0.15, _dist / 400);
        _cam.FarPlaneDistance = Math.Max(2000, _dist * 30);
        PlaceTags();
    }

    private void Pick(Point at)
    {
        int hit = int.MinValue;
        VisualTreeHelper.HitTest(_vp, null, r =>
        {
            if (r is RayMeshGeometry3DHitTestResult m && m.ModelHit is GeometryModel3D g && _spanOf.TryGetValue(g, out int span)) { hit = span; return HitTestResultBehavior.Stop; }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(at));
        if (hit != int.MinValue) Picked?.Invoke(hit);
    }

    /// <summary>이름표를 3D 자리에 맞춰 화면에 놓는다(카메라 뒤 · 화면 밖 · 서로 겹치는 것은 감춘다).</summary>
    private void PlaceTags()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        var look = _cam.LookDirection; look.Normalize();
        var right = Vector3D.CrossProduct(look, _cam.UpDirection); right.Normalize();
        var up = Vector3D.CrossProduct(right, look);
        double t = Math.Tan(_cam.FieldOfView * Math.PI / 360);
        var used = new List<Rect>();
        foreach (var (at, chip) in _tags)
        {
            var rel = at - _cam.Position;
            double depth = Vector3D.DotProduct(rel, look);
            chip.Visibility = Visibility.Collapsed;
            if (depth <= _cam.NearPlaneDistance * 2) continue;
            double sx = w / 2 + Vector3D.DotProduct(rel, right) / (depth * t) * w / 2, sy = h / 2 - Vector3D.DotProduct(rel, up) / (depth * t) * w / 2;
            chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var box = new Rect(sx - chip.DesiredSize.Width / 2, sy - chip.DesiredSize.Height - 4, chip.DesiredSize.Width, chip.DesiredSize.Height);
            if (box.Right < 0 || box.Left > w || box.Bottom < 0 || box.Top > h - 26 || used.Any(u => u.IntersectsWith(box))) continue;
            used.Add(box);
            Canvas.SetLeft(chip, box.X); Canvas.SetTop(chip, box.Y);
            chip.Visibility = Visibility.Visible;
        }
    }

    // ---------------------------------------------------------------- 질감(그려서 만든다 — 딸린 그림 파일 없음)
    private static ImageBrush? _soil, _sand, _steel;

    private static ImageBrush Tile(Action<DrawingContext, Random> paint, int seed)
    {
        const int S = 256;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) paint(dc, new Random(seed));
        var bmp = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        var b = new ImageBrush(bmp) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill };
        b.Freeze();
        return b;
    }

    /// <summary>흙벽: 갈색 바탕 + 비스듬한 결(파낸 자국) + 잔 알갱이.</summary>
    private static ImageBrush Soil => _soil ??= Tile((dc, rnd) =>
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x8E, 0x5C, 0x34), Color.FromRgb(0x74, 0x47, 0x24), 90), null, new Rect(0, 0, 256, 256));
        // 결은 성기고 옅게(촘촘하고 진하면 멀리서 물결 무늬가 진다)
        var dark = new Pen(new SolidColorBrush(Color.FromArgb(0x4C, 0x4A, 0x2A, 0x12)), 3.0);
        var lite = new Pen(new SolidColorBrush(Color.FromArgb(0x26, 0xC0, 0x8A, 0x55)), 1.6);
        for (int k = -256; k < 512; k += 32)
        {
            dc.DrawLine(dark, new Point(k, 0), new Point(k + 256, 256));
            dc.DrawLine(lite, new Point(k + 5, 0), new Point(k + 5 + 256, 256));
        }
        for (int i = 0; i < 420; i++)
        {
            double x = rnd.NextDouble() * 256, y = rnd.NextDouble() * 256, r = 0.6 + rnd.NextDouble() * 1.6;
            byte a = (byte)(40 + rnd.Next(70));
            dc.DrawEllipse(new SolidColorBrush(rnd.Next(2) == 0 ? Color.FromArgb(a, 0x3C, 0x22, 0x10) : Color.FromArgb(a, 0xC8, 0x98, 0x64)), null, new Point(x, y), r, r);
        }
    }, 11);

    /// <summary>모래 바닥(관 기초).</summary>
    private static ImageBrush Sand => _sand ??= Tile((dc, rnd) =>
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xCF, 0xAE, 0x74)), null, new Rect(0, 0, 256, 256));
        for (int i = 0; i < 900; i++)
        {
            double x = rnd.NextDouble() * 256, y = rnd.NextDouble() * 256, r = 0.5 + rnd.NextDouble() * 1.1;
            byte a = (byte)(50 + rnd.Next(80));
            dc.DrawEllipse(new SolidColorBrush(rnd.Next(2) == 0 ? Color.FromArgb(a, 0x8A, 0x6A, 0x38) : Color.FromArgb(a, 0xF2, 0xDE, 0xB0)), null, new Point(x, y), r, r);
        }
    }, 23);

    /// <summary>강재 판(흙막이): 밝은 회색 + 세로 이음 + 옅은 가로 골.</summary>
    private static ImageBrush Steel => _steel ??= Tile((dc, rnd) =>
    {
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xB9, 0xC1, 0xC9), Color.FromRgb(0x9C, 0xA6, 0xB0), 0), null, new Rect(0, 0, 256, 256));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x6A, 0x74, 0x7E)), null, new Rect(0, 0, 5, 256));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x90, 0xE4, 0xEA, 0xF0)), null, new Rect(5, 0, 3, 256));
        var rib = new Pen(new SolidColorBrush(Color.FromArgb(0x38, 0x50, 0x5A, 0x64)), 1.5);
        for (int y = 32; y < 256; y += 64) dc.DrawLine(rib, new Point(0, y), new Point(256, y));
    }, 31);

    // ---------------------------------------------------------------- 그림 만들기
    private Point3D L(TrenchSlice s, double off, double z) => new(s.X + s.Rx * off - _ox, s.Y + s.Ry * off - _oy, z - _oz);

    private static void Quad(MeshGeometry3D m, Point3D a, Point3D b, Point3D c, Point3D d, Point? ta = null, Point? tb = null, Point? tc = null, Point? td = null)
    {
        int i = m.Positions.Count;
        m.Positions.Add(a); m.Positions.Add(b); m.Positions.Add(c); m.Positions.Add(d);
        if (ta.HasValue) { m.TextureCoordinates.Add(ta.Value); m.TextureCoordinates.Add(tb!.Value); m.TextureCoordinates.Add(tc!.Value); m.TextureCoordinates.Add(td!.Value); }
        m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 1); m.TriangleIndices.Add(i + 2);
        m.TriangleIndices.Add(i); m.TriangleIndices.Add(i + 2); m.TriangleIndices.Add(i + 3);
    }

    /// <summary>둥근 관 한 토막(매끈하게 보이게 둘레 방향의 법선을 준다).</summary>
    private static void Tube(MeshGeometry3D m, Point3D a, Point3D b, double r, int sides = 20, bool caps = false)
    {
        var d = b - a;
        if (d.Length < 1e-6) return;
        d.Normalize();
        var u = Vector3D.CrossProduct(d, Math.Abs(d.Z) > 0.95 ? new Vector3D(1, 0, 0) : new Vector3D(0, 0, 1)); u.Normalize();
        var v = Vector3D.CrossProduct(u, d);
        int i0 = m.Positions.Count;
        for (int k = 0; k <= sides; k++)
        {
            double t = 2 * Math.PI * k / sides;
            var n = u * Math.Cos(t) + v * Math.Sin(t);
            m.Positions.Add(a + n * r); m.Normals.Add(n);
            m.Positions.Add(b + n * r); m.Normals.Add(n);
        }
        for (int k = 0; k < sides; k++)
        {
            int p = i0 + k * 2;
            m.TriangleIndices.Add(p); m.TriangleIndices.Add(p + 2); m.TriangleIndices.Add(p + 1);
            m.TriangleIndices.Add(p + 1); m.TriangleIndices.Add(p + 2); m.TriangleIndices.Add(p + 3);
        }
        if (!caps) return;
        foreach (var (c, nrm) in new[] { (a, -d), (b, d) })
        {
            int ci = m.Positions.Count;
            m.Positions.Add(c); m.Normals.Add(nrm);
            for (int k = 0; k <= sides; k++) { double t = 2 * Math.PI * k / sides; m.Positions.Add(c + (u * Math.Cos(t) + v * Math.Sin(t)) * r); m.Normals.Add(nrm); }
            for (int k = 0; k < sides; k++) { m.TriangleIndices.Add(ci); m.TriangleIndices.Add(ci + 1 + k); m.TriangleIndices.Add(ci + 2 + k); }
        }
    }

    /// <summary>네모 막대(버팀대): a → b 를 축으로, 옆 반폭 hs(side 방향) · 위아래 반폭 hz.</summary>
    private static void Bar(MeshGeometry3D m, Point3D a, Point3D b, Vector3D side, double hs, double hz)
    {
        side.Normalize();
        var s = side * hs; var z = new Vector3D(0, 0, hz);
        Point3D a0 = a - s - z, a1 = a + s - z, a2 = a + s + z, a3 = a - s + z, b0 = b - s - z, b1 = b + s - z, b2 = b + s + z, b3 = b - s + z;
        Quad(m, a0, a1, b1, b0); Quad(m, a1, a2, b2, b1); Quad(m, a2, a3, b3, b2); Quad(m, a3, a0, b0, b3);
        Quad(m, a0, a3, a2, a1); Quad(m, b0, b1, b2, b3);
    }

    private Point Uv(Point3D p)
    {
        if (_pic == null) return new Point(0, 0);
        double wx = p.X + _ox, wy = p.Y + _oy;
        double ax = _pic.TR.X - _pic.TL.X, ay = _pic.TR.Y - _pic.TL.Y, bx = _pic.BL.X - _pic.TL.X, by = _pic.BL.Y - _pic.TL.Y;
        double px = wx - _pic.TL.X, py = wy - _pic.TL.Y;
        return new Point((px * ax + py * ay) / Math.Max(1e-9, ax * ax + ay * ay), (px * bx + py * by) / Math.Max(1e-9, bx * bx + by * by));
    }

    private sealed class SpanMesh
    {
        public MeshGeometry3D Soil = new(), Sand = new(), Steel = new(), Rim = new(), Strut = new();
    }

    private static Material Lit(Brush b, Color? glow = null, double shine = 0)
    {
        var g = new MaterialGroup();
        g.Children.Add(new DiffuseMaterial(b));
        if (shine > 0) g.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xAE)), shine));
        if (glow.HasValue) g.Children.Add(new EmissiveMaterial(new SolidColorBrush(glow.Value)));
        return g;
    }

    private void Rebuild()
    {
        _spanOf.Clear();
        _tags.Clear();
        _labels.Children.Clear();
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(0x8E, 0x8E, 0x8E)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0xA8, 0xA4, 0x9C), new Vector3D(-0.35, -0.5, -0.8)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0x3C, 0x44, 0x50), new Vector3D(0.6, 0.45, -0.35)));
        _scene.Content = group;
        _empty.Text = "";
        var use = _slices.Where(s => s.Ground.Count >= 2).ToList();
        if (use.Count < 2) { _empty.Text = _slices.Count == 0 ? "노선 없음" : "원지반 없음 → [원지반 가져오기]"; return; }
        _ox = use.Average(s => s.X); _oy = use.Average(s => s.Y);
        _oz = use.Average(s => Trench3D.ZAt(s.Ground, 0));

        // ---- 땅: 장과 장 사이를 띠로 잇는다(터파기 자리는 비운다 → 파인 것이 보인다)
        const int N = 10;
        var land = new MeshGeometry3D();
        (double[] X, double[] Z) Side(TrenchSlice s, bool left)
        {
            double g0 = s.Ground[0].X, g1 = s.Ground[^1].X;
            bool cut = s.Trench.Count >= 3;
            double a = left ? g0 : (cut ? Math.Min(g1, s.Trench[^1].X) : 0), b = left ? (cut ? Math.Max(g0, s.Trench[0].X) : 0) : g1;
            var xs = new double[N + 1]; var zs = new double[N + 1];
            for (int k = 0; k <= N; k++) { xs[k] = a + (b - a) * k / N; zs[k] = Trench3D.ZAt(s.Ground, xs[k]); }
            return (xs, zs);
        }
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var s0 = use[i]; var s1 = use[i + 1];
            if (s1.Sta - s0.Sta < 1e-6) continue;
            foreach (bool left in new[] { true, false })
            {
                var (xa, za) = Side(s0, left); var (xb, zb) = Side(s1, left);
                for (int k = 0; k < N; k++)
                {
                    Point3D p0 = L(s0, xa[k], za[k]), p1 = L(s0, xa[k + 1], za[k + 1]), p2 = L(s1, xb[k + 1], zb[k + 1]), p3 = L(s1, xb[k], zb[k]);
                    Quad(land, p0, p1, p2, p3, Uv(p0), Uv(p1), Uv(p2), Uv(p3));
                }
            }
        }
        Material landMat;
        if (_pic != null)
        {
            // 위성사진은 빛을 안 먹인다(면마다 밝기가 달라 얼룩지지 않게) — 사진 그대로
            var brush = new ImageBrush(_pic.Image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill, TileMode = TileMode.None };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            var g = new MaterialGroup();
            g.Children.Add(new DiffuseMaterial(Brushes.Black));
            g.Children.Add(new EmissiveMaterial(brush));
            landMat = g;
        }
        else landMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x7C, 0x86, 0x74)));
        group.Children.Add(new GeometryModel3D(land, landMat) { BackMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x33, 0x2B))) });

        // ---- 터파기 · 흙막이 · 관
        var spans = new Dictionary<int, SpanMesh>();
        var pipe = new MeshGeometry3D();
        var collar = new MeshGeometry3D();
        const int M = 16;
        const double PanelUp = 0.9, PanelT = 0.10, StrutEvery = 3.0, JointEvery = 6.0;
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var s0 = use[i]; var s1 = use[i + 1];
            if (s1.Sta - s0.Sta < 1e-6) continue;
            if (s0.Trench.Count >= 3 && s1.Trench.Count >= 3 && s0.Span == s1.Span)
            {
                if (!spans.TryGetValue(s0.Span, out var sm)) spans[s0.Span] = sm = new SpanMesh();
                bool same = s0.Trench.Count == s1.Trench.Count;
                var a = same ? s0.Trench : Trench3D.Resample(s0.Trench, M);
                var b = same ? s1.Trench : Trench3D.Resample(s1.Trench, M);
                double lowA = a.Min(q => q.Y), lowB = b.Min(q => q.Y), topA = a.Max(q => q.Y), topB = b.Max(q => q.Y);
                bool shore = s0.Shore && s1.Shore;
                for (int k = 0; k + 1 < a.Count; k++)
                {
                    bool floor = Math.Max(a[k].Y, a[k + 1].Y) - lowA < 0.03 && Math.Max(b[k].Y, b[k + 1].Y) - lowB < 0.03;
                    Point3D p0 = L(s0, a[k].X, a[k].Y), p1 = L(s0, a[k + 1].X, a[k + 1].Y), p2 = L(s1, b[k + 1].X, b[k + 1].Y), p3 = L(s1, b[k].X, b[k].Y);
                    if (floor)
                        Quad(sm.Sand, p0, p1, p2, p3, new Point(s0.Sta / 1.5, a[k].X / 1.5), new Point(s0.Sta / 1.5, a[k + 1].X / 1.5), new Point(s1.Sta / 1.5, b[k + 1].X / 1.5), new Point(s1.Sta / 1.5, b[k].X / 1.5));
                    else
                    {
                        // 벽: 흙(Open Cut) 또는 강재 판(흙막이) — 가로 = 측점 · 세로 = 깊이로 질감을 편다
                        double t = shore ? 2.0 : 3.0;
                        Quad(shore ? sm.Steel : sm.Soil, p0, p1, p2, p3,
                            new Point(s0.Sta / t, (topA - a[k].Y) / t), new Point(s0.Sta / t, (topA - a[k + 1].Y) / t), new Point(s1.Sta / t, (topB - b[k + 1].Y) / t), new Point(s1.Sta / t, (topB - b[k].Y) / t));
                    }
                }
                foreach (bool left in new[] { true, false })
                {
                    P2 e0 = left ? s0.Trench[0] : s0.Trench[^1], e1 = left ? s1.Trench[0] : s1.Trench[^1];
                    double d = left ? -1 : 1;
                    // 위 끝의 테 = 구간 색(멀리서도 어느 구간인지 보이게)
                    const double w = 0.14, up = 0.04;
                    double off = shore ? PanelT + 0.02 : 0;
                    Quad(sm.Rim, L(s0, e0.X + d * off, Trench3D.ZAt(s0.Ground, e0.X) + up), L(s0, e0.X + d * (off + w), Trench3D.ZAt(s0.Ground, e0.X + d * (off + w)) + up),
                        L(s1, e1.X + d * (off + w), Trench3D.ZAt(s1.Ground, e1.X + d * (off + w)) + up), L(s1, e1.X + d * off, Trench3D.ZAt(s1.Ground, e1.X) + up));
                    if (!shore) continue;
                    // 흙막이 판: 땅 위로 올라온 부분(안쪽 면 · 바깥 면 · 윗면)
                    double u0 = s0.Sta / 2.0, u1 = s1.Sta / 2.0, v0 = 0, v1 = PanelUp / 2.0;
                    Point3D i0 = L(s0, e0.X, e0.Y), i1 = L(s1, e1.X, e1.Y), i0t = L(s0, e0.X, e0.Y + PanelUp), i1t = L(s1, e1.X, e1.Y + PanelUp);
                    Point3D o0 = L(s0, e0.X + d * PanelT, e0.Y - 0.05), o1 = L(s1, e1.X + d * PanelT, e1.Y - 0.05), o0t = L(s0, e0.X + d * PanelT, e0.Y + PanelUp), o1t = L(s1, e1.X + d * PanelT, e1.Y + PanelUp);
                    Quad(sm.Steel, i0, i0t, i1t, i1, new Point(u0, v1), new Point(u0, v0), new Point(u1, v0), new Point(u1, v1));
                    Quad(sm.Steel, o0, o0t, o1t, o1, new Point(u0, v1), new Point(u0, v0), new Point(u1, v0), new Point(u1, v1));
                    Quad(sm.Steel, i0t, o0t, o1t, i1t, new Point(u0, 0.02), new Point(u0, 0.06), new Point(u1, 0.06), new Point(u1, 0.02));
                }
                if (shore)
                {
                    // 버팀대: 3 m 마다 노란 막대(양 끝에 받침판)
                    for (double st = Math.Ceiling((s0.Sta + 1e-6) / StrutEvery) * StrutEvery; st < s1.Sta - 1e-6; st += StrutEvery)
                    {
                        double t = (st - s0.Sta) / (s1.Sta - s0.Sta);
                        double xl = s0.Trench[0].X + (s1.Trench[0].X - s0.Trench[0].X) * t, xr = s0.Trench[^1].X + (s1.Trench[^1].X - s0.Trench[^1].X) * t;
                        double zt0 = Math.Min(s0.Trench[0].Y, s0.Trench[^1].Y), zt1 = Math.Min(s1.Trench[0].Y, s1.Trench[^1].Y);
                        double zt = zt0 + (zt1 - zt0) * t, low = lowA + (lowB - lowA) * t, depth = zt - low;
                        var mid = new TrenchSlice { X = s0.X + (s1.X - s0.X) * t, Y = s0.Y + (s1.Y - s0.Y) * t, Rx = s0.Rx, Ry = s0.Ry };
                        var along = new Vector3D(-s0.Ry, s0.Rx, 0);
                        foreach (double zz in depth > 2.6 ? new[] { zt - 0.45, zt - depth * 0.55 } : new[] { zt - 0.45 })
                        {
                            Bar(sm.Strut, L(mid, xl + 0.06, zz), L(mid, xr - 0.06, zz), along, 0.07, 0.07);
                            Bar(sm.Strut, L(mid, xl, zz), L(mid, xl + 0.06, zz), along, 0.16, 0.16);
                            Bar(sm.Strut, L(mid, xr - 0.06, zz), L(mid, xr, zz), along, 0.16, 0.16);
                        }
                    }
                }
            }
            if (s0.PipeR > 0.01 && s1.PipeR > 0.01)
            {
                Point3D c0 = L(s0, s0.PipeX, s0.PipeZ), c1 = L(s1, s1.PipeX, s1.PipeZ);
                Tube(pipe, c0, c1, s0.PipeR);
                // 이음(소켓): 6 m 마다 조금 굵은 고리
                var dir = c1 - c0;
                double len = dir.Length;
                if (len > 0.5)
                {
                    dir.Normalize();
                    for (double st = Math.Ceiling((s0.Sta + 1e-6) / JointEvery) * JointEvery; st < s1.Sta - 1e-6; st += JointEvery)
                    {
                        var c = c0 + dir * (len * (st - s0.Sta) / (s1.Sta - s0.Sta));
                        Tube(collar, c - dir * 0.16, c + dir * 0.16, s0.PipeR * 1.2 + 0.012, 20, caps: true);
                    }
                }
            }
        }
        foreach (var (span, sm) in spans)
        {
            var c = _colorOf(span);
            bool sel = span == _sel;
            Color Glow(double k) => Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
            void Add(MeshGeometry3D mesh, Material mat)
            {
                if (mesh.Positions.Count == 0) return;
                var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
                _spanOf[model] = span;
                group.Children.Add(model);
            }
            // 고른 구간은 테만 밝게 한다(벽 질감에 색을 섞으면 탁해진다)
            Add(sm.Soil, Lit(Soil));
            Add(sm.Sand, Lit(Sand));
            Add(sm.Steel, Lit(Steel, null, 24));
            Add(sm.Strut, Lit(new SolidColorBrush(Color.FromRgb(0xE8, 0xB0, 0x1E)), Color.FromRgb(0x30, 0x22, 0x00), 30));
            Add(sm.Rim, Lit(new SolidColorBrush(c), sel ? Glow(0.3) : null));
        }
        if (pipe.Positions.Count > 0) group.Children.Add(new GeometryModel3D(pipe, Lit(new SolidColorBrush(Color.FromRgb(0x3E, 0x45, 0x4C)), null, 28)));
        if (collar.Positions.Count > 0) group.Children.Add(new GeometryModel3D(collar, Lit(new SolidColorBrush(Color.FromRgb(0x2C, 0x31, 0x37)), null, 36)));

        // ---- 이름표: 구간마다(이어진 토막마다) 가운데 위에 «D300 · 토피 1.2 m»
        for (int i = 0; i < use.Count;)
        {
            int j = i;
            while (j + 1 < use.Count && use[j + 1].Span == use[i].Span) j++;
            var run = use.Skip(i).Take(j - i + 1).Where(s => s.PipeR > 0.01 && s.Trench.Count >= 3).ToList();
            if (run.Count > 0)
            {
                var m = run[run.Count / 2];
                var color = _colorOf(m.Span);
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
                row.Children.Add(new TextBlock { Text = $"D{m.Dn} · 토피 {m.Cover.ToString("0.0", CultureInfo.InvariantCulture)} m", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = PipeUi.Font, VerticalAlignment = VerticalAlignment.Center });
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x16, 0x1A, 0x1F)), BorderBrush = new SolidColorBrush(m.Span == _sel ? color : Color.FromArgb(0x80, 0x5A, 0x64, 0x6E)), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 3, 10, 4), Child = row, Visibility = Visibility.Collapsed,
                };
                _labels.Children.Add(chip);
                _tags.Add((L(m, m.PipeX, Trench3D.ZAt(m.Ground, m.PipeX) + (m.Shore ? 1.2 : 0.5)), chip));
            }
            i = j + 1;
        }
        if (spans.Count == 0) _empty.Text = "터파기 없음 — 종단을 먼저 만들면 여기에 터파기가 보임";
        Aim();
    }
}
