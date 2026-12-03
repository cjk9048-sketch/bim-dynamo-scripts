using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Windows;

namespace DH.Grading.Civil;

/// <summary>
/// ★[JACK 1203 «DH 설계라고 리본에 생기고 그 안에 부지설계 · 관로설계 두 개 버튼 — 누르면 지금의 각각의 단추들로 · 맨 뒤에 홈 버튼 · 홈을 누르면 다시 부지설계 · 관로설계로»]
/// 리본의 «DH 설계» — 탭은 늘 하나만 보인다.
///  · 홈: 큰 단추 둘(부지설계 · 관로설계)
///  · 부지설계 / 관로설계를 누르면 그 애드인의 단추들로 바뀌고(같은 이름 «DH 설계»), 맨 뒤의 [홈]으로 돌아온다.
/// 속으로는 탭 셋(홈 · 정지 · 관로)을 번갈아 보이게 하는 것이다 — 두 애드인이 서로를 부르지 않고 리본에서 탭 Id 로만 찾는다.
/// 이 파일은 부지정지와 관로가 «파일 연결»로 함께 빌드한다(DLL 마다 한 벌) — 그래서 지금 어느 쪽인지는 DLL 의 변수가 아니라 프로세스에 적어 둔다.
/// </summary>
internal static class DhHome
{
    internal const string HomeTabId = "DH_DESIGN_TAB", GradingTabId = "DH_GRADING_TAB", PipeTabId = "DH_PIPE_TAB";
    internal const string Title = "DH 설계";
    private const string HomePanelId = "DH_DESIGN_HOME_PANEL", Key = "DH.Design.Current";

    /// <summary>지금 보이는 쪽의 탭 Id(«» = 홈).</summary>
    private static string Current
    {
        get => AppDomain.CurrentDomain.GetData(Key) as string ?? "";
        set => AppDomain.CurrentDomain.SetData(Key, value);
    }

    /// <summary>애드인이 제 탭을 만든 뒤 부른다 — 이름을 «DH 설계»로 · 맨 뒤에 [홈] · 홈 탭이 없으면 만들고 · 지금 상태대로 보이기.</summary>
    internal static void Attach(RibbonTab tab)
    {
        try
        {
            tab.Title = Title;
            AddHomeButton(tab);
            EnsureHome();
            Apply(false);
        }
        catch (Exception ex) { DiagLog.Append("[DH 설계] 탭 붙이기 — " + ex.Message); }
    }

    /// <summary>탭의 맨 뒤에 [홈] 칸(이미 있으면 그대로).</summary>
    internal static void AddHomeButton(RibbonTab tab)
    {
        foreach (var p in tab.Panels) if (p.Source?.Id == HomePanelId) return;
        var src = new RibbonPanelSource { Title = "홈", Id = HomePanelId };
        src.Items.Add(Big("홈", "부지설계 · 관로설계 고르는 처음 화면으로", Icon("home"), ""));
        tab.Panels.Add(new RibbonPanel { Source = src });
    }

