using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «전체적으로 EPANET 하고 똑같이»] EPANET 의 나머지 기능 —
/// 오른쪽 메뉴의 Copy · Paste(속성 복사 · 붙여넣기) · Help(설치된 EPANET 의 도움말) · Graph 의 Contour Plot · Calibration Data / Report.
/// </summary>
internal static class EpaExtras
{
    // ───────────────────────────────────────────────────────── Copy · Paste(속성)
    private static string _clipKind = "";
    private static HydroEdits.NodeEdit? _clipNode;
    private static HydroEdits.PipeEdit? _clipPipe;
    private static Dictionary<string, string>? _clipProps;
    private static double _clipDia;

    private static string KindOf(EpaMode.State s, string tag)
    {
        string id = tag[2..];
        if (tag.StartsWith("N:", StringComparison.Ordinal))
        {
            var n = s.Built!.Net.Node(id);
            s.LooseRes.TryGetValue(id, out var lr);
            return n?.Tank == true || lr?.Tank == true ? "Tank" : n?.Kind == HydroNodeKind.Reservoir || lr != null ? "Reservoir" : "Junction";
        }
        var p = s.Built!.Net.Pipes.FirstOrDefault(q => q.Id == id);
        return p == null ? "" : p.Kind.Length > 0 ? p.Kind : "Pipe";
    }

    internal static bool CanPaste(EpaMode.State s, string tag) => _clipKind.Length > 0 && s.Built != null && KindOf(s, tag) == _clipKind;

    /// <summary>EPANET 의 Copy — 그 객체의 속성(이름 · 자리 빼고)을 기억한다.</summary>
    internal static void Copy(string tag)
    {
        var s = EpaMode.Current;
        if (s?.Built == null) return;
        string id = tag[2..], kind = KindOf(s, tag);
        _clipKind = ""; _clipNode = null; _clipPipe = null; _clipProps = null;
        if (kind == "Junction")
        {
            var n = s.Built.Net.Node(id);
            var e = s.P.Edits.Node(id);
            _clipNode = new HydroEdits.NodeEdit { Elev = n?.Elev ?? e?.Elev, Demand = n?.Demand ?? e?.Demand, Description = e?.Description ?? "", Tag = e?.Tag ?? "", Extra = new(e?.Extra ?? new()) };
        }
        else if (kind == "Pipe")
        {
            var p = s.Built.Net.Pipes.First(q => q.Id == id);
            var e = s.P.Edits.Pipe(id);
            _clipPipe = new HydroEdits.PipeEdit { Length = p.Length, DiaMm = p.Existing ? p.DiaMm : null, Rough = p.Rough, Loss = p.Loss, Status = p.Status, Description = e?.Description ?? "", Tag = e?.Tag ?? "", Extra = new(e?.Extra ?? new()) };
        }
        else if (kind is "Valve" or "Pump")
        {
            var p = s.Built.Net.Pipes.First(q => q.Id == id);
            _clipProps = new(p.Props); _clipDia = p.DiaMm;
        }
        else if (kind is "Tank" or "Reservoir")
        {
            var src = SourceOf(s, id);
            if (src == null) return;
            _clipProps = new(src.Props) { ["__Head"] = src.Head.ToString("R", CultureInfo.InvariantCulture) };
        }
        else return;
        _clipKind = kind;
        EpaMode.Send("DHEPASOON", new() { ["what"] = $"Copy — {kind} {id} 의 속성을 기억함(같은 종류의 객체에 Paste)" });
    }

    private static RawSource? SourceOf(EpaMode.State s, string id)
    {
        if (s.LooseRes.TryGetValue(id, out var lr)) return lr;
        var n = s.Built!.Net.Node(id);
        return n == null ? null : s.P.Sources.OrderBy(q => RawPipe.DistPublic(q.At, new DH.Pipe.Core.Geom.P2(n.X, n.Y))).FirstOrDefault();
    }

