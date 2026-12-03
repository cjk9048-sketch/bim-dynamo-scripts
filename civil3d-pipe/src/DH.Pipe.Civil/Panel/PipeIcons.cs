using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DH.Pipe.Civil;

/// <summary>
/// 리본 · 도킹 창 단추 그림. Autodesk 형을 안 쓰므로 화면 밖 그리기 도구(tools/uishot)에서도 그릴 수 있다.
/// ★[JACK 1203 «DH 관로의 아이콘들이 너무 별로 — 부지정지 애드인처럼 고퀄리티로»] 선 그림 → 부지정지의 그림 규칙으로 다시 그림:
///   · 32 격자 · 평면 채움 + 어두운 테두리 1px(꼭짓점은 .5 자리) · 입체는 면 두세 단의 밝기 차이로
///   · 종이 = 밝은 회색 + 접힌 귀 · 흙 = 갈색 · 풀 = 초록 · 관 = 파랑 · 지장물 = 주황 · 포장 = 회색
///   · 배지: 오른쪽 위 = 만들기(노랑 반짝) · 더하기(초록 +) / 오른쪽 아래 = 지우기(빨강 ×) · 보내기(→) · 가져오기(↓)
///   · 어두운 리본 · 밝은 리본 둘 다에서 보이게 — 밝은 면엔 어두운 테두리, 선엔 어두운 테(halo)
///   · 단추마다 제 그림(예전에는 단추 16개가 그림 6개를 돌려 썼다)
/// </summary>
internal static class PipeIcons
{
    /// <summary>그림 이름들(화면 밖 그리기 도구가 한 장에 모아 그린다).</summary>
    internal static readonly string[] All =
    {
        "ground", "groundin", "dxf", "shp", "obstdraw", "obstsel", "obst", "route", "routedraw", "pl2route",
        "pipe", "station", "ipmove", "ipadd", "ipdel", "branch", "valve", "pave", "zone", "profsheet",
        "xsec", "epanet", "info", "panel", "refresh", "toplan", "coord", "inp", "off", "check",
        "del", "pick", "sheet", "surf", "profile", "guide", "method", "strata", "xlsx", "cube", "crit", "sat", "groundcut",
    };

    private static readonly Dictionary<(string, int), ImageSource> _cache = new();

