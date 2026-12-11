using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using DH.Grading.Civil;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(DH.Pipe.Civil.PipeApp))]
[assembly: CommandClass(typeof(DH.Pipe.Civil.Commands.PipeCommands))]
[assembly: CommandClass(typeof(DH.Pipe.Civil.SelfTest))]
[assembly: CommandClass(typeof(DH.Pipe.Civil.SelfBench))]

namespace DH.Pipe.Civil;

/// <summary>애드인 시작 · 리본 탭 «DH 관로». 틀은 부지정지 RibbonApp 방식(시작 도중이 아니라 한가할 때 만들고 · 작업공간이 바뀌면 다시).</summary>
public sealed class PipeApp : IExtensionApplication
{
    internal const string TabId = "DH_PIPE_TAB";
    private const string TabTitle = "DH 관로";

    public void Initialize()
    {
        try { PipeLog.Line($"=== {PipeSettings.ProductName} {PipeSettings.Version} 시작{(PipeLog.Headless ? " (화면 없음)" : "")}"); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        if (PipeLog.Headless) return;
        try
        {
            PlanDecoWindow.Hook();
            EpaMode.Init();
            EpaBackground.Leftover();      // 지난번 EPANET 모드의 바탕색이 남았으면 되돌림 · 캐드 닫기 / 도면 바꾸기 때 바탕색을 맞춤
            if (ComponentManager.Ribbon != null) BuildRibbon();
            else AcadApp.Idle += OnIdleBuild;
            AcadApp.SystemVariableChanged += OnSysVar;
            // 리본을 닫았다 다시 열면(RIBBONCLOSE → RIBBON) 코드로 만든 탭이 사라질 수 있다 → 리본 부품이 새로 생길 때 한 번 더 본다
            ComponentManager.ItemInitialized += (_, _) =>
            {
                try { if (ComponentManager.Ribbon != null && ComponentManager.Ribbon.FindTab(TabId) == null) { AcadApp.Idle -= OnIdleBuild; AcadApp.Idle += OnIdleBuild; } }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            };
        }
        catch (System.Exception ex) { PipeLog.Line("[리본] " + ex); }
    }

    public void Terminate() { }

    private void OnIdleBuild(object? s, EventArgs e)
    {
        if (ComponentManager.Ribbon == null) return;
        AcadApp.Idle -= OnIdleBuild;
        BuildRibbon();
    }

    private void OnSysVar(object s, Autodesk.AutoCAD.ApplicationServices.SystemVariableChangedEventArgs e)
    {
        // 작업공간을 바꾸면 리본이 다시 짜이면서 코드로 만든 탭이 사라진다 → 다음 한가할 때 다시
        if (!string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase)) return;
        AcadApp.Idle -= OnIdleBuild;
        AcadApp.Idle += OnIdleBuild;
    }

