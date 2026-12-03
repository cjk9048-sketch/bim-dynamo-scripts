using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «그 버튼을 누르면 팝업이 뜨고 임계점 · 최소점을 체크박스로 — 둘 다 할지 각각 할지 · 대상 관로 길이(디폴트 500 m)를 사용자가 · 확인 누르면 바로 실행»]
/// 관로 임계점 끊기의 설정 창.
/// </summary>
internal sealed class EpaCritWindow : Window
{
    internal sealed class Result { public bool High = true, Low = true; public double MinLen = 500; }

    private static readonly Result _last = new();      // 앞에 정한 것을 기억(세션 동안)

    /// <summary>창을 띄운다. 확인이면 정한 것, 아니면 null.</summary>
    internal static Result? ShowIt()
    {
        if (PipeLog.Headless) return null;
        var w = new EpaCritWindow();
        return EpaStyle.ShowModal(w) == true ? _last : null;
    }

    private EpaCritWindow()
    {
        Title = "관로 임계점 끊기"; Width = 300; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        var high = new CheckBox { Content = "임계점(가장 높은 점)", IsChecked = _last.High, Foreground = ink, Margin = new Thickness(0, 0, 0, 6) };
        var low = new CheckBox { Content = "최소점(가장 낮은 점)", IsChecked = _last.Low, Foreground = ink, Margin = new Thickness(0, 0, 0, 12) };
        var len = new TextBox { Text = _last.MinLen.ToString("0.###", CultureInfo.InvariantCulture), Width = 70, Height = 22, Foreground = ink, TextAlignment = TextAlignment.Right };
        len.GotKeyboardFocus += (_, _) => len.SelectAll();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = "대상 관로 길이", Foreground = ink, VerticalAlignment = VerticalAlignment.Center, Width = 100 });
        row.Children.Add(len);
        row.Children.Add(new TextBlock { Text = " m 초과", Foreground = ink, VerticalAlignment = VerticalAlignment.Center });
        var warn = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x30, 0x20)), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0) };
        var ok = new Button { Content = "확인", Width = 74, Height = 23, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", Width = 74, Height = 23, IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (high.IsChecked != true && low.IsChecked != true) { warn.Text = "임계점 · 최소점 가운데 하나는 골라야 함"; return; }
            if (!double.TryParse(len.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v < 0) { warn.Text = "길이 = 0 이상의 숫자"; return; }
            _last.High = high.IsChecked == true; _last.Low = low.IsChecked == true; _last.MinLen = v;
            DialogResult = true;
        };
        var root = new StackPanel { Margin = new Thickness(14) };
        root.Children.Add(high); root.Children.Add(low); root.Children.Add(row); root.Children.Add(warn);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, cancel } });
        Content = root;
    }
}
