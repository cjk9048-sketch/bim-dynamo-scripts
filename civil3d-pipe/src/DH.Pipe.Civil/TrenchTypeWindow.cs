using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// 숫자 칸 + 위 · 아래 화살표(JACK 1201 «매개변수 옆에 위아래 화살표 · 쳐 넣는 것도 가능» → «화살표 단추 퀄리티를 높여»).
/// 칸 오른쪽에 붙은 얇은 기둥 — 갈매기 꼴 화살표 둘, 마우스를 올리면 옅은 청록.
/// </summary>
internal sealed class NumBox : DockPanel
{
    internal readonly TextBox Box = new() { Height = 28, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly double _step, _min, _max;
    private double _last;
    internal event Action? Changed;

    internal NumBox(double step, double min, double max, double width = 62, string tip = "")
    {
        _step = step; _min = min; _max = max;
        Margin = new Thickness(0, 0, 6, 6);
        Box.Width = width;
        if (tip.Length > 0) Box.ToolTip = tip;
        var spin = new UniformGrid { Rows = 2, Columns = 1 };
        spin.Children.Add(Arrow(up: true));
        spin.Children.Add(Arrow(up: false));
        var pill = new Border
        {
            Width = 20, Height = 28, Margin = new Thickness(-1, 0, 0, 0), Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(0, 5, 5, 0), Child = spin, ClipToBounds = true,
        };
        SetDock(pill, Dock.Right);
        Children.Add(pill);
        Children.Add(Box);
        Box.TextChanged += (_, _) => Changed?.Invoke();
        Box.PreviewMouseWheel += (_, e) => { if (Box.IsKeyboardFocusWithin) { Bump(e.Delta > 0 ? +1 : -1); e.Handled = true; } };
        Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Up) { Bump(+1); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Down) { Bump(-1); e.Handled = true; }
        };
        IsEnabledChanged += (_, _) => pill.Opacity = IsEnabled ? 1 : 0.45;
    }

    /// <summary>테두리 없는 화살표 단추(갈매기 꼴 선) — 올리면 옅은 청록 · 누르면 조금 더 짙게.</summary>
    private RepeatButton Arrow(bool up)
    {
        var chevron = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(up ? "M 0,4 L 4,0 L 8,4" : "M 0,0 L 4,4 L 8,0"), Stroke = PipeUi.Sub, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        var back = new Border { Background = Brushes.Transparent, Child = chevron };
        var b = new RepeatButton { Focusable = false, Delay = 350, Interval = 80, Cursor = System.Windows.Input.Cursors.Hand, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0 };
        // 회사 모양표의 단추 틀을 쓰지 않는다(작은 칸에 두꺼운 테가 생긴다) — 내용만 그리는 틀
        var tpl = new ControlTemplate(typeof(RepeatButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        b.Template = tpl;
        b.Content = back;
        b.MouseEnter += (_, _) => { back.Background = PipeUi.Tint; chevron.Stroke = PipeUi.Accent; };
        b.MouseLeave += (_, _) => { back.Background = Brushes.Transparent; chevron.Stroke = PipeUi.Sub; };
        b.PreviewMouseLeftButtonDown += (_, _) => back.Background = PipeUi.Line;
        b.PreviewMouseLeftButtonUp += (_, _) => back.Background = PipeUi.Tint;
        b.Click += (_, _) => Bump(up ? +1 : -1);
        return b;
    }

    private void Bump(int dir)
    {
        if (!IsEnabled) return;
        Value = Math.Clamp(Math.Round((Value + dir * _step) / _step) * _step, _min, _max);
    }

    internal double Value
    {
        get
        {
            if (double.TryParse((Box.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) _last = Math.Clamp(v, _min, _max);
            return _last;
        }
        set { _last = Math.Clamp(value, _min, _max); Box.Text = _last.ToString("0.###", CultureInfo.InvariantCulture); }
    }
}

/// <summary>
/// ★[JACK 1201 «터파기 횡단 작성기» → «유형 자체에 방식을 다 넣어(Open Cut · 가시설들) · 유형 옆에 "기본으로 지정" 체크 · 횡단 이름 ·
///   "터파기 횡단 설정"은 유형에 따라 항목이 바뀌게 · 가시설 체크 · 종류는 뺌»]
/// 횡단 = 이름 붙인 표준횡단 한 벌(유형 = 터파기 방식). 하나를 «기본»으로 지정하면 구간을 안 정한 곳에 쓰인다.
/// 값을 고치면 오른쪽 그림이 치수와 함께 바로 바뀐다. 가시설 유형의 모양은 뒤에 3D 모형의 바탕이 된다.
/// </summary>
internal sealed class TrenchTypeWindow : Window
{
    private const string BaseName = "기본";
    private readonly Standards _std;
    private readonly List<TrenchType> _list = new();
    /// <summary>창을 열 때의 이름(목록과 같은 순서 · 새로 만든 것은 "") — 이름이 바뀐 횡단을 쓰던 구간을 따라 고치는 데 쓴다.</summary>
    private readonly List<string> _orig = new();
    private int _defIx = -1;
    private readonly ComboBox _pick = Combo(190);
    private readonly ComboBox _kind = Combo(150);
    private readonly CheckBox _isDefault = new() { Content = "기본으로 지정", Foreground = PipeUi.Ink, Margin = new Thickness(2, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "구간을 따로 안 정한 곳에 쓰는 횡단 — 하나만 지정됨" };
    private readonly TextBox _name = new() { Width = 190, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    private readonly Dictionary<string, NumBox> _num = new();
    private readonly Dictionary<string, FrameworkElement> _cell = new();
    private readonly ComboBox _surface = Combo(140);
    private readonly ComboBox _protect = Combo(190);
    private readonly StackPanel _layerRows = new();
    private readonly StackPanel _layerAdd = new() { Width = 118, Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel _grpPave = new(), _grpProtect = new();
    private readonly TextBlock _paveNote = PipeUi.Note("");
    private readonly List<PaveLayer> _layers = new();
    private readonly NumBox _od = new(0.05, 0.05, 5, 54), _cover = new(0.1, 0.1, 15, 54);
    private readonly DrawCanvas _canvas = new() { MinHeight = 320, Interactive = true };
    private readonly TextBlock _info = new() { Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _state = new() { Foreground = PipeUi.Warn, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private int _cur;
    private bool _loading;

    /// <summary>유형 = 터파기 방식(횡단을 그릴 수 있는 것 — 하천 횡단 · 추진은 구간에서 정한다).</summary>
    private static readonly MethodKind[] Kinds = { MethodKind.Open, MethodKind.ShoreSk, MethodKind.ShoreTs, MethodKind.HPile, MethodKind.SheetPile };
    private static readonly SurfaceKind[] Surfaces = { SurfaceKind.Asphalt, SurfaceKind.Concrete, SurfaceKind.Block, SurfaceKind.Unpaved };
    private static readonly string[] SurfaceNames = { "아스콘 포장", "콘크리트 포장", "보도블록", "비포장(토사)" };
    private static readonly string[] SlopeKeys = { "SlopeSoil", "SlopeWr", "SlopeRock" };
    /// <summary>새 횡단의 처음 구배(JACK 1201 «디폴트 기본 구배는 1:0.3»).</summary>
    private const double DefaultSlope = 0.3;
    /// <summary>층 더하기 단추: 이름 · 처음 두께 · 수직 절단.</summary>
    private static readonly (string Name, double Thk, bool Vert)[] LayerKinds =
    {
        ("표층", 0.05, true), ("중간층", 0.06, true), ("기층", 0.10, true), ("콘크리트 포장", 0.20, true), ("보도블록", 0.06, true), ("모래", 0.04, true),
        ("보조기층", 0.20, false), ("동상방지층", 0.20, false), ("선택층", 0.20, false), ("직접 입력", 0.10, false),
    };

    internal bool Ok { get; private set; }
    /// <summary>모든 횡단(기본으로 지정한 것 포함).</summary>
    internal List<TrenchType> Types => _list.ToList();
    /// <summary>기본으로 지정한 횡단의 이름(없으면 "").</summary>
    internal string DefaultName => _defIx >= 0 && _defIx < _list.Count ? _list[_defIx].Name : "";
    /// <summary>이름이 바뀐 횡단(옛 이름 → 새 이름) — 그 횡단을 쓰던 구간을 따라 고친다.</summary>
    internal Dictionary<string, string> Renamed
    {
        get
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i < _list.Count; i++) if (_orig[i].Length > 0 && _orig[i] != _list[i].Name) d[_orig[i]] = _list[i].Name;
            return d;
        }
    }

    internal static TrenchTypeWindow ShowIt(Standards std, IEnumerable<TrenchType> types, string defaultName, double od, double cover, string? open = null)
    {
        var w = new TrenchTypeWindow(std, types, defaultName, od, cover, open);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    /// <summary>화면 밖 그리기 · 시험용(Civil 없이).</summary>
    internal static TrenchTypeWindow Make(Standards std, IEnumerable<TrenchType> types, string? open = null, string defaultName = "") => new(std, types, defaultName, 0, 0, open);

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 28, Margin = new Thickness(0, 0, 6, 6) };
    private static TextBlock Lab(string t) => PipeUi.Lab(t);

    /// <summary>처음 값의 횡단 하나(Open Cut · 아스콘 · 구배 1:0.3).</summary>
    private TrenchType Fresh(string name)
    {
        var t = TrenchType.From(_std, name);
        t.SlopeSoil = t.SlopeWr = t.SlopeRock = DefaultSlope;
        t.Surface = SurfaceKind.Asphalt;
        t.Layers = PaveLayer.Defaults(SurfaceKind.Asphalt, _std);
        return t;
    }

    private TrenchTypeWindow(Standards std, IEnumerable<TrenchType> types, string defaultName, double od, double cover, string? open)
    {
        _std = std.Clone();
        foreach (var t in types) { _list.Add(t.Clone()); _orig.Add(t.Name); }
        if (_list.Count == 0) { _list.Add(Fresh(BaseName)); _orig.Add(""); _defIx = 0; }
        else _defIx = defaultName.Length > 0 ? _list.FindIndex(x => x.Name == defaultName) : -1;
        _od.Value = od > 0.01 ? od : 0.3;
        _cover.Value = cover > 0.01 ? cover : 1.2;
        if (open != null) _cur = Math.Max(0, _list.FindIndex(x => x.Name == open));
        else if (_defIx >= 0) _cur = _defIx;

        Width = 1560; Height = 860; MinWidth = 1180; MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ════ 옵션 첫 줄: 횡단(목록 · 유형 · 이름) · 터파기 횡단 설정 · 관 보호공
        var colA = new StackPanel { Width = 336, Margin = new Thickness(0, 0, 8, 0) };
        var cType = new StackPanel();
        cType.Children.Add(Row(Lab("횡단 목록"), _pick));
        cType.Children.Add(Row(PipeUi.Btn("새 횡단", "지금 값으로 새 횡단을 만듦", AddType), PipeUi.Btn("지우기", "이 횡단을 지움 — 쓰던 구간은 기본으로", DelType)));
        foreach (var k in Kinds) _kind.Items.Add(MethodSpan.NameOf(k));
        _kind.ToolTip = "터파기 방식 — 고른 방식에 따라 아래 «터파기 횡단 설정»의 항목이 바뀜";
        cType.Children.Add(Row(Lab("유형"), _kind, _isDefault));
        cType.Children.Add(Row(Lab("횡단 이름"), _name));
        colA.Children.Add(PipeUi.CardOf("횡단", cType));

        // 유형에 따라 보이는 칸이 바뀐다: Open Cut = 구배 셋 · 흙막이 = 근입 깊이
        var g1 = new UniformGrid { Columns = 2 };
        void Add(string key, string label, double step, double max, string tip)
        {
            var c = Cell(label, Num(key, step, 0, max, tip));
            _cell[key] = c;
            g1.Children.Add(c);
        }
        Add("Clearance", "관 옆 여유(m)", 0.05, 5, "관 바깥에서 터파기 바닥 끝까지(한쪽)");
        Add("SlopeSoil", "토사 구배 1 :", 0.1, 5, "굴착 구배(토사) — 0 = 수직");
        Add("SlopeWr", "풍화암 구배 1 :", 0.1, 5, "굴착 구배(풍화암)");
        Add("SlopeRock", "연암 구배 1 :", 0.1, 5, "굴착 구배(연암 · 보통암)");
        Add("Embed", "근입 깊이(m)", 0.5, 20, "흙막이가 터파기 바닥 아래로 들어가는 깊이 — 0 = 기준값");
        Add("ZoneTop", "관 상단(m)", 0.05, 2, "관주위 되메우기(모래) 윗면 = 관 윗면 + 이 값");
        Add("Bedding", "관 하단(m)", 0.05, 2, "관 아래 모래부설 두께");
        colA.Children.Add(PipeUi.CardOf("터파기 횡단 설정", g1));

        foreach (var k in new[] { ProtectKind.None, ProtectKind.Full, ProtectKind.Half, ProtectKind.Slab }) _protect.Items.Add(Protect.NameOf(k));
        _grpProtect.Children.Add(_protect);
        _grpProtect.Children.Add(Row(Lab("두께(m)"), Num("ProtectT", 0.05, 0.05, 2, "보호공 콘크리트 두께")));
        colA.Children.Add(PipeUi.CardOf("관 보호공", _grpProtect));

        // ════ 옵션 둘째 줄: 지표 · 포장 층(층 줄 + 옆에 더하기 단추)
        var colB = new StackPanel { Width = 506, Margin = new Thickness(0, 0, 10, 0) };
        foreach (string s in SurfaceNames) _surface.Items.Add(s);
        _grpPave.Children.Add(Row(Lab("지표"), _surface));
        _grpPave.Children.Add(Row(Lab("포장 절단 여유(m)"), Num("PaveCutExtra", 0.05, 0, 2, "포장을 자르는 선이 터파기 윗폭보다 바깥으로 나가는 거리(한쪽) — 그림 위쪽의 «절단 여유»"), Lab("윗폭 바깥으로 더 자르는 폭(한쪽)")));
        _grpPave.Children.Add(_paveNote);
        _layerAdd.Children.Add(new TextBlock { Text = "층 더하기", Foreground = PipeUi.Sub, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
        foreach (var (name, thk, vert) in LayerKinds)
        {
            var b = new Button { Content = "+ " + name, Height = 25, Padding = new Thickness(10, 0, 8, 0), Margin = new Thickness(0, 0, 0, 4), FontSize = 11.5, Foreground = PipeUi.Accent, HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = "이 층을 맨 아래에 더함" };
            b.Click += (_, _) => { _layers.Add(new PaveLayer { Name = name == "직접 입력" ? "층" : name, Thk = thk, Vertical = vert && _layers.All(l => l.Vertical) }); FillLayers(); Preview(); };
            _layerAdd.Children.Add(b);
        }
        var layerGrid = new DockPanel();
        DockPanel.SetDock(_layerAdd, Dock.Right);
        layerGrid.Children.Add(_layerAdd);
        layerGrid.Children.Add(_layerRows);
        _grpPave.Children.Add(layerGrid);
        colB.Children.Add(PipeUi.CardOf("지표 · 포장 층", _grpPave));

        var options = new StackPanel { Orientation = Orientation.Horizontal };
        options.Children.Add(colA);
        options.Children.Add(colB);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = options };

        // ════ 뷰: 그림(휠 = 확대 · 끌기 = 옮기기) + 그 안의 조건(관 외경 · 토피) + m당 수량
        var cond = new StackPanel { Orientation = Orientation.Horizontal };
        cond.Children.Add(Lab("관 외경(m)")); cond.Children.Add(_od);
        cond.Children.Add(Lab("토피(m)")); cond.Children.Add(_cover);
        var condBox = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x22, 0x24, 0x27)), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 4, 1), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Child = cond,
            ToolTip = "예시 그림의 조건 — 횡단에 저장되지 않음(그림만 바뀜) · 그림: 휠 = 확대 · 축소 · 끌기 = 옮기기 · 두 번 누르기 = 맞춤",
        };
        var view = new Grid();
        view.Children.Add(_canvas);
        view.Children.Add(condBox);

        var root = new DockPanel();
        DockPanel.SetDock(scroll, Dock.Left);
        root.Children.Add(scroll);
        var infoCard = PipeUi.CardOf("m당 수량", _info, new Thickness(0, 8, 0, 0));
        DockPanel.SetDock(infoCard, Dock.Bottom);
        root.Children.Add(infoCard);
        root.Children.Add(PipeUi.Frame(view));

        var ok = PipeUi.Btn("저장", "횡단을 저장 — 구간에 지정한 횡단은 단면 · 평면 테두리 · 수량이 바로 바뀜", () => { if (Store()) { Ok = true; Close(); } }, primary: true);
        var cancel = PipeUi.Btn("취소", "바꾸지 않고 닫기", Close);
        cancel.IsCancel = true;
        PipeUi.Shell(this, "터파기 횡단 작성기", "유형별 표준횡단 — 값을 고치면 그림 · 치수가 바로 바뀜", root, _state, cancel, ok);

        // ---- 사건
        _pick.SelectionChanged += (_, _) =>
        {
            if (_loading || _pick.SelectedIndex < 0) return;
            int to = _pick.SelectedIndex;
            if (!Store()) { _loading = true; _pick.SelectedIndex = _cur; _loading = false; return; }
            _cur = to;
            Load();
        };
        _name.LostFocus += (_, _) => { if (!_loading && Store()) FillPick(); };
        _kind.SelectionChanged += (_, _) => { if (!_loading) { Shape(); Preview(); } };
        _isDefault.Click += (_, _) => SetDefault(_isDefault.IsChecked == true);
        _protect.SelectionChanged += (_, _) => { if (!_loading) { Shape(); Preview(); } };
        _surface.SelectionChanged += (_, _) =>
        {
            if (_loading || _surface.SelectedIndex < 0) return;
            // 지표를 바꾸면 그 지표의 기준 층으로 다시 채운다
            var kind = Surfaces[_surface.SelectedIndex];
            _layers.Clear();
            if (kind != SurfaceKind.Unpaved) _layers.AddRange(PaveLayer.Defaults(kind, _std));
            FillLayers(); Shape(); Preview();
        };
        _od.Changed += () => { if (!_loading) Preview(); };
        _cover.Changed += () => { if (!_loading) Preview(); };
        FillPick();
        Load();
    }

    private NumBox Num(string key, double step, double min, double max, string tip)
    {
        var n = new NumBox(step, min, max, 62, tip);
        n.Changed += () => { if (!_loading) Preview(); };
        _num[key] = n;
        return n;
    }

    private static StackPanel Cell(string label, UIElement box)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        cell.Children.Add(new TextBlock { Text = label, Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2) });
        var row = new WrapPanel();
        row.Children.Add(box);
        cell.Children.Add(row);
        return cell;
    }

    private static WrapPanel Row(params UIElement[] items)
    {
        var w = new WrapPanel();
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private void FillPick()
    {
        _loading = true;
        try
        {
            _pick.Items.Clear();
            for (int i = 0; i < _list.Count; i++) _pick.Items.Add(_list[i].Name + (i == _defIx ? "  ✓ 기본" : ""));
            _pick.SelectedIndex = Math.Clamp(_cur, 0, _list.Count - 1);
        }
        finally { _loading = false; }
    }

    /// <summary>아직 안 쓴 이름 «횡단 n».</summary>
    private string FreeName()
    {
        for (int n = 1; ; n++) { string s = $"횡단 {n}"; if (_list.All(x => x.Name != s)) return s; }
    }

    /// <summary>«기본으로 지정»을 켜고 끈다 — 기본은 하나뿐이고 이름은 «기본»으로 고정된다.</summary>
    private void SetDefault(bool on)
    {
        if (on)
        {
            // 앞서 기본이던 횡단은 제 이름을 얻는다
            if (_defIx >= 0 && _defIx != _cur && _defIx < _list.Count) _list[_defIx].Name = FreeName();
            int other = _list.FindIndex(x => x.Name == BaseName);
            if (other >= 0 && other != _cur) _list[other].Name = FreeName();
            _defIx = _cur;
            _name.Text = BaseName;
        }
        else
        {
            if (_defIx == _cur) _defIx = -1;
            _list[_cur].Name = "";
            _name.Text = FreeName();
        }
        _name.IsEnabled = !on;
        if (Store()) FillPick();
        Preview();
    }

    private static Button Mini(string glyph, string tip, bool enabled, Action run)
    {
        var b = new Button { Content = glyph, Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 3, 6), ToolTip = tip, IsEnabled = enabled, Foreground = PipeUi.Ink };
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>층 목록 → 줄(이름 · 두께 · 수직 절단 · 위로 · 아래로 · 지우기).</summary>
    private void FillLayers()
    {
        _layerRows.Children.Clear();
        for (int i = 0; i < _layers.Count; i++)
        {
            int ix = i;
            var l = _layers[i];
            var name = new TextBox { Text = l.Name, Width = 86, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = "층 이름 — 그림에 적힘" };
            name.TextChanged += (_, _) => { l.Name = (name.Text ?? "").Trim(); if (!_loading) Preview(); };
            var thk = new NumBox(0.01, 0.01, 2, 58, "두께 T(m)");
            thk.Value = l.Thk;
            thk.Changed += () => { l.Thk = thk.Value; if (!_loading) Preview(); };
            var vert = new CheckBox { Content = "수직", Foreground = PipeUi.Ink, IsChecked = l.Vertical, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = "이 층을 수직으로 끊음(절단 · 깨기 · 복구 대상) — 위에서부터 이어진 층만" };
            vert.Click += (_, _) =>
            {
                // 수직 절단은 위에서부터 이어져야 한다: 켜면 위 층도 켜고, 끄면 아래 층도 끈다
                bool on = vert.IsChecked == true;
                for (int k = 0; k < _layers.Count; k++) if (on ? k <= ix : k >= ix) _layers[k].Vertical = on;
                FillLayers(); Preview();
            };
            // ★[JACK 1202 «값만 바뀌는데 박스도 위아래로 이동하는 듯한 애니메이션»] 자리를 바꾼 두 줄이 제 옛 자리에서 미끄러져 들어온다
            void Slide(int row, int dir)
            {
                if (row < 0 || row >= _layerRows.Children.Count || _layerRows.Children[row] is not FrameworkElement fe) return;
                const double step = 34;                       // 줄 높이(칸 28 + 사이 6)
                var tt = new System.Windows.Media.TranslateTransform(0, dir * step);
                fe.RenderTransform = tt;
                tt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(dir * step, 0, TimeSpan.FromMilliseconds(190))
                { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            }
            void Swap(int a, int b) { (_layers[a], _layers[b]) = (_layers[b], _layers[a]); FixVertical(); FillLayers(); Slide(a, +1); Slide(b, -1); Preview(); }
            var up = Mini("▲", "한 층 위로", i > 0, () => Swap(ix - 1, ix));
            var down = Mini("▼", "한 층 아래로", i + 1 < _layers.Count, () => Swap(ix, ix + 1));
            up.FontSize = down.FontSize = 8;
            var del = Mini("✕", "이 층 빼기", true, () => { _layers.RemoveAt(ix); FillLayers(); Preview(); });
            del.Foreground = PipeUi.Warn;
            _layerRows.Children.Add(Row(name, Lab("T"), thk, vert, up, down, del));
        }
    }

    /// <summary>수직 절단은 위에서부터 이어진 층만 — 끊긴 아래는 끈다.</summary>
    private void FixVertical()
    {
        bool lead = true;
        foreach (var l in _layers) { if (!l.Vertical) lead = false; else if (!lead) l.Vertical = false; }
    }

    private bool IsShore => _kind.SelectedIndex > 0;

    /// <summary>유형 · 지표에 따라 칸을 보이고 감춘다.</summary>
    private void Shape()
    {
        bool shore = IsShore;
        foreach (string k in SlopeKeys) _cell[k].Visibility = shore ? Visibility.Collapsed : Visibility.Visible;
        _cell["Embed"].Visibility = shore ? Visibility.Visible : Visibility.Collapsed;
        _num["ProtectT"].IsEnabled = _protect.SelectedIndex > 0;
        bool paved = _surface.SelectedIndex >= 0 && Surfaces[_surface.SelectedIndex] != SurfaceKind.Unpaved;
        _layerRows.Visibility = _layerAdd.Visibility = paved ? Visibility.Visible : Visibility.Collapsed;
        _paveNote.Text = paved ? "위에서 아래 순서 · «수직» = 수직으로 끊는 층(절단 · 깨기 · 복구)" : "비포장 — 포장 층 없음";
    }

    /// <summary>고른 횡단 → 칸.</summary>
    private void Load()
    {
        _loading = true;
        try
        {
            var t = _list[_cur];
            bool def = _cur == _defIx;
            _isDefault.IsChecked = def;
            _name.Text = t.Name;
            _name.IsEnabled = !def;
            _kind.SelectedIndex = Math.Max(0, Array.IndexOf(Kinds, t.IsShore ? t.Shore : MethodKind.Open));
            _num["Clearance"].Value = t.Clearance;
            // 흙막이였던 횡단은 구배가 0 으로 저장돼 있다 → 칸에는 처음 구배를 넣어 둔다(Open Cut 으로 바꿀 때 쓰인다)
            _num["SlopeSoil"].Value = t.IsShore && t.SlopeSoil <= 0 ? DefaultSlope : t.SlopeSoil;
            _num["SlopeWr"].Value = t.IsShore && t.SlopeWr <= 0 ? DefaultSlope : t.SlopeWr;
            _num["SlopeRock"].Value = t.IsShore && t.SlopeRock <= 0 ? DefaultSlope : t.SlopeRock;
            _num["Bedding"].Value = t.Bedding; _num["ZoneTop"].Value = t.ZoneTop; _num["PaveCutExtra"].Value = t.PaveCutExtra;
            _num["Embed"].Value = t.Embed; _num["ProtectT"].Value = t.ProtectT;
            _protect.SelectedIndex = (int)t.Protect;
            _layers.Clear();
            // 지표를 안 정한 옛 횡단은 아스콘의 기준 층으로 보여 준다
            var kind = t.Surface ?? SurfaceKind.Asphalt;
            _surface.SelectedIndex = Array.IndexOf(Surfaces, kind);
            if (t.Surface.HasValue) _layers.AddRange(t.Layers.Select(l => l.Clone()));
            else _layers.AddRange(PaveLayer.Defaults(kind, _std));
            FillLayers();
            Shape();
        }
        finally { _loading = false; }
        Preview();
    }

    /// <summary>칸 → 횡단 하나(저장 전 값 · 미리보기용).</summary>
    private TrenchType Read()
    {
        bool shore = IsShore;
        var t = new TrenchType
        {
            Name = _cur == _defIx ? BaseName : (_name.Text ?? "").Trim(),
            Clearance = _num["Clearance"].Value,
            SlopeSoil = shore ? 0 : _num["SlopeSoil"].Value,
            SlopeWr = shore ? 0 : _num["SlopeWr"].Value,
            SlopeRock = shore ? 0 : _num["SlopeRock"].Value,
            Bedding = _num["Bedding"].Value,
            ZoneTop = _num["ZoneTop"].Value,
            PaveCutExtra = _num["PaveCutExtra"].Value,
            Shore = Kinds[Math.Max(0, _kind.SelectedIndex)],
            Embed = shore ? _num["Embed"].Value : 0,
            Protect = (ProtectKind)Math.Max(0, _protect.SelectedIndex),
            ProtectT = _num["ProtectT"].Value,
            Surface = Surfaces[Math.Max(0, _surface.SelectedIndex)],
        };
        if (t.Surface != SurfaceKind.Unpaved) t.Layers = _layers.Where(l => l.Thk > 1e-9).Select(l => l.Clone()).ToList();
        t.PaveVertical = t.Layers.Count > 0 && t.Layers[0].Vertical;
        return t;
    }

    /// <summary>칸 → 목록. 이름이 비었거나 겹치면 false.</summary>
    private bool Store()
    {
        var t = Read();
        if (t.Name.Length == 0) { _state.Text = "횡단 이름 없음 → 이름 넣기"; return false; }
        if (_cur != _defIx && t.Name == BaseName) { _state.Text = "«기본»은 기본으로 지정한 횡단의 이름 → 다른 이름"; return false; }
        for (int i = 0; i < _list.Count; i++)
            if (i != _cur && string.Equals(_list[i].Name, t.Name, StringComparison.OrdinalIgnoreCase)) { _state.Text = $"이름 겹침 «{t.Name}» → 다른 이름"; return false; }
        _list[_cur] = t;
        _state.Text = "";
        return true;
    }

    private void AddType()
    {
        if (!Store()) return;
        var t = _list[_cur].Clone();
        t.Name = FreeName();
        _list.Add(t);
        _orig.Add("");
        _cur = _list.Count - 1;
        FillPick();
        Load();
        _name.Focus();
        _name.SelectAll();
    }

    private void DelType()
    {
        if (_list.Count <= 1) { _state.Text = "횡단은 하나 이상 있어야 함"; return; }
        _list.RemoveAt(_cur);
        _orig.RemoveAt(_cur);
        if (_defIx == _cur) _defIx = -1; else if (_defIx > _cur) _defIx--;
        _cur = Math.Min(_cur, _list.Count - 1);
        FillPick();
        Load();
    }

    private void Preview()
    {
        try
        {
            var t = Read();
            var cond = new TrenchSketch.Cond { Od = _od.Value, Cover = _cover.Value, Surface = SurfaceKind.Asphalt };
            var (draw, r) = TrenchSketch.Build(t, _std, cond);
            _canvas.Set(draw);
            if (!r.Ok) { _info.Text = "단면 없음 — " + string.Join(" · ", r.Messages); return; }
            double pav = r.A(Q.PavAsp) + r.A(Q.PavCon) + r.A(Q.PavBlk), cut = r.L(Q.CutAsp) + r.L(Q.CutCon) + r.L(Q.CutBlk);
            var lines = new List<string>
            {
                $"터파기 {r.ExcTotal:0.00} · 모래부설 {r.A(Q.Bed):0.00} · 관주위 {r.A(Q.Zone):0.00} · 관상단 {r.A(Q.Upper):0.00} ㎥",
            };
            if (pav > 0.0005) lines.Add($"포장 깨기 {pav:0.000} ㎥ · 복구 폭 {cut:0.00} m" + (r.A(Q.Subbase) > 0.0005 ? $" · 보조기층 등 {r.A(Q.Subbase):0.000} ㎥" : ""));
            if (r.Layers.Count > 0) lines.Add(string.Join(" · ", r.Layers.Select(l => $"{l.Name} {r.A(Q.Lay(l.Name)):0.000}")) + " ㎥");
            if (r.A(Q.Encase) > 0.0005) lines.Add($"보호공 콘크리트 {r.A(Q.Encase):0.000} ㎥");
            if (r.L(Q.WallL) > 0.005) lines.Add($"흙막이 높이 {r.L(Q.WallL):0.00} m × 2면");
            _info.Text = string.Join("\n", lines);
        }
        catch (System.Exception ex) { _canvas.Set(null); _info.Text = ""; PipeLog.Line("[터파기 횡단 작성기] 미리보기 실패 — " + ex.Message); }
    }
}