    private static void EnsureHome()
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null || ribbon.FindTab(HomeTabId) != null) return;
        var tab = new RibbonTab { Title = Title, Id = HomeTabId };
        var src = new RibbonPanelSource { Title = Title };
        src.Items.Add(Big("부지설계", "부지 정지 — 원지반 · 계획지표면 · 진입도로 · 도면화 · 내보내기", Icon("site"), GradingTabId));
        src.Items.Add(new RibbonSeparator { SeparatorStyle = RibbonSeparatorStyle.Spacer });
        src.Items.Add(Big("관로설계", "상수 관로 — 원지반 · 평면도 · 종평면도 · 횡단면도 · 관망해석(EPANET)", Icon("pipe"), PipeTabId));
        tab.Panels.Add(new RibbonPanel { Source = src });
        ribbon.Tabs.Add(tab);
    }

    private static RibbonButton Big(string text, string tip, ImageSource? image, string target) => new()
    {
        Text = text, ShowText = true, ShowImage = true, LargeImage = image, Image = image, Size = RibbonItemSize.Large,
        Orientation = System.Windows.Controls.Orientation.Vertical, ToolTip = tip, CommandHandler = new GoCommand(), CommandParameter = target, MinWidth = 64,
    };

    private sealed class GoCommand : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            string target = parameter as string ?? (parameter as RibbonButton)?.CommandParameter as string ?? "";
            Go(target);
        }
    }

    /// <summary>그쪽 단추들로 바꾼다(«» = 홈).</summary>
    internal static void Go(string tabId)
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return;
            if (tabId.Length > 0 && ribbon.FindTab(tabId) == null)
            {
                MessageBox.Show(tabId == PipeTabId ? "관로설계가 아직 올라오지 않음" : "부지설계가 아직 올라오지 않음", Title);
                return;
            }
            Current = tabId;
            Apply(true);
        }
        catch (Exception ex) { DiagLog.Append("[DH 설계] 바꾸기 — " + ex.Message); }
    }

    /// <summary>지금 상태대로 탭 셋 가운데 하나만 보이게. activate = 그 탭을 앞으로(단추를 눌렀을 때만 — 시작할 때는 사용자가 보던 탭을 안 뺏는다).</summary>
    private static void Apply(bool activate)
    {
        var ribbon = ComponentManager.Ribbon;
        if (ribbon == null) return;
        string cur = Current;
        if (cur.Length > 0 && ribbon.FindTab(cur) == null) { cur = ""; Current = ""; }
        RibbonTab? show = null;
        foreach (string id in new[] { HomeTabId, GradingTabId, PipeTabId })
        {
            var t = ribbon.FindTab(id);
            if (t == null) continue;
            bool on = id == (cur.Length == 0 ? HomeTabId : cur);
            if (t.IsVisible != on) t.IsVisible = on;
            if (on) show = t;
        }
        if (activate && show != null) show.IsActive = true;
    }

    /// <summary>단추 그림(32) — 부지(계단식 땅) · 관(파란 관) · 홈(집).</summary>
    private static ImageSource? Icon(string kind)
    {
        try
        {
            static Brush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
            static Pen P(string hex, double w = 1) { var p = new Pen(B(hex), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
            static Geometry G(string d) { var g = Geometry.Parse("F1 " + d); g.Freeze(); return g; }
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
                if (kind == "site")
                {
                    dc.DrawGeometry(B("#C48A50"), P("#66401C"), G("M1.5 29.5 V20.5 L7.5 14.5 H13.5 L17.5 9.5 H26.5 L30.5 14.5 V29.5 Z"));
                    dc.DrawGeometry(B("#62BC57"), P("#2A652A"), G("M17.5 9.5 H26.5 L30.5 14.5 H13.5 Z"));
                    dc.DrawGeometry(null, P("#3E8F38", 2.2), G("M1.5 20.5 L7.5 14.5 H13.5"));
                    dc.DrawGeometry(B("#E1E5EA"), P("#56606C"), G("M19.5 4.5 H25.5 V11.5 H19.5 Z"));
                }
                else if (kind == "pipe")
                {
                    dc.DrawGeometry(B("#4BA3E3"), P("#1D5791"), G("M7 9.5 H25 V22.5 H7 Z"));
                    dc.DrawGeometry(B("#A8D6F6"), null, G("M7 11 H25 V14 H7 Z"));
                    dc.DrawEllipse(B("#2C7CC1"), P("#1D5791"), new Point(25, 16), 4, 6.5);
                    dc.DrawEllipse(B("#A8D6F6"), P("#1D5791"), new Point(7, 16), 4, 6.5);
                    dc.DrawEllipse(B("#2B3038"), null, new Point(7, 16), 2, 4);
                    dc.DrawGeometry(null, P("#C48A50", 2), G("M2 27.5 H30"));
                }
                else
                {
                    dc.DrawGeometry(B("#E1E5EA"), P("#56606C"), G("M6.5 15.5 V27.5 H25.5 V15.5 Z"));
                    dc.DrawGeometry(B("#E5483D"), P("#982016"), G("M2.5 16.5 L16 4.5 L29.5 16.5 L26.5 19 L16 9.5 L5.5 19 Z"));
                    dc.DrawGeometry(B("#4BA3E3"), P("#1D5791"), G("M13.5 19.5 H18.5 V27.5 H13.5 Z"));
                }
            }
            var rtb = new RenderTargetBitmap(64, 64, 192, 192, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch { return null; }
    }
}
