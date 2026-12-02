using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Geom;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «노선도에 터파기 예상 구역을 · 그냥 드론 에어로사이트처럼 3D로»] 3D 노선도.
/// 땅(원지반 띠 · 위성사진을 입힘) 위에 터파기가 실제 모양대로 파여 보이고(구간 색), 그 안에 관이 놓인다.
/// 왼쪽 끌기 = 돌리기 · 휠 단추/오른쪽 끌기 = 옮기기 · 휠 = 확대 · 두 번 누르기 = 전체 · 터파기를 누르면 그 구간을 고른다.
/// 웹 보기(WebView2)가 아니라 WPF 3D 로 그린다 — 딸린 파일이 없고 Civil 안의 다른 애드인과 부딪히지 않는다.
/// </summary>
internal sealed class Trench3DView : Grid
{
    private readonly Viewport3D _vp = new() { ClipToBounds = true };
    private readonly ModelVisual3D _scene = new();
    private readonly PerspectiveCamera _cam = new() { FieldOfView = 38, UpDirection = new Vector3D(0, 0, 1) };
    private readonly TextBlock _note = new() { Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xAE)), FontSize = 11.5, Margin = new Thickness(12, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly TextBlock _empty = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xD2, 0xD8)), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    private readonly Dictionary<GeometryModel3D, int> _spanOf = new();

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

    internal bool HasTrench => _slices.Any(s => s.Trench.Count >= 3);

    internal Trench3DView()
    {
        Background = new LinearGradientBrush(Color.FromRgb(0x1A, 0x26, 0x33), Color.FromRgb(0x0C, 0x10, 0x15), 90);
        ClipToBounds = true;
        _vp.Camera = _cam;
        _vp.Children.Add(_scene);
        Children.Add(_vp);
        Children.Add(_empty);
        Children.Add(_note);
        _note.Text = "왼쪽 끌기 = 돌리기   휠 단추 · 오른쪽 끌기 = 옮기기   휠 = 확대 · 축소   두 번 누르기 = 전체";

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
                // 옮기기: 화면의 오른쪽 · 위쪽이 땅 위에서 어느 방향인지 따져 목표점을 민다
                double yr = _yaw * Math.PI / 180, k = _dist * 0.0016;
                var rightV = new Vector3D(-Math.Sin(yr), Math.Cos(yr), 0);
                var fwd = new Vector3D(-Math.Cos(yr), -Math.Sin(yr), 0);
                // ★[JACK 1202 «휠 단추 이동 방향이 일반적이지 않아»] 잡은 땅이 마우스를 따라온다:
                //   오른쪽으로 끌면 그림이 오른쪽으로(= 보는 점은 왼쪽으로) · 아래로 끌면 그림이 아래로(= 보는 점은 앞쪽으로)
                //   비스듬히 볼수록 앞뒤는 화면에서 짧게 보이므로 그만큼 더 민다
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
        MouseWheel += (_, e) => { _dist = Math.Clamp(_dist * (e.Delta > 0 ? 0.85 : 1.18), 3, 50000); Aim(); };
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
        _dist = Math.Max(45, Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) * 1.5);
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

    private void Aim()
    {
        double yr = _yaw * Math.PI / 180, pr = _pitch * Math.PI / 180;
        var off = new Vector3D(Math.Cos(pr) * Math.Cos(yr), Math.Cos(pr) * Math.Sin(yr), Math.Sin(pr)) * _dist;
        _cam.Position = _target + off;
        _cam.LookDirection = -off;
        _cam.NearPlaneDistance = Math.Max(0.2, _dist / 400);
        _cam.FarPlaneDistance = Math.Max(2000, _dist * 30);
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

    private Point Uv(Point3D p)
    {
        if (_pic == null) return new Point(0, 0);
        double wx = p.X + _ox, wy = p.Y + _oy;
        double ax = _pic.TR.X - _pic.TL.X, ay = _pic.TR.Y - _pic.TL.Y, bx = _pic.BL.X - _pic.TL.X, by = _pic.BL.Y - _pic.TL.Y;
        double px = wx - _pic.TL.X, py = wy - _pic.TL.Y;
        return new Point((px * ax + py * ay) / Math.Max(1e-9, ax * ax + ay * ay), (px * bx + py * by) / Math.Max(1e-9, bx * bx + by * by));
    }

    private void Rebuild()
    {
        _spanOf.Clear();
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(0xB4, 0xB4, 0xB4)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0x78, 0x78, 0x78), new Vector3D(-0.4, -0.55, -0.75)));
        _scene.Content = group;
        _empty.Text = "";
        var use = _slices.Where(s => s.Ground.Count >= 2).ToList();
        if (use.Count < 2) { _empty.Text = _slices.Count == 0 ? "노선 없음" : "원지반 없음 → [원지반 가져오기]"; return; }
        _ox = use.Average(s => s.X); _oy = use.Average(s => s.Y);
        _oz = use.Average(s => Trench3D.ZAt(s.Ground, 0));

        // ---- 땅: 장과 장 사이를 띠로 잇는다(터파기 자리는 비운다 → 파인 것이 보인다)
        const int N = 8;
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
            // 질감 좌표(0~1)를 그대로 쓰게 한다
            var brush = new ImageBrush(_pic.Image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill, TileMode = TileMode.None };
            landMat = new DiffuseMaterial(brush);
        }
        else landMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5E, 0x6B, 0x58)));
        group.Children.Add(new GeometryModel3D(land, landMat) { BackMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x33, 0x2B))) });

        // ---- 터파기: 구간마다 한 덩이(색 = 구간 색 · 고른 구간은 밝게) + 위 끝의 테(멀리서도 구역이 보이게)
        var cuts = new Dictionary<int, MeshGeometry3D>();
        var rims = new Dictionary<int, MeshGeometry3D>();
        var pipe = new MeshGeometry3D();
        var steel = new MeshGeometry3D();
        const int M = 16, Sides = 10;
        for (int i = 0; i + 1 < use.Count; i++)
        {
            var s0 = use[i]; var s1 = use[i + 1];
            if (s1.Sta - s0.Sta < 1e-6) continue;
            if (s0.Trench.Count >= 3 && s1.Trench.Count >= 3 && s0.Span == s1.Span)
            {
                if (!cuts.TryGetValue(s0.Span, out var mesh)) { cuts[s0.Span] = mesh = new MeshGeometry3D(); rims[s0.Span] = new MeshGeometry3D(); }
                bool same = s0.Trench.Count == s1.Trench.Count;
                var a = same ? s0.Trench : Trench3D.Resample(s0.Trench, M);
                var b = same ? s1.Trench : Trench3D.Resample(s1.Trench, M);
                for (int k = 0; k + 1 < a.Count; k++)
                    Quad(mesh, L(s0, a[k].X, a[k].Y), L(s0, a[k + 1].X, a[k + 1].Y), L(s1, b[k + 1].X, b[k + 1].Y), L(s1, b[k].X, b[k].Y));
                // 위 끝의 테: 땅보다 조금 위에 좁은 띠
                const double w = 0.6, up = 0.08;
                foreach (bool left in new[] { true, false })
                {
                    P2 e0 = left ? s0.Trench[0] : s0.Trench[^1], e1 = left ? s1.Trench[0] : s1.Trench[^1];
                    double d = left ? -w : w;
                    Quad(rims[s0.Span], L(s0, e0.X, e0.Y + up), L(s0, e0.X + d, Trench3D.ZAt(s0.Ground, e0.X + d) + up), L(s1, e1.X + d, Trench3D.ZAt(s1.Ground, e1.X + d) + up), L(s1, e1.X, e1.Y + up));
                }
                // 흙막이: 벽 윗머리를 땅 위로 조금 올린 강재 띠
                if (s0.Shore && s1.Shore)
                    foreach (bool left in new[] { true, false })
                    {
                        P2 e0 = left ? s0.Trench[0] : s0.Trench[^1], e1 = left ? s1.Trench[0] : s1.Trench[^1];
                        double d = left ? -0.12 : 0.12;
                        Quad(steel, L(s0, e0.X, e0.Y - 0.3), L(s0, e0.X, e0.Y + 0.35), L(s1, e1.X, e1.Y + 0.35), L(s1, e1.X, e1.Y - 0.3));
                        Quad(steel, L(s0, e0.X, e0.Y + 0.35), L(s0, e0.X + d, e0.Y + 0.35), L(s1, e1.X + d, e1.Y + 0.35), L(s1, e1.X, e1.Y + 0.35));
                    }
            }
            if (s0.PipeR > 0.01 && s1.PipeR > 0.01)
                for (int k = 0; k < Sides; k++)
                {
                    double t0 = 2 * Math.PI * k / Sides, t1 = 2 * Math.PI * (k + 1) / Sides;
                    Point3D P(TrenchSlice s, double t) => L(s, s.PipeX + s.PipeR * Math.Cos(t), s.PipeZ + s.PipeR * Math.Sin(t));
                    Quad(pipe, P(s0, t0), P(s0, t1), P(s1, t1), P(s1, t0));
                }
        }
        foreach (var (span, mesh) in cuts)
        {
            var c = _colorOf(span);
            bool sel = span == _sel;
            var face = Color.FromRgb((byte)(c.R * 0.72), (byte)(c.G * 0.72), (byte)(c.B * 0.72));
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(face)));
            mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb((byte)(c.R * (sel ? 0.55 : 0.22)), (byte)(c.G * (sel ? 0.55 : 0.22)), (byte)(c.B * (sel ? 0.55 : 0.22))))));
            var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
            _spanOf[model] = span;
            group.Children.Add(model);
            var rimMat = new MaterialGroup();
            rimMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(c)));
            rimMat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb((byte)(c.R * (sel ? 0.45 : 0.25)), (byte)(c.G * (sel ? 0.45 : 0.25)), (byte)(c.B * (sel ? 0.45 : 0.25))))));
            var rim = new GeometryModel3D(rims[span], rimMat) { BackMaterial = rimMat };
            _spanOf[rim] = span;
            group.Children.Add(rim);
        }
        if (steel.Positions.Count > 0)
        {
            var sm = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x8C, 0x97, 0xA6)));
            group.Children.Add(new GeometryModel3D(steel, sm) { BackMaterial = sm });
        }
        if (pipe.Positions.Count > 0)
        {
            var pm = new MaterialGroup();
            pm.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xE4, 0xF2, 0xF6))));
            pm.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0x30, 0x48, 0x50))));
            group.Children.Add(new GeometryModel3D(pipe, pm) { BackMaterial = pm });
        }
        if (cuts.Count == 0) _empty.Text = "터파기 없음 — 종단을 먼저 만들면 여기에 터파기가 보임";
        Aim();
    }
}
