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
    private Border? _joinBox;
    // ★[JACK 1203 «목록 부분 이름을 DBF 속성편집기로 · 엑셀 형태 DBF 편집기를 여기에 · 작업 부분도 없애고 편집기에서 작업»] ① 불러오기의 오른쪽 = 편집기 하나
    private const string DbfKey = "DBF:", MatCol = "관재질", DiaCol = "구경";
    private readonly DbfGrid _dbf = new();
    private Border? _workCard, _listCard, _dbfCard;
    private readonly WrapPanel _viewLegend = new() { Orientation = Orientation.Vertical };
    private static readonly SolidColorBrush NoDiaBrush = new(Color.FromRgb(0xF0, 0x4A, 0x4A)), NoMatBrush = new(Color.FromRgb(0xFF, 0xD8, 0x3D));   // ★[JACK 1204 «어두워서 비활성화 같아 — 밝게»]
    private string _pickLayer = "";
    private List<string[]> _usageRows = new();

    private readonly HydroNetView _view = new() { MinHeight = 200 };
    private readonly StackPanel _needs = new();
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
        _head = Box("60", "공급 점의 수두(m · 수위 표고)"), _tol = Box("0.3", "오차범위(m) — 관의 끝이 다른 관에서 이 거리 안에 있는데 안 붙어 있으면 찾아서 고침(넘어감 · 모자람 · 벌어진 끝)"), _gap = Box("100", "보정범위(m) — 계량기 · 시설물이 관에서 떨어져 있을 때 이 거리 안의 관을 찾아 그 관의 것으로 봄(밖이면 «먼 계량기»)"), _iso = Box("5", "독립 관로로 보는 덩어리의 관 수(이하)"),
        _pMin = Box("15", "최소 압력(m)"), _pMax = Box("70", "최대 압력(m)"), _vMax = Box("3.0", "최대 유속(m/s)"), _grad = Box("0", "허용 동수경사(m/km) — 0 = 안 봄"), _depth = Box("1.5", "관 중심 깊이(m) — 절점 표고 = 지반 − 이 값"),
        _mult = Box("1.0", "첨두부하율 — 모든 절점의 수요에 곱함"), _rough = Box("130", "조도계수 — 모든 관에(H-W 는 C · 0 = 관마다의 값)"), _trials = Box("100", "최대 반복 횟수"), _acc = Box("0.0001", "수렴 정확도");
    private readonly CheckBox _routes = Chk("신설 노선 포함", "이 도면의 DH 관로 노선(신설)도 관망에 넣음"), _service = Chk("급수관 포함", "급수관로 SHP(SAA005)의 관도 관망해석에 넣음 — 끄면 급수관은 빼고 배수관만 해석(처음 값)"), _join = Chk("엇갈린 곳도 잇기", "가운데끼리 엇갈린 관을 이어진 것으로 봄 — 위아래로 지나가는 관일 수 있으니 확인 뒤에"),
        _mode = Chk("모형에 표시","켜면 관망 · 해석 결과가 모형에도 그려짐 · 끄면 그 객체들을 지움");

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private static TextBox Box(string text, string tip) => new() { Text = text, Width = 58, Height = 26, TextAlignment = System.Windows.TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = tip };
    private static CheckBox Chk(string text, string tip) => new() { Content = text, Foreground = PipeUi.Ink, Margin = new Thickness(0, 0, 0, 6), ToolTip = tip };
    private static double Num(TextBox b, double fallback) => double.TryParse(b.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
    private static WrapPanel Row(params UIElement[] items) { var w = new WrapPanel(); foreach (var e in items) w.Children.Add(e); return w; }
    private Button B(string text, string tip, Action run, bool primary = false) { var b = PipeUi.Btn(text, tip, () => Safe(run), primary); b.Height = 28; b.Padding = new Thickness(11, 0, 11, 0); return b; }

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

    /// <summary>도면에서 고르거나 찍으러 나간다 — 막는 창(EPANET 모드)이면 캐드의 방식 · 띄운 창이면 숨김.</summary>
    private IDisposable Leave() => _modal ? _doc.Editor.StartUserInteraction(this) : new Away(this);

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
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(PipeUi.CardFill("레이어", new ScrollViewer { Content = _needs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 430 }));
        var layerCard = PipeUi.CardFill("불러온 목록", new ScrollViewer { Content = _layers, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, new Thickness(0, 8, 0, 0));
        Grid.SetRow(layerCard, 1); left.Children.Add(layerCard);

        // ════ 가운데: 알림 띠 + 뷰
        _bannerBox = new Border { Child = _banner, Background = PipeUi.Card, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 14, 9) };
        var center = new DockPanel();
        DockPanel.SetDock(_bannerBox, Dock.Top); center.Children.Add(_bannerBox);
        // ★[JACK 1203 «뷰 - 뒤에 붙은 긴 글씨 다 빼고 뷰 창 안 상부 우측에 색상별 범례»]
        var viewHost = new Grid();
        viewHost.Children.Add(PipeUi.Frame(_view));
        viewHost.Children.Add(new Border { Child = _viewLegend, Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x13, 0x15, 0x17)), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 10, 3), Margin = new Thickness(0, 10, 10, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false });
        var viewCard = PipeUi.CardFill("뷰", viewHost, new Thickness(0, 8, 0, 0));
        center.Children.Add(viewCard);

        // ════ 오른쪽: 단계 칸 + 목록
        var stepCard = new StackPanel();
        stepCard.Children.Add(_stepTitle);
        stepCard.Children.Add(_stepBody);
        var listBody = new DockPanel();
        DockPanel.SetDock(_listTitle, Dock.Top); listBody.Children.Add(_listTitle);
        _joinBox = new Border { Child = _joinNote, Background = PipeUi.Field, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 8, 0, 0), Visibility = System.Windows.Visibility.Collapsed };
        DockPanel.SetDock(_joinBox, Dock.Bottom); listBody.Children.Add(_joinBox);
        _rowsScroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        // ★[JACK 1209 «불러온 목록에서 전환할 때마다 너무 느려져»] 계량기 DBF 는 보이는 줄만 그리는 표로(전: 600줄 × 열 수만큼 글 상자를 매번 새로 만듦)
        _meterGrid.ViewOnly = true; _meterGrid.Visibility = System.Windows.Visibility.Collapsed;
        _meterGrid.RowPicked += no => Safe(() => { if (int.TryParse(no, out int k) && k >= 1 && k <= _meterAt.Count) { var at = _meterAt[k - 1]; _view.Focus(at, 120); RowToModel(at, 120, null, null); } });
        listBody.Children.Add(_meterGrid);
        listBody.Children.Add(_rowsScroll);
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 140 });
        _workCard = PipeUi.CardOf("작업", new ScrollViewer { Content = stepCard, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 380 });
        right.Children.Add(_workCard);
        var listCard = PipeUi.CardFill("목록", listBody, new Thickness(0, 8, 0, 0));
        Grid.SetRow(listCard, 1); right.Children.Add(listCard);
        _listCard = listCard;
        _dbfCard = BuildDbfCard();
        Grid.SetRowSpan(_dbfCard, 2); right.Children.Add(_dbfCard);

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

        var close = PipeUi.Btn("닫기", "창 닫기 — 자료는 도면에 저장됨", Close);
        PipeUi.Shell(this, "관망해석", null, root, _state, close);
        try { System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1204 «작성기를 닫았으면 밖에 수요량 입력한 마크는 없어야 — 계속 남아 있어»] 마커는 작성기 안에서 자리를 보는 용도 → 닫을 때 지운다
        Closed += (_, _) =>
        {
            HydroBlink.Stop();
            if (_dead) return;      // 도면이 닫혀서 닫힘 — 쓸 도면이 없다
            try { using (_doc.LockDocument()) { Drain(); if (_modelDirty) { _modelDirty = false; if (_p.ShowInModel) DrawToModel(true); } ReadOptions(); HydroOps.Save(_doc.Database, _p); DrawDemandMarks(eraseOnly: true); } }
            catch (System.Exception ex) { PipeLog.Line("[관망해석 작성기] 닫을 때 저장 — " + ex); }
        };

        // 칸의 처음 값
        _routes.IsChecked = _p.IncludeRoutes; _routes.Click += (_, _) => Safe(() => { _p.IncludeRoutes = _routes.IsChecked == true; Rebuild(); }, later: true);
        _service.IsChecked = _p.IncludeService; _service.Click += (_, _) => Safe(() => { _p.IncludeService = _service.IsChecked == true; Rebuild(fit: true); Go(_step); }, later: true);
        _join.IsChecked = false; _p.Options.JoinCross = false;
        _mode.IsChecked = _p.ShowInModel; _mode.Click += (_, _) => { if (_mode.IsChecked != true) _modelAuto = true; Safe(() => SetMode(_mode.IsChecked == true), later: true); };
        // ★[JACK 1208 «오차범위만 있으면 되고 · 시설물이나 계량기가 관하고 떨어졌을 때 몇 미터까지 관을 탐색할까의 기준을 보정범위로»] 칸의 뜻을 한 가지씩:
        //   오차범위 = 관 끝 오류를 찾는 거리(엔진의 Gap · 처음 값 0.3 m — 1208 실측: 끝끼리 떨어진 54건 = 5 cm 이하 28 · 30 cm~1 m 20 두 무리) ·
        //   보정범위 = 계량기 · 시설물이 붙을 관을 찾는 거리(엔진의 MeterRange · 처음 값 100 m 그대로) · «같은 점» 기준(엔진의 Tol)은 화면에서 빼고 0.01 m(오차범위가 더 작으면 그 값).
        //   옛 처음 값(1 m)으로 저장된 도면은 새 처음 값(0.3 m)으로 연다
        // ★[중간 점검 1209] 전에는 열 때마다 바꿔, 일부러 1.0 으로 둔 값도 말없이 0.3 이 됐다 → 도면마다 한 번만 옮김
        if (!_p.Diag.Extra.ContainsKey("GapMoved")) { if (Math.Abs(_p.Options.Gap - 1.0) < 1e-9) _p.Options.Gap = 0.3; _p.Diag.Extra["GapMoved"] = "1"; }
        _p.Options.Tol = Math.Min(0.01, _p.Options.Gap);
        _tol.Text = _p.Options.Gap.ToString("0.###", CultureInfo.InvariantCulture); _gap.Text = _p.Options.MeterRange.ToString("0.###", CultureInfo.InvariantCulture); _iso.Text = _p.Options.IsolatedMax.ToString(CultureInfo.InvariantCulture);
        _pMin.Text = _p.Criteria.MinPressure.ToString("0.##", CultureInfo.InvariantCulture); _pMax.Text = _p.Criteria.MaxPressure.ToString("0.##", CultureInfo.InvariantCulture);
        _vMax.Text = _p.Criteria.MaxVelocity.ToString("0.##", CultureInfo.InvariantCulture); _grad.Text = _p.Criteria.MaxGradient.ToString("0.##", CultureInfo.InvariantCulture);
        _depth.Text = _p.Depth.ToString("0.##", CultureInfo.InvariantCulture);
        _cover.IsChecked = _p.UseCover; _depth.IsEnabled = _p.UseCover;
        _cover.Click += (_, _) => Safe(() => { _p.UseCover = _cover.IsChecked == true; _depth.IsEnabled = _p.UseCover; _built = null; Go(2); }, later: true);
        _dem.Tell = (m, w) => Say(m, w);
        _dem.RowPicked += key => _demPick = key;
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
            _listTitle.Text = DemTitle();
        }, later: true);
        if (_p.Diag.UseFactor is double uf0 && uf0 > 0) _factor.Text = uf0.ToString("0.###", CultureInfo.InvariantCulture);      // ★[중간 점검 1209 W4] 다시 열어도 적용한 계수가 보이게
        _mult.Text = _p.Hydro.DemandMultiplier.ToString("0.###", CultureInfo.InvariantCulture); _rough.Text = _p.Hydro.RoughAll.ToString("0.###", CultureInfo.InvariantCulture);
        if (_p.Hydro.RoughAll <= 0) _rough.Text = _p.Diag.Extra.ContainsKey("RoughPerPipe") ? "0" : "130";      // 조도 보정을 적용한 도면은 관마다의 값(0) 그대로
        _trials.Text = _p.Hydro.Trials.ToString(CultureInfo.InvariantCulture); _acc.Text = _p.Hydro.Accuracy.ToString("0.#######", CultureInfo.InvariantCulture);
        foreach (string u in new[] { "㎥/월", "㎥/일", "L/s" }) _useUnit.Items.Add(u);
        _useUnit.SelectedIndex = 0;
        foreach (string h in new[] { "H-W", "D-W", "C-M" }) _headloss.Items.Add(h);
        _headloss.SelectedItem = _p.Hydro.Headloss; if (_headloss.SelectedIndex < 0) _headloss.SelectedIndex = 0;
        _headloss.ToolTip = "손실 수두 공식 — H-W(Hazen-Williams · 조도 C) · D-W(Darcy-Weisbach · 조도 mm) · C-M(Chezy-Manning · n)";
        _checkKind.Items.Add("전체");
        foreach (var it in KindItems) _checkKind.Items.Add(it.Name);
        _checkKind.SelectedIndex = 0;
        _checkKind.ToolTip = "검사 종류 — 고른 것만 찾고 고침";

        if (!_p.ShowInModel) try { using var trE = _doc.Database.TransactionManager.StartTransaction(); CivilUtil.EraseGroup(_doc.Database, trE, HydroOps.Group); trE.Commit(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        Rebuild(fit: true);
        Go(0);
        UpdateBanner();
        ModeChanged();
    }

    // ───────────────────────────────────────────────────────── 공통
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
        _p.Options.Gap = Math.Clamp(Num(_tol, 0.3), 0.001, 20);            // 오차범위 칸 = 관 끝 오류를 찾는 거리
        _p.Options.Tol = Math.Min(0.01, _p.Options.Gap);                  // «같은 점» 기준은 0.01 m 고정(오차범위가 더 작으면 그 값)
        _p.Options.MeterRange = Math.Clamp(Num(_gap, 100), 0, 5000);      // 보정범위 칸 = 계량기 · 시설물이 붙을 관을 찾는 거리
        _p.Options.IsolatedMax = (int)Math.Clamp(Num(_iso, 5), 0, 1000);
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
        _issues.Clear(); _preview = null; DiagReset();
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
    private void FillLayers(int nRoute)
    {
        _layers.Children.Clear();
        void Line(string name, string info, Color color, string layer)
        {
            var g = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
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
            if (layer.Length > 0) row.MouseLeftButtonUp += (_, _) => Safe(() => { _pickLayer = layer; Go(0); });
            _layers.Children.Add(row);
        }
        foreach (var l in _p.Layers)
        {
            if (l.Kind == "시설") Line(l.Name + "(" + l.Use + ")", $"{_p.Facilities.Count(f => f.Layer == l.Name):N0}개", HydroNeeds.ColorOf(l.KeyField), l.Name);
            else if (l.Kind == "블록") { var zs = _p.Zones.Where(z => z.Layer == l.Name).ToList(); int open = zs.Count(z => !ZoneClosed(z)); Line(l.Name + "(블록경계)", $"{zs.Count:N0}개" + (open > 0 ? $" · 미폐합 {open:N0}개" : " · 전체 폐합"), HydroNeeds.ColorOf("BLOCK"), l.Name); }
            else if (l.Kind == "계량기") Line(l.Name, $"계량기 {_p.Meters.Count(m => m.Layer == l.Name):N0}개" + (l.KeyField.Length > 0 ? " · " + l.KeyField : ""), Color.FromRgb(0x9A, 0xA6, 0xAE), l.Name);
            else { var ps = _p.Pipes.Where(q => q.Layer == l.Name).ToList(); Line(l.Name + (l.Use.Length > 0 ? "(" + (l.UseField.Length > 0 ? string.Join(" · ", ps.Select(q => q.Props.TryGetValue(DbfKey + UseCol, out var u) && !string.IsNullOrEmpty(u) ? u : l.Use).Distinct().OrderBy(u => Array.FindIndex(HydroLayerAsk.Uses, x => x.Use == u))) : l.Use) + ")" : ""), $"{(l.Use.Length > 0 ? "관로" : l.Service ? "급수관" : l.Kind)} {ps.Count:N0}개{(l.Service && !_p.IncludeService ? "(해석 제외)" : "")} · {ps.Sum(q => q.Length):N0} m" + (l.DiaField.Length > 0 ? " · " + l.DiaField : ""), Color.FromRgb(0x3F, 0xD0, 0x7A), l.Name); }
        }
        int loose = _p.Pipes.Count(q => _p.Layers.All(l => l.Name != q.Layer));
        if (loose > 0) Line("(기입력 관로)", $"관로 {loose:N0}개", Color.FromRgb(0x80, 0x88, 0x90), "");
        if (nRoute > 0) Line("신설 노선", $"노선 {nRoute}개", Color.FromRgb(0x4F, 0x8C, 0xFF), "");
        if (_p.Roads.Count > 0) Line("도로", $"{_p.Roads.Count:N0}줄", Color.FromRgb(0x5A, 0x62, 0x68), "");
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
            Brush tagInk = PipeUi.Sub;
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top,
                Background = have ? new SolidColorBrush(Color.FromRgb(0x3F, 0xD0, 0x7A)) : new SolidColorBrush(Color.FromRgb(0xFF, 0x4A, 0x40)) };
            var text = new StackPanel();
            var head = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            head.Inlines.Add(new System.Windows.Documents.Run(HydroNeeds.Short(n.Key)) { Foreground = PipeUi.Ink, FontWeight = FontWeights.SemiBold });
            head.Inlines.Add(new System.Windows.Documents.Run("  " + tag) { Foreground = tagInk, FontSize = 10.5 });
            text.Children.Add(head);
            text.Children.Add(new TextBlock { Text = (n.Key == "PIPE" ? "SAA004, SAA003, SAA002" : n.File) + (have ? " · " + (count > 0 ? $"{count:N0}개" : extra) : ""), Foreground = have ? PipeUi.Accent : PipeUi.Sub, FontSize = 10.5 });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button Small(string t, string tip, Action run) { var bt = new Button { Content = t, Height = 22, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(4, 0, 0, 0), FontSize = 11, ToolTip = tip }; bt.Click += (_, _) => Safe(run); return bt; }
            var need = n;
            btns.Children.Add(Small("SHP", $"{need.Name} SHP 파일({need.File})을 고름", () => LoadNeed(need, null)));
            btns.Children.Add(Small("도면", need.Line ? $"도면에서 {need.Name}의 선을 고름" : $"도면에서 {need.Name}의 점 · 블록 · 원을 고름", () => PickNeed(need)));
            // ★[JACK 1209 «블록경계를 가져오면 그걸로 쓰고, 안 가져오면 그릴 수 있게»]
            if (need.Key == "BLOCK") btns.Children.Add(Small("작성", "도면에 점을 찍어 블록경계를 그림", DrawZone));
            var g = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left); g.Children.Add(dot);
            DockPanel.SetDock(btns, Dock.Right); g.Children.Add(btns);
            g.Children.Add(text);
            _needs.Children.Add(new Border { Child = g, Padding = new Thickness(2, 4, 0, 5), BorderBrush = PipeUi.Line, BorderThickness = new Thickness(0, 0, 0, 0.5), Background = Brushes.Transparent,
                ToolTip = $"{need.Name}({need.File})\n쓰임: {need.Why}\n없으면: {need.Without}" });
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
        if (srcShp > 0) { string prjS = PrjMismatch(path); Say($"불러오기 완료 · «{name}({n.Name})» {cnt:N0}개 · 공급 점 {srcShp:N0}개 지정(수두 {Num(_head, 60):0.##} m)" + prjS, prjS.Length > 0); return; }      // ★[중간 점검 1209 독립 검토 4] 배수지 SHP 도 좌표계 견줌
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
                if (pe != de) prjNote = $" · 좌표계 {HydroOps.EpsgName(pe)}(.prj) 도면과 불일치 → ③ 지반고 [좌표계…] 확인 필요";
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        // ★[JACK 1208 «SHP 는 파일을 고른 뒤 매핑 창이 뜨는데 SHP 의 속성 목록이 뜨고 거기서 구경 · 관재질 · 관리번호를 매핑»]
        //   종류는 파일 이름으로 미리 고른다(SAA005 · «급수» = 급수관 · «송수» · «도수» · 그 밖 = 배수관) — 창에서 바꿀 수 있다
        string fn = System.IO.Path.GetFileNameWithoutExtension(path);
        string useGuess = use ?? (fn.Contains("SAA005", StringComparison.OrdinalIgnoreCase) || fn.Contains("급수") ? "급수관" : fn.Contains("SAA003", StringComparison.OrdinalIgnoreCase) || fn.Contains("송수") ? "송수관" : fn.Contains("SAA002", StringComparison.OrdinalIgnoreCase) || fn.Contains("도수") ? "도수관" : "배수관");
        var map = HydroLayerAsk.Ask(this, "속성 짝짓기", HydroLayerAsk.Uses.First(u => u.Use == useGuess).Layer, useGuess, shp.Fields, col => { int ci = shp.Fields.IndexOf(col); return shp.Records.Select(r => ci >= 0 && ci < r.Attr.Length ? r.Attr[ci] ?? "" : "").ToList(); });
        if (map == null) { Say("불러오기 취소", true); return; }
        var layer = new HydroLayer { Name = UniqueLayer(map.Name), Path = path, Kind = "관", DiaField = map.DiaCol, MatField = map.MatCol, IdField = map.IdCol, Renumber = map.Renumber || map.IdCol.Length == 0, Use = map.Use, UseField = map.UseCol, RowSigs = ShpRows.Sigs(shp) };
        // 급수관 레이어 — 해석에 넣을지는 [급수관 포함] 체크(처음 값 = 제외)
        layer.Service = map.Use == "급수관";
        _p.Layers.Add(layer);
        var list = NetImport.Pipes(shp, layer.DiaField, "", layer.Name);
        ShpAttrs(layer, shp, list);
        _p.Pipes.AddRange(list);
        _pickLayer = layer.Name;
        Rebuild(fit: true); Go(0);
        if (layer.Service && !_p.IncludeService) { Say($"불러오기 완료 · «{layer.Name}» 급수관 {list.Count:N0}개 · 해석 제외" + prjNote, prjNote.Length > 0); return; }      // ★[중간 점검 1209 독립 검토 4]
        Say($"불러오기 완료 · «{layer.Name}» 관로 {list.Count:N0}개 · 관경 칸 «{(layer.DiaField.Length > 0 ? layer.DiaField : "미지정")}» · 관경 미입력 {list.Count(q => q.DiaMm < 1):N0}개" + prjNote, list.Any(q => q.DiaMm < 1) || prjNote.Length > 0);
    }

    private void LoadMeterShp() => LoadMeterShp(null);

    private void LoadMeterShp(string? given)
    {
        string? path = given ?? OpenFile("급수 계량기 SHP(점)", "SHP (*.shp)|*.shp");
        if (path == null) return;
        var shp = ShapeFile.Read(path, 2000000);
        if (shp.IsLine) { Say("불러오기 실패 — 사유: 점 SHP 아님", true); return; }
        var layer = new HydroLayer { Name = UniqueLayer(System.IO.Path.GetFileNameWithoutExtension(path)), Path = path, Kind = "계량기", KeyField = Guess(shp.Fields, "수용가", "CUST", "수전", "번호") };
        _p.Layers.Add(layer);
        var list = NetImport.Meters(shp, layer.KeyField, layer.Name);
        foreach (var m in list) m.NoUsage = true;
        _p.Meters.AddRange(list);
        _pickLayer = layer.Name;
        Rebuild(fit: true); Go(0);
        string prjM = PrjMismatch(path);
        Say($"불러오기 완료 · «{layer.Name}» 계량기 {list.Count:N0}개 · 수용가번호 칸 «{(layer.KeyField.Length > 0 ? layer.KeyField : "미지정")}» → ④ 사용량 입력 필요" + prjM, prjM.Length > 0);
        AutoRoads();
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
        var map = HydroLayerAsk.Ask(this, "속성 짝짓기", _lastPickName, _lastPickUse, fields, col => list.Select(q => Val(q, col)).ToList(), lockUse: use != "배수관");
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
            + (layer.Renumber ? $" · 관리번호 신규 작성({HydroLayerAsk.CodeOf(layer.Use)}…)" : "") + (noDia > 0 ? $" · 관경 미입력 {noDia:N0}개" : "")
            + (layer.Service && !_p.IncludeService ? " · 급수관 해석 제외" : ""), noDia > 0);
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
            _p.Meters.RemoveAll(m => m.Layer == l.Name);
            var list = NetImport.Meters(shp, field, l.Name);
            foreach (var m in list) m.NoUsage = true;
            _p.Meters.AddRange(list);
            Say($"재판독 완료 · «{l.Name}» 수용가번호 칸 «{(field.Length > 0 ? field : "미지정")}» · 계량기 {list.Count:N0}개 → ④ 사용량 재적용 필요");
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
    private void MapMarkRefresh(object? sender, SelectionChangedEventArgs? e)
    {
        string field = _mapField.SelectedIndex > 0 ? (string)_mapField.SelectedItem : "";
        _mapMark.Foreground = _mapDone.Contains(_pickLayer + "|" + field) ? MarkOn : PipeUi.Sub;
    }

    /// <summary>★[JACK 1209 «빨갛게 · 사용량 미입력이라 뭔가 잘못된 느낌 — 흰색으로 · 수요량은 뒤에서 하니 빼고 그냥 SA122 의 DBF 를 띄우면 돼»] 계량기 레이어의 DBF 그대로.</summary>
    private readonly Dictionary<string, ShapeFile> _dbfSeen = new();
    private ShapeFile? SeenShp(string path)
    {
        try
        {
            if (path.Length == 0 || !File.Exists(path)) return null;
            string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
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
                seenKey = l.Path + "|" + File.GetLastWriteTimeUtc(l.Path).Ticks;      // 파일이 바뀌면 다시 읽는다
                if (!_dbfSeen.TryGetValue(seenKey, out shp)) { shp = ShapeFile.Read(l.Path, 2000000); _dbfSeen[seenKey] = shp; }
            }
        }
        catch (System.Exception ex) { PipeLog.Line("[관망] 계량기 DBF — " + ex.Message); shp = null; }
        if (shp == null || shp.Fields.Count == 0)
        {
            var plain = _p.Meters.Where(m => m.Layer == l.Name).Select(m => (new[] { m.Key, m.Layer }, m.At, false)).ToList();
            ListRows($"«{l.Name}» — {plain.Count:N0}개", new[] { "수용가번호", "레이어" }, new[] { 170.0, 150 }, plain, plain.Count);
            return;
        }
        int nf = shp.Fields.Count;
        _rows.Children.Clear(); _pickedRow = null;
        _listTitle.Text = $"«{l.Name}» — {shp.Records.Count:N0}개";
        if (_meterShown != seenKey)      // 같은 묶음을 다시 누르면 표를 새로 채우지 않는다
        {
            var heads = new List<string> { "번호" }; heads.AddRange(shp.Fields);
            _meterAt.Clear();
            var rows = new List<string[]>(shp.Records.Count);
            foreach (var r in shp.Records)
            {
                var cells = new string[nf + 1];
                cells[0] = (rows.Count + 1).ToString(CultureInfo.InvariantCulture);
                for (int i = 0; i < nf; i++) cells[i + 1] = i < r.Attr.Length ? (r.Attr[i] ?? "").Trim() : "";
                _meterAt.Add(r.Parts.Count > 0 && r.Parts[0].Count > 0 ? new P2(r.Parts[0][0].X, r.Parts[0][0].Y) : default);
                rows.Add(cells);
            }
            _meterGrid.Load(heads, 1, rows);
            _meterShown = seenKey;
        }
        if (_rowsScroll != null) { _rowsScroll.Visibility = System.Windows.Visibility.Collapsed; _meterGrid.Visibility = System.Windows.Visibility.Visible; }
    }
    private readonly DbfGrid _meterGrid = new();
    private readonly List<P2> _meterAt = new();
    private string _meterShown = "";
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
        if (_rowsScroll != null && _meterGrid.Visibility == System.Windows.Visibility.Visible) { _meterGrid.Visibility = System.Windows.Visibility.Collapsed; _rowsScroll.Visibility = System.Windows.Visibility.Visible; }
        // 그 단계에서만 뜨는 문제 — 단계를 그릴 때마다 다시 잰다(다른 단계로 가면 내림)
        Problem("src", step == 4 && _p.Sources.Count == 0 ? "공급 점 미지정" : null);
        Problem("diacol", null);
        if (step != 2) { Problem("gl", null); Problem("cs", null); }
        // ★[JACK 1202 스샷 «지정한 요소가 이미 다른 요소의 논리 자식입니다»] 칸(콤보 · 글상자)은 단계마다 같은 것을 다시 쓴다 →
        //   앞 단계의 틀에서 먼저 떼어 내야 새 틀에 넣을 수 있다(안 떼면 같은 단계를 두 번째 열 때 이 오류가 났다)
        if (_stepBody.Content is Panel old) Detach(old);
        _stepBody.Content = null;
        if (step != 0 && _view.Selected != null) { _view.Selected = null; _view.InvalidateVisual(); }
        if (_joinBox != null) _joinBox.Visibility = step == 3 && EpaMode.Standalone && _joinNote.Text.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        var picked0 = _p.Layers.FirstOrDefault(q => q.Name == _pickLayer);
        // [검토 1208 높음] 시설 · 블록 레이어는 SHP 경로가 있어도 «관경 칸 맞추기»가 아니다(전: [적용]을 누르면 블록 경계선이 관으로 들어감)
        bool dbfOn = step == 0 && !(picked0 != null && picked0.Path.Length > 0 && picked0.Kind is not ("시설" or "블록"));     // SHP 묶음을 골랐을 때만 옛 칸(속성 칸 맞추기)
        if (_dbfCard != null && _workCard != null && _listCard != null)
        {
            // ★[JACK 1209 «관로들도 계량기처럼 목록에 DBF 가 뜨게 · DBF 수정기를 붙여서 수정 · 저장 · 필터 · 다중 선택 바꾸기 모두»]
            bool layerDbf = step == 0 && !dbfOn && picked0 != null && picked0.Kind != "계량기";
            _dbfCard.Visibility = dbfOn || layerDbf ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            Grid.SetRow(_dbfCard, layerDbf ? 1 : 0); Grid.SetRowSpan(_dbfCard, layerDbf ? 1 : 2);
            _dbfCard.Margin = new Thickness(0, layerDbf ? 8 : 0, 0, 0);
            _workCard.Visibility = dbfOn ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            _listCard.Visibility = dbfOn || layerDbf ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            // ⑤ 의 목록 칸 = «안별 검토»(절점 · 관 목록은 없앰 — JACK 1204)
        }
        for (int i = 0; i < _stepBtns.Count; i++) { if (i == step) PipeUi.Primary(_stepBtns[i]); else _stepBtns[i].ClearValue(StyleProperty); }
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
                    p.Children.Add(Row(PipeUi.Lab($"«{l.Name}» 의 {(l.Kind == "계량기" ? "수용가번호" : "관경")} 칸"), _mapField, MapApplyBtn(),
                        B("전체 보기", "묶음 고르기를 풀고 DBF 속성편집기로", () => { _pickLayer = ""; Go(0); })));
                    if (_p.Layers.Any(q => q.Service)) p.Children.Add(_service);
                    p.Children.Add(_sumLoad);
                    if (l.Kind == "계량기") ShowMeterDbf(l);
                    else { Problem("diacol", l.DiaField.Length == 0 ? "관경 칸 미지정" : null); LoadDbf(); }
                }
                break;
            case 1:
                _stepTitle.Text = "② 관망도 검증 · 보정";
                // ★[JACK 1203 «검사 종류 옆에 오차범위 · 보정범위 등을 박스 테두리로 묶어서 한 줄에»]
                {
                    var opts = Row(PipeUi.Lab("오차범위(m)"), _tol, PipeUi.Lab("보정범위(m)"), _gap, PipeUi.Lab("독립 관로"), _iso);
                    foreach (FrameworkElement fe in opts.Children) fe.Margin = new Thickness(fe.Margin.Left, 0, fe.Margin.Right, 0);
                    var box = new Border { Child = opts, BorderBrush = PipeUi.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 4, 5), Margin = new Thickness(8, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
                    p.Children.Add(Row(PipeUi.Lab("검사 종류"), _checkKind, box));
                }
                p.Children.Add(Row(B("검색", "고른 종류의 오류를 찾아 목록에 — 줄을 누르면 뷰가 그 자리로", () => { Check(dump: true); ShowIssues(); }, true),
                    B("자동 보정", "고른 종류(전체면 모두)를 고침 — 겹침 지우기 → 길이 0 지우기 → 연결 자리에서 나누기 → 독립 관로 지우기 · 벌어진 끝은 줄마다 [보정]", AutoFix),
                    B("마지막 작업 되돌리기", "마지막 자동 보정 전으로", Undo), B("CSV 저장", "검증 목록을 CSV 로(엑셀에서 열림)", SaveIssues)));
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
                int deNow = HydroOps.DrawingEpsg(_doc.Database);
                int dataNow = HydroOps.EpsgFor(_doc.Database, _p, out _);
                var csText = new TextBlock
                {
                    Text = "도면  " + (deNow != 0 ? HydroOps.EpsgName(deNow) : "—") + "\n자료  " +HydroOps.EpsgName(dataNow),
                    Foreground = PipeUi.Ink, FontSize = 12, Margin = new Thickness(0, 0, 12, 6), VerticalAlignment = VerticalAlignment.Center,
                };
                // ★[JACK 1208 «가져온 SHP 의 좌표계를 기본적으로 인식 — prj 가 없는 SHP 이나 도면이더라도 일단 찾아보고 · 위성지도 단추로 좌표계가 맞는지 검토 · 그 뒤에 표고 가져오기»]
                // 화면에는 찾은 결과만(«→ …» 안내 꼬리는 뺌) · 못 찾음 · 확실하지 않음은 상태 칸으로
                bool csLost = _csNote.Contains("탐색 실패") || _csNote.Contains("탐색 불가"), csUnsure = _csNote.Contains("불확실");
                Problem("cs", csLost ? "좌표계 미확인" : csUnsure ? "좌표계 불확실 — 확인 필요" : null);
                int csCut = _csNote.IndexOf(" → ", StringComparison.Ordinal);
                string csShow = csLost ? "" : csCut >= 0 ? _csNote[..csCut] : _csNote;
                var csAuto = new TextBlock { Text = csShow, Foreground = csUnsure ? PipeUi.Warn : PipeUi.Sub, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Visibility = csShow.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed };
                p.Children.Add(GlBox("좌표계", Row(csText,
                    B("자동 찾기", "좌표계를 찾아봄 — 관이 도로를 따라 묻힌 것을 써서, 원점 12가지 가운데 관이 도로에 가장 잘 얹히는 것을 고름(.prj 가 없어도). 확실하면 바로 적용", () => { GuessCs(); Go(2); }),
                    B("변경", "좌표계 — ① 도면 좌표계(기준) ② 불러온 자료의 좌표계. 절점 GL 이 엉뚱하게 높거나 낮으면 여기서", () =>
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
                    // ★[중간 점검 1209 독립 검토 6] 같은 값으로 [확인]하거나 좌표를 함께 옮겼으면 도로는 맞다 — 좌표계만 바뀌었을 때만 버린다(전: 늘 버리고 다시 받느라 최대 60초 멈춤)
                    if (!moved && HydroOps.EpsgFor(_doc.Database, _p, out _) != csBefore) RoadsStale();
                    HydroOps.ClearField(_doc.Database);
                    SatOff();
                    Rebuild(fit: true); Build(); Go(2);
                }),
                    B("위성지도", "뷰에 보이는 범위에 위성지도를 깖 — 관이 도로 위에 얹히면 좌표계가 맞는 것(확대한 뒤 다시 누르면 더 자세히 · 한 번 더 누르면 끔)", SatCheck)), csAuto));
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
                    Row(B("서버에서 노드 ELV. 가져오기", "절점 자리의 표고를 서버 등고선에서 가져옴(쓸 곳 = 서버로 바뀜 · 받아 둔 것은 버리고 다시 · 일부만 받았으면 모자란 칸만)", () => { _p.GlFrom = "SERVER"; if (HydroOps.GlPartial) HydroOps.GlRetryNow(); else HydroOps.ClearField(_doc.Database); _built = null; Build(); Go(2); }, !hasSurf),
                        B("해외 DEM 에서 가져오기", "서버에 등고선이 없는 곳(접경지역 등) — 해외 공개 DEM(약 30 m 격자)에서 절점 표고를 읽음(쓸 곳 = 해외 DEM 으로 바뀜 · 격자가 성겨 높이 오차가 수 m 있음)", () => { _p.GlFrom = "DEM"; _built = null; Build(); Go(2); })),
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
                    p.Children.Add(Row(B("사용량 가져오기", "수용가번호 · 사용량이 든 엑셀(.xls · .xlsx) 또는 CSV — 부른 시트가 목록에 뜸", PickUsage, true), PipeUi.Lab("번호 칸"), _useKey, PipeUi.Lab("사용량 칸"), _useVal));
                    p.Children.Add(Row(PipeUi.Lab("단위"), _useUnit, PipeUi.Lab("시간계수"), _factor, B("적용", "계량기마다 수용가번호로 사용량을 찾아 수요량으로", ApplyUsage, true)));
                    p.Children.Add(Row(PipeUi.Lab("수요량(㎥/d)"), _demand, B("수요점 지정", "자리를 찍고 그 자리에 수요량을 넣음(여러 번 · Enter 로 끝)", PickDemand), B("도로 받기", "관망 범위의 도로를 받음 — 급수관이 도로를 따라 나뭇가지처럼", FetchRoads)));
                    p.Children.Add(_sumJoin);
                    if (_usageRows.Count > 0) ShowUsageSheet(); else ShowMeters();
                }
                else
                {
                    // ★[JACK 1203 «설계 시에는 신설이라 엑셀로 불러올 게 없으니 사용량 설정 · 수요점 생성 — 마커 안에 번호 · 목록 · 뷰에 번호 · 값은 목록에서»]
                    _stepTitle.Text = "④ 사용량 설정";
                    p.Children.Add(Row(B("수요점 생성", "모형에서 자리를 찍으면 번호가 든 마커가 생김(여러 번 · Enter 로 끝) — 수요량은 목록에서", PickDemandMarks, true),
                        B("선택 수요점 삭제","목록에서 고른 번호의 수요점을 지움", DeleteDemand)));
                    ShowDemandGrid();
                    if (DemPoints().Any()) DrawDemandMarks();
                }
                break;
            case 4:
                // ★[JACK 1204 «수요 배수 → 첨두부하율 · 조도 일괄 → 조도계수(기본 130) · 반복 · 정확도는 빼(EPANET 옵션에서) · 목록 없앰»]
                _stepTitle.Text = "⑤ INP 생성 — 공급 점 · 옵션";
                p.Children.Add(Row(PipeUi.Lab("수두(m)"), _head, B("SHP", "배수지 SHP(SA114) — 그 자리가 공급 점", () => LoadNeed(HydroNeeds.Of("RESV")!, null)), B("도면", "도면에서 배수지의 점 · 블록 · 원을 고름 — 그 자리가 공급 점", () => PickNeed(HydroNeeds.Of("RESV")!)), B("공급 점 지정", "배수지 · 수원 자리를 도면에서 찍음 — 가장 가까운 절점이 수두 고정 점", PickSource, true), B("삭제", "공급 점을 모두 지움", () => { _p.Sources.Clear(); Rebuild(); Go(4); })));
                p.Children.Add(_sumInp);
                p.Children.Add(Row(PipeUi.Lab("공식"), _headloss, PipeUi.Lab("첨두부하율"), _mult, PipeUi.Lab("조도계수"), _rough));
                // ★[JACK 1204 «골격화는 캐드에서 하고 그걸 도킹 팝업에서 구동하는 EPANET 으로 보내서 화면을 둘로 나눠 연동»] 설계 쪽 [INP 생성] = INP 파일 → 도킹 창의 원본 EPANET(DHEPADOCK).
                //   홈 EPANET 모드 안에서 연 작성기(File › New)는 전처럼 그 모드로 돌아간다
                p.Children.Add(Row(B("INP 생성", "지금 자료로 INP 를 만들어 오른쪽 도킹 창의 EPANET 으로 엶 — EPANET 에서 Run 하면 수압 · 유속이 도면에 · 고친 관경도 받음", () => { Build(); if (EpaMode.Of(_doc) != null) { After = "DHEPANET"; AfterArgs = new() { ["on"] = "1" }; } else { After = "DHEPADOCK"; AfterArgs = new(); } Close(); }, true),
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
    private void Picture()
    {
        var lines = new List<(List<P2>, Color, double)>();
        var dots = new List<(P2, Color, double)>();
        var why = new Dictionary<string, bool>();
        if (_verdicts != null) foreach (var v in _verdicts) if (v.IsPipe) why[v.Id] = v.Ok;
        var cut = _built != null ? new HashSet<int>(_built.Cut) : new HashSet<int>();
        var idOfRaw = new Dictionary<int, string>();
        if (_built != null) for (int k = 0; k < _built.Net.Pipes.Count; k++) idOfRaw[_built.PipeOf[k]] = _built.Net.Pipes[k].Id;
        foreach (var r in _raw.Roads) lines.Add((r.Pts, Color.FromRgb(0x4A, 0x50, 0x56), 0.8));
        // 진단용 준비물: 블록경계(초록 선) · 점 시설(종류마다 색)
        foreach (var z in _p.Zones) if (z.Pts.Count >= 2) lines.Add((z.Pts, HydroNeeds.ColorOf("BLOCK"), 1.4));
        foreach (var f in _p.Facilities.Take(20000)) dots.Add((new P2(f.X, f.Y), HydroNeeds.ColorOf(f.Kind), f.Kind == "RESV" ? 5 : 3));
        _links ??= _raw.Meters.Count > 0 && _raw.Pipes.Count > 0 ? (_built?.Links ?? NetRepair.LinkMeters(_raw, _p.Options)) : new List<NetRepair.MeterLink>();
        var (trunks, stubs) = NetRepair.ServiceLines(_links);
        foreach (var (a2, b2) in stubs) lines.Add((new List<P2> { a2, b2 }, Color.FromRgb(0x6A, 0x72, 0x78), 0.6));
        foreach (var (a2, b2) in trunks) lines.Add((new List<P2> { a2, b2 }, Color.FromRgb(0x3F, 0xB8, 0xE8), 1.3));
        for (int i = 0; i < _raw.Pipes.Count; i++)
        {
            var p = _raw.Pipes[i];
            if (p.Pts.Count < 2) continue;
            if (cut.Contains(i)) lines.Add((p.Pts, Color.FromRgb(0xFF, 0x9A, 0x2E), 2.4));
            else if (idOfRaw.TryGetValue(i, out string? pid) && why.TryGetValue(pid, out bool ok)) lines.Add((p.Pts, ok ? Color.FromRgb(0x3F, 0xD0, 0x7A) : Color.FromRgb(0xFF, 0x4A, 0x40), ok ? 1.6 : 3.2));
            else lines.Add((p.Pts, p.DiaMm < 1 ? Color.FromRgb(0xFF, 0x4A, 0x40) : PipeAttr.RgbOf(p.DiaMm), p.DiaMm < 1 ? 3.0 : 1.5));
        }
        if (_raw.Meters.Count <= 8000) foreach (var m in _raw.Meters) dots.Add((m.At, m.NoUsage ? Color.FromRgb(0xFF, 0x6A, 0x5E) : Color.FromRgb(0x9A, 0xA6, 0xAE), 1.2));
        if (_step == 1) foreach (var iss in _issues.Take(4000)) dots.Add((iss.At, iss.Fixable ? Color.FromRgb(0xFF, 0xD8, 0x4A) : Color.FromRgb(0xE0, 0x6A, 0xFF), -4));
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
        foreach (double d in _raw.Pipes.Where(q => q.DiaMm >= 1).Select(q => q.DiaMm).Distinct().OrderBy(d => d).Take(8)) leg.Add((PipeAttr.RgbOf(d), "D" + d.ToString("0", CultureInfo.InvariantCulture)));
        if (_verdicts != null) { leg.Add((Color.FromRgb(0x3F, 0xD0, 0x7A), "적합")); leg.Add((Color.FromRgb(0xFF, 0x4A, 0x40), "부적합")); }
        else if (_raw.Pipes.Any(q => q.DiaMm < 1)) leg.Add((Color.FromRgb(0xFF, 0x4A, 0x40), "구경 미입력"));
        if (cut.Count > 0) leg.Add((Color.FromRgb(0xFF, 0x9A, 0x2E), "제외 관로"));
        if (trunks.Count > 0) leg.Add((Color.FromRgb(0x3F, 0xB8, 0xE8), "급수관"));
        _viewLegend.Children.Clear();
        foreach (var (c, t) in leg)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            row.Children.Add(new Border { Width = 18, Height = 4, Background = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = t, Foreground = PipeUi.Ink, FontSize = 11 });
            _viewLegend.Children.Add(row);
        }
        if (_viewLegend.Parent is Border lb) lb.Visibility = leg.Count > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        _view.Lines = lines; _view.Dots = dots;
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

    private void DrawToModel(bool quiet)
    {
        try
        {
            double scale = 1000;
            try { scale = Math.Max(1, PipeStore.Current(_doc.Database)?.Std.ProfileHScale ?? 1000); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            int n = HydroOps.Draw(_doc, _raw, _built, _res, _verdicts, null, scale);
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

    /// <param name="dump">[검색] 단추일 때만 — 벌어진 끝 둘레 모양을 파일로(보정 · 되돌리기 뒤의 검증은 안 적음 · 검토 1208 낮음 4).</param>
    private void Check(bool dump = false)
    {
        ReadOptions();
        var all = NetRepair.Check(_raw, _p.Options).Where(i => i.Kind != NetCheck.Cross).ToList();
        var kind = KindNow();
        string how = HowNow();
        _issues = kind == null ? all : all.Where(i => i.Kind == kind && HowFits(i, how)).ToList();
        _fixCache.Clear(); _preview = null;
        if (dump) GapDump(all);
        _sumCheck.Text = all.Count == 0 ? "오류 해당 없음" : "전체: " + string.Join(" · ", all.GroupBy(i => NameOf(i)).Select(g => $"{g.Key} {g.Count():N0}"));
        Say(_issues.Count == 0 ? "검증 완료 · 오류 해당 없음" : $"검증 완료 · 오류 {_issues.Count:N0}건(자동 보정 가능 {_issues.Count(i => i.Fixable):N0}건)", _issues.Count > 0);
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
        var done = NetRepair.Fix(stored, _p.Options, kind == null ? (gapsLeft ? BulkKinds.Where(k => k != NetCheck.Isolated).ToArray() : BulkKinds) : new[] { kind.Value }, fixNotes);
        _p.TakePipes(stored);
        Rebuild();
        Check(); ShowIssues();
        int gaps = _issues.Count(i => i.Kind == NetCheck.Gap && i.Fixable);
        Say("자동 보정 완료 · " + (done.Count == 0 ? "보정 대상 해당 없음" : string.Join(" · ", done.Select(kv => $"{NameOf(kv.Key)} {kv.Value:N0}"))) + (_issues.Count > 0 ? $" · 잔여 {_issues.Count:N0}건" : " · 잔여 오류 해당 없음")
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
        _usageRows = NetImport.ReadTable(path);
        var names = NetImport.Header(_usageRows).Names.Where(n => n.Length > 0).ToList();
        foreach (var (box, words) in new[] { (_useKey, new[] { "수용가", "번호" }), (_useVal, new[] { "사용량", "수량", "㎥", "m3" }) })
        {
            box.Items.Clear();
            foreach (string n in names) box.Items.Add(n);
            box.SelectedItem = Guess(names, words);
            if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
        }
        _usageFile = System.IO.Path.GetFileName(path); _joinNote.Text = "";
        Go(3);
        Say($"사용량 표 불러오기 완료 · {System.IO.Path.GetFileName(path)} {_usageRows.Count:N0}줄 → 칸 · 단위 확인 후 [적용] 필요");
    }

    private void ApplyUsage()
    {
        if (_usageRows.Count == 0) { Say("사용량 적용 불가 — 사유: 사용량 표 미입력", true); return; }
        var keyed = _p.Meters.Where(m => m.Key.Length > 0).ToList();
        if (keyed.Count == 0) { Say("사용량 적용 불가 — 사유: 계량기 수용가번호 미지정(① 에서 지정 필요)", true); return; }
        var unit = _useUnit.SelectedIndex switch { 1 => UsageUnit.M3PerDay, 2 => UsageUnit.Lps, _ => UsageUnit.M3PerMonth };
        var (found, missing) = NetImport.ApplyUsage(keyed, _usageRows, _useKey.SelectedItem as string ?? "", _useVal.SelectedItem as string ?? "", unit, Math.Max(0, Num(_factor, 1)));
        _p.Diag.UseFactor = Math.Max(0, Num(_factor, 1));      // ★[중간 점검 1209 W4] 적용한 시간계수를 남김 — 진단의 월 사용량이 «지금 칸»이 아니라 이 값으로 되돌려 나눔
        // ★[JACK 1203 «적용하면 목록 밑에 설명 칸 — 몇 건이 조인되었고 사용량이 총 몇인지»]
        _joinNote.Text = $"조인 {found:N0}건" + (missing > 0 ? $" · 불일치 {missing:N0}건" : "") + $" · 사용량 합 {_p.Meters.Sum(m => m.Demand) * Cmd:N1} ㎥/d";
        Rebuild(); Go(3);
        Say($"사용량 적용 완료 · 일치 {found:N0}건 · 불일치 {missing:N0}건 · 수요 합 {_p.Meters.Sum(m => m.Demand) * Cmd:N1} ㎥/d", missing > 0);
        AutoRoads();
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

    private void AutoRoads()
    {
        if (_roadTried || _p.Roads.Count > 0 || _p.Meters.Count == 0 || _raw.Pipes.Count == 0) return;
        _roadTried = true;
        Say("도로 수신 중…");
        try { Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        FetchRoads();
    }

    private void FetchRoads()
    {
        if (_raw.Pipes.Count == 0) { Say("도로 수신 불가 — 사유: 관로 미입력", true); return; }
        double x0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.X)) - 100, x1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.X)) + 100, y0 = _raw.Pipes.Min(p => p.Pts.Min(q => q.Y)) - 100, y1 = _raw.Pipes.Max(p => p.Pts.Max(q => q.Y)) + 100;
        string cs = "";
        try { cs = Autodesk.Civil.ApplicationServices.CivilDocument.GetCivilDocument(_doc.Database).Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        var near = new List<P2>();
        foreach (var p in _raw.Pipes) foreach (var q in p.Pts) near.Add(q);
        foreach (var m in _raw.Meters) near.Add(m.At);
        // ★[중간 점검 1209] 전에는 도면 좌표계로만 물어, 자료가 다른 원점(.prj 5181 · 도면 좌표계 없음)이면 100 km 떨어진 곳의 도로가 관망 위에 얹혔다 → 관망 자료의 좌표계로
        var (roads, note) = HydroOps.FetchRoads(x0, y0, x1, y1, HydroOps.EpsgFor(_doc.Database, _p, out _), near);
        if (roads.Count == 0) { Say("도로 수신 실패 — 사유: " + note, true); return; }
        _p.Roads = roads;
        Rebuild(); Go(_step);
        int by = _links?.Count(l => l.ByRoad) ?? 0;
        Say($"도로 수신 완료 · {roads.Count:N0}줄 · 급수관: 도로 경유 {by:N0}개 · 직선 {(_links?.Count ?? 0) - by:N0}개" + (cs.Length == 0 && _p.Epsg == 0 ? " · 도면 좌표계 미지정(중부원점 적용)" : "")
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
        _p.Roads.Clear(); _roadTried = false;
    }

    // ───────────────────────────────────────────────────────── ⑤ INP · ⑥ 해석
    /// <summary>★[JACK 1209 «배수지 SHP 로 가져오든지 찍어서 지정하든지»] 그 레이어의 배수지 자리를 공급 점으로(이미 공급 점이 있는 자리는 뺌) — 더한 개수.</summary>
    private int ResvToSources(string layer)
    {
        int k = 0; double head = Num(_head, 60);
        foreach (var f in _p.Facilities.Where(f => f.Kind == "RESV" && f.Layer == layer))
        {
            if (_p.Sources.Any(q => Math.Abs(q.At.X - f.X) < 0.01 && Math.Abs(q.At.Y - f.Y) < 0.01)) continue;
            _p.Sources.Add(new RawSource { At = new P2(f.X, f.Y), Head = head, Label = "배수지" + (_p.Sources.Count + 1) }); k++;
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
            _p.Sources.Add(new RawSource { At = new P2(w.X, w.Y), Head = Num(_head, 60), Label = "배수지" + (_p.Sources.Count + 1) });
        }
        Rebuild(); Go(4);
        if (_p.Sources.Count > 0) _view.FocusAt(_p.Sources[^1].At, 300);      // ★[JACK 1204 «공급 점 찍기 시 뷰에서 찍은 위치로 줌인»]
        Say($"공급 점 지정 완료 · {_p.Sources.Count}개");
    }

    private void Build()
    {
        ReadOptions();
        AutoRoads();
        using var tr = _doc.Database.TransactionManager.StartTransaction();
        var need = new List<P2>();
        foreach (var rp in _raw.Pipes) if (rp.Pts.Count >= 2) { need.Add(rp.Pts[0]); need.Add(rp.Pts[^1]); }
        var glNotes = new List<string>();
        var elev = HydroOps.ElevFunc(_doc.Database, tr, _p, need, glNotes);
        _built = NetRepair.Build(_raw, _p.Options, elev, _p.EffDepth, _p.Book);
        _built.Notes.AddRange(glNotes);
        tr.Commit();
        _built.Net.Options = _p.Hydro; _built.Net.Patterns = _p.Patterns;      // 진단 해석은 DiagPrepare 가 사본으로 바꿔 끼움
        _links = _built.Links;
        _res = null; _verdicts = null;
        Picture();
        Say($"관망 구성 완료 · 절점 {_built.Net.Nodes.Count:N0} · 관로 {_built.Net.Pipes.Count:N0} · 수요 {_built.DemandTotal * Cmd:N1} ㎥/d" + (_built.Notes.Count > 0 ? " · " + string.Join(" · ", _built.Notes) : ""), _built.Notes.Count > 0);
    }

    private void Need() { if (_built == null) Build(); }

    private void SaveInp()
    {
        Build();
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
        Build();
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
        Func<int, (P2 C, double R)?>? fit = null, Func<int, int, Action?>? cell = null, Func<int, Action?>? click = null)
    {
        _rows.Children.Clear();
        _pickedRow = null;
        _listTitle.Text = title;
        if (_rowsScroll != null) { _meterGrid.Visibility = System.Windows.Visibility.Collapsed; _rowsScroll.Visibility = System.Windows.Visibility.Visible; }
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
                    tb.Foreground = PipeUi.Accent; tb.TextDecorations = TextDecorations.Underline; tb.Cursor = Cursors.Hand; tb.ToolTip = "누르면 이 관만 고름(화면은 오류 자리 그대로) — 관이 깜박임";
                    tb.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (!ReferenceEquals(row, _pickedRow)) RowGo(); act(); };
                }
            row.MouseLeftButtonUp += (_, _) => RowGo();
            void RowGo()
            {
                if (span <= 0) return;
                Pick();
                if (click?.Invoke(rowNo) is { } own) { own(); return; }      // 그 줄만의 일(독립 관로 덩어리 = 그 안의 관 모두)
                var f = fit?.Invoke(rowNo);
                if (f is { } v) _view.Focus(v.C, v.R * 2); else _view.Focus(at, span);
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
        var save = PipeUi.Btn("DBF로 저장", "지금 표(모든 줄 · 보이는 열 차례)를 .dbf 파일로 — 원본 파일은 안 건드림", () => Safe(SaveDbfFile));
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
        _dbf.RowTint = dr =>
        {
            int di = _dbf.Heads.IndexOf(DiaCol), mi = _dbf.Heads.IndexOf(MatCol);      // (열을 끌어 옮길 수 있어 자리는 이름으로 찾음)
            return di >= 0 && (dr[di] as string ?? "").Trim().Length == 0 ? NoDiaBrush : mi >= 0 && (dr[mi] as string ?? "").Trim().Length == 0 ? NoMatBrush : null;
        };
        _dbf.Changed += () => Safe(DbfChanged, later: true);
        _dbf.DeleteAsked += names => Safe(() => DeleteDbfColumns(names));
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
            foreach (string k in q.Props.Keys)
                if (k.StartsWith(DbfKey, StringComparison.Ordinal)) { string n = k[DbfKey.Length..]; if (n != MatCol && !extra.Contains(n)) extra.Add(n); }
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
                if (f is "번호" or "묶음" or "길이 m" || f == DiaCol || f == MatCol || f == IdCol || f == UseCol || _rawHidden.Contains(rl.Name + "|" + f) || map.ContainsKey(f)) continue;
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
        var rows = new List<string[]>();
        for (int i = 0; i < _p.Pipes.Count; i++)
        {
            var p = _p.Pipes[i];
            if (p.Kind.Length > 0 || (_pickLayer.Length > 0 && p.Layer != _pickLayer)) continue;
            var cells = new string[heads.Count];
            cells[0] = (i + 1).ToString(CultureInfo.InvariantCulture); cells[1] = p.Layer; cells[2] = p.Length.ToString("0.0", CultureInfo.InvariantCulture);
            for (int c = 3; c < heads.Count; c++)
                cells[c] = c == diaAt ? (p.DiaMm >= 1 ? p.DiaMm.ToString("0.###", CultureInfo.InvariantCulture) : "") : p.Props.TryGetValue(DbfKey + heads[c], out string? v) ? v : RawCell(p, heads[c]);
            rows.Add(cells);
        }
        _dbf.Load(heads, 3, rows);
    }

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
    private void GoPipe(int idx, P2 at)
    {
        // ★[JACK 1208 «대상 관 · 원인 관을 누를 때 해당 관의 전체가 보이게 뷰를 맞추지 말고 — 무조건 오류 위치가 줌인되고 그 위치에서 뷰 변화 없이 객체만 선택되는 걸로»]
        //   확대는 줄을 누를 때(오류 자리로) 이미 됐다 → 여기서는 뷰 · 모형 화면을 안 옮기고 그 관만 고른 것으로 보인다(뷰 = 고른 선 · 모형 = 깜박임)
        if (idx < 0 || idx >= _raw.Pipes.Count || _raw.Pipes[idx].Pts.Count < 2) return;
        var pts = _raw.Pipes[idx].Pts;
        _view.Selected = new List<List<P2>> { pts }; _view.InvalidateVisual();
        try { HydroBlink.Start(_doc, pts, at); } catch (System.Exception ex) { PipeLog.Line("[관망] 깜박임 — " + ex.Message); }
        Say($"{idx + 1}번 관로 · 길이 {_raw.Pipes[idx].Length:0.0} m · D{_raw.Pipes[idx].DiaMm:0}");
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

    /// <summary>표를 .dbf 파일로 — 필터와 상관없이 모든 줄 · 열은 지금 차례. 이름을 물어 새 파일로(같은 이름이면 윈도 창이 덮어쓸지 물음).</summary>
    private void SaveDbfFile()
    {
        if (_dbf.Table.Rows.Count == 0) { Say("DBF 저장 불가 — 사유: 저장 대상 해당 없음", true); return; }
        string dwg = _doc.Name ?? "";
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "DBF로 저장", Filter = "dBASE 파일 (*.dbf)|*.dbf", DefaultExt = ".dbf", AddExtension = true, OverwritePrompt = true,
            FileName = (System.IO.Path.GetFileNameWithoutExtension(dwg) is { Length: > 0 } n ? n : "관망") + "_속성.dbf",
        };
        try { string dir = System.IO.Path.GetDirectoryName(dwg) ?? ""; if (dir.Length > 0 && System.IO.Directory.Exists(dir)) dlg.InitialDirectory = dir; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (dlg.ShowDialog(this) != true) return;
        var heads = _dbf.Heads.ToList();
        var rows = new List<IReadOnlyList<string>>();
        foreach (System.Data.DataRow dr in _dbf.Table.Rows)
        {
            var cells = new string[heads.Count];
            for (int c = 0; c < heads.Count; c++) cells[c] = dr[c] as string ?? "";
            rows.Add(cells);
        }
        var fields = DH.Pipe.Core.Export.DbfWriter.Write(dlg.FileName, heads, rows);
        int cut = 0;
        for (int c = 0; c < heads.Count; c++) if (fields[c].Name != heads[c].Trim().Replace(' ', '_')) cut++;
        Say($"DBF 저장 완료 · {rows.Count:N0}줄 · {heads.Count}열" + (cut > 0 ? $" · 열 이름 {cut}개 축약(한글 5자)" : "") + $" · {System.IO.Path.GetFileName(dlg.FileName)}");
        PipeLog.Line($"[DBF 속성편집기] 저장 — {dlg.FileName} · {rows.Count}줄 · {heads.Count}열 · 이름 줄임 {cut}");
    }

    /// <summary>열 넣기(표의 오른쪽 단추 메뉴) — at = 고칠 수 있는 열들 가운데 몇 번째 앞.</summary>
    private void InsertDbfColumn(string name, int at)
    {
        name = (name ?? "").Trim().Replace("|", "");
        if (name.Length == 0) { Say("열 추가 불가 — 사유: 열 이름 미입력", true); return; }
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

    /// <summary>뷰에 보이는 범위에 위성지도를 깐다(한 번 더 누르면 도면에 깔린 것으로 되돌림) — 좌표계가 맞는지 눈으로 보는 용도.</summary>
    private void SatCheck()
    {
        if (_view.VisibleBox() is not { } vb) { Say("위성지도 표시 불가 — 사유: 뷰 꺼짐 또는 관로 미입력", true); return; }
        int epsg = HydroOps.EpsgFor(_doc.Database, _p, out _);
        if (_satOn && _satEpsg == epsg && !_satMoved(vb)) { SatOff(); Say("위성지도 해제 완료"); return; }
        var (tiles, note) = HydroGeo.FetchSat(vb.X0, vb.Y0, vb.X1, vb.Y1, epsg);
        if (tiles.Count == 0) { Say("위성지도 수신 실패 — 사유: " + note, true); return; }
        _view.BaseMap = tiles; _view.InvalidateVisual();
        _satOn = true; _satBox = vb; _satEpsg = epsg;
        Say($"위성지도 표시 완료 · {note} · {HydroOps.EpsgName(epsg)}");
    }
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
        int nSurf = 0, nServer = 0, nNone = 0, nAll = 0, nOdd = 0;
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
                if (_built.NoElev.Contains(n.Id)) { nNone++; none.Add(n.Id); rows.Add((new[] { n.Id, "표고 미입력", "-", n.Elev.ToString("0.00", CultureInfo.InvariantCulture) }, at, true)); }
                else if (from == "원지반") nSurf++; else nServer++;
            }
            tr.Commit();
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
            _glState.Text = $"{src} · 절점 {nAll:N0}개 — " + (dem ? $"해외 DEM {nAll - nNone:N0}" : $"원지반 {nSurf:N0} · 서버 {nServer:N0}") + (nNone > 0 ? $" · 표고 미입력 {nNone:N0}" : "") + (_p.UseCover ? $" · 토피 {_p.Depth:0.##} m 반영" : "");
            _glState.Foreground = nNone > 0 ? PipeUi.Warn : PipeUi.Accent;
        }
        if (rows.Count == 0)
        {
            // 이상이 없으면 목록을 안 띄운다(제목만)
            _rows.Children.Clear(); _pickedRow = null;
            _listTitle.Text = _built == null ? "ELV 분석" :$"ELV 분석 — 이상 해당 없음(절점 {nAll:N0}개)";
            return;
        }
        ListRows($"ELV 분석 — 이상 {rows.Count:N0}건(표고 미입력 {nNone:N0} · 단독 돌출 · 함몰 {nOdd:N0})",
            new[] { "절점", "이상 내용", "지반고 m", "절점 표고 m" }, new[] { 70.0, 250, 90, 100 }, rows, rows.Count, span: GlSpan);
    }

    /// <summary>④(홈) 목록 — 부른 사용량 엑셀의 시트 그대로.</summary>
    private void ShowUsageSheet()
    {
        var (hr, names) = NetImport.Header(_usageRows);
        int nc = Math.Min(names.Length, 8);
        var rows = _usageRows.Skip(hr + 1).Select(r => (Enumerable.Range(0, nc).Select(c => c < r.Length ? r[c] : "").ToArray(), new P2(0, 0), false)).ToList();
        ListRows($"{_usageFile} — {rows.Count:N0}줄", names.Take(nc).ToArray(), Enumerable.Repeat(110.0, nc).ToArray(), rows, rows.Count, span: 0);
    }

    private IEnumerable<RawMeter> DemPoints() => _p.Meters.Where(m => m.Layer == DemLayer).OrderBy(m => NetImport.Number(m.Key));
    private string DemTitle() { var d = DemPoints().ToList(); return $"수요점 — {d.Count:N0}개 · 수요 합 {d.Sum(m => m.Demand) * Cmd:N1} ㎥/d"; }

    /// <summary>④(관로설계) 목록 — 수요점 번호 · 수요량(칸에서 바로 고침).</summary>
    private void ShowDemandGrid()
    {
        _rows.Children.Clear();
        var d = DemPoints().ToList();
        _listTitle.Text = DemTitle();
        _dem.Load(new[] { "번호", "수요량 ㎥/d" }, 1, d.Select(m => new[] { m.Key, (m.Demand * Cmd).ToString("0.##", CultureInfo.InvariantCulture) }));
        _dem.Height = Math.Clamp(70 + d.Count * 24, 140, 560); _dem.MinWidth = 300;
        _rows.Children.Add(_dem);
        if (d.Count == 0) _rows.Children.Add(PipeUi.Note("해당 없음"));
    }

    /// <summary>수요점 생성 — 자리를 찍을 때마다 번호가 든 마커를 모형에 그린다.</summary>
    private void PickDemandMarks()
    {
        int next = (int)DemPoints().Select(m => NetImport.Number(m.Key)).DefaultIfEmpty(0).Max() + 1, n = 0, cut = 0, far = 0;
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
            }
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

    private void ShowIssues()
    {
        var sorted = _issues.OrderBy(i => i.Kind).ThenBy(i => i.Fixable ? 0 : 1).ToList();      // 종류 안에서는 고칠 수 있는 것 먼저(«곁을 지남 — 확인»은 뒤로)
        // ★[JACK 1208 «독립 관로는 관 객체별이 아니라 그 독립 관로 그룹으로 뜨고 · 목록에서 펼쳐서 볼 수 있게 · 안 펼치고 누르면 그 안의 관이 다 깜박이고 뷰에서는 다 선택된 것으로»]
        //   줄 = 보통 오류 한 건 · 독립 관로 덩어리 한 줄(Members) · 펼친 덩어리의 관 한 줄(Child)
        var rowsOf = new List<(NetIssue Iss, List<NetIssue>? Members, bool Child)>();
        var seen = new HashSet<int>();
        foreach (var i in sorted)
        {
            if (i.Kind != NetCheck.Isolated || i.Group < 0) { rowsOf.Add((i, null, false)); continue; }
            if (!seen.Add(i.Group)) continue;
            var mem = sorted.Where(q => q.Kind == NetCheck.Isolated && q.Group == i.Group).OrderBy(q => q.Pipe).ToList();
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
            if (r.Members is { } mem)
                return new[] { no, (_openGroups.Contains(GroupKey(mem)) ? "▾ " : "▸ ") + NameOf(i.Kind), $"관로 {mem.Count:N0}개", "-", layer,
                    $"독립 관로 — 관로 {mem.Count:N0}개 · {mem.Sum(m => PtsOf(m.Pipe) != null ? _raw.Pipes[m.Pipe].Length : 0):0.0} m" + (i.Fixable ? "" : " · 타 관로와 엇갈림"), i.Fixable ? "자동" : "확인" };
            return new[] { no, NameOf(i), No(i.Pipe), No(i.Other), layer, i.Text, OneByOne(i) ? "" : i.Fixable ? "자동" : "확인" };
        }
        ListRows($"검증 목록 — {tops:N0}건", new[] { "No.", "종류", "대상 관", "원인 관", "묶음", "설명", "보정" }, new[] { 40.0, 86, 60, 60, 70, 250, 128 },
            rowsOf.Select(r => (Cells(r), r.Iss.At, !r.Iss.Fixable)).ToList(), rowsOf.Count,
            span: IssueSpan,
            cell: (k, c) =>
            {
                if (k < 0 || k >= rowsOf.Count) return null;
                var r = rowsOf[k];
                if (r.Members is { } mem) return c == 1 ? () => { string key = GroupKey(mem); if (!_openGroups.Remove(key)) _openGroups.Add(key); ShowIssues(); } : null;      // ▸ ▾ = 펼치기 · 접기
                if (c is not (2 or 3)) return null;
                int idx = c == 2 ? list[k].Pipe : list[k].Other;
                var at = list[k].At;
                return idx >= 0 && idx < _raw.Pipes.Count ? () => GoPipe(idx, at) : null;
            },
            click: k => k >= 0 && k < rowsOf.Count && rowsOf[k].Members is { } mem ? () => GoGroup(mem.Select(m => PtsOf(m.Pipe)).Where(q => q != null).Select(q => q!).ToList()) : null,
            pipe: k => k >= 0 && k < list.Count && list[k].Pipe >= 0 && list[k].Pipe < _raw.Pipes.Count ? _raw.Pipes[list[k].Pipe].Pts : null,
            fit: k => k >= 0 && k < list.Count ? IssueFit(list[k]) : null,
            tail: k =>
            {
                if (k < 0 || k >= list.Count || rowsOf[k].Child || rowsOf[k].Members != null || !OneByOne(list[k])) return null;
                var iss = list[k];
                var pre = new Button { Content = "미리보기", Height = 22, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(4, 0, 4, 0), FontSize = 11, ToolTip = "마우스를 올리면 뷰에 고치는 모습이 움직이는 그림으로 — 끝이 붙을 자리로 움직이고 · 나누는 자리에 흰 점 · 지워질 관은 분홍으로 사라짐" };
                var fix = new Button { Content = "보정", Height = 22, Padding = new Thickness(7, 0, 7, 0), FontSize = 11, ToolTip = "이 줄만 고침" };
                pre.MouseEnter += (_, _) => Soft(() =>
                {
                    _preview = DiffNear(iss); Picture();
                    // 옮기는 거리가 작으면 그만큼 더 가까이(움직임이 보이게 — 실측 1.7 cm 짜리도) · 고리 표시는 없이(고치는 자리를 가림)
                    double far = _preview.Shifts.Count == 0 ? 0 : _preview.Shifts.Max(s => RawPipe.DistPublic(s.From, s.To));
                    _view.FocusAt(iss.At, far > 0 ? Math.Clamp(far * 10, 0.2, IssueSpan) : IssueSpan);
                    _view.Play();
                });
                pre.MouseLeave += (_, _) => { if (_preview != null) { _preview = null; Picture(); _view.Play(); } };
                fix.Click += (_, e) => { e.Handled = true; Safe(() => FixOne(iss)); };
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(pre); sp.Children.Add(fix);
                return sp;
            });
    }

    /// <summary>
    /// ★[JACK 1208 «미세한 게 나오면 그 크기에 맞춰서 줌» · 녹화로 본 프로그램: 줄을 누르면 그 객체 크기에 맞춰 확대(길이 0.01 m 관도 화면 가득)]
    /// 검증 줄을 눌렀을 때 볼 자리 · 반경(m): 벌어진 끝 = 그 틈의 6배 · 길이 0 = 그 관 길이의 6배 · 안 나뉨 = 2 m · 그 밖(겹침 · 독립 관로 · 관경 없음 …) = 그 관이 다 들어오게.
    /// 가장 가까이 = 0.15 m(그보다 가까우면 선 하나만 보여 어디인지 모른다).
    /// </summary>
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
            case NetCheck.Unsplit: return (iss.At, 2);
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
        bool whole = iss.Kind is NetCheck.Gap or NetCheck.Unsplit;
        (Dictionary<string, RawPipe> Before, RawNet After) c;
        if (whole)
        {
            var stored = _p.ToRaw();
            var copy = new RawNet { NextUid = stored.NextUid };
            copy.Pipes.AddRange(stored.Pipes.Select(CloneP)); copy.Meters.AddRange(stored.Meters); copy.Roads.AddRange(stored.Roads); copy.Sources.AddRange(stored.Sources);
            if (iss.Kind == NetCheck.Gap) NetRepair.FixGapAt(copy, _p.Options, iss.At); else NetRepair.SplitTouchedAt(copy, _p.Options, iss.At);
            c = (stored.Pipes.ToDictionary(q => q.Uid, q => q), copy);
        }
        else if (!_fixCache.TryGetValue(iss.Kind, out c))
        {
            var stored = _p.ToRaw();
            var before = stored.Pipes.ToDictionary(q => q.Uid, q => q);
            var copy = new RawNet { NextUid = stored.NextUid };
            copy.Pipes.AddRange(stored.Pipes.Select(CloneP)); copy.Meters.AddRange(stored.Meters); copy.Roads.AddRange(stored.Roads); copy.Sources.AddRange(stored.Sources);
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
        // 분할오류(스냅은 됐는데 안 나뉨): 끝이 닿아 있는 원인 관을 셋째 색으로
        if (iss.Kind == NetCheck.Unsplit && iss.Other >= 0 && iss.Other < _raw.Pipes.Count && _raw.Pipes[iss.Other].Pts.Count >= 2) third.Add(_raw.Pipes[iss.Other].Pts);
        foreach (var (uid, pts) in moved)
        {
            var old = c.Before[uid].Pts;
            int diff = -1, nDiff = 0;
            if (old.Count == pts.Count) for (int k = 0; k < pts.Count; k++) if (RawPipe.DistPublic(old[k], pts[k]) > 1e-9) { diff = k; nDiff++; }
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
                NetCheck.Unsplit => ticks.Count > 0 ? "분할오류 — 원인 관로(주황) 끝점 접촉 위치(흰 점)에서 대상 관로 분할" : "분할오류 — 접촉 위치에서 관로 분할",
                NetCheck.Duplicate => $"중복 — 분홍 관로 {gone.Count:N0}개 삭제(동일 위치 1개 유지)",
                NetCheck.ShortPipe => $"길이 0 — 분홍 관로 {gone.Count:N0}개 삭제",
                _ => NameOf(iss.Kind) + " 보정",
            };
        return new FixDiff(gone, neo, moved, c.After.NextUid, shifts, halves, ticks, cap, third);
    }

    /// <summary>이 줄만 고친다 — 미리보기에서 보인 그대로.</summary>
    private void FixOne(NetIssue iss)
    {
        var d = DiffNear(iss);
        if (d.Gone.Count + d.Neo.Count + d.Moved.Count == 0) { Say("보정 불가 — 사유: 보정 대상 해당 없음", true); return; }
        _undo = _p.Pipes.Select(CloneP).ToList();
        var goneIds = new HashSet<string>(d.Gone.Select(q => q.Uid));
        _p.Pipes.RemoveAll(q => q.Uid.Length > 0 && goneIds.Contains(q.Uid));
        foreach (var (uid, pts) in d.Moved) { var q = _p.Pipes.FirstOrDefault(x => x.Uid == uid); if (q != null) q.Pts = pts.ToList(); }
        _p.Pipes.AddRange(d.Neo.Select(CloneP));
        _p.NextUid = Math.Max(_p.NextUid, d.NextUid);
        _preview = null;
        Rebuild(); Check(); ShowIssues();
        Say($"보정 완료 · {NameOf(iss)} 1건" + (_issues.Count > 0 ? $" · 잔여 {_issues.Count:N0}건" : " · 잔여 오류 해당 없음"));
    }

    private Button MapApplyBtn()
    {
        var bt = B("적용", "고른 칸으로 다시 읽음", Remap);
        if (_mapMark.Parent is Panel old) old.Children.Remove(_mapMark);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(_mapMark); sp.Children.Add(new TextBlock { Text = "적용", VerticalAlignment = VerticalAlignment.Center });
        bt.Content = sp;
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
