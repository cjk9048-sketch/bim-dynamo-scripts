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
/// <summary>
/// ★[JACK 1203 «절점과 관로를 더블클릭하면 EPANET처럼 팝업»] 속성 표(Property Editor) — 브라우저와 더블클릭 팝업이 같이 쓴다.
/// </summary>
internal sealed class EpaPropGrid
{
    private static Brush Ink => EpaBrowser.Ink;
    private static readonly Brush Line = new SolidColorBrush(Color.FromRgb(0xC8, 0xCE, 0xD4)), RoBack = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1)), Navy = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x80));
    internal readonly TextBlock Title = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 6, 6, 2), Foreground = EpaBrowser.Ink };
    internal readonly Grid Grid = new() { Margin = new Thickness(6, 0, 6, 6) };
    private Grid _props => Grid;
    private TextBlock _title => Title;
    private string _sel = "";
    internal string Sel => _sel;
    /// <summary>값을 고쳤다 — 객체 자료(OD)의 같은 객체도 다시 적게 한다.</summary>
    private void Touch(bool redraw) { EpaMode.Touch(redraw); EpaMode.Current?.OdTouch.Add(_sel); }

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

    internal static string F(double v, string fmt = "0.##") => v.ToString(fmt, CultureInfo.InvariantCulture);
    private static string Fo(double? v, string fmt = "0.00") => v is double d ? d.ToString(fmt, CultureInfo.InvariantCulture) : "#N/A";
    internal static double? Num(string t) => t.Length == 0 ? null : double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    internal void Fill(string sel)
    {
        _sel = sel ?? "";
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
            s.LooseRes.TryGetValue(id, out var freeRes);
            bool res = n?.Kind == HydroNodeKind.Reservoir || freeRes != null;
            Begin((res ? "Reservoir " : "Junction ") + id);
            Ro(res ? "*Reservoir ID" : "*Junction ID", id);
            Ro("X-Coordinate", F(at.X)); Ro("Y-Coordinate", F(at.Y));
            Text("Description", ed?.Description ?? "", v => { Ed().Description = v; Touch(false); });
            Text("Tag", ed?.Tag ?? "", v => { Ed().Tag = v; Touch(false); });
            if (res)
            {
                var src = freeRes ?? s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, at)).FirstOrDefault();
                Text("*Total Head", F(n?.Head ?? src?.Head ?? 0), v => { if (Num(v) is double h && src != null) { src.Head = h; if (n != null) n.Head = h; Touch(true); } }, "수두(m) — 배수지의 수위 표고");
                Ro("Net Inflow", o == null ? "#N/A" : F(-o.Demand, "0.00"));
                Ro("Elevation", Fo(o?.Head)); Ro("Pressure", o == null ? "#N/A" : "0.00");
            }
            else
            {
                Text("*Elevation", n != null ? F(n.Elev) : F(ed?.Elev ?? 0), v => { Ed().Elev = Num(v); if (n != null && Num(v) is double z) n.Elev = z; Touch(true); },
                    "표고(m) — 비우면 종단의 관 높이(신설 노선) 또는 지표면 − 깊이. 값을 넣으면 그 값으로 고정");
                Text("Base Demand", n != null ? F(n.Demand * qf, "0.####") : F((ed?.Demand ?? 0) * qf, "0.####"), v => { double? q = Num(v); Ed().Demand = q / qf; if (n != null && q is double d) n.Demand = d / qf; Touch(true); },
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
        // ★[JACK 1203 «밸브나 펌프 버튼을 눌러서 관로 위에 추가»] 밸브 · 펌프 — 줄의 이름 · 차례는 EPANET 의 Property Editor 그대로
        if (p.Kind.Length > 0)
        {
            var raw = s.P.Pipes.FirstOrDefault(q => "P" + q.Uid == id);
            void Set(string key, string v) { p.Props[key] = v; Touch(true); }
            string flow = po == null ? "#N/A" : F(po.Flow, "0.00"), hl = po == null ? "#N/A" : F(Math.Abs(po.Headloss), "0.00");
            if (p.Kind == "Valve")
            {
                Begin("Valve " + id);
                Ro("*Valve ID", id); Ro("*Start Node", p.From); Ro("*End Node", p.To);
                Text("Description", pe?.Description ?? "", v => { Pe().Description = v; Touch(false); });
                Text("Tag", pe?.Tag ?? "", v => { Pe().Tag = v; Touch(false); });
                Text("*Diameter", F(p.DiaMm), v => { if (Num(v) is double d && d > 0) { p.DiaMm = d; if (raw != null) raw.DiaMm = d; Touch(true); } }, "관경(mm)");
                Choice("*Type", p.Prop("Type").Length > 0 ? p.Prop("Type") : "PRV", new[] { "PRV", "PSV", "PBV", "FCV", "TCV", "GPV" }, v => Set("Type", v));
                Text("*Setting", p.Prop("Setting").Length > 0 ? p.Prop("Setting") : "0", v => Set("Setting", v), "PRV · PSV · PBV = 압력(m) · FCV = 유량 · TCV = 손실 계수 · GPV = 손실 곡선의 ID");
                Text("Loss Coeff.", F(p.Loss), v => { p.Loss = Num(v) ?? 0; Pe().Loss = Num(v); Touch(false); }, "부손실 계수(완전히 열렸을 때)");
                Choice("Fixed Status", p.Prop("Status").Length > 0 ? p.Prop("Status") : "None", new[] { "None", "Open", "Closed" }, v => Set("Status", v));
                Ro("Flow", flow); Ro("Velocity", po == null ? "#N/A" : F(Math.Abs(po.Velocity), "0.00")); Ro("Headloss", hl);
            }
            else
            {
                Begin("Pump " + id);
                Ro("*Pump ID", id); Ro("*Start Node", p.From); Ro("*End Node", p.To);
                Text("Description", pe?.Description ?? "", v => { Pe().Description = v; Touch(false); });
                Text("Tag", pe?.Tag ?? "", v => { Pe().Tag = v; Touch(false); });
                Choice("Pump Curve", p.Prop("Curve"), new[] { "" }.Concat(s.P.Curves.Where(c => c.Type == "PUMP").Select(c => c.Id)).ToArray(), v => Set("Curve", v));
                Text("Power", p.Prop("Power"), v => Set("Power", v), "동력(kW) — 펌프 곡선이 없을 때. 곡선은 Browser › Curves 에서 만듦");
                Text("Speed", p.Prop("Speed").Length > 0 ? p.Prop("Speed") : "1", v => Set("Speed", v), "상대 속도(1 = 정격)");
                Choice("Initial Status", p.Prop("Status") == "Closed" ? "Closed" : "Open", new[] { "Open", "Closed" }, v => Set("Status", v));
                Ro("Flow", flow); Ro("Headloss", po == null ? "#N/A" : F(po.Headloss, "0.00"));
            }
            return;
        }
        Begin("Pipe " + id);
        Ro("*Pipe ID", id); Ro("*Start Node", p.From); Ro("*End Node", p.To);
        Text("Description", pe?.Description ?? (p.Existing ? "" : p.Label), v => { Pe().Description = v; Touch(false); });
        Text("Tag", pe?.Tag ?? "", v => { Pe().Tag = v; Touch(false); });
        Text("*Length", F(p.Length), v => { Pe().Length = Num(v); if (Num(v) is double l && l > 0) p.Length = l; Touch(true); }, "길이(m) — 비우면 그린 길이(신설 노선은 종단을 따라 잰 길이)");
        if (p.Existing) Text("*Diameter", F(p.DiaMm), v => { Pe().DiaMm = Num(v); if (Num(v) is double d && d > 0) p.DiaMm = d; Touch(true); }, "관경(mm)");
        else Ro("*Diameter", F(p.DiaMm) + "  (노선의 관)");
        Text("*Roughness", F(p.Rough), v => { Pe().Rough = Num(v); if (Num(v) is double r && r > 0) p.Rough = r; Touch(true); }, "조도 — H-W 는 C · D-W 는 mm · C-M 은 n");
        Text("Loss Coeff.", F(p.Loss), v => { Pe().Loss = Num(v); p.Loss = Num(v) ?? 0; Touch(false); }, "부손실 계수");
        Choice("Initial Status", p.Status, new[] { "Open", "Closed", "CV" }, v => { Pe().Status = v; p.Status = v; Touch(false); });
        Ro("Flow", po == null ? "#N/A" : F(po.Flow, "0.00")); Ro("Velocity", po == null ? "#N/A" : F(Math.Abs(po.Velocity), "0.00"));
        Ro("Unit Headloss", po == null ? "#N/A" : F(p.Length > 0 ? Math.Abs(po.Headloss) / p.Length * 1000 : 0, "0.00"));
    }

    private void OptionProps(EpaMode.State s)
    {
        var h = s.P.Hydro;
        Begin("Hydraulics Options");
        void T() => Touch(false);
        Choice("Flow Units", h.FlowUnits, HydroOptions.Units, v => { h.FlowUnits = v; T(); Fill(_sel); });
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
}
