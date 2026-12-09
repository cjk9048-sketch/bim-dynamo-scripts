using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DH.Pipe.Core.Draw;

namespace DH.Pipe.Civil;

/// <summary>
/// 엔진의 그림 목록(DrawList)을 화면에 그린다 — 단면 미리보기.
/// 도면에 나가는 횡단도와 같은 목록을 쓰므로 화면과 도면이 달라질 수 없다.
/// </summary>
internal sealed class DrawCanvas : FrameworkElement
{
    private DrawList? _list;

    public void Set(DrawList? list)
    {
        _list = list;
        InvalidateVisual();
    }

    private static readonly Dictionary<string, (Color C, bool Dash)> Styles = new()
    {
        [Lay.Ground] = (Color.FromRgb(0xC8, 0x28, 0x28), false),
        [Lay.Trench] = (Color.FromRgb(0x00, 0x8A, 0x3A), false),
        [Lay.Shore] = (Color.FromRgb(0xB8, 0x22, 0xB8), false),
        [Lay.Water] = (Color.FromRgb(0x1E, 0x55, 0xD8), true),
        [Lay.Depth] = (Color.FromRgb(0x80, 0x80, 0x80), true),
        [Lay.Strata] = (Color.FromRgb(0x80, 0x80, 0x80), true),
        [Lay.Pipe] = (Color.FromRgb(0x00, 0x90, 0xA8), false),
        [Lay.Pole] = (Color.FromRgb(0xC8, 0x28, 0x28), false),
        [Lay.Text] = (PipeUi.LightInk, false),
        [Lay.Leader] = (PipeUi.LightInk, false),
        [Lay.Table] = (Color.FromRgb(0x00, 0x8A, 0x3A), false),
        [Lay.TableText] = (Color.FromRgb(0x00, 0x7A, 0x34), false), [Lay.PoleText] = (Color.FromRgb(0x00, 0x7A, 0x34), false),
        [Lay.TableLine] = (Color.FromRgb(0xA8, 0x5A, 0x52), false),
        [Lay.Hatch] = (Color.FromRgb(0xB4, 0xB4, 0xB4), false),
        [Lay.Pave] = (Color.FromRgb(0x80, 0x80, 0x80), false),
        [Lay.Dim] = (Color.FromRgb(0x1D, 0x56, 0x8C), false),          // 치수 = 짙은 청색(JACK 1201 «치수에 붉은 계열은 쓰지 마»)
        [Lay.Warn] = (Color.FromRgb(0xB0, 0x30, 0x28), false),
        [Lay.Title] = (Color.FromRgb(0x00, 0x48, 0x4E), false),
        [TrenchSketch.Tag] = (Color.FromRgb(0x3A, 0x45, 0x48), false),
        [TrenchSketch.Steel] = (Color.FromRgb(0x4A, 0x55, 0x66), false),
    };

    /// <summary>어두운 바탕(작성기 창의 그림 자리) — 선 · 글자를 밝은 색으로 그린다. 도킹 창의 미리보기는 밝은 바탕 그대로.</summary>
    internal bool Dark { get; set; }

    private static readonly Dictionary<string, Color> DarkColors = new()
    {
        [Lay.Ground] = Color.FromRgb(0xFF, 0x76, 0x66), [Lay.Trench] = Color.FromRgb(0x3F, 0xE0, 0x8A), [Lay.Pipe] = Color.FromRgb(0x3B, 0xCD, 0xEB),
        [Lay.Text] = PipeUi.InkColor, [Lay.Leader] = PipeUi.InkColor, [Lay.Dim] = Color.FromRgb(0x8F, 0xC8, 0xF4), [Lay.Title] = PipeUi.AccentColor,
        [Lay.Hatch] = Color.FromRgb(0x7C, 0x80, 0x84), [Lay.Pave] = Color.FromRgb(0x6C, 0x70, 0x74), [Lay.Strata] = Color.FromRgb(0xA0, 0xA6, 0xAB),
        [Lay.Warn] = Color.FromRgb(0xFF, 0x8A, 0x7C), [TrenchSketch.Steel] = Color.FromRgb(0x3A, 0x44, 0x54),
        [Lay.Table] = Color.FromRgb(0x3F, 0xE0, 0x8A), [Lay.TableText] = Color.FromRgb(0x7F, 0xE3, 0xB4), [Lay.PoleText] = Color.FromRgb(0x7F, 0xE3, 0xB4), [Lay.TableLine] = Color.FromRgb(0xD8, 0x6A, 0x60),
    };

