using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1202 «노선 그리기를 누르면 바로 수행하지 말고 별도 팝업 — 구경 · 관종을 고르고, 드롭박스는 두 번 눌러야 하니 구경별 단추를 세로로(50 ~ 1200),
///   그리고 나서 다른 구경 단추를 누르고 또 이어서 작업»]
/// 노선 그리기 창 — 띄운 채로 쓴다. 구경 단추를 누르면 그 구경 · 관종으로 노선 그리기가 시작된다(평면에 점을 찍고 Enter).
/// 끝나면 창은 그대로 — 다른 구경을 눌러 이어서 그린다. 그린 노선에는 구경 · 관재질 · 연장이 속성으로 들어간다.
/// </summary>
internal sealed class RouteDrawWindow : Window
{
    private static RouteDrawWindow? _open;
    private readonly TextBox _name = new() { Text = "관로", Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly RadioButton _di = new() { Content = "주철관", IsChecked = true, GroupName = "DhDrawMat", Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 14, 0) },
        _sp = new() { Content = "강관", GroupName = "DhDrawMat", Foreground = PipeUi.Ink };
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Button> _btns = new();

    internal static void ShowIt(string name)
    {
        if (_open != null) { try { _open.Activate(); return; } catch { _open = null; } }
        _open = new RouteDrawWindow(name);
        AcadApp.ShowModelessWindow(_open);
    }

    private RouteDrawWindow(string name)
    {
        Title = "노선 그리기";
        Width = 250; Height = 820; MinWidth = 220; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.WorkArea.Left + 60; Top = SystemParameters.WorkArea.Top + 80;
        if (!string.IsNullOrWhiteSpace(name)) _name.Text = name;

        var top = new StackPanel();
        top.Children.Add(PipeUi.Lab("노선 이름"));
        top.Children.Add(_name);
        var mat = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 8) };
        mat.Children.Add(_di); mat.Children.Add(_sp);
        top.Children.Add(PipeUi.Lab("관종"));
        top.Children.Add(mat);
        top.Children.Add(PipeUi.Lab("구경 — 누르면 그리기 시작"));

        var list = new StackPanel();
        foreach (int dn in PipeAttr.DnList)
        {
            var c = PipeAttr.RgbOf(dn);
            var row = new DockPanel();
            row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(c), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = "D" + dn, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = row, Height = 32, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 4), ToolTip = $"D{dn} 로 노선 그리기 — 평면에 점을 찍고 Enter 로 끝" };
            int d = dn;
            b.Click += (_, _) => Start(d, b);
            _btns.Add(b);
            list.Children.Add(b);
        }
        var body = new DockPanel { Margin = new Thickness(16, 12, 16, 8) };
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        body.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 4, 0, 0) });

        var close = PipeUi.Btn("닫기", "창 닫기", Close);
        PipeUi.Shell(this, "노선 그리기", null, body, _state, close);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _state.Text = "구경을 누르면 그리기 시작";
        Closed += (_, _) => _open = null;
    }

    private void Start(int dn, Button pressed)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        foreach (var b in _btns) b.BorderBrush = PipeUi.Line;
        pressed.BorderBrush = PipeUi.Accent;
        bool steel = _sp.IsChecked == true;
        _state.Text = $"D{dn} {(steel ? "강관" : "주철관")} — 평면에 점을 찍고 Enter 로 끝 · 끝나면 다른 구경을 눌러 이어서";
        PipeArgs.Set("DHPIPEDRAW", new Dictionary<string, string> { ["name"] = string.IsNullOrWhiteSpace(_name.Text) ? "관로" : _name.Text.Trim(), ["mat"] = steel ? "S" : "D", ["dn"] = dn.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        // 도면으로 초점을 넘겨야 찍을 수 있다
        try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        doc.SendStringToExecute("\u0003\u0003DHPIPEDRAW ", true, false, true);
    }
}
