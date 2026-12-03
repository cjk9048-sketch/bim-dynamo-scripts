using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 스샷 «버튼들 해상도가 너무 떨어지니 새로 고화질로 똑같은 모양으로 새로 작성»]
/// EPANET 도구줄 아이콘 26개를 같은 모양의 선 그림(벡터)으로 다시 그린 것 — 점 그림(16×16)을 키운 것이 아니라서 어떤 화면 배율에서도 또렷하다.
/// 16×16 칸 위에 그린다. 선 색은 리본의 밝기에 맞춘다(어두운 리본 = 밝은 선). 색(노란 폴더 · 번개 · 빨간 물음표 …)은 원본을 따랐다.
/// </summary>
internal static class EpaIcons
{
    private static readonly Dictionary<string, ImageSource> _cache = new();

    internal static ImageSource Get(string name, bool dark, double scale = 1)
    {
        string key = name + (dark ? "|d" : "|l") + "|" + scale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_cache.TryGetValue(key, out var hit)) return hit;
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 16 * scale, 16 * scale));      // 그림의 크기를 못 박는다(16 × 배율)
            dc.PushTransform(new ScaleTransform(scale, scale));
            Draw(dc, name, dark);
            dc.Pop();
        }
        g.Freeze();
        var img = new DrawingImage(g);
        img.Freeze();
        return _cache[key] = img;
    }

    private static SolidColorBrush B(byte r, byte gr, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, gr, b)); x.Freeze(); return x; }
    private static Pen P(Brush b, double w) { var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

    private static void Draw(DrawingContext dc, string name, bool dark)
    {
        Brush ink = dark ? B(0xE6, 0xEA, 0xEE) : B(0x14, 0x18, 0x1C);
        Brush paper = dark ? B(0x4A, 0x52, 0x5A) : B(0xFF, 0xFF, 0xFF);
        Brush yellow = B(0xFF, 0xD2, 0x1E), yellowDk = B(0xB8, 0x8E, 0x00), olive = B(0x8A, 0x8A, 0x2E), gray = B(0xA8, 0xB0, 0xB8), red = B(0xFF, 0x3B, 0x30), blue = B(0x3D, 0x7B, 0xFF);
        var pen = P(ink, 1.0); var thin = P(ink, 0.7); var bold = P(ink, 2.0);

        void L(Pen p, params double[] xy) { for (int i = 0; i + 3 < xy.Length; i += 2) dc.DrawLine(p, new Point(xy[i], xy[i + 1]), new Point(xy[i + 2], xy[i + 3])); }
        void Poly(Brush? fill, Pen? p, params double[] xy)
        {
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), fill != null, true);
                for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(fill, p, geo);
        }
        void R(Brush? fill, Pen? p, double x, double y, double w, double h, double rad = 0) => dc.DrawRoundedRectangle(fill, p, new Rect(x, y, w, h), rad, rad);
        void E(Brush? fill, Pen? p, double cx, double cy, double rx, double ry) => dc.DrawEllipse(fill, p, new Point(cx, cy), rx, ry);
        void T(string s, Brush b, double size, double x, double y, string font = "Segoe UI", bool isBold = true)
        {
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font), FontStyles.Normal, isBold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, b, 1.0);
            dc.DrawText(ft, new Point(x - ft.Width / 2, y - ft.Height / 2));
        }
        void Lens(bool plus)
        {
            E(null, pen, 6.5, 6.5, 4.6, 4.6);
            L(bold, 10.2, 10.2, 14.2, 14.2);
            L(pen, 4.3, 6.5, 8.7, 6.5);
            if (plus) L(pen, 6.5, 4.3, 6.5, 8.7);
        }

        switch (name)
        {
            // ── Standard
            case "std_00":   // New — 귀가 접힌 종이
                Poly(paper, pen, 3.5, 1.5, 9.5, 1.5, 12.5, 4.5, 12.5, 14.5, 3.5, 14.5);
                L(pen, 9.5, 1.5, 9.5, 4.5, 12.5, 4.5);
                break;
            case "std_01":   // Open — 열린 폴더 + 화살
                Poly(yellowDk, pen, 1.5, 13.5, 1.5, 4.5, 5.5, 4.5, 6.8, 6, 12, 6, 12, 7.5);
                Poly(yellow, pen, 1.5, 13.5, 4, 7.5, 15, 7.5, 12.5, 13.5);
                L(thin, 9, 3.2, 11, 1.6, 13.2, 2.8);
                L(thin, 13.4, 1.2, 13.2, 2.9, 11.6, 3.2);
                break;
            case "std_02":   // Save — 디스켓
                R(olive, pen, 2, 2, 12, 12, 0.6);
                R(gray, null, 4.5, 2.5, 7, 4.8);
                R(B(0x1C, 0x1C, 0x1C), null, 4.8, 9.2, 6.4, 4.8);
                R(B(0xF0, 0xF0, 0xF0), null, 8.6, 10, 1.6, 3.2);
                break;
            case "std_03":   // Print — 프린터
                Poly(paper, pen, 5, 1.5, 11, 1.5, 11, 6, 5, 6);
                R(gray, pen, 2, 6, 12, 5.5, 0.8);
                Poly(paper, pen, 4.5, 9.5, 11.5, 9.5, 12.5, 14.5, 3.5, 14.5);
                L(P(yellow, 1.2), 10.5, 8, 12, 8);
                break;
            case "std_04":   // Copy — 겹친 두 장
                R(paper, pen, 2, 1.5, 7.5, 9);
                L(thin, 3.5, 4, 8, 4); L(thin, 3.5, 6, 6, 6);
                R(paper, P(blue, 1.0), 6.5, 6, 7.5, 8.5);
                L(P(blue, 0.7), 8, 8.5, 12.5, 8.5); L(P(blue, 0.7), 8, 10.5, 12.5, 10.5); L(P(blue, 0.7), 8, 12.5, 12.5, 12.5);
                break;
            case "std_05":   // Delete — 가위표
                L(bold, 3, 3, 13, 13); L(bold, 13, 3, 3, 13);
                break;
            case "std_06":   // Find — 쌍안경
                R(ink, null, 2.6, 2.5, 3.6, 7, 0.8); R(ink, null, 9.8, 2.5, 3.6, 7, 0.8);
                R(ink, null, 6.2, 5.5, 3.6, 3);
                E(ink, null, 4.4, 11, 3.2, 3.4); E(ink, null, 11.6, 11, 3.2, 3.4);
                break;
            case "std_07":   // Run — 번개
                Poly(yellow, pen, 9.5, 1, 3.5, 9, 7.2, 9, 5.2, 15, 12.8, 6.4, 8.8, 6.4, 11.2, 1);
                break;
            case "std_08":   // Query — 빨간 물음표 + 파란 중괄호 + 점
                T("?", red, 12.5, 4, 7.8);
                T("{", blue, 13.5, 9.2, 7.2, "Segoe UI", false);
                foreach (double y in new[] { 2.5, 5.5, 8.5, 11.5 }) R(ink, null, 12.2, y, 2, 2);
                break;
            case "std_09":   // Graph — 그래프
                R(paper, P(gray, 0.8), 1.5, 2, 13, 12);
                L(thin, 3.5, 3, 3.5, 12.5, 14, 12.5);
                L(P(red, 1.0), 3.5, 10, 6, 7, 8.5, 9.5, 11, 5, 13.5, 6.5);
                L(P(blue, 1.0), 3.5, 7, 6, 9.5, 8.5, 5.5, 11, 8.5, 13.5, 4);
                break;
            case "std_10":   // Table — 표
                R(paper, pen, 1.5, 2, 13, 12);
                R(blue, null, 1.5, 2, 13, 3);
                L(thin, 1.5, 8, 14.5, 8); L(thin, 1.5, 11, 14.5, 11); L(thin, 1.5, 5, 14.5, 5);
                L(thin, 5.8, 5, 5.8, 14); L(thin, 10.2, 5, 10.2, 14);
                break;
            case "std_11":   // Options — 설정표를 짚는 손
                R(paper, pen, 2, 4.5, 9.5, 10);
                L(thin, 3.8, 7.5, 5, 8.8, 7, 6.5); L(thin, 3.8, 11, 5, 12.3, 7, 10);
                L(thin, 8, 8, 10, 8); L(thin, 8, 11.5, 10, 11.5);
                Poly(gray, pen, 9.5, 1.5, 15, 1.5, 15, 6.5, 12.5, 8.5, 8.5, 4.5);
                break;

            // ── Map
            case "map_00":   // Select Object — 속이 찬 화살
                Poly(ink, pen, 3.5, 1.5, 3.5, 13, 6.4, 10.2, 8.6, 14.8, 10.6, 13.8, 8.4, 9.4, 12.4, 9.4);
                break;
            case "map_01":   // Select Vertex — 속이 빈 화살
                Poly(null, pen, 3, 1.5, 3, 14.5, 13.5, 9);
                L(pen, 3, 9, 8, 9);
                break;
            case "map_02":   // Select Region — 꼭짓점이 네모인 다각형
                Poly(null, pen, 2.5, 13, 4.5, 4, 13, 3, 9, 8, 13.5, 13);
                foreach (var (x, y) in new[] { (2.5, 13.0), (4.5, 4.0), (13.0, 3.0), (9.0, 8.0), (13.5, 13.0) }) R(ink, null, x - 1.3, y - 1.3, 2.6, 2.6);
                break;
            case "map_03":   // Pan — 네 방향 화살
                L(pen, 8, 1.5, 8, 14.5); L(pen, 1.5, 8, 14.5, 8);
                L(pen, 6, 3.5, 8, 1.5, 10, 3.5); L(pen, 6, 12.5, 8, 14.5, 10, 12.5);
                L(pen, 3.5, 6, 1.5, 8, 3.5, 10); L(pen, 12.5, 6, 14.5, 8, 12.5, 10);
                break;
            case "map_04": Lens(true); break;      // Zoom In
            case "map_05": Lens(false); break;     // Zoom Out
            case "map_06":   // Full Extent — 네모 + 네 귀의 바깥 화살
                R(null, pen, 4.8, 4.8, 6.4, 6.4);
                L(pen, 4, 4, 1.5, 1.5); L(pen, 1.5, 3.8, 1.5, 1.5, 3.8, 1.5);
                L(pen, 12, 4, 14.5, 1.5); L(pen, 12.2, 1.5, 14.5, 1.5, 14.5, 3.8);
                L(pen, 4, 12, 1.5, 14.5); L(pen, 1.5, 12.2, 1.5, 14.5, 3.8, 14.5);
                L(pen, 12, 12, 14.5, 14.5); L(pen, 12.2, 14.5, 14.5, 14.5, 14.5, 12.2);
                break;
            case "map_07":   // Add Junction — 동그라미
                E(null, pen, 8, 8, 5.6, 5.6);
                break;
            case "map_08":   // Add Reservoir — 수면이 있는 네모
                R(null, pen, 2, 4, 12, 9.5);
                L(pen, 2, 7, 14, 7); L(pen, 5, 10, 11, 10);
                break;
            case "map_09":   // Add Tank — 넓은 머리 + 좁은 몸
                R(null, pen, 2, 2.5, 12, 5.5, 1.2);
                R(null, pen, 4, 8, 8, 6);
                break;
            case "map_10":   // Add Pipe — 양 끝에 턱이 있는 선
                L(pen, 1.5, 8, 14.5, 8); L(pen, 1.5, 5.5, 1.5, 10.5); L(pen, 14.5, 5.5, 14.5, 10.5);
                break;
            case "map_11":   // Add Pump — 동그란 몸 + 토출구
                {
                    var geo = new StreamGeometry();
                    using (var c = geo.Open())
                    {
                        c.BeginFigure(new Point(6.5, 4.5), false, false);
                        c.LineTo(new Point(14.5, 4.5), true, true);
                        c.LineTo(new Point(14.5, 8.2), true, true);
                        c.LineTo(new Point(11, 8.2), true, true);
                        c.ArcTo(new Point(6.5, 4.5), new Size(4.6, 4.6), 0, true, SweepDirection.Clockwise, true, true);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, pen, geo);
                }
                break;
            case "map_12":   // Add Valve — 나비넥타이
                L(pen, 2.5, 3, 2.5, 13, 13.5, 3, 13.5, 13, 2.5, 3);
                break;
            case "map_13":   // Add Label — T
                T("T", ink, 15, 8, 7.6, "Times New Roman");
                break;
        }
    }
}
