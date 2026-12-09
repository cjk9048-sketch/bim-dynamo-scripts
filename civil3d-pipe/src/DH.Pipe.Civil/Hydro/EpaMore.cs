using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>지도 위의 글(EPANET 의 Map Label) — 계기(Meter)를 걸면 그 절점 · 관의 지금 값이 글 뒤에 붙는다.</summary>
internal sealed class EpaLabel
{
    public string Text { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public string Anchor { get; set; } = "";
    /// <summary>None · Node · Link.</summary>
    public string MeterType { get; set; } = "None";
    public string MeterId { get; set; } = "";
    public int FontSize { get; set; } = 10;
}

/// <summary>EPANET 의 File › Preferences.</summary>
internal sealed class EpaPrefs
{
    public bool ConfirmDelete { get; set; } = true;
    /// <summary>지도 위 값 글의 소수 자리(절점 · 선).</summary>
    public int NodeDecimals { get; set; } = 2;
    public int LinkDecimals { get; set; } = 2;
}

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] EPANET 의 나머지 메뉴 —
/// Report › Reaction · Time Legend · File › Import / Export Scenario · Map · View › Dimensions · File › Preferences.
/// </summary>
internal static class EpaMore
{
    private static readonly Brush Back = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static bool HasRun(EpaMode.State? s)
    {
        if (s?.Built != null && s.Res != null && s.Res.Ok && s.Res.Out != null) return true;
        MessageBox.Show("해석 결과 없음 → 먼저 Run(번개 단추)", "EPANET");
        return false;
    }

