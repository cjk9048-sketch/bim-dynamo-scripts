using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1208 «관로 인식이 필요해 — 도면에서 고르기를 누르면 가운데 팝업이 뜨고 부를 관이 SAA004 배수관인지 급수관인지 등을 묻는 설정 창 →
///   그다음 객체를 선택 → 해당하는 레이어명으로 불러오고 · SHP 는 파일을 고른 뒤 매핑 창이 뜨는데 SHP 의 속성 목록이 뜨고 거기서 구경 · 관재질 · 관리번호를 매핑 ·
///   관리번호가 원본에 중복돼 있거나 아예 없거나 빈칸이 있으면 새로 작성 — 배수관 P00001 · 급수관 S · 송수관 N · 도수관 C(JACK 1208 저녁 — 송수관은 N)»]
/// 레이어 창 — 두 가지로 쓴다:
///   ① 설정(도면에서 고르기 앞): 레이어 이름 · 관의 종류만 묻고 [객체 선택]
///   ② 속성 짝짓기(SHP 를 고른 뒤 · 도면에서 고른 뒤): 자료의 속성 목록을 보이고 구경 · 관재질 · 관리번호 열을 고르게 한다(이름으로 미리 찾아 둠)
/// </summary>
internal sealed class HydroLayerAsk : Window
{
    /// <summary>관의 종류와 관리번호 앞 글자. 해석에는 배수관 · 송수관 · 도수관이 들어가고 급수관은 [급수관 포함]을 켰을 때만.</summary>
    internal static readonly (string Use, string Code, string Layer)[] Uses =
    {
        ("배수관", "P", "SAA004"), ("송수관", "N", "SAA003"), ("도수관", "C", "SAA002"), ("급수관", "S", "SAA005"),
    };
    internal static string CodeOf(string use) => Uses.FirstOrDefault(u => u.Use == use).Code ?? "P";

    /// <summary>
    /// 참고자료 «관망해석 필수 shp.xlsx»(JACK 1208): 배수관로 SAA004 · 급수관로 SAA005 … 배수관로 파일 하나에 도수 · 송수 · 배수가 «상수관용도» 열의 값으로 갈려 있다.
    /// 그 열의 값 → 관의 종류(못 알아보면 fallback).
    /// </summary>
    internal static string UseOf(string? value, string fallback)
    {
        string v = value ?? "";
        return v.Contains("도수") ? "도수관" : v.Contains("송수") ? "송수관" : v.Contains("급수") ? "급수관" : v.Contains("배수") ? "배수관" : fallback;
    }

    internal sealed class Result
    {
        public string Name = "", Use = "배수관", DiaCol = "", MatCol = "", IdCol = "";
        /// <summary>관의 용도(도수 · 송수 · 배수 · 급수)를 적은 열 — 고르면 관마다 그 값으로 종류를 가린다(못 알아보는 값은 Use).</summary>
        public string UseCol = "";
        /// <summary>관리번호를 새로 적는다(열이 없음 · 빈칸 · 중복이 있으면 늘 참).</summary>
        public bool Renumber = true;
    }

