using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Grading.Civil;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[0.72 · JACK 1206 «INP 작성기 자체를 없애고 도킹 팝업창에서 … 수요량 배분 · 누수량 검토 · 패턴 만들기»]
/// 도킹 칸의 작은 입력 창 — 칸(고르기 · 숫자 · 파일 · 체크)을 줄로 놓고, 값이 바뀔 때마다 «미리 계산»(넣기 전에 결과 한 줄 + 알림)을 보인다.
/// 창은 값만 모은다(사전 «키 → 글») — 셈과 넣기는 명령(DHEPADOCK…)이 한다(화면 없는 시험은 같은 키를 인자로 넘김 = 한 길).
/// 모양은 관로 창 기준(PipeUi.Shell — 글씨체 하나 · 회색빛 글자).
/// </summary>
internal sealed class EpaFormWindow : Window
{
    internal enum Kind { Choice, Number, File, Check, Text }

    /// <summary>
    /// 칸 하나. Options = 고르기의 (값, 보이는 글) · When = 이 칸을 보일 조건(«키=값» — 여럿이면 «|» 로 어느 하나) · Unit = 숫자 칸 뒤 단위 글 · Filter = 파일 창 거르개.
    /// </summary>
    internal sealed record Field(string Key, string Label, Kind Kind, string Default = "", string Unit = "", string Tip = "", (string Value, string Text)[]? Options = null, string When = "", string Filter = "");

    private readonly List<Field> _fields;
    private readonly Dictionary<string, FrameworkElement> _rows = new();
    private readonly Dictionary<string, Func<string>> _read = new();
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, Foreground = PipeUi.Ink, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _notes = new() { TextWrapping = TextWrapping.Wrap, Foreground = PipeUi.Sub, FontSize = 11.5 };
    private readonly Func<IReadOnlyDictionary<string, string>, (string Text, IReadOnlyList<string> Notes, bool Ok)> _calc;
    private readonly Button _ok;
    private Dictionary<string, string>? _result;

    /// <summary>창을 띄운다 — [넣기]를 눌렀으면 칸 값(보이는 칸만), 아니면 null. 화면 없는 실행에서는 null.</summary>
    internal static Dictionary<string, string>? ShowIt(string title, string subtitle, IEnumerable<Field> fields,
        Func<IReadOnlyDictionary<string, string>, (string Text, IReadOnlyList<string> Notes, bool Ok)> calc, string okText = "넣기")
    {
        if (PipeLog.Headless) return null;
        var w = new EpaFormWindow(title, subtitle, fields, calc, okText);
        try { w.Owner = null; AcadApp.ShowModalWindow(w); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 입력 창 — " + ex.Message); return null; }
        return w._result;
    }

    internal EpaFormWindow(string title, string subtitle, IEnumerable<Field> fields,
        Func<IReadOnlyDictionary<string, string>, (string Text, IReadOnlyList<string> Notes, bool Ok)> calc, string okText = "넣기")
    {
        _fields = fields.ToList();
        _calc = calc;
        Width = 470; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var form = new StackPanel();
        foreach (var f in _fields) form.Children.Add(Row(f));

        var result = new StackPanel();
        result.Children.Add(_preview);
        result.Children.Add(_notes);

        var body = new StackPanel { Margin = new Thickness(16, 4, 16, 8) };
        body.Children.Add(PipeUi.CardOf("값", form));
        body.Children.Add(PipeUi.CardOf("미리 계산(넣기 전)", result));

        _ok = PipeUi.Btn(okText, "이 값으로 도면의 관망에 넣음(U 한 번에 되돌아감)", () => { _result = Values(); Close(); }, primary: true);
        var cancel = PipeUi.Btn("닫기", "넣지 않고 닫음", Close);
        cancel.IsCancel = true;
        PipeUi.Shell(this, title, subtitle, body, null, _ok, cancel);
        Sync();
    }

    /// <summary>지금 보이는 칸의 값.</summary>
    internal Dictionary<string, string> Values()
    {
        var d = new Dictionary<string, string>();
        foreach (var f in _fields)
            if (Shown(f, d)) d[f.Key] = _read[f.Key]();
        return d;
    }

    private bool Shown(Field f, IReadOnlyDictionary<string, string> sofar)
    {
        if (f.When.Length == 0) return true;
        foreach (string alt in f.When.Split('|'))
        {
            int eq = alt.IndexOf('=');
            if (eq <= 0) continue;
            string key = alt[..eq], val = alt[(eq + 1)..];
            string now = sofar.TryGetValue(key, out var v) ? v : _read.TryGetValue(key, out var rd) ? rd() : "";
            if (now == val) return true;
        }
        return false;
    }

    private void Sync()
    {
        var sofar = new Dictionary<string, string>();
        foreach (var f in _fields)
        {
            bool on = Shown(f, sofar);
            _rows[f.Key].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) sofar[f.Key] = _read[f.Key]();
        }
        try
        {
            var (text, notes, ok) = _calc(sofar);
            _preview.Text = text;
            _preview.Foreground = ok ? PipeUi.Ink : PipeUi.Warn;
            _notes.Text = string.Join("\n", notes.Take(6).Select(n => "· " + n)) + (notes.Count > 6 ? $"\n· … 외 {notes.Count - 6}" : "");
            _notes.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _ok.IsEnabled = ok;
        }
        catch (System.Exception ex)
        {
            _preview.Text = "셈 못 함 — " + ex.Message; _preview.Foreground = PipeUi.Warn;
            _notes.Visibility = Visibility.Collapsed;
            _ok.IsEnabled = false;
        }
    }

