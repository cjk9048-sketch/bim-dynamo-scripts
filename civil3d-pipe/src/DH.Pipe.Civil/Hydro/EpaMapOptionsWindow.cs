using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «옵션에서 노드 크기 줄이고 키우고 노드 값 띄우는 것 — 구현이 하나도 안 되어 있어»]
/// EPANET 의 Map Options 창(View › Options · 모형 빈 곳의 오른쪽 단추 › Options) — 왼쪽에 쪽 이름, 오른쪽에 그 쪽의 값.
/// 쪽 차례 · 이름 · 처음 값은 EPANET 과 같다. 여기서 안 쓰는 쪽(Labels · Symbols · Background)은 까닭만 적는다.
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
        if (AcadApp.ShowModalWindow(w) != true) return;
        s.SaveDirty = true; s.DrawDirty = true;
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
        var nodes = new StackPanel();
        nodes.Children.Add(Row("Node Size", Spin(nodeSize, 1, 9, v => nodeSize = v)));
        nodes.Children.Add(Note("절점 기호의 크기(1 ~ 9 · 처음 값 3). 확대 · 축소해도 화면에서 같은 크기."));
        _pages["Nodes"] = nodes;
        // Links
        var links = new StackPanel();
        links.Children.Add(Row("Link Size", Spin(linkSize, 1, 9, v => linkSize = v)));
        links.Children.Add(Note("관 선의 굵기(1 ~ 9 · 처음 값 1 = 가는 선)."));
        _pages["Links"] = links;
        _pages["Labels"] = Note("Labels — 글 표식(Label 객체)은 3단계에서. 그전에는 캐드의 글자를 쓰면 됨.");
        // Notation
        var nota = new StackPanel();
        nota.Children.Add(Check("Display Node IDs", nIds, v => nIds = v));
        nota.Children.Add(Check("Display Node Values", nVals, v => nVals = v));
        nota.Children.Add(Check("Display Link IDs", lIds, v => lIds = v));
        nota.Children.Add(Check("Display Link Values", lVals, v => lVals = v));
        nota.Children.Add(Row("Font Size", Spin(font, 4, 20, v => font = v)));
        nota.Children.Add(Note("값은 Browser › Map 탭에서 고른 보기(Pressure · Flow …)의 값. «No View»면 값은 안 뜸."));
        _pages["Notation"] = nota;
        _pages["Symbols"] = Note("Symbols — 탱크 · 펌프 · 밸브 기호는 3단계에서(그 객체가 들어올 때).");
        // Flow Arrows
        var arr = new StackPanel();
        var style = new ComboBox { Width = 110, Height = 24 };
        foreach (string a in new[] { "None", "Filled" }) style.Items.Add(a);
        style.SelectedItem = arrows == "None" ? "None" : "Filled";
        style.SelectionChanged += (_, _) => arrows = style.SelectedItem as string ?? "None";
        arr.Children.Add(Row("Arrow Style", style));
        arr.Children.Add(Row("Arrow Size", Spin(arrowSize, 1, 9, v => arrowSize = v)));
        arr.Children.Add(Note("흐름 방향 화살표 — 해석(Run) 결과가 있을 때 관의 가운데에."));
        _pages["Flow Arrows"] = arr;
        _pages["Background"] = Note("Background — 바탕색은 캐드의 화면 색을 따름.");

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
