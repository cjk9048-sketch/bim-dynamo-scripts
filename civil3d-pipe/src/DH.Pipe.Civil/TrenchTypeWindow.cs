using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

/// <summary>숫자 칸 + 위 · 아래 화살표 단추(JACK 1201 «매개변수 옆에 위아래 화살표 · 쳐 넣는 것도 가능»).</summary>
internal sealed class NumBox : DockPanel
{
    internal readonly TextBox Box = new() { Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly double _step, _min, _max;
    private double _last;
    internal event Action? Changed;

    internal NumBox(double step, double min, double max, double width = 62, string tip = "")
    {
        _step = step; _min = min; _max = max;
        Margin = new Thickness(0, 0, 6, 6);
        Box.Width = width;
        if (tip.Length > 0) Box.ToolTip = tip;
        var spin = new UniformGrid { Rows = 2, Columns = 1, Width = 18, Height = 26 };
        spin.Children.Add(Arrow("▲", +1));
        spin.Children.Add(Arrow("▼", -1));
        SetDock(spin, Dock.Right);
        Children.Add(spin);
        Children.Add(Box);
        Box.TextChanged += (_, _) => Changed?.Invoke();
        Box.PreviewMouseWheel += (_, e) => { if (Box.IsKeyboardFocusWithin) { Bump(e.Delta > 0 ? +1 : -1); e.Handled = true; } };
        Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Up) { Bump(+1); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Down) { Bump(-1); e.Handled = true; }
        };
    }

    private RepeatButton Arrow(string glyph, int dir)
    {
        var b = new RepeatButton { Content = glyph, FontSize = 7, Padding = new Thickness(0), Focusable = false, Delay = 350, Interval = 90, MinHeight = 0, MinWidth = 0 };
        b.Click += (_, _) => Bump(dir);
        return b;
    }

    private void Bump(int dir)
    {
        if (!IsEnabled) return;
        double v = Math.Clamp(Math.Round((Value + dir * _step) / _step) * _step, _min, _max);
        Value = v;
    }

    internal double Value
    {
        get
        {
            if (double.TryParse((Box.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) _last = Math.Clamp(v, _min, _max);
            return _last;
        }
        set { _last = Math.Clamp(value, _min, _max); Box.Text = _last.ToString("0.###", CultureInfo.InvariantCulture); }
    }
}

/// <summary>
/// ★[JACK 1201 «터파기 횡단 작성기 — 유형별 횡단을 작성 · 구배 · 위아래 화살표 · 예시 그림에 치수 · 포장 층을 더하고 빼기 · 층 이름 ·
///   가시설 체크(구배 0 · 수직 · 종류 선택) · 관보호공»]
/// «기본»(노선 전체의 기준값) + 이름 붙인 유형들. 값을 고치면 오른쪽 표준횡단이 치수와 함께 바로 바뀐다.
/// 여기서 저장한 유형을 [터파기 구간 설정] 창에서 구간마다 지정한다. 가시설 유형의 모양은 뒤에 3D 모형의 바탕이 된다.
/// </summary>
internal sealed class TrenchTypeWindow : Window
{
    private readonly Standards _std;
    private readonly List<TrenchType> _list = new();        // [0] = 기본(노선 전체)
    private readonly ComboBox _pick = Combo(190);
    private readonly TextBox _name = new() { Width = 190, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    private readonly Dictionary<string, NumBox> _num = new();
    private readonly CheckBox _shore = new() { Content = "가시설(수직 터파기)", Foreground = PipeUi.Ink, Margin = new Thickness(0, 2, 10, 6), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _shoreKind = Combo(170);
    private readonly ComboBox _surface = Combo(150);
    private readonly ComboBox _protect = Combo(190);
    private readonly StackPanel _layerRows = new();
    private readonly WrapPanel _layerAdd = new();
    private readonly StackPanel _grpShore = new(), _grpPave = new(), _grpProtect = new();
    private readonly TextBlock _paveNote = Note("");
    private readonly List<PaveLayer> _layers = new();
    private readonly NumBox _od = new(0.05, 0.05, 5, 56), _cover = new(0.1, 0.1, 15, 56);
    private readonly TextBox _rockAt = new() { Width = 56, Height = 26, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = "풍화암이 시작하는 깊이(m) — 비우면 전부 토사" };
    private readonly ComboBox _prevSurf = Combo(110);
    private readonly DrawCanvas _canvas = new() { MinHeight = 320 };
    private readonly TextBlock _info = new() { Foreground = PipeUi.Ink, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _state = new() { Foreground = PipeUi.Warn, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private int _cur;
    private bool _loading;

    private static readonly MethodKind[] ShoreKinds = { MethodKind.ShoreSk, MethodKind.ShoreTs, MethodKind.HPile, MethodKind.SheetPile };
    private static readonly SurfaceKind[] Surfaces = { SurfaceKind.Unpaved, SurfaceKind.Asphalt, SurfaceKind.Concrete, SurfaceKind.Block };
    private static readonly string[] SurfaceNames = { "비포장(토사)", "아스콘 포장", "콘크리트 포장", "보도블록" };
    /// <summary>층 더하기 단추: 이름 · 처음 두께 · 수직 절단.</summary>
    private static readonly (string Name, double Thk, bool Vert)[] LayerKinds =
    {
        ("표층", 0.05, true), ("중간층", 0.06, true), ("기층", 0.10, true), ("콘크리트 포장", 0.20, true), ("보도블록", 0.06, true), ("모래", 0.04, true),
        ("보조기층", 0.20, false), ("동상방지층", 0.20, false), ("선택층", 0.20, false), ("직접 입력", 0.10, false),
    };

    internal bool Ok { get; private set; }
    /// <summary>«기본»의 값(노선 기준값에 넣는다).</summary>
    internal TrenchType Base => _list[0];
    /// <summary>이름 붙인 유형들.</summary>
    internal List<TrenchType> Types => _list.Skip(1).ToList();

    internal static TrenchTypeWindow ShowIt(Standards std, IEnumerable<TrenchType> types, double od, double cover, string? open = null)
    {
        var w = new TrenchTypeWindow(std, types, od, cover, open);
        AcadApp.ShowModalWindow(w);
        return w;
    }

    /// <summary>화면 밖 그리기 · 시험용(Civil 없이).</summary>
    internal static TrenchTypeWindow Make(Standards std, IEnumerable<TrenchType> types, string? open = null) => new(std, types, 0, 0, open);

    private static ComboBox Combo(double w) => new() { MinWidth = w, Height = 26, Margin = new Thickness(0, 0, 6, 6) };
    private static TextBlock Lab(string t) => PipeUi.Lab(t);
    private static TextBlock Note(string t) => PipeUi.Note(t);

    private TrenchTypeWindow(Standards std, IEnumerable<TrenchType> types, double od, double cover, string? open)
    {
        _std = std.Clone();
        _list.Add(TrenchType.From(_std, "기본"));
        foreach (var t in types) _list.Add(t.Clone());
        _od.Value = od > 0.01 ? od : 0.3;
        _cover.Value = cover > 0.01 ? cover : 1.2;
        if (open != null) _cur = Math.Max(0, _list.FindIndex(x => x.Name == open));

        Width = 1280; Height = 800; MinWidth = 940; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // ════ 왼쪽 = 유형 · 값(카드)
        var left = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        var cType = new StackPanel();
        cType.Children.Add(Row(Lab("유형"), _pick));
        cType.Children.Add(Row(Lab("이름"), _name));
        cType.Children.Add(Row(PipeUi.Btn("새 유형", "지금 값으로 새 유형을 만듦", AddType), PipeUi.Btn("지우기", "이 유형을 지움 — 쓰던 구간은 기본으로", DelType)));
        left.Children.Add(PipeUi.CardOf("유형", cType));

        // ---- 터파기 꼴 · 가시설
        var cShape = new StackPanel();
        foreach (var k in ShoreKinds) _shoreKind.Items.Add(MethodSpan.NameOf(k));
        _shoreKind.SelectedIndex = 0;
        _grpShore.Children.Add(Row(_shore, _shoreKind));
        _grpShore.Children.Add(Row(Lab("근입 깊이(m)"), Num("Embed", 0.5, 0, 20, "흙막이가 터파기 바닥 아래로 들어가는 깊이 — 0 = 기준값"), Lab("0 = 기준값")));
        cShape.Children.Add(_grpShore);
        var g1 = new UniformGrid { Columns = 2 };
        g1.Children.Add(Cell("관 옆 여유(m)", Num("Clearance", 0.05, 0, 5, "관 바깥에서 터파기 바닥 끝까지(한쪽)")));
        g1.Children.Add(Cell("토사 구배 1 :", Num("SlopeSoil", 0.1, 0, 5, "굴착 구배(토사) — 0 = 수직")));
        g1.Children.Add(Cell("풍화암 구배 1 :", Num("SlopeWr", 0.1, 0, 5, "굴착 구배(풍화암)")));
        g1.Children.Add(Cell("연암 구배 1 :", Num("SlopeRock", 0.1, 0, 5, "굴착 구배(연암 · 보통암)")));
        g1.Children.Add(Cell("관 기초 두께(m)", Num("Bedding", 0.05, 0, 2, "관 아래 모래부설 두께")));
        g1.Children.Add(Cell("관주위 위(m)", Num("ZoneTop", 0.05, 0, 2, "관주위 되메우기(모래) 윗면 = 관 윗면 + 이 값")));
        cShape.Children.Add(g1);
        left.Children.Add(PipeUi.CardOf("터파기 꼴 · 구배", cShape));

        // ---- 포장 층
        _surface.Items.Add("평면 구역을 따름");
        foreach (string s in SurfaceNames) _surface.Items.Add(s);
        _grpPave.Children.Add(Row(Lab("지표"), _surface, Lab("절단 여유(m)"), Num("PaveCutExtra", 0.05, 0, 2, "포장 절단선을 터파기 윗폭 바깥으로 내는 거리(한쪽)")));
        _grpPave.Children.Add(_paveNote);
        _grpPave.Children.Add(_layerRows);
        foreach (var (name, thk, vert) in LayerKinds)
        {
            var b = new Button { Content = "+ " + name, Height = 24, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 4), FontSize = 11, Foreground = PipeUi.Accent, ToolTip = "이 층을 맨 아래에 더함" };
            b.Click += (_, _) => { _layers.Add(new PaveLayer { Name = name == "직접 입력" ? "층" : name, Thk = thk, Vertical = vert && _layers.All(l => l.Vertical) }); FillLayers(); Preview(); };
            _layerAdd.Children.Add(b);
        }
        _grpPave.Children.Add(_layerAdd);
        left.Children.Add(PipeUi.CardOf("지표 · 포장 층", _grpPave));

        // ---- 관 보호공
        foreach (var k in new[] { ProtectKind.None, ProtectKind.Full, ProtectKind.Half, ProtectKind.Slab }) _protect.Items.Add(Protect.NameOf(k));
        _grpProtect.Children.Add(Row(_protect, Lab("두께(m)"), Num("ProtectT", 0.05, 0.05, 2, "보호공 콘크리트 두께")));
        left.Children.Add(PipeUi.CardOf("관 보호공", _grpProtect));

        // ---- 예시 그림의 조건
        var cCond = new StackPanel();
        foreach (string s in SurfaceNames) _prevSurf.Items.Add(s);
        _prevSurf.SelectedIndex = 1;
        cCond.Children.Add(Row(Lab("관 외경(m)"), _od, Lab("토피(m)"), _cover));
        cCond.Children.Add(Row(Lab("풍화암 깊이(m)"), _rockAt, Lab("지표"), _prevSurf));
        left.Children.Add(PipeUi.CardOf("예시 그림의 조건", cCond));

        var scroll = new ScrollViewer { Width = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = left, Margin = new Thickness(0, 0, 10, 0) };
        var root = new DockPanel();
        DockPanel.SetDock(scroll, Dock.Left);
        root.Children.Add(scroll);
        var infoCard = PipeUi.CardOf("m당 수량", _info, new Thickness(0, 8, 0, 0));
        DockPanel.SetDock(infoCard, Dock.Bottom);
        root.Children.Add(infoCard);
        root.Children.Add(PipeUi.Frame(_canvas));

        var ok = PipeUi.Btn("저장", "유형을 저장 — 구간에 지정한 유형은 단면 · 평면 테두리 · 수량이 바로 바뀜", () => { if (Store()) { Ok = true; Close(); } }, primary: true);
        var cancel = PipeUi.Btn("취소", "바꾸지 않고 닫기", Close);
        cancel.IsCancel = true;
        PipeUi.Shell(this, "터파기 횡단 작성기", "유형별 표준횡단 — 값을 고치면 그림 · 치수가 바로 바뀜", root, _state, cancel, ok);

        // ---- 사건
        _pick.SelectionChanged += (_, _) =>
        {
            if (_loading || _pick.SelectedIndex < 0) return;
            int to = _pick.SelectedIndex;
            if (!Store()) { _loading = true; _pick.SelectedIndex = _cur; _loading = false; return; }
            _cur = to;
            Load();
        };
        _name.LostFocus += (_, _) => { if (!_loading && Store()) FillPick(); };
        _shore.Click += (_, _) => { Shape(); Preview(); };
        _shoreKind.SelectionChanged += (_, _) => { if (!_loading) Preview(); };
        _protect.SelectionChanged += (_, _) => { if (!_loading) { Shape(); Preview(); } };
        _surface.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            // 지표를 고르면 그 지표의 기준 층으로 채운다(이미 층이 있으면 그대로 둔다)
            if (_surface.SelectedIndex >= 1)
            {
                var kind = Surfaces[_surface.SelectedIndex - 1];
                if (kind == SurfaceKind.Unpaved) _layers.Clear();
                else if (_layers.Count == 0) _layers.AddRange(PaveLayer.Defaults(kind, _std));
            }
            FillLayers(); Shape(); Preview();
        };
        _od.Changed += () => { if (!_loading) Preview(); };
        _cover.Changed += () => { if (!_loading) Preview(); };
        _rockAt.TextChanged += (_, _) => { if (!_loading) Preview(); };
        _prevSurf.SelectionChanged += (_, _) => { if (!_loading) Preview(); };
        FillPick();
        Load();
    }

    private NumBox Num(string key, double step, double min, double max, string tip)
    {
        var n = new NumBox(step, min, max, 62, tip);
        n.Changed += () => { if (!_loading) Preview(); };
        _num[key] = n;
        return n;
    }

    private static StackPanel Cell(string label, UIElement box)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        cell.Children.Add(new TextBlock { Text = label, Foreground = PipeUi.Sub, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 2) });
        var row = new WrapPanel();
        row.Children.Add(box);
        cell.Children.Add(row);
        return cell;
    }

    private static WrapPanel Row(params UIElement[] items)
    {
        var w = new WrapPanel();
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private void FillPick()
    {
        _loading = true;
        try
        {
            _pick.Items.Clear();
            for (int i = 0; i < _list.Count; i++) _pick.Items.Add(i == 0 ? "기본(노선 전체)" : _list[i].Name);
            _pick.SelectedIndex = Math.Clamp(_cur, 0, _list.Count - 1);
        }
        finally { _loading = false; }
    }

    /// <summary>층 목록 → 줄(이름 · 두께 · 수직 절단 · 위로 · 지우기).</summary>
    private void FillLayers()
    {
        _layerRows.Children.Clear();
        for (int i = 0; i < _layers.Count; i++)
        {
            int ix = i;
            var l = _layers[i];
            var name = new TextBox { Text = l.Name, Width = 100, Height = 26, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6), ToolTip = "층 이름 — 그림에 적힘" };
            name.TextChanged += (_, _) => { l.Name = (name.Text ?? "").Trim(); if (!_loading) Preview(); };
            var thk = new NumBox(0.01, 0.01, 2, 62, "두께 T(m)");
            thk.Value = l.Thk;
            thk.Changed += () => { l.Thk = thk.Value; if (!_loading) Preview(); };
            var vert = new CheckBox { Content = "수직", Foreground = PipeUi.Ink, IsChecked = l.Vertical, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), ToolTip = "이 층을 수직으로 끊음(절단 · 깨기 · 복구 대상) — 위에서부터 이어진 층만" };
            vert.Click += (_, _) =>
            {
                // 수직 절단은 위에서부터 이어져야 한다: 켜면 위 층도 켜고, 끄면 아래 층도 끈다
                bool on = vert.IsChecked == true;
                for (int k = 0; k < _layers.Count; k++) if (on ? k <= ix : k >= ix) _layers[k].Vertical = on;
                FillLayers(); Preview();
            };
            var up = new Button { Content = "↑", Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 6), ToolTip = "한 층 위로", IsEnabled = i > 0 };
            up.Click += (_, _) => { (_layers[ix - 1], _layers[ix]) = (_layers[ix], _layers[ix - 1]); FixVertical(); FillLayers(); Preview(); };
            var del = new Button { Content = "✕", Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 6), ToolTip = "이 층 빼기" };
            del.Click += (_, _) => { _layers.RemoveAt(ix); FillLayers(); Preview(); };
            _layerRows.Children.Add(Row(name, Lab("T"), thk, vert, up, del));
        }
    }

    /// <summary>수직 절단은 위에서부터 이어진 층만 — 끊긴 아래는 끈다.</summary>
    private void FixVertical()
    {
        bool lead = true;
        foreach (var l in _layers) { if (!l.Vertical) lead = false; else if (!lead) l.Vertical = false; }
    }

    /// <summary>고른 것에 따라 칸을 켜고 끈다.</summary>
    private void Shape()
    {
        bool isBase = _cur == 0, shore = !isBase && _shore.IsChecked == true;
        _grpShore.IsEnabled = !isBase;
        _shoreKind.IsEnabled = shore;
        _num["Embed"].IsEnabled = shore;
        foreach (string k in new[] { "SlopeSoil", "SlopeWr", "SlopeRock" }) _num[k].IsEnabled = !shore;
        _grpProtect.IsEnabled = !isBase;
        _num["ProtectT"].IsEnabled = !isBase && _protect.SelectedIndex > 0;
        _surface.IsEnabled = !isBase;
        bool own = !isBase && _surface.SelectedIndex >= 1;
        _layerRows.IsEnabled = _layerAdd.IsEnabled = own && Surfaces[_surface.SelectedIndex - 1] != SurfaceKind.Unpaved;
        _layerRows.Visibility = _layerAdd.Visibility = _layerRows.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        _paveNote.Text = isBase ? "기본은 평면에 그린 포장 구역 · 기준값의 층 두께를 따름"
            : own && !_layerRows.IsEnabled ? "비포장 — 포장 층 없음"
            : own ? "층은 위에서 아래 순서 · «수직» = 수직으로 끊는 층(절단 · 깨기 · 복구)"
            : "평면에 그린 포장 구역 · 기준값의 층 두께를 따름 — 지표를 고르면 이 유형의 층을 직접 정함";
    }

    /// <summary>고른 유형 → 칸.</summary>
    private void Load()
    {
        _loading = true;
        try
        {
            var t = _list[_cur];
            _name.Text = _cur == 0 ? "기본" : t.Name;
            _name.IsEnabled = _cur != 0;
            _num["Clearance"].Value = t.Clearance; _num["SlopeSoil"].Value = t.SlopeSoil; _num["SlopeWr"].Value = t.SlopeWr; _num["SlopeRock"].Value = t.SlopeRock;
            _num["Bedding"].Value = t.Bedding; _num["ZoneTop"].Value = t.ZoneTop; _num["PaveCutExtra"].Value = t.PaveCutExtra;
            _num["Embed"].Value = t.Embed; _num["ProtectT"].Value = t.ProtectT;
            _shore.IsChecked = t.IsShore;
            _shoreKind.SelectedIndex = Math.Max(0, Array.IndexOf(ShoreKinds, t.Shore));
            _surface.SelectedIndex = t.Surface.HasValue ? 1 + Array.IndexOf(Surfaces, t.Surface.Value) : 0;
            _protect.SelectedIndex = (int)t.Protect;
            _layers.Clear();
            _layers.AddRange(t.Layers.Select(l => l.Clone()));
            FillLayers();
            Shape();
        }
        finally { _loading = false; }
        Preview();
    }

    /// <summary>칸 → 유형 하나(저장 전 값 · 미리보기용).</summary>
    private TrenchType Read()
    {
        bool isBase = _cur == 0, shore = !isBase && _shore.IsChecked == true;
        var t = new TrenchType
        {
            Name = isBase ? "기본" : (_name.Text ?? "").Trim(),
            Clearance = _num["Clearance"].Value,
            SlopeSoil = shore ? 0 : _num["SlopeSoil"].Value,
            SlopeWr = shore ? 0 : _num["SlopeWr"].Value,
            SlopeRock = shore ? 0 : _num["SlopeRock"].Value,
            Bedding = _num["Bedding"].Value,
            ZoneTop = _num["ZoneTop"].Value,
            PaveCutExtra = _num["PaveCutExtra"].Value,
            PaveVertical = _list[_cur].PaveVertical,
            Shore = shore ? ShoreKinds[Math.Max(0, _shoreKind.SelectedIndex)] : MethodKind.Open,
            Embed = shore ? _num["Embed"].Value : 0,
            Protect = isBase ? ProtectKind.None : (ProtectKind)Math.Max(0, _protect.SelectedIndex),
            ProtectT = _num["ProtectT"].Value,
        };
        if (!isBase && _surface.SelectedIndex >= 1)
        {
            t.Surface = Surfaces[_surface.SelectedIndex - 1];
            if (t.Surface != SurfaceKind.Unpaved) t.Layers = _layers.Where(l => l.Thk > 1e-9).Select(l => l.Clone()).ToList();
            t.PaveVertical = t.Layers.Count > 0 && t.Layers[0].Vertical;
        }
        return t;
    }

    /// <summary>칸 → 목록. 이름이 비었거나 겹치면 false.</summary>
    private bool Store()
    {
        var t = Read();
        if (_cur != 0)
        {
            if (t.Name.Length == 0) { _state.Text = "이름 없음 → 이름 넣기"; return false; }
            for (int i = 1; i < _list.Count; i++)
                if (i != _cur && string.Equals(_list[i].Name, t.Name, StringComparison.OrdinalIgnoreCase)) { _state.Text = $"이름 겹침 «{t.Name}» → 다른 이름"; return false; }
        }
        else
        {
            // 기본을 고칠 때 가시설 유형의 구배(0)가 기준값에 들어가지 않게 — 기본은 늘 경사 터파기
            t.Shore = MethodKind.Open;
        }
        _list[_cur] = t;
        _state.Text = "";
        return true;
    }

    private void AddType()
    {
        if (!Store()) return;
        var t = _list[_cur].Clone();
        int n = _list.Count;
        do { t.Name = $"유형 {n++}"; } while (_list.Skip(1).Any(x => x.Name == t.Name));
        _list.Add(t);
        _cur = _list.Count - 1;
        FillPick();
        Load();
        _name.Focus();
        _name.SelectAll();
    }

    private void DelType()
    {
        if (_cur == 0) { _state.Text = "기본은 못 지움"; return; }
        _list.RemoveAt(_cur);
        _cur = Math.Min(_cur, _list.Count - 1);
        FillPick();
        Load();
    }

    private void Preview()
    {
        try
        {
            var t = Read();
            double? rock = double.TryParse((_rockAt.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double rv) && rv > 0 ? rv : null;
            var cond = new TrenchSketch.Cond { Od = _od.Value, Cover = _cover.Value, Surface = Surfaces[Math.Max(0, _prevSurf.SelectedIndex)], SoilThk = rock };
            var (draw, r) = TrenchSketch.Build(t, _std, cond, _cur == 0);
            _canvas.Set(draw);
            if (!r.Ok) { _info.Text = "단면 없음 — " + string.Join(" · ", r.Messages); return; }
            double pav = r.A(Q.PavAsp) + r.A(Q.PavCon) + r.A(Q.PavBlk), cut = r.L(Q.CutAsp) + r.L(Q.CutCon) + r.L(Q.CutBlk);
            var lines = new List<string>
            {
                $"m당 — 터파기 {r.ExcTotal:0.00} · 모래부설 {r.A(Q.Bed):0.00} · 관주위 {r.A(Q.Zone):0.00} · 관상단 {r.A(Q.Upper):0.00} ㎥",
            };
            if (pav > 0.0005) lines.Add($"포장 깨기 {pav:0.000} ㎥ · 복구 폭 {cut:0.00} m" + (r.A(Q.Subbase) > 0.0005 ? $" · 보조기층 등 {r.A(Q.Subbase):0.000} ㎥" : ""));
            if (r.Layers.Count > 0) lines.Add(string.Join(" · ", r.Layers.Select(l => $"{l.Name} {r.A(Q.Lay(l.Name)):0.000}")) + " ㎥");
            if (r.A(Q.Encase) > 0.0005) lines.Add($"보호공 콘크리트 {r.A(Q.Encase):0.000} ㎥");
            if (r.L(Q.WallL) > 0.005) lines.Add($"흙막이 높이 {r.L(Q.WallL):0.00} m × 2면");
            _info.Text = string.Join("\n", lines);
        }
        catch (System.Exception ex) { _canvas.Set(null); _info.Text = ""; PipeLog.Line("[터파기 횡단 작성기] 미리보기 실패 — " + ex.Message); }
    }
}
