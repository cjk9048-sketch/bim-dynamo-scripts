using DH.Pipe.Core.Fitting;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

// PipePanel 의 한 부분: 화면 부품(이름표 · 칸 · 단추 · 카드) · 명령 보내기
internal sealed partial class PipePanel : UserControl
{
    private static TextBlock Status() => new() { TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, Margin = new Thickness(0, 2, 0, 4) };

    /// <summary>마우스를 올리면 그 장면 · 나가면 끝 그림에서 멈춤. only 를 주면 그 안에 있을 때만.</summary>
    private void HookDemo(FrameworkElement fe, string key, FrameworkElement? only = null)
    {
        (only ?? fe).MouseEnter += (_, _) => _demo.Play(key);
        (only ?? fe).MouseLeave += (_, _) => _demo.Idle();
    }

    // ---------------------------------------------------------------- 만들기 도우미
    private static void Send(string command, Dictionary<string, string>? args = null)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        // 창에서 보낸 명령은 명령줄에서 묻지 않는다 — 칸의 값(없으면 기본값)을 쓴다
        PipeArgs.Set(command, args ?? new Dictionary<string, string>());
        // ESC 두 번(돌던 명령 끊기) + 명령. "\x03" 은 뒤 글자를 16진으로 먹으므로 \u0003 으로 쓴다.
        doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
        // ★[JACK 1203 «각 맞춤 후 되돌리기 Ctrl+Z 가 안 돼»] 단추를 누른 뒤 글쇠가 도킹 창에 머물러 Ctrl+Z 가 캐드로 안 갔다 → 도면으로 돌려준다
        try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static Dictionary<string, string> D(params (string Key, string Value)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v ?? "";
        return d;
    }

    private static TextBlock Lab(string t) => new() { Text = t, Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 6) };

    private static TextBlock Head(string t) => new() { Text = t, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 4) };

    private static TextBox Txt(string text, double width) => new()
    {
        Text = text, Width = width, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6),
    };

    private static ComboBox Pick(double width, params string[] items)
    {
        var c = new ComboBox { MinWidth = width, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
        foreach (string i in items) c.Items.Add(i);
        if (items.Length > 0) c.SelectedIndex = 0;
        return c;
    }

    /// <summary>관경 — 흔한 호칭경을 고르거나 직접 넣는다.</summary>
    private static ComboBox DnPick(string start = "300")
    {
        var c = new ComboBox { IsEditable = true, Width = 66, Height = 26, Margin = new Thickness(0, 0, 4, 6) };
        foreach (int d in new[] { 80, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200, 1350, 1500 }) c.Items.Add(d.ToString(CultureInfo.InvariantCulture));
        c.Text = start;
        c.Loaded += (_, _) => { if (string.IsNullOrEmpty(c.Text)) c.Text = start; };
        return c;
    }

    private static WrapPanel Row(params UIElement[] items)
    {
        var w = new WrapPanel();
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private static StackPanel Btns(params Button[] buttons)
    {
        var w = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var b in buttons) w.Children.Add(b);
        return w;
    }

    private static ScrollViewer Scroll(StackPanel list, double maxHeight) => new()
    {
        Content = list, MaxHeight = maxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 2),
    };

    /// <summary>
    /// 칸의 값을 명령에 넘기는 단추 — 한 줄을 다 채운다(왼쪽 그림 + 이름 · 오른쪽에 «⌖ 다음에 도면에서 할 일» 또는 ›).
    /// primary = 그 카드의 주된 일(부지정지의 큰 동작 단추 모양) · send = false 면 누름을 부르는 쪽이 따로 잇는다.
    /// </summary>
    private Button A(string text, string command, string tip, Func<Dictionary<string, string>>? args = null, string? pick = null, bool primary = false, bool send = true, string? demo = null)
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        if (IconOf.TryGetValue(command, out string? icon))
            try { left.Children.Add(new Image { Source = PipeIcons.Glyph(icon, 18), Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (command == "DHPIPEPROFILE") { _profText.FontSize = 13; _profText.FontWeight = FontWeights.SemiBold; left.Children.Add(_profText); }
        else left.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
        var right = new TextBlock
        {
            Text = pick != null ? "⌖ " + pick : "›", FontSize = pick != null ? 11 : 18, Opacity = pick != null ? 0.7 : 0.45,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, pick != null ? 0 : -2, 0, 0),
        };
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(right);
        body.Children.Add(left);
        var b = new Button
        {
            Content = body, MinHeight = 36, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(primary ? 14 : 10, 5, 10, 5),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
        };
        // 단추 모양표가 알맹이를 가운데 두므로 알맹이 폭을 단추 폭에 맞춘다(부지정지 Big 단추와 같은 길)
        b.SizeChanged += (_, _) => { try { body.Width = Math.Max(0, b.ActualWidth - b.Padding.Left - b.Padding.Right - 4); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        if (!string.IsNullOrEmpty(tip)) b.ToolTip = tip + $" ({command})";
        if (primary) _primary.Add(b);
        if (demo != null) HookDemo(b, demo);
        _byName[text] = b;
        if (send) b.Click += (_, _) => Send(command, args?.Invoke());
        return b;
    }

    /// <summary>목록 한 줄 + 오른쪽 ✕(그 줄 지우기).</summary>
    private static DockPanel DelRow(string text, string command, Dictionary<string, string> args, string tip)
    {
        var x = new Button { Content = "✕", Width = 24, Height = 22, Padding = new Thickness(0), ToolTip = tip };
        x.Click += (_, _) => Send(command, args);
        var d = new DockPanel { Margin = new Thickness(0, 1, 2, 1) };
        DockPanel.SetDock(x, Dock.Right);
        d.Children.Add(x);
        d.Children.Add(new TextBlock { Text = text, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return d;
    }

    /// <summary>«모두 지우기» — 한 번 더 눌러야 간다.</summary>
    private static Button ClearAll(string command, Dictionary<string, string> args)
    {
        var b = new Button { Content = "모두 지우기", Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 2, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        DateTime at = DateTime.MinValue;
        b.Click += (_, _) =>
        {
            if ((DateTime.UtcNow - at).TotalSeconds > 5) { at = DateTime.UtcNow; b.Content = "모두 지움 — 한 번 더"; return; }
            Send(command, args);
        };
        return b;
    }

    private Button B(string text, string command, string tip) => A(text, command, tip);

    /// <summary>카드 — 흰 바탕 둥근 모서리 · 제목 앞에 강조색 막대(부지정지 지층 창과 같은 꼴). 단추는 한 줄에 하나씩.</summary>
    private static Border Card(string title, UIElement body, params Button[] buttons)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new Border { Background = DhBrand.Brand, Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 7, 1) });
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center });
        var sp = new StackPanel();
        sp.Children.Add(head);
        sp.Children.Add(body);
        if (buttons.Length > 0) sp.Children.Add(Btns(buttons));
        return new Border
        {
            Background = DhBrand.Card, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 10, 5), Margin = new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    private static void PipeCommands_Say(string text) => Commands.PipeCommands.Say(text);
}
