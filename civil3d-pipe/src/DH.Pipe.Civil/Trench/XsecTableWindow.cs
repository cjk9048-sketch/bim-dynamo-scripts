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
    /// <summary>★[JACK 1202 «표가 어두워서 잘 안 보임 — 테두리를 좀 밝게(너무 하얗지는 않게)»] 편집 표의 칸 테두리.</summary>
    private static readonly SolidColorBrush CellLine = new(Color.FromRgb(0x8C, 0x9A, 0xA4));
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
    private readonly DrawCanvas _canvas = new() { Height = 190, Dark = true, Interactive = true };
    private readonly ComboBox _form = new() { MinWidth = 250, Height = 28, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _formName = new() { Width = 170, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "저장할 양식의 이름" };
    private readonly TextBox _rowH = Num(64);
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly RadioButton _kText = Kind("문자"), _kValue = Kind("값"), _kFormula = Kind("수식");
    private Button? _symBtn;
    private readonly TextBox _text = new() { AcceptsReturn = true, MinHeight = 52, MaxHeight = 90, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6, 4, 6, 4) };
    private readonly TextBox _formula = new() { AcceptsReturn = true, MinHeight = 52, MaxHeight = 110, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6, 4, 6, 4), FontFamily = new FontFamily("Consolas, Malgun Gothic") };
    private readonly TextBlock _valueName = new() { Foreground = ValueInk, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _result = new() { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _unit = new() { IsEditable = true, Width = 64, Height = 26 };
    private readonly ComboBox _digits = new() { Width = 62, Height = 26 }, _zero = new() { Width = 66, Height = 26 }, _align = new() { Width = 74, Height = 26 };
    private readonly StackPanel _edText = new(), _edValue = new(), _edFormula = new();
    private readonly TextBox _find = new() { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "값 이름으로 찾기" };
    private readonly StackPanel _chips = new();
    private readonly Popup _symPop = new() { StaysOpen = false, Placement = PlacementMode.Bottom, AllowsTransparency = true };
    private TextBox? _lastBox;
    private readonly List<TextBox> _wBoxes = new();
    private readonly Dictionary<(int, int), Border> _cellBoxes = new();
    private (int R, int C)[,] _own = new (int, int)[0, 0];
    private int _r0, _c0, _r1, _c1;                 // 고른 칸들을 둘러싼 네모(줄 · 열)
    private int _ar, _ac;                           // 범위의 닻(처음 누른 칸) = 셀 속성에 보이는 칸
    private bool _drag, _sync;
    /// <summary>고른 칸들(묶음의 주인 칸) — Ctrl 로 떨어진 칸도 함께 고른다.</summary>
    private readonly HashSet<(int R, int C)> _sel = new();
    private HashSet<(int R, int C)> _selBase = new();      // Ctrl 을 누른 채 끌 때: 끌기 전에 골라 둔 칸
    private readonly HashSet<string> _openGroups = new();   // 값 가져오기에서 펼쳐 둔 묶음
    private TextBox? _inline;                               // 칸 안에서 바로 고치는 글 상자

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
    internal void PickCell(int r, int c) { _ar = r; _ac = c; SetRange(r, c, r, c, false); }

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
        Width = 1360; Height = 860; MinWidth = 760; MinHeight = 460;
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
        tools.Children.Add(Tool("행 추가", "고른 칸 아래에 행 추가", () => AddRow()));
        tools.Children.Add(Tool("행 삭제", "고른 행 지우기", () => DelRows()));
        tools.Children.Add(Tool("열 추가", "고른 칸 오른쪽에 열 추가", () => AddCol()));
        tools.Children.Add(Tool("열 삭제", "고른 열 지우기", () => DelCols()));
        var merge = Tool("셀 병합", "고른 칸들을 한 칸으로 합침(끌어서 여러 칸을 고른 뒤) — 중분류 칸", Merge);
        PipeUi.Primary(merge);
        merge.Margin = new Thickness(8, 0, 4, 4);
        tools.Children.Add(merge);
        tools.Children.Add(Tool("셀 나누기", "병합한 칸을 다시 나눔", Unmerge));
        tools.Children.Add(Tool("비우기", "고른 칸의 내용 · 단위 · 맞춤을 모두 지움(Del 키 = 내용만)", ClearCells));
        var rhLab = PipeUi.Lab("행 높이(mm)"); rhLab.Margin = new Thickness(12, 0, 5, 4);
        tools.Children.Add(rhLab);
        _rowH.Margin = new Thickness(0, 0, 0, 4);
        _rowH.LostFocus += (_, _) => ReadSizes();
        _rowH.KeyDown += (_, e) => { if (e.Key == Key.Enter) ReadSizes(); };
        tools.Children.Add(_rowH);

        var gridScroll = new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = PipeUi.View };
        var left = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        left.Children.Add(tools);
        var pv = PipeUi.CardOf("토적표 미리보기", _canvas, new Thickness(0, 8, 0, 0));
        _canvas.ToolTip = "휠 = 확대 · 축소 · 끌기 = 옮기기 · 두 번 누르기 = 맞춤";
        DockPanel.SetDock(pv, Dock.Bottom);
        left.Children.Add(pv);
        left.Children.Add(PipeUi.Frame(gridScroll));
        _grid.MouseLeftButtonUp += (_, _) => _drag = false;
        _grid.MouseLeave += (_, _) => _drag = false;

        // ════ 오른쪽: 고른 칸 + 값 목록
        var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        kinds.Children.Add(_kText); kinds.Children.Add(_kValue); kinds.Children.Add(_kFormula);
        var sym = PipeUi.Btn("기호 Ω", "㎡ · Ø · ± · ① … 기호를 골라 문자에 넣음(문자 칸일 때만)", () => { _symPop.IsOpen = true; });
        _symBtn = sym;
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

        // 단위 · 자릿수 · 0값 표시 · 맞춤 = 한 줄
        var opts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        void Opt(string lab, FrameworkElement box, bool last = false) { var l = PipeUi.Lab(lab); l.Margin = new Thickness(0, 0, 4, 0); opts.Children.Add(l); box.Margin = new Thickness(0, 0, last ? 0 : 9, 0); opts.Children.Add(box); }
        foreach (string u in new[] { "", "m", "㎡", "㎥", "㎜", "줄", "열", "EA", "%" }) _unit.Items.Add(u);
        foreach (string dg in new[] { "기본", "0", "1", "2", "3" }) _digits.Items.Add(dg);
        foreach (string z in new[] { "-", "0.00", "빈칸" }) _zero.Items.Add(z);
        foreach (string al in new[] { "왼쪽", "가운데", "오른쪽" }) _align.Items.Add(al);
        Opt("단위", _unit); Opt("자릿수", _digits); Opt("0값 표시", _zero); Opt("맞춤", _align, true);
        _unit.ToolTip = "값 뒤에 붙는 단위 — 직접 쳐 넣을 수도 있음"; _zero.ToolTip = "값이 0 일 때 적는 글";

        var ed = new StackPanel();
        ed.Children.Add(kinds);
        ed.Children.Add(_edText); ed.Children.Add(_edValue); ed.Children.Add(_edFormula);
        ed.Children.Add(opts);
        var edCard = PipeUi.CardOf("셀 속성", ed);

        // 여러 칸을 골랐으면 모두에 들어간다
        _text.TextChanged += (_, _) => { if (_sync) return; string v = _text.Text.Replace("\r\n", "\n").Replace("\n", "\\n"); Each(c => { c.Text = v; c.Key = ""; c.Formula = ""; }); Redraw(keepEditor: true); };
        _formula.TextChanged += (_, _) => { if (_sync) return; string v = _formula.Text.Replace("\r\n", " ").Replace("\n", " "); Each(c => { c.Formula = v; c.Key = ""; c.Text = ""; }); ShowResult(); Redraw(keepEditor: true); };
        _text.GotKeyboardFocus += (_, _) => _lastBox = _text;
        _formula.GotKeyboardFocus += (_, _) => _lastBox = _formula;
        void UnitNow() { if (_sync) return; string u = (_unit.Text ?? "").Trim(); Each(c => c.Unit = u); Redraw(keepEditor: true); }
        _unit.LostFocus += (_, _) => UnitNow();
        _unit.SelectionChanged += (_, _) => { if (_sync) return; Dispatcher.BeginInvoke(new Action(UnitNow)); };
        _unit.KeyDown += (_, e) => { if (e.Key == Key.Enter) UnitNow(); };
        _digits.SelectionChanged += (_, _) => { if (_sync) return; int dg = _digits.SelectedIndex - 1; Each(c => c.Digits = dg); Redraw(keepEditor: true); };
        _zero.SelectionChanged += (_, _) => { if (_sync) return; string z = _zero.SelectedIndex == 2 ? "" : (string)_zero.SelectedItem; Each(c => c.Zero = z); Redraw(keepEditor: true); };
        _align.SelectionChanged += (_, _) => { if (_sync) return; int al = _align.SelectedIndex; Each(c => c.Align = al); Redraw(keepEditor: true); };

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
        var listCard = PipeUi.CardFill("값 가져오기", listBody, new Thickness(0, 8, 0, 0));
        listCard.ToolTip = "값을 누르거나 표의 칸에 끌어다 놓기 · 빨강 = 지금은 뽑을 수 없음";
        var right = new DockPanel();
        DockPanel.SetDock(edCard, Dock.Top);
        right.Children.Add(edCard);
        right.Children.Add(listCard);

        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(470), MinWidth = 300 });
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
        PipeUi.Shell(this, "토적표 만들기", "두 번 눌러 바로 쓰기 · 끌기 / Ctrl 로 여러 칸 · Del = 지우기 · 선을 끌어 폭 조절", root, _state, basic, ok, cancel);
        // ★[JACK 1202 «창의 세로 가로를 줄였다 늘릴 수 있게»] 테두리 없는 창이라 귀퉁이 손잡이뿐이었다 → 네 변 어디서나 끌어 크기를 바꾼다
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // Del = 고른 칸의 내용 지우기(글 상자에서 치는 중이 아닐 때)
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox || Keyboard.FocusedElement is ComboBoxItem) return;
            Each(c => { c.Text = ""; c.Key = ""; c.Formula = ""; });
            Redraw();
            e.Handled = true;
        };
        _grid.Focusable = true;
        _grid.FocusVisualStyle = null;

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
            try { def.Fix(); var own = def.Owners(); for (int i = 0; i < def.Rows.Count; i++) for (int c = 0; c < def.Cols; c++) if (own[i, c] == (i, c) && TableItems.MissingOf(def.Rows[i][c], _missing, _depthLimit) != null) miss++; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        _ar = _ac = 0; _sel.Clear();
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
        AutoFit();
        int n = _t.Rows.Count, m = _t.Cols;
        _ar = Math.Clamp(_ar, 0, Math.Max(0, n - 1)); _ac = Math.Clamp(_ac, 0, Math.Max(0, m - 1));
        // 표가 바뀌어 없어진 칸은 고른 것에서 뺀다 · 하나도 없으면 닻 칸
        _sel.RemoveWhere(q => q.R >= n || q.C >= m || _own[q.R, q.C] != q);
        if (_sel.Count == 0) _sel.Add(_own[_ar, _ac]);
        Bounds();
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
                    Child = tb, BorderBrush = CellLine, BorderThickness = new Thickness(0.7), Background = why.Length > 0 ? MissFill : PipeUi.Field, Cursor = Cursors.Hand, AllowDrop = true,
                    ToolTip = why.Length > 0 ? "지금은 뽑을 수 없음 — " + why : cell.Formula.Length > 0 ? "수식: " + cell.Formula : cell.Key.Length > 0 ? "값: " + NameOf(cell.Key) : null,
                };
                int ri = i, ci = c;
                box.MouseLeftButtonDown += (_, e) =>
                {
                    Keyboard.Focus(_grid);
                    // 두 번 누르기 = 그 칸에 바로 쓴다(문자 칸일 때만)
                    if (e.ClickCount == 2) { _ar = ri; _ac = ci; SetRange(ri, ci, ri, ci, false); if (!_t.Rows[ri][ci].IsValue) BeginInline(ri, ci); e.Handled = true; return; }
                    bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) SetRange(_ar, _ac, ri, ci, ctrl);
                    else if (ctrl)
                    {
                        // Ctrl = 떨어진 칸을 더하거나 뺀다
                        if (_sel.Contains((ri, ci)) && _sel.Count > 1) { _sel.Remove((ri, ci)); _selBase = new(_sel); Bounds(); Paint(); FillEditor(); _drag = false; e.Handled = true; return; }
                        _selBase = new(_sel); _ar = ri; _ac = ci; SetRange(ri, ci, ri, ci, true);
                    }
                    else { _selBase.Clear(); _ar = ri; _ac = ci; SetRange(ri, ci, ri, ci, false); }
                    _drag = true;
                    e.Handled = true;
                };
                box.MouseEnter += (_, e) => { if (_drag && e.LeftButton == MouseButtonState.Pressed) SetRange(_ar, _ac, ri, ci, Keyboard.Modifiers.HasFlag(ModifierKeys.Control)); };
                box.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                box.Drop += (_, e) =>
                {
                    if (e.Data.GetData(DragFormat) is not string key) return;
                    _ar = ri; _ac = ci; _sel.Clear(); _sel.Add((ri, ci)); Bounds();
                    PutValue(key);
                    e.Handled = true;
                };
                Grid.SetRow(box, i + 1); Grid.SetColumn(box, c + 1);
                Grid.SetRowSpan(box, cell.RowSpan); Grid.SetColumnSpan(box, cell.ColSpan);
                _grid.Children.Add(box);
                _cellBoxes[(i, c)] = box;
            }
        // ★[JACK 1202 «표의 선을 눌러서 끌어 열 넓이 · 칸 높이 조정»] 열 경계 · 행 경계마다 보이지 않는 손잡이
        for (int c = 0; c < m; c++)
        {
            int col = c;
            var th = new Thumb { Width = 7, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3.5, 0), Cursor = Cursors.SizeWE, Opacity = 0, ToolTip = "끌어서 열 폭 조절" };
            th.DragDelta += (_, e) =>
            {
                _t.ColW[col] = Math.Clamp(_t.ColW[col] + e.HorizontalChange / K, 5, 200);
                _grid.ColumnDefinitions[col + 1].Width = new GridLength(Math.Max(40, _t.ColW[col] * K));
                if (col < _wBoxes.Count) _wBoxes[col].Text = _t.ColW[col].ToString("0.#", CultureInfo.InvariantCulture);
            };
            th.DragCompleted += (_, _) => { _t.ColW[col] = Math.Round(_t.ColW[col], 1); Redraw(keepEditor: true); };
            Grid.SetColumn(th, c + 1); Grid.SetRow(th, 0); Grid.SetRowSpan(th, n + 1); Panel.SetZIndex(th, 5);
            _grid.Children.Add(th);
        }
        for (int i = 0; i < n; i++)
        {
            int row = i;
            var th = new Thumb { Height = 7, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -3.5), Cursor = Cursors.SizeNS, Opacity = 0, ToolTip = "끌어서 행 높이 조절(모든 행이 같은 높이)" };
            th.DragDelta += (_, e) =>
            {
                _t.RowH = Math.Clamp(_t.RowH + e.VerticalChange / K / (row + 1), 3, 20);
                double px = Math.Max(26, _t.RowH * K);
                for (int q = 1; q < _grid.RowDefinitions.Count; q++) _grid.RowDefinitions[q].Height = new GridLength(px);
                _sync = true; _rowH.Text = _t.RowH.ToString("0.#", CultureInfo.InvariantCulture); _sync = false;
            };
            th.DragCompleted += (_, _) => { _t.RowH = Math.Round(_t.RowH, 1); Redraw(keepEditor: true); };
            Grid.SetRow(th, i + 1); Grid.SetColumn(th, 0); Grid.SetColumnSpan(th, m + 1); Panel.SetZIndex(th, 5);
            _grid.Children.Add(th);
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
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>
    /// ★[JACK 1202 «글씨가 넘치면 칸 넓이는 자동으로 늘어날 것»] 칸의 글이 열 폭을 넘으면 그 열을 넓힌다(줄이지는 않는다).
    /// 병합한 칸은 걸친 열들의 합으로 보고, 모자라면 마지막 열을 넓힌다.
    /// </summary>
    private void AutoFit()
    {
        double th = Math.Min(2.3, _t.RowH * 0.5);
        for (int pass = 0; pass < 2; pass++)                    // 한 열짜리 칸 먼저 · 그다음 병합한 칸
            for (int i = 0; i < _t.Rows.Count; i++)
                for (int c = 0; c < _t.Cols; c++)
                {
                    if (_own[i, c] != (i, c)) continue;
                    var cell = _t.Rows[i][c];
                    if ((cell.ColSpan > 1) != (pass == 1)) continue;
                    string text = TableItems.CellText(_sample, cell, _depthLimit).Replace("\\n", "\n");
                    if (text.Length == 0) continue;
                    double need = text.Split('\n').Max(l => DrawList.TextWidth(l, th)) + 2.6;
                    double have = 0;
                    for (int q = 0; q < cell.ColSpan; q++) have += _t.ColW[c + q];
                    if (need > have + 0.05) _t.ColW[c + cell.ColSpan - 1] = Math.Min(200, Math.Ceiling((_t.ColW[c + cell.ColSpan - 1] + need - have) * 2) / 2);
                }
    }

    /// <summary>칸 안에서 바로 쓴다(엑셀처럼) — Enter = 끝 · Alt + Enter = 줄바꿈 · Esc = 그만.</summary>
    private void BeginInline(int r, int c)
    {
        EndInline(true);
        var cell = _t.Rows[r][c];
        var tb = new TextBox
        {
            Text = cell.Text.Replace("\\n", "\n"), AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(3, 0, 3, 0), BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1.6), Tag = (r, c), FontSize = 12,
        };
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { EndInline(false); e.Handled = true; }
            else if ((e.Key == Key.Enter || e.SystemKey == Key.Enter) && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) { int at = tb.CaretIndex; tb.Text = tb.Text.Insert(at, "\n"); tb.CaretIndex = at + 1; e.Handled = true; }
            else if (e.Key == Key.Enter) { EndInline(true); e.Handled = true; }
        };
        tb.LostKeyboardFocus += (_, _) => { if (ReferenceEquals(_inline, tb)) EndInline(true); };
        Grid.SetRow(tb, r + 1); Grid.SetColumn(tb, c + 1); Grid.SetRowSpan(tb, cell.RowSpan); Grid.SetColumnSpan(tb, cell.ColSpan); Panel.SetZIndex(tb, 9);
        _grid.Children.Add(tb);
        _inline = tb;
        tb.Focus(); tb.SelectAll();
    }

    private void EndInline(bool keep)
    {
        var tb = _inline;
        if (tb == null) return;
        _inline = null;
        var (r, c) = ((int, int))tb.Tag;
        if (keep && r < _t.Rows.Count && c < _t.Cols) { var cell = _t.Rows[r][c]; cell.Text = tb.Text.Replace("\r\n", "\n").Replace("\n", "\\n"); cell.Key = ""; cell.Formula = ""; }
        _grid.Children.Remove(tb);
        Redraw();
    }

    /// <summary>고른 칸들을 둘러싼 네모(행 · 열 더하기 · 빼기 · 병합의 기준).</summary>
    private void Bounds()
    {
        if (_sel.Count == 0) { _r0 = _r1 = _ar; _c0 = _c1 = _ac; return; }
        _r0 = _sel.Min(q => q.R); _c0 = _sel.Min(q => q.C);
        _r1 = _sel.Max(q => q.R + _t.Rows[q.R][q.C].RowSpan - 1); _c1 = _sel.Max(q => q.C + _t.Rows[q.R][q.C].ColSpan - 1);
    }

    /// <summary>네모 범위를 고른다(병합한 칸이 다 들어가게 넓힌다) — add = 전에 골라 둔 것(Ctrl)에 더한다.</summary>
    private void SetRange(int ra, int ca, int rb, int cb, bool add)
    {
        if (_t.Rows.Count == 0) return;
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
        _sel.Clear();
        if (add) foreach (var q in _selBase) _sel.Add(q);
        for (int i = r0; i <= r1; i++) for (int c = c0; c <= c1; c++) _sel.Add(_own[i, c]);
        Bounds();
        Paint();
        FillEditor();
    }

    private void Paint()
    {
        foreach (var (key, box) in _cellBoxes)
        {
            bool on = _sel.Contains(key);
            var cell = _t.Rows[key.Item1][key.Item2];
            bool miss = TableItems.MissingOf(cell, _missing, _depthLimit) != null;
            box.Background = on ? SelFill : miss ? MissFill : PipeUi.Field;
            box.BorderBrush = on ? PipeUi.Accent : CellLine;
            box.BorderThickness = new Thickness(on ? 1.6 : 0.7);
        }
    }

    /// <summary>셀 속성에 보이는 칸 = 마지막에 누른 칸(없으면 고른 것 가운데 첫 칸).</summary>
    private TableCellDef Cur
    {
        get
        {
            var a = _own[Math.Clamp(_ar, 0, _t.Rows.Count - 1), Math.Clamp(_ac, 0, _t.Cols - 1)];
            if (!_sel.Contains(a) && _sel.Count > 0) a = _sel.OrderBy(q => q.R).ThenBy(q => q.C).First();
            return _t.Rows[a.R][a.C];
        }
    }

    /// <summary>고른 칸마다.</summary>
    private void Each(Action<TableCellDef> act)
    {
        if (_t.Rows.Count == 0) return;
        foreach (var q in _sel.ToList()) if (q.R < _t.Rows.Count && q.C < _t.Cols) act(_t.Rows[q.R][q.C]);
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
        // 맞춤을 따로 안 정한 칸은 지금 적용되는 맞춤을 보인다(문자 = 가운데 · 값 = 오른쪽)
        _align.SelectedIndex = c.Align >= 0 ? Math.Clamp(c.Align, 0, 2) : c.IsValue || (c.Text.Length == 0 && c.Unit.Length > 0) ? 2 : 1;
        _sync = false;
        ShowKind(kind);
        ShowResult();
    }

    private void ShowKind(int kind)
    {
        _edText.Visibility = kind == 0 ? Visibility.Visible : Visibility.Collapsed;
        _edValue.Visibility = kind == 1 ? Visibility.Visible : Visibility.Collapsed;
        _edFormula.Visibility = kind == 2 ? Visibility.Visible : Visibility.Collapsed;
        // 기호는 문자 칸에만 넣는다
        if (_symBtn != null) { _symBtn.IsEnabled = kind == 0; _symBtn.Opacity = kind == 0 ? 1 : 0.4; }
    }

    private void KindChanged()
    {
        int kind = _kFormula.IsChecked == true ? 2 : _kValue.IsChecked == true ? 1 : 0;
        Each(c =>
        {
            if (kind == 0) { c.Key = ""; c.Formula = ""; }
            else if (kind == 1) { c.Formula = ""; c.Text = ""; }
            else { c.Key = ""; c.Text = ""; if (c.Digits < 0) c.Digits = 2; }
        });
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
        foreach (var q in _sel.ToList())
        {
            var c = _t.Rows[q.R][q.C];
            c.Key = key; c.Formula = ""; c.Text = "";
            if (!TableItems.IsText(key))
            {
                if (c.Unit.Length == 0) c.Unit = it?.Unit ?? "";
                if (c.Digits < 0) c.Digits = 2;
            }
            // 왼쪽 칸이 비어 있으면 그 항목의 이름을 적어 준다(이름 | 값 을 한 번에)
            if (q.C > 0)
            {
                var (lr, lc) = _own[q.R, q.C - 1];
                var leftCell = _t.Rows[lr][lc];
                if (!_sel.Contains((lr, lc)) && !leftCell.IsValue && leftCell.Text.Length == 0 && leftCell.Unit.Length == 0) leftCell.Text = it?.Name ?? "";
            }
        }
        _sync = true; _kValue.IsChecked = true; _sync = false;
        Redraw();
    }

    private void InsertSymbol(string sm)
    {
        _symPop.IsOpen = false;
        if (_kText.IsChecked != true) return;
        if (_inline != null) { int ai = Math.Clamp(_inline.CaretIndex, 0, _inline.Text.Length); _inline.Text = _inline.Text.Insert(ai, sm); _inline.CaretIndex = ai + sm.Length; _inline.Focus(); return; }
        int at = Math.Clamp(_text.CaretIndex, 0, _text.Text.Length);
        _text.Text = _text.Text[..at] + sm + _text.Text[at..];
        _text.CaretIndex = at + sm.Length;
        _text.Focus();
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
            // ★[JACK 1202 «값 가져오기의 각 항목은 접이식 · 접어 놓을 것 · 이름 뒤에 «속성»»] 묶음 머리를 누르면 펼치고 접는다(찾는 중에는 다 펼친다)
            string gname = grp.Key;
            bool open = find.Length > 0 || _openGroups.Contains(gname);
            int missN = hit.Count(i => _missing(i.Key) != null);
            var headText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = PipeUi.Ink };
            headText.Inlines.Add(new System.Windows.Documents.Run((open ? "▾  " : "▸  ") + gname + " 속성"));
            headText.Inlines.Add(new System.Windows.Documents.Run($"   {hit.Count}") { Foreground = PipeUi.Sub, FontWeight = FontWeights.Normal, FontSize = 11 });
            if (missN > 0) headText.Inlines.Add(new System.Windows.Documents.Run($"   뽑을 수 없음 {missN}") { Foreground = MissInk, FontWeight = FontWeights.Normal, FontSize = 11 });
            var head = new Border { Child = headText, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand };
            head.MouseLeftButtonUp += (_, _) => { if (!_openGroups.Remove(gname)) _openGroups.Add(gname); FillChips(); };
            _chips.Children.Add(head);
            if (!open) continue;
            var wrap = new WrapPanel { Margin = new Thickness(4, 0, 0, 6) };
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
                    try { DragDrop.DoDragDrop(b, new DataObject(DragFormat, key), DragDropEffects.Copy); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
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
        _ar = at; _ac = _c0; _sel.Clear();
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
        _ar = Math.Min(_r0, _t.Rows.Count - 1); _sel.Clear();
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
        _ac = at; _ar = _r0; _sel.Clear();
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
        _ac = Math.Min(_c0, _t.Cols - 1); _sel.Clear();
        Redraw();
    }

    private void Merge()
    {
        if (_sel.Count < 2) { Say("병합할 칸을 끌어서 여러 칸 고르기(또는 Shift · Ctrl + 누르기)"); return; }
        // 고른 칸들을 둘러싼 네모를 한 칸으로(병합한 칸이 걸쳐 있으면 그 칸까지)
        SetRange(_r0, _c0, _r1, _c1, false);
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
        _ar = _r0; _ac = _c0; _sel.Clear();
        Redraw();
    }

    private void Unmerge()
    {
        int n = 0;
        Each(c => { if (c.RowSpan > 1 || c.ColSpan > 1) { c.RowSpan = 1; c.ColSpan = 1; n++; } });
        if (n == 0) { Say("병합한 칸 없음"); return; }
        Redraw();
    }

    private void ClearCells()
    {
        Each(c => { c.Text = ""; c.Key = ""; c.Formula = ""; c.Unit = ""; c.Digits = -1; c.Zero = "-"; c.Align = -1; });
        Redraw();
    }
}
