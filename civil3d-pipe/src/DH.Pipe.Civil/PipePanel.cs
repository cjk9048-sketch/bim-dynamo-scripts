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
    private readonly StackPanel _bendList = new(), _teeList = new();
    private readonly ComboBox _tDn = DnPick("150");
    private readonly ComboBox _surfPick = Pick(150);
    private readonly TextBox _rName = Txt("관로", 76);
    private readonly ComboBox _rMat = Pick(74, "주철관", "강관");
    private readonly ComboBox _rDn = DnPick();
    private readonly ComboBox _zKind = Pick(92, "아스콘", "콘크리트", "보도블록", "연석 선");
    private readonly Button _profBtn;
    private readonly TextBlock _profText = new() { Text = "처음 종단", VerticalAlignment = VerticalAlignment.Center };
    private bool _hasProfile;
    private readonly ComboBox _oKind = Pick(74, "상수", "하수", "우수", "가스", "통신", "전력", "구조물", "기타");
    private readonly TextBox _oDia = Txt("300", 48), _oW = Txt("1.0", 40), _oH = Txt("1.0", 40), _oDep = Txt("1.0", 40);
    private readonly StackPanel _oRound = new() { Orientation = Orientation.Horizontal }, _oBox = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _obstList = new(), _issues = new(), _strataList = new();
    private readonly CheckBox _avoid = new() { Content = "지장물 회피(종단 다시)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "지장물을 피하게 종단을 다시 만든 뒤 자리 제안 — 지금 PVI 는 지워짐" };
    private readonly TextBox _hs = Txt("", 52), _vs = Txt("", 44), _sc = Txt("", 48);
    private readonly ComboBox _mKind = Pick(96, "자연 터파기", "조립식", "조절식", "H파일", "시트파일", "하천 횡단", "추진");
    private readonly TextBox _mSlope = Txt("", 40), _mWidth = Txt("", 40), _mCoverR = Txt("", 40), _mCoverJ = Txt("", 40);
    private readonly CheckBox _mEncase = new() { Content = "보호공", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = "콘크리트 보호공" };
    private readonly ComboBox _mDam = Pick(74, "톤마대", "시트파일"), _mShaft = Pick(60, "사각", "원형"), _mWall = Pick(96, "H파일 토류판", "시트파일");
    private readonly StackPanel _mOpen = new() { Orientation = Orientation.Horizontal }, _mShore = new() { Orientation = Orientation.Horizontal },
        _mRiver = new() { Orientation = Orientation.Horizontal }, _mJack = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _sSoil = Txt("", 36), _sWr = Txt("", 36), _sWd = Txt("", 36);
    /// <summary>칸의 처음 값을 채운 노선(같은 노선이면 사용자가 고친 값을 덮지 않는다).</summary>
    private string _formFor = "";
    private readonly DrawCanvas _canvas = new() { Height = 250, Margin = new Thickness(0, 6, 0, 2) };
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 0, SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(6, 0, 6, 0) };
    private readonly Dictionary<string, TextBox> _std = new();
    private readonly CheckBox _paveVert = new() { Content = "포장 수직 절단", Margin = new Thickness(0, 4, 12, 0) };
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

    public PipePanel()
    {
        // ★[JACK 1130] 맨 위 큰 드롭박스로 «단계»를 고르면 아래가 그 단계의 칸 · 단추만 보인다(리본의 드롭박스와 같이 움직인다).
        //   고르는 것 · 넣는 값은 전부 이 창의 칸 — 단추는 그 값을 명령에 넘기고(PipeArgs) 명령줄은 묻지 않는다. 도면에서 찍는 것(점 · 선)만 마우스.
        //   모양은 부지정지 창(머리띠 · 흰 카드 · 큰 동작 단추 DhAction)과 같게.
        var stack = new StackPanel { Margin = new Thickness(10, 6, 10, 4) };
        try
        {
            var head = DhBrand.Header("DH 관로", "단계를 고르면 그 단계의 기능만 보입니다", drag: null, onClose: null, logoHeight: 17, titleSize: 13, pad: new Thickness(9, 4, 0, 4));
            head.Background = Brushes.Transparent;
            head.Margin = new Thickness(0, 0, 0, 4);
            stack.Children.Add(head);
        }
        catch { }
        foreach (string n in PipeStage.Names) _stage.Items.Add(n);
        _stage.SelectedIndex = PipeStage.Current;
        _stage.SelectionChanged += (_, _) => { if (_stage.SelectedIndex >= 0) PipeStage.Set(_stage.SelectedIndex); ShowStage(); };
        PipeStage.Changed += () => { try { _stage.SelectedIndex = PipeStage.Current; ShowStage(); } catch { } };
        stack.Children.Add(_stage);
        stack.Children.Add(_stale);
        void Add(int stage, UIElement card) { _cards.Add((stage, card)); stack.Children.Add(card); }

        // ══ 0 준비 — 원지반 · 지층 · 지장물(조사 자료) ══
        _surfPick.SelectionChanged += (_, _) =>
        {
            if (_filling || _surfPick.SelectedItem is not string nm) return;
            Send("DHPIPESURF", D(("surf", nm)));
        };
        var b1 = new StackPanel();
        b1.Children.Add(_surf);
        b1.Children.Add(Row(Lab("지표면"), _surfPick));
        Add(0, Card("원지반", b1,
            A("원지반 가져오기", "DHPIPEGRADING", "부지정지의 원지반 가져오기 창", () => D(("g", "G"))),
            A("수치지도", "DHPIPEGRADING", "부지정지 — 수치지도(DXF) → 원지반", () => D(("g", "N"))),
            A("원지형 자르기", "DHPIPEGRADING", "부지정지 — 원지형 자르기", () => D(("g", "C"))),
            A("로드뷰", "DHPIPEGRADING", "부지정지 — 찍은 자리 로드뷰", () => D(("g", "V")))));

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
        Add(0, Card("지층", b0s));

        _oKind.SelectionChanged += (_, _) => ObstShape();
        ObstShape();
        Dictionary<string, string> obstArgs() => D(("okind", "WSRGTEBX"[Math.Max(0, _oKind.SelectedIndex)].ToString()),
            ("od", _oDia.Text), ("ow", _oW.Text), ("oh", _oH.Text), ("odep", _oDep.Text));
        var b0o = new StackPanel();
        b0o.Children.Add(Row(_oKind, _oRound, _oBox, Lab("윗면 깊이"), _oDep, Lab("m")));
        b0o.Children.Add(Btns(
            A("지장물 찍기", "DHPIPEOBST", "지장물 자리를 평면에서 찍기 — 위의 종류 · 크기 · 깊이로", obstArgs, "자리 찍기", primary: true),
            A("지장물 선 고르기", "DHPIPEOBSTSEL", "지하시설물 선을 고르면 노선과 만나는 곳마다 — 위의 종류 · 크기 · 깊이로", obstArgs, "선 고르기")));
        b0o.Children.Add(Scroll(_obstList, 130));
        Add(0, Card("지장물", b0o));

        // ══ 1 평면 — 노선 · 굽은 점 · 곡관 · 분기 · 지표 구역 ══
        Dictionary<string, string> pipeArgs() => D(("name", _rName.Text), ("mat", _rMat.SelectedIndex == 1 ? "S" : "D"), ("dn", _rDn.Text));
        var b2 = new StackPanel();
        b2.Children.Add(_route);
        b2.Children.Add(Row(Lab("이름"), _rName, Lab("관"), _rMat, _rDn, Lab("mm")));
        b2.Children.Add(Btns(
            A("노선 그리기", "DHPIPEDRAW", "평면에 점을 찍어 노선을 바로 그리기(Enter 로 끝) — 위의 이름 · 관으로", pipeArgs, "점 찍기", primary: true),
            A("폴리선으로 노선 만들기", "DHPIPEROUTE", "그려 둔 폴리선을 고르면 그 선이 노선(Civil 선형) — 위의 이름 · 관으로", pipeArgs, "폴리선 고르기", primary: true),
            A("관 바꾸기 — 전체", "DHPIPERUN", "노선 전체를 위의 관으로", () => { var a = pipeArgs(); a["range"] = "all"; return a; }),
            A("관 바꾸기 — 구간", "DHPIPERUN", "평면에서 두 점을 찍은 구간만 위의 관으로", pipeArgs, "두 점 찍기"),
            A("다룰 노선 고르기", "DHPIPEPICK", "노선이 여럿일 때 — 다룰 선형을 고름", null, "선형 고르기")));
        Add(1, Card("노선", b2));

        var b2v = new StackPanel();
        b2v.Children.Add(Scroll(_bendList, 120));
        b2v.Children.Add(Btns(
            A("굽은 점 옮기기", "DHPIPEVTX", "굽은 점 가까이 찍고 → 새 자리 찍기", () => D(("op", "M")), "두 점 찍기"),
            A("굽은 점 더하기", "DHPIPEVTX", "새 굽은 점 자리를 찍기 — 가장 가까운 변에 끼움", () => D(("op", "A")), "자리 찍기"),
            A("굽은 점 빼기", "DHPIPEVTX", "뺄 굽은 점 가까이 찍기", () => D(("op", "D")), "자리 찍기")));
        Add(1, Card("굽은 점 · 곡관", b2v));

        var b2t = new StackPanel();
        b2t.Children.Add(Row(Lab("분기 관경"), _tDn, Lab("mm")));
        b2t.Children.Add(Btns(A("분기 넣기", "DHPIPETEE", "분기 자리를 평면에서 찍기 — 노선의 어느 쪽에 찍었는지가 분기 방향", () => D(("tdn", _tDn.Text)), "자리 찍기", primary: true)));
        b2t.Children.Add(Scroll(_teeList, 100));
        Add(1, Card("분기(T자)", b2t));

        var b2z = new StackPanel();
        b2z.Children.Add(Row(Lab("종류"), _zKind));
        b2z.Children.Add(Btns(A("지표 구역 넣기", "DHPIPEZONE", "닫힌 폴리선 = 그 포장 구역 / 연석 선 = 폴리선 · 선",
            () => D(("kind", "ACBK"[Math.Max(0, _zKind.SelectedIndex)].ToString())), "선 고르기")));
        Add(1, Card("지표 구역(포장)", b2z));

        // ══ 2 종단 — 관저고 · 검사 · 밸브 자리 · 종단도면 ══
        _profBtn = A("처음 종단", "DHPIPEPROFILE", "토피 띠 안에서 꺾임이 가장 적은 종단 → 그 뒤 PVI 를 끌어 고침(종단뷰 자리는 평면에서 찍기)", null, "자리 찍기", primary: true, send: false);
        DateTime profArmed = DateTime.MinValue;
        _profBtn.Click += (_, _) =>
        {
            // 종단이 이미 있으면 PVI 가 지워진다 → 한 번 더 눌러야 간다
            if (_hasProfile && (DateTime.UtcNow - profArmed).TotalSeconds > 5) { profArmed = DateTime.UtcNow; _profText.Text = "PVI 지워짐 — 한 번 더"; return; }
            profArmed = DateTime.MinValue;
            Send("DHPIPEPROFILE", D(("redo", "Y")));
        };
        var b3 = new StackPanel();
        b3.Children.Add(_prof);
        b3.Children.Add(Scroll(_issues, 110));
        b3.Children.Add(Btns(_profBtn));
        Add(2, Card("종단", b3));
        var b3g = new StackPanel();
        b3g.Children.Add(_avoid);
        b3g.Children.Add(Btns(A("가이드안 만들기", "DHPIPEGUIDE", "공기밸브 · 이토밸브 · 제수밸브 · 소화전 자리 제안", () => D(("avoid", _avoid.IsChecked == true ? "Y" : "N")), null, primary: true)));
        Add(2, Card("가이드안 — 밸브 자리", b3g));
        var b3s = new StackPanel();
        b3s.Children.Add(Row(Lab("가로 1:"), _hs, Lab("세로 1:"), _vs));
        b3s.Children.Add(Btns(A("종단도면 그리기", "DHPIPEPROFSHEET", "2D 종단면도(측점 구간마다 한 장) — 놓을 자리는 평면에서 찍기", () => D(("hs", _hs.Text), ("vs", _vs.Text)), "자리 찍기")));
        Add(2, Card("종단도면", b3s));

        // ══ 3 횡단 — 구간 공법 · 단면 미리보기 · 횡단도 ══
        _mKind.SelectionChanged += (_, _) => MethodShape();
        MethodShape();
        Dictionary<string, string> methodArgs()
        {
            int k = Math.Max(0, _mKind.SelectedIndex);
            var a = D(("mkind", "OSTHPRJ"[k].ToString()));
            if (k == 0) a["slope"] = _mSlope.Text;
            else if (k <= 4) a["width"] = _mWidth.Text;
            else if (k == 5) { a["cover"] = _mCoverR.Text; a["encase"] = _mEncase.IsChecked == true ? "Y" : "N"; a["dam"] = _mDam.SelectedIndex == 1 ? "S" : "B"; }
            else { a["cover"] = _mCoverJ.Text; a["shaft"] = _mShaft.SelectedIndex == 1 ? "C" : "R"; a["wall"] = _mWall.SelectedIndex == 1 ? "S" : "H"; }
            return a;
        }
        var b4m = new StackPanel();
        b4m.Children.Add(Row(Lab("방식"), _mKind, _mOpen, _mShore, _mRiver, _mJack));
        b4m.Children.Add(Btns(A("구간 더하기", "DHPIPEMETHOD", "평면에서 구간의 시작 · 끝 두 점을 찍기 — 위의 방식으로", methodArgs, "두 점 찍기", primary: true)));
        b4m.Children.Add(Scroll(_methods, 130));
        Add(3, Card("구간 공법", b4m));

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
        Add(3, Card("단면 미리보기", body4));

        var b5 = new StackPanel();
        b5.Children.Add(_draw);
        b5.Children.Add(Row(Lab("축척 1:"), _sc));
        b5.Children.Add(Btns(A("횡단도 그리기", "DHPIPEXSEC", "측점마다 단면 + 토적표 · A1 장 나눔 — 놓을 자리는 평면에서 찍기", () => D(("sc", _sc.Text)), "자리 찍기", primary: true)));
        Add(3, Card("횡단도", b5));

        // ══ 4 수량 · 3D ══
        Add(4, Card("수량 · 3D", _qty,
            A("토적표 엑셀", "DHPIPEQTY", "토적표 · 집계 · 공법 구간 · 관 · 부속 · 지장물", null, null, primary: true),
            A("3D 모형", "DHPIPE3D", "터파기 · 관 · 수직구")));

        // ══ 5 도면화 · 6 기준값 ══
        Add(5, SheetCard());
        Add(6, StdCard());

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

    /// <summary>고른 단계의 카드만 보인다.</summary>
    private void ShowStage()
    {
        int st = Math.Clamp(_stage.SelectedIndex, 0, PipeStage.Names.Length - 1);
        foreach (var (stage, card) in _cards) card.Visibility = stage == st ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>그 이름의 단추를 누른다(리본이 부른다).</summary>
    internal void Fire(string name)
    {
        if (_byName.TryGetValue(name, out var b) && b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        else PipeLog.Line("[창] 단추 없음 — " + name);
    }

    /// <summary>단계를 옮긴다(화면 밖 그리기 · 시험용).</summary>
    internal void GoStage(int stage) { _stage.SelectedIndex = Math.Clamp(stage, 0, PipeStage.Names.Length - 1); ShowStage(); }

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
        ["DHPIPEDRAW"] = "route", ["DHPIPEVTX"] = "pick", ["DHPIPETEE"] = "obstsel", ["DHPIPESURF"] = "surf", ["DHPIPEGRADING"] = "ground", ["DHPIPEROUTE"] = "route", ["DHPIPERUN"] = "pipe", ["DHPIPEZONE"] = "zone",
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
    private Button A(string text, string command, string tip, Func<Dictionary<string, string>>? args = null, string? pick = null, bool primary = false, bool send = true)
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

    /// <summary>구간 방식마다 넣는 값이 다르다 — 고른 방식의 칸만 보인다.</summary>
    private void MethodShape()
    {
        if (_mOpen.Children.Count == 0)
        {
            _mOpen.Children.Add(Lab("토사 1:")); _mOpen.Children.Add(_mSlope);
            _mShore.Children.Add(Lab("바닥폭")); _mShore.Children.Add(_mWidth); _mShore.Children.Add(Lab("m(빈칸 = 규칙)"));
            _mRiver.Children.Add(Lab("하상 아래 토피")); _mRiver.Children.Add(_mCoverR); _mRiver.Children.Add(_mEncase); _mRiver.Children.Add(Lab("가물막이")); _mRiver.Children.Add(_mDam);
            _mJack.Children.Add(Lab("하상 아래 토피")); _mJack.Children.Add(_mCoverJ); _mJack.Children.Add(Lab("수직구")); _mJack.Children.Add(_mShaft); _mJack.Children.Add(_mWall);
            _mShaft.SelectionChanged += (_, _) => _mWall.Visibility = _mShaft.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;
        }
        int k = _mKind.SelectedIndex;
        _mOpen.Visibility = k == 0 ? Visibility.Visible : Visibility.Collapsed;
        _mShore.Visibility = k >= 1 && k <= 4 ? Visibility.Visible : Visibility.Collapsed;
        _mRiver.Visibility = k == 5 ? Visibility.Visible : Visibility.Collapsed;
        _mJack.Visibility = k == 6 ? Visibility.Visible : Visibility.Collapsed;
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
        ("SmoothBand", "종단 여유(m)"), ("CoverSmall", "토피 ≤900(m)"), ("CoverLarge", "토피 ≥1000(m)"),
        ("Bedding", "관 기초(m)"), ("ZoneTop", "관주위 위(m)"), ("Clearance", "여유폭(m)"),
        ("SlopeSoil", "토사 1:"), ("SlopeWr", "풍화암 1:"), ("SlopeRock", "연암 1:"),
        ("DepthLimit", "깊이 구분(m)"), ("StationInterval", "측점 간격(m)"), ("PaveCutExtra", "절단 여유(m)"),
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
        checks.Children.Add(_paveVert);
        checks.Children.Add(_odDn);
        checks.Children.Add(_dist);
        foreach (var cb in new[] { _paveVert, _odDn, _dist }) cb.Click += (_, _) => _stdDirty = true;
        body.Children.Add(checks);
        var apply = new Button { Content = "적용", Height = 28, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 6, 6), ToolTip = "기준값을 이 노선에 저장" };
        apply.Click += (_, _) => ApplyStd();
        return Card("기준값", body, apply);
    }

    private static double Get(Standards s, string key) => key switch
    {
        "SmoothBand" => s.SmoothBand, "CoverSmall" => s.CoverSmall, "CoverLarge" => s.CoverLarge, "Bedding" => s.Bedding,
        "ZoneTop" => s.ZoneTop, "Clearance" => s.Clearance, "SlopeSoil" => s.SlopeSoil, "SlopeWr" => s.SlopeWr,
        "SlopeRock" => s.SlopeRock, "DepthLimit" => s.DepthLimit, "StationInterval" => s.StationInterval, "PaveCutExtra" => s.PaveCutExtra,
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
            case "StationInterval": s.StationInterval = Math.Clamp(v, 1, 200); break;
            case "PaveCutExtra": s.PaveCutExtra = Math.Clamp(v, 0, 2); break;
        }
    }

    private void ApplyStd()
    {
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        if (doc == null || _routeData == null) { PipeCommands_Say("노선 없음 → [노선 만들기]"); return; }
        // 창의 자료가 다른 도면 것이면 쓰지 않는다(도면을 바꾼 뒤 새로 고침이 안 됐을 때 — 검토 보통)
        if (doc.Database.UnmanagedObject != _dataDb) { PipeCommands_Say("도면 바뀜 → [새로 고침] 뒤 다시"); return; }
        try
        {
            using (doc.LockDocument())
            {
                var route = PipeStore.Load(doc.Database, _routeData.AlignHandle);
                if (route == null) { PipeCommands_Say("노선 없음 → [새로 고침]"); return; }
                foreach (var (key, _) in StdFields)
                {
                    string t = _std[key].Text.Trim().Replace(',', '.');
                    if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) Put(route.Std, key, v);
                }
                route.Std.PaveVertical = _paveVert.IsChecked == true;
                route.Std.OdEqualsDn = _odDn.IsChecked == true;
                route.Std.Use = _dist.IsChecked == true ? PipeUse.Distribution : PipeUse.Transmission;
                PipeStore.Save(doc.Database, route);
            }
            PipeLog.Line("[기준값] 적용");
            _stdDirty = false;
        }
        catch (System.Exception ex)
        {
            PipeCommands_Say("명령 중 → 끝낸 뒤 [적용]");
            PipeLog.Line("[기준값] 못 씀 — " + ex.Message);
            return;
        }
        Refresh(true);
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
        foreach (var (bs, deg, curve) in b.Ctx.Plan.Bends())
            d.Bends.Add($"No.{StationPlan.Name(bs, route.Std.StationInterval)}  {(deg > 0 ? "좌" : "우")} {Math.Abs(deg):0.0}°  →  " + (curve ? "곡선" : Summary.FittingOf(deg)));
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
            _prof.Text = d.ProfText;
            _prof.Foreground = d.ProfWarn ? DhBrand.Warn : DhBrand.Sub;
            _draw.Text = d.DrawText;
            _qty.Text = d.QtyText;
            _bendList.Children.Clear();
            foreach (string line in d.Bends) _bendList.Children.Add(new TextBlock { Text = line, Foreground = DhBrand.Ink, Margin = new Thickness(0, 1, 0, 1) });
            if (d.Bends.Count == 0) _bendList.Children.Add(new TextBlock { Text = d.Route == null ? "노선 없음" : "굽은 점 없음", Foreground = DhBrand.Sub });
            _hasProfile = d.HasProfile;
            _profText.Text = d.HasProfile ? "종단 다시 만들기" : "처음 종단";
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
            if (rt.AlignHandle != _formFor)
            {
                // 칸의 처음 값 = 이 노선의 기준값(그 뒤로는 사용자가 고친 대로 둔다)
                _formFor = rt.AlignHandle;
                string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
                _hs.Text = F(rt.Std.ProfileHScale); _vs.Text = F(rt.Std.ProfileVScale); _sc.Text = F(rt.Std.XsecScale);
                _mSlope.Text = F(rt.Std.SlopeSoil); _mCoverR.Text = F(rt.Std.RiverCover); _mCoverJ.Text = F(rt.Std.JackCover);
                if (rt.Runs.Count > 0)
                {
                    _rMat.SelectedIndex = rt.Runs[0].Pipe.Material == "SP" ? 1 : 0;
                    _rDn.Text = rt.Runs[0].Pipe.Dn.ToString("0", CultureInfo.InvariantCulture);
                }
            }
            _teeList.Children.Clear();
            for (int i = 0; i < rt.Tees.Count; i++)
            {
                var t = rt.Tees[i];
                _teeList.Children.Add(DelRow($"{Sta(t.Sta)}  {t.NameOn(rt.PipeAt(t.Sta).Dn)} · {(t.Side > 0 ? "왼쪽" : "오른쪽")}", "DHPIPETEEDEL", D(("i", I(i))), "이 분기 지우기"));
            }
            if (rt.Tees.Count == 0) _teeList.Children.Add(new TextBlock { Text = "분기 없음", Foreground = DhBrand.Sub });
            if (rt.Methods.Count == 0) _methods.Children.Add(new TextBlock { Text = "구간 없음 = 전부 자연 터파기", Foreground = DhBrand.Sub });
            for (int i = 0; i < rt.Methods.Count; i++)
            {
                var m = rt.Methods[i];
                _methods.Children.Add(DelRow($"{Sta(m.StaFrom)} ~ {Sta(m.StaTo)}  {MethodSpan.NameOf(m.Kind)}", "DHPIPEMETHODDEL", D(("i", I(i))), "이 구간 지우기 → 자연 터파기"));
            }
            for (int i = 0; i < rt.Obstacles.Count; i++)
            {
                var o = rt.Obstacles[i];
                string size = o.Round ? $"D{o.Width * 1000:0}" : $"{o.Width:0.##}×{o.Height:0.##}";
                string top = o.TopElev.HasValue ? $"윗면 EL {o.TopElev.Value:0.00}" : $"깊이 {o.Depth:0.##}";
                _obstList.Children.Add(DelRow($"{Sta(o.Sta)}  {o.Kind} {size} · {top}", "DHPIPEOBSTDEL", D(("i", I(i))), "이 지장물 지우기"));
            }
            if (rt.Obstacles.Count > 1) _obstList.Children.Add(ClearAll("DHPIPEOBSTDEL", D(("what", "A"))));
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
            _paveVert.IsChecked = s.PaveVertical;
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
        _secWarn.Text = string.Join(" · ", r.Messages);
    }
}

/// <summary>도킹 창에 보일 자료(도면에서 읽은 것 · Autodesk 형 없음).</summary>
internal sealed class PanelData
{
    public RouteData? Route { get; set; }
    public string SurfText { get; set; } = "";
    /// <summary>도면의 TIN 지표면 이름들 · 지금 원지반.</summary>
    public List<string> Surfaces { get; set; } = new();
    public string SurfCurrent { get; set; } = "";
    public bool HasProfile { get; set; }
    /// <summary>굽은 점마다 한 줄: 측점 · 꺾인 각 · 곡관 조합.</summary>
    public List<string> Bends { get; set; } = new();
    /// <summary>검사 결과(알림 · 경고 · 못 만든 단면) — 창에 그대로 보인다.</summary>
    public List<string> Issues { get; set; } = new();
    public string RouteText { get; set; } = "";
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
