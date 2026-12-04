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

    // ───────────────────────────────────────────────────────── 속성 표(Property Editor)
    private int _row;
    private static double _split = 1;      // 이름 칸 : 값 칸의 너비 비율(끌어서 바꾼 것)

    private void Begin(string title)
    {
        _title.Text = title;
        _props.Children.Clear(); _props.RowDefinitions.Clear(); _props.ColumnDefinitions.Clear();
        // ★[JACK 1203 스샷 «각 창의 가운데 줄은 마우스로 칸 크기가 조절되게»] 이름 칸 · 값 칸 사이를 끌어 나눈다. 나눈 비율은 모든 속성 표가 함께 쓰고 다시 그려도 남는다
        var c0 = new ColumnDefinition { Width = new GridLength(_split, GridUnitType.Star), MinWidth = 50 };
        var c1 = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 50 };
        _props.ColumnDefinitions.Add(c0); _props.ColumnDefinitions.Add(c1);
        _row = 0;
        if (title.Length > 0) Cells(Head("Property"), Head("Value"));
        var grip = new GridSplitter
        {
            Width = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent,
            ResizeBehavior = GridResizeBehavior.CurrentAndNext, ResizeDirection = GridResizeDirection.Columns, Cursor = Cursors.SizeWE, Focusable = false, ToolTip = "끌어서 칸 너비 바꿈",
        };
        grip.DragCompleted += (_, _) => { if (c1.ActualWidth > 1) _split = Math.Clamp(c0.ActualWidth / c1.ActualWidth, 0.15, 6); };
        Grid.SetColumn(grip, 0); Grid.SetRow(grip, 0); Grid.SetRowSpan(grip, 500); Panel.SetZIndex(grip, 10);
        _props.Children.Add(grip);
    }

    private static Border Head(string t) => new() { Child = new TextBlock { Text = t, Margin = new Thickness(4, 2, 4, 2), Foreground = Ink }, Background = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1) };

    private void Cells(UIElement a, UIElement b)
    {
        _props.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(a, _row); Grid.SetColumn(a, 0); _props.Children.Add(a);
        Grid.SetRow(b, _row); Grid.SetColumn(b, 1); _props.Children.Add(b);
        _row++;
    }

    private static Border Name(string t) => new() { Child = new TextBlock { Text = t, Margin = new Thickness(4, 3, 4, 3), Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = t }, Background = Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1) };

    /// <summary>읽기 전용 줄(EPANET: 노란 바탕 · 남색 글).</summary>
    private void Ro(string name, string value)
        => Cells(Name(name), new Border { Child = new TextBlock { Text = value, Margin = new Thickness(4, 3, 4, 3), Foreground = Navy }, Background = RoBack, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1) });

    private void Text(string name, string value, Action<string> set, string tip = "")
    {
        var tb = new TextBox { Text = value, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(2, 2, 2, 2), Foreground = Navy, ToolTip = tip.Length > 0 ? tip : null };
        string last = value;
        void Commit() { if (tb.Text == last) return; last = tb.Text; try { set(tb.Text.Trim()); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 값 — " + ex.Message); } }
        tb.LostKeyboardFocus += (_, _) => Commit();
        // ★[JACK 1203 «탭으로 다음 줄 넘어갈 때 다음 줄의 글씨를 덮어 놔 줘 — 바로 쳤을 때 원래 글이 지워지면서 써지게»] 칸에 들어가면 글 전체를 고른다(마우스로 눌러 들어가도)
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        tb.PreviewMouseLeftButtonDown += (_, e2) => { if (!tb.IsKeyboardFocusWithin) { e2.Handled = true; tb.Focus(); } };
        // ★[JACK 1204 «속성 창에서 입력하고 엔터를 누르면 적용되어서 그 칸에서 나가져야 해 — 지금은 엔터를 눌러도 커서가 깜박이는 상태»]
        //   Enter = 넣고 칸에서 나감 · Esc = 넣기 전 값으로 되돌리고 나감(먼저 받는 PreviewKeyDown — 캐드 창 안에서도 놓치지 않게)
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Return) { Commit(); e.Handled = true; Leave(tb); }
            else if (e.Key == Key.Escape) { tb.Text = last; e.Handled = true; Leave(tb); }
        };
        Cells(Name(name), tb);
    }

    /// <summary>칸에서 나간다 — 커서 · 글 고름을 풀고 초점을 표(창)로 돌린다(다음 칸으로 옮기지는 않음 — 원본 Property Editor 처럼 그 줄에 머묾).</summary>
    private void Leave(TextBox tb)
    {
        tb.Select(tb.Text.Length, 0);
        var scope = FocusManager.GetFocusScope(tb);
        if (scope != null) FocusManager.SetFocusedElement(scope, null);
        if (!_props.Focusable) _props.Focusable = true;
        _props.Focus();
        if (tb.IsKeyboardFocusWithin) Keyboard.ClearFocus();
    }

    private void Choice(string name, string value, string[] items, Action<string> set)
    {
        var cb = new ComboBox { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(2, 1, 2, 1) };
        foreach (string i in items) cb.Items.Add(i);
        cb.SelectedItem = value; if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string v) set(v); };
        Cells(Name(name), cb);
    }

    internal static string F(double v, string fmt = "0.##") => v.ToString(fmt, CultureInfo.InvariantCulture);
    private static string Fo(double? v, string fmt = "0.00") => v is double d ? d.ToString(fmt, CultureInfo.InvariantCulture) : "#N/A";
    internal static double? Num(string t) => t.Length == 0 ? null : double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    /// <summary>값을 고쳤다 — 객체 자료(OD)의 같은 객체도 다시 적게 한다.</summary>
    private void Touch(bool redraw) { EpaMode.Touch(redraw); EpaMode.Current?.OdTouch.Add(_sel); }

    /// <summary>이름 → 값 묶음(Extra · Props)에 두는 줄 — EPANET 속성 창에는 있으나 아직 해석에 안 쓰는 값도 여기 적어 둔다(파일 · 도면에 남는다).</summary>
    private void Kept(string name, string now, Func<Dictionary<string, string>> dict, string key, string tip = "", bool rerun = false)
        => Text(name, now, v => { var d = dict(); if (v.Length == 0) d.Remove(key); else d[key] = v; Touch(rerun); }, tip);

    private void KeptChoice(string name, string now, string[] items, Func<Dictionary<string, string>> dict, string key)
        => Choice(name, now, items, v => { dict()[key] = v; Touch(false); });

    private static string Get(Dictionary<string, string>? d, string key, string fallback = "") => d != null && d.TryGetValue(key, out var v) && (v ?? "").Length > 0 ? v : fallback;

    // ★[JACK 1203 스샷 14장 «EPANET 기능들 죄다 찍었으니까 참고해»] 줄의 이름 · 차례 · 처음 값을 EPANET 2.2 의 Property Editor 화면 그대로
    internal void Fill(string sel)
    {
        _sel = sel ?? "";
        var s = EpaMode.Current;
        if (s?.Built == null || _sel.Length < 3) { Begin(""); return; }
        string id = _sel[2..];
        if (_sel.StartsWith("O:", StringComparison.Ordinal)) OptionProps(s, id);
        else if (_sel.StartsWith("N:", StringComparison.Ordinal)) NodeProps(s, id);
        else if (_sel.StartsWith("L:", StringComparison.Ordinal)) LinkProps(s, id);
        else if (_sel.StartsWith("B:", StringComparison.Ordinal) && int.TryParse(id, out int li) && li >= 0 && li < s.P.Labels.Count) LabelProps(s, s.P.Labels[li]);
        else Begin("");
    }

    /// <summary>EPANET 의 Label 속성 — Text · 자리 · Anchor Node · Meter Type · Meter ID · Font(크기).</summary>
    private void LabelProps(EpaMode.State s, EpaLabel lb)
    {
        void Changed() { s.SaveDirty = true; s.DrawDirty = true; }
        Begin("Label");
        Text("Text", lb.Text, v => { lb.Text = v; Changed(); EpaMode.ReloadBrowser(); });
        Text("X-Coordinate", F(lb.X, "0.000"), v => { if (Num(v) is double x) { lb.X = x; Changed(); } });
        Text("Y-Coordinate", F(lb.Y, "0.000"), v => { if (Num(v) is double y) { lb.Y = y; Changed(); } });
        Text("Anchor Node", lb.Anchor, v => { lb.Anchor = v; Changed(); });
        Choice("Meter Type", lb.MeterType, new[] { "None", "Node", "Link" }, v => { lb.MeterType = v; Changed(); });
        Text("Meter ID", lb.MeterId, v => { lb.MeterId = v; Changed(); }, "값을 붙일 절점 · 관의 이름(Browser › Map 에서 고른 보기의 값)");
        Text("Font", lb.FontSize.ToString(CultureInfo.InvariantCulture), v => { lb.FontSize = (int)Math.Clamp(Num(v) ?? 10, 4, 40); Changed(); }, "글 크기(4 ~ 40)");
    }

    private void NodeProps(EpaMode.State s, string id)
    {
        var net = s.Built!.Net;
        string unit = s.P.Hydro.FlowUnits;
        double qf = HydroOptions.PerLps(unit);
        var n = net.Node(id);
        if (n == null && !s.LooseIds.ContainsKey(id)) { Begin(""); return; }
        P2 at = n != null ? new P2(n.X, n.Y) : s.LooseIds[id];
        HydroEdits.NodeEdit Ed() { if (!s.P.Edits.Nodes.TryGetValue(id, out var e)) s.P.Edits.Nodes[id] = e = new(); return e; }
        var ed = s.P.Edits.Node(id);
        HydroResult.NodeOut? o = null;
        if (s.Res != null && s.Res.Ok) s.Res.Nodes.TryGetValue(id, out o);
        s.LooseRes.TryGetValue(id, out var freeRes);
        bool res = n?.Kind == HydroNodeKind.Reservoir || freeRes != null;
        var src = !res ? null : freeRes ?? s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, at)).FirstOrDefault();
        bool tank = src?.Tank == true;
        void Common(string kind)
        {
            Begin(kind + " " + id);
            Text("*" + kind + " ID", id, v => EpaMode.Send("DHEPARENAME", new() { ["tag"] = _sel, ["to"] = v }), "이름(ID) — 영문 · 숫자 31자 안 · 다른 절점과 겹치면 안 됨");
            Ro("X-Coordinate", F(at.X, "0.000")); Ro("Y-Coordinate", F(at.Y, "0.000"));
            Text("Description", ed?.Description ?? "", v => { Ed().Description = v; Touch(false); });
            Text("Tag", ed?.Tag ?? "", v => { Ed().Tag = v; Touch(false); });
        }
        if (tank)
        {
            var tp = src!.Props;
            void T(string name, string key, string def, string tip = "")
                => Text(name, Get(tp, key, def), v => { if (v.Length == 0) tp.Remove(key); else tp[key] = v; src.Head = src.Level; if (n != null) n.Head = src.Level; Touch(true); }, tip);
            Common("Tank");
            T("*Elevation", "Elev", "0", "탱크 바닥의 표고(m)");
            T("*Initial Level", "InitLevel", "10", "처음 수위(m · 바닥에서)");
            T("*Minimum Level", "MinLevel", "0"); T("*Maximum Level", "MaxLevel", "20");
            T("*Diameter", "Diameter", "50", "지름(m)");
            T("Minimum Volume", "MinVol", ""); T("Volume Curve", "VolCurve", "");
            KeptChoice("Can Overflow", Get(tp, "Overflow", "No"), new[] { "No", "Yes" }, () => tp, "Overflow");
            KeptChoice("Mixing Model", Get(tp, "MixModel", "Mixed"), new[] { "Mixed", "2Comp", "FIFO", "LIFO" }, () => tp, "MixModel");
            Kept("Mixing Fraction", Get(tp, "MixFraction"), () => tp, "MixFraction");
            Kept("Reaction Coeff.", Get(tp, "Kbulk"), () => tp, "Kbulk");
            Kept("Initial Quality", Get(tp, "InitQual"), () => tp, "InitQual");
            Kept("Source Quality", Get(tp, "SrcQual"), () => tp, "SrcQual");
            Ro("Net Inflow", o == null ? "#N/A" : F(-o.Demand, "0.00")); Ro("Elevation", Fo(o?.Head)); Ro("Pressure", o == null ? "#N/A" : F(o.Pressure, "0.00")); Ro("Quality", Qual(s, o?.Quality));
            return;
        }
        if (res)
        {
            Common("Reservoir");
            Text("*Total Head", F(n?.Head ?? src?.Head ?? 0), v => { if (Num(v) is double h && src != null) { src.Head = h; if (n != null) n.Head = h; Touch(true); } }, "수두(m) — 배수지의 수위 표고");
            Kept("Head Pattern", Get(ed?.Extra, "Pattern"), () => Ed().Extra, "Pattern");
            Kept("Initial Quality", Get(ed?.Extra, "InitQual"), () => Ed().Extra, "InitQual");
            Kept("Source Quality", Get(ed?.Extra, "SrcQual"), () => Ed().Extra, "SrcQual");
            Ro("Net Inflow", o == null ? "#N/A" : F(-o.Demand, "0.00")); Ro("Elevation", Fo(o?.Head)); Ro("Pressure", o == null ? "#N/A" : "0.00"); Ro("Quality", Qual(s, o?.Quality));
            return;
        }
        Common("Junction");
        Text("*Elevation", n != null ? F(n.Elev) : F(ed?.Elev ?? 0), v => { Ed().Elev = Num(v); if (n != null && Num(v) is double z) n.Elev = z; Touch(true); },
            "표고(m) — 비우면 종단의 관 높이(신설 노선) 또는 지반고 − 깊이. 값을 넣으면 그 값으로 고정");
        Text("Base Demand", n != null ? F(n.Demand * qf, "0.####") : F((ed?.Demand ?? 0) * qf, "0.####"), v => { double? q = Num(v); Ed().Demand = q / qf; if (n != null && q is double d) n.Demand = d / qf; Touch(true); },
            $"기본 수요({unit}) — 비우면 계량기에서 온 수요. 값을 넣으면 그 값으로 고정");
        Kept("Demand Pattern", Get(ed?.Extra, "Pattern"), () => Ed().Extra, "Pattern", "수요 패턴의 ID(시간 모의에서 씀)");
        Kept("Demand Categories", Get(ed?.Extra, "Categories", "1"), () => Ed().Extra, "Categories");
        Kept("Emitter Coeff.", Get(ed?.Extra, "Emitter"), () => Ed().Extra, "Emitter", "방출 계수 — 압력 1 m 일 때의 유량(누수 · 소화전 · 스프링클러)", rerun: true);
        Kept("Initial Quality", Get(ed?.Extra, "InitQual"), () => Ed().Extra, "InitQual");
        Kept("Source Quality", Get(ed?.Extra, "SrcQual"), () => Ed().Extra, "SrcQual");
        Ro("Actual Demand", Fo(o?.Demand)); Ro("Total Head", Fo(o?.Head)); Ro("Pressure", Fo(o?.Pressure)); Ro("Quality", Qual(s, o?.Quality));
    }

    private void LinkProps(EpaMode.State s, string id)
    {
        var p = s.Built!.Net.Pipes.FirstOrDefault(q => q.Id == id);
        if (p == null) { Begin(""); return; }
        HydroEdits.PipeEdit Pe() { if (!s.P.Edits.Pipes.TryGetValue(id, out var e)) s.P.Edits.Pipes[id] = e = new(); return e; }
        var pe = s.P.Edits.Pipe(id);
        HydroResult.PipeOut? po = null;
        if (s.Res != null && s.Res.Ok) s.Res.Pipes.TryGetValue(id, out po);
        string flow = po == null ? "#N/A" : F(po.Flow, "0.00");
        void Common(string kind)
        {
            Begin(kind + " " + id);
            Text("*" + kind + " ID", id, v => EpaMode.Send("DHEPARENAME", new() { ["tag"] = _sel, ["to"] = v }), "이름(ID) — 영문 · 숫자 31자 안 · 다른 관 · 펌프 · 밸브와 겹치면 안 됨");
            Ro("*Start Node", p.From); Ro("*End Node", p.To);
            Text("Description", pe?.Description ?? (p.Existing || p.Kind.Length > 0 ? "" : p.Label), v => { Pe().Description = v; Touch(false); });
            Text("Tag", pe?.Tag ?? "", v => { Pe().Tag = v; Touch(false); });
        }
        if (p.Kind.Length > 0)
        {
            // 밸브 · 펌프의 속성은 관 자료(RawPipe.Props)에 바로 적는다
            var raw = s.P.RawOf(id);
            void Set(string key, string v) { p.Props[key] = v; Touch(true); }
            if (p.Kind == "Valve")
            {
                Common("Valve");
                Text("*Diameter", F(p.DiaMm), v => { if (Num(v) is double d && d > 0) { p.DiaMm = d; if (raw != null) raw.DiaMm = d; Touch(true); } }, "관경(mm)");
                Choice("*Type", p.Prop("Type").Length > 0 ? p.Prop("Type") : "PRV", new[] { "PRV", "PSV", "PBV", "FCV", "TCV", "GPV" }, v => Set("Type", v));
                Text("*Setting", p.Prop("Setting").Length > 0 ? p.Prop("Setting") : "0", v => Set("Setting", v), "PRV · PSV · PBV = 압력(m) · FCV = 유량 · TCV = 손실 계수 · GPV = 손실 곡선의 ID");
                Text("Loss Coeff.", F(p.Loss), v => { p.Loss = Num(v) ?? 0; Pe().Loss = Num(v); Touch(false); }, "부손실 계수(완전히 열렸을 때)");
                Choice("Fixed Status", p.Prop("Status").Length > 0 ? p.Prop("Status") : "None", new[] { "None", "Open", "Closed" }, v => Set("Status", v));
                Ro("Flow", flow); Ro("Velocity", po == null ? "#N/A" : F(Math.Abs(po.Velocity), "0.00")); Ro("Headloss", po == null ? "#N/A" : F(Math.Abs(po.Headloss), "0.00"));
                Ro("Quality", Qual(s, po?.Quality)); Ro("Status", po == null ? "#N/A" : HydroResult.StatusText(po.Status));
            }
            else
            {
                Common("Pump");
                Choice("Pump Curve", p.Prop("Curve"), new[] { "" }.Concat(s.P.Curves.Where(c => c.Type == "PUMP").Select(c => c.Id)).ToArray(), v => Set("Curve", v));
                Text("Power", p.Prop("Power"), v => Set("Power", v), "동력(kW) — 펌프 곡선이 없을 때. 곡선은 Browser › Curves 에서 만듦");
                Text("Speed", p.Prop("Speed").Length > 0 ? p.Prop("Speed") : "1", v => Set("Speed", v), "상대 속도(1 = 정격)");
                Kept("Pattern", p.Prop("Pattern"), () => p.Props, "Pattern", "속도 패턴의 ID(시간 모의에서 씀)");
                Choice("Initial Status", p.Prop("Status") == "Closed" ? "Closed" : "Open", new[] { "Open", "Closed" }, v => Set("Status", v));
                Kept("Effic. Curve", p.Prop("EffCurve"), () => p.Props, "EffCurve");
                Kept("Energy Price", p.Prop("EnergyPrice"), () => p.Props, "EnergyPrice");
                Kept("Price Pattern", p.Prop("PricePattern"), () => p.Props, "PricePattern");
                Ro("Flow", flow); Ro("Headloss", po == null ? "#N/A" : F(po.Headloss, "0.00"));
                Ro("Quality", Qual(s, po?.Quality)); Ro("Status", po == null ? "#N/A" : HydroResult.StatusText(po.Status));
            }
            return;
        }
        Common("Pipe");
        Text("*Length", F(p.Length), v => { Pe().Length = Num(v); if (Num(v) is double l && l > 0) p.Length = l; Touch(true); }, "길이(m) — 비우면 그린 길이(신설 노선은 종단을 따라 잰 길이)");
        if (p.Existing) Text("*Diameter", F(p.DiaMm), v => { Pe().DiaMm = Num(v); if (Num(v) is double d && d > 0) p.DiaMm = d; Touch(true); }, "관경(mm)");
        else Ro("*Diameter", F(p.DiaMm) + "  (노선의 관)");
        Text("*Roughness", F(p.Rough), v => { Pe().Rough = Num(v); if (Num(v) is double r && r > 0) p.Rough = r; Touch(true); }, "조도 — H-W 는 C · D-W 는 mm · C-M 은 n");
        Text("Loss Coeff.", F(p.Loss), v => { Pe().Loss = Num(v); p.Loss = Num(v) ?? 0; Touch(false); }, "부손실 계수");
        Choice("Initial Status", p.Status, new[] { "Open", "Closed", "CV" }, v => { Pe().Status = v; p.Status = v; Touch(false); });
        Kept("Bulk Coeff.", Get(pe?.Extra, "Kbulk"), () => Pe().Extra, "Kbulk");
        Kept("Wall Coeff.", Get(pe?.Extra, "Kwall"), () => Pe().Extra, "Kwall");
        double vel = po == null ? 0 : Math.Abs(po.Velocity);
        Ro("Flow", flow); Ro("Velocity", po == null ? "#N/A" : F(vel, "0.00"));
        Ro("Unit Headloss", po == null ? "#N/A" : F(p.Length > 0 ? Math.Abs(po.Headloss) / p.Length * 1000 : 0, "0.00"));
        // 마찰 계수 · 반응률 · 상태는 엔진이 낸 값 그대로
        Ro("Friction Factor", po == null ? "#N/A" : F(po.Friction, "0.000"));
        Ro("Reaction Rate", po == null ? "#N/A" : F(po.Reaction, "0.00")); Ro("Quality", Qual(s, po?.Quality));
        Ro("Status", po == null ? "#N/A" : HydroResult.StatusText(po.Status));
    }

    /// <summary>수질 값 — 수질을 안 풀면(Quality 옵션의 Parameter 가 None) #N/A.</summary>
    private static string Qual(EpaMode.State s, double? v) => v is double d && s.Res?.Out is { QualityKind: > 0 } ? F(d, "0.00") : "#N/A";

    internal static readonly string[] OptionPages = { "Hydraulics", "Quality", "Reactions", "Times", "Energy" };

    private void OptionProps(EpaMode.State s, string page)
    {
        var h = s.P.Hydro;
        void T() => Touch(false);
        void K(string name, string key, string def, string tip = "") => Kept(name, h.Ex(key, def), () => h.Extra, key, tip);
        void KC(string name, string key, string def, params string[] items) => KeptChoice(name, h.Ex(key, def), items, () => h.Extra, key);
        switch (page)
        {
            case "Quality":
                Begin("Quality Options");
                KC("Parameter", "Q:Parameter", "None", "None", "Chemical", "Trace", "Age");
                KC("Mass Units", "Q:MassUnits", "mg/L", "mg/L", "ug/L");
                K("Relative Diffusivity", "Q:Diffusivity", "1"); K("Trace Node", "Q:TraceNode", ""); K("Quality Tolerance", "Q:Tolerance", "0.01");
                return;
            case "Reactions":
                Begin("Reactions Options");
                K("Bulk Reaction Order", "R:BulkOrder", "1"); KC("Wall Reaction Order", "R:WallOrder", "First", "First", "Zero");
                K("Global Bulk Coeff.", "R:GlobalBulk", "0"); K("Global Wall Coeff.", "R:GlobalWall", "0");
                K("Limiting Concentration", "R:Limit", "0"); K("Wall Coeff. Correlation", "R:Correlation", "0");
                return;
            case "Times":
                Begin("Times Options");
                K("Total Duration", "T:Duration", "0", "0 = 정상 상태 한 번"); K("Hydraulic Time Step", "T:HydStep", "1:00"); K("Quality Time Step", "T:QualStep", "0:05");
                K("Pattern Time Step", "T:PatStep", "1:00"); K("Pattern Start Time", "T:PatStart", "0:00"); K("Reporting Time Step", "T:RptStep", "1:00");
                K("Report Start Time", "T:RptStart", "0:00"); K("Clock Start Time", "T:ClockStart", "12 am");
                KC("Statistic", "T:Statistic", "None", "None", "Average", "Minimum", "Maximum", "Range");
                return;
            case "Energy":
                Begin("Energy Options");
                K("Pump Efficiency (%)", "E:Efficiency", "75"); K("Energy Price/kwh", "E:Price", "0"); K("Price Pattern", "E:PricePattern", ""); K("Demand Charge", "E:DemandCharge", "0");
                return;
        }
        Begin("Hydraulics Options");
        Choice("Flow Units", h.FlowUnits, HydroOptions.Units, v => { h.FlowUnits = v; T(); Fill(_sel); });
        Choice("Headloss Formula", h.Headloss, new[] { "H-W", "D-W", "C-M" }, v => { h.Headloss = v; T(); });
        Text("Specific Gravity", F(h.SpecificGravity, "0.###"), v => { h.SpecificGravity = Num(v) ?? 1; T(); });
        Text("Relative Viscosity", F(h.Viscosity, "0.###"), v => { h.Viscosity = Num(v) ?? 1; T(); });
        Text("Maximum Trials", h.Trials.ToString(CultureInfo.InvariantCulture), v => { h.Trials = (int)Math.Clamp(Num(v) ?? 40, 1, 10000); T(); });
        Text("Accuracy", F(h.Accuracy, "0.#######"), v => { h.Accuracy = Math.Clamp(Num(v) ?? 0.001, 1e-8, 0.1); T(); });
        Choice("If Unbalanced", h.Unbalanced, new[] { "Stop", "Continue" }, v => { h.Unbalanced = v; T(); });
        K("Default Pattern", "Default Pattern", "1", "수요 패턴이 없는 절점이 쓰는 패턴(시간 모의에서)");
        Text("Demand Multiplier", F(h.DemandMultiplier, "0.###"), v => { h.DemandMultiplier = Math.Max(0, Num(v) ?? 1); T(); });
        K("Emitter Exponent", "Emitter Exponent", "0.5", "방출 유량 = 계수 × 압력^지수");
        KC("Status Report", "Status Report", "No", "No", "Yes", "Full");
        Text("Max. Head Error", F(h.HeadError, "0.#####"), v => { h.HeadError = Math.Max(0, Num(v) ?? 0); T(); });
        Text("Max. Flow Change", F(h.FlowChange, "0.#####"), v => { h.FlowChange = Math.Max(0, Num(v) ?? 0); T(); });
        Choice("Demand Model", h.DemandModel, new[] { "DDA", "PDA" }, v => { h.DemandModel = v; T(); });
        Text("Minimum Pressure", F(h.MinPressure, "0.###"), v => { h.MinPressure = Num(v) ?? 0; T(); });
        Text("Required Pressure", F(h.RequiredPressure, "0.###"), v => { h.RequiredPressure = Num(v) ?? 0.1; T(); });
        Text("Pressure Exponent", F(h.PressureExponent, "0.###"), v => { h.PressureExponent = Num(v) ?? 0.5; T(); });
        K("CHECKFREQ", "CHECKFREQ", "2", "상태를 몇 번의 계산마다 살필지"); K("MAXCHECK", "MAXCHECK", "10", "몇 번째 계산까지 상태를 살필지"); K("DAMPLIMIT", "DAMPLIMIT", "0", "이 정확도에 이르면 계산을 누그러뜨림");
    }
}
