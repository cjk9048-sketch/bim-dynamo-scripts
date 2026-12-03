using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// EPANET 의 Pattern Editor — 원본(Dpattern.pas)과 같은 꼴.
/// ★[JACK 1203 스샷 «우린 칸 더하기 뭐 이렇게 되어 있는데 그냥 EPANET 똑같이»]
///   위 = Pattern ID · Description(이름표가 칸 위) / 가운데 = 표(Time Period 줄 · Multiplier 줄 · 처음 24칸 · 빈 칸 · 마지막 칸에서 Enter 면 한 칸 늘어남)
///   / 아래 = 계단 그림(연분홍 면 · 검은 테 · 파란 평균선 · «Time (Time Period = 1:00 hrs)») / 단추 = Load… · Save…(.pat) · OK · Cancel · Help.
/// </summary>
internal sealed class EpaPatternWindow : Window
{
    /// <summary>패턴을 고친다(null = 새 패턴). 바뀌었으면 true.</summary>
    internal static bool Edit(string? id)
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return false;
        var cur = id == null ? null : s.P.Patterns.FirstOrDefault(p => p.Id == id);
        var w = new EpaPatternWindow(s.P.Patterns, cur, s.P.Hydro.Ex("T:PatStep", "1:00"));
        if (EpaStyle.ShowModal(w) != true) return false;
        s.SaveDirty = true;
        EpaMode.Touch(false);
        return true;
    }

    private const int MaxPeriods = 24;      // 원본의 MAXPERIODS — 처음 보이는 칸 수
    private const double HeadW = 96, CellW = 49, RowH = 24;
    private readonly List<TextBox> _cells = new();
    private readonly Grid _grid = new();
    private readonly Canvas _plot = new() { Height = 158, Background = Brushes.White, ClipToBounds = true };
    private readonly string _step;
    private static readonly Brush LineB = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));

    private EpaPatternWindow(List<HydroPattern> all, HydroPattern? cur, string step)
    {
        _step = step;
        Title = "Pattern Editor"; Width = 700; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        int next = 1;
        while (all.Any(p => p.Id == next.ToString(CultureInfo.InvariantCulture))) next++;
        var idBox = new TextBox { Text = cur?.Id ?? next.ToString(CultureInfo.InvariantCulture), Width = 100, Height = 22, Foreground = ink, BorderThickness = new Thickness(0, 0, 0, 1) };
        var desc = new TextBox { Text = cur?.Description ?? "", Height = 22, Foreground = ink, BorderThickness = new Thickness(0, 0, 0, 1) };

        // 위: 이름표가 칸 위에
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(114) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
        top.RowDefinitions.Add(new RowDefinition()); top.RowDefinitions.Add(new RowDefinition());
        void Put(UIElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); top.Children.Add(e); }
        Put(new TextBlock { Text = "Pattern ID", Foreground = ink, Margin = new Thickness(0, 0, 0, 3) }, 0, 0);
        Put(new TextBlock { Text = "Description", Foreground = ink, Margin = new Thickness(0, 0, 0, 3) }, 0, 1);
        idBox.HorizontalAlignment = HorizontalAlignment.Left;
        Put(idBox, 1, 0); Put(desc, 1, 1);

        // 가운데: 표
        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowH) });
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HeadW) });
        AddHead("Time Period", 0); AddHead("Multiplier", 1);
        var mults = cur?.Mult ?? new List<double>();
        for (int i = 0; i < Math.Max(MaxPeriods, mults.Count); i++) AddCol(i < mults.Count ? mults[i].ToString("0.####", CultureInfo.InvariantCulture) : "");
        var scroll = new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Visible, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Background = Brushes.White };
        _scroll = scroll;

        var warn = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x20)), FontSize = 11.5 };
        Button B(string t, Action run, bool def = false, bool cancel = false)
        {
            var b = new Button { Content = t, Width = 74, Height = 23, IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var load = B("Load...", () => Load(desc)); load.Margin = new Thickness(0, 0, 14, 0);
        var save = B("Save...", () => Save(desc));
        var ok = B("OK", () =>
        {
            string id = idBox.Text.Trim();
            if (!HydroNames.Valid(id)) { warn.Text = "Pattern ID — 빈칸 · «;» 없이 31자 안"; return; }
            if (all.Any(p => p.Id == id && !ReferenceEquals(p, cur))) { warn.Text = "같은 ID 의 패턴이 이미 있음"; return; }
            var c2 = cur ?? new HydroPattern();
            var v = Values();
            c2.Id = id; c2.Description = desc.Text.Trim(); c2.Mult = v.Count > 0 ? v : new List<double> { 1 };
            if (cur == null) all.Add(c2);
            DialogResult = true;
        });      // Enter 는 표에서 «다음 칸»이라 기본 단추로 두지 않는다(원본과 같음)
        var cancel = B("Cancel", () => DialogResult = false, cancel: true); cancel.Margin = new Thickness(14, 0, 14, 0);
        var help = B("Help", EpaExtras.Help);      // 꼴은 EpaStyle(둥근 흰 단추)
        var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(load, Dock.Left); DockPanel.SetDock(save, Dock.Left);
        DockPanel.SetDock(help, Dock.Right); DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(ok, Dock.Right);
        buttons.Children.Add(load); buttons.Children.Add(save); buttons.Children.Add(help); buttons.Children.Add(cancel); buttons.Children.Add(ok);

        var root = new StackPanel { Margin = new Thickness(8) };
        root.Children.Add(top);
        root.Children.Add(new Border { Child = scroll, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
        root.Children.Add(new Border { Child = _plot, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 0) });
        root.Children.Add(warn);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => { Draw(); if (_cells.Count > 0) _cells[0].Focus(); };
    }

    private readonly ScrollViewer _scroll;

    private void AddHead(string text, int row)
    {
        var b = new Border { BorderBrush = LineB, BorderThickness = new Thickness(0, 0, 1, 1), Background = Brushes.White, Child = new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink } };
        Grid.SetRow(b, row); Grid.SetColumn(b, 0); _grid.Children.Add(b);
    }

    private void AddCol(string text)
    {
        int n = _cells.Count + 1;
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellW) });
        var head = new Border { BorderBrush = LineB, BorderThickness = new Thickness(0, 0, 1, 1), Background = Brushes.White, Child = new TextBlock { Text = n.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink } };
        Grid.SetRow(head, 0); Grid.SetColumn(head, n); _grid.Children.Add(head);
        var tb = new TextBox { Text = text, Foreground = EpaBrowser.Ink, BorderBrush = LineB, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(4, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        int index = n - 1;
        tb.GotKeyboardFocus += (_, _) => { tb.SelectAll(); tb.BringIntoView(); };
        tb.TextChanged += (_, _) => { if (IsLoaded) Draw(); };
        tb.PreviewKeyDown += (_, e) =>
        {
            // 원본: Enter = 오른쪽 칸으로 · 마지막 칸이면 한 칸 늘림 / 빈칸(Space)은 못 넣음
            if (e.Key == System.Windows.Input.Key.Space) { e.Handled = true; return; }
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            if (index == _cells.Count - 1) AddCol("");
            _cells[index + 1].Focus();
        };
        Grid.SetRow(tb, 1); Grid.SetColumn(tb, n); _grid.Children.Add(tb);
        _cells.Add(tb);
    }

    /// <summary>넣은 곱수들 — 빈 칸은 건너뛴다(원본과 같음).</summary>
    private List<double> Values()
    {
        var v = new List<double>();
        foreach (var c in _cells) if (c.Text.Trim().Length > 0 && double.TryParse(c.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) v.Add(x);
        return v;
    }

    private void SetValues(IReadOnlyList<string> vals)
    {
        while (_cells.Count < vals.Count) AddCol("");
        for (int i = 0; i < _cells.Count; i++) _cells[i].Text = i < vals.Count ? vals[i] : "";
        Draw();
    }

    // 패턴 파일(.pat): 첫 줄 «EPANET Pattern Data» · 둘째 줄 설명 · 그 뒤 줄마다 곱수 하나
    private void Load(TextBox desc)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Open a Pattern", Filter = "Pattern files (*.PAT)|*.PAT|All files|*.*" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var lines = System.IO.File.ReadAllLines(d.FileName);
            if (lines.Length > 1) desc.Text = lines[1];
            SetValues(lines.Skip(2).Select(l => l.Trim()).Where(l => l.Length > 0).ToList());
        }
        catch (System.Exception ex) { MessageBox.Show(this, "못 읽음 — " + ex.Message, "Pattern Editor"); }
    }

    private void Save(TextBox desc)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Save Pattern As", Filter = "Pattern files (*.PAT)|*.PAT|All files|*.*", DefaultExt = "pat" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var lines = new List<string> { "EPANET Pattern Data", desc.Text };
            lines.AddRange(_cells.Select(c => c.Text.Trim()).Where(t => t.Length > 0));
            System.IO.File.WriteAllLines(d.FileName, lines);
        }
        catch (System.Exception ex) { MessageBox.Show(this, "못 씀 — " + ex.Message, "Pattern Editor"); }
    }

    /// <summary>계단 그림 — 연분홍 면 · 검은 테 · 칸마다 세로줄 · 파란 평균선 · 축 눈금.</summary>
    private void Draw()
    {
        _plot.Children.Clear();
        var v = Values();
        double w = _plot.ActualWidth > 10 ? _plot.ActualWidth : 680, h = _plot.Height;
        const double L = 56, R = 34, T = 10, Bm = 34;
        double pw = w - L - R, ph = h - T - Bm;
        var ink = EpaBrowser.Ink;
        void Txt(string s, double x, double y, double size = 10.5, bool center = false)
        {
            var t = new TextBlock { Text = s, FontSize = size, Foreground = ink };
            if (center) { t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); x -= t.DesiredSize.Width / 2; }
            Canvas.SetLeft(t, x); Canvas.SetTop(t, y); _plot.Children.Add(t);
        }
        void Ln(double x1, double y1, double x2, double y2, Brush b, double th = 1) => _plot.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = b, StrokeThickness = th, SnapsToDevicePixels = true });
        Txt($"Time (Time Period = {_step} hrs)", L + pw / 2, h - 16, 10.5, true);
        Ln(L, T, L, T + ph, Brushes.Black); Ln(L, T + ph, L + pw, T + ph, Brushes.Black);
        if (v.Count == 0) { Txt("0", L - 3, T + ph + 3, 10.5, true); return; }
        double max = Math.Max(1e-9, v.Max());
        // 보기 좋은 눈금 간격(0.1 · 0.2 · 0.5 · 1 …)
        double raw = max / 4, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), nrm = raw / mag;
        double tick = (nrm < 1.5 ? 1 : nrm < 3.5 ? 2 : nrm < 7.5 ? 5 : 10) * mag;
        double topV = Math.Ceiling(max / tick - 1e-9) * tick;
        if (topV < max * 1.02) topV += tick * 0.25;
        double Y(double val) => T + ph - Math.Max(0, val) / topV * ph;
        double X(int i) => L + pw * i / v.Count;
        var fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x80, 0x80));
        for (int i = 0; i < v.Count; i++)
        {
            double y = Y(v[i]);
            var r = new Rectangle { Width = X(i + 1) - X(i), Height = Math.Max(0, T + ph - y), Fill = fill, Stroke = Brushes.Black, StrokeThickness = 1, SnapsToDevicePixels = true };
            Canvas.SetLeft(r, X(i)); Canvas.SetTop(r, y); _plot.Children.Add(r);
        }
        for (double t = 0; t <= topV + 1e-9; t += tick)
        {
            Ln(L - 4, Y(t), L, Y(t), Brushes.Black);
            var lab = new TextBlock { Text = t.ToString("0.###", CultureInfo.InvariantCulture), FontSize = 10.5, Foreground = ink };
            lab.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(lab, L - 7 - lab.DesiredSize.Width); Canvas.SetTop(lab, Y(t) - lab.DesiredSize.Height / 2); _plot.Children.Add(lab);
        }
        int every = Math.Max(1, (int)Math.Ceiling(v.Count / 24.0));
        for (int i = 0; i <= v.Count; i += every) { Ln(X(i), T + ph, X(i), T + ph + 4, Brushes.Black); Txt(i.ToString(CultureInfo.InvariantCulture), X(i), T + ph + 4, 10.5, true); }
        double avg = v.Average();
        Ln(L, Y(avg), L + pw, Y(avg), Brushes.Blue);
        var at = new TextBlock { Text = $"Avg. = {avg.ToString("0.00", CultureInfo.InvariantCulture)}", FontSize = 10.5, Foreground = ink, LayoutTransform = new RotateTransform(-90) };
        at.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(at, 6); Canvas.SetTop(at, T + ph / 2 - at.DesiredSize.Height / 2); _plot.Children.Add(at);
    }
}

