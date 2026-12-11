using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.AutoCAD.Windows;
using DH.Grading.Civil;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1204 «도킹 팝업에서 EPANET 을 구동해서 도킹 팝업창과 캐드 모형탭을 연동»] 원본 EPANET 2.2(Epanet2w.exe · 32비트 Delphi)을 도킹 창 자리에 띄운다.
///   시험 1 ~ 5판(시험_EPANET도킹\자문요청_EPANET도킹_클릭안됨.md)에서 잰 것:
///   · 자식 창(SetParent) · 캐드에 딸린 창(GWLP_HWNDPARENT = 캐드)으로 엮으면 EPANET 이 클릭을 못 받는다(1 ~ 3판)
///   · 엮지 않은 독립 창을 도킹 자리에 겹쳐 두고(0.1초마다 자리 맞춤) 캐드 · EPANET 이 앞일 때만 맨 위(topmost) → 클릭이 된다(4판)
///   · 그때 EPANET 의 대화 · 알림 창(Run Status …)이 맨 위 주 창 뒤에 숨어 EPANET 을 잠갔다 → 그 창들도 맨 위로(5판 — JACK «5판 잘됨»)
///   · 캐드가 어떻게 꺼지든 EPANET 도 꺼지게 작업 묶음(Job · KILL_ON_JOB_CLOSE)
///   연동: EPANET 에서 고른 것 = 속성 창(Property Editor) 제목 «Junction 11» 읽기 · 도면에서 고른 것 → EPANET 찾기 창(Map Finder) 조작 ·
///   EPANET 해석 = 이 EPANET 전용 TEMP 폴더의 임시 INP · 이진 결과 파일(Run 마다 새 이름 — Fmain.RunSimulation) 지켜보기.
///   검토(1204) 반영: 전용 TEMP · APPDATA(다른 EPANET 과 임시 파일 · 설정이 안 섞임) · 보낸 관망 표식이 맞는 해석만 · 창 다루기는 비동기(캐드가 안 멈춤) ·
///   닫기는 EPANET 이 실제로 꺼질 때까지 따라감 · 찾기 단추는 WM_COMMAND(BN_CLICKED).
/// </summary>
internal static class EpaDock
{
    private static PaletteSet? _ps;
    private static Host? _host;

    /// <summary>
    /// EPANET 실행 파일 — 묶음의 Contents\Epanet\EPANET2.2\(2027 은 한 칸 위).
    /// ★[JACK 1204 «EPANET 커스텀 · 무료로 · 실시간 연동»] 커스텀 판(Epanet2w_DH.exe — 원본 2.2 화면을 Lazarus 로 옮기고 캐드 통로를 넣은 것)이 있으면 그것을, 없으면 원본(Epanet2w.exe).
    /// </summary>
    internal static string ExePath()
    {
        string dir = Path.GetDirectoryName(typeof(EpaDock).Assembly.Location) ?? "";
        foreach (string exe in new[] { "Epanet2w_DH.exe", "Epanet2w.exe" })
        {
            if (_customBroken && IsCustom(exe)) continue;
            foreach (string p in new[] { Path.Combine(dir, "Epanet", "EPANET2.2", exe), Path.Combine(dir, "..", "Epanet", "EPANET2.2", exe) })
                if (File.Exists(p)) return Path.GetFullPath(p);
        }
        return Path.Combine(dir, "Epanet", "EPANET2.2", "Epanet2w.exe");
    }

    /// <summary>
    /// ★[dh-suite README «아직 안 한 것» — 1204] 커스텀 EPANET(Epanet2w_DH.exe · 코드 서명 없음)이 이 PC 에서 안 뜨면(백신 · Smart App Control 이 막음 ·
    ///   켜지자마자 꺼짐) 이 캐드가 꺼질 때까지 원본(Epanet2w.exe)을 쓴다 — 연동은 원본 방식(다시 열기 · 찾기 창 · 임시 파일 지켜보기)으로.
    /// </summary>
    private static bool _customBroken;

    /// <summary>커스텀 EPANET(캐드 통로 있음)인가.</summary>
    internal static bool IsCustom(string exe) => Path.GetFileName(exe).Equals("Epanet2w_DH.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>도킹 창을 열고 그 INP 를 EPANET 으로 연다(이미 다른 파일이 열려 있으면 닫고 — 저장 물음은 EPANET 이 묻는다).</summary>
    internal static void Open(string inpPath)
    {
        if (PipeLog.Headless) return;
        if (_ps == null)
        {
            _host = new Host();
            _ps = new PaletteSet("EPANET", new Guid("3B7F2C1A-6D4E-4F8B-9A21-5C3E7D9B1E44"))
            {
                Style = PaletteSetStyles.ShowAutoHideButton | PaletteSetStyles.ShowCloseButton | PaletteSetStyles.Snappable,
                DockEnabled = DockSides.Left | DockSides.Right,
                MinimumSize = new System.Drawing.Size(480, 400),
            };
            _ps.AddVisual("EPANET", _host);
            // ★[재검토 1204 높음] 숨김은 닫기가 아니다 — 다른 DH 도킹 창(평면도 · 종평면도 …)을 열면 DhDock 이 이 창을 숨기는데, 그때 EPANET 을 닫으면
            //   «설계 평면선 고치기 → 다시 보내기» 흐름이 끊긴다 → EPANET 은 숨기기만(자리 맞춤이 감춤) · 다시 보이기 = DHEPADOCKSHOW · 캐드가 끝나면 작업 묶음이 끔
            _ps.StateChanged += (_, _) => _host?.Track();
            AcadApp.BeginQuit += (_, _) => _host?.Quitting();
            // ★[JACK 1205 «홈으로 돌아가서 EPANET모드 눌렀는데 여전히 도킹창에 기존EPANET이 남아있어»] 도면이 바뀌면 곧바로 — 도킹 = 다른 도면에서 숨김 · 그 도면에서 다시 보임 · 분리 = 상태 글만
            AcadApp.DocumentManager.DocumentActivated += (_, _) => _host?.DocChanged();
            // 화면을 둘로 — 처음에는 캐드 창 폭의 약 45 %(그 뒤는 JACK 이 끌어 바꾼 폭을 캐드가 기억)
            try { var r = AcadApp.MainWindow.DeviceIndependentSize; _ps.Size = new System.Drawing.Size((int)Math.Clamp(r.Width * 0.45, 600, 2200), (int)Math.Max(600, r.Height - 200)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        DhDock.ShowRight(_ps, "EPANET");
        _host!.OpenFile(inpPath);
    }

    /// <summary>EPANET 이 살아 있으면 도킹 창을 다시 보인다(다른 도킹 창이 숨겼을 때). 돌려줌 = 보였는가.</summary>
    internal static bool ShowIfAlive()
    {
        if (PipeLog.Headless || _ps == null || _host == null || !_host.IsAlive) return false;
        DhDock.ShowRight(_ps, "EPANET");
        _host.Track();
        if (_host.Free) _host.Front();      // 분리 = 따로 떠 있는 EPANET 도 앞으로(최소화돼 있으면 되살려)
        return true;
    }

    /// <summary>EPANET 을 닫는다(저장 물음은 EPANET 이 · 닫는 중에 한 번 더 부르면 강제로).</summary>
    internal static void Close()
    {
        TakeRun();
        _host?.Stop(force: false);
    }

    /// <summary>
    /// 실시간 연동: 새 INP 를 EPANET 에 다시 읽힌다(커스텀 = 열린 채로 · 원본 = 저장 물음 없이 닫고 다시 열기).
    /// ★[JACK 1205 «선 그릴 때마다 런이 수행되는데 그냥 골격화만 진행되게»] 해석(Run)은 <paramref name="run"/> 일 때만 — 연동은 골격만 보낸다.
    /// </summary>
    internal static void Reload(string inpPath, bool run = false)
    {
        if (PipeLog.Headless) return;
        run |= EpaDockLink.TakeRunAfter();      // ★[검토 1206 L3 · L4] 거절된 «읽고 해석» · 미룬 해석 — 받은 뒤 다시 보낼 때 함께
        // ★[JACK 1211 «최우선은 버벅임 해결 — 방식 자체를 바꿔서라도 즉각적이게»] 바뀐 것만 넣는 EPANET(CAPS ADD)이면 방금 보내기(Prepare)가 만든 묶음만 —
        //   EPANET 것과 같으면 아무것도 안 보냄(해석만 부탁이면 RUN) · 묶음을 못 보내면(바쁨 · 끊김) 전처럼 통째로 다시 읽힘
        var delta = EpaDockLink.TakeDelta(inpPath, out bool same);
        if (_ps == null || _host == null) { Open(inpPath); if (run) _host?.AutoRunNext(); return; }
        if (same && _host.IsAlive) { if (run && !_host.RunNow()) EpaDockLink.RunNotTaken(); return; }
        if (delta != null && _host.SendBatch(delta.Text, run)) { EpaDockLink.DeltaSent(delta, run); return; }
        if (delta != null) PipeLog.Line("[EPANET 도킹] 바뀐 것만 못 보냄(EPANET 바쁨 · 끊김) → 통째로 다시 읽힘");
        _host.Reload(inpPath, run);
    }

    /// <summary>★[JACK 1211 즉각] 새 선 어림(임시 이름) 묶음을 지금 EPANET 에 — 받으면 참(못 받으면 온전한 보내기 때).</summary>
    /// ★[검토 1211 L6] 0.2초만 기다림 — EPANET 이 못 받는 동안(해석 · 대화 창) 어림이 캐드를 1초씩 붙잡지 않게(못 받으면 온전한 보내기 때).
    internal static bool SendBatch(string text) => !PipeLog.Headless && _host != null && _host.SendBatch(text, false, 200);

    /// <summary>
    /// ★[JACK 1206 도킹 칸 [해석 돌리기]] 보낸 INP 로 해석 — EPANET 이 돌고 있으면 다시 읽혀 Run(RELOADRUN · 켜는 중이면 기다렸다가) ·
    /// 꺼져 있으면 칸을 보이고 켜서 뜨자마자 Run.
    /// </summary>
    internal static void OpenRun(string inpPath)
    {
        if (PipeLog.Headless) return;
        if (_ps == null || _host == null || !_host.Running) { Open(inpPath); _host?.AutoRunNext(); return; }
        _host.Reload(inpPath, run: true);
    }

    /// <summary>도면에서 고른 것을 EPANET 에서 찾는다(찾기 창).</summary>
    internal static void Find(bool node, string id) => _host?.Find(node, id);
    /// <summary>★[JACK 1210] 도면에서 두 번 누른 것을 EPANET 에서 고르고 속성 창을 연다(EDIT 를 모르는 옛 EPANET 이면 고르기만).</summary>
    internal static void Edit(bool node, string id) => _host?.Edit(node, id);

    /// <summary>도킹 창 위 띠의 글.</summary>
    internal static void Status(string text) => _host?.Say(text);
    /// <summary>★[검토 1206 N1] 받은 EXPORT 파일이 쓰는 도중의 것(끝 [END] 없음 · 열기 실패) — 3초 뒤부터 같은 EXPORT 를 다시 부탁(그사이 EXPORTED 가 오면 그만).</summary>
    internal static void ExportAgain() => _host?.ExportSoon(3000);
    /// <summary>도킹 위 [자동 분할] 단추를 지금 값(EpaDockLink.JoinOn)으로.</summary>
    internal static void ShowJoin() => _host?.ShowJoin();

    internal sealed record Run(string Token, string Inp, string Out);
    private static Run? _run;
    /// <summary>
    /// ★[JACK 1206 도킹 칸] 마지막으로 받은 해석(꺼내 가도 남음) — 칸의 [결과 그리기] · [시간 고르기] · [범례] · [수리계산서]가 다시 읽는다.
    /// 지금 보낸 관망의 것인지는 EpaDockTools.Result 가 표식으로 가린다. RunVer = 받을 때마다 하나씩(칸의 시각 목록을 새로).
    /// </summary>
    internal static Run? Latest { get; private set; }
    internal static DateTime LatestAt { get; private set; }
    internal static int RunVer { get; private set; }
    internal static void PutRun(Run r) { _run = r; Latest = r; LatestAt = DateTime.Now; RunVer++; EpaDockTools.Shown = -1; }
    /// <summary>EPANET 창이 떠 있는가(도킹 칸의 [해석 돌리기]).</summary>
    internal static bool Alive => _host?.IsAlive == true;
    /// <summary>
    /// ★[검토 1206 R1] EPANET 프로그램(프로세스)이 살아 있는가 — 주 창을 다시 찾는 중(Heal · 분리 · 라자루스가 주 창을 새로 만듦)에도 참.
    /// «EPANET 꺼짐 → 포기» 판정은 이것으로(Alive 는 주 창까지 봐서 그 사이에 거짓 — 살아 있는 EPANET 의 고침을 «꺼짐»으로 버리고 [다시 보내기]가 덮던 길).
    /// </summary>
    internal static bool ProcessAlive => _host?.Running == true;
    /// <summary>떠 있는 EPANET 에 해석(Run)만 시킨다 — 다시 보내지 않음(EPANET 에서 고친 값을 안 덮음). 돌려줌 = 시켰는가.</summary>
    internal static bool RunNow() => _host?.RunNow() == true;
    internal static bool HasRun => _run != null;
    /// <summary>받아 갈 EPANET 해석이 있으면 꺼내 준다(한 번).</summary>
    internal static Run? TakeRun() { var r = _run; _run = null; return r; }

    // ───────────────────────────────────────────────────────── 도킹 창 안
    private sealed class Host : DockPanel
    {
        // ★[JACK 1206 도킹 칸] 띠 글은 두 줄 높이로 고정(줄 바꿈) — 글 길이에 따라 칸 높이가 바뀌면 도킹 EPANET 이 자리를 다시 잡고 창을 다시 깔아 흔들린다
        private readonly TextBlock _say = new() { Margin = new Thickness(8, 1, 8, 4), Height = 32, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11.5 };
        private readonly Border _area = new() { Background = new SolidColorBrush(Color.FromRgb(0x5A, 0x5F, 0x66)) };
        private readonly TextBlock _hint = new() { Text = "EPANET 켜는 중…", Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        private readonly DispatcherTimer _findT = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer _arrange = new() { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(300) };
        private DispatcherTimer? _seek, _hide;
        private Process? _pr;
        private IntPtr _hw;
        private int _tries, _waitN;
        private uint _arrangeId, _findId;
        private System.Drawing.Rectangle _last = System.Drawing.Rectangle.Empty;
        private bool _shown, _top, _closing, _hungSaid;
        private readonly HashSet<IntPtr> _dlg = new();
        private string _pending = "", _title = "", _tmp = "";
        private (DateTime, long) _outStamp, _outSeen;
        private readonly HashSet<(string, DateTime, long)> _bad = new();

        public Host()
        {
            // ★[JACK 1206 «위에 버튼들을 관로애드인처럼 배치 · 도킹팝업창 비워두지 말고»] 위 띠 = 자주 쓰는 단추 + «☰ 모든 기능»(좁으면 줄을 바꿈 — 안 잘림) ·
            //   칸 = 카드 화면(EpaDockCards — 창 분리 · EPANET 꺼짐 · 다른 도면). 도킹으로 EPANET 이 칸에 겹쳐 있으면 메뉴로 같은 일을 다 한다.
            _cards = new EpaDockCards(Inline);
            var bar = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x30, 0x36)) };
            var btns = new WrapPanel { Margin = new Thickness(4, 3, 4, 0) };
            // ★[JACK 1204 «EPANET 연동하기 · 연동 끊기 단추 — 연동하기 상태 시 모형탭의 관로가 실시간으로»]
            _linkBtn = Btn("EPANET 연동하기", EpaDockPlan.Tip(EpaDockPlan.Get("link")), () => Inline("link"));
            btns.Children.Add(_linkBtn);
            _sendBtn = Btn("다시 보내기", EpaDockPlan.Tip(EpaDockPlan.Get("send")), () => _cards.Press("send"));
            btns.Children.Add(_sendBtn);
            _runBtn = Btn("해석 돌리기", EpaDockPlan.Tip(EpaDockPlan.Get("run")), () => _cards.Press("run"));
            btns.Children.Add(_runBtn);
            // ★[JACK 1205 «자동분할을 켜고 끄는 단추는 어디 있어?»] 리본의 단추는 모형 탭 EPANET 모드에만 있어 도킹 연동에서는 못 바꿨다 → 여기에도
            _joinBtn = Btn("자동 분할 켬", EpaDockPlan.Tip(EpaDockPlan.Get("join")), () => _cards.Press("join"));
            btns.Children.Add(_joinBtn);
            // ★[JACK 1205 «창분리시 EPANET을 별도 프로그램으로 여는기능이야. 그냥 캐드따로 EPANET따로지»] 도킹일 때만 보임(분리면 카드의 [여기에 붙이기])
            _freeBtn = Btn("창 분리", EpaDockPlan.Tip(EpaDockPlan.Get("dock")), () => SetFree(true));
            _freeBtn.Visibility = Free ? Visibility.Collapsed : Visibility.Visible;
            btns.Children.Add(_freeBtn);
            _menuBtn = Btn("☰ 모든 기능", "카드의 모든 단추(연동 · 창 / 해석 · 결과 / 캐드에서 관망 고치기 / 자료 · 점검) — 도킹으로 EPANET 이 칸을 덮을 때", OpenMenu);
            btns.Children.Add(_menuBtn);
            bar.Children.Add(btns);
            bar.Children.Add(_say);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);
            _area.Child = _cards;
            Children.Add(_area);
            LoadPlace();
            Say("EPANET 에서 고친 뒤 Run 해야 도면에 들어감 · 속성 창을 열어 두면 고른 것이 도면에 따라옴");
            _area.SizeChanged += (_, _) => Track();
            _findT.Tick += (_, _) => Safe("주 창 찾기", FindTick);
            _follow.Tick += (_, _) => Track();
            // 도킹 폭이 바뀌면 EPANET 의 창들을 다시 깐다(Window › Arrange) — 커스텀은 통로 ARRANGE · 원본은 메뉴 명령
            _arrange.Tick += (_, _) => { _arrange.Stop(); if (_hw == IntPtr.Zero) return; if (_dh) Safe("다시 깔기", () => SendLink("ARRANGE")); else if (_arrangeId != 0) W.PostMessage(_hw, W.WM_COMMAND, (IntPtr)_arrangeId, IntPtr.Zero); };
            _poll.Tick += (_, _) => Safe("지켜보기", Poll);
            _wait.Tick += (_, _) => Safe("닫고 다시 켜기", WaitTick);
            _ui.Tick += (_, _) => Refresh();
            _ui.Start();
            // ★[시각 맞추기 1206] TIME 보내기 = 이 통로(커스텀 EPANET 이 떠 있을 때만 받음) · ★[검토 0.71 E] 답은 0.2초만 기다림(바쁜 EPANET 에 다시 보내는 동안 캐드가 1초씩 멈추지 않게)
            EpaDockTools.TimeWire = t => SendLinkR(t, 200);
            ShowJoin();
        }

        // ───────────────────────────────────────────────────────── ★[JACK 1206] 카드 화면 · 위 띠 · 메뉴
        private readonly EpaDockCards _cards;
        private readonly Button _sendBtn, _runBtn, _menuBtn;
        /// <summary>1초마다 — 단추 흐림 · 글 · 카드의 알림 · 목록을 지금 상태로(칸이 보일 때만).</summary>
        private readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromSeconds(1) };
        private bool _uiSaid;
        /// <summary>
        /// «☰ 모든 기능» 메뉴가 열려 있음 — 그동안 도킹 EPANET 의 맨 위를 다시 걸지 않는다(라자루스가 뒤로 갈 때 맨 위를 풀고 Track 이 다시 걸면 메뉴를 덮음).
        /// ★[검토 0.71 N] 따로 둔 표시가 아니라 메뉴의 지금 상태(IsOpen)를 본다 — 열다가 예외가 나거나 닫힘(Closed)이 안 와도 참으로 굳지 않게.
        /// </summary>
        private ContextMenu? _menu;
        private bool _menuOpen => _menu is { IsOpen: true };

        /// <summary>칸에서 바로 하는 단추(명령이 아님) — 연동 켬 · 끔 · EPANET 앞으로 · 붙이기 · 분리 · 닫기.</summary>
        private void Inline(string key) => Safe("단추", () =>
        {
            switch (key)
            {
                case "link":
                    EpaDockLink.SetLinked(!EpaDockLink.Linked);
                    ShowLink();
                    if (!EpaDockLink.Linked) EpaDockCards.Send("DHEPADOCKCLEAN");      // ★[JACK 1207] 끄면 도면의 관망해석 객체(결과 · 범례 · 기호)를 걷음
                    Say(EpaDockLink.Linked ? "연동 중 — 모형 탭의 관로 바뀜 = EPANET 골격에 바로 적용 · 해석은 [해석 돌리기] 또는 EPANET 의 Run" : "연동 끊음 — [다시 보내기] 때만 적용");
                    break;
                case "front": Front(); break;
                case "dock": SetFree(!AsFree); break;      // 단추 글(AsFree = 창의 지금 모양)과 같은 뜻 — 옮기는 중에 누르면 되돌리지 않음(검토 1206)
                case "close": Stop(force: _closing); break;
            }
            Refresh();
        });

        /// <summary>지금 상태(EpaDockPlan 의 규칙이 읽음).</summary>
        private EpaDockPlan.State NowState()
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            var owner = EpaDockLink.Doc;
            var run = EpaDockTools.Result(doc);
            bool busy;      // ★[재검토 6] 명령이 도는 중이면 범례 묶음을 1초마다 열지 않음(앞 값)
            try { busy = doc != null && !doc.Editor.IsQuiescent; } catch { busy = true; }
            return new EpaDockPlan.State(
                HasDoc: doc != null, EpaMode: EpaMode.Of(doc) != null, Linked: EpaDockLink.Linked,
                Connected: doc != null && EpaDockLink.Cur != null && ReferenceEquals(owner, doc),
                Other: doc != null && owner != null && !ReferenceEquals(owner, doc), OtherName: OwnerName(),
                Alive: IsAlive, Running: Alive, Free: AsFree,
                HasResult: run != null, Stale: run == null && EpaDockTools.Stale(doc), Periods: run != null ? EpaDockTools.Times(run.Out).Periods : 0,
                Legend: EpaDockTools.LegendIn(doc, busy), Join: EpaDockLink.JoinOn);      // ★[검토 0.71 G] 앞 세션에서 넣은 범례도(도면의 범례 묶음)
        }