    /// <summary>단추 그림 — 코드로 그려 2배로 굽는다(높은 DPI 에서 안 흐리게). size 18 이하는 단순판.</summary>
    internal static ImageSource Glyph(string kind, int size)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue((kind, size), out var hit)) return hit;
            bool small = size <= 18;
            var k = new Ink(small);
            (Icons.TryGetValue(kind, out var draw) ? draw : Icons["info"])(k);
            var outer = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 32, 32)) };
            outer.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 32, 32))));
            outer.Children.Add(k.G);
            outer.Freeze();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawImage(new DrawingImage(outer), new Rect(0, 0, size, size));
            const double up = 2;
            var rtb = new RenderTargetBitmap((int)(size * up), (int)(size * up), 96 * up, 96 * up, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return _cache[(kind, size)] = rtb;
        }
    }

    // ── 색 ────────────────────────────────────────────────────────────────
    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static readonly Color White = C("#FFFFFF"), InkC = C("#2B3038");
    private static readonly Color Paper = C("#E8EAED"), PaperE = C("#7C8591"), Fold = C("#B8BFC8"), Grid = C("#C4CAD2");
    private static readonly Color ConcL = C("#E1E5EA"), Conc = C("#BAC3CE"), ConcD = C("#8E98A5"), ConcE = C("#56606C");
    private static readonly Color EarthL = C("#DEB07C"), Earth = C("#C48A50"), EarthD = C("#94612F"), EarthE = C("#66401C"), Rock = C("#8E8378");
    private static readonly Color Grass = C("#62BC57"), GrassD = C("#3E8F38"), GrassE = C("#2A652A");
    private static readonly Color Asphalt = C("#7D8692"), AsphaltE = C("#4A525C");
    private static readonly Color Blue = C("#4BA3E3"), BlueL = C("#A8D6F6"), BlueD = C("#2C7CC1"), BlueE = C("#1D5791");
    private static readonly Color Org = C("#F0932B"), OrgL = C("#FAC98A"), OrgE = C("#9A5408");
    private static readonly Color StarC = C("#FFC72C"), StarL = C("#FFF3C4"), StarE = C("#B57B00");
    private static readonly Color Ok = C("#46B94C"), OkE = C("#25702A"), Red = C("#E5483D"), RedE = C("#982016");
    private static readonly Color Cyan = C("#3CC8D8"), XlG = C("#2E9E5B"), XlE = C("#17603A");

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>그리는 판 — 한 아이콘의 그림 묶음 + 단순판 여부.</summary>
    private sealed class Ink
    {
        public readonly DrawingGroup G = new();
        public readonly bool Sm;
        public Ink(bool sm) { Sm = sm; }
        /// <summary>테두리 굵기 — 단순판은 2(줄이면 1px).</summary>
        public double E => Sm ? 2.0 : 1.0;
        private double W(double w) => Sm ? Math.Max(w, 2.0) : w;

        public static Geometry P(string d) { var g = Geometry.Parse("F1 " + d); g.Freeze(); return g; }
        private static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Pen Pn(Color c, double w, double[]? dash = null)
        {
            var p = new Pen(B(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (dash != null) { p.DashStyle = new DashStyle(dash, 0); p.DashCap = PenLineCap.Flat; p.StartLineCap = p.EndLineCap = PenLineCap.Flat; }
            p.Freeze();
            return p;
        }
        private void Add(Drawing d) => G.Children.Add(d);

        public void Fill(string d, Color c) => Fill(P(d), c);
        public void Fill(Geometry g, Color c) => Add(new GeometryDrawing(B(c), null, g));
        public void Shape(string d, Color c, Color e) => Shape(P(d), c, e);
        public void Shape(Geometry g, Color c, Color e, double? w = null) => Add(new GeometryDrawing(B(c), Pn(e, w ?? E), g));
        public void Edge(string d, Color e) => Add(new GeometryDrawing(null, Pn(e, E), P(d)));
        public void Line(string d, Color c, double w) => Line(P(d), c, w);
        public void Line(Geometry g, Color c, double w) => Add(new GeometryDrawing(null, Pn(c, W(w)), g));
        /// <summary>선 + 어두운 테 — 어두운 · 밝은 리본 둘 다에서 보이는 선.</summary>
        public void Halo(string d, Color core, Color halo, double w) { var g = P(d); Line(g, halo, W(w) + (Sm ? 2.4 : 1.8)); Line(g, core, w); }
        public void Dash(string d, Color c, double w, double on, double off) => Add(new GeometryDrawing(null, Pn(c, W(w), new[] { on, off }), P(d)));
    }

    private static Geometry Circle(double cx, double cy, double r) { var g = new EllipseGeometry(new Point(cx, cy), r, r); g.Freeze(); return g; }
    private static Geometry Oval(double cx, double cy, double rx, double ry) { var g = new EllipseGeometry(new Point(cx, cy), rx, ry); g.Freeze(); return g; }
    private static Geometry Box(double x, double y, double w, double h, double r = 0) { var g = new RectangleGeometry(new Rect(x, y, w, h), r, r); g.Freeze(); return g; }

    // ── 되풀이되는 조각 ───────────────────────────────────────────────────
    /// <summary>종이 한 장(오른쪽 위 접힌 귀).</summary>
    private static void Sheet(Ink k, double x0, double y0, double x1, double y1, double ear = 5)
    {
        k.Shape(Inv($"M{x0} {y0} H{x1 - ear} L{x1} {y0 + ear} V{y1} H{x0} Z"), Paper, PaperE);
        k.Shape(Inv($"M{x1 - ear} {y0} V{y0 + ear} H{x1} Z"), Fold, PaperE);
    }

    /// <summary>노랑 반짝 — 만들기(오른쪽 위).</summary>
    private static void Star(Ink k, double cx = 25.5, double cy = 6.5, double r = 6.2)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            for (int i = 0; i < 16; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 8, rr = i % 4 == 0 ? r : i % 2 == 0 ? r * 0.56 : r * 0.30;
                var p = new Point(cx + rr * Math.Cos(a), cy + rr * Math.Sin(a));
                if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, true, true);
            }
        }
        g.Freeze();
        k.Shape(g, StarC, StarE, k.Sm ? 1.6 : 0.8);
        k.Fill(Circle(cx, cy, r * 0.22), StarL);
    }

    /// <summary>초록 동그라미 + — 더하기.</summary>
    private static void Plus(Ink k, double cx = 25, double cy = 7)
    {
        k.Shape(Circle(cx, cy, 5.6), Ok, OkE);
        k.Line(Inv($"M{cx - 3} {cy} H{cx + 3} M{cx} {cy - 3} V{cy + 3}"), White, 2.0);
    }

    /// <summary>빨간 동그라미 × — 지우기 · 빼기.</summary>
    private static void Erase(Ink k, double cx = 25, double cy = 25, double r = 5.6)
    {
        k.Shape(Circle(cx, cy, r), Red, RedE);
        double d = r * 0.43;
        k.Line(Inv($"M{cx - d} {cy - d} L{cx + d} {cy + d} M{cx + d} {cy - d} L{cx - d} {cy + d}"), White, 1.8);
    }

    /// <summary>오른쪽으로 가는 막대 화살 — 보내기.</summary>
    private static void ArrowR(Ink k, double x0, double cy, double x1, double hs, double hh, double hl, Color f, Color e)
        => k.Shape(Inv($"M{x0} {cy - hs} H{x1 - hl} V{cy - hh} L{x1} {cy} L{x1 - hl} {cy + hh} V{cy + hs} H{x0} Z"), f, e);

    /// <summary>아래로 가는 막대 화살 — 가져오기.</summary>
    private static void ArrowD(Ink k, double cx, double y0, double y1, double hs, double hh, double hl, Color f, Color e)
        => k.Shape(Inv($"M{cx - hs} {y0} V{y1 - hl} H{cx - hh} L{cx} {y1} L{cx + hh} {y1 - hl} H{cx + hs} V{y0} Z"), f, e);

    /// <summary>마우스 화살표(끝 = x, y).</summary>
    private static void Cursor(Ink k, double x, double y, double s = 1)
        => k.Shape(Inv($"M{x} {y} V{y + 13 * s} L{x + 3.4 * s} {y + 9.8 * s} L{x + 5.6 * s} {y + 14.6 * s} L{x + 7.8 * s} {y + 13.6 * s} L{x + 5.6 * s} {y + 8.9 * s} H{x + 9.6 * s} Z"), White, InkC);

    /// <summary>땅(언덕) — 흙 면 + 풀 선.</summary>
    private static void Hill(Ink k)
    {
        k.Shape("M1.5 22 C6 13 10 11 14 16 C18 21 22 9 30.5 13 V29.5 H1.5 Z", Earth, EarthE);
        if (!k.Sm) k.Line("M4 26 C8 22 12 23 16 25 C20 27 25 22 28.5 23", EarthD, 1.0);
        k.Line("M1.5 22 C6 13 10 11 14 16 C18 21 22 9 30.5 13", GrassD, 2.2);
    }

    /// <summary>굽은 점 그립(작은 네모).</summary>
    private static void Grip(Ink k, double x, double y, double h = 2.2) => k.Shape(Box(x - h, y - h, 2 * h, 2 * h), White, InkC);

    /// <summary>노선(꺾은 파란 선 + 굽은 점).</summary>
    private static void Route(Ink k, string d, params (double X, double Y)[] grips)
    {
        k.Halo(d, Blue, BlueE, 2.2);
        if (!k.Sm) foreach (var (x, y) in grips) Grip(k, x, y, 1.8);
    }

    // ── 그림들 ────────────────────────────────────────────────────────────
    private static readonly Dictionary<string, Action<Ink>> Icons = new()
    {
        // 원지반 창: 풀 덮인 땅
        ["ground"] = k => Hill(k),

        // 원지반 가져오기: 땅 + 내려받는 화살
        ["groundin"] = k => { Hill(k); ArrowD(k, 24, 1.5, 13.5, 2.5, 5.5, 5.5, Blue, BlueE); },

        // 수치지도: 종이 위 등고선
        ["dxf"] = k =>
        {
            Sheet(k, 4.5, 2.5, 27.5, 29.5);
            k.Line("M8 22 C10 14 15 10 20 12 C24 14 24 21 19 24 C14 27 9 26 8 22 Z", EarthD, 1.4);
            k.Line("M12 21 C13 17 16 15 18.5 16.5 C20.5 18 19.5 21 17 22 C14.5 23 12.5 23 12 21 Z", Earth, 1.4);
        },

        // SHP 가져오기: 종이 위 선 · 점 + 내려받는 화살
        ["shp"] = k =>
        {
            Sheet(k, 2.5, 4.5, 23.5, 29.5);
            k.Line("M6 24 L11 15 L17 20 L20 12", BlueD, 1.6);
            if (!k.Sm) foreach (var (x, y) in new[] { (6.0, 24.0), (11, 15), (17, 20), (20, 12) }) k.Shape(Circle(x, y, 1.6), White, BlueE);
            ArrowD(k, 25, 1.5, 13.5, 2.5, 5.5, 5.5, Ok, OkE);
        },

        // 지장물 그리기: 땅속 주황 관 + 만들기
        ["obstdraw"] = k =>
        {
            k.Shape("M1.5 9.5 H30.5 V29.5 H1.5 Z", Earth, EarthE);
            k.Line("M1.5 9.5 H30.5", GrassD, 2.2);
            k.Shape("M1.5 17.5 H30.5 V23.5 H1.5 Z", Org, OrgE);
            if (!k.Sm) k.Line("M3 19.5 H29", OrgL, 1.0);
            Star(k, 25, 7, 6);
        },

        // 지장물 고르기: 주황 선을 짚는 화살표
        ["obstsel"] = k =>
        {
            k.Halo("M2 10 L12 7 L22 13 L30 9", Org, OrgE, 2.4);
            k.Dash("M2 22 L12 19 L22 25 L30 21", ConcD, 1.6, 2.5, 2);
            Cursor(k, 13, 12, 1.15);
        },

        // 지장물 찍기: 관 단면 + 십자
        ["obst"] = k =>
        {
            k.Shape(Circle(16, 16, 9), Org, OrgE);
            k.Shape(Circle(16, 16, 5), OrgL, OrgE);
            k.Line("M16 2 V9 M16 23 V30 M2 16 H9 M23 16 H30", InkC, 1.6);
        },

        // 평면도 창: 종이 위 노선
        ["route"] = k =>
        {
            Sheet(k, 1.5, 4.5, 30.5, 27.5);
            if (!k.Sm) k.Line("M2.5 12 H25 M2.5 20 H29.5 M10 5.5 V26.5 M20 5.5 V26.5", Grid, 1.0);
            Route(k, "M4 23 L11 11 L20 19 L27.5 9", (11, 11), (20, 19));
        },

        // 노선 그리기: 노선 + 만들기
        ["routedraw"] = k =>
        {
            Route(k, "M3 27 L10 14 L19 22 L24 14", (3, 27), (10, 14), (19, 22));
            Star(k, 25, 7, 6.4);
        },

        // 폴리선 → 노선: 회색 점선이 파란 노선으로
        ["pl2route"] = k =>
        {
            k.Dash("M2 13 L9 4 L17 10 L23 3", ConcL, 2.0, 3, 2);
            ArrowD(k, 26, 5, 15, 1.8, 4.2, 4.5, Ok, OkE);
            Route(k, "M2 28 L10 18 L19 25 L30 19", (10, 18), (19, 25));
        },

        // 관 바꾸기: 관 한 토막(옆에서 본 원통)
        ["pipe"] = k =>
        {
            k.Shape("M7 8.5 H25 V23.5 H7 Z", Blue, BlueE);
            k.Fill("M7 10 H25 V13 H7 Z", BlueL);
            k.Shape(Oval(25, 16, 4, 7.5), BlueD, BlueE);
            k.Shape(Oval(7, 16, 4, 7.5), BlueL, BlueE);
            k.Fill(Oval(7, 16, 2, 4.6), InkC);
        },

        // 측점 더하기: 노선 위 측점 눈금 + 더하기
        ["station"] = k =>
        {
            k.Halo("M2 22 H30", Blue, BlueE, 2.2);
            k.Line("M7 17.5 V26.5 M16 15 V29 M25 17.5 V26.5", InkC, 1.6);
            k.Shape(Circle(16, 22, 2.6), White, InkC);
            Plus(k, 24.5, 7.5);
        },

        // 굽은 점 옮기기: 굽은 점 + 옮기는 화살
        ["ipmove"] = k =>
        {
            k.Dash("M3 27 L12 12 L28 22", ConcL, 1.6, 2.5, 2);
            k.Halo("M3 27 L19 8 L28 22", Blue, BlueE, 2.2);
            ArrowR(k, 9, 5, 17, 1.4, 3.6, 4, Ok, OkE);
            Grip(k, 19, 8, 2.6);
        },

        // 굽은 점 더하기
        ["ipadd"] = k =>
        {
            k.Halo("M3 26 L15 15 L29 27", Blue, BlueE, 2.2);
            Grip(k, 15, 15, 2.6);
            Plus(k, 24.5, 7.5);
        },

        // 굽은 점 빼기
        ["ipdel"] = k =>
        {
            k.Dash("M3 20 L14 6 L29 14", ConcL, 1.6, 2.5, 2);
            k.Halo("M3 20 L29 14", Blue, BlueE, 2.2);
            Grip(k, 14, 6, 2.4);
            Erase(k, 24.5, 24.5);
        },

        // 분기 넣기: T 자 관
        ["branch"] = k =>
        {
            k.Shape("M12.5 2.5 H19.5 V14 H12.5 Z", BlueD, BlueE);
            k.Shape("M1.5 13.5 H30.5 V22.5 H1.5 Z", Blue, BlueE);
            k.Fill("M2.5 15 H29.5 V17 H2.5 Z", BlueL);
            k.Shape("M11 11.5 H21 V14.5 H11 Z", ConcL, ConcE);
            if (!k.Sm) k.Line("M5 25.5 H27 M24 23.5 L27 25.5 L24 27.5", ConcL, 1.2);
        },

        // 밸브 넣기: 관 위 나비 모양 밸브 + 손잡이
        ["valve"] = k =>
        {
            k.Shape("M1.5 17.5 H30.5 V23.5 H1.5 Z", Blue, BlueE);
            k.Shape("M7.5 13.5 L16 20.5 L7.5 27.5 Z", ConcL, ConcE);
            k.Shape("M24.5 13.5 L16 20.5 L24.5 27.5 Z", ConcL, ConcE);
            k.Line("M16 20 V8", ConcE, 2.0);
            k.Shape("M9.5 4.5 H22.5 V8.5 H9.5 Z", Red, RedE);
        },

        // 포장 구역: 포장 층(아스팔트 · 기층 · 흙)
        ["pave"] = k =>
        {
            k.Shape("M1.5 8.5 H30.5 V14.5 H1.5 Z", Asphalt, AsphaltE);
            k.Shape("M1.5 14.5 H30.5 V20.5 H1.5 Z", Conc, ConcE);
            k.Shape("M1.5 20.5 H30.5 V28.5 H1.5 Z", Earth, EarthE);
            if (!k.Sm) { k.Dash("M3 11.5 H29", White, 1.2, 4, 3); k.Line("M6 17.5 H8 M13 17.5 H15 M20 17.5 H22 M26 17.5 H28", ConcE, 1.0); }
        },

        // 현황 창: 위에서 본 도로 + 건물
        ["zone"] = k =>
        {
            k.Shape("M1.5 14.5 H30.5 V24.5 H1.5 Z", Asphalt, AsphaltE);
            k.Dash("M3 19.5 H29", White, 1.4, 4, 3);
            k.Shape("M4.5 3.5 H15.5 V11.5 H4.5 Z", ConcL, ConcE);
            k.Shape("M20.5 5.5 H28.5 V11.5 H20.5 Z", OrgL, OrgE);
            k.Line("M1.5 27.5 H30.5", GrassD, 2.0);
        },

        // 종평면도 창: 종이 — 위 평면(노선) · 아래 종단(지반 + 관)
        ["profsheet"] = k =>
        {
            Sheet(k, 1.5, 2.5, 30.5, 29.5);
            k.Line("M2.5 14.5 H29.5", PaperE, 1.0);
            k.Line("M4 11 L11 6 L19 11 L27 8", BlueD, 1.6);
            k.Line("M3.5 21 C8 17 12 18 16 20 C20 22 24 18 28.5 19", EarthD, 1.6);
            k.Line("M3.5 25.5 L15 26.5 L28.5 24", BlueD, 1.8);
        },

        // 횡단면도 창: 터파기 단면 + 관
        ["xsec"] = k =>
        {
            k.Shape("M1.5 6.5 H30.5 V29.5 H1.5 Z", Earth, EarthE);
            k.Shape("M7.5 6.5 H24.5 L21.5 27.5 H10.5 Z", EarthL, EarthE);
            k.Line("M1.5 6.5 H7.5 M24.5 6.5 H30.5", GrassD, 2.2);
            k.Shape(Circle(16, 22, 4.5), Blue, BlueE);
            k.Fill(Circle(16, 22, 2.2), White);
        },

        // EPANET 모드: 관망(배수지 · 절점 · 관)
        ["epanet"] = k =>
        {
            k.Halo("M7 8 L17 14 L27 9 M17 14 L13 25 L27 24 L27 9", ConcL, InkC, 1.6);
            k.Shape("M2.5 4.5 H11.5 V10.5 H2.5 Z", Blue, BlueE);
            k.Shape(Circle(17, 14, 3.2), Cyan, InkC);
            k.Shape(Circle(27, 9, 3.2), Ok, OkE);
            k.Shape(Circle(13, 25, 3.2), StarC, StarE);
            k.Shape(Circle(27, 24, 3.2), Red, RedE);
        },

        // 정보
        ["info"] = k =>
        {
            k.Shape(Circle(16, 16, 12.5), Blue, BlueE);
            k.Fill(Circle(16, 9.5, 2.2), White);
            k.Line("M16 15 V23.5", White, 3.2);
        },

        // 관로 창: 프로그램 창 + 오른쪽 도킹 칸
        ["panel"] = k =>
        {
            k.Shape("M1.5 4.5 H30.5 V27.5 H1.5 Z", Paper, PaperE);
            k.Shape("M1.5 4.5 H30.5 V9.5 H1.5 Z", ConcD, ConcE);
            k.Shape("M19.5 9.5 H30.5 V27.5 H19.5 Z", BlueL, BlueE);
            if (!k.Sm) k.Line("M22 13.5 H28 M22 17.5 H28 M22 21.5 H26", BlueE, 1.2);
        },

        // 다시 읽기: 도는 화살 둘
        ["refresh"] = k =>
        {
            k.Halo("M26 13 A10.5 10.5 0 0 0 7 10.5", Blue, BlueE, 3.0);
            k.Halo("M6 19 A10.5 10.5 0 0 0 25 21.5", Blue, BlueE, 3.0);
            k.Shape("M3.5 5 L4.5 14.5 L13 10.5 Z", Blue, BlueE);
            k.Shape("M28.5 27 L27.5 17.5 L19 21.5 Z", Blue, BlueE);
        },

        // 평면도로 관로 보내기: 관 → 종이
        ["toplan"] = k =>
        {
            Sheet(k, 12.5, 3.5, 30.5, 28.5);
            k.Line("M16 23 L21 14 L27 18", BlueD, 1.8);
            k.Shape("M1.5 12.5 H7 V19.5 H1.5 Z", Blue, BlueE);
            ArrowR(k, 5.5, 16, 18, 2.4, 5.4, 5.5, Ok, OkE);
        },

        // 좌표계: 지구 격자 + 좌표축
        ["coord"] = k =>
        {
            k.Shape(Circle(17.5, 14.5, 11), BlueL, BlueE);
            k.Line(Oval(17.5, 14.5, 4.8, 11), BlueE, 1.0);
            k.Line("M6.5 14.5 H28.5 M8.5 8.5 H26.5 M8.5 20.5 H26.5", BlueE, 1.0);
            k.Halo("M3.5 18 V28.5 H14", Red, RedE, 2.0);
            k.Shape("M3.5 14.5 L1 19.5 H6 Z", Red, RedE);
            k.Shape("M17.5 28.5 L12.5 26 V31 Z", Red, RedE);
        },

        // INP 생성: 글 적힌 종이 + 보내기
        ["inp"] = k =>
        {
            Sheet(k, 3.5, 2.5, 24.5, 29.5);
            k.Line("M7 10 H18 M7 14 H20.5 M7 18 H15", ConcE, 1.4);
            ArrowR(k, 14, 23.5, 30.5, 2.6, 5.8, 6, Blue, BlueE);
        },

        // 모드 끄기: 전원
        ["off"] = k =>
        {
            k.Shape(Circle(16, 16, 12.5), Red, RedE);
            k.Line("M11 11.5 A7 7 0 1 0 21 11.5", White, 2.6);
            k.Line("M16 7.5 V16", White, 2.6);
        },

        // 확인 · 측점: 초록 동그라미 체크
        ["check"] = k =>
        {
            k.Shape(Circle(16, 16, 12.5), Ok, OkE);
            k.Line("M9.5 16.5 L14 21 L22.5 11.5", White, 3.0);
        },

        // 지우기
        ["del"] = k => Erase(k, 16, 16, 12.5),

        // 고르기: 선을 짚는 화살표
        ["pick"] = k =>
        {
            k.Halo("M2 9 L14 5 L30 10", Blue, BlueE, 2.2);
            Cursor(k, 11, 10, 1.3);
        },

        // 도면화: 도곽(테두리 + 표제란) 안의 그림
        ["sheet"] = k =>
        {
            Sheet(k, 1.5, 4.5, 30.5, 27.5);
            k.Edge("M4.5 7.5 H24 M27.5 12 V24.5 H4.5 V7.5", ConcE);
            k.Shape("M17.5 19.5 H27.5 V24.5 H17.5 Z", Conc, ConcE);
            k.Line("M7 18 L12 12 L17 15 L23 10.5", BlueD, 1.8);
        },

        // 지표면
        ["surf"] = k =>
        {
            k.Shape("M1.5 20 L9 11 L15 16 L22 7 L30.5 15 V28.5 H1.5 Z", Grass, GrassE);
            k.Line("M9 11 L11 28 M22 7 L19 28 M15 16 L15 28", GrassE, 1.0);
        },

        // 종단
        ["profile"] = k =>
        {
            k.Shape("M1.5 14 C6 9 10 9 14 12 C18 15 23 8 30.5 10 V29.5 H1.5 Z", Earth, EarthE);
            k.Line("M1.5 14 C6 9 10 9 14 12 C18 15 23 8 30.5 10", GrassD, 2.0);
            k.Halo("M2 21 L15 23.5 L30 19", Blue, BlueE, 2.2);
        },

        // 안내 · 기준: 표식 삼각형
        ["guide"] = k =>
        {
            k.Line("M2 24.5 H30", ConcL, 2.0);
            k.Shape("M9.5 7.5 H22.5 L16 21.5 Z", Org, OrgE);
        },

        // 공법: 흙막이를 세운 터파기
        ["method"] = k =>
        {
            k.Shape("M1.5 7.5 H30.5 V29.5 H1.5 Z", Earth, EarthE);
            k.Shape("M9.5 7.5 H22.5 V27.5 H9.5 Z", EarthL, EarthE);
            k.Shape("M7.5 4.5 H10.5 V28.5 H7.5 Z", Conc, ConcE);
            k.Shape("M21.5 4.5 H24.5 V28.5 H21.5 Z", Conc, ConcE);
            k.Line("M10.5 12 H21.5", ConcE, 2.0);
            k.Shape(Circle(16, 22.5, 3.6), Blue, BlueE);
        },

        // 지층: 세 겹 땅 + 시추공
        ["strata"] = k =>
        {
            k.Fill("M1.5 6.5 H30.5 V13 H1.5 Z", EarthL);
            k.Fill("M1.5 13 H30.5 V21 H1.5 Z", Earth);
            k.Fill("M1.5 21 H30.5 V29.5 H1.5 Z", Rock);
            k.Line("M1.5 13 H30.5 M1.5 21 H30.5", EarthE, 1.0);
            k.Edge("M1.5 6.5 H30.5 V29.5 H1.5 Z", EarthE);
            k.Shape("M20.5 3.5 H24.5 V27.5 H20.5 Z", ConcL, ConcE);
            k.Shape("M18.5 1.5 H26.5 V4.5 H18.5 Z", Blue, BlueE);
        },

        // 엑셀: 초록 표
        ["xlsx"] = k =>
        {
            k.Shape("M3.5 4.5 H28.5 V27.5 H3.5 Z", White, XlE);
            k.Shape("M3.5 4.5 H28.5 V10.5 H3.5 Z", XlG, XlE);
            k.Line("M3.5 16.5 H28.5 M3.5 22 H28.5 M12 10.5 V27.5 M20.5 10.5 V27.5", XlG, 1.2);
        },

        // 관로 임계점 끊기: 고개(높은 점) · 골(낮은 점)을 넘는 관 + 그 자리의 절점
        ["crit"] = k =>
        {
            k.Shape("M1.5 20 C6 20 8 8 13 8 C18 8 18 24 23 24 C27 24 28 18 30.5 17 V29.5 H1.5 Z", Earth, EarthE);
            k.Halo("M2 17 C6 17 8 5 13 5 C18 5 18 21 23 21 C27 21 28 15 30 14", Blue, BlueE, 2.2);
            k.Shape(Circle(13, 5, 3.4), Red, RedE);
            k.Shape(Circle(23, 21, 3.4), StarC, StarE);
        },

        // 원지반 수정: 노선 둘레의 띠만 남은 땅 + 지우기
        ["groundcut"] = k =>
        {
            k.Shape("M1.5 22 C6 13 10 11 14 16 C18 21 22 9 30.5 13 V29.5 H1.5 Z", EarthL, EarthE);
            k.Shape("M9 15.5 C11 13 12.5 14 14 16 C16 18.5 18 17.5 20 14 V29.5 H9 Z", Earth, EarthE);
            k.Line("M9 15.5 C11 13 12.5 14 14 16 C16 18.5 18 17.5 20 14", GrassD, 2.2);
            k.Halo("M14.5 9 V28", Blue, BlueE, 1.8);
            Erase(k, 25, 7, 5.6);
        },

        // 위성지도: 위에서 내려다본 사진 한 장(밭 · 숲 · 길 · 물)
        ["sat"] = k =>
        {
            k.Shape("M2.5 5.5 H29.5 V26.5 H2.5 Z", Grass, GrassE);
            k.Fill("M2.5 5.5 H13 L10 15 L2.5 17 Z", EarthL);
            k.Fill("M18 26.5 L22 16 L29.5 13.5 V26.5 Z", GrassD);
            k.Fill("M19 5.5 H29.5 V11 C26 12.5 22 10 19 5.5 Z", Blue);
            k.Line("M2.5 20 L12 17 L20 9 L23 5.5", ConcL, 2.2);
            k.Edge("M2.5 5.5 H29.5 V26.5 H2.5 Z", InkC);
        },

        // 3D: 상자
        ["cube"] = k =>
        {
            k.Shape("M16 3.5 L28.5 9.5 L16 15.5 L3.5 9.5 Z", BlueL, BlueE);
            k.Shape("M3.5 9.5 L16 15.5 V29 L3.5 22.5 Z", Blue, BlueE);
            k.Shape("M28.5 9.5 L16 15.5 V29 L28.5 22.5 Z", BlueD, BlueE);
        },
    };
}
