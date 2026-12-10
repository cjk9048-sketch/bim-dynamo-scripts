using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Geometry;
using DH.Pipe.Core.Geom;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1203 «절점과 관로를 더블클릭하면 EPANET처럼 팝업» · 스샷 «팝업으로 떠야 할 창이 도킹 창 밑에 떠서 불편»]
/// EPANET 의 Property Editor — 따로 떠 있는 작은 창 하나(제목 = «Junction 12»). 다른 객체를 고르면 그 창의 내용이 바뀐다.
/// </summary>
internal static class EpaProps
{
    private static Window? _w;
    private static EpaPropGrid? _pg;
    private static bool _sized;
    /// <summary>마지막으로 고른 객체의 이름표(«N:12» · «L:3») — 표 · 그래프 창이 처음 값으로 쓴다.</summary>
    internal static string Selected { get; set; } = "";

    private static void Ensure()
    {
        if (_w != null) return;
        _pg = new EpaPropGrid();
        _pg.Grid.Margin = new Thickness(0);
        _w = new Window
        {
            // ★[JACK 1204 스샷 «속성 창이 항상 처음은 이렇게 열리게 — 좀 작게 열려서 꼭 키워야 아래까지 보이더라고»] 처음 크기 = 스샷에서 잰 470 × 575
            //   (관 속성 20줄이 다 보임 · 내용에 맞춰 줄이지 않음). 키우거나 줄인 크기는 닫아도(숨김) 그대로 남는다
            Title = "Property Editor", Width = 470, Height = 575, SizeToContent = SizeToContent.Manual, MinWidth = 200, MinHeight = 160,
            WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.CanResize, ShowInTaskbar = false, FontSize = 12,
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)), WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new ScrollViewer { Content = _pg.Grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        // 닫기 = 숨기기(자리 · 크기를 기억한다)
        _w.Closing += (_, e) => { e.Cancel = true; _w.Hide(); };
        _w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { _w.Hide(); e.Handled = true; } };
        // 처음 자리 = 마우스 곁
        try
        {
            if (GetCursorPos(out var p))
            {
                double k = 96.0 / Math.Max(96, GetDpiForSystem());
                _w.Left = Math.Max(0, p.X * k + 24); _w.Top = Math.Max(0, p.Y * k - 60);
            }
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    private static bool Fill(string tag)
    {
        if (_w == null || _pg == null) return false;
        _pg.Fill(tag);
        if (_pg.Title.Text.Length == 0) return false;
        _w.Title = _pg.Title.Text;
        return true;
    }

    /// <summary>이 객체의 속성 창을 띄운다(이미 떠 있으면 내용만 바꾼다).</summary>
    internal static void Show(string tag)
    {
        if (PipeLog.Headless || string.IsNullOrEmpty(tag) || tag.StartsWith("X:", StringComparison.Ordinal)) return;
        try
        {
            Ensure();
            if (!Fill(tag)) { _w!.Hide(); return; }
            if (!_w!.IsVisible) EpaStyle.ShowModeless(_w);
            // 처음 띄울 때 한 번: 캐드가 기억해 둔 예전 크기로 되돌려 열 수 있어 크기를 다시 못 박고, 화면 아래로 넘치면 올린다(JACK 1204 «처음은 이렇게»)
            if (!_sized)
            {
                _sized = true;
                _w.Width = 470; _w.Height = 575;
                var wa = SystemParameters.WorkArea;
                if (_w.Top + _w.Height > wa.Bottom) _w.Top = Math.Max(wa.Top, wa.Bottom - _w.Height);
                if (_w.Left + _w.Width > wa.Right) _w.Left = Math.Max(wa.Left, wa.Right - _w.Width);
            }
            _w.Activate();
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 속성 창 — " + ex.Message); }
    }

    /// <summary>떠 있을 때만 — 고른 객체가 바뀌었다.</summary>
    internal static void Update(string tag)
    {
        try { if (_w is { IsVisible: true } && !string.IsNullOrEmpty(tag) && !Fill(tag)) _w.Hide(); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 속성 창 — " + ex.Message); }
    }

    /// <summary>떠 있을 때만 — 관망이 다시 만들어졌다(해석 결과 줄이 바뀐다).</summary>
    internal static void Refresh()
    {
        try { if (_w is { IsVisible: true } && _pg != null && !Fill(_pg.Sel)) _w.Hide(); }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 속성 창 — " + ex.Message); }
    }

    internal static void Close() { try { _w?.Hide(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } }

    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pt p);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
}

/// <summary>EPANET 풍의 펼침 메뉴(마우스 자리에 뜬다) — 리본의 File · Edit … 와 모형의 오른쪽 단추 메뉴가 같이 쓴다.</summary>
internal static class EpaMenu
{
    /// <param name="items">이름이 null 이면 구분선 · 할 일이 null 이면 흐린 줄.</param>
    internal static void Show(IEnumerable<(string? Text, Action? Run)> items)
    {
        if (PipeLog.Headless) return;
        try
        {
            var m = new ContextMenu { Placement = PlacementMode.MousePoint, FontSize = 12, StaysOpen = false };
            foreach (var (text, run) in items)
            {
                if (text == null) { m.Items.Add(new Separator()); continue; }
                var it = new MenuItem { Header = text.Replace("_", "__"), IsEnabled = run != null };
                if (run != null) it.Click += (_, _) => { PipeLog.Line("[EPANET] 메뉴 누름 — " + text); try { run(); } catch (System.Exception ex) { PipeLog.Line("[EPANET] 메뉴 — " + ex); } };
                m.Items.Add(it);
            }
            m.IsOpen = true;
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 메뉴 — " + ex.Message); }
    }
}

/// <summary>
/// ★[JACK 1203 «더블클릭하면 EPANET처럼 팝업 · 마우스 오른쪽 하면 EPANET과 같은 옵션 창»] EPANET 모드의 모형 탭에서
/// 두 번 누르기 = 속성 창(캐드의 폴리선 편집 대신) · 오른쪽 단추 = EPANET 의 메뉴(캐드의 메뉴 대신).
/// 어느 객체인지는 캐드에 묻지 않고 우리가 그려 둔 자리(절점 · 관의 좌표)에서 직접 찾는다.
/// 명령이 도는 중 · Shift / Ctrl 을 누른 채 · 배치 탭에서는 끼어들지 않는다(캐드가 하던 대로).
/// </summary>
internal static class EpaInput
{
    private const int WmLDown = 0x0201, WmLUp = 0x0202, WmLDbl = 0x0203, WmRDown = 0x0204, WmRUp = 0x0205;
    private static bool _eatUp;
    private static bool _hooked;
    private static int _logged;

    internal static void Hook()
    {
        if (_hooked || PipeLog.Headless) return;
        _hooked = true;
        try { AcadApp.PreTranslateMessage += OnMessage; }
        catch (System.Exception ex) { PipeLog.Line("[EPANET] 마우스 걸기 — " + ex.Message); }
    }

    private static void OnMessage(object sender, PreTranslateMessageEventArgs e)
    {
        try
        {
            int msg = e.Message.message;
            if (msg == WmLUp) { if (_eatUp) { _eatUp = false; e.Handled = true; } return; }
            if (msg != WmLDbl && msg != WmRDown && msg != WmRUp && msg != WmLDown) return;
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            if (EpaMode.Of(doc) is not { } s) { if (msg == WmLDbl) DockDouble(e, doc); return; }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (msg == WmLDown) _eatUp = false;      // 앞 누름에서 삼키기로 한 «뗌»이 창 밖에서 떼어져 남았을 수 있다
            if (Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE")) != 0)
            {
                // 골라 둔 절점을 두 번 누르면 첫 누름이 그립 끌기를 시작해 있다 → 그것은 그만두고 속성 창을 연다. 다른 명령 중이면 끼어들지 않는다
                string names = Convert.ToString(AcadApp.GetSystemVariable("CMDNAMES")) ?? "";
                if (msg != WmLDbl || !names.StartsWith("GRIP_", StringComparison.OrdinalIgnoreCase)) return;
                doc.SendStringToExecute("\u001b\u001b", true, false, false);
            }
            // 화면 점 → 도면 좌표 계산은 «돌리지 않은 평면 보기»에서만 맞는다 — 궤도 보기 · 돌린 화면에서는 캐드가 하던 대로 둔다
            try
            {
                // ★[JACK 1203 «오른쪽 버튼이 안 돼»] VIEWDIR 은 «점» 꼴로 온다 — 벡터로 바꾸다 실패해 늘 여기서 빠져나갔다(v0.44.0 의 잘못)
                var dir = (Autodesk.AutoCAD.Geometry.Point3d)AcadApp.GetSystemVariable("VIEWDIR");
                if (dir.Z > 0 && (Math.Abs(dir.X) > 1e-6 * dir.Z || Math.Abs(dir.Y) > 1e-6 * dir.Z)) return;
                if (dir.Z < 0) return;
                if (Math.Abs(Convert.ToDouble(AcadApp.GetSystemVariable("VIEWTWIST"), System.Globalization.CultureInfo.InvariantCulture)) > 1e-6) return;
            }
            catch (System.Exception ex) { PipeLog.Line("[EPANET] 화면 방향 읽기 — " + ex.Message); }      // 못 읽으면 평면으로 보고 계속한다
            if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE")) != 1) return;
            IntPtr hwnd = e.Message.hwnd, dw = doc.Window.Handle;
            if (hwnd != dw && !IsChild(dw, hwnd)) return;
            // 화면 점 → 도면 좌표(평면 보기 · 한 화면): 화면 가운데 = VIEWCTR · 화면 높이 = VIEWSIZE
            var p = new Pt { X = e.Message.pt_x, Y = e.Message.pt_y };
            if (!ScreenToClient(hwnd, ref p) || !GetClientRect(hwnd, out var rc)) return;
            double w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
            if (w < 10 || h < 10) return;
            double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), System.Globalization.CultureInfo.InvariantCulture);
            var ctr = ((Point3d)AcadApp.GetSystemVariable("VIEWCTR")).TransformBy(doc.Editor.CurrentUserCoordinateSystem);
            double upp = view / h;
            var at = new P2(ctr.X + (p.X - w / 2) * upp, ctr.Y - (p.Y - h / 2) * upp);
            string? tag = Hit(s, at, upp);
            if (msg == WmLDown)
            {
                // ★[JACK 1203 스샷 «노드 찍으려고 해도 이렇게 돼서 너무 불편» — 절점 자리에 점 · 기호 · 관 끝이 겹쳐 캐드의 «선택» 목록이 떴다]
                //   EPANET 처럼: 누른 자리의 절점(없으면 관) 하나만 우리가 골라 준다. 이미 그것이 골라져 있으면 그대로 둔다(그립을 잡아 끌 수 있게).
                if (tag == null || !s.Ent.TryGetValue(tag, out var pid) || pid.IsNull || pid.IsErased) return;
                try
                {
                    var cur = doc.Editor.SelectImplied();
                    if (cur.Status == Autodesk.AutoCAD.EditorInput.PromptStatus.OK && cur.Value != null && cur.Value.GetObjectIds().Contains(pid)) return;      // 골라 둔 것 안에 있으면 캐드에 넘긴다(그립 끌기 · 여러 개 편집)
                }
                catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
                e.Handled = true; _eatUp = true;
                string picked = tag;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => EpaMode.Pick(picked)));
                return;
            }
            if (_logged < 6) { _logged++; PipeLog.Line($"[EPANET] 마우스 {(msg == WmLDbl ? "두 번" : "오른쪽")} — 화면 {p.X},{p.Y} / {w:0}×{h:0} · 도면 {at.X:0.0},{at.Y:0.0} · 잡힌 것 {tag ?? "없음"}"); }
            var disp = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            if (msg == WmLDbl)
            {
                if (tag == null) return;                       // 빈 곳 · 다른 객체 = 캐드가 하던 대로
                e.Handled = true;
                disp.BeginInvoke(new Action(() => { EpaMode.SelectInBrowser(tag); EpaProps.Show(tag); }));
            }
            else
            {
                e.Handled = true;                               // 누름 · 뗌 둘 다 삼킨다(캐드의 오른쪽 메뉴가 안 뜨게)
                if (msg == WmRUp) disp.BeginInvoke(new Action(() => Menu(s, tag)));
            }
        }
        catch (System.Exception ex) { if (_logged < 12) { _logged++; PipeLog.Line("[EPANET] 마우스 — " + ex.Message); } }
    }

    /// <summary>
    /// ★[JACK 1210 «연동모드에서 더블클릭하면 EPANET 에서 속성창이 떠야»] EPANET 연동 중인 도면에서 두 번 누름 — 그 자리의 보낸 절점 · 관을 EPANET 에서 고르고 속성 창을 연다
    /// (캐드의 폴리선 편집 대신). 빈 곳 · 명령 중 · 배치 탭 · 돌린 화면 · Shift/Ctrl 은 캐드가 하던 대로.
    /// </summary>
    private static void DockDouble(PreTranslateMessageEventArgs e, Autodesk.AutoCAD.ApplicationServices.Document doc)
    {
        if (!EpaDockLink.Linked || !ReferenceEquals(doc, EpaDockLink.Doc) || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Convert.ToInt32(AcadApp.GetSystemVariable("CMDACTIVE")) != 0)
        {
            string names = Convert.ToString(AcadApp.GetSystemVariable("CMDNAMES")) ?? "";
            if (!names.StartsWith("GRIP_", StringComparison.OrdinalIgnoreCase)) return;
            doc.SendStringToExecute("\u001b\u001b", true, false, false);
        }
        var dir = (Autodesk.AutoCAD.Geometry.Point3d)AcadApp.GetSystemVariable("VIEWDIR");
        if (dir.Z <= 0 || Math.Abs(dir.X) > 1e-6 * dir.Z || Math.Abs(dir.Y) > 1e-6 * dir.Z) return;
        if (Math.Abs(Convert.ToDouble(AcadApp.GetSystemVariable("VIEWTWIST"), System.Globalization.CultureInfo.InvariantCulture)) > 1e-6) return;
        if (Convert.ToInt32(AcadApp.GetSystemVariable("TILEMODE")) != 1) return;
        IntPtr hwnd = e.Message.hwnd, dw = doc.Window.Handle;
        if (hwnd != dw && !IsChild(dw, hwnd)) return;
        var p = new Pt { X = e.Message.pt_x, Y = e.Message.pt_y };
        if (!ScreenToClient(hwnd, ref p) || !GetClientRect(hwnd, out var rc)) return;
        double w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
        if (w < 10 || h < 10) return;
        double view = Convert.ToDouble(AcadApp.GetSystemVariable("VIEWSIZE"), System.Globalization.CultureInfo.InvariantCulture);
        var ctr = ((Point3d)AcadApp.GetSystemVariable("VIEWCTR")).TransformBy(doc.Editor.CurrentUserCoordinateSystem);
        double upp = view / h;
        double x = ctr.X + (p.X - w / 2) * upp, y = ctr.Y - (p.Y - h / 2) * upp;
        // 절점 = 기호 크기(화면 높이의 0.42 %)의 1.3배나 6 화소 · 관 = 6 화소
        if (EpaDockLink.HitAt(x, y, Math.Max(6 * upp, view * 0.0042 * 1.3), 6 * upp) is not { } hit) return;
        e.Handled = true;
        PipeLog.Line($"[EPANET 도킹] 도면에서 두 번 누름 → EPANET 속성 창 {(hit.Node ? "Node" : "Link")} {hit.Id}");
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => EpaDock.Edit(hit.Node, hit.Id)));
    }

    /// <summary>그 자리의 객체(절점 먼저 · 다음 관). 없으면 null.</summary>
    private static string? Hit(EpaMode.State s, P2 at, double upp)
    {
        double px = 6 * upp;
        string? best = null; double bd = double.MaxValue;
        // 밸브 · 펌프의 기호가 먼저(그 양쪽 절점은 같은 자리에 겹쳐 있다)
        foreach (var (tag, sat) in s.SpecialAt)
        {
            double d = RawPipe.DistPublic(sat, at);
            if (d <= Math.Max(px, s.NodeR * 2.6) && d < bd) { bd = d; best = tag; }
        }
        if (best != null) return best;
        foreach (var (tag, v) in s.NodeAt)
        {
            double d = RawPipe.DistPublic(v.At, at), reach = Math.Max(px, s.NodeR * (v.Res ? 2.8 : 1.3));
            if (d <= reach && d < bd) { bd = d; best = tag; }
        }
        if (best != null) return best;
        foreach (var (tag, pts) in s.LinkAt)
            for (int k = 0; k + 1 < pts.Count; k++)
            {
                double vx = pts[k + 1].X - pts[k].X, vy = pts[k + 1].Y - pts[k].Y, l2 = vx * vx + vy * vy;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((at.X - pts[k].X) * vx + (at.Y - pts[k].Y) * vy) / l2, 0, 1);
                double dx = at.X - (pts[k].X + vx * t), dy = at.Y - (pts[k].Y + vy * t), d = Math.Sqrt(dx * dx + dy * dy);
                if (d <= px && d < bd) { bd = d; best = tag; }
            }
        return best;
    }

    private static Action Soon(string what) => () => EpaMode.Send("DHEPASOON", new() { ["what"] = what });

    /// <summary>EPANET 의 오른쪽 단추 메뉴 — 객체 위(Copy · Paste · Delete · Reverse · Vertices · Properties) / 빈 곳(범례 · Backdrop · Options).</summary>
    private static void Menu(EpaMode.State s, string? tag)
    {
        if (tag == null)
        {
            EpaMenu.Show(new (string?, Action?)[]
            {
                ((s.P.Map.NodeLegend ? "✓ " : "    ") + "Node Legend", () => EpaLegend.Toggle(true)),
                ((s.P.Map.LinkLegend ? "✓ " : "    ") + "Link Legend", () => EpaLegend.Toggle(false)),
                ((s.P.Map.TimeLegend ? "✓ " : "    ") + "Time Legend", EpaMore.ToggleTime),
                ("Backdrop", () => EpaMode.Send("DHEPABACK")),
                (null, null),
                ("Options...", EpaMapOptionsWindow.ShowIt),
            });
            return;
        }
        EpaMode.SelectInBrowser(tag);
        bool link = tag.StartsWith("L:", StringComparison.Ordinal);
        EpaMenu.Show(new (string?, Action?)[]
        {
            ("Copy", () => EpaExtras.Copy(tag)),
            ("Paste", EpaExtras.CanPaste(s, tag) ? () => EpaExtras.Paste(tag) : null),
            ("Delete", () => EpaMode.Send("DHEPADEL", new() { ["tag"] = tag })),
            ("Reverse", link ? () => EpaMode.Send("DHEPAREVERSE", new() { ["tag"] = tag }) : null),
            (null, null),
            ("Properties", () => EpaProps.Show(tag)),
        });
    }

    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rc { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr h, ref Pt p);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rc r);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
}
