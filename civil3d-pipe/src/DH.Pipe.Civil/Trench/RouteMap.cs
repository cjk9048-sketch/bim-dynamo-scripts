using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DH.Pipe.Civil;

/// <summary>노선도의 구간 한 조각(측점 범위 · 색 · 이름).</summary>
internal sealed class MapSpan
{
    public double From, To;
    public Color Color;
    public string Label = "";
    /// <summary>구간 목록의 번호(기본 구간 = −1).</summary>
    public int Index = -1;
}

/// <summary>
/// ★[JACK 1201 «창의 오른쪽엔 큰 개략 노선도 — 노선 선만 진하고 두껍게 전체 · 줌 인/아웃 · 구간이 색으로 · 구간 길이가 치수로»]
/// 개략 노선도: 노선(평면)을 굵게 그리고 구간마다 색을 입혀 길이 치수를 단다. 휠 = 확대 · 축소, 끌기 = 옮기기, 두 번 누르기 = 전체.
/// </summary>
internal sealed class RouteMap : FrameworkElement
{
    private readonly List<(double S, double X, double Y)> _pts = new();
    private List<MapSpan> _spans = new();
    private int _sel = -2;
    private double _zoom = 1, _panX, _panY;
    private Point _down;
    private bool _drag, _moved;
    private Func<double, string> _sta = s => s.ToString("0.0", CultureInfo.InvariantCulture);
    private PipeSat.Backdrop? _back;

    /// <summary>배경 위성 사진(없으면 null) — 희미하게 깐다.</summary>
    internal void SetBackdrop(PipeSat.Backdrop? pic) { _back = pic; InvalidateVisual(); }

    /// <summary>노선도에서 구간을 눌렀다(구간 목록의 번호 · 기본 구간 = −1).</summary>
    internal event Action<int>? Picked;

