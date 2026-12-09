using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1201 «터파기 구간 설정 — 팝업 안에 [구간 설정](지금의 구간 더하기) · 더할 때마다 아래 목록 · 목록을 누르면 그 구간으로 줌 + 표시 ·
///   줄마다 드롭박스로 다시 고침 · 오른쪽엔 큰 개략 노선도(구간 색 · 길이 치수 · 범례) · 위 바에서 전체 구간 기본 방식 · [터파기 횡단 작성기]»]
/// 띄운 채 쓰는 창이다 — [구간 설정]을 누르면 도면(평면 · 종단뷰)에서 두 점을 찍고, 명령이 끝나면 목록 · 노선도가 바로 바뀐다.
/// </summary>
internal sealed class TrenchSpanWindow : Window
{
    private static TrenchSpanWindow? _open;
    private static bool _pending;

    private static readonly MethodKind[] Kinds = { MethodKind.Open, MethodKind.ShoreSk, MethodKind.ShoreTs, MethodKind.HPile, MethodKind.SheetPile, MethodKind.RiverOpen, MethodKind.Jacking };
    private const string KindCodes = "OSTHPRJ";
    /// <summary>«전체 구간 기본»에 넣는 방식의 수(Open Cut + 흙막이 넷 — 하천 횡단 · 추진은 구간으로만).</summary>
    private const int DefaultKinds = 5;
    /// <summary>방식만 고른 것(작성기에서 만든 횡단이 아닌 것)의 이름.</summary>
    private const string BaseName = "기본";

    /// <summary>
    /// ★[JACK 1202 «처음부터 있는 것은 기본이라고 써 있어야 · 표현은 무조건 방식_이름»] 드롭박스의 한 줄.
    /// Type == "" 이면 방식만(프로그램 기준값) = «방식 (기본)», 아니면 작성기에서 만든 횡단 = «방식_횡단 이름».
    /// </summary>
    private sealed record Choice(string Label, MethodKind Kind, string Type);

    private static MethodKind KindOf(TrenchType t) => t.IsShore ? t.Shore : MethodKind.Open;
    private static string NameOf(MethodKind k, string type) => type.Length == 0 || type == BaseName ? MethodSpan.NameOf(k) + " (기본)" : MethodSpan.NameOf(k) + "_" + type;

    /// <summary>
    /// 고를 것들: 앞 = 방식 kinds 개(«방식 (기본)») · 뒤 = 저장한 횡단(«방식_이름»).
    /// 이름이 «기본»인 횡단(기본으로 저장한 것)은 그 방식의 «방식 (기본)» 자리를 대신한다(같은 글이 두 번 안 나오게).
    /// </summary>
    private static List<Choice> Choices(RouteData route, int kinds)
    {
        var list = new List<Choice>();
        for (int q = 0; q < kinds; q++)
        {
            var k = Kinds[q];
            if (route.TrenchTypes.Any(t => t.Name == BaseName && KindOf(t) == k)) continue;
            list.Add(new Choice(NameOf(k, ""), k, ""));
        }
        foreach (var t in route.TrenchTypes) list.Add(new Choice(NameOf(KindOf(t), t.Name), KindOf(t), t.Name));
        // ★[JACK 1202 «드롭박스에서 같은 계열끼리 정렬»] 방식 차례로 묶고, 그 안에서는 «(기본)» 먼저 · 이름 차례(숫자는 숫자로: 2구간 < 10구간)
        return list.OrderBy(c => Array.IndexOf(Kinds, c.Kind)).ThenBy(c => c.Type.Length == 0 || c.Type == BaseName ? 0 : 1).ThenBy(c => SortKey(c.Type), StringComparer.CurrentCulture).ToList();
    }

    /// <summary>이름 속 숫자를 자릿수 맞춰 늘린 정렬 열쇠(«2구간»이 «10구간»보다 앞에 오게).</summary>
    private static string SortKey(string name) => System.Text.RegularExpressions.Regex.Replace(name, "[0-9]+", m => m.Value.PadLeft(8, '0'));

    /// <summary>횡단들을 드롭박스와 같은 차례로(방식끼리 · 이름 차례).</summary>
    private static IEnumerable<TrenchType> Sorted(IEnumerable<TrenchType> types)
        => types.OrderBy(t => Array.IndexOf(Kinds, KindOf(t))).ThenBy(t => t.Name == BaseName ? 0 : 1).ThenBy(t => SortKey(t.Name), StringComparer.CurrentCulture);

    private static void SetChoices(ComboBox box, List<Choice> list)
    {
        box.Items.Clear();
        foreach (var c in list) box.Items.Add(c.Label);
        box.Tag = list;
    }

    private static Choice? Picked(ComboBox box) => box.Tag is List<Choice> l && box.SelectedIndex >= 0 && box.SelectedIndex < l.Count ? l[box.SelectedIndex] : null;

    /// <summary>방식 · 횡단 이름에 맞는 줄(없으면 그 방식의 첫 줄 · 그것도 없으면 0).</summary>
    private static int IndexOf(ComboBox box, MethodKind kind, string type)
    {
        if (box.Tag is not List<Choice> l) return -1;
        int i = l.FindIndex(c => c.Type == type && (type.Length > 0 || c.Kind == kind));
        if (i < 0) i = l.FindIndex(c => c.Kind == kind);
        return Math.Max(0, i);
    }

