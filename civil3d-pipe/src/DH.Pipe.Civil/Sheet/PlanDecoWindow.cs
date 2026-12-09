using System.Windows;
using System.Windows.Controls;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Grading.Civil;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1130 «부지정지 때처럼 꾸미기 팝업창을 배치에 띄우고 · 위성사진을 배치탭의 종평면도에서 보이게 할지 말지»]
/// 작은 떠 있는 창 — 배치탭이 우리 «평면 및 종단면도» 탭으로 바뀌면 뜨고, 다른 탭 · 모형으로 가면 숨는다(부지정지의 «평면 꾸미기»와 같은 꼴).
/// 체크를 바꾸면 바로 DHPIPESHEETDECO(탭을 다시 만들지 않고 평면 뷰포트의 레이어만 얼림 · 녹임). 값은 도면 안에 둔다(<see cref="SheetInput"/>).
/// </summary>
internal sealed class PlanDecoWindow : Window
{
    private static PlanDecoWindow? _win;
    private static bool _hooked, _layoutHooked;

    private readonly CheckBox _image = new() { Content = "위성사진 · 배경 영상", FontSize = 12, Margin = new Thickness(0, 2, 0, 6) };
    private readonly CheckBox _marks = new() { Content = "측점 · 평면 라벨", FontSize = 12, Margin = new Thickness(0, 2, 0, 6) };
    private readonly TextBlock _state = new() { FontSize = 11, Foreground = DhBrand.Sub, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private bool _loading;

    /// <summary>애드인 시작 때 한 번 — 배치탭 바뀜 · 문서 바뀜 듣기(화면 없는 Civil 은 안 함).</summary>
    internal static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        try { AcadApp.DocumentManager.DocumentActivated += (_, _) => Check(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        HookLayouts();
    }

    private static void HookLayouts()
    {
        if (_layoutHooked) return;
        try { var lm = LayoutManager.Current; if (lm == null) return; lm.LayoutSwitched += (_, _) => Check(); _layoutHooked = true; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>지금 배치가 우리 종평면도 탭이면 보이기 · 아니면 숨기기.</summary>
    internal static void Check()
    {
        try
        {
            HookLayouts();
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            string cur = "";
            try { cur = LayoutManager.Current.CurrentLayout ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            bool ours = doc != null && cur.Length > 0 && !string.Equals(cur, "Model", StringComparison.OrdinalIgnoreCase) && PipeSheets.PlanProfRouteOf(doc.Database, cur).Length > 0;
            if (!ours) { _win?.Hide(); return; }
            if (_win == null)
            {
                _win = new PlanDecoWindow();
                try { new System.Windows.Interop.WindowInteropHelper(_win).Owner = AcadApp.MainWindow.Handle; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            _win.LoadFrom(doc!.Database);
            if (!_win.IsVisible) { _win.Show(); _win.PlaceOnCivil(); }
        }
        catch (System.Exception ex) { PipeLog.Line("[평면 꾸미기] 창 실패 — " + ex.Message); }
    }

    private void PlaceOnCivil()
    {
        try
        {
            if (DhBrand.CivilRect(this) is not Rect c) return;
            double w = ActualWidth > 0 ? ActualWidth : 240;
            Left = c.Right - w - 24;
            Top = c.Top + 140;
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private PlanDecoWindow()
    {
        DhBrand.Apply(this);
        Title = "평면 꾸미기";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Loaded += (_, _) => PlaceOnCivil();
        ContentRendered += (_, _) => PlaceOnCivil();
        Closing += (_, e) => { e.Cancel = true; Hide(); };          // 닫기 = 숨김(배치탭을 다시 누르면 뜸)
        var root = new StackPanel { Margin = new Thickness(14, 12, 14, 12), MinWidth = 210 };
        root.Children.Add(new TextBlock { Text = "평면 꾸미기", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = DhBrand.Brand, Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(new Border { Height = 1, Background = DhBrand.Line, Margin = new Thickness(0, 0, 0, 10) });
        _image.ToolTip = "종평면도의 평면에 위성사진 · 항공사진(배경 영상)을 보일지";
        _marks.ToolTip = "종평면도의 평면에 측점 눈금 · 이름 · 굽은 점 라벨을 보일지";
        root.Children.Add(_image);
        root.Children.Add(_marks);
        root.Children.Add(_state);
        Content = root;
        _image.Click += (_, _) => Apply();
        _marks.Click += (_, _) => Apply();
    }

    private void LoadFrom(Database db)
    {
        _loading = true;
        try
        {
            var inp = SheetInput.Load(db);
            _image.IsChecked = inp.ShowImage;
            _marks.IsChecked = inp.ShowMarks;
            _state.Text = "";
        }
        finally { _loading = false; }
    }

    private void Apply()
    {
        if (_loading) return;
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        string busy = "";
        try { busy = doc.CommandInProgress ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (busy.Length > 0) { _state.Text = $"{busy} 명령 중 — 끝난 뒤 다시"; LoadFrom(doc.Database); return; }
        PipeArgs.Set("DHPIPESHEETDECO2", new Dictionary<string, string> { ["img"] = _image.IsChecked == true ? "Y" : "N", ["marks"] = _marks.IsChecked == true ? "Y" : "N" });
        doc.SendStringToExecute("\u0003\u0003DHPIPESHEETDECO2 ", true, false, true);
    }
}
