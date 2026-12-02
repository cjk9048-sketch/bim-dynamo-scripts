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

    /// <summary>이름표를 켜고 끈다.</summary>
    internal void ShowLabels(bool on) => _labels.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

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

    // ---------------------------------------------------------------- 재질(에어로사이트의 셰이더 식을 그대로 옮겨 질감으로 굽는다)
    //   에어로사이트(map3d.js TFS)는 터파기 벽 · 바닥 · 강재 · 나무를 그림 파일이 아니라 잡음 식으로 그린다.
    //   WPF 3D 에는 사용자 셰이더가 없으므로, 같은 식을 3.2 m 짜리 이어 붙는 질감(512 점)으로 한 번 구워 쓴다.
    private const double TexM = 3.2;
    private const int TexPx = 512;

    private static double Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2147483647u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215.0;
        }
    }

    /// <summary>값 잡음(가로 · 세로로 nx · nz 칸마다 되풀이 → 질감이 이어 붙는다).</summary>
    private static double Vn(double x, double y, double z, int nx, int nz)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y), fz = Math.Floor(z);
        int ix = (int)fx, iy = (int)fy, iz = (int)fz;
        double tx = x - fx, ty = y - fy, tz = z - fz;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty); tz = tz * tz * (3 - 2 * tz);
        int W(int v, int n) => n <= 0 ? v : ((v % n) + n) % n;
        double H(int a, int b, int c) => Hash(W(ix + a, nx), iy + b, W(iz + c, nz));
        double a0 = H(0, 0, 0) + (H(1, 0, 0) - H(0, 0, 0)) * tx, b0 = H(0, 1, 0) + (H(1, 1, 0) - H(0, 1, 0)) * tx;
        double c0 = H(0, 0, 1) + (H(1, 0, 1) - H(0, 0, 1)) * tx, d0 = H(0, 1, 1) + (H(1, 1, 1) - H(0, 1, 1)) * tx;
        double lo = a0 + (b0 - a0) * ty, hi = c0 + (d0 - c0) * ty;
        return lo + (hi - lo) * tz;
    }

    /// <summary>눈 크기 l(m)의 잡음 — 질감 한 장(TexM)에 정수 칸이 들어가게 l 을 조금 맞춘다.</summary>
    private static double Nz(double u, double z, double l, double s)
    {
        int n = Math.Max(1, (int)Math.Round(TexM / l));
        double k = n / TexM;
        return Vn(u * k + s, s, z * k + s, n, n);
    }

    private static double Nz3(double u, double z, double lu, double lz, double s)
    {
        int nu = Math.Max(1, (int)Math.Round(TexM / lu)), nzz = Math.Max(1, (int)Math.Round(TexM / lz));
        return Vn(u * nu / TexM + s, s, z * nzz / TexM + s, nu, nzz);
    }

    private static double Smooth(double a, double b, double x) { double t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
    private static (double, double, double) Mix((double, double, double) a, (double, double, double) b, double t) => (a.Item1 + (b.Item1 - a.Item1) * t, a.Item2 + (b.Item2 - a.Item2) * t, a.Item3 + (b.Item3 - a.Item3) * t);
    private static (double, double, double) Mul((double, double, double) a, double k) => (a.Item1 * k, a.Item2 * k, a.Item3 * k);

    // 바탕 색(map3d.js): TR_PAV · TR_SOIL · TR_FLOOR · SH_PANEL · SH_YEL · SH_HP · SH_SHEET · SH_WOOD
    private static readonly (double, double, double) ColPav = (0.40, 0.40, 0.42), ColSoil = (0.47, 0.33, 0.21), ColFloor = (0.80, 0.72, 0.56),
        ColPanel = (0.56, 0.60, 0.64), ColYel = (0.88, 0.66, 0.13), ColHp = (0.34, 0.34, 0.35), ColSheet = (0.36, 0.35, 0.33), ColWood = (0.52, 0.37, 0.22);

    /// <summary>흙벽 — wall(): 덩어리 · 알갱이 잡음 + 버킷 이빨 자국(0.16 m 간격의 세로 홈) + 박힌 돌 + 어두운 점.</summary>
    private static (double, double, double) FxWall(double u, double z)
    {
        var b = ColSoil;
        double c1 = Nz(u, z, 0.22, 3.1), c2 = Nz(u, z, 0.07, 7.7), g1 = Nz(u, z, 0.022, 1.3), g2 = Nz(u, z, 0.008, 5.9);
        double t = 1.0 + 0.6 * (c1 * 0.55 + c2 * 0.45 - 0.5) + 0.3 * (g1 - 0.5) + 0.22 * (g2 - 0.5);
        int ps = (int)Math.Floor(u / 0.64), band = (int)Math.Floor(z / 0.8);
        double off = Hash(ps % 5, band % 4, 17);
        double q = u / 0.16 + off * 4.0 + 0.3 * Math.Sin(z * (2 * Math.PI / 1.6) + off * 6.283);
        double gr = Math.Abs(q - Math.Floor(q) - 0.5) * 2.0;
        double k = Smooth(0.3, 0.5, Vn((ps % 5) * 1.7 + off, 3.0, z * 2.5, 0, 8));
        t *= 1.0 - k * (0.36 * (1.0 - Smooth(0.0, 0.3, gr)) - 0.1 * Smooth(0.55, 0.95, gr));
        var c = Mix(Mul(b, t), Mul((0.5, 0.48, 0.45), 0.8 + 0.4 * g2), Smooth(0.8, 0.86, Nz(u, z, 0.05, 17.0)) * 0.6);
        return Mul(c, 1.0 - 0.3 * (1.0 - Smooth(0.06, 0.1, Nz(u, z, 0.016, 23.0))));
    }

    /// <summary>포장 단면 — asph(): 잔 골재 + 밝은 골재 · 어두운 틈.</summary>
    private static (double, double, double) FxAsph(double u, double z)
    {
        var b = ColPav;
        var c = Mul(b, 1.15 + 0.34 * (Nz(u, z, 0.018, 1.7) - 0.5) + 0.26 * (Nz(u, z, 0.008, 3.9) - 0.5) + 0.1 * (Nz(u, z, 0.12, 2.9) - 0.5));
        c = Mix(c, Mul(b, 1.55), Smooth(0.7, 0.76, Nz(u, z, 0.03, 5.3)) * 0.6);
        return Mix(c, Mul(b, 0.6), Smooth(0.74, 0.8, Nz(u, z, 0.022, 7.1)) * 0.5);
    }

    /// <summary>바닥(모래) — flr().</summary>
    private static (double, double, double) FxFloor(double u, double z)
    {
        double m1 = Nz(u, z, 0.4, 8.8), m2 = Nz(u, z, 0.012, 2.2), m3 = Nz(u, z, 0.005, 4.4);
        var c = Mul(ColFloor, 1.0 + 0.1 * (m1 - 0.5) + 0.12 * (m2 - 0.5) + 0.1 * (m3 - 0.5));
        return Mix(c, Mul((0.6, 0.57, 0.52), 0.85 + 0.3 * m3), Smooth(0.86, 0.9, Nz(u, z, 0.03, 13.0)) * 0.5);
    }

    /// <summary>강재 — steel(b, r): 옅은 얼룩 + 녹(r 이 클수록 많이) + 세로로 흐른 녹물.</summary>
    private static Func<double, double, (double, double, double)> FxSteel((double, double, double) b, double r) => (u, z) =>
    {
        var c = Mul(b, 1.0 + 0.1 * (Nz(u, z, 0.05, 1.9) - 0.5) + 0.08 * (Nz3(u, z, 0.6, 0.03, 3.3) - 0.5));
        double rs = Smooth(0.5, 0.72, Nz(u, z, 0.3, 6.1) * 0.6 + Nz(u, z, 0.06, 2.4) * 0.4) * r;
        double st = Smooth(0.55, 0.8, Nz3(u, z, 0.05, 1.2, 9.4)) * r;
        return Mix(c, Mul((0.4, 0.22, 0.11), 0.75 + 0.5 * Nz(u, z, 0.02, 8.3)), Math.Clamp(rs + 0.5 * st, 0.0, 0.85));
    };

    /// <summary>토류판(나무) — wood(): 0.2 m 널 · 널마다 다른 밝기 · 결 · 옹이 · 널 사이 틈.</summary>
    private static (double, double, double) FxWood(double u, double z)
    {
        double f = z / 0.2 - Math.Floor(z / 0.2), tn = 0.84 + 0.3 * Hash((int)Math.Floor(z / 0.2) % 16, 7, 5);
        var c = Mul(ColWood, tn * (0.86 + 0.28 * Nz3(u, z, 0.9, 0.02, 4.1)));
        c = Mul(c, 1.0 - 0.35 * Smooth(0.86, 0.9, Nz(u, z, 0.05, 12.0)));
        double gap = 1.0 - Smooth(0.0, 0.05, Math.Min(f, 1.0 - f));
        return Mul(c, 1.0 - 0.6 * gap);
    }

    private static readonly Dictionary<string, ImageBrush> Baked = new();

    private static ImageBrush Bake(string key, Func<double, double, (double, double, double)> fx, double gain = 1.0)
    {
        if (Baked.TryGetValue(key, out var hit)) return hit;
        var px = new byte[TexPx * TexPx * 4];
        System.Threading.Tasks.Parallel.For(0, TexPx, y =>
        {
            for (int x = 0; x < TexPx; x++)
            {
                var (r, g, b) = fx((x + 0.5) * TexM / TexPx, (y + 0.5) * TexM / TexPx);
                int i = (y * TexPx + x) * 4;
                px[i] = (byte)Math.Clamp(b * gain * 255, 0, 255); px[i + 1] = (byte)Math.Clamp(g * gain * 255, 0, 255); px[i + 2] = (byte)Math.Clamp(r * gain * 255, 0, 255); px[i + 3] = 255;
            }
        });
        var bmp = BitmapSource.Create(TexPx, TexPx, 96, 96, PixelFormats.Bgr32, null, px, TexPx * 4);
        bmp.Freeze();
        var brush = new ImageBrush(bmp) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill };
        brush.Freeze();
        return Baked[key] = brush;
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

    /// <summary>둥근 관 한 토막(끝 반지름이 달라도 됨 · 매끈하게 보이게 둘레 방향의 법선을 준다).</summary>
    private static void Tube(MeshGeometry3D m, Point3D a, Point3D b, double ra, double rb, int sides = 24, bool caps = false)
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
            m.Positions.Add(a + n * ra); m.Normals.Add(n);
            m.Positions.Add(b + n * rb); m.Normals.Add(n);
        }
        for (int k = 0; k < sides; k++)
        {
            int p = i0 + k * 2;
            m.TriangleIndices.Add(p); m.TriangleIndices.Add(p + 2); m.TriangleIndices.Add(p + 1);
            m.TriangleIndices.Add(p + 1); m.TriangleIndices.Add(p + 2); m.TriangleIndices.Add(p + 3);
        }
        if (!caps) return;
        foreach (var (c, nrm, r) in new[] { (a, -d, ra), (b, d, rb) })
        {
            int ci = m.Positions.Count;
            m.Positions.Add(c); m.Normals.Add(nrm);
            for (int k = 0; k <= sides; k++) { double t = 2 * Math.PI * k / sides; m.Positions.Add(c + (u * Math.Cos(t) + v * Math.Sin(t)) * r); m.Normals.Add(nrm); }
            for (int k = 0; k < sides; k++) { m.TriangleIndices.Add(ci); m.TriangleIndices.Add(ci + 1 + k); m.TriangleIndices.Add(ci + 2 + k); }
        }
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
        public MeshGeometry3D Soil = new(), Asph = new(), Sand = new(), SandEdge = new(), Panel = new(), Hp = new(), Sheet = new(), Yel = new(), Wood = new(), Rim = new();
    }

    private static Material Lit(Brush b, Color? glow = null, double shine = 0, byte gloss = 0x66)
    {
        var g = new MaterialGroup();
        g.Children.Add(new DiffuseMaterial(b));
        if (shine > 0) g.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(gloss, gloss, gloss)), shine));
        if (glow.HasValue) g.Children.Add(new EmissiveMaterial(new SolidColorBrush(glow.Value)));
        return g;
    }

    /// <summary>두 장 사이의 한 구덩이 토막 — 측점 비율 f(0~1)로 자리 · 벽 · 땅 · 바닥을 내어 준다(에어로사이트의 fOf · lin).</summary>
    private sealed class Pair
    {
        public TrenchSlice A = null!, B = null!;
        public double XlA, XrA, XlB, XrB, GlA, GrA, GlB, GrB, LowA, LowB;
        public double Len => B.Sta - A.Sta;
        public double F(double sta) => (sta - A.Sta) / Len;
        /// <summary>벽 자리(side = −1 왼쪽 · +1 오른쪽).</summary>
        public double Wall(double f, int side) => side < 0 ? XlA + (XlB - XlA) * f : XrA + (XrB - XrA) * f;
        public double G(double f, int side) => side < 0 ? GlA + (GlB - GlA) * f : GrA + (GrB - GrA) * f;
        public double Gmin(double f) => Math.Min(G(f, -1), G(f, 1));
        public double Zs(double f) => LowA + (LowB - LowA) * f;
    }

    private Point3D At(Pair p, double f, double off, double z)
    {
        double x = p.A.X + (p.B.X - p.A.X) * f, y = p.A.Y + (p.B.Y - p.A.Y) * f;
        double rx = p.A.Rx + (p.B.Rx - p.A.Rx) * f, ry = p.A.Ry + (p.B.Ry - p.A.Ry) * f, rl = Math.Sqrt(rx * rx + ry * ry);
        if (rl > 1e-9) { rx /= rl; ry /= rl; }
        return new Point3D(x + rx * off - _ox, y + ry * off - _oy, z - _oz);
    }

    /// <summary>
    /// 벽에 붙는 상자(에어로사이트 wbox): 측점 f0~f1 · 벽면에서 안쪽으로 d0~d1(음수 = 벽 뒤 흙 속) · 높이 z0(f)~z1(f).
    /// 질감은 (측점, 높이)로 편다.
    /// </summary>
    private void WBox(MeshGeometry3D m, Pair p, double f0, double f1, int side, double d0, double d1, Func<double, double> z0, Func<double, double> z1)
    {
        if (f1 - f0 < 1e-9) return;
        Point3D C(double f, double d, double z) => At(p, f, p.Wall(f, side) - side * d, z);
        double s0 = p.A.Sta + p.Len * f0, s1 = p.A.Sta + p.Len * f1;
        Point T(double s, double z, double d) => new((s + d) / TexM, -z / TexM);
        Point3D a0 = C(f0, d0, z0(f0)), a1 = C(f1, d0, z0(f1)), a2 = C(f1, d1, z0(f1)), a3 = C(f0, d1, z0(f0));
        Point3D b0 = C(f0, d0, z1(f0)), b1 = C(f1, d0, z1(f1)), b2 = C(f1, d1, z1(f1)), b3 = C(f0, d1, z1(f0));
        Quad(m, a0, a1, b1, b0, T(s0, z0(f0), 0), T(s1, z0(f1), 0), T(s1, z1(f1), 0), T(s0, z1(f0), 0));           // 벽 쪽 면
        Quad(m, a3, a2, b2, b3, T(s0, z0(f0), 0), T(s1, z0(f1), 0), T(s1, z1(f1), 0), T(s0, z1(f0), 0));           // 안쪽 면
        Quad(m, b0, b1, b2, b3, T(s0, 0, d0), T(s1, 0, d0), T(s1, 0, d1), T(s0, 0, d1));                           // 윗면
        Quad(m, a0, a1, a2, a3, T(s0, 0, d0), T(s1, 0, d0), T(s1, 0, d1), T(s0, 0, d1));                           // 밑면
        Quad(m, a0, a3, b3, b0, T(s0, z0(f0), d0), T(s0, z0(f0), d1), T(s0, z1(f0), d1), T(s0, z1(f0), d0));       // 앞 마구리
        Quad(m, a1, a2, b2, b1, T(s1, z0(f1), d0), T(s1, z0(f1), d1), T(s1, z1(f1), d1), T(s1, z1(f1), d0));       // 뒤 마구리
    }

    /// <summary>가로지르는 상자(에어로사이트 xbox): 측점 f0~f1 · 양쪽 벽에서 d 만큼 안쪽 사이 · 높이 z0~z1 (버팀대).</summary>
    private void XBox(MeshGeometry3D m, Pair p, double f0, double f1, double d, double z0, double z1)
    {
        Point3D C(double f, int side, double z) => At(p, f, p.Wall(f, side) - side * d, z);
        Point3D a0 = C(f0, 1, z0), a1 = C(f1, 1, z0), a2 = C(f1, -1, z0), a3 = C(f0, -1, z0), b0 = C(f0, 1, z1), b1 = C(f1, 1, z1), b2 = C(f1, -1, z1), b3 = C(f0, -1, z1);
        Point T(double a, double b) => new(a / TexM, b / TexM);
        double w = Math.Abs(p.Wall(f0, 1) - p.Wall(f0, -1));
        Quad(m, a0, a1, a2, a3, T(0, 0), T(0.1, 0), T(0.1, w), T(0, w)); Quad(m, b0, b1, b2, b3, T(0, 0), T(0.1, 0), T(0.1, w), T(0, w));
        Quad(m, a0, a3, b3, b0, T(0, 0), T(w, 0), T(w, 0.1), T(0, 0.1)); Quad(m, a1, a2, b2, b1, T(0, 0), T(w, 0), T(w, 0.1), T(0, 0.1));
        Quad(m, a0, a1, b1, b0, T(0, 0), T(0.1, 0), T(0.1, 0.1), T(0, 0.1)); Quad(m, a3, a2, b2, b3, T(0, 0), T(0.1, 0), T(0.1, 0.1), T(0, 0.1));
    }

    /// <summary>버팀대의 높이들(에어로사이트 strutZ): 땅 아래 0.6 m · 깊으면(2.5 m 넘게) 바닥 위 0.9 m 에 한 단 더.</summary>
    private static List<double> StrutZ(double g, double zs, double d)
    {
        var res = new List<double>();
        double lo = zs + d + 0.25, z1 = Math.Max(g - 0.6, lo);
        if (z1 > g - 0.15) return res;
        res.Add(z1);
        if (g - zs > 2.5) { double z2 = Math.Max(lo, zs + 0.9); if (z1 - z2 >= 0.8) res.Add(z2); }
        return res;
    }

    private void Rebuild()
    {
        _spanOf.Clear();
        _tags.Clear();
        _labels.Children.Clear();
        var group = new Model3DGroup();
        // 빛 = 에어로사이트: 바탕 0.52 + 해(SUN = (−0.367, 0.448, 0.815) 쪽에서) 0.5
        group.Children.Add(new AmbientLight(Color.FromRgb(0x85, 0x85, 0x85)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(0x80, 0x80, 0x80), new Vector3D(0.36682, -0.44833, -0.81514)));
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

        // ---- 터파기 · 가시설 · 관(에어로사이트 pitMesh · shore · pipeRun 의 치수 그대로)
        var spans = new Dictionary<int, SpanMesh>();
        var pipe = new MeshGeometry3D();
        var bell = new MeshGeometry3D();
        const int M = 16;
        const double PipeLen = 6.0;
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
                double pav = Math.Min(s0.PaveT, s1.PaveT);
                for (int k = 0; k + 1 < a.Count; k++)
                {
                    bool floor = Math.Max(a[k].Y, a[k + 1].Y) - lowA < 0.03 && Math.Max(b[k].Y, b[k + 1].Y) - lowB < 0.03;
                    Point3D p0 = L(s0, a[k].X, a[k].Y), p1 = L(s0, a[k + 1].X, a[k + 1].Y), p2 = L(s1, b[k + 1].X, b[k + 1].Y), p3 = L(s1, b[k].X, b[k].Y);
                    if (floor)
                    {
                        // 바닥: 벽 쪽 0.12 m 는 어둡게(에어로사이트의 구석 그늘 0.7 → 0.82)
                        double wa = a[k + 1].X - a[k].X, wb = b[k + 1].X - b[k].X;
                        double ea = Math.Min(0.12, 0.3 * Math.Abs(wa) / 2) * Math.Sign(wa), eb = Math.Min(0.12, 0.3 * Math.Abs(wb) / 2) * Math.Sign(wb);
                        Point T(TrenchSlice s, double x) => new(s.Sta / TexM, x / TexM);
                        Point3D q0 = L(s0, a[k].X + ea, a[k].Y), q1 = L(s0, a[k + 1].X - ea, a[k + 1].Y), q2 = L(s1, b[k + 1].X - eb, b[k + 1].Y), q3 = L(s1, b[k].X + eb, b[k].Y);
                        Quad(sm.SandEdge, p0, q0, q3, p3, T(s0, a[k].X), T(s0, a[k].X + ea), T(s1, b[k].X + eb), T(s1, b[k].X));
                        Quad(sm.Sand, q0, q1, q2, q3, T(s0, a[k].X + ea), T(s0, a[k + 1].X - ea), T(s1, b[k + 1].X - eb), T(s1, b[k].X + eb));
                        Quad(sm.SandEdge, q1, p1, p2, q2, T(s0, a[k + 1].X - ea), T(s0, a[k + 1].X), T(s1, b[k + 1].X), T(s1, b[k + 1].X - eb));
                    }
                    else
                    {
                        // 벽: 위쪽 포장 두께만큼은 포장 단면 · 그 아래는 흙 — 가로 = 측점 · 세로 = 깊이(m 그대로)
                        bool inPave = pav > 0.01 && Math.Min(a[k].Y, a[k + 1].Y) >= topA - pav - 0.02 && Math.Min(b[k].Y, b[k + 1].Y) >= topB - pav - 0.02;
                        Quad(inPave ? sm.Asph : sm.Soil, p0, p1, p2, p3,
                            new Point(s0.Sta / TexM, (topA - a[k].Y) / TexM), new Point(s0.Sta / TexM, (topA - a[k + 1].Y) / TexM), new Point(s1.Sta / TexM, (topB - b[k + 1].Y) / TexM), new Point(s1.Sta / TexM, (topB - b[k].Y) / TexM));
                    }
                }
                var pr = new Pair
                {
                    A = s0, B = s1, LowA = lowA, LowB = lowB,
                    XlA = a.First(q => q.Y - lowA < 0.03).X, XrA = a.Last(q => q.Y - lowA < 0.03).X, XlB = b.First(q => q.Y - lowB < 0.03).X, XrB = b.Last(q => q.Y - lowB < 0.03).X,
                    GlA = s0.Trench[0].Y, GrA = s0.Trench[^1].Y, GlB = s1.Trench[0].Y, GrB = s1.Trench[^1].Y,
                };
                foreach (bool left in new[] { true, false })
                {
                    // 위 끝의 테 = 구간 색(멀리서도 어느 구간인지 보이게 — 에어로사이트에는 없는 우리 표시)
                    P2 e0 = left ? s0.Trench[0] : s0.Trench[^1], e1 = left ? s1.Trench[0] : s1.Trench[^1];
                    double d = left ? -1 : 1;
                    const double w = 0.08, up = 0.04;
                    double off = shore ? 0.05 : 0;
                    Quad(sm.Rim, L(s0, e0.X + d * off, Trench3D.ZAt(s0.Ground, e0.X) + up), L(s0, e0.X + d * (off + w), Trench3D.ZAt(s0.Ground, e0.X + d * (off + w)) + up),
                        L(s1, e1.X + d * (off + w), Trench3D.ZAt(s1.Ground, e1.X + d * (off + w)) + up), L(s1, e1.X + d * off, Trench3D.ZAt(s1.Ground, e1.X) + up));
                }
                if (shore) Shore(sm, pr);
            }
            if (s0.PipeR > 0.01 && s1.PipeR > 0.01)
            {
                Point3D c0 = L(s0, s0.PipeX, s0.PipeZ), c1 = L(s1, s1.PipeX, s1.PipeZ);
                double r = s0.PipeR;
                Tube(pipe, c0, c1, r, r);
                // 이음(주철관 소켓 — joint(): 길이 Lb = 0.08 + 0.25 D · 반지름 1.18 r 의 통 + 0.4 Lb 로 좁아지는 목)
                var dir = c1 - c0;
                double len = dir.Length;
                if (len > 0.5)
                {
                    dir.Normalize();
                    double lb = 0.08 + 0.25 * 2 * r, rb = 1.18 * r;
                    for (double st = Math.Ceiling((s0.Sta + 1e-6) / PipeLen) * PipeLen; st < s1.Sta - 1e-6; st += PipeLen)
                    {
                        var c = c0 + dir * (len * (st - s0.Sta) / (s1.Sta - s0.Sta));
                        Tube(bell, c, c + dir * lb, rb, rb, 24, caps: true);
                        Tube(bell, c + dir * lb, c + dir * (lb * 1.4), rb, r * 1.002);
                    }
                }
            }
        }
        var soil = Bake("wall", FxWall); var asph = Bake("asph", FxAsph); var sand = Bake("floor", FxFloor); var sandEdge = Bake("floorEdge", FxFloor, 0.76);
        var panel = Bake("panel", FxSteel(ColPanel, 0.12)); var hp = Bake("hp", FxSteel(ColHp, 0.45)); var sheet = Bake("sheet", FxSteel(ColSheet, 0.7)); var yel = Bake("yel", FxSteel(ColYel, 0.15));
        var wood = Bake("wood", FxWood);
        foreach (var (span, sm) in spans)
        {
            var c = _colorOf(span);
            bool sel = span == _sel;
            void Add(MeshGeometry3D mesh, Material mat)
            {
                if (mesh.Positions.Count == 0) return;
                var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
                _spanOf[model] = span;
                group.Children.Add(model);
            }
            Add(sm.Soil, Lit(soil)); Add(sm.Asph, Lit(asph)); Add(sm.Sand, Lit(sand)); Add(sm.SandEdge, Lit(sandEdge));
            Add(sm.Panel, Lit(panel, null, 28, 0x33)); Add(sm.Hp, Lit(hp, null, 28, 0x33)); Add(sm.Sheet, Lit(sheet, null, 28, 0x1A)); Add(sm.Yel, Lit(yel, null, 28, 0x33));
            Add(sm.Wood, Lit(wood));
            Add(sm.Rim, Lit(new SolidColorBrush(c), sel ? Color.FromRgb((byte)(c.R * 0.3), (byte)(c.G * 0.3), (byte)(c.B * 0.3)) : null));
        }
        // 관 = 주철 (0.25, 0.25, 0.26) · 소켓은 1.3 배 밝게 · 반사(에어로사이트 PFS 의 0.32 × 36 제곱)
        if (pipe.Positions.Count > 0) group.Children.Add(new GeometryModel3D(pipe, Lit(new SolidColorBrush(Color.FromRgb(0x4C, 0x4C, 0x4F)), null, 30, 0x70)));
        if (bell.Positions.Count > 0) group.Children.Add(new GeometryModel3D(bell, Lit(new SolidColorBrush(Color.FromRgb(0x62, 0x62, 0x66)), null, 30, 0x70)));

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
                _tags.Add((L(m, m.PipeX, Trench3D.ZAt(m.Ground, m.PipeX) + 0.5), chip));
            }
            i = j + 1;
        }
        if (spans.Count == 0) _empty.Text = "터파기 없음 — 종단을 먼저 만들면 여기에 터파기가 보임";
        Aim();
    }

    /// <summary>
    /// 가시설 한 토막(에어로사이트 pitMesh.shore 의 치수 그대로):
    ///   조립식 · 조절식 = 2.5 m 판(두께 0.1 · 가로 보강 0.6 m 마다 · 이음 기둥) + 판마다 가운데 노란 버팀대(0.12 각 · 받침판)
    ///   H파일 = 1.8 m 마다 H형강(플랜지 둘 + 웨브) + 사이의 나무 토류판 + 버팀대(0.2 각)
    ///   시트파일 = 0.8 m 주기의 꺾인 강판 + 버팀대(0.2 각)
    /// </summary>
    private void Shore(SpanMesh sm, Pair p)
    {
        double sa = p.A.Sta, sb = p.B.Sta, d = Math.Max(2 * p.A.PipeR, 0.1), emb = Math.Max(p.A.Embed, p.B.Embed);
        Func<double, double> zs = p.Zs;
        double Du(double m) => m / p.Len;
        void Strut(double sta, double w, MeshGeometry3D mesh, double din)
        {
            double f = p.F(sta);
            foreach (double z in StrutZ(p.Gmin(f), p.Zs(f), d))
            {
                XBox(mesh, p, f - Du(w / 2), f + Du(w / 2), din, z - w / 2, z + w / 2);
                foreach (int sg in new[] { 1, -1 }) WBox(mesh, p, f - Du(0.15), f + Du(0.15), sg, din, din + 0.025, _ => z - 0.15, _ => z + 0.15);
            }
        }
        switch (p.A.Kind)
        {
            case DH.Pipe.Core.Model.MethodKind.HPile:
            {
                const double Pitch = 1.8;
                for (double s = Math.Ceiling((sa - 1e-6) / Pitch) * Pitch; s < sb - 1e-6; s += Pitch)
                {
                    double f = p.F(s), fw = Du(0.15);
                    double f0 = Math.Max(0, f - fw), f1 = Math.Min(1, f + fw);
                    foreach (int sg in new[] { 1, -1 })
                    {
                        Func<double, double> z0 = q => p.Zs(q) - emb, z1 = q => p.G(q, sg) + 0.2;
                        WBox(sm.Hp, p, f0, f1, sg, 0.01, 0.03, z0, z1);
                        WBox(sm.Hp, p, f0, f1, sg, -0.27, -0.25, z0, z1);
                        WBox(sm.Hp, p, Math.Max(0, f - Du(0.0075)), Math.Min(1, f + Du(0.0075)), sg, -0.25, 0.01, z0, z1);
                    }
                }
                // 토류판: H형강 사이(양 끝 0.11 m 는 형강 자리)
                foreach (int sg in new[] { 1, -1 }) WBox(sm.Wood, p, 0, 1, sg, -0.07, 0.01, zs, q => p.G(q, sg));
                for (double s = Math.Ceiling((sa - 1e-6) / 3.6) * 3.6 + 0.9; s < sb - 1e-6; s += 3.6) Strut(s, 0.2, sm.Hp, 0.03);
                break;
            }
            case DH.Pipe.Core.Model.MethodKind.SheetPile:
            {
                const double PT = 0.8, T2 = 0.006;
                var prof = new[] { (0.0, 0.01), (0.25, 0.01), (0.4, 0.16), (0.65, 0.16), (0.8, 0.01) };
                for (double m0 = Math.Floor(sa / PT) * PT; m0 < sb - 1e-6; m0 += PT)
                    for (int i = 0; i + 1 < prof.Length; i++)
                    {
                        double u0 = m0 + prof[i].Item1, u1 = m0 + prof[i + 1].Item1, c0 = Math.Max(u0, sa), c1 = Math.Min(u1, sb);
                        if (c1 - c0 < 1e-4) continue;
                        double DAt(double u) => prof[i].Item2 + (prof[i + 1].Item2 - prof[i].Item2) * (u - u0) / (u1 - u0);
                        double e0 = DAt(c0), e1 = DAt(c1), f0 = p.F(c0), f1 = p.F(c1);
                        foreach (int sg in new[] { 1, -1 })
                        {
                            // 꺾인 판 한 조각(앞뒤로 기운 얇은 판) — 벽에서의 거리가 f0 에서 e0, f1 에서 e1
                            Point3D C(double f, double dd, double z) => At(p, f, p.Wall(f, sg) - sg * dd, z);
                            double z00 = p.Zs(f0) - emb, z01 = p.Zs(f1) - emb, z10 = p.G(f0, sg) + 0.3, z11 = p.G(f1, sg) + 0.3;
                            Point T(double s, double z) => new(s / TexM, -z / TexM);
                            Quad(sm.Sheet, C(f0, e0 + T2, z00), C(f1, e1 + T2, z01), C(f1, e1 + T2, z11), C(f0, e0 + T2, z10), T(c0, z00), T(c1, z01), T(c1, z11), T(c0, z10));
                            Quad(sm.Sheet, C(f0, e0 - T2, z00), C(f1, e1 - T2, z01), C(f1, e1 - T2, z11), C(f0, e0 - T2, z10), T(c0, z00), T(c1, z01), T(c1, z11), T(c0, z10));
                            Quad(sm.Sheet, C(f0, e0 - T2, z10), C(f1, e1 - T2, z11), C(f1, e1 + T2, z11), C(f0, e0 + T2, z10), T(c0, 0), T(c1, 0), T(c1, 0.02), T(c0, 0.02));
                        }
                    }
                for (double s = Math.Ceiling((sa - 1e-6) / 3.2) * 3.2 + 1.6; s < sb - 1e-6; s += 3.2) Strut(s, 0.2, sm.Hp, 0.16);
                break;
            }
            default:
            {
                // 조립식 간이 흙막이 · 조절식: 2.5 m 판
                const double Mod = 2.5, TH = 0.1;
                for (double m0 = Math.Floor(sa / Mod) * Mod; m0 < sb - 1e-6; m0 += Mod)
                {
                    double m1 = m0 + Mod, c0 = Math.Max(m0, sa), c1 = Math.Min(m1, sb);
                    if (c1 - c0 < 1e-4) continue;
                    bool j0 = Math.Abs(c0 - m0) < 1e-6, j1 = Math.Abs(c1 - m1) < 1e-6;
                    double f0 = p.F(c0 + (j0 ? 0.012 : 0)), f1 = p.F(c1 - (j1 ? 0.012 : 0));
                    foreach (int sg in new[] { 1, -1 })
                    {
                        Func<double, double> top = q => p.G(q, sg) + 0.1;
                        double depth = Math.Max(p.G(f0, sg) - p.Zs(f0), p.G(f1, sg) - p.Zs(f1));
                        if (depth > 2.7)
                        {
                            // 깊으면 두 단(아래 2.4 m + 위)
                            WBox(sm.Panel, p, f0, f1, sg, 0, TH, zs, q => p.Zs(q) + 2.4);
                            WBox(sm.Panel, p, f0, f1, sg, 0, TH, q => p.Zs(q) + 2.43, top);
                        }
                        else WBox(sm.Panel, p, f0, f1, sg, 0, TH, zs, top);
                        double r0 = p.F(c0 + (j0 ? 0.09 : 0)), r1 = p.F(c1 - (j1 ? 0.09 : 0));
                        for (double z = 0.45; z + 0.07 < Math.Min(p.G(f0, sg) - p.Zs(f0), p.G(f1, sg) - p.Zs(f1)); z += 0.6)
                        {
                            double zz = z;
                            WBox(sm.Panel, p, r0, r1, sg, TH, TH + 0.035, q => p.Zs(q) + zz, q => p.Zs(q) + zz + 0.07);
                        }
                        if (j0) WBox(sm.Panel, p, f0, p.F(c0 + 0.07), sg, 0, TH + 0.045, zs, top);
                        if (j1) WBox(sm.Panel, p, p.F(c1 - 0.07), f1, sg, 0, TH + 0.045, zs, top);
                    }
                    double sc = (m0 + m1) / 2;
                    if (sc >= sa - 1e-6 && sc < sb - 1e-6) Strut(sc, 0.12, sm.Yel, TH);
                }
                break;
            }
        }
    }
}
