using DH.Pipe.Core.Fitting;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// 도킹 창 «DH 관로» — 위에서 아래로 여섯 단계. 칸마다 «상태 한 줄 + 단추».
/// 단추는 명령을 보낸다(창은 도면을 직접 고치지 않는다 — 기준값 [적용]만 예외).
/// 색 · 글꼴 · 단추 모양은 부지정지의 DhBrand 를 그대로 쓴다.
/// </summary>
internal sealed class PipePanel : UserControl
{
    private readonly TextBlock _surf = Status(), _route = Status(), _prof = Status(), _qty = Status(), _draw = Status();
    private readonly TextBlock _secInfo = Status(), _secQty = Status(), _secWarn = Status();
    private readonly TextBlock _strata = Status(), _sheet = Status();
    // 도면화 칸
    private readonly Dictionary<string, TextBox> _sh = new();
    private readonly ComboBox _frame = new() { Height = 26, MinWidth = 150 };
    private readonly CheckBox _shPP = new() { Content = "평면 및 종단면도", Margin = new Thickness(0, 4, 12, 0), ToolTip = "한 장에 위 평면 · 아래 종단 — 평면은 아래 종단과 같은 측점 구간 · 매치라인으로 끊어 곧게" };
    private readonly CheckBox _shXsec = new() { Content = "횡단면도", Margin = new Thickness(0, 4, 0, 0), ToolTip = "[횡단도]로 그려 둔 장" };
    private List<(string Id, string Label)> _frames = new();
    /// <summary>도면화 칸을 사용자가 고쳤는지(고친 값은 새로 고침이 덮지 않는다).</summary>
    private bool _sheetDirty;
    private string _sheetFor = "";
    private readonly StackPanel _methods = new();
    // ── 창 안에서 고르는 것 · 넣는 값(JACK 1130 — 명령줄 물음 대신)
    private readonly ComboBox _stage = new() { Height = 40, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "설계 단계 — 고르면 아래가 그 단계의 기능으로 바뀜" };
    private readonly List<(int Stage, UIElement Card)> _cards = new();
    private readonly List<Button> _primary = new();
    private readonly Dictionary<string, Button> _byName = new();
    private readonly int _fixed;
    private readonly PipeDemoView _demo = new();
    private readonly RadioButton _snapOff = new() { Content = "그린 그대로", IsChecked = true, GroupName = "곡관방식" + Guid.NewGuid().ToString("N"), Margin = new Thickness(0, 0, 12, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "노선은 그린 그대로 두고 가장 가까운 규격 각으로 수량만 잡음(남는 각은 이음에서 조정)" };
    private readonly RadioButton _snapOn = new() { Content = "규격 보정", Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "굽은 점의 꺾인 각이 가장 가까운 규격 각 하나(90° · 45° · 22½° · 11¼°)가 되게 허용폭 안에서 노선을 고침" };
    private readonly TextBlock _staText = Status();
    private readonly StackPanel _staList = new(), _apptList = new();
    private readonly ComboBox _aKind = Pick(96, "제수밸브", "공기밸브", "이토밸브", "소화전");
    private readonly Dictionary<string, TextBox> _par = new();
    private readonly Dictionary<string, TextBox> _lbl = new();
    private readonly TextBlock _lblText = Status();
    private readonly CheckBox _spFab = new() { Content = "강관: 규격으로 안 되는 곳은 제작 곡관", IsChecked = true, Margin = new Thickness(0, 0, 0, 8), ToolTip = "강관에서 가장 가까운 규격과의 차이가 허용 차이를 넘는 굽은 점만 제작 곡관(그린 각 그대로)으로 잡음 — 끄면 ⚠" };
    private string _shpPath = "";
    private readonly TextBlock _shpName = new() { Text = "파일 없음", Foreground = DhBrand.Sub, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    private readonly ComboBox _shpDia = Pick(150), _shpDep = Pick(150), _shpUnit = Pick(56, "mm", "m");
    private Button _shpGo = null!;
    private readonly ComboBox _joint = Pick(110, "KP 메커니컬", "타이튼");
    private readonly TextBox _pCover = Txt("", 60), _pBand = Txt("", 60);
    private readonly ComboBox _pKind = Pick(96, "제수밸브", "공기밸브", "이토밸브", "소화전");
    private readonly StackPanel _pBends = new();
    private readonly ComboBox _pRef = Pick(110, "관 하단(관저)", "관 중심", "관 상단");
    private readonly TextBlock _pBendSum = Status();
    private readonly CheckBox _allow90 = new() { Content = "나눌 때 90° 곡관도 후보에", Margin = new Thickness(0, 0, 0, 8), ToolTip = "기본은 90° 곡관을 저절로 안 씀(90° 꺾임 = 45° + 단관 + 45°) — 켜면 나누기 후보에 90° 곡관도 넣음" };

    /// <summary>창에 보이는 매개변수 — 평면에서 곡관을 판정하지 않는 동안 보정 허용폭 · 단관 길이는 숨긴다.</summary>
    private static (string Key, string Label, string Tip)[] ParFields => ParAll.Where(p => PipeStage.BendInPlan || p.Key is not ("SnapTol" or "BendGap")).ToArray();

    private static readonly (string Key, string Label, string Tip)[] ParAll =
    {
        ("StationInterval", "측점 간격(m)", "측점 눈금 · 이름을 이 간격마다"), ("ProfileHScale", "표시 축척 1:", "평면 표시(글 · 눈금 · 지시선)의 크기 — 평면도 축척"),
        ("PaveCutExtra", "포장 절단 여유(m)", "터파기 윗폭 바깥 한쪽"),
        ("SnapTol", "보정 허용폭(m)", "보정 때 ⚠ 굽은 점을 옮겨도 되는 거리 — 넘어야 맞는 곳은 그대로 두고 알림"),
        ("BendGap", "단관 길이(m · 0 = 관경별)", "굽은 점을 나눌 때 두 곡관 사이에 넣는 단관의 길이(접속 끝 사이) — 0 이면 관경별 기본값"),
    };
    private readonly StackPanel _bendList = new(), _teeList = new();
    private readonly ComboBox _tDn = DnPick("150");
    private readonly ComboBox _surfPick = Pick(150);
    private readonly TextBox _rName = Txt("관로", 76);
    private readonly ComboBox _rMat = Pick(74, "주철관", "강관");
    private readonly ComboBox _rDn = DnPick();
    private readonly Button _profBtn;
    private readonly TextBlock _profText = new() { Text = "처음 종단", VerticalAlignment = VerticalAlignment.Center };
    private bool _hasProfile;
    private readonly ComboBox _oKind = Pick(74, "상수", "하수", "우수", "가스", "통신", "전력", "구조물", "기타");
    private readonly TextBox _oDia = Txt("300", 58), _oW = Txt("1.0", 40), _oH = Txt("1.0", 40), _oDep = Txt("1.0", 40);
    private readonly StackPanel _oRound = new() { Orientation = Orientation.Horizontal }, _oBox = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _obstList = new(), _issues = new(), _strataList = new();
    private readonly CheckBox _avoid = new() { Content = "지장물 회피(종단 다시)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "지장물을 피하게 종단을 다시 만든 뒤 자리 제안 — 지금 PVI 는 지워짐" };
    private readonly TextBox _hs = Txt("", 64), _vs = Txt("", 56), _sc = Txt("", 48), _pBreakUnused = Txt("2", 34);
    /// <summary>
    /// ★[JACK 1202 «종단 축척 기능이 도저히 이해가 안 됨 · 단추도 너무 많음 · 쉽게»] 축척은 «자동 / 직접» 둘 중 하나,
    ///   직접일 때 표고 차가 커서 안 들어가는 곳은 체크 하나로: 켬 = 끊어서 이음(넣은 축척 그대로) · 끔 = 안 끊고 축척을 줄임.
    /// </summary>
    private readonly CheckBox _pCut = new() { Content = "급한 곳은 끊어서 이음", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    private readonly RadioButton _scAuto = new() { Content = "자동", GroupName = "DhPipeScale", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 6) },
        _scManual = new() { Content = "직접 넣기", GroupName = "DhPipeScale", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    // ★[JACK 1202 «넘어가는 것은 프로그램이 인식해 축척 적용 단추가 "축척 재계산 필요"로 바뀌고 깜박»]
    private Button? _scaleBtn;
    private System.Windows.Threading.DispatcherTimer? _scaleBlink;
    private bool _scaleStale;

    /// <summary>[축척 적용] 단추를 평소 모양 ↔ «축척 재계산 필요»(주황 · 깜박임)로 바꾼다.</summary>
    private void ScaleStale(bool on, double overMm)
    {
        if (_scaleBtn == null) return;
        var label = (_scaleBtn.Content as DockPanel)?.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<TextBlock>().FirstOrDefault();
        if (label != null)
        {
            label.Text = on ? "축척 재계산 필요" : "축척 적용";
            label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        _scaleBtn.ToolTip = on
            ? $"라벨 · 관이 종단 자리를 {overMm:0} mm 넘음 — 누르면 지금 설계 기준으로 축척 · 끊는 곳을 다시 계산해 그림(관 높이는 그대로)"
            : "관 높이(손으로 고친 PVI)는 그대로 두고 축척 · 평면 높이만 바꿔 같은 자리에 다시 그림 (DHPIPEPROFPLACE)";
        if (on == _scaleStale) return;
        _scaleStale = on;
        if (!on)
        {
            _scaleBlink?.Stop();
            _scaleBtn.ClearValue(Control.BorderBrushProperty); _scaleBtn.ClearValue(Control.BorderThicknessProperty); _scaleBtn.ClearValue(Control.BackgroundProperty);
            return;
        }
        var edge = new SolidColorBrush(Color.FromRgb(0xD9, 0x78, 0x2D));
        var fillA = new SolidColorBrush(Color.FromRgb(0xFD, 0xEC, 0xDD));
        var fillB = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        _scaleBtn.BorderBrush = edge; _scaleBtn.BorderThickness = new Thickness(1.5); _scaleBtn.Background = fillA;
        bool flip = false;
        _scaleBlink ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _scaleBlink.Tick -= BlinkTick;
        _scaleBlink.Tick += BlinkTick;
        _scaleBlink.Start();
        void BlinkTick(object? sender, EventArgs e) { flip = !flip; if (_scaleBtn != null && _scaleStale) _scaleBtn.Background = flip ? fillB : fillA; }
    }

    private readonly TextBlock _pScaleNote = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, Margin = new Thickness(0, 0, 0, 6) };
    /// <summary>명령에 넘기는 끊는 곳의 한도: 지킴 = 한도 없음 · 정한 곳까지 = 칸의 수(1 이상) · 안 끊음 = 0.</summary>
    private string BreakArg() => _pCut.IsChecked == true ? Standards.BreaksFree.ToString(CultureInfo.InvariantCulture) : "0";
    private readonly TextBox _planH = Txt("", 56), _pClear = Txt("", 52);
    private readonly CheckBox _scaleAuto = new() { Content = "자동", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    private readonly CheckBox _pAvoid = new() { Content = "지장물 피하기", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 92, FontSize = 11.5, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBox _sSoil = Txt("", 36), _sWr = Txt("", 36), _sWd = Txt("", 36);
    /// <summary>칸의 처음 값을 채운 노선(같은 노선이면 사용자가 고친 값을 덮지 않는다).</summary>
    private string _formFor = "";
    private readonly DrawCanvas _canvas = new() { Height = 250, Margin = new Thickness(0, 6, 0, 2) };
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 0, SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(6, 0, 6, 0) };
    private readonly Dictionary<string, TextBox> _std = new();
    /// <summary>횡단면도 창의 터파기 설정 칸(기준값의 일부).</summary>
    private readonly Dictionary<string, TextBox> _xstd = new();
    private static readonly (string Key, string Label, string Tip)[] XstdFields =
    {
        ("DepthLimit", "깊이 구분(m)", "터파기 깊이 구분 · 0 = 안 나눔"), ("FeatureNear", "근접 알림(m)", "현황 시설이 터파기 끝에서 이 거리 안이면 «근접»으로 알림"),
        ("XsecViewLeft", "횡단 폭 좌(m)", "횡단면도에 그리는 폭 — 관 중심에서 왼쪽 · 0 = 터파기 둘레만"), ("XsecViewRight", "횡단 폭 우(m)", "횡단면도에 그리는 폭 — 관 중심에서 오른쪽 · 0 = 터파기 둘레만"),
    };
    private readonly ComboBox _fKind = Pick(120, "아스콘 포장", "콘크리트 포장", "보도블록", "연석", "L형 측구", "U형 측구", "석축", "옹벽", "담장");
    private readonly TextBox _fH = Txt("", 48), _fW = Txt("", 48);
    /// <summary>포장 구역을 안 그린 곳의 지표(Standards.DefaultSurface) — 순서 = SurfaceKind(비포장 · 아스콘 · 콘크리트 · 보도블록).</summary>
    private readonly ComboBox _fBase = Pick(110, "비포장(토사)", "아스콘 포장", "콘크리트 포장", "보도블록");
    private readonly TextBlock _featText = Status(), _fHint = Status();
    private readonly CheckBox _odDn = new() { Content = "외경 = 호칭경", Margin = new Thickness(0, 4, 12, 0) };
    private readonly CheckBox _dist = new() { Content = "배수관(소화전 · 이격 0.3)", Margin = new Thickness(0, 4, 0, 0) };
    private List<SectionResult> _secs = new();
    private List<string> _keys = new();
    private RouteData? _routeData;
    private bool _busy;
    /// <summary>
    /// 창에 보인 자료가 나온 도면(Database 의 포인터 값) — [적용]이 다른 도면에 쓰지 않게 견준다.
    /// 포장 객체끼리 견주면 Civil 이 부를 때마다 새 포장 객체를 줄 경우 늘 «다른 도면»이 된다(2차 검토) → 값으로.
    /// </summary>
    private IntPtr _dataDb;
    private readonly TextBlock _stale = new()
    {
        Text = "큰 도면 — 아래 값은 지난 계산 → [새로 고침]", TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Warn,
        Margin = new Thickness(4, 0, 4, 8), Visibility = Visibility.Collapsed,
    };
    /// <summary>큰 도면: 저절로 하는 새로 고침은 가볍게(전체 계산은 [새로 고침] 단추로).</summary>
    private bool _light;
    /// <summary>전체 새로 고침이 이보다 오래 걸리면(ms) 큰 도면으로 본다.</summary>
    private const int SlowMs = 1500;
    /// <summary>기준값 칸을 사용자가 고쳤는지(고친 값은 새로 고침이 덮지 않는다) · 지금 채우는 중인지.</summary>
    private bool _stdDirty, _filling;
    private string _stdFor = "";

    internal const int PanelWidth = 380;

    private static TextBlock Status() => new() { TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, Margin = new Thickness(0, 2, 0, 4) };

    public PipePanel() : this(-1) { }

    /// <param name="fixedStage">−1 = 큰 드롭박스로 단계를 고르는 창 · 0 이상 = 그 단계만 보이는 따로 뜨는 창(평면 창 · 지장물 창 …).</param>
    public PipePanel(int fixedStage)
    {
        // ★[JACK 1130] 고르는 것 · 넣는 값은 전부 이 창의 칸 — 단추는 그 값을 명령에 넘기고(PipeArgs) 명령줄은 묻지 않는다. 도면에서 찍는 것(점 · 선)만 마우스.
        //   모양은 부지정지 창과 같게: 머리띠 · 맨 위 도움말 애니메이션(단추에 마우스를 올리면 그 기능의 예시) · 흰 카드 · 큰 동작 단추(DhAction).
        //   «DH 관로» 창 = 맨 위 큰 드롭박스로 단계를 고름 / 평면 창 · 지장물 창 = 그 단계만 보이는 따로 뜨는 창(같은 카드).
        _fixed = fixedStage;
        var stack = new StackPanel { Margin = new Thickness(10, 6, 10, 4) };
        try
        {
            var head = DhBrand.Header(fixedStage < 0 ? "DH 관로" : "DH 관로 — " + PipeStage.Short[fixedStage],
                fixedStage < 0 ? "단계를 고르면 그 단계의 기능만 보입니다" : PipeStage.Hint[fixedStage],
                drag: null, onClose: null, logoHeight: 17, titleSize: 13, pad: new Thickness(9, 4, 0, 4));
            head.Background = Brushes.Transparent;
            head.Margin = new Thickness(0, 0, 0, 4);
            stack.Children.Add(head);
        }
        catch { }
        if (fixedStage < 0)
        {
            foreach (int n in PipeStage.Shown) _stage.Items.Add(PipeStage.Names[n]);
            _stage.SelectedIndex = Math.Max(0, Array.IndexOf(PipeStage.Shown, PipeStage.Current));
            _stage.SelectionChanged += (_, _) => { _go = -1; if (_stage.SelectedIndex >= 0) PipeStage.Set(PipeStage.Shown[_stage.SelectedIndex]); ShowStage(); };
            PipeStage.Changed += () => { try { _go = -1; _stage.SelectedIndex = Math.Max(0, Array.IndexOf(PipeStage.Shown, PipeStage.Current)); ShowStage(); } catch { } };
            stack.Children.Add(_stage);
        }
        // 도움말 애니메이션 — «도움말» 체크로 접는다(끈 채로 두면 다른 관로 창도 접힌 채)
        var help = new CheckBox { Content = "도움말", IsChecked = PipeStage.HelpOn, FontSize = 11, Foreground = DhBrand.Sub, Margin = new Thickness(2, 0, 0, 4) };
        _demo.Visibility = PipeStage.HelpOn ? Visibility.Visible : Visibility.Collapsed;
        _demo.Margin = new Thickness(0, 0, 0, 8);
        help.Click += (_, _) => { PipeStage.HelpOn = help.IsChecked == true; _demo.Visibility = PipeStage.HelpOn ? Visibility.Visible : Visibility.Collapsed; };
        stack.Children.Add(help);
        stack.Children.Add(_demo);
        stack.Children.Add(_stale);
        void Add(int stage, UIElement card) { _cards.Add((stage, card)); stack.Children.Add(card); }

        // ══ 0 준비 — 원지반 · 지층 ══
        _surfPick.SelectionChanged += (_, _) =>
        {
            if (_filling || _surfPick.SelectedItem is not string nm) return;
            Send("DHPIPESURF", D(("surf", nm)));
        };
        var b1 = new StackPanel();
        b1.Children.Add(_surf);
        b1.Children.Add(Row(Lab("지표면"), _surfPick));
        HookDemo(_surfPick, "ground");
        Add(0, Card("원지반", b1,
            A("원지반 가져오기", "DHPIPEGRADING", "부지정지의 원지반 가져오기 창", () => D(("g", "G")), null, primary: true, demo: "ground"),
            A("수치지도", "DHPIPEGRADING", "부지정지 — 수치지도(DXF) → 원지반", () => D(("g", "N")), null, demo: "ground"),
            A("원지형 자르기", "DHPIPEGRADING", "부지정지 — 원지형 자르기", () => D(("g", "C")), null, demo: "gcrop"),
            A("로드뷰", "DHPIPEGRADING", "부지정지 — 찍은 자리 로드뷰", () => D(("g", "V")), null, demo: "ground")));

        Dictionary<string, string> strataArgs() => D(("sop", "A"), ("soil", _sSoil.Text), ("wr", _sWr.Text), ("wd", _sWd.Text));
        var b0s = new StackPanel();
        b0s.Children.Add(_strata);
        b0s.Children.Add(Btns(A("지층 창", "DHPIPEBORE", "보링공 · 층 · 지하수위 → 단면 · 종단 · 토적표에 반영", null, null, primary: true)));
        b0s.Children.Add(Head("어림 값(보링공 없을 때)"));
        b0s.Children.Add(Row(Lab("토사"), _sSoil, Lab("풍화암"), _sWr, Lab("지하수위"), _sWd, Lab("m")));
        b0s.Children.Add(Btns(
            A("측점에 넣기", "DHPIPESTRATA", "평면에서 찍은 측점에 위의 두께 · 지하수위(빈칸 = 없음)", strataArgs, "자리 찍기"),
            A("노선 전체에 넣기", "DHPIPESTRATA", "노선 전체에 위의 두께 · 지하수위", () => { var a = strataArgs(); a["where"] = "all"; return a; })));
        b0s.Children.Add(Scroll(_strataList, 80));
        if (!PipeStage.PlanOnly) Add(0, Card("지층", b0s));

        // ══ 1 지장물 — SHP 가져오기 · 그리기 · 고르기 · 찍기(따로 뜨는 창) ══
        _oKind.SelectionChanged += (_, _) => ObstShape();
        ObstShape();
        Dictionary<string, string> obstArgs() => D(("okind", "WSRGTEBX"[Math.Max(0, _oKind.SelectedIndex)].ToString()),
            ("od", _oDia.Text), ("ow", _oW.Text), ("oh", _oH.Text), ("odep", _oDep.Text));
        var b0o = new StackPanel();
        b0o.Children.Add(Row(Lab("종류"), _oKind, _oRound, _oBox));
        b0o.Children.Add(Row(Lab("윗면 깊이"), _oDep, Lab("m(지반 아래)")));
        Add(1, Card("지장물 제원", b0o));

        var pickShp = new Button { Content = "SHP 파일 고르기…", Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        pickShp.Click += (_, _) => PickShp();
        Dictionary<string, string> shpArgs()
        {
            var a = obstArgs();
            a["path"] = _shpPath;
            a["fdia"] = _shpDia.SelectedIndex > 0 ? (string)_shpDia.SelectedItem : "";
            a["fdep"] = _shpDep.SelectedIndex > 0 ? (string)_shpDep.SelectedItem : "";
            a["diaunit"] = _shpUnit.SelectedIndex == 1 ? "m" : "mm";
            return a;
        }
        var bShp = new StackPanel();
        bShp.Children.Add(pickShp);
        bShp.Children.Add(_shpName);
        bShp.Children.Add(Row(Lab("관경 칸"), _shpDia, _shpUnit));
        bShp.Children.Add(Row(Lab("깊이 칸"), _shpDep, Lab("m")));
        _shpGo = A("SHP 가져오기", "DHPIPEOBSTSHP", "지하시설물 선(SHP)을 평면에 그리고 노선과 만나는 곳마다 지장물 — 관경 · 깊이 칸이 없는 줄은 위 제원의 값 · 좌표는 도면과 같은 좌표계", shpArgs, null, primary: true, demo: "shp");
        _shpGo.IsEnabled = false;
        bShp.Children.Add(Btns(_shpGo));
        Add(1, Card("SHP 가져오기", bShp));

        Add(1, Card("그리기 · 고르기 · 찍기", new StackPanel(),
            A("지장물 그리기", "DHPIPEOBSTDRAW", "평면에 지장물 선을 그리기(점 찍기 · Enter 로 끝) — 노선과 만나는 곳마다 지장물", obstArgs, "점 찍기", primary: true, demo: "odraw"),
            A("지장물 선 고르기", "DHPIPEOBSTSEL", "도면의 지하시설물 선을 고르면 노선과 만나는 곳마다 지장물", obstArgs, "선 고르기", primary: true, demo: "opick"),
            A("지장물 찍기", "DHPIPEOBST", "노선 위 한 자리를 찍어 지장물 하나", obstArgs, "자리 찍기", demo: "opoint")));
        Add(1, Card("지장물 목록", Scroll(_obstList, 260)));

        // ══ 2 평면 — 계획노선 · 측점 · 굽은 점 · 곡관 · 분기 · 밸브 자리 · 포장 구역 · 매개변수(따로 뜨는 창) ══
        Dictionary<string, string> pipeArgs() => D(("name", _rName.Text), ("mat", _rMat.SelectedIndex == 1 ? "S" : "D"), ("dn", _rDn.Text), ("snap", _snapOn.IsChecked == true ? "Y" : "N"), ("snaptol", _par.TryGetValue("SnapTol", out var stb) ? stb.Text : ""));
        _snapOn.Click += (_, _) => { if (_routeData != null) Send("DHPIPESNAP", D(("snap", "Y"))); };
        _snapOff.Click += (_, _) => { if (_routeData != null) Send("DHPIPESNAP", D(("snap", "N"))); };
        HookDemo(_snapOn, "bend"); HookDemo(_snapOff, "bend");
        _snapOff.Content = "① 있는 그대로"; _snapOn.Content = "② 보정";
        _snapOff.ToolTip = "그린 노선을 그대로 씀 — 굽은 점마다 맞는 규격 곡관을 고르고, 곡관 하나로 안 되는 곳은 ⚠(빨간 표시)";
        _snapOn.ToolTip = "노선을 그릴 때 ⚠ 굽은 점을 허용폭 안에서 옮겨 규격 각에 맞춤(시점 · 종점 고정 · 맞는 점은 그대로) — 이미 그린 노선은 목록에서 점마다 [옮기기] · [나누기]";
        var b2 = new StackPanel();
        b2.Children.Add(_route);
        b2.Children.Add(Row(Lab("이름"), _rName, Lab("관"), _rMat, _rDn, Lab("mm")));
        if (PipeStage.BendInPlan) b2.Children.Add(Row(Lab("곡관"), _snapOff, _snapOn));
        b2.Children.Add(Btns(
            A("노선 그리기", "DHPIPEDRAW", "평면에 점을 찍어 계획노선을 바로 그리기(Enter 로 끝) — 위의 이름 · 관 · 곡관 방식으로", pipeArgs, "점 찍기", primary: true, demo: "route"),
            A("폴리선으로 노선 만들기", "DHPIPEROUTE", "그려 둔 폴리선을 고르면 그 선이 노선(Civil 선형) — 위의 이름 · 관 · 곡관 방식으로", pipeArgs, "폴리선 고르기", primary: true, demo: "poly"),
            A("관 바꾸기 — 전체", "DHPIPERUN", "노선 전체를 위의 관으로", () => { var a = pipeArgs(); a["range"] = "all"; return a; }, null, demo: "run"),
            A("관 바꾸기 — 구간", "DHPIPERUN", "평면에서 두 점을 찍은 구간만 위의 관으로", pipeArgs, "두 점 찍기", demo: "run"),
            A("다룰 노선 고르기", "DHPIPEPICK", "노선이 여럿일 때 — 다룰 선형을 고름", null, "선형 고르기")));
        var delRoute = new Button { Content = "이 노선 지우기", Height = 24, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 2, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "지금 노선을 통째로 지움 — 선형 · 종단 · 평면 표시 · 노선 자료(DHPIPEROUTEDEL)" };
        DateTime delArmed = DateTime.MinValue;
        delRoute.Click += (_, _) =>
        {
            if ((DateTime.UtcNow - delArmed).TotalSeconds > 5) { delArmed = DateTime.UtcNow; delRoute.Content = "노선 지움 — 한 번 더"; return; }
            delArmed = DateTime.MinValue; delRoute.Content = "이 노선 지우기";
            Send("DHPIPEROUTEDEL");
        };
        b2.Children.Add(delRoute);
        Add(2, Card("계획노선", b2));

        var b2s = new StackPanel();
        b2s.Children.Add(_staText);
        b2s.Children.Add(Btns(A("측점 더하기", "DHPIPESTA", "간격 측점 말고 꼭 단면을 볼 자리를 평면에서 찍기(도로 횡단 · 구조물 앞 …)", null, "자리 찍기", demo: "sta")));
        b2s.Children.Add(Scroll(_staList, 80));
        Add(2, Card("측점", b2s));

        var b2v = new StackPanel();
        b2v.Children.Add(Scroll(_bendList, PipeStage.BendInPlan ? 260 : 120));
        var vtxBtns = new List<Button>
        {
            A("굽은 점 옮기기", "DHPIPEVTX", "굽은 점 가까이 찍고 → 새 자리 찍기", () => D(("op", "M")), "두 점 찍기", demo: "vtx"),
            A("굽은 점 더하기", "DHPIPEVTX", "새 굽은 점 자리를 찍기 — 가장 가까운 변에 끼움", () => D(("op", "A")), "자리 찍기", demo: "vtx"),
            A("굽은 점 빼기", "DHPIPEVTX", "뺄 굽은 점 가까이 찍기", () => D(("op", "D")), "자리 찍기", demo: "vtx"),
        };
        if (PipeStage.BendInPlan) vtxBtns.AddRange(new[]
        {
            A("굽은 점 나누기", "DHPIPEVTX", "곡관 하나로 안 되는 굽은 점 가까이 찍기 → 규격 곡관 + 단관 + 곡관으로 나눔(앞 · 뒤 변은 그대로)", () => D(("op", "S")), "자리 찍기", demo: "split"),
            A("안 맞는 곳 모두 나누기", "DHPIPEVTX", "⚠ 표시된 굽은 점(곡관 하나로 안 되는 곳)을 모두 나눔", () => D(("op", "X")), null, primary: true, demo: "split"),
            A("안 맞는 곳 모두 옮겨 맞추기", "DHPIPEVTX", "⚠ 굽은 점을 허용폭 안에서 옮겨 규격 각에 맞춤 — 시점 · 종점 고정 · 멀쩡한 이웃이 나빠지는 곳은 그대로 둠", () => D(("op", "Y")), null, demo: "bend"),
        });
        b2v.Children.Add(Btns(vtxBtns.ToArray()));
        var bendCard = Card(PipeStage.BendInPlan ? "굽은 점 · 곡관 제원" : "굽은 점", b2v);
        HookDemo(bendCard, "bend", only: _bendList);
        Add(2, bendCard);

        var b2t = new StackPanel();
        b2t.Children.Add(Row(Lab("분기 관경"), _tDn, Lab("mm")));
        b2t.Children.Add(Btns(A("분기 넣기", "DHPIPETEE", "분기 자리를 평면에서 찍기 — 노선의 어느 쪽에 찍었는지가 분기 방향", () => D(("tdn", _tDn.Text)), "자리 찍기", primary: true, demo: "tee")));
        b2t.Children.Add(Scroll(_teeList, 100));
        Add(2, Card("분기(T자)", b2t));

        var b2a = new StackPanel();
        b2a.Children.Add(Row(Lab("종류"), _aKind));
        b2a.Children.Add(Btns(A("밸브 넣기", "DHPIPEAPPT", "밸브 · 소화전 자리를 평면에서 찍기(여러 곳 · Enter 로 끝) — 공기밸브 · 이토밸브 자리 제안은 종단 단계의 가이드안",
            () => D(("akind", "GADH"[Math.Max(0, _aKind.SelectedIndex)].ToString())), "자리 찍기", primary: true, demo: "valve")));
        b2a.Children.Add(Scroll(_apptList, 110));
        Add(2, Card("밸브 자리", b2a));

        // 매개변수 — 평면 표시에 쓰는 값. [적용]하면 저장하고 평면 표시를 다시 그린다
        var parGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (key, label, tip) in ParFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, TextAlignment = TextAlignment.Right, ToolTip = tip };
            tb.TextChanged += (_, _) => { if (!_filling) _stdDirty = true; };
            _par[key] = tb;
            cell.Children.Add(tb);
            parGrid.Children.Add(cell);
        }
        var parApply = A("적용", "DHPIPEMARKS", "매개변수를 이 노선에 저장하고 평면 표시(측점 · 곡관 제원 · 이름표)를 다시 그림", null, null, primary: true, send: false, demo: "param");
        parApply.Click += (_, _) => { if (ApplyStd(_par)) Send("DHPIPEMARKS"); };
        // 라벨 — 글 꼴(«{필드}»)을 바꾸고, 손으로 옮긴 라벨을 본다(기획서 5장: 원본과 연결된 관리 라벨)
        var lblBody = new StackPanel();
        lblBody.Children.Add(_lblText);
        foreach (var (key, name, fields) in LabelFormat.Kinds)
        {
            var tb = new TextBox { Height = 26, Margin = new Thickness(0, 0, 0, 4), ToolTip = "쓸 수 있는 필드: " + fields + " — 예 {관경} · 숫자 꼴 {연장:0.0} · 비우면 기본값" };
            tb.TextChanged += (_, _) => { if (!_filling) _stdDirty = true; };
            _lbl[key] = tb;
            var row = new DockPanel();
            var lab = new TextBlock { Text = name, Width = 78, Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(lab, Dock.Left);
            row.Children.Add(lab);
            row.Children.Add(tb);
            lblBody.Children.Add(row);
        }
        Dictionary<string, string> lblArgs()
        {
            var a = new Dictionary<string, string>();
            foreach (var (key, tb) in _lbl) a["lbl." + key] = tb.Text;
            return a;
        }
        var lblApply = A("라벨 다시 쓰기", "DHPIPEMARKS", "위 글 꼴로 평면 라벨을 다시 씀 — 손으로 옮긴 라벨의 자리는 그대로 · 값만 바뀜", lblArgs, null, primary: true);
        lblApply.Click += (_, _) => _stdDirty = false;
        var lblReset = new Button { Content = "옮긴 라벨 되돌리기", Height = 24, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "손으로 옮긴 라벨을 전부 저절로 놓이는 자리로(DHPIPELABELRESET)" };
        DateTime resetArmed = DateTime.MinValue;
        lblReset.Click += (_, _) =>
        {
            if ((DateTime.UtcNow - resetArmed).TotalSeconds > 5) { resetArmed = DateTime.UtcNow; lblReset.Content = "전부 되돌림 — 한 번 더"; return; }
            resetArmed = DateTime.MinValue; lblReset.Content = "옮긴 라벨 되돌리기";
            Send("DHPIPELABELRESET");
        };
        Add(2, Card("라벨", lblBody, lblApply, lblReset));

        var parBody = new StackPanel();
        parBody.Children.Add(parGrid);
        _spFab.Click += (_, _) => _stdDirty = true;
        _joint.SelectedIndex = 0;
        _joint.ToolTip = "주철관의 이음 형식 — 형식 · 관경마다 굴곡 허용각이 다름(핸드북의 최대 허용각 그대로). 강관은 용접(이음에서 각을 안 받음)";
        _joint.SelectionChanged += (_, _) => { if (!_filling) _stdDirty = true; };
        _allow90.Click += (_, _) => _stdDirty = true;
        if (PipeStage.BendInPlan)
        {
            parBody.Children.Add(Row(Lab("주철관 이음"), _joint));
            parBody.Children.Add(_allow90);
        }
        Add(2, Card("매개변수", parBody, parApply));

        // ══ 3 종평면도 — 종단(토피) · 곡관 라벨(수평 · 수직) · 밸브 자리 · 종평면도 · 매개변수 ══
        //   ★[JACK 1130] 평면에서 노선을 잡으면 여기서 바로 종단 — 토피는 매개변수 · 종단뷰 자리는 묻지 않는다(노선 아래쪽에 저절로).
        //   PVI 를 끌어 고치면 수평 · 수직곡관 라벨이 저절로 다시 그려진다.
        _profBtn = A("종단 만들기", "DHPIPEPROFILE", "원지반에서 토피만큼 내린 관저고 종단(꺾임이 가장 적게) — 놓을 자리를 찍으면 주황 가이드 안에 종단뷰 + 곡관 라벨 · 그 뒤 PVI 를 끌어 고침", null, null, primary: true, send: false, demo: "prof");
        DateTime profArmed = DateTime.MinValue;
        _profBtn.Click += (_, _) =>
        {
            // 종단이 이미 있으면 PVI 가 지워진다 → 한 번 더 눌러야 간다
            if (_hasProfile && (DateTime.UtcNow - profArmed).TotalSeconds > 5) { profArmed = DateTime.UtcNow; _profText.Text = "PVI 지워짐 — 한 번 더"; return; }
            profArmed = DateTime.MinValue;
            Send("DHPIPEPROFILE", D(("redo", "Y"), ("cover", _pCover.Text), ("band", _pBand.Text), ("hs", _hs.Text), ("vs", _vs.Text), ("planh", _planH.Text), ("sauto", _scaleAuto.IsChecked == true ? "Y" : "N"), ("pbreak", BreakArg()), ("avoid", _pAvoid.IsChecked == true ? "Y" : "N"), ("clear", _pClear.Text)));
        };
        _pCover.ToolTip = "최소 토피(m) — 지반에서 관 위까지. 종단을 만들 때 이 깊이를 지킨다";
        _pBand.ToolTip = "여유(m) — 토피보다 이만큼 더 깊어져도 됨. 크면 꺾임(PVI)이 적고, 작으면 지반을 바짝 따라감";
        HookDemo(_pCover, "cover"); HookDemo(_pBand, "band");
        var b3 = new StackPanel();
        b3.Children.Add(_prof);
        // 이름표 칸의 너비를 맞춘 줄 — 창을 넓혀도 칸들이 한 줄로 가지런하다
        Grid Line(string label, params UIElement[] items)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var lb = Lab(label);
            g.Children.Add(lb);
            var w = new WrapPanel();
            foreach (var i in items) w.Children.Add(i);
            Grid.SetColumn(w, 1);
            g.Children.Add(w);
            return g;
        }

        // ════ ㉮ 관 높이(설계) — 값을 바꾸고 [종단 다시 만들기]
        b3.Children.Add(Head("관 높이 — 값을 바꾸면 [종단 다시 만들기]"));
        b3.Children.Add(Line("토피", _pCover, Lab("m"), Lab("   여유"), _pBand, Lab("m")));
        _pRef.SelectedIndex = 0;
        _pRef.ToolTip = "끌어 고치는 PVI 선이 관의 어디인지 — 관 하단(관저고) · 관 중심 · 관 상단. 바꿔도 관은 제자리이고 PVI 선만 그 높이로 옮겨짐";
        _pRef.SelectionChanged += (_, _) => { if (!_filling && _routeData != null) Send("DHPIPEPROFMARKS", D(("ref", "BCT"[Math.Max(0, _pRef.SelectedIndex)].ToString()))); };
        HookDemo(_pRef, "pref");
        b3.Children.Add(Line("PVI 선", _pRef));
        _pAvoid.ToolTip = "종단을 만들 때 지장물(횡단 매설물)을 이격만큼 위 · 아래로 비켜 감 — 하천 횡단 · 추진 구간은 늘 반영";
        _pClear.ToolTip = "다른 매설물과 띄울 거리(m) — 0 이면 용도에 따름(도 · 송수 0.5 · 배수 0.3)";
        HookDemo(_pAvoid, "prof"); HookDemo(_pClear, "prof");
        _pAvoid.Content = "피해 감";
        b3.Children.Add(Line("지장물", _pAvoid, Lab("이격"), _pClear, Lab("m")));
        _profBtn.ToolTip = "관 높이를 새로 계산해 종단을 다시 그림 — 손으로 고친 PVI 는 지워짐(처음에는 놓을 자리를 한 번 찍음)";
        b3.Children.Add(Btns(_profBtn));
        b3.Children.Add(Scroll(_issues, 90));

        // ════ ㉯ 도면(축척 · 자리) — 관 높이는 그대로 두고 그림만 바꾼다 → [축척 적용]
        b3.Children.Add(Head("도면 축척 — 관 높이는 그대로 · [축척 적용]"));
        _hs.ToolTip = "가로 축척(샘플 1:1000) — 작게 하면(1:500 …) 한 장에 담는 길이가 줄어 종단도가 여러 장으로 나뉨";
        _vs.ToolTip = "세로 축척(샘플 1:200) — 넣은 값으로 그림";
        HookDemo(_hs, "pplace"); HookDemo(_vs, "pplace");
        _scAuto.ToolTip = "프로그램이 정함 — 가로: 노선이 한 장에 들어가면 크게(1:200 ~ 1:500), 아니면 1:1000 여러 장 · 세로: 1:200 부터 들어갈 때까지";
        _scManual.ToolTip = "가로 · 세로 축척을 직접 넣음 — 세로는 넣은 값 그대로 그림";
        _pCut.ToolTip = "표고 차가 커서 넣은 세로 축척으로 종단 자리에 안 들어가는 곳 —\n· 켬: 중간에 축을 다시 세워 끊어 이음(넣은 축척 그대로)\n· 끔: 끊지 않고, 들어갈 때까지 세로 축척을 줄임";
        void ScaleShape()
        {
            bool auto = _scaleAuto.IsChecked == true;
            _hs.IsEnabled = _vs.IsEnabled = _pCut.IsEnabled = !auto;
            if (_scAuto.IsChecked != auto) _scAuto.IsChecked = auto;
            if (_scManual.IsChecked != !auto) _scManual.IsChecked = !auto;
        }
        _scaleAuto.Checked += (_, _) => ScaleShape();
        _scaleAuto.Unchecked += (_, _) => ScaleShape();
        _scAuto.Checked += (_, _) => { if (_scaleAuto.IsChecked != true) _scaleAuto.IsChecked = true; };
        _scManual.Checked += (_, _) => { if (_scaleAuto.IsChecked != false) _scaleAuto.IsChecked = false; };
        ScaleShape();
        HookDemo(_scAuto, "pplace"); HookDemo(_scManual, "pplace"); HookDemo(_pCut, "pbreak");
        b3.Children.Add(Line("축척", _scAuto, _scManual));
        b3.Children.Add(Line("", Lab("가로 1:"), _hs, Lab("   세로 1:"), _vs));
        b3.Children.Add(Line("", _pCut));
        _planH.ToolTip = "장 안 평면 자리의 높이(종이 mm) — 위 왼쪽이 평면, 그 아래가 종단. 줄이면 종단 자리가 커져 덜 끊김";
        HookDemo(_planH, "psheet");
        b3.Children.Add(Line("평면 높이", _planH, Lab("mm")));
        _pScaleNote.ToolTip = "지난번 종단을 만들 때 세로 축척이 어떻게 정해졌는지";
        b3.Children.Add(_pScaleNote);
        // 단추 둘은 나란히(창을 넓히면 같이 넓어진다)
        var scaleBtns = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 0) };
        scaleBtns.Children.Add(_scaleBtn = A("축척 적용", "DHPIPEPROFPLACE", "관 높이(손으로 고친 PVI)는 그대로 두고 축척 · 평면 높이만 바꿔 같은 자리에 다시 그림", () => D(("hs", _hs.Text), ("vs", _vs.Text), ("planh", _planH.Text), ("sauto", _scaleAuto.IsChecked == true ? "Y" : "N"), ("pbreak", BreakArg())), null, demo: "pplace"));
        scaleBtns.Children.Add(A("자리 옮기기", "DHPIPEPROFPLACE", "종단도를 다른 자리로 옮김 — 놓을 자리를 찍음(관 높이는 그대로)", () => D(("pick", "Y"), ("hs", _hs.Text), ("vs", _vs.Text), ("planh", _planH.Text), ("sauto", _scaleAuto.IsChecked == true ? "Y" : "N"), ("pbreak", BreakArg())), "자리 찍기", demo: "pplace"));
        b3.Children.Add(scaleBtns);
        Add(3, Card("① 종단 설계", b3));

        var b3b = new StackPanel();
        b3b.Children.Add(_pBendSum);
        b3b.Children.Add(Scroll(_pBends, 196));
        _joint.SelectedIndex = 0;
        _joint.ToolTip = "주철관의 이음 형식 — 이음에서 받을 수 있는 작은 꺾임(형식 · 관경별 최대 굴곡 허용각 안)은 곡관을 안 적음. 강관은 용접";
        _joint.SelectionChanged += (_, _) => { if (!_filling && _routeData != null && !PipeStage.BendInPlan) Send("DHPIPEPROFMARKS", D(("joint", _joint.SelectedIndex == 1 ? "T" : "K"))); };
        HookDemo(_joint, "joint");
        if (!PipeStage.BendInPlan) b3b.Children.Add(Row(Lab("주철관 이음"), _joint));
        b3b.Children.Add(_pBendState);
        // ★[JACK 1202 «목록의 줄을 누르면 그 아래에 [각 맞춤] · [단관 포함 분리]가 바로 나오게 · 아래의 단추 셋은 없앰»]
        //   [곡관 라벨 다시 그리기]도 뺀다 — 라벨은 PVI · 노선을 고치면 저절로 다시 그려진다(명령 DHPIPEPROFMARKS 는 남아 있다)
        var bendCard3 = Card("② 곡관 — 수평 · 수직", b3b);
        HookDemo(bendCard3, "pvi", only: _pBends);
        Add(3, bendCard3);

        var b3g = new StackPanel();
        b3g.Children.Add(Row(Lab("종류"), _pKind));
        b3g.Children.Add(Btns(
            A("밸브 넣기 — 종단에서", "DHPIPEAPPT", "종류를 고르고 종단뷰에서 자리를 찍기(여러 곳 · Enter 로 끝) — 높은 곳 공기밸브 · 낮은 곳 이토밸브", () => D(("akind", "GADH"[Math.Max(0, _pKind.SelectedIndex)].ToString()), ("in", "prof")), "종단뷰 찍기", primary: true, demo: "pvalve"),
            A("밸브 자리 제안", "DHPIPEGUIDE", "공기밸브(높은 곳) · 이토밸브(낮은 곳) · 제수밸브 · 소화전 자리를 프로그램이 제안", () => D(("avoid", "N")), null, demo: "pvalve")));
        Add(3, Card("③ 밸브 자리", b3g));

        var b3s = new StackPanel();
        b3s.Children.Add(new TextBlock { Text = "모형의 장(종단 · 키맵 · 범례 · 노트)에 도곽을 입히고 평면을 비춰 배치탭으로", Foreground = DhBrand.Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        _notes.ToolTip = "장 오른쪽 아래 NOTE 칸에 들어가는 글 — 줄마다 한 항목";
        b3s.Children.Add(Lab("노트"));
        b3s.Children.Add(_notes);
        b3s.Children.Add(Btns(A("노트 적용", "DHPIPEPROFMARKS", "NOTE 칸의 글을 바꿔 다시 그림", () => D(("notes", _notes.Text.Replace("\r", "").Replace("\n", "|"))), null)));
        b3s.Children.Add(Btns(
            A("종평면도 만들기", "DHPIPESHEET", "지금 노선 · 종단으로 종평면도를 배치탭에 만듦 — 한 장에 다 안 들어가면 매치라인에서 끊어 여러 장 · 만든 탭을 바로 엶", () => D(("pp", "Y"), ("hs", _hs.Text), ("vs", _vs.Text), ("planh", _planH.Text), ("sauto", _scaleAuto.IsChecked == true ? "Y" : "N"), ("pbreak", BreakArg())), null, primary: true, demo: "psheet"),
            A("종평면도 지우기", "DHPIPESHEETDEL", "이 노선의 종평면도 탭을 지움", null, null)));
        Add(3, Card("④ 종평면도", b3s));

        // ══ 8 현황 — 기존 시설물(JACK 1201) ══
        void FeatShape()
        {
            int i = Math.Max(0, _fKind.SelectedIndex);
            _fH.IsEnabled = i >= 3 && i != 4;          // 연석 · U형 측구 · 석축 · 옹벽 · 담장
            _fW.IsEnabled = i is 3 or 4 or 5;         // 연석 · 측구
            _fHint.Text = i switch
            {
                0 or 1 or 2 => "닫힌 면으로 그림 · 두께는 기준값",
                3 => "선 · 표준 0.20 × 0.30",
                4 => "선 · 표준 폭 0.50",
                5 => "선 · 표준 0.50 × 0.50",
                6 or 7 => "선 · 높이를 비우면 지반 높이 차에서 잼",
                _ => "선 · 표준 높이 1.5",
            };
        }
        _fKind.SelectionChanged += (_, _) => FeatShape();
        FeatShape();
        Dictionary<string, string> featArgs(string mode) => D(("fkind", "ACBKLUSRF"[Math.Max(0, _fKind.SelectedIndex)].ToString()), ("fmode", mode), ("fh", _fH.Text), ("fw", _fW.Text));
        var b8 = new StackPanel();
        b8.Children.Add(_featText);
        b8.Children.Add(Row(Lab("종류"), _fKind));
        b8.Children.Add(Row(Lab("높이"), _fH, Lab("폭"), _fW, Lab("m")));
        b8.Children.Add(_fHint);
        b8.Children.Add(Btns(
            A("그리기", "DHPIPEFEAT", "고른 종류를 평면에 점을 찍어 그림 — Enter 로 하나 끝 · 이어서 또 그림 · 첫 점에서 Enter 로 마침", () => featArgs("D"), "점 찍기", primary: true, demo: "zone"),
            A("있는 선 지정", "DHPIPEFEAT", "측량도 등 이미 있는 선을 골라 그 종류로 지정 — 원본은 그대로 두고 사본을 만듦", () => featArgs("P"), "선 고르기", demo: "zone")));
        _fBase.ToolTip = "포장 구역을 안 그린 곳의 지표 — 횡단(작성기)을 정한 구간은 그 횡단의 지표가 먼저";
        _fBase.SelectionChanged += (_, _) => { if (!_filling) SaveBaseSurface(); };
        b8.Children.Add(Row(Lab("포장을 안 그린 곳"), _fBase));
        b8.Children.Add(new TextBlock { Text = "지우기 = 평면에서 그 선을 지움 · 터파기에 걸리면 횡단면도에 저절로 나옴", Foreground = DhBrand.Sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
        Add(8, Card("현황 그리기", b8));

        // ══ 4 횡단 — 구간 공법 · 단면 미리보기 · 횡단도 ══
        var b4m = new StackPanel();
        // ★[JACK 1201 «터파기 구간 설정이라는 버튼 → 팝업창 안에서 구간 설정 · 목록 · 노선도»] 구간은 팝업에서 정한다(여기는 요약만)
        var spanBtn = new Button { Content = "터파기 구간 설정", Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(0, 0, 6, 6), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "구간마다 터파기 방식 또는 횡단을 정하는 창 — 구간 목록 · 개략 노선도(색 · 길이) · 터파기 횡단 작성기" };
        spanBtn.Click += (_, _) => { try { TrenchSpanWindow.ShowIt(); } catch (System.Exception ex) { PipeLog.Line("[터파기 구간 설정] 창 — " + ex.Message); } };
        _primary.Add(spanBtn);
        b4m.Children.Add(spanBtn);
        b4m.Children.Add(Scroll(_methods, 130));
        Add(4, Card("터파기 구간", b4m));

        // 터파기 설정(노선 기준값의 일부) — [적용]하면 미리보기 · 평면 터파기 테두리가 바로 바뀐다
        var xgrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (key, label, tip) in XstdFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, TextAlignment = TextAlignment.Right, ToolTip = tip };
            tb.TextChanged += (_, _) => { if (!_filling) _stdDirty = true; };
            _xstd[key] = tb;
            cell.Children.Add(tb);
            xgrid.Children.Add(cell);
        }
        var b4x = new StackPanel();
        var trenchBtn = new Button { Content = "터파기 횡단 작성기", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "표준횡단(방식 · 구배 · 포장 층 · 가시설 · 관보호공)을 그림 · 치수를 보며 만들고 저장하는 창 — 만든 횡단은 [터파기 구간 설정]에서 구간마다 지정" };
        trenchBtn.Click += (_, _) => EditTrench();
        b4x.Children.Add(trenchBtn);
        b4x.Children.Add(_trenchText);
        b4x.Children.Add(xgrid);
        var xapply = new Button { Content = "적용", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "이 노선의 횡단 설정으로 저장 — 미리보기 · 수량 · 횡단면도가 바뀜" };
        xapply.Click += (_, _) => { if (ApplyStd(_xstd)) Send("DHPIPEMARKS"); };
        Add(4, Card("터파기 · 횡단 설정", b4x, xapply));

        var prev = new Button { Content = "◀", Width = 30, Height = 26, Padding = new Thickness(0), ToolTip = "앞 측점" };
        var next = new Button { Content = "▶", Width = 30, Height = 26, Padding = new Thickness(0), ToolTip = "뒤 측점" };
        prev.Click += (_, _) => _slider.Value = Math.Max(0, _slider.Value - 1);
        next.Click += (_, _) => _slider.Value = Math.Min(_slider.Maximum, _slider.Value + 1);
        _slider.ValueChanged += (_, _) => ShowSection();
        var nav = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        DockPanel.SetDock(prev, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        nav.Children.Add(prev);
        nav.Children.Add(next);
        nav.Children.Add(_slider);
        var body4 = new StackPanel();
        body4.Children.Add(new Border { BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _canvas, Margin = new Thickness(0, 2, 0, 2) });
        body4.Children.Add(nav);
        body4.Children.Add(_secInfo);
        body4.Children.Add(_secQty);
        _secWarn.Foreground = DhBrand.Warn;
        body4.Children.Add(_secWarn);
        Add(4, Card("단면 미리보기", body4));

        var b5 = new StackPanel();
        b5.Children.Add(_draw);
        b5.Children.Add(Row(Lab("축척 1:"), _sc));
        b5.Children.Add(Btns(
            A("횡단면도 그리기", "DHPIPEXSEC", "측점마다 단면 + 토적표 · A1 장 나눔 — 놓을 자리는 평면에서 찍기", () => D(("sc", _sc.Text)), "자리 찍기", primary: true)));
        var tableBtn = new Button { Content = "토적표 만들기", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 4, 0, 6), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "횡단면도 옆 토적표의 모양(열 · 줄 · 용어 · 값 항목)을 잡는 창" };
        tableBtn.Click += (_, _) => EditTable();
        b5.Children.Add(tableBtn);
        b5.Children.Add(_tableText);
        b5.Children.Add(_qty);
        Add(4, Card("횡단면도 · 수량", b5));

        // ══ 5 수량 · 3D ══
        Add(5, Card("수량 · 3D", new StackPanel(),
            A("토적표 엑셀", "DHPIPEQTY", "토적표 · 집계 · 공법 구간 · 관 · 부속 · 지장물", null, null, primary: true),
            A("3D 모형", "DHPIPE3D", "터파기 · 관 · 수직구")));

        // ══ 6 도면화 · 7 기준값 ══
        Add(6, SheetCard());
        Add(7, StdCard());

        var foot = new DockPanel { Margin = new Thickness(2, 2, 2, 8) };
        var re = new Button { Content = "새로 고침", Height = 26, Padding = new Thickness(10, 0, 10, 0), ToolTip = "도면에서 다시 읽기" };
        re.Click += (_, _) => Refresh(true);
        DockPanel.SetDock(re, Dock.Right);
        foot.Children.Add(re);
        foot.Children.Add(new TextBlock { Text = PipeSettings.ProductName + " " + PipeSettings.Version, Foreground = DhBrand.Sub, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(foot);

        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = stack, Background = DhBrand.Wall };
        try { DhBrand.Apply(this); } catch { }
        // 큰 동작 단추 모양은 창 모양표를 입힌 뒤에(모양표가 기본 단추 모양을 덮지 않게)
        foreach (var pb in _primary) try { if (DhBrand.Skin is { } sk) pb.Style = (Style)sk["DhAction"]; } catch { }
        MinWidth = 300;
        ShowStage();
    }

    /// <summary>마우스를 올리면 그 장면 · 나가면 끝 그림에서 멈춤. only 를 주면 그 안에 있을 때만.</summary>
    private void HookDemo(FrameworkElement fe, string key, FrameworkElement? only = null)
    {
        (only ?? fe).MouseEnter += (_, _) => _demo.Play(key);
        (only ?? fe).MouseLeave += (_, _) => _demo.Idle();
    }

    /// <summary>지장물 SHP 파일을 고른다 — 칸 이름을 읽어 «관경 칸 · 깊이 칸» 목록에 넣는다(흔한 이름이면 미리 고른다).</summary>
    private void PickShp()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "SHP (*.shp)|*.shp", Title = "지하시설물 SHP 고르기" };
            if (dlg.ShowDialog() != true) return;
            SetShp(dlg.FileName, DH.Pipe.Core.Export.ShapeFile.ReadFields(dlg.FileName));
        }
        catch (System.Exception ex) { _shpName.Text = "원인: " + ex.Message; PipeLog.Line("[SHP] 고르기 실패 — " + ex.Message); }
    }

    /// <summary>고른 SHP 를 창에 올린다(화면 밖 그리기 도구도 쓴다).</summary>
    internal void SetShp(string path, IReadOnlyList<string> fields)
    {
        _shpPath = path;
        _shpName.Text = System.IO.Path.GetFileName(path) + $" · 칸 {fields.Count}개";
        foreach (var (combo, hints) in new[] { (_shpDia, new[] { "관경", "구경", "DIA", "DIP", "PIP_DIP", "SIZE" }), (_shpDep, new[] { "심도", "깊이", "토피", "DEP", "PIP_DEP", "DEPTH" }) })
        {
            combo.Items.Clear();
            combo.Items.Add("(없음 — 위 제원)");
            foreach (string f in fields) combo.Items.Add(f);
            int hit = 0;
            for (int i = 0; i < fields.Count && hit == 0; i++)
                if (hints.Any(h => fields[i].Contains(h, StringComparison.OrdinalIgnoreCase))) hit = i + 1;
            combo.SelectedIndex = hit;
        }
        _shpGo.IsEnabled = true;
    }

    /// <summary>고른 단계의 카드만 보인다.</summary>
    private void ShowStage()
    {
        int st = _fixed >= 0 ? _fixed : _go >= 0 ? _go : PipeStage.Shown[Math.Clamp(_stage.SelectedIndex, 0, PipeStage.Shown.Length - 1)];
        foreach (var (stage, card) in _cards) card.Visibility = stage == st ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 굽은 점 한 줄(JACK 1130 «목록 + 미리보기 · 점마다 묻기») — 글(⚠ 는 빨강) + 곡관 손으로 고르기 + ⚠ 줄에는 [옮기기] · [나누기].
    /// 단추에 마우스를 올리면 고친 뒤의 노선을 도면에 미리 보인다(누르기 전에는 아무것도 안 바뀐다).
    /// </summary>
    private double _selBendSta = double.NaN;
    private bool _selBendVertical;
    private readonly TextBlock _pBendState = new() { FontSize = 11, Margin = new Thickness(0, 2, 0, 4), TextWrapping = TextWrapping.Wrap };

    private UIElement ProfBendView(ProfBendRow row)
    {
        bool sel = !double.IsNaN(_selBendSta) && Math.Abs(_selBendSta - row.Sta) < 0.5 && _selBendVertical == row.Vertical;
        // ★[JACK 1202 «목록을 단순한 글 말고 긴 상자 안에 넣어 단추처럼 · 화살표는 기호 말고 그림으로»]
        //   한 줄 = 둥근 상자: 상태 점 · 측점(굵게) · 수평/수직 이름표 · 각 · 그린 화살표 · 제원(굵게)
        var color = row.Ok ? Brushes.SeaGreen : Brushes.DarkOrange;
        string[] halves = row.Text.Split('→');
        string leftText = halves[0].Trim(), spec = halves.Length > 1 ? halves[1].Trim() : "";
        string[] toks = leftText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string sta = toks.Length > 0 ? toks[0] : "", rest = string.Join(" ", toks.Skip(1));
        string kindName = row.Vertical ? "수직" : "수평";
        string angle = rest.Replace("수직곡관", "").Replace("수평곡관", "").Trim();
        var kindBrush = row.Vertical ? new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0x57)) : new SolidColorBrush(Color.FromRgb(0x00, 0x7C, 0x8C));
        var g = new Grid();
        foreach (var w in new[] { new GridLength(16), new GridLength(84), GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        void Put(UIElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); }
        Put(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = color, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }, 0);
        Put(new TextBlock { Text = sta, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, 1);
        Put(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, kindBrush.Color.R, kindBrush.Color.G, kindBrush.Color.B)), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = kindName, Foreground = kindBrush, FontSize = 11, FontWeight = FontWeights.SemiBold },
        }, 2);
        Put(new TextBlock { Text = angle, Foreground = row.Ok ? DhBrand.Ink : Brushes.DarkOrange, FontSize = 12, MinWidth = 38, VerticalAlignment = VerticalAlignment.Center }, 3);
        if (spec.Length > 0)
        {
            // 화살표 = 그린 것(둥근 끝의 선 + 화살촉)
            Put(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,5 L 20,5 M 14.5,0.8 L 20,5 L 14.5,9.2"), Stroke = DhBrand.Sub, StrokeThickness = 1.5, Width = 22, Height = 10, Margin = new Thickness(6, 0, 8, 0),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
            }, 4);
            Put(new TextBlock { Text = spec, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }, 5);
        }
        var idle = new SolidColorBrush(Color.FromRgb(0xFB, 0xFC, 0xFC));
        var hover = new SolidColorBrush(Color.FromRgb(0xEE, 0xF6, 0xF7));
        var picked = new SolidColorBrush(Color.FromRgb(0xDD, 0xEF, 0xF2));
        var box = new Border
        {
            Child = g, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(7), Cursor = System.Windows.Input.Cursors.Hand,
            Background = sel ? picked : idle, BorderBrush = sel ? kindBrush : DhBrand.Line, BorderThickness = new Thickness(sel ? 1.5 : 1),
            ToolTip = (row.Ok ? "정상 — " : "조정 필요 — ") + row.Note + (row.Vertical ? " · 누르면 종단도의 그 자리로" : " · 누르면 평면의 그 굽은 점으로") + "(주황 고리로 표시)",
        };
        box.MouseEnter += (_, _) => { if (!sel) box.Background = hover; };
        box.MouseLeave += (_, _) => { if (!sel) box.Background = idle; };
        box.MouseLeftButtonUp += (_, _) =>
        {
            _selBendSta = row.Sta; _selBendVertical = row.Vertical;
            // 누른 그 자리에서 바로 다시 그린다(단추가 줄 아래에 바로 나온다) — 도면 이동은 그 뒤에
            _pBends.Children.Clear();
            foreach (var r in _bendRows) _pBends.Children.Add(ProfBendView(r));
            Send("DHPIPEBENDGO", D(("sta", row.Sta.ToString("0.###", CultureInfo.InvariantCulture)), ("v", row.Vertical ? "Y" : "N")));
        };
        if (!sel) return box;
        // 고른 줄 아래: [각 맞춤] · [단관 포함 분리](수평곡관이고 조정이 필요할 때만 눌림)
        Button Act(string text, string tip, string mode, bool enabled)
        {
            var b = new Button
            {
                Content = text, Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 0), FontSize = 12, IsEnabled = enabled,
                ToolTip = tip, Opacity = enabled ? 1 : 0.45,
            };
            ToolTipService.SetShowOnDisabled(b, true);
            b.Click += (_, _) => Send("DHPIPEBENDFIX", SelBendArgs(mode));
            return b;
        }
        bool canSplit = !row.Vertical && !row.Ok;
        var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 0, 4, 8) };
        acts.Children.Add(Act("각 맞춤", row.Ok ? "이미 정상(이음 허용각 안) — 맞출 것이 없음"
            : row.Vertical ? "이 수직곡관을 규격 각에 맞춤 — PVI 높이를 조금 옮김" : "이 수평곡관을 규격 각에 맞춤 — 굽은 점을 조금 옮김(시점 · 종점은 그대로)", "M", !row.Ok));
        acts.Children.Add(Act("단관 포함 분리", canSplit ? "이 수평곡관을 곡관 + 단관 + 곡관으로 나눔" : row.Vertical ? "수직곡관은 해당 없음(수평곡관만 나눔)" : "이미 정상 — 나눌 필요 없음", "S", canSplit));
        var wrap = new StackPanel();
        wrap.Children.Add(box);
        wrap.Children.Add(acts);
        return wrap;
    }

    private List<ProfBendRow> _bendRows = new();

    /// <summary>화면 밖 그리기 · 시험용 — 곡관 목록의 한 줄을 고른 모습으로.</summary>
    internal void PickBend(double sta, bool vertical)
    {
        _selBendSta = sta; _selBendVertical = vertical;
        _pBends.Children.Clear();
        foreach (var r in _bendRows) _pBends.Children.Add(ProfBendView(r));
    }

    private Dictionary<string, string> SelBendArgs(string mode) => double.IsNaN(_selBendSta)
        ? D(("mode", mode))
        : D(("sta", _selBendSta.ToString("0.###", CultureInfo.InvariantCulture)), ("v", _selBendVertical ? "Y" : "N"), ("mode", mode));

    private UIElement BendRowView(BendRow row)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 2, 0, 5) };
        sp.Children.Add(new TextBlock { Text = row.Text, Foreground = row.Warn ? Brushes.Firebrick : DhBrand.Ink, FontWeight = row.Warn ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 2) });
        if (!PipeStage.BendInPlan) return sp;
        var line = new WrapPanel();
        var pick = new ComboBox { Height = 24, MinWidth = 78, FontSize = 11, Margin = new Thickness(0, 0, 6, 2), ToolTip = "이 굽은 점의 곡관을 손으로 고르기 — 자동 = 프로그램이 고름 · 제작 = 제작 곡관(제작 검토 · 확정 수량 밖)" };
        var vals = new List<string> { "A" };
        pick.Items.Add("자동");
        foreach (double deg in row.Degs)
        {
            pick.Items.Add(deg switch { 90 => "90°", 45 => "45°", 22.5 => "22½°", 11.25 => "11¼°", 5.625 => "5⅝°", _ => deg.ToString("0.##", CultureInfo.InvariantCulture) + "°" });
            vals.Add(deg.ToString("0.###", CultureInfo.InvariantCulture));
        }
        pick.Items.Add("제작");
        vals.Add("F");
        int sel = 0;
        if (row.Choice == "fab") sel = vals.Count - 1;
        else if (row.Choice.Length > 0 && double.TryParse(row.Choice, NumberStyles.Float, CultureInfo.InvariantCulture, out double cd))
            for (int k = 1; k < vals.Count - 1; k++) if (Math.Abs(double.Parse(vals[k], CultureInfo.InvariantCulture) - cd) < 1e-6) sel = k;
        pick.SelectedIndex = sel;
        pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) Send("DHPIPEBEND", D(("key", row.Key), ("pick", vals[pick.SelectedIndex]))); };
        line.Children.Add(pick);
        if (row.Warn && (row.MoveXy != null || row.SplitXy != null || row.MoveWhy.Length > 0 || row.SplitWhy.Length > 0))
        {
            Button Fix(string text, string tip, double[]? xy, string op)
            {
                var b = new Button { Content = text, Height = 24, FontSize = 11, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 6, 2), IsEnabled = xy != null, ToolTip = tip };
                ToolTipService.SetShowOnDisabled(b, true);
                b.MouseEnter += (_, _) => PipePreview.Show(xy);
                b.MouseLeave += (_, _) => PipePreview.Clear();
                b.Click += (_, _) => { PipePreview.Clear(); Send("DHPIPEVTX", D(("op", op), ("v", row.Vertex.ToString(CultureInfo.InvariantCulture)))); };
                return b;
            }
            line.Children.Add(Fix(row.MoveXy != null ? "옮기기 " + row.MoveText.Split(' ')[0] + " m" : "옮기기 ✕",
                row.MoveXy != null ? "굽은 점을 " + row.MoveText + " — 올리면 도면에 미리보기 · 누르면 적용" : "못 옮김 — " + row.MoveWhy, row.MoveXy, "F"));
            line.Children.Add(Fix(row.SplitXy != null ? "나누기 " + row.SplitText : "나누기 ✕",
                row.SplitXy != null ? row.SplitText + " 로 나눔(굽은 점 자리에 곡관 둘) — 올리면 도면에 미리보기 · 누르면 적용" : "못 나눔 — " + row.SplitWhy, row.SplitXy, "S"));
        }
        sp.Children.Add(line);
        return sp;
    }

    /// <summary>그 이름의 단추를 누른다(리본이 부른다).</summary>
    internal void Fire(string name)
    {
        if (_byName.TryGetValue(name, out var b) && b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        else PipeLog.Line("[창] 단추 없음 — " + name);
    }

    /// <summary>단계를 옮긴다(화면 밖 그리기 · 시험용).</summary>
    internal void GoStage(int stage) { _go = Math.Clamp(stage, 0, PipeStage.Names.Length - 1); ShowStage(); }
    private int _go = -1;

    /// <summary>도움말 장면을 그 시각으로(화면 밖 그리기 · 시험용).</summary>
    internal void DemoAt(string key, double t) => _demo.DrawAt(key, t);

    // ---------------------------------------------------------------- 만들기 도우미
    private static void Send(string command, Dictionary<string, string>? args = null)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        // 창에서 보낸 명령은 명령줄에서 묻지 않는다 — 칸의 값(없으면 기본값)을 쓴다
        PipeArgs.Set(args ?? new Dictionary<string, string>());
        // ESC 두 번(돌던 명령 끊기) + 명령. "\x03" 은 뒤 글자를 16진으로 먹으므로 \u0003 으로 쓴다.
        doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
    }

    /// <summary>명령 → 리본과 같은 그림 이름.</summary>
    private static readonly Dictionary<string, string> IconOf = new()
    {
        ["DHPIPEDRAW"] = "route", ["DHPIPEOBSTSHP"] = "obstsel", ["DHPIPEOBSTDRAW"] = "obstsel", ["DHPIPEAPPT"] = "guide", ["DHPIPESTA"] = "check", ["DHPIPEMARKS"] = "check", ["DHPIPEVTX"] = "pick", ["DHPIPETEE"] = "obstsel", ["DHPIPESURF"] = "surf", ["DHPIPEGRADING"] = "ground", ["DHPIPEROUTE"] = "route", ["DHPIPERUN"] = "pipe", ["DHPIPEZONE"] = "zone",
        ["DHPIPEPICK"] = "pick", ["DHPIPEPROFILE"] = "profile", ["DHPIPEOBST"] = "obst", ["DHPIPEOBSTSEL"] = "obstsel", ["DHPIPEOBSTDEL"] = "del",
        ["DHPIPEGUIDE"] = "guide", ["DHPIPECHECK"] = "check", ["DHPIPEPROFSHEET"] = "profsheet", ["DHPIPEMETHOD"] = "method",
        ["DHPIPEMETHODDEL"] = "del", ["DHPIPESTRATA"] = "strata", ["DHPIPEBORE"] = "strata", ["DHPIPEXSEC"] = "xsec", ["DHPIPEQTY"] = "xlsx", ["DHPIPE3D"] = "cube",
    };

    private static Dictionary<string, string> D(params (string Key, string Value)[] kv)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in kv) d[k] = v ?? "";
        return d;
    }

    private static TextBlock Lab(string t) => new() { Text = t, Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 6) };

    private static TextBlock Head(string t) => new() { Text = t, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 6, 0, 4) };

    private static TextBox Txt(string text, double width) => new()
    {
        Text = text, Width = width, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6),
    };

    private static ComboBox Pick(double width, params string[] items)
    {
        var c = new ComboBox { MinWidth = width, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
        foreach (string i in items) c.Items.Add(i);
        if (items.Length > 0) c.SelectedIndex = 0;
        return c;
    }

    /// <summary>관경 — 흔한 호칭경을 고르거나 직접 넣는다.</summary>
    private static ComboBox DnPick(string start = "300")
    {
        var c = new ComboBox { IsEditable = true, Width = 66, Height = 26, Margin = new Thickness(0, 0, 4, 6) };
        foreach (int d in new[] { 80, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1100, 1200, 1350, 1500 }) c.Items.Add(d.ToString(CultureInfo.InvariantCulture));
        c.Text = start;
        c.Loaded += (_, _) => { if (string.IsNullOrEmpty(c.Text)) c.Text = start; };
        return c;
    }

    private static WrapPanel Row(params UIElement[] items)
    {
        var w = new WrapPanel();
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private static StackPanel Btns(params Button[] buttons)
    {
        var w = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var b in buttons) w.Children.Add(b);
        return w;
    }

    private static ScrollViewer Scroll(StackPanel list, double maxHeight) => new()
    {
        Content = list, MaxHeight = maxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 2),
    };

    /// <summary>
    /// 칸의 값을 명령에 넘기는 단추 — 한 줄을 다 채운다(왼쪽 그림 + 이름 · 오른쪽에 «⌖ 다음에 도면에서 할 일» 또는 ›).
    /// primary = 그 카드의 주된 일(부지정지의 큰 동작 단추 모양) · send = false 면 누름을 부르는 쪽이 따로 잇는다.
    /// </summary>
    private Button A(string text, string command, string tip, Func<Dictionary<string, string>>? args = null, string? pick = null, bool primary = false, bool send = true, string? demo = null)
    {
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        if (IconOf.TryGetValue(command, out string? icon))
            try { left.Children.Add(new Image { Source = PipeIcons.Glyph(icon, 18), Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }); } catch { }
        if (command == "DHPIPEPROFILE") { _profText.FontSize = 13; _profText.FontWeight = FontWeights.SemiBold; left.Children.Add(_profText); }
        else left.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
        var right = new TextBlock
        {
            Text = pick != null ? "⌖ " + pick : "›", FontSize = pick != null ? 11 : 18, Opacity = pick != null ? 0.7 : 0.45,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, pick != null ? 0 : -2, 0, 0),
        };
        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(right);
        body.Children.Add(left);
        var b = new Button
        {
            Content = body, MinHeight = 36, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(primary ? 14 : 10, 5, 10, 5),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
        };
        // 단추 모양표가 알맹이를 가운데 두므로 알맹이 폭을 단추 폭에 맞춘다(부지정지 Big 단추와 같은 길)
        b.SizeChanged += (_, _) => { try { body.Width = Math.Max(0, b.ActualWidth - b.Padding.Left - b.Padding.Right - 4); } catch { } };
        if (!string.IsNullOrEmpty(tip)) b.ToolTip = tip + $" ({command})";
        if (primary) _primary.Add(b);
        if (demo != null) HookDemo(b, demo);
        _byName[text] = b;
        if (send) b.Click += (_, _) => Send(command, args?.Invoke());
        return b;
    }

    /// <summary>목록 한 줄 + 오른쪽 ✕(그 줄 지우기).</summary>
    private static DockPanel DelRow(string text, string command, Dictionary<string, string> args, string tip)
    {
        var x = new Button { Content = "✕", Width = 24, Height = 22, Padding = new Thickness(0), ToolTip = tip };
        x.Click += (_, _) => Send(command, args);
        var d = new DockPanel { Margin = new Thickness(0, 1, 2, 1) };
        DockPanel.SetDock(x, Dock.Right);
        d.Children.Add(x);
        d.Children.Add(new TextBlock { Text = text, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return d;
    }

    /// <summary>«모두 지우기» — 한 번 더 눌러야 간다.</summary>
    private static Button ClearAll(string command, Dictionary<string, string> args)
    {
        var b = new Button { Content = "모두 지우기", Height = 22, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 2, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
        DateTime at = DateTime.MinValue;
        b.Click += (_, _) =>
        {
            if ((DateTime.UtcNow - at).TotalSeconds > 5) { at = DateTime.UtcNow; b.Content = "모두 지움 — 한 번 더"; return; }
            Send(command, args);
        };
        return b;
    }

    /// <summary>지장물 크기 칸 — 구조물이면 폭 × 높이 · 아니면 관경.</summary>
    private void ObstShape()
    {
        if (_oRound.Children.Count == 0)
        {
            _oRound.Children.Add(Lab("관경")); _oRound.Children.Add(_oDia); _oRound.Children.Add(Lab("mm"));
            _oBox.Children.Add(Lab("폭")); _oBox.Children.Add(_oW); _oBox.Children.Add(Lab("높이")); _oBox.Children.Add(_oH); _oBox.Children.Add(Lab("m"));
        }
        bool box = _oKind.SelectedIndex == 6;
        _oRound.Visibility = box ? Visibility.Collapsed : Visibility.Visible;
        _oBox.Visibility = box ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button B(string text, string command, string tip) => A(text, command, tip);

    /// <summary>카드 — 흰 바탕 둥근 모서리 · 제목 앞에 강조색 막대(부지정지 지층 창과 같은 꼴). 단추는 한 줄에 하나씩.</summary>
    private static Border Card(string title, UIElement body, params Button[] buttons)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new Border { Background = DhBrand.Brand, Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 7, 1) });
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center });
        var sp = new StackPanel();
        sp.Children.Add(head);
        sp.Children.Add(body);
        if (buttons.Length > 0) sp.Children.Add(Btns(buttons));
        return new Border
        {
            Background = DhBrand.Card, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 10, 5), Margin = new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    private static readonly (string Key, string Label, string Tip)[] SheetFields =
    {
        ("Project", "공사명", "표제란의 공사명"), ("Prefix", "도면명 앞말", "비우면 노선 이름 — 뒤에 «평면 및 종단면도» · «횡단면도»"),
        ("NoPrefix", "도면번호 앞말", "예: C-"), ("NoStart", "시작 번호", "평면 및 종단 → 횡단 차례로 이어 매김"),
        ("Date", "날짜", "비우면 오늘"),
    };

    /// <summary>⑦ 도면화 — 배치탭에 도곽 · 뷰포트 · 표제란까지(부지정지 도면화와 같은 방식).</summary>
    private Border SheetCard()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (key, label, tip) in SheetFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, ToolTip = tip };
            tb.TextChanged += (_, _) => { if (!_filling) _sheetDirty = true; };
            _sh[key] = tb;
            cell.Children.Add(tb);
            grid.Children.Add(cell);
        }
        var body = new StackPanel();
        body.Children.Add(_sheet);
        body.Children.Add(grid);
        // 도곽: 이 PC 에 저장한 도곽 · 기본 K-water · 단순 도곽(부지정지와 같은 보관함)
        var fr = new DockPanel { Margin = new Thickness(0, 0, 6, 4) };
        var pick = new Button { Content = "도곽 파일…", Height = 26, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(6, 0, 0, 0), ToolTip = "도곽 DWG 를 골라 이 PC 에 저장(DHPIPEFRAME)" };
        pick.Click += (_, _) => Send("DHPIPEFRAME");
        DockPanel.SetDock(pick, Dock.Right);
        fr.Children.Add(pick);
        var fl = new TextBlock { Text = "도곽", Foreground = DhBrand.Sub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(fl, Dock.Left);
        fr.Children.Add(fl);
        _frame.SelectionChanged += (_, _) =>
        {
            if (_filling || _frame.SelectedIndex < 0 || _frame.SelectedIndex >= _frames.Count) return;
            try
            {
                var (ok, msg) = FrameLibrary.Select(_frames[_frame.SelectedIndex].Id);
                if (!ok) PipeCommands_Say("도곽 못 고름 — " + msg);
            }
            catch (System.Exception ex) { PipeLog.Line("[도곽] 고르기 실패 — " + ex.Message); }
        };
        fr.Children.Add(_frame);
        body.Children.Add(fr);
        var checks = new WrapPanel();
        foreach (var cb in new[] { _shPP, _shXsec })
        {
            cb.Click += (_, _) => _sheetDirty = true;
            checks.Children.Add(cb);
        }
        body.Children.Add(checks);
        var make = new Button { Content = "작성하기", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "배치탭에 도면 만들기(DHPIPESHEET) — 평면 및 종단면도는 종단 장을 다시 그려 맞춤 · 횡단면도는 [횡단도] 먼저" };
        make.Click += (_, _) => { if (SaveSheet()) Send("DHPIPESHEET"); };
        _byName["작성하기"] = make;
        var del = new Button { Content = "지우기", Height = 28, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "이 노선의 도면화 탭 지우기(DHPIPESHEETDEL)" };
        del.Click += (_, _) => Send("DHPIPESHEETDEL");
        return Card("도면화 — 배치탭", body, make, del);
    }

    /// <summary>도면화 칸의 값을 모은다.</summary>
    internal SheetInput ReadSheet()
    {
        string T(string k) => _sh[k].Text.Trim();
        int.TryParse(T("NoStart"), out int no);
        return new SheetInput
        {
            Project = T("Project"), Prefix = T("Prefix"), NoPrefix = _sh["NoPrefix"].Text, NoStart = Math.Max(0, no), Date = T("Date"),
            PlanProf = _shPP.IsChecked == true, Xsec = _shXsec.IsChecked == true,
        };
    }

    /// <summary>도면화 칸의 값을 도면에 저장한다([작성하기] 직전). 못 쓰면 false.</summary>
    private bool SaveSheet()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return false; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return false; }
        try
        {
            using (doc.LockDocument()) ReadSheet().Save(doc.Database);
            _sheetDirty = false;
            return true;
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 [작성하기]");
            PipeLog.Line("[도면화] 값 못 씀 — " + ex.Message);
            return false;
        }
    }

    private void FillSheet(PanelData d)
    {
        _sheet.Text = d.SheetText;
        string who = _routeData?.AlignHandle ?? "";
        _filling = true;
        try
        {
            // 도곽 목록은 늘 다시(다른 창 · 명령에서 바뀔 수 있다)
            _frames = d.Frames;
            _frame.Items.Clear();
            foreach (var (_, label) in _frames) _frame.Items.Add(label);
            _frame.SelectedIndex = _frames.FindIndex(f => f.Id == d.FrameCurrent);
            if (_sheetDirty && who == _sheetFor) return;      // 적어 놓고 아직 안 쓴 값은 덮지 않는다
            _sheetFor = who;
            var v = d.Sheet;
            _sh["Project"].Text = v.Project;
            _sh["Prefix"].Text = v.Prefix;
            _sh["NoPrefix"].Text = v.NoPrefix;
            _sh["NoStart"].Text = v.NoStart.ToString(CultureInfo.InvariantCulture);
            _sh["Date"].Text = v.Date;
            _shPP.IsChecked = v.PlanProf;
            _shXsec.IsChecked = v.Xsec;
        }
        finally { _filling = false; }
        _sheetDirty = false;
    }

    private static readonly (string Key, string Label)[] StdFields =
    {
        ("StationInterval", "측점 간격(m)"),
    };

    private Border StdCard()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (key, label) in StdFields)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 6, 6) };
            cell.Children.Add(new TextBlock { Text = label, Foreground = DhBrand.Sub, FontSize = 11 });
            var tb = new TextBox { Height = 26, TextAlignment = TextAlignment.Right };
            tb.TextChanged += (_, _) => { if (!_filling) _stdDirty = true; };
            _std[key] = tb;
            cell.Children.Add(tb);
            grid.Children.Add(cell);
        }
        var body = new StackPanel();
        body.Children.Add(grid);
        var checks = new WrapPanel();
        checks.Children.Add(_odDn);
        checks.Children.Add(_dist);
        foreach (var cb in new[] { _odDn, _dist }) cb.Click += (_, _) => _stdDirty = true;
        body.Children.Add(checks);
        var apply = new Button { Content = "적용", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "기준값을 이 노선에 저장" };
        apply.Click += (_, _) => ApplyStd(_std);
        return Card("기준값", body, apply);
    }

    private readonly TextBlock _tableText = Status(), _trenchText = Status();

    /// <summary>터파기 설정 창을 띄우고, [확인]이면 기본값 · 유형을 이 노선에 저장한다.</summary>
    private void EditTrench()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return; }
        try
        {
            var now = PipeStore.Load(doc.Database, _routeData.AlignHandle);
            if (now == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
            int i = (int)Math.Round(_slider.Value);
            var sample = i >= 0 && i < _secs.Count ? _secs[i] : null;
            double od = sample == null ? 0 : TableItems.Number(sample, TableItems.Od), cover = sample == null ? 0 : sample.L(Q.Cover);
            var w = TrenchTypeWindow.ShowIt(now.Std, now.TrenchTypes, now.DefaultTrenchType, od, cover);
            if (!w.Ok) return;
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
                foreach (var m in route.Methods) if (m.TrenchType.Length > 0 && w.Renamed.TryGetValue(m.TrenchType, out string? nn)) m.TrenchType = nn;
                route.TrenchTypes = w.Types;
                route.DefaultTrenchType = w.DefaultName;
                route.ApplyTrenchTypes();
                PipeStore.Save(doc.Database, route);
            }
            PipeLog.Line($"[터파기 횡단 작성기] 저장 — 횡단 {w.Types.Count}개");
            Send("DHPIPEMARKS");
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[터파기 설정] 실패 — " + ex.Message);
        }
    }

    /// <summary>토적표 만들기 창을 띄우고, [확인]이면 이 노선에 저장한다.</summary>
    private void EditTable()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return; }
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return; }
        try
        {
            var now = PipeStore.Load(doc.Database, _routeData.AlignHandle);
            if (now == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
            int i = (int)Math.Round(_slider.Value);
            var sample = i >= 0 && i < _secs.Count ? _secs[i] : _secs.FirstOrDefault(s => s.Ok);
            var w = XsecTableWindow.ShowIt(now.XsecTable, sample, _keys, now.Std.DepthLimit, now.Std.XsecScale);
            if (!w.Ok) return;
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
                route.XsecTable = w.Result;
                PipeStore.Save(doc.Database, route);
            }
            _routeData.XsecTable = w.Result;
            _tableText.Text = (w.Result == null ? "토적표: 저절로" : $"토적표: {w.Result.Rows.Count}줄 {w.Result.Cols}열") + " → [횡단면도 그리기]를 다시";
            PipeLog.Line("[토적표] 모양 저장 — " + (w.Result == null ? "저절로" : $"{w.Result.Rows.Count}줄 {w.Result.Cols}열"));
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[토적표] 실패 — " + ex.Message);
        }
    }

    private static double Get(Standards s, string key) => key switch
    {
        "SmoothBand" => s.SmoothBand, "CoverSmall" => s.CoverSmall, "CoverLarge" => s.CoverLarge, "Bedding" => s.Bedding,
        "ZoneTop" => s.ZoneTop, "Clearance" => s.Clearance, "SlopeSoil" => s.SlopeSoil, "SlopeWr" => s.SlopeWr,
        "SlopeRock" => s.SlopeRock, "FeatureNear" => s.FeatureNear, "XsecViewLeft" => s.XsecViewLeft, "XsecViewRight" => s.XsecViewRight, "DepthLimit" => s.DepthLimit, "StationInterval" => s.StationInterval, "PaveCutExtra" => s.PaveCutExtra,
        "ProfileHScale" => s.ProfileHScale, "JointAdjustDeg" => s.JointAdjustDeg,
        "AbsorbDegDcip" => s.AbsorbDegDcip, "AbsorbDegSp" => s.AbsorbDegSp, "SnapTol" => s.SnapTol, "BendGap" => s.BendGap,
        _ => 0,
    };

    private static void Put(Standards s, string key, double v)
    {
        switch (key)
        {
            case "SmoothBand": s.SmoothBand = Math.Clamp(v, 0.05, 10); break;
            case "CoverSmall": s.CoverSmall = Math.Clamp(v, 0, 20); break;
            case "CoverLarge": s.CoverLarge = Math.Clamp(v, 0, 20); break;
            case "Bedding": s.Bedding = Math.Clamp(v, 0, 2); break;
            case "ZoneTop": s.ZoneTop = Math.Clamp(v, 0, 2); break;
            case "Clearance": s.Clearance = Math.Clamp(v, 0, 5); break;
            case "SlopeSoil": s.SlopeSoil = Math.Clamp(v, 0, 5); break;
            case "SlopeWr": s.SlopeWr = Math.Clamp(v, 0, 5); break;
            case "SlopeRock": s.SlopeRock = Math.Clamp(v, 0, 5); break;
            case "DepthLimit": s.DepthLimit = Math.Clamp(v, 0, 50); break;
            case "FeatureNear": s.FeatureNear = Math.Clamp(v, 0, 10); break;
            case "XsecViewLeft": s.XsecViewLeft = Math.Clamp(v, 0, 100); break;
            case "XsecViewRight": s.XsecViewRight = Math.Clamp(v, 0, 100); break;
            case "StationInterval": s.StationInterval = Math.Clamp(v, 1, 200); break;
            case "PaveCutExtra": s.PaveCutExtra = Math.Clamp(v, 0, 2); break;
            case "ProfileHScale": s.ProfileHScale = Math.Clamp(v, 50, 20000); break;
            case "JointAdjustDeg": s.JointAdjustDeg = Math.Clamp(v, 0, 11.25); break;
            case "AbsorbDegDcip": s.AbsorbDegDcip = Math.Clamp(v, 0, 5.625); break;
            case "AbsorbDegSp": s.AbsorbDegSp = Math.Clamp(v, 0, 5.625); break;
            case "SnapTol": s.SnapTol = Math.Clamp(v, 0, 1000); break;
            case "BendGap": s.BendGap = Math.Clamp(v, 0.1, 50); break;
        }
    }

    /// <summary>칸의 값을 이 노선의 기준값에 저장한다(boxes = 기준값 칸 또는 평면 창의 매개변수 칸). 저장했으면 true.</summary>
    /// <summary>«포장을 안 그린 곳»의 지표를 이 노선에 저장하고 단면 · 평면 표시를 다시 그린다.</summary>
    private void SaveBaseSurface()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null || doc.Database.UnmanagedObject != _dataDb) return;
        try
        {
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) return;
                route.Std.DefaultSurface = (SurfaceKind)Math.Clamp(_fBase.SelectedIndex, 0, 3);
                PipeStore.Save(doc.Database, route);
            }
            Send("DHPIPEMARKS");
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 다시");
            PipeLog.Line("[현황] 기본 지표 못 씀 — " + ex.Message);
        }
    }

    private bool ApplyStd(Dictionary<string, TextBox> boxes)
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return false; }
        // 창의 자료가 다른 도면 것이면 쓰지 않는다(도면을 바꾼 뒤 새로 고침이 안 됐을 때 — 검토 보통)
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return false; }
        try
        {
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return false; }
                foreach (var (key, tb) in boxes)
                {
                    string t = tb.Text.Trim().Replace(',', '.');
                    if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) Put(route.Std, key, v);
                }
                if (ReferenceEquals(boxes, _par) && PipeStage.BendInPlan)
                {
                    route.Std.Joint = _joint.SelectedIndex == 1 ? JointKind.Tyton : JointKind.KpMechanical;
                    route.Std.Allow90InSplit = _allow90.IsChecked == true;
                }
                if (ReferenceEquals(boxes, _std))
                {
                    route.Std.OdEqualsDn = _odDn.IsChecked == true;
                    route.Std.Use = _dist.IsChecked == true ? PipeUse.Distribution : PipeUse.Transmission;
                }
                PipeStore.Save(doc.Database, route);
            }
            PipeLog.Line("[기준값] 적용");
            _stdDirty = false;
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 [적용]");
            PipeLog.Line("[기준값] 못 씀 — " + ex.Message);
            return false;
        }
        Refresh(true);
        return true;
    }

    private static void PipeCommands_Say(string text) => Commands.PipeCommands.Say(text);

    // ---------------------------------------------------------------- 다시 읽기
    /// <summary>도면에서 읽어(Gather) 화면에 채운다(Fill). 명령이 도는 중이면 잠글 수 없어 다음 기회로 미룬다.</summary>
    internal void Refresh(bool manual = false)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            PanelData d;
            if (doc == null) { d = new PanelData { RouteText = "도면 없음" }; _dataDb = IntPtr.Zero; }
            else
            {
                // 전체 계산이 오래 걸리는 도면이면 저절로 하는 새로 고침은 가볍게(검토 보통 — 명령마다 화면이 멈추지 않게).
                // 가벼운 새로 고침 = 도면(지표면 · 선형 · 구역)을 읽지 않고 저장된 노선 값만 다시 보인다. 노선이나 도면이 바뀌면 전체로.
                IntPtr now = doc.Database.UnmanagedObject;
                bool sameDb = now == _dataDb;
                bool full = manual || !_light || !sameDb;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (doc.LockDocument()) d = Gather(doc, full, _routeData?.AlignHandle);
                if (!d.Light)
                {
                    // 그 도면의 첫 새로 고침에는 원지반을 처음 읽는 시간이 들어 있다 → 빠르기 판단에서 뺀다(중간 크기 도면이 가벼운 쪽에 머물지 않게)
                    bool slow = sameDb && sw.ElapsedMilliseconds > SlowMs;
                    if (slow != _light) PipeLog.Line($"[창] 새로 고침 {sw.ElapsedMilliseconds} ms → 저절로 하는 새로 고침 {(slow ? "가볍게" : "전체로")}");
                    _light = slow;
                }
                _dataDb = now;
            }
            Fill(d);
        }
        catch (System.Exception ex)
        {
            PipeLog.Line("[창] 새로 고침 못 함 — " + ex.Message);
        }
        finally { _busy = false; }
    }

    /// <summary>도면에서 창에 보일 것을 읽는다(Civil 을 만지는 곳은 여기뿐).</summary>
    private static PanelData Gather(Document doc, bool full, string? shownRoute = null)
    {
        var d = new PanelData();
        var db = doc.Database;
        // 노선(선형)을 도면에서 지웠으면 남은 평면 표시(측점 · 라벨)를 지운다 — 창이 다시 읽을 때마다 본다
        try { PlanOps.CleanOrphanMarks(db); } catch (System.Exception ex) { PipeLog.Line("[창] 남은 표시 정리 실패 — " + ex.Message); }
        var surfs = RouteBuilder.Surfaces(db);
        var route = PipeStore.Current(db);
        d.Route = route;
        var sid = route != null ? RouteBuilder.FindSurface(db, route, out _) : (surfs.Count == 1 ? surfs[0].Id : default);
        string sname = surfs.FirstOrDefault(s => s.Id == sid).Name ?? "";
        d.Surfaces = surfs.Select(x => x.Name).ToList();
        d.SurfCurrent = sname;
        d.SurfText = surfs.Count == 0 ? "원지반 없음 → [원지반 만들기]" : sname != "" ? "원지반 = " + sname : $"지표면 {surfs.Count}개 → 아래에서 고르기";
        if (route == null) { d.RouteText = "노선 없음 → [노선 만들기]"; return d; }
        if (!full && route.AlignHandle == shownRoute) { d.Light = true; return d; }
        Built? b = null;
        try { b = RouteBuilder.Build(db, route, needProfile: false); }
        catch (InvalidOperationException ex) { d.RouteText = $"«{route.Name}» · {ex.Message}"; }
        if (b == null) return d;
        d.SetRoute(route, b.Ctx.Plan.Length, b.Ctx.Plan.Deflections().Count, b.Ctx.Zones.Count, b.Notes);
        d.FeatText = Ops.ExistSummary(b.Ctx);
        try
        {
            // ★[JACK 1130] 굽은 점 목록 = 판정 엔진의 결과 · ⚠ 줄에는 [옮기기] · [나누기]와 미리보기 좌표를 함께 싣는다
            var pv = PlanOps.Vertices(db, route);
            foreach (var bp in BendPlan.Evaluate(route, new PlanLine(pv)))
            {
                var st = bp.Verdict.Status;
                if (!PipeStage.BendInPlan)
                {
                    // 평면 = 번호 · 측점 · 꺾인 각만(곡관은 종단 단계에서)
                    var plain = new BendRow { Text = $"IP.{bp.Ip}  No.{StationPlan.Name(bp.Sta, route.Std.StationInterval)}  {(bp.Deg > 0 ? "좌" : "우")} {Math.Abs(bp.Deg):0.0}°", Vertex = bp.Vertex, Key = bp.Key };
                    d.BendRows.Add(plain);
                    d.Bends.Add(plain.Text);
                    continue;
                }
                bool warn = st is BendStatus.Unresolved or BendStatus.NoData;
                var row = new BendRow
                {
                    Text = $"IP.{bp.Ip}  No.{StationPlan.Name(bp.Sta, route.Std.StationInterval)}  {(bp.Deg > 0 ? "좌" : "우")} {Math.Abs(bp.Deg):0.0}°  →  {(warn ? "⚠ " : "")}{bp.Verdict.Text}",
                    Warn = warn, Vertex = bp.Vertex, Key = bp.Key, Choice = bp.Choice,
                    Degs = FittingCatalog.Bends(bp.Pipe.Material, bp.Pipe.Dn).Select(x => x.Deg).ToList(),
                };
                if (st == BendStatus.Unresolved)
                {
                    var split = bp.Verdict.Splits.FirstOrDefault(x => x.Fits);
                    if (split != null)
                    {
                        var two = BendPlan.ApplySplit(pv, bp, split);
                        row.SplitText = split.Name;
                        row.SplitXy = new[] { two[bp.Vertex - 1].X, two[bp.Vertex - 1].Y, two[bp.Vertex].X, two[bp.Vertex].Y, two[bp.Vertex + 1].X, two[bp.Vertex + 1].Y, two[bp.Vertex + 2].X, two[bp.Vertex + 2].Y };
                    }
                    else row.SplitWhy = bp.Verdict.Splits.Count > 0 ? bp.Verdict.Splits[0].Name + ": " + bp.Verdict.Splits[0].Why : "맞는 짝 없음";
                    var mv = BendFix.Move(route, pv, bp.Vertex, route.Std.SnapTol, out string mwhy);
                    if (mv != null)
                    {
                        row.MoveText = $"{mv.Shift:0.00} m → {mv.Name}";
                        row.MoveXy = new[] { pv[bp.Vertex - 1].X, pv[bp.Vertex - 1].Y, mv.To.X, mv.To.Y, pv[bp.Vertex + 1].X, pv[bp.Vertex + 1].Y };
                    }
                    else row.MoveWhy = mwhy;
                }
                d.BendRows.Add(row);
                d.Bends.Add(row.Text);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 굽은 점 판정 — " + ex.Message); }
        try
        {
            // 종단의 곡관(수평 = 평면 꺾임 · 수직 = PVI 꺾임) — 가장 가까운 규격 · 수량
            if (!b.Ctx.Profile.IsEmpty)
            {
                var pm = BendLabel.List(route, b.Ctx.Plan, b.Ctx.Profile);
                foreach (var m in pm)
                {
                    string line = $"No.{StationPlan.Name(m.Sta, route.Std.StationInterval)}  {m.Title} {m.Deg:0.0}°  →  {m.Text}";
                    d.ProfBends.Add(line);
                    var (ok, res, lim) = BendLabel.Check(route, m);
                    d.ProfBendRows.Add(new ProfBendRow { Sta = m.Sta, Vertical = m.Vertical, Text = line, Ok = ok, Note = ok ? $"남는 각 {res:0.0}°" : $"남는 각 {res:0.0}° > 이음 허용 {lim * 2:0.0}°(양쪽 {lim:0.0}°씩)" });
                }
                d.ProfBendSum = pm.Count == 0 ? "" : "수량: " + string.Join(" · ", BendLabel.Count(pm).GroupBy(x => (x.Dn, x.Deg)).Select(g => $"D{g.Key.Dn} {BendLabel.Name(g.Key.Deg)}° {g.Sum(x => x.Count)}개"));
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[창] 종단 곡관 — " + ex.Message); }
        if (b.Ctx.Bore is { HasLayers: true } bore)
            d.StrataText = $"지층 = 보링공 {bore.Holes}: {string.Join(" · ", bore.Names.Where((_, k) => bore.Has[k]))}" + (bore.HasWater ? " · 지하수위" : b.Ctx.WaterTin != null ? " · 지하수위 면" : "");
        else
        {
            // 보링공에 수위만 있으면: 층은 지층면 · 땅속 값 그대로, 수위만 보링공의 것
            d.SetStrata(route, b.Ctx.Strata.Select(x => x.Name + "=" + Q.RockName[Math.Clamp(x.Rock, 0, Q.RockCount - 1)]).ToList(), b.Ctx.Bore == null && b.Ctx.WaterTin != null);
            if (b.Ctx.Bore is { HasWater: true } wb) d.StrataText += $" · 지하수위 = 보링공 {wb.Holes}";
        }
        try
        {
            d.Sheet = SheetInput.Load(db);
            d.SheetText = PipeSheets.Status(db, route.AlignHandle);
            d.Frames = FrameLibrary.Items();
            d.FrameCurrent = FrameLibrary.CurrentItemId();
        }
        catch (System.Exception ex) { d.SheetText = "원인: " + ex.Message; }
        if (b.Ctx.Profile.IsEmpty) { d.ProfText = "종단 없음 → [처음 종단]"; return d; }
        d.HasProfile = true;
        try { d.ScaleOverMm = Ops.ScaleOverMm(route, b, b.Ctx.Profile); } catch { }
        try
        {
            var c = Ops.Compute(db, route, b);
            d.SetCalc(route, c.B.Ctx.Profile.Pvi.Count, c.Rows, c.Earth, c.Issues.Count);
            // 검사 결과를 창에(명령줄 [검사]와 같은 줄)
            string Sta(double x) => "No." + StationPlan.Name(x, route.Std.StationInterval);
            foreach (string n in c.Notes) d.Issues.Add("[알림] " + n);
            foreach (var i in c.Issues) d.Issues.Add($"[{i.Kind}] {Sta(i.StaFrom)}" + (i.StaTo - i.StaFrom > 0.01 ? $" ~ {Sta(i.StaTo)}" : "") + " " + i.Text);
            foreach (var r in c.Rows.Where(r => !r.After.Ok || !r.Before.Ok)) d.Issues.Add($"[단면] No.{r.Name} " + string.Join(" · ", r.After.Messages.Concat(r.Before.Messages).Distinct()));
        }
        catch (InvalidOperationException ex) { d.ProfText = ex.Message; }
        catch (System.Exception ex) { d.ProfText = "원인: " + ex.Message; PipeLog.Line("[창] 계산 실패 — " + ex); }
        return d;
    }

    /// <summary>읽은 것을 화면에 채운다(Civil 을 안 만짐 — 화면 밖 그리기 도구도 이 함수를 쓴다).</summary>
    internal void Fill(PanelData d)
    {
        _routeData = d.Route;
        _surf.Text = d.SurfText;
        _filling = true;
        try
        {
            _surfPick.Items.Clear();
            foreach (string nm in d.Surfaces) _surfPick.Items.Add(nm);
            _surfPick.SelectedIndex = d.Surfaces.IndexOf(d.SurfCurrent);
            _surfPick.IsEnabled = d.Surfaces.Count > 0;
        }
        finally { _filling = false; }
        // 가벼운 새로 고침: 길이 · 종단 · 단면 · 수량은 지난 계산 그대로 두고 맨 위에 한 줄로 알린다(칸마다 옛 값일 수 있으므로)
        _stale.Visibility = d.Light ? Visibility.Visible : Visibility.Collapsed;
        if (!d.Light)
        {
            _route.Text = d.RouteText;
            _featText.Text = d.FeatText;
            _prof.Text = d.ProfText;
            _prof.Foreground = d.ProfWarn ? DhBrand.Warn : DhBrand.Sub;
            _draw.Text = d.DrawText;
            _qty.Text = d.QtyText;
            _bendList.Children.Clear();
            PipePreview.Clear();
            foreach (var row in d.BendRows) _bendList.Children.Add(BendRowView(row));
            if (d.BendRows.Count == 0) _bendList.Children.Add(new TextBlock { Text = d.Route == null ? "노선 없음" : "굽은 점 없음", Foreground = DhBrand.Sub });
            _hasProfile = d.HasProfile;
            _profText.Text = d.HasProfile ? "종단 다시 만들기" : "종단 만들기";
            _pBends.Children.Clear();
            // ★[JACK 1130 «목록을 누르면 해당 위치로 · 누른 상태에서 자동 조정 · 맞추면 색이 변하며 정상으로 들어오는 것이 바로 보이게»]
            //   줄 = ● 초록(정상 — 남는 각이 이음 허용 안) / 주황(조정 필요) · 누르면 그 곡관으로 화면 이동 + 고름
            if (d.ProfBendRows.Count > 0)
            {
                _bendRows = d.ProfBendRows;
                foreach (var row in d.ProfBendRows) _pBends.Children.Add(ProfBendView(row));
                int bad = d.ProfBendRows.Count(r => !r.Ok);
                _pBendState.Text = bad == 0 ? "모두 정상(이음 허용각 안)" : $"조정 필요 {bad}곳 — 줄을 누르면 단추가 나옴";
                _pBendState.Foreground = bad == 0 ? Brushes.SeaGreen : Brushes.DarkOrange;
            }
            else foreach (string line in d.ProfBends)
                _pBends.Children.Add(new TextBlock { Text = line, Foreground = line.Contains("수직") ? Brushes.SeaGreen : DhBrand.Ink, Margin = new Thickness(0, 1, 0, 1) });
            if (d.ProfBends.Count == 0) _pBends.Children.Add(new TextBlock { Text = d.HasProfile ? "곡관 없음" : "종단 없음 → [종단 만들기]", Foreground = DhBrand.Sub });
            _pBendSum.Text = d.ProfBendSum;
            _issues.Children.Clear();
            foreach (string line in d.Issues)
                _issues.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Foreground = line.StartsWith("[알림]", StringComparison.Ordinal) ? DhBrand.Sub : DhBrand.Warn, FontSize = 11, Margin = new Thickness(0, 0, 0, 2) });
        }
        _methods.Children.Clear();
        _obstList.Children.Clear();
        _strataList.Children.Clear();
        if (d.Route != null)
        {
            var rt = d.Route;
            string Sta(double x) => "No." + StationPlan.Name(x, rt.Std.StationInterval);
            string I(int i) => i.ToString(CultureInfo.InvariantCulture);
            FillStd(rt.Std);
            // 지난번 종단의 세로 축척 결과 한 줄 — 넣은 축척이 바뀌어 그려졌으면 눈에 띄는 색으로
            {
                string sn = rt.ProfileScaleNote ?? "";
                bool changed = sn.StartsWith("세로") && sn.Contains("→");
                bool stale = d.ScaleOverMm > 0.5;
                if (stale) sn = $"라벨 · 관이 종단 자리를 {d.ScaleOverMm:0} mm 넘음 → [축척 재계산 필요]를 누를 것";
                _pScaleNote.Text = sn.Length > 0 ? (stale ? sn : "결과: " + sn) : "";
                _pScaleNote.Visibility = sn.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                _pScaleNote.Foreground = changed || stale ? new SolidColorBrush(Color.FromRgb(0xB8, 0x5C, 0x10)) : DhBrand.Sub;
                _pScaleNote.FontWeight = changed || stale ? FontWeights.SemiBold : FontWeights.Normal;
                ScaleStale(stale, d.ScaleOverMm);
            }
            if (rt.AlignHandle != _formFor)
            {
                // 칸의 처음 값 = 이 노선의 기준값(그 뒤로는 사용자가 고친 대로 둔다)
                _formFor = rt.AlignHandle;
                string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                _hs.Text = F(rt.Std.ProfileHScale); _vs.Text = F(rt.Std.ProfileVAsked > 0 ? rt.Std.ProfileVAsked : rt.Std.ProfileVScale); _sc.Text = F(rt.Std.XsecScale);
                _pCut.IsChecked = rt.Std.ProfileBreaks > 0;
                _planH.Text = F(rt.Std.PlanBandMm > 0 ? rt.Std.PlanBandMm : 140);
                if (!_notes.IsKeyboardFocusWithin) _notes.Text = (rt.Std.SheetNotes ?? "").Replace("\r", "").Replace("\n", "\r\n");

                if (rt.Runs.Count > 0)
                {
                    _rMat.SelectedIndex = rt.Runs[0].Pipe.Material == "SP" ? 1 : 0;
                    _rDn.Text = rt.Runs[0].Pipe.Dn.ToString("0", CultureInfo.InvariantCulture);
                }
            }
            _lblText.Text = "라벨 글을 끌어 옮기면 다시 그려도 그 자리(곡관 · 밸브는 첫 글을 옮기면 지시선이 따라감)" + (rt.LabelMoves.Count > 0 ? $" · 옮긴 라벨 {rt.LabelMoves.Count}" : "");
            _staText.Text = $"간격 {rt.Std.StationInterval:0.##} m마다 눈금 · 이름(매개변수에서 바꿈)" + (rt.ExtraStations.Count > 0 ? $" · 더한 측점 {rt.ExtraStations.Count}곳" : "");
            _staList.Children.Clear();
            for (int i = 0; i < rt.ExtraStations.Count; i++)
                _staList.Children.Add(DelRow(Sta(rt.ExtraStations[i]), "DHPIPESTA", D(("i", I(i))), "이 측점 지우기"));
            _apptList.Children.Clear();
            for (int i = 0; i < rt.Appts.Count; i++)
            {
                var ap = rt.Appts[i];
                _apptList.Children.Add(DelRow($"{Sta(ap.Sta)}  {Appurtenance.NameOf(ap.Kind)}" + (ap.Auto ? " · 가이드안" : ""), "DHPIPEAPPTDEL", D(("i", I(i))), "이 밸브 지우기"));
            }
            if (rt.Appts.Count == 0) _apptList.Children.Add(new TextBlock { Text = "밸브 없음", Foreground = DhBrand.Sub });
            _teeList.Children.Clear();
            for (int i = 0; i < rt.Tees.Count; i++)
            {
                var t = rt.Tees[i];
                _teeList.Children.Add(DelRow($"{Sta(t.Sta)}  {t.NameOn(rt.PipeAt(t.Sta).Dn)} · {(t.Side > 0 ? "왼쪽" : "오른쪽")}", "DHPIPETEEDEL", D(("i", I(i))), "이 분기 지우기"));
            }
            if (rt.Tees.Count == 0) _teeList.Children.Add(new TextBlock { Text = "분기 없음", Foreground = DhBrand.Sub });
            {
                _trenchText.Text = rt.TrenchTypes.Count == 0 ? "횡단 없음 = 전 구간 기본" : "횡단: " + string.Join(" · ", rt.TrenchTypes.Select(x => x.Name + (x.Name == rt.DefaultTrenchType ? "(기본)" : "")));
            }
            if (rt.Methods.Count == 0) _methods.Children.Add(new TextBlock { Text = "구간 없음 = 전부 Open Cut", Foreground = DhBrand.Sub });
            for (int i = 0; i < rt.Methods.Count; i++)
            {
                var m = rt.Methods[i];
                _methods.Children.Add(DelRow($"{Sta(m.StaFrom)} ~ {Sta(m.StaTo)}  {MethodSpan.NameOf(m.Kind)}{(m.TrenchType.Length > 0 ? "(" + m.TrenchType + ")" : "")}", "DHPIPEMETHODDEL", D(("i", I(i))), "이 구간 지우기 → Open Cut"));
            }
            for (int i = 0; i < rt.Obstacles.Count; i++)
            {
                var o = rt.Obstacles[i];
                string size = o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.##}×{o.Height:0.##}";
                string top = o.TopElev.HasValue ? $"윗면 EL {o.TopElev.Value:0.00}" : $"깊이 {o.Depth:0.##}";
                _obstList.Children.Add(DelRow($"{Sta(o.Sta)}  {o.Kind} {size} · {top}", "DHPIPEOBSTDEL", D(("i", I(i))), "이 지장물 지우기"));
            }
            if (rt.Obstacles.Count > 1) _obstList.Children.Add(ClearAll("DHPIPEOBSTDEL", D(("what", "A"))));
            if (rt.Obstacles.Count == 0) _obstList.Children.Add(new TextBlock { Text = "지장물 없음", Foreground = DhBrand.Sub });
            for (int i = 0; i < rt.Strata.Count; i++)
            {
                var p = rt.Strata[i];
                string t = $"{Sta(p.Sta)}  토사 {(p.SoilThk.HasValue ? p.SoilThk.Value.ToString("0.#") : "끝없이")} · 풍화암 {(p.WrThk.HasValue ? p.WrThk.Value.ToString("0.#") : "-")} · 수위 {(p.WaterDepth.HasValue ? p.WaterDepth.Value.ToString("0.#") : "없음")}";
                _strataList.Children.Add(DelRow(t, "DHPIPESTRATA", D(("sop", "A"), ("i", I(i))), "이 값 지우기"));
            }
        }
        if (d.Light) return;
        _strata.Text = d.StrataText;
        FillSheet(d);
        _secs = d.Secs;
        _keys = d.Keys;
        double keep = _slider.Value;
        _slider.Maximum = Math.Max(0, _secs.Count - 1);
        _slider.Value = Math.Min(keep, _slider.Maximum);
        ShowSection();
    }

    private void FillStd(Standards s)
    {
        // 사용자가 적어 놓고 아직 [적용] 안 한 값은 덮지 않는다(노선이 바뀌면 새 노선 값으로) — 검토 낮음
        string who = _routeData?.AlignHandle ?? "";
        if (_stdDirty && who == _stdFor) return;
        _stdFor = who;
        _filling = true;
        try
        {
            foreach (var (key, _) in StdFields) _std[key].Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _par) tb.Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _xstd) tb.Text = Get(s, key).ToString("0.##", CultureInfo.InvariantCulture);
            foreach (var (key, tb) in _lbl) tb.Text = LabelFormat.Of(s.Labels, key);
            _snapOn.IsChecked = s.BendSnap; _snapOff.IsChecked = !s.BendSnap;
            _joint.SelectedIndex = s.Joint == JointKind.Tyton ? 1 : 0;
            _pRef.SelectedIndex = Math.Clamp(s.ProfileRef, 0, 2);
            _pCover.Text = s.CoverSmall.ToString("0.##", CultureInfo.InvariantCulture);
            _pBand.Text = s.SmoothBand.ToString("0.##", CultureInfo.InvariantCulture);
            _scaleAuto.IsChecked = s.ScaleAuto;
            _fBase.SelectedIndex = Math.Clamp((int)s.DefaultSurface, 0, 3);
            _pAvoid.IsChecked = s.AvoidObstacles;
            if (!_pClear.IsKeyboardFocusWithin) _pClear.Text = s.ObstacleClearance.ToString("0.##", CultureInfo.InvariantCulture);
            _allow90.IsChecked = s.Allow90InSplit;
            _odDn.IsChecked = s.OdEqualsDn;
            _dist.IsChecked = s.Use == PipeUse.Distribution;
        }
        finally { _filling = false; }
        _stdDirty = false;
    }

    /// <summary>미리보기 측점을 옮긴다(화면 밖 그리기용).</summary>
    internal void Go(int index) { _slider.Value = Math.Clamp(index, 0, _slider.Maximum); ShowSection(); }

    private void ShowSection()
    {
        int i = (int)Math.Round(_slider.Value);
        if (_secs.Count == 0 || i < 0 || i >= _secs.Count || _routeData == null)
        {
            _canvas.Set(null);
            _secInfo.Text = _secQty.Text = _secWarn.Text = "";
            return;
        }
        var r = _secs[i];
        try { _canvas.Set(SectionDrawing.Cell(r, _keys, _routeData.Std.DepthLimit, _routeData.Std.XsecScale, table: false).Draw); }
        catch (System.Exception ex) { _canvas.Set(null); PipeLog.Line("[창] 단면 그림 실패 — " + ex.Message); }
        _secInfo.Text = $"No.{r.Label} · {MethodSpan.NameOf(r.Method)} · {i + 1}/{_secs.Count}";
        _secInfo.Foreground = DhBrand.Ink;
        _secQty.Text = r.Ok
            ? $"터파기 {r.ExcTotal:0.00} · 되메우기 {r.BackfillTotal:0.00} ㎡ · 윗폭 {r.L(Q.TopWidth):0.00} · 깊이 {r.L(Q.Depth):0.00} · 토피 {r.L(Q.Cover):0.00}"
            : "단면 없음";
        // 이 단면의 부대공(걸린 포장 폭 · 걸린 시설)
        var aux = new List<string>();
        foreach (var (ck, nm) in new[] { (Q.CutAsp, "아스콘"), (Q.CutCon, "콘크리트"), (Q.CutBlk, "보도블록") }) if (r.L(ck) > 0.004) aux.Add($"{nm} 복구 {r.L(ck):0.00}");
        foreach (var fs in r.Features) if (fs.State != FeatureState.Keep) aux.Add(fs.Label);
        if (r.Ok && aux.Count > 0) _secQty.Text += "\n부대공: " + string.Join(" · ", aux);
        _secWarn.Text = string.Join(" · ", r.Messages);
    }
}

