using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «최대한 기존 EPANET 과 동일해야 기존 사용자들이 편하게 쓸 수 있어»] EPANET 의 Browser 창을 옮겨 그린 것.
///   · Data 탭: 종류 고르기 → 이름 목록 → Add / Delete / Edit · 아래에 속성 표(Property / Value — EPANET 의 Property Editor)
///   · Map 탭: Nodes · Links 를 무엇으로 색칠할지 + 범례(구간 경계 4개 · 파랑 → 빨강)
/// 줄의 이름 · 차례 · 처음 값은 원본 소스(consts.txt · Uinput.pas · Fbrowser)를 따랐다(조사_EPANET화면명세.md).
/// 이 창은 도면을 직접 고치지 않는다 — 넣은 값은 메모리에 두고(EpaMode.Touch) 저장 · 다시 그리기는 한가할 때, 그리기 · 지우기 · 해석은 명령으로.
/// </summary>
internal sealed class EpaBrowser : UserControl
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x28)), Sub = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)),
        Line = new SolidColorBrush(Color.FromRgb(0xC8, 0xCE, 0xD4)), RoBack = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1)), Navy = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x80));

    private readonly ComboBox _kind = new() { Margin = new Thickness(6, 6, 6, 4), Height = 24 };
    private readonly ListBox _list = new() { Margin = new Thickness(6, 0, 6, 4), MinHeight = 120 };
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 6, 6, 2), Foreground = Ink };
    private readonly Grid _props = new() { Margin = new Thickness(6, 0, 6, 6) };
    private readonly TextBlock _status = new() { Margin = new Thickness(6, 2, 6, 6), Foreground = Sub, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
    private readonly ComboBox _nodeView = new() { Margin = new Thickness(6, 2, 6, 6), Height = 24 }, _linkView = new() { Margin = new Thickness(6, 2, 6, 6), Height = 24 };
    private readonly StackPanel _nodeLegend = new() { Margin = new Thickness(6, 0, 6, 8) }, _linkLegend = new() { Margin = new Thickness(6, 0, 6, 8) };
    private bool _busy;
    private string _sel = "";      // 고른 객체의 표식(«N:12» · «L:P3» · «O:Hydraulics»)

    private static readonly string[] Kinds = { "Junctions", "Reservoirs", "Pipes", "Options" };
    internal static readonly string[] NodeViews = { "No View", "Elevation", "Base Demand", "Demand", "Head", "Pressure" };
    internal static readonly string[] LinkViews = { "No View", "Length", "Diameter", "Roughness", "Flow", "Velocity", "Unit Headloss" };

    public EpaBrowser()
    {
        FontFamily = new FontFamily("Malgun Gothic, Segoe UI");
        FontSize = 12;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        foreach (string k in Kinds) _kind.Items.Add(k);
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => { if (!_busy) FillList(); };
        _list.SelectionChanged += (_, _) =>
        {
            if (_busy || _list.SelectedItem is not ListBoxItem it) return;
            _sel = (string)it.Tag;
            FillProps();
            if (!_sel.StartsWith("O:", StringComparison.Ordinal)) EpaMode.GoTo(_sel);
        };

        Button Tool(string text, string tip, Action run)
        {
            var b = new Button { Content = text, ToolTip = tip, Width = 58, Height = 24, Margin = new Thickness(0, 0, 4, 0) };
            b.Click += (_, _) => { try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 브라우저 — " + ex.Message); } };
            return b;
        }
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 6, 4) };
        tools.Children.Add(Tool("Add", "새 객체를 넣음(모형에서 자리를 찍음)", Add));
        tools.Children.Add(Tool("Delete", "고른 객체를 지움", () => { if (_sel.Length > 0 && !_sel.StartsWith("O:", StringComparison.Ordinal)) EpaMode.Send("DHEPADEL", new() { ["tag"] = _sel }); }));
        tools.Children.Add(Tool("Edit", "고른 객체의 속성을 고침(아래 표)", () => { foreach (var c in _props.Children) if (c is TextBox tb && !tb.IsReadOnly) { tb.Focus(); tb.SelectAll(); break; } }));

        var data = new DockPanel();
        DockPanel.SetDock(_kind, Dock.Top); data.Children.Add(_kind);
        DockPanel.SetDock(_status, Dock.Bottom); data.Children.Add(_status);
        var propScroll = new ScrollViewer { Content = _props, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 420 };
        DockPanel.SetDock(propScroll, Dock.Bottom); data.Children.Add(propScroll);
        DockPanel.SetDock(_title, Dock.Bottom); data.Children.Add(_title);
        DockPanel.SetDock(tools, Dock.Bottom); data.Children.Add(tools);
        data.Children.Add(_list);

        var map = new StackPanel();
        map.Children.Add(new TextBlock { Text = "Nodes", Margin = new Thickness(6, 8, 6, 0), Foreground = Ink });
        map.Children.Add(_nodeView); map.Children.Add(_nodeLegend);
        map.Children.Add(new TextBlock { Text = "Links", Margin = new Thickness(6, 4, 6, 0), Foreground = Ink });
        map.Children.Add(_linkView); map.Children.Add(_linkLegend);
        foreach (string v in NodeViews) _nodeView.Items.Add(v);
        foreach (string v in LinkViews) _linkView.Items.Add(v);
        _nodeView.SelectionChanged += (_, _) => { if (_busy || EpaMode.Current is not { } s) return; s.P.NodeView = _nodeView.SelectedItem as string ?? "No View"; s.SaveDirty = true; s.DrawDirty = true; FillLegends(); };
        _linkView.SelectionChanged += (_, _) => { if (_busy || EpaMode.Current is not { } s) return; s.P.LinkView = _linkView.SelectedItem as string ?? "No View"; s.SaveDirty = true; s.DrawDirty = true; FillLegends(); };

        var tabs = new TabControl { Margin = new Thickness(2) };
        tabs.Items.Add(new TabItem { Header = "Data", Content = data });
        tabs.Items.Add(new TabItem { Header = "Map", Content = new ScrollViewer { Content = map, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        Content = tabs;
    }

    // ───────────────────────────────────────────────────────── 채우기
    /// <summary>관망이 다시 만들어졌다 — 목록 · 속성 · 보기를 다시 채운다.</summary>
    internal void Reload()
    {
        var s = EpaMode.Current;
        _busy = true;
        try
        {
            _nodeView.SelectedItem = s?.P.NodeView ?? "No View"; if (_nodeView.SelectedIndex < 0) _nodeView.SelectedIndex = 0;
            _linkView.SelectedItem = s?.P.LinkView ?? "No View"; if (_linkView.SelectedIndex < 0) _linkView.SelectedIndex = 0;
        }
        finally { _busy = false; }
        FillList();
        FillLegends();
        _status.Text = s == null ? "" : s.Status.Length > 0 ? s.Status : "해석 결과 없음 — Run";
    }

    private void FillList()
    {
        var s = EpaMode.Current;
        _busy = true;
        try
        {
            _list.Items.Clear();
            if (s?.Built == null) return;
            string kind = _kind.SelectedItem as string ?? "Junctions";
            void Item(string text, string tag) => _list.Items.Add(new ListBoxItem { Content = text, Tag = tag, Padding = new Thickness(4, 1, 4, 1) });
            switch (kind)
            {
                case "Junctions":
                    foreach (var n in s.Built.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction).OrderBy(n => Order(n.Id))) Item(n.Id, "N:" + n.Id);
                    foreach (string id in s.LooseIds.Keys.OrderBy(Order)) Item(id, "N:" + id);
                    break;
                case "Reservoirs":
                    foreach (var n in s.Built.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir).OrderBy(n => Order(n.Id))) Item(n.Id, "N:" + n.Id);
                    break;
                case "Pipes":
                    foreach (var p in s.Built.Net.Pipes.OrderBy(p => Order(p.Id))) Item(p.Id, "L:" + p.Id);
                    break;
                default:
                    Item("Hydraulics", "O:Hydraulics");
                    break;
            }
            foreach (ListBoxItem it in _list.Items) if ((string)it.Tag == _sel) { _list.SelectedItem = it; break; }
            if (_list.SelectedItem == null) _sel = "";
        }
        finally { _busy = false; }
        FillProps();
    }

    /// <summary>이름을 숫자 차례로(N2 가 N10 앞).</summary>
    private static (int, string) Order(string id)
    {
        int n = 0, i = 0;
        while (i < id.Length && !char.IsDigit(id[i])) i++;
        int j = i;
        while (j < id.Length && char.IsDigit(id[j]) && j - i < 9) j++;
        if (j > i) int.TryParse(id.AsSpan(i, j - i), out n);
        return (j > i ? n : int.MaxValue, id);
    }

    /// <summary>모형에서 객체를 눌렀다 → 그 종류 · 그 이름을 고른다.</summary>
    internal void SelectTag(string tag)
    {
        var s = EpaMode.Current;
        if (s?.Built == null || tag.StartsWith("X:", StringComparison.Ordinal)) return;
        string kind = "Pipes";
        if (tag.StartsWith("O:", StringComparison.Ordinal)) kind = "Options";
        else if (tag.StartsWith("N:", StringComparison.Ordinal)) kind = s.Built.Net.Node(tag[2..])?.Kind == HydroNodeKind.Reservoir ? "Reservoirs" : "Junctions";
        _sel = tag;
        _busy = true;
        try { _kind.SelectedItem = kind; } finally { _busy = false; }
        FillList();
        if (_list.SelectedItem is ListBoxItem it) _list.ScrollIntoView(it);
    }

    // ───────────────────────────────────────────────────────── 속성 표(Property Editor)
    private int _row;

    private void Begin(string title)
    {
        _title.Text = title;
        _props.Children.Clear(); _props.RowDefinitions.Clear(); _props.ColumnDefinitions.Clear();
        _props.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _props.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _row = 0;
        if (title.Length > 0) Cells(Head("Property"), Head("Value"));
    }

    private static Border Head(string t) => new() { Child = new TextBlock { Text = t, Margin = new Thickness(4, 2, 4, 2), Foreground = Ink }, Background = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), BorderBrush = Line, BorderThickness = new Thickness(0.5) };

    private void Cells(UIElement a, UIElement b)
    {
        _props.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(a, _row); Grid.SetColumn(a, 0); _props.Children.Add(a);
        Grid.SetRow(b, _row); Grid.SetColumn(b, 1); _props.Children.Add(b);
        _row++;
    }

    private static Border Name(string t) => new() { Child = new TextBlock { Text = t, Margin = new Thickness(4, 3, 4, 3), Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = t }, Background = Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(0.5) };

    /// <summary>읽기 전용 줄(EPANET: 노란 바탕 · 남색 글).</summary>
    private void Ro(string name, string value)
        => Cells(Name(name), new Border { Child = new TextBlock { Text = value, Margin = new Thickness(4, 3, 4, 3), Foreground = Navy }, Background = RoBack, BorderBrush = Line, BorderThickness = new Thickness(0.5) });

    private void Text(string name, string value, Action<string> set, string tip = "")
    {
        var tb = new TextBox { Text = value, BorderBrush = Line, BorderThickness = new Thickness(0.5), Padding = new Thickness(2, 2, 2, 2), Foreground = Ink, ToolTip = tip.Length > 0 ? tip : null };
        string last = value;
        void Commit() { if (tb.Text == last) return; last = tb.Text; try { set(tb.Text.Trim()); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 값 — " + ex.Message); } }
        tb.LostKeyboardFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
        Cells(Name(name), tb);
    }

    private void Choice(string name, string value, string[] items, Action<string> set)
    {
        var cb = new ComboBox { BorderBrush = Line, BorderThickness = new Thickness(0.5), Padding = new Thickness(2, 1, 2, 1) };
        foreach (string i in items) cb.Items.Add(i);
        cb.SelectedItem = value; if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string v) set(v); };
        Cells(Name(name), cb);
    }

    private static string F(double v, string fmt = "0.##") => v.ToString(fmt, CultureInfo.InvariantCulture);
    private static string Fo(double? v, string fmt = "0.00") => v is double d ? d.ToString(fmt, CultureInfo.InvariantCulture) : "#N/A";
    private static double? Num(string t) => t.Length == 0 ? null : double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    private void FillProps()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || _sel.Length < 3) { Begin(""); return; }
        string id = _sel[2..];
        var net = s.Built.Net;
        string unit = s.P.Hydro.FlowUnits;
        double qf = HydroOptions.PerLps(unit);
        if (_sel.StartsWith("O:", StringComparison.Ordinal)) { OptionProps(s); return; }
        if (_sel.StartsWith("N:", StringComparison.Ordinal))
        {
            var n = net.Node(id);
            if (n == null && !s.LooseIds.ContainsKey(id)) { Begin(""); return; }
            P2 at = n != null ? new P2(n.X, n.Y) : s.LooseIds[id];
            HydroEdits.NodeEdit Ed() { if (!s.P.Edits.Nodes.TryGetValue(id, out var e)) s.P.Edits.Nodes[id] = e = new(); return e; }
            var ed = s.P.Edits.Node(id);
            HydroResult.NodeOut? o = null;
            if (s.Res != null && s.Res.Ok) s.Res.Nodes.TryGetValue(id, out o);
            bool res = n?.Kind == HydroNodeKind.Reservoir;
            Begin((res ? "Reservoir " : "Junction ") + id);
            Ro(res ? "*Reservoir ID" : "*Junction ID", id);
            Ro("X-Coordinate", F(at.X)); Ro("Y-Coordinate", F(at.Y));
            Text("Description", ed?.Description ?? "", v => { Ed().Description = v; EpaMode.Touch(false); });
            Text("Tag", ed?.Tag ?? "", v => { Ed().Tag = v; EpaMode.Touch(false); });
            if (res)
            {
                var src = s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, at)).FirstOrDefault();
                Text("*Total Head", F(n!.Head), v => { if (Num(v) is double h && src != null) { src.Head = h; n.Head = h; EpaMode.Touch(true); } }, "수두(m) — 배수지의 수위 표고");
                Ro("Net Inflow", o == null ? "#N/A" : F(-o.Demand, "0.00"));
                Ro("Elevation", Fo(o?.Head)); Ro("Pressure", o == null ? "#N/A" : "0.00");
            }
            else
            {
                Text("*Elevation", n != null ? F(n.Elev) : F(ed?.Elev ?? 0), v => { Ed().Elev = Num(v); if (n != null && Num(v) is double z) n.Elev = z; EpaMode.Touch(true); },
                    "표고(m) — 비우면 종단의 관 높이(신설 노선) 또는 지표면 − 깊이. 값을 넣으면 그 값으로 고정");
                Text("Base Demand", n != null ? F(n.Demand * qf, "0.####") : F((ed?.Demand ?? 0) * qf, "0.####"), v => { double? q = Num(v); Ed().Demand = q / qf; if (n != null && q is double d) n.Demand = d / qf; EpaMode.Touch(true); },
                    $"기본 수요({unit}) — 비우면 계량기에서 온 수요. 값을 넣으면 그 값으로 고정");
                Ro("Actual Demand", Fo(o?.Demand)); Ro("Total Head", Fo(o?.Head)); Ro("Pressure", Fo(o?.Pressure));
            }
            return;
        }
        var p = net.Pipes.FirstOrDefault(q => q.Id == id);
        if (p == null) { Begin(""); return; }
        HydroEdits.PipeEdit Pe() { if (!s.P.Edits.Pipes.TryGetValue(id, out var e)) s.P.Edits.Pipes[id] = e = new(); return e; }
        var pe = s.P.Edits.Pipe(id);
        HydroResult.PipeOut? po = null;
        if (s.Res != null && s.Res.Ok) s.Res.Pipes.TryGetValue(id, out po);
        Begin("Pipe " + id);
        Ro("*Pipe ID", id); Ro("*Start Node", p.From); Ro("*End Node", p.To);
        Text("Description", pe?.Description ?? (p.Existing ? "" : p.Label), v => { Pe().Description = v; EpaMode.Touch(false); });
        Text("Tag", pe?.Tag ?? "", v => { Pe().Tag = v; EpaMode.Touch(false); });
        Text("*Length", F(p.Length), v => { Pe().Length = Num(v); if (Num(v) is double l && l > 0) p.Length = l; EpaMode.Touch(true); }, "길이(m) — 비우면 그린 길이(신설 노선은 종단을 따라 잰 길이)");
        if (p.Existing) Text("*Diameter", F(p.DiaMm), v => { Pe().DiaMm = Num(v); if (Num(v) is double d && d > 0) p.DiaMm = d; EpaMode.Touch(true); }, "관경(mm)");
        else Ro("*Diameter", F(p.DiaMm) + "  (노선의 관)");
        Text("*Roughness", F(p.Rough), v => { Pe().Rough = Num(v); if (Num(v) is double r && r > 0) p.Rough = r; EpaMode.Touch(true); }, "조도 — H-W 는 C · D-W 는 mm · C-M 은 n");
        Text("Loss Coeff.", F(p.Loss), v => { Pe().Loss = Num(v); p.Loss = Num(v) ?? 0; EpaMode.Touch(false); }, "부손실 계수");
        Choice("Initial Status", p.Status, new[] { "Open", "Closed", "CV" }, v => { Pe().Status = v; p.Status = v; EpaMode.Touch(false); });
        Ro("Flow", po == null ? "#N/A" : F(po.Flow, "0.00")); Ro("Velocity", po == null ? "#N/A" : F(Math.Abs(po.Velocity), "0.00"));
        Ro("Unit Headloss", po == null ? "#N/A" : F(p.Length > 0 ? Math.Abs(po.Headloss) / p.Length * 1000 : 0, "0.00"));
    }

    private void OptionProps(EpaMode.State s)
    {
        var h = s.P.Hydro;
        Begin("Hydraulics Options");
        void T() => EpaMode.Touch(false);
        Choice("Flow Units", h.FlowUnits, HydroOptions.Units, v => { h.FlowUnits = v; T(); FillProps(); });
        Choice("Headloss Formula", h.Headloss, new[] { "H-W", "D-W", "C-M" }, v => { h.Headloss = v; T(); });
        Text("Specific Gravity", F(h.SpecificGravity, "0.###"), v => { h.SpecificGravity = Num(v) ?? 1; T(); });
        Text("Relative Viscosity", F(h.Viscosity, "0.###"), v => { h.Viscosity = Num(v) ?? 1; T(); });
        Text("Maximum Trials", h.Trials.ToString(CultureInfo.InvariantCulture), v => { h.Trials = (int)Math.Clamp(Num(v) ?? 40, 1, 10000); T(); });
        Text("Accuracy", F(h.Accuracy, "0.#######"), v => { h.Accuracy = Math.Clamp(Num(v) ?? 0.001, 1e-8, 0.1); T(); });
        Choice("If Unbalanced", h.Unbalanced, new[] { "Stop", "Continue" }, v => { h.Unbalanced = v; T(); });
        Text("Demand Multiplier", F(h.DemandMultiplier, "0.###"), v => { h.DemandMultiplier = Math.Max(0, Num(v) ?? 1); T(); });
        Text("Max. Head Error", F(h.HeadError, "0.#####"), v => { h.HeadError = Math.Max(0, Num(v) ?? 0); T(); });
        Text("Max. Flow Change", F(h.FlowChange, "0.#####"), v => { h.FlowChange = Math.Max(0, Num(v) ?? 0); T(); });
        Choice("Demand Model", h.DemandModel, new[] { "DDA", "PDA" }, v => { h.DemandModel = v; T(); });
        Text("Minimum Pressure", F(h.MinPressure, "0.###"), v => { h.MinPressure = Num(v) ?? 0; T(); });
        Text("Required Pressure", F(h.RequiredPressure, "0.###"), v => { h.RequiredPressure = Num(v) ?? 0.1; T(); });
        Text("Pressure Exponent", F(h.PressureExponent, "0.###"), v => { h.PressureExponent = Num(v) ?? 0.5; T(); });
    }

    // ───────────────────────────────────────────────────────── 범례
    private static readonly Color[] Ramp = { Color.FromRgb(0, 0, 255), Color.FromRgb(0, 255, 255), Color.FromRgb(0, 255, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(255, 0, 0) };

    private void FillLegends()
    {
        var s = EpaMode.Current;
        foreach (var (panel, node) in new[] { (_nodeLegend, true), (_linkLegend, false) })
        {
            panel.Children.Clear();
            if (s == null) continue;
            string view = node ? s.P.NodeView : s.P.LinkView;
            if (view == "No View") continue;
            var br = s.P.LegendOf(node, view).ToArray();
            string unit = view switch
            {
                "Elevation" or "Head" or "Pressure" or "Length" => "m", "Diameter" => "mm", "Velocity" => "m/s", "Unit Headloss" => "m/km",
                "Base Demand" or "Demand" or "Flow" => s.P.Hydro.FlowUnits, _ => "",
            };
            for (int k = 0; k < 5; k++)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
                row.Children.Add(new Border { Width = 26, Height = 14, Background = new SolidColorBrush(Ramp[k]), BorderBrush = Line, BorderThickness = new Thickness(0.5), Margin = new Thickness(0, 0, 6, 0) });
                if (k < 4)
                {
                    int kk = k;
                    var tb = new TextBox { Text = br[k].ToString("0.####", CultureInfo.InvariantCulture), Width = 70, Height = 20, Padding = new Thickness(2, 0, 2, 0), ToolTip = "이 색과 다음 색의 경계값" };
                    void Commit()
                    {
                        if (!double.TryParse(tb.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v == br[kk]) return;
                        br[kk] = v;
                        s.P.Legends[(node ? "N:" : "L:") + view] = br.OrderBy(x => x).ToArray();
                        s.SaveDirty = true; s.DrawDirty = true;
                    }
                    tb.LostKeyboardFocus += (_, _) => Commit();
                    tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                    row.Children.Add(new TextBlock { Text = "< ", Foreground = Sub, VerticalAlignment = VerticalAlignment.Center });
                    row.Children.Add(tb);
                }
                else row.Children.Add(new TextBlock { Text = "≥ 위 값", Foreground = Sub, VerticalAlignment = VerticalAlignment.Center });
                panel.Children.Add(row);
            }
            panel.Children.Add(new TextBlock { Text = unit, Foreground = Sub, Margin = new Thickness(0, 2, 0, 0) });
            bool needRes = view is "Demand" or "Head" or "Pressure" or "Flow" or "Velocity" or "Unit Headloss";
            if (needRes && (s.Res == null || !s.Res.Ok)) panel.Children.Add(new TextBlock { Text = "해석 결과 없음 — Run", Foreground = Sub });
        }
    }

    private void Add()
    {
        string kind = _kind.SelectedItem as string ?? "";
        string k = kind switch { "Junctions" => "J", "Reservoirs" => "R", "Pipes" => "P", _ => "" };
        if (k.Length > 0) EpaMode.Send("DHEPAADD", new() { ["kind"] = k });
    }
}
