using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>EPANET 의 Project › Defaults 의 처음 값 — 새 객체가 받는 값(미터계: 관경 300 mm = EPANET 의 12 in 자리).</summary>
internal sealed class EpaDefaults
{
    public double PipeDia { get; set; } = 300;
    public double PipeRough { get; set; } = 100;
    public double TankDia { get; set; } = 50;
    public double TankHeight { get; set; } = 20;
}

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] EPANET 의 작은 창들 — Project › Defaults · Summary / Edit › Group Edit / View › Find(Map Finder).
/// 줄의 이름 · 차례는 EPANET 의 창을 따랐다.
/// </summary>
internal static class EpaDialogs
{
    private static readonly Brush Back = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static double? Num(string s) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    private static Window Dialog(string title, double width, UIElement body)
    {
        var w = new Window { Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Back };
        var ok = new Button { Content = "OK", Width = 76, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(body);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } });
        w.Content = root;
        return w;
    }

    private static TextBox Box(string text, double width = 110)
    {
        var tb = new TextBox { Text = text, Width = width, Height = 24, Foreground = EpaBrowser.Ink };
        tb.GotKeyboardFocus += (_, _) => tb.SelectAll();
        return tb;
    }

    private static UIElement Row(string name, UIElement v, double label = 130)
    {
        var p = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var t = new TextBlock { Text = name, Width = label, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink };
        DockPanel.SetDock(t, Dock.Left); p.Children.Add(t);
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { v } });
        return p;
    }

    private static ComboBox Combo(IEnumerable<string> items, int pick = 0, double width = 150)
    {
        var c = new ComboBox { Height = 24, Width = width };
        foreach (string i in items) c.Items.Add(i);
        c.SelectedIndex = Math.Min(pick, c.Items.Count - 1);
        return c;
    }

    // ───────────────────────────────────────────────────────── Defaults
    internal static void Defaults()
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return;
        var nm = s.P.Names; var df = s.P.Defaults;
        string[] kinds = { "Junctions", "Reservoirs", "Tanks", "Pipes", "Pumps", "Valves" };
        var pre = new TextBox[6];
        var ids = new StackPanel { Margin = new Thickness(8) };
        for (int i = 0; i < 6; i++) { pre[i] = Box(i < nm.Prefix.Length ? nm.Prefix[i] ?? "" : ""); ids.Children.Add(Row(kinds[i], pre[i])); }
        var inc = Box(nm.Increment.ToString(CultureInfo.InvariantCulture)); ids.Children.Add(Row("ID Increment", inc));
        var epa = new CheckBox { Content = "새 객체의 이름을 EPANET 식으로(머리글 + 번호)", IsChecked = nm.Epanet, Margin = new Thickness(0, 8, 0, 0), Foreground = EpaBrowser.Ink };
        ids.Children.Add(epa);
        var props = new StackPanel { Margin = new Thickness(8) };
        var pd = Box(df.PipeDia.ToString("0.###", CultureInfo.InvariantCulture)); var pr = Box(df.PipeRough.ToString("0.###", CultureInfo.InvariantCulture));
        var td = Box(df.TankDia.ToString("0.###", CultureInfo.InvariantCulture)); var th = Box(df.TankHeight.ToString("0.###", CultureInfo.InvariantCulture));
        props.Children.Add(Row("Node Elevation", new TextBlock { Text = "저절로(지반고 − 관 깊이)", Foreground = EpaBrowser.Ink, VerticalAlignment = VerticalAlignment.Center }));
        props.Children.Add(Row("Tank Diameter", td)); props.Children.Add(Row("Tank Height", th));
        props.Children.Add(Row("Pipe Length", new TextBlock { Text = "저절로(그린 길이 — Auto Length On)", Foreground = EpaBrowser.Ink, VerticalAlignment = VerticalAlignment.Center }));
        props.Children.Add(Row("Pipe Diameter", pd)); props.Children.Add(Row("Pipe Roughness", pr));
        var hyd = new TextBlock { Text = "Hydraulics 의 처음 값은 Browser › Options › Hydraulics 에서 고칩니다(같은 값).", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8), Foreground = EpaBrowser.Ink };
        var tabs = new TabControl { Height = 270 };
        tabs.Items.Add(new TabItem { Header = "ID Labels", Content = ids });
        tabs.Items.Add(new TabItem { Header = "Properties", Content = props });
        tabs.Items.Add(new TabItem { Header = "Hydraulics", Content = hyd });
        if (AcadApp.ShowModalWindow(Dialog("Defaults", 360, tabs)) != true) return;
        nm.Prefix = pre.Select(b => b.Text.Trim()).ToArray();
        nm.Increment = (int)Math.Clamp(Num(inc.Text) ?? 1, 1, 1000);
        nm.Epanet = epa.IsChecked == true;
        df.PipeDia = Math.Max(1, Num(pd.Text) ?? 300); df.PipeRough = Math.Max(0.001, Num(pr.Text) ?? 100);
        df.TankDia = Math.Max(0.1, Num(td.Text) ?? 50); df.TankHeight = Math.Max(0.1, Num(th.Text) ?? 20);
        s.SaveDirty = true;
    }

    // ───────────────────────────────────────────────────────── Summary
    internal static void Summary()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var net = s.Built.Net;
        var title = new TextBox { Text = s.P.Title, Height = 24, Foreground = EpaBrowser.Ink };
        var notes = new TextBox { Text = s.P.Notes, Height = 90, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Foreground = EpaBrowser.Ink, TextWrapping = TextWrapping.Wrap };
        string stats = string.Join("\n", new[]
        {
            $"Number of Junctions       {net.Nodes.Count(n => n.Kind == HydroNodeKind.Junction):N0}",
            $"Number of Reservoirs      {net.Nodes.Count(n => n.Kind == HydroNodeKind.Reservoir && !n.Tank):N0}",
            $"Number of Tanks           {net.Nodes.Count(n => n.Tank):N0}",
            $"Number of Pipes           {net.Pipes.Count(p => p.Kind.Length == 0):N0}",
            $"Number of Pumps           {net.Pipes.Count(p => p.Kind == "Pump"):N0}",
            $"Number of Valves          {net.Pipes.Count(p => p.Kind == "Valve"):N0}",
            $"Flow Units                {s.P.Hydro.FlowUnits}",
            $"Headloss Formula          {s.P.Hydro.Headloss}",
            $"Quality Parameter         {s.P.Hydro.Ex("Q:Parameter", "None")}",
        });
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Title", Foreground = EpaBrowser.Ink }); body.Children.Add(title);
        body.Children.Add(new TextBlock { Text = "Notes", Foreground = EpaBrowser.Ink, Margin = new Thickness(0, 6, 0, 0) }); body.Children.Add(notes);
        body.Children.Add(new TextBlock { Text = "Statistics", Foreground = EpaBrowser.Ink, Margin = new Thickness(0, 6, 0, 0) });
        body.Children.Add(new TextBox { Text = stats, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), Foreground = EpaBrowser.Ink, Background = Brushes.White, BorderThickness = new Thickness(1), Padding = new Thickness(4) });
        if (AcadApp.ShowModalWindow(Dialog("Project Summary", 400, body)) != true) return;
        s.P.Title = title.Text.Trim(); s.P.Notes = notes.Text;
        s.SaveDirty = true;
    }

    // ───────────────────────────────────────────────────────── Group Edit
    private static readonly string[] JuncProps = { "Tag", "Elevation", "Base Demand", "Demand Pattern", "Emitter Coeff.", "Initial Quality" };
    private static readonly string[] PipeProps = { "Tag", "Diameter", "Roughness", "Loss Coeff.", "Bulk Coeff.", "Wall Coeff." };

    internal static void GroupEdit()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var picked = EpaMode.SelectedTags();
        var cls = Combo(new[] { "Junctions", "Pipes" });
        var within = new CheckBox { Content = $"모형에서 고른 것만({picked.Count}개)", IsChecked = picked.Count > 0, IsEnabled = picked.Count > 0, Foreground = EpaBrowser.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var useFilter = new CheckBox { Content = "with", Foreground = EpaBrowser.Ink, VerticalAlignment = VerticalAlignment.Center, Width = 54 };
        var fProp = Combo(JuncProps, 1, 120); var fRel = Combo(new[] { "Below", "Equal To", "Above" }, 1, 90); var fVal = Box("", 80);
        var action = Combo(new[] { "Replace", "Multiply", "Add To" }, 0, 90); var prop = Combo(JuncProps, 1, 120); var val = Box("", 80);
        cls.SelectionChanged += (_, _) =>
        {
            foreach (var c in new[] { fProp, prop }) { c.Items.Clear(); foreach (string p in cls.SelectedIndex == 0 ? JuncProps : PipeProps) c.Items.Add(p); c.SelectedIndex = 1; }
        };
        var body = new StackPanel();
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3), Children = { new TextBlock { Text = "For all", Width = 54, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink }, cls, within } });
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3), Children = { useFilter, fProp, new Border { Width = 6 }, fRel, new Border { Width = 6 }, fVal } });
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3), Children = { action, new Border { Width = 6 }, prop, new TextBlock { Text = "  with  ", VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink }, val } });
        if (AcadApp.ShowModalWindow(Dialog("Group Edit", 440, body)) != true) return;
        bool junc = cls.SelectedIndex == 0;
        string p2 = prop.SelectedItem as string ?? "", fp = fProp.SelectedItem as string ?? "";
        string vtext = val.Text.Trim(); double? vnum = Num(vtext);
        int act = action.SelectedIndex;
        if (p2 != "Tag" && p2 != "Demand Pattern" && vnum == null) { EpaMode.Send("DHEPASOON", new() { ["what"] = "Group Edit — 넣을 값이 숫자가 아님" }); return; }
        double qf = HydroOptions.PerLps(s.P.Hydro.FlowUnits);
        var pickedSet = new HashSet<string>(picked);
        int done = 0;
        string Text(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        double Calc(double old) => act == 0 ? vnum!.Value : act == 1 ? old * vnum!.Value : old + vnum!.Value;
        bool Pass(string cur)
        {
            if (useFilter.IsChecked != true) return true;
            string fv = fVal.Text.Trim();
            if (fp is "Tag" or "Demand Pattern") return fRel.SelectedIndex == 1 && string.Equals(cur, fv, StringComparison.OrdinalIgnoreCase);
            if (Num(cur) is not double a || Num(fv) is not double b) return false;
            return fRel.SelectedIndex == 0 ? a < b : fRel.SelectedIndex == 2 ? a > b : Math.Abs(a - b) < 1e-9;
        }
        if (junc)
        {
            foreach (var n in s.Built.Net.Nodes.Where(n => n.Kind == HydroNodeKind.Junction))
            {
                if (within.IsChecked == true && !pickedSet.Contains("N:" + n.Id)) continue;
                if (!s.P.Edits.Nodes.TryGetValue(n.Id, out var e)) e = new HydroEdits.NodeEdit();
                string Cur(string name) => name switch
                {
                    "Tag" => e.Tag, "Elevation" => Text(n.Elev), "Base Demand" => Text(n.Demand * qf),
                    "Demand Pattern" => e.Extra.TryGetValue("Pattern", out var a) ? a : "", "Emitter Coeff." => e.Extra.TryGetValue("Emitter", out var b) ? b : "0",
                    _ => e.Extra.TryGetValue("InitQual", out var c) ? c : "0",
                };
                if (!Pass(Cur(fp))) continue;
                switch (p2)
                {
                    case "Tag": e.Tag = vtext; break;
                    case "Elevation": e.Elev = Calc(n.Elev); break;
                    case "Base Demand": e.Demand = Calc(n.Demand * qf) / qf; break;
                    case "Demand Pattern": if (vtext.Length == 0) e.Extra.Remove("Pattern"); else e.Extra["Pattern"] = vtext; break;
                    case "Emitter Coeff.": e.Extra["Emitter"] = Text(Calc(Num(Cur("Emitter Coeff.")) ?? 0)); break;
                    default: e.Extra["InitQual"] = Text(Calc(Num(Cur("Initial Quality")) ?? 0)); break;
                }
                s.P.Edits.Nodes[n.Id] = e; done++;
            }
        }
        else
        {
            foreach (var p in s.Built.Net.Pipes.Where(p => p.Kind.Length == 0))
            {
                if (within.IsChecked == true && !pickedSet.Contains("L:" + p.Id)) continue;
                if (!s.P.Edits.Pipes.TryGetValue(p.Id, out var e)) e = new HydroEdits.PipeEdit();
                string Cur(string name) => name switch
                {
                    "Tag" => e.Tag, "Diameter" => Text(p.DiaMm), "Roughness" => Text(p.Rough), "Loss Coeff." => Text(p.Loss),
                    "Bulk Coeff." => e.Extra.TryGetValue("Kbulk", out var a) ? a : "0", _ => e.Extra.TryGetValue("Kwall", out var b) ? b : "0",
                };
                if (!Pass(Cur(fp))) continue;
                switch (p2)
                {
                    case "Tag": e.Tag = vtext; break;
                    case "Diameter": if (p.Existing) e.DiaMm = Calc(p.DiaMm); else continue; break;      // 신설 노선의 관경은 노선이 정한다
                    case "Roughness": e.Rough = Calc(p.Rough); break;
                    case "Loss Coeff.": e.Loss = Calc(p.Loss); break;
                    case "Bulk Coeff.": e.Extra["Kbulk"] = Text(Calc(Num(Cur("Bulk Coeff.")) ?? 0)); break;
                    default: e.Extra["Kwall"] = Text(Calc(Num(Cur("Wall Coeff.")) ?? 0)); break;
                }
                s.P.Edits.Pipes[p.Id] = e; done++;
            }
        }
        if (done > 0) { EpaMode.Touch(true); EpaMode.ReloadBrowser(); }
        EpaMode.Send("DHEPASOON", new() { ["what"] = $"Group Edit — {(junc ? "Junction" : "Pipe")} {done}개의 {p2} 를 고침" });
    }

    // ───────────────────────────────────────────────────────── Find (Map Finder)
    internal static void Find()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        var kind = Combo(new[] { "Node", "Link" }, 0, 90);
        var id = Box("", 120);
        var adj = new ListBox { Height = 120, Margin = new Thickness(0, 4, 0, 0) };
        var adjTitle = new TextBlock { Text = "Adjacent Links", Foreground = EpaBrowser.Ink, Margin = new Thickness(0, 8, 0, 0) };
        var find = new Button { Content = "Find", Width = 70, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsDefault = true };
        void Go()
        {
            string name = id.Text.Trim();
            adj.Items.Clear();
            if (kind.SelectedIndex == 0)
            {
                bool there = s.Built.Net.Node(name) != null || s.LooseIds.ContainsKey(name);
                adjTitle.Text = "Adjacent Links";
                if (!there) { adj.Items.Add("There is no Node named " + name); return; }
                foreach (var p in s.Built.Net.Pipes.Where(p => p.From == name || p.To == name)) adj.Items.Add(p.Id);
                EpaMode.GoTo("N:" + name); EpaMode.SelectInBrowser("N:" + name);
            }
            else
            {
                var p = s.Built.Net.Pipes.FirstOrDefault(q => q.Id == name);
                adjTitle.Text = "Adjacent Nodes";
                if (p == null) { adj.Items.Add("There is no Link named " + name); return; }
                adj.Items.Add(p.From); adj.Items.Add(p.To);
                EpaMode.GoTo("L:" + name); EpaMode.SelectInBrowser("L:" + name);
            }
        }
        find.Click += (_, _) => Go();
        // 곁의 객체를 누르면 그것으로 간다(EPANET 의 Map Finder 와 같다)
        adj.SelectionChanged += (_, _) =>
        {
            if (adj.SelectedItem is not string pick || pick.StartsWith("There is no", StringComparison.Ordinal)) return;
            kind.SelectedIndex = kind.SelectedIndex == 0 ? 1 : 0; id.Text = pick; Go();
        };
        var body = new StackPanel { Margin = new Thickness(10) };
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "Find  ", VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink }, kind, new Border { Width = 6 }, id, find } });
        body.Children.Add(adjTitle); body.Children.Add(adj);
        var w = new Window { Title = "Map Finder", Width = 330, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, Background = Back, Content = body, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        string sel = EpaProps.Selected;
        if (sel.Length > 2) { kind.SelectedIndex = sel.StartsWith("L:", StringComparison.Ordinal) ? 1 : 0; id.Text = sel[2..]; }
        AcadApp.ShowModelessWindow(w);
    }
}
