using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] EPANET 의 Report 메뉴 — Table · Graph · Energy · Full Report, View › Query.
/// 값은 엔진의 이진 결과(EpaOutFile)에서 읽는다 — EPANET 화면 프로그램과 같은 원천.
/// 이름 · 차례는 EPANET 의 Table Selection · Graph Selection 창을 따랐다.
/// </summary>
internal static class EpaReports
{
    internal static readonly string[] NodeCols = { "Elevation", "Base Demand", "Initial Quality", "Demand", "Head", "Pressure", "Quality" };
    internal static readonly string[] LinkCols = { "Length", "Diameter", "Roughness", "Bulk Coeff.", "Wall Coeff.", "Flow", "Velocity", "Unit Headloss", "Friction Factor", "Reaction Rate", "Quality", "Status" };
    internal static readonly string[] NodeSeries = { "Demand", "Head", "Pressure", "Quality" };
    internal static readonly string[] LinkSeries = { "Flow", "Velocity", "Unit Headloss", "Friction Factor", "Reaction Rate", "Quality", "Status" };

    private static double Num(string s) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    /// <summary>그 보고 시각의 절점 값(없으면 null).</summary>
    internal static double? NodeAt(EpaMode.State s, HydroNode n, string col, int period)
    {
        var o = s.Res != null && s.Res.Ok ? s.Res.Out : null;
        int i = o?.NodeIndex(n.Id) ?? -1;
        return col switch
        {
            "Elevation" => n.Kind == HydroNodeKind.Reservoir ? n.Head : n.Elev,
            "Base Demand" => n.Kind == HydroNodeKind.Junction ? n.Demand * HydroOptions.PerLps(s.P.Hydro.FlowUnits) : 0,
            "Initial Quality" => Num(n.Props.TryGetValue("InitQual", out var q) ? q : ""),
            "Demand" => i < 0 ? null : o!.Node(period, EpaOutFile.NDemand, i),
            "Head" => i < 0 ? null : o!.Node(period, EpaOutFile.NHead, i),
            "Pressure" => i < 0 ? null : o!.Node(period, EpaOutFile.NPressure, i),
            "Quality" => i < 0 ? null : o!.Node(period, EpaOutFile.NQuality, i),
            _ => null,
        };
    }

    /// <summary>그 보고 시각의 선 값(없으면 null). Status 는 엔진의 상태 값(글로는 HydroResult.StatusText).</summary>
    internal static double? LinkAt(EpaMode.State s, HydroPipe p, string col, int period)
    {
        var o = s.Res != null && s.Res.Ok ? s.Res.Out : null;
        int i = o?.LinkIndex(p.Id) ?? -1;
        return col switch
        {
            "Length" => p.Kind.Length > 0 ? null : p.Length,
            "Diameter" => p.Kind == "Pump" ? null : p.DiaMm,
            // ★[중간 점검 1209] 일괄 조도(RoughAll)가 관별로 넣은 조도(RoughFixed)까지 덮어 보였다 — 해석(HydroNet.ToInp)과 같게 넣은 조도는 지킨다
            "Roughness" => p.Kind.Length > 0 ? null : (s.P.Hydro.RoughAll > 0 && !p.RoughFixed ? s.P.Hydro.RoughAll : p.Rough),
            "Bulk Coeff." => p.Kind.Length > 0 ? null : Num(p.Prop("Kbulk")),
            "Wall Coeff." => p.Kind.Length > 0 ? null : Num(p.Prop("Kwall")),
            "Flow" => i < 0 ? null : o!.Link(period, EpaOutFile.LFlow, i),
            "Velocity" => i < 0 ? null : o!.Link(period, EpaOutFile.LVelocity, i),
            "Unit Headloss" => i < 0 ? null : o!.Link(period, EpaOutFile.LHeadloss, i),
            "Friction Factor" => i < 0 ? null : o!.Link(period, EpaOutFile.LFriction, i),
            "Reaction Rate" => i < 0 ? null : o!.Link(period, EpaOutFile.LReaction, i),
            "Quality" => i < 0 ? null : o!.Link(period, EpaOutFile.LQuality, i),
            "Status" => i < 0 ? null : o!.Link(period, EpaOutFile.LStatus, i),
            _ => null,
        };
    }

    private static string Fmt(double? v, string col) => v is not double d ? "" : col == "Status" ? HydroResult.StatusText((int)Math.Round(d)) : d.ToString(col is "Friction Factor" ? "0.000" : "0.00", CultureInfo.InvariantCulture);