/// <summary>도킹 창에 보일 자료(도면에서 읽은 것 · Autodesk 형 없음).</summary>
internal sealed class PanelData
{
    public RouteData? Route { get; set; }
    /// <summary>지금 설계가 지난번에 그린 종단 자리를 넘는 높이(종이 mm · 0 = 안 넘음) — 넘으면 [축척 적용] 단추가 «축척 재계산 필요»로 바뀌어 깜박인다.</summary>
    public double ScaleOverMm { get; set; }
    public string SurfText { get; set; } = "";
    /// <summary>도면의 TIN 지표면 이름들 · 지금 원지반.</summary>
    public List<string> Surfaces { get; set; } = new();
    public string SurfCurrent { get; set; } = "";
    public bool HasProfile { get; set; }
    /// <summary>굽은 점마다 한 줄: 측점 · 꺾인 각 · 곡관 조합.</summary>
    public List<string> Bends { get; set; } = new();
    public List<BendRow> BendRows { get; set; } = new();
    /// <summary>종단의 곡관 줄(수평 · 수직) · 수량 한 줄.</summary>
    public List<string> ProfBends { get; set; } = new();
    public List<ProfBendRow> ProfBendRows { get; set; } = new();
    public string ProfBendSum { get; set; } = "";
    /// <summary>검사 결과(알림 · 경고 · 못 만든 단면) — 창에 그대로 보인다.</summary>
    public List<string> Issues { get; set; } = new();
    public string RouteText { get; set; } = "";
    public string FeatText { get; set; } = "현황 없음 → 종류를 고르고 [그리기]";
    public string ProfText { get; set; } = "";
    public bool ProfWarn { get; set; }
    public string DrawText { get; set; } = "";
    public string QtyText { get; set; } = "";
    public List<SectionResult> Secs { get; set; } = new();
    public List<string> Keys { get; set; } = new();
    /// <summary>가벼운 새로 고침(도면을 안 읽음 — 저장된 노선 값만).</summary>
    public bool Light { get; set; }
    public string StrataText { get; set; } = "";
    public SheetInput Sheet { get; set; } = new();
    public string SheetText { get; set; } = "";
    public List<(string Id, string Label)> Frames { get; set; } = new();
    public string FrameCurrent { get; set; } = "";

