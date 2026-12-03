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
/// EPANET 의 Curve Editor — 원본(Dcurve.pas)과 같은 꼴.
/// ★[JACK 1203 스샷 «펌프 커브 창도 달라 — 똑같이 · Equation 도 없어 · 위치 모양 다 똑같이»]
///   위 = Curve ID · Description(이름표가 칸 위) / 그 아래 = Curve Type · Equation(읽기만) / 가운데 = 왼쪽 표(X · Y · 50줄) + 오른쪽 그림(빨간 선 · 축 눈금)
///   / 아래 = Load… · Save…(.crv) · OK · Cancel · Help.
/// 펌프 곡선: X = 유량(고른 흐름 단위) · Y = 양정(m).
///  · 점 하나 = 설계점 → 유량 0 에서 양정 1.33배 · 유량 2배에서 양정 0 (Head = A − B·Q²)
///  · 점 셋(첫 점의 유량 0) = 세 점을 지나는 Head = A − B·Q^C
///  · 그 밖 = 점을 곧게 이은 선(식 없음)
/// </summary>
internal sealed class EpaCurveWindow : Window
{
    /// <summary>곡선을 고친다(null = 새 곡선). 바뀌었으면 true.</summary>
    internal static bool Edit(string? id)
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return false;
        var cur = id == null ? null : s.P.Curves.FirstOrDefault(c => c.Id == id);
        var w = new EpaCurveWindow(s.P.Curves, cur, s.P.Hydro.FlowUnits);
        if (EpaStyle.ShowModal(w) != true) return false;
        s.SaveDirty = true;
        EpaMode.Touch(false);
        return true;
    }

    private const int MaxPoints = 50;      // 원본의 MAXPOINTS
    private readonly List<(TextBox X, TextBox Y)> _rows = new();
    private readonly Canvas _plot = new() { Background = Brushes.White, ClipToBounds = true };
    private readonly TextBlock _eq = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0) };
    private readonly TextBlock _hx = new(), _hy = new();
    private readonly ComboBox _type = new() { Width = 102, Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly string _flowUnit;
    private static readonly Brush LineB = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));

    private EpaCurveWindow(List<HydroCurve> all, HydroCurve? cur, string flowUnit)
    {
        _flowUnit = flowUnit;
        Title = "Curve Editor"; Width = 492; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        _eq.Foreground = ink;

        int next = 1;
        while (all.Any(c => c.Id == next.ToString(CultureInfo.InvariantCulture))) next++;
        var idBox = new TextBox { Text = cur?.Id ?? next.ToString(CultureInfo.InvariantCulture), Width = 102, Height = 22, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Left };
        var desc = new TextBox { Text = cur?.Description ?? "", Height = 22, Foreground = ink };
        foreach (string t in new[] { "VOLUME", "PUMP", "EFFICIENCY", "HEADLOSS" }) _type.Items.Add(t);      // 원본의 차례
        _type.SelectedItem = cur?.Type ?? "PUMP"; if (_type.SelectedIndex < 0) _type.SelectedIndex = 1;

        // 위 두 줄: 이름표가 칸 위에
        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(114) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 4; i++) top.RowDefinitions.Add(new RowDefinition());
        void Put(UIElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); top.Children.Add(e); }
        TextBlock Cap(string t, double up = 0) => new() { Text = t, Foreground = ink, Margin = new Thickness(0, up, 0, 2) };
        Put(Cap("Curve ID"), 0, 0); Put(Cap("Description"), 0, 1);
        Put(idBox, 1, 0); Put(desc, 1, 1);
        Put(Cap("Curve Type", 8), 2, 0); Put(Cap("Equation", 8), 2, 1);
        Put(_type, 3, 0);
        Put(new Border { Height = 22, Background = Background, BorderBrush = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0)), BorderThickness = new Thickness(1, 2, 1, 1), Child = _eq }, 3, 1);

        // 왼쪽 표: X · Y · 50줄
        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        for (int i = 0; i < MaxPoints; i++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            string tx = cur != null && i < cur.Pts.Count && cur.Pts[i].Length >= 2 ? cur.Pts[i][0].ToString("0.######", CultureInfo.InvariantCulture) : "";
            string ty = cur != null && i < cur.Pts.Count && cur.Pts[i].Length >= 2 ? cur.Pts[i][1].ToString("0.######", CultureInfo.InvariantCulture) : "";
            var bx = Cell(tx, i, 0); var by = Cell(ty, i, 1);
            Grid.SetRow(bx, i); Grid.SetColumn(bx, 0); table.Children.Add(bx);
            Grid.SetRow(by, i); Grid.SetColumn(by, 1); table.Children.Add(by);
            _rows.Add((bx, by));
        }
        Border HeadCell(TextBlock t) { t.Foreground = ink; t.Margin = new Thickness(9, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; return new Border { Width = 62, Height = 24, Background = Brushes.White, BorderBrush = LineB, BorderThickness = new Thickness(0, 0, 1, 1), Child = t }; }
        var heads = new StackPanel { Orientation = Orientation.Horizontal, Children = { HeadCell(_hx), HeadCell(_hy) } };
        var left = new DockPanel { Background = Brushes.White };
        DockPanel.SetDock(heads, Dock.Top); left.Children.Add(heads);
        left.Children.Add(new ScrollViewer { Content = table, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        var mid = new Grid { Height = 172 };
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(144) });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        var lb = new Border { Child = left, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        var rb = new Border { Child = _plot, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        Grid.SetColumn(lb, 0); Grid.SetColumn(rb, 2); mid.Children.Add(lb); mid.Children.Add(rb);

        var warn = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x20)), TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
        Button B(string t, Action run, bool cancel = false)
        {
            var b = new Button { Content = t, Width = 74, Height = 23, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var load = B("Load...", () => Load(desc)); load.Margin = new Thickness(0, 0, 14, 0);
        var save = B("Save...", () => Save(desc));
        var ok = B("OK", () =>
        {
            string id = idBox.Text.Trim();
            if (!HydroNames.Valid(id)) { warn.Text = "Curve ID — 빈칸 · «;» 없이 31자 안"; return; }
            if (all.Any(c => c.Id == id && !ReferenceEquals(c, cur))) { warn.Text = "같은 ID 의 곡선이 이미 있음"; return; }
            var pts = Points();
            if (pts.Count == 0) { warn.Text = "점이 하나 이상 있어야 함"; return; }
            var c2 = cur ?? new HydroCurve();
            c2.Id = id; c2.Description = desc.Text.Trim(); c2.Type = _type.SelectedItem as string ?? "PUMP"; c2.Pts = pts.Select(q => new[] { q.X, q.Y }).ToList();
            if (cur == null) all.Add(c2);
            DialogResult = true;
        });
        var cancel = B("Cancel", () => DialogResult = false, cancel: true); cancel.Margin = new Thickness(14, 0, 14, 0);
        var help = B("Help", EpaExtras.Help);
        var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 2), LastChildFill = false };
        DockPanel.SetDock(load, Dock.Left); DockPanel.SetDock(save, Dock.Left);
        DockPanel.SetDock(help, Dock.Right); DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(ok, Dock.Right);
        buttons.Children.Add(load); buttons.Children.Add(save); buttons.Children.Add(help); buttons.Children.Add(cancel); buttons.Children.Add(ok);

        var root = new StackPanel { Margin = new Thickness(8) };
        root.Children.Add(top);
        root.Children.Add(mid);
        root.Children.Add(warn);
        root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)), Margin = new Thickness(-8, 12, -8, 0) });
        root.Children.Add(buttons);
        Content = root;
        _type.SelectionChanged += (_, _) => { Heads(); Draw(); };
        Heads();
        Loaded += (_, _) => Draw();
    }

    private void Heads()
    {
        (_hx.Text, _hy.Text) = (_type.SelectedItem as string) switch
        {
            "EFFICIENCY" => ("Flow", "Efficiency"), "VOLUME" => ("Height", "Volume"), "HEADLOSS" => ("Flow", "Headloss"), _ => ("Flow", "Head"),
        };
    }

    private TextBox Cell(string text, int row, int col)
    {
        var tb = new TextBox { Text = text, Foreground = EpaBrowser.Ink, BorderBrush = LineB, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(6, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        tb.GotKeyboardFocus += (_, _) => { tb.SelectAll(); tb.BringIntoView(); };
        tb.TextChanged += (_, _) => { if (IsLoaded) Draw(); };
        tb.PreviewKeyDown += (_, e) =>
        {
            // Enter = 옆 칸 → 다음 줄의 첫 칸(원본의 표와 같은 흐름) · 위 / 아래 화살표 = 줄 옮기기
            if (e.Key == System.Windows.Input.Key.Space) { e.Handled = true; return; }
            int r = row, c = col;
            if (e.Key == System.Windows.Input.Key.Enter) { if (c == 0) c = 1; else { c = 0; r++; } }
            else if (e.Key == System.Windows.Input.Key.Down) r++;
            else if (e.Key == System.Windows.Input.Key.Up) r--;
            else return;
            e.Handled = true;
            if (r < 0 || r >= _rows.Count) return;
            (c == 0 ? _rows[r].X : _rows[r].Y).Focus();
        };
        return tb;
    }

    private List<(double X, double Y)> Points()
    {
        var pts = new List<(double, double)>();
        foreach (var (bx, by) in _rows)
            if (double.TryParse(bx.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse(by.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) pts.Add((x, y));
        return pts.OrderBy(q => q.Item1).ToList();
    }

    // 곡선 파일(.crv): «EPANET Curve Data» · 종류 · 설명 · 그 뒤 줄마다 «X  Y»
    private void Load(TextBox desc)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Open a Curve", Filter = "Curve files (*.CRV)|*.CRV|All files|*.*" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var lines = System.IO.File.ReadAllLines(d.FileName);
            if (lines.Length > 1) { string t = lines[1].Trim().ToUpperInvariant(); if (_type.Items.Contains(t)) _type.SelectedItem = t; }
            if (lines.Length > 2) desc.Text = lines[2];
            var vals = lines.Skip(3).Select(l => l.Split(new[] { ' ', (char)9 }, StringSplitOptions.RemoveEmptyEntries)).Where(t => t.Length >= 2).Take(MaxPoints).ToList();
            for (int i = 0; i < _rows.Count; i++) { _rows[i].X.Text = i < vals.Count ? vals[i][0] : ""; _rows[i].Y.Text = i < vals.Count ? vals[i][1] : ""; }
            Draw();
        }
        catch (System.Exception ex) { MessageBox.Show(this, "못 읽음 — " + ex.Message, "Curve Editor"); }
    }

    private void Save(TextBox desc)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Save Curve As", Filter = "Curve files (*.CRV)|*.CRV|All files|*.*", DefaultExt = "crv" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var lines = new List<string> { "EPANET Curve Data", _type.SelectedItem as string ?? "PUMP", desc.Text };
            foreach (var (bx, by) in _rows) if (bx.Text.Trim().Length > 0 && by.Text.Trim().Length > 0) lines.Add(bx.Text.Trim() + "  " + by.Text.Trim());
            System.IO.File.WriteAllLines(d.FileName, lines);
        }
        catch (System.Exception ex) { MessageBox.Show(this, "못 씀 — " + ex.Message, "Curve Editor"); }
    }

    /// <summary>보기 좋은 눈금 간격(1 · 2 · 5 × 10ⁿ).</summary>
    private static double Tick(double max, int about)
    {
        double raw = Math.Max(1e-12, max) / about, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / mag;
        return (n < 1.5 ? 1 : n < 3.5 ? 2 : n < 7.5 ? 5 : 10) * mag;
    }

    /// <summary>곡선 그림 — 빨간 선 · 검은 축 · 눈금. 펌프 곡선은 EPANET 과 같은 식으로 만든 곡선 + 위의 Equation 칸.</summary>
    private void Draw()
    {
        _plot.Children.Clear();
        _eq.Text = "";
        var pts = Points();
        string type = _type.SelectedItem as string ?? "PUMP";
        string F4(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var line = new List<(double X, double Y)>();
        if (type == "PUMP" && pts.Count == 1 && pts[0].X > 0 && pts[0].Y > 0)
        {
            double q1 = pts[0].X, h1 = pts[0].Y, a = h1 * 4 / 3, b = (a - h1) / (q1 * q1);
            for (int i = 0; i <= 40; i++) { double q = 2 * q1 * i / 40; line.Add((q, Math.Max(0, a - b * q * q))); }
            _eq.Text = $"Head = {a.ToString("0.00", CultureInfo.InvariantCulture)}-{b.ToString("G4", CultureInfo.InvariantCulture)}(Flow)^2.00";
        }
        else if (type == "PUMP" && pts.Count == 3 && Math.Abs(pts[0].X) < 1e-9 && pts[1].X > 0 && pts[2].X > pts[1].X && pts[0].Y > pts[1].Y && pts[1].Y > pts[2].Y)
        {
            double a = pts[0].Y, h4 = a - pts[1].Y, h5 = a - pts[2].Y;
            double c = Math.Log(h5 / h4) / Math.Log(pts[2].X / pts[1].X);
            double b = h4 / Math.Pow(pts[1].X, c);
            if (c > 0 && c < 20 && b > 0)
            {
                double qmax = Math.Pow(a / b, 1 / c);
                for (int i = 0; i <= 40; i++) { double q = qmax * i / 40; line.Add((q, Math.Max(0, a - b * Math.Pow(q, c)))); }
                _eq.Text = $"Head = {a.ToString("0.00", CultureInfo.InvariantCulture)}-{b.ToString("G4", CultureInfo.InvariantCulture)}(Flow)^{c.ToString("0.00", CultureInfo.InvariantCulture)}";
            }
            else _eq.Text = " Illegal pump curve.";
        }
        if (line.Count == 0) line.AddRange(pts);
        double w = _plot.ActualWidth > 10 ? _plot.ActualWidth : 316, h = _plot.ActualHeight > 10 ? _plot.ActualHeight : 170;
        const double L = 46, R = 14, T = 10, Bm = 36;
        double pw = w - L - R, ph = h - T - Bm;
        var ink = EpaBrowser.Ink;
        void Ln(double x1, double y1, double x2, double y2) => _plot.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = Brushes.Black, StrokeThickness = 1, SnapsToDevicePixels = true });
        TextBlock Txt(string s) { var t = new TextBlock { Text = s, FontSize = 10.5, Foreground = ink }; t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return t; }
        string xu = type == "VOLUME" ? "Height (m)" : $"Flow ({_flowUnit})", yu = type switch { "EFFICIENCY" => "Efficiency (%)", "VOLUME" => "Volume (cubic m)", "HEADLOSS" => "Headloss (m)", _ => "Head (m)" };
        var xl = Txt(xu); Canvas.SetLeft(xl, L + pw / 2 - xl.DesiredSize.Width / 2); Canvas.SetTop(xl, h - 17); _plot.Children.Add(xl);
        var yl = new TextBlock { Text = yu, FontSize = 10.5, Foreground = ink, LayoutTransform = new RotateTransform(-90) };
        yl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(yl, 4); Canvas.SetTop(yl, T + ph / 2 - yl.DesiredSize.Height / 2); _plot.Children.Add(yl);
        Ln(L, T, L, T + ph); Ln(L, T + ph, L + pw, T + ph);
        if (line.Count == 0) return;
        double xmax = Math.Max(1e-9, line.Max(q => q.X)), ymax = Math.Max(1e-9, line.Max(q => q.Y));
        double xt = Tick(xmax, 5), yt = Tick(ymax, 5);
        double x1v = xmax * 1.04, y1v = ymax * 1.06;
        Point P(double x, double y) => new(L + x / x1v * pw, T + ph - y / y1v * ph);
        for (double t = 0; t <= xmax + xt * 1e-6; t += xt)
        {
            double px = P(t, 0).X; Ln(px, T + ph, px, T + ph + 4);
            var lab = Txt(t.ToString("0.###", CultureInfo.InvariantCulture)); Canvas.SetLeft(lab, px - lab.DesiredSize.Width / 2); Canvas.SetTop(lab, T + ph + 5); _plot.Children.Add(lab);
        }
        for (double t = yt; t <= ymax + yt * 1e-6; t += yt)
        {
            double py = P(0, t).Y; Ln(L - 4, py, L, py);
            var lab = Txt(t.ToString("0.###", CultureInfo.InvariantCulture)); Canvas.SetLeft(lab, L - 7 - lab.DesiredSize.Width); Canvas.SetTop(lab, py - lab.DesiredSize.Height / 2); _plot.Children.Add(lab);
        }
        var pl = new Polyline { Stroke = Brushes.Red, StrokeThickness = 1 };
        foreach (var q in line) pl.Points.Add(P(q.X, q.Y));
        _plot.Children.Add(pl);
    }
}

internal static class EpaCanvasExt
{
    /// <summary>캔버스에 놓을 자리를 적고 돌려준다.</summary>
    internal static T At<T>(this T e, double left, double top) where T : UIElement { Canvas.SetLeft(e, left); Canvas.SetTop(e, top); return e; }
}
