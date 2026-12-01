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
        [Lay.Hatch] = (Color.FromRgb(0xB4, 0xB4, 0xB4), false),
        [Lay.Pave] = (Color.FromRgb(0x80, 0x80, 0x80), false),
        [Lay.Dim] = (Color.FromRgb(0xC8, 0x28, 0x28), false),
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
        [Lay.Text] = PipeUi.InkColor, [Lay.Leader] = PipeUi.InkColor, [Lay.Dim] = Color.FromRgb(0xFF, 0x9C, 0x8C), [Lay.Title] = PipeUi.AccentColor,
        [Lay.Hatch] = Color.FromRgb(0x7C, 0x80, 0x84), [Lay.Pave] = Color.FromRgb(0x6C, 0x70, 0x74), [Lay.Strata] = Color.FromRgb(0xA0, 0xA6, 0xAB),
        [Lay.Warn] = Color.FromRgb(0xFF, 0x8A, 0x7C), [TrenchSketch.Steel] = Color.FromRgb(0x3A, 0x44, 0x54),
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

    /// <summary>재료 질감 붓: 바탕색 위에 작은 무늬를 깐 타일. 짙기(alpha)가 낮으면 흰 바탕과 섞어 옅게.</summary>
    private static Brush Texture(string key)
    {
        if (_tex.TryGetValue(key, out var hit)) return hit;
        var p = key.Split(':');
        string kind = p.Length > 1 ? p[1] : "";
        double alpha = p.Length > 2 && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ? Math.Clamp(a, 0.1, 1) : 1;
        Color Mix(uint rgb) { byte r = (byte)(rgb >> 16), g = (byte)(rgb >> 8), b = (byte)rgb; return Color.FromRgb((byte)(255 - (255 - r) * alpha), (byte)(255 - (255 - g) * alpha), (byte)(255 - (255 - b) * alpha)); }
        (uint Bg, uint Fg, string Mark) = kind switch
        {
            "ASP1" => (0x7B8083u, 0x5E6367u, "dots"),
            "ASP2" => (0x9DA2A5u, 0x7C8185u, "dots"),
            "CONC" => (0xD3D7DAu, 0x9AA1A6u, "tri"),
            "BLOCK" => (0xD2B4A6u, 0xA8887Au, "brick"),
            "SAND" => (0xF4E9C4u, 0xCDBB82u, "fine"),
            "BED" => (0xEAD79Fu, 0xBFA968u, "fine"),
            "GRAVEL" => (0xD9CBA9u, 0x9C8C66u, "stone"),
            "FROST" => (0xCFD3BFu, 0x8F9678u, "stone2"),
            "SOIL" => (0xECE4D6u, 0xB9AA92u, "hatch"),
            "NATIVE" => (0xF3EFE7u, 0xD2C8B6u, "hatch2"),
            "STEEL" => (0x8E99AAu, 0xB9C2CFu, "shine"),
            "WOOD" => (0xC39A66u, 0x9A7445u, "grain"),
            _ => (0xE6E6E6u, 0xC0C0C0u, "fine"),
        };
        const double T = 16;
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(new SolidColorBrush(Mix(Bg)), null, new Rect(0, 0, T, T));
            var fg = new SolidColorBrush(Mix(Fg));
            var pen = new Pen(fg, 0.9);
            switch (Mark)
            {
                case "dots":
                    foreach (var (x, y, r) in new[] { (3.0, 4.0, 0.9), (11.0, 2.5, 0.7), (7.5, 9.0, 1.0), (13.5, 12.0, 0.8), (2.5, 13.0, 0.7) }) dc.DrawEllipse(fg, null, new Point(x, y), r, r);
                    break;
                case "fine":
                    foreach (var (x, y) in new[] { (2.0, 3.0), (9.0, 1.5), (13.0, 6.0), (5.5, 8.0), (11.0, 11.5), (3.0, 13.5), (15.0, 14.0) }) dc.DrawEllipse(fg, null, new Point(x, y), 0.55, 0.55);
                    break;
                case "tri":
                    foreach (var (x, y) in new[] { (4.0, 4.0), (12.0, 11.0) })
                    {
                        var sg = new StreamGeometry();
                        using (var c = sg.Open()) { c.BeginFigure(new Point(x, y - 1.8), false, true); c.LineTo(new Point(x + 1.8, y + 1.4), true, false); c.LineTo(new Point(x - 1.8, y + 1.4), true, false); }
                        dc.DrawGeometry(null, pen, sg);
                    }
                    dc.DrawEllipse(fg, null, new Point(11, 3), 0.6, 0.6); dc.DrawEllipse(fg, null, new Point(4, 12), 0.6, 0.6);
                    break;
                case "stone":
                    dc.DrawEllipse(null, pen, new Point(4, 4.5), 2.4, 1.8); dc.DrawEllipse(null, pen, new Point(11.5, 11), 2.6, 1.9); dc.DrawEllipse(fg, null, new Point(12, 3.5), 0.8, 0.8); dc.DrawEllipse(fg, null, new Point(4, 12.5), 0.8, 0.8);
                    break;
                case "stone2":
                    dc.DrawEllipse(null, pen, new Point(5, 5), 3.2, 2.4); dc.DrawEllipse(null, pen, new Point(12, 12), 2.0, 1.5); dc.DrawEllipse(fg, null, new Point(12.5, 4), 0.6, 0.6);
                    break;
                case "hatch":
                    dc.DrawLine(pen, new Point(2, 6), new Point(5, 3)); dc.DrawLine(pen, new Point(10, 13), new Point(13, 10)); dc.DrawEllipse(fg, null, new Point(12, 4), 0.5, 0.5); dc.DrawEllipse(fg, null, new Point(4, 12), 0.5, 0.5);
                    break;
                case "hatch2":
                    dc.DrawLine(pen, new Point(0, 16), new Point(16, 0));
                    break;
                case "brick":
                    dc.DrawLine(pen, new Point(0, 8), new Point(16, 8)); dc.DrawLine(pen, new Point(8, 0), new Point(8, 8)); dc.DrawLine(pen, new Point(0, 8), new Point(0, 16)); dc.DrawLine(pen, new Point(0, 0.4), new Point(16, 0.4));
                    break;
                case "shine":
                    dc.DrawLine(new Pen(fg, 1.2), new Point(0, 12), new Point(12, 0));
                    break;
                case "grain":
                    dc.DrawLine(pen, new Point(0, 5), new Point(16, 5)); dc.DrawLine(pen, new Point(0, 11), new Point(16, 11));
                    break;
            }
        }
        var br = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, T, T), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, T, T), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        br.Freeze();
        return _tex[key] = br;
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
        double k = Math.Min((w - 2 * pad) / bw, (h - 2 * pad) / bh);
        double ox = pad + ((w - 2 * pad) - bw * k) * 0.5, oy = pad + ((h - 2 * pad) - bh * k) * 0.5;
        Point P(double x, double y) => new(ox + (x - x0) * k, oy + (y1 - y) * k);
        double dpi = 1.0;
        try { dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { }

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
            Brush br = it.Pattern.StartsWith("T:") ? Texture(it.Pattern) : it.Pattern.StartsWith('#') && it.Pattern.Length == 7 && int.TryParse(it.Pattern.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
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
        foreach (var it in list.Items)
        {
            if (it.Kind != DrawKind.Text || string.IsNullOrEmpty(it.Text)) continue;
            double size = it.H * k * 1.25;
            if (!double.IsFinite(size) || size < 2.5 || size > 400) continue;     // 값이 이상하거나 점처럼 작은 글자는 뺀다
            size = Math.Max(size, it.Layer == TrenchSketch.Tag ? 7.5 : MinText);          // 넓거나 깊은 단면(하천 · 가시설)은 그림이 줄어 글자가 안 읽힌다 → 읽을 만한 크기로
            var (c, _) = StyleOf(it.Layer);
            bool tag = it.Layer == TrenchSketch.Tag;
            if (tag) size = Math.Min(size, 13);                                   // 이름표는 작게
            var ft = new FormattedText(it.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, it.Layer == Lay.Title ? PipeUi.FaceBold : Face, size, new SolidColorBrush(c), dpi);
            var p = P(it.Pts[0].X, it.Pts[0].Y);
            double dx = it.Align == 1 ? -ft.Width * 0.5 : it.Align == 2 ? -ft.Width : 0;
            double dy = it.VAlign == 1 ? -ft.Height * 0.5 : -ft.Baseline;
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