    /// <summary>
    /// 단계마다 리본에 보일 단추 — (리본 글 · 도킹 창의 단추 이름 · 그림 · 설명).
    /// 리본 단추는 도킹 창을 열고 그 창의 같은 단추를 누른다 — 값은 창의 칸에서 읽고 명령줄은 묻지 않는다(JACK 1130).
    /// </summary>
    private static readonly (string Text, string Fire, string Glyph, string Tip)[][] StageButtons =
    {
        new[]
        {
            ("원지반\n가져오기", "원지반 가져오기", "groundin", "부지정지의 원지반 가져오기 창을 엽니다."),
            ("수치지도", "수치지도", "dxf", "부지정지 — 수치지도(DXF)로 원지반을 만듭니다."),
        },
        new[]
        {
            ("지장물\n창", "", "panel", "지장물 창을 엽니다: SHP 가져오기 · 그리기 · 고르기 · 목록."),
            ("SHP\n가져오기", "SHP 가져오기", "shp", "지하시설물 선(SHP)을 평면에 그리고 노선과 만나는 곳마다 지장물로. 파일 · 칸은 지장물 창에서 고릅니다."),
            ("지장물\n그리기", "지장물 그리기", "obstdraw", "평면에 지장물 선을 그립니다(점 찍기 · Enter 로 끝)."),
            ("지장물\n고르기", "지장물 선 고르기", "obstsel", "도면의 지하시설물 선을 고르면 노선과 만나는 곳마다 지장물이 됩니다."),
            ("지장물\n찍기", "지장물 찍기", "obst", "노선 위 한 자리를 찍어 지장물 하나를 넣습니다."),
        },
        new[]
        {
            ("평면\n창", "", "panel", "평면 창을 엽니다: 계획노선 · 측점 · 곡관 · 분기 · 밸브 · 포장 구역 · 매개변수."),
            ("노선\n그리기", "노선 그리기", "routedraw", "평면에 점을 찍어 계획노선을 바로 그립니다(Enter 로 끝). 이름 · 관 · 곡관 방식은 평면 창의 칸에서."),
            ("폴리선\n→ 노선", "폴리선으로 노선 만들기", "pl2route", "그려 둔 폴리선을 고르면 노선(Civil 선형)이 됩니다."),
            ("관\n바꾸기", "관 바꾸기 — 구간", "pipe", "두 점을 찍은 구간의 관종 · 관경을 창의 값으로 바꿉니다."),
            ("측점\n더하기", "측점 더하기", "station", "꼭 단면을 볼 자리를 측점으로 더합니다."),
            ("굽은 점\n옮기기", "굽은 점 옮기기", "ipmove", "굽은 점 가까이 찍고 새 자리를 찍습니다."),
            ("굽은 점\n더하기", "굽은 점 더하기", "ipadd", "새 굽은 점 자리를 찍습니다."),
            ("굽은 점\n빼기", "굽은 점 빼기", "ipdel", "뺄 굽은 점 가까이 찍습니다."),
            ("분기\n넣기", "분기 넣기", "branch", "분기(T자) 자리를 찍습니다. 노선의 어느 쪽에 찍었는지가 분기 방향입니다."),
            ("밸브\n넣기", "밸브 넣기", "valve", "창에서 고른 종류의 밸브 자리를 평면에서 찍습니다."),
            ("포장\n구역", "포장 구역 넣기", "pave", "닫힌 폴리선을 포장 구역으로, 선을 연석으로 정합니다."),
        },
        new[]
        {
            ("처음\n종단", "처음 종단", "profile", "토피 띠 안에서 꺾임이 가장 적은 종단을 만듭니다."),
            ("가이드안", "가이드안 만들기", "guide", "공기밸브 · 이토밸브 · 제수밸브 · 소화전 자리를 제안합니다."),
            ("종단\n도면", "종단도면 그리기", "profsheet", "2D 종단면도를 그립니다."),
        },
        new[]
        {
            ("구간\n더하기", "구간 더하기", "method", "두 점을 찍은 구간을 창에서 고른 방식으로 정합니다."),
            ("횡단도", "횡단도 그리기", "xsec", "측점마다 단면과 토적표를 A1 장에 그립니다."),
        },
        new[]
        {
            ("토적표\n엑셀", "토적표 엑셀", "xlsx", "토적표 · 토공 집계 · 공법 구간 · 관 · 부속 · 지장물을 엑셀로 냅니다."),
            ("3D\n모형", "3D 모형", "cube", "터파기 · 관 · 케이싱 · 수직구 · 흙막이를 3D 로 만듭니다."),
        },
        new[]
        {
            ("도면화\n작성", "작성하기", "profsheet", "배치탭에 납품 도면 꼴로 만듭니다. 값은 창의 칸에서."),
        },
        System.Array.Empty<(string, string, string, string)>(),
    };

    private static RibbonCombo? _stageCombo;

    private static void BuildRibbon()
    {
        try
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null || ribbon.FindTab(TabId) != null) return;
            var tab = new RibbonTab { Title = TabTitle, Id = TabId };
            ribbon.Tabs.Add(tab);