/// <summary>EPANET 의 Simple Controls Editor · Rule-Based Controls Editor — 글을 그대로 고치는 창(줄마다 제어 한 개 · 규칙은 RULE … IF … THEN …).</summary>
internal sealed class EpaTextWindow : Window
{
    /// <summary>글을 고친다. OK 면 새 글, 아니면 null.</summary>
    internal static string? Edit(string title, string text, string hint)
    {
        if (PipeLog.Headless) return null;
        var w = new EpaTextWindow(title, text, hint);
        return EpaStyle.ShowModal(w) == true ? w._box.Text : null;
    }

    /// <summary>글을 보여 주기만 한다(Status Report · Full Report) — EPANET 의 보고서 창.</summary>
    internal static void View(string title, string text)
    {
        if (PipeLog.Headless) return;
        var w = new EpaTextWindow(title, text, "");
        w._box.IsReadOnly = true; w.Width = 760; w.Height = 560;
        EpaStyle.ShowModal(w);
    }

    private readonly TextBox _box;

    private EpaTextWindow(string title, string text, string hint)
    {
        Title = title; Width = 520; Height = 380; ResizeMode = ResizeMode.CanResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        _box = new TextBox { Text = text, AcceptsReturn = true, AcceptsTab = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 12.5, Foreground = EpaBrowser.Ink, TextWrapping = TextWrapping.NoWrap };
        var ok = new Button { Content = "OK", Width = 76, Height = 24, Margin = new Thickness(6, 0, 0, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsCancel = true };
        ok.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } };
        var note = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0) };
        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        DockPanel.SetDock(note, Dock.Bottom); root.Children.Add(note);
        root.Children.Add(_box);
        Content = root;
    }
}