    /// <summary>자료의 관리번호 열이 쓸 만한가 — (빈칸 수 · 중복된 값의 수).</summary>
    internal static (int Blank, int Dup) IdState(IEnumerable<string> values)
    {
        int blank = 0, dup = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string v0 in values) { string v = (v0 ?? "").Trim(); if (v.Length == 0) blank++; else if (!seen.Add(v)) dup++; }
        return (blank, dup);
    }

    /// <param name="fields">자료의 속성 이름들 — null 이면 ① 설정만.</param>
    /// <param name="valuesOf">열 이름 → 그 열의 값들(관마다 · 관리번호 검사와 값 보기에 씀).</param>
    /// <param name="meterKey">★[JACK 1210 «SA122 도 불러올 때 관로처럼 팝업에서 속성 정보랑 레이어명을 정해서 들어오게 통일»] null 이 아니면 계량기 꼴 —
    ///   관로 종류 · 구경 · 관재질 · 관리번호 대신 «수용가번호» 칸 하나(처음 값 = 이 이름 · 고른 것은 Result.IdCol).</param>
    internal static Result? Ask(Window? owner, string title, string name, string use, IReadOnlyList<string>? fields, Func<string, IReadOnlyList<string>>? valuesOf, bool lockUse = false, string? meterKey = null)
    {
        if (PipeLog.Headless) return null;
        var w = new HydroLayerAsk(title, name, use, fields, valuesOf, lockUse, meterKey);
        try { if (owner != null && owner.IsVisible) w.Owner = owner; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return w.ShowDialog() == true ? w._result : null;
    }

    private readonly Result _result = new();

    private HydroLayerAsk(string title, string name, string use, IReadOnlyList<string>? fields, Func<string, IReadOnlyList<string>>? valuesOf, bool lockUse, string? meterKey = null)
    {
        bool meter = meterKey != null;
        Title = title;
        Width = fields == null ? 440 : 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var body = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        TextBlock Lab(string t) => new() { Text = t, Foreground = PipeUi.Sub, FontSize = 12, Width = 86, VerticalAlignment = VerticalAlignment.Center };
        DockPanel Row(string lab, UIElement box, UIElement? tail = null)
        {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var l = Lab(lab); DockPanel.SetDock(l, Dock.Left); d.Children.Add(l);
            if (tail != null) { DockPanel.SetDock(tail, Dock.Right); d.Children.Add(tail); }
            d.Children.Add(box);
            return d;
        }

        var tbName = new TextBox { Text = name, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "레이어 이름 — 목록에 «이름(종류)»로 뜸(예: SAA004(배수관))" };
        var cbUse = new ComboBox { Height = 26, IsEnabled = !lockUse, ToolTip = "관의 종류 — 배수관 · 송수관 · 도수관은 관망해석에 들어가고 급수관은 [급수관 포함]을 켰을 때만" };
        // ★[JACK 1209 «SAA004 배수관 · SAA003 · SAA002 등 선택할 수 있게»] 고르는 글 = «코드 종류»
        string Show(string u0) => Uses.First(u => u.Use == u0).Layer + " " + u0;
        string UseNow() => (cbUse.SelectedItem as string ?? "").Split(' ').LastOrDefault() is { Length: > 0 } u1 && Uses.Any(u => u.Use == u1) ? u1 : "배수관";
        foreach (var u in Uses) cbUse.Items.Add(Show(u.Use));
        cbUse.SelectedItem = Show(Uses.Any(u => u.Use == use) ? use : "배수관");
        // 종류를 바꾸면 이름이 표준 이름 그대로일 때만 따라 바꾼다(사람이 적은 이름은 안 건드림)
        cbUse.SelectionChanged += (_, _) =>
        {
            string now = UseNow();
            if (Uses.Any(u => u.Layer == tbName.Text.Trim())) tbName.Text = Uses.First(u => u.Use == now).Layer;
        };
        body.Children.Add(Row("레이어 이름", tbName));
        if (!meter) body.Children.Add(Row("관로 종류", cbUse));

        ComboBox? cbDia = null, cbMat = null, cbId = null, cbUseCol = null; CheckBox? chkNew = null; TextBlock? idNote = null;
        if (fields != null)
        {
            // 속성 목록(열 이름 · 값 보기)
            var list = new StackPanel();
            var head = new Grid(); head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); head.ColumnDefinitions.Add(new ColumnDefinition());
            head.Children.Add(new TextBlock { Text = "속성(열 이름)", Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold });
            var h2 = new TextBlock { Text = "값 예시", Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold }; Grid.SetColumn(h2, 1); head.Children.Add(h2);
            list.Children.Add(new Border { Child = head, Padding = new Thickness(8, 4, 8, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
            foreach (string f in fields)
            {
                var vals = valuesOf?.Invoke(f) ?? Array.Empty<string>();
                string show = string.Join("  ·  ", vals.Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).Distinct().Take(4));
                var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(new TextBlock { Text = f, Foreground = PipeUi.Ink, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                var v2 = new TextBlock { Text = show.Length > 0 ? show : "(공란)", Foreground = PipeUi.Sub, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis }; Grid.SetColumn(v2, 1); g.Children.Add(v2);
                list.Children.Add(new Border { Child = g, Padding = new Thickness(8, 3, 8, 3), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5) });
            }
            if (fields.Count == 0) list.Children.Add(PipeUi.Note("  해당 없음"));
            // ★[JACK 1211 스샷 «자료속성은 접었다 폈다 하게 · 기본은 접은 상태»] 제목을 누르면 펴고 접는다
            var listBox = new Border { Child = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 220 }, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = PipeUi.Field, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
            var foldHead = new TextBlock { Text = $"▸ 자료 속성 · {fields.Count}개", Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 8), Cursor = System.Windows.Input.Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent };
            foldHead.MouseLeftButtonUp += (_, _) =>
            {
                bool open = listBox.Visibility != Visibility.Visible;
                listBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                foldHead.Text = (open ? "▾" : "▸") + $" 자료 속성 · {fields.Count}개";
                foldHead.Margin = new Thickness(0, 6, 0, open ? 5 : 8);
            };
            body.Children.Add(foldHead);
            body.Children.Add(listBox);

            ComboBox Pick(string found)
            {
                var c = new ComboBox { Height = 26 };
                c.Items.Add("(미지정)");
                foreach (string f in fields) c.Items.Add(f);
                c.SelectedIndex = Math.Max(0, c.Items.IndexOf(found));
                return c;
            }
            if (meter)
            {
                cbId = Pick(meterKey!);
                body.Children.Add(new TextBlock { Text = "속성 매핑", Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6) });
                body.Children.Add(Row("수용가번호", cbId));
            }
            else
            {
            cbDia = Pick(DH.Pipe.Core.Model.PipeWords.FindDia(fields));
            cbMat = Pick(DH.Pipe.Core.Model.PipeWords.FindMat(fields));
            cbId = Pick(fields.FirstOrDefault(f => f.Contains("관리번호")) ?? fields.FirstOrDefault(f => f.Contains("관리") && f.Contains("번호")) ?? fields.FirstOrDefault(f => f.Equals("FTR_IDN", StringComparison.OrdinalIgnoreCase)) ?? "");
            body.Children.Add(new TextBlock { Text = "속성 매핑",Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 6) });
            body.Children.Add(Row("구경", cbDia));
            body.Children.Add(Row("관재질", cbMat));
            body.Children.Add(Row("관리번호", cbId));
            // ★[JACK 1210 «관로 용도 필요해? — 요구하는 게 많을수록 사용자는 힘들어져»] 관로 용도 줄을 뺌 — 종류는 위에서 고른 것 하나(관리번호 앞 글자도 그것으로)
            chkNew = new CheckBox { Content = "관리번호 신규 작성", Foreground = PipeUi.Ink, Margin = new Thickness(86, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            idNote = new TextBlock { Foreground = PipeUi.Sub, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(86, 0, 0, 8) };
            body.Children.Add(chkNew); body.Children.Add(idNote);
            // 기존 번호를 쓸 수 있는데 손으로 «신규 작성»을 켜면 «기존 관리번호 사용» 글은 내린다
            chkNew.Click += (_, _) => { if (chkNew!.IsEnabled) { idNote!.Text = chkNew.IsChecked == true ? "" : "기존 관리번호 사용"; idNote.Visibility = chkNew.IsChecked == true ? Visibility.Collapsed : Visibility.Visible; } };
            void IdCheck()
            {
                string col = cbId!.SelectedIndex > 0 ? (string)cbId.SelectedItem : "";
                string code = CodeOf(UseNow());
                if (col.Length == 0) { chkNew!.IsChecked = true; chkNew.IsEnabled = false; idNote!.Text = ""; idNote.Visibility = Visibility.Collapsed; return; }
                var (blank, dup) = IdState(valuesOf?.Invoke(col) ?? Array.Empty<string>());
                if (blank + dup > 0) { chkNew!.IsChecked = true; chkNew.IsEnabled = false; idNote!.Text = "공란 또는 중복값이 존재하므로 신규로 부여함."; idNote.Foreground = PipeUi.Warn; idNote.Visibility = Visibility.Visible; }
                else { chkNew!.IsEnabled = true; chkNew.IsChecked = false; idNote!.Text = "기존 관리번호 사용"; idNote.Foreground = PipeUi.Sub; idNote.Visibility = Visibility.Visible; }
            }
            cbId.SelectionChanged += (_, _) => IdCheck();
            cbUse.SelectionChanged += (_, _) => IdCheck();
            IdCheck();
            }
        }

        var state = new TextBlock { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Text = "" };
        void Ok()
        {
            string nm = tbName.Text.Trim();
            if (nm.Length == 0) { state.Text = "레이어 이름 입력 필요"; state.Foreground = PipeUi.Warn; return; }
            _result.Name = nm; _result.Use = UseNow();
            if (cbDia != null) _result.DiaCol = cbDia.SelectedIndex > 0 ? (string)cbDia.SelectedItem : "";
            if (cbMat != null) _result.MatCol = cbMat.SelectedIndex > 0 ? (string)cbMat.SelectedItem : "";
            if (cbId != null) _result.IdCol = cbId.SelectedIndex > 0 ? (string)cbId.SelectedItem : "";
            if (cbUseCol != null) _result.UseCol = cbUseCol.SelectedIndex > 0 ? (string)cbUseCol.SelectedItem : "";
            _result.Renumber = chkNew == null || chkNew.IsChecked == true;
            DialogResult = true;
        }
        var ok = PipeUi.Btn(fields == null ? "객체 선택 ▶" : "적용", fields == null ? "이 레이어로 부를 선을 도면에서 고름" : "이 짝짓기로 불러옴", Ok, true);
        var cancel = PipeUi.Btn("취소", "불러오지 않음", () => { DialogResult = false; });
        PipeUi.Shell(this, fields == null ? "레이어 설정" : "속성 매핑", null, body, state, ok, cancel);
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; DialogResult = false; } else if (e.Key == System.Windows.Input.Key.Enter && !(System.Windows.Input.Keyboard.FocusedElement is ComboBox)) { e.Handled = true; Ok(); } };
    }
}