            // ★[JACK 1130 «드롭박스 다 없애 · 심플하게 · 단추 하나에 도킹 창 하나»] 원지반 · 평면도 · 종평면도 — 기능 · 매개변수는 각 창 안에 있다
            // ★[JACK 1203 «노선계획 카테고리(원지반 작성 · 위성지도 켜기/끄기 · 관망해석) · 실시설계 카테고리(평면도 · 종평면도 · 현황 · 횡단면도)»]
            Panel(tab, "노선계획",
                GroundSplit(),
                _bSat = Btn("위성지도\n켜기", "DHPIPESAT", "원지반의 범위에 위성지도를 깔고, 다시 누르면 지웁니다.", "sat"));
            // ★[JACK 1211 «관망해석이 관로설계의 신설관 수리검토를 눌러야 뜨는데 홈탭으로 옮기고 이름을 관망해석이라고»] 그 단추는 홈으로 감(AddEpaHome) — 명령 DHPIPENET 은 그대로
            Panel(tab, "실시설계",
                _bPlan = WinBtn("평면도", PipeStage.Plan, "route", "평면도 창을 엽니다: 계획노선 · 측점 · 굽은 점 · 분기 · 밸브 자리 · 포장 구역 · 매개변수."),
                _bProf = WinBtn("종평면도", PipeStage.Prof, "profsheet", "종평면도 창을 엽니다: 종단(토피) · 수평 · 수직곡관 라벨 · 밸브 자리 · 종평면도 그리기 · 매개변수."),
                _bExist = WinBtn("현황", PipeStage.Exist, "zone", "현황 창을 엽니다: 기존 시설물(포장 · 보도 · 연석 · 측구 · 석축 · 옹벽 · 담장)을 평면에 그리거나 있는 선을 지정."),
                _bXsec = WinBtn("횡단면도", PipeStage.Xsec, "xsec", "횡단면도 창을 엽니다: 구간 공법 · 터파기 설정 · 단면 미리보기 · 횡단면도 그리기 · 토적표."));
            Panel(tab, "정보",
                Btn("정보", "DHPIPEABOUT", PipeSettings.ProductName + " " + PipeSettings.Version, "info"));
            // ★[JACK 1203 «DH 설계 — 부지설계 · 관로설계 · 맨 뒤에 홈»] 리본에는 «DH 설계» 하나 — 홈에서 [관로설계]를 눌러야 이 단추들이 보인다
            DH.Grading.Civil.DhHome.Attach(tab);
            AddEpaHome();
            UpdateStages(true);
            if (!_stageHooked) { _stageHooked = true; AcadApp.Idle += (_, _) => UpdateStages(); }
            PipeLog.Line("[리본] 탭 만듦");
        }
        catch (System.Exception ex) { PipeLog.Line("[리본] 실패 — " + ex); }
    }

    private static RibbonItem? StageItem(RibbonCombo combo, int stage)
    {
        foreach (var it in combo.Items) if (it is RibbonButton rb && rb.Tag is int t && t == stage) return rb;
        return null;
    }

    private static void OnStage()
    {
        try
        {
            var tab = ComponentManager.Ribbon?.FindTab(TabId);
            if (tab == null) return;
            if (_stageCombo != null && StageItem(_stageCombo, PipeStage.Current) is { } item && !ReferenceEquals(_stageCombo.Current, item))
                _stageCombo.Current = item;
            while (tab.Panels.Count > 1) tab.Panels.RemoveAt(tab.Panels.Count - 1);
            StagePanels(tab);
        }
        catch (System.Exception ex) { PipeLog.Line("[리본] 단계 바꿈 — " + ex.Message); }
    }

    /// <summary>드롭박스 뒤의 칸: 지금 단계의 단추들 + 늘 있는 «창».</summary>
    private static void StagePanels(RibbonTab tab)
    {
        int st = PipeStage.Current;
        var list = StageButtons[Math.Clamp(st, 0, StageButtons.Length - 1)];
        if (list.Length > 0)
        {
            var src = new RibbonPanelSource { Title = PipeStage.Short[st] };
            foreach (var (text, fire, glyph, tip) in list) src.Items.Add(FireBtn(text.Replace("\n", "\n"), fire, tip, glyph));
            tab.Panels.Add(new RibbonPanel { Source = src });
        }
        Panel(tab, "창",
            Btn("관로\n창", "DHPIPE", "오른쪽에 «DH 관로» 창을 엽니다. 단계마다 그 단계의 칸 · 단추가 보입니다.", "panel"),
            Btn("정보", "DHPIPEABOUT", PipeSettings.ProductName + " " + PipeSettings.Version, "info"));
    }

    /// <summary>그 창 하나를 여는 리본 단추.</summary>
    // ★[JACK 1203 «각 단계별로 수행하지 않으면 다음 단계는 비활성화 단추가 되게»] 앞 단계를 해야 다음 단추가 켜진다:
    //   평면도 = 원지반(지표면)이 있어야 · 종평면도 / 현황 = 노선이 있어야 · 횡단면도 = 종단이 있어야. 원지반 · 관망해석은 늘 켜짐(관망해석은 건너뛸 수 있는 단계).
    private static RibbonButton? _bPlan, _bProf, _bExist, _bXsec, _bSat, _bGround;
    private static bool _stageHooked;
    private static DateTime _stageAt = DateTime.MinValue;
    private static string _stageKey = "";

    /// <summary>지금 도면의 진행 상태로 단계 단추를 켜고 끈다(2초에 한 번 · 바뀌었을 때만 손댄다).</summary>
    /// <summary>열려 있는 설계 도킹 창(평면도 · 종평면도 · 현황 · 횡단면도 · 원지반 …)을 닫는다 — EPANET 모드로 들어갈 때.</summary>
    internal static void CloseDesignDocks()
    {
        try
        {
            if (AppDomain.CurrentDomain.GetData("DH.Dock.All") is System.Collections.IEnumerable all)
                foreach (object o in all.Cast<object>().ToList())
                    if (o is Autodesk.AutoCAD.Windows.PaletteSet ps) try { if (ps.Visible) ps.Visible = false; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[리본] 설계 창 닫기 — " + ex.Message); }
    }

    internal static void UpdateStages(bool force = false)
    {
        try
        {
            if (PipeLog.Headless || _bPlan == null) return;
            if (!force && (DateTime.UtcNow - _stageAt).TotalSeconds < 2) return;
            _stageAt = DateTime.UtcNow;
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            bool surf = false, route = false, prof = false, sat = false;
            if (doc != null)
            {
                string busy = "";
                try { busy = doc.CommandInProgress ?? ""; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                if (busy.Length > 0 && !force) return;      // 명령이 도는 중에는 도면을 안 읽는다
                using (doc.LockDocument())
                {
                    try { surf = RouteBuilder.Surfaces(doc.Database).Count > 0; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    try { var all = PipeStore.All(doc.Database); route = all.Count > 0; prof = all.Any(r => r.PipeProfileHandle.Length > 0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    try { sat = Commands.PipeCommands.HasBasemap(doc.Database); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
            }
            // ★[JACK 1204 «같은 도면 안에서 도면 모드와 EPANET 모드를 나누고 싶다 — 관망해석 모드에서는 순수하게 관망해석만»] EPANET 모드 동안에는 설계 단추를 잠근다
            bool epa = false;
            try { epa = doc != null && EpaMode.Of(doc) != null; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            string key = (surf ? "S" : "-") + (route ? "R" : "-") + (prof ? "P" : "-") + (sat ? "M" : "-") + (epa ? "E" : "-");
            if (key == _stageKey && !force) return;
            _stageKey = key;
            void Set(RibbonButton? b, bool on, string need)
            {
                if (b == null) return;
                if (b.IsEnabled != on) b.IsEnabled = on;
                if (b.ToolTip is RibbonToolTip tip)
                {
                    string mark = "\n\n먼저: ";
                    string body = tip.Content as string ?? "";
                    int cut = body.IndexOf(mark, StringComparison.Ordinal);
                    if (cut >= 0) body = body[..cut];
                    tip.Content = on ? body : body + mark + need;
                }
            }
            // 위성지도 단추: 깔려 있으면 «끄기» · 없으면 «켜기»
            if (_bSat != null) { string t = sat ? "위성지도\n끄기" : "위성지도\n켜기"; if (_bSat.Text != t) _bSat.Text = t; }
            Set(_bPlan, surf || route, "원지반(지표면) 만들기 — [원지반 작성]");
            Set(_bProf, route, "노선 만들기 — [평면도]");
            Set(_bExist, route, "노선 만들기 — [평면도]");
            Set(_bXsec, prof, "종단 만들기 — [종평면도]");
            const string leave = "EPANET 모드 끄기 — EPANET 탭의 [EPANET 모드 끄기]";
            Set(_bGround, !epa, leave); Set(_bSat, !epa, leave);
            if (epa) { Set(_bPlan, false, leave); Set(_bProf, false, leave); Set(_bExist, false, leave); Set(_bXsec, false, leave); }
        }
        catch (System.Exception ex) { PipeLog.Line("[리본] 단계 단추 — " + ex.Message); }
    }

    private static RibbonButton WinBtn(string text, int stage, string glyph, string tip)
        => new()
        {
            Text = text, ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph(glyph, 32), Image = PipeIcons.Glyph(glyph, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = "DH 관로 " + text, Content = tip, IsHelpEnabled = false },
            CommandHandler = new WinRelay(stage), CommandParameter = text,
        };

    private sealed class WinRelay(int stage) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            try { PipeStage.Set(stage); PipePalette.ShowWindow(stage); }
            catch (System.Exception ex) { PipeLog.Line("[리본] 창 " + stage + " — " + ex.Message); }
        }
    }

    private static void Panel(RibbonTab tab, string title, params RibbonButton[] buttons)
    {
        var src = new RibbonPanelSource { Title = title };
        foreach (var b in buttons) src.Items.Add(b);
        tab.Panels.Add(new RibbonPanel { Source = src });
    }

    /// <summary>도킹 창을 열고 그 창의 같은 이름 단추를 누르는 리본 단추.</summary>
    private static RibbonButton FireBtn(string text, string fire, string tip, string glyph)
        => new()
        {
            Text = text, ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph(glyph, 32), Image = PipeIcons.Glyph(glyph, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = text.Replace("\n", " "), Content = tip + "\n값은 «DH 관로» 창의 칸에서 읽습니다.", IsHelpEnabled = false },
            CommandHandler = new FireRelay(fire), CommandParameter = text,
        };

    private sealed class FireRelay(string fire) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            // 평면 · 지장물 단계의 단추는 그 단계의 따로 뜨는 창을 열고 그 창의 단추를 누른다(이름이 비면 창만 연다)
            try
            {
                int st = PipeStage.Current;
                PipePalette.ShowFor(st);
                if (fire.Length > 0) PipePalette.Fire(fire, st == PipeStage.Plan || st == PipeStage.Obst ? st : -1);
            }
            catch (System.Exception ex) { PipeLog.Line("[리본] " + fire + " — " + ex.Message); }
        }
    }

    /// <summary>
    /// ★[JACK 1203 «원지반을 스플릿 버튼으로 — 하나는 원지반 가져오기 · 하나는 원지반 수정»] 위쪽을 누르면 가져오기, 아래 화살표로 수정을 고른다.
    /// 스플릿 단추는 제 그림을 따로 줘야 한다(목록 항목의 그림을 물려받지 않는다 — 부지정지에서 데인 자리).
    /// </summary>
    private static RibbonButton GroundSplit()
    {
        var get = Btn("원지반\n가져오기", "DHGROUNDPANEL", "원지반 가져오기 창을 엽니다: 수치지도 DXF · 서버에서 가져오기 · 등고선으로 작성 · 측량도 보정.", "ground");
        var cut = Btn("노선으로\n자르기", "DHPIPEGROUNDTRIM", "선(폴리선 · 선 · 선형)을 여러 개 고르고 Enter → 폭을 넣으면 그 띠만 남기고 원지반을 지웁니다. 가리는 것이 아니라 자료를 실제로 줄입니다(노선을 만들기 전에).", "groundcut");
        var sp = new RibbonSplitButton
        {
            Text = "원지반\n작성", ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph("ground", 32), Image = PipeIcons.Glyph("ground", 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            IsSplit = true, IsSynchronizedWithCurrentItem = false, ListStyle = RibbonSplitButtonListStyle.List,
            ToolTip = new RibbonToolTip { Title = "원지반 작성", Content = "원지반 가져오기 — 지형을 불러와 원지반을 만듭니다.\n노선으로 자르기 — 노선 둘레의 띠만 남기고 줄입니다.\n아래 화살표를 눌러 고릅니다.", IsHelpEnabled = false },
        };
        sp.Items.Add(get); sp.Items.Add(cut);
        sp.Current = get;
        _bGround = sp;
        return sp;
    }

    /// <summary>
    /// ★[JACK 1203 «홈 카테고리에 EPANET 기능만 사용하는 사람을 위해»] 홈 화면(부지설계 · 관로설계) 옆에 [EPANET] — 관로가 제 단추를 더한다(홈 화면 코드는 안 건드림).
    /// </summary>
    private static void AddEpaHome()
    {
        try
        {
            var home = ComponentManager.Ribbon?.FindTab(DH.Grading.Civil.DhHome.HomeTabId);
            var src = home?.Panels.FirstOrDefault()?.Source;
            if (src == null) return;
            // ★[JACK 1211 «홈탭으로 옮기고 이름을 관망해석이라고 해서 새로 만들고 기존 홈탭의 EPANET 은 없애 — EPANET 모드는 안 쓸 거야.
            //   그냥 버리긴 아까우니까 코드로만 간직하고 이번 설계에선 없애»] 홈의 단추 = «관망해석»(작성기 DHPIPENET).
            //   EPANET 모드(DHEPAHOME · EpaMode)는 코드 · 명령만 남기고 단추를 없앴다.
            foreach (var it in src.Items) if (it.Id == "DH_HOME_NET") return;
            src.Items.Add(new RibbonSeparator { SeparatorStyle = RibbonSeparatorStyle.Spacer });
            var b = Btn("관망해석", "DHPIPENET", "관망해석 작성기를 엽니다: 관 불러오기 · 검증 · 지반고 · 사용량 · [INP 생성] → EPANET 으로 해석(결과는 도면에).", "epanet");
            b.Id = "DH_HOME_NET"; b.MinWidth = 64;
            src.Items.Add(b);
        }
        catch (System.Exception ex) { PipeLog.Line("[홈] EPANET 단추 — " + ex.Message); }
    }

    private static RibbonButton Btn(string text, string command, string tip, string glyph)
        => new()
        {
            Text = text, ShowText = true, ShowImage = true, LargeImage = PipeIcons.Glyph(glyph, 32), Image = PipeIcons.Glyph(glyph, 16),
            Size = RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
            ToolTip = new RibbonToolTip { Title = text.Replace("\n", " ") + $" ({command})", Content = tip, IsHelpEnabled = false },
            CommandHandler = new Relay(command), CommandParameter = command,
        };

    /// <summary>리본 단추 → 명령. 앞에 ESC 두 번을 붙여 돌던 명령을 끊는다.</summary>
    private sealed class Relay(string command) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            doc?.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
        }
    }
}
