using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using DH.Grading.Civil;
using DH.Pipe.Core.Hydro;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>
/// ★[JACK 1206 «도킹팝업창 비워두지말고 위에 버튼들을 관로애드인처럼 배치시켜 그스타일로 · EPANET과 캐드 연동사이에서 할수있는 기능들을 버튼으로»]
/// EPANET 도킹 칸의 카드 화면 — 연동 · 창 / 해석 · 결과 / 캐드에서 관망 고치기 / 자료 · 점검(관로 칸과 같은 카드 · 단추 모양).
/// 단추 목록 · 지금 쓸 수 있는가(못 쓰면 흐림 + 도움말에 까닭) · 단추 글은 EpaDockPlan(엔진 시험이 지킴)이 정한다.
/// 칸에서 바로 하는 단추(연동 · 앞으로 · 붙이기 · 닫기)는 Host 가 · 나머지는 명령(DHEPADOCK…)을 보낸다. Host 가 1초마다 Refresh.
/// 도킹으로 EPANET 이 칸에 겹쳐 있을 때는 이 화면이 가려지므로 위 띠의 «☰ 모든 기능» 메뉴(<see cref="Menu"/>)로 같은 일을 다 한다.
/// </summary>
internal sealed class EpaDockCards : ScrollViewer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly Action<string> _inline;
    private readonly Dictionary<string, Button> _btn = new();
    private readonly Dictionary<string, TextBlock> _label = new();
    private readonly List<Button> _primary = new();
    private readonly TextBlock _linkInfo = Info(), _resultInfo = Info(), _overNote = Info(), _issueNote = Info();
    private readonly ComboBox _time = new() { MinWidth = 150, Height = 26, Margin = new Thickness(0, 0, 4, 6) };
    private readonly ComboBox _nview = new() { MinWidth = 118, Height = 26, Margin = new Thickness(0, 0, 10, 6), ToolTip = "절점(Nodes)의 보기 항목 — EPANET Browser 의 Map 쪽 Nodes 와 같은 이름 (DHEPADOCKVIEW)" };
    private readonly ComboBox _lview = new() { MinWidth = 118, Height = 26, Margin = new Thickness(0, 0, 0, 6), ToolTip = "관(Links)의 보기 항목 — EPANET Browser 의 Map 쪽 Links 와 같은 이름 (DHEPADOCKVIEW)" };
    private int _viewVer = -1;
    private Autodesk.AutoCAD.DatabaseServices.Database? _viewDb;
    private readonly Button _prev = Small("◀", "앞 보고 시각 (DHEPADOCKDRAW)"), _next = Small("▶", "다음 보고 시각 (DHEPADOCKDRAW)");
    private readonly TextBox _minP = Num("최소 압력(m)"), _maxP = Num("최대 압력(m)"), _maxV = Num("최대 유속(m/s)");
    private readonly TextBox _findBox = new() { Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6), ToolTip = "EPANET 의 이름(ID) — Enter 또는 아래 [이름으로 찾기] · 비우고 누르면 명령 줄에서 물음 (DHEPADOCKFIND)" };
    private readonly StackPanel _over = new(), _issues = new();
    private readonly DispatcherTimer _timeSend = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _quiet;
    private int _listVer = -1, _critVer = -1, _timeVer = -2, _timeShown = -2;
    private Autodesk.AutoCAD.DatabaseServices.Database? _listDb, _critDb;
    private (string MinP, string MaxP, string MaxV) _critLoaded = ("", "", "");

    internal EpaDockCards(Action<string> inline)
    {
        _inline = inline;
        var stack = new StackPanel { Margin = new Thickness(8, 8, 8, 4) };

        // ① 연동 · 창
        stack.Children.Add(Card(EpaDockPlan.CardLink, _linkInfo, Make("link"), Make("send"), Make("front"), Make("dock"), Make("close")));

        // ★[0.72] 수요 · 누수 · 패턴 — 창에서 값을 정하고 [넣기](작성기를 안 거침 · 수요 넣기(계량기)만 아직 작성기)
        stack.Children.Add(Card(EpaDockPlan.CardDemand, Stack(Info("넣은 값은 이 도면에 저장 · 연동 중이면 바로 EPANET 에 · U 한 번에 되돌아감")),
            Make("prep"), Make("demand"), Make("leak"), Make("pattern")));

        // ② 해석 · 결과
        var timeRow = new WrapPanel();
        timeRow.Children.Add(Lab("시간"));
        timeRow.Children.Add(_prev); timeRow.Children.Add(_time); timeRow.Children.Add(_next);
        ToolTipService.SetShowOnDisabled(_time, true); ToolTipService.SetShowOnDisabled(_prev, true); ToolTipService.SetShowOnDisabled(_next, true);
        _time.SelectionChanged += (_, _) => { if (!_quiet) { _timeSend.Stop(); _timeSend.Start(); } };
        _timeSend.Tick += (_, _) => { _timeSend.Stop(); Press("time"); };
        _prev.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(+1);
        // ★[JACK 1207 «EPANET의 브라우저창의 노드와 링크를 구현해놔»] 보기 항목 — 고르면 도면의 결과가 그 값으로 다섯 색
        var viewRow = new WrapPanel();
        foreach (string v in EpaDockPlan.NodeViews) _nview.Items.Add(v);
        foreach (string v in EpaDockPlan.LinkViews) _lview.Items.Add(v);
        viewRow.Children.Add(Lab("절점")); viewRow.Children.Add(_nview);
        viewRow.Children.Add(Lab("관")); viewRow.Children.Add(_lview);
        _nview.SelectionChanged += (_, _) => { if (!_quiet) Press("view"); };
        _lview.SelectionChanged += (_, _) => { if (!_quiet) Press("view"); };
        var critRow = new WrapPanel();
        critRow.Children.Add(Lab("최소 압력")); critRow.Children.Add(_minP);
        critRow.Children.Add(Lab("최대 압력")); critRow.Children.Add(_maxP);
        critRow.Children.Add(Lab("최대 유속")); critRow.Children.Add(_maxV);      // 단위는 제목 «기준(m · m/s)»과 칸의 풍선 도움말 — 380 폭에서 칸 하나만 다음 줄로 밀리지 않게
        stack.Children.Add(Card(EpaDockPlan.CardResult, Stack(_resultInfo),
            Make("run"), Make("draw"), Make("clear"), Make("legend"),
            Group(Head("보기 항목(EPANET 의 Nodes · Links) — 값으로 다섯 색"), viewRow),
            Group(Head("시간 고르기(연장 시간 해석)"), timeRow),
            Group(Head("기준(m · m/s) · 넘는 곳 목록"), critRow), Make("crit"), Group(_overNote, List(_over)),
            Make("xlsx")));

        // ③ 캐드에서 관망 고치기
        // 찾기 = 이름 칸 아래 단추(한 줄에 하나씩 — 단추 폭을 글 폭에 맡기면 알맹이 폭 맞추기와 맞물려 줄어드는 고리가 생김)
        var findBtn = Make("find");
        _findBox.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && findBtn.IsEnabled) Press("find"); };
        stack.Children.Add(Card(EpaDockPlan.CardEdit,
            Stack(Info("관 위에 넣기 · 배수지 · 탱크는 EPANET 에서 넣는 것(ADDON)과 같은 길 — 연동 중에만 · 찍은 뒤 바로 EPANET 에")),
            Make("join"), Make("junc"), Make("pump"), Make("valve"), Make("res"), Make("tank"), Make("dropj"), Make("drops"), Make("reverse"),
            Group(Head("이름으로 찾기(EPANET ID — 비우면 명령 줄에서 물음)"), _findBox), findBtn));

        // ④ 자료 · 점검
        stack.Children.Add(Card(EpaDockPlan.CardData, Stack(Info("고친 것은 연동 중이면 바로 EPANET 에 · 아니면 [다시 보내기] 뒤에")),
            Make("gl"), Make("check"), Group(_issueNote, List(_issues)), Make("sat"), Make("inp"), Make("load")));

        // ★[1207] 단추 목록(EpaDockPlan.Items)에 있는데 카드에 안 놓은 단추 — 기록(0.71.1 에서 지우기 둘 · INP 불러오기가 메뉴에만 있었음 · 시간 고르기는 고르기 칸)
        foreach (var it in EpaDockPlan.Items) if (it.Key != "time" && it.Key != "view" && !_btn.ContainsKey(it.Key)) PipeLog.Line("[EPANET 도킹] 카드에 없는 단추 — " + it.Key);
        Content = stack;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Background = DhBrand.Wall;
        try { DhBrand.Apply(this); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        foreach (var pb in _primary) try { if (DhBrand.Skin is { } sk) pb.Style = (Style)sk["DhAction"]; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
    }

    // ───────────────────────────────────────────────────────── 보내기
    /// <summary>명령 보내기 — 칸의 값은 인자로(명령 줄에서 안 묻게) · ESC 두 번(돌던 명령 끊기) · 글쇠는 도면으로(관로 칸과 같은 길).</summary>
    internal static void Send(string command, Dictionary<string, string>? args = null)
    {
        try
        {
            var doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            PipeArgs.Set(command, args ?? new Dictionary<string, string>());
            doc.SendStringToExecute("\u0003\u0003" + command + " ", true, false, true);
            try { Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView(); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        }
        catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 명령 보내기 — " + ex.Message); }
    }

    /// <summary>단추 누름(카드 · 메뉴 · 위 띠가 같은 길).</summary>
    internal void Press(string key, Dictionary<string, string>? extra = null)
    {
        var it = EpaDockPlan.Get(key);
        if (it.Command.Length == 0) { _inline(key); return; }
        var args = EpaDockPlan.ArgsOf(it.Args);
        switch (key)
        {
            case "time":
                args["period"] = Math.Max(-1, _time.SelectedIndex - 1).ToString(Inv);
                break;
            case "crit":
                // 바꾼 칸만 보낸다 — 작성기 등 다른 곳에서 바꾼 기준을 칸에 남은 옛 값으로 덮지 않게
                foreach (var (box, name, loaded) in new[] { (_minP, "minp", _critLoaded.MinP), (_maxP, "maxp", _critLoaded.MaxP), (_maxV, "maxv", _critLoaded.MaxV) })
                {
                    string t = box.Text.Trim();
                    if (t == loaded) continue;
                    if (!double.TryParse(t, NumberStyles.Float, Inv, out double v) && !double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out v))
                    { EpaDock.Status($"기준값이 숫자가 아님 — «{t}»"); return; }
                    args[name] = v.ToString("R", Inv);
                }
                break;
            case "find":
                if (_findBox.Text.Trim() is { Length: > 0 } id) args["id"] = id;
                break;
            case "view":
                if (_nview.SelectedItem is string nv) args["node"] = nv;
                if (_lview.SelectedItem is string lv) args["link"] = lv;
                break;
        }
        if (extra != null) foreach (var (k, v) in extra) args[k] = v;
        Send(it.Command, args);
    }

    private void Step(int d)
    {
        int n = _time.Items.Count;
        if (n == 0) return;
        _time.SelectedIndex = Math.Clamp(_time.SelectedIndex + d, 0, n - 1);
    }

    // ───────────────────────────────────────────────────────── 새로 보이기(1초마다)
    internal void Refresh(EpaDockPlan.State s, string linkInfo)
    {
        foreach (var (key, b) in _btn)
        {
            string? why = EpaDockPlan.Why(key, s);
            if (b.IsEnabled != (why == null)) b.IsEnabled = why == null;
            string text = EpaDockPlan.Text(key, s);
            if (_label[key].Text != text) _label[key].Text = text;
            string tip = TipOf(key, why);
            if (!Equals(b.ToolTip, tip)) b.ToolTip = tip;
        }
        Put(_linkInfo, linkInfo);
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        RefreshResult(s, doc);
        RefreshCrit(doc);
        RefreshView(s, doc);
        RefreshLists(doc);
    }

    /// <summary>도움말 — 못 쓰면 첫 줄에 «지금 못 씀 — 까닭» · 끝에 명령 이름.</summary>
    internal static string TipOf(string key, string? why) => (why != null ? "지금 못 씀 — " + why + "\n" : "") + EpaDockPlan.Tip(EpaDockPlan.Get(key));

    private void RefreshResult(EpaDockPlan.State s, Autodesk.AutoCAD.ApplicationServices.Document? doc)
    {
        var run = EpaDockTools.Result(doc);
        int periods = 0, start = 0, step = 0;
        if (run != null)
        {
            (periods, start, step) = EpaDockTools.Times(run.Out);
            Put(_resultInfo, $"결과 받음 {EpaDock.LatestAt:HH:mm:ss} · 그린 것: {EpaDockTools.TimeLabel(EpaDockTools.Shown, periods, start, step, EpaDockTools.Stat(run.Out))}");
        }
        else Put(_resultInfo, s.Other ? $"결과는 «{s.OtherName}» 의 것 — 그 도면에서" : s.Stale ? "결과가 지난 것 — 그 뒤 관망을 다시 보냄 → [해석 돌리기]"
            : "결과 없음 → [해석 돌리기](EPANET 에서 Run 해도 받음)");
        string? why = EpaDockPlan.Why("time", s);
        bool on = why == null;
        if (_time.IsEnabled != on) { _time.IsEnabled = on; _prev.IsEnabled = on; _next.IsEnabled = on; }
        string tip = TipOf("time", why);
        if (!Equals(_time.ToolTip, tip)) _time.ToolTip = tip;
        int ver = run == null ? -1 : EpaDock.RunVer;
        if (ver != _timeVer)
        {
            _timeSend.Stop();      // 시각 목록이 바뀜 — 옛 목록에서 고르던 것은 버림
            _quiet = true;
            _time.Items.Clear();
            _time.Items.Add("가장 나쁜 값(모든 시각)");
            for (int k = 0; run != null && periods > 1 && k < periods; k++) _time.Items.Add($"{k + 1}. " + EpaDockPlan.Clock(start + k * step));
            _quiet = false;
            _timeVer = ver; _timeShown = -2;
        }
        // 도면이 다른 시각으로 그려짐 → 칸을 따라 옮긴다. 칸에서 고르는 중(보내기 대기)이면 그 고름이 이김(곧 그림) —
        // 단 EPANET 에서 고른 시각이면 그것을 따르고 대기를 멈춤(옛 고름이 TIME 으로 EPANET 에 되돌아가지 않게 · 시각 맞추기 1206)
        if (_timeShown != EpaDockTools.Shown && (!_timeSend.IsEnabled || EpaDockTools.ShownByEpa))
        {
            _timeSend.Stop();
            _quiet = true;
            _time.SelectedIndex = Math.Clamp(EpaDockTools.Shown + 1, 0, Math.Max(0, _time.Items.Count - 1));
            _quiet = false;
            _timeShown = EpaDockTools.Shown;
        }
    }

    private void RefreshView(EpaDockPlan.State s, Autodesk.AutoCAD.ApplicationServices.Document? doc)
    {
        string? why = EpaDockPlan.Why("view", s);
        bool on = why == null && doc != null;
        if (_nview.IsEnabled != on) { _nview.IsEnabled = on; _lview.IsEnabled = on; }
        if (doc == null || _nview.IsDropDownOpen || _lview.IsDropDownOpen) return;
        if (EpaDockTools.SameDb(_viewDb, doc.Database) && _viewVer == EpaDockTools.ViewVer) return;
        var (n, l) = EpaDockTools.ViewsOf(doc.Database);
        _quiet = true;
        _nview.SelectedItem = n; _lview.SelectedItem = l;
        _quiet = false;
        _viewDb = doc.Database; _viewVer = EpaDockTools.ViewVer;
    }

    private void RefreshCrit(Autodesk.AutoCAD.ApplicationServices.Document? doc)
    {
        if (doc == null) return;
        if (EpaDockTools.SameDb(_critDb, doc.Database) && _critVer == EpaDockTools.CritVer) return;
        if (_minP.IsKeyboardFocusWithin || _maxP.IsKeyboardFocusWithin || _maxV.IsKeyboardFocusWithin) return;      // 고치는 중이면 안 덮음
        var c = EpaDockTools.CritOf(doc.Database);
        _critLoaded = (c.MinPressure.ToString("0.##", Inv), c.MaxPressure.ToString("0.##", Inv), c.MaxVelocity.ToString("0.##", Inv));
        _minP.Text = _critLoaded.MinP; _maxP.Text = _critLoaded.MaxP; _maxV.Text = _critLoaded.MaxV;
        _critDb = doc.Database; _critVer = EpaDockTools.CritVer;
    }

    private void RefreshLists(Autodesk.AutoCAD.ApplicationServices.Document? doc)
    {
        var db = doc?.Database;
        if (_listVer == EpaDockTools.Ver && (db == null ? _listDb == null : EpaDockTools.SameDb(_listDb, db))) return;
        _listVer = EpaDockTools.Ver; _listDb = db;
        bool overHere = EpaDockTools.SameDb(EpaDockTools.OverDb, db), issueHere = EpaDockTools.SameDb(EpaDockTools.IssueDb, db);
        Put(_overNote, EpaDockTools.OverDb == null ? "목록 없음 — 결과를 받으면(또는 [기준 적용]) 기준 넘는 곳이 여기에(누르면 그 자리로)"
            : overHere ? EpaDockTools.OverNote : "목록은 다른 도면의 것 — 그 도면에서");
        Put(_issueNote, EpaDockTools.IssueDb == null ? "[관망 점검]을 누르면 찾은 곳이 여기에(누르면 그 자리로)"
            : issueHere ? EpaDockTools.IssueNote : "점검 목록은 다른 도면의 것 — 그 도면에서");
        Fill(_over, overHere ? EpaDockTools.Over : new());
        Fill(_issues, issueHere ? EpaDockTools.Issues : new());
    }

    /// <summary>목록 줄 — 누르면 그 자리로 도면 확대(+ 이름이 있으면 EPANET 에서도 고름). 300줄까지. 글 · 자리가 앞과 같으면 다시 안 만듦(EPANET 재생 중 1초마다 300줄을 다시 만들지 않게 · 칸 5차 1).</summary>
    private static void Fill(StackPanel list, List<EpaDockTools.Spot> spots)
    {
        if (list.Tag is List<EpaDockTools.Spot> was && was.SequenceEqual(spots)) return;
        list.Tag = spots.ToList();
        list.Children.Clear();
        double w = RowWidth(list);
        foreach (var sp in spots.Take(300)) list.Children.Add(Row(sp, w));
        if (spots.Count > 300) list.Children.Add(Info($"… 외 {spots.Count - 300:N0}개(앞 300개만 — 고친 뒤 다시)"));
    }

    /// <summary>
    /// 목록 줄 글 폭 = 목록 폭 − 줄의 좌우 안쪽 여백(6 + 6) − 4(단추 모양표가 알맹이를 가운데 두므로 글 폭을 줘 왼쪽 정렬 — 카드 단추(Make)와 같은 길) · 아직 배치 전(0)이면 0(폭 안 줌).
    /// ★[칸 5차 1] 줄마다 SizeChanged 를 걸면 줄마다 배치를 한 바퀴씩 더 돌아 300줄이면 WPF 배치 상한(153바퀴)에 걸림(맨 위 줄이 한 화면 동안 가운데 · 215 → 335 ms) →
    /// 채울 때 폭을 바로 주고 · 목록 폭이 바뀌면 목록 하나의 알림(List 의 SizeChanged)이 모든 줄을 고침.
    /// </summary>
    private static double RowWidth(StackPanel list) => list.ActualWidth > 0 ? Math.Max(0, list.ActualWidth - 16) : 0;

    internal static Dictionary<string, string> SpotArgs(EpaDockTools.Spot sp)
    {
        var a = new Dictionary<string, string> { ["x"] = sp.At.X.ToString("R", Inv), ["y"] = sp.At.Y.ToString("R", Inv), ["r"] = sp.R.ToString("R", Inv) };
        if (sp.Id.Length > 0) { a["id"] = sp.Id; a["kind"] = sp.Node ? "node" : "link"; }
        return a;
    }

    private static Button Row(EpaDockTools.Spot sp, double width)
    {
        var text = new TextBlock { Text = sp.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        if (width > 0) text.Width = width;
        var b = new Button
        {
            Content = text,
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 0, 2),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = DhBrand.Line,
            ToolTip = "누르면 그 자리로 도면 확대" + (sp.Id.Length > 0 ? " · EPANET 에서도 고름" : "") + " (DHEPADOCKFIND)",
        };
        b.Click += (_, _) => Send("DHEPADOCKFIND", SpotArgs(sp));
        return b;
    }

    // ───────────────────────────────────────────────────────── «☰ 모든 기능» 메뉴(도킹 — 카드가 EPANET 밑에 가릴 때)
    /// <summary>모든 단추를 카드 차례로 · 못 쓰면 흐림 + 까닭 · 시간 · 넘는 곳 · 점검 목록은 하위 메뉴.</summary>
    internal ContextMenu Menu(EpaDockPlan.State s)
    {
        var m = new ContextMenu();
        string card = "";
        var doc = AcadApp.DocumentManager.MdiActiveDocument;
        foreach (var it in EpaDockPlan.Items)
        {
            if (it.Card != card)
            {
                if (card.Length > 0) m.Items.Add(new Separator());
                card = it.Card;
                m.Items.Add(new MenuItem { Header = new TextBlock { Text = card }, IsEnabled = false, FontWeight = FontWeights.SemiBold });
            }
            string? why = EpaDockPlan.Why(it.Key, s);
            var mi = new MenuItem { Header = new TextBlock { Text = "    " + EpaDockPlan.Text(it.Key, s) }, IsEnabled = why == null, ToolTip = TipOf(it.Key, why) };      // 글은 TextBlock — 밑줄(_)을 단축키 표시로 먹지 않게(EPANET 이름)
            ToolTipService.SetShowOnDisabled(mi, true);
            try { mi.Icon = new Image { Source = PipeIcons.Glyph(it.Icon, 16), Width = 16, Height = 16 }; } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
            string key = it.Key;
            if (key == "time" && why == null && EpaDockTools.Result(doc) is { } run)
            {
                var (periods, start, step) = EpaDockTools.Times(run.Out);
                Sub(mi, "가장 나쁜 값(모든 시각)", () => Send("DHEPADOCKDRAW", new() { ["period"] = "-1" }), EpaDockTools.Shown < 0);
                int every = Math.Max(1, (int)Math.Ceiling(periods / 48.0));      // 메뉴는 48줄까지(그 사이는 카드의 고르기 칸)
                for (int k = 0; k < periods; k += every) { int kk = k; Sub(mi, $"{k + 1}. " + EpaDockPlan.Clock(start + k * step), () => Send("DHEPADOCKDRAW", new() { ["period"] = kk.ToString(Inv) }), EpaDockTools.Shown == k); }
            }
            else if (key == "crit" && why == null)
            {
                var c = doc != null ? EpaDockTools.CritOf(doc.Database) : new HydroCriteria();
                Sub(mi, "지금 기준으로 다시 판정 — " + EpaDockTools.CritText(c), () => Send("DHEPADOCKCRIT"));
                Sub(mi, "기준 바꾸기(명령 줄에서 물음)…", () => Send("DHEPADOCKCRIT", new() { ["ask"] = "1" }));
                if (doc != null && EpaDockTools.SameDb(EpaDockTools.OverDb, doc.Database) && EpaDockTools.Over.Count > 0)
                {
                    mi.Items.Add(new Separator());
                    foreach (var sp in EpaDockTools.Over.Take(40)) { var spot = sp; Sub(mi, sp.Text, () => Send("DHEPADOCKFIND", SpotArgs(spot))); }
                }
            }
            else if (key == "check" && why == null && doc != null && EpaDockTools.SameDb(EpaDockTools.IssueDb, doc.Database) && EpaDockTools.Issues.Count > 0)
            {
                Sub(mi, "다시 점검", () => Send("DHEPADOCKCHECK"));
                mi.Items.Add(new Separator());
                foreach (var sp in EpaDockTools.Issues.Take(40)) { var spot = sp; Sub(mi, sp.Text, () => Send("DHEPADOCKFIND", SpotArgs(spot))); }
            }
            else if (key == "view" && why == null && doc != null)
            {
                var (nNow, lNow) = EpaDockTools.ViewsOf(doc.Database);
                var nm = new MenuItem { Header = new TextBlock { Text = "절점(Nodes)" } };
                foreach (string v in EpaDockTools.NodeViews) { string vv = v; Sub(nm, v, () => Send("DHEPADOCKVIEW", new() { ["node"] = vv }), v == nNow); }
                var lm = new MenuItem { Header = new TextBlock { Text = "관(Links)" } };
                foreach (string v in EpaDockTools.LinkViews) { string vv = v; Sub(lm, v, () => Send("DHEPADOCKVIEW", new() { ["link"] = vv }), v == lNow); }
                mi.Items.Add(nm); mi.Items.Add(lm);
            }
            else if (key == "view") { }
            else if (key == "time") { }      // 결과 없음 · 정상 상태 — 흐린 줄만
            else mi.Click += (_, _) => { if (it.Command.Length == 0) _inline(key); else Send(it.Command, EpaDockPlan.ArgsOf(it.Args)); };      // 메뉴는 (가려진) 카드 칸의 값을 안 읽음 — 찾기 = 명령 줄에서 물음(검토 1206)
            m.Items.Add(mi);
        }
        try { DhBrand.Apply(m); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        return m;
    }

    private static void Sub(MenuItem parent, string text, Action click, bool check = false)
    {
        var mi = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = check };
        mi.Click += (_, e) => { e.Handled = true; click(); };
        parent.Items.Add(mi);
    }

    // ───────────────────────────────────────────────────────── 만들기 도우미(관로 칸과 같은 꼴)
    private static readonly Dictionary<string, string> PickOf = new()
    {
        ["junc"] = "관 위 찍기", ["pump"] = "관 위 찍기", ["valve"] = "관 위 찍기", ["res"] = "절점 찍기", ["tank"] = "절점 찍기",
        ["reverse"] = "관 · 기호 고르기", ["legend"] = "자리 찍기", ["dropj"] = "절점 찍기", ["drops"] = "기호 찍기",
    };

    /// <summary>한 줄을 다 채우는 단추 — 왼쪽 그림 + 이름(좁으면 줄 바꿈) · 오른쪽에 «⌖ 도면에서 할 일» 또는 ›.</summary>
    private Button Make(string key)
    {
        var it = EpaDockPlan.Get(key);
        var body = new DockPanel { LastChildFill = true };
        try
        {
            var img = new Image { Source = PipeIcons.Glyph(it.Icon, 18), Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(img, Dock.Left);
            body.Children.Add(img);
        }
        catch (System.Exception ignored) { PipeLog.Swallow(ignored); }
        bool pick = PickOf.TryGetValue(key, out string? what);
        var right = new TextBlock
        {
            Text = pick ? "⌖ " + what : "›", FontSize = pick ? 11 : 18, Opacity = pick ? 0.7 : 0.45,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, pick ? 0 : -2, 0, 0),
        };
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(right);
        var text = new TextBlock { Text = it.Text, FontSize = 13, FontWeight = it.Primary ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(text);
        var b = new Button
        {
            Content = body, MinHeight = 36, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(it.Primary ? 14 : 10, 5, 10, 5),
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = EpaDockPlan.Tip(it),
        };
        // 단추 모양표가 알맹이를 가운데 두므로 알맹이 폭을 단추 폭에 맞춘다(관로 칸 · 부지정지 Big 단추와 같은 길) — 좁으면 글이 줄을 바꿈
        b.SizeChanged += (_, _) => { try { body.Width = Math.Max(0, b.ActualWidth - b.Padding.Left - b.Padding.Right - 4); } catch (System.Exception ignored) { PipeLog.Swallow(ignored); } };
        ToolTipService.SetShowOnDisabled(b, true);
        b.Click += (_, _) => { try { Press(key); } catch (System.Exception ex) { PipeLog.Line("[EPANET 도킹] 단추 — " + ex.Message); } };
        _btn[key] = b; _label[key] = text;
        if (it.Primary) _primary.Add(b);
        return b;
    }

    /// <summary>카드 — 흰 바탕 둥근 모서리 · 제목 앞에 강조색 막대(관로 칸 Card 와 같은 꼴). 안의 것은 한 줄에 하나씩.</summary>
    private static Border Card(string title, params UIElement[] items)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new Border { Background = DhBrand.Brand, Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 7, 1) });
        head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = DhBrand.Ink, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        var sp = new StackPanel();
        sp.Children.Add(head);
        foreach (var i in items) sp.Children.Add(i);
        return new Border
        {
            Background = DhBrand.Card, BorderBrush = DhBrand.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 10, 5), Margin = new Thickness(0, 0, 0, 8), Child = sp,
        };
    }

    private static StackPanel Stack(params UIElement[] items)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    private static StackPanel Group(params UIElement[] items) => Stack(items);

    /// <summary>목록 그릇(높이 220 · 세로 스크롤) — 목록 폭이 바뀌면 모든 줄의 글 폭을 고침(목록 하나에 알림 하나 · RowWidth).</summary>
    private static ScrollViewer List(StackPanel list)
    {
        list.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            double w = RowWidth(list);
            foreach (var c in list.Children) if (c is Button { Content: TextBlock t }) t.Width = w > 0 ? w : double.NaN;
        };
        return new()
        {
            Content = list, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, 0, 6),
        };
    }

    private static TextBlock Info(string text = "") => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = DhBrand.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 6) };
    private static TextBlock Lab(string t) => new() { Text = t, Foreground = DhBrand.Sub, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 6) };
    private static TextBlock Head(string t) => new() { Text = t, Foreground = DhBrand.Ink, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
    private static TextBox Num(string tip) => new() { ToolTip = tip, Width = 52, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
    private static Button Small(string text, string tip) => new() { Content = text, Width = 28, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 6), ToolTip = tip };

    private static void Put(TextBlock t, string text) { if (t.Text != text) t.Text = text; }
}