    /// <summary>지층 한 줄: 지층면(부지정지)이 먼저 · 없으면 «땅속 값» · 둘 다 없으면 전부 토사.</summary>
    public void SetStrata(RouteData route, IReadOnlyList<string> layers, bool water)
    {
        if (layers.Count > 0) StrataText = $"지층면(부지정지) {layers.Count}: {string.Join(" · ", layers)}" + (water ? " · 지하수위 면" : "");
        else if (route.Strata.Count > 0) StrataText = $"땅속 값 {route.Strata.Count}곳(지층면 없음)";
        else StrataText = "지층 없음 = 전부 토사 → [지층 창]";
    }

    public void SetRoute(RouteData route, double length, int bends, int zones, IReadOnlyList<string> notes)
    {
        string pipes = string.Join(" · ", route.Runs.Select(r => r.Pipe.Name).Distinct());
        RouteText = $"«{route.Name}» · {length:0.0} m · 꺾인 점 {bends} · {pipes}" + (zones > 0 ? $" · 구역 {zones}" : "")
            + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
    }

    public void SetCalc(RouteData route, int pvi, IReadOnlyList<StationRow> rows, EarthTable earth, int issues)
    {
        double covMin = double.MaxValue;
        foreach (var r in rows) if (r.After.Ok && r.After.Method != MethodKind.Jacking) covMin = Math.Min(covMin, r.After.L(Q.Cover));
        ProfText = $"PVI {pvi} · 최소 토피 {(covMin == double.MaxValue ? 0 : covMin):0.00} · 지장물 {route.Obstacles.Count} · 부속 {route.Appts.Count}"
            + (issues > 0 ? $" · 경고 {issues} ↓" : "");
        ProfWarn = issues > 0;
        Secs = new List<SectionResult>();
        foreach (var r in rows) { Secs.Add(r.Before); if (r.IsBreak) Secs.Add(r.After); }
        Keys = SectionDrawing.TableKeys(Secs);
        int bad = Secs.Count(s => !s.Ok);
        DrawText = $"측점 {rows.Count} · 단면 {Secs.Count}" + (bad > 0 ? $" · 못 만든 단면 {bad}" : "") + $" · 축척 1:{route.Std.XsecScale:0}";
        QtyText = $"터파기 {earth.ExcTotal:#,##0.00} ㎥ · 되메우기 {earth.BackfillTotal:#,##0.00} ㎥ · 잔토 {earth.Surplus:#,##0.00} ㎥"
            + (earth.MissingIntervals > 0 ? $" · 못 센 구간 {earth.MissingIntervals}" : "");
    }
}

/// <summary>굽은 점 한 줄 — 글 · 손으로 고른 곡관 · ⚠ 일 때 고치는 길 둘(옮기기 · 나누기)과 미리보기 좌표(x, y, x, y …).</summary>
internal sealed class BendRow
{
    public string Text { get; set; } = "";
    public bool Warn { get; set; }
    public int Vertex { get; set; }
    public string Key { get; set; } = "";
    public string Choice { get; set; } = "";
    public List<double> Degs { get; set; } = new();
    public string SplitText { get; set; } = "";
    public string SplitWhy { get; set; } = "";
    public double[]? SplitXy { get; set; }
    public string MoveText { get; set; } = "";
    public string MoveWhy { get; set; } = "";
    public double[]? MoveXy { get; set; }
}

/// <summary>종평면도 창의 곡관 목록 한 줄.</summary>
public sealed class ProfBendRow
{
    public double Sta { get; set; }
    public bool Vertical { get; set; }
    public string Text { get; set; } = "";
    /// <summary>남는 각이 이음 허용 안인가(초록) · 아니면 조정 필요(주황).</summary>
    public bool Ok { get; set; }
    public string Note { get; set; } = "";
}
