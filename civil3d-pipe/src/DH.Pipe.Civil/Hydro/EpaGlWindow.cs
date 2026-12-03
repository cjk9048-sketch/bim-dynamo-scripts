using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Geom;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «좌표계가 캐드의 좌표계(MAPCSASSIGN) · 부른 INP 의 좌표계 · 맞출 좌표계 · 위성지도 좌표계로 난립 — 알기 쉽게 표현해서
///   사용자가 직관적으로 조절» · «SHP 를 직접 불러 만들 수도 있고» · «아예 처음부터 좌표계를 지정하는 순서» · «기존 INP 를 부를 경우 · 신규로 생성할 경우 모두 대응»]
/// 좌표계 창 — 기준은 «도면 좌표계» 하나.
///   ① 도면 좌표계: 위성지도(DH 정지) · 서버 지반고 · 관망이 모두 이것을 본다. 새로 그리는 관망은 이것을 따른다.
///   ② 불러온 자료의 좌표계: 파일(INP · NET · SHP)의 좌표가 어느 좌표계인지. 자동 판정(INP = 표고 대조 · SHP = .prj 파일).
///      도면 좌표계와 다르면 «도면 좌표계로 바꿔 넣기»(관망 자료의 좌표를 바꾼다) → 그 뒤에는 좌표계가 하나뿐이다.
/// 자료를 처음 불러올 때 · 좌표계 없는 도면에서 처음 켤 때 먼저 뜬다.
/// </summary>
internal sealed class EpaGlWindow : Window
{
    /// <summary>창에서 정한 것.</summary>
    internal sealed class Result
    {
        public int DrawingEpsg;         // 도면 좌표계로 고른 것(0 = 안 바꿈)
        public int DataEpsg;            // 자료의 좌표계(0 = 도면과 같음)
        public bool Convert;            // 자료를 도면 좌표계로 바꿔 넣기
    }

    /// <summary>도면 좌표계로 고를 수 있는 것 — 한국 Civil 3D 사전에 이름이 있는 새 원점 넷.</summary>
    private static readonly int[] DrawingChoices = { 5186, 5185, 5187, 5188 };

    /// <summary>창을 띄운다. 확인을 눌렀으면 정한 것, 아니면 null.</summary>
    internal static Result? ShowIt(Database db, HydroProject p, IReadOnlyList<(P2 At, double Z)> known, bool hasData)
    {
        if (PipeLog.Headless) return null;
        var w = new EpaGlWindow(db, p, known, hasData);
        return AcadApp.ShowModalWindow(w) == true ? w._result : null;
    }

    private readonly Result _result = new();