    /// <summary>EPANET 의 Paste — 기억한 속성을 같은 종류의 객체에 넣는다.</summary>
    internal static void Paste(string tag)
    {
        var s = EpaMode.Current;
        if (s?.Built == null || !CanPaste(s, tag)) return;
        string id = tag[2..];
        if (_clipKind == "Junction" && _clipNode != null)
            s.P.Edits.Nodes[id] = new HydroEdits.NodeEdit { Elev = _clipNode.Elev, Demand = _clipNode.Demand, Description = _clipNode.Description, Tag = _clipNode.Tag, Extra = new(_clipNode.Extra) };
        else if (_clipKind == "Pipe" && _clipPipe != null)
        {
            var p = s.Built.Net.Pipes.First(q => q.Id == id);
            s.P.Edits.Pipes[id] = new HydroEdits.PipeEdit { Length = _clipPipe.Length, DiaMm = p.Existing ? _clipPipe.DiaMm : null, Rough = _clipPipe.Rough, Loss = _clipPipe.Loss, Status = _clipPipe.Status, Description = _clipPipe.Description, Tag = _clipPipe.Tag, Extra = new(_clipPipe.Extra) };
        }
        else if (_clipKind is "Valve" or "Pump" && _clipProps != null)
        {
            var raw = s.P.RawOf(id);
            if (raw == null) return;
            raw.Props = new(_clipProps); if (_clipKind == "Valve") raw.DiaMm = _clipDia;
        }
        else if (_clipProps != null)
        {
            var src = SourceOf(s, id);
            if (src == null) return;
            var props = new Dictionary<string, string>(_clipProps);
            if (props.Remove("__Head", out var h) && double.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out double hv) && !src.Tank) src.Head = hv;
            src.Props = props; if (src.Tank) src.Head = src.Level;
        }
        s.SaveDirty = true;
        EpaMode.Send("DHEPAREFRESH");
    }

    // ───────────────────────────────────────────────────────── Help
    /// <summary>Help Topics — 이 PC 에 깔린 EPANET 의 도움말(epanet2.chm). 없으면 EPANET 2.2 온라인 설명서.</summary>
    internal static void Help()
    {
        try
        {
            foreach (string dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                string chm = System.IO.Path.Combine(dir, "EPANET 2.2", "epanet2.chm");
                if (File.Exists(chm)) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(chm) { UseShellExecute = true }); return; }
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://epanet22.readthedocs.io/") { UseShellExecute = true });
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 도움말 — " + ex.Message); }
    }

    // ───────────────────────────────────────────────────────── Contour Plot
    private static readonly Color[] Ramp = { Color.FromRgb(0, 0, 255), Color.FromRgb(0, 255, 255), Color.FromRgb(0, 255, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(255, 0, 0) };

    /// <summary>
    /// EPANET 의 Contour Plot — 절점 값으로 칠한 등치 그림(값 = 가까운 절점들의 거리 제곱 반비례 평균 · 색 = 범례의 다섯 구간).
    /// 그림 위에 관을 가는 선으로 얹는다.
    /// </summary>
    internal static void Contour(EpaMode.State s, string col, int period)
    {
        var pts = new List<(double X, double Y, double V)>();
        foreach (var n in s.Built!.Net.Nodes) if (EpaReports.NodeAt(s, n, col, period) is double v) pts.Add((n.X, n.Y, v));
        if (pts.Count < 3) { EpaMode.Send("DHEPASOON", new() { ["what"] = "Contour Plot — 값이 있는 절점이 3개 이상 있어야 함" }); return; }
        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        double mx = Math.Max(1, (x1 - x0) * 0.04), my = Math.Max(1, (y1 - y0) * 0.04);
        x0 -= mx; x1 += mx; y0 -= my; y1 += my;
        const int W = 220;
        int H = (int)Math.Clamp(Math.Round(W * (y1 - y0) / (x1 - x0)), 60, 400);
        var br = s.P.LegendOf(true, col);
        var px = new byte[W * H * 4];
        // 찾기 칸: 절점이 많아도 빠르게(칸마다 곁의 절점만)
        double cell = Math.Max((x1 - x0) / 24, (y1 - y0) / 24);
        var bins = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < pts.Count; i++)
        {
            var key = ((int)Math.Floor((pts[i].X - x0) / cell), (int)Math.Floor((pts[i].Y - y0) / cell));
            if (!bins.TryGetValue(key, out var l)) bins[key] = l = new List<int>();
            l.Add(i);
        }
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                double x = x0 + (i + 0.5) / W * (x1 - x0), y = y1 - (j + 0.5) / H * (y1 - y0);
                int ci = (int)Math.Floor((x - x0) / cell), cj = (int)Math.Floor((y - y0) / cell);
                double sw = 0, sv = 0; int found = 0;
                for (int ring = 1; ring <= 6 && found < 4; ring++)
                {
                    sw = 0; sv = 0; found = 0;
                    for (int a = ci - ring; a <= ci + ring; a++)
                        for (int b = cj - ring; b <= cj + ring; b++)
                            if (bins.TryGetValue((a, b), out var l))
                                foreach (int k in l)
                                {
                                    double d2 = (pts[k].X - x) * (pts[k].X - x) + (pts[k].Y - y) * (pts[k].Y - y);
                                    double wgt = 1 / Math.Max(d2, 1e-6);
                                    sw += wgt; sv += wgt * pts[k].V; found++;
                                }
                }
                int o = (j * W + i) * 4;
                if (found == 0) { px[o] = px[o + 1] = px[o + 2] = 255; px[o + 3] = 255; continue; }
                double val = sv / sw;
                int band = 0; while (band < br.Length && val >= br[band]) band++;
                var c = Ramp[Math.Min(band, 4)];
                px[o] = c.B; px[o + 1] = c.G; px[o + 2] = c.R; px[o + 3] = 255;
            }
        var bmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4);
        const double VW = 620;
        double VH = VW * H / W;
        var canvas = new Canvas { Width = VW, Height = VH };
        canvas.Children.Add(new Image { Source = bmp, Width = VW, Height = VH, Stretch = Stretch.Fill });
        RenderOptions.SetBitmapScalingMode(canvas.Children[0], BitmapScalingMode.Linear);
        foreach (var (_, lp) in s.LinkAt)
        {
            var pl = new Polyline { Stroke = Brushes.Black, StrokeThickness = 0.8 };
            foreach (var q in lp) pl.Points.Add(new Point((q.X - x0) / (x1 - x0) * VW, (y1 - q.Y) / (y1 - y0) * VH));
            canvas.Children.Add(pl);
        }
        // 범례
        var legend = new StackPanel { Background = Brushes.White, Margin = new Thickness(6) };
        legend.Children.Add(new TextBlock { Text = col + (EpaReports.Unit(s, col).Length > 0 ? " (" + EpaReports.Unit(s, col) + ")" : ""), FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 2, 4, 2), Foreground = EpaBrowser.Ink });
        for (int k = 0; k < 5; k++)
        {
            string label = k == 0 ? "< " + br[0].ToString("0.##", CultureInfo.InvariantCulture) : k == 4 ? "≥ " + br[3].ToString("0.##", CultureInfo.InvariantCulture) : br[k - 1].ToString("0.##", CultureInfo.InvariantCulture) + " ~ " + br[k].ToString("0.##", CultureInfo.InvariantCulture);
            legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 1, 4, 1), Children = { new Rectangle { Width = 14, Height = 12, Fill = new SolidColorBrush(Ramp[k]), Stroke = Brushes.Black, StrokeThickness = 0.5, Margin = new Thickness(0, 0, 6, 0) }, new TextBlock { Text = label, Foreground = EpaBrowser.Ink, FontSize = 11 } } });
        }
        Canvas.SetLeft(legend, 4); Canvas.SetTop(legend, 4); canvas.Children.Add(legend);
        string time = s.Res?.Out is { } oo ? EpaOutFile.Clock(oo.TimeOf(period)) + " Hrs" : "";
        var win = new Window { Title = "Contour Plot - " + col + " at " + time, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false, FontSize = 12, Content = canvas, Background = Brushes.White, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        AcadApp.ShowModelessWindow(win);
    }

    // ───────────────────────────────────────────────────────── Calibration
    private static readonly string[] CalibParams = { "Demand", "Head", "Pressure", "Quality", "Flow", "Velocity" };

    /// <summary>Project › Calibration Data — 값 종류마다 측정값 파일(줄마다 «이름 시각 값» · 이름을 비우면 앞 줄의 이름).</summary>
    internal static void CalibrationData()
    {
        var s = EpaMode.Current;
        if (s == null || PipeLog.Headless) return;
        var boxes = new Dictionary<string, TextBox>();
        var body = new StackPanel();
        foreach (string p in CalibParams)
        {
            var tb = new TextBox { Text = s.P.Calib.TryGetValue(p, out var f) ? f : "", Width = 300, Height = 24, Foreground = EpaBrowser.Ink };
            var browse = new Button { Content = "…", Width = 28, Height = 24, Margin = new Thickness(4, 0, 0, 0) };
            browse.Click += (_, _) => { var d = new Microsoft.Win32.OpenFileDialog { Title = "Calibration File — " + p, Filter = "Data files (*.dat;*.txt)|*.dat;*.txt|All files (*.*)|*.*" }; if (d.ShowDialog() == true) tb.Text = d.FileName; };
            boxes[p] = tb;
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var t = new TextBlock { Text = p, Width = 80, VerticalAlignment = VerticalAlignment.Center, Foreground = EpaBrowser.Ink };
            DockPanel.SetDock(t, Dock.Left); row.Children.Add(t);
            row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { tb, browse } });
            body.Children.Add(row);
        }
        body.Children.Add(new TextBlock { Text = "파일의 줄: «절점 · 관의 이름  시각(시간 또는 시:분)  측정값» — 이름을 비우면 앞 줄의 이름 · «;» 뒤는 메모", TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5, Margin = new Thickness(0, 8, 0, 0) });
        var w = new Window { Title = "Calibration Data", Width = 470, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)) };
        var ok = new Button { Content = "OK", Width = 76, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, Height = 24, IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(body);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { ok, cancel } });
        w.Content = root;
        if (AcadApp.ShowModalWindow(w) != true) return;
        s.P.Calib.Clear();
        foreach (var (p, tb) in boxes) if (tb.Text.Trim().Length > 0) s.P.Calib[p] = tb.Text.Trim();
        s.SaveDirty = true;
    }

    /// <summary>측정값 파일 읽기 → (이름 · 시각(초) · 값).</summary>
    internal static List<(string Id, int Time, double Value)> ReadCalib(string text)
    {
        var res = new List<(string, int, double)>();
        string last = "";
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw;
            int sc = line.IndexOf(';'); if (sc >= 0) line = line[..sc];
            if (line.Trim().Length == 0) continue;
            var t = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool named = t.Length >= 3;      // 낱말 셋 = 이름 · 시각 · 값 / 둘 = 시각 · 값(앞 줄의 이름) — 들여쓰기에 기대지 않는다(★검토 1203)
            if (named) last = t[0];
            int o = named ? 1 : 0;
            if (last.Length == 0 || t.Length < o + 2) continue;
            if (!double.TryParse(t[o + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) continue;
            res.Add((last, HydroInpExtras.Seconds(t[o]), v));
        }
        return res;
    }

    /// <summary>Report › Calibration — 측정값과 계산값을 견줌(자리마다 개수 · 평균 · 오차 + 전체 · 상관계수).</summary>
    internal static string CalibText(EpaMode.State s, string param, List<(string Id, int Time, double Value)> obs)
    {
        var o = s.Res!.Out!;
        bool node = param is "Demand" or "Head" or "Pressure" or "Quality";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($" Calibration Statistics for {param}").AppendLine();
        sb.AppendLine("                Num    Observed    Computed    Mean     RMS").AppendLine("  Location      Obs        Mean        Mean   Error   Error").AppendLine("  " + new string('-', 55));
        var allO = new List<double>(); var allC = new List<double>();
        foreach (var g in obs.GroupBy(q => q.Id))
        {
            var os = new List<double>(); var cs = new List<double>();
            var n = node ? s.Built!.Net.Node(g.Key) : null;
            var p = node ? null : s.Built!.Net.Pipes.FirstOrDefault(q => q.Id == g.Key);
            if (n == null && p == null) continue;
            foreach (var (_, time, value) in g)
            {
                // 가장 가까운 보고 시각의 계산값
                int period = o.ReportStep > 0 ? (int)Math.Round((double)(time - o.ReportStart) / o.ReportStep) : 0;
                if (period < 0 || period >= o.Periods) continue;      // 보고 범위 밖의 측정값은 견주지 않는다
                double? c = node ? EpaReports.NodeAt(s, n!, param, period) : EpaReports.LinkAt(s, p!, param, period);
                if (c == null) continue;
                os.Add(value); cs.Add(!node && param == "Flow" ? Math.Abs(c.Value) : c.Value);
            }
            if (os.Count == 0) continue;
            double me = os.Zip(cs, (a, b) => Math.Abs(a - b)).Average(), rms = Math.Sqrt(os.Zip(cs, (a, b) => (a - b) * (a - b)).Average());
            sb.AppendLine($"  {g.Key,-12}{os.Count,5}{os.Average(),12:0.00}{cs.Average(),12:0.00}{me,8:0.000}{rms,8:0.000}");
            allO.AddRange(os); allC.AddRange(cs);
        }
        sb.AppendLine("  " + new string('-', 55));
        if (allO.Count > 0)
        {
            double me = allO.Zip(allC, (a, b) => Math.Abs(a - b)).Average(), rms = Math.Sqrt(allO.Zip(allC, (a, b) => (a - b) * (a - b)).Average());
            sb.AppendLine($"  {"Network",-12}{allO.Count,5}{allO.Average(),12:0.00}{allC.Average(),12:0.00}{me,8:0.000}{rms,8:0.000}");
            double mo = allO.Average(), mc = allC.Average();
            double sxy = allO.Zip(allC, (a, b) => (a - mo) * (b - mc)).Sum(), sxx = allO.Sum(a => (a - mo) * (a - mo)), syy = allC.Sum(b => (b - mc) * (b - mc));
            sb.AppendLine().AppendLine($"  Correlation Between Means: {(sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0):0.000}");
        }
        else sb.AppendLine("  측정값과 맞는 절점 · 관이 없음");
        return sb.ToString();
    }

    internal static void CalibrationReport()
    {
        var s = EpaMode.Current;
        if (s?.Built == null || PipeLog.Headless) return;
        if (s.Res == null || !s.Res.Ok || s.Res.Out == null) { EpaMode.Send("DHEPASOON", new() { ["what"] = "해석 결과 없음 → 먼저 Run" }); return; }
        if (s.P.Calib.Count == 0) { EpaMode.Send("DHEPASOON", new() { ["what"] = "Calibration Report — 측정값 파일 없음 → Project › Calibration Data" }); return; }
        var sb = new System.Text.StringBuilder();
        foreach (var (param, file) in s.P.Calib)
        {
            try { sb.AppendLine(CalibText(s, param, ReadCalib(File.ReadAllText(file)))).AppendLine(); }
            catch (System.Exception ex) { sb.AppendLine($" {param}: 파일을 못 읽음 — {ex.Message}").AppendLine(); }
        }
        EpaTextWindow.View("Calibration Report", sb.ToString());
    }
}
