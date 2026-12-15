using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using DH.Pipe.Core.Export;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>불러온 묶음 하나(«불러온 목록»의 한 줄) — SHP 는 파일 자리와 맞춘 칸을 기억해 다시 맞출 수 있다.</summary>
internal sealed class HydroLayer
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>«관» · «계량기» · «도면».</summary>
    public string Kind { get; set; } = "관";
    public string DiaField { get; set; } = "";
    public string KeyField { get; set; } = "";
    /// <summary>★[JACK 1203 «급수관로 SAA005 SHP 를 불러올 경우 — 포함해서 해석할지 제외할지 · 기본값은 제외»] 급수관 묶음인가.</summary>
    public bool Service { get; set; }
    /// <summary>★[JACK 1208 «관로 인식»] 관의 종류 — 배수관 · 급수관 · 송수관 · 도수관(빈 값 = 옛 묶음). 목록에 «이름(종류)»로 뜬다.</summary>
    public string Use { get; set; } = "";
    /// <summary>자료에서 관재질 · 관리번호로 짝지은 열(없으면 빈 값).</summary>
    public string MatField { get; set; } = "";
    public string IdField { get; set; } = "";
    /// <summary>관리번호를 새로 적었다(열 없음 · 빈칸 · 중복).</summary>
    public bool Renumber { get; set; }
    /// <summary>관의 용도를 적은 열(없으면 빈 값) — 있으면 관마다 «DBF:관용도»에 종류가 들어 있다.</summary>
    public string UseField { get; set; } = "";
    /// <summary>★[JACK 1209 남은 일 ①] 불러올 때 원본 SHP 의 줄 지문(ShpRows.Sigs) — 원본 줄 수 · 차례가 바뀌어도 관이 제 줄을 읽게. 빈 값 = 옛 묶음(처음 읽을 때 남김).</summary>
    public string RowSigs { get; set; } = "";
}

/// <summary>
/// ★[JACK 1202 스샷(수자원공사 DrPipe Map-Maker) «우리 팝업창이 이런 느낌으로 — SHP 를 부르면 목록이 뜨고 뷰에서 보고 속성을 매핑 ·
///   관망도 검증(위치와 보정을 확인) · 원지반(없으면 가져오기) · EPANET 생성 · EPANET 기능(노드값 · 관로값 · 옵션)»]
/// 관망해석 창 — 위 = 작업 단계 띠 · 왼쪽 = 불러온 목록 · 가운데 = 뷰 · 오른쪽 = 그 단계의 작업 칸과 목록.
///   ① 불러오기(관로 SHP · 계량기 SHP · 도면에서 고르기 · 속성 칸 맞추기) → ② 검증 · 보정 → ③ 원지반 → ④ 자료조인(수요) → ⑤ INP 생성(공급 점 · 옵션 · 절점 / 관 값) → ⑥ EPANET 해석.
/// </summary>
internal sealed partial class HydroStudio : Window
{
    private readonly Document _doc;
    private readonly HydroProject _p;
    private RawNet _raw = new();
    private NetRepair.Built? _built;
    private HydroResult? _res;
    private List<HydroCriteria.Verdict>? _verdicts;
    private List<NetIssue> _issues = new();
    private List<NetRepair.MeterLink>? _links;
    private List<RawPipe>? _undo;                  // 마지막 자동 보정 전의 관(되돌리기)
    private bool _roadTried;
    private bool _modelAuto;      // ② 에 들어갈 때 «모형에 표시»를 저절로 켜는 것은 한 번만
    private int _step;
    private const int OldRunStep = 99;
    private readonly CheckBox _caseOn = Chk("안별 검토", "끄면 정상 상태(스테디) 한 번 · 켜면 안마다 1시간씩 — 안의 첨두부하율이 그 시간의 수요에 곱해짐(시간 패턴)");
    /// <summary>★[JACK 1204 «수요량 · 모든 관망해석 단위는 CMD — m³/d»] 안에서는 L/s 로 지니고, 보이고 받는 값은 m³/d(× 86.4).</summary>
    private const double Cmd = 86.4;
    // ★[JACK 1203] ③ 토피고 반영 · ④ 사용량 설정(수요점 번호 마커) / 자료조인(엑셀 시트 · 조인 요약)
    private const string DemLayer = "수요점", DemDwgLayer = "DH-수요점";
    private readonly TextBlock _glState = new();      // ③ GL 적용 상태(적용됨 · 일부 없음 · 미적용)
    private readonly CheckBox _cover = Chk("토피고 반영", "켜면 절점 표고 = 지반고 − 토피 · 끄면 절점 표고 = 지반고");
    private readonly DbfGrid _dem = new();
    private string _demPick = "", _usageFile = "";
    private readonly TextBlock _joinNote = new() { Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private Border? _joinBox, _demBox, _useBox;
    private readonly StackPanel _useHead = new();
    private readonly StackPanel _issueBar = new() { Visibility = System.Windows.Visibility.Collapsed };      // ② 목록 위의 단추 줄(종류 필터 · 자동 보정 · 되돌리기 · CSV)
    private List<NetIssue> _allIssues = new();      // 마지막 [검색]의 모든 오류(종류 필터를 바꿀 때 다시 검사하지 않게)
    private readonly TextBlock _sumJoinHead = PipeUi.Note("");
    private TextBlock? _listCardTitle;
    private readonly TextBlock _demTitle = new() { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(2, 2, 0, 6) };
    private int _joinFound = -1, _joinOdd;      // 마지막 조인(일치 · 표에만 있는 번호) — 아직 안 했으면 −1
    // ★[JACK 1203 «목록 부분 이름을 DBF 속성편집기로 · 엑셀 형태 DBF 편집기를 여기에 · 작업 부분도 없애고 편집기에서 작업»] ① 불러오기의 오른쪽 = 편집기 하나
    private const string DbfKey = "DBF:", MatCol = "관재질", DiaCol = "구경";
    private readonly DbfGrid _dbf = new();
    private Border? _workCard, _listCard, _dbfCard, _meterCard;
    private readonly TextBlock _meterInfo = new() { Foreground = PipeUi.Sub, FontSize = 11.5 };
    private readonly WrapPanel _viewLegend = new() { Orientation = Orientation.Vertical };
    // ★[JACK 1210 «뷰 우측 위 구경 범례를 체크박스 «구경분리»로 — 누르면 범례가 펼쳐지며 구경별 색 · 안 누르면 송배수관 파랑 · 급수관 하늘 · 처음 값 = 해제»]
    private readonly CheckBox _diaSplit = new() { Content = "구경분리", Foreground = PipeUi.Ink, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2), ToolTip = "켜면 관을 구경별 색으로(범례 펼침) · 끄면 송·배수관 파랑 · 급수관 하늘" };
    private static Color Hsv(double h, double sat, double v)
    {
        h = (h % 360 + 360) % 360; double cc = v * sat, x = cc * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - cc;
        var (r, g, b) = h < 60 ? (cc, x, 0.0) : h < 120 ? (x, cc, 0.0) : h < 180 ? (0.0, cc, x) : h < 240 ? (0.0, x, cc) : h < 300 ? (x, 0.0, cc) : (cc, 0.0, x);
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
    private static readonly SolidColorBrush NoDiaBrush = new(Color.FromRgb(0xF0, 0x4A, 0x4A)), NoMatBrush = new(Color.FromRgb(0xFF, 0xD8, 0x3D));   // ★[JACK 1204 «어두워서 비활성화 같아 — 밝게»]
    private string _pickLayer = "";
    private List<string[]> _usageRows = new();

    private readonly HydroNetView _view = new() { MinHeight = 200 };
    private readonly StackPanel _needs = new();
    private readonly StackPanel _csHost = new();
    /// <summary>불러온 목록의 «받은 것» 줄 가운데 뷰에 보일 것 — 자동 작성 급수관만 처음부터 켜짐(도로 · 도로 경계 · 건물 · 임목지는 꺼짐).</summary>
    private readonly HashSet<string> _showExtra = new() { "@자동" };
    // ★[JACK 1209 «설명 문구 다 없애 · 문제가 있는 경우 상태창을 하나 미리 만들어 놓고 거기에 띄우는 식»] 상태 칸 — 문제만 한 줄씩(Problem)
    private readonly List<Button> _diagBtns = new();
    private Button _modeBtn = new();
    private readonly TextBlock _diagHint = new() { Foreground = PipeUi.Sub, FontSize = 11.5, ToolTip = "진단 단계는 판을 올려 가며 붙임 — 지금은 준비물까지" };
    private readonly TextBlock _banner = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = PipeUi.Ink };
    private Border _bannerBox = new();
    private readonly TextBlock _state = new() { Foreground = PipeUi.Sub, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _layers = new(), _rows = new();
    private readonly TextBlock _listTitle = new() { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(2, 0, 0, 6) };
    private readonly ContentControl _stepBody = new();
    private readonly List<Button> _stepBtns = new();
    // ★[JACK 1209 «진단용은 단계를 그룹으로 — ①~⑤ 관망해석 생성 · ⑥⑦ 누수 모델링 · ⑧~⑩ 관망 진단 · 큰 단추 셋 · 누른 것의 테두리가 아래 단추들까지 덮게»]
    private static readonly string[] GroupNames = { "관망해석 생성", "누수 모델링", "관망 진단" };
    private static readonly int[] GroupFirst = { 0, 5, 7 };
    private readonly StackPanel _grpRow = new() { Orientation = Orientation.Horizontal };
    private readonly List<Border> _grpTabs = new();
    private readonly List<Button> _grpBtns = new();
    private readonly Border _barBox = new();
    // ★[JACK 1209 «각진 부분 없이 다 라운드 처리»] 고른 그룹 단추 + 아래 상자를 한 줄의 둥근 테두리로 그린다(안쪽으로 꺾이는 모서리까지)
    private readonly System.Windows.Shapes.Path _grpLine = new() { Stroke = PipeUi.Accent, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Grid _grpHost = new();
    private int _grp;
    // ★[JACK 1209 «관망해석 생성의 단계 단추 다섯(제일 김)의 폭에 맞춰 그룹 단추 크기를 정하고 그 길이로 테두리»] 상자 = 단추 5 × (132 + 6) + 안쪽 여백 8 · 그룹 단추 = (상자 − 사이 4 × 2) ÷ 3 − 여백 14
    private const double StepW = 132, BoxW = 5 * (StepW + 6) + 8, GroupW = (BoxW - 8) / 3 - 14;
    private static int GroupOf(int step) => step >= GroupFirst[2] ? 2 : step >= GroupFirst[1] ? 1 : 0;
    private readonly TextBlock _stepTitle = new() { Foreground = PipeUi.Accent, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 8) };

    // 단계마다의 칸
    private readonly ComboBox _mapField = Combo(150), _useKey = Combo(120), _useVal = Combo(120), _useUnit = Combo(84), _surf = Combo(200), _headloss = Combo(90), _checkKind = Combo(150);
    private readonly TextBlock _mapInfo = PipeUi.Note(""), _sumLoad = PipeUi.Note(""), _sumCheck = PipeUi.Note(""), _sumSurf = PipeUi.Note(""), _sumJoin = PipeUi.Note(""), _sumInp = PipeUi.Note(""), _sumRun = PipeUi.Note("");
    private readonly TextBox _defDia = Box("150", "레이어 이름에 관경 숫자가 없는 선의 관경(mm)"), _factor = Box("1.0", "사용량에 곱하는 값(시간계수)"), _demand = Box("100", "찍는 자리의 수요량(㎥/d)"),
        _head = Box("60", "공급 점의 수두(m · 수위 표고)"), _tol = Box("0.01", "오차범위(m) — 관의 끝이 다른 관에서 이 거리 안에 있는데 안 붙어 있으면 찾아서 고침(넘어감 · 모자람 · 벌어진 끝)"), _gap = Box("5", "보정범위(m) — 계량기 · 시설물이 관에서 떨어져 있을 때 이 거리 안의 관을 찾아 그 관의 것으로 봄(밖이면 «먼 계량기»)"), _iso = Box("5", "저절로 지우는 독립 관로의 크기(관 수 이하) — 떨어진 덩어리는 크기와 관계없이 모두 목록에 · 끊긴 자리가 가까우면 지우지 않고 [잇기]"),
        _pMin = Box("15", "최소 압력(m)"), _pMax = Box("70", "최대 압력(m)"), _vMax = Box("3.0", "최대 유속(m/s)"), _grad = Box("0", "허용 동수경사(m/km) — 0 = 안 봄"), _depth = Box("1.5", "관 중심 깊이(m) — 절점 표고 = 지반 − 이 값"),
        _mult = Box("1.0", "첨두부하율 — 모든 절점의 수요에 곱함"), _rough = Box("130", "조도계수 — 모든 관에(H-W 는 C · 0 = 관마다의 값)"), _trials = Box("100", "최대 반복 횟수"), _acc = Box("0.0001", "수렴 정확도");
    private readonly CheckBox _routes = Chk("신설 노선 포함", "이 도면의 DH 관로 노선(신설)도 관망에 넣음"), _service = Chk("급수관 포함", "급수관로 SHP(SAA005)의 관도 관망해석에 넣음 — 끄면 급수관은 빼고 배수관만 해석(처음 값)"), _join = Chk("엇갈린 곳도 잇기", "가운데끼리 엇갈린 관을 이어진 것으로 봄 — 위아래로 지나가는 관일 수 있으니 확인 뒤에"),
        _mode = Chk("모형에 표시","켜면 관망 · 해석 결과가 모형에도 그려짐 · 끄면 그 객체들을 지움");

    // ★[JACK 1210 «엑셀에서 자료 가져와서 월을 지정하고 ㎥/일을 기준으로 날짜에 맞춰서 뿌려 주는 기능»] 사용량의 연 · 월 — ㎥/월 ÷ 그 달의 날 수 = ㎥/일
    private readonly ComboBox _useMonth = Combo(64);
    private readonly TextBox _useYear = Box(DateTime.Now.Year.ToString(CultureInfo.InvariantCulture), "사용량의 연도 — 2월의 날 수(28 · 29)를 정함");
    // ★[JACK 1210 «엑셀처럼 구현 · 아래 sheet 목록도»] 부른 사용량 엑셀 = 엑셀식 표(줄 번호 · 필터 · 정렬 · 보기만) + 아래 시트 단추
    private readonly DbfGrid _useGrid = new() { ViewOnly = true };
    private readonly StackPanel _sheetTabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
    private List<(string Name, List<string[]> Rows)> _sheets = new();
    private int _sheetAt;
    private string _useShown = "";
    // ★[JACK 1210 «INP 생성에 «기타 기능» 접이식 창 — 도로로 급수관 업데이트 사용 유무 · 급수관 포함 해석 유무 등»]
    private readonly CheckBox _useRoads = Chk("도로 이용 급수관 연결", "도로를 받아 계량기를 도로 따라 관에 이음 — 끄면 도로를 안 받고 가장 가까운 관에 바로 이음");
    private bool _etcOpen;
    private int UseDaysNow()
    {
        int y = (int)Math.Clamp(Num(_useYear, DateTime.Now.Year), 1900, 2200), m = Math.Clamp(_useMonth.SelectedIndex + 1, 1, 12);
        return DateTime.DaysInMonth(y, m);
    }
    private void UseDaysRefresh()
    {
        bool monthly = _useUnit.SelectedIndex <= 0;
        _useMonth.IsEnabled = _useYear.IsEnabled = monthly; _useYmBtn.IsEnabled = monthly;      // [JACK 1210 «수식 같은 부분 지워 — 상태 외에 박아 놓는 거 싫어»] 날 수 · 나눗셈 글 뺌
    }
    /// <summary>④ 의 사용량 엑셀 줄 둘(가져오기 · 칸 고르기 / 단위 · 연 · 월 · 시간계수 · 적용).</summary>
    private void UsageRows(StackPanel p)
    {
        p.Children.Add(Row(B("사용량 가져오기", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV — 부른 시트가 목록에 뜸", PickUsage, true), PipeUi.Lab("번호 칸"), _useKey, PipeUi.Lab("사용량 칸"), _useVal));
        p.Children.Add(Row(PipeUi.Lab("단위"), _useUnit, PipeUi.Lab("적용월"), _useYear, _useMonth, PipeUi.Lab("시간계수"), _factor,
            B("적용", "계량기마다 수용가번호로 사용량을 찾아 수요량(㎥/일)으로 — ㎥/월이면 고른 달의 날 수로 나눔", () => ApplyUsage(), true)));
        UseDaysRefresh();
    }

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private static TextBox Box(string text, string tip) => new() { Text = text, Width = 58, Height = 26, TextAlignment = System.Windows.TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = tip };
    private static CheckBox Chk(string text, string tip) => new() { Content = text, Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 0, 6), ToolTip = tip };
    private static double Num(TextBox b, double fallback) => double.TryParse(b.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
    private static WrapPanel Row(params UIElement[] items) { var w = new WrapPanel(); foreach (var e in items) w.Children.Add(e); return w; }
    // [JACK 1211 «깜박이는 것은 다른 작업 수행으로 넘어갈 시 없어지게»] 단추를 누르면 목록 줄의 노란 점 깜박임을 끈다
    private Button B(string text, string tip, Action run, bool primary = false) { var b = PipeUi.Btn(text, tip, () => { try { HydroBlink.Stop(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } Safe(run); }, primary); b.Height = 28; b.Padding = new Thickness(11, 0, 11, 0); return b; }

    /// <summary>창을 닫은 뒤 보낼 명령(원지반 가져오기) — 없으면 "".</summary>
    internal string After { get; private set; } = "";
    /// <summary>그 명령에 넘길 값.</summary>
    internal Dictionary<string, string> AfterArgs { get; private set; } = new();

    /// <summary>관망(관 · 계량기)의 범위에 여유 200 m 를 둔 네모 «x0,y0,x1,y1» — 원지반을 받을 구역.</summary>
    private string NetBox()
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in _raw.Pipes) foreach (var q in p.Pts) { x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); }
        foreach (var m in _raw.Meters) { x0 = Math.Min(x0, m.At.X); y0 = Math.Min(y0, m.At.Y); x1 = Math.Max(x1, m.At.X); y1 = Math.Max(y1, m.At.Y); }
        if (x1 < x0) return "";
        return string.Join(",", new[] { x0 - 200, y0 - 200, x1 + 200, y1 + 200 }.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)));
    }

    // ★[JACK 1208 «목록을 누르면 모형 탭도 줌은 되는데 팝업 창 때문에 조정이 안 돼 — 팝업은 팝업대로 모형 탭도 조정할 수 있게»] 띄운 채 쓰는 창.
    //   · 창이 열린 동안: 도면 화면(확대 · 옮기기) · 캐드 기본 명령은 그대로 · DH 관로 명령은 막음(PipeCommands.Run — 창의 자료와 엇갈리지 않게) ·
    //     EPANET 연동의 한가할 때 일(받기 · 반영)은 미룸(EpaDockLink.OnIdle) · 다른 도면으로 못 넘어감(창은 이 도면의 자료를 쥐고 있다)
    //   · 창의 단추는 도면을 잠그고 돈다(Safe) · 도면에서 명령이 도는 중이면 거절 · 닫은 뒤의 일(다시 읽기 · 다음 명령)은 closed 에서
    private static HydroStudio? _open;
    private bool _opening = true, _dead, _modal;
    /// <summary>[검토 1208 보통 1] 도면에서 명령이 도는 중이라 못 한 «칸 → 자료» 옮기기 — 다음 단추 · 닫을 때 먼저 한다(화면의 값과 자료가 어긋난 채 저장되지 않게).</summary>
    private readonly List<Action> _later = new();
    /// <summary>작성기가 열려 있는가.</summary>
    internal static bool IsOpen => _open != null;
    /// <summary>열린 작성기를 앞으로.</summary>
    internal static void Front()
    {
        if (_open is not { } w) return;
        try { if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Show(); w.Activate(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static bool CmdActive()
    {
        try { return Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE"), CultureInfo.InvariantCulture) != 0; } catch { return false; }
    }

    /// <param name="start">처음 보일 단계(0 = ① 불러오기 · 3 = ④ 사용량 설정 — EPANET 도킹 칸의 [수요 넣기] · JACK 1206).</param>
    /// <param name="closed">창을 닫은 뒤의 일(도면을 잠근 채 부른다) — 도면이 닫혀서 닫힌 창이면 안 부른다.</param>
    internal static void ShowIt(Document doc, int start, Action<HydroStudio> closed)
    {
        if (_open != null) { Front(); return; }
        var w = new HydroStudio(doc);
        // ★[JACK 1208 «처음 시작할 때 아예 고를 수 있는 거지 — 일반 관망해석 · 진단용 관망해석»] 처음 여는 도면이면 길부터 고른다(고른 것은 도면에 기억 · 위쪽 단추로 바꿈).
        //   [수요 넣기](start > 0)로 바로 들어올 때 · 화면 없는 시험에서는 묻지 않는다(일반으로 봄)
        if (start == 0 && w._p.Mode.Length == 0 && !PipeLog.Headless)
        {
            string? mode = HydroModeAsk.Ask(null, "");
            if (mode == null) return;
            w._p.Mode = mode; w.ModeChanged();
        }
        if (start > 0) try { w.Go(start); } catch (System.Exception ex) { PipeLog.Line($"[관망해석 작성기] {start + 1}단계로 못 엶 — " + ex.Message); }
        // ★[검토 1208 높음 1] EPANET 모드가 켜진 도면은 전처럼 막는 창으로 — 모드는 모형의 객체 · 브라우저 · 속성 창 · Ctrl+Z 가 모두 같은 자료(s.P)를 고친다
        //   (지우기 · 옮기기 · 새 선은 명령 끝에 DH 명령으로 받는다) → 창을 띄운 채 두면 그것들이 막히거나 닫을 때 작성기 것에 덮인다
        if (EpaMode.Of(doc) != null)
        {
            w._modal = true;
            AcadApp.ShowModalWindow(w);
            closed(w);
            return;
        }
        _open = w;
        // ★[검토 1208 높음 3] 창을 연 채 도면을 닫으면 작성기 작업(_p)이 안 들어간 채 «저장할까요»가 먼저 뜬다 → 닫기를 막고 창을 앞으로 ·
        //   저장(QSAVE · 자동 저장)은 저장 직전에 작성기 자료를 먼저 적는다
        DocumentBeginCloseEventHandler noClose = (_, e) => { try { e.Veto(); Front(); w.Say("도면 닫기 불가 — 사유: 작성기 실행 중", true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        DatabaseIOEventHandler onSave = (_, _) => { try { w.ReadOptions(); HydroOps.Save(doc.Database, w._p); } catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 저장 앞 — " + ex.Message); } };
        try { doc.BeginDocumentClose += noClose; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        try { doc.Database.BeginSave += onSave; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        w.Closed += (_, _) => { try { doc.BeginDocumentClose -= noClose; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } try { doc.Database.BeginSave -= onSave; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        bool actWas = true;
        try { actWas = AcadApp.DocumentManager.DocumentActivationEnabled; AcadApp.DocumentManager.DocumentActivationEnabled = false; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        DocumentCollectionEventHandler gone = (_, e) => { if (ReferenceEquals(e.Document, doc)) { w._dead = true; try { w.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } } };
        try { AcadApp.DocumentManager.DocumentToBeDestroyed += gone; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        w.Closing += (_, e) =>
        {
            // 도면에서 명령이 도는 중이면 닫은 뒤의 일(저장 · 다시 읽기)을 못 한다 → 닫지 않음
            if (!w._dead && !w._opening && CmdActive()) { e.Cancel = true; w.Say("닫기 불가 — 사유: 도면 명령 실행 중(Esc 필요)", true); }
        };
        w.Closed += (_, _) =>
        {
            _open = null;
            try { AcadApp.DocumentManager.DocumentToBeDestroyed -= gone; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { AcadApp.DocumentManager.DocumentActivationEnabled = actWas; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (w._dead) return;
            try { using (doc.LockDocument()) closed(w); }
            catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 닫은 뒤 — " + ex); try { doc.Editor.WriteMessage("\n[DH 관로] 작성기 닫은 뒤 못 함 — " + ex.Message); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        };
        try
        {
            AcadApp.ShowModelessWindow(w);
            // 여는 명령이 끝난 뒤부터 «명령 실행 중» 검사를 한다(여는 동안은 그 명령 안)
            w.Dispatcher.BeginInvoke(new Action(() => w._opening = false), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        catch { _open = null; try { AcadApp.DocumentManager.DocumentActivationEnabled = actWas; AcadApp.DocumentManager.DocumentToBeDestroyed -= gone; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } throw; }
    }

    /// <summary>도면에서 고르거나 찍는 동안 창을 숨긴다(띄운 채 쓰는 창 — StartUserInteraction 은 창을 막는 방식의 것) · Dispose 에서 다시 보임.</summary>
    private sealed class Away : IDisposable
    {
        private readonly Window _w;
        internal Away(Window w)
        {
            _w = w;
            try { w.Hide(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        public void Dispose() { try { _w.Show(); _w.Activate(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
    }

    /// <summary>창을 띄워 둔 채 도면에서 찍는다 — 도면 창에 초점만 주고, 끝나면 우리 창을 다시 앞으로.</summary>
    private sealed class Stay : IDisposable
    {
        internal Stay() { try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        public void Dispose() { }
    }

    /// <summary>도면에서 고르거나 찍으러 나간다 — 막는 창(EPANET 모드)이면 캐드의 방식 · 띄운 창이면 숨김.</summary>
    /// <summary>⑤ [급수관 작성하기] — 길 자료(도로 경계 · 중심선)를 받아 급수관 나뭇가지를 만들고 뷰 · 모형에 그린다.</summary>
    /// <summary>[급수관 작성하기]를 했는가(길 자료를 받아 쓰는 중).</summary>
    private bool ServiceMade => _p.UseRoads && (_p.RoadAreas.Count > 0 || _p.Roads.Count > 0);

    private void MakeServices()
    {
        if (_raw.Pipes.Count == 0) { Say("급수관 작성 불가 — 사유: 관로 미입력", true); return; }
        if (_p.Meters.Count == 0) { Say("급수관 작성 불가 — 사유: 계량기 미입력", true); return; }
        _p.UseRoads = true;
        ServiceTree.Forget();      // 처음부터 다시 계산(기억해 둔 가지를 버림)
        using (new BusyBar(this, "길 자료 수신 · 급수관 작성 중")) FetchRoads(wait: true);
        // 모형에도 보이게(꺼져 있으면 켠다)
        if (!_p.ShowInModel) { _mode.IsChecked = true; SetMode(true); } else ModelLater();
        Go(_step);
    }

    /// <summary>
    /// ★[JACK 1211 «급수관만 자동 단추를 누르면 작업 팝업(관로 불러오기와 같은 스타일) — 어떤 로직인지 아주 간략히 · 시간이 걸린다 ·
    ///   임의 생성이라 실제 관망과 다를 수 있다 · 아래 [생성하기] [닫기]»]
    /// </summary>
    private void ServicePopup()
    {
        // [JACK 1211 «관로랑 계량기가 먼저 불러와 있지 않으면 수행되지 않게»] 둘 다 있어야 팝업이 열린다
        if (_raw.Pipes.Count == 0) { Say("급수관 자동 작성 불가 — 사유: 관로 미입력(먼저 관로 불러오기)", true); return; }
        if (!_p.Meters.Any(m => m.Layer != DemLayer)) { Say("급수관 자동 작성 불가 — 사유: 계량기 미입력(먼저 계량기 불러오기)", true); return; }
        var w = new Window { Title = "급수관 자동 작성", Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var body = new StackPanel { Margin = new Thickness(18, 12, 18, 8) };
        void Para(string head, string text)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            t.Inlines.Add(new System.Windows.Documents.Run(head + "  ") { Foreground = PipeUi.Accent, FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = PipeUi.Ink });
            body.Children.Add(t);
        }
        Para("방식", "계량기 → 도로(길) → 배수관");
        Para("조건", "건물 · 임목지 회피 등");
        Para("소요", "길 · 건물 · 임상도 수신 포함 수십 초 ~ 수 분");
        Para("주의", "임의 생성 — 실제 관망과 다를 수 있음");
        int byRoad = _links?.Count(l => l.ByRoad) ?? 0;
        var state = new TextBlock { Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(18, 0, 18, 0), TextWrapping = TextWrapping.Wrap,
            Text = ServiceMade ? $"작성됨 — 길 경유 {byRoad:N0}개 · 직선 {(_links?.Count ?? 0) - byRoad:N0}개 · 다시 생성하면 새로" : _raw.Pipes.Count == 0 ? "관로 미입력" : _p.Meters.Count == 0 ? "계량기 미입력" : $"계량기 {_p.Meters.Count:N0}개" };
        bool go = false, off = false;
        var make = PipeUi.Btn("생성하기", "급수관을 자동으로 작성 — 뷰와 모형에서 확인", () => { go = true; w.Close(); }, true);
        var close = PipeUi.Btn("닫기", "작성하지 않음", () => w.Close());
        if (ServiceMade)
        {
            var undo = PipeUi.Btn("해제", "작성한 급수관을 안 씀(계량기 수요는 가장 가까운 배수관 절점으로)", () => { off = true; w.Close(); });
            PipeUi.Shell(w, "급수관 자동 작성", null, body, state, make, undo, close);
        }
        else PipeUi.Shell(w, "급수관 자동 작성", null, body, state, make, close);
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
        try { if (IsVisible) w.Owner = this; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        w.ShowDialog();
        if (go) MakeServices();
        else if (off) { _p.UseRoads = false; Rebuild(); Go(_step); Say("급수관 작성 해제 완료"); }
    }

    // [JACK 1211 스샷 «수요점 수동추가했을 때 왜 노란 점이 깜박이지?»] 원인: 목록의 줄을 누르면 그 자리에 노란 점이 깜박이는데(HydroBlink), 다른 것을 고르거나 Esc 를 누를 때까지 계속된다 —
    //   도면에서 찍으러 나갈 때도 그대로 남아 있었다 → 찍으러 나갈 때 끈다
    private IDisposable Leave() { try { HydroBlink.Stop(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return _modal ? _doc.Editor.StartUserInteraction(this) : new Away(this); }

    private HydroStudio(Document doc)
    {
        _doc = doc;
        HydroOps.QuietLoadFail = true;
        try { _p = HydroOps.Load(doc.Database); } finally { HydroOps.QuietLoadFail = false; }
        if (_p.LoadFail.Length > 0) Loaded += (_, _) => Safe(AskLoadFail);
        Title = "관망해석 작성기";
        _view.BaseMap = SatBase.Load(doc.Database);
        Width = 1400; Height = 860; MinWidth = 980; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ════ 위: 작업 단계 띠
        var bar = new WrapPanel();
        _modeBtn = PipeUi.Btn("", "일반 관망해석 / 진단용 관망해석 바꾸기 — 만든 관망은 그대로 이어 씀", () => Safe(() => { string? m = HydroModeAsk.Ask(this, _p.Mode.Length > 0 ? _p.Mode : HydroNeeds.Gen); if (m != null && m != _p.Mode) { _p.Mode = m; ModeChanged(); Say(HydroNeeds.ModeName(m) + " 전환 완료"); } }));
        _modeBtn.Height = 38; _modeBtn.FontSize = 13; _modeBtn.FontWeight = FontWeights.SemiBold; _modeBtn.Margin = new Thickness(0, 0, 14, 0); _modeBtn.Padding = new Thickness(12, 0, 12, 0); _modeBtn.VerticalAlignment = VerticalAlignment.Bottom;
        for (int i = 0; i < GroupNames.Length; i++)
        {
            int g = i;
            var gb = PipeUi.Btn(GroupNames[i], "", () => Safe(() => { if (GroupOf(_step) != g) Go(GroupFirst[g]); else SetGroup(g); }));
            gb.ToolTip = null; gb.Height = 38; gb.Width = GroupW; gb.FontSize = 13.5; gb.FontWeight = FontWeights.SemiBold; gb.Margin = new Thickness(0);
            var tab = new Border { Child = gb, Padding = new Thickness(7, 7, 7, 7), Margin = new Thickness(0, 0, i < GroupNames.Length - 1 ? 4 : 0, 0) };
            _grpBtns.Add(gb); _grpTabs.Add(tab); _grpRow.Children.Add(tab);
        }
        string[] names = { "① 불러오기", "② 검증 · 보정", "③ 지반고", EpaMode.Standalone ? "④ 자료조인" : "④ 사용량 설정", "⑤ INP 생성", "⑥ EPANET 해석" };
        string[] tips = { "관로 SHP · 계량기 SHP · 도면의 선 — 속성 칸 맞추기", "관망도 검증 — 오류를 찾아 자동 보정", "절점 지반고 — 지표면이 있으면 지표면 · 없는 자리는 서버 등고선에서 저절로", "사용량 엑셀을 수용가번호로 잇기 · 수요점 · 도로(급수관)", "공급 점 · 옵션 · 절점 / 관 값 → EPANET 입력(INP)", "EPANET 으로 풀고 기준과 견줌" };
        // ★[JACK 1204 «EPANET 해석도 사실상 밖에서 수행하니 생성기 팝업에서 없애»] ⑥ 은 단계 띠에 안 넣는다(해석은 EPANET 모드에서)
        for (int i = 0; i < names.Length - 1; i++)
        {
            int k = i;
            var b = PipeUi.Btn(names[i], tips[i], () => Safe(() => Go(k)));
            b.Height = 38; b.Width = 132; b.FontSize = 13; b.Margin = new Thickness(0, 0, 6, 0);
            _stepBtns.Add(b); bar.Children.Add(b);
        }
        // ★[JACK 1208 «다음 판은 처음부터 끝까지 다 빌드»] 진단 길의 단계 — 일반 길에서는 숨긴다(ModeChanged). 화면 = HydroStudio.Diag.cs
        for (int i = 0; i < DiagSteps.Length; i++)
        {
            int k = names.Length - 1 + i;
            var b = PipeUi.Btn(DiagSteps[i].Name, DiagSteps[i].Tip, () => Safe(() => Go(k)));
            b.Height = 38; b.Width = 132; b.FontSize = 13; b.Margin = new Thickness(0, 0, 6, 0);
            _stepBtns.Add(b); _diagBtns.Add(b); bar.Children.Add(b);
        }
        _diagHint.VerticalAlignment = VerticalAlignment.Center; _diagHint.Margin = new Thickness(6, 0, 0, 0);
        bar.Children.Add(_diagHint);

        // ════ 왼쪽: 객체 가져오기(단추) + 불러온 목록
        // ★[JACK 1203 «불러온 목록에 SHP 가져오기 버튼이 있는 게 이상해 — 객체 가져오기 칸을 따로 만들고 가장 먼저 도면에서 고르기 버튼»]
        // ★[JACK 1208 «어떤 경우에 어떤 SHP 나 DWG 에서 객체를 선택해야 할지를 친절히 제시해 주는 쉬운 프로그램»] 단추 묶음 대신 «준비물» — 길(일반 · 진단)마다
        //   무엇이 필요하고 · 넣었는지 · 빠지면 무엇을 못 하는지를 줄마다 보이고, 그 줄에서 바로 [SHP] [도면]으로 넣는다(FillNeeds)
        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(PipeUi.CardFill("레이어", new ScrollViewer { Content = _needs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 430 }));
        var layerCard = PipeUi.CardFill("불러온 목록", new ScrollViewer { Content = _layers, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, new Thickness(0, 8, 0, 0));
        // ★[JACK 1211 «레이어랑 불러온 목록 사이에 좌표계 설정을 — 하나라도 부르면 자동으로 객체 좌표계가 뜨고 · 변환 좌표계 · 위성지도 기능 등»]
        var csCard = PipeUi.CardFill("좌표계 설정", _csHost, new Thickness(0, 8, 0, 0));
        Grid.SetRow(csCard, 1); left.Children.Add(csCard);
        Grid.SetRow(layerCard, 2); left.Children.Add(layerCard);

        // ════ 가운데: 알림 띠 + 뷰
        _bannerBox = new Border { Child = _banner, Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 14, 9) };
        var center = new DockPanel();
        DockPanel.SetDock(_bannerBox, Dock.Top); center.Children.Add(_bannerBox);
        // ★[JACK 1203 «뷰 - 뒤에 붙은 긴 글씨 다 빼고 뷰 창 안 상부 우측에 색상별 범례»]
        var viewHost = new Grid();
        viewHost.Children.Add(PipeUi.Frame(_view));
        viewHost.Children.Add(new Border { Child = _viewLegend, Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x13, 0x15, 0x17)), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 10, 3), Margin = new Thickness(0, 10, 10, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, MaxHeight = 420 });      // [JACK 1210] «구경분리» 체크박스를 누를 수 있게(전: 누름을 안 받음)
        var viewCard = PipeUi.CardFill("뷰", viewHost, new Thickness(0, 8, 0, 0));
        center.Children.Add(viewCard);

        // ════ 오른쪽: 단계 칸 + 목록
        var stepCard = new StackPanel();
        stepCard.Children.Add(_stepTitle);
        stepCard.Children.Add(_stepBody);
        var listBody = new DockPanel();
        _joinBox = new Border { Child = _joinNote, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 8, 0, 0), Visibility = System.Windows.Visibility.Collapsed };
        DockPanel.SetDock(_joinBox, Dock.Bottom); listBody.Children.Add(_joinBox);
        _rowsScroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        // ★[JACK 1209 «불러온 목록에서 전환할 때마다 너무 느려져»] 계량기 DBF 는 보이는 줄만 그리는 표로(전: 600줄 × 열 수만큼 글 상자를 매번 새로 만듦)
        // ★[JACK 1210 «계량기 표 수정»] 관로 DBF 편집기처럼 고침 · 필터 · 여러 칸 바꾸기 · DBF 로 저장 — 고친 칸만 계량기마다 지닌다(원본 파일은 그대로)
        _useGrid.Tell = (m, w) => Say(m, w);
        // ★[JACK 1210 «목록 밑에 칸 나눠서 수요점 생성 기능 · 그 밑에 수요점 목록 — 찍을 때마다 목록에 업데이트»] ④ 에서만 보이는 아래 칸
        {
            var demBody = new StackPanel();
            demBody.Children.Add(new TextBlock { Text = "수요점 수동추가", Foreground = PipeUi.Accent, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(2, 0, 0, 6) });
            demBody.Children.Add(Row(B("수요점 수동추가", "모형에서 자리를 찍으면 번호가 든 마커가 생김(여러 번 · Enter 로 끝) — 찍을 때마다 아래 목록에 뜸 · 수요량은 목록에서", PickDemandMarks, true),
                B("선택 수요점 삭제", "목록에서 고른 번호의 수요점을 지움", DeleteDemand)));
            demBody.Children.Add(_demTitle);
            _dem.Height = 170; _dem.MinWidth = 300;
            demBody.Children.Add(_dem);
            _demBox = new Border { Child = demBody, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(0, 8, 0, 0), Visibility = System.Windows.Visibility.Collapsed };
            DockPanel.SetDock(_demBox, Dock.Bottom); listBody.Children.Add(_demBox);
        }
        _meterGrid.Visibility = System.Windows.Visibility.Collapsed;
        _meterGrid.Tell = (m, w) => Say(m, w);
        _meterGrid.RowPicked += no => Safe(() => { if (int.TryParse(no, out int k) && _meterBy.TryGetValue(k, out var mm)) { _view.Focus(mm.At, 120); RowToModel(mm.At, 120, null, null); } });
        _meterGrid.RowsPicked += keys =>
        {
            var pts = new List<P2>();
            foreach (string key in keys) if (int.TryParse(key, out int k) && _meterBy.TryGetValue(k, out var mm)) pts.Add(mm.At);
            if (pts.Count > 1) _view.FocusPoints(pts, 60);
        };
        _meterGrid.SelectAsked += keys => Safe(() =>
        {
            var pts = new List<P2>();
            foreach (string key in keys) if (int.TryParse(key, out int k) && _meterBy.TryGetValue(k, out var mm)) pts.Add(mm.At);
            SelectInDrawing(Array.Empty<RawPipe>(), pts);
        });
        _meterGrid.Changed += () => Safe(MeterChanged, later: true);
        // ★[JACK 1210 스샷 «작업이라는 큰 박스 안에 ① 사용량 설정과 목록이 하나의 박스 그룹 ② 수요점 수동추가와 수요점 목록이 하나의 박스 그룹»]
        //   ④ 에서만: 이 상자에 테두리 + 머리(«사용량 설정» · [사용량 가져오기] · 요약) — 다른 단계에서는 테두리 없이 전처럼 제목 + 목록
        {
            _useHead.Children.Add(new TextBlock { Text = "사용량 설정", Foreground = PipeUi.Accent, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(2, 0, 0, 6) });
            _useHead.Children.Add(Row(B("사용량 가져오기", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV — 팝업에서 칸 · 단위 · 적용월을 고르고 [적용]", OpenUsage, true)));
            _useHead.Children.Add(_sumJoinHead);
            _useHead.Visibility = System.Windows.Visibility.Collapsed;
            var useInner = new DockPanel();
            DockPanel.SetDock(_useHead, Dock.Top); useInner.Children.Add(_useHead);
            // ★[JACK 1211 스샷 «자동 보정 · 마지막 작업 되돌리기 · CSV 저장은 목록에서 작업할 부분이니 목록 상단에 · 목록에서 오류를 종류별로 필터 · 필터를 건 상태에서 자동 보정을 누르면 그 필터 대상만»]
            _issueBar.Children.Add(Row(PipeUi.Lab("종류"), _checkKind,
                B("자동 보정", "목록에 보이는 종류(필터 = 전체면 모두)를 고침 — 겹침 지우기 → 길이 0 지우기 → 연결 자리에서 나누기 → 독립 관로 지우기 · 벌어진 끝은 줄마다 [보정]", AutoFix),
                B("마지막 작업 되돌리기", "마지막 자동 보정 전으로", Undo), B("CSV 저장", "보이는 검증 목록을 CSV 로(엑셀에서 열림)", SaveIssues)));
            DockPanel.SetDock(_issueBar, Dock.Top); useInner.Children.Add(_issueBar);
            DockPanel.SetDock(_listTitle, Dock.Top); useInner.Children.Add(_listTitle);
            useInner.Children.Add(_rowsScroll);
            _useBox = new Border { Child = useInner, BorderBrush = PipeUi.Line, CornerRadius = new CornerRadius(8) };
            listBody.Children.Add(_useBox);
        }
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 140 });
        _workCard = PipeUi.CardOf("작업", new ScrollViewer { Content = stepCard, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 380 });
        right.Children.Add(_workCard);
        var listCard = PipeUi.CardFill("목록", listBody, new Thickness(0, 8, 0, 0));
        try { _listCardTitle = ((listCard.Child as DockPanel)?.Children[0] as StackPanel)?.Children[1] as TextBlock; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Grid.SetRow(listCard, 1); right.Children.Add(listCard);
        _listCard = listCard;
        _dbfCard = BuildDbfCard();
        Grid.SetRowSpan(_dbfCard, 2); right.Children.Add(_dbfCard);
        // ★[JACK 1210 «작업 › 불러오기 · 속성 맞추기는 없애고 관로처럼 DBF 속성편집기를»] 계량기 묶음을 고르면 이 카드 하나(작업 · 목록 칸은 접음)
        {
            var mbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            var msave = PipeUi.Btn("SHP 저장", "지금 계량기(자리 + 표의 모든 줄 · 고친 값 포함)를 SHP 한 벌(.shp · .shx · .dbf)로 — 도형과 속성이 늘 같은 차례 · 저장한 파일로 이어서 작업",
                () => Safe(() => { var ml = _p.Layers.FirstOrDefault(q => q.Name == _pickLayer && q.Kind == "계량기"); if (ml == null || ml.Path.Length == 0) { Say("SHP 저장 불가 — 사유: SHP 로 불러온 계량기 묶음 아님", true); return; } if (SaveShpFile(_meterGrid, ml.Name, true)) Go(0); }));
            msave.Margin = new Thickness(0, 0, 0, 6);
            mbar.Children.Add(msave);
            _meterInfo.Margin = new Thickness(14, 0, 0, 6); _meterInfo.VerticalAlignment = VerticalAlignment.Center;
            mbar.Children.Add(_meterInfo);
            var mbody = new DockPanel();
            DockPanel.SetDock(mbar, Dock.Top); mbody.Children.Add(mbar);
            mbody.Children.Add(_meterGrid);
            _meterCard = PipeUi.CardFill("DBF 속성편집기", mbody, new Thickness(0));
            _meterCard.Visibility = System.Windows.Visibility.Collapsed;
            Grid.SetRowSpan(_meterCard, 2); right.Children.Add(_meterCard);
        }

        var mid = new Grid();
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310), MinWidth = 220 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500), MinWidth = 360 });
        mid.Children.Add(left);
        foreach (int c in new[] { 1, 3 }) { var sp = new GridSplitter { Width = 10, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent }; Grid.SetColumn(sp, c); mid.Children.Add(sp); }
        Grid.SetColumn(center, 2); mid.Children.Add(center);
        Grid.SetColumn(right, 4); mid.Children.Add(right);
        // ★[JACK 1208 «관망해석 팝업에서 뷰 창을 켰다 껐다 하는 체크박스»] 뷰를 끄면 가운데 칸(알림 띠 · 뷰)을 접고 창도 그만큼 좁힌다(모형이 더 보이게) · 켜면 되돌림 · 고른 것은 기억
        var viewOn = Chk("뷰", "창 안의 관망 그림(뷰)을 켜고 끔 — 끄면 창이 그만큼 좁아져 모형이 더 보임");
        viewOn.Margin = new Thickness(14, 0, 0, 0); viewOn.VerticalAlignment = VerticalAlignment.Center;
        viewOn.VerticalAlignment = VerticalAlignment.Center; viewOn.Margin = new Thickness(14, 0, 0, 0);
        double viewWas = 0;
        void ShowView(bool on, bool resize)
        {
            if (!on)
            {
                viewWas = center.ActualWidth > 0 ? center.ActualWidth + 10 : 0;
                center.Visibility = System.Windows.Visibility.Collapsed;
                mid.ColumnDefinitions[2].MinWidth = 0; mid.ColumnDefinitions[2].Width = new GridLength(0);
                mid.ColumnDefinitions[3].Width = new GridLength(0);
                mid.ColumnDefinitions[4].Width = new GridLength(1, GridUnitType.Star);
                if (resize && viewWas > 0 && WindowState == WindowState.Normal) { MinWidth = 640; Width = Math.Max(640, ActualWidth - viewWas); }
                else MinWidth = 640;
            }
            else
            {
                double rightNow = mid.ColumnDefinitions[4].ActualWidth;
                center.Visibility = System.Windows.Visibility.Visible;
                mid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star); mid.ColumnDefinitions[2].MinWidth = 260;
                mid.ColumnDefinitions[3].Width = GridLength.Auto;
                mid.ColumnDefinitions[4].Width = new GridLength(Math.Max(360, Math.Min(rightNow > 0 ? rightNow : 500, 700)));
                if (resize && WindowState == WindowState.Normal) Width = ActualWidth + (viewWas > 0 ? viewWas : 600);
                MinWidth = 980;
            }
        }
        viewOn.IsChecked = PipeSettings.LoadText("HydroViewOn", "1") != "0";
        _viewChk = viewOn; _showView = ShowView;      // [JACK 1210] 위성지도 단추가 꺼진 뷰를 켤 수 있게
        viewOn.Click += (_, _) => { bool on = viewOn.IsChecked == true; PipeSettings.SaveText("HydroViewOn", on ? "1" : "0"); try { ShowView(on, true); } catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 뷰 켜고 끔 — " + ex.Message); } };
        if (viewOn.IsChecked != true) Loaded += (_, _) => { try { ShowView(false, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        var root = new DockPanel { Margin = new Thickness(18, 12, 18, 8) };
        _barBox.Child = bar;
        var steps = new StackPanel();
        Panel.SetZIndex(_grpRow, 1);
        // ★[JACK 1209 «테두리가 필요 없는 부분까지 — 버튼 칸에 맞춰»] 상자는 단계 단추 너비만큼만(«뷰» 체크는 상자 밖 오른쪽)
        var boxRow = new StackPanel { Orientation = Orientation.Horizontal };
        boxRow.Children.Add(_barBox); boxRow.Children.Add(viewOn);
        steps.Children.Add(_grpRow); steps.Children.Add(boxRow);
        _grpHost.Children.Add(steps); _grpHost.Children.Add(_grpLine);
        _grpHost.SizeChanged += (_, _) => DrawGroupLine(); _barBox.SizeChanged += (_, _) => DrawGroupLine();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_modeBtn, Dock.Left); top.Children.Add(_modeBtn); top.Children.Add(_grpHost);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(mid);

        // ★[JACK 1210 «닫기 버튼 없애고 다음 버튼으로 — 누르면 불러오기 → 검증 · 보정 → 지반고 … 순으로 · 단계마다 내용을 버튼 줄 좌측 메시지 박스에»]
        //   닫기는 머리띠의 ✕ 로(자료는 닫을 때 도면에 저장) · 아래 줄 = [메시지 상자: 지금 단계가 하는 일 + 방금 한 일의 결과] [다음]
        var next = PipeUi.Btn("다음  ▶", "다음 단계로 — ① 불러오기 → ② 검증 · 보정 → ③ 지반고 → ④ → ⑤ INP 생성 (진단용이면 그 뒤 단계까지)", () => Safe(NextStep), true);
        next.MinWidth = 96;
        var msg = new StackPanel();
        msg.Children.Add(_guide); msg.Children.Add(_state);
        var msgBox = new Border { Child = msg, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 12, 0), MinWidth = 320 };
        PipeUi.Shell(this, "관망해석", null, root, msgBox, next);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1204 «작성기를 닫았으면 밖에 수요량 입력한 마크는 없어야 — 계속 남아 있어»] 마커는 작성기 안에서 자리를 보는 용도 → 닫을 때 지운다
        Closed += (_, _) =>
        {
            _gone = true;
            HydroBlink.Stop();
            if (_dead) return;      // 도면이 닫혀서 닫힘 — 쓸 도면이 없다
            try { using (_doc.LockDocument()) { Drain(); if (_modelDirty) { _modelDirty = false; if (_p.ShowInModel) DrawToModel(true); } ReadOptions(); HydroOps.Save(_doc.Database, _p); DrawDemandMarks(eraseOnly: true); } }
            catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 닫을 때 저장 — " + ex); }
        };

        // 칸의 처음 값
        _routes.IsChecked = _p.IncludeRoutes; _routes.Click += (_, _) => Safe(() => { _p.IncludeRoutes = _routes.IsChecked == true; Rebuild(); }, later: true);
        _useRoads.IsChecked = _p.UseRoads; _useRoads.Click += (_, _) => Safe(() => { _p.UseRoads = _useRoads.IsChecked == true; Rebuild(); Go(_step); }, later: true);
        _p.IncludeService = false;      // [JACK 1210] 급수관은 늘 해석에서 뺀다(옛 도면에 켜져 있었어도)
        _service.IsChecked = false; _service.Click += (_, _) => Safe(() => { _p.IncludeService = _service.IsChecked == true; Rebuild(fit: true); Go(_step); }, later: true);
        _join.IsChecked = false; _p.Options.JoinCross = false;
        _diaSplit.Click += (_, _) => Safe(Picture);
        _mode.IsChecked = _p.ShowInModel; _mode.Click += (_, _) => { if (_mode.IsChecked != true) _modelAuto = true; Safe(() => SetMode(_mode.IsChecked == true), later: true); };
        // ★[JACK 1208 «오차범위만 있으면 되고 · 시설물이나 계량기가 관하고 떨어졌을 때 몇 미터까지 관을 탐색할까의 기준을 보정범위로»] 칸의 뜻을 한 가지씩:
        //   오차범위 = 관 끝 오류를 찾는 거리(엔진의 Gap · 처음 값 0.3 m — 1208 실측: 끝끼리 떨어진 54건 = 5 cm 이하 28 · 30 cm~1 m 20 두 무리) ·
        //   보정범위 = 계량기 · 시설물이 붙을 관을 찾는 거리(엔진의 MeterRange · 처음 값 100 m 그대로) · «같은 점» 기준(엔진의 Tol)은 화면에서 빼고 0.01 m(오차범위가 더 작으면 그 값).
        //   옛 처음 값(1 m)으로 저장된 도면은 새 처음 값(0.3 m)으로 연다
        // ★[중간 점검 1209] 전에는 열 때마다 바꿔, 일부러 1.0 으로 둔 값도 말없이 0.3 이 됐다 → 도면마다 한 번만 옮김
        if (!_p.Diag.Extra.ContainsKey("GapMoved")) { if (Math.Abs(_p.Options.Gap - 1.0) < 1e-9) _p.Options.Gap = 0.3; _p.Diag.Extra["GapMoved"] = "1"; }
        // ★[JACK 1210 «디폴트가 오차범위 0.01 · 보정범위 5 m(점 객체가 관에서 삐져나간 거리 · 계량기가 관 끝에서 떨어진 거리) · 독립 관로는 숫자 칸 없이 전체를 그룹으로 목록에»]
        //   도면마다 한 번: 옛 처음 값(0.3 m)이면 0.01 로 · 보정범위는 5 m(해석 때 계량기를 잇는 한도 MeterRange 100 m 는 그대로 — 수요가 빠지지 않게) · 독립 관로는 저절로 안 지움
        if (!_p.Diag.Extra.ContainsKey("Def1210")) { if (Math.Abs(_p.Options.Gap - 0.3) < 1e-9) _p.Options.Gap = 0.01; _p.Options.SnapRange = 5; _p.Diag.Extra["Def1210"] = "1"; }
        _p.Options.IsolatedMax = 0;
        _p.Options.Tol = Math.Min(0.01, _p.Options.Gap);
        _tol.Text = _p.Options.Gap.ToString("0.###", CultureInfo.InvariantCulture); _gap.Text = _p.Options.SnapRange.ToString("0.###", CultureInfo.InvariantCulture); _iso.Text = _p.Options.IsolatedMax.ToString(CultureInfo.InvariantCulture);
        _pMin.Text = _p.Criteria.MinPressure.ToString("0.##", CultureInfo.InvariantCulture); _pMax.Text = _p.Criteria.MaxPressure.ToString("0.##", CultureInfo.InvariantCulture);
        _vMax.Text = _p.Criteria.MaxVelocity.ToString("0.##", CultureInfo.InvariantCulture); _grad.Text = _p.Criteria.MaxGradient.ToString("0.##", CultureInfo.InvariantCulture);
        _depth.Text = _p.Depth.ToString("0.##", CultureInfo.InvariantCulture);
        _cover.IsChecked = _p.UseCover; _depth.IsEnabled = _p.UseCover;
        _cover.Click += (_, _) => Safe(() => { _p.UseCover = _cover.IsChecked == true; _depth.IsEnabled = _p.UseCover; _built = null; Go(2); }, later: true);
        _dem.Tell = (m, w) => Say(m, w);
        _dem.RowPicked += key => _demPick = key;
        _dem.SelectAsked += keys => Safe(() =>
        {
            var pts = new List<P2>();
            foreach (string key in keys) { var m = _p.Meters.FirstOrDefault(q => q.Layer == DemLayer && q.Key == key); if (m != null) pts.Add(m.At); }
            SelectInDrawing(Array.Empty<RawPipe>(), pts);
        });
        // 여러 줄을 고르면 그 수요점들을 모두 고리로(다 들어오게 맞춤)
        _dem.RowsPicked += keys =>
        {
            var pts = new List<P2>();
            foreach (string key in keys) { var m = _p.Meters.FirstOrDefault(q => q.Layer == DemLayer && q.Key == key); if (m != null) pts.Add(m.At); }
            if (pts.Count > 0) _view.FocusPoints(pts, 60);
        };
        _dem.Changed += () => Safe(() =>
        {
            foreach (System.Data.DataRow dr in _dem.Table.Rows)
            {
                var m = _p.Meters.FirstOrDefault(q => q.Layer == DemLayer && q.Key == (dr[0] as string ?? ""));
                if (m != null) { m.Demand = Math.Max(0, NetImport.Number(dr[1] as string ?? "")) / Cmd; m.NoUsage = false; }
            }
            Rebuild();
            _demTitle.Text = DemTitle();
        }, later: true);
        if (_p.Diag.UseFactor is double uf0 && uf0 > 0) _factor.Text = uf0.ToString("0.###", CultureInfo.InvariantCulture);      // ★[중간 점검 1209 W4] 다시 열어도 적용한 계수가 보이게
        _mult.Text = _p.Hydro.DemandMultiplier.ToString("0.###", CultureInfo.InvariantCulture); _rough.Text = _p.Hydro.RoughAll.ToString("0.###", CultureInfo.InvariantCulture);
        if (_p.Hydro.RoughAll <= 0) _rough.Text = _p.Diag.Extra.ContainsKey("RoughPerPipe") ? "0" : "130";      // 조도 보정을 적용한 도면은 관마다의 값(0) 그대로
        _trials.Text = _p.Hydro.Trials.ToString(CultureInfo.InvariantCulture); _acc.Text = _p.Hydro.Accuracy.ToString("0.#######", CultureInfo.InvariantCulture);
        foreach (string u in new[] { "㎥/월", "㎥/일", "L/s" }) _useUnit.Items.Add(u);
        _useUnit.SelectedIndex = 0;
        for (int mo = 1; mo <= 12; mo++) _useMonth.Items.Add(mo + "월");
        {
            // 처음 값 = 지난달(요금 자료는 보통 지난달 것) · 적용한 적이 있으면 그 연 · 월
            var last = DateTime.Now.AddMonths(-1);
            int y0 = last.Year, m0 = last.Month;
            if (_p.Diag.Extra.TryGetValue("UseYm", out string? ym) && ym.Split('-') is { Length: 2 } a && int.TryParse(a[0], out int sy) && int.TryParse(a[1], out int sm) && sm is >= 1 and <= 12) { y0 = sy; m0 = sm; }
            _useYear.Text = y0.ToString(CultureInfo.InvariantCulture); _useMonth.SelectedIndex = m0 - 1;
        }
        _useMonth.SelectionChanged += (_, _) => UseDaysRefresh(); _useUnit.SelectionChanged += (_, _) => UseDaysRefresh(); _useYear.TextChanged += (_, _) => UseDaysRefresh();
        // 사용량 칸 이름에 «8월» 같은 달이 있으면 그 달로 맞춤
        _useVal.SelectionChanged += (_, _) =>
        {
            var mm = System.Text.RegularExpressions.Regex.Match(_useVal.SelectedItem as string ?? "", @"(?<!\d)(1[0-2]|0?[1-9])\s*월");
            if (mm.Success && int.TryParse(mm.Groups[1].Value, out int mo) && mo is >= 1 and <= 12) _useMonth.SelectedIndex = mo - 1;
        };
        foreach (string h in new[] { "H-W", "D-W", "C-M" }) _headloss.Items.Add(h);
        _headloss.SelectedItem = _p.Hydro.Headloss; if (_headloss.SelectedIndex < 0) _headloss.SelectedIndex = 0;
        _headloss.ToolTip = "손실 수두 공식 — H-W(Hazen-Williams · 조도 C) · D-W(Darcy-Weisbach · 조도 mm) · C-M(Chezy-Manning · n)";
        _checkKind.Items.Add("전체");
        foreach (var it in KindItems) _checkKind.Items.Add(it.Name);
        _checkKind.SelectedIndex = 0;
        _checkKind.ToolTip = "목록에 보일 오류 종류 — [자동 보정]도 이 종류만";
        _checkKind.SelectionChanged += (_, _) => Safe(() => { if (_step != 1 || !IsLoaded) return; FilterIssues(); ShowIssues(); Picture(); }, later: true);

        if (!_p.ShowInModel) try { using var trE = _doc.Database.TransactionManager.StartTransaction(); CivilUtil.EraseGroup(_doc.Database, trE, HydroOps.Group); trE.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Rebuild(fit: true);
        Go(0);
        UpdateBanner();
        ModeChanged();
    }

    // ───────────────────────────────────────────────────────── 공통
    /// <summary>아래 메시지 상자의 윗줄 — 지금 단계가 하는 일(단계 단추의 이름 + 풍선 글).</summary>
    private readonly TextBlock _guide = new() { Foreground = PipeUi.Sub, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 2) };

    /// <summary>[다음] — 지금 길(일반 · 진단용)에서 쓰는 단계 가운데 다음 것으로. 아직 못 가는 단계(회색)면 까닭을 알림.</summary>
    private void NextStep()
    {
        bool diag = _p.Mode == HydroNeeds.Diag;
        for (int i = _step + 1; i < _stepBtns.Count; i++)
        {
            if (!diag && i >= DiagFirst) break;
            if (!_stepBtns[i].IsEnabled) { Say($"다음 단계 불가 — 사유: «{_stepBtns[i].Content}» 준비 미완료(앞 단계 수행 필요)", true); return; }
            Go(i);
            return;
        }
        Say("마지막 단계 — 창 닫기 = 오른쪽 위 ✕(자료는 도면에 저장)");
    }

    private void Say(string msg, bool warn = false)
    {
        _state.Text = msg; _state.Foreground = warn ? PipeUi.Warn : PipeUi.Ink;
        try { GroupGate(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        PipeLog.Line("[관망] " + msg);
    }

    /// <summary>
    /// ★[JACK 1209 «원지반 없음 · 도면 지정 안 됨 · 아직 안 넣음 … 말이 너무 많아 — 해당 작업 때만 표현해 주는 한 줄짜리 상태창 · 불러오기 완료 / 실패 - 사유»]
    /// 화면을 그리다 걸린 문제 — 아래 한 줄 상태 줄에만 띄운다. «~ 없음 · 안 넣음» 같이 아직 안 한 것뿐인 글은 띄우지 않는다(한 일의 결과만).
    /// </summary>
    private void Problem(string key, string? text)
    {
        if (string.IsNullOrEmpty(text) || key == "need" || text!.Contains("없음") || text.Contains("안 넣음") || text.Contains("미입력") || text.Contains("미수행") || text.Contains("미지정")) return;
        _state.Text = text; _state.Foreground = PipeUi.Warn;
    }

    /// <summary>창의 단추가 하는 일 — 띄운 채 쓰는 창이라 도면을 잠그고 돈다. 도면에서 명령이 도는 중이면 거절(잠글 수 없다).</summary>
    /// <param name="later">칸의 값을 자료로 옮기는 일(표 · 체크 상자) — 거절되면 모아 두었다가 다음 단추 · 닫을 때 먼저 한다.</param>
    private void Safe(Action run, bool later = false)
    {
        if (_dead) return;
        if (!_modal && !_opening && CmdActive())
        {
            if (later) { _later.Add(run); Say("도면 명령 실행 중 — 변경값은 명령 종료 후 반영", true); }
            else Say("실행 불가 — 사유: 도면 명령 실행 중(Esc 필요)", true);
            return;
        }
        try { using (_doc.LockDocument()) { Drain(); run(); } }
        catch (System.Exception ex) { Say("실행 불가 — 사유: " + ex.Message, true); }
    }

    /// <summary>미뤄 둔 «칸 → 자료» 옮기기를 한다(도면을 잠근 채 부른다).</summary>
    private void Drain()
    {
        if (_later.Count == 0) return;
        var list = _later.ToList(); _later.Clear();
        foreach (var a in list) try { a(); } catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 미뤄 둔 일 — " + ex.Message); }
    }

    /// <summary>도면을 안 건드리는 일(미리보기처럼 창 안 그림만) — 잠그지 않는다.</summary>
    private void Soft(Action run) { try { run(); } catch (System.Exception ex) { Say("실행 불가 — 사유: " + ex.Message, true); } }

    private void ReadOptions()
    {
        _p.Options.Gap = Math.Clamp(Num(_tol, 0.01), 0.001, 20);            // 오차범위 칸 = 관 끝 오류를 찾는 거리
        _p.Options.Tol = Math.Min(0.01, _p.Options.Gap);                  // «같은 점» 기준은 0.01 m 고정(오차범위가 더 작으면 그 값)
        _p.Options.SnapRange = Math.Clamp(Num(_gap, 5), 0, 5000);      // 보정범위 칸 = 점 객체(계량기 · 시설물)가 관에서 떨어져도 되는 거리(검증)
        _p.Options.IsolatedMax = 0;                                      // [JACK 1210] 독립 관로는 저절로 안 지운다(목록에서 덩어리마다 [잇기] · [삭제])
        _p.Options.JoinCross = _join.IsChecked == true;
        _p.Criteria.MinPressure = Num(_pMin, 15); _p.Criteria.MaxPressure = Num(_pMax, 70);
        _p.Criteria.MaxVelocity = Num(_vMax, 3); _p.Criteria.MaxGradient = Math.Max(0, Num(_grad, 0));
        _p.Depth = Math.Clamp(Num(_depth, 1.5), 0, 20);
        _p.UseCover = _cover.IsChecked == true;
        _p.Hydro.Headloss = _headloss.SelectedItem as string ?? "H-W";
        _p.Hydro.DemandMultiplier = Math.Max(0, Num(_mult, 1)); _p.Hydro.RoughAll = Math.Max(0, Num(_rough, 0));
        _p.Hydro.Trials = (int)Math.Clamp(Num(_trials, 100), 1, 10000); _p.Hydro.Accuracy = Math.Clamp(Num(_acc, 0.0001), 1e-8, 0.1);
        ApplyCases();      // 안별 검토가 켜져 있으면 수요 배수 1 · 시간 패턴(위의 값보다 나중에)
    }

    /// <summary>지금 자료로 관망(불러온 관 + 신설 노선)을 다시 모은다. 해석 결과 · 급수관은 버린다(자료가 바뀌었다).</summary>
    private void Rebuild(bool fit = false)
    {
        ReadOptions();
        // 저장된 기존 관망 + 지금의 신설 노선 — 잇기는 사본에서(저장된 기존 관은 그대로)
        var stored = _p.ToRaw();
        var rp = _p.IncludeRoutes ? HydroOps.RoutePipes(_doc.Database) : new List<RawPipe>();
        int nRoute = rp.Count;
        _raw = NetRepair.Join(stored, rp, _p.Options);
        _built = null; _res = null; _verdicts = null; _links = null; _fixCache.Clear();
        // [검토 1208 높음] 관 번호가 바뀌었을 수 있다 — 옛 번호를 가리키는 검증 목록 · 진단 결과는 버린다(엉뚱한 관에 누수를 싣거나 엉뚱한 관을 가리키지 않게)
        _issues = new(); _allIssues = new(); _preview = null; DiagReset();
        FillLayers(nRoute);
        FillNeeds();
        Sums();
        Picture();
        if (fit) _view.Fit();
        if (_p.ShowInModel) ModelLater();
        UpdateBanner();
    }

    private void Sums()
    {
        int noDia = _raw.Pipes.Count(q => q.DiaMm < 1);
        _sumLoad.Text = $"관로 {_raw.Pipes.Count:N0}개({_raw.Pipes.Sum(q => q.Length):N0} m)" + (noDia > 0 ? $" · 관경 미입력 {noDia:N0}개" : "") + $" · 계량기 {_p.Meters.Count:N0}개";
        _sumLoad.Foreground = noDia > 0 ? PipeUi.Warn : PipeUi.Sub;
        Problem("dia", noDia > 0 ? $"관경 미입력 {noDia:N0}개" : null);
        int noUse = _p.Meters.Count(m => m.NoUsage);
        _sumJoin.Text = $"계량기 · 수요점 {_p.Meters.Count:N0}개 · 수요 합 {_p.Meters.Sum(m => m.Demand) * Cmd:N1} ㎥/d" + (noUse > 0 ? $" · 사용량 미입력 {noUse:N0}개" : "") + (_p.Roads.Count > 0 ? $" · 도로 {_p.Roads.Count:N0}줄" : "");
        _sumInp.Text = _p.Sources.Count == 0 ? "" : "공급 점: " + string.Join(" · ", _p.Sources.Select(s => $"{s.Label} H={s.Head:0.#}"));
        _sumInp.Foreground = _p.Sources.Count == 0 ? PipeUi.Warn : PipeUi.Sub;
        var surfs = RouteBuilder.Surfaces(_doc.Database);
        ObjectId cur = CivilUtil.FromHandle(_doc.Database, _p.SurfaceHandle);
        var gl = HydroOps.Field(_doc.Database);
        _sumSurf.Text = (surfs.Count == 0 ? "" : $"지표면 {surfs.Count}개")
            + (gl.CellCount > 0 ? $" · 서버 등고선 {gl.LineCount:N0}가닥" : "");
        _sumSurf.Foreground = PipeUi.Sub;
        _surf.Items.Clear();
        foreach (var (id, name) in surfs) _surf.Items.Add(new ComboBoxItem { Content = name, Tag = CivilUtil.Handle(id) });
        for (int i = 0; i < _surf.Items.Count; i++) if ((string)((ComboBoxItem)_surf.Items[i]).Tag == _p.SurfaceHandle) _surf.SelectedIndex = i;
        if (_surf.SelectedIndex < 0 && _surf.Items.Count > 0) { _surf.SelectedIndex = 0; _p.SurfaceHandle = (string)((ComboBoxItem)_surf.Items[0]).Tag; }
    }

    // ───────────────────────────────────────────────────────── 불러온 목록
    private readonly HashSet<string> _hideLayers = new();      // 뷰에서 끈 묶음(이 창이 열려 있는 동안만)
    /// <summary>
    /// 왼쪽 «좌표계 설정» 칸 — 객체 좌표계(불러온 자료) · 변환 좌표계(도면) · [자동 찾기] [변경] [위성지도].
    /// 하나라도 불러오면 객체 좌표계가 뜬다(.prj · 도면 좌표계 · 없으면 한 번 저절로 찾아봄 — 관이 도로에 얹히는 원점).
    /// </summary>
    private void FillCs()
    {
        _csHost.Children.Clear();
        bool any = _p.Pipes.Count > 0 || _p.Meters.Count > 0 || _p.Layers.Count > 0;
        if (!any) { _csHost.Children.Add(PipeUi.Note("레이어를 하나라도 불러오면 표시")); return; }
        // 좌표계를 모르면(도면 좌표계 없음 · 자료 좌표계도 안 고름) 한 번 저절로 찾아본다 — 관을 불러온 뒤
        if (!_csTried && !PipeLog.Headless && _p.Pipes.Count > 0 && _p.Epsg == 0 && HydroOps.DrawingEpsg(_doc.Database) == 0)
        {
            _csTried = true;
            Safe(() => { using (new BusyBar(this, "좌표계 찾는 중")) { try { GuessCs(); } catch (System.Exception ex) { _csNote = "좌표계 자동 탐색 불가 — 사유: " + ex.Message; } } FillCs(); }, later: true);
        }
        int deNow = HydroOps.DrawingEpsg(_doc.Database);
        int dataNow = HydroOps.EpsgFor(_doc.Database, _p, out _);
        bool csLost = _csNote.Contains("탐색 실패") || _csNote.Contains("탐색 불가"), csUnsure = _csNote.Contains("불확실");
        int csCut = _csNote.IndexOf(" → ", StringComparison.Ordinal);
        string csShow = csLost ? "" : csCut >= 0 ? _csNote[..csCut] : _csNote;
        var csText = new TextBlock
        {
            Text = "객체 좌표계  " + HydroOps.EpsgName(dataNow) + "\n변환 좌표계  " + (deNow != 0 ? HydroOps.EpsgName(deNow) : "—(도면 좌표계 미지정)"),
            Foreground = PipeUi.Ink, FontSize = 12, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap,
        };
        var csAuto = new TextBlock { Text = csLost ? "좌표계 미확인 — [위성지도] 확인 후 [변경]" : csShow, Foreground = csUnsure || csLost ? PipeUi.Warn : PipeUi.Sub, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2), Visibility = csShow.Length > 0 || csLost ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed };
        _csHost.Children.Add(csText);
        _csHost.Children.Add(Row(
            B("자동 찾기", "좌표계를 찾아봄 — 관이 도로를 따라 묻힌 것을 써서, 원점 12가지 가운데 관이 도로에 가장 잘 얹히는 것을 고름(.prj 가 없어도). 확실하면 바로 적용", () => { GuessCs(); Go(_step); }),
            B("변경", "좌표계 — ① 변환 좌표계(도면 · 기준) ② 객체 좌표계(불러온 자료) · 다르면 좌표 변환", () =>
            {
                var r = EpaGlWindow.ShowIt(_doc.Database, _p, new List<(P2, double)>(), _p.Pipes.Count > 0);
                if (r == null) return;
                int csBefore = HydroOps.EpsgFor(_doc.Database, _p, out _);
                bool moved = false;      // 좌표를 실제로 옮겼으면 받아 둔 도로도 함께 옮겨졌다(Reproject · ShiftAll)
                if (r.DrawingEpsg != 0) try { Autodesk.Gis.Map.CoordinateSystem.AcMapCoordsysCore.SetCoordinateSystem(HydroOps.CsCodeOf(r.DrawingEpsg), _doc.Database); } catch (System.Exception ex) { Say("도면 좌표계 지정 실패 — 사유: " + ex.Message, true); }
                int de = HydroOps.DrawingEpsg(_doc.Database);
                if (r.DataEpsg != 0 && r.Convert && de != 0)
                {
                    string err = HydroOps.Reproject(_doc.Database, _p, r.DataEpsg, de);
                    if (err.Length > 0) { Say("좌표 변환 실패 — 사유: " + err, true); HydroOps.SetEpsg(_doc.Database, _p, r.DataEpsg); }
                    else moved = true;
                }
                else HydroOps.SetEpsg(_doc.Database, _p, r.DataEpsg);
                // 같은 값으로 [확인]하거나 좌표를 함께 옮겼으면 도로는 맞다 — 좌표계만 바뀌었을 때만 버린다
                if (!moved && HydroOps.EpsgFor(_doc.Database, _p, out _) != csBefore) RoadsStale();
                HydroOps.ClearField(_doc.Database);
                SatOff();
                Rebuild(fit: true); Build(); Go(_step);
            }),
            B("위성지도", "불러온 것 전체 범위에 위성지도를 깖(뷰가 꺼져 있으면 켬) — 관이 도로 위에 얹히면 좌표계가 맞는 것(확대한 뒤 다시 누르면 그 자리를 더 자세히 · 한 번 더 누르면 끔)", SatCheck)));
        _csHost.Children.Add(csAuto);
    }

    private void FillLayers(int nRoute)
    {
        FillCs();
        _layers.Children.Clear();
        void Line(string name, string info, Color color, string layer, string extra = "")
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
            // ★[JACK 1211 스샷 «급수관 자동 생성 때 가져온 목록들도 앞에 보기 단추 — 디폴트는 꺼진 것으로»] 도로 · 도로 경계 · 건물 경계 · 임목지 = 보기 칸(처음엔 꺼짐) ·
            //   자동 작성한 급수관 = 보기 칸(처음엔 켜짐)
            if (extra.Length > 0)
            {
                var seeX = new CheckBox { IsChecked = _showExtra.Contains(extra), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "뷰에서 보기" };
                seeX.Click += (_, e) => { e.Handled = true; if (seeX.IsChecked == true) _showExtra.Add(extra); else _showExtra.Remove(extra); Safe(Picture); };
                DockPanel.SetDock(seeX, Dock.Left); g.Children.Add(seeX);
            }
            // ★[JACK 1210 «불러온 목록 앞에 체크박스 — 누르면 뷰에서 보기를 껐다 켰다»] 묶음마다 뷰 표시 켬 · 끔(자료는 그대로 — 보기만)
            if (layer.Length > 0)
            {
                var see = new CheckBox { IsChecked = !_hideLayers.Contains(layer), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "뷰에서 보기" };
                see.Click += (_, e) => { e.Handled = true; if (see.IsChecked == true) _hideLayers.Remove(layer); else _hideLayers.Add(layer); Safe(Picture); };
                see.PreviewMouseLeftButtonUp += (_, e) => { };      // (줄 고르기는 아래 MouseLeftButtonUp — 체크 칸에서 온 것은 거기서 거름)
                DockPanel.SetDock(see, Dock.Left); g.Children.Add(see);
            }
            var chip = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(color), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(chip, Dock.Left); g.Children.Add(chip);
            if (layer.Length > 0)
            {
                var x = new Button { Content = "✕", Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 10, ToolTip = "이 레이어를 지움" };
                x.Click += (_, e) => { e.Handled = true; Safe(() => RemoveLayer(layer)); };
                DockPanel.SetDock(x, Dock.Right); g.Children.Add(x);
            }
            var t = new StackPanel();
            t.Children.Add(new TextBlock { Text = name, Foreground = PipeUi.Ink, FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            t.Children.Add(new TextBlock { Text = info, Foreground = PipeUi.Sub, FontSize = 10.5 });
            g.Children.Add(t);
            var row = new Border { Child = g, Padding = new Thickness(8, 6, 6, 6), Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(7), BorderBrush = layer.Length > 0 && layer == _pickLayer ? PipeUi.Accent : PipeUi.Line, BorderThickness = new Thickness(1), Background = PipeUi.Field, Cursor = layer.Length > 0 ? Cursors.Hand : Cursors.Arrow };
            if (layer.Length > 0) row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject src && FindUp<CheckBox>(src) != null) return; Safe(() => { _pickLayer = layer; FillLayers(nRoute); FillNeeds(); Go(0); }); };
            _layers.Children.Add(row);
        }
        foreach (var l in _p.Layers)
        {
            if (l.Kind == "시설") Line(l.Name + "(" + l.Use + ")", $"{_p.Facilities.Count(f => f.Layer == l.Name):N0}개", HydroNeeds.ColorOf(l.KeyField), l.Name);
            else if (l.Kind == "블록") { var zs = _p.Zones.Where(z => z.Layer == l.Name).ToList(); int open = zs.Count(z => !ZoneClosed(z)); Line(l.Name + "(블록경계)", $"{zs.Count:N0}개" + (open > 0 ? $" · 미폐합 {open:N0}개" : " · 전체 폐합"), HydroNeeds.ColorOf("BLOCK"), l.Name); }
            else if (l.Kind == "계량기") Line(l.Name, $"계량기 {_p.Meters.Count(m => m.Layer == l.Name):N0}개" + (l.KeyField.Length > 0 ? " · " + l.KeyField : ""), Color.FromRgb(0x9A, 0xA6, 0xAE), l.Name);
            else { var ps = _p.Pipes.Where(q => q.Layer == l.Name).ToList(); Line(l.Name + (l.Use.Length > 0 ? "(" + (l.UseField.Length > 0 ? string.Join(" · ", ps.Select(q => q.Props.TryGetValue(DbfKey + UseCol, out var u) && !string.IsNullOrEmpty(u) ? u : l.Use).Distinct().OrderBy(u => Array.FindIndex(HydroLayerAsk.Uses, x => x.Use == u))) : l.Use) + ")" : ""), $"{(l.Use.Length > 0 ? "관로" : l.Service ? "급수관" : l.Kind)} {ps.Count:N0}개 · {ps.Sum(q => q.Length):N0} m" + (l.DiaField.Length > 0 ? " · " + l.DiaField : ""), Color.FromRgb(0x3F, 0xD0, 0x7A), l.Name); }
        }
        int loose = _p.Pipes.Count(q => _p.Layers.All(l => l.Name != q.Layer));
        if (loose > 0) Line("(기입력 관로)", $"관로 {loose:N0}개", Color.FromRgb(0x80, 0x88, 0x90), "");
        if (nRoute > 0) Line("신설 노선", $"노선 {nRoute}개", Color.FromRgb(0x4F, 0x8C, 0xFF), "");
        // ★[JACK 1211 «수행되면 불러온 목록에 SAA005(자동작성)으로 — SHP 나 도면으로 가져오면 SAA005 라고만»]
        if (ServiceMade) Line("SAA005(자동작성)", $"급수관 · 계량기 {_links?.Count ?? 0:N0}개 연결", Color.FromRgb(0xE6, 0xC8, 0x27), "", "@자동");
        if (_p.Roads.Count > 0) Line("도로", $"{_p.Roads.Count:N0}줄", Color.FromRgb(0x5A, 0x62, 0x68), "", "@도로");
        // [JACK 1211 «레이어 목록에 건물경계는 없는 것 같아서»] 받아 둔 도로 경계 · 건물 경계도 목록에(급수관이 피해 가는 데만 씀 — 뷰에는 안 그림)
        if (_p.RoadAreas.Count > 0) Line("도로 경계", $"{_p.RoadAreas.Count:N0}면", Color.FromRgb(0x5A, 0x62, 0x68), "", "@도로경계");
        if (_p.Buildings.Count > 0) Line("건물 경계", $"{_p.Buildings.Count:N0}면 · 급수관 회피용", Color.FromRgb(0x5A, 0x62, 0x68), "", "@건물");
        if (_p.Forests.Count > 0) Line("임목지(임상도)", $"{_p.Forests.Count:N0}면 · 급수관 회피용", Color.FromRgb(0x4E, 0x7A, 0x52), "", "@임목지");
        if (_layers.Children.Count == 0) _layers.Children.Add(PipeUi.Note("해당 없음"));
    }

    private static bool ZoneClosed(HydroZone z) => z.Pts.Count >= 4 && RawPipe.DistPublic(z.Pts[0], z.Pts[^1]) <= 0.01;

    /// <summary>단계 띠 — 진단 길이면 고른 그룹의 단계 단추만 보이고, 그 그룹 단추의 테두리가 아래 상자와 이어진다. 일반 길이면 ①~⑤ 만(그룹 단추 없음).</summary>
    private void SetGroup(int g)
    {
        bool diag = _p.Mode == HydroNeeds.Diag;
        _grpRow.Visibility = diag ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        for (int i = 0; i < _stepBtns.Count; i++)
            _stepBtns[i].Visibility = (diag ? GroupOf(i) == g : i < DiagFirst) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        for (int i = 0; i < _grpTabs.Count; i++)
        {
            _grpBtns[i].Foreground = i == g ? PipeUi.Accent : PipeUi.Ink;
        }
        _grp = g;
        GroupGate();
        _barBox.Padding = diag ? new Thickness(7, 7, 1, 7) : new Thickness(0);
        // 상자가 고른 그룹 단추보다 짧으면 단추 오른쪽 끝까지는 늘린다(테두리가 끊겨 보이지 않게)
        _barBox.MinWidth = diag ? BoxW : 0;
        Dispatcher.BeginInvoke(new Action(() => { try { } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } DrawGroupLine(); }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// ★[JACK 1209 «누수 모델링 · 관망 진단은 앞 작업이 수행되지 않으면 비활성화»] 누수 모델링 = 관이 있고 공급 점이 있음(①~⑤) ·
    /// 관망 진단 = 거기에 구역 유입유량을 넣었거나 누수량 분석을 함(⑥⑦). 작업이 끝날 때마다(Say) 다시 잰다.
    /// </summary>
    private void GroupGate()
    {
        if (_grpBtns.Count < 3) return;
        bool net = _p.Pipes.Count > 0 && _p.Sources.Count > 0;
        bool leak = net && (_dleak != null || _p.Diag.Zones.Values.Any(z => z.InflowMonth > 0));
        _grpBtns[1].IsEnabled = net; _grpBtns[2].IsEnabled = leak;
        _grpBtns[1].Opacity = net ? 1 : 0.45; _grpBtns[2].Opacity = leak ? 1 : 0.45;
    }

    private void DrawGroupLine()
    {
        try
        {
            if (_p.Mode != HydroNeeds.Diag || !_grpHost.IsLoaded || _barBox.ActualWidth < 1) { _grpLine.Data = null; return; }
            var tab = _grpTabs[_grp];
            var t0 = tab.TranslatePoint(new Point(0, 0), _grpHost);
            var b0 = _barBox.TranslatePoint(new Point(0, 0), _grpHost);
            const double r = 9;
            double tx1 = t0.X + 1, ty1 = t0.Y + 1, tx2 = t0.X + tab.ActualWidth - 1;
            double bx1 = b0.X + 1, by1 = b0.Y + 1, bx2 = b0.X + _barBox.ActualWidth - 1, by2 = b0.Y + _barBox.ActualHeight - 1;
            bool stepR = bx2 - tx2 > 2 * r, stepL = tx1 - bx1 > 2 * r;
            if (!stepR) bx2 = tx2;
            if (!stepL) tx1 = bx1;
            var sz = new Size(r, r);
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(tx1 + r, ty1), false, true);
                c.LineTo(new Point(tx2 - r, ty1), true, true);
                c.ArcTo(new Point(tx2, ty1 + r), sz, 0, false, SweepDirection.Clockwise, true, true);
                if (stepR)
                {
                    c.LineTo(new Point(tx2, by1 - r), true, true);
                    c.ArcTo(new Point(tx2 + r, by1), sz, 0, false, SweepDirection.Counterclockwise, true, true);
                    c.LineTo(new Point(bx2 - r, by1), true, true);
                    c.ArcTo(new Point(bx2, by1 + r), sz, 0, false, SweepDirection.Clockwise, true, true);
                }
                c.LineTo(new Point(bx2, by2 - r), true, true);
                c.ArcTo(new Point(bx2 - r, by2), sz, 0, false, SweepDirection.Clockwise, true, true);
                c.LineTo(new Point(bx1 + r, by2), true, true);
                c.ArcTo(new Point(bx1, by2 - r), sz, 0, false, SweepDirection.Clockwise, true, true);
                if (stepL)
                {
                    c.LineTo(new Point(bx1, by1 + r), true, true);
                    c.ArcTo(new Point(bx1 + r, by1), sz, 0, false, SweepDirection.Clockwise, true, true);
                    c.LineTo(new Point(tx1 - r, by1), true, true);
                    c.ArcTo(new Point(tx1, by1 - r), sz, 0, false, SweepDirection.Counterclockwise, true, true);
                }
                c.LineTo(new Point(tx1, ty1 + r), true, true);
                c.ArcTo(new Point(tx1 + r, ty1), sz, 0, false, SweepDirection.Clockwise, true, true);
            }
            geo.Freeze();
            _grpLine.Data = geo;
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 그룹 테두리 — " + ex.Message); }
    }

    /// <summary>길이 바뀌었다 — 위쪽 단추 글 · 진단 단계 안내 · 준비물을 다시.</summary>
    private void ModeChanged()
    {
        bool diag = _p.Mode == HydroNeeds.Diag;
        _modeBtn.Content = HydroNeeds.ModeName(_p.Mode) + "  ▾";
        _diagHint.Text = "";
        if (!diag && _step >= DiagFirst) Go(0);
        SetGroup(GroupOf(_step));
        FillNeeds();
    }

    private static readonly SolidColorBrush NeedRed = new(Color.FromRgb(0xFF, 0x5A, 0x50)), NeedGreen = new(Color.FromRgb(0x3F, 0xD0, 0x7A)), NeedBlue = new(Color.FromRgb(0x4A, 0xA3, 0xFF));
    private static T? FindUp<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    /// <summary>준비물 한 가지로 불러온 묶음(«불러온 목록»의 이름)들.</summary>
    private List<string> NeedLayers(string key) => key switch
    {
        // [JACK 1210 «송배수관로는 안 돼»] 도면에서 고른 선 묶음(Kind «도면»)도 관 묶음 · 차례 = «불러온 목록»의 위에서부터
        "PIPE" => _p.Layers.Where(l => l.Kind is "관" or "도면" && !l.Service).Select(l => l.Name).ToList(),
        "SERVICE" => _p.Layers.Where(l => l.Kind is "관" or "도면" && l.Service).Select(l => l.Name).ToList(),
        "METER" => _p.Layers.Where(l => l.Kind == "계량기").Select(l => l.Name).ToList(),
        "BLOCK" => _p.Layers.Where(l => l.Kind == "블록").Select(l => l.Name).ToList(),
        _ => _p.Facilities.Where(f => f.Kind == key).Select(f => f.Layer).Distinct().Where(n => _p.Layers.Any(l => l.Name == n)).ToList(),
    };

    private int NeedCount(string key) => key switch
    {
        "PIPE" => _raw.Pipes.Count(q => !_p.Layers.Any(l => l.Service && l.Name == q.Layer)),      // [검토 1208] 신설 노선의 관도 셈(설계 도면에서 «관 없음»으로 뜨지 않게)
        "SERVICE" => _p.Pipes.Count(q => _p.Layers.Any(l => l.Service && l.Name == q.Layer)),
        "METER" => _p.Meters.Count(m => m.Layer != DemLayer),
        "BLOCK" => _p.Zones.Count,
        _ => _p.Facilities.Count(f => f.Kind == key),
    };

    /// <summary>
    /// ★[JACK 1208 «어떤 경우에 어떤 SHP 나 DWG 에서 객체를 선택해야 할지를 친절히 제시» · «1원칙 = 직관적이고 쉬워야»] 준비물 — 고른 길에 필요한 것만,
    /// 줄마다: 넣었는지(초록 · 없음 = 필수면 빨강) · 이름 · 필수/권장/선택 · 개수 · [SHP] [도면]. 마우스를 올리면 왜 필요한지와 없을 때 어떻게 되는지.
    /// </summary>
    private void FillNeeds()
    {
        _needs.Children.Clear();
        string mode = _p.Mode == HydroNeeds.Diag ? HydroNeeds.Diag : HydroNeeds.Gen;
        bool shp = EpaMode.Standalone;      // ★[JACK 1203 «관로설계 때는 SHP 가져오기 단추는 없애»] 설계 도면에서는 도면에서 고르기만
        if (shp)
        {
            var many = B("SHP 일괄 입력","SHP 파일을 여러 개 골라 한 번에 — 파일 이름(SAA004 · SAA005 · SA122 · SA114 …)으로 무엇인지 저절로 알아봄", LoadMany, true);
            many.HorizontalAlignment = HorizontalAlignment.Stretch; many.Margin = new Thickness(0, 0, 0, 8);
            _needs.Children.Add(many);
        }
        var missing = new List<string>();
        foreach (var n in HydroNeeds.All)
        {
            int level = HydroNeeds.LevelOf(n, mode);
            if (level == 0 || n.Key == "BLOCK" || n.Key == "RESV") continue;      // ★[JACK 1209 «배수지도 필수 아님 — INP 생성 단계에서 SHP 로 가져오든지 찍어서 지정»]      // ★[JACK 1209] 블록경계는 처음부터 가져오지 않는다 — ⑥ 구역분할에서 가져오거나 그림
            int count = NeedCount(n.Key);
            string extra = "";
            if (n.Key == "METER" && count == 0 && DemPoints().Any()) extra = $"수요점 {DemPoints().Count():N0}개";
            if (n.Key == "RESV" && count == 0 && _p.Sources.Count > 0) extra = $"공급 점 {_p.Sources.Count:N0}개(지정)";
            bool have = count > 0 || extra.Length > 0;
            if (!have && level == 3) missing.Add(HydroNeeds.Short(n.Key));
            // ★[JACK 1209 «필수랑 점이랑 너무 복잡해 하나로 통일»] 점을 없애고 글자 하나로 — 필수(빨강) · 권장 · 진단용(회색) · 불러오면 초록
            string tag = level == 3 ? "필수" : n.GenLevel > 0 ? "권장" : "진단용";
            // ★[JACK 1210 «필수는 빨강 · 권장은 초록 · 진단용은 파란색»]
            Brush tagInk = level == 3 ? NeedRed : n.GenLevel > 0 ? NeedGreen : NeedBlue;
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top,
                Background = have ? new SolidColorBrush(Color.FromRgb(0x3F, 0xD0, 0x7A)) : new SolidColorBrush(Color.FromRgb(0xFF, 0x4A, 0x40)) };
            var text = new StackPanel();
            var head = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            head.Inlines.Add(new System.Windows.Documents.Run(HydroNeeds.Short(n.Key)) { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold });
            head.Inlines.Add(new System.Windows.Documents.Run("  " + tag) { Foreground = tagInk, FontSize = 10.5 });
            text.Children.Add(head);
            text.Children.Add(new TextBlock { Text = (n.Key == "PIPE" ? "SAA004, SAA003, SAA002" : n.File) + (have ? " · " + (count > 0 ? $"{count:N0}개" : extra) : ""), Foreground = have ? PipeUi.Accent : PipeUi.Sub, FontSize = 10.5 });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // ★[JACK 1210 «SHP · 도면 단추를 체크 표시 있는 단추로 — 어떤 방식으로 가져왔는지에 따라 그 단추에 체크»] 가져온 방식의 단추 = 초록 체크 + 짙은 초록 바탕 · 아니면 회색 체크
            var got = _p.Layers.Where(l => NeedLayers(n.Key).Contains(l.Name)).ToList();
            bool byShp = got.Any(l => l.Path.Length > 0), byDwg = got.Any(l => l.Path.Length == 0);
            Button Checked(Button bt, string t, bool on)
            {
                var tb = new TextBlock();
                tb.Inlines.Add(new System.Windows.Documents.Run("✓ ") { Foreground = on ? MarkOn : PipeUi.Sub, FontWeight = FontWeights.Bold });
                tb.Inlines.Add(new System.Windows.Documents.Run(t));
                bt.Content = tb;
                if (on) bt.Loaded += (_, _) => { try { if (bt.Template?.FindName("bd", bt) is Border bd) { bd.Background = MarkOnBack; bd.BorderBrush = MarkOn; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
                return bt;
            }
            Button Small(string t, string tip, Action run) { var bt = new Button { Content = t, Height = 22, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(4, 0, 0, 0), FontSize = 11, ToolTip = tip }; bt.Click += (_, _) => Safe(run); return bt; }
            var need = n;
            // ★[JACK 1211 «급수관의 SHP 단추 앞에 급수관만 자동 단추 — 누르면 작업 팝업»]
            if (need.Key == "SERVICE") btns.Children.Add(Checked(Small("자동", "급수관 자료가 없을 때 — 계량기에서 배수관까지 급수관을 자동으로 작성", ServicePopup), "자동", ServiceMade));
            btns.Children.Add(Checked(Small("SHP", $"{need.Name} SHP 파일({need.File})을 고름", () => LoadNeed(need, null)), "SHP", byShp));
            btns.Children.Add(Checked(Small("도면", need.Line ? $"도면에서 {need.Name}의 선을 고름" : $"도면에서 {need.Name}의 점 · 블록 · 원을 고름", () => PickNeed(need)), "도면", byDwg));
            // ★[JACK 1209 «블록경계를 가져오면 그걸로 쓰고, 안 가져오면 그릴 수 있게»]
            if (need.Key == "BLOCK") btns.Children.Add(Small("작성", "도면에 점을 찍어 블록경계를 그림", DrawZone));
            var g = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left); g.Children.Add(dot);
            DockPanel.SetDock(btns, Dock.Right); g.Children.Add(btns);
            g.Children.Add(text);
            var needRow = new Border { Child = g, Padding = new Thickness(2, 4, 0, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5), Background = Brushes.Transparent,
                ToolTip = $"{need.Name}({need.File})\n쓰임: {need.Why}\n없으면: {need.Without}" };
            // ★[JACK 1210 «위 레이어에서도 불러온 게 있다면 아래 불러온 목록처럼 누르면 해당 내용 표시»] 불러온 묶음이 있는 줄은 누르면 그 묶음을 고른 것과 같게
            //   (묶음이 여럿이면 누를 때마다 다음 묶음)
            var mine = NeedLayers(need.Key);
            // 묶음은 없지만 관이 있는 경우(신설 노선의 관뿐) — 누르면 «전체» 표(DBF 속성편집기)로
            bool allOnly = mine.Count == 0 && need.Key == "PIPE" && count > 0;
            if (allOnly)
            {
                needRow.Cursor = Cursors.Hand;
                needRow.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject src && FindUp<Button>(src) != null) return;
                    PipeLog.Line("[관망] 레이어 줄 누름 — 송·배수관로(묶음 없음 → 전체 표)");
                    Safe(() => { _pickLayer = ""; FillLayers(_raw.Pipes.Count(q => q.Source == HydroProject.RouteSource)); FillNeeds(); Go(0); });
                };
            }
            if (mine.Count > 0)
            {
                needRow.Cursor = Cursors.Hand;
                if (mine.Contains(_pickLayer)) { needRow.Background = PipeUi.Tint; needRow.BorderBrush = PipeUi.Accent; needRow.BorderThickness = new Thickness(3, 0, 0, 0.5); }
                needRow.MouseEnter += (_, _) => { if (!mine.Contains(_pickLayer)) needRow.Background = PipeUi.Tint; };
                needRow.MouseLeave += (_, _) => { if (!mine.Contains(_pickLayer)) needRow.Background = Brushes.Transparent; };
                needRow.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is DependencyObject src && FindUp<Button>(src) != null) return;      // [SHP] [도면] 단추를 누른 것
                    // 지금 고른 것이 이 종류의 묶음이 아니면 «불러온 목록»에서 가장 위의 것 · 이미 이 종류면 다음 것(하나뿐이면 그대로 — 표만 다시)
                    PipeLog.Line($"[관망] 레이어 줄 누름 — {need.Key} · 묶음 {mine.Count}개({string.Join(", ", mine.Take(5))}) · 지금 «{_pickLayer}» · 단계 {_step + 1}");
                    Safe(() => { int at = mine.IndexOf(_pickLayer); _pickLayer = mine[(at + 1) % mine.Count]; FillLayers(_raw.Pipes.Count(q => q.Source == HydroProject.RouteSource)); FillNeeds(); Go(0); });
                };
            }
            _needs.Children.Add(needRow);
        }
        Problem("need", missing.Count > 0 ? "필수 미입력: " + string.Join(" · ", missing) : null);
    }

    /// <summary>준비물 한 가지를 SHP 에서 — 관 · 급수관은 속성 짝짓기 창 · 계량기는 수용가번호 열 · 그 밖의 점 시설과 블록경계는 속성째로.</summary>
    private void LoadNeed(HydroNeeds.Need n, string? given)
    {
        if (n.Key == "PIPE") { LoadPipeShp(given, null); return; }
        if (n.Key == "SERVICE") { LoadPipeShp(given, "급수관"); return; }
        if (n.Key == "METER") { LoadMeterShp(given); return; }
        string? path = given ?? OpenFile($"{n.Name} SHP({n.File})", "SHP (*.shp)|*.shp");
        if (path == null) return;
        if (_p.Layers.Any(l => string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase))) { Say($"불러오기 제외 — 사유: 기입력 파일 «{System.IO.Path.GetFileName(path)}»", true); return; }
        var shp = ShapeFile.Read(path, 2000000);
        if (shp.IsLine != n.Line) { Say($"불러오기 실패 — 사유: «{System.IO.Path.GetFileName(path)}» {(n.Line ? "선" : "점")} SHP 아님", true); return; }
        string name = UniqueLayer(System.IO.Path.GetFileNameWithoutExtension(path));
        if (n.Key == "BLOCK")
        {
            int ni = shp.Fields.FindIndex(f => f.Contains("블록명")); if (ni < 0) ni = shp.Fields.FindIndex(f => f.Contains("블록"));
            int k = 0, open = 0;
            foreach (var rec in shp.Records)
                // [검토 1208] 면 SHP 는 줄마다 바깥 고리(첫 조각)만 — 구멍 · 딸린 조각이 블록으로 세지 않게
                foreach (var part in rec.Parts.Take(1))
                {
                    var pts = part.Select(q => new P2(q.X, q.Y)).ToList();
                    if (pts.Count < 2) continue;
                    var z = new HydroZone { Layer = name, Name = ni >= 0 && ni < rec.Attr.Length && rec.Attr[ni].Trim().Length > 0 ? rec.Attr[ni].Trim() : "블록" + (k + 1), Pts = pts, Props = PropsOf(shp, rec) };
                    _p.Zones.Add(z); k++; if (!ZoneClosed(z)) open++;
                }
            _p.Layers.Add(new HydroLayer { Name = name, Path = path, Kind = "블록", Use = n.Name, KeyField = n.Key });
            Rebuild(fit: _p.Pipes.Count == 0); Go(_step);
            string prjB = PrjMismatch(path); Say($"블록경계 불러오기 완료 · {k:N0}개" + (open > 0 ? $" · 미폐합 {open:N0}개" : "") + prjB, open > 0 || prjB.Length > 0);
            return;
        }
        int cnt = 0, same = 0;
        var seen = new HashSet<(long, long)>(_p.Facilities.Where(f => f.Kind == n.Key).Select(f => ((long)Math.Round(f.X * 1000), (long)Math.Round(f.Y * 1000))));
        foreach (var rec in shp.Records)
        {
            if (rec.Parts.Count == 0 || rec.Parts[0].Count == 0) continue;
            var q = rec.Parts[0][0];
            if (!seen.Add(((long)Math.Round(q.X * 1000), (long)Math.Round(q.Y * 1000)))) { same++; continue; }      // 같은 자리의 같은 시설은 한 번만
            _p.Facilities.Add(new HydroFacility { Layer = name, Kind = n.Key, X = q.X, Y = q.Y, Props = PropsOf(shp, rec) }); cnt++;
        }
        if (cnt == 0) { Say($"불러오기 실패 — 사유: «{System.IO.Path.GetFileName(path)}» 점 객체 미포함" + (same > 0 ? $"(중복 위치 {same:N0}개)" : ""), true); return; }
        _p.Layers.Add(new HydroLayer { Name = name, Path = path, Kind = "시설", Use = n.Name, KeyField = n.Key });
        int srcShp = n.Key == "RESV" ? ResvToSources(name) : 0;
        Rebuild(fit: _p.Pipes.Count == 0); Go(_step);
        if (srcShp > 0) { string prjS = PrjMismatch(path); Say($"불러오기 완료 · «{name}({n.Name})» {cnt:N0}개 · 공급 점 {srcShp:N0}개 지정(⑤ 목록표에 LWL 입력 필요)" + prjS, prjS.Length > 0); return; }      // ★[중간 점검 1209 독립 검토 4] 배수지 SHP 도 좌표계 견줌
        string prjM = PrjMismatch(path);
        Say($"불러오기 완료 · «{name}({n.Name})» {cnt:N0}개 · 속성 {shp.Fields.Count}개" + prjM, prjM.Length > 0);
    }

    /// <summary>
    /// ★[중간 점검 1209] 첫 관 SHP 만 .prj 를 봐서, 다른 원점(5181 ↔ 5186)의 계량기 · 시설 · 블록 · 둘째 관 SHP 가 말없이 섞여 수십~100 km 밖에 놓였다
    /// → 불러올 때마다 견주어 알린다(좌표는 바꾸지 않음). 같거나 .prj 가 없으면 빈 글.
    /// </summary>
    private string PrjMismatch(string path)
    {
        try
        {
            string prj = System.IO.Path.ChangeExtension(path, ".prj");
            if (!File.Exists(prj)) return "";
            int pe = HydroOps.EpsgOfPrj(File.ReadAllText(prj));
            if (pe == 0) return "";
            int now = HydroOps.EpsgFor(_doc.Database, _p, out _);
            return pe == now ? "" : $" · ⚠ 좌표계 {HydroOps.EpsgName(pe)}(.prj) — 관망 {HydroOps.EpsgName(now)}과 다름(원점이 다르면 수십~100 km 어긋남 · 같은 좌표계 SHP 로)";
        }
        catch (System.Exception ex) { PipeLog.Swallow(ex); return ""; }
    }

    private static Dictionary<string, string> PropsOf(ShapeFile shp, ShapeRec rec)
    {
        var d = new Dictionary<string, string>();
        for (int i = 0; i < shp.Fields.Count && i < rec.Attr.Length; i++) { string v = (rec.Attr[i] ?? "").Trim(); if (v.Length > 0 && v.Length <= 60 && HydroNeeds.Keep(shp.Fields[i])) d[shp.Fields[i]] = v; }
        return d;
    }

    /// <summary>
    /// ★[JACK 1208 «친절히 제시해 주는 쉬운 프로그램»] SHP 여러 개를 한 번에 — 파일 이름으로 무엇인지 알아보고 차례로 넣는다(관은 속성 짝짓기 창이 파일마다 뜬다).
    /// 표고점 · 등고선은 서버에서 가져오므로 건너뛰고, 못 알아본 파일은 이름을 알려 준다(그 줄의 [SHP] 단추로).
    /// </summary>
    private void LoadMany()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "SHP 일괄 입력 — 다중 선택(Ctrl · Shift)", Filter = "SHP (*.shp)|*.shp", Multiselect = true };
        if (d.ShowDialog() != true) return;
        var done = new List<string>(); var unknown = new List<string>(); var skipped = new List<string>(); var warns = new List<string>();
        // 관 먼저(뼈대) → 급수관 → 계량기 → 나머지
        string[] order = { "PIPE", "SERVICE", "METER", "RESV", "BLOCK", "FLOW", "LEAK", "VALVE", "CP", "CQ" };
        var files = d.FileNames.Select(f => (Path: f, Key: HydroNeeds.Classify(System.IO.Path.GetFileNameWithoutExtension(f)))).ToList();
        foreach (var f in files.Where(f => f.Key.Length == 0)) unknown.Add(System.IO.Path.GetFileName(f.Path));
        foreach (var f in files.Where(f => f.Key == "ELEV")) skipped.Add(System.IO.Path.GetFileName(f.Path));
        foreach (string key in order)
            foreach (var f in files.Where(f => f.Key == key))
            {
                if (_p.Layers.Any(l => string.Equals(l.Path, f.Path, StringComparison.OrdinalIgnoreCase))) { skipped.Add(System.IO.Path.GetFileName(f.Path) + "(기입력)"); continue; }
                // [검토 1208] 실제로 들어갔을 때만 «넣음»(짝짓기 창 취소 · 점/선 거절은 레이어가 안 늘어남) · 파일마다의 경고(좌표계 다름 · 관경 없음 …)는 모아서 끝에
                int had = _p.Layers.Count;
                try { LoadNeed(HydroNeeds.Of(key)!, f.Path); }
                catch (System.Exception ex) { unknown.Add(System.IO.Path.GetFileName(f.Path) + "(" + ex.Message + ")"); continue; }
                if (_p.Layers.Count > had) done.Add(HydroNeeds.Of(key)!.Name); else skipped.Add(System.IO.Path.GetFileName(f.Path) + "(미반영)");
                if (ReferenceEquals(_state.Foreground, PipeUi.Warn) && _state.Text.Length > 0) warns.Add(_state.Text);
            }
        Say($"불러오기 완료 · {done.Count}개" + (done.Count > 0 ? "(" + string.Join(" · ", done.Distinct()) + ")" : "")
            + (skipped.Count > 0 ? " · 제외: " + string.Join(" · ", skipped) + "" : "")
            + (unknown.Count > 0 ? " · 분류 미확인: " + string.Join(" · ", unknown) + " → 해당 줄 [SHP] 사용 필요" : "")
            + (warns.Count > 0 ? " ‖ " + string.Join(" ‖ ", warns.Distinct()) : ""), unknown.Count + warns.Count > 0);
    }

    /// <summary>준비물 한 가지를 도면에서 — 관 · 급수관은 레이어 설정 → 선 고르기 · 그 밖은 점(POINT) · 블록 · 원(점 시설) 또는 폴리선(블록경계)을 고른다.</summary>
    private void DrawZone()
    {
        var pts = new List<P2>();
        using (Leave())
        using (new Reveal(_doc))
        {
            var ed = _doc.Editor;
            while (true)
            {
                var o = new PromptPointOptions(pts.Count == 0 ? "\n블록경계 첫 점: " : "\n다음 점 <Enter = 닫기>: ") { AllowNone = true };
                if (pts.Count > 0) { o.UseBasePoint = true; o.BasePoint = new Autodesk.AutoCAD.Geometry.Point3d(pts[^1].X, pts[^1].Y, 0).TransformBy(ed.CurrentUserCoordinateSystem.Inverse()); }
                var r = ed.GetPoint(o);
                if (r.Status == PromptStatus.None) break;
                if (r.Status != PromptStatus.OK) return;
                var w = r.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                pts.Add(new P2(w.X, w.Y));
            }
        }
        if (pts.Count < 3) { Say("블록경계 작성 불가 — 사유: 점 3개 미만", true); return; }
        pts.Add(pts[0]);
        const string drawn = "블록경계(그림)";
        if (!_p.Layers.Any(l => l.Kind == "블록" && l.Name == drawn)) _p.Layers.Add(new HydroLayer { Name = drawn, Kind = "블록", Use = "블록경계", KeyField = "BLOCK" });
        _p.Zones.Add(new HydroZone { Layer = drawn, Name = "블록" + (_p.Zones.Count + 1), Pts = pts });
        Rebuild(fit: false); Go(_step);
        Say($"블록경계 작성 완료 · 블록 {_p.Zones.Count:N0}개");
    }

    private void PickNeed(HydroNeeds.Need n)
    {
        if (n.Key == "PIPE") { PickEntities("배수관"); return; }
        if (n.Key == "SERVICE") { PickEntities("급수관"); return; }
        var got = new List<(P2 At, List<P2>? Pts, Dictionary<string, string> Props, string Layer)>(); int lost = 0;
        using (Leave())
        using (new Reveal(_doc))
        {
            var filter = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, n.Line ? "LWPOLYLINE,POLYLINE" : "POINT,INSERT,CIRCLE") });
            var opt = new PromptSelectionOptions { MessageForAdding = $"\n{n.Name} — {(n.Line ? "닫힌 폴리선" : "점 · 블록 · 원")}을 고름 <Enter = 끝>: " };
            var r = _doc.Editor.GetSelection(opt, filter);
            if (r.Status != PromptStatus.OK || r.Value == null) return;
            using var tr = _doc.Database.TransactionManager.StartTransaction();
            foreach (ObjectId id in r.Value.GetObjectIds())
            {
                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent == null) continue;
                var props = new Dictionary<string, string>();
                try { foreach (var kv in MapOd.Read(id)) if (!string.IsNullOrWhiteSpace(kv.Value)) props[kv.Key] = kv.Value.Trim(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                if (n.Line)
                {
                    // [검토 1208] 세계 좌표의 꼭짓점(거울 복사 · 옛 2D · 3D 폴리선도 — HydroOps.VertexPts) · 닫힌 선이면 처음 점을 끝에
                    var pts = HydroOps.VertexPts(tr, ent);
                    bool closed = ent is Polyline p0 ? p0.Closed : ent is Polyline2d p2 ? p2.Closed : ent is Polyline3d p3 && p3.Closed;
                    if (closed && pts.Count > 1 && RawPipe.DistPublic(pts[0], pts[^1]) > 1e-9) pts.Add(pts[0]);
                    if (pts.Count >= 2) got.Add((pts[0], pts, props, ent.Layer)); else lost++;
                }
                else if (ent is DBPoint dp) got.Add((new P2(dp.Position.X, dp.Position.Y), null, props, ent.Layer));
                else if (ent is BlockReference br) got.Add((new P2(br.Position.X, br.Position.Y), null, props, ent.Layer));
                else if (ent is Circle ci) got.Add((new P2(ci.Center.X, ci.Center.Y), null, props, ent.Layer));
            }
            tr.Commit();
        }
        // 같은 자리에 이미 있는 것은 뺀다(두 번 고르면 두 벌이 들어가 수요 · 건수가 두 배가 된다 — 검토 1208)
        if (!n.Line)
        {
            var seenAt = n.Key == "METER" ? new HashSet<(long, long)>(_p.Meters.Select(m => ((long)Math.Round(m.At.X * 1000), (long)Math.Round(m.At.Y * 1000))))
                                          : new HashSet<(long, long)>(_p.Facilities.Where(f => f.Kind == n.Key).Select(f => ((long)Math.Round(f.X * 1000), (long)Math.Round(f.Y * 1000))));
            int before = got.Count;
            got = got.Where(g => seenAt.Add(((long)Math.Round(g.At.X * 1000), (long)Math.Round(g.At.Y * 1000)))).ToList();
            lost += before - got.Count;
        }
        if (got.Count == 0) { Say($"불러오기 실패 — 사유: {n.Name} 객체 미포함" + (lost > 0 ? $"(중복 · 판독 불가 {lost:N0}개)" : ""), true); return; }
        string name = UniqueLayer(n.File);
        if (n.Key == "METER")
        {
            string keyCol = Guess(got.SelectMany(g => g.Props.Keys).Distinct(), "수용가", "CUST", "수전", "번호");
            _p.Layers.Add(new HydroLayer { Name = name, Kind = "계량기", KeyField = keyCol });
            foreach (var g in got) _p.Meters.Add(new RawMeter { At = g.At, Key = keyCol.Length > 0 && g.Props.TryGetValue(keyCol, out var kv) ? kv : "", Layer = name, NoUsage = true });
            Rebuild(fit: _p.Pipes.Count == 0); Go(_step);
            Say($"불러오기 완료 · «{name}(계량기)» {got.Count:N0}개 · 수용가번호 열 «{(keyCol.Length > 0 ? keyCol : "미지정")}»", keyCol.Length == 0);
            return;
        }
        if (n.Key == "BLOCK")
        {
            int k = 0, open = 0;
            foreach (var g in got.Where(g => g.Pts != null))
            {
                string nm = g.Props.FirstOrDefault(kv => kv.Key.Contains("블록명")).Value ?? "";
                var z = new HydroZone { Layer = name, Name = nm.Length > 0 ? nm : "블록" + (k + 1), Pts = g.Pts!, Props = g.Props };
                _p.Zones.Add(z); k++; if (!ZoneClosed(z)) open++;
            }
            _p.Layers.Add(new HydroLayer { Name = name, Kind = "블록", Use = n.Name, KeyField = n.Key });
            Rebuild(fit: _p.Pipes.Count == 0); Go(_step);
            Say($"블록경계 불러오기 완료 · {k:N0}개" + (open > 0 ? $" · 미폐합 {open:N0}개" : ""), open > 0);
            return;
        }
        foreach (var g in got) _p.Facilities.Add(new HydroFacility { Layer = name, Kind = n.Key, X = g.At.X, Y = g.At.Y, Props = g.Props });
        _p.Layers.Add(new HydroLayer { Name = name, Kind = "시설", Use = n.Name, KeyField = n.Key });
        if (n.Key == "RESV") ResvToSources(name);
        Rebuild(fit: _p.Pipes.Count == 0); Go(_step);
        Say($"불러오기 완료 · «{name}({n.Name})» {got.Count:N0}개");
    }

    private void RemoveLayer(string name)
    {
        _p.Pipes.RemoveAll(q => q.Layer == name); _p.Meters.RemoveAll(m => m.Layer == name); _p.Layers.RemoveAll(l => l.Name == name);
        _p.Facilities.RemoveAll(f => f.Layer == name); _p.Zones.RemoveAll(z => z.Layer == name);
        if (_pickLayer == name) _pickLayer = "";
        _meterShown = "";
        _rawHidden.RemoveWhere(k => k.StartsWith(name + "|", StringComparison.Ordinal));
        Rebuild(); Go(_step);
        Say($"레이어 삭제 완료 · «{name}»");
    }

    private string UniqueLayer(string name)
    {
        string n = name; int k = 2;
        while (_p.Layers.Any(l => l.Name == n)) n = name + " (" + k++ + ")";
        return n;
    }

    private static string? OpenFile(string title, string filter)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    private static string Guess(IEnumerable<string> names, params string[] words)
    {
        foreach (string w in words) foreach (string n in names) if (n.Contains(w, StringComparison.OrdinalIgnoreCase)) return n;
        return "";
    }

    private void LoadPipeShp() => LoadPipeShp(null, null);

    /// <param name="given">고른 파일(없으면 묻는다).</param>
    /// <param name="use">관의 종류를 미리 정함(준비물의 «급수관» 줄에서 왔으면 급수관) — 없으면 파일 이름으로.</param>
    private void LoadPipeShp(string? given, string? use)
    {
        string? path = given ?? OpenFile("기존 관로 SHP(선)", "SHP (*.shp)|*.shp");
        if (path == null) return;
        var shp = ShapeFile.Read(path, 2000000);
        if (!shp.IsLine) { Say("불러오기 실패 — 사유: 선 SHP 아님", true); return; }
        // ★[JACK 1203 «SHP 를 직접 불러서 만들 수도 있잖아 — 이때 좌표계는»] SHP 곁의 .prj 파일에서 자료의 좌표계를 읽는다(도면과 다르면 ③ 지반고의 [좌표계…]에서 바꿔 넣음)
        string prjNote = "";
        try
        {
            string prjFile = System.IO.Path.ChangeExtension(path, ".prj");
            int pe = System.IO.File.Exists(prjFile) ? HydroOps.EpsgOfPrj(System.IO.File.ReadAllText(prjFile)) : 0;
            int de = HydroOps.DrawingEpsg(_doc.Database);
            if (pe != 0 && _p.Pipes.Count > 0) prjNote = PrjMismatch(path);      // ★[중간 점검 1209] 둘째 관 SHP 부터도 견줌(전에는 첫 SHP 만)
            if (pe != 0 && _p.Pipes.Count == 0)
            {
                HydroOps.SetEpsg(_doc.Database, _p, pe == de ? 0 : pe);
                RoadsStale();
                if (pe != de) prjNote = $" · 좌표계 {HydroOps.EpsgName(pe)}(.prj) 도면과 불일치 → 왼쪽 «좌표계 설정» 확인 필요";
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1208 «SHP 는 파일을 고른 뒤 매핑 창이 뜨는데 SHP 의 속성 목록이 뜨고 거기서 구경 · 관재질 · 관리번호를 매핑»]
        //   종류는 파일 이름으로 미리 고른다(SAA005 · «급수» = 급수관 · «송수» · «도수» · 그 밖 = 배수관) — 창에서 바꿀 수 있다
        string fn = System.IO.Path.GetFileNameWithoutExtension(path);
        string useGuess = use ?? (fn.Contains("SAA005", StringComparison.OrdinalIgnoreCase) || fn.Contains("급수") ? "급수관" : fn.Contains("SAA003", StringComparison.OrdinalIgnoreCase) || fn.Contains("송수") ? "송수관" : fn.Contains("SAA002", StringComparison.OrdinalIgnoreCase) || fn.Contains("도수") ? "도수관" : "배수관");
        var map = HydroLayerAsk.Ask(this, "속성 매핑", HydroLayerAsk.Uses.First(u => u.Use == useGuess).Layer, useGuess, shp.Fields, col => { int ci = shp.Fields.IndexOf(col); return shp.Records.Select(r => ci >= 0 && ci < r.Attr.Length ? r.Attr[ci] ?? "" : "").ToList(); });
        if (map == null) { Say("불러오기 취소", true); return; }
        var layer = new HydroLayer { Name = UniqueLayer(map.Name), Path = path, Kind = "관", DiaField = map.DiaCol, MatField = map.MatCol, IdField = map.IdCol, Renumber = map.Renumber || map.IdCol.Length == 0, Use = map.Use, UseField = map.UseCol, RowSigs = ShpRows.Sigs(shp) };
        // 급수관 레이어 — 해석에 넣을지는 [급수관 포함] 체크(처음 값 = 제외)
        layer.Service = map.Use == "급수관";
        _p.Layers.Add(layer);
        var list = NetImport.Pipes(shp, layer.DiaField, "", layer.Name);
        // ★[JACK 1214 «이미 도면에 관로가 있는 상태에서 SHP 를 가져오면 겹쳐져서 생성 — 막을 방법» · «연결된 모양은 같은데 나눠진 길이가 다를 경우» · «추천대로 진행해»]
        //   이미 불러온 관이 깔린 자리를 지나는 관은 안 넣는다(통째로 겹침 = 건너뜀 · 일부만 겹침 = 겹친 부분만 잘라 냄 · 나뉜 자리가 달라도 자리로 견줌).
        //   (전 1210: 양 끝 · 길이가 꼭 같은 관만 세어 «계속 / 취소»를 물음 — 나뉜 자리가 다르면 못 잡았고, 계속하면 한 벌이 더 들어갔다)
        int total = list.Count; string overNote = "";
        var cutParts = new List<(RawPipe Src, List<List<P2>> More)>();
        // [독립 검토 1214] 같은 종류끼리만 견준다 — 먼저 넣은 급수관이 뒤에 넣는 배수관을 잘라 내지 않게(급수관은 해석에서 빠질 수 있다)
        var svcLayers = new HashSet<string>(_p.Layers.Where(l => l.Service).Select(l => l.Name));
        var haveSame = _p.Pipes.Where(q => svcLayers.Contains(q.Layer) == layer.Service && q.Pts.Count >= 2).ToList();
        if (haveSame.Count > 0 && total > 0)
        {
            var ov = PipeOverlap.Filter(haveSame, list);
            var kept = new List<RawPipe>(list.Count);
            for (int k = 0; k < list.Count; k++)
            {
                var ps = ov.Parts[k];
                if (ps.Count == 0) continue;
                if (!ReferenceEquals(ps[0], list[k].Pts)) list[k].Pts = ps[0];
                kept.Add(list[k]);
                if (ps.Count > 1) cutParts.Add((list[k], ps.Skip(1).ToList()));
            }
            list = kept;
            if (ov.Skipped + ov.Trimmed > 0)
            {
                overNote = $" · 기입력 관과 겹침 {ov.Skipped:N0}개 제외" + (ov.Trimmed > 0 ? $" · 일부 겹침 {ov.Trimmed:N0}개는 겹친 부분 절단" : "") + (ov.AttrDiff > 0 ? $" · 제외분 중 관경 불일치 {ov.AttrDiff:N0}개(확인 필요)" : "");
                PipeLog.Line($"[관망] SHP 겹침 — 불러올 관 {total:N0} · 통째 겹침 {ov.Skipped:N0} · 일부 겹침 {ov.Trimmed:N0} · 버린 길이 {ov.CutLen:N0} m · 관경 불일치 {ov.AttrDiff:N0}");
            }
            if (list.Count == 0)
            {
                _p.Layers.Remove(layer);
                Say($"불러오기 제외 — 사유: {total:N0}개 모두 기입력 관과 겹침" + (ov.AttrDiff > 0 ? $" · 관경 불일치 {ov.AttrDiff:N0}개(확인 필요)" : ""), true); return;
            }
        }
        // 한 관에서 남은 조각이 둘 이상(가운데만 겹침) — 나머지 조각을 더한 뒤 속성을 채운다(같은 SHP 줄의 속성 · 관리번호를 새로 매길 때는 조각마다 번호)
        foreach (var (srcPipe, more) in cutParts) foreach (var pts in more) { var c = CloneP(srcPipe); c.Pts = pts; c.Uid = ""; list.Add(c); }
        ShpAttrs(layer, shp, list);
        _p.Pipes.AddRange(list);
        _pickLayer = layer.Name;
        Rebuild(fit: true); Go(0);
        Say($"불러오기 완료 · «{layer.Name}» {(layer.Service ? "급수관" : "관로")} {list.Count:N0}개 · 관경 칸 «{(layer.DiaField.Length > 0 ? layer.DiaField : "미지정")}» · 관경 미입력 {list.Count(q => q.DiaMm < 1):N0}개" + overNote + prjNote, list.Any(q => q.DiaMm < 1) || prjNote.Length > 0 || overNote.Contains("불일치"));
    }

    private void LoadMeterShp() => LoadMeterShp(null);

    /// <summary>자리 지문(1 cm) — 겹침 찾기용.</summary>
    private static string Spot(P2 p) => Math.Round(p.X, 2).ToString("0.00", CultureInfo.InvariantCulture) + "," + Math.Round(p.Y, 2).ToString("0.00", CultureInfo.InvariantCulture);
    /// <summary>관의 자리 지문 — 양 끝(차례 무관) + 길이(1 cm). 같은 자리에 같은 길이로 놓인 관 = 겹침.</summary>
    private static string PipeSpot(RawPipe q)
    {
        string a = Spot(q.Pts[0]), b = Spot(q.Pts[^1]);
        if (string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
        return a + "|" + b + "|" + Math.Round(q.Length, 2).ToString("0.00", CultureInfo.InvariantCulture);
    }
    /// <summary>겹침 경고 — 계속(참) · 취소(거짓). 화면 없는 시험은 늘 계속.</summary>
    private bool AskOverlap(string what)
    {
        if (PipeLog.Headless) return true;
        return MessageBox.Show(this, what + "\n\n계속 진행하면 겹친 관이 한 벌 더 들어갑니다(② 검증의 «중복»으로 뜸).\n계속 진행 = 확인 · 불러오기 그만두기 = 취소", "겹침 경고", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private void LoadMeterShp(string? given)
    {
        string? path = given ?? OpenFile("급수 계량기 SHP(점)", "SHP (*.shp)|*.shp");
        if (path == null) return;
        var shp = ShapeFile.Read(path, 2000000);
        if (shp.IsLine) { Say("불러오기 실패 — 사유: 점 SHP 아님", true); return; }
        // ★[JACK 1210 «SA122 도 불러올 때 관로처럼 팝업에서 속성 정보랑 레이어명 정해서 들어오게 통일»]
        string keyGuess = Guess(shp.Fields, "수용가", "CUST", "수전", "번호");
        string layerName = System.IO.Path.GetFileNameWithoutExtension(path);
        if (!PipeLog.Headless)
        {
            var map = HydroLayerAsk.Ask(this, "속성 매핑", layerName, "", shp.Fields, col => { int ci = shp.Fields.IndexOf(col); return shp.Records.Select(r => ci >= 0 && ci < r.Attr.Length ? r.Attr[ci] : "").ToList(); }, meterKey: keyGuess);
            if (map == null) { Say("불러오기 취소", true); return; }
            layerName = map.Name; keyGuess = map.IdCol;
        }
        var layer = new HydroLayer { Name = UniqueLayer(layerName), Path = path, Kind = "계량기", KeyField = keyGuess, RowSigs = ShpRows.Sigs(shp) };
        _p.Layers.Add(layer);
        var list = NetImport.Meters(shp, layer.KeyField, layer.Name);
        foreach (var m in list) m.NoUsage = true;
        {
            var have = new HashSet<string>(_p.Meters.Select(m => Spot(m.At)));
            int dup = have.Count == 0 ? 0 : list.Count(m => have.Contains(Spot(m.At)));
            if (dup > 0 && !AskOverlap($"불러올 계량기 {list.Count:N0}개 가운데 {dup:N0}개가 이미 불러온 계량기와 같은 자리에 겹칩니다."))
            {
                _p.Layers.Remove(layer);
                Say($"불러오기 취소 — 사유: 기입력 계량기와 겹침 {dup:N0}개", true); return;
            }
        }
        _p.Meters.AddRange(list);
        _pickLayer = layer.Name;
        Rebuild(fit: true); Go(0);
        string prjM = PrjMismatch(path);
        Say($"불러오기 완료 · «{layer.Name}» 계량기 {list.Count:N0}개 · 수용가번호 칸 «{(layer.KeyField.Length > 0 ? layer.KeyField : "미지정")}» → ④ 사용량 입력 필요" + prjM, prjM.Length > 0);
    }

    /// <summary>
    /// ★[JACK 1204 «작성기에서 도면에서 불러오기 하면 그때 원래 있었던 객체와 배경 · 원지반 등에서 고를 수 있게 · 골라서 가져왔으면 다시 아무것도 없어야»]
    /// 도면에서 고르거나 찍는 동안만 원래 것을 보인다(EPANET 모드가 가려 둔 레이어) — Dispose 에서 다시 가린다.
    /// </summary>
    private sealed class Reveal : IDisposable
    {
        private readonly Document _d; private readonly bool _on;
        internal Reveal(Document d)
        {
            _d = d; _on = EpaMode.Of(d) != null && !PipeLog.Headless;
            if (!_on) return;
            try
            {
                using (d.LockDocument())
                {
                    EpaHide.Show(d.Database, forget: false);
                    // ★[JACK 1204 스샷 «지반 경계에 무슨 원이 생겼어»] EPANET 모드는 절점을 «동그라미 점 모양»으로 그린다 — 그 점 모양이 도면의 다른 점
                    //   (원지반 테두리를 채운 점들)에도 먹어 원이 줄지어 보였다 → 도면의 원래 것을 보이는 동안은 점 모양도 원래대로
                    if (EpaMode.OriginalPd(d.Database) is { } pd) { _pd = (d.Database.Pdmode, d.Database.Pdsize); d.Database.Pdmode = pd.Mode; d.Database.Pdsize = pd.Size; }
                }
                d.Editor.Regen();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        private (int Mode, double Size)? _pd;
        public void Dispose()
        {
            if (!_on) return;
            try
            {
                using (_d.LockDocument())
                {
                    EpaHide.Hide(_d.Database);
                    if (_pd is { } pd) { _d.Database.Pdmode = pd.Mode; _d.Database.Pdsize = pd.Size; }
                }
                _d.Editor.Regen();
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    /// <summary>관리번호 열의 이름(표의 열 · 관의 속성 «DBF:관리번호»).</summary>
    private const string IdCol = "관리번호";

    /// <summary>
    /// ★[JACK 1208 «관리번호가 원본에 중복돼 있거나 아예 없거나 빈칸이 있으면 새로 작성 — 배수관 P00001 · 급수관 S · 송수관 N · 도수관 C»]
    /// 관리번호를 넣는다: 새로 적기면 «앞 글자 + 다섯 자리»(이미 있는 같은 앞 글자의 가장 큰 번호 다음부터) · 아니면 자료의 값 그대로.
    /// </summary>
    private void GiveIds(List<RawPipe> list, string use, Func<RawPipe, string>? idOf, bool renumber)
    {
        if (!renumber && idOf != null) { foreach (var q in list) q.Props[DbfKey + IdCol] = (idOf(q) ?? "").Trim(); return; }
        // 관마다의 종류(«관 용도» 열을 짝지었으면 그 값 · 아니면 레이어의 종류)로 앞 글자를 정하고, 앞 글자마다 따로 센다
        var next = new Dictionary<string, int>();
        int Next(string code)
        {
            if (!next.TryGetValue(code, out int n))
            {
                n = 1;
                foreach (var q in _p.Pipes)
                    if (q.Props.TryGetValue(DbfKey + IdCol, out var v) && v != null && v.Length > code.Length && v.StartsWith(code, StringComparison.Ordinal) && int.TryParse(v.AsSpan(code.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int k))
                        n = Math.Max(n, k + 1);
            }
            next[code] = n + 1;
            return n;
        }
        foreach (var q in list)
        {
            string code = HydroLayerAsk.CodeOf(q.Props.TryGetValue(DbfKey + UseCol, out var u) && !string.IsNullOrEmpty(u) ? u : use);
            q.Props[DbfKey + IdCol] = code + Next(code).ToString("00000", CultureInfo.InvariantCulture);
        }
    }
    /// <summary>관마다의 종류를 적는 열(«관 용도» 열을 짝지었을 때만).</summary>
    private const string UseCol = "관용도";

    /// <summary>
    /// ★[JACK 1208 «도면에서 고르기를 누르면 가운데 팝업이 뜨고 부를 관이 SAA004 배수관인지 급수관인지 등을 묻는 설정 창 → 그다음 객체를 선택 → 해당하는 레이어명으로 불러오게»]
    /// ① 레이어 설정(이름 · 종류) → ② 도면에서 고르기 → ③ 속성 짝짓기(객체 자료의 열 가운데 구경 · 관재질 · 관리번호) → 그 레이어로 넣는다(같은 이름의 도면 레이어가 있으면 거기에 보탬).
    /// </summary>
    private void PickEntities() => PickEntities(null);

    /// <param name="use">관의 종류를 미리 고름(준비물의 줄에서 왔을 때) — 창에서 바꿀 수 있다.</param>
    private void PickEntities(string? use)
    {
        if (use != null) { _lastPickUse = use; _lastPickName = HydroLayerAsk.Uses.First(u => u.Use == use).Layer; }
        // ★[JACK 1209 «미리 SHP 와 도면을 만들어 놓을 거면 굳이 이 창이 필요할까»] 줄에서 왔으면(use 있음) 묻지 않고 바로 객체 선택
        if (use == null)
        {
            var set = HydroLayerAsk.Ask(this, "레이어 설정", _lastPickName, _lastPickUse, null, null);
            if (set == null) return;
            _lastPickName = set.Name; _lastPickUse = set.Use;
        }
        List<RawPipe> list; int turned = 0, again = 0;
        using (Leave())
        using (new Reveal(_doc))
        {
            // ★[JACK 1203] Ctrl = 연결된 것 모두 · Alt = 같은 레이어의 선 · 폴리선 모두 · 커서 옆 두 줄 라벨(NetPick)
            var ids = NetPick.Pick(_doc);
            if (ids == null || ids.Count == 0) return;
            // ★[JACK 1203 «선과 폴리선이 섞여 있으면 다 폴리선으로 자동 변환»]
            try { using (_doc.LockDocument()) ids = NetPick.Unify(_doc.Database, ids, out turned); } catch (System.Exception ex) { PipeLog.Line("[관망] 폴리선으로 — " + ex.Message); }
            list = HydroOps.FromEntities(_doc.Database, ids, 0, rawOd: true);
            // ★[JACK 1208 «겹침이 엄청 많이 생겼어» — 기록 실측: 이미 불러온 선 30,714개를 한 번 더 골라 한 벌이 더 들어가 검증 30,788건] 이미 불러온 도면 객체는 다시 안 넣는다
            var have = new HashSet<string>(_p.Pipes.Select(q => q.Source).Where(src => src.Length > 0), StringComparer.Ordinal);
            again = list.RemoveAll(q => q.Source.Length > 0 && have.Contains(q.Source));
            if (list.Count == 0) { Say(again > 0 ? $"불러오기 제외 — 사유: 기입력 객체 {again:N0}개" : "불러오기 실패 — 사유: 선 객체 미포함", true); return; }
        }
        // ③ 속성 짝짓기 — 고른 객체의 객체 자료(OD) 열
        const string od = "OD:";
        var fields = new List<string>();
        foreach (var q in list) foreach (string k in q.Props.Keys) if (k.StartsWith(od, StringComparison.Ordinal) && !fields.Contains(k[od.Length..])) fields.Add(k[od.Length..]);
        string Val(RawPipe q, string col) => col.Length > 0 && q.Props.TryGetValue(od + col, out var v) ? v ?? "" : "";
        var map = HydroLayerAsk.Ask(this, "속성 매핑", _lastPickName, _lastPickUse, fields, col => list.Select(q => Val(q, col)).ToList(), lockUse: use != "배수관");
        if (map == null) { Say("불러오기 취소", true); return; }
        foreach (var q in list)
        {
            if (map.DiaCol.Length > 0) { double d = NetImport.Number(Val(q, map.DiaCol)); if (d >= 1) q.DiaMm = d; }
            if (map.MatCol.Length > 0) q.Props[DbfKey + MatCol] = Val(q, map.MatCol).Trim();
            if (map.UseCol.Length > 0) q.Props[DbfKey + UseCol] = HydroLayerAsk.UseOf(Val(q, map.UseCol), map.Use);
        }
        GiveIds(list, map.Use, q => Val(q, map.IdCol), map.Renumber || map.IdCol.Length == 0);
        foreach (var q in list) foreach (string k in q.Props.Keys.Where(k => k.StartsWith(od, StringComparison.Ordinal)).ToList()) q.Props.Remove(k);
        // 같은 이름 · 같은 종류의 도면 레이어가 있으면 거기에 보탠다(다르면 새 레이어 — 이름이 겹치면 번호가 붙음)
        var layer = _p.Layers.FirstOrDefault(l => l.Kind == "도면" && l.Name == map.Name && l.Use == map.Use);
        if (layer == null) { layer = new HydroLayer { Name = UniqueLayer(map.Name), Kind = "도면", Use = map.Use, Service = map.Use == "급수관" }; _p.Layers.Add(layer); }
        layer.DiaField = map.DiaCol; layer.MatField = map.MatCol; layer.IdField = map.IdCol; layer.UseField = map.UseCol; layer.Renumber = map.Renumber || map.IdCol.Length == 0;
        foreach (var q in list) q.Layer = layer.Name;
        _p.Pipes.AddRange(list);
        Rebuild(fit: true); Go(0);
        int noDia = list.Count(q => q.DiaMm < 1);
        Say($"불러오기 완료 · «{layer.Name}({layer.Use})» 관로 {list.Count:N0}개" + (turned > 0 ? $" · 선 {turned:N0}개 폴리선 변환" : "") + (again > 0 ? $" · 기입력 {again:N0}개 제외" : "")
            + (layer.Renumber ? $" · 관리번호 신규 작성({HydroLayerAsk.CodeOf(layer.Use)}…)" : "") + (noDia > 0 ? $" · 관경 미입력 {noDia:N0}개" : ""), noDia > 0);      // [JACK 1210] 불러오기 글 = 문제 · 상태만(해석 제외 여부는 ⑤ 에서)
    }
    private string _lastPickName = "SAA004", _lastPickUse = "배수관";

    /// <summary>SHP 에서 만든 관에 그 레이어의 짝짓기(관재질 · 관리번호 열)를 넣는다 — 처음 불러올 때 · 관경 칸을 바꿔 다시 읽을 때.</summary>
    private void ShpAttrs(HydroLayer l, ShapeFile shp, List<RawPipe> list)
    {
        int mi = shp.Fields.IndexOf(l.MatField), ii = shp.Fields.IndexOf(l.IdField), ui = shp.Fields.IndexOf(l.UseField);
        string At(RawPipe q, int col)
        {
            if (col < 0 || !q.Source.StartsWith("SHP:", StringComparison.Ordinal)) return "";
            string t = q.Source[4..]; int dot = t.IndexOf('.'); if (dot >= 0) t = t[..dot];
            return int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int r) && r >= 1 && r <= shp.Records.Count && col < shp.Records[r - 1].Attr.Length ? shp.Records[r - 1].Attr[col] ?? "" : "";
        }
        if (mi >= 0) foreach (var q in list) q.Props[DbfKey + MatCol] = At(q, mi).Trim();
        if (ui >= 0) foreach (var q in list) q.Props[DbfKey + UseCol] = HydroLayerAsk.UseOf(At(q, ui), l.Use.Length > 0 ? l.Use : "배수관");
        if (l.Use.Length > 0) GiveIds(list, l.Use, q => At(q, ii), l.Renumber || ii < 0);
    }

    /// <summary>고른 묶음의 속성 칸을 바꿔 다시 읽는다(관 = 관경 칸 · 계량기 = 수용가번호 칸).</summary>
    private void Remap()
    {
        var l = _p.Layers.FirstOrDefault(q => q.Name == _pickLayer);
        if (l == null || l.Path.Length == 0 || !File.Exists(l.Path)) { Say("재판독 불가 — 사유: SHP 레이어 미선택 또는 파일 미확인", true); return; }
        if (l.Kind is "시설" or "블록") { Say("속성 칸 변경 불가 — 사유: 시설 · 블록경계 레이어", true); return; }
        string field = _mapField.SelectedIndex > 0 ? (string)_mapField.SelectedItem : "";
        var shp = ShapeFile.Read(l.Path, 2000000);
        if (l.Kind == "계량기")
        {
            l.KeyField = field;
            _meterShown = "";
            var mine = _p.Meters.Where(m => m.Layer == l.Name).ToList();
            if (GiveMeterRows(l, shp, mine))
            {
                // ★[JACK 1210 «계량기 표 수정»] 계량기를 새로 만들지 않고 수용가번호만 다시 읽는다 — 표에서 고친 칸이 남게(고친 값이 있으면 그 값)
                var rows = RowsOf(l, shp);
                int fi = field.Length > 0 ? shp.Fields.IndexOf(field) : -1;
                int gone = 0;
                foreach (var m in mine)
                {
                    if (fi >= 0 && rows != null && rows.Now(m.Row) < 1 && !m.Props.ContainsKey(DbfKey + field)) { gone++; continue; }      // [검토 1210 ④] 원본에서 없어진 줄 — 번호 그대로(관과 같은 규칙)
                    m.Key = fi < 0 ? "" : m.Props.TryGetValue(DbfKey + field, out string? ev) ? ev : MeterRaw(m, shp, rows, fi); m.Demand = 0; m.NoUsage = true;
                }
                Say($"재판독 완료 · «{l.Name}» 수용가번호 칸 «{(field.Length > 0 ? field : "미지정")}» · 계량기 {mine.Count:N0}개 → ④ 사용량 재적용 필요"
                    + (gone > 0 ? $" · 원본에서 없어진 줄 {gone:N0}개(번호 그대로)" : "") + (rows is { Added: > 0 } ? $" · 원본의 새 줄 {rows.Added:N0}개는 안 들어옴 → 다시 불러오기" : ""), rows is { Added: > 0 } || gone > 0);
            }
            else
            {
                _p.Meters.RemoveAll(m => m.Layer == l.Name);
                var list = NetImport.Meters(shp, field, l.Name);
                foreach (var m in list) m.NoUsage = true;
                _p.Meters.AddRange(list);
                l.RowSigs = ShpRows.Sigs(shp);
                Say($"재판독 완료 · «{l.Name}» 수용가번호 칸 «{(field.Length > 0 ? field : "미지정")}» · 계량기 {list.Count:N0}개 → ④ 사용량 재적용 필요");
            }
        }
        else
        {
            l.DiaField = field;
            // ★[중간 점검 1209] 전에는 그 레이어의 관을 SHP 에서 통째로 다시 만들어 ② 보정(나눔 · 끝 옮김) · 펌프 · 밸브 토막 · 조도 · Uid(EPANET 값 편집의 주인) ·
            //   편집기에서 고친 관재질 · 관리번호가 말없이 사라졌다 → «관경 칸 바꾸기»이므로 있는 관의 관경만 원본의 지금 줄에서 다시 읽는다(나머지는 그대로)
            //   ★[JACK 1209 남은 일 ①] 불러온 뒤 원본 줄이 바뀌었으면 줄 지문으로 «지금 줄»을 찾아 읽는다(옛 줄 번호 그대로면 다른 관의 관경)
            var rows = RowsOf(l, shp);
            int fi = field.Length > 0 ? shp.Fields.IndexOf(field) : -1;
            int set = 0, none = 0, gone = 0;
            foreach (var q in _p.Pipes.Where(q => q.Layer == l.Name && q.Kind.Length == 0))
            {
                int r = ShpRow(q);
                if (r == 0) continue;
                if (rows != null) r = rows.Now(r);
                if (r < 1 || r > shp.Records.Count) { gone++; continue; }      // 원본에서 없어진 줄 — 관경 그대로
                var at = shp.Records[r - 1].Attr;
                double d = fi >= 0 && fi < at.Length ? NetImport.DiaMm(at[fi]) : 0;
                if (d >= 1) { q.DiaMm = d; set++; } else { q.DiaMm = 0; none++; }
            }
            if (rows != null) PipeLog.Line($"[관망] «{l.Name}» 재판독 — 줄 다시 맞춤({rows.Note()}) · 원본 줄 없음 {gone:N0}개");
            Say($"재판독 완료 · «{l.Name}» 관경 칸 «{(field.Length > 0 ? field : "미지정")}» · 관경 {set:N0}개 · 관경 미입력 {none:N0}개"
                + (gone > 0 ? $" · 원본에서 없어진 줄 {gone:N0}개(관경 그대로)" : "") + (rows is { Added: > 0 } ? $" · 원본의 새 줄 {rows.Added:N0}개는 안 들어옴 → 다시 불러오기" : ""), none > 0 || gone > 0);
        }
        _mapDone.Add(l.Name + "|" + field);
        Rebuild(); Go(0);
    }

    // ★[JACK 1209 «적용 단추에 체크 모양 — 적용 전엔 회색 체크 · 적용 후엔 초록 체크»] 레이어|칸 마다 적용했는지
    private readonly HashSet<string> _mapDone = new();
    private readonly TextBlock _mapMark = new() { Text = "✓", FontWeight = FontWeights.Bold, FontSize = 13, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private static readonly SolidColorBrush MarkOn = new(Color.FromRgb(0x3F, 0xD0, 0x7A));
    private static readonly SolidColorBrush MarkOnBack = new(Color.FromRgb(0x1D, 0x4D, 0x33));
    private Button? _mapBtn;
    private void MapMarkRefresh(object? sender, SelectionChangedEventArgs? e)
    {
        string field = _mapField.SelectedIndex > 0 ? (string)_mapField.SelectedItem : "";
        bool done = _mapDone.Contains(_pickLayer + "|" + field);
        _mapMark.Foreground = done ? MarkOn : PipeUi.Sub;
        // ★[JACK 1210 «적용되면 체크 표시도 초록이지만 버튼 색상 자체도 바뀌게»] 적용한 칸이면 단추 바탕 = 짙은 초록 · 테 = 초록(모양표의 테두리 상자 «bd»를 직접 칠함)
        try
        {
            if (_mapBtn?.Template?.FindName("bd", _mapBtn) is Border bd)
            {
                if (done) { bd.Background = MarkOnBack; bd.BorderBrush = MarkOn; }
                else { bd.ClearValue(Border.BackgroundProperty); bd.ClearValue(Border.BorderBrushProperty); }
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    /// <summary>★[JACK 1209 «빨갛게 · 사용량 미입력이라 뭔가 잘못된 느낌 — 흰색으로 · 수요량은 뒤에서 하니 빼고 그냥 SA122 의 DBF 를 띄우면 돼»] 계량기 레이어의 DBF 그대로.</summary>
    private readonly Dictionary<string, ShapeFile> _dbfSeen = new();
    private ShapeFile? SeenShp(string path)
    {
        try
        {
            if (path.Length == 0 || !File.Exists(path)) return null;
            string key = ShpKey(path);      // [검토 1210 ⑧] .dbf 만 고쳐도 새로 읽게
            if (!_dbfSeen.TryGetValue(key, out var shp))
            {
                foreach (string k in _dbfSeen.Keys.Where(k => k.StartsWith(path + "|", StringComparison.Ordinal)).ToList()) _dbfSeen.Remove(k);
                shp = ShapeFile.Read(path, 2000000); _dbfSeen[key] = shp;
            }
            return shp;
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] DBF 읽기 — " + ex.Message); return null; }
    }
    /// <summary>관의 원본 SHP 줄 번호(«SHP:12.3» → 12) — 아니면 0.</summary>
    private static int ShpRow(RawPipe q)
    {
        if (!q.Source.StartsWith("SHP:", StringComparison.Ordinal)) return 0;
        string t = q.Source[4..]; int dot = t.IndexOf('.'); if (dot >= 0) t = t[..dot];
        return int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int r) ? r : 0;
    }
    /// <summary>지금 편집기에 띄운 SHP(고른 관로 레이어의 DBF 열을 그대로 보일 때) · 그 열 이름 → DBF 의 열 번호 · 이번에 감춘 열.</summary>
    private readonly Dictionary<string, (ShapeFile Shp, Dictionary<string, int> Cols, ShpRows.Match? Rows)> _rawBy = new();

    /// <summary>SHP 파일 열쇠(자리 + 고친 시각) — 파일이 바뀌면 달라진다.</summary>
    // ★[독립 검토 16] .dbf 만 고쳐도(값만 고침) 새로 읽게 — 전에는 .shp 시각만 봐서 원본 열이 옛 값을 보였다
    private static string ShpKey(string path) { try { return path + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + File.GetLastWriteTimeUtc(System.IO.Path.ChangeExtension(path, ".dbf")).Ticks; } catch (System.Exception) { return path; } }

    /// <summary>
    /// ★[JACK 1209 남은 일 ① «SHP 를 불러온 뒤 원본 줄 수 · 순서가 바뀌면 열이 어긋남»] 불러올 때의 줄 지문 ↔ 지금 파일 — 옛 줄 → 지금 줄.
    /// null = 맞출 것 없음(불러올 때와 같음 · 옛 묶음이라 지문이 없어 지금 파일로 남김). 바뀌었으면 한 번 알린다.
    /// </summary>
    private ShpRows.Match? RowsOf(HydroLayer l, ShapeFile shp)
    {
        string key = l.Name + "|" + ShpKey(l.Path) + "|" + l.RowSigs.Length + "|" + l.RowSigs.GetHashCode();
        if (_rowsSeen.TryGetValue(key, out var hit)) return hit;
        ShpRows.Match? m = null;
        if (ShpRows.Parse(l.RowSigs) is not { } old)
        {
            l.RowSigs = ShpRows.Sigs(shp);      // 옛 묶음(0.74.1 까지) — 지금 파일을 기준으로 남긴다(그 전에 바뀐 것은 알 수 없음)
            PipeLog.Line($"[관망] «{l.Name}» 줄 지문 없음 → 지금 파일로 남김({shp.Records.Count:N0}줄)");
            key = l.Name + "|" + ShpKey(l.Path) + "|" + l.RowSigs.Length + "|" + l.RowSigs.GetHashCode();
        }
        else
        {
            var a = ShpRows.Align(old, shp);
            if (!a.Same)
            {
                m = a;
                string note = $"«{l.Name}» 원본 SHP 가 불러온 뒤 바뀜 — 줄 다시 맞춤({a.Note()})" + (a.Gone > 0 ? " · 없어진 줄의 원본 열은 빈칸" : "");
                PipeLog.Line("[관망] " + note);
                Say(note, a.Gone > 0);      // 열쇠마다 한 번(_rowsSeen 이 기억)
            }
        }
        _rowsSeen[key] = m;
        return m;
    }
    private readonly Dictionary<string, ShpRows.Match?> _rowsSeen = new();
    private readonly HashSet<string> _rawCols = new();
    private readonly HashSet<string> _rawHidden = new();
    private void ShowMeterDbf(HydroLayer l)
    {
        ShapeFile? shp = null;
        string seenKey = l.Path;
        try
        {
            if (l.Path.Length > 0 && File.Exists(l.Path))
            {
                seenKey = ShpKey(l.Path);      // 파일(.shp · .dbf)이 바뀌면 다시 읽는다
                shp = SeenShp(l.Path);
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 계량기 DBF — " + ex.Message); shp = null; }
        if (shp == null || shp.Fields.Count == 0)
        {
            var plain = _p.Meters.Where(m => m.Layer == l.Name).Select(m => (new[] { m.Key, m.Layer }, m.At, false)).ToList();
            ListRows($"«{l.Name}» — {plain.Count:N0}개", new[] { "수용가번호", "레이어" }, new[] { 170.0, 150 }, plain, plain.Count);
            return;
        }
        var mine = _p.Meters.Where(m => m.Layer == l.Name).ToList();
        if (!GiveMeterRows(l, shp, mine))
        {
            // 원본 줄을 모르는 묶음(불러온 뒤 원본의 점 수가 달라진 옛 묶음) — 줄을 틀리게 짝짓느니 번호만 보인다
            var plain = mine.Select(m => (new[] { m.Key, m.Layer }, m.At, false)).ToList();
            ListRows($"«{l.Name}» — {plain.Count:N0}개 · 원본 줄 모름 → 다시 불러오면 표 수정 가능", new[] { "수용가번호", "레이어" }, new[] { 170.0, 150 }, plain, plain.Count);
            return;
        }
        int nf = shp.Fields.Count;
        _rows.Children.Clear(); _pickedRow = null;
        _listTitle.Text = $"«{l.Name}» — {mine.Count:N0}개";
        var match = RowsOf(l, shp);
        _meterCtx = (l, shp, match);
        string shownKey = seenKey + "|" + l.Name + "|" + l.KeyField + "|" + mine.Count;
        if (_meterShown != shownKey)      // 같은 묶음을 다시 누르면 표를 새로 채우지 않는다
        {
            // [검토 1210 ⑦ ⑤] 맨 앞 열 = 원본의 «지금 줄»(불러온 뒤 원본이 바뀌었으면 다시 맞춘 줄 · 없어진 줄은 −옛 줄) · 이름은 원본에 없을 것으로
            var heads = new List<string> { "원본줄" }; heads.AddRange(shp.Fields);
            _meterBy.Clear();
            var rows = new List<string[]>(mine.Count);
            foreach (var m in mine)
            {
                int now = match == null ? m.Row : match.Now(m.Row);
                int shownNo = now > 0 ? now : -m.Row;
                _meterBy[shownNo] = m;
                var cells = new string[nf + 1];
                cells[0] = shownNo.ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < nf; i++)
                    cells[i + 1] = shp.Fields[i] == l.KeyField ? m.Key : m.Props.TryGetValue(DbfKey + shp.Fields[i], out string? ev) ? ev : MeterRaw(m, shp, match, i);
                rows.Add(cells);
            }
            _meterGrid.Load(heads, 1, rows);
            _meterShown = shownKey; _meterGridLayer = l.Name;
        }
        _meterGrid.Visibility = System.Windows.Visibility.Visible;
        _meterInfo.Text = $"«{l.Name}» 계량기 {mine.Count:N0}개" + (l.KeyField.Length > 0 ? $" · 수용가번호 칸 «{l.KeyField}»" : " · 수용가번호 칸 미지정");
    }
    private readonly DbfGrid _meterGrid = new();
    /// <summary>표의 «번호»(원본 SHP 줄) → 계량기 · 지금 띄운 묶음(레이어 · 원본 · 줄 다시 맞춤).</summary>
    private readonly Dictionary<int, RawMeter> _meterBy = new();
    private (HydroLayer Layer, ShapeFile Shp, ShpRows.Match? Rows)? _meterCtx;
    private string _meterShown = "";
    /// <summary>지금 계량기 표에 든 묶음 이름 — [SHP 저장]이 다른 묶음의 표를 쓰지 않게 견준다.</summary>
    private string _meterGridLayer = "";

    /// <summary>원본 DBF 의 값 — 불러온 뒤 원본 줄이 바뀌었으면 지금 줄에서(없어진 줄 = 빈칸).</summary>
    private static string MeterRaw(RawMeter m, ShapeFile shp, ShpRows.Match? rows, int fi)
    {
        int r = m.Row;
        if (rows != null) r = rows.Now(r);
        return r >= 1 && r <= shp.Records.Count && fi >= 0 && fi < shp.Records[r - 1].Attr.Length ? (shp.Records[r - 1].Attr[fi] ?? "").Trim() : "";
    }

    /// <summary>
    /// 계량기마다 원본 줄 번호가 있는가 — 옛 묶음(0.74.2 까지 · 줄 번호 없음)은 «점이 있는 줄»의 차례로 채운다(불러올 때 그 차례로 만들었다).
    /// 점 수가 다르면(불러온 뒤 원본이 바뀜) 못 채움 = false.
    /// </summary>
    private static bool GiveMeterRows(HydroLayer l, ShapeFile shp, List<RawMeter> mine)
    {
        if (mine.Count == 0) return false;
        if (mine.All(m => m.Row > 0) && mine.Select(m => m.Row).Distinct().Count() == mine.Count) return true;
        var withPt = new List<int>();
        for (int r = 0; r < shp.Records.Count; r++) if (shp.Records[r].Parts.Count > 0 && shp.Records[r].Parts[0].Count > 0) withPt.Add(r + 1);
        if (withPt.Count != mine.Count) { PipeLog.Line($"[관망] «{l.Name}» 계량기 줄 번호 못 채움 — 계량기 {mine.Count:N0} · 원본의 점 {withPt.Count:N0}"); return false; }
        // [검토 1210 ③] 차례만 믿지 않는다 — 수용가번호(칸이 있으면)가 줄마다 같아야 짝짓는다(불러온 뒤 원본을 정렬 · 고쳤으면 틀린 짝이 굳으므로 번호만 보임)
        int ki = l.KeyField.Length > 0 ? shp.Fields.IndexOf(l.KeyField) : -1;
        if (ki >= 0)
            for (int i = 0; i < mine.Count; i++)
            {
                var at = shp.Records[withPt[i] - 1].Attr;
                if ((ki < at.Length ? (at[ki] ?? "").Trim() : "") != mine[i].Key) { PipeLog.Line($"[관망] «{l.Name}» 계량기 줄 번호 못 채움 — {i + 1}번째 수용가번호가 원본과 다름(원본이 바뀜)"); return false; }
            }
        for (int i = 0; i < mine.Count; i++) mine[i].Row = withPt[i];
        l.RowSigs = ShpRows.Sigs(shp);
        PipeLog.Line($"[관망] «{l.Name}» 계량기 줄 번호 채움(옛 묶음) — {mine.Count:N0}개");
        return true;
    }

    /// <summary>계량기 표의 값을 계량기 자료로 — 원본과 다른 칸만 지닌다. 수용가번호가 바뀐 계량기는 사용량을 다시 맞춰야 한다(옛 번호의 수요를 지움).</summary>
    private void MeterChanged()
    {
        if (_meterCtx is not { } cx) return;
        var heads = _meterGrid.Heads;
        var fis = heads.Select(h => cx.Shp.Fields.IndexOf(h)).ToList();
        int keys = 0;
        foreach (System.Data.DataRow dr in _meterGrid.Table.Rows)
        {
            if (!int.TryParse(dr[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no) || !_meterBy.TryGetValue(no, out var m)) continue;
            for (int c = 1; c < heads.Count; c++)
            {
                if (fis[c] < 0) continue;
                string nv = (dr[c] as string ?? "").Trim();
                if (nv == MeterRaw(m, cx.Shp, cx.Rows, fis[c])) m.Props.Remove(DbfKey + heads[c]); else m.Props[DbfKey + heads[c]] = nv;
                if (heads[c] == cx.Layer.KeyField && nv != m.Key) { m.Key = nv; m.Demand = 0; m.NoUsage = true; keys++; }
            }
        }
        if (keys > 0) { Rebuild(); Say($"수용가번호 {keys:N0}개 변경 → ④ 사용량 재적용 필요", true); }
    }
    private ScrollViewer? _rowsScroll;

    // ───────────────────────────────────────────────────────── 단계
    private void Go(int step)
    {
        if (step != _step) HydroBlink.Stop();      // 단계를 바꾸면 모형의 깜박임을 끈다
        _step = step;
        // ★[JACK 1209 «SHP 로 불러오면 빈 화면에서 깜박이며 위치만 나와 — 검증 · 보정으로 넘어가면 모형에 뿌려 줘야»]
        //   SHP 로 불러온 관은 모형에 선이 없다 → ② 에 처음 들어갈 때 한 번 «모형에 표시»를 켠다(체크를 일부러 끈 뒤에는 다시 켜지 않음)
        if (step == 1 && !_modelAuto && !_p.ShowInModel && _p.Layers.Any(q => q.Kind == "관" && q.Path.Length > 0))
        {
            _modelAuto = true;
            Dispatcher.BeginInvoke(new Action(() => Safe(() => { if (_p.ShowInModel) return; _mode.IsChecked = true; SetMode(true); }, later: true)), System.Windows.Threading.DispatcherPriority.Background);
        }
        var goClock = System.Diagnostics.Stopwatch.StartNew();
        Dispatcher.BeginInvoke(new Action(() => PipeLog.Line($"[관망] 단계 {step + 1} «{_pickLayer}» 그리기 {goClock.ElapsedMilliseconds} ms")), System.Windows.Threading.DispatcherPriority.ContextIdle);      // [JACK 1209 «전환할 때마다 느려져»] 재는 줄
        if (_rowsScroll != null) _rowsScroll.Visibility = System.Windows.Visibility.Visible;
        if (_demBox != null) _demBox.Visibility = step == 3 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        bool useStep = step == 3 && !EpaMode.Standalone;      // ④ 사용량 설정 — 큰 «작업» 상자 하나에 두 묶음
        _useHead.Visibility = useStep ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        _issueBar.Visibility = _step == 1 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (_useBox != null) { _useBox.BorderThickness = new Thickness(useStep ? 1 : 0); _useBox.Padding = useStep ? new Thickness(10, 8, 8, 8) : new Thickness(0); }
        if (_listCardTitle != null) _listCardTitle.Text = useStep ? "작업" : "목록";
        if (useStep) _sumJoinHead.Text = _sumJoin.Text;
        if (_listCard != null) _listCard.Margin = new Thickness(0, useStep ? 0 : 8, 0, 0);
        // 그 단계에서만 뜨는 문제 — 단계를 그릴 때마다 다시 잰다(다른 단계로 가면 내림)
        Problem("src", step == 4 ? (_p.Sources.Count == 0 ? "공급 점 미지정" : _p.Sources.Any(q => !q.Tank && q.Head <= 0) ? "배수지 LWL 미입력" : null) : null);
        Problem("diacol", null);
        if (step != 2) { Problem("gl", null); Problem("cs", null); }
        // ★[JACK 1202 스샷 «지정한 요소가 이미 다른 요소의 논리 자식입니다»] 칸(콤보 · 글상자)은 단계마다 같은 것을 다시 쓴다 →
        //   앞 단계의 틀에서 먼저 떼어 내야 새 틀에 넣을 수 있다(안 떼면 같은 단계를 두 번째 열 때 이 오류가 났다)
        if (_stepBody.Content is Panel old) Detach(old);
        _stepBody.Content = null;
        if (step != 0 && _view.Selected != null) { _view.Selected = null; _view.InvalidateVisual(); }
        if (_joinBox != null) _joinBox.Visibility = System.Windows.Visibility.Collapsed;      // [JACK 1210] 조인 알림은 사용량 팝업 · 목록 제목으로 옮김
        var picked0 = _p.Layers.FirstOrDefault(q => q.Name == _pickLayer);
        // [검토 1208 높음] 시설 · 블록 레이어는 SHP 경로가 있어도 «관경 칸 맞추기»가 아니다(전: [적용]을 누르면 블록 경계선이 관으로 들어감)
        bool dbfOn = step == 0 && !(picked0 != null && picked0.Path.Length > 0 && picked0.Kind is not ("시설" or "블록"));     // SHP 묶음을 골랐을 때만 옛 칸(속성 칸 맞추기)
        if (_dbfCard != null && _workCard != null && _listCard != null)
        {
            // ★[JACK 1209 «관로들도 계량기처럼 목록에 DBF 가 뜨게 · DBF 수정기를 붙여서 수정 · 저장 · 필터 · 다중 선택 바꾸기 모두»]
            bool layerDbf = step == 0 && !dbfOn && picked0 != null && picked0.Kind != "계량기";
            _dbfCard.Visibility = dbfOn || layerDbf ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            // [JACK 1210 «SAA005 에 작업 칸 필요 없잖아»] 관로 묶음은 «작업» 칸에 넣을 것이 없다(관경 칸 줄을 뺀 뒤 요약 한 줄뿐) → 칸을 접고 표를 위까지 올린다
            Grid.SetRow(_dbfCard, 0); Grid.SetRowSpan(_dbfCard, 2);
            _dbfCard.Margin = new Thickness(0);
            bool meterDbf = step == 0 && picked0 != null && picked0.Kind == "계량기";
            if (meterDbf) _dbfCard.Visibility = System.Windows.Visibility.Collapsed;
            if (_meterCard != null) _meterCard.Visibility = meterDbf ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            _workCard.Visibility = dbfOn || layerDbf || meterDbf || useStep ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            _listCard.Visibility = dbfOn || layerDbf || meterDbf ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            // ⑤ 의 목록 칸 = «안별 검토»(절점 · 관 목록은 없앰 — JACK 1204)
        }
        for (int i = 0; i < _stepBtns.Count; i++) { if (i == step) PipeUi.Primary(_stepBtns[i]); else _stepBtns[i].ClearValue(StyleProperty); }
        _guide.Text = step >= 0 && step < _stepBtns.Count ? $"{_stepBtns[step].Content} — {_stepBtns[step].ToolTip}" : "";      // [JACK 1210] 메시지 상자 윗줄 = 이 단계가 하는 일
        SetGroup(GroupOf(step));
        var p = new StackPanel();
        switch (step)
        {
            case 0:
                if (dbfOn) { _stepTitle.Text = ""; LoadDbf(); break; }
                _stepTitle.Text = "① 불러오기 · 속성 맞추기";
                {
                    var l = picked0!;
                    _mapField.Items.Clear(); _mapField.Items.Add("(미지정)");
                    try { foreach (string f in ShapeFile.ReadFields(l.Path)) _mapField.Items.Add(f); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    string cur = l.Kind == "계량기" ? l.KeyField : l.DiaField;
                    _mapField.SelectedIndex = Math.Max(0, _mapField.Items.IndexOf(cur));
                    // ★[JACK 1210 «가져올 때 팝업창에서 이미 다 고르는데 왜 또 저기에서 한 번 더?»] 관로는 불러올 때 속성 짝짓기 창에서 구경 · 관재질 · 관리번호를 이미 고른다 → 여기서 다시 안 묻는다
                    //   (바꾸려면 묶음을 지우고 다시 불러오거나 표에서 값을 고침). 계량기는 불러올 때 묻는 창이 없어 수용가번호 칸만 여기서 고른다
                    // ★[JACK 1210 «작업 › 불러오기 · 속성 맞추기는 없애고 관로처럼 DBF 속성편집기»] 계량기 = 표 카드 하나(수용가번호 칸은 불러올 때 팝업에서 고름 · [SHP 저장]은 그 카드에)
                    p.Children.Add(_sumLoad);
                    if (l.Kind == "계량기") ShowMeterDbf(l);
                    else { Problem("diacol", l.DiaField.Length == 0 ? "관경 칸 미지정" : null); LoadDbf(); }
                }
                break;
            case 1:
                _stepTitle.Text = "② 관망도 검증 · 보정";
                // ★[JACK 1203 «검사 종류 옆에 오차범위 · 보정범위 등을 박스 테두리로 묶어서 한 줄에»]
                {
                    var opts = Row(PipeUi.Lab("오차범위(m)"), _tol, PipeUi.Lab("보정범위(m)"), _gap);
                    foreach (FrameworkElement fe in opts.Children) fe.Margin = new Thickness(fe.Margin.Left, 0, fe.Margin.Right, 0);
                    var box = new Border { Child = opts, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 4, 5), Margin = new Thickness(8, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
                    box.Margin = new Thickness(0, 0, 0, 6); p.Children.Add(Row(box));
                }
                p.Children.Add(Row(B("검색", "오류를 찾아 목록에 — 줄을 누르면 뷰가 그 자리로", () => { using (new BusyBar(this, "관망 검증 중")) { Check(dump: true); BusyBar.Stage("목록 작성 중", 85, 100); ShowIssues(); } }, true),
                    B("SHP 저장", "보정한 관(나눈 관 · 지운 관 · 늘린 끝 그대로)과 속성을 SHP 한 벌(.shp · .shx · .dbf)로 — 나눈 관의 관리번호는 «원래번호_1 · _2» · 저장한 파일로 이어서 작업", SavePipeShp)));
                p.Children.Add(_sumCheck);
                ShowIssues();
                break;
            case 2:
                _stepTitle.Text = "③ 지반고(GL)";
                Sums();
                // ★[JACK 1203 «가져온 원지반 있다고 표시해 주고 선택 · 없으면 GL 가져오기 · 쓸 지표면 옵션은 없애 · 관 중심 깊이 → 토피고 반영(체크 · 디폴트 꺼짐)»]
                var glSurfs = RouteBuilder.Surfaces(_doc.Database);
                p.Children.Add(new TextBlock
                {
                    Text = glSurfs.Count > 0 ? "원지반 " + string.Join(" · ", glSurfs.Select(q => "«" + q.Name + "»")) : "",
                    Foreground = PipeUi.Accent, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 8), Visibility = glSurfs.Count > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed,
                });
                // ★[JACK 1207(스샷) «좌표계는 지금 무슨 좌표계인지 표현하고 바꿀 수 있는 버튼 · 토피고 반영과 GL 가져오기를 그룹박스로 · GL 가져오기는 GL 적용된 상태인지 상태 창을 같이»]
                Border GlBox(string title, params UIElement[] kids)
                {
                    var sp = new StackPanel();
                    sp.Children.Add(new TextBlock { Text = title, Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 7) });
                    foreach (var k in kids) sp.Children.Add(k);
                    return new Border { Child = sp, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 6), Margin = new Thickness(0, 0, 0, 8) };
                }
                // 좌표계를 모르는 도면(도면 좌표계 없음 · 자료 좌표계도 안 고름)은 이 단계에 처음 들어올 때 한 번 저절로 찾아본다
                if (!_csTried && !PipeLog.Headless && _p.Pipes.Count > 0 && _p.Epsg == 0 && HydroOps.DrawingEpsg(_doc.Database) == 0) { _csTried = true; try { GuessCs(); } catch (System.Exception ex) { _csNote = "좌표계 자동 탐색 불가 — 사유: " + ex.Message; } }
                // ★[JACK 1208 «가져온 SHP 의 좌표계를 기본적으로 인식 — prj 가 없는 SHP 이나 도면이더라도 일단 찾아보고 · 위성지도 단추로 좌표계가 맞는지 검토 · 그 뒤에 표고 가져오기»]
                // 화면에는 찾은 결과만(«→ …» 안내 꼬리는 뺌) · 못 찾음 · 확실하지 않음은 상태 칸으로
                bool csLost = _csNote.Contains("탐색 실패") || _csNote.Contains("탐색 불가"), csUnsure = _csNote.Contains("불확실");
                Problem("cs", csLost ? "좌표계 미확인" : csUnsure ? "좌표계 불확실 — 확인 필요" : null);
                // ★[JACK 1211 «좌표계 정의가 뒤에서 되니까 — 맨 처음에 · 레이어와 불러온 목록 사이에 좌표계 설정을»] 좌표계 상자는 왼쪽 칸으로 감(FillCs) — 여기서는 문제 알림만
                _depth.IsEnabled = _cover.IsChecked == true;
                _cover.VerticalAlignment = VerticalAlignment.Center; _cover.Margin = new Thickness(0, 0, 8, 6);
                _glState.Margin = new Thickness(0, 0, 0, 6); _glState.VerticalAlignment = VerticalAlignment.Center; _glState.FontSize = 12; _glState.TextWrapping = TextWrapping.Wrap;
                // ★[JACK 1208 «GL 가져오기는 서버에서 노드 ELV. 가져오기로 이름을 바꾸고 · 상태 창을 만들어서 현재 원지반으로 사용할지 서버용으로 사용할지 사용자가 고를 수 있게»]
                bool hasSurf = glSurfs.Count > 0;
                if (_p.GlFrom == "SURF" && !hasSurf) _p.GlFrom = "SERVER";      // [검토 1208 ⑨] 원지반이 없어졌으면 서버로(모든 절점이 조용히 0 이 되지 않게)
                string fromNow = _p.GlFrom == "DEM" ? "DEM" : _p.GlFrom == "SERVER" ? "SERVER" : _p.GlFrom == "SURF" ? "SURF" : hasSurf ? "SURF" : "SERVER";
                var rbSurf = new RadioButton { Content = "원지반" + (hasSurf ? "" : "(해당 없음)"), GroupName = "DhGlFrom", IsChecked = fromNow == "SURF", IsEnabled = hasSurf, Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 14, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "절점 표고를 도면의 원지반(지표면)에서 읽음 — 지표면 밖의 절점은 표고 없음" };
                var rbServer = new RadioButton { Content = "서버", GroupName = "DhGlFrom", IsChecked = fromNow == "SERVER", Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 14, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "절점 표고를 서버의 등고선에서 읽음 — [서버에서 노드 ELV. 가져오기]" };
                //   고르기만 한다 — 서버 받기는 단추로(받아 둔 것이 있으면 위의 조건으로 바로 반영). 거절(도면에서 명령 실행 중)돼도 나중에 들어가게 later
                var rbDem = new RadioButton { Content = "해외 DEM", GroupName = "DhGlFrom", IsChecked = fromNow == "DEM", Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 14, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = "절점 표고를 해외 공개 DEM(약 30 m 격자 · 오차 수 m)에서 읽음 — 서버에 등고선이 없는 곳(접경지역 등)" };
                rbDem.Click += (_, _) => Safe(() => { _p.GlFrom = "DEM"; _built = null; Go(2); }, later: true);
                rbSurf.Click += (_, _) => Safe(() => { _p.GlFrom = "SURF"; _built = null; Go(2); }, later: true);
                rbServer.Click += (_, _) => Safe(() => { _p.GlFrom = "SERVER"; _built = null; Go(2); }, later: true);
                p.Children.Add(GlBox("절점 표고(ELV.)",
                    Row(PipeUi.Lab("쓸 곳"), rbSurf, rbServer, rbDem),
                    Row(B("서버에서 노드 ELV. 가져오기", "절점 자리의 표고를 서버 등고선에서 가져옴(쓸 곳 = 서버로 바뀜 · 받아 둔 것은 버리고 다시 · 일부만 받았으면 모자란 칸만)", () => { _p.GlFrom = "SERVER"; if (HydroOps.GlPartial) HydroOps.GlRetryNow(); else HydroOps.ClearField(_doc.Database); _built = null; using (new BusyBar(this, "서버에서 절점 표고 수신 중")) Build(); Go(2); }, !hasSurf),
                        B("해외 DEM 에서 가져오기", "서버에 등고선이 없는 곳(접경지역 등) — 해외 공개 DEM(약 30 m 격자)에서 절점 표고를 읽음(쓸 곳 = 해외 DEM 으로 바뀜 · 격자가 성겨 높이 오차가 수 m 있음)", () => { _p.GlFrom = "DEM"; _built = null; using (new BusyBar(this, "해외 DEM 에서 절점 표고 수신 중")) Build(); Go(2); })),
                    _glState,
                    Row(_cover, _depth, PipeUi.Lab("m"))));
                // [검토 1208 ④] 저절로 다시 만드는 것은 «고른 쪽의 자료가 이미 있을 때»만(서버 받기가 단추 없이 돌지 않게 · 받아 둔 등고선이 있으면 토피만 바꿔도 다시 반영)
                if (_built == null && _raw.Pipes.Count > 0 && (fromNow == "SURF" ? hasSurf : fromNow != "DEM" && HydroOps.Field(_doc.Database).LineCount > 0 && !HydroOps.GlPartial)) Build();      // 해외 DEM 은 단추로만(받기가 저절로 돌지 않게 — 검토 1208)
                ShowGl();
                break;
            case 3:
                if (EpaMode.Standalone)
                {
                    // 홈의 EPANET: 기존 관망 — 사용량 엑셀을 수용가번호로 잇는다
                    _stepTitle.Text = "④ 자료조인 — 수요";
                    p.Children.Add(Row(B("사용량 가져오기", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV — 팝업에서 칸 · 단위 · 적용월을 고르고 [적용]", OpenUsage, true),
                        PipeUi.Lab("수요량(㎥/d)"), _demand, B("수요점 지정", "자리를 찍고 그 자리에 수요량을 넣음(여러 번 · Enter 로 끝)", PickDemand), B("도로 받기", "관망 범위의 도로를 받음 — 급수관이 도로를 따라 나뭇가지처럼", () => FetchRoads())));
                    p.Children.Add(_sumJoin);
                    ShowJoined(); FillDem();
                }
                else
                {
                    // ★[JACK 1203 «설계 시에는 신설이라 엑셀로 불러올 게 없으니 사용량 설정 · 수요점 생성 — 마커 안에 번호 · 목록 · 뷰에 번호 · 값은 목록에서»]
                    _stepTitle.Text = "④ 사용량 설정";
                    // ★[JACK 1210 «사용량 설정 단계는 수요점 생성밖에 없는데 — 그와 별개로 엑셀에서 자료 가져와서 월을 지정하고 ㎥/일로»] 계량기를 불러온 도면이면 사용량 엑셀 줄도
                    // ★[JACK 1210 «사용량 가져오기 = 별도 팝업(엑셀 · 시트 · 칸 · 단위 · 적용월 · 시간계수 · 적용) · 닫으면 목록에는 조인 결과만 · 그 밑에 수요점 생성 칸 + 수요점 목록»]
                    //   [JACK 1210 스샷] 단추 · 요약은 아래 큰 «작업» 상자의 «사용량 설정» 묶음에(작업 칸은 접음)
                    ShowJoined(); FillDem();
                    if (DemPoints().Any()) DrawDemandMarks();
                }
                break;
            case 4:
                // ★[JACK 1204 «수요 배수 → 첨두부하율 · 조도 일괄 → 조도계수(기본 130) · 반복 · 정확도는 빼(EPANET 옵션에서) · 목록 없앰»]
                _stepTitle.Text = "⑤ INP 생성 — 공급 점 · 옵션";
                // ★[JACK 1210 «공급점 지정은 그룹박스로 «공급점 지정» · «SHP로 가져오기» 두 가지로 나눠 — 가시성 · 처음 쓰는 사람이 고르는 건지 뭔지 헷갈림»]
                {
                    Border Group(string title, params UIElement[] items)
                    {
                        var sp = new StackPanel();
                        sp.Children.Add(new TextBlock { Text = title, Foreground = PipeUi.Accent, FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) });
                        sp.Children.Add(Row(items));
                        return new Border { Child = sp, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 6, 2), Margin = new Thickness(0, 0, 8, 8) };
                    }
                    // ★[JACK 1211 스샷 «공급점 옵션도 수요점 수동추가처럼 — 그룹박스 «공급점(배수지) 설정» 안에 도면에서 찍기 · SHP 파일 · 도면 객체 선택 세 단추를 나란히 ·
                    //   수두 입력 칸은 없애고 그 아래 목록표(연번 · 관리번호 · LWL · 삭제) — 어느 방법으로 넣든 차례대로 목록에 · LWL 은 목록에서 입력»]
                    var g1 = Group("공급점(배수지) 설정",
                        B("도면에서 찍기", "배수지 · 수원 자리를 도면에서 찍음 — 가장 가까운 절점이 수위 고정 점", PickSource, true),
                        B("SHP 파일", "배수지 SHP(SA114) — 그 자리가 공급 점", () => LoadNeed(HydroNeeds.Of("RESV")!, null)),
                        B("도면 객체 선택", "도면에서 배수지의 점 · 블록 · 원을 고름 — 그 자리가 공급 점", () => PickNeed(HydroNeeds.Of("RESV")!)));
                    g1.Margin = new Thickness(0, 0, 0, 8);
                    p.Children.Add(g1);
                    p.Children.Add(SourceTable());
                    // ★[JACK 1211 «급수관 작성 기능을 INP 생성에서 빼고 처음 불러오기의 급수관 줄에 [급수관만 자동] 단추로»] 이 자리에 있던 «급수관 작성(길 이용)» 묶음은 ① 로 감(ServicePopup)
                }
                p.Children.Add(Row(PipeUi.Lab("공식"), _headloss, PipeUi.Lab("첨두부하율"), _mult, PipeUi.Lab("조도계수"), _rough));
                // ★[JACK 1204 «골격화는 캐드에서 하고 그걸 도킹 팝업에서 구동하는 EPANET 으로 보내서 화면을 둘로 나눠 연동»] 설계 쪽 [INP 생성] = INP 파일 → 도킹 창의 원본 EPANET(DHEPADOCK).
                //   홈 EPANET 모드 안에서 연 작성기(File › New)는 전처럼 그 모드로 돌아간다
                p.Children.Add(Row(B("INP 생성", "지금 자료로 INP 를 만들어 오른쪽 도킹 창의 EPANET 으로 엶 — EPANET 에서 Run 하면 수압 · 유속이 도면에 · 고친 관경도 받음", () => { if (_p.Sources.Any(q => !q.Tank && q.Head <= 0)) { Say("INP 생성 불가 — 사유: 배수지 LWL 미입력(목록표에 입력)", true); return; } using (new BusyBar(this, "INP 생성 중(도로 · 지반고 · 관망)")) Build(roads: true); if (EpaMode.Of(_doc) != null) { After = "DHEPANET"; AfterArgs = new() { ["on"] = "1" }; } else { After = "DHEPADOCK"; AfterArgs = new(); } Close(); }, true),
                    B("INP 저장", "EPANET 입력 파일(.inp)로 저장 — EPANET 프로그램에서도 열림", SaveInp)));
                ShowCases();
                break;
            case OldRunStep:      // 옛 «⑥ EPANET 해석 · 판정»(단계 띠에서 뺀 화면 — JACK 1204) · 진단 단계가 5번부터라 번호를 따로 둠
                _stepTitle.Text = "⑥ EPANET 해석 · 판정";
                p.Children.Add(Row(PipeUi.Lab("압력(m) 최소"), _pMin, PipeUi.Lab("최대"), _pMax, PipeUi.Lab("유속(m/s) 최대"), _vMax, PipeUi.Lab("동수경사(m/km)"), _grad));
                p.Children.Add(Row(B("해석 실행", "EPANET 으로 정상 상태 해석", Run, true), B("관로 결과", "관마다 유량 · 유속 · 손실", () => ShowPipes(false)), B("부적합만", "기준에 안 맞는 관 · 절점만", () => ShowPipes(true)), B("절점 결과", "절점마다 수두 · 압력", ShowNodes)));
                p.Children.Add(_mode);
                p.Children.Add(_sumRun);
                if (_res != null) ShowPipes(false);
                break;
            default:
                DiagGo(step, p);      // 진단 길의 단계(HydroStudio.Diag.cs)
                break;
        }
        _stepBody.Content = p;
        FillLayers(_raw.Pipes.Count(q => q.Source == HydroProject.RouteSource));
    }

    private static void Detach(Panel panel)
    {
        foreach (UIElement c in panel.Children)
        {
            if (c is Panel inner) Detach(inner);
            else if (c is Border bd && bd.Child is Panel bp) { Detach(bp); bd.Child = null; }
        }
        panel.Children.Clear();
    }

    private void SurfChanged(object sender, SelectionChangedEventArgs e) { if (_surf.SelectedItem is ComboBoxItem it) _p.SurfaceHandle = (string)it.Tag; }

    // ───────────────────────────────────────────────────────── 뷰
    private List<List<P2>> _joins = new();      // 끊긴 기존 급수관을 물길까지 이어 그린 선(ServiceTree)
    private void Picture()
    {
        var lines = new List<(List<P2>, Color, double)>();
        var dots = new List<(P2, Color, double)>();
        var why = new Dictionary<string, bool>();
        if (_verdicts != null) foreach (var v in _verdicts) if (v.IsPipe) why[v.Id] = v.Ok;
        var cut = _built != null ? new HashSet<int>(_built.Cut) : new HashSet<int>();
        var idOfRaw = new Dictionary<int, string>();
        if (_built != null) for (int k = 0; k < _built.Net.Pipes.Count; k++) idOfRaw[_built.PipeOf[k]] = _built.Net.Pipes[k].Id;
        // [JACK 1211] 급수관 자동 작성 때 받은 것(도로 · 도로 경계 · 건물 · 임목지)은 불러온 목록의 보기 칸을 켰을 때만 그린다(처음엔 꺼짐)
        if (_showExtra.Contains("@도로")) foreach (var r in _raw.Roads) lines.Add((r.Pts, Color.FromRgb(0x4A, 0x50, 0x56), 0.8));
        void Rings(List<RoadArea> areas, Color c)
        {
            foreach (var a in areas)
                foreach (var ring in a.Rings)
                {
                    if (ring.Count < 3) continue;
                    var closed = new List<P2>(ring.Count + 1); closed.AddRange(ring); closed.Add(ring[0]);
                    lines.Add((closed, c, 0.7));
                }
        }
        if (_showExtra.Contains("@도로경계")) Rings(_p.RoadAreas, Color.FromRgb(0x6A, 0x72, 0x78));
        if (_showExtra.Contains("@건물")) Rings(_p.Buildings, Color.FromRgb(0x8C, 0x6E, 0x50));
        if (_showExtra.Contains("@임목지")) Rings(_p.Forests, Color.FromRgb(0x4E, 0x9A, 0x52));
        // 진단용 준비물: 블록경계(초록 선) · 점 시설(종류마다 색)
        var squares = new List<(P2, Color, double)>();
        bool Seen(string layer) => _hideLayers.Count == 0 || !_hideLayers.Contains(layer);
        foreach (var z in _p.Zones) if (z.Pts.Count >= 2 && Seen(z.Layer)) lines.Add((z.Pts, HydroNeeds.ColorOf("BLOCK"), 1.4));
        // ★[JACK 1210] 점 시설의 기호: 누수지점 = 보라 별 · 제수밸브 = 파랑 채운 나비 · 수압민원 = 빨강 별 · 수질민원 = 파랑 별(그 밖은 전처럼 점)
        var marks = new List<(P2, Color, int)>();
        foreach (var f in _p.Facilities.Take(20000))
        {
            if (!Seen(f.Layer)) continue;
            var at = new P2(f.X, f.Y);
            switch (f.Kind)
            {
                case "LEAK": marks.Add((at, Color.FromRgb(0xB0, 0x5C, 0xFF), 1)); break;
                case "VALVE": marks.Add((at, Color.FromRgb(0x2F, 0x7B, 0xFF), 2)); break;
                case "CP": marks.Add((at, Color.FromRgb(0xFF, 0x3B, 0x30), 1)); break;
                case "CQ": marks.Add((at, Color.FromRgb(0x2F, 0x7B, 0xFF), 1)); break;
                case "RESV": break;      // [JACK 1211 스샷 «ㄷ 세운 것에 파란 점»] 배수지는 공급점 기호(코드표 SA114)가 따로 그려진다 — 시설 점은 안 겹쳐 그림
                default: dots.Add((at, HydroNeeds.ColorOf(f.Kind), 3)); break;
            }
        }
        // 관 색: 구경분리 켬 = 구경마다 다른 색(구경 차례에 색상환을 황금각으로 돌려 이웃 구경끼리 멀리 · 구경 없는 관만 회색) · 끔 = 송·배수관 파랑 · 급수관 하늘
        bool byDia = _diaSplit.IsChecked == true;
        var svc = new HashSet<string>(_p.Layers.Where(l => l.Service).Select(l => l.Name));
        var heldPipes = _p.Pipes.Where(q => _p.Held(q) && q.Pts.Count >= 2).ToList();
        var dias = _raw.Pipes.Concat(heldPipes).Where(q => q.DiaMm >= 1).Select(q => q.DiaMm).Distinct().OrderBy(d => d).ToList();
        var diaColor = new Dictionary<double, Color>();
        for (int k = 0; k < dias.Count; k++) diaColor[dias[k]] = Hsv(205 + k * 137.508, k % 2 == 0 ? 0.78 : 0.60, 0.97);
        Color noDia = Color.FromRgb(0x8A, 0x90, 0x96), main = Color.FromRgb(0x00, 0x00, 0xFF), sky = Color.FromRgb(0x00, 0xFF, 0xFF);      // [JACK 1210 스샷 «캐드로 따지면 파란색은 5번 · 하늘색은 4번 색상 톤»]
        Color PipeColor(RawPipe q) => byDia ? (q.DiaMm >= 1 && diaColor.TryGetValue(q.DiaMm, out var dc) ? dc : noDia) : svc.Contains(q.Layer) ? sky : main;
        foreach (var q in heldPipes) if (Seen(q.Layer)) lines.Add((q.Pts, PipeColor(q), 1.0));      // 해석에서 뺀 급수관도 뷰에는 보인다
        if (_links == null)
        {
            // [JACK 1210] 도로 경계 면이나 기존 급수관이 있으면 급수관 나뭇가지(ServiceTree) — 끊긴 급수관을 이어 그린 선도 함께
            _joins = new List<List<P2>>();
            if (_raw.Pipes.Count == 0 || (_raw.Meters.Count == 0 && _raw.Services.Count == 0)) _links = new List<NetRepair.MeterLink>();
            else if (_built != null) { _links = _built.Links; _joins = _built.Joins; }
            else { var tree = ServiceTree.Cached(_raw, _p.Options); _links = tree.Links; _joins = tree.Joins; }      // [JACK 1214] 도로 경계가 없어도 늘 나뭇가지 방식(전: 경계 0면이면 옛 곧은 선 방식)
        }
        // [JACK 1211] 급수관 = 이어진 꺾은선(긴 길부터 한 줄 · 나머지는 닿는 데까지) — 토막마다 선 하나였던 것을 줄임(뷰도 가벼워짐)
        var svcPolys = NetRepair.ServicePolys(_links);
        // ★[JACK 1211 «급수관 작성하기를 하지도 않았는데 검증 단계에 급수관(자동)이 있어»] 만든 급수관은 ⑤ 의 [급수관 작성하기]를 한 뒤에만 보인다 —
        //   전에는 길 자료가 없어도 계량기 → 가까운 관의 곧은 선을 늘 그렸다(수요를 싣는 계산은 그대로 · 그림만 뺌)
        if (!ServiceMade || !_showExtra.Contains("@자동")) svcPolys.Clear();
        // ★[JACK 1210 «급수관을 가져온 것(원본)과 프로그램이 만들어낸 것을 별도로 구분»] 만든 급수관 = 노랑 · 가져온 급수관 = 하늘
        var autoC = Color.FromRgb(0xFF, 0xD8, 0x4A);
        if (ServiceMade && _showExtra.Contains("@자동")) foreach (var j in _joins) if (j.Count >= 2) lines.Add((j, autoC, 1.3));
        foreach (var sp in svcPolys) lines.Add((sp, autoC, 1.0));
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var p = _raw.Pipes[i];
            if (p.Pts.Count < 2 || !Seen(p.Layer)) continue;
            if (cut.Contains(i)) lines.Add((p.Pts, Color.FromRgb(0xFF, 0x9A, 0x2E), 2.4));
            else if (idOfRaw.TryGetValue(i, out string? pid) && why.TryGetValue(pid, out bool ok)) lines.Add((p.Pts, ok ? Color.FromRgb(0x3F, 0xD0, 0x7A) : Color.FromRgb(0xFF, 0x4A, 0x40), ok ? 1.6 : 3.2));
            else lines.Add((p.Pts, PipeColor(p), svc.Contains(p.Layer) ? 1.0 : 1.5));
        }
        // ★[JACK 1210 «뷰에서 계량기는 네모 채움 없는 블록 — 지하시설물 코드표 dwg 참고»] 참고자료\붙임2 지하시설물 상수도코드표.dwg 의 블록 SA122 = 닫힌 네모(채움 없음) → 속 빈 네모로
        foreach (var m in _raw.Meters) if (m.Layer != DemLayer && Seen(m.Layer)) squares.Add((m.At, Colors.White, 1.5));      // 늘 흰 네모 · ★[JACK 1211 «뷰창에 보이는 계량기 객체 사이즈를 50% 줄여»] 3 → 1.5
        // ★[JACK 1210 스샷 «독립 관로 그룹 누를 때마다 원이 생겨»] 독립 관로는 관마다 고리를 안 그린다 — 떨어진 덩어리를 전부 올리게 된 뒤로 관 수만큼(수천 개) 고리가 깔렸다.
        //   ★[JACK 1211 스샷 «보라색 원이 엄청 생겼어»] 먼 계량기도 고리를 안 그린다 — 급수관을 안 불러온 자료에서는 계량기 대부분(8,321개)이 «먼 계량기»라 고리가 뷰를 덮었다(줄을 누르면 그 자리로 간다)
        //   덩어리는 줄을 누르면 고른 선으로 보이고, 끊긴 자리는 [미리보기]의 말구름이 가리킨다
        if (_step == 1) foreach (var iss in _issues.Where(i => i.Kind != NetCheck.Isolated && i.Kind != NetCheck.MeterFar).Take(4000)) dots.Add((iss.At, iss.Fixable ? Color.FromRgb(0xFF, 0xD8, 0x4A) : Color.FromRgb(0xE0, 0x6A, 0xFF), -4));
        _view.Reservoirs = _raw.Sources.Select(s2 => s2.At).ToList();      // ★[JACK 1204 «파란 점이 아니라 EPANET 의 레저버 마크로»]
        var labels = new List<(P2, string)>();
        foreach (var m in _raw.Meters) if (m.Layer == DemLayer) { dots.Add((m.At, Color.FromRgb(0x27, 0xC8, 0xE6), 4.5)); labels.Add((m.At, m.Key + "  " + (m.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture) + " ㎥/d")); }
        _view.Labels = labels;
        // 보정 미리보기(검증 목록의 [미리보기]에 마우스를 올린 동안) — 지워질 관 = 분홍 · 보정 뒤 = 초록
        // ★[JACK 1208 «선만 띡 색칠돼 나오니 뭔지 모르겠어»] 무엇을 하는지 글(뷰 왼쪽 위) · 끝을 옮기면 화살표 · 나누면 나뉜 두 쪽을 다른 색 + 나누는 자리 흰 점
        // ★[JACK 1208 «그런 식으로 미리보기가 영상 형태로»] 움직이는 그림은 뷰가 그린다(HydroNetView.Play) — 여기서는 무엇이 움직일지만 넘긴다:
        //   지워질 관(Fades) · 옮기는 끝(Slides) · 나뉜 두 쪽(Stages — 원래 이름을 물려받은 앞 토막 = 초록 · 새 토막 = 하늘) · 나누는 자리(Ticks)
        var split = Color.FromRgb(0x4D, 0xD8, 0xFF);
        _view.Caption = _preview?.Caption ?? "";
        _view.Slides = _preview?.Shifts ?? new();
        _view.Ticks = _preview?.Ticks ?? new();
        _view.Fades = _preview?.Gone.Select(q => q.Pts).ToList() ?? new();
        var thirdC = Color.FromRgb(0xFF, 0xA6, 0x3D);      // 셋째 색(주황) — 원인 관 · 끝을 옮긴 관
        _view.Stages = _preview == null ? new() : _preview.Halves.Select(pts => (pts, Color.FromRgb(0x4D, 0xFF, 0x9A))).Concat(_preview.Neo.Select(q => (q.Pts, split))).Concat(_preview.Third.Select(pts => (pts, thirdC))).ToList();
        if (_preview == null) _view.Play();      // [검토 1208 ⑫] 미리보기가 꺼지면(검증 · 보정 · 마우스 뗌) 움직이는 그림도 반드시 멈춘다
        // 색 범례(뷰 오른쪽 위)
        var leg = new List<(Color, string)>();
        if (_preview != null)
        {
            if (_preview.Ticks.Count > 0) { leg.Add((Color.FromRgb(0x4D, 0xFF, 0x9A), "분할 관로 ①")); leg.Add((split, "분할 관로 ②")); }
            if (_preview.Third.Count > 0) leg.Add((thirdC, _preview.Shifts.Count > 0 ? "끝점 보정 관로" : "원인 관로"));
            if (_preview.Gone.Count > 0) leg.Add((Color.FromRgb(0xFF, 0x4F, 0xC8), "삭제 대상 관로"));
        }
        if (byDia)
        {
            foreach (double d in dias.Take(40)) leg.Add((diaColor[d], "D" + d.ToString("0", CultureInfo.InvariantCulture)));
            if (_raw.Pipes.Concat(heldPipes).Any(q => q.DiaMm < 1)) leg.Add((noDia, "구경 미입력"));
        }
        else
        {
            if (_raw.Pipes.Any(q => !svc.Contains(q.Layer))) leg.Add((main, "송·배수관"));
            if (heldPipes.Count > 0 || _raw.Pipes.Any(q => svc.Contains(q.Layer))) leg.Add((sky, "급수관(원본)"));
        }
        if (_verdicts != null) { leg.Add((Color.FromRgb(0x3F, 0xD0, 0x7A), "적합")); leg.Add((Color.FromRgb(0xFF, 0x4A, 0x40), "부적합")); }
        if (cut.Count > 0) leg.Add((Color.FromRgb(0xFF, 0x9A, 0x2E), "제외 관로"));
        if (ServiceMade && svcPolys.Count + _joins.Count > 0) leg.Add((autoC, "급수관(자동)"));
        _viewLegend.Children.Clear();
        _viewLegend.Children.Add(_diaSplit);
        foreach (var (c, t) in leg)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            row.Children.Add(new Border { Width = 18, Height = 4, Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = t, Foreground = PipeUi.Ink, FontSize = 11 });
            _viewLegend.Children.Add(row);
        }
        if (_viewLegend.Parent is Border lb) lb.Visibility = System.Windows.Visibility.Visible;
        _view.Lines = lines; _view.Dots = dots; _view.Squares = squares; _view.Marks = marks;
        _view.InvalidateVisual();
    }

    private void SetMode(bool on)
    {
        _p.ShowInModel = on;
        _modelDirty = false;
        if (on) { DrawToModel(false); return; }
        using (var tr = _doc.Database.TransactionManager.StartTransaction()) { CivilUtil.EraseGroup(_doc.Database, tr, HydroOps.Group); tr.Commit(); }
        try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say("모형 표시 해제 완료");
    }

    /// <summary>
    /// ★[중간 점검 1209 W9] «모형에 표시»가 켜져 있으면 Rebuild · 해석 · 진단마다 모형의 관망 그림(관 수만 개)을 통째로 지우고 다시 그려,
    /// 한 동작에 두세 번씩 다시 그리며 멈칫했다 → 표시만 해 두고 창이 한가할 때 한 번만 그린다(마지막 자료로). 화면 없는 자가 시험은 전처럼 바로.
    /// 명령이 도는 중이면 Safe 가 미뤄 두었다가 다음 단추 · 창을 닫을 때 그린다.
    /// </summary>
    private bool _modelDirty;
    private void ModelLater()
    {
        if (PipeLog.Headless) { DrawToModel(true); return; }
        if (_modelDirty) return;
        _modelDirty = true;
        Dispatcher.BeginInvoke(new Action(() => Safe(() => { if (!_modelDirty) return; _modelDirty = false; if (_p.ShowInModel) DrawToModel(true); }, later: true)),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// ★[JACK 1214 «SAA005(자동작성)도 OD — 구경 · 행정구역(읍면동) …»] 계량기 자리 → (구경 · 행정구역). 계량기 SHP 의 칸에서 읽는다
    /// (구경 = 이름에 «구경»이 든 칸 · 행정구역 = «행정구역» 또는 «읍면동»이 든 칸 · 표에서 고친 값이 먼저). 그런 칸이 없으면 빈칸.
    /// </summary>
    private Func<P2, (string Dia, string Dong)> MeterAttrs()
    {
        var map = new Dictionary<(long, long), (string, string)>();
        static (long, long) K(P2 q) => ((long)Math.Round(q.X * 100), (long)Math.Round(q.Y * 100));
        try
        {
            foreach (var l in _p.Layers.Where(x => x.Kind == "계량기" && x.Path.Length > 0))
            {
                var shp = SeenShp(l.Path);
                if (shp == null || shp.Fields.Count == 0) continue;
                int di = shp.Fields.FindIndex(f => f.Contains("계량기구경")); if (di < 0) di = shp.Fields.FindIndex(f => f.Contains("구경"));
                int gi = shp.Fields.FindIndex(f => f.Contains("행정구역")); if (gi < 0) gi = shp.Fields.FindIndex(f => f.Contains("읍면동"));
                if (di < 0 && gi < 0) continue;
                var mine = _p.Meters.Where(m => m.Layer == l.Name).ToList();
                if (!GiveMeterRows(l, shp, mine)) continue;
                var match = RowsOf(l, shp);
                string V(RawMeter m, int fi) => fi < 0 ? "" : m.Props.TryGetValue(DbfKey + shp.Fields[fi], out string? ev) ? (ev ?? "").Trim() : MeterRaw(m, shp, match, fi);
                foreach (var m in mine) map[K(m.At)] = (V(m, di), V(m, gi));
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 급수관 객체 자료 — 계량기 칸 읽기: " + ex.Message); }
        return at => map.TryGetValue(K(at), out var v) ? v : ("", "");
    }

    /// <summary>
    /// ★[JACK 1214 «모든 DBF 속성편집기에서 필터나 다중 · 개별 선택 후 마우스 오른쪽 버튼 기능에 도면에서 객체 선택하기»]
    /// 표에서 고른 줄의 객체를 도면에서 고른 상태로 — 도면에서 고른 관은 그 객체(핸들) · 그 밖은 같은 자리의 객체(관 = 양 끝이 같은 선 · 점 = 자리가 같은 점 · 블록 · 원 · 1 cm).
    /// </summary>
    private void SelectInDrawing(IReadOnlyList<RawPipe> pipes, IReadOnlyList<P2> points)
    {
        if (pipes.Count + points.Count == 0) { Say("선택 불가 — 사유: 고른 줄 없음", true); return; }
        if (CmdActive()) { Say("선택 불가 — 사유: 도면 명령 실행 중(Esc 필요)", true); return; }
        var db = _doc.Database;
        var ids = new List<ObjectId>(); var seen = new HashSet<ObjectId>();
        static (long, long) K(double x, double y) => ((long)Math.Round(x * 100), (long)Math.Round(y * 100));
        var ends = new HashSet<((long, long), (long, long))>(); var spots = new HashSet<(long, long)>();
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        void Grow(double x, double y) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        int hidden = 0;
        using (_doc.LockDocument())
        using (var tr = db.TransactionManager.StartTransaction())
        {
            foreach (var q in pipes)
            {
                if (q.Pts.Count < 2) continue;
                if (q.Source.StartsWith("DWG:", StringComparison.Ordinal) && q.Source.Length > 4)
                {
                    try
                    {
                        if (db.TryGetObjectId(new Handle(Convert.ToInt64(q.Source[4..], 16)), out var hid) && !hid.IsErased && seen.Add(hid)) { ids.Add(hid); Grow(q.Pts[0].X, q.Pts[0].Y); Grow(q.Pts[^1].X, q.Pts[^1].Y); continue; }
                    }
                    catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
                var a = K(q.Pts[0].X, q.Pts[0].Y); var b = K(q.Pts[^1].X, q.Pts[^1].Y);
                ends.Add(a.CompareTo(b) <= 0 ? (a, b) : (b, a));
            }
            foreach (var pt in points) spots.Add(K(pt.X, pt.Y));
            if (ends.Count > 0 || spots.Count > 0)
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    if (seen.Contains(id)) continue;
                    try
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null) continue;
                        bool hit = false; double hx = 0, hy = 0;
                        if (ends.Count > 0 && ent is Curve cv && ent is not Circle && (ent is Line || ent is Autodesk.AutoCAD.DatabaseServices.Polyline || ent is Polyline2d || ent is Polyline3d))
                        {
                            var s = cv.StartPoint; var e = cv.EndPoint;
                            var a = K(s.X, s.Y); var b = K(e.X, e.Y);
                            if (ends.Contains(a.CompareTo(b) <= 0 ? (a, b) : (b, a))) { hit = true; hx = s.X; hy = s.Y; Grow(e.X, e.Y); }
                        }
                        else if (spots.Count > 0)
                        {
                            Autodesk.AutoCAD.Geometry.Point3d? at = ent is BlockReference br ? br.Position : ent is DBPoint dp ? dp.Position : ent is Circle ci ? ci.Center : null;
                            if (at is { } v && spots.Contains(K(v.X, v.Y))) { hit = true; hx = v.X; hy = v.Y; }
                        }
                        if (!hit || !seen.Add(id)) continue;
                        ids.Add(id); Grow(hx, hy);
                        try { var lay = (LayerTableRecord)tr.GetObject(ent.LayerId, OpenMode.ForRead); if (lay.IsOff || lay.IsFrozen) hidden++; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }
                    catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
            }
            tr.Commit();
        }
        int asked = pipes.Count + points.Count;
        if (ids.Count == 0) { Say($"선택 불가 — 사유: 도면에 해당 객체 없음({asked:N0}줄) → [모형에 표시] 후 재시도", true); return; }
        try
        {
            try { HydroBlink.Stop(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            _doc.Editor.SetImpliedSelection(ids.ToArray());
            if (x1 >= x0) { double r = Math.Max(10, Math.Max(x1 - x0, y1 - y0) * 0.6); using (_doc.LockDocument()) HydroOps.ZoomTo(_doc, (x0 + x1) / 2, (y0 + y1) / 2, r); }
            try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { Say("선택 불가 — 사유: " + ex.Message, true); PipeLog.Line("[관망] 도면에서 객체 선택 — " + ex); return; }
        Say($"도면 객체 선택 · {ids.Count:N0}개(줄 {asked:N0})" + (hidden > 0 ? $" · 꺼진 레이어 {hidden:N0}개 포함" : ""), hidden > 0);
        PipeLog.Line($"[관망] 도면에서 객체 선택 — 줄 {asked:N0} · 객체 {ids.Count:N0} · 꺼진 레이어 {hidden:N0}");
    }

    private void DrawToModel(bool quiet)
    {
        try
        {
            double scale = 1000;
            try { scale = Math.Max(1, PipeStore.Current(_doc.Database)?.Std.ProfileHScale ?? 1000); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            int n = HydroOps.Draw(_doc, _raw, _built, _res, _verdicts, null, scale, ServiceMade ? _links : null, ServiceMade ? _joins : null, ServiceMade ? MeterAttrs() : null);
            try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            if (!quiet) Say($"모형 표시 완료 · 객체 {n:N0}개(레이어 DHP-관망-*)");
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 모형 표시 — " + ex.Message); }
    }

    // ───────────────────────────────────────────────────────── ② 검증 · 보정
    private static string NameOf(NetCheck k) => k switch
    {
        NetCheck.ShortPipe => "길이 0", NetCheck.Duplicate => "중복", NetCheck.MultiPart => "여러 조각", NetCheck.Unsplit => "분할오류", NetCheck.Gap => "벌어진 끝",
        NetCheck.Cross => "엇갈림", NetCheck.Isolated => "독립 관로", NetCheck.NoDia => "관경 미입력", NetCheck.MeterFar => "먼 계량기", _ => k.ToString(),
    };

    // ★[JACK 1203 «엇갈림은 빼 — 보통 엇갈림은 상월이나 하월»] 엇갈림(절점 없는 교차)은 검사하지도 잇지도 않는다
    /// <summary>
    /// ★[JACK 1208 «안 나뉨이 여러 가지인데 분리를 해 — 연장 미달로 안 나뉘는 건지 · 잘 스냅됐는데 안 나뉜 건지 · 오버해서 넘어가서 안 나뉜 건지» · 이름은 JACK 이 정함]
    /// 목록 · 필터에 보이는 이름: 분할오류(스냅은 됐는데 안 나뉨) · 분할오류(미달) · 분할오류(초과) · 벌어진 끝(끝끼리 가까움 · 곁을 지남은 확인만).
    /// </summary>
    private static string NameOf(NetIssue i) => i.Kind == NetCheck.Gap ? i.How switch { "EXTEND" => "분할오류(미달)", "TRIM" => "분할오류(초과)", _ => "벌어진 끝" } : NameOf(i.Kind);

    private static readonly NetCheck[] Kinds = Enum.GetValues<NetCheck>().Where(k => k != NetCheck.Cross).ToArray();
    /// <summary>검사 종류 칸의 줄들 — (이름 · 종류 · 갈래). 벌어진 끝은 미달 · 초과 · 끝끼리로 따로 고른다.</summary>
    private static readonly (string Name, NetCheck Kind, string How)[] KindItems = Kinds.SelectMany(k => k == NetCheck.Gap
        ? new[] { ("분할오류(미달)", k, "EXTEND"), ("분할오류(초과)", k, "TRIM"), ("벌어진 끝", k, "END") }
        : new[] { (NameOf(k), k, "") }).ToArray();
    private NetCheck? KindNow() => _checkKind.SelectedIndex > 0 ? KindItems[_checkKind.SelectedIndex - 1].Kind : null;
    private string HowNow() => _checkKind.SelectedIndex > 0 ? KindItems[_checkKind.SelectedIndex - 1].How : "";
    private static bool HowFits(NetIssue i, string how) => how.Length == 0 || i.Kind != NetCheck.Gap || (how == "END" ? i.How is not ("EXTEND" or "TRIM") : i.How == how);

    /// <summary>종류 필터(목록 위 칸)에 맞는 오류만 목록에 — 다시 검사하지 않는다.</summary>
    private void FilterIssues()
    {
        var kind = KindNow();
        string how = HowNow();
        _issues = kind == null ? _allIssues : _allIssues.Where(i => i.Kind == kind && HowFits(i, how)).ToList();
        _fixCache.Clear(); _preview = null;
    }

    /// <param name="dump">[검색] 단추일 때만 — 벌어진 끝 둘레 모양을 파일로(보정 · 되돌리기 뒤의 검증은 안 적음 · 검토 1208 낮음 4).</param>
    private void Check(bool dump = false)
    {
        ReadOptions();
        if (dump) { _doneIssues.Clear(); _skipIssues.Clear(); }      // [검색]을 다시 누름 — 보정해 남겨 둔 줄을 비운다
        BusyBar.Stage("관망 검사 중", 0, 55);
        var all = NetRepair.Check(_raw, _p.Options).Where(i => i.Kind != NetCheck.Cross).ToList();
        BusyBar.Stage("결과 정리 중", 55, 70);
        // [JACK 1210 «보정범위 = 계량기가 관로 끝점에서 떨어진 거리»] 계량기는 급수관 끝에 달린다 — 급수관을 해석에서 뺀 때(기본)에도 급수관 곁의 계량기는 «먼 계량기»가 아니다
        // ★[JACK 1211 «먼 계량기는 급수관을 불렀을 때만 평가해 — 안 불렀을 때는 무조건 다 먼 계량기니깐 할 필요가 없어»]
        var svcNames = new HashSet<string>(_p.Layers.Where(l => l.Service).Select(l => l.Name));
        // ★[JACK 1211 «급수관이 미리 불러와져도 검증 · 보정은 관로만 대상으로 — 급수관은 제외»] 급수관(급수관 레이어 · 용도 칸이 «급수»인 관)에 걸린 오류 ·
        //   급수관 때문에 생긴 오류(상대 관이 급수관)는 목록에서 뺀다
        bool IsSvc(int idx)
        {
            if (idx < 0 || idx >= _raw.Pipes.Count) return false;
            var q = _raw.Pipes[idx];
            return svcNames.Contains(q.Layer) || (q.Props.TryGetValue(DbfKey + UseCol, out var use) && use != null && use.Contains("급수"));
        }
        // [독립 검토 1211 중간 2] 떨어진 덩어리의 LinkPipe 는 «가장 가까운 이을 후보»일 뿐 — 그것이 급수관이라고 본관 덩어리 오류를 빼면 안 된다 → 대상 관(· 상대 관)만 본다
        int svcOut = all.RemoveAll(i => IsSvc(i.Pipe) || (i.Kind != NetCheck.Isolated && IsSvc(i.Other)));
        if (svcOut > 0) PipeLog.Line($"[관망] 검증 — 급수관에 걸린 오류 {svcOut:N0}건은 목록에서 뺌(검증 · 보정은 관로만)");
        if (!_p.Pipes.Any(q => svcNames.Contains(q.Layer))) all.RemoveAll(i => i.Kind == NetCheck.MeterFar);
        var held = _p.Pipes.Where(q => _p.Held(q) && q.Pts.Count >= 2).ToList();
        if (held.Count > 0 && all.Any(i => i.Kind == NetCheck.MeterFar))
        {
            double reach = _p.Options.SnapRange;
            var boxes = held.Select(q => (q, X0: q.Pts.Min(v => v.X) - reach, Y0: q.Pts.Min(v => v.Y) - reach, X1: q.Pts.Max(v => v.X) + reach, Y1: q.Pts.Max(v => v.Y) + reach)).ToList();
            bool NearHeld(P2 at) => boxes.Any(b => at.X >= b.X0 && at.X <= b.X1 && at.Y >= b.Y0 && at.Y <= b.Y1 && DistTo(b.q, at) <= reach);
            all.RemoveAll(i => i.Kind == NetCheck.MeterFar && NearHeld(i.At));
        }
        _allIssues = all;
        FilterIssues();
        if (dump) GapDump(all);
        _sumCheck.Text = all.Count == 0 ? "오류 해당 없음" : "전체: " + string.Join(" · ", all.GroupBy(i => NameOf(i)).Select(g =>
        {
            // ★[JACK 1211 «독립 관로는 그룹이라 그룹의 건수로 — 그룹 안에서는 연결성이 확보된 거고 그룹끼리만 연결이 안 된 것»] 묶음 수로 세고 관 수는 괄호에
            if (g.First().Kind != NetCheck.Isolated) return $"{g.Key} {g.Count():N0}";
            int groups = g.Where(i => i.Group >= 0).Select(i => i.Group).Distinct().Count() + g.Count(i => i.Group < 0);
            return $"{g.Key} {groups:N0}묶음(관 {g.Count():N0}개)";
        }));
        BusyBar.Stage("뷰 표시 중", 70, 85);
        Say(_issues.Count == 0 ? "검증 완료 · 오류 해당 없음" : $"검증 완료 · 오류 {IssueTops:N0}건(자동 보정 가능 {_issues.Count(i => i.Fixable):N0}건)", _issues.Count > 0);
        Picture();
    }

    /// <summary>
    /// ★[JACK 1208 «벌어진 끝은 대부분 오류가 아닌데 나왔어 — 이렇게 수정되면 절대 안 돼»] 벌어진 끝은 한꺼번에 안 고친다 — 줄마다 [미리보기]로 보고 [보정]만.
    /// (어느 것이 오류가 아닌지는 아직 재지 않음 — 둘레 모양을 GapDump 가 파일로 남긴다 → 그 자료로 찾는 규칙을 고칠 것)
    /// </summary>
    private static readonly NetCheck[] BulkKinds = { NetCheck.Duplicate, NetCheck.ShortPipe, NetCheck.Unsplit, NetCheck.Cross, NetCheck.Isolated };

    private void AutoFix()
    {
        ReadOptions();
        var kind = KindNow();
        if (kind == NetCheck.Gap) { Say("일괄 보정 불가 — 사유: 벌어진 끝은 건별 [보정] 대상", true); return; }
        _undo = _p.Pipes.Select(CloneP).ToList();
        // 자동 보정은 저장된 기존 관만 넣고 돌린다(그때의 노선 모양에 맞춰 기존 관이 영구히 잘리지 않게)
        var stored = _p.ToRaw();
        // ★[검토 1208 높음 2] 벌어진 끝을 안 붙이니, 그 끝으로만 떨어진 작은 가지가 «독립 관로»로 잡혀 지워진다 → 벌어진 끝이 남아 있는 동안 전체 보정은 독립 관로를 안 지운다
        bool gapsLeft = NetRepair.Check(stored, _p.Options).Any(i => i.Kind == NetCheck.Gap && i.Fixable);      // 붙일 수 있는 끝만(«곁을 지남 — 확인»은 붙을 것이 아니다)
        if (kind == NetCheck.Isolated && gapsLeft) { Say("독립 관로 보정 불가 — 사유: 벌어진 끝 잔존(선행 보정 필요)", true); _undo = null; return; }
        var fixNotes = new List<string>();      // ★[중간 점검 1209] 엔진이 «못 나눈 엇갈림 · 상한(50건)에 걸려 남은 건»을 알려 줌 → 끝 알림에 붙임
        var kinds = kind == null ? (gapsLeft ? BulkKinds.Where(k => k != NetCheck.Isolated).ToArray() : BulkKinds) : new[] { kind.Value };
        // ★[JACK 1214 스샷 «하나하나 보정 누른 건 목록에 남는데 자동 보정한 건 그냥 없어져 버렸어»] 고치기 전 목록(이번에 고칠 종류)을 쥐어 두고,
        //   고친 뒤 검증에서 사라진 줄을 «✓ 보정»으로 목록에 남긴다(독립 관로는 묶음마다 한 줄) — [검색]을 다시 누르거나 되돌리면 비움
        var before = _issues.Where(i => kinds.Contains(i.Kind) && i.Fixable).ToList();
        static (NetCheck, long, long) IssKey(NetIssue i) => (i.Kind, (long)Math.Round(i.At.X * 100), (long)Math.Round(i.At.Y * 100));
        var done = NetRepair.Fix(stored, _p.Options, kinds, fixNotes);
        _p.TakePipes(stored);
        Rebuild();
        Check();
        {
            var left = new HashSet<(NetCheck, long, long)>(_allIssues.Select(IssKey));
            foreach (var d in _doneIssues) left.Add(IssKey(d));
            var seenGroup = new HashSet<int>();
            foreach (var i in before)
            {
                if (i.Kind == NetCheck.Isolated && i.Group >= 0 && !seenGroup.Add(i.Group)) continue;
                if (!left.Add(IssKey(i))) continue;
                _doneIssues.Add(i with { Group = -1, Fixable = false });
            }
        }
        ShowIssues();
        int gaps = _issues.Count(i => i.Kind == NetCheck.Gap && i.Fixable);
        Say("자동 보정 완료 · " + (done.Count == 0 ? "보정 대상 해당 없음" : string.Join(" · ", done.Select(kv => $"{NameOf(kv.Key)} {kv.Value:N0}"))) + (_issues.Count > 0 ? $" · 잔여 {IssueTops:N0}건" : " · 잔여 오류 해당 없음")
            + (gaps > 0 ? $" · 벌어진 끝 {gaps:N0}건 건별 [보정] 필요" : "") + (fixNotes.Count > 0 ? " · " + string.Join(" · ", fixNotes) : ""), fixNotes.Count > 0);
        foreach (var n in fixNotes) PipeLog.Line("[관망] 자동 보정 — " + n);
    }

    /// <summary>
    /// 벌어진 끝마다 둘레(5 m 안) 관의 모양을 파일로 남긴다 — «오류가 아닌데 나온 것»이 어떤 꼴인지 재려는 기록(기하 버그는 계측부터).
    /// 좌표는 그 끝을 0,0 으로 한 차이(m)만 적는다(현장 좌표를 안 남김). 400건까지.
    /// </summary>
    private void GapDump(List<NetIssue> all)
    {
        try
        {
            var gaps = all.Where(i => i.Kind == NetCheck.Gap).Take(400).ToList();
            if (gaps.Count == 0) return;
            const double R = 5;
            var boxes = _raw.Pipes.Select(q => q.Pts.Count == 0 ? (0d, 0d, -1d, -1d) : (q.Pts.Min(p => p.X), q.Pts.Min(p => p.Y), q.Pts.Max(p => p.X), q.Pts.Max(p => p.Y))).ToList();
            var sb = new System.Text.StringBuilder();
            sb.Append("# 벌어진 끝 둘레 모양 — 같은 점 기준 ").Append(_p.Options.Tol.ToString("0.####", CultureInfo.InvariantCulture)).Append(" · 오차범위(찾는 거리) ").Append(_p.Options.Gap.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" · 관 ").Append(_raw.Pipes.Count).Append(" · 벌어진 끝 ").Append(all.Count(i => i.Kind == NetCheck.Gap)).Append("\r\n");
            int no = 0;
            foreach (var g in gaps)
            {
                sb.Append("@ ").Append(++no).Append(" 관=").Append(g.Pipe + 1).Append(' ').Append(g.Text).Append("\r\n");
                for (int i = 0; i < _raw.Pipes.Count; i++)
                {
                    var b = boxes[i];
                    if (b.Item3 < b.Item1 || g.At.X < b.Item1 - R || g.At.X > b.Item3 + R || g.At.Y < b.Item2 - R || g.At.Y > b.Item4 + R) continue;
                    var q = _raw.Pipes[i];
                    if (q.Pts.Count < 2 || DistTo(q, g.At) > R) continue;
                    sb.Append(i + 1).Append(i == g.Pipe ? "*" : "").Append(" D").Append(q.DiaMm.ToString("0", CultureInfo.InvariantCulture)).Append(" L").Append(q.Length.ToString("0.00", CultureInfo.InvariantCulture)).Append(" :");
                    // 긴 관은 그 끝에서 50 m 안의 꼭짓점만(그 밖은 앞뒤 하나씩)
                    for (int k = 0; k < q.Pts.Count; k++)
                    {
                        bool near = Math.Abs(q.Pts[k].X - g.At.X) <= 50 && Math.Abs(q.Pts[k].Y - g.At.Y) <= 50;
                        bool edge = (k > 0 && Math.Abs(q.Pts[k - 1].X - g.At.X) <= 50 && Math.Abs(q.Pts[k - 1].Y - g.At.Y) <= 50) || (k + 1 < q.Pts.Count && Math.Abs(q.Pts[k + 1].X - g.At.X) <= 50 && Math.Abs(q.Pts[k + 1].Y - g.At.Y) <= 50);
                        if (!near && !edge) continue;
                        sb.Append(' ').Append((q.Pts[k].X - g.At.X).ToString("0.###", CultureInfo.InvariantCulture)).Append(',').Append((q.Pts[k].Y - g.At.Y).ToString("0.###", CultureInfo.InvariantCulture));
                        if (k == 0) sb.Append('s'); else if (k == q.Pts.Count - 1) sb.Append('e');
                    }
                    sb.Append("\r\n");
                }
            }
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe");
            Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, "검증_벌어진끝.txt");
            File.WriteAllText(file, sb.ToString(), new System.Text.UTF8Encoding(true));
            PipeLog.Line($"[관망] 벌어진 끝 {gaps.Count:N0}건의 둘레 모양 기록 — {file}");
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 벌어진 끝 기록 — " + ex.Message); }
    }

    private void Undo()
    {
        if (_undo == null) { Say("되돌리기 불가 — 사유: 보정 이력 해당 없음", true); return; }
        _doneIssues.Clear();
        _p.Pipes = _undo; _undo = null;
        Rebuild(); Check(); ShowIssues();
        Say("되돌리기 완료");
    }

    private void SaveIssues()
    {
        if (_issues.Count == 0) { Say("저장 불가 — 사유: 검증 목록 해당 없음([검색] 선행 필요)", true); return; }
        var d = new Microsoft.Win32.SaveFileDialog { Title = "검증 목록 저장", Filter = "CSV (*.csv)|*.csv", FileName = "관망도_검증.csv" };
        if (d.ShowDialog() != true) return;
        var sb = new System.Text.StringBuilder("No,종류,대상 관,원인 관,묶음,X,Y,설명,보정\r\n");
        int no = 0;
        foreach (var i in _issues.OrderBy(i => i.Kind))
            sb.Append(++no).Append(',').Append(NameOf(i)).Append(',').Append(i.Pipe >= 0 ? (i.Pipe + 1).ToString(CultureInfo.InvariantCulture) : "").Append(',').Append(i.Other >= 0 ? (i.Other + 1).ToString(CultureInfo.InvariantCulture) : "").Append(',')
              .Append(i.Pipe >= 0 && i.Pipe < _raw.Pipes.Count ? _raw.Pipes[i.Pipe].Layer : "").Append(',').Append(i.At.X.ToString("0.###", CultureInfo.InvariantCulture)).Append(',').Append(i.At.Y.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
              .Append('"').Append(i.Text.Replace("\"", "\"\"")).Append('"').Append(',').Append(i.Fixable ? "자동" : "확인").Append("\r\n");
        File.WriteAllText(d.FileName, sb.ToString(), new System.Text.UTF8Encoding(true));
        Say($"검증 목록 저장 완료 · {_issues.Count:N0}건 · {System.IO.Path.GetFileName(d.FileName)}");
    }

    // ───────────────────────────────────────────────────────── ④ 자료조인
    private void PickUsage()
    {
        string? path = OpenFile("사용량 표", "엑셀 · CSV (*.xls;*.xlsx;*.csv)|*.xls;*.xlsx;*.csv");
        if (path == null) return;
        _sheets = NetImport.ReadSheets(path);
        // 처음 보일 시트 = 줄이 든 첫 시트
        _sheetAt = Math.Max(0, _sheets.FindIndex(q => q.Rows.Count > 0));
        _usageRows = _sheets.Count > 0 ? _sheets[_sheetAt].Rows : new List<string[]>();
        _useShown = "";
        _usageFile = System.IO.Path.GetFileName(path); _joinNote.Text = "";
        UsageCols();
        if (_usePop != null) FillUseGrid();
        Say($"사용량 표 불러오기 완료 · {System.IO.Path.GetFileName(path)} {_usageRows.Count:N0}줄 → 칸 · 단위 확인 후 [적용] 필요");
    }

    // ★[JACK 1210 «사용량 가져오기 버튼을 누르면 별도의 팝업 — 거기에 요금자료 엑셀(시트 포함) · 수용가번호 칸 · 사용량 칸 · 단위 · 적용월 · 시간계수 · 적용 · 조인이 끝나면 닫기»]
    private Window? _usePop;
    private readonly Button _useYmBtn = new() { Height = 26, MinWidth = 104, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 10, 6), ToolTip = "사용량의 적용월 — 누르면 달력에서 고름(㎥/월이면 그 달의 날 수로 나눔)" };
    private bool _ymHooked;
    private void YmRefresh()
    {
        int y = (int)Math.Clamp(Num(_useYear, DateTime.Now.Year), 1900, 2200), m = Math.Clamp(_useMonth.SelectedIndex + 1, 1, 12);
        _useYmBtn.Content = $"{y}년 {m}월  ▾";
        if (_ymHooked) return;
        _ymHooked = true;
        _useYmBtn.Click += (_, _) => Safe(YmPick);
    }
    /// <summary>적용월 미니 달력 — 위 = 연도(◀ ▶) · 아래 = 1 ~ 12월. 달을 누르면 닫힌다.</summary>
    private void YmPick()
    {
        int year = (int)Math.Clamp(Num(_useYear, DateTime.Now.Year), 1900, 2200), month = Math.Clamp(_useMonth.SelectedIndex + 1, 1, 12);
        var pop = new System.Windows.Controls.Primitives.Popup { PlacementTarget = _useYmBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        var yearText = new TextBlock { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 70, TextAlignment = System.Windows.TextAlignment.Center };
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 3, Columns = 4, Margin = new Thickness(0, 8, 0, 0) };
        void Fill()
        {
            yearText.Text = year + "년";
            grid.Children.Clear();
            for (int m = 1; m <= 12; m++)
            {
                int mm = m;
                var bt = new Button { Content = m + "월", Width = 52, Height = 30, Margin = new Thickness(2), Padding = new Thickness(0), FontSize = 12 };
                if (m == month && year == (int)Math.Clamp(Num(_useYear, DateTime.Now.Year), 1900, 2200)) PipeUi.Primary(bt);
                bt.Click += (_, _) =>
                {
                    _useYear.Text = year.ToString(CultureInfo.InvariantCulture); _useMonth.SelectedIndex = mm - 1;
                    pop.IsOpen = false; YmRefresh(); UseDaysRefresh();
                };
                grid.Children.Add(bt);
            }
        }
        var prev = new Button { Content = "◀", Width = 30, Height = 26, Padding = new Thickness(0) };
        var next = new Button { Content = "▶", Width = 30, Height = 26, Padding = new Thickness(0) };
        prev.Click += (_, _) => { year = Math.Max(1900, year - 1); Fill(); };
        next.Click += (_, _) => { year = Math.Min(2200, year + 1); Fill(); };
        var head = new DockPanel();
        DockPanel.SetDock(prev, Dock.Left); head.Children.Add(prev);
        DockPanel.SetDock(next, Dock.Right); head.Children.Add(next);
        head.Children.Add(yearText);
        var body = new StackPanel();
        body.Children.Add(head); body.Children.Add(grid);
        pop.Child = new Border { Child = body, Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 0) };
        try { if (!((FrameworkElement)pop.Child).Resources.MergedDictionaries.Contains(Resources.MergedDictionaries.FirstOrDefault()!)) foreach (var rd in Resources.MergedDictionaries) ((FrameworkElement)pop.Child).Resources.MergedDictionaries.Add(rd); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Fill();
        pop.IsOpen = true;
    }
    private readonly TextBlock _usePopTitle = new() { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 6) };
    private void OpenUsage()
    {
        // [JACK 1210 스샷 «사용량 가져오기가 안 돼»] 계량기가 없어도 팝업은 연다(전: 알림만 뜨고 아무 일도 없어 안 되는 것처럼 보임) — 없으면 팝업 아래 글로 알리고 [적용] 때 다시 알림
        if (!_p.Meters.Any(m => m.Layer != DemLayer && m.Key.Length > 0)) _joinNote.Text = "계량기(SA122) 미입력 — ① 에서 계량기를 불러와야 조인 가능";
        // ★[JACK 1210 «사용량 가져오기를 누르면 파일부터 고르게 하는데 — 팝업을 띄우고 팝업에서 [파일 가져오기]를 누르면 XLSX 를 · 가져오기 전까지 표는 비어 있고 가져오면 로드»]
        if (_usePop != null) { _usePop.Activate(); return; }
        // 칸 · 표는 이 창과 함께 쓰는 것 — 앞에 붙어 있던 자리에서 뗀다
        foreach (FrameworkElement el in new FrameworkElement[] { _useKey, _useVal, _useUnit, _useYear, _useMonth, _factor, _useGrid, _sheetTabs, _usePopTitle, _joinNote })
        {
            if (el.Parent is Panel was) was.Children.Remove(el);
            else if (el.Parent is Border wb) wb.Child = null;
        }
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(Row(B("파일 가져오기", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV 를 고름 — 고르면 아래 표에 뜸", PickUsage, true), _usePopTitle));
        // ★[JACK 1210 «적용월은 클릭하면 미니 팝업 달력에서 — 월까지만 · 시간계수는 빼(나중에 패턴 만드는 기능에)»]
        if (_useYmBtn.Parent is Panel ymWas) ymWas.Children.Remove(_useYmBtn);
        YmRefresh();
        // ★[JACK 1211 스샷 «연결키 테이블 → Look_up 키열 · 사용량 칸 → 사용량 열 · 단위 → 부과량리스트 단위 · 적용월은 사용량 열 뒤 ·
        //   부과량리스트 단위는 앞선 단추들과 떨어뜨려 표의 상단 우측에»]
        {
            var line = new DockPanel { LastChildFill = false };
            var right = Row(PipeUi.Lab("부과량리스트 단위"), _useUnit);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            _useUnit.Margin = new Thickness(_useUnit.Margin.Left, _useUnit.Margin.Top, 0, _useUnit.Margin.Bottom);
            DockPanel.SetDock(right, Dock.Right); line.Children.Add(right);
            var left = Row(PipeUi.Lab("Look_up 키열"), _useKey, PipeUi.Lab("사용량 열"), _useVal, PipeUi.Lab("적용월"), _useYmBtn);
            DockPanel.SetDock(left, Dock.Left); line.Children.Add(left);
            top.Children.Add(line);
        }
        var close = B("닫기", "닫으면 목록에 오류목록(못 실은 계량기)이 뜸", () => _usePop?.Close());
        // ★[JACK 1210 스샷 «적용 누르면 옆의 텍스트 상자가 로딩창처럼 좌측에서 우측으로 색상으로 채워지게 하고 다 되면 메시지»]
        var fill = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0x27, 0xC8, 0xE6)), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(5) };
        _joinNote.Margin = new Thickness(10, 6, 10, 6);
        var noteGrid = new Grid { MinWidth = 260 };
        noteGrid.Children.Add(fill); noteGrid.Children.Add(_joinNote);
        var note = new Border { Child = noteGrid, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        Button apply = null!;
        apply = B("적용", "계량기(SA122)마다 수용가번호로 사용량을 찾아 수요량(㎥/일)으로 — ㎥/월이면 고른 달의 날 수로 나눔", () =>
        {
            string? result = ApplyUsage();
            if (result == null) return;
            apply.IsEnabled = false;
            _joinNote.Text = "적용 중 …";
            var grow = new System.Windows.Media.Animation.DoubleAnimation(0, Math.Max(10, noteGrid.ActualWidth), TimeSpan.FromMilliseconds(700)) { EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut } };
            grow.Completed += (_, _) =>
            {
                apply.IsEnabled = true;
                // ★[JACK 1211 스샷 «조인 완료 팝업을 띄우지 말고 — 바가 다 차면 그 색상인 박스에 팝업의 내용을»] 메시지 창 없앰 · 채워진 상자에 결과 글
                _joinNote.TextWrapping = TextWrapping.Wrap;
                // ★[JACK 1211 스샷 «조인 ○개 = 초록 굵게 · 실패 ○개 = 빨강 굵게 · 수요 합 = 파랑 굵게»]
                _joinNote.Inlines.Clear();
                var parts = result.Split(" · ");
                for (int k = 0; k < parts.Length; k++)
                {
                    if (k > 0) _joinNote.Inlines.Add(new System.Windows.Documents.Run(" · "));
                    string t = parts[k];
                    int cut = t.IndexOf("조인 ", StringComparison.Ordinal);
                    Brush? ink = null;
                    if (cut >= 0) { if (cut > 0) _joinNote.Inlines.Add(new System.Windows.Documents.Run(t[..cut])); t = t[cut..]; ink = new SolidColorBrush(Color.FromRgb(0x4C, 0xE0, 0x7E)); }
                    else if (t.StartsWith("실패", StringComparison.Ordinal)) ink = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x4E));
                    else if (t.StartsWith("수요 합", StringComparison.Ordinal)) ink = new SolidColorBrush(Color.FromRgb(0x5A, 0xA0, 0xFF));
                    var run = new System.Windows.Documents.Run(t);
                    if (ink != null) { run.Foreground = ink; run.FontWeight = FontWeights.Bold; }
                    _joinNote.Inlines.Add(run);
                }
            };
            fill.BeginAnimation(FrameworkElement.WidthProperty, grow);
        }, true);      // [JACK 1211 «적용 단추도 파일 가져오기 색상과 똑같이»]
        var body = new DockPanel { Margin = new Thickness(18, 4, 18, 8) };
        DockPanel.SetDock(top, Dock.Top); body.Children.Add(top);
        _sheetTabs.Visibility = System.Windows.Visibility.Visible; DockPanel.SetDock(_sheetTabs, Dock.Bottom); body.Children.Add(_sheetTabs);
        _useGrid.Visibility = System.Windows.Visibility.Visible;
        body.Children.Add(_useGrid);
        var w = new Window
        {
            Owner = this, Width = Math.Min(1100, SystemParameters.WorkArea.Width - 80), Height = Math.Min(720, SystemParameters.WorkArea.Height - 80), MinWidth = 720, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        PipeUi.Shell(w, "사용량 가져오기", null, body, note, apply, close);
        w.Closed += (_, _) =>
        {
            _usePop = null;
            // 다음에 다시 열 수 있게 칸 · 표를 떼어 둔다
            try { foreach (var ch in top.Children.OfType<Panel>().ToList()) ch.Children.Clear(); top.Children.Clear(); body.Children.Clear(); noteGrid.Children.Clear(); note.Child = null; _joinNote.Margin = new Thickness(0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            foreach (FrameworkElement el in new FrameworkElement[] { _useKey, _useVal, _useUnit, _useYear, _useMonth, _factor, _usePopTitle })
                if (el.Parent is Panel was) was.Children.Remove(el);
            Safe(() => Go(3));      // 목록 = 조인 결과
        };
        _usePop = w;
        UseDaysRefresh();
        FillUseGrid();
        w.Show();
    }

    /// <summary>지금 시트의 칸 이름으로 «번호 칸» · «사용량 칸» 고르기를 다시 채운다.</summary>
    private void UsageCols()
    {
        var names = NetImport.Header(_usageRows).Names.Where(n => n.Length > 0).ToList();
        foreach (var (box, words) in new[] { (_useKey, new[] { "수용가", "번호" }), (_useVal, new[] { "사용량", "수량", "㎥", "m3" }) })
        {
            box.Items.Clear();
            foreach (string n in names) box.Items.Add(n);
            box.SelectedItem = Guess(names, words);
            if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
        }
    }

    /// <summary>
    /// 사용량을 계량기에 싣는다. 돌려줌 = 결과 글(못 했으면 null — 까닭은 알림 줄에).
    /// ★[JACK 1210 «조인의 기준은 SA122 — 엑셀 기준이 아니고 · SA122 를 기준으로 몇 개가 조인되고 몇 개가 실패했는지»] 조인 = 표에서 수용가번호를 찾은 계량기 · 실패 = 못 찾은 계량기.
    /// </summary>
    private string? ApplyUsage()
    {
        if (_usageRows.Count == 0) { Say("사용량 적용 불가 — 사유: 사용량 표 미입력([파일 가져오기] 필요)", true); return null; }
        var keyed = _p.Meters.Where(m => m.Layer != DemLayer && m.Key.Length > 0).ToList();
        if (keyed.Count == 0) { Say("사용량 적용 불가 — 사유: 계량기 수용가번호 미지정(① 에서 계량기 SHP 필요)", true); return null; }
        var unit = _useUnit.SelectedIndex switch { 1 => UsageUnit.M3PerDay, 2 => UsageUnit.Lps, _ => UsageUnit.M3PerMonth };
        int days = UseDaysNow();
        var (found, missing) = NetImport.ApplyUsage(keyed, _usageRows, _useKey.SelectedItem as string ?? "", _useVal.SelectedItem as string ?? "", unit, 1.0, days);      // [JACK 1210] 시간계수는 이 단계에서 안 씀(패턴 기능에서) — 늘 1
        string ymNote = "";
        if (unit == UsageUnit.M3PerMonth)
        {
            // 고른 달의 날 수 = 진단의 «월 ↔ 일» 환산과 같은 값으로(구역 월 사용량을 되돌릴 때 어긋나지 않게)
            int uy = (int)Math.Clamp(Num(_useYear, DateTime.Now.Year), 1900, 2200), um = _useMonth.SelectedIndex + 1;
            _p.Diag.DaysPerMonth = days; _p.Diag.Extra["UseYm"] = uy + "-" + um;
            ymNote = $" · {uy}년 {um}월({days}일)";
        }
        _p.Diag.UseFactor = 1.0;
        _joinFound = found; _joinOdd = missing;
        Rebuild(); if (_step == 3) Go(3);
        string text = $"계량기 {keyed.Count:N0}개 가운데 조인 {found:N0}개 · 실패 {missing:N0}개 · 수요 합 {_p.Meters.Sum(m => m.Demand) * Cmd:N1} ㎥/d" + ymNote;
        Say("사용량 적용 완료 · " + text, missing > 0);
        return text;
    }

    private void PickDemand()
    {
        double q = Math.Max(0, Num(_demand, 100)) / Cmd;
        int n = 0;
        using (Leave())
        using (new Reveal(_doc))
            while (true)
            {
                var r = _doc.Editor.GetPoint(new PromptPointOptions($"\n수요점 자리({q * Cmd:0.##} ㎥/d) <Enter = 끝>: ") { AllowNone = true });
                if (r.Status != PromptStatus.OK) break;
                var w = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
                _p.Meters.Add(new RawMeter { At = new P2(w.X, w.Y), Demand = q });
                n++;
            }
        if (n > 0) { Rebuild(); Go(3); Say($"수요점 입력 완료 · {n}개(개소당 {q * Cmd:0.##} ㎥/d)"); }
    }

    /// <param name="wait">참 = 끝까지 기다림([관망 만들기] — 곧바로 도로를 씀) · 거짓 = 뒤에서 받음(창은 계속 쓸 수 있음).</param>
    private void AutoRoads(bool wait = false)
    {
        if (_roadTried || _p.Roads.Count > 0 || _p.Meters.Count == 0 || _raw.Pipes.Count == 0) return;
        _roadTried = true;
        Say("도로 수신 중…");
        if (wait) try { Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        FetchRoads(wait);
    }

    /// <summary>★[JACK 1210 남은 일 W10] 도로를 뒤에서 받는 중인가 — 그동안 [관망 만들기]는 기다리게 한다(도로가 오면 관망을 다시 모으므로).</summary>
    private bool _roadBusy;
    /// <summary>창이 닫힘(띄운 채 쓰는 창 · 막는 창 모두) · 도로 요청 번호(좌표계가 바뀌어 도로를 비우면 올림 — 그 전에 물은 답은 버림). [검토 1210 ① ②]</summary>
    private bool _gone;
    private int _roadGen;

    /// <summary>
    /// ★[JACK 1210 남은 일 W10] 저절로 받는 도로(계량기를 불러온 뒤 · 사용량을 적용한 뒤)는 뒤에서 받는다 — 전에는 최대 60초 동안 창이 멈췄다.
    /// 받는 일(지도 서버에 묻기)만 다른 스레드에서 하고, 받은 도로를 관망에 넣는 일은 화면 스레드에서 도면을 잠그고 한다.
    /// </summary>
    private void FetchRoads(bool wait = true)
    {
        if (_raw.Pipes.Count == 0) { Say("도로 수신 불가 — 사유: 관로 미입력", true); return; }
        if (_roadBusy) { Say("도로 수신 중 — 완료 후 재시도", true); return; }
        double x0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.X)) - 100, x1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.X)) + 100, y0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.Y)) - 100, y1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.Y)) + 100;
        string cs = "";
        try { cs = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(_doc.Database).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var near = new List<P2>();
        foreach (var p in _raw.Pipes) foreach (var q in p.Pts) near.Add(q);
        foreach (var m in _raw.Meters) near.Add(m.At);
        // ★[중간 점검 1209] 전에는 도면 좌표계로만 물어, 자료가 다른 원점(.prj 5181 · 도면 좌표계 없음)이면 100 km 떨어진 곳의 도로가 관망 위에 얹혔다 → 관망 자료의 좌표계로
        int epsg = HydroOps.EpsgFor(_doc.Database, _p, out _);
        if (!wait)
        {
            _roadBusy = true;
            int gen = _roadGen;
            Say("도로 수신 중… (작업 계속 가능)");
            System.Threading.Tasks.Task.Run(() => { var a = HydroOps.FetchRoads(x0, y0, x1, y1, epsg, near); var b2 = HydroOps.FetchRoadAreas(x0, y0, x1, y1, epsg, near); var b3 = HydroOps.FetchBuildings(x0, y0, x1, y1, epsg, near); var b4 = ForestFetch.Fetch(x0, y0, x1, y1, epsg, near); return (a.Roads, Areas: b2.Note.Length == 0 || _p.RoadAreas.Count == 0 ? b2.Areas : null, Builds: b3.Areas, Woods: b4.Note.Length == 0 ? b4.Areas : null, Note: JoinNote(JoinNote(JoinNote(a.Note, b2.Note), b3.Note), b4.Note)); }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                _roadBusy = false;
                if (_dead || _gone) return;      // 그사이 창 · 도면이 닫힘 — 버림
                if (gen != _roadGen) { _roadTried = false; Say("도로 수신 취소 — 사유: 수신 중 좌표계 변경(다시 받음)", true); return; }      // 옛 좌표계로 물은 답
                if (t.IsFaulted) { Say("도로 수신 실패 — 사유: " + (t.Exception?.GetBaseException().Message ?? "미확인"), true); return; }
                var got = t.Result;
                Safe(() => RoadsGot(got.Roads, got.Areas, got.Note, cs, got.Builds, got.Woods), later: true);
            })));
            return;
        }
        BusyBar.Stage("도로 중심선 받는 중", 0, 35);
        var (roads, note) = HydroOps.FetchRoads(x0, y0, x1, y1, epsg, near);
        BusyBar.Stage("도로 경계 받는 중", 35, 60);
        var (areas, note2) = HydroOps.FetchRoadAreas(x0, y0, x1, y1, epsg, near);
        BusyBar.Stage("건물 경계 받는 중", 60, 78);
        var (builds, note3) = HydroOps.FetchBuildings(x0, y0, x1, y1, epsg, near);
        BusyBar.Stage("임상도 받는 중", 78, 85);
        var (woods, note4) = ForestFetch.Fetch(x0, y0, x1, y1, epsg, near);
        BusyBar.Stage("급수관 작성 중", 85, 100); BusyBar.Report(1, 3);
        RoadsGot(roads, note2.Length == 0 || _p.RoadAreas.Count == 0 ? areas : null, JoinNote(JoinNote(JoinNote(note, note2), note3), note4), cs, builds, note4.Length == 0 ? woods : null);
        BusyBar.Report(3, 3);
    }
    private static string JoinNote(string a, string b) => a.Length > 0 && b.Length > 0 ? a + " · " + b : a + b;

    /// <param name="areas">도로 경계 면 — 온전히 받았을 때만(실패 · 일부만 받음이면 null — 저장해 둔 면을 그대로 둔다).</param>
    private void RoadsGot(List<RoadLine> roads, List<RoadArea>? areas, string note, string cs, List<RoadArea>? builds = null, List<RoadArea>? woods = null)
    {
        // [JACK 1211 «임목구간은 피해서»] 임상도 — 온전히 받았을 때만 바꾼다(못 받았으면(회사 망 밖) 저장해 둔 것을 그대로)
        if (woods != null) { _p.Forests = woods; ForestFetch.Save(_doc.Database, woods); }
        // [JACK 1210] 건물 경계 — 온전히 받았을 때만 바꾼다(인입선이 피해 갈 것)
        if (builds is { Count: > 0 }) { _p.Buildings = builds; HydroOps.SaveBuildings(_doc.Database, builds); }
        if (roads.Count == 0 && (areas == null || areas.Count == 0)) { Say("도로 수신 실패 — 사유: " + note, true); return; }
        if (roads.Count > 0) _p.Roads = roads;
        // ★[JACK 1210 «도로경계와 중심선 모두 가져오고 최대한 도로 경계 안에서»] 경계 면은 관 자료와 따로 저장(크고 한 번 받으면 안 바뀜)
        //   [독립 검토 1210] 받기가 실패했거나 일부만 받았으면 저장해 둔 면을 덮지 않는다
        if (areas is { Count: > 0 }) { _p.RoadAreas = areas; HydroOps.SaveRoadAreas(_doc.Database, areas); }
        areas = _p.RoadAreas;
        Rebuild(); Go(_step);
        int by = _links?.Count(l => l.ByRoad) ?? 0;
        Say($"도로 수신 완료 · 중심선 {roads.Count:N0}줄 · 경계 {areas.Count:N0}면 · 건물 {_p.Buildings.Count:N0}면 · 임목지 {_p.Forests.Count:N0}면 · 급수관: 도로 경유 {by:N0}개 · 직선 {(_links?.Count ?? 0) - by:N0}개" + (cs.Length == 0 && _p.Epsg == 0 ? " · 도면 좌표계 미지정(중부원점 적용)" : "")
            + (note.Length > 0 ? " · " + note : ""), note.Length > 0);      // ★[중간 점검 1209 W10] 시간 한도로 일부만 받았으면 알림
    }

    /// <summary>
    /// ★[중간 점검 1209 W1] 저장된 관망 자료를 못 읽은 도면 — 그대로면 저장이 영영 막힌다(Save 거절). 원문이 보관 열쇠에 남아 있을 때만
    /// «빈 관망으로 새로 시작(앞으로 저장됨)»을 내준다. 고르지 않으면 보기만(저장 안 함 — 애드인 판을 맞춘 뒤 다시 열기).
    /// </summary>
    private void AskLoadFail()
    {
        if (_p.LoadFail.Length == 0) return;
        if (_p.LoadKept.Length > 0 && MessageBox.Show(this, _p.LoadFail + $"\n\n[예] 빈 관망으로 새로 시작 — 앞으로 저장됨(못 읽은 원문은 도면의 «{_p.LoadKept}»에 그대로 남음)\n[아니요] 보기만 — 저장하지 않음(애드인 판을 맞춘 뒤 다시 열기)",
                "관망 자료 읽기 실패", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            PipeLog.Line($"[관망] 읽기 실패 도면을 빈 관망으로 새로 시작(원문 보관 «{_p.LoadKept}»)");
            _p.LoadFail = "";
            Say($"빈 관망으로 새로 시작 · 못 읽은 원문은 도면의 «{_p.LoadKept}»에 보관", true);
            return;
        }
        Say(_p.LoadFail + (_p.LoadKept.Length == 0 ? " · 원문 보관도 실패 — 새로 시작 불가" : ""), true);
    }

    /// <summary>★[중간 점검 1209] 좌표계를 바꾸면 받아 둔 도로가 옛 좌표에 남아 계량기가 엉뚱한 관에 붙었다 → 비우고 다음에 다시 받게.</summary>
    private void RoadsStale()
    {
        if (_p.Roads.Count > 0) PipeLog.Line($"[관망] 좌표계 바뀜 → 받아 둔 도로 {_p.Roads.Count:N0}줄 비움(다시 받음)");
        _p.Roads.Clear(); _roadTried = false; _roadGen++;
        if (_p.RoadAreas.Count > 0) { _p.RoadAreas = new List<RoadArea>(); HydroOps.SaveRoadAreas(_doc.Database, _p.RoadAreas); }
        if (_p.Buildings.Count > 0) { _p.Buildings = new List<RoadArea>(); HydroOps.SaveBuildings(_doc.Database, _p.Buildings); }
        if (_p.Forests.Count > 0) { _p.Forests = new List<RoadArea>(); ForestFetch.Save(_doc.Database, _p.Forests); }
    }

    // ───────────────────────────────────────────────────────── ⑤ INP · ⑥ 해석
    /// <summary>공급 점의 관리번호(없으면 "") — RawSource.Props 의 «관리번호».</summary>
    private static string SrcKey(RawSource q) => q.Props.TryGetValue("관리번호", out var v) ? v ?? "" : "";

    /// <summary>
    /// ★[JACK 1211] ⑤ 공급점(배수지) 목록표 — 연번 · 관리번호 · LWL(m) · [삭제]. 넣은 차례대로(찍기 · SHP · 도면 객체 모두).
    /// 관리번호 · LWL 은 칸에서 바로 고친다(칸을 벗어나거나 Enter 로 반영). 줄을 누르면 뷰가 그 자리로.
    /// </summary>
    private UIElement SourceTable()
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock { Text = $"공급점 — {_p.Sources.Count:N0}개" + (_p.Sources.Any(q => !q.Tank && q.Head <= 0) ? " · LWL 미입력 있음" : ""), Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(2, 2, 0, 6) });
        Grid Cols()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            return g;
        }
        var head = Cols();
        string[] hs = { "연번", "관리번호", "LWL(m)", "" };
        for (int c = 0; c < hs.Length; c++) { var t = new TextBlock { Text = hs[c], Foreground = PipeUi.Sub, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 6, 0) }; Grid.SetColumn(t, c); head.Children.Add(t); }
        box.Children.Add(new Border { Child = head, Padding = new Thickness(0, 3, 0, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
        var rows = new StackPanel();
        for (int i = 0; i < _p.Sources.Count; i++)
        {
            var src = _p.Sources[i];
            var g = Cols();
            var no = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), Foreground = PipeUi.Ink, FontSize = 12, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            var key = new TextBox { Text = SrcKey(src), Height = 24, Margin = new Thickness(2, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "관리번호" };
            var lwl = new TextBox { Text = src.Head > 0 || src.Tank ? src.Level.ToString("0.###", CultureInfo.InvariantCulture) : "", Height = 24, Margin = new Thickness(2, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = !src.Tank, ToolTip = "LWL — 배수지 저수위 표고(m)" };
            void TakeKey() { string v = key.Text.Trim(); if (v == SrcKey(src)) return; src.Props["관리번호"] = v; }
            void TakeLwl()
            {
                string raw = lwl.Text.Trim().Replace(",", "");
                if (raw.Length == 0) { if (src.Head != 0) { src.Head = 0; Safe(() => { Rebuild(); Problem("src", SrcProblem()); }, later: true); } return; }
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) { Say("LWL 입력 오류 — 숫자 아님", true); lwl.Text = src.Head > 0 ? src.Head.ToString("0.###", CultureInfo.InvariantCulture) : ""; return; }
                if (Math.Abs(v - src.Head) < 1e-9) return;
                src.Head = v;
                Safe(() => { Rebuild(); Problem("src", SrcProblem()); }, later: true);
            }
            key.LostFocus += (_, _) => TakeKey();
            lwl.LostFocus += (_, _) => TakeLwl();
            key.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; TakeKey(); lwl.Focus(); } };
            lwl.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; TakeLwl(); } };
            var del = new Button { Content = "삭제", Height = 22, Padding = new Thickness(7, 0, 7, 0), FontSize = 11, ToolTip = "이 공급점을 지움" };
            del.Click += (_, e) => { e.Handled = true; Safe(() => { _p.Sources.Remove(src); Rebuild(); Go(4); Say($"공급점 삭제 완료 · 남은 {_p.Sources.Count}개"); }); };
            Grid.SetColumn(no, 0); Grid.SetColumn(key, 1); Grid.SetColumn(lwl, 2); Grid.SetColumn(del, 3);
            g.Children.Add(no); g.Children.Add(key); g.Children.Add(lwl); g.Children.Add(del);
            var row = new Border { Child = g, Padding = new Thickness(0, 4, 0, 4), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject o && (FindUp<TextBox>(o) != null || FindUp<Button>(o) != null)) return; _view.FocusAt(src.At, 300); };
            rows.Children.Add(row);
        }
        if (_p.Sources.Count == 0) rows.Children.Add(PipeUi.Note("  해당 없음 — 위 단추로 추가"));
        box.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 190 });
        return new Border { Child = box, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(0, 0, 0, 8) };
    }
    /// <summary>⑤ 의 공급점 문제(없음 = null).</summary>
    private string? SrcProblem() => _step != 4 ? null : _p.Sources.Count == 0 ? "공급 점 미지정" : _p.Sources.Any(q => !q.Tank && q.Head <= 0) ? "배수지 LWL 미입력" : null;

    /// <summary>★[JACK 1209 «배수지 SHP 로 가져오든지 찍어서 지정하든지»] 그 레이어의 배수지 자리를 공급 점으로(이미 공급 점이 있는 자리는 뺌) — 더한 개수.</summary>
    private int ResvToSources(string layer)
    {
        int k = 0;
        foreach (var f in _p.Facilities.Where(f => f.Kind == "RESV" && f.Layer == layer))
        {
            if (_p.Sources.Any(q => Math.Abs(q.At.X - f.X) < 0.01 && Math.Abs(q.At.Y - f.Y) < 0.01)) continue;
            // [JACK 1211] 수두 칸을 없앰 — LWL 은 목록표에서 넣는다(처음엔 빈칸) · 관리번호는 자료의 칸에서(있으면)
            var ns = new RawSource { At = new P2(f.X, f.Y), Head = 0, Label = "배수지" + (_p.Sources.Count + 1) };
            string? idk = f.Props.Keys.FirstOrDefault(c => c.Contains("관리번호")) ?? f.Props.Keys.FirstOrDefault(c => c.EndsWith("FTR_IDN", StringComparison.OrdinalIgnoreCase));
            if (idk != null && f.Props.TryGetValue(idk, out var idv) && !string.IsNullOrWhiteSpace(idv)) ns.Props["관리번호"] = idv.Trim();
            _p.Sources.Add(ns); k++;
        }
        return k;
    }

    private void PickSource()
    {
        using (Leave())
        using (new Reveal(_doc))
        {
            var r = _doc.Editor.GetPoint("\n공급 점(배수지 · 수원) 자리: ");
            if (r.Status != PromptStatus.OK) return;
            var w = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
            _p.Sources.Add(new RawSource { At = new P2(w.X, w.Y), Head = 0, Label = "배수지" + (_p.Sources.Count + 1) });
        }
        Rebuild(); Go(4);
        if (_p.Sources.Count > 0) _view.FocusAt(_p.Sources[^1].At, 300);      // ★[JACK 1204 «공급 점 찍기 시 뷰에서 찍은 위치로 줌인»]
        Say($"공급 점 지정 완료 · {_p.Sources.Count}개 · 목록표에 LWL 입력 필요", _p.Sources.Any(q => !q.Tank && q.Head <= 0));
    }

    /// <param name="roads">
    /// ★[JACK 1210 «서버에서 노드 가져오기 하니까 이 단계에서 도로 수신 중 하면서 도로가 불러지는데 — 이것 역시 INP 생성 단계에서 · 이 단계에서는 순수하게 절점 표고만»]
    /// 참 = 도로가 없으면 먼저 받는다(계량기를 도로 따라 잇는 데 씀) — ⑤ INP 생성 · INP 저장 · 해석 · 진단 준비에서만. ③ 지반고 등 그 밖에서는 안 받는다.
    /// </param>
    private void Build(bool roads = false)
    {
        ReadOptions();
        if (_roadBusy) { Say("관망 만들기 보류 — 사유: 도로 수신 중(완료 후 재시도)", true); return; }
        // [JACK 1210] 길 자료는 ⑤ 의 [급수관 작성하기]로 미리 받아 확인한다 — INP 생성이 저절로 받지 않는다
        using var tr = _doc.Database.TransactionManager.StartTransaction();
        var need = new List<P2>();
        foreach (var rp in _raw.Pipes) if (rp.Pts.Count >= 2) { need.Add(rp.Pts[0]); need.Add(rp.Pts[^1]); }
        var glNotes = new List<string>();
        BusyBar.Stage("지반고 읽는 중", 0, 70);
        var elev = HydroOps.ElevFunc(_doc.Database, tr, _p, need, glNotes);
        BusyBar.Stage("관망 구성 중", 70, 100); BusyBar.Report(0, 1);
        _built = NetRepair.Build(_raw, _p.Options, elev, _p.EffDepth, _p.Book);
        _built.Notes.AddRange(glNotes);
        // ★[JACK 1210 «표고 미입력이 떴는데 해결 기능도 넣어 줘야지 — 목록에 쳐 넣을 수 있게»] 절점에 손으로 넣은 표고(③ 목록 · EPANET 속성 창)를 덮어쓴다
        //   (그 이름의 절점이 값을 넣을 때의 자리 0.5 m 안일 때만 — 이름이 다른 자리로 옮겨 갔으면 안 씀)
        foreach (var n in _built.Net.Nodes)
        {
            if (!_p.Edits.Nodes.TryGetValue(n.Id, out var ne) || ne.Elev is not double z) continue;
            if (ne.At.Length > 0 && HydroEdits.ParseAt(ne.At) is { Count: 1 } na && RawPipe.DistPublic(new P2(na[0].X, na[0].Y), new P2(n.X, n.Y)) > 0.5) continue;
            n.Elev = z; _built.NoElev.Remove(n.Id);
        }
        tr.Commit();
        _built.Net.Options = _p.Hydro; _built.Net.Patterns = _p.Patterns;      // 진단 해석은 DiagPrepare 가 사본으로 바꿔 끼움
        _links = _built.Links; _joins = _built.Joins;
        BusyBar.Report(1, 1);
        _res = null; _verdicts = null;
        Picture();
        Say($"관망 구성 완료 · 절점 {_built.Net.Nodes.Count:N0} · 관로 {_built.Net.Pipes.Count:N0} · 수요 {_built.DemandTotal * Cmd:N1} ㎥/d" + (_built.Notes.Count > 0 ? " · " + string.Join(" · ", _built.Notes) : ""), _built.Notes.Count > 0);
    }

    private void Need() { if (_built == null) Build(); }

    private void SaveInp()
    {
        if (_p.Sources.Any(q => !q.Tank && q.Head <= 0)) { Say("INP 저장 불가 — 사유: 배수지 LWL 미입력(목록표에 입력)", true); return; }
        Build(roads: true);
        var bad = _built!.Net.Validate().Where(i => i.Fatal).ToList();
        if (bad.Count > 0) { Say("INP 생성 불가 — 사유: " + string.Join(" · ", bad.Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)), true); return; }
        var d = new Microsoft.Win32.SaveFileDialog { Title = "EPANET 입력 파일 저장", Filter = "EPANET (*.inp)|*.inp", FileName = "관망.inp" };
        if (d.ShowDialog() != true) return;
        File.WriteAllText(d.FileName, _built.Net.ToInp(), HydroRunner.InpEncoding());      // EPANET 프로그램이 읽는 글자표로(한글 이름이 깨지거나 31바이트를 넘지 않게)
        string unsent = _built.Net.UnsentNote();      // ★[검토 1206 2차 M3] 관망에 없는 이름을 가리키는 제어 · 규칙은 INP 에서 뺐음
        Say($"INP 저장 완료 · {System.IO.Path.GetFileName(d.FileName)} (절점 {_built.Net.Nodes.Count:N0} · 관로 {_built.Net.Pipes.Count:N0})" + (unsent.Length > 0 ? " · " + unsent : ""));
    }

    private void Run()
    {
        Build(roads: true);
        var bad = _built!.Net.Validate();
        if (bad.Any(i => i.Fatal)) { Say("해석 불가 — 사유: " + string.Join(" · ", bad.Where(i => i.Fatal).Take(3).Select(i => (i.Where.Length > 0 ? i.Where + " " : "") + i.Text)), true); return; }
        _res = HydroRunner.Run(_built.Net, HydroOps.RunnerPath(), System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dhpipe-hydro"));
        if (!_res.Ok) { _verdicts = null; Say("해석 실패 — 사유: " + _res.Error, true); Picture(); return; }
        _verdicts = _p.Criteria.Judge(_built.Net, _res);
        int badP = _verdicts.Count(v => v.IsPipe && !v.Ok), badN = _verdicts.Count(v => !v.IsPipe && !v.Ok);
        double pmin = _res.Nodes.Where(kv => _built.Net.Node(kv.Key)?.Kind == HydroNodeKind.Junction).Select(kv => kv.Value.Pressure).DefaultIfEmpty(0).Min();
        double vmax = _res.Pipes.Values.Select(o => Math.Abs(o.Velocity)).DefaultIfEmpty(0).Max();
        _sumRun.Text = $"관로 {_built.Net.Pipes.Count:N0} · 절점 {_built.Net.Nodes.Count:N0} · 수요 {_built.DemandTotal * _p.Hydro.DemandMultiplier * Cmd:N1} ㎥/d · 최소 압력 {pmin:0.0} m · 최대 유속 {vmax:0.00} m/s"
            + (_built.Notes.Count > 0 ? "\n" + string.Join(" · ", _built.Notes) : "") + (_res.Warnings.Count > 0 ? "\n" + string.Join(" · ", _res.Warnings.Take(3)) : "");
        Picture();
        if (_p.ShowInModel) ModelLater();
        ShowPipes(badP + badN > 0);
        Say((badP + badN == 0 ? "해석 완료 · 전체 적합" : $"해석 완료 · 부적합 관로 {badP:N0} · 절점 {badN:N0}") + (_built.Cut.Count > 0 ? $" · 공급 점 미연결 제외 관로 {_built.Cut.Count:N0}개(주황)" : ""), badP + badN > 0 || _built.Cut.Count > 0);
    }

    // ───────────────────────────────────────────────────────── 목록
    private Border? _pickedRow; private string _pickedKey = "";
    private static readonly SolidColorBrush PickedBrush = new(Color.FromArgb(0x55, 0x27, 0xC8, 0xE6));
    /// <param name="pipe">줄 번호 → 그 줄의 관 모양(모형에서 3번 깜박임) — 없으면 문제 자리의 점만.</param>
    /// <param name="fit">줄 번호 → 그 줄을 눌렀을 때 맞춰 볼 자리 · 반경(m) — 오류 크기에 맞춘 확대(JACK 1208 «미세한 게 나오면 그 크기에 맞춰서 줌»). 없으면 span 으로.</param>
    private void ListRows(string title, string[] heads, double[] widths, IEnumerable<(string[] Cells, P2 At, bool Bad)> rows, int total, double span = 120, Func<int, UIElement?>? tail = null, Func<int, List<P2>?>? pipe = null,
        Func<int, (P2 C, double R)?>? fit = null, Func<int, int, Action?>? cell = null, Func<int, Action?>? click = null, string? cellTip = null)
    {
        _rows.Children.Clear();
        _pickedRow = null;
        _listTitle.Text = title;
        if (_rowsScroll != null) _rowsScroll.Visibility = System.Windows.Visibility.Visible;
        Grid Line(string[] cells, Brush ink, bool bold)
        {
            var g = new Grid();
            for (int c = 0; c < widths.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });
            for (int c = 0; c < cells.Length && c < widths.Length; c++)
            {
                var t = new TextBlock { Text = cells[c], Foreground = ink, FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(t, c); g.Children.Add(t);
            }
            return g;
        }
        _rows.Children.Add(new Border { Child = Line(heads, PipeUi.Sub, true), Padding = new Thickness(0, 4, 0, 6), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
        int shown = 0;
        foreach (var (cells, at, bad) in rows)
        {
            if (shown++ >= 600) break;
            var row = new Border { Child = Line(cells, bad ? PipeUi.Warn : PipeUi.Ink, false), Padding = new Thickness(0, 5, 0, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            // ★[JACK 1208 «목록에서 선택했던 건 색칠 — 마우스로 작업하다가 다시 목록을 볼 때 어떤 건지 확인»] 누른 줄은 색을 칠해 둔다(다른 줄을 누를 때까지 ·
            //   보정 · 검색으로 목록을 다시 그려도 같은 줄이면 그대로)
            string rowKey = string.Join("|", cells.Skip(1).Take(3)).Replace("▸ ", "").Replace("▾ ", "") + "@" + at.X.ToString("0.###", CultureInfo.InvariantCulture) + "," + at.Y.ToString("0.###", CultureInfo.InvariantCulture);
            void Pick()
            {
                if (_pickedRow != null && !ReferenceEquals(_pickedRow, row)) { _pickedRow.Background = Brushes.Transparent; _pickedRow.BorderThickness = new Thickness(0, 0, 0, 0.5); _pickedRow.BorderBrush = PipeUi.Line; }
                _pickedRow = row; _pickedKey = rowKey;
                row.Background = PickedBrush; row.BorderThickness = new Thickness(3, 0, 0, 0.5); row.BorderBrush = PipeUi.Accent;
            }
            if (rowKey == _pickedKey) Pick();
            row.MouseEnter += (_, _) => { if (!ReferenceEquals(row, _pickedRow)) row.Background = PipeUi.Tint; };
            row.MouseLeave += (_, _) => { if (!ReferenceEquals(row, _pickedRow)) row.Background = Brushes.Transparent; };
            int rowNo = shown - 1;
            // 누를 수 있는 칸(대상 관 · 원인 관) — 밑줄 · 강조색 · 그 칸을 누르면 줄의 일 대신 그 칸의 일
            if (cell != null && row.Child is Grid cells0)
                foreach (var tb in cells0.Children.OfType<TextBlock>().ToList())
                {
                    if (cell(rowNo, Grid.GetColumn(tb)) is not { } act) continue;
                    tb.Foreground = PipeUi.Accent; tb.TextDecorations = TextDecorations.Underline; tb.Cursor = Cursors.Hand; tb.ToolTip = cellTip ?? "누르면 이 관만 고름(화면은 오류 자리 그대로) — 관이 깜박임";
                    // ★[JACK 1211 «독립 관로 그룹을 펼칠 때 너무 느려져»] 맨 앞 칸(▸ ▾)은 펼치기만 — 전에는 펼치기 전에 그 줄을 고르는 일(뷰 맞춤 · 모형 확대 · 덩어리의 관 수천 개 깜박임)까지 했다
                    int col = Grid.GetColumn(tb);
                    tb.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (col != 0 && !ReferenceEquals(row, _pickedRow)) RowGo(); act(); };
                }
            row.MouseLeftButtonUp += (_, _) => RowGo();
            void RowGo()
            {
                if (span <= 0) return;
                if (_preview != null) { _preview = null; Picture(); _view.Play(); }      // 다른 줄을 누르면 미리보기를 걷는다
                Pick();
                if (click?.Invoke(rowNo) is { } own) { own(); return; }      // 그 줄만의 일(독립 관로 덩어리 = 그 안의 관 모두)
                var f = fit?.Invoke(rowNo);
                if (f is { } v) _view.Focus(v.C, v.R * 2, at); else _view.Focus(at, span);
                RowToModel(at, span, pipe?.Invoke(rowNo), f);
            }
            if (tail?.Invoke(shown - 1) is UIElement extra && row.Child is Grid rg) { Grid.SetColumn(extra, widths.Length - 1); rg.Children.Add(extra); }
            _rows.Children.Add(row);
        }
        if (total > 600) _rows.Children.Add(PipeUi.Note($"… 외 {total - 600:N0}줄"));
        if (total == 0) _rows.Children.Add(PipeUi.Note("해당 없음"));
    }

    private P2 MidOf(int rawIndex)
    {
        var p = _raw.Pipes[rawIndex];
        var a = p.Pts[(p.Pts.Count - 1) / 2]; var b = p.Pts[(p.Pts.Count - 1) / 2 + 1];
        return new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }

    // ───────────────────────────────────────────────────────── DBF 속성편집기(① 불러오기)
    private Border BuildDbfCard()
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        // ★[JACK 1207 «열 추가 · 열 삭제는 별도의 칸과 버튼을 두지 말고 엑셀처럼 마우스 오른쪽 버튼으로»] 열 넣기 · 지우기 · 필터 · 정렬 · 찾기는 표 안(DbfGrid)에서
        _routes.Margin = new Thickness(0, 0, 0, 6); _routes.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_routes);
        // ★[JACK 1207 «저장 버튼도 만들어 줘 — 속성만 편집하고 저장할 수 있도록» → DBF 파일로 내보내기]
        // ★[JACK 1210 «DBF 저장 자체를 없애고 SHP 파일 업데이트 하나로 — 사실상 SHP 저장» · «보정으로 나눠지거나 삭제되거나 늘어나도 DBF 도 동일하게»]
        var save = PipeUi.Btn("SHP 저장", "지금 관(보정한 모양 그대로)과 표의 속성을 SHP 한 벌(.shp · .shx · .dbf)로 — 도형과 속성이 늘 같은 차례(정렬 · 필터와 상관없이 모든 줄) · 저장한 파일로 이어서 작업", () => Safe(SavePipeShp));
        save.Margin = new Thickness(14, 0, 0, 6);
        bar.Children.Add(save);
        // 설명 한 줄: 줄 색의 뜻
        var note = new StackPanel { Orientation = Orientation.Horizontal };
        void Sw(Brush b, string t)
        {
            note.Children.Add(new Border { Width = 14, Height = 12, Background = b, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            note.Children.Add(new TextBlock { Text = t, Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        Sw(NoDiaBrush, "구경 미입력"); Sw(NoMatBrush, "관재질 미입력");
        var noteBox = new Border { Child = note, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 8, 0, 0) };
        var body = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); body.Children.Add(bar);
        DockPanel.SetDock(noteBox, Dock.Bottom); body.Children.Add(noteBox);
        body.Children.Add(_dbf);
        _dbf.Tell = (m, w) => Say(m, w);
        _dbf.TintNames.Add((NoDiaBrush, "구경 미입력")); _dbf.TintNames.Add((NoMatBrush, "관재질 미입력"));      // ★[JACK 1210] 필터 창의 «색으로 필터»
        _dbf.RowTint = dr =>
        {
            int di = _dbf.Heads.IndexOf(DiaCol), mi = _dbf.Heads.IndexOf(MatCol);      // (열을 끌어 옮길 수 있어 자리는 이름으로 찾음)
            return di >= 0 && (dr[di] as string ?? "").Trim().Length == 0 ? NoDiaBrush : mi >= 0 && (dr[mi] as string ?? "").Trim().Length == 0 ? NoMatBrush : null;
        };
        _dbf.Changed += () => Safe(DbfChanged, later: true);
        _dbf.DeleteAsked += names => Safe(() => DeleteDbfColumns(names));
        _dbf.SelectAsked += keys => Safe(() =>
        {
            var qs = new List<RawPipe>();
            foreach (string key in keys) if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no) && no >= 1 && no <= _p.Pipes.Count) qs.Add(_p.Pipes[no - 1]);
            SelectInDrawing(qs, Array.Empty<P2>());
        });
        _dbf.InsertAsked += (name, at) => Safe(() => InsertDbfColumn(name, at));
        _dbf.OrderChanged += order => PipeSettings.SaveText(DbfOrderKey, string.Join("|", order));
        // ★[JACK 1204 «목록에서 덮어서 다중 선택했으면 뷰도 다중 선택된 채로»] 고른 줄의 관을 모두 고른 선으로(다 들어오게 맞춤)
        _dbf.RowsPicked += keys =>
        {
            var lines = new List<List<P2>>();
            foreach (string key in keys)
                if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no) && no >= 1 && no <= _p.Pipes.Count && _p.Pipes[no - 1].Pts.Count > 1)
                    lines.Add(_p.Pipes[no - 1].Pts.ToList());
            if (lines.Count > 0) _view.FocusLines(lines);
        };
        return PipeUi.CardFill("DBF 속성편집기", body);
    }

    /// <summary>편집기의 더한 열들(관마다 Props 의 «DBF:이름»에 든다 · 관재질 제외).</summary>
    private List<string> DbfExtraCols()
    {
        var extra = new List<string>();
        foreach (var q in _p.Pipes)
        {
            if (_pickLayer.Length > 0 && q.Layer != _pickLayer) continue;      // [검토 1210 중간 7] 고른 묶음의 열만 — 다른 묶음의 열이 빈 열로 저장되지 않게
            foreach (string k in q.Props.Keys)
                if (k.StartsWith(DbfKey, StringComparison.Ordinal)) { string n = k[DbfKey.Length..]; if (n != MatCol && !extra.Contains(n)) extra.Add(n); }
        }
        return extra;
    }

    private void LoadDbf()
    {
        var extra = DbfExtraCols();
        // ★[JACK 1207 «테이블 명을 누르고 드래그해서 앞이나 뒤 열로»] 고칠 수 있는 열의 차례 = 사람이 정한 차례(설정에 적어 둠) · 거기 없는 열은 뒤에
        var cols = new List<string> { DiaCol, MatCol };
        cols.AddRange(extra);
        _rawBy.Clear(); _rawCols.Clear();
        foreach (var rl in _p.Layers.Where(q => q.Kind == "관" && q.Path.Length > 0))
        {
            if (SeenShp(rl.Path) is not { } rs) { if (rl.Name == _pickLayer) Say($"DBF 판독 불가 — 사유: «{System.IO.Path.GetFileName(rl.Path)}» 미확인", true); continue; }
            var map = new Dictionary<string, int>();
            for (int fi = 0; fi < rs.Fields.Count; fi++)
            {
                string f = rs.Fields[fi];
                // 이미 짝지은 열(관경 · 관재질 · 관리번호 · 용도)은 표준 이름의 열로 떠 있다 → 또 띄우지 않는다 · 표준 열과 이름이 같은 열도 뺀다(표와 계산이 달라지지 않게)
                if (f.Length == 0 || f == rl.DiaField || f == rl.MatField || f == rl.IdField || f == rl.UseField) continue;
                if (f is "번호" or "묶음" or "길이 m" or "길이_m" || f == DiaCol || f == MatCol || f == IdCol || f == UseCol || _rawHidden.Contains(rl.Name + "|" + f) || map.ContainsKey(f)) continue;
                map[f] = fi;
                if (rl.Name == _pickLayer) { _rawCols.Add(f); if (!cols.Contains(f)) cols.Add(f); }
            }
            _rawBy[rl.Name] = (rs, map, RowsOf(rl, rs));
        }
        var saved = PipeSettings.LoadText(DbfOrderKey, "").Split('|', StringSplitOptions.RemoveEmptyEntries).Where(cols.Contains).Distinct().ToList();
        var heads = new List<string> { "번호", "묶음", "길이 m" };
        heads.AddRange(saved);
        heads.AddRange(cols.Where(c => !saved.Contains(c)));
        int diaAt = heads.IndexOf(DiaCol);
        // ★[JACK 1210 «연장은 연장 칸을 업데이트해야»] 길이를 뜻하는 열(연장 · 길이 · LENGTH …)은 원본 값이 아니라 지금 모양(보정 · 밸브 자리 연장 뒤)에서 잰 값 — 고칠 수 없는 값(고쳐도 다시 잼)
        var isLen = heads.Select(h => DH.Pipe.Core.Model.PipeWords.IsLen(h)).ToArray();
        var shaper = SaveShaper();
        var rows = new List<string[]>();
        for (int i = 0; i < _p.Pipes.Count; i++)
        {
            var p = _p.Pipes[i];
            if (p.Kind.Length > 0 || (_pickLayer.Length > 0 && p.Layer != _pickLayer)) continue;
            var cells = new string[heads.Count];
            double lenNow = LenOf(shaper(p));
            cells[0] = (i + 1).ToString(CultureInfo.InvariantCulture); cells[1] = p.Layer; cells[2] = lenNow.ToString("0.0", CultureInfo.InvariantCulture);
            for (int c = 3; c < heads.Count; c++)
                cells[c] = isLen[c] ? lenNow.ToString("0.###", CultureInfo.InvariantCulture) : c == diaAt ? (p.DiaMm >= 1 ? p.DiaMm.ToString("0.###", CultureInfo.InvariantCulture) : "") : p.Props.TryGetValue(DbfKey + heads[c], out string? v) ? v : RawCell(p, heads[c]);
            rows.Add(cells);
        }
        _dbf.Load(heads, 3, rows);
    }

    /// <summary>
    /// ★[JACK 1210 «밸브 · 펌프 넣은 자리의 토막은 자동으로 밸브 · 펌프의 중심점까지 연장해서 끊겨 저장되지 않도록»] 관의 «저장 모양»을 내는 함수를 만든다 —
    /// 관의 끝이 밸브 · 펌프 토막(Kind 가 있는 짧은 관)의 끝에 닿아 있으면 그 끝을 토막의 가운데 점으로 옮긴 모양(자료의 모양은 그대로 · 닿지 않은 관은 원래 모양).
    /// 표의 길이 열과 SHP 저장이 같은 모양을 쓴다(길이 열 = 저장되는 선의 길이).
    /// </summary>
    private Func<RawPipe, List<P2>> SaveShaper()
    {
        var ends = new List<(P2 At, P2 Mid)>();
        foreach (var q in _p.Pipes)
        {
            if (q.Kind.Length == 0 || q.Pts.Count < 2) continue;
            P2 a = q.Pts[0], b = q.Pts[^1]; var mid = new P2((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            ends.Add((a, mid)); ends.Add((b, mid));
        }
        if (ends.Count == 0) return q => q.Pts;
        // 끝점을 1 cm 칸에 담아 찾는다(둘레 칸까지 — 2 cm 안이면 닿은 것)
        var cell = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < ends.Count; i++) { var k = ((long)Math.Floor(ends[i].At.X * 100), (long)Math.Floor(ends[i].At.Y * 100)); (cell.TryGetValue(k, out var l) ? l : cell[k] = new()).Add(i); }
        P2? Snap(P2 pt)
        {
            long cx = (long)Math.Floor(pt.X * 100), cy = (long)Math.Floor(pt.Y * 100);
            for (long dx = -2; dx <= 2; dx++) for (long dy = -2; dy <= 2; dy++)
                if (cell.TryGetValue((cx + dx, cy + dy), out var l))
                    foreach (int i in l) if (RawPipe.DistPublic(ends[i].At, pt) <= 0.02) return ends[i].Mid;
            return null;
        }
        return q =>
        {
            if (q.Kind.Length > 0 || q.Pts.Count < 2) return q.Pts;
            P2? a = Snap(q.Pts[0]), b = Snap(q.Pts[^1]);
            if (a == null && b == null) return q.Pts;
            var pts = q.Pts.ToList();
            if (a is { } a1) pts[0] = a1;
            if (b is { } b1) pts[^1] = b1;
            return pts;
        };
    }
    private static double LenOf(List<P2> pts) { double l = 0; for (int i = 0; i + 1 < pts.Count; i++) l += RawPipe.DistPublic(pts[i], pts[i + 1]); return l; }

    /// <summary>원본 DBF 의 값(고른 SHP 관로 레이어의 열일 때) — 아니면 빈칸.</summary>
    private string RawCell(RawPipe p, string head)
    {
        if (!_rawBy.TryGetValue(p.Layer, out var rb) || !rb.Cols.TryGetValue(head, out int fi)) return "";
        int r = ShpRow(p);
        if (rb.Rows != null) r = rb.Rows.Now(r);      // 불러온 뒤 원본 줄이 바뀌었으면 지금 줄로(없어진 줄 = 0 → 빈칸)
        return r >= 1 && r <= rb.Shp.Records.Count && fi < rb.Shp.Records[r - 1].Attr.Length ? (rb.Shp.Records[r - 1].Attr[fi] ?? "").Trim() : "";
    }
    /// <summary>이 관의 레이어 원본 DBF 에 그 이름의 열이 있는가.</summary>
    private bool RawHas(RawPipe p, string head) => _rawBy.TryGetValue(p.Layer, out var rb) && rb.Cols.ContainsKey(head);

    /// <summary>편집기의 값을 관 자료로(구경 · 관재질 · 더한 열) — 뷰와 합계를 다시.</summary>
    private void DbfChanged()
    {
        var heads = _dbf.Heads;
        foreach (System.Data.DataRow dr in _dbf.Table.Rows)
        {
            if (!int.TryParse(dr[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no) || no < 1 || no > _p.Pipes.Count) continue;
            var p = _p.Pipes[no - 1];
            for (int c = 3; c < heads.Count; c++)
            {
                if (heads[c] == DiaCol) { double d = NetImport.Number(dr[c] as string ?? ""); p.DiaMm = d >= 1 ? d : 0; }
                else if (DH.Pipe.Core.Model.PipeWords.IsLen(heads[c])) continue;      // 길이 열 = 모양에서 잰 값(고친 값은 안 받음)
                else
                {
                    string nv = (dr[c] as string ?? "").Trim();
                    if (RawHas(p, heads[c]) && !p.Props.ContainsKey(DbfKey + heads[c]) && nv == RawCell(p, heads[c])) continue;
                    p.Props[DbfKey + heads[c]] = nv;
                }
            }
        }
        Rebuild();
    }

    /// <summary>★[JACK 1207 «목록에서 클릭하면 모형 탭에서 그 위치로 줌인되게»] 목록의 줄을 누르면 도면 화면도 그 자리로(반경 = 뷰 폭의 2배 · 적어도 10 m — 둘레가 보이게).</summary>
    /// <summary>
    /// 목록의 줄을 눌렀을 때 모형 화면 — 그 자리로 확대하고, 그 관을 3번 깜박이고, 문제 자리에 노란 점을 깜박인다(JACK 1208).
    /// ★[JACK 1208 «검사 종류를 골라 나온 목록에서는 눌러도 모형에서 그 관로로 안 가»] 기록에 확대 실패가 없었다 — 도면에서 명령이 도는 중이라 말없이 건너뛴 것으로 보임
    ///   (원인은 재지 못함) → 건너뛸 때는 알리고 · 깜박임은 그래도 한다(화면 그림은 명령 중에도 된다) · 누를 때마다 기록에 한 줄.
    /// </summary>
    /// <summary>펼쳐 둔 독립 관로 덩어리(덩어리의 가장 작은 관 번호 · 관 수 — 보정으로 번호가 바뀌면 접힌다).</summary>
    private readonly HashSet<string> _openGroups = new();
    private static string GroupKey(List<NetIssue> mem) => mem.Count == 0 ? "" : mem.Min(m => m.Pipe) + ":" + mem.Count;

    /// <summary>독립 관로 덩어리 줄을 눌렀을 때 — 그 안의 관이 다 들어오게 맞추고(뷰 · 모형) · 뷰에서는 모두 고른 것으로 · 모형에서는 모두 깜박인다.</summary>
    private void GoGroup(List<List<P2>> pipes)
    {
        if (pipes.Count == 0) return;
        double x0 = pipes.Min(q => q.Min(p => p.X)), x1 = pipes.Max(q => q.Max(p => p.X)), y0 = pipes.Min(q => q.Min(p => p.Y)), y1 = pipes.Max(q => q.Max(p => p.Y));
        var c = new P2((x0 + x1) / 2, (y0 + y1) / 2);
        double r = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.65, 0.5);
        _view.FocusLines(pipes);
        bool busy = !_modal && CmdActive();
        if (busy) Say("모형 확대 보류 — 사유: 도면 명령 실행 중(Esc 필요)", true);
        else
        {
            try { using (_doc.LockDocument()) HydroOps.ZoomTo(_doc, c.X, c.Y, r); try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            catch (System.Exception ex) { PipeLog.Line("[관망] 도면 확대 — " + ex.Message); }
        }
        try { HydroBlink.Start(_doc, pipes, c); } catch (System.Exception ex) { PipeLog.Line("[관망] 깜박임 — " + ex.Message); }
    }

    /// <summary>목록의 «대상 관 · 원인 관» 칸을 눌렀을 때 — 그 관이 다 들어오게 맞추고(뷰 · 모형) 그 관을 깜박인 뒤 오류 자리를 깜박인다.</summary>
    /// <param name="cause">★[JACK 1210 스샷 «중복의 경우 대상 관과 원인 관을 눌렀을 때 색상이 똑같아 구분이 안 돼»] 참 = 원인 관 — 주황으로(대상 관 = 하늘색).</param>
    private void GoPipe(int idx, P2 at, bool cause = false)
    {
        // ★[JACK 1208 «대상 관 · 원인 관을 누를 때 해당 관의 전체가 보이게 뷰를 맞추지 말고 — 무조건 오류 위치가 줌인되고 그 위치에서 뷰 변화 없이 객체만 선택되는 걸로»]
        //   확대는 줄을 누를 때(오류 자리로) 이미 됐다 → 여기서는 뷰 · 모형 화면을 안 옮기고 그 관만 고른 것으로 보인다(뷰 = 고른 선 · 모형 = 깜박임)
        if (idx < 0 || idx >= _raw.Pipes.Count || _raw.Pipes[idx].Pts.Count < 2) return;
        var pts = _raw.Pipes[idx].Pts;
        _view.SelColor = cause ? Color.FromRgb(0xFF, 0x9A, 0x2E) : Color.FromRgb(0x27, 0xC8, 0xE6);
        _view.Selected = new List<List<P2>> { pts }; _view.InvalidateVisual();
        try { HydroBlink.Start(_doc, pts, at); } catch (System.Exception ex) { PipeLog.Line("[관망] 깜박임 — " + ex.Message); }
        Say($"{(cause ? "원인 관" : "대상 관")} {idx + 1}번 · 길이 {_raw.Pipes[idx].Length:0.0} m · D{_raw.Pipes[idx].DiaMm:0}");
    }

    private void RowToModel(P2 at, double span, List<P2>? pipe, (P2 C, double R)? fit = null)
    {
        bool busy = !_modal && CmdActive();
        string cmd = "";
        if (busy) { try { cmd = _doc.CommandInProgress ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } Say($"모형 확대 보류 — 사유: 도면 명령 실행 중({(cmd.Length > 0 ? cmd : "명령")} · Esc 필요)", true); }
        else if (fit is { } f)
        {
            try { using (_doc.LockDocument()) HydroOps.ZoomTo(_doc, f.C.X, f.C.Y, f.R); try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            catch (System.Exception ex) { PipeLog.Line("[관망] 도면 확대 — " + ex.Message); }
        }
        else ModelZoom(at, span);
        try { HydroBlink.Start(_doc, pipe, at); } catch (System.Exception ex) { PipeLog.Line("[관망] 깜박임 — " + ex.Message); }
        PipeLog.Line($"[관망] 목록 줄 → 모형 {(busy ? "확대 건너뜀(명령 실행 중 " + cmd + ")" : "확대")} · 관 모양 {(pipe == null ? "없음" : pipe.Count + "점")}");
    }

    private void ModelZoom(P2 at, double span)
    {
        try
        {
            using (_doc.LockDocument()) HydroOps.ZoomTo(_doc, at.X, at.Y, Math.Max(span * 2, 10));
            try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 도면 확대 — " + ex.Message); }
    }

    private const string DbfOrderKey = "HydroDbfColumnOrder";

    /// <summary>
    /// ★[JACK 1210 «DBF 저장을 없애고 SHP 저장 하나로» · «보정으로 나눠지거나 삭제되거나 늘어나도 DBF 도 동일하게» · «불러오기 탭 · 보정 탭 모두에 SHP 저장하기 버튼 ·
    ///   아웃풋하고도 연속적으로 이어서 작업»] 관 묶음을 SHP 한 벌로 저장 — 고른 묶음이 관이면 그것 · 아니면 관 묶음마다 차례로(파일 이름을 묶음마다 물음).
    /// </summary>
    private void SavePipeShp()
    {
        var mine = _p.Layers.Where(l => l.Kind is "관" or "도면").Select(l => l.Name).ToList();      // [검토 1210 중간 4] 도면에서 고른 선 묶음도(내보내기만)
        if (mine.Count == 0) { Say("SHP 저장 불가 — 사유: 관로 묶음 해당 없음", true); return; }
        var targets = mine.Contains(_pickLayer) ? new List<string> { _pickLayer } : mine;
        string was = _pickLayer;
        int done = 0;
        try
        {
            foreach (string name in targets)
            {
                _pickLayer = name; LoadDbf();      // 그 묶음의 표(모든 열 · 고친 값)를 채워 그대로 쓴다
                // [검토 1210 낮음 2] 한 묶음이 실패해도 앞 묶음의 화면 갱신 · 뒤 묶음 저장은 한다
                try { if (SaveShpFile(_dbf, name, false)) done++; }
                catch (System.Exception ex) { Say($"SHP 저장 실패 — «{name}» 사유: {ex.Message}", true); PipeLog.Line("[SHP 저장] " + name + " — " + ex); }
            }
        }
        finally
        {
            _pickLayer = was;
            try { if (done > 0) { string last = _state.Text; var ink = _state.Foreground; Rebuild(); Go(_step); _state.Text = targets.Count > 1 ? $"SHP 저장 완료 · 관로 묶음 {done:N0}개" : last; _state.Foreground = ink; } else if (_step == 0) LoadDbf(); }
            catch (System.Exception ex) { PipeLog.Line("[SHP 저장] 화면 다시 그리기 — " + ex.Message); }
        }
    }

    /// <summary>
    /// 표의 줄마다 도형(관 = 지금 모양 · 계량기 = 자리)과 속성을 같은 차례로 SHP 한 벌(.shp · .shx · .dbf · .cpg · .prj)에 쓴다.
    ///   · 차례 = 화면 정렬 · 필터와 상관없이 맨 앞 열(번호)의 차례 · 모든 줄.
    ///   · 열 = 표의 열 그대로(맨 앞의 번호 · 묶음은 뺌 · «길이 m»는 지금 모양에서 잰 값 — 원본의 연장 열은 보정 전 값일 수 있다).
    ///   · 저장한 파일이 그 묶음의 새 원본이 된다(줄 번호 · 줄 지문 · 속성 칸 이름을 새 파일에 맞춤) → 저장 뒤에도 이어서 고치고 다시 저장할 수 있다.
    ///   · 원본과 같은 이름으로 저장하면 원본 한 벌을 «이름_원본백업_시각»으로 먼저 남긴다. 다른 묶음의 원본 위에는 못 쓴다.
    /// 돌려줌 = 저장했는가.
    /// </summary>
    private bool SaveShpFile(DbfGrid grid, string layer, bool meter)
    {
        if (grid.Table.Rows.Count == 0) { Say($"SHP 저장 불가 — 사유: «{layer}» 저장 대상 해당 없음", true); return false; }
        var own = _p.Layers.FirstOrDefault(l => l.Name == layer);
        var src = own != null && own.Path.Length > 0 ? own : null;
        // [검토 1210 높음 1] 계량기 표가 다른 묶음의 것이면(이 묶음은 번호만 보이는 목록) 저장하지 않는다 — 다른 묶음의 자리 · 속성을 이 묶음 파일로 쓰게 된다
        if (meter && _meterGridLayer != layer) { Say($"SHP 저장 불가 — 사유: «{layer}» 표 미표시(원본 줄 모름 또는 원본 판독 불가)", true); return false; }
        // [검토 1210 높음 2] 원본을 못 읽은 채 저장하면 원본 열이 다 빠진 파일이 새 원본이 된다 → 막는다
        ShapeFile? origShp = src != null ? SeenShp(src.Path) : null;
        if (src != null && origShp == null) { Say($"SHP 저장 불가 — 사유: «{layer}» 원본 판독 불가({System.IO.Path.GetFileName(src.Path)}) → 원본 열 누락 방지", true); return false; }
        var prjFrom = src ?? _p.Layers.FirstOrDefault(l => l.Path.Length > 0 && File.Exists(System.IO.Path.ChangeExtension(l.Path, ".prj")));
        string dwg = _doc.Name ?? "";
        string baseName = layer.Length > 0 ? layer : System.IO.Path.GetFileNameWithoutExtension(dwg) is { Length: > 0 } n ? n : "관망";
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = $"SHP 저장 — «{baseName}»", Filter = "SHP 파일 (*.shp)|*.shp", DefaultExt = ".shp", AddExtension = true, OverwritePrompt = true,
            FileName = (src != null ? System.IO.Path.GetFileNameWithoutExtension(src.Path) : baseName) + (src != null && System.IO.Path.GetFileNameWithoutExtension(src.Path).EndsWith("_수정", StringComparison.Ordinal) ? "" : "_수정") + ".shp" };
        try { string dir = System.IO.Path.GetDirectoryName(src != null ? src.Path : dwg) ?? ""; if (dir.Length > 0 && System.IO.Directory.Exists(dir)) dlg.InitialDirectory = dir; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (dlg.ShowDialog(this) != true) return false;
        string path = dlg.FileName;
        static bool Same(string a, string b) { try { return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); } catch (System.Exception) { return false; } }
        if (_p.Layers.Any(l => l.Path.Length > 0 && !ReferenceEquals(l, src) && Same(l.Path, path)))
        { Say("SHP 저장 불가 — 사유: 다른 묶음의 원본 파일과 같은 이름 → 다른 이름으로 저장", true); return false; }
        bool onto = src != null && Same(src.Path, path);

        var heads = grid.Heads.ToList();
        int skip = meter ? 1 : 2;      // 계량기 = 원본줄 · 관 = 번호 · 묶음
        var outHeads = heads.Skip(skip).ToList();
        int dropOwnLen = -1;
        // [검토 1210] 짝지은 열(구경 · 관재질 · 관리번호 · 관용도)은 원본의 열 이름으로 쓴다 — 원본 SHP 의 열 구성이 표준 이름으로 바뀌지 않게(이름이 다른 열과 겹치면 표준 이름 그대로)
        var stdOf = new Dictionary<string, string>();      // 쓴 이름 → 표준 이름
        if (src != null && !meter)
            foreach (var (std, orig) in new[] { (DiaCol, src.DiaField), (MatCol, src.MatField), (IdCol, src.IdField), (UseCol, src.UseField) })
            {
                int at = outHeads.IndexOf(std);
                if (at < 0 || orig.Length == 0 || orig == std || outHeads.Contains(orig)) continue;
                outHeads[at] = orig; stdOf[orig] = std;
            }
        // 길이 열 — 원본에 길이 열(연장 등)이 있으면 그 열을 지금 길이로 쓰고 «길이 m»는 뺀다 · 없으면 «길이 m»를 넣는다
        var lenCols = new List<int>();
        if (!meter)
        {
            for (int c = 0; c < outHeads.Count; c++) if (DH.Pipe.Core.Model.PipeWords.IsLen(outHeads[c])) lenCols.Add(c);
            if (lenCols.Count > 0) { int own0 = outHeads.IndexOf("길이 m"); if (own0 >= 0) { outHeads.RemoveAt(own0); lenCols = lenCols.Select(c => c > own0 ? c - 1 : c).ToList(); dropOwnLen = own0; } }
        }
        var shaper = meter ? null : SaveShaper();
        int grown = 0;
        var items = new List<(double Order, IReadOnlyList<P2> Shape, string[] Cells, object Ref)>();
        int lost = 0;
        foreach (System.Data.DataRow dr in grid.Table.Rows)
        {
            if (!int.TryParse(dr[0] as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int no)) { lost++; continue; }
            IReadOnlyList<P2>? shape = null; object? who = null;
            if (meter) { if (_meterBy.TryGetValue(no, out var m)) { shape = new[] { m.At }; who = m; } }
            else if (no >= 1 && no <= _p.Pipes.Count && _p.Pipes[no - 1].Pts.Count >= 2)
            {
                var q0 = _p.Pipes[no - 1]; var sh = shaper!(q0);
                if (!ReferenceEquals(sh, q0.Pts)) grown++;      // 밸브 · 펌프 가운데까지 늘린 관
                shape = sh.ToList(); who = q0;
            }
            if (shape == null || who == null) { lost++; continue; }
            var cells = new string[outHeads.Count];
            for (int c = 0, g = skip; c < outHeads.Count; c++, g++) { if (dropOwnLen >= 0 && c == dropOwnLen) g++; cells[c] = dr[g] as string ?? ""; }
            if (lenCols.Count > 0 && who is RawPipe lq)
            {
                string lv = LenOf(shape.ToList()).ToString("0.###", CultureInfo.InvariantCulture);
                foreach (int c in lenCols) { cells[c] = lv; if (lq.Props.ContainsKey(DbfKey + outHeads[c])) lq.Props[DbfKey + outHeads[c]] = lv; }      // 관에 남아 있던 옛 길이 값도 맞춤
            }
            items.Add((no > 0 ? no : 1e9 - no, shape, cells, who));      // 없어진 원본 줄(−번호)은 맨 뒤
        }
        if (items.Count == 0) { Say($"SHP 저장 불가 — 사유: «{layer}» 도형이 있는 줄 해당 없음", true); return false; }
        items.Sort((x, y) => x.Order.CompareTo(y.Order));
        // [검토 1210 중간 6] 원본에는 있는데 표에 없는 줄(도형 없는 줄 · 보정으로 지운 관 · 불러온 뒤 원본에 더해진 줄)은 저장 파일에 없다 → 수를 알린다
        int dropped = 0;
        if (origShp != null)
        {
            var kept = new HashSet<int>();
            foreach (var it in items) { int r = it.Ref is RawMeter rm ? rm.Row : ShpRow((RawPipe)it.Ref); if (r > 0) kept.Add(r); }
            dropped = Math.Max(0, origShp.Records.Count - kept.Count);
        }

        // 좌표계 파일은 덮어쓰기 전에 읽어 둔다 · 원본 위에 쓰면 원본 한 벌을 먼저 남긴다
        byte[]? prjBytes = null;
        try { string from = prjFrom != null ? System.IO.Path.ChangeExtension(prjFrom.Path, ".prj") : ""; if (from.Length > 0 && File.Exists(from)) prjBytes = File.ReadAllBytes(from); } catch (System.Exception ex) { PipeLog.Line("[SHP 저장] 좌표계 파일 읽기 — " + ex.Message); }
        string backNote = "";
        if (onto)
        {
            string stamp = "_원본백업_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            foreach (string ext in new[] { ".shp", ".shx", ".dbf", ".cpg", ".prj" })
            {
                string f = System.IO.Path.ChangeExtension(path, ext);
                if (File.Exists(f)) File.Copy(f, System.IO.Path.Combine(System.IO.Path.GetDirectoryName(f) ?? "", System.IO.Path.GetFileNameWithoutExtension(f) + stamp + ext), false);      // 백업을 못 만들면 예외 → 덮어쓰지 않음
            }
            backNote = " · 원본 백업 «" + System.IO.Path.GetFileNameWithoutExtension(path) + stamp + "»";
        }
        var fields = DH.Pipe.Core.Export.ShpWriter.Write(path, meter, items.Select(i => i.Shape).ToList(), outHeads, items.Select(i => (IReadOnlyList<string>)i.Cells).ToList());
        try { if (prjBytes != null) File.WriteAllBytes(System.IO.Path.ChangeExtension(path, ".prj"), prjBytes); } catch (System.Exception ex) { PipeLog.Line("[SHP 저장] 좌표계 파일 쓰기 — " + ex.Message); }
        int cut = 0;
        for (int c = 0; c < outHeads.Count; c++) if (fields[c].Name != outHeads[c].Trim().Replace(' ', '_')) cut++;

        // 저장한 파일을 그 묶음의 새 원본으로 — 줄 번호 · 줄 지문 · 속성 칸 이름을 새 파일에 맞춘다(SHP 에서 온 묶음만 · 도면에서 고른 묶음은 내보내기만)
        bool linked = false;
        if (src != null)
        {
            try
            {
                var shp2 = ShapeFile.Read(path, 2000000);
                if (shp2.Records.Count != items.Count) throw new InvalidOperationException($"다시 읽은 줄 수 {shp2.Records.Count:N0} ≠ 쓴 줄 수 {items.Count:N0}");
                // [검토 1210 낮음 1] 던질 수 있는 것(줄 지문)을 먼저 만든 뒤 자료를 바꾼다 — 반쯤 이어진 상태가 남지 않게
                string sigs = ShpRows.Sigs(shp2);
                string F(string head, string keep) { int i = outHeads.FindIndex(h => h == head || (stdOf.TryGetValue(h, out string? st) && st == head)); return i >= 0 ? fields[i].Name : keep; }
                if (meter)
                {
                    for (int i = 0; i < items.Count; i++) ((RawMeter)items[i].Ref).Row = i + 1;
                    if (src.KeyField.Length > 0) src.KeyField = F(src.KeyField, src.KeyField);
                    _meterShown = "";
                }
                else
                {
                    for (int i = 0; i < items.Count; i++) { var q = (RawPipe)items[i].Ref; q.Source = "SHP:" + (i + 1).ToString(CultureInfo.InvariantCulture); q.FromMulti = false; }
                    src.DiaField = F(DiaCol, src.DiaField); src.MatField = F(MatCol, src.MatField); src.IdField = F(IdCol, src.IdField); src.UseField = F(UseCol, src.UseField);
                    if (outHeads.Contains(IdCol)) src.Renumber = false;      // 관리번호가 파일에 들어갔다 — 다시 읽어도 새로 매기지 않음
                    _rawHidden.RemoveWhere(k => k.StartsWith(src.Name + "|", StringComparison.Ordinal));
                    // [검토 1210 중간 5] 이 묶음에서 저장되지 않은 관(밸브 · 펌프 토막)은 새 파일에 줄이 없다 → 옛 줄 번호를 지운다(다른 관의 줄을 가리키지 않게)
                    var saved = new HashSet<RawPipe>(items.Select(i => (RawPipe)i.Ref));
                    foreach (var q in _p.Pipes) if (q.Layer == src.Name && !saved.Contains(q) && q.Source.StartsWith("SHP:", StringComparison.Ordinal)) q.Source = "";
                }
                src.Path = path; src.RowSigs = sigs;
                _rowsSeen.Clear(); _mapDone.Clear();
                linked = true;
                try { HydroOps.Save(_doc.Database, _p); } catch (System.Exception ex) { PipeLog.Line("[SHP 저장] 도면에 적기 — " + ex.Message); }
            }
            catch (System.Exception ex) { PipeLog.Line("[SHP 저장] 새 원본으로 잇기 실패(파일은 저장됨 · 묶음은 옛 원본 그대로) — " + ex.Message); }
        }
        Say($"SHP 저장 완료 · «{layer}» {items.Count:N0}개 · {outHeads.Count}열" + (lost > 0 ? $" · 도형 없는 줄 {lost:N0}개 제외" : "") + (dropped > 0 ? $" · 원본 {origShp!.Records.Count:N0}줄 중 {dropped:N0}줄 없음(지운 관 · 도형 없는 줄)" : "") + (grown > 0 ? $" · 밸브 · 펌프 자리 연장 {grown:N0}개" : "") + (cut > 0 ? $" · 열 이름 {cut}개 축약(한글 5자)" : "") + (prjBytes != null ? "" : " · 좌표계 파일(.prj) 없음")
            + backNote + (src != null && !linked ? " · 새 원본 연결 실패(옛 원본 유지)" : "") + $" · {System.IO.Path.GetFileName(path)}", lost > 0 || (src != null && !linked));
        PipeLog.Line($"[SHP 저장] {path} · {(meter ? "점" : "선")} {items.Count}개 · {outHeads.Count}열 · 제외 {lost} · 이름 줄임 {cut} · prj {prjBytes != null} · 덮어씀 {onto} · 새 원본 {linked}");
        return true;
    }

    /// <summary>열 넣기(표의 오른쪽 단추 메뉴) — at = 고칠 수 있는 열들 가운데 몇 번째 앞.</summary>
    private void InsertDbfColumn(string name, int at)
    {
        name = (name ?? "").Trim().Replace("|", "");
        if (name.Length == 0) { Say("열 추가 불가 — 사유: 열 이름 미입력", true); return; }
        // [검토 1210 중간 1] DBF 열 이름은 10바이트(한글 5자)까지 — 넘는 이름은 SHP 저장 때 잘려 다시 열면 다른 열로 떠서 저장할 때마다 열이 늘었다 → 처음부터 막는다
        try { System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); if (System.Text.Encoding.GetEncoding(949).GetByteCount(name.Replace(' ', '_')) > 10) { Say($"열 추가 불가 — 사유: «{name}» 이름 길이 초과(한글 5자 · 영문 10자 이내)", true); return; } }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (name.Contains(' ')) name = name.Replace(' ', '_');
        if (DH.Pipe.Core.Model.PipeWords.IsDia(name) || DH.Pipe.Core.Model.PipeWords.IsMat(name) || _dbf.Heads.Contains(name, StringComparer.OrdinalIgnoreCase)) { Say($"열 추가 불가 — 사유: «{name}» 중복", true); return; }
        foreach (var p in _p.Pipes) if (p.Kind.Length == 0 && (_pickLayer.Length == 0 || p.Layer == _pickLayer) && !RawHas(p, name)) p.Props[DbfKey + name] = "";
        var order = _dbf.Heads.Skip(_dbf.FixedCount).ToList();
        order.Insert(Math.Clamp(at, 0, order.Count), name);
        PipeSettings.SaveText(DbfOrderKey, string.Join("|", order));
        LoadDbf();
        Say($"열 추가 완료 · «{name}»");
    }

    private void DeleteDbfColumns(List<string> names)
    {
        names = names.Where(n => n != DiaCol && n != MatCol).ToList();
        if (names.Count == 0) { Say("열 삭제 불가 — 사유: 구경 · 관재질은 필수 열", true); return; }
        if (MessageBox.Show(this, $"열 {string.Join(" · ", names.Select(n => "«" + n + "»"))} 삭제 — 진행 여부 확인", "열 삭제", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        foreach (var p in _p.Pipes) if (_pickLayer.Length == 0 || p.Layer == _pickLayer) foreach (string n in names) p.Props.Remove(DbfKey + n);
        foreach (string n in names) if (_rawCols.Contains(n)) _rawHidden.Add(_pickLayer + "|" + n);      // 원본 DBF 의 열은 이번 작업 동안 감춘다(원본 파일은 그대로)
        LoadDbf();
        Say($"열 삭제 완료 · {string.Join(" · ", names)}");
    }

    /// <summary>★[JACK 1203 «뷰 창 위 설명 창에 뭐뭐 했음 그런 말투 다 빼고 선 객체 몇 개 · 폴리선 객체 몇 개 이것만»] 뷰 위의 띠 = 불러온 객체 수.</summary>
    private void UpdateBanner()
    {
        int ln = 0, pl = 0, shp = 0;
        try
        {
            var db = _doc.Database;
            foreach (var p in _p.Pipes)
            {
                if (p.Kind.Length > 0) continue;
                if (!p.Source.StartsWith("DWG:", StringComparison.Ordinal)) { shp++; continue; }
                ObjectId id = CivilUtil.FromHandle(db, p.Source[4..]);
                if (!id.IsNull && id.ObjectClass.DxfName == "LINE") ln++; else pl++;
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        _banner.Text = $"선 객체 {ln:N0}개 · 폴리선 객체 {pl:N0}개" + (shp > 0 ? $" · SHP 관로 {shp:N0}개" : "");
        _banner.Foreground = PipeUi.Ink;
    }

    // ───────────────────────────────────────────────────────── ③ 반영된 지반고 · ④ 사용량
    /// <summary>③ 목록 — 절점마다 어떤 지반고가 반영됐는지(원지반 · 서버 등고선 · 없음). 보기만.</summary>
    /// <summary>★[JACK 1207 «뷰 탭의 줌인도 좀 더 많이»] 지반고 목록의 줄을 눌렀을 때 뷰에 보이는 폭(m) — 전 120.</summary>
    private const double GlSpan = 25;

    private string _csNote = ""; private bool _csTried, _satOn;

    /// <summary>좌표계 자동 찾기 — 확실하면 적용(도면에 좌표계가 없고 새 원점이면 도면 좌표계로 · 아니면 자료의 좌표계로), 아니면 알림만.</summary>
    private void GuessCs()
    {
        var g = HydroGeo.GuessByRoads(_p);
        if (g.Epsg == 0) { _csNote = "좌표계 자동 탐색 실패 — 사유: " + g.Note + " → [위성지도] 확인 후 [변경] 필요"; Say(_csNote, true); return; }
        string near = $"관로-도로 이격 {g.Med:0.#} m(중앙값)" + (g.Next < double.MaxValue ? $" · 차순위 후보 {g.Next:0.#} m" : "");
        if (!g.Sure) { _csNote = $"좌표계 자동 탐색 불확실 · 최근접 {HydroOps.EpsgName(g.Epsg)}({near}) → [위성지도] 확인 후 [변경] 필요"; Say(_csNote, true); return; }
        var db = _doc.Database;
        // [검토 1208 ① ③] 지금 실제로 쓰는 원점과 같으면 아무것도 안 건드린다(받아 둔 등고선을 버리지 않음) ·
        //   다르면 도면에 좌표계가 없고 새 원점일 때 도면 좌표계로 적고, 그래도 실제 원점이 찾은 것과 다르면 자료의 좌표계로 박아 둔다 ·
        //   원점이 바뀌었으면 받아 둔 등고선(옛 원점의 것) · 관망 · 위성지도를 반드시 버린다
        int before = HydroOps.EpsgFor(db, _p, out _);
        if (before != g.Epsg)
        {
            if (HydroOps.DrawingEpsg(db) == 0 && HydroOps.CsCodeOf(g.Epsg).Length > 0) HydroOps.AssignCsIfMissing(db, g.Epsg);
            _p.Epsg = 0;
            if (HydroOps.EpsgFor(db, _p, out _) != g.Epsg) _p.Epsg = g.Epsg;
            if (HydroOps.EpsgFor(db, _p, out _) != before) RoadsStale();
            HydroOps.ClearField(db);
            _built = null;
            SatOff();
        }
        _csNote = $"좌표계 자동 탐색 완료 · {HydroOps.EpsgName(g.Epsg)} · {near} → [위성지도] 확인 필요";
        Say(_csNote);
    }

    /// <summary>[검토 1208 ⑤] 좌표계가 바뀌면 깔아 둔 위성지도(옛 원점으로 받은 것)를 걷는다 — 남겨 두면 새 좌표계가 틀린 것처럼 보인다.</summary>
    private void SatOff() { if (!_satOn) return; _satOn = false; try { _view.BaseMap = SatBase.Load(_doc.Database); _view.InvalidateVisual(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

    private CheckBox? _viewChk;
    private Action<bool, bool>? _showView;
    /// <summary>불러온 것 전체(관 · 계량기 · 시설)의 범위 + 둘레 5 % — 없으면 null.</summary>
    private (double X0, double Y0, double X1, double Y1)? DataBox()
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        void Add(double x, double y) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        foreach (var p in _raw.Pipes) foreach (var q in p.Pts) Add(q.X, q.Y);
        foreach (var m in _raw.Meters) Add(m.At.X, m.At.Y);
        foreach (var f in _p.Facilities) Add(f.X, f.Y);
        if (x0 > x1) return null;
        double pad = Math.Max(20, Math.Max(x1 - x0, y1 - y0) * 0.05);
        return (x0 - pad, y0 - pad, x1 + pad, y1 + pad);
    }

    /// <summary>
    /// 위성지도를 깐다(한 번 더 누르면 도면에 깔린 것으로 되돌림) — 좌표계가 맞는지 눈으로 보는 용도.
    /// ★[JACK 1210 «뷰 창의 그때 사이즈로만 불러져서 줌아웃하면 안 보이는 부분이 생겨 — 불러온 객체의 범위를 자동 인식해서 · 뷰가 체크 해제면 자동으로 뷰 체크»]
    ///   바탕 = 불러온 것 전체 범위(48장 안에서 가장 자세한 단계) + 그 위에 지금 보이는 범위(더 자세히 — 확대해 있을 때만).
    ///   확대 · 이동한 뒤 다시 누르면 보이는 범위만 더 자세히 다시 받고(바탕은 그대로), 그대로 다시 누르면 끈다. 뷰가 꺼져 있으면 켜고 깐다.
    /// </summary>
    private void SatCheck()
    {
        if (_viewChk != null && _viewChk.IsChecked != true)
        {
            _viewChk.IsChecked = true; PipeSettings.SaveText("HydroViewOn", "1");
            try { _showView?.Invoke(true, true); UpdateLayout(); _view.Fit(); } catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 위성지도 — 뷰 켜기: " + ex.Message); }
        }
        var all = DataBox();
        var vbq = _view.VisibleBox();
        if (all == null && vbq == null) { Say("위성지도 표시 불가 — 사유: 관로 미입력", true); return; }
        var vb = vbq ?? all!.Value;
        var whole = all ?? vb;
        int epsg = HydroOps.EpsgFor(_doc.Database, _p, out _);
        if (_satOn && _satEpsg == epsg && !_satMoved(vb)) { SatOff(); Say("위성지도 해제 완료"); return; }
        // 바탕(전체 범위) — 이미 같은 좌표계 · 같은 범위로 받아 둔 것이 있으면 다시 안 받는다
        string note = "";
        if (_satWhole == null || _satWholeEpsg != epsg || _satWholeBox != whole)
        {
            var (bt, bn) = HydroGeo.FetchSat(whole.X0, whole.Y0, whole.X1, whole.Y1, epsg);
            if (bt.Count == 0) { PipeLog.Line("[관망] 위성지도 전체 범위 — " + bn); _satWhole = null; note = "전체 범위 수신 실패(" + bn + ")"; }
            else { _satWhole = bt; _satWholeEpsg = epsg; _satWholeBox = whole; note = "전체 범위 " + bn; }
        }
        else note = "전체 범위 유지";
        // 보이는 범위(더 자세히) — 전체의 70 % 보다 좁게 보고 있을 때만
        var tiles = new List<SatBase.Tile>();
        if (_satWhole != null) tiles.AddRange(_satWhole);
        bool zoomed = vbq != null && (vb.X1 - vb.X0) < (whole.X1 - whole.X0) * 0.7;
        if (zoomed || _satWhole == null)
        {
            var (dt, dn) = HydroGeo.FetchSat(vb.X0, vb.Y0, vb.X1, vb.Y1, epsg);
            if (dt.Count > 0) { tiles.AddRange(dt); note += " · 보이는 범위 " + dn; }
            else if (_satWhole == null) { Say("위성지도 수신 실패 — 사유: " + dn, true); return; }
        }
        _view.BaseMap = tiles; _view.InvalidateVisual();
        _satOn = true; _satBox = vb; _satEpsg = epsg;
        _satFine.Clear();
        _view.Settled -= SatFollow; _view.Settled += SatFollow;      // 이제부터는 확대 · 옮김이 멈출 때마다 보이는 범위를 저절로 더 자세히
        Say($"위성지도 표시 완료 · {note} · {HydroOps.EpsgName(epsg)}");
    }

    // ★[JACK 1210 «웹 네이버 위성지도처럼 확대 축소에 따라서 실시간으로 해상도가 변경되는 식으로 · 위성지도는 판단용이라 꼭 삽입시켜서 볼 필요는 없음»]
    //   뷰에서만(도면에는 안 넣음): 확대 · 옮김이 멈추면 보이는 범위(둘레 15 % 더)를 그 배율에 맞는 단계로 뒤에서 받아 덧깐다 — 받는 동안 줌 · 이동은 안 멈춘다.
    //   받은 것은 여섯 벌까지 기억(같은 곳을 다시 보면 안 받음 · 오래된 것부터 버림) · 전체의 70 % 넘게 보고 있으면 바탕(전체 범위)만.
    private readonly List<((double X0, double Y0, double X1, double Y1) Box, List<SatBase.Tile> Tiles)> _satFine = new();
    private bool _satBusy;
    private void SatFollow()
    {
        if (!_satOn || _satBusy || _gone || _satWhole == null) return;
        if (_view.VisibleBox() is not { } vb) return;
        var whole = _satWholeBox;
        double w = vb.X1 - vb.X0, h = vb.Y1 - vb.Y0;
        if (w <= 0 || h <= 0) return;
        _satBox = vb;      // [위성지도] 단추 = 지금 본 범위 그대로면 끄기
        if (w >= (whole.X1 - whole.X0) * 0.7) return;      // 멀리서 봄 — 바탕이면 충분
        // 이미 받은 것 가운데 이 범위를 덮고 배율이 비슷한(폭이 1.8배 이하) 것이 있으면 그대로
        if (_satFine.Any(f => f.Box.X0 <= vb.X0 && f.Box.Y0 <= vb.Y0 && f.Box.X1 >= vb.X1 && f.Box.Y1 >= vb.Y1 && f.Box.X1 - f.Box.X0 <= w * 1.8)) return;
        int epsg = _satEpsg;
        var box = (X0: vb.X0 - w * 0.15, Y0: vb.Y0 - h * 0.15, X1: vb.X1 + w * 0.15, Y1: vb.Y1 + h * 0.15);
        _satBusy = true;
        System.Threading.Tasks.Task.Run(() => HydroGeo.FetchSat(box.X0, box.Y0, box.X1, box.Y1, epsg)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
        {
            _satBusy = false;
            try
            {
                if (_gone || !_satOn || _satEpsg != epsg || _satWhole == null) return;
                if (t.IsFaulted || t.Result.Tiles.Count == 0) { PipeLog.Line("[관망] 위성지도 따라 받기 — " + (t.IsFaulted ? t.Exception?.GetBaseException().Message : t.Result.Note)); return; }
                _satFine.Add((box, t.Result.Tiles));
                while (_satFine.Count > 6) _satFine.RemoveAt(0);
                // 바탕 → 넓은 것 → 좁은 것 차례로 깐다(자세한 것이 위)
                var tiles = new List<SatBase.Tile>(_satWhole);
                foreach (var f in _satFine.OrderByDescending(f => f.Box.X1 - f.Box.X0)) tiles.AddRange(f.Tiles);
                _view.BaseMap = tiles; _view.InvalidateVisual();
                // 받는 사이에 더 확대 · 옮겼으면 한 번 더
                if (_view.VisibleBox() is { } now && !(box.X0 <= now.X0 && box.Y0 <= now.Y0 && box.X1 >= now.X1 && box.Y1 >= now.Y1 && box.X1 - box.X0 <= (now.X1 - now.X0) * 1.8)) SatFollow();
            }
            catch (System.Exception ex) { PipeLog.Line("[관망] 위성지도 따라 받기 — " + ex.Message); }
        })));
    }
    private List<SatBase.Tile>? _satWhole; private int _satWholeEpsg; private (double X0, double Y0, double X1, double Y1) _satWholeBox;
    private (double X0, double Y0, double X1, double Y1) _satBox; private int _satEpsg;
    /// <summary>위성지도를 깐 뒤 뷰를 옮기거나 확대했는가(그러면 [위성지도]는 끄기가 아니라 다시 받기).</summary>
    private bool _satMoved((double X0, double Y0, double X1, double Y1) vb)
    {
        double w = Math.Max(1e-6, _satBox.X1 - _satBox.X0);
        return Math.Abs(vb.X0 - _satBox.X0) > w * 0.05 || Math.Abs(vb.Y0 - _satBox.Y0) > w * 0.05 || Math.Abs((vb.X1 - vb.X0) - w) > w * 0.05;
    }

    /// <summary>
    /// ★[JACK 1208 «ELV 분석기 — 목록에는 ELV 가 비정상적으로 들어갔다고 탐지되는 목록을 띄우고 없으면 그냥 아무 목록도 띄우지 마»]
    /// 이상 = ① 표고 없음 ② 이웃 절점(관으로 이어진 절점) 모두와 같은 쪽으로 5 m 넘게 다르고 그 경사가 모두 30 % 넘음(혼자 솟거나 꺼진 절점).
    /// </summary>
    private void ShowGl()
    {
        var rows = new List<(string[], P2, bool)>();
        var fixes = new Dictionary<int, HydroNode>();      // 줄 번호 → 표고를 넣을 절점(표고 미입력 줄)
        var nbGl = new Dictionary<string, double>();       // 절점 → 이웃 절점(표고 있는 것)의 지반고 평균 — 넣을 값의 처음 값
        int nSurf = 0, nServer = 0, nNone = 0, nAll = 0, nOdd = 0, nGuess = 0, nLoose = 0;
        if (_built != null)
        {
            bool useSurf = _p.GlFrom != "SERVER", useServer = _p.GlFrom != "SURF";
            var field = useServer ? HydroOps.Field(_doc.Database) : new ContourField();
            using var tr = _doc.Database.TransactionManager.StartTransaction();
            var surfs = useSurf ? HydroOps.GlSurfaces(_doc.Database, tr, _p) : new();
            double dep = _p.EffDepth;
            var byId = _built.Net.Nodes.ToDictionary(n => n.Id, n => n);
            var nb = new Dictionary<string, List<(HydroNode N, double L)>>();
            foreach (var q in _built.Net.Pipes)
            {
                if (!byId.TryGetValue(q.From, out var a) || !byId.TryGetValue(q.To, out var b) || ReferenceEquals(a, b)) continue;
                double len = Math.Max(q.Length, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));
                if (!nb.TryGetValue(a.Id, out var la)) nb[a.Id] = la = new(); la.Add((b, len));
                if (!nb.TryGetValue(b.Id, out var lb)) nb[b.Id] = lb = new(); lb.Add((a, len));
            }
            var none = new HashSet<string>();
            foreach (var n in _built.Net.Nodes)
            {
                nAll++;
                var at = new P2(n.X, n.Y);
                string from = "";
                foreach (var sf in surfs) { try { sf.FindElevationAtXY(n.X, n.Y); from = "원지반"; break; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
                if (from.Length == 0) from = "서버";      // 쓸 곳이 해외 DEM 이면 아래 상태 글에서 «해외 DEM»으로 읽는다
                // [검토 1208 ②] «표고 없음» = 관망을 만들 때 실제로 못 읽어 0 으로 들어간 절점(칸은 받았는데 둘레에 등고선이 없는 평지 · 해안도 여기에)
                if (_built.NoElev.Contains(n.Id)) { nNone++; none.Add(n.Id); rows.Add((new[] { n.Id, "표고 미입력", "-", n.Elev.ToString("0.00", CultureInfo.InvariantCulture), "" }, at, true)); fixes[rows.Count - 1] = n; }
                // [JACK 1210] 어림으로 메운 절점도 목록에(값을 고칠 수 있게) — 이웃 평균 / 가장 가까운 등고선
                else if (_built.ElevGuess.Contains(n.Id)) { nGuess++; rows.Add((new[] { n.Id, "어림 — 이웃 절점 평균", (n.Elev + dep).ToString("0.00", CultureInfo.InvariantCulture), n.Elev.ToString("0.00", CultureInfo.InvariantCulture), "" }, at, false)); fixes[rows.Count - 1] = n; nbGl[n.Id] = n.Elev + dep; }
                else if (HydroOps.LooseElev.TryGetValue(((long)Math.Round(n.X * 100), (long)Math.Round(n.Y * 100)), out double far) && !_p.Edits.Nodes.ContainsKey(n.Id))
                { nLoose++; rows.Add((new[] { n.Id, $"어림 — 가장 가까운 등고선({far:0} m)", (n.Elev + dep).ToString("0.00", CultureInfo.InvariantCulture), n.Elev.ToString("0.00", CultureInfo.InvariantCulture), "" }, at, false)); fixes[rows.Count - 1] = n; nbGl[n.Id] = n.Elev + dep; }
                else if (from == "원지반") nSurf++; else nServer++;
            }
            tr.Commit();
            foreach (string id in none)
                if (nb.TryGetValue(id, out var around))
                {
                    var have = around.Where(m => !none.Contains(m.N.Id)).ToList();
                    if (have.Count > 0) nbGl[id] = have.Average(m => m.N.Elev) + dep;
                }
            foreach (var n in _built.Net.Nodes)
            {
                if (none.Contains(n.Id) || !nb.TryGetValue(n.Id, out var list)) continue;
                var ok = list.Where(m => !none.Contains(m.N.Id) && m.L > 0.5).ToList();
                if (ok.Count < 2) continue;      // [검토 1208 ⑩] 막다른 절점(이웃 하나)은 짧고 급한 관 하나로도 걸린다 → 이웃이 둘 이상일 때만
                bool up = ok.All(m => n.Elev - m.N.Elev >= 5 && (n.Elev - m.N.Elev) / m.L >= 0.3), down = ok.All(m => m.N.Elev - n.Elev >= 5 && (m.N.Elev - n.Elev) / m.L >= 0.3);
                if (!up && !down) continue;
                nOdd++;
                double least = ok.Min(m => Math.Abs(n.Elev - m.N.Elev));
                rows.Add((new[] { n.Id, $"이웃 절점 {ok.Count}개 대비 {least:0.0} m 초과 {(up ? "높음" : "낮음")}", (n.Elev + dep).ToString("0.00", CultureInfo.InvariantCulture), n.Elev.ToString("0.00", CultureInfo.InvariantCulture) }, new P2(n.X, n.Y), true));
            }
        }
        bool dem = _p.GlFrom == "DEM";
        string src = dem ? "해외 DEM" : _p.GlFrom == "SERVER" ? "서버" : _p.GlFrom == "SURF" ? "원지반" : "원지반 · 서버";
        Problem("gl", _built == null ? "표고 미입력" : nNone > 0 ? $"표고 미입력 {nNone:N0}개" : null);
        if (_built == null) { _glState.Text = ""; _glState.Foreground = PipeUi.Warn; }
        else
        {
            _glState.Text = $"{src} · 절점 {nAll:N0}개 — " + (dem ? $"해외 DEM {nAll - nNone:N0}" : $"원지반 {nSurf:N0} · 서버 {nServer:N0}") + (nLoose + nGuess > 0 ? $" · 어림 {nLoose + nGuess:N0}(가까운 등고선 {nLoose:N0} · 이웃 평균 {nGuess:N0})" : "") + (nNone > 0 ? $" · 표고 미입력 {nNone:N0}" : "") + (_p.UseCover ? $" · 토피 {_p.Depth:0.##} m 반영" : "");
            _glState.Foreground = nNone > 0 ? PipeUi.Warn : PipeUi.Accent;
        }
        if (rows.Count == 0)
        {
            // 이상이 없으면 목록을 안 띄운다(제목만)
            _rows.Children.Clear(); _pickedRow = null;
            _listTitle.Text = _built == null ? "ELV 분석" :$"ELV 분석 — 이상 해당 없음(절점 {nAll:N0}개)";
            return;
        }
        // ★[JACK 1210 «표고 미입력 — 해결 기능도 · 목록에 쳐 넣을 수 있게»] 표고 미입력 줄 = 지반고 칸 + [적용](처음 값 = 이웃 절점의 지반고 평균 — 있으면)
        double depNow = _p.EffDepth;
        ListRows($"ELV 분석 — {rows.Count:N0}건(표고 미입력 {nNone:N0} · 어림 {nLoose + nGuess:N0} · 단독 돌출 · 함몰 {nOdd:N0})",
            new[] { "절점", "이상 내용", "지반고 m", "절점 표고 m", "지반고 입력" }, new[] { 70.0, 170, 80, 90, 170 }, rows, rows.Count, span: GlSpan,
            tail: k =>
            {
                if (!fixes.TryGetValue(k, out var node)) return null;
                var box = new TextBox { Width = 76, Height = 22, FontSize = 11.5, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0),
                    Text = nbGl.TryGetValue(node.Id, out double guess) ? guess.ToString("0.00", CultureInfo.InvariantCulture) : "", ToolTip = "이 절점의 지반고(m) — 처음 값은 이웃 절점의 지반고 평균(있을 때)" };
                var ok = new Button { Content = "적용", Height = 22, Padding = new Thickness(8, 0, 8, 0), FontSize = 11, ToolTip = "넣은 지반고를 이 절점에(절점 표고 = 지반고 − 관 깊이)" };
                void Put()
                {
                    if (!double.TryParse(box.Text.Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double gl)) { Say("지반고 적용 불가 — 사유: 숫자 아님", true); return; }
                    if (!_p.Edits.Nodes.TryGetValue(node.Id, out var ne)) _p.Edits.Nodes[node.Id] = ne = new HydroEdits.NodeEdit();
                    ne.Elev = gl - depNow; ne.At = HydroEdits.AtText((node.X, node.Y));
                    _built = null; Build(); Go(2);
                    Say($"지반고 적용 완료 · 절점 {node.Id} = {gl:0.00} m(절점 표고 {gl - depNow:0.00})");
                }
                ok.Click += (_, e) => { e.Handled = true; Safe(Put); };
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Safe(Put); } };
                box.PreviewMouseLeftButtonUp += (_, e) => e.Handled = true;      // 칸을 누른 것이 줄 누름(확대)으로 가지 않게
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(box); sp.Children.Add(ok);
                return sp;
            });
    }

    /// <summary>④(홈) 목록 — 부른 사용량 엑셀의 시트 그대로.</summary>
    private void FillUseGrid()
    {
        var (hr, names) = NetImport.Header(_usageRows);
        int nc = Math.Max(names.Length, _usageRows.Count == 0 ? 0 : _usageRows.Max(r => r.Length));
        int data = Math.Max(0, _usageRows.Count - hr - 1);
        _usePopTitle.Text = _usageRows.Count == 0 ? "파일 미입력 — [파일 가져오기]" : $"{_usageFile} — {data:N0}줄";
        string key = _usageFile + "|" + _sheetAt + "|" + _usageRows.Count;
        if (_useShown != key)      // 같은 시트를 다시 띄울 때는 표를 새로 채우지 않는다(필터 · 정렬 유지)
        {
            // 맨 앞 열 = 엑셀의 줄 번호 · 열 이름 = 머리 줄의 글(빈 칸은 엑셀의 열 글자 A · B · …)
            var heads = new List<string> { "행" };
            for (int c = 0; c < nc; c++) heads.Add(c < names.Length && names[c].Length > 0 ? names[c] : ColLetter(c));
            var rows = new List<string[]>(data);
            for (int k = hr + 1; k < _usageRows.Count; k++)
            {
                var r = _usageRows[k]; var cells = new string[nc + 1];
                cells[0] = (k + 1).ToString(CultureInfo.InvariantCulture);
                for (int c = 0; c < nc; c++) cells[c + 1] = c < r.Length ? r[c] : "";
                rows.Add(cells);
            }
            _useGrid.Load(heads, 1, rows);
            _useShown = key;
        }
        _sheetTabs.Children.Clear();
        for (int i = 0; i < _sheets.Count; i++)
        {
            int at = i;
            var bt = new Button { Content = _sheets[i].Name.Length > 0 ? _sheets[i].Name : "Sheet" + (i + 1), Height = 24, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 4, 0), FontSize = 11.5 };
            if (i == _sheetAt) PipeUi.Primary(bt);
            bt.Click += (_, _) => Safe(() => { if (at == _sheetAt) return; _sheetAt = at; _usageRows = _sheets[at].Rows; UsageCols(); FillUseGrid(); });
            _sheetTabs.Children.Add(bt);
        }
    }

    /// <summary>④ 목록 — 조인 결과만: 사용량이 붙은 계량기(수용가번호 · 묶음 · 수요 ㎥/d) · 제목 = 조인 · 실패 · 합. 아직 조인 전이면 계량기 목록.</summary>
    private void ShowJoined()
    {
        var joined = _p.Meters.Where(m => m.Layer != DemLayer && !m.NoUsage).ToList();
        if (_joinFound < 0 && joined.Count == 0) { ShowMeters(); return; }
        // ★[JACK 1211 «닫기 눌러서 나오면 사용량 목록에 실패한 목록만 · 실패 사유(간략히) · 목록 이름 = 오류목록 · 칸 = 수용가번호 · 위치 · 실패사유 ·
        //   위치 칸에는 «보기» — 누르면 네이버지도에서 그 위치 검색»]
        var failed = _p.Meters.Where(m => m.Layer != DemLayer && (m.NoUsage || m.Key.Length == 0)).OrderBy(m => m.Key, StringComparer.Ordinal).ToList();
        string Why(RawMeter m) => m.Key.Length == 0 ? "수용가번호 없음" : m.UseFail ?? "부과량리스트에 자료 없음";
        var rows = failed.Select(m => (new[] { m.Key.Length > 0 ? m.Key : "(없음)", "보기", Why(m) }, m.At, false)).ToList();
        string head = $"오류목록 — 실패 {failed.Count:N0}건 · 조인 {joined.Count:N0}건";
        ListRows($"{head} · 수요 합 {joined.Sum(m => m.Demand) * Cmd:N1} ㎥/d", new[] { "수용가번호", "위치", "실패사유" }, new[] { 150.0, 60, 230 }, rows, rows.Count,
            cell: (r, c) => c == 1 && r >= 0 && r < failed.Count ? () => NaverMap(failed[r].At) : null, cellTip: "누르면 네이버지도에서 이 위치를 엶");
    }

    /// <summary>네이버지도에서 그 자리(위도, 경도로 검색)를 연다 — 기본 브라우저.</summary>
    private void NaverMap(P2 at)
    {
        int epsg = HydroOps.EpsgFor(_doc.Database, _p, out _);
        if (HydroDem.ToLonLat(at, epsg) is not { } ll) { Say("지도 열기 불가 — 사유: 좌표계 미지원", true); return; }
        string url = "https://map.naver.com/p/search/" + ll.Lat.ToString("0.000000", CultureInfo.InvariantCulture) + "," + ll.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.Exception ex) { Say("지도 열기 실패 — 사유: " + ex.Message, true); }
    }

    /// <summary>④ 아래 칸의 수요점 목록(번호 · 수요량 — 칸에서 바로 고침).</summary>
    private void FillDem()
    {
        var d = DemPoints().ToList();
        _demTitle.Text = DemTitle();
        _dem.Load(new[] { "번호", "수요량 ㎥/d" }, 1, d.Select(m => new[] { m.Key, (m.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture) }));
    }

    /// <summary>★[JACK 1210] 독립 관로 덩어리 줄의 [삭제] — 그 덩어리의 관을 모두 지운다(되돌리기 됨 · 신설 노선의 관은 안 지움).</summary>
    private Button GroupDelete(List<NetIssue> mem)
    {
        var del = new Button { Content = "삭제", Height = 22, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(4, 0, 0, 0), FontSize = 11, ToolTip = $"이 덩어리의 관 {mem.Count:N0}개를 지움([마지막 작업 되돌리기]로 되살림)" };
        del.Click += (_, e) =>
        {
            e.Handled = true;
            Safe(() =>
            {
                var uids = new HashSet<string>(mem.Where(m => m.Pipe >= 0 && m.Pipe < _raw.Pipes.Count && _raw.Pipes[m.Pipe].Source != HydroProject.RouteSource).Select(m => _raw.Pipes[m.Pipe].Uid).Where(u => u.Length > 0));
                if (uids.Count == 0) { Say("삭제 불가 — 사유: 삭제 대상 해당 없음(신설 노선의 관)", true); return; }
                _undo = _p.Pipes.Select(CloneP).ToList();
                int n = _p.Pipes.RemoveAll(q => uids.Contains(q.Uid));
                Rebuild(); Check(); ShowIssues();
                Say($"독립 관로 삭제 완료 · 관 {n:N0}개");
            });
        };
        return del;
    }

    /// <summary>엑셀의 열 글자(0 → A · 25 → Z · 26 → AA).</summary>
    private static string ColLetter(int c) { string s = ""; for (c++; c > 0; c = (c - 1) / 26) s = (char)('A' + (c - 1) % 26) + s; return s; }

    private IEnumerable<RawMeter> DemPoints() => _p.Meters.Where(m => m.Layer == DemLayer).OrderBy(m => NetImport.Number(m.Key));
    private string DemTitle() { var d = DemPoints().ToList(); return $"수요점 — {d.Count:N0}개 · 수요 합 {d.Sum(m => m.Demand) * Cmd:N1} ㎥/d"; }

    /// <summary>④(관로설계) 목록 — 수요점 번호 · 수요량(칸에서 바로 고침).</summary>
    private void ShowDemandGrid() => FillDem();

    /// <summary>수요점 생성 — 자리를 찍을 때마다 번호가 든 마커를 모형에 그린다.</summary>
    private void PickDemandMarks()
    {
        int next = (int)DemPoints().Select(m => NetImport.Number(m.Key)).DefaultIfEmpty(0).Max() + 1, n = 0, cut = 0, far = 0;
        // ★[JACK 1210 «수요점 생성 눌러서 찍을 때마다 목록에 업데이트»] 띄운 창이면 숨기지 않고 도면에 초점만 준다(찍는 동안 아래 목록이 보이게) · 막는 창(EPANET 모드)은 전처럼
        //   [JACK 1210 스샷 «실행 불가 — 도면 명령 실행 중» · 수요점 수동추가가 안 됨] 원인: 창을 띄워 둔 채 찍게 했더니 큰 창이 도면을 가려 찍을 수 없고,
        //   찍기를 기다리는 동안 다른 단추가 모두 «도면 명령 실행 중»으로 막혔다 → 창은 전처럼 숨기고, 작은 목록 창을 따로 띄워 찍을 때마다 거기에 보인다
        Window? mini = null; ListBox? miniList = null;
        if (!_modal && !PipeLog.Headless)
        {
            try
            {
                miniList = new ListBox { Background = PipeUi.Field, Foreground = PipeUi.Ink, BorderThickness = new Thickness(0), FontSize = 12, Height = 220 };
                foreach (var m0 in DemPoints()) miniList.Items.Add($"{m0.Key}번");
                var mb = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
                mb.Children.Add(new TextBlock { Text = "수요점 수동추가 — 도면에서 자리를 찍음 · Enter = 끝", Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
                mb.Children.Add(miniList);
                var wa = SystemParameters.WorkArea;
                mini = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Focusable = false,
                    Width = 300, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, Left = wa.Right - 320, Top = wa.Top + 120,
                    Content = new Border { Child = mb, Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) },
                };
                mini.Show();
            }
            catch (System.Exception ex) { PipeLog.Line("[관망] 수요점 목록 창 — " + ex.Message); mini = null; miniList = null; }
        }
        try
        {
        using (Leave())
        using (new Reveal(_doc))
            while (true)
            {
                var r = _doc.Editor.GetPoint(new PromptPointOptions($"\n수요점 {next}번 자리 <Enter = 끝>: ") { AllowNone = true });
                if (r.Status != PromptStatus.OK) break;
                var w = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
                // ★[JACK 1204 «수요점 생성 시 해당 관로는 해당 지점에 노드가 생길 수 있도록 끊어 줘»] 가까운 관 위로 붙이고 그 자리에서 관을 나눈다
                var at = new P2(w.X, w.Y);
                try
                {
                    double snap = Math.Max(1, Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), CultureInfo.InvariantCulture) * 0.05);
                    var stored = _p.ToRaw();
                    var (idx, q, _) = NetRepair.Nearest(stored, at, snap);
                    if (idx >= 0) { at = q; if (NetRepair.SplitAt(stored, idx, q, _p.Options.Tol)) { _p.TakePipes(stored); cut++; } }
                    else far++;
                }
                catch (System.Exception ex) { PipeLog.Line("[관망] 수요점 자리에서 관 끊기 — " + ex.Message); }
                _p.Meters.Add(new RawMeter { At = at, Key = next.ToString(CultureInfo.InvariantCulture), Layer = DemLayer, Demand = 0 });
                next++; n++;
                DrawDemandMarks();
                if (miniList != null) try { miniList.Items.Add($"{next - 1}번  ({at.X:0.0}, {at.Y:0.0})"); miniList.ScrollIntoView(miniList.Items[^1]); Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
        }
        finally { try { mini?.Close(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
        if (n > 0) { Rebuild(); Go(3); Say($"수요점 생성 완료 · {n}개 · 관로 분할 {cut}개소" + (far > 0 ? $" · 관로 이격 {far}개(위치 유지)" : "") + " → 수요량 입력 필요", far > 0); }
    }

    private void DeleteDemand()
    {
        var m = _p.Meters.FirstOrDefault(q => q.Layer == DemLayer && q.Key == _demPick);
        if (m == null) { Say("수요점 삭제 불가 — 사유: 수요점 미선택", true); return; }
        _p.Meters.Remove(m); _demPick = "";
        DrawDemandMarks(); Rebuild(); Go(3);
        Say($"수요점 삭제 완료 · {m.Key}번");
    }

    /// <summary>모형의 수요점 마커(동그라미 + 안에 번호)를 지금 자료대로 다시 그린다 — 레이어 «DH-수요점».</summary>
    private void DrawDemandMarks(bool eraseOnly = false)
    {
        try
        {
            var db = _doc.Database;
            using var lk = _doc.LockDocument();
            using var tr = db.TransactionManager.StartTransaction();
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            ObjectId layerId;
            if (lt.Has(DemDwgLayer)) layerId = lt[DemDwgLayer];
            else
            {
                lt.UpgradeOpen();
                var lr = new LayerTableRecord { Name = DemDwgLayer, Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, 4) };
                layerId = lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true);
            }
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            var old = new List<ObjectId>();
            foreach (ObjectId id in ms)
                if (id.ObjectClass.DxfName is "CIRCLE" or "TEXT" && tr.GetObject(id, OpenMode.ForRead) is Entity e && e.LayerId == layerId) old.Add(id);
            foreach (ObjectId id in old) tr.GetObject(id, OpenMode.ForWrite).Erase();
            if (eraseOnly) { tr.Commit(); try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } return; }
            // 마커 크기: 관망 범위의 1/150(1 ~ 15 m)
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var q in _p.Pipes) foreach (var pt in q.Pts) { x0 = Math.Min(x0, pt.X); y0 = Math.Min(y0, pt.Y); x1 = Math.Max(x1, pt.X); y1 = Math.Max(y1, pt.Y); }
            double rad = x1 > x0 ? Math.Clamp(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) / 150, 1, 15) : 3;
            foreach (var m in DemPoints())
            {
                var c = new Autodesk.AutoCAD.Geometry.Point3d(m.At.X, m.At.Y, 0);
                var circle = new Circle(c, Autodesk.AutoCAD.Geometry.Vector3d.ZAxis, rad) { LayerId = layerId };
                ms.AppendEntity(circle); tr.AddNewlyCreatedDBObject(circle, true);
                var text = new DBText { TextString = m.Key, Height = rad * (m.Key.Length >= 3 ? 0.7 : 1.0), LayerId = layerId, Position = c, HorizontalMode = TextHorizontalMode.TextCenter, VerticalMode = TextVerticalMode.TextVerticalMid, AlignmentPoint = c };
                ms.AppendEntity(text); tr.AddNewlyCreatedDBObject(text, true);
                try { text.AdjustAlignment(db); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            tr.Commit();
            try { _doc.Editor.UpdateScreen(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 수요점 마커 — " + ex.Message); }
    }

    // ───────────────────────────────────────────────────────── ⑤ 안별 검토
    /// <summary>
    /// 안별 검토를 EPANET 설정으로 옮긴다 — 켜짐: 시간 패턴 «CASE»(안마다의 첨두부하율) · 기본 패턴 = CASE · 모의 시간 = (안 수 − 1)시간 · 1시간 간격 · 수요 배수 1.
    /// 꺼짐: 그 패턴과 기본 패턴 지정을 거두고 정상 상태(모의 시간 0) — 수요 배수는 «첨두부하율» 칸의 값.
    /// </summary>
    private void ApplyCases()
    {
        var ex = _p.Hydro.Extra;
        var pat = _p.Patterns.FirstOrDefault(q => q.Id == HydroProject.CasePattern);
        if (_p.CaseOn && _p.Cases.Count > 0)
        {
            if (pat == null) { pat = new HydroPattern { Id = HydroProject.CasePattern }; _p.Patterns.Add(pat); }
            pat.Description = "안별 검토 — 안마다의 첨두부하율";
            pat.Mult = _p.Cases.ToList();
            ex["Default Pattern"] = HydroProject.CasePattern;
            ex["T:Duration"] = (_p.Cases.Count - 1).ToString(CultureInfo.InvariantCulture) + ":00";
            ex["T:HydStep"] = "1:00"; ex["T:PatStep"] = "1:00"; ex["T:RptStep"] = "1:00"; ex["T:PatStart"] = "0:00"; ex["T:RptStart"] = "0:00";
            _p.Hydro.DemandMultiplier = 1;
        }
        else if (pat != null || _p.Hydro.Ex("Default Pattern") == HydroProject.CasePattern)
        {
            if (pat != null) _p.Patterns.Remove(pat);
            if (_p.Hydro.Ex("Default Pattern") == HydroProject.CasePattern) ex.Remove("Default Pattern");
            ex["T:Duration"] = "0:00";
        }
    }

    /// <summary>⑤ 의 목록 칸 — 안별 검토: 체크 + 안마다 첨두부하율 + [+].</summary>
    private void ShowCases()
    {
        _rows.Children.Clear();
        _listTitle.Text = "안별 검토";
        _caseOn.IsChecked = _p.CaseOn;
        _caseOn.Click -= CaseToggle; _caseOn.Click += CaseToggle;
        _caseOn.Margin = new Thickness(2, 2, 0, 8);
        _rows.Children.Add(_caseOn);
        _mult.IsEnabled = !_p.CaseOn;
        if (!_p.CaseOn) return;
        if (_p.Cases.Count == 0) _p.Cases.Add(1);
        for (int i = 0; i < _p.Cases.Count; i++)
        {
            int k = i;
            var box = Box(_p.Cases[k].ToString("0.###", CultureInfo.InvariantCulture), "첨두부하율 — 이 안의 시간에 모든 절점의 수요에 곱함");
            void Take() { double v = Math.Max(0, Num(box, 1)); if (k < _p.Cases.Count && Math.Abs(_p.Cases[k] - v) > 1e-12) { _p.Cases[k] = v; ApplyCases(); _built = null; } }
            box.LostFocus += (_, _) => Take();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Take(); };
            var del = new Button { Content = "✕", Width = 26, Height = 24, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 6), ToolTip = "이 안 지우기", IsEnabled = _p.Cases.Count > 1 };
            del.Click += (_, _) => Safe(() => { _p.Cases.RemoveAt(k); ApplyCases(); _built = null; ShowCases(); });
            var name = PipeUi.Lab($"{k + 1}안"); name.Width = 44; name.Foreground = PipeUi.Ink; name.FontWeight = FontWeights.SemiBold;
            _rows.Children.Add(Row(name, PipeUi.Lab("첨두부하율"), box, PipeUi.Lab($"({k}시)"), del));
        }
        var add = B("+", "안 하나 더하기", () => { _p.Cases.Add(_p.Cases.Count > 0 ? _p.Cases[^1] : 1); ApplyCases(); _built = null; ShowCases(); });
        add.Width = 40; add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(0, 2, 0, 8);
        _rows.Children.Add(add);
        _rows.Children.Add(PipeUi.Note($"모의 시간 {Math.Max(0, _p.Cases.Count - 1)}시간"));
    }

    private void CaseToggle(object sender, RoutedEventArgs e) => Safe(() => { _p.CaseOn = _caseOn.IsChecked == true; ApplyCases(); _built = null; ShowCases(); }, later: true);

    private void ShowLayerTable()
    {
        var rows = new List<(string[], P2, bool)>();
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var p = _raw.Pipes[i];
            if (_pickLayer.Length > 0 && p.Layer != _pickLayer) continue;
            rows.Add((new[] { (i + 1).ToString(CultureInfo.InvariantCulture), p.Layer.Length > 0 ? p.Layer : p.Existing ? "-" : "신설", p.DiaMm >= 1 ? "D" + p.DiaMm.ToString("0", CultureInfo.InvariantCulture) : "미입력", p.Length.ToString("0.0", CultureInfo.InvariantCulture), p.Source }, MidOf(i), p.DiaMm < 1));
        }
        var lay = _p.Layers.FirstOrDefault(q => q.Name == _pickLayer);
        string from = lay == null || lay.Kind == "도면" ? "" : lay.DiaField.Length > 0 ? $" · 관경 «{lay.DiaField}»" : "";
        Problem("diacol", lay != null && lay.Kind != "도면" && lay.DiaField.Length == 0 ? "관경 칸 미지정" : null);
        ListRows((_pickLayer.Length > 0 ? $"«{_pickLayer}» " : "") + $"관로 {rows.Count:N0}개" + from, new[] { "번호", "묶음", "관경", "길이 m", "원본" }, new[] { 54.0, 130, 60, 70, 110 }, rows.OrderByDescending(r => r.Item3), rows.Count);
    }

    // ★[JACK 1210 «보정 누르면 목록에서 사라져 진짜 보정됐는지 확인이 안 돼 — 보정 단추만 초록으로 바꾸고 그대로 둬 · 그 줄을 누르면 보정된 지금 상태로 · 미리보기는 비활성 · 모형도 그 자리로 줌»]
    //   줄마다 [보정]한 것을 따로 쥐고 목록에 남긴다([검색]을 다시 누르거나 되돌리면 비움 — 자동 보정 전체는 전처럼)
    private readonly List<NetIssue> _doneIssues = new();
    private static (P2 C, double R) DoneFit(NetIssue iss)
    {
        var m = System.Text.RegularExpressions.Regex.Match(iss.Text, @"([0-9]+(?:\.[0-9]+)?) m");
        double d = m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.4;
        return (iss.At, Math.Clamp(d * 6, 0.15, 6));
    }

    private void ShowIssues()
    {
        var sorted = _issues.OrderBy(i => i.Kind).ThenBy(i => i.Fixable ? 0 : 1).ToList();
        var doneSet = new HashSet<NetIssue>(_doneIssues, ReferenceEqualityComparer.Instance);      // 종류 안에서는 고칠 수 있는 것 먼저(«곁을 지남 — 확인»은 뒤로)
        // ★[JACK 1208 «독립 관로는 관 객체별이 아니라 그 독립 관로 그룹으로 뜨고 · 목록에서 펼쳐서 볼 수 있게 · 안 펼치고 누르면 그 안의 관이 다 깜박이고 뷰에서는 다 선택된 것으로»]
        //   줄 = 보통 오류 한 건 · 독립 관로 덩어리 한 줄(Members) · 펼친 덩어리의 관 한 줄(Child)
        var rowsOf = new List<(NetIssue Iss, List<NetIssue>? Members, bool Child)>();
        var seen = new HashSet<int>();
        foreach (var i in sorted.Concat(_doneIssues).OrderBy(i => i.Kind).ThenBy(i => doneSet.Contains(i) ? 0 : 1))
        {
            if (doneSet.Contains(i)) { rowsOf.Add((i, null, false)); continue; }
            if (i.Kind != NetCheck.Isolated || i.Group < 0) { if (_skipIssues.Count == 0 || !_skipIssues.Contains(SkipKey(i, null))) rowsOf.Add((i, null, false)); continue; }
            if (!seen.Add(i.Group)) continue;
            var mem = sorted.Where(q => q.Kind == NetCheck.Isolated && q.Group == i.Group).OrderBy(q => q.Pipe).ToList();
            if (_skipIssues.Count > 0 && _skipIssues.Contains(SkipKey(i, mem))) continue;
            rowsOf.Add((i, mem, false));
            if (_openGroups.Contains(GroupKey(mem))) foreach (var m in mem) rowsOf.Add((m, null, true));
        }
        var list = rowsOf.Select(r => r.Iss).ToList();
        int tops = rowsOf.Count(r => !r.Child);
        List<P2>? PtsOf(int idx) => idx >= 0 && idx < _raw.Pipes.Count && _raw.Pipes[idx].Pts.Count >= 2 ? _raw.Pipes[idx].Pts : null;
        // ★[JACK 1203 «목록에서 눌렀을 때 뷰에서 확대가 아주 많이 · 보정하기 · 보정 미리보기 버튼을 목록에 각각 — 미리보기에 놓으면 뷰 창에서 어떻게 보정되는지»]
        // ★[JACK 1208 «설명엔 오류 사유만 · 목록에 대상 관 · 원인 관 두 개를 같이 띄우고 해당 셀을 누르면 해당 객체로 — 그때도 그 객체가 깜박이고 오류 위치 지점이 깜박»]
        //   대상 관 = 고쳐질 관(겹쳐 지워질 관 · 나뉠 관 · 끝이 벌어진 관) · 원인 관 = 그 오류를 함께 만든 관(겹친 짝 · 끝이 닿은 관 · 끝이 붙을 관)
        string No(int idx) => idx >= 0 ? (idx + 1).ToString(CultureInfo.InvariantCulture) : "-";
        int topNo = 0;
        string[] Cells((NetIssue Iss, List<NetIssue>? Members, bool Child) r)
        {
            var i = r.Iss;
            string layer = i.Pipe >= 0 && i.Pipe < _raw.Pipes.Count ? _raw.Pipes[i.Pipe].Layer : "";
            if (r.Child) return new[] { "", "   └ 관로", No(i.Pipe), "-", layer, PtsOf(i.Pipe) != null ? $"길이 {_raw.Pipes[i.Pipe].Length:0.0} m" : "", "" };
            string no = (++topNo).ToString(CultureInfo.InvariantCulture);
            if (doneSet.Contains(i)) return new[] { no, NameOf(i), "-", "-", "", i.Text, "" };      // 보정한 줄 — 관 번호는 보정으로 바뀌어 비움
            if (r.Members is { } mem)
                // ★[JACK 1210 «독립 관로는 누를 때마다 펼쳐지는데 — 앞의 작은 화살표를 따로 눌러야 펼쳐지게»] 화살표는 맨 앞 칸(번호 앞)에 따로 · 종류 글은 그냥 글(줄 누름 = 그 덩어리 고르기)
                return new[] { (_openGroups.Contains(GroupKey(mem)) ? "▾ " : "▸ ") + no, NameOf(i.Kind), $"관로 {mem.Count:N0}개", "-", layer,
                    $"독립 관로 — 관로 {mem.Count:N0}개 · {mem.Sum(m => PtsOf(m.Pipe) != null ? _raw.Pipes[m.Pipe].Length : 0):0.0} m" + (i.LinkD >= 0 ? $" · 끊긴 자리 {i.LinkD:0.00} m" : $" · {NetRepair.LinkReach:0} m 안에 다른 관 없음") + (i.Text.Contains("엇갈림") ? " · 타 관로와 엇갈림" : ""),
                    "" };
            return new[] { no, NameOf(i), No(i.Pipe), No(i.Other), layer, i.Text, OneByOne(i) ? "" : i.Fixable ? "자동" : "확인" };
        }
        // ★[JACK 1210 «설명이 길어서 단추가 안 보여 — 설명 없애고 [설명] 단추(말풍선) · 단추는 미리보기 · 보정 · 목록제외로 통일 · 독립 관로의 삭제 → 목록제외 · 끊긴 자리 → 미리보기(«끊긴 자리 추정» 말구름) · 잇기 → 보정»]
        //   칸 = No. · 종류 · 대상 관 · 원인 관 · 묶음 · 단추(미리보기 · 보정 · 목록제외 · 설명). 설명 글은 [설명]을 누르면 그 단추 밑에 말풍선으로
        var cellRows = rowsOf.Select(r => Cells(r)).ToList();      // (Cells 가 번호를 매기므로 한 번만 부른다)
        var descs = cellRows.Select(cs => cs.Length > 5 ? cs[5] : "").ToList();
        ListRows($"검증 목록 — {tops:N0}건", new[] { "No.", "종류", "대상 관", "원인 관", "묶음", "보정" }, new[] { 52.0, 80, 60, 60, 66, 262 },
            rowsOf.Select((r, k) => (cellRows[k].Take(5).Append("").ToArray(), r.Iss.At, !r.Iss.Fixable && !doneSet.Contains(r.Iss))).ToList(), rowsOf.Count,
            span: IssueSpan,
            cell: (k, c) =>
            {
                if (k < 0 || k >= rowsOf.Count) return null;
                var r = rowsOf[k];
                if (doneSet.Contains(r.Iss)) return null;
                if (r.Members is { } mem) return c == 0 ? () => { string key = GroupKey(mem); if (!_openGroups.Remove(key)) _openGroups.Add(key); double off = _rowsScroll?.VerticalOffset ?? 0; var sw = System.Diagnostics.Stopwatch.StartNew(); ShowIssues(); _rowsScroll?.ScrollToVerticalOffset(off); PipeLog.Line($"[관망] 독립 관로 묶음 펼치기 · 접기 — 관 {mem.Count:N0}개 · 목록 다시 그리기 {sw.ElapsedMilliseconds} ms"); } : null;      // ▸ ▾(맨 앞 칸) = 펼치기 · 접기
                if (c is not (2 or 3)) return null;
                int idx = c == 2 ? list[k].Pipe : list[k].Other;
                var at = list[k].At;
                bool cause = c == 3; return idx >= 0 && idx < _raw.Pipes.Count ? () => GoPipe(idx, at, cause) : null;
            },
            click: k => k >= 0 && k < rowsOf.Count && rowsOf[k].Members is { } mem ? () => GoGroup(mem.Select(m => PtsOf(m.Pipe)).Where(q => q != null).Select(q => q!).ToList()) : null,
            pipe: k => k >= 0 && k < list.Count && !doneSet.Contains(list[k]) && list[k].Pipe >= 0 && list[k].Pipe < _raw.Pipes.Count ? _raw.Pipes[list[k].Pipe].Pts : null,
            fit: k => k >= 0 && k < list.Count ? (doneSet.Contains(list[k]) ? DoneFit(list[k]) : IssueFit(list[k])) : null,
            tail: k =>
            {
                if (k < 0 || k >= list.Count || rowsOf[k].Child) return null;
                var iss = list[k];
                var mem = rowsOf[k].Members;
                bool done = doneSet.Contains(iss);
                Button Mk(string t, string tip, bool on = true) => new Button { Content = t, Height = 22, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(4, 0, 0, 0), FontSize = 11, ToolTip = tip, IsEnabled = on, Opacity = on ? 1 : 0.45 };
                // ── 미리보기
                Button pre;
                if (done) pre = Mk("미리보기", "보정 완료", false);
                else if (mem != null)
                {
                    bool has = iss.LinkD >= 0;
                    pre = Mk("미리보기", has ? $"가장 가까운 다른 관({iss.LinkD:0.00} m)으로 확대" : $"{NetRepair.LinkReach:0} m 안에 다른 관 없음", has);
                    if (has)
                    {
                        // [JACK 1210 스샷 «끊긴 자리 추정이라는데 저 부분은 전혀 안 끊어졌어»] 1 m 넘게 떨어진 곳은 «끊긴 자리»라 하지 않는다(가장 가까운 다른 관일 뿐) · 거리를 함께 적는다
                        string linkSay = iss.LinkD <= NetRepair.LinkNear(_p.Options) ? (iss.LinkD < 0.005 ? "닿았지만 안 나뉨" : $"끊긴 자리 추정 · {iss.LinkD:0.00} m") : $"가장 가까운 다른 관 · {iss.LinkD:0.0} m";
                        void Show() { _view.FocusAt(new P2((iss.LinkFrom.X + iss.LinkTo.X) / 2, (iss.LinkFrom.Y + iss.LinkTo.Y) / 2), Math.Clamp(iss.LinkD * 6, 0.15, IssueSpan)); _view.Bubble = (iss.LinkFrom, linkSay); _view.InvalidateVisual(); }
                        pre.Click += (_, e) => { e.Handled = true; Safe(() => { Show(); if (iss.LinkOwn >= 0 && iss.LinkOwn < _raw.Pipes.Count) { GoPipe(iss.LinkOwn, iss.LinkFrom); _view.Bubble = (iss.LinkFrom, linkSay); _view.InvalidateVisual(); } PipeLog.Line($"[관망] 독립 관로 미리보기 — {linkSay} · 내 관 {iss.LinkOwn + 1} · 상대 관 {iss.LinkPipe + 1} · 덩어리 {iss.Group}"); }); };
                    }
                }
                else if (OneByOne(iss))
                {
                    pre = Mk("미리보기", "누르면 뷰에 고치는 모습이 움직이는 그림으로 — 끝이 붙을 자리로 움직이고 · 나누는 자리에 흰 점 · 지워질 관은 분홍으로 사라짐");
                    // ★[JACK 1211 «미리보기에 마우스가 올라가면 나오는데 눌러야만 나오게»] 올리면 → 누르면 · 다른 줄을 누르거나 다시 검색 · 보정하면 걷힌다(다시 누르면 다시 재생)
                    pre.Click += (_, e) => { e.Handled = true; Safe(() =>
                    {
                        _preview = DiffNear(iss); Picture();
                        DumpIssue(iss, _preview, "미리보기");
                        // 볼 폭 = 그 오류의 크기(넘어간 · 모자란 거리 / 옮기는 거리 / 짧은 관 길이)의 5배 — 끝이 안 움직이는 «넘어감(자름)»도 그 거리로
                        double size = _preview.Shifts.Count == 0 ? 0 : _preview.Shifts.Max(sh => RawPipe.DistPublic(sh.From, sh.To));
                        if (iss.Kind == NetCheck.Gap)
                        {
                            var gm = System.Text.RegularExpressions.Regex.Match(iss.Text, @"([0-9]+(?:\.[0-9]+)?) m");
                            if (gm.Success && double.TryParse(gm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double gd)) size = Math.Max(size, gd);
                        }
                        else if (iss.Kind == NetCheck.ShortPipe && iss.Pipe >= 0 && iss.Pipe < _raw.Pipes.Count) size = Math.Max(size, _raw.Pipes[iss.Pipe].Length);
                        else if (iss.Kind == NetCheck.Unsplit) { double stub = StubOf(iss); if (stub < 2) size = Math.Max(size, stub); }      // 분할오류 = 생길 짧은 토막이 보이게
                        _view.FocusAt(iss.At, size > 0 ? Math.Clamp(size * 5, 0.03, IssueSpan) : iss.Kind == NetCheck.Unsplit ? 1.0 : IssueSpan);
                        _view.Play();
                    }); };
                }
                else pre = Mk("미리보기", "저절로 고칠 수 없는 것 — 확인만", false);
                // ── 보정
                Button fix;
                if (done)
                {
                    fix = Mk("✓ 보정", "보정 완료");
                    fix.IsHitTestVisible = false; fix.Focusable = false; fix.Foreground = MarkOn;
                    var fx = fix;
                    fx.Loaded += (_, _) => { try { if (fx.Template?.FindName("bd", fx) is Border bd) { bd.Background = MarkOnBack; bd.BorderBrush = MarkOn; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
                }
                else if (mem != null)
                {
                    bool can = iss.LinkD >= 0 && iss.LinkD <= NetRepair.LinkNear(_p.Options);
                    fix = Mk("보정", can ? "끊긴 끝을 그 관에 붙이고 그 자리에서 관을 나눔" : "끊긴 자리가 멀거나 없음 — 확인만", can);
                    if (can) fix.Click += (_, e) => { e.Handled = true; Safe(() => FixOne(iss with { How = "LINK" })); };
                }
                else if (OneByOne(iss))
                {
                    fix = Mk("보정", "이 줄만 고침");
                    fix.Click += (_, e) => { e.Handled = true; Safe(() => FixOne(iss)); };
                }
                else fix = Mk("보정", "저절로 고칠 수 없는 것 — 확인만", false);
                // ── 목록제외(자료는 그대로 — 목록에서만 뺌 · [검색]을 다시 누르면 다시 나옴)
                var skip = Mk("목록제외", "이 줄을 목록에서만 뺌(관 자료는 그대로) — [검색]을 다시 누르면 다시 나옴");
                skip.Click += (_, e) => { e.Handled = true; Safe(() => { if (done) _doneIssues.RemoveAll(d => ReferenceEquals(d, iss)); else _skipIssues.Add(SkipKey(iss, mem)); ShowIssues(); }); };
                // ── 설명(말풍선)
                string text = k < descs.Count ? descs[k] : "";
                var why = Mk("설명", "이 줄의 설명 보기", text.Length > 0);
                why.Click += (_, e) =>
                {
                    e.Handled = true;
                    var tip = new System.Windows.Controls.Primitives.Popup
                    {
                        PlacementTarget = why, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, HorizontalOffset = -160,
                        Child = new Border { Background = PipeUi.Card, BorderBrush = PipeUi.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 10, 8), Margin = new Thickness(0, 4, 0, 0), MaxWidth = 380,
                            Child = new TextBlock { Text = text, Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap } },
                    };
                    tip.IsOpen = true;
                };
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(pre); sp.Children.Add(fix); sp.Children.Add(skip); sp.Children.Add(why);
                return sp;
            });
    }

    private readonly HashSet<string> _skipIssues = new();      // [목록제외]한 줄(자리 · 종류로 기억 — [검색]을 다시 누르면 비움)
    private static string SkipKey(NetIssue iss, List<NetIssue>? mem)
    {
        var at = mem is { Count: > 0 } ? mem.OrderBy(m => m.At.X).ThenBy(m => m.At.Y).First().At : iss.At;
        return (mem != null ? "G" + mem.Count : "") + iss.Kind + "|" + at.X.ToString("0.00", CultureInfo.InvariantCulture) + "|" + at.Y.ToString("0.00", CultureInfo.InvariantCulture) + "|" + iss.How;
    }

    /// <summary>
    /// ★[JACK 1208 «미세한 게 나오면 그 크기에 맞춰서 줌» · 녹화로 본 프로그램: 줄을 누르면 그 객체 크기에 맞춰 확대(길이 0.01 m 관도 화면 가득)]
    /// 검증 줄을 눌렀을 때 볼 자리 · 반경(m): 벌어진 끝 = 그 틈의 6배 · 길이 0 = 그 관 길이의 6배 · 안 나뉨 = 2 m · 그 밖(겹침 · 독립 관로 · 관경 없음 …) = 그 관이 다 들어오게.
    /// 가장 가까이 = 0.15 m(그보다 가까우면 선 하나만 보여 어디인지 모른다).
    /// </summary>
    /// <summary>분할오류에서 닿은 자리 ~ 나뉠 관의 가까운 끝(나누면 생기는 짧은 토막의 길이 · m) — 못 재면 큰 값.</summary>
    private double StubOf(NetIssue iss)
    {
        if (iss.Pipe < 0 || iss.Pipe >= _raw.Pipes.Count || _raw.Pipes[iss.Pipe].Pts.Count < 2) return 1e9;
        var pts = _raw.Pipes[iss.Pipe].Pts;
        double d = Math.Min(RawPipe.DistPublic(iss.At, pts[0]), RawPipe.DistPublic(iss.At, pts[^1]));
        // 원인 관(끝이 닿은 관)의 끝이 닿은 자리에서 조금 떨어져 있으면 그 거리도(둘 가운데 0 이 아닌 작은 것)
        if (iss.Other >= 0 && iss.Other < _raw.Pipes.Count && _raw.Pipes[iss.Other].Pts.Count >= 2)
        {
            var op = _raw.Pipes[iss.Other].Pts;
            double e = Math.Min(RawPipe.DistPublic(iss.At, op[0]), RawPipe.DistPublic(iss.At, op[^1]));
            if (e > 1e-4 && e < d) d = e;
        }
        return d < 1e-4 ? 1e9 : d;
    }

    private (P2 C, double R)? IssueFit(NetIssue iss)
    {
        var p = iss.Pipe >= 0 && iss.Pipe < _raw.Pipes.Count ? _raw.Pipes[iss.Pipe] : null;
        switch (iss.Kind)
        {
            case NetCheck.Gap:
            {
                var m = System.Text.RegularExpressions.Regex.Match(iss.Text, @"([0-9]+(?:\.[0-9]+)?) m");
                double d = m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 1;
                return (iss.At, Math.Clamp(d * 6, 0.15, 6));
            }
            case NetCheck.ShortPipe: return (iss.At, Math.Clamp((p?.Length ?? 0) * 6, 0.15, 6));
            // ★[JACK 1210 스샷 «분할오류 — 찍어 보면 별문제 없어 보이는데 확대해야 오류인 게 보여 · 미리보기도 그 줌에서 재생돼 뭐가 문제인지 모르겠어»]
            //   볼 반경 = 닿은 자리에서 그 관의 가까운 끝까지(나누면 생길 짧은 토막)의 3배 — 토막이 길면 전처럼 2 m
            case NetCheck.Unsplit: return (iss.At, Math.Clamp(StubOf(iss) * 3, 0.1, 2));
            case NetCheck.MeterFar: return null;
        }
        if (p == null || p.Pts.Count < 2) return null;
        double x0 = p.Pts.Min(q => q.X), x1 = p.Pts.Max(q => q.X), y0 = p.Pts.Min(q => q.Y), y1 = p.Pts.Max(q => q.Y);
        return (new P2((x0 + x1) / 2, (y0 + y1) / 2), Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.65, 0.5));
    }

    // ───────────────────────────────────────────────────────── 줄마다 보정(미리보기 · 보정)
    /// <summary>검증 목록의 줄을 눌렀을 때 뷰에 보이는 폭(m) — 작은 틈 · 겹침이 보이게 아주 가깝게.</summary>
    private const double IssueSpan = 4;
    /// <param name="Shifts">끝을 옮기는 자리(이웃 꼭짓점 · 지금 끝 · 보정 뒤 끝) — 미리보기에서 끝이 움직인다.</param>
    /// <param name="Halves">나뉜 관의 앞 토막(원래 이름을 물려받음)의 보정 뒤 모양 — 뒤 토막은 Neo.</param>
    /// <param name="Ticks">관을 나누는 자리 — 미리보기의 흰 점.</param>
    /// <param name="Caption">무엇을 하는지 한 줄 — 미리보기의 글.</param>
    /// <param name="Third">셋째 색(주황)으로 보일 관 — 분할오류 = 끝이 닿은 원인 관 · 미달/초과 = 끝을 옮긴 관의 보정 뒤 모양(JACK 1208 «3가지 색상으로»).</param>
    private sealed record FixDiff(List<RawPipe> Gone, List<RawPipe> Neo, List<(string Uid, List<P2> Pts)> Moved, int NextUid, List<(P2 Anchor, P2 From, P2 To)> Shifts, List<List<P2>> Halves, List<P2> Ticks, string Caption, List<List<P2>> Third);
    private FixDiff? _preview;
    private readonly Dictionary<NetCheck, (Dictionary<string, RawPipe> Before, RawNet After)> _fixCache = new();

    private static RawPipe CloneP(RawPipe q) => new()
    {
        Pts = q.Pts.ToList(), Kind = q.Kind, Props = new Dictionary<string, string>(q.Props), DiaMm = q.DiaMm, Rough = q.Rough, Existing = q.Existing,
        Source = q.Source, Label = q.Label, FromMulti = q.FromMulti, Layer = q.Layer, Uid = q.Uid, Parent = q.Parent,
    };

    /// <summary>줄마다 고칠 수 있는 종류(자리 하나로 끝나는 보정) — 길이 0 · 겹침 · 안 나뉨 · 벌어진 끝.</summary>
    /// <summary>[JACK 1210] 알림의 «오류 N건» = 목록의 줄 수 — 독립 관로는 덩어리 하나가 한 건(큰 덩어리의 관 수백 개가 건수를 부풀리지 않게).</summary>
    private int IssueTops => _issues.Count(i => i.Kind != NetCheck.Isolated || i.Group < 0) + _issues.Where(i => i.Kind == NetCheck.Isolated && i.Group >= 0).Select(i => i.Group).Distinct().Count();
    private static bool OneByOne(NetIssue i) => i.Fixable && i.Kind is NetCheck.ShortPipe or NetCheck.Duplicate or NetCheck.Unsplit or NetCheck.Gap && i.Fixable;

    private static double DistTo(RawPipe p, P2 at)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < p.Pts.Count; i++)
        {
            var a = p.Pts[i]; var b = p.Pts[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((at.X - a.X) * dx + (at.Y - a.Y) * dy) / l2, 0, 1);
            double ex = at.X - a.X - t * dx, ey = at.Y - a.Y - t * dy;
            best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
        }
        return best;
    }

    /// <summary>
    /// 그 종류의 자동 보정을 사본에서 돌려 보고, 이 줄의 자리 가까이에서 달라지는 것만 고른다(지워질 관 · 새로 생길 관 · 모양이 바뀔 관).
    /// 사본의 보정 결과는 종류마다 한 번만 만든다([검색]을 다시 하면 버림).
    /// </summary>
    private FixDiff DiffNear(NetIssue iss)
    {
        ReadOptions();
        // ★[검토 1208 높음 ①] 벌어진 끝 · 안 나뉨은 «이 줄의 자리 하나만» 사본에서 고쳐 앞뒤를 통째로 견준다 — 전: 그 종류를 모두 고친 사본에서 이 자리 가까이의 차이만 골라,
        //   같은 관이 다른 자리에서도 나뉘면 먼 쪽 토막이 빠져 [보정] 한 번에 관의 일부가 사라졌다(미리보기에도 안 보임)
        bool link = iss.Kind == NetCheck.Isolated && iss.How == "LINK";      // [JACK 1210] 독립 관로 덩어리의 끊긴 자리 잇기
        bool whole = link || iss.Kind is NetCheck.Gap or NetCheck.Unsplit;
        (Dictionary<string, RawPipe> Before, RawNet After) c;
        if (whole)
        {
            var stored = _p.ToRaw();
            var copy = new RawNet { NextUid = stored.NextUid };
            copy.Pipes.AddRange(stored.Pipes.Select(CloneP)); copy.Meters.AddRange(stored.Meters); copy.Roads.AddRange(stored.Roads); copy.Services.AddRange(stored.Services); copy.RoadAreas.AddRange(stored.RoadAreas); copy.Sources.AddRange(stored.Sources);
            if (link) NetRepair.JoinLinkAt(copy, _p.Options, iss.LinkFrom, iss.LinkTo);
            else if (iss.Kind == NetCheck.Gap) NetRepair.FixGapAt(copy, _p.Options, iss.At); else NetRepair.SplitTouchedAt(copy, _p.Options, iss.At);
            c = (stored.Pipes.ToDictionary(q => q.Uid, q => q), copy);
        }
        else if (!_fixCache.TryGetValue(iss.Kind, out c))
        {
            var stored = _p.ToRaw();
            var before = stored.Pipes.ToDictionary(q => q.Uid, q => q);
            var copy = new RawNet { NextUid = stored.NextUid };
            copy.Pipes.AddRange(stored.Pipes.Select(CloneP)); copy.Meters.AddRange(stored.Meters); copy.Roads.AddRange(stored.Roads); copy.Services.AddRange(stored.Services); copy.RoadAreas.AddRange(stored.RoadAreas); copy.Sources.AddRange(stored.Sources);
            NetRepair.Fix(copy, _p.Options, new[] { iss.Kind });
            _fixCache[iss.Kind] = c = (before, copy);
        }
        double r = Math.Max(_p.Options.Gap, _p.Options.Tol) + 0.5;
        var after = c.After.Pipes.ToDictionary(q => q.Uid, q => q);
        var gone = c.Before.Values.Where(q => !after.ContainsKey(q.Uid) && (whole || DistTo(q, iss.At) <= r)).ToList();
        var neo = c.After.Pipes.Where(q => !c.Before.ContainsKey(q.Uid) && (whole || DistTo(q, iss.At) <= r)).ToList();
        var moved = new List<(string, List<P2>)>();
        foreach (var q in c.After.Pipes)
        {
            if (!c.Before.TryGetValue(q.Uid, out var old) || !whole && DistTo(old, iss.At) > r && DistTo(q, iss.At) > r) continue;
            bool same = old.Pts.Count == q.Pts.Count;
            for (int k = 0; same && k < q.Pts.Count; k++) same = Math.Abs(old.Pts[k].X - q.Pts[k].X) < 1e-9 && Math.Abs(old.Pts[k].Y - q.Pts[k].Y) < 1e-9;
            if (!same) moved.Add((q.Uid, q.Pts.ToList()));
        }
        // 미리보기의 설명: 옮기는 끝(화살표) · 나누는 자리(흰 점) · 한 줄 글
        // 옮기는 끝 = 모양이 바뀐 관 가운데 꼭짓점 수가 그대로이고 끝 하나만 달라진 것(벌어진 끝의 관) ·
        // 나뉜 관의 앞 토막 = 그 밖의 바뀐 관(나누기는 앞 토막이 원래 이름을 물려받는다 — [검토 1208 보통 2] 끝이 옮겨진 것으로 보이면 안 됨)
        var shifts = new List<(P2, P2, P2)>(); var halves = new List<List<P2>>(); var third = new List<List<P2>>();
        bool snapped = false;
        // 분할오류(스냅은 됐는데 안 나뉨): 끝이 닿아 있는 원인 관을 셋째 색으로
        if (iss.Kind == NetCheck.Unsplit && iss.Other >= 0 && iss.Other < _raw.Pipes.Count && _raw.Pipes[iss.Other].Pts.Count >= 2) third.Add(_raw.Pipes[iss.Other].Pts);
        foreach (var (uid, pts) in moved)
        {
            var old = c.Before[uid].Pts;
            int diff = -1, nDiff = 0;
            if (old.Count == pts.Count) for (int k = 0; k < pts.Count; k++) if (RawPipe.DistPublic(old[k], pts[k]) > 1e-9) { diff = k; nDiff++; }
            // [JACK 1210 «이런 설명을 전부 반영한 미리보기»] 분할오류인데 나누지 않고 끝을 곁의 절점으로 모은 것(둘레 0.3 m 안에 절점) → 그 끝이 절점으로 움직이는 그림
            if (iss.Kind == NetCheck.Unsplit && neo.Count == 0 && pts.Count >= 2 && old.Count >= 2)
            {
                bool s0 = RawPipe.DistPublic(old[0], pts[0]) > 1e-9, s1 = RawPipe.DistPublic(old[^1], pts[^1]) > 1e-9;
                if (s0 != s1) { shifts.Add((s0 ? pts[1] : pts[^2], s0 ? old[0] : old[^1], s0 ? pts[0] : pts[^1])); third.Add(pts); snapped = true; continue; }
            }
            // [검토 1208 ⑪] 옮기는 끝 = 이 줄의 끝(그 자리에 있던 끝) 하나뿐 — 상대 관의 앞 토막도 끝 하나만 달라져 보이지만 그것은 나뉜 것
            bool trimmed = iss.Kind == NetCheck.Gap && old.Count != pts.Count && (RawPipe.DistPublic(old[0], iss.At) <= 1e-6 || RawPipe.DistPublic(old[^1], iss.At) <= 1e-6);
            if (trimmed) { third.Add(pts); bool st = RawPipe.DistPublic(old[0], iss.At) <= 1e-6; shifts.Add((st ? pts[Math.Min(1, pts.Count - 1)] : pts[Math.Max(0, pts.Count - 2)], iss.At, st ? pts[0] : pts[^1])); continue; }
            bool endMoved = iss.Kind == NetCheck.Gap && nDiff == 1 && (diff == 0 || diff == pts.Count - 1) && pts.Count >= 2 && RawPipe.DistPublic(old[diff], iss.At) <= 1e-6;
            if (endMoved) { shifts.Add((old[diff == 0 ? 1 : diff - 1], old[diff], pts[diff])); third.Add(pts); } else halves.Add(pts);
        }
        // 나누는 자리 = 나뉜 토막의 끝 가운데 보정 전에는 끝이 아니던 자리([검토 1208 낮음 1] 원래 있던 관 끝에는 안 찍는다)
        var ticks = new List<P2>();
        {
            var oldEnds = c.Before.Values.Where(q => q.Pts.Count >= 2 && DistTo(q, iss.At) <= r).SelectMany(q => new[] { q.Pts[0], q.Pts[^1] }).ToList();
            foreach (var pts in neo.Select(q => q.Pts).Concat(halves))
                foreach (var e in new[] { pts[0], pts[^1] })
                    if (RawPipe.DistPublic(e, iss.At) <= r && !oldEnds.Any(t => RawPipe.DistPublic(t, e) <= 1e-6) && !ticks.Any(t => RawPipe.DistPublic(t, e) <= 1e-6)) ticks.Add(e);
        }
        double mv = shifts.Count > 0 ? shifts.Max(s => RawPipe.DistPublic(s.Item2, s.Item3)) : 0;
        string cut = ticks.Count > 0 ? " → 흰 점 위치에서 원인 관로 분할" : "";
        string cap = gone.Count + neo.Count + moved.Count == 0 ? "보정 대상 해당 없음"
            : iss.Kind switch
            {
                NetCheck.Gap => iss.How == "TRIM" ? $"분할오류(초과) — 초과 {mv:0.00} m 절단 후 교점 일치{cut}"
                    : iss.How == "EXTEND" ? $"분할오류(미달) — {mv:0.00} m 직선 연장 후 접합{cut}"
                    : $"벌어진 끝 — {mv:0.00} m 이동 후 원인 관로 끝점 접합{cut}",
                NetCheck.Unsplit => snapped ? (mv < 1 ? $"분할오류 — 끝점 {mv * 100:0.#} cm 이동 후 인접 절점 접합(분할 없음)" : $"분할오류 — 끝점 {mv:0.00} m 이동 후 인접 절점 접합(분할 없음)") : ticks.Count > 0 ? "분할오류 — 원인 관로(주황) 끝점 접촉 위치(흰 점)에서 대상 관로 분할" : "분할오류 — 접촉 위치에서 관로 분할",
                NetCheck.Duplicate => $"중복 — 분홍 관로 {gone.Count:N0}개 삭제(동일 위치 1개 유지)",
                NetCheck.ShortPipe => $"길이 0 — 분홍 관로 {gone.Count:N0}개 삭제",
                _ => NameOf(iss.Kind) + " 보정",
            };
        return new FixDiff(gone, neo, moved, c.After.NextUid, shifts, halves, ticks, cap, third);
    }

    /// <summary>이 줄만 고친다 — 미리보기에서 보인 그대로.</summary>
    /// <summary>
    /// ★[JACK 1210 스샷 «보정은 했지만 짜투리가 안 지워졌어 · 미리보기도 깜박하고 말아 · 이 경우는 보정을 눌러도 보정이 안 돼»] 화면만으로는 그 자리의 선 모양을 알 수 없다 →
    /// 줄마다 [미리보기] · [보정]을 누를 때 그 자리 둘레(15 m)의 관 모양과 보정 앞뒤 차이를 파일에 적는다(LOCALAPPDATA\DHPipe\검증_보정자리.txt · 300 KB 넘으면 새로).
    /// 좌표는 그 자리를 (0, 0) 으로 본 값(m).
    /// </summary>
    private readonly HashSet<string> _dumped = new();
    private void DumpIssue(NetIssue iss, FixDiff d, string what)
    {
        try
        {
            string key = what + "|" + SkipKey(iss, null);
            if (!_dumped.Add(key)) return;
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe");
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, "검증_보정자리.txt");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 300_000) System.IO.File.Delete(file);
            string F(P2 p) => $"({p.X - iss.At.X:0.###},{p.Y - iss.At.Y:0.###})";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"## {DateTime.Now:MM-dd HH:mm:ss} · {what} · {NameOf(iss)} · {iss.Text} · 대상 {iss.Pipe + 1} · 원인 {iss.Other + 1} · 오차범위 {_p.Options.Gap} · Tol {_p.Options.Tol}");
            for (int i = 0; i < _raw.Pipes.Count; i++)
            {
                var q = _raw.Pipes[i];
                if (q.Pts.Count < 2 || DistTo(q, iss.At) > 15) continue;
                sb.AppendLine($"관 {i + 1} · 길이 {q.Length:0.###} · {(q.Kind.Length > 0 ? q.Kind + " · " : "")}{string.Join(" ", q.Pts.Select(F))}");
            }
            sb.AppendLine($"보정 차이: 지움 {d.Gone.Count} · 새로 {d.Neo.Count} · 옮김 {d.Moved.Count} · 끝 옮김 {d.Shifts.Count} · 나눔 자리 {d.Ticks.Count}");
            foreach (var g in d.Gone) sb.AppendLine("  지움 " + string.Join(" ", g.Pts.Select(F)));
            foreach (var g in d.Neo) sb.AppendLine("  새로 " + string.Join(" ", g.Pts.Select(F)));
            foreach (var (uid, pts) in d.Moved) sb.AppendLine("  옮김 " + string.Join(" ", pts.Select(F)));
            System.IO.File.AppendAllText(file, sb.ToString(), new System.Text.UTF8Encoding(false));
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 보정 자리 적기 — " + ex.Message); }
    }

    private void FixOne(NetIssue iss)
    {
        var d = DiffNear(iss);
        DumpIssue(iss, d, "보정");
        if (d.Gone.Count + d.Neo.Count + d.Moved.Count == 0) { Say("보정 불가 — 사유: 보정 대상 해당 없음", true); return; }
        _undo = _p.Pipes.Select(CloneP).ToList();
        var goneIds = new HashSet<string>(d.Gone.Select(q => q.Uid));
        _p.Pipes.RemoveAll(q => q.Uid.Length > 0 && goneIds.Contains(q.Uid));
        foreach (var (uid, pts) in d.Moved) { var q = _p.Pipes.FirstOrDefault(x => x.Uid == uid); if (q != null) q.Pts = pts.ToList(); }
        _p.Pipes.AddRange(d.Neo.Select(CloneP));
        _p.NextUid = Math.Max(_p.NextUid, d.NextUid);
        _preview = null;
        _doneIssues.Add(iss with { Group = -1, Fixable = false });      // 목록에 남긴다(보정 단추 초록)
        Rebuild(); Check(); ShowIssues();
        // [JACK 1210 녹화 «보정을 눌러도 아예 보정이 안 되었어» — 기록상 끝을 1.2 cm 옮겨 붙였는데 화면에서는 안 보임] 무엇을 했는지 그 자리에 말구름으로
        try
        {
            double mv = 0;
            foreach (var (uid, pts) in d.Moved)
            {
                var was = _undo.FirstOrDefault(x => x.Uid == uid);
                if (was == null || was.Pts.Count < 2 || pts.Count < 2) continue;
                mv = Math.Max(mv, Math.Max(Math.Sqrt(Math.Pow(was.Pts[0].X - pts[0].X, 2) + Math.Pow(was.Pts[0].Y - pts[0].Y, 2)), Math.Sqrt(Math.Pow(was.Pts[^1].X - pts[^1].X, 2) + Math.Pow(was.Pts[^1].Y - pts[^1].Y, 2))));
            }
            var did = new List<string>();
            if (mv > 0) did.Add(mv < 1 ? $"끝 {mv * 100:0.#} cm 옮겨 붙임" : $"끝 {mv:0.00} m 옮겨 붙임");
            if (d.Neo.Count > d.Gone.Count) did.Add($"관 {d.Neo.Count - d.Gone.Count + (d.Gone.Count > 0 ? 1 : 0)}쪽으로 나눔");
            else if (d.Gone.Count > d.Neo.Count) did.Add($"관 {d.Gone.Count - d.Neo.Count}개 지움");
            if (did.Count > 0) { _view.Bubble = (iss.At, "✓ " + string.Join(" · ", did)); _view.InvalidateVisual(); PipeLog.Line("[관망] 보정 — " + string.Join(" · ", did)); }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Say($"보정 완료 · {NameOf(iss)} 1건" + (_issues.Count > 0 ? $" · 잔여 {_issues.Count:N0}건" : " · 잔여 오류 해당 없음"));
    }

    private Button MapApplyBtn()
    {
        var bt = B("적용", "고른 칸으로 다시 읽음", Remap);
        if (_mapMark.Parent is Panel old) old.Children.Remove(_mapMark);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(_mapMark); sp.Children.Add(new TextBlock { Text = "적용", VerticalAlignment = VerticalAlignment.Center });
        bt.Content = sp;
        _mapBtn = bt;
        bt.Loaded += (_, _) => MapMarkRefresh(null, null);      // 모양표가 붙은 뒤에야 바탕을 칠할 수 있다
        _mapField.SelectionChanged -= MapMarkRefresh; _mapField.SelectionChanged += MapMarkRefresh;
        MapMarkRefresh(null, null);
        return bt;
    }

    private void ShowMeters(string layer = "")
    {
        var rows = _p.Meters.Where(m => layer.Length == 0 || m.Layer == layer).OrderByDescending(m => m.NoUsage).Select(m => (new[] { m.Key.Length > 0 ? m.Key : "(수요점)", m.Layer, m.NoUsage ? "사용량 미입력" : (m.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture) }, m.At, m.NoUsage)).ToList();
        ListRows($"계량기 · 수요점 — {rows.Count:N0}개", new[] { "수용가번호", "묶음", "수요 ㎥/d" }, new[] { 150.0, 150, 110 }, rows, rows.Count);
    }

    private void ShowNodeValues()
    {
        if (_built == null) return;
        var rows = _built.Net.Nodes.Select(n => (new[] { n.Id, n.Kind == HydroNodeKind.Reservoir ? "공급 H=" + n.Head.ToString("0.#", CultureInfo.InvariantCulture) : "절점", n.Elev.ToString("0.00", CultureInfo.InvariantCulture), (n.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture) }, new P2(n.X, n.Y), false)).ToList();
        ListRows($"절점 값 — {rows.Count:N0}개", new[] { "이름", "구분", "표고 m", "수요 ㎥/d" }, new[] { 70.0, 110, 80, 90 }, rows, rows.Count);
    }

    private void ShowPipeValues()
    {
        if (_built == null) return;
        var rows = new List<(string[], P2, bool)>();
        for (int i = 0; i < _built.Net.Pipes.Count; i++)
        {
            var p = _built.Net.Pipes[i];
            rows.Add((new[] { p.Id, p.From, p.To, p.Length.ToString("0.0", CultureInfo.InvariantCulture), p.DiaMm >= 1 ? p.DiaMm.ToString("0", CultureInfo.InvariantCulture) : "미입력", (_p.Hydro.RoughAll > 0 && !p.RoughFixed ? _p.Hydro.RoughAll : p.Rough).ToString("0.###", CultureInfo.InvariantCulture) }, MidOf(_built.PipeOf[i]), p.DiaMm < 1));      // ★[중간 점검 1209] 관별 고정 조도는 일괄 값으로 안 덮음(해석 INP 와 같게)
        }
        ListRows($"관로 값 — {rows.Count:N0}개", new[] { "이름", "시점", "종점", "길이 m", "관경 mm", "조도" }, new[] { 64.0, 64, 64, 76, 76, 60 }, rows, rows.Count);
    }

    private void ShowPipes(bool onlyBad)
    {
        if (_built == null || _res == null || _verdicts == null) { Say("해석 미수행 → [해석 실행] 필요", true); return; }
        var why = _verdicts.ToDictionary(v => (v.IsPipe ? "P:" : "N:") + v.Id, v => v.Why);
        var rows = new List<(string[], P2, bool)>();
        for (int i = 0; i < _built.Net.Pipes.Count; i++)
        {
            var p = _built.Net.Pipes[i];
            if (!_res.Pipes.TryGetValue(p.Id, out var o)) continue;
            string w = why.TryGetValue("P:" + p.Id, out string? s) ? s : "";
            if (onlyBad && w.Length == 0) continue;
            double grad = p.Length > 0 ? Math.Abs(o.Headloss) / p.Length * 1000 : 0;
            rows.Add((new[] { p.Id, p.Existing ? "기존" : "신설", $"D{p.DiaMm:0}", p.Length.ToString("0.0", CultureInfo.InvariantCulture), (Math.Abs(o.Flow) * Cmd).ToString("0.#", CultureInfo.InvariantCulture),
                Math.Abs(o.Velocity).ToString("0.00", CultureInfo.InvariantCulture), grad.ToString("0.0", CultureInfo.InvariantCulture), w }, MidOf(_built.PipeOf[i]), w.Length > 0));
        }
        if (onlyBad)
            foreach (var n in _built.Net.Nodes)
                if (why.TryGetValue("N:" + n.Id, out string? s) && s.Length > 0) rows.Add((new[] { n.Id, "절점", "", "", "", "", "", s }, new P2(n.X, n.Y), true));
        ListRows(onlyBad ? $"부적합 — {rows.Count:N0}건" : $"관로 결과 — {rows.Count:N0}개", new[] { "이름", "구분", "관경", "길이 m", "유량 ㎥/d", "유속 m/s", "경사 m/km", "판정" }, new[] { 60.0, 44, 52, 62, 68, 68, 74, 200 }, rows, rows.Count);
    }

    private void ShowNodes()
    {
        if (_built == null || _res == null || _verdicts == null) { Say("해석 미수행 → [해석 실행] 필요", true); return; }
        var why = _verdicts.Where(v => !v.IsPipe).ToDictionary(v => v.Id, v => v.Why);
        var rows = new List<(string[], P2, bool)>();
        foreach (var n in _built.Net.Nodes)
        {
            if (!_res.Nodes.TryGetValue(n.Id, out var o)) continue;
            string w = why.TryGetValue(n.Id, out string? s) ? s : "";
            rows.Add((new[] { n.Id, n.Kind == HydroNodeKind.Reservoir ? "공급" : "절점", n.Elev.ToString("0.00", CultureInfo.InvariantCulture), (o.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture),
                o.Head.ToString("0.00", CultureInfo.InvariantCulture), o.Pressure.ToString("0.0", CultureInfo.InvariantCulture), w }, new P2(n.X, n.Y), w.Length > 0));
        }
        ListRows($"절점 결과 — {rows.Count:N0}개", new[] { "이름", "구분", "표고 m", "수요 ㎥/d", "수두 m", "압력 m", "판정" }, new[] { 60.0, 48, 68, 74, 68, 64, 220 }, rows, rows.Count);
    }
}
