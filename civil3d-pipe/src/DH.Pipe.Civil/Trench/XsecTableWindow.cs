using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>사용자가 저장한 토적표 양식 — PC 에 둔다(%LocalAppData%\DHPipe\tables.json). 도면 · 노선과 상관없이 어디서나 불러 쓴다.</summary>
internal static class TableStore
{
    private static string PathOf => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "tables.json");
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static Dictionary<string, TableDef> All()
    {
        try { if (File.Exists(PathOf)) return JsonSerializer.Deserialize<Dictionary<string, TableDef>>(File.ReadAllText(PathOf), Opt) ?? new(); }
        catch (Exception ex) { PipeLog.Line("[토적표 양식] 읽기 실패 — " + ex.Message); }
        return new();
    }

    internal static void Save(string name, TableDef t)
    {
        var all = All();
        var c = t.Clone();
        c.Name = name;
        all[name] = c;
        Write(all);
    }

    internal static void Delete(string name) { var all = All(); if (all.Remove(name)) Write(all); }

    private static void Write(Dictionary<string, TableDef> all)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(PathOf)!); File.WriteAllText(PathOf, JsonSerializer.Serialize(all, Opt)); }
        catch (Exception ex) { PipeLog.Line("[토적표 양식] 쓰기 실패 — " + ex.Message); }
    }
}

/// <summary>
/// ★[JACK 1202 «토적표 만들기를 다시 설계 — 쉽게 커스텀 · 중분류 묶기 · 수식 계산기 · 자주 쓰는 양식 저장 · 기호 넣기 · 기본 양식은 드롭박스 ·
///   지금 뽑을 수 없는 값은 빨간색»]
/// 토적표 만들기 — 왼쪽 = 표(보이는 그대로 · 칸을 눌러 고르고 끌어서 여러 칸) + 실제 그림, 오른쪽 = 고른 칸의 내용 + 넣을 수 있는 값 목록.
///   · 칸 = 글 / 값(항목) / 수식 · 단위 · 자릿수 · 0 일 때의 글 · 맞춤
///   · 여러 칸을 골라 [묶기] — 중분류(«터파기(육상)» 아래 토사 · 풍화암 · 연암 …)
///   · 값 목록의 단추를 누르거나 칸에 끌어다 놓는다 · 수식에서는 누르면 [이름] 이 들어간다
/// </summary>
internal sealed class XsecTableWindow : Window
{
    private const string DragFormat = "DhPipeTableItem";
    private const double K = 6.2;                       // 종이 1 mm = 화면 K 픽셀(표 편집 칸)
    private static readonly SolidColorBrush ValueInk = new(Color.FromRgb(0x7F, 0xE3, 0xB4));
    private static readonly SolidColorBrush FormulaInk = new(Color.FromRgb(0xF2, 0xC8, 0x6B));
    private static readonly SolidColorBrush MissInk = new(Color.FromRgb(0xFF, 0x6B, 0x5E));
    private static readonly SolidColorBrush MissFill = new(Color.FromArgb(0x38, 0xFF, 0x5A, 0x4A));
    private static readonly SolidColorBrush SelFill = new(Color.FromArgb(0x55, 0x27, 0xC8, 0xE6));
    private static readonly string[] Symbols =
    {
        "㎡", "㎥", "㎜", "㎝", "㎞", "㎏", "ℓ", "%", "‰", "Ø", "°", "′", "″", "±", "×", "÷", "≤", "≥", "≠", "≈", "~", "·", "※", "∑", "Δ", "π", "α", "β", "θ",
        "①", "②", "③", "④", "⑤", "⑥", "⑦", "⑧", "⑨", "⑩", "○", "●", "△", "▽", "□", "■", "◇", "◆", "→", "←", "↑", "↓", "↔", "№", "㈜", "Ⅰ", "Ⅱ", "Ⅲ", "Ⅳ", "Ⅴ",
    };

    private TableDef _t;
    private readonly List<TableItems.Item> _items;
    private readonly SectionResult _sample;
    private readonly IReadOnlyList<string> _autoKeys;
    private readonly double _depthLimit, _scale;
    private readonly Func<string, string?> _missing;
    private readonly List<(string Name, string Tip, Func<TableDef> Make)> _builtins;

