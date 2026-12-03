using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.DatabaseServices;
using DH.Pipe.Core.Geom;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «새로 생긴 노드의 지반고가 이상해 — 주변은 230대인데 370대»] 지반고(GL) 설정 — 도면 좌표의 원점.
/// 도면 좌표계 이름만으로는 새 원점(5186)과 옛 원점(5181)을 못 가려서, 틀리면 100 km 떨어진 곳의 높이를 읽는다 → 여기서 고르거나 [저절로 맞추기].
/// [저절로 맞추기] = 높이를 이미 아는 절점(표고를 넣어 둔 절점)의 자리에서 원점마다 서버 지반고를 읽어 가장 맞는 원점을 고른다.
/// </summary>
internal sealed class EpaGlWindow : Window
{
    /// <summary>창을 띄운다. 원점이 바뀌었으면 true(받아 둔 등고선은 버려진다).</summary>
    internal static bool ShowIt(Database db, HydroProject p, IReadOnlyList<(P2 At, double Z)> known)
    {
        if (PipeLog.Headless) return false;
        int before = p.Epsg;
        ShiftAsked = false;
        var w = new EpaGlWindow(db, p, known);
        if (AcadApp.ShowModalWindow(w) != true) { ShiftAsked = false; return false; }
        if (ShiftAsked) { HydroOps.SetEpsg(db, p, w._pick); return true; }
        if (w._pick == before) return false;
        HydroOps.SetEpsg(db, p, w._pick);
        return true;
    }

    private int _pick;
    /// <summary>[새 원점으로 옮기기]를 눌렀다 — 명령이 관망을 북쪽으로 100 km 옮기고 원점을 새 원점으로 바꾼다.</summary>
    internal static bool ShiftAsked;

    private EpaGlWindow(Database db, HydroProject p, IReadOnlyList<(P2 At, double Z)> known)
    {
        Title = "지반고(GL) 설정"; Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; FontSize = 12;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var ink = EpaBrowser.Ink;
        _pick = p.Epsg;
        int auto = HydroOps.EpsgFor(db, new HydroProject(), out string autoNote);
        var combo = new ComboBox { Height = 24, Margin = new Thickness(0, 4, 0, 6) };
        combo.Items.Add(new ComboBoxItem { Content = $"저절로 — 도면 좌표계에서(EPSG {auto} · {autoNote})", Tag = 0 });
        foreach (var (epsg, name) in HydroOps.EpsgChoices) combo.Items.Add(new ComboBoxItem { Content = name, Tag = epsg });
        for (int i = 0; i < combo.Items.Count; i++) if ((int)((ComboBoxItem)combo.Items[i]).Tag == p.Epsg) combo.SelectedIndex = i;
        if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is ComboBoxItem it) _pick = (int)it.Tag; };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x72, 0x7A)), FontSize = 11.5, Margin = new Thickness(0, 0, 0, 8) };
        state.Text = "절점 GL = 도면의 지표면(있으면) → 서버 등고선. 원점이 틀리면 엉뚱한 곳의 높이가 들어감.";
        var guess = new Button { Content = "저절로 맞추기", Width = 110, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = known.Count >= 3,
            ToolTip = known.Count >= 3 ? $"표고를 아는 절점 {known.Count}개의 자리에서 원점마다 서버 지반고를 읽어 가장 맞는 것을 고름(몇 초)" : "표고를 넣어 둔 절점이 3개 이상 있어야 함" };
        guess.Click += (_, _) =>
        {
            state.Text = "서버에 묻는 중…";
            var probe = new HydroProject { Epsg = _pick };
            var g = HydroOps.GuessEpsg(db, probe, known);
            if (g == null) { state.Text = "못 맞춤 — 서버에 못 감(사내망 · VPN)"; return; }
            string name = HydroOps.EpsgChoices.First(c => c.Epsg == g.Value.Epsg).Name;
            state.Text = $"가장 맞는 원점 = {name} · 아는 표고와의 차이 {g.Value.Off:0.0} m" + (g.Value.NowOff is double d ? $" (지금 고른 것은 {d:0.0} m)" : "");
            for (int i = 0; i < combo.Items.Count; i++) if ((int)((ComboBoxItem)combo.Items[i]).Tag == g.Value.Epsg) combo.SelectedIndex = i;
        };
        Button B(string t, Action run, bool def = false, bool cancel = false)
        {
            var b = new Button { Content = t, Width = 76, Height = 24, Margin = new Thickness(6, 0, 0, 0), IsDefault = def, IsCancel = cancel };
            b.Click += (_, _) => run();
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(B("OK", () => DialogResult = true, def: true));
        buttons.Children.Add(B("Cancel", () => DialogResult = false, cancel: true));
        // ★[JACK 1203 «위성지도랑 안 맞아 · 도면에도 좌표계가 지정이 안 돼 있어»] 옛 원점(북쪽 가산 500,000)은 도면 좌표계로 적을 이름이 없다
        //   → 관망을 북쪽으로 100 km 옮겨 새 원점 좌표로 바꾸면 도면 좌표계를 적을 수 있고, 위성지도 · 서버 지형이 다 같은 자리를 본다.
        string csNow = HydroOps.ReadCs(db);
        var csLine = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ink, Margin = new Thickness(0, 10, 0, 4),
            Text = "도면 좌표계: " + (csNow.Trim('.', ' ').Length > 0 ? csNow : "없음") };
        var shift = new Button { Content = "새 원점으로 옮기기", Width = 140, Height = 24, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "관망 전체를 북쪽으로 100 km 옮겨 새 원점 좌표로 바꾸고, 도면 좌표계를 지정함 — 위성지도 · 서버 지형과 같은 자리를 보게 됨. 도면의 다른 객체는 안 옮김" };
        void ShiftState() => shift.IsEnabled = HydroOps.NewOriginOf(_pick > 0 ? _pick : auto) != 0;
        combo.SelectionChanged += (_, _) => ShiftState();
        ShiftState();
        shift.Click += (_, _) =>
        {
            if (System.Windows.MessageBox.Show("관망 전체(관 · 절점 · 배수지 · 계량기)를 북쪽으로 100 km 옮겨 새 원점 좌표로 바꿈.\n도면의 다른 객체(배경 그림 · 지형)는 안 옮김.\n계속?", "새 원점으로 옮기기", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            if (_pick == 0) _pick = auto;
            ShiftAsked = true;
            DialogResult = true;
        };
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock { Text = "도면 좌표의 원점", Foreground = ink });
        root.Children.Add(combo);
        root.Children.Add(state);
        root.Children.Add(guess);
        root.Children.Add(csLine);
        root.Children.Add(shift);
        root.Children.Add(buttons);
        Content = root;
    }
}