    // ───────────────────────────────────────────────────────── Reaction Report
    /// <summary>Report › Reaction — 평균 반응률(관 안 · 관 벽 · 탱크)과 공급원 유입률. EPANET 은 원 그림으로 보여 준다.</summary>
    internal static void Reaction()
    {
        var s = EpaMode.Current;
        if (!HasRun(s)) return;
        var o = s!.Res!.Out!;
        if (o.QualityKind != 1) { MessageBox.Show("Reaction Report — 화학 물질의 수질 해석 결과가 없음(Options › Quality › Parameter = Chemical)", "EPANET"); return; }
        double[] v = { Math.Abs(o.Reaction[0]), Math.Abs(o.Reaction[1]), Math.Abs(o.Reaction[2]) };
        double sum = v.Sum(), inflow = Math.Abs(o.Reaction[3]);
        string[] names = { "Bulk", "Wall", "Tanks" };
        Color[] cols = { Color.FromRgb(0, 0, 255), Color.FromRgb(255, 0, 0), Color.FromRgb(0, 160, 0) };
        var canvas = new Canvas { Width = 360, Height = 260, Background = Brushes.White };
        double cx = 130, cy = 120, r = 90, a0 = -Math.PI / 2;
        for (int i = 0; i < 3; i++)
        {
            if (sum <= 0 || v[i] <= 0) continue;
            double a1 = a0 + v[i] / sum * 2 * Math.PI;
            if (v[i] / sum > 0.9999) canvas.Children.Add(new Ellipse { Width = 2 * r, Height = 2 * r, Fill = new SolidColorBrush(cols[i]), Stroke = Brushes.Black }.At(cx - r, cy - r));
            else
            {
                var fig = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true };
                fig.Segments.Add(new LineSegment(new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0)), true));
                fig.Segments.Add(new ArcSegment(new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1)), new Size(r, r), 0, a1 - a0 > Math.PI, SweepDirection.Clockwise, true));
                canvas.Children.Add(new System.Windows.Shapes.Path { Data = new PathGeometry(new[] { fig }), Fill = new SolidColorBrush(cols[i]), Stroke = Brushes.Black, StrokeThickness = 0.8 });
            }
            a0 = a1;
        }
        for (int i = 0; i < 3; i++)
        {
            canvas.Children.Add(new Rectangle { Width = 12, Height = 12, Fill = new SolidColorBrush(cols[i]), Stroke = Brushes.Black, StrokeThickness = 0.5 }.At(240, 60 + i * 22));
            canvas.Children.Add(new TextBlock { Text = $"{names[i]}  {v[i]:0.0}  ({(sum > 0 ? v[i] / sum * 100 : 0):0.0} %)", Foreground = EpaBrowser.Ink, FontSize = 11.5 }.At(258, 58 + i * 22));
        }
        canvas.Children.Add(new TextBlock { Text = $"Average Reaction Rates ({o.ChemUnits.Replace("/L", "")}/day)", FontWeight = FontWeights.SemiBold, Foreground = EpaBrowser.Ink }.At(10, 4));
        canvas.Children.Add(new TextBlock { Text = $"Inflow Rate = {inflow:0.0}", Foreground = EpaBrowser.Ink }.At(10, 232));
        if (sum <= 0) canvas.Children.Add(new TextBlock { Text = "반응 없음(반응 계수가 모두 0)", Foreground = EpaBrowser.Ink }.At(60, 110));
        var win = new Window { Title = "Reaction Report", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, Content = canvas, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        EpaStyle.ShowModeless(win);
    }

    // ───────────────────────────────────────────────────────── Time Legend
    private static Window? _timeLegend;
    private static bool _timeShown;
    private static TextBlock? _timeText;

    /// <summary>모형 위의 Time Legend — 지금 보고 있는 시각(시간 모의일 때). 켜고 끄기 = 오른쪽 메뉴.</summary>
    internal static void RefreshTime()
    {
        if (PipeLog.Headless) return;
        try
        {
            var s = EpaMode.Current;
            var o = s?.Res != null && s.Res.Ok ? s.Res.Out : null;
            bool show = s != null && s.P.Map.TimeLegend && o != null && o.Periods > 1;
            if (!show) { _timeLegend?.Hide(); return; }
            if (_timeLegend == null)
            {
                _timeText = new TextBlock { Margin = new Thickness(8, 3, 8, 3), FontWeight = FontWeights.SemiBold, Foreground = EpaBrowser.Ink };
                _timeLegend = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight, Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), Content = _timeText, WindowStartupLocation = WindowStartupLocation.Manual, ToolTip = "끌어서 옮김" };
                // ★[JACK 1203 «시간 박스가 떠다녀 — 무조건 상단 우측에»] 처음 자리 = 도면 창의 오른쪽 위(예전에는 큰 창 안에서의 자리 값을 화면 자리로 잘못 썼다)
                if (EpaLegend.DocBox() is { } box) { _timeLegend.Left = box.Right - 130; _timeLegend.Top = box.Top + 40; }
                _timeLegend.MouseLeftButtonDown += (_, _) => { try { _timeLegend.DragMove(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
                _timeLegend.Closing += (_, e) => { e.Cancel = true; _timeLegend.Hide(); };
            }
            _timeText!.Text = EpaOutFile.Clock(o!.TimeOf(s!.Res!.Period)) + " Hrs";
            if (!_timeLegend.IsVisible)
            {
                bool first = !_timeShown; _timeShown = true;
                EpaStyle.ShowModeless(_timeLegend);
                // 캐드가 지난 자리를 되돌려 놓으므로 처음 띄운 뒤에 자리를 다시 준다(오른쪽 위)
                if (first && EpaLegend.DocBox() is { } b2) { _timeLegend.Left = b2.Right - 130; _timeLegend.Top = b2.Top + 10; }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 시간 범례 — " + ex.Message); }
    }

    internal static void ToggleTime()
    {
        var s = EpaMode.Current;
        if (s == null) return;
        s.P.Map.TimeLegend = !s.P.Map.TimeLegend; s.SaveDirty = true;
        RefreshTime();
        if (s.P.Map.TimeLegend && !(s.Res?.Out is { Periods: > 1 })) EpaMode.Send("DHEPASOON", new() { ["what"] = "Time Legend — 켜짐. 시간 모의(Options › Times › Total Duration > 0)를 Run 하면 뜸" });
    }

    internal static void CloseAll() { try { _timeLegend?.Hide(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

    // ───────────────────────────────────────────────────────── Scenario
    /// <summary>
    /// File › Export Scenario — 관망의 값 한 묶음(수요 · 처음 수질 · 관경 · 조도 · 반응 계수 · 제어)을 글 파일(.scn)로.
    /// 꼴은 EPANET 의 시나리오 파일(INP 의 묶음 이름 그대로).
    /// </summary>
    internal static string ScenarioText(EpaMode.State s)
    {
        var net = s.Built!.Net;
        double qf = HydroOptions.PerLps(s.P.Hydro.FlowUnits);
        var sb = new StringBuilder();
        sb.AppendLine("[DEMANDS]");
        foreach (var n in net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction)) sb.AppendLine($"{n.Id}\t{F(n.Demand * qf)}" + (n.Props.TryGetValue("Pattern", out var p) && p.Length > 0 ? "\t" + p : ""));
        sb.AppendLine().AppendLine("[QUALITY]");
        foreach (var n in net.Nodes) if (n.Props.TryGetValue("InitQual", out var q) && q.Trim().Length > 0) sb.AppendLine($"{n.Id}\t{q.Trim()}");
        sb.AppendLine().AppendLine("[DIAMETERS]");
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0)) sb.AppendLine($"{p.Id}\t{F(p.DiaMm)}");
        sb.AppendLine().AppendLine("[ROUGHNESS]");
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0)) sb.AppendLine($"{p.Id}\t{F(p.Rough)}");
        sb.AppendLine().AppendLine("[REACTIONS]");
        foreach (var p in net.Pipes.Where(p => p.Kind.Length == 0))
        {
            if (p.Prop("Kbulk").Length > 0) sb.AppendLine($"BULK\t{p.Id}\t{p.Prop("Kbulk")}");
            if (p.Prop("Kwall").Length > 0) sb.AppendLine($"WALL\t{p.Id}\t{p.Prop("Kwall")}");
        }
        sb.AppendLine().AppendLine("[CONTROLS]");
        if (s.P.Controls.Trim().Length > 0) sb.AppendLine(s.P.Controls.Trim());
        sb.AppendLine().AppendLine("[END]");
        return sb.ToString();
    }

    /// <summary>시나리오 글을 지금 관망에 넣는다. 반환 = 고친 값의 수.</summary>
    internal static int ApplyScenario(EpaMode.State s, string text)
    {
        var net = s.Built!.Net;
        double qf = HydroOptions.PerLps(s.P.Hydro.FlowUnits);
        string sec = ""; int done = 0;
        var controls = new List<string>(); bool hasControls = false;
        HydroEdits.NodeEdit Ne(string id) { if (!s.P.Edits.Nodes.TryGetValue(id, out var e)) s.P.Edits.Nodes[id] = e = new(); return e; }
        HydroEdits.PipeEdit Pe(string id) { if (!s.P.Edits.Pipes.TryGetValue(id, out var e)) s.P.Edits.Pipes[id] = e = new(); return e; }
        // ★[중간 점검 1209] 줄마다 이름으로 절점 · 관을 선형으로 찾아 관 3만이면 O(n²) → 시작에 색인을 한 번(같은 이름이 둘이면 첫 것 — 전의 FirstOrDefault 와 같다)
        var nodeById = new Dictionary<string, HydroNode>(); foreach (var cn in net.Nodes) nodeById.TryAdd(cn.Id, cn);
        var pipeById = new Dictionary<string, HydroPipe>(); foreach (var cp in net.Pipes) pipeById.TryAdd(cp.Id, cp);
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw; int sc = line.IndexOf(';'); if (sc >= 0) line = line[..sc];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("[", StringComparison.Ordinal)) { sec = line.Trim('[', ']').ToUpperInvariant(); if (sec == "CONTROLS") hasControls = true; continue; }
            if (sec == "CONTROLS") { controls.Add(line); continue; }
            var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            double V(int i) => i < t.Length && double.TryParse(t[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
            switch (sec)
            {
                case "DEMANDS":
                    if (nodeById.GetValueOrDefault(t[0]) is { Kind: HydroNodeKind.Junction } && !double.IsNaN(V(1))) { var e = Ne(t[0]); e.Demand = V(1) / qf; if (t.Length > 2) e.Extra["Pattern"] = t[2]; done++; }
                    break;
                case "QUALITY":
                    if (nodeById.ContainsKey(t[0]) && t.Length > 1) { Ne(t[0]).Extra["InitQual"] = t[1]; done++; }
                    break;
                case "DIAMETERS":
                    if (pipeById.GetValueOrDefault(t[0]) is { Existing: true, Kind: "" } && !double.IsNaN(V(1))) { Pe(t[0]).DiaMm = V(1); done++; }
                    break;
                case "ROUGHNESS":
                    if (pipeById.GetValueOrDefault(t[0]) is { Kind.Length: 0 } && !double.IsNaN(V(1))) { Pe(t[0]).Rough = V(1); done++; }
                    break;
                case "REACTIONS":
                    if (t.Length > 2 && pipeById.ContainsKey(t[1])) { Pe(t[1]).Extra[t[0].Equals("WALL", StringComparison.OrdinalIgnoreCase) ? "Kwall" : "Kbulk"] = t[2]; done++; }
                    break;
            }
        }
        if (hasControls) { s.P.Controls = string.Join("\n", controls); done += controls.Count; }
        return done;
    }

    internal static void ExportScenario()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Export Scenario", Filter = "Scenario files (*.scn)|*.scn", FileName = "scenario.scn" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, ScenarioText(s), new UTF8Encoding(false));
        EpaMode.Send("DHEPASOON", new() { ["what"] = "Export Scenario — " + System.IO.Path.GetFileName(d.FileName) });
    }

    internal static void ImportScenario()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Import Scenario", Filter = "Scenario files (*.scn)|*.scn|All files (*.*)|*.*" };
        if (d.ShowDialog() != true) return;
        int n = ApplyScenario(s, File.ReadAllText(d.FileName));
        s.SaveDirty = true;
        EpaMode.Send("DHEPAREFRESH");
        EpaMode.Send("DHEPASOON", new() { ["what"] = $"Import Scenario — 값 {n}개를 넣음" });
    }

    // ───────────────────────────────────────────────────────── Map
    /// <summary>File › Export Map — 절점 자리 · 관의 꺾인 점 · 글을 글 파일(.map)로(EPANET 의 지도 파일 꼴).</summary>
    internal static string MapText(EpaMode.State s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[COORDINATES]");
        foreach (var n in s.Built!.Net.Nodes) sb.AppendLine($"{n.Id}\t{F(n.X)}\t{F(n.Y)}");
        foreach (var (id, q) in s.LooseIds) sb.AppendLine($"{id}\t{F(q.X)}\t{F(q.Y)}");
        sb.AppendLine().AppendLine("[VERTICES]");
        foreach (var (tag, pts) in s.LinkAt) for (int k = 1; k + 1 < pts.Count; k++) sb.AppendLine($"{tag[2..]}\t{F(pts[k].X)}\t{F(pts[k].Y)}");
        sb.AppendLine().AppendLine("[LABELS]");
        foreach (var l in s.P.Labels) sb.AppendLine($"{F(l.X)}\t{F(l.Y)}\t\"{l.Text}\"" + (l.Anchor.Length > 0 ? "\t" + l.Anchor : ""));
        sb.AppendLine().AppendLine("[END]");
        return sb.ToString();
    }

    internal static void ExportMap()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var d = new Microsoft.Win32.SaveFileDialog { Title = "Export Map", Filter = "Map files (*.map)|*.map", FileName = "network.map" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, MapText(s), new UTF8Encoding(false));
        EpaMode.Send("DHEPASOON", new() { ["what"] = "Export Map — " + System.IO.Path.GetFileName(d.FileName) + " (그림으로 내보내려면 캐드의 플롯 · 내보내기)" });
    }

    // ───────────────────────────────────────────────────────── Dimensions
    internal static void Dimensions()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var xs = s.Built.Net.Nodes.Select(n => n.X).Concat(s.LooseIds.Values.Select(q => q.X)).ToList();
        var ys = s.Built.Net.Nodes.Select(n => n.Y).Concat(s.LooseIds.Values.Select(q => q.Y)).ToList();
        string text = xs.Count == 0 ? "관망이 비어 있음" : string.Join("\n", new[]
        {
            "Lower Left      X  " + xs.Min().ToString("0.00", CultureInfo.InvariantCulture) + "     Y  " + ys.Min().ToString("0.00", CultureInfo.InvariantCulture),
            "Upper Right     X  " + xs.Max().ToString("0.00", CultureInfo.InvariantCulture) + "     Y  " + ys.Max().ToString("0.00", CultureInfo.InvariantCulture),
            "Map Units       Meters",
            "",
            "지도의 치수는 도면 좌표를 그대로 씀(원점 EPSG " + HydroOps.EpsgFor(AcadApp.DocumentManager.MdiActiveDocument.Database, s.P, out string note) + " · " + note + ")",
        });
        MessageBox.Show(text, "Map Dimensions");
    }

    // ───────────────────────────────────────────────────────── Preferences
    internal static void Preferences()
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return;
        var pf = s.P.Prefs;
        var confirm = new CheckBox { Content = "Confirm Deletions", IsChecked = pf.ConfirmDelete, Margin = new Thickness(8, 8, 8, 4), Foreground = EpaBrowser.Ink };
        var general = new StackPanel();
        general.Children.Add(confirm);
        general.Children.Add(new TextBlock { Text = "Bold Fonts · Blinking Map Hiliter · Flyover Map Labeling · Automatic Backup File 은 캐드의 설정이 대신함.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8), Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5 });
        var nd = new ComboBox { Width = 60, Height = 24 }; var ld = new ComboBox { Width = 60, Height = 24 };
        for (int i = 0; i <= 6; i++) { nd.Items.Add(i); ld.Items.Add(i); }
        nd.SelectedItem = Math.Clamp(pf.NodeDecimals, 0, 6); ld.SelectedItem = Math.Clamp(pf.LinkDecimals, 0, 6);
        var formats = new StackPanel { Margin = new Thickness(8) };
        formats.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4), Children = { new TextBlock { Text = "Node Parameter Decimals", Width = 170, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink }, nd } });
        formats.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4), Children = { new TextBlock { Text = "Link Parameter Decimals", Width = 170, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink }, ld } });
        formats.Children.Add(new TextBlock { Text = "지도 위의 값 글(Map Options › Notation)의 소수 자리.", Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0) });
        var tabs = new TabControl { Height = 200 };
        tabs.Items.Add(new TabItem { Header = "General", Content = general });
        tabs.Items.Add(new TabItem { Header = "Formats", Content = formats });
        var w = new Window { Title = "Preferences", Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Back };
        var ok = new Button { Content = "OK", Width = 76, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(tabs);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } });
        w.Content = root;
        if (EpaStyle.ShowModal(w) != true) return;
        pf.ConfirmDelete = confirm.IsChecked == true; pf.NodeDecimals = (int)nd.SelectedItem; pf.LinkDecimals = (int)ld.SelectedItem;
        s.SaveDirty = true; s.DrawDirty = true;
    }
}