    private FrameworkElement Row(Field f)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        if (f.Tip.Length > 0) row.ToolTip = f.Tip;
        FrameworkElement made;
        switch (f.Kind)
        {
            case Kind.Check:
            {
                var c = new CheckBox { Content = new TextBlock { Text = f.Label, Foreground = PipeUi.Ink, TextWrapping = TextWrapping.Wrap }, IsChecked = f.Default == "1", VerticalAlignment = VerticalAlignment.Center };
                c.Checked += (_, _) => Sync(); c.Unchecked += (_, _) => Sync();
                _read[f.Key] = () => c.IsChecked == true ? "1" : "0";
                row.Children.Add(c);
                made = row;
                break;
            }
            case Kind.Choice:
            {
                var lab = Label(f.Label);
                DockPanel.SetDock(lab, Dock.Left);
                row.Children.Add(lab);
                var cb = new ComboBox { Height = 26 };
                foreach (var (value, text) in f.Options ?? Array.Empty<(string, string)>()) cb.Items.Add(new ComboBoxItem { Content = text, Tag = value });
                int pick = Array.FindIndex(f.Options ?? Array.Empty<(string, string)>(), o => o.Value == f.Default);
                cb.SelectedIndex = Math.Max(0, pick);
                cb.SelectionChanged += (_, _) => Sync();
                _read[f.Key] = () => (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                row.Children.Add(cb);
                made = row;
                break;
            }
            case Kind.File:
            {
                var lab = Label(f.Label);
                DockPanel.SetDock(lab, Dock.Left);
                row.Children.Add(lab);
                var box = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Text = f.Default };
                var pick = new Button { Content = "고르기…", Height = 26, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(6, 0, 0, 0) };
                pick.Click += (_, _) =>
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Title = f.Label, Filter = f.Filter.Length > 0 ? f.Filter : "모든 파일 (*.*)|*.*" };
                    if (DhBrand.ShowFileDialog(dlg) == true) box.Text = dlg.FileName;
                };
                DockPanel.SetDock(pick, Dock.Right);
                row.Children.Add(pick);
                box.TextChanged += (_, _) => Sync();
                _read[f.Key] = () => box.Text.Trim().Trim('"');
                row.Children.Add(box);
                made = row;
                break;
            }
            default:
            {
                var lab = Label(f.Label);
                DockPanel.SetDock(lab, Dock.Left);
                row.Children.Add(lab);
                if (f.Unit.Length > 0)
                {
                    var unit = new TextBlock { Text = f.Unit, Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), MinWidth = 52 };
                    DockPanel.SetDock(unit, Dock.Right);
                    row.Children.Add(unit);
                }
                var box = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Text = f.Default, TextAlignment = f.Kind == Kind.Number ? TextAlignment.Right : TextAlignment.Left };
                box.TextChanged += (_, _) => Sync();
                _read[f.Key] = () => box.Text.Trim();
                row.Children.Add(box);
                made = row;
                break;
            }
        }
        _rows[f.Key] = made;
        return made;
    }

    private static TextBlock Label(string t) => new() { Text = t, Foreground = PipeUi.Sub, FontSize = 12, Width = 150, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };

    /// <summary>칸 글 → 숫자(천 단위 쉼표는 받음) — 비었거나 숫자가 아니면 null.</summary>
    internal static double? Num(IReadOnlyDictionary<string, string> v, string key)
    {
        if (!v.TryGetValue(key, out var t) || t.Trim().Length == 0) return null;
        t = t.Trim();
        // ★[검토 1207 M1] 쉼표 = 천 단위(«12,500» = 12500 — 전: 소수점으로 읽어 12.5) · 쉼표 뒤가 세 자리 묶음이 아니면(«12,5») 숫자 아님
        if (t.Contains(','))
        {
            string whole = t.Contains('.') ? t[..t.IndexOf('.')] : t;
            var groups = whole.TrimStart('-', '+').Split(',');
            if (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3) || groups.Any(g => !g.All(char.IsDigit))) return null;
            t = t.Replace(",", "");
        }
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && double.IsFinite(x) ? x : null;
    }
}
