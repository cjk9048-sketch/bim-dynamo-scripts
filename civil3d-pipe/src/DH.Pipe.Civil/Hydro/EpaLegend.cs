using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «범례 기능 작동 안 돼 — 도킹 팝업의 범례는 살려 두되 EPANET처럼 범례 창 띄워줘»]
/// EPANET 의 Node Legend · Link Legend — 모형 위에 떠 있는 작은 창(제목 = 보는 값 · 5색 + 경계 4개).
/// 끌어서 옮기고, 두 번 누르면 경계 값을 고친다(Legend Editor). 보기가 «No View»면 숨는다(EPANET 과 같다).
/// 켜고 끄기: 모형 빈 곳의 오른쪽 단추 › Node Legend · Link Legend / View › Legends.
/// </summary>
internal static class EpaLegend
{
    private static readonly Color[] Ramp = { Color.FromRgb(0, 0, 255), Color.FromRgb(0, 255, 255), Color.FromRgb(0, 255, 0), Color.FromRgb(255, 255, 0), Color.FromRgb(255, 0, 0) };
    private static Window? _node, _link;

    private static string Unit(EpaMode.State s, bool node, string view) => view switch
    {
        "Elevation" or "Head" or "Pressure" or "Length" => "m",
        "Base Demand" or "Demand" or "Flow" => s.P.Hydro.FlowUnits,
        "Diameter" => "mm", "Velocity" => "m/s", "Unit Headloss" => "m/km", _ => "",
    };

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref Pt p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr h);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct Rc { public int L, T, R, B; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rc r);

    /// <summary>지금 도면 창 안쪽의 화면 자리(WPF 단위 · 화면 배율 반영): 왼쪽 · 위 · 오른쪽. 못 재면 null.</summary>
    internal static (double Left, double Top, double Right)? DocBox()
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            IntPtr h = doc != null ? doc.Window.Handle : AcadApp.MainWindow.Handle;
            var pt = new Pt();
            if (!ClientToScreen(h, ref pt) || !GetClientRect(h, out var rc)) return null;
            double k = 96.0 / Math.Max(96u, GetDpiForWindow(h));
            return (pt.X * k, pt.Y * k, (pt.X + rc.R - rc.L) * k);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 도면 창 자리 — " + ex.Message); return null; }
    }

    /// <summary>
    /// ★[JACK 1203 스샷 «노드 범례랑 링크 범례가 겹쳐»] 관 범례는 절점 범례 바로 아래에 둔다 — 절점 범례의 실제 높이를 재서(값 줄 수 · 단위 줄에 따라 높이가 다르다).
    /// 사용자가 끌어 옮긴 뒤에는 건드리지 않는다(겹쳐 있을 때만 민다).
    /// </summary>
    private static void Unstack() => Place();

    private static bool _nodeMoved, _linkMoved;

    /// <summary>
    /// ★[JACK 1204 «아직도 노드와 링크 범례 최초 위치가 수정이 안 됨 — 노드 범례는 모형 탭 창의 좌측 맨 위(살짝 떨어뜨려) · 링크 범례는 노드 범례 바로 아래(살짝 떨어뜨려)»]
    /// 원인(으로 보임): 캐드의 «띄운 채 쓰는 창» 띄우기(ShowModelessWindow)가 창의 지난 자리를 기억했다가 띄울 때 되돌려 놓는다 — 만들 때 준 자리가 덮였다.
    /// → 띄운 «뒤에» 자리를 다시 준다: 절점 범례 = 도면 창 안쪽의 왼쪽 위에서 10 · 관 범례 = 절점 범례 바로 아래 8. 사용자가 끌어 옮긴 범례는 그 뒤로 안 건드린다(이번 실행 동안).
    /// </summary>
    private static void Place()
    {
        try
        {
            if (DocBox() is not { } box) return;
            const double pad = 10, gap = 8;
            bool nodeOn = _node is { IsVisible: true };
            if (nodeOn && !_nodeMoved) { _node!.Left = box.Left + pad; _node.Top = box.Top + pad; }
            if (_link is { IsVisible: true } l && !_linkMoved)
            {
                if (nodeOn && !_nodeMoved) { l.Left = _node!.Left; l.Top = _node.Top + _node.ActualHeight + gap; }
                else if (nodeOn) { l.Left = box.Left + pad; l.Top = box.Top + pad; if (l.Top < _node!.Top + _node.ActualHeight && _node.Top < l.Top + l.ActualHeight && l.Left < _node.Left + _node.ActualWidth && _node.Left < l.Left + l.ActualWidth) l.Top = _node.Top + _node.ActualHeight + gap; }
                else { l.Left = box.Left + pad; l.Top = box.Top + pad; }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 범례 자리 — " + ex.Message); }
    }

    private static Window Make(bool node)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight,
            Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), FontSize = 11.5,
            WindowStartupLocation = WindowStartupLocation.Manual, ToolTip = "끌어서 옮김 · 두 번 누르면 경계 값 고치기",
        };
        // ★[JACK 1203 스샷 «아무 위치에나 뜨는데 저 위치에 처음 뜨고 고정 · 드래그로 위치 변경»] 처음 자리 = 모형 화면의 왼쪽 위
        //   (절점 범례가 위 · 관 범례가 그 아래). 한 번 뜬 뒤에는 사용자가 끌어다 둔 자리에 그대로 있다.
        try
        {
            // ★[JACK 1203 «여전히 제 마음대로 아무 곳에»] 도면 창의 자리 값은 큰 창 «안에서의» 자리였다(화면 자리가 아님)
            //   → 도면 창 안쪽의 왼쪽 위 구석을 화면 자리로 바꿔 쓴다(배율이 100 % 가 아닌 화면도)
            if (DocBox() is { } box) { w.Left = box.Left + 12; w.Top = box.Top + (node ? 40 : 200); }
            else
            {
                // 도면 창의 자리를 못 쟀을 때도 둘이 같은 자리에 포개지지 않게(큰 창 기준)
                var mw = AcadApp.MainWindow.DeviceIndependentLocation;
                w.Left = mw.X + 330; w.Top = mw.Y + (node ? 220 : 380);
                PipeLog.Line("[EPANET] 범례 — 도면 창의 자리를 못 재서 큰 창 기준으로 둠");
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        w.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount >= 2) { Edit(node); e.Handled = true; return; }
            try { w.DragMove(); if (node) _nodeMoved = true; else _linkMoved = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        };
        w.Closing += (_, e) => { e.Cancel = true; w.Hide(); };
        return w;
    }

    private static void Fill(Window w, EpaMode.State s, bool node)
    {
        string view = node ? s.P.NodeView : s.P.LinkView;
        var br = s.P.LegendOf(node, view);
        var ink = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x28));
        var p = new StackPanel { Margin = new Thickness(6, 4, 8, 6) };
        p.Children.Add(new TextBlock { Text = view, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(0, 0, 0, 3) });
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        const double box = 18;
        var bar = new StackPanel();
        foreach (var c in Ramp) bar.Children.Add(new Rectangle { Width = 14, Height = box, Fill = new SolidColorBrush(c), Stroke = Brushes.Black, StrokeThickness = 0.5 });
        Grid.SetColumn(bar, 0); g.Children.Add(bar);
        // 경계 값은 색 칸 사이의 금 높이에
        var vals = new Canvas { Width = 62, Height = box * Ramp.Length };
        for (int i = 0; i < 4 && i < br.Length; i++)
        {
            var t = new TextBlock { Text = br[i].ToString("0.00", CultureInfo.InvariantCulture), Foreground = ink };
            Canvas.SetLeft(t, 5); Canvas.SetTop(t, box * (i + 1) - 8);
            vals.Children.Add(t);
        }
        Grid.SetColumn(vals, 1); g.Children.Add(vals);
        p.Children.Add(g);
        string u = Unit(s, node, view);
        if (u.Length > 0) p.Children.Add(new TextBlock { Text = u, Foreground = ink, Margin = new Thickness(0, 3, 0, 0) });
        w.Content = p;
    }

    /// <summary>지금 상태(보기 · 켬 여부 · 경계 값)에 맞춘다 — 보일 것은 띄우고 아닌 것은 숨긴다.</summary>
    internal static void Refresh()
    {
        if (PipeLog.Headless) return;
        try
        {
            var s = EpaMode.Current;
            One(ref _node, s, true); One(ref _link, s, false);
            // 크기가 정해진 뒤에 겹침을 푼다
            (_link ?? _node)?.Dispatcher.BeginInvoke(new Action(Unstack), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 범례 — " + ex.Message); }
    }

    private static void One(ref Window? w, EpaMode.State? s, bool node)
    {
        bool show = s != null && (node ? s.P.Map.NodeLegend : s.P.Map.LinkLegend) && (node ? s.P.NodeView : s.P.LinkView) != "No View";
        if (!show) { w?.Hide(); return; }
        w ??= Make(node);
        Fill(w, s!, node);
        if (!w.IsVisible)
        {
            EpaStyle.ShowModeless(w);
            // 캐드가 지난 자리를 되돌려 놓은 뒤에 우리 자리로(크기가 정해진 다음 한 번 더)
            Place();
            w.Dispatcher.BeginInvoke(new Action(Place), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>범례를 켜고 끈다(오른쪽 단추 메뉴 · View › Legends).</summary>
    internal static void Toggle(bool node)
    {
        var s = EpaMode.Current;
        if (s == null) return;
        if (node) s.P.Map.NodeLegend = !s.P.Map.NodeLegend; else s.P.Map.LinkLegend = !s.P.Map.LinkLegend;
        s.SaveDirty = true;
        Refresh();
        string view = node ? s.P.NodeView : s.P.LinkView;
        if ((node ? s.P.Map.NodeLegend : s.P.Map.LinkLegend) && view == "No View")
            EpaMode.Send("DHEPASOON", new() { ["what"] = (node ? "Node" : "Link") + " Legend — 켜짐. Browser 의 Map 탭에서 볼 값(Pressure · Flow …)을 고르면 범례가 뜸" });
    }

    internal static void CloseAll() { try { _node?.Hide(); _link?.Hide(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

    /// <summary>EPANET 의 Legend Editor — 경계 값 4개.</summary>
    internal static void Edit(bool node)
    {
        var s = EpaMode.Current;
        if (s == null) return;
        string view = node ? s.P.NodeView : s.P.LinkView;
        if (view == "No View") return;
        var br = s.P.LegendOf(node, view);
        var boxes = new TextBox[4];
        var p = new StackPanel { Margin = new Thickness(12) };
        p.Children.Add(new TextBlock { Text = view + (Unit(s, node, view).Length > 0 ? "  (" + Unit(s, node, view) + ")" : ""), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6), Foreground = EpaBrowser.Ink });
        for (int i = 0; i < 4; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new Rectangle { Width = 16, Height = 16, Fill = new SolidColorBrush(Ramp[i]), Stroke = Brushes.Black, StrokeThickness = 0.5, Margin = new Thickness(0, 0, 8, 0) });
            boxes[i] = new TextBox { Text = br[i].ToString("0.####", CultureInfo.InvariantCulture), Width = 90, Height = 24, Foreground = EpaBrowser.Ink };
            row.Children.Add(boxes[i]);
            p.Children.Add(row);
        }
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8), Children = { new Rectangle { Width = 16, Height = 16, Fill = new SolidColorBrush(Ramp[4]), Stroke = Brushes.Black, StrokeThickness = 0.5 } } });
        var w = new Window
        {
            Title = "Legend Editor", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontSize = 12,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
        };
        var ok = new Button { Content = "OK", Width = 70, Height = 24, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 70, Height = 24, IsCancel = true };
        ok.Click += (_, _) => w.DialogResult = true;
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        w.Content = p;
        if (EpaStyle.ShowModal(w) != true) return;
        var nv = new double[4];
        for (int i = 0; i < 4; i++) nv[i] = double.TryParse(boxes[i].Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : br[i];
        Array.Sort(nv);
        s.P.Legends[(node ? "N:" : "L:") + view] = nv;
        s.SaveDirty = true; s.DrawDirty = true;
        EpaMode.ReloadBrowser();
    }
}
