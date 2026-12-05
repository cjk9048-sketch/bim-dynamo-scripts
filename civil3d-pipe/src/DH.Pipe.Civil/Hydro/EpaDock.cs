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
            // 화면을 둘로 — 처음에는 캐드 창 폭의 약 45 %(그 뒤는 JACK 이 끌어 바꾼 폭을 캐드가 기억)
            try { var r = AcadApp.MainWindow.DeviceIndependentSize; _ps.Size = new System.Drawing.Size((int)Math.Clamp(r.Width * 0.45, 600, 2200), (int)Math.Max(600, r.Height - 200)); } catch { }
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
        if (_ps == null || _host == null) { Open(inpPath); if (run) _host?.AutoRunNext(); return; }
        _host.Reload(inpPath, run);
    }

    /// <summary>도면에서 고른 것을 EPANET 에서 찾는다(찾기 창).</summary>
    internal static void Find(bool node, string id) => _host?.Find(node, id);

    /// <summary>도킹 창 위 띠의 글.</summary>
    internal static void Status(string text) => _host?.Say(text);
    /// <summary>도킹 위 [자동 분할] 단추를 지금 값(EpaDockLink.JoinOn)으로.</summary>
    internal static void ShowJoin() => _host?.ShowJoin();

    internal sealed record Run(string Token, string Inp, string Out);
    private static Run? _run;
    internal static void PutRun(Run r) => _run = r;
    internal static bool HasRun => _run != null;
    /// <summary>받아 갈 EPANET 해석이 있으면 꺼내 준다(한 번).</summary>
    internal static Run? TakeRun() { var r = _run; _run = null; return r; }

    // ───────────────────────────────────────────────────────── 도킹 창 안
    private sealed class Host : DockPanel
    {
        private readonly TextBlock _say = new() { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis };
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
            var bar = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x30, 0x36)), Height = 30, LastChildFill = true };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 4, 3) };
            // ★[JACK 1204 «EPANET 연동하기 · 연동 끊기 단추 — 연동하기 상태 시 모형탭의 관로가 실시간으로»]
            _linkBtn = Btn("EPANET 연동하기", "켜면 모형 탭에서 관로를 그리거나 · 고치거나 · 지울 때마다 EPANET 에 골격만 바로 적용(해석은 EPANET 에서 Run) · 끄면 [다시 보내기] 때만", () =>
            {
                EpaDockLink.SetLinked(!EpaDockLink.Linked);
                ShowLink();
                Say(EpaDockLink.Linked ? "연동 중 — 모형 탭의 관로 바뀜 = EPANET 골격에 바로 적용 · 해석은 EPANET 에서 Run" : "연동 끊음 — [다시 보내기] 때만 적용");
            });
            btns.Children.Add(_linkBtn);
            // ★[JACK 1205 «자동분할을 켜고 끄는 단추는 어디 있어?»] 리본의 단추는 모형 탭 EPANET 모드에만 있어 도킹 연동에서는 못 바꿨다 → 여기에도
            _joinBtn = Btn("자동 분할 켬", "켬: 선 끝을 기존 관 위에 놓으면 그 자리에서 관이 나뉘고 절점이 생김(분기) · 끔: 캐드처럼 자유롭게(정확히 겹친 끝점만 하나로) · 도면마다 저장 · 연동 중이면 곧바로 다시 적용", () => Send("DHEPADOCKJOIN"));
            btns.Children.Add(_joinBtn);
            btns.Children.Add(Btn("다시 보내기", "도면의 지금 관망으로 INP 를 다시 만들어 EPANET 으로 엶(설계 평면선을 고친 뒤)", () => Send("DHEPADOCK")));
            btns.Children.Add(Btn("결과 지우기", "도면에 그린 수리검토 결과(색 · 글)를 지움", () => Send("DHEPADOCKCLEAR")));
            btns.Children.Add(Btn("EPANET 닫기", "EPANET 을 닫음(저장 물음은 EPANET 이 물음 · 닫는 중에 한 번 더 누르면 강제로)", () => Stop(force: _closing)));
            DockPanel.SetDock(btns, Dock.Right);
            bar.Children.Add(btns);
            bar.Children.Add(_say);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);
            _area.Child = _hint;
            Children.Add(_area);
            Say("EPANET 에서 고친 뒤 Run 해야 도면에 들어감 · 속성 창을 열어 두면 고른 것이 도면에 따라옴");
            _area.SizeChanged += (_, _) => Track();
            _findT.Tick += (_, _) => Safe("주 창 찾기", FindTick);
            _follow.Tick += (_, _) => Track();
            // 도킹 폭이 바뀌면 EPANET 의 창들을 다시 깐다(Window › Arrange) — 커스텀은 통로 ARRANGE · 원본은 메뉴 명령
            _arrange.Tick += (_, _) => { _arrange.Stop(); if (_hw == IntPtr.Zero) return; if (_dh) Safe("다시 깔기", () => SendLink("ARRANGE")); else if (_arrangeId != 0) W.PostMessage(_hw, W.WM_COMMAND, (IntPtr)_arrangeId, IntPtr.Zero); };
            _poll.Tick += (_, _) => Safe("지켜보기", Poll);
            _wait.Tick += (_, _) => Safe("닫고 다시 켜기", WaitTick);
            ShowJoin();
        }

        /// <summary>타이머 안의 일은 늘 감싼다(처리 안 된 디스패처 예외는 캐드를 끝낼 수 있다 — 검토 1204).</summary>
        private void Safe(string what, Action a)
        {
            try { a(); }
            catch (System.Exception ex) { PipeLog.Line($"[EPANET 도킹] {what} — {ex.Message}"); Say($"{what} 실패 — {ex.Message}"); }
        }

        private readonly Button _linkBtn, _joinBtn;

        /// <summary>자동 분할 단추의 글 · 색을 지금 값으로(켬 = 파랑).</summary>
        internal void ShowJoin()
        {
            bool on = EpaDockLink.JoinOn;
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
        private DispatcherTimer? _expT;
        private int _expTry;

        /// <summary>EPANET 이 고쳤다 — 0.4초 모아서(잇단 고침을 한 번에) EXPORT 를 보낸다. 바빠서 못 받으면 0.8초마다 다시(20번).</summary>
        private void ExportSoon()
        {
            _expTry = 0;
            if (_expT == null)
            {
                _expT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _expT.Tick += (_, _) => Safe("EPANET 고친 것 받기", () =>
                {
                    _expT!.Stop();
                    if (!_dh || !IsAlive || !EpaDockLink.Linked) { EpaDockLink.ExportWait(false); return; }
                    string? path = EpaDockLink.ExportPath();
                    if (path == null) { EpaDockLink.ExportWait(false); return; }
                    int r = SendLinkR("EXPORT " + path);
                    if (r == -1 && ++_expTry < 20) { _expT.Interval = TimeSpan.FromMilliseconds(800); _expT.Start(); return; }
                    _expT.Interval = TimeSpan.FromMilliseconds(400);
                    if (r != 1) EpaDockLink.ExportWait(false);      // 못 보냄 — 관 위 넣기(ADDON)가 기다리지 않게
                });
            }
            _expT.Stop(); _expT.Interval = TimeSpan.FromMilliseconds(400); _expT.Start();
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
                // 받는 일은 짧게 — 처리는 디스패처에 넘긴다(EPANET 이 SendMessageTimeout 으로 기다리고 있다)
                Dispatcher.BeginInvoke(new Action(() => Safe("통로 " + text.Split(' ')[0], () => OnLink(text))));
                return new IntPtr(1);
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 통로 받기 — " + ex.Message); return IntPtr.Zero; }
        }

        /// <summary>EPANET → 캐드 글 처리.</summary>
        private void OnLink(string text)
        {
            int sp = text.IndexOf(' ');
            string verb = sp < 0 ? text : text[..sp], arg = sp < 0 ? "" : text[(sp + 1)..].Trim();
            switch (verb)
            {
                case "HELLO":
                    try { _helloHw = new IntPtr(Convert.ToInt64(arg, 16)); } catch { }
                    PipeLog.Line($"[EPANET 도킹] 통로 HELLO — 주 창 {arg}");
                    break;
                case "CAPS":
                    _capReloadRun = (" " + arg + " ").Contains(" RELOADRUN ");
                    _capExport = (" " + arg + " ").Contains(" EXPORT ");
                    PipeLog.Line($"[EPANET 도킹] 통로 CAPS — {arg}");
                    break;
                case "EXPORTED":
                    // ★[JACK 1205 «INP 를 수정했을 때 캐드에 반영» · 값 + 모양 · 고칠 때마다 바로] EPANET 이 지금 관망을 썼다 → 한가할 때 캐드에 반영(DHEPADOCKPULL)
                    EpaDockLink.ExportWait(false);
                    if (arg.Length > 0) EpaDockLink.PutPull(arg);
                    break;
                case "EXPORTFAIL":
                    EpaDockLink.ExportWait(false);
                    PipeLog.Line("[EPANET 도킹] EPANET 이 관망을 못 씀 — " + arg);
                    Say("EPANET 고친 것 못 받음 — " + arg);
                    break;
                case "SEL":
                {
                    int s2 = arg.IndexOf(' ');
                    string kind = s2 < 0 ? arg : arg[..s2], id = s2 < 0 ? "" : arg[(s2 + 1)..].Trim();
                    if (kind == "NONE" || id.Length == 0) { EpaDockLink.ClearHighlight(); break; }
                    EpaDockLink.Highlight(kind == "LINK" ? "Pipe" : "Junction", id);
                    Say($"EPANET 에서 고름 → 도면 강조: {(kind == "LINK" ? "Link" : "Node")} {id}");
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
                    PipeLog.Line("[EPANET 도킹] 통로 BYE");
                    break;
            }
        }

        /// <summary>캐드 → EPANET 글 보내기(1초 안에 답이 없으면 그만 — 캐드가 안 멈춤). 돌려줌 = 받았는가.</summary>
        internal bool SendLink(string text) => SendLinkR(text) == 1;

        /// <summary>보내기 — 1 받음 · 0 거절 · -1 바쁨(시간 넘김).</summary>
        private int SendLinkR(string text)
        {
            if (!_dh || _hw == IntPtr.Zero || !Alive || _link == null) return 0;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            IntPtr mem = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, mem, bytes.Length);
                var cds = new W.COPYDATASTRUCT { dwData = new IntPtr(DhTag), cbData = bytes.Length, lpData = mem };
                int r = W.SendCopyData(_hw, _link.Handle, ref cds);
                if (r != 1) PipeLog.Line($"[EPANET 도킹] 통로 보내기 안 됨({(r < 0 ? "바쁨" : "거절")}) — {text.Split(' ')[0]}");
                return r;
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 통로 보내기 — " + ex.Message); return 0; }
            finally { Marshal.FreeHGlobal(mem); }
        }

        private string _retryPath = "";
        private int _retryN;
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
            if (EpaDockInp.TokenOf(inpText) != cur.Token)
            {
                Say("EPANET 의 해석이 보낸 관망이 아님(EPANET 에서 다른 파일을 열었음?) — 도면에 안 넣음 · [다시 보내기]");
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
                try { File.Delete(outCopy); } catch { }
                return ex.Message;
            }
            File.WriteAllText(stem + ".inp", inpText, HydroRunner.InpEncoding());
            // 복사본이 쌓이지 않게 이 INP 의 해석은 최근 5번만 남긴다(재검토 1204)
            try
            {
                string pre = Path.GetFileNameWithoutExtension(cur.Inp) + "_EPANET해석_";
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(cur.Inp)!, pre + "*.out").OrderByDescending(File.GetLastWriteTimeUtc).Skip(5)) { try { File.Delete(f); File.Delete(Path.ChangeExtension(f, ".inp")); } catch { } }
            }
            catch { }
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
                if (r == 1) { _retryN = 0; if (run && !_capReloadRun) RunWhenFree(); return; }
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
                    PipeLog.Line("[EPANET 도킹] 통로 RELOAD — 90초 넘게 바쁨 → 안 보냄(EPANET 은 그대로)");
                    Say("EPANET 이 계속 바쁨 → 도면 바뀜 못 보냄 · EPANET 이 끝나면 [다시 보내기]");
                    return;
                }
                PipeLog.Line("[EPANET 도킹] 통로 RELOAD 거절 → 다시 열기");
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
            try { _pr!.Kill(); } catch { }
        }

        private static Button Btn(string text, string tip, Action run)
        {
            var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 0, 8, 0), FontSize = 12 };
            b.Click += (_, _) => { try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 단추 — " + ex.Message); } };
            return b;
        }

        private static void Send(string cmd)
        {
            try { AcadApp.DocumentManager.MdiActiveDocument?.SendStringToExecute("\u0003\u0003" + cmd + " ", true, false, true); } catch { }
        }

        internal void Say(string text) { try { _say.Text = text; _say.ToolTip = text; } catch { } }

        private bool Alive => _pr != null && !_pr.HasExited;
        internal bool IsAlive => Alive && _hw != IntPtr.Zero;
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
                        try { using var op = Process.GetProcessById(opid); live = !op.HasExited; } catch { }
                        if (live) continue;
                    }
                    try { Directory.Delete(old, true); } catch { }
                }
            }
            catch { }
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
            _seek?.Stop(); _hide?.Stop(); _runT?.Stop(); _retryT?.Stop(); _goT?.Stop(); _expT?.Stop();      // 앞 프로세스의 다시 보내기 · 자동 Run 이 다음 프로세스로 넘어가지 않게(검토 1204)
            _capExport = false;
            _killedByUs = false;
            _hw = IntPtr.Zero; _helloHw = IntPtr.Zero; _capReloadRun = false; _shown = false; _top = false; _closing = false; _hungSaid = false; _sawPrompt = false; _dlg.Clear(); _title = ""; _rectOff = false; _rectOffN = 0; _moved.Clear(); _refind = false; _everShown = false;
            _outStamp = default; _outSeen = default; _bad.Clear();
            _last = System.Drawing.Rectangle.Empty;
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
                W.ShowWindowAsync(d, W.SW_HIDE);
                W.SetWindowLong(d, W.GWL_EXSTYLE, (ex | W.WS_EX_TOOLWINDOW) & ~W.WS_EX_APPWINDOW);
                if (d == _hw) _shown = false;      // 다음 Track 이 도킹 자리에 다시 보임(SWP_SHOWWINDOW)
                else W.ShowWindowAsync(d, W.SW_SHOWNA);
            }
        }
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
                    try { code = _pr!.ExitCode; } catch { }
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
            try { if (!_pr!.WaitForInputIdle(0)) return; } catch { }
            _findT.Stop();
            _hw = h; _everShown = true;
            bool again = _refind; _refind = false;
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
            int st = W.GetWindowLong(h, W.GWL_STYLE);
            // 제목줄 · 테두리만 없앤 독립 창(메뉴줄은 남음) — 캐드와 엮지 않는다(엮으면 클릭이 안 감 — 시험 1 ~ 3판)
            W.SetWindowLong(h, W.GWL_STYLE, (st & ~(W.WS_CAPTION | W.WS_THICKFRAME | W.WS_SYSMENU | W.WS_MINIMIZEBOX | W.WS_MAXIMIZEBOX | W.WS_CHILD)) | W.WS_POPUP);
            W.SetWindowLongPtr(h, W.GWLP_HWNDPARENT, IntPtr.Zero);
            try { HideFromTaskbar(); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 작업표시줄 — " + ex.Message); }
            _area.Child = null;
            PipeLog.Line($"[EPANET 도킹] 겹쳐 놓음 — Arrange {_arrangeId} · Find {_findId}");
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
                IntPtr acad = AcadApp.MainWindow.Handle;
                var src = PresentationSource.FromVisual(_area);
                bool visible = src != null && _area.IsVisible && _area.ActualWidth > 20 && _area.ActualHeight > 20 && !W.IsIconic(acad);
                if (!visible) { if (_shown) { W.ShowWindowAsync(_hw, W.SW_HIDE); _shown = false; } return; }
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
                    try { idle = _pr!.WaitForInputIdle(0); } catch { }
                    if (idle && W.Tops(_pr!.Id).Any(W.OnTaskbar)) HideFromTaskbar();
                }
                // EPANET 의 대화 · 알림 창도 맨 위로(주 창 뒤에 숨어 EPANET 을 잠그지 않게 — 시험 4 · 5판)
                if (_top)
                {
                    // ★[JACK 1205 스샷 «모형뷰를 누르면 EPANET 쪽 창이 회색»] 커스텀(라자루스) EPANET 은 뒤로 갈 때(WM_ACTIVATEAPP 0) 제 창들의 맨 위를
                    //   스스로 푼다(LCL RemoveStayOnTopFlags — 원본 델파이 EPANET 은 안 그럼 · 1205 실험으로 확인). 캐드는 «이미 맨 위»로 알고 다시 안 걸어
                    //   캐드 창 뒤로 가려졌다 → 풀렸으면 다시 건다(0.3초에 한 번까지 — 바쁜 EPANET 에 비동기 요청이 쌓이지 않게).
                    bool again = (DateTime.UtcNow - _topAt).TotalMilliseconds > 300;
                    if (again && !W.IsTopmost(_hw)) { _topAt = DateTime.UtcNow; W.SetWindowPos(_hw, W.HWND_TOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS); }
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
            _area.Child = _hint; _hint.Text = "EPANET 꺼짐 — [다시 보내기]로 다시 열기";
            if (!quiet) Say("EPANET 꺼짐");
        }

        // ── 고른 것 · 해석 지켜보기
        private void Poll()
        {
            if (!Alive || _hw == IntPtr.Zero) return;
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
                catch { }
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
            try { if (_hw != IntPtr.Zero && Alive) W.SetWindowPos(_hw, W.HWND_NOTOPMOST, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE | W.SWP_ASYNCWINDOWPOS); _top = false; } catch { }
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

        /// <summary>글 보내기 — 상대가 멈췄거나 1초 안에 답이 없으면 그만(캐드가 안 멈춤). 돌려줌 = 1 받음 · 0 거절(모르는 상대) · -1 바쁨(시간 넘김 · 응답 없음).</summary>
        public static int SendCopyData(IntPtr to, IntPtr from, ref COPYDATASTRUCT cds)
        {
            IntPtr ok = SendMessageTimeoutCds(to, 0x004A, from, ref cds, 0x2 /*SMTO_ABORTIFHUNG*/, 1000, out IntPtr res);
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
