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
    internal static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x28)), Sub = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)),
        Line = new SolidColorBrush(Color.FromRgb(0xC8, 0xCE, 0xD4)), RoBack = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1)), Navy = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x80));

    private readonly ComboBox _kind = new() { Margin = new Thickness(6, 6, 6, 4), Height = 24 };
    private readonly ListBox _list = new() { Margin = new Thickness(6, 0, 6, 4), MinHeight = 120 };
    private readonly TextBlock _status = new() { Margin = new Thickness(6, 2, 6, 6), Foreground = Sub, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
    private readonly ComboBox _nodeView = new() { Margin = new Thickness(6, 2, 6, 6), Height = 24 }, _linkView = new() { Margin = new Thickness(6, 2, 6, 6), Height = 24 };
    private readonly StackPanel _nodeLegend = new() { Margin = new Thickness(6, 0, 6, 8) }, _linkLegend = new() { Margin = new Thickness(6, 0, 6, 8) };
    private readonly ComboBox _time = new() { Margin = new Thickness(6, 2, 6, 4), Height = 24 };
    private readonly Slider _timeBar = new() { Margin = new Thickness(6, 0, 6, 8), Minimum = 0, Maximum = 0, TickFrequency = 1, IsSnapToTickEnabled = true };
    private bool _busy;

    private void Step(int by)
    {
        var o = EpaMode.Current?.Res?.Out;
        if (o == null || o.Periods < 2) return;
        int now = EpaMode.Current!.Res!.Period;
        EpaMode.SetPeriod(by == int.MinValue ? 0 : by == int.MaxValue ? o.Periods - 1 : Math.Clamp(now + by, 0, o.Periods - 1));
    }

    /// <summary>시간 목록 · 막대를 지금 결과에 맞춘다(정상 상태 한 번이면 흐리게).</summary>
    internal void FillTime()
    {
        var res = EpaMode.Current?.Res;
        var o = res != null && res.Ok ? res.Out : null;
        _busy = true;
        try
        {
            int n = o?.Periods ?? 0;
            if (_time.Items.Count != n)
            {
                _time.Items.Clear();
                for (int i = 0; i < n; i++) _time.Items.Add(DH.Pipe.Core.Hydro.EpaOutFile.Clock(o!.TimeOf(i)) + " Hrs");
            }
            _time.IsEnabled = _timeBar.IsEnabled = n > 1;
            _timeBar.Maximum = Math.Max(0, n - 1);
            if (n > 0) { _time.SelectedIndex = Math.Clamp(res!.Period, 0, n - 1); _timeBar.Value = _time.SelectedIndex; }
        }
        finally { _busy = false; }
    }
    private string _sel = "";      // 고른 객체의 표식(«N:12» · «L:P3» · «O:Hydraulics»)

    private static readonly string[] Kinds = { "Junctions", "Reservoirs", "Tanks", "Pipes", "Pumps", "Valves", "Labels", "Patterns", "Curves", "Controls", "Options" };
    internal static readonly string[] NodeViews = { "No View", "Elevation", "Base Demand", "Initial Quality", "Demand", "Head", "Pressure", "Quality" };
    internal static readonly string[] LinkViews = { "No View", "Length", "Diameter", "Roughness", "Bulk Coeff.", "Wall Coeff.", "Flow", "Velocity", "Unit Headloss", "Friction Factor", "Reaction Rate", "Quality" };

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
            EpaProps.Update(_sel);
            if (_sel.StartsWith("N:", StringComparison.Ordinal) || _sel.StartsWith("L:", StringComparison.Ordinal)) EpaMode.GoTo(_sel);
        };

        Button Tool(string text, string tip, Action run)
        {
            var b = new Button { Content = text, ToolTip = tip, Width = 58, Height = 24, Margin = new Thickness(0, 0, 4, 0) };
            b.Click += (_, _) => { try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 브라우저 — " + ex.Message); } };
            return b;
        }
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 6, 4) };
        tools.Children.Add(Tool("Add", "새 객체를 넣음(모형에서 자리를 찍음)", Add));
        tools.Children.Add(Tool("Delete", "고른 객체를 지움", () =>
        {
            if (_sel.StartsWith("A:", StringComparison.Ordinal))
            {
                if (EpaMode.Current is { } ps) { ps.P.Patterns.RemoveAll(p => "A:" + p.Id == _sel); ps.SaveDirty = true; _sel = ""; Reload(); }
                return;
            }
            if (_sel.StartsWith("K:", StringComparison.Ordinal)) return;
            if (_sel.StartsWith("B:", StringComparison.Ordinal))
            {
                if (EpaMode.Current is { } ls && int.TryParse(_sel[2..], out int li) && li >= 0 && li < ls.P.Labels.Count) { ls.P.Labels.RemoveAt(li); ls.SaveDirty = true; ls.DrawDirty = true; _sel = ""; Reload(); }
                return;
            }
            if (_sel.StartsWith("C:", StringComparison.Ordinal))
            {
                if (EpaMode.Current is { } cs) { cs.P.Curves.RemoveAll(c => "C:" + c.Id == _sel); cs.SaveDirty = true; _sel = ""; Reload(); }
                return;
            }
            if (_sel.Length > 0 && !_sel.StartsWith("O:", StringComparison.Ordinal)) EpaMode.Send("DHEPADEL", new() { ["tag"] = _sel });
        }));
        tools.Children.Add(Tool("Edit", "고른 객체의 속성 창(Property Editor)을 띄움 — 목록을 두 번 눌러도 됨", () => Open()));
        _list.MouseDoubleClick += (_, _) => Open();

        var data = new DockPanel();
        DockPanel.SetDock(_kind, Dock.Top); data.Children.Add(_kind);
        DockPanel.SetDock(_status, Dock.Bottom); data.Children.Add(_status);
        DockPanel.SetDock(tools, Dock.Bottom); data.Children.Add(tools);
        data.Children.Add(_list);

        var map = new StackPanel();
        map.Children.Add(new TextBlock { Text = "Nodes", Margin = new Thickness(6, 8, 6, 0), Foreground = Ink });
        map.Children.Add(_nodeView); map.Children.Add(_nodeLegend);
        map.Children.Add(new TextBlock { Text = "Links", Margin = new Thickness(6, 4, 6, 0), Foreground = Ink });
        map.Children.Add(_linkView); map.Children.Add(_linkLegend);
        // ★[EPANET 의 Browser › Map › Time] 시간 모의의 보고 시각 고르기 — 목록 · 앞 / 뒤 · 끌기
        map.Children.Add(new TextBlock { Text = "Time", Margin = new Thickness(6, 4, 6, 0), Foreground = Ink });
        map.Children.Add(_time);
        var vcr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 6, 2) };
        Button V(string t, string tip, Action run) { var b = new Button { Content = t, Width = 34, Height = 22, Margin = new Thickness(0, 0, 3, 0), ToolTip = tip }; b.Click += (_, _) => run(); return b; }
        vcr.Children.Add(V("|◀", "처음 시각", () => Step(int.MinValue)));
        vcr.Children.Add(V("◀", "앞 시각", () => Step(-1)));
        vcr.Children.Add(V("▶", "다음 시각", () => Step(1)));
        vcr.Children.Add(V("▶|", "끝 시각", () => Step(int.MaxValue)));
        map.Children.Add(vcr);
        map.Children.Add(_timeBar);
        _time.SelectionChanged += (_, _) => { if (!_busy && _time.SelectedIndex >= 0) EpaMode.SetPeriod(_time.SelectedIndex); };
        _timeBar.ValueChanged += (_, _) => { if (!_busy) EpaMode.SetPeriod((int)Math.Round(_timeBar.Value)); };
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
        FillTime();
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
                    foreach (string id in s.LooseIds.Keys.Where(k => !s.LooseRes.ContainsKey(k)).OrderBy(Order)) Item(id, "N:" + id);
                    break;
                case "Reservoirs":
                    foreach (var n in s.Built.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir && !n.Tank).OrderBy(n => Order(n.Id))) Item(n.Id, "N:" + n.Id);
                    foreach (string id in s.LooseRes.Where(kv => !kv.Value.Tank).Select(kv => kv.Key).OrderBy(Order)) Item(id, "N:" + id);
                    break;
                case "Tanks":
                    foreach (var n in s.Built.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Reservoir && n.Tank).OrderBy(n => Order(n.Id))) Item(n.Id, "N:" + n.Id);
                    foreach (string id in s.LooseRes.Where(kv => kv.Value.Tank).Select(kv => kv.Key).OrderBy(Order)) Item(id, "N:" + id);
                    break;
                case "Pipes":
                    foreach (var p in s.Built.Net.Pipes.Where(p => p.Kind.Length == 0).OrderBy(p => Order(p.Id))) Item(p.Id, "L:" + p.Id);
                    break;
                case "Pumps":
                    foreach (var p in s.Built.Net.Pipes.Where(p => p.Kind == "Pump").OrderBy(p => Order(p.Id))) Item(p.Id, "L:" + p.Id);
                    break;
                case "Valves":
                    foreach (var p in s.Built.Net.Pipes.Where(p => p.Kind == "Valve").OrderBy(p => Order(p.Id))) Item(p.Id, "L:" + p.Id);
                    break;
                case "Labels":
                    for (int li = 0; li < s.P.Labels.Count; li++) Item(s.P.Labels[li].Text, "B:" + li.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case "Patterns":
                    foreach (var pt in s.P.Patterns) Item(pt.Id, "A:" + pt.Id);
                    break;
                case "Controls":
                    Item("Simple", "K:Simple"); Item("Rule-Based", "K:Rules");
                    break;
                case "Curves":
                    foreach (var c in s.P.Curves) Item(c.Id, "C:" + c.Id);
                    break;
                default:
                    foreach (string pg in EpaPropGrid.OptionPages) Item(pg, "O:" + pg);
                    break;
            }
            foreach (ListBoxItem it in _list.Items) if ((string)it.Tag == _sel) { _list.SelectedItem = it; break; }
            if (_list.SelectedItem == null) _sel = "";
        }
        finally { _busy = false; }
        EpaProps.Update(_sel);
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
        string kind = s.Built.Net.Pipes.FirstOrDefault(q => "L:" + q.Id == tag)?.Kind switch { "Pump" => "Pumps", "Valve" => "Valves", _ => "Pipes" };
        if (tag.StartsWith("C:", StringComparison.Ordinal)) kind = "Curves";
        if (tag.StartsWith("A:", StringComparison.Ordinal)) kind = "Patterns";
        if (tag.StartsWith("B:", StringComparison.Ordinal)) kind = "Labels";
        if (tag.StartsWith("K:", StringComparison.Ordinal)) kind = "Controls";
        if (tag.StartsWith("O:", StringComparison.Ordinal)) kind = "Options";
        else if (tag.StartsWith("N:", StringComparison.Ordinal)) {
            var nd = s.Built.Net.Node(tag[2..]);
            s.LooseRes.TryGetValue(tag[2..], out var lr);
            kind = nd?.Tank == true || lr?.Tank == true ? "Tanks" : nd?.Kind == HydroNodeKind.Reservoir || lr != null ? "Reservoirs" : "Junctions";
        }
        _sel = tag;
        _busy = true;
        try { _kind.SelectedItem = kind; } finally { _busy = false; }
        FillList();
        if (_list.SelectedItem is ListBoxItem it) _list.ScrollIntoView(it);
    }

    // ───────────────────────────────────────────────────────── 범례
    private static readonly Color[] Ramp = { Color.FromRgb(0, 0, 255), Color.FromRgb(0, 255, 255), Color.FromRgb(0, 255, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(255, 0, 0) };

    private void FillLegends()
    {
        EpaLegend.Refresh();      // 모형 위의 범례 창도 같은 값으로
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

    /// <summary>고른 것의 편집 창 — 곡선은 Curve Editor · 나머지는 Property Editor.</summary>
    private void Open()
    {
        if (_sel.StartsWith("C:", StringComparison.Ordinal)) { if (EpaCurveWindow.Edit(_sel[2..])) Reload(); return; }
        if (_sel.StartsWith("A:", StringComparison.Ordinal)) { if (EpaPatternWindow.Edit(_sel[2..])) Reload(); return; }
        if (_sel.StartsWith("K:", StringComparison.Ordinal) && EpaMode.Current is { } ks)
        {
            bool rules = _sel == "K:Rules";
            string? t = rules
                ? EpaTextWindow.Edit("Rule-Based Controls Editor", ks.P.Rules, "RULE 이름 / IF 조건 / AND · OR 조건 / THEN 동작 / ELSE 동작 / PRIORITY 값 — 예: RULE 1 · IF TANK 1 LEVEL ABOVE 19.1 · THEN PUMP 335 STATUS IS CLOSED")
                : EpaTextWindow.Edit("Simple Controls Editor", ks.P.Controls, "줄마다 하나 — LINK 이름 상태 IF NODE 이름 ABOVE / BELOW 값 · LINK 이름 상태 AT TIME 시각 · LINK 이름 상태 AT CLOCKTIME 시각 AM/PM");
            if (t != null) { if (rules) ks.P.Rules = t; else ks.P.Controls = t; ks.SaveDirty = true; EpaMode.Touch(false); }
            return;
        }
        EpaProps.Show(_sel);
    }

    private void Add()
    {
        string kind = _kind.SelectedItem as string ?? "";
        if (kind == "Curves") { EpaCurveWindow.Edit(null); Reload(); return; }
        if (kind == "Patterns") { EpaPatternWindow.Edit(null); Reload(); return; }
        if (kind == "Controls") { Open(); return; }
        string k = kind switch { "Junctions" => "J", "Reservoirs" => "R", "Tanks" => "T", "Labels" => "L", "Pipes" => "P", "Pumps" => "U", "Valves" => "V", _ => "" };
        if (k.Length > 0) EpaMode.Send("DHEPAADD", new() { ["kind"] = k });
    }
}
