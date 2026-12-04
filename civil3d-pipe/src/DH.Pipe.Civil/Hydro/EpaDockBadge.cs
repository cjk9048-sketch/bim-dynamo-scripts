using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1205 «연동중일때는 어찌보면 일반 캐드모드가 아닌거잖아 자동으로 끊어지고 — 연동중일땐 모형탭 좌측 상단에 «연동모드 작성중» 문구 ·
///   그 문구박스를 누르면 팝업으로 어떤 부분이 일반캐드와 다른지 설명»]
/// 도킹 EPANET 과 연동하는 동안 모형 탭 왼쪽 위(뷰 이름표 바로 아래)에 뜨는 작은 상자. 누르면 «일반 캐드와 다른 점» 창.
/// 보이는 때 = 연동 중 · 연동한 도면이 앞 · 모형 탭 · 캐드가 최소화 아님. 0.5초마다 도면 창 자리를 따라간다.
/// </summary>
internal static class EpaDockBadge
{
    private static Window? _w;
    private static DispatcherTimer? _t;
    private static (double, double) _at = (double.NaN, double.NaN);
    private static bool _hooked, _quitting;

    /// <summary>연동을 켜고 끌 때 부른다 — 켜져 있으면 따라가기 시작(끄면 다음 번에 숨고 멈춤).</summary>
    internal static void Update()
    {
        if (PipeLog.Headless) return;
        try
        {
            if (!_hooked)
            {
                _hooked = true;
                // 캐드가 꺼지기 시작하면 따라가기를 멈추고 창을 정말 닫는다(꺼지는 캐드의 설정 · 도면 창을 묻지 않게 — EpaBackground 1205 충돌과 같은 까닭)
                AcadApp.BeginQuit += (_, _) => { _quitting = true; _t?.Stop(); try { _w?.Close(); _ex?.Close(); } catch { } };
                AcadApp.QuitAborted += (_, _) => { _quitting = false; _w = null; if (EpaDockLink.Linked) _t?.Start(); };
            }
            if (_quitting) return;
            _t ??= MakeTimer();
            if (EpaDockLink.Linked) _t.Start();
            Tick();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 연동 표시 — " + ex.Message); }
    }

    private static DispatcherTimer MakeTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) => { try { Tick(); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 연동 표시 — " + ex.Message); t.Stop(); } };
        return t;
    }

    private static void Tick()
    {
        if (_quitting) { _t?.Stop(); return; }
        try { if (AcadApp.DocumentManager.Count == 0) { _w?.Hide(); return; } } catch { return; }
        bool show = false;
        (double Left, double Top, double Right)? box = null;
        if (EpaDockLink.Linked && EpaDockLink.Doc is { } doc && ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, doc))
        {
            bool model = true;
            try { model = Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE")) == 1; } catch { }
            bool minimized = false;
            try { minimized = AcadApp.MainWindow.WindowState == Autodesk.AutoCAD.Windows.Window.State.Minimized; } catch { }
            if (model && !minimized) { box = EpaLegend.DocBox(); show = box != null; }
        }
        if (!EpaDockLink.Linked) _t?.Stop();
        if (!show) { if (_w is { IsVisible: true }) _w.Hide(); return; }
        if (_w == null) { _w = Make(); AcadApp.ShowModelessWindow(_w); }
        else if (!_w.IsVisible) _w.Show();
        // 뷰 이름표([-][평면도][2D 와이어프레임]) 바로 아래 — 이름표를 가리지 않게
        var at = (box!.Value.Left + 8, box.Value.Top + 26);
        if (at != _at) { _w.Left = at.Item1; _w.Top = at.Item2; _at = at; }
    }

    private static Window Make()
    {
        var dot = new TextBlock { Text = "●", Foreground = PipeUi.Accent, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var text = new TextBlock { Text = "EPANET 연동 모드 작성 중", Foreground = PipeUi.Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var info = new TextBlock { Text = "  ⓘ 일반 캐드와 다른 점", Foreground = PipeUi.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 5, 12, 6), Children = { dot, text, info } };
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight,
            Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Content = row, Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "누르면 연동 모드가 일반 캐드와 다른 점", FontFamily = PipeUi.Font,
        };
        w.MouseLeftButtonUp += (_, _) => Explain();
        w.Closing += (_, e) => { if (_quitting) return; e.Cancel = true; w.Hide(); };      // 캐드가 꺼질 때는 정말 닫힘
        w.Closed += (_, _) => { if (ReferenceEquals(_w, w)) _w = null; };
        return w;
    }

    private static Window? _ex;

    /// <summary>«일반 캐드와 다른 점» 창.</summary>
    internal static void Explain()
    {
        if (PipeLog.Headless) return;
        try
        {
            if (_ex is { IsVisible: true }) { _ex.Activate(); return; }
            _ex = BuildExplain();
            AcadApp.ShowModelessWindow(_ex);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 연동 모드 설명 — " + ex.Message); }
    }

    /// <summary>«일반 캐드와 다른 점» 창을 만든다(띄우지는 않음 — 화면 밖 그리기 도구 uishot 도 씀).</summary>
    internal static Window BuildExplain()
    {
        {
            (string Head, string Body)[] items =
            {
                ("관 레이어에 그린 선 = 새 관", "PL · LINE 으로 그리면 1초 뒤 EPANET 관으로 들어감 · 관망의 관과 다른 레이어의 선은 안 들어감"),
                ("끝을 관 위에 놓으면 저절로 분기", "객체 스냅으로 기존 관 위에 끝을 놓으면 그 자리에서 관이 나뉘고 절점 생김 · 도면의 선은 안 잘림"),
                ("고치기 · 지우기도 바로 적용", "관 선을 옮기거나 지우면 EPANET 골격이 따라 바뀜 · 해석(Run)은 EPANET 에서 누를 때만"),
                ("고르면 양쪽이 같이", "도면에서 관을 고르면 EPANET 에서도 골라짐 · EPANET 에서 고르면 도면에 주황 강조"),
                ("OD «EPANET» = 관 속성", "관경 · 조도 · 부손실 · 상태 · 길이 · 설명을 OD 에서 고치면 EPANET 에 들어감 · Run 결과(유량 · 유속 · 압력)도 OD 에 적힘"),
                ("절점은 안 그림", "지반고 = 원지반(지표면)에서 저절로 · 원지반 없으면 사내 서버 등고선(사내망 · VPN 필요)"),
                ("되돌리기(U)", "연동 적용도 한 걸음으로 남음 → 그린 선까지 되돌리려면 U 한 번 더"),
                ("EPANET 창", "Network Map · Browser 는 자리 고정(Window › Arrange 로만) · 작업표시줄에 안 뜸"),
                ("일반 캐드로 돌아가기", "도킹 위 [● 연동 중 — 끊기] → 위 동작 모두 멈춤"),
            };
            var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };      // 오른쪽 여백 — 세로 스크롤 막대 자리에 글이 잘리지 않게
            foreach (var (head, body) in items)
            {
                var card = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                card.Children.Add(new TextBlock { Text = head, Foreground = PipeUi.Accent, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
                card.Children.Add(new TextBlock { Text = body, Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                list.Children.Add(card);
            }
            var w = new Window { Width = 560, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var close = new Button { Content = "닫기", IsCancel = true, IsDefault = true };
            close.Click += (_, _) => w.Close();
            // 바닥 왼쪽 글(빈 것이라도 주어야 단추가 오른쪽에 붙음 — PipeUi.Shell 의 바닥은 마지막 칸이 채움)
            var status = new TextBlock { Text = "연동을 끊으면 일반 캐드", Foreground = PipeUi.Sub, VerticalAlignment = VerticalAlignment.Center };
            PipeUi.Shell(w, "연동 모드", "일반 캐드와 다른 점", new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520 }, status, close);
            return w;
        }
    }

    /// <summary>표시 상자 창을 만든다(uishot 용).</summary>
    internal static Window BuildBadge() => Make();
}