    private readonly Grid _grid = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6) };
    private readonly DrawCanvas _canvas = new() { Height = 190, Dark = true };
    private readonly ComboBox _form = new() { MinWidth = 250, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _formName = new() { Width = 170, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "저장할 양식의 이름" };
    private readonly TextBox _rowH = Num(46);
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly RadioButton _kText = Kind("글"), _kValue = Kind("값"), _kFormula = Kind("수식");
    private readonly TextBox _text = new() { AcceptsReturn = true, MinHeight = 52, MaxHeight = 90, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBox _formula = new() { AcceptsReturn = true, MinHeight = 52, MaxHeight = 110, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6, 4, 6, 4), FontFamily = new FontFamily("Consolas, Malgun Gothic") };
    private readonly TextBlock _valueName = new() { Foreground = ValueInk, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _result = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _unit = new() { IsEditable = true, Width = 74, Height = 26 };
    private readonly ComboBox _digits = new() { Width = 70, Height = 26 }, _zero = new() { Width = 74, Height = 26 }, _align = new() { Width = 74, Height = 26 };
    private readonly StackPanel _edText = new(), _edValue = new(), _edFormula = new();
    private readonly TextBox _find = new() { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "값 이름으로 찾기" };
    private readonly StackPanel _chips = new();
    private readonly Popup _symPop = new() { StaysOpen = false, Placement = PlacementMode.Bottom, AllowsTransparency = true };
    private TextBox? _lastBox;
    private readonly List<TextBox> _wBoxes = new();
    private readonly Dictionary<(int, int), Border> _cellBoxes = new();
    private (int R, int C)[,] _own = new (int, int)[0, 0];
    private int _r0, _c0, _r1, _c1;                 // 고른 범위(줄 · 열 — 묶인 칸을 다 담게 넓힌 것)
    private int _ar, _ac;                           // 범위의 닻(처음 누른 칸)
    private bool _drag, _sync;

    /// <summary>[확인]으로 닫았는지.</summary>
    internal bool Ok { get; private set; }
    /// <summary>잡은 표(«샘플 꼴(기본)으로»를 골랐으면 null).</summary>
    internal TableDef? Result { get; private set; }

    private static TextBox Num(double w) => new() { Width = w, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    private static RadioButton Kind(string t) => new() { Content = t, GroupName = "DhTableKind", Foreground = PipeUi.Ink, FontSize = 12.5, Margin = new Thickness(0, 0, 16, 0), VerticalContentAlignment = VerticalAlignment.Center };

    internal static XsecTableWindow ShowIt(TableDef? start, SectionResult? sample, IReadOnlyList<string> autoKeys, double depthLimit, double scale, IReadOnlyList<SectionResult>? all = null)
    {
        var w = new XsecTableWindow(start, sample, autoKeys, depthLimit, scale, all);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    /// <summary>화면 밖 그리기 · 시험용.</summary>
    internal static XsecTableWindow Make(TableDef? start, SectionResult? sample, IReadOnlyList<string> autoKeys, double depthLimit, double scale, IReadOnlyList<SectionResult>? all = null)
        => new(start, sample, autoKeys, depthLimit, scale, all);

    /// <summary>화면 밖 그리기 · 시험용 — 칸을 고른 모습으로.</summary>
    internal void PickCell(int r, int c) { _ar = r; _ac = c; SetRange(r, c, r, c); }

    private XsecTableWindow(TableDef? start, SectionResult? sample, IReadOnlyList<string> autoKeys, double depthLimit, double scale, IReadOnlyList<SectionResult>? all)
    {
        _sample = sample ?? new SectionResult();
        _autoKeys = autoKeys;
        _depthLimit = depthLimit;
        _scale = scale > 0 ? scale : 100;
        _items = TableItems.All(depthLimit);
        _missing = TableItems.Missing(all != null && all.Count > 0 ? all : new[] { _sample });
        _builtins = TableDef.Builtins(autoKeys, depthLimit);
        _t = start?.Clone() ?? TableDef.Sample(autoKeys, depthLimit);
        _t.Fix();

        Title = "토적표 만들기";
        Width = 1360; Height = 860; MinWidth = 1080; MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ════ 위: 양식
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(PipeUi.Lab("양식"));
        _form.ToolTip = "기본 양식 · 저장한 양식(★) — 고르면 표가 그 양식으로 바뀜";
        top.Children.Add(_form);
        _form.SelectionChanged += (_, _) => { if (!_sync) LoadForm(); };
        top.Children.Add(PipeUi.Lab("이름"));
        top.Children.Add(_formName);
        var save = PipeUi.Btn("양식 저장", "지금 표를 이 이름으로 저장 — 다른 도면 · 노선에서도 불러 쓸 수 있음", SaveForm);
        var del = PipeUi.Btn("양식 지우기", "고른 저장 양식(★)을 지움", DeleteForm);
        save.Margin = del.Margin = new Thickness(0, 0, 6, 0);
        top.Children.Add(save);
        top.Children.Add(del);
        FillForms(_t.Name);
        _formName.Text = _t.Name.StartsWith("★ ") ? _t.Name[2..] : "";

        // ════ 왼쪽: 표 도구 + 표 + 실제 그림
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        Button Tool(string text, string tip, Action run) { var b = PipeUi.Btn(text, tip, run); b.Height = 28; b.Padding = new Thickness(10, 0, 10, 0); b.Margin = new Thickness(0, 0, 4, 4); return b; }
        tools.Children.Add(Tool("줄 +", "고른 칸 아래에 줄 추가", () => AddRow()));
        tools.Children.Add(Tool("줄 −", "고른 줄 지우기", () => DelRows()));
        tools.Children.Add(Tool("열 +", "고른 칸 오른쪽에 열 추가", () => AddCol()));
        tools.Children.Add(Tool("열 −", "고른 열 지우기", () => DelCols()));
        var merge = Tool("묶기", "고른 칸들을 한 칸으로 묶음(끌어서 여러 칸을 고른 뒤) — 중분류 칸", Merge);
        PipeUi.Primary(merge);
        merge.Margin = new Thickness(8, 0, 4, 4);
        tools.Children.Add(merge);
        tools.Children.Add(Tool("풀기", "묶은 칸을 다시 나눔", Unmerge));
        tools.Children.Add(Tool("비우기", "고른 칸의 내용을 지움", ClearCells));
        var rhLab = PipeUi.Lab("줄 높이(mm)"); rhLab.Margin = new Thickness(12, 0, 5, 4);
        tools.Children.Add(rhLab);
        _rowH.Margin = new Thickness(0, 0, 0, 4);
        _rowH.LostFocus += (_, _) => ReadSizes();
        _rowH.KeyDown += (_, e) => { if (e.Key == Key.Enter) ReadSizes(); };
        tools.Children.Add(_rowH);

        var gridScroll = new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = PipeUi.View };
        var left = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        left.Children.Add(tools);
        var pv = PipeUi.CardOf("도면에 그려질 모습 — 지금 측점의 값", _canvas, new Thickness(0, 8, 0, 0));
        DockPanel.SetDock(pv, Dock.Bottom);
        left.Children.Add(pv);
        left.Children.Add(PipeUi.Frame(gridScroll));
        _grid.MouseLeftButtonUp += (_, _) => _drag = false;
        _grid.MouseLeave += (_, _) => _drag = false;

        // ════ 오른쪽: 고른 칸 + 값 목록
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        kinds.Children.Add(_kText); kinds.Children.Add(_kValue); kinds.Children.Add(_kFormula);
        var sym = PipeUi.Btn("기호 Ω", "㎡ · Ø · ± · ① … 기호를 골라 넣음(글 · 수식 · 단위)", () => { _symPop.IsOpen = true; });
        sym.Height = 26; sym.Padding = new Thickness(9, 0, 9, 0); sym.Margin = new Thickness(0);
        _symPop.PlacementTarget = sym;
        kinds.Children.Add(sym);
        foreach (var rb in new[] { _kText, _kValue, _kFormula }) rb.Checked += (_, _) => { if (!_sync) KindChanged(); };

        _edText.Children.Add(_text);
        _edText.Children.Add(PipeUi.Note("줄을 바꾸면 여러 줄로 적힘(묶은 칸의 중분류 글)"));
        var vn = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var vlab = PipeUi.Lab("값"); vlab.Margin = new Thickness(0, 0, 8, 0);
        vn.Children.Add(vlab);
        vn.Children.Add(_valueName);
        _edValue.Children.Add(vn);
        _edValue.Children.Add(PipeUi.Note("아래 목록에서 값을 누르거나 표의 칸에 끌어다 놓기"));
        _edFormula.Children.Add(_formula);
        _edFormula.Children.Add(_result);
        _edFormula.Children.Add(PipeUi.Note("아래 목록의 값을 누르면 [이름] 이 들어감 · + − × ÷ ( ) · round(x, 2) · max · min · abs · if(조건, 참, 거짓)"));

        var opts = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        void Opt(string lab, FrameworkElement box) { var l = PipeUi.Lab(lab); l.Margin = new Thickness(0, 0, 5, 6); opts.Children.Add(l); box.Margin = new Thickness(0, 0, 12, 6); opts.Children.Add(box); }
        foreach (string u in new[] { "", "m", "㎡", "㎥", "㎜", "줄", "열", "EA", "%" }) _unit.Items.Add(u);
        foreach (string dg in new[] { "기본", "0", "1", "2", "3" }) _digits.Items.Add(dg);
        foreach (string z in new[] { "-", "0.00", "빈칸" }) _zero.Items.Add(z);
        foreach (string al in new[] { "저절로", "왼쪽", "가운데", "오른쪽" }) _align.Items.Add(al);
        Opt("단위", _unit); Opt("자릿수", _digits); Opt("0 이면", _zero); Opt("맞춤", _align);
        _unit.ToolTip = "값 뒤에 붙는 단위 — 직접 쳐 넣을 수도 있음"; _zero.ToolTip = "값이 0 일 때 적는 글";

        var ed = new StackPanel();
        ed.Children.Add(kinds);
        ed.Children.Add(_edText); ed.Children.Add(_edValue); ed.Children.Add(_edFormula);
        ed.Children.Add(opts);
        var edCard = PipeUi.CardOf("고른 칸", ed);

        _text.TextChanged += (_, _) => { if (_sync) return; Each(c => c.Text = _text.Text.Replace("\r\n", "\n").Replace("\n", "\\n"), onlyAnchor: true); Redraw(keepEditor: true); };
        _formula.TextChanged += (_, _) => { if (_sync) return; Each(c => c.Formula = _formula.Text.Replace("\r\n", " ").Replace("\n", " "), onlyAnchor: true); ShowResult(); Redraw(keepEditor: true); };
        _text.GotKeyboardFocus += (_, _) => _lastBox = _text;
        _formula.GotKeyboardFocus += (_, _) => _lastBox = _formula;
        void UnitNow() { if (_sync) return; string u = (_unit.Text ?? "").Trim(); Each(c => c.Unit = u); Redraw(keepEditor: true); }
        _unit.LostFocus += (_, _) => UnitNow();
        _unit.SelectionChanged += (_, _) => { if (_sync) return; Dispatcher.BeginInvoke(new Action(UnitNow)); };
        _unit.KeyDown += (_, e) => { if (e.Key == Key.Enter) UnitNow(); };
        _digits.SelectionChanged += (_, _) => { if (_sync) return; int dg = _digits.SelectedIndex - 1; Each(c => c.Digits = dg); Redraw(keepEditor: true); };
        _zero.SelectionChanged += (_, _) => { if (_sync) return; string z = _zero.SelectedIndex == 2 ? "" : (string)_zero.SelectedItem; Each(c => c.Zero = z); Redraw(keepEditor: true); };
        _align.SelectionChanged += (_, _) => { if (_sync) return; int al = _align.SelectedIndex - 1; Each(c => c.Align = al); Redraw(keepEditor: true); };

        // 기호 고르기
        var symWrap = new WrapPanel { Width = 330, Margin = new Thickness(8) };
        foreach (string sm in Symbols)
        {
            var b = new Button { Content = sm, Width = 30, Height = 30, Margin = new Thickness(1), Padding = new Thickness(0), FontSize = 14 };
            b.Click += (_, _) => InsertSymbol(sm);
            symWrap.Children.Add(b);
        }
        _symPop.Child = new Border { Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = symWrap };

        var listScroll = new ScrollViewer { Content = _chips, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var listBody = new DockPanel();
        var findRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var findLab = PipeUi.Lab("찾기"); findLab.Margin = new Thickness(0, 0, 6, 0);
        findRow.Children.Add(findLab);
        findRow.Children.Add(_find);
        DockPanel.SetDock(findRow, Dock.Top);
        listBody.Children.Add(findRow);
        listBody.Children.Add(listScroll);
        _find.TextChanged += (_, _) => FillChips();
        var listCard = PipeUi.CardFill("넣을 수 있는 값 — 누르거나 칸에 끌어다 놓기 · 빨강 = 지금은 뽑을 수 없음", listBody, new Thickness(0, 8, 0, 0));
        var right = new DockPanel();
        DockPanel.SetDock(edCard, Dock.Top);
        right.Children.Add(edCard);
        right.Children.Add(listCard);

        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(430), MinWidth = 330 });
        mid.Children.Add(left);
        var split = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(split, 1); mid.Children.Add(split);
        Grid.SetColumn(right, 2); mid.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 8) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(mid);

        var basic = PipeUi.Btn("샘플 꼴(기본)으로", "표를 따로 잡지 않음 — 샘플 꼴 + 이 노선에 값이 있는 항목", () => { Result = null; Ok = true; Close(); });
        var ok = PipeUi.Btn("확인", "이 표를 이 노선의 횡단면도에 씀", () => { ReadSizes(); _t.Fix(); Result = _t; Ok = true; Close(); }, primary: true);
        var cancel = PipeUi.Btn("취소", "바꾸지 않고 닫기", Close);
        PipeUi.Shell(this, "토적표 만들기", "칸을 눌러 고르고 · 끌어서 여러 칸 · 값은 오른쪽 목록에서", root, _state, basic, ok, cancel);

        _ar = _ac = 0;
        FillChips();
        Redraw();
    }

    // ───────────────────────────────────────────────────────── 양식

    private void FillForms(string select)
    {
        _sync = true;
        _form.Items.Clear();
        _form.Items.Add(new ComboBoxItem { Content = "(지금 표)", Tag = null });
        // ★[JACK 1202 «뽑을 수 있는 값이 있는지 없는지를 실시간으로 반영한 양식들»] 양식마다 지금 뽑을 수 없는 칸을 세어 빨갛게 적는다
        ComboBoxItem Item(string name, object tag, TableDef def, string tip)
        {
            int miss = 0;
            try { def.Fix(); var own = def.Owners(); for (int i = 0; i < def.Rows.Count; i++) for (int c = 0; c < def.Cols; c++) if (own[i, c] == (i, c) && TableItems.MissingOf(def.Rows[i][c], _missing, _depthLimit) != null) miss++; } catch { }
            var it = new ComboBoxItem { Content = miss > 0 ? $"{name}   — 뽑을 수 없는 칸 {miss}" : name, Uid = name, Tag = tag, ToolTip = tip.Length > 0 ? tip : null };
            if (miss > 0) it.Foreground = MissInk;
            return it;
        }
        foreach (var bi in _builtins) _form.Items.Add(Item(bi.Name, bi, bi.Make(), bi.Tip));
        foreach (var kv in TableStore.All().OrderBy(k => k.Key, StringComparer.CurrentCulture)) _form.Items.Add(Item("★ " + kv.Key, kv.Value, kv.Value.Clone(), ""));
        int idx = 0;
        for (int i = 1; i < _form.Items.Count; i++) if (((ComboBoxItem)_form.Items[i]).Uid == select) idx = i;
        _form.SelectedIndex = idx;
        _sync = false;
    }

    private void LoadForm()
    {
        if (_form.SelectedItem is not ComboBoxItem it || it.Tag == null) return;
        string name = it.Uid;
        if (it.Tag is TableDef saved) { _t = saved.Clone(); _formName.Text = name[2..]; }
        else { var bi = ((string Name, string Tip, Func<TableDef> Make))it.Tag; _t = bi.Make(); _t.Name = bi.Name; }
        _t.Name = name;
        _t.Fix();
        _ar = _ac = 0; _r0 = _c0 = _r1 = _c1 = 0;
        Redraw();
    }

    private void SaveForm()
    {
        string name = _formName.Text.Trim();
        if (name.Length == 0) { Say("이름 없음 → 이름 칸에 양식 이름"); _formName.Focus(); return; }
        ReadSizes();
        TableStore.Save(name, _t);
        _t.Name = "★ " + name;
        FillForms(_t.Name);
        Say($"양식 «{name}» 저장");
    }

    private void DeleteForm()
    {
        if (_form.SelectedItem is not ComboBoxItem it || it.Tag is not TableDef) { Say("저장한 양식(★)을 먼저 고르기"); return; }
        string name = it.Uid[2..];
        TableStore.Delete(name);
        _t.Name = "";
        FillForms("");
        Say($"양식 «{name}» 지움");
    }

    private void Say(string msg) { _state.Text = msg; }

    // ───────────────────────────────────────────────────────── 표 그리기(편집 칸)

    private void Redraw(bool keepEditor = false)
    {
        _t.Fix();
        _own = _t.Owners();
        int n = _t.Rows.Count, m = _t.Cols;
        _ar = Math.Clamp(_ar, 0, Math.Max(0, n - 1)); _ac = Math.Clamp(_ac, 0, Math.Max(0, m - 1));
        Normalize(Math.Clamp(_r0, 0, n - 1), Math.Clamp(_c0, 0, m - 1), Math.Clamp(_r1, 0, n - 1), Math.Clamp(_c1, 0, m - 1));
        _grid.Children.Clear(); _grid.RowDefinitions.Clear(); _grid.ColumnDefinitions.Clear();
        _wBoxes.Clear(); _cellBoxes.Clear();
        double rowPx = Math.Max(26, _t.RowH * K);
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        for (int c = 0; c < m; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(40, _t.ColW[c] * K)) });
        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        for (int i = 0; i < n; i++) _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowPx) });
        var mmLab = new TextBlock { Text = "mm", Foreground = PipeUi.Sub, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _grid.Children.Add(mmLab);
        for (int c = 0; c < m; c++)
        {
            var wb = Num(double.NaN);
            wb.Width = double.NaN; wb.Margin = new Thickness(1, 0, 1, 4); wb.Text = _t.ColW[c].ToString("0.#", CultureInfo.InvariantCulture); wb.ToolTip = "이 열의 폭(종이 mm)";
            wb.LostFocus += (_, _) => ReadSizes();
            wb.KeyDown += (_, e) => { if (e.Key == Key.Enter) ReadSizes(); };
            Grid.SetColumn(wb, c + 1); _grid.Children.Add(wb); _wBoxes.Add(wb);
        }
        for (int i = 0; i < n; i++)
        {
            var num = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), Foreground = PipeUi.Sub, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(num, i + 1); _grid.Children.Add(num);
        }
        int miss = 0;
        for (int i = 0; i < n; i++)
            for (int c = 0; c < m; c++)
            {
                if (_own[i, c] != (i, c)) continue;
                var cell = _t.Rows[i][c];
                string why = TableItems.MissingOf(cell, _missing, _depthLimit) ?? "";
                if (why.Length > 0) miss++;
                string shown = TableItems.CellText(_sample, cell, _depthLimit).Replace("\\n", "\n");
                if (cell.IsValue && shown.Trim().Length == 0) shown = cell.Formula.Length > 0 ? "ƒ" : "(값)";
                int align = cell.Align >= 0 ? cell.Align : cell.IsValue || (cell.Text.Length == 0 && cell.Unit.Length > 0) ? 2 : 1;
                var tb = new TextBlock
                {
                    Text = shown, FontSize = 12, TextAlignment = align == 0 ? TextAlignment.Left : align == 2 ? TextAlignment.Right : TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(5, 0, 5, 0),
                    Foreground = why.Length > 0 ? MissInk : cell.Formula.Length > 0 ? FormulaInk : cell.IsValue ? ValueInk : PipeUi.Ink,
                    FontWeight = cell.IsValue ? FontWeights.SemiBold : FontWeights.Normal,
                };
                var box = new Border
                {
                    Child = tb, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0.6), Background = why.Length > 0 ? MissFill : PipeUi.Field, Cursor = Cursors.Hand, AllowDrop = true,
                    ToolTip = why.Length > 0 ? "지금은 뽑을 수 없음 — " + why : cell.Formula.Length > 0 ? "수식: " + cell.Formula : cell.Key.Length > 0 ? "값: " + NameOf(cell.Key) : null,
                };
                int ri = i, ci = c;
                box.MouseLeftButtonDown += (_, e) =>
                {
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) SetRange(_ar, _ac, ri, ci);
                    else { _ar = ri; _ac = ci; SetRange(ri, ci, ri, ci); }
                    _drag = true;
                    e.Handled = true;
                };
                box.MouseEnter += (_, e) => { if (_drag && e.LeftButton == MouseButtonState.Pressed) SetRange(_ar, _ac, ri, ci); };
                box.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                box.Drop += (_, e) =>
                {
                    if (e.Data.GetData(DragFormat) is not string key) return;
                    _ar = ri; _ac = ci; _r0 = _r1 = ri; _c0 = _c1 = ci;
                    PutValue(key);
                    e.Handled = true;
                };
                Grid.SetRow(box, i + 1); Grid.SetColumn(box, c + 1);
                Grid.SetRowSpan(box, cell.RowSpan); Grid.SetColumnSpan(box, cell.ColSpan);
                _grid.Children.Add(box);
                _cellBoxes[(i, c)] = box;
            }
        _sync = true;
        _rowH.Text = _t.RowH.ToString("0.#", CultureInfo.InvariantCulture);
        _sync = false;
        Paint();
        if (!keepEditor) FillEditor();
        Preview();
        double w = _t.ColW.Sum(), h = _t.RowH * n;
        _state.Text = $"{n}줄 {m}열 · {w:0.#} × {h:0.#} mm" + (miss > 0 ? $" · 뽑을 수 없는 칸 {miss}개(빨강) → 지층 · 지하수위 · 포장 층을 넣거나 그 칸을 빼기" : "");
        _state.Foreground = miss > 0 ? MissInk : PipeUi.Sub;
    }

    private void Preview()
    {
        try
        {
            var d = new DrawList();
            SectionDrawing.Table(d, _t, _sample, 0, 0, _scale / 1000.0, _depthLimit);
            _canvas.Set(d);
        }
        catch { }
    }

    /// <summary>고른 범위를 묶인 칸이 다 들어가게 넓힌다.</summary>
    private void Normalize(int ra, int ca, int rb, int cb)
    {
        int r0 = Math.Min(ra, rb), r1 = Math.Max(ra, rb), c0 = Math.Min(ca, cb), c1 = Math.Max(ca, cb);
        bool grew = true;
        while (grew)
        {
            grew = false;
            for (int i = r0; i <= r1; i++)
                for (int c = c0; c <= c1; c++)
                {
                    var (or, oc) = _own[i, c];
                    var cell = _t.Rows[or][oc];
                    int er = or + cell.RowSpan - 1, ec = oc + cell.ColSpan - 1;
                    if (or < r0) { r0 = or; grew = true; }
                    if (oc < c0) { c0 = oc; grew = true; }
                    if (er > r1) { r1 = er; grew = true; }
                    if (ec > c1) { c1 = ec; grew = true; }
                }
        }
        _r0 = r0; _r1 = r1; _c0 = c0; _c1 = c1;
    }

    private void SetRange(int ra, int ca, int rb, int cb)
    {
        if (_t.Rows.Count == 0) return;
        Normalize(ra, ca, rb, cb);
        Paint();
        FillEditor();
    }

    private void Paint()
    {
        foreach (var (key, box) in _cellBoxes)
        {
            bool on = key.Item1 >= _r0 && key.Item1 <= _r1 && key.Item2 >= _c0 && key.Item2 <= _c1;
            var cell = _t.Rows[key.Item1][key.Item2];
            bool miss = TableItems.MissingOf(cell, _missing, _depthLimit) != null;
            box.Background = on ? SelFill : miss ? MissFill : PipeUi.Field;
            box.BorderBrush = on ? PipeUi.Accent : PipeUi.Line;
            box.BorderThickness = new Thickness(on ? 1.4 : 0.6);
        }
    }

    private TableCellDef Cur => _t.Rows[_own[_r0, _c0].R][_own[_r0, _c0].C];

    /// <summary>고른 범위의 칸(묶음의 주인 칸)마다 — onlyAnchor = 왼쪽 위 칸만.</summary>
    private void Each(Action<TableCellDef> act, bool onlyAnchor = false)
    {
        if (_t.Rows.Count == 0) return;
        if (onlyAnchor) { act(Cur); return; }
        for (int i = _r0; i <= _r1; i++)
            for (int c = _c0; c <= _c1; c++)
                if (_own[i, c] == (i, c)) act(_t.Rows[i][c]);
    }

    // ───────────────────────────────────────────────────────── 고른 칸의 편집

    private string NameOf(string key) => _items.FirstOrDefault(i => i.Key == key)?.Name ?? key;

    private void FillEditor()
    {
        if (_t.Rows.Count == 0) return;
        var c = Cur;
        _sync = true;
        int kind = c.Formula.Length > 0 ? 2 : c.Key.Length > 0 ? 1 : 0;
        if (kind == 0 && _kFormula.IsChecked == true && c.Text.Length == 0) kind = 2;          // 빈 칸에서 수식을 고른 채로 옮겨 다닐 때
        else if (kind == 0 && _kValue.IsChecked == true && c.Text.Length == 0) kind = 1;
        _kText.IsChecked = kind == 0; _kValue.IsChecked = kind == 1; _kFormula.IsChecked = kind == 2;
        _text.Text = c.Text.Replace("\\n", "\n");
        _formula.Text = c.Formula;
        _valueName.Text = c.Key.Length > 0 ? NameOf(c.Key) : "(아직 없음)";
        _unit.Text = c.Unit;
        _digits.SelectedIndex = Math.Clamp(c.Digits + 1, 0, 4);
        _zero.SelectedIndex = c.Zero == "0.00" ? 1 : c.Zero.Length == 0 ? 2 : 0;
        _align.SelectedIndex = Math.Clamp(c.Align + 1, 0, 3);
        _sync = false;
        ShowKind(kind);
        ShowResult();
    }

    private void ShowKind(int kind)
    {
        _edText.Visibility = kind == 0 ? Visibility.Visible : Visibility.Collapsed;
        _edValue.Visibility = kind == 1 ? Visibility.Visible : Visibility.Collapsed;
        _edFormula.Visibility = kind == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void KindChanged()
    {
        int kind = _kFormula.IsChecked == true ? 2 : _kValue.IsChecked == true ? 1 : 0;
        var c = Cur;
        if (kind == 0) { c.Key = ""; c.Formula = ""; }
        else if (kind == 1) { c.Formula = ""; c.Text = ""; }
        else { c.Key = ""; c.Text = ""; if (c.Digits < 0) c.Digits = 2; }
        ShowKind(kind);
        Redraw();
        if (kind == 2) { _formula.Focus(); _formula.CaretIndex = _formula.Text.Length; }
        else if (kind == 0) _text.Focus();
    }

    private void ShowResult()
    {
        var c = Cur;
        if (c.Formula.Trim().Length == 0) { _result.Text = "수식 없음 — 예: [터파기 토사 육상] + [터파기 풍화암 육상]"; _result.Foreground = PipeUi.Sub; return; }
        double v = TableFormula.Eval(c.Formula, TableItems.Lookup(_sample, _depthLimit), out string err);
        if (err.Length > 0) { _result.Text = "틀림 — " + err; _result.Foreground = MissInk; return; }
        string why = TableItems.MissingOf(c, _missing, _depthLimit) ?? "";
        _result.Text = "= " + v.ToString("0.####", CultureInfo.InvariantCulture) + "  (지금 측점)" + (why.Length > 0 ? "  · 뽑을 수 없음 — " + why : "");
        _result.Foreground = why.Length > 0 ? MissInk : FormulaInk;
    }

    /// <summary>값 목록에서 고른 항목을 넣는다 — 수식 편집 중이면 [이름] 을 끼우고, 아니면 고른 칸을 그 값으로.</summary>
    private void PickItem(string key)
    {
        if (_t.Rows.Count == 0) return;
        if (_kFormula.IsChecked == true)
        {
            string ins = "[" + NameOf(key) + "]";
            int at = Math.Clamp(_formula.CaretIndex, 0, _formula.Text.Length);
            string before = _formula.Text[..at];
            if (before.Length > 0 && !before.EndsWith(' ') && !before.EndsWith('(')) ins = " " + ins;
            _formula.Text = before + ins + _formula.Text[at..];
            _formula.CaretIndex = at + ins.Length;
            _formula.Focus();
            return;
        }
        PutValue(key);
    }

    private void PutValue(string key)
    {
        var it = _items.FirstOrDefault(i => i.Key == key);
        var c = Cur;
        c.Key = key; c.Formula = ""; c.Text = "";
        if (!TableItems.IsText(key))
        {
            if (c.Unit.Length == 0) c.Unit = it?.Unit ?? "";
            if (c.Digits < 0) c.Digits = 2;
        }
        // 왼쪽 칸이 비어 있으면 그 항목의 이름을 적어 준다(이름 | 값 을 한 번에)
        var (or, oc) = _own[_r0, _c0];
        if (oc > 0)
        {
            var (lr, lc) = _own[or, oc - 1];
            var leftCell = _t.Rows[lr][lc];
            if (!leftCell.IsValue && leftCell.Text.Length == 0 && leftCell.Unit.Length == 0) leftCell.Text = it?.Name ?? "";
        }
        _sync = true; _kValue.IsChecked = true; _sync = false;
        Redraw();
    }

    private void InsertSymbol(string sm)
    {
        _symPop.IsOpen = false;
        if (_unit.IsKeyboardFocusWithin || (_lastBox == null && _kValue.IsChecked == true)) { _unit.Text += sm; Each(c => c.Unit = _unit.Text.Trim()); Redraw(keepEditor: true); return; }
        var box = _lastBox ?? (_kFormula.IsChecked == true ? _formula : _text);
        if (box == _text && _kText.IsChecked != true) { _unit.Text += sm; Each(c => c.Unit = _unit.Text.Trim()); Redraw(keepEditor: true); return; }
        int at = Math.Clamp(box.CaretIndex, 0, box.Text.Length);
        box.Text = box.Text[..at] + sm + box.Text[at..];
        box.CaretIndex = at + sm.Length;
        box.Focus();
    }

    // ───────────────────────────────────────────────────────── 값 목록

    private void FillChips()
    {
        _chips.Children.Clear();
        string find = _find.Text.Trim();
        foreach (var grp in _items.GroupBy(i => i.Group))
        {
            var hit = grp.Where(i => find.Length == 0 || i.Name.Contains(find, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (hit.Count == 0) continue;
            _chips.Children.Add(new TextBlock { Text = grp.Key, Foreground = PipeUi.Sub, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 3) });
            var wrap = new WrapPanel();
            foreach (var it in hit)
            {
                string why = _missing(it.Key) ?? "";
                string val = TableItems.IsText(it.Key) ? TableItems.Value(_sample, it.Key) : TableItems.Value(_sample, it.Key) + (it.Unit.Length > 0 ? " " + it.Unit : "");
                var b = new Button
                {
                    Content = it.Name, Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 4), FontSize = 11.5,
                    ToolTip = (why.Length > 0 ? "지금은 뽑을 수 없음 — " + why + "\n" : "") + "지금 측점: " + val + (it.Unit.Length > 0 ? "" : ""),
                };
                if (why.Length > 0) { b.Foreground = MissInk; b.BorderBrush = MissInk; }
                string key = it.Key;
                Point down = default;
                b.Click += (_, _) => PickItem(key);
                b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(this);
                b.PreviewMouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed) return;
                    var p = e.GetPosition(this);
                    if (Math.Abs(p.X - down.X) < 6 && Math.Abs(p.Y - down.Y) < 6) return;
                    try { DragDrop.DoDragDrop(b, new DataObject(DragFormat, key), DragDropEffects.Copy); } catch { }
                };
                wrap.Children.Add(b);
            }
            _chips.Children.Add(wrap);
        }
    }

    // ───────────────────────────────────────────────────────── 줄 · 열 · 묶기

    private void ReadSizes()
    {
        if (_sync) return;
        bool changed = false;
        if (double.TryParse(_rowH.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double rh) && Math.Abs(rh - _t.RowH) > 1e-9) { _t.RowH = rh; changed = true; }
        for (int c = 0; c < _wBoxes.Count && c < _t.ColW.Count; c++)
            if (double.TryParse(_wBoxes[c].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && Math.Abs(w - _t.ColW[c]) > 1e-9) { _t.ColW[c] = w; changed = true; }
        if (changed) Redraw(keepEditor: true);
    }

    private void AddRow()
    {
        int at = _t.Rows.Count == 0 ? 0 : _r1 + 1;
        // 새 줄을 가로지르는 묶음은 한 줄 늘린다
        for (int i = 0; i < at && i < _t.Rows.Count; i++)
            foreach (var c in _t.Rows[i]) if (i + c.RowSpan > at) c.RowSpan++;
        _t.Rows.Insert(at, Enumerable.Range(0, _t.Cols).Select(_ => new TableCellDef()).ToList());
        _ar = at; _ac = _c0; _r0 = _r1 = at; _c1 = _c0;
        Redraw();
    }

    private void DelRows()
    {
        if (_t.Rows.Count <= 1) { Say("줄은 하나 이상"); return; }
        for (int row = _r1; row >= _r0 && _t.Rows.Count > 1; row--)
        {
            for (int i = 0; i < row; i++)
                foreach (var c in _t.Rows[i]) if (i + c.RowSpan > row) c.RowSpan--;
            // 이 줄에서 시작해 아래로 묶인 칸은 아래 줄로 내린다
            if (row + 1 < _t.Rows.Count)
                for (int c = 0; c < _t.Cols; c++)
                {
                    var cell = _t.Rows[row][c];
                    if (cell.RowSpan <= 1) continue;
                    var moved = cell.Clone(); moved.RowSpan = cell.RowSpan - 1;
                    _t.Rows[row + 1][c] = moved;
                }
            _t.Rows.RemoveAt(row);
        }
        _r0 = _r1 = _ar = Math.Min(_r0, _t.Rows.Count - 1);
        Redraw();
    }

    private void AddCol()
    {
        int at = _c1 + 1;
        foreach (var row in _t.Rows)
        {
            for (int c = 0; c < at && c < row.Count; c++) if (c + row[c].ColSpan > at) row[c].ColSpan++;
            row.Insert(Math.Min(at, row.Count), new TableCellDef());
        }
        _t.ColW.Insert(Math.Min(at, _t.ColW.Count), 14);
        _ac = at; _c0 = _c1 = at; _ar = _r0; _r1 = _r0;
        Redraw();
    }

    private void DelCols()
    {
        if (_t.Cols <= 1) { Say("열은 하나 이상"); return; }
        for (int col = _c1; col >= _c0 && _t.Cols > 1; col--)
        {
            foreach (var row in _t.Rows)
            {
                for (int c = 0; c < col; c++) if (c + row[c].ColSpan > col) row[c].ColSpan--;
                if (col + 1 < row.Count && row[col].ColSpan > 1) { var moved = row[col].Clone(); moved.ColSpan = row[col].ColSpan - 1; row[col + 1] = moved; }
                row.RemoveAt(col);
            }
            _t.ColW.RemoveAt(col);
        }
        _c0 = _c1 = _ac = Math.Min(_c0, _t.Cols - 1);
        Redraw();
    }

    private void Merge()
    {
        if (_r0 == _r1 && _c0 == _c1) { Say("묶을 칸을 끌어서 여러 칸 고르기(또는 Shift + 누르기)"); return; }
        // 내용은 범위 안에서 처음 나오는 것을 왼쪽 위 칸으로
        TableCellDef? first = null;
        for (int i = _r0; i <= _r1 && first == null; i++)
            for (int c = _c0; c <= _c1 && first == null; c++)
            {
                var q = _t.Rows[i][c];
                if (_own[i, c] == (i, c) && (q.IsValue || q.Text.Length > 0 || q.Unit.Length > 0)) first = q.Clone();
            }
        for (int i = _r0; i <= _r1; i++) for (int c = _c0; c <= _c1; c++) _t.Rows[i][c] = new TableCellDef();
        var a = first ?? new TableCellDef();
        a.RowSpan = _r1 - _r0 + 1; a.ColSpan = _c1 - _c0 + 1;
        _t.Rows[_r0][_c0] = a;
        _ar = _r0; _ac = _c0;
        Redraw();
    }

    private void Unmerge()
    {
        int n = 0;
        Each(c => { if (c.RowSpan > 1 || c.ColSpan > 1) { c.RowSpan = 1; c.ColSpan = 1; n++; } });
        if (n == 0) { Say("묶인 칸 없음"); return; }
        Redraw();
    }

    private void ClearCells()
    {
        Each(c => { c.Text = ""; c.Key = ""; c.Formula = ""; c.Unit = ""; c.Digits = -1; c.Zero = "-"; c.Align = -1; });
        Redraw();
    }
}
