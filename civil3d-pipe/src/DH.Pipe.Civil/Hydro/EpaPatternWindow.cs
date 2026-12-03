using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// EPANET 의 Pattern Editor — 패턴 ID · 설명 · 시간 간격마다의 곱수(가로로 늘어선 칸) + 막대 그림.
/// 시간 간격은 Times 옵션의 Pattern Time Step(처음 값 1 시간). 칸은 오른쪽 끝에서 Enter / Tab 으로 늘어난다.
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
        if (AcadApp.ShowModalWindow(w) != true) return false;
        s.SaveDirty = true;
        EpaMode.Touch(false);
        return true;
    }

    private readonly List<TextBox> _cells = new();
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly Canvas _plot = new() { Height = 150, Background = Brushes.White, ClipToBounds = true };

    private EpaPatternWindow(List<HydroPattern> all, HydroPattern? cur, string step)
    {
        Title = "Pattern Editor"; Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        int next = 1;
        while (all.Any(p => p.Id == next.ToString(CultureInfo.InvariantCulture))) next++;
        var idBox = new TextBox { Text = cur?.Id ?? next.ToString(CultureInfo.InvariantCulture), Width = 100, Height = 24, Foreground = ink };
        var desc = new TextBox { Text = cur?.Description ?? "", Height = 24, Foreground = ink };
        var mults = cur != null && cur.Mult.Count > 0 ? cur.Mult.ToList() : Enumerable.Repeat(1.0, 24).ToList();
        foreach (double m in mults) AddCell(m.ToString("0.####", CultureInfo.InvariantCulture));

        UIElement Line(string name, UIElement v)
        {
            var p = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var t = new TextBlock { Text = name, Width = 90, VerticalAlignment = VerticalAlignment.Center, Foreground = ink };
            DockPanel.SetDock(t, Dock.Left); p.Children.Add(t); p.Children.Add(v);
            return p;
        }
        var warn = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x20)), FontSize = 11.5 };
        Button B(string t, Action run, bool def = false, bool cancel = false, double w = 76)
        {
            var b = new Button { Content = t, Width = w, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(B("칸 더하기", () => { AddCell("1"); Draw(); }, w: 84));
        buttons.Children.Add(B("끝 칸 빼기", () => { if (_cells.Count > 1) { _row.Children.RemoveAt(_row.Children.Count - 1); _cells.RemoveAt(_cells.Count - 1); Draw(); } }, w: 84));
        buttons.Children.Add(B("OK", () =>
        {
            string id = idBox.Text.Trim();
            if (!HydroNames.Valid(id)) { warn.Text = "Pattern ID — 영문 · 숫자 31자 안"; return; }
            if (all.Any(p => p.Id == id && !ReferenceEquals(p, cur))) { warn.Text = "같은 ID 의 패턴이 이미 있음"; return; }
            var c2 = cur ?? new HydroPattern();
            c2.Id = id; c2.Description = desc.Text.Trim(); c2.Mult = Values();
            if (cur == null) all.Add(c2);
            DialogResult = true;
        }, def: true));
        buttons.Children.Add(B("Cancel", () => DialogResult = false, cancel: true));

        var root = new StackPanel { Margin = new Thickness(10) };
        root.Children.Add(Line("Pattern ID", new StackPanel { Orientation = Orientation.Horizontal, Children = { idBox } }));
        root.Children.Add(Line("Description", desc));
        root.Children.Add(new TextBlock { Text = $"Multipliers — 시간 간격 {step}", Foreground = ink, Margin = new Thickness(0, 6, 0, 2) });
        root.Children.Add(new ScrollViewer { Content = _row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Height = 62 });
        root.Children.Add(new Border { Child = _plot, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 0) });
        root.Children.Add(warn);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => Draw();
    }

    private void AddCell(string text)
    {
        int n = _cells.Count + 1;
        var tb = new TextBox { Text = text, Width = 48, Height = 22, Foreground = EpaBrowser.Ink, TextAlignment = TextAlignment.Right };
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        tb.LostKeyboardFocus += (_, _) => Draw();
        var cell = new StackPanel { Margin = new Thickness(0, 0, 1, 0) };
        cell.Children.Add(new TextBlock { Text = n.ToString(CultureInfo.InvariantCulture), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10.5, Foreground = EpaBrowser.Ink });
        cell.Children.Add(tb);
        _row.Children.Add(cell); _cells.Add(tb);
    }

    private List<double> Values() => _cells.Select(c => double.TryParse(c.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 1.0).ToList();

    private void Draw()
    {
        _plot.Children.Clear();
        var v = Values();
        if (v.Count == 0) return;
        double w = _plot.ActualWidth > 10 ? _plot.ActualWidth : 590, h = _plot.Height, top = Math.Max(1e-6, v.Max()) * 1.1;
        const double L = 34, Bm = 16;
        double bw = (w - L - 6) / v.Count;
        double avg = v.Average();
        for (int i = 0; i < v.Count; i++)
        {
            double bh = Math.Max(0, v[i]) / top * (h - Bm - 6);
            var r = new Rectangle { Width = Math.Max(1, bw - 1), Height = bh, Fill = new SolidColorBrush(Color.FromRgb(0x4F, 0x81, 0xBD)) };
            Canvas.SetLeft(r, L + i * bw); Canvas.SetTop(r, h - Bm - bh);
            _plot.Children.Add(r);
        }
        var avgLine = new Line { X1 = L, X2 = w - 6, Y1 = h - Bm - avg / top * (h - Bm - 6), Y2 = h - Bm - avg / top * (h - Bm - 6), Stroke = Brushes.Red, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } };
        _plot.Children.Add(avgLine);
        var t = new TextBlock { Text = $"Avg. = {avg:0.00}", FontSize = 10.5, Foreground = Brushes.Red };
        Canvas.SetLeft(t, L + 4); Canvas.SetTop(t, 2); _plot.Children.Add(t);
        var y0 = new TextBlock { Text = "0", FontSize = 10, Foreground = EpaBrowser.Ink }; Canvas.SetLeft(y0, 20); Canvas.SetTop(y0, h - Bm - 8); _plot.Children.Add(y0);
        var y1 = new TextBlock { Text = top.ToString("0.0", CultureInfo.InvariantCulture), FontSize = 10, Foreground = EpaBrowser.Ink }; Canvas.SetLeft(y1, 4); Canvas.SetTop(y1, 0); _plot.Children.Add(y1);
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
        return AcadApp.ShowModalWindow(w) == true ? w._box.Text : null;
    }

    /// <summary>글을 보여 주기만 한다(Status Report · Full Report) — EPANET 의 보고서 창.</summary>
    internal static void View(string title, string text)
    {
        if (PipeLog.Headless) return;
        var w = new EpaTextWindow(title, text, "");
        w._box.IsReadOnly = true; w.Width = 760; w.Height = 560;
        AcadApp.ShowModalWindow(w);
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
