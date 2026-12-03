using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// EPANET 의 Curve Editor — 곡선 ID · 설명 · 종류(PUMP · EFFICIENCY · VOLUME · HEADLOSS) · X / Y 표 + 곡선 그림 · 식.
/// 펌프 곡선: X = 유량(고른 흐름 단위) · Y = 양정(m).
///  · 점 하나 = 설계점 → EPANET 과 같은 곡선(유량 0 에서 양정 1.33배 · 유량 2배에서 양정 0 · Head = A − B·Q²)
///  · 점 셋(첫 점의 유량 0) = 세 점을 지나는 Head = A − B·Q^C
///  · 그 밖 = 점을 곧게 이은 선
/// ★[JACK 1203 스샷 «펌프 커브 곡선이 안 나와»] 표 옆에 곡선 그림을 그린다(값을 고치면 바로 다시).
/// </summary>
internal sealed class EpaCurveWindow : Window
{
    private sealed class Row { public string X { get; set; } = ""; public string Y { get; set; } = ""; }

    /// <summary>곡선을 고친다(null = 새 곡선). 바뀌었으면 true.</summary>
    internal static bool Edit(string? id)
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return false;
        var cur = id == null ? null : s.P.Curves.FirstOrDefault(c => c.Id == id);
        var w = new EpaCurveWindow(s.P.Curves, cur, s.P.Hydro.FlowUnits);
        if (AcadApp.ShowModalWindow(w) != true) return false;
        s.SaveDirty = true;
        EpaMode.Touch(false);
        return true;
    }

    private readonly ObservableCollection<Row> _rows = new();
    private readonly Canvas _plot = new() { Width = 300, Height = 250, Background = Brushes.White, ClipToBounds = true };
    private readonly TextBlock _eq = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 11.5 };
    private readonly ComboBox _type = new() { Width = 120, Height = 24 };
    private readonly string _flowUnit;

    private EpaCurveWindow(List<HydroCurve> all, HydroCurve? cur, string flowUnit)
    {
        _flowUnit = flowUnit;
        Title = "Curve Editor"; Width = 640; Height = 430; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        _eq.Foreground = ink;

        int next = 1;
        while (all.Any(c => c.Id == next.ToString(CultureInfo.InvariantCulture))) next++;
        var idBox = new TextBox { Text = cur?.Id ?? next.ToString(CultureInfo.InvariantCulture), Width = 90, Height = 24, Foreground = ink };
        var desc = new TextBox { Text = cur?.Description ?? "", Height = 24, Foreground = ink };
        foreach (string t in new[] { "PUMP", "EFFICIENCY", "VOLUME", "HEADLOSS" }) _type.Items.Add(t);
        _type.SelectedItem = cur?.Type ?? "PUMP"; if (_type.SelectedIndex < 0) _type.SelectedIndex = 0;

        if (cur != null) foreach (var q in cur.Pts) if (q.Length >= 2) _rows.Add(new Row { X = q[0].ToString("0.######", CultureInfo.InvariantCulture), Y = q[1].ToString("0.######", CultureInfo.InvariantCulture) });
        var grid = new DataGrid
        {
            ItemsSource = _rows, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            Foreground = ink, GridLinesVisibility = DataGridGridLinesVisibility.All, Width = 190,
        };
        var xcol = new DataGridTextColumn { Header = "Flow", Binding = new Binding("X") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
        var ycol = new DataGridTextColumn { Header = "Head", Binding = new Binding("Y") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
        grid.Columns.Add(xcol); grid.Columns.Add(ycol);
        void Heads()
        {
            (xcol.Header, ycol.Header) = (_type.SelectedItem as string) switch
            {
                "EFFICIENCY" => ("Flow", "Efficiency"), "VOLUME" => ("Height", "Volume"), "HEADLOSS" => ("Flow", "Headloss"), _ => ("Flow", "Head"),
            };
        }
        void Later() => Dispatcher.BeginInvoke(new Action(Draw), System.Windows.Threading.DispatcherPriority.Background);
        _type.SelectionChanged += (_, _) => { Heads(); Draw(); };
        grid.CellEditEnding += (_, _) => Later();
        grid.RowEditEnding += (_, _) => Later();
        _rows.CollectionChanged += (_, _) => Later();
        Heads();

        UIElement Line(string name, UIElement v)
        {
            var p = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var t = new TextBlock { Text = name, Width = 90, VerticalAlignment = VerticalAlignment.Center, Foreground = ink };
            DockPanel.SetDock(t, Dock.Left); p.Children.Add(t); p.Children.Add(v);
            return p;
        }
        var warn = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x20)), TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
        Button B(string t, Action run, bool def = false, bool cancel = false)
        {
            var b = new Button { Content = t, Width = 76, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(B("OK", () =>
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            string id = idBox.Text.Trim();
            if (id.Length == 0 || id.Length > 31 || id.Any(c => c >= 128 || !(char.IsLetterOrDigit(c) || c is '_' or '-'))) { warn.Text = "Curve ID — 영문 · 숫자 31자 안"; return; }
            if (all.Any(c => c.Id == id && !ReferenceEquals(c, cur))) { warn.Text = "같은 ID 의 곡선이 이미 있음"; return; }
            var pts = Points();
            if (pts.Count == 0) { warn.Text = "점이 하나 이상 있어야 함"; return; }
            var c2 = cur ?? new HydroCurve();
            c2.Id = id; c2.Description = desc.Text.Trim(); c2.Type = _type.SelectedItem as string ?? "PUMP"; c2.Pts = pts.Select(q => new[] { q.X, q.Y }).ToList();
            if (cur == null) all.Add(c2);
            DialogResult = true;
        }, def: true));
        buttons.Children.Add(B("Cancel", () => DialogResult = false, cancel: true));

        var root = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel();
        top.Children.Add(Line("Curve ID", new StackPanel { Orientation = Orientation.Horizontal, Children = { idBox } }));
        top.Children.Add(Line("Description", desc));
        top.Children.Add(Line("Curve Type", new StackPanel { Orientation = Orientation.Horizontal, Children = { _type } }));
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        DockPanel.SetDock(warn, Dock.Bottom); root.Children.Add(warn);
        var right = new StackPanel { Margin = new Thickness(10, 6, 0, 0) };
        right.Children.Add(new Border { Child = _plot, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
        right.Children.Add(_eq);
        DockPanel.SetDock(right, Dock.Right); root.Children.Add(right);
        root.Children.Add(new Border { Child = grid, Margin = new Thickness(0, 6, 0, 0) });
        Content = root;
        Loaded += (_, _) => Draw();
    }

    private List<(double X, double Y)> Points()
    {
        var pts = new List<(double, double)>();
        foreach (var r in _rows)
            if (double.TryParse((r.X ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse((r.Y ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) pts.Add((x, y));
        return pts.OrderBy(q => q.Item1).ToList();
    }

    /// <summary>곡선 그림 — 눈금 · 점 · 선. 펌프 곡선은 EPANET 과 같은 식으로 만든 곡선을 그린다.</summary>
    private void Draw()
    {
        _plot.Children.Clear();
        _eq.Text = "";
        var pts = Points();
        string type = _type.SelectedItem as string ?? "PUMP";
        var line = new List<(double X, double Y)>();
        if (type == "PUMP" && pts.Count == 1 && pts[0].X > 0 && pts[0].Y > 0)
        {
            // 설계점 하나: 유량 0 에서 양정 4/3 배 · 유량 2 배에서 양정 0 을 지나는 Head = A − B·Q²
            double q1 = pts[0].X, h1 = pts[0].Y, a = h1 * 4 / 3, b = (a - h1) / (q1 * q1);
            for (int i = 0; i <= 40; i++) { double q = 2 * q1 * i / 40; line.Add((q, Math.Max(0, a - b * q * q))); }
            _eq.Text = $"Head = {a:0.##} − {b:0.######}·(Flow)^2.00";
        }
        else if (type == "PUMP" && pts.Count == 3 && Math.Abs(pts[0].X) < 1e-9 && pts[1].X > 0 && pts[2].X > pts[1].X && pts[0].Y > pts[1].Y && pts[1].Y > pts[2].Y)
        {
            // 세 점(첫 점의 유량 0): Head = A − B·Q^C
            double a = pts[0].Y, h4 = a - pts[1].Y, h5 = a - pts[2].Y;
            double c = Math.Log(h5 / h4) / Math.Log(pts[2].X / pts[1].X);
            double b = h4 / Math.Pow(pts[1].X, c);
            if (c > 0 && c < 20 && b > 0)
            {
                double qmax = Math.Pow(a / b, 1 / c);
                for (int i = 0; i <= 40; i++) { double q = qmax * i / 40; line.Add((q, Math.Max(0, a - b * Math.Pow(q, c)))); }
                _eq.Text = $"Head = {a:0.##} − {b:0.######}·(Flow)^{c:0.00}";
            }
        }
        if (line.Count == 0) line.AddRange(pts);
        if (line.Count == 0) return;
        double x1 = Math.Max(line.Max(q => q.X), pts.Count > 0 ? pts.Max(q => q.X) : 0), y1 = Math.Max(line.Max(q => q.Y), pts.Count > 0 ? pts.Max(q => q.Y) : 0);
        if (x1 <= 0) x1 = 1; if (y1 <= 0) y1 = 1;
        x1 *= 1.05; y1 *= 1.08;
        const double L = 44, R = 10, T = 10, Bm = 30;
        double W = _plot.Width - L - R, H = _plot.Height - T - Bm;
        Point P(double x, double y) => new(L + x / x1 * W, T + H - y / y1 * H);
        var gray = new SolidColorBrush(Color.FromRgb(0xD8, 0xDC, 0xE0)); var ink = EpaBrowser.Ink;
        for (int i = 0; i <= 4; i++)
        {
            double gx = x1 * i / 4, gy = y1 * i / 4;
            _plot.Children.Add(new Line { X1 = P(gx, 0).X, Y1 = T, X2 = P(gx, 0).X, Y2 = T + H, Stroke = gray, StrokeThickness = 1 });
            _plot.Children.Add(new Line { X1 = L, Y1 = P(0, gy).Y, X2 = L + W, Y2 = P(0, gy).Y, Stroke = gray, StrokeThickness = 1 });
            var tx = new TextBlock { Text = gx.ToString(gx >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture), FontSize = 10, Foreground = ink };
            Canvas.SetLeft(tx, P(gx, 0).X - 10); Canvas.SetTop(tx, T + H + 2); _plot.Children.Add(tx);
            var ty = new TextBlock { Text = gy.ToString(gy >= 100 ? "0" : "0.##", CultureInfo.InvariantCulture), FontSize = 10, Foreground = ink, Width = L - 6, TextAlignment = TextAlignment.Right };
            Canvas.SetLeft(ty, 0); Canvas.SetTop(ty, P(0, gy).Y - 7); _plot.Children.Add(ty);
        }
        _plot.Children.Add(new Rectangle { Width = W, Height = H, Stroke = Brushes.Gray, StrokeThickness = 1 }.At(L, T));
        var pl = new Polyline { Stroke = Brushes.Blue, StrokeThickness = 1.8 };
        foreach (var q in line) pl.Points.Add(P(q.X, q.Y));
        _plot.Children.Add(pl);
        foreach (var q in pts)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Fill = Brushes.Red };
            Canvas.SetLeft(dot, P(q.X, q.Y).X - 3.5); Canvas.SetTop(dot, P(q.X, q.Y).Y - 3.5);
            _plot.Children.Add(dot);
        }
        string xu = type == "VOLUME" ? "Height (m)" : $"Flow ({_flowUnit})", yu = type switch { "EFFICIENCY" => "Efficiency (%)", "VOLUME" => "Volume (m³)", "HEADLOSS" => "Headloss (m)", _ => "Head (m)" };
        var xl = new TextBlock { Text = xu, FontSize = 10.5, Foreground = ink }; Canvas.SetLeft(xl, L + W / 2 - 30); Canvas.SetTop(xl, T + H + 15); _plot.Children.Add(xl);
        var yl = new TextBlock { Text = yu, FontSize = 10.5, Foreground = ink }; Canvas.SetLeft(yl, L + 4); Canvas.SetTop(yl, T + 1); _plot.Children.Add(yl);
    }
}

internal static class EpaCanvasExt
{
    /// <summary>캔버스에 놓을 자리를 적고 돌려준다.</summary>
    internal static T At<T>(this T e, double left, double top) where T : UIElement { Canvas.SetLeft(e, left); Canvas.SetTop(e, top); return e; }
}
