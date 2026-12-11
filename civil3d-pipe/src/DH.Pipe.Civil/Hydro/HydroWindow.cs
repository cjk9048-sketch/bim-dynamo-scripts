using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>관망 그림(창에 맞춤) — 해석 전 = 구경별 색 · 해석 뒤 = 적합 초록 / 부적합 굵은 빨강 / 해석에서 뺀 관 주황. 급수관의 길 · 공급 점 · 계량기도 그린다.</summary>
internal sealed class HydroNetView : FrameworkElement
{
    internal List<(List<P2> Pts, Color C, double W)> Lines = new();
    internal List<(P2 At, Color C, double R)> Dots = new();
    /// <summary>고른 선의 색 — 처음 값 하늘색(검증 목록의 «원인 관»은 주황으로 바꿔 대상 관과 가린다).</summary>
    internal Color SelColor = Color.FromRgb(0x27, 0xC8, 0xE6);
    /// <summary>속 빈 네모(계량기 — 지하시설물 코드표의 SA122 기호) · R = 반 변(화면 점).</summary>
    internal List<(P2 At, Color C, double R)> Squares = new();
    /// <summary>점 시설 기호 — Shape 1 = 채운 다섯 꼭지 별 · 2 = 채운 나비(제수밸브).</summary>
    internal List<(P2 At, Color C, int Shape)> Marks = new();
    private static readonly Geometry StarGeo = MakeStar(), BowGeo = MakeBow();
    private static Geometry MakeStar()
    {
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            for (int k = 0; k < 10; k++)
            {
                double r = k % 2 == 0 ? 1.0 : 0.42, a = -Math.PI / 2 + k * Math.PI / 5;
                var p = new Point(r * Math.Cos(a), r * Math.Sin(a));
                if (k == 0) x.BeginFigure(p, true, true); else x.LineTo(p, true, false);
            }
        }
        g.Freeze(); return g;
    }
    private static Geometry MakeBow()
    {
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(-1, -0.62), true, true); x.LineTo(new Point(0, 0), true, false); x.LineTo(new Point(-1, 0.62), true, false);
            x.BeginFigure(new Point(1, -0.62), true, true); x.LineTo(new Point(0, 0), true, false); x.LineTo(new Point(1, 0.62), true, false);
        }
        g.Freeze(); return g;
    }
    /// <summary>점 옆에 쓰는 글(수요점 번호).</summary>
    internal List<(P2 At, string Text)> Labels = new();
    /// <summary>★[JACK 1204 «관로 선택 시 점이 아니라 선이 선택되는 걸로»] 고른 관 — 밝은 굵은 선으로 덧그린다.
    /// ★[JACK 1204 «목록에서 덮어서 다중 선택했으면 뷰도 다중 선택된 채로»] 여러 관을 함께 담는다.</summary>
    internal List<List<P2>>? Selected;
    /// <summary>공급 점(배수지 · 수원) — EPANET 의 Reservoir 기호로 그린다.</summary>
    internal List<P2> Reservoirs = new();
    // ★[JACK 1208 «미리보기는 이 오류를 어떤 식으로 고치겠다인데 선만 띡 색칠돼 나오니 뭔지 모르겠어»] 보정 미리보기의 설명 — 글(왼쪽 위) · 옮기는 화살표 · 나누는 자리
    /// <summary>뷰 왼쪽 위에 쓰는 글(보정 미리보기의 설명) — 없으면 "".</summary>
    internal string Caption = "";
    /// <summary>그 자리에 띄우는 말구름(검증의 «끊긴 자리 추정») — 다른 자리로 확대하면(Focus) 사라진다.</summary>
    internal (P2 At, string Text)? Bubble;
    // ★[JACK 1208 «그런 식으로 미리보기가 영상 형태로 제공되어야 해»] 움직이는 미리보기 — 한 바퀴 2.88초를 되풀이:
    //   ① 지금 모양(분홍 고리가 끝을 짚음 · 지워질 관이 깜박임) → ② 끝이 붙을 자리로 움직임(넘친 끝은 줄어들고 · 모자란 끝은 늘어남 · 지워질 관은 사라짐)
    //   → ③ 붙은 자리에 흰 점이 생기며 상대 관이 두 쪽(초록 · 하늘)으로 나뉨 → 잠깐 멈춤
    /// <summary>끝을 옮기는 것(Anchor = 그 끝의 이웃 꼭짓점 · From = 지금 끝 · To = 보정 뒤 끝).</summary>
    internal List<(P2 Anchor, P2 From, P2 To)> Slides = new();
    /// <summary>지워질 관.</summary>
    internal List<List<P2>> Fades = new();
    /// <summary>③ 에서 나타나는 선(나뉜 두 쪽 — 색이 다름).</summary>
    internal List<(List<P2> Pts, Color C)> Stages = new();
    /// <summary>관을 나누는 자리(흰 점) — ③ 에서 생긴다.</summary>
    internal List<P2> Ticks = new();
    private System.Windows.Threading.DispatcherTimer? _animTimer;
    private DateTime _animT0;
    private const double AnimCycle = 2.88;      // ★[JACK 1208 «지금보다 1.25배 정도 빠르게»] 3.6초 → 2.88초
    /// <summary>움직이는 미리보기를 켠다(보일 것이 있을 때) · 없으면 끈다.</summary>
    internal void Play()
    {
        bool any = Slides.Count + Fades.Count + Stages.Count + Ticks.Count > 0;
        if (!any) { _animTimer?.Stop(); InvalidateVisual(); return; }
        _animT0 = DateTime.UtcNow;
        // 그릴 것이 없어지거나 창에서 떨어지면 스스로 멈춘다([검토 1208 ⑫])
        _animTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(40), System.Windows.Threading.DispatcherPriority.Render, (_, _) => { if (Slides.Count + Fades.Count + Stages.Count + Ticks.Count == 0 || !IsLoaded) _animTimer?.Stop(); InvalidateVisual(); }, Dispatcher);
        _animTimer.Start();
        InvalidateVisual();
    }

    /// <summary>그 자리로 확대(동그라미 표시 없이).</summary>
    internal void FocusAt(P2 at, double span) { Focus(at, span); _mark = null; InvalidateVisual(); }
    /// <summary>바탕에 까는 위성지도(도면에 깔린 것).</summary>
    internal List<SatBase.Tile> BaseMap = new();

    /// <summary>그 선이 화면에 다 들어오게 맞추고(점 표시는 없이) 고른 선으로 그린다.</summary>
    internal void FocusLine(List<P2> pts) => FocusLines(new List<List<P2>> { pts });

    /// <summary>고른 관 여러 개 — 다 화면에 들어오게 맞추고 모두 고른 선으로 그린다.</summary>
    internal void FocusLines(List<List<P2>> lines)
    {
        lines = lines.Where(l => l.Count >= 2).ToList();
        if (lines.Count == 0) return;
        double x0 = lines.Min(l => l.Min(p => p.X)), x1 = lines.Max(l => l.Max(p => p.X)), y0 = lines.Min(l => l.Min(p => p.Y)), y1 = lines.Max(l => l.Max(p => p.Y));
        Selected = lines; SelColor = Color.FromRgb(0x27, 0xC8, 0xE6);
        Focus(new P2((x0 + x1) / 2, (y0 + y1) / 2), Math.Max(Math.Max(x1 - x0, y1 - y0) * 1.5, 10));
        _mark = null; _marks = null;
        InvalidateVisual();
    }

    /// <summary>고른 점 여러 개(수요점 목록에서 여러 줄) — 다 들어오게 맞추고 점마다 고리.</summary>
    internal void FocusPoints(List<P2> pts, double minSpan)
    {
        if (pts.Count == 0) return;
        if (pts.Count == 1) { Focus(pts[0], minSpan); return; }
        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        Focus(new P2((x0 + x1) / 2, (y0 + y1) / 2), Math.Max(Math.Max(x1 - x0, y1 - y0) * 1.3, minSpan));
        _mark = null; _marks = pts;
        InvalidateVisual();
    }
    // 보는 자리: 확대(1 = 창에 맞춤) · 옮김(화면 점) · 표시 고리(하나 · 여럿)
    private double _zoom = 1, _px, _py;
    private P2? _mark;
    private List<P2>? _marks;
    private Point _drag; private bool _dragging;

    /// <summary>★[JACK 1210 «위성지도 — 네이버 지도처럼 확대 · 축소에 따라 해상도가 바뀌게»] 확대 · 옮김이 멈추고 0.35초 뒤에 한 번(보이는 범위의 지도를 더 자세히 받을 때).</summary>
    internal event Action? Settled;
    private System.Windows.Threading.DispatcherTimer? _settle;
    private void Moving()
    {
        if (Settled == null) return;
        _settle ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(350), System.Windows.Threading.DispatcherPriority.Background, (_, _) => { _settle!.Stop(); try { Settled?.Invoke(); } catch (Exception ex) { DH.Pipe.Civil.PipeLog.Line("[관망] 뷰 멈춤 알림 — " + ex.Message); } }, Dispatcher);
        _settle.Stop(); _settle.Start();
    }

    internal HydroNetView()
    {
        ClipToBounds = true;
        Focusable = true;
        MouseWheel += (_, e) =>
        {
            var m = e.GetPosition(this);
            double f = e.Delta > 0 ? 1.25 : 0.8, nz = Math.Clamp(_zoom * f, 0.5, 200000);      // ★[JACK 1207 «확대가 되다 말아서 끝이 닿는데 안 나뉨 이런 걸 확인이 안 돼»] 400배 → 20만 배(목록 줄을 눌렀을 때의 한계와 같게)
            f = nz / _zoom;
            // 커서 자리가 그대로 있게
            double cx = ActualWidth / 2, cy = ActualHeight / 2;
            _px = (m.X - cx) - ((m.X - cx) - _px) * f;
            _py = (m.Y - cy) - ((m.Y - cy) - _py) * f;
            _zoom = nz;
            InvalidateVisual();
            Moving();
            e.Handled = true;
        };
        MouseDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Fit(); return; }
            _drag = e.GetPosition(this); _dragging = true; CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var m = e.GetPosition(this);
            _px += m.X - _drag.X; _py += m.Y - _drag.Y; _drag = m;
            InvalidateVisual();
            Moving();
        };
        MouseUp += (_, _) => { _dragging = false; ReleaseMouseCapture(); };
        Cursor = System.Windows.Input.Cursors.SizeAll;
    }

    /// <summary>지금 뷰에 보이는 범위(도면 좌표) — 선이 없거나 뷰가 접혀 있으면 null.</summary>
    internal (double X0, double Y0, double X1, double Y1)? VisibleBox()
    {
        if (Lines.Count == 0 || ActualWidth < 20 || ActualHeight < 20) return null;
        var b = Base();
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        double vx0 = b.X0 + (((0 - _px - cx) / _zoom + cx) - b.Ox) / b.K, vx1 = b.X0 + (((ActualWidth - _px - cx) / _zoom + cx) - b.Ox) / b.K;
        double vy1 = b.Y0 + ((ActualHeight - ((0 - _py - cy) / _zoom + cy)) - b.Oy) / b.K, vy0 = b.Y0 + ((ActualHeight - ((ActualHeight - _py - cy) / _zoom + cy)) - b.Oy) / b.K;
        return (vx0, vy0, vx1, vy1);
    }

    /// <summary>전체가 보이게.</summary>
    internal void Fit() { _zoom = 1; _px = _py = 0; _mark = null; _marks = null; InvalidateVisual(); Moving(); }

    // ★[1208 관 30,714개] 그릴 때마다 모든 선의 범위 · 굵기 차례를 다시 세지 않게 선 목록이 바뀔 때만 한 번(움직이는 미리보기가 1초에 25번 그린다) · 화면 밖 선은 안 그린다
    private List<(List<P2> Pts, Color C, double W)>? _boxFor;
    private (double X0, double Y0, double X1, double Y1)[] _boxes = Array.Empty<(double, double, double, double)>();
    private int[] _order = Array.Empty<int>();
    private (double X0, double Y0, double X1, double Y1) _ext;
    private void Boxes()
    {
        if (ReferenceEquals(_boxFor, Lines) && _boxes.Length == Lines.Count) return;
        _boxFor = Lines;
        _boxes = new (double, double, double, double)[Lines.Count];
        double ex0 = double.MaxValue, ey0 = double.MaxValue, ex1 = double.MinValue, ey1 = double.MinValue;
        for (int i = 0; i < Lines.Count; i++)
        {
            double a0 = double.MaxValue, b0 = double.MaxValue, a1 = double.MinValue, b1 = double.MinValue;
            foreach (var p in Lines[i].Pts) { a0 = Math.Min(a0, p.X); a1 = Math.Max(a1, p.X); b0 = Math.Min(b0, p.Y); b1 = Math.Max(b1, p.Y); }
            _boxes[i] = (a0, b0, a1, b1);
            if (a1 >= a0) { ex0 = Math.Min(ex0, a0); ex1 = Math.Max(ex1, a1); ey0 = Math.Min(ey0, b0); ey1 = Math.Max(ey1, b1); }
        }
        _ext = (ex0, ey0, ex1, ey1);
        _order = Enumerable.Range(0, Lines.Count).OrderBy(i => Lines[i].W).ToArray();      // 가는 선 먼저(같은 굵기는 넣은 차례 그대로)
    }

    private (double X0, double Y0, double K, double Ox, double Oy) Base()
    {
        Boxes();
        double x0 = _ext.X0, y0 = _ext.Y0, x1 = _ext.X1, y1 = _ext.Y1;
        double w = Math.Max(x1 - x0, 1e-6), h = Math.Max(y1 - y0, 1e-6), pad = 12;
        double k = Math.Min((ActualWidth - 2 * pad) / w, (ActualHeight - 2 * pad) / h);
        return (x0, y0, k, pad + (ActualWidth - 2 * pad - w * k) / 2, pad + (ActualHeight - 2 * pad - h * k) / 2);
    }

    /// <summary>그 점이 가운데에 오게 확대하고 고리로 표시한다(목록의 줄을 눌렀을 때).</summary>
    /// <summary>★[JACK 1211 스샷 «원 위치가 실제 문제점 위치하고 안 맞아»] 화면 가운데(관 모양의 가운데)와 고리 자리(문제 자리)가 다를 때 — 고리는 문제 자리에.</summary>
    internal void Focus(P2 center, double span, P2 mark) { Focus(center, span); if (_mark != null) { _mark = mark; InvalidateVisual(); } }

    internal void Focus(P2 at, double span)
    {
        if (Lines.Count == 0 || ActualWidth < 20) return;
        Bubble = null;
        var b = Base();
        _zoom = Math.Clamp(Math.Min(ActualWidth, ActualHeight) / Math.Max(span * b.K, 1e-6), 1, 200000);
        double bx = b.Ox + (at.X - b.X0) * b.K, by = ActualHeight - (b.Oy + (at.Y - b.Y0) * b.K);
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        _px = -(bx - cx) * _zoom; _py = -(by - cy) * _zoom;
        _mark = at; _marks = null;
        InvalidateVisual();
        Moving();      // 목록 줄을 눌러 확대한 것도 «멈춤»으로(위성지도 따라 받기)
    }

    // [1210] 멀리서 볼 때의 한 덩어리 그림 — 색 · 굵기별 하나(창에 맞춘 좌표 · 확대 1 · 옮김 0) · 선 목록이나 창 크기가 바뀌면 다시
    private const int MergeAbove = 2500;
    private const double MergeZoomMax = 400;
    private List<(List<P2> Pts, Color C, double W)>? _mergedFor;
    private double _mergedW, _mergedH;
    private static readonly Dictionary<Color, SolidColorBrush> _brushes = new();
    private static SolidColorBrush BrushOf(Color c)
    {
        if (!_brushes.TryGetValue(c, out var br)) { br = new SolidColorBrush(c); br.Freeze(); if (_brushes.Count > 512) _brushes.Clear(); _brushes[c] = br; }
        return br;
    }
    // ★[JACK 1211 스샷 «급수관 작성 후 뷰 창이 엄청 버벅이고 느려져»] 급수관을 만들면 선이 도로(7만여 줄) + 급수관 토막까지 십수만 줄로 는다.
    //   우리 그리기 함수는 빨랐다(기록에 40 ms 넘는 줄 없음) → 느린 곳은 그 뒤 화면에 칠하는 쪽으로 보임(한 덩어리 그림의 마디 수에 비례).
    //   고침: 확대 단계(2 · 6 · 18 · 54 · 162 · 400배)마다 덩어리 그림을 따로 — 그 단계에서 화면의 0.7 화소보다 작은 선은 빼고, 0.5 화소보다 촘촘한 꼭짓점은 건너뛴다.
    private static readonly double[] MergeLevels = { 2, 6, 18, 54, 162, 400 };
    private readonly Dictionary<double, List<(Color C, double W, StreamGeometry G)>> _mergedBy = new();
    private List<(Color C, double W, StreamGeometry G)> Merge((double X0, double Y0, double K, double Ox, double Oy) b)
    {
        if (!(ReferenceEquals(_mergedFor, Lines) && _mergedW == ActualWidth && _mergedH == ActualHeight)) { _mergedBy.Clear(); _mergedFor = Lines; _mergedW = ActualWidth; _mergedH = ActualHeight; }
        double level = MergeLevels[^1];
        foreach (double lv in MergeLevels) if (_zoom <= lv) { level = lv; break; }
        if (_mergedBy.TryGetValue(level, out var have)) return have;
        var res = new List<(Color C, double W, StreamGeometry G)>();
        var open = new Dictionary<(Color, double), (StreamGeometry G, StreamGeometryContext X)>();
        var keys = new List<(Color, double)>();
        double hgt = ActualHeight;
        double tiny = 0.7 / level / Math.Max(b.K, 1e-12), step = 0.5 / level;      // tiny = 도면 길이(m) · step = 창 화소
        int kept = 0, nodes = 0;
        foreach (int li in _order)      // 가는 선 먼저(전과 같은 차례)
        {
            var it = Lines[li];
            if (it.Pts.Count < 2) continue;
            var bx = _boxes[li];
            if (bx.X1 - bx.X0 < tiny && bx.Y1 - bx.Y0 < tiny) continue;      // 이 단계에서 점보다 작은 선
            if (!open.TryGetValue((it.C, it.W), out var o)) { var ng = new StreamGeometry(); o = (ng, ng.Open()); open[(it.C, it.W)] = o; keys.Add((it.C, it.W)); }
            var last = new Point(b.Ox + (it.Pts[0].X - b.X0) * b.K, hgt - (b.Oy + (it.Pts[0].Y - b.Y0) * b.K));
            o.X.BeginFigure(last, false, false);
            kept++; nodes++;
            for (int i = 1; i < it.Pts.Count; i++)
            {
                var pt = new Point(b.Ox + (it.Pts[i].X - b.X0) * b.K, hgt - (b.Oy + (it.Pts[i].Y - b.Y0) * b.K));
                if (i < it.Pts.Count - 1 && Math.Abs(pt.X - last.X) < step && Math.Abs(pt.Y - last.Y) < step) continue;      // 끝점은 늘 넣는다
                o.X.LineTo(pt, true, false); last = pt; nodes++;
            }
        }
        foreach (var k in keys) { var o = open[k]; o.X.Close(); o.G.Freeze(); res.Add((k.Item1, k.Item2, o.G)); }
        _mergedBy[level] = res;
        DH.Pipe.Civil.PipeLog.Line($"[관망] 뷰 덩어리 그림 — 확대 단계 {level:0} · 선 {Lines.Count:N0} 가운데 {kept:N0} · 마디 {nodes:N0}");
        return res;
    }

    private static int _slowSaid;
    protected override void OnRender(DrawingContext dc)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { Paint(dc); }
        finally
        {
            // 그리기가 40 ms 넘으면 기록(다음에 재 보게 · 서른 번까지)
            if (clock.ElapsedMilliseconds >= 40 && _slowSaid < 30) { _slowSaid++; DH.Pipe.Civil.PipeLog.Line($"[관망] 뷰 그리기 {clock.ElapsedMilliseconds} ms — 선 {Lines.Count:N0} · 점 {Dots.Count:N0} · 확대 {_zoom:0.##}"); }
        }
    }

    private void Paint(DrawingContext dc)
    {
        dc.DrawRectangle(PipeUi.View, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Lines.Count == 0 || ActualWidth < 20 || ActualHeight < 20) return;
        var b = Base();
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        Point T(P2 p)
        {
            double bx = b.Ox + (p.X - b.X0) * b.K, by = ActualHeight - (b.Oy + (p.Y - b.Y0) * b.K);
            return new Point(cx + (bx - cx) * _zoom + _px, cy + (by - cy) * _zoom + _py);
        }
        if (BaseMap.Count > 0)
        {
            // ★[JACK 1210 스샷 «위성지도가 조각조각 끊어지게 보여»] 조각마다 반투명으로 그려, 조각이 겹친 띠(좌표계가 달라 조금씩 겹침)가 더 진하게 줄로 보였다
            //   → 조각은 불투명으로(이음매는 0.6 화소씩 겹쳐) 그리고, 어둡게 하는 막은 그 위에 한 번만 덮는다. 화면 밖 조각은 안 그린다
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            bool drew = false;
            foreach (var t in BaseMap)
            {
                var a = T(new P2(t.X0, t.Y1)); var z = T(new P2(t.X1, t.Y0));
                if (z.X <= a.X || z.Y <= a.Y || z.X < 0 || z.Y < 0 || a.X > ActualWidth || a.Y > ActualHeight) continue;
                dc.DrawImage(t.Image, new Rect(a.X - 0.6, a.Y - 0.6, z.X - a.X + 1.2, z.Y - a.Y + 1.2));
                drew = true;
            }
            if (drew) dc.DrawRectangle(BrushOf(Color.FromArgb(0x38, 0x13, 0x15, 0x17)), null, new Rect(0, 0, ActualWidth, ActualHeight));
            dc.Pop();
        }
        var pens = new Dictionary<(Color, double), Pen>();
        // 화면에 보이는 범위(도면 좌표 · 여유 조금) — 그 밖의 선은 건너뛴다
        double vx0 = b.X0 + (((0 - _px - cx) / _zoom + cx) - b.Ox) / b.K, vx1 = b.X0 + (((ActualWidth - _px - cx) / _zoom + cx) - b.Ox) / b.K;
        double vy1 = b.Y0 + ((ActualHeight - ((0 - _py - cy) / _zoom + cy)) - b.Oy) / b.K, vy0 = b.Y0 + ((ActualHeight - ((ActualHeight - _py - cy) / _zoom + cy)) - b.Oy) / b.K;
        double vm = (vx1 - vx0) * 0.02; vx0 -= vm; vx1 += vm; vy0 -= vm; vy1 += vm;
        // ★[JACK 1210 «뷰에서 줌인아웃 · 행동들이 너무 버벅여 — 전체적으로 다 부드러워야 · 객체 약 3만 개»]
        //   원인(코드): 휠 한 칸 · 끌기 한 번마다 보이는 선 하나하나의 그림을 새로 만들었다(멀리서 보면 3만 개 — 그림 3만 개 + 그리기 명령 3만 번).
        //   고침: 멀리서 볼 때(보이는 선이 많을 때)는 색 · 굵기별로 «한 덩어리 그림»을 선 목록 · 창 크기가 바뀔 때만 만들어 두고, 확대 · 옮김은 그 그림에 변환만 건다(그리기 명령 몇 번).
        //   가까이 볼 때(보이는 선이 적을 때)는 전처럼 보이는 선만 정확한 좌표로(아주 큰 확대에서 변환의 자릿수 한계를 피함).
        int seen = 0;
        if (_zoom <= MergeZoomMax)
            for (int li = 0; li < _boxes.Length && seen <= MergeAbove; li++) { var q = _boxes[li]; if (!(q.X1 < vx0 || q.X0 > vx1 || q.Y1 < vy0 || q.Y0 > vy1)) seen++; }
        bool merged = _zoom <= MergeZoomMax && seen > MergeAbove;
        if (merged)
        {
            var mergedNow = Merge(b);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            var mt = new MatrixTransform(_zoom, 0, 0, _zoom, cx - cx * _zoom + _px, cy - cy * _zoom + _py); mt.Freeze();
            dc.PushTransform(mt);
            foreach (var (c, w, g) in mergedNow)
            {
                var pen = new Pen(BrushOf(c), w / _zoom) { LineJoin = PenLineJoin.Round }; pen.Freeze();      // 변환이 굵기도 키우므로 나눠 둔다(화면에서는 늘 w)
                dc.DrawGeometry(null, pen, g);
            }
            dc.Pop(); dc.Pop();
        }
        else foreach (int li in _order)
        {
            var it = Lines[li];
            if (it.Pts.Count < 2) continue;
            var bx = _boxes[li];
            if (bx.X1 < vx0 || bx.X0 > vx1 || bx.Y1 < vy0 || bx.Y0 > vy1) continue;
            if (!pens.TryGetValue((it.C, it.W), out var pen)) { pen = new Pen(new SolidColorBrush(it.C), it.W) { LineJoin = PenLineJoin.Round }; pen.Freeze(); pens[(it.C, it.W)] = pen; }
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(T(it.Pts[0]), false, false);
                for (int i = 1; i < it.Pts.Count; i++) g.LineTo(T(it.Pts[i]), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
        if (Selected is { Count: > 0 } sels)
        {
            // 고른 관을 한 그림에 모아 흰 테 → 하늘색 순서로(여러 개여도 두 번만 그린다)
            var geo = new StreamGeometry();
            using (var g = geo.Open())
                foreach (var sel in sels)
                {
                    if (sel.Count < 2) continue;
                    g.BeginFigure(T(sel[0]), false, false);
                    for (int i = 1; i < sel.Count; i++) g.LineTo(T(sel[i]), true, false);
                }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(Brushes.White, 7) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
            dc.DrawGeometry(null, new Pen(BrushOf(SelColor), 3.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        }
        double dotK = Math.Clamp(Math.Sqrt(_zoom), 1, 3);
        var ringPens = new Dictionary<Color, Pen>();
        foreach (var d in Dots)
        {
            if (d.At.X < vx0 || d.At.X > vx1 || d.At.Y < vy0 || d.At.Y > vy1) continue;      // [1210] 화면 밖 점은 안 그린다 · 붓은 색마다 하나(굳힌 것)
            // ★[JACK 1207 «노란 점이 너무 커서 도면 오류가 잘 안 보여»] R < 0 = 속 빈 고리(크기 고정) — 밑의 선 끝이 보이게
            if (d.R < 0)
            {
                if (!ringPens.TryGetValue(d.C, out var rp)) { rp = new Pen(BrushOf(d.C), 1.3); rp.Freeze(); ringPens[d.C] = rp; }
                dc.DrawEllipse(null, rp, T(d.At), -d.R, -d.R);
            }
            else dc.DrawEllipse(BrushOf(d.C), null, T(d.At), d.R * dotK, d.R * dotK);
        }
        // ★[JACK 1211 «계량기 불러와도 뷰 창에 안 떠»] 계량기가 8,000개를 넘으면 아예 안 그리던 한도를 없앰 — 대신 색마다 한 덩어리 그림으로 한 번에 그린다(만 개가 넘어도 한 번)
        var sqGeo = new Dictionary<Color, (StreamGeometry G, StreamGeometryContext X)>();
        foreach (var q in Squares)
        {
            if (q.At.X < vx0 || q.At.X > vx1 || q.At.Y < vy0 || q.At.Y > vy1) continue;
            if (!sqGeo.TryGetValue(q.C, out var sg)) { var g = new StreamGeometry(); sg = (g, g.Open()); sqGeo[q.C] = sg; }
            var at = T(q.At); double hr = q.R * Math.Clamp(Math.Sqrt(_zoom) * 0.6, 1, 2.2);
            sg.X.BeginFigure(new Point(at.X - hr, at.Y - hr), false, true);
            sg.X.PolyLineTo(new[] { new Point(at.X + hr, at.Y - hr), new Point(at.X + hr, at.Y + hr), new Point(at.X - hr, at.Y + hr) }, true, false);
        }
        foreach (var kv in sqGeo)
        {
            kv.Value.X.Close(); kv.Value.G.Freeze();
            if (!ringPens.TryGetValue(kv.Key, out var sp)) { sp = new Pen(BrushOf(kv.Key), 1.3); sp.Freeze(); ringPens[kv.Key] = sp; }
            dc.DrawGeometry(null, sp, kv.Value.G);
        }
        double markR = 5.5 * Math.Clamp(Math.Sqrt(_zoom) * 0.6, 1, 1.8);
        foreach (var q in Marks)
        {
            if (q.At.X < vx0 || q.At.X > vx1 || q.At.Y < vy0 || q.At.Y > vy1) continue;
            var at = T(q.At);
            var tf = new MatrixTransform(markR, 0, 0, markR, at.X, at.Y); tf.Freeze();
            dc.PushTransform(tf);
            dc.DrawGeometry(BrushOf(q.C), null, q.Shape == 2 ? BowGeo : StarGeo);
            dc.Pop();
        }
        if (Reservoirs.Count > 0)
        {
            // ★[JACK 1204 «탱크 모양으로 찍혔어 — 레저버로»] EPANET 의 Reservoir 기호 = 위가 트인 네모 통(ㄷ 을 세운 꼴)에 물이 찬 모양.
            //   (위가 넓고 아래가 좁은 것은 Tank 기호다)
            var water = new SolidColorBrush(Color.FromRgb(0x3D, 0x8B, 0xFF)); var wall = new Pen(Brushes.White, 2) { LineJoin = PenLineJoin.Miter };
            const double rs = 9;
            foreach (var at in Reservoirs)
            {
                var c = T(at);
                dc.DrawRectangle(water, null, new Rect(c.X - rs, c.Y - rs / 2, rs * 2, rs * 1.5));
                var g = new StreamGeometry();
                using (var k = g.Open())
                {
                    k.BeginFigure(new Point(c.X - rs, c.Y - rs), false, false);
                    k.LineTo(new Point(c.X - rs, c.Y + rs), true, false); k.LineTo(new Point(c.X + rs, c.Y + rs), true, false); k.LineTo(new Point(c.X + rs, c.Y - rs), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(null, wall, g);
            }
        }
        if (Slides.Count + Fades.Count + Stages.Count + Ticks.Count > 0)
        {
            // 한 바퀴 안의 자리(0~1) → ① 지금(0~0.22) ② 움직임(0.22~0.62) ③ 나뉨(0.62~0.78) · 그 뒤 멈춤
            double ph = _animTimer is { IsEnabled: true } ? ((DateTime.UtcNow - _animT0).TotalSeconds % AnimCycle) / AnimCycle : 1;
            double k = Math.Clamp((ph - 0.22) / 0.40, 0, 1); k = k * k * (3 - 2 * k);      // 움직임(천천히 떠나 천천히 닿음)
            double s = Math.Clamp((ph - 0.62) / 0.16, 0, 1);                                // 나뉨
            // [JACK 1210 녹화 «미리보기가 그냥 깜박하고 만다»] 옮길 끝 · 지울 관이 없는 보정(나누기만)은 ① ② 가 빈 화면이라 2.88초 가운데 1초만 보였다 → 곧바로 나타나 끝까지 머문다(끝에서 잠깐 흐려져 되풀이)
            bool onlySplit = Slides.Count + Fades.Count == 0;
            if (onlySplit) s = Math.Clamp((ph - 0.04) / 0.14, 0, 1) * (ph > 0.93 ? Math.Max(0.25, (1 - ph) / 0.07) : 1);
            bool blink = ph < 0.22 && ((int)(ph / 0.055) % 2 == 1);
            var pink = Color.FromRgb(0xFF, 0x4F, 0xC8); var green = Color.FromRgb(0x4D, 0xFF, 0x9A); var third = Color.FromRgb(0xFF, 0xA6, 0x3D);
            var round = new Func<Brush, double, Pen>((br, w) => new Pen(br, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });
            StreamGeometry Geo(List<P2> pts)
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open()) { g.BeginFigure(T(pts[0]), false, false); for (int i = 1; i < pts.Count; i++) g.LineTo(T(pts[i]), true, false); }
                geo.Freeze(); return geo;
            }
            // 지워질 관: 깜박이다가 사라진다(밑의 원래 선은 바탕색으로 덮는다)
            foreach (var pts in Fades)
            {
                if (pts.Count < 2) continue;
                var geo = Geo(pts);
                if (k > 0) { dc.PushOpacity(k); dc.DrawGeometry(null, round(PipeUi.View, 7), geo); dc.Pop(); }
                dc.PushOpacity(blink ? 0.35 : 1 - k); dc.DrawGeometry(null, round(new SolidColorBrush(pink), 4.5), geo); dc.Pop();
            }
            // 옮기는 끝: 옛 마디(이웃 꼭짓점 → 지금 끝)를 지우며 새 마디(이웃 꼭짓점 → 움직이는 끝)를 그린다
            foreach (var (an, fr, to) in Slides)
            {
                Point a = T(an), f = T(fr), z = T(to), m = new(f.X + (z.X - f.X) * k, f.Y + (z.Y - f.Y) * k);
                if (k > 0) { dc.PushOpacity(Math.Min(1, k * 1.5)); dc.DrawLine(round(PipeUi.View, 7), a, f); dc.Pop(); }
                if (k > 0) dc.DrawLine(round(new SolidColorBrush(third), 3.2), a, m);      // 끝을 옮기는 관 = 셋째 색(주황)
                if (k < 1) { dc.PushOpacity(blink ? 0.4 : 1); dc.DrawEllipse(null, new Pen(new SolidColorBrush(pink), 2.2), f, 8, 8); dc.Pop(); }      // 지금 끝 = 분홍 고리
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(green), 1.6) { DashStyle = DashStyles.Dot }, z, 6, 6);                                  // 붙을 자리 = 초록 점선 고리
                dc.DrawEllipse(new SolidColorBrush(k >= 1 ? green : Colors.White), new Pen(Brushes.Black, 1), m, 4.5, 4.5);                               // 움직이는 끝
            }
            // 나뉜 두 쪽 · 나누는 자리
            if (s > 0)
            {
                dc.PushOpacity(s);
                foreach (var (pts, col) in Stages) if (pts.Count >= 2) dc.DrawGeometry(null, round(new SolidColorBrush(col), onlySplit ? 4.6 : 3.2), Geo(pts));
                dc.Pop();
                double r = 2 + 4 * s + (s < 1 ? 3 * Math.Sin(s * Math.PI) : 0);
                foreach (var t0 in Ticks) dc.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1.5), T(t0), r, r);
                if (onlySplit) { double w = 10 + 6 * Math.Sin(ph * Math.PI * 6); foreach (var t0 in Ticks) dc.DrawEllipse(null, new Pen(Brushes.White, 1.6), T(t0), w, w); }      // 나누는 자리 = 숨 쉬는 흰 고리
            }
        }
        if (Bubble is { } bub)
        {
            double dipB = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var bt = new FormattedText(bub.Text, System.Globalization.CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), 12.5, Brushes.White, dipB);
            var bp = T(bub.At);
            var box = new Rect(bp.X + 14, bp.Y - 34 - bt.Height / 2, bt.Width + 18, bt.Height + 10);
            var edge = new Pen(BrushOf(Color.FromRgb(0xFF, 0xD8, 0x4A)), 1.4); edge.Freeze();
            dc.DrawLine(edge, bp, new Point(box.Left + 8, box.Bottom));
            dc.DrawEllipse(null, edge, bp, 5, 5);
            dc.DrawRoundedRectangle(BrushOf(Color.FromArgb(0xE6, 0x20, 0x24, 0x28)), edge, box, 6, 6);
            dc.DrawText(bt, new Point(box.Left + 9, box.Top + 5));
        }
        if (Caption.Length > 0)
        {
            double dipC = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ft = new FormattedText(Caption, System.Globalization.CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), 13.5, Brushes.White, dipC) { MaxTextWidth = Math.Max(120, ActualWidth - 40) };
            ft.SetFontWeight(FontWeights.SemiBold);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x13, 0x15, 0x17)), new Pen(new SolidColorBrush(Color.FromRgb(0x4D, 0xFF, 0x9A)), 1), new Rect(10, 10, ft.Width + 20, ft.Height + 12), 6, 6);
            dc.DrawText(ft, new Point(20, 16));
        }
        if (Labels.Count > 0)
        {
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface("Malgun Gothic");
            foreach (var (at, text) in Labels)
            {
                var c = T(at);
                if (c.X < -40 || c.Y < -40 || c.X > ActualWidth + 40 || c.Y > ActualHeight + 40) continue;
                var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, face, 12, Brushes.White, dip);
                ft.SetFontWeight(FontWeights.SemiBold);
                dc.DrawText(ft, new Point(c.X + 8, c.Y - 16));
            }
        }
        if (_mark is { } mk) { var c = T(mk); dc.DrawEllipse(null, new Pen(Brushes.White, 2), c, 14, 14); dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0x27, 0xC8, 0xE6)), 2), c, 18, 18); }
        if (_marks is { Count: > 0 } mks)
        {
            var w = new Pen(Brushes.White, 2); var s = new Pen(new SolidColorBrush(Color.FromRgb(0x27, 0xC8, 0xE6)), 2);
            w.Freeze(); s.Freeze();
            foreach (var m in mks) { var c = T(m); dc.DrawEllipse(null, w, c, 10, 10); dc.DrawEllipse(null, s, c, 13, 13); }
        }
    }
}