    private EpaGlWindow(Database db, HydroProject p, IReadOnlyList<(P2 At, double Z)> known, bool hasData)
    {
        Title = "좌표계"; Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12.5;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        var sub = new SolidColorBrush(Color.FromRgb(0x5A, 0x62, 0x6A));
        var warnBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0x60, 0x00));
        int drawNow = HydroOps.DrawingEpsg(db);
        string csNow = HydroOps.ReadCs(db);

        TextBlock Head(string t) => new() { Text = t, FontWeight = FontWeights.SemiBold, Foreground = ink, Margin = new Thickness(0, 0, 0, 2) };
        TextBlock Note(string t) => new() { Text = t, Foreground = sub, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) };

        // ① 도면 좌표계
        var draw = new ComboBox { Height = 26, Margin = new Thickness(0, 2, 0, 4) };
        foreach (int e in DrawingChoices) draw.Items.Add(new ComboBoxItem { Content = HydroOps.EpsgName(e) + "  —  " + HydroOps.CsCodeOf(e), Tag = e });
        int drawPick = Array.IndexOf(DrawingChoices, drawNow);
        // 좌표계가 없는 도면: 자료가 새 원점이면 그것을, 옛 원점이면 같은 띠의 새 원점을, 아무 단서도 없으면 중부원점을 권한다
        if (drawPick < 0) drawPick = Math.Max(0, Array.IndexOf(DrawingChoices, HydroOps.NewOriginOf(p.Epsg) is int no and > 0 ? no : p.Epsg));
        draw.SelectedIndex = drawPick;
        var drawState = new TextBlock { Foreground = drawNow == 0 ? warnBrush : sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap,
            Text = drawNow == 0 ? "지금 이 도면에는 좌표계가 없음 → 확인을 누르면 위에서 고른 좌표계를 도면에 지정함(MAPCSASSIGN 과 같음)"
                 : Array.IndexOf(DrawingChoices, drawNow) >= 0 ? "지금 도면의 좌표계: " + csNow
                 : "지금 도면의 좌표계: " + csNow + " (새 원점이 아님 — 위에서 고르면 바꿈)" };

        // ② 불러온 자료의 좌표계
        var data = new ComboBox { Height = 26, Margin = new Thickness(0, 2, 6, 4), Width = 330, IsEnabled = hasData };
        data.Items.Add(new ComboBoxItem { Content = "도면 좌표계와 같음", Tag = 0 });
        foreach (var (e, name) in HydroOps.EpsgChoices) data.Items.Add(new ComboBoxItem { Content = name, Tag = e });
        for (int i = 0; i < data.Items.Count; i++) if ((int)((ComboBoxItem)data.Items[i]).Tag == p.Epsg) data.SelectedIndex = i;
        if (data.SelectedIndex < 0) data.SelectedIndex = 0;
        var guess = new Button { Content = "자동 판정", Width = 90, Height = 26, IsEnabled = hasData && known.Count >= 3,
            ToolTip = known.Count >= 3 ? $"표고가 든 절점 {known.Count}개의 자리에서 좌표계마다 서버 지반고를 읽어 가장 맞는 것을 고름(몇 초)" : "판정할 단서(표고가 든 절점 3개 이상)가 없음 — SHP 는 .prj 파일에서 읽음" };
        var dataState = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        var convert = new CheckBox { Content = "확인을 누르면 자료의 좌표를 도면 좌표계로 바꿔 넣음(권함)", Foreground = ink, Margin = new Thickness(0, 2, 0, 0) };

        int DrawSel() => (int)((ComboBoxItem)draw.SelectedItem).Tag;
        int DataSel() => (int)((ComboBoxItem)data.SelectedItem).Tag;
        void Sync()
        {
            if (!hasData)
            {
                dataState.Text = "불러온 자료 없음 — 새로 그리는 관망은 도면 좌표계를 그대로 따름. 나중에 INP · SHP 를 불러오면 이 창이 다시 뜸.";
                dataState.Foreground = sub; convert.Visibility = System.Windows.Visibility.Collapsed;
                return;
            }
            int d = DataSel(), dr = DrawSel();
            bool differs = d != 0 && d != dr;
            convert.Visibility = differs ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            if (differs && convert.Tag == null) { convert.IsChecked = true; convert.Tag = "set"; }
            dataState.Foreground = differs ? warnBrush : sub;
            dataState.Text = differs
                ? $"자료({HydroOps.EpsgName(d)})가 도면 좌표계({HydroOps.EpsgName(dr)})와 다름. 그대로 두면 관로의 지반고는 맞지만 위성지도 · 다른 도면 객체와는 자리가 어긋남."
                : "자료와 도면 좌표계가 같음 — 위성지도 · 서버 지반고 · 관망이 같은 자리를 봄.";
        }
        bool drawTouched = false;
        draw.SelectionChanged += (_, _) => { drawTouched = true; Sync(); };
        data.SelectionChanged += (_, _) => Sync();
        guess.Click += (_, _) =>
        {
            dataState.Foreground = sub; dataState.Text = "서버에 묻는 중…";
            var g = HydroOps.GuessEpsg(db, new HydroProject { Epsg = DataSel() }, known);
            if (g == null) { dataState.Foreground = warnBrush; dataState.Text = "판정 못 함 — 서버에 못 감(사내망 · VPN)"; return; }
            for (int i = 0; i < data.Items.Count; i++) if ((int)((ComboBoxItem)data.Items[i]).Tag == g.Value.Epsg) data.SelectedIndex = i;
            Sync();
            dataState.Text = $"판정: {HydroOps.EpsgName(g.Value.Epsg)} (파일의 표고와 서버 지반고의 차이 {g.Value.Off:0.0} m)\n" + dataState.Text;
        };
        Sync();

        Button B(string t, Action run, bool def = false, bool cancel = false)
        {
            var b = new Button { Content = t, Width = 80, Height = 26, Margin = new Thickness(6, 0, 0, 0), IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(B("확인", () =>
        {
            // ★[검토 1203] 좌표계가 없는 도면이거나 사용자가 직접 바꿨을 때만 도면 좌표계를 지정한다(확인만 눌러도 바뀌던 것)
            _result.DrawingEpsg = DrawSel() != drawNow && (drawNow == 0 || drawTouched) ? DrawSel() : 0;
            _result.DataEpsg = DataSel() == DrawSel() ? 0 : DataSel();
            _result.Convert = hasData && convert.Visibility == System.Windows.Visibility.Visible && convert.IsChecked == true;
            DialogResult = true;
        }, def: true));
        buttons.Children.Add(B("취소", () => DialogResult = false, cancel: true));

        var root = new StackPanel { Margin = new Thickness(14) };
        root.Children.Add(Head("① 도면 좌표계"));
        root.Children.Add(Note("기준은 이것 하나. 위성지도(DH 정지) · 서버 지반고 · 관망이 모두 이 좌표계를 봄."));
        root.Children.Add(draw);
        root.Children.Add(drawState);
        root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0xD0, 0xD4, 0xD8)), Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(Head("② 불러온 자료(INP · NET · SHP)의 좌표계"));
        root.Children.Add(Note("파일의 좌표가 어느 좌표계인지. INP · NET 은 [자동 판정], SHP 는 .prj 파일에서 저절로 읽음."));
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { data, guess } });
        root.Children.Add(dataState);
        root.Children.Add(convert);
        root.Children.Add(buttons);
        Content = root;
    }
}
