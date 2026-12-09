using System.Windows;
using System.Windows.Controls;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Windows;
using DH.Grading.Civil;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// 도킹 창 «DH 관로»를 연다(오른쪽 도킹 — 부지정지 DhDock).
/// GUID 를 주지 않는다 — 주면 AutoCAD 가 다음 시작 때 창을 제멋대로 되살린다(부지정지 0831).
/// </summary>
internal static class PipePalette
{
    private const string Title = "DH 관로";
    private static PaletteSet? _ps;
    private static PipePanel? _panel;
    private static bool _pending;
    private static bool _hooked;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>화면 배율(125 % → 1.25). 도킹 창 크기는 화면 점(px)이고 안의 WPF 는 배율이 먹은 단위라, 안 곱하면 배율이 큰 화면에서 창이 좁아 오른쪽이 잘린다.</summary>
    private static double Scale()
    {
        try { return Math.Clamp(GetDpiForSystem() / 96.0, 1.0, 4.0); } catch { return 1.0; }
    }

    internal static void Show()
    {
        if (PipeLog.Headless) return;
        // ★[JACK 1130] 단계를 고르는 큰 창은 없앴다 — DHPIPE 는 평면도 창을 연다
        if (PipeStage.PlanOnly) { ShowWindow(PipeStage.IsShown(PipeStage.Current) ? PipeStage.Current : PipeStage.Plan); return; }
        double k = Scale();
        if (_ps == null)
        {
            _panel = new PipePanel();
            _ps = new PaletteSet(Title)
            {
                Style = PaletteSetStyles.ShowPropertiesMenu | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton,
                DockEnabled = DockSides.Left | DockSides.Right,
                // 최소 크기에는 배율을 안 곱한다(창 크기 단위가 이미 배율을 먹는 판이면 줄일 수 없게 되므로 — 처음 크기만 맞춘다)
                MinimumSize = new System.Drawing.Size(PipePanel.PanelWidth - 40, 420),
            };
            _ps.AddVisual(Title, DockClose.Wrap(_panel, () => _ps));
            try { _ps.Size = new System.Drawing.Size((int)(PipePanel.PanelWidth * k), (int)(780 * k)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        if (!_hooked)
        {
            _hooked = true;
            try { AcadApp.DocumentManager.DocumentActivated += (_, _) => RefreshSoon(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        HookErase();
        DhDock.ShowRight(_ps, Title, (int)(PipePanel.PanelWidth * k));
        RefreshSoon();
    }

    /// <summary>따로 뜨는 창(평면 창 · 지장물 창 …) — 단계마다 하나.</summary>
    private static readonly Dictionary<int, (PaletteSet Ps, PipePanel Panel)> _wins = new();

    /// <summary>그 단계만 보이는 따로 뜨는 도킹 창을 연다(JACK 1130 «평면 창 · 지장물 창은 별도의 도킹 팝업창»).</summary>
    internal static void ShowWindow(int stage)
    {
        if (PipeLog.Headless) return;
        double k = Scale();
        string title = "DH 관로 " + PipeStage.Short[stage];
        if (!_wins.TryGetValue(stage, out var w))
        {
            var panel = new PipePanel(stage);
            var ps = new PaletteSet(title)
            {
                Style = PaletteSetStyles.ShowPropertiesMenu | PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton,
                DockEnabled = DockSides.Left | DockSides.Right,
                MinimumSize = new System.Drawing.Size(PipePanel.PanelWidth - 40, 420),
            };
            ps.AddVisual(title, DockClose.Wrap(panel, () => ps));
            try { ps.Size = new System.Drawing.Size((int)(PipePanel.PanelWidth * k), (int)(780 * k)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            w = (ps, panel);
            _wins[stage] = w;
        }
        if (!_hooked)
        {
            _hooked = true;
            try { AcadApp.DocumentManager.DocumentActivated += (_, _) => RefreshSoon(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        HookErase();
        try { if (AcadApp.DocumentManager.MdiActiveDocument is { } wd) ProfileMarks.Watch(wd); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        DhDock.ShowRight(w.Ps, title, (int)(PipePanel.PanelWidth * k));
        RefreshSoon();
    }

    private static readonly HashSet<IntPtr> _eraseHooked = new();

    /// <summary>
    /// 지우기 · 되돌리기 뒤에 창을 다시 읽게 한다 — 사용자가 노선(선형)을 그냥 지웠을 때 남은 평면 표시를 정리하는 계기(JACK 1130 «노선을 지워도 측점이 안 지워져»).
    /// 도면마다 한 번 건다.
    /// </summary>
    private static void HookErase()
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null || !_eraseHooked.Add(doc.UnmanagedObject)) return;
            doc.CommandEnded += (_, e) =>
            {
                string c = (e.GlobalCommandName ?? "").ToUpperInvariant();
                if (c is "ERASE" or "U" or "UNDO" or "REDO" or "MREDO" or "OOPS" or "CUTCLIP") RefreshSoon();
            };
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 지우기 지켜보기 실패 — " + ex.Message); }
    }

    /// <summary>그 단계의 창을 연다 — 평면 · 지장물은 따로 뜨는 창 · 나머지는 «DH 관로» 창.</summary>
    internal static void ShowFor(int stage)
    {
        ShowWindow(PipeStage.IsShown(stage) ? stage : PipeStage.Plan);
    }

    /// <summary>창의 그 이름 단추를 누른다(리본 단추가 부른다 — 값은 창의 칸에서 읽는다).</summary>
    internal static void Fire(string name, int stage = -1)
    {
        try
        {
            if (stage >= 0 && _wins.TryGetValue(stage, out var w)) w.Panel.Fire(name);
            else _panel?.Fire(name);
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 단추 " + name + " — " + ex.Message); }
    }

    /// <summary>명령이 끝난 뒤(다음 한가한 때) 창을 다시 읽는다.</summary>
    internal static void RefreshSoon()
    {
        if ((_ps == null || _panel == null) && _wins.Count == 0) return;
        HookErase();
        if (_pending) return;
        _pending = true;
        AcadApp.Idle += OnIdle;
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        AcadApp.Idle -= OnIdle;
        _pending = false;
        try { if (_ps != null && _ps.Visible) _panel?.Refresh(); } catch (System.Exception ex) { PipeLog.Line("[창] " + ex.Message); }
        foreach (var (ps, panel) in _wins.Values)
            try { if (ps.Visible) panel.Refresh(); } catch (System.Exception ex) { PipeLog.Line("[창] " + ex.Message); }
    }
}

/// <summary>정보 창(판 · 바뀐 점).</summary>
internal sealed class AboutWindow : System.Windows.Window
{
    internal static void ShowIt()
    {
        var w = new AboutWindow();
        AcadApp.ShowModalWindow(w);
    }

    private AboutWindow()
    {
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        string notes = "";
        try
        {
            using var s = typeof(AboutWindow).Assembly.GetManifestResourceStream("DH.Pipe.ReleaseNotes.txt");
            if (s != null) { using var rd = new StreamReader(s); notes = rd.ReadToEnd().Trim(); }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var body = new StackPanel { Margin = new Thickness(18, 10, 18, 14) };
        body.Children.Add(new TextBlock { Text = PipeSettings.ProductName + " " + PipeSettings.Version, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = DhBrand.Ink });
        body.Children.Add(new TextBlock { Text = "상수 관로: 노선 · 종단 · 구간 공법 · 횡단 · 토적표 · 3D", Foreground = DhBrand.Sub, Margin = new Thickness(0, 2, 0, 10) });
        body.Children.Add(new TextBlock { Text = notes, TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Ink });
        body.Children.Add(new TextBlock { Text = "기록: " + PipeLog.FilePath, TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, FontSize = 11, Margin = new Thickness(0, 10, 0, 0) });
        var ok = new Button { Content = "닫기", MinWidth = 80, Height = 30, IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => Close();
        try { DhBrand.Dress(this, PipeSettings.ProductName, "정보", body, ok); }
        catch { Content = body; Title = PipeSettings.ProductName; }
    }
}