    internal static string Unit(EpaMode.State s, string col) => col switch
    {
        "Elevation" or "Head" or "Pressure" or "Length" => "m", "Base Demand" or "Demand" or "Flow" => s.P.Hydro.FlowUnits,
        "Diameter" => "mm", "Velocity" => "m/s", "Unit Headloss" => "m/km", _ => "",
    };

    private static string Clock(EpaMode.State s, int period) => s.Res?.Out is { } o ? EpaOutFile.Clock(o.TimeOf(period)) + " Hrs" : "";

    private static bool Ready(EpaMode.State? s, bool needRun = true)
    {
        if (s?.Built == null) { MessageBox.Show("관망 없음 — EPANET 모드에서 관망을 만든 뒤에", "EPANET"); return false; }      // 말없이 돌아가지 않는다
        PipeLog.Line($"[EPANET] 보고서 — 결과 {(s.Res == null ? "없음" : s.Res.Ok ? "있음" : "실패")} · 이진 {(s.Res?.Out == null ? "없음" : s.Res.Out.Periods + "개 시각")}");
        if (needRun && (s.Res == null || !s.Res.Ok || s.Res.Out == null))
        {
            MessageBox.Show("해석 결과 없음 → 먼저 Run(번개 단추)", "EPANET");      // 명령줄 한 줄로는 «눌러도 아무 일 없음»으로 보였다
            return false;
        }
        return true;
    }

