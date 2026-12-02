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
    internal double Step => _step;
    internal double Min => _min;
    internal double Max => _max;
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
    /// <summary>아직 목록에 없는 새 횡단(«새 횡단 등록» 뒤 · 저장 전).</summary>
    private TrenchType _draft;
    private readonly StackPanel _listRows = new();
    private Button _save = null!;
    /// <summary>«기본으로 저장»을 켜기 전의 이름 — 끄면 되돌린다.</summary>
    private string _ownName = "";
    private readonly ComboBox _kind = Combo(150);
    private readonly CheckBox _isDefault = new() { Content = "기본으로 저장", Foreground = PipeUi.Ink, Margin = new Thickness(2, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "구간을 따로 안 정한 곳에 쓰는 횡단 — 하나만 지정됨" };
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
    private readonly NumBox _cover = new(0.1, 0.1, 15, 54);
    /// <summary>
    /// ★[JACK 1202 스샷 «관 외경이라고 하지 말고 관 구경(mm) · 대표 구경 50 ~ 1200»] 예시 화면의 관 = 대표 호칭 구경에서 고른다.
    /// 외경은 주철관 규격표에서 온다(D50 은 표에 없어 60 mm).
    /// </summary>
    private static readonly int[] DnList = { 50, 80, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200 };
    private readonly ComboBox _dn = new() { Width = 70, Height = 28, Margin = new Thickness(0, 0, 6, 6), ToolTip = "예시 화면에 그릴 관의 호칭 구경(mm)" };
    private int DnNow => DnList[Math.Clamp(_dn.SelectedIndex, 0, DnList.Length - 1)];
    private static double OdOf(int dn) => dn < 80 ? 0.060 : PipeCatalog.Make("DCIP", dn).Od;
    private readonly DrawCanvas _canvas = new() { MinHeight = 320, Interactive = true, TopRoom = 46 };
    private readonly TextBlock _info = new() { Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _state = new() { Foreground = PipeUi.Warn, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 6) };
    /// <summary>칸에 올린 횡단의 목록 자리 · −1 = 새 횡단(저장 전).</summary>
    private int _cur = -1;
    /// <summary>그림 위에 뜨는 숫자 칸의 자리(치수 상자를 누르면 그 자리에 뜬다).</summary>
    private readonly Canvas _dimLayer = new();
    private static readonly Dictionary<string, string> DimNames = new()
    {
        ["Clearance"] = "관 옆 여유", ["ZoneTop"] = "관 상단", ["Bedding"] = "관 하단", ["Embed"] = "근입 깊이", ["PaveCutExtra"] = "절단 여유",
        ["SlopeSoil"] = "토사 구배 1 :", ["ProtectT"] = "보호공 두께", ["Od"] = "관 외경", ["Cover"] = "토피",
    };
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
        _defIx = defaultName.Length > 0 ? _list.FindIndex(x => x.Name == defaultName) : -1;
        foreach (int q in DnList) _dn.Items.Add(q.ToString(CultureInfo.InvariantCulture));
        // 넘겨받은 외경에 가장 가까운 구경(없으면 D300)
        {
            int best = Array.IndexOf(DnList, 300);
            if (od > 0.01) { double gap = double.MaxValue; for (int q = 0; q < DnList.Length; q++) { double g = Math.Abs(OdOf(DnList[q]) - od); if (g < gap) { gap = g; best = q; } } }
            _dn.SelectedIndex = best;
        }
        _cover.Value = cover > 0.01 ? cover : 1.2;
        // ★[JACK 1202 스샷 «작성기를 켤 때마다 전에 쓴 횡단 이름이 적혀 있으면 안 됨»] 창은 늘 «새 횡단»으로 연다:
        //   전에 만든 횡단은 아래 목록에서 눌러야 올라온다. 이름 칸에는 마지막 횡단의 다음 숫자를 넣어 둔다(«1구간» → «2구간»).
        _ = open;
        _cur = -1;
        _draft = Fresh(NextName(_list.LastOrDefault(x => x.Name != BaseName)?.Name ?? ""));

        Width = 1560; Height = 940; MinWidth = 1180; MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ★[JACK 1202 «횡단 작성 한 상자(새 횡단 등록 · 이름 · 기본으로 저장 · 유형 · 설정 · 보호공 · 옆에 포장 층 · 저장) + 그 아래 목록 상자 · 아래에는 닫기만»]
        var form = new StackPanel();
        _name.ToolTip = "횡단 이름 — 구간에 지정할 때 이 이름으로 고름";
        // ★[JACK 1202 «유형을 위로 · 그 아래 횡단 이름 · 기본으로 저장을 켜면 이름은 저절로 "기본" · 못 고치게»]
        foreach (var k in Kinds) _kind.Items.Add(MethodSpan.NameOf(k));
        _kind.ToolTip = "터파기 방식 — 고른 방식에 따라 아래 «터파기 횡단 설정»의 항목이 바뀜";
        form.Children.Add(Row(Lab("방식"), _kind));
        form.Children.Add(Row(Lab("횡단 이름"), _name, _isDefault));
        _isDefault.Click += (_, _) =>
        {
            bool on = _isDefault.IsChecked == true;
            if (on) { if ((_name.Text ?? "").Trim() != BaseName) _ownName = (_name.Text ?? "").Trim(); _name.Text = BaseName; }
            else _name.Text = _ownName.Length > 0 && _ownName != BaseName ? _ownName : FreeName();
            _name.IsEnabled = !on;
        };
        var colA = new StackPanel { Width = 316, Margin = new Thickness(0, 0, 10, 0) };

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
        colA.Children.Add(Part("터파기 횡단 설정", g1));

        foreach (var k in new[] { ProtectKind.None, ProtectKind.Full, ProtectKind.Half, ProtectKind.Slab }) _protect.Items.Add(Protect.NameOf(k));
        _grpProtect.Children.Add(_protect);
        _grpProtect.Children.Add(Row(Lab("두께(m)"), Num("ProtectT", 0.05, 0.05, 2, "보호공 콘크리트 두께")));
        colA.Children.Add(Part("관 보호공", _grpProtect));

        // 옆: 지표 · 포장 층(층 줄 + 옆에 더하기 단추)
        var colB = new StackPanel { Width = 506 };
        foreach (string s in SurfaceNames) _surface.Items.Add(s);
        _grpPave.Children.Add(Row(Lab("지표"), _surface));
        _grpPave.Children.Add(Row(Lab("포장 절단 여유(m)"), Num("PaveCutExtra", 0.05, 0, 2, "포장을 자르는 선이 터파기 윗폭보다 바깥으로 나가는 거리(한쪽) — 그림 위쪽의 «절단 여유»"), Lab("윗폭 바깥으로 더 자르는 폭(한쪽)")));
        _grpPave.Children.Add(_paveNote);
        _layerAdd.Children.Add(new TextBlock { Text = "층 더하기", Foreground = PipeUi.Sub, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
        foreach (var (name, thk, vert) in LayerKinds)
        {
            var b = new Button { Content = "+ " + name, Height = 23, Padding = new Thickness(10, 0, 8, 0), Margin = new Thickness(0, 0, 0, 3), FontSize = 11.5, Foreground = PipeUi.Accent, HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = "이 층을 맨 아래에 더함" };
            b.Click += (_, _) => { _layers.Add(new PaveLayer { Name = name == "직접 입력" ? "층" : name, Thk = thk, Vertical = vert && _layers.All(l => l.Vertical) }); FillLayers(); Preview(); };
            _layerAdd.Children.Add(b);
        }
        var layerGrid = new DockPanel();
        DockPanel.SetDock(_layerAdd, Dock.Right);
        layerGrid.Children.Add(_layerAdd);
        layerGrid.Children.Add(_layerRows);
        _grpPave.Children.Add(layerGrid);
        colB.Children.Add(Part("지표 · 포장 층", _grpPave));

        var cols = new StackPanel { Orientation = Orientation.Horizontal };
        cols.Children.Add(colA);
        cols.Children.Add(colB);
        form.Children.Add(cols);
        // ★[JACK 1202 «새 횡단 등록 단추는 필요 없음 · 저장만 · 목록에서 고른 상태에서는 저장이 수정으로»]
        _save = PipeUi.Btn("저장", "이 값으로 새 횡단을 목록에 저장", Save, primary: true);
        _save.MinWidth = 96;
        form.Children.Add(Row(_save, _state));

        var listScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 136, Content = _listRows };
        var options = new StackPanel { Width = 862, Margin = new Thickness(0, 0, 10, 0) };
        options.Children.Add(PipeUi.CardOf("횡단 작성", form));
        options.Children.Add(PipeUi.CardOf("횡단 목록", listScroll));
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = options };

        // ════ 뷰: 그림(휠 = 확대 · 끌기 = 옮기기) + 그 안의 조건(관 외경 · 토피) + m당 수량
        var cond = new StackPanel { Orientation = Orientation.Horizontal };
        // ★[JACK 1202 스샷 «관 외경 · 토피도 지정해야 하는 줄 오해할 수 있음 → 예시 화면이라는 이름표»]
        cond.Children.Add(new Border
        {
            Background = PipeUi.Tint, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2),
            Margin = new Thickness(0, 0, 10, 6), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "예시 화면", Foreground = PipeUi.Accent, FontSize = 11, FontWeight = FontWeights.SemiBold },
        });
        cond.Children.Add(Lab("관 구경(mm)")); cond.Children.Add(_dn);
        cond.Children.Add(Lab("토피(m)")); cond.Children.Add(_cover);
        var condBox = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x22, 0x24, 0x27)), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 4, 1), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = cond,       // 오른쪽 위(하늘 자리) — 아래에 두면 바닥폭 치수를 가린다(JACK 1202)
            ToolTip = "예시 화면의 조건 — 이 그림을 그려 보는 데만 쓰임 · 횡단에 저장되지 않음(실제 관경 · 토피는 노선 · 종단에서 옴) · 그림: 휠 = 확대 · 축소 · 끌기 = 옮기기 · 두 번 누르기 = 맞춤",
        };
        var view = new Grid();
        view.Children.Add(_canvas);
        view.Children.Add(condBox);
        view.Children.Add(_dimLayer);
        _canvas.KeyPicked += OpenDim;
        _canvas.BlankDown += CloseDim;

        var root = new DockPanel();
        DockPanel.SetDock(scroll, Dock.Left);
        root.Children.Add(scroll);
        var infoCard = PipeUi.CardOf("m당 수량", _info, new Thickness(0, 8, 0, 0));
        DockPanel.SetDock(infoCard, Dock.Bottom);
        root.Children.Add(infoCard);
        root.Children.Add(PipeUi.Frame(view));

        var close = PipeUi.Btn("닫기", "닫기 — 저장한 횡단이 구간 · 단면 · 수량에 반영됨(저장 안 한 값은 버림)", Close);
        close.IsCancel = true;
        PipeUi.Shell(this, "터파기 횡단 작성기", "표준횡단을 만들고 저장 — 값을 고치면 그림 · 치수가 바로 바뀜", root, new TextBlock(), close);

        // ---- 사건
        _name.TextChanged += (_, _) => { if (!_loading) Preview(); };
        _kind.SelectionChanged += (_, _) => { if (!_loading) { Shape(); Preview(); } };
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
        _dn.SelectionChanged += (_, _) => { if (!_loading) Preview(); };
        _cover.Changed += () => { if (!_loading) Preview(); };
        FillList();
        Load();
    }

    private void CloseDim() => _dimLayer.Children.Clear();

    /// <summary>
    /// ★[JACK 1202 «그림의 치수를 눌러서도 수정 · 쳐 넣기 + 위아래 화살표 · 왼쪽과 연동»]
    /// 누른 치수 자리에 숫자 칸을 띄운다. 값은 왼쪽 칸과 하나다 — 여기서 바꾸면 왼쪽 칸이 바뀌고 그림이 다시 그려진다.
    /// </summary>
    private void OpenDim(string key, Rect at)
    {
        CloseDim();
        NumBox? src = key == "Cover" ? _cover : _num.TryGetValue(key, out var nb) ? nb : null;
        int layer = key.StartsWith("Layer:") && int.TryParse(key[6..], out int li) && li >= 0 && li < _layers.Count ? li : -1;
        if (src == null && layer < 0) return;
        var box = src != null ? new NumBox(src.Step, src.Min, src.Max, 58) : new NumBox(0.01, 0.01, 2, 58);
        box.Margin = new Thickness(0);
        box.Value = src != null ? src.Value : _layers[layer].Thk;
        box.Changed += () =>
        {
            if (_loading) return;
            if (src != null) { if (Math.Abs(src.Value - box.Value) > 1e-9) src.Value = box.Value; return; }     // 왼쪽 칸이 바뀌면 그 칸이 그림을 다시 그린다
            if (layer >= _layers.Count) return;
            _layers[layer].Thk = box.Value;
            FillLayers(); Preview();
        };
        box.Box.PreviewKeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape) { CloseDim(); e.Handled = true; } };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = layer >= 0 ? _layers[layer].Name + " T" : DimNames.TryGetValue(key, out string? nm) ? nm : key, Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        row.Children.Add(box);
        var card = new Border
        {
            Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 5, 6, 5), Child = row,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35 },
        };
        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = card.DesiredSize.Width, h = card.DesiredSize.Height;
        double x = Math.Clamp(at.X + at.Width / 2 - w / 2, 4, Math.Max(4, _canvas.ActualWidth - w - 4));
        double y = Math.Clamp(at.Y + at.Height / 2 - h / 2, 4, Math.Max(4, _canvas.ActualHeight - h - 4));
        Canvas.SetLeft(card, x); Canvas.SetTop(card, y);
        _dimLayer.Children.Add(card);
        box.Box.Focus();
        box.Box.SelectAll();
    }

    /// <summary>한 상자 안의 작은 묶음(제목 + 내용).</summary>
    private static Border Part(string title, UIElement body)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, Foreground = PipeUi.Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        sp.Children.Add(body);
        return new Border
        {
            Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 8, 4), Margin = new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    private void Say(string text, bool bad)
    {
        _state.Foreground = bad ? PipeUi.Warn : PipeUi.Accent;
        _state.Text = text;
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

    /// <summary>저장한 횡단들의 목록 — 줄을 누르면 그 값이 위 칸에 다시 오른다.</summary>
    private void FillList()
    {
        _listRows.Children.Clear();
        if (_list.Count == 0) { _listRows.Children.Add(PipeUi.Note("저장한 횡단 없음 — 위에서 이름 · 값을 넣고 [저장]")); return; }
        for (int i = 0; i < _list.Count; i++)
        {
            int ix = i;
            var t = _list[i];
            bool sel = i == _cur;
            var line = new DockPanel { LastChildFill = false };
            var del = Mini("✕", "이 횡단을 지움 — 쓰던 구간은 기본으로", true, () => DelType(ix));
            del.Foreground = PipeUi.Warn;
            del.Margin = new Thickness(0);
            DockPanel.SetDock(del, Dock.Right);
            line.Children.Add(del);
            TextBlock T(string text, double w, Brush fg, bool bold = false) => new() { Text = text, Width = w, Foreground = fg, FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            line.Children.Add(T(t.Name, 210, PipeUi.Ink, true));
            line.Children.Add(T(MethodSpan.NameOf(t.IsShore ? t.Shore : MethodKind.Open), 190, PipeUi.Sub));
            line.Children.Add(T(SurfaceNames[Math.Max(0, Array.IndexOf(Surfaces, t.Surface ?? SurfaceKind.Asphalt))], 130, PipeUi.Sub));
            if (i == _defIx) line.Children.Add(T("✓ 기본", 70, PipeUi.Accent, true));
            var row = new Border
            {
                Background = sel ? PipeUi.Tint : PipeUi.Field, BorderBrush = sel ? PipeUi.Accent : PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 4, 4, 4), Margin = new Thickness(0, 0, 0, 4), Cursor = System.Windows.Input.Cursors.Hand, Child = line,
                ToolTip = sel ? "고르는 중 — 고친 뒤 [수정] · 다시 누르면 풀림(새 횡단)" : "누르면 이 횡단의 값이 위에 오름 — 고친 뒤 [수정]",
            };
            row.MouseLeftButtonUp += (_, _) =>
            {
                if (_cur == ix) { NewType(); return; }          // 고른 줄을 다시 누르면 풀린다 → 새 횡단
                _cur = ix; Say("", false); FillList(); Load();
            };
            _listRows.Children.Add(row);
        }
    }

    /// <summary>
    /// ★[JACK 1202 «전에 작업한 이름이 남아 있지 않게 · "1구간" · "1지역"처럼 숫자가 있으면 숫자를 알아보고 다음 숫자로»]
    /// 앞 이름의 (마지막) 숫자를 하나 올린 이름 — 이미 있으면 더 올린다. 숫자가 없으면 뒤에 2 를 붙인다. 앞 이름이 없거나 «기본»이면 «횡단 n».
    /// </summary>
    private string NextName(string from)
    {
        from = (from ?? "").Trim();
        if (from.Length == 0 || from == BaseName) return FreeName();
        var m = System.Text.RegularExpressions.Regex.Match(from, @"\d+(?!.*\d)");
        string head = m.Success ? from[..m.Index] : from + " ", tail = m.Success ? from[(m.Index + m.Length)..] : "";
        long n = m.Success && long.TryParse(m.Value, out long v) ? v : 1;
        int width = m.Success && m.Value.StartsWith('0') ? m.Length : 0;       // «01구간» → «02구간»
        for (int tries = 0; tries < 10000; tries++)
        {
            n++;
            string s = head + n.ToString(new string('0', Math.Max(1, width))) + tail;
            if (_list.All(x => !string.Equals(x.Name, s, StringComparison.OrdinalIgnoreCase))) return s;
        }
        return FreeName();
    }

    /// <summary>아직 안 쓴 이름 «횡단 n».</summary>
    private string FreeName()
    {
        for (int n = 1; ; n++) { string s = $"횡단 {n}"; if (_list.All(x => x.Name != s)) return s; }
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
            CloseDim();
            _save.Content = _cur >= 0 ? "수정" : "저장";
            _save.ToolTip = _cur >= 0 ? "목록에서 고른 횡단을 이 값으로 고침" : "이 값으로 새 횡단을 목록에 저장";
            var t = _cur >= 0 ? _list[_cur] : _draft;
            // 저장한 것이 하나도 없을 때의 첫 횡단은 «기본으로 저장»을 켜 둔다
            bool def = _cur >= 0 ? _cur == _defIx : _list.Count == 0;
            _isDefault.IsChecked = def;
            _ownName = t.Name == BaseName ? "" : t.Name;
            _name.Text = def ? BaseName : t.Name;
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
            Name = (_name.Text ?? "").Trim(),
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

    /// <summary>[저장] 칸 → 목록(새 횡단은 더하고 · 목록에서 고른 횡단은 고친다). 이름이 비었거나 겹치면 안 한다.</summary>
    private void Save()
    {
        var t = Read();
        if (t.Name.Length == 0) { Say("횡단 이름 없음 → 이름 넣기", true); return; }
        bool def = _isDefault.IsChecked == true;
        // «기본» = 기본으로 저장한 횡단의 이름(하나뿐)
        if (def) t.Name = BaseName;
        else if (t.Name == BaseName) { Say("«기본»은 기본으로 저장한 횡단의 이름 → 다른 이름", true); return; }
        if (def)
        {
            // 앞서 기본이던 횡단은 제 이름을 얻는다
            for (int i = 0; i < _list.Count; i++) if (i != _cur && _list[i].Name == BaseName) _list[i].Name = FreeName();
        }
        for (int i = 0; i < _list.Count; i++)
            if (i != _cur && string.Equals(_list[i].Name, t.Name, StringComparison.OrdinalIgnoreCase)) { Say($"이름 겹침 «{t.Name}» → 다른 이름", true); return; }
        bool isNew = _cur < 0;
        if (isNew) { _list.Add(t); _orig.Add(""); _cur = _list.Count - 1; }
        else _list[_cur] = t;
        if (def) _defIx = _cur;
        else if (_defIx == _cur) _defIx = -1;
        Ok = true;
        string said = (isNew ? "등록 «" : "고침 «") + t.Name + "»" + (_defIx == _cur ? " · 기본" : "");
        // 저장 · 수정한 뒤에는 칸을 다음 횡단으로 넘긴다: 값은 그대로(본보기) · 이름은 다음 숫자 · 기본 체크는 끔 · 단추는 다시 [저장]
        _draft = t.Clone();
        string last = isNew ? (_ownName.Length > 0 ? _ownName : t.Name) : _list.LastOrDefault(x => x.Name != BaseName)?.Name ?? "";
        _draft.Name = NextName(last);
        _cur = -1;
        FillList();
        Load();
        Say(said + " → 다음 «" + _draft.Name + "»", false);
    }

    /// <summary>목록 고르기를 풀고 새 횡단으로 — 값은 보던 그대로 · 이름은 다음 숫자. [저장]을 눌러야 목록에 오른다.</summary>
    private void NewType()
    {
        string last = _list.LastOrDefault(x => x.Name != BaseName)?.Name ?? "";
        _draft = Read();
        _draft.Name = NextName(last);
        _cur = -1;
        Say("새 횡단 — 값을 넣고 [저장]", false);
        FillList();
        Load();
        _name.Focus();
        _name.SelectAll();
    }

    private void DelType(int ix)
    {
        if (ix < 0 || ix >= _list.Count) return;
        string gone = _list[ix].Name;
        if (_cur == ix) { _draft = Read(); _cur = -1; }       // 칸의 값은 남겨 둔다(다시 [저장]하면 새 횡단으로)
        else if (_cur > ix) _cur--;
        _list.RemoveAt(ix);
        _orig.RemoveAt(ix);
        if (_defIx == ix) _defIx = -1; else if (_defIx > ix) _defIx--;
        Ok = true;
        FillList();
        Say($"지움 «{gone}»", false);
    }

    private void Preview()
    {
        try
        {
            var t = Read();
            var cond = new TrenchSketch.Cond { Od = OdOf(DnNow), Dn = DnNow, Cover = _cover.Value, Surface = SurfaceKind.Asphalt };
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
