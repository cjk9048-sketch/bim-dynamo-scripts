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
internal sealed partial class PipePanel : UserControl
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
    private readonly CheckBox _smallBend = new() { Content = "작은 꺾임은 곡관 없이 이음 2곳으로", FontSize = 12, Margin = new Thickness(0, 0, 0, 6), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _pRef = Pick(110, "관 하단(관저)", "관 중심", "관 상단");
    private readonly TextBlock _pBendSum = Status();
    private readonly CheckBox _allow90 = new() { Content = "나눌 때 90° 곡관도 후보에", Margin = new Thickness(0, 0, 0, 8), ToolTip = "기본은 90° 곡관을 저절로 안 씀(90° 꺾임 = 45° + 단관 + 45°) — 켜면 나누기 후보에 90° 곡관도 넣음" };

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
    private readonly TextBlock _pScaleNote = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, Margin = new Thickness(0, 0, 0, 6) };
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
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (fixedStage < 0)
        {
            foreach (int n in PipeStage.Shown) _stage.Items.Add(PipeStage.Names[n]);
            _stage.SelectedIndex = Math.Max(0, Array.IndexOf(PipeStage.Shown, PipeStage.Current));
            _stage.SelectionChanged += (_, _) => { _go = -1; if (_stage.SelectedIndex >= 0) PipeStage.Set(PipeStage.Shown[_stage.SelectedIndex]); ShowStage(); };
            PipeStage.Changed += () => { try { _go = -1; _stage.SelectedIndex = Math.Max(0, Array.IndexOf(PipeStage.Shown, PipeStage.Current)); ShowStage(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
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
        // ★[JACK 1202 «노선 그리기를 누르면 바로 수행하지 말고 팝업 — 구경별 단추 · 이어서 작업 / 폴리선으로 노선 만들기는 노선 가져오기로»]
        var drawBtn = A("노선 그리기", "DHPIPEDRAW", "노선 그리기 창을 엶 — 구경 단추를 누르면 그 구경으로 그리기 시작(이어서 다른 구경으로)", null, "창 열기", primary: true, send: false, demo: "route");
        drawBtn.Click += (_, _) => RouteDrawWindow.ShowIt(_rName.Text);
        b2.Children.Add(Btns(drawBtn));
        // ★[JACK 1214 «노선 가져오기를 누르면 마우스 옆 설명문 말고 — 버튼이 아래로 확장되고 객체선택 · 선택객체 레이어 · 선택객체 연결관 버튼 · 각각에 알맞는 실행»]
        //   누르면 아래로 세 단추가 펼쳐진다(다시 누르면 접힘) · 설명 풍선 · 움직이는 설명은 뺌. 고른 뒤에는 전처럼 «노선 가져오기» 창(속성 표 → 노선으로 만들기).
        {
            var impBtn = A("노선 가져오기", "DHPIPEIMPORT", "", null, null, primary: true, send: false);
            var impSub = new StackPanel { Margin = new Thickness(14, 0, 0, 2), Visibility = Visibility.Collapsed };
            Dictionary<string, string> Mode(string m) { var a = pipeArgs(); a["mode"] = m; return a; }
            impSub.Children.Add(A("객체 선택", "DHPIPEIMPORT", "", () => Mode("pick"), "고른 뒤 Enter · Space"));
            impSub.Children.Add(A("선택객체 레이어", "DHPIPEIMPORT", "", () => Mode("layer"), "객체 하나 누르기"));
            impSub.Children.Add(A("선택객체 연결관", "DHPIPEIMPORT", "", () => Mode("linked"), "객체 하나 누르기"));
            impSub.Children.Add(A("SHP · 창에서 고르기", "DHPIPEIMPORT", "", pipeArgs, "창 열기"));
            impBtn.Click += (_, _) => impSub.Visibility = impSub.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            b2.Children.Add(impBtn);
            b2.Children.Add(impSub);
        }
        b2.Children.Add(Btns(
            // ★[JACK 1202 «관 바꾸기 · 다룰 노선 고르기가 뭔지 모르겠어 — 복잡하니 빼도 되면 빼자»]
            //   «다룰 노선 고르기»는 뺐다 — 도면에서 노선(선형)이나 그 종단선을 누르면 그 노선이 지금 노선이 된다.
            //   관 바꾸기는 남긴다(노선을 만든 뒤 관종 · 관경을 바꾸는 길이 이것뿐이다) — 이름만 뜻이 드러나게.
            A("관종 · 관경 바꾸기 — 노선 전체", "DHPIPERUN", "지금 노선 전체를 위에서 고른 관종 · 관경으로 바꿈", () => { var a = pipeArgs(); a["range"] = "all"; return a; }, null, demo: "run"),
            A("관종 · 관경 바꾸기 — 일부 구간", "DHPIPERUN", "평면에서 두 점을 찍은 구간만 위에서 고른 관종 · 관경으로(중간에 관경이 바뀌는 노선)", pipeArgs, "두 점 찍기", demo: "run")));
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
        _joint.SelectedIndex = 0;
        _joint.ToolTip = "주철관의 이음 형식 — 이음에서 받을 수 있는 작은 꺾임(형식 · 관경별 최대 굴곡 허용각 안)은 곡관을 안 적음. 강관은 용접";
        _joint.SelectionChanged += (_, _) => { if (!_filling && _routeData != null && !PipeStage.BendInPlan) Send("DHPIPEPROFMARKS", D(("joint", _joint.SelectedIndex == 1 ? "T" : "K"))); };
        HookDemo(_joint, "joint");
        // ★[JACK 1202 «아래 주철관 이음은 허용각 설정이라고 바꾸고 목록 위에 · 4° 곡관 건은 옵션으로(처음 값 = 다 생김)»]
        _smallBend.ToolTip = "켜면: 이음 한 곳의 허용각을 조금 넘는 꺾임(허용각의 2배까지)은 곡관 없이 이음 두 곳에서 나눠 받음 · 끄면: 허용각을 넘으면 모두 곡관";
        _smallBend.Click += (_, _) => { if (!_filling && _routeData != null) Send("DHPIPEPROFMARKS", D(("small", _smallBend.IsChecked == true ? "Y" : "N"))); };
        if (!PipeStage.BendInPlan)
        {
            b3b.Children.Add(Row(Lab("허용각 설정"), _joint));
            // (옵션 «작은 꺾임은 곡관 없이 이음 2곳으로»는 없앰 — 1203 부터 6 m 관의 이음 배치로 판정한다: JointLayout)
        }
        b3b.Children.Add(Scroll(_pBends, 196));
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
        // ★[JACK 1202 «토적표 만들기 기능은 어디로 갔지? 횡단면도 수량 쪽에»] 작은 단추라 눈에 안 띄었다 → 다른 단추와 같은 큰 단추로 · 토적표 엑셀도 여기에
        var tableBtn = A("토적표 만들기", "DHPIPEXSECTABLE", "횡단면도 옆 토적표의 모양(열 · 줄 · 용어 · 값 항목)을 잡는 창 — 안 잡으면 샘플 꼴 표", send: false);
        tableBtn.Click += (_, _) => EditTable();
        b5.Children.Add(Btns(tableBtn, A("토적표 엑셀", "DHPIPEQTY", "토적표 · 집계 · 공법 구간 · 관 · 부속 · 지장물을 엑셀로")));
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
        try { DhBrand.Apply(this); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // 큰 동작 단추 모양은 창 모양표를 입힌 뒤에(모양표가 기본 단추 모양을 덮지 않게)
        foreach (var pb in _primary) try { if (DhBrand.Skin is { } sk) pb.Style = (Style)sk["DhAction"]; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        MinWidth = 300;
        ShowStage();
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

    /// <summary>명령 → 리본과 같은 그림 이름.</summary>
    private static readonly Dictionary<string, string> IconOf = new()
    {
        ["DHPIPEDRAW"] = "route", ["DHPIPEOBSTSHP"] = "obstsel", ["DHPIPEOBSTDRAW"] = "obstsel", ["DHPIPEAPPT"] = "guide", ["DHPIPESTA"] = "check", ["DHPIPEMARKS"] = "check", ["DHPIPEVTX"] = "pick", ["DHPIPETEE"] = "obstsel", ["DHPIPESURF"] = "surf", ["DHPIPEGRADING"] = "ground", ["DHPIPEROUTE"] = "route", ["DHPIPERUN"] = "pipe", ["DHPIPEZONE"] = "zone",
        ["DHPIPEPICK"] = "pick", ["DHPIPEPROFILE"] = "profile", ["DHPIPEOBST"] = "obst", ["DHPIPEOBSTSEL"] = "obstsel", ["DHPIPEOBSTDEL"] = "del",
        ["DHPIPEGUIDE"] = "guide", ["DHPIPECHECK"] = "check", ["DHPIPEPROFSHEET"] = "profsheet", ["DHPIPEMETHOD"] = "method",
        ["DHPIPEMETHODDEL"] = "del", ["DHPIPESTRATA"] = "strata", ["DHPIPEBORE"] = "strata", ["DHPIPEXSEC"] = "xsec", ["DHPIPEQTY"] = "xlsx", ["DHPIPE3D"] = "cube",
    };

    private readonly TextBlock _tableText = Status(), _trenchText = Status();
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
