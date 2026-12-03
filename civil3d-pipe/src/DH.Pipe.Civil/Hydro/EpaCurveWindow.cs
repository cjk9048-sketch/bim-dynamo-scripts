using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// EPANET 의 Curve Editor — 곡선 ID · 설명 · 종류(PUMP · EFFICIENCY · VOLUME · HEADLOSS) · X / Y 표.
/// 펌프 곡선: X = 유량(고른 흐름 단위) · Y = 양정(m). 점이 하나면 EPANET 이 그 점을 설계점으로 곡선을 만든다.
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
        var w = new EpaCurveWindow(s.P.Curves, cur);
        if (AcadApp.ShowModalWindow(w) != true) return false;
        s.SaveDirty = true;
        EpaMode.Touch(false);
        return true;
    }

    private EpaCurveWindow(List<HydroCurve> all, HydroCurve? cur)
    {
        Title = "Curve Editor"; Width = 330; Height = 400; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;

        int next = 1;
        while (all.Any(c => c.Id == next.ToString(CultureInfo.InvariantCulture))) next++;
        var idBox = new TextBox { Text = cur?.Id ?? next.ToString(CultureInfo.InvariantCulture), Width = 90, Height = 24, Foreground = ink };
        var desc = new TextBox { Text = cur?.Description ?? "", Height = 24, Foreground = ink };
        var type = new ComboBox { Width = 120, Height = 24 };
        foreach (string t in new[] { "PUMP", "EFFICIENCY", "VOLUME", "HEADLOSS" }) type.Items.Add(t);
        type.SelectedItem = cur?.Type ?? "PUMP"; if (type.SelectedIndex < 0) type.SelectedIndex = 0;

        var rows = new ObservableCollection<Row>();
        if (cur != null) foreach (var q in cur.Pts) if (q.Length >= 2) rows.Add(new Row { X = q[0].ToString("0.######", CultureInfo.InvariantCulture), Y = q[1].ToString("0.######", CultureInfo.InvariantCulture) });
        var grid = new DataGrid
        {
            ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, HeadersVisibility = DataGridHeadersVisibility.Column,
            Margin = new Thickness(0, 6, 0, 6), Foreground = ink, GridLinesVisibility = DataGridGridLinesVisibility.All,
        };
        var xcol = new DataGridTextColumn { Header = "Flow", Binding = new Binding("X"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
        var ycol = new DataGridTextColumn { Header = "Head", Binding = new Binding("Y"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) };
        grid.Columns.Add(xcol); grid.Columns.Add(ycol);
        void Heads()
        {
            (xcol.Header, ycol.Header) = (type.SelectedItem as string) switch
            {
                "EFFICIENCY" => ("Flow", "Efficiency"), "VOLUME" => ("Height", "Volume"), "HEADLOSS" => ("Flow", "Headloss"), _ => ("Flow", "Head"),
            };
        }
        type.SelectionChanged += (_, _) => Heads();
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
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(B("OK", () =>
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            string id = idBox.Text.Trim();
            if (id.Length == 0 || id.Length > 31 || id.Any(c => c >= 128 || !(char.IsLetterOrDigit(c) || c is '_' or '-'))) { warn.Text = "Curve ID — 영문 · 숫자 31자 안"; return; }
            if (all.Any(c => c.Id == id && !ReferenceEquals(c, cur))) { warn.Text = "같은 ID 의 곡선이 이미 있음"; return; }
            var pts = new List<double[]>();
            foreach (var r in rows)
                if (double.TryParse((r.X ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.TryParse((r.Y ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) pts.Add(new[] { x, y });
            if (pts.Count == 0) { warn.Text = "점이 하나 이상 있어야 함"; return; }
            pts = pts.OrderBy(q => q[0]).ToList();
            var c2 = cur ?? new HydroCurve();
            c2.Id = id; c2.Description = desc.Text.Trim(); c2.Type = type.SelectedItem as string ?? "PUMP"; c2.Pts = pts;
            if (cur == null) all.Add(c2);
            DialogResult = true;
        }, def: true));
        buttons.Children.Add(B("Cancel", () => DialogResult = false, cancel: true));

        var root = new DockPanel { Margin = new Thickness(10) };
        var top = new StackPanel();
        top.Children.Add(Line("Curve ID", new StackPanel { Orientation = Orientation.Horizontal, Children = { idBox } }));
        top.Children.Add(Line("Description", desc));
        top.Children.Add(Line("Curve Type", new StackPanel { Orientation = Orientation.Horizontal, Children = { type } }));
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        DockPanel.SetDock(warn, Dock.Bottom); root.Children.Add(warn);
        root.Children.Add(grid);
        Content = root;
    }
}