    private static readonly Brush Back = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));

    private static Window Dialog(string title, double width, UIElement body, out Button ok)
    {
        var w = new Window { Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Back };
        var okB = new Button { Content = "OK", Width = 76, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, IsCancel = true };
        okB.Click += (_, _) => w.DialogResult = true;
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(body);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { okB, cancel } });
        w.Content = root; ok = okB;
        return w;
    }

    private static UIElement Row(string name, UIElement v, double label = 110)
    {
        var p = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var t = new TextBlock { Text = name, Width = label, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink };
        DockPanel.SetDock(t, Dock.Left); p.Children.Add(t); p.Children.Add(v);
        return p;
    }

    /// <summary>
    /// 보고서 표 — 칸을 «자리 번호»로 묶는다.
    /// ★[JACK 1203 «리포트 기능은 하나도 구현이 안 됐어»] 칸을 저절로 만들게 두면 칸 제목이 값 찾는 길로 쓰이는데, 제목에 «/» · «.» · 줄바꿈(«m/s» · «L/s» · «Coeff.» · 단위 줄)이 들면
    ///   길이 깨져 값이 빈 칸으로 나왔다(표 · 에너지 보고서 모두).
    /// </summary>
    private static DataGrid TableGrid(DataTable dt)
    {
        var grid = new DataGrid
        {
            ItemsSource = dt.DefaultView, IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, Foreground = EpaBrowser.Ink, Background = Brushes.White,
            GridLinesVisibility = DataGridGridLinesVisibility.All, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
            HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)), VerticalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)), BorderThickness = new Thickness(0),
        };
        for (int i = 0; i < dt.Columns.Count; i++)
        {
            var col = new DataGridTextColumn { Header = dt.Columns[i].ColumnName, Binding = new System.Windows.Data.Binding("[" + i.ToString(CultureInfo.InvariantCulture) + "]"), MinWidth = 70 };
            if (i > 0) col.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right), new Setter(FrameworkElement.MarginProperty, new Thickness(6, 1, 6, 1)) } };
            grid.Columns.Add(col);
        }
        return grid;
    }

    private static ComboBox Combo(IEnumerable<string> items, string? pick = null)
    {
        var c = new ComboBox { Height = 24 };
        foreach (string i in items) c.Items.Add(i);
        c.SelectedItem = pick; if (c.SelectedIndex < 0 && c.Items.Count > 0) c.SelectedIndex = 0;
        return c;
    }

    private static List<string> Times(EpaMode.State s)
    {
        var l = new List<string>();
        if (s.Res?.Out is { } o) for (int i = 0; i < o.Periods; i++) l.Add(EpaOutFile.Clock(o.TimeOf(i)) + " Hrs");
        return l;
    }

    // ───────────────────────────────────────────────────────── Table
    internal static void Table()
    {
        var s = EpaMode.Current;
        if (!Ready(s)) return;
        var o = s!.Res!.Out!;
        var type = Combo(new[] { "Network Nodes at", "Network Links at", "Time series for node", "Time series for link" });
        var time = Combo(Times(s), Clock(s, s.Res.Period));
        var who = new TextBox { Height = 24, Foreground = EpaBrowser.Ink, Text = "" };
        var colsBox = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var checks = new List<CheckBox>();
        void Cols()
        {
            colsBox.Children.Clear(); checks.Clear();
            string[] cols = type.SelectedIndex switch { 0 => NodeCols, 1 => LinkCols, 2 => NodeSeries, _ => LinkSeries };
            foreach (string c in cols)
            {
                bool on = !(c is "Initial Quality" or "Quality" or "Bulk Coeff." or "Wall Coeff." or "Reaction Rate") || o.QualityKind > 0;
                var cb = new CheckBox { Content = c, IsChecked = on, Margin = new Thickness(0, 2, 12, 2), Foreground = EpaBrowser.Ink };
                checks.Add(cb); colsBox.Children.Add(cb);
            }
            time.IsEnabled = type.SelectedIndex < 2; who.IsEnabled = type.SelectedIndex >= 2;
        }
        type.SelectionChanged += (_, _) => Cols();
        Cols();
        // 고른 객체가 있으면 그 이름을 미리 넣는다
        string sel = EpaProps.Selected;
        if (sel.StartsWith("N:", StringComparison.Ordinal) || sel.StartsWith("L:", StringComparison.Ordinal)) who.Text = sel[2..];
        var body = new StackPanel();
        body.Children.Add(Row("Type", type)); body.Children.Add(Row("Time", time)); body.Children.Add(Row("Node / Link ID", who));
        body.Children.Add(new TextBlock { Text = "Columns", Foreground = EpaBrowser.Ink, Margin = new Thickness(0, 6, 0, 0) });
        body.Children.Add(colsBox);
        var w = Dialog("Table Selection", 430, body, out _);
        if (EpaStyle.ShowModal(w) != true) return;
        var cols2 = checks.Where(c => c.IsChecked == true).Select(c => (string)c.Content).ToList();
        if (cols2.Count == 0) return;
        var dt = new DataTable();
        string title;
        int period = Math.Max(0, time.SelectedIndex);
        string U(string c) => Unit(s, c).Length > 0 ? c + "\n" + Unit(s, c) : c;
        if (type.SelectedIndex == 0)
        {
            title = "Network Table - Nodes at " + Clock(s, period);
            dt.Columns.Add("Node ID");
            foreach (string c in cols2) dt.Columns.Add(U(c));
            foreach (var n in s.Built!.Net.Nodes)
                dt.Rows.Add(new object[] { (n.Tank ? "Tank " : n.Kind == HydroNodeKind.Reservoir ? "Resvr " : "Junc ") + n.Id }.Concat(cols2.Select(c => (object)Fmt(NodeAt(s, n, c, period), c))).ToArray());
        }
        else if (type.SelectedIndex == 1)
        {
            title = "Network Table - Links at " + Clock(s, period);
            dt.Columns.Add("Link ID");
            foreach (string c in cols2) dt.Columns.Add(U(c));
            foreach (var p in s.Built!.Net.Pipes)
                dt.Rows.Add(new object[] { (p.Kind == "Pump" ? "Pump " : p.Kind == "Valve" ? "Valve " : "Pipe ") + p.Id }.Concat(cols2.Select(c => (object)Fmt(LinkAt(s, p, c, period), c))).ToArray());
        }
        else
        {
            bool node = type.SelectedIndex == 2;
            string id = who.Text.Trim();
            var n = node ? s.Built!.Net.Node(id) : null;
            var p = node ? null : s.Built!.Net.Pipes.FirstOrDefault(q => q.Id == id);
            if (n == null && p == null) { MessageBox.Show((node ? "절점" : "관") + $" «{id}» 없음", "EPANET"); return; }
            title = $"Time Series Table - {(node ? "Node" : "Link")} {id}";
            dt.Columns.Add("Time\nHours");
            foreach (string c in cols2) dt.Columns.Add(U(c));
            for (int t = 0; t < o.Periods; t++)
                dt.Rows.Add(new object[] { EpaOutFile.Clock(o.TimeOf(t)) }.Concat(cols2.Select(c => (object)Fmt(node ? NodeAt(s, n!, c, t) : LinkAt(s, p!, c, t), c))).ToArray());
        }
        var grid = TableGrid(dt);
        var win = new Window { Title = title, Width = 640, Height = 480, ShowInTaskbar = false, FontSize = 12, Content = grid, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        EpaStyle.ShowModeless(win);
    }

    // ───────────────────────────────────────────────────────── Graph
    internal static void Graph()
    {
        var s = EpaMode.Current;
        if (!Ready(s)) return;
        var o = s!.Res!.Out!;
        var type = Combo(new[] { "Time Series", "Profile Plot", "Frequency Plot", "System Flow", "Contour Plot" });
        var obj = Combo(new[] { "Nodes", "Links" });
        var param = Combo(NodeSeries, "Pressure");
        var time = Combo(Times(s), Clock(s, s.Res.Period));
        var items = new TextBox { Height = 70, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Foreground = EpaBrowser.Ink };
        string sel = EpaProps.Selected;
        if (sel.StartsWith("L:", StringComparison.Ordinal)) obj.SelectedIndex = 1;
        if (sel.Length > 2 && (sel.StartsWith("N:", StringComparison.Ordinal) || sel.StartsWith("L:", StringComparison.Ordinal))) items.Text = sel[2..];
        void Sync()
        {
            bool node = obj.SelectedIndex == 0 || type.SelectedIndex is 1 or 4;
            if (type.SelectedIndex == 1) obj.SelectedIndex = 0;
            var want = type.SelectedIndex == 0 ? (node ? NodeSeries : LinkSeries.Where(c => c != "Status").ToArray()) : node ? NodeCols : LinkCols.Where(c => c != "Status").ToArray();
            string keep = param.SelectedItem as string ?? "";
            param.Items.Clear(); foreach (string c in want) param.Items.Add(c);
            param.SelectedItem = keep; if (param.SelectedIndex < 0) param.SelectedIndex = Math.Min(param.Items.Count - 1, node ? 2 : 0);
            if (type.SelectedIndex == 4) obj.SelectedIndex = 0;
            obj.IsEnabled = type.SelectedIndex is 0 or 2; param.IsEnabled = type.SelectedIndex != 3;
            time.IsEnabled = type.SelectedIndex is 1 or 2 or 4; items.IsEnabled = type.SelectedIndex is 0 or 1;
        }
        type.SelectionChanged += (_, _) => Sync(); obj.SelectionChanged += (_, _) => Sync();
        Sync();
        var body = new StackPanel();
        body.Children.Add(Row("Graph Type", type)); body.Children.Add(Row("Object Type", obj)); body.Children.Add(Row("Parameter", param)); body.Children.Add(Row("Time Period", time));
        body.Children.Add(new TextBlock { Text = "Items to Graph — 이름(ID)을 줄마다 하나(Profile Plot 은 절점을 지나는 차례대로)", Foreground = EpaBrowser.Ink, Margin = new Thickness(0, 6, 0, 2), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(items);
        var w = Dialog("Graph Selection", 430, body, out _);
        if (EpaStyle.ShowModal(w) != true) return;
        bool nodes = obj.SelectedIndex == 0;
        string col = param.SelectedItem as string ?? "";
        int period = Math.Max(0, time.SelectedIndex);
        var ids = items.Text.Replace("\r", "").Split(new[] { '\n', ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (type.SelectedIndex == 4) { EpaExtras.Contour(s, col, period); return; }
        var chart = new EpaChart();
        string unit = Unit(s, col);
        string yTitle = col + (unit.Length > 0 ? " (" + unit + ")" : "");
        switch (type.SelectedIndex)
        {
            case 0:
                if (ids.Count == 0) { MessageBox.Show("그릴 객체의 이름(ID)을 넣을 것", "EPANET"); return; }
                foreach (string id in ids)
                {
                    var n = nodes ? s.Built!.Net.Node(id) : null;
                    var p = nodes ? null : s.Built!.Net.Pipes.FirstOrDefault(q => q.Id == id);
                    if (n == null && p == null) continue;
                    var pts = new List<Point>();
                    for (int t = 0; t < o.Periods; t++) if ((nodes ? NodeAt(s, n!, col, t) : LinkAt(s, p!, col, t)) is double v) pts.Add(new Point(o.TimeOf(t) / 3600.0, v));
                    chart.Series.Add(((nodes ? "Node " : "Link ") + id, pts, false));
                }
                chart.Title = col + " for " + (nodes ? "Nodes" : "Links"); chart.XTitle = "Time (hours)"; chart.YTitle = yTitle;
                break;
            case 1:
            {
                if (ids.Count < 2) { MessageBox.Show("Profile Plot — 절점 이름을 지나는 차례대로 2개 이상", "EPANET"); return; }
                var pts = new List<Point>();
                double dist = 0; HydroNode? prev = null;
                foreach (string id in ids)
                {
                    var n = s.Built!.Net.Node(id);
                    if (n == null) continue;
                    if (prev != null)
                    {
                        // 두 절점을 잇는 관이 있으면 그 길이, 없으면 곧은 거리
                        var link = s.Built.Net.Pipes.FirstOrDefault(q => (q.From == prev.Id && q.To == n.Id) || (q.To == prev.Id && q.From == n.Id));
                        dist += link != null && link.Kind.Length == 0 ? link.Length : Math.Sqrt((n.X - prev.X) * (n.X - prev.X) + (n.Y - prev.Y) * (n.Y - prev.Y));
                    }
                    if (NodeAt(s, n, col, period) is double v) pts.Add(new Point(dist, v));
                    prev = n;
                }
                chart.Series.Add((col, pts, true));
                chart.Title = "Profile of " + col + " at " + Clock(s, period); chart.XTitle = "Distance (m)"; chart.YTitle = yTitle;
                break;
            }
            case 2:
            {
                var vals = new List<double>();
                if (nodes) foreach (var n in s.Built!.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction)) { if (NodeAt(s, n, col, period) is double v) vals.Add(v); }
                else foreach (var p in s.Built!.Net.Pipes) { if (LinkAt(s, p, col, period) is double v) vals.Add(Math.Abs(v)); }
                vals.Sort();
                var pts = new List<Point>();
                for (int i = 0; i < vals.Count; i++) pts.Add(new Point(vals[i], 100.0 * (i + 1) / vals.Count));
                chart.Series.Add((col, pts, false));
                chart.Title = "Distribution of " + col + " at " + Clock(s, period); chart.XTitle = yTitle; chart.YTitle = "Percent Less Than";
                break;
            }
            default:
            {
                // System Flow: 만든 물(배수지 · 탱크에서 나온 양) · 쓴 물(절점의 수요)
                var made = new List<Point>(); var used = new List<Point>();
                for (int t = 0; t < o.Periods; t++)
                {
                    double prod = 0, cons = 0;
                    foreach (var n in s.Built!.Net.Nodes)
                    {
                        int i = o.NodeIndex(n.Id);
                        if (i < 0) continue;
                        double d = o.Node(t, EpaOutFile.NDemand, i);
                        if (n.Kind == HydroNodeKind.Junction) { if (d > 0) cons += d; else prod -= d; }
                        else if (!n.Tank) prod -= d;
                    }
                    made.Add(new Point(o.TimeOf(t) / 3600.0, prod)); used.Add(new Point(o.TimeOf(t) / 3600.0, cons));
                }
                chart.Series.Add(("Produced", made, false)); chart.Series.Add(("Consumed", used, false));
                chart.Title = "System Flow Balance"; chart.XTitle = "Time (hours)"; chart.YTitle = "Flow (" + s.P.Hydro.FlowUnits + ")";
                break;
            }
        }
        if (chart.Series.All(q => q.Points.Count == 0)) { MessageBox.Show("그릴 값 없음(이름 · 값 종류를 확인할 것)", "EPANET"); return; }
        var win = new Window { Title = chart.Title, Width = 640, Height = 440, ShowInTaskbar = false, FontSize = 12, Content = chart, Background = Brushes.White, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        EpaStyle.ShowModeless(win);
    }

    // ───────────────────────────────────────────────────────── Energy
    internal static void Energy()
    {
        var s = EpaMode.Current;
        if (!Ready(s)) return;
        var o = s!.Res!.Out!;
        var dt = new DataTable();
        foreach (string c in new[] { "Pump", "Percent\nUtilization", "Average\nEfficiency", "Kw-hr\n/m3", "Average\nKw", "Peak\nKw", "Cost\n/day" }) dt.Columns.Add(c);
        double total = 0;
        foreach (var e in o.Energy)
        {
            string id = e.Link >= 1 && e.Link <= o.LinkCount ? o.LinkIds[e.Link - 1] : e.Link.ToString(CultureInfo.InvariantCulture);
            dt.Rows.Add(id, e.Utilization.ToString("0.00", CultureInfo.InvariantCulture), e.Efficiency.ToString("0.00", CultureInfo.InvariantCulture), e.KwhPerFlow.ToString("0.00", CultureInfo.InvariantCulture),
                e.AvgKw.ToString("0.00", CultureInfo.InvariantCulture), e.PeakKw.ToString("0.00", CultureInfo.InvariantCulture), e.CostPerDay.ToString("0.00", CultureInfo.InvariantCulture));
            total += e.CostPerDay;
        }
        dt.Rows.Add("Total Cost", "", "", "", "", "", total.ToString("0.00", CultureInfo.InvariantCulture));
        dt.Rows.Add("Demand Charge", "", "", "", "", "", o.DemandCharge.ToString("0.00", CultureInfo.InvariantCulture));
        var grid = TableGrid(dt);
        var win = new Window { Title = "Energy Report", Width = 620, Height = 300, ShowInTaskbar = false, FontSize = 12, Content = grid, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        EpaStyle.ShowModeless(win);
    }

    // ───────────────────────────────────────────────────────── Full Report
    /// <summary>모든 보고 시각의 절점 · 선 결과를 글 파일로(EPANET 의 Report › Full).</summary>
    internal static string FullText(EpaMode.State s)
    {
        var o = s.Res!.Out!;
        var sb = new StringBuilder();
        string line = new string('*', 70);
        sb.AppendLine("  " + line).AppendLine("  *                           E P A N E T                              *").AppendLine("  *                   Hydraulic and Water Quality                      *")
          .AppendLine("  *                   Analysis for Pipe Networks                       *").AppendLine("  *                 (DH 관로 — EPANET 2.2 엔진의 결과)                 *").AppendLine("  " + line).AppendLine();
        var net = s.Built!.Net;
        sb.AppendLine($"  Number of Junctions................ {net.Nodes.Count(n => n.Kind == HydroNodeKind.Junction)}");
        sb.AppendLine($"  Number of Reservoirs............... {net.Nodes.Count(n => n.Kind == HydroNodeKind.Reservoir && !n.Tank)}");
        sb.AppendLine($"  Number of Tanks ................... {net.Nodes.Count(n => n.Tank)}");
        sb.AppendLine($"  Number of Pipes ................... {net.Pipes.Count(p => p.Kind.Length == 0)}");
        sb.AppendLine($"  Number of Pumps ................... {net.Pipes.Count(p => p.Kind == "Pump")}");
        sb.AppendLine($"  Number of Valves .................. {net.Pipes.Count(p => p.Kind == "Valve")}");
        sb.AppendLine($"  Headloss Formula .................. {s.P.Hydro.Headloss}").AppendLine($"  Flow Units ........................ {s.P.Hydro.FlowUnits}").AppendLine();
        for (int t = 0; t < o.Periods; t++)
        {
            sb.AppendLine($"  Node Results at {EpaOutFile.Clock(o.TimeOf(t))} Hrs:").AppendLine("  " + new string('-', 62));
            sb.AppendLine("  Node                Demand      Head  Pressure   Quality").AppendLine("  " + new string('-', 62));
            foreach (var n in net.Nodes)
                sb.AppendLine($"  {n.Id,-16}{NodeAt(s, n, "Demand", t) ?? 0,10:0.00}{NodeAt(s, n, "Head", t) ?? 0,10:0.00}{NodeAt(s, n, "Pressure", t) ?? 0,10:0.00}{NodeAt(s, n, "Quality", t) ?? 0,10:0.00}{(n.Tank ? "  Tank" : n.Kind == HydroNodeKind.Reservoir ? "  Reservoir" : "")}");
            sb.AppendLine().AppendLine($"  Link Results at {EpaOutFile.Clock(o.TimeOf(t))} Hrs:").AppendLine("  " + new string('-', 62));
            sb.AppendLine("  Link                  Flow  Velocity  Headloss    Status").AppendLine("  " + new string('-', 62));
            foreach (var p in net.Pipes)
                sb.AppendLine($"  {p.Id,-16}{LinkAt(s, p, "Flow", t) ?? 0,10:0.00}{LinkAt(s, p, "Velocity", t) ?? 0,10:0.00}{LinkAt(s, p, "Unit Headloss", t) ?? 0,10:0.00}{HydroResult.StatusText((int)Math.Round(LinkAt(s, p, "Status", t) ?? 3)),10}{(p.Kind.Length > 0 ? "  " + p.Kind : "")}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    internal static void Full()
    {
        var s = EpaMode.Current;
        if (!Ready(s)) return;
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Full Report", Filter = "Report files (*.rpt)|*.rpt|Text files (*.txt)|*.txt", FileName = "report.rpt" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, FullText(s!), new UTF8Encoding(false));
        EpaTextWindow.View("Full Report — " + System.IO.Path.GetFileName(d.FileName), File.ReadAllText(d.FileName));
    }

    // ───────────────────────────────────────────────────────── Query
    /// <summary>EPANET 의 View › Query — 조건에 맞는 절점 · 선을 찾아 모형에서 고른다.</summary>
    internal static void Query()
    {
        var s = EpaMode.Current;
        if (!Ready(s, needRun: false)) return;
        var what = Combo(new[] { "Find Nodes with", "Find Links with" });
        var param = Combo(NodeCols, "Pressure");
        var rel = Combo(new[] { "Below", "Equal To", "Above" });
        var val = new TextBox { Height = 24, Foreground = EpaBrowser.Ink };
        what.SelectionChanged += (_, _) => { param.Items.Clear(); foreach (string c in what.SelectedIndex == 0 ? NodeCols : LinkCols.Where(c => c != "Status").ToArray()) param.Items.Add(c); param.SelectedIndex = what.SelectedIndex == 0 ? 5 : 5; };
        var body = new StackPanel();
        body.Children.Add(what); body.Children.Add(new Border { Height = 4 }); body.Children.Add(param); body.Children.Add(new Border { Height = 4 }); body.Children.Add(rel); body.Children.Add(new Border { Height = 4 }); body.Children.Add(val);
        var w = Dialog("Query", 260, body, out _);
        if (EpaStyle.ShowModal(w) != true) return;
        if (!double.TryParse(val.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) return;
        bool nodes = what.SelectedIndex == 0;
        string col = param.SelectedItem as string ?? "";
        int period = s!.Res?.Period ?? 0;
        bool Hit(double? v) => v is double d && (rel.SelectedIndex == 0 ? d < x : rel.SelectedIndex == 2 ? d > x : Math.Abs(d - x) < 1e-6 * Math.Max(1, Math.Abs(x)));
        var tags = new List<string>();
        if (nodes) foreach (var n in s.Built!.Net.Nodes) { if (Hit(NodeAt(s, n, col, period))) tags.Add("N:" + n.Id); }
        else foreach (var p in s.Built!.Net.Pipes) { var v = LinkAt(s, p, col, period); if (Hit(col == "Flow" && v is double f ? Math.Abs(f) : v)) tags.Add("L:" + p.Id); }
        EpaMode.PickMany(tags);
        EpaMode.Send("DHEPASOON", new() { ["what"] = $"Query — {tags.Count} items found ({col} {rel.SelectedItem} {x.ToString(CultureInfo.InvariantCulture)}) · 모형에서 골라 둠" });
    }
}

/// <summary>선 그림 하나(시간 그래프 · 종단 · 분포) — 눈금 · 축 이름 · 범례. EPANET 의 그래프 창을 본뜬 것.</summary>
internal sealed class EpaChart : Canvas
{
    internal readonly List<(string Name, List<Point> Points, bool Fill)> Series = new();
    internal string Title = "", XTitle = "", YTitle = "";
    private static readonly Color[] Colors = { Color.FromRgb(255, 0, 0), Color.FromRgb(0, 0, 255), Color.FromRgb(0, 140, 0), Color.FromRgb(200, 0, 200), Color.FromRgb(0, 160, 160), Color.FromRgb(200, 120, 0) };

    internal EpaChart() { Background = Brushes.White; ClipToBounds = true; SizeChanged += (_, _) => Draw(); Loaded += (_, _) => Draw(); }

    private static double Nice(double range)
    {
        if (range <= 0) return 1;
        double e = Math.Pow(10, Math.Floor(Math.Log10(range / 5))), f = range / 5 / e;
        return (f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10) * e;
    }

    private void Draw()
    {
        Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        var all = Series.SelectMany(q => q.Points).ToList();
        if (w < 80 || h < 80 || all.Count == 0) return;
        double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = Math.Min(0, all.Min(p => p.Y)), y1 = all.Max(p => p.Y);
        if (all.Min(p => p.Y) > 0 && all.Min(p => p.Y) > (y1 - all.Min(p => p.Y)) * 3) y0 = all.Min(p => p.Y);      // 값이 0 에서 멀리 떨어져 있으면 0 부터 그리지 않는다
        if (x1 <= x0) x1 = x0 + 1; if (y1 <= y0) y1 = y0 + 1;
        double xs = Nice(x1 - x0), ys = Nice(y1 - y0);
        x0 = Math.Floor(x0 / xs) * xs; x1 = Math.Ceiling(x1 / xs) * xs; y0 = Math.Floor(y0 / ys) * ys; y1 = Math.Ceiling(y1 / ys) * ys;
        const double L = 64, R = 20, T = 34, B = 46;
        double W = w - L - R, H = h - T - B;
        Point P(double x, double y) => new(L + (x - x0) / (x1 - x0) * W, T + H - (y - y0) / (y1 - y0) * H);
        var ink = EpaBrowser.Ink; var gray = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
        void Text(string t, double left, double top, double size = 11, bool bold = false, Brush? br = null)
        {
            var tb = new TextBlock { Text = t, FontSize = size, Foreground = br ?? ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            SetLeft(tb, left); SetTop(tb, top); Children.Add(tb);
        }
        for (double x = x0; x <= x1 + xs * 1e-6; x += xs)
        {
            Children.Add(new Line { X1 = P(x, y0).X, X2 = P(x, y0).X, Y1 = T, Y2 = T + H, Stroke = gray, StrokeThickness = 1 });
            Text(x.ToString("0.###", CultureInfo.InvariantCulture), P(x, y0).X - 10, T + H + 4, 10.5);
        }
        for (double y = y0; y <= y1 + ys * 1e-6; y += ys)
        {
            Children.Add(new Line { X1 = L, X2 = L + W, Y1 = P(x0, y).Y, Y2 = P(x0, y).Y, Stroke = gray, StrokeThickness = 1 });
            var tb = new TextBlock { Text = y.ToString("0.###", CultureInfo.InvariantCulture), FontSize = 10.5, Foreground = ink, Width = L - 8, TextAlignment = TextAlignment.Right };
            SetLeft(tb, 0); SetTop(tb, P(x0, y).Y - 7); Children.Add(tb);
        }
        var frame = new Rectangle { Width = W, Height = H, Stroke = Brushes.Black, StrokeThickness = 1 };
        SetLeft(frame, L); SetTop(frame, T); Children.Add(frame);
        for (int i = 0; i < Series.Count; i++)
        {
            var (name, pts, fill) = Series[i];
            var br = new SolidColorBrush(Colors[i % Colors.Length]);
            if (pts.Count == 0) continue;
            if (fill)
            {
                var pg = new Polygon { Fill = new SolidColorBrush(Color.FromArgb(40, Colors[i % Colors.Length].R, Colors[i % Colors.Length].G, Colors[i % Colors.Length].B)) };
                pg.Points.Add(P(pts[0].X, y0)); foreach (var q in pts) pg.Points.Add(P(q.X, q.Y)); pg.Points.Add(P(pts[^1].X, y0));
                Children.Add(pg);
            }
            var pl = new Polyline { Stroke = br, StrokeThickness = 1.8 };
            foreach (var q in pts) pl.Points.Add(P(q.X, q.Y));
            Children.Add(pl);
            if (pts.Count <= 60) foreach (var q in pts) { var dot = new Ellipse { Width = 5, Height = 5, Fill = br }; SetLeft(dot, P(q.X, q.Y).X - 2.5); SetTop(dot, P(q.X, q.Y).Y - 2.5); Children.Add(dot); }
            if (Series.Count > 1) { Children.Add(new Line { X1 = L + 10, X2 = L + 34, Y1 = T + 12 + i * 15, Y2 = T + 12 + i * 15, Stroke = br, StrokeThickness = 2 }); Text(name, L + 40, T + 5 + i * 15, 10.5); }
        }
        Text(Title, L, 8, 12.5, true);
        Text(XTitle, L + W / 2 - 40, T + H + 22);
        var yt = new TextBlock { Text = YTitle, FontSize = 11, Foreground = ink, RenderTransform = new RotateTransform(-90) };
        SetLeft(yt, 6); SetTop(yt, T + H / 2 + 40); Children.Add(yt);
    }
}
