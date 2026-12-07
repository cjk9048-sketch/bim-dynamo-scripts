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
    /// <summary>점 옆에 쓰는 글(수요점 번호).</summary>
    internal List<(P2 At, string Text)> Labels = new();
    /// <summary>★[JACK 1204 «관로 선택 시 점이 아니라 선이 선택되는 걸로»] 고른 관 — 밝은 굵은 선으로 덧그린다.
    /// ★[JACK 1204 «목록에서 덮어서 다중 선택했으면 뷰도 다중 선택된 채로»] 여러 관을 함께 담는다.</summary>
    internal List<List<P2>>? Selected;
    /// <summary>공급 점(배수지 · 수원) — EPANET 의 Reservoir 기호로 그린다.</summary>
    internal List<P2> Reservoirs = new();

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
        Selected = lines;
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
        };
        MouseUp += (_, _) => { _dragging = false; ReleaseMouseCapture(); };
        Cursor = System.Windows.Input.Cursors.SizeAll;
    }

    /// <summary>전체가 보이게.</summary>
    internal void Fit() { _zoom = 1; _px = _py = 0; _mark = null; _marks = null; InvalidateVisual(); }

    private (double X0, double Y0, double K, double Ox, double Oy) Base()
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var it in Lines) foreach (var p in it.Pts) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
        double w = Math.Max(x1 - x0, 1e-6), h = Math.Max(y1 - y0, 1e-6), pad = 12;
        double k = Math.Min((ActualWidth - 2 * pad) / w, (ActualHeight - 2 * pad) / h);
        return (x0, y0, k, pad + (ActualWidth - 2 * pad - w * k) / 2, pad + (ActualHeight - 2 * pad - h * k) / 2);
    }

    /// <summary>그 점이 가운데에 오게 확대하고 고리로 표시한다(목록의 줄을 눌렀을 때).</summary>
    internal void Focus(P2 at, double span)
    {
        if (Lines.Count == 0 || ActualWidth < 20) return;
        var b = Base();
        _zoom = Math.Clamp(Math.Min(ActualWidth, ActualHeight) / Math.Max(span * b.K, 1e-6), 1, 200000);
        double bx = b.Ox + (at.X - b.X0) * b.K, by = ActualHeight - (b.Oy + (at.Y - b.Y0) * b.K);
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        _px = -(bx - cx) * _zoom; _py = -(by - cy) * _zoom;
        _mark = at; _marks = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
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
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            dc.PushOpacity(0.78);
            foreach (var t in BaseMap) { var a = T(new P2(t.X0, t.Y1)); var z = T(new P2(t.X1, t.Y0)); if (z.X > a.X && z.Y > a.Y) dc.DrawImage(t.Image, new Rect(a, z)); }
            dc.Pop(); dc.Pop();
        }
        var pens = new Dictionary<(Color, double), Pen>();
        foreach (var it in Lines.OrderBy(q => q.W))
        {
            if (it.Pts.Count < 2) continue;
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
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0x27, 0xC8, 0xE6)), 3.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
        }
        double dotK = Math.Clamp(Math.Sqrt(_zoom), 1, 3);
        foreach (var d in Dots)
        {
            // ★[JACK 1207 «노란 점이 너무 커서 도면 오류가 잘 안 보여»] R < 0 = 속 빈 고리(크기 고정) — 밑의 선 끝이 보이게
            if (d.R < 0) dc.DrawEllipse(null, new Pen(new SolidColorBrush(d.C), 1.3), T(d.At), -d.R, -d.R);
            else dc.DrawEllipse(new SolidColorBrush(d.C), null, T(d.At), d.R * dotK, d.R * dotK);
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