    private (Color C, bool Dash) StyleOf(string layer)
    {
        var (c, dash) = Styles.TryGetValue(layer, out var st) ? st : (PipeUi.LightInk, false);
        if (Dark && DarkColors.TryGetValue(layer, out var dcol)) c = dcol;
        else if (Dark && !Styles.ContainsKey(layer)) c = PipeUi.InkColor;
        return (c, dash);
    }

    // ---------------------------------------------------------------- 질감(재료 무늬) — «T:종류[:짙기]»
    private static readonly Dictionary<string, Brush> _tex = new();

    /// <summary>
    /// 재료 질감 붓(JACK 1201 «부지정지 애드인처럼 질감이 나게») — 바탕색 위에 골재 알갱이 · 빗금을 흩뿌린 타일.
    /// 짙기(alpha)가 낮으면 창 바탕색과 섞어 옅게(터파기 밖에 남는 포장).
    /// </summary>
    private static Brush Texture(string key, bool dark)
    {
        string ck = key + (dark ? "|D" : "|L");
        if (_tex.TryGetValue(ck, out var hit)) return hit;
        var p = key.Split(':');
        string kind = p.Length > 1 ? p[1] : "";
        double alpha = p.Length > 2 && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ? Math.Clamp(a, 0.1, 1) : 1;
        _ = dark;
        Color to = Colors.White;
        Color Mix(uint rgb) { byte r = (byte)(rgb >> 16), g = (byte)(rgb >> 8), b = (byte)rgb; return Color.FromRgb((byte)(to.R + (r - to.R) * alpha), (byte)(to.G + (g - to.G) * alpha), (byte)(to.B + (b - to.B) * alpha)); }
        // 바탕 · 알갱이(개수 · 반지름 범위 · 색들) · 빗금(간격 · 색) · 무늬
        (uint Bg, int N, double R0, double R1, uint[] Dots, double Hatch, uint HatchC, string Extra) = kind switch
        {
            "ASP1" => (0x2E2E32u, 150, 0.35, 1.0, new[] { 0x8E8E92u, 0xC9C9CCu, 0x5A5A5Eu }, 0.0, 0u, ""),
            "ASP2" => (0x3C3C41u, 95, 0.6, 1.7, new[] { 0x9A9A9Eu, 0xD0D0D2u, 0x6A6A6Eu }, 0.0, 0u, ""),
            "GRAVEL" => (0x8A8A88u, 55, 1.0, 2.8, new[] { 0xB8B8B4u, 0xD6D6D0u, 0x6E6E6Cu }, 0.0, 0u, "oval"),
            "FROST" => (0xA6A391u, 38, 1.3, 3.4, new[] { 0xCFCBB8u, 0x7F7C6Cu, 0xE0DCCAu }, 0.0, 0u, "oval"),
            "CONC" => (0xC6CACDu, 34, 0.45, 1.1, new[] { 0x9EA3A8u, 0xE4E7E9u }, 0.0, 0u, "tri"),
            "BLOCK" => (0xC9A696u, 20, 0.4, 0.8, new[] { 0xA8887Au }, 0.0, 0u, "brick"),
            "SAND" => (0xEAD9A6u, 130, 0.3, 0.75, new[] { 0xC4AE6Eu, 0xF6ECC8u, 0xB59C58u }, 0.0, 0u, ""),
            "BED" => (0xDCC27Eu, 130, 0.3, 0.8, new[] { 0xB89B50u, 0xF0DFA6u }, 0.0, 0u, ""),
            "SOIL" => (0xE6D6B8u, 46, 0.35, 0.9, new[] { 0xB9A583u, 0x9A8766u }, 11.0, 0xC2AF8Eu, ""),
            "NATIVE" => (0xE9DEC8u, 22, 0.35, 0.8, new[] { 0xBFAE90u }, 8.0, 0xCDBD9Eu, ""),
            "STEEL" => (0x8E99AAu, 0, 0.0, 0.0, new[] { 0xB9C2CFu }, 9.0, 0xB4BECCu, ""),
            "WOOD" => (0xC39A66u, 0, 0.0, 0.0, new[] { 0x9A7445u }, 0.0, 0u, "grain"),
            _ => (0xE6E6E6u, 30, 0.4, 0.8, new[] { 0xC0C0C0u }, 0.0, 0u, ""),
        };
        const double T = 64;
        var rnd = new Random(kind.GetHashCode(StringComparison.Ordinal) & 0x7FFF);
        int seed = 0; foreach (char ch in kind) seed = seed * 31 + ch;
        rnd = new Random(seed);
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(new SolidColorBrush(Mix(Bg)), null, new Rect(0, 0, T, T));
            if (Hatch > 0)
            {
                var hp = new Pen(new SolidColorBrush(Mix(HatchC)), 0.8);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, T, T)));
                for (double q = -T; q < T; q += Hatch) dc.DrawLine(hp, new Point(q, T), new Point(q + T, 0));
                dc.Pop();
            }
            var brushes = Dots.Select(c => (Brush)new SolidColorBrush(Mix(c))).ToArray();
            for (int i = 0; i < N; i++)
            {
                double r = R0 + rnd.NextDouble() * (R1 - R0), x = r + rnd.NextDouble() * (T - 2 * r), y = r + rnd.NextDouble() * (T - 2 * r);
                var br0 = brushes[rnd.Next(brushes.Length)];
                if (Extra == "oval") { double ry = r * (0.55 + rnd.NextDouble() * 0.35); dc.PushTransform(new RotateTransform(rnd.NextDouble() * 180, x, y)); dc.DrawEllipse(br0, null, new Point(x, y), r, ry); dc.Pop(); }
                else dc.DrawEllipse(br0, null, new Point(x, y), r, r);
            }
            var pen = new Pen(new SolidColorBrush(Mix(Dots[0])), 0.9);
            if (Extra == "tri")
                for (int i = 0; i < 7; i++)
                {
                    double x = 4 + rnd.NextDouble() * (T - 8), y = 4 + rnd.NextDouble() * (T - 8), q = 1.6 + rnd.NextDouble() * 1.2;
                    var sg = new StreamGeometry();
                    using (var c = sg.Open()) { c.BeginFigure(new Point(x, y - q), false, true); c.LineTo(new Point(x + q, y + q * 0.8), true, false); c.LineTo(new Point(x - q, y + q * 0.8), true, false); }
                    dc.DrawGeometry(null, pen, sg);
                }
            else if (Extra == "brick")
            {
                for (double y = 0; y < T; y += 16) { dc.DrawLine(pen, new Point(0, y + 0.4), new Point(T, y + 0.4)); for (double x = ((int)(y / 16) % 2) * 16; x < T; x += 32) dc.DrawLine(pen, new Point(x + 0.4, y), new Point(x + 0.4, y + 16)); }
            }
            else if (Extra == "grain")
                for (double y = 5; y < T; y += 9) dc.DrawLine(pen, new Point(0, y), new Point(T, y + 1.5));
        }
        var br = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, T, T), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, T, T), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        br.Freeze();
        return _tex[ck] = br;
    }

    // ---------------------------------------------------------------- 확대 · 축소 · 옮기기(작성기의 예시 그림)
    private double _zoom = 1, _panX, _panY;
    private Point _down;
    private bool _drag;

    /// <summary>휠 = 확대 · 축소 · 끌기(왼쪽 · 휠 단추) = 옮기기 · 두 번 누르기 = 맞춤(JACK 1201 «예시 이미지 확대 축소»).</summary>
    /// <summary>그림 위쪽에 비워 두는 자리(화면 점) — 위에 얹은 칸(제목 · 조건)이 치수를 가리지 않게.</summary>
    internal double TopRoom { get; set; }
    /// <summary>눌러 고칠 수 있는 치수 상자(화면 자리 · 열쇠) — 그릴 때마다 다시 채운다.</summary>
    private readonly List<(Rect Box, string Key)> _hits = new();
    /// <summary>치수 상자를 눌렀다(열쇠 · 상자의 화면 자리).</summary>
    internal event Action<string, Rect>? KeyPicked;
    /// <summary>치수 상자가 아닌 곳을 눌렀다(뜬 칸을 닫는 데 쓴다).</summary>
    internal event Action? BlankDown;
    private string HitAt(Point p)
    {
        for (int i = _hits.Count - 1; i >= 0; i--) if (_hits[i].Box.Contains(p)) return _hits[i].Key;
        return "";
    }
    private static readonly Brush ChipFill = Frozen2(Color.FromArgb(0xF4, 0xFF, 0xFF, 0xFF));
    private static readonly Pen ChipPen = FrozenPen(Color.FromRgb(0x1D, 0x56, 0x8C), 1.0);
    private static Brush Frozen2(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FrozenPen(Color c, double w) { var p = new Pen(new SolidColorBrush(c), w); p.Freeze(); return p; }

    private bool _interactive;
    internal bool Interactive
    {
        get => _interactive;
        set
        {
            if (!value) return;
            _interactive = true;
            ClipToBounds = true;
            MouseWheel += (_, e) =>
            {
                var p = e.GetPosition(this);
                double z = Math.Clamp(_zoom * (e.Delta > 0 ? 1.25 : 0.8), 0.5, 20), k = z / _zoom;
                _panX = p.X - (p.X - _panX) * k; _panY = p.Y - (p.Y - _panY) * k; _zoom = z;
                InvalidateVisual();
            };
            MouseDown += (_, e) =>
            {
                // ★[JACK 1202 «치수 상자를 누르면 쳐 넣는 칸과 화살표»] 치수 상자를 누른 것이면 옮기기를 시작하지 않고 알린다
                if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
                {
                    var hp = e.GetPosition(this);
                    string key = HitAt(hp);
                    if (key.Length > 0)
                    {
                        var box = _hits.Last(q => q.Key == key && q.Box.Contains(hp)).Box;
                        KeyPicked?.Invoke(key, box);
                        e.Handled = true;
                        return;
                    }
                    BlankDown?.Invoke();
                }
                if (e.ChangedButton == System.Windows.Input.MouseButton.Left && e.ClickCount == 2) { _zoom = 1; _panX = _panY = 0; InvalidateVisual(); return; }
                if (e.ChangedButton is System.Windows.Input.MouseButton.Left or System.Windows.Input.MouseButton.Middle) { _down = e.GetPosition(this); _drag = true; CaptureMouse(); }
            };
            MouseMove += (_, e) =>
            {
                if (!_drag) { Cursor = HitAt(e.GetPosition(this)).Length > 0 ? System.Windows.Input.Cursors.Hand : null; return; }
                var p = e.GetPosition(this);
                _panX += p.X - _down.X; _panY += p.Y - _down.Y; _down = p;
                InvalidateVisual();
            };
            MouseUp += (_, _) => { if (_drag) { _drag = false; ReleaseMouseCapture(); } };
        }
    }

    private static readonly Brush TagBack = Frozen(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>미리보기 글자의 가장 작은 크기(화면 점).</summary>
    private const double MinText = 9.0;

    private static readonly Typeface Face = PipeUi.Face;

    protected override void OnRender(DrawingContext dc)
    {
        // 그리는 도중의 예외는 WPF 가 받아 주지 않는다(Civil 이 죽을 수 있다) → 여기서 막는다
        try { Paint(dc); }
        catch (System.Exception ex) { PipeLog.Line("[미리보기] 그리기 실패 — " + ex.Message); }
    }

    private void Paint(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Dark ? PipeUi.View : Brushes.White, null, new Rect(0, 0, w, h));
        var list = _list;
        if (list == null || list.Items.Count == 0 || w < 20 || h < 20) return;
        var (x0, y0, x1, y1) = list.Bounds();
        double bw = Math.Max(x1 - x0, 1e-6), bh = Math.Max(y1 - y0, 1e-6);
        const double pad = 6;
        double top = Math.Clamp(TopRoom, 0, h * 0.4);
        double k = Math.Min((w - 2 * pad) / bw, (h - 2 * pad - top) / bh);
        double ox = pad + ((w - 2 * pad) - bw * k) * 0.5, oy = pad + top + ((h - 2 * pad - top) - bh * k) * 0.5;
        // 확대 · 옮기기(기본 = 창에 맞춤)
        ox = _panX + ox * _zoom; oy = _panY + oy * _zoom; k *= _zoom;
        Point P(double x, double y) => new(ox + (x - x0) * k, oy + (y1 - y) * k);
        double dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }

        // 채움 먼저 → 선 → 글자
        foreach (var it in list.Items)
        {
            if (it.Kind != DrawKind.Fill || it.Pts.Count < 3) continue;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(P(it.Pts[0].X, it.Pts[0].Y), true, true);
                for (int i = 1; i < it.Pts.Count; i++) g.LineTo(P(it.Pts[i].X, it.Pts[i].Y), true, false);
            }
            if (it.Pattern == "SKY")
            {
                // 하늘: 창 위 끝(짙은 하늘색) → 지표(옅은 색) — 창 크기 · 확대와 관계없이 지표 위를 다 채운다
                double yh = P(0, 0).Y;
                var sky = new LinearGradientBrush(Color.FromRgb(0x9C, 0xC8, 0xEE), Color.FromRgb(0xEA, 0xF4, 0xFB), new Point(0, Math.Min(0, yh - 1)), new Point(0, yh)) { MappingMode = BrushMappingMode.Absolute };
                dc.DrawRectangle(sky, null, new Rect(0, 0, w, Math.Max(0, Math.Min(h, yh))));
                continue;
            }
            Brush br = it.Pattern.StartsWith("T:") ? Texture(it.Pattern, Dark) : it.Pattern.StartsWith('#') && it.Pattern.Length == 7 && int.TryParse(it.Pattern.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
                ? new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))     // «#RRGGBB» = 그 색(지층 창의 층 띠)
                : it.Pattern switch
            {
                "SOLID" => new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C)),
                "GRAVEL" => new SolidColorBrush(Color.FromRgb(0xDC, 0xD2, 0xB8)),
                "CONC" => new SolidColorBrush(Color.FromRgb(0xC8, 0xCE, 0xD2)),
                _ => new SolidColorBrush(Color.FromRgb(0xF1, 0xE6, 0xC0)),     // 모래
            };
            dc.DrawGeometry(br, null, geo);
            foreach (var (hx, hy, hr) in it.Holes) dc.DrawEllipse(Dark ? PipeUi.View : Brushes.White, null, P(hx, hy), hr * k, hr * k);
        }
        foreach (var it in list.Items)
        {
            if (it.Kind is DrawKind.Fill or DrawKind.Text) continue;
            var (c, dash) = StyleOf(it.Layer);
            var pen = new Pen(new SolidColorBrush(c), it.Layer is Lay.Trench or Lay.Shore or Lay.Pipe ? 1.8 : it.Layer is Lay.Hatch or Lay.Pave ? 0.7 : 1.0) { LineJoin = PenLineJoin.Round };
            if (dash) pen.DashStyle = new DashStyle(new double[] { 5, 3 }, 0);
            if (it.Kind == DrawKind.Circle) { dc.DrawEllipse(null, pen, P(it.Pts[0].X, it.Pts[0].Y), it.R * k, it.R * k); continue; }
            for (int i = 0; i + 1 < it.Pts.Count; i++) dc.DrawLine(pen, P(it.Pts[i].X, it.Pts[i].Y), P(it.Pts[i + 1].X, it.Pts[i + 1].Y));
            if (it.Closed && it.Pts.Count > 2) dc.DrawLine(pen, P(it.Pts[^1].X, it.Pts[^1].Y), P(it.Pts[0].X, it.Pts[0].Y));
        }
        var placed = new List<Rect>();
        _hits.Clear();
        foreach (var it in list.Items)
        {
            if (it.Kind != DrawKind.Text || string.IsNullOrEmpty(it.Text)) continue;
            // ★[JACK 1202 «확대 · 축소해도 라벨 크기는 고정»] 글씨는 창에 맞춘 크기 그대로 — 휠로 키워도 그림만 커진다
            double size = it.H * k / _zoom * 1.25;
            if (!double.IsFinite(size) || size < 2.5 || size > 400) continue;     // 값이 이상하거나 점처럼 작은 글자는 뺀다
            size = Math.Max(size, it.Layer == TrenchSketch.Tag ? 7.5 : MinText);          // 넓거나 깊은 단면(하천 · 가시설)은 그림이 줄어 글자가 안 읽힌다 → 읽을 만한 크기로
            var (c, _) = StyleOf(it.Layer);
            bool tag = it.Layer == TrenchSketch.Tag;
            if (tag) size = Math.Min(size, 13);                                   // 이름표는 작게
            var ft = new FormattedText(it.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, it.Layer == Lay.Title ? PipeUi.FaceBold : Face, size, new SolidColorBrush(c), dpi);
            if (Interactive && it.Layer == Lay.Title)
            {
                // ★[JACK 1202 «제목은 확대 · 축소와 관계없이 왼쪽 위에 고정»] 예시 그림의 제목은 그림을 따라가지 않는다
                // ★[JACK 1202 «너무 멋이 없으니 텍스트 상자로 꾸며»] 어두운 둥근 상자 + 청록 띠 · 이름은 굵은 청록, 방식은 옅은 글
                int cutAt = it.Text.IndexOf(" — ", StringComparison.Ordinal);
                string tName = cutAt > 0 ? it.Text[..cutAt] : it.Text, tKind = cutAt > 0 ? it.Text[(cutAt + 3)..] : "";
                var f1 = new FormattedText(tName, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, PipeUi.FaceBold, 14.5, PipeUi.Accent, dpi);
                var f2 = new FormattedText(tKind, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, 12.5, PipeUi.Ink, dpi);
                double gap = tKind.Length > 0 ? 10 : 0, bw2 = 14 + f1.Width + gap + (tKind.Length > 0 ? 1 + gap + f2.Width : 0) + 14, bh2 = 34;
                var card = new Rect(10, 10, bw2, bh2);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xF0, 0x22, 0x24, 0x27)), new Pen(PipeUi.Line, 1), card, 7, 7);
                dc.DrawRoundedRectangle(PipeUi.Accent, null, new Rect(card.X + 6, card.Y + 9, 3, bh2 - 18), 1.5, 1.5);
                double tx0 = card.X + 16;
                dc.DrawText(f1, new Point(tx0, card.Y + (bh2 - f1.Height) / 2));
                if (tKind.Length > 0)
                {
                    double sx = tx0 + f1.Width + gap;
                    dc.DrawRectangle(PipeUi.Line, null, new Rect(sx, card.Y + 10, 1, bh2 - 20));
                    dc.DrawText(f2, new Point(sx + 1 + gap, card.Y + (bh2 - f2.Height) / 2));
                }
                continue;
            }
            var p = P(it.Pts[0].X, it.Pts[0].Y);
            double dx = it.Align == 1 ? -ft.Width * 0.5 : it.Align == 2 ? -ft.Width : 0;
            double dy = it.VAlign == 1 ? -ft.Height * 0.5 : -ft.Baseline;
            if (Interactive && it.Key.Length > 0)
            {
                // 눌러 고칠 수 있는 치수 = 둥근 상자(흰 바탕 · 청색 테) — 눌린 자리를 알 수 있게 화면 자리를 적어 둔다
                var chip = new Rect(p.X + dx - 6, p.Y + dy - 2, ft.Width + 12, ft.Height + 4);
                var ink = new FormattedText(it.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, ChipPen.Brush, dpi);
                if (Math.Abs(it.Rot) > 0.01)
                {
                    var rt = new RotateTransform(-it.Rot, p.X, p.Y);
                    dc.PushTransform(rt);
                    dc.DrawRoundedRectangle(ChipFill, ChipPen, chip, 5, 5);
                    dc.DrawText(ink, new Point(p.X + dx, p.Y + dy));
                    dc.Pop();
                    _hits.Add((rt.TransformBounds(chip), it.Key));
                }
                else
                {
                    dc.DrawRoundedRectangle(ChipFill, ChipPen, chip, 5, 5);
                    dc.DrawText(ink, new Point(p.X + dx, p.Y + dy));
                    _hits.Add((chip, it.Key));
                }
                continue;
            }
            if (Math.Abs(it.Rot) > 0.01)
            {
                dc.PushTransform(new RotateTransform(-it.Rot, p.X, p.Y));
                if (tag) dc.DrawRoundedRectangle(TagBack, null, new Rect(p.X + dx - 3, p.Y + dy, ft.Width + 6, ft.Height), 3, 3);
                dc.DrawText(ft, new Point(p.X + dx, p.Y + dy));
                dc.Pop();
                continue;
            }
            if (tag)
            {
                // 재료 무늬 위에서도 읽히게 옅은 바탕을 깐다
                dc.DrawRoundedRectangle(TagBack, null, new Rect(p.X + dx - 3, p.Y + dy, ft.Width + 6, ft.Height), 3, 3);
                dc.DrawText(ft, new Point(p.X + dx, p.Y + dy));
                continue;
            }
            var box = new Rect(p.X + dx, p.Y + dy, ft.Width, ft.Height);
            if (it.Layer == Lay.Text)
            {
                // 글자를 키우면(MinText) 줄 간격이 그대로라 측점 · GH · IL · 토피 줄이 겹친다 → 앞 줄 아래로 민다(눈금 숫자는 자리가 값이라 안 민다)
                for (int tries = 0; tries < 8; tries++)
                {
                    int hit = placed.FindIndex(q => q.IntersectsWith(box) && Math.Min(q.Bottom, box.Bottom) - Math.Max(q.Top, box.Top) > 2.5);
                    if (hit < 0) break;
                    box.Y = placed[hit].Bottom - 2.0;
                }
                placed.Add(box);
            }
            dc.DrawText(ft, box.TopLeft);
        }
    }
}
