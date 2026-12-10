using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1210 «서버에서 노드 가져오기나 해외 가져오기 버튼에 로딩 줄을 넣고 불러지는 걸 기다릴 수 있게 — 지금은 멈췄다 떠서 멈춘 것 같아»]
/// 오래 걸리는 일(서버 · 해외 표고 받기 등) 동안 띄우는 작은 «받는 중» 창 — 움직이는 줄 + 지난 시간(초).
/// 그 일은 캐드의 화면 스레드에서 돌아 우리 창은 그동안 못 움직인다 → 이 창만 따로 스레드에서 띄워 줄이 계속 움직이게 한다.
/// 쓰기: using (new BusyBar(owner, "서버에서 절점 표고 수신 중")) { 오래 걸리는 일 }
/// </summary>
internal sealed class BusyBar : IDisposable
{
    private Dispatcher? _disp;
    private readonly ManualResetEventSlim _up = new(false);

    // ★[JACK 1210 «로딩창이 100 % 로 차는 게 아니고 그냥 슉슉 지나가는 창이야»] 일이 진행을 알려 주면(Stage · Report · Tick) 줄이 0 → 100 % 로 찬다.
    //   일하는 쪽(어느 스레드든)은 숫자만 적고, 이 창이 0.1초마다 읽어 그린다. 창이 없을 때 부르면 아무 일도 없다.
    private static int _done, _total;
    private static double _from, _to = 100;
    private static string _stage = "";
    /// <summary>지금부터 하는 일의 이름과 전체에서 차지하는 구간(% · 예: 0 ~ 70).</summary>
    internal static void Stage(string name, double from, double to) { _stage = name; _from = from; _to = to; Interlocked.Exchange(ref _done, 0); Interlocked.Exchange(ref _total, 0); }
    /// <summary>지금 일의 진행(끝낸 수 · 전체 수).</summary>
    internal static void Report(int done, int total) { Interlocked.Exchange(ref _total, Math.Max(0, total)); Interlocked.Exchange(ref _done, Math.Max(0, done)); }
    /// <summary>지금 일의 전체 수를 정하고 0 부터.</summary>
    internal static void Count(int total) { Interlocked.Exchange(ref _done, 0); Interlocked.Exchange(ref _total, Math.Max(0, total)); }
    /// <summary>하나 끝냄.</summary>
    internal static void Tick() => Interlocked.Increment(ref _done);
    private static double Percent()
    {
        int t = Volatile.Read(ref _total), d = Volatile.Read(ref _done);
        double part = t > 0 ? Math.Clamp((double)d / t, 0, 1) : 0;
        return Math.Clamp(_from + (_to - _from) * part, 0, 100);
    }

    internal BusyBar(Window? owner, string text)
    {
        Stage("", 0, 100);
        if (PipeLog.Headless) return;
        double cx = SystemParameters.PrimaryScreenWidth / 2, cy = SystemParameters.PrimaryScreenHeight / 2;
        try { if (owner != null && owner.IsVisible) { cx = owner.Left + owner.ActualWidth / 2; cy = owner.Top + owner.ActualHeight / 2; } } catch (Exception ignored) { PipeLog.Swallow(ignored); }
        var th = new Thread(() =>
        {
            try
            {
                var ink = new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xEF));
                var sub = new SolidColorBrush(Color.FromRgb(0x9A, 0xA6, 0xAE));
                var label = new TextBlock { Text = text + " …", Foreground = ink, FontSize = 13, FontWeight = FontWeights.SemiBold };
                var secs = new TextBlock { Text = "0초", Foreground = sub, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right };
                var bar = new ProgressBar { IsIndeterminate = false, Minimum = 0, Maximum = 100, Value = 0, Height = 8, Margin = new Thickness(0, 9, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x27, 0xC8, 0xE6)), Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x32)), BorderThickness = new Thickness(0) };
                var head = new DockPanel();
                DockPanel.SetDock(secs, Dock.Right); head.Children.Add(secs); head.Children.Add(label);
                var body = new StackPanel(); body.Children.Add(head); body.Children.Add(bar);
                var w = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Focusable = false,
                    Width = 380, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, Left = cx - 190, Top = cy - 36,
                    Content = new Border { Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x1E, 0x21)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x27, 0xC8, 0xE6)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 14), Child = body },
                };
                var began = DateTime.UtcNow;
                var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                double shown = 0;
                tick.Tick += (_, _) =>
                {
                    double p = Percent();
                    if (p > shown) shown = p;      // 줄은 뒤로 가지 않는다
                    bar.Value = shown;
                    string st = _stage;
                    label.Text = (st.Length > 0 ? st : text) + " …";
                    secs.Text = $"{shown:0} % · {(int)(DateTime.UtcNow - began).TotalSeconds}초";
                };
                tick.Start();
                _disp = Dispatcher.CurrentDispatcher;
                w.Show();
                _up.Set();
                Dispatcher.Run();
                try { w.Close(); } catch (Exception ignored) { PipeLog.Swallow(ignored); }
            }
            catch (Exception ex) { PipeLog.Line("[받는 중 창] " + ex.Message); _up.Set(); }
        }) { IsBackground = true, Name = "DH 받는 중 창" };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        _up.Wait(1500);
    }

    public void Dispose()
    {
        Stage("", 0, 100);
        try { _disp?.BeginInvokeShutdown(DispatcherPriority.Send); } catch (Exception ignored) { PipeLog.Swallow(ignored); }
        _disp = null;
    }
}
