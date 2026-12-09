using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DH.Pipe.Core.Geom;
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
                AcadApp.BeginQuit += (_, _) => { _quitting = true; _t?.Stop(); try { _w?.Close(); _ex?.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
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
            try { model = Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE")) == 1; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            bool minimized = false;
            try { minimized = AcadApp.MainWindow.WindowState == Autodesk.AutoCAD.Windows.Window.State.Minimized; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (model && !minimized) { box = EpaLegend.DocBox(); show = box != null; }
        }
        if (!EpaDockLink.Linked) _t?.Stop();
        if (!show) { if (_w is { IsVisible: true }) _w.Hide(); return; }
        if (_w == null) { _w = Make(); AcadApp.ShowModelessWindow(_w); }
        else if (!_w.IsVisible) _w.Show();
        // 뷰 이름표([-][평면도][2D 와이어프레임]) 바로 아래 — 이름표를 가리지 않게
        var at = (box!.Value.Left + 8, box.Value.Top + 26);
        if (at != _at) { _w.Left = at.Item1; _w.Top = at.Item2; _at = at; }
        // ★[JACK 1205 교차처리 설계기준 «표시·경고만» · «OSNAP 쪽도 확인»] 확인할 곳 · 객체 스냅 상태를 상자에 · 열린 설명 창도 새로
        var c = Now();
        if (_warn != null)
        {
            string wt = Short(c);
            if (_warn.Text != wt) { _warn.Text = wt; _warn.Visibility = wt.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }
        if (_ex is { IsVisible: true } && _checks != null && c.Key != _exKey) FillChecks(_checks);
    }

    private static TextBlock? _warn;

    /// <summary>지금 확인할 것 — 객체 스냅 상태 · 안 닿은 끝 · 안 이은 끝 · 공급 점과 안 이어진 관 · 보낸 차례(엇갈림은 안 알림 — JACK 1205 «상하월은 표시하지 마»).</summary>
    private sealed record Checks(int Snap, int Mode, bool NoSrc, List<P2> Loose, List<P2> Touch, List<P2> Cut, int Ver, double Tol = 0.01, double Gap = 1.0)
    {
        public string Key => Ver + ":" + Mode;
    }
    private static Checks? _sample;      // 화면 밖 그리기(uishot)의 시범 값

    /// <summary>
    /// 지금 값. 화면 밖 그리기 도구(uishot)는 AutoCAD 없이 돌아 시스템 변수 · EpaDockLink 를 못 읽는다(부르는 순간 어셈블리 못 찾음)
    /// → 읽기를 따로 감싸 빈 값으로(Civil 안에서는 늘 읽힘).
    /// </summary>
    private static Checks Now()
    {
        if (_sample != null) return _sample;
        int snap, mode;
        try { snap = SnapState(out mode); } catch { snap = 0; mode = -1; }
        try { return Read(snap, mode); } catch { return new(snap, mode, false, new(), new(), new(), 0); }
        static Checks Read(int s, int m) => new(s, m, EpaDockLink.WarnNoSource, EpaDockLink.WarnLoose, EpaDockLink.WarnTouch, EpaDockLink.WarnCut, EpaDockLink.WarnVer, EpaDockLink.WarnTol, EpaDockLink.WarnGap);
    }

    private static Window Make()
    {
        var dot = new TextBlock { Text = "●", Foreground = PipeUi.Accent, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var text = new TextBlock { Text = "EPANET 연동 모드 작성 중", Foreground = PipeUi.Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var warn = new TextBlock { Foreground = PipeUi.Warn, FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Visibility = Visibility.Collapsed };
        _warn = warn;
        var info = new TextBlock { Text = "  ⓘ 일반 캐드와 다른 점", Foreground = PipeUi.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 5, 12, 6), Children = { dot, text, warn, info } };
        var w = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, SizeToContent = SizeToContent.WidthAndHeight,
            Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Content = row, Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "누르면 확인할 곳 · 연동 모드가 일반 캐드와 다른 점", FontFamily = PipeUi.Font,
        };
        w.MouseLeftButtonUp += (_, _) => Explain();
        w.Closing += (_, e) => { if (_quitting) return; e.Cancel = true; w.Hide(); };      // 캐드가 꺼질 때는 정말 닫힘
        w.Closed += (_, _) => { if (ReferenceEquals(_w, w)) _w = null; };
        return w;
    }

    // ───────────────────────────────────────────────────────── 객체 스냅(OSNAP)
    // ★[JACK 1205 «OSNAP 쪽도 확인»] 연동 중 분기는 끝이 관에서 오차범위(1 cm) 안일 때만 생긴다 — 눈대중으로 놓은 끝은 안 이어진다.
    //   관 가운데에 끝을 놓는 스냅 = 근처점 · 교차점 · 직교 · 중간점(끝점 스냅은 관의 끝 · 꺾인 점에만). 사용자의 스냅 설정은 저절로 안 바꾼다([스냅 켜기]를 누를 때만).
    private const int SnapOff = 16384, OnPipe = 2 | 32 | 128 | 512, Wanted = 1 | 32 | 128 | 512;

    /// <summary>객체 스냅 상태 — 0 = 좋음 · 1 = 꺼짐(F3 · 고른 것 없음) · 2 = 켜졌지만 관 가운데에 놓는 스냅이 없음.</summary>
    internal static int SnapState(out int mode)
    {
        mode = -1;
        try { mode = Convert.ToInt32(AcadApp.GetSystemVariable("OSMODE")); } catch { return 0; }
        if (mode == 0 || (mode & SnapOff) != 0) return 1;
        return (mode & OnPipe) == 0 ? 2 : 0;
    }

    private static string SnapNames(int mode)
    {
        var names = new List<string>();
        foreach (var (bit, name) in new[] { (1, "끝점"), (2, "중간점"), (32, "교차점"), (128, "직교"), (512, "근처점"), (2048, "가상 교차점") })
            if ((mode & bit) != 0) names.Add(name);
        return string.Join(" · ", names);
    }

    /// <summary>끝점 · 교차점 · 직교 · 근처점을 켠다(다른 스냅은 그대로) — 설명 창의 [스냅 켜기]를 누를 때만.</summary>
    private static void TurnOnSnap(int mode)
    {
        try
        {
            int now = ((mode < 0 ? 0 : mode) & ~SnapOff) | Wanted;
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            using (doc?.LockDocument()) AcadApp.SetSystemVariable("OSMODE", now);
            PipeLog.Line($"[EPANET 도킹] 객체 스냅 켬 — OSMODE {mode} → {now}");
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 객체 스냅 켜기 — " + ex.Message); }
    }

    /// <summary>표시 상자에 붙는 짧은 경고(없으면 "").</summary>
    private static string Short(Checks c)
    {
        var parts = new List<string>();
        if (c.Snap == 1) parts.Add("스냅 꺼짐");
        else if (c.Snap == 2) parts.Add("관 가운데 스냅 없음");
        if (c.NoSrc) parts.Add("공급 점 없음");
        if (c.Loose.Count > 0) parts.Add($"안 닿은 끝 {c.Loose.Count:N0}");
        if (c.Touch.Count > 0) parts.Add($"안 이은 끝 {c.Touch.Count:N0}");
        if (c.Cut.Count > 0) parts.Add($"안 이어진 관 {c.Cut.Count:N0}");
        return parts.Count == 0 ? "" : "⚠ " + string.Join(" · ", parts);
    }

    // ───────────────────────────────────────────────────────── 설명 창
    private static Window? _ex;
    private static StackPanel? _checks;
    private static string _exKey = "";

    /// <summary>«확인할 곳 · 일반 캐드와 다른 점» 창.</summary>
    internal static void Explain()
    {
        if (PipeLog.Headless) return;
        try
        {
            if (_ex is { IsVisible: true }) { if (_checks != null) FillChecks(_checks); _ex.Activate(); return; }
            _ex = BuildExplain();
            AcadApp.ShowModelessWindow(_ex);
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 연동 모드 설명 — " + ex.Message); }
    }

    private static DockPanel CheckRow(string text, bool warn, Button? btn)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        if (btn != null) { DockPanel.SetDock(btn, Dock.Right); btn.Margin = new Thickness(10, 0, 0, 0); btn.Padding = new Thickness(10, 2, 10, 2); btn.VerticalAlignment = VerticalAlignment.Top; row.Children.Add(btn); }
        row.Children.Add(new TextBlock { Text = text, Foreground = warn ? PipeUi.Warn : PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>«지금 확인할 곳» — 객체 스냅 · 안 닿은 끝 · 안 이은 끝 · 공급 점과 안 이어진 관. [보기 ▶] 는 누를 때마다 다음 자리로.</summary>
    private static void FillChecks(StackPanel host)
    {
        var c = Now();
        int snap = c.Snap, mode = c.Mode;
        _exKey = c.Key;
        host.Children.Clear();
        host.Children.Add(new TextBlock { Text = "지금 확인할 곳", Foreground = PipeUi.Accent, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        Button? on = null;
        if (snap != 0) { on = new Button { Content = "스냅 켜기", ToolTip = "끝점 · 교차점 · 직교 · 근처점을 켬(다른 스냅은 그대로)" }; on.Click += (_, _) => { TurnOnSnap(mode); FillChecks(host); }; }
        host.Children.Add(CheckRow(snap == 0 ? $"객체 스냅 켜짐 — {SnapNames(mode)}"
            : snap == 1 ? $"객체 스냅 꺼짐(F3) — 끝을 관 위에 정확히 놓지 못하면 분기가 안 생김(관에서 {Len(c.Tol)} 안이어야 이어짐)"
            : "관 가운데에 붙는 스냅(근처점 · 교차점 · 직교 · 중간점)이 없음 — 끝점 스냅만으로는 관 가운데에 분기 못 함", snap != 0, on));
        void Add(List<P2> pts, string text)
        {
            if (pts.Count == 0) return;
            int k = 0;
            var go = new Button { Content = "보기 ▶", ToolTip = "누를 때마다 다음 자리로(화면 가운데 · 높이 30 m)" };
            go.Click += (_, _) => { if (pts.Count == 0) return; EpaDockLink.ShowAt(pts[k % pts.Count]); k++; };
            host.Children.Add(CheckRow(text, true, go));
        }
        if (c.NoSrc) host.Children.Add(CheckRow("공급 점(배수지 · 물탱크)이 없음 — EPANET 해석(Run)이 안 되고, 공급 점과 안 이어진 관도 셀 수 없음 · 공급 점은 [신설관 수리검토 작성기]의 [공급 점 찍기]로", true, null));
        Add(c.Loose, $"안 닿은 끝 {c.Loose.Count:N0}곳 — 관 곁({Len(c.Gap)} 안)인데 안 닿은 막힌 끝 · 스냅이 안 걸린 것 같음(빨간 원) · 이을 곳이면 끝을 스냅으로 관 위에");
        Add(c.Touch, $"닿았지만 안 이은 끝 {c.Touch.Count:N0}곳 — 관 가운데에 닿았는데 자동 분할이 꺼져 안 나뉨(하늘색 원) · 이을 곳이면 도킹 위 [자동 분할] 을 켜거나 그 자리에서 관을 끊기");
        if (c.Cut.Count > 0)
        {
            // ★[JACK 1207 «누르면 그 안 이어진 덩어리 전체가 가시적이게»] 누를 때마다 다음 덩어리(큰 것부터) — 덩어리 전체가 화면에 들어오고 굵은 자홍 선
            int kc = 0;
            var goCut = new Button { Content = "보기 ▶", ToolTip = "누를 때마다 다음 덩어리로(큰 것부터) — 덩어리 전체가 화면에 들어오고 굵은 자홍 선으로 보임" };
            goCut.Click += (_, _) => { EpaDockLink.ShowCutGroup(kc); kc++; };
            // ★[JACK 1207 «덩어리 그룹을 그룹별로 색상으로»] 모든 덩어리를 덩어리마다 다른 색으로(켜고 끄기)
            var colors = new Button { Content = EpaDockLink.CutColorsOn ? "덩어리 색 끄기" : "덩어리 색 보기", ToolTip = "안 이어진 덩어리를 모두 덩어리마다 다른 색 굵은 선으로 — 색이 바뀌는 자리가 끊긴 자리(확대해서 확인)" };
            colors.Click += (_, _) => { EpaDockLink.ToggleCutColors(); colors.Content = EpaDockLink.CutColorsOn ? "덩어리 색 끄기" : "덩어리 색 보기"; };
            host.Children.Add(CheckRow("안 이어진 덩어리를 덩어리마다 다른 색으로 — 색이 바뀌는 자리 = 끊긴 자리", true, colors));
            host.Children.Add(CheckRow($"공급 점과 안 이어진 관 {c.Cut.Count:N0}개 — 배수지 · 탱크에 안 닿음(연동 중엔 EPANET 에도 가고 해석하면 끊긴 곳에서 오류 — EPANET 과 같음)", true, goCut));
        }
        if (snap == 0 && !c.NoSrc && c.Loose.Count + c.Touch.Count + c.Cut.Count == 0)
            host.Children.Add(new TextBlock { Text = "확인할 곳 없음", Foreground = PipeUi.Sub, FontSize = 12 });
    }

    /// <summary>화면 밖 그리기(uishot)용 — 시범 값(스냅 꺼짐 · 안 닿은 끝 1 · 안 이은 끝 1 · 안 이어진 관 3)으로 상자 · 설명 창.</summary>
    private static Checks Sample() => new(1, 16384 | 1 | 512, false, new() { new(2, 2) }, new() { new(6, 6) }, new() { new(3, 3), new(4, 4), new(5, 5) }, 0);
    internal static Window BuildBadgeSample()
    {
        var w = Make();
        _warn!.Text = Short(Sample()); _warn.Visibility = Visibility.Visible;
        return w;
    }
    internal static Window BuildExplainSample()
    {
        _sample = Sample();
        try { return BuildExplain(); } finally { _sample = null; }
    }

    /// <summary>길이 글(1 m 넘으면 m · 1 cm 넘으면 cm · 아니면 mm) — 오차범위 · 보정범위를 바꾸면 안내 글도 그 값(검토 1205).</summary>
    private static string Len(double m) => m >= 1 ? $"{m:0.##} m" : m >= 0.01 ? $"{m * 100:0.#} cm" : $"{m * 1000:0.#} mm";

    /// <summary>«확인할 곳 · 일반 캐드와 다른 점» 창을 만든다(띄우지는 않음 — 화면 밖 그리기 도구 uishot 도 씀).</summary>
    internal static Window BuildExplain()
    {
        {
            var now = Now();
            (string Head, string Body)[] items =
            {
                ("관 레이어에 그린 선 = 새 관", "PL · LINE 으로 그리면 1초 뒤 EPANET 관으로 들어감 · 관망의 관과 다른 레이어의 선은 안 들어감"),
                ("끝을 관 위에 놓으면 저절로 분기", $"객체 스냅(근처점 · 교차점 · 직교 · 끝점)으로 기존 관 위에 끝을 놓으면 그 자리에서 관이 나뉘고 절점 생김(도킹 위 [자동 분할 켬]일 때 — 끄면 캐드처럼 안 나눔) · 도면의 선은 안 잘림 · 스냅 없이 놓아 관에서 {Len(now.Tol)} 넘게 떨어진 끝은 안 이어짐(빨간 원)"),
                ("가운데끼리 엇갈린 관은 안 이어짐", "평면에서 겹쳐 보여도 상월 · 하월로 봄(따로 표시 안 함) · 진짜 십자 접합이면 지나가는 선을 교차점에서 끊기(BREAKATPOINT + 교차점 스냅) → 네 관이 한 절점에"),
                ("고치기 · 지우기도 바로 적용", "관 선을 옮기거나 지우면 EPANET 골격이 따라 바뀜 · 해석(Run)은 EPANET 에서 누를 때만"),
                ("고르면 양쪽이 같이", "도면에서 관을 고르면 EPANET 에서도 골라짐 · EPANET 에서 고르면 도면에 주황 강조"),
                ("OD «EPANET» = 관 속성", "관경 · 조도 · 부손실 · 상태 · 길이 · 설명을 OD 에서 고치면 EPANET 에 들어감 · Run 결과(유량 · 유속 · 압력)도 OD 에 적힘"),
                ("절점은 안 그림", "지반고 = 원지반(지표면)에서 저절로 · 원지반 없으면 사내 서버 등고선(사내망 · VPN 필요)"),
                ("되돌리기(U)", "연동 적용도 한 걸음으로 남음 → 그린 선까지 되돌리려면 U 한 번 더"),
                ("EPANET 창", "Network Map · Browser 는 자리 고정(Window › Arrange 로만) · 작업표시줄에 안 뜸"),
                ("일반 캐드로 돌아가기", "도킹 위 [● 연동 중 — 끊기] → 위 동작 모두 멈춤"),
            };
            var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };      // 오른쪽 여백 — 세로 스크롤 막대 자리에 글이 잘리지 않게
            // 맨 위 = 지금 확인할 곳(스냅 · 엇갈림 · 안 닿은 끝 · 안 이어진 관) — 보낼 때마다 · 스냅을 바꾸면 새로(Tick)
            _checks = new StackPanel();
            FillChecks(_checks);
            list.Children.Add(new Border { Child = _checks, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 8), Margin = new Thickness(0, 0, 0, 12) });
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
            PipeUi.Shell(w, "연동 모드", "확인할 곳 · 일반 캐드와 다른 점", new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520 }, status, close);
            return w;
        }
    }

    /// <summary>표시 상자 창을 만든다(uishot 용).</summary>
    internal static Window BuildBadge() => Make();
}
