using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using DH.Pipe.Core.Hydro;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «최대한 기존 EPANET 과 동일해야 기존 사용자들이 편하게 쓸 수 있어»] EPANET 의 Browser 창을 옮겨 그린 것.
/// ★[JACK 1204 스샷(원조 Browser) «브라우저도 EPANET 처럼 최대한 비슷하게 — 버튼이나 사이즈 등등»]
///   크기 · 자리 · 색은 원본 폼(참고자료\EPANET2.2-2.2.0\Delphi_GUI\epanet2w\Fbrowser.dfm)과 JACK 스샷에서 잰 값을 따랐다:
///   · 글꼴 Segoe UI 8pt(11 px) · 목록 9pt(12 px · 줄 높이 17) · 칸 높이 22 · 칸 사이 3 · 흰 칸 + 회색 테두리(#8D8D8D) + 가는 꺾쇠
///   · Data 탭: 종류 칸 → 이름 목록 → 그림 단추 셋(Add 27 · Delete 30 · Edit 28 × 27 — 글자 없이 그림 · 마우스를 올리면 Add / Delete / Edit)
///   · Map 탭: Nodes · Links · Time 칸 → 시간 막대(16) → 재생 단추 넷(되감기 · 뒤로 · 멈춤 · 앞으로 — 21 × 21) → 재생 속도 막대(눈금 0 ~ 10)
///   · 범례는 Browser 에 없다(원조처럼 지도 위 범례 창 — 두 번 누르면 Legend Editor).
///   단추 그림은 원본 그림(17 × 17 · 15 × 12)과 같은 모양의 선 그림(벡터) — 어떤 화면 배율에서도 또렷하다(JACK 1202 «고화질로 똑같은 모양»).
/// 이 창은 도면을 직접 고치지 않는다 — 넣은 값은 메모리에 두고(EpaMode.Touch) 저장 · 다시 그리기는 한가할 때, 그리기 · 지우기 · 해석은 명령으로.
/// </summary>
internal sealed class EpaBrowser : UserControl
{
    internal static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x28)), Sub = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)),
        Line = new SolidColorBrush(Color.FromRgb(0xC8, 0xCE, 0xD4)), RoBack = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1)), Navy = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x80));

    private static readonly string[] Kinds = { "Junctions", "Reservoirs", "Tanks", "Pipes", "Pumps", "Valves", "Labels", "Patterns", "Curves", "Controls", "Options" };
    internal static readonly string[] NodeViews = { "No View", "Elevation", "Base Demand", "Initial Quality", "Demand", "Head", "Pressure", "Quality" };
    internal static readonly string[] LinkViews = { "No View", "Length", "Diameter", "Roughness", "Bulk Coeff.", "Wall Coeff.", "Flow", "Velocity", "Unit Headloss", "Friction Factor", "Reaction Rate", "Quality" };

    // ───────────────────────────────────────────────────────── 칸
    private readonly ComboBox _kind = new();
    private readonly ListBox _list = new();
    private readonly Button _add, _del, _edit;
    private readonly ComboBox _nodeView = new(), _linkView = new(), _time = new();
    private readonly ScrollBar _timeBar = new() { Orientation = Orientation.Horizontal, Height = 16, Minimum = 0, Maximum = 0, SmallChange = 1, LargeChange = 1, ViewportSize = 0 };
    private readonly Button _rew, _stop;
    private readonly ToggleButton _back, _fwd;
    private readonly Slider _speed = new() { Minimum = 0, Maximum = 10, Value = 5, TickFrequency = 1, IsSnapToTickEnabled = true, TickPlacement = TickPlacement.BottomRight, ToolTip = "Animation Speed" };
    private readonly DispatcherTimer _vcr = new();
    private bool _busy;
    private string _sel = "";      // 고른 객체의 표식(«N:12» · «L:P3» · «O:Hydraulics»)

    /// <summary>목록 한 줄 — 글과 표식. 줄을 객체로 두면 이름이 같은 줄(글 Labels)도 따로 고를 수 있다.</summary>
    private sealed class Row(string text, string tag)
    {
        public readonly string Text = text, Tag = tag;
        public override string ToString() => Text;
    }
    private List<Row> _rows = new();
    private readonly Dictionary<string, int> _rowOf = new(StringComparer.Ordinal);
    private (string Kind, object? Built, int Loose, int Res) _shown;      // 목록이 지금 보이는 것(같으면 모형에서 누를 때 다시 안 만든다)

    public EpaBrowser()
    {
        FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
        FontSize = 11;
        Foreground = Brushes.Black;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        Resources.MergedDictionaries.Add(Look.Value);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        EpaTrace.Hook();      // 모형에서 Shift + 휠 = 급수원 · 하류 추적(EPANET 모드의 Browser 가 생길 때 한 번)

        // ── Data 탭
        StyleCombo(_kind);
        _kind.Margin = new Thickness(3, 3, 3, 0);
        _kind.MaxDropDownHeight = 11 * 17 + 4;      // 원조: DropDownCount 11(종류 열한 개가 다 보임)
        foreach (string k in Kinds) _kind.Items.Add(k);
        _busy = true;
        try { _kind.SelectedIndex = 0; } finally { _busy = false; }      // 단추를 만들기 전이라 목록은 아직 안 채운다
        _kind.SelectionChanged += (_, _) => { if (!_busy) FillList(true); };

        _list.Margin = new Thickness(3, 3, 3, 0);
        _list.FontSize = 12;
        _list.BorderBrush = new SolidColorBrush(Color.FromRgb(0x82, 0x87, 0x90));
        _list.ItemContainerStyle = (Style)Look.Value["EpaListItem"];
        // ★[JACK 1204 «값이 나온 상태에서 좀 버벅임»] 절점이 만 개를 넘는 관망: 보이는 줄만 만든다(원조도 TVirtualListBox) — 전에는 줄마다 칸을 만들어 누를 때마다 수만 개를 다시 지었다
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.SelectionChanged += (_, _) =>
        {
            if (_busy || _list.SelectedItem is not Row it) return;
            _sel = it.Tag;
            EpaProps.Update(_sel);
            if (_sel.StartsWith("N:", StringComparison.Ordinal) || _sel.StartsWith("L:", StringComparison.Ordinal)) EpaMode.GoTo(_sel);
        };
        _list.MouseDoubleClick += (_, e) => { if (e.ChangedButton == MouseButton.Left) Run(Open); };
        // 원조 Browser 의 글쇠: Insert = Add · Delete = Delete · Enter = Edit
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Insert && _add!.IsEnabled) { Run(Add); e.Handled = true; }
            else if (e.Key == Key.Delete && _del!.IsEnabled) { Run(Delete); e.Handled = true; }
            else if (e.Key == Key.Enter && _edit!.IsEnabled) { Run(Open); e.Handled = true; }
        };

        _add = Flat(27, 27, "Add", "add", () => Run(Add));
        _del = Flat(30, 27, "Delete", "delete", () => Run(Delete));
        _edit = Flat(28, 27, "Edit", "edit", () => Run(Open));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 8) };
        tools.Children.Add(_add); tools.Children.Add(_del); tools.Children.Add(_edit);

        var data = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_kind, Dock.Top); data.Children.Add(_kind);
        DockPanel.SetDock(tools, Dock.Bottom); data.Children.Add(tools);
        data.Children.Add(_list);

        // ── Map 탭(원본 폼의 자리: Nodes 5 · 칸 19 · Links 52 · 칸 66 · Time 98 · 칸 113 · 막대 136 · 단추 155 · 속도 179)
        var map = new StackPanel();
        TextBlock Cap(string t, double top) => new() { Text = t, Margin = new Thickness(4, top, 3, 1) };
        foreach (var cb in new[] { _nodeView, _linkView, _time }) { StyleCombo(cb); cb.Margin = new Thickness(3, 0, 3, 0); }
        _nodeView.ToolTip = "Node View"; _linkView.ToolTip = "Link View"; _time.ToolTip = "Time";
        map.Children.Add(Cap("Nodes", 5)); map.Children.Add(_nodeView);
        map.Children.Add(Cap("Links", 10)); map.Children.Add(_linkView);
        map.Children.Add(Cap("Time", 9)); map.Children.Add(_time);
        _timeBar.Margin = new Thickness(4, 1, 4, 0);
        map.Children.Add(_timeBar);
        _rew = Flat(21, 21, "Rewind", "rewind", Rewind);
        _back = FlatToggle("Back", "back");
        _stop = Flat(21, 21, "Stop", "stop", Pause);
        _fwd = FlatToggle("Forward", "forward");
        var vcr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        foreach (var b in new ButtonBase[] { _rew, _back, _stop, _fwd }) { b.Margin = new Thickness(1, 0, 1, 0); vcr.Children.Add(b); }
        map.Children.Add(vcr);
        _speed.Margin = new Thickness(3, 3, 3, 4);
        map.Children.Add(_speed);

        foreach (string v in NodeViews) _nodeView.Items.Add(v);
        foreach (string v in LinkViews) _linkView.Items.Add(v);
        _nodeView.SelectionChanged += (_, _) => { if (_busy || EpaMode.Current is not { } s) return; s.P.NodeView = _nodeView.SelectedItem as string ?? "No View"; s.SaveDirty = true; s.DrawDirty = true; EpaLegend.Refresh(); UpdateVcr(); };
        _linkView.SelectionChanged += (_, _) => { if (_busy || EpaMode.Current is not { } s) return; s.P.LinkView = _linkView.SelectedItem as string ?? "No View"; s.SaveDirty = true; s.DrawDirty = true; EpaLegend.Refresh(); UpdateVcr(); };
        _time.SelectionChanged += (_, _) => { if (!_busy && _time.SelectedIndex >= 0) EpaMode.SetPeriod(_time.SelectedIndex); };
        // 원조: 끄는 동안은 칸의 글만 따라가고, 놓거나 화살표 · 빈 곳을 누르면 그 시각으로(끄는 동안 그리면 수만 객체를 칸마다 다시 그린다)
        _timeBar.Scroll += (_, e) =>
        {
            if (_busy) return;
            int k = (int)Math.Round(_timeBar.Value);
            if (e.ScrollEventType == ScrollEventType.ThumbTrack) { _busy = true; try { if (k < _time.Items.Count) _time.SelectedIndex = k; } finally { _busy = false; } return; }
            EpaMode.SetPeriod(k);
        };
        // 원조 VCRTimer: 간격 = 100 ms × (11 − 속도) · 앞 / 뒤 단추가 눌려 있는 동안 한 칸씩(끝에서 처음으로 돈다)
        _speed.ValueChanged += (_, _) => _vcr.Interval = TimeSpan.FromMilliseconds(100 * (_speed.Maximum + 1 - _speed.Value));
        _vcr.Interval = TimeSpan.FromMilliseconds(100 * (_speed.Maximum + 1 - _speed.Value));
        _vcr.Tick += (_, _) => VcrTick();

        var tabs = new TabControl { Style = (Style)Look.Value["EpaTabs"], Padding = new Thickness(0) };
        tabs.Items.Add(new TabItem { Header = "Data", Content = data, Style = (Style)Look.Value["EpaTab"] });
        tabs.Items.Add(new TabItem { Header = "Map", Content = new ScrollViewer { Content = map, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Style = (Style)Look.Value["EpaTab"] });
        Content = tabs;
        UpdateButtons();
        UpdateVcr();
    }

    private static void Run(Action a)
    {
        try { a(); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 브라우저 — " + ex.Message); }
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
        FillList(true);
        EpaLegend.Refresh();      // 모형 위의 범례 창도 같은 값으로
        FillTime();
    }

    /// <summary>시간 목록 · 막대 · 재생 단추를 지금 결과에 맞춘다(원조: 정상 상태 = «Single Period» · 한 칸이면 막대 꺼짐).</summary>
    internal void FillTime()
    {
        var res = EpaMode.Current?.Res;
        var o = res != null && res.Ok ? res.Out : null;
        _busy = true;
        try
        {
            int n = o?.Periods ?? 0;
            if (_time.Items.Count != n || (n > 0 && _time.Tag as EpaOutFile != o))
            {
                _time.Items.Clear();
                for (int i = 0; i < n; i++) _time.Items.Add(n == 1 && o!.Duration == 0 ? "Single Period" : EpaOutFile.Clock(o!.TimeOf(i)) + " Hrs");
                _time.Tag = o;
            }
            _time.IsEnabled = n > 0;
            _timeBar.IsEnabled = n > 1;
            _timeBar.Maximum = Math.Max(0, n - 1);
            if (n > 0) { _time.SelectedIndex = Math.Clamp(res!.Period, 0, n - 1); _timeBar.Value = _time.SelectedIndex; }
            else _timeBar.Value = 0;
        }
        finally { _busy = false; }
        UpdateVcr();
    }

    /// <summary>
    /// 이름 목록을 채운다. <paramref name="force"/> 가 거짓이면(모형에서 객체를 눌렀을 때) 같은 종류 · 같은 관망이면 목록은 그대로 두고 고르기만 한다.
    /// </summary>
    private void FillList(bool force)
    {
        var s = EpaMode.Current;
        string kind = _kind.SelectedItem as string ?? "Junctions";
        var key = (kind, (object?)s?.Built, s?.LooseIds.Count ?? -1, s?.LooseRes.Count ?? -1);
        bool big = kind is "Junctions" or "Reservoirs" or "Tanks" or "Pipes" or "Pumps" or "Valves";
        _busy = true;
        try
        {
            if (force || !big || key != _shown)
            {
                var rows = new List<Row>();
                if (s?.Built != null)
                {
                    void Item(string text, string tag) => rows.Add(new Row(text, tag));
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
                            for (int li = 0; li < s.P.Labels.Count; li++) Item(s.P.Labels[li].Text, "B:" + li.ToString(CultureInfo.InvariantCulture));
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
                }
                _rows = rows;
                _rowOf.Clear();
                for (int i = 0; i < rows.Count; i++) _rowOf.TryAdd(rows[i].Tag, i);
                _list.ItemsSource = rows;
                _shown = key;
            }
            if (_rowOf.TryGetValue(_sel, out int at)) { _list.SelectedIndex = at; _list.ScrollIntoView(_rows[at]); }
            else { _list.SelectedIndex = -1; _sel = ""; }
        }
        finally { _busy = false; }
        UpdateButtons();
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

    /// <summary>모형에서 객체를 눌렀다 → 그 종류 · 그 이름을 고른다(같은 종류면 목록은 다시 안 만든다).</summary>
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
        else if (tag.StartsWith("N:", StringComparison.Ordinal))
        {
            var nd = s.Built.Net.Node(tag[2..]);
            s.LooseRes.TryGetValue(tag[2..], out var lr);
            kind = nd?.Tank == true || lr?.Tank == true ? "Tanks" : nd?.Kind == HydroNodeKind.Reservoir || lr != null ? "Reservoirs" : "Junctions";
        }
        _sel = tag;
        _busy = true;
        try { _kind.SelectedItem = kind; } finally { _busy = false; }
        FillList(false);
    }

    /// <summary>원조처럼 단추를 켜고 끈다: 목록이 비면 Edit · Delete 꺼짐 · Labels 는 Add 꺼짐(지도 도구줄로 넣음) · Controls · Options 는 Edit 만 · 관 · 펌프 · 밸브는 절점이 둘 넘어야 Add.</summary>
    private void UpdateButtons()
    {
        string kind = _kind.SelectedItem as string ?? "";
        var s = EpaMode.Current;
        bool any = _rows.Count > 0;
        bool add = s?.Built != null;
        if (kind is "Pipes" or "Pumps" or "Valves" && s?.Built != null) add = s.Built.Net.Nodes.Count + s.LooseIds.Count >= 2;
        if (kind == "Labels") add = false;
        bool del = any;
        if (kind is "Controls" or "Options") { add = false; del = false; }
        _add.IsEnabled = add; _del.IsEnabled = del; _edit.IsEnabled = any;
    }

    // ───────────────────────────────────────────────────────── 단추 일
    private void Delete()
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
    }

    /// <summary>고른 것의 편집 창 — 곡선은 Curve Editor · 나머지는 Property Editor.</summary>
    private void Open()
    {
        if (_sel.Length == 0 && _list.SelectedItem is Row r) _sel = r.Tag;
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
        string k = kind switch { "Junctions" => "J", "Reservoirs" => "R", "Tanks" => "T", "Pipes" => "P", "Pumps" => "U", "Valves" => "V", _ => "" };
        if (k.Length > 0) EpaMode.Send("DHEPAADD", new() { ["kind"] = k });
    }

    // ───────────────────────────────────────────────────────── 재생(원조 VCR)
    private static bool IsOutputView(string view, bool node)
        => node ? view is "Demand" or "Head" or "Pressure" or "Quality"
                : view is "Flow" or "Velocity" or "Unit Headloss" or "Friction Factor" or "Reaction Rate" or "Quality";

    /// <summary>원조 UpdateVCRStatus: 해석 결과가 있고 · 시각이 둘 넘고 · 보는 값 하나라도 해석 값일 때만 재생 단추를 켠다.</summary>
    private void UpdateVcr()
    {
        var s = EpaMode.Current;
        var o = s?.Res != null && s.Res.Ok ? s.Res.Out : null;
        bool on = o != null && o.Periods > 1 && (IsOutputView(s!.P.NodeView, true) || IsOutputView(s.P.LinkView, false));
        if (!on) Pause();
        foreach (UIElement b in new UIElement[] { _rew, _back, _stop, _fwd, _speed }) b.IsEnabled = on;
    }

    private void Pause()
    {
        _vcr.Stop();
        _back.IsChecked = false; _fwd.IsChecked = false;
    }

    private void Rewind()
    {
        Pause();
        EpaMode.SetPeriod(0);
    }

    private void VcrTick()
    {
        var s = EpaMode.Current;
        var o = s?.Res != null && s.Res.Ok ? s.Res.Out : null;
        if (o == null || o.Periods < 2) { Pause(); return; }
        if (s!.DrawDirty) return;      // 앞 시각을 아직 다 그리지 않았다 — 밀린 칸을 쌓지 않고 기다린다
        int now = s.Res!.Period, n = o.Periods;
        if (_fwd.IsChecked == true) EpaMode.SetPeriod(now >= n - 1 ? 0 : now + 1);
        else if (_back.IsChecked == true) EpaMode.SetPeriod(now <= 0 ? n - 1 : now - 1);
        else _vcr.Stop();
    }

    // ───────────────────────────────────────────────────────── 생김새
    private void StyleCombo(ComboBox cb) => cb.Style = (Style)Look.Value["EpaCombo"];

    private Button Flat(double w, double h, string tip, string glyph, Action run)
    {
        var b = new Button { Width = w, Height = h, ToolTip = tip, Style = (Style)Look.Value["EpaFlat"] };
        SetGlyph(b, glyph);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>뒤로 · 앞으로 — 눌린 채 있는 단추(둘 가운데 하나만 · 다시 누르면 풀림 — 원조 GroupIndex 1 · AllowAllUp).</summary>
    private ToggleButton FlatToggle(string tip, string glyph)
    {
        var b = new ToggleButton { Width = 21, Height = 21, ToolTip = tip, Style = (Style)Look.Value["EpaFlatToggle"] };
        SetGlyph(b, glyph);
        b.Click += (_, _) =>
        {
            if (b.IsChecked == true)
            {
                var other = ReferenceEquals(b, _back) ? _fwd : _back;
                other.IsChecked = false;
                _vcr.Start();
            }
            else if (_back.IsChecked != true && _fwd.IsChecked != true) _vcr.Stop();
        };
        return b;
    }

    private static void SetGlyph(ButtonBase b, string name)
    {
        var img = new System.Windows.Controls.Image { Stretch = Stretch.None, SnapsToDevicePixels = true };
        void Pick() => img.Source = Glyphs.Get(name, b.IsEnabled);
        Pick();
        b.IsEnabledChanged += (_, _) => Pick();
        b.Content = img;
    }

    /// <summary>원조의 테마 모양(윈도우 10/11 에서 VCL 이 그리는 것)을 옮긴 스타일 — 잰 색: 칸 테두리 #8D8D8D · 꺾쇠 #6F6F6F · 탭 바탕 #F9F9F9 · 탭 테두리 #E5E5E5.</summary>
    private static readonly Lazy<ResourceDictionary> Look = new(() => (ResourceDictionary)XamlReader.Parse(LookXaml));

    private const string LookXaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style x:Key="EpaComboItem" TargetType="ComboBoxItem">
    <Setter Property="SnapsToDevicePixels" Value="True"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBoxItem">
          <Border x:Name="Bd" Background="Transparent" Padding="3,1,3,2">
            <ContentPresenter/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#0078D7"/>
              <Setter Property="Foreground" Value="#FFFFFF"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaCombo" TargetType="ComboBox">
    <Setter Property="Height" Value="22"/>
    <Setter Property="SnapsToDevicePixels" Value="True"/>
    <Setter Property="Foreground" Value="#000000"/>
    <Setter Property="ItemContainerStyle" Value="{StaticResource EpaComboItem}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ComboBox">
          <Grid>
            <ToggleButton x:Name="Tg" Focusable="False" ClickMode="Press"
                          IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <Border x:Name="Bd" Background="#FFFFFF" BorderBrush="#8D8D8D" BorderThickness="1" SnapsToDevicePixels="True">
                    <Path x:Name="Ch" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,1,6,0"
                          Data="M0,0 L4,4 L8,0" Stroke="#6F6F6F" StrokeThickness="1"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#0078D7"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Background" Value="#F0F0F0"/>
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#CCCCCC"/>
                      <Setter TargetName="Ch" Property="Stroke" Value="#BFBFBF"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter x:Name="Shown" IsHitTestVisible="False" Margin="4,0,18,0" VerticalAlignment="Center" HorizontalAlignment="Left"
                              Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"/>
            <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="False" Focusable="False" PopupAnimation="None"
                   IsOpen="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
              <Border Background="#FFFFFF" BorderBrush="#646464" BorderThickness="1"
                      MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"
                      MaxHeight="{TemplateBinding MaxDropDownHeight}">
                <ScrollViewer SnapsToDevicePixels="True">
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsEnabled" Value="False">
              <Setter Property="Foreground" Value="#8D8D8D"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaListItem" TargetType="ListBoxItem">
    <Setter Property="Height" Value="17"/>
    <Setter Property="SnapsToDevicePixels" Value="True"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ListBoxItem">
          <Border x:Name="Bd" Background="Transparent" Padding="2,0,2,0">
            <ContentPresenter VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsSelected" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#0078D7"/>
              <Setter Property="Foreground" Value="#FFFFFF"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaFlat" TargetType="Button">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="Button">
          <Border x:Name="Bd" Background="Transparent" BorderBrush="Transparent" BorderThickness="1">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#E5F3FF"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="#CCE8FF"/>
            </Trigger>
            <Trigger Property="IsPressed" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#CCE8FF"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="#99D1FF"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False">
              <Setter TargetName="Bd" Property="Background" Value="Transparent"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="Transparent"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaFlatToggle" TargetType="ToggleButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ToggleButton">
          <Border x:Name="Bd" Background="Transparent" BorderBrush="Transparent" BorderThickness="1">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#E5F3FF"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="#CCE8FF"/>
            </Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#CCE8FF"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="#99D1FF"/>
            </Trigger>
            <Trigger Property="IsPressed" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#CCE8FF"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="#99D1FF"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False">
              <Setter TargetName="Bd" Property="Background" Value="Transparent"/>
              <Setter TargetName="Bd" Property="BorderBrush" Value="Transparent"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaTabs" TargetType="TabControl">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TabControl">
          <DockPanel>
            <TabPanel DockPanel.Dock="Top" IsItemsHost="True" Margin="2,2,2,-1" Panel.ZIndex="1"/>
            <Border Background="#F9F9F9" BorderBrush="#E5E5E5" BorderThickness="1" SnapsToDevicePixels="True">
              <ContentPresenter ContentSource="SelectedContent"/>
            </Border>
          </DockPanel>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key="EpaTab" TargetType="TabItem">
    <Setter Property="Foreground" Value="#000000"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="TabItem">
          <Border x:Name="Bd" Background="#F0F0F0" BorderBrush="#E5E5E5" BorderThickness="1,1,1,0" Padding="6,2,6,2" Margin="0,2,0,1" SnapsToDevicePixels="True">
            <ContentPresenter ContentSource="Header" HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#E5F1FB"/>
            </Trigger>
            <Trigger Property="IsSelected" Value="True">
              <Setter TargetName="Bd" Property="Background" Value="#F9F9F9"/>
              <Setter TargetName="Bd" Property="Margin" Value="-2,0,-2,0"/>
              <Setter TargetName="Bd" Property="Padding" Value="8,3,8,3"/>
              <Setter Property="Panel.ZIndex" Value="1"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>
""";

    /// <summary>
    /// 원조 Browser 단추 그림을 같은 모양의 선 그림으로(원본 칸: Add · Edit 17 × 17 · Delete 16 × 16 · 재생 15 × 12 · 멈춤 16 × 16).
    /// 켜짐 = 원본 왼쪽 그림(검은 채움) · 꺼짐 = 원본 오른쪽 그림(흰 빛 + 회색 윤곽 — 눌러지지 않는 단추).
    /// </summary>
    internal static class Glyphs
    {
        private static readonly Dictionary<string, ImageSource> _cache = new();

        private static SolidColorBrush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        private static Pen P(Brush b, double w, PenLineCap cap = PenLineCap.Flat) { var p = new Pen(b, w) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Miter }; p.Freeze(); return p; }
        private static readonly Brush Black = B(0, 0, 0), White = B(0xFF, 0xFF, 0xFF), Gray = B(0x80, 0x80, 0x80), Yellow = B(0xFF, 0xFF, 0x00),
            BlueF = B(0x00, 0x00, 0xBF), Magenta = B(0xBF, 0x00, 0xBF), Wood = B(0xFF, 0xE0, 0x9A), Off = B(0xA0, 0xA0, 0xA0);

        internal static ImageSource Get(string name, bool on)
        {
            string key = name + (on ? "|1" : "|0");
            if (_cache.TryGetValue(key, out var hit)) return hit;
            var (w, h) = name switch { "add" or "edit" => (17.0, 17.0), "delete" or "stop" => (16.0, 16.0), _ => (15.0, 12.0) };
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));      // 그림 크기를 못 박는다
                Draw(dc, name, on);
            }
            g.Freeze();
            var img = new DrawingImage(g);
            img.Freeze();
            return _cache[key] = img;
        }

        private static Geometry Poly(params double[] xy)
        {
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), true, true);
                for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            geo.Freeze();
            return geo;
        }

        /// <summary>꺼진 단추 모양 — 모양의 윤곽을 흰 빛(오른쪽 아래로 1 칸) 위에 회색으로.</summary>
        private static void Emboss(DrawingContext dc, Geometry geo)
        {
            dc.PushTransform(new TranslateTransform(0.8, 0.8));
            dc.DrawGeometry(null, P(White, 1), geo);
            dc.Pop();
            dc.DrawGeometry(null, P(Off, 1), geo);
        }

        private static void Draw(DrawingContext dc, string name, bool on)
        {
            switch (name)
            {
                case "rewind":      // 막대 + 왼쪽 세모(|◀)
                {
                    var bar = new RectangleGeometry(new Rect(2, 1, 3, 10));
                    var tri = Poly(13, 0.5, 13, 11.5, 6.5, 6);
                    if (on) { dc.DrawGeometry(Black, null, bar); dc.DrawGeometry(Black, null, tri); }
                    else { Emboss(dc, new RectangleGeometry(new Rect(2.5, 1.5, 2, 9))); Emboss(dc, Poly(12.5, 1.5, 12.5, 10.5, 7.5, 6)); }
                    break;
                }
                case "back":        // 왼쪽 세모(◀)
                    if (on) dc.DrawGeometry(Black, null, Poly(11, 0.5, 11, 11.5, 4.5, 6));
                    else Emboss(dc, Poly(10.5, 1.5, 10.5, 10.5, 5.5, 6));
                    break;
                case "forward":     // 오른쪽 세모(▶)
                    if (on) dc.DrawGeometry(Black, null, Poly(5, 0.5, 5, 11.5, 11.5, 6));
                    else Emboss(dc, Poly(5.5, 1.5, 5.5, 10.5, 10.5, 6));
                    break;
                case "stop":        // 테 두른 네모 안에 검은 네모(▣)
                    if (on)
                    {
                        dc.DrawRectangle(null, P(Black, 1), new Rect(1.5, 1.5, 12, 12));
                        dc.DrawLine(P(White, 1), new Point(2, 2.5), new Point(13, 2.5)); dc.DrawLine(P(White, 1), new Point(2.5, 2), new Point(2.5, 13));
                        dc.DrawLine(P(Gray, 1), new Point(3, 12.5), new Point(13, 12.5)); dc.DrawLine(P(Gray, 1), new Point(12.5, 3), new Point(12.5, 13));
                        dc.DrawRectangle(Black, null, new Rect(5, 5, 5, 5));
                    }
                    else { Emboss(dc, new RectangleGeometry(new Rect(2.5, 2.5, 11, 11))); Emboss(dc, new RectangleGeometry(new Rect(5.5, 5.5, 4, 4))); }
                    break;
                case "delete":      // 굵은 X
                {
                    var pen = P(on ? Black : Off, 2.1);
                    if (!on) { dc.PushTransform(new TranslateTransform(0.8, 0.8)); dc.DrawLine(P(White, 2.1), new Point(2, 1.8), new Point(13.4, 13.2)); dc.DrawLine(P(White, 2.1), new Point(13.4, 1.8), new Point(2.4, 12.6)); dc.Pop(); }
                    dc.DrawLine(pen, new Point(2, 1.8), new Point(13.4, 13.2));
                    dc.DrawLine(pen, new Point(13.4, 1.8), new Point(2.4, 12.6));
                    break;
                }
                case "add":         // 반짝이 + 새 기록(흰 칸 + 노란 띠)
                {
                    var ink = on ? Black : Off;
                    // 반짝이 — 회색 테두리 안에 노란 살
                    var c = new Point(3.5, 6);
                    var rays = new[] { (3.5, 1.0), (3.5, 11.0), (0.2, 6.0), (6.8, 6.0), (0.8, 3.2), (6.2, 8.8), (0.8, 8.8), (6.2, 3.2) };
                    foreach (var (x, y) in rays) dc.DrawLine(P(on ? Gray : Off, 1.7, PenLineCap.Round), c, new Point(x, y));
                    if (on) foreach (var (x, y) in rays) dc.DrawLine(P(Yellow, 0.8, PenLineCap.Round), c, new Point(x, y));
                    // 흰 칸(위)과 노란 띠(아래)
                    dc.DrawRectangle(White, P(ink, 1), new Rect(5.5, 6.5, 6, 6));
                    dc.DrawLine(P(on ? Gray : Off, 1), new Point(6.5, 8.5), new Point(10.5, 8.5));
                    dc.DrawLine(P(on ? Gray : Off, 1), new Point(7, 10.5), new Point(10.5, 10.5));
                    dc.DrawRectangle(on ? Yellow : White, P(ink, 1), new Rect(8.5, 12.5, 7, 3));
                    if (on) foreach (var (x, y) in new[] { (10, 13), (12, 13), (14, 13), (9, 14), (11, 14), (13, 14) }) dc.DrawRectangle(White, null, new Rect(x, y, 1, 1));
                    break;
                }
                case "edit":        // 파란 서식 창 + 연필
                {
                    var frame = on ? BlueF : Off;
                    dc.DrawRectangle(null, P(frame, 1), new Rect(1.5, 5.5, 11, 9));
                    dc.DrawRectangle(frame, null, new Rect(1, 5, 12, 3));
                    if (on) foreach (int x in new[] { 2, 5, 8 }) dc.DrawRectangle(White, null, new Rect(x, 6, 1, 1));
                    var dash = on ? Black : Off;
                    foreach (int y in new[] { 9, 11 }) foreach (int x in new[] { 3, 6, 9 }) dc.DrawRectangle(dash, null, new Rect(x, y, 2, 1));
                    dc.DrawRectangle(on ? Gray : Off, null, new Rect(2, 13, 10, 1));
                    // 연필 — 오른쪽 위 지우개(자홍)에서 왼쪽 아래 촉으로
                    Point top = new(15.3, 1.6), tip = new(10.6, 12.6);
                    double len = Math.Sqrt((tip.X - top.X) * (tip.X - top.X) + (tip.Y - top.Y) * (tip.Y - top.Y));
                    double dx = (tip.X - top.X) / len, dy = (tip.Y - top.Y) / len, nx = -dy, ny = dx, hw = 1.5;
                    Point At(double s, double t) => new(top.X + dx * s + nx * t, top.Y + dy * s + ny * t);
                    double body = len - 3.0;
                    var bodyGeo = Poly(At(1.8, -hw).X, At(1.8, -hw).Y, At(body, -hw).X, At(body, -hw).Y, At(body, hw).X, At(body, hw).Y, At(1.8, hw).X, At(1.8, hw).Y);
                    var eraser = Poly(At(0, -hw).X, At(0, -hw).Y, At(1.8, -hw).X, At(1.8, -hw).Y, At(1.8, hw).X, At(1.8, hw).Y, At(0, hw).X, At(0, hw).Y);
                    var point = Poly(At(body, -hw).X, At(body, -hw).Y, At(len, 0).X, At(len, 0).Y, At(body, hw).X, At(body, hw).Y);
                    var line = P(on ? Black : Off, 0.9);
                    dc.DrawGeometry(on ? Yellow : null, line, bodyGeo);
                    dc.DrawGeometry(on ? Magenta : null, line, eraser);
                    dc.DrawGeometry(on ? Wood : null, line, point);
                    if (on) dc.DrawLine(P(Black, 1.2, PenLineCap.Round), At(len - 0.9, 0), At(len, 0));
                    break;
                }
            }
        }
    }
}
