using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DH.Grading.Civil;

namespace DH.Pipe.Civil;

/// <summary>
/// 창 맨 위 도움말 애니메이션(JACK 1130 «부지정지처럼 맨 위에 도움말 애니메이션») — 단추에 마우스를 올리면 그 기능이 무엇을 하는지 그림으로 보인다.
/// 부지정지 설명 칸과 같은 규칙: 한 번 돌고 끝 그림에서 멈춤(되감기 없음) · 마우스가 나가면 끝 그림 그대로 · «도움말» 체크로 접기.
/// Autodesk 형 없음(화면 밖 그리기 도구도 쓴다).
/// </summary>
internal sealed class PipeDemoView : Border
{
    const double W = 420, H = 200;
    readonly Canvas _cv = new() { Width = W, Height = H, ClipToBounds = true };
    readonly TextBlock _cap = new() { FontSize = 11, Foreground = DhBrand.Sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 0), MinHeight = 30 };
    readonly DispatcherTimer _tm = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
    readonly System.Diagnostics.Stopwatch _sw = new();
    readonly string _idle;
    string _key = "";

    /// <summary>장면: 길이(초) · 설명 한 줄.</summary>
    static readonly Dictionary<string, (double Period, string Caption)> Spec = new()
    {
        ["route"] = (4.6, "노선 그리기 — 평면에 점을 차례로 찍음 · Enter 로 끝 → 노선(Civil 선형)"),
        ["poly"] = (3.6, "폴리선으로 노선 만들기 — 그려 둔 폴리선을 고르면 그 선이 노선"),
        ["run"] = (4.0, "관 바꾸기 — 두 점을 찍은 구간만 다른 관종 · 관경"),
        ["sta"] = (3.8, "측점 — 간격마다 눈금 · 이름 · 꼭 볼 자리는 측점 더하기"),
        ["vtx"] = (4.4, "굽은 점 고치기 — 굽은 점 가까이 찍고 새 자리 · 지장물 · 분기 · 밸브는 제자리"),
        ["bend"] = (4.0, "굽은 점 — 번호 · 측점 · 꺾인 각 표시 · 노선은 자유롭게(곡관은 종단 단계에서 고름)"),
        ["split"] = (4.4, "굽은 점 나누기 — 곡관 하나로 안 되는 곳을 곡관 + 단관 + 곡관으로(앞 · 뒤 변은 그대로)"),
        ["tee"] = (3.8, "분기(T자) — 갈라지는 쪽에 찍음 → 그 쪽으로 분기 · T 본관×분기"),
        ["valve"] = (3.8, "밸브 자리 — 종류를 고르고 평면에서 찍음(여러 곳 · Enter 로 끝)"),
        ["zone"] = (3.8, "포장 구역 — 닫힌 폴리선 = 아스콘 · 콘크리트 · 보도블록 / 선 = 연석"),
        ["param"] = (3.4, "매개변수 — 측점 간격 · 표시 축척 · 이음 조정 각 → [적용]하면 평면 표시 다시 그림"),
        ["shp"] = (4.6, "SHP 가져오기 — 지하시설물 선을 평면에 그리고 노선과 만나는 곳마다 지장물"),
        ["odraw"] = (4.4, "지장물 그리기 — 평면에 선을 그림 → 노선과 만나는 곳 = 지장물"),
        ["opick"] = (4.0, "지장물 고르기 — 도면의 지하시설물 선을 고름 → 노선과 만나는 곳 = 지장물"),
        ["opoint"] = (3.4, "지장물 찍기 — 노선 위 한 자리를 찍어 지장물 하나"),
        ["ground"] = (3.4, "원지반 — 등고선 · 측량점으로 만든 지표면(TIN) · 종단의 지반선이 여기서 나옴"),
        ["gcrop"] = (3.4, "원지형 자르기 — 노선 둘레만 남겨 가볍게"),
        ["prof"] = (4.2, "종단 만들기 — 지반선에서 토피만큼 내린 관 · 꺾임(PVI)은 가장 적게"),
        ["cover"] = (3.4, "토피 — 지반에서 관 위까지의 최소 깊이"),
        ["band"] = (4.0, "여유 — 토피보다 더 깊어져도 되는 폭 · 크면 꺾임이 적어짐"),
        ["blabel"] = (4.2, "곡관 라벨 — 꺾인 곳마다 가장 가까운 규격 · 수평곡관(평면 꺾임) · 수직곡관(종단 꺾임)"),
        ["pvi"] = (4.6, "PVI 를 끌어 고치면 수직곡관 라벨이 저절로 바뀜"),
        ["joint"] = (4.0, "주철관 이음 — 작은 꺾임은 이음에서 받음(곡관 없음) · 넘으면 곡관"),
        ["pref"] = (4.0, "PVI 선 — 끌어 고치는 선이 관 하단 · 중심 · 상단 가운데 어디인지(관은 제자리)"),
        ["pvalve"] = (4.0, "밸브 — 종단뷰에서 찍음 · 높은 곳 공기밸브 · 낮은 곳 이토밸브"),
        ["psheet"] = (4.2, "종평면도 — 위 평면 · 아래 종단 · 맨 아래 띠 표를 한 장에"),
        ["pbreak"] = (4.6, "안 들어가면 — 축을 다시 세워 끊어 이음(넣은 축척 그대로) · 또는 안 끊고 축척을 줄임"),
        ["pplace"] = (4.6, "자리 · 축척 — 찍은 곳에 주황 가이드(A1) · 축척이 작으면 여러 장으로 나뉨"),
    };

    public PipeDemoView(string idle = "단추에 마우스를 올리면 예시 표시")
    {
        _idle = idle;
        BorderBrush = DhBrand.Line; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(6);
        Background = DhBrand.Card; Padding = new Thickness(4);
        var st = new StackPanel();
        st.Children.Add(new Viewbox { Child = _cv, Stretch = Stretch.Uniform, MaxWidth = W });
        st.Children.Add(_cap);
        Child = st;
        _tm.Tick += (_, _) =>
        {
            try
            {
                double per = Spec[_key].Period, el = _sw.Elapsed.TotalSeconds;
                if (el >= per) { _tm.Stop(); Draw(_key, per); return; }
                Draw(_key, el);
            }
            catch { _tm.Stop(); }
        };
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) _tm.Stop(); };
        _cap.Text = _idle;
        try { Draw("", 0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>그 장면을 처음부터 한 번(같은 장면이 돌고 있으면 그대로).</summary>
    public void Play(string key)
    {
        if (!Spec.ContainsKey(key)) return;
        if (_key == key && _tm.IsEnabled) return;
        _key = key;
        _cap.Text = Spec[key].Caption; _cap.Foreground = DhBrand.Ink;
        if (IsLoaded && !IsVisible) return;
        _sw.Restart(); _tm.Start();
    }

    /// <summary>마우스가 나감 — 끝 그림에서 멈춤.</summary>
    public void Idle()
    {
        if (_tm.IsEnabled) { _tm.Stop(); try { Draw(_key, Spec[_key].Period); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
    }

    /// <summary>시험 · 그림용 — 그 장면의 그 시각.</summary>
    internal void DrawAt(string key, double t) { _key = key; if (Spec.ContainsKey(key)) { _cap.Text = Spec[key].Caption; _cap.Foreground = DhBrand.Ink; } Draw(key, t); }
    internal static IEnumerable<string> Keys => Spec.Keys;
    internal static double PeriodOf(string key) => Spec[key].Period;

    // ══ 그림 도구 ══
    static SolidColorBrush Fz(byte r, byte g, byte b, double a = 1) { var x = new SolidColorBrush(Color.FromArgb((byte)(a * 255), r, g, b)); x.Freeze(); return x; }
    static readonly Brush Ground = Fz(0x2E, 0x9E, 0x44, 0.30), Ink = Fz(0x33, 0x3B, 0x3D), Dim = Fz(0x9A, 0xA4, 0xA6), Red = Fz(0xD9, 0x34, 0x2B), Blue = Fz(0x1E, 0x5A, 0xDC),
        Orange = Fz(0xE0, 0x7B, 0x1A), Road = Fz(0xEC, 0xEE, 0xEF), Asp = Fz(0x55, 0x5F, 0x63, 0.35), Yellow = Fz(0xF2, 0xC8, 0x1E);
    static Brush Teal => DhBrand.Brand;
    static double S(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    static double Seg(double t, double a, double b) => S((t - a) / (b - a));

    /// <summary>예시 노선(그림 좌표) — 왼쪽 아래에서 오른쪽 위로 두 번 꺾인다.</summary>
    static readonly Point[] R = { new(28, 150), new(150, 150), new(214, 92), new(330, 92), new(398, 58) };
    static double Len(IReadOnlyList<Point> p) { double l = 0; for (int i = 0; i + 1 < p.Count; i++) l += (p[i + 1] - p[i]).Length; return l; }
    /// <summary>선의 앞에서 u(0~1)만큼 간 자리 · 그 자리의 방향.</summary>
    static (Point P, Vector Dir) At(IReadOnlyList<Point> p, double u)
    {
        double want = Math.Clamp(u, 0, 1) * Len(p);
        for (int i = 0; i + 1 < p.Count; i++)
        {
            var d = p[i + 1] - p[i];
            if (want <= d.Length || i + 2 == p.Count) { var n = d; n.Normalize(); return (p[i] + n * Math.Min(want, d.Length), n); }
            want -= d.Length;
        }
        return (p[^1], new Vector(1, 0));
    }
    /// <summary>선의 앞 u(0~1)까지만.</summary>
    static List<Point> Part(IReadOnlyList<Point> p, double u)
    {
        var res = new List<Point> { p[0] };
        double want = Math.Clamp(u, 0, 1) * Len(p);
        for (int i = 0; i + 1 < p.Count && want > 0; i++)
        {
            var d = p[i + 1] - p[i];
            if (want >= d.Length) { res.Add(p[i + 1]); want -= d.Length; }
            else { var n = d; n.Normalize(); res.Add(p[i] + n * want); want = 0; }
        }
        return res;
    }

    void Pl(IEnumerable<Point> pts, Brush stroke, double th, double op = 1, bool dash = false, Brush? fill = null, bool closed = false)
    {
        if (op <= 0.01) return;
        var pc = new PointCollection(pts);
        if (pc.Count < 2) return;
        Shape sh = closed ? new Polygon { Points = pc, Fill = fill } : new Polyline { Points = pc };
        sh.Stroke = stroke; sh.StrokeThickness = th; sh.Opacity = op; sh.StrokeLineJoin = PenLineJoin.Round;
        sh.StrokeStartLineCap = sh.StrokeEndLineCap = PenLineCap.Round;
        if (dash) sh.StrokeDashArray = new DoubleCollection { 4, 3 };
        _cv.Children.Add(sh);
    }
    void Dot(Point p, double r, Brush? fill, Brush? stroke, double th = 1.5, double op = 1)
    {
        if (op <= 0.01) return;
        var e = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = fill, Stroke = stroke, StrokeThickness = th, Opacity = op };
        Canvas.SetLeft(e, p.X - r); Canvas.SetTop(e, p.Y - r); _cv.Children.Add(e);
    }
    void Tx(double x, double y, string s, double size, Brush br, bool bold = false, double op = 1, bool center = false)
    {
        if (op <= 0.01) return;
        var tb = new TextBlock { Text = s, FontSize = size, Foreground = br, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Opacity = op };
        if (center) { tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); x -= tb.DesiredSize.Width / 2; }
        Canvas.SetLeft(tb, x); Canvas.SetTop(tb, y); _cv.Children.Add(tb);
    }
    /// <summary>마우스 화살표 + 누를 때 퍼지는 고리.</summary>
    void Ptr(Point p, double press = 0)
    {
        if (press > 0 && press < 1) Dot(p, 4 + 13 * press, null, Fz(0xD9, 0x34, 0x2B, 1 - press), 2);
        var a = new[] { p, new Point(p.X, p.Y + 19), new Point(p.X + 5, p.Y + 14), new Point(p.X + 8.5, p.Y + 22.5), new Point(p.X + 11.5, p.Y + 21), new Point(p.X + 8, p.Y + 13), new Point(p.X + 14, p.Y + 13) };
        Pl(a, Fz(0x22, 0x22, 0x22), 1.2, 1, false, Brushes.White, true);
    }
    /// <summary>찍는 자리들을 차례로 도는 마우스. 지금 몇 번째까지 찍었는지 돌려준다.</summary>
    int Clicks(IReadOnlyList<Point> at, double t, double t0, double each, Point from)
    {
        int done = 0;
        Point cur = from;
        for (int i = 0; i < at.Count; i++)
        {
            double a = t0 + each * i, b = a + each * 0.62, c = a + each;
            if (t < a) break;
            if (t < b) { double u = S((t - a) / (b - a)); Ptr(new Point(cur.X + (at[i].X - cur.X) * u, cur.Y + (at[i].Y - cur.Y) * u)); return done; }
            done = i + 1;
            if (t < c) { Ptr(at[i], (t - b) / (c - b)); return done; }
            cur = at[i];
        }
        if (done == at.Count && done > 0 && t < t0 + each * at.Count + 0.4) Ptr(at[^1]);
        return done;
    }

    /// <summary>바탕 — 도로 띠 · 옅은 등고선.</summary>
    void Base(bool route = true, double routeOp = 1)
    {
        _cv.Children.Clear();
        _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
        Pl(R, Road, 26);
        for (int i = 0; i < 4; i++)
        {
            var l = new List<Point>();
            for (double x = 0; x <= W; x += 14) l.Add(new Point(x, 22 + i * 52 + 9 * Math.Sin(x / 55 + i * 1.3)));
            Pl(l, Ground, 1);
        }
        if (route) Pl(R, Teal, 2.6, routeOp);
    }

    void Draw(string key, double t)
    {
        switch (key)
        {
            case "route":
            {
                Base(false);
                int n = Clicks(R, t, 0.2, 0.8, new Point(250, 185));
                if (n >= 1) Pl(R.Take(n), Teal, 2.6);
                for (int i = 0; i < n; i++) Dot(R[i], 3.2, Brushes.White, Teal);
                double fin = Seg(t, 4.2, 4.6);
                Tx(300, 100, "노선 «관로»", 11, Teal, true, fin);
                break;
            }
            case "poly":
            {
                Base(false);
                double pick = Seg(t, 1.6, 2.0);
                Pl(R, Dim, 1.6, 1 - pick);
                Pl(R, Teal, 2.6, pick);
                if (t < 2.2) Clicks(new[] { new Point(270, 92) }, t, 0.3, 1.5, new Point(300, 180));
                Tx(238, 100, "폴리선 → 노선", 11, Teal, true, Seg(t, 2.2, 2.8));
                break;
            }
            case "run":
            {
                Base();
                var a = At(R, 0.45).P; var b = At(R, 0.78).P;
                int n = Clicks(new[] { a, b }, t, 0.3, 1.1, new Point(120, 185));
                if (n >= 1) Dot(a, 3.2, Brushes.White, Orange);
                if (n >= 2)
                {
                    double g = Seg(t, 2.5, 3.2);
                    var seg = new List<Point> { a }; seg.AddRange(Part(R, 0.45 + 0.33 * g).Where(p => p.X > a.X + 0.5));
                    Pl(seg, Orange, 4.4);
                    Dot(b, 3.2, Brushes.White, Orange);
                    Tx(240, 66, "SP D600", 11, Orange, true, Seg(t, 3.2, 3.8));
                }
                Tx(52, 126, "DCIP D300", 10.5, Teal, true);
                break;
            }
            case "sta":
            {
                Base();
                for (int i = 0; i <= 10; i++)
                {
                    double op = Seg(t, 0.3 + 0.22 * i, 0.6 + 0.22 * i);
                    var (p, d) = At(R, i / 10.0);
                    var nrm = new Vector(-d.Y, d.X) * (i % 5 == 0 ? 7 : 4.5);
                    Pl(new[] { p - nrm, p + nrm }, Ink, 1.2, op);
                    if (i % 2 == 0) Tx(p.X - 12, p.Y + 9, "No." + i, 8.5, Ink, false, op);
                }
                var (q, qd) = At(R, 0.63);
                double ex = Seg(t, 3.0, 3.5);
                var qn = new Vector(-qd.Y, qd.X) * 8;
                Pl(new[] { q - qn, q + qn }, Red, 1.8, ex);
                Tx(q.X - 14, q.Y - 24, "No.6+6", 9, Red, true, ex);
                break;
            }
            case "vtx":
            {
                Base(false);
                var from = R[2]; var to = new Point(236, 122);
                double mv = Seg(t, 1.6, 3.0);
                var cur = new Point(from.X + (to.X - from.X) * mv, from.Y + (to.Y - from.Y) * mv);
                var now = new[] { R[0], R[1], cur, R[3], R[4] };
                if (mv > 0.01) Pl(R, Dim, 1.4, 1, true);
                Pl(now, Teal, 2.6);
                // 지장물 · 분기는 땅 위의 제자리
                Dot(At(R, 0.18).P, 5, null, Red, 1.6); Tx(At(R, 0.18).P.X - 12, 160, "지장물", 8.5, Red);
                Dot(cur, 3.6, Brushes.White, Teal);
                if (t < 1.6) Clicks(new[] { from }, t, 0.2, 1.3, new Point(300, 180));
                else if (t < 3.4) Ptr(cur, t > 3.0 ? (t - 3.0) / 0.4 : 0);
                Tx(250, 128, "새 자리", 10, Teal, true, Seg(t, 3.2, 3.8));
                break;
            }
            case "ground":
            case "gcrop":
            {
                Base(false);
                double op = Seg(t, 0.4, 1.4);
                var tin = new[] { new Point(60, 150), new Point(150, 70), new Point(250, 150), new Point(340, 80), new Point(150, 70), new Point(60, 150), new Point(250, 150), new Point(340, 80) };
                Pl(tin, Teal, 1.2, 0.55 * op);
                foreach (var p in tin.Take(4)) Dot(p, 3, Brushes.White, Teal, 1.4, op);
                if (key == "gcrop") Pl(new[] { new Point(100, 55), new Point(300, 55), new Point(300, 165), new Point(100, 165), new Point(100, 55) }, Orange, 1.8, Seg(t, 1.6, 2.2));
                Tx(160, 20, key == "gcrop" ? "이 안만 남김" : "원지반(TIN)", 11, Teal, true, Seg(t, 1.8, 2.4));
                break;
            }
            case "prof":
            case "cover":
            case "band":
            case "blabel":
            case "pvi":
            case "pvalve":
            case "pref":
            {
                _cv.Children.Clear();
                _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
                Pl(new[] { new Point(30, 60), new Point(370, 100) }, Dim, 1.6);
                Tx(34, 42, "지반", 9.5, Dim, false, 1);
                Pl(new[] { new Point(30, 110), new Point(370, 150) }, Teal, 2.2);
                Pl(new[] { new Point(30, 140), new Point(370, 180) }, Teal, 2.2);
                int which = t < 1.3 ? 0 : t < 2.6 ? 1 : 2;
                double dy = which == 0 ? 30 : which == 1 ? 15 : 0;
                Pl(new[] { new Point(30, 110 + dy), new Point(370, 150 + dy) }, Orange, 1.6);
                Dot(new Point(200, 130 + dy), 4.5, Brushes.White, Orange, 1.8);
                Tx(210, 112 + dy, which == 0 ? "PVI = 관 하단" : which == 1 ? "PVI = 관 중심" : "PVI = 관 상단", 10.5, Orange, true, 1);
                break;
            }
            case "joint":
            {
                // 종단 바탕: 지반선(회색) · 관(청록)
                _cv.Children.Clear();
                _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
                var gr = new[] { new Point(20, 70), new Point(90, 78), new Point(150, 104), new Point(230, 112), new Point(300, 140), new Point(380, 146) };
                Pl(gr, Dim, 1.6);
                Tx(24, 52, "지반", 9.5, Dim, false, 1);
                double pipeOp = key == "prof" ? Seg(t, 0.6, 1.8) : 1;
                double sag = key == "pvi" ? 22 * Seg(t, 1.2, 2.6) : 0;
                double deep = key == "band" ? 14 * Seg(t, 1.0, 2.4) : 0;
                var pp = key == "band"
                    ? new[] { new Point(20, 96), new Point(150, 130 - 4 + deep * 0.3), new Point(300, 166 - 2 + deep * 0.2), new Point(380, 172) }
                    : new[] { new Point(20, 96), new Point(90, 104), new Point(150, 130 + sag), new Point(230, 138), new Point(300, 166), new Point(380, 172) };
                if (key == "band") Pl(new[] { new Point(20, 96), new Point(90, 104), new Point(150, 130), new Point(230, 138), new Point(300, 166), new Point(380, 172) }, Teal, 1.2, 0.25 + 0.75 * (1 - Seg(t, 1.0, 2.4)));
                Pl(pp, Teal, 2.6, pipeOp);
                Tx(24, 100, "관", 9.5, Teal, true, pipeOp);
                if (key is "prof" or "cover")
                {
                    double op = key == "cover" ? Seg(t, 0.5, 1.2) : Seg(t, 2.0, 2.8);
                    Pl(new[] { new Point(200, 110), new Point(200, 135) }, Orange, 1.6, op);
                    Tx(206, 114, key == "cover" ? "토피 1.2" : "토피", 10.5, Orange, true, op);
                }
                if (key == "band") Tx(170, 150, "꺾임 5 → 2", 10.5, Orange, true, Seg(t, 2.6, 3.2));
                if (key is "blabel" or "pvi")
                {
                    void Leader(double x, double y, string title, string size, Brush col, double op)
                    {
                        Pl(new[] { new Point(x, y), new Point(x, y - 44), new Point(x + 52, y - 70) }, Fz(0xD9, 0x34, 0x2B), 1.3, op);
                        Tx(x + 8, y - 66, title, 9.5, col, true, op);
                        Tx(x + 16, y - 50, size, 9.5, col, false, op);
                    }
                    if (key == "blabel")
                    {
                        Leader(90, 78, "수평곡관", "D=150×22½°", DhBrand.Ink, Seg(t, 0.6, 1.4));
                        Leader(230, 112, "수직곡관", "D=150×11¼°", Brushes.SeaGreen, Seg(t, 1.8, 2.6));
                    }
                    else
                    {
                        Dot(new Point(150, 130 + sag), 4, Brushes.White, Orange, 1.8);
                        if (t > 0.6 && t < 2.8) Ptr(new Point(152, 132 + sag), 0);
                        Leader(150, 104, "수직곡관", t < 2.7 ? "D=150×11¼°" : "D=150×22½°", Brushes.SeaGreen, 1);
                    }
                }
                if (key == "pvalve")
                {
                    int n = Clicks(new[] { new Point(90, 104), new Point(300, 166) }, t, 0.3, 1.3, new Point(200, 60));
                    if (n >= 1) { Dot(new Point(90, 104), 7, Brushes.White, Orange, 1.6); Tx(84, 98, "공", 9, Orange, true, 1); }
                    if (n >= 2) { Dot(new Point(300, 166), 7, Brushes.White, Orange, 1.6); Tx(294, 160, "이", 9, Orange, true, 1); }
                }
                if (key == "joint")
                {
                    Dot(new Point(90, 104), 5, null, Dim, 1.4, Seg(t, 0.5, 1.0));
                    Tx(60, 116, "작은 꺾임 = 이음", 9.5, Dim, false, Seg(t, 0.5, 1.2));
                    Dot(new Point(150, 130), 6, Fz(0xE0, 0x7B, 0x1A, 0.18), Orange, 1.6, Seg(t, 1.6, 2.2));
                    Tx(160, 150, "큰 꺾임 = 곡관", 9.5, Orange, true, Seg(t, 1.6, 2.4));
                }
                break;
            }
            case "pplace":
            {
                _cv.Children.Clear();
                _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
                double one = 1 - Seg(t, 2.0, 2.5), two = Seg(t, 2.4, 3.0);
                // 한 장(1:1000)
                Pl(new[] { new Point(70, 40), new Point(330, 40), new Point(330, 180), new Point(70, 180), new Point(70, 40) }, Orange, 2, Seg(t, 0.3, 0.9) * one);
                Pl(new[] { new Point(90, 112), new Point(170, 100), new Point(240, 120), new Point(310, 108) }, Teal, 2.2, Seg(t, 0.8, 1.5) * one);
                Tx(74, 22, "1:1000 — 한 장", 10.5, Orange, true, Seg(t, 0.3, 0.9) * one);
                // 두 장(1:500)
                Pl(new[] { new Point(24, 54), new Point(194, 54), new Point(194, 170), new Point(24, 170), new Point(24, 54) }, Orange, 2, two);
                Pl(new[] { new Point(208, 54), new Point(378, 54), new Point(378, 170), new Point(208, 170), new Point(208, 54) }, Orange, 2, two);
                Pl(new[] { new Point(40, 118), new Point(110, 100), new Point(180, 112) }, Teal, 2.2, two);
                Pl(new[] { new Point(224, 112), new Point(290, 130), new Point(362, 114) }, Teal, 2.2, two);
                Tx(28, 34, "1:500 — 두 장으로", 10.5, Orange, true, two);
                break;
            }
            case "pbreak":
            {
                _cv.Children.Clear();
                _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
                var red = Fz(0xD9, 0x34, 0x2B);
                double one = 1 - Seg(t, 2.0, 2.5), two = Seg(t, 2.4, 3.1), three = Seg(t, 3.4, 4.0);
                // 종단 자리(주황 가이드)
                Pl(new[] { new Point(40, 34), new Point(360, 34), new Point(360, 186), new Point(40, 186), new Point(40, 34) }, Orange, 2, Seg(t, 0.2, 0.7));
                // ① 그대로 그리면 위로 넘친다
                Pl(new[] { new Point(60, 176), new Point(60, 40) }, red, 3, Seg(t, 0.4, 0.9) * one);
                Pl(new[] { new Point(60, 168), new Point(150, 120), new Point(230, 66), new Point(262, 34) }, Teal, 2.4, Seg(t, 0.7, 1.4) * one);
                Pl(new[] { new Point(262, 34), new Point(300, 8) }, red, 2.4, Seg(t, 1.2, 1.7) * one, dash: true);
                Tx(270, 14, "넘침", 10.5, red, true, Seg(t, 1.3, 1.8) * one);
                // ② 중간에 축을 다시 세워 낮춰 잇는다
                Pl(new[] { new Point(60, 176), new Point(60, 60) }, red, 3, two);
                Pl(new[] { new Point(60, 168), new Point(130, 132), new Point(200, 88) }, Teal, 2.4, two);
                Pl(new[] { new Point(200, 176), new Point(200, 60) }, red, 3, two);
                Pl(new[] { new Point(200, 168), new Point(270, 122), new Point(340, 84) }, Teal, 2.4, two);
                Tx(66, 46, "EL 20 ~ 40", 9.5, Dim, false, two);
                Tx(206, 46, "EL 35 ~ 55", 9.5, Dim, false, two);
                Tx(150, 16, "축을 다시 세움", 10.5, red, true, two);
                Tx(206, 150, "넣은 축척 그대로 이어 그림", 9.5, Dim, false, three);
                break;
            }
            case "psheet":
            {
                _cv.Children.Clear();
                _cv.Children.Add(new Rectangle { Width = W, Height = H, Fill = DhBrand.Card });
                Pl(new[] { new Point(30, 14), new Point(370, 14), new Point(370, 196), new Point(30, 196), new Point(30, 14) }, Dim, 1.4);
                double a = Seg(t, 0.4, 1.2), b2 = Seg(t, 1.4, 2.2), c = Seg(t, 2.4, 3.2);
                Pl(new[] { new Point(44, 60), new Point(140, 36), new Point(240, 52), new Point(356, 30) }, Teal, 2.4, a);
                Tx(46, 20, "평면", 10, Teal, true, a);
                Pl(new[] { new Point(44, 96), new Point(150, 110), new Point(250, 128), new Point(356, 138) }, Dim, 1.4, b2);
                Pl(new[] { new Point(44, 110), new Point(150, 124), new Point(250, 142), new Point(356, 152) }, Teal, 2.2, b2);
                Tx(46, 80, "종단", 10, Teal, true, b2);
                for (int k = 0; k < 4; k++) Pl(new[] { new Point(44, 164 + k * 8), new Point(356, 164 + k * 8) }, Fz(0xD9, 0x34, 0x2B), 1, c);
                Tx(300, 180, "띠 표", 10, Fz(0xD9, 0x34, 0x2B), true, c);
                break;
            }
            case "bend":
            {
                Base();
                (int I, string T, double X, double Y)[] b = { (1, "45°", 132, 160), (2, "45°", 196, 66), (3, "22½°", 322, 100) };
                for (int k = 0; k < b.Length; k++)
                {
                    double op = Seg(t, 0.5 + 0.9 * k, 1.1 + 0.9 * k);
                    Dot(R[b[k].I], 7, Fz(0xE0, 0x7B, 0x1A, 0.18), Orange, 1.6, op);
                    Tx(b[k].X, b[k].Y, "Δ " + b[k].T, 10.5, Orange, true, op);
                }
                break;
            }
            case "split":
            {
                Base(false);
                // 68° 꺾임 하나 → 45° + 단관 + 22½°
                var a = new Point(40, 150); var v = new Point(230, 150); var c = new Point(300, 30);
                double g = Seg(t, 1.4, 2.8);
                var v1 = new Point(v.X - 34 * g, v.Y); var dir = c - v; dir.Normalize(); var v2 = v + dir * 52 * g;
                Pl(new[] { a, v, c }, Dim, 1.4, g > 0.02 ? 1 : 0, true);
                Pl(new[] { a, v1, v2, c }, Teal, 2.6);
                if (g < 0.02) { Dot(v, 7, Fz(0xD9, 0x34, 0x2B, 0.18), Red, 1.6); Tx(v.X - 96, v.Y + 12, "⚠ 68° — 곡관 하나로 안 됨", 10, Red, true); }
                else
                {
                    double op = Seg(t, 2.8, 3.4);
                    Dot(v1, 6, Fz(0xE0, 0x7B, 0x1A, 0.18), Orange, 1.6, op); Dot(v2, 6, Fz(0xE0, 0x7B, 0x1A, 0.18), Orange, 1.6, op);
                    Tx(v1.X - 46, v1.Y + 10, "곡관 45°", 10.5, Orange, true, op);
                    Tx(v2.X + 10, v2.Y - 6, "곡관 22½°", 10.5, Orange, true, op);
                    Tx((v1.X + v2.X) / 2 + 8, (v1.Y + v2.Y) / 2 + 2, "단관", 10, Teal, true, op);
                }
                if (t < 1.4) Clicks(new[] { v }, t, 0.2, 1.1, new Point(330, 180));
                break;
            }
            case "tee":
            {
                Base();
                var (p, d) = At(R, 0.62);
                var side = new Vector(d.Y, -d.X);                    // 그림에서 위쪽
                var click = p + side * 30;
                int n = Clicks(new[] { click }, t, 0.3, 1.5, new Point(120, 185));
                if (n >= 1)
                {
                    double g = Seg(t, 1.9, 2.6);
                    Pl(new[] { p, p + side * 26 * g }, Teal, 2.6);
                    Dot(p, 3.2, Teal, null);
                    Tx(p.X + 10, p.Y - 34, "T D300×D150", 10.5, Teal, true, Seg(t, 2.6, 3.2));
                }
                break;
            }
            case "valve":
            {
                Base();
                var a = At(R, 0.3); var b = At(R, 0.72);
                int n = Clicks(new[] { a.P, b.P }, t, 0.3, 1.2, new Point(250, 185));
                void Valve(Point p, Vector d, string tag)
                {
                    var up = new Vector(d.Y, -d.X) * 24;
                    Pl(new[] { p, p + up }, Blue, 1.4);
                    Dot(p + up, 9, Brushes.White, Blue, 1.6);
                    Tx((p + up).X, (p + up).Y - 6.5, tag, 8.5, Blue, true, 1, true);
                }
                if (n >= 1) Valve(a.P, a.Dir, "GV");
                if (n >= 2) Valve(b.P, b.Dir, "GV");
                break;
            }
            case "zone":
            {
                Base();
                var zone = new[] { new Point(120, 132), new Point(214, 72), new Point(300, 72), new Point(300, 112), new Point(222, 112), new Point(150, 168), new Point(120, 168) };
                double pick = Seg(t, 1.5, 2.0);
                Pl(zone, pick > 0.5 ? Ink : Dim, 1.4, 1, pick < 0.5, pick > 0.01 ? Fz(0x55, 0x5F, 0x63, 0.35 * pick) : null, true);
                if (t < 2.2) Clicks(new[] { new Point(258, 72) }, t, 0.3, 1.4, new Point(330, 180));
                Tx(232, 118, "아스콘", 11, Ink, true, Seg(t, 2.2, 2.8));
                Pl(new[] { new Point(20, 136), new Point(110, 136) }, Yellow, 2.4, Seg(t, 2.8, 3.3));
                Tx(40, 118, "연석", 10, Ink, false, Seg(t, 2.8, 3.3));
                break;
            }
            case "param":
            {
                Base();
                double g = Seg(t, 0.8, 2.2);
                int n = (int)Math.Round(5 + 5 * g);
                for (int i = 0; i <= n; i++)
                {
                    var (p, d) = At(R, i / (double)n);
                    var nrm = new Vector(-d.Y, d.X) * 5;
                    Pl(new[] { p - nrm, p + nrm }, Ink, 1.2);
                }
                Tx(24, 24, $"측점 간격 {(g < 0.5 ? 40 : 20)} m", 12, Teal, true);
                Tx(24, 42, "[적용] → 평면 표시 다시", 10, Dim, false, Seg(t, 2.4, 3.0));
                break;
            }
            case "shp": case "odraw": case "opick": case "opoint":
            {
                Base();
                var l1 = new[] { new Point(96, 40), new Point(104, 120), new Point(92, 196) };
                var l2 = new[] { new Point(262, 30), new Point(270, 140), new Point(300, 196) };
                var c1 = new Point(100.5, 150); var c2 = new Point(266.5, 92);
                if (key == "shp")
                {
                    double file = 1 - Seg(t, 1.2, 1.8);
                    var rc = new Rectangle { Width = 46, Height = 30, RadiusX = 4, RadiusY = 4, Fill = Brushes.White, Stroke = Dim, StrokeThickness = 1.2, Opacity = Math.Max(0.25, file) };
                    Canvas.SetLeft(rc, 16); Canvas.SetTop(rc, 12); _cv.Children.Add(rc);
                    Tx(24, 19, ".shp", 11, Ink, true, Math.Max(0.25, file));
                    double g = Seg(t, 1.2, 2.8);
                    Pl(Part(l1, g), Orange, 2); Pl(Part(l2, g), Blue, 2);
                    double m = Seg(t, 3.0, 3.6);
                    Dot(c1, 6, Fz(0xE0, 0x7B, 0x1A, 0.2), Orange, 1.6, m); Dot(c2, 6, Fz(0x1E, 0x5A, 0xDC, 0.2), Blue, 1.6, m);
                    Tx(108, 158, "하수 D600", 9.5, Orange, true, m); Tx(274, 98, "상수 D300", 9.5, Blue, true, m);
                }
                else if (key == "odraw")
                {
                    int n = Clicks(l1, t, 0.3, 0.9, new Point(200, 20));
                    if (n >= 1) Pl(l1.Take(n), Orange, 2);
                    for (int i = 0; i < n; i++) Dot(l1[i], 2.6, Brushes.White, Orange);
                    double m = Seg(t, 3.2, 3.8);
                    Dot(c1, 6, Fz(0xE0, 0x7B, 0x1A, 0.2), Orange, 1.6, m); Tx(108, 158, "하수 D600 · 깊이 1.4", 9.5, Orange, true, m);
                }
                else if (key == "opick")
                {
                    double pick = Seg(t, 1.6, 2.0);
                    Pl(l1, pick > 0.5 ? Orange : Dim, pick > 0.5 ? 2.4 : 1.4); Pl(l2, Dim, 1.4);
                    if (t < 2.2) Clicks(new[] { new Point(102, 100) }, t, 0.3, 1.5, new Point(200, 180));
                    double m = Seg(t, 2.4, 3.0);
                    Dot(c1, 6, Fz(0xE0, 0x7B, 0x1A, 0.2), Orange, 1.6, m); Tx(108, 158, "가스 D200", 9.5, Orange, true, m);
                }
                else
                {
                    var p = At(R, 0.55).P;
                    int n = Clicks(new[] { p }, t, 0.3, 1.5, new Point(120, 185));
                    if (n >= 1) { Dot(p, 6, Fz(0xD9, 0x34, 0x2B, 0.2), Red, 1.6); Tx(p.X + 10, p.Y + 6, "통신 D100", 9.5, Red, true, Seg(t, 2.0, 2.6)); }
                }
                break;
            }
            default:
            {
                Base();
                Tx(W / 2, H - 26, "DH 관로", 11, Dim, true, 1, true);
                break;
            }
        }
    }
}
