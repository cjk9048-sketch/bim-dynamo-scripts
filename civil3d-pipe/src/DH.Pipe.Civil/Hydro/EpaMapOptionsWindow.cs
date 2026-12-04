using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «옵션에서 노드 크기 줄이고 키우고 노드 값 띄우는 것 — 구현이 하나도 안 되어 있어»]
/// EPANET 의 Map Options 창(View › Options · 모형 빈 곳의 오른쪽 단추 › Options) — 왼쪽에 쪽 이름, 오른쪽에 그 쪽의 값.
/// 쪽 차례 · 이름 · 처음 값은 EPANET 과 같다. 바탕색(Background)도 EPANET 과 같은 네 가지 — 고른 색이 EPANET 모드 동안 모형 화면의 바탕색(모드를 끄면 쓰던 색으로).
/// </summary>
internal sealed class EpaMapOptionsWindow : Window
{
    private static readonly Brush Ink = EpaBrowser.Ink;
    private readonly EpaMapOptions _o;
    private readonly ContentControl _page = new() { Margin = new Thickness(10, 8, 10, 8) };
    private readonly Dictionary<string, UIElement> _pages = new();

    internal static void ShowIt()
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return;
        var w = new EpaMapOptionsWindow(s.P.Map);
        if (EpaStyle.ShowModal(w) != true) return;
        s.SaveDirty = true; s.DrawDirty = true;
        EpaBackground.Apply(s.P.Map.Background);
    }

    private EpaMapOptionsWindow(EpaMapOptions o)
    {
        _o = o;
        Title = "Map Options"; Width = 430; Height = 330; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));

        int nodeSize = o.NodeSize, linkSize = o.LinkSize, font = o.FontSize, arrowSize = o.ArrowSize;
        bool nIds = o.NodeIds, nVals = o.NodeValues, lIds = o.LinkIds, lVals = o.LinkValues;
        string arrows = o.Arrows;

        // Nodes
        // ★[JACK 1204 스샷 «원래 EPANET 처럼 스샷에 있는 기능을 똑같이»] Node Size(+ 크기 보기 점) · Proportional to Value · Display Border · Display Junctions
        bool nProp = o.NodeProportional, nBorder = o.NodeBorder, nJunc = o.ShowJunctions;
        var nodes = new StackPanel { Margin = new Thickness(30, 0, 0, 0) };
        var sample = new System.Windows.Shapes.Ellipse { Fill = Brushes.Red, Stroke = Brushes.Black, StrokeThickness = 1, Width = 4 + 2 * nodeSize, Height = 4 + 2 * nodeSize, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal };
        sizeRow.Children.Add(Spin(nodeSize, 1, 9, v => { nodeSize = v; sample.Width = sample.Height = 4 + 2 * v; }));
        sizeRow.Children.Add(sample);
        nodes.Children.Add(new GroupBox { Header = "Node Size", Content = sizeRow, Padding = new Thickness(8, 4, 8, 6), Margin = new Thickness(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 130, Foreground = Ink });
        var cProp = Check("Proportional to Value", nProp, v => nProp = v); cProp.Margin = new Thickness(0, 4, 0, 14);
        var cBorder = Check("Display Border", nBorder, v => nBorder = v); cBorder.Margin = new Thickness(0, 4, 0, 14);
        nodes.Children.Add(cProp); nodes.Children.Add(cBorder);
        nodes.Children.Add(Check("Display Junctions", nJunc, v => nJunc = v));
        _pages["Nodes"] = nodes;
        // Links
        var links = new StackPanel();
        links.Children.Add(Row("Link Size", Spin(linkSize, 1, 9, v => linkSize = v)));
        _pages["Links"] = links;
        // ★[JACK 1203 «라벨이랑 심볼이랑 3단계 어쩌고 나오면서 설정할 수가 없어»] Labels · Symbols 쪽을 실제 설정으로
        bool showLabels = o.ShowLabels, symT = o.SymTanks, symP = o.SymPumps, symV = o.SymValves;
        var labels = new StackPanel();
        labels.Children.Add(Check("Display Labels", showLabels, v => showLabels = v));
        _pages["Labels"] = labels;
        // Notation
        var nota = new StackPanel();
        nota.Children.Add(Check("Display Node IDs", nIds, v => nIds = v));
        nota.Children.Add(Check("Display Node Values", nVals, v => nVals = v));
        nota.Children.Add(Check("Display Link IDs", lIds, v => lIds = v));
        nota.Children.Add(Check("Display Link Values", lVals, v => lVals = v));
        nota.Children.Add(Row("Font Size", Spin(font, 4, 20, v => font = v)));
        _pages["Notation"] = nota;
        var syms = new StackPanel();
        syms.Children.Add(Check("Display Tanks", symT, v => symT = v));
        syms.Children.Add(Check("Display Pumps", symP, v => symP = v));
        syms.Children.Add(Check("Display Valves", symV, v => symV = v));
        _pages["Symbols"] = syms;
        // Flow Arrows
        var arr = new StackPanel();
        var style = new ComboBox { Width = 110, Height = 24 };
        foreach (string a in new[] { "None", "Filled" }) style.Items.Add(a);
        style.SelectedItem = arrows == "None" ? "None" : "Filled";
        style.SelectionChanged += (_, _) => arrows = style.SelectedItem as string ?? "None";
        arr.Children.Add(Row("Arrow Style", style));
        arr.Children.Add(Row("Arrow Size", Spin(arrowSize, 1, 9, v => arrowSize = v)));
        _pages["Flow Arrows"] = arr;
        // Background — EPANET 과 같은 네 가지 색(고른 색이 EPANET 모드 동안 모형 화면의 바탕색)
        int back = Math.Clamp(o.Background, 0, EpaBackground.Colors.Length - 1);
        var bg = new StackPanel { Margin = new Thickness(40, 4, 0, 0) };
        bg.Children.Add(new TextBlock { Text = "Background color:", Foreground = Ink, Margin = new Thickness(0, 0, 0, 8) });
        for (int i = 0; i < EpaBackground.Colors.Length; i++)
        {
            int k = i; var c = EpaBackground.Colors[i];
            var rb = new RadioButton { GroupName = "epaBackground", IsChecked = k == back, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            rb.Checked += (_, _) => back = k;
            var sw = new Border { Width = 44, Height = 22, Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), BorderBrush = Brushes.Black, BorderThickness = new Thickness(1) };
            sw.MouseLeftButtonDown += (_, _) => rb.IsChecked = true;
            bg.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12), Children = { rb, sw } });
        }
        _pages["Background"] = bg;

        var list = new ListBox { Width = 110, Margin = new Thickness(8, 8, 0, 8) };
        foreach (string k in _pages.Keys) list.Items.Add(k);
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is string k) _page.Content = _pages[k]; };
        list.SelectedIndex = 0;

        Button B(string t, Action run, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = t, Width = 76, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) => run();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 8, 8) };
        buttons.Children.Add(B("OK", () =>
        {
            _o.NodeSize = nodeSize; _o.LinkSize = linkSize; _o.FontSize = font; _o.ArrowSize = arrowSize;
            _o.NodeIds = nIds; _o.NodeValues = nVals; _o.LinkIds = lIds; _o.LinkValues = lVals; _o.Arrows = arrows;
            _o.ShowLabels = showLabels; _o.SymTanks = symT; _o.SymPumps = symP; _o.SymValves = symV;
            _o.Background = back;
            _o.NodeProportional = nProp; _o.NodeBorder = nBorder; _o.ShowJunctions = nJunc;
            DialogResult = true;
        }, isDefault: true));
        buttons.Children.Add(B("Cancel", () => DialogResult = false, isCancel: true));

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        DockPanel.SetDock(list, Dock.Left); root.Children.Add(list);
        root.Children.Add(new GroupBox { Margin = new Thickness(8), Content = _page });
        Content = root;
    }

    private static UIElement Row(string name, UIElement value)
    {
        var p = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var t = new TextBlock { Text = name, Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink };
        DockPanel.SetDock(t, Dock.Left); p.Children.Add(t);
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { value } });
        return p;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5 };

    private static CheckBox Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 4, 0, 4), Foreground = Ink };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    /// <summary>숫자 칸 + 올림 · 내림 단추(EPANET 의 UpDown).</summary>
    private static UIElement Spin(int value, int min, int max, Action<int> set)
    {
        var tb = new TextBox { Text = value.ToString(), Width = 44, Height = 24, VerticalContentAlignment = VerticalAlignment.Center, Foreground = Ink };
        void Put(int v) { v = Math.Clamp(v, min, max); tb.Text = v.ToString(); set(v); }
        tb.LostKeyboardFocus += (_, _) => Put(int.TryParse(tb.Text, out int v) ? v : value);
        var up = new Button { Content = "▲", Width = 22, Height = 12, FontSize = 7, Padding = new Thickness(0) };
        var dn = new Button { Content = "▼", Width = 22, Height = 12, FontSize = 7, Padding = new Thickness(0) };
        up.Click += (_, _) => Put((int.TryParse(tb.Text, out int v) ? v : value) + 1);
        dn.Click += (_, _) => Put((int.TryParse(tb.Text, out int v) ? v : value) - 1);
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(tb);
        p.Children.Add(new StackPanel { Children = { up, dn } });
        return p;
    }
}