    internal RouteMap()
    {
        ClipToBounds = true;
        Focusable = true;
        MouseWheel += (_, e) =>
        {
            var p = e.GetPosition(this);
            double k = e.Delta > 0 ? 1.25 : 0.8, z = Math.Clamp(_zoom * k, 0.4, 60);
            k = z / _zoom;
            // 마우스 자리가 그대로 있게
            _panX = p.X - (p.X - _panX) * k;
            _panY = p.Y - (p.Y - _panY) * k;
            _zoom = z;
            InvalidateVisual();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Fit(); return; }
            _down = e.GetPosition(this); _drag = true; _moved = false; CaptureMouse();
        };
        // ★[JACK 1201 «휠 버튼을 누른 상태로 끌면 뷰 이동»] 가운데 단추 끌기 = 옮기기(왼쪽 끌기와 같다 · 누르기로는 고르지 않는다)
        MouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            _down = e.GetPosition(this); _drag = true; _moved = true; CaptureMouse(); e.Handled = true;
        };
        MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || !_drag) return;
            _drag = false; ReleaseMouseCapture(); e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!_drag) return;
            var p = e.GetPosition(this);
            if (!_moved && Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) < 4) return;
            _moved = true;
            _panX += p.X - _down.X; _panY += p.Y - _down.Y; _down = p;
            InvalidateVisual();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_drag) return;
            _drag = false; ReleaseMouseCapture();
            if (!_moved) PickAt(e.GetPosition(this));
        };
        SizeChanged += (_, _) => InvalidateVisual();
    }

    internal void Fit() { _zoom = 1; _panX = _panY = 0; InvalidateVisual(); }

    /// <summary>노선(측점 · 평면 좌표)과 구간을 준다.</summary>
    internal void Set(IEnumerable<(double S, double X, double Y)> pts, List<MapSpan> spans, Func<double, string> staName, bool keepView)
    {
        _pts.Clear();
        _pts.AddRange(pts);
        _spans = spans;
        _sta = staName;
        if (!keepView) { _zoom = 1; _panX = _panY = 0; }
        InvalidateVisual();
    }

    internal void Select(int index) { _sel = index; InvalidateVisual(); }

    // ---------------------------------------------------------------- 자리
    private (double K, double Ox, double Oy, double X0, double Y1) Frame()
    {
        double x0 = _pts.Min(p => p.X), x1 = _pts.Max(p => p.X), y0 = _pts.Min(p => p.Y), y1 = _pts.Max(p => p.Y);
        double w = ActualWidth, h = ActualHeight, pad = 70;
        double bw = Math.Max(x1 - x0, 1e-6), bh = Math.Max(y1 - y0, 1e-6);
        double k = Math.Min((w - 2 * pad) / bw, (h - 2 * pad) / bh);
        if (!(k > 0)) k = 1;
        double ox = pad + ((w - 2 * pad) - bw * k) * 0.5, oy = pad + ((h - 2 * pad) - bh * k) * 0.5;
        return (k, ox, oy, x0, y1);
    }

    private Point ToScreen((double K, double Ox, double Oy, double X0, double Y1) f, double x, double y)
        => new(_panX + (f.Ox + (x - f.X0) * f.K) * _zoom, _panY + (f.Oy + (f.Y1 - y) * f.K) * _zoom);

    /// <summary>측점 s 의 평면 자리(꼭짓점 사이는 직선).</summary>
    private (double X, double Y) At(double s)
    {
        if (s <= _pts[0].S) return (_pts[0].X, _pts[0].Y);
        for (int i = 0; i + 1 < _pts.Count; i++)
        {
            var a = _pts[i]; var b = _pts[i + 1];
            if (s > b.S) continue;
            double t = (s - a.S) / Math.Max(b.S - a.S, 1e-9);
            return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
        return (_pts[^1].X, _pts[^1].Y);
    }

    /// <summary>[from, to] 의 화면 꺾은선.</summary>
    private List<Point> Path((double K, double Ox, double Oy, double X0, double Y1) f, double from, double to)
    {
        var l = new List<Point>();
        var a = At(from);
        l.Add(ToScreen(f, a.X, a.Y));
        foreach (var p in _pts) if (p.S > from + 1e-6 && p.S < to - 1e-6) l.Add(ToScreen(f, p.X, p.Y));
        var b = At(to);
        l.Add(ToScreen(f, b.X, b.Y));
        return l;
    }

    private void PickAt(Point p)
    {
        if (_pts.Count < 2) return;
        var f = Frame();
        double best = 18 * 18, bestS = double.NaN;
        for (int i = 0; i + 1 < _pts.Count; i++)
        {
            var a = ToScreen(f, _pts[i].X, _pts[i].Y); var b = ToScreen(f, _pts[i + 1].X, _pts[i + 1].Y);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            double t = len2 < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
            double qx = a.X + dx * t - p.X, qy = a.Y + dy * t - p.Y, d2 = qx * qx + qy * qy;
            if (d2 < best) { best = d2; bestS = _pts[i].S + (_pts[i + 1].S - _pts[i].S) * t; }
        }
        if (double.IsNaN(bestS)) return;
        var hit = _spans.FirstOrDefault(s => bestS >= s.From && bestS <= s.To);
        if (hit != null) Picked?.Invoke(hit.Index);
    }

    // ---------------------------------------------------------------- 그리기
    protected override void OnRender(DrawingContext dc)
    {
        try { Paint(dc); }
        catch (System.Exception ex) { PipeLog.Line("[노선도] 그리기 실패 — " + ex.Message); }
    }

    private static Pen Round(Color c, double w) => new(new SolidColorBrush(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    private static void Stroke(DrawingContext dc, Pen pen, List<Point> pts)
    {
        if (pts.Count < 2) return;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(pts[0], false, false);
            for (int i = 1; i < pts.Count; i++) g.LineTo(pts[i], true, true);
        }
        dc.DrawGeometry(null, pen, geo);
    }

    private FormattedText Ft(string text, double size, Brush br, bool bold = false)
    {
        double dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? PipeUi.FaceBold : PipeUi.Face, size, br, dpi);
    }

    private void Paint(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(PipeUi.View, null, new Rect(0, 0, w, h));
        if (_pts.Count < 2 || w < 60 || h < 60)
        {
            dc.DrawText(Ft("노선 없음", 13, PipeUi.Sub), new Point(16, 14));
            return;
        }
        var f = Frame();
        double s0 = _pts[0].S, s1 = _pts[^1].S;

        // ---- 배경: 위성 사진(희미하게) — 사진의 세 구석(도면 좌표)을 화면으로 옮겨 기울임 · 크기를 맞춘다
        if (_back is { } bk)
        {
            double pw = bk.Image.PixelWidth, ph = bk.Image.PixelHeight;
            Point tl = ToScreen(f, bk.TL.X, bk.TL.Y), tr = ToScreen(f, bk.TR.X, bk.TR.Y), bl = ToScreen(f, bk.BL.X, bk.BL.Y);
            var mx = new Matrix((tr.X - tl.X) / pw, (tr.Y - tl.Y) / pw, (bl.X - tl.X) / ph, (bl.Y - tl.Y) / ph, tl.X, tl.Y);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            dc.PushOpacity(0.42);
            dc.PushTransform(new MatrixTransform(mx));
            dc.DrawImage(bk.Image, new Rect(0, 0, pw, ph));
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        // ---- 고른 구간의 후광 → 노선(진하고 두껍게) → 구간 색
        var sel = _spans.FirstOrDefault(s => s.Index == _sel);
        if (sel != null) Stroke(dc, Round(Color.FromArgb(0x55, sel.Color.R, sel.Color.G, sel.Color.B), 24), Path(f, sel.From, sel.To));
        Stroke(dc, Round(Color.FromRgb(0x4A, 0x52, 0x59), 12), Path(f, s0, s1));
        foreach (var s in _spans) Stroke(dc, new Pen(new SolidColorBrush(s.Color), 6) { LineJoin = PenLineJoin.Round }, Path(f, s.From, s.To));

        // ---- 구간 끝(경계) 표시
        var edge = new Pen(new SolidColorBrush(PipeUi.InkColor), 1.6);
        foreach (double s in _spans.SelectMany(q => new[] { q.From, q.To }).Distinct())
        {
            var a = At(s);
            dc.DrawEllipse(PipeUi.View, edge, ToScreen(f, a.X, a.Y), 5, 5);
        }

        // ---- 치수(구간마다: 현에 나란한 치수선 + L)
        var placed = new List<Rect>();
        foreach (var s in _spans)
        {
            var pa0 = At(s.From); var pb0 = At(s.To);
            Point pa = ToScreen(f, pa0.X, pa0.Y), pb = ToScreen(f, pb0.X, pb0.Y);
            double dx = pb.X - pa.X, dy = pb.Y - pa.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 14) continue;
            double ux = dx / len, uy = dy / len, nx = uy, ny = -ux;          // 진행 방향의 왼쪽(화면)
            if (ny > 0) { nx = -nx; ny = -ny; }                              // 늘 위쪽으로
            // 굽은 구간은 노선이 치수선을 넘지 않게 더 띄운다
            double off = 30;
            foreach (var p in Path(f, s.From, s.To)) off = Math.Max(off, (p.X - pa.X) * nx + (p.Y - pa.Y) * ny + 26);
            off = Math.Min(off, 160);
            var ft = Ft($"L = {s.To - s.From:0.0} m", 12.5, Brushes.Black, true);
            // 이웃 구간의 치수 글과 겹치면 더 띄운다
            Rect BoxAt(double o)
            {
                double cx = (pa.X + pb.X) / 2 + nx * (o + 10), cy = (pa.Y + pb.Y) / 2 + ny * (o + 10);
                double r = Math.Max(ft.Width, ft.Height) / 2;
                double bw = Math.Abs(ux) * ft.Width + Math.Abs(uy) * ft.Height, bh = Math.Abs(uy) * ft.Width + Math.Abs(ux) * ft.Height;
                _ = r;
                return new Rect(cx - bw / 2, cy - bh / 2, bw, bh);
            }
            for (int t = 0; t < 5 && placed.Any(q => q.IntersectsWith(BoxAt(off))); t++) off += 26;
            placed.Add(BoxAt(off));
            Point qa = new(pa.X + nx * off, pa.Y + ny * off), qb = new(pb.X + nx * off, pb.Y + ny * off);
            var col = s.Color;
            var pen = new Pen(new SolidColorBrush(col), 1.2);
            var thin = new Pen(new SolidColorBrush(Color.FromArgb(0x90, col.R, col.G, col.B)), 0.9);
            dc.DrawLine(thin, new Point(pa.X + nx * 9, pa.Y + ny * 9), new Point(qa.X + nx * 5, qa.Y + ny * 5));
            dc.DrawLine(thin, new Point(pb.X + nx * 9, pb.Y + ny * 9), new Point(qb.X + nx * 5, qb.Y + ny * 5));
            dc.DrawLine(pen, qa, qb);
            Arrow(dc, pen.Brush, qa, ux, uy);
            Arrow(dc, pen.Brush, qb, -ux, -uy);
            ft.SetForegroundBrush(pen.Brush);
            double ang = Math.Atan2(dy, dx) * 180 / Math.PI;
            if (ang > 90 || ang < -90) ang += 180;
            var mid = new Point((qa.X + qb.X) / 2, (qa.Y + qb.Y) / 2);
            if (ft.Width + 16 > len)
            {
                // 좁은 구간: 글을 눕히지 않고 치수선 위에 바로 적는다
                dc.DrawText(ft, new Point(mid.X - ft.Width / 2, mid.Y + ny * 12 - ft.Height / 2 - 6));
                continue;
            }
            dc.PushTransform(new RotateTransform(ang, mid.X, mid.Y));
            dc.DrawText(ft, new Point(mid.X - ft.Width / 2, mid.Y - ft.Height - 2));
            dc.Pop();
        }

        // ---- 시점 · 종점
        foreach (var (s, name) in new[] { (s0, "시점 "), (s1, "종점 ") })
        {
            var a = At(s);
            var p = ToScreen(f, a.X, a.Y);
            dc.DrawEllipse(new SolidColorBrush(PipeUi.InkColor), null, p, 6.5, 6.5);
            dc.DrawEllipse(PipeUi.View, null, p, 2.6, 2.6);
            var ft = Ft(name + "No." + _sta(s), 11.5, PipeUi.Ink, true);
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y + 12));
        }
        dc.DrawText(Ft("휠 = 확대 · 축소   끌기(왼쪽 · 휠 단추) = 옮기기   두 번 누르기 = 전체", 10.5, PipeUi.Sub), new Point(12, h - 22));
    }

    private static void Arrow(DrawingContext dc, Brush br, Point tip, double ux, double uy)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(new Point(tip.X + ux * 9 - uy * 3.4, tip.Y + uy * 9 + ux * 3.4), true, false);
            g.LineTo(new Point(tip.X + ux * 9 + uy * 3.4, tip.Y + uy * 9 - ux * 3.4), true, false);
        }
        dc.DrawGeometry(br, null, geo);
    }
}