        /// <summary>카드 ① 의 알림 — 연동 도면 · 절점 · 관 수 · 마지막 보낸 시각 · EPANET 창 상태 · 연동 켬 · 끔.</summary>
        private string LinkText()
        {
            var lines = new List<string>();
            string name = OwnerName();
            var cur = EpaDockLink.Cur;
            if (name.Length > 0 && cur != null)
            {
                lines.Add($"연동 도면: «{name}»" + (Away ? " — 지금 도면은 연동 아님" : ""));
                lines.Add($"절점 {cur.Nodes.Count:N0} · 관 · 펌프 · 밸브 {cur.Links.Count:N0} · 마지막 보낸 시각 {cur.Made:HH:mm:ss}");
            }
            else lines.Add("보낸 관망 없음 — [다시 보내기]로 이 도면의 관망을 EPANET 에");
            string hint = _hint.Text.Replace('\n', ' ');
            lines.Add(!File.Exists(ExePath()) ? "EPANET 프로그램 없음 — [해석 돌리기]는 같은 엔진(EPANET 2.2)으로 바로"
                : !Alive ? (hint.StartsWith("EPANET 켜는", StringComparison.Ordinal) ? "EPANET 꺼져 있음 — [다시 보내기]로 열기" : hint)
                : _hw == IntPtr.Zero ? "EPANET 켜는 중…"
                : _closing ? "EPANET 닫는 중…(저장 물음이 뜨면 답하기)"
                : AsFree ? "EPANET 은 따로 떠 있음(창 분리)"
                : Away ? "도킹 EPANET 은 연동 도면으로 가면 보임" : "EPANET 은 이 칸에 붙어 있음(도킹)");
            lines.Add(EpaDockLink.Linked ? "연동 중 — 모형 탭의 관로 바뀜이 EPANET 골격에 바로" : "연동 끔 — [다시 보내기] 때만 EPANET 에");
            return string.Join("\n", lines);
        }

        /// <summary>1초마다(칸이 보일 때만) — 위 띠 단추 · 칸에 보일 것 · 카드.</summary>
        private void Refresh()
        {
            try
            {
                if (!IsVisible) return;
                var s = NowState();
                foreach (var (b, key) in new[] { (_linkBtn, "link"), (_sendBtn, "send"), (_runBtn, "run"), (_joinBtn, "join") })
                {
                    string? why = EpaDockPlan.Why(key, s);
                    if (b.IsEnabled != (why == null)) b.IsEnabled = why == null;
                    string tip = EpaDockCards.TipOf(key, why);
                    if (!Equals(b.ToolTip, tip)) b.ToolTip = tip;
                    ToolTipService.SetShowOnDisabled(b, true);
                }
                ShowLink(); ShowJoin();
                ShowArea();
                if (ReferenceEquals(_area.Child, _cards)) _cards.Refresh(s, LinkText());
            }
            catch (System.Exception ex)
            {
                if (!_uiSaid) { _uiSaid = true; PipeLog.Line("[EPANET 도킹] 칸 새로 보이기 — " + ex.Message); }
            }
        }

        /// <summary>«☰ 모든 기능» — 카드와 같은 단추를 메뉴로(지금 상태로 새로 만듦).</summary>
        private void OpenMenu()
        {
            var m = _cards.Menu(NowState());
            m.Closed += (_, _) => { if (ReferenceEquals(_menu, m)) _menu = null; };
            _menu = m;      // IsOpen = true 와 같은 화면 스레드 — 그 사이에 Track 이 끼지 않음
            m.PlacementTarget = _menuBtn;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.IsOpen = true;
        }

        /// <summary>떠 있는 EPANET 에 해석만 시킨다 — 커스텀 = 통로 RUN(바쁘면 기다렸다가) · 원본 = 메뉴의 Run Analysis(알림 창은 저절로 닫음).</summary>
        internal bool RunNow()
        {
            if (!IsAlive || _closing) return false;
            if (_dh) { RunWhenFree(); return true; }
            if (_runId == 0) return false;
            _autoClose = true;
            W.PostMessage(_hw, W.WM_COMMAND, (IntPtr)_runId, IntPtr.Zero);
            return true;
        }

        /// <summary>타이머 안의 일은 늘 감싼다(처리 안 된 디스패처 예외는 캐드를 끝낼 수 있다 — 검토 1204).</summary>
        private void Safe(string what, Action a)
        {
            try { a(); }
            catch (System.Exception ex) { PipeLog.Line($"[EPANET 도킹] {what} — {ex.Message}"); Say($"{what} 실패 — {ex.Message}"); }
        }

        private readonly Button _linkBtn, _joinBtn, _freeBtn;

        /// <summary>자동 분할 단추의 글 · 색을 지금 값으로(켬 = 파랑).</summary>
        internal void ShowJoin()
        {
            bool on = EpaDockLink.JoinOn;
            if (Equals(_joinBtn.Content, on ? "자동 분할 켬" : "자동 분할 끔") && _joinBtn.ReadLocalValue(BackgroundProperty) != DependencyProperty.UnsetValue) return;      // 1초마다 부름(칸 새로 보이기) — 같으면 그대로
            _joinBtn.Content = on ? "자동 분할 켬" : "자동 분할 끔";
            _joinBtn.Background = on ? new SolidColorBrush(Color.FromRgb(0x2E, 0x6F, 0xB0)) : SystemColors.ControlBrush;
            _joinBtn.Foreground = on ? Brushes.White : SystemColors.ControlTextBrush;
        }
        private bool _autoRun, _autoClose;
        private uint _runId;