    /// <summary>
    /// ★[JACK 1202 검토 «한 가지를 두 칸으로 정함 · "기본"이 두 번 나옴»] 구간의 터파기는 드롭박스 하나로 고른다:
    ///   앞쪽 = 방식(Open Cut · 흙막이 넷 · 하천 횡단 · 추진) · 그 뒤 = «횡단: 이름»(작성기에서 저장한 횡단 — 방식까지 정해져 있다)
    /// </summary>
    private readonly ComboBox _newWhat = Combo(230), _default = Combo(190);
    // 방식에 딸린 값(새 구간) — 흙막이 = 바닥폭 · 하천 횡단 = 하상 아래 토피 · 보호공 · 가물막이 · 추진 = 토피 · 수직구
    private readonly TextBox _oWidth = Opt("", "바닥폭(m) — 비우면 규칙대로"), _oCoverR = Opt("", "하상 아래 토피(m)"), _oCoverJ = Opt("", "하상(가장 낮은 땅) 아래 토피(m · 케이싱 윗면)");
    private readonly CheckBox _oEncase = new() { Content = "보호공", IsChecked = true, Foreground = PipeUi.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "콘크리트 보호공" };
    private readonly ComboBox _oDam = Combo(86), _oShaft = Combo(70), _oWall = Combo(110);
    private readonly TextBox _oLaunch = Opt("", "추진기지 크기(m) — 사각 «폭x길이»(폭 = 노선에 직각) · 원형 «지름» · 비우면 기준값"), _oArrive = Opt("", "도달기지 크기(m) — 사각 «폭x길이» · 원형 «지름» · 비우면 기준값");
    private readonly WrapPanel _optShore = new(), _optRiver = new(), _optJack = new();
    private static TextBox Opt(string text, string tip) => new() { Text = text, Width = 52, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = tip };
    private readonly StackPanel _rows = new();
    private readonly WrapPanel _legend = new();
    private readonly RouteMap _map = new();
    /// <summary>3D 노선도(땅 · 터파기 · 관) — 자료가 있으면 이것을 보이고, 없으면(원지반 없음 등) 평면 노선도를 보인다.</summary>
    private readonly Trench3DView _view3 = new();
    /// <summary>
    /// ★[JACK 1202 «웹 방식 3D로 바꿔»] 웹 3D 노선도(WebGL · 에어로사이트의 셰이더) — 이것이 기본이다.
    /// 못 띄우면(_webFailed) 위의 WPF 3D 가 대신 보인다.
    /// </summary>
    private readonly Web3DView _web3 = new();
    private bool _webFailed;
    private FrameworkElement? _frameMap, _frameView3, _frameWeb3;
    private StackPanel? _tools;
    private FrameworkElement? _partGroup;
    private readonly CheckBox?[] _partBoxes = new CheckBox?[3];
    private List<DH.Pipe.Core.Draw.TrenchSlice> _slices = new();
    private string _slicesFor = "";
    private bool _flat;
    private Button? _modeBtn;
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _total = PipeUi.Note("");
    /// <summary>작성기에서 만든 횡단들(올리거나 누르면 작은 미리보기).</summary>
    private readonly WrapPanel _types = new();
    private readonly CheckBox _showMap = new() { Content = "노선도", IsChecked = true, Foreground = PipeUi.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 6), ToolTip = "노선도(위성지도 · 범례)를 열고 닫음 — 닫으면 창이 간략해짐" };
    private readonly DrawCanvas _peekCanvas = new() { Width = 400, Height = 330 };
    private System.Windows.Controls.Primitives.Popup? _peek;
    private double _fullW = 1320, _leftW = 590;
    private RouteData? _route;
    private List<(double S, double X, double Y)> _pts = new();
    private List<MapSpan> _spans = new();
    private string _mapFor = "";
    private int _sel = -2;
    private bool _filling;

    internal static void ShowIt()
    {
        if (_open != null) { try { _open.Activate(); _open.Reload(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
        _open = new TrenchSpanWindow();
        AcadApp.ShowModelessWindow(_open);
    }

    /// <summary>명령이 끝난 뒤(다음 한가한 때) 창을 다시 읽는다 — 창이 없으면 아무 일도 안 한다.</summary>
    internal static void RefreshSoon()
    {
        if (_open == null || _pending) return;
        _pending = true;
        AcadApp.Idle += OnIdle;
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        AcadApp.Idle -= OnIdle;
        _pending = false;
        try { _open?.Reload(); } catch (System.Exception ex) { PipeLog.Line("[구간 설정 창] " + ex.Message); }
    }

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 26, Margin = new Thickness(0, 0, 6, 6) };

    private TrenchSpanWindow()
    {
        Width = 1320; Height = 800; MinWidth = 980; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ════ 왼쪽: 새 구간 + 목록
        _newWhat.ToolTip = "새 구간의 터파기 — «방식 (기본)» = 프로그램 기준값 · «방식_이름» = [터파기 횡단 작성기]에서 저장한 횡단";
        _newWhat.SelectionChanged += (_, _) => { if (!_filling) OptShape(); };
        _oDam.Items.Add("톤마대"); _oDam.Items.Add("시트파일"); _oDam.SelectedIndex = 0; _oDam.ToolTip = "가물막이";
        _oShaft.Items.Add("사각"); _oShaft.Items.Add("원형"); _oShaft.SelectedIndex = 0; _oShaft.ToolTip = "수직구 모양";
        _oWall.Items.Add("H파일 토류판"); _oWall.Items.Add("시트파일"); _oWall.SelectedIndex = 0; _oWall.ToolTip = "수직구 흙막이(사각일 때)";
        _oShaft.SelectionChanged += (_, _) => _oWall.IsEnabled = _oShaft.SelectedIndex == 0;
        _optShore.Children.Add(PipeUi.Lab("바닥폭")); _optShore.Children.Add(_oWidth); _optShore.Children.Add(PipeUi.Lab("m · 빈칸 = 규칙"));
        _optRiver.Children.Add(PipeUi.Lab("하상 아래 토피")); _optRiver.Children.Add(_oCoverR); _optRiver.Children.Add(_oEncase); _optRiver.Children.Add(PipeUi.Lab("가물막이")); _optRiver.Children.Add(_oDam);
        _optJack.Children.Add(PipeUi.Lab("하상 아래 토피")); _optJack.Children.Add(_oCoverJ); _optJack.Children.Add(PipeUi.Lab("수직구")); _optJack.Children.Add(_oShaft); _optJack.Children.Add(_oWall);
        // ★[JACK 1202 «수직구 크기 = 기본값 + 구간마다 고칠 수 있게»] 추진기지 · 도달기지의 크기 — 사각 «폭x길이» · 원형 «지름». 비우면 기준값
        _oLaunch.Width = _oArrive.Width = 70;
        _optJack.Children.Add(PipeUi.Lab("추진기지")); _optJack.Children.Add(_oLaunch); _optJack.Children.Add(PipeUi.Lab("도달기지")); _optJack.Children.Add(_oArrive);
        var add = PipeUi.Btn("구간 설정", "도면(평면 또는 종단뷰)에서 구간의 시작 · 끝 두 점을 찍기 — 측점 가까이 찍으면 그 측점에 맞춤", AddSpan, primary: true);
        add.Height = 34; add.MinWidth = 120; add.FontSize = 13;
        var cNew = new StackPanel();
        var newRow = new WrapPanel();
        newRow.Children.Add(PipeUi.Lab("터파기")); newRow.Children.Add(_newWhat);
        cNew.Children.Add(newRow);
        cNew.Children.Add(_optShore); cNew.Children.Add(_optRiver); cNew.Children.Add(_optJack);
        var addRow = new DockPanel();
        DockPanel.SetDock(add, Dock.Left);
        addRow.Children.Add(add);
        addRow.Children.Add(new TextBlock { Text = "누른 뒤 도면에서 두 점 찍기", Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 6) });
        cNew.Children.Add(addRow);

        var listHead = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        RowCols(listHead);
        void H(string t, int c) { var tb = new TextBlock { Text = t, Foreground = PipeUi.Sub, FontSize = 11 }; Grid.SetColumn(tb, c); listHead.Children.Add(tb); }
        H("구간", 1); H("길이", 2); H("터파기", 3);
        var listBody = new DockPanel();
        DockPanel.SetDock(listHead, Dock.Top);
        DockPanel.SetDock(_total, Dock.Bottom);
        listBody.Children.Add(listHead);
        listBody.Children.Add(_total);
        listBody.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _rows });

        var left = new DockPanel();
        var cardNew = PipeUi.CardOf("새 구간", cNew);
        DockPanel.SetDock(cardNew, Dock.Top);

        // ════ 구간 목록 아래: 바(전체 구간 기본 · 노선도 열고 닫기 · 횡단 작성기) + 작성기에서 만든 횡단 목록
        //   ★[JACK 1202 «위쪽 바는 구간 목록 아래로 · 노선도 쪽은 체크로 닫고 열기 · 작성기 아래로는 만든 횡단 목록(올리면 미리보기)»]
        _default.ToolTip = "구간을 따로 안 정한 곳에 쓰는 터파기 — 방식(Open Cut · 흙막이) 또는 저장한 횡단 · 작성기의 «기본으로 저장»과 같은 값";
        _default.SelectionChanged += (_, _) =>
        {
            if (_filling || _route == null || _default.SelectedIndex < 0) return;
            if (Picked(_default) is not { } c) return;
            Edit(r => { r.DefaultTrenchType = c.Type; r.DefaultKind = c.Type.Length > 0 ? MethodKind.Open : c.Kind; }, "전체 구간 기본 = " + c.Label);
        };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        var editor = PipeUi.Btn("터파기 횡단 작성기", "표준횡단(방식 · 구배 · 포장 층 · 가시설 · 관보호공)을 만들고 저장하는 창", OpenEditor, primary: true);
        DockPanel.SetDock(editor, Dock.Right);
        DockPanel.SetDock(_showMap, Dock.Right);
        bar.Children.Add(editor);
        bar.Children.Add(_showMap);
        var defRow = new WrapPanel();
        defRow.Children.Add(PipeUi.Lab("전체 구간 기본")); defRow.Children.Add(_default);
        bar.Children.Add(defRow);
        var typesCard = PipeUi.CardOf("횡단 목록 — 올리거나 누르면 미리보기", new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 96, Content = _types });
        DockPanel.SetDock(typesCard, Dock.Top);
        var barCard = new Border { Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 9, 8, 3), Margin = new Thickness(0, 0, 0, 10), Child = bar };
        DockPanel.SetDock(barCard, Dock.Top);
        // ★[JACK 1202 «전체 구간 기본 · 노선도 · 횡단 작성기 줄을 맨 위로 — 횡단을 먼저 만들고 구간을 정하는 순서»]
        //   위에서 아래로: ① 바(전체 구간 기본 · 횡단 작성기) → ② 만든 횡단 목록 → ③ 새 구간 → ④ 구간 목록
        left.Children.Add(barCard);
        left.Children.Add(typesCard);
        left.Children.Add(cardNew);
        left.Children.Add(PipeUi.CardFill("구간 목록 — 줄을 누르면 도면이 그 구간으로", listBody, new Thickness(0)));

        // ════ 오른쪽: 노선도(위성지도 배경) + 범례
        var right = new DockPanel();
        var legendCard = PipeUi.CardOf("범례", _legend, new Thickness(0, 8, 0, 0));
        DockPanel.SetDock(legendCard, Dock.Bottom);
        right.Children.Add(legendCard);
        // ★[JACK 1202 «이름표 · 평면 · 전체 보기 단추를 뷰 안 맨 위 왼쪽에 · 뷰를 그만큼 위까지 · 라벨 = 측점 / 터파기 형식 / 연장 체크 셋을 상자로»]
        //   웹 3D 는 따로 뜨는 창이라 그 위에 얹은 WPF 단추는 가려진다 → 웹 3D 의 도구는 웹 화면 안에 그린다(index.html 의 #tools).
        //   평면 노선도 · 예비 3D(WPF) 위에는 같은 꼴의 도구를 여기서 얹는다.
        var fit = PipeUi.Btn("전체 보기", "노선도를 창에 맞춤", () => { _map.Fit(); _view3.Fit(); _web3.Fit(); });
        _modeBtn = PipeUi.Btn("평면", "3D 노선도 ↔ 평면 노선도", () => { _flat = !_flat; ShowMode(); });
        fit.Margin = new Thickness(6, 0, 0, 0); _modeBtn.Margin = new Thickness(8, 0, 0, 0);
        fit.VerticalAlignment = _modeBtn.VerticalAlignment = VerticalAlignment.Bottom;
        var partRow = new StackPanel { Orientation = Orientation.Horizontal };
        string[] partNames = { "측점", "터파기 형식", "연장" };
        for (int pi = 0; pi < 3; pi++)
        {
            int k = pi;
            var cb = new CheckBox { Content = partNames[k], IsChecked = Web3DScene.Show[k], Foreground = PipeUi.Ink, FontSize = 12, Margin = new Thickness(0, 0, k < 2 ? 10 : 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
            cb.Click += (_, _) => { Web3DScene.Show[k] = cb.IsChecked == true; _view3.ShowLabels(Web3DScene.Show.Any(q => q)); };
            _partBoxes[k] = cb;
            partRow.Children.Add(cb);
        }
        // 상자 + 위에 걸친 작은 제목 «라벨»(웹 화면 안의 것과 같은 꼴)
        var partFrame = new Grid();
        partFrame.Children.Add(new Border { BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(0xDC, 0x16, 0x1A, 0x1F)), Padding = new Thickness(9, 8, 10, 6), Margin = new Thickness(0, 7, 0, 0), Child = partRow });
        partFrame.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x1F)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(5, 0, 5, 0), Child = new TextBlock { Text = "라벨", Foreground = PipeUi.Sub, FontSize = 11 } });
        _partGroup = partFrame;
        _tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(11, 10, 0, 0) };
        _tools.Children.Add(_partGroup);
        _tools.Children.Add(_modeBtn);
        _tools.Children.Add(fit);
        _web3.FlatAsked += () => { _flat = true; ShowMode(); };
        _web3.PartsChanged += () => { for (int k = 0; k < 3; k++) if (_partBoxes[k] != null) _partBoxes[k]!.IsChecked = Web3DScene.Show[k]; };
        var mapBox = new Grid();
        // 세 화면을 겹쳐 두고 하나만 보인다 — 틀(테두리 상자)째로 감춰야 한다(안의 것만 감추면 빈 틀이 평면 노선도를 덮어 까맣게 보인다)
        _frameMap = PipeUi.Frame(_map); _frameView3 = PipeUi.Frame(_view3); _frameWeb3 = PipeUi.Frame(_web3);
        mapBox.Children.Add(_frameMap);
        mapBox.Children.Add(_frameView3);
        mapBox.Children.Add(_frameWeb3);
        mapBox.Children.Add(_tools);
        right.Children.Add(mapBox);
        _web3.Picked += i => Select(i, zoom: false);
        _web3.Failed += why =>
        {
            // 웹 3D 를 못 띄우면 WPF 3D 로 바꿔 보인다(자료는 그대로)
            _webFailed = true;
            _state.Text = "웹 3D 못 띄움 → 기본 3D 로 보임";
            Feed3D(keepView: false);
            _view3.SetBackdrop(_pic3);
            ShowMode();
        };
        _map.Picked += i => Select(i, zoom: false);
        _view3.Picked += i => Select(i, zoom: false);
        ShowMode();

        // 세로로 나뉜 곳은 끌어서 조절한다(JACK 1202)
        var root = new Grid();
        var c0 = new ColumnDefinition { Width = new GridLength(_leftW), MinWidth = 570 };
        var c2 = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220 };
        root.ColumnDefinitions.Add(c0);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(c2);
        var split = new GridSplitter
        {
            Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext, Cursor = System.Windows.Input.Cursors.SizeWE, ToolTip = "끌어서 좌우 너비 조절",
        };
        var grip = new Border { Width = 3, Height = 46, CornerRadius = new CornerRadius(1.5), Background = PipeUi.Line, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(left, 0); Grid.SetColumn(split, 1); Grid.SetColumn(grip, 1); Grid.SetColumn(right, 2);
        root.Children.Add(left); root.Children.Add(split); root.Children.Add(grip); root.Children.Add(right);
        _showMap.Click += (_, _) =>
        {
            bool on = _showMap.IsChecked == true;
            if (on)
            {
                right.Visibility = split.Visibility = grip.Visibility = Visibility.Visible;
                c2.MinWidth = 220; c2.Width = new GridLength(1, GridUnitType.Star);
                c0.Width = new GridLength(_leftW);
                MinWidth = 980;
                Width = Math.Max(_fullW, 980);
            }
            else
            {
                // 닫기: 왼쪽(목록)만 남기고 창을 그만큼 줄인다
                _fullW = ActualWidth > 0 ? ActualWidth : Width;
                _leftW = c0.ActualWidth > 0 ? c0.ActualWidth : _leftW;
                double cut = right.ActualWidth + split.ActualWidth;
                right.Visibility = split.Visibility = grip.Visibility = Visibility.Collapsed;
                c2.MinWidth = 0; c2.Width = new GridLength(0);
                c0.Width = new GridLength(1, GridUnitType.Star);
                MinWidth = 600;
                Width = Math.Max(600, _fullW - cut);
            }
        };
        var close = PipeUi.Btn("닫기", "창 닫기 — 구간은 이미 저장돼 있음", Close);
        PipeUi.Shell(this, "터파기 구간 설정", "구간마다 터파기 방식 또는 횡단을 정함", root, _state, close);

        Closed += (_, _) => { _open = null; Unwatch(); try { _web3.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { if (_peek != null) _peek.IsOpen = false; PipePreview.ClearSpan(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        Deactivated += (_, _) => { if (_peek != null) _peek.IsOpen = false; };
        Loaded += (_, _) => { if (_route == null) Reload(); };
    }

    private static void RowCols(Grid g)
    {
        foreach (double w in new[] { 22.0, 148, 62, 288, 28 })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    private string Sta(double s) => StationPlan.Name(s, _route?.Std.StationInterval ?? 20);

    private static string LabelOf(MethodSpan m) => NameOf(m.Kind, m.TrenchType);

    // ---------------------------------------------------------------- 읽기
    /// <summary>도면에서 노선을 다시 읽어 목록 · 노선도 · 범례를 채운다.</summary>
    internal void Reload()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        RouteData? route = null;
        try
        {
            if (doc != null)
            {
                route = PipeStore.Current(doc.Database);
                if (route != null)
                {
                    // ★[JACK 1202 «평면에서 노선을 바꾸거나 할 때도 즉각 적용»] 다시 읽을 때마다 노선의 모양 · 관 높이까지 견준다.
                    //   전에는 노선 자료(구간 · 횡단)만 견줘서, 평면에서 굽은 점을 옮기거나 종단을 고쳐도 노선도가 그대로였다.
                    //   (원지반은 한 번 읽은 것을 간직하므로 다시 읽기가 가볍다)
                    string key = route.AlignHandle + "|" + doc.Name;
                    bool newRoute = _mapFor != key;
                    using (doc.LockDocument())
                    {
                        Built b3;
                        try { b3 = RouteBuilder.Build(doc.Database, route, needProfile: true); }
                        catch { b3 = RouteBuilder.Build(doc.Database, route, needProfile: false); }
                        var plan = b3.Ctx.Plan;
                        _ctx = b3.Ctx;
                        string sig = SigOf(key, route, b3.Ctx);
                        if (sig != _slicesFor)
                        {
                            _pts = new List<(double, double, double)>();
                            for (int i = 0; i < plan.Pts.Count; i++) _pts.Add((plan.Cum[i], plan.Pts[i].X, plan.Pts[i].Y));
                            _slices = DH.Pipe.Core.Draw.Trench3D.Build(b3.Ctx);
                            _slicesFor = sig;
                        }
                        if (newRoute)
                        {
                            try { _csCode = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(doc.Database).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; }
                            catch { _csCode = ""; }
                        }
                    }
                    Watch(doc.Database, route);
                    // 위성사진: 노선이 바뀌었거나, 노선이 받아 둔 사진 범위 밖으로 30 m 넘게 나갔을 때 다시 받는다
                    double bx0 = _pts.Min(p => p.X), bx1 = _pts.Max(p => p.X), by0 = _pts.Min(p => p.Y), by1 = _pts.Max(p => p.Y);
                    bool moved = _satBox == null || bx0 < _satBox[0] - 30 || by0 < _satBox[1] - 30 || bx1 > _satBox[2] + 30 || by1 > _satBox[3] + 30;
                    if (newRoute || moved)
                    {
                        if (newRoute)
                        {
                            _map.SetBackdrop(null);
                            _pic3 = null;
                            if (_webFailed) _view3.SetBackdrop(null); else _web3.SetBackdrop(null);
                            _sel = -2;
                        }
                        _satBox = new[] { bx0, by0, bx1, by1 };
                        _mapFor = key;
                        LoadBackdrop(key);
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            // 명령이 도는 중이면 못 읽는다 — 명령이 끝나면 다시 불린다
            PipeLog.Line("[구간 설정 창] 읽기 미룸 — " + ex.Message);
            if (_route == null) _state.Text = "명령 중 → 끝난 뒤 다시 읽음";
            return;
        }
        // 방금 «먼저 반영»으로 이미 채운 것과 같으면 다시 안 채운다(3D 가 두 번 깜박이지 않게)
        if (route != null && _route != null && _slicesFor.Length > 0 && _slicesFor == _filledFor) return;
        Fill(route);
        _filledFor = route != null ? _slicesFor : "";
    }

    /// <summary>지난번에 읽은 노선의 계산 바탕(평면 · 원지반 · 종단) — 값을 고쳤을 때 도면 명령을 기다리지 않고 3D 를 먼저 다시 만드는 데 쓴다.</summary>
    private RouteContext? _ctx;
    private string _filledFor = "";

    /// <summary>노선의 «지문»: 노선 자료 + 평면 점 + 관 높이 — 이것이 같으면 3D 를 다시 만들 필요가 없다.</summary>
    private static string SigOf(string key, RouteData route, RouteContext c)
    {
        var plan = c.Plan;
        var hash = new HashCode();
        hash.Add(System.Text.Json.JsonSerializer.Serialize(route));
        for (int i = 0; i < plan.Pts.Count; i++) { hash.Add(Math.Round(plan.Pts[i].X, 3)); hash.Add(Math.Round(plan.Pts[i].Y, 3)); }
        if (!c.Profile.IsEmpty)
            for (int k = 0; k <= 40; k++) { double z = c.Profile.At(plan.Length * k / 40.0); hash.Add(double.IsNaN(z) ? 0 : Math.Round(z, 3)); }
        return key + "|" + hash.ToHashCode();
    }

    /// <summary>
    /// ★[JACK 1202 «설정 변경에 따른 즉각적인 뷰 업데이트» · 웹 3D 2단계] 고친 노선 자료로 3D · 목록 · 범례를 그 자리에서 다시 만든다.
    /// 도면의 표시(평면 테두리 · 종단 글)는 그 뒤에 명령이 돌면서 따라온다 — 전에는 그 명령이 끝나고 창이 다시 읽은 뒤에야 3D 가 바뀌었다.
    /// </summary>
    private void ShowNow(RouteData route, string docName)
    {
        if (_ctx == null) return;
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _ctx.Route = route;
            _slices = DH.Pipe.Core.Draw.Trench3D.Build(_ctx);
            _slicesFor = SigOf(route.AlignHandle + "|" + docName, route, _ctx);
            Fill(route);
            _filledFor = _slicesFor;
            PipeLog.Line($"[터파기 구간 설정] 먼저 반영 {sw.ElapsedMilliseconds} ms · 장 {_slices.Count}");
        }
        catch (System.Exception ex) { PipeLog.Line("[터파기 구간 설정] 먼저 반영 실패(명령 뒤에 반영됨) — " + ex.Message); }
    }

    /// <summary>화면 밖 그리기 · 시험용(Civil 없이) — 노선 자료와 평면 꼭짓점을 직접 준다.</summary>
    internal static TrenchSpanWindow Make(RouteData route, List<(double S, double X, double Y)> pts, int select = -2, List<DH.Pipe.Core.Draw.TrenchSlice>? slices = null)
    {
        // 화면 밖 그리기에서는 웹 보기를 띄우지 않는다(브라우저 프로세스가 뜬다) → WPF 3D 로 찍는다
        var w = new TrenchSpanWindow { _pts = pts, _sel = select, _slices = slices ?? new(), _webFailed = true };
        w.Fill(route);
        return w;
    }

    private void Fill(RouteData? route)
    {
        bool sameRoute = _route != null && route != null && _route.AlignHandle == route.AlignHandle;
        _route = route;
        if (route == null || _pts.Count < 2)
        {
            _rows.Children.Clear(); _legend.Children.Clear();
            _map.Set(Array.Empty<(double, double, double)>(), new List<MapSpan>(), Sta, false);
            _state.Text = "노선 없음 → [노선 만들기]";
            return;
        }

        _filling = true;
        try
        {
            var keep = Picked(_newWhat);
            SetChoices(_newWhat, Choices(route, Kinds.Length));
            SetChoices(_default, Choices(route, DefaultKinds));
            _newWhat.SelectedIndex = keep == null ? 0 : IndexOf(_newWhat, keep.Kind, keep.Type);
            _default.SelectedIndex = IndexOf(_default, route.DefaultKind, route.DefaultTrenchType);
            if (_oCoverR.Text.Length == 0) _oCoverR.Text = route.Std.RiverCover.ToString("0.##", CultureInfo.InvariantCulture);
            if (_oCoverJ.Text.Length == 0) _oCoverJ.Text = route.Std.JackCover.ToString("0.##", CultureInfo.InvariantCulture);
            if (_oLaunch.Text.Length == 0) _oLaunch.Text = $"{route.Std.LaunchW:0.#}x{route.Std.LaunchL:0.#}";
            if (_oArrive.Text.Length == 0) _oArrive.Text = $"{route.Std.ArriveW:0.#}x{route.Std.ArriveL:0.#}";
            OptShape();

            FillTypes(route);

            // ---- 조각(구간 + 구간 사이의 기본) · 색 = 이름마다 하나
            double s0 = _pts[0].S, s1 = _pts[^1].S;
            var colors = new Dictionary<string, Color>();
            Color ColorOf(string label)
            {
                if (!colors.TryGetValue(label, out var c)) colors[label] = c = PipeUi.Palette[colors.Count % PipeUi.Palette.Length];
                return c;
            }
            string baseLabel = "기본 — " + LabelOf(route.DefaultMethod);
            _spans = new List<MapSpan>();
            double at = s0;
            var methods = route.Methods.Select((m, i) => (M: m, I: i)).OrderBy(q => q.M.StaFrom).ToList();
            foreach (var (m, i) in methods)
            {
                double a = Math.Clamp(m.StaFrom, s0, s1), b = Math.Clamp(m.StaTo, s0, s1);
                if (a - at > 0.01) _spans.Add(new MapSpan { From = at, To = a, Color = PipeUi.BaseColor, Label = baseLabel });
                if (b - a > 0.01) _spans.Add(new MapSpan { From = a, To = b, Color = ColorOf(LabelOf(m)), Label = LabelOf(m), Index = i });
                at = Math.Max(at, b);
            }
            if (s1 - at > 0.01) _spans.Add(new MapSpan { From = at, To = s1, Color = PipeUi.BaseColor, Label = baseLabel });
            _map.Set(_pts, _spans, Sta, keepView: sameRoute);
            Feed3D(keepView: sameRoute);
            ShowMode();

            // ---- 목록
            _rows.Children.Clear();
            foreach (var (m, i) in methods) _rows.Children.Add(RowOf(route, m, i, ColorOf(LabelOf(m))));
            if (methods.Count == 0) _rows.Children.Add(new TextBlock { Text = "구간 없음 — 전 구간이 «전체 구간 기본»", Foreground = PipeUi.Sub, Margin = new Thickness(4, 8, 0, 8) });
            double covered = route.Methods.Sum(m => Math.Max(0, Math.Min(m.StaTo, s1) - Math.Max(m.StaFrom, s0)));
            _total.Text = $"노선 {s1 - s0:0.0} m · 구간 {route.Methods.Count}개 {covered:0.0} m · 기본 {Math.Max(0, s1 - s0 - covered):0.0} m";

            // ---- 범례(색 · 이름 · 길이 합)
            _legend.Children.Clear();
            foreach (var g in _spans.GroupBy(s => s.Label))
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 6) };
                item.Children.Add(PipeUi.Swatch(g.First().Color, 13));
                item.Children.Add(new TextBlock { Text = g.Key, Foreground = PipeUi.Ink, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(new TextBlock { Text = $"  {g.Sum(s => s.To - s.From):0.0} m", Foreground = PipeUi.Sub, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                _legend.Children.Add(item);
            }
            if (_sel >= route.Methods.Count) _sel = -2;
            Mark();
            _state.Text = "";
        }
        finally { _filling = false; }
    }

    /// <summary>작성기에서 만든 횡단들 — 올리거나 누르면 그 횡단의 예시 그림이 작은 창으로 뜬다(구간에 정할 때 보고 고르는 용도).</summary>
    private void FillTypes(RouteData route)
    {
        _types.Children.Clear();
        if (route.TrenchTypes.Count == 0)
        {
            _types.Children.Add(new TextBlock { Text = "만든 횡단 없음 → [터파기 횡단 작성기]", Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(2, 2, 0, 6) });
            return;
        }
        double mid = _pts.Count > 0 ? 0.5 * (_pts[0].S + _pts[^1].S) : 0;
        double od = 0.3, cover = 1.2;
        int dn = 0;
        try { var pipe = route.PipeAt(mid); od = pipe.Od > 0.01 ? pipe.Od : od; dn = pipe.Dn; cover = route.Std.MinCover(pipe); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        foreach (var t in Sorted(route.TrenchTypes))
        {
            var one = t;
            var txt = new StackPanel { Orientation = Orientation.Horizontal };
            txt.Children.Add(new TextBlock { Text = NameOf(KindOf(t), t.Name), Foreground = PipeUi.Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            if (t.Name == route.DefaultTrenchType) txt.Children.Add(new TextBlock { Text = "  ✓ 전체 구간 기본", Foreground = PipeUi.Accent, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            var chip = new Border
            {
                Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), Cursor = System.Windows.Input.Cursors.Hand, Child = txt,
            };
            void Peek()
            {
                try
                {
                    var (draw, _) = DH.Pipe.Core.Draw.TrenchSketch.Build(one, route.Std, new DH.Pipe.Core.Draw.TrenchSketch.Cond { Od = od, Dn = dn, Cover = cover, Surface = SurfaceKind.Asphalt });
                    _peekCanvas.Set(draw);
                    _peek ??= new System.Windows.Controls.Primitives.Popup
                    {
                        AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, Placement = System.Windows.Controls.Primitives.PlacementMode.Top, VerticalOffset = -6,
                        Child = new Border { Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(5), Child = _peekCanvas },
                    };
                    _peek.IsOpen = false;
                    _peek.PlacementTarget = chip;
                    _peek.IsOpen = true;
                    chip.BorderBrush = PipeUi.Accent;
                }
                catch (System.Exception ex) { PipeLog.Line("[구간 설정 창] 횡단 미리보기 — " + ex.Message); }
            }
            chip.MouseEnter += (_, _) => Peek();
            chip.MouseLeftButtonUp += (_, _) => Peek();
            chip.MouseLeave += (_, _) => { if (_peek != null) _peek.IsOpen = false; chip.BorderBrush = PipeUi.Line; };
            _types.Children.Add(chip);
        }
    }

    /// <summary>목록의 한 줄: 색 · 측점 · 길이 · 터파기(방식 또는 횡단) · 지우기.</summary>
    private Border RowOf(RouteData route, MethodSpan m, int index, Color color)
    {
        var g = new Grid();
        RowCols(g);
        void Put(UIElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); }
        Put(PipeUi.Swatch(color, 13), 0);
        Put(new TextBlock { Text = $"{Sta(m.StaFrom)} ~ {Sta(m.StaTo)}", Foreground = PipeUi.Ink, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 1);
        Put(new TextBlock { Text = $"{m.StaTo - m.StaFrom:0.0} m", Foreground = PipeUi.Sub, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 2);

        var what = new ComboBox { Height = 26, Margin = new Thickness(0, 0, 6, 0), ToolTip = "이 구간의 터파기 — «방식 (기본)» = 프로그램 기준값 · «방식_이름» = 작성기에서 저장한 횡단" };
        SetChoices(what, Choices(route, Kinds.Length));
        what.SelectedIndex = IndexOf(what, m.Kind, m.TrenchType);
        double from = m.StaFrom, to = m.StaTo;
        what.SelectionChanged += (_, _) =>
        {
            if (_filling || Picked(what) is not { } c) return;
            if (c.Type.Length == 0)
            {
                Edit(r =>
                {
                    var x = Find(r, from, to);
                    TrenchType.Clear(x);          // 방식만 고르면 횡단은 뗀다
                    x.Kind = c.Kind;
                    x.Width = null;
                }, $"{Sta(from)} ~ {Sta(to)} = {c.Label}");
                return;
            }
            Edit(r => (r.TrenchTypes.FirstOrDefault(t => t.Name == c.Type) ?? throw new InvalidOperationException($"횡단 «{c.Type}» 없음")).ApplyTo(Find(r, from, to)),
                $"{Sta(from)} ~ {Sta(to)} = {c.Label}");
        };
        Put(what, 3);
        var del = new Button { Content = "✕", Width = 24, Height = 24, Padding = new Thickness(0), Foreground = PipeUi.Warn, ToolTip = "이 구간 지우기 → 전체 구간 기본으로" };
        del.Click += (_, _) => Edit(r => r.Methods.Remove(Find(r, from, to)), $"{Sta(from)} ~ {Sta(to)} 구간 지움");
        Put(del, 4);

        var row = new Border { Padding = new Thickness(6, 5, 4, 5), Margin = new Thickness(0, 0, 0, 3), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = g, Tag = index, Cursor = System.Windows.Input.Cursors.Hand };
        row.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not ComboBox) Select(index, zoom: true); };
        return row;
    }

    private string _csCode = "";

    /// <summary>화면 밖 그리기 · 시험용.</summary>
    internal void Backdrop(PipeSat.Backdrop? pic) { _map.SetBackdrop(pic); _pic3 = pic; if (_webFailed) _view3.SetBackdrop(pic); else _web3.SetBackdrop(pic); }

    private PipeSat.Backdrop? _pic3;
    private double[]? _satBox;

    // ---- 도면에서 노선(선형) · 관 종단이 바뀌면 창을 다시 읽는다(굽은 점을 끌어 옮기는 것처럼 우리 명령이 아닌 고침도 따라간다)
    private Autodesk.AutoCAD.DatabaseServices.Database? _watchDb;
    private string _watchAlign = "", _watchProf = "";

    private void Watch(Autodesk.AutoCAD.DatabaseServices.Database db, RouteData route)
    {
        _watchAlign = route.AlignHandle ?? ""; _watchProf = route.PipeProfileHandle ?? "";
        if (ReferenceEquals(_watchDb, db)) return;
        Unwatch();
        _watchDb = db;
        try { db.ObjectModified += OnDbModified; } catch { _watchDb = null; }
    }

    private void Unwatch()
    {
        try { if (_watchDb != null) _watchDb.ObjectModified -= OnDbModified; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _watchDb = null;
    }

    private void OnDbModified(object? sender, Autodesk.AutoCAD.DatabaseServices.ObjectEventArgs e)
    {
        try
        {
            string h = e.DBObject.Handle.ToString();
            if (string.Equals(h, _watchAlign, StringComparison.OrdinalIgnoreCase) || string.Equals(h, _watchProf, StringComparison.OrdinalIgnoreCase)) RefreshSoon();
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>3D 노선도에 자료를 넣는다 — 웹 3D(기본) 또는 못 띄웠을 때의 WPF 3D 한쪽에만(둘 다 만들면 느리다).</summary>
    private void Feed3D(bool keepView)
    {
        var spansNow = _spans;
        Color ColorOf(int i) => spansNow.FirstOrDefault(s => s.Index == i)?.Color ?? PipeUi.BaseColor;
        // ★[JACK 1202 «이름표에 구경 · 토피는 필요 없고 그 구간의 측점 · 터파기 형식 · 거리»]
        var route = _route;
        string LabelText(int span, double a, double b)
        {
            string what = route == null ? "" : span >= 0 && span < route.Methods.Count ? LabelOf(route.Methods[span]) : LabelOf(route.DefaultMethod);
            // 탭으로 나눠 보낸다 — 웹 화면이 체크한 것(측점 · 터파기 형식 · 연장)끼리 이어 적는다
            return $"{Sta(a)} ~ {Sta(b)}\t{what}\tL={(b - a).ToString("0.0", CultureInfo.InvariantCulture)} m";
        }
        if (_webFailed) _view3.Set(_slices, ColorOf, keepView);
        else if (_slices.Count(s => s.Ground.Count >= 2) >= 2) _web3.Set(_slices, ColorOf, keepView, LabelText);
    }

    /// <summary>화면 밖 그리기 · 시험용 — 3D 노선도의 보는 자리.</summary>
    internal void Look3D(double dist, double yawAdd, double pitch) => _view3.Look(dist, yawAdd, pitch);

    /// <summary>3D 노선도를 보일지 평면 노선도를 보일지 — 3D 자료(땅)가 없으면 평면.</summary>
    private void ShowMode()
    {
        bool can3 = _slices.Count(s => s.Ground.Count >= 2) >= 2;
        bool show3 = can3 && !_flat;
        // ★[JACK 1202 스샷 «평면 누르면 까만 화면»] 틀째로 보이고 감춘다
        if (_frameWeb3 != null) _frameWeb3.Visibility = show3 && !_webFailed ? Visibility.Visible : Visibility.Collapsed;
        if (_frameView3 != null) _frameView3.Visibility = show3 && _webFailed ? Visibility.Visible : Visibility.Collapsed;
        if (_frameMap != null) _frameMap.Visibility = show3 ? Visibility.Collapsed : Visibility.Visible;
        if (_modeBtn != null) { _modeBtn.Content = show3 ? "평면" : "3D"; _modeBtn.IsEnabled = can3; }
        // 웹 3D 가 보일 때는 웹 화면 안의 도구를 쓴다(WPF 로 얹은 것은 가려진다) · 라벨 상자는 3D 일 때만
        if (_tools != null) _tools.Visibility = show3 && !_webFailed ? Visibility.Collapsed : Visibility.Visible;
        if (_partGroup != null) _partGroup.Visibility = show3 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>노선 범위의 위성 사진을 받아 노선도 배경에 깐다(받는 동안 창은 그대로 쓸 수 있다).</summary>
    private async void LoadBackdrop(string forKey)
    {
        try
        {
            if (_pts.Count < 2) return;
            double x0 = _pts.Min(p => p.X), x1 = _pts.Max(p => p.X), y0 = _pts.Min(p => p.Y), y1 = _pts.Max(p => p.Y);
            double pad = Math.Max(150, Math.Max(x1 - x0, y1 - y0) * 0.35);
            var (lon0, fn, csNote) = PipeSat.Belt(_csCode);
            var (pic, note) = await PipeSat.Load(x0 - pad, y0 - pad, x1 + pad, y1 + pad, lon0, fn);
            if (_mapFor != forKey) return;                      // 그사이 다른 노선 · 도면으로 바뀜
            _map.SetBackdrop(pic);
            _pic3 = pic;
            if (_webFailed) _view3.SetBackdrop(pic); else _web3.SetBackdrop(pic);
            string say = string.Join(" · ", new[] { note, pic != null ? csNote : "" }.Where(s => s.Length > 0));
            if (say.Length > 0) _state.Text = say;
        }
        catch (System.Exception ex) { PipeLog.Line("[위성지도] " + ex.Message); }
    }

    private static MethodSpan Find(RouteData r, double from, double to)
        => r.Methods.FirstOrDefault(x => Math.Abs(x.StaFrom - from) < 1e-4 && Math.Abs(x.StaTo - to) < 1e-4) ?? throw new InvalidOperationException("그 구간 없음 → 다시 읽음");

    // ---------------------------------------------------------------- 고르기 · 줌
    private void Mark()
    {
        foreach (var c in _rows.Children)
            if (c is Border b && b.Tag is int i)
            {
                b.Background = i == _sel ? PipeUi.Tint : Brushes.Transparent;
                // 3D 의 이름표 · 터파기를 눌러 골랐을 때도 그 줄이 보이게 목록을 옮긴다
                if (i == _sel) try { b.BringIntoView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        _map.Select(_sel);
        if (_webFailed) _view3.Select(_sel); else _web3.Select(_sel);
    }

    /// <summary>구간을 고른다 — 목록 · 노선도에 표시하고, zoom 이면 도면을 그 구간으로 옮겨 굵은 선으로 보인다.</summary>
    private void Select(int index, bool zoom)
    {
        _sel = index;
        Mark();
        if (_route == null || index < 0 || index >= _route.Methods.Count) { try { PipePreview.ClearSpan(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
        var m = _route.Methods[index];
        var span = _spans.FirstOrDefault(s => s.Index == index);
        try
        {
            var xy = new List<double>();
            void Add(double s)
            {
                for (int i = 0; i + 1 < _pts.Count; i++)
                {
                    var a = _pts[i]; var b = _pts[i + 1];
                    if (s > b.S && i + 2 < _pts.Count) continue;
                    double t = Math.Clamp((s - a.S) / Math.Max(b.S - a.S, 1e-9), 0, 1);
                    xy.Add(a.X + (b.X - a.X) * t); xy.Add(a.Y + (b.Y - a.Y) * t);
                    return;
                }
            }
            Add(m.StaFrom);
            foreach (var p in _pts) if (p.S > m.StaFrom + 1e-6 && p.S < m.StaTo - 1e-6) { xy.Add(p.X); xy.Add(p.Y); }
            Add(m.StaTo);
            Commands.PipeCommands.ShowSpan(xy.ToArray(), zoom);
            _state.Text = $"{Sta(m.StaFrom)} ~ {Sta(m.StaTo)} · {LabelOf(m)} · L = {m.StaTo - m.StaFrom:0.0} m";
        }
        catch (System.Exception ex) { PipeLog.Line("[구간 설정 창] 표시 — " + ex.Message); }
    }

    // ---------------------------------------------------------------- 고치기
    /// <summary>노선 자료를 고쳐 저장하고 도면의 표시(평면 테두리 · 종단 화살표)를 다시 그린다.</summary>
    private void Edit(Action<RouteData> change, string say)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _route == null) return;
        try
        {
            RouteData saved;
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _route.AlignHandle) ?? throw new InvalidOperationException("노선 없음");
                change(route);
                route.ApplyTrenchTypes();
                PipeStore.Save(doc.Database, route);
                saved = route;
            }
            PipeLog.Line("[터파기 구간 설정] " + say);
            ShowNow(saved, doc.Name);          // 3D · 목록 · 범례를 먼저 — 도면의 표시는 아래 명령이 그린다
            _state.Text = say;
            Send("DHPIPEMARKS", null);
        }
        catch (InvalidOperationException ex) { _state.Text = ex.Message; Reload(); }
        catch (System.Exception ex)
        {
            _state.Text = "명령 중 → 끝낸 뒤 다시";
            PipeLog.Line("[터파기 구간 설정] 실패 — " + ex.Message);
            Reload();
        }
    }

    private static void Send(string command, Dictionary<string, string>? args)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        PipeArgs.Set(command, args ?? new Dictionary<string, string>());
        doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
    }

    /// <summary>[구간 설정] — 도면에서 두 점을 찍어 구간을 더한다(고른 방식 · 유형으로).</summary>
    /// <summary>새 구간의 방식에 딸린 칸만 보인다(흙막이 = 바닥폭 · 하천 횡단 · 추진 = 토피 등).</summary>
    private void OptShape()
    {
        // 방식만 고른 것(«방식 (기본)»)일 때만 딸린 값을 넣는다 — 횡단은 값이 이미 정해져 있다
        var c = Picked(_newWhat);
        int ix = c == null || c.Type.Length > 0 ? -1 : Array.IndexOf(Kinds, c.Kind);
        _optShore.Visibility = ix >= 1 && ix <= 4 ? Visibility.Visible : Visibility.Collapsed;
        _optRiver.Visibility = ix == 5 ? Visibility.Visible : Visibility.Collapsed;
        _optJack.Visibility = ix == 6 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddSpan()
    {
        if (_route == null) { _state.Text = "노선 없음 → [노선 만들기]"; return; }
        if (Picked(_newWhat) is not { } c) return;
        var args = new Dictionary<string, string>();
        int ix = Array.IndexOf(Kinds, c.Kind);
        args["mkind"] = KindCodes[Math.Max(0, ix)].ToString();
        if (c.Type.Length > 0) args["ttype"] = c.Type;
        else
        {
            if (ix >= 1 && ix <= 4 && _oWidth.Text.Trim().Length > 0) args["width"] = _oWidth.Text.Trim();
            if (ix == 5) { args["cover"] = _oCoverR.Text.Trim(); args["encase"] = _oEncase.IsChecked == true ? "Y" : "N"; args["dam"] = _oDam.SelectedIndex == 1 ? "S" : "B"; }
            if (ix == 6) { args["cover"] = _oCoverJ.Text.Trim(); args["shaft"] = _oShaft.SelectedIndex == 1 ? "C" : "R"; args["wall"] = _oWall.SelectedIndex == 1 ? "S" : "H"; args["launch"] = _oLaunch.Text.Trim(); args["arrive"] = _oArrive.Text.Trim(); }
        }
        _state.Text = "도면에서 구간의 시작 · 끝 두 점 찍기";
        Send("DHPIPEMETHOD", args);
        try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>[터파기 횡단 작성기] — 횡단을 만들고 저장한다.</summary>
    private void OpenEditor()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _route == null) { _state.Text = "노선 없음 → [노선 만들기]"; return; }
        try
        {
            var now = PipeStore.Load(doc.Database, _route.AlignHandle);
            if (now == null) { _state.Text = "노선 없음"; return; }
            double mid = _pts.Count > 0 ? 0.5 * (_pts[0].S + _pts[^1].S) : 0;
            var pipe = now.PipeAt(_sel >= 0 && _sel < now.Methods.Count ? 0.5 * (now.Methods[_sel].StaFrom + now.Methods[_sel].StaTo) : mid);
            string? open = _sel >= 0 && _sel < now.Methods.Count && now.Methods[_sel].TrenchType.Length > 0 ? now.Methods[_sel].TrenchType : null;
            var w = TrenchTypeWindow.ShowIt(now.Std, now.TrenchTypes, now.DefaultTrenchType, pipe.Od, now.Std.MinCover(pipe), open);
            if (!w.Ok) return;
            Edit(r =>
            {
                // 이름이 바뀐 횡단을 쓰던 구간은 새 이름을 따라간다
                foreach (var m in r.Methods) if (m.TrenchType.Length > 0 && w.Renamed.TryGetValue(m.TrenchType, out string? nn)) m.TrenchType = nn;
                r.TrenchTypes = w.Types;
                r.DefaultTrenchType = w.DefaultName;
            }, $"터파기 횡단 {w.Types.Count}개 저장" + (w.DefaultName.Length > 0 ? " · 기본 지정" : ""));
            Reload();
        }
        catch (System.Exception ex)
        {
            _state.Text = "명령 중 → 끝낸 뒤 다시";
            PipeLog.Line("[터파기 횡단 작성기] 실패 — " + ex.Message);
        }
    }
}