        /// <summary>연동 단추의 글 · 색을 지금 상태로.</summary>
        internal void ShowLink()
        {
            bool on = EpaDockLink.Linked;
            if (Equals(_linkBtn.Content, on ? "● 연동 중 — 끊기" : "EPANET 연동하기") && _linkBtn.ReadLocalValue(BackgroundProperty) != DependencyProperty.UnsetValue) return;      // 1초마다 부름 — 같으면 그대로
            _linkBtn.Content = on ? "● 연동 중 — 끊기" : "EPANET 연동하기";
            _linkBtn.Background = on ? new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x5B)) : SystemColors.ControlBrush;
            _linkBtn.Foreground = on ? Brushes.White : SystemColors.ControlTextBrush;
        }

        /// <summary>다음에 EPANET 이 뜨면 Run 을 저절로(연동).</summary>
        internal void AutoRunNext() => _autoRun = true;

        // ── 커스텀 EPANET 통로(WM_COPYDATA · 계획_EPANET커스텀_실시간연동.md 2절)
        private const int WM_COPYDATA = 0x004A;
        private const long DhTag = 0x44480001;
        private System.Windows.Interop.HwndSource? _link;
        private bool _dh;
        private IntPtr _helloHw;
        /// <summary>이 커스텀 EPANET 이 «다시 읽고 해석»을 한 명령(RELOADRUN)으로 받는가 — HELLO 뒤의 CAPS 글로 안다(옛 판은 안 보냄).</summary>
        private bool _capReloadRun;
        /// <summary>EXPORT(지금 관망을 INP 로 써 달라)를 받는가 — EPANET 에서 고친 것을 고칠 때마다 캐드에(1205).</summary>
        private bool _capExport;
        /// <summary>EDIT(고르고 속성 창 열기)를 받는가 — 1210.</summary>
        private bool _capEdit;
        /// <summary>
        /// ★[JACK 1205 창 분리] «PIN 0 · 1»(지도 · 브라우저 고정 풀기 · 걸기)을 받는가 — CAPS 글로 안다(옛 판은 안 보냄 = 늘 고정).
        /// 커스텀 EPANET 은 /dhlink 로 뜨면 지도 · 브라우저를 고정한다(도킹 경계 옆에서 잘못 끌던 것) → 분리 상태(보통 창)면 풀어 원본처럼 옮기기 · 크기 바꾸기.
        /// <see cref="_pinSent"/> = 마지막으로 받아진 값(-1 = 모름 · 새 프로세스) — 바쁨으로 못 보냈으면 0.5초마다(Poll) 다시.
        /// </summary>
        private bool _capPin;
        private int _pinSent = -1, _pinTried = -1;
        private DateTime _pinAt;
        private void Pin()
        {
            if (!_capPin || _hw == IntPtr.Zero || _closing) return;
            int want = Free ? 0 : 1;
            if (_pinSent == want) return;
            if (_pinTried == want && (DateTime.UtcNow - _pinAt).TotalSeconds < 3) return;      // 바빠서 못 보냈으면 3초에 한 번만 다시(기록이 쌓이지 않게)
            _pinTried = want; _pinAt = DateTime.UtcNow;
            if (SendLink("PIN " + want)) { _pinSent = want; PipeLog.Line("[EPANET 도킹] 지도 · 브라우저 " + (want == 0 ? "고정 풂(창 분리)" : "고정(도킹)")); }
        }
        private DispatcherTimer? _expT;
        private int _expN;
        /// <summary>★[검토 1206 6차 1] 주 창을 다시 찾느라 EXPORT 부탁을 미룬 수(1초마다) — 상한 30.</summary>
        private int _expHwN;
        /// <summary>★[검토 1206 N6 · N8] 띠에 «기다림»을 띄웠는가(EXPORTED 를 받으면 지움) · 기다리기 시작한 때(30초가 넘으면 빠져나갈 길도 알림).</summary>
        private bool _expSaid;
        private DateTime _expSince;
        private const string ExpWait = "EPANET 이 고친 것을 보내길 기다림";

        /// <summary>
        /// EPANET 이 고쳤다 — 0.4초 모아서(잇단 고침을 한 번에) EXPORT 를 보낸다.
        /// ★[검토 1206 H1] 받을 때까지(EXPORTED · EXPORTFAIL · EPANET 끝남) 시간으로 풀지 않고 같은 EXPORT 를 다시 부탁한다 — EPANET 의 줄에서 같은 글은 하나로
        /// 합쳐지고, CHANGED · EXPORTED 가 통로에서 사라져도(1초 기다림 넘김) 다시 온다. 못 보내면(거절 · 끊김) ExportLost(기다림 · 거절을 풀고 알림).
        /// ★[검토 1206 N1] 닿은 부탁은 10초 뒤 · 바쁨(1초 넘김 — 안 닿음)은 3초 뒤 다시(전: 3초 · 바쁘면 0.8초). EPANET 이 쓰는 동안 닿은 부탁은 줄이 비어 합쳐지지 않고
        /// 같은 파일을 한 번 더 쓰게 해 캐드가 쓰는 도중의 파일을 읽을 수 있었다(받는 쪽은 Pull 이 [END] 로 가림) · 바쁠 때 1초씩 멈칫하는 것도 줄임(N7).
        /// ★[검토 1206 N6] 띠 «기다림»은 둘째 부탁부터(EPANET 에서 고칠 때마다 깜박이지 않게) · ★[N8] 30초가 넘으면 빠져나갈 길도. firstMs = 첫 부탁까지(잘린 파일 뒤 = 3초).
        /// </summary>
        internal void ExportSoon(int firstMs = 400)
        {
            _expN = 0; _expHwN = 0; _expSince = DateTime.UtcNow;
            if (_expT == null)
            {
                _expT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _expT.Tick += (_, _) => Safe("EPANET 고친 것 받기", () =>
                {
                    _expT!.Stop();
                    if (!EpaDockLink.ExportBusy) return;      // 받았음(EXPORTED) · 못 받음(ExportLost) — 그만
                    // ★[검토 1206 R1] 꺼짐은 프로그램으로만 정함(Running) — 주 창을 다시 찾는 중(_hw 0)이면 꺼짐이 아니므로 1초 뒤 다시 봄(찾은 뒤 부탁)
                    if (!_dh || !Running || !EpaDockLink.Linked) { EpaDockLink.ExportLost(!Running ? "" : "연동 끊김", ended: !Running); return; }      // 꺼짐 = 알림 글이 «EPANET 이 꺼져 …»(P2)
                    //   ★[검토 1206 6차 1] 상한 — 30번(약 30초)이 넘거나 창 찾기가 «주 창을 못 찾음»으로 멈췄으면(_findT 꺼짐) 기다림을 풀고 알림(꺼짐 아님 — ended 아님)
                    //   (전: 1초 다시 보기가 끝없이 돌아 그동안 ExportBusy 가 참 → SYNC · 관 위 넣기 · [다시 보내기]가 설명 없이 밀림) · 기다리는 동안 띠에 «다시 찾는 중»
                    if (_hw == IntPtr.Zero)
                    {
                        if (++_expHwN > 30 || !_findT.IsEnabled) { _expHwN = 0; EpaDockLink.ExportLost("EPANET 주 창을 못 찾음"); return; }
                        if (!EpaDockLink.TornWait) { _expSaid = true; Say($"{ExpWait} — EPANET 창을 다시 찾는 중({_expHwN}초)"); }
                        _expT.Interval = TimeSpan.FromMilliseconds(1000); _expT.Start(); return;
                    }
                    _expHwN = 0;
                    string? path = EpaDockLink.ExportPath();
                    if (path == null) { EpaDockLink.ExportLost("도면 폴더를 못 찾음"); return; }
                    int r = SendLinkR("EXPORT " + path);
                    if (r == 0) { EpaDockLink.ExportLost("EPANET 이 EXPORT 부탁을 안 받음"); return; }
                    if (++_expN >= 2 && !EpaDockLink.TornWait)      // ★[검토 1206 P6] 잘린 파일을 기다리는 중이면 띠는 Pull 이(그쪽 30초 안내)
                    {
                        _expSaid = true;
                        Say($"{ExpWait} — 다시 부탁 {_expN - 1}번" + ((DateTime.UtcNow - _expSince).TotalSeconds > 30
                            ? " · EPANET 의 열린 창을 닫거나 끌기를 끝내 주세요 · 안 되면 EPANET 을 닫은 뒤 [다시 보내기] = 캐드 것으로 다시 보냄" : ""));
                    }
                    _expT.Interval = TimeSpan.FromMilliseconds(r == 1 ? 10000 : 3000);
                    _expT.Start();
                });
            }
            _expT.Stop(); _expT.Interval = TimeSpan.FromMilliseconds(firstMs); _expT.Start();
        }

        /// <summary>받는 창(보이지 않는 메시지 전용 창)을 만든다 — 그 핸들을 /dhlink= 로 넘긴다.</summary>
        private IntPtr LinkHandle()
        {
            if (_link == null)
            {
                // 메시지 전용 창(HWND_MESSAGE) — 화면 · 작업 표시줄에 안 나옴. 안 되면 보이지 않는 보통 창
                try { _link = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("DHEpaLink") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) }); }
                catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 메시지 전용 창 안 됨 — " + ex.Message); _link = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("DHEpaLink") { Width = 0, Height = 0, WindowStyle = 0 }); }
                _link.AddHook(LinkHook);
            }
            return _link.Handle;
        }

        private IntPtr LinkHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_COPYDATA) return IntPtr.Zero;
            try
            {
                var cds = Marshal.PtrToStructure<W.COPYDATASTRUCT>(lParam);
                if (cds.dwData.ToInt64() != DhTag || cds.cbData <= 0 || cds.lpData == IntPtr.Zero) return IntPtr.Zero;
                var buf = new byte[cds.cbData];
                Marshal.Copy(cds.lpData, buf, 0, cds.cbData);
                string text = Encoding.UTF8.GetString(buf).TrimEnd('\0', '\r', '\n');
                handled = true;
                // ★[EPANET 3차 재검토 Q-a] 보낸 EPANET 의 프로세스(wParam = EPANET 주 창) — 보내는 동안이라 창이 살아 있어 지금 잼(디스패처 뒤면 닫혀 없을 수 있음)
                uint from = 0;
                try { W.GetWindowThreadProcessId(wParam, out from); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                // 받는 일은 짧게 — 처리는 디스패처에 넘긴다(EPANET 이 SendMessageTimeout 으로 기다리고 있다)
                Dispatcher.BeginInvoke(new Action(() => Safe("통로 " + text.Split(' ')[0], () => OnLink(text, from))));
                return new IntPtr(1);
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 통로 받기 — " + ex.Message); return IntPtr.Zero; }
        }

        /// <summary>
        /// ★[EPANET 3차 재검토 Q-a] BYE 를 보낸 EPANET 의 프로세스(0 = 없음) — 그 뒤 같은 EPANET 에서 오는 EXPORTED · EXPORTFAIL · CHANGED 는 무시(기록만).
        /// 닫는 중의 EPANET 이 새 망(File › New)을 쓰거나 고침 알림을 보내 캐드를 바꾸지 않게. HELLO(새로 띄움)에서 풂 · 프로세스로 가려 새 EPANET 의 HELLO 가
        /// 통로에서 사라져도 그 EPANET 의 글은 받음. BYE 전에 이미 받아 둔 다 쓴 파일(꺼진 EPANET 이 남긴 파일 받기 — _pullOrphan)은 그대로.
        /// </summary>
        private uint _byePid;

        /// <summary>지금 EPANET 프로세스 번호(없으면 0 · 막 끝난 프로세스도 그 번호 — 닫히는 EPANET 의 늦은 글을 가리려고).</summary>
        private uint SafePid() { try { return _pr is { } p ? (uint)p.Id : 0; } catch { return 0; } }

        /// <summary>EPANET → 캐드 글 처리. from = 보낸 EPANET 의 프로세스(모르면 0).</summary>
        private void OnLink(string text, uint from = 0)
        {
            int sp = text.IndexOf(' ');
            string verb = sp < 0 ? text : text[..sp], arg = sp < 0 ? "" : text[(sp + 1)..].Trim();
            //   ★[C# 8차 낮음] 보낸 쪽을 모르는 글(from 0)은 지금 프로세스가 BYE 를 보낸 그 EPANET 일 때만 무시 — 새 EPANET 의 HELLO 가 사라지고 주 창이 다시 만들어져 못 잰 글을 버리지 않게
            bool fromBye = from == _byePid || (from == 0 && SafePid() == _byePid);
            if (_byePid != 0 && fromBye && verb is "EXPORTED" or "EXPORTFAIL" or "CHANGED")
            {
                PipeLog.Line($"[EPANET 도킹] 통로 {verb} — BYE 뒤(닫는 EPANET · pid {_byePid}) → 무시{(arg.Length > 0 ? " · " + arg : "")}");
                return;
            }
            switch (verb)
            {
                case "HELLO":
                    _byePid = 0;      // ★[Q-a] 새로 띄움 — BYE 뒤 무시를 풂
                    try { _helloHw = new IntPtr(Convert.ToInt64(arg, 16)); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    PipeLog.Line($"[EPANET 도킹] 통로 HELLO — 주 창 {arg}");
                    break;
                case "CAPS":
                    _capReloadRun = (" " + arg + " ").Contains(" RELOADRUN ");
                    _capExport = (" " + arg + " ").Contains(" EXPORT ");
                    _capEdit = (" " + arg + " ").Contains(" EDIT ");
                    _capPin = (" " + arg + " ").Contains(" PIN ");
                    EpaDockTools.Caps(arg);      // ★[시각 맞추기 1206] TIME 을 알면 칸에서 고른 시각을 EPANET 에도
                    EpaDockLink.Caps(arg);       // ★[검토 1206 조건 1] RELOADNO 를 아는 EPANET 이면 옛 표식 EXPORT 를 받아 줌
                    PipeLog.Line($"[EPANET 도킹] 통로 CAPS — {arg}");
                    Pin();      // 주 창을 이미 찾았으면 바로(아니면 FindTick 이 찾을 때)
                    break;
                case "NODESIZE":
                    // [JACK 1210 «EPANET 속성에서 변경하면 같이 변경»] EPANET 지도 설정의 절점 크기 → 캐드 절점 기호
                    if (int.TryParse(arg.Trim(), out int nsz)) EpaNodeDots.SetSize(nsz);
                    break;
                case "LINKSIZE":
                    if (int.TryParse(arg.Trim(), out int lsz)) EpaNodeDots.SetLinkSize(lsz);
                    break;
                case "EXPORTED":
                    // ★[JACK 1205 «INP 를 수정했을 때 캐드에 반영» · 고칠 때마다 바로 → 1205 밤 «좁히기»: 값만 받고 모양은 캐드 것으로 되돌림] EPANET 이 지금 관망을 썼다 → 한가할 때 캐드에 반영(DHEPADOCKPULL)
                    EpaDockLink.ExportWait(false);
                    if (arg.Length > 0) EpaDockLink.PutPull(arg);
                    if (_expSaid) { _expSaid = false; if (_say.Text.StartsWith(ExpWait, StringComparison.Ordinal)) Say(""); }      // ★[검토 1206 N6] 받았으면 «기다림»을 지움(받기 글이 비어도 남지 않게)
                    break;
                case "EXPORTFAIL":
                    // ★[검토 1206 M1] 기다림 · 거절(RELOADNO)을 풀고 기준을 되돌린 뒤 알림(EPANET 은 EXPORT 가 될 때까지 다시 읽기를 거절 — 알림에 [다시 보내기] 뜻)
                    EpaDockLink.ExportLost("EPANET 이 관망을 못 씀 — " + arg);
                    break;
                case "SEL":
                {
                    int s2 = arg.IndexOf(' ');
                    string kind = s2 < 0 ? arg : arg[..s2], id = s2 < 0 ? "" : arg[(s2 + 1)..].Trim();
                    if (kind == "NONE" || id.Length == 0) { EpaDockLink.ClearHighlight(); break; }
                    EpaDockLink.Highlight(kind == "LINK" ? "Pipe" : "Junction", id);
                    // ★[검토 1211 ③] 새 선 어림의 임시 이름 — 곧(손을 떼면) 진짜 이름으로 바뀜 · 그 전에 고친 것은 안 받음
                    Say(DH.Pipe.Core.Hydro.EpaDockDelta.IsTmp(id) ? $"새 선(임시 이름 {id}) — 손을 떼면 진짜 이름으로 · 그 전 고침은 안 받음"
                        : $"EPANET 에서 고름 → 도면 강조: {(kind == "LINK" ? "Link" : "Node")} {id}");
                    break;
                }
                case "RUN":
                {
                    var parts = arg.Split('|');
                    if (parts.Length == 2) AcceptRun(parts[0], parts[1]);
                    break;
                }
                case "RUNFAIL":
                    Say("EPANET 해석 실패 — " + arg);
                    PipeLog.Line("[EPANET 도킹] 해석 실패 — " + arg);
                    break;
                case "CHANGED":
                    // 연동 중 + EXPORT 를 아는 커스텀 = 고칠 때마다 바로 캐드에(0.4초 모아서) · 아니면 전처럼 Run 때
                    if (_capExport && EpaDockLink.Linked) { EpaDockLink.ExportWait(true); ExportSoon(); }      // 받기 전까지 관 위 넣기(ADDON)는 기다림
                    else Say("EPANET 에서 고침 — Run 하면 도면에 들어감");
                    break;
                case "ADDON":
                    // ★[JACK 1205 «EPANET에서 펌프와 밸브는 관로상에 찍었을 때 자동으로 절점 두 개 생기면서 그 사이에 들어가게 · 끊어진 관은 자동으로 길이 조정»]
                    //   «ADDON PUMP|VALVE x y 벌림 관ID» — EPANET 은 부탁만 · 캐드가 관을 나눠 넣고 다시 보냄(한가할 때 DHEPADOCKADDON · 연동 중일 때만)
                    PipeLog.Line("[EPANET 도킹] 통로 ADDON — " + arg);
                    EpaDockLink.PutAddOn(arg);
                    break;
                case "BYE":
                    _byePid = from;      // ★[Q-a] 이 EPANET 의 EXPORTED · EXPORTFAIL · CHANGED 는 이제 무시(보낸 쪽을 모르면 0 — 아무것도 안 막음)
                    PipeLog.Line($"[EPANET 도킹] 통로 BYE — pid {from} · 그 뒤 이 EPANET 의 EXPORTED · EXPORTFAIL · CHANGED 는 무시(새로 띄우면 풂)");
                    break;
                case "RELOADNO":
                    // ★[검토 1206 조건 1] EPANET 이 아직 안 보낸 고침이 있어 다시 읽기를 거절 → 그 고침(뒤이어 오는 EXPORT)을 먼저 받고 다시 보냄
                    //   ★[검토 1206 L3] 거절된 것이 «읽고 해석»(RELOADRUN)이면 다시 보낼 때도 해석 · ★[H1] 뒤이을 CHANGED 가 사라져도 EXPORT 를 부탁(받을 때까지 다시)
                    EpaDockLink.ReloadRefused(run: _retryRun && _capReloadRun);
                    if (_capExport) ExportSoon();
                    else EpaDockLink.ExportLost("EPANET 이 EXPORT 를 모름");
                    break;
                case "TIME":
                    // ★[시각 맞추기 1206] EPANET 에서 시각을 바꿈 → 칸의 시간 고르기 · 도면을 그 시각으로(한가할 때 · DHEPADOCKTIME = 다시 안 보냄)
                    if (EpaDockTools.TimeIn(arg)) TimeTry();
                    break;
                case "PONG":
                    ReloadClocked();      // ★[JACK 1211] RELOAD 뒤 보낸 PING 의 답 — 다시 읽기에 걸린 시간 기록(위 ReloadClock)
                    break;
                case "ADDOK":
                    EpaDockLink.AddOk(arg);      // ★[JACK 1211 즉각] 바뀐 것만 넣은 묶음을 EPANET 이 넣음(줄 수 · EPANET 걸린 ms · 표식)
                    break;
                case "ADDFAIL":
                    EpaDockLink.AddFail(arg);      // ★[JACK 1211 즉각] 하나도 안 넣음(모두 아니면 하나도 안) → 기준 되돌림 · 통째로 다시 보냄
                    break;
            }
        }

        /// <summary>
        /// 받아 둔 EPANET 시각을 그릴 명령(DHEPADOCKTIME)을 보낸다 — 캐드가 한가할 때만(돌던 명령을 끊지 않음 · 글쇠도 안 뺏음) · 한 번에 하나만.
        /// ★[검토 0.71 B] 시각 값은 명령에 넘기지 않고 명령이 돌 때 받아 둔 마지막 것을 읽는다(재생 중 솎아내기 · 다른 명령이 넘길 값을 가로채지 않음).
        /// 바쁘면 Poll 이 0.5초마다 다시. 연동 도면이 앞이 아니면 버림(EpaDockTools.TimeDue).
        /// </summary>
        private void TimeTry()
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (!ReferenceEquals(EpaDockLink.Doc, doc)) { EpaDockTools.TimeDue(doc); return; }      // 다른 도면이 앞 — 버림(기록)
            try { if (!doc.Editor.IsQuiescent) return; } catch { return; }
            if (EpaDockTools.TimeAsk()) doc.SendStringToExecute("DHEPADOCKTIME ", true, false, false);
        }

        /// <summary>캐드 → EPANET 글 보내기(1초 안에 답이 없으면 그만 — 캐드가 안 멈춤). 돌려줌 = 받았는가.</summary>
        internal bool SendLink(string text) => SendLinkR(text) == 1;

        /// <summary>
        /// ★[JACK 1211 «즉각»] 바뀐 것만 넣는 묶음(여러 줄 = 메시지 하나 · EPANET 은 모두 아니면 하나도 안 — 답 ADDOK · ADDFAIL) — 받으면 참 · run 이면 그 뒤 해석(RUN — 줄에서 묶음 다음).
        /// 앞 RELOAD 가 바빠서 다시 보낼 차례면 거짓(그 길로 통째로 — 묶음의 바탕이 아직 EPANET 에 없음).
        /// </summary>
        internal bool SendBatch(string text, bool run, uint waitMs = 1000)
        {
            if (!_dh || _hw == IntPtr.Zero || !Alive || _closing) return false;
            if (_retryT?.IsEnabled == true) return false;
            if (SendLinkR(text, waitMs) != 1) return false;
            if (run) RunWhenFree();
            return true;
        }

        /// <summary>보내기 — 1 받음 · 0 거절 · -1 바쁨(시간 넘김). waitMs = 답을 기다리는 시간(그동안 캐드 화면이 멈춤).</summary>
        private int SendLinkR(string text) => SendLinkR(text, 1000);

        private int SendLinkR(string text, uint waitMs)
        {
            if (!_dh || _hw == IntPtr.Zero || !Alive || _link == null) return 0;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            IntPtr mem = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, mem, bytes.Length);
                var cds = new W.COPYDATASTRUCT { dwData = new IntPtr(DhTag), cbData = bytes.Length, lpData = mem };
                int r = W.SendCopyData(_hw, _link.Handle, ref cds, waitMs);
                if (r != 1) PipeLog.Line($"[EPANET 도킹] 통로 보내기 안 됨({(r < 0 ? "바쁨" : "거절")}) — {text.Split(' ')[0]}");
                return r;
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 통로 보내기 — " + ex.Message); return 0; }
            finally { Marshal.FreeHGlobal(mem); }
        }

        private string _retryPath = "";
        private int _retryN;
        /// <summary>★[중간 점검 1209 독립 검토 L-6] 다시 찾아 보내도 RELOAD 를 안 받은(0 답) 잇단 횟수 — 받으면(1 답) 0.</summary>
        private int _reloadLostN;
        private DispatcherTimer? _retryT;

        /// <summary>
        /// EPANET 해석(임시 INP · 결과 파일) 받기 — 보낸 관망 표식이 맞으면 우리 폴더로 떠 두고(시각 이름 · 최근 5번만) 받을 일로 넣는다.
        /// 원본 EPANET 은 임시 폴더 지켜보기(Poll)가, 커스텀 EPANET 은 RUN 알림이 부른다.
        /// </summary>
        private bool AcceptRun(string inpPath, string outPath)
        {
            var cur = EpaDockLink.Cur;
            if (cur == null || !File.Exists(inpPath) || !File.Exists(outPath)) return false;
            string inpText;
            using (var src = new FileStream(inpPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var rd = new StreamReader(src, HydroRunner.InpEncoding())) inpText = rd.ReadToEnd();
            string rtk = EpaDockInp.TokenOf(inpText);
            if (rtk != cur.Token)
            {
                // ★[검토 1206 L4] 거절 뒤 받기 전에 EPANET 에서 한 해석(옛 표식) — 결과는 안 받고(캐드에 없는 관망의 결과가 엉뚱한 관에 붙을 수 있음) 받은 뒤 다시 해석(RELOADRUN)
                if (EpaDockLink.RunLater(rtk))
                {
                    bool prov = EpaDockLink.IsProv(rtk);      // ★[JACK 1211 즉각] 새 선 어림(임시 이름)이 얹힌 관망의 해석 — 곧 온전히 보내며 다시 해석
                    Say(prov ? "새 선을 넣는 중의 해석 — 도면에 안 넣음 · 곧 다시 해석" : "EPANET 의 해석이 받기 전 관망의 것 — 도면에 안 넣음 · EPANET 에서 고친 것을 받은 뒤 다시 해석");
                    PipeLog.Line("[EPANET 도킹] 옛 표식의 해석(" + rtk + ") — " + (prov ? "새 선 어림 관망 · 온전히 보낸 뒤 다시 해석" : "받은 뒤 다시 해석"));
                    return false;
                }
                Say(EpaDockLink.KnownOld(rtk) ? "EPANET 의 해석이 앞서 보낸 관망의 것 — 도면에 안 넣음 · [해석 돌리기]로 다시"
                    : "EPANET 의 해석이 보낸 관망이 아님(EPANET 에서 다른 파일을 열었음?) — 도면에 안 넣음 · [다시 보내기]");
                return false;
            }
            long len = new FileInfo(outPath).Length;
            string? why = Keep(cur, inpText, outPath);
            if (why != null) { PipeLog.Line($"[EPANET 도킹] 결과 못 씀 — {Path.GetFileName(outPath)} · {why}"); Say("EPANET 해석을 못 읽음 — " + why); return false; }
            PipeLog.Line($"[EPANET 도킹] 해석 받음(통로) — {Path.GetFileName(outPath)} {len:N0} B");
            return true;
        }

        /// <summary>
        /// 다 쓴 결과 → 우리 폴더로 떠 둔다(시각 이름 — 받아 가기 전에 다음 Run 이 와도 안 덮임) · 온전한지(끝 표식 · 절점 수) 확인 · 받을 일로 넣음.
        /// 돌려줌 = null(받음) · 못 받은 까닭.
        /// </summary>
        private string? Keep(EpaDockLink.Map cur, string inpText, string outPath)
        {
            string stem = Path.Combine(Path.GetDirectoryName(cur.Inp)!, Path.GetFileNameWithoutExtension(cur.Inp) + "_EPANET해석_" + DateTime.Now.ToString("HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture));
            string outCopy = stem + ".out";
            using (var src = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(outCopy, FileMode.Create, FileAccess.Write)) src.CopyTo(dst);
            try
            {
                var of = EpaOutFile.Read(outCopy);
                var d = EpaDockInp.Read(inpText);
                if (of.Periods == 0 || of.NodeCount != d.NodeIds.Count()) throw new InvalidDataException($"결과의 절점 {of.NodeCount} ≠ INP {d.NodeIds.Count()}");
            }
            catch (System.Exception ex)
            {
                try { File.Delete(outCopy); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                return ex.Message;
            }
            File.WriteAllText(stem + ".inp", inpText, HydroRunner.InpEncoding());
            // 복사본이 쌓이지 않게 이 INP 의 해석은 최근 5번만 남긴다(재검토 1204)
            try
            {
                string pre = Path.GetFileNameWithoutExtension(cur.Inp) + "_EPANET해석_";
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(cur.Inp)!, pre + "*.out").OrderByDescending(File.GetLastWriteTimeUtc).Skip(5)) { try { File.Delete(f); File.Delete(Path.ChangeExtension(f, ".inp")); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            EpaDock.PutRun(new Run(cur.Token, inpText, outCopy));
            Say("EPANET 해석 받음 — 도면에 반영하는 중…");
            return null;
        }

        /// <summary>실시간 연동: 커스텀 EPANET 이면 열린 채로 다시 읽기(RELOAD · 확대 유지) + RUN · 원본이면 저장 물음 없이 닫고 새 INP 로 다시 열어 Run.</summary>
        internal void Reload(string path, bool run = false)
        {
            _retryT?.Stop(); _runT?.Stop();
            _retryRun = run;
            if (_dh && Alive)
            {
                // ★[1204 잰 값 — 관 59,513] RELOAD 뒤 곧바로 보낸 RUN 은 EPANET 이 다시 읽는 동안(1초 넘게) «바쁨»으로 돌아와 그대로 버려졌다
                //   (해석이 저절로 안 돎 · 9번 중 9번). 새 판은 한 명령(RELOADRUN — 바로 답하고 EPANET 이 차례로 함 · 캐드가 안 기다림),
                //   옛 판(CAPS 를 안 보냄)은 RUN 이 받아질 때까지 다시 보낸다.
                //   켜지는 중(주 창 · HELLO 전)도 «바쁨»으로 본다 — 끄고 다시 띄우면 큰 관망을 처음부터 또 읽는다(검토 1204).
                int r = _hw == IntPtr.Zero ? -1 : SendLinkR((run && _capReloadRun ? "RELOADRUN " : "RELOAD ") + path);
                // ★[중간 점검 1209] 커스텀 EPANET 은 받은 글에 늘 1 로 답한다(DhLink.pas DhWndProc · 고친 것이 남았으면 따로 RELOADNO) — 0 은 «거절»이 아니라
                //   주 창 손잡이(_hw)가 낡았거나 훅이 없는 창(라자루스가 주 창을 새로 만듦 · HELLO 전 메뉴 창)이라는 뜻이다. 전에는 0 이면 아래에서 EPANET 을 강제로 꺼
                //   EPANET 에서 고치고 아직 안 보낸 것이 사라졌다 → HELLO 의 주 창(살아 있으면) · 메뉴 창을 다시 찾아 한 번 더 보낸다(_hw 는 그대로 — 자리 맞추기는 Heal 이 맡음)
                if (r == 0)
                {
                    // ★[중간 점검 1209 독립 검토 L-6] HELLO 의 주 창이 지금 EPANET(_pr)의 창인지도 본다 — 창 손잡이는 그 창이 닫힌 뒤 다른 프로그램의 창에 다시 쓰일 수 있다
                    //   (전: 살아 있는 창이면 누구 것이든 그리로 RELOAD 를 보냄)
                    bool helloOurs = W.IsWindow(_helloHw) && W.GetWindowThreadProcessId(_helloHw, out uint helloPid) != 0 && helloPid == (uint)_pr!.Id;
                    IntPtr hw2 = helloOurs ? _helloHw : W.FindMenuWindow(_pr!.Id);
                    if (hw2 != IntPtr.Zero && hw2 != _hw)
                    {
                        var hw0 = _hw;
                        _hw = hw2;
                        try { r = SendLinkR((run && _capReloadRun ? "RELOADRUN " : "RELOAD ") + path); } finally { _hw = hw0; }
                        PipeLog.Line($"[EPANET 도킹] 통로 RELOAD 거절 → 주 창을 다시 찾아 보냄({(r == 1 ? "받음" : r < 0 ? "바쁨" : "또 안 받음")})");
                    }
                }
                if (r == 1) { _retryN = 0; _reloadLostN = 0; if (run && !_capReloadRun) RunWhenFree(); if (!run) ReloadClock(path); return; }
                // 바쁨(다시 읽기 · 해석 · 그리기 중) = 죽이지 않고 1.5초 뒤 다시 — 커스텀의 다시 읽기 + 해석은 길 수 있어(관 6만 ≈ 14초) 90초까지.
                //   그래도 바쁘면 그만(죽이지 않음 — 검토 1204: 바쁨을 죽일 까닭으로 보지 말 것)
                if (r < 0)
                {
                    if (_retryN < 60)
                    {
                        _retryN++; _retryPath = path;
                        _retryT ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                        _retryT.Tick -= RetryTick; _retryT.Tick += RetryTick;
                        _retryT.Start();
                        Say("EPANET 이 바쁨 — 끝나면 바로 적용");
                        return;
                    }
                    _retryN = 0;
                    EpaDockLink.ReloadLost(soon: false);      // ★[중간 점검 1209 독립 검토 L-6] 아래 0 답과 같은 까닭 — «안 보내짐» 표시(저절로 다시 보내기는 막음 · 90초 바쁨을 또 되풀이하지 않게)
                    PipeLog.Line("[EPANET 도킹] 통로 RELOAD — 90초 넘게 바쁨 → 안 보냄(EPANET 은 그대로)");
                    Say("EPANET 이 계속 바쁨 → 도면 바뀜 못 보냄 · EPANET 이 끝나면 [다시 보내기]");
                    return;
                }
                // ★[중간 점검 1209] 다시 찾아 보내도 안 받으면 끄지 않고 알린다(강제로 끄기는 원본 EPANET 의 다시 열기만 — 커스텀은 사용자가 저장하고 닫은 뒤 [다시 보내기])
                // ★[중간 점검 1209 독립 검토 L-6] 여기서 그만두면 캐드는 이미 새 관망을 «보냄»으로 적어(Cur · Sent = 새 표식 · 앞섬 꺼짐) EPANET 의 해석은 옛 표식이라
                //   «다른 관망»으로 늘 버려지고 다시 보내지도 않았다 → «안 보내짐» 표시를 켠다 — 잇달아 두 번까지는 한가할 때 곧 다시 보냄(그사이 Heal 이 주 창을 다시 찾았으면 받음) ·
                //   그 뒤로는 저절로 보내기만 막음(캐드에서 고치거나 [다시 보내기] · [해석 돌리기]가 보냄 — 끊긴 통로로 큰 관망을 끝없이 다시 만들지 않게)
                _retryN = 0;
                bool again = ++_reloadLostN <= 2;
                EpaDockLink.ReloadLost(soon: again);
                PipeLog.Line($"[EPANET 도킹] 통로 RELOAD 거절 — 주 창을 다시 찾아 보내도 안 받음({_reloadLostN}번째) → 끄지 않음(EPANET 에서 고친 것을 지킴) · {(again ? "곧 다시 보냄" : "저절로 다시 보내기 멈춤")}");
                Say(again ? "EPANET 이 도면 바뀜을 못 받음(통로 끊김) — EPANET 은 그대로 · 곧 다시 보내 봄"
                    : "EPANET 이 도면 바뀜을 못 받음(통로 끊김) — EPANET 은 그대로 · EPANET 에서 저장하고 닫은 뒤 [다시 보내기]");
                return;
            }
            _retryN = 0;
            _autoRun = run;
            if (Alive)
            {
                _pending = path;
                KillOurs();
                _waitN = 0; _wait.Start();
                return;
            }
            Start(path);
        }

        private bool _retryRun;
        private void RetryTick(object? s, EventArgs e) { _retryT?.Stop(); Safe("다시 적용", () => Reload(_retryPath, _retryRun)); }

        // ★[JACK 1211 · 계획_연동_즉각반영 3단계 «먼저 잴 것: 지금 전체 다시 읽기가 몇 초인지»] EPANET 이 RELOAD 를 다 읽는 데 걸린 시간을 기록에 한 줄.
        //   RELOAD 를 받은(1 답) 뒤 다른 실(thread)에서 PING 을 보내 두면 EPANET 의 명령 줄(DhLink.pas ProcessQueue)에서 RELOAD 다음 차례라 다 읽은 뒤 PONG 이 온다
        //   (해석 · 대화 창 · 지도 손짓 중이면 PING 만 먼저 답하므로 그때는 짧게 나옴 — 기록에 그대로 둠).
        //   캐드 화면 실은 안 기다린다: 보내기와 그 기다림은 다른 실 · PONG 은 통로 창(화면 실)이 받아 기록만. 못 보내면 기록만 하고 재지 않음.
        private long _reloadTick;
        private string _reloadName = "";

        private void ReloadClock(string path)
        {
            IntPtr to = _hw, from = _link?.Handle ?? IntPtr.Zero;
            if (to == IntPtr.Zero || from == IntPtr.Zero) return;
            _reloadTick = Stopwatch.GetTimestamp(); _reloadName = Path.GetFileName(path);
            System.Threading.Tasks.Task.Run(() =>
            {
                byte[] b = Encoding.UTF8.GetBytes("PING");
                IntPtr mem = Marshal.AllocHGlobal(b.Length);
                try
                {
                    Marshal.Copy(b, 0, mem, b.Length);
                    var cds = new W.COPYDATASTRUCT { dwData = new IntPtr(DhTag), cbData = b.Length, lpData = mem };
                    if (W.SendCopyDataWait(to, from, ref cds, 120000) != 1) PipeLog.Line("[EPANET 도킹] 다시 읽기 시간 — PING 을 못 보냄(안 잼)");
                }
                catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 다시 읽기 시간 — " + ex.Message); }
                finally { Marshal.FreeHGlobal(mem); }
            });
        }

        /// <summary>PONG — 재던 RELOAD 가 있으면 걸린 시간을 기록에 한 줄(한 번만).</summary>
        private void ReloadClocked()
        {
            if (_reloadTick == 0) return;
            double ms = (Stopwatch.GetTimestamp() - _reloadTick) * 1000.0 / Stopwatch.Frequency;
            _reloadTick = 0;
            PipeLog.Line($"[EPANET 도킹] EPANET 다시 읽기(RELOAD → PONG) {ms:0} ms — {_reloadName}");
        }

        private int _runTry;
        private DispatcherTimer? _runT;

        /// <summary>통로 RUN — EPANET 이 바빠서(다시 읽는 중 · 그리는 중) 못 받으면 받아질 때까지 0.8초마다 다시(20번까지). 받거나 거절이면 그만.</summary>
        private void RunWhenFree()
        {
            _runT?.Stop(); _runTry = 0;
            if (SendLinkR("RUN") != -1) return;
            _runT ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _runT.Tick -= RunTick; _runT.Tick += RunTick;
            _runT.Start();
        }

        private void RunTick(object? s, EventArgs e) => Safe("해석 다시 보내기", () =>
        {
            if (!_dh || !IsAlive || SendLinkR("RUN") != -1) { _runT?.Stop(); return; }
            if (++_runTry < 20) return;
            _runT?.Stop();
            PipeLog.Line("[EPANET 도킹] 통로 RUN — 16초 넘게 바쁨 → 안 보냄");
            Say("EPANET 이 계속 바쁨 → 자동 Run 못 함 · EPANET 에서 Run");
        });

        /// <summary>우리가 EPANET 을 끈다(다시 열기 · 강제 닫기) — 그 꺼짐을 «켜지자마자 꺼짐»(원본으로 바꿀 까닭)으로 보지 않게 표시한다(검토 1204 높음).</summary>
        private void KillOurs()
        {
            _killedByUs = true;
            try { _pr!.Kill(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }

        private static Button Btn(string text, string tip, Action run)
        {
            var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 4, 3), Padding = new Thickness(8, 0, 8, 0), Height = 24, FontSize = 12 };
            b.Click += (_, _) => { try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 단추 — " + ex.Message); } };
            return b;
        }

        private static void Send(string cmd)
        {
            try { AcadApp.DocumentManager.MdiActiveDocument?.SendStringToExecute("\u0003\u0003" + cmd + " ", true, false, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }

        internal void Say(string text) { try { _say.Text = text; _say.ToolTip = text; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

        private bool Alive => _pr != null && !_pr.HasExited;
        internal bool IsAlive => Alive && _hw != IntPtr.Zero;
        /// <summary>EPANET 프로그램이 돌고 있음(켜는 중 · 닫는 중 포함).</summary>
        internal bool Running => Alive;
        private bool _sawPrompt;

        // ── 켜기 · 바꿔 열기
        internal void OpenFile(string path)
        {
            if (Alive)
            {
                // 다른 파일이 열려 있다 → 닫고(저장 물음은 EPANET 이) 꺼지면 새 파일로 다시 켠다
                _pending = path;
                AskClose();
                _waitN = 0; _wait.Start();
                Say("EPANET 을 닫고 새 INP 로 다시 여는 중… (저장 물음이 뜨면 답하기)");
                return;
            }
            Start(path);
        }

        /// <summary>EPANET 주 창에 닫기를 보낸다(주 창을 아직 못 찾았으면 찾아서).</summary>
        private void AskClose()
        {
            if (!Alive) return;
            if (_hw == IntPtr.Zero) _hw = W.FindMain(_pr!.Id);
            if (_hw == IntPtr.Zero) return;
            W.SetWindowPos(_hw, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
            W.PostMessage(_hw, W.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            _closing = true; _sawPrompt = false;
        }

        private void WaitTick()
        {
            _waitN++;
            if (!Alive)
            {
                _wait.Stop();
                Gone(quiet: true);
                if (_pending.Length > 0) { string p = _pending; _pending = ""; Start(p); }
                return;
            }
            if (_hw == IntPtr.Zero && _waitN % 5 == 0) AskClose();      // 켜지는 중이라 주 창을 못 찾았던 경우
            // 저장 물음(모달)이 떴다가 사라졌는데 아직 살아 있으면 = 사용자가 «취소» → 닫기를 그만둔다(2분 동안 못 쓰지 않게 — 재검토 1204)
            if (_hw != IntPtr.Zero)
            {
                bool enabled = W.IsWindowEnabled(_hw);
                if (!enabled) _sawPrompt = true;
                else if (_sawPrompt && _waitN > 3)
                {
                    _wait.Stop(); _pending = ""; _closing = false; _sawPrompt = false;
                    Say("닫기 취소됨 — EPANET 그대로");
                    return;
                }
            }
            if (_waitN > 400) { _wait.Stop(); _pending = ""; _closing = false; Say("EPANET 이 안 닫힘(저장 물음에서 취소?) → 지금 파일 그대로 · [EPANET 닫기] 두 번 = 강제로 닫기"); }
        }

        private void Start(string path)
        {
            string exe = ExePath();
            if (!File.Exists(exe)) { Say("EPANET 실행 파일 없음 — " + exe); _hint.Text = "EPANET 실행 파일 없음\n" + exe; PipeLog.Line("[EPANET 도킹] 실행 파일 없음 — " + exe); return; }
            Reset();
            _hint.Text = "EPANET 켜는 중…"; _area.Child = _hint;
            // ★[검토 1204] 이 EPANET 만의 TEMP(임시 INP · 결과가 다른 EPANET 의 것과 안 섞이고 %TEMP% 전체를 훑지 않음) ·
            //   APPDATA(설정 파일 epanet2.ini — Uutils.GetAppDataDir 이 환경변수 APPDATA 를 씀 · 도킹 자리 크기가 사용자 EPANET 설정에 안 남게)
            string root = Path.Combine(Path.GetTempPath(), "DHPipe-EPANET");
            // 지난 것 지우기 — 이름 앞의 캐드 번호(pid)가 살아 있는 다른 캐드의 것은 안 지움(캐드를 둘 띄운 경우 — 재검토 1204)
            try
            {
                foreach (string old in Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>())
                {
                    string nm = Path.GetFileName(old);
                    int us = nm.IndexOf('_');
                    if (us > 0 && int.TryParse(nm[..us], out int opid) && opid != Environment.ProcessId)
                    {
                        bool live = false;
                        try { using var op = Process.GetProcessById(opid); live = !op.HasExited; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                        if (live) continue;
                    }
                    try { Directory.Delete(old, true); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            _tmp = Path.Combine(root, Environment.ProcessId + "_" + DateTime.Now.ToString("yyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(_tmp);
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DHPipe", "EPANET-도킹설정");
            Directory.CreateDirectory(appData);
            // 커스텀 EPANET = 캐드 통로(받는 창 핸들을 넘김) · 원본 = 지금 방식(창 · 임시 파일 지켜보기)
            _dh = IsCustom(exe);
            IntPtr linkHw = IntPtr.Zero;
            if (_dh)
            {
                try { linkHw = LinkHandle(); }
                catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 받는 창 못 만듦 → 통로 없이 — " + ex.Message); _dh = false; }
            }
            string args = "\"" + path + "\"" + (_dh ? " /dhlink=" + linkHw.ToInt64().ToString("X", System.Globalization.CultureInfo.InvariantCulture) : "");
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            psi.Environment["TMP"] = _tmp; psi.Environment["TEMP"] = _tmp; psi.Environment["APPDATA"] = appData;
            _startPath = path;
            Process? pr;
            try { pr = Process.Start(psi); }
            catch (System.Exception ex) when (_dh)
            {
                // 커스텀 EPANET 실행이 막힘(서명 없는 실행 파일 — 백신 · Smart App Control) → 원본으로 다시(원본이 없으면 알림만)
                if (UseOriginal("실행 막힘 — " + ex.Message)) Start(path);
                return;
            }
            if (pr == null) { Say("EPANET 을 못 띄움"); return; }
            _pr?.Dispose();
            _pr = pr;
            try { Job.Bind(_pr); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 작업 묶음 — " + ex.Message); }
            PipeLog.Line($"[EPANET 도킹] 실행 pid {_pr.Id} · {(_dh ? "커스텀(통로)" : "원본")} · {path} · TEMP {_tmp}");
            _tries = 0; _findT.Start();
        }

        private void Reset()
        {
            _findT.Stop(); _follow.Stop(); _arrange.Stop(); _poll.Stop();
            _othersSeen = int.MaxValue; _unlinkDue = false;      // 다시 켤 때는 그때 떠 있는 창을 기준으로(독립 검토 1211 — 옛 기준이 남아 켜자마자 분리되던 것)
            _seek?.Stop(); _hide?.Stop(); _runT?.Stop(); _retryT?.Stop(); _goT?.Stop(); _expT?.Stop();      // 앞 프로세스의 다시 보내기 · 자동 Run 이 다음 프로세스로 넘어가지 않게(검토 1204)
            _capExport = false; _capPin = false; _pinSent = -1; _pinTried = -1;
            EpaDockLink.Caps("");      // 새 EPANET 은 CAPS 를 다시 보낼 때까지 옛 판으로 봄
            EpaDockLink.ExportLost("", ended: true);      // ★[검토 1206 M1] EXPORT 를 기다리던 중 · 거절 받은 채 끝남 → 풀고 알림(새 EPANET 엔 캐드 것을 보냄)
            EpaDockTools.TimeReset();      // 시각 맞추기 — 새 프로세스는 CAPS 를 다시 받을 때까지 안 보냄
            _killedByUs = false;
            _hw = IntPtr.Zero; _helloHw = IntPtr.Zero; _capReloadRun = false; _shown = false; _top = false; _closing = false; _hungSaid = false; _sawPrompt = false; _dlg.Clear(); _title = ""; _rectOff = false; _rectOffN = 0; _moved.Clear(); _refind = false; _everShown = false;
            _outStamp = default; _outSeen = default; _bad.Clear();
            _last = System.Drawing.Rectangle.Empty;
            _modeDirty = false; _dressed = false; _exOrig.Clear(); _freeSeen = _freeKept = System.Drawing.Rectangle.Empty; _tbFixN = 0;      // 창 분리 · 도킹 — 새 프로세스는 찾을 때 지금 상태로 놓음
        }

        private string _startPath = "";
        private DateTime _topAt, _tbAt, _posAt, _healAt;
        private readonly Queue<DateTime> _moved = new();
        private bool _rectOff, _refind, _everShown;
        private DateTime _rectOffAt;
        private int _rectOffN;

        /// <summary>
        /// ★[JACK 1205 «작업표시줄에 EPANET 이 뜨는데 안 뜨게»] EPANET 의 맨 위 창 가운데 작업표시줄 단추가 생기는 것을 도구 창으로 — 단추만 없어지고
        /// 창 · 클릭은 그대로(1205 실험: 라자루스의 숨은 앱 창(0×0) + 주인을 끊은 주 창 = 단추 둘 → 둘 다 없어짐). 숨겼다 다시 보여야 작업표시줄이 다시 센다.
        /// 스타일 바꾸기는 상대 창에 메시지를 보내고 기다린다 → EPANET 이 입력을 받을 수 있을 때만 부를 것.
        /// </summary>
        private void HideFromTaskbar()
        {
            _tbAt = DateTime.UtcNow;
            foreach (var d in W.Tops(_pr!.Id))
            {
                if (!W.OnTaskbar(d)) continue;
                int ex = W.GetWindowLong(d, W.GWL_EXSTYLE);
                _exOrig.TryAdd(d, ex);      // 창 분리 때 되돌릴 원래 값(처음 것만)
                W.ShowWindowAsync(d, W.SW_HIDE);
                W.SetWindowLong(d, W.GWL_EXSTYLE, (ex | W.WS_EX_TOOLWINDOW) & ~W.WS_EX_APPWINDOW);
                if (d == _hw) _shown = false;      // 다음 Track 이 도킹 자리에 다시 보임(SWP_SHOWWINDOW)
                else W.ShowWindowAsync(d, W.SW_SHOWNA);
            }
        }

        // ── ★[JACK 1205 «창분리시 EPANET을 별도 프로그램으로 여는기능이야. 그냥 캐드따로 EPANET따로지»] 창 분리(기본) · 도킹(고름)
        //   도킹(캐드 위에 맨 위로 얹어 따라가기)은 깜박임 · 가끔 안 뜸 · 회색 · 작업표시줄 · 휠 문제가 계속 났다 → 분리를 기본으로:
        //   EPANET = 보통 최상위 창(맨 위 아님 · 작업표시줄 단추 있음 · 따라가기 · 자리 맞춤 · 숨기기 없음 — 사용자가 옮기고 · 크기 · 최대화 · 최소화).
        //   통로(WM_COPYDATA) · 연동 · 고르기 · 해석 받기는 두 상태가 같다 — 창 다루기만 다름. 고른 것은 이 PC 의 사용자 설정(HKCU\Software\DHPipe · 도면마다가 아님).
        private const string FreeKey = "EpaWindowFree", PlaceKey = "EpaWindowPlace";
        /// <summary>창 분리 상태인가(아니면 도킹). 처음 값 = 분리.</summary>
        internal bool Free { get; private set; } = PipeSettings.LoadInt(FreeKey, 1) != 0;
        /// <summary>상태를 바꿨는데 아직 창에 안 옮김 — EPANET 이 한가할 때 Track 이 옮긴다.</summary>
        private bool _modeDirty;
        private DateTime _modeAt;
        private int _modeN;
        /// <summary>
        /// 창이 지금 놓인 상태(분리인가) — 바꾸기가 미뤄진 동안(EPANET 이 바쁨 · 닫는 중)은 고른 값(Free)이 아니라 창의 지금 모양을 따른다(도킹 모양 = _dressed).
        /// 고른 값으로 다루면 도킹 모양인 창을 분리처럼 놓아 두거나(맨 위 · 따라가기 멈춤) 보통 창을 칸에 얹어 맨 위로 걸었다(검토 1205).
        /// </summary>
        private bool AsFree => _modeDirty ? !_dressed : Free;
        /// <summary>분리 창의 작업표시줄 단추를 되살린 횟수 — 2번까지만(판정과 셸의 실제 단추가 다르면 끝없이 숨겼다 보이며 깜박이지 않게 · 검토 1205).</summary>
        private int _tbFixN;
        /// <summary>도킹 모양으로 바꿔 놓았는가(제목줄 · 테두리 없앰 · 주인 끊음) · 그 전 값 · 작업표시줄에서 숨긴 창의 원래 확장 스타일 — 창 분리 때 되돌린다.</summary>
        private bool _dressed;
        private int _origStyle;
        private IntPtr _origOwner;
        private readonly Dictionary<IntPtr, int> _exOrig = new();
        /// <summary>분리 창의 보통 크기 자리(화면 좌표 · 최대화 전) · 최대화 · 최대화한 모니터(그 가운데 점) — 다음에 다시 씀.</summary>
        private System.Drawing.Rectangle _freeNormal;
        private bool _freeMax;
        private System.Drawing.Point _freeMaxAt;
        /// <summary>지켜본 분리 창 자리(멈췄는지 보기) · 마지막으로 기억한 자리.</summary>
        private System.Drawing.Rectangle _freeSeen, _freeKept;
        private object? _lastDoc;

        /// <summary>창 분리 ↔ 도킹 — EPANET 을 다시 띄우지 않고 지금 창을 그대로 옮긴다(옮기기는 EPANET 이 한가할 때 Track 이).</summary>
        internal void SetFree(bool free)
        {
            if (Free == free) return;
            if (!free && IsAlive && !_dressed && !_closing) WatchFree(now: true);      // 붙이기 전에 분리 창 자리를 기억(다음 분리 때 그 자리로)
            Free = free;
            if (!free) _othersSeen = int.MaxValue;
            PipeSettings.SaveInt(FreeKey, free ? 1 : 0);
            _freeBtn.Visibility = free ? Visibility.Collapsed : Visibility.Visible;
            _modeDirty = _hw != IntPtr.Zero;      // 아직 주 창을 못 찾았으면 찾을 때(FindTick) 처음부터 이 상태로 놓는다
            _modeAt = DateTime.MinValue; _modeN = 0;
            PipeLog.Line("[EPANET 도킹] " + (free ? "창 분리 고름" : "도킹(여기에 붙이기) 고름"));
            Say(free ? "창 분리 — EPANET 은 캐드와 따로인 보통 창(옮기기 · 크기 · 다른 모니터 자유) · 연동은 그대로" : "도킹 — EPANET 을 이 칸에 붙임 · 연동은 그대로");
            Pin();
            Track();
        }

        /// <summary>
        /// 도킹 모양 — 제목줄 · 테두리만 없앤 독립 창(메뉴줄은 남음) · 주인 끊음 · 작업표시줄 단추 없앰. 캐드와 엮지 않는다(엮으면 클릭이 안 감 — 시험 1 ~ 3판).
        /// 바꾸기 전 값은 적어 둔다(창 분리 때 되돌림). 스타일 바꾸기는 상대 창을 기다림 → EPANET 이 입력을 받을 수 있을 때만 부를 것.
        /// </summary>
        private void Dress()
        {
            int st = W.GetWindowLong(_hw, W.GWL_STYLE);
            if (!_dressed) { _origStyle = st; _origOwner = W.GetWindowLongPtr(_hw, W.GWLP_HWNDPARENT); _dressed = true; }
            W.SetWindowLong(_hw, W.GWL_STYLE, (st & ~(W.WS_CAPTION | W.WS_THICKFRAME | W.WS_SYSMENU | W.WS_MINIMIZEBOX | W.WS_MAXIMIZEBOX | W.WS_CHILD)) | W.WS_POPUP);
            W.SetWindowLongPtr(_hw, W.GWLP_HWNDPARENT, IntPtr.Zero);
            try { HideFromTaskbar(); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 작업표시줄 — " + ex.Message); }
        }

        /// <summary>
        /// 보통 창으로(도킹 → 분리) — 맨 위 풀기(EPANET 의 대화 · 알림 창도) · 도킹 때 바꾼 것 되돌리기(제목줄 · 테두리 · 주인 · 작업표시줄 단추) · 기억한 자리로.
        /// EPANET 이 입력을 받을 수 있을 때만 부를 것.
        /// </summary>
        private void Undress()
        {
            foreach (var d in _dlg.Append(_hw)) W.SetWindowPos(d, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
            _dlg.Clear();
            if (_dressed)
            {
                const int bits = W.WS_CAPTION | W.WS_THICKFRAME | W.WS_SYSMENU | W.WS_MINIMIZEBOX | W.WS_MAXIMIZEBOX | W.WS_CHILD | W.WS_POPUP;
                int st = W.GetWindowLong(_hw, W.GWL_STYLE);
                W.SetWindowLong(_hw, W.GWL_STYLE, (st & ~bits) | (_origStyle & bits));
                W.SetWindowLongPtr(_hw, W.GWLP_HWNDPARENT, _origOwner);
                _dressed = false;
            }
            // 작업표시줄 단추 되살리기 — 숨겼다 다시 보여야 작업표시줄이 다시 센다(HideFromTaskbar 와 같은 길 · 그사이 없어지거나 남의 것이 된 창은 건너뜀)
            const int tb = W.WS_EX_TOOLWINDOW | W.WS_EX_APPWINDOW;
            foreach (var (d, ex) in _exOrig)
            {
                if (!W.IsWindow(d) || W.GetWindowThreadProcessId(d, out uint pid) == 0 || pid != _pr!.Id) continue;
                bool vis = W.IsWindowVisible(d);
                if (vis) W.ShowWindowAsync(d, W.SW_HIDE);
                W.SetWindowLong(d, W.GWL_EXSTYLE, (W.GetWindowLong(d, W.GWL_EXSTYLE) & ~tb) | (ex & tb));
                if (vis && d != _hw) W.ShowWindowAsync(d, W.SW_SHOWNA);      // 주 창은 아래 자리 놓기가 보임
            }
            _exOrig.Clear();
            _tbFixN = 0;      // 분리로 옮길 때마다 단추 되살리기 횟수 새로
            PlaceFree();
        }

        /// <summary>
        /// 분리 창을 놓는다(맨 위 아님 · 비동기 — EPANET 이 바빠도 캐드가 안 멈춤). 기억한 자리가 있으면 그것을(최대화였으면 그 모니터에 최대화) · 없으면 처음 자리:
        /// 모니터가 둘 이상 = 캐드가 없는 모니터에 최대화 · 하나 = 캐드 창 오른쪽 절반에 보통 창. 화면 밖이면 보이는 자리로 끌어온다.
        /// </summary>
        private void PlaceFree()
        {
            const uint how = W.SWP_NOACTIVATE | W.SWP_SHOWWINDOW | W.SWP_FRAMECHANGED | W.SWP_ASYNCWINDOWPOS;
            var mons = W.Monitors();
            if (mons.Count == 0) { W.SetWindowPos(_hw, W.HWND_NOTOPMOST, 0, 0, 0, 0, how | W.SWP_NOMOVE | W.SWP_NOSIZE); return; }
            IntPtr acad = AcadApp.MainWindow.Handle;
            // 캐드가 최소화돼 있으면 창 자리가 화면 밖(-32000)이라 모니터를 못 고른다 → 최소화 전 자리(rcNormalPosition — 검토 1205)
            var cad = (W.IsIconic(acad) ? W.NormalRect(acad, mons) : W.Rect(acad)) ?? mons[0].Work;
            var r = _freeNormal;
            bool max = _freeMax;
            if (r.Width <= 0 || r.Height <= 0)
            {
                int ci = W.MonitorAt(mons, W.Mid(cad));
                if (mons.Count >= 2)
                {
                    var w = mons.Where((_, i) => i != ci).Select(m => m.Work).OrderByDescending(m => (long)m.Width * m.Height).First();
                    r = new System.Drawing.Rectangle(w.X + w.Width / 10, w.Y + w.Height / 10, w.Width * 8 / 10, w.Height * 8 / 10);      // 최대화를 풀면 돌아갈 자리
                    max = true;
                }
                else
                {
                    var w = mons[0].Work;
                    var c = W.IsZoomed(acad) || W.IsIconic(acad) ? w : System.Drawing.Rectangle.Intersect(cad, w);
                    if (c.Width < 600 || c.Height < 400) c = w;
                    r = new System.Drawing.Rectangle(c.X + c.Width / 2, c.Y, c.Width - c.Width / 2, c.Height);
                    max = false;
                }
            }
            else if (max && W.MonitorAt(mons, _freeMaxAt) is int mi && mi >= 0 && W.MonitorAt(mons, W.Mid(r)) != mi)
            {
                var w = mons[mi].Work;      // 최대화했던 모니터로(보통 크기 자리가 다른 모니터에 남아 있으면 옮김)
                r = W.Fit(new System.Drawing.Rectangle(w.X + (w.Width - r.Width) / 2, w.Y + (w.Height - r.Height) / 2, r.Width, r.Height), w);
            }
            if (!W.Shows(r, mons)) r = W.Fit(r, mons[W.Nearest(mons, W.Mid(r))].Work);      // 화면 밖 → 가장 가까운 모니터 안으로
            _freeNormal = r; _freeMax = max;
            if (W.IsZoomed(_hw) || W.IsIconic(_hw)) W.ShowWindowAsync(_hw, W.SW_SHOWNOACTIVATE);      // 보통 크기에서 자리를 놓는다(비동기 요청은 차례대로 처리됨)
            W.SetWindowPos(_hw, W.HWND_NOTOPMOST, r.X, r.Y, r.Width, r.Height, how);
            // 최대화는 EPANET 을 활성화한다 — 활성화 없는 최대화 명령이 Win32 에 없다(SW_SHOWMAXIMIZED = SW_MAXIMIZE · SetWindowPlacement 의 showCmd 도 같은 값 ·
            //   스타일만 WS_MAXIMIZE 로 바꾸면 라자루스가 최대화로 모름). 처음 뜰 때는 대개 EPANET 이 이미 스스로 앞으로 와 있다(캐드가 띄운 프로그램의 첫 창 — 검토 1205 · 그대로 둠)
            if (max) W.ShowWindowAsync(_hw, W.SW_MAXIMIZE);
            _freeSeen = _freeKept = System.Drawing.Rectangle.Empty;      // 다음 지켜보기가 이 자리를 기억하고 지도 · 브라우저를 다시 깐다
            _tbAt = DateTime.UtcNow;      // 작업표시줄 단추 되살리기(비동기)가 끝난 뒤에 «단추 없음»을 본다
            PipeLog.Line($"[EPANET 도킹] 분리 창 놓음 — {r.X},{r.Y} {r.Width}×{r.Height}{(max ? " · 최대화" : "")} · 모니터 {mons.Count}");
        }

        /// <summary>
        /// 분리 창 지켜보기(0.5초마다 · Poll) — 사용자가 옮기거나 · 크기를 바꾸거나 · 최대화하면 멈춘 뒤(두 번 같은 자리) 기억하고(다음에 다시 씀) ·
        /// 크기가 바뀌었으면 EPANET 안의 지도 · 브라우저를 새 크기에 맞게 다시 깐다(도킹과 같은 _arrange — 커스텀 = 통로 ARRANGE).
        /// 화면 밖이면 보이는 자리로 끌어오고 · 작업표시줄 단추가 하나도 없으면 되살린다. now = 기다리지 않고 지금 자리를 기억만(붙이기 직전).
        /// </summary>
        private void WatchFree(bool now)
        {
            if (!W.IsWindow(_hw) || !W.IsWindowVisible(_hw) || W.IsIconic(_hw) || W.Rect(_hw) is not { Width: > 0, Height: > 0 } r) return;
            bool max = W.IsZoomed(_hw);
            if (!now)
            {
                // 작업표시줄 단추가 없음(되돌리기가 빠진 창 · EPANET 이 스타일을 바꿈) → 주 창에 단추 — 2초에 한 번 · 한가할 때만(스타일 바꾸기는 상대 창을 기다림) ·
                //   2번까지만(판정이 셸의 실제 단추와 다르면 끝없이 숨겼다 보이며 깜박이지 않게 — 검토 1205)
                if (_tbFixN < 2 && (DateTime.UtcNow - _tbAt).TotalSeconds > 2)
                {
                    _tbAt = DateTime.UtcNow;
                    bool idle = false;
                    try { idle = _pr!.WaitForInputIdle(0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (idle && !W.Tops(_pr!.Id).Any(W.OnTaskbar))
                    {
                        _tbFixN++;
                        PipeLog.Line($"[EPANET 도킹] 분리 — 작업표시줄 단추가 없음 → 주 창에 단추({_tbFixN}/2{(_tbFixN >= 2 ? " · 더는 안 함" : "")})");
                        int ex = W.GetWindowLong(_hw, W.GWL_EXSTYLE);
                        W.ShowWindowAsync(_hw, W.SW_HIDE);
                        W.SetWindowLong(_hw, W.GWL_EXSTYLE, (ex | W.WS_EX_APPWINDOW) & ~W.WS_EX_TOOLWINDOW);
                        W.ShowWindowAsync(_hw, W.SW_SHOWNA);
                    }
                }
                if (!max && !W.Shows(r, W.Monitors()))
                {
                    PipeLog.Line($"[EPANET 도킹] 분리 창이 화면 밖({r.X},{r.Y}) → 보이는 자리로");
                    _freeNormal = r; _freeMax = false;
                    PlaceFree();
                    return;
                }
                if (r != _freeSeen) { _freeSeen = r; return; }      // 아직 움직이는 중일 수 있다 — 다음 번에 같으면(멈췄으면)
            }
            if (r == _freeKept) return;
            if (!now && r.Size != _freeKept.Size) { _arrange.Stop(); _arrange.Start(); }
            _freeKept = r;
            if (max) _freeMaxAt = W.Mid(r); else _freeNormal = r;
            _freeMax = max;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            PipeSettings.SaveText(PlaceKey, string.Join(",", new[] { _freeNormal.X, _freeNormal.Y, _freeNormal.Width, _freeNormal.Height, _freeMax ? 1 : 0, _freeMaxAt.X, _freeMaxAt.Y }.Select(v => v.ToString(inv))));
        }

        /// <summary>기억한 분리 창 자리를 읽는다(«x,y,폭,높이,최대화,최대화 모니터 x,y» · 없거나 깨졌으면 처음 자리).</summary>
        private void LoadPlace()
        {
            try
            {
                int[] a = PipeSettings.LoadText(PlaceKey, "").Split(',').Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (a.Length != 7 || a[2] <= 0 || a[3] <= 0) return;
                _freeNormal = new System.Drawing.Rectangle(a[0], a[1], a[2], a[3]); _freeMax = a[4] != 0; _freeMaxAt = new System.Drawing.Point(a[5], a[6]);
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }

        /// <summary>EPANET 의 최소화를 푼다 — 작업표시줄 단추를 누른 것처럼(SC_RESTORE · 라자루스 · 델파이는 숨은 앱 창이 최소화됨). unzoom = 최대화도 보통 크기로.</summary>
        private void Restore(bool unzoom)
        {
            foreach (var d in W.Tops(_pr!.Id))
                if (W.IsIconic(d) && W.IsWindowVisible(d)) W.PostMessage(d, W.WM_SYSCOMMAND, (IntPtr)W.SC_RESTORE, IntPtr.Zero);
            if (unzoom && W.IsZoomed(_hw)) W.ShowWindowAsync(_hw, W.SW_SHOWNOACTIVATE);
        }

        /// <summary>[EPANET 앞으로] — 따로 떠 있는 EPANET 을 앞으로(최소화돼 있으면 되살려서 · 화면 밖이면 끌어와서).</summary>
        internal void Front()
        {
            if (!IsAlive || !W.IsWindow(_hw)) { Say("EPANET 이 안 떠 있음(켜는 중이면 잠시 뒤) — 꺼졌으면 [다시 보내기]"); return; }
            if (!AsFree) return;      // 도킹 모양인 창(분리로 옮기기 전)은 Track 이 다룸
            try { W.AllowSetForegroundWindow((uint)_pr!.Id); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }      // 되살린 EPANET 이 스스로 앞으로 올 수 있게(지금 앞인 캐드가 허락)
            if (W.Tops(_pr!.Id).Any(d => W.IsIconic(d) && W.IsWindowVisible(d))) { Restore(unzoom: false); return; }      // 되살리기가 앞으로 가져옴
            if (!W.IsZoomed(_hw) && W.Rect(_hw) is { } r && !W.Shows(r, W.Monitors())) { _freeNormal = r; _freeMax = false; PlaceFree(); }
            W.SetForegroundWindow(_hw);
        }

        /// <summary>지금 도면이 EPANET 과 이어진 도면(EpaDockLink.Doc — 보내기가 EPANET 을 열기 전에 늘 정함)이 아닌가. 이어진 도면이 없으면 아니오.</summary>
        private static bool Away => EpaDockLink.Doc is { } o && !ReferenceEquals(AcadApp.DocumentManager.MdiActiveDocument, o);

        /// <summary>EPANET 과 이어진 도면의 파일 이름(없으면 빈 글).</summary>
        private static string OwnerName()
        {
            try { return EpaDockLink.Doc is { } d ? Path.GetFileName(d.Name) : ""; } catch { return ""; }
        }

        /// <summary>
        /// 도킹 칸(_area)에 보일 것 — ★[JACK 1206 «도킹팝업창 비워두지 말고»] 카드 = 창 분리 · EPANET 꺼짐 · 다른 도면
        /// (옛 안내 글 · [EPANET 앞으로] · [여기에 붙이기]는 카드 ① 로) · 도킹으로 이 도면의 EPANET 이 겹쳐 있으면 비움(켜는 중이면 안내 글). 창의 지금 모양(AsFree)대로.
        /// </summary>
        private void ShowArea()
        {
            bool cards = EpaDockPlan.Cards(AsFree, Alive, Away);
            UIElement? want = cards ? _cards : _hw == IntPtr.Zero ? _hint : null;
            if (!ReferenceEquals(_area.Child, want)) _area.Child = want;
        }

        /// <summary>
        /// ★[JACK 1205 «홈으로 돌아가서 EPANET모드 눌렀는데 여전히 도킹창에 기존EPANET이 남아있어»] 도면이 바뀜 — 도킹이면 다른 도면에서 숨기고 그 도면에서 다시 보인다(Track) ·
        /// 분리면 EPANET 은 그대로(보통 프로그램처럼) · 상태 글에 연동 중인 도면 이름만(도면이 정말 바뀐 때만 — 다른 알림을 덮지 않게).
        /// </summary>
        internal void DocChanged() => Safe("도면 바뀜", () =>
        {
            if (!IsAlive) return;
            var cur = AcadApp.DocumentManager.MdiActiveDocument;
            if (!ReferenceEquals(cur, _lastDoc))
            {
                _lastDoc = cur;
                string name = OwnerName();
                if (name.Length > 0) Say(Away ? $"EPANET 은 «{name}» 과 연동 중 — 이 도면은 연동 아님" + (Free ? "" : " · 그 도면으로 가면 다시 보임") : $"EPANET 은 «{name}» 과 연동 중");
            }
            Track();
        });
        private bool _killedByUs;
        private DispatcherTimer? _goT;

        /// <summary>커스텀 EPANET 을 못 씀 → 이 캐드가 꺼질 때까지 원본으로(알림 · 기록). 돌려줌 = 바꿈(원본이 묶음에 없으면 안 바꿈 — 검토 1204).</summary>
        private bool UseOriginal(string why)
        {
            _customBroken = true;
            if (!File.Exists(ExePath()))
            {
                _customBroken = false;
                PipeLog.Line("[EPANET 도킹] 커스텀 EPANET 못 씀 · 원본도 묶음에 없음 — " + why);
                Say("커스텀 EPANET 안 뜸 · 원본 EPANET 도 없음 → 설치 확인 · " + why);
                _hint.Text = "EPANET 안 뜸 — " + why;
                return false;
            }
            PipeLog.Line("[EPANET 도킹] 커스텀 EPANET 못 씀 → 원본 EPANET 으로 — " + why);
            Say("커스텀 EPANET 안 뜸 → 원본 EPANET 으로 엶(연동 = 다시 열기 방식) · " + why);
            return true;
        }

        private void FindTick()
        {
            _tries++;
            if (!Alive)
            {
                _findT.Stop();
                // 커스텀이 HELLO 도 못 보내고 15초 안에 스스로 꺼짐(백신이 끔 · 실행 오류) → 한 번만 원본으로 다시.
                //   우리가 끈 것(다시 열기 · 강제 닫기) · 닫으라고 한 것(닫는 중 · 닫고 다시 열기 기다림)은 빼고(검토 1204 높음)
                if (_dh && _helloHw == IntPtr.Zero && !_everShown && _tries <= 150 && _startPath.Length > 0 && !_customBroken
                    && !_killedByUs && !_closing && !_wait.IsEnabled)
                {
                    int code = -1;
                    try { code = _pr!.ExitCode; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (UseOriginal($"켜지자마자 꺼짐(끝 코드 {code})")) { Start(_startPath); return; }
                }
                Gone(quiet: false);
                return;
            }
            // 커스텀(Lazarus) 창은 창 종류 이름이 원본(TMainForm)과 다르다 → HELLO 로 받은 핸들 · 5초 넘게 HELLO 가 없으면 메뉴 있는 가장 큰 창
            IntPtr h = _refind ? (_dh ? W.FindMenuWindow(_pr!.Id) : W.FindMain(_pr!.Id))
                : _dh ? (_helloHw != IntPtr.Zero ? _helloHw : (_tries > 50 ? W.FindMenuWindow(_pr!.Id) : IntPtr.Zero)) : W.FindMain(_pr!.Id);
            if (h == IntPtr.Zero) { if (_tries > 300) { _findT.Stop(); _hint.Text = "EPANET 주 창을 못 찾음"; PipeLog.Line("[EPANET 도킹] 주 창 못 찾음"); } return; }
            // 스타일 바꾸기(SetWindowLong)는 상대 창에 메시지를 보내고 기다린다 → EPANET 이 입력을 받을 수 있을 때만(아니면 다음 번에 — 재검토 1204)
            try { if (!_pr!.WaitForInputIdle(0)) return; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            _findT.Stop();
            _hw = h; _everShown = true;
            bool again = _refind; _refind = false;
            Pin();      // 창 분리면 지도 · 브라우저 고정 풀기(CAPS 가 먼저 왔을 때)
            IntPtr menu = W.GetMenu(h);
            _arrangeId = W.FindMenuId(menu, "Arrange");
            _findId = W.FindMenuId(menu, "Find...");
            _runId = W.FindMenuId(menu, "Run Analysis");
            // 연동: 다시 연 뒤 Run 을 저절로(결과가 도면까지 돌아오게) — 결과를 받으면 알림 창(Run Status)도 저절로 닫음
            if (!again && _autoRun && (_dh || _runId != 0))
            {
                _autoRun = false; _autoClose = !_dh;      // 커스텀은 통로 RUN 이 알림 창을 안 띄움
                // 필드로 둔다 — 그사이 프로세스가 바뀌면 Reset 이 멈춘다(앞 프로세스의 자동 Run 이 다음 것에 가지 않게 · 검토 1204)
                _goT?.Stop();
                var go = _goT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                go.Tick += (_, _) => { go.Stop(); Safe("자동 Run", () => { if (_hw == IntPtr.Zero || !ReferenceEquals(go, _goT)) return; if (_dh) RunWhenFree(); else W.PostMessage(_hw, W.WM_COMMAND, (IntPtr)_runId, IntPtr.Zero); }); };
                go.Start();
            }
            // 주 창이 새로 만들어져 다시 찾은 것 — 통로(WM_COPYDATA)는 처음 창에 걸려 있어 끊겼을 수 있다 → 알림(자동 Run · 연결 알림은 다시 안 함)
            if (again) { PipeLog.Line("[EPANET 도킹] 새 주 창에 다시 겹쳐 놓음 — 통로가 끊겼을 수 있음"); if (_dh) Say("EPANET 창을 다시 찾음 — 고르기 · 연동이 안 되면 [다시 보내기]"); }
            else if (_dh) Say("EPANET(커스텀) 연결 — 고르기 · 해석 결과가 도면과 바로 이어짐");
            // ★[JACK 1205 창 분리] 분리 = 보통 창 그대로(스타일 · 주인 · 작업표시줄 · 맨 위를 안 건드림) — 처음 뜰 때만 기억한 자리로(다시 찾은 창은 사용자가 둔 자리 그대로) ·
            //   도킹 = 제목줄 · 테두리만 없앤 독립 창(Dress) · 새 창이라 원래 값을 새로 적는다
            _modeDirty = false; _dressed = false;
            if (Free) { if (!again) PlaceFree(); }
            else Dress();
            ShowArea();
            PipeLog.Line($"[EPANET 도킹] {(Free ? "분리 창으로 놓음" : "겹쳐 놓음")} — Arrange {_arrangeId} · Find {_findId}");
            _follow.Start(); _poll.Start();
            Track();
        }

        /// <summary>
        /// ★[JACK 1205 «어떤 경우엔 도킹 창 안에 EPANET 이 갑자기 없어져 · 그래서 다시 보내기를 눌러야 생겨»]
        /// 원인(조사 1205): Track 은 저장해 둔 값(_shown · _last)만 믿고 창이 정말 보이는지 · 제자리인지를 안 봤다 → 한 번 숨거나 · 최소화되거나 ·
        /// 밀리거나 · 라자루스가 주 창을 새로 만들면 되살리지 않았다(그때 EPANET 프로세스는 살아 있었음 — 실사용 기록 «통로 BYE»).
        /// → 정말 상태를 보고 다르면 저장값을 버려 아래에서 다시 맞춘다(보이라고 한 뒤 1초 지나서도 다를 때만 — 창 다루기가 비동기라 바로는 안 바뀜).
        /// 되살릴 때 그 상태를 기록한다(처음 숨긴 것이 무엇인지 다음에 가리게). 돌려줌 = 이어서 Track 해도 되는가(주 창을 다시 찾는 중이면 아니오).
        /// </summary>
        private bool Heal(System.Drawing.Rectangle r)
        {
            if (_closing) return true;      // 닫는 중 — EPANET 이 스스로 숨기고 없애는 창을 되살리지 않는다(검토 1205)
            if (!W.IsWindow(_hw))
            {
                // 주 창이 없어짐(프로세스는 삶) — 처음처럼 다시 찾아 겹쳐 놓는다(스타일 · 작업표시줄 · 따라가기). 메뉴로 끄는 중이면(창이 먼저 없어지고
                //   프로세스는 조금 뒤에 끝남) 다음 찾기에서 «끝남»으로 가고 «켜지자마자 꺼짐»으로 보지 않는다(_everShown — 검토 1205 높음)
                PipeLog.Line("[EPANET 도킹] 주 창이 없어짐(프로세스는 삶) → 다시 찾아 겹쳐 놓음");
                _hw = IntPtr.Zero; _shown = false; _top = false; _last = System.Drawing.Rectangle.Empty; _refind = true; _tries = 0;      // 찾기 횟수 새로(처음 찾기에 쓴 횟수로 바로 «못 찾음»이 되지 않게 — 재검토 1205)
                _findT.Start();
                return false;
            }
            if ((DateTime.UtcNow - _posAt).TotalSeconds < 1) return true;
            // 쉰 뒤 다시 자리를 본다 — 1분 · 2분 · 4분 … 15분까지(재는 값이 늘 어긋나는 화면에서 1분마다 깜빡이지 않게 — 재검토 1205)
            if (_rectOff && (DateTime.UtcNow - _rectOffAt).TotalMinutes > Math.Min(15, 1 << Math.Min(4, _rectOffN - 1))) { _rectOff = false; _moved.Clear(); }
            bool vis = W.IsWindowVisible(_hw), ico = W.IsIconic(_hw);
            // 자리는 목표가 그대로일 때만 견준다 — 도킹 칸이 움직인 틱은 아래 자리 맞추기가 할 일(검토 1205: 새 목표와 견줘 거짓 «되살림»이 쌓였다)
            bool off = !_rectOff && r == _last && W.Rect(_hw) is { } now && (Math.Abs(now.X - r.X) > 8 || Math.Abs(now.Y - r.Y) > 8 || Math.Abs(now.Width - r.Width) > 8 || Math.Abs(now.Height - r.Height) > 8);
            if (vis && !ico && !off) return true;
            if (!vis || ico || (DateTime.UtcNow - _healAt).TotalSeconds > 5)
                PipeLog.Line($"[EPANET 도킹] 창을 되살림 — 보임 {vis} · 최소화 {ico} · 자리 다름 {off} · 맨 위 {W.IsTopmost(_hw)}");
            _healAt = DateTime.UtcNow;
            if (off && vis && !ico)
            {
                // 자리만 다른 것이 10초에 4번 넘게 되풀이되면(재는 값이 늘 어긋나는 화면) 자리 보기를 그만둔다 — 끝없이 옮기며 깜빡이지 않게
                _moved.Enqueue(DateTime.UtcNow);
                while (_moved.Count > 0 && (DateTime.UtcNow - _moved.Peek()).TotalSeconds > 10) _moved.Dequeue();
                if (_moved.Count > 4)
                {
                    _rectOff = true; _rectOffAt = DateTime.UtcNow; _rectOffN++;
                    PipeLog.Line($"[EPANET 도킹] 자리 다름이 되풀이됨 → {Math.Min(15, 1 << Math.Min(4, _rectOffN - 1))}분 동안 자리 보기 그만(보임 · 최소화만 봄)");
                    return true;
                }
            }
            if (ico) W.ShowWindowAsync(_hw, W.SW_RESTORE);
            _shown = false;
            return true;
        }

        /// <summary>도킹 자리(_area)의 화면 자리에 EPANET 을 맞춘다 · 맨 위 다루기. 창 다루기는 모두 비동기(SWP_ASYNCWINDOWPOS) — EPANET 이 바빠도 캐드가 안 멈춤.</summary>
        internal void Track()
        {
            try
            {
                if (_hw == IntPtr.Zero) return;
                if (!Alive) { Gone(quiet: false); return; }
                if (W.IsHungAppWindow(_hw))
                {
                    if (!_hungSaid) { _hungSaid = true; Say("EPANET 응답 없음 — 기다리는 중"); }
                    if (_top) { _top = false; W.SetWindowPos(_hw, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS); }      // 멈춘 창이 다른 창을 가리지 않게
                    return;
                }
                if (_hungSaid) { _hungSaid = false; Say("EPANET 다시 응답함"); }
                // ★[JACK 1205 창 분리] 상태를 바꿈 → EPANET 을 다시 띄우지 않고 지금 창을 그대로 옮긴다 — EPANET 이 한가할 때만(스타일 바꾸기는 상대 창을 기다림) ·
                //   닫는 중이면 닫기가 끝나거나 취소된 뒤. 옮기기 전까지는 창의 지금 모양대로 다룬다(AsFree — 검토 1205: 고른 값으로 다루면 맨 위 · 테두리가 엇갈림)
                bool apply = _modeDirty && !_closing;
                if (apply) { try { apply = _pr!.WaitForInputIdle(0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }
                if (apply)
                {
                    // 붙이기 전에 분리 창의 최소화 · 최대화를 먼저 푼다(다음 틱에 도킹 모양으로) — 0.5초에 한 번 · 3번까지
                    if (!Free && _modeN < 3 && (W.IsZoomed(_hw) || W.Tops(_pr!.Id).Any(d => W.IsIconic(d) && W.IsWindowVisible(d))))
                    {
                        if ((DateTime.UtcNow - _modeAt).TotalMilliseconds > 500) { _modeAt = DateTime.UtcNow; _modeN++; Restore(unzoom: true); }
                    }
                    else
                    {
                        _modeDirty = false;
                        _last = System.Drawing.Rectangle.Empty; _top = false; _rectOff = false; _rectOffN = 0; _moved.Clear();
                        if (Free) { Undress(); _shown = false; }
                        else { _shown = true; Dress(); }      // 지금 보이는 창 — 다른 도면 · 칸이 안 보이면 아래에서 숨김(작업표시줄 숨기기가 주 창을 숨겼으면 Dress 가 _shown 을 끔)
                        PipeLog.Line("[EPANET 도킹] " + (Free ? "창 분리로 옮김" : "도킹으로 옮김"));
                    }
                }
                ShowArea();
                if (AsFree)
                {
                    // 분리 = 보통 창: 따라가기 · 자리 맞춤 · 맨 위 · 숨기기 · 작업표시줄 숨기기 · 대화창 맨 위 올리기를 하지 않는다(사용자가 옮기고 · 크기 · 최대화 · 최소화).
                    //   주 창이 새로 만들어졌으면(라자루스) 다시 찾기만 — 통로 · 고르기가 새 창에 이어지게(닫는 중이면 안 찾음 — Heal 과 같은 규칙)
                    if (!_closing && !W.IsWindow(_hw))
                    {
                        PipeLog.Line("[EPANET 도킹] 분리 — 주 창이 없어짐(프로세스는 삶) → 다시 찾음");
                        _hw = IntPtr.Zero; _refind = true; _tries = 0;
                        _findT.Start();
                    }
                    return;
                }
                IntPtr acad = AcadApp.MainWindow.Handle;
                var src = PresentationSource.FromVisual(_area);
                // ★[JACK 1205 «홈으로 돌아가서 EPANET모드 눌렀는데 여전히 도킹창에 기존EPANET이 남아있어»] 연동 중인 도면이 아니면 숨김(그 도면으로 오면 다시 보임)
                bool visible = src != null && _area.IsVisible && _area.ActualWidth > 20 && _area.ActualHeight > 20 && !W.IsIconic(acad) && !Away;
                if (!visible)
                {
                    if (_shown) { W.ShowWindowAsync(_hw, W.SW_HIDE); _shown = false; }
                    // ★[검토 1205] 숨길 때는 맨 위도 푼다 — EPANET 의 대화 · 알림 창(_dlg)이 다른 도면 위에 떠 있지 않게(앞 창 바로 뒤로 · 아래 맨 위 풀기와 같은 길).
                    //   다른 도면(Away)뿐 아니라 캐드 최소화 · 칸 숨김도(재검토 N8 — 그때 대화창이 다른 프로그램 위에 남지 않게). 다시 보이면 아래 규칙(ours != _top)대로 다시 걸린다
                    if (_top || _dlg.Count > 0)
                    {
                        IntPtr fg0 = W.GetForegroundWindow();
                        W.GetWindowThreadProcessId(fg0, out uint fpid0);
                        foreach (var d in _dlg.Append(_hw))
                        {
                            W.SetWindowPos(d, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                            if (fg0 != IntPtr.Zero && fpid0 != _pr!.Id) W.SetWindowPos(d, fg0, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                        }
                        _dlg.Clear(); _top = false;
                    }
                    return;
                }
                var p0 = _area.PointToScreen(new Point(0, 0));
                var p1 = _area.PointToScreen(new Point(_area.ActualWidth, _area.ActualHeight));
                var r = new System.Drawing.Rectangle((int)Math.Round(p0.X), (int)Math.Round(p0.Y), (int)Math.Round(p1.X - p0.X), (int)Math.Round(p1.Y - p0.Y));
                if (_shown && !Heal(r)) return;
                if (r != _last || !_shown)
                {
                    W.SetWindowPos(_hw, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, W.SWP_NOZORDER | W.SWP_NOACTIVATE | W.SWP_SHOWWINDOW | W.SWP_FRAMECHANGED | W.SWP_ASYNCWINDOWPOS);
                    if (r.Size != _last.Size) { _arrange.Stop(); _arrange.Start(); }
                    _last = r; _shown = true; _posAt = DateTime.UtcNow;
                }
                // 맨 위: 캐드나 EPANET 이 앞이고 캐드에 모달 창이 없을 때만(다른 프로그램 · 캐드 대화창을 가리지 않게)
                IntPtr fg = W.GetForegroundWindow();
                W.GetWindowThreadProcessId(fg, out uint fpid);
                bool ours = (fpid == Environment.ProcessId || fpid == _pr!.Id) && W.IsWindowEnabled(acad);      // 닫는 중에도(저장 물음이 캐드 뒤에 숨지 않게 — 재검토 1204)
                if (ours != _top)
                {
                    _top = ours;
                    if (ours) W.SetWindowPos(_hw, W.HWND_TOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                    else
                    {
                        // 맨 위를 풀면 «보통 창들 맨 위»에 놓인다(Win32) → 앞 창 바로 뒤로 넣어 그 창(캐드 대화창 · 다른 프로그램)을 가리지 않게
                        foreach (var d in _dlg.Append(_hw))
                        {
                            W.SetWindowPos(d, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                            if (fg != IntPtr.Zero && fpid != _pr.Id) W.SetWindowPos(d, fg, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                        }
                        _dlg.Clear();
                    }
                }
                // 작업표시줄 단추가 다시 생겼으면(새 창 · EPANET 이 스타일을 되돌림) 2초에 한 번 다시 없앤다 — EPANET 이 한가할 때만(바쁠 때 스타일 바꾸기는 캐드를 세운다)
                if ((DateTime.UtcNow - _tbAt).TotalSeconds > 2)
                {
                    _tbAt = DateTime.UtcNow;
                    bool idle = false;
                    try { idle = _pr!.WaitForInputIdle(0); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    if (idle && W.Tops(_pr!.Id).Any(W.OnTaskbar)) HideFromTaskbar();
                }
                // EPANET 의 대화 · 알림 창도 맨 위로(주 창 뒤에 숨어 EPANET 을 잠그지 않게 — 시험 4 · 5판)
                if (_top)
                {
                    // ★[JACK 1205 스샷 «모형뷰를 누르면 EPANET 쪽 창이 회색»] 커스텀(라자루스) EPANET 은 뒤로 갈 때(WM_ACTIVATEAPP 0) 제 창들의 맨 위를
                    //   스스로 푼다(LCL RemoveStayOnTopFlags — 원본 델파이 EPANET 은 안 그럼 · 1205 실험으로 확인). 캐드는 «이미 맨 위»로 알고 다시 안 걸어
                    //   캐드 창 뒤로 가려졌다 → 풀렸으면 다시 건다(0.3초에 한 번까지 — 바쁜 EPANET 에 비동기 요청이 쌓이지 않게).
                    bool again = (DateTime.UtcNow - _topAt).TotalMilliseconds > 300;
                    // «☰ 모든 기능» 메뉴가 열려 있으면 안 올림(메뉴가 EPANET 뒤로 숨지 않게 — 검토 1206)
                    if (again && !_menuOpen && !W.IsTopmost(_hw)) { _topAt = DateTime.UtcNow; W.SetWindowPos(_hw, W.HWND_TOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS); }
                    _dlg.RemoveWhere(d => !W.IsWindowVisible(d));
                    foreach (var d in W.Tops(_pr.Id))
                    {
                        if (d == _hw || !W.IsWindowVisible(d) || W.Cls(d) == "TApplication") continue;
                        if (_dlg.Contains(d) && (!again || W.IsTopmost(d))) continue;
                        W.SetWindowPos(d, W.HWND_TOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS);
                        _dlg.Add(d);
                    }
                }
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 자리 맞춤 — " + ex.Message); }
        }

        /// <summary>EPANET 이 꺼졌다 — 정리.</summary>
        private void Gone(bool quiet)
        {
            Reset();
            _hint.Text = "EPANET 꺼짐 — [다시 보내기]로 다시 열기";
            ShowArea();      // ★[JACK 1206] 카드로(EPANET 없이도 해석 · 점검 · 내보내기)
            if (!quiet) Say("EPANET 꺼짐");
        }

        // ── 고른 것 · 해석 지켜보기
        /// <summary>지난번에 보인 다른 DH 도킹 창 수(늘어난 순간을 잡는다).</summary>
        private int _othersSeen = int.MaxValue;      // 처음 · 붙인 직후 한 번은 «그때 떠 있던 창»을 기준으로만 삼는다(3D 보기가 떠 있는 채 붙여도 바로 떼지 않게)
        /// <summary>
        /// ★[JACK 1211 «EPANET 이 도킹팝업에 붙은 상태에서 원지반 가져오기나 다른 도킹팝업을 부르면 겹쳐져서 이상해지는데 —
        ///   이 경우에는 자동연동을 끄고 EPANET 을 자동으로 분리시켜»] 붙어 있는 동안 다른 DH 도킹 창(부지정지 것 포함 — 두 애드인이 함께 쓰는 목록)이
        /// 새로 보이면 연동을 끄고 창 분리로 바꾼다. 이미 분리면 아무것도 안 함. 다시 붙이기 · 연동 켜기는 사람이.
        /// </summary>
        private void OtherDockCheck()
        {
            int n = 0; string who = "";
            try
            {
                if (AppDomain.CurrentDomain.GetData("DH.Dock.All") is List<(PaletteSet Ps, string Name)> all)
                    foreach (var o in all.ToArray())
                    {
                        if (ReferenceEquals(o.Ps, _ps) || o.Name == "3D 보기") continue;      // 3D 보기는 옆에 나란히 붙어 안 겹친다(DhDock.Keep3D)
                        try { if (o.Ps.Visible) { n++; who = o.Name; } } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                    }
            }
            catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            bool grew = n > _othersSeen;
            _othersSeen = n;
            if (grew && !Free && !_closing)
            {
                PipeLog.Line($"[EPANET 도킹] 다른 도킹 창 «{who}» 열림 → 창 분리 · 연동 끔");
                SetFree(true);      // 창만 옮김(도면을 안 건드림) — 바로
                _unlinkDue = EpaDockLink.Linked;
                Say($"«{who}» 열림 → EPANET 창 분리" + (_unlinkDue ? " · 연동 끔" : ""));
            }
            // [독립 검토 1211] 연동 끄기는 도면을 건드린다(위성지도 · 기호 걷기) — 다른 명령이 점을 묻는 도중에는 미루고, 단추와 똑같이 걷기 명령까지
            //   (아직 안 넣은 새 선을 관 자료에 넣고 결과 · 절점 기호를 걷음 — JACK 1207 «연동을 끄면 관망해석 객체를 걷음»)
            if (!_unlinkDue) return;
            if (!EpaDockLink.Linked) { _unlinkDue = false; return; }
            try { if (Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE")) != 0) return; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); return; }
            _unlinkDue = false;
            EpaDockLink.SetLinked(false);
            ShowLink();
            EpaDockCards.Send("DHEPADOCKCLEAN");
        }
        private bool _unlinkDue;
        private void Poll()
        {
            OtherDockCheck();
            if (!Alive || _hw == IntPtr.Zero) return;
            if (Free && !_modeDirty && !_closing) WatchFree(now: false);      // ★[JACK 1205 창 분리] 사용자가 바꾼 창 크기 → 지도 · 브라우저 다시 깔기 · 자리 기억
            Pin();      // 바쁨으로 못 보낸 고정 풀기 · 걸기를 다시(이미 받아졌으면 아무것도 안 함)
            EpaDockTools.TimeRetry();      // ★[시각 맞추기 1206] 바빠서 못 보낸 TIME 을 다시(3초까지)
            if (EpaDockTools.TimeWant >= 0) TimeTry();      // 캐드가 바빠서 못 그린 EPANET 시각을 다시
            if (_dh) return;      // 커스텀 EPANET 은 고르기(SEL) · 해석(RUN)을 통로로 알려 준다 — 지켜보면 두 번 받는다
            // ② EPANET 에서 고른 것 = 속성 창 제목(«Junction 11» · «Pipe 110» …) — 속성 창이 열려 있을 때만 바뀐다(Uinput.UpdateEditor)
            foreach (var d in W.Tops(_pr!.Id))
            {
                if (W.Cls(d) != "TPropEditForm" || !W.IsWindowVisible(d)) continue;
                string t = W.Txt(d);
                if (t == _title) break;
                _title = t;
                int sp = t.IndexOf(' ');
                if (sp > 0)
                {
                    string kind = t[..sp], id = t[(sp + 1)..].Trim();
                    if (kind is "Junction" or "Reservoir" or "Tank" or "Pipe" or "Pump" or "Valve" && id.Length > 0) EpaDockLink.Highlight(kind, id);
                }
                break;
            }
            // ③ EPANET 의 해석 = 이 EPANET 의 TEMP 폴더 — Run 마다 옛 것을 지우고 새 이름으로 만든다(Fmain.RunSimulation)
            //   → 가장 새 결과(이진 · 표식) + 그보다 먼저 쓴 가장 새 INP([TITLE] · 보낸 관망 표식이 지금 것)
            var cur = EpaDockLink.Cur;
            if (cur == null || _tmp.Length == 0 || !Directory.Exists(_tmp)) return;
            var outs = new List<(string F, DateTime T, long L)>();
            var inps = new List<(string F, DateTime T)>();
            foreach (string f in Directory.EnumerateFiles(_tmp))
            {
                try
                {
                    var info = new FileInfo(f);
                    if (!info.Exists || info.Length < 16) continue;
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var head = new byte[8]; int n = fs.Read(head, 0, 8);
                    if (n >= 4 && BitConverter.ToInt32(head, 0) == EpaOutFile.Magic) outs.Add((f, info.LastWriteTimeUtc, info.Length));
                    else if (n >= 7 && Encoding.ASCII.GetString(head, 0, 7) == "[TITLE]") inps.Add((f, info.LastWriteTimeUtc));
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            }
            if (outs.Count == 0 || inps.Count == 0) return;
            // 엔진의 수리 임시 파일도 같은 표식으로 시작한다 — 새 것부터 차례로 보고 «온전한 결과»인 첫 것을 쓴다
            foreach (var o in outs.OrderByDescending(o => o.T))
            {
                var stamp = (o.T, o.L);
                if (stamp == _outStamp) return;                 // 이미 받은 해석
                if (_bad.Contains((o.F, o.T, o.L))) continue;   // 전에 못 읽은 것 — 다시 안 봄
                if (stamp != _outSeen) { _outSeen = stamp; return; }      // 쓰는 중일 수 있다 — 다음 번에 같으면(다 썼으면) 받는다
                var inp = inps.Where(i => i.T <= o.T.AddSeconds(1)).OrderByDescending(i => i.T).FirstOrDefault();
                if (inp.F == null) return;
                string inpText;
                using (var src = new FileStream(inp.F, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var rd = new StreamReader(src, HydroRunner.InpEncoding())) inpText = rd.ReadToEnd();
                if (EpaDockInp.TokenOf(inpText) != cur.Token)
                {
                    _bad.Add((o.F, o.T, o.L));
                    Say("EPANET 의 해석이 보낸 관망이 아님(EPANET 에서 다른 파일을 열었음?) — 도면에 안 넣음 · [다시 보내기]");
                    return;
                }
                string? why = Keep(cur, inpText, o.F);
                if (why != null)
                {
                    _bad.Add((o.F, o.T, o.L));
                    PipeLog.Line($"[EPANET 도킹] 결과 후보 건너뜀 — {Path.GetFileName(o.F)} · {why}");
                    continue;
                }
                _outStamp = stamp;
                // 연동이 누른 Run 이면 결과 알림 창(Run Status)의 OK 를 저절로
                if (_autoClose)
                {
                    _autoClose = false;
                    IntPtr sim = W.Tops(_pr!.Id).FirstOrDefault(h => W.Cls(h) == "TSimulationForm" && W.IsWindowVisible(h));
                    IntPtr ok = sim == IntPtr.Zero ? IntPtr.Zero : W.Kids(sim).FirstOrDefault(h => W.Cls(h) == "TButton" && W.Txt(h).Replace("&", "").Equals("OK", StringComparison.OrdinalIgnoreCase));
                    if (ok != IntPtr.Zero) W.Click(ok);
                }
                PipeLog.Line($"[EPANET 도킹] 해석 받음 — {Path.GetFileName(o.F)} {o.L:N0} B");
                return;
            }
        }

        internal void Edit(bool node, string id)
        {
            if (_hw == IntPtr.Zero || !Alive || _closing) return;
            if (!_dh || !_capEdit) { Find(node, id); return; }
            bool ok = SendLink((node ? "EDIT NODE " : "EDIT LINK ") + id);
            Say(ok ? $"도면에서 두 번 누른 것 → EPANET 속성 창: {(node ? "Node" : "Link")} {id}" : "EPANET 에 속성 창 열기를 못 보냄(바쁨)");
        }

        // ── 도면 → EPANET: 찾기 창(Map Finder)
        internal void Find(bool node, string id)
        {
            if (_hw == IntPtr.Zero || !Alive || _closing) return;
            // 커스텀 EPANET = 찾기 창 없이 바로 고름(되돌려 보내는 SEL 없음 — 되먹임 막기는 EPANET 쪽)
            if (_dh)
            {
                bool ok = SendLink((node ? "SELECT NODE " : "SELECT LINK ") + id);
                Say(ok ? $"도면에서 고른 것 → EPANET 에서 고름: {(node ? "Node" : "Link")} {id}" : "EPANET 에 고르기를 못 보냄(바쁨)");
                return;
            }
            if (_findId == 0) return;
            _seek?.Stop(); _hide?.Stop();          // 앞 찾기의 차례가 뒤 찾기의 창을 닫지 않게
            W.PostMessage(_hw, W.WM_COMMAND, (IntPtr)_findId, IntPtr.Zero);         // View › Find… — 창을 띄움
            int step = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _seek = t;
            t.Tick += (_, _) =>
            {
                step++;
                try
                {
                    if (!Alive) { t.Stop(); return; }
                    IntPtr ff = W.Tops(_pr!.Id).FirstOrDefault(h => W.Cls(h) == "TFindForm" && W.IsWindowVisible(h));
                    if (ff == IntPtr.Zero) { if (step > 15) t.Stop(); return; }
                    t.Stop();
                    var kids = W.Kids(ff);
                    IntPtr radio = kids.FirstOrDefault(h => W.Cls(h) == "TGroupButton" && W.Txt(h).Replace("&", "") == (node ? "Node" : "Link"));
                    IntPtr edit = kids.FirstOrDefault(h => W.Cls(h) == "TEdit");
                    IntPtr btn = kids.FirstOrDefault(h => W.Cls(h) == "TButton" && W.Txt(h).Replace("&", "").StartsWith("Find", StringComparison.OrdinalIgnoreCase));
                    if (edit == IntPtr.Zero || btn == IntPtr.Zero) { PipeLog.Line("[EPANET 도킹] 찾기 창 부품 못 찾음"); return; }
                    // 단추 누르기 = 부모에 WM_COMMAND(BN_CLICKED) — BM_CLICK 은 대화창이 앞이 아니면 안 먹을 수 있다(검토 1204) · 보내 놓고 안 기다림
                    if (radio != IntPtr.Zero) W.Click(radio);
                    W.SetText(edit, id);
                    W.Click(btn);
                    // 찾은 뒤 찾기 창은 숨긴다(닫기 = 숨기기 · 강조는 지도에 남음)
                    var hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    _hide = hide;
                    hide.Tick += (_, _) => { hide.Stop(); W.PostMessage(ff, W.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); };
                    hide.Start();
                    Say($"도면에서 고른 것 → EPANET 에서 찾음: {(node ? "Node" : "Link")} {id}");
                }
                catch (System.Exception ex) { t.Stop(); PipeLog.Line("[EPANET 도킹] 찾기 — " + ex.Message); }
            };
            t.Start();
        }

        // ── 끄기
        /// <summary>EPANET 을 닫는다 — 닫기를 보내고 실제로 꺼질 때까지 따라간다(저장 물음 · 취소). force = 강제로 끔.</summary>
        internal void Stop(bool force)
        {
            try
            {
                _pending = "";
                if (!Alive) { Gone(quiet: true); return; }
                if (force)
                {
                    KillOurs();
                    PipeLog.Line("[EPANET 도킹] 강제로 닫음");
                    Say("EPANET 강제로 닫음");
                    return;      // 꺼진 것은 다음 자리 맞춤 · 기다리기에서 정리
                }
                AskClose();
                _waitN = 0; _wait.Start();
                Say("EPANET 닫는 중… (저장 물음이 뜨면 답하기 · [EPANET 닫기] 한 번 더 = 강제로)");
                PipeLog.Line("[EPANET 도킹] 닫기");
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 닫기 — " + ex.Message); }
        }

        /// <summary>캐드가 끝나려 함 — EPANET 은 작업 묶음이 캐드와 함께 끈다(여기서 닫으면 캐드 종료를 취소해도 EPANET 이 꺼져 버린다). 맨 위만 푼다(종료 물음을 안 가리게).</summary>
        internal void Quitting()
        {
            try { if (_hw != IntPtr.Zero && Alive) W.SetWindowPos(_hw, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS); _top = false; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
    }

    /// <summary>캐드가 쥔 작업 묶음 — 캐드가 끝나면(비정상 종료 포함) 묶음 안의 EPANET 도 꺼진다(시험 1판: 캐드가 꺼진 뒤 EPANET 이 «1400 잘못된 창 핸들» 창을 끝없이 띄움).</summary>
    private static class Job
    {
        private static IntPtr _job;
        [StructLayout(LayoutKind.Sequential)] private struct BASIC { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)] private struct IO { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)] private struct EXT { public BASIC Basic; public IO Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr a, string? name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int cls, ref EXT info, uint size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);

        public static void Bind(Process p)
        {
            if (_job == IntPtr.Zero)
            {
                var j = CreateJobObject(IntPtr.Zero, null);
                if (j == IntPtr.Zero) throw new InvalidOperationException("CreateJobObject " + Marshal.GetLastWin32Error());
                var info = new EXT(); info.Basic.LimitFlags = 0x2000;      // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(j, 9, ref info, (uint)Marshal.SizeOf<EXT>())) throw new InvalidOperationException("SetInformationJobObject " + Marshal.GetLastWin32Error());
                _job = j;
            }
            if (!AssignProcessToJobObject(_job, p.Handle)) throw new InvalidOperationException("AssignProcessToJobObject " + Marshal.GetLastWin32Error());
        }
    }

    /// <summary>윈도우 함수.</summary>
    private static class W
    {
        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8, WS_EX_TOPMOST = 0x8;
        public static bool IsTopmost(IntPtr h) => (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        public const int WS_EX_APPWINDOW = 0x40000, WS_EX_TOOLWINDOW = 0x80, SW_SHOWNA = 8;
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
        /// <summary>작업표시줄 단추가 생기는 창인가(Win32 규칙: 보이는 맨 위 창 가운데 APPWINDOW 이거나 · 주인 창이 없고 TOOLWINDOW 가 아니면).</summary>
        public static bool OnTaskbar(IntPtr h)
        {
            if (!IsWindowVisible(h)) return false;
            int ex = GetWindowLong(h, GWL_EXSTYLE);
            return (ex & WS_EX_APPWINDOW) != 0 || (GetWindow(h, 4 /*GW_OWNER*/) == IntPtr.Zero && (ex & WS_EX_TOOLWINDOW) == 0);
        }
        public const int WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000), WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000,
                         WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
        public const uint WM_CLOSE = 0x0010, WM_COMMAND = 0x0111, WM_SETTEXT = 0x000C, MF_BYPOSITION = 0x400;
        public const int SW_HIDE = 0;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20, SWP_SHOWWINDOW = 0x40, SWP_ASYNCWINDOWPOS = 0x4000;
        public static readonly IntPtr HWND_TOPMOST = new(-1), HWND_NOTOPMOST = new(-2);

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern IntPtr GetMenu(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr m);
        [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr m, int pos);
        [DllImport("user32.dll")] private static extern uint GetMenuItemID(IntPtr m, int pos);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuString(IntPtr m, uint item, StringBuilder s, int n, uint flags);

        // 통로(WM_COPYDATA) — 64비트 캐드 ↔ 32비트 EPANET 사이도 윈도우가 옮겨 준다
        [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)] private static extern IntPtr SendMessageTimeoutCds(IntPtr h, uint m, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        public const int SW_RESTORE = 9;
        /// <summary>창의 화면 자리(못 읽으면 null).</summary>
        public static System.Drawing.Rectangle? Rect(IntPtr h) => GetWindowRect(h, out var q) ? new System.Drawing.Rectangle(q.L, q.T, q.R - q.L, q.B - q.T) : null;

        // ★[JACK 1205 창 분리] 보통 창 다루기 · 모니터
        public const int SW_MAXIMIZE = 3, SW_SHOWNOACTIVATE = 4, SC_RESTORE = 0xF120;
        public const uint WM_SYSCOMMAND = 0x0112;
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        private delegate bool MonitorProc(IntPtr mon, IntPtr hdc, IntPtr rc, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc f, IntPtr data);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        /// <summary>모니터 하나 — 전체 자리 · 일터(작업표시줄을 뺀 자리).</summary>
        public readonly record struct Mon(System.Drawing.Rectangle Bounds, System.Drawing.Rectangle Work);

        public static List<Mon> Monitors()
        {
            static System.Drawing.Rectangle R(RECT q) => new(q.L, q.T, q.R - q.L, q.B - q.T);
            var list = new List<Mon>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(m, ref mi)) list.Add(new Mon(R(mi.rcMonitor), R(mi.rcWork)));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static System.Drawing.Point Mid(System.Drawing.Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormal; }
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);

        /// <summary>
        /// 창의 보통 크기 자리(최소화 · 최대화 전 — rcNormalPosition) 를 화면 좌표로(못 읽으면 null). 도구 창이 아니면 «작업 영역 좌표»(기본 모니터 일터의 왼쪽 위 = 0,0)라
        /// 기본 모니터의 일터만큼 옮긴다(작업표시줄이 위 · 왼쪽에 있을 때 차이).
        /// </summary>
        public static System.Drawing.Rectangle? NormalRect(IntPtr h, List<Mon> mons)
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(h, ref wp)) return null;
            var r = new System.Drawing.Rectangle(wp.rcNormal.L, wp.rcNormal.T, wp.rcNormal.R - wp.rcNormal.L, wp.rcNormal.B - wp.rcNormal.T);
            if (r.Width <= 0 || r.Height <= 0) return null;
            int pi = mons.FindIndex(m => m.Bounds.X == 0 && m.Bounds.Y == 0);
            if ((GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0 && pi >= 0) r.Offset(mons[pi].Work.X - mons[pi].Bounds.X, mons[pi].Work.Y - mons[pi].Bounds.Y);
            return r;
        }

        /// <summary>그 점이 있는 모니터(없으면 -1).</summary>
        public static int MonitorAt(List<Mon> mons, System.Drawing.Point p) => mons.FindIndex(m => m.Bounds.Contains(p));

        /// <summary>그 점에서 가장 가까운 모니터(일터까지의 거리).</summary>
        public static int Nearest(List<Mon> mons, System.Drawing.Point p)
        {
            int best = 0; long bd = long.MaxValue;
            for (int i = 0; i < mons.Count; i++)
            {
                var w = mons[i].Work;
                long dx = p.X < w.Left ? w.Left - p.X : p.X > w.Right ? p.X - w.Right : 0, dy = p.Y < w.Top ? w.Top - p.Y : p.Y > w.Bottom ? p.Y - w.Bottom : 0;
                if (dx * dx + dy * dy < bd) { bd = dx * dx + dy * dy; best = i; }
            }
            return best;
        }

        /// <summary>창의 제목줄 쪽(위 40 px 띠)이 어느 모니터 일터에 넉넉히(100 × 20 px 넘게) 보이는가 — 아니면 «화면 밖».</summary>
        public static bool Shows(System.Drawing.Rectangle r, List<Mon> mons)
        {
            var top = new System.Drawing.Rectangle(r.X, r.Y, r.Width, 40);
            return mons.Any(m => System.Drawing.Rectangle.Intersect(top, m.Work) is { Width: >= 100, Height: >= 20 });
        }

        /// <summary>r 을 일터 안으로(일터보다 크면 줄이고 · 너무 작으면 400 × 300 까지 키움).</summary>
        public static System.Drawing.Rectangle Fit(System.Drawing.Rectangle r, System.Drawing.Rectangle work)
        {
            int w = Math.Min(Math.Max(r.Width, 400), work.Width), h = Math.Min(Math.Max(r.Height, 300), work.Height);
            return new System.Drawing.Rectangle(Math.Clamp(r.X, work.Left, work.Right - w), Math.Clamp(r.Y, work.Top, work.Bottom - h), w, h);
        }

        /// <summary>글 보내기 — 상대가 멈췄거나 1초 안에 답이 없으면 그만(캐드가 안 멈춤). 돌려줌 = 1 받음 · 0 거절(모르는 상대) · -1 바쁨(시간 넘김 · 응답 없음).</summary>
        /// <summary>★[JACK 1211] 다른 실에서 오래 기다려도 되는 보내기(SMTO_NORMAL — 다시 읽는 동안 «응답 없음»으로 끊기지 않게) · 화면 실에서는 쓰지 말 것.</summary>
        public static int SendCopyDataWait(IntPtr to, IntPtr from, ref COPYDATASTRUCT cds, uint waitMs)
        {
            IntPtr ok = SendMessageTimeoutCds(to, 0x004A, from, ref cds, 0x0 /*SMTO_NORMAL*/, waitMs, out IntPtr res);
            if (ok == IntPtr.Zero) return Marshal.GetLastWin32Error() is 1460 /*ERROR_TIMEOUT*/ or 0 ? -1 : 0;
            return res != IntPtr.Zero ? 1 : 0;
        }

        public static int SendCopyData(IntPtr to, IntPtr from, ref COPYDATASTRUCT cds, uint waitMs = 1000)
        {
            IntPtr ok = SendMessageTimeoutCds(to, 0x004A, from, ref cds, 0x2 /*SMTO_ABORTIFHUNG*/, waitMs, out IntPtr res);
            if (ok == IntPtr.Zero) return Marshal.GetLastWin32Error() is 1460 /*ERROR_TIMEOUT*/ or 0 ? -1 : 0;      // 응답 없음(SMTO_ABORTIFHUNG)은 오류 번호 0
            return res != IntPtr.Zero ? 1 : 0;
        }

        /// <summary>그 프로그램의 보이는 창 중 메뉴가 있는 가장 큰 창(커스텀 EPANET 의 주 창 — HELLO 를 못 받았을 때).</summary>
        public static IntPtr FindMenuWindow(int pid)
        {
            IntPtr best = IntPtr.Zero; long area = 0;
            foreach (var h in Tops(pid))
            {
                if (!IsWindowVisible(h) || GetMenu(h) == IntPtr.Zero || !GetWindowRect(h, out var r)) continue;
                long a = (long)(r.R - r.L) * (r.B - r.T);
                if (a > area) { area = a; best = h; }
            }
            return best;
        }

        public static string Cls(IntPtr h) { if (h == IntPtr.Zero) return ""; var s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }
        public static string Txt(IntPtr h) { if (h == IntPtr.Zero) return ""; var s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }

        /// <summary>글 넣기 — 다른 프로그램의 칸이라 오래 걸리면(멈춤) 1초에 그만.</summary>
        public static void SetText(IntPtr h, string text) => SendMessageTimeout(h, WM_SETTEXT, IntPtr.Zero, text, 0x2 /*SMTO_ABORTIFHUNG*/, 1000, out _);

        /// <summary>단추 누르기 = 부모 창에 WM_COMMAND(BN_CLICKED · 컨트롤 번호) — VCL 이 그 단추의 Click 으로 받는다. 보내 놓고 안 기다림.</summary>
        public static void Click(IntPtr button)
        {
            IntPtr parent = GetParent(button);
            int id = GetDlgCtrlID(button);
            PostMessage(parent, WM_COMMAND, (IntPtr)(id & 0xFFFF), button);      // HIWORD = BN_CLICKED(0)
        }

        public static List<IntPtr> Tops(int pid)
        {
            var list = new List<IntPtr>();
            EnumWindows((h, _) => { GetWindowThreadProcessId(h, out uint p); if (p == pid) list.Add(h); return true; }, IntPtr.Zero);
            return list;
        }

        public static List<IntPtr> Kids(IntPtr parent)
        {
            var list = new List<IntPtr>();
            EnumChildWindows(parent, (h, _) => { list.Add(h); return true; }, IntPtr.Zero);
            return list;
        }

        public static IntPtr FindMain(int pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint p);
                if (p != pid || !IsWindowVisible(h)) return true;
                if (Cls(h) == "TMainForm") { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>메뉴(하위까지)에서 글이 name 인 항목의 명령 번호 — 없으면 0(«&» · 단축키 글은 빼고 견줌).</summary>
        public static uint FindMenuId(IntPtr menu, string name)
        {
            if (menu == IntPtr.Zero) return 0;
            int n = GetMenuItemCount(menu);
            for (int i = 0; i < n; i++)
            {
                IntPtr sub = GetSubMenu(menu, i);
                if (sub != IntPtr.Zero) { uint r = FindMenuId(sub, name); if (r != 0) return r; continue; }
                var s = new StringBuilder(128);
                GetMenuString(menu, (uint)i, s, 128, MF_BYPOSITION);
                if (s.ToString().Split('\t')[0].Replace("&", "").Equals(name, StringComparison.OrdinalIgnoreCase)) return GetMenuItemID(menu, i);
            }
            return 0;
        }
    }
}
